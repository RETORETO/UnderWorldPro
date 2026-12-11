using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// JZ026_xiuzhongduwu：本批补齐剩余明确效果，复用已验证的原语。
    /// 人工验收状态见逐效果台账。
    /// </summary>
    public static class JZ026_xiuzhongduwu_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JZ026_xiuzhongduwu", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ026_3_Inspected", Timing = EffectTiming.OnInspected,
                TriggerCovertMode = CovertTriggerMode.Either,
                EventCardMustBeSelf = true,
                EventFaceDownOnly = true,
                EventCausedByEnemy = true,
                Condition = new EffectCondition
                {
                    Predicate = "AssetLoyaltyAtLeast",
                    Param = "颜色:蓝,2",
                    PredicateAtTriggerOnly = true,
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.RandomDestroyLowestCost } },
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ026_3_Destroyed", Timing = EffectTiming.OnDestroyed,
                TriggerCovertMode = CovertTriggerMode.Either,
                EventCardMustBeSelf = true,
                EventFaceDownOnly = true,
                EventCausedByEnemy = true,
                Condition = new EffectCondition
                {
                    Predicate = "AssetLoyaltyAtLeast",
                    Param = "颜色:蓝,2",
                    PredicateAtTriggerOnly = true,
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.RandomDestroyLowestCost } },
            });

            var stealth = KeywordEffects.Stealth();
            stealth.EffectId = "JZ026_1_Stealth";
            stealth.CardText = "隐匿";
            data.EffectDataList.Add(stealth);

            var noAttach = KeywordEffects.CannotBeAttached();
            noAttach.EffectId = "JZ026_2_CannotBeAttached";
            noAttach.CardText = "不能被装备结附";
            data.EffectDataList.Add(noAttach);
        }
    }
}
