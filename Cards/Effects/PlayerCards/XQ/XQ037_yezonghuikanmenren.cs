using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XQ
{
    /// <summary>
    /// XQ037 夜总会看门人 效果（角色，人类/罪犯，费用 2）。
    /// 卡文：**进场触发：若夜总会看门人位于有本方势力标志的地区，则在该地区上放置一个本方势力标志。**
    ///
    /// 实现（占用 1 个新**条件谓词**，不是新动词）：
    ///  · 「若…位于有本方势力标志的地区」＝ `Condition.Predicate = "AreaMarkOwner"`（本次新增）
    ///    ＋ `Param = "自己,1"`。判定地区固定取**来源卡所在地区**（卡文写的是"若<本卡名>位于…"），
    ///    **不读** `triggeringAreaId`——进场触发路径下它可能带着别处的目标地区，用它会把判定带偏。
    ///    口径与持续前提 `PrereqKind.AreaMarkOwner`（JC084 街头混混）同源：`AreaManager.GetPowerMark`。
    ///  · 「在该地区上放置一个本方势力标志」＝ `PlaceToken{"势力标志","1"}`，落点缺省就是来源所在地区
    ///    （JC087 / JC090 同款链路），不需要再指定 `Args[3]` 选择器。
    ///  · `Forced = false`：卡文只写"进场触发："、没有"强制/必须"⇒ 可放弃
    ///    （《卡文落地十问》§三-3；"若…则…"只说明**条件**，不构成强制模态；
    ///    2026-11-09 XQ/LC 卡文核查修正）。
    ///  · 条件写在 `EffectData.Condition` 上（**整条效果**的前置），而不是 `EffectAction.RequirePredicate`：
    ///    不满足时整条效果不成立，不该留下一条"执行了但没做事"的动作记录。
    /// </summary>
    public static class XQ037_yezonghuikanmenren_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XQ037_yezonghuikanmenren", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ037_1_AddOwnPowerMarkIfAreaOwned",
                Timing = EffectTiming.EnterTrigger,
                Forced = false,
                Condition = new EffectCondition { Predicate = "AreaMarkOwner", Param = "自己,1" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.PlaceToken, Args = new Array<string> { "势力标志", "1" } },
                },
                Duration = "瞬时",
                FaqNote = "判定的是**进场后它所在的那个地区**有没有本方势力标志；有则再放一个（净增 1）。" +
                          "若该地区只有敌方势力标志、或一个都没有，则什么也不发生。",
            });
        }
    }
}
