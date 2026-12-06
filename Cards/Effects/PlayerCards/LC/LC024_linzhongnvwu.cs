using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.LC
{
    /// <summary>
    /// LC024 林中女巫 效果（角色，人类/法师/女巫，费用 4）。
    /// 卡文：**进场触发：预测2，然后抓一张牌。**
    ///
    /// 实现（**零新原语**）：
    ///  · 「进场触发」＝ `EnterTrigger`（`Forced=false`：卡文没有"强制/必须"⇒ 可放弃；
    ///    《卡文落地十问》§三-3，2026-11-09 XQ/LC 卡文核查修正）。
    ///  · 「预测2」＝ `Predict{"2"}`（检视牌库顶 2 张，任意数量置顶/底）。
    ///  · 「然后抓一张牌」＝ `Draw{"1"}` ＋ `ThenDependent=true`（预测完成才抓牌）。
    /// </summary>
    public static class LC024_linzhongnvwu_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("LC024_linzhongnvwu", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "LC024_1_Predict2ThenDraw",
                Timing = EffectTiming.EnterTrigger,
                Forced = false,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Predict, Args = new Array<string> { "2" } },
                    new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "1" }, ThenDependent = true },
                },
                Duration = "瞬时",
                FaqNote = "进场时先预测 2（检视牌库顶 2 张并重排），再抓一张牌。",
            });
        }
    }
}
