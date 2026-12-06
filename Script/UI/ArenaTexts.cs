using System;
using System.Collections.Generic;
using Godot;
using Script.Enums;

namespace Script.UI
{
    /// <summary>
    /// 战场文案与枚举中文名的**唯一口径**。
    ///
    /// 来源：这些成员原先挂在被删除的单机热座 `Arena`（`Arena.Layout.cs`）上，但它们是**纯静态、无状态**的，
    /// 且被联机战场 `ArenaOl`（费用池）与 `CardUI`（领域标签）实际引用。
    /// 删掉 `Arena` 后不能跟着消失，故整体迁到本类，引用方改为 `ArenaTexts.*`。
    ///
    /// 纪律：只放"枚举 → 中文/图标"的映射，不放任何布局或状态。
    /// </summary>
    public static class ArenaTexts
    {
        /// <summary>颜色枚举 → 中文名（与 Enums.cs 注释保持一致）。</summary>
        public static readonly Dictionary<CardColor, string> ColorCn = new()
        {
            { CardColor.Brown, "棕" }, { CardColor.Yellow, "黄" }, { CardColor.White, "白" },
            { CardColor.Green, "绿" }, { CardColor.Gray, "灰" }, { CardColor.Purple, "紫" },
            { CardColor.Blue, "蓝" }, { CardColor.Black, "黑" }, { CardColor.Red, "红" },
        };

        /// <summary>领域枚举 → 中文名（与 Enums.cs 注释保持一致）。</summary>
        public static readonly Dictionary<MagicDomain, string> DomainCn = new()
        {
            { MagicDomain.Mind, "心灵" }, { MagicDomain.Divine, "神圣" },
            { MagicDomain.Star, "星空" }, { MagicDomain.Death, "死亡" }, { MagicDomain.Blood, "鲜血" },
        };

        /// <summary>
        /// 【2026-11-20】忠诚显示的**行首文案**：只留「忠诚」两个字。
        /// 原先是两行（「颜色忠诚：…」「领域忠诚：…」），用户要求删掉颜色/领域两个限定词、
        /// 两行并成一行——合并后这两个词纯属噪音（图标本身已区分颜色与魔法领域）。
        /// </summary>
        public const string LoyaltyPrefix = "忠诚：";

        /// <summary>
        /// 【2026-11-20】一条忠诚显示项：`IsColor` 决定取颜色图元还是领域图元，
        /// `Value` 是枚举值，`Count` 是点数。UI 层（`ArenaOl.RefreshLoyaltyIcons`）据此拼
        /// 「图标 + 数字」的**不可分割**单元（图标与数字必须在同一个 HBox 里，换行只会在单元之间发生）。
        /// 顺序＝先颜色（枚举定义序、跳过中立棕）、后领域（枚举定义序），只出正值。
        /// </summary>
        public class LoyaltyItem
        {
            public bool IsColor;
            public int Value;
            public int Count;
        }

        /// <summary>
        /// 把颜色/领域忠诚摊平成有序的显示项列表（0 值跳过，中立棕无图元也跳过）。
        /// 纯数据、不碰布局，方便单测直接断言顺序与数值。
        /// </summary>
        public static List<LoyaltyItem> LoyaltyItems(Dictionary<CardColor, int> colors,
            Dictionary<MagicDomain, int> domains)
        {
            var items = new List<LoyaltyItem>();

            foreach (CardColor c in Enum.GetValues(typeof(CardColor)))
            {
                if (c == CardColor.Brown) continue;   // 中立无图元（与 DeckFilterIcons 一致）
                int v = (colors != null && colors.TryGetValue(c, out int cv)) ? cv : 0;
                if (v <= 0) continue;
                if (string.IsNullOrEmpty(DeckFilterIcons.ColorName(c))) continue;
                items.Add(new LoyaltyItem { IsColor = true, Value = (int)c, Count = v });
            }

            foreach (MagicDomain d in Enum.GetValues(typeof(MagicDomain)))
            {
                int v = (domains != null && domains.TryGetValue(d, out int dv)) ? dv : 0;
                if (v <= 0) continue;
                if (string.IsNullOrEmpty(DeckFilterIcons.DomainName(d))) continue;
                items.Add(new LoyaltyItem { IsColor = false, Value = (int)d, Count = v });
            }

            return items;
        }

        /// <summary>取某一项的图元（颜色/领域两条映射，均带缓存）。</summary>
        public static Texture2D LoyaltyIcon(LoyaltyItem item)
        {
            if (item == null) return null;
            return item.IsColor
                ? DeckFilterIcons.ColorIcon((CardColor)item.Value)
                : DeckFilterIcons.DomainIcon((MagicDomain)item.Value);
        }
    }
}
