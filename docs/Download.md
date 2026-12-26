# Download

Queue audio and video.

Choose one of the large **Audio** and **Video** buttons at the top. They show while both kinds are on in [Settings](Settings.md). Video is off until you turn on **Enable video** there. Audio comes from YouTube, Apple Music or Spotify, and can replace a song you already have. Video comes from a YouTube link. The page remembers the last one you used.

![Download](screenshots/Download.png)

## Queue a YouTube link

1. Choose **Audio** or **Video** in **Download**.
2. For audio, choose **YouTube**.
3. Paste a link into **YouTube URL**.
4. Click **Queue** to add it to the queue. A playlist link adds each of its videos.
5. Click **View the queue** to open [Queue](Queue.md), where they download.

Only `youtube.com`, `www.youtube.com`, `m.youtube.com`, `music.youtube.com` and `youtu.be` links are accepted, and a link containing spaces or quotes is refused.

### Video options

![Download a video](screenshots/Download-Video.png)

**Video** shows these fields. They start from [Settings](Settings.md#video-format) and apply to the link you queue.

| Field | What it does |
| :--- | :--- |
| **Quality** | The highest quality to download, from 360p to 4K. A video without it downloads at the next one down |
| **File type** | MP4, MKV, or WebM. WebM holds only VP9, AV1, and Opus |
| **Video codec** | H.264, VP9, or AV1 when YouTube has it at that quality, or the best available |
| **Audio codec** | AAC or Opus |

A video link can be a single video, a playlist, or a channel. A link to one video inside a playlist queues the whole playlist, the same as for audio.

### Duplicate videos

A video whose name is taken is not queued. A name is taken while another video in the queue has it, or while the video library has a folder with that name, whatever its case. A single video is refused with its name, and a playlist queues the rest and says how many it left out.

Turn on **Replace duplicate videos** in [Settings](Settings.md#video-import) to queue a video the library already has. Importing it then replaces the one in the library.

## Import a playlist from another service

1. Choose **Audio** in **Download**, then **Apple Music** or **Spotify**, then export.
    * **Apple Music.** For one playlist, select it in the Music app and choose **File > Library > Export Playlist**, as Unicode Text or XML. For your whole library, choose **File > Library > Export Library**, which lets you pick any of your playlists, or the entire library, in the next step.
    * **Spotify.** Use [Exportify](https://github.com/watsonbox/exportify) to export one playlist as a CSV file, or all of them as a ZIP to pick from in the next step. Playlist names come from the file names. Liked Songs is offered like Apple Music's entire library and does not become a playlist. Spotify's own album cover is embedded, the genre (which Spotify does not export) comes from the Apple Music lookup, and each track's ISRC is used to find its official YouTube upload.
2. Pick the **Playlist owner**. Each imported playlist becomes a private Jellyfin playlist with the same name, owned by that user (choose "Do not create playlists" to only download). Then drop the file on **Playlist export**, or click it to choose the file, and click **Queue playlist**. For a library export, turn off any playlists you do not want and click **Queue selected**. A track in more than one selected playlist is queued once. Every track is added to the queue with its title, artist, album, genre, composer, year and track and disc numbers from the export (and its album artist, from a library or XML export).
    * Album names are cleaned so every edition groups as one album. Labels like "(Deluxe Edition)", "(Remastered)", "(Bonus Track Version)", " - Single" and " - EP" are removed, while ones naming a different recording ("Live", "Orchestral Version") are kept. "feat." artists are moved out of titles and tagged as featured artists.
    * Nothing is queued twice. Songs already in any of your Jellyfin music libraries or the queue are skipped, and the playlist uses your existing copy. Classical movements count when one side names only the movement. An export's "Suite bergamasque, L. 75: III. Clair de lune" uses your "Clair de lune" by the same artist, and the other way round, as long as the lengths agree and the movement is not just a tempo like "Allegro". A song appearing more than once keeps its best version (album, then compilation, then EP, then single). If your library only has a song's single and the import brings its album version, the album version is queued and the single's file is deleted once it is imported.
    * New tracks from an album you already have reuse that album's name and year, so they land in its existing folder.
    * The owner's playlist fills in as songs reach the library. Songs you already have are added straight away, the rest once they are downloaded, imported and scanned. If the owner already has a playlist with that name, only the songs it is missing are added, and its songs are put in the export's order (songs the owner added themselves keep their place). Each import is one time: it finishes once every song is in, or once a song's download fails or is removed. Importing again later simply adds what is new and reorders.
    * **Playlist imports in progress** in [Queue](Queue.md) lists each playlist being filled, with its owner, how many of its songs are in so far, and how many still wait for download or import. **Add library songs** adds songs that are already in the library without waiting for a scan. **Stop**, the button on a playlist's card, stops filling it and keeps the Jellyfin playlist and its songs.
3. Download as usual in [Queue](Queue.md). Each track is matched to a YouTube upload when it downloads, preferring the artist's own channel and an upload close to the track's length. When the regular search only finds music videos of the wrong length (or nothing), YouTube Music's song results are checked too, under the same rules. An upload from another channel is only accepted when its title names the artist, so another performer's recording of the same piece is not picked. For long classical titles ("Suite bergamasque, L. 75: III. Clair de lune"), the movement name is enough to match. A match worth checking (a length difference over 3 seconds, or an upload not from the artist) is marked **Check match** on its queue row with a note, and a track with no acceptable upload is marked as an error.
4. To fix a wrong or failed match, click **Change link**, the link button at the top right of its card in [Queue](Queue.md). Paste the right YouTube link into **YouTube URL** and click **Use link**. The track downloads again from that link and keeps its title, artist, album and other details, and its place in any playlist import. **Change link** is greyed out while the song downloads.

## Replace a song already in your library

If a song reached your library with the wrong audio, choose **Audio** and then **Replace a song** in **Download**, search for the song under **Library song** and select it, paste the right YouTube link into **YouTube URL** and click **Queue replacement**. The new audio downloads with the song's own tags and cover, and importing it in [Import](Import.md) overwrites the song's file in place, so it keeps its place in the library and in playlists.

Next: [Queue](Queue.md).
