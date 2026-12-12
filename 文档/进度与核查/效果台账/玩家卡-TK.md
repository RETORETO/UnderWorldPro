# 玩家卡效果台账 · TK 包

> **一行 = 一条效果**。「状态」列是唯一真相源，门禁测试 `EffectLedgerAuditTests` 会读它交叉校验。
> 本文件由 `python 工具/生成效果台账.py --write --pkg=TK` 生成；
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

- 卡：**13** 张，效果条目：**19** 条
- ➖ 非效果 0 ｜ ⬜ 未开始 0 ｜ 🟡 已接线 0 ｜ ✅ 已核查 19 ｜ ⛔ 阻塞 0
- 待拆分可疑切分：**0** 条（备注列带 `⚠待拆分`，人工修文字即可）

| # | 卡号 卡名 | 效果（卡面原文） | 状态 | 实现位置 | 单测 | 备注 |
|---|---|---|---|---|---|---|
| TK001-1 | TK001 行尸 | 迟缓（该角色横置进场） | ✅ 已核查 | TK001_xingshi.cs | `TkCqFirstBatchTests` `SCN-KWFAM-SLOW` | 复用 SlowKeywordRule；用例 TestTk_关键词卡行为 ｜2026-11-26 核查：`KeywordEffects.Slow()` 出厂即 `Scope=AreaZone`；消费点 `ZoneManager.MoveToArea` 的 `SlowKeywordRule`（进场即横置）；用例 `TestTk_关键词卡行为` 验「TK001 进场即横置」 |
| TK002-1 | TK002 黄昏界域 | [前缀] 结附于目标地区 | ✅ 已核查 | TK002_huanghunjieyu.cs | `TkCqFirstBatchTests` `SCN-TK002-DUSK-IS-AREA-SUBCATEGORY` | TargetRules=Area；数据 CategoryFlag 已修 36 ｜2026-11-26 核查：卡级 `TargetRules=[Area]`＝「结附于目标地区」（不是效果行）；结构用例 `TestTk002_结构与落点声明` |
| TK002-2 | TK002 黄昏界域 | 持续：受此结附的地区额外具有黄昏和异界类别。 | ✅ 已核查 | TK002_huanghunjieyu.cs | `TkCqFirstBatchTests` `SCN-TK002-AREA-SUBCATEGORY` | NP37-A 落地；用例 TestNp37A_授予落在结附的地区 ｜2026-11-26 核查：`Continuous`＋`Scope=AttachTarget`＋`GrantToHost=true`＋两条 `SubCategory`（黄昏/异界）⇒ 授予落在**地区实例**上；用例 `TestNp37A_授予落在结附的地区` 验命中与撤销两态 ｜**2026-11-28 补修**：生产路径（`GenerateToken{…,"结附"}`）原先直连 `MoveToAttachedZone`，类别到手但**消费者不刷新**（LC011 屏障要等下一次移动），改走统一落地单点 `ZoneManager.AttachAndRegister`；`AreaManager.ToSnapshot` 补下发实例子类别；用例 `TestTK002_生产路径_地区获黄昏且消费者即时`（含"印刷黄昏地区无 TK002 也成立"的语义对照） |
| TK003-1 | TK003 警察 | [前缀] 公开 | ✅ 已核查 | TK003_jingcha.cs | `TkCqFirstBatchTests` `SCN-KWFAM-PUBLIC` | 指示物不在手牌 ⇒ 词条无消费点（卡文如此） ｜2026-11-26 核查：`KeywordEffects.Public()` 出厂 `Scope=HandZone`。本卡是**指示物角色**、永不进手 ⇒ 该词条在本卡上**没有消费点**，能验的只有「按卡面如实声明」；已补结构断言锁 `Scope=HandZone`（写错成 AreaZone 会恒不生效） |
| TK004-1 | TK004 炼金巨像 | [前缀] 不能被附属结附 | ✅ 已核查 | TK004_lianjinjuxiang.cs | `CqTkThirdBatchTests` `SCN-TK004-TK013-ATTACH-RESTRICT` | `StaticKind.CannotBeAttached` 新增 `Param="任意"` 分档（`EffectEngine.GetCannotBeAttachedScope`）；用例 TestTk004_拦所有附属而TK013只拦装备 ｜2026-11-26 核查：`StaticKind.CannotBeAttached` ＋ `Param="任意"`（`EffectEngine.GetCannotBeAttachedScope` 分档：空/装备＝只拦装备，任意＝拦所有附属）；用例 `TestTk004_拦所有附属而TK013只拦装备` |
| TK004-2 | TK004 炼金巨像 | 持续：当你进行一次隐秘对抗时，你所展示的【炼金师学会】牌获得+1。 | ✅ 已核查 | TK004_lianjinjuxiang.cs | `CqTkThirdBatchTests` `SCN-TK004-SECRET-DUEL-BONUS` | 持续型展示加成 `SecretDuelShownBonus=1`＋`SecretDuelShownBonusFilter="组织:炼金师学会"`；用例 TestTk004_隐秘展示加成 ｜2026-11-26 核查：`SecretDuelShownBonus=1` ＋ `SecretDuelShownBonusFilter="组织:炼金师学会"`（只加本方展示、只加该组织，持续生效）；用例 `TestTk004_隐秘展示加成` |
| TK005-1 | TK005 梦魇 | [前缀] 灵体 | ✅ 已核查 | TK005_mengyan.cs | `TkCqFirstBatchTests` `SCN-KWFAM-SPIRIT` | 手写灵体授予（无工厂） ｜2026-11-26 核查：「灵体」无 `KeywordEffects` 工厂 ⇒ 必须手写 `ContinuousGrants: Keyword 灵体`（只写 CardText 等于没接线，`DamageRules.IsSpirit` 读授予）；用例 `TestTk_关键词卡行为` 验 `HasActiveKeyword("灵体")` |
| TK006-1 | TK006 仙灵斗士 | 护卫1 | ✅ 已核查 | TK006_xianlingdoushi.cs | `TkCqFirstBatchTests` `SCN-KWFAM-GUARD` | 属性通道 ｜2026-11-26 核查：`KeywordEffects.Guard(1)` 走**属性**通道（`GuardAllocationRule` 读 `GetAttribute("护卫")`，不是关键词）；用例 `TestTk_关键词卡行为` 验属性＝1 |
| TK007-1 | TK007 先手标志 | 触发，1，展示先手标志：当某次对抗发生平局时才能使用。将此次对抗的平局结果更改为己方获胜，且视作以1个能力图标的优势胜出。该能力每回合只能发动一次。 | ✅ 已核查 | CombatManager.cs + PlayerManager.cs | `EffectLedgerAuditTests` `SCN-TK007-TIE-BREAK` | R62 指定先手破平系统等效承接，不制作单卡脚本。非零平局由先手决定，确认消耗 1 费用和本回合次数，以 1 点优势获胜。取消不消费，0 比 0 与隐秘对抗不发请求。 |
| TK008-1 | TK008 邪教徒 | 行动：牺牲三个邪教徒角色：毁灭目标地区。 | ✅ 已核查 | TK008_xiejiaotu.cs | `CqTkThirdBatchTests` `SCN-TK008-SACRIFICE-THREE` | — ｜2026-11-26 核查：2026-11-26 **补做**：`CharacterActivated`＋`ActivateWindow="行动"`（卡文无「行动N」⇒ `Cost=0`）＋`SacrificeManyCost{Count=3, Detail.SubCategories=[邪教徒]}`（冒号前的「牺牲三个邪教徒角色」＝**发动代价**，入堆叠前支付、候选不足三个直接拒绝且零副作用）＋`NeedsAreaTarget`＋`DestroyArea{"目标地区"}`。**不写 `Target.Kind=Area`**：那是地区**槽位**，地区卡实例的 `CurrentZone` 不是 `AreaZone`（`TargetValidity.CheckZoneAndFace` 判 `LeftZone`）⇒ 激活会被「目标不合法」拒绝（实测踩过）。用例 SCN-TK008-SACRIFICE-THREE 覆盖：候选不足即拒｜恰好牺牲三个｜非邪教徒与敌方邪教徒不得被牺牲｜结算后才毁灭且只毁所选地区 |
| TK009-1 | TK009 钟摆祭司 | 触发：每当一个角色死亡时，在钟摆祭司上放置一个时间标志。 | ✅ 已核查 | TK009_zhongbaijisi.cs | `CqTkThirdBatchTests` `SCN-SYS01B-TK009-DEATH-TIME-MARKER` | 与 JC045 同段卡文，逐条照抄已收口实现：`OnCardDied`＋`DiedAnyCharacter`＋`Forced=false`＋身份锁；用例 TestTk009_结构与缩放口径 ｜2026-11-26 核查：`OnCardDied`＋谓词 `DiedAnyCharacter`（含敌方、不含自身死亡）＋`PlaceCounter(时间标志,自身)`，`Forced=false`（「每当…时」非强制触发）＋`RequireSourceVersionUnchanged` 身份锁；与已收口的 JC045 逐条同构 |
| TK009-2 | TK009 钟摆祭司 | 持续：在其上每有一个时间标志，钟摆祭司就获得一个额外的［黑星］。 | ✅ 已核查 | TK009_zhongbaijisi.cs | `CqTkThirdBatchTests` `SCN-SYS01B-TK009-MARKER-SCALE` | `ScaleExpr="计数:卡上标志:时间标志:自身"`，图标＋数值双通道；用例 TestTk009_标志数驱动势力值 ｜2026-11-26 核查：`ScaleExpr="计数:卡上标志:时间标志:自身"`；图标与**数值**双通道（`Icon:黑星` ＋ `Attribute:势力`），只写 Icon 会让势力值恒 0；用例 `TestTk009_标志数驱动势力值` 验 0/2/1 三态实时重算 |
| TK010-1 | TK010 触手 | 持续：本方核心角色获得+1防御力。 | ✅ 已核查 | TK010_chushou.cs | `BqCoreAreaTests` `SCN-TK010-CORE-DEFENSE-AND-LOCAL-WHITE-STRIKES` | 通过真核心调用生成指示物后，只对该席选定的核心角色加一防御，触手死亡撤销。 `codex-bq043-tk010-core-chain-v5` |
| TK010-2 | TK010 触手 | 持续：若本方核心角色位于本地区，触手获得［白刀］［白刀］。 | ✅ 已核查 | TK010_chushou.cs | `BqCoreAreaTests` `SCN-TK010-CORE-DEFENSE-AND-LOCAL-WHITE-STRIKES` | 实际触手和核心位于同地区时拥有两白刀，核心移区即撤销。 `codex-bq043-tk010-core-chain-v5` |
| TK011-1 | TK011 修格斯的核心区 | 在游戏开始时，将你选定的副名称为修格斯的核心角色放置于此区域。 核心角色上以【核心】标注的能力，当其在场或在核心区中时均有效，但需要其他卡牌来配合发动。 | ✅ 已核查 | TK011_xiugesidehexinqu.cs | `BqCoreAreaTests` `SCN-TK011-PERSISTENT-CORE-AREA-OPENING-AND-FILTERED-SNAPSHOT` | R61、R64。真实房间开局放置；更换秘社后区域保留。用实际命令验证该实例在核心区、正面争夺区、墓地的调用。 `codex-bq043-tk010-core-chain-v5` |
| TK011-2 | TK011 修格斯的核心区 | 触发：当你的核心角色离场时，你可以将其放置于此区域，然后在此区域上放置一个休整标志。 你可以从此区域打出核心角色。你需要支付其费用，并满足其忠诚需求，同时为每个此区域上的休整标志支付2【名誉点】或2。 | ✅ 已核查 | TK011_xiugesidehexinqu.cs | `BqCoreAreaTests` `SCN-TK011-CORE-RETURN-FACE-UP-VERSION-ONLY` `SCN-TK011-CORE-PLAY-REST-MIXED-PAYMENT` | R99 检查变版前正面在场。正面核心死亡、潜伏与洗回可选归位，核心区及已暗藏的核心变版不提出归位选择。实际归位加一休整。R53 的普通重打涵盖全费、全名誉、混付及取消、费用变化和效果直接置入。 `SCN-TK011-CORE-RETURN-FACE-UP-VERSION-ONLY` |
| TK011-3 | TK011 修格斯的核心区 | 触发：当你赢得一个地区时，你获得2【名誉点】。 ----- 在遊戲開始時，將你選定的副名稱為修格斯的核心角色放置於此區域。 核心角色上以【核心】標注的能力，當其在場或在核心區中時均有效，但需要其他卡牌來配合發動。 觸發：當你的核心角色離場時，你可以將其放置於此區域，然後在此區域上放置一個休整標誌。 你可以從此區域打出核心角色。你需要支付其費用，並滿足其忠誠需求，同時為每個此區域上的休整標誌支付2【名譽點】或2。 觸發：當你贏得一個地區時，你獲得2【名譽點】。 | ✅ 已核查 | TK011_xiugesidehexinqu.cs | `BqCoreAreaTests` `SCN-TK011-CORE-AREA-WIN-RENOWN-AFTER-COUNCIL-REPLACEMENT` | 实际赢取地区并按触发排序和双方让过结算两点名誉。更换秘社后仍有效，核心在区内或区外均通过，对手赢区不触发。繁体为重复卡文。 `SCN-TK011-CORE-AREA-WIN-RENOWN-AFTER-COUNCIL-REPLACEMENT` |
| TK012-1 | TK012 网站 | [前缀] 结附于目标地区 | ✅ 已核查 | TK012_wangzhan.cs | `TkCqFirstBatchTests` `SCN-BH001-WEBSITE-ENTRY-AND-SINGLE-WIT` | TargetRules=Area；数据 CategoryFlag 已修 36 ｜2026-11-26 核查：卡级 `TargetRules=[Area]`＝「结附于目标地区」，本卡**没有**效果行（卡面只有前缀）；结构用例 `TestTk002_结构与落点声明` 一并锁 TK012 |
| TK013-1 | TK013 野狼 | [前缀] 不能被装备结附 | ✅ 已核查 | TK013_yelang.cs | `TkCqFirstBatchTests` `SCN-TK004-TK013-ATTACH-RESTRICT` | 静止标记；只拦装备类附属 ｜2026-11-26 核查：`KeywordEffects.CannotBeAttached()` 出厂（`Param` 空＝只拦装备类附属）；用例 `TestTk_关键词卡行为` 验 `HasStaticFlag(CannotBeAttached)` |
