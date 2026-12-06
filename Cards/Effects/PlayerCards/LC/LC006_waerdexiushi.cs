using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.LC
{
    /// <summary>
    /// LC006 瓦尔德修士（角色，费用 3）。
    /// 卡文：**触发：当瓦尔德修士受到创伤时，抓两张牌。**
    ///
    /// 实现＝本批 B5 新增的「受创伤时」时机（`EffectTiming.OnTrauma` / `GameEvent.OnTrauma`）：
    ///  · 触点＝`CardManager.DealDamageToInstance` 写完 `TakeTrauma` 之后立刻广播，
    ///    **只有创伤**（`isTrauma=true`）发；普通伤害走 `OnDamaged`，两者互斥（规则书 §13.1）。
    ///  · 自身语义：`TriggerRegistry.selfOnlyTiming` 已把 `OnTrauma` 列入 ⇒ 只有受伤那张卡自己成立。
    ///  · 「抓两张牌」＝ `Draw{"2"}`，抓牌者缺省＝来源控制者（与全库同款）。
    ///  · 卡文只写「进场触发：」、没有「强制/必须」⇒ `Forced=false`（可放弃；
    ///    《卡文落地十问》§三-3，2026-11-09 XQ/LC 卡文核查修正）。
    ///
    /// ⚠ 防死循环：本条不造成任何伤害/创伤，只是抓牌；B5 两条互不广播对方的时机。
    /// </summary>
    public static class LC006_waerdexiushi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("LC006_waerdexiushi", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "LC006_1_DrawTwoOnTrauma",
                Timing = EffectTiming.OnTrauma,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "2" } },
                },
                Duration = "瞬时",
                CardText = "触发：当瓦尔德修士受到创伤时，抓两张牌。",
                FaqNote = "受创伤触发（非普通伤害）；每次实际落地创伤广播一次，被防止/重定向前的那笔不触发。",
            });
        }
    }
}
