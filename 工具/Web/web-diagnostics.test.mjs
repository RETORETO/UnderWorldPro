/** node --test 工具/Web/web-diagnostics.test.mjs */
import test from "node:test";
import assert from "node:assert/strict";
import vm from "node:vm";
import { readFileSync } from "node:fs";

const script = readFileSync(new URL("../../addons/loading_badges/web-diagnostics.js", import.meta.url), "utf8");
function storage() {
    return Object.create({
        getItem(key) { return this[key] ?? null; },
        setItem(key, value) { this[key] = value; },
        removeItem(key) { delete this[key]; },
    });
}
function boot(store, started, viewer = false) {
    let now = started;
    const listeners = {};
    const on = (name, cb) => { listeners[name] = cb; };
    const doc = { currentScript: {hasAttribute: () => viewer}, hidden: false, readyState: "loading", addEventListener: on };
    const env = { localStorage: store, navigator: {userAgent: "Chrome/123"}, performance: {getEntriesByType: () => []},
        console: {error() {}}, document: doc, addEventListener: on, setInterval: cb => on("tick", cb),
        Date: class extends Date { static now() { return now; } } };
    env.window = env;
    vm.runInNewContext(script, env);
    return { trace: env.uwGameTrace, fire: listeners, doc, advance(ms) { now += ms; listeners.tick(); } };
}
function events(store) {
    return Object.keys(store).filter(k => /\.(tail|history)$/.test(k)).flatMap(k => JSON.parse(store[k]));
}

test("刷新后跳过仅打开过的页面，当前发生中止时优先选择本页", () => {
    const store = storage();
    const previous = boot(store, 100000);
    previous.trace("room.local.submit", "seat=2");
    previous.fire.error({message:"Aborted()"});
    boot(store, 100001);
    const game = boot(store, 100002);
    const nodes = [];
    game.doc.body = {append() {}};
    game.doc.createElement = tag => {
        const node = {tag, style:{}, append() {}, addEventListener() {}, replaceChildren() {}, showModal() {}};
        nodes.push(node);
        return node;
    };
    game.fire.DOMContentLoaded();
    const open = nodes.find(n => n.textContent === "诊断").onclick;
    const select = nodes.find(n => n.tag === "select");
    open();
    assert.match(select.value, /\.100000-/);
    assert.match(nodes.find(n => n.tag === "pre").textContent, /room.local.submit seat=2/);
    game.trace("trigger.push", "version=-1");
    game.fire.error({message:"unreachable"});
    open();
    assert.match(select.value, /\.100002-/);
    assert.match(nodes.find(n => n.tag === "pre").textContent, /trigger.push version=-1/);
});

test("上次页面无关闭事件也能恢复尾部，独立查看页不创建或覆盖记录", () => {
    const store = storage();
    const game = boot(store, 100000);
    game.trace("hand.drop", "JC012");
    game.trace("intent.send", "id=int_123");
    game.trace("heartbeat", "flights=1");
    const first = JSON.stringify(store);
    boot(store, 100001, true);
    assert.equal(JSON.stringify(store), first);
    boot(store, 100002);
    assert.equal(events(store).find(row => row.event === "intent.send").detail, "id=int_123");
    assert.ok(JSON.stringify(store).includes("flights=1"));
});

test("长局限长、连续刷新只保留最近六次，其他本地数据不动", () => {
    const store = storage();
    store.preferences = "untouched";
    for (let i = 0; i < 7; ++i) boot(store, 100000 + i);
    assert.equal(events(store).length, 6);
    assert.equal(store.preferences, "untouched");
    assert.equal(events(store).some(row => row.at === 100000), false);
    const long = storage();
    const game = boot(long, 100000);
    for (let i = 0; i < 800; ++i) game.trace("ui.rebuilt", String(i));
    const rows = events(long).sort((a,b) => a.seq - b.seq);
    assert.ok(rows.length <= 208 && rows.length >= 192);
    assert.equal(rows.at(-1).detail, "799");
    assert.equal(new Set(rows.map(row => row.seq)).size, rows.length);
});

test("后台挂起不误报，前台战场心跳超时和恢复各记一次", () => {
    const store = storage();
    const game = boot(store, 100000);
    game.trace("heartbeat", "ready");
    game.doc.hidden = true;
    game.fire.visibilitychange();
    game.advance(30000);
    assert.ok(!events(store).some(row => row.event.includes("missing")));
    game.doc.hidden = false;
    game.fire.visibilitychange();
    for (let i = 0; i < 5; ++i) game.advance(2000);
    game.trace("heartbeat", "back");
    assert.deepEqual(events(store).filter(row => row.event.startsWith("game.")).map(row => row.event),
        ["game.heartbeat.missing", "game.heartbeat.resumed"]);
});

test("WASM 异常保留函数位置，不写入完整 URL、报错原文或普通控制台", () => {
    const store = storage();
    const game = boot(store, 100000);
    game.fire.error({error: {message:"unreachable", stack:"https://example.test/?private=SECRET wasm-function[54]:0xa1"}});
    assert.equal(events(store).at(-1).event, "wasm.unreachable");
    assert.equal(events(store).at(-1).detail, "wasm-function[54]:0xa1");
    assert.ok(!JSON.stringify(store).includes("SECRET"));
});

test("存储被禁止或配额耗尽时对局仍可运行", () => {
    for (const store of [undefined, {setItem() { throw Error("quota"); }}]) {
        const game = boot(store, 100000);
        game.trace("ui.rebuild");
        game.advance(2000);
    }
});

test("密集快照不会挤掉最近一次出牌和异常", () => {
    const store = storage();
    const game = boot(store, 100000);
    game.trace("play.submit", "card=JC012 council=True");
    game.trace("intent.send", "kind=PlayCard id=int_web_123");
    game.trace("frame.error", "InvalidOperationException");
    for (let i = 0; i < 900; ++i) game.trace("snapshot.project", String(i));
    const rows = events(store).sort((a, b) => a.seq - b.seq);
    assert.ok(rows.length <= 256);
    assert.deepEqual(rows.slice(0, 3).map(row => row.event), ["play.submit", "intent.send", "frame.error"]);
    assert.equal(rows.at(-1).detail, "899");
});
