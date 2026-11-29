using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.MediaEncoding;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.DiscShelf.Services;

/// <summary>
/// Creates the stand-in video file for a disc so Jellyfin treats it as a normal, playable movie.
/// The video is a static title card ("on your shelf, on DVD") that lasts as long as the real movie,
/// so Jellyfin reports the correct runtime. It is encoded at 2 fps with a keyframe a minute,
/// which keeps a two-hour file around 1-3 MB.
/// </summary>
public class PlaceholderVideoGenerator
{
    private const int SegmentSeconds = 60;
    private static readonly TimeSpan _timeout = TimeSpan.FromMinutes(5);

    private readonly IMediaEncoder _mediaEncoder;
    private readonly ILogger<PlaceholderVideoGenerator> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="PlaceholderVideoGenerator"/> class.
    /// </summary>
    /// <param name="mediaEncoder">Jellyfin's media encoder (gives us the bundled ffmpeg path).</param>
    /// <param name="logger">Logger.</param>
    public PlaceholderVideoGenerator(IMediaEncoder mediaEncoder, ILogger<PlaceholderVideoGenerator> logger)
    {
        _mediaEncoder = mediaEncoder;
        _logger = logger;
    }

    /// <summary>
    /// Writes a placeholder video to <paramref name="outputPath"/>.
    /// </summary>
    /// <param name="outputPath">Destination .mp4 path.</param>
    /// <param name="cardLines">Lines of text for the title card.</param>
    /// <param name="runtimeMinutes">Length of the video.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task.</returns>
    public async Task GenerateAsync(string outputPath, IReadOnlyList<string> cardLines, int runtimeMinutes, CancellationToken cancellationToken)
    {
        var ffmpeg = string.IsNullOrEmpty(_mediaEncoder.EncoderPath) ? "ffmpeg" : _mediaEncoder.EncoderPath;
        var workDir = Path.Combine(Path.GetTempPath(), "disc-shelf-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workDir);
        try
        {
            // The card text goes in a file next to the job so no filter-graph escaping is needed.
            await File.WriteAllTextAsync(Path.Combine(workDir, "card.txt"), string.Join('\n', cardLines), new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);

            var segment = Path.Combine(workDir, "segment.mp4");
            var baseArgs = new List<string>
            {
                "-hide_banner", "-loglevel", "error", "-y",
                "-f", "lavfi", "-i", string.Create(CultureInfo.InvariantCulture, $"color=c=0x101820:s=1280x720:r=2:d={SegmentSeconds}"),
            };
            var encodeArgs = new List<string>
            {
                "-c:v", "libx264", "-preset", "veryfast", "-tune", "stillimage", "-crf", "28",
                "-g", (SegmentSeconds * 2).ToString(CultureInfo.InvariantCulture),
                "-pix_fmt", "yuv420p", "-an", "-f", "mp4", segment,
            };

            var withText = new List<string>(baseArgs)
            {
                "-vf",
                "drawtext=textfile=card.txt:expansion=none:fontcolor=white:fontsize=44:line_spacing=18:x=(w-text_w)/2:y=(h-text_h)/2",
            };
            withText.AddRange(encodeArgs);

            if (!await RunAsync(ffmpeg, withText, workDir, cancellationToken).ConfigureAwait(false))
            {
                // drawtext needs a usable font; fall back to a plain card rather than failing the add.
                _logger.LogWarning("Could not render title text (no font available to ffmpeg?); using a plain placeholder card");
                var plain = new List<string>(baseArgs);
                plain.AddRange(encodeArgs);
                if (!await RunAsync(ffmpeg, plain, workDir, cancellationToken).ConfigureAwait(false))
                {
                    throw new InvalidOperationException("ffmpeg failed to create the placeholder video. Check the Jellyfin log for details.");
                }
            }

            // Loop the one-minute segment (stream copy, no re-encode) out to the movie's full runtime.
            var minutes = Math.Clamp(runtimeMinutes, 1, 600);
            var partial = Path.Combine(workDir, "full.mp4");
            var loopArgs = new List<string>
            {
                "-hide_banner", "-loglevel", "error", "-y",
                "-stream_loop", "-1", "-i", segment,
                "-t", (minutes * 60).ToString(CultureInfo.InvariantCulture),
                "-c", "copy", "-movflags", "+faststart", "-f", "mp4", partial,
            };
            if (!await RunAsync(ffmpeg, loopArgs, workDir, cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidOperationException("ffmpeg failed to create the placeholder video. Check the Jellyfin log for details.");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
            File.Move(partial, outputPath, true);
        }
        finally
        {
            try
            {
                Directory.Delete(workDir, true);
            }
            catch (IOException ex)
            {
                _logger.LogDebug(ex, "Could not clean up {Dir}", workDir);
            }
        }
    }

    private async Task<bool> RunAsync(string ffmpeg, IEnumerable<string> args, string workDir, CancellationToken cancellationToken)
    {
        var psi = new ProcessStartInfo(ffmpeg)
        {
            WorkingDirectory = workDir,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        using var process = new Process { StartInfo = psi };
        process.Start();
        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
        _ = process.StandardOutput.ReadToEndAsync(cancellationToken);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_timeout);
        try
        {
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            process.Kill(true);
            throw;
        }

        var stderr = await stderrTask.ConfigureAwait(false);
        if (process.ExitCode != 0)
        {
            _logger.LogWarning("ffmpeg exited with {Code}: {Error}", process.ExitCode, stderr.Trim());
            return false;
        }

        return true;
    }
}
