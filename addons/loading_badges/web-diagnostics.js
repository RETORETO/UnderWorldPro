/* Loaded before Godot. Keep a short synchronous tail even if the next WASM call never returns. */
(() => {
    "use strict";
    const viewer = document.currentScript.hasAttribute("data-viewer");
    const prefix = "uwpro.diag.v1.";
    const started = Date.now();
    const id = prefix + started + "-" + Math.random().toString(36).slice(2, 10);
    const meta = { started, build: "__UW_BUILD_UTC__", agent: navigator.userAgent.match(/(?:Edg|Firefox|Chrome|Version)\/\d+/g),
        mobile: /Mobile|Android/.test(navigator.userAgent), isolated: !!window.crossOriginIsolated };
    let persistent = true;
    let history = [], tail = [], pulse = {}, seq = 0;
    let lastBeat = 0, lastTick = started, stalled = false, inArena = false;
    const recent = new Map();

    function read(key, fallback) {
        try { return JSON.parse(localStorage.getItem(key)) ?? fallback; }
        catch { return fallback; }
    }
    function save(key, value) {
        if (!persistent) return;
        try { localStorage.setItem(key, JSON.stringify(value)); }
        catch { persistent = false; }
    }
    function sessions() {
        try {
            return Object.keys(localStorage).filter(k => k.startsWith(prefix) && !k.slice(prefix.length).includes("."))
                .sort().reverse();
        } catch { persistent = false; return []; }
    }
    function record(event, detail = "") {
        const row = { seq: ++seq, at: Date.now(), event, detail };
        if (tail.length >= 16) {
            // Even a short burst of snapshots can otherwise erase the play that started it.
            const rows = history.concat(tail);
            const keyEvents = rows.slice(0, -192).filter(row =>
                /^(hand\.|play\.|choice\.|trigger\.|badge\.|net\.|wasm\.|js\.|game\.|memory|frame\.error|godot\.error)/.test(row.event)
                || (row.event === "intent.send" && !row.detail.includes("kind=Pass "))
                || (row.event === "intent.result" && row.detail.includes("ok=False")));
            history = keyEvents.slice(-48).concat(rows.slice(-192));
            save(id + ".history", history);
            tail = [];
        }
        tail.push(row);
        save(id + ".tail", tail);
    }
    function report(key) {
        const current = key === id;
        const old = current ? history : read(key + ".history", []);
        const latest = current ? tail : read(key + ".tail", []);
        // A crash between the two chunk writes may leave the previous tail twice.
        const events = old.concat(latest.filter(row => row.seq > (old.at(-1)?.seq || 0)));
        return { ...(current ? meta : read(key, {})), pulse: current ? pulse : read(key + ".pulse", {}), events };
    }
    function tick() {
        const now = Date.now();
        if (!document.hidden && now - lastTick > 6000) record("browser.gap.ms", now - lastTick);
        if (!document.hidden && inArena && now - lastBeat > 6000 && !stalled) {
            stalled = true;
            record("game.heartbeat.missing", now - lastBeat);
        }
        lastTick = now;
        pulse.browser = now;
        pulse.hidden = document.hidden;
        save(id + ".pulse", pulse);
    }

    // No raw console, packet, URL, account, exception message or query data goes to storage.
    function fault(source, error) {
        try {
            const text = typeof error === "string" ? error : error?.message || "";
            const category = /unreachable/i.test(text) ? "wasm.unreachable"
                : /abort\(/i.test(text) || /aborted/i.test(text) ? "wasm.abort"
                : /out of memory|memory access out of bounds/i.test(text) ? "memory"
                : /stack overflow|call stack/i.test(text) ? "stack.overflow"
                : /context lost/i.test(text) ? "webgl.lost"
                : /Tween/.test(text) ? "tween.error"
                : /^(?:SCRIPT )?ERROR:/.test(text) ? "godot.error" : source;
            if (category === "console") return;
            if (Date.now() - (recent.get(category) || 0) < 2000) return;
            recent.set(category, Date.now());
            const stack = (error?.stack || text).slice(0, 5000);
            const frames = stack.match(/wasm-function\[\d+\](?::0x[\da-f]+)?|\b[\w.]+\.(?:cs|cpp|js):\d+(?::\d+)?/gi);
            record(category, frames?.slice(0, 12).join(" ") || "");
        } catch { /* Reporting must not interrupt the engine. */ }
    }
    if (!viewer) {
        // Separate keys per page, including simultaneous tabs. A refresh never reuses the previous tail.
        for (const key of sessions().slice(5)) {
            try {
                for (const suffix of [".history", ".tail", ".pulse", ""]) localStorage.removeItem(key + suffix);
            } catch { persistent = false; }
        }
        save(id, meta);
        record("page.start", performance.getEntriesByType("navigation")[0]?.type || "unknown");
        window.uwGameTrace = (name, data) => {
            const now = Date.now();
            if (name === "arena.exit") inArena = false;
            if (name === "heartbeat") {
                if (stalled) record("game.heartbeat.resumed");
                inArena = true;
                stalled = false;
                lastBeat = now;
                pulse.game = now;
                pulse.state = data;
                save(id + ".pulse", pulse);
                return;
            }
            if (name === "frame.error" && now - (recent.get(name) || 0) < 2000) return;
            recent.set(name, now);
            record(name, data);
        };
        addEventListener("error", e => fault("js.error", e.error || e.message));
        addEventListener("unhandledrejection", e => fault("promise.rejected", e.reason));
        addEventListener("offline", () => record("browser.offline"));
        addEventListener("online", () => record("browser.online"));
        addEventListener("webglcontextlost", () => record("webgl.lost"), true);
        addEventListener("pagehide", () => record("page.hide"));
        document.addEventListener("visibilitychange", () => {
            lastTick = lastBeat = Date.now();
            record(document.hidden ? "page.hidden" : "page.visible");
            tick();
        });
        const original = console.error;
        console.error = function (...args) {
            fault("console", args[0]);
            return original.apply(this, args);
        };
        tick();
        setInterval(tick, 2000);
    }

    function mount() {
        function element(parent, tag, label, style) {
            const node = document.createElement(tag);
            node.textContent = label;
            if (style) node.style.cssText = style;
            parent.append(node);
            return node;
        }
        const buttonStyle = "border:1px solid #63788d;border-radius:6px;color:#fff;background:#223c50;padding:6px 10px;cursor:pointer";
        const launch = element(document.body, "button", "诊断", buttonStyle +
            ";position:fixed;top:4px;right:4px;z-index:2147483646;font-size:12px;padding:3px 6px;opacity:.75");
        launch.title = "查看 Web 诊断记录 (F8)";
        const panel = element(document.body, "dialog", "", "box-sizing:border-box;width:min(780px,96vw);max-height:92vh;" +
            "padding:18px;border:1px solid #62788b;border-radius:12px;background:#122333;color:#eaf2fa;font:14px/1.6 system-ui;overflow:auto");
        const title = element(panel, "div", "Web 诊断记录", "font-size:19px;font-weight:bold");
        const close = element(title, "button", "关闭", buttonStyle + ";float:right");
        close.onclick = () => panel.close();
        const hint = element(panel, "p", "");
        const select = element(panel, "select", "", "max-width:100%;padding:6px");
        const actions = element(panel, "div", "", "display:flex;gap:8px;flex-wrap:wrap;margin:12px 0");
        const download = element(actions, "button", "导出 JSON", buttonStyle);
        const copy = element(actions, "button", "复制日志", buttonStyle);
        const reload = element(actions, "button", "更新列表", buttonStyle);
        const status = element(panel, "div", "");
        const log = element(panel, "pre", "", "font:12px/1.6 monospace;white-space:pre-wrap;overflow-wrap:anywhere;" +
            "max-height:47vh;overflow:auto;background:#081520;padding:10px;user-select:text");
        const time = ms => ms ? new Date(ms).toLocaleString("zh-CN", {hour12:false}) : "无";
        let data;
        function show() {
            data = select.value ? report(select.value) : null;
            copy.disabled = download.disabled = !data;
            if (!data) { status.textContent = "此浏览器没有记录"; log.textContent = ""; return; }
            status.textContent = "浏览器心跳 " + time(data.pulse.browser) + "　战场心跳 " + time(data.pulse.game);
            log.textContent = (data.pulse.state || "") + "\n" + data.events.map(row => {
                const date = new Date(row.at);
                return "#" + row.seq + " " + date.toTimeString().slice(0, 8) + "." +
                    String(date.getMilliseconds()).padStart(3, "0") + "  " + row.event + " " + row.detail;
            }).join("\n");
            log.scrollTop = log.scrollHeight;
        }
        function list(preferred) {
            const keys = sessions();
            if (!viewer && !keys.includes(id)) keys.unshift(id);
            hint.textContent = persistent ? "仅保存在本机浏览器，保留最近 6 次打开的记录。刷新后请选卡死前的时间，导出后发给排查人员。"
                : "浏览器存储不可用或空间不足，当前记录可能无法保留，请立即导出。";
            select.replaceChildren();
            let previousGame, currentGame, currentCrash;
            for (const key of keys) {
                const {started, events} = report(key);
                const crash = events.findLast(row => /^(wasm\.|memory|stack\.overflow|webgl\.lost)/.test(row.event));
                const last = crash || events.findLast(row => !/^(page|browser)\./.test(row.event));
                if (key === id) {
                    if (crash) currentCrash = key;
                    if (last) currentGame = key;
                } else if (last && !previousGame) previousGame = key;
                const label = (key === id ? "当前页面　" : "历史记录　") + time(started);
                element(select, "option", label + "　" + (last?.event || "仅打开页面")).value = key;
            }
            select.value = keys.includes(preferred) ? preferred :
                currentCrash || previousGame || currentGame || keys.find(k => k !== id) || id;
            show();
        }
        select.onchange = show;
        reload.onclick = () => list(select.value);
        download.onclick = () => {
            const link = document.createElement("a");
            link.href = URL.createObjectURL(new Blob([JSON.stringify(data, null, 2)], {type:"application/json"}));
            link.download = "UWPro-Web-" + data.started + ".json";
            link.click();
            setTimeout(() => URL.revokeObjectURL(link.href), 30000);
        };
        copy.onclick = async () => {
            try { await navigator.clipboard.writeText(JSON.stringify(data, null, 2)); status.textContent = "已复制"; }
            catch { status.textContent = "无法访问剪贴板，请导出 JSON"; }
        };
        const open = () => { list(); panel.showModal(); };
        launch.onclick = open;
        for (const type of ["keydown", "keyup", "pointerdown", "pointerup", "mousedown", "mouseup", "touchstart", "touchend", "wheel"]) {
            for (const node of [launch, panel]) node.addEventListener(type, e => e.stopPropagation());
        }
        addEventListener("keydown", e => {
            if (e.key !== "F8" || e.repeat) return;
            e.preventDefault();
            e.stopImmediatePropagation();
            if (panel.open) panel.close(); else open();
        }, true);
        if (viewer) open();
    }
    if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", mount);
    else mount();
})();
