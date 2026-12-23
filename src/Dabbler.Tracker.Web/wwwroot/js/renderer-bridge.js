// The postMessage bridge between the RendererHost component and the pinned
// renderer in its iframe. Ported from form-portal; the messages are protocol
// version 1 of its docs/renderer-coupling.md.

const PROTOCOL_VERSION = 1;

// Sends host.hello once the iframe has loaded, and calls these methods on
// dotnetRef as the renderer answers: RendererReady, FormLoaded, DraftSaved,
// Submitted, ValidationBlocked and RendererError.
export function createHost(iframe, dotnetRef) {
    // The renderer is served by this app, so its origin is the page's own.
    const origin = window.location.origin;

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
        // version it was started on are null for a blank form.
        loadForm(definitionJson, draftJson, draftFormVersion) {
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
            window.removeEventListener('message', onMessage);
            iframe.removeEventListener('load', sayHello);
        }
    };
}
