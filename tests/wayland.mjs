import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
const source = readFileSync(new URL('../src/linux/gnome-extension/gate.js', import.meta.url));
const {Gate} = await import('data:text/javascript;base64,' + source.toString('base64'));
const c = {delay:350, cooldown:500, twice:false, interval:800, span:50,
    outputs:[{id:'1',x:-1000,y:0,w:1000,h:800,sides:['left','right','top','bottom']}]};
for (const [x,y,side] of [[-1000,400,'left'],[-1,400,'right'],[-500,0,'top'],[-500,799,'bottom']]) {
    const gate = new Gate();
    const at = now => gate.sample(c,x,y,now);
    assert.equal(at(0),null);
    assert.equal(at(349),null);
    assert.deepEqual(at(350),['1',side,0.5]);
    assert.equal(at(1900),null);
    gate.sample(c,-500,400,2000);
    assert.equal(at(2400),null);
    assert.equal(at(2600),null);
    assert.deepEqual(at(3000),['1',side,0.5]);
}
const gate = new Gate();
c.twice = true;
for (const time of [0,200,500]) assert.equal(gate.sample(c,-1,50,time),null);
for (const time of [800,950,1300]) assert.equal(gate.sample(c,-1,400,time),null);
gate.sample(c,-50,400,1400);
gate.sample(c,-1,400,1450);
assert.deepEqual(gate.sample(c,-1,400,1600),['1','right',0.5]);
const warm = new Gate();
const calls = [];
const sample = (x,t) => warm.sample({...c, twice:false},x,400,t,()=>calls.push(t));
assert.equal(sample(-500,0),null);
assert.equal(sample(-1,10),null);
assert.equal(sample(-1,350),null);
assert.deepEqual(calls,[10]);
assert.deepEqual(sample(-1,360),['1','right',0.5]);
assert.equal(sample(-500,400),null);
assert.equal(sample(-1,800),null);
assert.deepEqual(calls,[10,400]);
console.log("Wayland sides, ratio, preparation, dwell, cooldown, rearm and double touch passed");

for (const [modifier, valid] of [[1,4],[2,1],[3,8],[4,64],[4,1<<26]]) {
    for (const bad of [0, valid|8|4, ...[256,512,1024,2048,4096].map(b=>valid|b)]) {
        const gate=new Gate(), at=(now,state,x=-1)=>gate.sample({...c,twice:false,modifier},x,400,now,null,state);
        assert.equal(at(0,valid),null);
        assert.equal(at(350,bad),null);
        assert.equal(at(500,valid),null);
        assert.equal(at(900,valid),null);
        at(901,valid,-500);
        assert.equal(at(902,valid),null);
        assert.deepEqual(at(1252,valid),['1','right',0.5]);
    }
}
console.log("Wayland drag and modifier cancellation passed");
