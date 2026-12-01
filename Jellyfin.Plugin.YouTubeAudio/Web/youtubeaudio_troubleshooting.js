// youtubeaudio_troubleshooting.js
// Drives the Troubleshooting tool, whose resets clear the download queue or the whole download cache.

import { createPage, confirmDialog } from './configurationpage?name=youtubeaudio_shared.js';

export default function (view) {
    'use strict';

    var Shared = null;
    var t = null;

    // resetQueue
    // Stops downloads and clears the queue with its cached files, after a confirm.
    function resetQueue() {
        confirmDialog(t.tr('ConfirmResetQueue'), {
            title: t.tr('HeaderResetQueue'),
            confirmText: t.tr('Reset'),
            destructive: true
        }).then(function (ok) {
            if (!ok) return;
            Shared.apiRequest('ResetQueue', 'POST')
                .then(function () { Shared.setStatus('resetStatus', t.tr('MessageQueueReset'), false); })
                .catch(function (err) { Shared.errorText(err, t.tr('ErrorResetQueue')).then(function (text) { Shared.setStatus('resetStatus', text, true); }); });
        });
    }

    // resetCache
    // Stops downloads, deletes every cached file, and clears the queue, after a confirm.
    function resetCache() {
        confirmDialog(t.tr('ConfirmResetCache'), {
            title: t.tr('HeaderResetCache'),
            confirmText: t.tr('ButtonResetAll'),
            destructive: true
        }).then(function (ok) {
            if (!ok) return;
            Shared.apiRequest('ResetCache', 'POST')
                .then(function () { Shared.setStatus('resetStatus', t.tr('MessageCacheReset'), false); })
                .catch(function (err) { Shared.errorText(err, t.tr('ErrorResetCache')).then(function (text) { Shared.setStatus('resetStatus', text, true); }); });
        });
    }

    var page = createPage(view, {
        bind: function () {
            t = Shared.t;
            Shared.bindClick('btnResetQueue', resetQueue);
            Shared.bindClick('btnResetCache', resetCache);
        }
    });
    Shared = page.shared;
}
