# JZ 包（间奏）原语需求与推进台账

> **2026-11-21 剩余制作**：本包待制作行已接入。当前记录见 [JZ 最新版十问复核与接入回执](规则契约/JZ最新版十问复核与接入回执-2026-11-21.md#六剩余效果和原语制作)。下文保留历次缺口形成与处理顺序。

> **后续实现记录**：[JZWM剩余原语两批实现](JZWM剩余原语两批实现.md)。以下缺口判断为历史记录，当前机制、裁定和验证以续篇为准；不代表全包卡侧接线完成。

> **2026-11-12 原语批1**：见 [JZWM原语复核与分批计划](JZWM原语复核与分批计划.md)。新增七 / 八段区域计数（地区范围、多子类别、排除自身）与三条条件原语；JZ069-3 已接线，JZ018 否定条件已可表达但卡侧触发尚未新增。另发现 JZ064 的旁观封印受自身门禁拦截，列入事件批次。

> 用法：开工前查这里，知道「这张卡卡在哪个机制上」；补完机制在「状态」里改 ✅ 并写清落点。
> 卡面语义 ↔ 实现的逐条核查在 `效果台账/玩家卡-JZ.md`；本文件只记**机制级**需求。

> **2026-11-12 最新裁定与批 L**：见 [LCJZ制作裁定与批L](LCJZ制作裁定与批L.md)。JZ073 防御力持续变化；JZ066 是入墓后的触发，原「改为」错误；JZ007 暂改为因宿主闪烁进入墓地触发收藏；猛禽数据暂缓。JZ007 的借阅 / 收藏可复用 JC082 的 `PlayChoice`，旧台账「缺结附落点通道」已过时。新增回归 `JZCardBatchLTests`；机器验证与人工状态分别记录。

## 推进节奏（照 LC 包的成功做法）

**A 类（零新原语）成批做 → B 类（缺 1~2 个原语）先补原语再成批 → C 类（大机制）单独立项。**

---

## 已落地

| 批次 | 卡 | 用到的既有原语 | 门禁 |
|---|---|---|---|
| 批 A（2026-11-08） | JZ008 幸运新人、JZ012 贴心旅伴、JZ022 暗夜游掠者、JZ031 破茧者秘教线人、JZ047 雷鸟、JZ054 阿塔玛斯奉献仪式、JZ058 噩梦残像、JZ059 骇人畸变体、JZ061 暗夜访客、JZ074 意外事故 | `KeywordEffects`（Barrier/Public/Maneuver/NonAsset/CannotBeAttached）、`PlaceCounter`、`PlaceToken`、`Curb`、`Draw`、`Search`、`SacrificeChoice`、`DealDamage{1,创伤}`、谓词 `OpponentHandLe3` | `JZCardBatchATests`（10 例，含 3 条端到端） |
| 定义原语（2026-11-10） | JZ005 闪烁 | **新原语** `ActionVerb.Flicker`（`SetCovert(true)` → `RevealCard` 串联，只对角色生效） | `JZFlickerTests`（10 例，含 4 个负例；其中 3 例是 JZ005 卡侧接线） |
| 批 B1（2026-11-10） | JZ021 仙子之翼刺青、JZ039 恶魔刺青 | 既有通道（`GrantToHost` / `SacrificeCostSpec` / `AttachmentActivated`）＋**新增持续前提** `PrereqKind.FirstPlayerMark` | `JZCardBatchBTests`（5 例，含 4 处负例） |
| 批 B3/B2（2026-11-10） | JZ034①、JZ037、JZ043、JZ044、JZ060、JZ032①、JZ015、JZ050、JZ003、JZ019 | **新动词** `DestroyAll`、**新持续前提** `CouncilOrganization`/`SelfAreaDestroyed`、**新谓词**「目标具有标志」「目标具有类别」「秘社组织」、`SacrificeChoice` 的「另一个」、`PlayAreaSubCategory` | `JZCardBatchB3Tests`（14 例，7 个负例全部实测并还原） |
| 批 C（2026-11-10） | JZ049、JZ048、JZ024、JZ064、JZ041、JZ053①、JZ062、JZ075 | **新原语** `KeywordEffects.Slow()` ＋ `SlowKeywordRule`、**新持续前提** `AreaHasOtherFriendlySubCategory`、`SacrificeChoice` 的 `"对手"`、`TriggerRegistry` 的 `EventCardIsAttachHost` 例外、`AreaSkipsCombat` 的结附地区分支 | `JZCardBatchCTests`（9 例，5 个负例已实测并还原） |
| 批 D（2026-11-10） | JZ013、JZ029（①②）、JZ057（①②）、JZ076（①） | **新谓词** `WinnerIsEnemyInSameArea`；`GrantToHost` 的三段式授予（防御＋两个**独立**类别 / 护卫＋类别） | `JZCardBatchDTests`（4 例） |
| 批 D 续（2026-11-10） | JZ002 | 既有（`Search` 的「封印到自身」写法，与 JZ062② 同构，只是筛子＝`子类别:空间`） | 待补 |
| 批 E（2026-11-11） | JZ004、JZ011、JZ040、JZ045、JZ046、JZ030 | **新谓词** `目标所在地区标志至少` ＋ **`DestroyArea` 新落点** `"目标所在地区"`（共用 `AreaUidOfTarget`）；**新快照** `CardInstance.AttachHostUidAtDeath` ＋ `ResolveAttachHost` 的死亡兜底（"牺牲本卡：受此结附的角色…"）；**`Predict` 新取值写法** `"卡上标志:时间标志"`（死亡后走 `CountersAtDeath`，判据 `CountOwnMarkersAtDeath`）。JZ045/JZ046 走**既有**通道（`EffectData.Modes` / `Inspect` / `HasCounter` / `PlayAreaSubCategory` / 动作级 `RequirePredicate`） | `JZCardBatchETests`（7 例，4 个负例已实测并还原：去掉死亡兜底 ⇒ JZ011 红；`RequirePredicate` 换回 `AreaMarkerAtLeast` ⇒ JZ040 红；JZ046 去掉动作级条件 ⇒ 红；去掉「标志数取死亡快照」⇒ JZ030 红） |
| 批 F（2026-11-11） | JZ029（③④） | **新时机** `EffectTiming.UncoverTriggerOther`（旁观现身：**广播侧零改动**，只放行收集侧；与 `EnterTriggerOther` 同构） | `JZCardGapFillTests`（3 例，3 个负例已实测并还原） |
| 批 G（2026-11-11） | JZ057（③ 尾巴）、JZ076（③） | **新快照** `CardInstance.PaidSacrificeUid` ＋ `ResolveSacrificedCard`；**新谓词** `所牺牲角色具有类别`、`所牺牲角色所在地区无本方势力标志`；**`PlaceToken` 新落点** `"所牺牲角色所在地区"`（读 `LastDeathAreaUid`） | `JZCardBatchGTests`（6 例，4 个负例已实测并还原） |
| 批 H（2026-11-11，**用户裁定"转变可以改"**） | JZ065、ZHJZ065、JZ018（①②⑤）、JZ073（①②） | **新静止规则** `StaticKind.DefenseSetByDynamic`（防御力**等于**动态值）＋ `CardInstance.DynamicDefenseOverride`；**新钩子** `CardInstance.AfterTemplateSwap`（换面重注册，**必须在 Transformed 广播之前**）；`CardTemplateLookup.LoadByPath` 补 `EnsureEffects`；`计数:区域:` 第 6 段子类别过滤 | `JZCardBatchHTests`（7 例，负例：钩子移广播后 ⇒ JZ065/ZHJZ065 双红） |
| 批 I（2026-11-11，**用户逐条授权四处扩写**） | JZ032②、JZ034③、JZ053② | **② 搜索区域**：`Search` 的 `Args[3]` 认墓地（`SearchScopeIsGraveyard` 单判据驱动"换池/不摘牌库/不洗牌"三处）＋ `ResolveSearchArea` 的 `LastDeathAreaUid` 兜底（代价牺牲自身后"本地区"仍可取）；**③ 触发选目标地区**：`TriggerRegistry.WantsAreaTarget` ＋ 结算端"地区目标不做卡目标丢失判定"；**④ 新时机** `OnLeaveGraveyard`（发点＝`RemoveFromAllZones` 唯一出口） | `JZCardBatchITests`（6 例，4 个负例已实测并还原：拆 `WantsAreaTarget`、拆发点、拆结算端地区例外、钩子顺序） |

⚠ 批 A 刻意**不碰**下面任何一个大机制：混进来会让"这 10 张对不对"无法单独回归。

---

## 缺口（按"一次能解锁多少张"排序）

### ⓪ 【新·2026-11-09】**条件达成即触发的强制触发**（状态触发）—— ✅ **已落地（2026-11-10）**

> **落点**：`EffectTiming.StateCondition`（追加在枚举末尾，无 `GameEvent` 映射）＋
> 唯一判据 `Script/Manager/StateTriggerRule.cs`（谓词白名单 `AllowedPredicates`，未登记 ⇒ **不触发**）＋
> 收集 `TriggerRegistry.EvaluateStateTriggers()` ＋ 收尾点 `TurnManager.TryEvaluateStateTriggers()`
> （挂在 `ResolveStackTop` 尾与 `OnEngineChainSettled`，两处都要求**堆叠空 + 原子锁已解**）。
> **已触发记账**在 `CardInstance`（按 `EffectId`，整局维度、离场/换区不清、开局 `ResetAllAbilityUsesThisGame` 清），
> 且**在入堆叠之前写**——晚写会因"结算里放标志 ⇒ 收尾重算"而重复收集（＝无限循环）。
> 新增两条参数化谓词：`SealedAtLeast`（本卡封印牌 ≥N，JZ065）、`CouncilMarkAtLeast`（本方秘社某标志 ≥N，WM049⑤）。
> 门禁 `StateTriggerTests` **8 例**（达成入堆一次 / 条件不满足 / 谓词未登记 fail-closed / 不在生效区 /
> 堆叠非空不重算 / 记账只在开局清 / 两条新谓词边界 / **源码契约**钉住两个收尾点及其相对顺序），
> 负例 3 处（拆记账守卫 ⇒ 红 2 例且表现为堆叠永远清不空；拆白名单 ⇒ 红 fail-closed 用例；拆收尾接线 ⇒ 红契约用例），均已还原。

<details><summary>原始需求（保留备查）</summary>

卡文形态：「**强制触发：当你操控四个或更多仙灵角色时**，转变」（MSJZ02）、
「强制触发：当葛丽特和汉塞尔**封印着三张或更多牌**时，转变」（JZ065）、
「持续：古妮薇尔死亡时不置入墓地，**改为**将其转变」（WM026）。

这些不是"某个事件发生后"的触发（`OnCardDied` 之类），而是**状态条件一成立就该结算**。
现有 `EffectTiming` 全是事件型；`EvaluateCondition` 只提供"发不发动"的门禁，不会自己入栈。
需要：一个"状态触发登记表"（`Timing` 新增 `StateConditionTrigger` 或独立 `Watchers` 表），
在每次**局面变化收尾**（移动/进出场/标志增减/换面之后，与 `ReevaluatePrereqs` 同一批触发点）重算谓词，
由 false→true 时入栈一次（**必须带"已触发"标记**，否则每次重算都会再触发一次＝无限循环）。

</details>

**为什么必须单独立项**：它是"触发基础设施"，波及所有后续包（WM/BH/BQ/XG 都有一批"当…时"的状态触发卡），
且做错的表现是**静默无限循环**或**永远不触发**，两种情况都不会报错。

> **同源需求**：WM 包侧有 5 张挂在同一机制上（4 张秘密计划「达成推进 N 时」＋ WM049⑤「秘社有三隐秘 ⇒ 置入计分区」），
> 见 `原语需求-WM.md` §3.2。**两边一起做，别各写一套**——做一次就能解锁 JZ 3 张 + WM 5 张。
>
> **2026-11-10 状态**：本条**已落地**（见上方落点）。JZ 侧 3 张里：
> · **JZ065** 原语＋数据都已就绪（另一面 `Cards/Data/PlayerCards/JZ/ZHJZ065_gelitehehansaier.tres` 存在），只差卡脚本接线；
> · **MSJZ02 盛夏王廷** 原语通了但**数据缺**：`Cards/Data/CouncilCards/` 下只有 `JC/`、`LC/` 两个包，
>   JZ 的秘社卡（含 `ZHMSJZ02 凛冬王廷`）**一张 `.tres` 都没有** ⇒ 要等秘社卡数据入库；
> · **WM026 属「…改为…」替代式**（死亡不置墓地改为转变），按既有纪律仍需用户裁定（见 `原语需求-WM.md` §十四·14.5）。
>
> 同时仍未做：`TargetKind.SecretPlan`（秘密计划作目标大类，见 `原语需求-WM.md` §十四·14.5 第 2 条待裁定）。
> ~~`ProgressPlan` 效果动词（"目标计划推进 2"）~~ —— **2026-11-10 用户裁定不需要新动词**：
> 「目标计划推进 2」等价于放置两个推进标志，直接用 `PlaceCounter{推进标志, 2, 该计划}` 表达
> （已收口 `CardManager.AddCounter`、会广播 `OnMarkerPlaced`；且**效果推进不查 `CanAdvance`**）。
> 详见 `原语需求-WM.md` §十四·14.9。



### ① 毁灭地区 / 已毁灭地区 —— ✅ **已落地（2026-11-09）**

> 用户口径三条（照此实现，别推翻）：① 毁灭＝在地区上**放一个毁灭标志**；② 地区被赢取时标志**一起进计分区**，每个 **-1 分**；
> ③ 每地区**最多 1 个**，再毁灭不增加。
>
> 落点：`AreaManager.AddDestroyMark / GetDestroyMarkCount / IsAreaDestroyed / GetDestroyedAreaUids`（标志存在地区卡实例的
> `Counters["毁灭标志"]` 上；赢取时 `MoveToScore` 会清计数器，故 `ResolveAreaWon` 里搬完**补写**）；
> 计分唯一消费点 `PlayerManager.GetScoreTotal`；
> 动作 `ActionVerb.DestroyArea`（`Args[0]`＝`目标`/`本地区`/`所有`）；
> 谓词 `AreaDestroyed`；取值 `计数:已毁灭地区`；地区目标筛选 `EffectData.AreaTargetDestroyedOnly`（"目标已毁灭地区"）。
> 门禁 `DestructionMarkTests`（8 例，含"赢取后标志仍在计分区且恰好 -1 分"的端到端与"无目标地区不得瞎猜"的负例）。
>
> **仍未做的派生规则**（做 MSCQ02 / MSJZ03 时才需要）：「地区 4+ 时间标志 ⇒ 毁灭」的**持续规则**（登记表类，`Timing=Continuous`）、
> 「计分区 3 枚毁灭标志即获胜」、`JZ042` 的「把秘社牌替换为末日钟」。

<details><summary>原始需求（保留备查）</summary>

### ① 毁灭地区 / 已毁灭地区 —— 缺，**优先级最高**

涉及 **10 处**：JZ032（位于已毁灭地区获得［黑星］［黑星］＋声望）、JZ033（每个已毁灭地区减 2 费；进场对已毁灭地区所有角色 1 伤）、
JZ034（进场：牺牲另一个角色，然后毁灭本地区；死亡时在目标**已毁灭**地区放势力标志）、JZ036 血祭（放 X 个时间标志，然后若该地区有 4+ 则毁灭）、
JZ037 终焉（消灭所有角色/暗藏者/附属，**毁灭所有地区**）、JZ040 蚀刻头骨、JZ042 末日钟降临（替换秘社为末日钟）、
JZ067 失忆（无关，见 ⑨）、秘社 **MSCQ02 诺尔维隐修会**（开局毁灭地区三；有 4 个时间标志的地区毁灭；赢取已毁灭地区抓牌）、
秘社 **MSJZ03 末日钟**（计分区 3 枚毁灭标志获胜）。

需要的原语：
- `DestroyArea`（地区被毁灭的**状态**：翻面/置毁灭标志，且要有"已毁灭"判定谓词 `AreaIsDestroyed`）；
- 「地区上 4+ 时间标志 ⇒ 毁灭」是一条**持续规则**（登记表类，`Timing=Continuous`），不是一次性动作；
- 「已毁灭地区上不能放势力标志/不能赢取」等派生规则要一并定（`AreaManager` 已有赢取流程的钩子）。

</details>

### ② 秘社转变（Transform）—— ✅ **已落地（2026-11-09）**

> 用户口径：转变＝卡**直接变为另一张卡**（MSJZ02 → ZHMSJZ02），失去原来的效果、获得新的效果；**再次转变变回原来的卡**；
> **UI 上卡倒过来（悬浮 UI 也倒置）**。
>
> 落点：实例级双面账本 `CardInstance._baseTemplate / _transformTemplate / Template`、`ApplyTransform / RevertTransform`；
> `CardManager.TransformCard / RevertTransform`（保留 UID/归属/所在区/结附封印/标志/伤害，切换卡名/费用/子类别/领域/属性/效果）；
> 动作 `ActionVerb.TransformCard`（`Args[0]`＝`自身`/`目标`）；另一面定位 `BaseCardData.AlternateFormPath / AlternateFormUid`
> ＋ `Script/IO/CardTemplateLookup`；快照三件套 `ZoneCardRef.TemplateUid / BaseTemplateUid / IsTransformed`
> ＋ 客户端还原 `CardManager.RebuildFromRef`；UI 倒置 `CardUI.IsInverted` / `CouncilCardUI.IsInverted` /
> `CardLayoutHelper.IsInverted`（180° 与横置 90° **叠加**＝270°）/ 悬浮 `CardHoverPreview` 的 FlipH+FlipV。
> 门禁 `CardTransformTests`（11 例，含"再转一次变回原卡""无另一面不许乱转""快照还原""失败阻断『然后』段"）。
>
> ⚠ 与 `ActionVerb.TransformForm`（JC027/JC028 的**实例级形态覆盖**）是两件事，别互相改写。

<details><summary>原始需求（保留备查）</summary>

### ② 秘社转变（Transform）—— 缺

涉及 JZ020 秋日之歌（盛夏 → 凛冬）、JZ065 葛丽特和汉塞尔（封印 3+ 张时转变）、秘社 **MSJZ02 盛夏王廷**（操控 4+ 仙灵转变）。
需要：把秘社实例替换为另一张秘社牌（`RelatedCardUID` 已指向 `ZHMSJZ02 凛冬王廷`），并迁移其上的标志/封印。

</details>

### ③ 闪烁（Flicker）—— ✅ 已落地（2026-11-10 用户裁定＝串联）

卡文定义在 JZ005：「将该角色**翻面为暗藏者，然后现身至正面**」。涉及 JZ001、JZ003、JZ007（受结附角色闪烁时改收藏）、WM004。

**用户裁定（原话）**：

> ①「`SetCovert(true)` → `RevealCard` 串联即可，这个过程不是只有一次进程时机吗？变为暗藏者是不会发进场广播的。闪烁也会触发现身，因为版本号刷新，附属需要离场，指示物以及其他临时状态也都会刷新」
> ②「翻面有解释过，翻面是潜伏和现身的总和，翻面对于正面角色是潜伏，对于暗藏者是现身，并不冲突」

⇒ 本节原判「必须合成**一次**结算」**作废**。理由经代码核实：`SetCovert(true)` 走 `GameInitializer` 的
`CovertChanged` 分支，**只发 `OnLatent`，从不发 `EnterTrigger`**；唯一的进场广播来自 `RevealCard` 一处
⇒ 担心的"中间帧触发两次进场"根本不成立。中间态该发生的事**真实发生**（`OnLatent` 广播、版本号两次刷新、
附属被 `AttachmentRule.EnforceOnCovertChange` 消灭离场、指示物/伤害/临时授予在现身时重置、横置保留），
末尾照常触发现身（`UncoverTrigger`）。「翻面」是潜伏与现身的总称，不是第三种语义。

**实现**：动作原语 `ActionVerb.Flicker`（`Script/Data/Effects/EffectAction.cs` ＋ `EffectEngine.cs` 的
`case ActionVerb.Flicker`）。**做成一个动词而不是让卡写两条动作**——两条动作之间会插进"动作结算边界"，
且潜伏失败时 `MarkActionIneffective` 的 `_priorSegmentFailed` 会污染后续独立动作语义（「然后」段被误阻断）。
只对**角色**生效：附属/地区/秘社不行、暗藏者本身也不再是"角色"（对它用「现身」）；`IsFlipBlocked`（JC122 锁定标记）双向拦截整条。
**门禁**：`Script/Tests/JZFlickerTests.cs`（10 用例，含 4 个负例：省 `SetCovert` / 省 `RevealCard` / 去 `IsFlipBlocked` / 动词换成 `Uncover`）。
**首个消费者**：JZ005（`Cards/Effects/PlayerCards/JZ/JZ005_shanshuo.cs`）。

### ④ 「不能被响应」—— 原语已有，卡侧待接线（2026-11-12 复核）

JZ055 传奇落幕、JZ042 末日钟降临仍待卡侧制作，**不再缺原语**。旧说明把
`PlayTiming.NonResponsive` 解释成「本卡不能作为响应打出」，已被 2026-11-11 LC028 的用户裁定与实现覆盖：
堆叠中有该声明的卡未结算时，禁止打出与激活，触发不拦。
唯一判据 `TurnManager.IsStackLockedByNonResponsivePlay`，已接在 `PlayCard`、`ActivateEligibility`、
`EffectEngine.ActivateAbility`；守门见 `XQLCBugBatch2Tests` 的 LC028 用例。
后续写 JZ055 / JZ042 时沿用该通道，不另造 `CannotBeResponded` 同义字段。

### ④b 激活代价牺牲卡的引用 —— ✅ **已落地（2026-11-11·批 G）**

卡在它上面的：**JZ057-3**（骷髅纹身「若**所牺牲的是骷髅角色**，则你可以抓一张牌」）、
**JZ076-3**（大天狗纹身「若**所牺牲角色所在地区**上没有本方势力标志，则在该地区上放置一个本方势力标志」）。

现象：`EffectEngine.ActivateAbility` 的第 3.6 步是
`if (!PaySacrificeCost(source, data, sacrificeUid, out _)) return false;` ——
**`out _` 把"被牺牲的那一张"直接丢掉了**。代价在入堆叠前付清，效果在堆叠里才结算，
所以结算时既拿不到那张卡的实例，也没有它的子类别 / 所在地区快照。

两读法与取舍（**等用户拍板，不擅自实现**）：
- **读法 A｜只给"卡本身"**：把 `out` 值存成激活期的待用上下文（照 `_pendingPaidCounterX` 的
  "入堆叠时捕获、随堆栈项带走"先例），动作参数新增一个取值写法（如 `Args=[代价卡]` / `Args=[代价卡所在地区]`）。
  能覆盖 JZ076（要地区）与 JZ057（要子类别，需再配一条 `Condition` 谓词读同一个上下文）。
- **读法 B｜快照两个字段就够**：只把「所牺牲卡的子类别」与「其牺牲时所在地区」在付代价时快照进效果上下文
  （`SacrificedCostSubCategories` / `SacrificedCostArea`），卡侧用 `Condition` 谓词 + `PlaceToken` 的目的地写法读。
  实现更窄、语义更死，但对这两张卡够用，且不会让卡侧拿到实例去做别的事。

波及面：目前全库**只有 JZ057/JZ076 两条效果**需要它（`grep` 确认其他卡文的「若所牺牲的…」都是
"代价可选 / 代价补足"一类，不需要引用实例）。属**增量类**（新增字段+新取值写法，缺省路径逐字不变）。

> 处置建议：它只解锁 2 条效果，**优先级低于**「不能被响应」「迟缓」这两个成片缺口。
> 本轮先把 JZ057/JZ076 记成 `⛔ 阻塞`，不写半条（写半条＝卡能用但静默少做事，比不写更坏）。

#### ✅ 已落地（2026-11-11 批 G；用户裁定「上面需要的语义可以制作」后开工）

采用的是 **读法 A 的窄版**：只在来源卡上留痕**一个 UID**，其余全走既有快照字段 ——
既拿到实例（读法 A 的灵活性），又不引入"入堆叠上下文"这套新通道（读法 B 的窄实现）。

| 层 | 落点 | 说明 |
|---|---|---|
| 留痕 | `CardInstance.PaidSacrificeUid` | `ActivateAbility` 3.6 步 `out CardInstance sacrificedForCost` → 写回来源卡；语义＝**最近一次付牺牲代价**（不付此代价的发动**不清空**） |
| 解析 | `EffectEngine.ResolveSacrificedCard(source)` | `CM.GetInstance(PaidSacrificeUid)`；取不到 ⇒ `null`，调用方 **fail-closed**（不许回落 target/source） |
| 谓词①| `所牺牲角色具有类别`（`Param`＝类别，支持 `,` 任一） | 读 `SubCategoriesAtDeath` 快照，快照为空才回落实时 `HasSubCategory`（墓地里实时集合读不到"牺牲那一刻由别的纹身授予的类别"） |
| 谓词②| `所牺牲角色所在地区无本方势力标志` | 只否**本方**（=`source.ControllerId`）。⚠ **不可复用** `地区无势力标志`（那条是"双方都为 0"，敌占区会漏放——正是这张卡最该生效的场合） |
| 落点 | `ResolveTokenPlacementArea` 新增 `"所牺牲角色所在地区"` | 读被牺牲卡的 `LastDeathAreaUid`（死亡时点快照）；取不到 ⇒ 不放置 |

已接线：JZ057-3 尾巴（`Draw{"1"}` + `Optional=true` + 动作级 `RequirePredicate`）、JZ076-3 整条。
门禁 `JZCardBatchGTests` 6 例；4 处负例实测并还原（去留痕 / 落点改"自身" / 谓词改"双方都 0" / 类别谓词恒真）。

### ⑤ 副名（SubName）—— 缺筛选通道

JZ009（检索副名为"猛禽"战术小组且印刷费用 = X）、秘社 MSJZ01（构筑需 ≥15 张副名"猛禽"）。
现有 `DeckSearchFilter` 有 `子类别:` / `名称:` / `卡名:` / `组织:`，**没有**副名段；`CouncilRestriction` 也没有"按副名计张数"模式。

### ⑥ 迟缓（Sluggish）—— ✅ **已落地（2026-11-10·批 C）**

JZ049 蹒跚行尸（横置进场）、JZ017②（"所有本地区【死】角色**获得**迟缓"）＋ TK001 行尸 / WM011 / BQ099 同词条。

> **落点**：`KeywordEffects.Slow()`（持续效果，授予 `Keyword:迟缓`）＋ 唯一判据 `Script/Manager/SlowKeywordRule.cs`
> （`ShouldEnterTapped`：**模板固有**（`HasInherentKeyword`）∪ **运行期授予**（`HasKeyword`）**并联**，只对角色生效）。
> **时机唯一收口**＝`ZoneManager.MoveToArea`：`FireMoved` **之后**（那一步才重算光环 ⇒ JZ017② 的光环授予在
> 本卡进场那一帧就授得上）、`EnterTrigger` **之前**（进场触发看到的必须已是"横置"）。
> 争夺区→争夺区的机动不进该分支 ⇒ **不会重新横置**。
> 门禁 `JZCardBatchCTests.Test迟缓_进场即横置`（3 条判别：带迟缓即横、不带不横、机动不重复横）。
> ⚠ 仍缺的是 JZ017② 需要的**光环跨阵营 + 正向领域筛选**，见下方 ⑪。

### ⑦ 「只能打出在**城市**地区」—— ✅ **已可表达（2026-11-10 复核订正）**

JZ043 武装市民、JZ044 洛杉矶巡警、JZ045 警用直升机。
`EffectData.PlayAreaSubCategory`（写 `"城市"`）已有**打出侧唯一判据** `EffectEngine.IsLegalPlayAreaTarget(areaUid, tmpl)`：
`TurnManager.PlayCard` 的权威复检与免费打出的候选枚举都调它；候选侧同走 `AppendAreaCandidates` 的子类别筛选，
`CouncilLcBatch2Tests` 已有 `PlayAreaSubCategory == "城市"` 的断言。
⇒ **不是原语缺口**，写卡时声明该字段即可（原记「玩家卡打出限制没有对应字段」已过期）。

### ⑪ 光环的「跨阵营」与「正向领域筛选」—— 缺（2026-11-10 批 C 新发现）

JZ017② 月华独角兽「持续：**所有本地区**【死】角色获得迟缓」。
`EffectEngine.ApplyAura` 只遍历 `GetZoneCards(CardZone.AreaZone, source.ControllerId)`（**本方**），
`IsAuraTargetEligible` 也只有 `AuraFilterExcludeDomain`（**排除**某领域）与 `AuraRequiresNoDomain`
（"一个领域都没有"），**没有"含某领域"**。
⇒ 缺两件：`AuraAnyController`（跨阵营，卡文无"本方"限定就应含对手）与 `AuraRequireDomain`（正向领域）。
两者都是 `EffectData` 上的新字段（缺省＝旧行为），但会动到**已测**的光环集合枚举 ⇒ 需先报批。

### ⑫ 「离开墓地」事件 —— ✅ **已落地（2026-11-11 用户裁定"可以增加广播"）**

JZ053② 尸舞舒拉密兹「触发：每当一张角色牌**离开你的墓地**时，在目标地区生成一个行尸指示物角色」。

**发点＝`ZoneManager.RemoveFromAllZones`**（所有区域移动的**唯一出口**：进手牌/牌库/争夺区/附属区/
得分区都要先经它把卡从源桶摘掉），在此一处即全覆盖 —— 与 `MoveToGraveyard` 之于「进入墓地」同一思路；
逐入口打补丁必漏且漏了不报错。

配套：`EffectTiming/GameEvent.OnLeaveGraveyard` ＋ `TriggerRegistry.EventToTiming` 映射 ＋
`TriggerEmitPoints.LeaveGraveyard`。上下文里 `SourceZoneAtTrigger` 仍是 `Graveyard`
（此刻 `CurrentZone` 尚未落位），去向区走 `ExtraString`。**墓地 → 墓地（重排）不算离开**。

与 `OnCardLeft` 的分工：那个是"**场 → 非场**"（离场），本时机是"**墓地 → 任何区**"，互不覆盖。
"同时多张离开"沿用既有触发排序窗口（多张各自收集、由玩家排序），未新增口径。

解锁：JZ053-2。门禁 `JZCardBatchITests`；负例实测：去掉发点 ⇒ `TestJZ053_角色牌离开墓地生成行尸` 红。

### ⑫b 触发效果里的「**目标地区**」—— ✅ **已扩写（2026-11-11 用户裁定"可以扩写"）**

JZ034③ 主祭伊兹帕帕洛特「触发：每当另一个角色死亡时，在**目标已毁灭地区**上放置一个本方势力标志」。

两半都要改，只改一半会"能收集、不结算"：
1. **收集侧**：`TriggerRegistry.IsAreaTarget` 原先只有机动词条一条来源（`IsAreaTarget = isManeuver`）
   ⇒ 普通触发声明了地区目标也拿不到"选地区"这一步。改为
   `WantsAreaTarget(data)`＝`NeedsAreaTarget || Target.Kind==Area || Target.KindAlt==Area`；
   开不开窗仍由 `RequiresTarget = IsAreaTarget && NeedsSelection` 决定 ⇒ `NeedsSelection=false` 的
   "所有地区"类效果行为不变。
2. **结算侧**：`TurnManager.ResolveEntryTargetIsLost` 的 `Trigger` 分支把"带 `TargetCardUid`
   且 `NeedsSelection`"的条目一律当卡目标判丢失 —— 而触发条目的 `TargetCardUid` 是**触发上下文卡**
   （死掉那张／离开墓地那张），这些卡本身必然因死亡/离场 `BumpVersion` ⇒ 整条触发静默跳过。
   `NeedsSelection` 只说明"要选点什么"、不说明"选的是卡"：地区目标（`Kind/KindAlt == Area`）
   必须跳过卡目标丢失判定（与既有的 `PlayerTargetPool.IsPlayerSpec` 例外同一思路）。
   地区本身是否还在由各动作自行 fail-closed。

解锁：JZ034-3。门禁 `JZCardBatchITests`；负例实测：拆 1 ⇒ JZ034/JZ053 双红；拆 2 ⇒ 同样双红。

### ⑬ 结附于地区的附属参与「地区级静止规则」—— ✅ **已补（2026-11-10·批 C）**

JZ075 群众歇斯底里「持续：只要未横置，**受此结附的地区**略过调查对抗步骤」。
`EffectEngine.AreaSkipsCombat` 的 `_areaCombatSkips` 分支原先只认 `src.CurrentZone == AreaZone`
⇒ 结附在地区上的附属（`AttachedZone` 且 `AttachedTo == null`）永远不生效。
已加该分支（仍按 `ZoneDetailId` 匹配地区，**结附于角色**的附属不放行），争夺区路径逐字不变。
门禁 `JZCardBatchCTests.TestJZ075_未横置则略过调查`；回归 `P3SkipAreaCombatTests`/`P3TurnAreaCombatSkipTests` 全绿。

### ⑭ 「旁观者看**别人现身**」的时机 —— ✅ **已落地（2026-11-11·批 F）**

> **诊断纠偏（用户 2026-11-11 指出，已核实）**：这里**不缺广播**。
> `CardManager.RevealCard` 第 468 行 `_triggerEmitPoints?.UncoverTrigger(instance, ...)` 早就
> `Emit(GameEvent.UncoverTrigger, ctx)`，且 `ctx.SourceCard` ＝**现身的那张卡**——**任何卡都收得到**。
> 缺的是 `TriggerRegistry` **收集侧**的自身语义门禁（规则 1.6 `selfOnlyTiming` 含 `UncoverTrigger`
> ⇒ `card != ctx.SourceCard` 直接 `continue`）。所以要做的是**旁观者的监听逻辑**，
> **不是**再发一次广播。下文原始诊断里"缺时机"的部分是对的，"要新增 Emit"的读法是错的。

JZ029 锐齿颈环「触发：当一个**本方吸血鬼角色现身**时，你可以将锐齿颈环移回其拥有者手中」、
JZ023 血宴召集人「触发：当**另一个**本方吸血鬼角色**在本地区现身**时…」。

**落地方式（与 `EnterTriggerOther` 完全同构，广播侧一个字节没动）**：
1. `EffectTiming` 末尾新增 `UncoverTriggerOther`（**旁观现身**）；
2. `TriggerRegistry` 收集侧"每个事件可接受的时机集合"里放行：
   `!(evt == GameEvent.UncoverTrigger && data.Timing == EffectTiming.UncoverTriggerOther)`；
3. `selfOnlyTiming` **不含**新值 ⇒ 自动放行（`UncoverTrigger` 那一项原样保留，旧行为逐字不变）；
4. 事件卡筛选一律走收集层门禁：`EventCardFilter="子类别:吸血鬼"` ＋ `EventCardRelation="本方"`
   （「另一个」「本地区」另加 `EventCardExcludeSelf` / `EventCardSameAreaAsSelf`）。
   写进 `Condition` 会在结算时按玩家选定的目标重判 ⇒ 整条被 `ElseBranch` 吞掉。

白名单同步两处（否则新时机被审计判成"触发写成持续/非触发"）：
`JCEffectSelfAuditTests.TriggerTimings`、`XQLCCardTextAuditTests.IsTriggerTiming`。

门禁 `JZCardGapFillTests`（3 例）＋ 3 处负例实测：
去掉收集侧放行 ⇒ 旁观者收不到；去掉 `Relation="本方"` ⇒ 敌方吸血鬼误触发；
去掉 `Filter="子类别:吸血鬼"` ⇒ 非吸血鬼误触发。
⚠ 测试写法坑：`EffectData.Target` 缺省是 `new TargetSpec()` 而 `NeedsSelection` 缺省 **true**
⇒ 不需要目标的效果必须显式写 `Target = new TargetSpec { NeedsSelection = false }`，
否则收集到了也会在入栈前被判"无合法目标，跳过入栈"（静默不生效）。

### ⑮ 谓词「**敌方**赢得本地区对抗」—— ✅ **已补（2026-11-10·批 D）**

JZ013 迷梦窃贼「触发：当**敌方玩家**赢得**本地区**的调查对抗时，你抓一张牌」。
既有 `WinnerInSameArea` / `WinnerIsSelfInSameArea` 只能表达"（本方）在本地赢"
⇒ 新增 `EffectEngine.EvaluateCondition` 的 `case "WinnerIsEnemyInSameArea"`：
`EffectiveControllerId != 获胜方` ∧ `ZoneDetailId == 获胜地区`（与 `WinnerIsSelfInSameArea` 完全互补，
控制者口径同用有效控制者、地区口径同用 `ZoneDetailId`）。纯新增 case，既有谓词逐字不变。
门禁 `JZCardBatchDTests.TestJZ013_敌方赢得本地区调查才抓牌`（4 条边界）。

### ⑯ 「**动态防御力**」＋「转变后重注册新面持续效果」—— ✅ **已落地（2026-11-11 用户裁定）**

> **用户裁定原文**：「1、可以改，转变目前并没有经过任何测试，不属于之前规定的
> "不能修改任何测试通过的效果"」⇒ 两条都可以动，不再按"已测原语禁改"处理。

**① 动态防御力 → `StaticKind.DefenseSetByDynamic`**（`Param` ＝取值表达式，`Timing` **必须** `Static`）
- 求值写 `CardInstance.DynamicDefenseOverride`；`RebuildAttributeFields` 里基准优先级
  `动态 > PrintedDefenseOverride > 模板印刷值`，其上照常叠「防御」属性与「防御力标志」
  ⇒ 与 XQ007 圣水「成为1」同一口径（覆盖只换基准，±N 照旧生效）。
- 重算收口 `EffectEngine.RefreshDynamicDefense()`，**必须放在 `ReevaluatePrereqs` 的早退之前**
  （这类效果没有 `PrereqSpec`，夹尾部＝永不执行；与 DQ022【灵体】同一个坑）。
- fail-closed：表达式求值失败 ⇒ 复位 `-1`（回落印刷值）＋ `PrintErr`，**不按 0**
  （"算不出来"与"数量确实是 0"必须可区分，否则拼错表达式会静默把角色打到 0 防御并暴毙）。
- 取值语法沿用 `计数:` 表达式族，新增可选第 6 段**子类别过滤**
  （`计数:区域:争夺区:角色:自己:仙灵`，走 `HasSubCategory` 读**当前实际**类别）。

**② 转变后重注册新面**（三件事，缺一静默出错）
1. `CardTemplateLookup.LoadByPath` 补 `EnsureEffects` —— `ZH…` 转变面**不进卡索引**
   （`CardIndexBuilder.Build()` 当同一张卡投影跳过）⇒ 它的 `EffectDataList` 从来是空的；
2. `CardInstance.RefreshAfterTemplateChange` 一律走 `RebuildDomains/RebuildAttributeFields`
   —— 旧写法裸赋模板值会把已授予的「防御」属性/防御力标志/图标改写一并抹掉；
3. `AfterTemplateSwap` 钩子（`CardManager.CreateCardInstance` 装配）做
   「注销旧面 → 清 `StaticFlags` → 按新面重注册」，**且必须在 `OnStateChanged(Transformed)` 广播之前**。

⚠ 第 3 条的顺序是硬约束：广播会引到 `EffectEngine.ReevaluateAuras`，其尾部有"减防 ⇒ 补死亡判定"
（`RecheckDeathsAfterDefenseDrop`）。新面规则没到位时读到的是新面**印刷**防御 0 ⇒ 换面瞬间被自己的
0 防御判死；放到广播**之后**则卡已在墓地，`RegisterPersistent` 的区域门禁一条都挂不上（`flags=0`）。
负例实测：把钩子移到广播之后 ⇒ `TestJZ065` ＋ `TestZHJZ065` 双红。

解锁：JZ065 / ZHJZ065-1 / ZHJZ065-2 / JZ018-5 / JZ073-2 五条，门禁 `JZCardBatchHTests`（7 例）。

### ⑧ 费用减免族（"下一张 X 牌费用 -N" / "按已毁灭地区数减 N"）—— 部分缺

JZ015（秘社为盛夏王廷 ⇒ 仙灵牌 -2）、JZ021、JZ033（每个已毁灭地区 -2）、JZ042（每个已毁灭地区 -4 ＋ 移除 X 个时间标志减 X）、
JZ070（纹身）、JZ071（式神 -1）、秘社 MSJZ01（下一张装备附属 -1）。
已有 `ExtraCostKind`（横置/展示减费）与 `SorceryFreeCastRule`，但"**下一张**某类牌 -N"这类**持续折扣**没有统一收口。

### ⑨ 随机性动作

JZ025（目标玩家**随机**选一张手牌并封印）、JZ026（若资产区有【蓝蓝】则**随机**消灭印刷费用最低的敌方角色）、
JZ067（随机选一张手牌展示并置于牌库顶）。需要"随机挑候选"的统一入口（不能各卡自己 `Rng`）。

### ⑩ 封印态持续效果

JZ066（封印着本卡的地区**略过调查对抗**）、JZ063（**封印中**可当作在手牌正面打出）。
`ZoneScope` 有封印区的生效声明，但"地区略过对抗"需与秘社的 `GlobalAreaCombatSkip` 对齐（对抗名改成 `调查`）。

---

## 未分类（做的时候再判）

JZ016/JZ053/JZ060（生成指示物角色：仙灵斗士 TK006、行尸、梦魇 —— `ActionVerb.GenerateToken` **已真实现**
（`EffectEngine:4927 → ResolveGenerateToken`），且 `Cards/Data/PlayerCards/TK/` 已有 **TK001~013**
（含 TK005 梦魇、TK006 仙灵斗士）⇒ **不是缺口**，写卡直接引用模板即可）、
JZ018（防御力 = 本方仙灵角色数量；每个仙灵给［黑刀］［黑星］ —— 需要"按计数缩放防御力"的静态通道）、
JZ027（获得操控权直到离场）、JZ028（从牌库顶四张里找吸血鬼）、JZ035（牺牲全部宿主再放回原地区）、
JZ038（死亡触发额外触发一次）、JZ051（从牌库顶八张里找无名尸体）、JZ052（从墓地正面打出【死】角色）、
JZ056（选择类别后授予关键词）、JZ072（双方都不能从牌库寻找牌）、JZ073（防御力 = 地区本方势力标志数）。
