# 玩家卡效果台账 · BH 包

> **一行 = 一条效果**。「状态」列是唯一真相源，门禁测试 `EffectLedgerAuditTests` 会读它交叉校验。
> 本文件由 `python 工具/生成效果台账.py --write --pkg=BH` 生成；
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

- 卡：**60** 张，效果条目：**149** 条
- ➖ 非效果 7 ｜ ⬜ 未开始 0 ｜ 🟡 已接线 0 ｜ ✅ 已核查 142 ｜ ⛔ 阻塞 0
- 待拆分可疑切分：**0** 条（备注列带 `⚠待拆分`，人工修文字即可）

| # | 卡号 卡名 | 效果（卡面原文） | 状态 | 实现位置 | 单测 | 备注 |
|---|---|---|---|---|---|---|
| BH001-1 | BH001 虚拟浪游者 | 智谋 | ✅ 已核查 | BH001_xunilangyouzhe.cs | `BhSecondBatchTests` | 2026-12-06 B0B1 首批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BH001-2 | BH001 虚拟浪游者 | 进场触发：在本地区生成一个网站指示物附属。 | ✅ 已核查 | BH001_xunilangyouzhe.cs | `BhSecondBatchTests` | 2026-12-06 B0B1 首批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BH002-1 | BH002 天才玛格丽特 | 智谋 | ✅ 已核查 | BH002_tiancaimagelite.cs | `BhSecondBatchTests` | 2026-12-06 B0B1 首批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BH002-2 | BH002 天才玛格丽特 | 快速行动3，弃一张牌：若堆叠中的目标卡牌之印刷费用小于或等于你所弃的牌，则终止之。 | ✅ 已核查 | BH002_tiancaimagelite.cs | `BhSecondBatchTests` | 2026-12-06 B0B1 首批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BH003-1 | BH003 玛格丽特的能量灌注 | ➖ 隐秘：+3 | ➖ 非效果 | BH003_magelitedenengliangguanzhu.cs | — | — |
| BH003-2 | BH003 玛格丽特的能量灌注 | 快速行动：目标角色获得［黑刀］［黑刀］或+2防御力直到回合结束。 | ✅ 已核查 | BH003_magelitedenengliangguanzhu.cs | `BhFirstBatchTests` | 2026-12-06 B0B1 首批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BH004-1 | BH004 幻灭实质 | ➖ 隐秘：+3 | ➖ 非效果 | BH004_huanmieshizhi.cs | — | — |
| BH004-2 | BH004 幻灭实质 | 快速行动：终止堆叠中的目标附属牌。预测2。 | ✅ 已核查 | BH004_huanmieshizhi.cs | `BhFirstBatchTests` | 2026-12-06 B0B1 首批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BH005-1 | BH005 计划：虚拟导师 | [前缀] 结附于本方秘社 | ✅ 已核查 | BH005_jihuaxunidaoshi.cs | `BhThirdBatchTests` | 生产打出允许本方秘社，拒绝敌方秘社。 `SCN-BH005-SECRET-ADVANCE-TRANSFORM-ENTER-DRAW` |
| BH005-2 | BH005 计划：虚拟导师 | [前缀] 【隐秘】秘密计划 | ✅ 已核查 | BH005_jihuaxunidaoshi.cs | `BhThirdBatchTests` | 实卡有本方隐秘才允许背面秘密打出，第一次推进保持秘密状态。 `SCN-BH005-SECRET-ADVANCE-TRANSFORM-ENTER-DRAW` |
| BH005-3 | BH005 计划：虚拟导师 | 可推进 | ✅ 已核查 | BH005_jihuaxunidaoshi.cs | `BhThirdBatchTests` | 正式推进入口增加推进计数，其他标志不会提前触发转变。 `SCN-BH005-SECRET-ADVANCE-TRANSFORM-ENTER-DRAW` |
| BH005-4 | BH005 计划：虚拟导师 | 强制触发：达成推进2时，进入目标地区并转变，然后抓一张牌。 | ✅ 已核查 | BH005_jihuaxunidaoshi.cs | `BhThirdBatchTests` | 第二次实际推进强制选区并转变，进场所见已为转变面，随后抓牌。目标失效时保持原牌且不抓。 `SCN-BH005-SECRET-ADVANCE-TRANSFORM-ENTER-DRAW` |
| BH006-1 | BH006 水晶球 | [前缀] 结附于目标本方角色 | ✅ 已核查 | BH006_shuijingqiu.cs | `BhSecondBatchTests` | 2026-12-06 B0B1 首批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BH006-2 | BH006 水晶球 | 进场触发：抓一张牌，然后弃一张牌。 | ✅ 已核查 | BH006_shuijingqiu.cs | `BhSecondBatchTests` | 2026-12-06 B0B1 首批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BH006-3 | BH006 水晶球 | 持续：受此结附的角色获得智谋。（当你赢得此角色所参与的调查对抗时，在本地区放置一个本方势力标志。） | ✅ 已核查 | BH006_shuijingqiu.cs | `BhSecondBatchTests` | 2026-12-06 B0B1 首批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BH007-1 | BH007 拳击手 | [前缀] 公开 威名 | ✅ 已核查 | BH007_quanjishou.cs | `BhFirstBatchTests` | 2026-12-06 B0B1 首批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BH007-2 | BH007 拳击手 | 快速行动1：拳击手获得［黑刀］直到回合结束。 | ✅ 已核查 | BH007_quanjishou.cs | `BhFirstBatchTests` | 2026-12-06 B0B1 首批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BH008-1 | BH008 追踪高手 | [前缀] 【先手】机动 | ✅ 已核查 | BH008_zhuizonggaoshou.cs | `BhSecondBatchTests` | 用真实换回合验证两方先手切换后机动实时互换。`bh-followup-verify-20261208` |
| BH008-2 | BH008 追踪高手 | 触发：当一个敌方角色或暗藏者移动时，在其上放置一个锁定标志，追踪高手获得［黑眼］直到回合结束。 | ✅ 已核查 | BH008_zhuizonggaoshou.cs | `BhSecondBatchTests` | 2026-12-06 B0B1 首批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BH009-1 | BH009 弦琴诗人 | [前缀] 非资产 | ✅ 已核查 | BH009_xianqinshiren.cs | `BhSecondBatchTests` | 2026-12-06 B0B1 首批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BH009-2 | BH009 弦琴诗人 | 进场触发：自你牌库顶的四张牌中寻找一张角色或装备牌，将该牌置于你的手中，将其余牌置于本方墓地。若本地区有本方威名角色，改为寻找至多两张。 | ✅ 已核查 | BH009_xianqinshiren.cs | `BhSecondBatchTests` | 2026-12-06 B0B1 首批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BH010-1 | BH010 默契搭档 | 威名 | ✅ 已核查 | BH010_moqidadang.cs | `BhFourthBatchTests` | 2026-12-06 B3 接入（BH-R01 裁定 A 固有威名配对；） ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BH010-2 | BH010 默契搭档 | 触发：当你因威名能力在一个地区上放置本方势力标志时，额外放置一个本方势力标志。 | ✅ 已核查 | BH010_moqidadang.cs | `BhFourthBatchTests` | 2026-12-06 B3 接入（BH-R01 裁定 A 独立触发绕过去重防循环；） ｜ 单张与双实例独立额外放置，非威名及敌方事件不触发。本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BH011-1 | BH011 窥秘灵能者 | 威名 | ✅ 已核查 | BH011_kuimilingnengzhe.cs | `BhFourthBatchTests` | 固有威名经获胜事件实际放标志，和 BH010 的额外标志分别处理。`bh-followup-verify-20261208` |
| BH011-2 | BH011 窥秘灵能者 | 触发：当你因威名能力在一个地区上放置本方势力标志时，抓一张牌。 | ✅ 已核查 | BH011_kuimilingnengzhe.cs | `BhFourthBatchTests` | 本方威名实际放置抓一张，排除他方与非威名来源。`bh-followup-verify-20261208` |
| BH011-3 | BH011 窥秘灵能者 | 持续：若你的资产区内有【心心】，所有本方威名角色获得［白眼］。 | ✅ 已核查 | BH011_kuimilingnengzhe.cs | `BhFourthBatchTests` | 验证零、一、两心及回落，对自身和跨区本方威名即时授予白眼。`bh-followup-verify-20261208` |
| BH012-1 | BH012 夜班员工 | [前缀] 结附于目标本方暗藏者 | ✅ 已核查 | BH012_yebanyuangong.cs | `BhFourthBatchTests` | 目标规则仅接受本方暗藏者，拒绝正面与敌方，宿主现身换版后脱附。`bh-followup-verify-20261208` |
| BH012-2 | BH012 夜班员工 | 持续：当你赢得受此结附的暗藏者所参与的势力对抗时，抓一张牌。 | ✅ 已核查 | BH012_yebanyuangong.cs | `BhFourthBatchTests` | 真实势力对抗同步及异步无栈直结，覆盖横置、其他地区、敌方获胜及宿主现身脱附。`bh-followup-verify-20261208` |
| BH013-1 | BH013 星野的决意 | [前缀] 结附于目标本方角色 | ✅ 已核查 | BH013_xingyedejueyi.cs | `BhFirstBatchTests` | 2026-12-06 B0B1 首批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BH013-2 | BH013 星野的决意 | 持续：受此结附的角色获得［黑刀］和+2防御力，并获得威名。 手牌 | ✅ 已核查 | BH013_xingyedejueyi.cs | `BhFirstBatchTests` | 2026-12-06 B0B1 首批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BH013-3 | BH013 星野的决意 | 触发：当你从手中弃掉星野的决意时，你可以将其从墓地放置进场并结附于目标本方角色上。 | ✅ 已核查 | BH013_xingyedejueyi.cs | `BhFirstBatchTests` | 2026-12-06 B0B1 首批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BH014-1 | BH014 不动明王纹身 | [前缀] 结附于目标本方角色 | ✅ 已核查 | BH014_budongmingwangwenshen.cs | `BhThirdBatchTests` | 真实打出拒绝敌方宿主，合法入栈并结附本方角色。 `SCN-BH014-LOCKS-FRIENDLY-DESTRUCTION-PROTECTION-SNAPSHOT` |
| BH014-2 | BH014 不动明王纹身 | 持续：受此结附的角色获得［黑星］和+1防御力，并获得威名和【先手】屏障，且额外具有猎手类别。 | ✅ 已核查 | BH014_budongmingwangwenshen.cs | `BhThirdBatchTests` | 实卡覆盖图标、防御、威名和猎手及先手切换时的屏障开关，附属离场撤除授予。 `SCN-BH014-FRIENDLY-HOST-PRINTED-GRANTS-FIRST-PLAYER-BARRIER` |
| BH014-3 | BH014 不动明王纹身 | 快速行动1，横置，牺牲一个猎手角色：本回合中，所有本方角色不能被消灭。 | ✅ 已核查 | BH014_budongmingwangwenshen.cs | `BhThirdBatchTests` | R65 实际支付一费和横置、牺牲猎手，保护结算时的本方角色。新进场、夺控、换版、牺牲和创伤按裁定处理。 `SCN-BH014-LOCKS-FRIENDLY-DESTRUCTION-PROTECTION-SNAPSHOT` |
| BH015-1 | BH015 野心学徒 | 快速行动2：野心学徒成为吸血鬼角色，具有［白刀］［黑星］和1防御力，然后饮血1。 | ✅ 已核查 | BH015_yexinxuetu.cs | `BhThirdBatchTests` | 正式付费并结算实际吸血鬼形态和饮血，验证目标属性与离场还原。 `SCN-BH015-PAID-VAMPIRE-FORMS-DRINK-AND-DRAW` |
| BH015-2 | BH015 野心学徒 | 快速行动3：若野心学徒是吸血鬼角色，则成为吸血鬼/法师角色，具有［黑眼］［黑眼］［黑刀］［黑星］和2防御力，然后抓一张牌。 | ✅ 已核查 | BH015_yexinxuetu.cs | `BhThirdBatchTests` | 实际付费后按结算时吸血鬼条件更新类别与图标，条件失败时没有抓牌。 `SCN-BH015-PAID-VAMPIRE-FORMS-DRINK-AND-DRAW` |
| BH016-1 | BH016 堕落神父 | [前缀] 【隐秘】屏障 | ✅ 已核查 | BH016_duoluoshenfu.cs | `DrinkBloodBatchATests` | 本方隐秘建立和抵消实时开关屏障。 `bh-bq-draw-reset-20261208b` |
| BH016-2 | BH016 堕落神父 | 进场触发：若本方秘社上有【隐秘】，饮血1。 | ✅ 已核查 | BH016_duoluoshenfu.cs | `DrinkBloodBatchATests` | 真实进场时只在本方有隐秘时饮血，实际可以选择非首位的封印鲜血，完成附属和加成。 `bh-bq-draw-reset-20261208b` |
| BH016-3 | BH016 堕落神父 | 持续：若有其他附属结附于其上，堕落神父获得［黑眼］。 | ✅ 已核查 | BH016_duoluoshenfu.cs | `DrinkBloodBatchATests` | 实际结附后图标和调查力同步，脱离后撤销。 `bh-bq-draw-reset-20261208b` |
| BH017-1 | BH017 觅血者 | ➖ 隐秘：+2 | ➖ 非效果 | BH017_mixuezhe.cs | — | — |
| BH017-2 | BH017 觅血者 | 现身触发：从游戏外寻找两张名为鲜血的牌，将这些牌置于本方墓地。 | ✅ 已核查 | BH017_mixuezhe.cs | `BhFourthBatchTests` | 两次真实现身各从游戏外创建两张真实鲜血，身份独立且正常广播入墓。`bh-followup-verify-20261208` |
| BH018-1 | BH018 异化鳄龟 | [前缀] 隐匿 袭击1 不能被装备结附 | ✅ 已核查 | BH018_yihuaegui.cs | `BhThirdBatchTests` | 实际秘密派遣及现身，锁定同区袭击，生产打出拒绝装备。 `SCN-BH018-DEPLOY-REVEAL-STRIKE-AND-BLOOD-LATENT` |
| BH018-2 | BH018 异化鳄龟 | 持续：若本地区有本方法师或吸血鬼角色，异化鳄龟获得［黑眼］［黑星］。 | ✅ 已核查 | BH018_yihuaegui.cs | `BhThirdBatchTests` | 2026-12-06 B2 接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BH018-3 | BH018 异化鳄龟 | 快速行动，弃一张名为鲜血的牌：潜伏。 | ✅ 已核查 | BH018_yihuaegui.cs | `BhThirdBatchTests` | 正式快速行动选择并弃掉符合牌名的鲜血，响应后实际结算潜伏。 `SCN-BH018-DEPLOY-REVEAL-STRIKE-AND-BLOOD-LATENT` |
| BH019-1 | BH019 幽影少女阿黛尔 | 额外费用：牺牲任意数量名为鲜血的附属。你每牺牲一个鲜血，幽影少女阿黛尔的所需费用减少2。 | ✅ 已核查 | BH019_youyingshaonvadaier.cs | `DrinkBloodBatchATests` | 真实打出验证两张鲜血各减两费并实际牺牲，非法和敌方附属拒绝。 `bh-bq-draw-reset-20261208b` |
| BH019-2 | BH019 幽影少女阿黛尔 | 死亡触发：至多两个目标本方吸血鬼角色饮血1。 | ✅ 已核查 | BH019_youyingshaonvadaier.cs | `DrinkBloodBatchATests` | 真实死亡后至多两位本方吸血鬼，按选择次序逐个饮血，不能二次取已结附鲜血。 `bh-bq-draw-reset-20261208b` |
| BH020-1 | BH020 计划：避世密约 | [前缀] 结附于本方秘社 秘密计划 可推进 | ✅ 已核查 | BH020_jihuabishimiyue.cs | `BhThirdBatchTests` | 2026-12-06 B2 接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BH020-2 | BH020 计划：避世密约 | 持续：在进行隐秘对抗时，你所展示的吸血鬼和阴谋牌获得+2。（在秘密计划状态下此能力不生效。） | ✅ 已核查 | BH020_jihuabishimiyue.cs | `BhThirdBatchTests` | 2026-12-06 B2 接入 ｜ 正面匹配加值，背面及类别不匹配均作对照。本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BH020-3 | BH020 计划：避世密约 | 快速行动，牺牲计划：避世密约：若本计划达成推进3，将至多三个本方角色潜伏。 | ✅ 已核查 | BH020_jihuabishimiyue.cs | `BhThirdBatchTests` | 2026-12-06 B2 接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BH021-1 | BH021 “发条” | 时间标志2 | ✅ 已核查 | BH021_fatiao.cs | `BhThirdBatchTests` | 实卡打出进场有两个时间标志。 `SCN-BH021-ENTER-TIME-AND-OWN-CORE-REST-ON-DEATH` |
| BH021-2 | BH021 “发条” | 死亡触发：自本方核心区上移除一个休整标志。 | ✅ 已核查 | BH021_fatiao.cs | `BhThirdBatchTests` | 双方核心真实返核后，以自身死亡删除本方一个休整；其他死亡、普通离场和空休整验证。 `SCN-BH021-ENTER-TIME-AND-OWN-CORE-REST-ON-DEATH` |
| BH022-1 | BH022 修正者提嘉 | 持续：本方秘社上每有一个【隐秘】，修正者提嘉就获得［黑眼］和+1防御力。 | ✅ 已核查 | BH022_xiuzhengzhetijia.cs | `BqCoreAreaTests` | 实际本方秘社隐秘标志增减改变黑眼与防御，敌方标志不影响。 `SCN-BH022-REAL-SECRET-SCALE-AND-BARRIER-COST` |
| BH022-2 | BH022 修正者提嘉 | 快速行动，从本方秘社上移除一个【隐秘】：修正者提嘉获得屏障直到回合结束。 【核心】牺牲一个角色，然后在本方秘社上放置一个【隐秘】标志。 | ✅ 已核查 | BH022_xiuzhengzhetijia.cs | `BqCoreAreaTests` | 实际付秘社隐秘激活屏障并到期，命令调用核心须真正牺牲才放隐秘。 `SCN-BH022-REAL-SECRET-SCALE-AND-BARRIER-COST`、`SCN-BH022-CORE-SECRET-REQUIRES-ACTUAL-SACRIFICE` |
| BH023-1 | BH023 雨果·劳伦斯 | 时间标志2 | ✅ 已核查 | BH023_yuguolaolunsi.cs | `BhThirdBatchTests` | 真实首次进场附带两枚印刷时间标志。 `SCN-BH023-TIME-FOUR-ORDERED-ZERO-TO-TWO-MODES` |
| BH023-2 | BH023 雨果·劳伦斯 | [前缀] 【隐秘】时间标志2 | ✅ 已核查 | BH023_yuguolaolunsi.cs | `BhThirdBatchTests` | 持本方隐秘时实际进场另加两枚时间标志。 `SCN-BH023-TIME-FOUR-ORDERED-ZERO-TO-TWO-MODES` |
| BH023-3 | BH023 雨果·劳伦斯 | 快速行动，自本方卡牌上移除四个时间标志，选择至多两项： ·将雨果·劳伦斯置于你的牌库顶。 ·对本地区的所有角色造成1点伤害。 ·每位玩家各牺牲一个资产。 ·毁灭本地区。 | ✅ 已核查 | BH023_yuguolaolunsi.cs | `BhThirdBatchTests` | 真实选零至两项，声明时实付四枚本方时间标志并锁定顺序。实际验证取消、旧地区伤害和资产牺牲后续毁灭。 `SCN-BH023-TIME-FOUR-ORDERED-ZERO-TO-TWO-MODES` |
| BH024-1 | BH024 雨果的时间流 | [前缀] 【暴露】非资产 | ✅ 已核查 | BH024_yuguodeshijianliu.cs | `BhThirdBatchTests` | 实卡手牌按本方暴露标志拒绝建立资产。 `SCN-BH024-DUEL-AND-INDEPENDENT-TARGETS` |
| BH024-2 | BH024 雨果的时间流 | 行动：进行一次隐秘对抗。本次隐秘对抗中你所展示的【红】牌获得+3。在目标角色或附属上放置两个时间标志。若你赢得本次隐秘对抗，毁灭目标地区。 | ✅ 已核查 | BH024_yuguodeshijianliu.cs | `BhThirdBatchTests` | 宣告同时锁定牌及地区，实际红牌加值分胜负。牌或区单独失效只挡自身动作。 `SCN-BH024-DUEL-AND-INDEPENDENT-TARGETS` |
| BH025-1 | BH025 注定的危险 | [前缀] 结附于目标非核心角色 | ✅ 已核查 | BH025_zhudingdeweixian.cs | `BhThirdBatchTests` | 真实 JZ042 换秘社后，卡效仍按原核心区识别并排除实际核心角色。 `SCN-BH025-EXCLUDES-LIVE-CORE-AND-PREPARES-TRAUMA-RUINS-DRAW` |
| BH025-2 | BH025 注定的危险 | 准备步骤强制触发：对所结附的角色造成1点创伤。若本地区已毁灭，抓一张牌。 | ✅ 已核查 | BH025_zhudingdeweixian.cs | `BhThirdBatchTests` | 实际准备步骤创伤致死时，地区已毁灭仍独立抓牌，正常地区不抓。 `SCN-BH025-EXCLUDES-LIVE-CORE-AND-PREPARES-TRAUMA-RUINS-DRAW` |
| BH026-1 | BH026 雨果的溯时装置 | [前缀] 结附于本方秘社 | ✅ 已核查 | BH026_yuguodesushizhuangzhi.cs | `BhThirdBatchTests` | 实卡打出只可结附于本方秘社。`SCN-BH026-ATTACH-OWN-COUNCIL-PREPARE-TIME` |
| BH026-2 | BH026 雨果的溯时装置 | 准备步骤触发：在雨果的溯时装置上放置一个时间标志。 | ✅ 已核查 | BH026_yuguodesushizhuangzhi.cs | `BhThirdBatchTests` | 实卡准备到排序窗分别接受和放弃，仅在装置上计标志。`bh-bq-drink-followup-20261208` |
| BH026-3 | BH026 雨果的溯时装置 | 行动，1，横置，自本方卡牌上移除两个时间标志：展示你的牌库顶牌。若该牌是角色牌，你可以将其放置进场并位于目标地区。在回合结束时令该角色潜伏。 | ✅ 已核查 | BH026_yuguodesushizhuangzhi.cs | `BhThirdBatchTests` | 实卡宣告精确分摊两个时间标志。锁定展示牌，角色获准进场后按新身份登记回合末潜伏。覆盖取消、非角色、换版。 `SCN-BH026-SPLIT-COST-REVEAL-ENTER-AND-LATENT` |
| BH027-1 | BH027 决绝的士官 | 准备步骤强制触发：若本方秘社上有失控标志，则对决绝的士官造成1点创伤并移除一个失控标志，然后你可以抓一张牌。 | ✅ 已核查 | BH027_juejuedeshiguan.cs | `BhThirdBatchTests` | 首制与实跑：真实支付2入场；准备强制先创伤并移除本方失控，再确认是否抓牌；只有敌方标志时跳过。SCN-BH027-PREPARE-OUT-OF-CONTROL-MARK。 |
| BH028-1 | BH028 数据窃取者 | 进场触发：除非目标玩家支付2，否则从其秘社上移除一个【隐秘】标志，然后在本方秘社上放置一个【隐秘】标志。 | ✅ 已核查 | BH028_shujuqiequzhe.cs | `BhThirdBatchTests` | 实际进场锁定任一玩家，由目标座位选择支付。验证支付成功、拒付、无标志与选择本方。 `SCN-BH028-ENTER-TARGET-PAYS-OR-TRANSFERS-ACTUAL-SECRET` |
| BH028-2 | BH028 数据窃取者 | 快速行动，支付2【名誉点】：潜伏。 | ✅ 已核查 | BH028_shujuqiequzhe.cs | `BhThirdBatchTests` | 生产入口校验名誉不足，合法入栈时付二名誉，响应前仍正面，实际结算后潜伏。 `SCN-BH028-QUICK-LATENT-PAYS-TWO-RENOWN` |
| BH029-1 | BH029 异体支援组 | [前缀] 灵体 | ✅ 已核查 | BH029_yitizhiyuanzu.cs | `BhThirdBatchTests` | 实卡在场灵体生效。 `SCN-BH029-OWN-ENEMY-LOCK-AND-RENOWN-CORE` |
| BH029-2 | BH029 异体支援组 | [前缀] 【隐秘】护盾1 | ✅ 已核查 | BH029_yitizhiyuanzu.cs | `BhThirdBatchTests` | 验证本方秘社隐秘存在或缺失时的实卡进场标志。 `SCN-BH029-OWN-ENEMY-LOCK-AND-RENOWN-CORE` |
| BH029-3 | BH029 异体支援组 | 触发：当你在一个敌方角色或暗藏者上放置锁定标志时，在本地区上放置一个本方势力标志。你获得1【名誉点】。 | ✅ 已核查 | BH029_yitizhiyuanzu.cs | `BhThirdBatchTests` | 按实际放标方、敌方角色与暗藏者收集，仅本地区增加势力，获得一点名誉。 `SCN-BH029-OWN-ENEMY-LOCK-AND-RENOWN-CORE` |
| BH029-4 | BH029 异体支援组 | 行动，支付2【名誉点】：发动一次【核心】能力。 | ✅ 已核查 | BH029_yitizhiyuanzu.cs | `BhThirdBatchTests` | 实际支付两点名誉后调用核心区能力并完成预测。 `SCN-BH029-OWN-ENEMY-LOCK-AND-RENOWN-CORE` |
| BH030-1 | BH030 引咎辞职 | ➖ 隐秘：+2 | ➖ 非效果 | BH030_yinjiucizhi.cs | — | — |
| BH030-2 | BH030 引咎辞职 | 快速行动：目标敌方玩家选择一个其所操控的角色，令该角色潜伏。你获得1【名誉点】。 | ✅ 已核查 | BH030_yinjiucizhi.cs | `BhThirdBatchTests` | 实卡快速打出，敌方玩家选其角色潜伏，发动方独立获名誉点。无候选时仍获点。`bh-bq-drink-followup-20261208` |
| BH031-1 | BH031 水下作业 | 快速行动：选择一项： ·本方核心角色获得+1防御力和屏障直到回合结束。 ·在位于水域地区的所有敌方角色和暗藏者上各放置一个锁定标志。你获得2【名誉点】。 ·进行一次隐秘对抗，在本次隐秘对抗中你所展示的【国家机构】牌获得+3。你获得1【名誉点】。 | ✅ 已核查 | BH031_shuixiazuoye.cs | `BhThirdBatchTests` | 实际模态选择覆盖核心增防与屏障到期、只锁水域敌方角色和暗藏者、只给本方机构展示牌加三及各模式名誉。 `SCN-BH031-MODES-CORE-WATER-AND-SECRET-DUEL` |
| BH032-1 | BH032 计划：创世纪 | [前缀] 结附于本方秘社 | ✅ 已核查 | BH032_jihuachuangshiji.cs | `CqPlanAdvanceNp25Tests` | NP25：`TargetRules{Kind=Council, Restrictions=Friendly}`（卡文写「**本方**秘社」；受管 `Managed` ＋ 承诺 `EXP-BH032-SECRET-PLAN` ＋ `SCN-NP25-PLAN-PREFIX-ALL` 背书） |
| BH032-2 | BH032 计划：创世纪 | [前缀] 【隐秘】秘密计划 | ✅ 已核查 | BH032_jihuachuangshiji.cs | `CqPlanAdvanceNp25Tests` | NP25：`SecretPlan=true` ＋ `SecretPlanNeedsCovertMark=true`（秘密打出需本方秘社【隐秘】）；同上承诺与场景 |
| BH032-3 | BH032 计划：创世纪 | 可推进 | ✅ 已核查 | BH032_jihuachuangshiji.cs | `CqPlanAdvanceNp25Tests` | NP25：`CanAdvance=true`；同上承诺与场景 |
| BH032-4 | BH032 计划：创世纪 | 行动：牺牲计划：创世纪：自你牌库顶的X张牌中寻找一个印刷费用小于或等于X的角色牌，将该角色放置进场并置于目标地区，将其余牌以随机顺序置于你的牌库底。X等于本附属上的推进标志数量。 | ✅ 已核查 | BH032_jihuachuangshiji.cs | `CqPlanAdvanceNp25Tests` | NP25：**代价层**——`ActivateCondition="牺牲本卡"`（入堆叠前牺牲本附属；用户 2026-11-20 裁定「附属允许在代价层 Sacrifice」）；`ValueExpr="计数:卡上标志:推进标志:自身:死亡快照"`（代价先付 ⇒ 结算时本卡已在墓地，实时 `Counters` 被清空，必须读快照；第 5 段是新语法，缺省不变）；`NeedsAreaTarget=true`（落点＝本次结算目标地区，**不是** `Target.Kind=Area`）；筛选 `费用<=$X;类别:角色`；范围 `牌库顶:$X`；`附加="余牌置底"`（**不洗整库**，范围外顺序不变）。用例 `SCN-BH032-4-TOP-N-REST-BOTTOM`、`SCN-NP25-PLAN-COST-IS-SACRIFICE`；门禁 `EXP-BH032-4` |
| BH033-1 | BH033 物种管控中心 | [前缀] 结附于本方秘社 | ✅ 已核查 | BH033_wuzhongguankongzhongxin.cs | `BhThirdBatchTests` | 实际支付并结附本方秘社，敌方秘社不可成为目标。 `SCN-BH033-PAID-ATTACH-TO-OWN-COUNCIL` |
| BH033-2 | BH033 物种管控中心 | 强制触发：当一个角色进场时，若该角色的印刷费用大于其操控者的资产数量，牺牲物种管控中心，然后消灭该角色。 | ✅ 已核查 | BH033_wuzhongguankongzhongxin.cs | `BhThirdBatchTests` | 实际角色进场读取其控制者资产数，平值与暗藏不触发，牺牲中心才消灭。回应期间中心离场时不消灭。`bh049-distribution-20261208` |
| BH034-1 | BH034 思维同步仪 | [前缀] 结附于目标敌方角色 | ✅ 已核查 | BH034_siweitongbuyi.cs | `BhThirdBatchTests` | 真实打出目标门禁只允许敌方角色。获得控制权后保持结附，脱附时归还。`bh049-distribution-20261208` |
| BH034-2 | BH034 思维同步仪 | 进场触发：选择一项： ·在所结附的角色上放置一个锁定标志，抓一张牌。 ·若所结附的角色上有锁定标志，你获得该角色的操控权直到思维同步仪离场。 | ✅ 已核查 | BH034_siweitongbuyi.cs | `BhThirdBatchTests` | 2026-12-06 B2 接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BH035-1 | BH035 看护哈拉和林的乌都干 | [前缀] 【暴露】非资产 | ✅ 已核查 | BH035_kanhuhalahelindewudougan.cs | `BhFourthBatchTests` | 实卡建立资产业务入口随秘社暴露标志开关。`bh-followup-verify-20261208` |
| BH035-2 | BH035 看护哈拉和林的乌都干 | 现身触发：从游戏外寻找一张名为无名尸体的牌，将该牌置于本方墓地。 | ✅ 已核查 | BH035_kanhuhalahelindewudougan.cs | `BhFourthBatchTests` | 普通正面进场无触发，真实现身从游戏外置指定牌到本方墓地并广播入墓。`bh-followup-verify-20261208` |
| BH036-1 | BH036 赛伊拉，遮蔽者 | 持续：所有本方附属和资产获得屏障。 | ✅ 已核查 | BH036_saiyilazhebizhe.cs | `BhThirdBatchTests` | 实际附属、资产获屏障，离场撤回。 `SCN-BH036-AURA-AND-STACK-TERMINATION` |
| BH036-2 | BH036 赛伊拉，遮蔽者 | 持续：堆叠中的本方卡牌或能力不能被终止。 | ✅ 已核查 | BH036_saiyilazhebizhe.cs | `BhThirdBatchTests` | 验本方真实卡牌及能力入栈后的终止拦截和解除。 `SCN-BH036-AURA-AND-STACK-TERMINATION` |
| BH036-3 | BH036 赛伊拉，遮蔽者 | 神秘学博弈·横置一个本方附属（手牌 | ✅ 已核查 | BH036_saiyilazhebizhe.cs | `BhThirdBatchTests` | 与后续括注为同一手牌能力。实际选择并横置本方附属。 `SCN-BH036-HAND-GAMBIT-TAPS-FRIENDLY-ATTACHMENT` |
| BH036-4 | BH036 赛伊拉，遮蔽者 | 行动，横置一个本方附属，从你手中弃掉此牌：进行一次隐秘对抗。） | ✅ 已核查 | BH036_saiyilazhebizhe.cs | `BhThirdBatchTests` | 真实手牌入口支付附属横置与弃置，经双方展示结算对抗。 `SCN-BH036-HAND-GAMBIT-TAPS-FRIENDLY-ATTACHMENT` |
| BH037-1 | BH037 赛伊拉的运势风暴 | ➖ 隐秘：若你的手牌数量等于或大于四张，+3 行动：弃掉你的手牌，然后抓等量的牌。若本方秘社上有【隐秘】，额外抓一张牌。 | ➖ 非效果 | BH037_saiyiladeyunshifengbao.cs | `BhThirdBatchTests` | 2026-12-06 B2 已实现接线；因生成脚本将条件隐秘行首与行动句合判为➖非效果，保持原状态待修复切分器 |
| BH038-1 | BH038 三个愿望 | 传闻 | ✅ 已核查 | BH038_sangeyuanwang.cs | `BhThirdBatchTests` | 实卡效果入墓触发传闻，普通打出结算后送墓不触发。 `bh038-msbq02-shared-dec08` |
| BH038-2 | BH038 三个愿望 | 行动：选择角色、附属或事务牌。展示你的牌库顶牌。若所展示的牌是你所选择的类别，将该牌置于你的手中，否则将该牌置于本方墓地。将该过程再重复两次。 | ✅ 已核查 | BH038_sangeyuanwang.cs | `BhThirdBatchTests` | 真实支付打出后三轮独立选类别和公开确认，匹配置手，不匹配置墓。 `bh038-msbq02-shared-dec08` |
| BH039-1 | BH039 运河畔的流浪儿 | 持续：本方秘社上每有一个【隐秘】，运河畔的流浪儿获得一个［白眼］。 | ✅ 已核查 | BH039_yunhepandeliulanger.cs | `BhThirdBatchTests` | 2026-12-06 B2 接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BH039-2 | BH039 运河畔的流浪儿 | 触发：当运河畔的流浪儿从任意区域置于本方墓地时，若你操控一个或更多副名为圣甲虫产业的本方附属，在目标地区上放置一个本方势力标志。 | ✅ 已核查 | BH039_yunhepandeliulanger.cs | `BhThirdBatchTests` | 2026-12-06 B2 接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BH040-1 | BH040 西哈努克唤灵者 | 现身触发：将你墓地中的目标不死生物角色牌以暗藏者状态置于本地区。 | ✅ 已核查 | BH040_xihanukehuanlingzhe.cs | `MysticGambitBatchTests` | 真实现身从本方墓地筛不死生物角色，并以暗藏状态置于来源地区。`codex-bq-new-cards` |
| BH040-2 | BH040 西哈努克唤灵者 | 神秘学博弈·牺牲一个角色（手牌 | ✅ 已核查 | BH040_xihanukehuanlingzhe.cs | `MysticGambitBatchTests` | 同一手牌能力。走真实选牺牲、送墓与弃牌广播，再结隐秘对抗。无合法牺牲对象时不能发动。 `codex-bq-new-cards` |
| BH040-3 | BH040 西哈努克唤灵者 | 行动，牺牲一个角色，从你手中弃掉此牌：进行一次隐秘对抗。） | ✅ 已核查 | BH040_xihanukehuanlingzhe.cs | `MysticGambitBatchTests` | 同一手牌能力。走真实选牺牲、送墓与弃牌广播，再结隐秘对抗。无合法牺牲对象时不能发动。 `codex-bq-new-cards` |
| BH041-1 | BH041 突变食尸鬼 | 准备步骤强制触发：将你墓地中的一张牌置于你的牌库底，否则牺牲突变食尸鬼。 | ✅ 已核查 | BH041_tubianshishigui.cs | `BhThirdBatchTests` | R07。真实选择成功置底保留本卡，放弃、空墓地及选中牌过时均实际牺牲。 `ghoul-grave-upkeep-dec08` |
| BH041-2 | BH041 突变食尸鬼 | 结束步骤触发：若本地区有副名为圣甲虫产业的本方附属，或本回合中有一张或更多角色牌离开你的墓地，抓一张牌。 | ✅ 已核查 | BH041_tubianshishigui.cs | `BhThirdBatchTests` | 验本地区附属和本回合本方角色离墓两支。排除他方和旧回合，同次两支同时成立只抓一张。 `ghoul-grave-upkeep-dec08` |
| BH042-1 | BH042 威廉夫妇 | [前缀] 声望 | ✅ 已核查 | BH042_weilianfufu.cs | `BqFourthBatchATests` | 固有声望在同一事件只收集一次，并经 BH055 联动验证放置实际标志。`bh-followup-verify-20261208` |
| BH042-2 | BH042 威廉夫妇 | [前缀] 【隐秘】撤回 | ✅ 已核查 | BH042_weilianfufu.cs | `BhThirdBatchTests` | 有无本方隐秘分别通过实际赢取地区验证。具有撤回时，在赢取区域的后续触发前验证实际归位。 `SCN-BH042-SECRET-WITHDRAW-AFTER-REAL-AREA-WIN` |
| BH042-3 | BH042 威廉夫妇 | 持续：所有结附于地区上，且副名为圣甲虫产业的本方附属获得［黑眼］［黑星］。 | ✅ 已核查 | BH042_weilianfufu.cs | `BqFourthBatchATests` | 本方跨区圣甲虫地区附属的黑眼黑星计入地区合计，排除敌方、秘社附属和其他副名并验证撤销。`bh-followup-verify-20261208` |
| BH043-1 | BH043 蒂亚戈 | 智谋 不能被锁定 | ✅ 已核查 | BH043_diyage.cs | `BhFourthBatchTests` | 调查获胜智谋只放一次势力标志。不能被锁定拦截两种别名、允许成为目标，潜伏后注销。 `bh-followup-verify-20261208` |
| BH043-2 | BH043 蒂亚戈 | 持续：若本方秘社上有【隐秘】，则所有本方【黑】角色和罪犯角色的［白眼］能力图标替换为［黑眼］。 | ✅ 已核查 | BH043_diyage.cs | `BhFourthBatchTests` | 本方黑色和罪犯并集含自身，动态替换等量白眼，排除敌方并精确还原。 `bh-followup-verify-20261208` |
| BH043-3 | BH043 蒂亚戈 | 快速行动，横置，弃一张牌：潜伏。 | ✅ 已核查 | BH043_diyage.cs | `BhFourthBatchTests` | 实际发动失败时无横置或弃牌；通过时实付横置与弃一，进堆叠结算后潜伏。 `four-pack-dec08-already-wired-review-2` |
| BH044-1 | BH044 免疫体样本 | 只能从墓地中打出免疫体样本。 结附于目标本方角色或目标副名为圣甲虫产业的本方附属 | ✅ 已核查 | BH044_mianyitiyangben.cs | `BhThirdBatchTests` | 实际拒绝手牌打出、敌方角色及错误副名附属，接受墓地出牌结附两类合法本方宿主。 `SCN-BH044-GRAVEYARD-PLAY-DOMAIN-AND-NESTED-ATTACHMENT` |
| BH044-2 | BH044 免疫体样本 | 持续：受此结附的角色获得+1防御力，且不能成为【死】卡牌或能力的目标。 | ✅ 已核查 | BH044_mianyitiyangben.cs | `BhThirdBatchTests` | 正式结附显示防御增减，双方实际死领域牌和能力都无法指定该角色。 `SCN-BH044-GRAVEYARD-PLAY-DOMAIN-AND-NESTED-ATTACHMENT` |
| BH044-3 | BH044 免疫体样本 | 持续：受此结附的附属获得［黑眼］。 | ✅ 已核查 | BH044_mianyitiyangben.cs | `BhThirdBatchTests` | 真实嵌套结附使原宿主获得黑眼及调查，宿主离场后两者均落墓。 `SCN-BH044-GRAVEYARD-PLAY-DOMAIN-AND-NESTED-ATTACHMENT` |
| BH045-1 | BH045 走私船 | 【隐秘】撤回 结附于目标地区 | ✅ 已核查 | BH045_zousichuan.cs | `BhFirstBatchTests` | 2026-12-06 B0B1 首批接入 ｜ 真实打出结附地区，分别观察有标志赢区回手和撤除标志后置底。本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BH045-2 | BH045 走私船 | 进场触发：进行一次隐秘对抗。本次隐秘对抗中你所展示的牌获得+2。 | ✅ 已核查 | BH045_zousichuan.cs | `BhFirstBatchTests` | 2026-12-06 B0B1 首批接入 ｜ 真实进场对抗，恰 +2 的正反对照。本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BH045-3 | BH045 走私船 | 触发：当你赢得一次隐秘对抗时，将你墓地中的目标角色或附属牌置于你的手上。 | ✅ 已核查 | BH045_zousichuan.cs | `BhFirstBatchTests` | 2026-12-06 B0B1 首批接入 ｜ 本方墓地实选回手，排除事务、敌墓和敌方获胜。本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BH046-1 | BH046 思绪水母 | [前缀] 灵体 | ✅ 已核查 | BH046_sixushuimu.cs | `MysticGambitBatchTests` | 实卡正面在场灵体。`codex-bq-new-cards` |
| BH046-2 | BH046 思绪水母 | 现身触发：将你的牌库顶牌封印在思绪水母上。 | ✅ 已核查 | BH046_sixushuimu.cs | `MysticGambitBatchTests` | 实际现身后取本方牌库顶封于自己，结算前离场换版不封。`codex-bq-new-cards` |
| BH046-3 | BH046 思绪水母 | 神秘学博弈2。（手牌 | ✅ 已核查 | BH046_sixushuimu.cs | `MysticGambitBatchTests` | 同一手牌能力。支付两费并标准弃置自身，双席选择展示，结算不另加二。 `codex-bq-new-cards` |
| BH046-4 | BH046 思绪水母 | 行动2，从你手中弃掉此牌：进行一次隐秘对抗。） | ✅ 已核查 | BH046_sixushuimu.cs | `MysticGambitBatchTests` | 同一手牌能力。支付两费并标准弃置自身，双席选择展示，结算不另加二。 `codex-bq-new-cards` |
| BH047-1 | BH047 失眠症患者互助组 | ➖ 隐秘：+1 | ➖ 非效果 | BH047_shimianzhenghuanzhehuzhuzu.cs | — | — |
| BH047-2 | BH047 失眠症患者互助组 | [前缀] 公开 | ✅ 已核查 | BH047_shimianzhenghuanzhehuzhuzu.cs | `BhFirstBatchTests` | 2026-12-06 B0B1 首批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BH047-3 | BH047 失眠症患者互助组 | [前缀] 非资产 | ✅ 已核查 | BH047_shimianzhenghuanzhehuzhuzu.cs | `BhFirstBatchTests` | 2026-12-06 B0B1 首批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BH047-4 | BH047 失眠症患者互助组 | 持续：你所打出或付费翻面的【梦境行者】牌，其所需费用减少1。 | ✅ 已核查 | BH047_shimianzhenghuanzhehuzhuzu.cs | `BhThirdBatchTests` | 实际验证打出和付费现身的费用，各减少一点。 `SCN-BH047-REAL-DREAMWALKER-PLAY-AND-REVEAL-DISCOUNT` |
| BH048-1 | BH048 桑狄亚姆吞忆怪 | 【暴露】非资产 灵体 | ✅ 已核查 | BH048_sangdiyamutunyiguai.cs | `BhThirdBatchTests` | 暴露标志只修饰非资产。实际建立资产被拦截，真实现身仍具灵体。`bh-bq-draw-verify-20261208c` |
| BH048-2 | BH048 桑狄亚姆吞忆怪 | 现身触发：本回合中，当有玩家下一次将在非抓牌步骤抓牌时，略过该次抓牌。 | ✅ 已核查 | BH048_sangdiyamutunyiguai.cs | `BhThirdBatchTests` | R10 顺位。多张同次消费，整批抓牌略过，抓牌步骤或非抓取牌时继续保留。 `bh-bq-draw-reset-20261208b` |
| BH049-1 | BH049 迷途老者 | [前缀] 非资产 | ✅ 已核查 | BH049_mitulaozhe.cs | `BhThirdBatchTests` | 实卡建立资产门禁拒绝非资产。 `bh049-distribution-20261208` |
| BH049-2 | BH049 迷途老者 | 死亡触发：展示你牌库顶的三张牌，将其中一张置于你的手中，另一张封印在目标角色上，将余下一张置于你的墓地。 | ✅ 已核查 | BH049_mitulaozhe.cs | `BhThirdBatchTests` | R60。真实死亡后双席展示，按手牌、封印、墓地顺序分配 0–3 张。目标离场整段失效，手牌置入不触发抓牌。 `bh049-distribution-20261208` |
| BH050-1 | BH050 摩登女郎 | 进场触发：展示你的牌库顶牌，你可以将该牌封印在目标角色、附属或本方秘社上。 | ✅ 已核查 | BH050_modengnvlang.cs | `BhThirdBatchTests` | 真实角色进场选目标，双席依次确认公开展示。接受封印同一张，放弃留顶，空库不开窗。`bh049-distribution-20261208` |
| BH050-2 | BH050 摩登女郎 | 持续：每有一张卡牌封印在其上，摩登女郎获得一个额外的［黑眼］。 | ✅ 已核查 | BH050_modengnvlang.cs | `BhThirdBatchTests` | 实际封印多张并移除，黑眼按其上封印数增减。 `SCN-BH050-LIVE-BLACK-EYE-PER-SEAL` |
| BH051-1 | BH051 原初烈焰赠礼 | 行动：进行一次隐秘对抗。本次隐秘对抗中你所展示的【星】牌获得+3。自你牌库顶的七张牌中寻找一张牌，将该牌封印在目标角色、附属或本方秘社上，将其余牌以随机顺序置于你的牌库底。若你赢得本次隐秘对抗，则改为寻找两张牌。 | ✅ 已核查 | BH051_yuanchulieyanzengli.cs | `BhThirdBatchTests` | 实卡当次星牌加值，胜负决定同一目标封一或二张，仅范围内余牌随机置底。入栈目标失效时整段跳过。 `bh-duel-core-fixed-20261208` |
| BH052-1 | BH052 头狼灰霜 | 【隐秘】机动 不能被装备结附 | ✅ 已核查 | BH052_toulanghuishuang.cs | `BhFirstBatchTests` | 本方秘社隐秘的增减驱动真实机动触发候选，打出目标门禁拒绝装备且允许非装备附属。 `four-pack-dec08-already-wired-review-2` |
| BH052-2 | BH052 头狼灰霜 | 现身触发：在本地区生成两个野狼指示物角色。 | ✅ 已核查 | BH052_toulanghuishuang.cs | `BhFirstBatchTests` | 2026-12-06 B0B1 首批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BH052-3 | BH052 头狼灰霜 | 持续：本地区每有一个其他本方狼角色，头狼灰霜获得额外的［黑眼］和+1防御力。 | ✅ 已核查 | BH052_toulanghuishuang.cs | `BhFirstBatchTests` | 2026-12-06 B0B1 首批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BH053-1 | BH053 晨光熹微 | 晨光熹微不能被响应。 | ✅ 已核查 | BH053_chenguangxiwei.cs | `BhThirdBatchTests` | 真实事务打出后，对手的响应被权威拦截。 `SCN-BH053-REAL-UNRESPONDABLE-PLAY-AND-REVEAL-BLOCK` |
| BH053-2 | BH053 晨光熹微 | 快速行动：横置所有暗藏者。本回合中，所有暗藏者不能现身。 | ✅ 已核查 | BH053_chenguangxiwei.cs | `BhThirdBatchTests` | 真实快速打出结算横置双方各区暗藏者，回合内禁止现身，效果到期允许实际现身。 `SCN-BH053-REAL-UNRESPONDABLE-PLAY-AND-REVEAL-BLOCK` |
| BH054-1 | BH054 阿黛尔的救赎 | [前缀] 结附于目标本方角色 | ✅ 已核查 | BH054_adaierdejiushu.cs | `BhThirdBatchTests` | 实际打出结附目标本方角色。 `bh054-stack-target-flicker-dec08` |
| BH054-2 | BH054 阿黛尔的救赎 | 强制触发：当受此结附的角色成为敌方卡牌或能力的目标时，令其闪烁。 快速手牌 | ✅ 已核查 | BH054_adaierdejiushu.cs | `BhThirdBatchTests` | 敌方卡或能力以宿主为目标时强制闪烁。排除友方、非目标范围及旧对象，原位置和横置规则实测。 `bh054-stack-target-flicker-dec08` |
| BH054-3 | BH054 阿黛尔的救赎 | 行动2，从你手中弃掉阿黛尔的救赎：若本方秘社上有【隐秘】，令目标本方角色闪烁。 | ✅ 已核查 | BH054_adaierdejiushu.cs | `BhThirdBatchTests` | 真手牌快速发动支付二费并弃本卡，按结算时本方隐秘判断是否闪烁。 `bh054-stack-target-flicker-dec08` |
| BH055-1 | BH055 名利场 | [前缀] 结附于本方秘社 | ✅ 已核查 | BH055_minglichang.cs | `BhFourthBatchTests` | 目标规则仅允许本方秘社，结附后实际触发财富效果。`bh-followup-verify-20261208` |
| BH055-2 | BH055 名利场 | 触发：当你因声望或威名能力在一个地区上放置本方势力标志时，将你牌库顶的一张牌正面横置置入你的资产区作为一个资产。 | ✅ 已核查 | BH055_minglichang.cs | `BhFourthBatchTests` | 威名和声望分别实际触发，把牌库顶正面横置入本方资产，验证其他标志来源、敌方及空牌库。`bh-followup-verify-20261208` |
| BH056-1 | BH056 纠缠结构 | [前缀] 结附于本方秘社 | ✅ 已核查 | BH056_jiuchanjiegou.cs | `BhThirdBatchTests` | 实卡结附本方秘社。 `SCN-BH056-END-STEP-COUNTDOWN-AND-REVEALED-FACILITY` |
| BH056-2 | BH056 纠缠结构 | [前缀] 非资产 | ✅ 已核查 | BH056_jiuchanjiegou.cs | `BhThirdBatchTests` | 生产建立资产入口拒绝本卡。 `SCN-BH056-END-STEP-COUNTDOWN-AND-REVEALED-FACILITY` |
| BH056-3 | BH056 纠缠结构 | 时间标志2 | ✅ 已核查 | BH056_jiuchanjiegou.cs | `BhThirdBatchTests` | 实际进场先有两枚时间标志，再在各结束步骤消耗。 `SCN-BH056-END-STEP-COUNTDOWN-AND-REVEALED-FACILITY` |
| BH056-4 | BH056 纠缠结构 | 结束步骤强制触发：从纠缠结构上移除一个时间标志。若你无法如此做，则从你的牌库顶展示牌，直到展示出一张设施附属牌，将该牌放置进场并结附于合法目标，将其余展示的牌以随机顺序置于你的牌库底，然后在纠缠结构上放置两个时间标志。 | ✅ 已核查 | BH056_jiuchanjiegou.cs | `BhThirdBatchTests` | 实际公开顶牌到设施为止，验证真实结附、其余回底、重添时间标志和无候选或回包失效分支。 `SCN-BH056-END-STEP-COUNTDOWN-AND-REVEALED-FACILITY` |
| BH057-1 | BH057 远古宿敌 | [前缀] 结附于本方秘社 | ✅ 已核查 | BH057_yuangusudi.cs | `BhThirdBatchTests` | 真实打出只接受本方秘社。 `SCN-BH057-BOTH-CHOOSE-CATEGORIES-ENTER-OPPONENT-PAYS` |
| BH057-2 | BH057 远古宿敌 | 进场触发：双方玩家各选择一个角色类别。 | ✅ 已核查 | BH057_yuangusudi.cs | `BhThirdBatchTests` | 实际进场双方分别作选，保留两席实际选择。 `SCN-BH057-BOTH-CHOOSE-CATEGORIES-ENTER-OPPONENT-PAYS` |
| BH057-3 | BH057 远古宿敌 | 强制触发：每当一个所选类别的角色进场时，其操控者的敌方玩家可以支付1，然后抓一张牌。 | ✅ 已核查 | BH057_yuangusudi.cs | `BhThirdBatchTests` | 双命中时只有一次触发，角色操控者的对手选择实付或放弃，支付后才抓牌。 `SCN-BH057-BOTH-CHOOSE-CATEGORIES-ENTER-OPPONENT-PAYS` |
| BH058-1 | BH058 荒郊加油站 | ➖ 1分值 | ➖ 非效果 | BH058_huangjiaojiayouzhan.cs | — | — |
| BH058-2 | BH058 荒郊加油站 | 进场触发：你可以将目标本方暗藏者移动至本地区。 | ✅ 已核查 | BH058_huangjiaojiayouzhan.cs | `BhThirdBatchTests` | 真实网络打出增设末位任务区。其进场可选本方暗藏者原样移动，覆盖拒绝与敌方／正面排除。赢取按三势力得一分并销槽。 `SCN-BH058-PLAY-TASK-AREA-MOVE-COVERT-AND-WIN` |
| BH059-1 | BH059 佩德罗的藏身处 | ➖ 修格斯秘社限定 | ✅ 已核查 | BH059_peideluodecangshenchu.cs | `BqCoreAreaTests` | 权威构筑只认修格斯秘社的实际身份，拒绝同组织的其他秘社。 `codex-bq-bh-ms-core-production-v4` |
| BH059-2 | BH059 佩德罗的藏身处 | [前缀] 非资产 | ✅ 已核查 | BH059_peideluodecangshenchu.cs | `BqCoreAreaTests` | 真实手牌走权威建立资产入口被拒绝，动作次数保留，可继续正常打出任务。 `codex-bq043-tk010-core-chain-v5` |
| BH059-3 | BH059 佩德罗的藏身处 | 进场触发：将你的核心角色从本方核心区放置进场并置于本地区。 | ✅ 已核查 | BH059_peideluodecangshenchu.cs | `BqCoreAreaTests` | 任务实际进场后从核心区直接置入核心角色，保留休整且不收普通重打的附加费用。 `codex-bq-bh-ms-core-production-v4` |
| BH059-4 | BH059 佩德罗的藏身处 | 赢取触发：你获得2【名誉点】，抓一张牌。你可以将本方核心角色从核心区置于你的手上。 | ✅ 已核查 | BH059_peideluodecangshenchu.cs | `BqCoreAreaTests` | 实际赢取任务后得两名誉并抓一张，再分别验证接受与放弃把区内核心置入手中。 `codex-bq-bh-ms-core-production-v4` |
| ZHBH005-1 | ZHBH005 计划：虚拟导师 | 智谋 可推进 | ✅ 已核查 | BH005_jihuaxunidaoshi.cs | `BhThirdBatchTests` | 转变后可实际推进。参与并赢得真实调查对抗，智谋入栈后放本方势力。 `SCN-BH005-SECRET-ADVANCE-TRANSFORM-ENTER-DRAW` |
| ZHBH005-2 | ZHBH005 计划：虚拟导师 | 持续：计划：虚拟导师上每有一个推进标志，就获得额外的［白眼］。 | ✅ 已核查 | BH005_jihuaxunidaoshi.cs | `BhThirdBatchTests` | 转变后依次使用真推进入口，分别核对零、一、二枚推进和白眼读数。 `SCN-BH005-SECRET-ADVANCE-TRANSFORM-ENTER-DRAW` |
