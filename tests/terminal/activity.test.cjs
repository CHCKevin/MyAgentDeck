const test = require('node:test');
const assert = require('node:assert/strict');
const {detectActivity, monitorActivity} = require('../../src/AgentDeck/Assets/terminal/activity.js');

const prompt = '› Ask Codex to do anything';
const busy = '◦ Working (1m 05s • esc to interrupt)';
const tip = '└ Tip: The leader key is ctrl+x. Press it to begin common key chords.';
const detect = (...lines) => detectActivity([...lines, prompt, 'model · project', '← for agents · ? for shortcuts'], prompt);

test('Codex running with a Tip above the input, as in the reported screenshot', () => {
    assert.equal(detect(busy, tip), 'Working');
});

test('wrapped status, multi-line Tip and tool progress', () => {
    assert.equal(detect('• Reading files (14s • esc to', 'interrupt)', '└ Ran 6 commands', tip, 'continued'), 'Working');
    assert.equal(detect('◦ Thinking (2s • esc to stop)', '─'.repeat(30)), 'Working');
});

test('old output, previous prompts, and finished turns do not count', () => {
    assert.equal(detect(busy, '› Previous question', '• Answer', tip), 'Idle');
    assert.equal(detect(busy, '─ Worked for 1m 05s ─', tip), 'Idle');
    assert.equal(detect('The help text says esc to interrupt', tip), 'Idle');
    assert.equal(detect('• Ran 6 commands', tip), 'Idle');
    assert.equal(detect(tip), 'Idle');
});

test('existing prompt, waiting and shell rules', () => {
    assert.equal(detect(busy), 'Working');
    assert.equal(detectActivity([busy, 'Confirm [y/n]'], 'Confirm [y/n]'), 'Waiting');
    assert.equal(detectActivity([busy, tip, 'PS C:\\>'], 'PS C:\\>'), 'Idle');
    assert.equal(detectActivity(['Thinking...'], ''), 'Working');
});

test('rendered viewport returns to Idle once the progress row disappears', async () => {
    const rows = [busy, tip, '', prompt, 'model · project'];
    const buffer = {baseY: 0, cursorY: 3, getLine: i => ({translateToString: () => rows[i]})};
    const events = [];
    const monitor = monitorActivity({rows: rows.length, buffer: {active: buffer}},
        (_, {data}) => events.push(data));
    try {
        monitor.output();
        await new Promise(resolve => setTimeout(resolve, 200));
        rows[0] = '─ Worked for 1m 05s ─';
        monitor.output();
        await new Promise(resolve => setTimeout(resolve, 200));
        assert.deepEqual(events, ['Working', 'Idle']);
    } finally { monitor.dispose(); }
});
