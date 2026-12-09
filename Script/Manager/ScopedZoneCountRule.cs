using System;
using Script.Enums;

namespace Script.Manager
{
    /// <summary>
    /// 新七/八段区域计数；五/六段仍由旧 CountZone 原样处理。
    /// 计数:区域:区:类别:阵营:子类别列表:全部/本地区/目标地区[:排除自身]
    /// 「地区在场」包含位于地区中的正面争夺区卡和附属。子类别列表为 OR，每张卡只计一次。
    /// 角色不含暗藏者；缺地区或参数拼错返回 Fail。
    /// 消费者：JZ069、WM060（本地区）；WM006（其他本方多类别）。
    /// </summary>
    public static class ScopedZoneCountRule
    {
        public static EffectValueResolver.ValueEvalResult Evaluate(string[] p,
            in EffectValueResolver.ValueContext ctx, out int value, out string reason)
        {
            value = 0;
            reason = null;
            if (p.Length < 7 || p.Length > 8) return Fail("区域计数须为七或八段", out reason);
            // 【WM060·2026-11-28】**阵营与地区一律先取触发快照**，未提供才实时兜底：
            // 下面"筛谁"（`self`）与 `EffectEngine.EffectController(source)` 的"放给谁"必须是同一基准，
            // 否则同一条效果会在两个基准之间撕裂（触发后来源被夺控/离场时尤其明显）。
            int self = ctx.SourceControllerAtTrigger is 1 or 2 ? ctx.SourceControllerAtTrigger
                : ctx.Source?.ControllerId ?? -1;
            if (ctx.ZoneManager == null || self is not (1 or 2))
                return Fail("缺少区域管理器或有效来源玩家", out reason);
            bool countAreaPermanents = p[2] == "地区在场";
            CardZone? zone = p[2] switch
            {
                "争夺区" or "地区在场" => CardZone.AreaZone, "资产" or "资产区" => CardZone.AssetZone,
                "手牌" => CardZone.Hand, "墓地" => CardZone.Graveyard,
                "附属区" => CardZone.AttachedZone, "封印区" => CardZone.SealedZone,
                "秘社" => CardZone.CouncilZone, _ => null,
            };
            if (zone == null) return Fail("未登记的区域：" + p[2], out reason);
            CardCategory category = p[3] switch
            {
                "角色" => CardCategory.Character, "附属" => CardCategory.Attachment,
                "法术" or "事务" => CardCategory.Sorcery, "任意" or "暗藏者" => CardCategory.None,
                _ => (CardCategory)(-1),
            };
            if ((int)category == -1) return Fail("未登记的类别：" + p[3], out reason);
            if (p[4] is not ("自己" or "对手" or "双方")) return Fail("未登记的阵营：" + p[4], out reason);
            string area = null;
            if (p[6] == "本地区")
            {
                // 触发快照优先（发动那一刻来源在哪），未提供才读实时落点——「本地区」的参照物不能是结算时的位置
                string snap = ctx.SourceAreaAtTrigger;
                area = !string.IsNullOrEmpty(snap)
                    ? snap
                    : (string.IsNullOrEmpty(ctx.Source.ZoneDetailId) ? ctx.TargetAreaId : ctx.Source.ZoneDetailId);
            }
            else if (p[6] == "目标地区") area = ctx.TargetAreaId;
            else if (p[6] != "全部") return Fail("未登记的地区范围：" + p[6], out reason);
            if (p[6] != "全部" && string.IsNullOrEmpty(area)) return Fail("未携带地区，不能按全场计数", out reason);
            if (p.Length == 8 && p[7] != "排除自身") return Fail("未登记的计数修饰：" + p[7], out reason);
            var subs = p[5].Split(',', StringSplitOptions.TrimEntries);
            if (p[5].Length > 0 && System.Array.Exists(subs, s => s.Length == 0))
                return Fail("子类别列表有空项", out reason);
            for (int pid = 1; pid <= 2; pid++)
            {
                if (p[4] == "自己" && pid != self || p[4] == "对手" && pid == self) continue;
                var cards = zone == CardZone.Graveyard ? ctx.ZoneManager.GetGraveyardCardsForEffect(self, pid)
                    : ctx.ZoneManager.GetZoneCards(zone.Value, pid);
                if (countAreaPermanents)
                    cards.AddRange(ctx.ZoneManager.GetZoneCards(CardZone.AttachedZone, pid, area));
                foreach (var card in cards)
                {
                    if (card == null || card.IsHidden || card.IsDying) continue;
                    if (countAreaPermanents && (string.IsNullOrEmpty(card.ZoneDetailId) || card.IsCovert || card.IsPlanFaceDown)) continue;
                    if (p.Length == 8 && ReferenceEquals(card, ctx.Source)) continue;
                    if (area != null && card.ZoneDetailId != area) continue;
                    if (p[3] == "暗藏者" ? !card.IsCovert
                        : category != CardCategory.None && (card.IsCovert || (card.EffectiveCategoryFlag & category) == 0)) continue;
                    if (p[5].Length > 0 && !System.Array.Exists(subs, card.HasSubCategory)) continue;
                    value++;
                }
            }
            return EffectValueResolver.ValueEvalResult.Ok;
        }

        private static EffectValueResolver.ValueEvalResult Fail(string text, out string reason)
        { reason = text; return EffectValueResolver.ValueEvalResult.Fail; }
    }
}
