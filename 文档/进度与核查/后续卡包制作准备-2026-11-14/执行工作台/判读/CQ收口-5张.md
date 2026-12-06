# CQ 收口判读：剩 5 张（014／015／028／029／033）

> 2026-11-20。判读方式＝本项目《卡文落地十问》：①卡名/类别 ②打卡方式 ③时机 ④目标 ⑤前提
> ⑥数量与取值 ⑦动作与从属链 ⑧可见性 ⑨持续性/撤销 ⑩关键词与规则唯一来源。
> 结论只写"本轮判读出什么 / 为什么还不能开工"，**不预填通过**；正式状态见 `效果台账`。
>
> 本轮**只判读、不写代码**。所有"缺什么"都附带代码位置或原语工作台条目，便于核验；
> 凡判读中读出**语义歧义**的，一律进末尾「待裁定」，不自行拍定。

---

## 〇、结论先行

| 卡 | 能力单元 | 现在能开工的 | 卡住的 | 卡在哪 |
|---|---|---|---|---|
| CQ029 妖僧拉斯普京 | 4 | **整卡（2026-11-21 已交付）** | —（数据前置：`UniqueField` 未回填） | ③ 按 Q7 裁定落地；④⑤ 的"旁观进场时机"**早已存在**（`EnterTriggerOther`） |
| CQ028 咒欲之门 | 1 | **整卡（Q6 已裁定选法）** | — | 只缺"选两项可重复"（NP02-E）这**一个**原语 |
| CQ033 血肉之屋 | 2 | **整卡（2026-11-21 已交付）** | — | NP73（`EachPlayerPick` 第 6 种处置「封印」＋ `含附属;排除自身`）＋ NP74（`Win` 走完整赢取流程，结算期排队） |
| CQ014 盖罗涅的召令 | 2 | **整卡（2026-11-21 已交付）** | — | ①NP75（条件式墓地打出＋弃色牌额外费用）；②NP79（`GenerateToken` 的「分配地区」＋`Kind.AreaAllocation` 分配窗＋横置进场） |
| CQ015 元屠、阿鼻双剑 | 2 | **整卡（2026-11-21 已交付）** | — | NP76（代价对象＝授予源）＋NP77（同名动态参照／三区并集／上一条动作卡控制者）＋NP78（封印宿主落点＋多张） |

**一句话**：想让 CQ 全绿，先补 **13 个（去重后）原语缺口**，其中 CQ028 只差 1 个、CQ029 只差 2 个（且能先交 2 条），
CQ015 是五张里最重的（单卡 5 个缺口）。**11 条能力单元里现在就能开工的有 3 条：CQ028 整卡（Q6 已裁定）＋ CQ029①②。**

> **✅ 2026-11-21 更新（判读结论已被实测推翻两处，见下）**：
>  · CQ028 整卡已落地（NP02-E）；
>  · CQ029 整卡已落地 —— ③ 按 Q7 裁定（1:1 点数替代）实现，**④⑤ 并不缺"旁观进场时机"**：
>    `EffectTiming.EnterTriggerOther` 早在 XQ 批（2026-10-31）就落地，XG013 已用同款写法；
>    本节原判"没有这个时机"是**漏检**，原因见 §一 末尾的勘误段。
>  · CQ 余下三张（033／014／015）的缺口清单未受影响。
>
> **✅ 2026-11-21 晚（NP75–NP78 批次）**：
>  · CQ014① / CQ015 整卡已落地。CQ014 实际**只缺 3 件**（④条件式墓地打出／⑤弃色牌额外费用／⑦横置进场），
>    三件都在 NP75 一批做掉；原判读把 ⑥（多地区）也算进 ①，实际 ⑥ 属 ② 的 NP08-A/D。
>  · CQ015 的 5 个缺口里，⑩（授予整条能力）**并不缺**：`EffectGrant` 之外早有 `EffectData.GrantedAbility`
>    （K13 通道，JC019 在用）——本条与 ⑨ 同属**漏检**，原因相同：只查了 `EffectGrant.Kind` 的枚举，没查并列字段。
>
> **✅ 2026-11-21 深夜（NP79 批次）：CQ014② 已落地，CQ 包 5 张全绿。**
>  · ⑥「多目标地区数量位」**不需要**：卡文的「至多三个目标地区」与「至多三个指示物」由**同一次分配**表达
>    （每地区至少 1 个、合计 ≤3 ⇒ 地区数 ≤3 自动成立）。判读原写作「NP08-A＋NP08-D 两件」，
>    实际只需 **D（合计≤N 的地区分配窗）**，且形态与 `CurbRule` 的差别只有一处：**至多**而不是恰好。
>  · 因此 NP08 拆出的四小单里 **B（NP73）／C（NP75）／D（NP79）已完成，只剩 A**（「对每个目标地区各做一遍」这种
>    真正的多地区**目标**语义）——**当前无在排卡阻塞它**。

| 缺口（去重） | 阻塞谁 |
|---|---|
| ① 多模式**多选且可重复**（NP02-E） | CQ028 整卡（+ 旧欠 CQ020-4） |
| ② ~~`EachPlayerPick` 缺"封印到指定宿主"处置（含候选并集、排除来源自身）~~ ✅ NP73 | ~~CQ033①~~ |
| ③ ~~`ActionVerb.Win` 仍是 TODO（且须复用 `TryStartAreaWin` 全流程）~~ ✅ NP74 | ~~CQ033②~~ |
| ④ ~~条件式墓地打出（`PlayableFromGraveyard` 只有无条件 bool）~~ ✅ NP75 | ~~CQ014①~~（走 `PlayPermissionZone` 三件套，别扩 `PlayableFromGraveyard`） |
| ⑤ ~~"弃一张指定颜色的牌"作额外费用~~ ✅ NP75 | ~~CQ014①~~（`ExtraCostKind.DiscardColored`） |
| ⑥ ~~多目标地区数量位（NP08）~~ ✅ NP79（以「分配窗」替代） | ~~CQ014②~~ —— 只剩 NP08-**A**（多地区目标槽）无卡阻塞 |
| ⑦ ~~`GenerateToken` 的"横置进场"~~ ✅ NP75 | ~~CQ014②~~（`Args` 标志 `横置进场`，缺省不横置＝旧行为逐字不变） |
| ⑧ 忠诚需求**替代**（`ValidateLoyalty` 纯精确匹配） | CQ029③ → **已补**（`EffectData.LoyaltySubstitution`，2026-11-21） |
| ⑨ ~~旁观者型进场时机~~ | CQ029④⑤ —— **不成立**：`EnterTriggerOther` 既有（XG013 在用），本条是**漏检**，非缺口 |
| ⑩ ~~授予整条激活能力（NP38-A）~~ | CQ015② —— **不成立**：`EffectData.GrantedAbility`（K13）既存，JC019 在用，本条是**漏检** |
| ⑪ ~~代价"移回拥有者手中"~~ ✅ NP76 | ~~CQ015②~~（字面量既有，缺的是**对象**：`ActivateCostSubject=授予源`） |
| ⑫ ~~三区并集检索~~ ✅ NP77 | ~~CQ015②~~ |
| ⑬ ~~动态"同名"筛选段 ＋ 去向"封印"多张~~ ✅ NP77／NP78 | ~~CQ015②~~ |

---

## 一、CQ029 妖僧拉斯普京（4 条能力，可先交 2 条）

**卡文**：【隐秘】声望　【隐秘】传闻　持续：你所打出或付费现身的独有角色牌，可以用【绿】【红】或【紫】
来替代任意种类忠诚需求。　触发：当另一个本方独有角色进场时，妖僧拉斯普京和该角色获得屏障直到回合结束。

数据：角色，仙灵，费用 4，忠诚＝绿1＋红1＋紫1（三条 `ColorLoyaltyRequirements`），`IsUnique`（独有）。

> **台账 5 行 ＝ 4 个能力单元**：`CQ029-4` 与 `CQ029-5` 是同一条触发的两半
> （"当另一个本方独有角色进场时／妖僧拉斯普京和该角色获得屏障直到回合结束"被拆在相邻两行），
> 实现时是**一条** `EffectData`，别按两行写成两条触发（会双触发）。

| 问 | 结论 |
|---|---|
| CQ029-1／-2 打卡方式 | 两条是**持续**（不是触发）：标志在则词条在。**NP42 已放行**（`HasUnconditionalInherentKeyword` 已落地），写法与 CQ037 同款：`KeywordEffects.Renown()`／`KeywordEffects.Famous()`（`KeywordEffects.cs:542` / `583`）＋ `PrereqSpec = CouncilMark(隐秘,1)` |
| CQ029-1／-2 前提 | 卡文前缀位「【隐秘】」只修饰**紧邻的那个词条**（A11 口径）⇒ 两条各自挂前提，互不继承；`CQ029-3` 前面没有【隐秘】⇒ **无条件** |
| CQ029-3 时机 | 是**持续**许可，作用于**费用/忠诚校验期**，不是某个时点触发 |
| CQ029-3 前提 | "你所打出或**付费现身**的**独有**角色牌"三重限定：通道（打出＋现身）／牌面（独有）／替代源（绿红紫） |
| CQ029-4／-5 时机 | "当**另一个**本方独有角色**进场**时" —— **旁观者型**进场触发。**本判读原写"没有这个时机"是错的**：`EffectTiming.EnterTriggerOther` 早在 2026-10-31（XQ 批）就落地，与自身进场共用 `GameEvent.EnterTrigger` 广播，只在收集侧放行（`TriggerRegistry.cs:673-685`），并由 `EventCardFilter/EventCardRelation/EventCardExcludeSelf` 三件套筛；XG013「每当另一个本方邪教徒进场」即同款先例 |
| CQ029-4／-5 数量 | "妖僧拉斯普京**和该角色**"＝**两个**对象同时获得，屏障的期限是"直到回合结束" |
| ⑩ 唯一来源 | 屏障＝`TargetValidity`（只拦"被指定为目标"），`KeywordEffects.Barrier()`（`KeywordEffects.cs:366`）既有；"独有"＝`PlayerCardData.UniqueField` 非空（`DeckSearchFilter` 已有 `独有` 段，可直接写筛选） |

### 缺口（按能力分）

| 能力 | 状态 | 缺口 |
|---|---|---|
| CQ029-1【隐秘】声望 | **✅ 已交付** | 无。照 CQ037 写法：`ContinuousGrants{Keyword:声望}` ＋ `PrereqSpec=CouncilMark(隐秘,1)` |
| CQ029-2【隐秘】传闻 | **✅ 已交付** | 无。同上 |
| CQ029-3 忠诚替代 | **✅ 已交付（Q7 裁定 1:1）** | **原判"全库零通道"仍准确**（当时 `ValidateLoyalty` 是纯精确匹配），但**结论已推进**：2026-11-21 用户裁定「1:1 点数替代，可以用比较近似的逻辑运算，例如需要 3 黄的角色，资产区绿红紫黄的资产数量加起来 ≥3 即可」⇒ 新增 `EffectData.LoyaltySubstitution`（`LoyaltySubstitutionSpec`），查询链 `EffectEngine.GetLoyaltySubstitutions` → `PlayerManager.CanPayLoyalty(channel)` → `ValidateLoyalty` 三参重载。⚠ 真实卡生效仍缺**数据**：`UniqueField` 全库仅 JC 包 31/135 回填（CQ 包 0/39） |
| CQ029-4／-5 触发获屏障 | **✅ 已交付** | **不缺原语**：`EnterTriggerOther` 已存在（先例 XG013，2026-10-31 落地）。原判把它当"缺旁观进场时机"是**漏检** —— 当时只查了 `EnterTrigger` 的自身语义门禁，没继续查同族的 `*Other` 变体。落地＝`EnterTriggerOther` ＋ 三件套门禁 ＋ 两条 `Gain{屏障,1,自身／触发卡}`（后者需给 `ApplyGain` 补「触发卡」分支，与 PlaceCounter/Seal 同口径） |

> **提醒（仍然有效）**：`CQ029-4／-5` 的"排除自身"**不能**靠 `CanTargetSelf`／`VersionSkipsSelf` 敷衍 —— 那两个是**目标收集**侧的排除，
> 这里是**触发收集**侧，必须用 `EventCardExcludeSelf`（`MatchesEventCardGate` 第一道判据）：自己进场时不能自己触发自己。
>
> **勘误（2026-11-21）**：本节原先的三条"卡住"结论里，两条（③ 的可行性、④⑤ 的时机）都在用户给出裁定后**当场被推翻**。
> 教训：判读"缺什么"时，除了查主通道（`EnterTrigger`），还要 grep 同族的 `*Other` 变体与 `EventCard*` 门禁字段 —— 本项目
> 的"旁观语义"是靠在**收集侧**放行既有广播实现的，不新增 `GameEvent`，所以只看事件枚举会得出"不存在"的错误结论。

---

## 二、CQ028 咒欲之门（整卡只差一个原语）

**卡文**：行动：**选择两项，你可以重复选择同一项**：
·将你牌库顶的六张牌置于你的墓地。
·选择目标地区，将你墓地中印刷费用小于或等于2的目标角色牌放置进场，并置于该地区。
·目标角色获得-1防御力直到回合结束。
·抓一张牌。

数据：法术／空间／诅咒，方碑序列，费用 4，忠诚【紫】4。

| 问 | 结论 |
|---|---|
| ② 打卡方式 | 事务卡 `Timing = OnSorceryCast`（打出即结算） |
| ⑥ 数量 | **"选择两项"＋"可以重复选择同一项"** ＝ 多选且**不去重**（同一条可以选两次）。这与现有 `EffectData.Modes` 是**两种结构** |
| ⑦ 动作链 | 四个分支的动作原语**全部已有**：①`MillTopToGraveyard{"6"}`（秘社批次已有）②`PutToArea`（目标＝墓地角色牌，`TargetKind.Graveyard` ＋ 筛选`费用<=2`；落点＝targetAreaId）③`Gain{"防御","-1","目标"}` ＋ `Duration=UntilEndOfTurn` ④`Draw{"1"}` |
| ④ 目标 | 分支②要"目标地区"＋"墓地里的目标角色牌"；分支③要"目标角色"。**目标在选完模式之后才知道要选什么** —— 这是"两段式选目标" |
| ⑧ 可见性 | "将你牌库顶的六张牌置于你的墓地"＝**不展示**（内部移动，非公开）；分支②的"放置进场"是公开的 |
| ⑨ 持续 | 分支③的 -1 防御是**直到回合结束**（`Duration`），不是常驻 |

### 缺口

**只有一个：NP02-E（"选两项可重复"）**，但它在工作台上是"**仅立工单未实施**"（原消费者写的是 CQ020-4）。

为什么现有 `Modes` 顶不了：
- `EffectData.Modes` → `EffectMode{Label, CardText, Target, Actions}`，玩家选一个，结果落成**单个** `StackEntry.ModeIndex`（`int`）；
- 语义是"**选择一项**"，选完就定死，既不能选两次，也不能两条都执行；
- 若要"选两项可重复"，`ModeIndex` 这个单下标字段本身就不够表达（需要 `ModeIndices` 列表或"分两阶段各选一次"）。

**落地建议（判读层面，不是拍板）**：不改 `ModeIndex` 的既有语义（它被堆叠区卡文显示、
`EffectDisplayText`、`SecretPlanRule.FaceDownModeIndex` 等消费），另立一条"多模式选择"声明
（如 `ModePickCount = 2` ＋ `ModePickRepeatable = true`），把选中的下标列表平行落在 `StackEntry` 上。
这样旧卡一行不动。

> **✅ 已落地（2026-11-21）**：照上面的建议实现了，**但多走了一步** ——
> 光有"下标列表"还不够：`EffectMode.Target` 只有一格，而分支②要"目标地区 ＋ 墓地角色牌"**两个**锁定目标。
> 最终形态是 `EffectMode.Effect`（子效果，可声明 `TargetSlots`/`SequentialSlots`）＋ `StackEntry.ModePicks`（下标＋按槽目标）
> ＋ 逐项独立结算。实现细节与三个踩坑点见 `执行记录` 的「NP02-E」一节；台账 CQ028-1 已记 ✅。

---

## 三、CQ033 血肉之屋（两条能力，各缺一个原语）

**卡文**：准备步骤强制触发：每位玩家各选择一个其所操控的角色或附属并将其封印在血肉之屋上。
（不能选择血肉之屋自身）　结束步骤强制触发：若你的隐秘等级高于敌方玩家，且有七张或更多牌封印在
血肉之屋上，你赢得本地区。

数据：角色／梦魇，梦境行者，费用 5，忠诚＝紫1＋领域【死亡】2，防御 2，战力 1。

| 问 | 结论 |
|---|---|
| ③ 时机 | ①准备步骤＝`OnTurnStarted`（先例 CQ034／JC055）；②结束步骤＝`OnTurnEnded`。两条都是**强制触发**（`Forced = true`，不问"是否发动"） |
| ④ 目标 | ①不是"一个目标"而是**每位玩家各自选一个自己的**（`EachPlayerPick` 家族）；候选＝"其所操控的角色**或**附属"，**且排除血肉之屋自身** |
| ⑦ 动作链 | ①的处置＝**封印在本卡上**（宿主＝来源卡）；②的处置＝**赢得本地区** |
| ⑤ 前提 | ②的两重条件**都已可写**：隐秘等级比较＝`EvaluateCondition` 既有 `"隐秘等级高于敌方玩家"`（`EffectEngine.cs:10633`，收口 `CouncilMarks.SecretLevelHigher`）；封印牌数＝`计数:封印牌:自身`（`EffectValueResolver.cs:314`） |
| ⑥ 数量 | "**七张或更多**"＝阈值比较（≥7） |
| ⑧ 可见性 | 封印是公开状态（`OnSealed` 广播带宿主 UID） |
| ⑨ 持续 | 两段都是**每回合重复**的强制触发（不是一次性） |

### 缺口

> **✅ 2026-11-21 已全部落地**（NP73 / NP74）。两处实测修正：
> ① 的并集**不能**用 `类别:角色;类别:附属`（`DeckSearchFilter` 段间 AND ⇒ 永久零候选），只能由「两个桶」表达；
> ② 的 `Win` **不是**补个 case——`TryStartAreaWin` 第一行 `!IsEmpty ⇒ return`，结算期直接调会被**静默丢弃**，
> 必须「登记请求 ＋ 堆叠清空后冲刷」。
> 顺带修一处真缺陷：附属转封印时 `IsAttached` 未随 `AttachedTo` 一起清（`ZoneManager` D49）。

**①卡在两处**：

1. **`EachPlayerPick` 没有"封印"处置**。现有处置只有四种：`回手`（缺省）／`翻面`／`进场`／`入手`
   （`LandEachPlayerPick`，`EffectEngine.cs:12604`）；
   另有一个未文档化的前缀 `创伤:N`。**没有"封印到指定宿主"**。
2. **候选收集会漏掉附属、也不会排除自身**。`CollectEachPlayerPickCandidates`（`EffectEngine.cs:12564`）
   在 `zone == 争夺区` 时有一行硬编码 `if (c.IsAttached) continue;`（第 12592 行）——
   **附属走 `AttachedZone`、根本不在 `_area`**，所以"角色或附属"这个并集拿不到附属；
   同时它对"排除来源自身"没有任何参数（`ExcludeTargetCard` 是 `UnsealToArea` 的字段，不是这条通道的）。

> **不要**改用 `SacrificeChoice` 蒙混：那条通道的处置固定是"牺牲→死亡"，与"封印"是两件事
> （封印不移入墓地、不算死亡、不触发死亡时机）。这也正是 `SacrificeCost` 不能复用的同一类边界。

**②卡在一处**：**`ActionVerb.Win` 是 TODO**。

```
EffectEngine.cs:6178    case ActionVerb.Win:
EffectEngine.cs:6179        GD.Print($"[EffectEngine] {action.Verb} TODO：执行器待实现");
```

而"赢得本地区"在本项目里**不是一句赋值**，它要走 `AreaManager.TryStartAreaWin` →
`StackEntry{Kind=AreaWon}` 入栈 → 广播 `OnAreaWon`（赢取触发）→ `ResolveAreaWon` 四步流程
（先手获行动权／计分／区内卡归位／换新地区）。`grep` 确认 `TryStartAreaWin` 目前**只有规则层调用**
（对抗结算后判达标），**没有任何效果侧入口**。所以这里要补的不是"把地区归属改一下"，
而是"给效果侧一个合法的赢取入口"，且必须复用同一套流程（否则赢取触发、计分、换地区全部走样）。

---

## 四、CQ014 盖罗涅的召令（两条能力，各缺一组原语）

**卡文**：持续：若你操控名为盖罗涅的角色，你可以**从墓地中打出**盖罗涅的召令，如同其在你手中一样，
但需要**弃一张【红】牌**作为额外费用。
行动：在**至多三个目标地区**上生成**至多三个**邪教徒角色指示物，令这些角色**横置进场**。

数据：法术／异界，鸣钟教派，费用 3，忠诚【红】2。

| 问 | 结论 |
|---|---|
| ① 卡名/类别 | 事务卡（`CategoryFlag = 2`）。注意：它**不是**持续在场的东西 —— 卡文①的"持续"是**印在卡上的许可条款**，卡在墓地时生效 |
| ② 打卡方式 | ①＝**墓地行动计划**（不是触发、不是激活）；②＝事务卡的"行动"能力 |
| ⑤ 前提（①） | "若你操控名为**盖罗涅**的角色" —— 按**卡名**判定的场上有无，不是按子类别/组织 |
| ⑥ 数量（②） | "至多三个目标地区" × "至多三个邪教徒" —— **两个"至多三"的关系卡文没写死**（见待裁定） |
| ⑦ 动作链（②） | `GenerateToken{TK008_xiejiaotu, N, 地区}`（模板已存在，`CategoryFlag = 33 = Token|Character`）＋ **横置进场** |
| ⑩ 唯一来源 | 邪教徒指示物＝`TK008_xiejiaotu.tres`（已存在，别新建） |

### 缺口

**①卡在两处**：
1. **`PlayableFromGraveyard` 是无条件的 `bool`**（`PlayerCardData.cs:220`），没有"若你操控名为 X 的角色"
   这种**条件下放行**。现全库只有 JC085 一张声明它，且是无条件。
2. **`ExtraCostKind` 没有"弃一张指定颜色的牌"**。现有成员：`SacrificeCharacter`／`SacrificeAsset`／
   `RevealHandCards`／`PayTargetCost`／`ConditionalDiscount`／`TapAnySubCategory`／`TapOneSubCategory`／
   `SacrificeMany`／`DynamicDiscount`／`PayFixedMana`（`EffectData.cs:903-982`）——
   最近的是 `RevealHandCards`（**展示**不是弃）与 `TapOneSubCategory`（**横置**角色不是弃牌）。

> 卡文"**如同其在你手中一样**"这句是**语义补充**，不是新能力：它排除"墓地打出要额外做什么"的想象，
> 就是走 `PlayCard` 的正常流程（费用照付、忠诚照验、可被响应），**别为它单独造一条通道**。

**②卡在两处**：
1. **多目标地区**：`TargetSpec` 是**单目标**声明（`TargetKind.Area` ＋ `NeedsSelection`），没有"至多 N 个地区"的数量位；
   `NeedsAreaTarget` 也是单地区。这正是 **NP08（多地区／多对象分配）**——工作台上仍是"未确定"。
2. **`GenerateToken` 没有"横置进场"**。`ResolveGenerateToken`（`EffectEngine.cs:7257`）只做
   `MoveToAttachedZone` / `MoveToArea`，全程不碰 `SetTapped`。而"横置进场"在别的通道是有先例的
   （`EachPlayerPick` 的 `创伤:N` 前缀说明处置串是可扩展的），但指示物生成这条路没有。

> **✅ 已交付（NP75·2026-11-21）**
>  · ① 的两处缺口都按**既有通道**补齐，没有另造：条件式墓地打出走 `PlayPermissionZone="墓地"`
>    ＋`PlayPermissionSelfOnly`＋`PrereqSpec.ControlsNamedCharacter`（`PlayableFromGraveyard` 是无条件 bool，表达不了"若…"，
>    **不要**扩它）；弃色牌走新成员 `ExtraCostKind.DiscardColored`（＋`DiscardColor`／`OnlyWhenSourceZone`）。
>  · ⑦ 横置进场＝`GenerateToken` 的 `Args` 标志 `横置进场`（不塞 `Args[3]`：那是"结附/角色"的落点声明，
>    两者可能同时出现）。**实测**：生成后 `SetTapped(true)` 即可，不额外广播"被横置"。
>  · ② **仍未落地**：⑥ 多地区目标 ＋ 分配窗＝NP08-A/D，独立批次。卡文「合计≤3」按 Q1 走遏制（`CurbRule`）形态。
>  · 一条实测校正：`ExtraCostKind` 判据必须**同时**喂给选择窗（`NeedsExtraCostRevealChoice`）与权威校验，
>    两处各判一遍会分叉——CQ014 手牌打出时不该弹窗，只有入了实例参数的版本才判得出。

---

## 五、CQ015 元屠、阿鼻双剑（五张里最重：单卡 5 个缺口）

**卡文**：结附于目标角色　持续：受此结附的角色获得［黑刀］［黑刀］和创伤2，并获得
"行动，横置，将元屠、阿鼻双剑移回其拥有者手中：消灭目标角色，然后从其操控者的牌库、手牌和墓地中
寻找至多三张同名的角色牌，将这些牌封印在本方秘社上，然后令该玩家洗牌。"的能力。

数据：武器／装备／圣物，昆仑，费用 6，领域【鲜血】4，`CategoryFlag = 4`（附属）。

| 问 | 结论 |
|---|---|
| ② 打卡方式 | 前缀「结附于目标角色」＝`TargetKind.Character` ＋ 结附规则（标准写法，先例很多） |
| ⑥ 数量 | ［黑刀］**×2**（不是 ×1）、创伤 **2**、**至多三张**同名 |
| ⑩ 唯一来源（黑刀/创伤） | 黑刀＝能力图标（`EffectGrant{Kind="Icon", Value="黑刀", Amount=2}`，先例 CQ001）；创伤＝**标志**（`Counters` 里的真标志，先例 `CQ035`：`Gain{"创伤","2","自身"}`）——**A14 口径**：图标标志折进 `Counters`，但**卡文写"标志"才用 `PlaceCounter`**，这里写"创伤2"⇒ 走 `Gain` |
| ⑦ 动作链（授予的能力） | **冒号前＝代价**（行动／横置／移回拥有者手中），**冒号后＝效果**（消灭目标角色 → 三区找同名角色牌封印本方秘社 → 洗牌） |
| ⑧ 可见性 | 检索是"寻找"（私密挑选）；封印落点是**本方秘社**（公开状态） |
| ⑨ 持续 | 授予是**持续**（受结附期间成立，解附即失）；授予出来的能力是**激活能力**（`AttachmentActivated`） |

### 缺口（5 个，逐条）

| # | 缺口 | 证据 |
|---|---|---|
| 1 | **嵌套能力授予**（把一整个 `EffectData` 授给宿主） | `EffectGrant` 只有三种 `Kind`：`Keyword`／`Icon`／`Attribute`（`EffectData.cs:1841-1849`），**没有 "Ability"**。→ **NP38-A**，工作台"未确定" |
| 2 | **代价＝"横置 ＋ 移回拥有者手中"** | `ActivateCondition` 只有两条字面量：`"横置本角色"`（`EffectEngine.cs:18400`）与 `"牺牲本角色"`／`"牺牲本卡"`（`18415`）。**没有"移回手中"这个代价**。而且本卡是**附属**，`"横置本角色"` 对附属是否成立也要一并确认（`SetTapped` 对附属有没有意义） |
| 3 | **三区检索**（牌库＋手牌＋墓地） | `Search` 的 `Args[3]` 范围只认 `牌库`／`牌库顶:N`／`牌库顶:N|M:条件`／`墓地`／`牌库或墓地`（`EffectAction.cs:346-350` 文档）。**没有三区并集** |
| 4 | **"同名"筛选（相对目标角色）** | `DeckSearchFilter` 有 `独有` 段、有 `卡名:xxx` 段（**字面卡名**），但没有"与某个对象同名"的**动态**筛选。`卡名:xxx` 不能顶替（作者不知道玩家会选哪个目标角色） |
| 5 | **去向"封印"多张** | `ResolveSearch` 的收尾有硬降级：`if (dest == "结附" || dest == "封印" || dest == "牌库顶") { wantCount = 1; }`（`EffectEngine.cs:8262-8267`）⇒ "至多三张…封印"会被压成 1 张 |

> **✅ 已交付（NP76／NP77／NP78·2026-11-21，一批做完）**：
> · ⑩ **不成立**——`EffectData.GrantedAbility` 是既存通道（K13，JC019 在用），`EffectGrant.Kind` 的枚举只是另一条姊妹通道；
> · ⑪ 字面量早已存在，真正缺的是**代价对象**：`ActivateCostSubject="授予源"`（按 source 会把**宿主**移回手牌）；
> · ⑫ 范围新增 `牌库,手牌,墓地`（三区并集）；检索者新增 `上一条动作卡控制者`；
> · ⑬ 筛选新增 `同名` 动态段（参照＝`_lastActionCard`，即刚被消灭的那个角色）；去向「封印」新增宿主落点
>   `本方秘社`／`目标拥有者的秘社`，且**宿主由卡文写死时不再压成 1 张**。
> 一条实测结论：被消灭的那张**自己也在墓地、`同名` 对它自己成立**，因此"至多三张"会把目标本体也封进去
> （卡文没有排除它）；守门用例已按此断言。

> **顺序建议**：这 5 个缺口里，2／3／4／5 是**同一段动作链上的连续阻塞**——只要有一个不通，
> 整条授予出来的能力就是空壳。所以 CQ015 不宜"先接一半"，应作为**一个独立批次**整体推进
> （预计 1 个 NP38-A 工单 ＋ 1 个"检索扩区"小单 ＋ 1 个"同名筛选"小单 ＋ 1 个"封印多张"小单）。

---

## 六、语义裁定（2026-11-21 用户裁定 Q1–Q7）

> 七问全部裁定完毕，本节**取代**原先的"待裁定"清单。裁定即实现口径，后续开工不再回问；
> 只有真正实现时发现"裁定与规则层冲突"才回问，且要带冲突证据。

| # | 卡 | 问题 | **裁定** | 落到哪个原语 |
|---|---|---|---|---|
| Q1 | CQ014② | 两个"至多三"是合计还是每地区？ | **合计 ≤3**：三个目标地区上生成**总共至多三个**邪教徒，玩家自行分配；**分配窗口照遏制（`CurbRule`）的形态做** | NP08-A 多地区目标 ＋ NP08-D 分配窗（新增，结构对称 `CurbRule.DeterministicPlan/Apply`） |
| Q2 | CQ014① | "弃一张【红】牌"弃哪个区域、要不要展示？ | **手牌**；**不展示** —— "弃掉的自然是红的"，无需让对手确认颜色 | `ExtraCostKind` 新成员只带"颜色"一个参数，**不带展示开关** |
| Q3 | CQ015② | "从其操控者…同名"的"其"指谁？ | **被消灭的目标角色**（"同名"＝与目标角色同名） | "同名"筛选段的参照对象 ＝ 上一条动作的产物，**不是**宿主 |
| Q4 | CQ015② | "封印在本方秘社上"的"本方"是谁？ | **发动者的秘社**（本卡控制者） | 宿主解析走 source 控制者 |
| Q5 | CQ033② | "你赢得本地区"走完整流程还是简化？ | **走完整流程**（入 `AreaWon` 堆叠、广播赢取触发、计分、区内卡归位、换新地区） | `ActionVerb.Win` 复用 `TryStartAreaWin`，**不许**直接改归属字段 |
| Q6 | CQ028 | 选两项是一次性勾选还是逐个弹？ | **一次选两个，但取目标串行**：选第一个 → 若该项要目标就先取目标 → 再选第二个 → 取目标；**结算按顺序执行，其中一项丢目标不影响另一项** | NP02-E：`ModePickCount=2` ＋ 可重复；目标**按项**存；结算"逐项独立"（与 `SequentialSlots` 同一口径） |
| Q7 | CQ029③ | 忠诚替代是 1:1 还是"有色即可"？ | **1:1 点数替代**（2026-11-21 用户补充裁定）：可以用比较近似的逻辑运算，"需要 3 黄的角色，资产区绿红紫黄的资产数量加起来 ≥3 即可" | `EffectData.LoyaltySubstitution` → `PlayerCardData.ValidateLoyalty` 三参重载（先本色自顶、缺口吃替代池；池＝绿红紫**剩余**点数） |

> **Q6 与既有口径的关系**：`EffectData.SequentialSlots` 的注释里已写着用户 2026-11-20 的口径
> 「两个取对象效果如果丢失对象不影响剩余效果结算」（`EffectData.cs:2804` 起）。Q6 把同一条口径
> 扩到"多模式"上 ⇒ **结算层不需要新语义**，只需要新的"选择与落点"（选两次、按项存目标）。
> 这条决定了 NP02-E 的实现边界：不要去改 `MultiTargetSlots.Validate`／`MarkActionIneffective` 那套。


## 七、机器证据（本轮判读引用到的代码事实）

| 事实 | 位置 |
|---|---|
| `PlayableFromGraveyard` 无条件 bool | `Script/Data/Cards/PlayerCardData.cs:220` |
| `ExtraCostKind` 现有 10 个成员，无"弃色牌" | `Script/Data/Effects/EffectData.cs:903-982` |
| `EffectGrant` 只有 Keyword/Icon/Attribute | `Script/Data/Effects/EffectData.cs:1841-1849` |
| `ActivateCondition` 只认"横置本角色"／"牺牲本角色|本卡" | `Script/Manager/EffectEngine.cs:18400` / `18415` |
| `ActionVerb.Win` 是 TODO | `Script/Manager/EffectEngine.cs:6178-6179` |
| `EachPlayerPick` 处置只有 回手/翻面/进场/入手（+未文档化的 `创伤:N`） | `Script/Manager/EffectEngine.cs:12604` 起 |
| `EachPlayerPick` 候选硬排除 `IsAttached` | `Script/Manager/EffectEngine.cs:12592` |
| `Search` 去向"封印"多张被硬降为 1 | `Script/Manager/EffectEngine.cs:8262-8267` |
| `Search` 范围无"三区并集" | `Script/Data/Effects/EffectAction.cs:346-350` |
| `ValidateLoyalty` 纯精确匹配，无替代位 | `Script/Data/Cards/PlayerCardData.cs`（2026-11-21 起：同文件新增三参重载，旧两参签名保留并转发；精确匹配体抽成 `SatisfiesLoyaltyExactly`） |
| `EnterTriggerOther`＝旁观进场时机**已存在** | `Script/Data/Effects/EffectData.cs:219`；放行点 `TriggerRegistry.cs:673-685`；先例卡 `XG013` |
| `计数:封印牌:自身` 已有 | `Script/Manager/EffectValueResolver.cs:314` |
| `隐秘等级高于敌方玩家` 谓词已有 | `Script/Manager/EffectEngine.cs:10633`（收口 `CouncilMarks.SecretLevelHigher`） |
| `OnSealedOther`＝旁观封印时机先例 | `Script/Data/Effects/EffectData.cs:341`；分流在 `TriggerRegistry.cs:685` |
| `TK008_xiejiaotu` 已存在（`CategoryFlag=33`） | `Cards/Data/PlayerCards/TK/TK008_xiejiaotu.tres` |
| `Modes`/`ModeIndex` 是单下标（"选择一项"） | `Script/Data/Effects/EffectData.cs:2826`；`Script/Manager/EffectEngine.cs:878` |

---

## 八、推进顺序（Q1–Q7 已于 2026-11-21 裁定，本节即为排期）

> 裁定后重排：**CQ028 只需一个原语就整卡闭环**，所以它排在 CQ029 之前——
> 半张卡（CQ029 只有 2/4 单元，③ 被 Q7 延后）不进台账“✅”，交了也不算收口。

1. **CQ028**（差 1 个原语，Q6 已给足形态）—— ✅ **已交付（2026-11-21，NP02-E）**。
2. **CQ029 整卡**（③ 按 Q7 的 1:1 裁定、④⑤ 复用既有 `EnterTriggerOther`）—— ✅ **已交付（2026-11-21）**；
   台账五行 `✅ 已核查`。待办只剩**数据批次**：`UniqueField` 回填（全库仅 JC 31/135，CQ 0/39）。
3. **CQ033**（差 2 个原语）—— ✅ **已交付（2026-11-21，NP73＋NP74）**；台账两行 `✅ 已核查`。
   实测修正：`Win` **不是**补个 case——`TryStartAreaWin` 第一行 `!IsEmpty ⇒ return`，结算期直接调会被静默丢弃，
   必须「登记请求 ＋ 堆叠清空后冲刷」；`EachPlayerPick` 的并集也**不能**写成 `类别:角色;类别:附属`（段间 AND）。
   顺带修：附属转封印时 `IsAttached` 未清（`ZoneManager` D49）。
4. **CQ014**（差 3 个）—— ① ✅ **已交付（2026-11-21，NP75）**：条件式墓地打出 ＋ 弃色牌额外费用 ＋ 横置进场，台账 CQ014-1 `✅ 已核查`。
   ② 仍 `⛔ 阻塞`：多地区目标 ＋ 分配窗＝**NP08-A/D**，独立批次。
5. **CQ015**（差 5 个）—— ✅ **已交付（2026-11-21，NP76＋NP77＋NP78 一批做完）**，台账 CQ015-1/-2 `✅ 已核查`。
   ⑩「嵌套能力授予」是**漏检**（`EffectData.GrantedAbility` 既存）。

CQ 包收口状态：028／029／033／014①／015 已交付；**只剩 CQ014②**（NP08-A/D）一处待补。
