using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM058 “弹簧刀”钱宁（角色 / 人类·罪犯 / 费用 3）。
    ///
    /// 卡文：触发：当一个本方罪犯成为敌方卡牌的目标时，其操控者需额外支付1，否则终止该卡牌。
    ///       现身触发：移除本地区上所有敌方势力标志。
    ///
    /// 第一条由打出牌的取目标事件收集，另行锁定原打出条目并向敌方打出者征收。
    ///
    /// 第 ② 条要点：
    ///  · 「现身触发」＝`UncoverTrigger`（翻面成为正面角色时）；卡文无「强制」⇒ 可选。
    ///  · 「移除本地区上所有敌方势力标志」＝`RemoveToken{"势力标志","全部","对手","本地区"}`
    ///    （先例 JC095 唐·格鲁尼：不走遏制 X 的分配窗，直接清掉该地区对手的全部势力标志）。
    /// </summary>
    public static class WM058_tanhuangdaoqiansi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM058_tanhuangdaoqiansi", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM058_1_EnemyPlayTax",
                CardText = "触发：当一个本方罪犯成为敌方卡牌的目标时，该敌方卡牌的操控者需额外支付1，否则终止该卡牌。",
                Timing = EffectTiming.OnBecomeTarget,
                Scope = ZoneScope.AreaZone,
                Forced = false,   // 普通触发默认可放弃（规则书 8.3.3／十问 §6.4；卡文无「强制」）
                EventCardRelation = "敌方",
                EventSubjectRelation = "本方",
                EventSubjectFilter = "子类别:罪犯;朝向:正面",
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.PayOrTerminateCausePlay, Args = new Array<string> { "1" } },
                },
            });

            // ② 现身触发：移除本地区上所有敌方势力标志
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM058_2_UncoverRemoveEnemyMarksInArea",
                CardText = "现身触发：移除本地区上所有敌方势力标志。",
                Timing = EffectTiming.UncoverTrigger,
                Scope = ZoneScope.AreaZone,
                Forced = false,                          // 卡文无「强制」
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.RemoveToken,
                        Args = new Array<string> { "势力标志", "全部", "对手", "本地区" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "翻面时把本地区上对手的势力标志全部移除（不走「遏制X」的按地区分配窗口）。",
            });
        }
    }
}
