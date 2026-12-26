# Glossary

The agreed name for every concept in this plugin. The UI, the docs, messages, and code use these words and no others.

* Use the **Term** in the UI, the docs, and messages.
* The **In Code** column names the type or member that holds it, when the code name differs.
* Never use a word from the **Not** column for the concept.
* Add a term here before it appears anywhere else. Rename it here first when it changes, then everywhere in the same commit.

## The Page

| Term | Meaning | In Code | Not |
| :--- | :--- | :--- | :--- |
| Tool | One entry in the YouTube page's sidebar, with its own page. **Dashboard**, **Download**, **Import**, **Settings**, and **Troubleshooting** | `getTools` | Tab, page, section |
| Dashboard | The first tool, whose cards sum up the queue, the downloaded files, the libraries, and the approved users | `youtubeaudio_dashboard` | Overview, home |
| Troubleshooting | The tool that holds **Reset queue** and **Reset cache** | `youtubeaudio_troubleshooting` | Maintenance, advanced |

## The Dashboard

| Term | Meaning | In Code | Not |
| :--- | :--- | :--- | :--- |
| Pending | A downloaded file the library does not have yet, on the **Import** card | `LabelPending` | New, waiting |
| Duplicate | On the **Import** card, a downloaded file whose song the library already has | `LabelDuplicate` | In library, exists |
| Idle | The pill on a card with nothing to do | `StatusIdle` | Empty, none |
| Ready | The pill on **Import** while files wait, and on **Music library** while a library is picked | `StatusReady` | OK, good |
| Not set | The pill on **Music library** while no library is picked | `StatusNotSet` | Missing, error |
| On, Off | The pill on **Approved users**, on while any user is approved | `StatusOn`, `Off` | Enabled, disabled |
| Approved | A user who is not an administrator and may queue downloads | `ApprovedUserIds`, `ApprovedVideoUserIds` | Allowed |
| Administrators | The users who may always queue songs | `IsAdministrator` | Admins |
| Others | The users who may not queue songs | `LabelOthers` | Rest |

## Sources

| Term | Meaning | In Code | Not |
| :--- | :--- | :--- | :--- |
| Source | Where songs come from, picked with a card in **Download** | `IPlaylistSource` for an export, `QueueItem.Source` | Provider, origin |
| YouTube URL | A YouTube video or playlist link to queue | `QueueUrlRequest.Url` | Link field, address |
| Playlist export | A file the Music app or Exportify wrote, uploaded in **Download** | `PlaylistImportRequest` | Playlist file, dump |
| Apple Music | Playlist and library exports from the Music app | `AppleMusicPlaylistSource`, `AppleMusicLibrarySource` | iTunes |
| Spotify | Playlist exports written by Exportify | `SpotifyPlaylistSource` | |
| Replace a song | Swaps a library song's audio for a different YouTube upload | `ReplaceSongRequest` | Redownload, overwrite |
| Replacement | A queue item that overwrites a library song's file when imported | Source `replace` | Fix, swap |

## Audio and Video

| Term | Meaning | In Code | Not |
| :--- | :--- | :--- | :--- |
| Audio, Video | What a YouTube link downloads as, picked with a large button in **Download** and the user page, and a pill in **Import** | `MediaKind` | Music mode, type |
| Song | An audio download, filed in the music library | `MediaKind.Audio` | Track, audio file |
| Video | A video download, filed in the video library | `MediaKind.Video`, `VideoInfo` | Movie, clip |
| Quality | The highest picture height to download | `VideoOptions.MaxHeight` | Resolution |
| File type | MP4, MKV, or WebM | `VideoContainer` | Container, format |
| Video name | The title as one safe name, shared by the video's folder and its files | `VideoName`, `VideoDestination` | File name, path |
| Poster | A frame of the video cropped to 16:9, saved as `-poster.jpeg` | `SaveVideoPoster`, `DownloadService.SavePosterAsync` | Thumbnail, cover |
| Duplicate video | A video whose name the queue or the video library already has | `QueueResult.Duplicates`, `ReplaceDuplicateVideos` | Copy, conflict |
| Watched playlist | A YouTube playlist whose new videos are downloaded | `PlaylistWatch`, `PlaylistWatchService` | Subscription, follow |
| Import automatically | Imports a download once it finishes, with one switch for each kind and one more for approved users' | `AutoImportService` | Auto-add |

## The Queue

| Term | Meaning | In Code | Not |
| :--- | :--- | :--- | :--- |
| Queue | The songs waiting to download, downloading, downloaded, or failed, in **Queue** | `QueueDatabase` | List, backlog |
| Queue item | One song in the queue, drawn as a media card with its status and **Change link** | `QueueItem`, `renderQueueRow` | Job, task, entry |
| Status cards | The cards above the queue in **Queue**, one per status with its count, that each show only songs with that status. The **Dashboard** cards are status cards too, each with a pill and a chart | `QUEUE_STATES`, `createStatusCardGrid` | Count cards, tiles, filters |
| Download | Turns a queued song into an audio file in the download cache with yt-dlp | `DownloadService` | Fetch, rip |
| Match | The YouTube upload a playlist track downloads from, found when it downloads | `YouTubeMatcher` | Hit, result |
| Check match | The badge on a queue item whose match is worth a look, with its note | `MatchNote` | Warning, low confidence |
| Change link | Points a queue item at a different YouTube upload, keeping its details | `POST Queue/{id}/Url` | Edit URL, relink |
| Cancel downloads | Stops the running batch. Songs not finished stay queued | `POST Queue/Cancel` | Abort, stop all |
| Library single | A single already in the library that a queued album version replaces on import | `ReplacesFiles`, `ReplacesFileCount` | Duplicate, old file |

### Statuses

| Term | Meaning | In Code |
| :--- | :--- | :--- |
| Queued | Waiting to download | `QueueStatus.Queued` |
| Downloading | Being downloaded now | `QueueStatus.Downloading` |
| Downloaded | In the download cache, ready to import | `QueueStatus.Downloaded` |
| Imported | Filed in the library, and shown in neither **Download** nor **Import** | `QueueStatus.Imported` |
| Error | Failed, with the reason on the row | `QueueStatus.Error` |

The [public queue](../docs/PublicQueue.md) names each status for any signed in user. Its pills read **Waiting**, **Downloading**, **Downloaded**, and **Failed**.

| Status | Public queue badge | In Code |
| :--- | :--- | :--- |
| Queued | Waiting to download | `DownloadService.GetPublicQueue` |
| Downloading | Downloading | `DownloadService.GetPublicQueue` |
| Downloaded | Downloaded, not yet added | `DownloadService.GetPublicQueue` |
| Error | Could not be downloaded | `DownloadService.GetPublicQueue` |

## Importing

| Term | Meaning | In Code | Not |
| :--- | :--- | :--- | :--- |
| Import | Files downloaded songs into the music library | `LibraryService`, `POST Import` | Move, publish |
| Downloaded file | A downloaded song in **Import**, before it is imported | `QueueItemDto` | Staged file, track |
| Tags | The title, artist, album, and other details written into a file | `TagUpdateRequest` | Metadata fields, ID3 |
| Bulk updates | Copies filled fields into every selected file | | Batch edit, mass edit |
| Featured artists | Artists credited with "feat." on a song | `FeaturedArtist` | Feat. Artists, guests |
| Cover | The picture embedded in a file | `HasCover`, `Downloads/{id}/Cover` | Artwork, thumbnail. **Album art** names the Settings section for generated covers |
| Generate cover | The wand that draws a cover from the album's text and colors | | Auto cover, placeholder art |
| Set cover | The button under a file's cover that picks a picture, reading **Replace** once the file has one | `createCoverPicker` | Upload art, change image |
| In library | The badge on a downloaded file whose song the library already has. The Dashboard's **Import** card counts these files as **Duplicate** | `InLibrary` | Exists |
| Duplicate | A file whose name an import would reuse in the library | `ReplaceDuplicates` | Clash, conflict |
| Catalog lookup | Fills a song's details from Apple's public catalog | `AppleCatalogClient`, `CatalogMatcher` | Metadata provider, scrape |

## Playlists

| Term | Meaning | In Code | Not |
| :--- | :--- | :--- | :--- |
| Playlist import | A Jellyfin playlist that fills as an export's songs reach the library | `PlaylistTarget` | Playlist sync, tracked playlist |
| Playlist owner | The user who owns the private playlist an import makes | `PlaylistImportRequest.UserId` | Playlist user |
| Playlist imports in progress | The list of playlist imports still filling | `GET Playlists` | Targets |

## Settings

| Term | Meaning | In Code | Not |
| :--- | :--- | :--- | :--- |
| Target library | The music library imports are filed into | `MusicLibraryId` | Destination library |
| Target video library | The home video library videos are filed into | `VideoLibraryId` | Movie library |
| Video library path | The folder in that library videos are filed under | `VideoLibraryPath` | Output folder |
| Extras | The Settings section for what is saved with each video | `SaveVideoNfo`, `SaveVideoPoster`, `VideoSubtitles` | Add-ons |
| Sponsored parts | What SponsorBlock found, kept, marked as chapters, or removed | `SponsorBlockMode` | Ads |
| Library path | The folder in that library imports are filed under | `MusicLibraryPath` | Root, output folder |
| Download format | Opus, MP3, or M4A | `AudioFormat` | Codec, file type |
| Album art | The Settings section that sets a generated cover's text lines and **Colors from** | `GeneratedCoverText`, `GeneratedCoverTextOrder`, `GeneratedCoverColors` | Cover settings |
| Download cache | The folder downloaded files wait in until they are imported | `QueueDatabaseProvider.GetAudioCacheDirectory` | Staging, temp |
| Cache directory override | A folder for the download cache instead of the Jellyfin data folder | `CacheDirectoryOverride` | Cache path |
| Approved users | Users who may queue audio, video, or both from the user page, set in Approved users under Audio and Video in Settings | `ApprovedUserIds`, `ApprovedVideoUserIds` | Allowed users, whitelist |
| User page | The page at `/youtube`, which can be installed as an app, where approved users queue links | `youtubeaudio_download_public.html` | Public download page, portal |
| Public queue | The read only queue at `/YouTube/Queue` for any signed in user | `youtubeaudio_queue_public.html`, `PublicQueueItem` | Status page, queue viewer |
| Playlist limit | The most videos an approved user can queue from one playlist link | `MaxPublicPlaylistItems` | Cap, max items |
| yt-dlp | The downloader the plugin fetches and keeps up to date | `ToolDownloads`, `YtDlpRunner` | youtube-dl, the tool |
| Deno | The JavaScript runtime yt-dlp needs for YouTube | `ToolDownloads` | Node |
| yt-dlp path override | The user's own yt-dlp, used instead of the plugin's copy | `YtDlpPath` | Custom binary |
| Update yt-dlp | Updates yt-dlp and Deno now instead of at the next check | `POST UpdateYtDlp` | Upgrade, refresh tools |

## Housekeeping

| Term | Meaning | Not |
| :--- | :--- | :--- |
| Reset queue | Clears the queue and deletes the cached files of every item not yet imported | Wipe, purge |
| Reset cache | Deletes every file in the download cache and clears the queue | Clear all, nuke |
| Server log | Jellyfin's log files | Debug log |
