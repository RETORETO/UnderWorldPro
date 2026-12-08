using Godot.Collections;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ117_shikongdexiaozhen_Effects
    {
        public static void Register() => CardEffectFactory.Register("BQ117_shikongdexiaozhen", card =>
        {
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ117_1_TapResearchAttachmentsAndGenerateZombies",
                Timing = EffectTiming.EnterTrigger,
                NeedsAreaTarget = true,
                Target = new TargetSpec { Kind = TargetKind.Area, NeedsSelection = true, AllAreas = true },
                ValueExpr = "上一条动作数量",
                ValueAtResolve = true,
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.TapFriendlyAttachmentsForCount, Args = new Array<string> { "研究" } },
                    new() { Verb = ActionVerb.GenerateToken,
                        Args = new Array<string> { "TK001_xingshi", "$X", "目标地区" }, ThenDependent = true },
                },
                CardText = "进场触发：你可以横置X个本方研究附属，然后在目标地区生成X个行尸指示物角色。",
            });
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ117_2_WinPlacePowerPerFriendlyUndeadAtTarget",
                Timing = EffectTiming.AreaWinTrigger,
                NeedsAreaTarget = true,
                Target = new TargetSpec { Kind = TargetKind.Area, NeedsSelection = true, AllAreas = true },
                ValueExpr = "计数:区域:争夺区:角色:自己:不死生物:目标地区",
                ValueAtResolve = true,
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.PlaceToken, Args = new Array<string> { "势力标志", "$X", "", "目标地区" } },
                },
                CardText = "赢取触发：在目标地区上每有一个本方不死生物角色，就在该地区上放置一个本方势力标志。",
            });
        });
    }
}
