// Hands files pasted anywhere on the page, such as a screenshot, to a file
// input, as if they had been chosen there. Text that comes with a picture of
// itself, as from a spreadsheet, is left to paste as text.
export function forwardPastedFiles(input) {
    function onPaste(event) {
        const data = event.clipboardData;
        if (!data?.files.length || data.types.includes('text/plain') || input.disabled) return;

        event.preventDefault();
        input.files = data.files;
        input.dispatchEvent(new Event('change', { bubbles: true }));
    }

    document.addEventListener('paste', onPaste);
    return { dispose: () => document.removeEventListener('paste', onPaste) };
}
