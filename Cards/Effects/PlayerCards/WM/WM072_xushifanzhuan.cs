using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM072 虚实翻转（事务卡 / 策略）。
    ///
    /// 卡文：
    ///   非资产
    ///   行动：移除目标地区上的所有敌方势力标志，然后在该地区上放置等量的本方势力标志。
    ///
    /// 落地十问要点：
    ///  · 两句是「A，**然后** 等量 B」＝ **跨动作取值**：X ＝ 上一条动作**实际**移除的数量
    ///    （`ValueExpr="上一条动作数量"`，参数写 `$X`）。移除 0 个 ⇒ 放置 0 个（不是"白放一个"）。
    ///  · `RemoveToken` 的 4 个参数：`[标志类型, 数量, 归属, 地区]`＝`["势力标志","全部","对手","目标地区"]`；
    ///    `PlaceToken` 的 4 个参数：`[标志类型, 数量, 去重标签, 落点]`＝`["势力标志","$X","","目标地区"]`
    ///    —— 第 3 位是"同一广播窗口去重标签"，普通放置**必须留空**。
    ///  · `RemoveToken`（地区势力标志）与 `RemoveCounter`（卡上的标志）是**两份数据**，混用会静默不动。
    ///  · 「非资产」＝ `KeywordEffects.NonAsset()`。
    /// </summary>
    public static class WM072_xushifanzhuan_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM072_xushifanzhuan", Build);

        private static void Build(PlayerCardData data)
        {
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "WM072_1_NonAsset";
            data.EffectDataList.Add(nonAsset);

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM072_2_SwapEnemyMarksToOwn",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.MainPhase,
                NeedsAreaTarget = true,
                ValueExpr = "上一条动作数量",
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.RemoveToken,
                        Args = new Array<string> { "势力标志", "全部", "对手", "目标地区" },
                    },
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceToken,
                        Args = new Array<string> { "势力标志", "$X", "", "目标地区" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "行动：把目标地区上对手的势力标志全部移除，再在该地区放上**同样数量**的本方势力标志。"
                        + "对手在该地区没有标志时，前半段移除 0 个、后半段也不放（不会凭空 +1）。",
            });
        }
    }
}
