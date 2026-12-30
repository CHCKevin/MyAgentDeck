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

const command = '⠿ Running command... 1s';
const agy = (progress, footer = 'esc to cancel    auto · Gemini Neon') =>
    detectActivity([...progress, '└ Tip: Use /skills', '────', '>', '────', footer], '>');

test('Antigravity keeps its input visible while running a command', () => {
    assert.equal(agy(['○ Running (git status -sb)', command]), 'Working');
    assert.equal(agy(['⠋ Running command… 1m 05s']), 'Working');
});

test('Antigravity starts working before the command timer appears', () => {
    const starting = '⠿ Running command...';
    assert.equal(agy(['● Running (git status -sb)', starting, '└ Tip: Press esc to interrupt generation.']), 'Working');
    assert.equal(agy(['Running command…']), 'Working');
    assert.equal(agy([starting], 'esc to cancel · enter to confirm'), 'Waiting');
    assert.equal(agy([starting], 'auto'), 'Idle');
    assert.equal(agy([starting, '> next turn']), 'Idle');
    assert.equal(agy([]), 'Idle');
});

test('Antigravity requires current progress and a cancel footer, with Waiting first', () => {
    assert.equal(agy([command], 'esc to cancel · enter to confirm'), 'Waiting');
    assert.equal(agy([command], 'auto'), 'Idle');
    assert.equal(agy([command, '> next turn']), 'Idle');
    assert.equal(agy(['Ran 6 commands']), 'Idle');
    assert.equal(agy([], 'auto'), 'Idle');
});

const thinking = '⠿ Analysis of unit tests reveals scenarios where reviewers evaluate to empty arrays... 19s';

test('Antigravity thinking above the composer is Working with the cancel footer', () => {
    assert.equal(agy(['> A', thinking]), 'Working');
    assert.equal(agy(['⠋ Reviewing the request 1m 05s']), 'Working');
});

test('Antigravity requires a current timed spinner and retains Waiting priority', () => {
    assert.equal(agy([thinking], 'auto'), 'Idle');
    assert.equal(agy([thinking, '> new request']), 'Idle');
    assert.equal(agy(['Analysis of unit tests finished after 19s']), 'Idle');
    assert.equal(agy(['⠿ Analysis of unit tests']), 'Idle');
    assert.equal(agy([thinking], 'esc to cancel · enter to confirm'), 'Waiting');
});

test('Antigravity recognizes a timer on an xterm wrap but treats a separate row as Idle', async () => {
    const rows = [thinking.slice(0, -3), '19s', '└ Tip: Use /skills', '────', '>', '────', 'esc to cancel'];
    let timerWrapped = true;
    const buffer = {
        baseY: 0,
        cursorY: 4,
        getLine: i => ({
            isWrapped: i === 1 && timerWrapped,
            translateToString: trimRight => trimRight ? rows[i].trimEnd() : rows[i]
        })
    };
    const events = [];
    const monitor = monitorActivity({rows: rows.length, buffer: {active: buffer}},
        (_, {data}) => events.push(data));
    try {
        monitor.output();
        await new Promise(resolve => setTimeout(resolve, 200));
        timerWrapped = false;
        monitor.output();
        await new Promise(resolve => setTimeout(resolve, 200));
        assert.deepEqual(events, ['Working', 'Idle']);
    } finally { monitor.dispose(); }
});
