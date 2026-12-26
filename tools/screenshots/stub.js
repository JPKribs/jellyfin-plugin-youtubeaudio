// A stand-in ApiClient with generic sample data for the documentation screenshots.
// Every song is a public domain work, credited to its composer.
window.__posts = [];
window.__errors = [];
window.addEventListener('error', function (e) { window.__errors.push(String(e.message)); });
window.addEventListener('unhandledrejection', function (e) { window.__errors.push('rejection: ' + (e.reason && e.reason.message || e.reason)); });

window.__config = {
    AudioEnabled: true, VideoEnabled: true, AutoImportAudio: false, AutoImportVideo: true, AutoImportUserAudio: false, AutoImportUserVideo: false,
    AudioFormat: 'Opus', MusicLibraryId: 'L1', MusicLibraryPath: '/media/music', ReplaceDuplicates: true, LookUpCatalogMetadata: true,
    EmbedCoverArt: true, GeneratedCoverTextOrder: 'Album,Artist,Year', GeneratedCoverText: 'Album,Year', GeneratedCoverColors: 'Album',
    CacheDirectoryOverride: '', YtDlpPath: '', ApprovedUserIds: ['u3', 'u5'], MaxPublicPlaylistItems: 200,
    VideoLibraryId: 'V1', VideoLibraryPath: '/media/videos',
    ReplaceDuplicateVideos: false, VideoContainer: 'Mp4', VideoMaxHeight: 1080, VideoCodec: 'H264', VideoAudioCodec: 'Aac',
    EmbedVideoChapters: true, SaveVideoPoster: true, SaveVideoNfo: true, VideoSubtitles: 'Uploaded', VideoSubtitleLanguages: 'en, de',
    VideoSponsorBlock: 'Off', ApprovedVideoUserIds: ['u5']
};

function yt(id) { return 'https://www.youtube.com/watch?v=' + id; }
window.__queue = [
    { Id: 'q0', Kind: 'Video', Title: 'Clair de lune, Live', Url: yt('uV1wX3yZ5aB'), StatusCode: 1, Status: 'Downloading', Progress: 42 },
    { Id: 'q1', Title: 'Clair de lune', Artist: 'Claude Debussy', Source: 'applemusic', Url: yt('aB3dE5fG7hJ'), StatusCode: 1, Status: 'Downloading' },
    { Id: 'q2', Title: 'Gymnopédie No. 1', Artist: 'Erik Satie', Source: 'applemusic', Url: yt('kL9mN1pQ3rS'), StatusCode: 0, Status: 'Queued',
      MatchNote: 'Length differs by 6s; Not uploaded by the artist. Check the match before importing.' },
    { Id: 'q3', Title: 'Prelude in C Major, BWV 846', Artist: 'Johann Sebastian Bach', Source: 'spotify', Url: '', StatusCode: 0, Status: 'Queued' },
    { Id: 'q4', Title: 'Spring: I. Allegro', Artist: 'Antonio Vivaldi', Source: 'applemusic', Url: '', StatusCode: 0, Status: 'Queued' },
    { Id: 'q5', Title: 'Eine kleine Nachtmusik: I. Allegro', Url: yt('tU5vW7xY9zA'), StatusCode: 0, Status: 'Queued' },
    { Id: 'q6', Title: 'Für Elise', Artist: 'Ludwig van Beethoven', Source: 'spotify', Url: yt('cD2eF4gH6iJ'), StatusCode: 2, Status: 'Downloaded',
      ReplacesFileCount: 1 },
    { Id: 'q7', Title: 'Nocturne in E-flat Major, Op. 9 No. 2', Artist: 'Frédéric Chopin', Source: 'spotify', Url: yt('mN8oP0qR2sT'), StatusCode: 2, Status: 'Downloaded' },
    { Id: 'q8', Title: 'Ave Maria', Artist: 'Franz Schubert', Source: 'applemusic', Url: '', StatusCode: 4, Status: 'Error',
      ErrorMessage: 'No matching YouTube upload found for "Franz Schubert Ave Maria".' }
];

window.__downloads = [
    { Id: 'd1', MetadataTitle: 'Für Elise', FileName: 'Fur Elise.opus', Artist: 'Ludwig van Beethoven', AlbumArtist: 'Ludwig van Beethoven', FeaturedArtist: '',
      Album: 'Piano Pieces', Year: 1810, Genre: 'Classical', TrackNumber: 2, FileSize: 3920000, HasCover: true, InLibrary: false },
    { Id: 'd2', MetadataTitle: 'Nocturne in E-flat Major, Op. 9 No. 2', FileName: 'Nocturne Op 9 No 2.opus', Artist: 'Frédéric Chopin', AlbumArtist: 'Frédéric Chopin',
      FeaturedArtist: '', Album: 'Nocturnes', Year: 1832, Genre: 'Classical; Romantic', TrackNumber: 2, FileSize: 4710000, HasCover: true, InLibrary: true },
    { Id: 'd3', MetadataTitle: 'Gymnopédie No. 1', FileName: 'Gymnopedie No 1.opus', Artist: 'Erik Satie', AlbumArtist: '', FeaturedArtist: '',
      Album: '', Year: null, Genre: '', TrackNumber: null, FileSize: 3350000, HasCover: false, InLibrary: false }
];

window.__queue.forEach(function (item) { item.Kind = item.Kind || 'Audio'; });

function video(id, title, known) {
    return { Id: id, Title: title, Channel: 'Piano Channel', Playlist: 'Evening Concerts', Date: '2026-05-17',
        Description: 'Recorded at the spring concert.', InLibrary: known, Container: 'MP4', Height: 1080, Duration: 312,
        Destination: title + '/' + title + '.mp4', FileSize: 84200000, HasPoster: true, Subtitles: ['en'], Note: null };
}
window.__videos = [
    video('v1', 'Clair de lune', false),
    video('v2', 'Gymnopédie No. 1', true),
    video('v3', 'Für Elise', false)
];

function ago(hours) { return new Date(Date.now() - hours * 3600000).toISOString(); }
function playlist(id) { return 'https://www.youtube.com/playlist?list=' + id; }
window.__watches = [
    { Id: 'w1', Url: playlist('PLa1B2c3D4e5F6'), Name: 'Evening Concerts', Kind: 'Video', Enabled: true, CheckedAt: ago(5), LastQueued: 2, Error: null },
    { Id: 'w2', Url: playlist('PLg7H8i9J0k1L2'), Name: 'Piano Classics', Kind: 'Audio', Enabled: true, CheckedAt: ago(5), LastQueued: 0, Error: null },
    { Id: 'w3', Url: playlist('PLm3N4o5P6q7R8'), Name: 'Baroque Strings', Kind: 'Audio', Enabled: false, CheckedAt: ago(240), LastQueued: 1, Error: null }
];

var USERS = [
    { Id: 'u1', Name: 'admin', Policy: { IsAdministrator: true } },
    { Id: 'u2', Name: 'alex', Policy: { IsAdministrator: false } },
    { Id: 'u3', Name: 'jordan', Policy: { IsAdministrator: false } },
    { Id: 'u4', Name: 'sam', Policy: { IsAdministrator: false } },
    { Id: 'u5', Name: 'taylor', Policy: { IsAdministrator: false } }
];

function clone(o) { return JSON.parse(JSON.stringify(o)); }
function ok(o) { return Promise.resolve(clone(o)); }

window.ApiClient = {
    serverAddress: function () { return 'http://jellyfin.example.com:8096'; },
    serverId: function () { return 's1'; },
    getCurrentUserId: function () { return 'u1'; },
    accessToken: function () { return 't'; },
    getUrl: function (p, q) { return '/api/' + p + (q ? '?' + new URLSearchParams(q) : ''); },
    getImageUrl: function () { return ''; },
    getPluginConfiguration: function () { return ok(window.__config); },
    updatePluginConfiguration: function (id, cfg) { window.__posts.push({ url: 'config', body: clone(cfg) }); window.__config = clone(cfg); return ok({}); },
    getUsers: function () { return ok(USERS); },
    getUserImageUrl: function () { return ''; },
    getJSON: function (url) {
        var count = /\/Artists/.test(url) ? 86 : /MusicAlbum/.test(url) ? 214 : /IncludeItemTypes=Audio/.test(url) ? 2480 : /IncludeItemTypes=Video/.test(url) ? 148 : /IncludeItemTypes=Folder/.test(url) ? 23 : null;
        return ok(count === null ? [] : { Items: [], TotalRecordCount: count });
    },
    getScheduledTasks: function () { return ok([]); },
    sendMessage: function () {}, sendWebSocketMessage: function () {},
    ajax: function (o) { return window.ApiClient.fetch(o); },
    fetch: function (o) {
        window.__posts.push({ url: o.url, type: o.type });
        var u = o.url.replace(/^.*\/YouTubeAudio\//, '');
        if (u === 'Queue' && o.type === 'POST') return ok({ Items: [{ Id: 'q9' }], Duplicates: 0 });
        if (u === 'Queue' && o.type === 'GET') return ok({ Items: window.__queue });
        if (u === 'Downloads') return ok({ Items: window.__downloads });
        if (u === 'Videos') return ok({ Items: window.__videos });
        if (u === 'Watches' && o.type === 'GET') return ok(window.__watches);
        if (u === 'Videos/Libraries') return ok([{ Id: 'V1', Name: 'Home Videos', Path: '/media/videos' }]);
        if (u === 'Videos/Details') {
            return ok({ Items: JSON.parse(o.data).map(function (edit) {
                var saved = window.__videos.find(function (v) { return v.Id === edit.Id; });
                Object.assign(saved, edit);
                saved.Destination = saved.Title + '/' + saved.Title + '.mp4';
                return saved;
            }) });
        }
        if (u === 'Libraries') return ok([{ Id: 'L1', Name: 'Music', Path: '/media/music' }, { Id: 'L2', Name: 'Classical', Path: '/media/classical' }]);
        if (u === 'Playlists/Sources') return ok([{ Id: 'applemusic', Name: 'Apple Music' }, { Id: 'applemusiclibrary', Name: 'Apple Music Library' }, { Id: 'spotify', Name: 'Spotify' }]);
        if (u === 'Playlists') return ok([
            { Id: 'p1', Name: 'Evening Piano', UserName: 'taylor', Added: 2, Total: 6 },
            { Id: 'p2', Name: 'Baroque Strings', UserName: 'taylor', Added: 0, Total: 5 }]);
        if (u.indexOf('Songs?') === 0) return ok([{ Id: 's1', Title: 'Clair de lune', Artist: 'Claude Debussy', Album: 'Suite bergamasque' }]);
        if (u.indexOf('Artists') === 0) return ok(['Claude Debussy', 'Erik Satie']);
        if (u.indexOf('Albums') === 0) return ok(['Suite bergamasque']);
        return ok({});
    }
};
window.Dashboard = { alert: function (m) { window.__errors.push('alert: ' + m); } };
window.LibraryMenu = { setTabs: function () {} };
