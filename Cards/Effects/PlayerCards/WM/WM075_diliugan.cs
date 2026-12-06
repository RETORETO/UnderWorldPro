using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM075 第六感（附属 / 状态·心灵 / 梦境行者 / 费用1）。
    ///
    /// 卡文：
    ///   隐秘：+4
    ///   非资产
    ///   传闻
    ///   结附于目标角色
    ///   持续：受此结附的角色获得［白眼］，若该角色是宿主，则改为获得［黑眼］。
    ///
    /// 落地情况：
    ///  · ① 「隐秘：+4」＝卡数据 `SecretValue = 4`。
    ///  · ② 「非资产」＝`KeywordEffects.NonAsset()`。
    ///  · ③ 「传闻」＝**持续授予关键词**（`ContinuousGrants{Keyword 传闻}`）。卡面固有即生效；
    ///    触发模板由 `TriggerRegistry.CollectInherentKeywordTriggers` 按关键词合成，本侧**不写** `Famous()`。
    ///  · ④ 「结附于目标角色」＝`TargetRules{Kind=Character}`（**不限归属**，双方角色都能结附；卡文没写"本方"）。
    ///  · ⑤ 用户 2026-11-12 裁定：持续互斥二选一。HostSubCategory 的「宿主」/「!宿主」
    ///    两支分别授予黑眼/白眼；重算时撤销旧支，离场撤销本卡授予。
    ///    「宿主」是角色子类别，不是 HostKind 所判的结附对象大类。
    /// </summary>
    public static class WM075_diliugan_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM075_diliugan", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 隐秘：+4
            data.SecretValue = 4;

            // ④ 结附于目标角色（不限归属）
            data.TargetRules = new Array<TargetRule>
            {
                new TargetRule { Kind = TargetKind.Character },
            };

            // ② 非资产
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "WM075_2_NonAsset";
            data.EffectDataList.Add(nonAsset);

            // ③ 传闻（卡面固有 → 只声明持续授予关键词）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM075_3_Famous",
                Timing = EffectTiming.Continuous,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "传闻",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = FamousKeywordRule.Keyword, Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "本卡具有传闻：被效果从手牌/牌库置入墓地时封印到目标角色上。",
            });

            // ⑤ 用户 2026-11-12 裁定：持续互斥二选一；只改变本卡授出的图标。
            data.EffectDataList.Add(Vision("WM075_4a_WhiteEyeForNonHost", "!宿主", "白眼", "先手调查"));
            data.EffectDataList.Add(Vision("WM075_4b_BlackEyeForHost", "宿主", "黑眼", "调查"));
        }

        private static EffectData Vision(string id, string sub, string icon, string attribute)
            => new EffectData
            {
                EffectId = id,
                Timing = EffectTiming.Continuous,
                CardText = "持续：受此结附的角色获得［白眼］，若该角色是宿主，则改为获得［黑眼］。",
                PrereqSpec = new ContinuousPrereqSpec { Kind = PrereqKind.HostSubCategory, Param = sub },
                GrantToHost = true,
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Icon", Value = icon, Amount = 1 },
                    new EffectGrant { Kind = "Attribute", Value = attribute, Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "用户 2026-11-12 裁定：宿主子类别获得黑眼，否则白眼；两支互斥。类别变化撤销旧支再施加新支；不删除角色印刷图标或其他来源的图标。",
            };
    }
}
