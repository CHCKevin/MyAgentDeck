'use strict';

// Inspect the rendered viewport, never scrollback or raw ANSI fragments.
function detectActivity(lines, cursor) {
    if (/^(?:PS [^\n>]*>|[a-z]:\\[^>]*>)/i.test(cursor)) return 'Idle';
    const lastPrompt = lines.findLastIndex(line => /^[❯›>](?:\s|$)/.test(line));
    const bottom = lines.slice(Math.max(0, lastPrompt - 1)).join('\n');
    const atPrompt = /^[❯›>](?:\s|$)/.test(cursor);
    const choice = /(?:yes|allow|approve|accept|同意|允許|是).*(?:no|deny|reject|拒絕|否)/is;
    if (/\[y\/n\]|\(y\/n\)|enter to confirm|esc to cancel.*enter|按.*確認.*取消/i.test(bottom)
        || (choice.test(bottom) && /(?:[❯›>]\s*1[.)]|would you like to|do you want to|requires approval|是否允許)/i.test(bottom)))
        return 'Waiting';
    if (/esc to (?:interrupt|stop)|ctrl\+c to (?:interrupt|stop)|(?:working|thinking|generating|processing|思考中|執行中)(?:…|\.{3})/i.test(bottom))
        return 'Working';
    return atPrompt ? 'Idle' : 'Unknown';
}

function monitorActivity(term, send) {
    let previous = 'Unknown', timer;
    function report(state) {
        if (state === previous) return;
        previous = state;
        send('activity', {data:state});
    }
    return {
        input(data) {
            if (data === '\r' || data === '\n') {
                clearTimeout(timer);
                timer = null;
                previous = 'Working';
                send('activity', {data:'Submitted'});
            } else if (data === '\x03') report('Unknown');
        },
        output() {
            if (timer) return;
            timer = setTimeout(() => {
                timer = null;
                const b = term.buffer.active;
                const line = y => b.getLine(b.baseY + y)?.translateToString(true).trim() || '';
                const lines = [];
                for (let y = term.rows - 1; y >= 0 && lines.length < 9; --y) {
                    const text = line(y);
                    if (text) lines.unshift(text);
                }
                const state = detectActivity(lines, line(b.cursorY));
                // Losing a spinner is not evidence that the task finished.
                if (state !== 'Unknown' || previous !== 'Working') report(state);
            }, 150);
        },
        dispose() { clearTimeout(timer); }
    };
}

if (typeof module !== 'undefined') module.exports = {detectActivity, monitorActivity};
