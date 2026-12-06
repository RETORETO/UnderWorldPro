# JZ 卡包 · 效果脚本反向翻译（脚本口径）

> **这份文档是怎么来的**：只读 `Cards/Effects/PlayerCards/JZ/*.cs` 的 `EffectData` **字段**，
> 加上引擎枚举（`EffectAction.cs` / `EffectData.cs` / `Enums.cs` / `TargetRule.cs`）的中文注释，
> **不读取 `.tres` 卡文**。每节末尾的『脚本内嵌 CardText / FaqNote』只作**对照**贴出，不参与释义。
>
> 生成器：`工具/效果脚本反向翻译.py --pack JZ`　｜　77 个文件 / 152 条效果。
> 覆盖：卡数据 `Cards/Data/PlayerCards/JZ` 共 77 张 tres，脚本 77 个；无『有卡无脚本』；无『有脚本无卡』。
> 释义是**模板拼装**的（保真优先、可读第二）；拿不准时以同一段的『字段事实』表为准。

## 怎么读

每条效果三块：

1. **脚本口径中文** —— 把字段拼成一句话（先看这个）；
2. **字段事实** —— 逐字段原值 + 中文释义（有疑问以这里为准）；
3. **对照与提示** —— 脚本内嵌 `CardText` / `FaqNote`（仅对照，不作依据）＋ 启发式可疑点。

符号：`⇒` 前＝什么时候发生，后＝发生什么；`｜` 分隔目标条件；`〔 〕`＝动作级修饰（可选 / 『然后』从属 / 前置谓词）；`门禁`＝事件卡必须满足的条件；`声明`＝持续、光环、自检这类非动作语义。

## 总览

| # | 卡（脚本 ID） | 卡名 | 效果条数 | 时机构成 |
|---|---|---|---|---|
| 1 | `JZ001_furuiyadi` | 芙瑞雅·迪 | 1 | 当任意卡被横置时 |
| 2 | `JZ002_ximusijiaoshou` | 西姆斯教授 | 1 | 进场触发 |
| 3 | `JZ003_xuexiaoxinshi` | 雪鸮信使 | 3 | 关键词、进场触发×2 |
| 4 | `JZ004_chuansongmen` | 传送门 | 1 | 附属激活能力 |
| 5 | `JZ005_shanshuo` | 闪烁 | 1 | 事务卡打出结算 |
| 6 | `JZ006_shikonglangchao` | 时空浪潮 | 1 | 事务卡打出结算 |
| 7 | `JZ007_zhoufagujuan` | 咒法古卷 | 2 | 当任意卡进入墓地时、附属激活能力 |
| 8 | `JZ008_xingyunxinren` | 幸运新人 | 1 | 关键词 |
| 9 | `JZ009_zhihuiguanxieergaiyousun` | 指挥官谢尔盖，“游隼” | 2 | 关键词、角色激活能力 |
| 10 | `JZ010_bolao` | “伯劳” | 2 | 关键词、当任意卡死亡时 |
| 11 | `JZ011_xingyuntujiao` | 幸运兔脚 | 1 | 附属激活能力 |
| 12 | `JZ012_tiexinlvban` | 贴心旅伴 | 2 | 持续、进场触发 |
| 13 | `JZ013_mimengqiezei` | 迷梦窃贼 | 1 | 赢得调查对抗时 |
| 14 | `JZ014_shengxiawangtingchuanlingguan` | 盛夏王廷传令官 | 1 | 角色激活能力 |
| 15 | `JZ015_xianwangaobolong` | 仙王奥伯龙 | 4 | 关键词、持续×2、当任意卡死亡时 |
| 16 | `JZ016_xianhoutaitanniya` | 仙后泰坦尼亚 | 4 | 持续×2、关键词、回合开始 |
| 17 | `JZ017_yuehuadujiaoshou` | 月华独角兽 | 2 | 持续×2 |
| 18 | `JZ018_dongjiangjun` | 冬将军 | 5 | 持续×2、关键词×2、静止/常驻规则 |
| 19 | `JZ019_akadiyazhiqiao` | 阿卡迪亚之桥 | 1 | 事务卡打出结算 |
| 20 | `JZ020_qiurizhige` | 秋日之歌 | 1 | 事务卡打出结算 |
| 21 | `JZ021_xianzizhiyiciqing` | 仙子之翼刺青 | 3 | 持续×2、附属激活能力 |
| 22 | `JZ022_anyeyoulvezhe` | 暗夜游掠者 | 1 | 进场触发 |
| 23 | `JZ023_xueyanzhaojiren` | 血宴召集人 | 1 | 现身触发 |
| 24 | `JZ024_kadinazhuijiren` | 卡迪纳追迹人 | 1 | 现身触发 |
| 25 | `JZ025_kadinalieshazhe` | 卡迪纳猎杀者 | 1 | 进场触发 |
| 26 | `JZ026_xiuzhongduwu` | 袖中毒物 | 4 | 当任意卡被检视时、当任意卡被消灭时、关键词×2 |
| 27 | `JZ027_hadashaaifuluode` | 哈达莎·爱弗罗德 | 1 | 现身触发 |
| 28 | `JZ028_huowateaifuluode` | 霍瓦特·爱弗罗德 | 3 | 当任意卡被弃置时、关键词×2 |
| 29 | `JZ029_ruichijinghuan` | 锐齿颈环 | 3 | 关键词、进场触发、现身触发 |
| 30 | `JZ030_moshilunzhe` | 末世论者 | 3 | 关键词×2、当任意卡死亡时 |
| 31 | `JZ031_pojianzhemijiaoxianren` | 破茧者秘教线人 | 1 | 当任意卡死亡时 |
| 32 | `JZ032_diankuangdexianzhi` | 癫狂的先知 | 2 | 持续、角色激活能力 |
| 33 | `JZ033_shirixingmo` | 蚀日星魔 | 1 | 进场触发 |
| 34 | `JZ034_zhujiyizipapaluote` | 主祭伊兹帕帕洛特 | 3 | 关键词、进场触发、当任意卡死亡时 |
| 35 | `JZ035_siweiyanmie` | 思维湮灭 | 1 | 事务卡打出结算 |
| 36 | `JZ036_xueji` | 血祭 | 1 | 事务卡打出结算 |
| 37 | `JZ037_zhongyan` | 终焉 | 1 | 事务卡打出结算 |
| 38 | `JZ038_yishidiaoxiang` | 仪式雕像 | 1 | 持续 |
| 39 | `JZ039_emociqing` | 恶魔刺青 | 2 | 持续、附属激活能力 |
| 40 | `JZ040_shiketougu` | 蚀刻头骨 | 1 | 附属激活能力 |
| 41 | `JZ041_shuaibaizhihuan` | 衰败之环 | 2 | 进场触发、当任意卡受到伤害时 |
| 42 | `JZ042_morizhongjianglin` | 末日钟降临 | 1 | 事务卡打出结算 |
| 43 | `JZ043_wuzhuangshimin` | 武装市民 | 2 | 关键词、进场触发 |
| 44 | `JZ044_luoshanjixunjing` | 洛杉矶巡警 | 3 | 关键词×2、进场触发 |
| 45 | `JZ045_jingyongzhishengji` | 警用直升机 | 3 | 关键词×2、进场触发 |
| 46 | `JZ046_biantongdiao` | 狴犴铜雕 | 1 | 附属激活能力 |
| 47 | `JZ047_leiniao` | 雷鸟 | 5 | 关键词×5 |
| 48 | `JZ048_jietoujiefei` | 街头劫匪 | 1 | 持续 |
| 49 | `JZ049_panshanxingshi` | 蹒跚行尸 | 2 | 关键词、进场触发 |
| 50 | `JZ050_muxueshishigui` | 墓穴食尸鬼 | 1 | 现身触发 |
| 51 | `JZ051_wendige` | 温迪戈 | 2 | 进场触发、角色激活能力 |
| 52 | `JZ052_daweiqiermaihamude` | 大维齐尔迈哈穆德 | 3 | 持续×2、关键词 |
| 53 | `JZ053_shiwushulamizi` | 尸舞舒拉密兹 | 2 | 进场触发、当任意卡离开墓地时 |
| 54 | `JZ054_atamasifengxianyishi` | 阿塔玛斯奉献仪式 | 1 | 事务卡打出结算 |
| 55 | `JZ055_chuanqiluomu` | 传奇落幕 | 1 | 事务卡打出结算 |
| 56 | `JZ056_wangzhezhiye` | 亡者之夜 | 3 | 进场触发、持续×2 |
| 57 | `JZ057_kulouwenshen` | 骷髅纹身 | 2 | 持续、附属激活能力 |
| 58 | `JZ058_emengcanxiang` | 噩梦残像 | 2 | 持续、现身触发 |
| 59 | `JZ059_hairenjibianti` | 骇人畸变体 | 1 | 当任意卡死亡时 |
| 60 | `JZ060_shikongsuzhu` | 失控宿主 | 1 | 当任意卡死亡时 |
| 61 | `JZ061_anyefangke` | 暗夜访客 | 1 | 当任意卡死亡时 |
| 62 | `JZ062_huanjingzhijian` | 幻境之茧 | 2 | 持续、进场触发 |
| 63 | `JZ063_shixiangshou` | 噬想兽 | 2 | 进场触发、持续 |
| 64 | `JZ064_youlingjing` | 幽灵鲸 | 3 | 持续、进场触发、当其他卡被封印时 |
| 65 | `JZ065_gelitehehansaier` | 葛丽特和汉塞尔 | 1 | 状态条件 |
| 66 | `JZ066_chenmiandehailatemiwosen` | 沉眠的海拉忒密沃森 | 4 | 关键词、静止/常驻规则×2、当任意卡进入墓地时 |
| 67 | `JZ067_shiyi` | 失忆 | 1 | 事务卡打出结算 |
| 68 | `JZ068_qianxingfujizhe` | 潜行伏击者 | 4 | 关键词×2、当任意卡被检视时、当任意卡被消灭时 |
| 69 | `JZ069_shikongderenchao` | 失控的人潮 | 3 | 关键词×2、进场触发 |
| 70 | `JZ070_fulangxisike` | 弗朗西斯科 | 2 | 持续、角色激活能力 |
| 71 | `JZ071_tuyumenzhenzhizi` | 土御门真知子 | 3 | 持续、进场触发×2 |
| 72 | `JZ072_daoheshenshetongzi` | 稻荷神社童子 | 5 | 关键词×2、持续×3 |
| 73 | `JZ073_daozushen` | 道祖神 | 4 | 附属激活能力、关键词、静止/常驻规则×2 |
| 74 | `JZ074_yiwaishigu` | 意外事故 | 1 | 事务卡打出结算 |
| 75 | `JZ075_qunzhongxiesidili` | 群众歇斯底里 | 1 | 持续 |
| 76 | `JZ076_datiangouwenshen` | 大天狗纹身 | 2 | 持续、附属激活能力 |
| 77 | `ZHJZ065_gelitehehansaier` | 葛丽特和汉塞尔 | 2 | 静止/常驻规则、回合开始 |

## `JZ001_furuiyadi` · 芙瑞雅·迪

`JZ001_furuiyadi.cs`　｜　角色 / 人类·法师 / 费用 5 / 防御 2 / 子卡名「相位专家」

### 1. `JZ001_1_EnemyTapPayFlicker`

**脚本口径中文**：当任意卡被横置时（未写 Forced ⇒ 非强制，排序窗可整体放弃） ⇒ 门禁：事件卡筛选「类别:角色;朝向:正面」，事件卡阵营：敌方；代价：可选支付 2；目标：角色｜限制：本方｜筛选：子类别:法师｜可含自身｜需选择；动作：闪烁目标（潜伏→立刻现身，净结果正面）。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ001_1_EnemyTapPayFlicker` | JZ001_1_EnemyTapPayFlicker |
| `Timing` | `EffectTiming.OnTapped` | 当任意卡被横置时 |
| `EventCardFilter` | `类别:角色;朝向:正面` | 类别:角色;朝向:正面 |
| `EventCardRelation` | `敌方` | 敌方 |
| `OptionalPayCost` | `2` | 2 |
| `Target` | `TargetSpec{Kind=TargetKind.Character, NeedsSelection=true, CanTargetSelf=true, Filter=子类别:法师, Restrictions=[TargetRestriction.Friendly]}` | 角色｜限制：本方｜筛选：子类别:法师｜可含自身｜需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.Flicker}]` | 闪烁目标（潜伏→立刻现身，净结果正面） |

**脚本内嵌 CardText（仅对照，不作依据）**：触发：每当一个敌方角色被横置时，你可以支付2，若你如此做，令目标本方法师角色闪烁。

## `JZ002_ximusijiaoshou` · 西姆斯教授

`JZ002_ximusijiaoshou.cs`　｜　角色 / 猫·法师 / 费用 3 / 防御 1 / 子卡名「相位专家」

### 1. `JZ002_1_EnterSearchSpaceSpellSealSelf`

**脚本口径中文**：进场触发（自身进场）（可选：可不发动） ⇒ 动作：从牌库检索「子类别:空间」→ 封印（附加：自身），检索范围 牌库。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ002_1_EnterSearchSpaceSpellSealSelf` | JZ002_1_EnterSearchSpaceSpellSealSelf |
| `Timing` | `EffectTiming.EnterTrigger` | 进场触发（自身进场） |
| `Forced` | `false` | 否 |
| `Duration` | `瞬时` | 瞬时 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.Search, Args=[子类别:空间, 封印, 自身, 牌库]}]` | 从牌库检索「子类别:空间」→ 封印（附加：自身），检索范围 牌库 |
| `RequireSourceVersionUnchanged` | `true` | 是 |

**脚本内嵌 CardText（仅对照，不作依据）**：进场触发：从你的牌库中寻找一张空间法术牌，将该牌封印在西姆斯教授上，然后洗牌。

**脚本内 FaqNote（仅对照）**：进场时从牌库找一张「空间」法术牌封印在自己身上并洗牌；没有合法牌则只洗牌。

## `JZ003_xuexiaoxinshi` · 雪鸮信使

`JZ003_xuexiaoxinshi.cs`　｜　角色 / 鸟·魔宠 / 费用 1 / 防御 1

### 1. 关键词「不能被结附」　`JZ003_K_CannotBeAttached`

- **来源**：`KeywordEffects.CannotBeAttached()`
- **语义**：不能被装备/附属结附

### 2. `JZ003_1_EnterPredict1`

**脚本口径中文**：进场触发（自身进场）（可选：可不发动） ⇒ 动作：预测 1。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ003_1_EnterPredict1` | JZ003_1_EnterPredict1 |
| `Timing` | `EffectTiming.EnterTrigger` | 进场触发（自身进场） |
| `Forced` | `false` | 否 |
| `Condition` | `EffectCondition{Predicate=Always}` | 恒真（Always，无前提） |
| `Duration` | `瞬时` | 瞬时 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.Predict, Args=[1]}]` | 预测 1 |

**脚本内嵌 CardText（仅对照，不作依据）**：进场触发：预测1。

**脚本内 FaqNote（仅对照）**：进场时检视牌库顶 1 张，任意数量置于牌库顶或牌库底。

### 3. `JZ003_2_EnemyNonHumanEntersPayFlicker`

**脚本口径中文**：进场触发（旁观他人进场）（可选：可不发动） ⇒ 门禁：事件卡筛选「类别:角色;!子类别:人类」，事件卡阵营：敌方，事件卡须与本卡同地区，只认跨地区移动；代价：可选支付 1；动作：闪烁目标（潜伏→立刻现身，净结果正面）〔要求来源版本未变〕。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ003_2_EnemyNonHumanEntersPayFlicker` | JZ003_2_EnemyNonHumanEntersPayFlicker |
| `Timing` | `EffectTiming.EnterTriggerOther` | 进场触发（旁观他人进场） |
| `Forced` | `false` | 否 |
| `Condition` | `EffectCondition{Predicate=Always}` | 恒真（Always，无前提） |
| `Duration` | `瞬时` | 瞬时 |
| `EventCardFilter` | `类别:角色;!子类别:人类` | 类别:角色;!子类别:人类 |
| `EventCardRelation` | `敌方` | 敌方 |
| `EventCardSameAreaAsSelf` | `true` | 是 |
| `ObserveCrossAreaMove` | `true` | 是 |
| `OptionalPayCost` | `1` | 1 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.Flicker, RequireSourceVersionUnchanged=true}]` | 闪烁目标（潜伏→立刻现身，净结果正面）〔要求来源版本未变〕 |

**脚本内嵌 CardText（仅对照，不作依据）**：触发：每当一个敌方非人类角色进入本地区时，你可以支付1，然后令雪鸮信使闪烁。

**脚本内 FaqNote（仅对照）**：敌方**非人类**角色进入本卡所在地区时，可支付 1 费令本卡闪烁（潜伏→立刻现身：照常触发潜伏/现身两个时机、附属被消灭、指示物与临时修正刷新，横置状态保留）。

## `JZ004_chuansongmen` · 传送门

`JZ004_chuansongmen.cs`　｜　附属 / 法器·空间 / 费用 1 / 防御 -1

**卡级声明**：`TargetRules` = 目标规则：选取 地区

### 1. `JZ004_1_MoveLocalFriendlyToAnotherArea`

**脚本口径中文**：行动：附属激活能力［激活条件：横置本角色］ ⇒ 声明：需选地区目标；地区目标排除本卡所在地区；目标：角色 或 暗藏者｜限制：本方、须在本地区｜需选择；动作：移动 目标 到 本次结算的目标地区。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ004_1_MoveLocalFriendlyToAnotherArea` | JZ004_1_MoveLocalFriendlyToAnotherArea |
| `Timing` | `EffectTiming.AttachmentActivated` | 附属激活能力 |
| `Forced` | `false` | 否 |
| `Condition` | `EffectCondition{Predicate=Always}` | 恒真（Always，无前提） |
| `ActivateWindow` | `行动` | 行动 |
| `ActivateCondition` | `横置本角色` | 横置本角色 |
| `Duration` | `瞬时` | 瞬时 |
| `Target` | `TargetSpec{Kind=TargetKind.Character, KindAlt=TargetKind.Covert, NeedsSelection=true, Restrictions=[TargetRestriction.Friendly, TargetRestriction.LocalZone]}` | 角色 或 暗藏者｜限制：本方、须在本地区｜需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.Move, Args=[目标]}]` | 移动 目标 到 本次结算的目标地区 |
| `NeedsAreaTarget` | `true` | 是 |
| `AreaTargetExcludesCardArea` | `true` | 是 |

**脚本内嵌 CardText（仅对照，不作依据）**：结附于目标地区 行动，横置：选择本地区的目标本方角色或本方暗藏者，将其移动到另一个地区。

**脚本内 FaqNote（仅对照）**：只能在行动阶段、自己的行动步骤、堆叠为空时发动；横置本附属为代价（不收费用）。只能选**本附属所在地区**的本方角色/暗藏者，且目标地区必须是**另一个**地区（不能原地移动）。

## `JZ005_shanshuo` · 闪烁

`JZ005_shanshuo.cs`　｜　事务 / 法术·空间 / 费用 2 / 防御 -1

**卡级声明**：`TargetRules` = 目标规则：选取 角色 / 本方

### 1. `JZ005_1_FlickerOwnCharacter`

**脚本口径中文**：事务卡打出结算 ⇒ 目标：角色｜限制：本方｜可含自身｜需选择；动作：闪烁目标（潜伏→立刻现身，净结果正面）。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ005_1_FlickerOwnCharacter` | JZ005_1_FlickerOwnCharacter |
| `Timing` | `EffectTiming.OnSorceryCast` | 事务卡打出结算 |
| `Condition` | `EffectCondition{Predicate=Always}` | 恒真（Always，无前提） |
| `Duration` | `瞬时` | 瞬时 |
| `Target` | `TargetSpec{Kind=TargetKind.Character, NeedsSelection=true, Restrictions=[TargetRestriction.Friendly], CanTargetSelf=true}` | 角色｜限制：本方｜可含自身｜需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.Flicker}]` | 闪烁目标（潜伏→立刻现身，净结果正面） |
| `PlayTiming` | `PlayTiming.Response` | 响应（快速时机） |

**脚本内嵌 CardText（仅对照，不作依据）**：快速行动：令目标本方角色闪烁。（将该角色翻面为暗藏者，然后将其现身至正面）

**脚本内 FaqNote（仅对照）**：净结果仍是正面角色，但期间该角色**真的经历过**暗藏者状态：自身「被潜伏」触发会成立、其上「结附于角色」的附属被消灭离场、指示物/伤害/临时授予在现身时被重置（横置保留）。

## `JZ006_shikonglangchao` · 时空浪潮

`JZ006_shikonglangchao.cs`　｜　事务 / 法术·空间 / 费用 5 / 防御 -1

### 1. `JZ006_1_BounceArea`

**脚本口径中文**：事务卡打出结算 ⇒ 声明：需选地区目标；目标：地区｜需选择；动作：地区牌回手并清除标志。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ006_1_BounceArea` | JZ006_1_BounceArea |
| `Timing` | `EffectTiming.OnSorceryCast` | 事务卡打出结算 |
| `Target` | `TargetSpec{Kind=TargetKind.Area, NeedsSelection=true}` | 地区｜需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.BounceAreaAndClearMarkers}]` | 地区牌回手并清除标志 |
| `NeedsAreaTarget` | `true` | 是 |

## `JZ007_zhoufagujuan` · 咒法古卷

`JZ007_zhoufagujuan.cs`　｜　附属 / 书籍 / 费用 2 / 防御 -1

**卡级声明**：`PlayChoice` = 是；`TargetRules` = 目标规则：选取 角色；目标规则：选取 秘社 / 本方

### 1. `JZ007_2_CollectAfterHostFlicker`

**脚本口径中文**：当任意卡进入墓地时（未写 Forced ⇒ 非强制，排序窗可整体放弃） ⇒ 声明：只有宿主闪烁时才进墓地；门禁：事件卡须为本卡自身；动作：结附于 本方秘社；然后 抓 2 张牌〔『然后』（依赖前一步成功）〕。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ007_2_CollectAfterHostFlicker` | JZ007_2_CollectAfterHostFlicker |
| `Timing` | `EffectTiming.OnEnterGraveyard` | 当任意卡进入墓地时 |
| `Scope` | `ZoneScope.Graveyard` | 墓地 |
| `Duration` | `瞬时` | 瞬时 |
| `EventCardMustBeSelf` | `true` | 是 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.Attach, Args=[本方秘社]}, EffectAction{Verb=ActionVerb.Draw, Args=[2], ThenDependent=true}]` | 结附于 本方秘社；抓 2 张牌〔『然后』（依赖前一步成功）〕 |
| `EnterGraveyardByHostFlickerOnly` | `true` | 是 |
| `RequireSourceVersionUnchanged` | `true` | 是 |

**脚本内嵌 CardText（仅对照，不作依据）**：触发：当咒法古卷因受此结附的角色闪烁而进入墓地时，将咒法古卷改为收藏，然后抓两张牌。

**脚本内 FaqNote（仅对照）**：2026-11-12 暂定口径：闪烁消灭古卷，进墓地后产生触发；收藏是从墓地结附于本方秘社。普通潜伏/普通消灭不触发；来源状态变化则失效；收藏未完成不执行然后抓牌。

### 2. `JZ007_3_ActivatePredict1`

**脚本口径中文**：行动：附属激活能力［激活条件：横置本角色］ ⇒ 代价：另付 1（`Cost` 字段）；动作：预测 1。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ007_3_ActivatePredict1` | JZ007_3_ActivatePredict1 |
| `Timing` | `EffectTiming.AttachmentActivated` | 附属激活能力 |
| `Forced` | `false` | 否 |
| `Condition` | `EffectCondition{Predicate=HostIsCouncil}` | 谓词 HostIsCouncil |
| `ActivateWindow` | `行动` | 行动 |
| `ActivateCondition` | `横置本角色` | 横置本角色 |
| `Duration` | `瞬时` | 瞬时 |
| `Cost` | `1` | 1 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.Predict, Args=[1]}]` | 预测 1 |

**脚本内嵌 CardText（仅对照，不作依据）**：行动1，横置：预测1。

**脚本内 FaqNote（仅对照）**：仅收藏状态（结附秘社）具有本行动；横置本附属并支付1均在入堆叠前完成。

## `JZ008_xingyunxinren` · 幸运新人

`JZ008_xingyunxinren.cs`　｜　角色 / 人类·猎手 / 费用 1 / 防御 1

### 1. 关键词「屏障」　`JZ008_1_Barrier`

- **来源**：`KeywordEffects.Barrier()`
- **语义**：屏障：对手须先处理该角色才能指定其背后的目标
- **脚本内嵌卡文（仅对照）**：屏障（该角色不能成为敌方卡牌或能力的目标。）

## `JZ009_zhihuiguanxieergaiyousun` · 指挥官谢尔盖，“游隼”

`JZ009_zhihuiguanxieergaiyousun.cs`　｜　角色 / 人类·猎手·特工 / 费用 6 / 防御 2 / 子卡名「“猛禽”战术小组」

### 1. 关键词「领袖」　`JZ009_1_Leader`

- **来源**：`KeywordEffects.Leader()`
- **语义**：争夺区至多 1 个正面领袖；超限由控制者立刻选一个牺牲（规则级，不入堆叠）

### 2. `JZ009_2_RecruitRaptor`

**脚本口径中文**：行动：角色激活能力 ⇒ 声明：费用可变：true；每回合至多 1 次；动作：从牌库检索「类别:角色;副名:“猛禽”战术小组;费用=$X」→ 进场。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ009_2_RecruitRaptor` | JZ009_2_RecruitRaptor |
| `Timing` | `EffectTiming.CharacterActivated` | 角色激活能力 |
| `ActivateWindow` | `行动` | 行动 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.Search, Args=[类别:角色;副名:“猛禽”战术小组;费用=$X, 进场]}]` | 从牌库检索「类别:角色;副名:“猛禽”战术小组;费用=$X」→ 进场 |
| `MaxUsesPerTurn` | `1` | 1 |
| `VariableManaCost` | `true` | 是 |
| `ValueExpr` | `代价数量` | 代价数量 |
| `AllowZeroValue` | `true` | 是 |
| `RequireSourceVersionUnchanged` | `true` | 是 |

**脚本内嵌 CardText（仅对照，不作依据）**：行动X：从你的牌库中寻找一张副名为“猛禽”战术小组，且印刷费用为X的角色牌，将其正面置于本地区，然后洗牌。该能力每回合只能发动一次。

## `JZ010_bolao` · “伯劳”

`JZ010_bolao.cs`　｜　角色 / 人类·猎手 / 费用 4 / 防御 2 / 子卡名「“猛禽”战术小组」

### 1. 关键词「创伤袭击」　`JZ010_1_TraumaStrike1`

- **来源**：`KeywordEffects.TraumaStrike(1)`
- **语义**：创伤袭击 N：进场时对目标造成 N 点创伤
- **参数**：1

### 2. `JZ010_2_MoveAndLatentAfterStrike`

**脚本口径中文**：当任意卡死亡时（未写 Forced ⇒ 非强制，排序窗可整体放弃） ⇒ 声明：需选地区目标；仅自身袭击造成致命时；门禁：事件卡筛选「类别:角色;朝向:正面」；目标：地区｜需选择；动作：移动 自身 到 〔要求来源版本未变〕。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ010_2_MoveAndLatentAfterStrike` | JZ010_2_MoveAndLatentAfterStrike |
| `Timing` | `EffectTiming.OnCardDied` | 当任意卡死亡时 |
| `Scope` | `ZoneScope.AreaZone` | 争夺区 |
| `EventCardFilter` | `类别:角色;朝向:正面` | 类别:角色;朝向:正面 |
| `Target` | `TargetSpec{Kind=TargetKind.Area, NeedsSelection=true}` | 地区｜需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.Move, Args=[自身, , 并潜伏], RequireSourceVersionUnchanged=true}]` | 移动 自身 到 〔要求来源版本未变〕 |
| `OwnLethalStrikeOnly` | `true` | 是 |
| `NeedsAreaTarget` | `true` | 是 |

**脚本内嵌 CardText（仅对照，不作依据）**：触发：若有角色因「伯劳」的袭击能力而死亡，你可以将「伯劳」移动到另一个地区并潜伏。

> **脚本注释自述的缺口**（作者在文件头写的，未逐条核）：
> - ②（因本卡袭击致死的角色 ⇒ 可移动到另一地区并潜伏）未写**，缺两件事：

## `JZ011_xingyuntujiao` · 幸运兔脚

`JZ011_xingyuntujiao.cs`　｜　附属 / 装备·护身符 / 费用 1 / 防御 -1

**卡级声明**：`TargetRules` = 目标规则：选取 角色 / 本方

### 1. `JZ011_1_SacrificeForBarrierAndPredict`

**脚本口径中文**：快速：附属激活能力［激活条件：牺牲本卡］ ⇒ 动作：获得「屏障」；然后 预测 1。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ011_1_SacrificeForBarrierAndPredict` | JZ011_1_SacrificeForBarrierAndPredict |
| `Timing` | `EffectTiming.AttachmentActivated` | 附属激活能力 |
| `Forced` | `false` | 否 |
| `Condition` | `EffectCondition{Predicate=Always}` | 恒真（Always，无前提） |
| `ActivateWindow` | `快速` | 快速 |
| `ActivateCondition` | `牺牲本卡` | 牺牲本卡 |
| `Duration` | `直到回合结束` | 直到回合结束 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.Gain, Args=[屏障, 1, 结附宿主]}, EffectAction{Verb=ActionVerb.Predict, Args=[1]}]` | 获得「屏障」；预测 1 |
| `LockAttachHostBeforeCost` | `true` | 是 |

**脚本内嵌 CardText（仅对照，不作依据）**：快速行动，牺牲幸运兔脚：受此结附的角色获得屏障直到本回合结束。预测1。

**脚本内 FaqNote（仅对照）**：牺牲本卡作为发动代价（不收费用），拥有优先权即可发动；受结附的角色获得屏障直到本回合结束，随后预测1。

## `JZ012_tiexinlvban` · 贴心旅伴

`JZ012_tiexinlvban.cs`　｜　角色 / 仙灵 / 费用 1 / 防御 1

### 1. `JZ012_1_LingTi`

**脚本口径中文**：持续：前提「常驻」；生效区：争夺区；授予 关键词「灵体」；持续内容原文「灵体」。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ012_1_LingTi` | JZ012_1_LingTi |
| `Timing` | `EffectTiming.Continuous` | 持续 |
| `Scope` | `ZoneScope.AreaZone` | 争夺区 |
| `Duration` | `常驻` | 常驻 |
| `ContinuousPrereq` | `常驻` | 常驻 |
| `ContinuousEffect` | `灵体` | 灵体 |
| `ContinuousGrants` | `[EffectGrant{Kind=Keyword, Value=灵体, Amount=1}]` | 关键词「灵体」 |

**脚本内嵌 CardText（仅对照，不作依据）**：灵体

### 2. `JZ012_2_PlaceBlackBladeOnOtherInLocal`

**脚本口径中文**：进场触发（自身进场）（可选：可不发动） ⇒ 门禁：只认跨地区移动；目标：角色｜需选择；动作：在「目标」上放置 1 个「［黑刀］」。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ012_2_PlaceBlackBladeOnOtherInLocal` | JZ012_2_PlaceBlackBladeOnOtherInLocal |
| `Timing` | `EffectTiming.EnterTrigger` | 进场触发（自身进场） |
| `Forced` | `false` | 否 |
| `Condition` | `EffectCondition{Predicate=Always}` | 恒真（Always，无前提） |
| `Duration` | `瞬时` | 瞬时 |
| `ObserveCrossAreaMove` | `true` | 是 |
| `Target` | `TargetSpec{Kind=TargetKind.Character, NeedsSelection=true, IsLocalZone=true, CanTargetSelf=false}` | 角色｜需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.PlaceCounter, Args=[［黑刀］, 1, 目标]}]` | 在「目标」上放置 1 个「［黑刀］」 |

**脚本内嵌 CardText（仅对照，不作依据）**：触发：当贴心旅伴进入一个地区时，在该地区的另一个目标角色上放置一个［黑刀］能力图标标志。

**脚本内 FaqNote（仅对照）**：目标必须与本卡**同地区**且不是本卡自己；本地区除本卡外没有角色时触发不收集（无合法目标）。

## `JZ013_mimengqiezei` · 迷梦窃贼

`JZ013_mimengqiezei.cs`　｜　角色 / 仙灵 / 费用 3 / 防御 1

### 1. `JZ013_1_DrawWhenEnemyWinsInvestigationHere`

**脚本口径中文**：赢得调查对抗时（可选：可不发动） ⇒ 动作：抓 1 张牌。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ013_1_DrawWhenEnemyWinsInvestigationHere` | JZ013_1_DrawWhenEnemyWinsInvestigationHere |
| `Timing` | `EffectTiming.OnInvestigationWon` | 赢得调查对抗时 |
| `Forced` | `false` | 否 |
| `Condition` | `EffectCondition{Predicate=WinnerIsEnemyInSameArea}` | 谓词 WinnerIsEnemyInSameArea |
| `Duration` | `瞬时` | 瞬时 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.Draw, Args=[1, 自己]}]` | 抓 1 张牌 |

**脚本内嵌 CardText（仅对照，不作依据）**：触发：当敌方玩家赢得本地区的调查对抗时，你抓一张牌。

**核对提示（启发式，仅供定位）**：
- 卡文写『敌方』但脚本既没有 `EventCardRelation="敌方"` 也没有敌方目标限制（启发式，可能误报）
- 卡文写『本地区』但脚本里没找到本地区约束（IsLocalZone / 目标 LocalZone / 参数『本地区』/ 事件卡同地区 都没有）

**脚本内 FaqNote（仅对照）**：对手在本卡所在地区赢下调查对抗时抓一张牌；本方赢、或对手在别的地区赢，都不触发。

## `JZ014_shengxiawangtingchuanlingguan` · 盛夏王廷传令官

`JZ014_shengxiawangtingchuanlingguan.cs`　｜　角色 / 仙灵 / 费用 2 / 防御 1

### 1. `JZ014_1_ShowAndPlaceFairy`

**脚本口径中文**：行动：角色激活能力［激活条件：横置本角色］ ⇒ 代价：另付 2（`Cost` 字段）；动作：把手牌「类别:角色;子类别:仙灵」置入 正面。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ014_1_ShowAndPlaceFairy` | JZ014_1_ShowAndPlaceFairy |
| `Timing` | `EffectTiming.CharacterActivated` | 角色激活能力 |
| `ActivateWindow` | `行动` | 行动 |
| `ActivateCondition` | `横置本角色` | 横置本角色 |
| `Cost` | `2` | 2 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.PlaceHandCardToArea, Args=[类别:角色;子类别:仙灵, 正面, 本地区, 展示, 黑刀,白刀]}]` | 把手牌「类别:角色;子类别:仙灵」置入 正面 |

**脚本内嵌 CardText（仅对照，不作依据）**：行动2，横置：从你的手牌中展示一张［黑刀］和［白刀］能力图标总和少于或等于盛夏王廷传令官的仙灵角色牌，然后将该角色牌放置于本地区。

## `JZ015_xianwangaobolong` · 仙王奥伯龙

`JZ015_xianwangaobolong.cs`　｜　角色 / 仙灵·异界 / 费用 8 / 防御 4 / 子卡名「仙灵之主」

### 1. 关键词「领袖」　`JZ015_K_Leader`

- **来源**：`KeywordEffects.Leader()`
- **语义**：争夺区至多 1 个正面领袖；超限由控制者立刻选一个牺牲（规则级，不入堆叠）

### 2. `JZ015_K_Spirit`

**脚本口径中文**：持续：前提「常驻」；生效区：争夺区；授予 关键词「灵体」；持续内容原文「灵体」。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ015_K_Spirit` | JZ015_K_Spirit |
| `Timing` | `EffectTiming.Continuous` | 持续 |
| `Scope` | `ZoneScope.AreaZone` | 争夺区 |
| `Duration` | `常驻` | 常驻 |
| `ContinuousPrereq` | `常驻` | 常驻 |
| `ContinuousEffect` | `灵体` | 灵体 |
| `ContinuousGrants` | `[EffectGrant{Kind=Keyword, Value=灵体, Amount=1}]` | 关键词「灵体」 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |

### 3. `JZ015_1_SummerCourtFairyDiscount`

**脚本口径中文**：持续：前提「本卡控制者的秘社为盛夏王廷」；生效区：争夺区；持续内容原文「正面打出仙灵牌的费用 -2」；声明：费用修正：减 2，筛选「子类别:仙灵」，作用于「打出」。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ015_1_SummerCourtFairyDiscount` | JZ015_1_SummerCourtFairyDiscount |
| `Timing` | `EffectTiming.Continuous` | 持续 |
| `Scope` | `ZoneScope.AreaZone` | 争夺区 |
| `Duration` | `常驻` | 常驻 |
| `ContinuousPrereq` | `本卡控制者的秘社为盛夏王廷` | 本卡控制者的秘社为盛夏王廷 |
| `ContinuousEffect` | `正面打出仙灵牌的费用 -2` | 正面打出仙灵牌的费用 -2 |
| `PrereqSpec` | `ContinuousPrereqSpec{Kind=PrereqKind.CouncilOrganization, Param=盛夏王廷}` | 前提：秘社组织满足指定名称（盛夏王廷） |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `ContinuousCostMod` | `ContinuousCostModSpec{Amount=2, Filter=子类别:仙灵, CostScope=打出, PerTurn=false}` | ContinuousCostModSpec(Amount=2，Filter=子类别:仙灵，CostScope=打出，PerTurn=false) |

**脚本内嵌 CardText（仅对照，不作依据）**：持续：若你的秘社为盛夏王廷，则你正面打出仙灵牌的费用减少2。

**脚本内 FaqNote（仅对照）**：秘社是**盛夏王廷**时，你正面打出的仙灵牌各少付 2 费（不限张数）；换秘社即失效。

### 4. `JZ015_2_WinterCourtFairyDeathDraw`

**脚本口径中文**：当任意卡死亡时（可选：可不发动） ⇒ 门禁：事件卡筛选「子类别:仙灵;类别:角色」，事件卡阵营：本方；动作：抓 1 张牌。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ015_2_WinterCourtFairyDeathDraw` | JZ015_2_WinterCourtFairyDeathDraw |
| `Timing` | `EffectTiming.OnCardDied` | 当任意卡死亡时 |
| `Forced` | `false` | 否 |
| `Condition` | `EffectCondition{Predicate=秘社组织, Param=凛冬王廷}` | 谓词 秘社组织（凛冬王廷） |
| `Duration` | `瞬时` | 瞬时 |
| `EventCardFilter` | `子类别:仙灵;类别:角色` | 子类别:仙灵;类别:角色 |
| `EventCardRelation` | `本方` | 本方 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.Draw, Args=[1, 自己]}]` | 抓 1 张牌 |

**脚本内嵌 CardText（仅对照，不作依据）**：触发：若你的秘社为凛冬王廷，则每当一个本方仙灵角色死亡时，抓一张牌。

**脚本内 FaqNote（仅对照）**：秘社是**凛冬王廷**时，本方仙灵角色每死亡一个，你抓一张牌。

## `JZ016_xianhoutaitanniya` · 仙后泰坦尼亚

`JZ016_xianhoutaitanniya.cs`　｜　角色 / 仙灵·异界 / 费用 7 / 防御 4 / 子卡名「仙灵之主」

### 1. `JZ016_2_OberonCondition`

**脚本口径中文**：持续：授予 关键词「屏障」。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ016_2_OberonCondition` | JZ016_2_OberonCondition |
| `Timing` | `EffectTiming.Continuous` | 持续 |
| `ContinuousGrants` | `[EffectGrant{Kind=Keyword, Value=屏障}]` | 关键词「屏障」 |
| `PrereqSpec` | `ContinuousPrereqSpec{Kind=PrereqKind.ControlsNamedCharacter, Param=仙王奥伯龙}` | 前提：操控指定卡名的角色（仙王奥伯龙） |
| `DeniedKeyword` | `领袖` | 领袖 |
| `KeywordDenialScope` | `自身` | 自身 |

**脚本内嵌 CardText（仅对照，不作依据）**：持续：若你操控仙王奥伯龙，则仙后泰坦尼亚失去领袖，获得屏障。

### 2. 关键词「领袖」　`JZ016_1_Leader`

- **来源**：`KeywordEffects.Leader()`
- **语义**：争夺区至多 1 个正面领袖；超限由控制者立刻选一个牺牲（规则级，不入堆叠）
- **脚本内嵌卡文（仅对照）**：领袖

### 3. `JZ016_2_Spirit`

**脚本口径中文**：持续：前提「常驻」；生效区：争夺区；授予 关键词「灵体」；持续内容原文「灵体」。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ016_2_Spirit` | JZ016_2_Spirit |
| `Timing` | `EffectTiming.Continuous` | 持续 |
| `Scope` | `ZoneScope.AreaZone` | 争夺区 |
| `Duration` | `常驻` | 常驻 |
| `ContinuousPrereq` | `常驻` | 常驻 |
| `ContinuousEffect` | `灵体` | 灵体 |
| `ContinuousGrants` | `[EffectGrant{Kind=Keyword, Value=灵体, Amount=1}]` | 关键词「灵体」 |

**脚本内嵌 CardText（仅对照，不作依据）**：灵体

**脚本内 FaqNote（仅对照）**：灵体＝战斗伤害防止（`DamageRules.IsSpirit` 判据）；没有 `KeywordEffects` 工厂，必须手写授予。

### 4. `JZ016_3_PrepareCreateFairyWarrior`

**脚本口径中文**：回合开始（准备步骤）（可选：可不发动） ⇒ 动作：生成 Token「TK006_xianlingdoushi」 ×1（落点 本地区）。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ016_3_PrepareCreateFairyWarrior` | JZ016_3_PrepareCreateFairyWarrior |
| `Timing` | `EffectTiming.OnTurnStarted` | 回合开始（准备步骤） |
| `Forced` | `false` | 否 |
| `Condition` | `EffectCondition{Predicate=Always}` | 恒真（Always，无前提） |
| `Duration` | `瞬时` | 瞬时 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.GenerateToken, Args=[TK006_xianlingdoushi, 1, 本地区]}]` | 生成 Token「TK006_xianlingdoushi」 ×1（落点 本地区） |

**脚本内嵌 CardText（仅对照，不作依据）**：准备步骤触发：在本地区生成一个仙灵斗士角色指示物。

**脚本内 FaqNote（仅对照）**：指示物模板＝`TK006_xianlingdoushi`（仙灵斗士，`Cards/Data/PlayerCards/TK/`）；生成到本卡所在地区。

## `JZ017_yuehuadujiaoshou` · 月华独角兽

`JZ017_yuehuadujiaoshou.cs`　｜　角色 / 独角兽 / 费用 4 / 防御 1

### 1. `JZ017_1_Untargetable`

**脚本口径中文**：持续：生效区：争夺区；授予 关键词「不能被指定为目标」。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ017_1_Untargetable` | JZ017_1_Untargetable |
| `Timing` | `EffectTiming.Continuous` | 持续 |
| `Scope` | `ZoneScope.AreaZone` | 争夺区 |
| `ContinuousGrants` | `[EffectGrant{Kind=Keyword, Value=不能被指定为目标, Amount=1}]` | 关键词「不能被指定为目标」 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |

**脚本内嵌 CardText（仅对照，不作依据）**：持续：不能被卡牌或能力指定为目标。

### 2. `JZ017_2_DeathDomainSluggish`

**脚本口径中文**：持续：生效区：争夺区；授予 关键词「迟缓」；声明：光环：本地区内所有敌我双方的角色，含源卡自身，领域 死亡。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ017_2_DeathDomainSluggish` | JZ017_2_DeathDomainSluggish |
| `Timing` | `EffectTiming.Continuous` | 持续 |
| `Scope` | `ZoneScope.AreaZone` | 争夺区 |
| `ContinuousGrants` | `[EffectGrant{Kind=Keyword, Value=迟缓, Amount=1}]` | 关键词「迟缓」 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `IsAura` | `true` | 是 |
| `AuraRelation` | `双方` | 双方 |
| `AuraIncludesSelf` | `true` | 是 |
| `AuraFilterDomain` | `MagicDomain.Death` | 死亡 |
| `AuraLocalZoneOnly` | `true` | 是 |

**脚本内嵌 CardText（仅对照，不作依据）**：持续：所有本地区的【死】角色获得迟缓。

## `JZ018_dongjiangjun` · 冬将军

`JZ018_dongjiangjun.cs`　｜　角色 / 化身 / 费用 3 / 防御 -1 / 子卡名「寒冰的化身」

### 1. `JZ018_4_CouncilLegality`

**脚本口径中文**：持续，声明：自检：控制者的秘社不是「凛冬王廷」时牺牲本卡。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ018_4_CouncilLegality` | JZ018_4_CouncilLegality |
| `Timing` | `EffectTiming.Continuous` | 持续 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `Actions` | `[]` | （空） |
| `SacrificeUnlessCouncilName` | `凛冬王廷` | 凛冬王廷 |

**脚本内嵌 CardText（仅对照，不作依据）**：持续：若你的秘社不是凛冬王廷，牺牲冬将军。

**核对提示（启发式，仅供定位）**：
- 卡文有『若…』但脚本既无 `Condition` 也无 `RequirePredicate` —— 前提可能没落地

### 2. 关键词「屏障」　`JZ018_A_Barrier`

- **来源**：`KeywordEffects.Barrier()`
- **语义**：屏障：对手须先处理该角色才能指定其背后的目标

### 3. 关键词「机动」　`JZ018_B_Maneuver`

- **来源**：`KeywordEffects.Maneuver()`
- **语义**：机动：可自行移动到相邻地区

### 4. `JZ018_5a_DefenseEqualsFairyCount`

**脚本口径中文**：静止/常驻：静止约束 防御力＝动态表达式（替换基准）（计数:区域:争夺区:角色:自己:仙灵）。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ018_5a_DefenseEqualsFairyCount` | JZ018_5a_DefenseEqualsFairyCount |
| `Timing` | `EffectTiming.Static` | 静止/常驻规则 |
| `Duration` | `瞬时` | 瞬时 |
| `StaticEffects` | `[StaticEffect{Kind=StaticKind.DefenseSetByDynamic, Param=计数:区域:争夺区:角色:自己:仙灵}]` | 防御力＝动态表达式（替换基准）（计数:区域:争夺区:角色:自己:仙灵） |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |

**脚本内嵌 CardText（仅对照，不作依据）**：持续：冬将军的防御力等于本方仙灵角色数量。

**脚本内 FaqNote（仅对照）**：本方没有仙灵角色时防御力就是 0（不是"无防御"）；仙灵进出场/被授予或失去【仙灵】时实时重算。

### 5. `JZ018_5b_BladeAndStarPerFairy`

**脚本口径中文**：持续：前提「本方每操控一个仙灵角色获得一个黑刀一个黑星」；授予 图标「黑刀」、属性「战斗」 +1、图标「黑星」、属性「势力」 +1；持续内容原文「本方每操控一个仙灵角色，冬将军就获得［黑刀］［黑星］」。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ018_5b_BladeAndStarPerFairy` | JZ018_5b_BladeAndStarPerFairy |
| `Timing` | `EffectTiming.Continuous` | 持续 |
| `Duration` | `常驻` | 常驻 |
| `ContinuousPrereq` | `本方每操控一个仙灵角色获得一个黑刀一个黑星` | 本方每操控一个仙灵角色获得一个黑刀一个黑星 |
| `ContinuousEffect` | `本方每操控一个仙灵角色，冬将军就获得［黑刀］［黑星］` | 本方每操控一个仙灵角色，冬将军就获得［黑刀］［黑星］ |
| `ContinuousGrants` | `[EffectGrant{Kind=Icon, Value=黑刀, Amount=1}, EffectGrant{Kind=Attribute, Value=战斗, Amount=1}, EffectGrant{Kind=Icon, Value=黑星, Amount=1}, EffectGrant{Kind=Attri …` | 图标「黑刀」；属性「战斗」 +1；图标「黑星」；属性「势力」 +1 |
| `PrereqSpec` | `ContinuousPrereqSpec{ScaleExpr=计数:区域:争夺区:角色:自己:仙灵}` | 前提： |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |

**脚本内嵌 CardText（仅对照，不作依据）**：你每操控一个仙灵角色，冬将军就获得［黑刀］［黑星］。

**脚本内 FaqNote（仅对照）**：黑刀数＝黑星数＝本方争夺区的仙灵角色数；仙灵进场/离场/类别变化时实时重算（缩放由 N 施加）。

## `JZ019_akadiyazhiqiao` · 阿卡迪亚之桥

`JZ019_akadiyazhiqiao.cs`　｜　事务 / 仙灵·法术 / 费用 1 / 防御 -1

### 1. `JZ019_1_MoveFriendlyThenBlackBlade`

**脚本口径中文**：事务卡打出结算（强制） ⇒ 声明：需选地区目标；目标：角色｜限制：本方｜需选择；动作：移动 目标 到 本次结算的目标地区；然后 获得「黑刀」〔『然后』（依赖前一步成功）；仅当 目标具有类别=仙灵〕。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ019_1_MoveFriendlyThenBlackBlade` | JZ019_1_MoveFriendlyThenBlackBlade |
| `Timing` | `EffectTiming.OnSorceryCast` | 事务卡打出结算 |
| `Forced` | `true` | 是 |
| `Condition` | `EffectCondition{Predicate=Always}` | 恒真（Always，无前提） |
| `Duration` | `直到回合结束` | 直到回合结束 |
| `Target` | `TargetSpec{Kind=TargetKind.Character, NeedsSelection=true, Restrictions=[TargetRestriction.Friendly]}` | 角色｜限制：本方｜需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.Move, Args=[目标]}, EffectAction{Verb=ActionVerb.Gain, Args=[黑刀, 1, 目标], RequirePredicate=目标具有类别, RequireParam=仙灵, ThenDependent=tru …` | 移动 目标 到 本次结算的目标地区；获得「黑刀」〔『然后』（依赖前一步成功）；仅当 目标具有类别=仙灵〕 |
| `NeedsAreaTarget` | `true` | 是 |

**脚本内嵌 CardText（仅对照，不作依据）**：行动：将目标本方角色移动到目标地区，然后若该角色是仙灵，则其获得［黑刀］直到回合结束。

**脚本内 FaqNote（仅对照）**：把本方一个角色移到**选定地区**（可以是它当前所在地区）；若它**当前类别**含『仙灵』，再获得［黑刀］直到回合结束。

## `JZ020_qiurizhige` · 秋日之歌

`JZ020_qiurizhige.cs`　｜　事务 / 仙灵·仪式 / 费用 3 / 防御 -1

**卡级声明**：`TargetRules` = 目标规则：选取 地区；`ExtraCost` = 额外费用：牺牲多张作为额外费用

### 1. `JZ020_1_SacrificeSearchAndTransform`

**脚本口径中文**：事务卡打出结算 ⇒ 目标：地区；动作：从牌库检索「类别:角色;子类别:仙灵;费用<=$X」→ 进场；然后 本方秘社 转化为另一面〔仅当 本方秘社名称=盛夏王廷〕。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ020_1_SacrificeSearchAndTransform` | JZ020_1_SacrificeSearchAndTransform |
| `Timing` | `EffectTiming.OnSorceryCast` | 事务卡打出结算 |
| `Target` | `TargetSpec{Kind=TargetKind.Area}` | 地区 |
| `Actions` | `[EffectAction{Verb=ActionVerb.Search, Args=[类别:角色;子类别:仙灵;费用<=$X, 进场]}, EffectAction{Verb=ActionVerb.TransformCard, Args=[本方秘社], RequirePredicate=本方秘社名称, Require …` | 从牌库检索「类别:角色;子类别:仙灵;费用<=$X」→ 进场；本方秘社 转化为另一面〔仅当 本方秘社名称=盛夏王廷〕 |
| `ValueExpr` | `牺牲额外费用数量` | 牺牲额外费用数量 |
| `AllowZeroValue` | `true` | 是 |

**脚本内嵌 CardText（仅对照，不作依据）**：行动：从你的牌库中寻找一张印刷费用小于或等于X的仙灵角色牌，将其置于目标地区，然后将你的牌组洗牌。若你的秘社为盛夏王廷，则将其转变为凛冬王廷。

**核对提示（启发式，仅供定位）**：
- 卡文有『然后』但动作链里没有一个 `ThenDependent=true`（纯顺序的『然后』也会命中；只有『前一步没做成则后面不该做』才算缺口）

## `JZ021_xianzizhiyiciqing` · 仙子之翼刺青

`JZ021_xianzizhiyiciqing.cs`　｜　附属 / 纹身 / 费用 1 / 防御 -1

**卡级声明**：`TargetRules` = 目标规则：选取 角色 / 本方 / 人类

### 1. `JZ021_1_GrantFairySubCategory`

**脚本口径中文**：持续：前提「常驻」；生效区：结附宿主；授予 子类别「仙灵」；持续内容原文「受此结附的角色额外具有仙灵类别」。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ021_1_GrantFairySubCategory` | JZ021_1_GrantFairySubCategory |
| `Timing` | `EffectTiming.Continuous` | 持续 |
| `Scope` | `ZoneScope.AttachTarget` | 结附宿主 |
| `Duration` | `常驻` | 常驻 |
| `ContinuousPrereq` | `常驻` | 常驻 |
| `ContinuousEffect` | `受此结附的角色额外具有仙灵类别` | 受此结附的角色额外具有仙灵类别 |
| `ContinuousGrants` | `[EffectGrant{Kind=SubCategory, Value=仙灵, Amount=1}]` | 子类别「仙灵」 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `GrantToHost` | `true` | 是 |

**脚本内嵌 CardText（仅对照，不作依据）**：持续：受此结附的角色额外具有仙灵类别。

**脚本内 FaqNote（仅对照）**：「仙灵」是**类别**（SubCategory），不是关键词；授予后该角色会被一切「本方仙灵角色」类效果认到（如 JZ015/JZ018 的计数）。

### 2. `JZ021_2_BarrierIfFirstPlayer`

**脚本口径中文**：持续：生效区：结附宿主；授予 关键词「屏障」；持续内容原文「若你具有【先手标志】，该角色获得屏障」。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ021_2_BarrierIfFirstPlayer` | JZ021_2_BarrierIfFirstPlayer |
| `Timing` | `EffectTiming.Continuous` | 持续 |
| `Scope` | `ZoneScope.AttachTarget` | 结附宿主 |
| `Duration` | `常驻` | 常驻 |
| `ContinuousEffect` | `若你具有【先手标志】，该角色获得屏障` | 若你具有【先手标志】，该角色获得屏障 |
| `ContinuousGrants` | `[EffectGrant{Kind=Keyword, Value=屏障, Amount=1}]` | 关键词「屏障」 |
| `PrereqSpec` | `ContinuousPrereqSpec{Kind=PrereqKind.FirstPlayerMark}` | 前提：先手玩家标志数量满足条件 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `GrantToHost` | `true` | 是 |

**脚本内嵌 CardText（仅对照，不作依据）**：持续：若你具有【先手标志】，该角色获得屏障。

**脚本内 FaqNote（仅对照）**：只对**当时具有先手标志**的那一方生效；先手标志整局固定（开局写入、不参与恢复）。

### 3. `JZ021_3_SacrificeFairyPlaceBlackBlade`

**脚本口径中文**：行动：附属激活能力［激活条件：横置本角色］ ⇒ 代价：牺牲一个子类别为「仙灵」、可选自身、只能正面角色，另付 0（`Cost` 字段）；目标：角色｜可含自身｜需选择；动作：在「目标」上放置 1 个「JZ012_tiexinlvban_Effects.BlackBladeMarker」。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ021_3_SacrificeFairyPlaceBlackBlade` | JZ021_3_SacrificeFairyPlaceBlackBlade |
| `Timing` | `EffectTiming.AttachmentActivated` | 附属激活能力 |
| `Forced` | `false` | 否 |
| `Condition` | `EffectCondition{Predicate=Always}` | 恒真（Always，无前提） |
| `ActivateWindow` | `行动` | 行动 |
| `ActivateCondition` | `横置本角色` | 横置本角色 |
| `Duration` | `瞬时` | 瞬时 |
| `SacrificeCost` | `SacrificeCostSpec{SubCategories=[仙灵], ExcludeSource=false, AllowCovert=false}` | 牺牲一个子类别为「仙灵」、可选自身、只能正面角色 |
| `Cost` | `0` | 0 |
| `Target` | `TargetSpec{Kind=TargetKind.Character, NeedsSelection=true, CanTargetSelf=true}` | 角色｜可含自身｜需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.PlaceCounter, Args=[JZ012_tiexinlvban_Effects.BlackBladeMarker, 1, 目标]}]` | 在「目标」上放置 1 个「JZ012_tiexinlvban_Effects.BlackBladeMarker」 |

**脚本内嵌 CardText（仅对照，不作依据）**：行动，横置，牺牲一个仙灵角色：在目标角色上放置一个［黑刀］能力图标标志。

**脚本内 FaqNote（仅对照）**：牺牲仙灵角色是**代价**（入堆叠前付清）；放的是**本附属自己的黑刀标志**口径（与 JZ012 同一常量），落在玩家选的目标角色上。

## `JZ022_anyeyoulvezhe` · 暗夜游掠者

`JZ022_anyeyoulvezhe.cs`　｜　角色 / 吸血鬼 / 费用 2 / 防御 1

### 1. `JZ022_1_PlaceMarkerIfEnemyHandLow`

**脚本口径中文**：进场触发（自身进场）（可选：可不发动） ⇒ 动作：放置 1 个「势力标志」。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ022_1_PlaceMarkerIfEnemyHandLow` | JZ022_1_PlaceMarkerIfEnemyHandLow |
| `Timing` | `EffectTiming.EnterTrigger` | 进场触发（自身进场） |
| `Forced` | `false` | 否 |
| `Condition` | `EffectCondition{Predicate=OpponentHandLe3}` | 谓词 OpponentHandLe3 |
| `Duration` | `瞬时` | 瞬时 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.PlaceToken, Args=[势力标志, 1]}]` | 放置 1 个「势力标志」 |

**脚本内嵌 CardText（仅对照，不作依据）**：进场触发：若有敌方玩家的手牌数量少于或等于三张，则在本地区上放置一个本方势力标志。

**核对提示（启发式，仅供定位）**：
- 卡文写『敌方』但脚本既没有 `EventCardRelation="敌方"` 也没有敌方目标限制（启发式，可能误报）

**脚本内 FaqNote（仅对照）**：条件按**结算时**对手手牌数判定（不是进场那一刻的快照）；不满足则整条效果不结算、不入堆叠。

## `JZ023_xueyanzhaojiren` · 血宴召集人

`JZ023_xueyanzhaojiren.cs`　｜　角色 / 吸血鬼 / 费用 4 / 防御 2

### 1. `JZ023_1_VampireUncover`

**脚本口径中文**：现身触发（旁观他人翻正面）（未写 Forced ⇒ 非强制，排序窗可整体放弃） ⇒ 门禁：事件卡筛选「类别:角色;子类别:吸血鬼」，事件卡阵营：本方，事件卡须与本卡同地区，事件卡不得为本卡；代价：可选支付 1；目标：玩家｜需选择；动作：在「触发卡」上放置 1 个「黑刀」；然后 由目标玩家弃 1 张（自选）〔『然后』（依赖前一步成功）〕。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ023_1_VampireUncover` | JZ023_1_VampireUncover |
| `Timing` | `EffectTiming.UncoverTriggerOther` | 现身触发（旁观他人翻正面） |
| `Scope` | `ZoneScope.AreaZone` | 争夺区 |
| `EventCardFilter` | `类别:角色;子类别:吸血鬼` | 类别:角色;子类别:吸血鬼 |
| `EventCardRelation` | `本方` | 本方 |
| `EventCardSameAreaAsSelf` | `true` | 是 |
| `EventCardExcludeSelf` | `true` | 是 |
| `OptionalPayCost` | `1` | 1 |
| `Target` | `TargetSpec{Kind=TargetKind.Player, NeedsSelection=true}` | 玩家｜需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.PlaceCounter, Args=[黑刀, 1, 触发卡]}, EffectAction{Verb=ActionVerb.Discard, Args=[1, 目标玩家], ThenDependent=true}]` | 在「触发卡」上放置 1 个「黑刀」；由目标玩家弃 1 张（自选）〔『然后』（依赖前一步成功）〕 |
| `TargetIsEventCard` | `true` | 是 |

**脚本内嵌 CardText（仅对照，不作依据）**：触发：当另一个本方吸血鬼角色在本地区现身时，你可以支付1，然后在该角色上放置一个［黑刀］能力图标标志，然后目标玩家弃一张手牌。

## `JZ024_kadinazhuijiren` · 卡迪纳追迹人

`JZ024_kadinazhuijiren.cs`　｜　角色 / 吸血鬼·罪犯 / 费用 4 / 防御 1

### 1. `JZ024_1_UncoverForceSacrificeIfFewHands`

**脚本口径中文**：现身触发（自身翻正面）（可选：可不发动） ⇒ 动作：由对手自选牺牲 1 个「角色」，范围 本地区。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ024_1_UncoverForceSacrificeIfFewHands` | JZ024_1_UncoverForceSacrificeIfFewHands |
| `Timing` | `EffectTiming.UncoverTrigger` | 现身触发（自身翻正面） |
| `Forced` | `false` | 否 |
| `Condition` | `EffectCondition{Predicate=OpponentHandLe3}` | 谓词 OpponentHandLe3 |
| `Duration` | `瞬时` | 瞬时 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.SacrificeChoice, Args=[角色, 对手, 本地区]}]` | 由对手自选牺牲 1 个「角色」，范围 本地区 |

**脚本内嵌 CardText（仅对照，不作依据）**：现身触发：若有敌方玩家的手牌数量少于或等于三张，则该玩家牺牲一个本地区的角色。

**脚本内 FaqNote（仅对照）**：现身时若对手（本卡控制者的对手）手牌 ≤3 张，该对手自己选一个其在本地区的角色牺牲；手牌 ≥4 张则本触发什么都不做。

## `JZ025_kadinalieshazhe` · 卡迪纳猎杀者

`JZ025_kadinalieshazhe.cs`　｜　角色 / 吸血鬼 / 费用 3 / 防御 1

### 1. `JZ025_1_RandomSeal`

**脚本口径中文**：进场触发（自身进场）（未写 Forced ⇒ 非强制，排序窗可整体放弃） ⇒ 目标：玩家｜需选择；动作：随机处置目标玩家的手牌 → 封印自身。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ025_1_RandomSeal` | JZ025_1_RandomSeal |
| `Timing` | `EffectTiming.EnterTrigger` | 进场触发（自身进场） |
| `Target` | `TargetSpec{Kind=TargetKind.Player, NeedsSelection=true}` | 玩家｜需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.RandomHandDisposition, Args=[目标玩家, 封印自身]}]` | 随机处置目标玩家的手牌 → 封印自身 |

## `JZ026_xiuzhongduwu` · 袖中毒物

`JZ026_xiuzhongduwu.cs`　｜　角色 / 蛇·魔宠 / 费用 1 / 防御 1

### 1. `JZ026_3_Inspected`

**脚本口径中文**：当任意卡被检视时（未写 Forced ⇒ 非强制，排序窗可整体放弃） ⇒ 门禁：事件卡须为本卡自身，触发时本卡朝向：正面/暗藏者皆可；动作：随机消灭费用最低者。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ026_3_Inspected` | JZ026_3_Inspected |
| `Timing` | `EffectTiming.OnInspected` | 当任意卡被检视时 |
| `Condition` | `EffectCondition{Predicate=AssetLoyaltyAtLeast, Param=颜色:蓝,2}` | 谓词 AssetLoyaltyAtLeast（颜色:蓝,2） |
| `EventCardMustBeSelf` | `true` | 是 |
| `EventFaceDownOnly` | `true` | 是 |
| `EventCausedByEnemy` | `true` | 是 |
| `TriggerCovertMode` | `CovertTriggerMode.Either` | 正面/暗藏者皆可 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.RandomDestroyLowestCost}]` | 随机消灭费用最低者 |

### 2. `JZ026_3_Destroyed`

**脚本口径中文**：当任意卡被消灭时（未写 Forced ⇒ 非强制，排序窗可整体放弃） ⇒ 门禁：事件卡须为本卡自身，触发时本卡朝向：正面/暗藏者皆可；动作：随机消灭费用最低者。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ026_3_Destroyed` | JZ026_3_Destroyed |
| `Timing` | `EffectTiming.OnDestroyed` | 当任意卡被消灭时 |
| `Condition` | `EffectCondition{Predicate=AssetLoyaltyAtLeast, Param=颜色:蓝,2}` | 谓词 AssetLoyaltyAtLeast（颜色:蓝,2） |
| `EventCardMustBeSelf` | `true` | 是 |
| `EventFaceDownOnly` | `true` | 是 |
| `EventCausedByEnemy` | `true` | 是 |
| `TriggerCovertMode` | `CovertTriggerMode.Either` | 正面/暗藏者皆可 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.RandomDestroyLowestCost}]` | 随机消灭费用最低者 |

### 3. 关键词「隐匿」　`JZ026_1_Stealth`

- **来源**：`KeywordEffects.Stealth()`
- **语义**：隐匿：封住『从手牌付费正面打出到争夺区』，仍可秘密派遣
- **脚本内嵌卡文（仅对照）**：隐匿

### 4. 关键词「不能被结附」　`JZ026_2_CannotBeAttached`

- **来源**：`KeywordEffects.CannotBeAttached()`
- **语义**：不能被装备/附属结附
- **脚本内嵌卡文（仅对照）**：不能被装备结附

## `JZ027_hadashaaifuluode` · 哈达莎·爱弗罗德

`JZ027_hadashaaifuluode.cs`　｜　角色 / 吸血鬼·法师 / 费用 6 / 防御 3 / 子卡名「猩红凝视」

### 1. `JZ027_1_ControlHumanUntilLeave`

**脚本口径中文**：现身触发（自身翻正面）（未写 Forced ⇒ 非强制，排序窗可整体放弃） ⇒ 目标：角色｜限制：须在本地区、当前子类别含「人类」｜参数：人类｜可含自身；动作：获得目标的控制权（直到来源离场）〔要求来源版本未变〕。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ027_1_ControlHumanUntilLeave` | JZ027_1_ControlHumanUntilLeave |
| `Timing` | `EffectTiming.UncoverTrigger` | 现身触发（自身翻正面） |
| `Scope` | `ZoneScope.AreaZone` | 争夺区 |
| `Target` | `TargetSpec{Kind=TargetKind.Character, CanTargetSelf=true, Param=人类, Restrictions=[TargetRestriction.LocalZone, TargetRestriction.CurrentSubCategory]}` | 角色｜限制：须在本地区、当前子类别含「人类」｜参数：人类｜可含自身 |
| `Actions` | `[EffectAction{Verb=ActionVerb.GainControl, RequireSourceVersionUnchanged=true, Args=[目标, 直到来源离场, , 奴仆]}]` | 获得目标的控制权（直到来源离场）〔要求来源版本未变〕 |

**脚本内嵌 CardText（仅对照，不作依据）**：现身触发：你获得本地区的目标人类角色的操控权，该角色额外获得奴仆类别。该能力持续到哈达莎·爱弗罗德离场为止。

## `JZ028_huowateaifuluode` · 霍瓦特·爱弗罗德

`JZ028_huowateaifuluode.cs`　｜　角色 / 吸血鬼·罪犯 / 费用 6 / 防御 3 / 子卡名「血宴主人」

### 1. `JZ028_2_EnemyDiscardSearchTop`

**脚本口径中文**：当任意卡被弃置时（未写 Forced ⇒ 非强制，排序窗可整体放弃） ⇒ 动作：从牌库检索「类别:角色;子类别:吸血鬼」→ 暗藏进场（附加：展示），检索范围 牌库顶:4。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ028_2_EnemyDiscardSearchTop` | JZ028_2_EnemyDiscardSearchTop |
| `Timing` | `EffectTiming.OnDiscard` | 当任意卡被弃置时 |
| `Condition` | `EffectCondition{Predicate=DiscardByEnemy}` | 谓词 DiscardByEnemy |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.Search, Args=[类别:角色;子类别:吸血鬼, 暗藏进场, 展示, 牌库顶:4]}]` | 从牌库检索「类别:角色;子类别:吸血鬼」→ 暗藏进场（附加：展示），检索范围 牌库顶:4 |

**脚本内嵌 CardText（仅对照，不作依据）**：触发：每当敌方玩家弃牌时，自你牌库顶的四张牌中寻找一张吸血鬼角色牌，将该牌展示后以暗藏者状态置于本地区，然后将其余的牌洗回牌库。

**核对提示（启发式，仅供定位）**：
- 卡文写『敌方』但脚本既没有 `EventCardRelation="敌方"` 也没有敌方目标限制（启发式，可能误报）

### 2. 关键词「领袖」　`JZ028_1_Leader`

- **来源**：`KeywordEffects.Leader()`
- **语义**：争夺区至多 1 个正面领袖；超限由控制者立刻选一个牺牲（规则级，不入堆叠）
- **脚本内嵌卡文（仅对照）**：领袖

### 3. 关键词「袭击」　`JZ028_2_Strike2`

- **来源**：`KeywordEffects.Strike(2)`
- **语义**：袭击 N：进场时对目标造成 N 点伤害
- **参数**：2

## `JZ029_ruichijinghuan` · 锐齿颈环

`JZ029_ruichijinghuan.cs`　｜　附属 / 法器 / 费用 2 / 防御 -1

**卡级声明**：`TargetRules` = 目标规则：选取 秘社 / 本方

### 1. 关键词「非资产」　`JZ029_1_NonAsset`

- **来源**：`KeywordEffects.NonAsset()`
- **语义**：非资产：不占资产区、不提供资产
- **脚本内嵌卡文（仅对照）**：非资产

### 2. `JZ029_2_EnterTargetPlayerDiscard`

**脚本口径中文**：进场触发（自身进场）（可选：可不发动） ⇒ 目标：玩家｜需选择；动作：由目标玩家弃 1 张（自选）。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ029_2_EnterTargetPlayerDiscard` | JZ029_2_EnterTargetPlayerDiscard |
| `Timing` | `EffectTiming.EnterTrigger` | 进场触发（自身进场） |
| `Forced` | `false` | 否 |
| `Scope` | `ZoneScope.AttachTarget` | 结附宿主 |
| `Duration` | `瞬时` | 瞬时 |
| `Target` | `TargetSpec{Kind=TargetKind.Player, NeedsSelection=true}` | 玩家｜需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.Discard, Args=[1, 目标玩家, 自选]}]` | 由目标玩家弃 1 张（自选） |

**脚本内嵌 CardText（仅对照，不作依据）**：进场触发：目标玩家弃一张手牌。

**脚本内 FaqNote（仅对照）**：结附落地时指定一位玩家（任意，含自己），该玩家自己选一张手牌弃掉。

### 3. `JZ029_3_UncoverAllyVampireReturnSelfToHand`

**脚本口径中文**：现身触发（旁观他人翻正面）（可选：可不发动） ⇒ 门禁：事件卡筛选「子类别:吸血鬼;类别:角色」，事件卡阵营：本方；动作：自身 → 手牌〔要求来源版本未变〕。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ029_3_UncoverAllyVampireReturnSelfToHand` | JZ029_3_UncoverAllyVampireReturnSelfToHand |
| `Timing` | `EffectTiming.UncoverTriggerOther` | 现身触发（旁观他人翻正面） |
| `Forced` | `false` | 否 |
| `Scope` | `ZoneScope.AttachTarget` | 结附宿主 |
| `Duration` | `瞬时` | 瞬时 |
| `EventCardFilter` | `子类别:吸血鬼;类别:角色` | 子类别:吸血鬼;类别:角色 |
| `EventCardRelation` | `本方` | 本方 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.MoveToZone, RequireSourceVersionUnchanged=true, Args=[自身, 手牌]}]` | 自身 → 手牌〔要求来源版本未变〕 |

**脚本内嵌 CardText（仅对照，不作依据）**：触发：当一个本方吸血鬼角色现身时，你可以将锐齿颈环移回其拥有者手中。

**脚本内 FaqNote（仅对照）**：只认本方吸血鬼角色的现身；回到**拥有者**手里（被夺控过也回原主）。

## `JZ030_moshilunzhe` · 末世论者

`JZ030_moshilunzhe.cs`　｜　角色 / 人类·流浪者 / 费用 1 / 防御 1

### 1. 关键词「公开」

- **来源**：`KeywordEffects.Public()`
- **语义**：公开：手牌区持续，不能用于秘密派遣（只能正面打出）

### 2. 关键词「标志」

- **来源**：`KeywordEffects.Marker(时间标志, 1)`
- **语义**：标志：进场时在自身放置 N 个指定标志
- **参数**：时间标志，1

### 3. `JZ030_1_DeathPredictByTimeMarkers`

**脚本口径中文**：当任意卡死亡时（可选：可不发动） ⇒ 门禁：事件卡须为本卡自身；动作：预测 X（X＝本卡上的「时间标志」数量）。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ030_1_DeathPredictByTimeMarkers` | JZ030_1_DeathPredictByTimeMarkers |
| `Timing` | `EffectTiming.OnCardDied` | 当任意卡死亡时 |
| `Forced` | `false` | 否 |
| `Condition` | `EffectCondition{Predicate=Always}` | 恒真（Always，无前提） |
| `Duration` | `瞬时` | 瞬时 |
| `EventCardMustBeSelf` | `true` | 是 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.Predict, Args=[卡上标志:时间标志]}]` | 预测 X（X＝本卡上的「时间标志」数量） |

**脚本内嵌 CardText（仅对照，不作依据）**：死亡触发：预测X，X 等于末世论者上的时间标志数量。

**脚本内 FaqNote（仅对照）**：本卡死亡时，按其**死亡瞬间**身上的时间标志数进行预测（标志数含进场时放的那个）。

## `JZ031_pojianzhemijiaoxianren` · 破茧者秘教线人

`JZ031_pojianzhemijiaoxianren.cs`　｜　角色 / 人类·宿主 / 费用 3 / 防御 1

### 1. `JZ031_1_PlaceMarkerOnDeath`

**脚本口径中文**：当任意卡死亡时（可选：可不发动） ⇒ 门禁：事件卡须为本卡自身；动作：放置 1 个「势力标志」。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ031_1_PlaceMarkerOnDeath` | JZ031_1_PlaceMarkerOnDeath |
| `Timing` | `EffectTiming.OnCardDied` | 当任意卡死亡时 |
| `Forced` | `false` | 否 |
| `Condition` | `EffectCondition{Predicate=Always}` | 恒真（Always，无前提） |
| `Duration` | `瞬时` | 瞬时 |
| `EventCardMustBeSelf` | `true` | 是 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.PlaceToken, Args=[势力标志, 1]}]` | 放置 1 个「势力标志」 |

**脚本内嵌 CardText（仅对照，不作依据）**：死亡触发：在本地区上放置一个本方势力标志。

**脚本内 FaqNote（仅对照）**：本卡死亡（进墓地）时在本卡当时所在地区放置一个本方势力标志；被牺牲也照常触发（牺牲＝死亡）。

## `JZ032_diankuangdexianzhi` · 癫狂的先知

`JZ032_diankuangdexianzhi.cs`　｜　角色 / 人类·邪教徒 / 费用 3 / 防御 1

### 1. `JZ032_1_BlackStarsIfAreaRuined`

**脚本口径中文**：持续：前提「本卡所在地区已毁灭」；生效区：争夺区；授予 图标「黑星」 ×2、属性「势力」 +2、关键词「声望」；持续内容原文「［黑星］［黑星］和声望」。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ032_1_BlackStarsIfAreaRuined` | JZ032_1_BlackStarsIfAreaRuined |
| `Timing` | `EffectTiming.Continuous` | 持续 |
| `Scope` | `ZoneScope.AreaZone` | 争夺区 |
| `Duration` | `常驻` | 常驻 |
| `ContinuousPrereq` | `本卡所在地区已毁灭` | 本卡所在地区已毁灭 |
| `ContinuousEffect` | `［黑星］［黑星］和声望` | ［黑星］［黑星］和声望 |
| `ContinuousGrants` | `[EffectGrant{Kind=Icon, Value=黑星, Amount=2}, EffectGrant{Kind=Attribute, Value=势力, Amount=2}, EffectGrant{Kind=Keyword, Value=声望, Amount=1}]` | 图标「黑星」 ×2；属性「势力」 +2；关键词「声望」 |
| `PrereqSpec` | `ContinuousPrereqSpec{Kind=PrereqKind.SelfAreaDestroyed}` | 前提：自身所在地区已毁灭 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |

**脚本内嵌 CardText（仅对照，不作依据）**：持续：若位于已毁灭的地区，则癫狂的先知获得［黑星］［黑星］和声望。

**脚本内 FaqNote（仅对照）**：所在地区有毁灭标志时，本卡获得两个［黑星］（图标＋势力+2）与「声望」；地区标志一旦存在就不会自行消失，故该状态在本局内持续成立。

### 2. `JZ032_2_SacrificeSelfFetchHourglassAttachArea`

**脚本口径中文**：行动：角色激活能力［激活条件：牺牲本角色］ ⇒ 代价：另付 1（`Cost` 字段）；动作：从牌库检索「名称:诅咒沙漏」→ 结附（附加：地区），检索范围 本方墓地。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ032_2_SacrificeSelfFetchHourglassAttachArea` | JZ032_2_SacrificeSelfFetchHourglassAttachArea |
| `Timing` | `EffectTiming.CharacterActivated` | 角色激活能力 |
| `Forced` | `false` | 否 |
| `Condition` | `EffectCondition{Predicate=Always}` | 恒真（Always，无前提） |
| `ActivateWindow` | `行动` | 行动 |
| `ActivateCondition` | `牺牲本角色` | 牺牲本角色 |
| `Duration` | `瞬时` | 瞬时 |
| `Cost` | `1` | 1 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.Search, Args=[名称:诅咒沙漏, 结附, 地区, 本方墓地]}]` | 从牌库检索「名称:诅咒沙漏」→ 结附（附加：地区），检索范围 本方墓地 |

**脚本内嵌 CardText（仅对照，不作依据）**：行动1，牺牲癫狂的先知：将一张名为诅咒沙漏的牌从本方墓地中放置进场，并结附于本地区。

**核对提示（启发式，仅供定位）**：
- 卡文写『本地区』但脚本里没找到本地区约束（IsLocalZone / 目标 LocalZone / 参数『本地区』/ 事件卡同地区 都没有）

**脚本内 FaqNote（仅对照）**：代价＝牺牲这张卡自己（入堆叠前付清，牺牲＝死亡、死亡触发照常）。墓地里有「诅咒沙漏」就把一张放进场并结附于**本地区**；没有则什么都不发生（检索落空不是失败）。「本地区」按发动时所在地区定（此时本卡已进墓地，不能读它的当前位置）。

## `JZ033_shirixingmo` · 蚀日星魔

`JZ033_shirixingmo.cs`　｜　角色 / 恶魔·法师·异界 / 费用 6 / 防御 3

**卡级声明**：`ExtraCost` = 额外费用：动态减费（DiscountExpr=乘算:2:计数:已毁灭地区）

### 1. `JZ033_2_DamageDestroyedAreas`

**脚本口径中文**：进场触发（自身进场）（强制） ⇒ 目标：角色｜地区内群体（不选单目标）｜可含自身｜无需选择｜全部地区｜限已毁灭地区；动作：对每张符合条件的卡造成 1 点伤害。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ033_2_DamageDestroyedAreas` | JZ033_2_DamageDestroyedAreas |
| `Timing` | `EffectTiming.EnterTrigger` | 进场触发（自身进场） |
| `Forced` | `true` | 是 |
| `Target` | `TargetSpec{Kind=TargetKind.Character, MassMode=MassMode.AllInArea, AllAreas=true, AreaMustBeDestroyed=true, NeedsSelection=false, CanTargetSelf=true}` | 角色｜地区内群体（不选单目标）｜可含自身｜无需选择｜全部地区｜限已毁灭地区 |
| `Actions` | `[EffectAction{Verb=ActionVerb.DealDamage, Args=[1]}]` | 对目标造成 1 点伤害 |

**脚本内嵌 CardText（仅对照，不作依据）**：进场强制触发：对已毁灭地区上的所有角色造成一点伤害。

## `JZ034_zhujiyizipapaluote` · 主祭伊兹帕帕洛特

`JZ034_zhujiyizipapaluote.cs`　｜　角色 / 化身·法师·邪教徒 / 费用 6 / 防御 2 / 子卡名「黑曜石蝴蝶」

### 1. 关键词「领袖」　`JZ034_K_Leader`

- **来源**：`KeywordEffects.Leader()`
- **语义**：争夺区至多 1 个正面领袖；超限由控制者立刻选一个牺牲（规则级，不入堆叠）

### 2. `JZ034_1_EnterSacrificeOtherThenDestroyArea`

**脚本口径中文**：进场触发（自身进场）（可选：可不发动） ⇒ 动作：由自己自选牺牲 1 个「角色」（排除自身），范围 本地区；然后 毁灭地区（本地区）〔『然后』（依赖前一步成功）〕。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ034_1_EnterSacrificeOtherThenDestroyArea` | JZ034_1_EnterSacrificeOtherThenDestroyArea |
| `Timing` | `EffectTiming.EnterTrigger` | 进场触发（自身进场） |
| `Forced` | `false` | 否 |
| `Condition` | `EffectCondition{Predicate=Always}` | 恒真（Always，无前提） |
| `Duration` | `瞬时` | 瞬时 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.SacrificeChoice, Args=[另一个角色, 自己, 本地区]}, EffectAction{Verb=ActionVerb.DestroyArea, Args=[本地区], ThenDependent=true}]` | 由自己自选牺牲 1 个「角色」（排除自身），范围 本地区；毁灭地区（本地区）〔『然后』（依赖前一步成功）〕 |

**脚本内嵌 CardText（仅对照，不作依据）**：进场触发：牺牲另一个本地区的角色，然后毁灭本地区。

**脚本内 FaqNote（仅对照）**：进场时牺牲**本地区另一个**角色（不含自己，由你选），然后给本地区放一个毁灭标志。毁灭＝放标志，不是消灭地区；每地区至多 1 个标志，已有则不再增加。

### 3. `JZ034_2_PlaceMarkOnDestroyedAreaOnOtherDeath`

**脚本口径中文**：当任意卡死亡时（可选：可不发动） ⇒ 声明：地区目标须已毁灭；门禁：事件卡筛选「类别:角色」，事件卡不得为本卡；目标：地区｜需选择；动作：放置 1 个「势力标志」（落点：目标地区）。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ034_2_PlaceMarkOnDestroyedAreaOnOtherDeath` | JZ034_2_PlaceMarkOnDestroyedAreaOnOtherDeath |
| `Timing` | `EffectTiming.OnCardDied` | 当任意卡死亡时 |
| `Forced` | `false` | 否 |
| `Condition` | `EffectCondition{Predicate=Always}` | 恒真（Always，无前提） |
| `Duration` | `瞬时` | 瞬时 |
| `EventCardFilter` | `类别:角色` | 类别:角色 |
| `EventCardExcludeSelf` | `true` | 是 |
| `Target` | `TargetSpec{Kind=TargetKind.Area, NeedsSelection=true}` | 地区｜需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.PlaceToken, Args=[势力标志, 1, , 目标地区]}]` | 放置 1 个「势力标志」（落点：目标地区） |
| `AreaTargetDestroyedOnly` | `true` | 是 |

**脚本内嵌 CardText（仅对照，不作依据）**：触发：每当另一个角色死亡时，在目标已毁灭地区上放置一个本方势力标志。

**脚本内 FaqNote（仅对照）**：死掉的必须是**角色**且**不是主祭自己**；由你选一个**已毁灭**的地区，在上面放一个本方势力标志。没有已毁灭地区时这半个效果什么都不做（不是动作失败）。

## `JZ035_siweiyanmie` · 思维湮灭

`JZ035_siweiyanmie.cs`　｜　事务 / 法术·心灵 / 费用 2 / 防御 -1

### 1. `JZ035_1_SacrificeAndReturnHosts`

**脚本口径中文**：事务卡打出结算 ⇒ 动作：牺牲一张「子类别:宿主」并把整组送回。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ035_1_SacrificeAndReturnHosts` | JZ035_1_SacrificeAndReturnHosts |
| `Timing` | `EffectTiming.OnSorceryCast` | 事务卡打出结算 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.SacrificeAndReturnGroup, Args=[子类别:宿主]}]` | 牺牲一张「子类别:宿主」并把整组送回 |

## `JZ036_xueji` · 血祭

`JZ036_xueji.cs`　｜　事务 / 仪式 / 费用 1 / 防御 -1

**卡级声明**：`TargetRules` = 目标规则：选取 角色；目标规则：选取 附属；目标规则：选取 地区；`ExtraCost` = 额外费用：牺牲多张作为额外费用

### 1. `JZ036_1_BloodRitual`

**脚本口径中文**：事务卡打出结算 ⇒ 目标：角色 或 附属；动作：在「目标」上放置 $X 个「时间标志」；然后 毁灭地区（目标所在地区）〔『然后』（依赖前一步成功）；仅当 目标所在地区标志至少=时间标志,4〕。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ036_1_BloodRitual` | JZ036_1_BloodRitual |
| `Timing` | `EffectTiming.OnSorceryCast` | 事务卡打出结算 |
| `Target` | `TargetSpec{Kind=TargetKind.Character, KindAlt=TargetKind.Attachment, SpecAlt=TargetSpec{Kind=TargetKind.Area}}` | 角色 或 附属 |
| `Actions` | `[EffectAction{Verb=ActionVerb.PlaceCounter, Args=[时间标志, $X, 目标]}, EffectAction{Verb=ActionVerb.DestroyArea, Args=[目标所在地区], ThenDependent=true, RequirePredicate= …` | 在「目标」上放置 $X 个「时间标志」；毁灭地区（目标所在地区）〔『然后』（依赖前一步成功）；仅当 目标所在地区标志至少=时间标志,4〕 |
| `ValueExpr` | `牺牲额外费用数量` | 牺牲额外费用数量 |
| `AllowZeroValue` | `true` | 是 |

**脚本内嵌 CardText（仅对照，不作依据）**：行动：在目标角色、附属或地区上放置X个时间标志，然后若该地区有四个或更多时间标志，则毁灭该地区。

## `JZ037_zhongyan` · 终焉

`JZ037_zhongyan.cs`　｜　事务 / 灾难 / 费用 9 / 防御 -1

### 1. `JZ037_1_DestroyAllThenAllAreas`

**脚本口径中文**：事务卡打出结算（强制） ⇒ 动作：消灭所有角色和附属（归属 任意）；然后 毁灭地区（所有）。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ037_1_DestroyAllThenAllAreas` | JZ037_1_DestroyAllThenAllAreas |
| `Timing` | `EffectTiming.OnSorceryCast` | 事务卡打出结算 |
| `Forced` | `true` | 是 |
| `Condition` | `EffectCondition{Predicate=Always}` | 恒真（Always，无前提） |
| `Duration` | `瞬时` | 瞬时 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.DestroyAll, Args=[角色和附属, 任意]}, EffectAction{Verb=ActionVerb.DestroyArea, Args=[所有]}]` | 消灭所有角色和附属（归属 任意）；毁灭地区（所有） |

**脚本内嵌 CardText（仅对照，不作依据）**：行动：消灭所有角色、暗藏者和附属，毁灭所有地区。

**脚本内 FaqNote（仅对照）**：消灭场上所有角色（含暗藏者，暗藏者是翻面的角色）与所有附属 → 随后给每个地区各放一个毁灭标志。两段是并列的两个动作：前一段即使一张都没消灭，第二段照样毁灭所有地区。

## `JZ038_yishidiaoxiang` · 仪式雕像

`JZ038_yishidiaoxiang.cs`　｜　附属 / 法器 / 费用 2 / 防御 -1

**卡级声明**：`TargetRules` = 目标规则：选取 秘社 / 本方

### 1. `JZ038_2_AdditionalHostDeath`

**脚本口径中文**：持续：声明：额外死亡触发筛选「类别:角色;子类别:宿主」。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ038_2_AdditionalHostDeath` | JZ038_2_AdditionalHostDeath |
| `Timing` | `EffectTiming.Continuous` | 持续 |
| `ExtraDeathTriggerFilter` | `类别:角色;子类别:宿主` | 类别:角色;子类别:宿主 |

**脚本内嵌 CardText（仅对照，不作依据）**：触发：每当一个本方宿主角色死亡时，其死亡触发能力额外触发一次。

## `JZ039_emociqing` · 恶魔刺青

`JZ039_emociqing.cs`　｜　附属 / 纹身 / 费用 2 / 防御 -1

**卡级声明**：`TargetRules` = 目标规则：选取 角色 / 当前子类别含Param / 人类

### 1. `JZ039_1_GrantToHost`

**脚本口径中文**：持续：前提「常驻」；生效区：结附宿主；授予 图标「黑刀」、属性「战斗」 +1、属性「杀伤」 +1、子类别「恶魔」；持续内容原文「受此结附的角色获得［黑刀］和杀伤1，且额外具有恶魔类别」。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ039_1_GrantToHost` | JZ039_1_GrantToHost |
| `Timing` | `EffectTiming.Continuous` | 持续 |
| `Scope` | `ZoneScope.AttachTarget` | 结附宿主 |
| `Duration` | `常驻` | 常驻 |
| `ContinuousPrereq` | `常驻` | 常驻 |
| `ContinuousEffect` | `受此结附的角色获得［黑刀］和杀伤1，且额外具有恶魔类别` | 受此结附的角色获得［黑刀］和杀伤1，且额外具有恶魔类别 |
| `ContinuousGrants` | `[EffectGrant{Kind=Icon, Value=黑刀, Amount=1}, EffectGrant{Kind=Attribute, Value=战斗, Amount=1}, EffectGrant{Kind=Attribute, Value=杀伤, Amount=1}, EffectGrant{Kind= …` | 图标「黑刀」；属性「战斗」 +1；属性「杀伤」 +1；子类别「恶魔」 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `GrantToHost` | `true` | 是 |

**脚本内嵌 CardText（仅对照，不作依据）**：持续：受此结附的角色获得［黑刀］和杀伤1，且额外具有恶魔类别。

**脚本内 FaqNote（仅对照）**：［黑刀］＝+1 战力（Icon 与 Attribute 两条都要授予，缺一条会出现“图标在、战力没加”）；杀伤1 是战斗获胜时可分配伤害 +1；「恶魔」是**类别**不是关键词。

### 2. `JZ039_2_SacrificeDemonThenEnemySacrifices`

**脚本口径中文**：行动：附属激活能力［激活条件：横置本角色］ ⇒ 代价：牺牲一个子类别为「恶魔」、可选自身、只能正面角色，另付 1（`Cost` 字段）；目标：玩家｜限制：敌方｜需选择；动作：由目标玩家自选牺牲 1 个「角色」，范围 任意。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ039_2_SacrificeDemonThenEnemySacrifices` | JZ039_2_SacrificeDemonThenEnemySacrifices |
| `Timing` | `EffectTiming.AttachmentActivated` | 附属激活能力 |
| `Forced` | `false` | 否 |
| `Condition` | `EffectCondition{Predicate=Always}` | 恒真（Always，无前提） |
| `ActivateWindow` | `行动` | 行动 |
| `ActivateCondition` | `横置本角色` | 横置本角色 |
| `Duration` | `瞬时` | 瞬时 |
| `SacrificeCost` | `SacrificeCostSpec{SubCategories=[恶魔], ExcludeSource=false, AllowCovert=false}` | 牺牲一个子类别为「恶魔」、可选自身、只能正面角色 |
| `Cost` | `1` | 1 |
| `Target` | `TargetSpec{Kind=TargetKind.Player, NeedsSelection=true, Restrictions=[TargetRestriction.Enemy]}` | 玩家｜限制：敌方｜需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.SacrificeChoice, Args=[角色, 目标玩家, 任意]}]` | 由目标玩家自选牺牲 1 个「角色」，范围 任意 |

**脚本内嵌 CardText（仅对照，不作依据）**：行动1，横置，牺牲一个恶魔角色：目标敌方玩家牺牲一个角色。

**脚本内 FaqNote（仅对照）**：牺牲恶魔角色是**代价**（入堆叠前付清，牺牲＝死亡、照常触发死亡时机）；对手牺牲哪个角色由**对手自己**选，他没有角色时什么都不付出。

## `JZ040_shiketougu` · 蚀刻头骨

`JZ040_shiketougu.cs`　｜　附属 / 法器 / 费用 4 / 防御 -1

**卡级声明**：`TargetRules` = 目标规则：选取 地区

### 1. `JZ040_1_PlaceTimeMarkerThenMaybeDestroyArea`

**脚本口径中文**：行动：附属激活能力［激活条件：牺牲本卡］ ⇒ 目标：角色 或 附属｜需选择；动作：在「目标」上放置 1 个「时间标志」；然后 毁灭地区（目标所在地区）〔『然后』（依赖前一步成功）；仅当 目标所在地区标志至少=时间标志,4〕。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ040_1_PlaceTimeMarkerThenMaybeDestroyArea` | JZ040_1_PlaceTimeMarkerThenMaybeDestroyArea |
| `Timing` | `EffectTiming.AttachmentActivated` | 附属激活能力 |
| `Forced` | `false` | 否 |
| `Condition` | `EffectCondition{Predicate=Always}` | 恒真（Always，无前提） |
| `ActivateWindow` | `行动` | 行动 |
| `ActivateCondition` | `牺牲本卡` | 牺牲本卡 |
| `Duration` | `瞬时` | 瞬时 |
| `Target` | `TargetSpec{Kind=TargetKind.Character, KindAlt=TargetKind.Attachment, NeedsSelection=true}` | 角色 或 附属｜需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.PlaceCounter, Args=[时间标志, 1, 目标]}, EffectAction{Verb=ActionVerb.DestroyArea, Args=[目标所在地区], ThenDependent=true, RequirePredicate=目 …` | 在「目标」上放置 1 个「时间标志」；毁灭地区（目标所在地区）〔『然后』（依赖前一步成功）；仅当 目标所在地区标志至少=时间标志,4〕 |

**脚本内嵌 CardText（仅对照，不作依据）**：结附于目标地区 行动，牺牲蚀刻头骨：在目标角色或附属上放置一个时间标志，然后若该地区有四个或更多时间标志，则毁灭该地区。

**脚本内 FaqNote（仅对照）**：牺牲本卡发动（不收费用）；给目标角色或附属放 1 个时间标志后，**该目标所在地区**上若有 4 个或更多时间标志则毁灭该地区（含刚放下的这一个）。

## `JZ041_shuaibaizhihuan` · 衰败之环

`JZ041_shuaibaizhihuan.cs`　｜　附属 / 法器 / 费用 1 / 防御 -1

**卡级声明**：`TargetRules` = 目标规则：选取 角色

### 1. `JZ041_1_PredictTwoOnEnter`

**脚本口径中文**：进场触发（自身进场）（可选：可不发动） ⇒ 动作：预测 2。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ041_1_PredictTwoOnEnter` | JZ041_1_PredictTwoOnEnter |
| `Timing` | `EffectTiming.EnterTrigger` | 进场触发（自身进场） |
| `Forced` | `false` | 否 |
| `Scope` | `ZoneScope.AttachTarget` | 结附宿主 |
| `Duration` | `瞬时` | 瞬时 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.Predict, Args=[2]}]` | 预测 2 |

**脚本内嵌 CardText（仅对照，不作依据）**：进场触发：预测2。

**脚本内 FaqNote（仅对照）**：结附落地时预测 2。

### 2. `JZ041_2_ExtraTraumaOnHostDamaged`

**脚本口径中文**：当任意卡受到伤害时（可选：可不发动） ⇒ 目标：角色｜无需选择；动作：对目标造成 1 点创伤。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ041_2_ExtraTraumaOnHostDamaged` | JZ041_2_ExtraTraumaOnHostDamaged |
| `Timing` | `EffectTiming.OnDamaged` | 当任意卡受到伤害时 |
| `Forced` | `false` | 否 |
| `Scope` | `ZoneScope.AttachTarget` | 结附宿主 |
| `Duration` | `瞬时` | 瞬时 |
| `Target` | `TargetSpec{Kind=TargetKind.Character, NeedsSelection=false}` | 角色｜无需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.DealDamage, Args=[1, 创伤]}]` | 对目标造成 1 点创伤 |
| `EventCardIsAttachHost` | `true` | 是 |
| `TargetIsEventCard` | `true` | 是 |

**脚本内嵌 CardText（仅对照，不作依据）**：触发：每当受到此结附的角色受到伤害时，对该角色额外造成1点创伤。

**脚本内 FaqNote（仅对照）**：宿主每受到一次伤害（非创伤）就额外吃 1 点创伤；创伤本身不再触发本条。

## `JZ042_morizhongjianglin` · 末日钟降临

`JZ042_morizhongjianglin.cs`　｜　事务 / 灾难·永恒意志 / 费用 19 / 防御 -1

**卡级声明**：`ExtraCost` = 额外费用：动态减费（DiscountExpr=乘算:4:计数:已毁灭地区）

### 1. `JZ042_1_ReplaceCouncil`

**脚本口径中文**：事务卡打出结算 ⇒ 声明：不可响应；动作：替换秘社为 MSJZ03_morizhong.tres。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ042_1_ReplaceCouncil` | JZ042_1_ReplaceCouncil |
| `Timing` | `EffectTiming.OnSorceryCast` | 事务卡打出结算 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.ReplaceCouncil, Args=[res://Cards/Data/CouncilCards/JZ/MSJZ03_morizhong.tres]}]` | 替换秘社为 MSJZ03_morizhong.tres |
| `CannotBeRespondedTo` | `true` | 是 |

**脚本内嵌 CardText（仅对照，不作依据）**：末日钟降临不能被响应。行动：将你的秘社牌替换为末日钟。

## `JZ043_wuzhuangshimin` · 武装市民

`JZ043_wuzhuangshimin.cs`　｜　角色 / 人类 / 费用 2 / 防御 1

### 1. 关键词「公开」　`JZ043_K_Public`

- **来源**：`KeywordEffects.Public()`
- **语义**：公开：手牌区持续，不能用于秘密派遣（只能正面打出）

### 2. `JZ043_1_EnterLockOrDamage`

**脚本口径中文**：进场触发（自身进场）（未写 Forced ⇒ 非强制，排序窗可整体放弃） ⇒ 目标：角色｜可含自身｜需选择；动作：对目标造成 1 点伤害。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ043_1_EnterLockOrDamage` | JZ043_1_EnterLockOrDamage |
| `Timing` | `EffectTiming.EnterTrigger` | 进场触发（自身进场） |
| `Condition` | `EffectCondition{Predicate=Always, BranchPredicate=目标具有标志, Param=锁定标志, ElseBranch=[EffectAction{Verb=ActionVerb.PlaceCounter, Args=[锁定标志, 1]}]}` | 恒真（Always，无前提） |
| `Duration` | `瞬时` | 瞬时 |
| `Target` | `TargetSpec{Kind=TargetKind.Character, IsLocalZone=true, NeedsSelection=true, CanTargetSelf=true}` | 角色｜可含自身｜需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.DealDamage, Args=[1]}]` | 对目标造成 1 点伤害 |
| `PlayAreaSubCategory` | `城市` | 城市 |

**脚本内嵌 CardText（仅对照，不作依据）**：进场触发：在本地区的目标角色上放置一个锁定标志。若该角色上已有锁定标志，则改为对其造成1点伤害。

**核对提示（启发式，仅供定位）**：
- 卡文写『本地区』但脚本里没找到本地区约束（IsLocalZone / 目标 LocalZone / 参数『本地区』/ 事件卡同地区 都没有）

**脚本内 FaqNote（仅对照）**：只能打出在城市地区。进场时选本地区一个角色：他身上**没有**锁定标志 → 放一个；**已有**锁定标志 → 改为对他造成 1 点伤害（二选一，不是两者都做）。

## `JZ044_luoshanjixunjing` · 洛杉矶巡警

`JZ044_luoshanjixunjing.cs`　｜　角色 / 人类·警察 / 费用 3 / 防御 1

### 1. 关键词「公开」　`JZ044_K_Public`

- **来源**：`KeywordEffects.Public()`
- **语义**：公开：手牌区持续，不能用于秘密派遣（只能正面打出）

### 2. 关键词「护卫」　`JZ044_K_Guard1`

- **来源**：`KeywordEffects.Guard(1)`
- **语义**：护卫 N：对手分配战斗伤害必须先给它分满 N 点
- **参数**：1

### 3. `JZ044_1_EnterLatentCriminalThenDraw`

**脚本口径中文**：进场触发（自身进场）（可选：可不发动） ⇒ 目标：角色｜限制：当前子类别含「罪犯」｜参数：罪犯｜可含自身｜需选择；动作：潜伏目标（翻成暗藏者）；然后 抓 1 张牌〔『然后』（依赖前一步成功）〕。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ044_1_EnterLatentCriminalThenDraw` | JZ044_1_EnterLatentCriminalThenDraw |
| `Timing` | `EffectTiming.EnterTrigger` | 进场触发（自身进场） |
| `Forced` | `false` | 否 |
| `Condition` | `EffectCondition{Predicate=Always}` | 恒真（Always，无前提） |
| `Duration` | `瞬时` | 瞬时 |
| `Target` | `TargetSpec{Kind=TargetKind.Character, IsLocalZone=true, NeedsSelection=true, CanTargetSelf=true, Restrictions=[TargetRestriction.CurrentSubCategory], Param=罪犯}` | 角色｜限制：当前子类别含「罪犯」｜参数：罪犯｜可含自身｜需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.Latent}, EffectAction{Verb=ActionVerb.Draw, Args=[1, 自己], ThenDependent=true}]` | 潜伏目标（翻成暗藏者）；抓 1 张牌〔『然后』（依赖前一步成功）〕 |
| `PlayAreaSubCategory` | `城市` | 城市 |

**脚本内嵌 CardText（仅对照，不作依据）**：进场触发：将本地区的目标罪犯角色翻面为暗藏者，然后抓一张牌。

**核对提示（启发式，仅供定位）**：
- 卡文写『本地区』但脚本里没找到本地区约束（IsLocalZone / 目标 LocalZone / 参数『本地区』/ 事件卡同地区 都没有）

**脚本内 FaqNote（仅对照）**：只能打出在城市地区。进场时把本地区一个**当前类别含『罪犯』**的正脸角色翻面为暗藏者；翻面成功才抓一张牌（带锁定标志而翻不了面的角色 ⇒ 整段不进「然后」）。

## `JZ045_jingyongzhishengji` · 警用直升机

`JZ045_jingyongzhishengji.cs`　｜　角色 / 人类·警察·载具 / 费用 5 / 防御 3

### 1. 关键词「公开」　`JZ045_K_Public`

- **来源**：`KeywordEffects.Public()`
- **语义**：公开：手牌区持续，不能用于秘密派遣（只能正面打出）

### 2. 关键词「机动」　`JZ045_K_Maneuver`

- **来源**：`KeywordEffects.Maneuver()`
- **语义**：机动：可自行移动到相邻地区

### 3. `JZ045_1_EnterChooseOne`

**脚本口径中文**：进场触发（自身进场）（未写 Forced ⇒ 非强制，排序窗可整体放弃） ⇒ 动作：【模式1·放置一个锁定标志】目标 角色｜限制：须在本地区｜含暗藏者｜可含自身｜需选择 ⇒ 在「目标」上放置 1 个「锁定标志」；然后 【模式2·消灭其上带锁定标志的角色或暗藏者】目标 角色｜限制：须在本地区、其上有「锁定标志」标志｜参数：锁定标志｜含暗藏者｜可含自身｜需选择 ⇒ 消灭目标。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ045_1_EnterChooseOne` | JZ045_1_EnterChooseOne |
| `Timing` | `EffectTiming.EnterTrigger` | 进场触发（自身进场） |
| `Condition` | `EffectCondition{Predicate=Always}` | 恒真（Always，无前提） |
| `Duration` | `瞬时` | 瞬时 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `Modes` | `[EffectMode{Label=放置一个锁定标志, CardText=在本地区的目标角色或暗藏者上放置一个锁定标志。, Target=TargetSpec{Kind=TargetKind.Character, CanTargetSelf=true, IncludeCovert=true, NeedsSelectio …` | 模式「放置一个锁定标志」；模式「消灭其上带锁定标志的角色或暗藏者」 |
| `PlayAreaSubCategory` | `城市` | 城市 |

**脚本内嵌 CardText（仅对照，不作依据）**：只能打出在城市地区。进场触发：选择一项：·在本地区的目标角色或暗藏者上放置一个锁定标志。·消灭位于本地区，且其上有锁定标志的目标角色或暗藏者。

**脚本内 FaqNote（仅对照）**：打出时先选模式（入堆叠后不可更改）；模式②只能选**本地区**里已经带锁定标志的角色/暗藏者，没有这样的卡时该模式无合法目标。

## `JZ046_biantongdiao` · 狴犴铜雕

`JZ046_biantongdiao.cs`　｜　附属 / 雕像 / 费用 2 / 防御 -1

**卡级声明**：`TargetRules` = 目标规则：选取 地区

### 1. `JZ046_1_InspectCovertThenMaybeTapAndLock`

**脚本口径中文**：行动：附属激活能力［激活条件：横置本角色］ ⇒ 目标：暗藏者｜限制：须在本地区｜需选择；动作：检视目标；然后 横置目标〔仅当 目标具有类别=罪犯〕；然后 在「目标」上放置 1 个「锁定标志」〔仅当 目标具有类别=罪犯〕。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ046_1_InspectCovertThenMaybeTapAndLock` | JZ046_1_InspectCovertThenMaybeTapAndLock |
| `Timing` | `EffectTiming.AttachmentActivated` | 附属激活能力 |
| `Forced` | `false` | 否 |
| `Condition` | `EffectCondition{Predicate=Always}` | 恒真（Always，无前提） |
| `ActivateWindow` | `行动` | 行动 |
| `ActivateCondition` | `横置本角色` | 横置本角色 |
| `Duration` | `瞬时` | 瞬时 |
| `Target` | `TargetSpec{Kind=TargetKind.Covert, NeedsSelection=true, Restrictions=[TargetRestriction.LocalZone]}` | 暗藏者｜限制：须在本地区｜需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.Inspect, Args=[目标]}, EffectAction{Verb=ActionVerb.Tap, Args=[目标], RequirePredicate=目标具有类别, RequireParam=罪犯}, EffectAction{Verb=Act …` | 检视目标；横置目标〔仅当 目标具有类别=罪犯〕；在「目标」上放置 1 个「锁定标志」〔仅当 目标具有类别=罪犯〕 |

**脚本内嵌 CardText（仅对照，不作依据）**：结附于目标地区 行动，横置：检视本地区的目标暗藏者，若该暗藏者的正面是罪犯类别，则将其横置，并在其上放置一个锁定标志。

**脚本内 FaqNote（仅对照）**：横置本附属发动；先检视目标暗藏者（只有你看到），若其正面属「罪犯」类别则把它横置并放一个锁定标志，否则只完成检视。

## `JZ047_leiniao` · 雷鸟

`JZ047_leiniao.cs`　｜　角色 / 鸟·元素 / 费用 4 / 防御 2

### 1. 关键词「公开」　`JZ047_1_Public`

- **来源**：`KeywordEffects.Public()`
- **语义**：公开：手牌区持续，不能用于秘密派遣（只能正面打出）

### 2. 关键词「机动」　`JZ047_2_Maneuver`

- **来源**：`KeywordEffects.Maneuver()`
- **语义**：机动：可自行移动到相邻地区

### 3. 关键词「屏障」　`JZ047_3_Barrier`

- **来源**：`KeywordEffects.Barrier()`
- **语义**：屏障：对手须先处理该角色才能指定其背后的目标

### 4. 关键词「非资产」　`JZ047_4_NonAsset`

- **来源**：`KeywordEffects.NonAsset()`
- **语义**：非资产：不占资产区、不提供资产

### 5. 关键词「不能被结附」　`JZ047_5_CannotBeAttached`

- **来源**：`KeywordEffects.CannotBeAttached()`
- **语义**：不能被装备/附属结附
- **脚本内嵌卡文（仅对照）**：不能被附属结附

## `JZ048_jietoujiefei` · 街头劫匪

`JZ048_jietoujiefei.cs`　｜　角色 / 人类·罪犯 / 费用 1 / 防御 1

### 1. `JZ048_1_BlackStarIfOtherCrook`

**脚本口径中文**：持续：前提「本地区有其他本方罪犯角色」；生效区：争夺区；授予 图标「黑星」、属性「势力」 +1、属性「防御」 +1；持续内容原文「［黑星］和+1防御力」。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ048_1_BlackStarIfOtherCrook` | JZ048_1_BlackStarIfOtherCrook |
| `Timing` | `EffectTiming.Continuous` | 持续 |
| `Scope` | `ZoneScope.AreaZone` | 争夺区 |
| `Duration` | `常驻` | 常驻 |
| `ContinuousPrereq` | `本地区有其他本方罪犯角色` | 本地区有其他本方罪犯角色 |
| `ContinuousEffect` | `［黑星］和+1防御力` | ［黑星］和+1防御力 |
| `ContinuousGrants` | `[EffectGrant{Kind=Icon, Value=黑星, Amount=1}, EffectGrant{Kind=Attribute, Value=势力, Amount=1}, EffectGrant{Kind=Attribute, Value=防御, Amount=1}]` | 图标「黑星」；属性「势力」 +1；属性「防御」 +1 |
| `PrereqSpec` | `ContinuousPrereqSpec{Kind=PrereqKind.AreaHasOtherFriendlySubCategory, Param=罪犯}` | 前提：本地区有其他本方某子类别角色（罪犯） |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |

**脚本内嵌 CardText（仅对照，不作依据）**：持续：若本地区有其他本方罪犯角色，则街头劫匪获得［黑星］和+1防御力。

**脚本内 FaqNote（仅对照）**：本地区只要还有另一个本方罪犯角色，就获得［黑星］（势力+1）与+1防御力；多个罪犯**不叠加**；另一个罪犯离场/翻面/易主后立刻失去。

## `JZ049_panshanxingshi` · 蹒跚行尸

`JZ049_panshanxingshi.cs`　｜　角色 / 不死生物·行尸 / 费用 1 / 防御 1

### 1. 关键词「迟缓」　`JZ049_1_Slow`

- **来源**：`KeywordEffects.Slow()`
- **语义**：迟缓：进场时横置进场
- **脚本内嵌卡文（仅对照）**：迟缓（该角色横置进场）

### 2. `JZ049_2_MillTwoTargetPlayerOnEnter`

**脚本口径中文**：进场触发（自身进场）（可选：可不发动） ⇒ 目标：玩家｜需选择；动作：牌库顶 2 张进墓地。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ049_2_MillTwoTargetPlayerOnEnter` | JZ049_2_MillTwoTargetPlayerOnEnter |
| `Timing` | `EffectTiming.EnterTrigger` | 进场触发（自身进场） |
| `Forced` | `false` | 否 |
| `Duration` | `瞬时` | 瞬时 |
| `Target` | `TargetSpec{Kind=TargetKind.Player, NeedsSelection=true}` | 玩家｜需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.MillTopToGraveyard, Args=[2, 目标玩家]}]` | 牌库顶 2 张进墓地 |

**脚本内嵌 CardText（仅对照，不作依据）**：进场触发：将目标玩家牌库顶的两张牌置于其墓地。

**脚本内 FaqNote（仅对照）**：进场时本角色已横置；指定一位玩家（任意，含自己），把该玩家牌库顶两张置入其墓地。

## `JZ050_muxueshishigui` · 墓穴食尸鬼

`JZ050_muxueshishigui.cs`　｜　角色 / 不死生物·食尸鬼 / 费用 2 / 防御 1

### 1. `JZ050_1_UncoverSearchDeathToGraveyard`

**脚本口径中文**：现身触发（自身翻正面）（可选：可不发动） ⇒ 动作：从牌库检索「领域:死亡;类别:角色」→ 墓地。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ050_1_UncoverSearchDeathToGraveyard` | JZ050_1_UncoverSearchDeathToGraveyard |
| `Timing` | `EffectTiming.UncoverTrigger` | 现身触发（自身翻正面） |
| `Forced` | `false` | 否 |
| `Condition` | `EffectCondition{Predicate=Always}` | 恒真（Always，无前提） |
| `Duration` | `瞬时` | 瞬时 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.Search, Args=[领域:死亡;类别:角色, 墓地, , , , , 1]}]` | 从牌库检索「领域:死亡;类别:角色」→ 墓地 |

**脚本内嵌 CardText（仅对照，不作依据）**：现身触发：从你的牌库中寻找一张【死】领域的角色牌，将该牌置于你的墓地，然后洗牌。

**脚本内 FaqNote（仅对照）**：现身时从**你自己的牌库**找一张【死亡】领域的角色牌，直接放进你的墓地，然后洗牌。找不到也照样洗牌。

## `JZ051_wendige` · 温迪戈

`JZ051_wendige.cs`　｜　角色 / 不死生物·食尸鬼 / 费用 5 / 防御 3

### 1. `JZ051_1_SearchNamelessCorpses`

**脚本口径中文**：进场触发（自身进场）（未写 Forced ⇒ 非强制，排序窗可整体放弃） ⇒ 动作：从牌库检索「名称:无名尸体」→ 进场，检索范围 牌库顶:8。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ051_1_SearchNamelessCorpses` | JZ051_1_SearchNamelessCorpses |
| `Timing` | `EffectTiming.EnterTrigger` | 进场触发（自身进场） |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.Search, Args=[名称:无名尸体, 进场, , 牌库顶:8, , , 任意数量]}]` | 从牌库检索「名称:无名尸体」→ 进场，检索范围 牌库顶:8 |

**脚本内嵌 CardText（仅对照，不作依据）**：进场触发：从你牌库顶的八张牌中寻找任意数量名为无名尸体的牌，将这些牌放置于本地区，然后将其余的牌洗回牌库。

### 2. `JZ051_2_SealThreeCorpsesToReturn`

**脚本口径中文**：行动：角色激活能力 ⇒ 声明：需选地区目标；动作：自身 → 争夺区（正面）〔要求来源版本未变〕。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ051_2_SealThreeCorpsesToReturn` | JZ051_2_SealThreeCorpsesToReturn |
| `Timing` | `EffectTiming.CharacterActivated` | 角色激活能力 |
| `ActivateWindow` | `行动` | 行动 |
| `Scope` | `ZoneScope.Graveyard` | 墓地 |
| `CardCost` | `CardCostSpec{FromZone=墓地, Count=3, Mandatory=true, Filter=名称:无名尸体, CostAction=EffectAction{Verb=ActionVerb.Seal, Args=[目标, 本方秘社]}}` | 卡牌代价：从「墓地」取 3 张，筛选「名称:无名尸体」，对每张：把「目标」封印到「本方秘社」 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.MoveToZone, RequireSourceVersionUnchanged=true, Args=[自身, 争夺区, 正面]}]` | 自身 → 争夺区（正面）〔要求来源版本未变〕 |
| `NeedsAreaTarget` | `true` | 是 |

**脚本内嵌 CardText（仅对照，不作依据）**：墓地行动：将本方墓地中三张名为无名尸体的牌封印在本方秘社上：将温迪戈从墓地放置进场。

## `JZ052_daweiqiermaihamude` · 大维齐尔迈哈穆德

`JZ052_daweiqiermaihamude.cs`　｜　角色 / 人类·法师 / 费用 7 / 防御 5 / 子卡名「魔特之子」

### 1. `JZ052_2_BlockHandCharacters`

**脚本口径中文**：持续：声明：不能从自己手牌打出角色。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ052_2_BlockHandCharacters` | JZ052_2_BlockHandCharacters |
| `Timing` | `EffectTiming.Continuous` | 持续 |
| `BlockOwnHandCharacterPlay` | `true` | 是 |

**脚本内嵌 CardText（仅对照，不作依据）**：持续：你不能从手牌中正面打出角色牌。

### 2. `JZ052_3_DeathCharactersFromGrave`

**脚本口径中文**：持续：声明：允许从「墓地」打出；打出许可筛选「类别:角色;领域:死亡」。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ052_3_DeathCharactersFromGrave` | JZ052_3_DeathCharactersFromGrave |
| `Timing` | `EffectTiming.Continuous` | 持续 |
| `PlayPermissionZone` | `墓地` | 墓地 |
| `PlayPermissionFilter` | `类别:角色;领域:死亡` | 类别:角色;领域:死亡 |

**脚本内嵌 CardText（仅对照，不作依据）**：持续：你可以从墓地中正面打出【死】领域的角色牌，就如同其在你手中一样。

### 3. 关键词「领袖」　`JZ052_1_Leader`

- **来源**：`KeywordEffects.Leader()`
- **语义**：争夺区至多 1 个正面领袖；超限由控制者立刻选一个牺牲（规则级，不入堆叠）
- **脚本内嵌卡文（仅对照）**：领袖

## `JZ053_shiwushulamizi` · 尸舞舒拉密兹

`JZ053_shiwushulamizi.cs`　｜　角色 / 人类·法师 / 费用 4 / 防御 1 / 子卡名「死灵术士」

### 1. `JZ053_1_DeathCharacterFromGraveToHand`

**脚本口径中文**：进场触发（自身进场）（可选：可不发动） ⇒ 目标：墓地内的卡｜限制：本方、印刷子类别含「角色」｜筛选：领域:死亡｜参数：角色｜需选择；动作：目标 → 手牌（正面）。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ053_1_DeathCharacterFromGraveToHand` | JZ053_1_DeathCharacterFromGraveToHand |
| `Timing` | `EffectTiming.EnterTrigger` | 进场触发（自身进场） |
| `Forced` | `false` | 否 |
| `Duration` | `瞬时` | 瞬时 |
| `Target` | `TargetSpec{Kind=TargetKind.Graveyard, Restrictions=[TargetRestriction.Friendly, TargetRestriction.StaticSubCategory], Param=角色, Filter=领域:死亡, NeedsSelection=tru …` | 墓地内的卡｜限制：本方、印刷子类别含「角色」｜筛选：领域:死亡｜参数：角色｜需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.MoveToZone, Args=[目标, 手牌, 正面]}]` | 目标 → 手牌（正面） |

**脚本内嵌 CardText（仅对照，不作依据）**：进场触发：将你墓地中的目标【死】角色牌置于你的手中。

**脚本内 FaqNote（仅对照）**：进场时从你墓地取回一张【死】领域的角色牌到手牌；墓地没有合法目标则本触发无效果。

### 2. `JZ053_2_RaiseZombieWhenCharacterLeavesGrave`

**脚本口径中文**：当任意卡离开墓地时（可选：可不发动） ⇒ 门禁：事件卡筛选「类别:角色」，事件卡阵营：本方；目标：地区｜需选择；动作：生成 Token「TK001_xingshi」 ×1（落点 目标地区）。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ053_2_RaiseZombieWhenCharacterLeavesGrave` | JZ053_2_RaiseZombieWhenCharacterLeavesGrave |
| `Timing` | `EffectTiming.OnLeaveGraveyard` | 当任意卡离开墓地时 |
| `Forced` | `false` | 否 |
| `Condition` | `EffectCondition{Predicate=Always}` | 恒真（Always，无前提） |
| `Duration` | `瞬时` | 瞬时 |
| `EventCardFilter` | `类别:角色` | 类别:角色 |
| `EventCardRelation` | `本方` | 本方 |
| `Target` | `TargetSpec{Kind=TargetKind.Area, NeedsSelection=true}` | 地区｜需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.GenerateToken, Args=[TK001_xingshi, 1, 目标地区]}]` | 生成 Token「TK001_xingshi」 ×1（落点 目标地区） |

**脚本内嵌 CardText（仅对照，不作依据）**：触发：每当一张角色牌离开你的墓地时，在目标地区生成一个行尸指示物角色。

**脚本内 FaqNote（仅对照）**：牌从**你的**墓地离开（回手牌、回牌库、复活回场…都算）时触发；从墓地**移到墓地**（重排）不算离开。衍生物由你选一个目标地区放置。

## `JZ054_atamasifengxianyishi` · 阿塔玛斯奉献仪式

`JZ054_atamasifengxianyishi.cs`　｜　事务 / 仪式·死亡 / 费用 2 / 防御 -1

**卡级声明**：`TargetRules` = 目标规则：选取 玩家

### 1. `JZ054_1_TargetPlayerSacrificesCharacter`

**脚本口径中文**：事务卡打出结算（强制） ⇒ 目标：玩家｜需选择；动作：由目标玩家自选牺牲 1 个「角色」，范围 任意。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ054_1_TargetPlayerSacrificesCharacter` | JZ054_1_TargetPlayerSacrificesCharacter |
| `Timing` | `EffectTiming.OnSorceryCast` | 事务卡打出结算 |
| `Forced` | `true` | 是 |
| `Condition` | `EffectCondition{Predicate=Always}` | 恒真（Always，无前提） |
| `Duration` | `瞬时` | 瞬时 |
| `Target` | `TargetSpec{Kind=TargetKind.Player, NeedsSelection=true}` | 玩家｜需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.SacrificeChoice, Args=[角色, 目标玩家, 任意]}]` | 由目标玩家自选牺牲 1 个「角色」，范围 任意 |
| `PlayTiming` | `PlayTiming.Response` | 响应（快速时机） |

**脚本内嵌 CardText（仅对照，不作依据）**：快速行动：目标玩家牺牲一个角色。

**脚本内 FaqNote（仅对照）**：由被指定的玩家**自己**选择牺牲哪个角色；他没有角色时什么都不付出（效果不报错）。

## `JZ055_chuanqiluomu` · 传奇落幕

`JZ055_chuanqiluomu.cs`　｜　事务 / 命运 / 费用 2 / 防御 -1

**卡级声明**：`TargetRules` = 目标规则：选取 角色 / 模板有独有标识（UniqueField）；不是构筑“唯一”

### 1. `JZ055_2_DestroyUnique`

**脚本口径中文**：事务卡打出结算 ⇒ 声明：不可响应；目标：角色｜限制：模板有独有标识（UniqueField）；不是构筑“唯一”｜可含自身｜需选择；动作：消灭目标。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ055_2_DestroyUnique` | JZ055_2_DestroyUnique |
| `Timing` | `EffectTiming.OnSorceryCast` | 事务卡打出结算 |
| `Target` | `TargetSpec{Kind=TargetKind.Character, NeedsSelection=true, CanTargetSelf=true, Restrictions=[TargetRestriction.UniqueCard]}` | 角色｜限制：模板有独有标识（UniqueField）；不是构筑“唯一”｜可含自身｜需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.Destroy}]` | 消灭目标 |
| `PlayTiming` | `PlayTiming.Response` | 响应（快速时机） |
| `CannotBeRespondedTo` | `true` | 是 |

**脚本内嵌 CardText（仅对照，不作依据）**：传奇落幕不能被响应。快速行动：消灭目标独有角色。

## `JZ056_wangzhezhiye` · 亡者之夜

`JZ056_wangzhezhiye.cs`　｜　附属 / 仪式 / 费用 2 / 防御 -1

**卡级声明**：`TargetRules` = 目标规则：选取 秘社 / 本方

### 1. `JZ056_1_ChooseUndeadCategory`

**脚本口径中文**：进场触发（自身进场）（未写 Forced ⇒ 非强制，排序窗可整体放弃） ⇒ 动作：记住子类别「食尸鬼,行尸,骷髅」。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ056_1_ChooseUndeadCategory` | JZ056_1_ChooseUndeadCategory |
| `Timing` | `EffectTiming.EnterTrigger` | 进场触发（自身进场） |
| `Scope` | `ZoneScope.AttachTarget` | 结附宿主 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.RememberSubCategory, Args=[食尸鬼,行尸,骷髅]}]` | 记住子类别「食尸鬼,行尸,骷髅」 |

**脚本内嵌 CardText（仅对照，不作依据）**：进场触发：选择食尸鬼、行尸或骷髅类别。

### 2. `JZ056_2_ChosenCategoryDefense`

**脚本口径中文**：持续：生效区：结附宿主；授予 属性「先手势力」 +1、属性「防御」 +1；声明：光环：场上所有本方角色，不含源卡自身，子类别 $已选类别。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ056_2_ChosenCategoryDefense` | JZ056_2_ChosenCategoryDefense |
| `Timing` | `EffectTiming.Continuous` | 持续 |
| `Scope` | `ZoneScope.AttachTarget` | 结附宿主 |
| `ContinuousGrants` | `[EffectGrant{Kind=Attribute, Value=先手势力, Amount=1}, EffectGrant{Kind=Attribute, Value=防御, Amount=1}]` | 属性「先手势力」 +1；属性「防御」 +1 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `IsAura` | `true` | 是 |
| `AuraKeyByEffect` | `true` | 是 |
| `AuraFilterSubCategory` | `$已选类别` | $已选类别 |

**脚本内嵌 CardText（仅对照，不作依据）**：持续：你所选择的类别之本方角色获得［白星］和+1防御力。

### 3. `JZ056_3_GraveyardCategoryTrauma`

**脚本口径中文**：持续：生效区：结附宿主；授予 属性「战斗」 +1、属性「创伤」 +1；声明：光环：场上所有本方角色，不含源卡自身，子类别 $已选类别。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ056_3_GraveyardCategoryTrauma` | JZ056_3_GraveyardCategoryTrauma |
| `Timing` | `EffectTiming.Continuous` | 持续 |
| `Scope` | `ZoneScope.AttachTarget` | 结附宿主 |
| `ContinuousGrants` | `[EffectGrant{Kind=Attribute, Value=战斗, Amount=1}, EffectGrant{Kind=Attribute, Value=创伤, Amount=1}]` | 属性「战斗」 +1；属性「创伤」 +1 |
| `PrereqSpec` | `ContinuousPrereqSpec{Kind=PrereqKind.GraveyardAtLeast, Amount=7}` | 前提：墓地至少 N 张 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `IsAura` | `true` | 是 |
| `AuraKeyByEffect` | `true` | 是 |
| `AuraFilterSubCategory` | `$已选类别` | $已选类别 |

**脚本内嵌 CardText（仅对照，不作依据）**：若你的墓地中有七张或更多牌，则这些角色再获得［黑刀］和创伤1。

## `JZ057_kulouwenshen` · 骷髅纹身

`JZ057_kulouwenshen.cs`　｜　附属 / 纹身 / 费用 1 / 防御 -1

**卡级声明**：`TargetRules` = 目标规则：选取 角色 / 当前子类别含Param / 人类

### 1. `JZ057_1_GrantDefenseAndUndeadSkull`

**脚本口径中文**：持续：前提「常驻」；生效区：结附宿主；授予 属性「防御」 +1、子类别「不死生物」、子类别「骷髅」；持续内容原文「+1防御力，且额外具有不死生物和骷髅类别」。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ057_1_GrantDefenseAndUndeadSkull` | JZ057_1_GrantDefenseAndUndeadSkull |
| `Timing` | `EffectTiming.Continuous` | 持续 |
| `Scope` | `ZoneScope.AttachTarget` | 结附宿主 |
| `Duration` | `常驻` | 常驻 |
| `ContinuousPrereq` | `常驻` | 常驻 |
| `ContinuousEffect` | `+1防御力，且额外具有不死生物和骷髅类别` | +1防御力，且额外具有不死生物和骷髅类别 |
| `ContinuousGrants` | `[EffectGrant{Kind=Attribute, Value=防御, Amount=1}, EffectGrant{Kind=SubCategory, Value=不死生物, Amount=1}, EffectGrant{Kind=SubCategory, Value=骷髅, Amount=1}]` | 属性「防御」 +1；子类别「不死生物」；子类别「骷髅」 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `GrantToHost` | `true` | 是 |

**脚本内嵌 CardText（仅对照，不作依据）**：持续：受此结附的角色获得 +1防御力，且额外具有不死生物和骷髅类别。

**脚本内 FaqNote（仅对照）**：授予落在**宿主**身上：防御 +1、类别追加「不死生物」「骷髅」（两个独立类别，不是一条复合词）。

### 2. `JZ057_2_SacrificeUndeadMillTwo`

**脚本口径中文**：行动：附属激活能力［激活条件：横置本角色］ ⇒ 代价：牺牲一个子类别为「不死生物」、可选自身、只能正面角色，另付 1（`Cost` 字段）；目标：玩家｜需选择；动作：牌库顶 2 张进墓地；然后 抓 1 张牌〔可选；仅当 所牺牲角色具有类别=骷髅〕。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ057_2_SacrificeUndeadMillTwo` | JZ057_2_SacrificeUndeadMillTwo |
| `Timing` | `EffectTiming.AttachmentActivated` | 附属激活能力 |
| `Forced` | `false` | 否 |
| `Condition` | `EffectCondition{Predicate=Always}` | 恒真（Always，无前提） |
| `ActivateWindow` | `行动` | 行动 |
| `ActivateCondition` | `横置本角色` | 横置本角色 |
| `Duration` | `瞬时` | 瞬时 |
| `SacrificeCost` | `SacrificeCostSpec{SubCategories=[不死生物], ExcludeSource=false, AllowCovert=false}` | 牺牲一个子类别为「不死生物」、可选自身、只能正面角色 |
| `Cost` | `1` | 1 |
| `Target` | `TargetSpec{Kind=TargetKind.Player, NeedsSelection=true}` | 玩家｜需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.MillTopToGraveyard, Args=[2, 目标玩家]}, EffectAction{Verb=ActionVerb.Draw, Args=[1], Optional=true, RequirePredicate=所牺牲角色具有类别, Requi …` | 牌库顶 2 张进墓地；抓 1 张牌〔可选；仅当 所牺牲角色具有类别=骷髅〕 |

**脚本内嵌 CardText（仅对照，不作依据）**：行动1，横置，牺牲一个不死生物角色：将目标玩家牌库顶的两张牌置于其墓地。

**脚本内 FaqNote（仅对照）**：代价＝横置本纹身、支付 1、牺牲一个不死生物角色；收益＝指定玩家磨两张；若牺牲的那个是骷髅角色，还可以再抓一张（是否抓由你决定）。

## `JZ058_emengcanxiang` · 噩梦残像

`JZ058_emengcanxiang.cs`　｜　角色 / 梦魇 / 费用 0 / 防御 1

### 1. `JZ058_1_LingTi`

**脚本口径中文**：持续：前提「常驻」；生效区：争夺区；授予 关键词「灵体」；持续内容原文「灵体」。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ058_1_LingTi` | JZ058_1_LingTi |
| `Timing` | `EffectTiming.Continuous` | 持续 |
| `Scope` | `ZoneScope.AreaZone` | 争夺区 |
| `Duration` | `常驻` | 常驻 |
| `ContinuousPrereq` | `常驻` | 常驻 |
| `ContinuousEffect` | `灵体` | 灵体 |
| `ContinuousGrants` | `[EffectGrant{Kind=Keyword, Value=灵体, Amount=1}]` | 关键词「灵体」 |

**脚本内嵌 CardText（仅对照，不作依据）**：灵体

### 2. `JZ058_2_Curb1`

**脚本口径中文**：现身触发（自身翻正面）（可选：可不发动） ⇒ 动作：遏制 1（对象 对手）。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ058_2_Curb1` | JZ058_2_Curb1 |
| `Timing` | `EffectTiming.UncoverTrigger` | 现身触发（自身翻正面） |
| `Forced` | `false` | 否 |
| `Condition` | `EffectCondition{Predicate=Always}` | 恒真（Always，无前提） |
| `Duration` | `瞬时` | 瞬时 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.Curb, Args=[1, 对手]}]` | 遏制 1（对象 对手） |

**脚本内嵌 CardText（仅对照，不作依据）**：现身触发：遏制1。

**脚本内 FaqNote（仅对照）**：遏制由**对手**承受：移除对手 1 个势力标志，没有标志则对手牺牲一个角色。

## `JZ059_hairenjibianti` · 骇人畸变体

`JZ059_hairenjibianti.cs`　｜　角色 / 人类·宿主 / 费用 2 / 防御 1

### 1. `JZ059_1_TraumaOnDeath`

**脚本口径中文**：当任意卡死亡时（可选：可不发动） ⇒ 门禁：事件卡须为本卡自身；目标：角色｜可含自身｜需选择；动作：对目标造成 1 点创伤。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ059_1_TraumaOnDeath` | JZ059_1_TraumaOnDeath |
| `Timing` | `EffectTiming.OnCardDied` | 当任意卡死亡时 |
| `Forced` | `false` | 否 |
| `Condition` | `EffectCondition{Predicate=Always}` | 恒真（Always，无前提） |
| `Duration` | `瞬时` | 瞬时 |
| `EventCardMustBeSelf` | `true` | 是 |
| `Target` | `TargetSpec{Kind=TargetKind.Character, NeedsSelection=true, IsLocalZone=true, CanTargetSelf=true}` | 角色｜可含自身｜需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.DealDamage, Args=[1, 创伤]}]` | 对目标造成 1 点创伤 |

**脚本内嵌 CardText（仅对照，不作依据）**：死亡触发：对本地区的目标角色造成1点创伤。

**核对提示（启发式，仅供定位）**：
- 卡文写『本地区』但脚本里没找到本地区约束（IsLocalZone / 目标 LocalZone / 参数『本地区』/ 事件卡同地区 都没有）

**脚本内 FaqNote（仅对照）**：造成的是**创伤**不是伤害（「防止伤害」拦不住）；本地区没有其他角色时无合法目标、不收集。

## `JZ060_shikongsuzhu` · 失控宿主

`JZ060_shikongsuzhu.cs`　｜　角色 / 人类·宿主 / 费用 2 / 防御 1

### 1. `JZ060_1_DeathSpawnNightmare`

**脚本口径中文**：当任意卡死亡时（可选：可不发动） ⇒ 门禁：事件卡须为本卡自身；动作：生成 Token「TK005_mengyan」 ×1（落点 目标地区）。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ060_1_DeathSpawnNightmare` | JZ060_1_DeathSpawnNightmare |
| `Timing` | `EffectTiming.OnCardDied` | 当任意卡死亡时 |
| `Forced` | `false` | 否 |
| `Condition` | `EffectCondition{Predicate=Always}` | 恒真（Always，无前提） |
| `Duration` | `瞬时` | 瞬时 |
| `EventCardMustBeSelf` | `true` | 是 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.GenerateToken, Args=[TK005_mengyan, 1, 目标地区]}]` | 生成 Token「TK005_mengyan」 ×1（落点 目标地区） |

**脚本内嵌 CardText（仅对照，不作依据）**：死亡触发：在本地区生成一个梦魇角色指示物。

**核对提示（启发式，仅供定位）**：
- 卡文写『本地区』但脚本里没找到本地区约束（IsLocalZone / 目标 LocalZone / 参数『本地区』/ 事件卡同地区 都没有）

**脚本内 FaqNote（仅对照）**：本角色死亡时，在**它死亡时所在的地区**生成一个梦魇角色指示物（指示物由控制者操控）。

## `JZ061_anyefangke` · 暗夜访客

`JZ061_anyefangke.cs`　｜　角色 / 人类·宿主 / 费用 2 / 防御 1

### 1. `JZ061_1_SearchAfterimageOnDeath`

**脚本口径中文**：当任意卡死亡时（可选：可不发动） ⇒ 门禁：事件卡须为本卡自身；动作：从牌库检索「名称:噩梦残像」→ 手牌（附加：展示）。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ061_1_SearchAfterimageOnDeath` | JZ061_1_SearchAfterimageOnDeath |
| `Timing` | `EffectTiming.OnCardDied` | 当任意卡死亡时 |
| `Forced` | `false` | 否 |
| `Condition` | `EffectCondition{Predicate=Always}` | 恒真（Always，无前提） |
| `Duration` | `瞬时` | 瞬时 |
| `EventCardMustBeSelf` | `true` | 是 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.Search, Args=[名称:噩梦残像, 手牌, 展示, , , , 1]}]` | 从牌库检索「名称:噩梦残像」→ 手牌（附加：展示） |

**脚本内嵌 CardText（仅对照，不作依据）**：死亡触发：从你的牌库中寻找一张名为噩梦残像的角色牌，展示该牌后置于你的手中，然后洗牌。

**脚本内 FaqNote（仅对照）**：只找卡名**完整等于**『噩梦残像』的那一张（不是「名字含噩梦残像」）；找完照常洗牌。

## `JZ062_huanjingzhijian` · 幻境之茧

`JZ062_huanjingzhijian.cs`　｜　角色 / 梦境 / 费用 3 / 防御 2

### 1. `JZ062_1_CannotMove`

**脚本口径中文**：持续：前提「常驻」；生效区：争夺区；持续内容原文「不能移动」；静止约束 未结附于角色时不能移动。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ062_1_CannotMove` | JZ062_1_CannotMove |
| `Timing` | `EffectTiming.Continuous` | 持续 |
| `Scope` | `ZoneScope.AreaZone` | 争夺区 |
| `Duration` | `常驻` | 常驻 |
| `ContinuousPrereq` | `常驻` | 常驻 |
| `ContinuousEffect` | `不能移动` | 不能移动 |
| `StaticEffects` | `[StaticEffect{Kind=StaticKind.CannotMoveWhileUnattached}]` | 未结附于角色时不能移动 |

**脚本内嵌 CardText（仅对照，不作依据）**：不能移动

### 2. `JZ062_2_EnterSearchPurpleNonHumanSealSelf`

**脚本口径中文**：进场触发（自身进场）（可选：可不发动） ⇒ 动作：从牌库检索「费用<=3;!子类别:人类;颜色:紫;类别:角色」→ 封印（附加：自身），检索范围 牌库。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ062_2_EnterSearchPurpleNonHumanSealSelf` | JZ062_2_EnterSearchPurpleNonHumanSealSelf |
| `Timing` | `EffectTiming.EnterTrigger` | 进场触发（自身进场） |
| `Forced` | `false` | 否 |
| `Duration` | `瞬时` | 瞬时 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.Search, Args=[费用<=3;!子类别:人类;颜色:紫;类别:角色, 封印, 自身, 牌库]}]` | 从牌库检索「费用<=3;!子类别:人类;颜色:紫;类别:角色」→ 封印（附加：自身），检索范围 牌库 |
| `RequireSourceVersionUnchanged` | `true` | 是 |

**脚本内嵌 CardText（仅对照，不作依据）**：进场触发：从你的牌库中寻找一张印刷费用小于或等于3费的非人类【紫】角色牌，将该牌封印在幻境之茧上，然后洗牌。

**脚本内 FaqNote（仅对照）**：进场时从牌库找一张费用≤3 的非人类【紫】角色牌封印在自己身上并洗牌；没有合法牌则只洗牌。

## `JZ063_shixiangshou` · 噬想兽

`JZ063_shixiangshou.cs`　｜　角色 / 相位怪物·异界 / 费用 3 / 防御 1

### 1. `JZ063_1_TapLocalEyes`

**脚本口径中文**：进场触发（自身进场）（未写 Forced ⇒ 非强制，排序窗可整体放弃） ⇒ 目标：角色｜筛选：实际图标:黑眼,白眼｜可含自身｜需选择；动作：横置目标。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ063_1_TapLocalEyes` | JZ063_1_TapLocalEyes |
| `Timing` | `EffectTiming.EnterTrigger` | 进场触发（自身进场） |
| `Target` | `TargetSpec{Kind=TargetKind.Character, NeedsSelection=true, CanTargetSelf=true, IsLocalZone=true, Filter=实际图标:黑眼,白眼}` | 角色｜筛选：实际图标:黑眼,白眼｜可含自身｜需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.Tap}]` | 横置目标 |

**脚本内嵌 CardText（仅对照，不作依据）**：进场触发：横置本地区上具有黑眼或白眼能力图标的目标角色。

**核对提示（启发式，仅供定位）**：
- 卡文写『本地区』但脚本里没找到本地区约束（IsLocalZone / 目标 LocalZone / 参数『本地区』/ 事件卡同地区 都没有）

### 2. `JZ063_2_PlayWhileSealed`

**脚本口径中文**：持续，声明：允许从「封印区」打出；本效果只许可自身打出。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ063_2_PlayWhileSealed` | JZ063_2_PlayWhileSealed |
| `Timing` | `EffectTiming.Continuous` | 持续 |
| `Scope` | `ZoneScope.SealedZone` | 封印区 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `Actions` | `[]` | （空） |
| `PlayPermissionZone` | `封印区` | 封印区 |
| `PlayPermissionSelfOnly` | `true` | 是 |

**脚本内嵌 CardText（仅对照，不作依据）**：持续：若噬想兽被封印中，你可以如同其在手上一样将其正面打出。

**核对提示（启发式，仅供定位）**：
- 卡文有『若…』但脚本既无 `Condition` 也无 `RequirePredicate` —— 前提可能没落地

## `JZ064_youlingjing` · 幽灵鲸

`JZ064_youlingjing.cs`　｜　角色 / 幽灵·鲸鱼 / 费用 5 / 防御 2

### 1. `JZ064_1_Spirit`

**脚本口径中文**：持续：前提「常驻」；生效区：争夺区；授予 关键词「灵体」；持续内容原文「灵体」。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ064_1_Spirit` | JZ064_1_Spirit |
| `Timing` | `EffectTiming.Continuous` | 持续 |
| `Scope` | `ZoneScope.AreaZone` | 争夺区 |
| `Duration` | `常驻` | 常驻 |
| `ContinuousPrereq` | `常驻` | 常驻 |
| `ContinuousEffect` | `灵体` | 灵体 |
| `ContinuousGrants` | `[EffectGrant{Kind=Keyword, Value=灵体, Amount=1}]` | 关键词「灵体」 |

**脚本内嵌 CardText（仅对照，不作依据）**：灵体

### 2. `JZ064_2_SelfTriggerOnOtherSpiritEnter`

**脚本口径中文**：进场触发（旁观他人进场）（可选：可不发动） ⇒ 门禁：事件卡筛选「关键字:灵体;类别:角色」，事件卡阵营：本方，事件卡不得为本卡；动作：从牌库底取 1 张入手。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ064_2_SelfTriggerOnOtherSpiritEnter` | JZ064_2_SelfTriggerOnOtherSpiritEnter |
| `Timing` | `EffectTiming.EnterTriggerOther` | 进场触发（旁观他人进场） |
| `Forced` | `false` | 否 |
| `Duration` | `瞬时` | 瞬时 |
| `EventCardFilter` | `关键字:灵体;类别:角色` | 关键字:灵体;类别:角色 |
| `EventCardRelation` | `本方` | 本方 |
| `EventCardExcludeSelf` | `true` | 是 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.DrawFromBottom, Args=[1, 自己]}]` | 从牌库底取 1 张入手 |

**脚本内嵌 CardText（仅对照，不作依据）**：触发：当另一个本方灵体角色进场时，将你牌库底的一张牌置于手中。

**脚本内 FaqNote（仅对照）**：别的本方灵体角色进场时，从牌库底拿一张牌进手（不触发抓牌相关效果）。

### 3. `JZ064_3_SelfTriggerOnOwnSpiritSealed`

**脚本口径中文**：当其他卡被封印时（可选：可不发动） ⇒ 声明：被封印的牌必须是灵体；门禁：事件卡筛选「类别:角色」，事件卡阵营：本方；动作：从牌库底取 1 张入手。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ064_3_SelfTriggerOnOwnSpiritSealed` | JZ064_3_SelfTriggerOnOwnSpiritSealed |
| `Timing` | `EffectTiming.OnSealedOther` | 当其他卡被封印时 |
| `Forced` | `false` | 否 |
| `Duration` | `瞬时` | 瞬时 |
| `EventCardFilter` | `类别:角色` | 类别:角色 |
| `EventCardRelation` | `本方` | 本方 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.DrawFromBottom, Args=[1, 自己]}]` | 从牌库底取 1 张入手 |
| `ObserveSelfSealOnField` | `true` | 是 |
| `SealedCardMustBeSpirit` | `true` | 是 |

**脚本内嵌 CardText（仅对照，不作依据）**：触发：当一张本方灵体角色牌被封印时，将你牌库底的一张牌置于手中。

**脚本内 FaqNote（仅对照）**：本方灵体角色牌被封印时，从牌库底拿一张牌进手。封印解除（离场/赢取地区送库底）不算。

## `JZ065_gelitehehansaier` · 葛丽特和汉塞尔

`JZ065_gelitehehansaier.cs`　｜　角色 / 人类·宿主 / 费用 1 / 防御 1 / 子卡名「恐惧双子」

### 1. `JZ065_1_TransformWhenThreeSealed`

**脚本口径中文**：状态条件（持续判定）（强制） ⇒ 动作：自身 转化为另一面。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ065_1_TransformWhenThreeSealed` | JZ065_1_TransformWhenThreeSealed |
| `Timing` | `EffectTiming.StateCondition` | 状态条件（持续判定） |
| `Forced` | `true` | 是 |
| `Condition` | `EffectCondition{Predicate=SealedAtLeast, Param=3}` | 谓词 SealedAtLeast（3） |
| `Duration` | `瞬时` | 瞬时 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.TransformCard, Args=[自身]}]` | 自身 转化为另一面 |

**脚本内嵌 CardText（仅对照，不作依据）**：强制触发：当葛丽特和汉塞尔封印着三张或更多牌时，转变。

**脚本内 FaqNote（仅对照）**：局面收尾时重算：此卡上封印的牌数一旦达到 3 张就**强制**转变为 ZHJZ065（同一实例，封印关系与卡上标志全部保留）；每局只触发一次。

## `JZ066_chenmiandehailatemiwosen` · 沉眠的海拉忒密沃森

`JZ066_chenmiandehailatemiwosen.cs`　｜　角色 / 梦魇·海怪·异界 / 费用 7 / 防御 5 / 子卡名「沉沦者最终归宿」

### 1. 关键词「屏障」　`JZ066_1_Barrier`

- **来源**：`KeywordEffects.Barrier()`
- **语义**：屏障：对手须先处理该角色才能指定其背后的目标
- **脚本内嵌卡文（仅对照）**：屏障

### 2. `JZ066_2_BlockDrawOutsideDrawStep`

**脚本口径中文**：静止/常驻：静止约束 只在抓牌步骤能抓牌（不影响『不计抓牌』的取牌）。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ066_2_BlockDrawOutsideDrawStep` | JZ066_2_BlockDrawOutsideDrawStep |
| `Timing` | `EffectTiming.Static` | 静止/常驻规则 |
| `Duration` | `常驻` | 常驻 |
| `StaticEffects` | `[StaticEffect{Kind=StaticKind.BlockDrawOutsideDrawStep}]` | 只在抓牌步骤能抓牌（不影响『不计抓牌』的取牌） |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |

**脚本内嵌 CardText（仅对照，不作依据）**：持续：所有玩家在非抓牌步骤不能抓牌。

**脚本内 FaqNote（仅对照）**：仅在本卡正面处于争夺区时生效；双方牌库顶/底抓牌都受限，不影响不计抓牌的取牌。

### 3. `JZ066_3_SealAfterEnteringGraveyard`

**脚本口径中文**：当任意卡进入墓地时（可选：可不发动） ⇒ 声明：需选地区目标；地区目标须为「水域」；门禁：事件卡须为本卡自身；目标：地区｜需选择｜全部地区；动作：把「自身」封印到「目标地区」。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ066_3_SealAfterEnteringGraveyard` | JZ066_3_SealAfterEnteringGraveyard |
| `Timing` | `EffectTiming.OnEnterGraveyard` | 当任意卡进入墓地时 |
| `Forced` | `false` | 否 |
| `Condition` | `EffectCondition{Predicate=资产区有, Param=颜色:紫}` | 谓词 资产区有（颜色:紫） |
| `Scope` | `ZoneScope.Graveyard` | 墓地 |
| `Duration` | `瞬时` | 瞬时 |
| `EventCardMustBeSelf` | `true` | 是 |
| `Target` | `TargetSpec{Kind=TargetKind.Area, NeedsSelection=true, AllAreas=true}` | 地区｜需选择｜全部地区 |
| `Actions` | `[EffectAction{Verb=ActionVerb.Seal, Args=[自身, 目标地区]}]` | 把「自身」封印到「目标地区」 |
| `NeedsAreaTarget` | `true` | 是 |
| `AreaTargetSubCategory` | `水域` | 水域 |
| `RequireSourceVersionUnchanged` | `true` | 是 |

**脚本内嵌 CardText（仅对照，不作依据）**：触发：当沉眠的海拉忒密沃森从任何区域进入墓地时，若你的资产区具有【紫】，你可以将其封印在目标水域地区。

**脚本内 FaqNote（仅对照）**：用户 2026-11-12 裁定：先进入墓地，再产生可选触发并选择水域地区；进入墓地事件照常发生。本卡正常打出不受水域限制；结算前来源离开墓地则失效。

### 4. `JZ066_4_SealingAreaSkipsInvestigation`

**脚本口径中文**：静止/常驻：生效区：封印区；静止约束 直接封印于地区时该地区略过指定对抗（调查）。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ066_4_SealingAreaSkipsInvestigation` | JZ066_4_SealingAreaSkipsInvestigation |
| `Timing` | `EffectTiming.Static` | 静止/常驻规则 |
| `Scope` | `ZoneScope.SealedZone` | 封印区 |
| `Duration` | `常驻` | 常驻 |
| `StaticEffects` | `[StaticEffect{Kind=StaticKind.SkipSealingAreaCombat, Param=调查}]` | 直接封印于地区时该地区略过指定对抗（调查） |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |

**脚本内嵌 CardText（仅对照，不作依据）**：封印持续：封印着沉眠的海拉忒密沃森的地区略过调查对抗。

**脚本内 FaqNote（仅对照）**：只作用于直接封印本卡的地区；封印于该地区中的角色不算。离开封印区立即失效。

## `JZ067_shiyi` · 失忆

`JZ067_shiyi.cs`　｜　事务 / 突发状况 / 费用 1 / 防御 -1

### 1. `JZ067_1_RandomTopPredict`

**脚本口径中文**：事务卡打出结算 ⇒ 目标：玩家｜需选择；动作：随机处置目标玩家的手牌 → 展示置顶；然后 预测 2；然后 洗牌（目标玩家）〔可选；仅当 AllySubCategoryCountAtLeast=梦魇,1〕。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ067_1_RandomTopPredict` | JZ067_1_RandomTopPredict |
| `Timing` | `EffectTiming.OnSorceryCast` | 事务卡打出结算 |
| `Target` | `TargetSpec{Kind=TargetKind.Player, NeedsSelection=true}` | 玩家｜需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.RandomHandDisposition, Args=[目标玩家, 展示置顶]}, EffectAction{Verb=ActionVerb.Predict, Args=[2]}, EffectAction{Verb=ActionVerb.Shuffle,  …` | 随机处置目标玩家的手牌 → 展示置顶；预测 2；洗牌（目标玩家）〔可选；仅当 AllySubCategoryCountAtLeast=梦魇,1〕 |

**脚本内嵌 CardText（仅对照，不作依据）**：行动：目标玩家随机选择一张手牌，展示该牌并将其置于拥有者牌库顶。预测2。若你操控梦魇角色，你可以令该玩家洗牌。

## `JZ068_qianxingfujizhe` · 潜行伏击者

`JZ068_qianxingfujizhe.cs`　｜　角色 / 人类·宿主 / 费用 2 / 防御 1

### 1. 关键词「隐匿」　`JZ068_1_Stealth`

- **来源**：`KeywordEffects.Stealth()`
- **语义**：隐匿：封住『从手牌付费正面打出到争夺区』，仍可秘密派遣
- **脚本内嵌卡文（仅对照）**：隐匿

### 2. 关键词「非资产」　`JZ068_2_NonAsset`

- **来源**：`KeywordEffects.NonAsset()`
- **语义**：非资产：不占资产区、不提供资产
- **脚本内嵌卡文（仅对照）**：非资产

### 3. `JZ068_3_Inspected`

**脚本口径中文**：当任意卡被检视时（未写 Forced ⇒ 非强制，排序窗可整体放弃） ⇒ 门禁：事件卡须为本卡自身，触发时本卡朝向：本卡须为暗藏者（背面）；动作：每位玩家各选一张（来源区 争夺区；筛选 类别:角色;朝向:正面；必须；处置 创伤:1；地区范围 目标地区；决策者 触发事件玩家）。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ068_3_Inspected` | JZ068_3_Inspected |
| `Timing` | `EffectTiming.OnInspected` | 当任意卡被检视时 |
| `EventCardMustBeSelf` | `true` | 是 |
| `EventFaceDownOnly` | `true` | 是 |
| `EventCausedByEnemy` | `true` | 是 |
| `TriggerCovertMode` | `CovertTriggerMode.CovertOnly` | 本卡须暗藏者 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.EachPlayerPick, Args=[争夺区, 类别:角色;朝向:正面, 必须, 创伤:1, 目标地区, , 触发事件玩家]}]` | 每位玩家各选一张（来源区 争夺区；筛选 类别:角色;朝向:正面；必须；处置 创伤:1；地区范围 目标地区；决策者 触发事件玩家） |

**脚本内嵌 CardText（仅对照，不作依据）**：触发：当潜行伏击者在暗藏者状态被敌方玩家检视或消灭时，该玩家选择本地区中其所操控的一个角色，潜行伏击者对该角色造成1点创伤。

**核对提示（启发式，仅供定位）**：
- 卡文写『敌方』但脚本既没有 `EventCardRelation="敌方"` 也没有敌方目标限制（启发式，可能误报）
- 卡文写『本地区』但脚本里没找到本地区约束（IsLocalZone / 目标 LocalZone / 参数『本地区』/ 事件卡同地区 都没有）

### 4. `JZ068_4_Destroyed`

**脚本口径中文**：当任意卡被消灭时（未写 Forced ⇒ 非强制，排序窗可整体放弃） ⇒ 门禁：事件卡须为本卡自身，触发时本卡朝向：本卡须为暗藏者（背面）；动作：每位玩家各选一张（来源区 争夺区；筛选 类别:角色;朝向:正面；必须；处置 创伤:1；地区范围 目标地区；决策者 触发事件玩家）。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ068_4_Destroyed` | JZ068_4_Destroyed |
| `Timing` | `EffectTiming.OnDestroyed` | 当任意卡被消灭时 |
| `EventCardMustBeSelf` | `true` | 是 |
| `EventFaceDownOnly` | `true` | 是 |
| `EventCausedByEnemy` | `true` | 是 |
| `TriggerCovertMode` | `CovertTriggerMode.CovertOnly` | 本卡须暗藏者 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.EachPlayerPick, Args=[争夺区, 类别:角色;朝向:正面, 必须, 创伤:1, 目标地区, , 触发事件玩家]}]` | 每位玩家各选一张（来源区 争夺区；筛选 类别:角色;朝向:正面；必须；处置 创伤:1；地区范围 目标地区；决策者 触发事件玩家） |

**脚本内嵌 CardText（仅对照，不作依据）**：触发：当潜行伏击者在暗藏者状态被敌方玩家检视或消灭时，该玩家选择本地区中其所操控的一个角色，潜行伏击者对该角色造成1点创伤。

**核对提示（启发式，仅供定位）**：
- 卡文写『敌方』但脚本既没有 `EventCardRelation="敌方"` 也没有敌方目标限制（启发式，可能误报）
- 卡文写『本地区』但脚本里没找到本地区约束（IsLocalZone / 目标 LocalZone / 参数『本地区』/ 事件卡同地区 都没有）

> **脚本注释自述的缺口**（作者在文件头写的，未逐条核）：
> - 本文件只实现**前缀两行**（JZ068-1/2），零新原语：
> - JZ068-3（暗藏者被检视/消灭 → **由该玩家**选本地区其操控的一个角色 → 造成 1 点创伤）本文件未写，
> - 台账留 ⬜ 待评估：决策窗推给谁有现成口径（`ChoiceSeatRules.RoleOf`），但"被检视"这个事件

## `JZ069_shikongderenchao` · 失控的人潮

`JZ069_shikongderenchao.cs`　｜　角色 / 人类 / 费用 3 / 防御 1

### 1. 关键词「公开」　`JZ069_1_Public`

- **来源**：`KeywordEffects.Public()`
- **语义**：公开：手牌区持续，不能用于秘密派遣（只能正面打出）
- **脚本内嵌卡文（仅对照）**：公开

### 2. 关键词「非资产」　`JZ069_2_NonAsset`

- **来源**：`KeywordEffects.NonAsset()`
- **语义**：非资产：不占资产区、不提供资产
- **脚本内嵌卡文（仅对照）**：非资产

### 3. `JZ069_3_CurbLocalHumans`

**脚本口径中文**：进场触发（自身进场）（未写 Forced ⇒ 非强制，排序窗可整体放弃） ⇒ 动作：遏制 $X（对象 对手）。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ069_3_CurbLocalHumans` | JZ069_3_CurbLocalHumans |
| `Timing` | `EffectTiming.EnterTrigger` | 进场触发（自身进场） |
| `Duration` | `瞬时` | 瞬时 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.Curb, Args=[$X, 对手]}]` | 遏制 $X（对象 对手） |
| `ValueExpr` | `计数:区域:争夺区:角色:双方:人类:本地区` | 计数:区域:争夺区:角色:双方:人类:本地区 |

**脚本内嵌 CardText（仅对照，不作依据）**：进场触发：遏制X，X等于本地区人类角色数量之和。

**核对提示（启发式，仅供定位）**：
- 卡文写『本地区』但脚本里没找到本地区约束（IsLocalZone / 目标 LocalZone / 参数『本地区』/ 事件卡同地区 都没有）

**脚本内 FaqNote（仅对照）**：数本地区双方正面人类角色，包含本卡；其他地区与暗藏者不计。X=0 沿用既有数量型门禁。

## `JZ070_fulangxisike` · 弗朗西斯科

`JZ070_fulangxisike.cs`　｜　角色 / 人类·纹身师 / 费用 4 / 防御 1 / 子卡名「“魅影”纹身店主」

### 1. `JZ070_1_TattooScaling`

**脚本口径中文**：持续：生效区：争夺区；授予 属性「调查」 +1、属性「防御」 +1。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ070_1_TattooScaling` | JZ070_1_TattooScaling |
| `Timing` | `EffectTiming.Continuous` | 持续 |
| `Scope` | `ZoneScope.AreaZone` | 争夺区 |
| `ContinuousGrants` | `[EffectGrant{Kind=Attribute, Value=调查, Amount=1}, EffectGrant{Kind=Attribute, Value=防御, Amount=1}]` | 属性「调查」 +1；属性「防御」 +1 |
| `PrereqSpec` | `ContinuousPrereqSpec{ScaleExpr=计数:结附附属:纹身:自身}` | 前提： |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |

**脚本内嵌 CardText（仅对照，不作依据）**：持续：在其上每结附一个纹身，弗朗西斯科就获得［黑眼］和+1防御力。

### 2. `JZ070_2_SearchTattoo`

**脚本口径中文**：快速行动：角色激活能力［激活条件：横置本角色］ ⇒ 代价：另付 1（`Cost` 字段）；目标：角色｜限制：须在本地区、当前子类别含「人类」｜参数：人类｜可含自身；动作：从牌库检索「类别:附属;子类别:纹身」→ 结附，检索范围 牌库或墓地。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ070_2_SearchTattoo` | JZ070_2_SearchTattoo |
| `Timing` | `EffectTiming.CharacterActivated` | 角色激活能力 |
| `ActivateWindow` | `快速行动` | 快速行动 |
| `ActivateCondition` | `横置本角色` | 横置本角色 |
| `Cost` | `1` | 1 |
| `Target` | `TargetSpec{Kind=TargetKind.Character, CanTargetSelf=true, Restrictions=[TargetRestriction.LocalZone, TargetRestriction.CurrentSubCategory], Param=人类}` | 角色｜限制：须在本地区、当前子类别含「人类」｜参数：人类｜可含自身 |
| `Actions` | `[EffectAction{Verb=ActionVerb.Search, Args=[类别:附属;子类别:纹身, 结附, , 牌库或墓地]}]` | 从牌库检索「类别:附属;子类别:纹身」→ 结附，检索范围 牌库或墓地 |

**脚本内嵌 CardText（仅对照，不作依据）**：快速行动1，横置：从你的牌库或墓地中寻找一张纹身附属牌，将其结附于本地区的目标人类角色上，然后若从牌库寻找过牌则洗牌。

**核对提示（启发式，仅供定位）**：
- 卡文有『若…』但脚本既无 `Condition` 也无 `RequirePredicate` —— 前提可能没落地

## `JZ071_tuyumenzhenzhizi` · 土御门真知子

`JZ071_tuyumenzhenzhizi.cs`　｜　角色 / 人类·阴阳师 / 费用 5 / 防御 2 / 子卡名「南柯一梦」

### 1. `JZ071_1_ShikigamiDiscount`

**脚本口径中文**：持续：生效区：争夺区；声明：费用修正：减 1，筛选「类别:角色;子类别:式神」，作用于「打出」。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ071_1_ShikigamiDiscount` | JZ071_1_ShikigamiDiscount |
| `Timing` | `EffectTiming.Continuous` | 持续 |
| `Scope` | `ZoneScope.AreaZone` | 争夺区 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `ContinuousCostMod` | `ContinuousCostModSpec{Amount=1, Filter=类别:角色;子类别:式神, CostScope=打出}` | ContinuousCostModSpec(Amount=1，Filter=类别:角色;子类别:式神，CostScope=打出) |

**脚本内嵌 CardText（仅对照，不作依据）**：持续：你所打出的式神角色牌，其所需费用减少1。

### 2. `JZ071_2_SelfPredictAndSeal`

**脚本口径中文**：进场触发（自身进场）（未写 Forced ⇒ 非强制，排序窗可整体放弃） ⇒ 目标：角色｜限制：当前子类别含「阴阳师」｜参数：阴阳师｜可含自身；动作：预测 3；然后 把「牌库顶」封印到「目标」〔『然后』（依赖前一步成功）〕。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ071_2_SelfPredictAndSeal` | JZ071_2_SelfPredictAndSeal |
| `Timing` | `EffectTiming.EnterTrigger` | 进场触发（自身进场） |
| `Scope` | `ZoneScope.AreaZone` | 争夺区 |
| `EventCardExcludeSelf` | `false` | 否 |
| `Target` | `TargetSpec{Kind=TargetKind.Character, CanTargetSelf=true, Restrictions=[TargetRestriction.CurrentSubCategory], Param=阴阳师}` | 角色｜限制：当前子类别含「阴阳师」｜参数：阴阳师｜可含自身 |
| `Actions` | `[EffectAction{Verb=ActionVerb.Predict, Args=[3]}, EffectAction{Verb=ActionVerb.Seal, Args=[牌库顶, 目标], ThenDependent=true}]` | 预测 3；把「牌库顶」封印到「目标」〔『然后』（依赖前一步成功）〕 |

**脚本内嵌 CardText（仅对照，不作依据）**：触发：当土御门真知子或本方式神角色进场时，预测3，然后将你的牌库顶牌封印在目标阴阳师上。

### 3. `JZ071_3_ShikigamiPredictAndSeal`

**脚本口径中文**：进场触发（旁观他人进场）（未写 Forced ⇒ 非强制，排序窗可整体放弃） ⇒ 门禁：事件卡筛选「类别:角色;子类别:式神」，事件卡阵营：本方，事件卡不得为本卡；目标：角色｜限制：当前子类别含「阴阳师」｜参数：阴阳师｜可含自身；动作：预测 3；然后 把「牌库顶」封印到「目标」〔『然后』（依赖前一步成功）〕。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ071_3_ShikigamiPredictAndSeal` | JZ071_3_ShikigamiPredictAndSeal |
| `Timing` | `EffectTiming.EnterTriggerOther` | 进场触发（旁观他人进场） |
| `Scope` | `ZoneScope.AreaZone` | 争夺区 |
| `EventCardFilter` | `类别:角色;子类别:式神` | 类别:角色;子类别:式神 |
| `EventCardRelation` | `本方` | 本方 |
| `EventCardExcludeSelf` | `true` | 是 |
| `Target` | `TargetSpec{Kind=TargetKind.Character, CanTargetSelf=true, Restrictions=[TargetRestriction.CurrentSubCategory], Param=阴阳师}` | 角色｜限制：当前子类别含「阴阳师」｜参数：阴阳师｜可含自身 |
| `Actions` | `[EffectAction{Verb=ActionVerb.Predict, Args=[3]}, EffectAction{Verb=ActionVerb.Seal, Args=[牌库顶, 目标], ThenDependent=true}]` | 预测 3；把「牌库顶」封印到「目标」〔『然后』（依赖前一步成功）〕 |

**脚本内嵌 CardText（仅对照，不作依据）**：触发：当土御门真知子或本方式神角色进场时，预测3，然后将你的牌库顶牌封印在目标阴阳师上。

## `JZ072_daoheshenshetongzi` · 稻荷神社童子

`JZ072_daoheshenshetongzi.cs`　｜　角色、附属 / 式神 / 费用 2 / 防御 1

**卡级声明**：`TargetRules` = 目标规则：选取 地区

### 1. 关键词「公开」　`JZ072_1_Public`

- **来源**：`KeywordEffects.Public()`
- **语义**：公开：手牌区持续，不能用于秘密派遣（只能正面打出）
- **脚本内嵌卡文（仅对照）**：公开

### 2. `JZ072_2_CannotMove`

**脚本口径中文**：持续：前提「常驻」；生效区：争夺区；持续内容原文「不能移动」；静止约束 未结附于角色时不能移动。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ072_2_CannotMove` | JZ072_2_CannotMove |
| `Timing` | `EffectTiming.Continuous` | 持续 |
| `Scope` | `ZoneScope.AreaZone` | 争夺区 |
| `Duration` | `常驻` | 常驻 |
| `ContinuousPrereq` | `常驻` | 常驻 |
| `ContinuousEffect` | `不能移动` | 不能移动 |
| `StaticEffects` | `[StaticEffect{Kind=StaticKind.CannotMoveWhileUnattached}]` | 未结附于角色时不能移动 |

**脚本内嵌 CardText（仅对照，不作依据）**：不能移动

### 3. 关键词「护卫」　`JZ072_3_Guard1`

- **来源**：`KeywordEffects.Guard(1)`
- **语义**：护卫 N：对手分配战斗伤害必须先给它分满 N 点
- **参数**：1
- **脚本内嵌卡文（仅对照）**：护卫1

### 4. `JZ072_4_ShrineCombat`

**脚本口径中文**：持续：生效区：结附宿主；授予 属性「战斗」 +1。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ072_4_ShrineCombat` | JZ072_4_ShrineCombat |
| `Timing` | `EffectTiming.Continuous` | 持续 |
| `Scope` | `ZoneScope.AttachTarget` | 结附宿主 |
| `ContinuousGrants` | `[EffectGrant{Kind=Attribute, Value=战斗, Amount=1}]` | 属性「战斗」 +1 |
| `PrereqSpec` | `ContinuousPrereqSpec{Kind=PrereqKind.LocalAreaHasAttachmentSubCategory, Param=神社}` | 前提：本地区有指定子类别的附属（神社） |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |

**脚本内嵌 CardText（仅对照，不作依据）**：持续：若所结附的地区有神社附属，则稻荷神社童子获得［黑刀］。

### 5. `JZ072_5_BlockOwnDeckSearch`

**脚本口径中文**：持续：生效区：结附宿主；静止约束 不能从自己的牌库寻找牌。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ072_5_BlockOwnDeckSearch` | JZ072_5_BlockOwnDeckSearch |
| `Timing` | `EffectTiming.Continuous` | 持续 |
| `Scope` | `ZoneScope.AttachTarget` | 结附宿主 |
| `StaticEffects` | `[StaticEffect{Kind=StaticKind.BlockOwnDeckSearch}]` | 不能从自己的牌库寻找牌 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |

**脚本内嵌 CardText（仅对照，不作依据）**：持续：双方玩家都不能从自己的牌库寻找牌。

> **脚本注释自述的缺口**（作者在文件头写的，未逐条核）：
> - 本文件实现**前缀三行**（JZ072-1/2/3），零新原语：

## `JZ073_daozushen` · 道祖神

`JZ073_daozushen.cs`　｜　角色、附属 / 设施·式神 / 费用 3 / 防御 -1

**卡级声明**：`TargetRules` = 目标规则：选取 地区

### 1. `JZ073_3_DenyBarrier`

**脚本口径中文**：行动：附属激活能力［激活条件：横置本角色］ ⇒ 代价：另付 1（`Cost` 字段）；动作：令本地区失去关键词「屏障」直到回合结束。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ073_3_DenyBarrier` | JZ073_3_DenyBarrier |
| `Timing` | `EffectTiming.AttachmentActivated` | 附属激活能力 |
| `ActivateWindow` | `行动` | 行动 |
| `ActivateCondition` | `横置本角色` | 横置本角色 |
| `Cost` | `1` | 1 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.DenyKeywordUntilTurnEnd, Args=[屏障, 本地区]}]` | 令本地区失去关键词「屏障」直到回合结束 |

### 2. 关键词「公开」　`JZ073_A_Public`

- **来源**：`KeywordEffects.Public()`
- **语义**：公开：手牌区持续，不能用于秘密派遣（只能正面打出）

### 3. `JZ073_B_CannotMove`

**脚本口径中文**：静止/常驻：静止约束 未结附于角色时不能移动。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ073_B_CannotMove` | JZ073_B_CannotMove |
| `Timing` | `EffectTiming.Static` | 静止/常驻规则 |
| `Duration` | `瞬时` | 瞬时 |
| `StaticEffects` | `[StaticEffect{Kind=StaticKind.CannotMoveWhileUnattached, Param=}]` | 未结附于角色时不能移动 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |

**脚本内嵌 CardText（仅对照，不作依据）**：不能移动。

**脚本内 FaqNote（仅对照）**：本卡结附于地区（没有宿主卡）⇒ 该限制恒定生效；「移动」涵盖机动/效果移动/置换，收口在 CardManager.MoveCardToArea。

### 4. `JZ073_2_DefenseEqualsAreaMarks`

**脚本口径中文**：静止/常驻：静止约束 防御力＝动态表达式（替换基准）（计数:地区标志:自己:本地区）。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ073_2_DefenseEqualsAreaMarks` | JZ073_2_DefenseEqualsAreaMarks |
| `Timing` | `EffectTiming.Static` | 静止/常驻规则 |
| `Duration` | `瞬时` | 瞬时 |
| `StaticEffects` | `[StaticEffect{Kind=StaticKind.DefenseSetByDynamic, Param=计数:地区标志:自己:本地区}]` | 防御力＝动态表达式（替换基准）（计数:地区标志:自己:本地区） |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |

**脚本内嵌 CardText（仅对照，不作依据）**：持续：道祖神的防御力等于其所结附地区上的本方势力标志数量。

**脚本内 FaqNote（仅对照）**：只数**本方**势力标志（敌方标志不算）；地区标志增减时实时重算。用户 2026-11-12 裁定：持续变化。

## `JZ074_yiwaishigu` · 意外事故

`JZ074_yiwaishigu.cs`　｜　事务 / 突发状况 / 费用 1 / 防御 -1

### 1. `JZ074_1_Curb1ThenDraw`

**脚本口径中文**：事务卡打出结算（强制） ⇒ 动作：遏制 1（对象 对手）；然后 抓 1 张牌。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ074_1_Curb1ThenDraw` | JZ074_1_Curb1ThenDraw |
| `Timing` | `EffectTiming.OnSorceryCast` | 事务卡打出结算 |
| `Forced` | `true` | 是 |
| `Condition` | `EffectCondition{Predicate=Always}` | 恒真（Always，无前提） |
| `Duration` | `瞬时` | 瞬时 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.Curb, Args=[1, 对手]}, EffectAction{Verb=ActionVerb.Draw}]` | 遏制 1（对象 对手）；抓 1 张牌 |
| `PlayTiming` | `PlayTiming.Response` | 响应（快速时机） |

**脚本内嵌 CardText（仅对照，不作依据）**：快速行动：遏制1。抓一张牌。

**脚本内 FaqNote（仅对照）**：两段独立：对手既无势力标志、又无可牺牲角色时，遏制那段什么都不发生，**抓牌照常**。

## `JZ075_qunzhongxiesidili` · 群众歇斯底里

`JZ075_qunzhongxiesidili.cs`　｜　附属 / 局势 / 费用 1 / 防御 -1

**卡级声明**：`TargetRules` = 目标规则：选取 地区

### 1. `JZ075_1_SkipInvestigationWhileUntapped`

**脚本口径中文**：持续：前提「本卡未横置」；生效区：结附宿主；持续内容原文「受此结附的地区略过调查对抗步骤」；静止约束 本地区略过指定对抗步骤（调查）。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ075_1_SkipInvestigationWhileUntapped` | JZ075_1_SkipInvestigationWhileUntapped |
| `Timing` | `EffectTiming.Continuous` | 持续 |
| `Scope` | `ZoneScope.AttachTarget` | 结附宿主 |
| `Duration` | `常驻` | 常驻 |
| `ContinuousPrereq` | `本卡未横置` | 本卡未横置 |
| `ContinuousEffect` | `受此结附的地区略过调查对抗步骤` | 受此结附的地区略过调查对抗步骤 |
| `StaticEffects` | `[StaticEffect{Kind=StaticKind.SkipAreaCombat, Param=调查}]` | 本地区略过指定对抗步骤（调查） |
| `PrereqSpec` | `ContinuousPrereqSpec{Kind=PrereqKind.SelfUntapped}` | 前提：自身未横置 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `PlayAreaSubCategory` | `城市` | 城市 |

**脚本内嵌 CardText（仅对照，不作依据）**：结附于目标城市地区 持续：只要群众歇斯底里未横置，受此结附的地区略过调查对抗步骤。

**脚本内 FaqNote（仅对照）**：只能结附在城市地区；未横置时该地区的调查对抗步骤直接不存在（阶段推进时跳过）；本卡一旦横置即失效，重置后恢复。

## `JZ076_datiangouwenshen` · 大天狗纹身

`JZ076_datiangouwenshen.cs`　｜　附属 / 纹身 / 费用 1 / 防御 -1

**卡级声明**：`TargetRules` = 目标规则：选取 角色 / 当前子类别含Param / 人类

### 1. `JZ076_1_GrantGuardAndCrook`

**脚本口径中文**：持续：前提「常驻」；生效区：结附宿主；授予 属性「护卫」 +1、子类别「罪犯」；持续内容原文「护卫1，且额外具有罪犯类别」。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ076_1_GrantGuardAndCrook` | JZ076_1_GrantGuardAndCrook |
| `Timing` | `EffectTiming.Continuous` | 持续 |
| `Scope` | `ZoneScope.AttachTarget` | 结附宿主 |
| `Duration` | `常驻` | 常驻 |
| `ContinuousPrereq` | `常驻` | 常驻 |
| `ContinuousEffect` | `护卫1，且额外具有罪犯类别` | 护卫1，且额外具有罪犯类别 |
| `ContinuousGrants` | `[EffectGrant{Kind=Attribute, Value=护卫, Amount=1}, EffectGrant{Kind=SubCategory, Value=罪犯, Amount=1}]` | 属性「护卫」 +1；子类别「罪犯」 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `GrantToHost` | `true` | 是 |

**脚本内嵌 CardText（仅对照，不作依据）**：持续：受此结附的角色获得护卫1，且额外具有罪犯类别。

**脚本内 FaqNote（仅对照）**：授予落在**宿主**：护卫 1（对手分配战斗伤害须先给它分满 1 点）＋「罪犯」类别。

### 2. `JZ076_3_SacrificeCrookPlaceMark`

**脚本口径中文**：行动：附属激活能力［激活条件：横置本角色］ ⇒ 代价：牺牲一个子类别为「罪犯」、可选自身、只能正面角色；动作：放置 1 个「势力标志」（落点：所牺牲角色所在地区）〔仅当 所牺牲角色所在地区无本方势力标志〕。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `JZ076_3_SacrificeCrookPlaceMark` | JZ076_3_SacrificeCrookPlaceMark |
| `Timing` | `EffectTiming.AttachmentActivated` | 附属激活能力 |
| `Forced` | `false` | 否 |
| `Condition` | `EffectCondition{Predicate=Always}` | 恒真（Always，无前提） |
| `ActivateWindow` | `行动` | 行动 |
| `ActivateCondition` | `横置本角色` | 横置本角色 |
| `Duration` | `瞬时` | 瞬时 |
| `SacrificeCost` | `SacrificeCostSpec{SubCategories=[罪犯], ExcludeSource=false, AllowCovert=false}` | 牺牲一个子类别为「罪犯」、可选自身、只能正面角色 |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.PlaceToken, Args=[势力标志, 1, , 所牺牲角色所在地区], RequirePredicate=所牺牲角色所在地区无本方势力标志}]` | 放置 1 个「势力标志」（落点：所牺牲角色所在地区）〔仅当 所牺牲角色所在地区无本方势力标志〕 |

**脚本内嵌 CardText（仅对照，不作依据）**：行动，横置，牺牲一个罪犯角色：若所牺牲角色所在地区上没有本方势力标志，则在该地区上放置一个本方势力标志。

**脚本内 FaqNote（仅对照）**：代价＝横置本纹身、牺牲一个罪犯角色；收益＝在**那个角色所在地区**放一个本方势力标志（该地区已插着你的标志时不放）。牺牲发生在别的地区时，标志落在那个地区、不是纹身所在地区。

## `ZHJZ065_gelitehehansaier` · 葛丽特和汉塞尔

`ZHJZ065_gelitehehansaier.cs`　｜　角色 / 梦魇 / 费用 1 / 防御 0 / 子卡名「恐惧双子」

### 1. `ZHJZ065_1_DefenseEqualsSealedCount`

**脚本口径中文**：静止/常驻：静止约束 防御力＝动态表达式（替换基准）（计数:封印牌:自身）。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `ZHJZ065_1_DefenseEqualsSealedCount` | ZHJZ065_1_DefenseEqualsSealedCount |
| `Timing` | `EffectTiming.Static` | 静止/常驻规则 |
| `Duration` | `瞬时` | 瞬时 |
| `StaticEffects` | `[StaticEffect{Kind=StaticKind.DefenseSetByDynamic, Param=计数:封印牌:自身}]` | 防御力＝动态表达式（替换基准）（计数:封印牌:自身） |
| `Target` | `TargetSpec{Kind=TargetKind.None, NeedsSelection=false}` | 无目标｜无需选择 |

**脚本内嵌 CardText（仅对照，不作依据）**：持续：其防御力等于葛丽特和汉塞尔上封印着的牌的数量。

**脚本内 FaqNote（仅对照）**：封印牌数为 0 时防御力就是 0（不是"无防御"）——这张卡正是靠"被封印的牌"活着，任一次封印被解掉都可能当场判死。

### 2. `ZHJZ065_2_PrepareTraumaNonSpirit`

**脚本口径中文**：回合开始（准备步骤）（强制） ⇒ 目标：角色｜地区内群体（不选单目标）｜限制：不具有「灵体」关键词｜参数：灵体｜可含自身｜无需选择；动作：对每张符合条件的卡造成 1 点创伤。

| 字段 | 脚本值 | 中文 |
|---|---|---|
| `EffectId` | `ZHJZ065_2_PrepareTraumaNonSpirit` | ZHJZ065_2_PrepareTraumaNonSpirit |
| `Timing` | `EffectTiming.OnTurnStarted` | 回合开始（准备步骤） |
| `Forced` | `true` | 是 |
| `Condition` | `EffectCondition{Predicate=Always}` | 恒真（Always，无前提） |
| `Duration` | `瞬时` | 瞬时 |
| `Target` | `TargetSpec{Kind=TargetKind.Character, CanTargetSelf=true, MassMode=MassMode.AllInArea, NeedsSelection=false, Restrictions=[TargetRestriction.NotHasKeyword], Par …` | 角色｜地区内群体（不选单目标）｜限制：不具有「灵体」关键词｜参数：灵体｜可含自身｜无需选择 |
| `Actions` | `[EffectAction{Verb=ActionVerb.DealDamage, Args=[1, 创伤]}]` | 对目标造成 1 点创伤 |

**脚本内嵌 CardText（仅对照，不作依据）**：准备步骤强制触发：对本地区的所有非灵体角色造成1点创伤。

**脚本内 FaqNote（仅对照）**：造成的是**创伤**不是伤害（「防止伤害」拦不住）；卡文没写"其他"⇒ 自身（非灵体）也在范围内。

> **脚本注释自述的缺口**（作者在文件头写的，未逐条核）：
> - 补法是双管：本文件注册构建器 ＋ `CardTemplateLookup.LoadByPath` 加载模板时补做 `EnsureEffects`

## 附录：本文档用到的时机与动作

| 时机（EffectTiming） | 中文 | 次数 |
|---|---|---|
| `Continuous` | 持续 | 31 |
| `EnterTrigger` | 进场触发（自身进场） | 20 |
| `OnSorceryCast` | 事务卡打出结算 | 12 |
| `AttachmentActivated` | 附属激活能力 | 10 |
| `OnCardDied` | 当任意卡死亡时 | 8 |
| `Static` | 静止/常驻规则 | 6 |
| `CharacterActivated` | 角色激活能力 | 5 |
| `UncoverTrigger` | 现身触发（自身翻正面） | 4 |
| `EnterTriggerOther` | 进场触发（旁观他人进场） | 3 |
| `OnEnterGraveyard` | 当任意卡进入墓地时 | 2 |
| `OnTurnStarted` | 回合开始（准备步骤） | 2 |
| `UncoverTriggerOther` | 现身触发（旁观他人翻正面） | 2 |
| `OnInspected` | 当任意卡被检视时 | 2 |
| `OnDestroyed` | 当任意卡被消灭时 | 2 |
| `OnTapped` | 当任意卡被横置时 | 1 |
| `OnInvestigationWon` | 赢得调查对抗时 | 1 |
| `OnDiscard` | 当任意卡被弃置时 | 1 |
| `OnDamaged` | 当任意卡受到伤害时 | 1 |
| `OnLeaveGraveyard` | 当任意卡离开墓地时 | 1 |
| `OnSealedOther` | 当其他卡被封印时 | 1 |
| `StateCondition` | 状态条件（持续判定） | 1 |

| 动作（ActionVerb） | 中文 | 次数 |
|---|---|---|
| `Search` | 从牌库检索 | 10 |
| `Predict` | 预测 X | 8 |
| `PlaceCounter` | 在卡上放置标志/计数器 | 7 |
| `Draw` | 抓牌 | 6 |
| `DealDamage` | 造成伤害 | 5 |
| `PlaceToken` | 放置地区标志 | 4 |
| `SacrificeChoice` | 由指定玩家自选牺牲 | 4 |
| `DestroyArea` | 毁灭地区 | 4 |
| `Flicker` | 闪烁（潜伏→立刻现身） | 3 |
| `Move` | 移动到另一地区 | 3 |
| `GenerateToken` | 生成 Token | 3 |
| `MoveToZone` | 移到指定区域 | 3 |
| `Curb` | 遏制 | 3 |
| `Seal` | 封印 | 3 |
| `Gain` | 获得属性/图标 | 2 |
| `TransformCard` | 转化/翻面成另一面 | 2 |
| `Discard` | 弃牌 | 2 |
| `RandomHandDisposition` | 随机处置手牌 | 2 |
| `RandomDestroyLowestCost` | 随机消灭费用最低者 | 2 |
| `Destroy` | 消灭 | 2 |
| `Tap` | 横置 | 2 |
| `MillTopToGraveyard` | 牌库顶进墓地 | 2 |
| `DrawFromBottom` | 从牌库底取牌 | 2 |
| `EachPlayerPick` | 每位玩家各选一张 | 2 |
| `BounceAreaAndClearMarkers` | 地区牌回手并清标志 | 1 |
| `Attach` | 结附 | 1 |
| `PlaceHandCardToArea` | 手牌置入地区 | 1 |
| `GainControl` | 获得控制权 | 1 |
| `SacrificeAndReturnGroup` | 牺牲并把整组送回 | 1 |
| `DestroyAll` | 消灭所有（群体） | 1 |
| `ReplaceCouncil` | 替换秘社 | 1 |
| `Latent` | 潜伏（翻成暗藏者） | 1 |
| `Inspect` | 检视 | 1 |
| `RememberSubCategory` | 记住子类别 | 1 |
| `Shuffle` | 洗牌 | 1 |
| `DenyKeywordUntilTurnEnd` | 回合内失去关键词 | 1 |

