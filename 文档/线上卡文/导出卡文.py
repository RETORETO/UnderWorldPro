import os
from pathlib import Path
os.chdir(Path(__file__).resolve().parents[2])
from pathlib import Path
import re,json,collections,xml.etree.ElementTree as ET,difflib
cards=ET.parse('文档/附件/Card.xml').findall('.//card')
rs=json.loads(Path('规则/裁定记录.json').read_text(encoding='utf-8-sig'))['rulings']
def norm(k):
 return re.sub(r'\d+',lambda m:str(int(m[0])),k.upper())
def clean(t):
 t=re.split(r'-{4,}|能力图标[/／]|FAQ\s*[：:]|初始手牌[：:]|【FAQ】',t,flags=re.I)[0]
 return re.sub(r'\s+',' ',t.strip())
def squash(t):
 return re.sub(r'[\s，。、；;：:（）()！【】\[\]［］「」“”·.,\-『』◆]','',t)
orig={norm(c.findtext('name').split()[0]):c for c in cards}
def get(t,k):
 x=re.search('^'+k+r' = "((?:[^"\\]|\\.)*)"',t,re.M)
 return x[1].replace(r'\"','"').replace(r'\n','\n') if x else ''
data={}
for p in sorted(Path('Cards/Data').rglob('*.tres')):
 t=p.read_text(encoding='utf-8-sig')
 k=p.stem.split('_')[0]; n=get(t,'CardName')
 a=orig.get(norm(k))
 v=get(t,'CardText')
 arr=re.search(r'^Effects = Array\[String\]\((\[.*?\])\)\s*$',t,re.M|re.S)
 if arr:v=' '.join(json.loads(arr[1]))
 o=a.findtext('text') if a is not None else ''
 if k in data:print('duplicate',k)
 data[k]=[n,clean(o or ''),clean(v),p,a.findtext('name').split(' ',1)[-1] if a is not None else '',o,v]

scripts={p.stem.split('_')[0]:p for d in ['Cards/Effects','Cards/Script/CouncilCards'] for p in Path(d).rglob('*.cs')}
def code(k):
 if k not in scripts:return ''
 return re.sub(r'//[^\n]*','',scripts[k].read_text(encoding='utf-8-sig'))
def times(k):return re.findall(r'\bTiming\s*=\s*EffectTiming\.(\w+)',code(k))

import csv,html
out=Path(__file__).parent.resolve()
changed={k for k,(_,o,v,*_) in data.items() if v and squash(o)!=squash(v)}
notes="""JC077 伤害替代 触发→持续 伤害落下前改换承受者。仅保护同地区的本方非灵体角色，不先让原角色受伤。 DamageRedirect
JC121 伤害替代 触发→持续 进场结附仍是触发。只有宿主将受伤时的转移是持续替代，不另开响应窗口。 DamageRedirect
BQ038 持续修正 触发→持续 袭击时饮血仍是触发。隐秘对抗直接计算加值，按符合条件的角色数计，同一角色不因多件装备重复计算。 DuelBonus
JZ038 持续修正 触发→持续 雕像直接增加宿主的死亡触发次数。原件与额外一份分别选择、排序和入栈，无须先结算雕像的触发。 ExtraDeathTriggerFilter/R105
WM094 费用检查 强制触发→持续 现身前检查锁定标志并收取费用。未支付则不能现身，不会先现身再终止。第一项行动仍不能被响应。 RevealTaxCounter
JC105 入墓时序 替代措辞→死亡触发 另一个本方灵体死亡后先入墓。发动时选目标并决定是否支付2，结算时才从墓地封印。 OnCardDied
MSBQ01 入墓时序 替代措辞→离场触发 鲜血随宿主离场先入墓。结算时逐张检查，已离墓或离墓后又回来的牌跳过，其余照常封印。 SealLeftAttachedBloodToSelf/MS-R01
BQ007 展示牌去向 替代措辞→对抗结束触发 展示牌暂留，触发结算时才封印。放弃则按通常流程归位。与乔治先回库再封印的时序不同。 OnSecretDuelEnded/R50
BQ098 打出许可 行动→持续 末项持续授予从指定封印区正面打出的许可。仍按正常打出步骤支付费用、检查忠诚，不另发动一次行动能力。 PlayPermissionZone
JC079 赢取时序 删去歧义措辞 赢取时先处理可响应的触发。成功移至计分区才不参加后续归位，未移走时依通常规则处理。 OnAreaWon
BQ058 赢取时序 删去歧义措辞 赢取触发结算时可以先移动核心角色。未移动时随地区正常处理，无须另设回底替代。 OnAreaWon
XG011 触发次数 拆成三条现身触发 现身时逐档判断。三个隐秘标志可产生三条独立的袭击1，各选目标并分别结算。响应中减少标志不取消已入栈的袭击。 StrikeTier/R132
MSJC015 开局时序 持续→触发 调度完成后只入栈一次，可以响应。以实际开局流程为准，不能仅凭脚本的持续标记判断。 Continuous/R181
BQ076 抓牌替代 触发→持续 抓牌前选择。取出封印牌则略过该次抓牌，不产生该次抓牌事件。圣甲虫产业附属进场封印仍是触发。 Static/R50
BQ078 进场时序 持续→进场触发 进场时将目标玩家牌库顶四张置入墓地。裁定已核对卡图，此处修正的是旧录入。 EnterTrigger/R54
JZ007 入墓时序 闪烁→因闪烁入墓 须因宿主闪烁导致古卷入墓才触发。改为收藏是结算动作，不能据此跳过入墓。 OnEnterGraveyard
JZ018 持续检查 强制触发→持续 秘社不符时必须牺牲，不安排可响应的强制触发。 SacrificeUnlessCouncilName
JZ066 入墓时序 替代措辞→入墓触发 从任一区域入墓后，资产区有紫才可选择封印在目标水域地区。 OnEnterGraveyard
JZ073 持续修正 行动→持续 防御力随地区上的本方势力标志数量变化。令角色失去屏障仍须发动行动。 Continuous
LC005 进场时序 补关键词与进场触发 补公开、声望。资产区有圣时，进场能力给本地区另一个目标角色加标志。 EnterTrigger
WM026 入墓时序 持续替代→死亡触发 先死亡入墓，触发结算时移回死亡地区，然后转变。不能直接留场转变。 OnCardDied
WM055 入墓时序 替代措辞→入墓触发 从手中打出的法术正常结算并进入墓地后，再由触发从墓地封印。 OnEnterGraveyard/R78
WM098 入墓时序 拆分持续与强制触发 持续禁止全部敌方传闻发动。符合来源的传闻牌先入墓，再强制触发封印。删除离场洗回条款。 OnEnterGraveyard/R79
XG005 费用检查 触发→持续 敌方角色重置前由其操控者支付1，未支付则不重置。进场检索保留触发。 Continuous
XG007 入墓时序 替代措辞→死亡触发 按死亡时是否有时间标志判断。先入墓，再选择是否从墓地放回牌库顶。 OnCardDied/R40
XG025 入墓时序 替代措辞→死亡触发 先入墓。满足隐秘条件且有合法角色目标才可入栈，结算时从墓地封印。 OnCardDied/R41
XG030 展示牌去向 替代措辞→回库后触发 每回合首次隐秘对抗的展示牌先回库，再从牌库封印。首次结束后才进场不能补触发。 OnFirstSecretDuelEnded/R43
XQ006 伤害防止 触发→持续 非战斗伤害在造成前即被防止。进场时封印已横置角色仍是触发。 Continuous
XQ043 持续修正 补结附与持续 明确结附目标地区，区内灵体的能力图标持续转换。 Continuous
MSLC01 检索范围 精确名称→名称包含 仅节录行动6。可找名称含防暴构装体的角色，敌方角色最多的地区并列时由你选择。 CouncilActivated
BH020 文字 勘误 可推荐改为可推进，统一秘密计划关键词。 推进
BQ101 结附限制 补本方角色 限定本方角色为宿主，死亡触发不变。 OnCardDied
BQ107 文字 勘误 触发条件句末的「是」改为「时」。 OnCoreAbilityInvoked
JC018 关键词 展开威名 资源将威名移至末尾并展开。建议保留关键词，避免被理解为未参战也能放置势力标志。 Continuous
JC020 结附限制 目标限本方 缩小结附目标范围。整理稿另清理了末尾多余的顿号。 AttachmentActivated
JC053 费用 1→2 第二项快速行动费用升为2，仍须横置。 Cost = 2
JC099 文字 修正自指 持续能力中的徘徊的幽灵改为徘徊的鬼魂。 Continuous
JZ045 目标 补目标与术语 统一锁定标志的名称，并明确消灭分支需要指定目标。 EnterTrigger
LC009 费用 删除牺牲要求 宿主死亡后可以将其横置移回原地区，无须额外牺牲十字架。 OnCardDied
LC016 关键词 创伤1→2 改动创伤数值，准备步骤能力不变。 OnTurnStarted
LC019 费用 补横置 移除创伤须支付2并横置外科医生。 CharacterActivated
WM058 费用 明确支付者 额外的1由指定本方罪犯为目标的敌方卡牌的操控者支付。 OnBecomeTarget
WM091 标志 移动→新放 按角色死亡前的种类与数量新放标志。后续主动能力仍为移动标志。 OnCardDied
XG006 关键词 补暴露条件 非资产前增加暴露条件，不能无条件套用。 Continuous
XG010 费用 首项补1费 第一项检索鲜血需支付1并横置，第二项仍为5并横置。 CharacterActivated
XG047 关键词 补撤回 新增独立关键词撤回，略过重置的持续能力不变。 Static"""

def draft(k,v):
 edits={'JC077':('触发：','持续：'),'JC121':('触发：每当','持续：每当'),'BQ038':('触发：在进行','持续：在进行'),'JZ038':('触发：每当','持续：每当'),'JC105':('将该角色封印在目标角色上，而非置入墓地','将该角色牌从墓地封印在目标角色上'),'BQ007':('，而非洗入牌库',''),'BQ098':('行动：若达','持续：若达'),'JC079':('，而非置入其拥有者的牌库底',''),'BQ058':('，而非置于牌库底','')}
 if k in edits:
  a,b=edits[k]; assert v.count(a)==1,k
  return v.replace(a,b)
 if k=='XG011':return '【隐秘】灵体 '+' '.join(f'现身触发：若本方秘社上有至少{i}个【隐秘】标志，袭击1。' for i in range(1,4))
 if k=='WM094':return v.split('强制触发')[0]+'持续：暗藏者现身前，其操控者须为其上的每个锁定标志支付1，否则该暗藏者不能现身。'
 if k=='MSBQ01':return v.split('触发：每当')[0]+'触发：每当一个本方角色离场时，将原本结附于该角色且因此进入墓地的每张「鲜血」从墓地封印在龙之欢宴上。'
 if k=='JC020':return v.rstrip('、')
 if k=='JC018':return v.split('威名：')[0]+'威名'
 if k=='WM098':return v.split('强制触发')[0]+'强制触发：每当一张传闻牌因敌方玩家从手中弃掉它而进入墓地，或从敌方牌库进入墓地时，将该牌从墓地封印在枯井上。'
 return v
rows=[]
for line in notes.splitlines():
 k,tag,delta,why,ref=line.split(' ',4)
 n,o,v,p,*_=data[k]
 if k=='MSLC01':o,v=['行动6'+s.split('行动6')[1] for s in [o,v]]
 new=draft(k,v)
 status='资源已改' if k in changed else '措辞建议' if k in ['JC079','BQ058','XG011'] else '疑似漏改'
 assert k in changed or (squash(v)==squash(o) and new!=v),k
 focus='时序与效应' if tag not in {'检索范围','文字','结附限制','关键词','费用','目标','标志'} else '其他改动'
 sc=scripts[k];key,*rules=ref.split('/')
 ln=next((i for i,x in enumerate(sc.read_text(encoding='utf-8-sig').splitlines(),1) if key in x.split('//')[0]),None)
 evidence=sc.as_posix()+(('#L'+str(ln)+' · '+key) if ln else '')+(' · '+rules[0] if rules else '')
 rows.append([k,n,status,focus,tag,delta,o,v,new,why,p.as_posix(),evidence])
assert changed=={r[0] for r in rows if r[2]=='资源已改'} and len(set(r[0] for r in rows))==len(rows)==46
assert len(data)==738 and sum(bool(r[2]) for r in data.values())==709
headers='编号 卡名 状态 分组 主题 改动 旧档正文 资源现文 建议卡文 判断依据 资源路径 脚本与裁定'.split()
with (out/'线上卡文对照.csv').open('w',encoding='utf-8-sig',newline='') as f:
 w=csv.writer(f);w.writerow(headers);w.writerows(rows)
esc=html.escape
def diff(a,b):
 return ''.join(esc(b[x:y]) if op=='equal' else '<mark>'+esc(b[x:y])+'</mark>' for op,i,j,x,y in difflib.SequenceMatcher(None,a,b,autojunk=False).get_opcodes())
blocks=[]
for k,n,status,focus,tag,delta,o,v,new,why,path,evidence in rows:
 prior=diff(v,o) if status=='资源已改' else esc(o)
 content=f'<div><small>旧档 · Card.xml</small>{prior}</div><div><small>资源 · .tres</small>{diff(o,v)}</div>' if status=='资源已改' else f'<div><small>旧档与资源 · 正文一致</small>{diff(new,v)}</div>'
 blocks.append(f"""<article id="{k}" data-status="{status}" data-focus="{focus}">
 <header><a href="#{k}">{k}</a><h2>{esc(n)}</h2><b>{status}</b></header>
 <p><strong>{tag}　{delta}</strong>　{why}</p>
 <section>{content}</section><aside><button class="copy">复制卡文</button><small>建议卡文{' · 仅行动6' if k=='MSLC01' else ' · 沿用资源' if v==new else ' · 整理稿'}</small><span>{diff(v,new)}</span></aside>
 <details><summary>核对来源</summary>{path}<br>{evidence}</details></article>""")
controls=''.join(f'<p><strong>{k}　{data[k][0]}</strong>　{why}</p>' for k,why in [
 ('WM014','赢得其参与的战斗对抗后，可放弃造成战斗伤害，改为消灭当地目标暗藏者。这是直接替代。'),
 ('BH012','赢得指定势力对抗时直接抓牌。'),('JC034','满足吸血鬼参战条件后可令对手弃牌。选择是否执行不会使它变成触发。'),('BQ113','蝉屋在计分区时，赢得隐秘对抗后可直接发动核心能力。'),('BQ115','水没镇区在计分区时，发动核心能力可直接抓牌。')])

page="""<!doctype html><html lang="zh-CN"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>线上卡文对照 · 一对一对战</title>
<style>
*{box-sizing:border-box}body{background:#f5f4ef;color:#20373b;margin:0;font:16px/1.72 system-ui,"Microsoft YaHei",sans-serif}main{max-width:1070px;margin:auto;padding:32px 20px}h1,h2,p{margin:6px 0}h1{font:700 36px/1.4 serif}h2{font-size:21px}small,summary,details,output{color:#526668;font-size:14px}small{display:block;font-weight:bold;letter-spacing:.04em}a,strong{color:#00675d}a{font:bold 16px monospace}details{overflow-wrap:anywhere;margin-top:10px}summary,button{cursor:pointer}nav,header,section{display:flex;align-items:center;gap:9px;flex-wrap:wrap}nav{background:#f5f4ef;padding:12px 0;position:sticky;top:0;z-index:1;border-bottom:1px solid #c7d3cb}button,input{font:inherit;font-size:14px;color:inherit;background:white;border:1px solid #bdccc5;border-radius:7px;padding:6px 10px}input{flex:1;min-width:175px}button[aria-pressed=true],button:hover{background:#125952;color:white}article{background:white;border:1px solid #dde0d9;border-radius:14px;margin:18px 0;padding:20px;scroll-margin-top:100px}article:target{border-color:#00675d}b{margin-left:auto;font-size:13px;padding:2px 9px;background:#ebf0ef;border-radius:6px}[data-status=疑似漏改] b{background:#ffe8cf;color:#873c0a}section{align-items:stretch;margin-top:14px}section div,aside{background:#f6f6f4;border-radius:8px;padding:13px;flex:1}aside{margin-top:10px;background:#e9f5ef}mark{background:#ffe3ac;color:inherit}aside mark{background:#b7ead5}.copy{float:right;margin:0 0 5px 7px;padding:3px 9px}aside span{display:block;clear:both}#controls{padding:12px;background:#e5ece7}#empty{padding:24px}
@media(max-width:720px){main{padding:18px 12px}section{display:block}section div+div{margin-top:7px}article{padding:13px;scroll-margin-top:185px}nav{gap:5px}input{flex-basis:100%}button{padding:5px 8px}h2{font-size:18px}}
@media print{nav,button,#controls{display:none}article{break-inside:avoid}main{padding:0}}
</style><main><small>规则校订　 /　 1 对 1　 ·　 2026.12.16</small><h1>线上卡文对照</h1>
<p>34 张资源正文有改动，另有 9 张疑似漏改、3 张建议消歧。<strong>建议卡文供校订，未写回游戏。</strong></p>
<details><summary>比对范围与标色</summary>按编号匹配项目旧档 Card.xml 和本地 .tres，共 738 个卡面。709 个有可比较正文，29 个 DQ 卡面没有对应正文。忽略空白、常见标点、FAQ 和起手数据。旧档是转录资料，差异不一定代表印刷规则改变。仅列对战相关内容，联席会议观察员只节录行动6。脚本补查聚焦时序与替代，未逐卡实机验证。<br>黄色标记旧档与资源的增删，二者相同时标出待改部分。绿色标记建议稿相对资源的新增文字。来源行号对应导出时的工程。裁定编号见规则/裁定记录.json。</details>
<details id="controls"><summary>怎样区分触发和替代？另附 5 张保留原文的对照卡</summary>先看原事件是否发生。若抓牌被替代，就没有该次抓牌。若牌先入墓再被触发封印，入墓已经发生。原子锁只延后触发处理，不能据此推断入墓被替代。下列能力由 ContinuousDirect 直接处理，本身不另入触发堆叠。CONTROLS</details>
<nav><input type="search" placeholder="编号、卡名、卡文或裁定号" aria-label="搜索卡文"><button aria-pressed="true">全部</button><button>疑似漏改</button><button>措辞建议</button><button>资源已改</button><button id="focus" aria-pressed="false">只看时序与效应</button><output aria-live="polite">46 / 46</output></nav>
<div id="empty" hidden>没有匹配的卡牌，请清空搜索或切换分组。</div>BLOCKS</main>
<script>
const q=document.querySelector('input'),cards=[...document.querySelectorAll('article')],buttons=[...document.querySelectorAll('nav button')],only=buttons.pop()
function filter(){let count=0,s=buttons.find(b=>b.ariaPressed==='true').textContent
for(let a of cards){a.hidden=(s!='全部'&&s!=a.dataset.status)||(only.ariaPressed==='true'&&a.dataset.focus!='时序与效应')||!q.value.trim().toLowerCase().split(/\\s+/).every(w=>a.textContent.toLowerCase().includes(w));if(!a.hidden)count++}
document.querySelector('output').textContent=count+' / '+cards.length;document.querySelector('#empty').hidden=!!count;scrollTo(0,0)}
buttons.forEach(b=>b.onclick=()=>{buttons.forEach(x=>x.ariaPressed=String(x===b));filter()})
only.onclick=()=>{only.ariaPressed=String(only.ariaPressed!='true');filter()};q.oninput=filter
document.querySelectorAll('.copy').forEach(b=>b.onclick=async()=>{let t=b.parentNode.querySelector('span');try{await navigator.clipboard.writeText(t.textContent);b.textContent='已复制'}catch{getSelection().selectAllChildren(t);b.textContent='已选中，请复制'}setTimeout(()=>b.textContent='复制卡文',2000)})
</script></html>"""
(out/'线上卡文对照.html').write_text(page.replace('CONTROLS',controls).replace('BLOCKS','\n'.join(blocks)),encoding='utf-8')
print(collections.Counter(r[2] for r in rows),rows[27][:5],rows[28][:5])

