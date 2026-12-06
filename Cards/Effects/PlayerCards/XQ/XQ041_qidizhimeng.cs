using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XQ
{
    /// <summary>
    /// XQ041 启迪之梦 效果（角色卡，子类别 梦境，费用 3，紫，防御 1，领域【星空】）。
    /// 卡文：**灵体　触发：当启迪之梦被封印在一个角色上时，抓一张牌。**
    ///
    /// 实现：
    ///  · 「灵体」＝`KeywordEffects` 之外的静态关键字，直接由模板 `ContinuousGrants` 授予？
    ///    不——本项目口径：卡面印刷词条走 `KeywordEffects` 的专用工厂函数；灵体用 `KeywordEffects.Spirit()`（若有）。
    ///    这里用 `Gain` 之外的最小写法：`Timing = Static` + `ContinuousGrants{Kind="Keyword", Value="灵体"}`，
    ///    与其它"印刷关键字"卡同款（见 JC 包内灵体卡的写法）。
    ///  · 「被封印在一个角色上时」＝`Timing = OnSealed`（`TurnManager.SealCard` 先把被封印卡移入封印区再广播
    ///    ⇒ 触发时来源区＝`SealedZone`，**必须显式声明 `Scope`**，否则默认区（角色＝AreaZone）不匹配，
    ///    这条触发在生产路径上永远收集不到）。
    ///  · `Condition.Predicate = "TriggerBySelf"`：`OnSealed` 是"任何卡被封印都广播"的事件，
    ///    而卡文是「当**启迪之梦**被封印时」⇒ 只认自身（与 JC100/JC110 同一口径；
    ///    `TriggerRegistry` 的 `selfOnlyTiming` 已把 `OnSealed` 纳入自身语义，这里是双保险、也是**可读的声明**）。
    ///  · 动作＝`Draw{"1"}`。卡文没写「你可以」但项目口径是**触发一律非强制**（`Forced` 缺省 false），故不显式设。
    /// </summary>
    public static class XQ041_qidizhimeng_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XQ041_qidizhimeng", Build);

        private static void Build(PlayerCardData data)
        {
            // 「灵体」：印刷关键字，常驻授予（与 JC013/JC077/JC111 同款：`Continuous` + `Scope=AreaZone` + `ContinuousGrants`）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ041_A_Spirit",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "灵体",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "灵体", Amount = 1 },
                },
                Duration = "常驻",
                FaqNote = "启迪之梦具有【灵体】。",
            });

            // 被封印时：抓一张牌
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ041_B_OnSealedDrawOne",
                Timing = EffectTiming.OnSealed,
                SealedHostKind = TargetKind.Character,
                Scope = ZoneScope.SealedZone,     // 触发时来源卡在封印区（SealCard 先入区再广播）
                Condition = new EffectCondition { Predicate = "TriggerBySelf" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "1" } },
                },
                Duration = "瞬时",
                FaqNote = "当启迪之梦被封印在一个角色上时，抓一张牌。",
            });
        }
    }
}
