// youtubeaudio_download.js
// Drives the Download tool, where songs and videos are queued from each source.

import {
    countText,
    createPage,
    createChoiceGroup,
    createMediaCard,
    createCheckboxList,
    createFilePicker,
    createFilteredList,
    createKindChoice,
    createVideoFormatFields,
    fillLinks,
    openTool,
    queuedMessage,
    videoOptionsOf
} from './configurationpage?name=youtubeaudio_shared.js';

// playlistResultMessage
// Says what a playlist upload queued and what it left out.
//
// Inputs
// t [object]: The translations handle.
// result [object]: The server's PlaylistImportResult.
//
// Output
// [string]: The status message.
function playlistResultMessage(t, result) {
    result = result || {};
    var count = result.Items ? result.Items.length : 0;
    var source = result.Source || '';
    var parts = [result.PlaylistName
        ? countText(t, count, 'MessageTracksAddedNamedOne', 'MessageTracksAddedNamedMany', source, result.PlaylistName)
        : countText(t, count, 'MessageTracksAddedOne', 'MessageTracksAddedMany', source)];
    if (result.AlreadyInLibrary) parts.push(t.format('MessageLeftOutInLibrary', result.AlreadyInLibrary));
    if (result.AlreadyQueued) parts.push(t.format('MessageLeftOutQueued', result.AlreadyQueued));
    if (result.DuplicateTracks) parts.push(countText(t, result.DuplicateTracks, 'MessageLeftOutDuplicateOne', 'MessageLeftOutDuplicateMany'));
    if (result.LibraryUpgrades) parts.push(countText(t, result.LibraryUpgrades, 'MessageLibraryUpgradeOne', 'MessageLibraryUpgradeMany'));
    if (result.PlaylistsTracked) parts.push(countText(t, result.PlaylistsTracked, 'MessagePlaylistsTrackedOne', 'MessagePlaylistsTrackedMany'));
    if (result.SkippedRows) parts.push(countText(t, result.SkippedRows, 'MessageSkippedRowsOne', 'MessageSkippedRowsMany'));
    return parts.join(' ');
}

export default function (view) {
    'use strict';

    var Shared = null;
    var t = null;

    var _pendingUpload = null;
    var _ownerSelector = null;
    var _filePicker = null;
    var _playlistChoices = null;
    var _replaceList = null;
    var _replaceSongId = null;
    var _kind = null;
    var _source = 'youtube';
    var _videoFormat = null;
    var _videoFormatLoaded = false;

    // reportError
    // Shows the server's reason, or a fallback, on the page's status line.
    //
    // Inputs
    // err [object]: The failed request.
    // fallback [string]: The message when the server gave no reason.
    function reportError(err, fallback) {
        Shared.errorText(err, fallback).then(function (text) { Shared.setStatus('downloadStatus', text, true); });
    }

    // showKind
    // Shows the sources and fields for the chosen kind of download and remembers it in this browser.
    // A video only comes from a YouTube link, so the song sources hide and come back as they were for audio.
    //
    // Inputs
    // kind [string]: Audio or Video.
    function showKind(kind) {
        var isVideo = kind === 'Video';
        Shared.getEl('sourceChoices').hidden = isVideo;
        Shared.getEl('videoFields').hidden = !isVideo;
        showPanel(isVideo ? 'youtube' : _source);
        Shared.getEl('youTubeUrlHelp').textContent = t.tr(isVideo ? 'YouTubeUrlVideoHelp' : 'YouTubeUrlHelp');
        try { localStorage.setItem('yta-download-kind', kind); } catch (e) { return; }
    }

    // buildKind
    // Builds the large Audio and Video buttons and the video fields, and opens the kind used last.
    function buildKind() {
        var saved = null;
        try { saved = localStorage.getItem('yta-download-kind'); } catch (e) { saved = null; }
        var kind = saved === 'Video' ? 'Video' : 'Audio';
        _kind = createKindChoice(t, { value: kind, onChange: showKind });
        Shared.getEl('downloadKind').appendChild(_kind.element);
        _videoFormat = createVideoFormatFields(t);
        Shared.getEl('videoFormat').appendChild(_videoFormat.element);
        showKind(kind);
    }

    // loadSettings
    // Hides a kind that is off in Settings, and the choice when only one is on, and starts the video fields from the format there, once, so a choice made here stays while the page is open.
    function loadSettings() {
        Shared.getConfig()
            .then(function (config) {
                var on = { Audio: config.AudioEnabled !== false, Video: config.VideoEnabled === true };
                _kind.setShown('Audio', on.Audio);
                _kind.setShown('Video', on.Video);
                Shared.getEl('downloadKind').hidden = !on.Audio || !on.Video;
                Shared.getEl('kindsOff').hidden = on.Audio || on.Video;
                Shared.getEl('downloadBody').hidden = !on.Audio && !on.Video;
                if (!on[_kind.get()] && (on.Audio || on.Video)) {
                    _kind.set(on.Audio ? 'Audio' : 'Video');
                    showKind(_kind.get());
                }
                if (_videoFormatLoaded) return;
                _videoFormat.setValue(videoOptionsOf(config));
                _videoFormatLoaded = true;
            })
            .catch(function () { return null; });
    }

    // queueRequest
    // Reads the link and, for a video, its format. The server uses the format in Settings when none is sent.
    //
    // Inputs
    // url [string]: The link.
    //
    // Output
    // [object]: The QueueUrlRequest.
    function queueRequest(url) {
        if (_kind.get() !== 'Video') return { Url: url };
        return {
            Url: url,
            Kind: 'Video',
            Video: _videoFormatLoaded ? _videoFormat.getValue() : null
        };
    }

    // queueUrl
    // Queues the YouTube link in the field. A long playlist takes a while to read, so the page says so.
    function queueUrl() {
        var input = Shared.getEl('txtYouTubeUrl');
        var url = ((input || {}).value || '').trim();
        if (!url) {
            Shared.setStatus('downloadStatus', t.tr('MessageEnterYouTubeUrl'), true);
            return;
        }

        var btnQueue = Shared.getEl('btnQueue');
        if (btnQueue) btnQueue.disabled = true;
        Shared.setStatus('downloadStatus', t.tr('MessageReadingLink'), false, { timeout: 0 });
        Shared.apiRequest('Queue', 'POST', queueRequest(url))
            .then(function (result) {
                var queued = result && result.Items ? result.Items.length : 0;
                Shared.setStatus('downloadStatus', queuedMessage(t, queued, (result && result.Duplicates) || 0), !queued);
                input.value = '';
            })
            .catch(function (err) {
                if (btnQueue) btnQueue.disabled = false;
                reportError(err, t.tr('ErrorQueueLink'));
            });
    }

    // buildReplaceList
    // Builds the library song search as a Stolon Filtered List that picks one song.
    function buildReplaceList() {
        var host = Shared.getEl('replaceResults');
        if (!host || _replaceList) return;
        _replaceList = createFilteredList({
            fetch: function (query) {
                var text = (query.search || '').trim();
                if (!text) return [];
                return Shared.apiRequest('Songs?query=' + encodeURIComponent(text), 'GET').then(function (songs) { return songs || []; });
            },
            immediate: false,
            rowKey: 'Id',
            render: function (song) {
                return createMediaCard({
                    shape: 'square',
                    icon: 'music_note',
                    itemId: song.Id,
                    title: song.Title,
                    subtitle: [song.Artist, song.Album].filter(Boolean).join(' · ')
                });
            },
            search: { placeholder: t.tr('PlaceholderSearchSongs'), label: t.tr('LabelLibrarySong') },
            selectable: 'single',
            summary: false,
            maxHeight: 240,
            emptyText: t.tr('MessageNoSongsMatch'),
            onSelectionChange: function (ids) {
                _replaceSongId = ids.length ? ids[0] : null;
                updateReplaceButton();
            }
        });
        host.appendChild(_replaceList.element);
    }

    // updateReplaceButton
    // Turns on Queue replacement once a song is picked and a link is entered.
    function updateReplaceButton() {
        var btn = Shared.getEl('btnReplace');
        var url = Shared.getEl('txtReplaceUrl');
        if (btn) btn.disabled = !(_replaceSongId && url && url.value.trim());
    }

    // queueReplacement
    // Queues the link to replace the picked library song, and starts its download.
    function queueReplacement() {
        var url = Shared.getEl('txtReplaceUrl');
        if (!_replaceSongId || !url || !url.value.trim()) return;

        var btn = Shared.getEl('btnReplace');
        if (btn) btn.disabled = true;
        Shared.apiRequest('Queue/Replace', 'POST', { ItemId: _replaceSongId, Url: url.value.trim() })
            .then(function (item) {
                Shared.setStatus('downloadStatus', item && item.Title ? t.format('MessageReplacementQueued', item.Title) : t.tr('MessageReplacementQueuedUntitled'), false);
                url.value = '';
                _replaceList.clearSelection();
                _replaceList.setSearch('');
            })
            .catch(function (err) {
                reportError(err, t.tr('ErrorQueueReplacement'));
                updateReplaceButton();
            });
    }

    // readFileAsBase64
    // Reads a file's raw bytes as base64, so the server detects its text encoding rather than the browser.
    //
    // Inputs
    // file [File]: The chosen export.
    //
    // Output
    // [Promise<string>]: The base64 content.
    function readFileAsBase64(file) {
        return new Promise(function (resolve, reject) {
            var reader = new FileReader();
            reader.onload = function () {
                var result = String(reader.result || '');
                resolve(result.substring(result.indexOf(',') + 1));
            };
            reader.onerror = function () { reject(reader.error); };
            reader.readAsDataURL(file);
        });
    }

    // chosenFile
    // Returns the export file the picker holds.
    //
    // Output
    // [File]: The file, or null.
    function chosenFile() {
        var files = _filePicker ? _filePicker.getValue() : [];
        return files.length ? files[0] : null;
    }

    // resetPlaylistImport
    // Forgets the pending upload and hides the playlist picker.
    function resetPlaylistImport() {
        _pendingUpload = null;
        if (_playlistChoices) {
            _playlistChoices.destroy();
            _playlistChoices = null;
        }
        var choices = Shared.getEl('playlistChoices');
        if (choices) {
            choices.hidden = true;
            choices.innerHTML = '';
        }
        var btn = Shared.getEl('btnImportPlaylist');
        if (btn) {
            btn.querySelector('span').textContent = t.tr('ButtonQueuePlaylist');
            btn.disabled = !chosenFile();
        }
    }

    // buildFilePicker
    // Builds the export picker for the chosen service's file types.
    //
    // Inputs
    // source [string]: applemusic or spotify.
    function buildFilePicker(source) {
        var host = Shared.getEl('playlistFile');
        if (!host) return;
        var accept = source === 'spotify' ? '.csv,.zip' : '.txt,.xml';
        if (_filePicker && _filePicker.input.getAttribute('accept') === accept) return;
        if (_filePicker) _filePicker.destroy();
        host.innerHTML = '';
        _filePicker = createFilePicker({ accept: accept, onChange: resetPlaylistImport });
        host.appendChild(_filePicker.element);
        resetPlaylistImport();
    }

    // renderPlaylistChoices
    // Shows a checkbox per playlist when the export holds several, all checked.
    //
    // Inputs
    // playlists [object[]]: The PlaylistChoice list from the server.
    function renderPlaylistChoices(playlists) {
        var host = Shared.getEl('playlistChoices');
        if (!host) return;
        var btn = Shared.getEl('btnImportPlaylist');
        host.innerHTML = '';
        var intro = document.createElement('div');
        intro.className = 'fieldDescription';
        intro.textContent = t.format('MessageFilePlaylists', playlists.length);
        host.appendChild(intro);
        _playlistChoices = createCheckboxList({
            items: playlists,
            idKey: 'Id',
            value: playlists.map(function (p) { return p.Id; }),
            search: false,
            showSelectAll: true,
            renderRow: function (p) {
                return { label: p.Name, sublabel: countText(t, p.TrackCount, 'LabelTrackCountOne', 'TrackCount'), note: p.IsLibrary ? t.tr('LabelSongsOnly') : '' };
            },
            onChange: function (ids) { if (btn) btn.disabled = !ids.length; }
        });
        host.appendChild(_playlistChoices.element);
        host.hidden = false;
        if (btn) {
            btn.querySelector('span').textContent = t.tr('ButtonQueueSelected');
            btn.disabled = false;
        }
    }

    // importPlaylist
    // Uploads the export and queues its tracks. An export with several playlists comes back to pick from first.
    function importPlaylist() {
        var file = chosenFile();
        if (!file) {
            Shared.setStatus('downloadStatus', t.tr('MessageSelectPlaylistExport'), true);
            return;
        }

        var btn = Shared.getEl('btnImportPlaylist');
        if (btn) btn.disabled = true;
        var playlistIds = _playlistChoices ? _playlistChoices.getValue() : [];
        var upload = _pendingUpload
            ? Promise.resolve(_pendingUpload)
            : readFileAsBase64(file).then(function (content) {
                _pendingUpload = { FileName: file.name, Content: content };
                return _pendingUpload;
            });

        Shared.setStatus('downloadStatus', t.format('MessageReadingFile', file.name), false, { timeout: 0 });

        upload
            .then(function (body) {
                return Shared.apiRequest('Queue/Playlist', 'POST', {
                    FileName: body.FileName,
                    Content: body.Content,
                    PlaylistIds: playlistIds,
                    UserId: _ownerSelector ? _ownerSelector.getValue() : ''
                });
            })
            .then(function (result) {
                if (result && result.NeedsSelection) {
                    Shared.setStatus('downloadStatus', '', false);
                    renderPlaylistChoices(result.Playlists || []);
                    return;
                }
                Shared.setStatus('downloadStatus', playlistResultMessage(t, result), false);
                if (_filePicker) _filePicker.clear();
                resetPlaylistImport();
            })
            .catch(function (err) {
                reportError(err, t.tr('ErrorImportPlaylist'));
                if (btn) btn.disabled = false;
            });
    }

    // showPanel
    // Shows one source's form and hides the others.
    //
    // Inputs
    // source [string]: youtube, applemusic, spotify, or replace.
    function showPanel(source) {
        view.querySelectorAll('.yta-source-panel, .yta-source-help').forEach(function (el) {
            el.hidden = el.getAttribute('data-source').split(' ').indexOf(source) === -1;
        });
    }

    // showSource
    // Shows the form of the chosen song source and remembers it in this browser.
    //
    // Inputs
    // source [string]: youtube, applemusic, spotify, or replace.
    function showSource(source) {
        _source = source;
        showPanel(source);
        if (source === 'applemusic' || source === 'spotify') buildFilePicker(source);
        try { localStorage.setItem('yta-download-source', source); } catch (e) { return; }
    }

    // bindSourceChoices
    // Wires the source cards and opens the one used last.
    function bindSourceChoices() {
        var group = view.querySelector('#sourceChoices');
        if (!group) return;
        var choices = createChoiceGroup(group, { onChange: showSource });
        var saved = null;
        try { saved = localStorage.getItem('yta-download-source'); } catch (e) { saved = null; }
        var initial = group.querySelector('input[value="' + saved + '"]') ? saved : 'youtube';
        choices.set(initial);
        showSource(initial);
    }

    // showSpotifyHelp
    // Translates the Spotify export help, keeping its Exportify link in place.
    function showSpotifyHelp() {
        var help = Shared.getEl('spotifyHelp');
        if (!help || !t.has('SpotifyExportHelp')) return;
        fillLinks(help, t.tr('SpotifyExportHelp'), [help.querySelector('a')]);
    }

    // bindEvents
    // Wires the page's controls once, on the first viewshow.
    function bindEvents() {
        t = Shared.t;
        showSpotifyHelp();
        buildReplaceList();
        bindSourceChoices();
        buildKind();

        var btnQueue = Shared.bindClick('btnQueue', queueUrl);
        var urlInput = Shared.getEl('txtYouTubeUrl');
        if (urlInput) {
            urlInput.addEventListener('keydown', function (e) {
                if (e.key === 'Enter') { e.preventDefault(); queueUrl(); }
            });
            urlInput.addEventListener('input', function () {
                if (btnQueue) btnQueue.disabled = !urlInput.value.trim();
            });
        }

        var ownerContainer = Shared.getEl('playlistOwner');
        if (ownerContainer && !_ownerSelector) {
            _ownerSelector = Shared.createUserSelector({
                emptyLabel: t.tr('OptionNoPlaylists'),
                value: (window.ApiClient && ApiClient.getCurrentUserId) ? ApiClient.getCurrentUserId() : ''
            });
            ownerContainer.appendChild(_ownerSelector.element);
        }

        var replaceUrl = Shared.getEl('txtReplaceUrl');
        if (replaceUrl) {
            replaceUrl.addEventListener('input', updateReplaceButton);
            replaceUrl.addEventListener('keydown', function (e) {
                if (e.key === 'Enter') { e.preventDefault(); queueReplacement(); }
            });
        }

        Shared.bindClick('btnReplace', queueReplacement);
        Shared.bindClick('btnImportPlaylist', importPlaylist);
        Shared.bindClick('btnViewQueue', function () { openTool(view, 'queue'); });
    }

    var page = createPage(view, {
        bind: bindEvents,
        load: loadSettings
    });
    Shared = page.shared;
}
