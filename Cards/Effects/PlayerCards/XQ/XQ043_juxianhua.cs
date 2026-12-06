using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XQ
{
    /// <summary>
    /// XQ043 具现化 效果（附属卡，子类别 结界，费用 2，白；结附于目标地区）。
    /// 卡文：**所有位于具现化所结附地区内的灵体角色，其能力栏内的所有［白眼］［白刀］［白星］
    ///       能力图标分别替换为［黑眼］［黑刀］［黑星］。**
    ///
    /// 实现：
    ///  · 打出目标＝**地区**（`TargetRule.Make(TargetKind.Area)`，与 XQ042 幻华同款）：结附地区的附属进
    ///    `AttachedZone`、`AttachedTo == null`、`ZoneDetailId` ＝所结附地区 UID。
    ///    卡文虽未复述"结附于目标地区"（措辞是"具现化**所结附地区**内"），但已明确本卡是**结附于地区**的附属；
    ///    且附属卡必须有 `TargetRules` 才能打出（否则 `IsLegalPlayTarget` 一律 false）。
    ///  · 持续图标替换＝`EffectData.IconRewrites`（本批新增）。**三对三必须写三条**：
    ///    一条 `IconRewriteSpec` 只承载一个 `DstIcon`（白眼→黑眼／白刀→黑刀／白星→黑星）。
    ///  · 受影响范围＝`IconRewriteVictim.CharactersInAttachedAreaWithKeyword` + `Param="灵体"`：
    ///    判定为"受害卡与本卡同一地区（`ZoneDetailId` 相等）且**具有灵体关键字**、且为正面角色"。
    ///    【P01·2026-11-13】"灵体"是**关键字**而非子类别（如 XQ041 启迪之梦子类别只有`梦境`，
    ///    靠常驻授予拿到【灵体】）⇒ 旧实现用 `HasSubCategory` 会漏掉真灵体、又误伤同名子类别。
    ///    只换角色、不换暗藏者（卡文写"灵体**角色**"；暗藏者按项目口径不算角色）。
    /// </summary>
    public static class XQ043_juxianhua_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XQ043_juxianhua", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Godot.Collections.Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Area),
            };

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ043_A_RewriteSpiritIconsInArea",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AttachTarget,   // 结附于地区的附属在 AttachedZone（与 XQ042 同款）
                ContinuousPrereq = "常驻",
                ContinuousEffect = "所结附地区内的灵体角色：白眼→黑眼、白刀→黑刀、白星→黑星",
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                IconRewrites = new Array<IconRewriteSpec>
                {
                    new IconRewriteSpec
                    {
                        SrcIcons = new Array<string> { "白眼" },
                        DstIcon = "黑眼",
                        Victim = IconRewriteVictim.CharactersInAttachedAreaWithKeyword,
                        Param = "灵体",
                    },
                    new IconRewriteSpec
                    {
                        SrcIcons = new Array<string> { "白刀" },
                        DstIcon = "黑刀",
                        Victim = IconRewriteVictim.CharactersInAttachedAreaWithKeyword,
                        Param = "灵体",
                    },
                    new IconRewriteSpec
                    {
                        SrcIcons = new Array<string> { "白星" },
                        DstIcon = "黑星",
                        Victim = IconRewriteVictim.CharactersInAttachedAreaWithKeyword,
                        Param = "灵体",
                    },
                },
                Duration = "常驻",
                FaqNote = "本卡所结附地区内的灵体角色：先手类图标（白眼/白刀/白星）分别换成常规类（黑眼/黑刀/黑星）。"
                        + "只影响本地区、只影响灵体正面角色；本卡离场即还原。",
            });
        }
    }
}
