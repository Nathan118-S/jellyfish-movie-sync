using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.MediaEncoding;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.DiscShelf.Services;

/// <summary>
/// Creates the stand-in video file for a disc so Jellyfin treats it as a normal, playable movie.
/// The video is a static title card (title, year, "on Blu-ray", shelf) that lasts as long as the real movie,
/// so Jellyfin reports the correct runtime. It is encoded at 2 fps with a keyframe a minute,
/// which keeps a two-hour file around 1-3 MB.
/// </summary>
public class PlaceholderVideoGenerator
{
    private const int SegmentSeconds = 60;
    private const int Width = 1280;
    private const int Height = 720;

    // Everything is drawn inside the centre 2:3 strip of the frame (480 px wide at 720p), so if Jellyfin
    // ever falls back to grabbing a frame as the poster (no poster online), the crop is still readable.
    private const int TitleSize = 54;
    private const int TitleChars = 13;
    private const int DetailSize = 26;
    private const int DetailChars = 30;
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
    /// <param name="title">Movie title (shown large).</param>
    /// <param name="year">Release year.</param>
    /// <param name="details">Smaller lines under the title; empty strings add spacing.</param>
    /// <param name="runtimeMinutes">Length of the video.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task.</returns>
    public async Task GenerateAsync(string outputPath, string title, int? year, IReadOnlyList<string> details, int runtimeMinutes, CancellationToken cancellationToken)
    {
        var ffmpeg = string.IsNullOrEmpty(_mediaEncoder.EncoderPath) ? "ffmpeg" : _mediaEncoder.EncoderPath;
        var workDir = Path.Combine(Path.GetTempPath(), "disc-shelf-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workDir);
        try
        {
            var filter = await BuildCardFilterAsync(workDir, title, year, details, cancellationToken).ConfigureAwait(false);

            var segment = Path.Combine(workDir, "segment.mp4");
            var baseArgs = new List<string>
            {
                "-hide_banner", "-loglevel", "error", "-y",
                "-f", "lavfi", "-i", string.Create(CultureInfo.InvariantCulture, $"color=c=0x101820:s={Width}x{Height}:r=2:d={SegmentSeconds}"),
            };
            var encodeArgs = new List<string>
            {
                "-c:v", "libx264", "-preset", "veryfast", "-tune", "stillimage", "-crf", "28",
                "-g", (SegmentSeconds * 2).ToString(CultureInfo.InvariantCulture),
                "-pix_fmt", "yuv420p", "-an", "-f", "mp4", segment,
            };

            var withText = new List<string>(baseArgs) { "-vf", filter };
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

    /// <summary>
    /// Word-wraps text to at most <paramref name="maxChars"/> characters per line.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="maxChars">Maximum characters per line.</param>
    /// <returns>The lines.</returns>
    public static IReadOnlyList<string> Wrap(string text, int maxChars)
    {
        var lines = new List<string>();
        var current = new StringBuilder();
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var w = word;
            while (w.Length > maxChars)
            {
                if (current.Length > 0)
                {
                    lines.Add(current.ToString());
                    current.Clear();
                }

                lines.Add(w[..maxChars]);
                w = w[maxChars..];
            }

            if (current.Length > 0 && current.Length + 1 + w.Length > maxChars)
            {
                lines.Add(current.ToString());
                current.Clear();
            }

            if (current.Length > 0)
            {
                current.Append(' ');
            }

            current.Append(w);
        }

        if (current.Length > 0)
        {
            lines.Add(current.ToString());
        }

        return lines;
    }

    private static async Task<string> BuildCardFilterAsync(string workDir, string title, int? year, IReadOnlyList<string> details, CancellationToken cancellationToken)
    {
        // (text, size, colour, height). Each line is its own drawtext so every line is centred;
        // the text lives in files so no filter-graph escaping is needed.
        var rows = new List<(string Text, int Size, string Color, int LineHeight)>();
        foreach (var line in Wrap(title.ToUpperInvariant(), TitleChars).Take(4))
        {
            rows.Add((line, TitleSize, "white", (int)(TitleSize * 1.15)));
        }

        if (year.HasValue)
        {
            rows.Add((year.Value.ToString(CultureInfo.InvariantCulture), DetailSize + 4, "0x7fd1ff", (int)(DetailSize * 2.0)));
        }

        foreach (var detail in details)
        {
            if (string.IsNullOrWhiteSpace(detail))
            {
                rows.Add((string.Empty, DetailSize, "white", DetailSize));
                continue;
            }

            foreach (var line in Wrap(detail, DetailChars))
            {
                rows.Add((line, DetailSize, "0xc8d0d8", (int)(DetailSize * 1.5)));
            }
        }

        const int AccentGap = 36;
        var total = rows.Sum(r => r.LineHeight) + AccentGap;
        var y = Math.Max(20, (Height - total) / 2);
        var filters = new List<string>
        {
            string.Create(CultureInfo.InvariantCulture, $"drawbox=x={(Width / 2) - 30}:y={y}:w=60:h=5:color=0x7fd1ff:t=fill"),
        };
        y += AccentGap;

        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            if (row.Text.Length > 0)
            {
                var file = string.Create(CultureInfo.InvariantCulture, $"line{i}.txt");
                await File.WriteAllTextAsync(Path.Combine(workDir, file), row.Text, new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
                filters.Add(string.Create(
                    CultureInfo.InvariantCulture,
                    $"drawtext=textfile={file}:expansion=none:fontcolor={row.Color}:fontsize={row.Size}:x=(w-text_w)/2:y={y}"));
            }

            y += row.LineHeight;
        }

        return string.Join(',', filters);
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
