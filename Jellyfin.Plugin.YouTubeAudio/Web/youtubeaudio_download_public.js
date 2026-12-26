// youtubeaudio_download_public.js
// The script of the page at /youtube, in the web client's signed in shell. An approved user queues a song, a video, or a playlist, and sees the queue under the form.

import { startWebClientShell, loadTranslations, createTranslations, webStatusTag, h } from './configurationpage?name=youtubeaudio_stolon.js';

// REFRESH_MS
// How often the queue is read again while the page shows.
export var REFRESH_MS = 10000;

// STATUS_KEYS
// The key that names each status of the queue, by status code.
var STATUS_KEYS = { 0: 'StatusWaiting', 1: 'StatusDownloading', 2: 'StatusDownloaded', 4: 'LabelFailed' };

// isPlaylistLink
// Says whether a link names many videos, so one title does not fit it.
//
// Inputs
// url [string]: The link.
//
// Output
// [boolean]: Whether it is a playlist's or a channel's.
export function isPlaylistLink(url) {
    return /\/playlist|\/@|\/channel\/|\/c\/|\/user\//i.test(url);
}

// readRequest
// Checks the form and turns it into the request to send.
//
// Inputs
// kind [string]: Audio or Video.
// form [object]: The trimmed url, artist, album, year, and title.
//
// Output
// [object]: { body }, or { error } with the key of what is missing.
export function readRequest(kind, form) {
    var body = { Url: form.url, Kind: kind, Title: form.title || null };
    if (kind === 'Video') return form.url ? { body: body } : { error: 'MessageEnterYouTubeUrl' };
    if (!form.url || !form.artist || !form.album || !form.year) return { error: 'MessageEnterDetails' };
    var year = parseInt(form.year, 10);
    if (isNaN(year)) return { error: 'MessageEnterYear' };
    return { body: Object.assign(body, { Artist: form.artist, Album: form.album, Year: year }) };
}

// resultText
// Says what a request queued, and what was left out because its name is taken.
//
// Inputs
// t [object]: The page's translations.
// kind [string]: Audio or Video.
// result [object]: The server's Queued and Duplicates.
//
// Output
// [string]: The message.
export function resultText(t, kind, result) {
    var queued = result.Queued || 0;
    var duplicates = result.Duplicates || 0;
    var one = kind === 'Video' ? 'MessageVideosQueuedOne' : 'MessageTracksQueuedOne';
    var many = kind === 'Video' ? 'MessageVideosQueuedMany' : 'MessageTracksQueuedMany';
    var parts = [];
    if (queued || !duplicates) parts.push(t.format(queued === 1 ? one : many, queued));
    if (duplicates) parts.push(t.format(duplicates === 1 ? 'MessageDuplicateVideosOne' : 'MessageDuplicateVideosMany', duplicates));
    return parts.join(' ');
}

// start
// Runs the page once the viewer is signed in and approved.
//
// Inputs
// doc [Document]: The page.
//
// Output
// [Promise]: Resolves once the page is drawn, with a stop function that ends its refresh, or null when the viewer may not see it.
export async function start(doc) {
    var started = startWebClientShell({ translations: 'YouTubeAudio/Translations' });
    var t = await loadTranslations('YouTubeAudio/Translations').catch(function () { return createTranslations({}); });
    t.apply(doc.body);
    var session = await started;
    if (!session) return null;
    var byId = function (id) { return doc.getElementById(id); };
    var value = function (id) { return (byId(id).value || '').trim(); };
    var kind = 'Audio';
    var drawn = '';

    // request
    // Asks a route as the viewer, for messages in their language.
    var request = function (path, init) {
        return session.request(path, Object.assign({}, init, { headers: Object.assign({ Accept: 'application/json', 'X-Jellyfin-Plugin-Language': t.language || '' }, init && init.headers) }));
    };

    // showKind
    // Shows the fields for a song or a video.
    var showKind = function (next) {
        kind = next;
        byId('audioFields').hidden = kind === 'Video';
        byId('intro').textContent = t.tr(kind === 'Video' ? 'RequestVideoIntro' : 'RequestDownloadIntro');
        byId('kinds').querySelectorAll('[data-kind]').forEach(function (button) {
            var on = button.getAttribute('data-kind') === kind;
            button.classList.toggle('button-submit', on);
            button.setAttribute('aria-pressed', String(on));
        });
    };

    // syncTitle
    // Turns the title off for a link that names many videos.
    var syncTitle = function () {
        var many = isPlaylistLink(value('url'));
        byId('title').disabled = many;
        if (many) byId('title').value = '';
        byId('titleHelp').textContent = t.tr(many ? 'PlaceholderNotForPlaylists' : 'PlaceholderTitleFromVideo');
    };

    // suggest
    // Fills a field's suggestions from the library as the viewer types, after a short pause.
    var suggest = function (field, route, more) {
        var timer = null;
        byId(field).addEventListener('input', function () {
            clearTimeout(timer);
            var query = value(field);
            var list = byId(field + 'List');
            if (query.length < 2) { list.replaceChildren(); return; }
            timer = setTimeout(function () {
                request('YouTube/Download/' + route + '?query=' + encodeURIComponent(query) + (more ? more() : ''))
                    .then(function (r) { return r.ok ? r.json() : []; })
                    .then(function (names) { list.replaceChildren.apply(list, (names || []).map(function (name) { return h('option', { value: name }); })); })
                    .catch(function () { return null; });
            }, 300);
        });
    };

    // row
    // Draws one queued song or video as a row of the web client's paper list, with its status at the end.
    var row = function (item) {
        var end = h('div', {});
        end.innerHTML = webStatusTag(t.tr(STATUS_KEYS[item.StatusCode] || 'StatusWaiting'));
        return h('div', { class: 'listItem listItem-border' }, [
            h('span', { class: 'material-icons listItemIcon listItemIcon-transparent', 'aria-hidden': 'true', text: item.Kind === 'Video' ? 'movie' : 'music_note' }),
            h('div', { class: 'listItemBody two-line' }, [
                h('h3', { class: 'listItemBodyText', text: item.Title || t.tr('LabelTitleUnknown') }),
                h('div', { class: 'listItemBodyText secondary', text: [item.Artist, item.Album, item.Source].filter(Boolean).join(' · ') })
            ]),
            end
        ]);
    };

    // loadQueue
    // Reads the queue and draws it when it changed. A failed read keeps the last one.
    var loadQueue = function () {
        return request('YouTube/Queue/Items').then(function (r) {
            if (!r.ok) throw new Error('HTTP ' + r.status);
            return r.json();
        }).then(function (items) {
            byId('queueSection').hidden = false;
            var now = JSON.stringify(items);
            if (now === drawn) return;
            drawn = now;
            byId('queueList').replaceChildren.apply(byId('queueList'), items.map(row));
            byId('queueList').hidden = !items.length;
            byId('queueEmpty').hidden = !!items.length;
        }).catch(function () { return null; });
    };

    // submit
    // Sends the form, and says what was queued or what is wrong.
    var submit = function () {
        var read = readRequest(kind, { url: value('url'), artist: value('artist'), album: value('album'), year: value('year'), title: value('title') });
        if (read.error) { session.toast.show(t.tr(read.error)); return; }
        byId('submit').disabled = true;
        session.toast.show(t.tr('MessageReadingLink'));
        request('YouTube/Download/Submit', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(read.body) })
            .then(function (r) { return r.json().catch(function () { return {}; }).then(function (data) { return { ok: r.ok, data: data }; }); })
            .then(function (result) {
                if (!result.ok) { session.toast.show(result.data.Error || t.tr('ErrorSubmit')); return null; }
                session.toast.show(resultText(t, read.body.Kind, result.data));
                byId('downloadForm').reset();
                syncTitle();
                return loadQueue();
            })
            .catch(function () { session.toast.show(t.tr('ErrorServerUnreachable')); })
            .then(function () { byId('submit').disabled = false; });
    };

    var info = await request('YouTube/Download/Info').then(function (r) { return r.ok ? r.json() : {}; }).catch(function () { return {}; });
    if (info.Audio || info.Video) {
        byId('kinds').hidden = !(info.Audio && info.Video);
        byId('kinds').addEventListener('click', function (e) {
            var button = e.target.closest('[data-kind]');
            if (button) showKind(button.getAttribute('data-kind'));
        });
        suggest('artist', 'Artists');
        suggest('album', 'Albums', function () { return value('artist') ? '&artist=' + encodeURIComponent(value('artist')) : ''; });
        byId('url').addEventListener('input', syncTitle);
        byId('downloadForm').addEventListener('submit', function (e) { e.preventDefault(); submit(); });
        showKind(info.Audio ? 'Audio' : 'Video');
        syncTitle();
        byId('downloadForm').hidden = false;
    } else {
        byId('kindsOff').hidden = false;
    }

    // The worker keeps the page's copy for the installed app.
    if (globalThis.isSecureContext && navigator.serviceWorker) navigator.serviceWorker.register(new URL('youtube/sw.js', doc.baseURI).href).catch(function () { return null; });

    var timer = setInterval(function () { if (!doc.hidden) loadQueue(); }, REFRESH_MS);
    doc.addEventListener('visibilitychange', function () { if (!doc.hidden) loadQueue(); });
    await loadQueue();
    return function () { clearInterval(timer); };
}

if (typeof document !== 'undefined' && document.getElementById('downloadForm')) {
    start(document);
}
