// youtubeaudio_dashboard.js
// Drives the Dashboard tool: one status card each for the queue, the files ready to import, the watched playlists, the music library, the video library, and the approved users. A library whose kind is off in Settings has no card. Each card charts what it counts and opens the tool it sums up. The page only reads.

import { createPage, createStatusCardGrid, openTool } from './configurationpage?name=youtubeaudio_shared.js';

// failedCard
// Marks a card whose read failed, with an empty chart so it keeps the shape of the cards beside it.
//
// Inputs
// t [object]: The translations handle.
// card [object]: The card's icon, title, and tool.
//
// Output
// [object]: The status card's options.
function failedCard(t, card) {
    return Object.assign(card, { value: '-', status: t.tr('HeaderError'), statusColor: 'red', segments: [] });
}

// queueCard
// Sums up the queue: how many songs and videos are in it, with a column for each status.
//
// Inputs
// t [object]: The translations handle.
// items [object[]]: The queue items, or null when they could not be read.
//
// Output
// [object]: The status card's options.
export function queueCard(t, items) {
    var card = { icon: 'schedule', title: t.tr('Queue'), tool: 'queue' };
    if (!items) return failedCard(t, card);
    function count(code) { return items.filter(function (item) { return item.StatusCode === code; }).length; }
    var waiting = count(0);
    var running = count(1);
    var failed = count(4);
    card.value = waiting + running + failed;
    card.bars = [
        { label: t.tr('StatusQueued'), value: waiting, color: 'orange' },
        { label: t.tr('StatusDownloading'), value: running, color: 'purple' },
        { label: t.tr('StatusDownloaded'), value: count(2), color: 'green' },
        { label: t.tr('HeaderError'), value: failed, color: 'red' }
    ];
    if (failed) return Object.assign(card, { status: t.tr('HeaderError'), statusColor: 'red' });
    if (running) return Object.assign(card, { status: t.tr('StatusDownloading'), statusColor: 'purple' });
    if (waiting) return Object.assign(card, { status: t.tr('StatusQueued'), statusColor: 'orange' });
    return Object.assign(card, { status: t.tr('StatusIdle'), statusColor: 'gray' });
}

// importCard
// Sums up the downloaded files: how many songs and videos wait to be imported, as one bar split into pending files and duplicates the library already has.
//
// Inputs
// t [object]: The translations handle.
// downloads [object[]]: The downloaded files, or null when they could not be read.
//
// Output
// [object]: The status card's options.
export function importCard(t, downloads) {
    var card = { icon: 'library_add', title: t.tr('Import'), tool: 'import' };
    if (!downloads) return failedCard(t, card);
    var known = downloads.filter(function (d) { return d.InLibrary; }).length;
    return Object.assign(card, {
        value: downloads.length,
        status: downloads.length ? t.tr('StatusReady') : t.tr('StatusIdle'),
        statusColor: downloads.length ? 'green' : 'gray',
        legend: true,
        segments: [
            { label: t.tr('LabelPending'), value: downloads.length - known, color: 'green' },
            { label: t.tr('LabelDuplicate'), value: known, color: 'orange' }
        ]
    });
}

// watchCard
// Sums up the watched playlists: how many there are, as one bar split into the ones that work, the ones whose last check failed, and the ones that are off.
//
// Inputs
// t [object]: The translations handle.
// watches [object[]]: The watched playlists, or null when they could not be read.
//
// Output
// [object]: The status card's options.
export function watchCard(t, watches) {
    var card = { icon: 'playlist_play', title: t.tr('LabelWatchedPlaylists'), tool: 'watch' };
    if (!watches) return failedCard(t, card);
    var off = watches.filter(function (w) { return !w.Enabled; }).length;
    var failed = watches.filter(function (w) { return w.Enabled && w.Error; }).length;
    var on = watches.length - off - failed;
    return Object.assign(card, {
        value: watches.length,
        status: failed ? t.tr('HeaderError') : on ? t.tr('StatusOn') : t.tr('Off'),
        statusColor: failed ? 'red' : on ? 'green' : 'gray',
        legend: true,
        segments: [
            { label: t.tr('StatusOn'), value: on, color: 'green' },
            { label: t.tr('HeaderError'), value: failed, color: 'red' },
            { label: t.tr('Off'), value: off, color: 'gray' }
        ]
    });
}

// libraryCard
// Sums up the music library the songs import into: how many songs it holds, as one bar split into songs, albums, and artists.
//
// Inputs
// t [object]: The translations handle.
// config [object]: The plugin's configuration, or null when it could not be read.
// counts [object]: The library's Songs, Albums, and Artists, or null when they could not be read.
//
// Output
// [object]: The status card's options.
export function libraryCard(t, config, counts) {
    var card = { icon: 'library_music', title: t.tr('HeaderMusicLibrary'), tool: 'settings' };
    if (!config) return failedCard(t, card);
    if (!config.MusicLibraryId) return Object.assign(card, { value: 0, status: t.tr('StatusNotSet'), statusColor: 'orange', segments: [] });
    if (!counts) return failedCard(t, card);
    return Object.assign(card, {
        value: counts.Songs,
        status: t.tr('StatusReady'),
        statusColor: 'green',
        legend: true,
        segments: [
            { label: t.tr('Songs'), value: counts.Songs, color: 'blue' },
            { label: t.tr('Albums'), value: counts.Albums, color: 'purple' },
            { label: t.tr('Artists'), value: counts.Artists, color: 'teal' }
        ]
    });
}

// videoLibraryCard
// Sums up the home video library the videos import into: how many videos it holds, as one bar split into videos and folders.
//
// Inputs
// t [object]: The translations handle.
// config [object]: The plugin's configuration, or null when it could not be read.
// counts [object]: The library's Videos and Folders, or null when they could not be read.
//
// Output
// [object]: The status card's options.
export function videoLibraryCard(t, config, counts) {
    var card = { icon: 'video_library', title: t.tr('HeaderVideoLibrary'), tool: 'settings' };
    if (!config) return failedCard(t, card);
    if (!config.VideoLibraryId) return Object.assign(card, { value: 0, status: t.tr('StatusNotSet'), statusColor: 'orange', segments: [] });
    if (!counts) return failedCard(t, card);
    return Object.assign(card, {
        value: counts.Videos,
        status: t.tr('StatusReady'),
        statusColor: 'green',
        legend: true,
        segments: [
            { label: t.tr('HeaderVideos'), value: counts.Videos, color: 'blue' },
            { label: t.tr('Folders'), value: counts.Folders, color: 'purple' }
        ]
    });
}

// usersCard
// Sums up the users approved for audio, video, or both: how many there are, as one bar split into approved users, administrators, and everyone else.
//
// Inputs
// t [object]: The translations handle.
// config [object]: The plugin's configuration, or null when it could not be read.
// users [object[]]: The server's users, or null when they could not be read.
//
// Output
// [object]: The status card's options.
export function usersCard(t, config, users) {
    var card = { icon: 'group', title: t.tr('HeaderApprovedUsers'), tool: 'settings' };
    if (!config || !users) return failedCard(t, card);
    var approved = (config.ApprovedUserIds || []).concat(config.ApprovedVideoUserIds || []).map(function (id) { return String(id).replace(/-/g, '').toLowerCase(); });
    function isAdmin(user) { return !!(user.Policy && user.Policy.IsAdministrator); }
    function isApproved(user) { return !isAdmin(user) && approved.indexOf(String(user.Id).replace(/-/g, '').toLowerCase()) !== -1; }
    var picked = users.filter(isApproved);
    var admins = users.filter(isAdmin).length;
    return Object.assign(card, {
        value: picked.length,
        status: picked.length ? t.tr('StatusOn') : t.tr('Off'),
        statusColor: picked.length ? 'green' : 'gray',
        legend: true,
        segments: [
            { label: t.tr('LabelApproved'), value: picked.length, color: 'green' },
            { label: t.tr('LabelAdministrators'), value: admins, color: 'blue' },
            { label: t.tr('LabelOthers'), value: users.length - admins - picked.length, color: 'gray' }
        ]
    });
}

export default function (view) {
    'use strict';

    var Shared = null;
    var grid = null;

    // quiet
    // Turns a failed read into null, so one card says it failed and the rest still draw.
    function quiet(promise) {
        return promise.then(function (value) { return value; }, function () { return null; });
    }

    // total
    // Counts the items a Jellyfin list holds, without reading any of them.
    function total(path, query) {
        return ApiClient.getJSON(ApiClient.getUrl(path, Object.assign({ Limit: 0, Recursive: true }, query))).then(function (result) {
            return result.TotalRecordCount || 0;
        });
    }

    // libraryCounts
    // Counts the songs, albums, and artists in the music library the songs import into.
    function libraryCounts(config) {
        if (!config || !config.MusicLibraryId) return Promise.resolve(null);
        var id = config.MusicLibraryId;
        return Promise.all([
            total('Items', { ParentId: id, IncludeItemTypes: 'Audio' }),
            total('Items', { ParentId: id, IncludeItemTypes: 'MusicAlbum' }),
            total('Artists', { ParentId: id })
        ]).then(function (counts) { return { Songs: counts[0], Albums: counts[1], Artists: counts[2] }; });
    }

    // videoLibraryCounts
    // Counts the videos and folders in the home video library the videos import into.
    function videoLibraryCounts(config) {
        if (!config || !config.VideoLibraryId) return Promise.resolve(null);
        var id = config.VideoLibraryId;
        return Promise.all([
            total('Items', { ParentId: id, IncludeItemTypes: 'Video' }),
            total('Items', { ParentId: id, IncludeItemTypes: 'Folder' })
        ]).then(function (counts) { return { Videos: counts[0], Folders: counts[1] }; });
    }

    // render
    // Reads everything the cards show and draws them.
    function render() {
        var t = Shared.t;
        var config = quiet(Shared.getConfig());
        return Promise.all([
            quiet(Shared.apiRequest('Queue', 'GET')),
            quiet(Shared.apiRequest('Downloads', 'GET')),
            config,
            quiet(config.then(libraryCounts)),
            quiet(ApiClient.getUsers()),
            quiet(Shared.apiRequest('Videos', 'GET')),
            quiet(config.then(videoLibraryCounts)),
            quiet(Shared.apiRequest('Watches', 'GET'))
        ]).then(function (results) {
            var queue = results[0] && (results[0].Items || []);
            var downloads = results[1] && (Array.isArray(results[1]) ? results[1] : (results[1].Items || []));
            var videos = results[5] && (results[5].Items || []);
            var cards = [
                queueCard(t, queue),
                importCard(t, downloads && videos ? downloads.concat(videos) : null),
                watchCard(t, results[7]),
                results[2] && results[2].AudioEnabled === false ? null : libraryCard(t, results[2], results[3]),
                results[2] && results[2].VideoEnabled !== true ? null : videoLibraryCard(t, results[2], results[6]),
                usersCard(t, results[2], results[4])
            ].filter(Boolean).map(function (card) {
                var key = card.tool;
                card.onClick = function () { openTool(view, key); };
                return card;
            });
            if (grid) grid.setCards(cards);
        });
    }

    var page = createPage(view, {
        bind: function () {
            grid = createStatusCardGrid({ cards: [] });
            Shared.getEl('dashboardCards').appendChild(grid.element);
        },
        load: render
    });
    Shared = page.shared;
}
