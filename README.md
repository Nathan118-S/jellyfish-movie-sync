# Disc Shelf: a Jellyfin plugin for the movies you own on disc

Add your DVDs, Blu-rays and 4K discs to Jellyfin **without ripping or uploading anything**.
Each disc shows up in Jellyfin as an ordinary movie, with poster, backdrop, plot, cast, ratings,
the correct runtime and a **trailer** you can play. It's also tagged with its format and the
shelf it lives on.

## What it looks like in Jellyfin

* Each disc is a normal **Movie** item in a Movies library. It isn't a "placeholder" or "missing"
  item, so it sorts, filters, appears on the home screen, and can go in collections and playlists
  like everything else.
* Metadata and artwork come from Jellyfin's own TMDb provider, the same as for ripped movies. The
  plugin pins the exact TMDb/IMDb match, so the right film is identified.
* The **Trailer** button appears on the movie page, using the YouTube trailer from TMDb (or one you
  paste in yourself).
* Tags: `Physical Media`, the format (`DVD`, `Blu-ray`, `4K UHD`, ...), and `Shelf: <location>`.
  Use them to filter the library, e.g. "show only my Blu-rays".
* Pressing **Play** shows a title card for the length of the film:
  *"The Matrix (1999). In your collection on Blu-ray. Shelf: Living room B2. Grab the disc to watch it."*

### How it works

For every disc the plugin writes a small folder into a "shelf" folder that it attaches to a Movies
library:

```
disc-shelf/
  The Matrix (1999) [tmdbid-603]/
    The Matrix (1999) [tmdbid-603].mp4   <- title-card video, as long as the real movie (~1-3 MB)
    movie.nfo                            <- exact TMDb/IMDb ids, trailer, tags
```

Jellyfin's scanner then treats it like any other movie. The stand-in video exists so Jellyfin shows
the item as a real, playable movie with the right runtime. It's made locally with Jellyfin's own
ffmpeg: about 1 second and 1 to 3 MB per film.

## Install

Disc Shelf works with **Jellyfin 12.x** and **10.11.x**.

### From Jellyfin's plugin catalog (recommended)

1. In Jellyfin, go to **Dashboard → Plugins → Manage Repositories → New Repository**.
2. Enter any name (e.g. `Disc Shelf`) and this **Repository URL**:
   ```
   https://raw.githubusercontent.com/Nathan118-S/jellyfish-movie-sync/HEAD/repo/manifest.json
   ```
   Then press **Add**.
3. Back on **Plugins**, choose **Available**, click **Disc Shelf**, then **Install**.
4. Restart Jellyfin (e.g. Dashboard → **Restart**, or restart the container/service).
5. **Disc Shelf** now appears in the Dashboard menu.

Jellyfin picks the right build for your version automatically: `1.0.0.12` for 12.x, `1.0.0.10`
for 10.11. Updates show up in the same place when a new release is published.

### Manually

Download a zip from the [`repo` folder](https://github.com/Nathan118-S/jellyfish-movie-sync/tree/HEAD/repo):
`disc-shelf_x.y.z.12.zip` for Jellyfin 12.x, `disc-shelf_x.y.z.10.zip` for 10.11. Unzip it into a new folder named `DiscShelf`
inside Jellyfin's `plugins` folder, then restart Jellyfin:
   * Docker, official `jellyfin/jellyfin` image: `/config/plugins/DiscShelf/`
   * Docker, `linuxserver/jellyfin` image: `/config/data/plugins/DiscShelf/`
   * Linux package: `/var/lib/jellyfin/plugins/DiscShelf/`
   * Windows: `%ProgramData%\Jellyfin\Server\plugins\DiscShelf\`
   * macOS: `~/.local/share/jellyfin/plugins/DiscShelf/`

   If unsure, it's the `plugins` folder that already contains a `configurations` folder.

### Building it yourself

Requires the .NET 10 SDK:

```bash
dotnet build Jellyfin.Plugin.DiscShelf/Jellyfin.Plugin.DiscShelf.csproj -c Release
```

For Jellyfin 10.11, add `-p:JellyfinVersion=10.11.0`.

### Publishing a new version (maintainers)

The plugin repository lives in the `repo/` folder of this git repo. To publish an update, bump the
version, rebuild it, and push:

```bash
scripts/update-repo.sh 1.0.1
```

```bash
git add repo && git commit -m "Release 1.0.1" && git push
```

Everyone's Jellyfin then offers the update through the repository URL above. (The **Release**
workflow under Actions can also publish the same files as a GitHub release, if you prefer releases.)

## Using it

1. **(Recommended)** Open **Settings** on the Disc Shelf page and paste a free
   [TMDb API key](https://www.themoviedb.org/settings/api). Either the v3 "API Key" or the v4
   "Read Access Token" works. The key lets the plugin get each film's **exact runtime** and
   **trailer** at the moment you add it. Without a key everything still works: Jellyfin's built-in
   TMDb provider fills in metadata and trailers during the scan, and runtimes use the fallback
   setting (120 minutes by default, editable per disc).
2. Choose the **Movies library** your discs go in. Pick an existing one to mix them in with your
   other movies, or leave the default `My Discs` and that library is created for you the first
   time you add a disc.
3. **Add a disc:** type a title (adding the year helps), pick the format and, if you like, where
   it's shelved. Then press **Search** and **Add** on the right result.
4. **Add many at once:** paste a list with one movie per line, like `Alien (1979)` or
   `Jurassic Park, 1993`, and press **Add all**. Each line is matched to its best search result.
   Any line that couldn't be added stays in the box with the reason.
5. On **My shelf** you can change a disc's format or shelf location, paste a different trailer
   link, or remove it. Removing deletes its folder and the movie disappears from the library.
   Click a title to open it in Jellyfin.

If you change the **Shelf folder** setting, press **Repair & rescan**. It re-creates any missing
files in the new location and attaches that folder to the library.

## Renting discs to people on your server

Anyone with a login on your Jellyfin server can rent a disc. There's **no approval step**:

1. They press **Play** on a disc, or use the **Rent this disc** link under the tags on its movie
   page. Pressing Play opens a rent pop-up instead of the stand-in title card, and they can rent it
   right there. The pop-up also shows "Rented out, due back …" or "You have it, due back …" (with
   **I've returned it**). Ordinary movies and the Trailer button play as normal.
   The rent link opens the full rental page, which uses their existing Jellyfin sign-in.
2. They press **Rent now**. The rental is confirmed instantly, with a due date (7 days by default),
   your price, and your pickup/payment instructions.
3. While it's out, the movie page shows **Disc is rented out** instead. Anyone else who opens the
   rental page sees when it's due back.
4. When it comes back, either the renter presses **I've returned it**, or you press **Mark returned**
   on the Disc Shelf page.

On the **Disc Shelf** dashboard page you see every disc that's out: who has it, since when, when
it's due, overdue discs in red, the renter's note, and a **Paid** checkbox. A rental history sits
underneath. Every rental and return is also written to **Dashboard → Activity**.

Rental settings are under **Settings → Renting**:
* on/off
* rental length
* price (0 = free)
* currency symbol
* how many discs one person can have at once
* the pickup/payment instructions shown to renters

**The Play pop-up** works in the Jellyfin web app and in the desktop and Android/iOS apps that are
built on it. It plugs into the web app's own pre-play hook (the one its "Are you still watching?"
prompt uses). The plugin adds itself to the web app as it's served; no files are changed on disk.
Apps with their own interface (Android TV, Roku, Swiftfin, etc.) still play the title card, and
their users can rent from the rental page. Turn the pop-up off under **Settings → Renting** if you prefer.

Payments aren't processed: you collect them however you like (cash, Venmo, ...) and tick **Paid**.

Rules the plugin enforces:
* one person per disc at a time
* the per-person limit
* only the renter (or an admin) can return a rental
* a disc that's rented out can't be removed from the shelf

The renter API (any signed-in user):

| Method | Path | |
| --- | --- | --- |
| GET | `/DiscShelf/RentPage?itemId=…` | The rental page (HTML) |
| GET | `/DiscShelf/Rentals/Page?itemId=…` | Terms, the disc's availability, your rentals, the catalog |
| POST | `/DiscShelf/Rentals` | `{ "ItemId" or "DiscId", "Note" }` to rent it now |
| POST | `/DiscShelf/Rentals/{id}/Return` | Return your rental (admins: any rental) |

Admin only: `GET /DiscShelf/Rentals` (all rentals) and `POST /DiscShelf/Rentals/{id}/Paid` (`{ "Paid": true }`).

## Digital copies

Set a disc's format to **Digital** (when adding it, or on its shelf card). A **Streaming service**
picker then appears, along with an optional **link** to the movie on that service:

* Movies Anywhere
* Apple TV
* Prime Video
* Fandango at Home
* YouTube
* Google Play
* Netflix
* Disney+
* HBO Max
* Hulu
* Other (paste a link)

Digital copies are never rented. When someone presses **Play**, or opens the rental page, they get a
**"Watch on Apple TV"** (etc.) button instead, and the movie page's link reads
**Watch digital copy**.

Without a link, the button opens the service's search for the title (Apple TV, Prime Video,
YouTube, Google Play and Netflix) or the service's home page (the others). Paste the movie's
address on the service to send people straight to it.

The default service for new digital copies is under **Settings**. A disc that's rented out can't be
switched to Digital until it's returned.

## Trailers

Jellyfin's own trailer player tries only the **first** YouTube trailer TMDb lists. Many studio
trailers don't allow playback outside youtube.com, so you get **"Playback Error: Requested video is
not allowed to be played in embedded players"** even when other trailers would work.

Disc Shelf replaces the **Trailer** button in the web app (for every movie, not just discs) with a
sturdier player:
* The server asks YouTube which trailers can actually be embedded, and skips the ones that can't,
  or that have been removed.
* The embed sends the referrer YouTube requires (Jellyfin's page normally sends none).
* There's **Previous / Next** to switch trailers, and **Open on YouTube** as a fallback.
* If none of a movie's trailers can play, it says so instead of showing an error.

Local trailer files still use Jellyfin's normal player. Turn this off under
**Settings → Use Disc Shelf's trailer player**.

## Troubleshooting: rent pop-up or trailer player not working

The rent pop-up and the trailer player are a small add-on that Disc Shelf adds to Jellyfin's web
app. The top of the **Disc Shelf** dashboard page runs a self-test in your browser:

* ✅ **Server adds the add-on to the web app**: if this fails, restart Jellyfin and check its log for "Disc Shelf".
* ✅ **This browser received the web app with the add-on**: if this fails, something between Jellyfin
  and your browser serves its own copy of the web app (a caching reverse proxy or CDN such as
  Cloudflare, or a separately hosted web client). Bypass or clear that cache for `/web/index.html`
  and `/web/config.json`.
* ✅ **Add-on script ran in this browser**: if this fails, reload with Ctrl+Shift+R. Otherwise a
  browser extension or a reverse proxy is blocking `DiscShelf/ClientScript`.
* ✅ **Jellyfin's web app loaded the add-on** and ✅ **Trailer button uses Disc Shelf's player**.

After updating the plugin, restart Jellyfin and reload open Jellyfin tabs (Ctrl+Shift+R).

## API

Everything on the page goes through an admin-only REST API, which also works for scripting
(send an admin API key in the `Authorization: MediaBrowser Token="..."` header):

| Method | Path | Body / query |
| --- | --- | --- |
| GET | `/DiscShelf/Status` | Shelf folder, libraries, formats, whether a TMDb key is set |
| GET | `/DiscShelf/Search?query=Alien 1979` | Search results |
| GET | `/DiscShelf/Discs` | Your shelf, with each disc's Jellyfin item id |
| POST | `/DiscShelf/Discs` | `{ "Title", "Year", "TmdbId", "ImdbId", "Format", "Location", "Upc", "RuntimeMinutes", "TrailerUrl" }` (only `Title` or `TmdbId` is required) |
| POST | `/DiscShelf/Discs/Bulk?scan=true` | `{ "Lines": ["Alien (1979)", ...], "Format", "Location" }` |
| POST | `/DiscShelf/Discs/{id}` | Any of `Format`, `Location`, `Upc`, `RuntimeMinutes`, `TrailerUrl` |
| DELETE | `/DiscShelf/Discs/{id}` | |
| POST | `/DiscShelf/Repair` | Re-create missing files, re-attach the library, rescan |

The shelf list and the rentals are stored in `plugins/Jellyfin.Plugin.DiscShelf/shelf.json` and `rentals.json` inside Jellyfin's data folder.

## Good to know

* Pressing Play on a disc counts as watching it, like any movie. Mark it unplayed again if
  that matters to you.
* Trailers are YouTube links, played through Jellyfin's built-in trailer player. Nothing is
  downloaded.
* If the title card can't draw text (some minimal ffmpeg builds have no fonts), the plugin falls
  back to a plain card.
* The `[tmdbid-…]` part of a folder name is what Jellyfin uses to identify the movie. Don't rename
  the folders by hand.
