using Godot;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Script.CouncilCards.CQ
{
    /// <summary>
    /// MSCQ01_shuiyue（水月）—— CQ 秘社（`秘社-法师结社/宗门`；昆仑；黄；初始手牌 6）。
    ///
    /// 卡文（来源 `.tres`）：
    ///  · 持续：构筑时你的牌组中只能包含【黄】和【中立】派系的牌，以及其他派系的法师和法术牌。（已由 `.tres` Restrictions 承载）
    ///  · 行动2：在水月上放置一个卜卦标志。
    ///  · 触发：当你打出一张法术牌时，预测X。X等于水月上的卜卦标志数量。
    ///  · 行动3，横置：若水月上有卜卦标志，进行一次隐秘对抗。本次隐秘对抗中你所展示的牌获得+X。X等于水月上的卜卦标志数量。
    ///  · 初始手牌：6
    /// </summary>
    [GlobalClass]
    public partial class MSCQ01_shuiyue : CouncilCardData
    {
        public MSCQ01_shuiyue()
        {
            // ① 行动2：在水月上放置一个卜卦标志（无横置代价，已登记 CouncilEffectAuditTests.TapCostExemptEffectIds）
            var opt1 = new CouncilActivationOption { OptionName = "行动2·在水月上放置一个卜卦标志" };
            opt1.EffectDataList.Add(new EffectData
            {
                EffectId = "MSCQ01_1_PlaceDivination",
                CardText = "行动2：在水月上放置一个卜卦标志。",
                Timing = EffectTiming.CouncilActivated,
                ActivateWindow = "行动",
                Cost = 2,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = null,
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceCounter,
                        Args = new Array<string> { "卜卦标志", "1", "自身" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "不要求横置水月；每发动一次在水月上放置 1 个卜卦标志。",
            });
            ActivationOptions.Add(opt1);

            // ② 触发：当你打出一张法术牌时，预测X（X等于水月上的卜卦标志数量）
            StaticEffectList.Add(new EffectData
            {
                EffectId = "MSCQ01_2_PredictOnSpellPlayed",
                CardText = "触发：当你打出一张法术牌时，预测X。X等于水月上的卜卦标志数量。",
                Timing = EffectTiming.OnCardPlayed,
                Scope = ZoneScope.CouncilZone,
                Forced = false,
                EventCardFilter = "类别:事务;子类别:法术",
                EventCardRelation = "本方",
                Condition = new EffectCondition { Predicate = "Always" },
                Target = null,
                ValueExpr = "计数:卡上标志:卜卦标志:自身",
                ValueAtResolve = true,
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Predict,
                        Args = new Array<string> { "$X" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "只认本方打出的法术牌（事务＋法术）；结算时按水月当前卜卦标志数求 X，X=0 时不开启预测窗。",
            });

            // ③ 行动3，横置：若水月上有卜卦标志，进行一次隐秘对抗，本次展示的牌获得+X（X=卜卦标志数量）
            var opt2 = new CouncilActivationOption { OptionName = "行动3·横置·隐秘对抗（展示牌 +X）" };
            opt2.EffectDataList.Add(new EffectData
            {
                EffectId = "MSCQ01_3_SecretDuelWithDivinationBonus",
                CardText = "行动3，横置：若水月上有卜卦标志，进行一次隐秘对抗。本次隐秘对抗中你所展示的牌获得+X。X等于水月上的卜卦标志数量。",
                Timing = EffectTiming.CouncilActivated,
                ActivateWindow = "行动",
                ActivateCondition = "横置本角色",
                Cost = 3,
                Forced = false,
                Condition = new EffectCondition
                {
                    Predicate = "CardMarkerAtLeast",
                    Param = "卜卦标志,1",
                },
                Target = null,
                ValueExpr = "计数:卡上标志:卜卦标志:自身",
                ValueAtResolve = true,
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.NextSecretDuelBonus,
                        Args = new Array<string> { "$X" },
                    },
                    new EffectAction
                    {
                        Verb = ActionVerb.SecretDuel,
                    },
                },
                Duration = "瞬时",
                FaqNote = "水月上无卜卦标志时不可发动；一次性加值仅作用于本次紧随其后的隐秘对抗，不会继承到下一次对抗。",
            });
            ActivationOptions.Add(opt2);
        }
    }
}
