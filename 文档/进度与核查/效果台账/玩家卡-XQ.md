# 玩家卡效果台账 · XQ 包

> **一行 = 一条效果**。「状态」列是唯一真相源，门禁测试 `EffectLedgerAuditTests` 会读它交叉校验。
> 本文件由 `python 工具/生成效果台账.py --write --pkg=XQ` 生成；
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

- 卡：**52** 张，效果条目：**100** 条
- ➖ 非效果 8 ｜ ⬜ 未开始 0 ｜ 🟡 已接线 0 ｜ ✅ 已核查 92 ｜ ⛔ 阻塞 0
- 待拆分可疑切分：**0** 条（备注列带 `⚠待拆分`，人工修文字即可）

| # | 卡号 卡名 | 效果（卡面原文） | 状态 | 实现位置 | 单测 | 备注 |
|---|---|---|---|---|---|---|
| XQ001-1 | XQ001 联会禁音使 | 持续：只要联会禁音使未横置，所有本地区的角色不能发动触发能力和行动能力。 | ✅ 已核查 | XQ001_lianhuijinyinshi.cs | `XQCardBatchJTests.TestXQ001_封锁同地区角色且横置即解除`<br>`XqAdmissionCoverageTests.TestXQ001_角色附属行动及合成触发同受地区封锁`<br>`XQCardBatchJTests.TestXQ016_同地区未横置的禁音使封掉本方进场触发` | A1。未横置时封本地区双方正面角色的行动及触发，含具角色资格的附属与授予袭击。横置解除，纯附属不受限。 |
| XQ002-1 | XQ002 轮回秘仪 | 行动：将轮回秘仪和目标玩家墓地中的所有牌洗入其拥有者的牌库。遏制1。 | ✅ 已核查 | XQ002_lunhuimiyi.cs | `XQCardBatchFTests.TestXQ002_洗回牌库且自身不进墓地`<br>`XQCardBatchFTests.TestXQ002_目标玩家选自己时洗自己的墓地`<br>`XQLCPlayPathTests.TestE3_XQ002HonorsChosenPlayer` | A2。指定自己或对手，墓地与事务本身按拥有者洗回。遏制始终移除发动者对手的势力。 |
| XQ003-1 | XQ003 力场束缚 | 快速行动：横置目标角色。 | ✅ 已核查 | XQ003_lichangshufu.cs | `XQCardTests.TestXQ003_打出后横置目标角色` | 快速打出时指定一个角色，结算横置该角色。 |
| XQ004-1 | XQ004 抹除现实 | 快速行动：终止目标堆叠中的卡牌。（正面打出或翻面的牌都进入堆叠。将被终止的卡牌置于其拥有者的墓地且不生效。） | ✅ 已核查 | XQ004_mochuxianshi.cs | `XQ004StackTargetTests.TestXQ004_真实打出终止堆叠卡`<br>`XQCardBatchMTests.TestXQ004_终止后卡进拥有者墓地`<br>`XQCardBatchMTests.TestXQ004_不广播死亡只做区域移动` | 终止堆叠卡并移至拥有者墓地，既不执行原卡也不广播死亡。 |
| XQ004-2 | XQ004 抹除现实 | [FAQ] FAQ： ◆抹除现实不可选择因能力置入场上的卡牌（如白骨仆人、 癫狂的先知、 温迪戈、 盛夏王庭传令官）。 | ➖ 非效果 | XQ004_mochuxianshi.cs | `XQCardBatchMTests.TestXQ004_效果型条目不受影响`<br>`XQ004StackTargetTests.TestXQ004_投影含堆叠卡` | 解释堆叠卡目标范围。效果条目及由效果直接进场的牌不在该候选内。 |
| XQ005-1 | XQ005 天火的捷列娃 | [前缀] 领袖 | ✅ 已核查 | XQ005_tianhuodejieliewa.cs | `XqAdmissionCoverageTests.TestXQ_卡面词条逐卡查询压制及恢复` | 领袖读当前关键词，压制及恢复逐项查验。 |
| XQ005-2 | XQ005 天火的捷列娃 | 触发：当天火的捷列娃或另一个本方法师角色进场时，横置目标角色。该能力每回合只能发动一次。 | ✅ 已核查 | XQ005_tianhuodejieliewa.cs | `XQCardTests.TestXQ005_自身进场也触发`<br>`XQCardTests.TestXQ005_只认本方法师`<br>`XQCardTests.TestXQ005_每回合只能发动一次` | 自身或另一位本方法师进场可选角色横置。成功发动消耗回合次数，放弃不耗次。 |
| XQ006-1 | XQ006 入梦的费南迪尔 | [前缀] 领袖 灵体 | ✅ 已核查 | XQ006_rumengdefeinandier.cs | `XqAdmissionCoverageTests.TestXQ_卡面词条逐卡查询压制及恢复`<br>`XQCardBatchKTests.TestXQ006_战斗伤害只受灵体条件影响` | 领袖与灵体分别验证，灵体的战斗伤害判定独立于持续防止。 |
| XQ006-2 | XQ006 入梦的费南迪尔 | 持续：防止入梦的费南迪尔将受到的所有非战斗伤害。 | ✅ 已核查 | XQ006_rumengdefeinandier.cs | `XQCardBatchKTests.TestXQ006_非战斗伤害被防止`<br>`XQCardBatchKTests.TestXQ006_战斗伤害只受灵体条件影响`<br>`XQCardBatchKTests.TestXQ006_创伤不被防止` | A3。持续防止非战斗伤害，无触发窗。战斗另按灵体处理，创伤不在防止范围。 |
| XQ006-3 | XQ006 入梦的费南迪尔 | 进场触发：将目标位于相同地区且已横置的角色封印在本方秘社上。 | ✅ 已核查 | XQ006_rumengdefeinandier.cs | `XQCardBatchKTests.TestXQ006_结构_非战斗伤害防止与封印本方秘社`<br>`XQCardBatchKTests.TestXQ006_封印到本方秘社` | 进场选择本地区已横置的角色，结算封印在本方秘社。 |
| XQ007-1 | XQ007 圣水 | [前缀] 结附于目标本方角色 | ✅ 已核查 | XQ007_shengshui.cs | `SCN-XQ007-LEDGER-HOST`<br>`XQCardBatchC2Tests.TestXQ007_牺牲后本地区魔法领域角色印刷防御成为1` | 只接受本方角色作为宿主，排除敌方角色与秘社。 |
| XQ007-2 | XQ007 圣水 | 快速行动，牺牲圣水：所有位于本地区，且具有魔法领域图标的角色，其印刷防御力成为1直到回合结束。 | ✅ 已核查 | XQ007_shengshui.cs | `XQCardBatchC2Tests.TestXQ007_牺牲后本地区魔法领域角色印刷防御成为1`<br>`XQLCBarrierMassTests.TestE1_RealCardXQ007HitsBarrierCharacter`<br>`XQPrimitiveTests.TestGainPrintDefense_回合结束还原` | 牺牲后仍按原地区筛选魔法领域角色，群体效果可及屏障。印刷防御成为一，回合末恢复。 |
| XQ007-3 | XQ007 圣水 | [FAQ] FAQ： ◆圣水的快速行动能力生效回合中，角色防御力可以被其他改变防御力的能力影响（如阿瓦隆隐士、 阿瓦隆岛的迷雾）。 | ➖ 非效果 | XQ007_shengshui.cs | `XQPrimitiveTests.TestGainPrintDefense_成为后仍可被加减`<br>`XQCardBatchC2Tests.TestXQ007_牺牲后本地区魔法领域角色印刷防御成为1` | 仅改变印刷防御，其他加减仍叠加。共用防御计算用例另列。 |
| XQ008-1 | XQ008 银弹爆头 | 只能在行动阶段打出 | ✅ 已核查 | XQ008_yindanbaotou.cs | `SCN-XQ008-LEDGER-PHASE`<br>`XQCardBatchBTests.TestXQ008_结构_非人类与可选放标志` | 同一合法目标在抓牌阶段被拒且不扣费，在行动阶段快速打出并结算。 |
| XQ008-2 | XQ008 银弹爆头 | 快速行动：消灭目标非人类角色。若因此效果消灭的角色是吸血鬼，则你可以在其所在地区上放置一个本方势力标志。 | ✅ 已核查 | XQ008_yindanbaotou.cs | `XQCardBatchBTests.TestXQ008_人类角色不是合法目标`<br>`XQCardBatchBTests.TestXQ008_消灭吸血鬼后在死亡地放标志`<br>`XQCardBatchBTests.TestXQ008_放弃可选动作则不放标志`<br>`XQCardBatchBTests.TestXQ008_消灭非吸血鬼不放标志`<br>`XQ008ShotTests.TestC4_入栈后被改写为人类_结算必须判不合法` | 非人类资格在结算时复核。消灭吸血鬼才可选在其死亡地放本方势力标志。 |
| XQ009-1 | XQ009 临时征召 | 快速行动：将目标本方暗藏者翻面，且不需要支付其费用。在回合结束时，若因此效果进场的角色仍然在场，将其潜伏。 | ✅ 已核查 | XQ009_linshizhengzhao.cs | `XQ009TurnEndLatentOrderTests.TestXQ009_真实打出后锁现身版本_未变版应潜伏`<br>`XQ009TurnEndLatentOrderTests.TestXQ009_潜伏兑现必须在结束步骤而非移交先手`<br>`XQCardBatchLTests.TestXQ009_离场后回合结束不潜伏` | 本方暗藏者免费翻面，结束步骤只令仍在场的同一版本潜伏。 |
| XQ009-2 | XQ009 临时征召 | [FAQ] FAQ： ◆临时征召的翻面无需满足忠诚度要求。 ◆因临时征召翻面进场的角色被闪烁后，回合结束时，该角色不会因临时征召的能力被翻面为暗藏者。 | ➖ 非效果 | XQ009_linshizhengzhao.cs | `XQ009TurnEndLatentOrderTests.TestXQ009_真实打出后再翻面_延时不得潜伏`<br>`XQ009TurnEndLatentOrderTests.TestXQ009_登记后版本号变化_回合结束不得潜伏` | 免费翻面不走忠诚度支付。测试覆盖换版后不再潜伏。 |
| XQ010-1 | XQ010 邪物克星 | [前缀] 撤回 手牌 | ✅ 已核查 | XQ010_xiewukexing.cs | `XqAdmissionCoverageTests.TestXQ_撤回逐卡在地区赢取时兑现并尊重压制`<br>`XqAdmissionCoverageTests.TestXQ_卡面词条逐卡查询压制及恢复` | 撤回在地区赢取时按当前状态回手。末尾「手牌」限定下一行。 |
| XQ010-2 | XQ010 邪物克星 | 触发：当对手的卡牌或能力令你弃掉邪物克星时，你可以将其放置进场，且置于地区一。 | ✅ 已核查 | XQ010_xiewukexing.cs | `XQCardBatchJTests.TestXQ010_暗夜密谋弃两张逐张触发且旁观只有一次`<br>`XQCardBatchJTests.TestXQ010_自己弃牌不触发`<br>`BtSourceLockReproTests.TestXQ010_弃牌触发后被移出墓地不再进场` | A4。按弃前身份逐张识别对方导致的弃牌，落墓后同一版本可进地区一。自弃不触发，旁观者不重复。 |
| XQ011-1 | XQ011 伊丽莎白，“知更鸟” | [前缀] 撤回 杀伤1 | ✅ 已核查 | XQ011_yilishabaizhigengniao.cs | `Xq011KeywordTimingTests.TestXQ011_赢取地区时撤回兑现回手`<br>`Xq011KeywordTimingTests.TestXQ011_撤回被压制时不兑现`<br>`Xq011KeywordTimingTests.TestXQ011_杀伤1参与战斗时增加可分配伤害`<br>`Xq011KeywordTimingTests.TestXQ011_未参与战斗时不加伤害` | 撤回处理地区赢取，杀伤一只在参战时增加伤害。 |
| XQ011-2 | XQ011 伊丽莎白，“知更鸟” | 触发：当伊丽莎白，“知更鸟”进入一个地区时，你可以将其横置，若你如此做，消灭位于本地区，且防御力大于或等于3的目标角色。 | ✅ 已核查 | XQ011_yilishabaizhigengniao.cs | `XQCardTests.TestXQ011_进入地区横置自身并消灭高防御角色`<br>`XQCardTests.TestXQ011_防御力门槛读当前值`<br>`XQCardTests.TestXQ011_当前防御达三时自身进入候选`<br>`RuleManagementScenarioGapTests.TestXQ011_已横置仍消灭高防御目标`<br>`RuleManagementScenarioGapTests.TestXQ011_来源变版后不作用于新身份` | 进入地区时按当前防御至少三选同区角色，可选自身。已横置可继续，来源换版失效。 |
| XQ012-1 | XQ012 暴躁血仆 | 死亡触发：目标玩家弃一张手牌。 | ✅ 已核查 | XQ012_baozaoxuepu.cs | `XQCardBatchETests.TestXQ012_自己死亡时目标玩家弃一张手牌`<br>`XQCardBatchETests.TestXQ012_别的卡死亡不触发` | 仅自身死亡触发，指定玩家弃一张。旁观其他死亡不触发。 |
| XQ013-1 | XQ013 焚血之道 | [前缀] 结附于本方秘社 你只能操控至多一个道途。 | ✅ 已核查 | XQ013_fenxuezhidao.cs | `SCN-XQ013-LEDGER-HOST`<br>`XqAdmissionCoverageTests.TestXQ013_真实道途超限由控制者选择牺牲` | 只附本方秘社。道途超限时控制者选择牺牲对象。 |
| XQ013-2 | XQ013 焚血之道 | 持续：所有本方吸血鬼角色，其能力框内的［黑眼］［黑星］和［白眼］［白星］能力图标都替换成［黑刀］。 | ✅ 已核查 | XQ013_fenxuezhidao.cs | `XqAdmissionCoverageTests.TestXQ013_四种图标逐项改写且离场恢复`<br>`XQCardBatchC2Tests.TestXQ013_本方吸血鬼图标被改写成黑刀` | 本方吸血鬼角色黑白眼、黑白星各改为黑刀，来源离场恢复。 |
| XQ014-1 | XQ014 鲜血 | [前缀] 结附于目标吸血鬼角色 | ✅ 已核查 | XQ014_xianxue.cs | `SCN-XQ014-LEDGER-HOST`<br>`XQCardBatchC1Tests.TestXQ014_非吸血鬼不是合法目标` | 宿主必须是吸血鬼角色，可选对方，排除人类与秘社。 |
| XQ014-2 | XQ014 鲜血 | 持续：受此结附的角色获得+1防御力和［黑刀］。 | ✅ 已核查 | XQ014_xianxue.cs | `XQCardBatchC1Tests.TestXQ014_结附后宿主获得防御与黑刀` | 结附成功只给宿主加一防御和一枚黑刀。 |
| XQ015-1 | XQ015 爱弗罗德庄园 | [前缀] 结附于本方秘社 | ✅ 已核查 | XQ015_aifuluodezhuangyuan.cs | `SCN-XQ015-LEDGER-HOST` | 仅本方秘社可作宿主，拒绝敌方秘社和角色。 |
| XQ015-2 | XQ015 爱弗罗德庄园 | 持续：所有你所拥有的人类角色牌，其人类类别改为吸血鬼类别。所有你所拥有的非人类且非吸血鬼角色牌，额外具有奴仆类别。（“拥有”是指所有在游戏开始时位于你牌库中的牌） | ✅ 已核查 | XQ015_aifuluodezhuangyuan.cs | `XQCardBatchMTests.TestXQ015_牌库里的人类角色牌成为吸血鬼`<br>`XQCardBatchMTests.TestXQ015_对手拥有的牌不受影响`<br>`XqAdmissionCoverageTests.TestXQ015_非人类分支角色限定与离场恢复` | 按拥有者跨区域改角色类别。人类改吸血鬼，非人类且非吸血鬼增奴仆，离场恢复。 |
| XQ015-3 | XQ015 爱弗罗德庄园 | [FAQ] FAQ： ◆在爱弗洛德庄园成功结附进场后，寻找吸血鬼角色牌（如血族长老、 家族传承）的能力可直接选择牌库中的人类角色牌。 | ➖ 非效果 | XQ015_aifuluodezhuangyuan.cs | `XQCardBatchMTests.TestXQ015_牌库里的人类角色牌成为吸血鬼`<br>`XQ015SnapshotSubCategoryTests.TestXQ015_投影必须下发被改写掉的类别`<br>`SCN-XQ015-LEDGER-ELDER`<br>`SCN-XQ015-LEDGER-LEGACY` | 血族长老查顶六张，家族传承查整库。对照结附前、本方与对方庄园的真实检索候选，按拥有者改写，选中后暗藏进场。 |
| XQ016-1 | XQ016 法务部律师团 | [前缀] 公开 | ✅ 已核查 | XQ016_fawubulvshituan.cs | `XqAdmissionCoverageTests.TestXQ_公开逐卡阻止秘密派遣且普通角色不误拦` | 公开限制秘密派遣，拒绝时不扣费。 |
| XQ016-2 | XQ016 法务部律师团 | 进场触发：将另一个目标本方角色翻面为暗藏者。 | ✅ 已核查 | XQ016_fawubulvshituan.cs | `XQCardBatchH1Tests.TestXQ016_只翻面被选中的本方角色`<br>`XQCardBatchH1Tests.TestXQ016_没有其他本方角色时不翻任何人`<br>`XQCardBatchJTests.TestXQ016_禁音使横置后进场触发正常收集` | 仅翻面另一个本方角色。无其他目标不翻，地区触发封锁解除后可收集。 |
| XQ017-1 | XQ017 祭品 | 死亡触发：抓一张牌，然后弃一张手牌。 | ✅ 已核查 | XQ017_jipin.cs | `XQCardBatchETests.TestXQ017_自己死亡时抓一张弃一张`<br>`RuleManagementScenarioGapTests.TestXQ017_抓牌未发生则不弃牌` | 自身死亡先抓一张再弃一张。未抓成跳过弃牌。 |
| XQ018-1 | XQ018 计时人 | 现身触发：在目标角色或附属上放置或移除一个时间标志。 | ✅ 已核查 | XQ018_jishiren.cs | `XQCardBatchITests.TestXQ018_结构_现身时放置或移除时间标志`<br>`XQCardBatchITests.TestXQ018_现身默认放置一个时间标志`<br>`XQCardBatchITests.TestXQ018_选移除模式时减少一个时间标志` | 现身触发锁定角色或附属，按所选模式加减一枚时间标志。 |
| XQ019-1 | XQ019 熵力化身 | [前缀] 灵体 杀伤3 熵力化身不能正面打出或付费现身。 手牌 | ✅ 已核查 | XQ019_shanglihuashen.cs | `XqAdmissionCoverageTests.TestXQ_卡面词条逐卡查询压制及恢复`<br>`XqAdmissionCoverageTests.TestXQ019_杀伤三按参战状态进入真实伤害窗口`<br>`XqAdmissionCoverageTests.TestXQ019与035_正面打出与付费现身均拒绝` | 灵体与杀伤三分别核对，禁止正面打出及付费现身。末尾「手牌」限定下一行。 |
| XQ019-2 | XQ019 熵力化身 | 行动0：将熵力化身从你的手中放置进场，且置于地区一。你只能在场上有四个或更多时间标志时发动此能力。 | ✅ 已核查 | XQ019_shanglihuashen.cs | `XQCardBatchJTests.TestXQ019_响应降至三枚仍进场但换手牌身份失效`<br>`XQCardBatchJTests.TestXQ019_场上四个时间标志时从手牌进地区一`<br>`XQCardBatchJTests.TestXQ019_标志不足三个时不能发动且秘社标志算数` | A5。零费手牌行动只在宣告检查场上至少四枚时间标志，含秘社。响应降至三仍进地区一，来源换版失效。 |
| XQ020-1 | XQ020 灵魂通道 | 行动：将目标角色或附属上的所有指示物标志，移动到另一个由相同玩家操控的目标角色或附属上。 | ✅ 已核查 | XQ020_linghuntongdao.cs | `XQCardBatchLTests.TestXQ020_结构_双卡槽与整组标志移动`<br>`XQCardBatchLTests.TestXQ020_整组标志搬到另一张卡`<br>`XQCardBatchLTests.TestXQ020_目的槽只收同一控制者的卡` | 两目标均为角色或附属，须不同且受同一玩家操控。整组移动所有指示物，目的地同类合并。 |
| XQ021-1 | XQ021 臣服于命运 | 额外费用：牺牲一个角色。 | ✅ 已核查 | XQ021_chenfuyumingyun.cs | `RuleManagementScenarioGapTests.TestXQ021_无可牺牲角色时不得打出`<br>`RuleManagementSettlementTests.TestXQ021_牺牲对象不合法时整次打出不成立且不支付`<br>`XQCardBatchMTests.TestXQ021_目标就是被牺牲的那张仍入堆叠且结算无效果` | 预检本方角色并在打出时牺牲。选中目标本身可付代价，随后的目标失效不回滚。 |
| XQ021-2 | XQ021 臣服于命运 | 快速行动：选择目标具有指示物标志的角色、附属或暗藏者，在其上放置一个相同类别的指示物标志。 | ✅ 已核查 | XQ021_chenfuyumingyun.cs | `XQCardBatchMTests.TestXQ021_目标须带任意指示物`<br>`XQCardBatchMTests.TestXQ021_多种指示物时按选择窗复制`<br>`XQCardBatchMTests.TestXQ021_只有一种指示物不弹窗`<br>`XQCardBatchMTests.TestXQ021_挂起选择回包后仅所选标志加一`<br>`XQCardBatchMTests.TestXQ021_取消或目标变版正确收尾` | 指定已有指示物的角色、附属或暗藏者。多类时选择一类加一，单类免窗，换版不复制。 |
| XQ022-1 | XQ022 州议员贝伦·希恩斯 | [前缀] 公开 | ✅ 已核查 | XQ022_zhouyiyuanbeilunxiensi.cs | `XqAdmissionCoverageTests.TestXQ_公开逐卡阻止秘密派遣且普通角色不误拦` | 公开阻止秘密派遣，普通角色对照可派遣。 |
| XQ022-2 | XQ022 州议员贝伦·希恩斯 | 持续：只要州议员贝伦·希恩斯未横置，双方玩家就不能打出事务牌。 | ✅ 已核查 | XQ022_zhouyiyuanbeilunxiensi.cs | `XQCardBatchKTests.TestXQ022_未横置封锁事务牌横置后解封`<br>`XQCardBatchKTests.TestXQ022_未横置时双方角色牌正常打出`<br>`XQCardBatchKTests.TestXQ022_事务封锁随横置重置离场更新` | 未横置时双方事务均被封锁，角色照常打出。横置、重置及离场更新。 |
| XQ022-3 | XQ022 州议员贝伦·希恩斯 | 快速行动2：横置或重置州议员贝伦·希恩斯。双方玩家都能够发动此能力。 | ✅ 已核查 | XQ022_zhouyiyuanbeilunxiensi.cs | `ActivationRequesterChainTests.TestXQ022_优先权座位自己发起_模式窗发给本人且由本人付费`<br>`XQCardBatchKTests.TestXQ022_对手也能发动且由发动者付费`<br>`XQCardBatchKTests.TestXQ022_控制者发动仍由控制者付费`<br>`XQCardBatchKTests.TestXQ022_激活前须由发动者选定模式并记录进条目`<br>`XQCardBatchKTests.TestXQ022_选横置模式结算后真的横置`<br>`XQCardBatchKTests.TestXQ022_选重置模式结算后真的重置` | 双方均可在自己持有优先权时发动。由发动者选模式并支付二，结算按模式横置或重置。 |
| XQ023-1 | XQ023 谨慎的办事员 | [前缀] 公开 | ✅ 已核查 | XQ023_jinshendebanshiyuan.cs | `XqAdmissionCoverageTests.TestXQ_公开逐卡阻止秘密派遣且普通角色不误拦` | 公开在秘密派遣入口生效。 |
| XQ023-2 | XQ023 谨慎的办事员 | [前缀] 撤回 | ✅ 已核查 | XQ023_jinshendebanshiyuan.cs | `XqAdmissionCoverageTests.TestXQ_撤回逐卡在地区赢取时兑现并尊重压制` | 地区赢取时撤回给拥有者，压制状态下改走通常结算。 |
| XQ023-3 | XQ023 谨慎的办事员 | 快速行动2，横置：将目标本方资产移回其拥有者手上，然后将谨慎的办事员横置并置于你的资产区作为一个资产。 | ✅ 已核查 | XQ023_jinshendebanshiyuan.cs | `XQCardBatchH4Tests.TestXQ023_本方资产回手且自身进资产区`<br>`XQCardBatchH4Tests.TestXQ023_对手资产不是合法候选`<br>`BtSourceLockReproTests.TestXQ023_入栈后死亡不转为资产` | 快速支付二并横置，本方资产返还拥有者，成功后同一身份的办事员横置转资产。 |
| XQ024-1 | XQ024 防暴警察 | [前缀] 公开 | ✅ 已核查 | XQ024_fangbaojingcha.cs | `XqAdmissionCoverageTests.TestXQ_公开逐卡阻止秘密派遣且普通角色不误拦` | 公开拒绝秘密派遣，拒绝后保留手牌及费用。 |
| XQ024-2 | XQ024 防暴警察 | 进场触发：将所有与防暴警察位于相同地区，且印刷费用小于或等于3的角色翻面为暗藏者。 | ✅ 已核查 | XQ024_fangbaojingcha.cs | `XQCardBatchH1Tests.TestXQ024_本地区费用不超过3的角色全部翻面`<br>`XQCardBatchH1Tests.TestXQ024_同效果的低费来源卡会把自己也翻面` | 同地区双方印刷费用至多三的角色均潜伏，不另排除来源。 |
| XQ025-1 | XQ025 监控探头 | [前缀] 结附于目标地区 | ✅ 已核查 | XQ025_jiankongtantou.cs | `SCN-XQ025-LEDGER-HOST`<br>`XQLCPlayPathTests.TestC1_XQ025HostOnlyAreaAndAttaches` | 地区是唯一合法宿主，实际打出后绑定指定地区。 |
| XQ025-2 | XQ025 监控探头 | 持续：只要监控探头未横置，玩家向其所结附的地区进行秘密派遣所需的费用额外增加1。 | ✅ 已核查 | XQ025_jiankongtantou.cs | `XQCardBatchLTests.TestXQ025_派遣加价生效且只对所结附地区`<br>`XQCardBatchLTests.TestXQ025_横置后加价失效`<br>`SCN-XQ025-LEDGER-PAY` | 探头未横置且目标是所附地区时附加一费。对方探头下秘密派遣实扣二，横置后实扣一。 |
| XQ026-1 | XQ026 通缉令 | [前缀] 结附于本方秘社 | ✅ 已核查 | XQ026_tongjiling.cs | `SCN-XQ026-LEDGER-HOST` | 只接受本方秘社，拒绝对方秘社与角色。 |
| XQ026-2 | XQ026 通缉令 | 进场触发：说出一个角色牌名称。 | ✅ 已核查 | XQ026_tongjiling.cs | `XQCardBatchMTests.TestXQ026_说出卡名记在通缉令上` | 从公开角色卡池选名，候选不随本局牌组变化。名称记在当前通缉令上供后续匹配（R187）。 |
| XQ026-3 | XQ026 通缉令 | 强制触发：每当该名称的角色进场时，牺牲通缉令，然后消灭该角色。 | ✅ 已核查 | XQ026_tongjiling.cs | `XQCardBatchMTests.TestXQ026_原身份牺牲成功才消灭进场角色`<br>`XQCardBatchMTests.TestXQ026_来源变版不能牺牲且不消灭角色`<br>`XQCardBatchMTests.TestXQ026_牺牲被阻止时然后不执行`<br>`XQCardBatchMTests.TestXQ026_不同名角色进场不触发` | 同名角色正面进场强制触发。秘密派遣不触发，现身时才检查（SCN-R187-ENTER）。原身份通缉令牺牲成功才消灭该角色。 |
| XQ027-1 | XQ027 定点清除行动 | 行动：消灭所有暗藏者。 | ✅ 已核查 | XQ027_dingdianqingchuxingdong.cs | `XQCardBatchBTests.TestXQ027_消灭所有地区的所有暗藏者` | 逐地区消灭双方暗藏者，正面角色不受影响。 |
| XQ027-2 | XQ027 定点清除行动 | [FAQ] FAQ： ◆定点清除行动会消灭敌我双方在所有地区的暗藏者。 | ➖ 非效果 | XQ027_dingdianqingchuxingdong.cs | `XQCardBatchBTests.TestXQ027_消灭所有地区的所有暗藏者` | 范围说明与上述群体用例共用同一组敌我及跨区断言。 |
| XQ028-1 | XQ028 冥想者 | 进场触发：从你的牌库中寻找一张修行牌，将你的牌库洗牌，然后展示该牌并将其置于你的牌库顶。 | ✅ 已核查 | XQ028_mingxiangzhe.cs | `XQCardBatchGTests.TestXQ028_找到修行牌并置于牌库顶`<br>`XQCardBatchGTests.TestXQ028_没有修行牌时不动牌库`<br>`XQCardBatchGTests.TestXQ028_禁止检索时不开选牌窗且不洗牌` | 检索修行牌后洗一次，展示并置顶。牌库非空且无匹配也洗一次，禁止检索时不洗。 |
| XQ029-1 | XQ029 阿塔科拉安魂师 | 快速行动1：阿塔科拉安魂师获得［黑眼］和声望直到回合结束，然后你可以将任一玩家墓地中的目标角色置于其拥有者的牌库底。该能力每回合只能发动一次。 | ✅ 已核查 | XQ029_atakelaanhunshi.cs | `XQCardBatchNTests.TestXQ029_行为_获得黑眼声望并把墓地角色置牌库底`<br>`XqAdmissionCoverageTests.TestXQ029_空可选目标仍兑现黑眼声望前段`<br>`XqAdmissionCoverageTests.TestXQ029_有候选但跳过可选目标仍兑现前段`<br>`XqAdmissionCoverageTests.TestXQ029_已选墓地目标丢失仍获得黑眼声望`<br>`XqAdmissionCoverageTests.TestXQ029_空目标仍消费一次且下回合重置` | 快速一费。无候选、跳过、目标丢失均保留黑眼与声望至回合末。有效目标回拥有者库底，发动仍每回合一次。 |
| XQ030-1 | XQ030 阿瓦隆岛的迷雾 | [前缀] 结附于本方秘社 | ✅ 已核查 | XQ030_awalongdaodemiwu.cs | `SCN-XQ030-LEDGER-HOST` | 只附本方秘社，拒绝对方秘社与角色。 |
| XQ030-2 | XQ030 阿瓦隆岛的迷雾 | 持续：所有本方角色获得+1防御力，并失去所有［黑刀］和［白刀］能力图标。 | ✅ 已核查 | XQ030_awalongdaodemiwu.cs | `XqAdmissionCoverageTests.TestXQ030_附属区正面角色加防且失去黑白刀`<br>`XqAdmissionCoverageTests.TestXQ030_混合来源失去且标志实体保留`<br>`XqAdmissionCoverageTests.TestXQ030_转换层可重新产生黑刀`<br>`XqAdmissionCoverageTests.TestXQ030_跨地区本方失去敌方保留` | A6a。本方正面角色含合格附属区角色加一防御并失去黑白刀，标志本体仍在，后续转换可再产生刀。 |
| XQ030-3 | XQ030 阿瓦隆岛的迷雾 | 快速行动4，牺牲阿瓦隆岛的迷雾：将所有本回合中死亡的【圣贤】角色从墓地移回其拥有者的手中。 | ✅ 已核查 | XQ030_awalongdaodemiwu.cs | `XQCardBatchMTests.TestXQ030_真实圣贤组织本回合死亡回拥有者手`<br>`XQCardBatchMTests.TestXQ030_仅圣贤子类别但组织不同不得回收`<br>`XQCardBatchMTests.TestXQ030_快速窗口支付四并牺牲后正常回收`<br>`XQCardBatchMTests.TestXQ030_牺牲可回收但死亡后再弃或磨入墓不可回收` | A6b。支付四并牺牲，查双方墓地中本回合死亡且仍为该入墓版本的圣贤组织角色，回拥有者手。 |
| XQ031-1 | XQ031 莫兰大主教 | [前缀] 领袖 | ✅ 已核查 | XQ031_molandazhujiao.cs | `XqAdmissionCoverageTests.TestXQ_卡面词条逐卡查询压制及恢复`<br>`RuleManagementScenarioGapTests.TestXQ031_领袖与公开在压制层生效` | 领袖按当前有效关键词处理，可压制和恢复。 |
| XQ031-2 | XQ031 莫兰大主教 | [前缀] 公开 | ✅ 已核查 | XQ031_molandazhujiao.cs | `XqAdmissionCoverageTests.TestXQ_公开逐卡阻止秘密派遣且普通角色不误拦` | 公开阻止秘密派遣且无扣费。 |
| XQ031-3 | XQ031 莫兰大主教 | [前缀] 声望 | ✅ 已核查 | XQ031_molandazhujiao.cs | `XqAdmissionCoverageTests.TestXQ_三张声望真实触发与横置反例`<br>`XqAdmissionCoverageTests.TestXQ031_头版头条授予地区角色声望并触发与回收两份光环` | 势力对抗结束时未横置者贡献声望，横置不计。 |
| XQ031-4 | XQ031 莫兰大主教 | 持续：所有本方声望角色获得+1防御力和屏障。 | ✅ 已核查 | XQ031_molandazhujiao.cs | `XQCardBatchH2Tests.TestXQ031_本方声望角色获得加成而非声望角色不受影响`<br>`XQCardBatchH2Tests.TestXQ031_敌方声望角色不受影响`<br>`XQCardBatchH2Tests.TestXQ031_自身也获得且只加一份`<br>`XqAdmissionCoverageTests.TestXQ031_头版头条授予地区角色声望并触发与回收两份光环`<br>`RuleManagementKeywordTests.TestXQ031_失去声望后加成撤回_恢复后只一份` | A7。本方当前具声望的正面角色含自己与合格附属区角色，获得一防御及屏障。失去声望时回收。 |
| XQ032-1 | XQ032 面壁苦修 | [前缀] 结附于本方秘社 1分值 | ✅ 已核查 | XQ032_mianbikuxiu.cs | `SCN-XQ032-LEDGER-HOST`<br>`BtPaymentCostReproTests.TestT03_响应窗口前已扣标志并进入计分区` | 限本方秘社，印刷一分，计分区迁移由行动代价执行。 |
| XQ032-2 | XQ032 面壁苦修 | 触发：当你赢得一次调查对抗时，在面壁苦修上放置一个冥想标志。 | ✅ 已核查 | XQ032_mianbikuxiu.cs | `XQCardBatchJTests.TestXQ032_赢得调查对抗时放置冥想标志`<br>`XQCardBatchJTests.TestXQ032_对手赢得调查对抗时不放标志` | 仅本方调查对抗获胜时给自身加一冥想标志。 |
| XQ032-3 | XQ032 面壁苦修 | 快速行动，自面壁苦修上移除至少四个冥想标志，将面壁苦修置入你的计分区：抓三张牌。 | ✅ 已核查 | XQ032_mianbikuxiu.cs | `BtPaymentCostReproTests.TestT03_响应窗口前已扣标志并进入计分区`<br>`BtPaymentCostReproTests.TestT03_零到三个标志都拒绝发动`<br>`BtPaymentCostReproTests.TestT03_其他卡的标志不能代付`<br>`BtPaymentCostReproTests.TestT03_多于四个也可发动且至少扣四下`<br>`XQCardBatchJTests.TestXQ032_移除四个冥想标志后计分区并抓三张` | 自身至少移除四枚冥想标志并进计分区，响应前付清，结算抓三。其他卡不可代付。 |
| XQ033-1 | XQ033 慈悲 | 行动：选择目标地区，将该地区上的所有具有［黑刀］和［白刀］能力图标的角色洗入其拥有者的牌库。 | ✅ 已核查 | XQ033_cibei.cs | `XQCardBatchFTests.TestXQ033_只洗双刀刃角色`<br>`XqAdmissionCoverageTests.TestXQ033_同区持刀的地区附属角色也洗回牌库`<br>`XqAdmissionCoverageTests.TestXQ033_印刷刀被失去后不命中`<br>`XqAdmissionCoverageTests.TestXQ033_转换后重新有刀仍命中`<br>`XqAdmissionCoverageTests.TestXQ033_纯属性授予与负修正按最终值判断` | 按 R10 任一黑刀或白刀即命中。指定地区按当前图标洗回拥有者牌库，含合格附属区角色。 |
| XQ034-1 | XQ034 灵感 | 快速行动：抓一张牌。 手牌 | ✅ 已核查 | XQ034_linggan.cs | `XqAdmissionCoverageTests.TestXQ034_快速行动真实打出抓一并清理` | 快速打出抓一并正常清理。末尾「手牌」限定下一行。 |
| XQ034-2 | XQ034 灵感 | 触发：当你从手牌弃掉灵感时，你可以支付1，若你如此做，抓一张牌。 | ✅ 已核查 | XQ034_linggan.cs | `XQCardBatchJTests.TestXQ034_同批两张灵感分别支付并抓牌`<br>`BtOptionalPayTests.TestT04_拒绝支付不入堆栈不扣费不抓牌`<br>`BtOptionalPayTests.TestT04_接受支付扣一抓一`<br>`XQCardBatchJTests.TestXQ034_付不出费用时不抓牌` | A4。自身从手牌弃掉后逐张选择是否付一，支付成功才入栈抓一，拒付或不足不抓。 |
| XQ034-3 | XQ034 灵感 | [FAQ] FAQ： ◆按弃牌前的手牌身份逐张判定。灵感实际入墓后，每张可各支付1入栈，结算时各抓一张。 | ➖ 非效果 | XQ034_linggan.cs | `XQCardBatchJTests.TestXQ034_同批两张灵感分别支付并抓牌`<br>`XQCardBatchJTests.TestXQ034_弃掉时支付一抓一张` | 弃前身份用于识别触发，实际先入墓。按裁定同步现行 FAQ，不等待结算后才入墓。 |
| XQ035-1 | XQ035 白骨仆人 | 白骨仆人不能正面打出或付费现身。 墓地 | ✅ 已核查 | XQ035_baigupuren.cs | `XqAdmissionCoverageTests.TestXQ019与035_正面打出与付费现身均拒绝` | 禁正面打出和付费现身，不禁止秘密派遣。末尾「墓地」限定下一行。 |
| XQ035-2 | XQ035 白骨仆人 | 行动1，将你墓地中的另一张角色牌封印在本方秘社上：将白骨仆人从你的墓地移回场上并横置，且置于地区一。该能力每回合只能发动一次。 | ✅ 已核查 | XQ035_baigupuren.cs | `XQCardBatchNTests.TestXQ035_结构_墓地行动与封印代价`<br>`XQCardBatchNTests.TestXQ035_行为_封印另一张角色牌后回场横置`<br>`XQCardBatchNTests.TestXQ035_代价候选排除自身`<br>`BtSourceLockReproTests.TestXQ035_墓地行动后被葬礼移走不再复活` | 墓地行动一费且每回合一次。封印本方墓地另一角色在本方秘社，来源同一版本才横置进地区一。 |
| XQ036-1 | XQ036 圣甲虫的清理员 | 进场触发：将每位玩家牌库顶的四张牌置于该玩家的墓地。 | ✅ 已核查 | XQ036_shengjiachongdeqingliyuan.cs | `XQCardBatchETests.TestXQ036_进场后双方牌库各少四张`<br>`XQCardBatchETests.TestXQ036_双方磨牌后电台可触发且马图塔仅按本方隐秘触发` | 进场双方各磨顶四至各自墓地，后续传闻独立检查其自身条件。 |
| XQ037-1 | XQ037 夜总会看门人 | 进场触发：若夜总会看门人位于有本方势力标志的地区，则在该地区上放置一个本方势力标志。 | ✅ 已核查 | XQ037_yezonghuikanmenren.cs | `XQCardBatchH3Tests.TestXQ037_本地区有本方标志时净增一个`<br>`XQCardBatchH3Tests.TestXQ037_只有敌方标志时不放置`<br>`XQCardBatchH3Tests.TestXQ037_空地区进场收集且结算检查原身份当前地区`<br>`XQCardBatchH3Tests.TestXQ037_空地区不放置` | A8。进场先收集，结算按原席位及同一来源当前地区检查本方势力，有则加一。 |
| XQ038-1 | XQ038 金特·易卜拉欣 | 进场触发：将目标玩家牌库顶的三张牌置于其墓地。 | ✅ 已核查 | XQ038_jinteyibolaxin.cs | `XQCardBatchETests.TestXQ038_进场只磨目标玩家的牌库` | 仅目标玩家牌库顶三张进其墓地，不波及另一方。 |
| XQ038-2 | XQ038 金特·易卜拉欣 | 行动2，横置，弃一张手牌：将你墓地中的目标角色牌置于你的手中。 | ✅ 已核查 | XQ038_jinteyibolaxin.cs | `XQCardBatchETests.TestXQ038_合法角色支付二横置弃一后回手`<br>`XQCardBatchETests.TestXQ038_仅本方墓地角色可选`<br>`XQCardBatchETests.TestXQ038_伪造非角色目标发动前拒绝且无代价`<br>`XQCardBatchETests.TestXQ038_目标变版不拉回新身份` | 本方墓地角色才可选，支付二、横置及弃一后回手。非法目标不支付，换版不拉回。 |
| XQ039-1 | XQ039 方碑徽记 | [前缀] 结附于本方秘社 | ✅ 已核查 | XQ039_fangbeihuiji.cs | `SCN-XQ039-LEDGER-HOST`<br>`XQCardBatchC2Tests.TestXQ039_墓地角色牌置牌库顶` | 限本方秘社，角色及敌方秘社不可作宿主。 |
| XQ039-2 | XQ039 方碑徽记 | 快速行动，横置：本回合中你下一张正面打出或翻面的【方碑序列】牌的所需费用减少1。 | ✅ 已核查 | XQ039_fangbeihuiji.cs | `RuleManagementCostTests.TestCost_XQ039_先打出后现身_只消费一笔`<br>`RuleManagementCostTests.TestCost_XQ039_先现身后打出_只消费一笔` | 横置后本回合下一张方碑序列正面打出或翻面共用一次减一，先后顺序均核对。 |
| XQ039-3 | XQ039 方碑徽记 | 快速行动2，横置：将你墓地中的目标角色牌置于你的牌库顶。 | ✅ 已核查 | XQ039_fangbeihuiji.cs | `XQCardBatchC2Tests.TestXQ039_墓地角色牌置牌库顶`<br>`RuleManagementTargetTests.TestXQ039_墓地类别与本方限制各入口一致`<br>`RuleManagementScenarioGapTests.TestXQ039_非法目标拒绝且无代价` | 快速二费并横置，把本方墓地角色置于自己牌库顶。非法目标不付代价。 |
| XQ040-1 | XQ040 催眠术表演者 | 行动2，横置：抓一张牌，然后将一张你的手牌封印在目标角色上。 | ✅ 已核查 | XQ040_cuimianshubiaoyanzhe.cs | `XQCardBatchDTests.TestXQ040_发动后抓牌并封印一张手牌`<br>`RuleManagementActionOutcomeTests.TestXQ040_禁抓状态不封印手牌` | 支付二并横置，先抓一再封印一张手牌到目标角色。禁抓则不封印。 |
| XQ041-1 | XQ041 启迪之梦 | [前缀] 灵体 | ✅ 已核查 | XQ041_qidizhimeng.cs | `XqAdmissionCoverageTests.TestXQ_卡面词条逐卡查询压制及恢复` | 灵体读取当前词条，压制及恢复一致。 |
| XQ041-2 | XQ041 启迪之梦 | 触发：当启迪之梦被封印在一个角色上时，抓一张牌。 | ✅ 已核查 | XQ041_qidizhimeng.cs | `XQCardBatchDTests.TestXQ041_被封印时抓一张`<br>`BtSealedHostTests.TestS02_真实三卡本方敌方角色宿主均触发`<br>`BtSealedHostTests.TestS02_真实三卡秘社附属及暗藏者宿主不触发` | 自身封印在任一方角色上抓一。秘社、普通附属和暗藏者宿主不触发。 |
| XQ042-1 | XQ042 幻华 | 结附于目标地区 撤回（当所在的地区被赢取时，将该牌移回其拥有者手上，而非置于牌库底。） | ✅ 已核查 | XQ042_huanhua.cs | `SCN-XQ042-LEDGER-HOST`<br>`XqAdmissionCoverageTests.TestXQ_撤回逐卡在地区赢取时兑现并尊重压制` | 实际打出指定地区。地区赢取时，当前有效的撤回使其回拥有者手牌。 |
| XQ042-2 | XQ042 幻华 | 进场触发：抓一张牌。 | ✅ 已核查 | XQ042_huanhua.cs | `XQCardBatchC1Tests.TestXQ042_结附后获得撤回并抓牌` | 结附进场后抓一张，撤回另按上一行处理。 |
| XQ043-1 | XQ043 具现化 | [前缀] 结附于目标地区 | ✅ 已核查 | XQ043_juxianhua.cs | `SCN-XQ043-LEDGER-HOST`<br>`XQCardBatchC2Tests.TestXQ043_模板声明地区结附与持续` | 选择地区打出并落附属区，不接受角色宿主。 |
| XQ043-2 | XQ043 具现化 | 持续：所有位于具现化所结附的地区内的灵体角色，其能力栏内的所有［白眼］［白刀］［白星］能力图标分别替换为［黑眼］［黑刀］［黑星］。 | ✅ 已核查 | XQ043_juxianhua.cs | `XQCardBatchC2Tests.TestXQ043_只改写所结附地区内的灵体`<br>`XqAdmissionCoverageTests.TestXQ043_空鸣御守结附角色后仍按同区灵体转换` | A9。仅所附地区当前灵体角色，含仍具角色资格的附属区角色，白眼、白刀、白星分别转同型黑图标。 |
| XQ044-1 | XQ044 随风入梦 | 行动：从你的牌库中寻找一张梦境牌，将该牌封印在目标角色上，然后洗牌。 | ✅ 已核查 | XQ044_suifengrumeng.cs | `XQCardBatchDTests.TestXQ044_梦境牌被封印到目标角色上`<br>`XQCardBatchDTests.TestXQ044_选择完成封印洗牌后仅清理一次`<br>`XQCardBatchDTests.TestXQ044_取消或目标失效也正常结束`<br>`RuleManagementSettlementTests.TestXQ044_检索窗取消回包仍按强制检索取一张` | 选定角色后检索梦境牌并封印，随后洗牌。选择挂起、强制检索取消及目标失效均检查收尾。 |
| XQ045-1 | XQ045 破颅而出 | 快速行动：选择目标角色，若有其他卡牌被封印在其上，则消灭该角色。 | ✅ 已核查 | XQ045_poluerchu.cs | `XQCardBatchBTests.TestXQ045_消灭有封印的角色`<br>`XQCardBatchBTests.TestXQ045_无封印角色可作目标但不消灭`<br>`XQCardBatchBTests.TestXQ045_响应中增减封印按结算时判断` | A10。无封印也可选择。结算按当时是否有封印决定消灭，响应增减封印均覆盖。 |
| XQ046-1 | XQ046 无名尸体 | [前缀] 公开 | ✅ 已核查 | XQ046_wumingshiti.cs | `XqAdmissionCoverageTests.TestXQ_公开逐卡阻止秘密派遣且普通角色不误拦`<br>`XqAdmissionCoverageTests.TestXQ_卡面词条逐卡查询压制及恢复` | 公开在秘密派遣入口拒绝。零防御由通用规则处理，无单独进场能力。 |
| XQ047-1 | XQ047 防弹战术背心 | [前缀] 结附于目标角色 | ✅ 已核查 | XQ047_fangdanzhanshubeixin.cs | `SCN-XQ047-LEDGER-HOST`<br>`XQCardBatchC1Tests.TestXQ047_行动2重新结附到另一个角色` | 双方角色均可作宿主，秘社不可。 |
| XQ047-2 | XQ047 防弹战术背心 | 行动2：将防弹战术背心结附在另一个目标角色上。 | ✅ 已核查 | XQ047_fangdanzhanshubeixin.cs | `XQCardBatchC1Tests.TestXQ047_行动2重新结附到另一个角色`<br>`XQCardBatchC1Tests.TestXQ047_当前宿主不是合法目标` | 支付二并重结附到另一角色，排除当前宿主。 |
| XQ047-3 | XQ047 防弹战术背心 | 持续：受此结附的角色获得+1防御力。 | ✅ 已核查 | XQ047_fangdanzhanshubeixin.cs | `XQCardBatchC1Tests.TestXQ047_行动2重新结附到另一个角色` | 防御加一仅跟随当前宿主。重结附后旧宿主撤销，新宿主获得。 |
| XQ048-1 | XQ048 街头演说家 | [前缀] 公开 声望 | ✅ 已核查 | XQ048_jietouyanshuojia.cs | `XqAdmissionCoverageTests.TestXQ_公开逐卡阻止秘密派遣且普通角色不误拦`<br>`XqAdmissionCoverageTests.TestXQ_三张声望真实触发与横置反例` | 公开限制秘密派遣，声望在势力对抗结束时按横置状态兑现。 |
| XQ048-2 | XQ048 街头演说家 | 进场触发：自你的牌库中寻找至多三张名为无知路人的牌，将他们放置进场且置于街头演说家所在的地区，然后洗牌。 | ✅ 已核查 | XQ048_jietouyanshuojia.cs | `XqChoiceWindowTests.TestXQ048_进场检索窗至多三张且回包后进场`<br>`XQCardBatchGTests.TestXQ048_至多三张无知路人进场到本地区`<br>`XQCardBatchGTests.TestXQ048_候选不足三张时只放两张`<br>`XQCardBatchGTests.TestXQ048_一张都不选时不放牌` | 牌库检索零至三张无知路人进同地区，按所选张数落地再洗牌。含零选和候选不足。 |
| XQ049-1 | XQ049 葬礼 | 快速行动：将任一玩家墓地中的目标牌置于其拥有者的牌库底，然后抓一张牌。 | ✅ 已核查 | XQ049_zangli.cs | `XQCardBatchETests.TestXQ049_墓地牌回到拥有者牌库底并抓一张`<br>`SCN-XQ049-LEDGER-LOST` | 可选任一墓地任一牌。实际回拥有者牌库底后发动者才抓一，入栈后目标失效则不抓。 |
| XQ049-2 | XQ049 葬礼 | [FAQ] FAQ： ◆若无法完成将任一玩家墓地中的目标牌置于其牌库底的行动，则无法抓一张牌。 | ➖ 非效果 | XQ049_zangli.cs | `SCN-XQ049-LEDGER-LOST`<br>`XQCardBatchETests.TestXQ049_墓地无可放回的牌时不抓牌` | FAQ 从属关系。分别检查合法入栈后目标离开、无可放回牌两条路径。 |
| XQ050-1 | XQ050 电磁风暴 | 额外费用：牺牲一个资产。 | ✅ 已核查 | XQ050_diancifengbao.cs | `XQCardBatchH5Tests.TestXQ050_资产区为空时不能打出`<br>`XQCardBatchH5Tests.TestXQ050_指定对手资产作牺牲被拒`<br>`XQCardBatchH5Tests.TestXQ050_结算按牺牲时记录的印刷费用` | 打出时必须牺牲一个本方资产，按牺牲时的印刷费用记录 X。 |
| XQ050-2 | XQ050 电磁风暴 | 行动：消灭所有印刷费用小于或等于X的附属。X为你所牺牲的资产的印刷费用。 | ✅ 已核查 | XQ050_diancifengbao.cs | `XQCardBatchH5Tests.TestXQ050_牺牲二费资产只清掉费用不超二的附属`<br>`XQCardBatchH5Tests.TestXQ050_牺牲零费资产时X为零仍照常结算`<br>`XQCardBatchH5Tests.TestXQ050_结算按牺牲时记录的印刷费用` | 消灭所有印刷费用不超过 X 的附属，包含等值及 X 为零的情况。 |
| XQ051-1 | XQ051 凯特琳女士 | [前缀] 公开 声望 | ✅ 已核查 | XQ051_kaitelinnvshi.cs | `XqAdmissionCoverageTests.TestXQ_公开逐卡阻止秘密派遣且普通角色不误拦`<br>`XqAdmissionCoverageTests.TestXQ_三张声望真实触发与横置反例` | 公开阻止秘密派遣，声望按是否横置贡献势力。 |
| XQ051-2 | XQ051 凯特琳女士 | 进场触发：本回合中，本地区略过战斗对抗步骤。 | ✅ 已核查 | XQ051_kaitelinnvshi.cs | `XQCardBatchH3Tests.TestXQ051_只略过本地区战斗`<br>`XQCardBatchH3Tests.TestXQ051_敌方打出同样生效` | 仅本回合本地区略过战斗对抗，来源属于任一方均生效。 |
| XQ052-1 | XQ052 无知路人 | 持续：名称为无知路人的牌，构筑时在牌组中的数量没有限制。 | ➖ 非效果 | — | `DeckCopyLimitTests.TestXQ052真实卡_自己也回填不限张` | 只豁免构筑同名数量上限，由构筑规则执行，不产生对局内持续能力。 |
