# 玩家卡效果台账 · JZ 包

> **一行 = 一条效果**。「状态」列是唯一真相源，门禁测试 `EffectLedgerAuditTests` 会读它交叉校验。
> 本文件由 `python 工具/生成效果台账.py --write --pkg=JZ` 生成；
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

- 卡：**77** 张，效果条目：**162** 条
- ➖ 非效果 2 ｜ ⬜ 未开始 0 ｜ 🟡 已接线 0 ｜ ✅ 已核查 160 ｜ ⛔ 阻塞 0
- 待拆分可疑切分：**0** 条（备注列带 `⚠待拆分`，人工修文字即可）

| # | 卡号 卡名 | 效果（卡面原文） | 状态 | 实现位置 | 单测 | 备注 |
|---|---|---|---|---|---|---|
| JZ001-1 | JZ001 芙瑞雅·迪 | 触发：每当一个敌方角色被横置时，你可以支付2，若你如此做，令目标本方法师角色闪烁。 | ✅ 已核查 | JZ001_furuiyadi.cs | `JZCardBatchMTests` · `SCN-JZ001-ENEMY-TAP-FLICKER` | 敌方正面角色横置，选择场上本方法师，可付2闪烁。拒付或目标变版时不闪烁。 |
| JZ002-1 | JZ002 西姆斯教授 | 进场触发：从你的牌库中寻找一张空间法术牌，将该牌封印在西姆斯教授上，然后洗牌。 | ✅ 已核查 | JZ002_ximusijiaoshou.cs | `Sys02EnterRevealTests` · `SCN-JZ002-ENTER-REAL-SEARCH` | 真实进场后检索空间与法术交集，封在原版自身，搜索完成洗牌。仅空间法器不合格。 |
| JZ003-1 | JZ003 雪鸮信使 | [前缀] 不能被装备结附 | ✅ 已核查 | JZ003_xuexiaoxinshi.cs | `JZCardBatchB3Tests` · `SCN-JZ003-KEYWORD-NO-EQUIP-ATTACH` | 静止标志仅禁止装备，普通附属不受此项限制。此处用例核对词条声明。 |
| JZ003-2 | JZ003 雪鸮信使 | 进场触发：预测1。 | ✅ 已核查 | JZ003_xuexiaoxinshi.cs | `JzSettlementUiTests` · `SCN-JZ003-OPTIONAL-PREDICTION-STACK-UI` | 可放弃进场触发。接受后等控制者完成预测1才退出结算。 |
| JZ003-3 | JZ003 雪鸮信使 | 触发：每当一个敌方非人类角色进入本地区时，你可以支付1，然后令雪鸮信使闪烁。 | ✅ 已核查 | JZ003_xuexiaoxinshi.cs | `JZCardBatchATests` · `SCN-JZ003-PAID-CROSS-AREA` | 敌方非人类进入同区可付1，跨区也收集，闪烁对象为原版雪鸮。另见 SCN-JZ003-ARRIVAL-REVEAL。 |
| JZ004-1 | JZ004 传送门 | [前缀] 结附于目标地区 | ✅ 已核查 | JZ004_chuansongmen.cs | `JZCardBatchETests.TestJZ004_结附地区横置移动本地区角色` | 结附目标为地区，移动能力读取当前宿主地区。 |
| JZ004-2 | JZ004 传送门 | 行动，横置：选择本地区的目标本方角色或本方暗藏者，将其移动到另一个地区。 | ✅ 已核查 | JZ004_chuansongmen.cs | `Sys06PrimitiveBatchBTests` · `SCN-JZ004-MOVE-FRIENDLY` | 横置后移动同区本方角色或暗藏者，目的地须为另一地区。实测正面角色。 |
| JZ005-1 | JZ005 闪烁 | 快速行动：令目标本方角色闪烁。（将该角色翻面为暗藏者，然后将其现身至正面） | ✅ 已核查 | JZ005_shanshuo.cs | `JZFlickerTests` · `SCN-JZ005-REAL-PLAY-FLICKER` | 快速打出只指定本方角色，闪烁实际经历翻背和现身。 |
| JZ006-1 | JZ006 时空浪潮 | 行动：选择一个地区，将该地区上的所有角色和暗藏者移回其拥有者手中，然后移除该地区上的所有指示物标志，但势力标志除外。 | ✅ 已核查 | JZ006_shikonglangchao.cs | `JzWmCardWiringTests` · `SCN-JZ006-BOUNCE-AREA` | 本区角色和暗藏者回其拥有者手中，随后移除时间及毁灭等非势力标志。双身份与部分回手见 SCN-JZ006-AREA-ATTACHED-CHARACTER、SCN-JZ006-PARTIAL-BOUNCE-BLOCKS-CLEAR。 |
| JZ006-2 | JZ006 时空浪潮 | [FAQ] FAQ： ◆时空浪潮的能力可以移除该地区上的时间及毁灭标志。 | ➖ 非效果 | JZ006_shikonglangchao.cs | — | — |
| JZ007-1 | JZ007 咒法古卷 | 选择一项： ·借阅：结附于目标角色 | ✅ 已核查 | JZ007_zhoufagujuan.cs | `JZCardBatchLTests.TestJZ007_真实打出两种模式并核对候选与落点` | 打出选择借阅结附角色，或收藏结附本方秘社。实测两种候选和落点。 |
| JZ007-2 | JZ007 咒法古卷 | 触发：当咒法古卷因受此结附的角色闪烁而进入墓地时，将咒法古卷改为收藏，然后抓两张牌。 ·收藏：结附于本方秘社 | ✅ 已核查 | JZ007_zhoufagujuan.cs | `JZCardBatchLTests` · `SCN-JZ007-HOST-FLICKER-COLLECT` | 宿主闪烁导致入墓才触发。原版古卷改附本方秘社成功后才抓2。离墓反例见 SCN-JZ007-VERSION-LOCK。 |
| JZ007-3 | JZ007 咒法古卷 | 行动1，横置：预测1。 | ✅ 已核查 | JZ007_zhoufagujuan.cs | `JZCardBatchLTests` · `SCN-JZ007-PREDICT-COLLECT` | 仅收藏时可付1横置预测1。借阅时不得支付。 |
| JZ008-1 | JZ008 幸运新人 | [前缀] 屏障（该角色不能成为敌方卡牌或能力的目标。） | ✅ 已核查 | JZ008_xingyunxinren.cs | `JZCardBatchATests.TestJZ008_屏障关键词` | 真卡验证屏障词条，敌我指定分流另见 SCN-KWFAM-BARRIER。 |
| JZ009-1 | JZ009 指挥官谢尔盖，“游隼” | [前缀] 领袖 | ✅ 已核查 | JZ009_zhihuiguanxieergaiyousun.cs | `JzRemainderCardTests` · `SCN-JZ009-VARIABLE-MANA-RAPTOR` | 真卡保有领袖。本条以模板领袖声明为断言。 |
| JZ009-2 | JZ009 指挥官谢尔盖，“游隼” | 行动X：从你的牌库中寻找一张副名为“猛禽”战术小组，且印刷费用为X的角色牌，将其正面置于本地区，然后洗牌。该能力每回合只能发动一次。 | ✅ 已核查 | JZ009_zhihuiguanxieergaiyousun.cs | `JzRemainderCardTests` · `SCN-JZ009-PRINTED-COST-AND-CHARACTER` | 宣告先选付X，只检索同副名、印刷费用恰为X的角色，正面进入本地区。SCN-JZ009-ADMISSION-TURN-LIMIT-VERSION 验同版同回合拒绝重复发动及换版恢复。 |
| JZ010-1 | JZ010 “伯劳” | 创伤袭击1 | ✅ 已核查 | JZ010_bolao.cs | `JZCardBatchJTests` · `SCN-JZ010-TRAUMA-STRIKE` | 创伤袭击1，独立于致死后续触发。 |
| JZ010-2 | JZ010 “伯劳” | 触发：若有角色因“伯劳”的袭击能力而死亡，你可以将“伯劳”移动到另一个地区并潜伏。 | ✅ 已核查 | JZ010_bolao.cs | `JzRemainderCardTests` · `SCN-JZ010-LETHAL-STRIKE-RELOCATION` | 仅本卡的袭击致死时选择另一区，原版来源成功移动后潜伏。普通触发可放弃。 |
| JZ011-1 | JZ011 幸运兔脚 | [前缀] 结附于目标本方角色 | ✅ 已核查 | JZ011_xingyuntujiao.cs | `JZCardBatchETests` · `SCN-JZ011-COST-HOST-BARRIER` | 目标限定本方角色，发动前锁原宿主。 |
| JZ011-2 | JZ011 幸运兔脚 | 快速行动，牺牲幸运兔脚：受此结附的角色获得屏障直到本回合结束。预测1。 | ✅ 已核查 | JZ011_xingyuntujiao.cs | `JZCardBatchETests` · `SCN-JZ011-COST-HOST-IDENTITY` | 快速牺牲兔脚后原版宿主获屏障至回合结束。宿主变版仍独立预测1，界面见 SCN-JZ011-COST-PREDICTION-STACK-UI。 |
| JZ012-1 | JZ012 贴心旅伴 | [前缀] 灵体 | ✅ 已核查 | JZ012_tiexinlvban.cs | `Sys05KeywordFamilyTests` · `SCN-KWFAM-SPIRIT` | 持续授予自身灵体，词条消费见 DamageRules.IsSpirit 实例断言。 |
| JZ012-2 | JZ012 贴心旅伴 | 触发：当贴心旅伴进入一个地区时，在该地区的另一个目标角色上放置一个［黑刀］能力图标标志。 | ✅ 已核查 | JZ012_tiexinlvban.cs | `JZCardBatchATests` · `SCN-JZ012-CROSS-AREA-BLACK-BLADE` | 进入地区含跨区移动，目标为新地区另一角色，放一个黑刀标志。可放弃见 SCN-JZ012-OPTIONAL-ARRIVAL。 |
| JZ013-1 | JZ013 迷梦窃贼 | 触发：当敌方玩家赢得本地区的调查对抗时，你抓一张牌。 | ✅ 已核查 | JZ013_mimengqiezei.cs | `JZCardBatchDTests` · `SCN-JZ013-INVESTIGATION-ORIGINAL-SEAT` | 收集时锁定本地区和敌方调查胜者。移区或易主后由原触发席抓1，见 A2。 |
| JZ014-1 | JZ014 盛夏王廷传令官 | 行动2，横置：从你的手牌中展示一张［黑刀］和［白刀］能力图标总和少于或等于盛夏王廷传令官的仙灵角色牌，然后将该角色牌放置于本地区。 | ✅ 已核查 | JZ014_shengxiawangtingchuanlingguan.cs | `JzRemainderCardTests` · `SCN-JZ014-HAND-DISPLAY-AND-SEAT` | 付2横置，原发动席私选手中黑白刀总和不高于来源的仙灵角色，公开展示后置于原地区。另见 SCN-JZ014-PUBLIC-HAND-DISPLAY-UI。 补充证据 SCN-JZ014-PLACE-FAIRY。 |
| JZ015-1 | JZ015 仙王奥伯龙 | [前缀] 领袖 灵体 | ✅ 已核查 | JZ015_xianwangaobolong.cs | `JZCardBatchB3Tests.TestJZ015_结构` | 领袖与灵体按各自词条生效。另见 SCN-KWFAM-LEADER 和 SCN-KWFAM-SPIRIT。 |
| JZ015-2 | JZ015 仙王奥伯龙 | 持续：若你的秘社为盛夏王廷，则你正面打出仙灵牌的费用减少2。 | ✅ 已核查 | JZ015_xianwangaobolong.cs | `JZCardBatchB3Tests.TestJZ015_正面仙灵真实打出扣减二且转面撤销` | 盛夏王廷按当前秘社卡名判断，正面打出仙灵减2，转面撤销。 |
| JZ015-3 | JZ015 仙王奥伯龙 | 触发：若你的秘社为凛冬王廷，则每当一个本方仙灵角色死亡时，抓一张牌。 | ✅ 已核查 | JZ015_xianwangaobolong.cs | `JZCardBatchB3Tests` · `SCN-JZ015-WINTER-DEATH-BEFORE-SUMMER` | 本方仙灵角色死亡时确认凛冬王廷，随后转回盛夏仍抓1，见 A3。 |
| JZ016-1 | JZ016 仙后泰坦尼亚 | [前缀] 领袖 灵体 | ✅ 已核查 | JZ016_xianhoutaitanniya.cs | `JZCardBatchKTests.TestJZ016_领袖与灵体双词条` | 正面初始领袖、灵体，另受奥伯龙条件约束。 |
| JZ016-2 | JZ016 仙后泰坦尼亚 | 持续：若你操控仙王奥伯龙，则仙后泰坦尼亚失去领袖，获得屏障。 | ✅ 已核查 | JZ016_xianhoutaitanniya.cs | `JZCardBatchKTests.TestJZ016_操控奥伯龙则失去领袖并获得屏障` | 本方操控具名角色时压制自身领袖并授予屏障，前提消失即撤销。 补充证据 SCN-JZ016-OBERON-DENY-LEADER。 |
| JZ016-3 | JZ016 仙后泰坦尼亚 | 准备步骤触发：在本地区生成一个仙灵斗士角色指示物。 | ✅ 已核查 | JZ016_xianhoutaitanniya.cs | `Sys06PrimitiveBatchBTests.TestJZ016_夺控后的泰坦尼亚被牺牲_原地区为触发控制者生成` | 准备触发无目标，由触发控制者在原地区生成仙灵斗士。准备排序另见 TestMSJZ02_凛冬与泰坦尼亚准备触发可在同窗指定顺序。 补充证据 SCN-JZ016-PREP-TOKEN。 |
| JZ017-1 | JZ017 月华独角兽 | 持续：不能被卡牌或能力指定为目标。 | ✅ 已核查 | JZ017_yuehuadujiaoshou.cs | `JzRemainderCardTests` · `SCN-JZ017-UNTARGETABLE-SLUGGISH` | 双方均不可指定，非指定群体效果仍覆盖。 |
| JZ017-2 | JZ017 月华独角兽 | 持续：所有本地区的【死】角色获得迟缓。 | ✅ 已核查 | JZ017_yuehuadujiaoshou.cs | `JzRemainderCardTests` · `SCN-JZ017-PRINTED-DOMAIN-ENTRY` | 同区双方死领域角色获得迟缓，鲜血领域反例正常进场。自身取得死领域边界见 A5。 |
| JZ018-1 | JZ018 冬将军 | [前缀] 屏障 | ✅ 已核查 | JZ018_dongjiangjun.cs | `JZCardBatchMTests` · `SCN-JZ018-BARRIER-AND-MANEUVER` | 屏障阻敌方指定，本方可指定。 |
| JZ018-2 | JZ018 冬将军 | [前缀] 机动 | ✅ 已核查 | JZ018_dongjiangjun.cs | `JZCardBatchMTests` · `SCN-JZ018-BARRIER-AND-MANEUVER` | 机动触发允许跨区。 |
| JZ018-3 | JZ018 冬将军 | 持续：若你的秘社不是凛冬王廷，牺牲冬将军。 | ✅ 已核查 | JZ018_dongjiangjun.cs | `JZCardBatchMTests` · `SCN-JZ018-REQUIRES-WINTER-COURT` | 以秘社卡名为持续合法性条件，非凛冬直接规则牺牲，不入栈。 |
| JZ018-4 | JZ018 冬将军 | 持续：冬将军的防御力等于本方仙灵角色数量。你每操控一个仙灵角色，冬将军就获得［黑刀］［黑星］。 | ✅ 已核查 | JZ018_dongjiangjun.cs | `JZCardBatchHTests` · `SCN-JZ018-FAIRY-SCALING` | 防御等于本方仙灵角色数，按同一数量获得黑刀与黑星，数量变化时重算。 |
| JZ019-1 | JZ019 阿卡迪亚之桥 | 行动：将目标本方角色移动到目标地区，然后若该角色是仙灵，则其获得［黑刀］直到回合结束。 | ✅ 已核查 | JZ019_akadiyazhiqiao.cs | `JZCardBatchB3Tests.TestJZ019_移动后仙灵才获得黑刀` | 本方角色移至目标地区后，仅成功移动的仙灵获得回合内黑刀。移动失败反例见 SCN-JZ019-T01-MOVE-COMMIT-DRIVES-THEN。 |
| JZ020-1 | JZ020 秋日之歌 | 额外费用：你可以牺牲X个仙灵角色。 | ✅ 已核查 | JZ020_qiurizhige.cs | `JzRemainderCardTests` · `SCN-JZ020-FAIRY-COST-AND-TRANSFORM` | 额外牺牲仙灵可为零，按实际牺牲数锁X。 |
| JZ020-2 | JZ020 秋日之歌 | 行动：从你的牌库中寻找一张印刷费用小于或等于X的仙灵角色牌，将其置于目标地区，然后将你的牌组洗牌。若你的秘社为盛夏王廷，则将其转变为凛冬王廷。 | ✅ 已核查 | JZ020_qiurizhige.cs | `JzRemainderCardTests` · `SCN-JZ020-FAIRY-COST-AND-TRANSFORM` | 只查印刷费用不高于X的仙灵角色，置于目标地区，洗牌。盛夏转凛冬由秘社名独立判断。 |
| JZ021-1 | JZ021 仙子之翼刺青 | [前缀] 结附于目标本方人类角色 | ✅ 已核查 | JZ021_xianzizhiyiciqing.cs | `JZCardBatchBTests.TestJZ021_只能结附本方人类` | 宿主须同时满足本方和当前人类角色。 |
| JZ021-2 | JZ021 仙子之翼刺青 | 持续：受此结附的角色额外具有仙灵类别。若你具有【先手标志】，该角色获得屏障。 | ✅ 已核查 | JZ021_xianzizhiyiciqing.cs | `JZCardBatchBTests` · `SCN-JZ021-GRANT-FAIRY` | 宿主持续获得仙灵，屏障另按先手标志开关，两个前提独立。 |
| JZ021-3 | JZ021 仙子之翼刺青 | 行动，横置，牺牲一个仙灵角色：在目标角色上放置一个［黑刀］能力图标标志。 | ✅ 已核查 | JZ021_xianzizhiyiciqing.cs | `Jz021ActivationCancelTests` · `SCN-JZ021-CANCEL-RELEASES-LOCK` | 指定角色后横置并牺牲本方仙灵，成功放一个黑刀。目标和牺牲窗取消均不扣费且解锁。 |
| JZ022-1 | JZ022 暗夜游掠者 | 进场触发：若有敌方玩家的手牌数量少于或等于三张，则在本地区上放置一个本方势力标志。 | ✅ 已核查 | JZ022_anyeyoulvezhe.cs | `Sys02EnterRevealTests` · `SCN-JZ022-ENTER-RESOLUTION-HAND-THRESHOLD` | 进场先收集，结算时查原触发席的对手是否至多三张手牌，满足才在本地区放势力，见 A4。 |
| JZ023-1 | JZ023 血宴召集人 | 触发：当另一个本方吸血鬼角色在本地区现身时，你可以支付1，然后在该角色上放置一个［黑刀］能力图标标志，然后目标玩家弃一张手牌。 | ✅ 已核查 | JZ023_xueyanzhaojiren.cs | `JzRemainderCardTests` · `SCN-JZ023-PAID-UNCOVER` | 同区另一己方吸血鬼现身后先指定玩家，可付1给现身者放黑刀，成功才弃牌。变版见 SCN-JZ023-UNCOVERED-ROLE-VERSION。 |
| JZ024-1 | JZ024 卡迪纳追迹人 | 现身触发：若有敌方玩家的手牌数量少于或等于三张，则该玩家牺牲一个本地区的角色。 | ✅ 已核查 | JZ024_kadinazhuijiren.cs | `Sys02EnterRevealTests` · `SCN-JZ024-UNCOVER-RESOLUTION-HAND-THRESHOLD` | 现身先收集，结算才查对手手牌至多三张，符合时由其牺牲同区角色，见 A4。 |
| JZ025-1 | JZ025 卡迪纳猎杀者 | 进场触发：目标玩家随机选择一张手牌，将该牌封印在卡迪纳猎杀者上。 | ✅ 已核查 | JZ025_kadinalieshazhe.cs | `Sys02EnterRevealTests` · `SCN-JZ025-ENTER-SEAL-HOST-LOST` | 进场先指定玩家，随机封印一张手牌到原版自身。来源离场不移动手牌。正例见 SCN-JZ025-ENTER-REAL-SEAL。 |
| JZ026-1 | JZ026 袖中毒物 | [前缀] 隐匿 不能被装备结附 | ✅ 已核查 | JZ026_xiuzhongduwu.cs | `JZCardBatchKTests` · `SCN-JZ026-STEALTH-NOATTACH` | 隐匿和禁止装备各自声明，禁令不扩至所有附属。 |
| JZ026-2 | JZ026 袖中毒物 | 触发：当袖中毒物在暗藏者状态被敌方玩家检视或消灭时，若你的资产区具有【蓝蓝】，则随机消灭一个本地区上印刷费用最低的敌方角色。 | ✅ 已核查 | JZ026_xiuzhongduwu.cs | `JzWmCardWiringTests` · `SCN-JZ026-BLUE-AT-TRIGGER` | R102 检视或消灭事件按敌方致因和暗藏状态收集，发动要求双蓝，结算不重查。最低印刷费用含地区附属角色，见 SCN-JZ026-LOWEST-COST-DUAL-ROLE。 |
| JZ027-1 | JZ027 哈达莎·爱弗罗德 | 现身触发：你获得本地区的目标人类角色的操控权，该角色额外获得奴仆类别。该能力持续到哈达莎·爱弗罗德离场为止。 | ✅ 已核查 | JZ027_hadashaaifuluode.cs | `JzRemainderCardTests` · `SCN-JZ027-TARGET-FLIP-RETURNS-CONTROL` | R103、R104 原版来源夺控本地区人类并授奴仆。夺控前任一端变版失效，完成后目标翻背或来源离场清账。重叠夺控见 SCN-JZ027-TARGET-FLIP-OVERLAPPING-CONTROL。 补充证据 SCN-JZ027-SOURCE-BOUND-CONTROL。 |
| JZ028-1 | JZ028 霍瓦特·爱弗罗德 | [前缀] 领袖 袭击2 | ✅ 已核查 | JZ028_huowateaifuluode.cs | `JZCardBatchKTests` · `SCN-JZ028-LEADER-STRIKE2` | 领袖及袭击2各自注册。 |
| JZ028-2 | JZ028 霍瓦特·爱弗罗德 | 触发：每当敌方玩家弃牌时，自你牌库顶的四张牌中寻找一张吸血鬼角色牌，将该牌展示后以暗藏者状态置于本地区，然后将其余的牌洗回牌库。 | ✅ 已核查 | JZ028_huowateaifuluode.cs | `JzPackageAuditTests` · `SCN-JZ028-SEARCH-PUBLIC-DISPLAY-BEFORE-LANDING` | 敌方弃牌后只查顶四张中的吸血鬼角色，选择并公开展示后暗藏进本地区，余牌洗回。挂起见 SCN-JZ028-DISCARD-SEARCH-TOP。 |
| JZ029-1 | JZ029 锐齿颈环 | [前缀] 非资产 结附于本方秘社 | ✅ 已核查 | JZ029_ruichijinghuan.cs | `JZCardBatchDTests` · `SCN-JZ029-KEYWORD-NONASSET` | 不能作为资产，只能结附本方秘社。 |
| JZ029-2 | JZ029 锐齿颈环 | 进场触发：目标玩家弃一张手牌。 | ✅ 已核查 | JZ029_ruichijinghuan.cs | `JzContractCompletionTests` · `SCN-JZ029-ENTER-DISCARD-LIFECYCLE` | 指定玩家由该席自选弃1，未回包前不提前移动。 |
| JZ029-3 | JZ029 锐齿颈环 | 触发：当一个本方吸血鬼角色现身时，你可以将锐齿颈环移回其拥有者手中。 | ✅ 已核查 | JZ029_ruichijinghuan.cs | `JZCardBatchATests` · `SCN-JZ029-SOURCE-IDENTITY` | 本方吸血鬼角色现身时可放弃，接受后仅原版颈环回拥有者手中。 |
| JZ030-1 | JZ030 末世论者 | [前缀] 公开 时间标志1 | ✅ 已核查 | JZ030_moshilunzhe.cs | `JZCardBatchETests` · `SCN-JZ030-ENTER-TIME-MARKER` | 公开禁止暗藏派遣，进场强制放一个时间标志。公开另见 SCN-JZ030-PUBLIC-KEYWORD。 |
| JZ030-2 | JZ030 末世论者 | 死亡触发：预测X，X等于末世论者上的时间标志数量。 | ✅ 已核查 | JZ030_moshilunzhe.cs | `JZCardBatchETests` · `SCN-JZ030-DEATH-PREDICT-ZERO-AND-REENTRY` | 只读本次死亡时的时间标志数，零不弹窗。同一实例再次死亡按新快照。 |
| JZ031-1 | JZ031 破茧者秘教线人 | 死亡触发：在本地区上放置一个本方势力标志。 | ✅ 已核查 | JZ031_pojianzhemijiaoxianren.cs | `JZCardBatchATests` · `SCN-JZ031-LOCAL-DEATH-MARK` | 自身死亡在死亡地区放本方势力1。放弃见 SCN-JZ-ORDINARY-TRIGGERS-CAN-DECLINE。 |
| JZ032-1 | JZ032 癫狂的先知 | 持续：若位于已毁灭的地区，则癫狂的先知获得［黑星］［黑星］和声望。 | ✅ 已核查 | JZ032_diankuangdexianzhi.cs | `JzBatch8FixTests` · `SCN-JZ032-ADMISSION-DESTROYED-AREA-FAME` | 自身处于毁灭地区才有两枚黑星与声望。黑星变化见 TestJZ032_已毁灭地区才获得黑星。 |
| JZ032-2 | JZ032 癫狂的先知 | 行动1，牺牲癫狂的先知：将一张名为诅咒沙漏的牌从本方墓地中放置进场，并结附于本地区。 | ✅ 已核查 | JZ032_diankuangdexianzhi.cs | `JzContractCompletionTests` · `SCN-JZ032-HOURGLASS-SEARCH-LIFECYCLE` | 先付1并牺牲自身，原地区锁定。答复时才把本方墓地的诅咒沙漏结附当地，失效候选不迁区。 |
| JZ033-1 | JZ033 蚀日星魔 | 额外费用：每有一个已毁灭的地区，正面打出蚀日星魔的所需费用减少2。 | ✅ 已核查 | JZ033_shirixingmo.cs | `JZCardBatchMTests` · `SCN-JZ033-DISCOUNT-EXPR` | 正面打出时每个已毁灭地区减2。 |
| JZ033-2 | JZ033 蚀日星魔 | 进场强制触发：对已毁灭地区上的所有角色造成一点伤害。 | ✅ 已核查 | JZ033_shirixingmo.cs | `JZCardBatchMTests` · `SCN-JZ033-ENTER-REAL-DAMAGE` | 强制进场给已毁灭地区的所有正面角色各1伤害，含自身，未毁灭地区不受影响。 |
| JZ034-1 | JZ034 主祭伊兹帕帕洛特 | [前缀] 领袖 | ✅ 已核查 | JZ034_zhujiyizipapaluote.cs | `JZCardBatchB3Tests` · `SCN-JZ034-KEYWORD-LEADER` | 真卡声明领袖。 |
| JZ034-2 | JZ034 主祭伊兹帕帕洛特 | 进场触发：牺牲另一个本地区的角色，然后毁灭本地区。 | ✅ 已核查 | JZ034_zhujiyizipapaluote.cs | `Jz034SacrificeThenDestroyTests` · `SCN-JZ034-SACRIFICE-REQUIRED` | 本地区另一己方角色实际牺牲后才毁灭本地。空候选或失败不毁灭。 |
| JZ034-3 | JZ034 主祭伊兹帕帕洛特 | 触发：每当另一个角色死亡时，在目标已毁灭地区上放置一个本方势力标志。 | ✅ 已核查 | JZ034_zhujiyizipapaluote.cs | `JZCardBatchITests` · `SCN-JZ034-DESTROYED-AREA-CHOICE` | 另一角色死亡才触发。目标限已毁灭地区，含本地，允许在其上放势力。 |
| JZ035-1 | JZ035 思维湮灭 | 行动：牺牲所有本方宿主角色。然后将这些角色牌从墓地移回场上，且分别置于其之前所在的地区。 | ✅ 已核查 | JZ035_siweiyanmie.cs | `JzWmCardWiringTests` · `SCN-JZ035-SEIZED-HOST-RETURNS-TO-OWNER` | 牺牲全体本方宿主后按拥有者回各自原地区。B3 已验证夺控情形。部分牺牲失败见 SCN-JZ035-PARTIAL-SACRIFICE-BLOCKS-RETURN。 |
| JZ036-1 | JZ036 血祭 | 额外费用：牺牲X个角色。 | ✅ 已核查 | JZ036_xueji.cs | `JzRemainderCardTests` · `SCN-JZ036-SINGLE-CARD-OR-AREA` | 单槽指定角色、附属或地区后支付实际牺牲数量，X可为零。 |
| JZ036-2 | JZ036 血祭 | 行动：在目标角色、附属或地区上放置X个时间标志，然后若该地区有四个或更多时间标志，则毁灭该地区。 | ✅ 已核查 | JZ036_xueji.cs | `JzRemainderCardTests` · `SCN-JZ036-ZERO-COST-AND-LOST-TARGET` | 按目标所在地区合计时间，满四毁灭。X为零也判阈值，目标变版不再毁灭。秘社宿主见 SCN-JZ036-COUNCIL-HOST-FAIL-CLOSED。 补充证据 SCN-JZ036-SINGLE-CARD-OR-AREA。 |
| JZ037-1 | JZ037 终焉 | 行动：消灭所有角色、暗藏者和附属，毁灭所有地区。 | ✅ 已核查 | JZ037_zhongyan.cs | `Sys06PrimitiveBatchBTests` · `SCN-JZ037-DESTROY-ALL-THEN-AREAS` | 无指定对象，先批量消灭角色、暗藏者和附属，再毁灭地区。同批死亡监听另见 SCN-JZ038-DEATH-BATCH-PROVIDER。 |
| JZ038-1 | JZ038 仪式雕像 | [前缀] 结附于本方秘社 | ✅ 已核查 | JZ038_yishidiaoxiang.cs | `JZCardBatchKTests.TestJZ038_结附于本方秘社` | 仅本方秘社可接受结附。 |
| JZ038-2 | JZ038 仪式雕像 | 触发：每当一个本方宿主角色死亡时，其 | ✅ 已核查 | JZ038_yishidiaoxiang.cs | `JzWmLifecyclePrimitiveTests` · `SCN-JZ038-STATUE-FILTER` | 与下一行同属 JZ038_2_AdditionalHostDeath。只扩增本方宿主角色死亡触发，非宿主不扩增。 |
| JZ038-3 | JZ038 仪式雕像 | 死亡触发能力额外触发一次。 | ✅ 已核查 | JZ038_yishidiaoxiang.cs | `JzWmCardWiringTests` · `SCN-JZ038-DEATH-BATCH-PROVIDER` | R105 原死亡触发及额外副本各自入栈、各自选择。同批死亡仍保留扩增，雕像不额外建立第三条触发。独立选择见 SCN-JZ038-EXTRA-DEATH-TRIGGER。 |
| JZ039-1 | JZ039 恶魔刺青 | [前缀] 结附于目标人类角色 | ✅ 已核查 | JZ039_emociqing.cs | `JZCardBatchBTests.TestJZ039_结构` | 宿主目标为当前人类角色。 |
| JZ039-2 | JZ039 恶魔刺青 | 持续：受此结附的角色获得［黑刀］和杀伤1，且额外具有恶魔类别。 | ✅ 已核查 | JZ039_emociqing.cs | `JZCardBatchBTests` · `SCN-JZ039-GRANT-HOST` | 结附期间给宿主黑刀、杀伤1及恶魔类别，图标与战斗属性同步。 |
| JZ039-3 | JZ039 恶魔刺青 | 行动1，横置，牺牲一个恶魔角色：目标敌方玩家牺牲一个角色。 | ✅ 已核查 | JZ039_emociqing.cs | `Sys04Batch3Tests` · `SCN-JZ039-SACRIFICE-REAL` | 先付1、横置并实际牺牲恶魔，目标敌方玩家另选自己一个角色牺牲。 |
| JZ040-1 | JZ040 蚀刻头骨 | [前缀] 结附于目标地区 | ✅ 已核查 | JZ040_shiketougu.cs | `JZCardBatchETests` · `SCN-JZ040-TARGET-AREA` | 结附目标是地区，行动另指定角色或附属。 |
| JZ040-2 | JZ040 蚀刻头骨 | 行动，牺牲蚀刻头骨：在目标角色或附属上放置一个时间标志，然后若该地区有四个或更多时间标志，则毁灭该地区。 | ✅ 已核查 | JZ040_shiketougu.cs | `JZCardBatchETests` · `SCN-JZ040-TARGET-AREA` | 先牺牲本卡，再给指定目标放时间1，按目标所在地区合计达四才毁灭。 |
| JZ041-1 | JZ041 衰败之环 | [前缀] 结附于目标角色 | ✅ 已核查 | JZ041_shuaibaizhihuan.cs | `Sys02EnterRevealTests` · `SCN-JZ041-ENTER-REAL-PREDICT` | 结附目标角色，进场事件由真实结附触发。 |
| JZ041-2 | JZ041 衰败之环 | 进场触发：预测2。 | ✅ 已核查 | JZ041_shuaibaizhihuan.cs | `Sys02EnterRevealTests` · `SCN-JZ041-ENTER-REAL-PREDICT` | 进场可预测2，作用于控制者牌库。 |
| JZ041-3 | JZ041 衰败之环 | 触发：每当受到此结附的角色受到伤害时，对该角色额外造成1点创伤。 | ✅ 已核查 | JZ041_shuaibaizhihuan.cs | `Sys06PrimitiveBatchBTests` · `SCN-JZ041-HOST-EXTRA-TRAUMA` | 只监听宿主受伤，向事件宿主额外造成1创伤。 |
| JZ042-1 | JZ042 末日钟降临 | 唯一 末日钟降临不能被响应 额外费用：每有一个已毁灭的地区，打出末日钟降临的所需费用减少4。 额外费用：自本方卡牌上移除X个时间标志，使打出末日钟降临的所需费用减少X。 | ✅ 已核查 | JZ042_morizhongjianglin.cs | `JzRemainderCardTests` · `SCN-JZ042-OPTIONAL-DISCOUNT-PLAY` | 唯一构筑见 SCN-JZ042-DECKBUILDER-ROUNDTRIP。每个毁灭地区减4，可再移除己方时间标志减费，支持零。打出后不可响应。 |
| JZ042-2 | JZ042 末日钟降临 | 行动：将你的秘社牌替换为末日钟。 | ✅ 已核查 | JZ042_morizhongjianglin.cs | `JzRemainderCardTests` · `SCN-JZ042-DOOMSDAY-COUNCIL` | 结算将旧秘社移出并替换为末日钟。替换不清核心区，核心保留由跨包用例覆盖。 补充证据 SCN-JZ042-OPTIONAL-DISCOUNT-PLAY。 |
| JZ043-1 | JZ043 武装市民 | [前缀] 公开 只能打出在城市地区。 | ✅ 已核查 | JZ043_wuzhuangshimin.cs | `JzRemainderCardTests` · `SCN-JZ-CITY-PLAY-GATE` | 公开且仅限城市打出，非城市不扣费。公开声明另见 SCN-JZ043-KEYWORD-PUBLIC。 |
| JZ043-2 | JZ043 武装市民 | 进场触发：在本地区的目标角色上放置一个锁定标志。若该角色上已有锁定标志，则改为对其造成1点伤害。 | ✅ 已核查 | JZ043_wuzhuangshimin.cs | `Sys02EnterRevealTests` · `SCN-JZ043-ENTER-REAL-BRANCH` | 选同区角色后按已有锁定标志分支。已有则伤害1，否则放标志1，互斥。 |
| JZ044-1 | JZ044 洛杉矶巡警 | [前缀] 公开 | ✅ 已核查 | JZ044_luoshanjixunjing.cs | `Sys05KeywordFamilyTests` · `SCN-KWFAM-PUBLIC` | 公开使暗藏派遣被拒。 |
| JZ044-2 | JZ044 洛杉矶巡警 | 护卫1 | ✅ 已核查 | JZ044_luoshanjixunjing.cs | `Sys05KeywordFamilyTests` · `SCN-KWFAM-GUARD` | 护卫1落入实际属性。 |
| JZ044-3 | JZ044 洛杉矶巡警 | 只能打出在城市地区。 | ✅ 已核查 | JZ044_luoshanjixunjing.cs | `JzRemainderCardTests` · `SCN-JZ-CITY-PLAY-GATE` | 只允许在城市打出，非城市拒绝且不扣费。 |
| JZ044-4 | JZ044 洛杉矶巡警 | 进场触发：将本地区的目标罪犯角色翻面为暗藏者，然后抓一张牌。 | ✅ 已核查 | JZ044_luoshanjixunjing.cs | `JZCardBatchB3Tests.TestJZ044_罪犯翻面并抓牌` | 进场指定同区当前罪犯，成功翻为暗藏者后才抓1。依赖关系由 TestJZ044_结构 检查。 |
| JZ045-1 | JZ045 警用直升机 | [前缀] 公开 | ✅ 已核查 | JZ045_jingyongzhishengji.cs | `JZCardBatchETests` · `SCN-JZ045-PRINTED-PUBLIC-MANEUVER` | 公开使暗藏派遣被拒。 |
| JZ045-2 | JZ045 警用直升机 | [前缀] 机动 | ✅ 已核查 | JZ045_jingyongzhishengji.cs | `JZCardBatchETests` · `SCN-JZ045-ACTUAL-MANEUVER` | 对抗前机动可移动到另一区。 |
| JZ045-3 | JZ045 警用直升机 | 只能打出在城市地区。 | ✅ 已核查 | JZ045_jingyongzhishengji.cs | `JzRemainderCardTests` · `SCN-JZ-CITY-PLAY-GATE` | 只允许在城市打出，非城市拒绝且不扣费。 |
| JZ045-4 | JZ045 警用直升机 | 进场触发：选择一项： ·在本地区的目标角色或暗藏者上放置一个锁定标志。 ·消灭位于本地区，且其上有锁定标志的目标角色或暗藏者。 | ✅ 已核查 | JZ045_jingyongzhishengji.cs | `JZCardBatchETests` · `SCN-JZ045-LOCKED-TARGET` | 第一项可指定同区角色或暗藏者放锁定，含自身。第二项只消灭锁定目标。另见 SCN-JZ045-MODE-SELF-TARGET。 |
| JZ046-1 | JZ046 狴犴铜雕 | [前缀] 结附于目标地区 | ✅ 已核查 | JZ046_biantongdiao.cs | `JZCardBatchETests` · `SCN-JZ046-INSPECT-CROOK` | 结附地区，检视对象限本地区暗藏者。 |
| JZ046-2 | JZ046 狴犴铜雕 | 行动，横置：检视本地区的目标暗藏者，若该暗藏者的正面是罪犯类别，则将其横置，并在其上放置一个锁定标志。 | ✅ 已核查 | JZ046_biantongdiao.cs | `JzRemainderCardTests` · `SCN-JZ046-INSPECT-SEAT-AND-SETTLEMENT` | B6 原发动席私下检视，完成后按正面印刷罪犯判定横置与锁定。临时授予罪犯不符条件，另见 SCN-JZ046-INSPECT-CROOK。 |
| JZ047-1 | JZ047 雷鸟 | [前缀] 公开 | ✅ 已核查 | JZ047_leiniao.cs | `JZCardBatchATests` · `SCN-JZ047-KEYWORDS-DECLARED` | 公开，禁止派遣暗藏。 |
| JZ047-2 | JZ047 雷鸟 | [前缀] 机动 | ✅ 已核查 | JZ047_leiniao.cs | `Sys03VersionLockTests` · `SCN-JZ047-MANEUVER-REAL-MOVE` | 机动触发在来源换版后不得移动。 |
| JZ047-3 | JZ047 雷鸟 | [前缀] 屏障 | ✅ 已核查 | JZ047_leiniao.cs | `JZCardBatchATests` · `SCN-JZ047-KEYWORDS-DECLARED` | 正面具有屏障。 |
| JZ047-4 | JZ047 雷鸟 | [前缀] 非资产 | ✅ 已核查 | JZ047_leiniao.cs | `JZCardBatchATests` · `SCN-JZ047-KEYWORDS-DECLARED` | 非资产属于卡级资格。 |
| JZ047-5 | JZ047 雷鸟 | [前缀] 不能被附属结附 | ✅ 已核查 | JZ047_leiniao.cs | `JZCardBatchATests` · `SCN-JZ047-ATTACHMENT-BAN` | 所有附属均不得结附，覆盖普通打出与效果结附。 |
| JZ048-1 | JZ048 街头劫匪 | 持续：若本地区有其他本方罪犯角色，则街头劫匪获得［黑星］和+1防御力。 | ✅ 已核查 | JZ048_jietoujiefei.cs | `JZCardBatchCTests` · `SCN-JZ048-LOCAL-CROOK-PREREQUISITE` | 同区另一己方正面罪犯使黑星与防御同步增加，离场撤销。自身、暗藏者和敌方不计。 |
| JZ049-1 | JZ049 蹒跚行尸 | 迟缓（该角色横置进场） | ✅ 已核查 | JZ049_panshanxingshi.cs | `Sys05KeywordFamilyTests` · `SCN-KWFAM-SLOW` | 迟缓使其实际横置进场。 |
| JZ049-2 | JZ049 蹒跚行尸 | 进场触发：将目标玩家牌库顶的两张牌置于其墓地。 | ✅ 已核查 | JZ049_panshanxingshi.cs | `Sys02EnterRevealTests` · `SCN-JZ049-ENTER-REAL-MILL` | 进场指定玩家，其牌库顶两张进其墓地。 |
| JZ050-1 | JZ050 墓穴食尸鬼 | 现身触发：从你的牌库中寻找一张【死】领域的角色牌，将该牌置于你的墓地，然后洗牌。 | ✅ 已核查 | JZ050_muxueshishigui.cs | `WmFeedbackD3Tests` · `SCN-WM033-FAMOUS-AFTER-JZ050-SEARCH-REPLY` | 现身私选己方牌库死领域角色，回包后以效果送墓并洗牌。检索允许引起传闻。 |
| JZ051-1 | JZ051 温迪戈 | 进场触发：从你牌库顶的八张牌中寻找任意数量名为无名尸体的牌，将这些牌放置于本地区，然后将其余的牌洗回牌库。 墓地 | ✅ 已核查 | JZ051_wendige.cs | `JzRemainderCardTests` · `SCN-JZ051-TOP-EIGHT-CORPSES` | 只从牌库顶八张取任意张完整同名无名尸体进本区，余牌洗回。末尾“墓地”修饰下一行。 |
| JZ051-2 | JZ051 温迪戈 | 行动：将本方墓地中三张名为无名尸体的牌封印在本方秘社上：将温迪戈从墓地放置进场。 | ✅ 已核查 | JZ051_wendige.cs | `JzRemainderCardTests` · `SCN-JZ051-GRAVEYARD-PAYMENT-REPLIES` | 墓地行动必须封印三张不同实例到本方秘社，支付后原版自身正面回选定地区。数量、重复、失效与取消见 B7。 补充证据 SCN-JZ051-GRAVEYARD-RETURN。 |
| JZ052-1 | JZ052 大维齐尔迈哈穆德 | [前缀] 领袖 | ✅ 已核查 | JZ052_daweiqiermaihamude.cs | `Sys05KeywordFamilyTests` · `SCN-KWFAM-LEADER` | 领袖按真实授予断言。 |
| JZ052-2 | JZ052 大维齐尔迈哈穆德 | 持续：你不能从手牌中正面打出角色牌。 | ✅ 已核查 | JZ052_daweiqiermaihamude.cs | `Sys02NonHandPlayTests` · `SCN-JZ052-HAND-BLOCK` | 仅禁止本方从手牌正面打出角色。 |
| JZ052-3 | JZ052 大维齐尔迈哈穆德 | 持续：你可以从墓地中正面打出【死】领域的角色牌，就如同其在你手中一样。 | ✅ 已核查 | JZ052_daweiqiermaihamude.cs | `Sys02NonHandPlayTests` · `SCN-JZ052-GRAVE-REAL-PLAY` | 放行本方墓地死领域角色真实打出。取消与撤权见 SCN-SYS03A-GRAVE-PLAY-PERMISSION。 |
| JZ053-1 | JZ053 尸舞舒拉密兹 | 进场触发：将你墓地中的目标【死】角色牌置于你的手中。 | ✅ 已核查 | JZ053_shiwushulamizi.cs | `Sys02EnterRevealTests` · `SCN-JZ053-ENTER-REAL-RECUR` | 指定己方墓地一张死领域角色，结算移至手牌。 |
| JZ053-2 | JZ053 尸舞舒拉密兹 | 触发：每当一张角色牌离开你的墓地时，在目标地区生成一个行尸指示物角色。 | ✅ 已核查 | JZ053_shiwushulamizi.cs | `JZCardBatchITests` · `SCN-JZ053-LEAVE-GRAVE-ZOMBIE` | 本方墓地角色牌离墓触发，选择目标地区生成一个行尸。入墓反例见 TestJZ053_进入墓地不触发离开墓地。 |
| JZ054-1 | JZ054 阿塔玛斯奉献仪式 | 快速行动：目标玩家牺牲一个角色。 | ✅ 已核查 | JZ054_atamasifengxianyishi.cs | `Sys04Batch3Tests` · `SCN-JZ054-TARGET-SACRIFICE-REAL` | 快速打出指定玩家，由该玩家自行选择角色牺牲。 |
| JZ055-1 | JZ055 传奇落幕 | 传奇落幕不能被响应。 | ✅ 已核查 | JZ055_chuanqiluomu.cs | `JZCardBatchMTests` · `SCN-JZ055-DESTROY-UNIQUE` | 快速行动本身不可响应，入栈后阻止响应。 |
| JZ055-2 | JZ055 传奇落幕 | 快速行动：消灭目标独有角色。 | ✅ 已核查 | JZ055_chuanqiluomu.cs | `JZCardBatchMTests` · `SCN-JZ055-DESTROY-UNIQUE` | 只消灭指定的独有角色，普通角色不满足限制。 |
| JZ056-1 | JZ056 亡者之夜 | [前缀] 结附于本方秘社 | ✅ 已核查 | JZ056_wangzhezhiye.cs | `JzRemainderCardTests` · `SCN-JZ056-CHOSEN-CATEGORY-AURAS` | 真实结附本方秘社，光环挂在附属上。 |
| JZ056-2 | JZ056 亡者之夜 | 进场触发：选择食尸鬼、行尸或骷髅类别。 | ✅ 已核查 | JZ056_wangzhezhiye.cs | `JzRemainderCardTests` · `SCN-JZ056-CATEGORY-TRIGGER-SEAT` | 进场后原触发席从食尸鬼、行尸、骷髅中选一项并记录，夺控不改变选卡席。 补充证据 SCN-JZ056-CHOSEN-CATEGORY-AURAS。 |
| JZ056-3 | JZ056 亡者之夜 | 持续：你所选择的类别之本方角色获得［白星］和+1防御力。若你的墓地中有七张或更多牌，则这些角色再获得［黑刀］和创伤1。 | ✅ 已核查 | JZ056_wangzhezhiye.cs | `JzRemainderCardTests` · `SCN-JZ056-CHOSEN-CATEGORY-AURAS` | 选定类别的本方角色获白星和防御1，墓地达七再获黑刀和创伤1。阈值改变重算。选择前告警见复核报告。 |
| JZ057-1 | JZ057 骷髅纹身 | [前缀] 结附于目标人类角色 | ✅ 已核查 | JZ057_kulouwenshen.cs | `JZCardBatchDTests` · `SCN-JZ057-HOST-GRANT` | 结附对象限当前人类角色。 |
| JZ057-2 | JZ057 骷髅纹身 | 持续：受此结附的角色获得 +1防御力，且额外具有不死生物和骷髅类别。 | ✅ 已核查 | JZ057_kulouwenshen.cs | `JZCardBatchDTests` · `SCN-JZ057-HOST-GRANT` | 结附期间宿主同时获得防御1、不死生物及骷髅。 |
| JZ057-3 | JZ057 骷髅纹身 | 行动1，横置，牺牲一个不死生物角色：将目标玩家牌库顶的两张牌置于其墓地。若所牺牲的是骷髅角色，则你可以抓一张牌。 | ✅ 已核查 | JZ057_kulouwenshen.cs | `JZCardBatchGTests` · `SCN-JZ057-PAID-SACRIFICE-SNAPSHOT` | 付1横置并牺牲不死生物，目标玩家磨二。是否可抓一张按各次牺牲时的骷髅身份，另见 SCN-JZ057-GRANT-UNDEAD-MILL。 |
| JZ058-1 | JZ058 噩梦残像 | [前缀] 灵体 | ✅ 已核查 | JZ058_emengcanxiang.cs | `Sys05KeywordFamilyTests` · `SCN-KWFAM-SPIRIT` | 真实正面角色按灵体判定。 |
| JZ058-2 | JZ058 噩梦残像 | 现身触发：遏制1。 | ✅ 已核查 | JZ058_emengcanxiang.cs | `JzRemainderCardTests` · `SCN-JZ058-JZ074-CURB-SETTLEMENT` | 现身后遏制1。零标志不牺牲角色，多地区由对手选择。付费现身排序另见 TestF01_JZ058与JZ064付费现身同窗两条且顺序可换。 |
| JZ059-1 | JZ059 骇人畸变体 | 死亡触发：对本地区的目标角色造成1点创伤。 | ✅ 已核查 | JZ059_hairenjibianti.cs | `JZCardBatchATests` · `SCN-SYS01B-JZ059-DEATH-TRAUMA` | 仅自身死亡时取死亡地区目标角色，造成创伤1。 |
| JZ060-1 | JZ060 失控宿主 | 死亡触发：在本地区生成一个梦魇角色指示物。 | ✅ 已核查 | JZ060_shikongsuzhu.cs | `JZCardBatchB3Tests` · `SCN-JZ060-LOCAL-DEATH-NIGHTMARE` | 自身死亡在死亡地区生成一个 TK005 梦魇，外区数量不变。 |
| JZ061-1 | JZ061 暗夜访客 | 死亡触发：从你的牌库中寻找一张名为噩梦残像的角色牌，展示该牌后置于你的手中，然后洗牌。 | ✅ 已核查 | JZ061_anyefangke.cs | `JzPackageAuditTests` · `SCN-JZ061-SEARCH-PUBLIC-DISPLAY-BEFORE-LANDING` | 自身死亡后精确查找噩梦残像角色，展示后入手并洗牌。近似名和同名附属反例见 SCN-JZ061-SEARCH-ROLE-AND-EXACT-NAME。 |
| JZ062-1 | JZ062 幻境之茧 | 不能移动 | ✅ 已核查 | JZ062_huanjingzhijian.cs | `JZFeedback20261123Tests` · `SCN-JZ062-FORCED-MOVE-REFUSED` | 不能移动，实测桥的效果移动也被拒绝。 |
| JZ062-2 | JZ062 幻境之茧 | 进场触发：从你的牌库中寻找一张印刷费用小于或等于3费的非人类【紫】角色牌，将该牌封印在幻境之茧上，然后洗牌。 | ✅ 已核查 | JZ062_huanjingzhijian.cs | `Sys02EnterRevealTests` · `SCN-JZ062-ENTER-REAL-SEARCH` | 进场搜索印刷费用至多3的紫色非人类角色，封在原版自身并洗牌。 |
| JZ063-1 | JZ063 噬想兽 | 进场触发：横置本地区上具有［黑眼］或［白眼］能力图标的目标角色。 | ✅ 已核查 | JZ063_shixiangshou.cs | `JZCardBatchMTests` · `SCN-JZ063-LOCAL-EYE-TARGET` | 同区按实际黑眼或白眼取角色，含资格满足的自己，外区排除。回包后横置。 |
| JZ063-2 | JZ063 噬想兽 | 持续：若噬想兽被封印中，你可以如同其在手上一样将其正面打出。（你仍需要支付其费用，且需满足其忠诚需求。） | ✅ 已核查 | JZ063_shixiangshou.cs | `Sys02NonHandPlayTests` · `SCN-JZ063-SEALED-REAL-PLAY` | 封印区只授予自身正面打出许可。仍须声明地区、满足忠诚并支付费用。面板见 SCN-JZ063-SEALED-PLAY-UI。 |
| JZ064-1 | JZ064 幽灵鲸 | [前缀] 灵体 | ✅ 已核查 | JZ064_youlingjing.cs | `Sys05KeywordFamilyTests` · `SCN-KWFAM-SPIRIT` | 正面灵体按真实伤害规则判定。 |
| JZ064-2 | JZ064 幽灵鲸 | 触发：当另一个本方灵体角色进场或一张本方灵体角色牌被封印时，将你牌库底的一张牌置于手中。 | ✅ 已核查 | JZ064_youlingjing.cs | `JzRemainderCardTests` · `SCN-JZ064-CURRENT-SPIRIT-ENTER` | 另一己方灵体角色进场或本方灵体角色牌被封印，取牌库底牌入手，不算抓牌。自封及禁抓环境见 SCN-JZ064-SELF-AND-ALLY-SEAL、SCN-JZ064-BOTTOM-PLACE-NOT-DRAW。 |
| JZ065-1 | JZ065 葛丽特和汉塞尔 | 强制触发：当葛丽特和汉塞尔封印着三张或更多牌时，转变。 | ✅ 已核查 | JZ065_gelitehehansaier.cs | `Jz065SealThresholdTests` · `SCN-JZ065-SEAL-THRESHOLD-TRANSFORM` | 自身封印满三张强制转变一次，普通封印及调试入口均验证。转变面另列。 |
| JZ066-1 | JZ066 沉眠的海拉忒密沃森 | [前缀] 屏障 | ✅ 已核查 | JZ066_chenmiandehailatemiwosen.cs | `JZCardBatchKTests` · `SCN-JZ066-BARRIER` | 原面具有屏障。 |
| JZ066-2 | JZ066 沉眠的海拉忒密沃森 | 持续：所有玩家在非抓牌步骤不能抓牌。 | ✅ 已核查 | JZ066_chenmiandehailatemiwosen.cs | `JZCardBatchLTests` · `SCN-JZ066-DRAW-LIMIT` | 正面在场时双方非抓牌步骤禁止抓牌。抓牌步骤放行，暗藏或离场失效。 |
| JZ066-3 | JZ066 沉眠的海拉忒密沃森 | 触发：当沉眠的海拉忒密沃森从任何区域进入墓地时，若你的资产区具有【紫】，你可以将其封印在目标水域地区。 封印 | ✅ 已核查 | JZ066_chenmiandehailatemiwosen.cs | `JZCardBatchLTests` · `SCN-JZ066-DEATH-SEAL` | 任一区入墓后有紫色资产可封印自身至目标水域。来源离墓失效见 SCN-JZ066-VERSION-LOCK。末尾“封印”修饰下一行。 |
| JZ066-4 | JZ066 沉眠的海拉忒密沃森 | 持续：封印着沉眠的海拉忒密沃森的地区略过调查对抗。 | ✅ 已核查 | JZ066_chenmiandehailatemiwosen.cs | `JZCardBatchLTests` · `SCN-JZ066-SEAL-SKIP-INVESTIGATE` | 仅直接封印本卡的地区略过调查，离开封印立即撤销。 |
| JZ067-1 | JZ067 失忆 | 行动：目标玩家随机选择一张手牌，展示该牌并将其置于拥有者牌库顶。预测2。若你操控梦魇角色，你可以令该玩家洗牌。 | ✅ 已核查 | JZ067_shiyi.cs | `JzSettlementUiTests` · `SCN-JZ067-PREDICT-SHUFFLE-STACK-UI` | 随机手牌先展示再放拥有者牌库顶，独立预测2。己方有梦魇才问可选洗牌，接受或拒绝后清栈。另见 SCN-JZ067-REVEAL-BEFORE-TOP、SCN-JZ067-ACCEPT-SHUFFLE-STACK-UI。 补充证据 SCN-JZ067-PREDICT-SHUFFLE-MODEL。 |
| JZ068-1 | JZ068 潜行伏击者 | [前缀] 隐匿 | ✅ 已核查 | JZ068_qianxingfujizhe.cs | `JZCardBatchKTests` · `SCN-JZ068-STEALTH-NONASSET` | 固有隐匿。 |
| JZ068-2 | JZ068 潜行伏击者 | [前缀] 非资产 | ✅ 已核查 | JZ068_qianxingfujizhe.cs | `JZCardBatchKTests` · `SCN-JZ068-STEALTH-NONASSET` | 非资产，不能建立为资产。 |
| JZ068-3 | JZ068 潜行伏击者 | 触发：当潜行伏击者在暗藏者状态被敌方玩家检视或消灭时，该玩家选择本地区中其所操控的一个角色，潜行伏击者对该角色造成1点创伤。 | ✅ 已核查 | JZ068_qianxingfujizhe.cs | `JzRemainderCardTests` · `SCN-JZ068-ENEMY-CHOOSES-TRAUMA` | 敌方检视或消灭暗藏的本卡后，由其选择本地己方角色受创伤1。两路均含 JZ072、073，排除暗藏和纯附属。 |
| JZ069-1 | JZ069 失控的人潮 | [前缀] 公开 | ✅ 已核查 | JZ069_shikongderenchao.cs | `Sys05KeywordFamilyTests` · `SCN-KWFAM-PUBLIC` | 公开阻止派遣暗藏者。 |
| JZ069-2 | JZ069 失控的人潮 | [前缀] 非资产 | ✅ 已核查 | JZ069_shikongderenchao.cs | `Sys05KeywordFamilyTests` · `SCN-KWFAM-NONASSET` | 非资产阻止建立资产。 |
| JZ069-3 | JZ069 失控的人潮 | 进场触发：遏制X，X等于本地区人类角色数量之和。 | ✅ 已核查 | JZ069_shikongderenchao.cs | `ScopedZoneCountTests` · `SCN-JZ069-ENTER-REAL-CURB` | 进场按同区双方人类角色数遏制。外区及暗藏反例见 TestJZ069_本地区双方人类不含外地区与暗藏者。 |
| JZ070-1 | JZ070 弗朗西斯科 | 持续：在其上每结附一个纹身，弗朗西斯科就获得［黑眼］和+1防御力。 | ✅ 已核查 | JZ070_fulangxisike.cs | `JzRemainderCardTests` · `SCN-JZ070-TATTOO-SEARCH` | 每件实附纹身给黑眼与防御各1。实测调查及防御变化。 |
| JZ070-2 | JZ070 弗朗西斯科 | 快速行动1，横置：从你的牌库或墓地中寻找一张纹身附属牌，将其结附于本地区的目标人类角色上，然后若从牌库寻找过牌则洗牌。 | ✅ 已核查 | JZ070_fulangxisike.cs | `JzRemainderCardTests` · `SCN-JZ070-UNION-SEARCH-ACTIVATOR` | 快速付1横置，指定本地区人类，原席选牌库或墓地搜索纹身附属并结附。只在搜索牌库时洗牌。 |
| JZ071-1 | JZ071 土御门真知子 | 持续：你所打出的式神角色牌，其所需费用减少1。 | ✅ 已核查 | JZ071_tuyumenzhenzhizi.cs | `JzRemainderCardTests` · `SCN-JZ071-SHIKIGAMI-TRIGGER` | 式神角色打出报价减1，实测费用修正。无正式支付链全路径承诺。 |
| JZ071-2 | JZ071 土御门真知子 | 触发：当土御门真知子或本方式神角色进场时，预测3，然后将你的牌库顶牌封印在目标阴阳师上。 | ✅ 已核查 | JZ071_tuyumenzhenzhizi.cs | `JzRemainderCardTests` · `SCN-JZ071-PREDICT-SEAL-TRIGGER-SEAT` | 自身或本方式神进场分路收集。先锁阴阳师，再由原席预测3并封印新顶牌。目标变版见 SCN-JZ071-PREDICT-SEAL-RESPONSE-TARGET-LOSS。 补充证据 SCN-JZ071-SHIKIGAMI-TRIGGER。 |
| JZ072-1 | JZ072 稻荷神社童子 | [前缀] 公开 不能移动 | ✅ 已核查 | JZ072_daoheshenshetongzi.cs | `JZCardBatchKTests` · `SCN-JZ072-PRINTED-ABILITIES` | 公开且不可移动。场上潜伏后仍可付费现身，见 SCN-JZ-AREA-ATTACHMENT-PAID-REVEAL。 |
| JZ072-2 | JZ072 稻荷神社童子 | 护卫1 | ✅ 已核查 | JZ072_daoheshenshetongzi.cs | `JZCardBatchKTests` · `SCN-JZ072-PRINTED-ABILITIES` | 结附状态下护卫1在附属区生效。 |
| JZ072-3 | JZ072 稻荷神社童子 | [前缀] 结附于目标地区 | ✅ 已核查 | JZ072_daoheshenshetongzi.cs | `JzDualCategoryTargetTests` · `SCN-JZ-AREA-ATTACHMENT-PAID-REVEAL` | 地区是结附宿主，潜伏后成功现身恢复地区结附。 |
| JZ072-4 | JZ072 稻荷神社童子 | 持续：若所结附的地区有神社附属，则稻荷神社童子获得［黑刀］。 | ✅ 已核查 | JZ072_daoheshenshetongzi.cs | `JzRemainderCardTests` · `SCN-JZ072-STATIC-SEARCH-LOCK` | 结附地区存在神社附属时获得黑刀。 |
| JZ072-5 | JZ072 稻荷神社童子 | 持续：双方玩家都不能从自己的牌库寻找牌。 | ✅ 已核查 | JZ072_daoheshenshetongzi.cs | `JzRemainderCardTests` · `SCN-JZ072-STATIC-SEARCH-LOCK` | 双方均不得搜索自己的牌库，离场撤销，不影响墓地检索。 |
| JZ073-1 | JZ073 道祖神 | [前缀] 公开 不能移动 结附于目标地区 | ✅ 已核查 | JZ073_daozushen.cs | `Sys04Batch3Tests` · `SCN-JZ073-PUBLIC-CANNOTMOVE` | 公开且不可移动，结附地区。通常付费现身见 SCN-JZ-AREA-ATTACHMENT-PAID-REVEAL。 |
| JZ073-2 | JZ073 道祖神 | 持续：道祖神的防御力等于其所结附地区上的本方势力标志数量。 | ✅ 已核查 | JZ073_daozushen.cs | `JZCardBatchHTests` · `SCN-JZ073-DEF-BY-AREA-MARKS` | 防御按宿主地区当前本方势力数实时重算。零防御见 SCN-JZ073-PAID-REVEAL-ZERO-DEFENSE。 |
| JZ073-3 | JZ073 道祖神 | 行动1，横置：本地区的所有角色失去屏障，且不能再获得屏障直到回合结束。 | ✅ 已核查 | JZ073_daozushen.cs | `JzWmCardWiringTests` · `SCN-JZ073-DENY-BARRIER` | 付1横置，按发动地区使所有角色失去且不能再获屏障至回合结束，含地区附属角色。另见 SCN-JZ073-AREA-ATTACHED-BARRIER、SCN-JZ073-ACTIVATION-AREA-SNAPSHOT。 |
| JZ074-1 | JZ074 意外事故 | 快速行动：遏制1。抓一张牌。 | ✅ 已核查 | JZ074_yiwaishigu.cs | `JzRemainderCardTests` · `SCN-JZ058-JZ074-CURB-SETTLEMENT` | 快速行动遏制1后独立抓1，零标志也能抓。需要分配时等对手回复才抓牌并收尾。 |
| JZ074-2 | JZ074 意外事故 | [FAQ] FAQ： ◆即使对方玩家在地区上没有势力标志可被移除，玩家也可以打出意外事故，仅仅是为了抓一张牌。 | ➖ 非效果 | JZ074_yiwaishigu.cs | — | — |
| JZ075-1 | JZ075 群众歇斯底里 | [前缀] 结附于目标城市地区。 | ✅ 已核查 | JZ075_qunzhongxiesidili.cs | `JzRemainderCardTests` · `SCN-JZ-CITY-PLAY-GATE` | 打出要求目标城市地区，实际拒绝非城市且不扣费。 |
| JZ075-2 | JZ075 群众歇斯底里 | 持续：只要群众歇斯底里未横置，受此结附的地区略过调查对抗步骤。 | ✅ 已核查 | JZ075_qunzhongxiesidili.cs | `JZCardBatchCTests` · `SCN-JZ075-UNTAPPED-SKIP-INVESTIGATION` | 未横置时仅宿主地区略过调查，横置撤销。 |
| JZ076-1 | JZ076 大天狗纹身 | [前缀] 结附于目标人类角色 | ✅ 已核查 | JZ076_datiangouwenshen.cs | `JZCardBatchDTests` · `SCN-JZ076-HOST-GRANT` | 结附目标限当前人类角色。 |
| JZ076-2 | JZ076 大天狗纹身 | 持续：受此结附的角色获得护卫1，且额外具有罪犯类别。 | ✅ 已核查 | JZ076_datiangouwenshen.cs | `JZCardBatchDTests` · `SCN-JZ076-HOST-GRANT` | 给宿主护卫1及额外的罪犯类别。 |
| JZ076-3 | JZ076 大天狗纹身 | 行动，横置，牺牲一个罪犯角色：若所牺牲角色所在地区上没有本方势力标志，则在该地区上放置一个本方势力标志。 | ✅ 已核查 | JZ076_datiangouwenshen.cs | `JZCardBatchGTests` · `SCN-JZ076-PAID-SACRIFICE-SNAPSHOT` | 横置并牺牲罪犯，按各次牺牲地点、原发动席结算。当地没有本方势力才放1，仅敌方有标志不阻止。 |
| ZHJZ065-1 | ZHJZ065 葛丽特和汉塞尔 | 持续：其防御力等于葛丽特和汉塞尔上封印着的牌的数量。 | ✅ 已核查 | ZHJZ065_gelitehehansaier.cs | `JZCardBatchHTests` · `SCN-ZHJZ065-DEFENSE-EQUALS-SEALED` | 转变面防御随自身实际封印数重算，场景归 JZ065 主卡绑定。 |
| ZHJZ065-2 | ZHJZ065 葛丽特和汉塞尔 | 准备步骤强制触发：对本地区的所有非灵体角色造成1点创伤。 | ✅ 已核查 | ZHJZ065_gelitehehansaier.cs | `JZCardBatchHTests` · `SCN-ZHJZ065-CURRENT-SPIRIT-KEYWORD` | 准备强制触发，本地区所有非灵体角色各受1创伤，按当前灵体资格判定。 |
