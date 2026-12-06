using Script.Game.Entities;

namespace Script.Data.Effects
{
    /// <summary>
    /// 【2026-11】**效果型条目的文案口径唯一真源**：堆叠区（`StackManager.ToSnapshot` → `StackEntryUI`）
    /// 与触发排序窗（`StackEffectInstance.DisplayName/DisplayText` → `ChoiceRequest.OptionLabels/OptionTexts`）
    /// 必须显示同一套"卡名 + 卡文"，否则同一个触发在两个窗口里会出现两种说法
    /// （实测：排序窗条目名直接显示 `EffectId`，如 `JC031_1_DiscardOnDeck`，玩家看不出是哪张卡）。
    ///
    /// 卡文优先级（为什么是这个顺序）：
    ///  1. `Modes[ModeIndex].CardText` ——"选择一项"时**玩家实际选中的分支**，最精确；
    ///  2. `EffectData.CardText` ——该条效果的卡文小段（作者在 `Build` 里填）；
    ///  3. 来源卡**整段卡文** ——兜底：玩家卡 `PlayerCardData.Effects`（多段拼接）/ 地区卡 `WinTriggerEffect`，去掉 FAQ；
    ///  4. 空串 —— 调用方回退旧占位（"来源卡名·效果"/"效果发动"）。
    ///
    /// 注意：**绝不能**用 `Effects[i]` 与 `EffectDataList[i]` 按索引对应——实测存在"一段 Effects 含多个效果"
    /// （如 BQ001/BH011 一条字符串塞持续+触发），数量/顺序会错位。所以第 2 级只能靠作者显式填写。
    /// </summary>
    public static class EffectDisplayText
    {
        /// <summary>效果型条目要显示的**真实卡文**（可能为空＝未填且来源卡无卡文）。</summary>
        public static string CardText(EffectData effect, int modeIndex, CardInstance source)
        {
            if (effect != null)
            {
                var mode = (effect.Modes != null && modeIndex >= 0 && modeIndex < effect.Modes.Count)
                    ? effect.Modes[modeIndex] : null;
                if (mode != null && !string.IsNullOrEmpty(mode.CardText)) return mode.CardText;
                if (!string.IsNullOrEmpty(effect.CardText)) return effect.CardText;
            }
            return FullSourceCardText(source);
        }

        /// <summary>
        /// 【NP02-E·2026-11-21】"选择两项，你可以重复选择同一项"条目要显示的卡文：
        /// 把**玩家实际选中的两项**按顺序拼出来（带 `1· ` / `2· ` 序号）。
        ///
        /// 为什么不能沿用 `CardText(effect, modeIndex, …)`：多模式条目 `ModeIndex = -1`
        /// ⇒ 会回退到**整段卡文**（四个分支全列），对手看不出"到底选了哪两条"，
        /// 而响应窗口恰恰需要这个信息。空 ⇒ 调用方回退原口径。
        /// </summary>
        public static string CardTextForPicks(EffectData effect,
            System.Collections.Generic.IList<Script.Game.Entities.StackModePick> picks, CardInstance source)
        {
            if (effect == null || picks == null || picks.Count == 0) return null;
            var parts = new System.Collections.Generic.List<string>();
            foreach (var p in picks)
            {
                var mode = effect.ModeAt(p?.ModeIndex ?? -1);
                if (mode == null) continue;
                string text = !string.IsNullOrEmpty(mode.CardText)
                    ? mode.CardText
                    : (!string.IsNullOrEmpty(mode.Label) ? mode.Label : null);
                if (string.IsNullOrEmpty(text)) continue;
                parts.Add($"{parts.Count + 1}· {text}");
            }
            return parts.Count > 0 ? string.Join("\n", parts) : null;
        }

        /// <summary>来源卡整段卡文（玩家卡 `Effects` 多段拼接 / 地区卡 `WinTriggerEffect`），去掉 FAQ 之后的内容。</summary>
        public static string FullSourceCardText(CardInstance source)
        {
            if (source == null) return null;
            var player = source.PlayerTemplate;
            if (player?.Effects != null && player.Effects.Count > 0)
            {
                var sb = new System.Text.StringBuilder();
                foreach (var s in player.Effects)
                {
                    if (string.IsNullOrEmpty(s)) continue;
                    if (sb.Length > 0) sb.Append('\n');
                    sb.Append(s);
                }
                return TrimFaq(sb.ToString());
            }
            var area = source.AreaTemplate;
            if (area != null) return TrimFaq(area.WinTriggerEffect);
            return null;
        }

        /// <summary>去掉"FAQ…"之后的补充说明（面板放不下，且 FAQ 不是本效果卡文）。
        /// 整段**只有** FAQ（"FAQ" 就在开头）时返回 null——那不是卡文，别把它当卡文显示。</summary>
        public static string TrimFaq(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            int i = text.IndexOf("FAQ", System.StringComparison.Ordinal);
            if (i == 0) return null;
            if (i > 0) text = text.Substring(0, i);
            return text.Trim();
        }

        /// <summary>
        /// 来源卡**卡名**（形态覆盖名 → 玩家卡模板名 → 秘社/地区等模板名）。
        /// `CardInstance.EffectiveCardName` 只覆盖玩家卡（秘社/地区恒返回空），故此处再回落 `Template.CardName`。
        /// </summary>
        public static string CardNameOf(CardInstance source)
        {
            if (source == null) return null;
            string name = source.EffectiveCardName;
            if (!string.IsNullOrEmpty(name)) return name;
            return source.Template?.CardName;
        }

        /// <summary>
        /// 触发排序窗的**条目名**：卡名（玩家一眼能认出是哪张卡）→ `EffectId`（无来源卡时的最后兜底）。
        /// 旧实现恒取 `EffectId`，排序窗里显示成 `JC031_1_DiscardOnDeck` 这样的编号（用户实测）。
        /// </summary>
        public static string EntryName(EffectData effect, CardInstance source)
        {
            string name = CardNameOf(source);
            if (!string.IsNullOrEmpty(name)) return name;
            if (!string.IsNullOrEmpty(effect?.EffectId)) return effect.EffectId;
            return "入堆叠效果";
        }

        /// <summary>旧占位文本：`&lt;来源卡名&gt;·效果` → `效果发动`（连卡名都没有时）。</summary>
        public static string PlaceholderText(CardInstance source)
        {
            string name = CardNameOf(source);
            return string.IsNullOrEmpty(name) ? "效果发动" : $"{name}·效果";
        }
    }
}
