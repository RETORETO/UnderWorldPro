"""用 Python 3 在本目录生成公开版。只读取两份面向玩家的 Markdown。"""
from pathlib import Path
import re
from html import escape
root=Path(__file__).resolve().parent
sections=[]
ids=set()
refs=set()
def link(m):
    key=m[1]
    refs.add(key)
    return f'<a href="#{key}">{m[0]}</a>'
for file in ['综合规则.md','原版对照.md']:
    for raw in (root/file).read_text('utf-8-sig').splitlines():
        if not raw.strip() or raw.startswith('# '): continue
        if raw.startswith('## '):
            n,title=raw[3:].split(' ',1)
            sections.append((n,title,[]))
            continue
        m=re.fullmatch(r'(\d+\.\d+|[CDQ]\d+) (.+?)　(.+)',raw)
        if not m:
            assert not re.match(r'[CDQ]?\d',raw),raw
            continue
        k,h,t=m.groups()
        assert k not in ids
        ids.add(k)
        t=re.sub(r'§(\d{3,4}\.\d+)|(?<![A-Z0-9])((?:D|C|Q)\d\d)\b',lambda x:link(x) if x[1] else f'<a href="#{x[2]}">{x[2]}</a>',escape(t))
        sections[-1][2].append(f'<article id="{k}" class="{"case" if h=="例" else ""}"><a class="num" href="#{k}" title="定位到本条">{k}</a><div><b>{escape(h)}</b>　{t}</div></article>')
assert refs<=ids,refs-ids
nav=body=''
for n,title,rows in sections:
    nav+=f'<a href="#s{n}"><i>{n}</i>{title}</a>'
    body+=f'<section id="s{n}"><h2><em>{n}</em>{title}</h2>{"".join(rows)}</section>'
page=r"""<!doctype html>
<html lang="zh-Hans"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>隐秘世界 · 电子版综合规则 | UWPro</title>
<style>
*{box-sizing:border-box}body{--ink:#192e32;--green:#14645e;--line:#dadfd7;margin:0;background:#f8f8f3;color:var(--ink);font:16px/1.88 "Microsoft YaHei","PingFang SC",sans-serif}a{color:var(--green);text-underline-offset:4px}a:hover{color:#b36122}header{position:sticky;top:0;background:#102f32;color:white;z-index:3}.bar,.wrap{max-width:1230px;margin:auto;display:flex;padding:0 32px;gap:48px}.bar{align-items:center;height:74px}.brand{width:255px;flex:none;letter-spacing:2px;color:white;font:600 20px Georgia,serif;text-decoration:none}.brand span{color:#e4c588;margin-right:13px}input{border:1px solid #618284;background:#214649;color:white;border-radius:6px;padding:10px 14px;font:inherit;line-height:1.35;width:min(510px,50%);min-width:0;color-scheme:dark}input::placeholder{color:#c8d6d2}button{font:inherit;color:inherit;cursor:pointer;background:none;border:1px solid #638486;border-radius:5px;padding:3px 13px;white-space:nowrap}.bar #print{margin-left:auto}#menu{display:none}nav{width:255px;flex:none;position:sticky;top:74px;height:calc(100vh - 74px);overflow:auto;padding:24px 0}nav a{display:flex;text-decoration:none;color:#32494a;padding:5px 9px;font-size:14px;border-radius:4px}nav a.active{background:#e2ebe4;color:#075550;font-weight:700}i,.num,em{font:600 14px/1.9 Consolas,monospace;color:var(--green)}i{display:inline-block;flex:none;width:45px}nav a:nth-child(13){border-top:1px solid #cdd9d2;margin-top:12px;padding-top:12px}main{max-width:828px;min-width:0;padding-bottom:25vh;flex:1}.hero{margin-top:32px;background:#173d3d;color:#fff;padding:32px 34px;border-radius:9px;position:relative;overflow:hidden}.hero:after{content:"";position:absolute;right:-112px;top:-102px;width:280px;height:280px;border:1px solid #ac9760;border-radius:50%;box-shadow:0 0 0 24px #173d3d,0 0 0 25px #997e46,0 0 0 60px #173d3d,0 0 0 61px #997e46;opacity:.45}.hero>*{position:relative;z-index:1}small{letter-spacing:2px;color:#e2c48c;font-size:13px}h1,h2{font-family:"Songti SC",SimSun,serif}h1{margin:6px 0 16px;font-size:clamp(26px,3vw,37px);line-height:1.5}.links{display:flex;gap:9px;flex-wrap:wrap}.links a{color:#f7f6ec;border:1px solid #72908a;padding:3px 10px;border-radius:4px;font-size:14px;text-decoration:none}.links a:hover{background:#32625d}.intro,footer{color:#556967;font-size:14px}h2{font-size:24px;border-bottom:2px solid var(--green);margin:34px 0 0;padding-bottom:9px;line-height:1.5}em{display:inline-block;margin-right:14px;font-size:19px}section,article{scroll-margin-top:90px}article{display:grid;grid-template-columns:76px 1fr;gap:8px;padding:16px 5px;border-bottom:1px solid var(--line);overflow-wrap:anywhere}article:target{background:#fff1cc;box-shadow:inset 3px 0 #b47e30}.num{text-decoration:none;text-align:center;padding-top:2px}b{font-size:17px;color:#113e40}.case{color:#435954;background:#eef2eb}.case b{color:#856029}#status{padding:16px 0;color:#476763}#status button{margin-left:12px}footer{padding-top:24px}[hidden]{display:none!important}
@media(max-width:940px){.bar,.wrap{padding:0 18px;gap:12px}.bar{height:62px}.brand{width:auto;font-size:16px}.brand span,#print{display:none}input{flex:1;font-size:16px}#menu{display:block}nav{display:none;position:fixed;top:62px;left:0;height:calc(100dvh - 62px);background:#f8f8f3;z-index:2;padding:12px;width:275px;box-shadow:8px 0 30px #152f3226}nav.open{display:block}main{margin:auto}.hero{margin-top:18px;padding:21px}.hero:after{opacity:.2}article{grid-template-columns:1fr;gap:2px;padding:13px 5px}.num{text-align:left}h2{font-size:21px}section,article{scroll-margin-top:72px}}
@media print{header,nav,.links,#status,.hero:after{display:none!important}.wrap{display:block;padding:0}main{max-width:none;padding:0}.hero{background:none;color:black;padding:0;margin:0}small{color:#333}article{break-inside:avoid;display:block;padding:8px 0;font-size:11pt}article div{display:inline}.num{margin-right:12px}h2{break-after:avoid}a{text-decoration:none;color:black}}
</style>
<header><div class="bar"><a href="#top" class="brand"><span>UW</span>隐秘世界</a><input id="find" type="search" aria-label="检索规则" placeholder="搜索条号或关键词" autocomplete="off"><button id="menu" aria-expanded="false">目录</button><button id="print">打印</button></div></header>
<div class="wrap"><nav aria-label="章节">NAVLIST</nav>
<main><div id="top" style="scroll-margin-top:100px"><div class="hero"><small>UWPRO　/　双人对战　·　2026.12.16</small><h1>电子版综合规则</h1><div class="links"><a href="#sQ">对局速查</a><a href="#302.2">再调度</a><a href="#s500">响应时机</a><a href="#s800">地区对抗</a><a href="#sD">原版差异</a><a href="#sA">暗藏者裁定</a><a href="#505.1">原子锁</a><a href="#604.1">按句结算</a><a href="#605.1">部分结算</a></div></div>
<p class="intro">第一版修订　·　COUNT 条规则　·　点击条号可定位并分享地址。对局按电子版现行裁定处理。卡号例外限所述情形。R 编号对应项目裁定记录。原版页码按书内印刷页标注。对照覆盖已核实的通则与代表性卡例，未逐卡比对。</p></div>
<div id="status" role="status" hidden><span></span><button>清空搜索</button></div>RULEBODY
<footer>《隐秘世界》双人对战 · UWPro 电子版　 <a href="#top">返回顶部 ↑</a></footer></main></div>
<script>
const el=s=>document.querySelector(s),all=s=>Array.from(document.querySelectorAll(s)),field=el('#find'),nav=el('nav'),statusBox=el('#status'),sections=all('section'),items=all('article'),navs=all('nav a')
const clean=s=>s.toLowerCase().replace(/[§\s]/g,'')
const texts=items.map(a=>clean(a.innerText+' '+a.parentNode.querySelector('h2').innerText))
function search(){
 let tokens=field.value.trim().split(/\s+/).map(clean).filter(Boolean),n=0
 items.forEach((a,i)=>{a.hidden=!tokens.every(t=>texts[i].includes(t));if(!a.hidden)n++})
 sections.forEach(s=>s.hidden=!s.querySelector('article:not([hidden])'))
 el('#top').hidden=!!tokens.length;statusBox.hidden=!tokens.length
 el('#status span').textContent=n?'找到 '+n+' 条':'没有匹配条文，请尝试较短的关键词'
}
function closeMenu(){nav.classList.remove('open');el('#menu').setAttribute('aria-expanded','false')}
function reset(){field.value='';search();closeMenu()}
function home(){reset();history.replaceState(null,'',location.pathname+location.search);window.scrollTo(0,0)}
el('#menu').onclick=()=>el('#menu').setAttribute('aria-expanded',nav.classList.toggle('open'))
field.oninput=()=>{closeMenu();search();if(location.hash)history.replaceState(null,'',location.pathname+location.search);window.scrollTo(0,0)}
el('#status button').onclick=home
el('#print').onclick=()=>window.print()
document.addEventListener('click',e=>{let a=e.target.closest('a');if(a){let id=a.hash.slice(1);reset();requestAnimationFrame(()=>document.getElementById(id)?.scrollIntoView())}else if(!e.target.closest('#menu,nav'))closeMenu()})
window.addEventListener('hashchange',()=>{reset();document.getElementById(location.hash.slice(1))?.scrollIntoView()})
document.addEventListener('keydown',e=>{if(e.key==='Escape')home();if(e.key==='/'&&e.target!==field){e.preventDefault();field.focus()}})
function current(){let i=sections.findLastIndex(s=>!s.hidden&&s.getBoundingClientRect().top<130);navs.forEach((a,j)=>a.classList.toggle('active',j===i))}
window.addEventListener('scroll',current,{passive:true});current()
</script></html>"""
page=page.replace('NAVLIST',nav).replace('RULEBODY',body).replace('COUNT',str(sum(x[0].isdigit() for x in ids)))
assert set(re.findall('href="#([^"]+)"',page))<=set(re.findall(' id="([^"]+)"',page))
(root/'index.html').write_text(page,encoding='utf8',newline='\n')
print(len(ids),len(sections),len(page.encode()))

