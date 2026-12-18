import test from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import vm from "node:vm";

const script = readFileSync(new URL("../../addons/loading_badges/arena-opening.js", import.meta.url), "utf8");
function page() {
    const nodes = new Set(), events = [], jobs = new Map();
    let now = 0, id = 0;
    const schedule = (fn, ms) => jobs.set(++id, { fn, time: now + ms }) && id;
    const clear = key => jobs.delete(key);
    const window = { uwGameTrace: name => events.push(name) };
    vm.runInNewContext(script, {
        window, performance: { now: () => now },
        document: {
            body: { appendChild: node => nodes.add(node) },
            createElement: () => ({ style: {}, setAttribute() {}, remove() { nodes.delete(this); } })
        },
        setTimeout: schedule, clearTimeout: clear,
        requestAnimationFrame: fn => schedule(fn, 16), cancelAnimationFrame: clear
    });
    function tick(ms) {
        const end = now + ms;
        while (jobs.size) {
            const [key, job] = [...jobs].sort((a, b) => a[1].time - b[1].time)[0];
            if (job.time > end) break;
            now = job.time;
            jobs.delete(key);
            job.fn();
        }
        now = end;
    }
    return { ...window.uwArenaOpening, nodes, events, tick, jobs };
}

test("slow startup waits for the snapshot and two frames", () => {
    const p = page();
    p.show();
    p.tick(4000);
    p.ready();
    p.ready();
    p.tick(31);
    const [node] = p.nodes;
    assert.equal(node.style.opacity, undefined);
    p.tick(1);
    assert.equal(node.style.opacity, "0");
    p.tick(250);
    assert.deepEqual(p.events, ["opening.show", "opening.ready", "opening.hidden"]);
    assert.equal(p.nodes.size + p.jobs.size, 0);
});

test("fast entry, cancellation and reentry leave no stale timers", () => {
    const p = page();
    p.show();
    p.ready();
    p.tick(649);
    assert.equal([...p.nodes][0].style.opacity, undefined);
    p.cancel();
    p.show();
    p.ready();
    p.tick(899);
    assert.equal(p.nodes.size, 1);
    p.tick(1);
    assert.equal(p.nodes.size + p.jobs.size, 0);
});

test("missing snapshot and late signals never leave input blocked", () => {
    const p = page();
    p.show();
    p.tick(15000);
    p.ready();
    p.cancel();
    assert.deepEqual(p.events, ["opening.show", "opening.timeout"]);
    assert.equal(p.nodes.size + p.jobs.size, 0);
});
