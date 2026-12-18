// Keep motion on compositor layers while Godot builds the first battlefield.
(() => {
    let active;
    const trace = name => window.uwGameTrace?.("opening." + name, "");
    function finish(view, reason) {
        if (!view || view !== active) return;
        active = null;
        clearTimeout(view.timeout);
        clearTimeout(view.timer);
        cancelAnimationFrame(view.frame);
        view.root.remove();
        trace(reason);
    }
    function show() {
        finish(active, "cancel");
        const root = document.createElement("div");
        root.id = "uw-opening";
        root.setAttribute("role", "status");
        root.innerHTML = `
<style>
#uw-opening {
    position:fixed; inset:0; z-index:2147483646; display:grid; place-content:center;
    justify-items:center; background:radial-gradient(ellipse at 50% 45%,#28243a,#100f1c 55%,#070710);
    color:#ebd5aa; touch-action:none; user-select:none; transition:opacity .24s ease;
}
#uw-opening svg { width:min(44vw,46vh,310px); height:auto; overflow:visible }
#uw-opening .orbit { transform-origin:100px 100px; animation:uw-orbit 16s linear infinite }
#uw-opening .light { animation:uw-light 1.6s ease-in-out infinite alternate }
#uw-opening span { margin-top:4vh; font:500 clamp(15px,2.4vh,24px) serif; letter-spacing:.34em; padding-left:.34em }
#uw-opening span::before,#uw-opening span::after { content:""; display:inline-block; width:7vw; height:1px;
    background:linear-gradient(90deg,transparent,#c29e67); vertical-align:middle; margin:0 1em }
#uw-opening span::after { transform:rotate(180deg) }
@keyframes uw-orbit { to { transform:rotate(360deg) } }
@keyframes uw-light { from { opacity:.4 } to { opacity:1 } }
@media(prefers-reduced-motion:reduce) {
    #uw-opening .orbit,#uw-opening .light { animation:none }
    #uw-opening { transition:none }
}
</style>
<svg viewBox="0 0 200 200" aria-hidden="true" fill="none" stroke="#d3b482" stroke-width=".65">
    <circle cx="100" cy="100" r="94" opacity=".45"/>
    <g class="orbit">
        <circle cx="100" cy="100" r="88" stroke-width="5" stroke-dasharray=".65 3.958"/>
        <path d="M100 6 194 100 100 194 6 100Z M33.5 33.5H166.5V166.5H33.5Z" opacity=".48"/>
    </g>
    <circle cx="100" cy="100" r="80"/>
    <path fill="#181628" d="M43 75 85 59 110 126 68 142Z M157 75 115 59 90 126 132 142Z"/>
    <rect x="72" y="55" width="56" height="90" rx="4" fill="#242034"/>
    <rect x="76" y="59" width="48" height="82" rx="2" opacity=".6"/>
    <path d="M100 71 120 100 100 129 80 100Z"/>
    <path class="light" fill="#ffe5ae" d="M100 76Q102 98 116 100Q102 102 100 124Q98 102 84 100Q98 98 100 76Z"/>
</svg><span>正在进入战场</span>`;
        document.body.appendChild(root);
        const view = active = { root, start: performance.now() };
        view.timeout = setTimeout(() => finish(view, "timeout"), 15000);
        trace("show");
    }
    function ready() {
        const view = active;
        if (!view || view.ready) return;
        view.ready = true;
        trace("ready");
        // Let the canvas present before uncovering it, even on a slow opening frame.
        view.frame = requestAnimationFrame(() => {
            view.frame = requestAnimationFrame(() => {
                if (view !== active) return;
                view.timer = setTimeout(() => {
                    if (view !== active) return;
                    view.root.style.opacity = "0";
                    view.timer = setTimeout(() => finish(view, "hidden"), 250);
                }, Math.max(0, view.start + 650 - performance.now()));
            });
        });
    }
    window.uwArenaOpening = { show, ready, cancel: () => finish(active, "cancel") };
})();
