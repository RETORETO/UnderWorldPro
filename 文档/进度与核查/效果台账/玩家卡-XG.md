# 玩家卡效果台账 · XG 包

> **一行 = 一条效果**。「状态」列是唯一真相源，门禁测试 `EffectLedgerAuditTests` 会读它交叉校验。
> 本文件由 `python 工具/生成效果台账.py --write --pkg=XG` 生成；
> **重跑会保留「状态 / 单测 / 备注」三列**，只重算卡面原文、实现位置、单测归属。
> 卡面列**不要手改**（改卡文请改 `.tres`，再重跑）。

## 状态取值（只许这五个）

| 值 | 含义 | 谁能填 |
|---|---|---|
| `⬜ 未开始` | 卡面有效果，但还没有任何实现 | 脚本初值 |
| `🟡 已接线` | 有实现文件（效果已接进代码），**尚未人工核对** | 脚本初值 |
| `✅ 已核查` | 人工核对通过：卡面语义 ↔ 代码行为一致，且有用例 | **只能人工填** |
| `⛔ 阻塞` | 卡住了，必须在备注里写清缺什么原语/机制 | 人工填 |
| `➖ 非效果` | 不是效果（FAQ、构筑限制、纯分值行） | 脚本判定 |

⚠ **`🟡 已接线` ≠ 做完了**：只代表「有代码」。标 `✅ 已核查` 前必须真的比对过卡面语义。

## 本包进度

- 卡：**48** 张，效果条目：**133** 条
- ➖ 非效果 12 ｜ ⬜ 未开始 64 ｜ 🟡 已接线 27 ｜ ✅ 已核查 30 ｜ ⛔ 阻塞 0
- 待拆分可疑切分：**0** 条（备注列带 `⚠待拆分`，人工修文字即可）

| # | 卡号 卡名 | 效果（卡面原文） | 状态 | 实现位置 | 单测 | 备注 |
|---|---|---|---|---|---|---|
| XG001-1 | XG001 银钥探求者 | 触发：当你打出一张法术牌时，抓一张牌。 | ✅ 已核查 | XG001_yinyaotanqiuzhe.cs | `XgFirstBatchTests` | — ｜2026-11-26 核查：`OnCardPlayed`＋`EventCardFilter="类别:事务;子类别:法术"`＋`EventCardRelation=本方`＋谓词 `PlayedSorcery`（已登记，`EffectEngine` 的 `case "PlayedSorcery"`）→ `Draw 1`；`Forced=false` 因卡文无「强制触发」（§8.3.3） |
| XG002-1 | XG002 无瑕的索菲娅 | [前缀] 【暴露】领袖 | ✅ 已核查 | XG002_wuxiadesuofeiya.cs | `XgFirstBatchTests` | 【暴露】领袖：`Keyword=领袖` ＋ `CouncilMark(暴露,1)` ｜2026-11-26 核查：`PrereqSpec={CouncilMark, 暴露, 1}` ＋ 授予 `Keyword=LeaderRule.Keyword`（领袖由 `LeaderRule` 读运行期授予，不是卡面文本）；标志消失即失去 |
| XG002-2 | XG002 无瑕的索菲娅 | 触发：当你打出一张法术牌时，将其复制并进入堆叠，你可以为之选择新目标。 | 🟡 已接线 | XG002_wuxiadesuofeiya.cs | `XgStackAndResetTests.TestXG002_原法术被终止仍可独立复制并重选目标` | R46。复制效果独立入栈，XQ004 无法选为目标。 |
| XG002-3 | XG002 无瑕的索菲娅 | 快速行动，弃一张法术牌：无瑕的索菲娅获得屏障直到回合结束，将其横置。 | ✅ 已核查 | XG002_wuxiadesuofeiya.cs | `XgSecondBatchTests` | `ActivateWindow=快速行动` ＋ `CardCost{手牌,AsDiscard,Filter=类别:事务;子类别:法术}` ⇒ `Gain{屏障}` → `Tap{自身}`（NP55 无需新字段） ｜2026-11-26 核查：「弃一张法术牌」＝`CardCostSpec{FromZone=手牌, Count=1, Filter=类别:事务;子类别:法术, Mandatory, AsDiscard}`（走唯一弃牌出口并广播 `OnDiscard`；无法术牌⇒不能发动）；动作顺序＝先 `Gain 屏障` 再 `Tap 自身`（横置是效果不是代价）；`Duration=直到回合结束` |
| XG003-1 | XG003 阿里阿德涅的魔咒 | [前缀] 非资产 阿里阿德涅的魔咒不能被终止。 | ⬜ 未开始 | XG003_aliadeniedemozhou.cs | — | — |
| XG003-2 | XG003 阿里阿德涅的魔咒 | 行动：将目标具有魔法领域图标的角色、附属或资产置于其拥有者的牌库底。 | ⬜ 未开始 | XG003_aliadeniedemozhou.cs | — |  |
| XG004-1 | XG004 斩断因果 | [前缀] 非资产 | ⬜ 未开始 | XG004_zhanduanyinguo.cs | — | — |
| XG004-2 | XG004 斩断因果 | 快速行动：进行一次隐秘对抗。然后若你的隐秘等级高于敌方玩家，终止堆叠中的目标角色牌。（将被终止的卡牌置于其拥有者的墓地且不生效。） | ⬜ 未开始 | XG004_zhanduanyinguo.cs | — | — |
| XG005-1 | XG005 德莫斯提尼的魔法立方 | ➖ 隐秘：+2 | ➖ 非效果 | XG005_demositinidemofalifang.cs | — | — |
| XG005-2 | XG005 德莫斯提尼的魔法立方 | [前缀] 结附于本方秘社 | 🟡 已接线 | XG005_demositinidemofalifang.cs | `XgStackAndResetTests.TestXG005_检索带头衔的德莫斯提尼且排除名称相似牌` | 真实打出并结附本方秘社。 |
| XG005-3 | XG005 德莫斯提尼的魔法立方 | 进场触发：自你的牌库中寻找一张名为德莫斯提尼的角色牌，将其置于你的手中，然后洗牌。 | 🟡 已接线 | XG005_demositinidemofalifang.cs | `XgStackAndResetTests.TestXG005_检索带头衔的德莫斯提尼且排除名称相似牌` | 检索按独有卡名，名称相似不命中。 |
| XG005-4 | XG005 德莫斯提尼的魔法立方 | 持续：敌方角色重置前，其操控者必须支付1，否则该角色不重置。 | 🟡 已接线 | XG005_demositinidemofalifang.cs | `SCN-XG005-RESET-STEP-ASSETS-BEFORE-TAX / SCN-XG005-EFFECT-RESET-PAYS-AT-EXECUTION` | R44。两个重置入口，实际执行前由目标操控者支付。 |
| XG006-1 | XG006 磁欧石残片遗物 | [前缀] 非资产 结附于本方秘社 | ⬜ 未开始 | XG006_cioushicanpianyiwu.cs | — | — |
| XG006-2 | XG006 磁欧石残片遗物 | 进场触发：选择一种魔法领域。 | ⬜ 未开始 | XG006_cioushicanpianyiwu.cs | — | — |
| XG006-3 | XG006 磁欧石残片遗物 | 持续：只要磁欧石残片遗物未横置，你打出的所选魔法领域之法术牌，其所需费用减少1。 | ⬜ 未开始 | XG006_cioushicanpianyiwu.cs | — | — |
| XG007-1 | XG007 余弦切 | ➖ 隐秘：+3 | ➖ 非效果 | XG007_yuxianqie.cs | — | — |
| XG007-2 | XG007 余弦切 | [前缀] 【隐秘】时间标志1 | 🟡 已接线 | XG007_yuxianqie.cs | `SCN-XG007-CONDITIONAL-TIME-MARKER` | 仅本方秘社有隐秘时放标志。 |
| XG007-3 | XG007 余弦切 | 触发：每当本地区的一个敌方角色死亡时，抓一张牌。 | 🟡 已接线 | XG007_yuxianqie.cs | — |  |
| XG007-4 | XG007 余弦切 | 死亡触发：若余弦切死亡时其上有时间标志，你可以将它从墓地置于你的牌库顶。 | 🟡 已接线 | XG007_yuxianqie.cs | `SCN-XG007-DEATH-COUNTER-TO-DECK-TOP` | R40。先入墓再触发，死亡时有时间标志才可置顶。 |
| XG008-1 | XG008 杀意浸染 | 行动：选择目标地区，在该地区进行一次战斗对抗。若本方秘社上没有【暴露】，参与此次战斗对抗的目标本方角色获得［黑刀］直到回合结束。 | 🟡 已接线 | XG008_shayijinran.cs | `SCN-XG008-REAL-TARGET-AREA-COMBAT / SCN-XG008-LOCKED-PARTICIPANT-GRANT` | 先选地区，再选同地区本方角色。战斗完毕后才授予。 |
| XG009-1 | XG009 第四千三百二十次尝试 | 在本次隐秘对抗后，自你的牌库中寻找一张名为余弦切的牌，将你的牌库洗牌，然后将其展示并将其置于你的牌库顶。 | 🟡 已接线 | XG009_disiqiansanbaiershicichangshi.cs | `SCN-XG009-SECRET-SEARCH-AND-QUICK-ACTION` | 「隐秘：」效果，在真实隐秘对抗中展示本卡后兑现检索、洗牌、展示和置顶。 |
| XG009-2 | XG009 第四千三百二十次尝试 | 快速行动：消灭目标法师或非人类角色。 | ⬜ 未开始 | XG009_disiqiansanbaiershicichangshi.cs | — | — |
| XG010-1 | XG010 领地巡查使 | 行动，横置：自你的牌库中寻找一张名为鲜血的附属牌，将其结附在目标吸血鬼角色上，然后洗牌。 | ⬜ 未开始 | XG010_lingdixunchashi.cs | — | — |
| XG010-2 | XG010 领地巡查使 | 行动5，横置：自你的牌库中寻找一张名为初拥的附属牌，将其结附在目标人类角色上，然后洗牌。 | ⬜ 未开始 | XG010_lingdixunchashi.cs | — | — |
| XG011-1 | XG011 阴魂术士 | [前缀] 【隐秘】灵体 | ✅ 已核查 | XG011_yinhunshushi.cs | `XgFirstBatchTests` | 【隐秘】灵体：`Keyword=灵体` ＋ `CouncilMark(隐秘,1)` ｜2026-11-26 核查：`PrereqSpec={CouncilMark, 隐秘, 1}` ＋ 授予 `Keyword=灵体`（`DamageRules.IsSpirit` 读授予） |
| XG011-2 | XG011 阴魂术士 | 现身触发：若本方秘社上有【隐秘】，袭击1。若本方秘社上有【隐秘】【隐秘】，则再袭击1。若本方秘社上有【隐秘】【隐秘】【隐秘】，则再袭击1。 | ✅ 已核查 | XG011_yinhunshushi.cs | `XgFirstBatchTests` / `SCN-XG011-UNCOVER-REAL-STRIKE` | 三段条件是**三次互相独立的袭击1**（各成一条触发、各自选目标与结算），不是一条袭击3；3 个【隐秘】时最多三次 ｜2026-11-26 核查：三条独立节点，均 `KeywordEffects.Strike(1)`＋`Condition=CouncilMarkAtLeast(隐秘,N)`（N=1/2/3）⇒ 3 个【隐秘】时是**三次独立的袭击1**（不是一条袭击3，每次单独选目标） |
| XG012-1 | XG012 兽形变化 | [前缀] 结附于目标吸血鬼角色 | ⬜ 未开始 | XG012_shouxingbianhua.cs | — | — |
| XG012-2 | XG012 兽形变化 | 持续：受此结附的角色获得［白刀］［黑刀］和【隐秘】机动，且额外具有蝙蝠类别。 | ⬜ 未开始 | XG012_shouxingbianhua.cs | — | — |
| XG012-3 | XG012 兽形变化 | 行动2：将兽形变化结附到另一个吸血鬼角色上。 | ⬜ 未开始 | XG012_shouxingbianhua.cs | — |  |
| XG013-1 | XG013 玛丽·林德博格 | 触发：每当另一个本方邪教徒进场时，若本方秘社上有【隐秘】，在该角色上放置一个时间标志。 | ✅ 已核查 | XG013_malilindeboge.cs | `XgSecondBatchTests` | `EnterTriggerOther` ＋ `EventCardExcludeSelf` ＋ 条件 `CouncilMarkAtLeast(隐秘,1)` ｜2026-11-26 核查：`EnterTriggerOther`＋`EventCardFilter=子类别:邪教徒`＋`EventCardRelation=本方`＋`EventCardExcludeSelf`（「另一个」）＋`CouncilMarkAtLeast(隐秘,1)` → `PlaceCounter(时间标志,1,触发卡)`（放在**推进场的那个邪教徒**上） |
| XG013-2 | XG013 玛丽·林德博格 | 快速行动，牺牲另一个邪教徒：本回合中你正面打出的下一张【鸣钟教派】牌或具有【血】图标的牌，其所需费用减少2。 | ✅ 已核查 | XG013_malilindeboge.cs | `XgSecondBatchTests` | `PlaceCounter{时间标志,1,触发卡}`（新增 `触发卡` 主体解析：落在推进场的那个角色上） ｜2026-11-26 核查：与上一条同属一句「每当另一个本方邪教徒进场时…」的后半句，落点由 `TargetIsEventCard=true` 解析「触发卡」 |
| XG014-1 | XG014 朽灭者 | 混乱 | ⬜ 未开始 | XG014_xiumiezhe.cs | — | — |
| XG014-2 | XG014 朽灭者 | [前缀] 【隐秘】灵体 | ⬜ 未开始 | XG014_xiumiezhe.cs | — | — |
| XG014-3 | XG014 朽灭者 | 时间标志1 额外费用：每有一个已毁灭的地区，正面打出朽灭者的所需费用减少2。 | ⬜ 未开始 | XG014_xiumiezhe.cs | — |  |
| XG014-4 | XG014 朽灭者 | 触发：当你打出一张灾难牌时，在目标已毁灭地区上放置一个势力标志。 | ⬜ 未开始 | XG014_xiumiezhe.cs | — |  |
| XG015-1 | XG015 雾涌海怪 | 混乱 不能被装备结附 额外费用：每有一个已毁灭的地区，正面打出雾涌海怪的所需费用减少2。 | ⬜ 未开始 | XG015_wuyonghaiguai.cs | — | — |
| XG015-2 | XG015 雾涌海怪 | 现身触发：毁灭本地区。 | ⬜ 未开始 | XG015_wuyonghaiguai.cs | — | — |
| XG015-3 | XG015 雾涌海怪 | 持续：若位于水域地区，则雾涌海怪上的能力图标数量增加一倍。 | 🟡 已接线 | XG015_wuyonghaiguai.cs | `SCN-XG015-WATER-FINAL-LAYER-SEVEN-ICONS` | 七类图标与转换同层，创伤最后扣除。 |
| XG016-1 | XG016 计时人戴森·帕佐 | 【暴露】领袖 时间标志1 | ✅ 已核查 | XG016_jishirendaisenpazuo.cs | `XgFirstBatchTests` | 两条合并一行：【暴露】领袖（`Leader`＋`CouncilMark(暴露,1)`）＋ 时间标志1（`Marker`） ｜2026-11-26 核查：「【暴露】领袖」＝`CouncilMark(暴露,1)`＋授予 Keyword 领袖；「时间标志1」＝`KeywordEffects.Marker("时间标志",1)`（进场触发放 1 个） |
| XG016-2 | XG016 计时人戴森·帕佐 | 准备步骤触发：在目标角色或附属上放置X个时间标志，X为已毁灭的地区数量。 | ✅ 已核查 | XG016_jishirendaisenpazuo.cs | `XgSecondBatchTests` | `OnTurnStarted` ＋ `ValueExpr=计数:已毁灭地区` ＋ `PlaceCounter{时间标志,$X,目标}`（`KindAlt`＝角色或附属）；X＝0 不算发动（NP56 核查＝通道早已存在） ｜2026-11-26 核查：`OnTurnStarted`（「准备步骤」全库统一时机）＋`ValueExpr="计数:已毁灭地区"` → `PlaceCounter(时间标志,$X,目标)`；目标 `Character`＋`KindAlt=Attachment`（「角色**或**附属」只写单条会挡掉另一半） |
| XG016-3 | XG016 计时人戴森·帕佐 | 持续：在本方角色上每有一个时间标志，该本方角色就获得+1防御力。在敌方角色上每有一个时间标志，该敌方角色就获得-1防御力。 | ✅ 已核查 | XG016_jishirendaisenpazuo.cs | `XgThirdBatchTests` | `StaticKind.DefensePerMarkerBySide` 两条（`时间标志:本方:+1`／`时间标志:敌方:-1`）；`RefreshMarkerScaledDefense` 读时重算 ⇒ 标志增减当场跟随（NP57 已实施） ｜2026-11-26 核查：两条 `StaticKind.DefensePerMarkerBySide`（`时间标志:本方:+1` / `时间标志:敌方:-1`）。**`Timing=Static` 是有效的**：`RegisterPersistent` 的 Static 分支会把来源登记进 `_markerScaledDefenseCards`，再由 `RefreshMarkerScaledDefense` 全场按「每张卡自己的标志数」重算（NP57），不是静默失效 |
| XG017-1 | XG017 专家研讨会 | [前缀] 公开 | ⬜ 未开始 | XG017_zhuanjiayantaohui.cs | — | — |
| XG017-2 | XG017 专家研讨会 | [前缀] 【暴露】声望 | ⬜ 未开始 | XG017_zhuanjiayantaohui.cs | — | — |
| XG017-3 | XG017 专家研讨会 | 持续：所有其他本方声望角色获得+1防御力。 | ⬜ 未开始 | XG017_zhuanjiayantaohui.cs | — | — |
| XG017-4 | XG017 专家研讨会 | 触发：每当一个本方声望角色进场时，目标本方计划推进1。 | ⬜ 未开始 | XG017_zhuanjiayantaohui.cs | — | — |
| XG018-1 | XG018 欧米伽小姐 | [前缀] 【暴露】机动 | ✅ 已核查 | XG018_oumigaxiaojie.cs | `XgFirstBatchTests` | 【暴露】机动：只授关键字，触发由 `_triggerTemplates` 合成（别改 `Maneuver()` 那条触发条目） ｜2026-11-26 核查：`CouncilMark(暴露,1)`＋授予 `Keyword=机动`；标志消失即失去（机动窗由触发模板合成，不在卡侧另写） |
| XG018-2 | XG018 欧米伽小姐 | 持续：你可以从本方资产区中打出声望角色牌，就如同其在你手中一样。 强制 | ✅ 已核查 | XG018_oumigaxiaojie.cs | `Sys02NonHandPlayTests` | "可从资产区打出声望角色"缺扩展可打出区域的静止许可 ⇒ 工单 `NP58` ｜2026-11-26 核查：**原记 ⛔（工单 NP58）已过期**：`PlayPermissionZone="资产区"` 早有通道——`HasPlaySourcePermission` 里 `CardZone.AssetZone => "资产区"` 就是这一档；B3-2（2026-11-26）已补声明并加真卡用例 `SCN-XG018-ASSET-PLAY`（含「资产区里非声望角色不获许可」负例与来源离场撤权）。许可只覆盖资产区的声望**角色**牌，费用/忠诚照常 |
| XG018-3 | XG018 欧米伽小姐 | 触发：当你打出一张声望角色牌时，在双方秘社上各放置一个【暴露】标志。 | ✅ 已核查 | XG018_oumigaxiaojie.cs | `XgSecondBatchTests` | `OnCardPlayed` ＋ `EventCardFilter=类别:角色;关键字:声望` ＋ `Forced` ⇒ `PlaceCounter{暴露,1,双方秘社}` ｜2026-11-26 核查：卡文（`.tres`）确写「**强制触发**」⇒ `Forced=true` 合规（§8.3.3 只认卡面字面）；`PlaceCounter(暴露,1,双方秘社)`＝双方各一个，遇已有【隐秘】按 `CouncilMarks` 等量抵消 |
| XG019-1 | XG019 枪火谈判 | [前缀] 非资产 | ⬜ 未开始 | XG019_qianghuotanpan.cs | — | — |
| XG019-2 | XG019 枪火谈判 | 行动：选择目标地区，然后选择一项。若敌方秘社上有【暴露】【暴露】，则改为两项全选： ·消灭该地区上的至多两个目标暗藏者。 ·在该地区生成两个警察指示物角色。 | ⬜ 未开始 | XG019_qianghuotanpan.cs | — |  |
| XG020-1 | XG020 禁令 | ➖ 隐秘：若本方资产区中有政治家牌，+3 结附于本方秘社 非资产 进场触发：你选择一个数字。 持续：敌方玩家不能正面打出或付费翻面印刷费用为你选择之数字的牌。 | ➖ 非效果 | XG020_jinling.cs | — | — |
| XG020-2 | XG020 禁令 | [FAQ] FAQ： ◆禁令进场时，玩家可以响应打出禁令所选择费用的牌。 | ⬜ 未开始 | XG020_jinling.cs | — | — |
| XG021-1 | XG021 计划：幻影英雄 | [前缀] 结附于本方秘社 | ✅ 已核查 | XG021_jihuahuanyingyingxiong.cs | `CqPlanAdvanceNp25Tests` | NP25：`TargetRules{Kind=Council, Restrictions=Friendly}`（「**本方**秘社」；受管 `Managed` ＋ 承诺 `EXP-XG021-SECRET-PLAN` ＋ `SCN-NP25-PLAN-PREFIX-ALL` 背书） |
| XG021-2 | XG021 计划：幻影英雄 | [前缀] 【隐秘】秘密计划 | ✅ 已核查 | XG021_jihuahuanyingyingxiong.cs | `CqPlanAdvanceNp25Tests` | NP25：`SecretPlan=true` ＋ `SecretPlanNeedsCovertMark=true`；同上承诺与场景 |
| XG021-3 | XG021 计划：幻影英雄 | 可推进 | ➖ 非效果 | XG021_jihuahuanyingyingxiong.cs | — | — |
| XG021-4 | XG021 计划：幻影英雄 | 行动，牺牲计划：幻影英雄：自你的牌库中寻找一张印刷费用小于X的声望角色牌，将其放置进场，且置于地区一，然后洗牌。X等于本附属上的推进标志数量。 | ✅ 已核查 | XG021_jihuahuanyingyingxiong.cs | `CqPlanAdvanceNp25Tests` | NP25：**代价层**——`ActivateCondition="牺牲本卡"`（入堆叠前牺牲本附属；用户 2026-11-20 裁定「附属允许在代价层 Sacrifice」）；`ValueExpr="计数:卡上标志:推进标志:自身:死亡快照"`（代价先付 ⇒ 结算时本卡已在墓地，实时 `Counters` 被清空，必须读快照）；筛选 `费用<$X;关键字:声望;类别:角色`（给 `DeckSearchFilter` 补了**严格小于/大于**两个比较）；落点 `附加="地区一"`（`GetOrderedAreaUids()[0]`）；「然后洗牌」＝检索内置收尾（非「牌库顶」且无「余牌置底」⇒ 照常洗），**不另加 `Shuffle`**。用例 `SCN-XG021-4-SEARCH-RENOWN`、`SCN-NP25-PLAN-COST-IS-SACRIFICE`；门禁 `EXP-XG021-4`。FAQ「无需满足忠诚」天然成立（进场走 `MoveCardToArea`，只有打出/付费现身才校验忠诚）FAQ「无需满足忠诚」天然成立（进场走 `MoveCardToArea`，只有打出/付费现身才校验忠诚） |
| XG021-5 | XG021 计划：幻影英雄 | [FAQ] FAQ： ◆因计划： 幻影英雄的行动能力置入地区一的角色无需满足忠诚需求。 | ➖ 非效果 | XG021_jihuahuanyingyingxiong.cs | — |  |
| XG022-1 | XG022 马图塔·帕度柯妮 | 迟缓 声望 | ⬜ 未开始 | XG022_matutapadukeni.cs | — | — |
| XG022-2 | XG022 马图塔·帕度柯妮 | [前缀] 【隐秘】传闻 | ⬜ 未开始 | XG022_matutapadukeni.cs | — | — |
| XG022-3 | XG022 马图塔·帕度柯妮 | 持续：若本方秘社上有【隐秘】，马图塔·帕度柯妮失去迟缓。 | ⬜ 未开始 | XG022_matutapadukeni.cs | — | — |
| XG022-4 | XG022 马图塔·帕度柯妮 | 快速行动，横置：自你的牌库中寻找一张名为光能盾的牌，展示后置于你的手中，然后洗牌。 | ⬜ 未开始 | XG022_matutapadukeni.cs | — |  |
| XG023-1 | XG023 阿拜多斯的挽歌 | [前缀] 【暴露】非资产 | ⬜ 未开始 | XG023_abaiduosidewange.cs | — | — |
| XG023-2 | XG023 阿拜多斯的挽歌 | 快速行动：你和你墓地中的牌获得屏障直到回合结束。进行一次隐秘对抗。然后若你的隐秘等级高于敌方玩家，预测1。 | ⬜ 未开始 | XG023_abaiduosidewange.cs | — | — |
| XG024-1 | XG024 寂静的山谷 | [前缀] 结附于目标附属 | ⬜ 未开始 | XG024_jijingdeshangu.cs | — | — |
| XG024-2 | XG024 寂静的山谷 | 进场触发：若本方秘社上有【隐秘】，抓一张牌。 | ⬜ 未开始 | XG024_jijingdeshangu.cs | — | — |
| XG024-3 | XG024 寂静的山谷 | 持续：受此结附的附属，失去所有持续、触发和行动能力。 | ⬜ 未开始 | XG024_jijingdeshangu.cs | — | — |
| XG025-1 | XG025 伥鬼 | [前缀] 灵体 | ⬜ 未开始 | XG025_changgui.cs | — | — |
| XG025-2 | XG025 伥鬼 | 行动1：将相邻地区的目标敌方角色移动到本地区。该能力每回合只能发动一次。若伥鬼被封印在角色上，该能力也可发动。 | 🟡 已接线 | XG025_changgui.cs | `SCN-XG025-SEALED-SOURCE-ADJACENT-ORIGIN / SCN-XG025-TURN-INSTANCE-LIMIT` | — |
| XG025-3 | XG025 伥鬼 | 死亡触发：若本方秘社上有【隐秘】，从墓地将伥鬼封印在目标角色上。 | 🟡 已接线 | XG025_changgui.cs | `SCN-XG025-DEATH-SEALS-LOCKED-GRAVE-CARD` | R41。先入墓，无合法角色则不触发。 |
| XG026-1 | XG026 看场打手 | [前缀] 【隐秘】护卫1 | ⬜ 未开始 | XG026_kanchangdashou.cs | — | — |
| XG026-2 | XG026 看场打手 | 持续：若位于有本方势力标志的地区，看场打手获得［白星］。 | ⬜ 未开始 | XG026_kanchangdashou.cs | — | — |
| XG026-3 | XG026 看场打手 | 快速行动1，牺牲看场打手，目标本方附属获得屏障直到回合结束。 | ⬜ 未开始 | XG026_kanchangdashou.cs | — | — |
| XG027-1 | XG027 悍狼的怨灵 | [前缀] 灵体 | ⬜ 未开始 | XG027_hanlangdeyuanling.cs | — | — |
| XG027-2 | XG027 悍狼的怨灵 | 持续：你所打出的诅咒牌其所需费用减少1。 墓地 | ⬜ 未开始 | XG027_hanlangdeyuanling.cs | — | — |
| XG027-3 | XG027 悍狼的怨灵 | 触发：每当一个敌方角色死亡时，你可以支付1，然后将悍狼的怨灵以暗藏者状态从墓地放置进场，并置于该死亡角色之前所在的地区。 | ⬜ 未开始 | XG027_hanlangdeyuanling.cs | — | — |
| XG028-1 | XG028 违禁品临时收容所 | [前缀] 结附于目标地区 准备阶段 | ⬜ 未开始 | XG028_weijinpinlinshishourongsuo.cs | — | — |
| XG028-2 | XG028 违禁品临时收容所 | 触发：将你的牌库顶牌置于墓地。 | ⬜ 未开始 | XG028_weijinpinlinshishourongsuo.cs | — | — |
| XG028-3 | XG028 违禁品临时收容所 | 行动2，横置：将你墓地中的目标角色牌置于你的手中。若本方秘社上有【隐秘】，重置违禁品临时收容所。 | ⬜ 未开始 | XG028_weijinpinlinshishourongsuo.cs | — | — |
| XG029-1 | XG029 昔日阴影 | [前缀] 灵体 | ⬜ 未开始 | XG029_xiriyinying.cs | — | — |
| XG029-2 | XG029 昔日阴影 | 行动2，横置：将封印在昔日阴影上的目标牌移动并封印在另一个目标角色上。若移动的是梦魇牌，则对该目标角色造成1点创伤。 | ⬜ 未开始 | XG029_xiriyinying.cs | — | — |
| XG030-1 | XG030 乔治·帕佐，幻象大师 | 触发：当一张本方卡牌被封印在敌方角色上时，横置该角色。 | ⬜ 未开始 | XG030_qiaozhipazuohuanxiangdashi.cs | — | — |
| XG030-2 | XG030 乔治·帕佐，幻象大师 | 触发：当每回合的首次隐秘对抗结束时，将本方此次展示的牌从牌库封印在目标角色上。 | 🟡 已接线 | XG030_qiaozhipazuohuanxiangdashi.cs | `SCN-XG030-FIRST-FINISHED-DUEL-LOCKS-SHOWN-CARD` | R43。首次结束后收集，锁定回库的展示牌。 |
| XG031-1 | XG031 谜之崔米拉奎亚 | [前缀] 灵体 混乱 | ✅ 已核查 | XG031_mizhicuimilakuiya.cs | `XgFirstBatchTests` | 灵体**无条件** ＋ 混乱 ｜2026-11-26 核查：「灵体」无条件（`ContinuousPrereq=常驻`＋授予 Keyword）＋「混乱」用 `KeywordEffects.Confusion()` 工厂 |
| XG031-2 | XG031 谜之崔米拉奎亚 | [前缀] 【隐秘】撤回 | ✅ 已核查 | XG031_mizhicuimilakuiya.cs | `XgFirstBatchTests` | 【隐秘】撤回：`Withdraw` 不声明 Scope ＋ `CouncilMark(隐秘,1)` ｜2026-11-26 核查：`KeywordEffects.Withdraw()` 工厂＋`CouncilMark(隐秘,1)`（地区被赢取时回手而不是回牌库底） |
| XG031-3 | XG031 谜之崔米拉奎亚 | 额外费用：每有一个具有［黑眼］或［白眼］图标的敌方角色，打出或翻面谜之崔米拉奎亚所需的费用减少1。 | ✅ 已核查 | XG031_mizhicuimilakuiya.cs | `XgThirdBatchTests` / `SCN-XG031-ICON-DISCOUNT-PAID-BOTH-CHANNELS` | `ExtraCost{K=DynamicDiscount, DiscountExpr=计数:角色按图标:黑眼,白眼:敌方, AppliesOnCovert=true}`（NP60；`AppliesOnCovert` 是新声明位，缺省 false 保持旧卡） ｜2026-11-26 核查：`ExtraCost=DynamicDiscount`＋`DiscountExpr="计数:角色按图标:黑眼,白眼:敌方"`（`EffectValueResolver` 已登记该表达式）＋`AppliesOnCovert=true`＝卡文「打出**或翻面**」（JZ033 只写正面打出，故那条缺省 false） |
| XG031-4 | XG031 谜之崔米拉奎亚 | 行动，横置：对目标具有［黑眼］或［白眼］图标的角色造成1点创伤。 | ✅ 已核查 | XG031_mizhicuimilakuiya.cs | `XgThirdBatchTests` | `CharacterActivated` ＋ 横置本角色 ＋ 目标 `HasAbilityIcon`(Param=`黑眼,白眼`) ＋ `DealDamage{1,创伤}`（NP60：`HasAbilityIcon` 扩为通用图标） ｜2026-11-26 核查：`CharacterActivated`＋`ActivateWindow="行动"`＋`ActivateCondition="横置本角色"`；目标 `HasAbilityIcon`＋`Param="黑眼,白眼"`（并集、按**当前实际**图标）；`DealDamage{1,创伤}`＝创伤不是伤害（「防止伤害」拦不住） |
| XG032-1 | XG032 贝兰丹娜的抚触 | 持续：若本方秘社为梦魇主母，则名为贝兰丹娜的抚触的牌，构筑时在牌组中的数量没有限制。 | ➖ 非效果 | XG032_beilandannadefuchu.cs | — | 用户 2026-11-17 裁定：**构筑层**（牌组数量限制），本工程不做构筑校验 ⇒ 引擎零改动 |
| XG032-2 | XG032 贝兰丹娜的抚触 | 行动：横置目标角色。若横置的是本方梦魇角色，你可以在本方秘社上放置一个复苏标志。 | ⬜ 未开始 | XG032_beilandannadefuchu.cs | — |  |
| XG033-1 | XG033 精神折磨 | 行动：目标敌方玩家选择一个其所操控的角色，该角色受到1点创伤伤害。进行一次隐秘对抗。然后若你的隐秘等级高于敌方玩家，消灭所有其上有创伤标志的角色。 | ⬜ 未开始 | XG033_jingshenzhemo.cs | — | — |
| XG034-1 | XG034 血中孕生 | [前缀] 【暴露】非资产 | ⬜ 未开始 | XG034_xuezhongyunsheng.cs | — | — |
| XG034-2 | XG034 血中孕生 | 行动：自你牌库顶的十张牌中寻找任意数量的梦魇牌，将这些牌展示后置于你的手中，然后将其余的牌洗回牌库。 | ⬜ 未开始 | XG034_xuezhongyunsheng.cs | — |  |
| XG035-1 | XG035 痛苦的转变 | [前缀] 结附于目标本方人类角色 | ⬜ 未开始 | XG035_tongkudezhuanbian.cs | — | — |
| XG035-2 | XG035 痛苦的转变 | 触发：当受此结附的角色死亡时，若本方秘社上有【隐秘】，你可以从本方牌库中寻找一张非人类角色牌，将其放置进场并位于本地区，然后洗牌。 | ⬜ 未开始 | XG035_tongkudezhuanbian.cs | — | — |
| XG035-3 | XG035 痛苦的转变 | [FAQ] FAQ： ◆因痛苦的转变的触发能力放置进场的角色无需满足其忠诚要求。 | ➖ 非效果 | XG035_tongkudezhuanbian.cs | — | — |
| XG036-1 | XG036 保留地猎人 | ➖ 隐秘：+1 | ➖ 非效果 | XG036_baoliudilieren.cs | — | — |
| XG036-2 | XG036 保留地猎人 | [前缀] 公开 | ✅ 已核查 | XG036_baoliudilieren.cs | `XgFirstBatchTests` | 公开 ＋ 非资产 ＋［黑眼］（`PrereqSpec.AnyOf`：荒野/山脉/已毁灭，三取一） ｜2026-11-26 核查：公开＋非资产两个工厂；「荒野/山脉/已毁灭」用 `ContinuousPrereqSpec.AnyOf` **一条**效果（三选一给**一个**［黑眼］，同时满足也不叠加）；授予 `Icon:黑眼`＋`Attribute:调查` 双通道 |
| XG036-3 | XG036 保留地猎人 | [前缀] 非资产 | 🟡 已接线 | XG036_baoliudilieren.cs | `SCN-XG-NONASSET-REAL-HAND-GATE` |  |
| XG036-4 | XG036 保留地猎人 | 持续：若位于荒野、山脉或已毁灭的地区，则保留地猎人获得［黑眼］。 | 🟡 已接线 | XG036_baoliudilieren.cs | `SCN-XG036-LIVE-AREA-PREREQ` |  |
| XG037-1 | XG037 玫之米歇尔 | ➖ 隐秘：+3 | ➖ 非效果 | XG037_meizhimixieer.cs | — | — |
| XG037-2 | XG037 玫之米歇尔 | [前缀] 非资产 唯一 | ⬜ 未开始 | XG037_meizhimixieer.cs | — |  |
| XG038-1 | XG038 缅因猫“高兴” | ➖ 隐秘：+2 | ➖ 非效果 | XG038_mianyinmaogaoxing.cs | — | — |
| XG038-2 | XG038 缅因猫“高兴” | 【隐秘】撤回 不能被装备结附 | 🟡 已接线 | XG038_mianyinmaogaoxing.cs | — |  |
| XG038-3 | XG038 缅因猫“高兴” | 进场触发：进行一次隐秘对抗。然后若你的隐秘等级高于敌方玩家，抓一张牌。 | 🟡 已接线 | XG038_mianyinmaogaoxing.cs | — |  |
| XG038-4 | XG038 缅因猫“高兴” | 持续：不能被事务牌指定为目标。 | 🟡 已接线 | XG038_mianyinmaogaoxing.cs | — |  |
| XG039-1 | XG039 驻唱歌手 | [前缀] 【隐秘】声望 | ✅ 已核查 | XG039_zhuchanggeshou.cs | `XgFirstBatchTests` | 【隐秘】声望：只授 `Keyword=声望`，触发由 `_triggerTemplates` 合成 ｜2026-11-26 核查：`CouncilMark(隐秘,1)`＋授予 Keyword 声望（既参与声望计数，也合成声望触发） |
| XG039-2 | XG039 驻唱歌手 | 持续：每个回合中你所打出或付费翻面的第一张印刷费用大于或等于6的牌，其所需费用减少2。 | ✅ 已核查 | XG039_zhuchanggeshou.cs | `XgThirdBatchTests` | `ContinuousCostMod{Amount=2, Filter=费用:>=6, CostScope=打出,现身, PerTurn=true}`；`费用:` 是 NP61 新增的印刷费用区间词项；两通道共享『第一张』计数（同一条 TimedMod 的 ConsumedTurn） ｜2026-11-26 核查：`ContinuousCostMod{Amount=2, Filter="费用:>=6", CostScope="打出,现身", PerTurn=true}`⇒ 打出与付费翻面**共用**每回合一次；只有印刷≥6 的牌消费这次机会 |
| XG040-1 | XG040 海啸 | [前缀] 结附于目标地区 进场强制 | ⬜ 未开始 | XG040_haixiao.cs | — | — |
| XG040-2 | XG040 海啸 | 触发：毁灭受此结附的地区。然后若你的隐秘等级高于敌方玩家，抓一张牌。 | ⬜ 未开始 | XG040_haixiao.cs | — | — |
| XG040-3 | XG040 海啸 | 持续：受此结附的地区额外具有水域类别。 | ⬜ 未开始 | XG040_haixiao.cs | — | — |
| XG041-1 | XG041 余时清零 | 额外费用：自本方角色或附属上移除X个时间标志。 | ⬜ 未开始 | XG041_yushiqingling.cs | — | — |
| XG041-2 | XG041 余时清零 | 行动：进行一次隐秘对抗。本次隐秘对抗中你所展示的牌获得+X。 | ⬜ 未开始 | XG041_yushiqingling.cs | — |  |
| XG042-1 | XG042 连环爆炸 | [前缀] 【暴露】非资产 | 🟡 已接线 | XG042_lianhuanbaozha.cs | `SCN-XG-EXPOSED-NONASSET-REAL-HAND-GATE` | — |
| XG042-2 | XG042 连环爆炸 | 行动：选择一项： ·消灭所有结附在秘社上的附属。 ·消灭所有结附在已毁灭的地区上的附属。 | 🟡 已接线 | XG042_lianhuanbaozha.cs | `SCN-XG042-HOST-MODES-PRODUCTION` |  |
| XG043-1 | XG043 暗夜密谋 | [前缀] 【暴露】非资产 | ✅ 已核查 | XG043_anyemimou.cs | `XgSecondBatchTests` | 【暴露】非资产：`Keyword=非资产` ＋ `CouncilMark(暴露,1)`（A11：前缀只管紧邻词条） ｜2026-11-26 核查：`KeywordEffects.NonAsset()`＋`CouncilMark(暴露,1)`；按 A11 裁定「前缀只修饰紧邻词条」⇒ 只修饰「非资产」 |
| XG043-2 | XG043 暗夜密谋 | 行动：目标玩家弃两张手牌。 | ✅ 已核查 | XG043_anyemimou.cs | `XgSecondBatchTests` | 「行动」＝常规档（A8 裁定）：`OnSorceryCast` ＋ `TargetKind.Player` ＋ `Discard{2,目标玩家,自选}`，不声明快速行动 ｜2026-11-26 核查：`OnSorceryCast`（卡文「行动：」）＋目标 `Player` → `Discard{2, 目标玩家, 自选}`（由该玩家本人选两张） |
| XG044-1 | XG044 街垒 | [前缀] 结附于目标地区 | 🟡 已接线 | XG044_jielei.cs | `SCN-XG044-AREA-ATTACHMENT-GUARD` | 真实打出结附地区。 |
| XG044-2 | XG044 街垒 | 护卫2 | 🟡 已接线 | XG044_jielei.cs | `SCN-XG044-AREA-ATTACHMENT-GUARD / SCN-XG044-COMBAT-DAMAGE-AND-LETHAL-ATTACHMENT` | 护卫留在街垒，参与真实伤害分配。 |
| XG044-3 | XG044 街垒 | 持续：街垒可视同角色般被分配战斗伤害，且会因受到致命伤害而被消灭。 | 🟡 已接线 | XG044_jielei.cs | `SCN-XG044-COMBAT-DAMAGE-AND-LETHAL-ATTACHMENT` | R45。印刷防御2，受致命伤害时消灭。 |
| XG045-1 | XG045 头版头条 | [前缀] 结附于本方秘社 | ⬜ 未开始 | XG045_toubantoutiao.cs | — | — |
| XG045-2 | XG045 头版头条 | 行动1，横置：目标角色获得或失去声望直到本回合结束。 | ⬜ 未开始 | XG045_toubantoutiao.cs | — | — |
| XG045-3 | XG045 头版头条 | 行动，横置三个本方声望角色：在敌方秘社上放置一个【暴露】标志。 | ⬜ 未开始 | XG045_toubantoutiao.cs | — | — |
| XG046-1 | XG046 星光俱乐部 | [前缀] 结附于目标地区 | 🟡 已接线 | XG046_xingguangjulebu.cs | `SCN-XG046-OWNED-POWER-AND-SEPARATE-ACTIVATORS` | 真卡打出到指定地区。 |
| XG046-2 | XG046 星光俱乐部 | 行动，弃一张演出或艺术家牌：在星光俱乐部上放置一个本方势力标志。双方玩家都能发动该能力，且每回合各只能发动一次。 强制 | 🟡 已接线 | XG046_xingguangjulebu.cs | `SCN-XG046-NETWORK-BOTH-ACTIVATORS` | 双席按实际发动者门禁、支付和次数，双方看见标志及其抵消。 |
| XG046-3 | XG046 星光俱乐部 | 触发：每当有玩家赢得隐秘对抗时，在星光俱乐部上放置一个该玩家的势力标志。 | 🟡 已接线 | XG046_xingguangjulebu.cs | `SCN-XG046-OWNED-POWER-AND-SEPARATE-ACTIVATORS` | 「强制触发」以 .tres 为准。该词在台账上一行末尾，生产脚本已正确声明强制。 |
| XG046-4 | XG046 星光俱乐部 | [FAQ] FAQ： ◆若星光俱乐部上同时有双方玩家的势力标志，则立即移除相等的数量，直到该地区只有一方玩家的势力标志。 ◆计算一张地区牌上的势力标志是否达到该地区的势力值上限时，星光俱乐部上的势力标志一起计算。 | ➖ 非效果 | XG046_xingguangjulebu.cs | — | — |
| XG047-1 | XG047 嗜睡症候群 | ➖ 隐秘：+3 | ➖ 非效果 | XG047_shishuizhenghouqun.cs | — | — |
| XG047-2 | XG047 嗜睡症候群 | [前缀] 结附于目标地区 | ⬜ 未开始 | XG047_shishuizhenghouqun.cs | — | — |
| XG047-3 | XG047 嗜睡症候群 | 持续：该地区上的所有角色和暗藏者略过重置步骤。 | 🟡 已接线 | XG047_shishuizhenghouqun.cs | — |  |
| XG048-1 | XG048 铁笼拳击赛场 | [前缀] 【隐秘】传闻 | ✅ 已核查 | XG048_tielongquanjisaichang.cs | `XgFirstBatchTests` | 【隐秘】传闻：`Keyword=传闻` ＋ `CouncilMark(隐秘,1)` ｜2026-11-26 核查：`CouncilMark(隐秘,1)`＋授予 Keyword 传闻（触发形态由 `KeywordEffects` 的触发模板合成，卡侧只声明词条） |
| XG048-2 | XG048 铁笼拳击赛场 | [前缀] 【暴露】非资产 | ✅ 已核查 | XG048_tielongquanjisaichang.cs | `XgFirstBatchTests` / `SCN-XG-EXPOSED-NONASSET-REAL-HAND-GATE` | 【暴露】非资产：`NonAsset` ＋ `CouncilMark(暴露,1)`（按 A7 倾向"前缀只修饰紧邻词条"） ｜2026-11-26 核查：`CouncilMark(暴露,1)`＋`KeywordEffects.NonAsset()`（A11：前缀只管紧邻词条） |
| XG048-3 | XG048 铁笼拳击赛场 | [前缀] 结附于本方秘社 | ✅ 已核查 | XG048_tielongquanjisaichang.cs | `XgThirdBatchTests` | `data.TargetRules=[TargetRule.Make(Council, Friendly)]`（**结附限制＝打出目标规则**，与 JC009 同款，不是效果条目）；用户 2026-11-17：附属进场触发 JC009 早已实现，原挂起理由作废 ｜2026-11-26 核查：卡级 `TargetRules=[Council(Friendly)]`＝「结附于本方秘社」（不是效果行） |
| XG048-4 | XG048 铁笼拳击赛场 | 进场触发：进行一次隐秘对抗。 | ✅ 已核查 | XG048_tielongquanjisaichang.cs | `XgThirdBatchTests` | `Timing=EnterTrigger` ＋ `ActionVerb.SecretDuel`（附属的进场触发已由 JC009 证实在广播） ｜2026-11-26 核查：`EnterTrigger` → `SecretDuel`（本卡结附秘社不占地区，对抗按常规流程比点数） |
| XG048-5 | XG048 铁笼拳击赛场 | 持续：在进行隐秘对抗时，你所展示的罪犯角色牌获得+X。X为该牌能力栏内印刷的［黑刀］和［白刀］能力图标数量之和。 | ✅ 已核查 | XG048_tielongquanjisaichang.cs | `XgThirdBatchTests` | `SecretDuelShownBonusFilter="子类别:罪犯;类别:角色"` ＋ `SecretDuelShownBonusExpr="计数:图标:黑刀,白刀:目标:印刷"`；求值对象＝被展示的牌，`印刷` 不含运行期授予（NP62） ｜2026-11-26 核查：`SecretDuelShownBonusExpr="计数:图标:黑刀,白刀:目标:印刷"`＋`Filter="子类别:罪犯;类别:角色"`：X 按**被展示那张牌自己的印刷图标数**算（运行期授予的黑刀/白刀不计入，卡文写「印刷的」） |
