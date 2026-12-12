using Godot;
using Script.Data.Effects;
using Script.Game.Entities;

namespace Script.Manager
{
    /// <summary>
    /// 【2026-11-10 用户裁定为 BUG 后落地】卡面固有关键词「**此刻是否真的成立**」的唯一判据。
    ///
    /// 背景：`PlayerCardData.HasInherentKeyword(kw)` 只看模板里有没有一条 `ContinuousGrants` 授予该 Keyword，
    /// **完全不看那条持续效果的前提**（`PrereqSpec`）。而「【隐秘】机动」「【暴露】声望」「【隐秘】传闻」
    /// 这类前缀关键词的语义是「本方秘社有对应标志时才成立」，用模板级判定会：
    ///  · 在 `HasActiveKeyword` / 词条计数 / 检索筛选里**恒为 true**（多算、放水方向）；
    ///  · 在 `TriggerRegistry` 的卡面固有触发收集里，让关键词在标志不足时**照样触发**（静默多触发）。
    ///
    /// 分工（别在这里写第二套）：
    ///  · 模板「**声明过**」这个关键词 ⇒ 继续用 `HasInherentKeyword`（构筑与印刷筛选）；
    ///  · 此刻「**是否提供**」这个关键词 ⇒ 用本类，前提判定复用 `EffectEngine.EvaluatePrereq`（唯一判据）。
    ///
    /// ⚠ 本类**不修改** `HasInherentKeyword` 的默认值／判定条件：那是已测原语，且 15+ 个消费点里
    /// 有一批本就该按"卡面印刷"读（例如构筑与印刷检索）。本类只供
    /// 「此刻生效」类判定点显式调用 —— 属于「加」不是「改」。
    /// </summary>
    public static class InherentKeywordRule
    {
        /// <summary>
        /// 该卡此刻是否**真的**由卡面固有效果提供 <paramref name="keyword"/>（尊重 `PrereqSpec`）。
        ///
        /// 只认 `Timing=Continuous` 且 `ContinuousGrants` 里确实授予该词的条目；
        /// 同一模板可有多条授予（不同前提）⇒ 只要有一条前提成立即为 true。
        /// `ee == null`（极端降级）⇒ 按旧口径只看声明，**不静默拒绝**。
        /// 运行期授予（`card.HasKeyword`）不在本方法职责内，由调用方自行 `||` 合并。
        /// </summary>
        public static bool HasActiveInherentKeyword(CardInstance card, string keyword, EffectEngine ee)
            => HasInherentGrant(card, keyword, e => ee == null || ee.EvaluatePrereq(card, e));

        // 手牌与快照中的实例都能通过秘社计数判定条件公开。
        public static bool HasCouncilGatedPublic(CardInstance card, ZoneManager zones)
            => HasInherentGrant(card, "公开", e => e.PrereqSpec is { Kind: PrereqKind.CouncilMark } spec
                && CouncilMarks.MeetsPrerequisite(zones, card.ControllerId, spec.Param, spec.Amount));

        private static bool HasInherentGrant(CardInstance card, string keyword,
            System.Func<EffectData, bool> meetsPrereq)
        {
            var tmpl = card?.PlayerTemplate;
            if (tmpl?.EffectDataList == null || card.TextBlanked || string.IsNullOrEmpty(keyword)) return false;
            if (card.ExternalKeywordDenial?.Invoke(card, keyword) == true) return false;

            foreach (var e in tmpl.EffectDataList)
            {
                if (e == null || e.IsAura || e.GrantToHost || e.Timing != EffectTiming.Continuous || e.ContinuousGrants == null) continue;
                bool grants = false;
                foreach (var g in e.ContinuousGrants)
                {
                    if (g != null && g.Kind == "Keyword" && g.Value == keyword) { grants = true; break; }
                }
                if (!grants) continue;

                if (!meetsPrereq(e))
                {
                    GD.Print($"[固有关键词] {tmpl.CardName} 的【{keyword}】前提不满足（{e.EffectId}）→ 不成立");
                    continue;
                }
                return true;
            }
            return false;
        }
    }
}
