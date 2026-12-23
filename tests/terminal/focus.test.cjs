const {test} = require('node:test');
const assert = require('node:assert/strict');
const vm = require('node:vm');
const source = require('node:fs').readFileSync(
    require.resolve('../../src/AgentDeck/Assets/terminal/terminal.js'), 'utf8');

function setup() {
    const calls = [], events = new EventTarget();
    let receive, fit, focused = true;
    const webview = {addEventListener(_, cb){receive = cb;},postMessage(){}};
    let count = 0;
    vm.runInNewContext(source, {
        window:{chrome:{webview},addEventListener:events.addEventListener.bind(events)},
        document:{hasFocus:()=>focused,body:{appendChild:el=>el},
            createElement:()=>({classList:{add(){},remove(){}},remove(){}})},
        setTimeout:cb=>{fit=cb;},clearTimeout(){},ResizeObserver:class {observe(){}},
        FitAddon:{FitAddon:class {fit(){}}},monitorActivity:()=>({dispose(){}}),deckInput:{mouse(){}},
        Terminal:class {
            id = ++count;
            focus(){calls.push('focus'+this.id);}
            blur(){calls.push('blur'+this.id);}
            open(){} loadAddon(){} onData(){} attachCustomKeyEventHandler(){} dispose(){}
        }
    });
    const send = (type,id,generation=1)=>receive({data:{type,id,generation}});
    send('create','a');
    send('create','b');
    return {calls,send,fit:()=>fit(),setFocus(value){
        focused=value;
        if(value) events.dispatchEvent(new Event('focus'));
    }};
}

test('release old terminal and wait for document focus exactly once', () => {
    const {send,setFocus,calls,fit}=setup();
    send('activate','a');
    setFocus(false);
    send('activate','b');
    fit();
    assert.deepEqual(calls,['focus1','blur1']);
    setFocus(true);
    setFocus(true);
    fit();
    assert.deepEqual(calls,['focus1','blur1','focus2']);
});

test('rapid switches and restart invalidate pending focus', () => {
    const {send,setFocus,calls}=setup();
    setFocus(false);
    send('activate','a');
    send('activate','b');
    setFocus(true);
    setFocus(false);
    send('activate','a');
    send('dispose','a');
    send('create','a',2);
    setFocus(true);
    assert.deepEqual(calls.filter(c=>c.startsWith('focus')),['focus2']);
});
