# 玩家卡效果台账 · JC 包

> **一行 = 一条效果**。「状态」列是唯一真相源，门禁测试 `EffectLedgerAuditTests` 会读它交叉校验。
> 本文件由 `python 工具/生成效果台账.py --write --pkg=JC` 生成；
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

- 卡：**135** 张，效果条目：**262** 条
- ➖ 非效果 18 ｜ ⬜ 未开始 0 ｜ 🟡 已接线 0 ｜ ✅ 已核查 244 ｜ ⛔ 阻塞 0
- 待拆分可疑切分：**0** 条（备注列带 `⚠待拆分`，人工修文字即可）

| # | 卡号 卡名 | 效果（卡面原文） | 状态 | 实现位置 | 单测 | 备注 |
|---|---|---|---|---|---|---|
| JC001-1 | JC001 通灵猫头鹰 | [前缀] 不能被装备结附 | ✅ 已核查 | JC001_tonglingmaotouying.cs | JcAdmissionATests | SCN-JC-ADMIT-NO-GEAR 仅拒绝被装备结附，合格的非装备仍可指定。 |
| JC001-2 | JC001 通灵猫头鹰 | 持续：若你的资产区具有【心心】，则通灵猫头鹰获得［白眼］。 | ✅ 已核查 | JC001_tonglingmaotouying.cs | JcAdmissionATests | SCN-JC-ADMIT-DOMAIN 资产区至少两心时获得一白眼，降至一心收回。 |
| JC002-1 | JC002 巨石阵看护人 | 现身触发：横置本地区的目标角色。 | ✅ 已核查 | JC002_jushizhenkanhuren.cs | JcAdmissionATests | SCN-JC-ADMIT-002 仅现身可横置本地区目标角色，正面进场不触发，外区不入选。 |
| JC003-1 | JC003 帷幕护卫 | 快速行动2，横置：横置目标角色或暗藏者。 | ✅ 已核查 | JC003_weimuhuwei.cs | JcAdmissionATests | SCN-JC-ADMIT-003 快速支付二费并横置自身，可跨区横置角色或暗藏者，允许指定自身。 |
| JC004-1 | JC004 力场法师 | 进场触发：选择本地区的目标角色。横置该角色。若该角色已横置，则改为将其移回其拥有者手上。 | ✅ 已核查 | JC004_lichangfashi.cs | P3ConditionalBranchTests | SCN-JC-ADMIT-004 进场指定本区角色含自己，未横置时横置，已横置则改回拥有者手牌。 |
| JC005-1 | JC005 裂解术 | 快速行动：消灭目标结附于角色的附属。若你的资产区具有【心】，则改为消灭目标附属。 | ✅ 已核查 | JC005_liejieshu.cs | JcAdmissionATests | SCN-JC-ADMIT-005 无心仅可指定附在角色上的附属，有心可指定任意附属，合法宣告后失去心仍消灭原目标。 |
| JC006-1 | JC006 逆转异界之门 | 快速行动：将目标具有魔法领域图标的角色移回其拥有者手上。 | ✅ 已核查 | JC006_nizhuanyijiezhimen.cs | JcAdmissionATests | SCN-JC-ADMIT-006 只将具有魔法领域图标的目标角色移回拥有者手中，易主不改变回手席位。 |
| JC007-1 | JC007 常春藤派学者 | 进场触发：从你的牌库中寻找一张印刷费用小于或等于2的法术或书籍牌，展示该牌后置于你的手中，然后洗牌。 | ✅ 已核查 | JC007_changchuntengpaixuezhe.cs | P2SearchCardsTests | SCN-JC-ADMIT-007 进场检索本方牌库，限印刷费用至多二的法术或书籍，展示并入手，开始检索即使无匹配仍洗牌。 |
| JC008-1 | JC008 灵能激发 | 快速行动：本回合中，目标角色获得+1防御力和［黑刀］。 | ✅ 已核查 | JC008_lingnengjifa.cs | P3PhaseGateTests | SCN-JC-ADMIT-008 快速使目标角色本回合加一防御及一黑刀，到期回收，分配战斗伤害阶段不可打出。 |
| JC008-2 | JC008 灵能激发 | [FAQ] FAQ： ◆灵能激发的快速行动能力不能在分配战斗伤害阶段使用。 | ➖ 非效果 | JC008_lingnengjifa.cs | P3PhaseGateTests | SCN-JC-ADMIT-008 FAQ，分配战斗伤害阶段不能打出本快速事务，同行动阶段正例对照。 |
| JC009-1 | JC009 远东六号科研所 | [前缀] 结附于本方秘社 | ✅ 已核查 | JC009_yuandongliuhaokeyansuo.cs | JcAdmissionATests | SCN-JC-ADMIT-COUNCIL 只附本方秘社，敌方秘社不入选，打出后核宿主。 |
| JC009-2 | JC009 远东六号科研所 | 进场触发：将目标角色封印在远东六号科研所上，然后遏制1。 | ✅ 已核查 | JC009_yuandongliuhaokeyansuo.cs | JcAdmissionATests、P3ActionOutcomeTests | SCN-JC-ADMIT-009、SCN-JC-ADMIT-COUNCIL 只结附本方秘社，进场选角色封印在自身，封印成功才遏制一。 |
| JC009-3 | JC009 远东六号科研所 | [FAQ] FAQ： ◆远东六号科研所进场时，你可以选择一个角色，把该角色封印在远东六号科研所上。被封印的角色离场，且牌面视作空白。当远东六号科研所离场时，被封印的角色牌移回其拥有者手上， ◆远东六号科研所的触发能力，如果未能成功将一个角色封印在其上，则之后的遏制1 能力无法结算。 | ➖ 非效果 | JC009_yuandongliuhaokeyansuo.cs | JcAdmissionATests、P3ActionOutcomeTests | SCN-JC-ADMIT-009 FAQ，封印失败不遏制，成功后宿主离场将原角色交还拥有者。 |
| JC010-1 | JC010 青手费南迪尔 | [前缀] 领袖 灵体 | ✅ 已核查 | JC010_qingshoufeinandier.cs | JcAdmissionATests | SCN-JC-ADMIT-LEADER、SCN-JC-ADMIT-010 同时具有领袖和灵体，受同方领袖上限及灵体战斗伤害规则约束。 |
| JC010-2 | JC010 青手费南迪尔 | 快速行动，横置：消灭目标已横置的角色。 | ✅ 已核查 | JC010_qingshoufeinandier.cs | JcAdmissionATests | SCN-JC-ADMIT-010 快速横置自身消灭目标已横置角色，未横置者不得选且不支付。 |
| JC011-1 | JC011 德莫斯提尼，大魔法师 | [前缀] 领袖 声望 | ✅ 已核查 | JC011_demositinidamofashi.cs | JcAdmissionATests | SCN-JC-ADMIT-LEADER、SCN-JC-ADMIT-RENOWN 领袖与声望分别校验。与同方其他领袖共用名额，势力对抗结束仅未横置者贡献一枚标志。 |
| JC011-2 | JC011 德莫斯提尼，大魔法师 | 现身触发：横置所有位于本地区的敌方角色。 | ✅ 已核查 | JC011_demositinidamofashi.cs | P3MassTests | SCN-JC-ADMIT-011-TAP 现身可横置本地区全部敌方角色，不影响本方及其他地区角色。 |
| JC012-1 | JC012 帷幕守望徽记 | [前缀] 结附于本方秘社 | ✅ 已核查 | JC012_weimushouwanghuiji.cs | JcAdmissionATests | SCN-JC-ADMIT-COUNCIL 徽记可打出至本方秘社，不能指定对手秘社。 |
| JC012-2 | JC012 帷幕守望徽记 | 快速行动，横置：本回合中你下一张正面打出或翻面的【帷幕守望】牌的所需费用减少1。 | ✅ 已核查 | JC012_weimushouwanghuiji.cs | BtCostChannelTests、JcAdmissionATests | SCN-JC-ADMIT-012-REBATE、SCN-JC-ADMIT-COUNCIL 仅附本方秘社，快速横置使本回合下一张帷幕守望正面打出或现身少一费，两通道共享一次。 |
| JC012-3 | JC012 帷幕守望徽记 | 快速行动1，横置，牺牲帷幕守望徽记：横置目标角色。 | ✅ 已核查 | JC012_weimushouwanghuiji.cs | JC012Tests、JcAdmissionATests | SCN-JC-ADMIT-012-TAP、SCN-JC-ADMIT-012-RESOLVE 快速支付一费并横置、牺牲徽记，结算横置目标角色，费用不足不可发动。 |
| JC013-1 | JC013 貘 | [前缀] 灵体 不能被装备结附 | ✅ 已核查 | JC013_mo.cs | RuleManagementScenarioGapTests | R164 A13 · [裁定与预期](../规则契约/JC待裁定-2026-12-12.md) |
| JC013-2 | JC013 貘 | 行动，牺牲貘：横置目标角色或附属，然后消灭该角色或附属上封印的所有牌。 | ✅ 已核查 | JC013_mo.cs | JcSecondATests、P3DestroyOnTargetTests、RuleManagementScenarioGapTests | R156 A01 · [裁定与预期](../规则契约/JC待裁定-2026-12-12.md) |
| JC014-1 | JC014 公路骑士 | 公开（该角色不能被秘密派遣为暗藏者） 机动（在对抗阶段开始时，你可以将该角色移动至另一个地区。） | ✅ 已核查 | JC014_gongluqishi.cs | JcAdmissionATests | SCN-JC-ADMIT-014-PUBLIC、SCN-JC-ADMIT-MANEUVER 公开阻止秘密派遣且不扣费，机动在对抗开始前入栈并移到另一地区。 |
| JC015-1 | JC015 驱魔人 | 行动，横置，牺牲驱魔人：消灭目标非人类且印刷费用大于或等于3的敌方角色。 | ✅ 已核查 | JC015_qumoren.cs | JcSecondATests | R157 A02 · [裁定与预期](../规则契约/JC待裁定-2026-12-12.md) |
| JC016-1 | JC016 执行部精锐 | [前缀] 撤回 杀伤1 | ✅ 已核查 | JC016_zhixingbujingrui.cs | P3KeywordsTests、JcAdmissionATests | SCN-JC-ADMIT-016-WITHDRAW、SCN-JC-ADMIT-016-DAMAGE 赢取地区时撤回手牌。杀伤一仅在有效参战时加一点分配伤害。 |
| JC016-2 | JC016 执行部精锐 | 持续：若所在的地区没有敌方角色，执行部精锐就获得［白眼］［黑星］。 | ✅ 已核查 | JC016_zhixingbujingrui.cs | JcRulingATests | R140 A03 · [裁定与预期](../规则契约/JC待裁定-2026-12-12.md) |
| JC017-1 | JC017 除咒师 | 进场触发：消灭目标角色上的所有敌方附属。本回合中，该角色获得屏障。（屏障角色不能成为敌方卡牌或能力的目标。） | ✅ 已核查 | JC017_chuzhoushi.cs | P3DestroyOnTargetTests | SCN-JC-ADMIT-017 进场可跨区选角色，仅消灭其上的敌方附属，空集合也授予该角色本回合屏障。 |
| JC018-1 | JC018 魔刃传人 | 持续：你的资产区内每有一个【心】，魔刃传人就获得一个［黑刀］。 | ✅ 已核查 | JC018_morenchuanren.cs | JcAdmissionATests | SCN-JC-ADMIT-DOMAIN 资产区每一心提供一黑刀，随资产进入及离开增减。 |
| JC018-2 | JC018 魔刃传人 | 威名：当你在一场战斗中获胜时，在该地区放置一个势力标记。 | ✅ 已核查 | JC018_morenchuanren.cs | JCBugfixBatch2Tests、JcAdmissionATests | SCN-JC-ADMIT-018-FAME、SCN-JC-ADMIT-FAME 本方在本地区战斗胜利，未横置的威名可放一枚本方势力标志。 |
| JC019-1 | JC019 弥尔顿的镇魔枪 | [前缀] 结附于目标角色 | ✅ 已核查 | JC019_mierdundezhenmoqiang.cs | P3GrantedAbilityTests | SCN-JC-ADMIT-019 真卡手牌打出结附角色，所获能力归宿主。 |
| JC019-2 | JC019 弥尔顿的镇魔枪 | 持续：受此结附的角色获得［黑刀］，并获得“快速行动，横置：此角色对位于本地区的目标非人类角色造成1点伤害，该伤害不能被防止”的能力。 | ✅ 已核查 | JC019_mierdundezhenmoqiang.cs | P3GrantedAbilityTests | SCN-JC-ADMIT-019 结附角色后宿主获黑刀及快速行动，横置宿主对同区非人类角色造成不可防止的一伤，解附撤销。 |
| JC019-3 | JC019 弥尔顿的镇魔枪 | [FAQ] FAQ： ◆若要使用弥尔顿的镇魔枪给予的快速行动能力，需要横置其所结附的角色，而非弥尔顿的镇魔枪本身。 | ➖ 非效果 | JC019_mierdundezhenmoqiang.cs | P3GrantedAbilityTests | SCN-JC-ADMIT-019 FAQ，横置的是宿主角色，解附后失去授予行动。 |
| JC020-1 | JC020 隐蔽的飞刀 | [前缀] 结附于目标本方角色 | ✅ 已核查 | JC020_yinbidefeidao.cs | JcRulingATests | R141 A04 · [裁定与预期](../规则契约/JC待裁定-2026-12-12.md) |
| JC020-2 | JC020 隐蔽的飞刀 | 快速行动，横置：横置本地区的目标暗藏者。 | ✅ 已核查 | JC020_yinbidefeidao.cs | JcRulingATests | R141 A04 · [裁定与预期](../规则契约/JC待裁定-2026-12-12.md) |
| JC020-3 | JC020 隐蔽的飞刀 | 快速行动，牺牲隐蔽的飞刀：对本地区的目标角色造成1点伤害。、 | ✅ 已核查 | JC020_yinbidefeidao.cs | JcRulingATests | R141 A04 · [裁定与预期](../规则契约/JC待裁定-2026-12-12.md) |
| JC020-4 | JC020 隐蔽的飞刀 | [FAQ] FAQ： ◆隐蔽的飞刀的能力，不需要横置其所结附的角色，只要横置隐蔽的飞刀本身即可发动。 | ➖ 非效果 | JC020_yinbidefeidao.cs | JcRulingATests | SCN-JC-DEC12-A04 FAQ，横置飞刀与横置宿主分别断言，宿主保持未横置。 |
| JC021-1 | JC021 狭路相逢 | 只能在行动阶段打出。 | ✅ 已核查 | JC021_xialuxiangfeng.cs | JcAdmissionATests | SCN-JC-ADMIT-021-PHASE 同一合法目标组合在对抗前被拒，行动阶段可正常打出。 |
| JC021-2 | JC021 狭路相逢 | 快速行动：选择目标本方角色和/或目标敌方角色，将这些角色移动到目标地区。 | ✅ 已核查 | JC021_xialuxiangfeng.cs | JcAdmissionATests、P3MultiTargetTests | SCN-JC-ADMIT-021-PHASE、SCN-JC-ADMIT-021 仅行动阶段打出，目标为另一地区及本方和敌方各至多一个角色，至少选一个。丢失一名只跳过该名。 |
| JC021-3 | JC021 狭路相逢 | [FAQ] FAQ： ◆若对方的卡牌或能力，对指定的目标角色有位置要求（比如巨石阵看护人的触发能力要求必须是位于相同地区的角色），你可以通过响应打出狭路相逢将该角色移动至其他地区，以令该卡牌或能力因目标不合法而失效。 ◆将一个角色移动时，必须是进入另一个地区，而不能选择他正位于的那个地区，也就是说，不能原地移动。 | ➖ 非效果 | JC021_xialuxiangfeng.cs | P3MultiTargetTests | SCN-JC-ADMIT-021 FAQ，目的地区不得为原地。移动造成其他效果失去位置条件按各自目标规则复检，此处实测非法组合及部分丢失。 |
| JC022-1 | JC022 引路仙子 | [前缀] 灵体 | ✅ 已核查 | JC022_yinluxianzi.cs | P3SpiritKeywordTests | SCN-JC-ADMIT-022-SPIRIT 灵体按战斗伤害规则防止伤害。 |
| JC022-2 | JC022 引路仙子 | 触发：当你赢得引路仙子所参与的战斗对抗时，抓一张牌。 | ✅ 已核查 | JC022_yinluxianzi.cs | JcSecondATests | R158 A05 · [裁定与预期](../规则契约/JC待裁定-2026-12-12.md) |
| JC023-1 | JC023 范·弥尔顿 | [前缀] 领袖 威名 | ✅ 已核查 | JC023_fanmierdun.cs | JcAdmissionATests | SCN-JC-ADMIT-LEADER、SCN-JC-ADMIT-FAME 领袖名额按控制者独立。未横置威名在本区战斗胜利时放一枚势力标志，横置不发。 |
| JC023-2 | JC023 范·弥尔顿 | [前缀] 机动 | ✅ 已核查 | JC023_fanmierdun.cs | JcAdmissionATests | SCN-JC-ADMIT-MANEUVER 对抗前可发动机动，选择并移动到另一地区。 |
| JC023-3 | JC023 范·弥尔顿 | 袭击2 | ✅ 已核查 | JC023_fanmierdun.cs | JcAdmissionATests | SCN-JC-ADMIT-STRIKE 现身时可对本地区目标角色造成两点伤害，正面登场不产生袭击。 |
| JC023-4 | JC023 范·弥尔顿 | 持续：所有本地区的敌方暗藏者不能参与势力对抗。 | ✅ 已核查 | JC023_fanmierdun.cs | P3CovertPowerExclusionTests | SCN-JC-ADMIT-023-POWER 只有当前所在地区的敌方暗藏者不能参与势力对抗，换区后随动。 |
| JC024-1 | JC024 S．P．T董事局 | [前缀] 领袖 | ✅ 已核查 | JC024_SPTdongshiju.cs | JcAdmissionATests | SCN-JC-ADMIT-LEADER 领袖名额按控制者与同方其他领袖共用，敌方不冲突。 |
| JC024-2 | JC024 S．P．T董事局 | 进场触发：所有其他本方角色获得机动直到回合结束。 | ✅ 已核查 | JC024_SPTdongshiju.cs | JcRulingATests | R142 A06 · [裁定与预期](../规则契约/JC待裁定-2026-12-12.md) |
| JC024-3 | JC024 S．P．T董事局 | 快速行动2：将S．P．T董事局潜伏。在下一个准备步骤开始时，令其现身，且不需要支付其费用。 | ✅ 已核查 | JC024_SPTdongshiju.cs | P3StepPledgeTests | SCN-JC-ADMIT-024-RETURN 快速二费使原版本自身潜伏，成功后锁暗藏版本至下次准备免费现身，两段换版均失效。 |
| JC025-1 | JC025 猎手论坛徽记 | [前缀] 结附于本方秘社 | ✅ 已核查 | JC025_lieshouluntanhuiji.cs | JcAdmissionATests | SCN-JC-ADMIT-COUNCIL 仅本方秘社可作宿主，真卡打出后核对结附关系。 |
| JC025-2 | JC025 猎手论坛徽记 | 快速行动，横置：本回合中你下一张正面打出或翻面的【猎魔人】牌的所需费用减少1。 | ✅ 已核查 | JC025_lieshouluntanhuiji.cs | JcAdmissionATests | SCN-JC-ADMIT-025-REBATE、SCN-JC-ADMIT-COUNCIL 仅附本方秘社，快速横置使本回合下一张猎魔人组织牌正面打出或现身少一费，共享一次。 |
| JC025-3 | JC025 猎手论坛徽记 | 快速行动1，横置，牺牲猎手论坛徽记：从你的牌库中寻找一张猎手牌，展示该牌后置于你的手中，然后洗牌。 | ✅ 已核查 | JC025_lieshouluntanhuiji.cs | JcAdmissionATests、P2SearchCardsTests | SCN-JC-ADMIT-025-PAID、SCN-JC-ADMIT-025-SEARCH 快速付一费、横置并牺牲徽记，从本方牌库检索猎手，展示入手并洗牌。 |
| JC026-1 | JC026 洛特尼科夫 | 持续：每个回合中你所打出的第一张装备牌，其所需费用减少1。 | ✅ 已核查 | JC026_luotenikefu.cs | JcSecondATests | R159 A07 · [裁定与预期](../规则契约/JC待裁定-2026-12-12.md) |
| JC026-2 | JC026 洛特尼科夫 | 进场触发：从你的牌库中寻找一张装备牌，展示该牌后置于你的手中，然后洗牌。 | ✅ 已核查 | JC026_luotenikefu.cs | P2MoreCardsTests | SCN-JC-ADMIT-026-SEARCH 进场从本方牌库检索装备，展示后入手，再洗牌。 |
| JC027-1 | JC027 花园地精像 | [前缀] 结附于目标地区 | ✅ 已核查 | JC027_huayuandijingxiang.cs | JcAdmissionATests | SCN-JC-ADMIT-COUNCIL 秘社不能充当地区，真实打出结附指定地区。 |
| JC027-2 | JC027 花园地精像 | 快速行动2：花园地精像成为一个地精角色，且具有［白眼］［黑刀］［黑星］和 1防御力 直到回合结束。（它仍然是附属） | ✅ 已核查 | JC027_huayuandijingxiang.cs | P4FormChangeTests、JcAdmissionATests | SCN-JC-ADMIT-027、SCN-JC-ADMIT-COUNCIL 结附地区，快速二费本回合变为兼具附属身份的地精角色，获白眼、黑刀、黑星及一防御，到期回附属区。 |
| JC028-1 | JC028 鲜血奴仆 | 快速行动，牺牲鲜血奴仆：将鲜血奴仆移回场上，成为一个名为鲜血的附属并结附于目标吸血鬼角色。鲜血不具有能力图标和防御力，且具有“受此结附的角色获得1防御力 和［黑刀］”的能力。 | ✅ 已核查 | JC028_xianxuenupu.cs | P4FormChangeTests、JcSecondATests | R156 A01 · [裁定与预期](../规则契约/JC待裁定-2026-12-12.md) |
| JC029-1 | JC029 新生血族 | 袭击1（当该角色现身进场时，你可以令其对目标位于相同地区的角色造成1点伤害。） | ✅ 已核查 | JC029_xinshengxuezu.cs | JcAdmissionATests | SCN-JC-ADMIT-STRIKE 现身可对本地区目标角色造成一点伤害，正面进场不触发。 |
| JC030-1 | JC030 巨型蝙蝠 | 袭击1 不能被装备结附 | ✅ 已核查 | JC030_juxingbianfu.cs | JcAdmissionATests | SCN-JC-ADMIT-STRIKE、SCN-JC-ADMIT-NO-GEAR 现身袭击一只选同区角色。禁止装备结附，非装备仍可指定。 |
| JC030-2 | JC030 巨型蝙蝠 | 持续：若你的资产区具有【血血】，则巨型蝙蝠获得［黑眼］ ，并额外具有吸血鬼类别。 | ✅ 已核查 | JC030_juxingbianfu.cs | JcAdmissionATests | SCN-JC-ADMIT-DOMAIN 本方资产达两血时获得黑眼和吸血鬼类别，降至一血时同时撤销，不修改印刷类别。 |
| JC031-1 | JC031 唤灵师 | 触发：每当另一个本方角色死亡时，你可以令目标玩家弃一张手牌。若死亡的是吸血鬼角色，则改为可以令目标玩家随机弃一张手牌。该能力每回合只能发动一次。 | ✅ 已核查 | JC031_huanlingshi.cs | JcSecondATests、P3DeathBranchTests、RuleManagementIdentityTests | R160 A08、R163 A12 · [裁定与预期](../规则契约/JC待裁定-2026-12-12.md) |
| JC032-1 | JC032 血族长老 | 行动2：自你牌库顶的六张牌中寻找一张吸血鬼角色牌，将该牌展示后以暗藏者状态置于本地区，然后将其余的牌洗回牌库。该能力每回合只能发动一次。 | ✅ 已核查 | JC032_xuezuzhanglao.cs | P3UseLimitTests、XqAdmissionCoverageTests | SCN-JC-ADMIT-032、SCN-XQ015-LEDGER-ELDER 行动二费每回合一次，检索己方牌库顶六张的有效吸血鬼角色，展示后以暗藏者置入本地区，余牌洗回。 |
| JC033-1 | JC033 家族传承 | [前缀] 结附于本方秘社 | ✅ 已核查 | JC033_jiazuchuancheng.cs | JcAdmissionATests | SCN-JC-ADMIT-COUNCIL 家族传承只能结附本方秘社，实际打出后核宿主。 |
| JC033-2 | JC033 家族传承 | 持续：所有本方暗藏者，付费翻面时其所需费用减少1。 | ✅ 已核查 | JC033_jiazuchuancheng.cs | P3RevealCostTests、JcAdmissionATests | SCN-JC-ADMIT-033-REBATE、SCN-JC-ADMIT-COUNCIL 只结附本方秘社，本方暗藏者付费现身减一，来源离场后不再减费。 |
| JC033-3 | JC033 家族传承 | 行动1，牺牲家族传承：从你的牌库中寻找一张吸血鬼角色牌，将该牌展示后以暗藏者状态置于目标地区，然后洗牌。 | ✅ 已核查 | JC033_jiazuchuancheng.cs | P3ActivationAreaTargetTests、XqAdmissionCoverageTests | SCN-JC-ADMIT-033-SEARCH、SCN-XQ015-LEDGER-LEGACY 行动一费牺牲自身，选择地区，从本方整库检索吸血鬼角色，展示后暗藏放入所选地区并洗牌。 |
| JC034-1 | JC034 心兽之道 | [前缀] 结附于本方秘社 你只能操控至多一个道途。 | ✅ 已核查 | JC034_xinshouzhidao.cs | P3PathUniquenessTests、JcAdmissionATests | SCN-JC-ADMIT-034-PATH、SCN-JC-ADMIT-COUNCIL 仅附本方秘社，同方正面道途超限由控制者选择牺牲至一个，暗藏不占道途名额。 |
| JC034-2 | JC034 心兽之道 | 持续：当你赢得一次战斗对抗时，若有本方吸血鬼角色参与了这次战斗对抗，你可以令目标对手弃一张手牌。 | ✅ 已核查 | JC034_xinshouzhidao.cs | JcRulingATests | R143 A09 · [裁定与预期](../规则契约/JC待裁定-2026-12-12.md) |
| JC035-1 | JC035 传媒魔咒 | [前缀] 结附于目标地区 | ✅ 已核查 | JC035_chuanmeimozhou.cs | JcAdmissionATests | SCN-JC-ADMIT-COUNCIL 结附地区，打出时拒绝将秘社作为目标。 |
| JC035-2 | JC035 传媒魔咒 | 准备阶段触发：若有对手的手牌数量少于或等于三张，你可以在本地区上放置一个本方势力标志。 | ✅ 已核查 | JC035_chuanmeimozhou.cs | JcSecondATests | R161 A10 · [裁定与预期](../规则契约/JC待裁定-2026-12-12.md) |
| JC036-1 | JC036 初拥 | [前缀] 结附于目标印刷类别为人类的角色 | ✅ 已核查 | JC036_chuyong.cs | P3EmbraceTests | SCN-JC-ADMIT-036 宿主入选按印刷人类判定，区分印刷类别与当前类别。 |
| JC036-2 | JC036 初拥 | 持续：你获得受此结附角色的控制权，将该角色的人类类别改为吸血鬼类别。 | ✅ 已核查 | JC036_chuyong.cs | P3EmbraceTests | SCN-JC-ADMIT-036 结附印刷人类，夺取宿主控制权并将当前人类类别改为吸血鬼。解附恢复，宿主潜伏使初拥消灭。 |
| JC036-3 | JC036 初拥 | [FAQ] FAQ： ◆当对手初拥结附在一个你的角色后，将该角色交给对手操控，在初拥被消灭后，该角色的操控权交还给其拥有者。 ◆当被初拥结附的角色因其他卡牌能力而翻面为暗藏者后，初拥会被消灭，该暗藏者的操控权交还给其拥有者。 | ➖ 非效果 | JC036_chuyong.cs | P3EmbraceTests | SCN-JC-ADMIT-036 FAQ，初拥离场归还控制权并恢复类别，宿主潜伏令初拥消灭并归还。 |
| JC037-1 | JC037 克里斯蒂娜·爱弗罗德 | [前缀] 领袖 | ✅ 已核查 | JC037_kelisidinaaifuluode.cs | JcAdmissionATests | SCN-JC-ADMIT-LEADER 与本方其他领袖共用一个名额，敌方领袖不占此名额。 |
| JC037-2 | JC037 克里斯蒂娜·爱弗罗德 | 持续：你每操控一个暗藏者，克里斯蒂娜·爱弗罗德就获得一个［黑眼］。 | ✅ 已核查 | JC037_kelisidinaaifuluode.cs | P3ScaledGrantTests | SCN-JC-ADMIT-037-EYE 每操控一名暗藏者获一黑眼，随本方暗藏者数量变动重算。 |
| JC038-1 | JC038 列恩·爱弗罗德 | [前缀] 领袖 | ✅ 已核查 | JC038_lieenaifuluode.cs | JcAdmissionATests | SCN-JC-ADMIT-LEADER 领袖上限按控制者独立计算，不同身份的本方领袖仍冲突。 |
| JC038-2 | JC038 列恩·爱弗罗德 | 持续：所有其他本方【王座会】角色获得袭击1。 | ✅ 已核查 | JC038_lieenaifuluode.cs | P3StrikeStackingTests | SCN-JC-ADMIT-038-STRIKE 其他本方王座会角色各获独立袭击一，不并入印刷袭击，光环离场撤回。 |
| JC038-3 | JC038 列恩·爱弗罗德 | 行动，牺牲一个吸血鬼或奴仆角色：令目标对手弃一张手牌，然后你抓一张牌。 | ✅ 已核查 | JC038_lieenaifuluode.cs | P3SacrificeCost2Tests | SCN-JC-ADMIT-038-SAC 牺牲本方吸血鬼或奴仆角色，可选自身，目标对手自弃一张后由发动方抓一张。 |
| JC039-1 | JC039 王座会徽记 | [前缀] 结附于本方秘社 | ✅ 已核查 | JC039_wangzuohuihuiji.cs | JcAdmissionATests | SCN-JC-ADMIT-COUNCIL 仅可结附本方秘社，验实际宿主而非能力目标。 |
| JC039-2 | JC039 王座会徽记 | 快速行动，横置：本回合中你下一张正面打出或翻面的【王座会】牌的所需费用减少1。 | ✅ 已核查 | JC039_wangzuohuihuiji.cs | P1NewCardsTests | SCN-JC039-1-REDUCE-ONCE、SCN-JC039-1-SECOND-USE-FULL-COST 横置后本回合王座会正面打出或现身共享减一，首次消费后再次使用恢复原价。 |
| JC039-3 | JC039 王座会徽记 | 快速行动3，横置：令目标本方【王座会】角色潜伏。 | ✅ 已核查 | JC039_wangzuohuihuiji.cs | P1NewCardsTests、RuleManagementTargetTests | SCN-JC039-2-LEGAL、SCN-JC039-2-ENEMY-REJECTED、SCN-JC039-2-OTHER-ORG-REJECTED 快速三费横置徽记，指定本方王座会角色潜伏，拒绝敌方或其他组织。 |
| JC040-1 | JC040 安普莎，冥府的侍女 | 触发：每当敌方玩家弃牌时，遏制X。X等于此次弃牌的数量。 | ✅ 已核查 | JC040_anpushamingfudeshinv.cs | JcSecondATests | R162 A11 · [裁定与预期](../规则契约/JC待裁定-2026-12-12.md) |
| JC041-1 | JC041 禁婆 | 快速暗藏者 | ✅ 已核查 | JC041_jinpo.cs | P4WaterRevealTests | SCN-JC-ADMIT-041-WATER 快速暗藏者为下行现身行动的前缀，与该行动共用一条能力。 |
| JC041-2 | JC041 禁婆 | 行动2：令禁婆由暗藏者状态现身。你只能在其位于水域地区时发动此能力。 | ✅ 已核查 | JC041_jinpo.cs | P4WaterRevealTests | SCN-JC-ADMIT-041-WATER 仅水域暗藏状态可快速支付二费使自己现身，不另付印刷费。 |
| JC041-3 | JC041 禁婆 | 现身强制触发 ：每位玩家各弃一张手牌。 | ✅ 已核查 | JC041_jinpo.cs | P3TwoPlayerDiscardTests | SCN-JC-ADMIT-041-DISCARD 现身强制双方各自弃一张手牌，按先手顺序串行选择。 |
| JC042-1 | JC042 末日信徒 | 快速行动，牺牲末日信徒：本回合中你正面打出的下一张【鸣钟教派】牌或具有【血】图标的牌，其所需费用减少2。 | ✅ 已核查 | JC042_morixintu.cs | JcAdmissionATests | SCN-JC-ADMIT-042 快速牺牲，下一张正面打出的鸣钟教派或有血领域的牌本回合减二，现身不消耗且不享受。 |
| JC043-1 | JC043 纵火狂 | 进场触发：消灭目标结附于秘社或本地区上的附属。 | ✅ 已核查 | JC043_zonghuokuang.cs | P3CompositeTargetTests | SCN-JC-ADMIT-043 进场消灭目标附属，可选结附任一秘社或直接结附本地区者，排除异区及角色上的附属。 |
| JC044-1 | JC044 灾难使者 | 时间标志1 | ✅ 已核查 | JC044_zainanshizhe.cs | JcAdmissionATests | SCN-JC-ADMIT-044 进场时放置一枚时间标志，可在结算后支付移除时间标志的代价。 |
| JC044-2 | JC044 灾难使者 | 行动，自本方卡牌上移除一个时间标志：遏制1。（目标玩家选择并移除一个他所拥有的势力标志） | ✅ 已核查 | JC044_zainanshizhe.cs | P3CounterCostTests、JcAdmissionATests | SCN-JC-ADMIT-044-COST、SCN-JC-ADMIT-044 行动入栈前从合法本方卡上移去一枚时间标志，结算由对手选择移除一枚己方势力标志。 |
| JC045-1 | JC045 钟摆祭司 | 触发：每当一个角色死亡时，在钟摆祭司上放置一个时间标志。 | ✅ 已核查 | JC045_zhongbaijisi.cs | RuleManagementScenarioGapTests | SCN-JC045-1-OTHER-DEATH-PLACES、SCN-JC045-1-SELF-DEATH-NO-TRIGGER 其他角色死亡可在祭司上放时间标志，按 R03 自身死亡不触发。 |
| JC045-2 | JC045 钟摆祭司 | 持续：在其上每有一个时间标志，钟摆祭司就获得一个［黑星］。 | ✅ 已核查 | JC045_zhongbaijisi.cs | P3ScaledGrantTests | R164 A13 · [裁定与预期](../规则契约/JC待裁定-2026-12-12.md) |
| JC046-1 | JC046 无面屠戮者 | [前缀] 杀伤2 | ✅ 已核查 | JC046_wumiantuluzhe.cs | CombatParticipationTests | SCN-JC-ADMIT-046-KILL 杀伤二按本区实际参战者计算，旁观者不参与。 |
| JC046-2 | JC046 无面屠戮者 | 现身强制触发：每位玩家各牺牲一个角色。 | ✅ 已核查 | JC046_wumiantuluzhe.cs | JcRulingBTests | R145 B02、R146 B03 · [裁定与预期](../规则契约/JC待裁定-2026-12-12.md) |
| JC047-1 | JC047 烈火重围 | 行动：对目标地区上的所有角色造成1点伤害。 | ✅ 已核查 | JC047_liehuozhongwei.cs | P3MassTests | SCN-JC-ADMIT-047-HARM 选定地区双方角色各受一点伤害，不含暗藏者和异区角色。 |
| JC048-1 | JC048 诅咒沙漏 | [前缀] 结附于目标地区 | ✅ 已核查 | JC048_zuzhoushalou.cs | P3HourglassTests | SCN-JC-ADMIT-048-TIME 地区结附。准备效果在受结附地区统计时间标志与受伤角色。 |
| JC048-2 | JC048 诅咒沙漏 | 准备步骤强制触发：在诅咒沙漏上放置一个时间标志。然后该地区每有一个时间标志，就对位于该地区的所有角色造成1点伤害。然后若该地区上有三个或更多时间标志，则牺牲诅咒沙漏。 | ✅ 已核查 | JC048_zuzhoushalou.cs | P3HourglassTests | SCN-JC-ADMIT-048-TIME 结附目标地区。准备时自身放一个时间标志，按放置后该区时间标志总数伤害该区每个角色，总数至少三则牺牲自身。 |
| JC049-1 | JC049 深渊细语 | 额外费用：牺牲一个角色。 | ✅ 已核查 | JC049_shenyuanxiyu.cs | JcRulingBTests | R145 B02、R174 C10 · [裁定与预期](../规则契约/JC待裁定-2026-12-12.md) |
| JC049-2 | JC049 深渊细语 | 快速行动：将你牌库底的两张牌置于手中。 | ✅ 已核查 | JC049_shenyuanxiyu.cs | P3DrawFromBottomTests | SCN-JC-ADMIT-049-TAKE 从自己牌库底取两张入手，不计抓牌。 |
| JC049-3 | JC049 深渊细语 | [FAQ] FAQ： ◆通过深渊细语从牌库底获得的手牌，并不算抓牌。 ◆发动深渊细语需先满足额外费用条件牺牲一个己方角色，此能力不可被响应。 | ➖ 非效果 | JC049_shenyuanxiyu.cs | P3DrawFromBottomTests | SCN-JC-ADMIT-049-TAKE、SCN-JC-DEC12-B02 FAQ，取底牌不广播抓牌事件，牺牲代价在入栈前支付。 |
| JC050-1 | JC050 丧钟回响 | 行动：选择一个地区，消灭该地区上的所有角色和暗藏者。 | ✅ 已核查 | JC050_sangzhonghuixiang.cs | P3MassTests | SCN-JC-ADMIT-050-DESTROY 消灭所选地区双方角色和暗藏者，异区不受影响。 |
| JC051-1 | JC051 诺恩纳格斯塔 | [前缀] 领袖 | ✅ 已核查 | JC051_nuoennagesita.cs | JcAdmissionBTests | SCN-JC-ADMIT-051-LEADER、SCN-JC-ADMIT-051-UNIQUE 诺恩纳格斯塔同时占领袖和同名独有名额，横置仍占，离场释放。 |
| JC051-2 | JC051 诺恩纳格斯塔 | 现身触发：自你的牌库中寻找一张徽章附属牌，将该牌放置进场并结附于合理的目标，然后洗牌。 | ✅ 已核查 | JC051_nuoennagesita.cs | JC051Tests | SCN-JC-ADMIT-051-SEARCH 现身从本方牌库找徽章附属，按其结附规则选合法宿主进场后洗牌，换版失效。 |
| JC051-3 | JC051 诺恩纳格斯塔 | 持续：所有其他本方鸣钟教派角色获得［白星］。 | ✅ 已核查 | JC051_nuoennagesita.cs | P3AuraFilterTests | SCN-JC-ADMIT-051-STAR 全场其他本方鸣钟教派角色获得白星，排除自身和非该组织角色。 |
| JC052-1 | JC052 终焉的诗寇蒂 | [前缀] 领袖 | ✅ 已核查 | JC052_zhongyandeshikoudi.cs | JcAdmissionBTests | SCN-JC-ADMIT-052-LEADER、SCN-JC-ADMIT-052-UNIQUE 诗寇蒂同时占领袖和同名独有名额，横置仍占，离场释放。 |
| JC052-2 | JC052 终焉的诗寇蒂 | 进场触发：消灭所有本地区的其他角色和暗藏者。 | ✅ 已核查 | JC052_zhongyandeshikoudi.cs | P3MassTests | SCN-JC-ADMIT-052-DESTROY 进场消灭同区其他角色和暗藏者，排除同版本自身，双方均受影响。 |
| JC053-1 | JC053 鸣钟教派徽记 | [前缀] 结附于本方秘社 | ✅ 已核查 | JC053_mingzhongjiaopaihuiji.cs | JcAdmissionBTests | SCN-JC-ADMIT-053-UNIQUE 结附本方秘社的鸣钟教派徽记按控制者占用独有名额，横置保留，离场释放。 |
| JC053-2 | JC053 鸣钟教派徽记 | 快速行动，横置：本回合中你下一张正面打出或翻面的【鸣钟教派】牌所需费用减少1。 | ✅ 已核查 | JC053_mingzhongjiaopaihuiji.cs | JcAdmissionBTests | SCN-JC-ADMIT-053-REDUCE 横置后本回合下一张鸣钟教派牌正面打出或付费现身减一，两路共用一次。 |
| JC053-3 | JC053 鸣钟教派徽记 | 快速行动2，横置：本回合中，若有敌方势力标志曾被移除，你可以抓一张牌。 | ✅ 已核查 | JC053_mingzhongjiaopaihuiji.cs | JcRulingATests | R144 B01 · [裁定与预期](../规则契约/JC待裁定-2026-12-12.md) |
| JC054-1 | JC054 蒙古死亡蠕虫 | 潜伏 | ✅ 已核查 | JC054_menggusiwangruchong.cs | P3LatentTests | SCN-JC-ADMIT-054-DAMAGE 这是下行“潜伏强制触发”的时点，潜伏事件驱动一次群伤，不单列关键字能力。 |
| JC054-2 | JC054 蒙古死亡蠕虫 | 强制触发：蒙古死亡蠕虫对所有位于本地区的其他角色造成1点伤害。 | ✅ 已核查 | JC054_menggusiwangruchong.cs | P3LatentTests | SCN-JC-ADMIT-054-DAMAGE 潜伏时对该地区其他角色各造成一点伤害。 |
| JC054-3 | JC054 蒙古死亡蠕虫 | 结束步骤强制触发：潜伏。（将该角色翻面为暗藏者） | ✅ 已核查 | JC054_menggusiwangruchong.cs | P3LatentTests | SCN-JC-ADMIT-054-LATENT 结束步骤强制潜伏，仅处理原版本。 |
| JC055-1 | JC055 安妮斯朵拉 | 准备步骤触发：在目标角色或附属上放置一个时间标志。 | ✅ 已核查 | JC055_annisiduola.cs | RuleManagementScenarioGapTests | SCN-JC055-A-PLACES-ONCE-PER-TURN、SCN-JC055-UNIQUE-OLD-USER 准备可在目标角色或附属上放一个时间标志，安妮斯朵拉独有名额另验。 |
| JC055-2 | JC055 安妮斯朵拉 | 行动：自本方卡牌上移除X个时间标志：本回合中，你所打出的下一张灾难牌的所需费用减少X。 | ✅ 已核查 | JC055_annisiduola.cs | RuleManagementCostTests | SCN-JC055-B-PLAY-FIRST 移除本方时间标志换下一张灾难牌等量减费，打出和付费现身共享一次优惠。 |
| JC056-1 | JC056 地区警员 | [前缀] 公开（该角色不能被秘密派遣为暗藏者） | ✅ 已核查 | JC056_diqujingyuan.cs | JcAdmissionBTests | SCN-JC-ADMIT-056-PUBLIC 公开角色在手牌不能秘密派遣，拒绝后仍在手牌。 |
| JC056-2 | JC056 地区警员 | 进场触发：横置所有本地区的暗藏者。 | ✅ 已核查 | JC056_diqujingyuan.cs | P3MassTests | SCN-JC-ADMIT-056-TAP 进场横置本区双方暗藏者，不横置正面角色。 |
| JC057-1 | JC057 监控员 | 现身触发：检视目标玩家的手牌。 | ✅ 已核查 | JC057_jiankongyuan.cs | P4CovertInspectTests | SCN-JC057-1-AUTHORIZED-ONLY 现身检视目标玩家手牌，仅授权检视者可见。 |
| JC057-2 | JC057 监控员 | 持续：只要监控员未横置，你可以随时检视本地区的任一暗藏者。 | ✅ 已核查 | JC057_jiankongyuan.cs | P4CovertInspectTests | SCN-JC057-2-AUTHORIZED、SCN-JC057-2-TEXT-BLANKED-REVOKED 未横置授权随时检视本区暗藏者，空白时撤销，解附恢复，不泄漏异区。 |
| JC058-1 | JC058 坚毅的刑警 | 现身触发：消灭本地区的目标暗藏者。 | ✅ 已核查 | JC058_jianyidexingjing.cs | JcAdmissionBTests | SCN-JC-ADMIT-058-DESTROY 现身时只可指定本区暗藏者消灭，响应翻正后失效。 |
| JC059-1 | JC059 安全保卫部门 | [前缀] 公开（该角色不能被秘密派遣为暗藏者） | ✅ 已核查 | JC059_anquanbaoweibumen.cs | JcAdmissionBTests | SCN-JC-ADMIT-059-PUBLIC 公开角色在手牌不能秘密派遣，拒绝后仍在手牌。 |
| JC059-2 | JC059 安全保卫部门 | 持续：位于本地区的所有其他本方角色获得+1防御力。 | ✅ 已核查 | JC059_anquanbaoweibumen.cs | JcRulingBTests | R147 B04 · [裁定与预期](../规则契约/JC待裁定-2026-12-12.md) |
| JC060-1 | JC060 神秘学顾问 | 持续：所有未印刷有魔法领域图标的本方角色获得【心】图标和［黑刀］。 | ✅ 已核查 | JC060_shenmixueguwen.cs | BtPrintedDomainTests | SCN-JC-ADMIT-060-AURA 未印刷魔法领域的本方角色获得心领域与黑刀，按印刷领域判定。 |
| JC061-1 | JC061 危机处理特派小组 | [前缀] 机动 | ✅ 已核查 | JC061_weijichulitepaixiaozu.cs | P3OptionalPayTests | SCN-JC-ADMIT-061-MOVE 机动由对抗前机动流程收集。 |
| JC061-2 | JC061 危机处理特派小组 | 触发：当危机处理特派小组进入一个地区时，你可以支付1，若你如此做，消灭位于该地区的目标暗藏者。 | ✅ 已核查 | JC061_weijichulitepaixiaozu.cs | P3OptionalPayTests | SCN-JC-ADMIT-061-ENTER、SCN-JC-ADMIT-061-MOVED 进场或移动到新地区时先选本区暗藏者，再决定是否付一消灭，仅处理到达区。 |
| JC062-1 | JC062 调查档案 | 快速行动：检视至多两个目标暗藏者。抓一张牌。 | ✅ 已核查 | JC062_diaochadangan.cs | P3InspectTests | SCN-JC-ADMIT-062-INSPECT、SCN-JC-ADMIT-062-DRAW 检视至多两个目标暗藏者，合窗确认后抓一张。 |
| JC062-2 | JC062 调查档案 | [FAQ] FAQ： ◆即使场上没有可以检视的暗藏者，你仍然能打出调查档案，仅仅为了抓一张牌。 | ➖ 非效果 | JC062_diaochadangan.cs | P3InspectTests | SCN-JC-ADMIT-062-DRAW FAQ，无暗藏者也可打出并抓一张。 |
| JC063-1 | JC063 警车追捕 | 快速行动：选择一项： ·将目标角色潜伏。（将该角色翻面为暗藏者） ·将目标暗藏者移回其拥有者手上。 | ✅ 已核查 | JC063_jingchezhuibu.cs | P3ModeBranchTests | SCN-JC-ADMIT-063-CHOOSE、SCN-JC-ADMIT-063-LATENT、SCN-JC-ADMIT-063-BOUNCE 入栈前先选模式再选目标，分别潜伏角色或回手暗藏者，取消不打出。 |
| JC063-2 | JC063 警车追捕 | [FAQ] FAQ： ◆在打出警车追捕并为其付费时，你必须选择其中一项能力，然后警车追捕进入堆叠，你不能再更改选项。 ◆当你使用警车追捕的选项二，将一个对手的暗藏者回手时，对手可以响应并将这个暗藏者付费翻面，若对手如此做，则警车追捕因为目标不合法而失效。 ◆当对手宣布翻面一个本方暗藏者时，这个暗藏者会进入堆叠并等待结算成角色进场，此时你即使响应打出警车追捕，也不能用选项二指定这个正在结算中的牌回手，因为此时这只是一个卡牌翻面能力，而不是暗藏者，但你可以在该角色进场后，打出警车追捕来用选项一将该角色翻面回暗藏者。 | ➖ 非效果 | JC063_jingchezhuibu.cs | P3ModeBranchTests | SCN-JC-ADMIT-063-BOUNCE、SCN-JC-ADMIT-063-CHOOSE FAQ，已选模式锁定，暗藏者响应翻正后回手分支失效。 |
| JC064-1 | JC064 戒严 | [前缀] 结附于目标地区 | ✅ 已核查 | JC064_jieyan.cs | P4MartialLawTests | SCN-JC-ADMIT-064-BLOCK 以结附地区为门禁范围，不影响其他地区。 |
| JC064-2 | JC064 戒严 | 准备步骤强制触发：支付1，否则牺牲戒严。 | ✅ 已核查 | JC064_jieyan.cs | JcSecondATests | R165 B05 · [裁定与预期](../规则契约/JC待裁定-2026-12-12.md) |
| JC064-3 | JC064 戒严 | 持续：所有非【国家机构】的角色牌不可正面打出在本地区，也不能移动进入本地区。 | ✅ 已核查 | JC064_jieyan.cs | P4MartialLawTests | SCN-JC-ADMIT-064-BLOCK 结附地区阻止非国家机构角色正面打出或移入，秘密派遣与直接放置仍可。 |
| JC064-4 | JC064 戒严 | [FAQ] FAQ： ◆结附有戒严的地区，非国家机构角色仍然能够以秘密派遣方式进入，也可以用其他方式放置进场（比如操控死尸）。 ◆带有混乱关键词的角色无法随机进入受戒严结附的地区。 | ➖ 非效果 | JC064_jieyan.cs | P4MartialLawTests | SCN-JC-ADMIT-064-BLOCK FAQ，秘密派遣与直接放置放行。混乱随机落点另由共用戒严过滤排除。 |
| JC065-1 | JC065 审问嫌疑人 | 快速行动：选择目标地区，然后目标对手牺牲一个位于该地区的暗藏者。遏制1。（目标玩家选择并移除一个他所拥有的势力标志） | ✅ 已核查 | JC065_shenwenxianyiren.cs | JcRulingBTests | R146 B03、R166 B06 · [裁定与预期](../规则契约/JC待裁定-2026-12-12.md) |
| JC065-2 | JC065 审问嫌疑人 | [FAQ] FAQ： ◆当审问嫌疑人结算时，对手如果在其指定地区上有暗藏者，则必须牺牲一个，对手可以响应将指定地区上的所有暗藏者全部付费翻面来避免牺牲。 ◆即使场上没有暗藏者，你也可以打出审问嫌疑人，仅仅为了遏制1。 | ➖ 非效果 | JC065_shenwenxianyiren.cs | JcSecondATests | SCN-JC-DEC12-B06 FAQ，牺牲按结算时可选池处理，不影响后续独立的遏制一。 |
| JC066-1 | JC066 封魔瓶瑟琳娜 | 进场触发：将本地区的目标角色或暗藏者封印于瑟琳娜上。 | ✅ 已核查 | JC066_fengmopingselinna.cs | P3MirrorSealedIconsTests | SCN-JC-ADMIT-066-SEAL、SCN-JC-ADMIT-066-UNIQUE 瑟琳娜按独有身份占位。进场可封印本区其他角色或暗藏者。 |
| JC066-2 | JC066 封魔瓶瑟琳娜 | 持续：瑟琳娜额外具有被封印在其上的角色牌能力栏内的所有能力图标。 | ✅ 已核查 | JC066_fengmopingselinna.cs | P3MirrorSealedIconsTests | SCN-JC-ADMIT-066-MIRROR 按封印角色牌印刷的六种能力图标增益，防御不计，解封撤回。 |
| JC067-1 | JC067 约翰·F·纳特里 | [前缀] 领袖 | ✅ 已核查 | JC067_yuehanFnateli.cs | JcAdmissionBTests | SCN-JC-ADMIT-067-LEADER、SCN-JC-ADMIT-067-UNIQUE 约翰·F·纳特里同时占领袖和独有名额，横置仍占，离场释放。 |
| JC067-2 | JC067 约翰·F·纳特里 | [前缀] 公开 | ✅ 已核查 | JC067_yuehanFnateli.cs | JcAdmissionBTests | SCN-JC-ADMIT-067-PUBLIC 公开角色在手牌不能秘密派遣，拒绝后仍在手牌。 |
| JC067-3 | JC067 约翰·F·纳特里 | [前缀] 声望 | ✅ 已核查 | JC067_yuehanFnateli.cs | JcAdmissionBTests | SCN-JC-ADMIT-067-RENOWN、SCN-JC-ADMIT-067-MARK 未横置声望较多方在地区全部对抗结束后可以触发放一个本方势力标志。 |
| JC067-4 | JC067 约翰·F·纳特里 | 持续：本地区在对抗阶段时额外进行一次势力对抗。 | ✅ 已核查 | JC067_yuehanFnateli.cs | P3ExtraPowerContestTests | SCN-JC-ADMIT-067-EXTRA 本地区额外进行一次势力对抗，来源离场后撤销。 |
| JC068-1 | JC068 阿格斯IV | [前缀] 结附于本方秘社 | ✅ 已核查 | JC068_agesiIV.cs | JcAdmissionBTests | SCN-JC-ADMIT-068-UNIQUE 结附本方秘社的阿格斯IV按控制者占用独有名额，横置保留，离场释放。 |
| JC068-2 | JC068 阿格斯IV | 准备步骤强制触发：支付1，否则横置阿格斯IV。 | ✅ 已核查 | JC068_agesiIV.cs | JcSecondATests | R165 B05 · [裁定与预期](../规则契约/JC待裁定-2026-12-12.md) |
| JC068-3 | JC068 阿格斯IV | 持续：只要阿格斯IV未横置，对手就不能进行秘密派遣行动。 | ✅ 已核查 | JC068_agesiIV.cs | JC068Tests | SCN-JC-ADMIT-068-BLOCK 未横置时禁止对手秘密派遣，横置后恢复。 |
| JC069-1 | JC069 警犬 | [前缀] 不能被装备结附 | ✅ 已核查 | JC069_jingquan.cs | JcAdmissionBTests | SCN-JC-ADMIT-069-EQUIP 不能被装备结附，指定装备宿主时排除警犬。 |
| JC069-2 | JC069 警犬 | 现身触发：在目标角色或暗藏者上放置一个锁定标志。 | ✅ 已核查 | JC069_jingquan.cs | P3CounterTargetTests | SCN-JC-ADMIT-069-LOCK 现身可指定任意地区角色或暗藏者放锁定标志，包括自身。 |
| JC069-3 | JC069 警犬 | 快速行动2：将警犬移动到目标具有锁定标志的角色或暗藏者所在的地区，警犬获得［黑眼］直到回合结束。该能力每回合只能发动一次。 | ✅ 已核查 | JC069_jingquan.cs | P3CounterTargetTests | SCN-JC-ADMIT-069-MOVE 快速付二每回合一次，移到带锁定标志目标所在地区并获得黑眼至回合末。 |
| JC070-1 | JC070 虔心修士 | 公开（该角色不能被秘密派遣为暗藏者） 声望（当一个地区的所有对抗结束后，在该地区上若你比对手操控更多未横置的声望角色，则你可以在该地区额外放置一个本方势力标志。） | ✅ 已核查 | JC070_qianxinxiushi.cs | JcAdmissionBTests | SCN-JC-ADMIT-070-PUBLIC、SCN-JC-ADMIT-070-RENOWN、SCN-JC-ADMIT-070-MARK 手牌公开拒绝秘密派遣，正面未横置时参与声望计数及地区对抗结束触发。 |
| JC071-1 | JC071 阿瓦隆隐士 | 快速行动，横置：本地区的另一个目标本方角色获得+1防御力直到回合结束。 | ✅ 已核查 | JC071_awalongyinshi.cs | JcAdmissionBTests | SCN-JC-ADMIT-071-DEFENSE 横置后本地区另一名本方角色防御提高一点至回合末。 |
| JC072-1 | JC072 博学的贤者 | [前缀] 公开（该角色不能被秘密派遣为暗藏者） | ✅ 已核查 | JC072_boxuedexianzhe.cs | JcAdmissionBTests | SCN-JC-ADMIT-072-PUBLIC 公开角色在手牌不能秘密派遣，拒绝后仍在手牌。 |
| JC072-2 | JC072 博学的贤者 | 触发：当你赢得其所参与的调查对抗时，博学的贤者获得声望直到回合结束。 | ✅ 已核查 | JC072_boxuedexianzhe.cs | P3InvestigationWonTests | SCN-JC-ADMIT-072-RENOWN 参加并获胜的调查对抗使自身获得声望至回合末，未参战或平局不触发。 |
| JC073-1 | JC073 苏族捕梦网 | [前缀] 结附于目标角色 | ✅ 已核查 | JC073_suzubumengwang.cs | P3GrantToHostTests | SCN-JC-ADMIT-073-GRANT 以角色为结附宿主，白眼与屏障只授予受结附者。 |
| JC073-2 | JC073 苏族捕梦网 | 持续：受此结附的角色获得［白眼］和屏障（不能被敌方的卡牌或能力指定为目标）。 | ✅ 已核查 | JC073_suzubumengwang.cs | P3GrantToHostTests | SCN-JC-ADMIT-073-GRANT 宿主实得白眼与屏障，敌方不能指定，本方仍可指定。 |
| JC074-1 | JC074 天空的教诲 | 快速行动：目标角色获得［黑眼］［黑眼］和声望直到回合结束。 | ✅ 已核查 | JC074_tiankongdejiaohui.cs | P3RulingBatchTests | SCN-JC-ADMIT-074-GRANT 目标角色获得两个黑眼和声望至回合末。 |
| JC075-1 | JC075 雪地救援队 | [前缀] 公开（该角色不能被秘密派遣为暗藏者） | ✅ 已核查 | JC075_xuedijiuyuandui.cs | JcAdmissionBTests | SCN-JC-ADMIT-075-PUBLIC 公开角色在手牌不能秘密派遣，拒绝后仍在手牌。 |
| JC075-2 | JC075 雪地救援队 | 快速行动2，横置：将另一个目标本方角色移回其拥有者手上。 | ✅ 已核查 | JC075_xuedijiuyuandui.cs | JcAdmissionBTests | SCN-JC-ADMIT-075-BOUNCE 快速付二横置自身，指定另一名本方角色回拥有者手牌，可跨区并按当前控制者判断阵营。 |
| JC076-1 | JC076 悟道僧人 | 声望（当一个地区的所有对抗结束后，在该地区上若你比对手操控更多未横置的声望角色，则你可以在该地区额外放置一个本方势力标志。） | ✅ 已核查 | JC076_wudaosengren.cs | JcAdmissionBTests | SCN-JC-ADMIT-076-RENOWN、SCN-JC-ADMIT-076-MARK 正面未横置时计入声望，在地区全部对抗结束后按多数触发。 |
| JC076-2 | JC076 悟道僧人 | 现身触发：抓一张牌。 | ✅ 已核查 | JC076_wudaosengren.cs | P2MoreCardsTests | SCN-JC-ADMIT-076-DRAW 现身抓一张。 |
| JC077-1 | JC077 庇佑圣灵 | [前缀] 灵体 | ✅ 已核查 | JC077_biyoushengling.cs | P3DamageRedirectTests | SCN-JC-ADMIT-077-SPIRIT 灵体在本区本方领域图标较多时防止伤害。 |
| JC077-2 | JC077 庇佑圣灵 | 触发：每当一个位于本地区，且非灵体的本方角色将受到伤害时，该伤害改为对庇佑圣灵造成。 | ✅ 已核查 | JC077_biyoushengling.cs | JcRulingBTests | R148 B07 · [裁定与预期](../规则契约/JC待裁定-2026-12-12.md) |
| JC078-1 | JC078 光能盾 | 快速行动：本回合中，为目标角色防止接下来将受到的所有伤害。 | ✅ 已核查 | JC078_guangnengdun.cs | P3PreventDamageTests | SCN-JC-ADMIT-078-PREVENT 本回合防止后续可防止的伤害，不防创伤。 |
| JC079-1 | JC079 圣婴 | [前缀] 公开（该角色不能被秘密派遣为暗藏者）1分值 | ✅ 已核查 | JC079_shengying.cs | JcAdmissionBTests | SCN-JC-ADMIT-079-PUBLIC、SCN-JC-ADMIT-079-SCORE 公开不能秘密派遣，圣婴进入计分区为一分。 |
| JC079-2 | JC079 圣婴 | 触发：当你赢取本地区时，将圣婴置入你的计分区，而非置入其拥有者的牌库底。 | ✅ 已核查 | JC079_shengying.cs | P3AreaWinTriggerTests | SCN-JC-ADMIT-079-SCORE 赢得本区时原版本进入计分区计一分，对手赢取不计分，换版不追踪。 |
| JC080-1 | JC080 凯拉·歌迪亚教授 | [前缀] 公开 声望 | ✅ 已核查 | JC080_kailagediyajiaoshou.cs | JcAdmissionBTests | SCN-JC-ADMIT-080-PUBLIC、SCN-JC-ADMIT-080-RENOWN、SCN-JC-ADMIT-080-MARK、SCN-JC-ADMIT-080-UNIQUE 教授公开且独有，正面未横置计入声望，地区全部对抗后按多数触发。 |
| JC080-2 | JC080 凯拉·歌迪亚教授 | 触发：每当你抓牌时，你可以在本地区上放置X个本方势力标记。X等于此次抓牌的数量。 | ✅ 已核查 | JC080_kailagediyajiaoshou.cs | P3DrawBatchTests | SCN-JC-ADMIT-080-DRAW 自己每批抓牌可以按本次抓牌数放本方势力标志，对手抓牌不计。 |
| JC081-1 | JC081 亚洛尔 | 灵体 除装备与祝福外不受附属 额外费用：展示任意数量的手牌，你每展示一张【圣贤】牌或者具有【圣】图标的牌，亚洛尔的所需费用就减少1。 | ✅ 已核查 | JC081_yaluoer.cs | JcAdmissionBTests | SCN-JC-ADMIT-081-SPIRIT、SCN-JC-ADMIT-081-ATTACH、SCN-JC-ADMIT-081-REDUCE、SCN-JC-ADMIT-081-UNIQUE 灵体只在本区领域领先时防伤。仅受装备与祝福结附。打出及现身展示圣贤或圣领域牌每张减一，双命中不叠加，零展示全额。亚洛尔独有。 |
| JC082-1 | JC082 索亚之书 | 选择一项： ·借阅：结附于目标角色 | ✅ 已核查 | JC082_suoyazhishu.cs | JCBugfixBatchTests | SCN-JC082-PLAYCHOICE-CHOOSE-THEN-TARGET、SCN-JC082-UNIQUE-OLD-USER 打出时先选借阅或收藏，再按模式选宿主，取消不扣费。索亚之书两模式共用独有名额。 |
| JC082-2 | JC082 索亚之书 | 持续：受此结附的角色获得［白眼］。 ·收藏：结附于本方秘社 | ✅ 已核查 | JC082_suoyazhishu.cs | JCBugfixBatchTests | SCN-JC082-A-ATTACH-GRANT、SCN-JC082-PLAYCHOICE-CHOOSE-THEN-TARGET 借阅只给受结附角色白眼，离场撤回。收藏结附本方秘社。 |
| JC082-3 | JC082 索亚之书 | 快速行动2，横置：本回合中，当你赢得下一次调查对抗时，你可以抓一张牌。 | ✅ 已核查 | JC082_suoyazhishu.cs | RuleManagementScenarioGapTests | R183 E01 · [裁定与预期](../规则契约/JC待裁定-2026-12-12.md) |
| JC083-1 | JC083 睿智的斯芬克司 | 准备步骤触发：选择一个数字，然后展示你牌库顶的一张牌。若所展示的牌的印刷费用和你选择的数字相同，则将该牌置于你手中。若不相同，将所展示的牌置于你的牌库底。 | ✅ 已核查 | JC083_ruizhidesifenkesi.cs | JcSecondATests | R167 B08 · [裁定与预期](../规则契约/JC待裁定-2026-12-12.md) |
| JC084-1 | JC084 街头混混 | 持续：若位于有本方势力标志的地区，街头混混获得［白星］。 | ✅ 已核查 | JC084_jietouhunhun.cs | P3PrereqKindTests | SCN-JC-ADMIT-084-OWN 所在地区有本方势力标志则获得白星，条件消失撤回。 |
| JC084-2 | JC084 街头混混 | 持续：若位于有敌方势力标志的地区，街头混混获得［白眼］。 | ✅ 已核查 | JC084_jietouhunhun.cs | P3PrereqKindTests | SCN-JC-ADMIT-084-ENEMY 所在地区有敌方势力标志则获得白眼，条件消失撤回。 |
| JC085-1 | JC085 复生行尸 | 持续：若你的资产区具有【死】，则复生行尸获得［白星］。 墓地 | ✅ 已核查 | JC085_fushengxingshi.cs | P2MoreCardsTests | SCN-JC-ADMIT-085-STAR 资产区具有死领域才得白星。末尾“墓地”接下行“行动”，并非此条额外条件。 |
| JC085-2 | JC085 复生行尸 | 行动：你可以从墓地中正面打出复生行尸，就如同其在你的手上一样。（你仍需要支付其费用，且需满足其忠诚需求。） | ✅ 已核查 | JC085_fushengxingshi.cs | P3GraveyardPlayTests | SCN-JC-ADMIT-085-GRAVE 可从墓地正面打出，仍须支付费用并指定地区。 |
| JC086-1 | JC086 窃尸人 | 进场触发：将你墓地中的目标角色牌置于你的手中。 | ✅ 已核查 | JC086_qieshiren.cs | P3TargetZoneTests | SCN-JC-ADMIT-086-BOUNCE 进场可将自己墓地的目标角色牌移回手牌，目标离开墓地后失效。 |
| JC087-1 | JC087 格鲁尼的走私客 | [前缀] 撤回 | ✅ 已核查 | JC087_gelunidezousike.cs | JcAdmissionBTests | SCN-JC-ADMIT-087-WITHDRAW 地区被赢取时撤回手牌，区别于普通角色归位。 |
| JC087-2 | JC087 格鲁尼的走私客 | 触发：当格鲁尼的走私客进入一个地区时，你可以令本地区的目标本方角色潜伏，若你如此做，在该地区上放置一个本方势力标志。 | ✅ 已核查 | JC087_gelunidezousike.cs | P3ActionOutcomeTests | SCN-JC-ADMIT-087-LATENT 进入地区可令本区本方角色潜伏，仅成功后在该区放一个本方势力标志。 |
| JC088-1 | JC088 职业杀手 | 现身触发：消灭位于本地区，且印刷费用小于或等于2的目标角色。 | ✅ 已核查 | JC088_zhiyeshashou.cs | JcAdmissionBTests | SCN-JC-ADMIT-088-DESTROY 现身仅能消灭本区印刷费用不超过二的目标角色，三费和异区角色排除。 |
| JC088-2 | JC088 职业杀手 | 快速行动2：潜伏。（将该角色翻面为暗藏者） | ✅ 已核查 | JC088_zhiyeshashou.cs | JcAdmissionBTests | SCN-JC-ADMIT-088-LATENT 快速付二潜伏自身，来源离场回场后旧行动不处理新版本。 |
| JC089-1 | JC089 毒血诅咒 | [前缀] 结附于目标角色 | ✅ 已核查 | JC089_duxuezuzhou.cs | JCBugfixBatch2Tests | SCN-JC-ADMIT-089-HOST 结附角色，减防与能力图标只作用于宿主。 |
| JC089-2 | JC089 毒血诅咒 | 持续：受此结附的角色获得-1防御力和［白刀］［黑刀］，并获得威名。 | ✅ 已核查 | JC089_duxuezuzhou.cs | P3RuntimeKeywordTests | SCN-JC-ADMIT-089-HOST 结附目标角色令宿主防御减一并获得白刀、黑刀和威名，失去结附时撤回。 |
| JC090-1 | JC090 灵魂契约 | [前缀] 结附于目标地区 | ✅ 已核查 | JC090_linghunqiyue.cs | P1NewCardsTests | SCN-JC090-1-NORMAL 结附目标地区，死亡触发把势力标志放到所附地区。 |
| JC090-2 | JC090 灵魂契约 | 触发：每当一个本方角色死亡时，在受此结附的地区上放置一个本方势力标记。 | ✅ 已核查 | JC090_linghunqiyue.cs | P3DeathBranchTests | SCN-JC090-1-NORMAL、SCN-JC090-1-CONTROLLED-THEN-DIED 本方角色死亡按死亡时控制者判定，含夺控后死亡，标志放在宿主地区。 |
| JC091-1 | JC091 谋杀 | 只能在行动阶段打出。 | ✅ 已核查 | JC091_mousha.cs | JcAdmissionCTests | SCN-JC091-HUMAN 同一合法目标在抓牌步骤被拒，留手且费用不变。 |
| JC091-2 | JC091 谋杀 | 快速行动：消灭目标人类角色。 | ✅ 已核查 | JC091_mousha.cs | JcAdmissionCTests | SCN-JC091-HUMAN 行动阶段真实打出，拒绝非人类，选中人类后消灭。 |
| JC092-1 | JC092 死灵召唤 | 行动：选择一个地区，将你墓地中的目标角色牌以暗藏者状态置于该地区。 | ✅ 已核查 | JC092_silingzhaohuan.cs | JcAdmissionCTests | SCN-JC092-PUBLIC 地区和己墓角色两个槽均经打出校验，结算按指定地区暗藏进场。 |
| JC092-2 | JC092 死灵召唤 | [FAQ] FAQ： ◆死灵召唤的行动能力可以指定墓地中带公开关键词的角色。 | ➖ 非效果 | JC092_silingzhaohuan.cs | JcAdmissionCTests | SCN-JC092-PUBLIC FAQ，公开限制秘密派遣，效果复活公开的JC098仍暗藏进场。 |
| JC093-1 | JC093 怨灵咒刃 | [前缀] 结附于目标角色 | ✅ 已核查 | JC093_yuanlingzhouren.cs | JcAdmissionCTests | SCN-JC093-TARGET 附属可选普通角色，不可选秘社或免装备者。 |
| JC093-2 | JC093 怨灵咒刃 | 快速行动，牺牲一个角色：受此结附的角色获得［黑刀］［黑星］直到回合结束。该能力每回合至多只能发动两次。 | ✅ 已核查 | JC093_yuanlingzhouren.cs | P3SacrificeCost2Tests | SCN-JC093-HOST 选择祭品并在入栈前牺牲，宿主得黑刀黑星，回合末撤销，第三次发动被拒。 |
| JC094-1 | JC094 威达的汀巴巴迪 | 行动，牺牲本地区的另一个角色：消灭目标角色或暗藏者。 | ✅ 已核查 | JC094_weidadetingbabadi.cs | P3SacrificeCostTests | SCN-JC094-LOCAL 祭品只能选同区本方其他正面角色，先牺牲后消灭目标，独有另验。 |
| JC095-1 | JC095 唐·格鲁尼 | [前缀] 领袖 声望 | ✅ 已核查 | JC095_tanggeluni.cs | JcAdmissionCTests | SCN-JC095-RENOWN 领袖与其他名字共用限额，地区对抗结束时竖置声望取得标志，横置不贡献，另见SCN-JC095-LEADER。 |
| JC095-2 | JC095 唐·格鲁尼 | 进场触发：将本地区上的所有敌方势力标志移除，然后放置等量的本方势力标志。 | ✅ 已核查 | JC095_tanggeluni.cs | JcSecondCTests | R168 C01 · [裁定与预期](../规则契约/JC待裁定-2026-12-12.md) |
| JC096-1 | JC096 阿格里帕之犬 | 快速行动1，横置，牺牲一个角色：抓一张牌。 | ✅ 已核查 | JC096_agelipazhiquan.cs | P3SacrificeCost2Tests | SCN-JC096-SELF 付费横置后允许牺牲自身，来源进墓不取消抓一，独有另验。 |
| JC097-1 | JC097 阿斯旺 | 隐匿（该角色不能正面打出，只能以秘密派遣方式作为暗藏者进场。） 袭击X，X等于你墓地中角色牌的数量。 | ✅ 已核查 | JC097_asiwang.cs | JcSecondCTests | R169 C02 · [裁定与预期](../规则契约/JC待裁定-2026-12-12.md) |
| JC098-1 | JC098 陷入疯狂的人群 | [前缀] 公开（该角色不能被秘密派遣为暗藏者） | ✅ 已核查 | JC098_xianrufengkuangderenqun.cs | JcAdmissionCTests | SCN-JC098-PUBLIC 真卡从手牌派遣被拒，普通角色对照可派遣。 |
| JC098-2 | JC098 陷入疯狂的人群 | 持续：本地区略过调查对抗步骤。 | ✅ 已核查 | JC098_xianrufengkuangderenqun.cs | JCBugfixBatch3Tests | SCN-JC098-SKIP 置于第一或第二地区均只跳过当地调查，仍进入战斗。 |
| JC099-1 | JC099 徘徊的鬼魂 | [前缀] 灵体 | ✅ 已核查 | JC099_paihuaideguihun.cs | JcAdmissionCTests | SCN-JC099-SPIRIT 灵体在领域占优时防伤，失去关键词后不防止。 |
| JC099-2 | JC099 徘徊的鬼魂 | 现身触发：将你牌库顶的一张牌封印在本地区的目标敌方角色上。 | ✅ 已核查 | JC099_paihuaideguihun.cs | P2MoreCardsTests | SCN-JC099-SEAL 将真实牌库顶取离牌库，封印于指定敌方角色。 |
| JC099-3 | JC099 徘徊的鬼魂 | 持续：只要徘徊的鬼魂在场且未横置，所有其上有牌封印的敌方角色失去魔法领域图标。 | ✅ 已核查 | JC099_paihuaideguihun.cs | JcRulingCTests | R149 C03、R178 C16 · [裁定与预期](../规则契约/JC待裁定-2026-12-12.md) |
| JC100-1 | JC100 尖牙幻象 | [前缀] 灵体 | ✅ 已核查 | JC100_jianyahuanxiang.cs | RuleManagementScenarioGapTests | SCN-JC100-KW-PRESENT 当前灵体有效，受压制后失效。 |
| JC100-2 | JC100 尖牙幻象 | 现身触发：你可以将尖牙幻象封印在本地区的目标角色上。 | ✅ 已核查 | JC100_jianyahuanxiang.cs | P2MoreCardsTests | SCN-JC100-2-SEAL-ON-HOST 现身自身封印于目标角色，宿主离场后回手。 |
| JC100-3 | JC100 尖牙幻象 | 触发：当尖牙幻象被封印在一个角色上时，你可以支付1，若你如此做，令该角色获得-1防御力直到回合结束。 | ✅ 已核查 | JC100_jianyahuanxiang.cs | RuleManagementIdentityTests | SCN-JC100-3-NORMAL 宿主同版本时减防，离场或换版不生效，放弃与拒付闭锁另见SCN-JC100-DECLINE-TRIGGER-PUBLISHES-UNLOCKED-RESPONSE。 |
| JC101-1 | JC101 直视深渊 | [前缀] 结附于目标角色 | ✅ 已核查 | JC101_zhishishenyuan.cs | JcAdmissionCTests | SCN-JC101-TARGET 选择角色，不受禁装备影响，不可选秘社。 |
| JC101-2 | JC101 直视深渊 | 持续：受此结附的角色，其印刷文本框视作空白，且失去所有魔法领域图标。（不影响能力栏内的能力图标） | ✅ 已核查 | JC101_zhishishenyuan.cs | JcRulingCTests | R150 C04 · [裁定与预期](../规则契约/JC待裁定-2026-12-12.md) |
| JC102-1 | JC102 妖火 | 只能在行动阶段打出。 | ✅ 已核查 | JC102_yaohuo.cs | JcAdmissionCTests | SCN-JC102-DAMAGE 抓牌步骤拒绝且不扣费，行动阶段允许快速打出。 |
| JC102-2 | JC102 妖火 | 快速行动：对目标角色造成1点伤害。 | ✅ 已核查 | JC102_yaohuo.cs | JcAdmissionCTests | SCN-JC102-DAMAGE 正常结算仅对所选角色造成一点伤害。 |
| JC103-1 | JC103 丧失理智的画家 | 快速行动，横置：本回合中你下一张正面打出或翻面的【梦境行者】牌，所需费用减少1。 | ✅ 已核查 | JC103_sangshilizhidehuajia.cs | JcSecondCTests | R170 C05 · [裁定与预期](../规则契约/JC待裁定-2026-12-12.md) |
| JC104-1 | JC104 占卜师 | 进场触发：预测3。（检视你牌库顶的三张牌，将其中任意数量的牌以任意顺序至于你的牌库顶，将其余的牌以任意顺序置于你的牌库底。） | ✅ 已核查 | JC104_zhanbushi.cs | JCRealCardChoiceTests | SCN-JC104-PREDICT 真实进场触发的预测窗在结算中开启，三张的顶底回包及顺序另由P4PredictionTests验证。 |
| JC105-1 | JC105 噩梦领主 | [前缀] 灵体 | ✅ 已核查 | JC105_emenglingzhu.cs | RuleManagementKeywordTests | SCN-JC105-KW-PRESENT 实例灵体按当前资格判断，非仅查询模板。 |
| JC105-2 | JC105 噩梦领主 | 持续：所有其他本方灵体角色获得［白星］。 | ✅ 已核查 | JC105_emenglingzhu.cs | JcRulingCTests | R151 C06 · [裁定与预期](../规则契约/JC待裁定-2026-12-12.md) |
| JC105-3 | JC105 噩梦领主 | 触发：当另一个本方灵体角色死亡时，你可以支付2，若如此做，则将该角色封印在目标角色上，而非置入墓地。 | ✅ 已核查 | JC105_emenglingzhu.cs | P3DeathSealTests | SCN-JC105-B-TEMP-SPIRIT-DIED 临时灵体死亡可在发动时付二并将其封印，拒付不入栈。 |
| JC106-1 | JC106 酒神秘仪 | 快速行动：本回合中，目标角色上的所有［黑星］和［白星］能力图标都替换为［黑刀］，并获得灵体。 | ✅ 已核查 | JC106_jiushenmiyi.cs | JCBugfixBatch4Tests | SCN-JC106-REWRITE 实际打出授灵体并防伤，白星先授再换刀且重复使用不重复计刀。 |
| JC107-1 | JC107 崩塌的时空 | 行动：消灭目标附属或资产。 | ✅ 已核查 | JC107_bengtadeshikong.cs | P3TargetZoneTests | R175 C11 · [裁定与预期](../规则契约/JC待裁定-2026-12-12.md) |
| JC108-1 | JC108 乔治·帕佐，织梦人 | 快速行动1，横置：将你牌库顶的一张牌封印在目标角色上。 | ✅ 已核查 | JC108_qiaozhipazuozhimengren.cs | JCBugfixBatch3Tests | SCN-JC108-SEAL 发动后牌库顶可封在自身，独有另验。 |
| JC108-2 | JC108 乔治·帕佐，织梦人 | 持续：只要乔治·帕佐，织梦人在场，所有其上有牌封印的敌方角色于重置步骤中不能被重置。 | ✅ 已核查 | JC108_qiaozhipazuozhimengren.cs | P3NoUntapSealedTests | SCN-JC108-RESET 重置步骤封有牌的敌方角色不竖置，无封牌对照照常。 |
| JC109-1 | JC109 沉沦的巴德勒 | 结束步骤触发：从你的牌库中寻找一张灵体角色牌，将该牌封印在沉沦的巴德勒上，然后洗牌。 | ✅ 已核查 | JC109_chenlundebadelei.cs | P2MoreCardsTests | SCN-JC109-SEARCH 结束步骤检索限灵体角色，真实入栈后封印在自身，非灵体留库。 |
| JC109-2 | JC109 沉沦的巴德勒 | 持续：每有一张牌被封印在其上，沉沦的巴德勒就获得一个［黑刀］。 | ✅ 已核查 | JC109_chenlundebadelei.cs | P3ScaledGrantTests | SCN-JC109-BLADES 封印两张得两枚黑刀，回手一张后减少一枚。 |
| JC110-1 | JC110 闲人的绿地 | [前缀] 灵体 手牌 | ✅ 已核查 | JC110_xianrendelvdi.cs | RuleManagementScenarioGapTests | SCN-JC110-KW-PRESENT 灵体当前资格可被压制，手牌为后一能力的发动区域，独有按控制者计算。 |
| JC110-2 | JC110 闲人的绿地 | 行动4：将闲人的绿地封印在目标角色上。 | ✅ 已核查 | JC110_xianrendelvdi.cs | P3HandActivateTests | SCN-JC110-1-SEAL-FROM-HAND 从手牌付费发动并封印自身，非法宿主拒绝。 |
| JC110-3 | JC110 闲人的绿地 | 触发：当闲人的绿地被封印在一个角色上时，你可以横置或重置该角色。 | ✅ 已核查 | JC110_xianrendelvdi.cs | TriggerSystemBatchTests | SCN-JC110-2-NORMAL 封印后可选择横置或重置原宿主，换版不落到新宿主。 |
| JC111-1 | JC111 混沌蝴蝶 | [前缀] 灵体 不能被装备结附 | ✅ 已核查 | JC111_hundunhudie.cs | JcAdmissionCTests | SCN-JC111-EQUIPMENT 灵体防伤另见SCN-JC111-SPIRIT，两个装备均拒绝，非装备仍可结附。 |
| JC111-2 | JC111 混沌蝴蝶 | 快速行动1：检视目标玩家牌库顶的一张牌。 | ✅ 已核查 | JC111_hundunhudie.cs | P3PlayerTargetTests | SCN-JC111-PEEK 付一私下检视指定玩家牌库顶，双方牌序均不变，不横置。 |
| JC111-3 | JC111 混沌蝴蝶 | 快速行动，横置：将目标玩家的牌库洗牌。 | ✅ 已核查 | JC111_hundunhudie.cs | P3PlayerTargetTests | SCN-JC111-SHUFFLE 先横置再洗目标玩家牌库，只改变其牌序。 |
| JC112-1 | JC112 黑猫 | [前缀] 公开 不能被装备结附 | ✅ 已核查 | JC112_heimao.cs | JcAdmissionCTests | SCN-JC112-EQUIPMENT 公开派遣门禁见SCN-JC112-PUBLIC，禁装备不拦非装备。 |
| JC112-2 | JC112 黑猫 | 快速行动，牺牲黑猫：本回合中，你下一张正面打出，且具有魔法领域图标的牌，其所需费用减少1。 | ✅ 已核查 | JC112_heimao.cs | JcSecondCTests | R170 C05 · [裁定与预期](../规则契约/JC待裁定-2026-12-12.md) |
| JC113-1 | JC113 无形捣蛋精 | [前缀] 灵体 | ✅ 已核查 | JC113_wuxingdaodanjing.cs | JcAdmissionCTests | SCN-JC113-SPIRIT 真实领域占优时防伤，压制灵体后不防止。 |
| JC113-2 | JC113 无形捣蛋精 | 进场强制触发：每位玩家各牺牲一个附属。 | ✅ 已核查 | JC113_wuxingdaodanjing.cs | JCBrownBatchTests | R175 C11 · [裁定与预期](../规则契约/JC待裁定-2026-12-12.md) |
| JC114-1 | JC114 好奇的黑客 | 行动1，横置：目标玩家展示其手牌。你可以从中选择一张，并牺牲好奇的黑客，若你如此做，该玩家弃掉你所选择的牌。 | ✅ 已核查 | JC114_haoqideheike.cs | RuleManagementActionOutcomeTests | SCN-JC114-1-NORMAL 真实发动后目标玩家展示手牌，主动牺牲成功才弃指定牌，拒绝或被防止均不弃。 |
| JC115-1 | JC115 备用资金 | [前缀] 结附于本方秘社 | ✅ 已核查 | JC115_beiyongzijin.cs | JcAdmissionCTests | SCN-JC115-COUNCIL 对方秘社拒绝，本方秘社真实打出结附。 |
| JC115-2 | JC115 备用资金 | 快速行动，横置：你获得1。 | ✅ 已核查 | JC115_beiyongzijin.cs | JcSecondCTests | R171 C07 · [裁定与预期](../规则契约/JC待裁定-2026-12-12.md) |
| JC115-3 | JC115 备用资金 | [FAQ] FAQ： ◆备用资金的快速行动获得临时费用的能力不可被响应。 ◆若对方使用能力消灭附属（如纵火狂），我方响应横置备用资金获得1点临时费用，即使堆叠已清空，这1点费用仍可在同一步骤内使用。步骤结束时，未使用的临时费用清除。 | ➖ 非效果 | JC115_beiyongzijin.cs | JcSecondCTests | SCN-JC-DEC12-C07 FAQ，临时费用不以堆叠清空为失效点，取费不入栈另由P3TemporaryManaTests验证。 |
| JC116-1 | JC116 柯尔特巨蟒左轮 | 结附于目标角色 撤回（当所在的地区被赢取时，将该牌移回其拥有者手上，而非置于牌库底。） | ✅ 已核查 | JC116_keertejumangzuolun.cs | P3KeywordsTests | SCN-JC116-WITHDRAW 赢区时附属本人撤回，宿主正常归库，角色选择见SCN-JC116-TARGET。 |
| JC116-2 | JC116 柯尔特巨蟒左轮 | 持续：受此结附的角色获得［黑刀］。 | ✅ 已核查 | JC116_keertejumangzuolun.cs | JCBrownBatchTests | SCN-JC116-BLADE 宿主战斗仅加一，不因同时登记黑刀重复增加。 |
| JC116-3 | JC116 柯尔特巨蟒左轮 | [FAQ] FAQ： ◆柯尔特巨蟒左轮的撤回能力仅柯尔特巨蟒左轮拥有，若其所在地区被赢取，将柯尔特巨蟒左轮回手，而非其结附的角色。 | ➖ 非效果 | JC116_keertejumangzuolun.cs | P3KeywordsTests | SCN-JC116-WITHDRAW FAQ，真实地区归位后仅撤回附属回手，宿主归库。 |
| JC117-1 | JC117 红眼航班 | [前缀] 结附于本方秘社 | ✅ 已核查 | JC117_hongyanhangban.cs | JcAdmissionCTests | SCN-JC117-COUNCIL 指定本方秘社结附，对方秘社不合法。 |
| JC117-2 | JC117 红眼航班 | 快速行动1，横置：将目标本方角色移动到目标地区。该能力只能在行动阶段发动。 | ✅ 已核查 | JC117_hongyanhangban.cs | RuleManagementTargetTests | SCN-JC117-1-LEGAL 真实发动把本方角色移动至另一地区，拒绝敌方及原地目标。 |
| JC117-3 | JC117 红眼航班 | [FAQ] FAQ： ◆若对方的卡牌或能力，对指定的目标角色有位置要求（比如巨石阵看护人的触发能力要求必须是位于相同地区的角色），你可以通过响应发动红眼航班将该角色移动至其他地区，以令该卡牌或能力因目标不合法而失效。 ◆将一个角色移动时，必须是进入另一个地区，而不能选择他正位于的那个地区，也就是说，不能原地移动。 | ➖ 非效果 | JC117_hongyanhangban.cs | RuleManagementTargetTests | SCN-JC117-1-SAME-AREA-REJECTED FAQ，同区目的地在候选和权威校验均被拒，不额外推断所有其他效果的地区复检。 |
| JC118-1 | JC118 停战协议 | 只能在行动阶段打出。 | ✅ 已核查 | JC118_tingzhanxieyi.cs | JcAdmissionCTests | SCN-JC118-SKIP 抓牌步骤拒绝，行动阶段快速打出。 |
| JC118-2 | JC118 停战协议 | 快速行动：选择目标地区，本回合中该地区略过对抗阶段。 | ✅ 已核查 | JC118_tingzhanxieyi.cs | JcAdmissionCTests | SCN-JC118-SKIP 真实打出令指定地区三类对抗本回合跳过，其他地区和下回合不受影响。 |
| JC119-1 | JC119 守秘人 | 现身触发：将你的一张手牌背面朝上封印在守秘人上。（你的对手不能检视该牌） | ✅ 已核查 | JC119_shoumiren.cs | P2MoreCardsTests | SCN-JC119-PRIVATE 本人经网关选手牌背面封印，投影仅本人可检视。 |
| JC119-2 | JC119 守秘人 | 死亡触发：展示封印在守秘人上的所有牌，你可以打出其中一张牌，视作他具有【快速】且不需要支付其费用（但仍需满足忠诚需求）。将不打出的牌移回其拥有者手上。 | ✅ 已核查 | JC119_shoumiren.cs | JcSecondCTests | R172 C08、R173 C09、R174 C10 · [裁定与预期](../规则契约/JC待裁定-2026-12-12.md) |
| JC120-1 | JC120 庄严圣像 | [前缀] 结附于目标地区 | ✅ 已核查 | JC120_zhuangyanshengxiang.cs | P3AreaWinTriggerTests | SCN-JC120-ASSET 从手牌按目标地区真实打出并结附，保留地区标识。 |
| JC120-2 | JC120 庄严圣像 | 触发：当你赢取本地区时，将庄严圣像置入你的资产区，令其成为一个资产。 | ✅ 已核查 | JC120_zhuangyanshengxiang.cs | P3AreaWinTriggerTests | SCN-JC120-ASSET 本方赢区在归位前转正面资产，敌方赢区则归库。 |
| JC121-1 | JC121 空鸣御守 | [前缀] 公开 灵体 不能移动 | ✅ 已核查 | JC121_kongmingyushou.cs | JcAdmissionCTests | R150 C04、R175 C11 · [裁定与预期](../规则契约/JC待裁定-2026-12-12.md) |
| JC121-2 | JC121 空鸣御守 | 进场触发：将空鸣御守结附于位于本地区的目标本方角色。 | ✅ 已核查 | JC121_kongmingyushou.cs | P3AttachSelfTests | R175 C11、R176 C12、R177 C13 · [裁定与预期](../规则契约/JC待裁定-2026-12-12.md) |
| JC121-3 | JC121 空鸣御守 | 触发：每当受此结附的角色将受到伤害时，该伤害改为对空鸣御守造成。 | ✅ 已核查 | JC121_kongmingyushou.cs | P3DamageRedirectTests | SCN-JC121-REDIRECT-HOST-DAMAGE 宿主受伤改由结附御守承受。 |
| JC122-1 | JC122 哈克·亚当斯 | 快速行动2：在目标角色或暗藏者上放置一个锁定标记。 | ✅ 已核查 | JC122_hakeyadangsi.cs | JCBrownBatchTests | SCN-JC122-LOCK 使用实际能力在暗藏者上放置锁定标记，独有另验。 |
| JC122-2 | JC122 哈克·亚当斯 | 持续：只要哈克·亚当斯在场，所有具有锁定标记的角色或暗藏者不能翻面。 | ✅ 已核查 | JC122_hakeyadangsi.cs | P3RulingBatchTests | SCN-JC122-BLOCK 已锁定者不能现身或潜伏，来源离场恢复。 |
| JC123-1 | JC123 饮魂者朱迪 | 快速行动2：在目标角色或暗藏者上放置一个锁定标记。 | ✅ 已核查 | JC123_yinhunzhezhudi.cs | JCBrownBatchTests | SCN-JC123-LOCK 实际发动后暗藏者取得锁定标记，独有另验。 |
| JC123-2 | JC123 饮魂者朱迪 | 持续：只要饮魂者朱迪在场，所有具有锁定标记的角色或暗藏者失去所有［黑星］和［白星］能力图标。 | ✅ 已核查 | JC123_yinhunzhezhudi.cs | JcRulingCTests | R152 C14 · [裁定与预期](../规则契约/JC待裁定-2026-12-12.md) |
| JC124-1 | JC124 尼古拉斯·勒梅 | 行动3：在目标角色上放置一个哲人石标志。 | ✅ 已核查 | JC124_nigulasileimei.cs | P4PhilosopherStoneTests | SCN-JC124-STONE 使用实际行动给目标角色放置哲人石标志，独有另验。 |
| JC124-2 | JC124 尼古拉斯·勒梅 | 强制触发：当具有哲人石标志的角色死亡时，将其从墓地移回场上，并由其拥有者操控。该能力在尼古拉斯·勒梅离场后仍然生效。 | ✅ 已核查 | JC124_nigulasileimei.cs | P4PhilosopherStoneTests | SCN-JC124-DEATH-RETURN 有标志时死亡回场交给拥有者，来源离场仍有效，换版不能复活新身份。 |
| JC125-1 | JC125 无知路人 | 持续：名称为无知路人的牌，构筑时在牌组中的数量没有限制。 | ➖ 非效果 | — | DeckCopyLimitTests | SCN-JC125-UNLIMITED-COPIES 构筑非对局效果，UnlimitedDeckCopies 由 DeckCopyLimit 与 GameDeckValidator 消费，真实六十张同名通过校验。 |
| JC126-1 | JC126 产业扩张 | 行动：将你牌库顶的一张牌正面置入你的资产区，令其成为一个资产。 | ✅ 已核查 | JC126_chanyekuozhang.cs | P3ZoneConvertTests | SCN-JC126-ASSET 本方顶牌离库转正面资产，可用费用增加一。 |
| JC127-1 | JC127 终局 | 行动：选择目标地区，移除该地区上的所有势力标志。然后若该地区有三个或更多时间标志，则消灭该地区上的所有角色。 | ✅ 已核查 | JC127_zhongju.cs | P3MarkerAreaTests | SCN-JC127-MARKS 清双方势力标志，三枚时间标志消灭双方角色，两枚不消灭。 |
| JC128-1 | JC128 替罪羊 | 行动：选择目标敌方玩家，除非他选择并移除三个他所拥有的势力标志，否则该玩家牺牲一个角色。 | ✅ 已核查 | JC128_tizuiyang.cs | P3MultiSacrificeTests | R153 C15 · [裁定与预期](../规则契约/JC待裁定-2026-12-12.md) |
| JC129-1 | JC129 操控心智 | 行动：你获得目标敌方角色的控制权直到回合结束。 | ✅ 已核查 | JC129_caokongxinzhi.cs | P3ControlTransferTests | SCN-JC129-CONTROL 夺控不改拥有者及地区，本回合末还给原控制者。 |
| JC130-1 | JC130 深入研究 | 行动：抓两张牌，然后弃一张手牌。 | ✅ 已核查 | JC130_shenruyanjiu.cs | RuleManagementActionOutcomeTests | SCN-JC130-1-NORMAL 抓二后弃一，禁抓不弃，网络请求顺序见SCN-JC130-NETWORK-DRAW-BEFORE-DISCARD。 |
| JC131-1 | JC131 空投物资 | 行动：从你的牌库中寻找一张牌，将该牌置于你的手中，然后洗牌。 | ✅ 已核查 | JC131_kongtouwuzi.cs | P2SearchCardsTests | SCN-JC131-SEARCH 从己方牌库任取一张入手，检索窗口另由JCRealCardTableTests验证。 |
| JC132-1 | JC132 构筑静态障壁 | 行动：选择目标地区，横置所有位于该地区的角色。 | ✅ 已核查 | JC132_gouzhujingtaizhangbi.cs | P3MassTests | SCN-JC132-TAP 指定地区双方角色横置，另一地区角色不受影响。 |
| JC133-1 | JC133 操控死尸 | 行动：选择目标地区，令你墓地中的目标角色牌正面进场并置于该地区，该角色额外具有不死生物类别。 | ✅ 已核查 | JC133_caokongsishi.cs | P3PutToAreaTests | SCN-JC133-REVIVE 真实选择地区与己方墓地角色，正面进场保留原类别并加不死生物。 |
| JC133-2 | JC133 操控死尸 | [FAQ] FAQ： ◆当玩家使用操控死尸的能力选择一个带有混乱关键词的角色时，需要随机选择进入的地区，而非直接进入操控死尸选择的地区。 | ➖ 非效果 | JC133_caokongsishi.cs | JcAdmissionCTests | SCN-JC133-CHAOS FAQ，真实混乱角色从墓地进场时按随机结果落在另一区。 |
| JC134-1 | JC134 审判 | 行动：每位玩家牺牲一个资产。 | ✅ 已核查 | JC134_shenpan.cs | P3MultiSacrificeTests | SCN-JC134-SACRIFICE 由先手起各席牺牲一个资产，双方均实际离开资产区。 |
| JC134-2 | JC134 审判 | [FAQ] FAQ： ◆牺牲的资产可以选择已横置的资产。 | ➖ 非效果 | JC134_shenpan.cs | JcAdmissionCTests | SCN-JC134-TAPPED FAQ，唯一的横置资产可被选择牺牲，另一席没有资产时跳过。 |
| JC135-1 | JC135 余震 | 额外费用：支付X费。 | ✅ 已核查 | JC135_yuzhen.cs | P4ExtraCostTests | SCN-JC135-EXTRA 额外费用取附属印刷费用，零费不加价，费用不足不扣费也不入栈。 |
| JC135-2 | JC135 余震 | 快速行动：消灭目标印刷费用为X的附属。 | ✅ 已核查 | JC135_yuzhen.cs | P4ExtraCostTests | R175 C11 · [裁定与预期](../规则契约/JC待裁定-2026-12-12.md) |
