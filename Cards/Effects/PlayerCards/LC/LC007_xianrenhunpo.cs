using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.LC
{
    /// <summary>
    /// LC007 先人魂魄 效果（角色 / 灵体，费用 4，防 1）。
    /// 卡文：**灵体 护卫1 触发：当先人魂魄受到伤害时，对本地区的另一个目标角色造成等量的创伤。**
    ///
    /// ①② 「灵体」＝ `Keyword` 授予（与 JC010 同构；完整规则语义仍待规则文本补齐，属 D 档）；
    ///     「护卫1」＝ `Guard(1)`。
    ///
    /// ③ 【B5·2026-11-08】「受到伤害时，对本地区的另一个目标角色造成**等量**的创伤」已落地：
    ///  · 时机＝ `EffectTiming.OnDamaged`（`GameEvent.OnDamaged`），触点＝伤害唯一收口写完 `TakeDamage` 后立刻广播；
    ///    **创伤不广播本时机**（规则书 §13.1）⇒ 反弹出去的创伤不会再触发自己/别人的受伤触发，链不会自我循环。
    ///  · 「等量」＝ `ValueExpr="事件数量"` 读 `TriggerContext.ExtraInt`（本次落地伤害点数），动作写 `DealDamage{"$X","创伤"}`
    ///    （`$X` 由 `SubstituteValueArgs` 替换；`Args` 含「创伤」⇒ `isTrauma:true`）。**不写死数值**。
    ///  · 「本地区的**另一个**目标角色」＝ `Character` + `IsLocalZone=true` + `CanTargetSelf=false`；
    ///    地区基准取 `SourceAreaAtTrigger`（受伤那一刻的地区，受伤卡可能同帧致死离场）。不限敌我（卡文没写本方）。
    ///  · 卡文只写「进场触发：」、没有「强制/必须」⇒ `Forced=false`（可放弃；
    ///    《卡文落地十问》§三-3，2026-11-09 XQ/LC 卡文核查修正）。
    /// </summary>
    public static class LC007_xianrenhunpo_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("LC007_xianrenhunpo", Build);

        private static void Build(PlayerCardData data)
        {
            // 灵体（P1：Keyword 可授；完整规则语义待补齐，见 JC实现清单 D 档）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "LC007_1_LingTi",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "灵体",
                Duration = "常驻",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "灵体", Amount = 1 },
                },
            });

            var guard = KeywordEffects.Guard(1);
            guard.EffectId = "LC007_2_Guard1";
            data.EffectDataList.Add(guard);

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "LC007_3_ReflectDamageAsTrauma",
                Timing = EffectTiming.OnDamaged,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    IsLocalZone = true,
                    NeedsSelection = true,
                    CanTargetSelf = false,     // 「另一个」
                },
                ValueExpr = "事件数量",       // ＝本次受到的伤害点数（不是写死的常量）
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.DealDamage, Args = new Array<string> { "$X", "创伤" } },
                },
                Duration = "瞬时",
                CardText = "触发：当先人魂魄受到伤害时，对本地区的另一个目标角色造成等量的创伤。",
                FaqNote = "只有普通伤害触发；创伤（含本卡反弹出去的那笔）走 OnTrauma，不再触发本条。"
                        + "等量＝本次实际落地的伤害点数；被防止/被重定向前的那笔不触发。",
            });
        }
    }
}
