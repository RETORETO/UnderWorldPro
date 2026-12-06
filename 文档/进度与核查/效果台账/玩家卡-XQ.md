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
- ➖ 非效果 8 ｜ ⬜ 未开始 0 ｜ 🟡 已接线 88 ｜ ✅ 已核查 4 ｜ ⛔ 阻塞 0
- 待拆分可疑切分：**0** 条（备注列带 `⚠待拆分`，人工修文字即可）

| # | 卡号 卡名 | 效果（卡面原文） | 状态 | 实现位置 | 单测 | 备注 |
|---|---|---|---|---|---|---|
| XQ001-1 | XQ001 联会禁音使 | 持续：只要联会禁音使未横置，所有本地区的角色不能发动触发能力和行动能力。 | 🟡 已接线 | XQ001_lianhuijinyinshi.cs | XQ001_lianhuijinyinshi.cs | XQCardBatchJTests |
| XQ002-1 | XQ002 轮回秘仪 | 行动：将轮回秘仪和目标玩家墓地中的所有牌洗入其拥有者的牌库。遏制1。 | 🟡 已接线 | XQ002_lunhuimiyi.cs | — | — |
| XQ003-1 | XQ003 力场束缚 | 快速行动：横置目标角色。 | 🟡 已接线 | XQ003_lichangshufu.cs | XQ003_lichangshufu.cs | XQCardTests |
| XQ004-1 | XQ004 抹除现实 | 快速行动：终止目标堆叠中的卡牌。（正面打出或翻面的牌都进入堆叠。将被终止的卡牌置于其拥有者的墓地且不生效。） | 🟡 已接线 | XQ004_mochuxianshi.cs | XQ004_mochuxianshi.cs | XQCardBatchM |
| XQ004-2 | XQ004 抹除现实 | [FAQ] FAQ： ◆抹除现实不可选择因能力置入场上的卡牌（如白骨仆人、 癫狂的先知、 温迪戈、 盛夏王庭传令官）。 | ➖ 非效果 | XQ004_mochuxianshi.cs | — | — |
| XQ005-1 | XQ005 天火的捷列娃 | [前缀] 领袖 | 🟡 已接线 | XQ005_tianhuodejieliewa.cs | XQ005_tianhuodejieliewa.cs | XQCardTests |
| XQ005-2 | XQ005 天火的捷列娃 | 触发：当天火的捷列娃或另一个本方法师角色进场时，横置目标角色。该能力每回合只能发动一次。 | 🟡 已接线 | XQ005_tianhuodejieliewa.cs | XQ005_tianhuodejieliewa.cs | XQCardTests |
| XQ006-1 | XQ006 入梦的费南迪尔 | [前缀] 领袖 灵体 | 🟡 已接线 | XQ006_rumengdefeinandier.cs | XQ006_rumengdefeinandier.cs | XQCardBatchKTests |
| XQ006-2 | XQ006 入梦的费南迪尔 | 触发：防止入梦的费南迪尔将受到的所有非战斗伤害。 | 🟡 已接线 | XQ006_rumengdefeinandier.cs | XQ006_rumengdefeinandier.cs | XQCardBatchKTests |
| XQ006-3 | XQ006 入梦的费南迪尔 | 进场触发：将目标位于相同地区且已横置的角色封印在本方秘社上。 | 🟡 已接线 | XQ006_rumengdefeinandier.cs | XQ006_rumengdefeinandier.cs | XQCardBatchKTests |
| XQ007-1 | XQ007 圣水 | [前缀] 结附于目标本方角色 | 🟡 已接线 | XQ007_shengshui.cs | XQ007_shengshui.cs | XQCardBatchC2Tests |
| XQ007-2 | XQ007 圣水 | 快速行动，牺牲圣水：所有位于本地区，且具有魔法领域图标的角色，其印刷防御力成为1直到回合结束。 | 🟡 已接线 | XQ007_shengshui.cs | XQ007_shengshui.cs | XQCardBatchC2Tests |
| XQ007-3 | XQ007 圣水 | [FAQ] FAQ： ◆圣水的快速行动能力生效回合中，角色防御力可以被其他改变防御力的能力影响（如阿瓦隆隐士、 阿瓦隆岛的迷雾）。 | ➖ 非效果 | XQ007_shengshui.cs | — | — |
| XQ008-1 | XQ008 银弹爆头 | 只能在行动阶段打出 | 🟡 已接线 | XQ008_yindanbaotou.cs | XQ008_yindanbaotou.cs | XQCardBatchBTests |
| XQ008-2 | XQ008 银弹爆头 | 快速行动：消灭目标非人类角色。若因此效果消灭的角色是吸血鬼，则你可以在其所在地区上放置一个本方势力标志。 | 🟡 已接线 | XQ008_yindanbaotou.cs | XQ008_yindanbaotou.cs | XQCardBatchBTests |
| XQ009-1 | XQ009 临时征召 | 快速行动：将目标本方暗藏者翻面，且不需要支付其费用。在回合结束时，若因此效果进场的角色仍然在场，将其潜伏。 | 🟡 已接线 | XQ009_linshizhengzhao.cs | XQCardBatchLTests / XQ009TurnEndLatentOrderTests | 2026-11-13 新增真实打出→现身后登记→兑现正负例通过；现身后再次翻面不潜伏，既有延时逻辑无需改。见版本锁重点卡修复记录 |
| XQ009-2 | XQ009 临时征召 | [FAQ] FAQ： ◆临时征召的翻面无需满足忠诚度要求。 ◆因临时征召翻面进场的角色被闪烁后，回合结束时，该角色不会因临时征召的能力被翻面为暗藏者。 | ➖ 非效果 | XQ009_linshizhengzhao.cs | — | — |
| XQ010-1 | XQ010 邪物克星 | [前缀] 撤回 手牌 | 🟡 已接线 | XQ010_xiewukexing.cs | XQ010_xiewukexing.cs | XQCardBatchJTests |
| XQ010-2 | XQ010 邪物克星 | 触发：当对手的卡牌或能力令你弃掉邪物克星时，你可以将其放置进场，且置于地区一。 | 🟡 已接线 | XQ010_xiewukexing.cs | XQ010_xiewukexing.cs | XQCardBatchJTests |
| XQ011-1 | XQ011 伊丽莎白，“知更鸟” | [前缀] 撤回 杀伤1 | 🟡 已接线 | XQ011_yilishabaizhigengniao.cs | XQ011_yilishabaizhigengniao.cs | XQCardTests |
| XQ011-2 | XQ011 伊丽莎白，“知更鸟” | 触发：当伊丽莎白，“知更鸟”进入一个地区时，你可以将其横置，若你如此做，消灭位于本地区，且防御力大于或等于3的目标角色。 | 🟡 已接线 | XQ011_yilishabaizhigengniao.cs | XQ011_yilishabaizhigengniao.cs | XQCardTests |
| XQ012-1 | XQ012 暴躁血仆 | 死亡触发：目标玩家弃一张手牌。 | 🟡 已接线 | XQ012_baozaoxuepu.cs | — | — |
| XQ013-1 | XQ013 焚血之道 | [前缀] 结附于本方秘社 你只能操控至多一个道途。 | 🟡 已接线 | XQ013_fenxuezhidao.cs | XQ013_fenxuezhidao.cs | XQCardBatchC2Tests |
| XQ013-2 | XQ013 焚血之道 | 持续：所有本方吸血鬼角色，其能力框内的［黑眼］［黑星］和［白眼］［白星］能力图标都替换成［黑刀］。 | 🟡 已接线 | XQ013_fenxuezhidao.cs | XQ013_fenxuezhidao.cs | XQCardBatchC2Tests |
| XQ014-1 | XQ014 鲜血 | [前缀] 结附于目标吸血鬼角色 | 🟡 已接线 | XQ014_xianxue.cs | XQ014_xianxue.cs | XQCardBatchC1Tests |
| XQ014-2 | XQ014 鲜血 | 持续：受此结附的角色获得+1防御力和［黑刀］。 | 🟡 已接线 | XQ014_xianxue.cs | XQ014_xianxue.cs | XQCardBatchC1Tests |
| XQ015-1 | XQ015 爱弗罗德庄园 | [前缀] 结附于本方秘社 | 🟡 已接线 | XQ015_aifuluodezhuangyuan.cs | XQ015_aifuluodezhuangyuan.cs | XQCardBatchM |
| XQ015-2 | XQ015 爱弗罗德庄园 | 持续：所有你所拥有的人类角色牌，其人类类别改为吸血鬼类别。所有你所拥有的非人类且非吸血鬼角色牌，额外具有奴仆类别。（“拥有”是指所有在游戏开始时位于你牌库中的牌） | 🟡 已接线 | XQ015_aifuluodezhuangyuan.cs | XQ015_aifuluodezhuangyuan.cs | XQCardBatchM |
| XQ015-3 | XQ015 爱弗罗德庄园 | [FAQ] FAQ： ◆在爱弗洛德庄园成功结附进场后，寻找吸血鬼角色牌（如血族长老、 家族传承）的能力可直接选择牌库中的人类角色牌。 | ➖ 非效果 | XQ015_aifuluodezhuangyuan.cs | — | — |
| XQ016-1 | XQ016 法务部律师团 | [前缀] 公开 | 🟡 已接线 | XQ016_fawubulvshituan.cs | XQ016_fawubulvshituan.cs | XQCardBatchH1Tests |
| XQ016-2 | XQ016 法务部律师团 | 进场触发：将另一个目标本方角色翻面为暗藏者。 | 🟡 已接线 | XQ016_fawubulvshituan.cs | XQ016_fawubulvshituan.cs | XQCardBatchH1Tests |
| XQ017-1 | XQ017 祭品 | 死亡触发：抓一张牌，然后弃一张手牌。 | 🟡 已接线 | XQ017_jipin.cs | — | — |
| XQ018-1 | XQ018 计时人 | 现身触发：在目标角色或附属上放置或移除一个时间标志。 | 🟡 已接线 | XQ018_jishiren.cs | XQ018_jishiren.cs | XQCardBatchITests |
| XQ019-1 | XQ019 熵力化身 | [前缀] 灵体 杀伤3 熵力化身不能正面打出或付费现身。 手牌 | 🟡 已接线 | XQ019_shanglihuashen.cs | XQ019_shanglihuashen.cs ＋ .tres | XQCardBatchJTests |
| XQ019-2 | XQ019 熵力化身 | 行动0：将熵力化身从你的手中放置进场，且置于地区一。你只能在场上有四个或更多时间标志时发动此能力。 | 🟡 已接线 | XQ019_shanglihuashen.cs | XQ019_shanglihuashen.cs | XQCardBatchJTests |
| XQ020-1 | XQ020 灵魂通道 | 行动：将目标角色或附属上的所有指示物标志，移动到另一个由相同玩家操控的目标角色或附属上。 | 🟡 已接线 | XQ020_linghuntongdao.cs | XQ020_linghuntongdao.cs | XQCardBatchL |
| XQ021-1 | XQ021 臣服于命运 | 额外费用：牺牲一个角色。 | 🟡 已接线 | XQ021_chenfuyumingyun.cs | XQ021_chenfuyumingyun.cs | XQCardBatchM |
| XQ021-2 | XQ021 臣服于命运 | 快速行动：选择目标具有指示物标志的角色、附属或暗藏者，在其上放置一个相同类别的指示物标志。 | 🟡 已接线 | XQ021_chenfuyumingyun.cs | XQ021_chenfuyumingyun.cs | XQCardBatchM |
| XQ022-1 | XQ022 州议员贝伦·希恩斯 | [前缀] 公开 | 🟡 已接线 | XQ022_zhouyiyuanbeilunxiensi.cs | XQ022_zhouyiyuanbeilunxiensi.cs | XQCardBatchKTests |
| XQ022-2 | XQ022 州议员贝伦·希恩斯 | 持续：只要州议员贝伦·希恩斯未横置，双方玩家就不能打出事务牌。 | 🟡 已接线 | XQ022_zhouyiyuanbeilunxiensi.cs | XQ022_zhouyiyuanbeilunxiensi.cs | XQCardBatchKTests |
| XQ022-3 | XQ022 州议员贝伦·希恩斯 | 快速行动2：横置或重置州议员贝伦·希恩斯。双方玩家都能够发动此能力。 | 🟡 已接线 | XQ022_zhouyiyuanbeilunxiensi.cs | XQ022_zhouyiyuanbeilunxiensi.cs | XQCardBatchKTests |
| XQ023-1 | XQ023 谨慎的办事员 | [前缀] 公开 | 🟡 已接线 | XQ023_jinshendebanshiyuan.cs | XQ023_jinshendebanshiyuan.cs | XQCardBatchH4Tests |
| XQ023-2 | XQ023 谨慎的办事员 | [前缀] 撤回 | 🟡 已接线 | XQ023_jinshendebanshiyuan.cs | XQ023_jinshendebanshiyuan.cs | XQCardBatchH4Tests |
| XQ023-3 | XQ023 谨慎的办事员 | 快速行动2，横置：将目标本方资产移回其拥有者手上，然后将谨慎的办事员横置并置于你的资产区作为一个资产。 | 🟡 已接线 | XQ023_jinshendebanshiyuan.cs | XQ023_jinshendebanshiyuan.cs | XQCardBatchH4Tests |
| XQ024-1 | XQ024 防暴警察 | [前缀] 公开 | 🟡 已接线 | XQ024_fangbaojingcha.cs | XQ024_fangbaojingcha.cs | XQCardBatchH1Tests |
| XQ024-2 | XQ024 防暴警察 | 进场触发：将所有与防暴警察位于相同地区，且印刷费用小于或等于3的角色翻面为暗藏者。 | 🟡 已接线 | XQ024_fangbaojingcha.cs | XQ024_fangbaojingcha.cs | XQCardBatchH1Tests |
| XQ025-1 | XQ025 监控探头 | [前缀] 结附于目标地区 | 🟡 已接线 | XQ025_jiankongtantou.cs | XQ025_jiankongtantou.cs | XQCardBatchL |
| XQ025-2 | XQ025 监控探头 | 持续：只要监控探头未横置，玩家向其所结附的地区进行秘密派遣所需的费用额外增加1。 | 🟡 已接线 | XQ025_jiankongtantou.cs | XQ025_jiankongtantou.cs | XQCardBatchL |
| XQ026-1 | XQ026 通缉令 | [前缀] 结附于本方秘社 | 🟡 已接线 | XQ026_tongjiling.cs | XQ026_tongjiling.cs | XQCardBatchM |
| XQ026-2 | XQ026 通缉令 | 进场触发：说出一个角色牌名称。 强制 | 🟡 已接线 | XQ026_tongjiling.cs | XQ026_tongjiling.cs | XQCardBatchM |
| XQ026-3 | XQ026 通缉令 | 触发：每当该名称的角色进场时，牺牲通缉令，然后消灭该角色。 | 🟡 已接线 | XQ026_tongjiling.cs | XQ026_tongjiling.cs | XQCardBatchM |
| XQ027-1 | XQ027 定点清除行动 | 行动：消灭所有暗藏者。 | 🟡 已接线 | XQ027_dingdianqingchuxingdong.cs | XQ027_dingdianqingchuxingdong.cs | XQCardBatchBTests |
| XQ027-2 | XQ027 定点清除行动 | [FAQ] FAQ： ◆定点清除行动会消灭敌我双方在所有地区的暗藏者。 | ➖ 非效果 | XQ027_dingdianqingchuxingdong.cs | — | — |
| XQ028-1 | XQ028 冥想者 | 进场触发：从你的牌库中寻找一张修行牌，将你的牌库洗牌，然后展示该牌并将其置于你的牌库顶。 | 🟡 已接线 | XQ028_mingxiangzhe.cs | XQ028_mingxiangzhe.cs | XQCardBatchGTests |
| XQ029-1 | XQ029 阿塔科拉安魂师 | 快速行动1：阿塔科拉安魂师获得［黑眼］和声望直到回合结束，然后你可以将任一玩家墓地中的目标角色置于其拥有者的牌库底。该能力每回合只能发动一次。 | ✅ 已核查 | XQ029_atakelaanhunshi.cs | XQCardBatchNTests | 零新原语：`CharacterActivated` ＋ `ActivateWindow=快速` ＋ `Cost=1` ＋ `MaxUsesPerTurn=1`；两条 `Gain{黑眼/声望,自身}` ＋ `Duration=直到回合结束`；`Target=Graveyard,Filter=类别:角色` ＋ `MoveToZone{目标,牌库底,拥有者}`（`Optional` ＋ `ThenDependent`）。⚠ 已知缺口：墓地没有角色牌时『然后你可以』那一段无法可选跳过（激活门禁要求必须给目标），记《原语缺口台账》 |
| XQ030-1 | XQ030 阿瓦隆岛的迷雾 | [前缀] 结附于本方秘社 | 🟡 已接线 | XQ030_awalongdaodemiwu.cs | XQ030_awalongdaodemiwu.cs | XQCardBatchM |
| XQ030-2 | XQ030 阿瓦隆岛的迷雾 | 持续：所有本方角色获得+1防御力，并失去所有［黑刀］和［白刀］能力图标。 | 🟡 已接线 | XQ030_awalongdaodemiwu.cs | XQ030_awalongdaodemiwu.cs | XQCardBatchM |
| XQ030-3 | XQ030 阿瓦隆岛的迷雾 | 快速行动4，牺牲阿瓦隆岛的迷雾：将所有本回合中死亡的【圣贤】角色从墓地移回其拥有者的手中。 | 🟡 已接线 | XQ030_awalongdaodemiwu.cs | XQ030_awalongdaodemiwu.cs | XQCardBatchM |
| XQ031-1 | XQ031 莫兰大主教 | [前缀] 领袖 | 🟡 已接线 | XQ031_molandazhujiao.cs | XQ031_molandazhujiao.cs | XQCardBatchH2Tests |
| XQ031-2 | XQ031 莫兰大主教 | [前缀] 公开 | 🟡 已接线 | XQ031_molandazhujiao.cs | XQ031_molandazhujiao.cs | XQCardBatchH2Tests |
| XQ031-3 | XQ031 莫兰大主教 | [前缀] 声望 | 🟡 已接线 | XQ031_molandazhujiao.cs | XQ031_molandazhujiao.cs | XQCardBatchH2Tests |
| XQ031-4 | XQ031 莫兰大主教 | 持续：所有本方声望角色获得+1防御力和屏障。 | 🟡 已接线 | XQ031_molandazhujiao.cs | XQ031_molandazhujiao.cs | XQCardBatchH2Tests |
| XQ032-1 | XQ032 面壁苦修 | [前缀] 结附于本方秘社 1分值 | 🟡 已接线 | XQ032_mianbikuxiu.cs | XQ032_mianbikuxiu.cs | XQCardBatchJTests |
| XQ032-2 | XQ032 面壁苦修 | 触发：当你赢得一次调查对抗时，在面壁苦修上放置一个冥想标志。 | 🟡 已接线 | XQ032_mianbikuxiu.cs | XQ032_mianbikuxiu.cs | XQCardBatchJTests |
| XQ032-3 | XQ032 面壁苦修 | 快速行动，自面壁苦修上移除至少四个冥想标志，将面壁苦修置入你的计分区：抓三张牌。 | 🟡 已接线 | XQ032_mianbikuxiu.cs | XQ032_mianbikuxiu.cs | XQCardBatchJTests |
| XQ033-1 | XQ033 慈悲 | 行动：选择目标地区，将该地区上的所有具有［黑刀］和［白刀］能力图标的角色洗入其拥有者的牌库。 | 🟡 已接线 | XQ033_cibei.cs | — | — |
| XQ034-1 | XQ034 灵感 | 快速行动：抓一张牌。 手牌 | 🟡 已接线 | XQ034_linggan.cs | XQ034_linggan.cs | XQCardBatchJTests |
| XQ034-2 | XQ034 灵感 | 触发：当你从手牌弃掉灵感时，你可以支付1，若你如此做，抓一张牌。 | 🟡 已接线 | XQ034_linggan.cs | XQ034_linggan.cs | XQCardBatchJTests |
| XQ034-3 | XQ034 灵感 | [FAQ] FAQ： ◆灵感的手牌触发能力生效时，其还位于手牌，等结算结束后再置入墓地。 | ➖ 非效果 | XQ034_linggan.cs | — | — |
| XQ035-1 | XQ035 白骨仆人 | 白骨仆人不能正面打出或付费现身。 墓地 | ✅ 已核查 | XQ035_baigupuren.cs | XQCardBatchNTests | 卡**数据级**规则（不做 `StaticKind`：该限制要在卡**不在场**时生效，静止规则做不到）；拦截 `TurnManager.PlayCard` 与 `RevealCovert` 两处。FAQ『可作为暗藏者被秘密派遣』不受影响（秘密派遣走另一条通道） |
| XQ035-2 | XQ035 白骨仆人 | 行动1，将你墓地中的另一张角色牌封印在本方秘社上：将白骨仆人从你的墓地移回场上并横置，且置于地区一。该能力每回合只能发动一次。 | ✅ 已核查 | XQ035_baigupuren.cs | XQCardBatchNTests | `Scope=Graveyard`（墓地行动通道）＋`Cost=1`＋`MaxUsesPerTurn=1`；代价＝`CardCostSpec{FromZone=墓地, Filter=类别:角色, **ExcludeSource**}` ＋ `CostAction=Seal{目标,本方秘社}`（`ExcludeSource` 是本批新增字段，对应『**另一张**』）；回场＝`MoveToZone{自身,争夺区,正面,空串,地区一}` ＋ `Tap{自身}`（ThenDependent） |
| XQ036-1 | XQ036 圣甲虫的清理员 | 进场触发：将每位玩家牌库顶的四张牌置于该玩家的墓地。 | 🟡 已接线 | XQ036_shengjiachongdeqingliyuan.cs | — | — |
| XQ037-1 | XQ037 夜总会看门人 | 进场触发：若夜总会看门人位于有本方势力标志的地区，则在该地区上放置一个本方势力标志。 | 🟡 已接线 | XQ037_yezonghuikanmenren.cs | XQ037_yezonghuikanmenren.cs | XQCardBatchH3Tests |
| XQ038-1 | XQ038 金特·易卜拉欣 | 进场触发：将目标玩家牌库顶的三张牌置于其墓地。 | 🟡 已接线 | XQ038_jinteyibolaxin.cs | — | — |
| XQ038-2 | XQ038 金特·易卜拉欣 | 行动2，横置，弃一张手牌：将你墓地中的目标角色牌置于你的手中。 | 🟡 已接线 | XQ038_jinteyibolaxin.cs | — | — |
| XQ039-1 | XQ039 方碑徽记 | [前缀] 结附于本方秘社 | 🟡 已接线 | XQ039_fangbeihuiji.cs | XQ039_fangbeihuiji.cs | XQCardBatchC2Tests |
| XQ039-2 | XQ039 方碑徽记 | 快速行动，横置：本回合中你下一张正面打出或翻面的【方碑序列】牌的所需费用减少1。 | 🟡 已接线 | XQ039_fangbeihuiji.cs | XQ039_fangbeihuiji.cs | XQCardBatchC2Tests |
| XQ039-3 | XQ039 方碑徽记 | 快速行动2，横置：将你墓地中的目标角色牌置于你的牌库顶。 | 🟡 已接线 | XQ039_fangbeihuiji.cs | XQ039_fangbeihuiji.cs | XQCardBatchC2Tests |
| XQ040-1 | XQ040 催眠术表演者 | 行动2，横置：抓一张牌，然后将一张你的手牌封印在目标角色上。 | 🟡 已接线 | XQ040_cuimianshubiaoyanzhe.cs | XQ040_cuimianshubiaoyanzhe.cs | XQCardBatchDTests |
| XQ041-1 | XQ041 启迪之梦 | [前缀] 灵体 | 🟡 已接线 | XQ041_qidizhimeng.cs | XQ041_qidizhimeng.cs | XQCardBatchDTests |
| XQ041-2 | XQ041 启迪之梦 | 触发：当启迪之梦被封印在一个角色上时，抓一张牌。 | 🟡 已接线 | XQ041_qidizhimeng.cs | XQ041_qidizhimeng.cs | XQCardBatchDTests |
| XQ042-1 | XQ042 幻华 | 结附于目标地区 撤回（当所在的地区被赢取时，将该牌移回其拥有者手上，而非置于牌库底。） | 🟡 已接线 | XQ042_huanhua.cs | XQ042_huanhua.cs | XQCardBatchC1Tests |
| XQ042-2 | XQ042 幻华 | 进场触发：抓一张牌。 | 🟡 已接线 | XQ042_huanhua.cs | XQ042_huanhua.cs | XQCardBatchC1Tests |
| XQ043-1 | XQ043 具现化 | [前缀] 结附于目标地区 | 🟡 已接线 | XQ043_juxianhua.cs | XQ043_juxianhua.cs | XQCardBatchC2Tests |
| XQ043-2 | XQ043 具现化 | 持续：所有位于具现化所结附的地区内的灵体角色，其能力栏内的所有［白眼］［白刀］［白星］能力图标分别替换为［黑眼］［黑刀］［黑星］。 | 🟡 已接线 | XQ043_juxianhua.cs | — |  |
| XQ044-1 | XQ044 随风入梦 | 行动：从你的牌库中寻找一张梦境牌，将该牌封印在目标角色上，然后洗牌。 | 🟡 已接线 | XQ044_suifengrumeng.cs | XQ044_suifengrumeng.cs | XQCardBatchDTests |
| XQ045-1 | XQ045 破颅而出 | 快速行动：选择目标角色，若有其他卡牌被封印在其上，则消灭该角色。 | 🟡 已接线 | XQ045_poluerchu.cs | XQ045_poluerchu.cs | XQCardBatchBTests |
| XQ046-1 | XQ046 无名尸体 | [前缀] 公开 | ✅ 已核查 | XQ046_wumingshiti.cs | XQCardBatchNTests | `KeywordEffects.Public()`；FAQ『防御力 0 进场即死』由既有规则承担，不写动作 |
| XQ047-1 | XQ047 防弹战术背心 | [前缀] 结附于目标角色 | 🟡 已接线 | XQ047_fangdanzhanshubeixin.cs | XQ047_fangdanzhanshubeixin.cs | XQCardBatchC1Tests |
| XQ047-2 | XQ047 防弹战术背心 | 行动2：将防弹战术背心结附在另一个目标角色上。 | 🟡 已接线 | XQ047_fangdanzhanshubeixin.cs | XQ047_fangdanzhanshubeixin.cs | XQCardBatchC1Tests |
| XQ047-3 | XQ047 防弹战术背心 | 持续：受此结附的角色获得+1防御力。 | 🟡 已接线 | XQ047_fangdanzhanshubeixin.cs | XQ047_fangdanzhanshubeixin.cs | XQCardBatchC1Tests |
| XQ048-1 | XQ048 街头演说家 | [前缀] 公开 声望 | 🟡 已接线 | XQ048_jietouyanshuojia.cs | XQ048_jietouyanshuojia.cs | XQCardBatchGTests |
| XQ048-2 | XQ048 街头演说家 | 进场触发：自你的牌库中寻找至多三张名为无知路人的牌，将他们放置进场且置于街头演说家所在的地区，然后洗牌。 | 🟡 已接线 | XQ048_jietouyanshuojia.cs | XQ048_jietouyanshuojia.cs | XQCardBatchGTests |
| XQ049-1 | XQ049 葬礼 | 快速行动：将任一玩家墓地中的目标牌置于其拥有者的牌库底，然后抓一张牌。 | 🟡 已接线 | XQ049_zangli.cs | — | — |
| XQ049-2 | XQ049 葬礼 | [FAQ] FAQ： ◆若无法完成将任一玩家墓地中的目标牌置于其牌库底的行动，则无法抓一张牌。 | ➖ 非效果 | XQ049_zangli.cs | — | — |
| XQ050-1 | XQ050 电磁风暴 | 额外费用：牺牲一个资产。 | 🟡 已接线 | XQ050_diancifengbao.cs | XQ050_diancifengbao.cs | XQCardBatchH5Tests |
| XQ050-2 | XQ050 电磁风暴 | 行动：消灭所有印刷费用小于或等于X的附属。X为你所牺牲的资产的印刷费用。 | 🟡 已接线 | XQ050_diancifengbao.cs | XQ050_diancifengbao.cs | XQCardBatchH5Tests |
| XQ051-1 | XQ051 凯特琳女士 | [前缀] 公开 声望 | 🟡 已接线 | XQ051_kaitelinnvshi.cs | XQ051_kaitelinnvshi.cs | XQCardBatchH3Tests |
| XQ051-2 | XQ051 凯特琳女士 | 进场触发：本回合中，本地区略过战斗对抗步骤。 | 🟡 已接线 | XQ051_kaitelinnvshi.cs | XQ051_kaitelinnvshi.cs | XQCardBatchH3Tests |
| XQ052-1 | XQ052 无知路人 | 持续：名称为无知路人的牌，构筑时在牌组中的数量没有限制。 | ➖ 非效果 | — | — | DeckCopyLimitTests |
