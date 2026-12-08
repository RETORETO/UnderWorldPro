using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ007_saixiliya_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ007_saixiliya", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ007_1_Spirit",
                CardText = "灵体",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousGrants = new Array<EffectGrant>
                {
                    new() { Kind = "Keyword", Value = "灵体", Amount = 1 },
                },
            });
            var shield = KeywordEffects.Shield(1);
            shield.EffectId = "BQ007_2_Shield1";
            data.EffectDataList.Add(shield);
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ007_3_UncoverSealAnchors",
                CardText = "现身触发：将本方墓地中的所有名为精神锚点的牌封印在本方秘社上。",
                Timing = EffectTiming.UncoverTrigger,
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.Seal, Args = new Array<string> { "整个墓地", "本方秘社", "", "名称:精神锚点" } },
                },
                Duration = "瞬时",
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ007_4_SealOwnShownCard",
                CardText = "触发：当隐秘对抗结束时，将用于展示的本方卡牌封印在本方秘社上。",
                Timing = EffectTiming.OnSecretDuelEnded,
                Scope = ZoneScope.AreaZone,
                TriggerCovertMode = CovertTriggerMode.FaceUp,
                KeepOwnDuelShownUntilTrigger = true,
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.Seal, Args = new Array<string> { "本方对抗展示牌", "本方秘社" } },
                },
                Duration = "瞬时",
            });
        }
    }
}
