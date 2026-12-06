using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XQ
{
    /// <summary>
    /// XQ024 防暴警察 效果（角色，国家机构，费用 4；前缀「公开」）。
    /// 卡文：**公开 进场触发：将所有与防暴警察位于相同地区，且印刷费用小于或等于 3 的角色翻面为暗藏者。**
    ///
    /// 实现：
    ///  · 前缀 `公开` 显式装载（同 XQ016 / XQ048 的"漏装载"教训）。
    ///  · 时机 ＝ `EnterTrigger`。
    ///  · **群体**：`Target.MassMode = AllInArea`（集合由 `MassTargetPool.Collect` 取，动作序列对集合内每张卡各执行一次）。
    ///    － 地区 ＝ 缺省取**来源卡所在地区**（`source.ZoneDetailId`），与卡文"与防暴警察位于相同地区"一致；
    ///      **不要**设 `IsLocalZone`——那是"单目标候选"的地区限定字段，群体集合按 `TargetAreaId`/来源地区取，
    ///      两者混用只会造成"看着限了、其实没限"的错觉。
    ///    － **不设 `AllAreas`**：卡文明确"相同地区"，设了会全场清。
    ///    － `Filter = "费用<=3"`：`DeckSearchFilter` 的**印刷费用**比较（同一字段也被检索串使用）。
    ///    － `CanTargetSelf = true`：卡文没有"其他"措辞 ⇒ 按判据 ㉕ **默认允许取自身**。
    ///      它自己的印刷费用是 4、不满足"≤3"，所以实际不会被翻——**"防自伤"靠的是费用门槛，不是排除自身**。
    ///      写成 `false` 会让实现与卡文不一致（结构审计 ㉕ 直接红，实测踩到）。
    ///    － `IncludeCovert` 保持 false：暗藏者无需再翻面，排除后集合语义更精确。
    ///  · 动作 ＝ `Latent{"目标"}`（群体执行时 target 逐卡替换）。
    ///  · `Forced = false`：卡文只写"进场触发："、没有"强制/必须"
    ///    ⇒ 可放弃（《卡文落地十问》§三-3；2026-11-09 XQ/LC 卡文核查修正）。
    /// </summary>
    public static class XQ024_fangbaojingcha_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XQ024_fangbaojingcha", Build);

        private static void Build(PlayerCardData data)
        {
            // ---- 前缀：公开 ----
            var publicKw = KeywordEffects.Public();
            publicKw.EffectId = "XQ024_0_Public";
            data.EffectDataList.Add(publicKw);

            // ---- 进场触发：本地区印刷费用≤3 的角色全部翻面 ----
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ024_1_MassLatentCheapInAreaOnEnter",
                Timing = EffectTiming.EnterTrigger,
                Forced = false,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    MassMode = MassMode.AllInArea,
                    NeedsSelection = false,
                    Filter = "费用<=3",
                    // 【判据㉕·2026-11-02】卡文写"所有…角色"，**没有"其他"措辞** ⇒ 按项目口径
                    // **默认允许取自身**（`CanTargetSelf = true`）。防暴警察自己的**印刷费用是 4**，
                    // 本来就不满足"费用≤3"，所以永远不会真的把自己翻掉——
                    // **不要**用 `CanTargetSelf=false` 去"防止自伤"：那会让实现与卡文不一致，
                    // 结构审计（㉕「默认允许取自身」）会直接红。
                    CanTargetSelf = true,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Latent,
                        Args = new Array<string> { "目标" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "集合＝与防暴警察同一地区、印刷费用≤3 的**正面**角色（含敌方）；" +
                          "防暴警察自己印刷费用 4，不满足门槛，因此不会被翻面；已经是暗藏者的角色不在集合内。",
            });
        }
    }
}
