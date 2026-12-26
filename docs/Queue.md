# Queue

Download what is queued and see how it stands.

![Queue](screenshots/Queue.png)

The queue lists every song and video that is not yet imported. Each one is a card with a music note or a film icon, its title, and a second line with its source and YouTube link. A playlist track shows its artist before the title, and "YouTube match is found when downloaded" until its upload is matched. Its status badge and the **Change link** button sit at the top right of the card.

* The status cards above the queue are **Queued**, **Downloading**, **Downloaded** and **Error**, each with its count. Click a card to show only downloads with that status, and click it again to show them all. Several cards can be on at once.
* The **Audio** and **Video** pills show only one kind.
* A video shows how much of it has downloaded beside **Downloading**.
* **Search queue** finds songs and videos by title, artist or link.
* Select songs and videos with their checkboxes, or with **Select all**, then click **Download** to download them or **Delete** to remove them. A failed one downloads again when you select it and click **Download**.
* The refresh icon at the end of the bar with **Select all** reads the queue again. The queue also refreshes every few seconds while something downloads.
* A failed song shows its reason in red on its card. A song worth checking shows a **Check match** badge and a note, and a song that replaces a library single says "Replaces the single in the library when imported."

A download waits in [Import](Import.md), or goes straight to its library when **Import automatically** is on in [Settings](Settings.md).

## Cancel downloads

While downloads are running, **Cancel downloads** appears beside **Search queue**. It stops yt-dlp, deletes the partial files of what it was downloading and puts it back in the queue. Songs and videos that had not started stay queued, so you can start them again later. Use it, for example, to stop a large playlist so you can run **Update yt-dlp** in [Settings](Settings.md#yt-dlp).

## Playlist imports

**Playlist imports in progress** lists each Jellyfin playlist that fills as its songs reach the library. [Download](Download.md#import-a-playlist-from-another-service) explains how to start one.

Next: [Import](Import.md).
