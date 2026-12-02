// youtubeaudio_dashboard.js
// Drives the Dashboard tool: one status card each for the queue, the files ready to import, the playlist imports, the music library, and the approved users. Each card charts what it counts and opens the tool it sums up. The page only reads.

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
    return Object.assign(card, { value: '—', status: t.tr('HeaderError'), statusColor: 'red', detail: t.tr('DashboardLoadFailed'), segments: [] });
}

// queueCard
// Sums up the queue: how many songs are in it, with a column for each status.
//
// Inputs
// t [object]: The translations handle.
// items [object[]]: The queue items, or null when they could not be read.
//
// Output
// [object]: The status card's options.
export function queueCard(t, items) {
    var card = { icon: 'download', title: t.tr('Queue'), tool: 'download' };
    if (!items) return failedCard(t, card);
    function count(code) { return items.filter(function (item) { return item.StatusCode === code; }).length; }
    var waiting = count(0);
    var running = count(1);
    var failed = count(4);
    card.value = waiting + running + failed;
    card.bars = [
        { label: t.tr('StatusQueued'), value: waiting, color: 'gray' },
        { label: t.tr('StatusDownloading'), value: running, color: 'blue' },
        { label: t.tr('StatusDownloaded'), value: count(2), color: 'green' },
        { label: t.tr('HeaderError'), value: failed, color: 'red' }
    ];
    if (failed) return Object.assign(card, { status: t.tr('HeaderError'), statusColor: 'red', detail: t.format('DashboardFailedCount', failed) });
    if (running) return Object.assign(card, { status: t.tr('StatusDownloading'), statusColor: 'blue', detail: t.format('DashboardWaitingCount', waiting) });
    if (waiting) return Object.assign(card, { status: t.tr('StatusQueued'), statusColor: 'orange', detail: t.format('DashboardWaitingCount', waiting) });
    return Object.assign(card, { status: t.tr('StatusIdle'), statusColor: 'gray', detail: t.tr('DashboardQueueEmpty') });
}

// importCard
// Sums up the downloaded files: how many wait to be imported, as one bar split into new songs and ones the library already has.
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
        detail: downloads.length ? t.tr('DashboardImportReady') : t.tr('DashboardImportEmpty'),
        legend: true,
        segments: [
            { label: t.tr('LabelNew'), value: downloads.length - known, color: 'green' },
            { label: t.tr('LabelInLibrary'), value: known, color: 'orange' }
        ]
    });
}

// playlistsCard
// Sums up the playlist imports in progress: how many there are, as one bar split into the songs added and the ones still to come.
//
// Inputs
// t [object]: The translations handle.
// targets [object[]]: The playlists being filled, or null when they could not be read.
//
// Output
// [object]: The status card's options.
export function playlistsCard(t, targets) {
    var card = { icon: 'queue_music', title: t.tr('HeaderPlaylists'), tool: 'download' };
    if (!targets) return failedCard(t, card);
    var total = 0;
    var added = 0;
    targets.forEach(function (target) { total += target.Total || 0; added += target.Added || 0; });
    return Object.assign(card, {
        value: targets.length,
        status: targets.length ? t.tr('StatusFilling') : t.tr('StatusIdle'),
        statusColor: targets.length ? 'blue' : 'gray',
        detail: targets.length ? targets.map(function (target) { return target.Name; }).join(', ') : t.tr('DashboardNoPlaylists'),
        legend: true,
        segments: [
            { label: t.tr('LabelAdded'), value: added, color: 'blue' },
            { label: t.tr('LabelPending'), value: Math.max(0, total - added), color: 'gray' }
        ]
    });
}

// libraryCard
// Sums up the music library setup, with a dot for the library and one for its path.
//
// Inputs
// t [object]: The translations handle.
// config [object]: The plugin's configuration, or null when it could not be read.
// libraries [object[]]: The server's music libraries, or null when they could not be read.
//
// Output
// [object]: The status card's options.
export function libraryCard(t, config, libraries) {
    var card = { icon: 'library_music', title: t.tr('HeaderMusicLibrary'), tool: 'settings' };
    if (!config) return failedCard(t, card);
    var library = (libraries || []).filter(function (lib) { return lib.Id === config.MusicLibraryId; })[0];
    var hasLibrary = !!config.MusicLibraryId;
    var hasPath = !!config.MusicLibraryPath;
    card.dots = [
        { color: hasLibrary ? 'green' : 'red', label: t.tr('LabelTargetLibrary') },
        { color: hasPath ? 'green' : 'red', label: t.tr('LabelLibraryPath') }
    ];
    card.value = (config.AudioFormat || 'Opus').toUpperCase();
    if (!hasLibrary || !hasPath) return Object.assign(card, { status: t.tr('StatusNotSet'), statusColor: 'red', detail: t.tr('DashboardLibraryMissing') });
    return Object.assign(card, { status: t.tr('StatusReady'), statusColor: 'green', detail: (library ? library.Name + ', ' : '') + config.MusicLibraryPath });
}

// usersCard
// Sums up the approved users: how many there are, as one bar split into approved users, administrators, and everyone else.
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
    var approved = (config.ApprovedUserIds || []).map(function (id) { return String(id).replace(/-/g, '').toLowerCase(); });
    function isAdmin(user) { return !!(user.Policy && user.Policy.IsAdministrator); }
    function isApproved(user) { return !isAdmin(user) && approved.indexOf(String(user.Id).replace(/-/g, '').toLowerCase()) !== -1; }
    var picked = users.filter(isApproved);
    var admins = users.filter(isAdmin).length;
    return Object.assign(card, {
        value: picked.length,
        status: picked.length ? t.tr('StatusOn') : t.tr('StatusOff'),
        statusColor: picked.length ? 'green' : 'gray',
        detail: picked.length ? picked.map(function (user) { return user.Name; }).join(', ') : t.tr('DashboardNoApprovedUsers'),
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

    // render
    // Reads everything the cards show and draws them.
    function render() {
        var t = Shared.t;
        return Promise.all([
            quiet(Shared.apiRequest('Queue', 'GET')),
            quiet(Shared.apiRequest('Downloads', 'GET')),
            quiet(Shared.apiRequest('Playlists', 'GET')),
            quiet(Shared.getConfig()),
            quiet(Shared.apiRequest('Libraries', 'GET')),
            quiet(ApiClient.getUsers())
        ]).then(function (results) {
            var queue = results[0] && (results[0].Items || []);
            var downloads = results[1] && (Array.isArray(results[1]) ? results[1] : (results[1].Items || []));
            var cards = [
                queueCard(t, queue),
                importCard(t, downloads),
                playlistsCard(t, results[2]),
                libraryCard(t, results[3], results[4]),
                usersCard(t, results[3], results[5])
            ].map(function (card) {
                var key = card.tool;
                card.onClick = function () { openTool(view, key); };
                return card;
            });
            if (grid) grid.setCards(cards);
        });
    }

    var page = createPage(view, {
        bind: function () {
            // Even rows keep every card at least 200 px wide. Five cards on the plain layout squeeze three into a row that fits two.
            grid = createStatusCardGrid({ cards: [], even: true });
            Shared.getEl('dashboardCards').appendChild(grid.element);
        },
        load: render
    });
    Shared = page.shared;
}
