// youtubeaudio_settings.js
// Drives the Settings tool, where each section saves its own part of the plugin config.

import {
    bindTileToSwitch,
    createPage,
    createCheckbox,
    createOrderedList,
    createSaveBar,
    createVideoFormatFields,
    fillLinks,
    videoOptionsOf
} from './configurationpage?name=youtubeaudio_shared.js';

// COVER_TEXT_KEYS
// The translation key that names each text line a generated cover can show, by stored key.
var COVER_TEXT_KEYS = { Artist: 'LabelArtistName', Album: 'LabelAlbumName', Year: 'LabelYear' };

// parseCoverText
// Turns the stored cover text settings into ordered rows, adding any line the stored order lacks.
//
// Inputs
// order [string]: Keys in display order, separated by commas.
// shown [string]: Keys that are turned on, separated by commas.
//
// Output
// [object[]]: One { key, on } row per line, in order.
function parseCoverText(order, shown) {
    var keys = String(order || 'Album,Artist,Year').split(',').filter(function (k) { return COVER_TEXT_KEYS[k]; });
    Object.keys(COVER_TEXT_KEYS).forEach(function (k) { if (keys.indexOf(k) === -1) keys.push(k); });
    var on = String(shown == null ? 'Album' : shown).split(',');
    return keys.map(function (k) { return { key: k, on: on.indexOf(k) !== -1 }; });
}

// formatCoverText
// Turns ordered cover text rows back into the stored settings.
//
// Inputs
// rows [object[]]: The { key, on } rows, in order.
//
// Output
// [object]: { order, shown } as keys separated by commas.
function formatCoverText(rows) {
    return {
        order: rows.map(function (r) { return r.key; }).join(','),
        shown: rows.filter(function (r) { return r.on; }).map(function (r) { return r.key; }).join(',')
    };
}

export default function (view) {
    'use strict';

    var Shared = null;
    var t = null;
    var _approvedUsers = null;
    var _approvedVideoUsers = null;
    var _videoFormat = null;
    var _coverText = null;
    var _saveBars = {};
    var _enable = {};
    var _tiles = {};

    // showUserImport
    // Shows the automatic import of approved users' downloads only while someone is approved.
    //
    // Inputs
    // kind [string]: Audio or Video.
    // ids [string[]]: The approved users.
    function showUserImport(kind, ids) {
        Shared.getEl('autoImportUser' + kind).hidden = !ids.length;
    }

    // buildUserPicker
    // Builds a picker of the users who are not administrators, who need no approval.
    //
    // Inputs
    // hostId [string]: The element it goes in.
    // kind [string]: Audio or Video.
    //
    // Output
    // [object]: The picker handle.
    function buildUserPicker(hostId, kind) {
        var picker = Shared.createUserMultiSelector({
            adminFilter: 'exclude',
            onChange: function (ids) { showUserImport(kind, ids); },
            emptyMessage: t.tr('MessageNoOtherUsers')
        });
        Shared.getEl(hostId).appendChild(picker.element);
        return picker;
    }

    // ensureCoverText
    // Builds the cover text list once, as a Stolon Ordered List whose rows each hold a checkbox.
    //
    // Output
    // [object]: The list handle, or null when its container is missing.
    function ensureCoverText() {
        if (_coverText) return _coverText;
        var container = Shared.getEl('coverTextList');
        if (!container) return null;
        _coverText = createOrderedList({
            onMove: function () { markDirty('albumArtContent'); },
            render: function (row) {
                return createCheckbox({
                    label: t.tr(COVER_TEXT_KEYS[row.key]),
                    checked: row.on,
                    onChange: function (checked) { row.on = checked; }
                }).element;
            },
            label: function (row) { return t.tr(COVER_TEXT_KEYS[row.key]); }
        });
        container.innerHTML = '';
        container.appendChild(_coverText.element);
        return _coverText;
    }

    // loadLibraries
    // Fills a library select with the server's libraries of its kind.
    //
    // Inputs
    // selectId [string]: The select.
    // route [string]: The route that lists the libraries.
    //
    // Output
    // [Promise]: Settles once the select is filled, or its list could not be read, which must not blank the page.
    function loadLibraries(selectId, route) {
        return Shared.apiRequest(route, 'GET').then(function (libraries) {
            var sel = Shared.getEl(selectId);
            while (sel.options.length > 1) sel.remove(1);
            (libraries || []).forEach(function (lib) {
                var opt = document.createElement('option');
                opt.value = lib.Id;
                opt.textContent = lib.Name;
                opt.dataset.path = lib.Path || '';
                sel.appendChild(opt);
            });
        }).catch(function () { return null; });
    }

    // showSubtitleLanguages
    // Shows the subtitle languages only while subtitles are saved.
    function showSubtitleLanguages() {
        Shared.getEl('videoSubtitleLanguages').hidden = Shared.getEl('selVideoSubtitles').value === 'Off';
    }

    // showKind
    // Shows whether a kind is on, and its sections only while it is.
    //
    // Inputs
    // kind [string]: Audio or Video.
    // on [boolean]: Whether it is on.
    function showKind(kind, on) {
        _enable[kind].setValue(on);
        _tiles[kind].refresh();
        Shared.getEl(kind.toLowerCase() + 'Options').hidden = !on;
    }

    // buildEnable
    // Builds the large checkbox that turns a kind on or off, which saves at once, and has the group's tile follow it.
    //
    // Inputs
    // kind [string]: Audio or Video.
    function buildEnable(kind) {
        _enable[kind] = createCheckbox({
            size: 'large',
            id: 'chk' + kind + 'Enabled',
            label: t.tr('LabelEnable' + kind),
            description: t.tr('Enable' + kind + 'Help'),
            onChange: function (on) {
                showKind(kind, on);
                Shared.saveConfigWith(function (config) { config[kind + 'Enabled'] = on; }).catch(function () {
                    showKind(kind, !on);
                    Shared.setStatus('enable' + kind + 'Status', t.tr('ErrorSave' + kind), true);
                });
            }
        });
        Shared.getEl('enable' + kind).appendChild(_enable[kind].element);
        _tiles[kind] = bindTileToSwitch(Shared.getEl(kind.toLowerCase() + 'Group'), Shared.getEl('chk' + kind + 'Enabled'));
    }

    // loadConfig
    // Reads the config and the libraries, and fills every section.
    function loadConfig() {
        Promise.all([
            Shared.getConfig(),
            loadLibraries('selMusicLibrary', 'Libraries'),
            loadLibraries('selVideoLibrary', 'Videos/Libraries')
        ]).then(function (results) {
            var config = results[0];
            showKind('Audio', config.AudioEnabled !== false);
            showKind('Video', config.VideoEnabled === true);
            Shared.getEl('selAudioFormat').value = config.AudioFormat || 'Opus';
            Shared.getEl('selMusicLibrary').value = config.MusicLibraryId || '';
            Shared.getEl('txtLibraryPath').value = config.MusicLibraryPath || '';
            Shared.getEl('chkReplaceDuplicates').checked = config.ReplaceDuplicates !== false;
            Shared.getEl('chkLookUpCatalog').checked = config.LookUpCatalogMetadata !== false;
            Shared.getEl('chkEmbedCoverArt').checked = config.EmbedCoverArt !== false;
            var coverText = ensureCoverText();
            if (coverText) coverText.setItems(parseCoverText(config.GeneratedCoverTextOrder, config.GeneratedCoverText));
            Shared.getEl('selCoverColors').value = config.GeneratedCoverColors || 'Album';
            Shared.getEl('txtCacheOverride').value = config.CacheDirectoryOverride || '';
            Shared.getEl('txtYtDlpPath').value = config.YtDlpPath || '';
            Shared.getEl('selVideoLibrary').value = config.VideoLibraryId || '';
            Shared.getEl('txtVideoLibraryPath').value = config.VideoLibraryPath || '';
            Shared.getEl('chkReplaceDuplicateVideos').checked = config.ReplaceDuplicateVideos === true;
            Shared.getEl('chkAutoImportAudio').checked = config.AutoImportAudio === true;
            Shared.getEl('chkAutoImportVideo').checked = config.AutoImportVideo === true;
            Shared.getEl('chkAutoImportUserAudio').checked = config.AutoImportUserAudio === true;
            Shared.getEl('chkAutoImportUserVideo').checked = config.AutoImportUserVideo === true;
            _videoFormat.setValue(videoOptionsOf(config));
            Shared.getEl('chkSaveVideoNfo').checked = config.SaveVideoNfo !== false;
            Shared.getEl('chkSaveVideoPoster').checked = config.SaveVideoPoster !== false;
            Shared.getEl('chkEmbedVideoChapters').checked = config.EmbedVideoChapters !== false;
            Shared.getEl('selVideoSubtitles').value = config.VideoSubtitles || 'Off';
            Shared.getEl('txtVideoSubtitleLanguages').value = config.VideoSubtitleLanguages || '';
            Shared.getEl('selVideoSponsorBlock').value = config.VideoSponsorBlock || 'Off';
            showSubtitleLanguages();
            _approvedUsers.setValue(config.ApprovedUserIds || []);
            _approvedVideoUsers.setValue(config.ApprovedVideoUserIds || []);
            showUserImport('Audio', config.ApprovedUserIds || []);
            showUserImport('Video', config.ApprovedVideoUserIds || []);
            Shared.getEl('txtMaxPublicPlaylistItems').value = typeof config.MaxPublicPlaylistItems === 'number' ? config.MaxPublicPlaylistItems : 200;
            Object.keys(_saveBars).forEach(function (id) { _saveBars[id].setDirty(false); });
        });
    }

    // bindLibraryPath
    // Fills a library path with the first folder of the library picked beside it.
    //
    // Inputs
    // selectId [string]: The library select.
    // pathId [string]: The path field.
    function bindLibraryPath(selectId, pathId) {
        Shared.bindEvent(selectId, 'change', function () {
            var sel = Shared.getEl(selectId);
            var option = sel.options[sel.selectedIndex];
            Shared.getEl(pathId).value = option && option.value && option.dataset.path ? option.dataset.path : '';
        });
    }

    // markDirty
    // Shows the unsaved line on one section's Save Bar.
    //
    // Inputs
    // contentId [string]: The section's content element.
    function markDirty(contentId) {
        if (_saveBars[contentId]) _saveBars[contentId].setDirty(true);
    }

    // addSaveBar
    // Puts a full width Save Bar at the end of one section, which saves that section's settings.
    //
    // Inputs
    // contentId [string]: The section's content element, which the bar ends.
    // savedText [string]: The line after a save, such as "Music library saved."
    // failedText [string]: The line after a failed save, such as "Could not save the music library."
    // mutator [function]: Writes the section's fields into the config.
    function addSaveBar(contentId, savedText, failedText, mutator) {
        var content = Shared.getEl(contentId);
        if (!content) return;
        var bar = createSaveBar({
            fill: true,
            savedText: savedText,
            failedText: failedText,
            onSave: function () { return Shared.saveConfigWith(mutator); }
        });
        _saveBars[contentId] = bar;
        content.appendChild(bar.element);
        // A field changed in the section marks it unsaved.
        content.addEventListener('input', function () { markDirty(contentId); });
        content.addEventListener('change', function () { markDirty(contentId); });
    }

    // showYtDlpIntro
    // Translates the yt-dlp section's intro, keeping its yt-dlp and Deno links in place.
    function showYtDlpIntro() {
        var intro = Shared.getEl('ytdlpIntro');
        if (!intro || !t.has('YtDlpIntro')) return;
        var links = Array.prototype.slice.call(intro.querySelectorAll('a'));
        fillLinks(intro, t.tr('YtDlpIntro'), links);
    }

    // updateYtDlp
    // Updates yt-dlp and Deno now and reports what the server did on the yt-dlp section's Save Bar.
    function updateYtDlp() {
        var btn = Shared.getEl('btnUpdateYtDlp');
        var bar = _saveBars.ytdlpContent;
        if (btn) btn.disabled = true;
        if (bar) bar.setState('saving', t.tr('MessageUpdatingYtDlp'));
        Shared.apiRequest('UpdateYtDlp', 'POST')
            .then(function (result) {
                if (bar) bar.setState('saved', (result && result.Message) || t.tr('MessageYtDlpUpdated'));
            })
            .catch(function (err) {
                return Shared.errorText(err, t.tr('ErrorUpdateYtDlp')).then(function (text) { if (bar) bar.setState('failed', text); });
            })
            .then(function () { if (btn) btn.disabled = false; });
    }

    // bindEvents
    // Wires the page's controls once, on the first viewshow.
    function bindEvents() {
        t = Shared.t;
        Shared.initCollapsibles();
        showYtDlpIntro();
        Shared.getEl('updateYtDlpHelp').textContent = t.format('UpdateYtDlpHelp', t.tr('ButtonUpdateYtDlp'));
        buildEnable('Audio');
        buildEnable('Video');

        bindLibraryPath('selMusicLibrary', 'txtLibraryPath');
        bindLibraryPath('selVideoLibrary', 'txtVideoLibraryPath');
        _approvedUsers = buildUserPicker('approvedUsersList', 'Audio');
        _approvedVideoUsers = buildUserPicker('approvedVideoUsersList', 'Video');
        _videoFormat = createVideoFormatFields(t);
        Shared.getEl('videoFormat').appendChild(_videoFormat.element);
        Shared.bindEvent('selVideoSubtitles', 'change', showSubtitleLanguages);

        addSaveBar('libraryContent', t.tr('MessageMusicLibrarySaved'), t.tr('ErrorSaveMusicLibrary'), function (config) {
            config.MusicLibraryId = Shared.getEl('selMusicLibrary').value || '';
            config.MusicLibraryPath = Shared.getEl('txtLibraryPath').value || '';
        });

        addSaveBar('formatContent', t.tr('MessageAudioFormatSaved'), t.tr('ErrorSaveAudioFormat'), function (config) {
            config.AudioFormat = Shared.getEl('selAudioFormat').value || 'Opus';
        });

        addSaveBar('importBehaviorContent', t.tr('MessageImportBehaviorSaved'), t.tr('ErrorSaveImportBehavior'), function (config) {
            config.AutoImportAudio = Shared.getEl('chkAutoImportAudio').checked;
            config.ReplaceDuplicates = Shared.getEl('chkReplaceDuplicates').checked;
            config.LookUpCatalogMetadata = Shared.getEl('chkLookUpCatalog').checked;
            config.EmbedCoverArt = Shared.getEl('chkEmbedCoverArt').checked;
        });

        addSaveBar('videoLibraryContent', t.tr('MessageVideoLibrarySaved'), t.tr('ErrorSaveVideoLibrary'), function (config) {
            config.VideoLibraryId = Shared.getEl('selVideoLibrary').value || '';
            config.VideoLibraryPath = Shared.getEl('txtVideoLibraryPath').value.trim();
        });

        addSaveBar('videoImportContent', t.tr('MessageVideoImportSaved'), t.tr('ErrorSaveVideoImport'), function (config) {
            config.AutoImportVideo = Shared.getEl('chkAutoImportVideo').checked;
            config.ReplaceDuplicateVideos = Shared.getEl('chkReplaceDuplicateVideos').checked;
        });

        addSaveBar('videoFormatContent', t.tr('MessageVideoFormatSaved'), t.tr('ErrorSaveVideoFormat'), function (config) {
            var format = _videoFormat.getValue();
            config.VideoMaxHeight = format.MaxHeight;
            config.VideoContainer = format.Container;
            config.VideoCodec = format.Codec;
            config.VideoAudioCodec = format.AudioCodec;
        });

        addSaveBar('videoExtrasContent', t.tr('MessageVideoExtrasSaved'), t.tr('ErrorSaveVideoExtras'), function (config) {
            config.SaveVideoNfo = Shared.getEl('chkSaveVideoNfo').checked;
            config.SaveVideoPoster = Shared.getEl('chkSaveVideoPoster').checked;
            config.EmbedVideoChapters = Shared.getEl('chkEmbedVideoChapters').checked;
            config.VideoSubtitles = Shared.getEl('selVideoSubtitles').value || 'Off';
            config.VideoSubtitleLanguages = Shared.getEl('txtVideoSubtitleLanguages').value.trim();
            config.VideoSponsorBlock = Shared.getEl('selVideoSponsorBlock').value || 'Off';
        });

        addSaveBar('cacheContent', t.tr('MessageCacheDirectorySaved'), t.tr('ErrorSaveCacheDirectory'), function (config) {
            config.CacheDirectoryOverride = Shared.getEl('txtCacheOverride').value || '';
        });

        addSaveBar('albumArtContent', t.tr('MessageAlbumArtSaved'), t.tr('ErrorSaveAlbumArt'), function (config) {
            var text = formatCoverText(_coverText ? _coverText.getItems() : parseCoverText(config.GeneratedCoverTextOrder, config.GeneratedCoverText));
            config.GeneratedCoverTextOrder = text.order;
            config.GeneratedCoverText = text.shown;
            config.GeneratedCoverColors = Shared.getEl('selCoverColors').value || 'Album';
        });

        addSaveBar('approvedUsersContent', t.tr('MessageApprovedUsersSaved'), t.tr('ErrorSaveApprovedUsers'), function (config) {
            config.ApprovedUserIds = _approvedUsers.getValue();
            config.AutoImportUserAudio = Shared.getEl('chkAutoImportUserAudio').checked;
        });

        addSaveBar('approvedVideoUsersContent', t.tr('MessageApprovedUsersSaved'), t.tr('ErrorSaveApprovedUsers'), function (config) {
            config.ApprovedVideoUserIds = _approvedVideoUsers.getValue();
            config.AutoImportUserVideo = Shared.getEl('chkAutoImportUserVideo').checked;
        });

        addSaveBar('playlistLimitContent', t.tr('MessagePlaylistLimitSaved'), t.tr('ErrorSavePlaylistLimit'), function (config) {
            var limit = parseInt(Shared.getEl('txtMaxPublicPlaylistItems').value, 10);
            if (!isNaN(limit) && limit >= 0) config.MaxPublicPlaylistItems = limit;
        });

        addSaveBar('ytdlpContent', t.tr('MessageYtDlpPathSaved'), t.tr('ErrorSaveYtDlpPath'), function (config) {
            config.YtDlpPath = Shared.getEl('txtYtDlpPath').value || '';
        });

        Shared.bindClick('btnUpdateYtDlp', updateYtDlp);

    }

    var page = createPage(view, {
        bind: bindEvents,
        load: loadConfig
    });
    Shared = page.shared;
}
