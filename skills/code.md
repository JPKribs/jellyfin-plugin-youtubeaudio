# Code

How to write, comment, and test code in this plugin. It covers C#, JavaScript, HTML, CSS, Python, shell, and YAML.

## Stolon First

[Siphonophore.Stolon](https://github.com/siphonophore-org/stolon) holds everything two plugins could share. Its README lists every component and helper. Read it before you write anything new.

### Use What Stolon Has

* Use the Stolon type or component when one fits. Never write a local version, a wrapper that renames it, or a CSS override of a `stolon-` class.
* When Stolon almost fits, change Stolon. Never patch around it locally.
* Delete a local copy as soon as Stolon offers the same thing. Do it in the commit that moves to that Stolon version.
* Never shadow a Stolon name. A local `FormatUtilities` beside Stolon's `FormatUtilities` is ambiguous.
* Stolon comes from the organization's GitHub Packages feed, named in `nuget.config`. A restore needs `GITHUB_TOKEN` set to a token with the `read:packages` scope and `GITHUB_ACTOR` to its user, unless NuGet already cached that Stolon version.
* Read Stolon from the package this plugin builds against. The C# source is in `~/.nuget/packages/siphonophore.stolon/<version>/src/`, and the JS typings are in `assets/stolon.d.ts` beside it.
* Treat the local Stolon checkout as read only. Stolon has its own owner and its own release, so report a gap and wait for the version that closes it.
* When Stolon differs from the local code it replaces, keep the local behavior in a small step around the Stolon call, and cover it with a test.
* Stolon comes first, but a component used wrong is worse than none. Look at the result on a real server, not just in the code.
* Moving UI onto a Stolon component is UI work, even on a sensitive page. Only stored data, routes, auth, and secret handling are [stop and ask](../starthere.md#stop-and-ask).

| Need | Use from Stolon |
| :--- | :--- |
| Plugin class and config lock | `PluginBase<TPlugin, TConfiguration>` |
| Scheduled task | `PluginScheduledTask` |
| Outbound HTTP | `StolonHttp` and `HttpResult` |
| HTTP handlers | `StolonRetryHandler` with `StolonRetryOptions`, and `RedirectRefusingHandler` |
| Addresses another server or a user supplied | `SsrfGuard`, with `requireHttpsForPublic: true` |
| Retry and backoff | `RetryPolicy`, `BackoffPolicy`, `CircuitBreaker` |
| Parallel work | `ConcurrentTaskRunner` |
| One run shared by everyone asking for the same thing | `SingleFlight` |
| Answers remembered for a while | `ExpiringMap`, never a dictionary that only grows |
| A background loop | `StolonWorker` |
| Limiting how often a caller may do something | `SlidingWindowLimiter`, keyed through `IpAddresses` |
| Telling a timeout from a caller that gave up | `CancellationChecks` |
| Running a program that writes text | `ProcessRunner`. It cannot lower the priority or read binary output |
| Secrets | `SecretProtector`, `AddPluginSecretProtector` |
| Comparing a presented secret | `SecretCompare.FixedTimeEquals` |
| Writing a file whole or not at all | `AtomicFile`, with `ownerOnly: true` for a key or secret |
| Paths inside a folder | `PathContainment` |
| Streams | `StreamUtilities.CopyWithIdleTimeoutAsync` and `CopyThrottledAsync`, `SpeedBucket`, `ThrottledReadStream`, `CappedReadStream`, `ProgressReportingStream`, `StreamLimits` |
| Hashes and sizes | `HashUtilities`, `ByteSize` |
| The clock | `TimeProvider`, and `UtcTime` for stored times |
| Activity log | `ActivityLogger`, `ActivitySummary`, `ActivityText` |
| Paged lists | `PagedResult<T>`, `PagedQuery` |
| SQLite versioning | `DatabaseSchema`. `SetAside` leaves the file in place when it cannot move it, so check before opening the path again |
| JSON state file | `JsonFileStore<T>` |
| Formatting and names | `FormatUtilities`, `ItemTitles`, `RateUtilities`, `FileNameSanitizer` |
| The one menu page and its sidebar | `createToolApp`, through `createApp` and `getTools` in `youtubeaudio_shared.js` |
| A tool's page lifecycle | `createConfigPage`, through `createPage` in `youtubeaudio_shared.js` |
| Opening one tool from another | `openTool` |
| Status cards on the Dashboard | `createStatusCardGrid` |
| Page helpers | `createShared` |
| Tables | `createPaginatedTable` |
| Lists and row editors | `createFilteredList`, `createList`, `createCheckboxList`, `createOrderedList`, `createRepeater` |
| Charts | `createPieChart`, `createUsageMeter`, `createBarChart` |
| Dialogs and sidecars | `confirmDialog` and `openDialog` for a confirmation, `promptSidecar`, `openSidecar`, `openEditorSidecar`, and `bindSidecar` for inputs and editors |
| Files the user chooses | `createFilePicker` |
| Public pages | `HostedPage` and `WebClientApp` for the user page, `PublicPage` and `StatusPage` for the public queue |

### Move Code Into Stolon

Code belongs in Stolon when another plugin could use it unchanged. A helper with no types of this plugin in its signature is a candidate.

1. Add it to `../Siphonophore/stolon/src/`, one file per component, following Stolon's [code guide](https://github.com/siphonophore-org/stolon/blob/main/skills/code.md).
2. Add tests in `Siphonophore.Stolon.Tests/`, and JS tests in `Siphonophore.Stolon.Tests/js/`.
3. Document it in Stolon's docs site inventory.
4. Pack it locally with `scripts/pack.sh` and build this plugin against it with `-p:RestoreAdditionalProjectSources=<base>/nupkg`.
5. Commit and push to Stolon, then run Stolon's **Release** workflow.
6. Raise the `Siphonophore.Stolon` version in this plugin's csproj, delete the local copy, and add a `developer` changelog line naming the Stolon version.

Never commit this plugin against an unreleased Stolon package.

## Layout

Folder names are PascalCase inside the plugin project and lowercase at the repository root. Namespaces follow the folders.

| Path | Holds | Namespace |
| :--- | :--- | :--- |
| `Plugin.cs` | The plugin class and its config pages. | root |
| `PluginServiceRegistrator.cs` | DI registration. | root |
| `Api/` | The operator controller and the public pages controller. | `.Api` |
| `Configuration/` | `PluginConfiguration.cs` only. No web files. | `.Configuration` |
| `Web/` | Every file served to a browser, the config pages and the public pages. Each is embedded and keeps its `youtubeaudio_<page>` name. | n/a |
| `Assets/` | `Logo.png`. | n/a |
| `Localization/` | The plugin's own strings, `en-us.json`, which Stolon builds in. See [translations.md](translations.md). | n/a |
| `Models/` | Requests, responses, queue items, playlists, and settings enums, grouped in subfolders. | `.Models` |
| `Services/` | Downloads, the queue database, the library, the tools, and the `Catalog/` and `Playlists/` domains. | `.Services` |
| `Utilities/` | Extension methods, and `UserMessages` for messages a page shows. | `.Utilities` |

At the repository root, `docs/` holds the docs site, `skills/` the guides, and `tools/` everything for development that never ships, such as `tools/screenshots/` and `tools/e2e/`.

## Comments

### The Rules

* Every class, method, function, and component gets a header comment.
* The header is the name, then a summary of one or two sentences, leaning to one.
* List inputs and outputs when there are any. One line each, as `name [type]: What or why`.
* Write no inline comments, with one exception. A branch whose reason is not obvious gets one short line above it.
* A branch comment says why, not what. Keep it under 15 words.
* Never comment what the code already says. `// Check if values differ` is noise.
* Never leave commented out code, TODO, FIXME, or HACK. Open an issue instead.
* Never describe history. "Used to", "now", and "was changed to" belong in commit messages.
* Use no em dashes or semicolons in comments.

```text
<Name>
<What it does, in one sentence.>

Inputs
name [type]: What it is or why it is needed.

Output
[type]: What comes back.
```

Leave out **Inputs** when there are none, and **Output** when nothing comes back.

### C#

C# uses XML docs so the compiler and IntelliSense read them. The member name is the title. The type comes from the signature, so a `param` gives only the what or why.

```csharp
/// <summary>
/// Returns whether a candidate title names a version, such as live or remix, that the source title does not.
/// </summary>
/// <param name="candidateTitle">The title of the YouTube upload.</param>
/// <param name="sourceTitle">The title from the playlist export.</param>
/// <returns><c>true</c> when the upload is another recording.</returns>
internal static bool IsOtherVersion(string? candidateTitle, string? sourceTitle)
{
    var candidate = " " + string.Join(' ', Tokenize(candidateTitle)) + " ";
    var source = " " + string.Join(' ', Tokenize(sourceTitle)) + " ";
    return OtherVersionWords.Any(word =>
        candidate.Contains(" " + word + " ", StringComparison.Ordinal)
        && !source.Contains(" " + word + " ", StringComparison.Ordinal));
}
```

* Every type and every member that is not private gets `<summary>`, every `<param>`, and `<returns>` when it returns a value.
* Private members get a `<summary>` when the name does not say enough.
* Use `<inheritdoc/>` on an interface or override member.
* Write `true` and `false` as `<c>true</c>` and `<c>false</c>`.
* A constructor summary is "Initializes a new instance of the <see cref="Name"/> class."
* Skip tautologies. `<param name="item">The item.</param>` says nothing, so write what the item is for.
* Put one type in each file, named after the type. A small enum used by one class may share its file.
* Match the namespace to the folder.

### JavaScript

```js
// createPage
// Wires a tool's page through Stolon's page lifecycle.
//
// Inputs
// view [HTMLElement]: The tool's view, which the tool app passes to the module's default export.
// opts [object]: The page's createConfigPage options, such as bind, load, and onHide.
//
// Output
// [object]: The page handle.
export function createPage(view, opts) {
```

* Comment every top level function, every function assigned to `shared`, and every exported function.
* Do not comment the methods inside a returned handle. List them in the Output line instead.
* Open each file with a header naming the file and saying what it holds in one sentence. Use no `// ====` banners.
* Only `youtubeaudio_shared.js` imports Stolon, by the relative path `./configurationpage?name=youtubeaudio_stolon.js`. It exports each Stolon builder a page uses, and every page imports from `youtubeaudio_shared.js`.
* `YouTubePublicController` serves the public pages. The user page at `/youtube` is a `HostedPage` in the web client shell, with its script in `youtubeaudio_download_public.js`. The public queue is a fragment inside Stolon's status page template, and loads Stolon's script and CSS from `web/configurationpage` under the server's base path.

### HTML

```html
<!-- Music library -->
<!-- The library and folder imports are filed into. -->
<div class="stolon-collapsible-section">
```

* One comment line naming each section or dialog where it starts, and an optional second line saying what it is for.
* Use no inline `style` attributes. Page styles sit in one `<style>` block at the end of the page.

### CSS

```css
/* yta-import-body */
/* A file's cover picker beside its tag fields, wrapping under them on a narrow screen. */
/* Example: <div class="yta-import-body"><div class="yta-cover-cell"></div><div class="yta-import-fields"></div></div> */
.yta-import-body { ... }
```

* Three lines above each component, the name, what it looks like, and one example.
* Prefix every class with `yta-` in kebab case. `stolon-` is reserved for Stolon.
* Use Stolon tokens such as `--stolon-border` and `--stolon-fg` for colors. Never write a hex value for something Stolon already colors.

### Python, Shell, and YAML

* A Python module opens with a docstring that names it and lists its commands. Each function gets a one line docstring.
* A shell script opens with a comment saying what it does and how to run it.
* A YAML file opens with a comment saying what it is for. Comment a step only when its reason is not obvious.

## C# Conventions

* Target `net10.0` with `Nullable` on, `TreatWarningsAsErrors` on, and `AnalysisMode` set to `AllEnabledByDefault`.
* Keep `jellyfin.ruleset` identical across plugins. Raise a rule change in every plugin at once.
* Suppress a rule only at the narrowest scope, with a reason. `#pragma warning disable CA2100 // SQL is internal and parameterized.`
* Use file scoped namespaces, `sealed` classes, and records for data.
* Name private fields `_camelCase`.
* End every async method name in `Async`, pass the `CancellationToken` through, and use `ConfigureAwait(false)` on every await.
* Guard public arguments with `ArgumentNullException.ThrowIfNull`.
* Log through `ILogger<T>` with static, named templates. Pass untrusted text through `FormatUtilities.SanitizeForLog`.
* Catch a specific exception, or filter with `when`. Rethrow `OperationCanceledException` when the token was cancelled.
* Read the clock once in a method and reuse the value. Two reads can straddle a second and disagree.
* Take a `TimeProvider` wherever time decides an outcome, so a test can move it.
* Register services in `PluginServiceRegistrator`.

## JavaScript Conventions

* The plugin is one menu page, `youtubeaudio`. Its script calls `createApp`, which builds Stolon's tool app from `getTools`, the one list of the tools.
* Each tool is an ES module whose default export calls `createPage`, which wraps Stolon's `createConfigPage`. It takes no `tabIndex` and sets no Jellyfin tabs.
* Register each tool's page and script by name in `Plugin.GetPages`. Only `youtubeaudio` is in the menu.
* Keep one handle for each Stolon component a page draws. Call `destroy` before drawing it again, and `setValue` when only its numbers change.
* Drop an answer that arrives after the page moved on. Remember the picked key before the request and compare it when the answer lands.
* Use `const` and `let`, never `var`. Arrow functions are fine for callbacks.
* Escape every value placed in HTML with `escapeHtml`.
* Report results with `shared.setStatus`, and errors with `shared.errorText`.
* Register every poller and observer with the page handle so `viewhide` stops it.

## Inside Jellyfin

The plugin runs in Jellyfin's process. Its threads, memory, disk, and database are the server's, so a slow or stuck plugin slows every stream on the server. These rules keep its cost small and bounded. See [profiling.md](profiling.md) to measure a cost.

### Threads

* Never block on a task with `.Result`, `.Wait()`, or `GetAwaiter().GetResult()`. Await it all the way up.
* Never start long work with a bare `Task.Run` or a discarded `_ =` task. Hand it to a service or queue that owns it, logs its failure, and stops it on shutdown. A short call that catches its own failure, such as `ActivityLogger.Log`, is the exception.
* Never call `Thread.Sleep`. Wait with `Task.Delay` and the token.
* Stop every loop, wait, and child process when its token is cancelled, so Jellyfin never waits on the plugin to shut down.
* Hold a lock for the shortest time, and never across an `await`.

### Jellyfin Events

* A handler for a library, playback, session, or task event checks whether the event concerns it, queues the work, and returns. A library scan fires thousands of events, on Jellyfin's own thread.
* Batch or debounce what the handler queues, so a scan of 10,000 items is one pass and not 10,000.
* Never throw from a handler. Catch, log, and return.
* Subscribe in `StartAsync` and unsubscribe in `StopAsync` or `Dispose`. A handler left behind keeps its service alive and runs after it stops.

### Library Queries

* Narrow every `InternalItemsQuery` with `IncludeItemTypes`, a parent, or ids. Use `Recursive = true` only with one of those.
* Set `Limit` and page through anything that grows with the library. Never load a whole library into a list.
* Ask only for what the code reads. Leave `DtoOptions` fields and images off unless a page shows them.
* Ask once per run, not once per item. Use `PerRunLookup` when the answer does not change inside a run.

### Calls to Other Servers

* Send every call through `StolonHttp` or a named client from `IHttpClientFactory`. Never build an `HttpClient` per call.
* Give every call a timeout and the token. Retry only through `RetryPolicy` or `StolonRetryHandler`, with backoff, and stop calling a host that keeps failing with `CircuitBreaker`.
* Cap every response body, and stream a download through Stolon's stream helpers. Never read a large body into memory.
* Run independent calls with `ConcurrentTaskRunner`, with a limit that respects the other server.

### Child Processes

* Start a process with `UseShellExecute = false` and `ArgumentList`, never through a shell. Run yt-dlp and Deno only through `YtDlpRunner`.
* Give every run a time limit, and end it with `Kill(entireProcessTree: true)` on a timeout or a cancel.
* Read its output and errors asynchronously while it runs, so a full pipe never stalls it.
* Track every process the plugin starts, and end it when its work ends or the plugin stops. Leave none running after a restart.
* Limit how many run at once.

### Background Work

* Put heavy or periodic work in a scheduled task through `PluginScheduledTask`, so an admin can see, move, and cancel it. A hosted service only reacts to events or holds a connection open.
* A loop in a hosted service waits with `PeriodicTimer` or `Task.Delay`, never a spin. Add jitter when it calls another server.
* A tool that is off costs nothing. It subscribes to no event, runs no timer, starts no process, and opens no file. Check the switch at start and on every settings change.
* Keep constructors and `StartAsync` cheap. Never scan, call out, or open a large file while Jellyfin starts. Defer it to the first use or the first task run.
* Bound every queue, cache, and degree of parallelism. Nothing grows without a limit.

### Settings and Stored Data

* Save the settings only when a value changes, never in a loop or on a timer. Each save rewrites the file and tells every listener.
* Keep data that grows, such as history, logs, and state, out of the settings. Store it in the plugin's data folder with `JsonFileStore` or SQLite.
* Give every log, history, and cache a limit by count, size, or age, and prune it on a schedule.

### Footprint

* Add a package only when Stolon and Jellyfin have nothing for the need.
* Reference `Jellyfin.*` and `Microsoft.Extensions.*` packages for compiling only, with `ExcludeAssets` set to `runtime`. Jellyfin already loads them, and a second copy can clash with the server's.
* Ship no assembly, tool, or font that nothing uses.

### Pages

* Poll only while the page is shown and the browser tab is visible. Slow the poll down when nothing changes.
* Load a section's data when it opens, not when the page opens.
* Ask the server for one page of a list at a time, never the whole list.

## Security

* Guard every operator route with `[Authorize(Policy = "RequiresElevation")]`. The routes in `YouTubePublicController` are the only others, and each checks the signed in user itself.
* Check approval against the signed in Jellyfin account on the server for every user page call. Never trust a value the page sends.
* Accept only the YouTube hosts `DownloadService` lists, and refuse a link with spaces or quotes.
* Pass every value from a request, a file, or yt-dlp through `FormatUtilities.SanitizeForLog` before logging it.
* Run yt-dlp and Deno with `UseShellExecute = false`, through `YtDlpRunner` or `ProcessStartInfo.ArgumentList`. Never run them through a shell.
* Use a tool only after `ToolDownloads` has checked it against the checksum its release publishes.
* Never follow a redirect to another host when fetching a cover.
* Build SQL with parameters only. Never put a value into SQL text.
* Name files and folders with `DownloadService.SanitizePathComponent`, and keep new paths inside their folder with Stolon's `PathContainment`.
* Escape every value placed in HTML with `escapeHtml`.
* Never put a secret or a user's data in a URL, except the `ApiKey` an audio or image element must carry because it cannot send headers.

## Tests

Every source file has tests. See [testing.md](testing.md) for each layer, how to write tests, and the Docker end to end test.

## Checklist

* [ ] Stolon's source and typings were searched, nothing here duplicates Stolon, and anything reusable went to Stolon first.
* [ ] Every class, method, function, and component has a header.
* [ ] Inline comments appear only above branches, and say why.
* [ ] Every changed source file has tests that pass, per [testing.md](testing.md).
* [ ] The [security](#security) rules hold.
* [ ] The [Inside Jellyfin](#inside-jellyfin) rules hold, and a tool that is off costs nothing.
* [ ] `dotnet build` shows no warnings.
