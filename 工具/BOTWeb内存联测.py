"""在本机的 Web 诊断导出中执行内存对战。只在 HTTP 响应中传入模式，导出文件保持原样。"""
import argparse
import json
import re
import subprocess
import tempfile
import threading
import time
from pathlib import Path

import bot_batch as b
from BOT冻结版本 import catalog
from BOT内存验收 import collect
from Web.Web预览服务器 import ThreadingTCPServer, make_handler

MODES = ("botcheck", "botmatch", "botvsbot")


def launch_page(text, mode, profile=None):
    marker = re.compile(r"(?m)^(\s*const GODOT_CONFIG\s*=\s*)(\{.*\})(;?\s*)$")
    match = marker.search(text)
    b.require(mode in MODES and match is not None, "缺少可识别的 Web 导出启动配置")
    config = json.loads(match[2])
    config["args"] = [s for s in config.get("args", []) if not s.startswith("--wp-auto=")]
    config["args"].append("--wp-auto=" + mode)
    # Web 仅在详细显示日志开启时输出快照重建完成标记。
    if mode != "botcheck" and "--wp-animlog" not in config["args"]:
        config["args"].append("--wp-animlog")
    if mode == "botvsbot" and profile:
        config["args"] = [a for a in config["args"] if not a.startswith("--wp-botprofile=")]
        config["args"].append("--wp-botprofile=" + profile)
    return (text[:match.start(2)] + json.dumps(config, ensure_ascii=False) + text[match.end(2):]).encode()


def handler(directory, profile=None):
    text = (directory / "index.html").read_text(encoding="utf-8-sig")
    pages = {"/" + mode + ".html": launch_page(text, mode, profile) for mode in MODES}

    class TestHandler(make_handler(str(directory))):
        def do_GET(self):
            if self.path not in pages:
                return super().do_GET()
            page = pages[self.path]
            self.send_response(200)
            self.send_header("Content-Type", "text/html; charset=utf-8")
            self.send_header("Content-Length", str(len(page)))
            self.end_headers()
            self.wfile.write(page)

        def log_message(self, fmt, *args):
            pass

    return TestHandler


def smoke(edge, prefix, url, mode, timeout):
    # 独立浏览器进程、临时用户目录、只监听本机的动态端口。
    with tempfile.TemporaryDirectory(prefix="bot-memory-", ignore_cleanup_errors=True) as profile:
        port_file = Path(profile) / "DevToolsActivePort"
        with (prefix.parent / ("edge-" + mode + ".log")).open("wb") as stderr:
            browser = subprocess.Popen([edge, "--headless=new", "--no-first-run", "--no-default-browser-check",
                                        "--user-data-dir=" + profile, "--remote-debugging-port=0",
                                        "--window-size=1440,900", "--enable-unsafe-swiftshader", "about:blank"],
                                       stdout=stderr, stderr=stderr)
            try:
                for _ in range(300):
                    if port_file.exists() and port_file.stat().st_size > 0:
                        break
                    time.sleep(.1)
                b.require(port_file.exists(), "浏览器没有启动本次临时配置的调试端口")
                port = port_file.read_text().splitlines()[0]
                marker = "[BotCheck] PASS" if mode == "botcheck" else "[ArenaOl] 战场已按快照重建"
                with Path(f"{prefix}-{mode}.log").open("wb") as stream:
                    subprocess.run(["node", Path(__file__).parent / "Web/Web运行自检.mjs", "--url", url + mode + ".html",
                                    "--port", port, "--shot", f"{prefix}-{mode}.png", "--wait", str(timeout),
                                    "--until", marker], stdout=stream, stderr=subprocess.STDOUT,
                                   timeout=timeout + 90, check=True)
                print(mode, "通过", flush=True)
            finally:
                # Windows 上启动器可能已退出并重新拉起浏览器，用本次独立配置返回的端口关闭它。
                if port_file.exists():
                    addr = port_file.read_text().splitlines()
                    if len(addr) >= 2 and addr[0].isdigit() and addr[1].startswith("/devtools/browser/"):
                        subprocess.run(["node", "-e",
                                        "const s=new WebSocket(process.argv[1]);"
                                        "s.onopen=()=>s.send(JSON.stringify({id:1,method:'Browser.close'}));"
                                        "s.onerror=s.onclose=()=>process.exit();setTimeout(()=>process.exit(),3000)",
                                        "ws://127.0.0.1:" + addr[0] + addr[1]], timeout=8)
                if browser.poll() is None:
                    try:
                        browser.wait(timeout=30)
                    except subprocess.TimeoutExpired:
                        browser.terminate()
                        browser.wait(timeout=45)


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("directory", type=Path, help="已启用 WebBotCheck=true 且已放好 art 的导出目录")
    p.add_argument("-o", "--prefix", type=Path, required=True)
    p.add_argument("--edge", type=Path, default=Path("C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe"))
    p.add_argument("--wait", type=int, default=600)
    p.add_argument("--profile", choices=list(catalog()), help="双 BOT 页面指定内置卡组")
    args = p.parse_args()
    args.prefix.parent.mkdir(parents=True, exist_ok=True)
    with ThreadingTCPServer(("127.0.0.1", 0), handler(args.directory.resolve(), args.profile)) as server:
        worker = threading.Thread(target=server.serve_forever, daemon=True)
        worker.start()
        try:
            for mode in MODES:
                smoke(args.edge, args.prefix, f"http://127.0.0.1:{server.server_address[1]}/", mode, args.wait)
        finally:
            server.shutdown()
            worker.join()
    collect(args.prefix, True, 3 * len(catalog()))


if __name__ == "__main__":
    main()
