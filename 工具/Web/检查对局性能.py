#!/usr/bin/env python3
"""汇总黑黄紫电台 Web 诊断轨迹。可直接启动本地诊断包，或离线读取已有 JSONL。"""
import argparse
import json
import os
from pathlib import Path
import re
import shutil
from statistics import median
import subprocess
import tempfile
import threading
import time
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer


def analyze(path):
    results = []
    retained = {}
    late = set()
    done = None
    active = False
    frames, heaps, collections = [], [], []
    allocated = steps = 0
    costs, counts = {}, {}
    peak = None
    opening, play = [], []
    with path.open(encoding="utf-8-sig") as source:
        for line in source:
            for stamp, event, *args in json.loads(line):
                value = args[0] if args else ""
                if event in ("radio.fail", "fault"):
                    raise ValueError(f"{event} {value}")
                if event == "radio.build":
                    active = True
                    steps += 1
                if event == "frame" and active:
                    # Browser rAF and the engine's audit.frame have different sample boundaries.
                    (opening if steps == 1 else play).append(float(value))
                if event == "radio.retained":
                    n = int(value.split()[0])
                    retained[n] = value
                    if not value.endswith("arena=False client=False"):
                        late.add(n)
                if event == "radio.recheck":
                    n = int(value.split()[0])
                    if n not in late:
                        raise ValueError("复查记录缺少原始弱引用样本")
                    retained[n] = value
                if event == "radio.cycle":
                    active = False
                    peak = list(map(int, re.findall(r"\d+", value)))
                if event == "audit.frame" and active:
                    _, size, gc, heap = map(int, value.split()[:4])
                    if collections and gc > collections[-1]:
                        heaps.append(heap)
                    allocated += size
                    collections.append(gc)
                    frames.append(stamp)
                if event in ("audit.filter", "audit.build", "audit.legal", "audit.ui"):
                    counts[event] = counts.get(event, 0) + 1
                    costs[event] = costs.get(event, 0) + int(value.split()[0])
                if event == "radio.cleanup":
                    n, nodes, objects, _, _ = map(int, value.split())
                    if (n != len(results)+1 or not peak or len(peak) != 2 or peak[0] < 90 or peak[1] < 80
                            or len(frames) < 2 or not steps or counts.get("audit.build") != steps
                            or counts.get("audit.legal") != 2*steps or counts.get("audit.filter") != 2*steps
                            or not counts.get("audit.ui")):
                        raise ValueError(f"第 {n} 轮堆叠不足（规则 90 层、UI 80 层）或采样不完整")
                    intervals = [b-a for a, b in zip(frames, frames[1:])]
                    dt = sorted(intervals)
                    slow_gc = sum(d > 50 and collections[i+1] > collections[i] for i,d in enumerate(intervals))
                    results.append(dict(round=n, peak=peak, steps=steps, nodes=nodes, objects=objects,
                                        allocation_mib=round(allocated/1048576, 3),
                                        gc=collections[-1]-collections[0], gc_low_kib=min(heaps, default=None),
                                        p95_ms=round(dt[int(len(dt)*.95)], 2),
                                        over100=sum(x>100 for x in dt), over50=sum(x>50 for x in dt),
                                        slow_gc=slow_gc, ui_updates=counts["audit.ui"], stage_bytes=costs))
                    if opening or play:
                        results[-1].update(browser_opening=opening, browser_play=play)
                        opening, play = [], []
                    frames, heaps, collections, costs, counts = [], [], [], {}, {}
                    allocated = steps = 0
                    peak = None
                if event == "radio.objects":
                    n, _, resources, orphans = map(int, value.split())
                    results[n-1].update(resources=resources, orphans=orphans)
                if event == "radio.done":
                    done = value
    if active or steps or not results or done != f"rounds={len(results)}" or len(retained) != len(results)-1:
        raise ValueError("未正常结束或缺少跨局存活记录")
    if len({row["steps"] for row in results}) != 1:
        raise ValueError("不同轮的规则步数不一致")
    if any("orphans" not in r for r in results):
        raise ValueError("缺少清理后对象统计")
    return results, list(retained.values())


def summarize(rows):
    return {k: round(median(r[k] for r in rows if r[k] is not None), 3)
            for k in ("allocation_mib", "gc", "gc_low_kib", "p95_ms", "nodes", "objects") if any(r[k] is not None for r in rows)}


def report(path, baseline=None):
    rows, retained = analyze(path)
    warm = rows[1:] or rows
    window = max(1, len(warm)//3)
    print(path, len(rows), "轮，峰值", rows[-1]["peak"], "超过 100 ms", sum(x["over100"] for x in warm))
    print("预热后超过 50 ms", sum(x["over50"] for x in warm), "其中伴随 GC", sum(x["slow_gc"] for x in warm))
    print("每轮步数", rows[-1]["steps"], "UI 更新次数中位数", median(r["ui_updates"] for r in warm))
    print("预热后中位数", summarize(warm))
    print("前段", summarize(warm[:window]), "末段", summarize(warm[-window:]))
    print("阶段分配 MiB（每轮中位数）",
          {k: round(median(x["stage_bytes"][k] for x in warm)/1048576, 3) for k in warm[0]["stage_bytes"]})
    if len(rows) >= 64:
        for start in range(0, len(rows), 64):
            group = rows[start:start+64]
            print(f"第 {start+1}–{start+len(group)} 轮", summarize(group),
                  "引擎间隔超过 100 ms", sum(r["over100"] for r in group))
    for key, label in (("browser_opening", "建场首步"), ("browser_play", "局内后续")):
        samples = sorted(v for r in rows for v in r.get(key, []))
        if samples:
            print("浏览器", label, len(samples), "帧，P95 / 最大 ms",
                  samples[int(len(samples)*.95)], samples[-1],
                  "超过 50 / 100 ms", sum(v > 50 for v in samples), sum(v > 100 for v in samples))
    if baseline:
        reference, _ = analyze(baseline)
        if rows[0]["steps"] != reference[0]["steps"] or rows[0]["peak"] != reference[0]["peak"]:
            raise ValueError("基线与实测的步数或峰值不同，不能直接比较")
        old, new = summarize(reference[1:] or reference), summarize(warm)
        print("相对基线变化 %", {k: round((new[k]/v-1)*100, 2) for k,v in old.items() if v and k in new})
    live = [v for v in retained if not v.endswith("arena=False client=False")]
    print("延后释放", [v for v in retained if "age=" in v and v not in live])
    print("跨局仍存活", live, "孤儿节点峰值", max(x["orphans"] for x in rows))
    return rows, live



def run(folder, path, rounds, browser):
    if not browser:
        for name in ("chrome", "msedge", "chromium", "chromium-browser"):
            browser = shutil.which(name)
            if browser:
                break
        if not browser:
            for root in ("ProgramFiles", "ProgramFiles(x86)", "LOCALAPPDATA"):
                for app in ("Google/Chrome/Application/chrome.exe", "Microsoft/Edge/Application/msedge.exe"):
                    if root in os.environ and (exe := Path(os.environ[root])/app).is_file():
                        browser = str(exe)
                        break
                if browser:
                    break
    if not browser:
        raise ValueError("未找到 Chromium，请使用 --browser 指定路径")
    flags = ["--wp-auto=radio90", f"--wp-endurance={rounds}", "--wp-delayms=1400",
             "--wp-frameaudit", "--wp-snapshotperf"]
    html, count = re.subn(r'"args"\s*:\s*\[\s*\]', '"args":'+json.dumps(flags),
                          (folder/"index.html").read_text(encoding="utf-8"))
    if count != 1 or "</head>" not in html:
        raise ValueError("需要使用空启动参数的 WebBotCheck 诊断包")
    # 按轮提交并串行发送，避免浏览器日志截断或跨轮乱序。
    probe = """<script>
    let samples=[], chain=Promise.resolve(), active=false, last=0;
    function frame(){
        const now=performance.now();
        if(active && last) samples.push([Math.round(now*10)/10,"frame",Math.round((now-last)*10)/10]);
        last=now;
        requestAnimationFrame(frame);
    }
    requestAnimationFrame(frame);
    const priorTrace=window.uwGameTrace;
    window.uwGameTrace=(event,data)=>{
        if(priorTrace) priorTrace(event,data);
        if(event==="radio.build") active=true;
        if(event==="radio.cycle") active=false;
        if(!/^(radio\\.(build|cycle|retained|recheck|objects|cleanup|done|fail)|audit\\.(frame|filter|build|legal|ui)|fault)$/.test(event)) return;
        samples.push([Math.round(performance.now()*10)/10,event,data]);
        if(['radio.objects','radio.done','radio.fail','fault'].includes(event)){
            const body=JSON.stringify(samples);
            samples=[];
            chain=chain.then(()=>fetch('/sample',{method:'POST',body}));
        }
    };
    window.addEventListener('error', e=>window.uwGameTrace('fault',e.message));
    </script>"""
    page = html.replace("</head>", probe+"</head>").encode()
    done = threading.Event()

    class Handler(SimpleHTTPRequestHandler):
        def __init__(self, *args, **kwargs):
            super().__init__(*args, directory=str(folder), **kwargs)

        def log_message(self, *args):
            pass

        def end_headers(self):
            self.send_header("Cross-Origin-Opener-Policy", "same-origin")
            self.send_header("Cross-Origin-Embedder-Policy", "require-corp")
            super().end_headers()

        def do_GET(self):
            if self.path != "/index.html":
                return super().do_GET()
            self.send_response(200)
            self.send_header("Content-Type", "text/html;charset=utf-8")
            self.end_headers()
            self.wfile.write(page)

        def do_POST(self):
            size = int(self.headers.get("Content-Length", 0))
            if self.path != "/sample" or not 0 < size <= 4*1024*1024:
                return self.send_error(400)
            raw = self.rfile.read(size)
            batch = json.loads(raw)
            with path.open("ab") as out:
                out.write(raw+b"\n")
            self.send_response(204)
            self.end_headers()
            if batch[-1][1] in ("radio.fail", "radio.done", "fault"):
                done.set()

    path.parent.mkdir(parents=True, exist_ok=True)
    path.touch(exist_ok=False)
    with ThreadingHTTPServer(("127.0.0.1", 0), Handler) as server, tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as profile:
        threading.Thread(target=server.serve_forever, daemon=True).start()
        proc = subprocess.Popen([browser, "--headless=new", "--no-first-run", "--user-data-dir="+profile,
                                 "--window-size=1296,815", f"http://127.0.0.1:{server.server_port}/index.html"],
                                creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0),
                                stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        try:
            until = time.monotonic()+60+rounds*30
            while not done.wait(1):
                if proc.poll() is not None or time.monotonic()>until or (
                        path.stat().st_size == 0 and time.monotonic()>until-rounds*30):
                    raise ValueError("未收到完整数据，请核对浏览器和 WebBotCheck 诊断包")
        finally:
            if proc.poll() is None:
                proc.terminate()
                try:
                    proc.wait(timeout=5)
                except subprocess.TimeoutExpired:
                    proc.kill()
                    proc.wait()
            server.shutdown()


def export_package(godot, folder):
    root = Path(__file__).resolve().parents[2]
    folder = folder.resolve()
    folder.mkdir(parents=True, exist_ok=False)
    env = dict(os.environ, WebBotCheck="true", NuGetAudit="false")
    with (folder.parent/(folder.name+"-export.log")).open("xb") as log:
        result = subprocess.run([godot, "--headless", "--path", str(root), "--export-release",
                                 "Web", str(folder/"index.html")], env=env, cwd=root,
                                stdout=log, stderr=subprocess.STDOUT,
                                creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
    if result.returncode or not (folder/"index.pck").is_file():
        raise ValueError("Web 导出失败，请检查同名导出日志")
    if not (folder/"art").exists():
        shutil.copytree(root/"build/web/art", folder/"art")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path, help="诊断包目录或 .jsonl 文件")
    parser.add_argument("--rounds", type=int, default=4, help="运行局数，默认 4")
    parser.add_argument("--godot", default=os.environ.get("UW_WEB_GODOT"),
                        help="Web 导出用 Godot 路径，配合 --export 使用")
    parser.add_argument("--export", action="store_true", help="先将当前工程导出到指定的新目录")
    parser.add_argument("--browser", help="Chrome 或 Edge 可执行文件")
    parser.add_argument("--baseline", type=Path, help="用于对比的历史 .jsonl")
    parser.add_argument("--output", type=Path, help="新轨迹路径，默认在项目 logs 下")
    args = parser.parse_args()
    path = args.source
    if args.export and (not args.godot or args.rounds < 2):
        parser.error("导出请指定 --godot 或 UW_WEB_GODOT，至少运行两轮")
    try:
        if args.export:
            export_package(args.godot, path)
        if path.is_dir():
            if args.rounds < 2:
                parser.error("至少两轮才能检查跨局释放")
            path = args.output or Path(__file__).resolve().parents[2]/"logs"/time.strftime("radio-%Y%m%d-%H%M%S.jsonl")
            run(args.source.resolve(), path, args.rounds, args.browser)
        rows, live = report(path, args.baseline)
        if args.source.is_dir() and len(rows) != args.rounds:
            parser.error("实际局数与请求不符")
        if live or any(r["orphans"] for r in rows):
            parser.exit(1, "发现跨局存活或孤儿节点，需要复查\n")
    except (OSError, ValueError, IndexError, KeyError) as exc:
        parser.error(str(exc))


if __name__ == "__main__":
    main()

