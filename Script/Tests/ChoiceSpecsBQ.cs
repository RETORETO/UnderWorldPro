using System.Collections.Generic;
using Script.Data.Effects;
using Script.Enums;
using Script.Net;

namespace Script.Tests
{
    /// <summary>
    /// BQ（变迁）已接线 23 张卡的决策窗声明（仿 `ChoiceSpecsBh` / `ChoiceSpecsWm` 风格）。
    /// 覆盖：`BQ003, BQ004, BQ006, BQ014, BQ021, BQ022, BQ040, BQ042, BQ054, BQ061, BQ068, BQ072,
    ///       BQ077, BQ078, BQ080, BQ083, BQ091, BQ094, BQ103, BQ104, BQ105, BQ108, BQ110`。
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

            // BQ006 梦境塑造师：【隐秘】灵体；现身触发选目标地区，再从牌库检索费用<=X的梦境角色牌进该地区
            yield return S("BQ006",
                E("BQ006_2_UncoverSearchDreamToArea", EffectTiming.UncoverTrigger, ChoiceRequest.Kind.SelectTarget,
                    "现身触发入栈前选择目标地区（BqFirstBatchATests 实测 SelectTarget）。"),
                E("BQ006_2_UncoverSearchDreamToArea", EffectTiming.UncoverTrigger, ChoiceRequest.Kind.SelectDeckCard,
                    "结算时从牌库检索印刷费用小于或等于本方秘社封印牌数的梦境角色牌置入所选地区（BqFirstBatchATests 实测 SelectDeckCard）。",
                    optional: true));

            // BQ014 心灵拓扑学：非资产 + 动态减费 + 行动抓三张后选一张手牌封印在本方秘社上
            yield return S("BQ014",
                E("BQ014_2_DrawThreeThenSealHand", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectHandCard,
                    "抓三张牌后，从手牌选择一张封印在本方秘社上（BqFirstBatchATests 实测 SelectHandCard）。"));

            // BQ021 获取装备：非资产 + 行动检索装备/武器/状态附属牌展示置手
            yield return S("BQ021",
                E("BQ021_2_SearchEquipmentWeaponOrStatus", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectDeckCard,
                    "从牌库检索装备、武器或状态附属牌展示后置入手牌并洗牌（BqFirstBatchATests 实测 SelectDeckCard）。",
                    optional: true));

            // BQ022 合金指虎：结附目标人类或吸血鬼角色；回收与持续授予宿主［黑刀］均无决策窗
            yield return S("BQ022",
                ClientPick(TargetKind.Character,
                    "打出时结附于目标人类或吸血鬼角色（TargetRules=Character+CurrentSubCategory 人类|吸血鬼），回收触发与持续授予宿主均无决策窗。"));

            // BQ040 鲜血：结附目标吸血鬼角色；持续授予宿主 +1 防御力与［黑刀］
            yield return S("BQ040",
                ClientPick(TargetKind.Character,
                    "打出时结附于目标吸血鬼角色（TargetRules=Character+CurrentSubCategory 吸血鬼），服务端复检当前子类别。"));

            // BQ042 矛盾体：【隐秘】灵体 + 时间标志1 + 行动移除自身时间标志消灭本地区或秘社上的目标附属
            yield return S("BQ042",
                E("BQ042_3_RemoveTimeMarkerDestroyAttachment", EffectTiming.CharacterActivated, null,
                    "行动发动前选定目标结附于本地区或任一方秘社上的附属（SelfOnly 移除自身 1 枚时间标志）；行为用例由 ActivateAbility 直传目标，协议窗型待网关用例确认。"));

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

            // BQ091 废弃收容所：结附目标地区；准备阶段自动磨 1；墓地 >= 7 持续获［黑眼］
            yield return S("BQ091",
                ClientPick(TargetKind.Area,
                    "打出时结附于目标地区（TargetRules=Area），准备阶段磨 1 与墓地门槛持续效果均无决策窗。"));

            // BQ094 费格马变量实验室：非资产 + 结附目标地区 + 本地区本方角色死亡强制放势力标志
            yield return S("BQ094",
                ClientPick(TargetKind.Area,
                    "打出时结附于目标地区（TargetRules=Area），强制死亡触发固定在受结附地区放本方势力标志，无结算决策窗。"));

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

            // BQ110 M16步枪：结附目标角色；回收与持续授予宿主均自动结算
            yield return S("BQ110",
                ClientPick(TargetKind.Character,
                    "打出时结附于目标角色（TargetRules=Character），回收触发与持续授予宿主均无决策窗。"));
        }
    }
}
