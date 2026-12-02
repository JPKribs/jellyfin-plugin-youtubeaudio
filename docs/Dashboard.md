# Dashboard

See how the queue, the downloaded files, and the music library stand.

![Dashboard](screenshots/Dashboard.png)

## Read the cards

**Dashboard** is the first tool in the YouTube Audio sidebar. It only reads, so nothing on it changes the queue or a setting. Each card has a status pill, a number, and a chart.

| Card | Number | Chart | Status |
| :--- | :--- | :--- | :--- |
| **Queue** | Songs queued, downloading, or failed | One bar each for **Queued**, **Downloading**, **Downloaded**, and **Error** | **Error**, **Downloading**, **Queued**, or **Idle** |
| **Import** | Downloaded files ready to tag and import | One bar split into **Pending** and **Duplicate**, the files the library already has | **Ready** or **Idle** |
| **Music library** | Songs in the library the plugin imports into | One bar split into **Songs**, **Albums**, and **Artists** | **Ready** or **Not set** |
| **Approved users** | Approved users | One bar split into **Approved**, **Administrators**, and **Others** | **On** or **Off** |

The **Queue** card shows **Error** while any song has failed. A card that could not be read shows **Error** with a dash for its number, and the other cards still draw.

## Open a tool from a card

Select a card to open the tool behind it.

| Card | Opens |
| :--- | :--- |
| **Queue** | [Download](Download.md) |
| **Import** | [Import](Import.md) |
| **Music library** | [Settings](Settings.md#music-library) |
| **Approved users** | [Settings](Settings.md#approved-users) |

Next: [Troubleshooting](Troubleshooting.md).
