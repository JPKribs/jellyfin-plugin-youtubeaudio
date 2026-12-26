# YouTube

![YouTube](assets/logo.png){ width="160" }

YouTube is a Jellyfin plugin to download audio and video from YouTube links and playlists. Songs are tagged and imported into a music library, and each video gets a folder of its own in a home video library.

## How it works

Paste a YouTube video or playlist link, choose audio or video, and the plugin downloads it with [yt-dlp](https://github.com/yt-dlp/yt-dlp). Review the details, then import the files into your Jellyfin libraries.

yt-dlp and the [Deno](https://deno.com) JavaScript runtime it needs for YouTube are downloaded into the plugin folder automatically, including in the official Jellyfin Docker image, and yt-dlp is kept up to date. You can point to your own yt-dlp instead in [Settings](Settings.md).

The plugin is one page in the Jellyfin dashboard menu, **YouTube**. Its sidebar lists seven tools, and each opens in place.

| Tool | What it does |
| :--- | :--- |
| [Dashboard](Dashboard.md) | Shows how the queue, the downloaded files, and the libraries stand |
| [Download](Download.md) | Queues songs and videos |
| [Queue](Queue.md) | Downloads what is queued and shows how it stands |
| [Import](Import.md) | Edits downloaded songs and videos and files them into the libraries |
| [Watch](Watch.md) | Downloads what is added to YouTube playlists |
| [Settings](Settings.md) | Sets where songs and videos go and how they are downloaded |
| [Troubleshooting](Troubleshooting.md) | Resets the queue or the download cache |

Downloads that YouTube temporarily refuses are retried automatically, and a failed item can be retried by selecting it in [Queue](Queue.md) and clicking **Download**. Downloaded files are organized into Jellyfin's expected directory structure automatically.

Next: [Installation](Installation.md).
