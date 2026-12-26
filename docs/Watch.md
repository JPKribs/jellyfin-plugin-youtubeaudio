# Watch

Download what is added to a YouTube playlist, without queueing it yourself.

![Watch](screenshots/Watch.png)

## Watch a playlist

1. Click **Watch playlist**.
2. Paste the link of a public or unlisted YouTube playlist into **Playlist link**. A channel, a mix, or a single video is refused.
3. Leave **Name** blank to use the playlist's own name.
4. Choose **Audio** or **Video**. Songs go to the music library and videos to the video library. The same playlist can be watched once as each.
5. Turn on **Download what is already in it** to download the whole playlist now. When it is off, only what is added later is downloaded.
6. Click **Save**.

## The list

Each watched playlist shows whether it is **On**, **Off**, or has an **Error**, when it was last checked, and how many new songs or videos that check queued.

| Button | What it does |
| :--- | :--- |
| **Check now** | Checks the playlist without waiting for the scheduled task |
| **Disable** or **Enable** | Stops checking the playlist and keeps it in the list, or starts again |
| **Edit** | Changes its link, name, or kind |
| **Delete** | Stops watching it. What it downloaded stays |

What is added while a playlist is off downloads at the first check after it is on again. A playlist YouTube does not give shows the reason, and nothing it already dealt with downloads again when it returns.

## When playlists are checked

The **Check watched YouTube playlists** scheduled task checks every playlist that is on, once a day. Change its schedule in **Dashboard > Scheduled Tasks**, under **Maintenance**.

New songs and videos download at once. They wait in [Import](Import.md) unless **Import automatically** is on for their kind in [Settings](Settings.md). A video whose name is taken is left out, as [Duplicate videos](Download.md#duplicate-videos) explains, and is not tried again.

Next: [Dashboard](Dashboard.md).
