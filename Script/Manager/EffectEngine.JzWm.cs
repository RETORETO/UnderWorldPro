using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Data.Effects.Contracts;
using Script.Enums;
using Script.Game.Entities;
using Script.Net;

namespace Script.Manager
{
    public partial class EffectEngine
    {
        private async System.Threading.Tasks.Task ResolveSpellCopyAsync()
        {
            var turn = TurnManagerRef;
            var trigger = turn?.StackManagerRef?.Resolving;
            if (trigger?.CapturedSpellCopy == null || !await turn.QueueSpellEffectCopyAsync(trigger))
                MarkActionIneffective(nameof(ActionVerb.CopyPlayedSpell), "没有可复制的打出快照或新目标非法");
        }

        private bool CouncilDeployBlocked(int playerId)
            => playerId is 1 or 2 && ActiveDeclarations().Any(x => x.Effect.DeployBlockedAtExposed > 0
                && CouncilMarks.CountFor(ZoneManagerRef, playerId, CouncilMarks.Exposed) >= x.Effect.DeployBlockedAtExposed);

        private int CouncilDeployDiscount(int playerId)
            => playerId is not (1 or 2) ? 0 : ActiveDeclarations().Count(x => x.Effect.DeployDiscountAtSecret > 0
                && CouncilMarks.CountFor(ZoneManagerRef, playerId, CouncilMarks.Secret) >= x.Effect.DeployDiscountAtSecret);

        public bool IsCouncilPlayOrUncoverBlocked(CardInstance card, int playerId)
        {
            var required = ZoneManagerRef?.GetZoneCards(CardZone.CouncilZone, playerId)
                .FirstOrDefault()?.CouncilTemplate?.RequiredPlayAndUncoverSubCategory;
            return card != null && !string.IsNullOrWhiteSpace(required) && !card.HasSubCategory(required);
        }

        public async System.Threading.Tasks.Task ResolveBeforeOpeningHandSearchAsync(EffectAction action, CardInstance council)
        {
            if (action?.Verb != ActionVerb.Search || council == null || TurnManagerRef == null) return;
            int playerId = council.ControllerId;
            int maximum = ParseSearchCount(action, out bool allowFewer);
            bool distinctNames = ArgAt(action, 7, "") == "不同名";
            string dest = ArgAt(action, 1, "");
            string destVerb = dest == "封印" ? "封印" : dest == "结附" ? "结附" : "置于手中";
            var candidates = HasGateway
                ? CollectSearchMatches(action, playerId, council).Where(c => c.PlayerTemplate != null).ToList()
                : new List<CardInstance>();
            if (candidates.Count > 0)
            {
                bool multi = maximum > 1;
                if (maximum == int.MaxValue) maximum = Math.Max(2, candidates.Count);
                var request = new ChoiceRequest
                {
                    PlayerId = playerId, BeforeOpeningHand = true, SourceUid = council.UID,
                    RequestKind = ChoiceRequest.Kind.SelectDeckCard,
                    Prompt = multi
                        ? $"选择要{destVerb}的{(distinctNames ? "不同名角色" : "牌")}"
                        : $"选择要{destVerb}的牌",
                    SelectCount = maximum,
                    SelectMin = multi ? (allowFewer ? 0 : maximum) : -1,
                    SelectDistinctCardNames = distinctNames,
                };
                foreach (var card in candidates)
                {
                    request.OptionUids.Add(card.UID);
                    request.OptionLabels.Add(card.PlayerTemplate.CardName);
                    request.OptionCardRefs.Add(global::ZoneManager.ProjectCard(card, CardZone.Deck, playerId));
                }
                var offered = candidates.ToDictionary(card => card.UID, card => (Card: card, card.VersionId), StringComparer.Ordinal);
                var result = await AskAsync(playerId, request);
                if (CM == null || !Godot.GodotObject.IsInstanceValid(CM)) return;
                if (ZoneManagerRef?.GetZoneCards(CardZone.CouncilZone, playerId).Contains(council) != true) return;
                foreach (var card in ValidateOpeningSearchPicks(playerId, request, result, offered))
                {
                    if (HasArg(action, "展示")) RevealCardPublicly(card, playerId);
                    TurnManagerRef.RemoveCardFromDeckOf(playerId, card);
                    ApplySearchDestination(card, dest, ArgAt(action, 2, ""), council, null, null, sourceAreaAtTrigger: null);
                }
            }
            TurnManagerRef.ShuffleDeckOf(playerId);
        }

        private IReadOnlyList<CardInstance> ValidateOpeningSearchPicks(int playerId, ChoiceRequest request, ChoiceResult result,
            Dictionary<string, (CardInstance Card, int VersionId)> offered)
        {
            if (result == null || result.Cancelled) return Array.Empty<CardInstance>();
            bool multi = request.SelectCount > 1;
            if (multi && !result.Confirmed) return Array.Empty<CardInstance>();
            var picks = multi ? result.SelectedUids : new List<string> { result.SelectedUid };
            if (picks == null || picks.Count < (multi ? request.SelectMin : 1) || picks.Count > request.SelectCount)
                return Array.Empty<CardInstance>();

            var deck = TurnManagerRef.GetDeckOf(playerId).ToHashSet();
            var selected = new List<CardInstance>();
            var uids = new HashSet<string>(StringComparer.Ordinal);
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (string uid in picks)
            {
                if (string.IsNullOrEmpty(uid) || !offered.TryGetValue(uid, out var entry)
                    || entry.Card.CurrentZone != CardZone.Deck || !deck.Contains(entry.Card)
                    || entry.VersionId != entry.Card.VersionId || !uids.Add(uid)
                    || (request.SelectDistinctCardNames && !names.Add(entry.Card.PlayerTemplate.CardName)))
                    return Array.Empty<CardInstance>();
                selected.Add(entry.Card);
            }
            return selected;
        }

        public bool ReplaceCouncil(int playerId, Script.Data.Cards.CouncilCardData nextTemplate)
        {
            if (nextTemplate == null || string.IsNullOrWhiteSpace(nextTemplate.UID) || playerId is not (1 or 2)
                || CM == null || ZoneManagerRef == null) return false;
            var previous = ZoneManagerRef.GetZoneCards(CardZone.CouncilZone, playerId);
            if (previous.Count == 0) return false;
            var next = CM.CreateCardInstance(nextTemplate, playerId);
            ZoneManagerRef.MoveToExiled(previous[0]);
            ZoneManagerRef.MoveToCouncil(next, playerId, asFirst: true);
            if (nextTemplate.DestroyMarksToWin > 0) TurnManagerRef?.PlayerManagerRef?.CheckGameOver();
            return true;
        }

        public int InspectionViewerFor(CardInstance card)
        {
            if (card == null || card.EffectiveControllerId is not (1 or 2)) return 0;
            if (!card.IsPlanFaceDown && !CardManager.IsCovertOnFieldForPaidReveal(card)) return 0;
            foreach (var (source, effect) in ActiveDeclarations())
                if (effect.AllowOpponentInspectOwnPlansAndLocalCovert && source.EffectiveControllerId == card.EffectiveControllerId
                    && (card.IsPlanFaceDown || !string.IsNullOrEmpty(source.ZoneDetailId) && source.ZoneDetailId == card.ZoneDetailId))
                    return card.EffectiveControllerId == 1 ? 2 : 1;
            return 0;
        }

        public bool IsInvestigationInverted(string areaUid)
            => !string.IsNullOrEmpty(areaUid) && _timedModStack.Any(m => m.Kind == "InvestigationInverted" && m.TargetUid == areaUid);

        /// <summary>
        /// 结掉"下一次隐秘对抗"的一次性展示加成并返回应加的量。
        ///
        /// 【NP45·2026-11-16】**支持按筛选只加某类展示牌**（CQ025②「诅咒」/CQ009①「吸血鬼、法师或魔宠」/
        /// CQ032②「梦魇」）：`TimedMod.Value` 存 `DeckSearchFilter` 语法的筛选串。
        ///  · 筛选为空（旧写法） ⇒ 恒计入（**旧行为逐字不变**）；
        ///  · 筛选非空 ⇒ 只有**本次展示的那张牌**命中筛选才计入。
        /// **无论是否命中都要消费掉**："本次"是一次性窗口，留到下一场对抗就是改规则。
        /// `shown == null`（极端降级/无处取牌）⇒ 带筛选的修正按"不命中"处理（fail-closed，不放水）。
        /// </summary>
        private int ConsumeNextSecretDuelBonus(int playerId, CardInstance shown = null)
            => ReadNextSecretDuelBonus(playerId, shown, consume: true);

        private int ReadNextSecretDuelBonus(int playerId, CardInstance shown, bool consume)
        {
            int sum = 0;
            foreach (var m in _timedModStack)
            {
                if (m.Kind != "NextSecretDuelBonus" || m.PlayerId != playerId) continue;
                string filter = m.Value;
                if (string.IsNullOrWhiteSpace(filter))
                {
                    sum += m.Amount;
                    continue;
                }
                if (shown != null && DeckSearchFilter.Matches(filter, shown))
                {
                    sum += m.Amount;
                    if (consume)
                        Godot.GD.Print($"[SecretDuel] 一次性展示加成 +{m.Amount} 命中筛选「{filter}」：{shown.PlayerTemplate?.CardName}");
                }
                else if (consume)
                {
                    Godot.GD.Print($"[SecretDuel] 一次性展示加成 +{m.Amount} **不命中**筛选「{filter}」"
                             + $"（展示牌 {shown?.PlayerTemplate?.CardName ?? "无"}）→ 不计入（仍消费）");
                }
            }
            if (consume) _timedModStack.RemoveAll(m => m.Kind == "NextSecretDuelBonus" && m.PlayerId == playerId);
            return sum;
        }

        /// <summary>
        /// 【测试钩子】结掉一次性展示加成并返回应加的量。
        ///
        /// 存在理由：`ConsumeNextSecretDuelBonus` 的**唯一**生产调用点在 `SecretDuelRevealAndScore`，
        /// 而那条路径的展示牌由"牌库顶置入手牌 → 取手牌首张"决定，没法在不改规则的前提下指定
        /// 「展示诅咒」与「展示非诅咒」两种对照。NP45 的筛选语义（命中才加、不命中照样消费）
        /// 必须能被直接断言，否则只能靠"结构断言 + 读代码"糊过去。
        /// 只转发、不加逻辑，生产路径不经过它。
        /// </summary>
        public int ConsumeNextSecretDuelBonusForTest(int playerId, CardInstance shown)
            => ConsumeNextSecretDuelBonus(playerId, shown);

        // 仅在一次同步只读投影内复用。按引擎隔离，退出（含异常）后恢复外层，
        // 规则结算和下一次 Build 不复用上一次的区域、前置条件或持续效果。
        private ProjectionScope _projection;

        internal IDisposable BeginLegalityProjection() => new ProjectionScope(this);
        internal IDisposable JoinReadOnlyProjection() => _projection == null ? BeginLegalityProjection() : null;

        private sealed class ProjectionScope : IDisposable
        {
            private readonly EffectEngine _engine;
            private readonly ProjectionScope _outer;
            internal List<(CardInstance Source, EffectData Effect)> Declarations;
            internal List<(CardInstance Source, EffectData Effect)> KeywordDenials;
            internal bool? DrawBlockedOutsideDrawStep;
            internal bool? GraveyardLocked, HeadquartersLocked1, HeadquartersLocked2;
            internal bool? BotSecretBoxBlanked;
            internal int SeatsWithoutDuelModifiers;

            internal ProjectionScope(EffectEngine engine)
            {
                _engine = engine;
                _outer = engine._projection;
                engine._projection = this;
            }

            public void Dispose() => _engine._projection = _outer;
        }

        private IEnumerable<(CardInstance Source, EffectData Effect)> ActiveDeclarations()
            // 隐秘框递归保护期间 EvaluatePrereq 使用另一套语义，不能读写普通视图。
            => _projection == null || _secretBoxScanGuard ? EnumerateActiveDeclarations()
                : (_projection.Declarations ??= EnumerateActiveDeclarations().ToList());

        private IEnumerable<(CardInstance Source, EffectData Effect)> EnumerateActiveDeclarations()
        {
            if (CM == null) yield break;
            var cards = CM.ScanInstances();
            for (int c = 0; c < cards.Count; c++)
            {
                var source = cards[c];
                if (source == null || source.IsDying || source.IsCovert) continue;
                var effects = source.EffectiveEffectView;
                int count = effects?.Count ?? 0;
                if (count == 0 || IsTextBlank(source)) continue;
                for (int i = 0; i < count; i++)
                {
                    var effect = effects[i];
                    if (effect != null && effect.Timing == EffectTiming.Continuous && IsEffectActiveInZone(effect, source)
                        && EvaluatePrereq(source, effect)) yield return (source, effect);
                }
            }
        }

        private async System.Threading.Tasks.Task ResolveUntapAsync(EffectAction action, CardInstance source, CardInstance target)
        {
            var subject = ResolveHostSubjectChecked(ArgAt(action, 0, "目标"), source, target);
            if (!subject.Blocked && subject.Card == null) return;
            if (!subject.Blocked && await TryResetCardAsync(subject.Card)) return;

            string reason = subject.Blocked ? subject.BlockReason : "目标角色未支付重置费用";
            MarkActionIneffective(nameof(ActionVerb.Untap), reason);
            RecordActionOutcome(ActionVerb.Untap, 0, subject.Card, 1,
                Script.Data.Effects.Contracts.ActionOutcomeKind.NotPerformed, reason);
        }

        // 重置步骤与效果共用行为入口。费用只在角色真正要从横置变为竖置时询问。
        internal async System.Threading.Tasks.Task<bool> TryResetCardAsync(CardInstance card)
        {
            if (card == null) return false;
            if (!card.IsTapped) return true;

            int payer = card.EffectiveControllerId;
            if (payer is 1 or 2 && !card.IsDying && CardManager.IsFaceUpAreaCharacter(card))
            {
                var taxes = ActiveDeclarations().Where(x => x.Effect.EnemyCharacterResetTax > 0
                    && x.Source.EffectiveControllerId != payer).ToArray();
                if (taxes.Length > 0)
                {
                    int cost = taxes.Sum(x => x.Effect.EnemyCharacterResetTax);
                    var players = TurnManagerRef?.PlayerManagerRef;
                    if (!HasGateway || players == null || players.GetAvailableMana(payer) < cost) return false;

                    var tax = taxes[0];
                    int version = card.VersionId;
                    var prompt = new Script.Net.ChoiceRequest
                    {
                        PlayerId = payer,
                        RequestKind = Script.Net.ChoiceRequest.Kind.ForceChoice,
                        SourceUid = tax.Source.UID,
                        SourceEffectId = tax.Effect.EffectId,
                        Prompt = $"是否支付 {cost} 以重置「{card.PlayerTemplate?.CardName}」？",
                        OptionUids = new System.Collections.Generic.List<string> { DirectAskYesUid, DirectAskNoUid },
                        OptionLabels = new System.Collections.Generic.List<string> { $"支付 {cost} 并重置", "不重置" },
                    };
                    TurnManagerRef?.NotifyResolutionSettled();
                    Script.Net.ChoiceResult result;
                    try { result = await AskAsync(payer, prompt); }
                    catch (System.Exception error)
                    {
                        Godot.GD.PushWarning($"重置费用选择中断，保留横置：{error.Message}");
                        return false;
                    }
                    if (result?.Cancelled != false || result.SelectedUid != DirectAskYesUid
                        || CM?.GetInstance(card.UID) != card || card.VersionId != version
                        || card.EffectiveControllerId != payer || !card.IsTapped || card.IsDying
                        || !CardManager.IsFaceUpAreaCharacter(card) || !players.SpendMana(payer, cost))
                        return false;
                }
            }

            card.SetTapped(false);
            UiNotificationBus.Instance?.NotifyVisualDirty();
            return true;
        }

        /// <summary>
        /// 本次报价的**动态费用折扣**合计（`CostScope` 区分"打出"/"现身"两条通道）。
        ///
        /// 【WM024·2026-11-30 人工反馈·修复】分两段扫：
        /// ① **被报价的这张卡自己**的持续费用修正——付费现身时它正**暗藏**在争夺区，
        ///    而 `ActiveDeclarations()` 刻意跳过 `IsCovert`（不让暗藏者的光环/其它持续能力提前生效），
        ///    于是卡片**自己的**减免也读不到：WM024 的「敌方每有 1 个【暴露】就 -2」因此完全不生效。
        ///    这里只放宽"自身这一条"（且仍要求生效区匹配、非禁言、前提成立），不放宽其它来源。
        /// ② 其它来源（场上正面的持续效果）——`ActiveDeclarations()` 原样不动。
        ///
        /// 重复计算防护：卡自己在场上且正面时两段都会命中它 ⇒ 第二段用 `ReferenceEquals` 跳过。
        /// </summary>
        private int DynamicCostModification(int playerId, CardInstance card, string costScope)
        {
            int total = 0;

            void Accumulate(CardInstance source, EffectData effect)
            {
                var mod = effect?.ContinuousCostMod;
                if (source == null || mod == null || mod.PerTurn || !mod.IsDynamic) return;
                if (!ScopeMatchesChannel(mod.CostScope, costScope)) return;
                if (mod.RequireRememberedMagicDomain
                    && (source.RememberedMagicDomain is not MagicDomain domain || card?.HasMagicDomain(domain) != true))
                    return;
                if (mod.RequireFriendlyCoreCharacter && (card == null
                    || ZoneManagerRef?.GetCoreCharacter(playerId) != card || card.EffectiveControllerId != playerId)) return;
                if (!CostModFilter.Matches(mod.Filter, card, card?.PlayerTemplate?.CardName, card?.PlayerTemplate?.Organization)) return;
                var ctx = new EffectValueResolver.ValueContext { Source = source, Target = card, CardManager = CM,
                    ZoneManager = ZoneManagerRef, PlayerManager = TurnManagerRef?.PlayerManagerRef, AreaManager = TurnManagerRef?.AreaManagerRef };
                if (string.IsNullOrEmpty(mod.AmountExpr))
                    total += mod.Amount;
                else if (EffectValueResolver.Evaluate(mod.AmountExpr, in ctx, out int n, out _) == EffectValueResolver.ValueEvalResult.Ok)
                    total += n;
            }

            // ① 自身（含暗藏中的自己）
            if (card != null && card.EffectiveControllerId == playerId && !card.IsDying && !IsTextBlank(card))
            {
                foreach (var effect in card.EffectiveEffects)
                {
                    if (effect == null || effect.Timing != EffectTiming.Continuous) continue;
                    if (!IsEffectActiveInZone(effect, card)) continue;
                    if (!EvaluatePrereq(card, effect)) continue;
                    Accumulate(card, effect);
                }
            }

            // ② 其它来源
            foreach (var (source, effect) in ActiveDeclarations())
            {
                if (ReferenceEquals(source, card)) continue;
                if (source.EffectiveControllerId != playerId) continue;
                // 【R01·2026-11-30】`SelfOnly` 的声明只服务被报价卡自己（卡文写的是"<本卡卡名>的费用减少N"）。
                // 不跳这一步的话，同方另有一张同名手牌副本 / 场上正面同名角色时，
                // 会把自己的减费再叠加一次（WM024 敌方 2 暴露本应 -4，叠成 -8）。
                if (effect?.ContinuousCostMod?.SelfOnly == true) continue;
                Accumulate(source, effect);
            }
            return total;
        }

        /// <summary>
        /// 【CQ029·2026-11-21】某玩家**当前生效**的忠诚替代许可（`PlayerManager.CanPayLoyalty` 的唯一查询口）。
        ///
        /// 与下方 `HasPlaySourcePermission` 同源同形：都遍历 `ActiveDeclarations()`，即
        /// "持续时机 ＋ 在生效区 ＋ 前提成立 ＋ 来源未暗藏/未被禁言"，只按**控制者**归属筛。
        /// 不在这里判 `RequireUnique/RequireCategory/Channels`——那三项是**被检卡 = 模板**维度，
        /// 统一由 `PlayerCardData.ValidateLoyalty` 判（否则会出现"两处各判一半"的口径分叉）。
        ///
        /// 返回**列表**而不是单条：多条并存时 `ValidateLoyalty` 逐条试（"任一份许可"），
        /// **不合并池子**——合并会把同一批资产点数用两次，与用户裁定的 1:1 替代直接冲突。
        /// </summary>
        public System.Collections.Generic.List<Script.Data.Effects.LoyaltySubstitutionSpec> GetLoyaltySubstitutions(int playerId)
        {
            var list = new System.Collections.Generic.List<Script.Data.Effects.LoyaltySubstitutionSpec>();
            if (playerId is not (1 or 2)) return list;
            foreach (var (source, effect) in ActiveDeclarations())
            {
                var spec = effect.LoyaltySubstitution;
                if (spec == null || source.EffectiveControllerId != playerId) continue;
                list.Add(spec);
            }
            return list;
        }

        /// <summary>
        /// 【MSWM04②·2026-12-01】某玩家**当前生效**的"忽略颜色忠诚需求"集合
        /// （`PlayerManager.CanPayLoyalty` 的查询口；卡文"持续：忽略所有本方卡牌上的所有【紫】忠诚需求"）。
        ///
        /// 为什么不像 `GetLoyaltySubstitutions` 那样走 `ActiveDeclarations()`：秘社卡的持续效果
        /// 不在 `EffectiveEffects`（`PlayerTemplate == null`）而在 `CouncilTemplate.StaticEffectList`
        /// ⇒ 那条路径扫不到，必须像 `PersistentDuelBonus` 一样单扫秘社区。
        /// 活跃判据同源：`Timing == Continuous` ＋ `IsEffectActiveInZone`（生效区/未暗藏/未禁言）。
        /// 颜色名解析走**唯一映射** `CardColorNames.TryParse`（未登记 fail-loud）。
        /// </summary>
        public System.Collections.Generic.HashSet<CardColor> GetIgnoredLoyaltyColors(int playerId)
        {
            var result = new System.Collections.Generic.HashSet<CardColor>();
            if (playerId is not (1 or 2) || ZoneManagerRef == null) return result;
            var councils = ZoneManagerRef.GetZoneCards(CardZone.CouncilZone, playerId);
            if (councils == null) return result;
            foreach (var council in councils)
            {
                if (council == null || council.CouncilTemplate == null || council.IsDying) continue;
                foreach (var ce in council.CouncilTemplate.StaticEffectList ?? new Godot.Collections.Array<EffectData>())
                {
                    if (ce == null || ce.Timing != EffectTiming.Continuous) continue;
                    if (string.IsNullOrWhiteSpace(ce.IgnoreLoyaltyColor)) continue;
                    if (!IsEffectActiveInZone(ce, council)) continue;
                    if (CardColorNames.TryParse(ce.IgnoreLoyaltyColor.Trim(), out var color)) result.Add(color);
                    else Godot.GD.PrintErr($"[EffectEngine] ⚠ 忽略忠诚颜色名未登记：「{ce.IgnoreLoyaltyColor}」（{ce.EffectId}）");
                }
            }
            return result;
        }

        public bool HasPlaySourcePermission(CardInstance card, int playerId)
            => FindPlaySourcePermission(card, playerId).Effect != null;

        internal (CardInstance Source, EffectData Effect) FindPlaySourcePermission(CardInstance card, int playerId)
        {
            if (card == null || playerId is not (1 or 2)) return default;
            string zone = card.CurrentZone switch { CardZone.Graveyard or CardZone.HeadquartersZone => "墓地", CardZone.SealedZone => "封印区", CardZone.AssetZone => "资产区", _ => "" };
            if (zone == "") return default;
            (CardInstance Source, EffectData Effect) limited = default;
            foreach (var (source, effect) in ActiveDeclarations())
            {
                if (source.EffectiveControllerId != playerId || effect.PlayPermissionZone != zone
                    || (effect.PlayPermissionSelfOnly && source != card)
                    || (effect.PlayPermissionByOwner ? card.OwnerId : card.EffectiveControllerId) != playerId
                    || (effect.PlayPermissionRequiresCharacterAttachmentOrOwnCouncil && !IsSupportedPlaySealHost(card, playerId))
                    || !DeckSearchFilter.Matches(effect.PlayPermissionFilter, card)) continue;
                if (effect.PlayPermissionUsesPerTurn <= 0) return (source, effect);
                if (limited.Effect == null && !source.IsAbilityLimitReached(effect.TurnUseKey(playerId), effect.PlayPermissionUsesPerTurn))
                    limited = (source, effect);
            }
            return limited;
        }

        private static bool IsSupportedPlaySealHost(CardInstance card, int playerId)
        {
            var host = card.CurrentZone == CardZone.SealedZone && card.IsSeal ? card.SealedBy : null;
            if (host == null || host.IsDying) return false;
            return host.CurrentZone switch
            {
                CardZone.CouncilZone => host.CouncilTemplate != null && host.EffectiveControllerId == playerId,
                CardZone.AreaZone => CardManager.IsFaceUpAreaCharacter(host),
                CardZone.AttachedZone => (host.EffectiveCategoryFlag & CardCategory.Attachment) != 0,
                _ => false,
            };
        }

        public bool IsOwnHandCharacterPlayBlocked(CardInstance card, int playerId)
            => card?.CurrentZone == CardZone.Hand && (card.EffectiveCategoryFlag & CardCategory.Character) != 0
                && ActiveDeclarations().Any(x => x.Source.EffectiveControllerId == playerId && x.Effect.BlockOwnHandCharacterPlay);

        internal bool CanOfferStrengthIconsForContest(CardInstance card)
            => CardManager.IsFaceUpAreaCharacter(card) && !card.IsTapped && !card.IsDying && !IsTextBlank(card)
                && EffectsOf(card).Any(effect => effect != null && effect.MayUseStrengthIconsInOtherContests
                    && effect.Timing == EffectTiming.Continuous && IsEffectActiveInZone(effect, card)
                    && EvaluateCondition(effect.Condition?.Predicate, card, null, param: effect.Condition?.Param));

        private void ResolveDeathCounterTransfer(EffectAction action, CardInstance source, CardInstance target, CardInstance from)
        {
            var to = ArgAt(action, 1, "目标") switch
            { "自身" => source, "目标" => target, "结附宿主" => source?.AttachedTo, _ => null };
            if (from == null || to == null || from == to || !from.CurrentZone.IsGraveyardLike()
                || from.DeathCounterVersion != from.VersionId || !IsInPlayZone(to.CurrentZone) || to.IsDying || to.IsSealed)
            { MarkActionIneffective("MoveAllCounters", "死亡快照已失效或落点不合法"); return; }
            int moved = 0;
            foreach (var pair in from.MovableDeathCounters.ToArray())
            {
                if (pair.Value <= 0 || CouncilMarks.IsCouncilMark(pair.Key)) continue;
                CM.AddCounter(to, pair.Key, pair.Value);
                from.ConsumeDeathCounter(pair.Key);
                moved += pair.Value;
            }
            RecordActionOutcome(ActionVerb.MoveAllCounters, moved, to);
        }

        private void ResolvePlaceCountersFromDeath(CardInstance recipient)
        {
            if (_currentDeathEvent == null || recipient == null || !IsInPlayZone(recipient.CurrentZone)
                || recipient.IsDying || recipient.IsSealed || !IsSourceVersionCurrent(recipient))
            {
                MarkActionIneffective("PlaceCountersFromDeath", "死亡事实缺失或放置对象已失效");
                return;
            }

            int placed = 0;
            foreach (var counter in _currentDeathEvent.Counters)
            {
                if (counter.Value <= 0 || CouncilMarks.IsCouncilMark(counter.Key)) continue;
                int before = recipient.Counters.TryGetValue(counter.Key, out int count) ? count : 0;
                CM.AddCounter(recipient, counter.Key, counter.Value);
                if (recipient.Counters.TryGetValue(counter.Key, out int after)) placed += System.Math.Max(0, after - before);
            }
            RecordActionOutcome(ActionVerb.PlaceCountersFromDeath, placed, recipient);
        }

        private async System.Threading.Tasks.Task ResolveRememberMagicDomainAsync(CardInstance source)
        {
            if (source?.CurrentZone != CardZone.AttachedZone) return;
            int version = _currentSourceVersionId >= 0 ? _currentSourceVersionId : source.VersionId;
            int seat = EffectController(source);
            var request = new Script.Net.ChoiceRequest
            {
                PlayerId = seat, SourceUid = source.UID, ForceChoice = true,
                RequestKind = Script.Net.ChoiceRequest.Kind.ForceChoice, Prompt = "选择一种魔法领域",
            };
            foreach (var (domain, label) in new[]
            {
                (MagicDomain.Mind, "心灵"), (MagicDomain.Divine, "神圣"), (MagicDomain.Star, "星空"),
                (MagicDomain.Death, "死亡"), (MagicDomain.Blood, "鲜血"),
            })
            {
                request.OptionUids.Add(domain.ToString());
                request.OptionLabels.Add(label);
            }
            var result = await AskAsync(seat, request);
            if (result?.Cancelled != false || !request.OptionUids.Contains(result.SelectedUid)
                || source.CurrentZone != CardZone.AttachedZone || source.VersionId != version
                || !System.Enum.TryParse<MagicDomain>(result.SelectedUid, out var chosen))
            {
                MarkActionIneffective(nameof(ActionVerb.RememberMagicDomain), "未选择有效领域或来源身份已改变");
                return;
            }
            source.RememberedMagicDomain = chosen;
            UiNotificationBus.Instance?.NotifyVisualDirty();
        }

        private async System.Threading.Tasks.Task ResolveRememberPrintedCostAsync(CardInstance source)
        {
            if (source?.CurrentZone != CardZone.AttachedZone) return;
            int version = _currentSourceVersionId >= 0 ? _currentSourceVersionId : source.VersionId;
            int seat = EffectController(source);
            var request = new Script.Net.ChoiceRequest
            {
                PlayerId = seat,
                SourceUid = source.UID,
                RequestKind = Script.Net.ChoiceRequest.Kind.NumberInput,
                Prompt = "选择要禁止的印刷费用",
                ForceChoice = true,
                NumberMin = 0,
                NumberMax = int.MaxValue,
            };
            var result = await AskAsync(seat, request);
            if (result?.Cancelled != false || result.SelectedAmounts?.Count != 1
                || result.SelectedAmounts[0] < request.NumberMin
                || source.CurrentZone != CardZone.AttachedZone || source.VersionId != version)
            {
                MarkActionIneffective(nameof(ActionVerb.RememberPrintedCost), "未选择有效数字或来源身份已改变");
                return;
            }
            source.RememberedPrintedCost = result.SelectedAmounts[0];
            UiNotificationBus.Instance?.NotifyVisualDirty();
        }

        public bool IsPlayBlockedByRememberedCost(CardInstance card, int playerId)
        {
            if (card?.PlayerTemplate == null || CM == null || card.PlayerTemplate.Cost < 0) return false;
            return ZoneManagerRef?.GetZoneCards(CardZone.AttachedZone, 0).Any(source =>
                source.EffectiveControllerId != playerId && !source.IsDying && !IsTextBlank(source)
                && source.RememberedPrintedCost == card.PlayerTemplate.Cost
                && EffectsOf(source).Any(effect => effect?.BlockEnemyPlayAtRememberedCost == true
                    && IsEffectActiveInZone(effect, source) && EvaluatePrereq(source, effect))) == true;
        }

        private void ResolvePayOrTerminateCausePlay(EffectAction action, CardInstance source)
        {
            var stack = TurnManagerRef?.StackManagerRef;
            var play = stack?.Resolving?.CausePlay;
            if (play?.IsCard != true || play.SourceCard?.CurrentZone != CardZone.Stack || !stack.Entries.Contains(play)
                || !Script.IO.WebSafeText.TryParseInt(ArgAt(action, 0, ""), out int cost) || cost <= 0) return;

            var players = TurnManagerRef?.PlayerManagerRef;
            int payer = play.ControllerId;
            if (players == null || payer is not (1 or 2)) return;

            void Terminate()
            {
                if (!TryTerminatePendingPlay(play, ActionVerb.PayOrTerminateCausePlay))
                    MarkActionIneffective(nameof(ActionVerb.PayOrTerminateCausePlay), "打出条目已离栈或具有终止保护");
            }

            if (!HasGateway || players.GetAvailableMana(payer) < cost)
            {
                Terminate();
                return;
            }

            BeginGatewayFlow(async () =>
            {
                var prompt = new Script.Net.ChoiceRequest
                {
                    PlayerId = payer,
                    RequestKind = Script.Net.ChoiceRequest.Kind.ForceChoice,
                    SourceUid = source?.UID,
                    Prompt = $"是否额外支付 {cost} 以继续打出「{play.SourceCard.PlayerTemplate?.CardName}」？",
                    OptionUids = new System.Collections.Generic.List<string> { DirectAskYesUid, DirectAskNoUid },
                    OptionLabels = new System.Collections.Generic.List<string> { $"支付 {cost}", "终止打出" },
                };
                var result = await AskAsync(payer, prompt);
                if (!stack.Entries.Contains(play) || play.SourceCard.CurrentZone != CardZone.Stack) return;
                if (result?.Cancelled != false || result.SelectedUid != DirectAskYesUid || !players.SpendMana(payer, cost))
                    Terminate();
            });
        }

        private async System.Threading.Tasks.Task ResolvePayToPreventFollowupAsync(EffectAction action, CardInstance source)
        {
            var play = TurnManagerRef?.StackManagerRef?.Resolving?.CausePlay;
            int payer = ArgAt(action, 1, "") == "目标玩家" ? _currentTargetPlayerId : play?.ControllerId ?? -1;
            var players = TurnManagerRef?.PlayerManagerRef;
            if (payer is not (1 or 2) || players == null || !Script.IO.WebSafeText.TryParseInt(ArgAt(action, 0, ""), out int cost) || cost <= 0
                || players.GetAvailableMana(payer) < cost) return;

            var request = new Script.Net.ChoiceRequest
            {
                PlayerId = payer,
                SourceUid = source?.UID,
                RequestKind = Script.Net.ChoiceRequest.Kind.ForceChoice,
                Prompt = $"是否额外支付 {cost} 阻止此效果的后续动作？",
                OptionUids = new System.Collections.Generic.List<string> { DirectAskYesUid, DirectAskNoUid },
                OptionLabels = new System.Collections.Generic.List<string> { $"支付 {cost}", "不支付" },
                ForceChoice = true,
            };
            int generation = SettlementGeneration;
            var answer = await AskAsync(payer, request);
            if (generation == SettlementGeneration && answer?.Cancelled == false
                && answer.SelectedUid == DirectAskYesUid && players.SpendMana(payer, cost))
                MarkActionIneffective(nameof(ActionVerb.PayToPreventFollowup), $"玩家{payer}支付了 {cost} 点费用", ActionOutcomeKind.Blocked);
        }

        private async System.Threading.Tasks.Task<CardInstance> ChooseOwnCharacterForDamageAsync(CardInstance source, int playerId)
        {
            if (CM == null || playerId is not (1 or 2)) return null;
            bool IsEligible(CardInstance card) => CardManager.IsFaceUpAreaCharacter(card) && !card.IsDying
                && card.EffectiveControllerId == playerId;

            var candidates = CM.GetAllInstances().Where(IsEligible).ToList();
            if (candidates.Count == 0) return null;
            var versions = candidates.ToDictionary(card => card.UID, card => card.VersionId);
            var request = new Script.Net.ChoiceRequest
            {
                PlayerId = playerId, SourceUid = source?.UID, ForceChoice = true,
                RequestKind = Script.Net.ChoiceRequest.Kind.SelectTarget, Prompt = "选择一个你操控的角色承受创伤",
            };
            foreach (var candidate in candidates)
            {
                request.OptionUids.Add(candidate.UID);
                request.OptionLabels.Add(candidate.PlayerTemplate?.CardName ?? candidate.UID);
                request.OptionCardRefs.Add(global::ZoneManager.ProjectCard(candidate, candidate.CurrentZone, playerId));
            }
            var result = await AskAsync(playerId, request);
            if (result?.Cancelled != false || string.IsNullOrEmpty(result.SelectedUid)
                || !versions.TryGetValue(result.SelectedUid, out int version)) return null;
            var target = CM.GetInstance(result.SelectedUid);
            return IsEligible(target) && target.VersionId == version ? target : null;
        }

        public bool IsKeywordDenied(CardInstance target, string keyword)
        {
            if (CM == null) return false;
            if (CardManager.IsFaceUpAreaCharacter(target))
                foreach (var mod in _timedModStack)
                    if (mod.Kind == "KeywordDenial" && mod.Value == keyword && mod.TargetUid == target.ZoneDetailId)
                        return true;
            if (target == null || target.IsCovert || target.CurrentZone != CardZone.AreaZone
                || (target.EffectiveCategoryFlag & CardCategory.Character) == 0) return false;

            // 只在同步只读投影内复用候选。前提可能查询关键字，不能在建表时提前求值。
            var rules = _projection == null || string.IsNullOrEmpty(keyword)
                ? EnumerateKeywordDenials(keyword)
                : (_projection.KeywordDenials ??= EnumerateKeywordDenials().ToList());
            foreach (var (source, effect) in rules)
                if (DeniesKeyword(source, effect, target, keyword)) return true;
            return false;
        }

        private IEnumerable<(CardInstance Source, EffectData Effect)> EnumerateKeywordDenials(string keyword = null)
        {
            foreach (var source in CM.ScanInstances())
            {
                if (source == null || !source.IsExertingEffects || source.IsDying || IsTextBlank(source)
                    || source.EffectiveEffectView is not { } effects) continue;
                for (int i = 0; i < effects.Count; i++)
                {
                    var effect = effects[i];
                    if (effect?.Timing == EffectTiming.Continuous
                        && (!string.IsNullOrEmpty(effect.DeniedKeyword) || effect.DeniedKeyword == keyword))
                        yield return (source, effect);
                }
            }
        }

        private bool DeniesKeyword(CardInstance source, EffectData effect, CardInstance target, string keyword)
        {
            if (effect.DeniedKeyword != keyword || !IsEffectActiveInZone(effect, source)
                || !EvaluatePrereq(source, effect)) return false;
            return effect.KeywordDenialScope == "全场"
                || effect.KeywordDenialScope == "敌方" && source.EffectiveControllerId != target.EffectiveControllerId
                || effect.KeywordDenialScope == "自身" && source == target
                || effect.KeywordDenialScope == "本地区" && !string.IsNullOrEmpty(source.ZoneDetailId)
                    && source.ZoneDetailId == target.ZoneDetailId;
        }

        private bool MeetsLocalEnemyMarker(CardInstance source, string markers)
        {
            if (source == null || ZoneManagerRef == null || string.IsNullOrEmpty(source.ZoneDetailId)
                || string.IsNullOrWhiteSpace(markers)) return false;
            var names = markers.Split(',');
            if (names.Any(string.IsNullOrWhiteSpace)) return false;
            foreach (var card in ZoneManagerRef.GetAreaCharactersAndCovert(0, source.ZoneDetailId))
            {
                if (card.EffectiveControllerId == source.EffectiveControllerId) continue;
                foreach (var name in names)
                    // 【2026-11-16 创伤模型改造】「创伤标志」已是 `Counters` 里的真标志，
                    // 不再需要特判成 `Trauma` 字段（两条路并存只会在其中一条被改坏时静默失配）。
                    if (card.Counters.TryGetValue(name.Trim(), out int n) && n > 0) return true;
            }
            return false;
        }
    }
}
