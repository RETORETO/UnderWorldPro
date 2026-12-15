# 玩家卡效果台账 · XG 包

> **一行 = 一条效果**。「状态」列是唯一真相源，门禁测试 `EffectLedgerAuditTests` 会读它交叉校验。
> 本文件由 `python 工具/生成效果台账.py --write --pkg=XG` 生成；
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

- 卡：**48** 张，效果条目：**137** 条
- ➖ 非效果 12 ｜ ⬜ 未开始 0 ｜ 🟡 已接线 0 ｜ ✅ 已核查 125 ｜ ⛔ 阻塞 0
- 待拆分可疑切分：**0** 条（备注列带 `⚠待拆分`，人工修文字即可）

| # | 卡号 卡名 | 效果（卡面原文） | 状态 | 实现位置 | 单测 | 备注 |
|---|---|---|---|---|---|---|
| XG001-1 | XG001 银钥探求者 | 触发：当你打出一张法术牌时，抓一张牌。 | ✅ 已核查 | XG001_yinyaotanqiuzhe.cs | SCN-XG001-DRAW-ON-OWN-SORCERY / SCN-XG001-ATTACHED-SPELL-DRAWS | R131。本方打出法术可抓一张，含法术附属。敌方打出不收集。 |
| XG002-1 | XG002 无瑕的索菲娅 | [前缀] 【暴露】领袖 | ✅ 已核查 | XG002_wuxiadesuofeiya.cs | XgFirstBatchTests.TestXg002_暴露领袖门控 / SCN-SYS03-GRANT-PREREQ-TOGGLE | 领袖随本方暴露获得和撤销。 |
| XG002-2 | XG002 无瑕的索菲娅 | 触发：当你打出一张法术牌时，将其复制并进入堆叠，你可以为之选择新目标。 | ✅ 已核查 | XG002_wuxiadesuofeiya.cs | SCN-XG002-COPY-IS-EFFECT-AFTER-ORIGINAL-TERMINATED / SCN-XG002-NETWORK-COPY-EFFECT-ONLY / SCN-XG002-ATTACHED-SPELL-NOT-COPIED | R46、R131。只复制法术事务的效果，可重选目标。原牌被终止仍保留副本，附属不复制。 |
| XG002-3 | XG002 无瑕的索菲娅 | 快速行动，弃一张法术牌：无瑕的索菲娅获得屏障直到回合结束，将其横置。 | ✅ 已核查 | XG002_wuxiadesuofeiya.cs | SCN-XG002-BARRIER-DISCARD / SCN-XG002-ATTACHED-SPELL-BARRIER-PAYMENT | R131。宣告须弃法术，可弃附属。结算才横置并得屏障，回合结束失效。 |
| XG003-1 | XG003 阿里阿德涅的魔咒 | [前缀] 非资产 阿里阿德涅的魔咒不能被终止。 | ✅ 已核查 | XG003_aliadeniedemozhou.cs | SCN-XG-NONASSET-REAL-HAND-GATE / SCN-XG003-PROTECTED-PLAY-STILL-RESPONDABLE | 不可作为资产，不可被终止，仍可响应。 |
| XG003-2 | XG003 阿里阿德涅的魔咒 | 行动：将目标具有魔法领域图标的角色、附属或资产置于其拥有者的牌库底。 | ✅ 已核查 | XG003_aliadeniedemozhou.cs | SCN-XG003-DOMAIN-KINDS-BOTTOM-DECK / SCN-XG003-ASSET-THIRD-KIND / SCN-XG003-NETWORK-HOST-BARRIER-ONLY | 有领域的角色、附属或资产入拥有者库底，授予宿主的屏障不保护来源。 |
| XG004-1 | XG004 斩断因果 | [前缀] 非资产 | ✅ 已核查 | XG004_zhanduanyinguo.cs | SCN-XG-NONASSET-REAL-HAND-GATE | 手牌转资产入口拒绝。 |
| XG004-2 | XG004 斩断因果 | 快速行动：进行一次隐秘对抗。然后若你的隐秘等级高于敌方玩家，终止堆叠中的目标角色牌。（将被终止的卡牌置于其拥有者的墓地且不生效。） | ✅ 已核查 | XG004_zhanduanyinguo.cs | SCN-XG004-CHARACTER-TERMINATION-AFTER-DUEL | 先锁堆叠角色牌。对抗后隐秘等级严格领先才终止，失去目标仍对抗。 |
| XG005-1 | XG005 德莫斯提尼的魔法立方 | ➖ 隐秘：+2 | ➖ 非效果 | XG005_demositinidemofalifang.cs | SecretDuelTests.TestSecretValue_卡库回填与卡文一致 | 印刷隐秘加二，走展示值字段。 |
| XG005-2 | XG005 德莫斯提尼的魔法立方 | [前缀] 结附于本方秘社 | ✅ 已核查 | XG005_demositinidemofalifang.cs | SCN-XG005-SEARCH-DEMOSTINI-BY-IDENTITY / SCN-XG005-RESET-STEP-ASSETS-BEFORE-TAX | 结附本方秘社后，检索与重置费用分别生效。 |
| XG005-3 | XG005 德莫斯提尼的魔法立方 | 进场触发：自你的牌库中寻找一张名为德莫斯提尼的角色牌，将其置于你的手中，然后洗牌。 | ✅ 已核查 | XG005_demositinidemofalifang.cs | SCN-XG005-SEARCH-DEMOSTINI-BY-IDENTITY | 按完整身份找德莫斯提尼角色入手，后续洗牌。 |
| XG005-4 | XG005 德莫斯提尼的魔法立方 | 持续：敌方角色重置前，其操控者必须支付1，否则该角色不重置。 | ✅ 已核查 | XG005_demositinidemofalifang.cs | SCN-XG005-RESET-STEP-ASSETS-BEFORE-TAX / SCN-XG005-EFFECT-RESET-PAYS-AT-EXECUTION | R44。重置步骤先恢复资产，敌方角色操控者重置前付一，拒付保持横置。效果重置同样收取。 |
| XG006-1 | XG006 磁欧石残片遗物 | 【暴露】非资产 结附于本方秘社 | ✅ 已核查 | XG006_cioushicanpianyiwu.cs | SCN-XG-EXPOSED-NONASSET-REAL-HAND-GATE / SCN-XG006-NONASSET-ONLY-WHEN-EXPOSED / SCN-XG006-SELECTED-DOMAIN-PLAY-DISCOUNT | R134。依裁定仅本方暴露时为非资产，结附本方秘社不受此限。 |
| XG006-2 | XG006 磁欧石残片遗物 | 进场触发：选择一种魔法领域。 | ✅ 已核查 | XG006_cioushicanpianyiwu.cs | SCN-XG006-SELECTED-DOMAIN-PLAY-DISCOUNT | 进场选择并记住领域，旧版本回复不写入新牌。 |
| XG006-3 | XG006 磁欧石残片遗物 | 持续：只要磁欧石残片遗物未横置，你打出的所选魔法领域之法术牌，其所需费用减少1。 | ✅ 已核查 | XG006_cioushicanpianyiwu.cs | SCN-XG006-REAL-PAYMENT-TAPPED-AND-GONE / SCN-XG006-ATTACHED-SPELL-DISCOUNT | R131。未横置时本方打出所选领域法术减一，含法术附属。横置或离场失效。 |
| XG007-1 | XG007 余弦切 | ➖ 隐秘：+3 | ➖ 非效果 | XG007_yuxianqie.cs | SecretDuelTests.TestSecretValue_卡库回填与卡文一致 | 印刷隐秘加三。 |
| XG007-2 | XG007 余弦切 | [前缀] 【隐秘】时间标志1 | ✅ 已核查 | XG007_yuxianqie.cs | SCN-XG007-CONDITIONAL-TIME-MARKER | 隐秘只控制进场时间标志一。 |
| XG007-3 | XG007 余弦切 | 触发：每当本地区的一个敌方角色死亡时，抓一张牌。 | ✅ 已核查 | XG007_yuxianqie.cs | SCN-XG007-LOCAL-ENEMY-DEATH-DRAW | 本地区敌方角色死亡可抓一张，异区或友方死亡不触发。 |
| XG007-4 | XG007 余弦切 | 死亡触发：若余弦切死亡时其上有时间标志，你可以将它从墓地置于你的牌库顶。 | ✅ 已核查 | XG007_yuxianqie.cs | SCN-XG007-DEATH-COUNTER-TO-DECK-TOP | R40。按死亡时标志判定，入墓后可将同版本死者置于库顶。 |
| XG008-1 | XG008 杀意浸染 | 行动：选择目标地区，在该地区进行一次战斗对抗。若本方秘社上没有【暴露】，参与此次战斗对抗的目标本方角色获得［黑刀］直到回合结束。 | ✅ 已核查 | XG008_shayijinran.cs | SCN-XG008-REAL-TARGET-AREA-COMBAT / SCN-XG008-LOCKED-PARTICIPANT-GRANT | 地区先选，角色空槽或失效仍战斗。无暴露时只给有效参战者本回合黑刀。 |
| XG009-1 | XG009 第四千三百二十次尝试 | 在本次隐秘对抗后，自你的牌库中寻找一张名为余弦切的牌，将你的牌库洗牌，然后将其展示并将其置于你的牌库顶。 | ✅ 已核查 | XG009_disiqiansanbaiershicichangshi.cs | SCN-XG009-SECRET-SEARCH-AND-QUICK-ACTION | 隐秘展示后检索余弦切，先洗牌，再展示并置顶。 |
| XG009-2 | XG009 第四千三百二十次尝试 | 快速行动：消灭目标法师或非人类角色。 | ✅ 已核查 | XG009_disiqiansanbaiershicichangshi.cs | SCN-XG009-SECRET-SEARCH-AND-QUICK-ACTION / SCN-XG009-MAGE-OR-NONHUMAN-PRODUCTION | 快速打出消灭角色，法师和非人类两分支均须有角色资格。 |
| XG010-1 | XG010 领地巡查使 | 行动1，横置：自你的牌库中寻找一张名为鲜血的附属牌，将其结附在目标吸血鬼角色上，然后洗牌。 | ✅ 已核查 | XG010_lingdixunchashi.cs | SCN-XG010-TWO-ACTIVATIONS-HOSTS-AND-NAMES | R135。依裁定付一并横置，预选吸血鬼。只找鲜血附属结附后洗牌。 |
| XG010-2 | XG010 领地巡查使 | 行动5，横置：自你的牌库中寻找一张名为初拥的附属牌，将其结附在目标人类角色上，然后洗牌。 | ✅ 已核查 | XG010_lingdixunchashi.cs | SCN-XG010-TWO-ACTIVATIONS-HOSTS-AND-NAMES | 付五并横置，预选人类。只找初拥附属结附后洗牌。 |
| XG011-1 | XG011 阴魂术士 | [前缀] 【隐秘】灵体 | ✅ 已核查 | XG011_yinhunshushi.cs | XgFirstBatchTests.TestXg011_灵体与三档袭击 / SCN-SYS03-GRANT-PREREQ-TOGGLE | 灵体依本方隐秘动态获得和撤销。 |
| XG011-2 | XG011 阴魂术士 | 现身触发：若本方秘社上有【隐秘】，袭击1。若本方秘社上有【隐秘】【隐秘】，则再袭击1。若本方秘社上有【隐秘】【隐秘】【隐秘】，则再袭击1。 | ✅ 已核查 | XG011_yinhunshushi.cs | SCN-XG011-UNCOVER-REAL-STRIKE / SCN-XG011-STRIKE-LOCKS-SECRET-TIERS | R132。现身收集一至三档各一次袭击一，可独立排顺序和选目标，响应后不重判档位。 |
| XG012-1 | XG012 兽形变化 | [前缀] 结附于目标吸血鬼角色 | ✅ 已核查 | XG012_shouxingbianhua.cs | SCN-XG012-HOST-GRANTS-AND-REATTACH | 只允许吸血鬼角色作宿主。 |
| XG012-2 | XG012 兽形变化 | 持续：受此结附的角色获得［白刀］［黑刀］和【隐秘】机动，且额外具有蝙蝠类别。 | ✅ 已核查 | XG012_shouxingbianhua.cs | SCN-XG012-HOST-GRANTS-AND-REATTACH | 双刀和蝙蝠不依赖标志，机动依本方隐秘，改附后原宿主失去授予。 |
| XG012-3 | XG012 兽形变化 | 行动2：将兽形变化结附到另一个吸血鬼角色上。 | ✅ 已核查 | XG012_shouxingbianhua.cs | SCN-XG012-HOST-GRANTS-AND-REATTACH | 行动付二改附另一吸血鬼，排除当前宿主，目标换版不转移。 |
| XG013-1 | XG013 玛丽·林德博格 | 触发：每当另一个本方邪教徒进场时，若本方秘社上有【隐秘】，在该角色上放置一个时间标志。 | ✅ 已核查 | XG013_malilindeboge.cs | SCN-XG013-ENTER-REAL-TIME-MARKER / SCN-XG013-ENTER-REAL-TIME-MARKER-NEG / SCN-XG013-ENTER-LOCKS-SECRET | R132。仅另一本方邪教徒进场时检查本方隐秘，标志加给事件角色。响应中失去隐秘仍结算。 |
| XG013-2 | XG013 玛丽·林德博格 | 快速行动，牺牲另一个邪教徒：本回合中你正面打出的下一张【鸣钟教派】牌或具有【血】图标的牌，其所需费用减少2。 | ✅ 已核查 | XG013_malilindeboge.cs | SCN-XG013-SACRIFICE-DISCOUNT / SCN-XG013-SACRIFICE-ACTUAL-DISCOUNT | 牺牲另一邪教徒后，仅本回合下一张匹配的正面打出减二。鸣钟教派和血任一匹配，双命中不叠减。 |
| XG014-1 | XG014 朽灭者 | 混乱 | ✅ 已核查 | XG014_xiumiezhe.cs | SCN-XG014-DISCOUNT-CONFUSION-SPIRIT-AND-DISASTER | 混乱决定实际落区。 |
| XG014-2 | XG014 朽灭者 | [前缀] 【隐秘】灵体 | ✅ 已核查 | XG014_xiumiezhe.cs | SCN-XG014-DISCOUNT-CONFUSION-SPIRIT-AND-DISASTER | 灵体只在本方有隐秘时获得。 |
| XG014-3 | XG014 朽灭者 | 时间标志1 额外费用：每有一个已毁灭的地区，正面打出朽灭者的所需费用减少2。 | ✅ 已核查 | XG014_xiumiezhe.cs | SCN-XG014-DISCOUNT-CONFUSION-SPIRIT-AND-DISASTER | 进场时间标志一，正面打出按已毁灭地区数每区减二。 |
| XG014-4 | XG014 朽灭者 | 触发：当你打出一张灾难牌时，在目标已毁灭地区上放置一个势力标志。 | ✅ 已核查 | XG014_xiumiezhe.cs | SCN-XG014-DISCOUNT-CONFUSION-SPIRIT-AND-DISASTER | 本方打出灾难牌，选已毁灭地区放一个本方势力标志。 |
| XG015-1 | XG015 雾涌海怪 | 混乱 不能被装备结附 额外费用：每有一个已毁灭的地区，正面打出雾涌海怪的所需费用减少2。 | ✅ 已核查 | XG015_wuyonghaiguai.cs | SCN-XG015-FEE-BY-DESTROYED-AREAS / SCN-XG015-CONFUSION-LANDING-AND-EQUIP-REFUSED | 混乱、禁止装备，按毁灭地区数减费只用于正面打出。 |
| XG015-2 | XG015 雾涌海怪 | 现身触发：毁灭本地区。 | ✅ 已核查 | XG015_wuyonghaiguai.cs | SCN-XG015-REVEAL-DESTROYS-FINAL-AREA / SCN-XG015-REVEAL-DESTROYS-FINAL-AREA-EFFECT | 付费及效果现身都毁灭最终落区。 |
| XG015-3 | XG015 雾涌海怪 | 持续：若位于水域地区，则雾涌海怪上的能力图标数量增加一倍。 | ✅ 已核查 | XG015_wuyonghaiguai.cs | SCN-XG015-WATER-FINAL-LAYER-SIX-ICONS | 水域在末层倍增六种能力图标，防御不属于能力图标。 |
| XG016-1 | XG016 计时人戴森·帕佐 | 【暴露】领袖 时间标志1 | ✅ 已核查 | XG016_jishirendaisenpazuo.cs | SCN-SYS03-GRANT-PREREQ-TOGGLE / SCN-XG016-ENTER-REAL-TIME-MARKER | 暴露门控领袖，进场时间标志一不受暴露限制。 |
| XG016-2 | XG016 计时人戴森·帕佐 | 准备步骤触发：在目标角色或附属上放置X个时间标志，X为已毁灭的地区数量。 | ✅ 已核查 | XG016_jishirendaisenpazuo.cs | SCN-XG016-MARKERS-BY-DESTROYED / SCN-XG016-PREPARE-ATTACHMENT-MARKERS | 准备时可选角色或附属，按已毁灭地区数放时间标志。 |
| XG016-3 | XG016 计时人戴森·帕佐 | 持续：在本方角色上每有一个时间标志，该本方角色就获得+1防御力。在敌方角色上每有一个时间标志，该敌方角色就获得-1防御力。 | ✅ 已核查 | XG016_jishirendaisenpazuo.cs | SCN-XG016-DEF-PER-MARKER / SCN-XG016-TIME-DEFENSE-CURRENT-CHARACTERS | 每名正面角色按自身时间标志，本方加防、敌方减防。保留角色资格的附属适用，暗藏和纯附属不计，资格消失撤销增减。 |
| XG017-1 | XG017 专家研讨会 | [前缀] 公开 | ✅ 已核查 | XG017_zhuanjiayantaohui.cs | SCN-XG017-PUBLIC-RENOWN-AURA-AND-PLAN-ADVANCE | 公开禁止暗藏打出。 |
| XG017-2 | XG017 专家研讨会 | [前缀] 【暴露】声望 | ✅ 已核查 | XG017_zhuanjiayantaohui.cs | SCN-XG017-EXPOSED-RENOWN-POWER-CONTEST | 暴露才有声望，随标志变化参与或退出声望统计。 |
| XG017-3 | XG017 专家研讨会 | 持续：所有其他本方声望角色获得+1防御力。 | ✅ 已核查 | XG017_zhuanjiayantaohui.cs | SCN-XG017-PUBLIC-RENOWN-AURA-AND-PLAN-ADVANCE / SCN-XQ031-ATTACHED-RENOWN | 仅其他本方声望角色加一防御。R115 包括保有正面角色资格的附属，声望消失撤回。 |
| XG017-4 | XG017 专家研讨会 | 触发：每当一个本方声望角色进场时，目标本方计划推进1。 | ✅ 已核查 | XG017_zhuanjiayantaohui.cs | SCN-XG017-PUBLIC-RENOWN-AURA-AND-PLAN-ADVANCE | 本方声望角色进场触发，选择本方计划推进一。 |
| XG018-1 | XG018 欧米伽小姐 | [前缀] 【暴露】机动 | ✅ 已核查 | XG018_oumigaxiaojie.cs | XgFirstBatchTests.TestXg018_暴露机动门控 | 本方暴露控制机动。 |
| XG018-2 | XG018 欧米伽小姐 | 持续：你可以从本方资产区中打出声望角色牌，就如同其在你手中一样。 | ✅ 已核查 | XG018_oumigaxiaojie.cs | SCN-XG018-ASSET-PERMISSION-SCOPE / SCN-XG018-ASSET-REAL-RENOWN-PLAY / SCN-XG018-NETWORK-ASSET-CHARACTER-PLAY | 只从本方资产区打出声望角色，沿用手牌选区、忠诚及实付流程。 |
| XG018-3 | XG018 欧米伽小姐 | 强制触发：当你打出一张声望角色牌时，在双方秘社上各放置一个【暴露】标志。 | ✅ 已核查 | XG018_oumigaxiaojie.cs | SCN-XG018-EXPOSED-BOTH-COUNCILS / SCN-XG018-ASSET-REAL-RENOWN-PLAY | 本方打出声望角色强制给双方秘社各一暴露，按规则与隐秘抵消。 |
| XG019-1 | XG019 枪火谈判 | [前缀] 非资产 | ✅ 已核查 | XG019_qianghuotanpan.cs | SCN-XG-NONASSET-REAL-HAND-GATE | 拒绝把该牌作为资产。 |
| XG019-2 | XG019 枪火谈判 | 行动：选择目标地区，然后选择一项。若敌方秘社上有【暴露】【暴露】，则改为两项全选： ·消灭该地区上的至多两个目标暗藏者。 ·在该地区生成两个警察指示物角色。 | ✅ 已核查 | XG019_qianghuotanpan.cs | SCN-XG019-SHARED-AREA-THEN-MODE / SCN-XG019-CANCEL-MODE-RELEASES-LOCK / SCN-XG019-TWO-EXPOSED-ALL-MODES-LOCK-TARGETS / SCN-XG019-NETWORK-AREA-AND-TWO-COVERT-TARGETS | 先定地区再定模式。敌方两暴露时两项全选，至多消灭两名本区暗藏者并生成两名警察，取消不付款。 |
| XG020-1 | XG020 禁令 | ➖ 隐秘：若本方资产区中有政治家牌，+3 | ➖ 非效果 | XG020_jinling.cs | SCN-XG020-POLITICIAN-ASSET-DUEL-BONUS | 条件分值只认本方资产区政治家，敌方资产或本方手牌不加分。 |
| XG020-2 | XG020 禁令 | [前缀] 结附于本方秘社 | ✅ 已核查 | XG020_jinling.cs | SCN-XG020-POLITICIAN-ASSET-DUEL-BONUS | 仅本方秘社可作结附目标。 |
| XG020-3 | XG020 禁令 | [前缀] 非资产 | ✅ 已核查 | XG020_jinling.cs | SCN-XG-NONASSET-REAL-HAND-GATE | 拒绝作为资产，不依赖政治家条件。 |
| XG020-4 | XG020 禁令 | 进场触发：你选择一个数字。 | ✅ 已核查 | XG020_jinling.cs | SCN-XG020-BAN-NOT-YET-ACTIVE-AND-COST-MISMATCH | 进场触发结算时选择数字，选择前可响应。 |
| XG020-5 | XG020 禁令 | 持续：敌方玩家不能正面打出或付费翻面印刷费用为你选择之数字的牌。 | ✅ 已核查 | XG020_jinling.cs | SCN-XG020-CHOSEN-PRINTED-COST-PAYMENT-GATES / SCN-XG020-BAN-NOT-YET-ACTIVE-AND-COST-MISMATCH | 已记值才拦敌方对应印刷费用的正面打出和付费翻面，不以减后费用判定。 |
| XG020-6 | XG020 禁令 | [FAQ] FAQ： ◆禁令进场时，玩家可以响应打出禁令所选择费用的牌。 | ➖ 非效果 | XG020_jinling.cs | SCN-XG020-BAN-NOT-YET-ACTIVE-AND-COST-MISMATCH | FAQ 由进场触发响应窗口覆盖。 |
| XG021-1 | XG021 计划：幻影英雄 | [前缀] 结附于本方秘社 | ✅ 已核查 | XG021_jihuahuanyingyingxiong.cs | SCN-XG021-SECRET-PLAN-AND-ADVANCE / SCN-XG021-NETWORK-PLAY-AND-ADVANCE-FOREIGN-OWNER | 本方秘社为合法宿主，敌方不可选。 |
| XG021-2 | XG021 计划：幻影英雄 | [前缀] 【隐秘】秘密计划 | ✅ 已核查 | XG021_jihuahuanyingyingxiong.cs | SCN-XG021-SECRET-PLAN-AND-ADVANCE | 秘密打出要求本方隐秘，只有敌方隐秘时拒绝。 |
| XG021-3 | XG021 计划：幻影英雄 | 可推进 | ✅ 已核查 | XG021_jihuahuanyingyingxiong.cs | SCN-XG021-SECRET-PLAN-AND-ADVANCE / SCN-XG021-NETWORK-PLAY-AND-ADVANCE-FOREIGN-OWNER | 秘密计划实际推进一，受操控权约束。 |
| XG021-4 | XG021 计划：幻影英雄 | 行动，牺牲计划：幻影英雄：自你的牌库中寻找一张印刷费用小于X的声望角色牌，将其放置进场，且置于地区一，然后洗牌。X等于本附属上的推进标志数量。 | ✅ 已核查 | XG021_jihuahuanyingyingxiong.cs | SCN-XG021-4-SEARCH-RENOWN / SCN-XG021-ATTACHMENT-ACTIVATION-BY-CONTROLLER / SCN-XG021-SACRIFICE-NO-LOYALTY | 操控者牺牲，按牺牲前推进数检索印刷费严格较低的声望角色入地区一后洗牌。 |
| XG021-5 | XG021 计划：幻影英雄 | [FAQ] FAQ： ◆因计划： 幻影英雄的行动能力置入地区一的角色无需满足忠诚需求。 | ➖ 非效果 | XG021_jihuahuanyingyingxiong.cs | SCN-XG021-SACRIFICE-NO-LOYALTY | FAQ 无忠诚也可置入，三推进不能取三费，四推进可取。 |
| XG022-1 | XG022 马图塔·帕度柯妮 | 迟缓 声望 | ✅ 已核查 | XG022_matutapadukeni.cs | SCN-XG022-SLOW-SECRET-FAMOUS-AND-NAMED-SEARCH / SCN-XG022-SECRET-SLOW-ENTRY | 默认迟缓并具声望，隐秘另行压制迟缓。 |
| XG022-2 | XG022 马图塔·帕度柯妮 | [前缀] 【隐秘】传闻 | ✅ 已核查 | XG022_matutapadukeni.cs | SCN-XG022-SLOW-SECRET-FAMOUS-AND-NAMED-SEARCH / SCN-XQ036-MILLS-WM095-AND-CHECKS-XG022-SECRET | 仅本方隐秘时具传闻，XQ036 实际从牌库送墓复核。 |
| XG022-3 | XG022 马图塔·帕度柯妮 | 持续：若本方秘社上有【隐秘】，马图塔·帕度柯妮失去迟缓。 | ✅ 已核查 | XG022_matutapadukeni.cs | SCN-XG022-SECRET-SLOW-ENTRY | 隐秘时失去迟缓，按进场时状态决定横置。 |
| XG022-4 | XG022 马图塔·帕度柯妮 | 快速行动，横置：自你的牌库中寻找一张名为光能盾的牌，展示后置于你的手中，然后洗牌。 | ✅ 已核查 | XG022_matutapadukeni.cs | SCN-XG022-SLOW-SECRET-FAMOUS-AND-NAMED-SEARCH | 快速行动以横置为代价，检索光能盾并展示，入手后洗牌。 |
| XG023-1 | XG023 阿拜多斯的挽歌 | [前缀] 【暴露】非资产 | ✅ 已核查 | XG023_abaiduosidewange.cs | SCN-XG-EXPOSED-NONASSET-REAL-HAND-GATE | 只有本方暴露才禁止作为资产。 |
| XG023-2 | XG023 阿拜多斯的挽歌 | 快速行动：你和你墓地中的牌获得屏障直到回合结束。进行一次隐秘对抗。然后若你的隐秘等级高于敌方玩家，预测1。 | ✅ 已核查 | XG023_abaiduosidewange.cs | SCN-XG023-BARRIER-PLAYER-AND-GRAVEYARD / SCN-XG023-GRAVEYARD-TARGET-ADMISSION-AND-EXPIRY / SCN-XG023-DUEL-THEN-PREDICTION | 本方玩家及结算时墓地牌得本回合屏障。随后对抗，等级领先才预测一张。 |
| XG024-1 | XG024 寂静的山谷 | [前缀] 结附于目标附属 | ✅ 已核查 | XG024_jijingdeshangu.cs | SCN-XG024-HOST-ABILITY-SUPPRESSION-AND-RESTORE / SCN-XG024-ENTER-DRAW-OWN-SECRET | 目标须为附属，可结附敌方附属。 |
| XG024-2 | XG024 寂静的山谷 | 进场触发：若本方秘社上有【隐秘】，抓一张牌。 | ✅ 已核查 | XG024_jijingdeshangu.cs | SCN-XG024-ENTER-DRAW-OWN-SECRET / SCN-XG024-ENTER-LOCKS-SECRET | R132。进场收集时检查本方隐秘，响应中失去不影响抓一张。 |
| XG024-3 | XG024 寂静的山谷 | 持续：受此结附的附属，失去所有持续、触发和行动能力。 | ✅ 已核查 | XG024_jijingdeshangu.cs | SCN-XG024-HOST-ABILITY-SUPPRESSION-AND-RESTORE / SCN-XG024-BLANKED-HOST-NEW-AND-QUEUED-ABILITIES | 宿主持续、触发、行动失效，不追溯已入栈能力，保留领域。最后一层移走恢复。 |
| XG025-1 | XG025 伥鬼 | [前缀] 灵体 | ✅ 已核查 | XG025_changgui.cs | SCN-XG025-SPIRIT-PREVENTS-DAMAGE / SCN-SPIRIT-COVERT-DOMAINS | R186。双方暗藏者不计领域，灵体一方严格较多才防止普通伤害。 |
| XG025-2 | XG025 伥鬼 | 行动1：将相邻地区的目标敌方角色移动到本地区。该能力每回合只能发动一次。若伥鬼被封印在角色上，该能力也可发动。 | ✅ 已核查 | XG025_changgui.cs | SCN-XG025-ADJACENT-ENEMY-ONLY-AND-ONCE-PER-TURN / SCN-XG025-SEALED-SOURCE-ADJACENT-ORIGIN / SCN-XG025-NETWORK-SEALED-BADGE-ACTIVATION | 行动付一限每回合一次，移来相邻敌方角色。被封印时从角色宿主所在地区判相邻。 |
| XG025-3 | XG025 伥鬼 | 死亡触发：若本方秘社上有【隐秘】，从墓地将伥鬼封印在目标角色上。 | ✅ 已核查 | XG025_changgui.cs | SCN-XG025-DEATH-SEALS-LOCKED-GRAVE-CARD | R41。本方隐秘时死亡触发，锁墓中死者与目标角色，无宿主不入栈。 |
| XG026-1 | XG026 看场打手 | [前缀] 【隐秘】护卫1 | ✅ 已核查 | XG026_kanchangdashou.cs | SCN-XG026-GUARD-WHITE-STAR-AND-SACRIFICE-BARRIER | 护卫一只在本方隐秘时有效。 |
| XG026-2 | XG026 看场打手 | 持续：若位于有本方势力标志的地区，看场打手获得［白星］。 | ✅ 已核查 | XG026_kanchangdashou.cs | SCN-XG026-GUARD-WHITE-STAR-AND-SACRIFICE-BARRIER | 所在地区有本方势力才给白星。 |
| XG026-3 | XG026 看场打手 | 快速行动1，牺牲看场打手，目标本方附属获得屏障直到回合结束。 | ✅ 已核查 | XG026_kanchangdashou.cs | SCN-XG026-GUARD-WHITE-STAR-AND-SACRIFICE-BARRIER | 快速付一并牺牲自身，使目标本方附属获屏障至回合末，无同区限制。 |
| XG027-1 | XG027 悍狼的怨灵 | [前缀] 灵体 | ✅ 已核查 | XG027_hanlangdeyuanling.cs | SCN-XG027-SPIRIT-DAMAGE | 本方领域领先时灵体防伤，持平时受伤。 |
| XG027-2 | XG027 悍狼的怨灵 | 持续：你所打出的诅咒牌其所需费用减少1。 | ✅ 已核查 | XG027_hanlangdeyuanling.cs | SCN-XG027-CURSE-PLAY-PAYS-DISCOUNT | 本方打出诅咒时实付减一。 |
| XG027-3 | XG027 悍狼的怨灵 | 墓地触发：每当一个敌方角色死亡时，你可以支付1，然后将悍狼的怨灵以暗藏者状态从墓地放置进场，并置于该死亡角色之前所在的地区。 | ✅ 已核查 | XG027_hanlangdeyuanling.cs | SCN-XG027-GRAVEYARD-PLAY-AT-DEATH-AREA / SCN-XG027-DECLINED-PAYMENT-AND-SOURCE-VERSION | 在墓地见敌方角色死亡可付一，暗藏进入死亡地区，拒付或来源换版则不进场。 |
| XG028-1 | XG028 违禁品临时收容所 | [前缀] 结附于目标地区 | ✅ 已核查 | XG028_weijinpinlinshishourongsuo.cs | SCN-XG028-PREP-MILL-GRAVE-PICK-AND-UNTAP | 结附于目标地区。 |
| XG028-2 | XG028 违禁品临时收容所 | 准备阶段触发：将你的牌库顶牌置于墓地。 | ✅ 已核查 | XG028_weijinpinlinshishourongsuo.cs | SCN-XG028-PREP-MILL-GRAVE-PICK-AND-UNTAP | 准备触发将本方库顶送墓。 |
| XG028-3 | XG028 违禁品临时收容所 | 行动2，横置：将你墓地中的目标角色牌置于你的手中。若本方秘社上有【隐秘】，重置违禁品临时收容所。 | ✅ 已核查 | XG028_weijinpinlinshishourongsuo.cs | SCN-XG028-PREP-MILL-GRAVE-PICK-AND-UNTAP | 行动付二横置，选本方墓地角色回手。本方隐秘时独立重置同版本来源，目标丢失仍检查后段。 |
| XG029-1 | XG029 昔日阴影 | [前缀] 灵体 | ✅ 已核查 | XG029_xiriyinying.cs | SCN-XG029-SPIRIT-DAMAGE-PREVENTION | 灵体按领域条件防止伤害。 |
| XG029-2 | XG029 昔日阴影 | 行动2，横置：将封印在昔日阴影上的目标牌移动并封印在另一个目标角色上。若移动的是梦魇牌，则对该目标角色造成1点创伤。 | ✅ 已核查 | XG029_xiriyinying.cs | SCN-XG029-TRANSFER-SEALED-NIGHTMARE / SCN-XG029-TRANSFER-IDENTITY-AND-NONNIGHTMARE | 付二横置，锁来源封印牌及另一名角色，转封成功且移走梦魇才创伤新宿主一。 |
| XG030-1 | XG030 乔治·帕佐，幻象大师 | 触发：当一张本方卡牌被封印在敌方角色上时，横置该角色。 | ✅ 已核查 | XG030_qiaozhipazuohuanxiangdashi.cs | SCN-XG030-OWN-CARD-SEALED-ON-ENEMY-CHARACTER | 本方牌封在敌方角色才横置该角色。 |
| XG030-2 | XG030 乔治·帕佐，幻象大师 | 触发：当每回合的首次隐秘对抗结束时，将本方此次展示的牌从牌库封印在目标角色上。 | ✅ 已核查 | XG030_qiaozhipazuohuanxiangdashi.cs | SCN-XG030-FIRST-FINISHED-DUEL-LOCKS-SHOWN-CARD | R43。本回合首次隐秘对抗结束后取本方展示牌，从牌库封于目标角色。错过首次不补，无合法宿主不收集。 |
| XG031-1 | XG031 谜之崔米拉奎亚 | [前缀] 灵体 混乱 | ✅ 已核查 | XG031_mizhicuimilakuiya.cs | SCN-KWFAM-SPIRIT / SCN-KWFAM-CONFUSION | 灵体及混乱无隐秘门槛。 |
| XG031-2 | XG031 谜之崔米拉奎亚 | [前缀] 【隐秘】撤回 | ✅ 已核查 | XG031_mizhicuimilakuiya.cs | XgFirstBatchTests.TestXg031_灵体无条件与隐秘撤回 / SCN-SYS03-GRANT-PREREQ-TOGGLE | 仅撤回依赖本方隐秘。 |
| XG031-3 | XG031 谜之崔米拉奎亚 | 额外费用：每有一个具有［黑眼］或［白眼］图标的敌方角色，打出或翻面谜之崔米拉奎亚所需的费用减少1。 | ✅ 已核查 | XG031_mizhicuimilakuiya.cs | SCN-XG031-ICON-DISCOUNT-PAID-BOTH-CHANNELS | 两种付费通道均按当前有黑眼或白眼的敌方角色张数减费，双眼只计一名。 |
| XG031-4 | XG031 谜之崔米拉奎亚 | 行动，横置：对目标具有［黑眼］或［白眼］图标的角色造成1点创伤。 | ✅ 已核查 | XG031_mizhicuimilakuiya.cs | SCN-XG031-TRAUMA-ICON-TARGET / SCN-XG031-TAP-FOR-TRAUMA | 无眼不支付横置。白眼或获授黑眼均合法，结算受创伤一。 |
| XG032-1 | XG032 贝兰丹娜的抚触 | 持续：若本方秘社为梦魇主母，则名为贝兰丹娜的抚触的牌，构筑时在牌组中的数量没有限制。 | ➖ 非效果 | XG032_beilandannadefuchu.cs | SCN-XG032-DREAM-MOTHER-COPY-LIMIT | R63、R133。构筑例外，只有梦魇主母解除同名数量上限。 |
| XG032-2 | XG032 贝兰丹娜的抚触 | 行动：横置目标角色。若横置的是本方梦魇角色，你可以在本方秘社上放置一个复苏标志。 | ✅ 已核查 | XG032_beilandannadefuchu.cs | SCN-XG032-TAP-RESULT-OPTIONAL-RECOVERY | 只在本方梦魇实际由竖转横后询问是否给本方秘社复苏一。 |
| XG033-1 | XG033 精神折磨 | 行动：目标敌方玩家选择一个其所操控的角色，该角色受到1点创伤伤害。进行一次隐秘对抗。然后若你的隐秘等级高于敌方玩家，消灭所有其上有创伤标志的角色。 | ✅ 已核查 | XG033_jingshenzhemo.cs | SCN-XG033-TARGET-PLAYER-SELECTS-OWN-CHARACTER / SCN-XG033-TRAUMA-THEN-DUEL-THEN-SWEEP | 指定敌方玩家，由其自选所控角色受一创伤。对抗后隐秘等级严格领先才消灭双方已有创伤的角色，含保有角色资格的附属。 |
| XG034-1 | XG034 血中孕生 | [前缀] 【暴露】非资产 | ✅ 已核查 | XG034_xuezhongyunsheng.cs | SCN-XG-EXPOSED-NONASSET-REAL-HAND-GATE | 本方暴露时不可作为资产。 |
| XG034-2 | XG034 血中孕生 | 行动：自你牌库顶的十张牌中寻找任意数量的梦魇牌，将这些牌展示后置于你的手中，然后将其余的牌洗回牌库。 | ✅ 已核查 | XG034_xuezhongyunsheng.cs | SCN-XG034-ZERO-PICK-AND-REST-SHUFFLE / SCN-XG034-TOP-TEN-WAIT-FOR-PUBLIC-REVEAL | 私看顶十选任意数量梦魇，允许零张。公开展示确认后才入手，其余洗回。 |
| XG035-1 | XG035 痛苦的转变 | [前缀] 结附于目标本方人类角色 | ✅ 已核查 | XG035_tongkudezhuanbian.cs | SCN-XG035-HOST-DEATH-SEARCH-AREA / SCN-XG035-SECRET-GATE | 仅可结附本方人类角色。 |
| XG035-2 | XG035 痛苦的转变 | 触发：当受此结附的角色死亡时，若本方秘社上有【隐秘】，你可以从本方牌库中寻找一张非人类角色牌，将其放置进场并位于本地区，然后洗牌。 | ✅ 已核查 | XG035_tongkudezhuanbian.cs | SCN-XG035-SECRET-GATE / SCN-XG035-DEATH-AREA-AFTER-MOVE / SCN-XG035-DEATH-LOCKS-SECRET | R132。宿主死亡收集时检查本方隐秘。可找非人类角色放入死亡地区，再洗牌，响应不重判隐秘。 |
| XG035-3 | XG035 痛苦的转变 | [FAQ] FAQ： ◆因痛苦的转变的触发能力放置进场的角色无需满足其忠诚要求。 | ➖ 非效果 | XG035_tongkudezhuanbian.cs | SCN-XG035-NO-LOYALTY-ON-PLACE / SCN-XG035-DEATH-AREA-AFTER-MOVE | FAQ 直接放置进场不检查忠诚。 |
| XG036-1 | XG036 保留地猎人 | ➖ 隐秘：+1 | ➖ 非效果 | XG036_baoliudilieren.cs | SecretDuelTests.TestSecretValue_卡库回填与卡文一致 | 印刷隐秘加一。 |
| XG036-2 | XG036 保留地猎人 | [前缀] 公开 | ✅ 已核查 | XG036_baoliudilieren.cs | SCN-KWFAM-PUBLIC / XgFirstBatchTests.TestXg036_公开非资产与黑眼条件 | 公开限制暗藏打出。 |
| XG036-3 | XG036 保留地猎人 | [前缀] 非资产 | ✅ 已核查 | XG036_baoliudilieren.cs | SCN-XG-NONASSET-REAL-HAND-GATE / SCN-KWFAM-NONASSET | 手牌不可作为资产。 |
| XG036-4 | XG036 保留地猎人 | 持续：若位于荒野、山脉或已毁灭的地区，则保留地猎人获得［黑眼］。 | ✅ 已核查 | XG036_baoliudilieren.cs | SCN-XG036-LIVE-AREA-PREREQ | 荒野、山脉或已毁灭满足任一即给黑眼一个，重合不叠加，随地区变化重算。 |
| XG037-1 | XG037 玫之米歇尔 | ➖ 隐秘：+3 | ➖ 非效果 | XG037_meizhimixieer.cs | SCN-XG037-SECRET-VALUE-NONASSET-AND-UNIQUE / SecretDuelTests.TestSecretValue_卡库回填与卡文一致 | 印刷隐秘加三。 |
| XG037-2 | XG037 玫之米歇尔 | [前缀] 非资产 唯一 | ✅ 已核查 | XG037_meizhimixieer.cs | SCN-XG037-SECRET-VALUE-NONASSET-AND-UNIQUE / SCN-XG-NONASSET-REAL-HAND-GATE | 非资产。本行唯一读取构筑字段，场上独有身份另行判断。 |
| XG038-1 | XG038 缅因猫“高兴” | ➖ 隐秘：+2 | ➖ 非效果 | XG038_mianyinmaogaoxing.cs | SecretDuelTests.TestSecretValue_卡库回填与卡文一致 | 印刷隐秘加二。 |
| XG038-2 | XG038 缅因猫“高兴” | 【隐秘】撤回 不能被装备结附 | ✅ 已核查 | XG038_mianyinmaogaoxing.cs | SCN-XG038-SECRET-WITHDRAW-NO-EQUIP-AND-ENTER-DUEL | 隐秘只门控撤回，无条件禁止装备。 |
| XG038-3 | XG038 缅因猫“高兴” | 进场触发：进行一次隐秘对抗。然后若你的隐秘等级高于敌方玩家，抓一张牌。 | ✅ 已核查 | XG038_mianyinmaogaoxing.cs | SCN-XG038-SECRET-WITHDRAW-NO-EQUIP-AND-ENTER-DUEL / SCN-XG038-DUEL-WINNER-CHOICE-AND-CONTINUATION | 进场对抗，完成胜者选择后仅隐秘等级严格领先才抓一张。 |
| XG038-4 | XG038 缅因猫“高兴” | 持续：不能被事务牌指定为目标。 | ✅ 已核查 | XG038_mianyinmaogaoxing.cs | SCN-XG038-SORCERY-PROTECTION-ONLY | 只禁止事务牌指定，角色能力或不指定的群体效果仍可生效。 |
| XG039-1 | XG039 驻唱歌手 | [前缀] 【隐秘】声望 | ✅ 已核查 | XG039_zhuchanggeshou.cs | XgFirstBatchTests.TestXg039_隐秘声望门控 / SCN-SYS03-GRANT-PREREQ-TOGGLE | 本方隐秘控制声望，取消隐秘即撤回授予。 |
| XG039-2 | XG039 驻唱歌手 | 持续：每个回合中你所打出或付费翻面的第一张印刷费用大于或等于6的牌，其所需费用减少2。 | ✅ 已核查 | XG039_zhuchanggeshou.cs | SCN-XG039-TWO-CHANNELS-SHARE-FIRST-QUALIFICATION / SCN-XG039-FILTER-AND-RECOVERY / SCN-XG039-FREE-PLAY-CONSUMES-AND-RECOVERS / SCN-XG039-FIRST-QUALIFIED-PLAY-CONSUMES-AT-ZERO | 印刷费至少六的首张打出或付费翻面减二，跨通道共享。免费打出及减到零都占用，低费不占，下回合恢复。 |
| XG040-1 | XG040 海啸 | [前缀] 结附于目标地区 | ✅ 已核查 | XG040_haixiao.cs | SCN-XG040-DESTROY-ATTACHED-AREA-AND-WATER | 结附目标地区，效果以该宿主为准。 |
| XG040-2 | XG040 海啸 | 进场强制触发：毁灭受此结附的地区。然后若你的隐秘等级高于敌方玩家，抓一张牌。 | ✅ 已核查 | XG040_haixiao.cs | SCN-XG040-FORCED-DESTROY-NO-DRAW-WHEN-BEHIND / SCN-XG040-DESTROY-ATTACHED-AREA-AND-WATER | 进场强制毁灭宿主地区，成功且隐秘等级严格领先时抓一张。 |
| XG040-3 | XG040 海啸 | 持续：受此结附的地区额外具有水域类别。 | ✅ 已核查 | XG040_haixiao.cs | SCN-XG040-DESTROY-ATTACHED-AREA-AND-WATER | 给宿主添加水域类别，来源离场撤回。 |
| XG041-1 | XG041 余时清零 | 额外费用：自本方角色或附属上移除X个时间标志。 | ✅ 已核查 | XG041_yushiqingling.cs | SCN-XG041-NETWORK-ALLOCATION-CANCEL-WITHOUT-COST / SCN-XG041-COST-WINDOW-CANCEL-AND-MIXED-SOURCES | 宣告从本方角色或附属分配移除时间标志，取消不扣，仍需支付基础费用。 |
| XG041-2 | XG041 余时清零 | 行动：进行一次隐秘对抗。本次隐秘对抗中你所展示的牌获得+X。 | ✅ 已核查 | XG041_yushiqingling.cs | SCN-XG041-PAID-MARKERS-ARE-DUEL-BONUS | 支付的标志数只增加本次对抗本方展示值。 |
| XG042-1 | XG042 连环爆炸 | [前缀] 【暴露】非资产 | ✅ 已核查 | XG042_lianhuanbaozha.cs | SCN-XG-EXPOSED-NONASSET-REAL-HAND-GATE | 仅本方暴露时非资产。 |
| XG042-2 | XG042 连环爆炸 | 行动：选择一项： ·消灭所有结附在秘社上的附属。 ·消灭所有结附在已毁灭的地区上的附属。 | ✅ 已核查 | XG042_lianhuanbaozha.cs | SCN-XG042-MODE-CANCEL-NO-SIDE-EFFECT / SCN-XG042-HOST-MODES-PRODUCTION | 宣告时选一项，取消不付费。结算依秘社或已毁灭地区宿主筛双方附属，一次快照后全部消灭。 |
| XG043-1 | XG043 暗夜密谋 | [前缀] 【暴露】非资产 | ✅ 已核查 | XG043_anyemimou.cs | SCN-XG043-EXPOSED-BLOCKS-ASSET-AND-CANCEL / SCN-XG-EXPOSED-NONASSET-REAL-HAND-GATE | 暴露限制非资产，不限制作为事务打出。 |
| XG043-2 | XG043 暗夜密谋 | 行动：目标玩家弃两张手牌。 | ✅ 已核查 | XG043_anyemimou.cs | SCN-XG043-NETWORK-DISCARD-SEAT-SECRECY / SCN-XG043-NETWORK-HAND-PLAYER-CHOICE / SCN-XG043-TARGET-PLAYER-SEATS / SCN-XG043-DISCARD-TWO | R74。行动按普通事务打出，先选任一玩家，目标玩家私选弃两张，不公开对方手牌。 |
| XG044-1 | XG044 街垒 | [前缀] 结附于目标地区 | ✅ 已核查 | XG044_jielei.cs | SCN-XG044-AREA-ATTACHMENT-GUARD | 结附目标地区。 |
| XG044-2 | XG044 街垒 | 护卫2 | ✅ 已核查 | XG044_jielei.cs | SCN-XG044-NETWORK-GUARD-DAMAGE / SCN-XG044-AREA-ATTACHMENT-GUARD | 本地区按护卫二优先分配战斗伤害。 |
| XG044-3 | XG044 街垒 | 持续：街垒可视同角色般被分配战斗伤害，且会因受到致命伤害而被消灭。 | ✅ 已核查 | XG044_jielei.cs | SCN-XG044-COMBAT-DAMAGE-AND-LETHAL-ATTACHMENT | R45。以印刷防御二参与战斗伤害分配，达到致命伤害走统一死亡处理。 |
| XG045-1 | XG045 头版头条 | [前缀] 结附于本方秘社 | ✅ 已核查 | XG045_toubantoutiao.cs | SCN-XG045-RENOWN-MODES-ATTACH-SIDE-AND-TAP-COST | 结附限本方秘社。 |
| XG045-2 | XG045 头版头条 | 行动1，横置：目标角色获得或失去声望直到本回合结束。 | ✅ 已核查 | XG045_toubantoutiao.cs | SCN-XG045-RENOWN-MODES-ATTACH-SIDE-AND-TAP-COST / SCN-XQ031-ATTACHED-RENOWN | 行动付一横置，目标角色本回合获得或失去声望，带动声望光环即时变化。 |
| XG045-3 | XG045 头版头条 | 行动，横置三个本方声望角色：在敌方秘社上放置一个【暴露】标志。 | ✅ 已核查 | XG045_toubantoutiao.cs | SCN-XG045-ATTACHED-RENOWN-COST / SCN-XG045-RENOWN-MODES-ATTACH-SIDE-AND-TAP-COST | 一次选三名未横置本方声望角色横置，敌方秘社加一暴露。含保有资格的附属角色，排除已失去声望者。 |
| XG046-1 | XG046 星光俱乐部 | [前缀] 结附于目标地区 | ✅ 已核查 | XG046_xingguangjulebu.cs | SCN-XG046-OWNED-POWER-AND-SEPARATE-ACTIVATORS | 结附地区，势力归属分别记录。 |
| XG046-2 | XG046 星光俱乐部 | 行动，弃一张演出或艺术家牌：在星光俱乐部上放置一个本方势力标志。双方玩家都能发动该能力，且每回合各只能发动一次。 | ✅ 已核查 | XG046_xingguangjulebu.cs | SCN-XG046-NETWORK-BOTH-ACTIVATORS / SCN-XG046-OWNED-POWER-AND-SEPARATE-ACTIVATORS | 双方各可弃演出或艺术家牌，放发动方势力一，每方每回合独立限一次。 |
| XG046-3 | XG046 星光俱乐部 | 强制触发：每当有玩家赢得隐秘对抗时，在星光俱乐部上放置一个该玩家的势力标志。 | ✅ 已核查 | XG046_xingguangjulebu.cs | SCN-XG046-OWNED-POWER-AND-SEPARATE-ACTIVATORS | 隐秘对抗有胜者才强制放胜者势力。 |
| XG046-4 | XG046 星光俱乐部 | [FAQ] FAQ： ◆若星光俱乐部上同时有双方玩家的势力标志，则立即移除相等的数量，直到该地区只有一方玩家的势力标志。 ◆计算一张地区牌上的势力标志是否达到该地区的势力值上限时，星光俱乐部上的势力标志一起计算。 | ➖ 非效果 | XG046_xingguangjulebu.cs | SCN-XG046-OWNED-POWER-AND-SEPARATE-ACTIVATORS | FAQ 双方势力等量抵消，余额计入宿主地区势力上限检查。 |
| XG047-1 | XG047 嗜睡症候群 | ➖ 隐秘：+3 | ➖ 非效果 | XG047_shishuizhenghouqun.cs | SecretDuelTests.TestSecretValue_卡库回填与卡文一致 | 印刷隐秘加三。 |
| XG047-2 | XG047 嗜睡症候群 | [前缀] 撤回 结附于目标地区 | ✅ 已核查 | XG047_shishuizhenghouqun.cs | SCN-XG047-UNCONDITIONAL-WITHDRAW / SCN-XG047-BOTH-SIDES-SKIP-RESET | R136 依卡图补独立撤回，结附于地区，撤回不依赖隐秘。 |
| XG047-3 | XG047 嗜睡症候群 | 持续：该地区上的所有角色和暗藏者略过重置步骤。 | ✅ 已核查 | XG047_shishuizhenghouqun.cs | SCN-XG047-BOTH-SIDES-SKIP-RESET / SCN-XG047-RESET-STEP-ONLY | 该区双方角色及暗藏者跳过重置步骤，保有角色资格的附属适用，纯附属不适用，效果重置照常。 |
| XG048-1 | XG048 铁笼拳击赛场 | [前缀] 【隐秘】传闻 | ✅ 已核查 | XG048_tielongquanjisaichang.cs | SCN-XG048-RUMOR-DISCARD-SECRET-GATE / SCN-SYS03-GRANT-PREREQ-TOGGLE | 本方隐秘才授予传闻，效果弃牌时可封印到所选角色，只有敌方隐秘不触发。 |
| XG048-2 | XG048 铁笼拳击赛场 | [前缀] 【暴露】非资产 | ✅ 已核查 | XG048_tielongquanjisaichang.cs | SCN-XG-EXPOSED-NONASSET-REAL-HAND-GATE / XgFirstBatchTests.TestXg048_传闻与非资产的标志前提 | 非资产仅检查本方暴露，与传闻条件分开判定。 |
| XG048-3 | XG048 铁笼拳击赛场 | [前缀] 结附于本方秘社 | ✅ 已核查 | XG048_tielongquanjisaichang.cs | XgThirdBatchTests.TestXg048_结附本方秘社与进场隐秘对抗 | 仅允许结附本方秘社。 |
| XG048-4 | XG048 铁笼拳击赛场 | 进场触发：进行一次隐秘对抗。 | ✅ 已核查 | XG048_tielongquanjisaichang.cs | SCN-XG048-ENTER-REAL-DUEL | 进场触发实际隐秘对抗。 |
| XG048-5 | XG048 铁笼拳击赛场 | 持续：在进行隐秘对抗时，你所展示的罪犯角色牌获得+X。X为该牌能力栏内印刷的［黑刀］和［白刀］能力图标数量之和。 | ✅ 已核查 | XG048_tielongquanjisaichang.cs | SCN-XG048-SHOWN-OUTLAW-BONUS / SCN-XG048-ACTUAL-DUEL-PRINTED-BLADES / XgThirdBatchTests.TestNp62_印刷口径不含运行期授予 | 只给本方展示的罪犯角色牌加其自身印刷黑刀与白刀之和，不计运行期授予。 |
