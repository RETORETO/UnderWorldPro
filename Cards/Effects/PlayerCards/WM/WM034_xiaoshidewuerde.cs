using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM034 消逝的乌尔德（角色）。
    ///
    /// 卡文：
    ///   领袖 时间标志1
    ///   行动，横置，从消逝的乌尔德上移除一个时间标志：消灭所有其他角色。
    ///   准备步骤强制触发：若消逝的乌尔德上没有时间标志，则牺牲之。
    ///
    /// 2026-11-12 原语批1补齐 CardMarkerEquals，准备步骤的零标志牺牲已接线。
    ///
    /// 落地十问要点（第 3 条）：
    ///  · 「消灭**所有其他**角色」＝群体 `Destroy` ＋ `MassMode.AllInArea` ＋ `AllAreas = true`
    ///    （全场，不限本地区——卡文没写"本地区"）。"**其他**"＝**不**写 `CanTargetSelf`
    ///    （`MassTargetPool.IsSelfExcludedFromMass`：`CanTargetSelf=false` 时排除来源卡自身，这是缺省值）。
    ///  · 「移除一个时间标志」是**发动代价**（`CounterCost`），不是效果动作 ⇒ 付不出时按钮不可点，
    ///    不会"点完才发现移除不了"。
    ///  · 群体集合按**条件扫**、不作"被指定为目标"判定 ⇒ 屏障**不**拦（E1 口径，`MassTargetPool.Collect` 传
    ///    `isTargeting: false`）。这是规则本意："消灭所有角色"不是给每个角色指定目标。
    /// </summary>
    public static class WM034_xiaoshidewuerde_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM034_xiaoshidewuerde", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM034_3_SacrificeWithoutTimeMarkers",
                CardText = "准备步骤强制触发：若消逝的乌尔德上没有时间标志，则牺牲之。",
                Timing = EffectTiming.OnTurnStarted,
                Forced = true,
                Condition = new EffectCondition { Predicate = "CardMarkerEquals", Param = "时间标志,0" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.Sacrifice } },
                Duration = "瞬时",
                FaqNote = "OnTurnStarted 已在准备步骤广播；仅本卡时间标志精确为0时牺牲，其他标志不替代。",
            });
            // ① 领袖
            var e1 = KeywordEffects.Leader();
            e1.EffectId = "WM034_1_Leader";
            e1.CardText = "领袖";
            data.EffectDataList.Add(e1);

            // ② 时间标志1
            var e2 = KeywordEffects.Marker("时间标志", 1);
            e2.EffectId = "WM034_1b_Marker";
            e2.RequireSourceVersionUnchanged = true;
            e2.CardText = "时间标志1";
            e2.FaqNote = "进场时在本卡上放置 1 个时间标志（走 CardManager.AddCounter，会广播 OnMarkerPlaced）。";
            data.EffectDataList.Add(e2);

            // ③ 行动，横置，从本卡上移除一个时间标志：消灭所有其他角色
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM034_3_DestroyAllOthers",
                CardText = "行动，横置，从消逝的乌尔德上移除一个时间标志：消灭所有其他角色。",
                Timing = EffectTiming.CharacterActivated,
                ActivateWindow = "行动",                         // 卡文写"行动"＝只能在自己行动步骤发动
                ActivateCondition = "横置本角色",                 // "横置"是发动代价的一部分
                CounterCost = new CounterCostSpec { Markers = new Array<string> { "时间标志" }, Amount = 1, SelfOnly = true },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    MassMode = MassMode.AllInArea,
                    AllAreas = true,             // 卡文"所有其他角色"＝全场，不限本地区
                    NeedsSelection = false,
                    // CanTargetSelf 缺省 false ⇒ 自动排除来源卡自身（这就是卡文的"**其他**"）
                },
                Actions = new Array<EffectAction>
                {
                    // 群体"消灭"：集合来自上面的 Target（`MassMode.AllInArea`），本动作不取单目标
                    new EffectAction { Verb = ActionVerb.Destroy },
                },
                Duration = "瞬时",
                FaqNote = "全场所有其他角色（不分敌我、跨全部地区）同时被消灭；自身不在集合内。"
                        + "群体集合不按『被指定为目标』判定 ⇒ 屏障不拦。",
            });
        }
    }
}
