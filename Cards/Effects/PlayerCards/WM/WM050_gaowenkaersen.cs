using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM050 高文·卡尔森（角色）。
    ///
    /// 卡文：
    ///   【暴露】公开
    ///   【隐秘】传闻
    ///   持续：若位于黄昏地区，或本地区有梦境，或其上封印有卡牌，高文·卡尔森获得声望和屏障并具有【圣】。
    ///   持续：双方秘社上每有一个【暴露】，高文·卡尔森就获得额外的［黑刀］［黑刀］和+1防御力。
    ///
    /// 本文件承载三条关键词/持续授予段（其余见 WM050-4 的按计数缩放）：
    ///  · WM050-3「位于黄昏地区 / 本地区有梦境 / 其上封印有卡牌」三选一 → `PrereqSpec.AnyOf` 三个子前提
    ///    （2026-11-28 补齐 `LocalAreaHasSubCategoryCard` / `SelfHasSealedCards` 两个 Kind；
    ///    「黄昏地区」用现成的 `AreaHasSubCategory`，判的是**地区子类别**、不是"地区上有 TK002"）。
    ///  · WM050-4「双方秘社上每有一个【暴露】⇒ 额外［黑刀］［黑刀］＋1 防御力」＝
    ///    按阵营拆成两条按计数缩放的持续授予（`ScaleExpr="计数:秘社标志:暴露:自己"` /
    ///    `"…:对手"`，每条 `ContinuousGrant.Amount × N`，合计＝双方之和）。
    ///    ⚠ 为什么要拆：`CountCouncilMark` 只登记 `自己`/`对手`，没有 `双方` 这个阵营段；
    ///    两块集合互不相交 ⇒ 拆开后相加是**精确等价**，不是近似。
    /// </summary>
    public static class WM050_gaowenkaersen_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM050_gaowenkaersen", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 【暴露】公开
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM050_1_PublicIfExposed",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.HandZone,
                ContinuousPrereq = "本方秘社有【暴露】标志",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.CouncilMark,
                    Param = CouncilMarks.Exposed,
                    Amount = 1,
                },
                ContinuousEffect = "【暴露】公开",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "公开", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                CardText = "【暴露】公开",
                FaqNote = "本方秘社有【暴露】标志时本卡具有公开：不能用手牌把它秘密派遣为暗藏者。",
            });

            // ② 【隐秘】传闻
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM050_2_FamousIfSecret",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "本方秘社有【隐秘】标志",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.CouncilMark,
                    Param = CouncilMarks.Secret,
                    Amount = 1,
                },
                ContinuousEffect = "【隐秘】传闻",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = FamousKeywordRule.Keyword, Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                CardText = "【隐秘】传闻",
                FaqNote = "本方秘社有【隐秘】标志时本卡才具有传闻。",
            });

            // ③ 持续：位于黄昏地区／本地区有梦境／其上封印有卡牌（**任一**）⇒ 声望＋屏障＋【圣】
            //
            // 【2026-11-28·D09 接入】三个子前提现在都已有对应 Kind（本轮新增两个）：
            //  · 「位于黄昏地区」＝ `AreaHasSubCategory{"黄昏"}`（地区实例授予 ∪ 模板，TK002 授予的可见）；
            //  · 「本地区有梦境」＝ `LocalAreaHasSubCategoryCard{"梦境"}`（本地区里有一张**梦境**牌，
            //    卡文没写「本方」⇒ 不限阵营）；
            //  · 「其上封印有卡牌」＝ `SelfHasSealedCards`（布尔开关，张数不放大授予量）。
            // 「【圣】」＝**神圣魔法领域图标**（`MagicDomain.Divine`，见 JC081 注释：具有【圣】图标＝神圣领域），
            // 不是关键词 ⇒ 走 `MagicDomain` 通道，`MagicDomains` 供其他效果/UI 识别。
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM050_3_RenownGuardDivineIfDuskDreamOrSealed",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "位于黄昏地区／本地区有梦境／其上封印有卡牌（任一）",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    AnyOf = new Array<ContinuousPrereqSpec>
                    {
                        new ContinuousPrereqSpec { Kind = PrereqKind.AreaHasSubCategory, Param = "黄昏" },
                        new ContinuousPrereqSpec { Kind = PrereqKind.LocalAreaHasSubCategoryCard, Param = "梦境" },
                        new ContinuousPrereqSpec { Kind = PrereqKind.SelfHasSealedCards, Amount = 1 },
                    },
                },
                ContinuousEffect = "获得声望和屏障并具有【圣】",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "声望", Amount = 1 },
                    new EffectGrant { Kind = "Keyword", Value = "屏障", Amount = 1 },
                    new EffectGrant { Kind = "MagicDomain", Value = "Divine", Amount = 1 },   // 【圣】＝神圣领域图标
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                CardText = "持续：若位于黄昏地区，或本地区有梦境，或其上封印有卡牌，高文·卡尔森获得声望和屏障并具有【圣】。",
                FaqNote = "三条**或**关系，各自单独成立即可，只给一份（不按成立条数叠加）；" +
                          "三条全不成立时同时失去。地区进出、封印/解封、梦境牌进出本地区都会即时重算。",
            });

            // ④ 持续：双方秘社上每有一个【暴露】，额外［黑刀］［黑刀］和 +1 防御力
            //
            // ⚠ 「**双方**」不能写成一条 `计数:秘社标志:暴露:双方`：`CountCouncilMark`
            //   （EffectValueResolver.cs:597）只登记 `自己`/`对手`，「双方」会 fail-closed 成 0
            //   （实测告警原文：「未登记的阵营『双方』（自己/对手）→ 按 0 处理」）。
            //   两块集合互不相交（本方秘社 ≠ 对手秘社），故拆成"自己 + 对手"两条是**精确等价**而非近似：
            //   每条各自按自己的 N 缩放，授予量相加 ⇒ 合计 = (N自 + N对) 份，与卡文一致。
            //   拆条不引入重复计数（`_continuousRegistry` 的键是 卡UID+EffectId，两条互不覆盖）。
            AddExposedScaledGrant(data, "WM050_4a_BlackBladesPerOwnExposed",
                "计数:秘社标志:暴露:自己", "本方秘社");
            AddExposedScaledGrant(data, "WM050_4b_BlackBladesPerEnemyExposed",
                "计数:秘社标志:暴露:对手", "对手秘社");
        }

        /// <summary>「每有一个【暴露】⇒［黑刀］［黑刀］＋1 防御力」按指定阵营的秘社标志数缩放。</summary>
        private static void AddExposedScaledGrant(PlayerCardData data, string effectId, string scaleExpr, string sideName)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = effectId,
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = $"{sideName}每有 1 个【暴露】⇒［黑刀］［黑刀］＋1 防御力",
                PrereqSpec = new ContinuousPrereqSpec { ScaleExpr = scaleExpr },
                ContinuousEffect = $"{sideName}每有一个【暴露】，高文·卡尔森获得［黑刀］［黑刀］和 +1 防御力",
                Duration = "常驻",
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                ContinuousGrants = new Array<EffectGrant>
                {
                    // ［黑刀］×2：图标通道；`FoldIconAttributePairs` 自动补 `Attribute:战斗 ×2`
                    new EffectGrant { Kind = "Icon", Value = "黑刀", Amount = 2 },
                    // +1 防御力：防御**没有对应图标**，只走属性通道
                    new EffectGrant { Kind = "Attribute", Value = "防御", Amount = 1 },
                },
                CardText = "持续：双方秘社上每有一个【暴露】，高文·卡尔森就获得额外的［黑刀］［黑刀］和+1防御力。",
                FaqNote = "双方秘社的【暴露】标志一起数（本方一条、对手一条，各自按数量缩放后相加）；"
                        + "每 1 个给 2 个［黑刀］和 1 点防御力，标志增减即时重算，一个都没有时无加成。",
            });
        }
    }
}
