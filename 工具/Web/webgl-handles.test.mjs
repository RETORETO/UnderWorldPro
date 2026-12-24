// Run against this project's exported Godot Web loader, without starting WASM.
import { readFileSync } from "node:fs";
import assert from "node:assert/strict";
import { runInNewContext } from "node:vm";

const script = readFileSync(process.argv[2] ?? "build/web/index.js", "utf8");
const source = (begin, end) => {
    const first = script.indexOf(begin);
    const last = script.indexOf(end, first);
    assert.ok(first >= 0 && last > first, "Unknown loader signature " + begin);
    return script.slice(first + begin.length, last);
};
const heap = new Int32Array(3);
const gl = { counter: 1, buffers: [], textures: [], vaos: [], syncs: [], programs: [] };
let deleted = 0;
const destroy = object => {
    if (!object) return;
    assert.ok(object.live);
    object.live = false;
    deleted++;
};
const env = {
    GL: gl, HEAP32: heap, growMemViews() {},
    GLctx: {deleteBuffer: destroy, deleteTexture: destroy, deleteVertexArray: destroy, deleteSync: destroy}
};
const allocate = runInNewContext(source("getNewId:", ",genObject:"), env);
function create(table) {
    const id = allocate(table);
    assert.ok(id > 0 && !table[id], "Handle collision");
    table[id] = {name: id, live: true};
    return id;
}

for (const [key, suffix] of Object.entries({
    buffers: "Buffers", textures: "Textures", vaos: "VertexArrays", syncs: "Sync"
})) {
    const table = gl[key];
    const release = runInNewContext(source("var _emscripten_glDelete" + suffix + "=", ";var _"), env);
    const keep = create(table);
    const original = table[keep];
    for (let i = 0; i < 50000; ++i) {
        const id = create(table);
        if (key === "syncs") release(id);
        else {
            heap.set([id, id, 0]);
            release(3, 0);
        }
        assert.equal(table[id], null);
        assert.equal(table[keep], original);
        assert.ok(table[keep].live);
    }
    const one = create(table);
    const two = create(table);
    assert.notEqual(one, two);
}
assert.equal(deleted, 200000);
assert.equal(gl.counter, 13);
assert.equal(create(gl.programs), 13);
console.log("200000 releases passed, live handles and zero preserved.");
