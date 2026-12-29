// The picker's input to choose with now. The others keep files chosen before.
const currentInput = picker => picker.querySelector('input[type=file]:not([hidden])');

// Goes on to the new input when the one that was chosen with is hidden, but
// takes the focus from nothing else on the page.
export function keepFocus(picker) {
    if (document.activeElement === document.body || picker.contains(document.activeElement)) {
        currentInput(picker).focus();
    }
}

// Hands files pasted anywhere on the page, such as a screenshot, to a file
// input, as if they had been chosen there. Text that comes with a picture of
// itself, as from a spreadsheet, is left to paste as text.
export function forwardPastedFiles(picker) {
    function onPaste(event) {
        const input = currentInput(picker);
        const data = event.clipboardData;
        if (!data?.files.length || data.types.includes('text/plain') || input.disabled) return;

        event.preventDefault();
        input.files = data.files;
        input.dispatchEvent(new Event('change', { bubbles: true }));
    }

    document.addEventListener('paste', onPaste);
    return { dispose: () => document.removeEventListener('paste', onPaste) };
}
