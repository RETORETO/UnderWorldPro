# XQ 原语需求清单（逐卡 · 制作依据）

> **用途**：XQ 包 52 张卡的**原语依赖**一览。做卡前先查本表：`✅已有` 的直接落地，
> `⬜缺` 的先补原语——**这也是"从 XQ 缺的原语优先制作"的排期依据**。
> 逐效果完成状态见 `效果台账/玩家卡-XQ.md`（本表只管"能不能做"，不管"做没做"）。
>
> **口径**：卡数按**正文口径**（已剥离全角括号内补充说明，与 `JCEffectSelfAuditTests.StripParens` 一致）。
> 「全库同批」列＝除 XQ 外其他包也依赖同一原语的卡数 —— 补一个原语可顺带解锁的量。

---

## 一、缺口总表（按批次）

`卡数` 为 XQ 内张数，`全库同批` 为其他包同句式张数。

| 批 | 原语 | XQ 卡 | 全库同批 | 缺口层级 | 现状 | 缺什么 |
|---|---|---|---|---|---|---|
| **1** | 洗入牌库 | XQ002 XQ033 | BQ5 WM2 XG1 | 原语级 | ✅ **2026-10-31** | `ActionVerb.ShuffleIntoDeck`：来源`自身`/`目标`/`目标玩家墓地`/`目标玩家手牌`/`目标地区角色`／`来源地区角色`，筛选复用 `DeckSearchFilter`，目的地恒为**拥有者**牌库，逐张走 `TurnManager.ReturnCardToDeck` 再洗 |
| **1** | 移除卡上标志 | XQ018 XQ032 | WM8 BH6 BQ3 JC2 CQ1 XG1 | 原语级 | ✅ **2026-10-31** | `ActionVerb.RemoveCounter`（与 `PlaceCounter` 对称）：`[标志名, 数量(全部/N), 对象(自身/目标)]`；**费用型 fail-closed**——要求 N 个但只有 M<N 个时**一个都不移**并上报无效（不做部分执行） |
| **1** | 印刷属性成为固定值 | XQ007 | — | 句式级 | ✅ **2026-10-31** | `Gain{"印刷防御力", N}`（也接受 `"=N"`）＋ `CardInstance.PrintedDefenseOverride`；改的是**重算输入**而不是派生字段，故对任意重算免疫；写 `+N/-N` **显式报错**（防止被误当 `Gain{"防御"}` 用，静默变成加减） |
| **2** | 能力封锁 | XQ001 XQ022 | WM2 | 原语级 | ✅ **2026-10-31** | `StaticKind.AbilityLockInArea`（`Param`＝`"触发,行动"`，只管争夺区**角色**、不封暗藏者）+ `StaticKind.BlockPlayCategory`（`Param`＝`"事务"`，只管**打出**、双方一视同仁）；两个消费点已接线：`ActivateEligibility` **不生成候选**、`TriggerRegistry` **不入堆叠**、`TurnManager.PlayCard` 前置拦截 |
| **2** | 卡上标志整组移动 | XQ020 | WM1 | 原语级 | ✅ **2026-11-04（批L）** | 无"把 A 上所有指示物标志移到 B 上"的动作（现有 `RemoveCounter`/`CopyCounter` 都只动**一种**类别，且不复用 `CouncilMarks` 的抵消口径） |
| **2** | 双向可发动 | XQ022 | — | 句式级 | ✅ **2026-11-04（批K）** | 新增 `EffectData.ActivatableByBothSides`：候选改**逐效果**判控制者、门禁的优先权/行动窗口按**发动者**、费用由**发动者**付（台账 #61）。用户 2026-11-04：「kl 都可以制作」 |
| **2** | 复制标志类别 | XQ021 | CQ1 | 原语级 | ✅ **2026-10-31** | `ActionVerb.CopyCounter`：`[对象, 标志名?, 数量]`；`Args[1]` 留空＝自动取**唯一**类别，**多类别不猜**（`MarkActionIneffective` + `PrintErr`，交作者显式声明）；`隐秘`/`暴露` 走 `CouncilMarks` 分流 |
| **3** | 手牌行动 / 手牌触发 | XQ010 XQ019 XQ034 | BQ12 BH5 CQ1 JC1 LC1 | 句式级（窗口） | ⬜ | 手牌**不是**可发动区；`手牌行动`/`手牌触发` 前缀无窗口。台账 #17 |
| **3** | 终止堆叠卡牌 | XQ004 | BH3 BQ3 WM3 XG2 | 原语级 | ✅ **2026-11-04（批M）** | `TargetKind.StackCard` + `ActionVerb.TerminateStackPlay` + `StackManager.RemoveWhere`；**只终止卡的打出**（效果型条目没有卡本体）、整条不结算、卡进**拥有者**墓地（区域移动不是死亡）、打出事件仍算发生；`MapInstanceToTargetKind` 必须补堆叠映射（台账 #78） |
| **3** | 调查对抗（赢得触发） | XQ032 | JC3 JZ3 BH1 BQ1 LC1 WM1 | 原语级 | ⬜ | 无 `OnInvestigationWon` 事件与时机。台账 #12 |
| **4** | 类别改写 | XQ015 | JC1 | 机制级 | ✅ **2026-11-04（批M）** | `OwnedSubCategoryRuleSpec` ＋ `CardInstance.HasSubCategory`/`EffectiveSubCategories` 的**读侧钩子**：不改印刷类别、按 `OwnerId` 影响**所有区域**的牌（逐实例写账本会漏——牌库实例未 Initialize、离场又 `ResetToBaseState`）；判定基准一律印刷类别（台账 #72） |
| **4** | 说出牌名 + 按名监听 | XQ026 | — | 能力级 | ✅ **2026-11-04（批M）** | `ChoiceRequest.Kind.TextInput`（输入框 + 模糊匹配）+ `EffectData.ChooseCardName` + `ActionVerb.RememberCardName` + `CardInstance.NamedCardName`；监听＝`EventCardNameMatchesRemembered`（**收集阶段**门禁）+ `TargetIsEventCard`（进场事件 `ContextCard` 缺省为 null，不打开就没目标）（台账 #76/#77） |
| **4** | 本回合死亡记录 | XQ030 | — | 能力级 | ✅ **2026-11-04（批L/M）** | `CardInstance.DiedTurn`（`ResolveDeath` 广播前写入）＋ `ActionVerb.ReturnDiedThisTurnToHand`（同批还补了 `IconSuppressionSpec.AllyOnly`；台账 #68/#73/#74/#75） |
| **4** | 回合结束时延迟 | XQ009 | BH1 WM1 | 能力级 | ✅ **2026-11-04（批L）** | "在回合结束时，若…仍然在场，将其潜伏"——需要在 `TurnManager` 结束步骤登记一次性延迟动作 |
| **4** | 秘密派遣费用 +1 | XQ025 | WM1 | 句式级 | ✅ **2026-11-04（批L）** | `BlockDeployCovert` 是"完全封锁"；"费用 +1"没有修正通道 |
| **4** | 不能被正面打出/付费现身 | XQ019 XQ035 | — | 句式级 | ⬜ | 无 `StaticKind`/字段声明"此卡不能正面打出或付费现身"（只能从墓地/手牌以效果进场） |
| **4** | 群体作用跨地区 | XQ027 | — | 句式级 | ⬜ | `MassMode.AllInArea` 只覆盖**一个**地区；「消灭所有暗藏者」是全地区 |
| **4** | 防止"非战斗伤害"筛选 | XQ006 | — | 句式级 | ✅ **2026-11-04（批K）** | 新增 `StaticKind.PreventNonCombatDamage`（持续规则）+ `DealDamageToInstance(..., isCombat)` + `CardManager.CurrentDamageIsCombat`（不改钩子签名）；`CombatManager` 分配战斗伤害时置位（台账 #62） |

| **5** | 检索取「至多 N 张」 | XQ048 | BH1 CQ1 | 原语级 | ✅ **2026-11-03** | `Search.Args[6]`＝数量表达（`至多N`/`恰好N`/`N`）。联机一次多选：`SelectCount`＝上限＋**新增 `SelectMin`**＝下限（0＝可少取）→ `CardPickRequest.MinPick` → 卡面选卡窗按"最多 N 张"渲染；服务端**逐张权威复检**（非候选/重复 ⇒ 整条作废 fail-closed，超上限只截断）；无网关路径取 `min(N, 候选数)` |
| **5** | 「名为 X」精确卡名筛选 | XQ048 | 全库 58 张卡文含「名为」（多数非检索，未逐卡核） | 句式级 | ✅ **2026-11-03** | `DeckSearchFilter` 新增 **`名称:`＝完全相等**；`卡名:` 维持"包含"**不变**（否则「名为无知路人」会把「无知路人（女）」一起检索出来） |

**判定说明**：以上均按扩原语准入判据核过——
`A 组合不可达`（61 个 `ActionVerb` × 13 `TargetKind` × 24 `TargetRestriction` 现有组合表达不了）、
`B 语义不可替代`（近似会让口径漂移，如"减 N"≠"成为 N"）、`C 可收口可测`（单一改动点、Args 可登记、能写直接构造 `ActionEffect` 的单测）。

---

## 二、逐卡清单（52 张）

`状态` 列：`✅`＝现有原语足够；`🟡`＝部分缺（卡可以做一半）；`⬜`＝缺原语，做不了；`➖`＝无效果。

| 卡号 | 卡名 | 卡面要点 | 需要的原语 | 状态 |
|---|---|---|---|---|
| XQ001 | 联会禁音使 | 未横置时本地区所有角色不能发动触发/行动能力 | 能力封锁（`Continuous` ＋ `AbilityLockInArea` Param=触发,行动 ＋ `SelfUntapped`） | ✅ **批J 已落地（2026-11-03）** |
| XQ002 | 轮回秘仪 | 自身+目标玩家墓地全部洗回其牌库；遏制1 | `ShuffleIntoDeck{"自身"}` + `ShuffleIntoDeck{"目标玩家墓地"}` + `Curb{"1"}`；**需先修两处引擎口径**：ⓐ 事务卡的玩家目标结算时丢失（只传多槽列表、单值 `TargetPlayerId` 被丢）ⓑ 事务卡收尾"不在墓地就收进墓地"会把刚洗回牌库的本卡拽进墓地 | ✅ **已落地（批F）** |
| XQ003 | 力场束缚 | 快速行动：横置目标角色 | `Tap` | ✅ **已落地（批A）** |
| XQ004 | 抹除现实 | 终止堆叠中的卡牌 | `TargetKind.StackCard` + `TerminateStackPlay` | ✅ 批M（2026-11-04） |
| XQ005 | 天火的捷列娃 | 领袖；本方角色（法师）进场时横置目标角色，每回合一次 | `Leader` + **旁观进场** + `Tap` + 次数限制 | ✅ **已落地（批A）** |
| XQ006 | 入梦的费南迪尔 | 领袖 灵体；防止自身受到的所有**非战斗**伤害；进场封印同地区已横置角色到本方秘社 | `PreventNonCombatDamage` + `Seal{"目标","本方秘社"}` | ✅ 批K（2026-11-04） |
| XQ007 | 圣水 | 结附本方角色；牺牲圣水：本地区魔法领域角色的**印刷防御力成为1**直到回合结束 | `Attach` + **`ActivateCondition="牺牲本卡"`** + `MassMode.AllInArea` + `HasMagicDomainIcon` + `Gain{"印刷防御力"}` | ✅ **已落地（批C2）** |
| XQ008 | 银弹爆头 | 只能在行动阶段打出；消灭目标非人类角色；若是吸血鬼则可放本方势力标志 | `Destroy` + `NotCurrentSubCategory` + **动作级可选** + **`LastActionCardSubCategory`** + `PlaceToken{"", "", "上一条动作卡所在地区"}` | ✅ **已落地（批B）** |
| XQ009 | 临时征召 | 翻面目标本方暗藏者且免费用；回合结束时若仍在其潜伏 | `Uncover` + `ScheduleTurnEndLatent` | ✅ 批L（2026-11-04，台账 #67） |
| XQ010 | 邪物克星 | 撤回；对手令你弃掉它时，可从手牌放置进场置于地区一 | `OnDiscard` ＋ `Scope=Graveyard` ＋ `EventCardMustBeSelf` ＋ `MoveToZone.Args[4]=地区一` | ✅ **批J 已落地（2026-11-03）**；⚠「对手的卡牌或能力令你」来源归因不可判（台账 #55），现按「本方弃掉本卡」触发 |
| XQ011 | 伊丽莎白 | 撤回 杀伤1；进入地区时可横置自身，若如此做消灭本地区防御≥3 的目标角色 | `OnMove` + `Tap{"自身"}` + **`DefenseAtLeast`** + `Destroy` | ✅ **已落地（批A）** |
| XQ012 | 暴躁血仆 | 死亡触发：目标玩家弃一张手牌 | `OnCardDied` + **`EventCardMustBeSelf`** + `Discard{"1","目标玩家","自选"}` | ✅ **已落地（批E）** |
| XQ013 | 焚血之道 | 结附本方秘社；至多一个道途；本方吸血鬼的［黑眼］［黑星］［白眼］［白星］都替换成［黑刀］ | `Attach` + `UniquePathAtMostOne` + **`EffectData.IconRewrites`（持续群体，四→一）** | ✅ **已落地（批C2）** |
| XQ014 | 鲜血 | 结附吸血鬼角色；持续 +1防御与［黑刀］ | `Attach` + `Gain` | ✅ **已落地（批C1）** |
| XQ015 | 爱弗罗德庄园 | 结附本方秘社；你拥有的人类角色牌类别改为吸血鬼，非人类且非吸血鬼额外具有奴仆 | `OwnedSubCategoryRule`（读侧改写） | ✅ 批M（2026-11-04） |
| XQ016 | 法务部律师团 | 公开；进场触发：另一个目标本方角色翻面为暗藏者 | `EnterTrigger` + `Target{Character, Friendly}` + `Latent`（**零新原语**） | ✅ **已落地（批H1）** |
| XQ017 | 祭品 | 死亡触发：抓一张牌，然后弃一张手牌 | `OnCardDied` + **`EventCardMustBeSelf`** + `Draw` + `Discard`（`ThenDependent`） | ✅ **已落地（批E）** |
| XQ018 | 计时人 | 现身触发：在目标角色或附属上放置**或移除**一个时间标志 | `UncoverTrigger` + `Modes` 两个模式（放置/移除）+ 模式内目标 `Kind=Character/KindAlt=Attachment` + `PlaceCounter`/`RemoveCounter`；**顺带修引擎缺口 #52**（触发路径此前取不到模式内目标） | ✅ **已落地（批I）** |
| XQ019 | 熵力化身 | 灵体 杀伤3；不能正面打出或付费现身；手牌行动0 从手中放置进场，需场上≥4 时间标志 | `CannotBePlayedNormally` ＋ `HandZone` 手牌行动 ＋ `BoardMarkerAtLeast`（角色/地区/秘社/附属全算）＋ 地区落点 | ✅ **批J 已落地（2026-11-03）** |
| XQ020 | 灵魂通道 | 将目标身上所有指示物标志移到另一张同玩家的目标卡上 | `SameControllerAsSlot` + `MoveAllCounters` | ✅ 批L（2026-11-04，台账 #64/#65/#69） |
| XQ021 | 臣服于命运 | 额外费用：牺牲一个角色；快速行动：在具有指示物标志的目标上放置一个**相同类别**的标志 | 额外费用（已有）+ `CopyCounter` + **`Kind.SelectCounter`** + `HasCounter` 的 `Param="*"` | ✅ 批M 已完成（2026-11-04） |
| XQ022 | 州议员贝伦·希恩斯 | 公开；未横置时双方都不能打出事务牌；快速行动1 横置或重置自身，**双方都能发动** | `BlockPlayCategory` + `ActivatableByBothSides` | ✅ 批K（2026-11-04）：前半批2、后半批K，全卡完成（UI 点对手卡发动待人工核） |
| XQ023 | 谨慎的办事员 | 公开 撤回；快速行动2 横置：目标本方资产移回手，然后自身横置置于资产区作为一个资产 | `Bounce` + `Tap{"自身"}` + `MoveToZone{"自身","资产区"}`（**零新原语**；`Cost=2` ＋ `ActivateCondition="横置本角色"`；"作为一个资产"不用改 `CategoryFlag`，按区域即算资产） | ✅ **已落地（批H4）** |
| XQ024 | 防暴警察 | 公开；进场触发：同地区印刷费用≤3 的所有角色翻面为暗藏者 | `EnterTrigger` + `MassMode.AllInArea` + `Filter="费用<=3"` + `Latent`（**零新原语**） | ✅ **已落地（批H1）** |
| XQ025 | 监控探头 | 结附目标地区；未横置时向该地区秘密派遣费用 +1 | `DeployCovertCostPlus`（持续规则） | ✅ 批L（2026-11-04，台账 #66；UI 费用显示待补） |
| XQ026 | 通缉令 | 结附本方秘社；进场说出一个角色牌名称；每当该名称角色进场，牺牲通缉令并消灭该角色 | 说出牌名 + 按名监听 | ✅ 批M 已完成（2026-11-04） |
| XQ027 | 定点清除行动 | 消灭**所有**暗藏者（全域，敌我双方） | `Destroy` + `MassMode.AllInArea` + **`TargetSpec.AllAreas`**（已有，秘社批次加的） | ✅ **已落地（批B）** |
| XQ028 | 冥想者 | 进场触发：找一张修行牌，洗牌，展示该牌并置于牌库顶 | `Search{"子类别:修行","牌库顶","展示"}`——**去向 `牌库顶` 自己先洗牌再置顶**（与卡文"洗牌**然后**置顶"同序），`展示` 走 `HasArg` | ✅ **已落地（批G）** |
| XQ029 | 阿塔科拉安魂师 | 快速行动1：获得［黑眼］与声望直到回合结束，然后可将任一玩家墓地目标角色置其牌库底；每回合一次 | `Gain` + `MoveToZone` + 次数限制 + **`TargetSpec.Optional`** | ✅ **已落地（2026-11-11 批2）**：新增 `TargetSpec.Optional`（目标可选），三个消费点（激活门禁 / `ActivateAbility` 2.5 步 / 结算跳过从属段）已接线 ⇒ 空墓地时仍可发动，只结算前半段。守门 `XQ029OptionalTargetTests` 3 例 |
| XQ030 | 阿瓦隆岛的迷雾 | 结附本方秘社；本方角色 +1防御且失去［黑刀］［白刀］；快速行动4 牺牲：把**本回合死亡**的【圣贤】角色从墓地移回手 | `IsAura` 全体 `Gain` + `IconSuppression.AllyOnly` + `ReturnDiedThisTurnToHand` | ✅ 批M 已完成（2026-11-04） |
| XQ031 | 莫兰大主教 | 领袖 公开 声望；本方声望角色 +1防御与屏障 | `IsAura` + `AuraFilterKeyword="声望"` + **`AuraIncludesSelf=true`**（新字段）+ `ContinuousGrants` 两条 | ✅ **已落地（批H2）** |
| XQ032 | 面壁苦修 | 结附本方秘社 1分值；赢得**调查对抗**时放冥想标志；快速行动移除≥4 冥想标志置入计分区：抓三张 | `OnInvestigationWon`＋`WinnerIsSelf`（已有，与威名同一时机）＋`CardMarkerAtLeast`＋`RemoveCounter`＋`MoveToZone(计分区)`＋`Draw` | ✅ **批J 已落地（2026-11-03）** |
| XQ033 | 慈悲 | 行动：目标地区上所有具［黑刀］［白刀］的角色洗入其拥有者牌库 | `ShuffleIntoDeck{"目标地区角色","图标:黑刀,白刀"}`（段内 `,`＝**OR 并集**，用户 2026-11-09 裁定：卡文"和"按英文版两类图标的并集实现；原 `;`＝AND 会漏掉只有其中一个图标的角色） | ✅ **已落地（批F）**；筛法已于 2026-11-09 改为并集 |
| XQ034 | 灵感 | 快速行动：抓一张牌；**手牌触发**：从手牌弃掉时支付1 抓一张牌 | `OnSorceryCast`＋`PlayTiming.Response` ＋ `OnDiscard`＋`Scope=Graveyard`＋`Pay`→`Draw(ThenDependent)` | ✅ **批J 已落地（2026-11-03）** |
| XQ035 | 白骨仆人 | 不能正面打出或付费现身；墓地行动1（封印另一张墓地角色牌到本方秘社）：自身从墓地移回场上横置置于地区一；每回合一次 | 不能正打 + 墓地行动（已有）+ `Seal` + `MoveToZone` | 🟡 批4 |
| XQ036 | 圣甲虫的清理员 | 进场触发：每位玩家牌库顶四张置于其墓地 | `EnterTrigger` + **`MillTopToGraveyard{"4","每位玩家"}`（本批补 `Args[1]`＝谁）** | ✅ **已落地（批E）** |
| XQ037 | 夜总会看门人 | 进场触发：若位于有本方势力标志的地区，则在该地区放置一个本方势力标志 | **新条件谓词 `AreaMarkOwner`**（`Param="自己,1"`，地区固定取来源卡所在地区）＋ `PlaceToken{"势力标志","1"}` | ✅ **已落地（批H3）** |
| XQ038 | 金特·易卜拉欣 | 进场触发：目标玩家牌库顶三张置其墓地；行动2 横置弃一张手牌：墓地目标角色牌置手牌 | `MillTopToGraveyard{"3","目标玩家"}` + `MoveToZone{"目标","手牌"}` + **`CardCostSpec.AsDiscard`（弃手牌作代价）** | ✅ **已落地（批E）** |
| XQ039 | 方碑徽记 | 结附本方秘社；快速行动横置：本回合下一张【方碑序列】牌费用 -1；快速行动2 横置：墓地角色牌置牌库顶 | `Gain{"费用减少",…,"一次性","打出,现身"}` + **`MoveToZone{"目标","牌库顶"}`（本批新增目的区）** | ✅ **已落地（批C2）** |
| XQ040 | 催眠术表演者 | 行动2 横置：抓一张牌，然后将一张你的**手牌**封印在目标角色上 | `CharacterActivated` + `Cost=2` + `Draw` + `Seal{"手牌","目标"}`（主体＝手牌**早已支持**，零新原语） | ✅ **已落地（批D）** |
| XQ041 | 启迪之梦 | 灵体；当它被封印在一个角色上时抓一张牌 | 灵体持续授予 + `OnSealed` + **`Scope=SealedZone`**（不写 ⇒ 收集不到）+ `TriggerBySelf` + `Draw` | ✅ **已落地（批D）** |
| XQ042 | 幻华 | 结附目标地区 撤回；进场触发抓一张牌 | `Attach` + `EnterTrigger` + `Draw` | ✅ **已落地（批C1）** |
| XQ043 | 具现化 | 所结附地区内的灵体角色，［白眼］［白刀］［白星］分别替换为［黑眼］［黑刀］［黑星］ | **`EffectData.IconRewrites`（持续群体，三对三写三条）** | ✅ **已落地（批C2）** |
| XQ044 | 随风入梦 | 行动：找一张梦境牌，封印在目标角色上，然后洗牌 | `OnSorceryCast` + `Search{"子类别:梦境","封印"}`（去向＝封印**早已支持**；检索自身已洗牌，不再加 `Shuffle`） | ✅ **已落地（批D）** |
| XQ045 | 破颅而出 | 快速行动：若目标角色上有其他卡牌封印，则消灭该角色 | **`TargetRestriction.HasSealedCards`** + `Destroy` | ✅ **已落地（批B）** |
| XQ046 | 无名尸体 | 只有「公开」 | — | ➖ |
| XQ047 | 防弹战术背心 | 结附目标角色；行动2 改结附到另一个角色；持续 +1防御 | `Attach` + `Gain` | ✅ **已落地（批C1）** |
| XQ048 | 街头演说家 | 公开 声望；进场触发：找至多三张「无知路人」放置进场置于同地区，洗牌 | `KeywordEffects.Public/RenownKeyword/Renown` + `Search{"名称:无知路人","进场",…,"至多3"}`——**`名称:`＝完整卡名相等**（`卡名:` 会把「无知路人（女）」一起命中）、**`Args[6]`＝至多N张多选** | ✅ **已落地（批G）** |
| XQ049 | 葬礼 | 快速行动：任一玩家墓地目标牌置其牌库底，然后抓一张牌 | `PlayTiming.Response` + `MoveToZone{"目标","牌库底","正面","拥有者"}` + `Draw`（`ThenDependent`，FAQ「放不回去就不抓」） | ✅ **已落地（批E）** |
| XQ050 | 电磁风暴 | 额外费用：牺牲一个资产；行动：消灭所有印刷费用≤X 的附属，X＝所牺牲资产的印刷费用 | `ExtraCostKind.SacrificeAsset` + `StackEntry.ExtraCostCardUid`→`NoteCostProduct` 播种 + `ValueExpr="上一条动作卡:印刷费用"` + `ActionVerb.DestroyAllWithCostAtMost` | ✅ **已落地（批H5）** |
| XQ051 | 凯特琳女士 | 公开 声望；进场触发：本回合中，本地区略过战斗对抗步骤 | `SkipAreaCombat{"战斗"}`（JC118 同款本回合型登记；**只写战斗**） | ✅ **已落地（批H3）** |
| XQ052 | 无知路人（女） | 持续：名称为「无知路人」的牌构筑数量无限制 | **纯卡数据** `PlayerCardData.UnlimitedDeckCopies = true`（卡名级豁免；用户 2026-11-02 裁定本卡自身也不限张） | ✅ **已落地（批H6）** |

**小计**（2026-11-04 批L 后）：✅ 现有原语足够 **49** 张 ｜ 🟡 部分缺 **3** 张 ｜ ⬜ 缺原语 **6** 张 ｜ ➖ 无效果 **1** 张。
（原语"够"≠"卡已落地"：`✅ **已落地（批X）**` 才是实现完成；光秃一个 ✅ 表示原语齐、卡待做。）

---

## 三、制作批次（XQ 优先）

顺序按「XQ 阻塞面 × 顺带解锁量 × 实现成本」排，**前批做完再做后批**。

| 批 | 原语 | 解锁 XQ | 顺带解锁 | 说明 |
|---|---|---|---|---|
| **1** | 洗入牌库 / 移除卡上标志 / 印刷属性成为固定值 | 4 张（XQ002/033/018/032 部分） | 16 张 | ✅ **已全部完成 2026-10-31**（`XQPrimitiveTests` 13 例）。三个都是"引擎已有、只缺入口"，成本最低 |
| **2** | 能力封锁 / 复制标志类别 | 2 张（XQ001/021）+ XQ022 前半 | 3 张 | ✅ **能力封锁与复制标志已完成 2026-10-31**（`XQPrimitiveTests` 再 +12 例，共 25 例）；剩余 `标志整组移动`（XQ020，全库 2 张）与 XQ022 后半的 `双向可发动` |
| **3** | 手牌行动通道 / 终止 / 调查对抗 | 3 张（XQ010/019/034/032 余下） | 17 张 | 窗口类，改动面最大 |
| **4** | 类别改写 / 说出牌名 / 本回合死亡 / 回合结束延迟 / 秘密派遣费用 / 禁正打 / 跨地区群体 / 非战斗筛选 / 封印手牌来源 | 9 张 | 3 张 | 多为单卡专用，按批次尾部收 |

### 三之二、卡效果落地批次（原语就绪后，2026-10-31 起）

按「**同一原语成一批**」推进：一批内先补该批暴露出来的缺失原语，再一次性把整批卡落地并配用例。

| 批 | 原语族 | 本批卡 | 落地时新补的原语 | 状态 |
|---|---|---|---|---|
| **A** | 横置 / 重置（目标选择 + 姿态） | XQ003 / XQ005 / XQ011 | ① `EffectTiming.EnterTriggerOther` + `EventCardFilter/Relation/ExcludeSelf`（**旁观进场**，全库 10 张）② `TargetRestriction.DefenseAtLeast`（全库 1 张）③ `Tap{"自身"}`（`ResolveHostSubject` 支持"自身"） | ✅ **2026-10-31**（`XQCardTests` 10 例，全量 exit 0） |
| **B** | 消灭 / 群体消灭 + 条件筛选 | XQ008 / XQ027 / XQ045 | ① `TargetRestriction.HasSealedCards`（全库 **1** 张作筛选）② `EffectAction.Optional` **动作级可选**（「若…则你可以…」）③ 条件谓词 `LastActionCardSubCategory`（读上一条动作产出卡的死亡快照）④ `CardInstance.LastDeathAreaUid` + `PlaceToken` 的 `Args[3]` 落点（「在其所在地区」）⑤ **普通动作链补判 `RequirePredicate`**（此前只有顺序群体通道判它） | ✅ **2026-10-31**（`XQCardBatchBTests` 10 例，全量 exit 0） |
| **C1** | 结附 + 持续授予（宿主加成） | XQ014 / XQ042 / XQ047 | ① `TargetSpec.ExcludeAttachHost`（「另一个」＝排除当前宿主，取候选 + 结算复检双口）② `ActionVerb.Attach` 支持**重新结附**（摘旧宿主 + **先 `UnregisterPersistent` 再重注册**）③ `KeywordEffects.Withdraw()` 取消写死 `Scope=AreaZone`（改走 `GetDefaultScope`） | ✅ **2026-10-31**（`XQCardBatchC1Tests` 8 例，三个负例钩子各自红在预期断言上） |
| **C2** | 结附 + 图标替换 / 印刷值改写 | XQ013 / XQ043 / XQ007 / XQ039 | ① `EffectData.IconRewrites`（`IconRewriteSpec`）＝**持续型群体图标替换**（复用 7e 改写层，先精确撤销再按局面重扫；一条 spec 一个目标图标 ⇒ 多对多要写多条）② `ActivateCondition` 新增 token **`"牺牲本卡"`**（与 `"牺牲本角色"` 同一段逻辑，只为让附属卡作者不必写「角色」）③ `MassTargetPool` 的**离场回落**（来源已离场时用 `LastDeathAreaUid` 解析「本地区」，XQ007 的「牺牲圣水」是发动代价 ⇒ 结算时来源早已进墓地）④ `MoveToZone` 新增目的区 **`"牌库顶"`**（此前只有牌库底） | ✅ **2026-11-02**（`XQCardBatchC2Tests` 8 例，七个负例钩子各自红在预期断言上） |
| **D** | 封印 | XQ040 / XQ044 / XQ041（XQ006 卡在非战斗伤害筛选） | **零新原语**——`Seal{手牌}` 主体、`Search` 去向「封印」、`OnSealed` 自身语义都是现成的；本批只接线并加行为锁。唯一易错点是 XQ041 的 **`Scope=SealedZone`**：`SealCard` 先把被封印卡移入封印区再广播，不显式声明 Scope 时按「角色＝AreaZone」判定 ⇒ 这条触发在生产路径上**永远收集不到**（负例实测：只改这一处，结构断言＋行为断言双红） | ✅ **2026-11-02**（`XQCardBatchDTests` 6 例，三个负例钩子各自红在预期断言上） |
| **E** | 抓牌 / 弃牌 / 牌库顶入墓 | XQ012 / XQ017 / XQ049 / XQ036 / XQ038 | ① `EffectData.EventCardMustBeSelf`＝**「死亡触发」只认本卡自己**（`OnCardDied` 的收集会扫全场卡，缺它则任何一张卡死亡都会引爆全场 20 张「死亡触发」卡）② `MillTopToGraveyard` 补 `Args[1]`＝**谁**（`每位玩家`/`目标玩家`，走 `ResolvePlayerSide`；逐玩家串行、先手优先）③ `MoveToZone` 目标为空时`MarkActionIneffective`（供「然后」从属段跳过；XQ049 的主闸是结算入口的 D16，本条是第二层）④ `CardCostSpec.AsDiscard`＝**弃一张手牌作为发动代价**（走 `TurnManager.DiscardCards` 唯一出口，广播 `OnDiscard`；不复用 `CostAction`：动词里没有「弃」，且「弃」≠「置入墓地」） | ✅ **2026-11-03**（`XQCardBatchETests` 13 例，三个负例钩子各自红在预期断言上） |
| **F** | 洗入牌库 | XQ002 / XQ033 | 动词本身批1 就绪，**却有两处引擎口径挡路**：① `ShuffleIntoDeck` 的 `"目标玩家墓地/手牌"` 只认 `target?.OwnerId`（**卡**目标）⇒ 玩家目标锁的是玩家号，永远落到"对手"；② 事务卡收尾是"不在墓地就收进墓地"⇒ 把刚洗进牌库的本卡又拽回墓地；③ 更深一层：事务卡的玩家目标在结算端**整体丢失**（`ResolveSorcery` 只吃多槽列表，单值 `TargetPlayerId` 没传）⇒ 动作里 `"目标玩家"` 解析成空集（XQ002 实测：选了自己也洗对手的墓地） | ✅ **2026-11-03**（`XQCardBatchFTests` 5 例，两个负例钩子各自红在预期断言上） |
| **G** | 检索 / 放置进场 | XQ028 / XQ048 | ① `DeckSearchFilter` 新增字段 **`名称:`＝完整卡名相等**（`卡名:` 是 `Contains`，「名为无知路人的牌」会把「无知路人（女）」算进来）② `Search` 新增 `Args[6]`＝**数量表达**（`至多N`/`恰好N`/`N`）＋联机多选链路：`ChoiceRequest.SelectCount`（上限）＋**新增 `SelectMin`**（下限，0＝可少取）→ `CardPickRequest.MinPick` → `CardPickWindow` 按"最多N张"渲染；服务端对回包逐张权威复检 | ✅ **2026-11-03**（`XQCardBatchGTests` 8 例，三个负例钩子各自红在预期断言上） |
| **H1** | 翻面（单个"另一个" / 群体费用≤N） | XQ016 / XQ024 | **零新原语**——`Latent` 的两种形态；本批的真实产出是两条口径：① 群体集合**默认允许取自身**（卡文没写"其他"⇒ `CanTargetSelf=true`；防自伤靠**筛选条件**，XQ024 自己费用 4 本就不满足 ≤3）② **`IsLocalZone` 不是群体地区限定**（只作用于单目标候选；群体按来源地区/`TargetAreaId` 取集合）。另修 1 处审计盲区（`Latent`/`Uncover` 的"暗藏者"是动作结果，不是 `TargetKind.Covert`） | ✅ **2026-11-02**（`XQCardBatchH1Tests` 6 例，两个负例钩子各自红在预期断言上） |
| **H2** | 词条授予 / 持续光环 | XQ031（XQ029 顺延） | 新增 `EffectData.AuraIncludesSelf`。**为什么不能只改缺省**：`IsAura` 在 `RegisterPersistent` 里 `ApplyAura(...)` 后**无条件 `continue`**，而 `ApplyAura`/`IsAuraTargetEligible` 对 `ReferenceEquals(t, src)` 直接 false ⇒ **源卡永远拿不到自己的光环**；JC 五张（JC038/051/059/060/105）的卡文全是「所有**其他**本方…」恰好需要“只给他者”，而「所有本方声望角色获得…」不带“其他”⇒ 按判据㉕ 应**含自身**。缺省 `false`＝旧行为逐字不变，`true` 时继续走普通持续授予路径给自己一份（`ApplyAura` 已排除源卡 ⇒ 不会双份）。顺带订正 `EffectData.IsAura` 的旧注释（它写“先对自身授予再对他者”，与实际不符）。全库分布实测：「所有本方…」21 句/7 包、「所有其他本方…」8 句/4 包 | ✅ **2026-11-02**（`XQCardBatchH2Tests` 4 例，两个负例钩子各自红在预期断言上） |
| **H3** | 地区标志 / 略过对抗 | XQ037 / XQ051 | 新增**条件谓词** `AreaMarkOwner`（`Param="归属[,数量]"`，归属 `自己`/`对手`，地区＝`source.ZoneDetailId`）——既有 `AreaMarkerAtLeast` 数的是**卡上**标志（时间标志等），而『势力标志』是 `AreaManager` 的地区级标记（`GetPowerMark`），两者不同源，不能复用（试过，统计恒为 0 假通过）；口径与持续前提 `PrereqKind.AreaMarkOwner`（JC084 街头混混）同一份。XQ051 **零新原语**：`ActionVerb.SkipAreaCombat{"战斗"}` 就是 JC118 的清单式写法，只换了清单。⚠ 两个坑：① 谓词**故意不读** `triggeringAreaId`（卡文是「若<本卡名>位于…」，判定对象是来源卡）；② 测地区标志时**别把数量垫到赢取阈值 3**——净增后当场赢取、标志清零，断言会读到 0（规则行为，不是 bug） | ✅ **2026-11-02**（`XQCardBatchH3Tests` 8 例，两个负例钩子各自红在预期断言上） |
| **H4** | 资产往返 / 自身变成资产 | XQ023 | **零新原语**——三个现成动作拼出来：`Bounce`（资产区的卡同样适用）＋ `Tap{"自身"}` ＋ `MoveToZone{"自身","资产区"}`。三个口径：① 「快速行动2」的 **2 是费用**（`Cost=2`，同 JC024），「横置」是 `ActivateCondition` 里的**发动代价**；② 「横置并置于资产区」里的横置与代价那次是**同一状态的幂等写入**，照抄即可，不会横置两次；③ 「作为一个资产」**不需要改 `CategoryFlag`** —— `CardManager.MapInstanceToTargetKind` 按 `CurrentZone` 判定，`MoveToAsset` 又明确「保留状态」（到资产区仍是横置着的，卡文字面成立）。⚠ 目标 `TargetKind.Asset` 走 `TargetZonePool`（双方各扫一遍），**必须**加 `Restrictions=Friendly`，否则会把握手对手的资产列成候选 | ✅ **2026-11-02**（`XQCardBatchH4Tests` 4 例，两个负例钩子各自红在预期断言上） |
| **H5** | 额外费用 + 群体消灭（X＝代价卡费用） | XQ050 | **三个新原语（全是「加」）**：① `ExtraCostKind.SacrificeAsset`（候选＝本方资产区，无候选不能打出）② `StackEntry.ExtraCostCardUid` + `EffectEngine.NoteCostProduct` 播种（代价在入堆叠前付清 ⇒ 结算时必须靠条目把那张卡带过去；播种点紧贴 `ResolveSorcery`、**不在 `PlayCard`**，否则牺牲角色的死亡触发会把它提前消费掉）③ `ActionVerb.DestroyAllWithCostAtMost`（按**印刷费用**筛的群体消灭，与按标志数筛的 `DestroyWithMinCounters` 分工）。用户 2026-11-03 裁定：「事务卡上面写行动是正常写法」「没有取值通道可以增加原语」 | ✅ **2026-11-03**（`XQCardBatchH5Tests` 6 例；负例三红：摘播种 / 候选扩到双方 / 非法上限回落 0） |
| **H6** | 构筑限制（卡名级不限张） | XQ052 | **无脚本**——纯卡数据 `UnlimitedDeckCopies = true`。口径（用户 2026-11-02 裁定）：XQ052 **自身也不限张**；豁免是**卡名级精确匹配**，「无知路人（女）」与 JC125「无知路人」是两个卡名、各自回填、互不覆盖。顺带补一条**双向门禁**（`DeckCopyLimitTests.Test卡库数据_卡文数量不限必须回填UnlimitedDeckCopies`）：卡文含「数量没有限制」⇔ 字段回填；白名单只收**前提性豁免**（BQ009「若本方秘社为貘组…」/ XG032「若本方秘社为梦魇主母…」，静态字段表达不了条件 ⇒ 属未实现的构筑级缺口，显式登记而不是放宽判据） | ✅ **2026-11-02**（`DeckCopyLimitTests` 新增 2 例，负例两红） |
| **I** | 卡上标志 | XQ018（XQ021 待确认） | ① XQ018 **零新原语**：`Modes` 二选一 + 模式内目标（角色/附属混合声明，与 JC055 同一坑、已由 `GetTargetUidsForSpec` 的混合分支覆盖）＋ `PlaceCounter`/`RemoveCounter`；**但落地时撞出一个引擎缺口**：触发路径四处取目标读的都是**卡级** `EffectData.Target`，模式内目标只有打出路径会取到 ⇒ 新增 `StackEffectInstance.EffectiveTarget`（模式优先、否则卡级）并改四处读取点。② XQ021 **停下待确认**：卡文「具有**指示物标志**的目标」没有指明哪一类，而 `TargetRestriction.HasCounter` 的 `Param` 是**具体标志名**且缺 Param 时 fail-closed（已有用例锁死）⇒ 需要用户裁定"指示物标志"是不是「任意类别」 | ✅ **2026-11-02**（`XQCardBatchITests` 3 例，负例两红） |

> ⚠ **落地时会暴露"清单判早了"的卡**：批A 三张里有两张（XQ005 / XQ011）原判"原语足够 ✅"，
> 实际分别缺「旁观进场」和「防御力门槛」。落地前把该批卡文逐字读一遍、按 §一 判据重新过一遍，
> 比边写边撞便宜——但**别指望清单一次判准**，撞到了就按准入判据现场裁定，然后回填 §一 与台账。

每批的完成标准（与 `制作指南/README.md` DoD 一致）：
原语实现 → `JCEffectSelfAuditTests` 白名单同步 → 配用例（含**负例**：关掉防护必须红在预期断言上）
→ 落地该批卡 → 台账状态改 `🟡` → 全量回归 `exit 0` 且基线不下滑。

### 三之三、XQ 全卡完成后必补的测试（收尾清单，2026-11-02 立）

> **为什么单列**：批次内只保证"这批卡/这个原语对"，**不保证"整个包被审计覆盖"**。
> 下面五项都是"逐批做会重复劳动、留到最后做会漏"的类型，XQ 52 张全部 🟡 之后必须逐项过一遍。

**① 把剩下 4 套审计套件参数化到 XQ（最硬的一条）**

当前 5 套扫描型审计里只有 2 套能跑 XQ，其余仍是 `private const string Dir = "res://Cards/Data/PlayerCards/JC/"`：

| 套件 | 状态 | 参数化时要额外处理的 |
|---|---|---|
| `JCEffectSelfAuditTests` | ✅ 已参数化（`XQEffectSelfAuditTests : base("XQ")`） | — |
| `JCCardTextAuditTests` | ⬜ 未参数化（`JCCardTextAuditTests.cs:29`） | `UnimplementedCards` 硬编码集合要按包重建（非 JC 包按"无 `EffectDataList`"自动判定） |
| `ChoiceSeatAuditTests` | ⬜ 未参数化（`:45`） | `TestSeatAudit_扫描范围非空且已声明` 把 `Dir` 和 `"…/JC/"` 写死了（`:161`），且 `files.Count >= 100` 是 JC 规模 —— 需改成按包基线 |
| `ChoiceSpecAuditTests` | ⬜ 未参数化（`:28`） | `ChoiceSpecsJC.cs` 头注释里的判定口径要同步说明"包无关" |
| `CombatParticipationTests` | ⬜ 未参数化（`:33`） | 无（判据本身包无关） |

做法**照 `XQEffectSelfAuditTests`**：`Dir` 提成构造参数、加一个只有 `: base("XQ")` 的空子类，
**禁止复制判据**（复制等于重造一套审计，正是参数化要避免的事）。
跳过/不适用的自检**必须打日志**——"跳过"和"通过"在报表里长得一样就是新的假绿来源。

**② 逐卡行为用例覆盖率**

已覆盖 **22 张**（`XQCardTests` + `XQCardBatch{B,C1,C2,D,E,F,G}Tests`），剩余 **30 张**只有结构接线没有行为锁。
全卡完成后要求：每张卡 ≥1 条行为用例 ＋ 该批**关键防护各 1 条负例**（关掉防护必须红在预期断言上）。
判断假绿的唯一办法还是负例——同一批里"注释掉被测防护后仍全绿"就是用例没测到东西。

**③ 决策窗四契约的真实卡用例（P1 弹出 / P2 内容服务端 / P3 回包到服务端 / P4′ 关窗结果可见）**

- 测"挂起 → 回包 → 续算"**必须用 `PendingGateway`**：`AutoAnswerGateway` 恒 `FromResult`，从不挂起 ⇒ 覆盖率按零计。
- XQ 的玩家目标 / 多选卡要用真实卡走一遍；`PlayCard` 不传目标不报错（效果拿空目标静默跳过），
  所以要**先传目标**模拟拖拽、多目标走 `PlayMultiTargetCardAsync`。
- **两处已知 UI 层缺口，headless 覆盖不到、只能人工核（L4）**：`HiddenListWindow` 无实现（返回 false 交兜底）、
  多选且候选含 cat-2（不可读卡面）无对应形态。

**④ 效果台账 `✅ 已核查` 只能人工**

`工具/生成效果台账.py --check` 只保"卡文 ↔ 台账行"的结构一致，**不判语义对错**。
全卡 🟡 之后要逐条对照卡文人工核一遍才升 ✅；`⛔ 阻塞` 的卡（XQ006 等）在解除后同样要补。

**⑤ 基线更新 + 联机/场景验证**

- 全量套件数/用例数/耗时写回 `制作指南/测试规范.md` 基准线，只许按"降"更新并写理由。
- XQ 若新增影响**快照字段**（决策窗、图标改写、标志归属），`ClientServerParityTests` 目前只挑 JC 样本，
  需要补 XQ 样本；改服务端逻辑后**先部署再联机验证**（否则上行发旧端，会把"没修好"误判成"命令写错"）。

**已覆盖、无需列为待补**：卡组构筑规则 `DeckCopyLimitTests` 已含 XQ（`IsUnique` 字段 11 张已回填，全在 JC 包外）。

---

## 四、维护约定

- 新增 XQ 卡或改卡文 → 先改本表，再改 `.tres`，最后重跑 `工具/生成效果台账.py`。
- 某原语实现后，把本表的 `⬜ 批N` 改成 `✅ 已实现（日期 + 入口）`，并同步 `原语缺口台账.md` 对应行。
- **本表不记"做没做"**：那是 `效果台账/玩家卡-XQ.md` 的职责，两边不要互相复制状态。
