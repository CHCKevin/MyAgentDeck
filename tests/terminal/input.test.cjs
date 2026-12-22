const test = require('node:test');
const assert = require('node:assert/strict');
const input = require('../../src/AgentDeck/Assets/terminal/input.js');

function setup(selection = '') {
    const calls = [];
    const state = { epoch: 1 };
    const term = {
        hasSelection: () => !!selection,
        getSelection: () => selection,
        clearSelection: () => calls.push('clear'),
        paste: text => calls.push(['paste', text]),
        onSelectionChange(fn) {
            state.change = fn;
            return { dispose() { delete state.change; } };
        }
    };
    const clip = {
        async writeText(text) { calls.push(['copy', text]); },
        async readText() { calls.push('read'); return '中文\ntext'; }
    };
    return { calls, state, clip, run: () => input.right(term, clip, () => state.epoch) };
}

test('copy clears only after success and never pastes', async () => {
    const f = setup('字');
    const pending = f.run();
    assert.deepEqual(f.calls, [['copy', '字']]);
    await pending;
    assert.deepEqual(f.calls, [['copy', '字'], 'clear']);
    assert.equal(f.state.change, undefined);
});

test('reselecting identical text preserves the new selection', async () => {
    const f = setup('字');
    const pending = f.run();
    f.state.change();
    await pending;
    assert.deepEqual(f.calls, [['copy', '字']]);
});

test('paste preserves multiline text', async () => {
    const f = setup();
    await f.run();
    assert.deepEqual(f.calls, ['read', ['paste', '中文\ntext']]);
});

test('denied clipboard and empty or image-only clipboard have no effect', async () => {
    for (const selection of ['', '字']) {
        const f = setup(selection);
        f.clip.writeText = f.clip.readText = async () => { throw Error('denied'); };
        await f.run();
        assert.deepEqual(f.calls, []);
        assert.equal(f.state.change, undefined);
    }
    const f = setup();
    f.clip.readText = async () => '';
    await f.run();
    assert.deepEqual(f.calls, []);
});

test('switch away and back, restart or disposal invalidates pending operations', async () => {
    for (const epoch of [3, null]) {
        for (const selection of ['', '字']) {
            const f = setup(selection);
            const pending = f.run();
            f.state.epoch = epoch;
            await pending;
            assert.deepEqual(f.calls, selection ? [['copy', '字']] : ['read']);
        }
    }
    const f = setup();
    f.state.epoch = null;
    await f.run();
    assert.deepEqual(f.calls, []);
});

test('capture suppresses right events and acts once per press', () => {
    const handlers = {};
    let count = 0;
    input.mouse({ addEventListener(type, fn, capture) {
        assert.equal(capture, true);
        handlers[type] = fn;
    } }, () => count++);
    for (const button of [0, 1, 2]) {
        for (const type of ['mousedown', 'mouseup', 'contextmenu', 'auxclick']) {
            const calls = [];
            handlers[type]({ type, button, preventDefault: () => calls.push('prevent'),
                stopImmediatePropagation: () => calls.push('stop') });
            assert.deepEqual(calls, button === 2 ? ['prevent', 'stop'] : []);
            assert.equal(count, button === 2 ? 1 : 0);
        }
    }
    assert.equal(handlers.wheel, undefined);
});
