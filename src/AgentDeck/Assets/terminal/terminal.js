'use strict';
const host = window.chrome.webview;
const sessions = new Map();
let active, timer;
let epoch = 0;
let pendingFocus;
function focusWhenReady() {
    const s = pendingFocus;
    if (!s || s !== active || !document.hasFocus()) return;
    pendingFocus = null;
    s.term.focus();
}
window.addEventListener('focus', focusWhenReady);
function fit() {
    clearTimeout(timer);
    timer = setTimeout(() => {
        if (!active) return;
        const {term, addon, send} = active;
        addon.fit();
        focusWhenReady();
        send('resize', {cols:term.cols, rows:term.rows});
    }, 50);
}
new ResizeObserver(fit).observe(document.documentElement);
window.addEventListener('resize', fit);
function create(id, generation) {
    const send = (type, fields = {}) => host.postMessage({type,id,generation,...fields});
    const el = document.body.appendChild(document.createElement('main'));
    const term = new Terminal({
        allowProposedApi:true, // xterm 5.5 requires this for term.unicode.
        fontFamily: '"Cascadia Mono", "JetBrains Mono", Consolas, "Microsoft JhengHei UI", monospace',
        fontSize:15, lineHeight:1.15, cursorBlink:true, scrollback:10000,
        theme:{background:'#0d1117', foreground:'#dfe6f2',cursor:'#64e1bc',selectionBackground:'#32486a'}
    });
    try {
        term.loadAddon(new Unicode11Addon.Unicode11Addon());
        term.unicode.activeVersion = '11';
    } catch (error) {
        console.warn('Unicode 11 unavailable, using default terminal widths.', error);
    }
    const addon = new FitAddon.FitAddon();
    term.loadAddon(addon);
    term.open(el);
    try {
        const gl = new WebglAddon.WebglAddon();
        gl.onContextLoss(() => gl.dispose());
        term.loadAddon(gl);
    } catch { /* xterm's default renderer remains available */ }
    const activity = monitorActivity(term, send);
    term.onData(data => {
        activity.input(data);
        send('input',{data});
    });
    term.attachCustomKeyEventHandler(e => {
        // Let Windows toggle Caps Lock without xterm 5.5 finalizing pending IME text.
        if (e.type === 'keydown' && (e.key === 'CapsLock' || e.code === 'CapsLock' || e.keyCode === 20)) return false;
        if (e.isComposing || e.keyCode === 229) return true;
        const k = e.key.toLowerCase();
        let action;
        if (e.ctrlKey && !e.altKey) {
            if (k === 'tab') action = e.shiftKey ? 'prev' : 'next';
            if (!e.shiftKey && k === 'n') action = 'new';
            if (!e.shiftKey && k === 'w') action = 'close';
            if (e.shiftKey && k === 'c' && term.hasSelection()) action = 'copy';
            if (e.shiftKey && k === 'v') action = 'paste';
        } else if (e.altKey && !e.ctrlKey && !e.shiftKey && /^[1-9]$/.test(k)) action = 'switch';
        if (!action) return true;
        e.preventDefault();
        if (e.type === 'keydown' && !e.repeat) {
            if (action === 'copy') navigator.clipboard.writeText(term.getSelection());
            else if (action === 'paste') navigator.clipboard.readText().then(text => term.paste(text));
            else send('shortcut',{action,index:action === 'switch' ? Number(k) : 0});
        }
        return false;
    });
    const session = {el,term,addon,generation,send,activity};
    sessions.set(id, session);
    const current = () => active === session && sessions.get(id) === session ? epoch : null;
    deckInput.mouse(el, () => deckInput.right(term, navigator.clipboard, current));
}
host.addEventListener('message', ({data:m}) => {
    const s = sessions.get(m.id);
    if (m.type === 'create' && !s) return create(m.id,m.generation);
    if (!s || s.generation !== m.generation) return;
    switch (m.type) {
        case 'activate':
            epoch++;
            pendingFocus = null;
            if (active && active !== s) active.term.blur();
            active?.el.classList.remove('active');
            active = s;
            s.el.classList.add('active');
            fit();
            pendingFocus = s;
            focusWhenReady();
            break;
        case 'output':
            s.term.write(m.data, () => {
                s.send('ack',{sequence:m.sequence});
                s.activity.output();
            });
            break;
        case 'dispose':
            if (pendingFocus === s) pendingFocus = null;
            if (active === s) active = null;
            s.activity.dispose();
            s.term.dispose();
            s.el.remove();
            sessions.delete(m.id);
            break;
    }
});
host.postMessage({type:'ready'});
