// youtubeaudio_watch.js
// Drives the Watch tool, where YouTube playlists are added, changed, checked, turned off, and deleted. A scheduled task downloads what is new in each.

import {
    createPage,
    createCheckbox,
    createChoiceGroup,
    createFilteredList,
    createMediaCard,
    confirmDialog,
    openEditorSidecar,
    queuedMessage,
    relativeText
} from './configurationpage?name=youtubeaudio_shared.js';

// watchStatus
// Says how a watched playlist stands, as a badge.
//
// Inputs
// t [object]: The translations handle.
// watch [object]: The PlaylistWatchDto.
//
// Output
// [object]: { label, color }.
export function watchStatus(t, watch) {
    if (!watch.Enabled) return { label: t.tr('Off'), color: 'gray' };
    return watch.Error ? { label: t.tr('HeaderError'), color: 'red' } : { label: t.tr('StatusOn'), color: 'green' };
}

// checkText
// Says when a playlist was last checked and what that queued.
//
// Inputs
// t [object]: The translations handle.
// watch [object]: The PlaylistWatchDto.
// now [number]: The time now, in milliseconds.
//
// Output
// [string]: Such as "Checked 2 hours ago · 3 new".
export function checkText(t, watch, now) {
    var at = Date.parse(watch.CheckedAt || '');
    if (isNaN(at)) return '';
    var parts = [t.format('LabelCheckedAt', relativeText(Math.min(0, at - now)).text)];
    if (!watch.Error) parts.push(t.format('LabelLastQueued', watch.LastQueued));
    return parts.join(' \u00b7 ');
}

export default function (view) {
    'use strict';

    var Shared = null;
    var t = null;
    var _list = null;
    var _page = null;
    var _enabledKinds = { Audio: true, Video: true };

    // reportError
    // Shows the server's reason, or a fallback, on the page's status line.
    //
    // Inputs
    // err [object]: The failed request.
    // fallback [string]: The message when the server gave no reason.
    function reportError(err, fallback) {
        return Shared.errorText(err, fallback).then(function (text) { Shared.setStatus('watchStatus', text, true); });
    }

    // load
    // Reads the watched playlists and draws them, and learns which kinds are on.
    //
    // Output
    // [Promise]: Settles once the list is drawn.
    function load() {
        Shared.getConfig()
            .then(function (config) { _enabledKinds = { Audio: config.AudioEnabled !== false, Video: config.VideoEnabled === true }; })
            .catch(function () { return null; });
        return Shared.apiRequest('Watches', 'GET')
            .then(function (watches) { _list.setItems(watches || []); })
            .catch(function (err) { return reportError(err, t.tr('ErrorWatchesUnavailable')); });
    }

    // renderWatch
    // Draws one watched playlist as a Stolon media card with its status, its last check, and its actions.
    //
    // Inputs
    // watch [object]: The PlaylistWatchDto.
    //
    // Output
    // [object]: The media card handle.
    function renderWatch(watch) {
        var actions = {
            check: function () { checkNow(watch); },
            toggle: function () { toggle(watch); },
            edit: function () { edit(watch); },
            remove: function () { remove(watch); }
        };
        return createMediaCard({
            shape: 'square',
            icon: watch.Kind === 'Video' ? 'video_library' : 'queue_music',
            title: watch.Name,
            subtitle: t.tr(watch.Kind) + ' \u00b7 ' + watch.Url,
            status: watchStatus(t, watch),
            detail: checkText(t, watch, Date.now()),
            error: watch.Error,
            actions: [
                { label: t.tr('ButtonCheckNow'), icon: 'refresh', value: 'check', disabled: !_enabledKinds[watch.Kind] },
                { label: t.tr(watch.Enabled ? 'DisablePlugin' : 'EnablePlugin'), icon: watch.Enabled ? 'pause' : 'play_arrow', value: 'toggle' },
                { label: t.tr('Edit'), icon: 'edit', value: 'edit' },
                { label: t.tr('Delete'), icon: 'delete', value: 'remove' }
            ],
            onAction: function (value) { actions[value](); }
        });
    }

    // checkNow
    // Reads one playlist now and queues what is new in it.
    //
    // Inputs
    // watch [object]: The PlaylistWatchDto.
    function checkNow(watch) {
        Shared.setStatus('watchStatus', t.tr('MessageCheckingPlaylist'), false, { timeout: 0 });
        Shared.apiRequest('Watches/' + encodeURIComponent(watch.Id) + '/Check', 'POST')
            .then(function (result) {
                if (result.Watch.Error) Shared.setStatus('watchStatus', result.Watch.Error, true);
                else Shared.setStatus('watchStatus', result.Queued || result.Duplicates ? queuedMessage(t, result.Queued, result.Duplicates) : t.tr('MessageNothingNew'), false);
            })
            .catch(function (err) { return reportError(err, t.tr('ErrorCheckWatch')); })
            .then(load);
    }

    // toggle
    // Turns a watched playlist off, or on again.
    //
    // Inputs
    // watch [object]: The PlaylistWatchDto.
    function toggle(watch) {
        Shared.apiRequest('Watches/' + encodeURIComponent(watch.Id), 'POST', { Url: watch.Url, Name: watch.Name, Kind: watch.Kind, Enabled: !watch.Enabled })
            .catch(function (err) { return reportError(err, t.tr('ErrorSaveWatch')); })
            .then(load);
    }

    // remove
    // Deletes a watched playlist, after a confirm. What it downloaded stays.
    //
    // Inputs
    // watch [object]: The PlaylistWatchDto.
    //
    // Output
    // [Promise<boolean>]: Whether it was deleted.
    function remove(watch) {
        return confirmDialog(t.format('ConfirmDeleteWatch', watch.Name), {
            title: t.tr('HeaderDeleteWatch'),
            confirmText: t.tr('Delete'),
            destructive: true
        }).then(function (ok) {
            if (!ok) return false;
            return Shared.apiRequest('Watches/' + encodeURIComponent(watch.Id), 'DELETE')
                .then(function () { return true; })
                .catch(function (err) { return reportError(err, t.tr('ErrorDeleteWatch')).then(function () { return false; }); })
                .then(function (deleted) { return load().then(function () { return deleted; }); });
        });
    }

    // textField
    // Builds one labeled text field of the editor.
    //
    // Inputs
    // id [string]: The field's id.
    // label [string]: Its label.
    // help [string]: The line under it, or empty for none.
    // value [string]: Its text at first.
    //
    // Output
    // [object]: { element, input }.
    function textField(id, label, help, value) {
        var element = document.createElement('div');
        element.className = 'stolon-field';
        var text = document.createElement('label');
        text.setAttribute('for', id);
        text.textContent = label;
        var input = document.createElement('input');
        input.type = 'text';
        input.id = id;
        input.className = 'stolon-edit-input';
        input.value = value;
        element.append(text, input);
        if (help) {
            var line = document.createElement('div');
            line.className = 'fieldDescription';
            line.textContent = help;
            element.appendChild(line);
        }
        return { element: element, input: input };
    }

    // edit
    // Opens the editor of a watched playlist, or of a new one.
    //
    // Inputs
    // watch [object]: The PlaylistWatchDto, or null to add one.
    function edit(watch) {
        var kind = watch ? watch.Kind : (_enabledKinds.Audio ? 'Audio' : 'Video');
        var url = textField('watchUrl', t.tr('LabelPlaylistLink'), '', watch ? watch.Url : '');
        url.input.placeholder = 'https://www.youtube.com/playlist?list=PL\u2026';
        var name = textField('watchName', t.tr('LabelName'), t.tr('WatchNameHelp'), watch ? watch.Name : '');
        var kinds = createChoiceGroup(null, {
            label: t.tr('LabelDownloadAs'),
            value: kind,
            choices: ['Audio', 'Video']
                .filter(function (k) { return _enabledKinds[k] || k === kind; })
                .map(function (k) { return { value: k, name: t.tr(k), text: t.tr(k + 'KindHelp') }; }),
            onChange: showExisting
        });
        kinds.element.style.gridTemplateColumns = 'repeat(auto-fit, minmax(10rem, 1fr))';
        var enabled = createCheckbox({ label: t.tr('LabelWatchEnabled'), description: t.tr('WatchEnabledHelp'), checked: !watch || watch.Enabled });
        var existing = createCheckbox({ label: t.tr('LabelDownloadExisting'), description: t.tr('DownloadExistingHelp') });
        var status = document.createElement('div');
        status.className = 'stolon-status-text';
        status.setAttribute('role', 'status');
        var body = document.createElement('div');
        body.style.display = 'grid';
        body.style.gap = 'var(--stolon-gap-wide)';
        body.append(url.element, name.element, kinds.element, enabled.element, existing.element, status);

        // startsOver
        // Says whether saving reads the playlist from the start, as adding it or changing its link or kind does.
        function startsOver() {
            return !watch || url.input.value.trim() !== watch.Url || kinds.get() !== watch.Kind;
        }

        // showExisting
        // Offers to download what the playlist holds only when saving starts it over.
        function showExisting() { existing.element.hidden = !startsOver(); }

        // say
        // Shows a line at the end of the editor.
        function say(text, isError) {
            status.textContent = text;
            status.classList.toggle('stolon-error', !!isError);
        }

        url.input.addEventListener('input', showExisting);
        showExisting();
        openEditorSidecar({
            title: t.tr(watch ? 'HeaderEditWatch' : 'ButtonWatchPlaylist'),
            body: body,
            size: 'medium',
            page: _page,
            isNew: !watch,
            deleteText: t.tr('Delete'),
            autofocus: url.input,
            serialize: function () { return JSON.stringify([url.input.value, name.input.value, kinds.get(), enabled.getValue(), existing.getValue()]); },
            onSave: function () {
                say(startsOver() ? t.tr('MessageCheckingPlaylist') : '', false);
                return Shared.apiRequest(watch ? 'Watches/' + encodeURIComponent(watch.Id) : 'Watches', 'POST', {
                    Url: url.input.value.trim(),
                    Name: name.input.value.trim(),
                    Kind: kinds.get(),
                    Enabled: enabled.getValue(),
                    DownloadExisting: startsOver() && existing.getValue()
                }).then(function (result) {
                    var queued = result.Queued || result.Duplicates ? ' ' + queuedMessage(t, result.Queued, result.Duplicates) : '';
                    Shared.setStatus('watchStatus', t.tr('MessageWatchSaved') + queued, false);
                    load();
                    return true;
                }).catch(function (err) {
                    return Shared.errorText(err, t.tr('ErrorSaveWatch')).then(function (text) {
                        say(text, true);
                        return false;
                    });
                });
            },
            onDelete: function (close) { remove(watch).then(function (deleted) { if (deleted) close(); }); }
        });
    }

    // bindEvents
    // Builds the list once, on the first viewshow.
    function bindEvents() {
        t = Shared.t;
        Shared.getEl('watchIntro').textContent = t.tr('WatchIntro') + ' ' + t.format('WatchScheduleHelp', t.tr('TaskWatchPlaylists'));
        _list = createFilteredList({
            items: [],
            rowKey: 'Id',
            render: renderWatch,
            search: { keys: ['Name', 'Url'], placeholder: t.tr('PlaceholderSearchPlaylists'), label: t.tr('PlaceholderSearchPlaylists') },
            filters: [{
                name: 'Kind',
                label: t.tr('LabelAudioOrVideo'),
                kind: 'pills',
                options: [{ value: 'Audio', label: t.tr('Audio') }, { value: 'Video', label: t.tr('Video') }],
                test: function (item, values) { return values.indexOf(item.Kind) !== -1; }
            }],
            actions: [{ id: 'add', label: t.tr('ButtonWatchPlaylist'), icon: 'add', variant: 'primary', onClick: function () { edit(null); } }],
            emptyText: t.tr('MessageNoWatches'),
            label: t.tr('LabelWatchedPlaylists')
        });
        Shared.getEl('watchList').appendChild(_list.element);
    }

    _page = createPage(view, { bind: bindEvents, load: load });
    Shared = _page.shared;
}
