// youtubeaudio_shared.js
// Holds the tool list, the tool app, the page wrapper, and the translations, and passes on each Stolon builder the pages use.
//
// YouTube Audio is one page, youtubeaudio, whose sidebar lists every tool, and each tool is its own registered page that Stolon's tool app swaps in place.

import {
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
    createSaveBar,
    createStatusCardGrid,
    createToolApp,
    confirmDialog,
    loadTranslations,
    openTool,
    promptSidecar
} from './configurationpage?name=youtubeaudio_stolon.js';

export {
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
    openTool,
    promptSidecar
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
        tool('import', tr('Import', 'Import'), 'library_add'),
        tool('settings', tr('Settings', 'Settings'), 'settings'),
        tool('troubleshooting', tr('HeaderTroubleshooting', 'Troubleshooting'), 'bug_report')
    ];
}

// createApp
// Builds the YouTube Audio page: Stolon's tool app with every tool, which swaps each tool in place. The app is built at once, so it catches the page's first show, and the sidebar names turn to the viewer's language once the strings arrive.
//
// Inputs
// view [HTMLElement]: The host page the dashboard passes to the controller.
//
// Output
// [object]: The tool app's handle.
export function createApp(view) {
    var app = createToolApp(view, { storageKey: 'youtubeaudio', name: 'YouTube Audio', tools: getTools });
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
