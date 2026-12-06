using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    public static class JZ020_qiurizhige_Effects
    {
        public static void Register() => CardEffectFactory.Register("JZ020_qiurizhige", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Array<TargetRule> { TargetRule.Make(TargetKind.Area) };
            data.ExtraCost = new ExtraCostSpec
            {
                Kind = ExtraCostKind.SacrificeMany,
                Sacrifice = new SacrificeCostSpec { SubCategories = new Array<string> { "仙灵" } },
            };
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ020_1_SacrificeSearchAndTransform",
                CardText = "行动：从你的牌库中寻找一张印刷费用小于或等于X的仙灵角色牌，将其置于目标地区，然后将你的牌组洗牌。若你的秘社为盛夏王廷，则将其转变为凛冬王廷。",
                Timing = EffectTiming.OnSorceryCast, Target = new TargetSpec { Kind = TargetKind.Area },
                ValueExpr = "牺牲额外费用数量", AllowZeroValue = true,
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Search, Args = new Array<string> { "类别:角色;子类别:仙灵;费用<=$X", "进场" } },
                    new EffectAction { Verb = ActionVerb.TransformCard, Args = new Array<string> { "本方秘社" },
                        RequirePredicate = "本方秘社名称", RequireParam = "盛夏王廷" },
                },
            });
        }
    }
}
