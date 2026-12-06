# XQ / LC 卡文核查台账（**从卡文出发**，2026-11-09 起）

> **审查对象**：`Cards/Data/PlayerCards/{XQ,LC}/*.tres` 的 `Effects`（**卡文＝唯一权威**）
> ↔ `Cards/Effects/PlayerCards/{XQ,LC}/*.cs` 的 `EffectDataList`（**实现**）。
>
> **本文回答的问题**：这张卡的**每一个字**是否都在代码里落地，且**语义一致**。
> 「效果能发动 / 用例是绿的」**不构成本台账的通过理由**——只说明路径通了，不说明按卡文结算。
>
> **口径来源（全部为项目既有文档，不新立规矩）**
>
> | 文档 | 取用内容 |
> |---|---|
> | `制作指南/卡文落地十问.md` | 十问（主体/关键词/时机/目标/费用/强制/切段/排序/决策窗/原子锁）；§三-3 模态、§4.0 默认不筛、§4.3 限定词、§7.3「然后」 |
> | `文档/进度与核查/JC效果代码核查项.md` | 判据 ①~㉛（本次用到 ②③⑤⑪⑭⑮⑯⑲㉑㉔㉛） |
> | `制作指南/测试规范.md` | §10.3b R1~R6（每条原语至少一张卡人工过）、负例纪律、假绿判据 |
> | `制作指南/触发效果.md` | `Forced=true` 的语义（不能拖入放弃区） |
> | `文档/进度与核查/效果台账/README.md` | `✅ 已核查` 的定义（**人工比对过卡面语义 ↔ 代码行为**） |
> | `文档/进度与核查/JC效果核查台账.md` | 台账记法（只写现状、不写"曾经写错过什么"） |
>
> **结论标记**：`✅ 一致` ／ `⚠ 偏差（已修）` ／ `⏳ 偏差（待修/待裁定）` ／ `➖ 非效果`。

---

## 〇、方法与进度

**自动层（可结构化判定，已固化为门禁）**
新增 `Script/Tests/XQLCCardTextAuditTests.cs`（6 用例，已注册进 `TestsRunner`）：

| 判据 | 内容 | 对应文档 |
|---|---|---|
| ① | 卡文含"强制/必须" ⇒ 至少一条 `Forced=true` | 十问 §三-3 / 判据② |
| ② | 卡文含"可以"且无"强制/必须" ⇒ 不得 `Forced=true` | 同上 |
| ③ | 卡文两者都无 ⇒ **触发型**效果不得 `Forced=true`（触发排序窗的"放弃"是唯一出口） | 同上 |
| ④ | 卡文写"另一个/其他" ⇒ 角色目标不得 `CanTargetSelf=true` | 判据⑤-3/⑤-4 |
| ⑤ | 卡文没写"本地区/相同地区" ⇒ 不得 `IsLocalZone=true` | 十问 §4.0/§4.3 |
| ⑥ | 豁免表不得陈旧（防表腐坏） | 项目既有纪律 |

**人工层（机器判不了，逐卡读卡文 ↔ 读实现）** 分三批：

| 批次 | 范围 | 状态 |
|---|---|---|
| **B1** | XQ001–XQ026（26 张，含关键词/触发/持续/事务四类代表） | ✅ 本批完成 |
| **B2** | XQ027–XQ052（26 张） | ✅ 本批完成（§七） |
| **B3** | LC001–LC030（30 张，含秘社期 LC 机制） | ⏳ 下一批 |

**已绑定的结构摘要**：`.workbuddy/tmp/xqlc_digest2.txt`（82 张卡的「卡文 / Timing / 目标 / 持续 / 动作 / 模式」对照，可重跑 `python .workbuddy/tmp/xqlc_digest2.py`）。
⚠ 该摘要**不解析** `KeywordEffects.*()` 模板与 `Modes` 内的目标，故它只用于定位疑点，**结论一律以源码为准**（本次因此排除了十余条误报）。

---

## 一、B1 的核心结论：**模态口径被批次自创，21 张卡与卡文不符**

### 1.1 事实

项目口径（两处独立文档，且 `ModalityConsistencyAuditTests` 的基线注释复述过）：

> 《卡文落地十问》§三-3：**卡文有"强制触发"⇒ `Forced = true`；只写"触发："⇒ `Forced = false`（玩家可选入堆叠）**。
> 《触发效果》：`Forced = true`＝强制触发，玩家**不能**拖入放弃区、也不能点"放弃剩余触发"。

XQ/LC 各批测试里却写着另一句话——**「卡文没有『你可以』⇒ 强制」**（`XQCardBatchE/G/H1/H3/I/J`、`LCCardBatchA/B5/BT` 共 14 处断言），
并据此给 21 条触发写了 `Forced = true`。**后果**：这些触发在排序窗里"放弃"被禁用，玩家**无法拒绝**，而卡文并没有要求强制。

### 1.2 修正清单（`Forced = true` → `false`，共 21 条）

| # | 卡 | 卡文原句（节选） | 实现时机 | 说明 |
|---|---|---|---|---|
| 1 | XQ006 入梦的费南迪尔 | 进场触发：将目标位于相同地区且已横置的角色封印在本方秘社上 | EnterTrigger | 卡文无"强制" |
| 2 | XQ012 暴躁血仆 | 死亡触发：目标玩家弃一张手牌 | OnCardDied | 同上 |
| 3 | **XQ016 法务部律师团** | 公开 进场触发：将另一个目标本方角色翻面为暗藏者 | EnterTrigger | 同上（用户点名的卡） |
| 4 | XQ017 祭品 | 死亡触发：抓一张牌，然后弃一张手牌 | OnCardDied | 同上 |
| 5 | XQ018 计时人 | 现身触发：在目标角色或附属上放置或移除一个时间标志 | UncoverTrigger | 同上（二选一本身仍由玩家选） |
| 6 | XQ024 防暴警察 | 公开 进场触发：将所有…费用≤3 的角色翻面 | EnterTrigger | 同上 |
| 7 | XQ028 冥想者 | 进场触发：从你的牌库中寻找一张修行牌… | EnterTrigger | 同上 |
| 8 | XQ032 面壁苦修 | 触发：当你赢得一次调查对抗时，在面壁苦修上放置一个冥想标志 | OnInvestigationWon | 同上 |
| 9 | XQ036 圣甲虫的清理员 | 进场触发：将每位玩家牌库顶的四张牌置于该玩家的墓地 | EnterTrigger | 同上 |
| 10 | XQ037 夜总会看门人 | 进场触发：若…位于有本方势力标志的地区，则在该地区上放置一个本方势力标志 | EnterTrigger | 同上（"若…则…"≠"强制"） |
| 11 | XQ038 金特·易卜拉欣 | 进场触发：将目标玩家牌库顶的三张牌置于其墓地 | EnterTrigger | 同上 |
| 12 | XQ048 街头演说家 | 公开 声望 进场触发：寻找至多三张名为无知路人的牌… | EnterTrigger | 同上 |
| 13 | XQ051 凯特琳女士 | 公开 声望 进场触发：本回合中，本地区略过战斗对抗步骤 | EnterTrigger | 同上 |
| 14 | LC005 教堂执事 | （无前缀）若你的资产区具有【圣】，则在本地区的另一个目标角色上放置一个+1防御力标志 | EnterTrigger | 卡文无"强制" |
| 15 | LC006 瓦尔德修士 | 触发：当瓦尔德修士受到创伤时，抓两张牌 | OnTrauma | 同上 |
| 16 | LC007 先人魂魄 | 触发：当先人魂魄受到伤害时，对本地区的另一个目标角色造成等量的创伤 | OnDamaged | 同上 |
| 17 | LC011 荒野长老 | 触发：当你赢得荒野长老所参与的调查对抗后，略过本地区的战斗对抗步骤 | OnInvestigationWon | 同上 |
| 18 | LC016 江月 | 准备步骤触发：从牌库寻找一张法术或阴牌… | OnTurnStarted | 同上（"准备步骤触发"未写"强制"） |
| 19 | LC018 防暴构装体，九 | 死亡触发：若你的资产区具有【心心】，则对本地区的所有角色造成1点伤害 | OnCardDied | 同上 |
| 20 | LC023 安格鲁，"荆棘" | 现身触发：横置安格鲁和本地区的目标角色 | UncoverTrigger | 同上 |
| 21 | LC024 林中女巫 | 进场触发：预测2，然后抓一张牌 | EnterTrigger | 同上 |

> **保留为 `Forced = true` 的三张**（卡文确实写了"强制"）：XQ026 通缉令「强制触发」、LC004 卡德兰大王「进场强制触发」、LC015 莲月合一「进场强制触发」。
> **事务卡上的 `Forced` 未动**（XQ002/033/049/050、LC008）：`OnSorceryCast` 没有触发排序窗，`Forced` 无消费点，属无害冗余。

### 1.3 同步修正的 14 处测试断言

`XQCardBatchETests` / `GTests` / `H1Tests`(×2) / `H3Tests`(×2) / `ITests` / `JTests`、`LCCardBatchATests`(×3) / `B5Tests`(×2) / `BTests`
把「卡文没有『你可以』⇒ 强制」的断言与理由一并改成「卡文没写『强制』⇒ 可放弃（十问 §三-3）」。
**这些断言原本是"把错误口径固化"的负例**——不改就会把修复判成回归。

### 1.4 验证

| 项 | 结果 |
|---|---|
| `XQLCCardTextAuditTests`（修前） | 判据③ 命中 **21 张**（红），判据①②④⑤ 全绿 |
| `XQLCCardTextAuditTests`（修后） | **6/6 通过**（`xqlc_audit5`，引擎错误 0） |
| 全量回归 | 见 §五 |

---

## 二、B1 逐卡结论（XQ001–XQ026）

> 只列**有内容要记**的；其余为 `✅ 一致`（结构 + 关键语义均已比对）。
> "结构"＝时机/目标种类/群体/限定词/费用数字/次数/区域/`ThenDependent`；"语义"＝数值、条件、作用对象、时序。

| 卡 | 卡文要点 | 实现 | 结论 |
|---|---|---|---|
| XQ001 联会禁音使 | 未横置 ⇒ 本地区所有角色不能发动触发/行动能力 | `Continuous` + `StaticEffects{AbilityLockInArea}`（写 `Static` 会静默失效，此处正确用 `Continuous`） | ✅ |
| XQ002 轮回秘仪 | 洗自己 + 目标玩家墓地；遏制1 | 目标=玩家（不限敌我）；`ShuffleIntoDeck{自身}`+`{目标玩家墓地}`；`Curb{1,对手}`（缺省即对手） | ✅ |
| XQ003 力场束缚 | 快速行动：横置目标角色 | `OnSorceryCast` + `PlayTiming=Response` + `Tap` | ✅ |
| XQ004 抹除现实 | 终止目标堆叠卡（FAQ：不可选能力置入的卡） | `StackCard` 目标 + `TerminateStackPlay`；FAQ 约束在引擎侧 | ✅ |
| XQ005 天火的捷列娃 | 自己**或另一个**本方法师进场 ⇒ 横置目标角色，每回合一次 | `EnterTriggerOther`+`EventCardFilter{角色;法师}`+`EventCardRelation=本方`（不排除自身）；目标 `CanTargetSelf=true`（"另一个"修饰的是**触发条件**不是目标）；`MaxUsesPerTurn=1` | ✅ |
| XQ006 入梦的费南迪尔 | 防非战斗伤害（持续）+ 进场封印同地区已横置角色 | `Continuous`+`StaticKind.PreventNonCombatDamage`；`LocalZone+Tapped` 目标（自身因"未横置"天然被筛掉） | ⚠→✅ 仅模态 |
| XQ007 圣水 | 本地区具魔法领域图标角色，印刷防御力**成为1**到回合结束 | `Gain{"印刷防御力","1"}` + `Duration=直到回合结束`（引擎 `case "印刷防御力"` 是 set-to，不是 +1） | ✅ |
| XQ008 银弹爆头 | 消灭非人类角色；若是吸血鬼，**可以**放一个本方势力标志 | `NotCurrentSubCategory{人类}`+`AllAreas`；第二动作 `RequirePredicate=LastActionCardSubCategory`+`Optional=true` | ✅ |
| XQ009 临时征召 | 翻面本方暗藏者免费用；回合结束若仍在场则潜伏 | `Target=Covert`+`Friendly`；`Uncover`+`ScheduleTurnEndLatent` | ✅ |
| XQ010 邪物克星 | **当对手的卡牌或能力**令你弃掉本卡时，**可以**进场置于地区一 | `OnDiscard`+`Scope=Graveyard`+`EventCardMustBeSelf`+`Forced=false`；致因判定已补（谓词 `DiscardCausedByEnemy`） | ✅ 2026-11-09 落地（§三-1） |
| XQ011 伊丽莎白 | 进入地区时，**你可以**横置自己；**若你如此做**，消灭本地区防御≥3 的角色 | `OnMove`+`Forced=false`；`Tap{自身}` → `Destroy` 标 `ThenDependent` | ✅ |
| XQ012 暴躁血仆 | 死亡触发：目标玩家弃一张手牌 | `OnCardDied`+`Target=Player`+`Discard{1,目标玩家,自选}` | ⚠→✅ 仅模态 |
| XQ013 焚血之道 | 至多一个道途；本方吸血鬼图标黑眼/黑星/白眼/白星→黑刀 | `Static{UniquePathAtMostOne}` + `Continuous` 图标重写 | ✅ |
| XQ014 鲜血 | 结附于目标**吸血鬼**角色；+1 防御与黑刀 | `TargetRule{Character,CurrentSubCategory,吸血鬼}`（"吸血鬼"按实例当前子类别，与项目口径一致） | ✅ |
| XQ015 爱弗罗德庄园 | 人类→吸血鬼；非人类非吸血鬼→奴仆（按"拥有"） | `Continuous` 单条改写（含"拥有"口径） | ✅ |
| **XQ016** 法务部律师团 | 公开；进场触发：**另一个**目标本方角色翻面为暗藏者 | 公开词条 + `EnterTrigger`+`Character`+`Friendly`+`CanTargetSelf` 缺省 false（"另一个"）+`Latent{目标}` | ⚠→✅ 仅模态 |
| XQ017 祭品 | 死亡触发：抓一张，**然后**弃一张 | `Draw(1)` → `Discard` 标 `ThenDependent` | ⚠→✅ 仅模态 |
| XQ018 计时人 | 现身触发：放置**或**移除一个时间标志（角色或附属） | `Modes` 二选一，各带 `Target{Character+KindAlt=Attachment, CanTargetSelf=true}` | ⚠→✅ 仅模态 |
| XQ019 熵力化身 | 灵体/杀伤3；手牌行动0（场上≥4 时间标志）；不能正面打出或付费现身 | 灵体授权 + `Kill(3)` + `HandZone` 激活 + `Cost=0` + `BoardMarkerAtLeast{时间标志,4}` | ✅ |
| XQ020 灵魂通道 | 目标角色/附属上所有指示物标志 → **另一个相同玩家操控**的角色/附属 | `TargetSlots` 双槽（槽②`ReferenceOnly`+`SameControllerAsSlot=0`）+`MoveAllCounters` | ✅ |
| XQ021 臣服于命运 | 额外费用：牺牲一个角色；目标带指示物的角色/附属/**暗藏者**，放一个同类指示物 | `ExtraCost=SacrificeCharacter`（强制）；`Kind=Character`+`KindAlt=Attachment`+`IncludeCovert=true`+`HasCounter`+`CopyCounter` | ✅ |
| XQ022 州议员 | 未横置⇒双方不能打事务；快速行动1：**横置或重置**自己，**双方都能发动** | `Continuous`+`BlockPlayCategory{事务}`；`Modes{Tap/Untap}`+`Cost=1`+`ActivatableByBothSides` | ✅（此前误以为只实现了横置，实为 `Modes` 二选一） |
| XQ023 谨慎的办事员 | 快速行动2，**横置**：弹回本方资产，**然后**横置自己并置于资产区作为资产 | `Cost=2`+`ActivateCondition=横置本角色`；`Bounce`→`Tap{自身}`→`MoveToZone{资产区}` 均标 `ThenDependent` | ✅ |
| XQ024 防暴警察 | 相同地区、**印刷费用≤3** 的角色群体翻面 | `MassMode=AllInArea`+`Filter="费用<=3"`（`CostAtMost` 读**印刷费用**） | ⚠→✅ 仅模态 |
| XQ025 监控探头 | 结附目标地区；未横置⇒向该地区秘密派遣费用+1 | `Continuous`+`StaticKind.DeployCovertCostPlus`，`Scope=AttachTarget` | ✅ |
| XQ026 通缉令 | 进场说出一个角色牌名；**强制触发**：该名角色进场时牺牲本卡，**然后**消灭该角色 | `ChooseCardName`+`RememberCardName`；`EnterTriggerOther`+`EventCardNameMatchesRemembered`+`TargetIsEventCard`；`Sacrifice`→`Destroy` `ThenDependent`；`Forced=true`（卡文有"强制"） | ✅ |

---

## 三、需要单独立项的偏差（不在"模态"类里）

### 3-1 ✅ XQ010 邪物克星：致因归因已补（2026-11-09 用户裁定"原语级"）

- **卡文**：「手牌触发：当**对手的卡牌或能力**令你弃掉邪物克星时，你可以将其放置进场，且置于地区一。」
- **原状**：`OnDiscard` + `EventCardMustBeSelf`，只要**本方**因任何原因弃掉本卡就会触发（比卡文多给收益，且不报错）。
- **落地**：补**致因玩家**通道（`TriggerContext.CausePlayerId` / `CardInstance.LastDiscardCausePlayerId` /
  `TurnManager.DiscardCards(..., causePlayerId)` / `EvaluateCondition(..., causePlayerId)`），
  卡条件改判新谓词 **`DiscardCausedByEnemy`**：致因＝对手 ⇒ 触发；致因＝自己（付费弃牌）或无致因（回合结束手牌上限）⇒ 不触发。
  与既有 `DiscardByEnemy` **不是一回事**：那个看"弃牌者是不是敌方"（JC040），这个看"谁逼成了这次弃牌"。
- **负例**：`neg_xq010`（条件改回 `Always`）⇒ 3 例红（含两条新负例）。

### 3-2 ✅ XQ034 灵感：现状与卡文 FAQ 一致（2026-11-09 用户复核）

- **卡文 FAQ**：「灵感的手牌触发能力生效时，其**还位于手牌**，等结算结束后再置入墓地。」
- **勘误**：此前把 `Scope=Graveyard` 读成"触发时卡已在墓地"，**读错了**。`Scope` 判的是**结算时**所在区
  （`IsEffectActiveInZone` 优先按实时区匹配）；"触发时在手牌"由弃牌发点的 `SourceZoneAtTrigger = Hand`
  **场景快照**表达（`TriggerRegistry` 收集期读快照，不读实时区）。
- **结论**：两条通道并存 ⇒ **触发判定看手牌、结算发生在墓地**，正是 FAQ 描述的状态，**实现无需改动**；
  只订正了卡脚本里"FAQ 那句按此口径不成立"的错误注释。

### 3-3 ✅ LC005 教堂执事：改为**真标志**（2026-11-09 用户裁定"新机制"）

- **卡文**：「放置一个**+1防御力标志**。」
- **原状**：`Gain{"防御","1"}` + `Duration=永久`（7c 属性账本），结果等价但**不可互动**
  （不能被"移除标志/搬运标志"取走、卡面标志区看不到个数）。
- **落地**：`PlaceCounter{防御力标志,1,目标}` ＋ `Counters` 参与 `CurrentDefense`
  （`RebuildAttributeFields` 末尾加算，与 7c「防御」属性**分开累计**）＋ `CardManager.Add/RemoveCounter` 变动后重算。
  旧豁免（`JCEffectSelfAuditTests` 的 `LC005|verb|PlaceCounter`）随之删除——现在实现**就是** `PlaceCounter`。
- **负例**：`neg_lc005`（禁用加算）/ `neg_lc005b`（拆重算钩子）⇒ 各 2 例红。

### 3-4 ✅ XQ052 无知路人（女）／JC125 无知路人：构筑限制，不是效果

卡文「名称为无知路人的牌，构筑时数量没有限制」是**构筑规则**，由 `DeckCopyLimit` 按卡名豁免实现；
XQ052 自身卡名是「无知路人（女）」，**不在豁免内**是正确结果（卡文说的是"名称为无知路人的牌"）。
先前"卡名不匹配 ⇒ 阻塞"的疑虑**已排除**，本行应记 `➖ 非效果`。

### 3-5 ⚠ 效果台账的 `✅ 已核查` 存在虚标（**口径问题，非代码问题**）

| 账本 | 行数分布 | 问题 |
|---|---|---|
| `玩家卡-LC.md` | **✅ 63 / ➖ 3** | 本次一次查出 **9 张** LC 卡的卡文模态不符（LC005/006/007/011/016/018/023/024 等）却已标 `✅ 已核查` |
| `玩家卡-XQ.md` | 🟡 91 / ✅ 4 / ➖ 8 | 与 `效果台账/README.md` 汇总表（"XQ 96 未开始 / 0 已接线"）**不一致**，README 表已过期 |

⇒ **`✅ 已核查` 的历史填写标准偏松**（"能发动"就当通过）。本台账的口径是：**`✅` 必须能指出"卡文每个限定词落在哪个字段"**；
建议 B3 完成后按本文结论重刷 LC 的状态列，并重算 README 汇总。

---

## 四、B1 未覆盖、留到 B2/B3 的检查项（**B2/B3 后的状态**）

| 检查项 | 状态 |
|---|---|
| 逐条"效果段数 = `EffectDataList` 条数"（判据㉑-a） | ✅ **已随 B1–B3 逐卡覆盖**：每张卡的每一句都在 §二/§七/§九 的对账里，没有"漏一条/多一条"（LC015 的"一卡文两句=两条 `EffectData`"是有意拆分，理由见其类注释） |
| 决策窗是否该弹/弹得对不对（判据⑦⑧） | 🟡 部分：B2/B3 已逐卡核过"谁选、选什么"（如 XQ029 的可选目标槽、LC004 的逐位牺牲、LC010 的代价横置顺序）；**窗型/置灰呈现**仍未过关卡 |
| 费用减免与额外费用的 UI 形态（判据⑭/⑨） | 🟡 未做：`ExtraCostKind` 五类（SacrificeAsset / TapAnySubCategory / ConditionalDiscount / ...）的**客户端呈现**需要人眼看；结构侧已逐卡对上 |
| 数值 X 的求值时机（判据⑱） | ✅ 结构核对完成：XQ050 `$X=上一条动作卡:印刷费用`（`ValueAtResolve`）、LC007 `$X=事件数量`、LC030 `ScaleExpr=计数:结附附属:武器:自身`。行为侧用例分散在 `XQCardBatchH5Tests` / `LCCardBatchB5Tests` / `LCCardBatchBTests`（**是否断言"结算时求值"未逐条抽查**，结构侧已无缺口） |
| 秘社期机制（永恒/先兆/名誉点/护卫/创伤） | ✅ B3 已核：LC015 永恒/免付费免忠诚、LC014 先兆、LC029 名誉点、LC021/022/030 护卫、LC006/007/016/018/019/020 创伤 |

---

## 五、验证与变更

**变更文件**
- 卡脚本 21 个（见 §1.2；只改 `Forced` 一项）
- 测试断言 14 处（见 §1.3）
- 新增 `Script/Tests/XQLCCardTextAuditTests.cs`（6 用例）
- `Script/Tests/TestsRunner.cs`（注册新套件）

**验证记录**

| 运行 | 结果 |
|---|---|
| `xqlc_audit4`（修前，判据③） | 21 张红；套件 1/1、用例 5/6 |
| `xqlc_audit5`（修后） | **6/6 通过**，引擎错误 0，`TEST_EXIT=0` |
| `xqlc_forced_full`（全量） | 套件 287/287 · **用例 2696 通过 / 1 失败** · 引擎错误 0 —— 唯一失败＝`GuiInputSmokeTests.TestHitProbe_争夺区卡几何命中`，见下条 |
| `gui_baseline`（对照：`git stash` 收起 21 张卡改动后单跑 GUI） | 11/11 全绿 ⇒ 该红与卡逻辑无关 |
| `gui_diag1` / `gui_diag2`（加诊断 + 修断言方式） | **11/11 全绿**，`TEST_EXIT=0` |
| **`xqlc_b1b2b3_full`（终态全量）** | **套件 287/287 · 用例 2697 通过 / 0 失败 · 引擎错误 0 · `TEST_EXIT=0`**（耗时 1171503 ms） |
| `xqlc_fast`（终态快速门禁） | 22 套件 / 172 用例 / 0 失败 / 引擎错误 0 |

### 五-2 2026-11-09 四条裁定落地的验证

| 运行 | 结果 |
|---|---|
| `fix4_j --only=XQCardBatchJTests` | 22/22（含新增 2 条 XQ010 负例） |
| `fix4_f --only=XQCardBatchFTests` | 5/5（XQ033 OR 扩写用例） |
| `fix4_lca --only=LCCardBatchATests` | 25/25（含新增 LC005 标志用例） |
| `neg_xq010`（条件改回 `Always`） | **3 例红**（结构断言 + 自己弃不触发 + 致因是自己不触发） |
| `neg_xq033`（`图标:` 改回 `;` 分两段） | **2 例红**（结构 + 只有黑刀也洗回） |
| `neg_lc005`（禁掉标志加算） | **2 例红**（进场加防 / 叠加与移除） |
| `neg_lc005b`（拆掉 `AddCounter` 重算钩子） | **2 例红**（同上两条） |
| `fix4_fast2 --tier=fast` | 22 套件 / 172 用例 / 0 失败 / 引擎错误 0 |
| **`fix4_full`（全量）** | **套件 287/287 · 用例 2700 通过 / 0 失败 · 引擎错误 0 · `TEST_EXIT=0`**（1121847 ms）。用例 2697→2700：XQ010 两条负例 + LC005 标志用例 |

**本轮变更文件**

- 引擎：`TriggerContext.cs`（+`CausePlayerId`）、`CardInstance.cs`（+`DefenseMarkCounter` / `LastDiscardCausePlayerId` / 防御力标志加算）、
  `TurnManager.cs`（`DiscardCards`/`DiscardRandom` +`causePlayerId`）、`TriggerEmitPoints.cs`、`CardManager.cs`（标志变动重算钩子）、
  `EffectEngine.cs`（`EvaluateCondition` +`causePlayerId`、新谓词 `DiscardCausedByEnemy`、五处弃牌发点透传）
- 卡脚本：`XQ010`（条件）、`XQ033`（OR）、`XQ034`（仅注释订正）、`LC005`（`PlaceCounter`）
- 测试：`XQCardBatchJTests`（+2 负例）、`XQCardBatchFTests`（OR 用例扩写）、`LCCardBatchATests`（+1 用例、+2 断言）、
  `JCEffectSelfAuditTests`（删 LC005 豁免 + 谓词白名单）、`CouncilEffectAuditTests`（谓词白名单）
- 文档：`卡文句式索引.md`（3.3 属性/图标）、`原语白话手册.md`（谓词 39→40）、`原语缺口台账.md` #55、`原语需求-LC.md`

**⚠ 那次全量失败的真实原因（已定位并修好，**不是**卡逻辑）**
断言原文：`卡中心 (449.57, 690.81) 应落在地区槽位矩形内（槽位 (210,0)-(480,540) …）`。
加诊断后读到稳定态：`GlobalPos=(380.8, 592.4) Target=(380,592) 槽位Rect=(210,250)-(480,540)` ——
卡**已经**收敛到静止位，问题在**槽位矩形**：失败时读到的是 `y` 从 **0** 起算的未排版值，稳定值是 **250**。
卡中心 y≈691 正好被这条边界切成"假红"，与卡的位置毫无关系。
（`Forced=false` 只是让进场触发多进一次排序窗，把这段"槽位还没排完版"的窗口拉长了 ⇒ 暴露既有竞态。）
**修法**（`GuiInputSmokeTests.PumpUntilCardInsideSlot`）：按《测试规范》"墙钟预算型必须改目标驱动 + 卡死判定"，
不再"泵完卡就立刻读槽位"，而是每轮同时推进 服务端/启动器/竞技场/卡 UI，直到
"槽位矩形**包含**卡中心"成立、或 15 s 卡死。`PumpCardToTarget` 同时改成返回已泵帧数（失败信息里带上）。

---

## 六、下一批（B2）开工清单

1. XQ027–XQ052：按 §〇 的同一张表逐卡比对，重点 `XQ030`（本回合死亡+圣贤）、`XQ033`（黑刀**和**白刀）、`XQ035`（墓地行动的封印代价）、`XQ040`（手牌封印目标）、`XQ044`（检索后封印到目标）、`XQ049`（FAQ：移动失败则不抓牌）。
2. 补"段数"判据：把卡文按前缀词切段与 `EffectDataList` 条数对账（判据㉑-a），产出一张"多/少一条"的清单。
3. 台账状态：B2 完成后按本文口径重刷 XQ 的 `🟡→✅`，并把 `效果台账/README.md` 汇总表重算。

---

## 七、B2 逐卡结论（XQ027–XQ052，2026-11-09 完成）

判据口径同 §〇：**以卡文为准**，逐条看 模态 / 时机 / 目标（阵营·自身·地区）/ 群体 / 费用 / 次数 / 关键词装载 / 传导 / 期限。

| 卡 | 结论 | 依据（关键点） |
|---|---|---|
| XQ027 定点清除行动 | ✅ | `Covert + AllInArea + AllAreas=true` ⇒ 双方全地区，与 FAQ 一致 |
| XQ028 冥想者 | ✅（模态已修） | `Search{子类别:修行,牌库顶,展示}`；`Forced=false` |
| XQ029 阿塔科拉安魂师 | ✅ ⚠缺口 | 黑眼/声望授自身、"任一玩家墓地"不加 Friendly；**"然后你可以"的目标槽在激活流程里不可选**（引擎限制，已登记） |
| XQ030 阿瓦隆岛的迷雾 | ✅ | 光环覆盖本方全部地区（不设 `AuraLocalZoneOnly`）＋`IconSuppression{黑刀,白刀,AllyOnly}`；`ReturnDiedThisTurnToHand{圣贤}` 遍历**双方**墓地、回**拥有者**手牌 |
| XQ031 莫兰大主教 | ✅ | `AuraIncludesSelf=true`（卡文无"其他"）；`AuraFilterKeyword="声望"`；屏障走 `Keyword` 授予而非 `SetGuard` |
| XQ032 面壁苦修 | ✅（模态已修） | `OnInvestigationWon + WinnerIsSelf`；`RemoveCounter 4 → 计分区 → Draw 3` 全链 `ThenDependent` |
| XQ033 慈悲 | ✅（裁定 OR，已落地） | `"图标:黑刀,白刀"`（段内 `,`＝OR）；用例覆盖 双图标/单黑刀/单白刀/双无（§八-3） |
| XQ034 灵感 | ✅（现状与卡文一致） | FAQ「生效时仍在手牌、结算后入墓」由 `SourceZoneAtTrigger=Hand` ＋ `Scope=Graveyard` 两条通道表达（§3-2） |
| XQ035 白骨仆人 | ✅ | 代价＝`CardCostSpec{墓地,类别:角色,ExcludeSource=true,CostAction=Seal}`；`CannotBePlayedNormally` 在卡数据 |
| XQ036 圣甲虫的清理员 | ✅（模态已修） | `MillTopToGraveyard{4,每位玩家}` |
| XQ037 夜总会看门人 | ✅（模态已修） | `Condition=AreaMarkOwner{自己,1}` 判**来源所在地区**；落点缺省＝该地区 |
| XQ038 金特·易卜拉欣 | ✅（模态已修） | ①`Mill{3,目标玩家}`；②`Cost=2 + 横置本角色 + CardCost{手牌,AsDiscard}`，目标 `Graveyard+Friendly+角色` |
| XQ039 方碑徽记 | ✅ | 减费 `Gain{费用减少,1,组织:方碑序列,一次性,打出,现身}`（"正面打出或翻面"两条通道都覆盖）；②`牌库顶`落点写 `自己` |
| XQ040 催眠术表演者 | ✅ | `Draw → Seal{手牌,目标}` 顺序正确且 `ThenDependent`；`CanTargetSelf=true`（卡文无"另一个"） |
| XQ041 启迪之梦 | ✅ | `OnSealed + Scope=SealedZone + TriggerBySelf`（缺 Scope 会静默不触发）；灵体走 `Continuous+Grant`（`KeywordEffects.Spirit()` 不存在，与 XQ006 同款） |
| XQ042 幻华 | ✅（模态已修） | 撤回＋进场抓 1；`Withdraw()` 已去掉写死的 Scope |
| XQ043 具现化 | ✅ | `IconRewrites` 三对三（一条 `IconRewriteSpec` 只承载一个 `DstIcon`），受害集合＝同地区灵体**正面角色** |
| XQ044 随风入梦 | ✅ | `Search{子类别:梦境,封印}`，宿主＝本次结算 `target`；洗牌由 `Search` 统一收尾（不重复写） |
| XQ045 破颅而出 | ✅ | `PlayTiming=Response`；`Restrictions=HasSealedCards` 落在**目标候选**而非 `Condition`（否则结算时重判会被 `ElseBranch` 吞） |
| XQ046 无名尸体 | ✅ | 只有 `公开`；FAQ 的"0 防御进场即死"属既有规则，不写动作 |
| XQ047 防弹战术背心 | ✅ | `ExcludeAttachHost=true` 落实"另一个"；持续 `+1 防御` 结附宿主 |
| XQ048 街头演说家 | ✅（模态已修） | `名称:无知路人`（不是 `卡名:`，避免误捞 XQ052）；`进场`落点＝来源所在地区；`至多3` 下限 0 |
| XQ049 葬礼 | ✅ | `MoveToZone → Draw` 全链 `ThenDependent` ⇒ 落实 FAQ"移动失败则不抓牌" |
| XQ050 电磁风暴 | ✅ | `ExtraCostKind.SacrificeAsset`（无资产则不可打出）；`$X = 上一条动作卡:印刷费用`；`DestroyAllWithCostAtMost{附属,任意}` |
| XQ051 凯特琳女士 | ✅（模态已修） | `SkipAreaCombat{战斗}`，落点缺省＝进场地区（不加地区目标槽） |
| XQ052 无知路人（女） | ✅ | `.tres` 的 `UnlimitedDeckCopies=true`，无效果脚本（构筑限制不是效果） |

**B2 没发现新的"实现跑偏"**：26 张里 8 张只需模态修正（已在 §1.2 一并改完），其余实现与卡文逐句对得上，
另有 1 条新增待裁定（XQ033）和 1 条既有引擎缺口（XQ029 的可选目标槽）已完成登记。

**顺带清掉的文档债**：21 张卡里有 11 张的类注释还写着旧口径
（"`Forced = true`：卡文没有『你可以』"），与改后的 `Forced = false` 直接矛盾，
已统一改成"卡文只写『触发：』、没有『强制/必须』⇒ 可放弃（《卡文落地十问》§三-3）"。
改的是 `XQ012/016/017/024/032/036/037/051`、`LC006/007/024`。

---

## 八、四条待裁定 → **已裁定并全部落地**（2026-11-09）

四条都由用户给出明确裁定；下表是**落地内容 + 负例证据**（负例＝把新机制拆掉后用例必须红，防假绿）。

| # | 卡 | 裁定 | 落地 | 负例 |
|---|---|---|---|---|
| 1 | XQ010 邪物克星 | **补「对手造成」归因（原语级）** | ① `TriggerContext.CausePlayerId`（致因玩家，与"弃牌者"`TriggeringPlayerId` 区分）；② `CardInstance.LastDiscardCausePlayerId`（结算期无 ctx 时回落到它）；③ `TurnManager.DiscardCards/DiscardRandom(..., causePlayerId)`；④ `EffectEngine.EvaluateCondition(..., causePlayerId)` ＋ 新谓词 **`DiscardCausedByEnemy`**；⑤ 五处弃牌发点透传 `source.ControllerId`（自己付代价弃牌传"自己"⇒ 不触发）；⑥ XQ010 `Condition` 由 `Always` 改该谓词 | `neg_xq010`（条件改回 `Always`）⇒ **3 例红**：结构断言 + 新增两条负例（自己弃／致因是自己） |
| 2 | XQ034 灵感 | **触发场合在手牌、结算时在墓地；现状与此一致** | **不改实现**。订正的是注释口径：`Scope` 判的是**结算时所在区**（`IsEffectActiveInZone` 优先实时区），"触发时在手牌"由 `OnDiscard` 的 `SourceZoneAtTrigger = Hand` **快照**表达 ⇒ 卡文 FAQ 成立，原注释"FAQ 那句按此口径不成立"是误读 | 无逻辑变更（结构断言文案已同步） |
| 3 | XQ033 慈悲 | **改 OR** | `"图标:黑刀;图标:白刀"` → `"图标:黑刀,白刀"`（`DeckSearchFilter` 段内 `,` ＝ OR）；用例扩成「双图标 / 只有黑刀 / 只有白刀 都洗回，双无不动」 | `neg_xq033`（改回 `;` AND）⇒ **2 例红** |
| 4 | LC005 教堂执事 | **新机制：放置一个 +1 防御力标志，该标志提供 +1 防御（不按直接 +1 防御处理）** | ① 卡脚本 `Gain{防御,1}` → `PlaceCounter{防御力标志,1,目标}`；② `CardInstance.DefenseMarkCounter` 常量；③ `RebuildAttributeFields` 末尾按 `Counters` 里该标志数加算（**与 7c「防御」属性分开累计**，两者可叠加）；④ `CardManager.AddCounter/RemoveCounter` 在该标志变动后立即重算 ⇒ 卡面/死亡判定/承伤同步；⑤ 移除 `JCEffectSelfAuditTests` 里那条旧豁免 | `neg_lc005`（禁用加算）⇒ 2 例红；`neg_lc005b`（拆掉重算钩子）⇒ 同 2 例红 |

---

## 九、B3 逐卡结论（LC001–LC030，2026-11-09 完成）

| 卡 | 结论 | 依据（关键点） |
|---|---|---|
| LC001 西比尔 | ✅ | `StaticKind.AllowInspectOwnDeckTop` ＋ `DeckTopInspectRule` 有消费点（不是一次性 Predict） |
| LC002 程安国"黄雀" | ✅ | 四段：威名/隐匿/创伤袭击1 ＋ `EnterTriggerOther + EventCardFilter="类别:角色;费用>=5" + EventCardRelation="敌方" + EventCardSameAreaAsSelf + TriggerCovertMode=CovertOnly + UncoverRequiresLoyalty`（免付费但仍查忠诚） |
| **LC003 希妲"渡鸦"** | ⚠ **数据缺口** | 筛选 `SubCardName=="猛禽"` 写法正确，但**全库 `.tres` 无一张填了 `SubCardName`** ⇒ 候选恒空（§十-1） |
| LC004 卡德兰大王 | ✅ | 四条牺牲全 `ThenDependent` 是安全的：`SacrificeChoice` 遇"无合法候选"是**跳过**、不置失败位（`口径 A11`），不会截断后续；`Discard` 手牌为空同样是 no-op |
| LC005 教堂执事 | ✅ 时机已裁定 · 标志已落地 | 时机＝进场触发（用户 2026-11-07 拍板）；`DomainLoyaltyAtLeast{圣,1}` 写 `Condition`（收集期拦）；`IsLocalZone + CanTargetSelf=false`；"+1 防御力标志"＝`PlaceCounter{防御力标志,1,目标}`，标志参与 `CurrentDefense`（§八-4） |
| LC006 瓦尔德修士 | ✅（模态已修） | `OnTrauma` ＋ `Draw 2` |
| LC007 先人魂魄 | ✅（模态已修） | 灵体＋`Guard(1)`；`ValueExpr="事件数量"`（＝本次伤害点数）＋`DealDamage{$X,创伤}`；`IsLocalZone + CanTargetSelf=false` |
| LC008 破除 | ✅ | `ExtraCostKind.TapAnySubCategory{TapSubCategory="僧侣"}`（横置任意数量、每张减 1）；目标 `!子类别:人类;!子类别:天使`（两段 AND＝都不满足）＋`CanTargetSelf=true` |
| LC009 辟邪十字架 | ✅ | `ExtraCostKind.ConditionalDiscount{僧侣,2}`（fail-open）；`EventCardIsAttachHost`（事件卡＝**宿主**，不是本卡自己）；`SacrificeSelfOptional` ＋ `ThenDependent` 落实"若你如此做"；落点 `"死亡地"` |
| LC010 圣公会教堂 | ✅ | 光环 `AuraLocalZoneOnly + AuraFilterSubCategory="僧侣"`；代价 `CardCostSpec{场上争夺区, 僧侣, UntappedOnly, LocalZoneOnly, CostAction=Tap}`；`RemoveTrauma{目标,"1"}`（对照 LC019 的全量） |
| LC011 荒野长老 | ✅（模态已修） | `WinnerIsSelfInSameAreaWithSelfParticipating` 落实"**所参与**的调查对抗"；`PrereqSpec{AreaHasSubCategory,"黄昏"}` |
| LC012 阿瓦隆隐士 | ✅ | `IsLocalZone + Friendly + CanTargetSelf=false`，`Gain{防御,1}` 到回合结束 |
| LC013 远古先祖的回应 | ✅ | `PlayAreaSubCategory="黄昏"`；封印那一步 `Optional=true`（"你可以"）；威胁进度按 FAQ 省略（不是缺口） |
| LC014 米达伦 | ✅ | 唯一＝`IsUnique`（构筑）；屏障＋灵体；`Scope=HandZone + 窗口=准备 + MaxUsesPerTurn=1 + OmenReveal`（先兆） |
| LC015 莲月合一 | ✅（模态已修） | 永恒＝`StaticKind.Eternal`；封印两段拆两条（一张效果只一个 `TargetSpec`）；`FreeCastSpellAndShadow`；准备步骤段带 `Condition{Predicate="封印有",Param="江月"}` |
| LC016 江月 | ✅（模态已修） | `OnTurnStarted`（准备步骤）＋`Search{法术,阴→墓地}`＋`PlaceToken{势力标志,1}`，地区目标 `CanTargetSelf=true` |
| LC017 江莲 | ✅ | `Seal{墓地,自身,子类别:法术,阴}` ＋ `Predict{1}[然后]` |
| LC018 防暴构装体·九 | ✅（模态已修） | 持续 `PrereqSpec{HasAttachedSub,"武器"}`；死亡触发 `EventCardMustBeSelf` ＋ `Condition{DomainLoyaltyAtLeast,"心,2"}` ＋ 群体 `AllInArea + IsLocalZone` |
| LC019 外科医生 | ✅ | `RemoveTrauma{"目标"}`＝**全部**（缺省"全部"，与 LC010 的 `"1"` 相对） |
| LC020 心理咨询师 | ✅ | 同上，`EnterTrigger` ＋ `IsLocalZone` |
| LC021 称职的保镖 | ✅ | `Public()` ＋ `Guard(1)` |
| LC022 退役军人 | ✅ | 同上 |
| LC023 安格鲁"荆棘" | ✅（模态已修） | `UncoverTrigger`（现身触发）＋`Tap{自身}`＋`Tap{目标}`，`IsLocalZone` |
| LC024 林中女巫 | ✅（模态已修） | `Predict{2}` ＋ `Draw{1}[然后]` |
| LC025 白银匕首 | ✅ | 授予 `Icon:黑刀`＋`Attribute:战斗`（黑刀＝+1 战力）＋`Attribute:创伤` |
| LC026 莫洛托夫鸡尾酒 | ✅ | ①「牺牲本卡」＋`Tap{结附宿主}`＋`DealDamage{1,创伤}[然后]`；②墓地行动 `Scope=Graveyard`，代价 `Filter="名称:无知路人"`（精确名，非 `卡名:`），**不加** `LocalZoneOnly`（墓地无 `ZoneDetailId`） |
| LC027 狙击 | ✅ | `NonAsset()` ＋ `DealDamage{1,创伤}` |
| LC028 刑讯 | 🟡 **语义待裁定**（B2 体检 2026-11-11） | `NonAsset()` ＋目标 `Covert`；「不能被响应」用 `PlayTiming.NonResponsive`——但该枚举在 `Script/` 里**只有定义、零消费点**：读法A（本卡不能在响应窗口打出）只是**碰巧**落默认 A 档成立；读法B（对手不能响应本卡）需 `CannotBeResponded`，未落地（与 JZ ④／WM 附-4.11 同缺口） |
| LC029 组织营救 | ✅ | `Modes` 两项各有 `Target/Actions`；名誉点＝`PlaceCounter{名誉点,2,己方秘社}`（2026-11-08 用户口径：对战资源） |
| LC030 J·罗伯茨"海雕" | ✅ | `Guard(2)`；`PrereqSpec{ScaleExpr="计数:结附附属:武器:自身"}` ⇒ 按武器数缩放，0 则不授予 |

**B3 结论**：30 张里 9 张只需模态修正（已含在 §1.2 的 21 张内），0 张"实现跑偏"，
新增 1 条**数据缺口**（LC003 副名，见 §十-1）。

---

## 十、本轮新发现的"非卡脚本"问题（按性质归类）

**10-1 ⚠ 副名（`SubCardName`）全库为空 ⇒ 三张卡的效果恒无候选**
- 现象：`TargetRestriction.SubCardName` 比的是 `PlayerCardData.SubCardName`，而 `Cards/Data/PlayerCards/**/*.tres`
  里**没有任何一张**写了 `SubCardName =`（`grep -rn "SubCardName" Cards/Data/` 为空）。
- 影响：`LC003`（"副名为『猛禽』战术小组的目标角色获得机动"）、`JZ009`（检索副名猛禽）、`WM013`（减费）
  在**真实对局**里都选不到任何目标/牌。既有用例之所以绿，是因为用例**手工**给探针模板写了 `SubCardName="猛禽"`。
- 需要的数据：哪些卡属于"猛禽"战术小组（凭卡名里的鸟名推不全，可能是"副名＋战术小组"两级）。
  **这次没有臆造**：先按"数据待补"记录，等用户给出成员清单再填 `.tres`。

**10-2 ✅ 已修：测试侧竞态（`GuiInputSmokeTests` 槽位矩形未排版完）**
详见 §五。要点：卡位移与槽位排版不在同一帧完成，旧写法"泵完卡立刻读槽位" ⇒ 读到 `y=0` 的半成品矩形。
已改成目标驱动 + 15 s 卡死判定，`gui_diag2` 11/11 绿。

**10-3 ⚠ 台账 `✅ 已核查` 的口径（承 §3-5）**
`玩家卡-LC.md` 里 LC003 标 `✅ 已核查`，但按本台账口径它顶多算 `🟡 已接线（数据缺口）`。
这正是 §3-5 说的问题：旧台账的 `✅` 只表示"代码写完了、用例绿了"，**不表示卡文语义已逐条对上**。

**为什么这一轮没有批量重刷那两个台账的「状态」列**：台账自己的定义是
`✅ 已核查 ＝ 卡面语义 ↔ 代码行为一致 **且有用例**`，而 XQ/LC 有相当一部分条目"单测"列是 `—`
（如 XQ002、XQ005 的部分行）。B1–B3 已经把**语义**核完（结论在本文件的 §二/§七/§九），
但没有用例的行按规则不满足 ✅ ⇒ 批量改会与 `EffectLedgerAuditTests` 的门禁冲突。
**处置**：语义结论以本文件为准；`效果台账` 的状态列留待"补用例"时与用例一起升，**不靠改状态制造进度**。

