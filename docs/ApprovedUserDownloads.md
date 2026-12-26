# Approved user downloads

Let trusted users queue downloads without giving them admin access.

![Approved user downloads](screenshots/User-Download.png)

You can let specific Jellyfin users queue songs, videos, or both from a page that looks like the rest of Jellyfin, without access to the plugin's admin tools.

1. In [Settings](Settings.md), open **Approved users** under **Audio**, **Video**, or both, turn on the users you want to allow, and click **Save**.
2. Share the user page with them. **Settings** shows no link to it. It is at `/youtube` after your server address, such as `https://jellyfin.example.com/youtube`. Administrators can always use it.
3. On **Request a download**, a user approved for both chooses **Audio** or **Video**. A user approved for one sees only that form.
4. For audio, they paste a link into **YouTube link** and fill in **Artist**, **Album** and **Year**. **Artist** and **Album** suggest names already in your library as they type. **Title** is optional and comes from the video when it is empty. A playlist link turns **Title** off, since each video keeps its own title.
5. For video, they paste a link, and **Title** is optional. The format comes from [Settings](Settings.md#video-format).
6. They click **Submit**. The download starts on the server.

A message says what was queued, or what is wrong, such as a video whose name is taken. **Download queue**, under the form, shows what is waiting, downloading, and downloaded.

What they queue waits in [Import](Import.md) for an administrator. Turn on **Import approved users' downloads automatically** in [Settings](Settings.md) to add it to the library once it downloads. Audio and video each have their own switch.

A playlist link queues each of its videos, up to the **Playlist limit** set in [Settings](Settings.md#playlist-limit) (200 by default). A larger playlist is refused rather than cut short, so the user can ask an administrator to add it.

## Install the page as an app

The page can be installed, with an icon of its own.

* **iPhone and iPad.** Open the page in Safari, then choose **Share > Add to Home Screen**.
* **Android and computers.** Open the page in Chrome or Edge, then choose **Install** in the browser's menu.

A browser only offers to install a page it reached over HTTPS, so your server needs an `https://` address.

## Who can use it

Approved users can only submit links. They never see the admin tools, and only the settings above decide whether their downloads are imported. The server checks approval on every request, so an unapproved or signed out visitor cannot queue anything. A visitor who is not signed in is asked to sign in, and a signed in user who is not approved sees that they cannot open the page.
