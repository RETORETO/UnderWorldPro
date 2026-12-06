using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM089 未解之谜（事务卡 / 超自然·隐秘对抗）。
    ///
    /// 卡文：
    ///   隐秘：+12
    ///   非资产 传闻 未解之谜不能正面打出。
    ///
    /// 落地十问要点：
    ///  · 「隐秘：+12」是卡数据 `SecretValue`，**不是效果**（效果里再写会加两遍）。
    ///  · 「非资产」＝ `KeywordEffects.NonAsset()`。
    ///  · 「传闻」＝ 持续授予关键词（触发模板由引擎按关键词合成）。
    ///  · 「不能正面打出」＝ **卡数据** `PlayerCardData.CannotBePlayedNormally`，不是 `StaticKind`：
    ///    静止效果要"卡在场"才生效，而这条限制恰恰在卡不在场上时成立（换作 `Static` 会完全失效）。
    ///    ⚠ 待确认：卡数据 `Cost=-1`，本卡只能经其他效果进场/使用；若后续卡文明确"可以背面朝上打出"，
    ///    这里应改走 `SecretPlan` 而不是继续保持"完全不能打出"。
    /// </summary>
    public static class WM089_weijiezhimi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM089_weijiezhimi", Build);

        private static void Build(PlayerCardData data)
        {
            // 「不能正面打出」写在卡数据上（本条限制在卡不在场时也成立）
            data.CannotBePlayedNormally = true;

            // ① 非资产
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "WM089_1_NonAsset";
            data.EffectDataList.Add(nonAsset);

            // ② 传闻
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM089_2_Famous",
                Timing = EffectTiming.Continuous,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "传闻",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = FamousKeywordRule.Keyword, Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "本卡具有传闻（被效果从手牌/牌库置入墓地时封印到目标角色上）。",
            });
        }
    }
}
