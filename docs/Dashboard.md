# Dashboard

See how the queue, the downloaded files, and the libraries stand.

![Dashboard](screenshots/Dashboard.png)

## Read the cards

**Dashboard** is the first tool in the YouTube sidebar. It only reads, so nothing on it changes the queue or a setting. Each card has a status pill, a number, and a chart.

| Card | Number | Chart | Status |
| :--- | :--- | :--- | :--- |
| **Queue** | Songs and videos queued, downloading, or failed | One bar each for **Queued**, **Downloading**, **Downloaded**, and **Error** | **Error**, **Downloading**, **Queued**, or **Idle** |
| **Import** | Downloaded songs and videos ready to import | One bar split into **Pending** and **Duplicate**, the files the library already has | **Ready** or **Idle** |
| **Watched playlists** | Playlists in [Watch](Watch.md) | One bar split into **On**, **Error**, and **Off** | **On**, **Error**, or **Off** |
| **Music library** | Songs in the library the plugin imports into | One bar split into **Songs**, **Albums**, and **Artists** | **Ready** or **Not set** |
| **Video library** | Videos in the home video library the plugin imports into | One bar split into **Videos** and **Folders** | **Ready** or **Not set** |
| **Approved users** | Users approved for audio, video, or both | One bar split into **Approved**, **Administrators**, and **Others** | **On** or **Off** |

The **Queue** card shows **Error** while any download has failed. A card that could not be read shows **Error** with a dash for its number, and the other cards still draw. A library card shows only while its kind is on in [Settings](Settings.md).

## Open a tool from a card

Select a card to open the tool behind it.

| Card | Opens |
| :--- | :--- |
| **Queue** | [Queue](Queue.md) |
| **Import** | [Import](Import.md) |
| **Watched playlists** | [Watch](Watch.md) |
| **Music library** | [Settings](Settings.md#music-library) |
| **Video library** | [Settings](Settings.md#video-library) |
| **Approved users** | [Settings](Settings.md) |

Next: [Troubleshooting](Troubleshooting.md).
