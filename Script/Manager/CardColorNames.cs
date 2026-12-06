using Script.Enums;

namespace Script.Manager
{
    /// <summary>
    /// 【NP02-D·2026-11-15】**卡牌颜色中文名 ↔ `CardColor`** 的唯一映射（禁止第二份）。
    ///
    /// 两个消费者：
    ///  · 牌库检索筛选 `DeckSearchFilter`（`派系:红` / `颜色:黑`）；
    ///  · 光环按颜色筛选 `EffectData.AuraFilterColor`（CQ017「所有本地区的其他本方【灰】角色获得…」）。
    ///
    /// 口径（规则书 02 §2.2）：颜色是**卡牌颜色列表**（`PlayerCardData.Colors`，多色可含多个），
    /// 与"魔法领域"（`MagicDomains`）是两个独立维度；`中立` 按 02 章映射到**棕**。
    /// </summary>
    public static class CardColorNames
    {
        /// <summary>中文颜色名 → `CardColor`。未登记的名字返回 false（调用方 fail-closed，绝不退化成"全匹配"）。</summary>
        public static bool TryParse(string name, out CardColor color)
        {
            switch (name)
            {
                case "棕": case "中立": color = CardColor.Brown; return true;
                case "黄": color = CardColor.Yellow; return true;
                case "白": color = CardColor.White; return true;
                case "绿": color = CardColor.Green; return true;
                case "灰": color = CardColor.Gray; return true;
                case "紫": color = CardColor.Purple; return true;
                case "蓝": color = CardColor.Blue; return true;
                case "黑": color = CardColor.Black; return true;
                case "红": color = CardColor.Red; return true;
                default: color = CardColor.Brown; return false;
            }
        }

        /// <summary>
        /// 逗号分隔的颜色清单与一组卡牌颜色求交（**并集语义**：任一项命中即 true）。
        /// 空项跳过；**全部项都无法解析 ⇒ false + `allInvalid=true`**（fail-closed，
        /// 防止「写错颜色名」静默变成"不限颜色"）。
        /// </summary>
        public static bool MatchesAny(System.Collections.Generic.IEnumerable<CardColor> colors, string list, out bool allInvalid)
        {
            allInvalid = false;
            if (colors == null || string.IsNullOrEmpty(list)) return false;
            bool anyParsed = false;
            foreach (var part in list.Split(','))
            {
                string name = part.Trim();
                if (name.Length == 0) continue;
                if (!TryParse(name, out var want))
                {
                    Godot.GD.PushWarning($"[CardColorNames] 未登记的颜色名「{name}」（清单='{list}'）→ 该项被跳过");
                    continue;
                }
                anyParsed = true;
                foreach (var c in colors) if (c == want) return true;
            }
            if (!anyParsed)
            {
                allInvalid = true;
                Godot.GD.PushWarning($"[CardColorNames] 颜色清单「{list}」全部无法解析 → 判定为不匹配（fail-closed）");
            }
            return false;
        }
    }
}
