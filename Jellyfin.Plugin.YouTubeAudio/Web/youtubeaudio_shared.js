// youtubeaudio_shared.js
// Holds the tool list, the tool app, the page wrapper, and the translations, and passes on each Stolon builder the pages use.
//
// The plugin is one page, youtubeaudio, whose sidebar lists every tool, and each tool is its own registered page that Stolon's tool app swaps in place.

import {
    bindTileToSwitch,
    createConfigPage,
    createAudioPlayer,
    createCheckbox,
    createCheckboxList,
    createChoiceGroup,
    createFilePicker,
    createFilteredList,
    createImagePicker,
    createMediaCard,
    createOrderedList,
    createPillGroup,
    createSaveBar,
    createSelectField,
    createStatusCardGrid,
    createToolApp,
    confirmDialog,
    loadTranslations,
    openEditorSidecar,
    openSidecar,
    openTool,
    promptSidecar,
    relativeText
} from './configurationpage?name=youtubeaudio_stolon.js';

export {
    bindTileToSwitch,
    createAudioPlayer,
    createCheckbox,
    createCheckboxList,
    createChoiceGroup,
    createFilePicker,
    createFilteredList,
    createImagePicker,
    createMediaCard,
    createOrderedList,
    createSaveBar,
    createStatusCardGrid,
    confirmDialog,
    openEditorSidecar,
    openSidecar,
    openTool,
    promptSidecar,
    relativeText
};

// PLUGIN_ID
// The plugin's id, which names its configuration.
export var PLUGIN_ID = '7323ea64-a200-4265-ab8f-e7ae27d06c38';

// STATUS_STATES
// Maps each queue status code to the Stolon badge state that colors it.
export var STATUS_STATES = { 0: 'Queued', 1: 'Downloading', 2: 'Downloaded', 3: 'Imported', 4: 'Error' };

// TRANSLATIONS
// The plugin's strings in the viewer's language, loaded once for every page.
var TRANSLATIONS = loadTranslations('YouTubeAudio/Translations');

// _t
// The loaded strings, or null until they arrive.
var _t = null;
TRANSLATIONS.then(function (t) { _t = t; });

// tr
// Reads one string, or its English while the strings load.
//
// Inputs
// key [string]: The translation key.
// english [string]: The US English, shown until the strings load.
//
// Output
// [string]: The text.
function tr(key, english) {
    return _t ? _t.tr(key, english) : english;
}

// statusText
// Names a queue status in the viewer's language.
//
// Inputs
// t [object]: The translations handle.
// statusCode [number]: The item's StatusCode.
//
// Output
// [string]: Such as "Queued".
export function statusText(t, statusCode) {
    switch (statusCode) {
        case 1: return t.tr('StatusDownloading');
        case 2: return t.tr('StatusDownloaded');
        case 3: return t.tr('StatusImported');
        case 4: return t.tr('HeaderError');
        default: return t.tr('StatusQueued');
    }
}

// countText
// Says a count in a sentence with the right plural, one key for one and another for any other count.
//
// Inputs
// t [object]: The translations handle.
// count [number]: How many.
// oneKey [string]: The key for a count of 1.
// manyKey [string]: The key for any other count, with {0} for the count.
// ...rest [any]: The values for {1}, {2} and on.
//
// Output
// [string]: Such as "Deleted 3 items."
export function countText(t, count, oneKey, manyKey, ...rest) {
    return t.format(count === 1 ? oneKey : manyKey, count, ...rest);
}

// createKindSwitch
// Builds the Audio and Video pills that choose which of the two a tool shows.
//
// Inputs
// t [object]: The translations handle.
// opts [object]: value, Audio or Video at first (default Audio), and onChange, called with the new value.
//
// Output
// [object]: { element, get, set, setCounts, destroy }, where setCounts(audio, video) puts how many each holds after its name.
export function createKindSwitch(t, opts) {
    var element = document.createElement('div');
    element.className = 'stolon-pill-group';
    element.setAttribute('role', 'group');
    element.setAttribute('aria-label', t.tr('LabelAudioOrVideo'));
    var pills = {};
    ['Audio', 'Video'].forEach(function (kind) {
        var pill = document.createElement('button');
        pill.type = 'button';
        pill.className = 'stolon-pill';
        pill.setAttribute('data-value', kind);
        pill.textContent = t.tr(kind);
        pills[kind] = pill;
        element.appendChild(pill);
    });
    var group = createPillGroup(element, { onChange: function (value) { if (value) opts.onChange(value); } });
    group.set(opts.value || 'Audio');
    return {
        element: element,
        get: group.get,
        set: group.set,
        setCounts: function (audio, video) {
            pills.Audio.textContent = t.tr('Audio') + ' ' + audio;
            pills.Video.textContent = t.tr('Video') + ' ' + video;
        },
        destroy: group.destroy
    };
}

// createKindChoice
// Builds the two large Audio and Video buttons that choose what to download.
//
// Inputs
// t [object]: The translations handle.
// opts [object]: value, Audio or Video at first (default Audio), and onChange, called with the new value.
//
// Output
// [object]: { element, get, set, setShown, destroy }, where setShown(kind, shown) hides a button whose kind is off.
export function createKindChoice(t, opts) {
    var icons = { Audio: 'music_note', Video: 'movie' };
    var choices = createChoiceGroup(null, {
        label: t.tr('LabelAudioOrVideo'),
        value: opts.value || 'Audio',
        choices: ['Audio', 'Video'].map(function (kind) { return { value: kind, name: t.tr(kind), text: t.tr(kind + 'KindHelp') }; }),
        onChange: opts.onChange
    });
    choices.element.classList.add('yta-kind-choices');
    choices.element.querySelectorAll('.stolon-choice').forEach(function (card) {
        var icon = document.createElement('span');
        icon.className = 'material-icons yta-kind-icon';
        icon.setAttribute('aria-hidden', 'true');
        icon.textContent = icons[card.querySelector('input').value];
        card.insertBefore(icon, card.querySelector('.stolon-choice-name'));
    });
    return {
        element: choices.element,
        get: choices.get,
        set: choices.set,
        setShown: function (kind, shown) { choices.element.querySelector('input[value="' + kind + '"]').closest('.stolon-choice').hidden = !shown; },
        destroy: choices.destroy
    };
}

// queuedMessage
// Says what a link or a watched playlist queued, and how many videos were left out because their name is taken.
//
// Inputs
// t [object]: The translations handle.
// queued [number]: How many were queued.
// duplicates [number]: How many were left out.
//
// Output
// [string]: The status message.
export function queuedMessage(t, queued, duplicates) {
    var parts = [];
    if (queued || !duplicates) parts.push(countText(t, queued, 'MessageItemsQueuedOne', 'MessageItemsQueuedMany'));
    if (duplicates) parts.push(countText(t, duplicates, 'MessageDuplicateVideosOne', 'MessageDuplicateVideosMany'));
    return parts.join(' ');
}

// createVideoFormatFields
// Builds the four selects that set a video's quality and file type, for Download and Settings. WebM cannot hold H.264 or AAC, so choosing it turns those off.
//
// Inputs
// t [object]: The translations handle.
//
// Output
// [object]: { element, getValue, setValue }, where a value is a VideoOptions.
export function createVideoFormatFields(t) {
    var best = t.tr('OptionBestAvailable');
    var fields = {
        MaxHeight: createSelectField({
            label: t.tr('Quality'),
            help: t.tr('VideoQualityHelp'),
            options: [[0, best], [2160, '4K (2160p)'], [1440, '1440p'], [1080, '1080p'], [720, '720p'], [480, '480p'], [360, '360p']]
                .map(function (o) { return { value: String(o[0]), text: o[1] }; })
        }),
        Container: createSelectField({
            label: t.tr('LabelFileType'),
            help: t.tr('VideoFileTypeHelp'),
            options: [{ value: 'Mp4', text: 'MP4 (.mp4)' }, { value: 'Mkv', text: 'MKV (.mkv)' }, { value: 'Webm', text: 'WebM (.webm)' }]
        }),
        Codec: createSelectField({
            label: t.tr('LabelVideoCodec'),
            help: t.tr('VideoCodecHelp'),
            options: [{ value: 'H264', text: 'H.264' }, { value: 'Vp9', text: 'VP9' }, { value: 'Av1', text: 'AV1' }, { value: 'Any', text: best }]
        }),
        AudioCodec: createSelectField({
            label: t.tr('LabelAudioCodec'),
            help: t.tr('VideoAudioCodecHelp'),
            options: [{ value: 'Aac', text: 'AAC' }, { value: 'Opus', text: 'Opus' }]
        })
    };
    var element = document.createElement('div');
    element.className = 'yta-video-format';
    Object.keys(fields).forEach(function (name) { element.appendChild(fields[name].element); });

    // fitContainer
    // Turns off what the chosen file type cannot hold, and moves the choice off it.
    function fitContainer() {
        var webm = fields.Container.getValue() === 'Webm';
        [[fields.Codec, 'H264', 'Vp9'], [fields.AudioCodec, 'Aac', 'Opus']].forEach(function (rule) {
            rule[0].input.querySelector('option[value="' + rule[1] + '"]').disabled = webm;
            if (webm && rule[0].getValue() === rule[1]) rule[0].setValue(rule[2]);
        });
    }
    fields.Container.input.addEventListener('change', fitContainer);

    return {
        element: element,
        getValue: function () {
            return {
                MaxHeight: parseInt(fields.MaxHeight.getValue(), 10) || 0,
                Container: fields.Container.getValue(),
                Codec: fields.Codec.getValue(),
                AudioCodec: fields.AudioCodec.getValue()
            };
        },
        setValue: function (value) {
            Object.keys(fields).forEach(function (name) { fields[name].setValue(String(value[name])); });
            fitContainer();
        }
    };
}

// videoOptionsOf
// Reads the video quality and file type in Settings.
//
// Inputs
// config [object]: The plugin's configuration.
//
// Output
// [object]: The VideoOptions.
export function videoOptionsOf(config) {
    return {
        MaxHeight: typeof config.VideoMaxHeight === 'number' ? config.VideoMaxHeight : 1080,
        Container: config.VideoContainer || 'Mp4',
        Codec: config.VideoCodec || 'H264',
        AudioCodec: config.VideoAudioCodec || 'Aac'
    };
}

// importResultMessage
// Says what an import did.
//
// Inputs
// t [object]: The translations handle.
// result [object]: The server's ImportResult.
//
// Output
// [string]: The status message.
export function importResultMessage(t, result) {
    result = result || {};
    var imported = result.ImportedIds ? result.ImportedIds.length : 0;
    var replaced = result.ReplacedIds ? result.ReplacedIds.length : 0;
    var skipped = result.SkippedIds ? result.SkippedIds.length : 0;
    var errors = result.Errors ? result.Errors.length : 0;
    var parts = [];
    if (imported - replaced > 0) parts.push(countText(t, imported - replaced, 'MessageImportedOne', 'MessageImportedMany'));
    if (replaced > 0) parts.push(countText(t, replaced, 'MessageReplacedOne', 'MessageReplacedMany'));
    if (skipped > 0) parts.push(countText(t, skipped, 'MessageSkippedDuplicatesOne', 'MessageSkippedDuplicatesMany'));
    if (result.RemovedFiles > 0) parts.push(countText(t, result.RemovedFiles, 'MessageSinglesReplacedOne', 'MessageSinglesReplacedMany'));
    if (errors > 0) parts.push(countText(t, errors, 'ErrorImportFilesOne', 'ErrorImportFilesMany'));
    return parts.length ? parts.join(' ') : t.tr('MessageNoFilesImported');
}

// deleteDownloads
// Deletes downloaded files, songs or videos, after a confirm, and says what happened on the page's status line.
//
// Inputs
// Shared [object]: The page's helper bag.
// ids [string[]]: The files' queue item ids.
// statusId [string]: The status line's id.
//
// Output
// [Promise<boolean>]: Whether the person confirmed.
export function deleteDownloads(Shared, ids, statusId) {
    var t = Shared.t;
    if (!ids.length) return Promise.resolve(false);
    return confirmDialog(countText(t, ids.length, 'ConfirmDeleteFilesOne', 'ConfirmDeleteFilesMany'), {
        title: t.tr('HeaderDeleteFiles'),
        confirmText: t.tr('Delete'),
        destructive: true
    }).then(function (ok) {
        if (!ok) return false;
        Shared.setStatus(statusId, t.tr('MessageDeleting'), false, { timeout: 0 });
        return Shared.apiRequest('Downloads/BatchDelete', 'POST', { Ids: ids })
            .then(function (result) {
                var deleted = (result && result.Deleted) || 0;
                var errors = (result && result.Errors) || 0;
                var msg = countText(t, deleted, 'MessageDeletedFilesOne', 'MessageDeletedFilesMany');
                if (errors > 0) msg += ' ' + countText(t, errors, 'ErrorDeleteFilesOne', 'ErrorDeleteFilesMany');
                Shared.setStatus(statusId, msg, errors > 0);
            })
            .catch(function (err) {
                return Shared.errorText(err, t.tr('ErrorDeleteFiles')).then(function (text) { Shared.setStatus(statusId, text, true); });
            })
            .then(function () { return true; });
    });
}

// fillLinks
// Sets a sentence that holds links, putting each link in its {0}, {1} placeholder so the words stay in the language's order.
//
// Inputs
// el [HTMLElement]: The element whose text is set.
// text [string]: The translated sentence.
// links [HTMLElement[]]: The links, in placeholder order.
export function fillLinks(el, text, links) {
    el.textContent = '';
    String(text).split(/(\{\d+\})/).forEach(function (part) {
        var match = /^\{(\d+)\}$/.exec(part);
        el.appendChild(match && links[Number(match[1])] ? links[Number(match[1])] : document.createTextNode(part));
    });
}

// tool
// Describes one sidebar entry.
//
// Inputs
// id [string]: The entry's key in the address, such as import.
// name [string]: The entry's name.
// icon [string]: The Material icon beside the name.
//
// Output
// [object]: The tool, shown by the registered page youtubeaudio_ and its key.
function tool(id, name, icon) {
    var entry = { name: name, icon: icon, page: 'youtubeaudio_' + id };
    entry.key = id;
    return entry;
}

// getTools
// Lists the plugin's tools in the order the sidebar shows them, the dashboard first, named in the viewer's language once the strings have loaded.
//
// Output
// [object[]]: The tools, in order.
export function getTools() {
    return [
        tool('dashboard', tr('TabDashboard', 'Dashboard'), 'dashboard'),
        tool('download', tr('Download', 'Download'), 'download'),
        tool('queue', tr('Queue', 'Queue'), 'schedule'),
        tool('import', tr('Import', 'Import'), 'library_add'),
        tool('watch', tr('Watch', 'Watch'), 'playlist_play'),
        tool('settings', tr('Settings', 'Settings'), 'settings'),
        tool('troubleshooting', tr('HeaderTroubleshooting', 'Troubleshooting'), 'bug_report')
    ];
}

// createApp
// Builds the plugin's page: Stolon's tool app with every tool, which swaps each tool in place. The app is built at once, so it catches the page's first show, and the sidebar names turn to the viewer's language once the strings arrive.
//
// Inputs
// view [HTMLElement]: The host page the dashboard passes to the controller.
//
// Output
// [object]: The tool app's handle.
export function createApp(view) {
    var app = createToolApp(view, { storageKey: 'youtubeaudio', name: 'YouTube', tools: getTools });
    TRANSLATIONS.then(function () { app.refreshTools(); });
    return app;
}

// createPage
// Wires a tool's page through Stolon's page lifecycle. The page's bind and load wait for the strings,
// which are applied to its markup first, and the helper bag gets the translations as t.
//
// Inputs
// view [HTMLElement]: The tool's view, which the tool app passes to the module's default export.
// opts [object]: The page's createConfigPage options, such as bind, load, and onHide.
//
// Output
// [object]: The page handle, whose shared bag also has t.
export function createPage(view, opts) {
    var bound = null;
    return createConfigPage(view, Object.assign({
        pluginId: PLUGIN_ID,
        apiPrefix: 'YouTubeAudio'
    }, opts, {
        bind: function (shared, handle) {
            bound = TRANSLATIONS.then(function (t) {
                shared.t = t;
                t.apply(view);
                if (opts.bind) opts.bind(shared, handle);
            });
        },
        load: function (shared, handle) {
            bound.then(function () {
                if (opts.load) opts.load(shared, handle);
            });
        }
    }));
}
