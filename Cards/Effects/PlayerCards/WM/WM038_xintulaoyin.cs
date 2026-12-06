using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM038_xintulaoyin：本批补齐剩余明确效果，复用已验证的原语。
    /// 人工验收状态见逐效果台账。
    /// </summary>
    public static class WM038_xintulaoyin_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM038_xintulaoyin", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM038_2_EnterHostCounter", Timing = EffectTiming.EnterTrigger,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.PlaceCounter, Args = new Array<string> { "时间标志", "1", "结附宿主" } } },
            });

            data.TargetRules = new Array<TargetRule>
            {
                new TargetRule
                {
                    Kind = TargetKind.Character,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.StaticSubCategory },
                    Param = "人类",
                },
            };

            // ① 持续：受此结附的角色额外具有邪教徒类别
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM038_1_HostGainsCultist",
                Timing = EffectTiming.Continuous,
                ContinuousPrereq = "常驻",
                GrantToHost = true,
                ContinuousEffect = "受此结附的角色额外具有邪教徒类别",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "SubCategory", Value = "邪教徒", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "结附期间宿主额外具有邪教徒类别（可用于'牺牲一个邪教徒'类代价）。",
            });

            // ③ 快速行动，横置，牺牲一个邪教徒：本回合下一张鸣钟教派牌费用减少2
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM038_3_TapSacCultistDiscount",
                Timing = EffectTiming.AttachmentActivated,
                ActivateWindow = "快速",
                ActivateCondition = "横置本角色",
                SacrificeCost = new SacrificeCostSpec
                {
                    SubCategories = new Array<string> { "邪教徒" },
                    ExcludeSource = false,
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    // 第 3 参数＝筛选串（"组织:鸣钟教派"）；第 4 参数 "一次性"＝每回合第一张生效后失效；
                    // 第 5 参数省略 ⇒ 只作用于**正面打出**（卡文写的是"你所打出的"，不含付费现身）。
                    new EffectAction
                    {
                        Verb = ActionVerb.Gain,
                        Args = new Array<string> { "费用减少", "2", "组织:鸣钟教派", "一次性" },
                    },
                },
                Duration = "直到回合结束",
                FaqNote = "快速行动＋横置本附属＋牺牲一个邪教徒：本回合你打出的下一张鸣钟教派牌费用 −2（只限正面打出）。"
                        + "没有可牺牲的邪教徒时不可发动。",
            });
        }
    }
}
