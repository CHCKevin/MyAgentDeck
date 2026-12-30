const {test} = require('node:test');
const assert = require('node:assert/strict');
const {readFileSync} = require('node:fs');
const {join} = require('node:path');
const vm = require('node:vm');
const assets = join(__dirname, '../../src/AgentDeck/Assets/terminal');

function setup(t) {
    const messages = [], timers = [];
    const textarea = Object.assign(new EventTarget(), {value: '', style: {}, focus(){}});
    const classes = new Set();
    const compositionView = {
        classList: {add: value => classes.add(value), remove: value => classes.delete(value)},
        style: {},
        getBoundingClientRect: () => ({width: 10, height: 10})
    };
    let receive, terminal;
    const context = vm.createContext({
        chrome: {webview: {
            addEventListener(_, callback) { receive = callback; },
            postMessage(message) { messages.push(message); }
        }},
        addEventListener(){},
        document: {
            body: {appendChild: element => element},
            createElement: () => ({classList: {add(){}, remove(){}}, remove(){}})
        },
        navigator: {userAgent: '', platform: 'Win32'},
        setTimeout: callback => timers.push(callback),
        performance,
        ResizeObserver: class {observe(){}},
        FitAddon: {FitAddon: class {activate(){} dispose(){}}},
        monitorActivity: () => ({input(){}, dispose(){}}),
        deckInput: {mouse(){}}
    });
    vm.runInContext('globalThis.self = globalThis.window = globalThis;', context);
    // Expose the vendored composition helper so we can bind real xterm input
    // events without starting the DOM renderer.
    const vendor = readFileSync(join(assets, 'vendor/xterm.js'), 'utf8');
    const exported = vendor.replace('t.CompositionHelper=class{',
        't.CompositionHelper=globalThis.CompositionHelper=class{');
    assert.notEqual(exported, vendor, 'The xterm bundle must expose its composition helper to this test');
    vm.runInContext(exported, context, {filename: 'vendor/xterm.js', displayErrors: false});
    vm.runInContext(readFileSync(join(assets, 'vendor/addon-unicode11.js'), 'utf8'), context);
    const Xterm = context.Terminal;
    context.Terminal = class extends Xterm {
        open(element) {
            const core = this._core;
            core.element = element;
            core.textarea = textarea;
            core._compositionHelper = new context.CompositionHelper(
                textarea, compositionView, core._bufferService, core.optionsService, core.coreService,
                {dimensions: {css: {cell: {height: 10, width: 10}}}}
            );
            core._bindKeys();
            terminal = this;
        }
    };
    vm.runInContext(readFileSync(join(assets, 'terminal.js'), 'utf8'), context);
    receive({data: {type: 'create', id: 'ime', generation: 1}});
    t.after(() => terminal.dispose());

    function flush() {
        while (timers.length) timers.shift()();
    }
    function dispatch(type, fields = {}) {
        const event = Object.assign(new Event(type, {cancelable: true}),
            {getModifierState: () => false}, fields);
        textarea.dispatchEvent(event);
        return event;
    }
    return {
        dispatch,
        update(value) {
            dispatch('compositionupdate', {data: value});
            textarea.value = value;
            flush();
        },
        flush,
        inputs: () => messages.filter(message => message.type === 'input').map(message => message.data),
        compositionVisible: () => classes.has('active') && compositionView.textContent
    };
}

for (const capsLock of [
    { key: 'CapsLock', code: 'CapsLock', keyCode: 20, isComposing: true },
    { key: 'CapsLock', code: '', keyCode: 0, isComposing: true },
    { key: 'Process', code: 'CapsLock', keyCode: 0, isComposing: false },
    { key: 'Unidentified', code: '', keyCode: 20, isComposing: false },
    { key: 'Process', code: 'CapsLock', keyCode: 229, isComposing: true }
]) {
    test(`Caps Lock keeps IME composition active with key ${capsLock.key} and keyCode ${capsLock.keyCode}`, t => {
        const app = setup(t);
        app.dispatch('compositionstart');
        app.update('中');

        const capsLockDown = app.dispatch('keydown', capsLock);
        app.flush();
        assert.equal(capsLockDown.defaultPrevented, false);
        assert.deepEqual(app.inputs(), []);
        assert.equal(app.compositionVisible(), '中');

        app.update('中文');
        assert.equal(app.compositionVisible(), '中文');
        app.dispatch('keydown', {key: 'Enter', keyCode: 229, isComposing: true});
        app.dispatch('compositionend', {data: '中文'});
        app.flush();
        assert.equal(app.compositionVisible(), false);
        assert.deepEqual(app.inputs(), ['中文']);
    });
}

test('Caps Lock keeps browser defaults and xterm receives the resulting uppercase text', t => {
    const app = setup(t);
    const capsLock = {key: 'CapsLock', code: 'CapsLock', keyCode: 20};
    assert.equal(app.dispatch('keydown', capsLock).defaultPrevented, false);
    assert.equal(app.dispatch('keyup', capsLock).defaultPrevented, false);
    assert.deepEqual(app.inputs(), []);

    app.dispatch('keydown', {key: 'A', keyCode: 65});
    app.dispatch('keypress', {key: 'A', charCode: 65});
    assert.deepEqual(app.inputs(), ['A']);
});
