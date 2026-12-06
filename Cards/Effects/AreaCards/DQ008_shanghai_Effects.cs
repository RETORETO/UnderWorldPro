using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.AreaCards
{
    /// <summary>
    /// DQ008 上海 —— 地区卡"赢取触发"效果。
    ///
    /// 卡文：赢取触发：选择一项：
    ///  · 每位玩家抓两张牌。
    ///  · 每位玩家弃两张牌。
    ///
    /// 实现：`EffectData.Modes`（K16「选择一项」）——**触发版**走 `TurnManager.EnsureTriggerModeThenPush`，
    /// 在**入堆叠前**选模式（选定后不可更改），结算时只执行所选模式的 `Actions`（`ActionsFor(ModeIndex)`）。
    ///  · 模式①：`Draw{"2","每位玩家"}` ⇒ 每位玩家各抓 2 张；
    ///  · 模式②：`Discard{"2","每位玩家"}` ⇒ 每位玩家各弃 2 张（多玩家严格串行，先手优先）。
    /// 说明：模式由**赢取者**（本效果的拥有者）选择，选择窗就是「选择一项」面板（`Kind.SelectEffectMode`）。
    /// </summary>
    public static class DQ008_shanghai_Effects
    {
        public static void RegisterAll()
            => AreaEffectFactory.Register("DQ008_shanghai", Build);

        private static void Build(AreaCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "DQ008_A_WinTriggerChooseOne",
                Timing = EffectTiming.AreaWinTrigger,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.None,
                    MassMode = MassMode.Single,
                    NeedsSelection = false,
                },
                Modes = new Array<EffectMode>
                {
                    new EffectMode
                    {
                        Label = "每位玩家抓两张牌",
                        Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                        Actions = new Array<EffectAction>
                        {
                            new EffectAction
                            {
                                Verb = ActionVerb.Draw,
                                Args = new Array<string> { "2", "每位玩家" },
                            },
                        },
                    },
                    new EffectMode
                    {
                        Label = "每位玩家弃两张牌",
                        Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                        Actions = new Array<EffectAction>
                        {
                            new EffectAction
                            {
                                Verb = ActionVerb.Discard,
                                Args = new Array<string> { "2", "每位玩家", "自选" },
                            },
                        },
                    },
                },
                Duration = "瞬时",
                FaqNote = "赢取上海：由赢取者选择一项 —— 每位玩家各抓两张，或每位玩家各弃两张。",
            });
        }
    }
}
