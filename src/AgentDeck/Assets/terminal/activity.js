'use strict';

// Codex keeps its composer visible while working. Search only the nearby status
// area, and require a timed interrupt control rather than ordinary output.
function hasCodexProgress(lines, promptIndex) {
    const start = Math.max(0, promptIndex - 6);
    for (let i = promptIndex - 1; i >= start; --i) {
        const line = lines[i];
        if (/^[❯›>](?:\s|$)|^[-─\s]*Worked for\b/i.test(line)) break;
        if (!/^[◦•●∘]\s/.test(line)) continue;
        const status = lines.slice(i, Math.min(i + 2, promptIndex)).join(' ');
        return /\(\s*\d[\d hms:.]*[•·]\s*esc\s+to\s+(?:interrupt|stop)\s*\)/i.test(status);
    }
    return false;
}

function hasAntigravityProgress(lines, promptIndex) {
    if (!lines.slice(promptIndex + 1).some(line => /^esc to cancel\b/i.test(line))) return false;
    for (let i = promptIndex - 1; i >= Math.max(0, promptIndex - 6); --i) {
        if (/^[❯›>](?:\s|$)/.test(lines[i])) break;
        // Antigravity shows free-form reasoning between a Braille spinner and elapsed time.
        if (/^[\u2801-\u28ff]\s+\S.*\s(?:\d+h\s*)?(?:\d+m\s*)?\d+(?:\.\d+)?s$/i.test(lines[i]))
            return true;
        if (/^(?:\S+\s+)?Running command(?:\.{3}|…)(?:\s*(?:\d+h\s*)?(?:\d+m\s*)?\d+(?:\.\d+)?s)?$/i.test(lines[i]))
            return true;
    }
    return false;
}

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
    if (lastPrompt >= 0 && lines[lastPrompt].startsWith('›') && hasCodexProgress(lines, lastPrompt))
        return 'Working';
    if (lastPrompt >= 0 && lines[lastPrompt].startsWith('>') && hasAntigravityProgress(lines, lastPrompt))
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
                const row = y => b.getLine(b.baseY + y);
                const line = y => row(y)?.translateToString(true).trim() || '';
                const lines = [];
                for (let y = term.rows - 1; y >= 0 && lines.length < 9; --y) {
                    let text = line(y);
                    // Reassemble only spinner rows, never unrelated output or scrollback.
                    if (/^[\u2801-\u28ff]/.test(text) && !row(y).isWrapped && y + 1 < term.rows && row(y + 1)?.isWrapped) {
                        text = row(y).translateToString(false);
                        for (let next = y + 1; next < term.rows && row(next)?.isWrapped; ++next) {
                            if (line(next)) lines.shift();
                            text += row(next).translateToString(false);
                        }
                        text = text.trim();
                    }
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
