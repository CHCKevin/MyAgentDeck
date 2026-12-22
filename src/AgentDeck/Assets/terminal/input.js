'use strict';
const deckInput = (() => {
    function mouse(el, action) {
        function intercept(event) {
            if (event.button !== 2) return;
            event.preventDefault();
            event.stopImmediatePropagation();
            if (event.type === 'mousedown') action();
        }
        for (const type of ['mousedown', 'mouseup', 'contextmenu', 'auxclick'])
            el.addEventListener(type, intercept, true);
    }

    async function right(term, clip, current) {
        const epoch = current();
        if (epoch == null) return;
        if (term.hasSelection()) {
            const text = term.getSelection();
            let changed = false;
            const watch = term.onSelectionChange(() => { changed = true; });
            try {
                await clip.writeText(text);
            } catch {
                return;
            } finally {
                watch.dispose();
            }
            if (current() === epoch && !changed && term.getSelection() === text)
                term.clearSelection();
            return;
        }
        let text;
        try {
            text = await clip.readText();
        } catch {
            return;
        }
        if (text && current() === epoch) term.paste(text);
    }

    return { mouse, right };
})();
if (typeof module !== 'undefined') module.exports = deckInput;
