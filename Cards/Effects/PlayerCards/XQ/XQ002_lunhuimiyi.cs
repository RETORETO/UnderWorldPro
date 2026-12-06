using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XQ
{
    /// <summary>
    /// XQ002 轮回秘仪 效果（事务卡，法术/命运，帷幕守望，费用 3）。
    /// 卡文：**行动：将轮回秘仪和目标玩家墓地中的所有牌洗入其拥有者的牌库。遏制1。**
    ///
    /// 实现：
    ///  · 事务卡打出即结算 ＝ `OnSorceryCast`；「行动」＝ `PlayTiming.MainPhase`。
    ///  · 目标 ＝ `Kind=Player`（`NeedsSelection`，K24：入堆叠前选定并锁定到 `_currentTargetPlayerId`）；
    ///    卡文只写"目标玩家"⇒ 任意玩家（含自己），不加 `Restrictions`。
    ///  · 动作链（顺序照卡文）：
    ///    ① `ShuffleIntoDeck{"自身"}`——**轮回秘仪自己**洗回其拥有者牌库；
    ///    ② `ShuffleIntoDeck{"目标玩家墓地"}`——该玩家墓地**所有**牌各回**自己的**拥有者牌库（不筛）；
    ///    ③ `Curb{"1","对手"}`——「遏制1」＝该玩家（默认施术者的对手）自选移除 1 个势力标志。
    ///  · 本批修了两处引擎口径才让这张卡成立：
    ///    ⓐ `ShuffleIntoDeck` 的 `"目标玩家墓地/手牌"` 原先只认 `target?.OwnerId`（**卡**目标），
    ///      玩家目标锁的是玩家号 ⇒ 永远落到"对手"，玩家选了自己也照样洗对手墓地；
    ///    ⓑ 事务卡的收尾落位原是"不在墓地就收进墓地"⇒ 把刚洗进牌库的本卡又拽回墓地；
    ///      现改为"只有仍在堆叠区/手牌（＝效果没动它）才收进墓地"，尊重效果指定的落点。
    /// </summary>
    public static class XQ002_lunhuimiyi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XQ002_lunhuimiyi", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ002_1_ShuffleSelfAndGraveyardThenCurb",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.MainPhase,       // 「行动」
                Forced = true,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Player,
                    NeedsSelection = true,
                    // 不加 Restrictions：卡文只写"目标玩家"＝任意玩家（含自己）
                },
                Actions = new Array<EffectAction>
                {
                    // ① 轮回秘仪自身 → 其拥有者牌库
                    new EffectAction
                    {
                        Verb = ActionVerb.ShuffleIntoDeck,
                        Args = new Array<string> { "自身" },
                    },
                    // ② 目标玩家墓地的所有牌 → 各自拥有者牌库
                    new EffectAction
                    {
                        Verb = ActionVerb.ShuffleIntoDeck,
                        Args = new Array<string> { "目标玩家墓地" },
                    },
                    // ③ 遏制1
                    new EffectAction
                    {
                        Verb = ActionVerb.Curb,
                        Args = new Array<string> { "1", "对手" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "把轮回秘仪自身与目标玩家墓地的所有牌洗回各自拥有者的牌库，然后那名玩家（默认你的对手）"
                        + "移除 1 个自己的势力标志。",
            });
        }
    }
}
