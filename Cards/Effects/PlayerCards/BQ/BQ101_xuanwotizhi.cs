using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ101_xuanwotizhi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ101_xuanwotizhi", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Character, TargetRestriction.Friendly),
            };

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ101_2_OnHostDeathUnsealCharacter",
                CardText = "触发：当受此结附的角色死亡时，你可以将一张封印在本方秘社上的角色牌放置进场并置于本地区。",
                Timing = EffectTiming.OnCardDied,
                Scope = ZoneScope.AttachTarget,
                EventCardIsAttachHost = true,
                EventCardFilter = "类别:角色",
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.UnsealToArea,
                        Args = new Array<string> { "封印区", "正面", "本方秘社", "类别:角色", "", "本地区", "可以" },
                    },
                },
                FaqNote = "仅结附本方角色（BQ-R09）。在宿主死亡时记下本地区与操控者；结算时可从该玩家的秘社封印牌中选一张角色牌正面进场。",
            });
        }
    }
}
