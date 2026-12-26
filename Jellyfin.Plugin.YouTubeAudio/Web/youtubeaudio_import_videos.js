// youtubeaudio_import_videos.js
// Builds the video half of the Import tool, where downloaded videos are watched, renamed, and imported into the home video library.

import {
    createFilteredList,
    deleteDownloads,
    importResultMessage,
    openSidecar
} from './configurationpage?name=youtubeaudio_shared.js';

// lengthText
// Writes a video's length the way YouTube does, such as 4:05 or 1:02:09.
//
// Inputs
// seconds [number]: The length in seconds.
//
// Output
// [string]: The text, or an empty string when the length is not known.
export function lengthText(seconds) {
    if (!seconds) return '';
    var total = Math.round(seconds);
    var hours = Math.floor(total / 3600);
    var minutes = Math.floor(total / 60) % 60;
    var rest = String(total % 60).padStart(2, '0');
    return hours ? hours + ':' + String(minutes).padStart(2, '0') + ':' + rest : minutes + ':' + rest;
}

// createVideoImport
// Builds the list of downloaded videos.
//
// Inputs
// Shared [object]: The page's helper bag.
// host [HTMLElement]: Where the list goes.
// onCount [function]: Called with how many videos wait, each time they are read.
//
// Output
// [object]: { load }, where load() reads the videos and settles once they are drawn.
export function createVideoImport(Shared, host, onCount) {
    var t = Shared.t;
    var _videos = [];
    var _drafts = {};
    var _list = null;

    // reportError
    // Shows the server's reason, or a fallback, on the page's status line.
    //
    // Inputs
    // err [object]: The failed request.
    // fallback [string]: The message when the server gave no reason.
    function reportError(err, fallback) {
        return Shared.errorText(err, fallback).then(function (text) { Shared.setStatus('importStatus', text, true); });
    }

    // fileUrl
    // Returns the address of a video's file or poster. The token rides in the query, since media elements cannot send headers.
    //
    // Inputs
    // id [string]: The video's queue item id.
    // part [string]: Media or Poster.
    //
    // Output
    // [string]: The address.
    function fileUrl(id, part) {
        return ApiClient.getUrl('YouTubeAudio/Videos/' + encodeURIComponent(id) + '/' + part, { ApiKey: ApiClient.accessToken() });
    }

    // rowFor
    // Finds the drawn row of a video.
    //
    // Inputs
    // id [string]: The video's queue item id.
    //
    // Output
    // [HTMLElement]: The row, or null.
    function rowFor(id) {
        return host.querySelector('.yta-import-row[data-id="' + CSS.escape(id) + '"]');
    }

    // videoOf
    // Finds a video as it was last read or saved.
    //
    // Inputs
    // id [string]: The video's queue item id.
    //
    // Output
    // [object]: The VideoDownloadDto, or undefined.
    function videoOf(id) {
        return _videos.find(function (video) { return video.Id === id; });
    }

    // play
    // Opens a video in a sidecar with the browser's own player.
    //
    // Inputs
    // video [object]: The VideoDownloadDto.
    function play(video) {
        var player = document.createElement('video');
        player.controls = true;
        player.autoplay = true;
        player.className = 'yta-video-player';
        player.src = fileUrl(video.Id, 'Media');
        var error = document.createElement('div');
        error.className = 'stolon-status-text stolon-error';
        error.setAttribute('role', 'status');
        player.addEventListener('error', function () { if (player.getAttribute('src')) error.textContent = t.tr('ErrorPlayFile'); });
        var body = document.createElement('div');
        body.appendChild(player);
        body.appendChild(error);
        openSidecar({
            title: video.Title,
            subtitle: video.Channel,
            body: body,
            size: 'large',
            onClose: function () {
                player.pause();
                player.removeAttribute('src');
                player.load();
            }
        });
    }

    // changesOf
    // Returns a video's unsaved edits in the shape the Details route takes.
    //
    // Inputs
    // id [string]: The video's queue item id.
    //
    // Output
    // [object]: The VideoUpdateRequest, or null when nothing changed.
    function changesOf(id) {
        return _drafts[id] ? Object.assign({ Id: id }, _drafts[id]) : null;
    }

    // save
    // Saves edited details, then shows in each row where the video goes.
    //
    // Inputs
    // requests [object[]]: The VideoUpdateRequest list.
    //
    // Output
    // [Promise]: Settles once they are saved, and fails when the server refuses them.
    function save(requests) {
        if (!requests.length) return Promise.resolve();
        return Shared.apiRequest('Videos/Details', 'POST', requests).then(function (response) {
            ((response && response.Items) || []).forEach(function (saved) {
                delete _drafts[saved.Id];
                _videos = _videos.map(function (video) { return video.Id === saved.Id ? saved : video; });
                showSaved(saved);
            });
        });
    }

    // showSaved
    // Puts a saved video's details in its row without drawing the row again, so the focus and the player stay.
    //
    // Inputs
    // video [object]: The saved VideoDownloadDto.
    function showSaved(video) {
        var row = rowFor(video.Id);
        if (!row) return;
        row._show(video);
        var button = row.querySelector('.stolon-save');
        button.classList.remove('stolon-dirty');
        button.classList.add('stolon-success');
        setTimeout(function () { button.classList.remove('stolon-success'); }, 1000);
    }

    // renderRow
    // Draws one video as a panel, with its name, details, and save button on top, and its poster beside its fields.
    //
    // Inputs
    // listed [object]: The VideoDownloadDto the list holds.
    // index [number]: Its place in the list.
    // check [HTMLInputElement]: The row's selection checkbox, placed at the start of the header.
    //
    // Output
    // [HTMLElement]: The row.
    function renderRow(listed, index, check) {
        // A save changes the video without handing the list new items, so the saved copy is drawn.
        var item = videoOf(listed.Id) || listed;
        var esc = Shared.escapeHtml;
        var key = 'yta-video-' + String(item.Id).replace(/[^A-Za-z0-9_-]/g, '');
        function field(name, label, control, wide) {
            return '<div class="stolon-field' + (wide ? ' yta-video-wide' : '') + '"><label for="' + key + '-' + name + '">' + esc(label) + '</label>' + control + '</div>';
        }
        function input(name, type, extra) {
            return '<input type="' + type + '" id="' + key + '-' + name + '" data-field="' + name + '" class="stolon-edit-input" ' + (extra || '') + ' />';
        }
        var saveText = esc(t.tr('ButtonSaveDetails'));
        var facts = [item.Container, item.Height ? item.Height + 'p' : '', lengthText(item.Duration), Shared.formatSize(item.FileSize)];
        if (item.Subtitles && item.Subtitles.length) facts.push(t.tr('Subtitles') + ' ' + item.Subtitles.join(', '));

        var row = document.createElement('div');
        row.className = 'stolon-panel yta-import-row';
        row.setAttribute('data-id', item.Id);
        row.innerHTML =
            '<div class="stolon-panel-header yta-import-head">'
            + '<span class="yta-import-name"></span>'
            + '<div class="yta-import-tools">'
            + '<span class="stolon-edit-secondary">' + esc(facts.filter(Boolean).join(' · ')) + '</span>'
            + '<span class="yta-video-known" title="' + esc(t.tr('VideoInLibraryHelp')) + '">' + Shared.badge('orange', t.tr('LabelInLibrary')) + '</span>'
            + '<button type="button" class="stolon-row-btn stolon-save" title="' + saveText + '" aria-label="' + saveText + '"><span class="material-icons" aria-hidden="true">save</span></button>'
            + '</div>'
            + '</div>'
            + '<div class="stolon-panel-body yta-video-body">'
            + '<button type="button" class="yta-video-thumb" title="' + esc(t.tr('Play')) + '" aria-label="' + esc(t.tr('Play')) + '">'
            + (item.HasPoster ? '<img alt="" loading="lazy" src="' + esc(fileUrl(item.Id, 'Poster')) + '" />' : '')
            + '<span class="material-icons" aria-hidden="true">play_arrow</span></button>'
            + '<div class="yta-video-fields">'
            + field('Title', t.tr('LabelTitle'), input('Title', 'text'))
            + field('Date', t.tr('LabelDate'), input('Date', 'date'))
            + field('Description', t.tr('LabelDescription'), '<textarea id="' + key + '-Description" data-field="Description" class="stolon-edit-input" rows="3"></textarea>', true)
            + '<div class="fieldDescription yta-video-wide yta-video-path"></div>'
            + '</div>'
            + '</div>';
        // The note comes from yt-dlp, so it is set as text.
        if (item.Note) {
            var note = document.createElement('div');
            note.className = 'fieldDescription yta-video-wide';
            note.textContent = item.Note;
            row.querySelector('.yta-video-fields').appendChild(note);
        }

        var name = row.querySelector('.yta-import-name');
        var path = row.querySelector('.yta-video-path');
        var saveButton = row.querySelector('.stolon-save');
        var inputs = row.querySelectorAll('[data-field]');
        if (check) name.parentNode.insertBefore(check, name);

        // edit
        // Remembers an unsaved field, so it survives a refresh of the list.
        function edit(fieldName, value) {
            _drafts[item.Id] = _drafts[item.Id] || {};
            _drafts[item.Id][fieldName] = value;
            saveButton.classList.add('stolon-dirty');
            path.textContent = t.tr('MessageSaveToSeePath');
        }

        // Shows a saved video's details, with any unsaved edits on top.
        row._show = function (video) {
            var draft = _drafts[video.Id] || {};
            var shown = Object.assign({}, video, draft);
            inputs.forEach(function (control) {
                var value = shown[control.getAttribute('data-field')];
                control.value = value === null || value === undefined ? '' : value;
            });
            name.textContent = shown.Title;
            path.textContent = _drafts[video.Id] ? t.tr('MessageSaveToSeePath') : t.format('MessageImportsTo', video.Destination);
            row.querySelector('.yta-video-known').hidden = !video.InLibrary;
            saveButton.classList.toggle('stolon-dirty', !!_drafts[video.Id]);
        };
        row._show(item);

        inputs.forEach(function (control) {
            control.addEventListener('input', function () {
                edit(control.getAttribute('data-field'), control.value);
                if (control.getAttribute('data-field') === 'Title') name.textContent = control.value;
            });
        });
        row.querySelector('.yta-video-thumb').addEventListener('click', function () { play(videoOf(item.Id) || item); });
        saveButton.addEventListener('click', function () {
            var changes = changesOf(item.Id);
            if (changes) save([changes]).catch(function (err) { return reportError(err, t.tr('ErrorSaveDetails')); });
        });
        return row;
    }

    // importSelected
    // Saves any unsaved edits of the selected videos, then imports them into the library.
    //
    // Inputs
    // items [object[]]: The selected videos.
    function importSelected(items) {
        var ids = items.map(function (video) { return video.Id; });
        if (!ids.length) return;
        Shared.setStatus('importStatus', t.tr('MessageImporting'), false, { timeout: 0 });
        save(ids.map(changesOf).filter(Boolean))
            .then(function () { return Shared.apiRequest('Videos/Import', 'POST', { Ids: ids }); })
            .then(function (result) {
                var errors = (result && result.Errors) || [];
                var skipped = (result && result.SkippedIds) || [];
                Shared.setStatus('importStatus', [importResultMessage(t, result)].concat(errors.slice(0, 1)).join(' '), errors.length > 0 || skipped.length > 0);
                _list.clearSelection();
                return load();
            })
            .catch(function (err) { return reportError(err, t.tr('ErrorImportFiles')); });
    }

    // deleteSelected
    // Deletes the selected downloaded videos, after a confirm.
    //
    // Inputs
    // items [object[]]: The selected videos.
    function deleteSelected(items) {
        deleteDownloads(Shared, items.map(function (video) { return video.Id; }), 'importStatus').then(function (deleted) {
            if (!deleted) return;
            _list.clearSelection();
            load();
        });
    }

    // load
    // Reads the downloaded videos and draws them.
    //
    // Output
    // [Promise]: Settles once the list is drawn.
    function load() {
        return Shared.apiRequest('Videos', 'GET')
            .then(function (response) { _videos = (response && response.Items) || []; })
            .catch(function () { _videos = []; })
            .then(function () {
                var ids = _videos.map(function (video) { return video.Id; });
                Object.keys(_drafts).forEach(function (id) { if (ids.indexOf(id) === -1) delete _drafts[id]; });
                _list.setItems(_videos);
                onCount(_videos.length);
            });
    }

    _list = createFilteredList({
        items: [],
        rowKey: 'Id',
        render: renderRow,
        search: { keys: ['Title', 'Channel', 'Playlist'], placeholder: t.tr('PlaceholderSearchVideos'), label: t.tr('PlaceholderSearchVideos') },
        selectable: 'multiple',
        layout: 'plain',
        bulkActions: [
            { id: 'import', label: t.tr('Import'), icon: 'library_add', variant: 'primary', onClick: importSelected },
            { id: 'delete', label: t.tr('Delete'), icon: 'delete', variant: 'destructive', onClick: deleteSelected }
        ],
        onReload: load,
        reloadText: t.tr('Refresh'),
        emptyText: t.tr('MessageNoVideoDownloads'),
        label: t.tr('LabelDownloadedVideos')
    });
    var listHost = document.createElement('div');
    listHost.className = 'yta-import-list';
    listHost.appendChild(_list.element);
    host.appendChild(listHost);

    return { load: load };
}
