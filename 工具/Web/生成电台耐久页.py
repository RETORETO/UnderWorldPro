"""为带 WebBotCheck 的 Web 导出生成同页 10 分钟长堆叠测试，保留原始 index.html。"""
import argparse
import re
from pathlib import Path

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("directory", type=Path, help="含 index.html 的诊断包目录")
root = parser.parse_args().directory
html = (root / "index.html").read_text(encoding="utf-8")
html, hits = re.subn(r'"args"\s*:\s*\[\s*\]', '"args":["--wp-auto=radio90","--wp-endurance","--wp-frameaudit"]', html)
if hits != 1 or html.count('<script src="index.js">') != 1:
    raise SystemExit("预期 Godot 默认导出模板和空启动参数，请检查 index.html")

panel = r"""<aside style="position:fixed;z-index:10000;top:8px;left:8px;background:#101927ed;color:#f7eedc;border:1px solid #ac905f;padding:10px 14px;font:14px/1.6 sans-serif">
<strong style="color:#edc682">黑黄紫电台 · 10 分钟耐久测试</strong>　<button id="exportRuns">导出 CSV</button>
<div id="radioState">正在加载诊断包，请保持前台运行</div>
<div id="radioMemory">等待运行时信息</div>
<div id="radioResult">等待首轮清空</div></aside>
<script>
(() => {
  const status = document.getElementById("radioState"), result = document.getElementById("radioResult");
  const rows = [["round","elapsed_s","rule","ui","hits","misses","nodes","objects","heap_KiB","GC0_total","play_intervals","p95_ms","over_100_ms",
    "finalizers","GC0_delta","play_alloc_bytes","play_min_heap_KiB","play_max_heap_KiB","resources","orphans",
    "arena_alive_after_next_round","client_alive_after_next_round"]];
  const memory=document.getElementById("radioMemory");
  let finalizers="unknown", firstGC, allocated=0, low=Infinity, high=0;
  let start, last, active=false, playing=true, frames=[], hits, misses, peak, ui;
  const previous = window.uwGameTrace;
  window.uwGameTrace = (name, data) => {
    if (previous) previous(name,data);
    const now = performance.now();
    switch (name) {
      case "runtime.finalizers":
        finalizers=data;
        memory.textContent=data==="started"?"已启动 Web 终结器线程":"未调用模板终结器入口";
        break;
      case "audit.window": playing=data==="play"; last=undefined; break;
      case "audit.frame": {
        if (!active || !playing) break;
        const [,bytes,gc,heap]=data.split(" ",4).map(Number);
        firstGC??=gc;
        allocated+=bytes;
        low=Math.min(low,heap);
        high=Math.max(high,heap);
        if (last!==undefined) frames.push(now-last);
        last=now;
        break;
      }
      case "radio.build":
        if (!active) { active=true; start??=now; last=undefined; }
        status.textContent="第 "+rows.length+" 轮　堆叠 "+data.match(/\d+/)[0]+"　已运行 "+Math.floor((now-start)/1000)+" 秒";
        break;
      case "radio.pool": [hits,misses]=data.match(/\d+/g); break;
      case "radio.cycle": [peak,ui]=data.match(/\d+/g); active=false; break;
      case "radio.cleanup": {
        const [round,nodes,objects,heap,gc]=data.split(" ");
        frames.sort((a,b)=>a-b);
        const p95=frames.length?frames[Math.floor(frames.length*.95)].toFixed(1):"";
        rows.push([round,Math.round((now-start)/1000),peak,ui,hits,misses,nodes,objects,heap,gc,frames.length,p95,frames.filter(x=>x>100).length,
          finalizers,gc-firstGC,allocated,low,high,"","","",""]);
        memory.textContent="终结器 "+finalizers+"　动态分配 "+(allocated/1048576).toFixed(1)+" MiB　GC0 增量 "+(gc-firstGC)+"　动态堆范围 "+(low/1024).toFixed(1)+"–"+(high/1024).toFixed(1)+" MiB";
        firstGC=undefined; allocated=0; low=Infinity; high=0;
        result.textContent="上轮峰值 "+peak+" / "+ui+"　复用 "+hits+"　节点 "+nodes+"　对象 "+objects+"　托管堆 "+(heap/1024).toFixed(1)+" MiB　动态帧 P95 "+p95+" ms";
        frames=[];
        break;
      }
      case "radio.objects": {
        const [round,,resources,orphans]=data.split(" ");
        const row=rows[rows.length-1];
        if (row[0]===round) row.splice(-4,2,resources,orphans);
        break;
      }
      case "radio.retained": {
        const [round,arena,client]=data.split(" ");
        const row=rows[rows.length-1];
        if (row[0]===round) row.splice(-2,2,arena.split("=")[1],client.split("=")[1]);
        break;
      }
      case "radio.done": status.textContent="已完成 "+(rows.length-1)+" 轮"; break;
      case "radio.fail": status.textContent="压测中断 "+data; break;
    }
  };
  document.getElementById("exportRuns").onclick=()=>{
    const link=document.createElement("a");
    link.href=URL.createObjectURL(new Blob([rows.map(r=>r.join(",")).join("\n")],{type:"text/csv"}));
    link.download="radio-endurance.csv";
    link.click();
    setTimeout(()=>URL.revokeObjectURL(link.href),1000);
  };
})();
</script>"""
target = root / "endurance.html"
target.write_text(html.replace('<script src="index.js">', panel + '<script src="index.js">'), encoding="utf-8")
print(target)

