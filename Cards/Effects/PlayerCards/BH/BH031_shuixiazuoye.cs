using Godot.Collections;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.BH
{
    public static class BH031_shuixiazuoye_Effects
    {
        public static void Register() => CardEffectFactory.Register("BH031_shuixiazuoye", card =>
        {
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BH031_1_UnderwaterOperationModes",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.Response,
                Duration = "直到回合结束",
                Target = new TargetSpec { NeedsSelection = false },
                Modes = new Array<EffectMode>
                {
                    new()
                    {
                        Label = "本方核心角色获得+1防御力和屏障直到回合结束",
                        CardText = "本方核心角色获得+1防御力和屏障直到回合结束。",
                        Target = new TargetSpec { NeedsSelection = false },
                        Actions = new Array<EffectAction>
                        {
                            new() { Verb = ActionVerb.Gain, Args = new Array<string> { "防御", "1", "本方核心角色" } },
                            new() { Verb = ActionVerb.Gain, Args = new Array<string> { "屏障", "1", "本方核心角色" } },
                        },
                    },
                    new()
                    {
                        Label = "锁定水域的所有敌方角色和暗藏者并获得2【名誉点】",
                        CardText = "在位于水域地区的所有敌方角色和暗藏者上各放置一个锁定标志。你获得2【名誉点】。",
                        Target = new TargetSpec { NeedsSelection = false },
                        Actions = new Array<EffectAction>
                        {
                            new() { Verb = ActionVerb.PlaceCounterOnEnemiesInAreaType, Args = new Array<string> { "锁定标志", "1", "水域" } },
                            new() { Verb = ActionVerb.PlaceCounter, Args = new Array<string> { "名誉点", "2", "己方秘社" } },
                        },
                    },
                    new()
                    {
                        Label = "进行一次本方【国家机构】牌+3的隐秘对抗并获得1【名誉点】",
                        CardText = "进行一次隐秘对抗，在本次隐秘对抗中你所展示的【国家机构】牌获得+3。你获得1【名誉点】。",
                        Target = new TargetSpec { NeedsSelection = false },
                        Actions = new Array<EffectAction>
                        {
                            new() { Verb = ActionVerb.SecretDuel, Args = new Array<string> { "加成|自己|组织:国家机构|+3" } },
                            new() { Verb = ActionVerb.PlaceCounter, Args = new Array<string> { "名誉点", "1", "己方秘社" } },
                        },
                    },
                },
            });
        });
    }
}
