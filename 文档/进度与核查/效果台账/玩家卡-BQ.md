# 玩家卡效果台账 · BQ 包

> **一行 = 一条效果**。「状态」列是唯一真相源，门禁测试 `EffectLedgerAuditTests` 会读它交叉校验。
> 本文件由 `python 工具/生成效果台账.py --write --pkg=BQ` 生成；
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

- 卡：**117** 张，效果条目：**316** 条
- ➖ 非效果 19 ｜ ⬜ 未开始 0 ｜ 🟡 已接线 0 ｜ ✅ 已核查 297 ｜ ⛔ 阻塞 0
- 待拆分可疑切分：**0** 条（备注列带 `⚠待拆分`，人工修文字即可）

| # | 卡号 卡名 | 效果（卡面原文） | 状态 | 实现位置 | 单测 | 备注 |
|---|---|---|---|---|---|---|
| BQ001-1 | BQ001 脑叶专家 | 持续：在进行隐秘对抗时，你所展示的牌获得+X，X等于封印在本方秘社上的名为精神锚点之卡牌的数量。 | ✅ 已核查 | BQ001_naoyezhuanjia.cs | `BqThirdBatchTests` | 2026-12-06 B2 封印/标志第三批接入（计数:秘社封印牌尾部过滤段） ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ001-2 | BQ001 脑叶专家 | 现身触发：从你手中选择一张【星】领域的牌，将其封印在本方秘社上，然后抓一张牌。 | ✅ 已核查 | BQ001_naoyezhuanjia.cs | `BqThirdBatchTests` | 2026-12-06 B2 封印/标志第三批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ002-1 | BQ002 敏锐的猫头鹰 | 持续：若本方秘社上有【隐秘】，则敏锐的猫头鹰获得［白眼］。 | ✅ 已核查 | BQ002_minruidemaotouying.cs | `MysticGambitBatchTests` | 实际秘社标志添加与移除后核对白眼图标和属性。`codex-bq-new-cards` |
| BQ002-2 | BQ002 敏锐的猫头鹰 | 神秘学博弈2。（手牌 | ✅ 已核查 | BQ002_minruidemaotouying.cs | `MysticGambitBatchTests` | 此段与括注为同一手牌能力。实际付费弃置本牌，双方展示后正常结算。 `SCN-BQ002-BQ011-BQ020-BQ032-PAID-HAND-MYSTIC-GAMBIT` |
| BQ002-3 | BQ002 敏锐的猫头鹰 | 行动2，从你手中弃掉此牌：进行一次隐秘对抗。） | ✅ 已核查 | BQ002_minruidemaotouying.cs | `MysticGambitBatchTests` | 此段与括注为同一手牌能力。实际付费弃置本牌，双方展示后正常结算。 `SCN-BQ002-BQ011-BQ020-BQ032-PAID-HAND-MYSTIC-GAMBIT` |
| BQ003-1 | BQ003 领航员 | 触发：当你打出一张法术牌时，将你的牌库顶牌封印在本方秘社上。 | ✅ 已核查 | BQ003_linghangyuan.cs | `BqFirstBatchATests` | 2026-12-06 B0B1 首批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ003-2 | BQ003 领航员 | 进场触发：从你的牌库中寻找一张名为精神锚点的牌，展示该牌，然后洗牌并将该牌置于牌库顶。 | ✅ 已核查 | BQ003_linghangyuan.cs | `BqFirstBatchATests` | 实卡进场分别验证网关、直接结算和空检索。选中牌先展示，再洗牌并置顶。`bq003-green` |
| BQ004-1 | BQ004 奇兽设计师 | ➖ 隐秘：+5 | ➖ 非效果 | BQ004_qishoushejishi.cs | — | — |
| BQ004-2 | BQ004 奇兽设计师 | 触发：当一个本方梦境进场时，你可以从手中选择一张【星】领域的牌，将其封印在本方秘社上，然后抓一张牌。 | ✅ 已核查 | BQ004_qishoushejishi.cs | `BqFirstBatchATests` | 2026-12-06 B0B1 首批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ005-1 | BQ005 多重梦境迷宫 | [前缀] 非资产 | ✅ 已核查 | BQ005_duozhongmengjingmigong.cs | `BqThirdBatchTests` | 实卡手牌走建立资产资格入口被拒绝。`codex-four-packs-milestone` |
| BQ005-2 | BQ005 多重梦境迷宫 | 触发：当一张牌被封印在本方秘社上时，重置多重梦境迷宫。 | ✅ 已核查 | BQ005_duozhongmengjingmigong.cs | `BqThirdBatchTests` | 2026-12-06 B2 封印/标志第三批接入（SealedOnFriendlyCouncil） ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ005-3 | BQ005 多重梦境迷宫 | 快速行动，横置：横置目标角色、附属或资产。 | ✅ 已核查 | BQ005_duozhongmengjingmigong.cs | `BqThirdBatchTests` | 2026-12-06 B2 封印/标志第三批接入（三路目标 Character/Attachment/Asset） ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ006-1 | BQ006 梦境塑造师 | [前缀] 【隐秘】灵体 | ✅ 已核查 | BQ006_mengjingsuzaoshi.cs | `BqFirstBatchATests` | 在实际现身后的角色上验证隐秘从无到有再回落，灵体跟随；暗藏时无灵体。`codex-four-packs-milestone` |
| BQ006-2 | BQ006 梦境塑造师 | 现身触发：选择目标地区，自你的牌库中寻找一张印刷费用小于或等于X的梦境角色牌，将其放置进场并置于该地区，然后洗牌。X等于封印在本方秘社上的卡牌数量。 | ✅ 已核查 | BQ006_mengjingsuzaoshi.cs | `BqFirstBatchATests` | 真实付费现身后按本方封印计数选择费用不超 X 的梦境角色，锁定地区置入。零枚封印可选零费角色。 `SCN-BQ006-PAID-REVEAL-SEALED-COUNT-DREAM-SEARCH`、`SCN-BQ006-ZERO-SEALS-PERMITS-ZERO-COST` |
| BQ007-1 | BQ007 塞西莉亚 | [前缀] 灵体 护盾1 | ✅ 已核查 | BQ007_saixiliya.cs | `BqTacticalEffectsTests` | 实际正面进场与现身均验证一枚护盾标志，现身后灵体有效。 `SCN-BQ007-UNCOVER-SEALS-OWN-ANCHORS` |
| BQ007-2 | BQ007 塞西莉亚 | 现身触发：将本方墓地中的所有名为精神锚点的牌封印在本方秘社上。 | ✅ 已核查 | BQ007_saixiliya.cs | `BqTacticalEffectsTests` | 真实现身，从本方墓地选中全部精神锚点封印到本方秘社。排除敌方、非锚点及其他区。 `bq007-bq069-green` |
| BQ007-3 | BQ007 塞西莉亚 | 触发：当隐秘对抗结束时，将用于展示的本方卡牌封印在本方秘社上，而非洗入牌库。 | ✅ 已核查 | BQ007_saixiliya.cs | `BqTacticalEffectsTests` | R50。与其他对抗结束触发同窗排序，结算封印本方实际展示牌。放弃才正常回底，展示牌已换版不追踪。 `bq007-bq069-green` |
| BQ008-1 | BQ008 费南迪尔·哈里曼 | [前缀] 【暴露】领袖 | ✅ 已核查 | BQ008_feinandierhaliman.cs | `MysticGambitBatchTests` | 随本方真实暴露标志改变领袖资格，验证既有超额规则。 `SCN-BQ008-EXPOSURE-SPIRIT-MAGE-ENTRY-SEALS-TAPPED` |
| BQ008-2 | BQ008 费南迪尔·哈里曼 | [前缀] 【暴露】非资产 | ✅ 已核查 | BQ008_feinandierhaliman.cs | `MysticGambitBatchTests` | 随本方真实暴露标志改变建立资产资格。 `SCN-BQ008-EXPOSURE-SPIRIT-MAGE-ENTRY-SEALS-TAPPED` |
| BQ008-3 | BQ008 费南迪尔·哈里曼 | [前缀] 灵体 | ✅ 已核查 | BQ008_feinandierhaliman.cs | `MysticGambitBatchTests` | 实卡在场验证灵体。 `SCN-BQ008-EXPOSURE-SPIRIT-MAGE-ENTRY-SEALS-TAPPED` |
| BQ008-4 | BQ008 费南迪尔·哈里曼 | 触发：每当一个本方法师角色进场时，将目标已横置的角色封印在本方秘社上。 | ✅ 已核查 | BQ008_feinandierhaliman.cs | `MysticGambitBatchTests` | 本方法师实际进场后才锁定合法横置角色，并封印到本方秘社。 `SCN-BQ008-EXPOSURE-SPIRIT-MAGE-ENTRY-SEALS-TAPPED` |
| BQ008-5 | BQ008 费南迪尔·哈里曼 | 持续：当计算本方秘社上封印的牌之数量时，每张封印在其上的精神锚点可视作两张牌。 | ✅ 已核查 | BQ008_feinandierhaliman.cs | — | R72 按最大可达数量自动计数。真对抗、检索、费用与持续门槛均使用双倍锚点，实际封印牌不增殖。 `SCN-BQ008-DOUBLE-ANCHORS-LIVE-THRESHOLD-AND-PHYSICAL-COUNT`、`SCN-BQ008-DOUBLE-ANCHORS-CHANGES-ACTUAL-DUEL`、`SCN-BQ008-DOUBLE-ANCHORS-CHANGES-UNCOVER-SEARCH-AND-PLAY-COST` |
| BQ009-1 | BQ009 精神锚点 | （结算此牌没有效果） | ✅ 已核查 | BQ009_jingshenmaodian.cs | `MysticGambitBatchTests` | 实卡普通打出正常结算并进入墓地。 `SCN-BQ009-CAST-COPY-LIMIT-FRIENDLY-SEAL-MODES` |
| BQ009-2 | BQ009 精神锚点 | 持续：若本方秘社为貘组，则名为精神锚点的牌，构筑时在牌组中的数量没有限制。 | ✅ 已核查 | BQ009_jingshenmaodian.cs | `MysticGambitBatchTests` | 貘组入房校验通过超出通常同名上限的真实牌组，其他秘社维持同名门禁。 `SCN-BQ009-CAST-COPY-LIMIT-FRIENDLY-SEAL-MODES` |
| BQ009-3 | BQ009 精神锚点 | 触发：当精神锚点被封印在本方秘社上时，你可以遏制1或预测1。 | ✅ 已核查 | BQ009_jingshenmaodian.cs | `MysticGambitBatchTests` | 实际封印到本方秘社后，可分别选遏制、预测或放弃。封印到错误宿主不触发。 `SCN-BQ009-CAST-COPY-LIMIT-FRIENDLY-SEAL-MODES` |
| BQ010-1 | BQ010 读心术 | ➖ 隐秘：+2 | ➖ 非效果 | BQ010_duxinshu.cs | — | — |
| BQ010-2 | BQ010 读心术 | 在本次隐秘对抗后，若你的资产区具有【黄】，将读心术封印在本方秘社上。 | ✅ 已核查 | BQ010_duxinshu.cs | `BqThirdBatchTests` | 2026-12-06 B2 封印/标志第三批接入（SealCard 牌库移除防双持） ｜ 有黄资产实际自封印，无黄对照保持牌库。本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ010-3 | BQ010 读心术 | [前缀] 【暴露】非资产 | ✅ 已核查 | BQ010_duxinshu.cs | `BqThirdBatchTests` | 实际资产资格随本方暴露标志放置及移除变化。`codex-four-packs-milestone` |
| BQ010-4 | BQ010 读心术 | 行动：检视目标玩家的手牌。抓一张牌。 | ✅ 已核查 | BQ010_duxinshu.cs | `BqThirdBatchTests` | 正式事务打出选择玩家后只给施术者实际检视其手牌，随后独立抓牌。 `SCN-BQ010-PAID-INSPECT-TARGET-HAND-AND-INDEPENDENT-DRAW` |
| BQ010-5 | BQ010 读心术 | 触发：当读心术被封印在本方秘社上时，检视目标玩家的手牌。 | ✅ 已核查 | BQ010_duxinshu.cs | `BqThirdBatchTests` | 2026-12-06 B2 封印/标志第三批接入（OnSealed + SealedOnFriendlyCouncil） ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ011-1 | BQ011 藏于深层意识 | 行动：从你的牌库中寻找一张牌，将该牌封印在本方秘社上，然后洗牌。若本方秘社上有【隐秘】，则改为寻找三张牌， | ✅ 已核查 | BQ011_cangyushencengyishi.cs | `MysticGambitBatchTests` | 真实结算按秘社隐秘及可用牌数搜一张或三张，在本方秘社上实际封印后洗牌。 `SCN-BQ011-SEARCH-ONE-WITHOUT-SECRET`、`SCN-BQ011-SEARCH-THREE-WITH-SECRET-OR-DECK-SIZE` |
| BQ011-2 | BQ011 藏于深层意识 | 神秘学博弈2。（手牌 | ✅ 已核查 | BQ011_cangyushencengyishi.cs | `MysticGambitBatchTests` | 此段与括注为同一手牌能力。实际付费弃置本牌，双方展示后正常结算。 `SCN-BQ002-BQ011-BQ020-BQ032-PAID-HAND-MYSTIC-GAMBIT` |
| BQ011-3 | BQ011 藏于深层意识 | 行动2，从你手中弃掉此牌：进行一次隐秘对抗。） | ✅ 已核查 | BQ011_cangyushencengyishi.cs | `MysticGambitBatchTests` | 此段与括注为同一手牌能力。实际付费弃置本牌，双方展示后正常结算。 `SCN-BQ002-BQ011-BQ020-BQ032-PAID-HAND-MYSTIC-GAMBIT` |
| BQ012-1 | BQ012 水镜占卜 | 行动：在本方秘社上放置一个卜卦标志。预测X，抓X张牌，X等于本方秘社上卜卦标志的数量。 | ✅ 已核查 | BQ012_shuijingzhanbu.cs | `BqThirdBatchTests` | 2026-12-06 B2 封印/标志第三批接入（CountCardCounter 己方秘社 + ValueAtResolve 动作间重算） ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ013-1 | BQ013 召现雷霆 | 额外费用：横置任意数量的本方法师角色，你每横置一个角色，打出召现雷霆所需的费用就减少1。 | ✅ 已核查 | BQ013_zhaoxianleiting.cs | `BqFourthBatchBTests` | 2026-12-06 B3b 接入（TapAnySubCategory 法师减费；） ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ013-2 | BQ013 召现雷霆 | 行动：选择目标地区，对该地区上所有已横置的角色造成4点伤害，然后横置所有未横置的角色。 | ✅ 已核查 | BQ013_zhaoxianleiting.cs | `BqFourthBatchBTests` | 2026-12-06 B3b 接入（MassSequential + EffectAction.MassFilter 已横置/未横置，C-BQ013 ThenDependent=false；） ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ014-1 | BQ014 心灵拓扑学 | [前缀] 非资产 额外费用：本方秘社上每有一个【隐秘】，打出心灵拓扑学的费用就减少1。 | ✅ 已核查 | BQ014_xinlingtuopuxue.cs | `BqFirstBatchATests` | 2026-12-06 B0B1 首批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ014-2 | BQ014 心灵拓扑学 | 行动：抓三张牌，然后将一张手牌封印在本方秘社上。 | ✅ 已核查 | BQ014_xinlingtuopuxue.cs | `BqFirstBatchATests` | 2026-12-06 B0B1 首批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ015-1 | BQ015 “愿景” | 唯一 | ✅ 已核查 | BQ015_yuanjing.cs | `BqVisionTests` | 实卡构筑席位允许一张，拒绝两张。 `SCN-BQ015-UNIQUE-DECK-LIMIT` |
| BQ015-2 | BQ015 “愿景” | [前缀] 非资产 | ✅ 已核查 | BQ015_yuanjing.cs | `BqVisionTests` | 真实手牌建立资产入口拒绝。 `SCN-BQ015-FAMOUS-NONASSET` |
| BQ015-3 | BQ015 “愿景” | 传闻 “愿景”不能被响应。 | ✅ 已核查 | BQ015_yuanjing.cs | `BqVisionTests` | 实际磨牌触发传闻并选择宿主。真实打出时拦对方事务响应和付费现身，结算后解除。 `bq015-mscq-lobby-green` |
| BQ015-4 | BQ015 “愿景” | 行动：将你牌库中的所有牌封印在本方秘社上。本局游戏中，你不能抓牌。 | ✅ 已核查 | BQ015_yuanjing.cs | `BqVisionTests` | 原本方牌库整副封于本方秘社。禁抓适用于本方本局、回合结束和来源离区后仍有效，禁抓前不触发替代和空库判负，非抓取牌照常。 `bq015-mscq-lobby-green` |
| BQ016-1 | BQ016 受困仙子 | [前缀] 公开 不能移动 | ✅ 已核查 | BQ016_shoukunxianzi.cs | `BqTacticalFollowupTests` | 真实派遣与移动入口拒绝公开、不能移动的此牌。 `SCN-BQ016-REAL-SACRIFICE-GRANTS-TEMPORARY-ROLE-DEATH-DRAW` |
| BQ016-2 | BQ016 受困仙子 | 快速行动，牺牲受困仙子：所有本方仙灵和猎手角色获得［黑刀］和“死亡触发：抓一张牌”直到回合结束。 | ✅ 已核查 | BQ016_shoukunxianzi.cs | `BqTacticalFollowupTests` | 实际牺牲后只给本方仙灵与猎手临时黑刀和死亡抓牌，回合结束撤销。 `SCN-BQ016-REAL-SACRIFICE-GRANTS-TEMPORARY-ROLE-DEATH-DRAW` |
| BQ017-1 | BQ017 星野葵 | 进场触发：若本方秘社上没有【暴露】，将你墓地中的目标装备或武器附属牌放置进场并结附于星野葵上。 | ✅ 已核查 | BQ017_xingyekui.cs | `BqFourthBatchATests` | 2026-12-06 B3a 接入（无暴露墓地装备/武器固定结附星野葵，含版本锁；） ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ017-2 | BQ017 星野葵 | 快速行动1：横置星野葵，其获得屏障直到回合结束。 | ✅ 已核查 | BQ017_xingyekui.cs | `BqFourthBatchATests` | 2026-12-06 B3a 接入（快速行动1 横置自身并获屏障至回合结束，含版本锁；） ｜ 付费横置获得回合期屏障，按敌我目标门禁验实效与清理。本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ018-1 | BQ018 仲夏欢宴 | [前缀] 灵体 威名 | ✅ 已核查 | BQ018_zhongxiahuanyan.cs | `BqThirdBatchTests` | 正面角色具有实际灵体及威名，赢得实战后只增加一次威名势力。 `SCN-BQ018-SPIRIT-AND-ACTUAL-WEIMING-WIN` |
| BQ018-2 | BQ018 仲夏欢宴 | 进场触发：若有名为精神锚点的牌封印在本方秘社上，目标灵体角色获得［白刀］［黑刀］和屏障直到回合结束。 | ✅ 已核查 | BQ018_zhongxiahuanyan.cs | `BqThirdBatchTests` | 2026-12-06 B2 封印/标志第三批接入（条件谓词「秘社封印有」） ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ019-1 | BQ019 超越极限 | [前缀] 非资产 | ✅ 已核查 | BQ019_chaoyuejixian.cs | `BhThirdBatchTests` | 真实建立资产入口拒绝本卡，仍可走合法快速行动。 `SCN-BQ019-BARRIER-AND-ATTACHED-DESTRUCTION-PROTECTION` |
| BQ019-2 | BQ019 超越极限 | 快速行动：目标本方角色获得屏障直到回合结束。若有附属结附于其上，则本回合中该角色不能被消灭（该角色不会因致命伤害或其他消灭效应而死亡）。 | ✅ 已核查 | BQ019_chaoyuejixian.cs | `BhThirdBatchTests` | 真实快速打出向本方授屏障，有附属才授当回合防消灭。 `SCN-BQ019-BARRIER-AND-ATTACHED-DESTRUCTION-PROTECTION` |
| BQ019-3 | BQ019 超越极限 | 神秘学博弈2。（手牌 | ✅ 已核查 | BQ019_chaoyuejixian.cs | `BhThirdBatchTests` | 和括注同属手牌能力。真实支付两费并弃本卡，双席展示后实际结算隐秘对抗。 `SCN-BQ019-PAID-HAND-MYSTIC-GAMBIT` |
| BQ019-4 | BQ019 超越极限 | 行动2，从你手中弃掉此牌：进行一次隐秘对抗。） | ✅ 已核查 | BQ019_chaoyuejixian.cs | `BhThirdBatchTests` | 和括注同属手牌能力。真实支付两费并弃本卡，双席展示后实际结算隐秘对抗。 `SCN-BQ019-PAID-HAND-MYSTIC-GAMBIT` |
| BQ020-1 | BQ020 夜巡 | [前缀] 【暴露】非资产 | ✅ 已核查 | BQ020_yexun.cs | `MysticGambitBatchTests` | 实际资产资格随本方暴露标志翻转。`codex-bq-new-cards` |
| BQ020-2 | BQ020 夜巡 | 快速行动：将目标本方暗藏者移动到相邻地区，抓一张牌。 | ✅ 已核查 | BQ020_yexun.cs | `MysticGambitBatchTests` | 实卡快速打出、强制相邻地区选择、无相邻时仍抓牌、丢失人物目标时整条失效。`codex-bq-new-cards` |
| BQ020-3 | BQ020 夜巡 | 神秘学博弈2。（手牌 | ✅ 已核查 | BQ020_yexun.cs | `MysticGambitBatchTests` | 此段与括注为同一手牌能力。实际付费弃置本牌，双方展示后正常结算。 `SCN-BQ002-BQ011-BQ020-BQ032-PAID-HAND-MYSTIC-GAMBIT` |
| BQ020-4 | BQ020 夜巡 | 行动2，从你手中弃掉此牌：进行一次隐秘对抗。） | ✅ 已核查 | BQ020_yexun.cs | `MysticGambitBatchTests` | 此段与括注为同一手牌能力。实际付费弃置本牌，双方展示后正常结算。 `SCN-BQ002-BQ011-BQ020-BQ032-PAID-HAND-MYSTIC-GAMBIT` |
| BQ021-1 | BQ021 获取装备 | ➖ 隐秘：+3 | ➖ 非效果 | BQ021_huoquzhuangbei.cs | — | — |
| BQ021-2 | BQ021 获取装备 | [前缀] 非资产 | ✅ 已核查 | BQ021_huoquzhuangbei.cs | `BqFirstBatchATests` | 2026-12-06 B0B1 首批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ021-3 | BQ021 获取装备 | 行动：从你的牌库中寻找一张装备、武器或状态附属牌，展示该牌后置于你的手中，然后洗牌。 | ✅ 已核查 | BQ021_huoquzhuangbei.cs | `BqFirstBatchATests` | 实际付费先选合法装备、武器或状态附属，展示后置入手牌并洗牌。 `SCN-BQ021-PAID-SEARCH-SHOW-ATTACHMENT-TO-HAND` |
| BQ022-1 | BQ022 合金指虎 | [前缀] 结附于目标人类或吸血鬼角色 回收（当受此结附的角色离场时，将该附属移回你的手中） | ✅ 已核查 | BQ022_hejinzhihu.cs | `BqSecondBatchReadyTests` | 2026-12-06 B1-READY 零缺口接入（C-S4 回收对齐 CQ038/BQ110） ｜ 实卡双回收同窗，回应后回手／放弃留墓；死亡及其他离场已有对照。本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ022-2 | BQ022 合金指虎 | 持续：受此结附的角色获得［黑刀］。 | ✅ 已核查 | BQ022_hejinzhihu.cs | `BqSecondBatchReadyTests` | 2026-12-06 B1-READY 零缺口接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ023-1 | BQ023 私人军械库 | [前缀] 结附于本方秘社 | ✅ 已核查 | BQ023_sirenjunxieku.cs | `BqArmoryTests` | 正式打出只允许结附本方秘社。 `SCN-BQ023-FRIENDLY-COUNCIL-AND-QUICK-EQUIPMENT` |
| BQ023-2 | BQ023 私人军械库 | 持续：你可以在【快速】行动的时机打出装备和武器附属。 | ✅ 已核查 | BQ023_sirenjunxieku.cs | `BqArmoryTests` | 正常响应入口可出合格附属。客户端按每席权威快照更新许可，军械库离场后撤除。 `SCN-BQ023-FRIENDLY-COUNCIL-AND-QUICK-EQUIPMENT` |
| BQ023-3 | BQ023 私人军械库 | 行动3，横置：从你的牌库中寻找一张装备或武器牌，展示该牌后将其置于你的手中，然后洗牌。 | ✅ 已核查 | BQ023_sirenjunxieku.cs | `BqArmoryTests` | 实际支付三费及横置，合格物由本人选择，双方先确认展示再入手及洗牌。 `SCN-BQ023-SEARCH-EQUIPMENT-REVEAL-AND-TAKE` |
| BQ024-1 | BQ024 脊椎强殖装甲 | [前缀] 结附于目标人类或吸血鬼角色 | ✅ 已核查 | BQ024_jizhuiqiangzhizhuangjia.cs | `BqEquipmentTests` | 正式结附门禁只接受目标人类或吸血鬼角色。 `SCN-BQ024-ATTACHMENT-EXPOSURE-AND-LIVE-ICON-COUNT` |
| BQ024-2 | BQ024 脊椎强殖装甲 | 进场触发：若本方秘社上没有【暴露】，抓一张牌。 | ✅ 已核查 | BQ024_jizhuiqiangzhizhuangjia.cs | `BqEquipmentTests` | 实卡进场无本方暴露时抓牌，有暴露为对照。 `SCN-BQ024-ATTACHMENT-EXPOSURE-AND-LIVE-ICON-COUNT` |
| BQ024-3 | BQ024 脊椎强殖装甲 | 持续：你每操控一个结附于角色上的附属，受此结附的角色就获得［黑刀］［黑星］和+1防御力。 | ✅ 已核查 | BQ024_jizhuiqiangzhizhuangjia.cs | `BqEquipmentTests` | 按本方实际操控且结附于角色的附属数量实时授黑刀、黑星及防御。 `SCN-BQ024-ATTACHMENT-EXPOSURE-AND-LIVE-ICON-COUNT` |
| BQ024-4 | BQ024 脊椎强殖装甲 | 持续：防止受此结附的角色将受到的创伤。 | ✅ 已核查 | BQ024_jizhuiqiangzhizhuangjia.cs | `BqEquipmentTests` | 实际角色与战斗原语阻止后续创伤，旧创伤保留。受阻时无对应创伤事件。 `SCN-BQ024-PREVENTED-COMBAT-TRAUMA-NO-EVENT-AND-NO-CONVERSION` |
| BQ025-1 | BQ025 百变王牌 | [前缀] 结附于目标角色 | ✅ 已核查 | BQ025_baibianwangpai.cs | `BqHostDeathAttachmentTests` | 真实出牌结附原目标角色，后续响应只关联该宿主。 `SCN-BQ025-HOST-DEATH-TAPPED-REATTACH-AND-VERSION-LOCK` |
| BQ025-2 | BQ025 百变王牌 | 触发：当受此结附的角色死亡时，若百变王牌未横置，则从你的牌库顶开始展示卡牌，直到展示出一张角色牌为止，将该角色放置进场并置于本地区，将百变王牌横置并结附于其上，然后将其余展示的牌洗回牌库。 | ✅ 已核查 | BQ025_baibianwangpai.cs | `BqHostDeathAttachmentTests` | R02 实际宿主死亡后展示至首个角色，真实置入原地区，并用已记录的同批入墓版本横置重结附。对照死时横置、牌库无角色与附属离墓回墓。 `SCN-BQ025-HOST-DEATH-TAPPED-REATTACH-AND-VERSION-LOCK`、`SCN-BQ025-TAPPED-AT-HOST-DEATH-AND-NO-CHARACTER` |
| BQ026-1 | BQ026 吸血蝙蝠群 | [前缀] 公开 | ✅ 已核查 | BQ026_xixuebianfuqun.cs | `BqBatAttachmentTests` | 真实派遣暗藏入口拒绝公开角色。 `SCN-BQ026-ENTRY-ATTACH-VAMPIRES-AND-FOLLOW-HOST` |
| BQ026-2 | BQ026 吸血蝙蝠群 | [前缀] 机动 | ✅ 已核查 | BQ026_xixuebianfuqun.cs | `BqBatAttachmentTests` | 未结附时选择真实机动并实际移动到不同地区。 `SCN-BQ026-UNATTACHED-MANEUVER-AT-PRECOMBAT` |
| BQ026-3 | BQ026 吸血蝙蝠群 | [前缀] 不能被装备结附 | ✅ 已核查 | BQ026_xixuebianfuqun.cs | `BqBatAttachmentTests` | 以角色形态真实在场时，正式装备打出门禁无法指定。 `SCN-BQ026-ENTRY-ATTACH-VAMPIRES-AND-FOLLOW-HOST` |
| BQ026-4 | BQ026 吸血蝙蝠群 | 触发：当吸血蝙蝠群进入一个地区时，你可以将其结附于本地区的目标吸血鬼角色。 | ✅ 已核查 | BQ026_xixuebianfuqun.cs | `BqBatAttachmentTests` | 实际移动进区可选择同区任一方的吸血鬼或放弃，随宿主转移时不重新打开选择。 `SCN-BQ026-ENTRY-ATTACH-VAMPIRES-AND-FOLLOW-HOST` |
| BQ026-5 | BQ026 吸血蝙蝠群 | 持续：若结附于角色上，吸血蝙蝠群不能移动。受此结附的角色不能成为敌方事务牌的目标。 | ✅ 已核查 | BQ026_xixuebianfuqun.cs | `BqBatAttachmentTests` | 附属无法独立移动，正常随宿主移动。实盘交叉验证敌方事务指定被拦，友方事务及敌方非事务能力可按正常规则指定。 `SCN-BQ026-DECLINE-ATTACH-AND-ENEMY-SORCERY-ONLY` |
| BQ027-1 | BQ027 血畜 | ➖ 隐秘：+2 | ➖ 非效果 | BQ027_xuechu.cs | — | — |
| BQ027-2 | BQ027 血畜 | 在本次隐秘对抗后，目标本方吸血鬼饮血1。 | ✅ 已核查 | BQ027_xuechu.cs | `DrinkBloodBatchATests` | 真实参与展示的血畜在对抗后可使合法本方吸血鬼饮血，未展示或敌方目标均不计。 `SCN-BQ027-FINISHED-REAL-DUEL-SHOWN-THRALL-DRINK` |
| BQ027-3 | BQ027 血畜 | 快速行动：牺牲血畜：目标吸血鬼饮血1（将一张本方墓地中或封印在本方秘社上，名为鲜血的牌放置进场并结附于该角色上）。 | ✅ 已核查 | BQ027_xuechu.cs | `DrinkBloodBatchATests` | 真实激活先牺牲自身，可指定敌方吸血鬼并从发动方秘社选血；代价对象不能成为本能力目标。 `bh-bq-draw-reset-20261208b` |
| BQ028-1 | BQ028 水沟鼠群密探 | [前缀] 不能被装备结附 | ✅ 已核查 | BQ028_shuigoushuqunmitan.cs | `BqTacticalEffectsTests` | 实卡禁止装备结附，允许同形态非装备附属。 `bq-tactical-gui-green` |
| BQ028-2 | BQ028 水沟鼠群密探 | 现身触发：检视目标玩家的手牌。你可以选择其中一张附属牌，该玩家弃掉该牌。 | ✅ 已核查 | BQ028_shuigoushuqunmitan.cs | `BqTacticalEffectsTests` | 真实现身锁定目标玩家，私下检视后只可选其中附属，覆盖选择及放弃。 `four-pack-dec08-coordinated-checks` |
| BQ029-1 | BQ029 赤鳞近卫 | 【暴露】非资产 袭击1 额外费用：你可以支付1。 | ✅ 已核查 | BQ029_chilinjinwei.cs | `DrinkBloodBatchATests` | 真实本方暴露影响非资产资格，实际付费现身验证袭击，普通打出可独立选择缴一费。 `SCN-BQ029-BQ031-EXPOSED-ASSET-DENIAL-AND-REAL-STRIKE`、`SCN-BQ029-OPTIONAL-MANA-ACTUALLY-PAID` |
| BQ029-2 | BQ029 赤鳞近卫 | 进场触发：若已支付该牌的额外费用，或本方秘社上有【隐秘】，饮血1（将一张本方墓地中或封印在本方秘社上，名为鲜血的牌放置进场并结附于该角色上）。 | ✅ 已核查 | BQ029_chilinjinwei.cs | `DrinkBloodBatchATests` | 真实打出覆盖多付一费、未加费但有隐秘、两个条件都不满足三支。 `bh-bq-draw-reset-20261208b` |
| BQ030-1 | BQ030 裁定官 | 触发：当一个附属结附于本方角色上时，抓一张牌。 | ✅ 已核查 | BQ030_caidingguan.cs | `BqFourthBatchATests` | 2026-12-06 B3a 接入（OnAttached + AttachHostKind/Relation 筛本方角色；） ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ031-1 | BQ031 雾羽千军 | 【暴露】非资产 袭击1 | ✅ 已核查 | BQ031_wuyuqianjun.cs | `DrinkBloodBatchATests` | 真实本方暴露影响非资产资格，付费现身后实际袭击。 `SCN-BQ029-BQ031-EXPOSED-ASSET-DENIAL-AND-REAL-STRIKE` |
| BQ031-2 | BQ031 雾羽千军 | 触发：当一个附属结附于本方吸血鬼或忍者上时，目标敌方玩家弃一张手牌。该能力每回合只能发动一次。 | ✅ 已核查 | BQ031_wuyuqianjun.cs | `DrinkBloodBatchATests` | 真实结附事件筛宿主阵营、吸血鬼或忍者。敌方实际弃所选手牌，同回合受限并验证重置。 `bh-bq-draw-reset-20261208b` |
| BQ031-3 | BQ031 雾羽千军 | 触发：当你赢得一次隐秘对抗时，饮血1（将一张本方墓地中或封印在本方秘社上，名为鲜血的牌放置进场并结附于该角色上）。 | ✅ 已核查 | BQ031_wuyuqianjun.cs | `DrinkBloodBatchATests` | 赢得真实隐秘对抗后本角色饮血，对方获胜和打平时不触发。 `SCN-BQ031-REAL-SECRET-DUEL-ONLY-WIN-DRINKS-BLOOD` |
| BQ032-1 | BQ032 宴会司仪 | 【暴露】非资产 袭击1 | ✅ 已核查 | BQ032_yanhuisiyi.cs | `DrinkBloodBatchATests` | 真实暴露影响非资产资格，实际付费现身验证袭击。 `SCN-BQ032-EXPOSED-ASSET-AND-PAID-REVEAL-STRIKE` |
| BQ032-2 | BQ032 宴会司仪 | 现身触发：饮血2（将至多两张本方墓地中和/或封印在本方秘社上，名为鲜血的牌放置进场并结附于该角色上）。 | ✅ 已核查 | BQ032_yanhuisiyi.cs | `DrinkBloodBatchATests` | 直接正面进场不饮血，真实现身从墓地及秘社封印同时选两张实际结附。 `bh-bq-draw-reset-20261208b` |
| BQ032-3 | BQ032 宴会司仪 | 神秘学博弈2。（手牌 | ✅ 已核查 | BQ032_yanhuisiyi.cs | `MysticGambitBatchTests` | 此段与括注为同一手牌能力。实际付费弃置本牌，双方展示后正常结算。 `SCN-BQ002-BQ011-BQ020-BQ032-PAID-HAND-MYSTIC-GAMBIT` |
| BQ032-4 | BQ032 宴会司仪 | 行动2，从你手中弃掉此牌：进行一次隐秘对抗。） | ✅ 已核查 | BQ032_yanhuisiyi.cs | `MysticGambitBatchTests` | 此段与括注为同一手牌能力。实际付费弃置本牌，双方展示后正常结算。 `SCN-BQ002-BQ011-BQ020-BQ032-PAID-HAND-MYSTIC-GAMBIT` |
| BQ033-1 | BQ033 热夜之梦 | [前缀] 灵体 额外费用：将一张封印在本方秘社上且名为精神锚点的牌洗入其拥有者的牌库。 | ✅ 已核查 | BQ033_reyezhimeng.cs | `BqTacticalFollowupTests` | 真实打出时仅本方秘社的精神锚点可付费，按拥有者洗回。 `SCN-BQ033-REAL-PLAY-AND-REVEAL-PAY-FRIENDLY-SEAL-RANDOM-DISCARD` |
| BQ033-2 | BQ033 热夜之梦 | 进场触发：目标玩家随机弃一张手牌。 | ✅ 已核查 | BQ033_reyezhimeng.cs | `BqTacticalFollowupTests` | 真实现身后运行目标玩家随机弃牌。 `SCN-BQ033-REAL-PLAY-AND-REVEAL-PAY-FRIENDLY-SEAL-RANDOM-DISCARD` |
| BQ034-1 | BQ034 雾羽弥生 | ➖ 隐秘：+1 | ➖ 非效果 | BQ034_wuyumisheng.cs | — | — |
| BQ034-2 | BQ034 雾羽弥生 | 在本次隐秘对抗后，目标本方吸血鬼饮血1。 | ✅ 已核查 | BQ034_wuyumisheng.cs | `BqTacticalFollowupTests` | 真实展示后选择另一合法本方吸血鬼并实际饮血。 `SCN-BQ034-PLAY-ENTER-AND-SHOWN-VAMPIRE-DRINK` |
| BQ034-3 | BQ034 雾羽弥生 | 进场触发：饮血1（将一张本方墓地中或封印在本方秘社上，名为鲜血的牌放置进场并结附于该角色上）。 | ✅ 已核查 | BQ034_wuyumisheng.cs | `BqTacticalFollowupTests` | 实卡打出进场选择并实际附加鲜血。 `SCN-BQ034-PLAY-ENTER-AND-SHOWN-VAMPIRE-DRINK` |
| BQ034-4 | BQ034 雾羽弥生 | 触发：当一个本方吸血鬼角色成为敌方卡牌的目标时，你可以牺牲一个结附于其上的本方附属，然后终止该卡牌。 | ✅ 已核查 | BQ034_wuyumisheng.cs | `BqTacticalFollowupTests` | 真实敌方卡牌能触发，只能牺牲该宿主身上本方附属。放弃不支付，双方能力不触发。 `SCN-BQ034-REAL-ENEMY-PLAY-SACRIFICE-TARGET-HOST-ATTACHMENT-TO-TERMINATE` |
| BQ035-1 | BQ035 幽冥骑士 | [前缀] 机动 威名 | ✅ 已核查 | BQ035_youmingqishi.cs | `BqFourthBatchATests` | 实战对抗前实际机动，赢得对抗后威名增加一枚势力。 `SCN-BQ035-REAL-MANEUVER-AND-BATTLE-WEIMING` |
| BQ035-2 | BQ035 幽冥骑士 | 持续：所有有名为鲜血的附属结附于其上的本方吸血鬼角色获得机动。 | ✅ 已核查 | BQ035_youmingqishi.cs | `BqFourthBatchATests` | 2026-12-06 B3a 接入（AuraRequiresAttachedFilter 名称:鲜血；） ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ035-3 | BQ035 幽冥骑士 | 持续：所有有装备或武器附属结附于其上的本方吸血鬼角色获得威名。 | ✅ 已核查 | BQ035_youmingqishi.cs | `BqFourthBatchATests` | 2026-12-06 B3a 接入（AuraRequiresAttachedFilter 子类别:装备,武器；） ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ036-1 | BQ036 菲尼克斯 | 现身触发：自你牌库顶的六张牌中寻找任意数量的装备、武器或状态附属牌，将这些牌展示后置于你的手中，将其余牌洗回牌库。 | ✅ 已核查 | BQ036_feinikesi.cs | `BqFourthBatchATests` | 真实付费现身，顶六范围、展示进手及零选回洗。 `SCN-BQ036-PAID-REVEAL-TOP-SIX-SHOW-HAND-OR-ZERO` |
| BQ036-2 | BQ036 菲尼克斯 | 行动1，牺牲一个结附于本方角色上的附属：进行一次隐秘对抗，本次隐秘对抗中你获得+2。 | ✅ 已核查 | BQ036_feinikesi.cs | `BqFourthBatchATests` | 仅牺牲结附在友方宿主的附属，真实对抗获得 +2。 `SCN-BQ036-SACRIFICE-FRIENDLY-HOST-ATTACHMENT-WIN-DUEL` |
| BQ037-1 | BQ037 穿刺公弗拉德三世 | 触发：当另一个本方吸血鬼角色进场时，该角色和穿刺公弗拉德三世饮血1。 | ✅ 已核查 | BQ037_chuancigongfuladesanshi.cs | `DrinkBloodBatchATests` | 另一本方正面吸血鬼进场后两张角色牌分别饮血，验证自身、敌方和暗藏边界。`bh-bq-drink-followup-20261208` |
| BQ037-2 | BQ037 穿刺公弗拉德三世 | 行动1：若目标本方暗藏者的正面是吸血鬼角色，你可以令其现身，该能力每回合只能发动一次。 | ✅ 已核查 | BQ037_chuancigongfuladesanshi.cs | `DrinkBloodBatchATests` | 验证私密筛选、免付费免忠诚、放弃现身与实例回合次数。`bh-bq-drink-followup-20261208` |
| BQ038-1 | BQ038 掠食时刻 | [前缀] 结附于本方秘社 | ✅ 已核查 | BQ038_lveshishike.cs | `BqTacticalFollowupTests` | 实卡打出结附本方秘社，拒绝敌方秘社。 `SCN-BQ038-COUNCIL-ATTACHMENT-DRINKS-ON-TWO-SEPARATE-STRIKE-ENTRIES` |
| BQ038-2 | BQ038 掠食时刻 | 触发：每当一个本方角色袭击时，你可以令其饮血1（将一张本方墓地中或封印在本方秘社上，名为鲜血的牌放置进场并结附于该角色上）。 | ✅ 已核查 | BQ038_lveshishike.cs | `BqTacticalFollowupTests` | 两个独立真实袭击分别为对应本方角色提供饮血并结附鲜血。 `SCN-BQ038-COUNCIL-ATTACHMENT-DRINKS-ON-TWO-SEPARATE-STRIKE-ENTRIES` |
| BQ038-3 | BQ038 掠食时刻 | 触发：在进行隐秘对抗时，你所展示的牌获得+X，X等于结附有装备、武器或状态附属牌的本方角色数量。 | ✅ 已核查 | BQ038_lveshishike.cs | `BqTacticalFollowupTests` | 真实隐秘对抗按装备、武器或状态附属的本方宿主数加值，同一宿主只计一次。 `SCN-BQ038-LIVE-DUEL-COUNTS-EQUIPPED-FRIENDLY-HOSTS-ONCE` |
| BQ039-1 | BQ039 恫吓之瞳 | [前缀] 结附于目标角色 | ✅ 已核查 | BQ039_donghezhitong.cs | `BqNewCardTests` | 真实支付后结附目标角色，地区误作宿主在支付前拒绝，混合结附保留原行为。 `codex-bq-core-opening-and-cards-r2` |
| BQ039-2 | BQ039 恫吓之瞳 | 触发：当你赢得受此结附的角色所参与的战斗对抗时，目标敌方玩家弃一张手牌。 | ✅ 已核查 | BQ039_donghezhitong.cs | `BqNewCardTests` | 实际战斗获胜时宿主须参与。异区和横置宿主不触发，实际选择敌方席位，由其弃非首张手牌。 `codex-bq-core-opening-and-cards-r2` |
| BQ039-3 | BQ039 恫吓之瞳 | 神秘学博弈2。（手牌 | ✅ 已核查 | BQ039_donghezhitong.cs | `BqNewCardTests` | 同后续括注为一条手牌能力。真实手牌入口支付并弃本卡，两席选牌后实际结算。`SCN-BQ039-HAND-GAMBIT` |
| BQ039-4 | BQ039 恫吓之瞳 | 行动2，从你手中弃掉此牌：进行一次隐秘对抗。） | ✅ 已核查 | BQ039_donghezhitong.cs | `BqNewCardTests` | 同前一行为一条手牌能力。实际支付二费并弃自身，隐秘对抗展示牌回各自库底。 `SCN-BQ039-HAND-GAMBIT` |
| BQ040-1 | BQ040 鲜血 | [前缀] 结附于目标吸血鬼角色 | ✅ 已核查 | BQ040_xianxue.cs | `BqFirstBatchATests` | 2026-12-06 B0B1 首批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ040-2 | BQ040 鲜血 | 持续：受此结附的角色获得+1防御力和［黑刀］。 | ✅ 已核查 | BQ040_xianxue.cs | `BqFirstBatchATests` | 2026-12-06 B0B1 首批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ041-1 | BQ041 欢宴 | [前缀] 撤回 结附于目标地区 | ✅ 已核查 | BQ041_huanyan.cs | `BqTacticalFollowupTests` | 实际打出结附选定地区，地区真实赢取后撤回。 `SCN-BQ041-FRIENDLY-LOCAL-BLOOD-ENEMY-PAYS-OR-DISCARDS-AND-WITHDRAW` |
| BQ041-2 | BQ041 欢宴 | 触发：每当一个名为鲜血的附属结附于本地区的本方角色上时，除非目标敌方玩家支付2，否则令其弃一张手牌。 能力图标：［黑星］ | ✅ 已核查 | BQ041_huanyan.cs | `BqTacticalFollowupTests` | 本地区本方角色真实结附鲜血才触发，敌方可实付两费或实弃手牌。 `SCN-BQ041-FRIENDLY-LOCAL-BLOOD-ENEMY-PAYS-OR-DISCARDS-AND-WITHDRAW` |
| BQ042-1 | BQ042 矛盾体 | 【隐秘】灵体 时间标志1 | ✅ 已核查 | BQ042_maodunti.cs | `BqFirstBatchATests` | 2026-12-06 B0B1 首批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ042-2 | BQ042 矛盾体 | 行动，自矛盾体上移除一个时间标志：消灭目标结附于本地区或秘社上的附属。该能力每回合只能发动一次。 | ✅ 已核查 | BQ042_maodunti.cs | `BqFirstBatchATests` | 2026-12-06 B0B1 首批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ043-1 | BQ043 繁荣者伊森哈德 | 进场触发：从你的牌库中寻找一张任务牌，洗牌后展示该牌并将其置于你的牌库顶。 | ✅ 已核查 | BQ043_fanrongzheyisenhade.cs | `BqCoreAreaTests` | 真实进场仅检索任务牌，先洗牌再展示并放在当前牌库顶。 `codex-bq043-tk010-core-chain-v5` |
| BQ043-2 | BQ043 繁荣者伊森哈德 | 触发：当你赢得一个任务地区时，抓一张牌，并获得1【名誉点】。 【核心】在随机地区生成一个触手指示物角色。 | ✅ 已核查 | BQ043_fanrongzheyisenhade.cs | `BqCoreAreaTests` | 真实赢取任务后抓牌及获得名誉。核心能力通过实际命令调用，在随机地区生成真实触手。 `codex-bq043-tk010-core-chain-v5` |
| BQ044-1 | BQ044 夷灭者厄贝尼亚 | 触发：当你牺牲一个角色时，你可以支付3，若你如此做，敌方玩家牺牲一个角色或附属。本方秘社上每有一个失控标志，你可以少支付1。 【核心】牺牲一个角色，抓一张牌，遏制1。 | ✅ 已核查 | BQ044_yimiezheebeiniya.cs | `BqCoreAreaTests` | 覆盖真实牺牲、失控报价、敌方实选牺牲，及命令跨区调用核心后牺牲、抓牌与遏制。 `SCN-BQ044-REAL-SACRIFICE-FEE-AND-OPPONENT-OPTIONS`、`SCN-BQ044-CORE-REAL-SACRIFICE-DRAW-AND-CURB` |
| BQ045-1 | BQ045 追踪者赫卡忒 | [前缀] 【隐秘】护盾1 | ✅ 已核查 | BQ045_zhuizongzhehekate.cs | `BqCoreAreaTests` | 本方隐秘激活进场盾，实卡敌方指定后消费并保护，敌方隐秘不满足条件。 `SCN-BQ045-CONDITIONAL-SHIELD-PROTECTS-ACTUAL-TARGET` |
| BQ045-2 | BQ045 追踪者赫卡忒 | 行动，2，横置一个本方触手角色：消灭其上有锁定标志的角色或暗藏者，你获得1【名誉点】。 【核心】在目标角色或暗藏者上放置一个锁定标志。遏制1。 | ✅ 已核查 | BQ045_zhuizongzhehekate.cs | `BqCoreAreaTests` | 实际命令核心可锁定暗藏者并遏制，实际行动选本方未横置触手、付二费，消灭锁定目标并添加名誉。 `SCN-BQ045-CORE-TARGETS-COVERT-AND-CURBS`、`SCN-BQ045-ACTIVATION-TAPS-ONLY-UNTAPPED-FRIENDLY-TENTACLE` |
| BQ046-1 | BQ046 探巡者莫佳娜 | 行动，支付1【名誉点】：将你牌库底的一张牌置于手中。该能力每回合只能发动一次。 | ✅ 已核查 | BQ046_tanxunzhemojiana.cs | `BqCoreAreaTests` | 真付一点名誉取本方牌库底，普通费用不足以代付，实际同回合再发动被拒。 `codex-bq-bh-ms-core-production-v4` |
| BQ046-2 | BQ046 探巡者莫佳娜 | [前缀] 【核心】预测3。 | ✅ 已核查 | BQ046_tanxunzhemojiana.cs | `BqCoreAreaTests` | 由 BQ048 触发正式核心能力，锁定所选核心实例。核心区与墓地均实际预测三张。 `codex-bq-bh-ms-core-production-v4` |
| BQ047-1 | BQ047 灭世魔 | ➖ 隐秘：+3 | ➖ 非效果 | BQ047_mieshimo.cs | — | — |
| BQ047-2 | BQ047 灭世魔 | 传闻 杀伤1 | ✅ 已核查 | BQ047_mieshimo.cs | `BqCoreAreaTests` | 真实手牌传闻与在场杀伤一通过。 `SCN-BQ047-FAMOUS-FROM-HAND-AND-PRINTED-KILL-ONE` |
| BQ047-3 | BQ047 灭世魔 | 进场强制触发：毁灭本地区。若本方秘社为末日钟，则每位玩家各牺牲四个资产。 | ✅ 已核查 | BQ047_mieshimo.cs | `BqCoreAreaTests` | 真实进场毁灭本地区。持末日钟时由先手起每席各选一整个四资产牺牲批次。 `SCN-BQ047-R05-DESTROY-AREA-EACH-SEAT-SELECTS-ONE-SACRIFICE-BATCH` |
| BQ048-1 | BQ048 位格压迫 | 快速行动：选择一项： ·重置本方核心角色，并在其上放置一个［黑刀］能力图标标志。 ·对本方核心角色或触手角色所在地区的目标角色造成1点伤害。 ·发动一次【核心】能力。 | ✅ 已核查 | BQ048_weigeyapo.cs | `BqCoreAreaTests` | 快速打出验证三个模式各自对象。实际核心重置并加黑刀、本方核心或触手区域伤害筛选、跨区调用核心。 `codex-bq-bh-ms-core-production-v4` |
| BQ049-1 | BQ049 吞噬蔓延 | 快速行动：选择一项： ·牺牲一个角色，你获得4【名誉点】。 ·本方核心角色和触手角色获得机动直到回合结束。你获得1【名誉点】。 ·在目标地区生成一个触手指示物角色。若该地区是本方任务地区，在该地区上放置一个本方势力标志。 | ✅ 已核查 | BQ049_tunshimanyan.cs | `BqCoreAreaTests` | 三个实际模式均验证，势力标志只放本方任务地区。 `SCN-BQ049-THREE-MODES-AND-FRIENDLY-TASK-MARK-ONLY` |
| BQ050-1 | BQ050 破坏欲 | ➖ 修格斯秘社限定 | ➖ 非效果 | BQ050_pohuaiyu.cs | `BqCoreAreaTests` | 构筑限定独立核查，实际房间接受修格斯，拒绝其他秘社。 `SCN-A12-PRINTED-SHOGGOTH-COUNCIL-REQUIRED` |
| BQ050-2 | BQ050 破坏欲 | [前缀] 【暴露】非资产 | ✅ 已核查 | BQ050_pohuaiyu.cs | `BqCoreAreaTests` | 真实资产入口随本方秘社暴露标志开关。 `SCN-BQ050-EXPOSED-ONLY-NON-ASSET-AND-REGISTERED-CORE-DISCOUNT` |
| BQ050-3 | BQ050 破坏欲 | 额外费用：若你操控本方核心角色，打出破坏欲的费用减少3。 | ✅ 已核查 | BQ050_pohuaiyu.cs | `BqCoreAreaTests` | 实际核心形态控制费用报价，真实手牌打出支付减免后的费用。 `SCN-BQ050-EXPOSED-ONLY-NON-ASSET-AND-REGISTERED-CORE-DISCOUNT` |
| BQ050-4 | BQ050 破坏欲 | 行动：选择一项或多项： ·对目标角色造成1点伤害。 ·消灭结附于敌方秘社的目标附属。 | ✅ 已核查 | BQ050_pohuaiyu.cs | `BqCoreAreaTests` | R71 正式入口统一选完目标后付费。反序勾选仍按印刷顺序，入栈后任一目标失效不阻塞另一项。 `SCN-R71-BQ050-CANCEL-OR-STALE-REPLY-ABORTS-ENTIRE-DECLARATION`、`SCN-R71-BQ050-PRINTED-ORDER-AND-INDEPENDENT-LOCKED-TARGETS` |
| BQ051-1 | BQ051 大暴走 | ➖ 修格斯秘社限定 | ➖ 非效果 | BQ051_dabaozou.cs | `BqCoreAreaTests` | 构筑限定独立核查，实际房间接受修格斯，拒绝其他秘社。 `SCN-A12-PRINTED-SHOGGOTH-COUNCIL-REQUIRED` |
| BQ051-2 | BQ051 大暴走 | 行动：消灭本方核心角色和触手角色所在地区上的所有非核心角色和暗藏者。在本方秘社上放置若干个失控标志直到其数量为三个。 | ✅ 已核查 | BQ051_dabaozou.cs | `BqCoreAreaTests` | 实际群体消灭本方核心或触手所在地区的所有非核心正面角色和暗藏者，并将失控补到三枚。 `SCN-BQ051-CORE-TENTACLE-AREAS-MASS-DESTROY-AND-RUNAWAY-TO-THREE` |
| BQ052-1 | BQ052 伊波·纳契的疯狂词典 | [前缀] 结附于本方秘社 | ✅ 已核查 | BQ052_yibonaqidefengkuangcidian.cs | `BqCoreAreaTests` | 实卡结附本方秘社。 `SCN-BQ052-PREPARE-GENERATES-RANDOM-TENTACLE-AND-CONDITIONAL-POWER` |
| BQ052-2 | BQ052 伊波·纳契的疯狂词典 | 准备步骤触发：在随机地区上生成一个触手指示物角色。 | ✅ 已核查 | BQ052_yibonaqidefengkuangcidian.cs | `BqCoreAreaTests` | 实际准备步骤收集触发，随机合法地区生成本方触手。 `SCN-BQ052-PREPARE-GENERATES-RANDOM-TENTACLE-AND-CONDITIONAL-POWER` |
| BQ052-3 | BQ052 伊波·纳契的疯狂词典 | 持续：若本方核心角色在场上，或本方秘社上有【隐秘】，则所有本方触手角色获得［黑星］。 | ✅ 已核查 | BQ052_yibonaqidefengkuangcidian.cs | `BqCoreAreaTests` | 实际核心在场或本方隐秘任一成立即授本方触手黑星，两项同时成立时仍只授一个。 `SCN-BQ052-PREPARE-GENERATES-RANDOM-TENTACLE-AND-CONDITIONAL-POWER` |
| BQ052-4 | BQ052 伊波·纳契的疯狂词典 | 行动，牺牲三个本方触手角色：将本方核心角色从核心区放置进场并置于随机地区。 | ✅ 已核查 | BQ052_yibonaqidefengkuangcidian.cs | `BqCoreAreaTests` | 真实入口要求足三名本方触手，入栈前实付牺牲，结算随机置入核心并保留休整数。 `SCN-BQ052-THREE-REAL-TENTACLES-PAY-FOR-RANDOM-CORE-PLACEMENT` |
| BQ053-1 | BQ053 老看守 | [前缀] 公开 | ✅ 已核查 | BQ053_laokanshou.cs | `BqCoreAreaTests` | 正式派遣暗藏时拒绝公开角色，正常出场通过。 `SCN-BQ053-PUBLIC-AUTHORITATIVE-COVERT-REJECTION-AND-GUARD-ONE` |
| BQ053-2 | BQ053 老看守 | 护卫1 | ✅ 已核查 | BQ053_laokanshou.cs | `BqCoreAreaTests` | 正常进场后实际具有护卫一。 `SCN-BQ053-PUBLIC-AUTHORITATIVE-COVERT-REJECTION-AND-GUARD-ONE` |
| BQ053-3 | BQ053 老看守 | 进场触发， | ✅ 已核查 | BQ053_laokanshou.cs | `BqThirdBatchTests` | 2026-12-06 B2 封印/标志第三批接入（RemoveCounterFromCouncilSet 放行一般标志） ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ053-4 | BQ053 老看守 | 离场触发：从本方秘社上移除一个失控标志。 | ✅ 已核查 | BQ053_laokanshou.cs | `BqThirdBatchTests` | 2026-12-06 B2 封印/标志第三批接入（OnCardLeft + EventCardMustBeSelf） ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ054-1 | BQ054 沙地特种兵 | 进场触发：横置本地区的目标暗藏者。 手牌 | ✅ 已核查 | BQ054_shaditezhongbing.cs | `BqFirstBatchATests` | 2026-12-06 B0B1 首批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ054-2 | BQ054 沙地特种兵 | 触发：当你从手中弃掉沙地特种兵时，你可以在目标角色或暗藏者上放置一个锁定标志。 | ✅ 已核查 | BQ054_shaditezhongbing.cs | `BqFirstBatchATests` | 2026-12-06 B0B1 首批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ055-1 | BQ055 研究员戴维斯 | [前缀] 公开 | ✅ 已核查 | BQ055_yanjiuyuandaiweisi.cs | `BqTacticalEffectsTests` | 真实暗藏入口拒绝公开角色。 `SCN-BQ055-PUBLIC-AND-CORE-PAID-CHANNELS` |
| BQ055-2 | BQ055 研究员戴维斯 | 持续：打出或付费现身本方核心角色的费用减少1。 | ✅ 已核查 | BQ055_yanjiuyuandaiweisi.cs | `BqTacticalEffectsTests` | 核心区正常打出和场上付费现身均按真实核心减费，同印刷牌的其他实例不减。 `SCN-BQ055-PUBLIC-AND-CORE-PAID-CHANNELS` |
| BQ055-3 | BQ055 研究员戴维斯 | 持续：在进行隐秘对抗时，若本方核心角色在场，你所展示的牌获得+3。 | ✅ 已核查 | BQ055_yanjiuyuandaiweisi.cs | `BqTacticalEffectsTests` | 实际隐秘对抗验证核心在场时本方加三，覆盖跨地区、支付席与离场对照。 `SCN-BQ055-SECRET-DUEL-PLUS-THREE-ONLY-WITH-CORE-IN-PLAY` |
| BQ056-1 | BQ056 便衣警探 | 持续：若本地区有具有锁定标志的敌方角色或暗藏者，便衣警探获得［白眼］。 | ✅ 已核查 | BQ056_bianyijingtan.cs | `BqCoreAreaTests` | 实际只按本地区有锁定标志的敌方角色或暗藏者启用白眼。 `SCN-BQ056-LOCAL-ENEMY-LOCKED-CHARACTER-OR-COVERT-GRANTS-WHITE-EYE` |
| BQ056-2 | BQ056 便衣警探 | 触发：当本方核心角色进场时，在目标角色或暗藏者上放置一个锁定标志，然后遏制1。 | ✅ 已核查 | BQ056_bianyijingtan.cs | `BqCoreAreaTests` | 本方真实核心进场收集，选实际合法角色或暗藏者加锁，再遏制一点。 `SCN-BQ056-TRUE-CORE-ENTRY-LOCKS-AND-CURBS` |
| BQ057-1 | BQ057 皮特·冈萨雷斯 | [前缀] 公开 | ✅ 已核查 | BQ057_pitegangsaleisi.cs | `BqTacticalEffectsTests` | 真实暗藏派遣入口拒绝公开角色。 `bq-tactical-gui-green` |
| BQ057-2 | BQ057 皮特·冈萨雷斯 | [前缀] 撤回 | ✅ 已核查 | BQ057_pitegangsaleisi.cs | `BqTacticalEffectsTests` | 本方赢取地区时，实卡按撤回回本方手牌。 `bq-tactical-gui-green` |
| BQ057-3 | BQ057 皮特·冈萨雷斯 | 触发：当敌方玩家打出一张附属牌时，除非他额外支付2，否则你可以抓一张牌。 资产区 | ✅ 已核查 | BQ057_pitegangsaleisi.cs | `BqTacticalEffectsTests` | 敌方真实打出附属触发，覆盖有能力支付、已付、无力支付及本方选择不抓。 `bq-tactical-gui-green` |
| BQ057-4 | BQ057 皮特·冈萨雷斯 | 行动，支付3【名誉点】：将皮特·冈萨雷斯从本方资产区放置进场并置于目标地区。 | ✅ 已核查 | BQ057_pitegangsaleisi.cs | `BqTacticalEffectsTests` / `BqAssetActionGuiTests` | 权威资产区发动及真实客户端双击，验取消零支付、横置仍可得费、确认地区支付三名誉再进场。 `bq-tactical-gui-green` |
| BQ058-1 | BQ058 控制小组 | 进场触发：从你的牌库中寻找一张任务牌，展示该牌后置于你的手中，然后洗牌。 | ✅ 已核查 | BQ058_kongzhixiaozu.cs | `BqCoreAreaTests` | 进场搜索真实任务，公开展示进手并洗牌。 `SCN-BQ058-REAL-TASK-SEARCH-REVEAL-HAND-AND-SHUFFLE` |
| BQ058-2 | BQ058 控制小组 | 触发：当你赢得一个地区时，你可以将位于该地区的本方核心角色移动至相邻地区，而非置于牌库底。 | ✅ 已核查 | BQ058_kongzhixiaozu.cs | `BqCoreAreaTests` | 地区赢取的正式清理中可移动真实核心，覆盖同模版非核心。 `SCN-BQ058-ONLY-REGISTERED-CORE-AURA-AND-WIN-RETURN-REPLACEMENT` |
| BQ058-3 | BQ058 控制小组 | 持续：本方核心角色获得［黑眼］［黑刀］和机动。 | ✅ 已核查 | BQ058_kongzhixiaozu.cs | `BqCoreAreaTests` | 持续赋予登记核心三种关键字，同模版非核心不获得。 `SCN-BQ058-ONLY-REGISTERED-CORE-AURA-AND-WIN-RETURN-REPLACEMENT` |
| BQ059-1 | BQ059 伊尔级战斗集群 | [前缀] 公开 杀伤4 | ✅ 已核查 | BQ059_yierjizhandoujiqun.cs | `BqTacticalEffectsTests` | 生产暗藏派遣拦截公开角色，实卡验证杀伤4。 `SCN-BQ059-PUBLIC-COMBAT-AND-LOCAL-WITHDRAWAL` |
| BQ059-2 | BQ059 伊尔级战斗集群 | 护卫4 | ✅ 已核查 | BQ059_yierjizhandoujiqun.cs | `BqTacticalEffectsTests` | 实际进场的护卫4参与正式战斗分配校验。 `SCN-BQ059-PUBLIC-COMBAT-AND-LOCAL-WITHDRAWAL` |
| BQ059-3 | BQ059 伊尔级战斗集群 | 护盾2 | ✅ 已核查 | BQ059_yierjizhandoujiqun.cs | `BqTacticalEffectsTests` | 真实进场二护盾。敌方显式能力扣一并终止，对照友方及范围不扣。 `bq-tactical-gui-green` |
| BQ059-4 | BQ059 伊尔级战斗集群 | 快速行动X，横置：从你的牌库中寻找一张印刷费用为X的士兵、工程师或机械角色牌，将其放置进场并置于本地区，然后洗牌。 | ✅ 已核查 | BQ059_yierjizhandoujiqun.cs | `BqTacticalEffectsTests` | 正式快速声明选择 X 并实付横置，检索符合印刷费用及类别的实卡，置入本地区后洗牌。 `SCN-BQ059-PAID-X-PRINTED-COST-AND-LOCAL-ENTRY` |
| BQ059-5 | BQ059 伊尔级战斗集群 | 持续：本地区的所有本方角色获得撤回。 | ✅ 已核查 | BQ059_yierjizhandoujiqun.cs | `BqTacticalEffectsTests` | 本区本方角色按实际来源获得撤回，其他地区保持原状态。 `SCN-BQ059-PUBLIC-COMBAT-AND-LOCAL-WITHDRAWAL` |
| BQ060-1 | BQ060 裂变 | ➖ 修格斯秘社限定 | ➖ 非效果 | BQ060_liebian.cs | `BqCoreAreaTests` | 构筑限定独立核查，实际房间接受修格斯，拒绝其他秘社。 `SCN-A12-PRINTED-SHOGGOTH-COUNCIL-REQUIRED` |
| BQ060-2 | BQ060 裂变 | 快速行动：选择一项： ·在本方核心角色上放置一个护盾标志。 ·进行一次隐秘对抗。 ·在目标地区生成一个触手指示物角色。 | ✅ 已核查 | BQ060_liebian.cs | `BqCoreAreaTests` | 实际选定三个模式，分别验证真实核心置盾、双席隐秘对抗和目标地区生成触手。 `SCN-BQ060-THREE-MODES-CORE-SHIELD-DUEL-AND-TENTACLE` |
| BQ061-1 | BQ061 钻研故纸堆 | ➖ 隐秘：+6 | ➖ 非效果 | BQ061_zuanyanguzhidui.cs | — | — |
| BQ061-2 | BQ061 钻研故纸堆 | 行动：将你墓地中的目标计划、任务或命令牌置于你的手中。 | ✅ 已核查 | BQ061_zuanyanguzhidui.cs | `BqFirstBatchATests` | 2026-12-06 B0B1 首批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ062-1 | BQ062 信息灌注 | 行动：选择一项： ·在本方核心角色或触手角色上放置一个［黑眼］能力图标标志。预测2。 ·在目标角色或暗藏者上放置一个锁定标志。抓一张牌。 ·进行一次隐秘对抗，在本次隐秘对抗中你所展示的命令牌获得+4。 | ✅ 已核查 | BQ062_xinxiguanzhu.cs | `BqCoreAreaTests` | 真实目标选择、标志和预测、锁定抓牌、实际隐秘对抗的命令牌加值均验证。 `SCN-BQ062-REAL-TARGETS-PREDICT-LOCK-DRAW-AND-DUEL-COMMAND-BONUS` |
| BQ063-1 | BQ063 神话威严 | ➖ 修格斯秘社限定 | ➖ 非效果 | BQ063_shenhuaweiyan.cs | `BqCoreAreaTests` | 构筑限定独立核查，实际房间接受修格斯，拒绝其他秘社。 `SCN-A12-PRINTED-SHOGGOTH-COUNCIL-REQUIRED` |
| BQ063-2 | BQ063 神话威严 | 行动：选择一项： ·将所有本方核心角色和触手角色所在地区的角色翻面为暗藏者。遏制1。 ·将所有本方核心角色和触手角色所在地区的暗藏者移回其拥有者手上。遏制1。 ·发动两次【核心】能力。遏制1。 | ✅ 已核查 | BQ063_shenhuaweiyan.cs | `BqCoreAreaTests` | R68 与 R75 验证两个地区模式，以及入栈快照的两次独立调用。第一次未能发动仍尝试第二次，两次均失败时仍执行本牌遏制。 `SCN-Q04-BQ063-FAILED-FIRST-CORE-TRIES-SECOND-AND-CURBS`、`SCN-Q04-BQ063-NO-CORE-TARGETS-ONLY-COMMAND-CURBS`、`SCN-R68-BQ063-TWO-DECLARED-CORE-INVOCATIONS-SURVIVE-REAL-REPLACEMENT` |
| BQ064-1 | BQ064 提取样本 | ➖ 隐秘：+4 | ➖ 非效果 | BQ064_tiquyangben.cs | — | — |
| BQ064-2 | BQ064 提取样本 | 行动：从本方秘社上移除所有失控标志。每有一个标志因此被移除，就抓一张牌。 | ✅ 已核查 | BQ064_tiquyangben.cs | `BqThirdBatchTests` | 2026-12-06 B2 封印/标志第三批接入（RemoveCounterFromCouncilSet 全部 + 上一条动作数量） ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ065-1 | BQ065 计划：修格斯 | [前缀] 结附于本方秘社 | ✅ 已核查 | BQ065_jihuaxiugesi.cs | `BqCoreAreaTests` | 真实打出结附至本方秘社。 `SCN-BQ065-SECRET-PLAN-FRIENDLY-COUNCIL-AND-PRINTED-COST-ADVANCE` |
| BQ065-2 | BQ065 计划：修格斯 | [前缀] 【隐秘】秘密计划 | ✅ 已核查 | BQ065_jihuaxiugesi.cs | `BqCoreAreaTests` | 真实打出保持秘密计划的隐秘状态。 `SCN-BQ065-SECRET-PLAN-FRIENDLY-COUNCIL-AND-PRINTED-COST-ADVANCE` |
| BQ065-3 | BQ065 计划：修格斯 | 可推进 | ✅ 已核查 | BQ065_jihuaxiugesi.cs | `BqCoreAreaTests` | 以核心的印刷费用为目标推进次数。 `SCN-BQ065-SECRET-PLAN-FRIENDLY-COUNCIL-AND-PRINTED-COST-ADVANCE` |
| BQ065-4 | BQ065 计划：修格斯 | 强制触发：达成推进X时，牺牲计划：修格斯，将你的副名称为修格斯的核心角色从本方核心区放置进场并置于目标地区，你可以在该角色上额外放置一个护盾标志。X等于该角色牌的印刷费用。 | ✅ 已核查 | BQ065_jihuaxiugesi.cs | `BqCoreAreaTests` | 响应中跨实际核心替换保留区域横置，覆盖原计划失效、核心离座和可选护盾。 `SCN-BQ065-RESPONSE-REPLACES-CORE-AND-PRESERVES-SEAT-REST`、`SCN-BQ065-SOURCE-LOST-OR-CORE-OFF-SEAT-AND-OPTIONAL-SHIELD` |
| BQ066-1 | BQ066 接头线人 | 修格斯秘社限定 结附于本方秘社 | ✅ 已核查 | BQ066_jietouxianren.cs | `BqCoreAreaTests` | 房间真实校验构筑限定，实际结附本方秘社。 `SCN-A12-PRINTED-SHOGGOTH-COUNCIL-REQUIRED`、`SCN-BQ066-SEARCH-ACTUAL-TASK-DEPLOY-AND-SHUFFLE` |
| BQ066-2 | BQ066 接头线人 | 进场触发：从你的牌库中寻找一张任务牌，将该牌放置进场，然后洗牌。 | ✅ 已核查 | BQ066_jietouxianren.cs | `BqCoreAreaTests` | 实际进场查询任务牌，原实例真实部署为地区后才洗牌。 `SCN-BQ066-SEARCH-ACTUAL-TASK-DEPLOY-AND-SHUFFLE` |
| BQ066-3 | BQ066 接头线人 | 强制触发：当本方核心角色进入一个任务地区时，牺牲接头线人，在该地区上放置一个本方势力标志。 | ✅ 已核查 | BQ066_jietouxianren.cs | `BqCoreAreaTests` | 真实核心进入任务地区时实付牺牲并在原地区放势力，进入普通区或普通同副名角色进入不触发。 `SCN-BQ066-ACTUAL-CORE-ENTERS-TASK-SACRIFICE-AND-MARK` |
| BQ067-1 | BQ067 拟态 | [前缀] 结附于本方秘社 | ✅ 已核查 | BQ067_nitai.cs | `BqCoreAreaTests` | 真实打出拒绝敌方秘社，实际结附本方秘社。 `SCN-BQ067-FRIENDLY-COUNCIL-CORE-DEFENSE-PER-REST` |
| BQ067-2 | BQ067 拟态 | 持续：本方核心角色获得+1防御力，然后本方核心区每有一个休整标志，就额外获得+1防御力。 | ✅ 已核查 | BQ067_nitai.cs | `BqCoreAreaTests` | 按真实核心身份授予，休整增减即时调整防御，同副名普通实例保持原读数。 `SCN-BQ067-FRIENDLY-COUNCIL-CORE-DEFENSE-PER-REST` |
| BQ067-3 | BQ067 拟态 | 快速行动，支付1【名誉点】，牺牲拟态：本方核心角色获得屏障直到回合结束。 | ✅ 已核查 | BQ067_nitai.cs | `BqCoreAreaTests` | 声明时实扣名誉、牺牲并撤销原光环，真实结算给本方核心屏障，回合末到期。 `SCN-BQ067-RENOWN-AND-SACRIFICE-FUND-TEMPORARY-CORE-BARRIER` |
| BQ068-1 | BQ068 易洛魁遗族祭司 | 触发：当一个本方角色死亡时，预测1。 | ✅ 已核查 | BQ068_yiluokuiyizujisi.cs | `BqFirstBatchATests` | 2026-12-06 B0B1 首批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ068-2 | BQ068 易洛魁遗族祭司 | 快速行动，横置，将本方墓地中的一张角色牌置于你的牌库底：本回合中，下一次隐秘对抗时你所展示的牌获得+1。 | ✅ 已核查 | BQ068_yiluokuiyizujisi.cs | `BqFirstBatchATests` | 实际支付横置及本方墓地角色置底费用，第一次隐秘对抗加一并判胜，下一次已消费且实际平局。 `SCN-BQ068-PAID-GRAVEYARD-COST-BONUS-CONSUMED-BY-FIRST-DUEL` |
| BQ069-1 | BQ069 忠心猎犬 | [前缀] 不能被装备结附 | ✅ 已核查 | BQ069_zhongxinliequan.cs | `BqTacticalEffectsTests` | 权威结附资格拒绝装备，其他类别附属依法可结附。 `bq007-bq069-green` |
| BQ069-2 | BQ069 忠心猎犬 | 护卫1 | ✅ 已核查 | BQ069_zhongxinliequan.cs | `BqTacticalEffectsTests` | 真实角色实例具护卫一。 `bq007-bq069-green` |
| BQ069-3 | BQ069 忠心猎犬 | 快速行动1，横置，牺牲忠心猎犬：若堆叠中的目标卡牌或能力以本方角色为目标，则终止之。 | ✅ 已核查 | BQ069_zhongxinliequan.cs | `BqTacticalEffectsTests` | 真实响应选定卡牌或能力条目，缴费横置并牺牲。只终止选中条目，验证多个候选、无关对照以及原以自身为目标。 `bq007-bq069-green` |
| BQ070-1 | BQ070 默温的无尽藏书 | [前缀] 灵体 | ✅ 已核查 | BQ070_mowendewujincangshu.cs | `BqTacticalFollowupTests` | 真实打出后具备灵体。 `SCN-BQ070-REAL-FRIENDLY-SEAL-TRANSFER-AND-SHUFFLE-COST-FLICKER` |
| BQ070-2 | BQ070 默温的无尽藏书 | 进场触发：选择封印在本方秘社上的目标牌，将该牌封印在默温的无尽藏书上。 | ✅ 已核查 | BQ070_mowendewujincangshu.cs | `BqTacticalFollowupTests` | 真实进场只从本方秘社转移封印到本牌。 `SCN-BQ070-REAL-FRIENDLY-SEAL-TRANSFER-AND-SHUFFLE-COST-FLICKER` |
| BQ070-3 | BQ070 默温的无尽藏书 | 快速行动，将一张封印在本方秘社上且名为精神锚点的牌洗入其拥有者的牌库：闪烁。 | ✅ 已核查 | BQ070_mowendewujincangshu.cs | `BqTacticalFollowupTests` | 实际归还合法锚点至拥有者牌库，随后闪烁。 `SCN-BQ070-REAL-FRIENDLY-SEAL-TRANSFER-AND-SHUFFLE-COST-FLICKER` |
| BQ071-1 | BQ071 老迈的考古学家 | [前缀] 公开 | ✅ 已核查 | BQ071_laomaidekaoguxuejia.cs | `BqTacticalFollowupTests` | 实际秘密派遣入口拒绝公开的此手牌。 `SCN-BQ071-SACRIFICE-LOCKS-ONE-DEATH-AT-ORIGINAL-AREA-AND-VERSION` |
| BQ071-2 | BQ071 老迈的考古学家 | 快速行动，牺牲老迈的考古学家：选择目标角色，本回合当该角色死亡时，将其移回场上，置于其之前所在的地区并横置。 | ✅ 已核查 | BQ071_laomaidekaoguxuejia.cs | `BqTacticalFollowupTests` | 真实牺牲后仅目标当版首次死亡返回原地区并横置，同名或跨版本不沿用。 `SCN-BQ071-SACRIFICE-LOCKS-ONE-DEATH-AT-ORIGINAL-AREA-AND-VERSION` |
| BQ072-1 | BQ072 卢锡安博士 | 进场触发：进行一次隐秘对抗。本次隐秘对抗中你所展示的【白】和【黑】牌获得+2。 | ✅ 已核查 | BQ072_luxianboshi.cs | `BqSecondBatchReadyTests` | 2026-12-06 B1-READY 零缺口接入 ｜ 真进场隐秘对抗，白黑恰加2，非匹配无加值。本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ072-2 | BQ072 卢锡安博士 | 结束步骤触发：本回合中，若你曾赢得隐秘对抗，从你牌库顶的五张牌中寻找一张研究附属牌或副名为圣甲虫产业的附属牌，将其放置进场并结附于本地区，将其余的牌洗回牌库。 | ✅ 已核查 | BQ072_luxianboshi.cs | `BqSecondBatchReadyTests` | 2026-12-06 B1-READY 零缺口接入（DeckSearchFilter 顶层 `\|` OR + 结附本地区） ｜ 结束步骤真检索，命中范围、结附地区及实际洗牌。本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ073-1 | BQ073 安宁 | 【暴露】非资产 只能在行动阶段打出。 | ✅ 已核查 | BQ073_anning.cs | `BqFourthBatchBTests` | 2026-12-06 B3b 接入（暴露非资产 + PhaseGateRule 事务卡 OnlyPhases 行动阶段白名单；） ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ073-2 | BQ073 安宁 | 快速行动：将具有［黑刀］或［白刀］能力图标的目标角色洗入其拥有者的牌库。 | ✅ 已核查 | BQ073_anning.cs | `BqFourthBatchBTests` | 2026-12-06 B3b 接入（PlayTiming.Response + HasAbilityIcon 黑刀/白刀 + ShuffleIntoDeck 目标；） ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ074-1 | BQ074 病理探究 | [前缀] 【暴露】非资产 | ✅ 已核查 | BQ074_binglitanjiu.cs | `MysticGambitBatchTests` | 暴露管非资产。实卡先抓三后选非首项弃一，手牌能力走双席隐秘对抗及回置。 `codex-bq-new-cards` |
| BQ074-2 | BQ074 病理探究 | 行动：抓三张牌，然后从你的手中弃一张牌。 | ✅ 已核查 | BQ074_binglitanjiu.cs | `MysticGambitBatchTests` | 暴露管非资产。实卡先抓三后选非首项弃一，手牌能力走双席隐秘对抗及回置。 `codex-bq-new-cards` |
| BQ074-3 | BQ074 病理探究 | 神秘学博弈2。（手牌 | ✅ 已核查 | BQ074_binglitanjiu.cs | `MysticGambitBatchTests` | 暴露管非资产。实卡先抓三后选非首项弃一，手牌能力走双席隐秘对抗及回置。 `codex-bq-new-cards` |
| BQ074-4 | BQ074 病理探究 | 行动2，从你手中弃掉此牌：进行一次隐秘对抗。） | ✅ 已核查 | BQ074_binglitanjiu.cs | `MysticGambitBatchTests` | 暴露管非资产。实卡先抓三后选非首项弃一，手牌能力走双席隐秘对抗及回置。 `codex-bq-new-cards` |
| BQ075-1 | BQ075 病理化验室 | [前缀] 结附于目标地区 | ✅ 已核查 | BQ075_binglihuayanshi.cs | `BqFourthBatchBTests` | 正式打出拒绝空、无效或仅角色目标，合法地区结附后在六张墓地不抓牌，达到七张才抓。 `SCN-BQ075-LEGAL-AREA-ATTACHMENT-AND-SEVEN-GRAVE-DRAW` |
| BQ075-2 | BQ075 病理化验室 | 准备步骤触发：若本方墓地有七张或更多牌，抓一张牌。 手牌 | ✅ 已核查 | BQ075_binglihuayanshi.cs | `BqFourthBatchBTests` | 2026-12-06 B3b 接入（OnTurnStarted + GraveyardAtLeast(7) 抓1；） ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ075-3 | BQ075 病理化验室 | 触发：当对手的卡牌或能力令你弃掉病理化验室时，你可以将其放置进场，且置于地区一。 | ✅ 已核查 | BQ075_binglihuayanshi.cs | `BqFourthBatchBTests` | 2026-12-06 B3b 接入（OnDiscard + DiscardCausedByEnemy + LandMoveToZone 地区附属走 AttachAndRegister 落地区一；） ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ076-1 | BQ076 心脑系统重塑实验室 | [前缀] 结附于目标地区 | ✅ 已核查 | BQ076_xinnaoxitongzhongsushiyanshi.cs | `BhThirdBatchTests` | 真实打出之后仅结附在指定地区。`SCN-BQ076-ATTACH-SEAL-AND-REPLACE-STEP-DRAW` |
| BQ076-2 | BQ076 心脑系统重塑实验室 | 触发：当一个副名为圣甲虫产业的本方附属进场时，将本方墓地中的目标角色牌封印在心脑系统重塑实验室上。 | ✅ 已核查 | BQ076_xinnaoxitongzhongsushiyanshi.cs | `BhThirdBatchTests` | 实际打出验证自身和其他本方圣甲虫附属进场，排除敌方和其他副名，封印本方墓地所选角色。 `bh-bq-draw-reset-20261208b` |
| BQ076-3 | BQ076 心脑系统重塑实验室 | 持续：当你将抓牌时，你可以略过本次抓牌，改为将一张封印在本附属上的牌置于手中。 | ✅ 已核查 | BQ076_xinnaoxitongzhongsushiyanshi.cs | `BhThirdBatchTests` | 抓牌步骤和效果抓牌均可替代。验证接受、拒绝、陈旧选择，与 BH048 同时适用的顺序及换局隔离。 `bh-bq-draw-reset-20261208b` |
| BQ077-1 | BQ077 近海食人鱼 | [前缀] 不能被装备结附 | ✅ 已核查 | BQ077_jinhaishirenyu.cs | `BqFirstBatchATests` | 使用实际装备打出入口拒绝指定此角色，正常同区人类仍可装备。 `SCN-BQ077-AUTHORITATIVE-EQUIPMENT-PLAY-REJECTS-FISH` |
| BQ077-2 | BQ077 近海食人鱼 | 持续：若位于水域地区，近海食人鱼获得［黑刀］。 | ✅ 已核查 | BQ077_jinhaishirenyu.cs | `BqFirstBatchATests` | 2026-12-06 B0B1 首批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ077-3 | BQ077 近海食人鱼 | 墓地触发：当近海食人鱼从牌库进入本方墓地时，你可以将其放置进场并置于目标水域地区。 | ✅ 已核查 | BQ077_jinhaishirenyu.cs | `BqFirstBatchATests` | 2026-12-06 B0B1 首批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ078-1 | BQ078 专业清理员 | [前缀] 【暴露】公开 | ✅ 已核查 | BQ078_zhuanyeqingliyuan.cs | `BqFirstBatchBTests` | 2026-12-06 B0B1 首批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ078-2 | BQ078 专业清理员 | 进场触发：将目标玩家牌库顶的四张牌置于该玩家的墓地。 | ✅ 已核查 | BQ078_zhuanyeqingliyuan.cs | `BqFirstBatchBTests` | 2026-12-06 B0B1 首批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ078-3 | BQ078 专业清理员 | 死亡触发：将你墓地中一张名为无名尸体的牌置于你的手中。 | ✅ 已核查 | BQ078_zhuanyeqingliyuan.cs | `BqFirstBatchBTests` | 2026-12-06 B0B1 首批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ079-1 | BQ079 亡嚎食尸鬼 | 准备步骤强制触发：将你墓地中的一张牌置于你的牌库底，否则牺牲亡嚎食尸鬼。 | ✅ 已核查 | BQ079_wanghaoshishigui.cs | `BhThirdBatchTests` | 真实准备步骤验证置底、拒绝、没有候选与陈旧回包，结果按是否实际置底决议。 `ghoul-grave-upkeep-dec08` |
| BQ079-2 | BQ079 亡嚎食尸鬼 | 触发：每当一张名为无名尸体的牌进入你的墓地时，在亡嚎食尸鬼上放置一个［黑刀］和+1防御力能力图标标志。 | ✅ 已核查 | BQ079_wanghaoshishigui.cs | `BhThirdBatchTests` | BQ-R07。无名尸体实际进入本方墓地后分别加两枚独立标志，并分别验证增减和属性。 `ghoul-grave-upkeep-dec08` |
| BQ080-1 | BQ080 回收专员 | [前缀] 公开 | ✅ 已核查 | BQ080_huishouzhuanyuan.cs | `BqFirstBatchBTests` | 2026-12-06 B0B1 首批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ080-2 | BQ080 回收专员 | [前缀] 撤回 | ✅ 已核查 | BQ080_huishouzhuanyuan.cs | `BqFirstBatchBTests` | 正式地区赢取出清中横跨控制者的真实撤回按拥有者回手。 `SCN-BQ080-WITHDRAW-TO-OWNER-HAND-ON-REAL-AREA-WIN` |
| BQ080-3 | BQ080 回收专员 | 进场触发：将你墓地中的目标角色牌置于你的手中。 | ✅ 已核查 | BQ080_huishouzhuanyuan.cs | `BqFirstBatchBTests` | 2026-12-06 B0B1 首批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ080-4 | BQ080 回收专员 | 触发：当一个副名为圣甲虫产业的本方附属进场时，令回收专员潜伏。 | ✅ 已核查 | BQ080_huishouzhuanyuan.cs | `BqFirstBatchBTests` | 2026-12-06 B0B1 首批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ081-1 | BQ081 凋零食腐怪 | ➖ 隐秘：+1 | ➖ 非效果 | BQ081_diaolingshifuguai.cs | — | — |
| BQ081-2 | BQ081 凋零食腐怪 | 在本次隐秘对抗后，将你牌库顶的一张牌置于本方墓地。 | ✅ 已核查 | BQ081_diaolingshifuguai.cs | `BqTacticalFollowupTests` | 真实对抗展示者在正常收尾后将本方原牌库顶置入墓地。 `SCN-BQ081-SHOWN-REAL-DUEL-MILLS-ORIGINAL-TOP` |
| BQ081-3 | BQ081 凋零食腐怪 | 进场触发：将你墓地中的一张角色牌置于你的牌库底，若你如此做，消灭目标附属。 | ✅ 已核查 | BQ081_diaolingshifuguai.cs | `BqTacticalFollowupTests` | 先收墓地角色再收合法目标，共同入栈。无角色则不入栈，无附属可空目标，角色置底未成则不消灭。 `SCN-BQ081-ENTRY-GRAVEYARD-BEFORE-TARGET-AND-MAY-OMIT-ONLY-EMPTY` |
| BQ082-1 | BQ082 毒药专家塞巴斯蒂安 | [前缀] 【暴露】公开 | ✅ 已核查 | BQ082_duyaozhuanjiasaibasidian.cs | `BqTacticalFollowupTests` | 实际秘密派遣资格随本方暴露条件开关。 `SCN-BQ082-EXPOSED-PUBLIC-REAL-DUEL-WIN-REVIVES-TAPPED-ONCE` |
| BQ082-2 | BQ082 毒药专家塞巴斯蒂安 | 进场触发：进行一次隐秘对抗。本次隐秘对抗中你所展示的牌获得+2。若你赢得本次隐秘对抗，将你墓地中的目标角色牌横置放置进场，并置于本地区。 | ✅ 已核查 | BQ082_duyaozhuanjiasaibasidian.cs | `BqTacticalFollowupTests` | 真实隐秘对抗加二，仅本次赢取且墓地目标原版本仍合法才在本地区横置置入。 `SCN-BQ082-EXPOSED-PUBLIC-REAL-DUEL-WIN-REVIVES-TAPPED-ONCE` |
| BQ083-1 | BQ083 索命骷髅 | 进场触发：消灭本地区的目标角色。 | ✅ 已核查 | BQ083_suomingkulou.cs | `BqFirstBatchBTests` | 2026-12-06 B0B1 首批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ084-1 | BQ084 战栗凶灵 | [前缀] 非资产 灵体 | ✅ 已核查 | BQ084_zhanlixiongling.cs | `BqThirdBatchTests` | 真实卡在手按资产资格拒绝，正面进场后灵体有效。 `four-pack-dec08-already-wired-review-2` |
| BQ084-2 | BQ084 战栗凶灵 | 进场触发：你可以将一张封印在本方秘社上且名为精神锚点的牌洗入其拥有者的牌库，若你如此做，将你墓地中的目标角色放置进场并置于本地区。 | ✅ 已核查 | BQ084_zhanlixiongling.cs | `BqThirdBatchTests` | 2026-12-06 B2 封印/标志第三批接入（ShuffleIntoDeck 本方秘社封印区同步/网关通道） ｜ 锁定墓地角色，精神锚点随拥有者洗回；拒绝时从属复活跳过。本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ085-1 | BQ085 三号骸堆 | 准备步骤强制触发：将你墓地中的两张牌置于你的牌库底，否则牺牲三号骸堆。 | ✅ 已核查 | BQ085_sanhaohaidui.cs | `BqTacticalEffectsTests` | 真实准备阶段覆盖完整两张、放弃、数量不足、选择期间变更及重复提交，失败时两张候选均不移动。 `SCN-BQ085-PREPARE-TWO-GRAVE-CARDS-OR-SACRIFICE` |
| BQ085-2 | BQ085 三号骸堆 | 触发：当一个本方非食尸鬼角色死亡时，你可以从本方墓地中将目标食尸鬼角色牌横置放置进场并置于本地区。 | ✅ 已核查 | BQ085_sanhaohaidui.cs | `BqTacticalEffectsTests` | 实际死亡收集本方非食尸鬼，锁定本方墓地候选版本，本地区进场时已横置。 `SCN-BQ085-DEATH-RETURNS-OWN-GHOUL-TAPPED-ON-ENTRY` |
| BQ086-1 | BQ086 雅加达的萨迪金 | 创伤1 | ✅ 已核查 | BQ086_yajiadadesadijin.cs | `BqSealedAndAreaTests` | 真实打出角色后，当前地区的创伤容量为一。 `SCN-BQ086-LOCAL-FRIENDLY-DEATH-TARGETS-ENEMY-ROLE-OR-COVERT-SACRIFICE` |
| BQ086-2 | BQ086 雅加达的萨迪金 | 触发：当一个本地区的本方角色死亡时，目标敌方玩家牺牲一个角色或暗藏者。 | ✅ 已核查 | BQ086_yajiadadesadijin.cs | `BqSealedAndAreaTests` | 只有同地区本方角色死亡时锁定目标敌席，敌席可实际牺牲任一合法角色或暗藏者。 `SCN-BQ086-LOCAL-FRIENDLY-DEATH-TARGETS-ENEMY-ROLE-OR-COVERT-SACRIFICE` |
| BQ086-3 | BQ086 雅加达的萨迪金 | 进场触发：将你墓地中名为无名尸体的目标牌封印在目标本方研究附属上。 | ✅ 已核查 | BQ086_yajiadadesadijin.cs | `BqSealedAndAreaTests` | 真实进场分开锁定本方墓地无名尸体和本方研究附属，分别排除错类与换区版本后封印。 `SCN-BQ086-ENTER-LOCKS-NAMED-GRAVE-AND-FRIENDLY-RESEARCH-SLOTS` |
| BQ087-1 | BQ087 赫雀瑟，黄金之蛇 | [前缀] 【暴露】领袖 | ✅ 已核查 | BQ087_hequesehuangjinzhishe.cs | `BqFourthBatchBTests` | 实卡随本方暴露标志获得领袖，实际领袖规则与词条判定一致。`codex-four-packs-milestone` |
| BQ087-2 | BQ087 赫雀瑟，黄金之蛇 | [前缀] 【隐秘】传闻 | ✅ 已核查 | BQ087_hequesehuangjinzhishe.cs | `BqFourthBatchBTests` | 2026-12-06 B3b 接入（隐秘传闻，经 FamousKeywordRule/InherentKeywordRule 判前提；） ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ087-3 | BQ087 赫雀瑟，黄金之蛇 | 准备阶段触发：将你墓地中的目标角色放置进场并置于随机地区。 | ✅ 已核查 | BQ087_hequesehuangjinzhishe.cs | `BqFourthBatchBTests` | 保留原完整触发的核查记录。准备阶段选择墓地目标，以对局随机源决定实际地区并置入。 `codex-four-packs-milestone` |
| BQ088-1 | BQ088 生化泄露 | 行动：将你的牌库顶牌置于墓地，在目标地区生成一个行尸指示物角色，然后你可以将本方墓地中一张名为无名尸体的牌封印在目标副名为圣甲虫产业的本方附属上。你的秘社上每有一个【隐秘】，就可以重复一次该过程。 | ✅ 已核查 | BQ088_shenghuaxielou.cs | `BqSealedAndAreaTests` | 实际行动覆盖零隐秘、拒绝或接受重复、无宿主及宿主换版。磨牌和行尸继续，封印只使用宣告时的地区及合法宿主。 `SCN-BQ088-OPTIONAL-REPEAT-RETAINS-AREA-AND-SCARAB-HOST` |
| BQ089-1 | BQ089 生化改造手术 | [前缀] 非资产 | ✅ 已核查 | BQ089_shenghuagaizaoshoushu.cs | `BqFourthBatchBTests` | 2026-12-06 B3b 接入（常驻非资产；） ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ089-2 | BQ089 生化改造手术 | 行动：选择目标地区，将你墓地中印刷费用小于或等于3的目标角色牌放置进场并置于该地区。若本方秘社上有【隐秘】，则改为将你墓地中印刷费用小于或等于5的目标角色牌放置进场并置于该地区。 | ✅ 已核查 | BQ089_shenghuagaizaoshoushu.cs | `BqFourthBatchBTests` | 2026-12-06 B3b 接入（双槽 + CostAtMostWithCouncilMarkBonus 二段阶跃 3/5；） ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ090-1 | BQ090 淘汰弱者 | [前缀] 非资产 | ✅ 已核查 | BQ090_taotairuozhe.cs | `MysticGambitBatchTests` | 实卡非资产、快速打出消灭目标、三费边界及排除暗藏者，手牌能力独立走双席隐秘对抗。 `codex-bq-new-cards` |
| BQ090-2 | BQ090 淘汰弱者 | 快速行动：消灭印刷费用小于或等于3的目标角色。 | ✅ 已核查 | BQ090_taotairuozhe.cs | `MysticGambitBatchTests` | 实卡非资产、快速打出消灭目标、三费边界及排除暗藏者，手牌能力独立走双席隐秘对抗。 `codex-bq-new-cards` |
| BQ090-3 | BQ090 淘汰弱者 | 神秘学博弈2。（手牌 | ✅ 已核查 | BQ090_taotairuozhe.cs | `MysticGambitBatchTests` | 实卡非资产、快速打出消灭目标、三费边界及排除暗藏者，手牌能力独立走双席隐秘对抗。 `codex-bq-new-cards` |
| BQ090-4 | BQ090 淘汰弱者 | 行动2，从你手中弃掉此牌：进行一次隐秘对抗。） | ✅ 已核查 | BQ090_taotairuozhe.cs | `MysticGambitBatchTests` | 实卡非资产、快速打出消灭目标、三费边界及排除暗藏者，手牌能力独立走双席隐秘对抗。 `codex-bq-new-cards` |
| BQ091-1 | BQ091 废弃收容所 | [前缀] 结附于目标地区 | ✅ 已核查 | BQ091_feiqishourongsuo.cs | `BqFirstBatchBTests` | 2026-12-06 B0B1 首批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ091-2 | BQ091 废弃收容所 | 准备阶段触发：将你的牌库顶牌置于墓地。 | ✅ 已核查 | BQ091_feiqishourongsuo.cs | `BqFirstBatchBTests` | 2026-12-06 B0B1 首批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ091-3 | BQ091 废弃收容所 | 持续：若你的墓地中有七张或更多牌，废弃收容所获得［黑眼］。 | ✅ 已核查 | BQ091_feiqishourongsuo.cs | `BqFirstBatchBTests` | 2026-12-06 B0B1 首批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ092-1 | BQ092 巴哈马群岛基金中心 | [前缀] 结附于目标地区 | ✅ 已核查 | BQ092_bahamaqundaojijinzhongxin.cs | `BqNewCardTests` | 真实打出结附至指定地区，秘社不接受这张附属。`SCN-BQ092-PLAY-AND-TWO-DISTINCT-TAPS` |
| BQ092-2 | BQ092 巴哈马群岛基金中心 | 快速行动，横置，横置一个副名为圣甲虫产业的本方附属：你获得1费直到本步骤结束。 | ✅ 已核查 | BQ092_bahamaqundaojijinzhongxin.cs | `BqNewCardTests` | 实际快速发动横置两张不同牌，结算才获费，换步骤清除。取消或选择对象换版时无支付。`codex-bq039-bq092-r2` |
| BQ092-3 | BQ092 巴哈马群岛基金中心 | 神秘学博弈2。（手牌 | ✅ 已核查 | BQ092_bahamaqundaojijinzhongxin.cs | `BqNewCardTests` | 同后续括注为一条能力。真实手牌入口支付并弃本卡，两席选牌后实际结算。`SCN-BQ092-HAND-GAMBIT` |
| BQ092-4 | BQ092 巴哈马群岛基金中心 | 行动2，从你手中弃掉此牌：进行一次隐秘对抗。） | ✅ 已核查 | BQ092_bahamaqundaojijinzhongxin.cs | `BqNewCardTests` | 同前一行为一条手牌能力。实际支付二费并弃自身，隐秘对抗展示牌回各自库底。`SCN-BQ092-HAND-GAMBIT` |
| BQ093-1 | BQ093 样本陈列室 | [前缀] 结附于目标地区 | ✅ 已核查 | BQ093_yangbenchenlieshi.cs | `BqFourthBatchBTests` | 正式打出费只在合法地区支付并结附，空或错误类型地区拒绝。 `SCN-BQ093-LEGAL-AREA-ATTACHMENT-AND-FRIENDLY-SCARAB-MILL` |
| BQ093-2 | BQ093 样本陈列室 | 触发：当一个副名为圣甲虫产业的本方附属进场时，将你的牌库顶牌置于墓地。 | ✅ 已核查 | BQ093_yangbenchenlieshi.cs | `BqFourthBatchBTests` | 2026-12-06 B3b 接入（EnterTriggerOther EventCardExcludeSelf=false，C-BQ093 自身进场亦触发；） ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ093-3 | BQ093 样本陈列室 | 触发：当一张角色牌被封印在副名为圣甲虫产业的本方附属上时，该附属获得［黑眼］直到回合结束。 | ✅ 已核查 | BQ093_yangbenchenlieshi.cs | `BqFourthBatchBTests` | 2026-12-06 B3b 接入（OnSealedOther + SealedHostFilter + Gain 事件封印宿主［黑眼］至回合结束；） ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ094-1 | BQ094 费格马变量实验室 | [前缀] 非资产 结附于目标地区 | ✅ 已核查 | BQ094_feigemabianliangshiyanshi.cs | `BqFirstBatchBTests` | 实际建立资产拒绝，打出仅接受有效地区，拒绝空、过期地区或仅角色目标。 `SCN-BQ094-AUTHORITATIVE-NONASSET-AND-PURE-AREA-ATTACHMENT` |
| BQ094-2 | BQ094 费格马变量实验室 | 强制触发：每当一个本地区的本方角色死亡时，在受此结附的地区上放置一个本方势力标记。 能力图标：［白眼］ | ✅ 已核查 | BQ094_feigemabianliangshiyanshi.cs | `BqFirstBatchBTests` | 2026-12-06 B0B1 首批接入（印刷［白眼］由 .tres FirstStrikeInvestigation=1 承载；） ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ095-1 | BQ095 圣甲虫药业集团总部 | [前缀] 结附于本方秘社 | ✅ 已核查 | BQ095_shengjiachongyaoyejituanzongbu.cs | `BqHeadquartersTests` | 生产打出入口拒绝敌方秘社且不扣费，随后可实际结附本方秘社。 `SCN-BQ095-R48-R52-GRAVEYARD-REPLACED-AND-FRIENDLY-ACCESS` |
| BQ095-2 | BQ095 圣甲虫药业集团总部 | 进场触发：为本方秘社创建一个名为集团总部的区域。将本方墓地中的所有牌置于集团总部区。本局游戏中，你所拥有的卡牌上注明本方墓地的，改为集团总部区，将被置入本方墓地的牌，改为置入集团总部区。 | ✅ 已核查 | BQ095_shengjiachongyaoyejituanzongbu.cs | `BqHeadquartersTests` | R48/R52 实际迁移、双方快照、友方引用与监听、敌方选取及 BQ078 结算限制、通常死亡和事务落总部、离场持久和换局复位均通过。 `bq095-headquarters-final` |
| BQ095-3 | BQ095 圣甲虫药业集团总部 | 准备步骤触发：抓两张牌，然后弃一张牌。 | ✅ 已核查 | BQ095_shengjiachongyaoyejituanzongbu.cs | `BqHeadquartersTests` | 真实准备步骤先抓两张再选一张，所弃实例进入总部区。 `SCN-BQ095-PREPARE-DRAWS-TWO-THEN-DISCARDS-INTO-HEADQUARTERS` |
| BQ096-1 | BQ096 烈焰宁芙妃卓拉 | [前缀] 【隐秘】灵体 | ✅ 已核查 | BQ096_lieyanningfufeizhuola.cs | `BqThirdBatchTests` | 2026-12-06 B2 封印/标志第三批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ096-2 | BQ096 烈焰宁芙妃卓拉 | 行动，横置，将你墓地中的两张牌封印在本方秘社上：对本地区具有魔法领域图标的目标角色造成1点伤害。 | ✅ 已核查 | BQ096_lieyanningfufeizhuola.cs | `BqThirdBatchTests` | 2026-12-06 B2 封印/标志第三批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ096-3 | BQ096 烈焰宁芙妃卓拉 | 持续：若本方秘社上封印有七张或更多牌，烈焰宁芙妃卓拉获得［白眼］［白眼］［白眼］。 | ✅ 已核查 | BQ096_lieyanningfufeizhuola.cs | `BqThirdBatchTests` | 2026-12-06 B2 封印/标志第三批接入（PrereqKind.CouncilSealedAtLeast） ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ097-1 | BQ097 灰败 | [前缀] 非资产 | ✅ 已核查 | BQ097_huibai.cs | `BqThirdBatchTests` | 实卡手牌走建立资产资格入口被拒绝。`codex-four-packs-milestone` |
| BQ097-2 | BQ097 灰败 | [前缀] 【隐秘】灵体 | ✅ 已核查 | BQ097_huibai.cs | `BqThirdBatchTests` | 2026-12-06 B2 封印/标志第三批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ097-3 | BQ097 灰败 | 持续：若有七张或更多卡牌封印在本方秘社上，灰败获得［黑眼］［黑星］。 墓地 | ✅ 已核查 | BQ097_huibai.cs | `BqThirdBatchTests` | 2026-12-06 B2 封印/标志第三批接入（PrereqKind.CouncilSealedAtLeast） ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ097-4 | BQ097 灰败 | 行动，横置一个未横置的本方法师角色：将灰败从墓地封印在本方秘社上，然后抓一张牌。 | ✅ 已核查 | BQ097_huibai.cs | `BqThirdBatchTests` | 2026-12-06 B2 封印/标志第三批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ098-1 | BQ098 达｀克哈 | 结束阶段强制触发：若有卡牌于本回合中被封印在本方秘社上，进行一次隐秘对抗。本次隐秘对抗中敌方玩家所展示的牌获得-1。 | ✅ 已核查 | BQ098_dakeha.cs | `BqSealedPlayTests` | 实际结束阶段读取本回合本方秘社的封印记录，即使该牌已离开。敌方展示减一后改变实际对抗结果。 `SCN-BQ098-END-STEP-COUNCIL-SEAL-HISTORY-AND-ENEMY-MINUS-ONE` |
| BQ098-2 | BQ098 达｀克哈 | 行动：若达｀克哈被封印在角色、附属或本方秘社上，你可以如同其在手上一般将其正面打出。 | ✅ 已核查 | BQ098_dakeha.cs | `BqSealedPlayTests` | 从允许的角色、附属或本方秘社封印处实际按行动正面打出，其他宿主或时机拒绝。 `SCN-BQ098-SEALED-HOST-ALLOWLIST-AND-ACTION-PLAY` |
| BQ099-1 | BQ099 幼年比蒙巨兽 | [前缀] 非资产 传闻 混乱 护盾1 幼年比蒙巨兽不能被终止。 | ✅ 已核查 | BQ099_younianbimengjushou.cs | `BqSealedAndAreaTests` | 实卡入口验证非资产、终止拒绝、混乱实际落地、进场护盾及真实弃牌引发传闻。 `SCN-BQ099-NONASSET-UNTERMINABLE-AND-CONFUSED-IN-AREA`、`SCN-BQ099-SKIP-LOCAL-INVESTIGATION-SLOW-COVERTS-AND-RUMOR` |
| BQ099-2 | BQ099 幼年比蒙巨兽 | 持续：本地区略过调查对抗步骤。 | ✅ 已核查 | BQ099_younianbimengjushou.cs | `BqSealedAndAreaTests` | 略过当前实际地区的调查，邻区照常结算。 `SCN-BQ099-SKIP-LOCAL-INVESTIGATION-SLOW-COVERTS-AND-RUMOR` |
| BQ099-3 | BQ099 幼年比蒙巨兽 | 持续：本地区的暗藏者获得迟缓。 | ✅ 已核查 | BQ099_younianbimengjushou.cs | `BqSealedAndAreaTests` | 同地区暗藏者实时获得迟缓，外区或正面对象不获得。 `SCN-BQ099-SKIP-LOCAL-INVESTIGATION-SLOW-COVERTS-AND-RUMOR` |
| BQ100-1 | BQ100 无垠宫殿 | [前缀] 灵体 额外费用：每有一张牌封印在本方秘社上，无垠宫殿的所需费用就减少1。 | ✅ 已核查 | BQ100_wuyingongdian.cs | `BqSealedPlayTests` | 真实打出按本方秘社两张封印实扣费用，敌方封印不计。入场后具有灵体。 `SCN-BQ100-OWNED-SEALED-PLAY-ONCE-PER-TURN-AND-COUNCIL-DISCOUNT` |
| BQ100-2 | BQ100 无垠宫殿 | 持续：每回合中你可以正面打出一张由你拥有，且封印在角色、附属或你秘社上的角色牌，如同其在你手中一般。 | ✅ 已核查 | BQ100_wuyingongdian.cs | `BqSealedPlayTests` | R73 验证每座各有一份额度，未用额度随离场失效，同一座重新进场当回合获新额度。 `SCN-BQ100-EACH-IN-PLAY-PALACE-GRANTS-ONE-PLAY-PER-TURN`、`SCN-BQ100-LEFT-PALACE-EXPIRES-UNUSED-GRANT-AND-REENTRY-CREATES-ONE` |
| BQ101-1 | BQ101 漩涡体质 | ➖ 隐秘：+4 | ➖ 非效果 | BQ101_xuanwotizhi.cs | — | — |
| BQ101-2 | BQ101 漩涡体质 | [前缀] 结附于本方角色 | ✅ 已核查 | BQ101_xuanwotizhi.cs | `BqNewCardTests` | 印刷卡图补全结附前缀，实卡仅可打出结附于本方角色。`SCN-BQ101-PLAY-FRIENDLY-HOST` |
| BQ101-3 | BQ101 漩涡体质 | 触发：当受此结附的角色死亡时，你可以将一张封印在本方秘社上的角色牌放置进场并置于本地区。 | ✅ 已核查 | BQ101_xuanwotizhi.cs | `BqNewCardTests` | 宿主死亡后由本方从本方秘社封印选角色放到死亡地区。覆盖放弃、非法回包和选中牌换版。`codex-bq-new-cards` |
| BQ102-1 | BQ102 心理阴影 | [前缀] 灵体 | ✅ 已核查 | BQ102_xinliyinying.cs | `MysticGambitBatchTests` | 实卡灵体、在场快速封印代价与回合限制，三项增益到期撤销。手牌能力与在场能力互斥且实际解决对抗。 `codex-bq-new-cards` |
| BQ102-2 | BQ102 心理阴影 | 快速行动，将一张手牌封印在本方秘社上：心理阴影获得［黑刀］［黑星］和+1防御力直到回合结束。该能力每回合只能发动一次。 | ✅ 已核查 | BQ102_xinliyinying.cs | `MysticGambitBatchTests` | 实卡灵体、在场快速封印代价与回合限制，三项增益到期撤销。手牌能力与在场能力互斥且实际解决对抗。 `codex-bq-new-cards` |
| BQ102-3 | BQ102 心理阴影 | 神秘学博弈2。（手牌 | ✅ 已核查 | BQ102_xinliyinying.cs | `MysticGambitBatchTests` | 实卡灵体、在场快速封印代价与回合限制，三项增益到期撤销。手牌能力与在场能力互斥且实际解决对抗。 `codex-bq-new-cards` |
| BQ102-4 | BQ102 心理阴影 | 行动2，从你手中弃掉此牌：进行一次隐秘对抗。） | ✅ 已核查 | BQ102_xinliyinying.cs | `MysticGambitBatchTests` | 实卡灵体、在场快速封印代价与回合限制，三项增益到期撤销。手牌能力与在场能力互斥且实际解决对抗。 `codex-bq-new-cards` |
| BQ103-1 | BQ103 雪原狼 | [前缀] 非资产 | ✅ 已核查 | BQ103_xueyuanlang.cs | `BqFirstBatchBTests` | 真实建立资产请求被拒绝，留手不占次数。 `SCN-BQ103-REAL-ASSET-AND-EQUIPMENT-GATES-SECRET-MANEUVER` |
| BQ103-2 | BQ103 雪原狼 | [前缀] 【隐秘】机动 | ✅ 已核查 | BQ103_xueyuanlang.cs | `BqFirstBatchBTests` | 2026-12-06 B0B1 首批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ103-3 | BQ103 雪原狼 | [前缀] 不能被装备结附 | ✅ 已核查 | BQ103_xueyuanlang.cs | `BqFirstBatchBTests` | 实际装备打出拒绝指定实卡，同时状态附属仍可合法结附。 `SCN-BQ103-REAL-ASSET-AND-EQUIPMENT-GATES-SECRET-MANEUVER` |
| BQ103-4 | BQ103 雪原狼 | 现身触发：从你的牌库中寻找一张名为雪原狼的牌，展示该牌后置于你的手中，然后洗牌。 | ✅ 已核查 | BQ103_xueyuanlang.cs | `BqFirstBatchBTests` | 正式付费现身后检索同名牌，公开展示先于入手，且入手后恰好洗牌一次。 `SCN-BQ103-PAID-REVEAL-NAMED-SEARCH-PUBLIC-SHOW-THEN-SHUFFLE` |
| BQ104-1 | BQ104 猎头顾问 | [前缀] 公开 | ✅ 已核查 | BQ104_lietouguwen.cs | `BqFirstBatchBTests` | 2026-12-06 B0B1 首批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ104-2 | BQ104 猎头顾问 | 进场触发：从你的牌库中寻找一张印刷费用小于或等于3的雇员角色牌，展示后以暗藏者状态置于本地区，然后洗牌。 | ✅ 已核查 | BQ104_lietouguwen.cs | `BqFirstBatchBTests` | 实卡进场后检索印刷费用不超过三的雇员角色，展示后作为暗藏者置入自身地区并洗牌。 `SCN-BQ104-PRINTED-EMPLOYEE-SEARCH-REVEAL-LOCAL-COVERT-AND-SHUFFLE` |
| BQ105-1 | BQ105 精算师爱娃 | [前缀] 非资产 | ✅ 已核查 | BQ105_jingsuanshiaiwa.cs | `BqFirstBatchBTests` | 2026-12-06 B0B1 首批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ105-2 | BQ105 精算师爱娃 | [前缀] 公开 | ✅ 已核查 | BQ105_jingsuanshiaiwa.cs | `BqFirstBatchBTests` | 2026-12-06 B0B1 首批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ105-3 | BQ105 精算师爱娃 | 持续：你所打出的设施附属牌或副名为圣甲虫产业的附属牌，其所需费用减少1。 | ✅ 已核查 | BQ105_jingsuanshiaiwa.cs | `BqFirstBatchBTests` | 2026-12-06 B0B1 首批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ106-1 | BQ106 若拉·雅罗文科大师 | [前缀] 非资产 护盾1 | ✅ 已核查 | BQ106_ruolayaluowenkedashi.cs | `BqTacticalEffectsTests` | 验证非资产、进场护盾、R47/R51 消耗与敌方实际指定。R66 暗藏者已有标志时消耗，仅有印刷词条时照常被指定，对手堆叠无牌面。 `SCN-R66-COVERT-SHIELD-MARKER-ONLY-AND-REDACTED` |
| BQ106-2 | BQ106 若拉·雅罗文科大师 | 触发：当你打出一张法术牌时，或赢得一次隐秘对抗时，在目标本方角色或暗藏者上放置一个护盾标志。 | ✅ 已核查 | BQ106_ruolayaluowenkedashi.cs | `BqTacticalEffectsTests` | 实际法术打出、赢得隐秘对抗分别选择本方角色或暗藏者并置护盾，对手胜负或所有权分支不误触发。 `bq-tactical-gui-green` |
| BQ107-1 | BQ107 古语专家佩德罗 | ➖ 修格斯秘社限定 | ➖ 非效果 | BQ107_guyuzhuanjiapeideluo.cs | `BqCoreAreaTests` | 构筑限定独立核查，实际房间接受修格斯，拒绝其他秘社。 `SCN-A12-PRINTED-SHOGGOTH-COUNCIL-REQUIRED` |
| BQ107-2 | BQ107 古语专家佩德罗 | 进场触发：若本方核心角色牌位于核心区，从游戏外选择另一张副名为修格斯的角色牌并将其替换为你的新核心角色。 | ✅ 已核查 | BQ107_guyuzhuanjiapeideluo.cs | `BqCoreAreaTests` | R70 真实进场选另一核心，旧实例从对局移除，休整保留且双端可见新实例。取消、非法选择或原核心在区外时保持旧状态。 `SCN-BQ107-REAL-REPLACE-CORE-RETAIN-REST-AND-USE-NEW-ABILITY`、`SCN-BQ107-NO-REPLACEMENT-WHEN-OFF-SEAT-OR-CANCELLED` |
| BQ107-3 | BQ107 古语专家佩德罗 | 触发：当你发动一次【核心】能力时，你可以支付1【名誉点】然后抓一张牌。 | ✅ 已核查 | BQ107_guyuzhuanjiapeideluo.cs | `BqCoreAreaTests` | 实际发动新核心能力后可扣一点名誉，普通费用余额保持，随后实际抓牌。 `SCN-BQ107-OPTIONAL-RENOWN-DRAWS-ON-REAL-CORE-INVOCATION` |
| BQ108-1 | BQ108 山火 | 快速行动：每位玩家各牺牲一个附属。遏制1。 | ✅ 已核查 | BQ108_shanhuo.cs | `BqFirstBatchBTests` | 2026-12-06 B0B1 首批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ109-1 | BQ109 基础测试 | 快速行动：选择一项： ·重置本方核心角色，将其移动到目标地区。 ·本方核心角色获得+1防御力直到回合结束，抓一张牌。 ·在目标任务地区上放置一个本方势力标志。 | ✅ 已核查 | BQ109_jichuceshi.cs | `BqCoreAreaTests` | 三种真实模式验证重置移动、增防到期与抓牌、只在任务地区放本方标志及核心离场边界。 `SCN-BQ109-THREE-MODES-AUTHORITATIVE-AREA-TARGETS-AND-LOST-CORE` |
| BQ110-1 | BQ110 M16步枪 | [前缀] 结附于目标角色 回收（当受此结附的角色离场时，将该附属移回你的手中） | ✅ 已核查 | BQ110_M16buqiang.cs | `BqFirstBatchBTests` | 2026-12-06 B0B1 首批接入 ｜ 实卡双回收同窗，回应后回手／放弃留墓；死亡及其他离场已有对照。本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ110-2 | BQ110 M16步枪 | 持续：受此结附的角色获得［黑刀］［白星］和创伤1。 | ✅ 已核查 | BQ110_M16buqiang.cs | `BqFirstBatchBTests` | 2026-12-06 B0B1 首批接入 ｜ 本轮逐能力复核，同版 codex-four-packs-milestone。 |
| BQ111-1 | BQ111 生化防毒面具 | [前缀] 结附于目标人类角色 回收（当受此结附的角色离场时，将该附属移回你的手中） | ✅ 已核查 | BQ111_shenghuafangdumianju.cs | `BqTacticalEffectsTests` | 实打结附验证目标人类。CQ024 真实改变宿主后只由新宿主离场触发，回收到附属主人。 `bq-tactical-gui-green` |
| BQ111-2 | BQ111 生化防毒面具 | 持续：受此结附的角色获得+1防御力和“死亡触发：将你牌库顶的两张牌置于本方墓地。”的能力。 | ✅ 已核查 | BQ111_shenghuafangdumianju.cs | `BqTacticalEffectsTests` | +1 防御与死亡磨牌只存在于当前宿主。按宿主控制者磨实际顶两张，重结附后旧宿主撤销。 `bq-tactical-gui-green` |
| BQ112-1 | BQ112 冰封古陵寝 | ➖ 修格斯秘社限定 唯一 | ➖ 非效果 | BQ112_bingfenggulingqin.cs | `BqCoreAreaTests` | 构筑入口验证修格斯限定及同名最多一张。 `SCN-A12-PRINTED-SHOGGOTH-COUNCIL-REQUIRED` |
| BQ112-2 | BQ112 冰封古陵寝 | [前缀] 非资产 | ✅ 已核查 | BQ112_bingfenggulingqin.cs | `BqCoreAreaTests` | 实际建立资产入口拒绝本卡，普通任务部署继续可用。 `SCN-BQ112-REAL-TASK-ENTER-DRAW-AND-OPTIONAL-CORE-MOVE` |
| BQ112-3 | BQ112 冰封古陵寝 | 进场触发：抓一张牌，你可以将本方核心角色移动至本地区。 | ✅ 已核查 | BQ112_bingfenggulingqin.cs | `BqCoreAreaTests` | 真实任务地区进场后先抓牌，仍可选择移动实际本方核心或放弃。 `SCN-BQ112-REAL-TASK-ENTER-DRAW-AND-OPTIONAL-CORE-MOVE` |
| BQ112-4 | BQ112 冰封古陵寝 | 赢取触发：你获得2【名誉点】。你可以将本方核心角色从核心区放置进场，并位于地区一。在本方核心角色上放置一个护盾标志。 | ✅ 已核查 | BQ112_bingfenggulingqin.cs | `BqCoreAreaTests` | 达到四势力真实赢取，获两名誉，选择从核心区免费置入地区一，并可验证该核心上的护盾。 `SCN-BQ112-WIN-AT-FOUR-RENOWN-CORE-PLACE-AND-SHIELD` |
| BQ113-1 | BQ113 蝉屋 | ➖ 修格斯秘社限定 | ➖ 非效果 | BQ113_chanwu.cs | `BqCoreAreaTests` | 构筑限定独立核查，实际房间接受修格斯，拒绝其他秘社。 `SCN-A12-PRINTED-SHOGGOTH-COUNCIL-REQUIRED` |
| BQ113-2 | BQ113 蝉屋 | [前缀] 非资产 | ✅ 已核查 | BQ113_chanwu.cs | `BqCoreAreaTests` | 生产资产建立入口拒绝，而正式任务部署通过。 `SCN-BQ113-TASK-ENTERS-REAL-SECRET-DUEL-THEN-MAY-MOVE-CORE` |
| BQ113-3 | BQ113 蝉屋 | 进场触发：进行一次隐秘对抗。你可以将本方核心角色移动至本地区。 | ✅ 已核查 | BQ113_chanwu.cs | `BqCoreAreaTests` | 实际任务进场触发隐秘对抗，并可选择移动实际本方核心至新地区。 `SCN-BQ113-TASK-ENTERS-REAL-SECRET-DUEL-THEN-MAY-MOVE-CORE` |
| BQ113-4 | BQ113 蝉屋 | 持续：若蝉屋在本方计分区中，在进行隐秘对抗时你所展示的牌获得+1，在赢得隐秘对抗后你可以发动一次【核心】能力。 | ✅ 已核查 | BQ113_chanwu.cs | `BqCoreAreaTests` | 真实计分后本方展示值加一，实际胜后可直接发动一次核心。敌方胜或来源离开计分区不触发。 `SCN-BQ113-SCORED-DUEL-BONUS-TURNS-TIE-INTO-WIN-AND-DIRECT-CORE` |
| BQ114-1 | BQ114 冻原哨所 | ➖ 修格斯秘社限定 唯一 | ➖ 非效果 | BQ114_dongyuanshaosuo.cs | `BqCoreAreaTests` | 构筑入口验证修格斯限定及同名最多一张。 `SCN-A12-PRINTED-SHOGGOTH-COUNCIL-REQUIRED` |
| BQ114-2 | BQ114 冻原哨所 | [前缀] 非资产 | ✅ 已核查 | BQ114_dongyuanshaosuo.cs | `BqCoreAreaTests` | 生产入口拒绝建立资产。 `SCN-BQ114-TASK-ENTER-RENOWN-AND-OPTIONAL-MOVE` |
| BQ114-3 | BQ114 冻原哨所 | 进场触发：你获得1【名誉点】，你可以将本方核心角色移动至本地区。 | ✅ 已核查 | BQ114_dongyuanshaosuo.cs | `BqCoreAreaTests` | 真实任务进场获一点名誉，并按实际选项移动核心或放弃。 `SCN-BQ114-TASK-ENTER-RENOWN-AND-OPTIONAL-MOVE` |
| BQ114-4 | BQ114 冻原哨所 | 持续：若冻原哨所在本方计分区中，本方核心角色获得［黑眼］［黑星］和+1防御力，且本方秘社上每有一个失控标志，其就额外获得［黑刀］。 | ✅ 已核查 | BQ114_dongyuanshaosuo.cs | `BqCoreAreaTests` | 真实赢取进入计分区后授本方核心黑眼、黑星、防御和按实际失控变化的黑刀。地区牌离开计分区即撤销。 `SCN-BQ114-SCORE-ZONE-CORE-AURA-FOLLOWS-RUNAWAY` |
| BQ115-1 | BQ115 水没镇区 | ➖ 修格斯秘社限定 唯一 | ➖ 非效果 | BQ115_shuimeizhenqu.cs | `BqCoreAreaTests` | 构筑入口验证修格斯限定及同名最多一张。 `SCN-A12-PRINTED-SHOGGOTH-COUNCIL-REQUIRED` |
| BQ115-2 | BQ115 水没镇区 | [前缀] 非资产 | ✅ 已核查 | BQ115_shuimeizhenqu.cs | `BqCoreAreaTests` | 实际建立资产入口拒绝本任务牌。 `SCN-BQ115-TASK-ENTERS-INVOKES-CORE-AND-CAN-MOVE-IT` |
| BQ115-3 | BQ115 水没镇区 | 进场触发：发动一次【核心】能力。你可以将本方核心角色移动至本地区。 | ✅ 已核查 | BQ115_shuimeizhenqu.cs | `BqCoreAreaTests` | 真实进场发动实际核心能力，随后可选择移动实际核心至本地区。 `SCN-BQ115-TASK-ENTERS-INVOKES-CORE-AND-CAN-MOVE-IT` |
| BQ115-4 | BQ115 水没镇区 | 持续：当你发动一次【核心】能力时，若水没镇区在本方计分区中，你可以抓一张牌。 | ✅ 已核查 | BQ115_shuimeizhenqu.cs | `BqCoreAreaTests` | 真实赢取计分后，本方实际发动核心能力时可获一次可选抓牌，来源离开计分区即撤回。 `SCN-BQ115-SCORED-CORE-INVOCATION-DIRECT-OPTIONAL-DRAW` |
| BQ116-1 | BQ116 流浪者聚居地 | [前缀] 非资产 | ✅ 已核查 | BQ116_liulangzhejujudi.cs | `BqCoreAreaTests` | 实际建立资产入口拒绝本任务牌。 `SCN-BQ116-TASK-ENTER-INVOKES-CORE-AND-OFFERS-MOVE` |
| BQ116-2 | BQ116 流浪者聚居地 | 进场触发：发动一次【核心】能力。你可以将本方核心角色移动至本地区。 | ✅ 已核查 | BQ116_liulangzhejujudi.cs | `BqCoreAreaTests` | 真实任务进场调用当前核心能力，随后可选移动实际核心。 `SCN-BQ116-TASK-ENTER-INVOKES-CORE-AND-OFFERS-MOVE` |
| BQ116-3 | BQ116 流浪者聚居地 | 持续：若流浪者聚居地在本方计分区中，打出或付费现身本方核心角色的费用减少1，且该角色牌不能被响应。 | ✅ 已核查 | BQ116_liulangzhejujudi.cs | `BqCoreAreaTests` | 真实赢取计分后，正式打出和付费现身均对实际本方核心减一，并阻止双方响应。 `SCN-BQ116-SCORED-CORE-PLAY-AND-PAID-REVEAL-ARE-DISCOUNTED-UNRESPONSIVE` |
| BQ117-1 | BQ117 失控的小镇 | 进场触发：你可以横置X个本方研究附属，然后在目标地区生成X个行尸指示物角色。 | ✅ 已核查 | BQ117_shikongdexiaozhen.cs | `BqCoreAreaTests` | 真实任务进场自选零至可横置的本方研究附属数量，按实际横置数生成同量行尸。 `SCN-BQ117-OPTIONALLY-TAP-REAL-RESEARCH-AND-GENERATE-EXACT-ZOMBIES` |
| BQ117-2 | BQ117 失控的小镇 | 赢取触发：在目标地区上每有一个本方不死生物角色，就在该地区上放置一个本方势力标志。 | ✅ 已核查 | BQ117_shikongdexiaozhen.cs | `BqCoreAreaTests` | 真实赢取后按所选地区当时的本方正面不死生物数量放本方势力。 `SCN-BQ117-REAL-TASK-WIN-COUNTS-ONLY-FRIENDLY-FACEUP-UNDEAD-AT-LOCKED-AREA` |
