using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM021 秘闻记录官（角色 / 吸血鬼）。
    ///
    /// 卡文：
    ///   隐秘：+5
    ///   持续：在进行隐秘对抗时，你所展示的吸血鬼牌获得+2。
    ///
    /// 落地十问要点：
    ///  · 「隐秘：+5」**不是效果**，是卡数据 `PlayerCardData.SecretValue`（数据侧生成，本侧不声明）。
    ///    在效果里再写一条 `SecretDuel` 会把点数加两遍（WM083 已踩过同款）。
    ///  · 「持续：在进行隐秘对抗时…」＝ **持续型**展示加成 `SecretDuelShownBonus`，
    ///    与"本次隐秘对抗中…"（写在 `SecretDuel` 动作参数里的**本次型**）不是一回事：
    ///    持续型每次对抗都加，卡离场/前提不满足自动不加（`PersistentShownBonus` 逐卡重判）。
    ///  · 筛选串语法同 `DeckSearchFilter`：卡文写"吸血鬼牌"⇒ `子类别:吸血鬼`。
    /// </summary>
    public static class WM021_miwenjiluguan_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM021_miwenjiluguan", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM021_1_ShownVampireBonus",
                Timing = EffectTiming.Continuous,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "在进行隐秘对抗时，你所展示的吸血鬼牌获得+2",
                SecretDuelShownBonus = 2,
                SecretDuelShownBonusFilter = "子类别:吸血鬼",
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "只要本卡在场，你每次进行隐秘对抗时展示的吸血鬼牌点数 +2（对手展示的牌不加）。"
                        + "「隐秘：+5」是卡数据字段，不在效果里重复声明。",
            });
        }
    }
}
