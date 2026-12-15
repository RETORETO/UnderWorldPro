using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Script.Data.Effects;
using Script.Data.Effects.Contracts;
using Script.Enums;
using Script.Game.Entities;

namespace Script.Manager
{
    public partial class EffectEngine
    {
        private int _skipNextDrawTurn = -1;
        private readonly HashSet<int> _drawBlockedForMatch = new();

        internal bool IsPlayerDrawBlocked(int playerId)
            => _drawBlockedForMatch.Contains(playerId) || IsDrawBlockedOutsideDrawStep();

        private bool HasAnyDrawReplacementChoice()
            => TurnManagerRef != null && (TurnManagerRef.HasDrawReplacementChoice(1, 1)
                || TurnManagerRef.HasDrawReplacementChoice(2, 1));

        internal bool ConsumeNextDrawSkip()
        {
            if (TurnManagerRef == null || TurnManagerRef.CurrentPhase == TurnManager.TurnPhase.StartDraw
                || _skipNextDrawTurn != TurnManagerRef.TurnCount) return false;
            _skipNextDrawTurn = -1;
            return true;
        }

        internal IEnumerable<(CardInstance Host, CardInstance Card, string EffectId)> DrawReplacementCards(int playerId)
        {
            foreach (var (host, rule) in ActiveScopedRules(StaticKind.ReplaceDrawWithOwnSealedCard, CardZone.AttachedZone))
            {
                if (host.ControllerId != playerId) continue;
                foreach (var card in host.SealedCards)
                {
                    if (card?.CurrentZone == CardZone.SealedZone && card.SealedBy == host)
                        yield return (host, card, rule.Param);
                }
            }
        }

        private async Task ResolveDestroyWithMinCountersAsync(EffectAction action, CardInstance source, bool allowReplacement)
        {
            int generation = SettlementGeneration;
            string marker = ArgAt(action, 0, "时间标志");
            int needCounters = (action.Args != null && action.Args.Count > 1
                                && Script.IO.WebSafeText.TryParseInt(action.Args[1], out var nc)) ? nc : 3;
            var zmRef = ZoneManagerRef;
            if (zmRef == null)
            { GD.Print("[EffectEngine] ⚠ DestroyWithMinCounters 跳过：ZoneManager 缺失"); return; }

            // 先快照集合：消灭会改写区域桶，边遍历边删会漏/错。
            //
            // 【2026-11-01 修正·用户第 7 条总纲"从卡文出发"】卡文写的是
            // "消灭所有其上有三个或更多时间标志的**角色和附属**" —— 旧实现只扫 `AreaZone`（争夺区角色），
            // **附属永远不在候选里**：附属卡一律存于 `AttachedZone`（结附于角色/秘社/地区都一样），
            // 而 ① 能放置标志的目标恰恰包含"结附于秘社的附属"（`Kind=Character + KindAlt=Attachment`）
            // ⇒ 会出现"标志放得上、却永远清不掉"的死局。故这里按"**角色和附属**"两个字面集合取并集。
            // 不含封印卡（`SealedZone`）：封印牌不是"角色/附属"，不参与消灭。
            var victims = new List<(CardInstance Card, int Version)>();
            var seen = new HashSet<string>();
            foreach (var zone in new[] { CardZone.AreaZone, CardZone.AttachedZone })
            {
                foreach (var c in zmRef.GetZoneCards(zone, 0, null)
                             ?? new List<CardInstance>())
                {
                    // 计时者只消灭角色和附属。暗藏者即使具有时间标志也不进入这一集合。
                    if (c == null || c.IsDying || !(CardManager.IsFaceUpAreaCharacter(c) || IsFieldAttachment(c))) continue;
                    if (!seen.Add(c.UID)) continue;
                    int have = 0;
                    c.Counters?.TryGetValue(marker, out have);
                    if (have >= needCounters) victims.Add((c, c.VersionId));
                }
            }
            int destroyed = 0;
            foreach (var (v, version) in victims)
            {
                // 先消灭宿主会连带移走其附属。离场或已换版者不能再计作本次直接消灭。
                if (v.IsDying || v.VersionId != version
                    || v.CurrentZone is not (CardZone.AreaZone or CardZone.AttachedZone)) continue;
                if (CM?.DestroyInstance(v, source?.EffectiveControllerId ?? TriggerContext.NoPlayer) == true)
                    destroyed++;
            }
            GD.Print($"[EffectEngine] 💀 DestroyWithMinCounters：{marker}≥{needCounters} 的卡 {victims.Count} 张，实际消灭 {destroyed} 张");
            // "然后**每有一个**…因此法被消灭，就抓一张牌"（用户口径：按实际消灭数）
            if (destroyed > 0 && source != null && source.ControllerId > 0)
            {
                if (allowReplacement && TurnManagerRef != null)
                    await TurnManagerRef.DrawCardsForPlayerAsync(source.ControllerId, destroyed);
                else
                    TurnManagerRef?.DrawCardsForPlayer(source.ControllerId, destroyed);
                if (generation != SettlementGeneration) return;
                GD.Print($"[EffectEngine] 🃏 因本法被消灭 {destroyed} 张 → 玩家{source.ControllerId} 抓 {destroyed} 张");
            }
            Script.Manager.UiNotificationBus.Instance?.NotifyVisualDirty();
        }

        private async Task ResolveDrawActionAsync(EffectAction action, CardInstance source, bool allowReplacement,
            int resolvedController = -1)
        {
            int generation = SettlementGeneration;
            _lastOutcome = null;
            bool drawTo = action.Verb == ActionVerb.DrawTo;
            if (drawTo && (!Script.IO.WebSafeText.TryParseInt(ArgAt(action, 0, ""), out int targetHand) || targetHand <= 0))
            {
                string requested = ArgAt(action, 0, "");
                GD.PrintErr($"[EffectEngine] ⚠ DrawTo 目标手牌数非法（'{requested}'）→ 动作无效");
                MarkActionIneffective("DrawTo", "目标手牌数非法");
                return;
            }
            if (drawTo && ZoneManagerRef == null) return;
            int amount = Script.IO.WebSafeText.TryParseInt(ArgAt(action, 0, "1"), out int parsed) ? parsed : 1;
            if (action.Verb == ActionVerb.DrawFromBottom)
            {
                int player = resolvedController > 0 ? resolvedController : EffectController(source);
                if (TurnManagerRef == null || player <= 0) return;
                bool countAsDraw = !HasArg(action, "不计抓牌");
                if (countAsDraw && IsPlayerDrawBlocked(player))
                {
                    MarkActionIneffective("DrawFromBottom", "当前禁止抓牌", ActionOutcomeKind.Blocked);
                    RecordActionOutcome(ActionVerb.DrawFromBottom, 0, null, amount, ActionOutcomeKind.Blocked, "当前禁止抓牌");
                    return;
                }
                if (allowReplacement && countAsDraw)
                    await TurnManagerRef.DrawCardsForPlayerAsync(player, amount, fromBottom: true);
                else
                    TurnManagerRef.DrawFromBottomForPlayer(player, amount, countAsDraw);
                return;
            }

            string side = ArgAt(action, 1, "自己");
            var players = ResolvePlayerSide(source, side, resolvedController);
            bool fixedCount = action.Verb == ActionVerb.Draw;
            if (source?.ControllerId < 0 || source == null || players.Count == 0 || TurnManagerRef == null)
            {
                if (fixedCount)
                {
                    MarkActionIneffective("Draw", "无法确定抓牌者或 TurnManager 未注入");
                    RecordActionOutcome(ActionVerb.Draw, 0, null, amount, ActionOutcomeKind.NotPerformed,
                        "无法确定抓牌者或 TurnManager 未注入");
                }
                return;
            }

            if (fixedCount && players.All(IsPlayerDrawBlocked))
            {
                string reason = IsDrawBlockedOutsideDrawStep() ? "非抓牌阶段禁止抓牌" : "本局游戏禁止抓牌";
                MarkActionIneffective("Draw", reason, ActionOutcomeKind.Blocked);
                RecordActionOutcome(ActionVerb.Draw, 0, null, amount, ActionOutcomeKind.Blocked, reason);
                return;
            }

            bool batch = players.Count > 1;
            bool attempted = false;
            int drawn = 0;
            if (batch) TurnManagerRef.PlayerManagerRef?.BeginDrawBatch();
            try
            {
                foreach (int player in players)
                {
                    int count = fixedCount ? amount : amount - (ZoneManagerRef?.GetZoneCards(CardZone.Hand, player)?.Count ?? 0);
                    if (!fixedCount && count <= 0) continue;
                    attempted = true;
                    drawn += allowReplacement
                        ? await TurnManagerRef.DrawCardsForPlayerAsync(player, count)
                        : TurnManagerRef.DrawCardsForPlayer(player, count);
                    if (generation != SettlementGeneration) return;
                }
            }
            finally
            {
                if (batch && generation == SettlementGeneration) TurnManagerRef.PlayerManagerRef?.EndDrawBatch();
            }

            if (generation != SettlementGeneration) return;
            if (fixedCount) RecordActionOutcome(ActionVerb.Draw, drawn, null, amount * players.Count);
            if (!attempted) return;
            UiNotificationBus.Instance?.NotifyVisualDirty();
            TurnManagerRef.NotifyResolutionSettled();
        }
    }
}
