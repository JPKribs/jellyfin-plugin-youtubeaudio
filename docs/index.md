# YouTube Audio

![YouTube Audio](assets/logo.png){ width="160" }

YouTube Audio is a Jellyfin plugin to download audio tracks from YouTube URLs or playlists. Once downloaded, files are tagged using internal metadata and imported into a local Jellyfin music library.

## How it works

YouTube Audio lets you paste a YouTube video or playlist URL, download the audio using [yt-dlp](https://github.com/yt-dlp/yt-dlp), tag each track with metadata, and import the files directly into your Jellyfin library.

yt-dlp and the [Deno](https://deno.com) JavaScript runtime it needs for YouTube are downloaded into the plugin folder automatically, including in the official Jellyfin Docker image, and yt-dlp is kept up to date. You can point to your own yt-dlp instead in [Settings](Settings.md).

The plugin is one page in the Jellyfin dashboard menu, **YouTube Audio**. Its sidebar lists five tools, and each opens in place.

| Tool | What it does |
| :--- | :--- |
| [Dashboard](Dashboard.md) | Shows how the queue, the downloaded files, and the music library stand |
| [Download](Download.md) | Queues songs and downloads them |
| [Import](Import.md) | Tags downloaded files and files them into the library |
| [Settings](Settings.md) | Sets where songs go and how they are downloaded |
| [Troubleshooting](Troubleshooting.md) | Resets the queue or the download cache |

Downloads that YouTube temporarily refuses are retried automatically, and a failed item can be retried by selecting it in [Download](Download.md) and clicking **Download**. Downloaded files are organized into Jellyfin's expected directory structure automatically.

Next: [Installation](Installation.md).
