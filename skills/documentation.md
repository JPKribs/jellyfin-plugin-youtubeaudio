# Documentation

How to write the README, the docs site, screenshots, and release notes for this plugin. It applies to every page under `docs/`, to `README.md`, and to the `changelog` in `build.yaml`.

## The One Rule

Documentation describes the release it ships with. It reads as if this version were the only one that ever existed.

* Write what the plugin does. Never write what it used to do, what it no longer does, or what it now does.
* Write how a feature works. Never write that a bug was fixed, a problem is gone, or a limit was lifted.
* History belongs in the release notes. See [Release Notes](#release-notes).

| Do not write | Write |
| :--- | :--- |
| Downloads now survive a restart. | Songs that were downloading go back to the queue when the server starts. |
| The Stream option was removed. | Leave it out. |
| No longer reads older databases. | Reads queue databases from 12.4.1.0 or later. |
| Fixed an issue where covers were missing. | The album cover is embedded in each downloaded file. |
| New in 12.4.5.0, Replace a song swaps... | Replace a song swaps... |
| This release carries no upgrade steps. | Version 12.4.5.0 carries no upgrade steps. |

"Now" and "no longer" are fine when they describe state rather than history. "The song is no longer in the queue" describes what the plugin sees, so it stays.

A version number belongs in docs only when the reader needs it to act, such as the minimum Jellyfin version or the oldest release that can upgrade directly. Keep those facts in [Installation](../docs/Installation.md) and [Versioning](../docs/Versioning.md), and name the version outright instead of "this release" or "an older release".

Remove compatibility notes for versions the plugin no longer supports. The plugin requires Jellyfin 12.4, so text about 12.2 describes servers that cannot run it.

## Writing Style

### Sentences

* Use present tense and plain declarative sentences.
* Describe the system in the third person. "YouTube files the song under its album."
* Address the reader in the second person only in steps. "Select **Queue playlist**."
* State one fact per sentence. Aim for 20 words or fewer and split anything over 30.
* Use no contractions. Write "cannot", not "can't".
* Use no em dashes, en dashes as dashes, or semicolons. Split the sentence, or join it with a comma and "and".
* Use colons only to introduce a list or a code block.
* Use parentheses rarely. Move the aside into its own sentence.
* End every sentence with a period.
* Write compounds as separate words the way the UI does, such as "one time setup" and "sign in".
* Write one paragraph per line. Never hard wrap prose.
* Use no marketing words such as "powerful", "seamless", "easily", or "simply".
* Write examples with generic names and `example.com` addresses, never a real server, person, or address. Public domain music, such as Debussy and Satie, makes safe song examples.

### Headings

* Write every heading in sentence case, mirroring Jellyfin. "## Replace a song already in your library".
* Page titles are `#` and appear once per page.
* Name the thing, not the action, unless the section is a procedure. "## Settings" and "## Add the plugin repository" are both correct.
* Never rename a heading without fixing its anchors. `mkdocs build --strict` fails on a broken anchor.

### UI Names

* Write a label exactly as the page shows it, in bold. **Playlist limit**.
* Write a path through the UI with `>` between the steps, in bold. **Dashboard > YouTube > Settings**.
* Write a tool as its label, in bold. **Dashboard**, **Download**, **Import**, **Settings**, **Troubleshooting**. Call it a tool, never a tab, and write "in **Download**", never "on the Download tab".
* Quote on-screen messages in double quotes. "Download started."
* Write routes, files, settings keys, and values in code. `POST /YouTubeAudio/Queue/Process`.

A docs page and the UI must use the same word for the same thing. When a label changes, search `docs/` for the old one and change it everywhere in the same commit.

## Site Structure

The docs site is MkDocs with the Material theme, built from `docs/` by `mkdocs.yml` and published to `https://jpkribs.github.io/jellyfin-plugin-youtubeaudio/`.

### Navigation

Keep the nav in this order.

1. **Overview** (`index.md`). What the plugin is and how it works.
2. **Installation** (`Installation.md`).
3. **Getting started**. Settings, Download, Import, Dashboard, Troubleshooting, Public queue, and Approved user downloads, in the order a new user meets them.
4. **Development**. The end-to-end test (`Testing.md`).
5. **Reference**. Versioning.

Name page files in PascalCase with no spaces, such as `PublicQueue.md`.

## Page Templates

A tool page follows this shape.

```markdown
# Download

One sentence that says what the tool is for.

![Download](screenshots/Download.png)

## <One Section per Task>

Next: [Import](Import.md).
```

A feature page opens with one sentence on what the feature is, then one section per question a reader asks, then **Security** and **Limitations** where they apply.

An API route follows this shape.

````markdown
### POST /YouTubeAudio/Example

One sentence on what the route does and who calls it.

```json
{ "Example": true }
```

| Status | Meaning |
| :--- | :--- |
| `200` | The change was saved |
````

### Settings References

List settings as bullets in the order the page shows them. Start each with the label in bold and follow it with a verb.

```markdown
* **Embed cover art** adds the album cover to each downloaded file.
```

When a page has many settings with defaults, use a table instead.

| Setting | What it does | Default |
| :--- | :--- | :--- |
| **Embed cover art** | Adds the album cover to each downloaded file | On |

Table cells have no closing period. Keep them to one sentence.

### Troubleshooting

Write trouble as a table of what the reader sees and what to do.

| Reason | What to do |
| :--- | :--- |
| No acceptable upload for *title* | Select **Change link** on its row and paste the right YouTube link |

Put the exact on-screen text in the first column. Use italics for a placeholder inside it, such as *server*.

### Admonitions

Give every admonition a short title.

```markdown
!!! warning "Use at your own risk"
    One or two sentences.
```

* `note` for a detail the reader needs.
* `tip` for a better way to do something.
* `warning` for anything that can lose data or break a server.
* `info` for a requirement, such as both servers running the plugin.

### Links

* Link pages relatively with their `.md` name, such as `[Settings](Settings.md#approved-users)`.
* End a Getting started page with one "Next" line, such as `Next: [Import](Import.md).`
* Link to Stolon's README for a shared component instead of describing it again.

## README

The README is a landing page. The docs site holds the detail.

1. The icon, `<img src="docs/assets/icon.png" alt="YouTube" width="96" align="left">`, then a one paragraph pitch and `<br clear="left">`.
2. `## Documentation`. One sentence on what the docs cover, a bold link to the site, then the repository URL for Jellyfin in a code block.
3. Any closing section the owner keeps, unchanged.

Use `##` for README headings. Keep the README under 40 lines.

## Screenshots

### What to Capture

* Capture every tool and user page a docs page describes, at the state the page explains.
* Capture the dark theme only, which is Jellyfin's default.
* Capture from the [screenshot kit](#screenshot-kit) with its generic data. Never capture from a live server or its data.
* Fill the queue, its status cards, the playlist imports, and the downloaded files first, so nothing shows empty unless the shot is of the empty state.
* Use public domain songs credited to their composers, such as Debussy and Satie, and generic user names such as alex and taylor.
* Hide nothing with editing. When a value is private, change the kit's data instead.

### Sizes

Every capture is headless Chromium at 2x.

| Kind | Size | How |
| :--- | :--- | :--- |
| Tool | 2360 wide | A 1180 px window, with the plugin's sidebar beside the tool, from the top of the page to its last element, with no Jellyfin header |
| User page | As noted | `User-Download.png` is 2360 wide, the whole page from a 1180 px window. `Public-Queue.png` is the status card alone, 1184 wide from a 640 px window |

Keep each file's width when it is retaken. Its height follows the content.

### Screenshot Kit

The kit in `tools/screenshots/` captures every screenshot in `docs/screenshots/` from the repository's own files, with no Jellyfin server. Its [README](../tools/screenshots/README.md) lists its requirements and the commands to run it.

| File | Does |
| :--- | :--- |
| `server.py` | Serves the [harness](testing.md#harness), each tool's HTML and JS from the repository, Stolon's assets from the NuGet package the csproj names, and jellyfin-web from the installed Jellyfin app. It renders `/youtube/` in Stolon's web client shell the way `HostedPage` does and `/YouTube/Queue` through its status template the way `StatusPage.Render` does, and answers their API calls with generic songs |
| `harness.html`, `upgrade.js`, `stub.js` | Load the plugin's page under Jellyfin's real stylesheets, so the tool app draws its sidebar and its tools, upgrade its `emby-*` elements, and answer its API calls with a generic queue, downloaded files, playlist imports, users, and covers |
| `shoot.mjs` | Captures **Dashboard**, **Download**, **Import**, **Queue**, **Watch**, **Settings**, **Troubleshooting**, **Public-Queue**, and **User-Download** into `docs/screenshots/`. It opens each tool inside the tool app through `harness.html#/configurationpage?name=youtubeaudio&tool=<key>` |

Run the kit from its folder. Set `PLAYWRIGHT_CORE` to playwright-core's `index.mjs`, `CHROMIUM` to a Chromium binary, and `JELLYFIN_WEB` to a jellyfin-web folder other than the macOS app's when the defaults do not fit.

```bash
python3 -I server.py 8857 &
PLAYWRIGHT_CORE=/path/to/node_modules/playwright-core/index.mjs node shoot.mjs
```

`node shoot.mjs Import` retakes one shot. Each run prints the size and any page error of each shot. Look at every PNG it writes before committing it. A shot that matches the committed one byte for byte, or differs only in the **Public-Queue** card's update time, needs no commit.

### Names and Placement

* Save to `docs/screenshots/`.
* Name the file in PascalCase after what it shows, with a hyphen between words. `Settings.png`, `User-Download.png`.
* Link with alt text that names the subject. `![Approved user downloads](screenshots/User-Download.png)`.
* Place two related shots side by side in a table whose header row holds the captions.

```markdown
| Queue | Queue on a phone |
| :---: | :---: |
| ![Queue](screenshots/Queue.png) | ![Queue on a phone](screenshots/Queue-Phone.png) |
```

### When to Retake

Retake a screenshot in the same commit as any change that alters what it shows, including a label, a tool, a layout, or a status card's color. A new Stolon version changes how every component looks, so retake every screenshot when it is raised. A screenshot that shows a tool or label the plugin does not have is a bug.

## The Test Server

The end to end test can leave its Jellyfin running for manual checks. Docker and the dotnet SDK must be on the path.

```bash
tools/e2e/run.sh --keep
```

The server answers at http://localhost:8097, and the run's throwaway logins are in the ignored `tools/e2e/.work/`. Stop it with `docker rm -f yta-e2e`. Hard reload the page after a new build, since the dashboard caches scripts.

## Installing a Build by Hand

```bash
./build.sh
```

The zip lands in `dist/`. Unzip it into `<config>/plugins/YouTube_<version>/` on any Jellyfin 12.4 server and restart the server.

## Building the Docs

```bash
pip install mkdocs==1.6.1 mkdocs-material==9.7.7
```

```bash
mkdocs serve -a 127.0.0.1:8765
```

```bash
mkdocs build --strict
```

Run the strict build before every docs commit. CI runs the same build and refuses broken links, anchors, and nav entries.

## Release Notes

Release notes live in the `changelog` of `build.yaml`, under four keys. The publish workflow copies them into `manifest.json`, so every line reaches users' plugin catalogs.

| Key | Holds | Voice |
| :--- | :--- | :--- |
| `added` | A feature that did not exist | The feature name, then what it does |
| `changed` | Behavior a user will notice | The new behavior, in present tense |
| `fixed` | A bug | What went wrong in past tense, then the fix in present tense |
| `developer` | Routes, schema, tests, and tooling | Plain statements for other developers |

```yaml
changelog:
  added:
    - Replace a song, which swaps a library song's audio for a different YouTube upload
  fixed:
    - A playlist import could queue a song twice. Each song is queued once
```

* List only this release. Drop every line that shipped in the last release and every line a later change in this release replaced.
* This is the one place that may say "now", "no longer", and "was".
* Write full sentences with no closing period.
* Write one entry per change a user would notice. Fold internal steps into the change they serve.
* Name UI labels exactly as the page shows them, without bold or backticks.
* Name the Stolon version in `developer`, with what it replaced locally.
* Give a new or changed route or query parameter a `developer` line.

## Commit Messages

* Write an imperative sentence in sentence case with no closing period. "Keep the album folder when its year differs".
* Describe the behavior, not the files. Use no prefixes such as `fix:` or `feat:`.
* Add a body of plain paragraphs, wrapped at 72 characters, when the reason is not obvious.
* Commit docs and screenshots with the change they describe.

## Checklist

* [ ] Nothing describes an earlier version, a removed feature, or a fixed bug.
* [ ] Every UI label matches the page exactly and is bold.
* [ ] Every heading is in sentence case.
* [ ] No em dashes, semicolons, or contractions.
* [ ] Every screenshot matches the current UI, came from the screenshot kit, and was looked at.
* [ ] Every term matches [glossary.md](glossary.md).
* [ ] `mkdocs build --strict` passes.
* [ ] `build.yaml` has a changelog entry for any change a user would notice.
