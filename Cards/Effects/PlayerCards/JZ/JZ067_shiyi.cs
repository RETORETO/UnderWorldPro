using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>十问记录见 JZ卡片制作批2；自动验证不代替人工验收。</summary>
    public static class JZ067_shiyi_Effects
    {
        public static void Register() => CardEffectFactory.Register("JZ067_shiyi", Build);
        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ067_1_RandomTopPredict", Timing = EffectTiming.OnSorceryCast,
                CardText = "行动：目标玩家随机选择一张手牌，展示该牌并将其置于拥有者牌库顶。预测2。若你操控梦魇角色，你可以令该玩家洗牌。",
                Target = new TargetSpec { Kind = TargetKind.Player, NeedsSelection = true },
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.RandomHandDisposition, Args = new Array<string> { "目标玩家", "展示置顶" } }, new EffectAction { Verb = ActionVerb.Predict, Args = new Array<string> { "2" } }, new EffectAction { Verb = ActionVerb.Shuffle, Args = new Array<string> { "目标玩家" }, Optional = true, RequirePredicate = "AllySubCategoryCountAtLeast", RequireParam = "梦魇,1" } },
            });
        }
    }
}
