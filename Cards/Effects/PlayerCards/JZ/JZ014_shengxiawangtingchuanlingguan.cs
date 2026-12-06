using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    public static class JZ014_shengxiawangtingchuanlingguan_Effects
    {
        public static void Register() => CardEffectFactory.Register("JZ014_shengxiawangtingchuanlingguan", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ014_1_ShowAndPlaceFairy",
                CardText = "行动2，横置：从你的手牌中展示一张［黑刀］和［白刀］能力图标总和少于或等于盛夏王廷传令官的仙灵角色牌，然后将该角色牌放置于本地区。",
                Timing = EffectTiming.CharacterActivated, ActivateWindow = "行动", Cost = 2,
                ActivateCondition = "横置本角色",
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.PlaceHandCardToArea, PauseForConfirm = true, Args = new Array<string>
                        { "类别:角色;子类别:仙灵", "正面", "本地区", "展示", "黑刀,白刀" } },
                },
            });
        }
    }
}

