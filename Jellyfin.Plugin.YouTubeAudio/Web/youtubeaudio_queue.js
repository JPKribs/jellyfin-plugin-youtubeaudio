// youtubeaudio_queue.js
// Drives the Queue tool, where queued songs and videos are downloaded, given another link, or deleted, and where the playlists being filled show.

import {
    STATUS_STATES,
    countText,
    createPage,
    createMediaCard,
    createFilteredList,
    confirmDialog,
    promptSidecar,
    statusText
} from './configurationpage?name=youtubeaudio_shared.js';

// queueStates
// The queue statuses the Queue tool shows, as count card filters colored by meaning.
//
// Inputs
// t [object]: The translations handle.
//
// Output
// [object[]]: The filter options.
function queueStates(t) {
    return [
        { value: '0', label: t.tr('StatusQueued'), color: 'orange' },
        { value: '1', label: t.tr('StatusDownloading'), color: 'purple' },
        { value: '2', label: t.tr('StatusDownloaded'), color: 'green' },
        { value: '4', label: t.tr('HeaderError'), color: 'red' }
    ];
}

// visibleQueueItems
// Leaves out imported items, which belong to the Import tool.
//
// Inputs
// items [object[]]: Every queue item.
//
// Output
// [object[]]: The items the Queue tool shows.
function visibleQueueItems(items) {
    return (items || []).filter(function (item) { return item.StatusCode !== 3; });
}

export default function (view) {
    'use strict';

    var Shared = null;
    var t = null;
    var _allItems = [];
    var _sourceNames = {};
    var _queueList = null;
    var _targetList = null;
    var _poller = null;
    var _processingGraceUntil = 0;

    // reportError
    // Shows the server's reason, or a fallback, on the page's status line.
    //
    // Inputs
    // err [object]: The failed request.
    // fallback [string]: The message when the server gave no reason.
    function reportError(err, fallback) {
        Shared.errorText(err, fallback).then(function (text) { Shared.setStatus('queueStatus', text, true); });
    }

    // isPolling
    // Says whether downloads run now, or a batch started within the grace window while yt-dlp is still being set up.
    //
    // Output
    // [boolean]: Whether the queue should poll.
    function isPolling() {
        return _allItems.some(function (i) { return i.StatusCode === 1; }) || Date.now() < _processingGraceUntil;
    }

    // loadQueue
    // Reads the queue and redraws it, keeping the selection.
    //
    // Output
    // [Promise]: Settles once the queue is drawn.
    function loadQueue() {
        return Shared.apiRequest('Queue', 'GET')
            .then(function (response) { _allItems = (response && response.Items) || response || []; })
            .catch(function () { _allItems = []; })
            .then(renderQueue);
    }

    // renderQueue
    // Hands the queue to the list, and starts or stops polling.
    function renderQueue() {
        if (_queueList) _queueList.setItems(visibleQueueItems(_allItems));
        if (_poller) {
            if (isPolling()) _poller.start(false);
            else _poller.stop();
        }
    }

    // renderQueueRow
    // Draws one queue item as a Stolon media card with its status, its notes, and a Change link action.
    //
    // Inputs
    // item [object]: The queue item.
    //
    // Output
    // [object]: The media card handle.
    function renderQueueRow(item) {
        var title = item.Title || item.Url;
        var sub = item.Url;
        var isVideo = item.Kind === 'Video';

        // Playlist tracks show their artist, and have no URL until their YouTube match is found.
        if (item.Source) {
            if (item.Artist) title = item.Artist + ' – ' + title;
            var sourceName = _sourceNames[item.Source] || item.Source;
            sub = sourceName + ' · ' + (item.Url || t.tr('MessageMatchPending'));
        }

        var failed = item.StatusCode === 4;
        var notes = [];
        if (item.MatchNote && !failed) notes.push(item.MatchNote);
        if (item.ReplacesFileCount > 0) notes.push(t.tr('MessageReplacesSingle'));

        return createMediaCard({
            shape: 'square',
            icon: isVideo ? 'movie' : 'music_note',
            title: title,
            subtitle: sub,
            badges: item.MatchNote && !failed && !isVideo ? [{ label: t.tr('LabelCheckMatch'), color: 'orange' }] : [],
            // A video says how far along it is, since it can take a while.
            status: { label: statusText(t, item.StatusCode) + (item.StatusCode === 1 && typeof item.Progress === 'number' ? ' ' + item.Progress + '%' : ''), color: STATUS_STATES[item.StatusCode] || 'Queued' },
            detail: notes.join(' ') || null,
            error: failed ? (item.ErrorMessage || null) : null,
            // An item downloading now keeps its link until it finishes.
            actions: [{ label: t.tr('HeaderChangeLink'), icon: 'link', value: 'link', disabled: item.StatusCode === 1 }],
            onAction: function () { changeLink(item.Id); }
        });
    }

    // buildQueueList
    // Builds the queue as a Stolon Filtered List with status cards, a search, selection, and bulk actions.
    function buildQueueList() {
        var host = Shared.getEl('queueList');
        if (!host || _queueList) return;
        _queueList = createFilteredList({
            items: [],
            rowKey: 'Id',
            render: renderQueueRow,
            search: { keys: ['Title', 'Artist', 'Url'], placeholder: t.tr('PlaceholderSearchQueue'), label: t.tr('PlaceholderSearchQueue') },
            filters: [{
                name: 'Kind',
                label: t.tr('LabelAudioOrVideo'),
                kind: 'pills',
                options: [{ value: 'Audio', label: t.tr('Audio') }, { value: 'Video', label: t.tr('Video') }],
                test: function (item, values) { return values.indexOf(item.Kind) !== -1; }
            }, {
                name: 'Status',
                label: t.tr('LabelStatuses'),
                kind: 'cards',
                options: queueStates(t),
                test: function (item, values) { return values.indexOf(String(item.StatusCode)) !== -1; }
            }],
            selectable: 'multiple',
            bulkActions: [
                { id: 'download', label: t.tr('Download'), icon: 'download', variant: 'primary', onClick: processQueue },
                { id: 'delete', label: t.tr('Delete'), icon: 'delete', variant: 'destructive', onClick: deleteSelectedQueue }
            ],
            actions: [
                { id: 'cancel', label: t.tr('HeaderCancelDownloads'), icon: 'stop', variant: 'destructive', onClick: cancelDownloads, visible: isPolling }
            ],
            onReload: loadQueue,
            reloadText: t.tr('Refresh'),
            emptyText: t.tr('MessageNothingQueued'),
            label: t.tr('Queue')
        });
        host.appendChild(_queueList.element);
    }

    // changeLink
    // Asks for a new YouTube link for a queue item, then downloads from it with the item's details kept.
    //
    // Inputs
    // id [string]: The queue item.
    function changeLink(id) {
        promptSidecar([{
            name: 'url',
            label: t.tr('LabelYouTubeUrl'),
            placeholder: 'https://www.youtube.com/watch?v=dQw4w9WgXcQ',
            description: t.tr('ChangeLinkHelp'),
            required: true
        }], { title: t.tr('HeaderChangeLink'), submitText: t.tr('ButtonUseLink') }).then(function (values) {
            if (!values) return;
            Shared.apiRequest('Queue/' + encodeURIComponent(id) + '/Url', 'POST', { Url: (values.url || '').trim() })
                .then(function () {
                    _processingGraceUntil = Date.now() + 120000;
                    Shared.setStatus('queueStatus', t.tr('MessageLinkChanged'), false);
                    loadQueue();
                })
                .catch(function (err) { reportError(err, t.tr('ErrorUseLink')); });
        });
    }

    // deleteSelectedQueue
    // Removes the selected items from the queue, after a confirm.
    //
    // Inputs
    // items [object[]]: The selected queue items.
    function deleteSelectedQueue(items) {
        var ids = items.map(function (i) { return i.Id; });
        if (!ids.length) return;
        confirmDialog(countText(t, ids.length, 'ConfirmDeleteItemsOne', 'ConfirmDeleteItemsMany'), {
            title: t.tr('HeaderDeleteItems'),
            confirmText: t.tr('Delete'),
            destructive: true
        }).then(function (ok) {
            if (!ok) return;
            Shared.setStatus('queueStatus', t.tr('MessageDeleting'), false, { timeout: 0 });
            Shared.apiRequest('Queue/BatchDelete', 'POST', { Ids: ids })
                .then(function (result) {
                    var deleted = (result && result.Deleted) || 0;
                    var errors = (result && result.Errors) || 0;
                    var msg = countText(t, deleted, 'MessageDeletedItemsOne', 'MessageDeletedItemsMany');
                    if (errors > 0) msg += ' ' + countText(t, errors, 'ErrorDeleteItemsOne', 'ErrorDeleteItemsMany');
                    Shared.setStatus('queueStatus', msg, errors > 0);
                    _queueList.clearSelection();
                })
                .catch(function (err) { reportError(err, t.tr('ErrorDeleteItems')); })
                .then(loadQueue);
        });
    }

    // processQueue
    // Starts downloading the selected items in the background.
    //
    // Inputs
    // items [object[]]: The selected queue items.
    function processQueue(items) {
        var ids = items.map(function (i) { return i.Id; });
        if (!ids.length) return;
        Shared.setStatus('queueStatus', t.tr('MessageStarting'), false, { timeout: 0 });
        Shared.apiRequest('Queue/Process', 'POST', { Ids: ids })
            .then(function () {
                _processingGraceUntil = Date.now() + 120000;
                Shared.setStatus('queueStatus', t.tr('MessageDownloadStarted'), false);
                _queueList.clearSelection();
            })
            .catch(function (err) { reportError(err, t.tr('ErrorStartDownload')); })
            .then(loadQueue);
    }

    // cancelDownloads
    // Stops the running batch, after a confirm. Items not finished stay queued.
    function cancelDownloads() {
        confirmDialog(t.tr('ConfirmCancelDownloads'), {
            title: t.tr('HeaderCancelDownloads'),
            confirmText: t.tr('ButtonStop'),
            destructive: true
        }).then(function (ok) {
            if (!ok) return;
            Shared.apiRequest('Queue/Cancel', 'POST')
                .then(function (result) {
                    _processingGraceUntil = 0;
                    Shared.setStatus('queueStatus', result && result.Cancelled ? t.tr('MessageDownloadsCancelled') : t.tr('MessageNoDownloadsToCancel'), false);
                    loadQueue();
                })
                .catch(function (err) { reportError(err, t.tr('ErrorCancelDownloads')); });
        });
    }

    // loadPlaylistSources
    // Reads the playlist export formats, so queue rows can name the service each song came from.
    function loadPlaylistSources() {
        Shared.apiRequest('Playlists/Sources', 'GET')
            .then(function (sources) {
                (sources || []).forEach(function (source) { _sourceNames[source.Id] = source.Name; });
                if (_queueList) _queueList.redraw();
            })
            .catch(function () { return null; });
    }

    // renderTarget
    // Draws one playlist being filled as a Stolon media card, with its progress and a Stop action.
    //
    // Inputs
    // target [object]: The PlaylistTargetDto.
    //
    // Output
    // [object]: The media card handle.
    function renderTarget(target) {
        var progress = target.Total === 1 ? t.format('LabelAddedOfOneSong', target.Added) : t.format('LabelAddedOfSongs', target.Added, target.Total);
        return createMediaCard({
            shape: 'square',
            icon: 'queue_music',
            title: target.Name,
            subtitle: target.UserName + ' · ' + progress,
            detail: t.format('LabelSongsWaiting', target.Total - target.Added),
            actions: [{ label: t.tr('ButtonStop'), icon: 'stop', value: 'stop' }],
            onAction: function () { stopPlaylist(target.Id); }
        });
    }

    // buildTargetList
    // Builds the playlists being filled as a Stolon Filtered List, with Add library songs beside it.
    function buildTargetList() {
        var host = Shared.getEl('playlistTargets');
        if (!host || _targetList) return;
        _targetList = createFilteredList({
            items: [],
            rowKey: 'Id',
            render: renderTarget,
            search: false,
            summary: false,
            actions: [{ id: 'sync', label: t.tr('ButtonAddLibrarySongs'), icon: 'sync', onClick: syncPlaylists }],
            label: t.tr('LabelPlaylistImports')
        });
        host.appendChild(_targetList.element);
    }

    // loadPlaylistTargets
    // Shows the playlists being filled and how many songs each has so far.
    function loadPlaylistTargets() {
        Shared.apiRequest('Playlists', 'GET')
            .then(function (targets) {
                targets = targets || [];
                var section = Shared.getEl('playlistTargetsSection');
                if (section) section.hidden = targets.length === 0;
                if (_targetList) _targetList.setItems(targets);
            })
            .catch(function () { return null; });
    }

    // stopPlaylist
    // Stops filling a playlist, after a confirm. The Jellyfin playlist and its songs stay.
    //
    // Inputs
    // id [string]: The playlist import.
    function stopPlaylist(id) {
        confirmDialog(t.tr('ConfirmStopPlaylist'), {
            title: t.tr('HeaderStopPlaylistImport'),
            confirmText: t.tr('ButtonStop')
        }).then(function (ok) {
            if (!ok) return;
            Shared.apiRequest('Playlists/' + encodeURIComponent(id), 'DELETE')
                .catch(function (err) { reportError(err, t.tr('ErrorStopPlaylist')); })
                .then(loadPlaylistTargets);
        });
    }

    // syncPlaylists
    // Adds playlist songs that are already in the library, without waiting for a scan.
    function syncPlaylists() {
        Shared.apiRequest('Playlists/Sync', 'POST')
            .then(function (result) {
                Shared.setStatus('queueStatus', countText(t, (result && result.Added) || 0, 'MessageSongsAddedToPlaylistsOne', 'MessageSongsAddedToPlaylistsMany'), false);
            })
            .catch(function (err) { reportError(err, t.tr('ErrorAddToPlaylists')); })
            .then(loadPlaylistTargets);
    }

    // loadPage
    // Reloads the queue and playlist progress each time the page shows, with a poller the page stops on viewhide.
    //
    // Inputs
    // shared [object]: The page's helper bag.
    // page [object]: The page handle.
    function loadPage(shared, page) {
        _poller = page.createPoller(loadQueue, 3000);
        loadQueue();
        loadPlaylistSources();
        loadPlaylistTargets();
    }

    // bindEvents
    // Builds the page's lists once, on the first viewshow.
    function bindEvents() {
        t = Shared.t;
        _sourceNames.replace = t.tr('LabelReplacement');
        buildQueueList();
        buildTargetList();
    }

    var page = createPage(view, {
        bind: bindEvents,
        load: loadPage,
        // The page's poller is already stopped, so drop it before a late answer starts it again.
        onHide: function () { _poller = null; }
    });
    Shared = page.shared;
}
