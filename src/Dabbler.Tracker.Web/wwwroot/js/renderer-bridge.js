// The postMessage bridge between the RendererHost component and the pinned
// renderer in its iframe. Ported from form-portal; the messages are protocol
// version 1 of its docs/renderer-coupling.md.

const PROTOCOL_VERSION = 1;

// What changes a form, among the renderer's controls. Its other buttons lead to a
// tab, a section or a slide show, and stay in use when a form is only read.
const CHANGING_CONTROLS = [
    '#submitted-by-input', '#confirm-all-button',
    ...['input', 'textarea', 'select', '.repeat-controls button', '.field-review-accept', '.field-follow-up-action']
        .map(control => `#form-sections ${control}`)
].join();

// Sends host.hello once the iframe has loaded, and calls these methods on
// dotnetRef as the renderer answers: RendererReady, FormLoaded, DraftSaved,
// Submitted, ValidationBlocked and RendererError.
export function createHost(iframe, dotnetRef) {
    // The renderer is served by this app, so its origin is the page's own.
    const origin = window.location.origin;

    let isReadOnly = false;

    // The renderer makes its fields anew when a locked section is opened, so
    // those are locked as they come.
    const redrawn = new MutationObserver(lock);

    function lock() {
        const form = iframe.contentDocument;
        form.querySelectorAll(CHANGING_CONTROLS).forEach(control => { control.disabled = true; });
        // It says that the form is ready to edit.
        form.getElementById('canvas-meta').hidden = true;
        form.querySelectorAll('#form-sections [contenteditable]').forEach(editor => {
            editor.contentEditable = 'false';
            editor.setAttribute('aria-readonly', 'true');
        });
    }

    function send(message) {
        iframe.contentWindow?.postMessage({ protocolVersion: PROTOCOL_VERSION, ...message }, origin);
    }

    function onMessage(event) {
        if (event.source !== iframe.contentWindow || event.origin !== origin) return;
        const message = event.data;
        if (message?.protocolVersion !== PROTOCOL_VERSION) return;

        switch (message.type) {
            case 'renderer.ready':
                dotnetRef.invokeMethodAsync('RendererReady');
                break;
            case 'renderer.formLoaded':
                if (isReadOnly) {
                    lock();
                    redrawn.observe(iframe.contentDocument.getElementById('form-sections'), { childList: true });
                }
                // Present only when the draft was started on another version.
                dotnetRef.invokeMethodAsync(
                    'FormLoaded',
                    message.draftVersionMismatch?.current ?? null,
                    message.draftVersionMismatch?.draft ?? null);
                break;
            case 'renderer.draftSaved':
                dotnetRef.invokeMethodAsync('DraftSaved', JSON.stringify(message.data));
                break;
            case 'renderer.submitted':
                dotnetRef.invokeMethodAsync('Submitted', JSON.stringify(message.data));
                break;
            case 'renderer.validationBlocked':
                dotnetRef.invokeMethodAsync(
                    'ValidationBlocked', message.errorCount, message.missingRequiredCount);
                break;
            case 'renderer.error':
                dotnetRef.invokeMethodAsync('RendererError', message.code, message.message);
                break;
        }
    }

    function sayHello() {
        send({ type: 'host.hello', expectedOrigin: origin });
    }

    window.addEventListener('message', onMessage);
    iframe.addEventListener('load', sayHello);

    // The iframe may have finished loading before this module did.
    if (iframe.contentDocument?.readyState === 'complete') {
        sayHello();
    }

    return {
        // The form and the draft arrive as JSON text. The draft and the form
        // version it was started on are null for a blank form. A form that is
        // read-only is shown with every control that would change it disabled.
        loadForm(definitionJson, draftJson, draftFormVersion, readOnly = false) {
            isReadOnly = readOnly;
            const message = { type: 'host.loadForm', definition: JSON.parse(definitionJson) };
            if (draftJson) message.draftData = JSON.parse(draftJson);
            if (draftFormVersion) message.formVersionAtDraftCreation = draftFormVersion;
            send(message);
        },
        requestSaveDraft() {
            send({ type: 'host.requestSaveDraft' });
        },
        requestSubmit() {
            send({ type: 'host.requestSubmit' });
        },
        dispose() {
            redrawn.disconnect();
            window.removeEventListener('message', onMessage);
            iframe.removeEventListener('load', sayHello);
        }
    };
}
