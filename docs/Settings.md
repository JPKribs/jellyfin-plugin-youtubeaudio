# Settings

Configure the plugin before your first download.

![Settings](screenshots/Settings.png)

Each section inside a group saves on its own. The full width **Save** at the end of a section saves only that section. The line above it says when the section has unsaved changes, and whether the save worked.

**Settings** has three groups, **Audio**, **Video**, and **System**. Each opens with a click on its title and holds its own sections, which open the same way. The icon of **Audio** and **Video** is green while that kind is on and gray while it is off. **Enable audio** and **Enable video** turn each kind on or off, and save as soon as you select them. Audio is on and video is off until you change them. A kind that is off shows no settings, cannot be downloaded by anyone, and its watched playlists are not checked. Its library, queue, and settings stay.

## Audio

### Music library

Choose your Jellyfin music library under **Target library**. **Library path** fills in with that library's first folder, and you can change it. Imported files are placed in this folder, organized as follows.

```
<library path>/Artist/Album (Year)/Song.ext
```

!!! important
    Jellyfin must have write access to this directory to copy the audio into it.

### Audio format

Choose the format songs download as under **Download format**.

| Format | Notes |
| :--- | :--- |
| Opus (.opus) | Best quality at smaller file sizes |
| MP3 (.mp3) | Widest compatibility |
| M4A (.m4a) | Well suited for Apple devices |

### Song import

**Replace duplicate files** decides whether importing a song that is already in the library overwrites the existing file or skips it, leaving the duplicate in the download cache. A file with the same name counts as a duplicate unless both songs carry track numbers and they differ: a different song that shares its title with one on the same album, like a second "Interlude" with its own track number, is imported beside it as "Title (2).ext" and never overwrites it. A re-download of the same song from another upload is still a duplicate.

* **Import automatically.** Imports each song once it downloads, with the details found for it. When off, songs wait in [Import](Import.md). It is off by default, and also covers [watched playlists](Watch.md).
* **Look up song details on Apple Music.** Each download is looked up in Apple's public music catalog (no account needed) to fill in its title, album, album artist, release year, track and disc numbers and genre. Only a confident match is used: the artist must match and the length must agree. Anything you entered when queueing the song is kept, and playlist imports keep their export's details.
* **Embed cover art.** The album cover from Apple's catalog (as a 1200 × 1200 square) is added to each downloaded file, so Jellyfin shows it.

A catalog lookup or a cover larger than 10 MB is skipped, and the song downloads without it.

### Album art

These settings shape the cover the wand in [Import](Import.md) generates for an album with no art.

* The text list sets which lines the cover shows, top to bottom. Turn **Album name**, **Artist name** and **Year** on or off, and move a line up or down with the arrows beside it. Only **Album name** is on by default.
* **Colors from** sets what the colors are drawn from, **Album**, **Album and year**, or **Album artist and year**. The same values always give the same colors.

### Approved users for audio

Turn on the users who may queue songs from the [user page](ApprovedUserDownloads.md). Administrators are not listed, since they can always use it.

**Import approved users' downloads automatically**, shown once a user is approved, imports the songs they queue once they download. When off, those songs wait in [Import](Import.md) for an administrator, even while **Import automatically** is on.

## Video

### Video library

Choose a Jellyfin home video library under **Target video library**. **Video library path** fills in with that library's first folder, and you can change it. Every video goes in this folder, in a folder of its own.

```
<video library path>/Video name/Video name.ext
```

### Video format

**Quality**, **File type**, **Video codec**, and **Audio codec** set how videos download. [Download](Download.md#video-options) can change them for one link. H.264 with AAC in an MP4 plays on nearly everything, so it is the default. YouTube has H.264 only up to 1080p, so a higher quality downloads as VP9 or AV1.

### Video import

* **Import automatically.** Imports each video once it downloads, with the details from YouTube. When off, videos wait in [Import](Import.md#videos). It also covers [watched playlists](Watch.md).
* **Replace duplicate videos.** When off, a video whose name the library already has is not queued. When on, it is queued, and importing it replaces the one in the library.

### Extras

* **Save video details.** Saves the title, description, date, and channel in an NFO file that Jellyfin reads.
* **Save poster.** Saves a frame of the video, cropped to 16:9, as its picture in Jellyfin.
* **Embed chapters.** Adds the video's chapters to the file.
* **Subtitles.** Saves none, those uploaded by the channel, or YouTube's automatic ones when there are none uploaded. **Subtitle languages**, shown once subtitles are on, lists the languages to save.
* **Sponsored parts.** Keeps them, marks them as chapters, or removes them, using the viewer reports of [SponsorBlock](https://sponsor.ajay.app).

A video whose extras cannot be downloaded is still kept, with a note in [Import](Import.md#videos).

### Approved users for video

Turn on the users who may queue videos from the [user page](ApprovedUserDownloads.md). A user can be approved for audio, video, or both. **Import approved users' downloads automatically** works as it does for audio.

## System

### Cache directory

By default, downloaded files are cached in the Jellyfin data directory. Override this if you need a specific staging location.

### Playlist limit

**Playlist limit** caps how many videos an approved user can queue from one playlist link (200 by default). A larger playlist is refused with a message asking them to have an administrator add it. Set it to 0 for no limit. Administrators and watched playlists are never limited.

### yt-dlp

The plugin downloads [yt-dlp](https://github.com/yt-dlp/yt-dlp) and the [Deno](https://deno.com) JavaScript runtime that yt-dlp needs for YouTube into the plugin folder the first time they are needed, from their official GitHub releases. Both are kept up to date. Every 12 hours, before a download starts, the plugin checks for newer releases and replaces its own copies. Every file is checked against the SHA-256 checksum published with its release before it is made executable, `SHA2-256SUMS` for yt-dlp and `.sha256sum` for Deno. A file that does not match is deleted and never run, and the error says so.

* **yt-dlp path override.** Set an absolute path (for example `/opt/homebrew/bin/yt-dlp`) to use your own yt-dlp instead. The plugin then never downloads or replaces yt-dlp, and **Update yt-dlp** runs that binary's own updater (`yt-dlp -U`). A system yt-dlp is otherwise only used when the plugin's own copy cannot be downloaded. A Deno installed on the system is used when the plugin has no copy of its own, and is never updated by the plugin.
* **Update yt-dlp.** Updates yt-dlp and the plugin's Deno right away instead of waiting for the next check. It sits above the section's **Save**, and its result shows on the line above **Save**. It waits for running downloads, so cancel them in [Queue](Queue.md#cancel-downloads) to update now.
* **Update yt-dlp scheduled task.** Does the same on a schedule. It has none until you give it one in **Dashboard > Scheduled Tasks**, under **Maintenance**.

Next: [Download](Download.md).
