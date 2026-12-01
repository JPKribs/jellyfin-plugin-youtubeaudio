# Dashboard

See how the queue, the downloaded files, and the setup stand.

![Dashboard](screenshots/Dashboard.png)

## Read the cards

**Dashboard** is the first tool in the YouTube Audio sidebar. It only reads, so nothing on it changes the queue or a setting. Each card has a status pill, a number, a chart, and one line of detail.

| Card | Number | Chart | Status |
| :--- | :--- | :--- | :--- |
| **Queue** | Songs queued, downloading, or failed | One bar each for **Queued**, **Downloading**, **Downloaded**, and **Error** | **Error**, **Downloading**, **Queued**, or **Idle** |
| **Import** | Downloaded files ready to tag and import | One bar split into **New** and **In library** | **Ready** or **Idle** |
| **Playlists** | Playlist imports being filled | One bar split into **Added** and **Pending** songs | **Filling** or **Idle** |
| **Music library** | The download format | One dot each for **Target library** and **Library path**, green when set and red when not | **Ready** or **Not set** |
| **Approved users** | Approved users | One bar split into **Approved**, **Administrators**, and **Others** | **On** or **Off** |

The **Queue** card shows **Error** while any song has failed, and its detail line counts them. The **Playlists** and **Approved users** cards name their playlists and users in the detail line. The **Music library** card names the library and its path.

A card that could not be read shows **Error** with "Could not be read." The other cards still draw.

## Open a tool from a card

Select a card to open the tool behind it.

| Card | Opens |
| :--- | :--- |
| **Queue** | [Download](Download.md) |
| **Import** | [Import](Import.md) |
| **Playlists** | [Download](Download.md) |
| **Music library** | [Settings](Settings.md#music-library) |
| **Approved users** | [Settings](Settings.md#approved-users) |

Next: [Troubleshooting](Troubleshooting.md).
