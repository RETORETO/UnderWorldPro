# 玩家卡效果台账 · LC 包

> **一行 = 一条效果**。「状态」列是唯一真相源，门禁测试 `EffectLedgerAuditTests` 会读它交叉校验。
> 本文件由 `python 工具/生成效果台账.py --write --pkg=LC` 生成；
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

- 卡：**30** 张，效果条目：**66** 条
- ➖ 非效果 2 ｜ ⬜ 未开始 0 ｜ 🟡 已接线 0 ｜ ✅ 已核查 64 ｜ ⛔ 阻塞 0
- 待拆分可疑切分：**0** 条（备注列带 `⚠待拆分`，人工修文字即可）

| # | 卡号 卡名 | 效果（卡面原文） | 状态 | 实现位置 | 单测 | 备注 |
|---|---|---|---|---|---|---|
| LC001-1 | LC001 西比尔 | 持续：你可以随时检视你的牌库顶牌。 | ✅ 已核查 | LC001_xibier.cs | LCCardBatchB4Tests | 静态授权 `StaticKind.AllowInspectOwnDeckTop`（同 `CovertInspectRule` 范式）；快照走独立字段 `DeckTopReveal` 按座位下发，牌库桶仍全占位；暗藏者不授权 |
| LC002-1 | LC002 程安国，“黄雀” | 威名 | ✅ 已核查 | LC002_chenganguohuangque.cs | LCCardBatchBTests | — |
| LC002-2 | LC002 程安国，“黄雀” | [前缀] 隐匿 | ✅ 已核查 | LC002_chenganguohuangque.cs | LCCardBatchBTests | — |
| LC002-3 | LC002 程安国，“黄雀” | 创伤袭击1 | ✅ 已核查 | LC002_chenganguohuangque.cs | LCCardBatchB4Tests | 「创伤袭击1」＝造成**创伤**的袭击1（用户 2026-11-07 口径，不是创伤1+袭击1）；`KeywordEffects.TraumaStrike(1)` |
| LC002-4 | LC002 程安国，“黄雀” | 触发：当一个印刷费用大于或等于5的敌方角色进入本地区时，若程安国，“黄雀”在暗藏者状态，你可以令其现身，且不需支付其费用，但仍需满足其忠诚需求。 | ✅ 已核查 | LC002_chenganguohuangque.cs | LCCardBatchB4Tests | 免付费现身但**仍查忠诚**；新增 `EventCardSameAreaAsSelf`（收集期本地区门禁）＋ `UncoverRequiresLoyalty`（收集/结算两处同源判据） |
| LC003-1 | LC003 希妲·克伦泽，“渡鸦” | [前缀] 撤回 | ✅ 已核查 | LC003_xidakelunzeduya.cs | LC003_xidakelunzeduya.cs | LCCardBatchATests |
| LC003-2 | LC003 希妲·克伦泽，“渡鸦” | 行动，横置：另一个副名为“猛禽”战术小组的目标角色获得机动直到回合结束。 | ✅ 已核查 | LC003_xidakelunzeduya.cs | LC003_xidakelunzeduya.cs | LCCardBatchATests |
| LC004-1 | LC004 卡德兰大王 | [前缀] 领袖 混乱 | ✅ 已核查 | LC004_kadelandawang.cs | LCCardBatchB4Tests | `KeywordEffects.Leader()` ＋ `KeywordEffects.Confusion()`（模板层授予，进场那一帧可读） |
| LC004-2 | LC004 卡德兰大王 | 进场强制触发：每位玩家各弃一张手牌，然后各牺牲一个角色，一个附属，一个暗藏者和一个资产。 | ✅ 已核查 | LC004_kadelandawang.cs | LCCardBatchB4Tests | 进场强制；四个牺牲动作标 `ThenDependent`（『然后』只表顺序，无手牌可弃不阻断） |
| LC005-1 | LC005 教堂执事 | [前缀] 公开 声望 | ✅ 已核查 | LC005_jiaotangzhishi.cs | SCN-LC005-PUBLIC-DEPLOY / SCN-LC005-RENOWN-EVENT | R119。公开令秘密派遣被拒且不扣费，未横置时可按声望规则获得势力。 |
| LC005-2 | LC005 教堂执事 | 进场触发：若你的资产区具有【圣】，则在本地区的另一个目标角色上放置一个+1防御力标志。 | ✅ 已核查 | LC005_jiaotangzhishi.cs | SCN-LC005-ENTER-LOYALTY / LCCardBatchATests | R21、R125。实际进场收集时需圣，入栈后失去忠诚不阻止结算。 |
| LC006-1 | LC006 瓦尔德修士 | 触发：当瓦尔德修士受到创伤时，抓两张牌。 | ✅ 已核查 | LC006_waerdexiushi.cs | LCCardBatchB5Tests | `EffectTiming.OnTrauma`（自身语义）；伤害唯一收口写完立刻广播 |
| LC007-1 | LC007 先人魂魄 | [前缀] 灵体 | ✅ 已核查 | LC007_xianrenhunpo.cs | LCCardBatchBTests | `KeywordEffects.Spirit()` |
| LC007-2 | LC007 先人魂魄 | 护卫1 | ✅ 已核查 | LC007_xianrenhunpo.cs | LCCardBatchB5Tests | `KeywordEffects.Guard(1)`；第 3 条（反弹创伤）已于批B5 落地，本卡作为**普通护卫**参与 `GuardAllocationRule` 的判据集合 |
| LC007-3 | LC007 先人魂魄 | 触发：当先人魂魄受到伤害时，对本地区的另一个目标角色造成等量的创伤。 | ✅ 已核查 | LC007_xianrenhunpo.cs | LCCardBatchB5Tests | `OnDamaged` ＋ `ValueExpr=事件数量` 供「等量」；创伤不广播 OnDamaged（无自激链） |
| LC008-1 | LC008 破除 | 额外费用：横置任意数量的本方僧侣，你每横置一个僧侣，破除所需的费用就减少1。 | ✅ 已核查 | LC008_pochu.cs | LCCardBatchB4Tests | `ExtraCostKind.TapAnySubCategory`：弹窗多选本方僧侣，每横置一个减 1 费 |
| LC008-2 | LC008 破除 | 快速行动：消灭目标非人类且非天使角色。 | ✅ 已核查 | LC008_pochu.cs | LCCardBatchB2Tests | 目标筛选走 `Filter="!子类别:人类;!子类别:天使"`（段间 AND） |
| LC009-1 | LC009 辟邪十字架 | [前缀] 结附于目标角色 额外费用：若结附的目标是僧侣角色，则辟邪十字架的所需费用减少2。 | ✅ 已核查 | LC009_bixieshizijia.cs | LCCardBatchB4Tests | `ExtraCostKind.ConditionalDiscount`：读**打出时已选目标**（不延后绑定） |
| LC009-2 | LC009 辟邪十字架 | 触发：当受此结附的角色死亡时，你可以将该角色移回场上，置于其之前所在的地区并横置。 | ✅ 已核查 | LC009_bixieshizijia.cs | LCCardBatchB4Tests | `EventCardIsAttachHost` ＋ `MoveToZone{…,死亡地}` 回到宿主死亡时所在地区 |
| LC010-1 | LC010 圣公会教堂 | [前缀] 结附于目标地区 | ✅ 已核查 | LC010_shenggonghuijiaotang.cs | LCCardBatchB2Tests | — |
| LC010-2 | LC010 圣公会教堂 | 持续：所有位于本地区的本方僧侣角色获得+1防御力。 | ✅ 已核查 | LC010_shenggonghuijiaotang.cs | LCCardBatchB2Tests | — |
| LC010-3 | LC010 圣公会教堂 | 行动，横置，横置一个本地区的本方僧侣角色：选择本地区的目标角色，移除该角色上的一个创伤标志。预测1。 | ✅ 已核查 | LC010_shenggonghuijiaotang.cs | LCCardBatchB2Tests | 代价「横置一个本地区本方僧侣」走 `CardCostSpec.LocalZoneOnly` + `CostAction=Tap` |
| LC011-1 | LC011 荒野长老 | 触发：当你赢得荒野长老所参与的调查对抗后，略过本地区的战斗对抗步骤。 | ✅ 已核查 | LC011_huangyezhanglao.cs | LCCardBatchB3Tests | 动作版 `SkipAreaCombat{"战斗"}`（`TimedMod` 本回合），**不是** `StaticKind.SkipAreaCombat`（那会变成永远不打仗）；判定用谓词 `WinnerIsSelfInSameAreaWithSelfParticipating` |
| LC011-2 | LC011 荒野长老 | 持续：若荒野长老位于黄昏地区，则其获得屏障。 | ✅ 已核查 | LC011_huangyezhanglao.cs | LCCardBatchB2Tests | 前提 `PrereqKind.AreaHasSubCategory{Param="黄昏"}` |
| LC012-1 | LC012 阿瓦隆隐士 | 快速行动，横置：本地区的另一个目标本方角色获得+1防御力直到回合结束。 | ✅ 已核查 | LC012_awalongyinshi.cs | LC012_awalongyinshi.cs | LCCardBatchATests |
| LC013-1 | LC013 远古先祖的回应 | 快速行动：预测1，抓一张牌，威胁进度-1。你可以将远古先祖的回应封印于目标黄昏地区上。 | ✅ 已核查 | LC013_yuanguxianzudehuiying.cs | LCCardBatchB4Tests | `PlayAreaSubCategory=黄昏` ＋ `Seal{自身,目标地区}`；「威胁进度-1」战役专用按 FAQ 省略 |
| LC013-2 | LC013 远古先祖的回应 | [FAQ] FAQ： ◆威胁进度-1为洛城惊变战役模式专用，在对战中此能力无法生效。 | ➖ 非效果 | LC013_yuanguxianzudehuiying.cs | — | — |
| LC014-1 | LC014 米达伦 | [前缀] 灵体 唯一 | ✅ 已核查 | LC014_midalun.cs | LCCardBatchB3Tests | — |
| LC014-2 | LC014 米达伦 | [前缀] 屏障 | ✅ 已核查 | LC014_midalun.cs | LCCardBatchB3Tests | — |
| LC014-3 | LC014 米达伦 | 手牌 | ✅ 已核查 | LC014_midalun.cs | LCCardBatchB4Tests | 「手牌」是下一条手牌行动能力的**生效区限定**，不是独立效果（随 LC014-4 一起落地） |
| LC014-4 | LC014 米达伦 | 行动，先兆（从手中展示此牌），2：本回合中，防止目标【圣贤】角色将受到的所有伤害。该能力只能在准备步骤发动且每回合只能发动一次。 | ✅ 已核查 | LC014_midalun.cs | LCCardBatchB4Tests | `OmenReveal`（发动成功才展示）＋ 准备步骤白名单 ＋ 每回合一次 ＋ 圣贤筛选 |
| LC015-1 | LC015 莲月合一 | [前缀] 结附于本方秘社 唯一 永恒 | ✅ 已核查 | LC015_lianyueheyi.cs | LCCardBatchB7Tests | 结附＝卡级 `TargetRules{Council+Friendly}`（同 JC009/012/033）；唯一＝`.tres` 的 `IsUnique`（构筑收口 `DeckCopyLimit`）；永恒＝`StaticKind.Eternal`，**替代式**收口在 `ZoneManager.MoveToGraveyard`（进墓地唯一出口），只保护「已置入场中」 |
| LC015-2 | LC015 莲月合一 | [前缀] 屏障 | ✅ 已核查 | LC015_lianyueheyi.cs | LCCardBatchB7Tests | `KeywordEffects.Barrier()` ＋ `Scope=AttachTarget`（结附于秘社，不在争夺区） |
| LC015-3 | LC015 莲月合一 | 进场强制触发：将名为江莲和名为江月的本方角色封印在莲月合一上。 | ✅ 已核查 | LC015_lianyueheyi.cs | LCCardBatchB7Tests | `EnterTrigger` ＋ `Forced=true`（两条封印效果共用这一前缀） |
| LC015-4 | LC015 莲月合一 | 持续：若江莲封印在其上，你所打出的法术牌和阴牌不需要支付费用，也不需符合忠诚需求。 | ✅ 已核查 | LC015_lianyueheyi.cs | LCCardBatchB7Tests | 一张效果只有一个 `TargetSpec` ⇒ **拆两条**（`CardName` 各锁一个卡名，`AllAreas` 因本卡无地区）；找不到某一张只跳过它自己那一段 |
| LC015-5 | LC015 莲月合一 | 准备步骤触发：若江月封印在其上，将你墓地中的所有法术牌和阴牌置于你的手中。 | ✅ 已核查 | LC015_lianyueheyi.cs | LCCardBatchB7Tests | `StaticKind.FreeCastSpellAndShadow` ＋ 静态纯函数 `SorceryFreeCastRule`，消费点 `TurnManager.PlayCard`（`freePlay` 通道 ＋ 仅本判定生效的 `skipLoyalty`）；**两项同时免**（与 LC002④「免付费但仍需忠诚」相反） |
| LC015-6 | LC015 莲月合一 | [FAQ] FAQ： ◆莲月合一的唯一关键词代表此卡在构筑中只可放入一张。 ◆莲月合一的永恒关键词代表若此卡已置入场中，不会因任何能力置入墓地，（但此卡在堆叠中可被抹除现实指定） | ✅ 已核查 | LC015_lianyueheyi.cs | LCCardBatchB7Tests | `OnTurnStarted`（准备步骤）＋ 新谓词 `封印有` ＋ 新动词 `TakeAllMatchingFromGraveyard{子类别:法术,阴, 自己}`（先快照再逐张回手，0 张合法） |
| LC016-1 | LC016 江月 | 创伤2 | ✅ 已核查 | LC016_jiangyue.cs | LCCardBatchBTests | — |
| LC016-2 | LC016 江月 | 准备步骤触发：从你的牌库中寻找一张法术或阴牌，将该牌置于你的墓地，然后洗牌。在目标地区上放置一个本方势力标志。 | ✅ 已核查 | LC016_jiangyue.cs | LCCardBatchBTests | `Search` 新增去向 `"墓地"`（`ApplySearchDestination` 的 `case "墓地"`） |
| LC017-1 | LC017 江莲 | [前缀] 屏障 | ✅ 已核查 | LC017_jianglian.cs | LC017_jianglian.cs | LCCardBatchATests |
| LC017-2 | LC017 江莲 | 准备步骤触发：将一张你墓地中的法术牌或阴牌封印在江莲上，然后预测1。 | ✅ 已核查 | LC017_jianglian.cs | LC017_jianglian.cs | LCCardBatchATests |
| LC018-1 | LC018 防暴构装体，九 | 【帷幕守望】秘社限定 唯一 | ✅ 已核查 | LC018_fangbaogouzhuangtijiu.cs | LCCardBatchBTests | — |
| LC018-2 | LC018 防暴构装体，九 | 持续：若其上结附有武器，则防暴构装体，九获得创伤3。 | ✅ 已核查 | LC018_fangbaogouzhuangtijiu.cs | LCCardBatchBTests | 用布尔前提 `PrereqKind.HasAttachedSub{Param="武器"}`，**不叠加**（多把武器仍是 +3）；漏写成 `ScaleExpr` 会变成每武器 +3 |
| LC018-3 | LC018 防暴构装体，九 | 死亡触发：若你的资产区具有【心心】，则对本地区的所有角色造成1点伤害。 | ✅ 已核查 | LC018_fangbaogouzhuangtijiu.cs | LCCardBatchBTests | 死亡触发 `OnCardDied` + `EventCardMustBeSelf` + `DomainLoyaltyAtLeast{"心,2"}` |
| LC019-1 | LC019 外科医生 | [前缀] 公开 | ✅ 已核查 | LC019_waikeyisheng.cs | LC019_waikeyisheng.cs | LCCardBatchATests |
| LC019-2 | LC019 外科医生 | 行动2：选择本地区的目标角色，移除该角色上的所有创伤标志。 | ✅ 已核查 | LC019_waikeyisheng.cs | LC019_waikeyisheng.cs | LCCardBatchATests |
| LC020-1 | LC020 心理咨询师 | 进场触发：选择本地区的目标角色，移除该角色上的所有创伤标志。 | ✅ 已核查 | LC020_xinlizixunshi.cs | LC020_xinlizixunshi.cs | LCCardBatchATests |
| LC021-1 | LC021 称职的保镖 | [前缀] 公开 | ✅ 已核查 | LC021_chenzhidebaobiao.cs | LCCardBatchBTests | — |
| LC021-2 | LC021 称职的保镖 | 护卫1 | ✅ 已核查 | LC021_chenzhidebaobiao.cs | LCCardBatchBTests | — |
| LC022-1 | LC022 退役军人 | [前缀] 公开 | ✅ 已核查 | LC022_tuiyijunren.cs | LCCardBatchBTests | — |
| LC022-2 | LC022 退役军人 | 护卫1 | ✅ 已核查 | LC022_tuiyijunren.cs | LCCardBatchBTests | — |
| LC023-1 | LC023 安格鲁，“荆棘” | 现身触发：横置安格鲁，“荆棘”和本地区的目标角色。 | ✅ 已核查 | LC023_angelujingji.cs | LC023_angelujingji.cs | LCCardBatchATests |
| LC024-1 | LC024 林中女巫 | 进场触发：预测2，然后抓一张牌。 | ✅ 已核查 | LC024_linzhongnvwu.cs | LC024_linzhongnvwu.cs | LCCardBatchATests |
| LC025-1 | LC025 白银匕首 | [前缀] 结附于目标人类角色 | ✅ 已核查 | LC025_baiyinbishou.cs | LCCardBatchBTests | `TargetRule` 限定 `CurrentSubCategory="人类"` |
| LC025-2 | LC025 白银匕首 | 持续：受此结附的角色获得［黑刀］和创伤1。 | ✅ 已核查 | LC025_baiyinbishou.cs | LCCardBatchBTests | 三通道：`Icon:黑刀` + `Attribute:战斗` + `Attribute:创伤`；黑刀必须**两条都写**（只写 Icon 则数值不生效） |
| LC026-1 | LC026 莫洛托夫鸡尾酒 | [前缀] 结附于目标本方人类角色 | ✅ 已核查 | LC026_moluotuofujiweijiu.cs | LCCardBatchB3Tests | — |
| LC026-2 | LC026 莫洛托夫鸡尾酒 | 行动1，牺牲莫洛托夫鸡尾酒：横置受此结附的角色，然后对本地区的目标角色造成1点创伤。 墓地 | ✅ 已核查 | LC026_moluotuofujiweijiu.cs | LCCardBatchB3Tests | `Tap{"结附宿主"}` 横置的是宿主不是本卡；`DealDamage{"1","创伤"}` 走 `ThenDependent` |
| LC026-3 | LC026 莫洛托夫鸡尾酒 | 行动1，横置一个名为无知路人的本方角色：将莫洛托夫鸡尾酒从本方墓地移回你的手中。 | ✅ 已核查 | LC026_moluotuofujiweijiu.cs | LCCardBatchB4Tests | `Scope=Graveyard` ＋ `ActivateEligibility.HasGraveyardScopedActivation`（候选/双击入口） |
| LC027-1 | LC027 狙击 | [前缀] 非资产 | ✅ 已核查 | LC027_juji.cs | LC027_juji.cs | LCCardBatchATests |
| LC027-2 | LC027 狙击 | 行动：对目标角色造成1点创伤。 | ✅ 已核查 | LC027_juji.cs | LC027_juji.cs | LCCardBatchATests |
| LC028-1 | LC028 刑讯 | [前缀] 非资产 刑讯不能被响应。 | ✅ 已核查 | LC028_xingxun.cs | LC028_xingxun.cs | LCCardBatchATests |
| LC028-2 | LC028 刑讯 | 行动：消灭目标暗藏者。 | ✅ 已核查 | LC028_xingxun.cs | LC028_xingxun.cs | LCCardBatchATests |
| LC029-1 | LC029 组织营救 | 快速行动：选择一项： ·将目标本方角色移回其拥有者手上。 ·你获得【名誉点】【名誉点】。 | ✅ 已核查 | LC029_zuzhiyingjiu.cs | LCCardBatchB4Tests | 两项都做（2026-11-08 口径变更：**名誉点现为对战资源**，＝本方秘社上的指示物）。`Modes` 两项：①移回**拥有者**手上（目标限本方）；②`PlaceCounter{名誉点,2,己方秘社}`。卡级 `Target`/`Actions` 保留为模式1 ⇒ `modeIndex=-1` 旧路径逐字不变 |
| LC029-2 | LC029 组织营救 | [FAQ] FAQ： ◆组织营救的二能力获得2名誉点，此能力为洛城惊变战役模式专用，在对战中仅能为洛杉矶警察局秘社提供作用。 | ➖ 非效果 | LC029_zuzhiyingjiu.cs | — | FAQ 段，非效果。⚠「战役专用」一句已被用户 2026-11-08 口径推翻（名誉点＝对战资源，放在秘社上的指示物） |
| LC030-1 | LC030 J·罗伯茨，“海雕” | 护卫2 | ✅ 已核查 | LC030_Jluobocihaidiao.cs | LCCardBatchBTests | — |
| LC030-2 | LC030 J·罗伯茨，“海雕” | 持续：每有一个武器附属结附于其上，J·罗伯茨就获得［黑刀］和1防御力。 | ✅ 已核查 | LC030_Jluobocihaidiao.cs | LCCardBatchBTests | 线性缩放 `ScaleExpr="计数:结附附属:武器:自身"`（每有一个武器 +1，与 LC018 的布尔前提相反） |
