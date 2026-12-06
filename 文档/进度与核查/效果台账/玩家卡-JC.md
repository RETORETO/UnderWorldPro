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
- ➖ 非效果 17 ｜ ⬜ 未开始 1 ｜ 🟡 已接线 244 ｜ ✅ 已核查 0 ｜ ⛔ 阻塞 0
- 待拆分可疑切分：**0** 条（备注列带 `⚠待拆分`，人工修文字即可）

| # | 卡号 卡名 | 效果（卡面原文） | 状态 | 实现位置 | 单测 | 备注 |
|---|---|---|---|---|---|---|
| JC001-1 | JC001 通灵猫头鹰 | [前缀] 不能被装备结附 | 🟡 已接线 | JC001_tonglingmaotouying.cs | JC001_tonglingmaotouying.cs | JC001Tests |
| JC001-2 | JC001 通灵猫头鹰 | 持续：若你的资产区具有【心心】，则通灵猫头鹰获得［白眼］。 | 🟡 已接线 | JC001_tonglingmaotouying.cs | JC001_tonglingmaotouying.cs | JC001Tests |
| JC002-1 | JC002 巨石阵看护人 | 现身触发：横置本地区的目标角色。 | 🟡 已接线 | JC002_jushizhenkanhuren.cs | JC002_jushizhenkanhuren.cs | JC002003LostTargetTests / JC002TriggerChainTests |
| JC003-1 | JC003 帷幕护卫 | 快速行动2，横置：横置目标角色或暗藏者。 | 🟡 已接线 | JC003_weimuhuwei.cs | JC003_weimuhuwei.cs | — |
| JC004-1 | JC004 力场法师 | 进场触发：选择本地区的目标角色。横置该角色。若该角色已横置，则改为将其移回其拥有者手上。 | 🟡 已接线 | JC004_lichangfashi.cs | JC004_lichangfashi.cs | — |
| JC005-1 | JC005 裂解术 | 快速行动：消灭目标结附于角色的附属。若你的资产区具有【心】，则改为消灭目标附属。 | 🟡 已接线 | JC005_liejieshu.cs | JC005_liejieshu.cs | JC005Tests |
| JC006-1 | JC006 逆转异界之门 | 快速行动：将目标具有魔法领域图标的角色移回其拥有者手上。 | 🟡 已接线 | JC006_nizhuanyijiezhimen.cs | JC006_nizhuanyijiezhimen.cs | — |
| JC007-1 | JC007 常春藤派学者 | 进场触发：从你的牌库中寻找一张印刷费用小于或等于2的法术或书籍牌，展示该牌后置于你的手中，然后洗牌。 | 🟡 已接线 | JC007_changchuntengpaixuezhe.cs | JC007_changchuntengpaixuezhe.cs | — |
| JC008-1 | JC008 灵能激发 | 快速行动：本回合中，目标角色获得+1防御力和［黑刀］。 | 🟡 已接线 | JC008_lingnengjifa.cs | JC008_lingnengjifa.cs | — |
| JC008-2 | JC008 灵能激发 | [FAQ] FAQ： ◆灵能激发的快速行动能力不能在分配战斗伤害阶段使用。 | ➖ 非效果 | JC008_lingnengjifa.cs | JC008_lingnengjifa.cs | — |
| JC009-1 | JC009 远东六号科研所 | [前缀] 结附于本方秘社 | 🟡 已接线 | JC009_yuandongliuhaokeyansuo.cs | JC009_yuandongliuhaokeyansuo.cs | — |
| JC009-2 | JC009 远东六号科研所 | 进场触发：将目标角色封印在远东六号科研所上，然后遏制1。 | 🟡 已接线 | JC009_yuandongliuhaokeyansuo.cs | JC009_yuandongliuhaokeyansuo.cs | — |
| JC009-3 | JC009 远东六号科研所 | [FAQ] FAQ： ◆远东六号科研所进场时，你可以选择一个角色，把该角色封印在远东六号科研所上。被封印的角色离场，且牌面视作空白。当远东六号科研所离场时，被封印的角色牌移回其拥有者手上， ◆远东六号科研所的触发能力，如果未能成功将一个角色封印在其上，则之后的遏制1 能力无法结算。 | ➖ 非效果 | JC009_yuandongliuhaokeyansuo.cs | JC009_yuandongliuhaokeyansuo.cs | — |
| JC010-1 | JC010 青手费南迪尔 | [前缀] 领袖 灵体 | 🟡 已接线 | JC010_qingshoufeinandier.cs | JC010_qingshoufeinandier.cs | — |
| JC010-2 | JC010 青手费南迪尔 | 快速行动，横置：消灭目标已横置的角色。 | 🟡 已接线 | JC010_qingshoufeinandier.cs | JC010_qingshoufeinandier.cs | — |
| JC011-1 | JC011 德莫斯提尼，大魔法师 | [前缀] 领袖 声望 | 🟡 已接线 | JC011_demositinidamofashi.cs | JC011_demositinidamofashi.cs | — |
| JC011-2 | JC011 德莫斯提尼，大魔法师 | 现身触发：横置所有位于本地区的敌方角色。 | 🟡 已接线 | JC011_demositinidamofashi.cs | JC011_demositinidamofashi.cs | — |
| JC012-1 | JC012 帷幕守望徽记 | [前缀] 结附于本方秘社 | 🟡 已接线 | JC012_weimushouwanghuiji.cs | JC012_weimushouwanghuiji.cs | JC012_015_030_035_060Tests |
| JC012-2 | JC012 帷幕守望徽记 | 快速行动，横置：本回合中你下一张正面打出或翻面的【帷幕守望】牌的所需费用减少1。 | 🟡 已接线 | JC012_weimushouwanghuiji.cs | JC012_weimushouwanghuiji.cs | JC012_015_030_035_060Tests |
| JC012-3 | JC012 帷幕守望徽记 | 快速行动1，横置，牺牲帷幕守望徽记：横置目标角色。 | 🟡 已接线 | JC012_weimushouwanghuiji.cs | JC012_weimushouwanghuiji.cs | JC012_015_030_035_060Tests |
| JC013-1 | JC013 貘 | [前缀] 灵体 不能被装备结附 | 🟡 已接线 | JC013_mo.cs | JC013_mo.cs | — |
| JC013-2 | JC013 貘 | 行动，牺牲貘：横置目标角色或附属，然后消灭该角色或附属上封印的所有牌。 | 🟡 已接线 | JC013_mo.cs | JC013_mo.cs | — |
| JC014-1 | JC014 公路骑士 | 公开（该角色不能被秘密派遣为暗藏者） 机动（在对抗阶段开始时，你可以将该角色移动至另一个地区。） | 🟡 已接线 | JC014_gongluqishi.cs | JC014_gongluqishi.cs | JC014_068Tests |
| JC015-1 | JC015 驱魔人 | 行动，横置，牺牲驱魔人：消灭目标非人类且印刷费用大于或等于3的敌方角色。 | 🟡 已接线 | JC015_qumoren.cs | JC015_qumoren.cs | — |
| JC016-1 | JC016 执行部精锐 | [前缀] 撤回 杀伤1 | 🟡 已接线 | JC016_zhixingbujingrui.cs | JC016_zhixingbujingrui.cs | — |
| JC016-2 | JC016 执行部精锐 | 持续：若所在的地区没有敌方角色，执行部精锐就获得［白眼］［黑星］。 | 🟡 已接线 | JC016_zhixingbujingrui.cs | JC016_zhixingbujingrui.cs | — |
| JC017-1 | JC017 除咒师 | 进场触发：消灭目标角色上的所有敌方附属。本回合中，该角色获得屏障。（屏障角色不能成为敌方卡牌或能力的目标。） | 🟡 已接线 | JC017_chuzhoushi.cs | JC017_chuzhoushi.cs | — |
| JC018-1 | JC018 魔刃传人 | 持续：你的资产区内每有一个【心】，魔刃传人就获得一个［黑刀］。 | 🟡 已接线 | JC018_morenchuanren.cs | JC018_morenchuanren.cs | — |
| JC018-2 | JC018 魔刃传人 | 威名：当你在一场战斗中获胜时，在该地区放置一个势力标记。 | 🟡 已接线 | JC018_morenchuanren.cs | JC018_morenchuanren.cs | — |
| JC019-1 | JC019 弥尔顿的镇魔枪 | [前缀] 结附于目标角色 | 🟡 已接线 | JC019_mierdundezhenmoqiang.cs | JC019_mierdundezhenmoqiang.cs | — |
| JC019-2 | JC019 弥尔顿的镇魔枪 | 持续：受此结附的角色获得［黑刀］，并获得“快速行动，横置：此角色对位于本地区的目标非人类角色造成1点伤害，该伤害不能被防止”的能力。 | 🟡 已接线 | JC019_mierdundezhenmoqiang.cs | JC019_mierdundezhenmoqiang.cs | — |
| JC019-3 | JC019 弥尔顿的镇魔枪 | [FAQ] FAQ： ◆若要使用弥尔顿的镇魔枪给予的快速行动能力，需要横置其所结附的角色，而非弥尔顿的镇魔枪本身。 | ➖ 非效果 | JC019_mierdundezhenmoqiang.cs | JC019_mierdundezhenmoqiang.cs | — |
| JC020-1 | JC020 隐蔽的飞刀 | [前缀] 结附于目标角色 | 🟡 已接线 | JC020_yinbidefeidao.cs | JC020_yinbidefeidao.cs | JC020Tests |
| JC020-2 | JC020 隐蔽的飞刀 | 快速行动，横置：横置本地区的目标暗藏者。 | 🟡 已接线 | JC020_yinbidefeidao.cs | JC020_yinbidefeidao.cs | JC020Tests |
| JC020-3 | JC020 隐蔽的飞刀 | 快速行动，牺牲隐蔽的飞刀：对本地区的目标角色造成1点伤害。、 | 🟡 已接线 | JC020_yinbidefeidao.cs | JC020_yinbidefeidao.cs | JC020Tests |
| JC020-4 | JC020 隐蔽的飞刀 | [FAQ] FAQ： ◆隐蔽的飞刀的能力，不需要横置其所结附的角色，只要横置隐蔽的飞刀本身即可发动。 | ➖ 非效果 | JC020_yinbidefeidao.cs | JC020_yinbidefeidao.cs | JC020Tests |
| JC021-1 | JC021 狭路相逢 | 只能在行动阶段打出。 | 🟡 已接线 | JC021_xialuxiangfeng.cs | JC021_xialuxiangfeng.cs | — |
| JC021-2 | JC021 狭路相逢 | 快速行动：选择目标本方角色和/或目标敌方角色，将这些角色移动到目标地区。 | 🟡 已接线 | JC021_xialuxiangfeng.cs | JC021_xialuxiangfeng.cs | — |
| JC021-3 | JC021 狭路相逢 | [FAQ] FAQ： ◆若对方的卡牌或能力，对指定的目标角色有位置要求（比如巨石阵看护人的触发能力要求必须是位于相同地区的角色），你可以通过响应打出狭路相逢将该角色移动至其他地区，以令该卡牌或能力因目标不合法而失效。 ◆将一个角色移动时，必须是进入另一个地区，而不能选择他正位于的那个地区，也就是说，不能原地移动。 | ➖ 非效果 | JC021_xialuxiangfeng.cs | JC021_xialuxiangfeng.cs | — |
| JC022-1 | JC022 引路仙子 | [前缀] 灵体 | 🟡 已接线 | JC022_yinluxianzi.cs | JC022_yinluxianzi.cs | — |
| JC022-2 | JC022 引路仙子 | 触发：当你赢得引路仙子所参与的战斗对抗时，抓一张牌。 | 🟡 已接线 | JC022_yinluxianzi.cs | JC022_yinluxianzi.cs | — |
| JC023-1 | JC023 范·弥尔顿 | [前缀] 领袖 威名 | 🟡 已接线 | JC023_fanmierdun.cs | JC023_fanmierdun.cs | — |
| JC023-2 | JC023 范·弥尔顿 | [前缀] 机动 | 🟡 已接线 | JC023_fanmierdun.cs | JC023_fanmierdun.cs | — |
| JC023-3 | JC023 范·弥尔顿 | 袭击2 | 🟡 已接线 | JC023_fanmierdun.cs | — |  |
| JC023-4 | JC023 范·弥尔顿 | 持续：所有本地区的敌方暗藏者不能参与势力对抗。 | 🟡 已接线 | JC023_fanmierdun.cs | — |  |
| JC024-1 | JC024 S．P．T董事局 | [前缀] 领袖 | 🟡 已接线 | JC024_SPTdongshiju.cs | JC024_SPTdongshiju.cs | — |
| JC024-2 | JC024 S．P．T董事局 | 进场触发：所有其他本方角色获得机动直到回合结束。 | 🟡 已接线 | JC024_SPTdongshiju.cs | JC024_SPTdongshiju.cs | — |
| JC024-3 | JC024 S．P．T董事局 | 快速行动2：将S．P．T董事局潜伏。在下一个准备步骤开始时，令其现身，且不需要支付其费用。 | 🟡 已接线 | JC024_SPTdongshiju.cs | P3StepPledgeTests | 2026-11-13 修复首次自指结算漏来源版本锁：发动后翻面再翻回不能潜伏新身份、不登记现身、不退发动费用；潜伏成功后仍另锁新版本供延时兑现。见版本锁重点卡修复记录 |
| JC025-1 | JC025 猎手论坛徽记 | [前缀] 结附于本方秘社 | 🟡 已接线 | JC025_lieshouluntanhuiji.cs | JC025_lieshouluntanhuiji.cs | — |
| JC025-2 | JC025 猎手论坛徽记 | 快速行动，横置：本回合中你下一张正面打出或翻面的【猎魔人】牌的所需费用减少1。 | 🟡 已接线 | JC025_lieshouluntanhuiji.cs | JC025_lieshouluntanhuiji.cs | — |
| JC025-3 | JC025 猎手论坛徽记 | 快速行动1，横置，牺牲猎手论坛徽记：从你的牌库中寻找一张猎手牌，展示该牌后置于你的手中，然后洗牌。 | 🟡 已接线 | JC025_lieshouluntanhuiji.cs | JC025_lieshouluntanhuiji.cs | — |
| JC026-1 | JC026 洛特尼科夫 | 持续：每个回合中你所打出的第一张装备牌，其所需费用减少1。 | 🟡 已接线 | JC026_luotenikefu.cs | JC026_luotenikefu.cs | — |
| JC026-2 | JC026 洛特尼科夫 | 进场触发：从你的牌库中寻找一张装备牌，展示该牌后置于你的手中，然后洗牌。 | 🟡 已接线 | JC026_luotenikefu.cs | JC026_luotenikefu.cs | — |
| JC027-1 | JC027 花园地精像 | [前缀] 结附于目标地区 | 🟡 已接线 | JC027_huayuandijingxiang.cs | JC027_huayuandijingxiang.cs | — |
| JC027-2 | JC027 花园地精像 | 快速行动2：花园地精像成为一个地精角色，且具有［白眼］［黑刀］［黑星］和 1防御力 直到回合结束。（它仍然是附属） | 🟡 已接线 | JC027_huayuandijingxiang.cs | JC027_huayuandijingxiang.cs | — |
| JC028-1 | JC028 鲜血奴仆 | 快速行动，牺牲鲜血奴仆：将鲜血奴仆移回场上，成为一个名为鲜血的附属并结附于目标吸血鬼角色。鲜血不具有能力图标和防御力，且具有“受此结附的角色获得1防御力 和［黑刀］”的能力。 | 🟡 已接线 | JC028_xianxuenupu.cs | JC028_xianxuenupu.cs | — |
| JC029-1 | JC029 新生血族 | 袭击1（当该角色现身进场时，你可以令其对目标位于相同地区的角色造成1点伤害。） | 🟡 已接线 | JC029_xinshengxuezu.cs | JC029_xinshengxuezu.cs | — |
| JC030-1 | JC030 巨型蝙蝠 | 袭击1 不能被装备结附 | 🟡 已接线 | JC030_juxingbianfu.cs | JC030_juxingbianfu.cs | — |
| JC030-2 | JC030 巨型蝙蝠 | 持续：若你的资产区具有【血血】，则巨型蝙蝠获得［黑眼］ ，并额外具有吸血鬼类别。 | 🟡 已接线 | JC030_juxingbianfu.cs | JC030_juxingbianfu.cs | — |
| JC031-1 | JC031 唤灵师 | 触发：每当另一个本方角色死亡时，你可以令目标玩家弃一张手牌。若死亡的是吸血鬼角色，则改为可以令目标玩家随机弃一张手牌。该能力每回合只能发动一次。 | 🟡 已接线 | JC031_huanlingshi.cs | JC031_huanlingshi.cs | — |
| JC032-1 | JC032 血族长老 | 行动2：自你牌库顶的六张牌中寻找一张吸血鬼角色牌，将该牌展示后以暗藏者状态置于本地区，然后将其余的牌洗回牌库。该能力每回合只能发动一次。 | 🟡 已接线 | JC032_xuezuzhanglao.cs | JC032_xuezuzhanglao.cs | — |
| JC033-1 | JC033 家族传承 | [前缀] 结附于本方秘社 | 🟡 已接线 | JC033_jiazuchuancheng.cs | JC033_jiazuchuancheng.cs | — |
| JC033-2 | JC033 家族传承 | 持续：所有本方暗藏者，付费翻面时其所需费用减少1。 | 🟡 已接线 | JC033_jiazuchuancheng.cs | JC033_jiazuchuancheng.cs | — |
| JC033-3 | JC033 家族传承 | 行动1，牺牲家族传承：从你的牌库中寻找一张吸血鬼角色牌，将该牌展示后以暗藏者状态置于目标地区，然后洗牌。 | 🟡 已接线 | JC033_jiazuchuancheng.cs | JC033_jiazuchuancheng.cs | — |
| JC034-1 | JC034 心兽之道 | [前缀] 结附于本方秘社 你只能操控至多一个道途。 | 🟡 已接线 | JC034_xinshouzhidao.cs | JC034_xinshouzhidao.cs | — |
| JC034-2 | JC034 心兽之道 | 持续：当你赢得一次战斗对抗时，若有本方吸血鬼角色参与了这次战斗对抗，你可以令目标对手弃一张手牌。 | 🟡 已接线 | JC034_xinshouzhidao.cs | JC034_xinshouzhidao.cs | — |
| JC035-1 | JC035 传媒魔咒 | [前缀] 结附于目标地区 准备阶段 | 🟡 已接线 | JC035_chuanmeimozhou.cs | JC035_chuanmeimozhou.cs | — |
| JC035-2 | JC035 传媒魔咒 | 触发：若有对手的手牌数量少于或等于三张，你可以在本地区上放置一个本方势力标志。 | 🟡 已接线 | JC035_chuanmeimozhou.cs | JC035_chuanmeimozhou.cs | — |
| JC036-1 | JC036 初拥 | [前缀] 结附于目标印刷类别为人类的角色 | 🟡 已接线 | JC036_chuyong.cs | JC036_chuyong.cs | — |
| JC036-2 | JC036 初拥 | 持续：你获得受此结附角色的控制权，将该角色的人类类别改为吸血鬼类别。 | 🟡 已接线 | JC036_chuyong.cs | JC036_chuyong.cs | — |
| JC036-3 | JC036 初拥 | [FAQ] FAQ： ◆当对手初拥结附在一个你的角色后，将该角色交给对手操控，在初拥被消灭后，该角色的操控权交还给其拥有者。 ◆当被初拥结附的角色因其他卡牌能力而翻面为暗藏者后，初拥会被消灭，该暗藏者的操控权交还给其拥有者。 | ➖ 非效果 | JC036_chuyong.cs | JC036_chuyong.cs | — |
| JC037-1 | JC037 克里斯蒂娜·爱弗罗德 | [前缀] 领袖 | 🟡 已接线 | JC037_kelisidinaaifuluode.cs | JC037_kelisidinaaifuluode.cs | — |
| JC037-2 | JC037 克里斯蒂娜·爱弗罗德 | 持续：你每操控一个暗藏者，克里斯蒂娜·爱弗罗德就获得一个［黑眼］。 | 🟡 已接线 | JC037_kelisidinaaifuluode.cs | JC037_kelisidinaaifuluode.cs | — |
| JC038-1 | JC038 列恩·爱弗罗德 | [前缀] 领袖 | 🟡 已接线 | JC038_lieenaifuluode.cs | JC038_lieenaifuluode.cs | — |
| JC038-2 | JC038 列恩·爱弗罗德 | 持续：所有其他本方【王座会】角色获得袭击1。 | 🟡 已接线 | JC038_lieenaifuluode.cs | JC038_lieenaifuluode.cs | — |
| JC038-3 | JC038 列恩·爱弗罗德 | 行动，牺牲一个吸血鬼或奴仆角色：令目标对手弃一张手牌，然后你抓一张牌。 | 🟡 已接线 | JC038_lieenaifuluode.cs | JC038_lieenaifuluode.cs | — |
| JC039-1 | JC039 王座会徽记 | [前缀] 结附于本方秘社 | 🟡 已接线 | JC039_wangzuohuihuiji.cs | JC039_wangzuohuihuiji.cs | — |
| JC039-2 | JC039 王座会徽记 | 快速行动，横置：本回合中你下一张正面打出或翻面的【王座会】牌的所需费用减少1。 | 🟡 已接线 | JC039_wangzuohuihuiji.cs | JC039_wangzuohuihuiji.cs | — |
| JC039-3 | JC039 王座会徽记 | 快速行动3，横置：令目标本方【王座会】角色潜伏。 | 🟡 已接线 | JC039_wangzuohuihuiji.cs | JC039_wangzuohuihuiji.cs | — |
| JC040-1 | JC040 安普莎，冥府的侍女 | 触发：每当敌方玩家弃牌时，遏制X。X等于此次弃牌的数量。 | 🟡 已接线 | JC040_anpushamingfudeshinv.cs | JC040_anpushamingfudeshinv.cs | — |
| JC041-1 | JC041 禁婆 | 快速暗藏者 | 🟡 已接线 | JC041_jinpo.cs | JC041_jinpo.cs | — |
| JC041-2 | JC041 禁婆 | 行动2：令禁婆由暗藏者状态现身。你只能在其位于水域地区时发动此能力。 现身强制触发 ：每位玩家各弃一张手牌。 | 🟡 已接线 | JC041_jinpo.cs | — |  |
| JC042-1 | JC042 末日信徒 | 快速行动，牺牲末日信徒：本回合中你正面打出的下一张【鸣钟教派】牌或具有【血】图标的牌，其所需费用减少2。 | 🟡 已接线 | JC042_morixintu.cs | JC042_morixintu.cs | — |
| JC043-1 | JC043 纵火狂 | 进场触发：消灭目标结附于秘社或本地区上的附属。 | 🟡 已接线 | JC043_zonghuokuang.cs | JC043_zonghuokuang.cs | — |
| JC044-1 | JC044 灾难使者 | 时间标志1 | 🟡 已接线 | JC044_zainanshizhe.cs | JC044_zainanshizhe.cs | — |
| JC044-2 | JC044 灾难使者 | 行动，自本方卡牌上移除一个时间标志：遏制1。（目标玩家选择并移除一个他所拥有的势力标志） | 🟡 已接线 | JC044_zainanshizhe.cs | JC044_zainanshizhe.cs | — |
| JC045-1 | JC045 钟摆祭司 | 触发：每当一个角色死亡时，在钟摆祭司上放置一个时间标志。 | 🟡 已接线 | JC045_zhongbaijisi.cs | JC045_zhongbaijisi.cs | — |
| JC045-2 | JC045 钟摆祭司 | 持续：在其上每有一个时间标志，钟摆祭司就获得一个［黑星］。 | 🟡 已接线 | JC045_zhongbaijisi.cs | JC045_zhongbaijisi.cs | — |
| JC046-1 | JC046 无面屠戮者 | [前缀] 杀伤2 现身强制 | 🟡 已接线 | JC046_wumiantuluzhe.cs | JC046_wumiantuluzhe.cs | — |
| JC046-2 | JC046 无面屠戮者 | 触发：每位玩家各牺牲一个角色。 | 🟡 已接线 | JC046_wumiantuluzhe.cs | JC046_wumiantuluzhe.cs | — |
| JC047-1 | JC047 烈火重围 | 行动：对目标地区上的所有角色造成1点伤害。 | 🟡 已接线 | JC047_liehuozhongwei.cs | JC047_liehuozhongwei.cs | — |
| JC048-1 | JC048 诅咒沙漏 | [前缀] 结附于目标地区 | 🟡 已接线 | JC048_zuzhoushalou.cs | JC048_zuzhoushalou.cs | — |
| JC048-2 | JC048 诅咒沙漏 | 准备步骤强制触发：在诅咒沙漏上放置一个时间标志。然后该地区每有一个时间标志，就对位于该地区的所有角色造成1点伤害。然后若该地区上有三个或更多时间标志，则牺牲诅咒沙漏。 | 🟡 已接线 | JC048_zuzhoushalou.cs | JC048_zuzhoushalou.cs | — |
| JC049-1 | JC049 深渊细语 | 额外费用：牺牲一个角色。 | 🟡 已接线 | JC049_shenyuanxiyu.cs | JC049_shenyuanxiyu.cs | — |
| JC049-2 | JC049 深渊细语 | 快速行动：将你牌库底的两张牌置于手中。 | 🟡 已接线 | JC049_shenyuanxiyu.cs | JC049_shenyuanxiyu.cs | — |
| JC049-3 | JC049 深渊细语 | [FAQ] FAQ： ◆通过深渊细语从牌库底获得的手牌，并不算抓牌。 ◆发动深渊细语需先满足额外费用条件牺牲一个己方角色，此能力不可被响应。 | ➖ 非效果 | JC049_shenyuanxiyu.cs | JC049_shenyuanxiyu.cs | — |
| JC050-1 | JC050 丧钟回响 | 行动：选择一个地区，消灭该地区上的所有角色和暗藏者。 | 🟡 已接线 | JC050_sangzhonghuixiang.cs | JC050_sangzhonghuixiang.cs | — |
| JC051-1 | JC051 诺恩纳格斯塔 | [前缀] 领袖 | 🟡 已接线 | JC051_nuoennagesita.cs | JC051_nuoennagesita.cs | JC051Tests |
| JC051-2 | JC051 诺恩纳格斯塔 | 现身触发：自你的牌库中寻找一张徽章附属牌，将该牌放置进场并结附于合理的目标，然后洗牌。 | 🟡 已接线 | JC051_nuoennagesita.cs | JC051Tests | 2026-11-13 修复选牌后等待宿主漏版本锁：变版/离库回库/移入手牌三条负例先红后绿，未变版正常结附；等待时不摘牌，失效不吞牌。见版本锁重点卡修复记录 |
| JC051-3 | JC051 诺恩纳格斯塔 | 持续：所有其他本方鸣钟教派角色获得［白星］。 | 🟡 已接线 | JC051_nuoennagesita.cs | JC051_nuoennagesita.cs | JC051Tests |
| JC052-1 | JC052 终焉的诗寇蒂 | [前缀] 领袖 | 🟡 已接线 | JC052_zhongyandeshikoudi.cs | JC052_zhongyandeshikoudi.cs | — |
| JC052-2 | JC052 终焉的诗寇蒂 | 进场触发：消灭所有本地区的其他角色和暗藏者。 | 🟡 已接线 | JC052_zhongyandeshikoudi.cs | JC052_zhongyandeshikoudi.cs | — |
| JC053-1 | JC053 鸣钟教派徽记 | [前缀] 结附于本方秘社 | 🟡 已接线 | JC053_mingzhongjiaopaihuiji.cs | JC053_mingzhongjiaopaihuiji.cs | — |
| JC053-2 | JC053 鸣钟教派徽记 | 快速行动，横置：本回合中你下一张正面打出或翻面的【鸣钟教派】牌所需费用减少1。 | 🟡 已接线 | JC053_mingzhongjiaopaihuiji.cs | JC053_mingzhongjiaopaihuiji.cs | — |
| JC053-3 | JC053 鸣钟教派徽记 | 快速行动1，横置：本回合中，若有敌方势力标志曾被移除，你可以抓一张牌。 | 🟡 已接线 | JC053_mingzhongjiaopaihuiji.cs | JC053_mingzhongjiaopaihuiji.cs | — |
| JC054-1 | JC054 蒙古死亡蠕虫 | 潜伏强制 | 🟡 已接线 | JC054_menggusiwangruchong.cs | JC054_menggusiwangruchong.cs | — |
| JC054-2 | JC054 蒙古死亡蠕虫 | 触发：蒙古死亡蠕虫对所有位于本地区的其他角色造成1点伤害。 结束步骤强制 | 🟡 已接线 | JC054_menggusiwangruchong.cs | JC054_menggusiwangruchong.cs | — |
| JC054-3 | JC054 蒙古死亡蠕虫 | 触发：潜伏。（将该角色翻面为暗藏者） | 🟡 已接线 | JC054_menggusiwangruchong.cs | JC054_menggusiwangruchong.cs | — |
| JC055-1 | JC055 安妮斯朵拉 | 准备步骤触发：在目标角色或附属上放置一个时间标志。 | 🟡 已接线 | JC055_annisiduola.cs | JC055_annisiduola.cs | — |
| JC055-2 | JC055 安妮斯朵拉 | 行动：自本方卡牌上移除X个时间标志：本回合中，你所打出的下一张灾难牌的所需费用减少X。 | 🟡 已接线 | JC055_annisiduola.cs | JC055_annisiduola.cs | — |
| JC056-1 | JC056 地区警员 | [前缀] 公开（该角色不能被秘密派遣为暗藏者） | 🟡 已接线 | JC056_diqujingyuan.cs | JC056_diqujingyuan.cs | — |
| JC056-2 | JC056 地区警员 | 进场触发：横置所有本地区的暗藏者。 | 🟡 已接线 | JC056_diqujingyuan.cs | JC056_diqujingyuan.cs | — |
| JC057-1 | JC057 监控员 | 现身触发：检视目标玩家的手牌。 | 🟡 已接线 | JC057_jiankongyuan.cs | JC057_jiankongyuan.cs | — |
| JC057-2 | JC057 监控员 | 持续：只要监控员未横置，你可以随时检视本地区的任一暗藏者。 | 🟡 已接线 | JC057_jiankongyuan.cs | JC057_jiankongyuan.cs | — |
| JC058-1 | JC058 坚毅的刑警 | 现身触发：消灭本地区的目标暗藏者。 | 🟡 已接线 | JC058_jianyidexingjing.cs | JC058_jianyidexingjing.cs | — |
| JC059-1 | JC059 安全保卫部门 | [前缀] 公开（该角色不能被秘密派遣为暗藏者） | 🟡 已接线 | JC059_anquanbaoweibumen.cs | JC059_anquanbaoweibumen.cs | — |
| JC059-2 | JC059 安全保卫部门 | 持续：位于本地区的所有其他本方角色获得+1防御力。 | 🟡 已接线 | JC059_anquanbaoweibumen.cs | JC059_anquanbaoweibumen.cs | — |
| JC060-1 | JC060 神秘学顾问 | 持续：所有未印刷有魔法领域图标的本方角色获得【心】图标和［黑刀］。 | 🟡 已接线 | JC060_shenmixueguwen.cs | JC060_shenmixueguwen.cs | — |
| JC061-1 | JC061 危机处理特派小组 | [前缀] 机动 | 🟡 已接线 | JC061_weijichulitepaixiaozu.cs | JC061_weijichulitepaixiaozu.cs | — |
| JC061-2 | JC061 危机处理特派小组 | 触发：当危机处理特派小组进入一个地区时，你可以支付1，若你如此做，消灭位于该地区的目标暗藏者。 | 🟡 已接线 | JC061_weijichulitepaixiaozu.cs | JC061_weijichulitepaixiaozu.cs | — |
| JC062-1 | JC062 调查档案 | 快速行动：检视至多两个目标暗藏者。抓一张牌。 | 🟡 已接线 | JC062_diaochadangan.cs | JC062_diaochadangan.cs | — |
| JC062-2 | JC062 调查档案 | [FAQ] FAQ： ◆即使场上没有可以检视的暗藏者，你仍然能打出调查档案，仅仅为了抓一张牌。 | ➖ 非效果 | JC062_diaochadangan.cs | JC062_diaochadangan.cs | — |
| JC063-1 | JC063 警车追捕 | 快速行动：选择一项： ·将目标角色潜伏。（将该角色翻面为暗藏者） ·将目标暗藏者移回其拥有者手上。 | 🟡 已接线 | JC063_jingchezhuibu.cs | `SCN-JZ-AREA-ATTACHMENT-COVERT-MARKER`、`SCN-JC063-LATENT-ATTACHED-CHARACTER` | JZ072／073 有效角色资格进入潜伏候选。JC121 结附于角色时被潜伏，解除结附后保留原地区和操控者，作为暗藏者进入争夺区。 |
| JC063-2 | JC063 警车追捕 | [FAQ] FAQ： ◆在打出警车追捕并为其付费时，你必须选择其中一项能力，然后警车追捕进入堆叠，你不能再更改选项。 ◆当你使用警车追捕的选项二，将一个对手的暗藏者回手时，对手可以响应并将这个暗藏者付费翻面，若对手如此做，则警车追捕因为目标不合法而失效。 ◆当对手宣布翻面一个本方暗藏者时，这个暗藏者会进入堆叠并等待结算成角色进场，此时你即使响应打出警车追捕，也不能用选项二指定这个正在结算中的牌回手，因为此时这只是一个卡牌翻面能力，而不是暗藏者，但你可以在该角色进场后，打出警车追捕来用选项一将该角色翻面回暗藏者。 | ➖ 非效果 | JC063_jingchezhuibu.cs | JC063_jingchezhuibu.cs | — |
| JC064-1 | JC064 戒严 | [前缀] 结附于目标地区 | 🟡 已接线 | JC064_jieyan.cs | JC064_jieyan.cs | — |
| JC064-2 | JC064 戒严 | 准备步骤强制触发：支付1，否则牺牲戒严。 | 🟡 已接线 | JC064_jieyan.cs | JC064_jieyan.cs | — |
| JC064-3 | JC064 戒严 | 持续：所有非【国家机构】的角色牌不可正面打出在本地区，也不能移动进入本地区。 | 🟡 已接线 | JC064_jieyan.cs | JC064_jieyan.cs | — |
| JC064-4 | JC064 戒严 | [FAQ] FAQ： ◆结附有戒严的地区，非国家机构角色仍然能够以秘密派遣方式进入，也可以用其他方式放置进场（比如操控死尸）。 ◆带有混乱关键词的角色无法随机进入受戒严结附的地区。 | ➖ 非效果 | JC064_jieyan.cs | JC064_jieyan.cs | — |
| JC065-1 | JC065 审问嫌疑人 | 快速行动：选择目标地区，然后目标对手牺牲一个位于该地区的暗藏者。遏制1。（目标玩家选择并移除一个他所拥有的势力标志） | 🟡 已接线 | JC065_shenwenxianyiren.cs | JC065_shenwenxianyiren.cs | — |
| JC065-2 | JC065 审问嫌疑人 | [FAQ] FAQ： ◆当审问嫌疑人结算时，对手如果在其指定地区上有暗藏者，则必须牺牲一个，对手可以响应将指定地区上的所有暗藏者全部付费翻面来避免牺牲。 ◆即使场上没有暗藏者，你也可以打出审问嫌疑人，仅仅为了遏制1。 | ➖ 非效果 | JC065_shenwenxianyiren.cs | JC065_shenwenxianyiren.cs | — |
| JC066-1 | JC066 封魔瓶瑟琳娜 | 进场触发：将本地区的目标角色或暗藏者封印于瑟琳娜上。 | 🟡 已接线 | JC066_fengmopingselinna.cs | JC066_fengmopingselinna.cs | — |
| JC066-2 | JC066 封魔瓶瑟琳娜 | 持续：瑟琳娜额外具有被封印在其上的角色牌能力栏内的所有能力图标。 | 🟡 已接线 | JC066_fengmopingselinna.cs | JC066_fengmopingselinna.cs | — |
| JC067-1 | JC067 约翰·F·纳特里 | [前缀] 领袖 | 🟡 已接线 | JC067_yuehanFnateli.cs | JC067_yuehanFnateli.cs | — |
| JC067-2 | JC067 约翰·F·纳特里 | [前缀] 公开 | 🟡 已接线 | JC067_yuehanFnateli.cs | JC067_yuehanFnateli.cs | — |
| JC067-3 | JC067 约翰·F·纳特里 | [前缀] 声望 | 🟡 已接线 | JC067_yuehanFnateli.cs | — |  |
| JC067-4 | JC067 约翰·F·纳特里 | 持续：本地区在对抗阶段时额外进行一次势力对抗。 | 🟡 已接线 | JC067_yuehanFnateli.cs | — |  |
| JC068-1 | JC068 阿格斯IV | [前缀] 结附于本方秘社 | 🟡 已接线 | JC068_agesiIV.cs | JC068_agesiIV.cs | — |
| JC068-2 | JC068 阿格斯IV | 准备步骤强制触发：支付1，否则横置阿格斯IV。 | 🟡 已接线 | JC068_agesiIV.cs | JC068_agesiIV.cs | — |
| JC068-3 | JC068 阿格斯IV | 持续：只要阿格斯IV未横置，对手就不能进行秘密派遣行动。 | 🟡 已接线 | JC068_agesiIV.cs | JC068_agesiIV.cs | — |
| JC069-1 | JC069 警犬 | [前缀] 不能被装备结附 | 🟡 已接线 | JC069_jingquan.cs | JC069_jingquan.cs | — |
| JC069-2 | JC069 警犬 | 现身触发：在目标角色或暗藏者上放置一个锁定标志。 | 🟡 已接线 | JC069_jingquan.cs | JC069_jingquan.cs | — |
| JC069-3 | JC069 警犬 | 快速行动2：将警犬移动到目标具有锁定标志的角色或暗藏者所在的地区，警犬获得［黑眼］直到回合结束。该能力每回合只能发动一次。 | 🟡 已接线 | JC069_jingquan.cs | JC069_jingquan.cs | — |
| JC070-1 | JC070 虔心修士 | 公开（该角色不能被秘密派遣为暗藏者） 声望（当一个地区的所有对抗结束后，在该地区上若你比对手操控更多未横置的声望角色，则你可以在该地区额外放置一个本方势力标志。） | 🟡 已接线 | JC070_qianxinxiushi.cs | JC070_qianxinxiushi.cs | — |
| JC071-1 | JC071 阿瓦隆隐士 | 快速行动，横置：本地区的另一个目标本方角色获得+1防御力直到回合结束。 | 🟡 已接线 | JC071_awalongyinshi.cs | JC071_awalongyinshi.cs | — |
| JC072-1 | JC072 博学的贤者 | [前缀] 公开（该角色不能被秘密派遣为暗藏者） | 🟡 已接线 | JC072_boxuedexianzhe.cs | JC072_boxuedexianzhe.cs | — |
| JC072-2 | JC072 博学的贤者 | 触发：当你赢得其所参与的调查对抗时，博学的贤者获得声望直到回合结束。 | 🟡 已接线 | JC072_boxuedexianzhe.cs | JC072_boxuedexianzhe.cs | — |
| JC073-1 | JC073 苏族捕梦网 | [前缀] 结附于目标角色 | 🟡 已接线 | JC073_suzubumengwang.cs | JC073_suzubumengwang.cs | — |
| JC073-2 | JC073 苏族捕梦网 | 持续：受此结附的角色获得［白眼］和屏障（不能被敌方的卡牌或能力指定为目标）。 | 🟡 已接线 | JC073_suzubumengwang.cs | JC073_suzubumengwang.cs | — |
| JC074-1 | JC074 天空的教诲 | 快速行动：目标角色获得［黑眼］［黑眼］和声望直到回合结束。 | 🟡 已接线 | JC074_tiankongdejiaohui.cs | JC074_tiankongdejiaohui.cs | — |
| JC075-1 | JC075 雪地救援队 | [前缀] 公开（该角色不能被秘密派遣为暗藏者） | 🟡 已接线 | JC075_xuedijiuyuandui.cs | JC075_xuedijiuyuandui.cs | — |
| JC075-2 | JC075 雪地救援队 | 快速行动2，横置：将另一个目标本方角色移回其拥有者手上。 | 🟡 已接线 | JC075_xuedijiuyuandui.cs | JC075_xuedijiuyuandui.cs | — |
| JC076-1 | JC076 悟道僧人 | 声望（当一个地区的所有对抗结束后，在该地区上若你比对手操控更多未横置的声望角色，则你可以在该地区额外放置一个本方势力标志。） | 🟡 已接线 | JC076_wudaosengren.cs | JC076_wudaosengren.cs | — |
| JC076-2 | JC076 悟道僧人 | 现身触发：抓一张牌。 | 🟡 已接线 | JC076_wudaosengren.cs | JC076_wudaosengren.cs | — |
| JC077-1 | JC077 庇佑圣灵 | [前缀] 灵体 | 🟡 已接线 | JC077_biyoushengling.cs | JC077_biyoushengling.cs | — |
| JC077-2 | JC077 庇佑圣灵 | 触发：每当一个位于本地区，且非灵体的本方角色将受到伤害时，该伤害改为对庇佑圣灵造成。 | 🟡 已接线 | JC077_biyoushengling.cs | JC077_biyoushengling.cs | — |
| JC078-1 | JC078 光能盾 | 快速行动：本回合中，为目标角色防止接下来将受到的所有伤害。 | 🟡 已接线 | JC078_guangnengdun.cs | JC078_guangnengdun.cs | — |
| JC079-1 | JC079 圣婴 | [前缀] 公开（该角色不能被秘密派遣为暗藏者）1分值 | 🟡 已接线 | JC079_shengying.cs | JC079_shengying.cs | — |
| JC079-2 | JC079 圣婴 | 触发：当你赢取本地区时，将圣婴置入你的计分区，而非置入其拥有者的牌库底。 | 🟡 已接线 | JC079_shengying.cs | JC079_shengying.cs | — |
| JC080-1 | JC080 凯拉·歌迪亚教授 | [前缀] 公开 声望 | 🟡 已接线 | JC080_kailagediyajiaoshou.cs | JC080_kailagediyajiaoshou.cs | — |
| JC080-2 | JC080 凯拉·歌迪亚教授 | 触发：每当你抓牌时，你可以在本地区上放置X个本方势力标记。X等于此次抓牌的数量。 | 🟡 已接线 | JC080_kailagediyajiaoshou.cs | JC080_kailagediyajiaoshou.cs | — |
| JC081-1 | JC081 亚洛尔 | 灵体 除装备与祝福外不受附属 额外费用：展示任意数量的手牌，你每展示一张【圣贤】牌或者具有【圣】图标的牌，亚洛尔的所需费用就减少1。 | 🟡 已接线 | JC081_yaluoer.cs | JC081_yaluoer.cs | — |
| JC082-1 | JC082 索亚之书 | 选择一项： ·借阅：结附于目标角色 | 🟡 已接线 | JC082_suoyazhishu.cs | JC082_suoyazhishu.cs | — |
| JC082-2 | JC082 索亚之书 | 持续：受此结附的角色获得［白眼］。 ·收藏：结附于本方秘社 | 🟡 已接线 | JC082_suoyazhishu.cs | JC082_suoyazhishu.cs | — |
| JC082-3 | JC082 索亚之书 | 快速行动2，横置：本回合中，当你赢得下一次调查对抗时，你可以抓一张牌。 | 🟡 已接线 | JC082_suoyazhishu.cs | JC082_suoyazhishu.cs | — |
| JC083-1 | JC083 睿智的斯芬克司 | 准备步骤触发：选择一个数字，然后展示你牌库顶的一张牌。若所展示的牌的印刷费用和你选择的数字相同，则将该牌置于你手中。若不相同，将所展示的牌置于你的牌库底。 | 🟡 已接线 | JC083_ruizhidesifenkesi.cs | JC083_ruizhidesifenkesi.cs | — |
| JC084-1 | JC084 街头混混 | 持续：若位于有本方势力标志的地区，街头混混获得［白星］。 | 🟡 已接线 | JC084_jietouhunhun.cs | JC084_jietouhunhun.cs | — |
| JC084-2 | JC084 街头混混 | 持续：若位于有敌方势力标志的地区，街头混混获得［白眼］。 | 🟡 已接线 | JC084_jietouhunhun.cs | JC084_jietouhunhun.cs | — |
| JC085-1 | JC085 复生行尸 | 持续：若你的资产区具有【死】，则复生行尸获得［白星］。 墓地 | 🟡 已接线 | JC085_fushengxingshi.cs | JC085_fushengxingshi.cs | — |
| JC085-2 | JC085 复生行尸 | 行动：你可以从墓地中正面打出复生行尸，就如同其在你的手上一样。（你仍需要支付其费用，且需满足其忠诚需求。） | 🟡 已接线 | JC085_fushengxingshi.cs | — |  |
| JC086-1 | JC086 窃尸人 | 进场触发：将你墓地中的目标角色牌置于你的手中。 | 🟡 已接线 | JC086_qieshiren.cs | JC086_qieshiren.cs | — |
| JC087-1 | JC087 格鲁尼的走私客 | [前缀] 撤回 | 🟡 已接线 | JC087_gelunidezousike.cs | JC087_gelunidezousike.cs | — |
| JC087-2 | JC087 格鲁尼的走私客 | 触发：当格鲁尼的走私客进入一个地区时，你可以令本地区的目标本方角色潜伏，若你如此做，在该地区上放置一个本方势力标志。 | 🟡 已接线 | JC087_gelunidezousike.cs | JC087_gelunidezousike.cs | — |
| JC088-1 | JC088 职业杀手 | 现身触发：消灭位于本地区，且印刷费用小于或等于2的目标角色。 | 🟡 已接线 | JC088_zhiyeshashou.cs | JC088_zhiyeshashou.cs | — |
| JC088-2 | JC088 职业杀手 | 快速行动2：潜伏。（将该角色翻面为暗藏者） | 🟡 已接线 | JC088_zhiyeshashou.cs | JC088_zhiyeshashou.cs | — |
| JC089-1 | JC089 毒血诅咒 | [前缀] 结附于目标角色 | 🟡 已接线 | JC089_duxuezuzhou.cs | JC089_duxuezuzhou.cs | — |
| JC089-2 | JC089 毒血诅咒 | 持续：受此结附的角色获得-1防御力和［白刀］［黑刀］，并获得威名。 | 🟡 已接线 | JC089_duxuezuzhou.cs | JC089_duxuezuzhou.cs | — |
| JC090-1 | JC090 灵魂契约 | [前缀] 结附于目标地区 | 🟡 已接线 | JC090_linghunqiyue.cs | JC090_linghunqiyue.cs | — |
| JC090-2 | JC090 灵魂契约 | 触发：每当一个本方角色死亡时，在受此结附的地区上放置一个本方势力标记。 | 🟡 已接线 | JC090_linghunqiyue.cs | JC090_linghunqiyue.cs | — |
| JC091-1 | JC091 谋杀 | 只能在行动阶段打出。 | 🟡 已接线 | JC091_mousha.cs | JC091_mousha.cs | — |
| JC091-2 | JC091 谋杀 | 快速行动：消灭目标人类角色。 | 🟡 已接线 | JC091_mousha.cs | JC091_mousha.cs | — |
| JC092-1 | JC092 死灵召唤 | 行动：选择一个地区，将你墓地中的目标角色牌以暗藏者状态置于该地区。 | 🟡 已接线 | JC092_silingzhaohuan.cs | JC092_silingzhaohuan.cs | — |
| JC092-2 | JC092 死灵召唤 | [FAQ] FAQ： ◆死灵召唤的行动能力可以指定墓地中带公开关键词的角色。 | ➖ 非效果 | JC092_silingzhaohuan.cs | JC092_silingzhaohuan.cs | — |
| JC093-1 | JC093 怨灵咒刃 | [前缀] 结附于目标角色 | 🟡 已接线 | JC093_yuanlingzhouren.cs | JC093_yuanlingzhouren.cs | — |
| JC093-2 | JC093 怨灵咒刃 | 快速行动，牺牲一个角色：受此结附的角色获得［黑刀］［黑星］直到回合结束。该能力每回合至多只能发动两次。 | 🟡 已接线 | JC093_yuanlingzhouren.cs | JC093_yuanlingzhouren.cs | — |
| JC094-1 | JC094 威达的汀巴巴迪 | 行动，牺牲本地区的另一个角色：消灭目标角色或暗藏者。 | 🟡 已接线 | JC094_weidadetingbabadi.cs | JC094_weidadetingbabadi.cs | — |
| JC095-1 | JC095 唐·格鲁尼 | [前缀] 领袖 声望 | 🟡 已接线 | JC095_tanggeluni.cs | JC095_tanggeluni.cs | — |
| JC095-2 | JC095 唐·格鲁尼 | 进场触发：将本地区上的所有敌方势力标志移除，然后放置等量的本方势力标志。 | 🟡 已接线 | JC095_tanggeluni.cs | JC095_tanggeluni.cs | — |
| JC096-1 | JC096 阿格里帕之犬 | 快速行动1，横置，牺牲一个角色：抓一张牌。 | 🟡 已接线 | JC096_agelipazhiquan.cs | JC096_agelipazhiquan.cs | — |
| JC097-1 | JC097 阿斯旺 | 隐匿（该角色不能正面打出，只能以秘密派遣方式作为暗藏者进场。） 袭击X，X等于你墓地中角色牌的数量。 | 🟡 已接线 | JC097_asiwang.cs | JC097_asiwang.cs | — |
| JC098-1 | JC098 陷入疯狂的人群 | [前缀] 公开（该角色不能被秘密派遣为暗藏者） | 🟡 已接线 | JC098_xianrufengkuangderenqun.cs | JC098_xianrufengkuangderenqun.cs | — |
| JC098-2 | JC098 陷入疯狂的人群 | 持续：本地区略过调查对抗步骤。 | 🟡 已接线 | JC098_xianrufengkuangderenqun.cs | JC098_xianrufengkuangderenqun.cs | — |
| JC099-1 | JC099 徘徊的鬼魂 | [前缀] 灵体 | 🟡 已接线 | JC099_paihuaideguihun.cs | JC099_paihuaideguihun.cs | — |
| JC099-2 | JC099 徘徊的鬼魂 | 现身触发：将你牌库顶的一张牌封印在本地区的目标敌方角色上。 | 🟡 已接线 | JC099_paihuaideguihun.cs | JC099_paihuaideguihun.cs | — |
| JC099-3 | JC099 徘徊的鬼魂 | 持续：只要徘徊的幽灵在场且未横置，所有其上有牌封印的敌方角色失去魔法领域图标。 | 🟡 已接线 | JC099_paihuaideguihun.cs | JC099_paihuaideguihun.cs | — |
| JC100-1 | JC100 尖牙幻象 | [前缀] 灵体 | 🟡 已接线 | JC100_jianyahuanxiang.cs | JC100_jianyahuanxiang.cs | — |
| JC100-2 | JC100 尖牙幻象 | 现身触发：你可以将尖牙幻象封印在本地区的目标角色上。 | 🟡 已接线 | JC100_jianyahuanxiang.cs | JC100_jianyahuanxiang.cs | — |
| JC100-3 | JC100 尖牙幻象 | 触发：当尖牙幻象被封印在一个角色上时，你可以支付1，若你如此做，令该角色获得-1防御力直到回合结束。 | 🟡 已接线 | JC100_jianyahuanxiang.cs | JC100_jianyahuanxiang.cs | — |
| JC101-1 | JC101 直视深渊 | [前缀] 结附于目标角色 | 🟡 已接线 | JC101_zhishishenyuan.cs | JC101_zhishishenyuan.cs | — |
| JC101-2 | JC101 直视深渊 | 持续：受此结附的角色，其印刷文本框视作空白，且失去所有魔法领域图标。（不影响能力栏内的能力图标） | 🟡 已接线 | JC101_zhishishenyuan.cs | JC101_zhishishenyuan.cs | — |
| JC102-1 | JC102 妖火 | 只能在行动阶段打出。 | 🟡 已接线 | JC102_yaohuo.cs | JC102_yaohuo.cs | — |
| JC102-2 | JC102 妖火 | 快速行动：对目标角色造成1点伤害。 | 🟡 已接线 | JC102_yaohuo.cs | JC102_yaohuo.cs | — |
| JC103-1 | JC103 丧失理智的画家 | 快速行动，横置：本回合中你下一张正面打出或翻面的【梦境行者】牌，所需费用减少1。 | 🟡 已接线 | JC103_sangshilizhidehuajia.cs | JC103_sangshilizhidehuajia.cs | — |
| JC104-1 | JC104 占卜师 | 进场触发：预测3。（检视你牌库顶的三张牌，将其中任意数量的牌以任意顺序至于你的牌库顶，将其余的牌以任意顺序置于你的牌库底。） | 🟡 已接线 | JC104_zhanbushi.cs | JC104_zhanbushi.cs | — |
| JC105-1 | JC105 噩梦领主 | [前缀] 灵体 | 🟡 已接线 | JC105_emenglingzhu.cs | JC105_emenglingzhu.cs | — |
| JC105-2 | JC105 噩梦领主 | 持续：所有其他本方灵体角色获得［白星］。 | 🟡 已接线 | JC105_emenglingzhu.cs | JC105_emenglingzhu.cs | — |
| JC105-3 | JC105 噩梦领主 | 触发：当另一个本方灵体角色死亡时，你可以支付2，若如此做，则将该角色封印在目标角色上，而非置入墓地。 | 🟡 已接线 | JC105_emenglingzhu.cs | JC105_emenglingzhu.cs | — |
| JC106-1 | JC106 酒神秘仪 | 快速行动：本回合中，目标角色上的所有［黑星］和［白星］能力图标都替换为［黑刀］，并获得灵体。 | 🟡 已接线 | JC106_jiushenmiyi.cs | JC106_jiushenmiyi.cs | — |
| JC107-1 | JC107 崩塌的时空 | 行动：消灭目标附属或资产。 | 🟡 已接线 | JC107_bengtadeshikong.cs | JC107_bengtadeshikong.cs | — |
| JC108-1 | JC108 乔治·帕佐，织梦人 | 快速行动1，横置：将你牌库顶的一张牌封印在目标角色上。 | 🟡 已接线 | JC108_qiaozhipazuozhimengren.cs | JC108_qiaozhipazuozhimengren.cs | — |
| JC108-2 | JC108 乔治·帕佐，织梦人 | 持续：只要乔治·帕佐，织梦人在场，所有其上有牌封印的敌方角色于重置步骤中不能被重置。 | 🟡 已接线 | JC108_qiaozhipazuozhimengren.cs | JC108_qiaozhipazuozhimengren.cs | — |
| JC109-1 | JC109 沉沦的巴德勒 | 结束步骤 | 🟡 已接线 | JC109_chenlundebadelei.cs | JC109_chenlundebadelei.cs | — |
| JC109-2 | JC109 沉沦的巴德勒 | 触发：从你的牌库中寻找一张灵体角色牌，将该牌封印在沉沦的巴德勒上，然后洗牌。 | 🟡 已接线 | JC109_chenlundebadelei.cs | JC109_chenlundebadelei.cs | — |
| JC109-3 | JC109 沉沦的巴德勒 | 持续：每有一张牌被封印在其上，沉沦的巴德勒就获得一个［黑刀］。 | 🟡 已接线 | JC109_chenlundebadelei.cs | JC109_chenlundebadelei.cs | — |
| JC110-1 | JC110 闲人的绿地 | [前缀] 灵体 手牌 | 🟡 已接线 | JC110_xianrendelvdi.cs | JC110_xianrendelvdi.cs | — |
| JC110-2 | JC110 闲人的绿地 | 行动4：将闲人的绿地封印在目标角色上。 | 🟡 已接线 | JC110_xianrendelvdi.cs | JC110_xianrendelvdi.cs | — |
| JC110-3 | JC110 闲人的绿地 | 触发：当闲人的绿地被封印在一个角色上时，你可以横置或重置该角色。 | 🟡 已接线 | JC110_xianrendelvdi.cs | — |  |
| JC111-1 | JC111 混沌蝴蝶 | [前缀] 灵体 不能被装备结附 | 🟡 已接线 | JC111_hundunhudie.cs | JC111_hundunhudie.cs | — |
| JC111-2 | JC111 混沌蝴蝶 | 快速行动1：检视目标玩家牌库顶的一张牌。 | 🟡 已接线 | JC111_hundunhudie.cs | JC111_hundunhudie.cs | — |
| JC111-3 | JC111 混沌蝴蝶 | 快速行动，横置：将目标玩家的牌库洗牌。 | 🟡 已接线 | JC111_hundunhudie.cs | JC111_hundunhudie.cs | — |
| JC112-1 | JC112 黑猫 | [前缀] 公开 不能被装备结附 | 🟡 已接线 | JC112_heimao.cs | JC112_heimao.cs | — |
| JC112-2 | JC112 黑猫 | 快速行动，牺牲黑猫：本回合中，你下一张正面打出，且具有魔法领域图标的牌，其所需费用减少1。 | 🟡 已接线 | JC112_heimao.cs | JC112_heimao.cs | — |
| JC113-1 | JC113 无形捣蛋精 | [前缀] 灵体 进场强制 | 🟡 已接线 | JC113_wuxingdaodanjing.cs | JC113_wuxingdaodanjing.cs | — |
| JC113-2 | JC113 无形捣蛋精 | 触发：每位玩家各牺牲一个附属。 | 🟡 已接线 | JC113_wuxingdaodanjing.cs | JC113_wuxingdaodanjing.cs | — |
| JC114-1 | JC114 好奇的黑客 | 行动1，横置：目标玩家展示其手牌。你可以从中选择一张，并牺牲好奇的黑客，若你如此做，该玩家弃掉你所选择的牌。 | 🟡 已接线 | JC114_haoqideheike.cs | JC114_haoqideheike.cs | — |
| JC115-1 | JC115 备用资金 | [前缀] 结附于本方秘社 | 🟡 已接线 | JC115_beiyongzijin.cs | JC115_beiyongzijin.cs | — |
| JC115-2 | JC115 备用资金 | 快速行动，横置：你获得1。 | 🟡 已接线 | JC115_beiyongzijin.cs | JC115_beiyongzijin.cs | — |
| JC115-3 | JC115 备用资金 | [FAQ] FAQ： ◆备用资金的快速行动获得临时费用的能力不可被响应。 ◆获得的临时费用仅保留到步骤结束，如果对方使用能力消灭附属（如纵火狂），我方响应横置备用资金获得1费，若无后续响应，此1费将不会保留至堆叠处理完成后。 | ➖ 非效果 | JC115_beiyongzijin.cs | JC115_beiyongzijin.cs | — |
| JC116-1 | JC116 柯尔特巨蟒左轮 | 结附于目标角色 撤回（当所在的地区被赢取时，将该牌移回其拥有者手上，而非置于牌库底。） | 🟡 已接线 | JC116_keertejumangzuolun.cs | JC116_keertejumangzuolun.cs | — |
| JC116-2 | JC116 柯尔特巨蟒左轮 | 持续：受此结附的角色获得［黑刀］。 | 🟡 已接线 | JC116_keertejumangzuolun.cs | JC116_keertejumangzuolun.cs | — |
| JC116-3 | JC116 柯尔特巨蟒左轮 | [FAQ] FAQ： ◆柯尔特巨蟒左轮的撤回能力仅柯尔特巨蟒左轮拥有，若其所在地区被赢取，将柯尔特巨蟒左轮回手，而非其结附的角色。 | ➖ 非效果 | JC116_keertejumangzuolun.cs | JC116_keertejumangzuolun.cs | — |
| JC117-1 | JC117 红眼航班 | [前缀] 结附于本方秘社 | 🟡 已接线 | JC117_hongyanhangban.cs | JC117_hongyanhangban.cs | — |
| JC117-2 | JC117 红眼航班 | 快速行动1，横置：将目标本方角色移动到目标地区。该能力只能在行动阶段发动。 | 🟡 已接线 | JC117_hongyanhangban.cs | JC117_hongyanhangban.cs | — |
| JC117-3 | JC117 红眼航班 | [FAQ] FAQ： ◆若对方的卡牌或能力，对指定的目标角色有位置要求（比如巨石阵看护人的触发能力要求必须是位于相同地区的角色），你可以通过响应发动红眼航班将该角色移动至其他地区，以令该卡牌或能力因目标不合法而失效。 ◆将一个角色移动时，必须是进入另一个地区，而不能选择他正位于的那个地区，也就是说，不能原地移动。 | ➖ 非效果 | JC117_hongyanhangban.cs | JC117_hongyanhangban.cs | — |
| JC118-1 | JC118 停战协议 | 只能在行动阶段打出。 | 🟡 已接线 | JC118_tingzhanxieyi.cs | JC118_tingzhanxieyi.cs | — |
| JC118-2 | JC118 停战协议 | 快速行动：选择目标地区，本回合中该地区略过对抗阶段。 | 🟡 已接线 | JC118_tingzhanxieyi.cs | JC118_tingzhanxieyi.cs | — |
| JC119-1 | JC119 守秘人 | 现身触发：将你的一张手牌背面朝上封印在守秘人上。（你的对手不能检视该牌） | 🟡 已接线 | JC119_shoumiren.cs | JC119_shoumiren.cs | — |
| JC119-2 | JC119 守秘人 | 死亡触发：展示封印在守秘人上的所有牌，你可以打出其中一张牌，视作他具有【快速】且不需要支付其费用（但仍需满足忠诚需求）。将不打出的牌移回其拥有者手上。 | 🟡 已接线 | JC119_shoumiren.cs | JC119_shoumiren.cs | — |
| JC120-1 | JC120 庄严圣像 | [前缀] 结附于目标地区 | 🟡 已接线 | JC120_zhuangyanshengxiang.cs | JC120_zhuangyanshengxiang.cs | — |
| JC120-2 | JC120 庄严圣像 | 触发：当你赢取本地区时，将庄严圣像置入你的资产区，令其成为一个资产。 | 🟡 已接线 | JC120_zhuangyanshengxiang.cs | JC120_zhuangyanshengxiang.cs | — |
| JC121-1 | JC121 空鸣御守 | [前缀] 公开 灵体 不能移动 | 🟡 已接线 | JC121_kongmingyushou.cs | JC121_kongmingyushou.cs | — |
| JC121-2 | JC121 空鸣御守 | 进场触发：将空鸣御守结附于位于本地区的目标本方角色。 | 🟡 已接线 | JC121_kongmingyushou.cs | JC121_kongmingyushou.cs | — |
| JC121-3 | JC121 空鸣御守 | 触发：每当受此结附的角色将受到伤害时，该伤害改为对空鸣御守造成。 | 🟡 已接线 | JC121_kongmingyushou.cs | JC121_kongmingyushou.cs | — |
| JC122-1 | JC122 哈克·亚当斯 | 快速行动2：在目标角色或暗藏者上放置一个锁定标记。 | 🟡 已接线 | JC122_hakeyadangsi.cs | JC122_hakeyadangsi.cs | — |
| JC122-2 | JC122 哈克·亚当斯 | 持续：只要哈克·亚当斯在场，所有具有锁定标记的角色或暗藏者不能翻面。 | 🟡 已接线 | JC122_hakeyadangsi.cs | JC122_hakeyadangsi.cs | — |
| JC123-1 | JC123 饮魂者朱迪 | 快速行动2：在目标角色或暗藏者上放置一个锁定标记。 | 🟡 已接线 | JC123_yinhunzhezhudi.cs | JC123_yinhunzhezhudi.cs | — |
| JC123-2 | JC123 饮魂者朱迪 | 持续：只要饮魂者朱迪在场，所有具有锁定标记的角色或暗藏者失去所有［黑星］和［白星］能力图标。 | 🟡 已接线 | JC123_yinhunzhezhudi.cs | JC123_yinhunzhezhudi.cs | — |
| JC124-1 | JC124 尼古拉斯·勒梅 | 行动3：在目标角色上放置一个哲人石标志。 强制 | 🟡 已接线 | JC124_nigulasileimei.cs | JC124_nigulasileimei.cs | — |
| JC124-2 | JC124 尼古拉斯·勒梅 | 触发：当具有哲人石标志的角色死亡时，将其从墓地移回场上，并由其拥有者操控。该能力在尼古拉斯·勒梅离场后仍然生效。 | 🟡 已接线 | JC124_nigulasileimei.cs | JC124_nigulasileimei.cs | — |
| JC125-1 | JC125 无知路人 | 持续：名称为无知路人的牌，构筑时在牌组中的数量没有限制。 | ⬜ 未开始 | — | — | — |
| JC126-1 | JC126 产业扩张 | 行动：将你牌库顶的一张牌正面置入你的资产区，令其成为一个资产。 | 🟡 已接线 | JC126_chanyekuozhang.cs | JC126_chanyekuozhang.cs | — |
| JC127-1 | JC127 终局 | 行动：选择目标地区，移除该地区上的所有势力标志。然后若该地区有三个或更多时间标志，则消灭该地区上的所有角色。 | 🟡 已接线 | JC127_zhongju.cs | JC127_zhongju.cs | — |
| JC128-1 | JC128 替罪羊 | 行动：选择目标敌方玩家，除非他选择并移除三个他所拥有的势力标志，否则该玩家牺牲一个角色。 | 🟡 已接线 | JC128_tizuiyang.cs | JC128_tizuiyang.cs | — |
| JC129-1 | JC129 操控心智 | 行动：你获得目标敌方角色的控制权直到回合结束。 | 🟡 已接线 | JC129_caokongxinzhi.cs | JC129_caokongxinzhi.cs | — |
| JC130-1 | JC130 深入研究 | 行动：抓两张牌，然后弃一张手牌。 | 🟡 已接线 | JC130_shenruyanjiu.cs | JC130_shenruyanjiu.cs | — |
| JC131-1 | JC131 空投物资 | 行动：从你的牌库中寻找一张牌，将该牌置于你的手中，然后洗牌。 | 🟡 已接线 | JC131_kongtouwuzi.cs | JC131_kongtouwuzi.cs | — |
| JC132-1 | JC132 构筑静态障壁 | 行动：选择目标地区，横置所有位于该地区的角色。 | 🟡 已接线 | JC132_gouzhujingtaizhangbi.cs | JC132_gouzhujingtaizhangbi.cs | — |
| JC133-1 | JC133 操控死尸 | 行动：选择目标地区，令你墓地中的目标角色牌正面进场并置于该地区，该角色额外具有不死生物类别。 | 🟡 已接线 | JC133_caokongsishi.cs | JC133_caokongsishi.cs | — |
| JC133-2 | JC133 操控死尸 | [FAQ] FAQ： ◆当玩家使用操控死尸的能力选择一个带有混乱关键词的角色时，需要随机选择进入的地区，而非直接进入操控死尸选择的地区。 | ➖ 非效果 | JC133_caokongsishi.cs | JC133_caokongsishi.cs | — |
| JC134-1 | JC134 审判 | 行动：每位玩家牺牲一个资产。 | 🟡 已接线 | JC134_shenpan.cs | JC134_shenpan.cs | — |
| JC134-2 | JC134 审判 | [FAQ] FAQ： ◆牺牲的资产可以选择已横置的资产。 | ➖ 非效果 | JC134_shenpan.cs | JC134_shenpan.cs | — |
| JC135-1 | JC135 余震 | 额外费用：支付X费。 | 🟡 已接线 | JC135_yuzhen.cs | JC135_yuzhen.cs | — |
| JC135-2 | JC135 余震 | 快速行动：消灭目标印刷费用为X的附属。 | 🟡 已接线 | JC135_yuzhen.cs | JC135_yuzhen.cs | — |
