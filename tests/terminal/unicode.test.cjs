const {test} = require('node:test');
const assert = require('node:assert/strict');
const {readFileSync} = require('node:fs');
const {join} = require('node:path');
const vm = require('node:vm');
const assets = join(__dirname, '../../src/AgentDeck/Assets/terminal');
const scripts = [...readFileSync(join(assets, 'index.html'), 'utf8').matchAll(
    /<script\b[^>]*\bsrc="([^"]+)"/g)].map(match => match[1]);
const names = ['analyst', 'qa_deep', 'reviewer', 'worker'];

function setup(t, {withAddon = true} = {}) {
    const terminals = new Map();
    const warnings = [];
    const events = new EventTarget();
    let receive, creating, pendingResize, pendingWrite;
    let nextCols = 12;
    let sequence = 0;
    const webview = {
        addEventListener(_, callback) { receive = callback; },
        postMessage(message) {
            if (message.type === 'ack') {
                assert.equal(message.sequence, sequence);
                pendingWrite();
            }
            if (message.type === 'resize') pendingResize?.();
        }
    };
    const context = vm.createContext({
        chrome: {webview},
        addEventListener: events.addEventListener.bind(events),
        document: {hasFocus: () => true, body: {appendChild: el => el},
            createElement: () => ({classList: {add(){}, remove(){}}, remove(){}})},
        navigator: {userAgent: '', platform: ''},
        setTimeout, clearTimeout, performance,
        ResizeObserver: class { observe(){} },
        FitAddon: {FitAddon: class {
            activate(term) { this.term = term; }
            fit() { this.term.resize(nextCols, 5); }
            dispose(){}
        }},
        monitorActivity: () => ({dispose(){}, output(){}}),
        deckInput: {mouse(){}},
        console: {warn: (...args) => warnings.push(args)}
    });
    vm.runInContext('globalThis.self = globalThis.window = globalThis;', context);
    for (const script of scripts) {
        if (script === 'vendor/xterm.js' || (withAddon && script === 'vendor/addon-unicode11.js')) {
            vm.runInContext(readFileSync(join(assets, script), 'utf8'), context, {
                filename: script, displayErrors: false
            });
        }
    }
    const Xterm = context.Terminal;
    // Keep xterm's parser and buffer while omitting DOM rendering.
    context.Terminal = class extends Xterm {
        constructor(options) {
            super({...options, cols: 12, rows: 5});
            terminals.set(creating, this);
        }
        open(){}
        focus(){}
        blur(){}
    };
    vm.runInContext(readFileSync(join(assets, 'terminal.js'), 'utf8'), context);
    function send(type, id, fields = {}) {
        receive({data: {type, id, generation: 1, ...fields}});
    }
    t.after(() => {
        for (const id of terminals.keys()) send('dispose', id);
    });
    return {
        warnings,
        create(id) {
            creating = id;
            send('create', id);
            return terminals.get(id);
        },
        activate(id, cols) {
            nextCols = cols;
            return new Promise(resolve => {
                pendingResize = resolve;
                send('activate', id);
            });
        },
        write(id, data) {
            return new Promise(resolve => {
                pendingWrite = resolve;
                send('output', id, {data, sequence: ++sequence});
            });
        }
    };
}

async function assertAligned(app, id, term) {
    const rows = names.map(name => name.padEnd(term.cols - 2) + '✅');
    await app.write(id, rows.join(''));
    const buffer = term.buffer.active;
    assert.deepEqual(rows.map((_, index) => buffer.getLine(index).translateToString(true)), rows);
    assert.equal(buffer.getLine(0).getCell(term.cols - 2).getWidth(), 2);
}

test('wide emoji preserve row starts in every terminal, including after switching and resize',
    {timeout: 2000}, async t => {
        const app = setup(t);
        const a = app.create('a');
        const b = app.create('b');
        await app.activate('a', 12);
        await assertAligned(app, 'a', a);
        await app.activate('b', 16);
        await assertAligned(app, 'b', b);
        await app.activate('a', 20);
        assert.equal(a.cols, 20);
        a.reset();
        await assertAligned(app, 'a', a);
        b.reset();
        await app.write('b', 'A中OK');
        const line = b.buffer.active.getLine(0);
        assert.deepEqual([0, 1, 2, 3, 4].map(index => line.getCell(index).getWidth()), [1, 2, 0, 1, 1]);
        assert.deepEqual(app.warnings, []);
    });

test('a missing Unicode addon warns and leaves terminal output usable',
    {timeout: 2000}, async t => {
        const app = setup(t, {withAddon: false});
        const term = app.create('fallback');
        await app.write('fallback', 'A✅中');
        const line = term.buffer.active.getLine(0);
        assert.equal(line.translateToString(true), 'A✅中');
        assert.equal(line.getCell(1).getWidth(), 1);
        assert.equal(app.warnings.length, 1);
    });
