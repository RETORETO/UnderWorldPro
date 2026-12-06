using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM035 安东尼·布洛克（角色 / 人类·宿主）。
    ///
    /// 卡文：
    ///   领袖
    ///   持续：所有本方人类角色额外具有宿主类别。
    ///   触发：每当一个本方宿主角色死亡时，抓一张牌。
    ///
    /// 落地十问要点：
    ///  · 「**所有**本方人类角色」——卡文没写"其他" ⇒ 光环必须开 `AuraIncludesSelf`
    ///    （缺省只给他者，源卡自己拿不到；这是 `IsAura` 的口径陷阱）。
    ///  · 「额外具有宿主**类别**」＝ `ContinuousGrants{Kind="SubCategory"}`（不是关键字，也不是图标）。
    ///  · 「每当一个**本方**宿主角色死亡」＝ 死亡触发 ＋ **收集期**两道门禁：
    ///    `EventCardRelation="本方"`（同控制者）＋ `EventCardFilter="子类别:宿主"`。
    ///    门禁必须在收集阶段判——结算时上下文已换，写进 `Predicate` 会被 `ElseBranch` 吞掉。
    ///  · 「抓一张牌」不能被"哪个角色死了"影响 ⇒ `Target=None`。
    /// </summary>
    public static class WM035_andongnibuluoke_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM035_andongnibuluoke", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 领袖
            var leader = KeywordEffects.Leader();
            leader.EffectId = "WM035_1_Leader";
            data.EffectDataList.Add(leader);

            // ② 持续光环：所有本方人类角色额外具有宿主类别（含自身）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM035_2_AllFriendlyHumansGainHost",
                Timing = EffectTiming.Continuous,
                ContinuousPrereq = "常驻",
                IsAura = true,
                AuraFilterSubCategory = "人类",
                AuraIncludesSelf = true,          // 卡文没写"其他"
                ContinuousEffect = "所有本方人类角色额外具有宿主类别",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "SubCategory", Value = "宿主", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "只要本卡在场，你操控的所有人类角色（含本卡自己）额外具有宿主类别。",
            });

            // ③ 触发：每当一个本方宿主角色死亡时，抓一张牌
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM035_3_AllyHostDiedDraw",
                Timing = EffectTiming.OnCardDied,
                Condition = new EffectCondition { Predicate = "Always" },
                EventCardRelation = "本方",          // 「本方」＝同控制者（收集期门禁）
                EventCardFilter = "子类别:宿主",      // 「宿主角色」
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "1" } },
                },
                Duration = "瞬时",
                FaqNote = "你操控的宿主角色死亡时抓一张牌（敌方宿主死亡不触发；本卡自己死亡也触发——它此刻已是宿主）。",
            });
        }
    }
}
