# Import

Review your downloaded songs and videos and bring them into your libraries.

![Import](screenshots/Import.png)

The **Audio** and **Video** pills switch between downloaded songs and videos, each with its count. They are hidden while only one kind is on and nothing of the other waits.

## Songs

1. Each downloaded file has its own panel.
    * The header holds the file's checkbox and title, then its size, an **In library** badge when your library already has the song, the wand that generates a cover, and the save button.
    * The cover sits at the left, with **Set cover**, or **Replace** once the file has a cover, under it.
    * The fields sit beside the cover in three rows. **Title** and **Track**, then **Artist**, **Album artist** and **Featured artists**, then **Album**, **Genre** and **Year**. **Artist** and **Album** suggest names already in your library as you type.
    * The player runs across the full width at the bottom of the panel.
    * On a tablet the cover moves above the fields, and on a phone each field takes its own line.
2. To listen to a file before you tag it, click the play button in its player. The seek bar and the time sit beside it, and starting one file pauses any other.
3. To apply the same details to several files at once, fill in the fields under **Bulk updates**, select the files, and click **Apply to selected**.
4. To add or replace a file's cover, click **Set cover** or **Replace** under it, or drop a picture on it. A cover can be replaced but not removed. To give several files the same cover, choose it under **Cover** in **Bulk updates**, select the files, and click **Set cover on selected**. Pictures are cropped to a centered square of at most 1200 pixels. Choosing an album your library already has takes that album's cover.
5. For an album with no art, click the wand in the panel's header to generate a cover. It is a soft blend of three colors drawn from the album name, with the name in the middle. **Album art** in [Settings](Settings.md#album-art) sets which text it shows and what its colors are drawn from.
6. Save each file's changes with the save button in its header before you import. The button turns orange while a file has unsaved changes.
7. Select the files you want to import, with their checkboxes or **Select all**, and click **Import**. A selected file shows the accent color on the outline and header of its panel. **Delete** deletes the selected files from the download cache after you confirm, and the refresh icon at the end of that bar reads the list again.

### Where songs go

Metadata is written directly to the audio files. On import, files are copied into your music library directory following Jellyfin's expected structure:

```
<library path>/Artist/Album (Year)/Song.ext
```

Before a file is filed, its artists are tidied. A joint credit such as "Yo-Yo Ma & Kathryn Stott" is stored as separate artists (the album files under the first), while names Apple or your library know as one act, like "Katia & Marielle Labèque", stay whole. Artists already in your library keep the library's spelling, so "LANG LANG" is filed as "Lang Lang".

Existing artist and album folders are reused when the names differ only in case, punctuation or year: "WIENER PHILHARMONIKER" files under "Wiener Philharmoniker", and "GoLdBeRg Variations (1982)" joins "Goldberg Variations (1981)" and takes its name and year. File and folder names avoid characters that network shares and Windows reject (a ":" becomes " - ") and are kept to 100 characters.

Imported files leave the list and the queue.

## Videos

![Import videos](screenshots/Import-Video.png)

1. Choose **Video**. Each downloaded video has its own panel with its poster beside **Title**, **Date**, and **Description**. Its header shows the file type, quality, length, size, and any subtitle languages.
2. Click the poster to watch the video before you import it. A browser that cannot play the file type says so.
3. Change **Title** to change the video's name in the library. The line under the fields shows where it is imported to.
4. Save a video's changes with the save button in its header.
5. Select the videos and click **Import**. Unsaved changes to the selected videos are saved first.

### Where videos go

Each video gets a folder with its name, directly in the video library. The folder holds the video and the files that belong to it, as [Settings](Settings.md#extras) chooses.

```
<video library path>/Clair de lune/Clair de lune.mp4
<video library path>/Clair de lune/Clair de lune.nfo
<video library path>/Clair de lune/Clair de lune-poster.jpeg
<video library path>/Clair de lune/Clair de lune.en.srt
```

The poster is a frame of the video, cropped to 16:9. The video is moved into the library, never copied, so it does not take up space twice.

A video whose name the library already has shows **In library**. Importing it replaces the one in the library when **Replace duplicate videos** is on in [Settings](Settings.md#video-import), and otherwise leaves it in the list. Two videos with the same name in one import never replace each other.

## Import automatically

**Import automatically** in [Settings](Settings.md) imports each song or video once it downloads, with the details found for it, so it never waits here. Songs and videos have one switch each, and what approved users queue has its own. A download that cannot be imported, such as a duplicate, waits here.

Next: [Watch](Watch.md).
