(() => {
    const files = /* EXPORTED_BADGES */ [];
    const progress = document.getElementById("status-progress");
    const stockSplash = document.getElementById("status-splash");
    if (!files.length || !progress || !stockSplash) return;

    const holdMs = 5000;
    const gapMs = 1000;
    const fadeMs = 350;
    const badge = document.createElement("img");
    badge.alt = "";
    badge.style.cssText = [
        "position:absolute", "inset:0", "margin:auto", "pointer-events:none",
        "width:min(128px, 24vw, 24vh)", "height:min(128px, 24vw, 24vh)", "object-fit:contain", "opacity:0",
    ].join(";");
    stockSplash.replaceWith(badge);

    const delay = ms => new Promise(resolve => setTimeout(resolve, ms));
    const isLoading = () => badge.isConnected && progress.style.display === "block";
    let remaining = [];
    let previous;

    function pick() {
        if (!remaining.length) {
            remaining = files.slice();
            for (let i = remaining.length - 1; i > 0; i--) {
                const j = Math.floor(Math.random() * (i + 1));
                [remaining[i], remaining[j]] = [remaining[j], remaining[i]];
            }
            if (remaining.length > 1 && remaining.at(-1) === previous) {
                remaining.unshift(remaining.pop());
            }
        }
        previous = remaining.pop();
        return previous;
    }

    async function fade(from, to) {
        const animation = badge.animate([{ opacity: from }, { opacity: to }], {
            duration: fadeMs, easing: "ease-in-out", fill: "forwards",
        });
        await animation.finished;
        badge.style.opacity = to;
        animation.cancel();
    }

    async function animateBadges() {
        while (isLoading()) {
            badge.src = "loading-badges/" + pick();
            try {
                await badge.decode();
            } catch {
                await delay(gapMs);
                continue;
            }
            if (!isLoading()) break;
            await fade(0, 1);
            await delay(holdMs);
            if (!isLoading()) break;
            await fade(1, 0);
            await delay(gapMs);
        }
        badge.remove();
    }

    // The export shell owns progress and errors. The badge runs only in progress mode.
    let started = false;
    const observer = new MutationObserver(start);
    observer.observe(progress, { attributes: true, attributeFilter: ["style"] });
    function start() {
        if (isLoading() && !started) {
            started = true;
            void animateBadges().finally(() => observer.disconnect());
        } else if (started && !isLoading()) {
            badge.remove();
        }
    }
    start();
})();
