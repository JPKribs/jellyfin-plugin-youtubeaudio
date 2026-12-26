#!/usr/bin/env python3
"""
End-to-end test of the YouTube plugin on a disposable Jellyfin Docker container.

Covers the paths that move or delete library data: an Apple Music library-export upload with
playlist selection, duplicate rules against a pre-populated library, real YouTube search and
download inside the container (yt-dlp auto-provisioned), album-folder alignment, the single ->
album upgrade (deleting only the single), import into the library, scan-driven private
playlists for a non-admin owner, ordering, persistence across a container restart, failed-match
pruning, the public read-only queue, and a re-import that must change nothing.

Every file in the test library is fingerprinted before and after each stage; any change other
than the expected ones fails the run.

Needs Docker and network access (YouTube, GitHub for yt-dlp). Uses only the Python standard
library; test audio is generated and tagged with the ffmpeg inside the Jellyfin image.

    dotnet build Jellyfin.Plugin.YouTubeAudio/Jellyfin.Plugin.YouTubeAudio.csproj -c Release
    python3 tools/e2e/docker_e2e.py      # or: tools/e2e/run.sh

Exit code 0 when every check passes.
"""
import argparse, base64, hashlib, json, os, plistlib, secrets, shutil, subprocess, sys, time, unicodedata, urllib.error, urllib.parse, urllib.request

REPO = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
DEFAULT_IMAGE = "jellyfin/jellyfin:12.4.20261026-211555"  # stable 12.4 (no plain "12.4.0" tag exists)

parser = argparse.ArgumentParser(description=__doc__.split("\n\n")[0], formatter_class=argparse.RawDescriptionHelpFormatter)
parser.add_argument("--image", default=DEFAULT_IMAGE, help="Jellyfin image to test against (default: %(default)s)")
parser.add_argument("--expect-version", default="12.4.0", help="server version the image must report; empty to skip (default: %(default)s)")
parser.add_argument("--port", type=int, default=8097, help="host port for the test server (default: %(default)s)")
parser.add_argument("--name", default="yta-e2e", help="container name (default: %(default)s)")
parser.add_argument("--workdir", default=os.path.join(REPO, "tools", "e2e", ".work"), help="scratch folder, wiped on start (default: tools/e2e/.work)")
parser.add_argument("--plugin-dir", default=os.path.join(REPO, "Jellyfin.Plugin.YouTubeAudio", "bin", "Release", "net10.0"),
                    help="folder holding the built plugin DLLs (default: Release build output)")
parser.add_argument("--zip", help="install the plugin from this release ZIP (as written by build.sh) instead of --plugin-dir, "
                                     "so a dependency missing from build.yaml's artifacts fails the run")
parser.add_argument("--keep", action="store_true", help="leave the container running afterwards for manual inspection")
ARGS = parser.parse_args()

WORK = os.path.abspath(ARGS.workdir)
PLUGIN_DIR = os.path.abspath(ARGS.plugin_dir)
IMAGE = ARGS.image
NAME = ARGS.name
BASE = f"http://localhost:{ARGS.port}"
PLUGIN_ID = "7323ea64-a200-4265-ab8f-e7ae27d06c38"
AUTH = 'MediaBrowser Client="e2e", Device="e2e", DeviceId="yta-docker-e2e", Version="1.0"'
MUSIC = os.path.join(WORK, "music")
# Run containers as the invoking user so files in the work folder stay removable on Linux hosts.
USER = ["--user", f"{os.getuid()}:{os.getgid()}"] if hasattr(os, "getuid") else []
TOKEN = None
FAILED = []


# ---------------------------------------------------------------- helpers
def sh(*args, check=True):
    return subprocess.run(args, check=check, capture_output=True, text=True).stdout


def call(method, path, body=None, token=None):
    headers = {"Content-Type": "application/json", "Authorization": AUTH + (f', Token="{token or TOKEN}"' if (token or TOKEN) else "")}
    data = json.dumps(body).encode() if body is not None else (b"" if method in ("POST", "DELETE") else None)
    req = urllib.request.Request(BASE + path, data=data, method=method, headers=headers)
    with urllib.request.urlopen(req, timeout=120) as resp:
        text = resp.read().decode()
        return json.loads(text) if text else None


def wait(pred, what, timeout=120, interval=2):
    end = time.time() + timeout
    last = None
    while time.time() < end:
        try:
            last = pred()
            if last:
                return last
        except Exception as ex:  # server busy / not ready
            last = ex
        time.sleep(interval)
    raise SystemExit(f"TIMEOUT waiting for {what} (last: {last})")


def check(label, ok, detail=""):
    print(("  PASS " if ok else "  FAIL ") + label + (f"  [{detail}]" if detail else ""), flush=True)
    if not ok:
        FAILED.append(label)


def snapshot():
    out = {}
    for root, _, files in os.walk(MUSIC):
        for f in files:
            p = os.path.join(root, f)
            # NFC so accented names compare equal however the host filesystem reports them.
            out[unicodedata.normalize("NFC", os.path.relpath(p, MUSIC))] = hashlib.sha256(open(p, "rb").read()).hexdigest()
    return out


def tag(rel, title, artist, album, year, track):
    """Creates a short tagged Opus file in the test library with the image's own ffmpeg."""
    os.makedirs(os.path.dirname(os.path.join(MUSIC, rel)), exist_ok=True)
    meta = {"title": title, "artist": artist, "album_artist": artist, "album": album, "date": str(year), "track": str(track)}
    cmd = ["docker", "run", "--rm", *USER, "-v", f"{MUSIC}:/m", "--entrypoint", "/usr/lib/jellyfin-ffmpeg/ffmpeg", IMAGE,
           "-v", "error", "-f", "lavfi", "-i", "anullsrc=r=48000:cl=mono", "-t", "3", "-c:a", "libopus"]
    for key, value in meta.items():
        cmd += ["-metadata", f"{key}={value}"]
    subprocess.run(cmd + ["/m/" + rel], check=True, capture_output=True)


def probe(path):
    out = sh("docker", "exec", NAME, "/usr/lib/jellyfin-ffmpeg/ffprobe", "-v", "error", "-show_entries",
             "format=duration:format_tags:stream=codec_type,codec_name:stream_tags", "-of", "json", path)
    return json.loads(out)


def ffprobe(rel):
    """Duration, audio codec and tags (from the audio stream; an embedded cover is a separate stream)."""
    data = probe("/media/music/" + rel)
    audio = [s for s in data.get("streams", []) if s.get("codec_type") == "audio"]
    tags = {k.lower(): v for k, v in (data["format"].get("tags") or {}).items()}
    for s in audio:
        tags.update({k.lower(): v for k, v in (s.get("tags") or {}).items()})
    return float(data["format"]["duration"]), audio[0]["codec_name"], tags


def has_cover(path):
    return any(s.get("codec_type") == "video" for s in probe(path).get("streams", []))


def start_container():
    sh("docker", "run", "-d", "--name", NAME, *USER, "-p", f"{ARGS.port}:8096",
       "-v", f"{WORK}/config:/config", "-v", f"{WORK}/cache:/cache", "-v", f"{MUSIC}:/media/music", IMAGE)
    wait(lambda: (call("GET", "/System/Info/Public") or {}).get("Version"), "server up", 180)


# ---------------------------------------------------------------- fixture
# Classical test data. NEW is downloaded fresh; UPGRADE exists in the library only as a single and
# must be replaced by its album version; OWNED and TITLE_TRACK are already in the library (TITLE_TRACK
# is alone on an album named after itself, so it looks like a single but must never be "upgraded");
# UNMATCHABLE has no YouTube upload until its link is fixed by hand.
NEW, NEW_TRACK, NEW_SECONDS = "Gymnopédie No. 1", 9, 300
UPGRADE, UPGRADE_TRACK, UPGRADE_SECONDS = "Clair de lune", 3, 408
OWNED = "Für Elise"
TITLE_TRACK = "Rhapsody in Blue"
UNMATCHABLE = "Qwxzv Unmatchable Sonata Zzyx"
FIX_URL = "https://www.youtube.com/watch?v=noW9fM9vgJs"  # Yo-Yo Ma, Bach Cello Suite No. 1: Prélude (~152 s)
FIX_SECONDS = 152
# Lang Lang's own upload, titled "Beethoven: Für Elise, Bagatelle in A Minor, WoO 59" (204 s); on Apple
# Music it is 'Bagatelle No. 25 in A Minor, WoO 59 "Für Elise"', track 2 of Piano Book (2019).
LINK_URL = "https://www.youtube.com/watch?v=k_ZLxAPro3w"
LINK_TITLE = 'Bagatelle No. 25 in A Minor, WoO 59 "Für Elise"'
ARTIST, ALBUM, LIBRARY_ALBUM, YEAR, GENRE = "Lang Lang", "Piano Book", "Piano Book (Deluxe Edition)", 2019, "Classical"
ALBUM_DIR = f"{ARTIST}/{LIBRARY_ALBUM} ({YEAR})/"
SINGLE_FILE = f"{ARTIST}/{UPGRADE} (2018)/{UPGRADE}.opus"
TITLE_FILE = f"Leonard Bernstein/{TITLE_TRACK} (1959)/{TITLE_TRACK}.opus"
# A classical movement the library tags with only its name; the export uses the full work title.
MOVEMENT, MOVEMENT_FULL = "Träumerei", "Kinderszenen, Op. 15: No. 7, Träumerei"
MOVEMENT_FILE = f"Martha Argerich/Kinderszenen (1984)/{MOVEMENT}.opus"


def apple_library_export():
    t = lambda tid, name, artist, album, ms, num, count, year, **kw: {
        "Track ID": tid, "Name": name, "Artist": artist, "Album Artist": kw.get("aa", artist), "Album": album,
        "Genre": kw.get("genre", GENRE), "Kind": "Apple Music AAC audio file", "Total Time": ms,
        "Disc Number": 1, "Disc Count": 1, "Track Number": num, "Track Count": count, "Year": year,
        "Track Type": "Remote", "Apple Music": True, **({"Composer": kw["composer"]} if "composer" in kw else {})}
    tracks = {
        # Listed as a file in the Apple library; the server already has it, so it is skipped like any other.
        "101": {**t(101, OWNED, ARTIST, ALBUM, 204000, 2, 25, YEAR, composer="Ludwig van Beethoven"),
                "Track Type": "File", "Location": "file:///Music/Media/Lang%20Lang/Piano%20Book/02%20F%C3%BCr%20Elise.m4a"},
        "102": t(102, NEW, ARTIST, ALBUM, NEW_SECONDS * 1000, NEW_TRACK, 25, YEAR, composer="Erik Satie"),
        "103": t(103, UPGRADE, ARTIST, ALBUM, UPGRADE_SECONDS * 1000, UPGRADE_TRACK, 25, YEAR, composer="Claude Debussy"),
        "104": t(104, UPGRADE, ARTIST, f"{UPGRADE} - Single", UPGRADE_SECONDS * 1000, 1, 1, 2018, composer="Claude Debussy"),
        "105": t(105, TITLE_TRACK, "Leonard Bernstein", TITLE_TRACK, 1012000, 1, 8, 1959, composer="George Gershwin"),
        "106": t(106, UNMATCHABLE, "Nonexistent Ensemble Qqqq", "Nothing Real", 200000, 1, 1, 2026),
        "107": t(107, MOVEMENT_FULL, "Martha Argerich", "Schumann: Kinderszenen", 3000, 7, 13, 1984, composer="Robert Schumann"),
    }
    pl = lambda pid, name, ids, **kw: {"Name": name, "Description": "", "Playlist ID": pid, "Playlist Persistent ID": "%016X" % pid,
                                        "All Items": True, **kw, "Playlist Items": [{"Track ID": i} for i in ids]}
    root = {"Major Version": 1, "Minor Version": 1, "Application Version": "1.7.0.163", "Features": 5,
            "Show Content Ratings": True, "Tracks": tracks, "Playlists": [
                pl(1, "Library", [101, 102, 103, 105, 106, 107], Master=True, Visible=False),
                pl(2, "Music", [101, 102, 103, 105, 106, 107], **{"Distinguished Kind": 4, "Music": True}),
                pl(3, "Piano Favourites", [102, 101, 103, 105]),
                pl(4, "Singles", [104]),
                pl(5, "Ghost", [106, 101]),
                pl(6, "Schumann", [107])]}
    return base64.b64encode(plistlib.dumps(root, sort_keys=False)).decode()


# ---------------------------------------------------------------- run
def main():
    global TOKEN
    sh("docker", "rm", "-f", NAME, check=False)
    if ARGS.zip:
        if not os.path.isfile(ARGS.zip):
            raise SystemExit(f"{ARGS.zip} not found; run ./build.sh first")
    else:
        for f in ("Jellyfin.Plugin.YouTubeAudio.dll", "YoutubeDLSharp.dll", "TagLibSharp.dll"):
            if not os.path.isfile(os.path.join(PLUGIN_DIR, f)):
                raise SystemExit(f"{f} not found in {PLUGIN_DIR}; build the plugin first (see --help)")
    print(f"image {IMAGE}, plugin {os.path.abspath(ARGS.zip) if ARGS.zip else PLUGIN_DIR}")
    subprocess.run(["docker", "pull", "-q", IMAGE], check=True, capture_output=True)
    shutil.rmtree(WORK, ignore_errors=True)
    for d in ("config/plugins/YouTubeAudio", "cache", "music"):
        os.makedirs(os.path.join(WORK, d), exist_ok=True)
    if ARGS.zip:
        # Exactly what a server installs from the repository: the ZIP's files, nothing else.
        import zipfile
        with zipfile.ZipFile(ARGS.zip) as z:
            z.extractall(os.path.join(WORK, "config/plugins/YouTubeAudio"))
        print("  installed from ZIP:", sorted(os.listdir(os.path.join(WORK, "config/plugins/YouTubeAudio"))))
    else:
        for f in ("Jellyfin.Plugin.YouTubeAudio.dll", "YoutubeDLSharp.dll", "TagLibSharp.dll"):
            shutil.copy(os.path.join(PLUGIN_DIR, f), os.path.join(WORK, "config/plugins/YouTubeAudio", f))
    # The plugin's Debug lines go to the server log too, since the retry check reads them there.
    os.makedirs(os.path.join(WORK, "config", "config"), exist_ok=True)
    with open(os.path.join(WORK, "config", "config", "logging.json"), "w") as f:
        json.dump({"Serilog": {"MinimumLevel": {"Override": {"Jellyfin.Plugin.YouTubeAudio": "Debug"}}}}, f)

    print("== Pre-existing library")
    tag(ALBUM_DIR + OWNED + ".opus", OWNED, ARTIST, LIBRARY_ALBUM, YEAR, 2)
    tag(SINGLE_FILE, UPGRADE, ARTIST, UPGRADE, 2018, 1)
    open(os.path.join(MUSIC, os.path.dirname(SINGLE_FILE), "folder.jpg"), "wb").write(b"\xff\xd8\xff\xe0 not really a jpeg")
    tag(TITLE_FILE, TITLE_TRACK, "Leonard Bernstein", TITLE_TRACK, 1959, 1)
    tag(MOVEMENT_FILE, MOVEMENT, "Martha Argerich", "Kinderszenen", 1984, 7)
    tag("Control Ensemble/Control Album (2000)/Control Piece.opus", "Control Piece", "Control Ensemble", "Control Album", 2000, 1)
    before = snapshot()
    print(f"  {len(before)} files fingerprinted")

    print("== Server")
    start_container()
    info = call("GET", "/System/Info/Public")
    if ARGS.expect_version:
        check(f"server is Jellyfin {ARGS.expect_version}", info["Version"] == ARGS.expect_version, info["Version"])
    # Throwaway logins generated per run; written only to the git-ignored work folder for --keep.
    creds = {"admin": secrets.token_urlsafe(16), "listener": secrets.token_urlsafe(16)}
    json.dump(creds, open(os.path.join(WORK, "creds.json"), "w"))
    wait(lambda: call("GET", "/Startup/Configuration"), "startup wizard", 120)
    call("POST", "/Startup/Configuration", {"UICulture": "en-US", "MetadataCountryCode": "US", "PreferredMetadataLanguage": "en"})
    call("GET", "/Startup/User")
    call("POST", "/Startup/User", {"Name": "admin", "Password": creds["admin"]})
    call("POST", "/Startup/Complete")
    auth = call("POST", "/Users/AuthenticateByName", {"Username": "admin", "Pw": creds["admin"]})
    TOKEN = auth["AccessToken"]
    admin_id = auth["User"]["Id"]
    listener_id = call("POST", "/Users/New", {"Name": "listener", "Password": creds["listener"]})["Id"]
    listener_token = call("POST", "/Users/AuthenticateByName", {"Username": "listener", "Pw": creds["listener"]})["AccessToken"]
    plugins = call("GET", "/Plugins")
    yta = next((p for p in plugins if p["Id"].replace("-", "") == PLUGIN_ID.replace("-", "")), None)
    check("plugin loaded and active", yta is not None and yta["Status"] == "Active", json.dumps(yta and {k: yta[k] for k in ("Name", "Version", "Status")}))

    call("POST", "/Library/VirtualFolders?" + urllib.parse.urlencode({"name": "Music", "collectionType": "music", "refreshLibrary": "true"}),
         {"LibraryOptions": {"PathInfos": [{"Path": "/media/music"}]}})
    scan_state = {"next": time.time() + 15}

    def scanned():
        n = sum(1 for i in call("GET", "/Items?includeItemTypes=Audio&recursive=true&fields=Artists,Path")["Items"] if i.get("Artists"))
        if n < 5 and time.time() > scan_state["next"]:
            call("POST", "/Library/Refresh")  # the first scan can start before the folder is linked
            scan_state["next"] = time.time() + 20
        return n == 5

    wait(scanned, "initial scan", 240)
    library_id = next(f["ItemId"] for f in call("GET", "/Library/VirtualFolders") if f["Name"] == "Music")
    single_item = next(i["Id"] for i in call("GET", "/Items?includeItemTypes=Audio&recursive=true&fields=Path")["Items"] if "(2018)" in i["Path"])
    cfg = call("GET", f"/Plugins/{PLUGIN_ID}/Configuration")
    cfg.update({"MusicLibraryId": library_id, "MusicLibraryPath": "/media/music", "AudioFormat": 0, "ReplaceDuplicates": False})
    call("POST", f"/Plugins/{PLUGIN_ID}/Configuration", cfg)
    print("  library scanned (5 tracks), plugin configured")

    def lplaylists():
        return {i["Name"]: i["Id"] for i in call("GET", f"/Items?userId={listener_id}&includeItemTypes=Playlist&recursive=true", token=listener_token)["Items"]}

    def ltitles(pid):
        items = call("GET", f"/Playlists/{pid}/Items?userId={listener_id}&fields=Path", token=listener_token)["Items"]
        return [(i["Name"], i.get("Path", "")) for i in items]

    def queue():
        return call("GET", "/YouTubeAudio/Queue")["Items"]

    print("== 1. Upload library export (selection step)")
    export = apple_library_export()
    sel = call("POST", "/YouTubeAudio/Queue/Playlist", {"FileName": "Library.xml", "Content": export, "UserId": listener_id})
    check("library upload asks for a selection first", sel["NeedsSelection"] and not sel["Items"])
    names = [p["Name"] for p in sel["Playlists"]]
    check("choices: user playlists then Entire Library; built-ins hidden", names == ["Piano Favourites", "Singles", "Ghost", "Schumann", "Entire Library"], str(names))
    check("nothing queued yet", len(queue()) == 0)

    print("== 2. Queue everything")
    res = call("POST", "/YouTubeAudio/Queue/Playlist", {"FileName": "Library.xml", "Content": export, "UserId": listener_id,
                                                         "PlaylistIds": [p["Id"] for p in sel["Playlists"]]})
    queued = {i["Title"]: i for i in res["Items"]}
    check("queued exactly the new songs + the album upgrade", sorted(queued) == sorted([NEW, UNMATCHABLE, UPGRADE]), str(sorted(queued)))
    check(f"{OWNED} (an Apple file track), {TITLE_TRACK} and {MOVEMENT} (tagged without its work) skipped as already in library",
          res["AlreadyInLibrary"] == 3, str(res["AlreadyInLibrary"]))
    check("one library single will be upgraded", res["LibraryUpgrades"] == 1 and queued[UPGRADE]["ReplacesFileCount"] == 1)
    check("four playlists tracked for listener", res["PlaylistsTracked"] == 4, str(res["PlaylistsTracked"]))
    check("library untouched by queueing", snapshot() == before)

    favourites = wait(lambda: lplaylists().get("Piano Favourites"), "Piano Favourites playlist", 30)
    time.sleep(4)
    check("Piano Favourites starts with the songs already owned, in source order (no soon-deleted single)", [t for t, _ in ltitles(favourites)] == [OWNED, TITLE_TRACK], str(ltitles(favourites)))
    schumann = wait(lambda: lplaylists().get("Schumann"), "Schumann playlist", 30)
    check(f"Schumann playlist uses the library's {MOVEMENT} file instead of downloading",
          [p for _, p in ltitles(schumann)] == ["/media/music/" + MOVEMENT_FILE], str(ltitles(schumann)))
    check("Singles not created yet: it waits for the album version", "Singles" not in lplaylists(), str(list(lplaylists())))
    pinfo = call("GET", f"/Playlists/{favourites}", token=listener_token)
    check("playlist private to listener", pinfo["OpenAccess"] is False and pinfo["Shares"] == [], json.dumps({k: pinfo[k] for k in ("OpenAccess", "Shares")}))
    check("admin cannot see listener's playlists",
          not any(i["Name"] in ("Piano Favourites", "Singles", "Ghost", "Schumann") for i in call("GET", f"/Items?userId={admin_id}&includeItemTypes=Playlist&recursive=true")["Items"]))

    print("== 3. Download (real YouTube, yt-dlp auto-provisioned in container)")
    call("POST", "/YouTubeAudio/Queue/Process", {"Ids": [i["Id"] for i in res["Items"]]})
    wait(lambda: queue() and all(i["StatusCode"] in (2, 4) for i in queue()), "downloads to finish", 900, 5)
    q = {i["Title"]: i for i in queue()}
    for title in (NEW, UPGRADE):
        check(f"downloaded: {title}", q[title]["StatusCode"] == 2, q[title].get("ErrorMessage") or q[title]["Url"])
    check("unmatchable piece failed cleanly", q[UNMATCHABLE]["StatusCode"] == 4 and "No matching YouTube upload" in (q[UNMATCHABLE]["ErrorMessage"] or ""),
          q[UNMATCHABLE].get("ErrorMessage"))
    print("  matched:", {t: (q[t]["Url"], q[t].get("MatchNote")) for t in (NEW, UPGRADE)})
    plugin_files = os.listdir(os.path.join(WORK, "config/plugins/YouTubeAudio"))
    check("yt-dlp and the Deno runtime were provisioned in the plugin folder",
          "deno" in plugin_files and any(f.startswith("yt-dlp_linux") for f in plugin_files), str(sorted(plugin_files)))
    check("no unverified or half-written tool downloads left behind", not any(f.endswith(".download") for f in plugin_files), str(sorted(plugin_files)))
    check("library untouched by downloading", snapshot() == before)

    downloads = {d["MetadataTitle"]: d for d in call("GET", "/YouTubeAudio/Downloads")["Items"]}
    for title, track, dur in ((NEW, NEW_TRACK, NEW_SECONDS), (UPGRADE, UPGRADE_TRACK, UPGRADE_SECONDS)):
        d = downloads.get(title, {})
        check(f"tags staged for {title}",
              d.get("Artist") == ARTIST and d.get("AlbumArtist") == ARTIST and d.get("Album") == LIBRARY_ALBUM
              and d.get("Year") == YEAR and d.get("TrackNumber") == track and d.get("Genre") == GENRE and abs((d.get("Duration") or 0) - dur) <= 8,
              json.dumps({k: d.get(k) for k in ("Artist", "AlbumArtist", "Album", "Year", "TrackNumber", "Genre", "Duration")}))

    print("== 3b. Public read-only queue")
    page = urllib.request.urlopen(BASE + "/YouTube/Queue", timeout=30).read().decode()
    check("queue page served without sign-in", "Download queue" in page and "/Items" in page)
    try:
        urllib.request.urlopen(BASE + "/YouTube/Queue/Items", timeout=30)
        anon = 200
    except urllib.error.HTTPError as ex:
        anon = ex.code
    check("queue data refused when signed out", anon == 401, str(anon))
    pub = call("GET", "/YouTube/Queue/Items", token=listener_token)
    by_title = {i.get("Title"): i for i in pub}
    check("regular (non-approved) user can read the queue", len(pub) == 3, str([i.get("Title") for i in pub]))
    check("public queue shows statuses and sources",
          by_title[NEW]["StatusCode"] == 2 and by_title[NEW]["Source"] == "Apple Music Library"
          and by_title[UNMATCHABLE]["Status"] == "Could not be downloaded", json.dumps(by_title[NEW]))
    leaked = {k for i in pub for k in i if k in ("Url", "ErrorMessage", "FileName", "Id", "MatchNote")}
    check("public queue leaks no URLs, file names, ids or errors", not leaked, str(leaked))

    print("== 3c. Link checks, cancel, and the approved-user playlist limit")
    def status_of(method, path, body, token=None):
        try:
            call(method, path, body, token=token)
            return 200
        except urllib.error.HTTPError as ex:
            return ex.code
    injected = 'https://www.youtube.com/watch?v=noW9fM9vgJs" --exec "touch /tmp/pwned'
    n_before = len(queue())
    check("a link carrying extra yt-dlp arguments is refused", status_of("POST", "/YouTubeAudio/Queue", {"Url": injected}) == 400 and len(queue()) == n_before)
    check("a lookalike host is refused", status_of("POST", "/YouTubeAudio/Queue", {"Url": "https://www.youtube.com.evil.example/watch?v=x"}) == 400)
    idle = call("POST", "/YouTubeAudio/Queue/Cancel")
    check("cancel with nothing running reports so", idle == {"Success": True, "Cancelled": False}, json.dumps(idle))

    cfg = call("GET", f"/Plugins/{PLUGIN_ID}/Configuration")
    check("playlist limit defaults to 200", cfg.get("MaxPublicPlaylistItems") == 200, str(cfg.get("MaxPublicPlaylistItems")))
    cfg.update({"ApprovedUserIds": [listener_id], "MaxPublicPlaylistItems": 2})
    call("POST", f"/Plugins/{PLUGIN_ID}/Configuration", cfg)
    submit = {"Artist": "Yo-Yo Ma", "Album": "Limit Test", "Year": 2020}
    check("approved user: a link carrying extra arguments is refused",
          status_of("POST", "/YouTube/Download/Submit", {**submit, "Url": injected}, token=listener_token) == 400)
    # A public playlist on the test video's artist channel, far longer than 2. A channel's uploads list (UU...) can't be
    # used, as YouTube says those no longer exist, and a mix (RD...) reads as its one video.
    over_limit = "https://www.youtube.com/playlist?list=PLa2Nqyzs2sklUoKqXWqGqd74yibTDzMsu"  # Essential Yo-Yo Ma
    n_before = len(queue())
    try:
        call("POST", "/YouTube/Download/Submit", {**submit, "Url": over_limit}, token=listener_token)
        limit_status, limit_error = 200, ""
    except urllib.error.HTTPError as ex:
        limit_status, limit_error = ex.code, ex.read().decode()
    # The playlist must be read (YoutubeDLSharp parses yt-dlp's JSON with Newtonsoft.Json) to be refused.
    check("approved user: a playlist over the limit is refused, nothing queued",
          limit_status == 400 and "more than 2 videos" in limit_error and len(queue()) == n_before, f"{limit_status} {limit_error}")
    cfg = call("GET", f"/Plugins/{PLUGIN_ID}/Configuration")
    cfg.update({"ApprovedUserIds": [], "MaxPublicPlaylistItems": 200})
    call("POST", f"/Plugins/{PLUGIN_ID}/Configuration", cfg)

    print("== 4. Failed songs can be retried or given a new link; restart persists state")
    call("POST", "/YouTubeAudio/Playlists/Sync")
    targets = {t["Name"]: t for t in call("GET", "/YouTubeAudio/Playlists")}
    check("Ghost import stays open while its failed song can still be retried", "Ghost" in targets, str(list(targets)))
    failed = q[UNMATCHABLE]
    call("POST", "/YouTubeAudio/Queue/Process", {"Ids": [failed["Id"]]})
    retried = wait(lambda: (lambda i: i if i and i["UpdatedAt"] != failed["UpdatedAt"] and i["StatusCode"] == 4 else None)(
        next((i for i in queue() if i["Id"] == failed["Id"]), None)), "failed item retried", 180, 3)
    retry_logs = sh("docker", "logs", NAME, check=False) + subprocess.run(["docker", "logs", NAME], capture_output=True, text=True).stderr
    check("selecting a failed item and downloading retries it", retry_logs.count("No YouTube match for Nonexistent Ensemble Qqqq") >= 2 and retried["StatusCode"] == 4,
          retried.get("ErrorMessage"))
    try:
        call("POST", f"/YouTubeAudio/Queue/{failed['Id']}/Url", {"Url": "https://example.com/not-youtube"})
        bad_link = 200
    except urllib.error.HTTPError as ex:
        bad_link = ex.code
    check("a non-YouTube link is refused", bad_link == 400, str(bad_link))
    call("POST", f"/YouTubeAudio/Queue/{failed['Id']}/Url", {"Url": FIX_URL})
    fixed = wait(lambda: (lambda i: i if i and i["StatusCode"] in (2, 4) and i["Url"] == FIX_URL else None)(
        next((i for i in queue() if i["Id"] == failed["Id"]), None)), "fixed link to download", 300, 3)
    check("changing the link downloads from it and keeps the track's details",
          fixed["StatusCode"] == 2 and fixed["Title"] == UNMATCHABLE and fixed["Artist"] == "Nonexistent Ensemble Qqqq", fixed.get("ErrorMessage"))
    targets = {t["Name"]: t for t in call("GET", "/YouTubeAudio/Playlists")}
    check("all three playlist imports still in progress", {"Piano Favourites", "Singles", "Ghost"} <= set(targets), str({k: (v["Added"], v["Total"]) for k, v in targets.items()}))
    cache_dir = os.path.join(WORK, "config/data/youtubeaudio/cache")
    orphan = os.path.join(cache_dir, "0123456789abcdef0123456789abcdef.webm.part")
    stranger = os.path.join(cache_dir, "not-a-plugin-file.txt")
    for f in (orphan, stranger):
        open(f, "wb").write(b"leftover")
    sh("docker", "restart", NAME)
    time.sleep(5)
    wait(lambda: (call("GET", "/System/Info/Public") or {}).get("Version") and call("GET", "/YouTubeAudio/Queue"), "server after restart", 180)
    check("queue survived restart", sum(1 for i in queue() if i["StatusCode"] == 2) == 3)
    wait(lambda: not os.path.exists(orphan), "startup cache sweep", 60, 2)
    check("startup sweep removed a partial download no item owns, kept other files",
          not os.path.exists(orphan) and os.path.exists(stranger)
          and all(os.path.exists(os.path.join(cache_dir, i["FileName"])) for i in queue() if i["StatusCode"] == 2))
    os.remove(stranger)
    check("playlist imports survived restart", {"Piano Favourites", "Singles", "Ghost"} <= {t["Name"] for t in call("GET", "/YouTubeAudio/Playlists")})

    print("== 5. Import into the library")
    ids = [i["Id"] for i in queue() if i["StatusCode"] == 2]
    imp = call("POST", "/YouTubeAudio/Import", {"Ids": ids})
    check("all three imported, no errors", len(imp["ImportedIds"]) == 3 and not imp["Errors"], json.dumps(imp))
    check("exactly one library file removed (the single)", imp["RemovedFiles"] == 1, str(imp["RemovedFiles"]))
    after = snapshot()
    album_dir = ALBUM_DIR
    expected = dict(before)
    del expected[SINGLE_FILE]
    added = {k for k in after if k not in before}
    fixed_rel = f"Nonexistent Ensemble Qqqq/Nothing Real (2026)/{UNMATCHABLE}.opus"
    check("new pieces filed into the existing album folder; the fixed piece into its own",
          added == {album_dir + NEW + ".opus", album_dir + UPGRADE + ".opus", fixed_rel}, str(sorted(added)))
    check("every pre-existing file except the single is byte-identical", all(after.get(k) == v for k, v in expected.items()),
          str([k for k, v in expected.items() if after.get(k) != v]))
    check("the single is gone", SINGLE_FILE not in after)
    check("non-audio file beside the single kept (folder not deleted)", os.path.dirname(SINGLE_FILE) + "/folder.jpg" in after)
    check(f"{TITLE_TRACK} title track not 'upgraded'", after.get(TITLE_FILE) == before[TITLE_FILE])
    d, codec, tags = ffprobe(fixed_rel)
    check("fixed-link piece got the YouTube Music cover (no Apple match exists)", has_cover("/media/music/" + fixed_rel))
    check("fixed-link piece is the new upload, tagged with its original details",
          codec == "opus" and abs(d - FIX_SECONDS) <= 8 and tags.get("title") == UNMATCHABLE and tags.get("artist") == "Nonexistent Ensemble Qqqq",
          f"{codec} {d:.0f}s {tags.get('title')}")
    check("cache emptied of imported files", not any(f.endswith(".opus") for f in os.listdir(os.path.join(WORK, "config/data/youtubeaudio/cache"))),
          str(os.listdir(os.path.join(WORK, "config/data/youtubeaudio/cache"))))
    for title, track, dur in ((NEW, NEW_TRACK, NEW_SECONDS), (UPGRADE, UPGRADE_TRACK, UPGRADE_SECONDS)):
        d, codec, tags = ffprobe(album_dir + title + ".opus")
        check(f"imported {title} is real audio with clean tags",
              codec == "opus" and abs(d - dur) <= 8 and tags.get("title") == title and tags.get("artist") == ARTIST
              and tags.get("album") == LIBRARY_ALBUM and tags.get("albumartist", tags.get("album_artist")) == ARTIST
              and tags.get("track", "").split("/")[0].lstrip("0") == str(track) and tags.get("date") == str(YEAR)
              and tags.get("genre") == GENRE and "composer" in tags,
              f"{codec} {d:.0f}s {json.dumps({k: tags.get(k) for k in ('title', 'artist', 'album', 'albumartist', 'album_artist', 'track', 'date', 'genre', 'composer')})}")

    print("== 6. Scan fills the playlists")
    wait(lambda: len(ltitles(favourites)) == 4, "Piano Favourites to fill after scan", 180, 3)
    time.sleep(20)  # let the debounced sync and re-order settle
    ft = ltitles(favourites)
    check("Piano Favourites complete in source order", [t for t, _ in ft] == [NEW, OWNED, UPGRADE, TITLE_TRACK], str([t for t, _ in ft]))
    check("Piano Favourites uses the album version", any(p.endswith(album_dir + UPGRADE + ".opus") for _, p in ft), str(ft))
    singles = wait(lambda: lplaylists().get("Singles"), "Singles playlist", 60)
    st = wait(lambda: ltitles(singles), "Singles to fill", 60)
    check("Singles holds only the album version", [p for _, p in st] == ["/media/music/" + album_dir + UPGRADE + ".opus"], str(st))
    ghost = wait(lambda: lplaylists().get("Ghost"), "Ghost playlist", 60)
    gt = wait(lambda: (lambda t: t if len(t) == 2 else None)(ltitles(ghost)), "Ghost to fill", 120, 3)
    check("Ghost holds the fixed-link piece and Für Elise, in source order", [t for t, _ in gt] == [UNMATCHABLE, OWNED], str([t for t, _ in gt]))
    check("all playlist imports finished and dropped", wait(lambda: call("GET", "/YouTubeAudio/Playlists") == [], "imports to finish", 60), str(call("GET", "/YouTubeAudio/Playlists")))
    check("single's library item removed by scan", not any(i["Id"] == single_item for i in call("GET", "/Items?includeItemTypes=Audio&recursive=true")["Items"]))

    print("== 7. Re-import the same export: nothing duplicated")
    lib_before = snapshot()
    sel = call("POST", "/YouTubeAudio/Queue/Playlist", {"FileName": "Library.xml", "Content": export, "UserId": listener_id})
    res = call("POST", "/YouTubeAudio/Queue/Playlist", {"FileName": "Library.xml", "Content": export, "UserId": listener_id,
                                                         "PlaylistIds": [p["Id"] for p in sel["Playlists"]]})
    check("nothing is queued again", res["Items"] == [], str([i["Title"] for i in res["Items"]]))
    check("everything recognised as in library", res["AlreadyInLibrary"] == 6 and res["LibraryUpgrades"] == 0, json.dumps({k: res[k] for k in ("AlreadyInLibrary", "LibraryUpgrades", "AlreadyQueued")}))
    time.sleep(8)
    check("no duplicate playlists", sorted(n for n in lplaylists()) == ["Ghost", "Piano Favourites", "Schumann", "Singles"], str(sorted(lplaylists())))
    check("Piano Favourites unchanged", [t for t, _ in ltitles(favourites)] == [NEW, OWNED, UPGRADE, TITLE_TRACK], str([t for t, _ in ltitles(favourites)]))
    check("Singles unchanged", len(ltitles(singles)) == 1)
    check("library untouched by re-import", snapshot() == lib_before)

    print("== 8. A plain YouTube link gets its details and cover from Apple Music")

    def download_link():
        lid = call("POST", "/YouTubeAudio/Queue", {"Url": LINK_URL})["Items"][0]["Id"]
        call("POST", "/YouTubeAudio/Queue/Process", {"Ids": [lid]})
        item = wait(lambda: (lambda i: i if i and i["StatusCode"] in (2, 4) else None)(
            next((i for i in queue() if i["Id"] == lid), None)), "link download", 300, 3)
        return item, next((x for x in call("GET", "/YouTubeAudio/Downloads")["Items"] if x["Id"] == lid), {})

    item, d = download_link()
    check("plain link downloaded", item["StatusCode"] == 2, item.get("ErrorMessage"))
    fields = {k: d.get(k) for k in ("MetadataTitle", "Artist", "AlbumArtist", "Album", "Year", "TrackNumber", "Genre", "InLibrary")}
    check("Apple Music filled in title, album, year, track number and genre",
          d.get("MetadataTitle") == LINK_TITLE and d.get("Artist") == ARTIST and d.get("AlbumArtist") == ARTIST and d.get("Album") == "Piano Book"
          and d.get("Year") == YEAR and d.get("TrackNumber") == 2 and d.get("Genre") == GENRE, json.dumps(fields, ensure_ascii=False))
    check("cover art embedded in the download", has_cover("/config/data/youtubeaudio/cache/" + item["FileName"]))
    check("a new song is not flagged as in the library", d.get("InLibrary") is False, json.dumps(fields, ensure_ascii=False))
    imp = call("POST", "/YouTubeAudio/Import", {"Ids": [item["Id"]]})
    link_rel = f"{ARTIST}/Piano Book ({YEAR})/Bagatelle No. 25 in A Minor, WoO 59 'Für Elise'.opus"
    check("imported with a share-safe file name", len(imp["ImportedIds"]) == 1 and os.path.exists(os.path.join(MUSIC, link_rel)),
          json.dumps(imp) + " " + str(sorted(k for k in snapshot() if "Bagatelle" in k)))
    check("imported file keeps its cover", has_cover("/media/music/" + link_rel))
    wait(lambda: any(i["Name"] == LINK_TITLE for i in call("GET", "/Items?includeItemTypes=Audio&recursive=true")["Items"]), "library scan of the link import", 180, 3)
    item, d = download_link()
    check("downloading it again shows 'Already in your library'", d.get("InLibrary") is True, json.dumps({k: d.get(k) for k in ("MetadataTitle", "Artist", "InLibrary")}, ensure_ascii=False))

    # Cover art upload on the Import tool: only square pictures are embedded.
    check("Import tool sees the embedded cover", d.get("HasCover") is True)
    pics = {}
    for name, size in (("square", "640x640"), ("wide", "640x480")):
        out = os.path.join(WORK, f"cover-{name}.jpg")
        subprocess.run(["docker", "run", "--rm", *USER, "-v", f"{WORK}:/w", "--entrypoint", "/usr/lib/jellyfin-ffmpeg/ffmpeg", IMAGE,
                        "-v", "error", "-y", "-f", "lavfi", "-i", f"color=c=0x3f4fb3:s={size}", "-frames:v", "1", f"/w/cover-{name}.jpg"], check=True)
        pics[name] = open(out, "rb").read()
    try:
        call("POST", f"/YouTubeAudio/Downloads/{item['Id']}/Cover", {"Data": base64.b64encode(pics["wide"]).decode()})
        wide = 200
    except urllib.error.HTTPError as ex:
        wide = ex.code
    check("a non-square cover is refused", wide == 400, str(wide))
    call("POST", f"/YouTubeAudio/Downloads/{item['Id']}/Cover", {"Data": base64.b64encode(pics["square"]).decode()})
    req = urllib.request.Request(BASE + f"/YouTubeAudio/Downloads/{item['Id']}/Cover", headers={"Authorization": AUTH + f', Token="{TOKEN}"'})
    with urllib.request.urlopen(req, timeout=60) as resp:
        served = resp.read()
    check("an uploaded square cover is embedded and served back", served == pics["square"], f"{len(served)} bytes vs {len(pics['square'])}")
    # Picking an album the library already has takes that album's cover (Piano Book, imported above).
    taken = wait(lambda: (lambda r: r if r.get("Found") else None)(
        call("POST", f"/YouTubeAudio/Downloads/{item['Id']}/Cover/FromAlbum", {"Album": "Piano Book", "AlbumArtist": ARTIST})), "library album cover", 120, 5)
    req = urllib.request.Request(BASE + f"/YouTubeAudio/Downloads/{item['Id']}/Cover", headers={"Authorization": AUTH + f', Token="{TOKEN}"'})
    with urllib.request.urlopen(req, timeout=60) as resp:
        album_cover = resp.read()
    check("picking an existing library album takes its cover", taken.get("Found") is True and album_cover != pics["square"] and len(album_cover) > 1000,
          f"{len(album_cover)} bytes")
    # Names that differ only in case or year join the library's existing artist and album folders.
    call("POST", "/YouTubeAudio/Tags", {"Id": item["Id"], "Title": "Für Elise (Folder Test)", "Artist": ARTIST.upper(), "AlbumArtist": ARTIST.upper(),
                                        "Album": "PIANO book", "Year": YEAR + 1, "TrackNumber": 2, "Genre": GENRE})
    imp = call("POST", "/YouTubeAudio/Import", {"Ids": [item["Id"]]})
    folder_rel = f"{ARTIST}/Piano Book ({YEAR})/Für Elise (Folder Test).opus"
    check("differently cased artist and album, with another year, join the existing folders",
          imp["ImportedIds"] == [item["Id"]] and os.path.exists(os.path.join(MUSIC, folder_rel)) and ARTIST.upper() not in os.listdir(MUSIC) and f"Piano Book ({YEAR + 1})" not in os.listdir(os.path.join(MUSIC, ARTIST)),
          json.dumps(imp) + " " + str(sorted(k for k in snapshot() if "Folder Test" in k)))
    _, _, tags = ffprobe(folder_rel)
    check("it takes the existing album's name, year and album artist",
          tags.get("album") == "Piano Book" and tags.get("date") == str(YEAR) and tags.get("albumartist", tags.get("album_artist")) == ARTIST,
          json.dumps({k: tags.get(k) for k in ("album", "date", "albumartist", "album_artist")}))

    print("== 9. A Spotify ZIP from Exportify offers each playlist; owned songs are not queued again")
    import io, zipfile
    head = "Track URI,Track Name,Artist URI(s),Artist Name(s),Album URI,Album Name,Album Artist URI(s),Album Artist Name(s),Album Release Date,Album Image URL,Disc Number,Track Number,Track Duration (ms),Track Preview URL,Explicit,Popularity,ISRC,Added By,Added At"
    def row(title, ms):
        return f"spotify:track:x,{title},spotify:artist:a,{ARTIST},spotify:album:b,{LIBRARY_ALBUM},spotify:artist:a,{ARTIST},{YEAR}-01-01,,1,1,{ms},,false,1,,,"
    buf = io.BytesIO()
    with zipfile.ZipFile(buf, "w") as z:
        z.writestr("evening_piano.csv", "\n".join([head, row(OWNED, 204000), row(NEW, NEW_SECONDS * 1000)]))
        z.writestr("liked.csv", "\n".join([head, row(OWNED, 204000)]))
    spot = base64.b64encode(buf.getvalue()).decode()
    sel = call("POST", "/YouTubeAudio/Queue/Playlist", {"FileName": "spotify_playlists.zip", "Content": spot, "UserId": listener_id})
    check("Spotify ZIP lists its playlists by name, Liked Songs last", sel["Source"] == "Spotify" and [p["Name"] for p in sel["Playlists"]] == ["Evening Piano", "Liked Songs"],
          json.dumps([p["Name"] for p in sel["Playlists"]]))
    res = call("POST", "/YouTubeAudio/Queue/Playlist", {"FileName": "spotify_playlists.zip", "Content": spot, "UserId": listener_id, "PlaylistIds": [sel["Playlists"][0]["Id"]]})
    check("Spotify songs already in the library are not queued", res["Items"] == [] and res["AlreadyInLibrary"] == 2, json.dumps({k: res[k] for k in ("AlreadyInLibrary", "AlreadyQueued")}))
    wait(lambda: lplaylists().get("Evening Piano"), "Evening Piano playlist from Spotify", 60)

    print("== 10. Replace a library song's audio with a different upload, in place")
    owned_rel = ALBUM_DIR + OWNED + ".opus"
    songs = call("GET", "/YouTubeAudio/Songs?" + urllib.parse.urlencode({"query": OWNED}))
    owned = next((s for s in songs if s.get("Path", "").endswith(owned_rel)), None)
    check("library song search finds the song", owned is not None and owned["Title"] == OWNED and owned["Album"] == LIBRARY_ALBUM, json.dumps(songs))
    def status(method, path, body):
        try:
            call(method, path, body)
            return 200
        except urllib.error.HTTPError as ex:
            return ex.code
    check("replacing with a non-YouTube link is refused", status("POST", "/YouTubeAudio/Queue/Replace", {"ItemId": owned["Id"], "Url": "https://example.com/x"}) == 400)
    check("replacing a song that is not in the library is refused",
          status("POST", "/YouTubeAudio/Queue/Replace", {"ItemId": "00000000000000000000000000000001", "Url": LINK_URL}) == 404)
    lib_before = snapshot()
    rep = call("POST", "/YouTubeAudio/Queue/Replace", {"ItemId": owned["Id"], "Url": LINK_URL})
    check("replacement queued with the song's own title", rep["Title"] == OWNED and rep["Source"] == "replace", json.dumps({k: rep.get(k) for k in ("Title", "Source", "Url")}))
    done = wait(lambda: next((i for i in queue() if i["Id"] == rep["Id"] and i["StatusCode"] in (2, 4)), None), "replacement download", 600, 5)
    check("replacement downloaded", done["StatusCode"] == 2, done.get("ErrorMessage"))
    staged = next((d for d in call("GET", "/YouTubeAudio/Downloads")["Items"] if d["Id"] == rep["Id"]), {})
    check("replacement keeps the old file's tags",
          staged.get("MetadataTitle") == OWNED and staged.get("Artist") == ARTIST and staged.get("Album") == LIBRARY_ALBUM
          and staged.get("Year") == YEAR and staged.get("TrackNumber") == 2,
          json.dumps({k: staged.get(k) for k in ("MetadataTitle", "Artist", "Album", "Year", "TrackNumber")}))
    imp = call("POST", "/YouTubeAudio/Import", {"Ids": [rep["Id"]]})
    check("replacement imported over the old file, even with Replace Duplicates off", imp["ImportedIds"] == [rep["Id"]] and imp["RemovedFiles"] == 0 and not imp["Errors"], json.dumps(imp))
    after = snapshot()
    check("only the replaced file changed; nothing added or removed",
          set(after) == set(lib_before) and [k for k in after if after[k] != lib_before[k]] == [owned_rel],
          str(sorted(set(after) ^ set(lib_before))) + str([k for k in after if after.get(k) != lib_before.get(k)]))
    d, codec, tags = ffprobe(owned_rel)
    check("replaced file is the new upload with the old tags",
          codec == "opus" and abs(d - 204) <= 8 and tags.get("title") == OWNED and tags.get("album") == LIBRARY_ALBUM
          and tags.get("track", "").split("/")[0].lstrip("0") == "2",
          f"{codec} {d:.0f}s {json.dumps({k: tags.get(k) for k in ('title', 'album', 'track')})}")
    call("POST", "/Library/Refresh")
    time.sleep(20)
    check("the song keeps its library item", any(i["Id"] == owned["Id"] for i in call("GET", "/Items?includeItemTypes=Audio&recursive=true")["Items"]))
    check("the song stays in its playlist", [t for t, _ in ltitles(favourites)] == [NEW, OWNED, UPGRADE, TITLE_TRACK], str([t for t, _ in ltitles(favourites)]))

    print("== 11. Cancel a running download; Reset queue removes cached files")
    cid = call("POST", "/YouTubeAudio/Queue", {"Url": FIX_URL})["Items"][0]["Id"]
    call("POST", "/YouTubeAudio/Queue/Process", {"Ids": [cid]})
    state = wait(lambda: next((i["StatusCode"] for i in queue() if i["Id"] == cid and i["StatusCode"] != 0), None), "download to start", 120, 0.2)
    if state == 1:
        res = call("POST", "/YouTubeAudio/Queue/Cancel")
        item = wait(lambda: next((i for i in queue() if i["Id"] == cid and i["StatusCode"] != 1), None), "cancelled download to settle", 60, 0.5)
        stem = item["FileName"].split(".")[0]
        time.sleep(2)
        left = [f for f in os.listdir(cache_dir) if f.startswith(stem)]
        check("cancelling stops the download, puts the song back in the queue and deletes its partial files",
              res["Cancelled"] is True and item["StatusCode"] == 0 and not left, json.dumps({"res": res, "status": item["StatusCode"], "left": left}))
        # The image has no ps; read /proc for any yt-dlp or ffmpeg still working on the cache.
        procs = sh("docker", "exec", NAME, "sh", "-c",
                   'for p in /proc/[0-9]*; do c=$(tr "\\0" " " < "$p/cmdline" 2>/dev/null); [ -n "$c" ] && echo "$c"; done', check=False)
        survivors = [l for l in procs.splitlines() if "youtubeaudio" in l and ("yt-dlp" in l or "ffmpeg" in l)]
        check("no yt-dlp or ffmpeg process survives the cancel", not survivors, "\n".join(survivors)[:500])
        time.sleep(5)
        late = [f for f in os.listdir(cache_dir) if f.startswith(stem)]
        check("nothing reappears in the cache 5 seconds later", not late, str(late))
    else:
        print(f"  (download finished before it could be cancelled: status {state}; cancel not exercised)")
    call("POST", "/YouTubeAudio/Queue/Process", {"Ids": [cid]})
    item = wait(lambda: next((i for i in queue() if i["Id"] == cid and i["StatusCode"] in (2, 4)), None), "download after cancel", 300, 3)
    check("a cancelled song downloads normally when started again", item["StatusCode"] == 2, item.get("ErrorMessage"))
    stem = item["FileName"].split(".")[0]
    check("downloaded file and info.json are in the cache", sorted(f for f in os.listdir(cache_dir) if f.startswith(stem)) == sorted([item["FileName"], stem + ".info.json"]),
          str([f for f in os.listdir(cache_dir) if f.startswith(stem)]))
    call("POST", "/YouTubeAudio/ResetQueue")
    check("Reset queue empties the queue and deletes its cached files", queue() == [] and not [f for f in os.listdir(cache_dir) if f.startswith(stem)],
          str(os.listdir(cache_dir)))

    logs = sh("docker", "logs", NAME, check=False) + subprocess.run(["docker", "logs", NAME], capture_output=True, text=True).stderr
    errs = [l for l in logs.splitlines() if "YouTubeAudio" in l and ("[ERR]" in l or "[FTL]" in l)]
    check("no checksum mismatches or rejected tool downloads", "Checksum mismatch" not in logs and "lists no checksum" not in logs)
    check("no plugin errors in server log", not errs, "\n".join(errs[:5]))
    print("\n  plugin log:")
    for l in logs.splitlines():
        if "YouTubeAudio" in l and any(w in l for w in ("Queued", "Matched", "Downloaded", "Imported", "Removed", "Created", "Added", "Re-ordered", "finished", "No YouTube", "yt-dlp", "Deno", "Retrying", "Apple Music", "WRN")):
            print("  >", l.split("] ", 2)[-1][:220])

    print("\nRESULT:", f"FAILED ({len(FAILED)}): " + "; ".join(FAILED) if FAILED else "ALL PASSED")


try:
    main()
finally:
    if ARGS.keep:
        print(f"\nContainer {NAME} left running at {BASE} (logins: admin / listener, passwords in {WORK}/creds.json).")
        print(f"Remove it with: docker rm -f {NAME}")
    else:
        subprocess.run(["docker", "rm", "-f", NAME], capture_output=True)

sys.exit(1 if FAILED else 0)
