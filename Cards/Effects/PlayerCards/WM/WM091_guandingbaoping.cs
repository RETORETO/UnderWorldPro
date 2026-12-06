using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM091_guandingbaoping：本批补齐剩余明确效果，复用已验证的原语。
    /// 人工验收状态见逐效果台账。
    /// </summary>
    public static class WM091_guandingbaoping_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM091_guandingbaoping", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM091_2_CollectDeathCounters", Timing = EffectTiming.OnCardDied,
                CardText = "触发：当一个本方角色死亡时，在灌顶宝瓶上放置指示物标志，种类和数量等于该角色死亡前原有的指示物标志。",
                EventCardFilter = "类别:角色;朝向:正面", EventCardRelation = "本方", Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.PlaceCountersFromDeath } },
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM091_3_SacrificeTransfer", Timing = EffectTiming.AttachmentActivated,
                ActivateWindow = "行动", ActivateCondition = "牺牲本卡", Target = new TargetSpec { Kind = TargetKind.Character, NeedsSelection = true },
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.MoveAllCounters, Args = new Array<string> { "自身死亡快照", "目标" } } },
            });

            // ① 结附于本方秘社
            data.TargetRules = new Array<TargetRule>
            {
                new TargetRule
                {
                    Kind = TargetKind.Council,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },
                },
            };

        }
    }
}
