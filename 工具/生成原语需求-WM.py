# -*- coding: utf-8 -*-
"""临时脚本：由 效果台账/玩家卡-WM.md 的卡号卡名 + 手工分级表 生成 原语需求-WM.md。
用完即删；分级判定由人工给出，脚本只负责组装表格与统计，避免手写 98 行出错。
"""
import io, re, sys

LEDGER = '文档/进度与核查/效果台账/玩家卡-WM.md'
OUT = '文档/进度与核查/原语需求-WM.md'

# (级别, 缺口/依据, 备注)  —— 级别：A=零新原语 B=缺1~2个小原语 C=大机制/多缺口
GRADE = {
 # ---------- A：现有 ActionVerb / 关键词 / StaticKind 组合即可 ----------
 'WM001': ('A', '—', 'OnSecretDuelEnded 时机已存在；抓弃+Predict 均为既有动词'),
 'WM002': ('A', '—', '暴露/撤回/隐秘对抗(SecretDuel) 均已实现'),
 'WM003': ('A', '—', '公开 + Search + Shuffle'),
 'WM008': ('A', '—', 'TerminateStackPlay 已存在（原语缺口台账 #11 记为缺失，已过期）'),
 'WM020': ('A', '—', '关键词 + 图标授予，A 类样板'),
 'WM021': ('A', '—', 'SecretDuelShownBonus（台账 #2b 已实现）'),
 'WM026': ('A', '—', '卡牌转变已落地 c0b6a0c7'),
 'WM028': ('A', '—', '先手标志谓词 + SecretDuel'),
 'WM030': ('A', '—', '已毁灭地区判定随 e6e15819 落地；需确认 AreaIsDestroyed 谓词可直读'),
 'WM032': ('A', '—', '原台账记“阻塞于 #5”，#5 已落地 ⇒ 可解除阻塞并回填 SecretValueConditional'),
 'WM035': ('A', '—', '类别授予 + OnCardDied'),
 'WM039': ('A', '—', 'RemoveToken + Gain 图标 + 每回合一次'),
 'WM040': ('A', '—', 'Curb + RemoveTrauma + RemoveToken'),
 'WM041': ('A', '—', 'Aura 声望 / Lose 声望 + PlaceCounter'),
 'WM048': ('A', '—', '转变'),
 'WM049': ('A', '—', 'MoveToZone 计分区'),
 'WM051': ('A', '—', 'Seal + X 表达式（秘社【隐秘】数+1）'),
 'WM052': ('A', '—', 'Reveal + PutToArea + Predict'),
 'WM053': ('A', '—', 'Draw 需确认是否支持“抓至 N 张”而非“抓 N 张”'),
 'WM057': ('A', '—', 'SecretDuel + Curb + Inspect'),
 'WM062': ('A', '—', 'Latent + Move'),
 'WM063': ('A', '—', 'Discard 带筛选 + Draw + Curb + PlaceCounter'),
 'WM072': ('A', '—', 'RemoveToken + PlaceToken 定量'),
 'WM078': ('A', '—', 'CannotBeAttached + Move + 每回合一次'),
 'WM083': ('A', '—', 'SecretDuel 单动词'),
 'WM088': ('A', '—', 'Draw + PlaceCounter/RemoveToken'),
 'WM090': ('A', '—', 'Inspect + Predict 三选一'),
 'WM091': ('A', '—', 'MoveAllCounters 已存在（台账 #18c 记为缺失，已过期）'),
 'WM097': ('A', '—', 'PlaceCounter + MoveAllCounters'),

 # ---------- B：缺 1~2 个小原语 ----------
 'WM004': ('B', '闪烁合成', '与 JZ 缺口③ 同一口径问题：组合 Latent+Uncover 会多触发一次进场/现身'),
 'WM005': ('B', '隐秘对抗后通道', '若 OnSecretDuelEnded 的消费点确认可用 ⇒ 可降为 A'),
 'WM006': ('B', '按类别计数 +X', 'X=其他互联网/媒体/工程师数量之和；另有传闻'),
 'WM007': ('B', '隐秘对抗后通道', '同 WM005'),
 'WM009': ('B', '群体带筛选消灭', '“消灭所有附属”需 Destroy 支持集合筛选'),
 'WM011': ('B', '迟缓', '与 JZ 缺口⑥ 同族，JZ 落地后直接复用'),
 'WM012': ('B', '传闻', '需确认传闻是纯索引还是需 OnDiscard 触点'),
 'WM014': ('B', '战斗伤害替代', '“可不造成战斗伤害改为消灭”＝替代式改写 + 对抗奖励改写'),
 'WM015': ('B', '持续型图标替换', 'ReplaceIcon 动词已有，需持续声明形态'),
 'WM016': ('B', '传闻 + 秘社标志移除', 'RemoveToken 需支持秘社落点“至多 N 个”'),
 'WM017': ('B', '传闻 + 图标计数伤害', 'X=黑刀+白刀图标数量，需按图标计数的取值表达式'),
 'WM019': ('B', '图标数量比较谓词', '“本方图标数 > 敌方”作触发条件'),
 'WM022': ('B', '每回合首次标记', '“每回合首次赢得隐秘对抗”需一次性去重标记'),
 'WM023': ('B', '迟缓', '同 WM011'),
 'WM024': ('B', '按标志数减费', '费用减免族（JZ 缺口⑧）'),
 'WM025': ('B', '按标志数减费 + 多地放置', 'X=本方秘社【隐秘】数；PlaceToken 需支持“每个满足条件的地区”'),
 'WM027': ('B', '牌库顶 N 张检索 + 封印至秘社', 'Search 需支持“只看牌库顶 N 张”与封印去向'),
 'WM029': ('B', '条件持续授予', '有指示物/有封印 ⇒ 获得关键词，需持续型条件光环'),
 'WM031': ('B', 'OnMarkerPlaced 触点', 'EffectTiming 已定义但触点标注【待接】'),
 'WM033': ('B', '传闻', '同 WM012'),
 'WM034': ('B', '群体消灭 + 移除标志作代价', 'RemoveCounter 已实现，组合即可；主要待迟缓无关'),
 'WM036': ('B', '隐秘对抗后通道', '同 WM005'),
 'WM037': ('B', '隐秘对抗后通道 + 场上标志计数条件', '同 WM005'),
 'WM038': ('B', '下一张 −N 持续折扣', '费用减免族（JZ 缺口⑧）“下一张鸣钟教派牌 −2”'),
 'WM042': ('B', '传闻 + 全体秘社标志增减', '“所有秘社各放/各移除一个”需跨玩家落点'),
 'WM043': ('B', '隐秘对抗后通道', '同 WM005'),
 'WM044': ('B', '迟缓 + Inspect', '“所有暗藏者获得迟缓”为全局授予'),
 'WM050': ('B', '传闻 + 动态图标', '双方秘社每个【暴露】⇒ +黑刀黑刀 +1 防'),
 'WM054': ('B', '弃手牌保护 StaticKind', '“敌方不能使你从手上弃牌”需新静默标记'),
 'WM055': ('B', '替代式改写（结算后封印）', '“法术结算后封印而非置墓地”'),
 'WM056': ('B', '地区间势力标志移动', 'RemoveToken+PlaceToken 组合可能不足（需指定“相邻地区的一个”）'),
 'WM058': ('B', '替代式改写 + 移除敌方标志', '“额外支付 1 否则终止”'),
 'WM059': ('B', '进入地区触发', '“进入一个地区时”需 EnterTrigger 区分换区与进场'),
 'WM060': ('B', '按类别计数 +X', 'X=本地区其他本方罪犯数'),
 'WM061': ('B', '隐秘对抗后通道 + 每位玩家 Mill', 'MillTopToGraveyard 已有，缺“每位玩家”'),
 'WM064': ('B', '暗藏者正面类别判定', '“若其正面是罪犯类别则令其现身”需读背面模板'),
 'WM066': ('B', '生成梦魇角色指示物 + 传闻', 'GenerateToken 需对应 TK 模板（与 JZ 未分类项同源）'),
 'WM068': ('B', 'OnSealed 触点 + 次数上限', '“每回合至多三次”需计数去重'),
 'WM069': ('B', '文本框置空', '“印刷文本框视作空白”需新 StaticKind'),
 'WM070': ('B', '图标转移', '失去全部黑星白星 + 自身获得，需图标批量搬移'),
 'WM073': ('B', '传闻 + 群体动态伤害', 'X=该角色黑眼+白眼数+1'),
 'WM074': ('B', '迟缓', '同 WM011'),
 'WM075': ('B', '传闻', '同 WM012'),
 'WM076': ('B', '操控权转移（给对手）', 'GainControl 已有，需支持“交给对手玩家”且不设期限'),
 'WM079': ('B', '势力对抗参与条件', '“若任一地区上有该角色，则参与该地区势力对抗”'),
 'WM080': ('B', '迟缓', '同 WM011'),
 'WM081': ('B', '从墓地放置进场 + 动态 X', 'PlaceHandCardToArea 同族，来源需扩展到墓地'),
 'WM084': ('B', '多选多项', 'EachPlayerPick 目前是“挑一张”，此处是“选一项或多项”'),
 'WM085': ('B', '牺牲 N 个角色作额外费用', 'ExtraCostKind 需支持多目标牺牲'),
 'WM086': ('B', '从资产区打出 + 墓地结附', '“从资产区打出”为替代式改写'),
 'WM089': ('B', '传闻 + 不能正面打出', '“不能正面打出”关键词'),
 'WM093': ('B', '秘密派遣费用修正', '已有同族 StaticKind（XQ025 探头的“+N”），需“−1”与双条件'),
 'WM094': ('B', '现身拦截替代式', '“除非支付否则终止之”＝现身窗口的替代式改写'),
 'WM095': ('B', '群体授予传闻', '“所有梦境/梦魇/幽灵牌获得传闻”'),
 'WM096': ('B', '不能参与三种对抗', 'AbilityLockInArea 已有，缺“不能参与对抗”静默标记'),

 # ---------- C：大机制 / 多缺口 ----------
 'WM010': ('C', '计划推进机制', '秘密计划 / 可推进 / 推进 N 的整套机制不存在（Script/ 零命中）'),
 'WM013': ('C', '副名筛选 + 持续折扣', '副名（JZ 缺口⑤）＋费用减免族（JZ 缺口⑧）双缺'),
 'WM018': ('C', '墓地封锁', '“墓地中的牌不能成为目标/不能发动”为全新静默规则'),
 'WM045': ('C', '计划推进机制', '同 WM010；另有“洗混同地区多个暗藏者”（ShuffleCovert 已有）'),
 'WM046': ('C', '计划推进机制', '同 WM010'),
 'WM047': ('C', '计划推进机制', '同 WM010'),
 'WM065': ('C', '调查对抗结果反转', '“改为由图标较少一方获胜”需改对抗结算口径'),
 'WM067': ('C', '能力框置空', '“双方卡牌上的隐秘能力框视作空白”为全局静默规则'),
 'WM071': ('C', '转生（新关键词）', '进入墓地或被封印 ⇒ 洗入牌库；另需检索多去向三选一'),
 'WM077': ('C', '计划推进机制', '“目标计划推进 2”需推进动作动词'),
 'WM082': ('C', '群体禁止获得关键词', '“所有角色失去屏障且不能获得屏障”'),
 'WM087': ('C', '延迟回场登记', '回合结束时把本回合死亡的角色从墓地移回地区'),
 'WM092': ('C', '计划推进机制', '同 WM010；推进标志数量作 X'),
 'WM098': ('C', '传闻拦截 + 封印', '替换敌方传闻能力为封印，依赖传闻语义先定'),
}

HEAD = '''# WM 包（世界边缘）原语需求与推进台账

> **用法**：开工前查这里，知道「这张卡卡在哪个机制上」；补完机制在「状态」里改 ✅ 并写清落点。
> 卡面语义 ↔ 实现的逐条核查在 `效果台账/玩家卡-WM.md`；本文件只记**机制级**需求。
>
> **判定日期**：2026-11-09　**基线提交**：`d70c1af8`
> **判定方法**：逐卡比对 `Script/` 实测原语面（`ActionVerb` 61 个 / `KeywordEffects` 20 个工厂 /
> `StaticKind` / `EffectTiming`），**不采信**《原语缺口台账》的存量结论 ——
> 该表已有 5 处与代码不符（见 §五），照抄会把能做的卡判成阻塞。
>
> ⚠ 本表是**机制级初判**，不是逐条核查结果。真正落地前仍须在 `效果台账/玩家卡-WM.md` 里对卡文。

---

## 一、总览

| 级别 | 卡数 | 含义 | 能否与 JZ 并行 |
|---|---|---|---|
| **A** | **29** | 零新原语，现有动词/关键词/静默标记组合即可 | ✅ 完全可并行，不碰任何引擎文件 |
| **B** | **55** | 缺 1~2 个**小**原语（多为新增字段/枚举值/谓词） | ⚠ 其中 13 张依赖 JZ 已排期的缺口，等远程落地后直接复用 |
| **C** | **14** | 大机制，或 2 个以上缺口叠加 | ❌ 必须单独立项，与 JZ 串行 |

合计 **98 张**，与 `效果台账/玩家卡-WM.md` 的卡数一致。

**结论**：A 类 29 张足够撑起 2~3 个批次，完全可以先把 WM 的产出跑起来，同时不占用 JZ 正在改的引擎文件。

---

## 二、A 类（29 张）：零新原语

按 JZ 批 A 的成功模式直接做：新建 `Cards/Effects/PlayerCards/WM/` 目录 + `WMEffects.cs`，
`AllEffects.cs` 加一行。**不动 `EffectEngine.cs` / `Enums.cs` / `EffectData.cs`。**

| 卡号 | 卡名 | 主要用到的既有原语 | 备注 |
|---|---|---|---|
'''

TAIL = '''
---

## 三、B 类（55 张）：缺 1~2 个小原语

按缺口族聚类，同族的卡应**一起补原语、一起做卡**，不要一张张拆。

| 卡号 | 卡名 | 缺什么 | 备注 |
|---|---|---|---|---|---|
@@BROWS@@

---

## 四、C 类（14 张）：大机制

**必须单独立项**，不要混进任何卡批次 —— 混进来会让“这批卡对不对”无法单独回归。

| 卡号 | 卡名 | 大机制 / 缺口 | 备注 |
|---|---|---|---|---|---|
@@CROWS@@

---

## 五、实测与《原语缺口台账》不一致的 5 处

判定时逐条实测代码，下面这些**台账记错了**（或已过期），照抄会误判：

| 台账原记 | 实测结论 | 证据 |
|---|---|---|
| #11 终止/反制「ActionVerb 无对应动词」 | ✅ **已有** `ActionVerb.TerminateStackPlay` | `Script/Data/Effects/EffectAction.cs` |
| #18c 卡上标志整组移动「⬜ 未实现」 | ✅ **已有** `ActionVerb.MoveAllCounters` ＋ `CopyCounter` | 同上 |
| #5 毁灭（地区）「⬜ 未实现 / P1」 | ✅ **已落地**（地区毁灭标志） | `e6e15819 feat(destroy)`，`AreaManager.cs` +112 行 |
| #16 秘社转变「⬜ 未实现 / P3」 | ✅ **已落地**（同一张卡换面） | `c0b6a0c7 feat(transform)`，8 文件 +314 行 |
| #26 闪烁「已有机制 ✅ 不改，可组合」 | ⚠ **口径冲突**：`原语需求-JZ.md` 缺口③ 说必须合成一次结算 | 见下 |

**闪烁必须先在两边统一口径**：`原语缺口台账.md` #26 判"Latent → Uncover 串联即可，只对角色生效"，
而 `原语需求-JZ.md` 缺口③ 明确写"两步组合会让中间那帧触发两次进场/现身时机，需要合成一次结算"。
WM004 要走闪烁 —— **这个分歧不解决，WM 做出来就是返工**。

---

## 六、缺口按「一次能解锁多少张」排序

| 缺口 | WM 影响 | JZ 是否已排期 | 建议归属 |
|---|---|---|---|
| **传闻**（关键词语义） | **13 张** | ❌ JZ 无此缺口 | **需先定性**：纯索引？还是要接 `EffectTiming.OnDiscard`。这条决定 B 类 13 张的走向 |
| **计划 / 推进**（秘密计划机制） | **6 张** | ❌ JZ 无 | WM 单独立项（C 类），是 WM 唯一的大机制 |
| **图标计数 / 比较** | **8 张** | ❌ JZ 无 | WM 自补（取值表达式族） |
| **隐秘对抗后通道** | **6 张** | ❌ JZ 无 | 先验证 `OnSecretDuelEnded` 消费点，很可能零成本 |
| **迟缓** | **5 张** | ✅ **JZ 缺口⑥** | **等 JZ**，做完直接复用 |
| **费用减免族**（下一张 −N / 按标志数 −N） | **4 张** | ✅ **JZ 缺口⑧** | **等 JZ**，做完直接复用 |
| **替代式改写** | **4 张** | ❌ JZ 无 | WM 自补 |
| **文本框 / 能力框置空** | **2 张** | ❌ JZ 无 | WM 自补 |
| **副名筛选** | **1 张** | ✅ **JZ 缺口⑤** | 等 JZ |
| **闪烁** | **1 张** | ✅ **JZ 缺口③** | 等 JZ，且**先统一口径** |

> 「WM 影响」按本表备注列手工归类，一张卡可能落进多个族，各列不可相加。

---

## 七、与 JZ 的协同（本次评估最重要的结论）

**JZ 的缺口 ③⑤⑥⑧ 全部是 WM 也需要的**。这不是两组互不相干的活，而是：

| JZ 缺口 | WM 受益卡 | 收益 |
|---|---|---|
| ⑥ 迟缓 | WM011 / WM023 / WM044 / WM074 / WM080 | **5 张** |
| ⑧ 费用减免族 | WM024 / WM025 / WM038 / WM093 | **4 张** |
| ⑤ 副名 | WM013 | 1 张（同时还需 ⑧） |
| ③ 闪烁 | WM004 | 1 张 |

**⇒ JZ 把这 4 个缺口做完，WM 直接解锁 11 张，且这 11 张不需要 WM 侧碰任何引擎文件。**

反过来，JZ **没有** WM 最痛的三个缺口：传闻（13 张）、计划推进（6 张）、图标计数（8 张）。
所以两边不存在"抢同一块原语"的硬冲突 —— 冲突只发生在 `EffectEngine.cs` 这种**共用的落地文件**上。

---

## 八、建议排批

| 批次 | 内容 | 前置 | 是否碰引擎文件 |
|---|---|---|---|
| **W-1** | A 类前 10 张（建议 WM039/040/041/057/063/083/088/090 等秘社标志族 + WM062/072） | 无 | ❌ 不碰 |
| **W-2** | A 类剩余 19 张（含 WM026/048 转变、WM091/097 标志搬移、WM030/032 已毁灭地区） | 无 | ❌ 不碰 |
| **W-3** | B 类中**不依赖 JZ** 的部分（传闻定性后） | 传闻定性 | ⚠ 可能碰 `KeywordEffects.cs` |
| **W-4** | B 类中依赖 JZ ⑥⑧ 的 9 张 | JZ 推送 + rebase | ❌ 不碰（只消费） |
| **C** | 计划推进机制（6 张）＋ 其余大机制 | 单独立项 | ⚠ 需碰 `EffectEngine.cs` |

W-1 / W-2 与 JZ **完全无文件交集**（除 `AllEffects.cs` + `TestsRunner.cs` 各一行）。

---

## 九、待确认项（开工前必须问清）

1. **传闻**到底是"关键词装载 + 索引"，还是有行为语义（弃置时触发）？决定 13 张卡的走向。
2. **闪烁**口径：组合 vs 合成一次结算 —— 与 JZ 缺口③ 必须统一（见 §五）。
3. `EffectTiming.OnSecretDuelEnded` 的消费点是否真的可用（`原语缺口台账` #1 标注"事件已接总线"，但未验证"卡脚本能否挂上去"）。
4. `Draw` 是否支持"抓至 N 张"（WM053），而非"抓 N 张"。
5. `AreaIsDestroyed` 谓词是否已可被卡脚本直接读（WM030/032 依赖）。

---

*本文件由人工分级 + 脚本组装生成（`_gen_wm_primitives.py`），98 张卡全覆盖、无重复。*
'''

# A 类“用到的既有原语”（列展示用）
A_PRIM = {
 'WM001': 'SecretDuel + Predict + Draw + Discard',
 'WM002': '暴露/撤回 + SecretDuel',
 'WM003': 'Public + Search + Shuffle',
 'WM008': 'TerminateStackPlay',
 'WM020': '关键词授予 + Gain 图标',
 'WM021': 'SecretDuelShownBonus',
 'WM026': '转变（Transform）',
 'WM028': '先手标志谓词 + SecretDuel',
 'WM030': '已毁灭地区判定 + Gain 图标（Aura）',
 'WM032': '已毁灭地区判定 + PlaceToken',
 'WM035': '类别授予 + OnCardDied',
 'WM039': 'RemoveToken + Gain + 每回合一次',
 'WM040': 'Curb + RemoveTrauma + RemoveToken',
 'WM041': 'Aura 声望 + Lose + PlaceCounter',
 'WM048': '转变（Transform）',
 'WM049': 'MoveToZone（计分区）',
 'WM051': 'Seal + X 表达式',
 'WM052': 'Reveal + PutToArea + Predict',
 'WM053': 'Draw（需确认“抓至 N 张”）',
 'WM057': 'SecretDuel + Curb + Inspect',
 'WM062': 'Latent + Move',
 'WM063': 'Discard（带筛选）+ Draw + Curb + PlaceCounter',
 'WM072': 'RemoveToken + PlaceToken',
 'WM078': 'CannotBeAttached + Move',
 'WM083': 'SecretDuel',
 'WM088': 'Draw + PlaceCounter/RemoveToken',
 'WM090': 'Inspect + Predict',
 'WM091': 'MoveAllCounters',
 'WM097': 'PlaceCounter + MoveAllCounters',
}

def main():
    lines = io.open(LEDGER, encoding='utf-8').read().splitlines()
    cards, order = {}, []
    for ln in lines:
        m = re.match(r'^\|\s*WM\d{3}-\d+\s*\|\s*(WM\d{3})\s+([^|]+?)\s*\|', ln)
        if m:
            cid, name = m.group(1), m.group(2).strip()
            if cid not in cards:
                cards[cid] = name
                order.append(cid)

    missing = [c for c in order if c not in GRADE]
    extra = [c for c in GRADE if c not in cards]
    if missing or extra:
        print('!! 未覆盖:', missing, ' 多余:', extra)
        sys.exit(1)

    tiers = {'A': [], 'B': [], 'C': []}
    for c in order:
        tiers[GRADE[c][0]].append(c)

    # A 类表格拼在 HEAD 末尾；B/C 表格插在 TAIL 的两个空表头之后
    a_rows = '\n'.join('| %s | %s | %s | %s |' % (c, cards[c], A_PRIM.get(c, '（零新原语）'), GRADE[c][2])
                       for c in tiers['A'])
    b_rows, c_rows = [], []
    for c in tiers['B']:
        b_rows.append('| %s | %s | %s | %s |' % (c, cards[c], GRADE[c][1], GRADE[c][2]))
    for c in tiers['C']:
        c_rows.append('| %s | %s | %s | %s |' % (c, cards[c], GRADE[c][1], GRADE[c][2]))

    tail = TAIL.replace('@@BROWS@@', '\n'.join(b_rows)).replace('@@CROWS@@', '\n'.join(c_rows))

    doc = HEAD + a_rows + '\n' + tail
    # 按表头列数规范化表格分隔线
    fixed, cols = [], 4
    for ln in doc.split('\n'):
        st = ln.strip()
        if st.startswith('|---'):
            fixed.append('|' + '---|' * cols)
        else:
            if st.startswith('|'):
                cols = st.count('|') - 1
            fixed.append(ln)
    doc = '\n'.join(fixed)
    io.open(OUT, 'w', encoding='utf-8', newline='').write(doc)

    print('%s: A=%d B=%d C=%d 合计=%d  行数=%d' % (OUT, len(tiers['A']), len(tiers['B']), len(tiers['C']), len(order), doc.count('\n') + 1))
    io.open('_wm_grade_check.txt', 'w', encoding='utf-8', newline='').write(
        '\n'.join('%s\t%s\t%s\t%s' % (c, GRADE[c][0], GRADE[c][1], GRADE[c][2]) for c in order))

if __name__ == '__main__':
    main()
