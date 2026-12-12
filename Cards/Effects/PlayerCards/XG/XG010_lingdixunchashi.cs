using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.XG
{
    public static class XG010_lingdixunchashi_Effects
    {
        public static void Register() => CardEffectFactory.Register("XG010_lingdixunchashi", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(SearchAttachment("XG010_1_SearchBlood", 1, "鲜血", "吸血鬼",
                "行动1，横置：自你的牌库中寻找一张名为鲜血的附属牌，将其结附在目标吸血鬼角色上，然后洗牌。"));
            data.EffectDataList.Add(SearchAttachment("XG010_2_SearchEmbrace", 5, "初拥", "人类",
                "行动5，横置：自你的牌库中寻找一张名为初拥的附属牌，将其结附在目标人类角色上，然后洗牌。"));
        }

        private static EffectData SearchAttachment(string id, int cost, string name, string hostCategory, string text)
            => new EffectData
            {
                EffectId = id, Timing = EffectTiming.CharacterActivated,
                ActivateWindow = "行动", ActivateCondition = "横置本角色", Cost = cost, CardText = text,
                Target = new TargetSpec { Kind = TargetKind.Character, NeedsSelection = true,
                    StructuredFilter = true, Filter = $"子类别:{hostCategory}" },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Search,
                        Args = new Array<string> { $"类别:附属;名称:{name}", "结附" } },
                },
            };
    }
}
