using Godot;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Script.CouncilCards.CQ
{
    /// <summary>
    /// MSCQ02_nuoerweiyinxiuhui（诺尔维隐修会）—— CQ 秘社（`秘社-秘密教派`；鸣钟教派；红；初始手牌 5）。
    ///
    /// 卡文（来源 `.tres`）：
    ///  · 持续：构筑时你的牌组中只能包含【红】或【中立】派系的牌，以及灾难、时间和命运牌。（已由 `.tres` Restrictions 承载）
    ///  · 触发：在游戏开始时，设置初始地区牌后，毁灭地区三。
    ///  · 持续：如有地区上有四个或更多时间标志，毁灭该地区。
    ///  · 触发：当你赢得一个已毁灭的地区时，抓一张牌。
    ///  · 初始手牌：5
    /// </summary>
    [GlobalClass]
    public partial class MSCQ02_nuoerweiyinxiuhui : CouncilCardData
    {
        public MSCQ02_nuoerweiyinxiuhui()
        {
            // ① 在双方调度之前，初始地区全部就位后毁灭地区三。
            OpeningEffectList.Add(new EffectData
            {
                EffectId = "MSCQ02_1_OpeningDestroyArea3",
                CardText = "触发：在游戏开始时，设置初始地区牌后，毁灭地区三。",
                Timing = EffectTiming.Continuous,
                ResolveBeforeMulligan = true,
                Scope = ZoneScope.CouncilZone,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = null,
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.DestroyArea,
                        Args = new Array<string> { "地区三" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "初始地区全部就位后、双方调度前结算一次，只给地区三放置毁灭标志。",
            });

            // ② 持续：如有地区上有四个或更多时间标志，毁灭该地区
            StaticEffectList.Add(new EffectData
            {
                EffectId = "MSCQ02_2_DestroyAreaAtFourTimeMarkers",
                CardText = "持续：如有地区上有四个或更多时间标志，毁灭该地区。",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.CouncilZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "如有地区上有四个或更多时间标志，毁灭该地区",
                StaticEffects = new Array<StaticEffect>
                {
                    new StaticEffect
                    {
                        Kind = StaticKind.DestroyAreaAtFourTimeMarkers,
                        Param = "4",
                    },
                },
                Target = null,
                Duration = "常驻",
                FaqNote = "地区内所有卡（地区卡、角色、附属）的时间标志合计达到 4 即毁灭该地区；已毁灭地区不重复处理。",
            });

            // ③ 触发：当你赢得一个已毁灭的地区时，抓一张牌
            StaticEffectList.Add(new EffectData
            {
                EffectId = "MSCQ02_3_DrawOnDestroyedAreaWon",
                CardText = "触发：当你赢得一个已毁灭的地区时，抓一张牌。",
                Timing = EffectTiming.OnAreaWon,
                Scope = ZoneScope.CouncilZone,
                Forced = false,
                Condition = new EffectCondition { Predicate = "WinnerIsSelf&目标地区已毁灭" },
                Target = null,
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Draw,
                        Args = new Array<string> { "1" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "仅当本方赢得带有毁灭标志的地区时触发（赢取第 1 步广播 `OnAreaWon`，地区尚未移出战场，原毁灭事实保留）。",
            });
        }
    }
}
