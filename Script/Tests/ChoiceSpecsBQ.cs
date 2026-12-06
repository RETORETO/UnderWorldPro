using System.Collections.Generic;
using Script.Data.Effects;
using Script.Enums;
using Script.Net;

namespace Script.Tests
{
    /// <summary>
    /// BQ（变迁）已接线 54 张卡的决策窗声明（仿 `ChoiceSpecsBh` / `ChoiceSpecsWm` 风格）。
    /// 覆盖：`BQ001, BQ002, BQ003, BQ004, BQ005, BQ006, BQ010, BQ011, BQ012, BQ013, BQ014, BQ017, BQ018, BQ020, BQ021,
    ///       BQ022, BQ027, BQ029, BQ030, BQ031, BQ032, BQ035, BQ036, BQ037, BQ040, BQ042, BQ053, BQ054, BQ061, BQ064, BQ068,
    ///       BQ072, BQ073, BQ074, BQ075, BQ077, BQ078, BQ080, BQ083, BQ084, BQ087, BQ089, BQ090, BQ091, BQ093, BQ094, BQ096,
    ///       BQ097, BQ102, BQ103, BQ104, BQ105, BQ108, BQ110`。
    /// 每条期望的 `EffectId` 与 `Timing` 严格对应各卡脚本声明，满足 `ChoiceSpecTable.ValidateSelfConsistency()`
    /// 与 `ChoiceSpecAuditTests` 静态审计；未经网关实测协议窗型的条目按纪律将 `Kind` 留 `null` 并写明 `Note`。
    /// </summary>
    public static class ChoiceSpecsBq
    {
        private static ChoiceExpectation E(string id, EffectTiming timing, ChoiceRequest.Kind? kind, string note,
            bool optional = false)
            => new ChoiceExpectation
            {
                EffectId = id,
                Timing = timing,
                Kind = kind,
                Note = note,
                Optional = optional,
                CloseReason = ChoiceCloseReason.Answered,
            };

        private static ChoiceExpectation ClientPick(TargetKind target, string note,
            string effectId = null, EffectTiming? timing = null, bool optional = false)
            => new ChoiceExpectation
            {
                EffectId = effectId,
                Timing = timing,
                Kind = null,
                ClientTargetPick = true,
                ClientTarget = target,
                Optional = optional,
                CloseReason = ChoiceCloseReason.Answered,
                Note = note,
            };

        private static ChoiceSpec S(string id, params ChoiceExpectation[] expectations)
            => new ChoiceSpec
            {
                CardId = id,
                HasChoiceWindow = true,
                Expectations = new List<ChoiceExpectation>(expectations),
            };

        private static ChoiceSpec NoWindow(string id, string reason)
            => new ChoiceSpec
            {
                CardId = id,
                HasChoiceWindow = false,
                NoWindowReason = reason,
            };

        public static IEnumerable<ChoiceSpec> Build()
        {
            // BQ001 脑叶专家：持续隐秘对抗按本方秘社封印「精神锚点」数 +X；现身从手牌选【星】领域牌封印至本方秘社然后抓 1
            yield return S("BQ001",
                E("BQ001_2_UncoverSealStarAndDraw", EffectTiming.UncoverTrigger, ChoiceRequest.Kind.SelectHandCard,
                    "现身触发后从手牌选择一张【星】领域牌封印在本方秘社上，然后抓一张牌（BqThirdBatchTests 实测 SelectHandCard）。",
                    optional: false));

            // BQ002 敏锐的猫头鹰：持续【隐秘】获［白眼］；神秘学博弈2（手牌行动2弃置本卡进行隐秘对抗）
            yield return S("BQ002",
                E("BQ002_2_MysticGambit2", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectHandCard,
                    "神秘学博弈2：支付 2 费并从手牌弃置本卡后，隐秘对抗双方分别秘密选择展示牌（MysticGambitBatchTests 实测 SelectHandCard）。"),
                E("BQ002_2_MysticGambit2", EffectTiming.CharacterActivated, ChoiceRequest.Kind.ForceChoice,
                    "隐秘对抗获胜方二选一选择对抗奖励（MysticGambitBatchTests 实测 ForceChoice）。"));

            // BQ003 领航员：法术触发自动封印牌库顶；进场检索名为「精神锚点」的牌展示洗牌置顶
            yield return S("BQ003",
                E("BQ003_2_SearchSpiritAnchorToTop", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectDeckCard,
                    "进场触发从牌库中检索名为「精神锚点」的牌，展示后洗牌置顶（BqFirstBatchATests 实测 SelectDeckCard）。",
                    optional: true));

            // BQ004 奇兽设计师：本方梦境进场时，从手牌选一张【星】领域牌封印在本方秘社上，然后抓一张牌
            yield return S("BQ004",
                E("BQ004_1_SealStarAndDrawOnDreamEnter", EffectTiming.EnterTriggerOther, ChoiceRequest.Kind.SelectHandCard,
                    "本方梦境进场触发后，从手牌选择一张【星】领域牌封印在本方秘社上（BqFirstBatchATests 实测 SelectHandCard）。",
                    optional: true));

            // BQ005 多重梦境迷宫：非资产；本方秘社被封印牌时自动重置自身；快速行动横置目标角色、附属或资产
            yield return S("BQ005",
                E("BQ005_3_QuickTapAnyPermanent", EffectTiming.CharacterActivated, null,
                    "快速行动横置自身前选定目标角色、附属或资产（Kind=Character, KindAlt=Attachment, SpecAlt=Asset）；行为用例由 ActivateAbility 直传目标，协议窗型待网关用例确认。"));

            // BQ006 梦境塑造师：【隐秘】灵体；现身触发选目标地区，再从牌库检索费用<=X的梦境角色牌进该地区
            yield return S("BQ006",
                E("BQ006_2_UncoverSearchDreamToArea", EffectTiming.UncoverTrigger, ChoiceRequest.Kind.SelectTarget,
                    "现身触发入栈前选择目标地区（BqFirstBatchATests 实测 SelectTarget）。"),
                E("BQ006_2_UncoverSearchDreamToArea", EffectTiming.UncoverTrigger, ChoiceRequest.Kind.SelectDeckCard,
                    "结算时从牌库检索印刷费用小于或等于本方秘社封印牌数的梦境角色牌置入所选地区（BqFirstBatchATests 实测 SelectDeckCard）。",
                    optional: true));

            // BQ010 读心术：隐秘+2 结束后有【黄】自封印至本方秘社；【暴露】非资产；行动检视目标玩家手牌+抓1；被封印至本方秘社触发检视目标玩家手牌
            yield return S("BQ010",
                E("BQ010_3_InspectHandAndDraw", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.InspectCards,
                    "打出指定目标玩家后下发 InspectCards 检视其手牌，随后独立抓一张牌（BqThirdBatchTests 实测 InspectCards）。"),
                E("BQ010_4_OnSealedFriendlyCouncilInspectHand", EffectTiming.OnSealed, ChoiceRequest.Kind.SelectPlayer,
                    "读心术被封印在本方秘社上时，入栈前选择目标玩家（BqThirdBatchTests 实测 SelectPlayer）。"),
                E("BQ010_4_OnSealedFriendlyCouncilInspectHand", EffectTiming.OnSealed, ChoiceRequest.Kind.InspectCards,
                    "结算时下发 InspectCards 检视所选目标玩家手牌（BqThirdBatchTests 实测 InspectCards）。"));

            // BQ011 藏于深层意识：行动检索 1 张（有【隐秘】改 3 张）牌封印在本方秘社上并洗牌；神秘学博弈2
            yield return S("BQ011",
                E("BQ011_1_SearchDeckSealOnCouncil", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectDeckCard,
                    "从本方牌库寻找 1 张（本方秘社有【隐秘】时改为 3 张）任意牌封印在本方秘社上然后洗牌（MysticGambitBatchTests 实测 SelectDeckCard）。"),
                E("BQ011_2_MysticGambit2", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectHandCard,
                    "神秘学博弈2：事务卡在手牌支付 2 费并弃置本卡后，隐秘对抗双方分别秘密选择展示牌（MysticGambitBatchTests 实测 SelectHandCard）。"),
                E("BQ011_2_MysticGambit2", EffectTiming.CharacterActivated, ChoiceRequest.Kind.ForceChoice,
                    "隐秘对抗获胜方二选一选择对抗奖励（MysticGambitBatchTests 实测 ForceChoice）。"));

            // BQ012 水镜占卜：行动在本方秘社放置 1 个卜卦标志，随后按最新卜卦标志总数 X 预测 X 并抓 X
            yield return S("BQ012",
                E("BQ012_1_DivinationPredictAndDraw", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.Prediction,
                    "放置卜卦标志后按最新数量 X 下发 Prediction 预测 X，随后抓 X 张牌（BqThirdBatchTests 实测 Prediction）。"));

            // BQ013 召现雷霆：额外费用横置任意数量本方法师减费 + 行动选目标地区先伤已横置角色4再横置未横置角色
            yield return S("BQ013",
                ClientPick(TargetKind.Area,
                    "打出时选择目标地区（TargetRules=Area），顺序群体两段均不再另弹决策窗。",
                    effectId: "BQ013_1_DamageTappedAndTapUntappedInArea",
                    timing: EffectTiming.OnSorceryCast),
                E("BQ013_1_DamageTappedAndTapUntappedInArea", EffectTiming.OnSorceryCast, null,
                    "额外费用可选横置任意数量本方法师角色各减 1 费（TapAnySubCategory）；行为用例直传 extraRevealUids，协议窗型待网关用例确认。",
                    optional: true));

            // BQ014 心灵拓扑学：非资产 + 动态减费 + 行动抓三张后选一张手牌封印在本方秘社上
            yield return S("BQ014",
                E("BQ014_2_DrawThreeThenSealHand", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectHandCard,
                    "抓三张牌后，从手牌选择一张封印在本方秘社上（BqFirstBatchATests 实测 SelectHandCard）。"));

            // BQ017 星野葵：进场无【暴露】选本方墓地装备或武器附属固定结附于自身；快速行动1横置自身并获屏障至回合结束
            yield return S("BQ017",
                E("BQ017_1_EnterAttachEquipFromGraveyard", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectZoneCard,
                    "若本方秘社无【暴露】，进场触发入栈前从本方墓地选定目标装备或武器附属牌，结算时直接结附于星野葵（不另选宿主；BqFourthBatchATests 实测 SelectZoneCard）。",
                    optional: true));

            // BQ018 仲夏欢宴：灵体 + 威名 + 进场若本方秘社封印有「精神锚点」则目标灵体角色获得［白刀］［黑刀］和屏障直到回合结束
            yield return S("BQ018",
                E("BQ018_3_EnterBuffSpiritIfAnchorSealed", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectTarget,
                    "若本方秘社封印有「精神锚点」，进场触发入栈前选择目标灵体角色（含自身；BqThirdBatchTests 实测 SelectTarget）。"));

            // BQ020 夜巡：【暴露】非资产；快速行动将目标本方暗藏者移至相邻地区并抓 1；神秘学博弈2
            yield return S("BQ020",
                ClientPick(TargetKind.Covert,
                    "打出时指定目标本方暗藏者（TargetKind.Covert + Friendly）。",
                    effectId: "BQ020_2_QuickMoveCovertAdjacentAndDraw",
                    timing: EffectTiming.OnSorceryCast),
                E("BQ020_2_QuickMoveCovertAdjacentAndDraw", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectTarget,
                    "结算时强制选择移动到的相邻地区，随后抓一张牌（MysticGambitBatchTests 实测 SelectTarget）。"),
                E("BQ020_3_MysticGambit2", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectHandCard,
                    "神秘学博弈2：事务卡在手牌支付 2 费并弃置本卡后，隐秘对抗双方分别秘密选择展示牌（MysticGambitBatchTests 实测 SelectHandCard）。"),
                E("BQ020_3_MysticGambit2", EffectTiming.CharacterActivated, ChoiceRequest.Kind.ForceChoice,
                    "隐秘对抗获胜方二选一选择对抗奖励（MysticGambitBatchTests 实测 ForceChoice）。"));

            // BQ021 获取装备：非资产 + 行动检索装备/武器/状态附属牌展示置手
            yield return S("BQ021",
                E("BQ021_2_SearchEquipmentWeaponOrStatus", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectDeckCard,
                    "从牌库检索装备、武器或状态附属牌展示后置入手牌并洗牌（BqFirstBatchATests 实测 SelectDeckCard）。",
                    optional: true));

            // BQ022 合金指虎：结附目标人类或吸血鬼角色；回收与持续授予宿主［黑刀］均无决策窗
            yield return S("BQ022",
                ClientPick(TargetKind.Character,
                    "打出时结附于目标人类或吸血鬼角色（TargetRules=Character+CurrentSubCategory 人类|吸血鬼），回收触发与持续授予宿主均无决策窗。"));

            // BQ030 裁定官：当附属结附于本方角色上时触发抓一张牌
            yield return NoWindow("BQ030",
                "当附属结附于本方角色上时触发固定抓一张牌，不产生选目标或结算决策窗。");

            // BQ035 幽冥骑士：固有机动 + 固有威名 + 两条按宿主附属筛选的吸血鬼持续光环
            yield return S("BQ035",
                E("BQ035_1b_Maneuver", EffectTiming.ManeuverTrigger, null,
                    "固有机动在对抗前优先权窗口可选选择目标地区移动（协议窗型沿用通用机动通道，本批未单独实测机动窗）；威名与两条持续光环均无决策窗。",
                    optional: true));

            // BQ036 菲尼克斯：现身顶 6 寻任意数量装备/武器/状态附属展示置手；行动1牺牲结附于本方角色的附属发起 +2 隐秘对抗
            yield return S("BQ036",
                E("BQ036_1_UncoverSearchTop6Attachments", EffectTiming.UncoverTrigger, ChoiceRequest.Kind.SelectDeckCard,
                    "现身触发自牌库顶 6 张中任选 0～N 张装备、武器或状态附属牌展示后置入手牌并洗牌（BqFourthBatchATests 实测 SelectDeckCard）。",
                    optional: true),
                E("BQ036_2_ActionSacrificeAttachedForDuel", EffectTiming.CharacterActivated, null,
                    "行动1 发动前选择牺牲 1 个结附于本方角色上的本方附属（CardCost）；行为用例由 ActivateAbility 直传代价牌，协议窗型待网关用例确认。"),
                E("BQ036_2_ActionSacrificeAttachedForDuel", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectHandCard,
                    "隐秘对抗双方分别选择展示牌，本方本次对抗获得 +2（BqFourthBatchATests 实测 SelectHandCard）。"),
                E("BQ036_2_ActionSacrificeAttachedForDuel", EffectTiming.CharacterActivated, ChoiceRequest.Kind.ForceChoice,
                    "隐秘对抗获胜方二选一选择对抗奖励（BqFourthBatchATests 实测 ForceChoice）。"));

            // BQ040 鲜血：结附目标吸血鬼角色；持续授予宿主 +1 防御力与［黑刀］
            yield return S("BQ040",
                ClientPick(TargetKind.Character,
                    "打出时结附于目标吸血鬼角色（TargetRules=Character+CurrentSubCategory 吸血鬼），服务端复检当前子类别。"));

            // BQ042 矛盾体：【隐秘】灵体 + 时间标志1 + 行动移除自身时间标志消灭本地区或秘社上的目标附属
            yield return S("BQ042",
                E("BQ042_3_RemoveTimeMarkerDestroyAttachment", EffectTiming.CharacterActivated, null,
                    "行动发动前选定目标结附于本地区或任一方秘社上的附属（SelfOnly 移除自身 1 枚时间标志）；行为用例由 ActivateAbility 直传目标，协议窗型待网关用例确认。"));

            // BQ053 老看守：公开 + 护卫1 + 进场/离场均自动从本方秘社移除 1 个失控标志
            yield return NoWindow("BQ053",
                "公开与护卫1为常驻能力，进场触发与离场触发均固定从本方秘社移除 1 个失控标志，不产生额外决策窗。");

            // BQ054 沙地特种兵：进场横置本地区目标暗藏者；手牌弃置触发给全场目标角色或暗藏者放锁定标志
            yield return S("BQ054",
                E("BQ054_1_EnterTapLocalCovert", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectTarget,
                    "进场触发入栈前选择本地区目标暗藏者（BqFirstBatchATests 实测 SelectTarget）。"),
                E("BQ054_2_HandDiscardPlaceLockMarker", EffectTiming.OnDiscard, ChoiceRequest.Kind.SelectTarget,
                    "手牌弃置触发入栈前选择全场任意地区目标角色或暗藏者（BqFirstBatchATests 实测 SelectTarget）。",
                    optional: true));

            // BQ061 钻研故纸堆：行动将本方墓地中的目标计划、任务或命令牌置于手中
            yield return S("BQ061",
                ClientPick(TargetKind.Graveyard,
                    "打出时指定本方墓地中的目标计划、任务或命令牌（TargetKind.Graveyard + SpecAlt 类别:任务）。",
                    effectId: "BQ061_1_ReturnPlanQuestOrOrderFromGraveyard",
                    timing: EffectTiming.OnSorceryCast));

            // BQ064 提取样本：隐秘+4 + 行动移除本方秘社全部失控标志并按实际移除数抓等量牌
            yield return NoWindow("BQ064",
                "隐秘+4 为非效果分值；行动效果固定移除本方秘社全部失控标志并按实际移除数抓等量牌，不产生决策窗。");

            // BQ068 易洛魁遗族祭司：本方角色（含自身）死亡预测 1；快速行动横置并将本方墓地一张角色牌置底
            yield return S("BQ068",
                E("BQ068_1_PredictOnFriendlyCharacterDied", EffectTiming.OnCardDied, ChoiceRequest.Kind.Prediction,
                    "本方角色（含自身）死亡触发预测 1（BqFirstBatchATests 实测 Prediction）。"),
                E("BQ068_2_QuickTapGraveToBottomDuelBonus", EffectTiming.CharacterActivated, null,
                    "快速行动发动代价选择本方墓地 1 张角色牌置于牌库底（CardCost）；行为用例由 ActivateAbility 直传代价牌，协议窗型待网关用例确认。"));

            // BQ072 卢锡安博士：进场隐秘对抗（白/黑+2）；结束步骤若本回合赢得隐秘对抗从顶 5 搜研究附属或圣甲虫产业附属结附本地区
            yield return S("BQ072",
                E("BQ072_1_EnterSecretDuelWhiteBlackBonus2", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectHandCard,
                    "进场触发发起隐秘对抗，双方分别秘密选择展示牌（本方展示的【白】或【黑】牌获得 +2；BqSecondBatchReadyTests 实测 SelectHandCard）。"),
                E("BQ072_1_EnterSecretDuelWhiteBlackBonus2", EffectTiming.EnterTrigger, ChoiceRequest.Kind.ForceChoice,
                    "隐秘对抗获胜方二选一选择对抗奖励（BqSecondBatchReadyTests 实测 ForceChoice）。"),
                E("BQ072_2_EndStepSearchResearchOrScarabAttachArea", EffectTiming.OnTurnEnded, ChoiceRequest.Kind.SelectDeckCard,
                    "结束步骤触发：若本回合曾赢得隐秘对抗，从牌库顶五张中寻找研究附属牌或副名为圣甲虫产业的附属牌结附于本地区并洗牌（BqSecondBatchReadyTests 实测 SelectDeckCard）。"));

            // BQ073 安宁：【暴露】非资产；只能在行动阶段打出的快速行动，将具［黑刀］或［白刀］目标角色洗入拥有者牌库
            yield return S("BQ073",
                ClientPick(TargetKind.Character,
                    "打出时指定具有［黑刀］或［白刀］能力图标的目标角色（HasAbilityIcon=黑刀,白刀），结算直接洗入拥有者牌库。",
                    effectId: "BQ073_2_QuickActionPhaseShuffleBladeChar",
                    timing: EffectTiming.OnSorceryCast));

            // BQ074 病理探究：【暴露】非资产；行动抓三张牌然后自选弃一张手牌；神秘学博弈2
            yield return S("BQ074",
                E("BQ074_2_Draw3ThenDiscard1", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectHandCard,
                    "抓三张牌后自选弃置一张手牌（MysticGambitBatchTests 实测 SelectHandCard）。"),
                E("BQ074_3_MysticGambit2", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectHandCard,
                    "神秘学博弈2：事务卡在手牌支付 2 费并弃置本卡后，隐秘对抗双方分别秘密选择展示牌（MysticGambitBatchTests 实测 SelectHandCard）。"),
                E("BQ074_3_MysticGambit2", EffectTiming.CharacterActivated, ChoiceRequest.Kind.ForceChoice,
                    "隐秘对抗获胜方二选一选择对抗奖励（MysticGambitBatchTests 实测 ForceChoice）。"));

            // BQ075 病理化验室：结附目标地区；准备步骤墓地>=7抓1；敌方弃置时可选结附进场于地区一
            yield return S("BQ075",
                ClientPick(TargetKind.Area,
                    "打出时结附于目标地区（TargetRules=Area），准备步骤抓牌与敌方令弃置进场地区一均无额外结算决策窗。"));

            // BQ077 近海食人鱼：不能被装备结附 + 水域［黑刀］+ 牌库入墓可选放置进目标水域地区
            yield return S("BQ077",
                E("BQ077_3_EnterWaterAreaFromDeckToGraveyard", EffectTiming.OnEnterGraveyard, ChoiceRequest.Kind.SelectTarget,
                    "从牌库进入本方墓地触发后选择目标水域地区（BqFirstBatchATests 实测 SelectTarget）。",
                    optional: true));

            // BQ078 专业清理员：【暴露】公开 + 进场指定目标玩家磨 4 + 死亡从本方墓地取回「无名尸体」
            yield return S("BQ078",
                E("BQ078_2_EnterMillTargetPlayer4", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectPlayer,
                    "进场触发入栈前选择目标玩家（BqFirstBatchBTests 实测 SelectPlayer）。"),
                E("BQ078_3_DeathReturnUnnamedCorpse", EffectTiming.OnCardDied, null,
                    "自身死亡触发从本方墓地选取一张名为「无名尸体」的牌置于手中；单张直取、多张经网关选牌，协议窗型待多张网关用例确认。"));

            // BQ080 回收专员：公开 + 撤回 + 进场取本方墓地目标角色牌回手 + 圣甲虫产业附属进场自动潜伏
            yield return S("BQ080",
                E("BQ080_3_EnterReturnGraveyardCharacter", EffectTiming.EnterTrigger, null,
                    "进场触发入栈前从本方墓地选定目标角色牌置于手中（协议窗型待网关行为用例确认）。"));

            // BQ083 索命骷髅：进场触发消灭本地区目标角色（含自身）
            yield return S("BQ083",
                E("BQ083_1_EnterDestroyLocalCharacter", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectTarget,
                    "进场触发入栈前选择本地区目标正面角色（未写「其他」，可指定自身）。"));

            // BQ084 战栗凶灵：非资产 + 灵体 + 进场可选将本方秘社封印区 1 张「精神锚点」洗入其拥有者牌库，若如此做将本方墓地目标角色置入本地区
            yield return S("BQ084",
                E("BQ084_3_EnterShuffleAnchorReanimateLocal", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectZoneCard,
                    "进场触发入栈前从本方墓地选定目标角色牌（BqThirdBatchTests 实测 SelectZoneCard）。"),
                E("BQ084_3_EnterShuffleAnchorReanimateLocal", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectZoneCard,
                    "结算时从本方秘社封印区可选选择 1 张「精神锚点」洗入其拥有者牌库，若如此做将墓地目标角色置入本地区（BqThirdBatchTests 实测 SelectZoneCard）。",
                    optional: true));

            // BQ087 赫雀瑟，黄金之蛇：【暴露】领袖 + 【隐秘】传闻 + 准备阶段将本方墓地目标角色置入随机地区
            yield return S("BQ087",
                E("BQ087_3_PrepStepReviveToRandomArea", EffectTiming.OnTurnStarted, ChoiceRequest.Kind.SelectZoneCard,
                    "准备阶段触发入栈前从本方墓地选定目标角色牌，结算经本局随机源置入随机地区（BqFourthBatchBTests 实测 SelectZoneCard）。",
                    optional: true));

            // BQ089 生化改造手术：非资产 + 行动双槽选择目标地区与本方墓地印刷费用 <=3（有【隐秘】则 <=5）的角色牌进场
            yield return S("BQ089",
                E("BQ089_2_ReviveGraveyardCharacterByHiddenCap", EffectTiming.OnSorceryCast, null,
                    "双槽选择目标地区与本方墓地印刷费用<=3（本方秘社有【隐秘】时<=5）的目标角色牌；行为用例直传槽位选择，协议窗型待网关用例确认。"));

            // BQ090 淘汰弱者：非资产；快速行动消灭印刷费用 <= 3 的目标角色；神秘学博弈2
            yield return S("BQ090",
                ClientPick(TargetKind.Character,
                    "打出时指定印刷费用小于或等于 3 的目标角色（TargetKind.Character + CostAtMost=3），结算直接消灭。",
                    effectId: "BQ090_2_QuickDestroyCostAtMost3",
                    timing: EffectTiming.OnSorceryCast),
                E("BQ090_3_MysticGambit2", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectHandCard,
                    "神秘学博弈2：事务卡在手牌支付 2 费并弃置本卡后，隐秘对抗双方分别秘密选择展示牌（MysticGambitBatchTests 实测 SelectHandCard）。"),
                E("BQ090_3_MysticGambit2", EffectTiming.CharacterActivated, ChoiceRequest.Kind.ForceChoice,
                    "隐秘对抗获胜方二选一选择对抗奖励（MysticGambitBatchTests 实测 ForceChoice）。"));

            // BQ091 废弃收容所：结附目标地区；准备阶段自动磨 1；墓地 >= 7 持续获［黑眼］
            yield return S("BQ091",
                ClientPick(TargetKind.Area,
                    "打出时结附于目标地区（TargetRules=Area），准备阶段磨 1 与墓地门槛持续效果均无决策窗。"));

            // BQ093 样本陈列室：结附目标地区；本方圣甲虫产业附属进场磨1（含自身）；角色牌封印在本方圣甲虫产业附属上时该附属获［黑眼］至回合结束
            yield return S("BQ093",
                ClientPick(TargetKind.Area,
                    "打出时结附于目标地区（TargetRules=Area），进场磨 1 与角色牌封印授予宿主［黑眼］均无额外结算决策窗。"));

            // BQ094 费格马变量实验室：非资产 + 结附目标地区 + 本地区本方角色死亡强制放势力标志
            yield return S("BQ094",
                ClientPick(TargetKind.Area,
                    "打出时结附于目标地区（TargetRules=Area），强制死亡触发固定在受结附地区放本方势力标志，无结算决策窗。"));

            // BQ096 烈焰宁芙妃卓拉：【隐秘】灵体 + 行动横置并封印本方墓地 2 张牌至本方秘社对本地区具魔法领域图标目标角色打 1 + 秘社封印 >= 7 获 3［白眼］
            yield return S("BQ096",
                E("BQ096_2_ActionTapSealTwoGraveDeal1", EffectTiming.CharacterActivated, null,
                    "行动发动前选定本方墓地 2 张牌封印至本方秘社作代价，并指定本地区具有魔法领域图标的目标角色；行为用例由 ActivateAbility 直传目标与代价牌，协议窗型待网关用例确认。"));

            // BQ097 灰败：非资产 + 【隐秘】灵体 + 秘社封印 >= 7 获［黑眼］［黑星］+ 墓地行动横置未横置本方法师角色自封印至本方秘社并抓 1
            yield return S("BQ097",
                E("BQ097_4_GraveyardActionTapMageSealSelfDraw", EffectTiming.CharacterActivated, null,
                    "墓地行动发动前选定横置一个未横置的本方正面法师角色作代价；行为用例由 ActivateAbility 直传代价牌，协议窗型待网关用例确认。"));

            // BQ102 心理阴影：灵体；快速行动封印 1 张手牌至本方秘社每回合 1 次获［黑刀］［黑星］+1防；神秘学博弈2
            yield return S("BQ102",
                E("BQ102_2_QuickSealHandBuffSelf", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectZoneCard,
                    "快速行动入栈前选择 1 张本方手牌封印在本方秘社上作代价（每回合限 1 次；MysticGambitBatchTests 实测 SelectZoneCard）。"),
                E("BQ102_3_MysticGambit2", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectHandCard,
                    "神秘学博弈2：支付 2 费并从手牌弃置本卡后，隐秘对抗双方分别秘密选择展示牌（MysticGambitBatchTests 实测 SelectHandCard）。"),
                E("BQ102_3_MysticGambit2", EffectTiming.CharacterActivated, ChoiceRequest.Kind.ForceChoice,
                    "隐秘对抗获胜方二选一选择对抗奖励（MysticGambitBatchTests 实测 ForceChoice）。"));

            // BQ103 雪原狼：非资产 + 【隐秘】机动（运行时关键词合成）+ 不能被装备结附 + 现身检索「雪原狼」
            yield return S("BQ103",
                E("BQ103_4_UncoverSearchSnowWolf", EffectTiming.UncoverTrigger, ChoiceRequest.Kind.SelectDeckCard,
                    "现身触发从牌库检索名为「雪原狼」的牌展示置手并洗牌（【隐秘】机动由运行时关键词模板合成）。",
                    optional: true));

            // BQ104 猎头顾问：公开 + 进场检索费用<=3的雇员角色牌展示后暗藏置于本地区
            yield return S("BQ104",
                E("BQ104_2_EnterSearchEmployeeCovert", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectDeckCard,
                    "进场触发从牌库检索印刷费用<=3的雇员角色牌展示后暗藏置于本地区并洗牌。",
                    optional: true));

            // BQ105 精算师爱娃：非资产 + 公开 + 设施/圣甲虫产业附属常驻减费 1
            yield return NoWindow("BQ105",
                "非资产、公开与设施/圣甲虫产业附属常驻减费 1 均为持续规则，不产生决策窗。");

            // BQ108 山火：快速行动每位玩家各牺牲一个附属，并独立遏制 1
            yield return S("BQ108",
                E("BQ108_1_EachSacrificeAttachmentAndCurb1", EffectTiming.OnSorceryCast, null,
                    "每位有附属的玩家依次选择牺牲一个本方附属（无附属者跳过）；协议窗型待独立归因确认。"),
                E("BQ108_1_EachSacrificeAttachmentAndCurb1", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.CurbMarks,
                    "遏制 1 由对手分配移除 1 枚势力标志（BqFirstBatchBTests 实测 CurbMarks）。"));

            // BQ027 血畜：隐秘+2 结束后目标本方吸血鬼饮血1；快速行动牺牲自身目标吸血鬼饮血1
            yield return S("BQ027",
                E("BQ027_2_AfterSecretDuelDrinkBlood", EffectTiming.OnSecretDuelEnded, ChoiceRequest.Kind.SelectTarget,
                    "隐秘对抗结束后（仅本卡作为展示牌参与时），入栈前指定目标本方吸血鬼角色（DrinkBloodBatchATests 实测 SelectTarget）。"),
                E("BQ027_2_AfterSecretDuelDrinkBlood", EffectTiming.OnSecretDuelEnded, ChoiceRequest.Kind.SelectHandCards,
                    "隐秘后置触发结算时从本方墓地/秘社封印区选至多 1 张「鲜血」结附于所选目标本方吸血鬼（DrinkBloodBatchATests 实测 SelectHandCards）。",
                    optional: true),
                E("BQ027_3_QuickSacrificeDrinkBlood", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectHandCards,
                    "快速行动牺牲血畜并指定目标吸血鬼（不限本方，排除自身）后，结算时从本方墓地/秘社封印区选至多 1 张「鲜血」结附（DrinkBloodBatchATests 实测 SelectHandCards）。",
                    optional: true));

            // BQ029 赤鳞近卫：【暴露】非资产 + 袭击1 + 额外费用可支付1 + 进场若付额外费用或有【隐秘】饮血1
            yield return S("BQ029",
                E("BQ029_1b_Strike1", EffectTiming.UncoverTrigger, ChoiceRequest.Kind.SelectTarget,
                    "现身袭击 1：入栈前选择同一地区的目标角色。"),
                E("BQ029_2_EnterDrinkBloodIfExtraOrSecret", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectHandCards,
                    "进场触发（已付额外费用 1 或本方秘社有【隐秘】）：从本方墓地/秘社封印区选至多 1 张「鲜血」结附于赤鳞近卫（DrinkBloodBatchATests 实测 SelectHandCards）。",
                    optional: true));

            // BQ031 雾羽千军：【暴露】非资产 + 袭击1 + 附属结附本方吸血鬼/忍者每回合1次敌方弃1 + 赢隐秘对抗饮血1
            yield return S("BQ031",
                E("BQ031_1b_Strike1", EffectTiming.UncoverTrigger, ChoiceRequest.Kind.SelectTarget,
                    "现身袭击 1：入栈前选择同一地区的目标角色。"),
                E("BQ031_2_OnAttachedDiscardEnemy", EffectTiming.OnAttached, ChoiceRequest.Kind.SelectPlayer,
                    "附属结附于本方吸血鬼或忍者角色时（每回合限 1 次），入栈前选择目标敌方玩家（DrinkBloodBatchATests 实测 SelectPlayer）。"),
                E("BQ031_2_OnAttachedDiscardEnemy", EffectTiming.OnAttached, ChoiceRequest.Kind.SelectHandCard,
                    "结算时由目标敌方玩家自选弃置 1 张手牌（DrinkBloodBatchATests 实测 SelectHandCard）。"),
                E("BQ031_3_OnSecretDuelWonDrinkBlood", EffectTiming.OnSecretDuelWon, ChoiceRequest.Kind.SelectHandCards,
                    "赢得隐秘对抗触发结算时从本方墓地/秘社封印区选至多 1 张「鲜血」结附于雾羽千军（DrinkBloodBatchATests 实测 SelectHandCards）。",
                    optional: true));

            // BQ032 宴会司仪：【暴露】非资产 + 袭击1 + 现身触发饮血2 + 神秘学博弈2
            yield return S("BQ032",
                E("BQ032_1b_Strike1", EffectTiming.UncoverTrigger, ChoiceRequest.Kind.SelectTarget,
                    "现身袭击 1：入栈前选择同一地区的目标角色。"),
                E("BQ032_2_UncoverDrinkBlood2", EffectTiming.UncoverTrigger, ChoiceRequest.Kind.SelectHandCards,
                    "现身触发饮血 2：从本方墓地和/或本方秘社封印区选至多 2 张「鲜血」结附于宴会司仪（DrinkBloodBatchATests 实测 SelectHandCards）。",
                    optional: true),
                E("BQ032_3_MysticGambit2", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectHandCard,
                    "神秘学博弈2：支付 2 费并从手牌弃置本卡后，隐秘对抗双方分别秘密选择展示牌（DrinkBloodBatchATests 实测 SelectHandCard）。"),
                E("BQ032_3_MysticGambit2", EffectTiming.CharacterActivated, ChoiceRequest.Kind.ForceChoice,
                    "隐秘对抗获胜方二选一选择对抗奖励（DrinkBloodBatchATests 实测 ForceChoice）。"));

            // BQ037 穿刺公弗拉德三世：另一本方吸血鬼进场双方各饮血1；行动1私密筛选本方暗藏吸血鬼免付费免忠诚现身（每回合1次）
            yield return S("BQ037",
                E("BQ037_1_OnOtherVampireEnterDrinkBlood", EffectTiming.EnterTriggerOther, ChoiceRequest.Kind.SelectHandCards,
                    "另一本方吸血鬼进场时，依次为该进场角色与弗拉德三世从本方墓地/秘社封印区选至多 1 张「鲜血」结附（串行防重；DrinkBloodBatchATests 实测 SelectHandCards）。",
                    optional: true),
                E("BQ037_2_UncoverFriendlyCovertVampire", EffectTiming.CharacterActivated, null,
                    "行动1（每回合 1 次）：仅向本方私密筛选正面为吸血鬼角色的本方暗藏者作目标，结算免付费免忠诚现身；行为用例由 ActivateAbility / ActivateEligibility 直检。"));

            // BQ110 M16步枪：结附目标角色；回收与持续授予宿主均自动结算
            yield return S("BQ110",
                ClientPick(TargetKind.Character,
                    "打出时结附于目标角色（TargetRules=Character），回收触发与持续授予宿主均无决策窗。"));
        }
    }
}
