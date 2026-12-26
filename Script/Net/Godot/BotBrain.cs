using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Script.Net.Godot
{
    /// <summary>
    /// 【对战自动机 · 路线B】**Bot 决策大脑**（纯逻辑，不依赖 Godot / 网络 / 单例）。
    ///
    /// 定位：给"客户端侧 Bot"（<see cref="SmartBotClient"/>）提供两件事——
    ///   ① `DecideAction`：在我的行动窗口里，从**当前快照**挑一条**意图**（出牌 / 建立资产 / 让过）；
    ///   ② `DecideChoice`：收到服务端 `ChoiceRequest` 时，回一条**合理默认**的 `ChoiceResult`。
    ///
    /// 为什么能"不做规则判定"：快照里的 `GameSnapshot.View`（`GameViewSnap`）是**服务端用生产规则函数
    /// 算好的合法性投影**（`PlayTargets` / `ActivatableUids` / `AbilityTargets` / `AreaAbilities`）。
    /// 本大脑只做"读投影 + 选一条 + 猜经济"，把"这条到底合不合法"交给服务端裁决（非法⇒`IntentResult.Error`
    /// ⇒客户端把它拉黑，见 `SmartBotClient`）。这样规则实现永远只有服务端一份，Bot 不会与规则分叉。
    ///
    /// 纪律：本类**绝不修改任何状态**，只读参数并返回决策；同样的输入必须得到同样的输出（便于单测）。
    /// </summary>
    public static partial class BotBrain
    {
        /// <summary>一条计划中的意图。`Key` 用于上层做"被拒绝就拉黑本轮别再试"的去重键。</summary>
        public struct PlannedAction
        {
            public PlayerIntent.Kind Kind;
            public string[] Args;
            public string Key;
            internal string[] SacrificeUids;
            internal int SacrificePrice;
            internal IReadOnlyDictionary<ActivationCostSlot, ActivationPaymentSnap[]> ActivationMaterials;
            internal int? VariableMana;
            internal string ActivationArea;
            internal string ActivationPayload;
            internal int? CoreRenown;
            internal SpareDeployment DelayedPlay;
        }

        // The seeded comparison harness can rank only already scored alternatives.
        internal delegate int OfflineRank(GameSnapshot view, PlannedAction original, PlannedAction[] alternatives);

        internal sealed record SpareDeployment(int Turn, string Uid, string Area);

        // Only the opt-in seeded test harness supplies this. No authority state or other seat is exposed.
        internal interface IExploration
        {
            bool PreserveBaseline => false;
            string[] Mulligan(IReadOnlyList<ZoneCardRef> hand, string[] normal);
            ChoiceResult SelectChoice(GameSnapshot snapshot, int seat, ChoiceRequest request, ChoiceResult normal);
            PlannedAction Select(GameSnapshot snapshot, int seat, PlannedAction normal,
                IReadOnlyList<(PlannedAction Action, double Score)> offers);
        }

        internal sealed record PlanTrace(double? PlanScore, double? ResponseSequenceAdvantage,
            string Decision = null, double? DirectUtility = null, double? FollowUpUtility = null);
        internal sealed record CandidateTrace(string Key, string Kind, string[] Arguments, double? Score, PlanTrace Plan = null);

        /// <summary>
        /// 【目标阵营】这张牌应当作用在**哪一边**的卡上。投影 `PlayTargets` 只回答"合法候选有哪些"，
        /// 答不出"哪个候选对我有利" —— 于是 Bot 会拿 `TargetUids[0]`，而那条大概率是敌方角色
        /// （候选池按争夺区顺序排，先手玩家的角色往往在前）。
        ///
        /// 用户实测（2026-11-06）："事务卡的目标不分敌我" —— 光能盾（为目标角色防止所有伤害）
        /// 被套到**敌方**角色上，等于白送一张牌。UWM 的对应做法见 `engine/bot-effect-forecast.mjs:102`
        /// （`sign = enemy ? 1 : -1`，逐候选按"伤害对方 / 增益己方"打分），本枚举就是那个 `sign`。
        /// </summary>
        public enum TargetSide
        {
            /// <summary>不限（默认 = 旧行为）：目标取投影的第一个合法候选。</summary>
            Any = 0,
            /// <summary>只打**本方**卡（增益 / 保护类：+防御、给关键字、防止伤害…）。</summary>
            Own = 1,
            /// <summary>只打**敌方**卡（去除 / 干扰类：消灭、伤害、回手、封印、遏制…）。</summary>
            Enemy = 2,
        }

        /// <summary>
        /// 一张手牌"打出时目标"的形态。**由调用方从卡模板读**（`BotPlayProfile.Describe`：读 `TargetRules` /
        /// `EffectData.Target` / `MultiTargetSlots`），本类只消费结论，不复制规则。
        ///
        /// 为什么需要它：服务端投影 `PlayTargets` 只回答"**此刻**有哪些合法卡目标"，
        /// 答不出"这张牌**本来**要不要目标"。需要目标而此刻没有候选时，`TargetUids` 同样是空
        /// ⇒ 会被误当成"无目标卡"裸打出去，而服务端 `PlayCard` 只在 `targetUid/targetCardUid`
        /// **非空时**才校验合法性 ⇒ **不拦**。结果是：卡进堆叠、结算时目标缺失、效果白丢
        /// （2026-11-06 用户实测："BOT 可以在没有目标的情况下打出需要目标的事务"）。
        /// </summary>
        public struct PlayTargetInfo
        {
            /// <summary>该卡打出时**必须**带一个目标（卡或地区）。真值且拿不到候选 ⇒ 不许裸打。</summary>
            public bool RequiresTarget;

            /// <summary>目标只可能是**地区**（角色落点 / `TargetRules` 只声明 Area）⇒ Bot 自己填 `Args[1]`。</summary>
            public bool AreaOnly;
            public bool AllowsArea;
            public bool RequiresAreaAndCard;

            /// <summary>服务端会接管"打出前选择"（多目标槽 / 选择一项 / 玩家目标）⇒ 裸打合法，服务端回环收目标。</summary>
            public bool ServerDriven;

            /// <summary>
            /// 这张牌打出去**什么都不会发生**（事务卡没有已实现/已声明的"打出结算"效果）。
            ///
            /// 判据来自效果注册表（`CardEffectFactory.IsRegistered` + 有没有 `OnSorceryCast` 条目），
            /// 不是规则判定：卡进了堆叠、结算时一条效果都没有 ⇒ 直接进墓地。
            /// 典型来源＝卡包尚未实现（只有 `.tres` 卡面文本、无 `Cards/Effects/...` 构造函数），
            /// 例如 2026-11-06 实测的 山火 / 安宁 / 破除（BQ、LC 包未实现）。
            ///
            /// 处置：**永远不打**，留在手里当"建立资产"的费用来源（一张废纸最合适的用处）。
            /// 依据 UWM 的结构：它把"能不能打"和"打了有没有用"一起算在 `actionEffectForecast`
            /// 里（`supported`＝该效果能否作用到目标上），分值 ≤ 0 的候选根本不会进候选表；
            /// 对应到 UWPro 就是"没有效果 ⇒ 没有候选"。
            /// </summary>
            public bool Effectless;

            /// <summary>
            /// 目标该打**哪一边**（见 <see cref="TargetSide"/>）。默认 `Any` ＝保持旧行为。
            ///
            /// 只在"这张牌的目标**是卡**"（而不是地区）时有意义：`Own` 时从 `PlayTargets.TargetUids`
            /// 里挑控制者＝自己的候选，`Enemy` 时挑别人的；**一个合口味的都没有 ⇒ 这张牌现在不打**
            /// （留在手里当建立资产的燃料，而不是把增益套给对面）。
            /// 判定来源＝`BotPlayProfile.InferTargetSide`（读效果动词的极性，照 UWM 的
            /// `removalEffects` / 无副作用动词白名单）。
            /// </summary>
            public TargetSide Side;
        }

        /// <summary>来自本座位投影的卡牌数据和规则预检。</summary>
        public sealed class ActionContext
        {
            public string Archetype { get; init; }
            internal bool PlanCurve { get; init; }
            internal bool Throne { get; init; }
            internal BotPlanOptions PlanOptions { get; init; }
            internal SurvivalTrial Survival { get; init; }
            internal SpareDeployment DelayedPlay { get; init; }
            internal string SubmittedDeck { get; init; }
            internal int? SubmittedShields { get; init; }
            internal int? RemainingShields { get; init; }
            internal PlayerCardData[] CurveGoals { get; init; }
            public BotDifficulty Difficulty { get; init; }
            internal bool CalibrationRules { get; init; }
            internal double AssetBias { get; init; }
            internal BotParameters Parameters { get; init; }
            internal Action<ScoreTrace> ObserveScore { get; init; }
            internal OfflineRank RankOffline { get; init; }
            internal Action<PlannedAction, CandidateTrace[]> Trace { get; init; }
            internal Action<PlannedAction> ObserveOpportunity { get; init; }
            internal Action<PlannedAction> ObserveCandidate { get; init; }
            internal IExploration Exploration { get; init; }
            internal BotOpponentInfo Opponent { get; init; }
            internal IReadOnlyDictionary<string, int> OwnLibrary { get; init; }
            internal IReadOnlyDictionary<string, int> SubmittedSpells { get; init; }
            public Func<string, Script.Data.Cards.PlayerCardData> TemplateOf { get; init; }
            public Func<string, bool> CanDeploy { get; init; }
            public Func<string, bool> IsRevealSource { get; init; }
            public Func<string, bool> CanEstablish { get; init; }
            internal Func<string, bool> CanTapForMana { get; init; }
            public Func<string, string, TargetSide> AbilitySide { get; init; }
            public Func<string, string, int?> AbilityCost { get; init; }
            public Func<string, string, EffectData> AbilityOf { get; init; }
            internal int ActivationSlots { get; init; } = int.MaxValue;
            public Func<string, string, bool> CanPayScoredAbilityCost { get; init; }
            public Func<string, int?> PlayCost { get; init; }
            internal Func<string, string, bool> QualifiesForReveal { get; init; }
            public Func<string, int?> RevealCost { get; init; }
        }

        public static PlannedAction? DecideAction(
            GameSnapshot snap, int seat, Func<string, int?> costOf = null, ICollection<string> excluded = null,
            Func<string, int> categoryOf = null, Func<string, string, bool> abilityIsSafe = null,
            Func<string, int> powerOf = null, Func<string, PlayTargetInfo?> playTargetOf = null,
            ActionContext context = null)
        {
            if (!CanPlanAction(snap, seat) || context?.Exploration != null && snap.View?.ViewerPlayerId != seat) return null;
            var player = snap.Players?.Find(p => p?.PlayerId == seat);

            var phase = (TurnManager.TurnPhase)snap.CurrentPhase;
            var hand = HandCards(snap, seat);
            // Offline counterfactuals must start from the ordinary competitive decision.
            bool exploring = context?.Exploration is { PreserveBaseline: false };
            bool curveEnabled = !exploring && context is { PlanCurve: true, CalibrationRules: false, TemplateOf: not null }
                && snap.View?.ViewerPlayerId == seat;
            // These deck experiments do not inherit Bell curve scoring.
            bool competitive = !exploring && context?.CalibrationRules != true;
            bool throne = competitive && context?.Throne == true;
            bool mixedThrone = throne && BotTactics.IsMixedThrone(context.Archetype);
            bool modern = competitive && context?.Archetype is BotTactics.ModernBell or BotTactics.KeeperEyes or BotTactics.KeeperTrial or BotTactics.KeeperSetupTrial;
            bool spellControl = competitive && context?.Archetype == "yellow-white-spells";
            bool revival = competitive && BotTactics.IsRevival(context?.Archetype);
            bool radioLoop = competitive && BotTactics.BasePoolStyle(context?.Archetype) == BotTactics.RadioStyle;
            bool mages = competitive && BotTactics.BasePoolStyle(context?.Archetype) == BotTactics.MageStyle;
            bool forceWindow = mages || spellControl && (context.PlanOptions == BotPlanOptions.None ||
                (context.PlanOptions & BotPlanOptions.ForceWindow) != 0);
            bool majorBudget = spellControl && curveEnabled && (context.PlanOptions & BotPlanOptions.MajorBudget) != 0;
            bool majorMemory = majorBudget && (context.PlanOptions & BotPlanOptions.MajorMemory) != 0;
            bool majorDenial = majorMemory && (context.PlanOptions & BotPlanOptions.MajorDenial) != 0;
            bool elderTrial = curveEnabled && context.PlanOptions == BotPlanOptions.SpellElder;
            bool peaceTrial = curveEnabled && context.PlanOptions == BotPlanOptions.SpellPeace;
            var curseTrial = curveEnabled ? context.PlanOptions & (BotPlanOptions.SpellYellow | BotPlanOptions.SpellKeepCurse)
                : BotPlanOptions.None;
            // Deck-specific options can disable curve scoring while retaining shared defense.
            var defense = curveEnabled ? context.PlanOptions &
                (BotPlanOptions.DefendPower | BotPlanOptions.DefendAnswer | BotPlanOptions.DefendCover)
                : BotPlanOptions.None;
            if (elderTrial || peaceTrial || curseTrial != BotPlanOptions.None) curveEnabled = false;
            bool answerTiming = curveEnabled && (context.PlanOptions & BotPlanOptions.AnswerTiming) != 0;
            if (answerTiming) curveEnabled = false;
            bool angel = curveEnabled && (context.PlanOptions & BotPlanOptions.Angel) != 0;
            if (angel) curveEnabled = false;
            angel &= context?.Archetype == "white-anglican";
            bool anglicanScore = angel && (context.PlanOptions & BotPlanOptions.AnglicanScore) != 0;
            bool anglicanOrder = anglicanScore && (context.PlanOptions & BotPlanOptions.AnglicanOrder) != 0;
            bool angelShield = anglicanOrder || anglicanScore && context.PlanOptions.HasFlag(BotPlanOptions.AngelShield);
            bool angelCover = anglicanOrder || anglicanScore && context.PlanOptions.HasFlag(BotPlanOptions.AngelCover);
            bool angelSupport = anglicanOrder || anglicanScore && context.PlanOptions.HasFlag(BotPlanOptions.AngelSupport);
            bool angelTenure = anglicanScore && context.PlanOptions.HasFlag(BotPlanOptions.AngelTenure);
            var renown = curveEnabled ? context.PlanOptions & BotPlanOptions.Renown : BotPlanOptions.None;
            if (renown != BotPlanOptions.None) curveEnabled = false;
            if (context?.Archetype != "green-black-renown") renown = BotPlanOptions.None;
            bool resource = renown != BotPlanOptions.None && context.PlanOptions.HasFlag(BotPlanOptions.Funding);
            bool saveAnswers = resource && context.PlanOptions.HasFlag(BotPlanOptions.PreserveAnswers);
            bool districtRace = resource && context.PlanOptions.HasFlag(BotPlanOptions.DistrictRace);
            bool openingComplete = curveEnabled && snap.TurnCount > 2 &&
                (context.PlanOptions & BotPlanOptions.OpeningOnly) != 0;
            if (openingComplete) curveEnabled = false;
            var silverDevelopment = spellControl && curseTrial != BotPlanOptions.None
                ? context.PlanOptions & BotPlanOptions.SilverDevelopment : BotPlanOptions.None;
            var silverTrials = spellControl && curseTrial != BotPlanOptions.None
                ? context.PlanOptions & BotPlanOptions.SilverTrials : BotPlanOptions.None;
            var policy = new BotArchetypePolicy(snap, seat, context?.Archetype)
            {
                RelicTrials = spellControl && curseTrial != BotPlanOptions.None
                    ? context.PlanOptions & BotPlanOptions.RelicCombined : BotPlanOptions.None
            };
            if (phase == TurnManager.TurnPhase.Mulligan)
            {
                var mulligan = new PlannedAction
                {
                    Kind = PlayerIntent.Kind.MulliganReport,
                    Args = (excluded?.Contains("mulligan") == true ? null
                        : mixedThrone ? BotTactics.MixedOpening(hand)
                        : throne ? BotTactics.ThroneMulligan(hand)
                        : angel ? BotTactics.AngelMulligan(hand)
                        : resource ? new BotTactics(snap, seat).ResourceMulligan(hand)
                        : policy.Mulligan(hand, costOf, categoryOf) ??
                            (curveEnabled ? BotCurvePlanner.Mulligan(snap, seat, hand, context) : null))
                        ?? Array.Empty<string>(),
                    Key = "mulligan",
                };
                if (context?.Exploration != null && excluded?.Contains("mulligan") != true)
                    mulligan.Args = context.Exploration.Mulligan(hand, mulligan.Args);
                context?.ObserveOpportunity?.Invoke(mulligan);
                context?.ObserveCandidate?.Invoke(mulligan);
                context?.Trace?.Invoke(mulligan, Array.Empty<CandidateTrace>());
                return mulligan;
            }

            var view = snap.View;
            bool actionStep = phase is TurnManager.TurnPhase.ActionFirst or TurnManager.TurnPhase.ActionSecond;
            bool ownStep = phase == (snap.FirstPlayerId == seat
                ? TurnManager.TurnPhase.ActionFirst : TurnManager.TurnPhase.ActionSecond);
            bool stackEmpty = snap.Stack == null || snap.Stack.Count == 0;
            bool stackLocked = view?.PlayLockedByStack == true ||
                snap.Stack?.Any(entry => entry?.NonResponsiveCoreEntry == true) == true;
            bool EnemyEntry(StackEntrySnap entry)
            {
                if (entry == null) return false;
                int owner = entry.ControllerId > 0 ? entry.ControllerId : entry.OwnerId;
                return owner > 0 && owner != seat;
            }
            int mana = player?.AvailableMana ?? 0;
            var difficulty = context?.Difficulty ?? BotDifficulty.Normal;
            var tactics = new BotTactics(snap, seat, context?.Archetype, context?.Opponent, context?.OwnLibrary)
            {
                UseAnswerTiming = answerTiming,
                Survival = spellControl && curseTrial != BotPlanOptions.None ? context.Survival : SurvivalTrial.None,
                SubmittedSpells = spellControl && curseTrial != BotPlanOptions.None &&
                    (context.PlanOptions & BotPlanOptions.SpellReserve) != 0 ? context.SubmittedSpells : null,
                // Simple Bell ends its opening planner on turn three, but still times sacrifices.
                PlanOptions = stackLocked ? BotPlanOptions.None : openingComplete ?
                    BotPlanOptions.HostSafety | (context.PlanOptions & BotPlanOptions.PatientEyes) :
                    curveEnabled ? context.PlanOptions : BotPlanOptions.None
            };
            bool defendPower = stackEmpty && (defense & BotPlanOptions.DefendPower) != 0;
            bool defendAnswer = stackEmpty && (defense & BotPlanOptions.DefendAnswer) != 0;
            bool preparingAngel = angel && tactics.PreparingAngel(hand);
            bool planAngel = (angelShield || angelCover) && ownStep && stackEmpty && !stackLocked &&
                hand.Any(c => BotTactics.IsCard(c, "JC081")) && tactics.ReadyForAngelSearch();
            bool seekShield = angelShield && planAngel;
            var delayed = (tactics.PlanOptions & BotPlanOptions.Spare) != 0 &&
                context.DelayedPlay is { } delayPlan && delayPlan.Turn == snap.TurnCount ? delayPlan : null;
            bool ambush = (tactics.PlanOptions & BotPlanOptions.CombatReveal) != 0;
            bool Threatened(string uid) => tactics.HasPendingEnemyTarget(uid);
            var advanced = difficulty == BotDifficulty.Normal ? null
                : new BotDifficultyPolicy(difficulty, snap, seat, context?.Opponent,
                    difficulty == BotDifficulty.Hard ? tactics.LikelyEnemyRecovery() : null);
            int temporary = player?.TemporaryMana ?? 0;
            int untappedAssets = Math.Max(0, mana - temporary);
            int privilege = player?.RemainingTieBreaks ?? 0;
            // Passing priority often needs neither a spending plan nor a search for later ties.
            // Keep the two windows local to this decision and preserve reaction ordering.
            BotTactics.WindowSpend[] responses = null, futureWindows = null;
            int? reservedMana = null, radio = null;
            // Reserve only an actually payable first seeker. Responses on the stack
            // remain available when protection or removal is more urgent.
            var seekerCard = context?.Archetype == "yellow-white-spells" && snap.TurnCount >= 3 &&
                stackEmpty && (ownStep || phase == TurnManager.TurnPhase.PreCombat) &&
                !snap.Zones.Any(c => c.ControllerId == seat && c.Zone == CardZone.AreaZone && !c.IsCovert &&
                    BotTactics.IsCard(c, "XG001"))
                ? snap.Zones.FirstOrDefault(card => card.IsCovert && card.ControllerId == seat &&
                    BotTactics.IsCard(card, "XG001") && view?.PayableRevealUids?.Contains(card.Uid) == true &&
                    view.PaidRevealBlockedUids?.Contains(card.Uid) != true) : null;
            string seeker = seekerCard?.Uid;
            int revealPrice = seeker == null ? 0 : (context?.RevealCost?.Invoke(seeker) ?? costOf?.Invoke(seeker) ?? 0);
            int seekerCost = revealPrice;
            if (seeker != null && (silverTrials & BotPlanOptions.SilverBudget) != 0)
                seekerCost += tactics.SeekerShieldCost(seeker, mana - seekerCost, context.PlayCost ?? costOf);
            bool peacePlan = seeker != null && tactics.Trial(SurvivalTrial.Peace) &&
                tactics.PeaceSetup(seekerCard) &&
                !tactics.ShieldStart(seekerCard.ZoneDetailId, mana - revealPrice, context.PlayCost ?? costOf);
            var cover = ownStep && stackEmpty && context?.Archetype == "yellow-white-spells"
                ? tactics.SilverProtection(context.PlayCost ?? costOf) : default;
            // Non-defensive setup must not consume the last payable shield.
            // A score penalty alone can be outweighed by the relic's engine bonus.
            int shieldFloor = spellControl ? tactics.ShieldFloor(cover.Shield, context.PlayCost ?? costOf) : 0;
            int survivalFloor = 0;
            if (tactics.Trial(SurvivalTrial.Shield) && stackEmpty)
            {
                foreach (var shield in hand.Where(c => BotTactics.IsCard(c, "JC078")))
                    survivalFloor = Math.Max(survivalFloor, tactics.ShieldFloor(shield.Uid, context.PlayCost ?? costOf));
            }
            var major = context?.Archetype == "yellow-white-spells" && stackEmpty
                ? tactics.MajorReserve(context.PlayCost ?? costOf) : default;
            int majorPenalty = !majorBudget || major.Cost <= 0 ? 90 :
                majorMemory && tactics.MajorThreatWindow(true) ? 285 : 185;
            int RadioReserve() => radio ??= tactics.RadioRevealReserve(context?.RevealCost ?? costOf);
            BotTactics.WindowSpend[] Responses() => responses ??= tactics.ResponseWindows(
                tactics.ReactionOptions(hand, context?.TemplateOf, context?.PlayCost ?? costOf,
                    context?.AbilityOf, context?.AbilityCost)
                    .OrderByDescending(option => option.Value).ThenBy(option => option.Cost)).ToArray();
            int? ritualReserve = null;
            int RitualReserve() => ritualReserve ??= (renown & BotPlanOptions.Answer) != 0
                ? tactics.RitualReserve(context.PlayCost ?? costOf) : 0;
            int? delayedReserve = null;
            BotTactics forecast = null;
            BotTactics DelayView() => (tactics.PlanOptions & BotPlanOptions.StagedReveal) == 0 ? tactics
                : forecast ??= BotTactics.ForContestForecast(snap, seat, context);
            int reviveReserve = revival ? tactics.RevivalReserve(mana) : 0;
            int throneReserve = throne ? tactics.ThroneReserve() : 0;
            int keeperReserve = modern ? tactics.KeeperReserve() : 0;
            int elderReserve = throne && ownStep && stackEmpty ? tactics.BlueElderReserve(hand) : 0;
            int mageReserve = mages ? tactics.MageReserve(mana - temporary) : 0;
            bool reserveGuard = mages && tactics.ReserveGuard();
            int DelayedReserve() => delayedReserve ??= delayed == null ? 0 : DelayView().DelayedReserve(delayed);
            int Reserve() => reservedMana ??= Math.Max(BotTactics.PlanWindowBudget(Responses(), untappedAssets,
                renown: tactics.RenownBudget).Cost, Math.Max(RitualReserve(), Math.Max(RadioReserve(), DelayedReserve())));
            int Spendable() => Math.Max(0, mana - Reserve());
            Dictionary<(int Mana, string Source, PlayerIntent.Kind Kind), double> budgetLoss = null;
            double PaymentPenalty(PlannedAction move, int cost, ActivationAbilitySnap quote = null, bool consumesSource = false)
            {
                int nextMana = Math.Max(0, mana - Math.Max(cost, temporary));
                futureWindows ??= Responses().Concat(tactics.LaterTieWindows()).ToArray();
                double loss = tactics.ResponseLoss(futureWindows, move, untappedAssets, nextMana, privilege,
                    tactics.RenownBudget, quote, consumesSource);
                return Math.Min(72, loss * 2) +
                    (reserveGuard && cost > temporary && nextMana < 2 &&
                        !BotTactics.IsCard(Visible(move.Args[0]), "XQ005") &&
                        !BotTactics.IsCard(Visible(move.Args[0]), "JC004") ? 119 : 0) +
                    (reviveReserve > nextMana && cost > temporary && move.Kind != PlayerIntent.Kind.RevealCovert &&
                        !BotTactics.IsCard(Visible(move.Args[0]), "BQ082") &&
                        !BotTactics.IsCard(Visible(move.Args[0]), "JC133") ? 185 : 0) +
                    (mageReserve > nextMana && cost > temporary && move.Kind != PlayerIntent.Kind.RevealCovert &&
                        move.Args.Length < 3 ? 125 : 0) +
                    (keeperReserve > nextMana && cost>temporary && move.Kind!=PlayerIntent.Kind.RevealCovert &&
                        move.Args.Length<3 && !BotTactics.IsCard(Visible(move.Args[0]),"JZ054") ? 130 : 0) +
                    (elderReserve>nextMana && cost>temporary && move.Kind!=PlayerIntent.Kind.RevealCovert &&
                        !BotTactics.IsCard(Visible(move.Args[0]),"JC032") ? 140 : 0) +
                    (throneReserve > nextMana && cost > temporary && move.Kind != PlayerIntent.Kind.RevealCovert ? 155 : 0) +
                    (major.Cost > 0 && nextMana < major.Cost && cost > temporary &&
                        move.Args[0] != major.Uid && move.Args[0] != cover.Shield &&
                        move.Args[0] != cover.Blink && move.Args[0] != seeker ? majorPenalty : 0) +
                    (cover.Cost > 0 && nextMana < cover.Cost && cost > temporary &&
                        move.Args[0] != cover.Shield && move.Args[0] != cover.Blink ? 112 : 0) +
                    (seeker != null && move.Args[0] != seeker && cost > temporary &&
                        nextMana < seekerCost && seekerCost <= mana ? 92 : 0) +
                    (delayed != null && delayed.Uid != move.Args[0] && cost > temporary && nextMana < DelayedReserve()
                        ? 140 : 0) +
                    (ambush && cost > temporary && nextMana < tactics.AmbushReserve(move.Args[0])
                        ? tactics.PlannedAmbush ? 104 : 64 : 0) +
                    (cost > temporary && nextMana < RitualReserve() &&
                        !BotTactics.IsCard(Visible(move.Args[0]), "JZ055") ? 88 : 0) +
                    (cost > temporary && nextMana < RadioReserve() ? tactics.RadioSpendPenalty(move.Args[0]) : 0);
            }
            double ReservePenalty(int cost, string source, PlayerIntent.Kind kind = PlayerIntent.Kind.PlayCard)
            {
                var key = (cost, source, kind);
                budgetLoss ??= new();
                if (!budgetLoss.TryGetValue(key, out double value))
                    budgetLoss[key] = value = PaymentPenalty(new PlannedAction { Kind = kind, Args = new[] { source } }, cost);
                return value;
            }
            double VariantPenalty(PlannedAction move)
            {
                string source = move.Args[0];
                if (move.CoreRenown is int fame && view?.PlayTargets?.Find(row => row.SourceUid == source)?.CorePayment is { } core)
                    return PaymentPenalty(move, core.OrdinaryMana + core.RestTotal - fame);
                if (move.SacrificeUids != null) return PaymentPenalty(move, move.SacrificePrice);
                var quote = view?.ActivationAbilities?.Find(row => row.SourceUid == source && row.EffectId == move.Args[1]);
                var ability = context?.AbilityOf?.Invoke(source, move.Args[1]);
                int price = quote?.ManaPayment ?? context?.AbilityCost?.Invoke(source, move.Args[1]) ?? ability?.Cost ?? 0;
                bool spent = ability?.ActivateCondition is string condition &&
                    (condition.Contains("横置本角色") || condition.Contains("牺牲本角色") || condition.Contains("牺牲本卡") ||
                     condition.Contains("移回拥有者手中") || condition.Contains("弃置本卡"));
                return PaymentPenalty(move, price + (move.VariableMana ?? 0), quote, spent);
            }
            var areas = AreaUids(snap);
            int DeployCost(string area) => view?.DeployCosts?.GetValueOrDefault(area, 1) ?? 1;
            bool canFundDeploy = areas.Any(area => mana >= DeployCost(area));
            var playTargets = CollectPlayTargets(snap);
            var blockedPlays = view?.PlayTargets?.Where(play => play?.NormalPlayBlocked == true)
                .Select(play => play.SourceUid).ToHashSet();
            // First visible occurrence wins. Never index a concealed template.
            var cards = new Dictionary<string, ZoneCardRef>(StringComparer.Ordinal);
            if (snap.Zones != null)
                foreach (var card in snap.Zones)
                    if (card?.Uid != null && !card.IsHidden) cards.TryAdd(card.Uid, card);
            ZoneCardRef Visible(string uid) => uid == null ? null : cards.GetValueOrDefault(uid);
            PlannedAction? best = null;
            double bestScore = double.NegativeInfinity;
            bool pivot = angelTenure && context.PlanOptions.HasFlag(BotPlanOptions.AnglicanPivot) &&
                stackEmpty && snap.CurrentPhase is >= 5 and <= 8 && mana >= 1 &&
                cards.Values.Any(c => c.ControllerId == seat &&
                    (BotTactics.IsCard(c, "XQ029") || BotTactics.IsCard(c, "JC078")));
            bool redirectSilver = spellControl && curseTrial != BotPlanOptions.None &&
                (context.PlanOptions & BotPlanOptions.SilverRedirect) != 0 && ownStep && stackEmpty;
            bool orderReveals = tactics.ThronePlanning && stackEmpty && phase is >= TurnManager.TurnPhase.PreCombat and <= TurnManager.TurnPhase.CombatPower &&
                view?.PayableRevealUids?.Count > 1;
            bool streetPlacement = tactics.StreetTrial && ownStep && stackEmpty && snap.TurnCount > 2 &&
                hand.Any(c => BotTactics.IsCard(c, "JC084"));
            var tracedOffers = streetPlacement || tactics.SeparateLane && ownStep && stackEmpty || orderReveals || redirectSilver || pivot || context?.Trace != null || context?.Exploration != null || planAngel && angelCover
                ? new List<(PlannedAction Action, double Score)>() : null;
            bool hasPaidAction = false;
            var monkActions = new List<(string Source, string Effect, double Score)>();
            var turnPlanner = ownStep && stackEmpty && context?.TemplateOf != null
                ? new BotTurnPlanner(snap, seat, Spendable(), hand, context, tactics) : null;
            BotCurvePlanner curve = null;
            BotCurvePlanner Curve() => !curveEnabled || turnPlanner == null || stackLocked ? null
                : curve ??= new BotCurvePlanner(snap, seat, hand, context, mana);
            bool Excluded(string key) => excluded?.Contains(key) == true;
            var opportunities = (pivot || context?.ObserveOpportunity != null || context?.Exploration != null) &&
                view?.ViewerPlayerId == seat ? new OpportunitySet(snap, context, mana, areas, excluded, tactics) : null;
            var parameters = context?.Parameters ?? (context?.AssetBias is double bias && bias != 0
                ? new BotParameters(AssetBias: bias) : BotParameters.Default);
            Func<PlannedAction, double, double, double> adjust = context?.ObserveScore == null && parameters == BotParameters.Default
                ? null : new CandidateScoring(context, tactics, parameters).Apply;
            HashSet<(string Uid, string Area)> directSilver = null;
            void OfferPlan(PlannedAction action, double score, double reserved = 0)
            {
                if (Excluded(action.Key)) return;
                bool variant = action.SacrificeUids != null || action.CoreRenown.HasValue ||
                    action.Kind == PlayerIntent.Kind.ActivateAbility;
                if (turnPlanner != null && action.Args.Length > 0)
                    (action, score) = turnPlanner.Add(action, score, variant ? VariantPenalty : null, adjust, reserved);
                else
                {
                    if (variant && ownStep && stackEmpty)
                    {
                        reserved = VariantPenalty(action);
                        score -= reserved;
                    }
                    if (adjust != null) score = adjust(action, score, reserved);
                }
                if (!double.IsFinite(score)) return;
                if (spellControl && action.Kind == PlayerIntent.Kind.PlayCard && action.Args is { Length: 2 } &&
                    BotTactics.IsCard(Visible(action.Args[0]), "XG001"))
                    (directSilver ??= new()).Add((action.Args[0], action.Args[1]));
                context?.ObserveCandidate?.Invoke(action);
                tracedOffers?.Add((action, score));
                if (score <= bestScore) return;
                best = action;
                bestScore = score;
            }
            void Offer(PlayerIntent.Kind kind, string key, double score, params string[] args) =>
                OfferPlan(new PlannedAction { Kind = kind, Key = key, Args = args }, score);
            void OfferReserved(PlayerIntent.Kind kind, string key, double score, double reserved, params string[] args) =>
                OfferPlan(new PlannedAction { Kind = kind, Key = key, Args = args }, score, reserved);

            void OfferTargeted(PlayerIntent.Kind kind, string key, double score, string target,
                EffectData effect, int cost, string[] args, double reserved = 0)
            {
                if (Excluded(key)) return;
                if (kind == PlayerIntent.Kind.ActivateAbility && tactics.HasMill(effect))
                {
                    double mill = tactics.BestMillValue(effect);
                    if (mill < 0 && effect.Actions.All(a => a?.Verb == ActionVerb.MillTopToGraveyard)) return;
                    score += Math.Clamp(mill, -75, 75);
                }
                if (defendAnswer) score += tactics.DefenseAnswer(target, effect);
                score += tactics.RemovalSwing(target, effect, cost) + tactics.ControlGain(target, effect);
                score -= tactics.TargetTriggerCost(target, args[0], kind == PlayerIntent.Kind.PlayCard, cost);
                score += tactics.InvestigationRelief(target, args[0], effect);
                var source = context?.TemplateOf?.Invoke(args[0]);
                bool quick = kind == PlayerIntent.Kind.ActivateAbility
                    ? effect?.ActivateWindow?.StartsWith("快速", StringComparison.Ordinal) == true
                    : source?.CanPlayAsResponse() == true || view?.QuickPlayUids?.Contains(args[0]) == true;
                if (quick)
                {
                    var legalTargets = kind == PlayerIntent.Kind.ActivateAbility
                        ? view?.AbilityTargets?.Find(row => row.SourceUid == args[0] && row.EffectId == effect?.EffectId)?.TargetUids
                        : view?.PlayTargets?.Find(row => row.SourceUid == args[0])?.TargetUids;
                    if (tactics.WaitForContest(args[0], target, effect, source?.LimitToActionPhaseOnly == true)) return;
                    score += tactics.FastRemovalTiming(target, args[0], effect, source?.LimitToActionPhaseOnly == true, legalTargets);
                    if (source?.LimitToActionPhaseOnly != true && source?.ExtraCost == null)
                        score += tactics.QuickBattleIntervention(target, effect, cost, args[0]);
                }
                var pressure = tactics.AgainstShield(target, effect, cost);
                if (delayed != null && (tactics.PlanOptions & BotPlanOptions.StagedReveal) != 0 &&
                    kind == PlayerIntent.Kind.PlayCard && pressure.Counters == 0 && target != null)
                    score += DelayView().CompareRemoval(delayed, key, args[0], target, effect, cost, reserved);
                if (pressure.Counters > 0 && source?.ExtraCost == null)
                    turnPlanner?.AddShield(new PlannedAction { Kind = kind, Key = key, Args = args }, target, score, pressure);
                if (pressure.Counters == 0)
                {
                    if (tactics.DamageWastedBySpirit(target, effect)) return;
                    score += tactics.SpiritRemoval(args[0], target, effect, ownStep ? Spendable() - cost : -1,
                        context?.PlayCost ?? costOf);
                }
                var move = new PlannedAction { Kind = kind, Key = key, Args = args };
                if (kind == PlayerIntent.Kind.ActivateAbility && curveEnabled && !stackLocked)
                    move.ActivationMaterials = tactics.PaidActionMaterials(args[0], args[1], target);
                if (turnPlanner == null && move.ActivationMaterials == null && kind == PlayerIntent.Kind.ActivateAbility &&
                    view?.ActivationAbilities?.Find(row => row.SourceUid == args[0] && row.EffectId == args[1])
                        ?.PaymentOptions is { Count: > 0 } options)
                {
                    var plan = tactics.ActivationPlans(args[0], args[1], target, options)
                        .Where(item => cost + (item.Variable ?? 0) <= mana)
                        .OrderBy(item =>
                        {
                            var candidate = move;
                            candidate.ActivationMaterials = item.Materials;
                            candidate.VariableMana = item.Variable;
                            return item.Loss + VariantPenalty(candidate);
                        }).FirstOrDefault();
                    if (plan.Materials == null) return;
                    move.ActivationMaterials = plan.Materials;
                    move.VariableMana = plan.Variable;
                    score -= Math.Max(0, plan.Loss);
                }
                OfferPlan(move, pressure.Limit(score), reserved);
            }

            int Control(string uid)
            {
                var card = Visible(uid);
                if (card != null) return card.ControllerId > 0 ? card.ControllerId : card.ZoneOwnerId;
                var item = snap.Stack?.Find(entry => entry?.SourceUid == uid);
                return item == null ? -1 : item.ControllerId > 0 ? item.ControllerId : item.OwnerId;
            }

            bool FitsSide(string uid, TargetSide side, bool allUnknown)
                => side == TargetSide.Any || allUnknown ||
                    (Control(uid) > 0 && (side == TargetSide.Own) == (Control(uid) == seat));

            double TargetPriority(string uid, TargetSide side)
            {
                var card = Visible(uid);
                if (card == null || side == TargetSide.Any) return 0;
                return Math.Min(12, Math.Max(0, card.CurrentPower) * 2 + Math.Max(0, card.CurrentStrength)
                    + Math.Max(0, costOf?.Invoke(uid) ?? 0));
            }

            // Quote one additional mana only for a projected hand play. Never offer the
            // unaffordable play itself. The next decision uses the server's fresh view.
            bool canFund = resource && ownStep && stackEmpty && !stackLocked && player.TemporaryMana == 0 &&
                view.ActivationAbilities?.Any(a => a is { Activatable: true, EffectId: BotTactics.ManagerMana } &&
                    !Excluded("act:" + a.SourceUid + ":" + a.EffectId)) == true;
            double fundedScore = 0;
            var readyRoles = districtRace && ownStep && stackEmpty && snap.TurnCount >= 5
                ? new HashSet<string>() : null;
            // UniqueRule checks identity across all face-up characters and attachments,
            // including exhausted or text-suppressed ones. Covert deployment is still safe.
            bool WouldDuplicateUnique(ZoneCardRef source, PlayerCardData template)
            {
                const CardCategory permanent = CardCategory.Character | CardCategory.Attachment;
                if (!competitive || string.IsNullOrWhiteSpace(template?.UniqueField) ||
                    (template.CategoryFlag & permanent) == 0) return false;
                foreach (var current in cards.Values)
                {
                    if (current.Uid == source.Uid || current.ControllerId != seat || current.IsHidden ||
                        current.IsCovert || current.Zone is not (CardZone.AreaZone or CardZone.AttachedZone)) continue;
                    var other = context?.TemplateOf?.Invoke(current.Uid) ??
                        Script.IO.CardTemplateLookup.ResolveByUid(current.TemplateUid) as PlayerCardData;
                    if (other?.UniqueField == template.UniqueField &&
                        ((current.CategoryFlagOverride != 0 ? (CardCategory)current.CategoryFlagOverride :
                            other.CategoryFlag) & permanent) != 0) return true;
                }
                return false;
            }

            void OfferPlay(ZoneCardRef card, double baseScore, bool core = false)
            {
                string uid = card.Uid;
                string key = "play:" + uid;
                if (Excluded(key) || blockedPlays?.Contains(uid) == true) return;
                if (modern && (BotTactics.IsCard(card,"JC119") ||
                    BotTactics.IsCard(card,"JZ037") && !tactics.HardCastEnd())) return;
                if (resource && BotTactics.IsCard(card, "WM011") && tactics.SaveManager(hand.Count)) return;
                var template = context?.TemplateOf?.Invoke(uid);
                var replacement = BotTactics.IsCard(card, "WM055") && card.Zone == CardZone.Hand &&
                    ownStep && stackEmpty ? tactics.CurrentStorage : null;
                if (replacement == null && WouldDuplicateUnique(card, template)) return;
                if (template?.CannotBePlayedNormally == true || tactics.DoomBlocks(template) || tactics.RunawayBlocks(template)) return;
                // 死灵召唤的第二个必选槽在选完地区后才询问。没有己方墓地角色时不要启动再取消。
                if (BotTactics.IsCard(card, "JC092") && !snap.Zones.Any(c => c != null && !c.IsHidden &&
                    c.Zone == CardZone.Graveyard && c.ZoneOwnerId == seat && c.TemplateUid != null &&
                    (context?.TemplateOf?.Invoke(c.Uid) ?? Script.IO.CardTemplateLookup.ResolveByUid(c.TemplateUid)
                        as Script.Data.Cards.PlayerCardData)?.CategoryFlag.HasFlag(CardCategory.Character) == true)) return;

                // The extra-cost choice opens after PlayCard is acknowledged. An empty sacrifice pool
                // can therefore look like a successful action even though no spell reached the stack.
                if (template?.ExtraCost is { Kind: ExtraCostKind.SacrificeCharacter, Mandatory: true } extra &&
                    extra.Sacrifice?.AllowCovert != true && !cards.Values.Any(c => c.ControllerId == seat &&
                        !c.IsCovert && c.Zone is CardZone.AreaZone or CardZone.AttachedZone &&
                        ((c.CategoryFlagOverride != 0 ? (CardCategory)c.CategoryFlagOverride :
                            (context?.TemplateOf?.Invoke(c.Uid) ?? Script.IO.CardTemplateLookup.ResolveByUid(c.TemplateUid)
                                as PlayerCardData)?.CategoryFlag ?? 0) & CardCategory.Character) != 0)) return;

                var category = template?.CategoryFlag ?? (CardCategory)(categoryOf?.Invoke(uid) ?? 0);
                bool sorcery = (category & CardCategory.Sorcery) != 0;
                if (sorcery && tactics.SorceryLocked) return;
                bool quick = view?.QuickPlayUids?.Contains(uid) == true
                    || (sorcery && template?.CanPlayAsResponse() == true);
                bool actionOnly = actionStep && sorcery && template?.LimitToActionPhaseOnly == true;
                if (stackLocked || (!quick && !actionOnly && (!ownStep || !stackEmpty))) return;
                int? cost = context?.PlayCost?.Invoke(uid) ?? costOf?.Invoke(uid) ?? template?.Cost;
                if (angel && card.Zone == CardZone.Hand && BotTactics.IsCard(card, "JC081"))
                {
                    cost = tactics.AngelPrice(card, template, cost, hand, context.QualifiesForReveal);
                    if (cost == null) return;
                }
                bool doom = BotTactics.IsCard(card, "JZ042");
                if (doom && cost >= 0) cost = tactics.DoomAffordablePrice(cost.Value);
                var projectedPlay = view?.PlayTargets?.Find(entry => entry.SourceUid == uid);
                int? coreRenown = null;
                if (core && projectedPlay?.CorePayment is { } coreQuote)
                {
                    int renown = context?.Archetype == "shoggoth-locking"
                        ? tactics.CoreRenownPayment(coreQuote.OrdinaryMana, coreQuote.RestTotal, coreQuote.MinRenown, coreQuote.MaxRenown)
                        : coreQuote.MinRenown;
                    cost = coreQuote.OrdinaryMana + coreQuote.RestTotal - renown;
                    coreRenown = renown;
                }
                var targetPrices = projectedPlay?.TargetCosts;
                if (opportunities != null && projectedPlay != null && !(template?.Cost < 0))
                    opportunities.Play(card, projectedPlay, category, playTargetOf?.Invoke(uid) ?? BotPlayProfile.Describe(template),
                        cost, core, ownStep && stackEmpty);
                if (!core && ownStep && stackEmpty && template != null &&
                    projectedPlay?.SacrificeDiscount is { } sacrifice && !tactics.PreferConcealMatuta(card))
                {
                    foreach (var route in tactics.SacrificeDiscountRoutes(template, sacrifice, Spendable())
                                 .Where(route => projectedPlay.AllowsArea(route.Area)))
                        OfferPlan(new PlannedAction { Kind = PlayerIntent.Kind.PlayCard, Key = key + "@" + route.Area,
                            Args = new[] { uid, route.Area }, SacrificeUids = route.Victims, SacrificePrice = route.Price },
                            42 + route.Value + policy.PlayBonus(card, route.Area, null));
                }
                bool fund = canFund && card.Zone == CardZone.Hand && projectedPlay != null && !core;
                int budget = mana + (fund ? 1 : 0);
                if (!core && (template?.Cost < 0 || cost > budget && targetPrices?.Values.Any(price => price <= budget) != true)) return;

                if (tactics.HoldSpell(card, template, ownStep && stackEmpty, context?.PlayCost ?? costOf)) return;
                var shape = playTargetOf?.Invoke(uid);
                if (preparingAngel && card.Zone == CardZone.Hand && !tactics.AngelOpeningPlay(card, template)) return;
                if (!preparingAngel && ownStep && stackEmpty && canFundDeploy && player?.DeployCovertBlocked != true && player?.DeployCovertCount != 0 &&
                    context?.CanDeploy?.Invoke(uid) == true && tactics.PreferConcealMatuta(card)) return;
                if (shape?.Effectless == true) return;
                var effects = template?.EffectDataList?.Where(e => e?.Timing == EffectTiming.OnSorceryCast).ToArray();
                if (effects is { Length: > 0 } && effects.All(tactics.BlockedDrawOnly)) return;
                var cast = BotTactics.CastEffect(template);
                int printedCost = Math.Clamp(cost ?? 0, 0, 20);
                double score = baseScore - printedCost;
                var side = shape?.Side ?? TargetSide.Any;
                bool isTask = category == CardCategory.QuestLand;
                bool shield = BotTactics.IsCard(card, "JC078") || template?.UID?.StartsWith("JC078_", StringComparison.Ordinal) == true;
                bool counter = BotTactics.IsCounter(template);
                if (isTask) score += 15;

                void Candidate(double adjustment, string area, string target = null)
                {
                    if (projectedPlay?.AllowsArea(area) == false) return;
                    var variant = area != null && target != null ? area + "@" + target : area ?? target;
                    string variantKey = variant == null ? key : key + "@" + variant;
                    if (Excluded(variantKey)) return;
                    int targetPrice = target != null && targetPrices?.TryGetValue(target, out int quote) == true ? quote : printedCost;
                    if (targetPrice > budget) return;
                    if (survivalFloor > 0 && mana - targetPrice < survivalFloor &&
                        !BotTactics.IsCard(card, "JC078") && !BotTactics.IsCard(card, "BQ073") &&
                        !BotTactics.IsCard(card, "XQ003") && !BotTactics.IsCard(card, "XG003") &&
                        !BotTactics.IsCard(card, "JC006")) return;
                    if (shieldFloor > 0 && mana - targetPrice < shieldFloor &&
                        (BotTactics.IsCard(card, "XG006") || BotTactics.IsCard(card, "WM055"))) return;
                    // XG003 moves its target to the bottom. MoveToZone in general is neutral.
                    if (spellControl && BotTactics.IsCard(card, "XG003") && Control(target) != 3 - seat) return;
                    if (forceWindow && BotTactics.IsCard(card, "BQ073") && tactics.WaitForPeace(uid, target)) return;
                    if (competitive && target != null && tactics.DelayGate(card, target)) return;
                    if (competitive && !stackEmpty && effects is [ { } targeted ] &&
                        tactics.RedundantTarget(target, targeted)) return;
                    if (forceWindow && BotTactics.IsCard(card, "XQ003") &&
                        !(Control(target) == seat && BotTactics.IsCard(Visible(target), "XG001")))
                    {
                        int tap = tactics.ForceFieldValue(target, targetPrice);
                        if (tap <= 0) return;
                        adjustment = tap - score;
                    }
                    double bonus = policy.PlayBonus(card, area, target);
                    if (revival && card.Zone == CardZone.Hand) bonus += tactics.RevivalPlay(card, area);
                    if (modern) bonus += tactics.DirectSkull(card, area);
                    if (radioLoop && card.Zone == CardZone.Hand) bonus += tactics.RadioPlay(card);
                    if (radioLoop) bonus += tactics.RadioLane(card, area);
                    if (throne) bonus += tactics.ThronePlay(card, area) + tactics.BlueTempo(card,area);
                    if (mixedThrone)
                    {
                        int plan = tactics.MixedPlay(card, area, hand);
                        if (plan <= BotArchetypePolicy.Hold) return;
                        bonus += plan;
                    }
                    if (mages && card.Zone == CardZone.Hand) bonus += tactics.MagePlay(card, area);
                    if (replacement != null)
                    {
                        int renewal = tactics.StorageScore(replacement.Uid, BotTactics.StorageRoute.Replace,
                            mana - targetPrice, shieldFloor);
                        if (renewal == 0) return;
                        bonus = renewal - score - adjustment;
                    }
                    if (answerTiming && target != null)
                    {
                        bonus += tactics.DispelValue(card, Visible(target));
                        bonus += tactics.BounceValue(target, uid, cast, quick, actionOnly);
                        if (ownStep && stackEmpty && BotTactics.IsCard(card, "JC006") &&
                            tactics.HasAnswerFor(target, context?.PlayCost ?? costOf, mana, permanent: true))
                            bonus -= tactics.SilverDraws > 0 ? 24 : 105;
                    }
                    if (context?.Archetype == "yellow-white-spells")
                    {
                        if (spellControl && elderTrial && area != null && BotTactics.IsCard(card, "LC011"))
                            bonus += tactics.ElderLanding(area);
                        if (spellControl && peaceTrial && BotTactics.IsCard(card, "BQ073"))
                            bonus += tactics.PeaceInvestigation(target);
                        if (BotTactics.IsCard(card, "XG003")) bonus += tactics.SpellControlTarget(Visible(target));
                        if (peacePlan && BotTactics.IsCard(card, "BQ073") && mana - targetPrice < seekerCost &&
                            tactics.PeaceProtection(target) <= 0 && tactics.PeaceInvestigation(target) <= 0)
                            bonus -= 86;
                        if (ownStep && stackEmpty && target != null && tactics.SubmittedSpells != null)
                            bonus += tactics.CycleTarget(card, Visible(target));
                        if (BotTactics.IsCard(card, "BQ073") && tactics.PeaceProtection(target) > 0)
                            bonus += cover.Shield == uid ? 105 : cover.Shield != null ? -90 : 35;
                        else if (ownStep && stackEmpty && (uid == cover.Shield || uid == cover.Blink) && !Threatened(target))
                            bonus -= 110;
                    }
                    if (resource) bonus += tactics.ResourcePlacement(card, area, hand);
                    if (districtRace && area != null && category.HasFlag(CardCategory.Character))
                    {
                        bonus += tactics.DistrictInvestment(area, template);
                        if (readyRoles != null && targetPrice <= Spendable() && template?.Strength > 0 &&
                            card.Zone == CardZone.Hand) readyRoles.Add(uid);
                    }
                    if (anglicanScore && card.Zone == CardZone.Hand && area != null &&
                        (BotTactics.IsCard(card, "JC079") || BotTactics.IsCard(card, "JC080")))
                    {
                        var scorePlay = tactics.ScoringRole(card, area, mana - targetPrice);
                        if (!scorePlay.HasValue) return;
                        bonus += scorePlay.Value;
                    }
                    if (angel && BotTactics.IsCard(card, "JC081")) bonus += 155;
                    if (angelTenure && area != null && card.Zone == CardZone.Hand && BotTactics.IsCard(card, "JC081"))
                        bonus += tactics.AngelTenure(area, template);
                    if (angelSupport && area != null && card.Zone == CardZone.Hand)
                        bonus += tactics.AnglicanPlacement(card, area, hand);
                    if (preparingAngel && BotTactics.IsCard(card, "XG022")) bonus += 40;
                    if ((renown & BotPlanOptions.Street) != 0 && BotTactics.IsCard(card, "JC084") &&
                        tactics.StreetOpening(area)) bonus += 68;
                    bonus -= (targetPrice - printedCost) * 3;
                    if (context?.Archetype == "yellow-white-spells" && BotTactics.IsCard(card, "XG001"))
                    {
                        bonus = tactics.RefillEngine(uid, area, Spendable() - printedCost, context?.PlayCost ?? costOf);
                        if (tactics.ShieldStart(area, mana - targetPrice, context.PlayCost ?? costOf))
                            bonus = Math.Max(85, bonus);
                        if (silverDevelopment != BotPlanOptions.None && ownStep && stackEmpty)
                            bonus += tactics.SilverDevelopment(area, false, false, mana - targetPrice,
                                context.PlayCost ?? costOf, silverDevelopment);
                    }
                    if (context?.Archetype == "yellow-white-spells" && area != null && category.HasFlag(CardCategory.Character))
                        bonus += tactics.SilverPlacement(card, area, template?.Power ?? 0, false,
                            Spendable() - targetPrice, context.PlayCost ?? costOf);
                    if (context?.Archetype == "blue-dragon-feast" && BotTactics.IsCard(card, "BQ030"))
                        bonus += tactics.RefillEngine(uid, area, Spendable() - printedCost, context?.PlayCost ?? costOf) * 0.5;
                    if (BotTactics.IsCard(card, "BQ091"))
                        bonus += tactics.GraveStudy(uid, area, Spendable() - printedCost, context?.PlayCost ?? costOf);
                    if (context?.Archetype == "shoggoth-locking" && BotTactics.IsCard(card, "BQ064")) bonus = 0;
                    if (context?.Archetype == "green-black-renown" && target != null && BotTactics.IsCard(card, "BH012"))
                        bonus = tactics.GreenEmployeePlay(target);
                    if (context?.Archetype == "purple-matriarch" && target != null && BotTactics.IsCard(card, "XQ044"))
                    {
                        double host = tactics.PurpleHost(Visible(target));
                        if (host <= 0 || tactics.LibraryBudget() == 0) return;
                        bonus += host;
                    }
                    if (bonus <= BotArchetypePolicy.Hold) return;
                    if (Curve() is { } development && !core && !sorcery)
                    {
                        bonus += development.Play(card, template, targetPrice) + tactics.PlacementImpact(card, area ?? target, mana);
                        if (template != null && areas.Contains(area ?? target))
                        {
                            bonus -= tactics.EarlyClaimPenalty(area ?? target, template.Power);
                            bonus += tactics.RacePlacement(area ?? target, template);
                            if (card.Zone == CardZone.Hand)
                                bonus += development.MidEyeValue(area ?? target, template);
                        }
                        if (category.HasFlag(CardCategory.Attachment) && !category.HasFlag(CardCategory.Character)
                            && areas.Contains(area ?? target))
                            bonus += tactics.Landing(area ?? target, template);
                    }
                    if (tactics.PlannedAmbush && card.Zone == CardZone.Hand)
                        bonus += tactics.AmbushFollowUp(Curve(), uid, area ?? target,
                            category.HasFlag(CardCategory.Character), establish: false);
                    var millEffect = effects?.FirstOrDefault(tactics.HasMill);
                    if (millEffect != null)
                    {
                        double mill = tactics.BestMillValue(millEffect);
                        if (mill < 0 && millEffect.Actions.All(a => a?.Verb == ActionVerb.MillTopToGraveyard)) return;
                        bonus += Math.Clamp(mill, -75, 75);
                    }
                    if (category.HasFlag(CardCategory.Character) && !core && area != null)
                        bonus += tactics.Landing(area, template) + tactics.EntryTactics(template, area)
                            + (defendPower && ownStep && template != null ? tactics.DefenseSwing(area, template.Power +
                                (snap.FirstPlayerId == seat ? template.FirstStrikePower : 0), template.Power +
                                (snap.FirstPlayerId != seat ? template.FirstStrikePower : 0)) : 0)
                            + tactics.SpiritPlacement(area, template, ownStep ? Spendable() - printedCost : -1, uid,
                                context?.PlayCost ?? costOf)
                            + tactics.PlacementPrivilege(area, template, printedCost, Reserve())
                            + (context?.Archetype == "purple-matriarch" ? tactics.MotherPairValue(card,
                                ownStep ? Spendable() - printedCost : -1, context?.PlayCost ?? costOf) : 0)
                            + (advanced?.CharacterPlay(template, area, printedCost) ?? 0);
                    if (context?.Archetype == "red-monastery" && area != null)
                    {
                        if (BotTactics.IsCard(card, "BQ047")) bonus += tactics.RuinPlacement(area);
                        if (BotTactics.IsCard(card, "JZ033") && template != null)
                            bonus += tactics.DestroyedAreaDamage(area, template);
                    }
                    if (context?.Archetype == "shoggoth-locking" && score + adjustment < 210)
                        bonus -= tactics.RunawayCommitment(template, uid, Spendable() - printedCost, context?.PlayCost ?? costOf);
                    if (!sorcery)
                        bonus += tactics.DrawLockDeployment(template, uid, printedCost, context?.PlayCost ?? costOf) - tactics.RefillInvestmentPenalty(template);
                    bonus -= tactics.BlockedDrawInvestment(template);
                    if (ownStep && stackEmpty && BotTactics.IsCard(card, "CQ024"))
                        bonus += tactics.CarmenPlay(Spendable(), printedCost);
                    if (target != null)
                    {
                        bonus += tactics.BlueAttachment(card, target);
                        if (category.HasFlag(CardCategory.Attachment))
                            bonus += tactics.SpiritPlacement(Visible(target)?.ZoneDetailId ??
                                areas.FirstOrDefault(a => a == target), template, ownStep ? Spendable() - printedCost : -1,
                                uid, context?.PlayCost ?? costOf);
                    }
                    if (category.HasFlag(CardCategory.Attachment) && area != null && target == null)
                        bonus -= tactics.DistrictAttachmentTenure(area);
                    if (fund && targetPrice > 0 && targetPrice <= Spendable() + 1)
                        fundedScore = Math.Max(fundedScore, score + adjustment + bonus);
                    if (targetPrice > mana) return;
                    double reserved = ownStep && stackEmpty && !shield && !counter && !coreRenown.HasValue
                        ? ReservePenalty(targetPrice, uid) : 0;
                    if (majorDenial && ownStep && stackEmpty && target != null && BotTactics.IsCard(card, "XG003") &&
                        tactics.CurseClosesMajorWindow(Visible(target)))
                    {
                        // Only waive the erase component for this target. Keep all other reserves.
                        if (major.Cost > 0 && targetPrice > temporary && mana - targetPrice < major.Cost &&
                            reserved >= majorPenalty)
                            reserved -= majorPenalty;
                        bonus += 24;
                    }
                    bonus -= reserved;
                    if (ownStep && stackEmpty && targetPrice > 0 && targetPrice <= Spendable() && score + adjustment + bonus >= 30)
                        hasPaidAction = true;
                    if (card.Zone == CardZone.AssetZone && !card.IsTapped)
                    {
                        if (view?.AssetPlayBlockReasons?.ContainsKey(uid) != true)
                            OfferReserved(PlayerIntent.Kind.TapForMana, "asset-play:" + uid,
                                score + adjustment + bonus, reserved, uid, PlayerIntent.AssetPlayPreparation);
                        return;
                    }
                    string[] args = target != null ? new[] { uid, area, target }
                        : area != null ? new[] { uid, area } : new[] { uid };
                    double value = score + adjustment + bonus;
                    if (coreRenown.HasValue)
                        OfferPlan(new PlannedAction { Kind = PlayerIntent.Kind.PlayCard, Key = variantKey,
                            Args = args, CoreRenown = coreRenown }, value);
                    else
                        OfferTargeted(PlayerIntent.Kind.PlayCard, variantKey, value, target, cast, targetPrice, args, reserved);
                }

                if (mixedThrone && BotTactics.IsCard(card, "JZ054"))
                {
                    int answer = tactics.MixedRitual();
                    if (answer > 0) Candidate(answer, null);
                    return;
                }
                if (modern && BotTactics.IsCard(card,"JZ054"))
                {
                    int answer=tactics.RitualValue();
                    if (tactics.SelfRitual()) Candidate(175,null);
                    else if (answer>0) Candidate(55+answer,null);
                    return;
                }
                if (modern && BotTactics.IsCard(card,"JC049") && tactics.LibraryBudget()>=2 &&
                    tactics.KeeperVictim()!=null)
                {
                    Candidate(185,null);
                    return;
                }
                if ((renown & BotPlanOptions.Answer) != 0 && BotTactics.IsCard(card, "JZ054"))
                {
                    int answer = tactics.RitualValue();
                    if (resource) answer = tactics.ResourceRitual(answer, hand);
                    if (answer > 0) Candidate(answer, null);
                    return;
                }
                if (BotTactics.IsCard(card, "XQ002") || template?.UID?.StartsWith("XQ002_", StringComparison.Ordinal) == true)
                {
                    if (ownStep && stackEmpty && tactics.WheelDecision(printedCost).Score is > 0 and var wheel)
                        Candidate(wheel - score, null);
                    return;
                }
                if (BotTactics.IsCard(card, "XQ050") && template != null)
                {
                    if (ownStep && stackEmpty && tactics.StormPlay(template, printedCost) is > 0 and var storm)
                        Candidate(storm - score, null);
                    return;
                }
                if (cast?.Actions?.Any(a => a?.Verb == ActionVerb.Flicker) == true)
                {
                    if (ownStep && stackEmpty && BotTactics.IsCard(card, "JZ005") &&
                        tactics.HoldSilverFlicker(uid, Spendable(), context?.PlayCost ?? costOf)) return;
                    if (playTargets.TryGetValue(uid, out var blinkTargets))
                        foreach (string target in blinkTargets)
                        {
                            if (competitive && tactics.PendingFriendlyGate(target)) continue;
                            double flicker = mages ? tactics.MageFlicker(target, printedCost, context.PlayCost ?? costOf)
                                : tactics.Flicker(target, printedCost, ownStep);
                            if (!mages && ownStep && stackEmpty && !tactics.ProtectLead && !tactics.FullSpellHand)
                                flicker = Math.Max(flicker, tactics.PaidProtectionCycle(template, uid, target,
                                    printedCost, Spendable(), context?.PlayCost ?? costOf, flicker: true));
                            if (flicker > 0) Candidate(flicker - score, null, target);
                        }
                    return;
                }
                if (BotTactics.IsCard(card, "XQ049"))
                {
                    if (playTargets.TryGetValue(uid, out var graves))
                        foreach (string target in graves)
                        {
                            double funeral = tactics.Funeral(target, printedCost, ownStep && stackEmpty);
                            if (funeral > 0) Candidate(funeral - score, null, target);
                        }
                    return;
                }

                if (BotTactics.IsCard(card, "XG033"))
                {
                    double utility = ownStep && stackEmpty ? tactics.Torment(uid, printedCost) : 0;
                    if (utility > 0) Candidate(utility - score, null);
                    return;
                }

                if (doom && context?.Archetype == "red-monastery")
                {
                    double utility = ownStep && stackEmpty ? tactics.DoomSwitchValue(printedCost, Spendable()) : 0;
                    if (utility > 0) Candidate(utility - score, null);
                    return;
                }
                if (context?.Archetype == "yellow-purple-baku" && BotTactics.IsCard(card, "BQ011") &&
                    tactics.LibraryBudget() < (tactics.AlreadySecret ? 3 : 1)) return;

                if (context?.Archetype == "shoggoth-locking")
                {
                    if (BotTactics.IsCard(card, "BQ064"))
                    {
                        double utility = tactics.SamplePlay(uid, Spendable() - printedCost, context?.PlayCost ?? costOf);
                        if (utility > 0) Candidate(utility - score, null);
                        return;
                    }
                    if (BotTactics.IsCard(card, "BQ049") || BotTactics.IsCard(card, "BQ109"))
                    {
                        var mode = BotTactics.IsCard(card, "BQ049") ? (Func<int, double>)tactics.ShoggothCommandMode : tactics.BasicCommandMode;
                        double value = Enumerable.Range(0, 3).Select(mode).Max();
                        if (value > 12 && (ownStep && stackEmpty || value >= 50)) Candidate(20 + value - score, null);
                        return;
                    }
                }

                if (BotTactics.IsCard(card, "JC050"))
                {
                    foreach (var area in areas)
                    {
                        double swing = tactics.DistrictSweep(area) - printedCost * 2;
                        if (swing > 3) Candidate(29 + swing * 2 - score, area);
                    }
                    return;
                }

                if (BotTactics.IsCard(card, "BQ108"))
                {
                    double utility = tactics.Wildfire(printedCost);
                    if (utility > 0) Candidate(utility - score, null);
                    return;
                }

                if (BotTactics.IsCard(card, "CQ028"))
                {
                    double bestMode = Enumerable.Range(0, 4).Max(index => tactics.GateMode(index));
                    if (bestMode >= 12) Candidate(22 + bestMode * 2 - printedCost * 3 - score, null);
                    return;
                }

                if (shape?.RequiresAreaAndCard == true)
                {
                    if (playTargets.TryGetValue(uid, out var dualTargets))
                        foreach (var area in areas)
                            foreach (var target in dualTargets.Where(target => !areas.Contains(target) && FitsSide(target, side, false)))
                            {
                                if (!BotTactics.IsCard(card, "BH024"))
                                    Candidate(3 + TargetPriority(target, side), area, target);
                                else if (tactics.HugoSpell(uid, area, target, printedCost) is > 0 and var value)
                                    Candidate(value - score, area, target);
                            }
                    return;
                }

                if (shield || counter)
                {
                    if (playTargets.TryGetValue(uid, out var responses))
                        foreach (string target in responses)
                        {
                            bool matuta = shield && angel && tactics.IsOwnMatuta(target);
                            int shieldCost = targetPrices?.TryGetValue(target, out int exactShieldCost) == true
                                ? exactShieldCost : printedCost;
                            if (matuta && (!tactics.HasShieldInLibrary(context.SubmittedShields, context.RemainingShields) ||
                                tactics.ShieldWouldBlockAngel(card, shieldCost, hand, context, mana))) continue;
                            bool lethalMatuta = matuta && tactics.ShieldSavesMatuta(target);
                            bool saveMatuta = lethalMatuta || shield && angelShield &&
                                tactics.RenewableShield(target, context.SubmittedShields, hand, printedCost);
                            if (preparingAngel && shield && !saveMatuta && !tactics.ProtectBeforeAngel(target, hand.Count)) continue;
                            if (majorMemory && counter && tactics.SaveLastErase(target, uid,
                                (context.PlanOptions & BotPlanOptions.MajorAlternative) != 0, context.PlayCost ?? costOf)) continue;
                            double utility = shield ? tactics.Shield(target)
                                : tactics.Counter(target, uid, template, printedCost, hand, context?.TemplateOf, context?.PlayCost);
                            // A battle-only shield can wait for movement and reveals. Never
                            // delay a response already needed on the stack or an action-only card.
                            if (shield && actionStep && stackEmpty && !actionOnly && utility > 0 &&
                                !saveMatuta && !tactics.ImminentHandLoss(uid)) continue;
                            if (lethalMatuta) utility = Math.Max(utility, 240);
                            else if (saveMatuta && utility > 0) utility += 34;
                            if (shield && context?.Archetype != "yellow-white-spells" && ownStep && stackEmpty && !tactics.ProtectLead && !tactics.FullSpellHand)
                                utility = Math.Max(utility, tactics.PaidProtectionCycle(template, uid, target,
                                    printedCost, Spendable(), context?.PlayCost ?? costOf));
                            if (utility > 0)
                                Candidate(utility - score, null, target);
                        }
                    return;
                }

                if (shape?.ServerDriven != true && shape?.AreaOnly != true && !isTask &&
                    playTargets.TryGetValue(uid, out var targets) && targets.Count > 0)
                {
                    bool allUnknown = targets.All(target => Control(target) <= 0);
                    foreach (var target in targets)
                    {
                        if (BotTactics.IsCard(card, "JC005") && tactics.CurrentStorage?.Uid == target)
                        {
                            if (!ownStep || !stackEmpty || tactics.ReserveDispel(card)) continue;
                            int price = targetPrices?.TryGetValue(target, out int quoted) == true ? quoted : printedCost;
                            int recovery = tactics.StorageScore(target, BotTactics.StorageRoute.Dispel, mana - price, shieldFloor);
                            if (recovery > 0) Candidate(recovery - score, null, target);
                            continue;
                        }
                        if (mixedThrone && tactics.MixedRemoval(card, Visible(target), printedCost) is int valueForTarget)
                        {
                            if (valueForTarget > 0) Candidate(valueForTarget, null, target);
                            continue;
                        }
                        if ((renown & BotPlanOptions.Answer) != 0 && (context.PlanOptions & BotPlanOptions.HostSafety) != 0
                            && BotTactics.IsCard(card, "JC089"))
                        {
                            // A surviving host would gain blades and renown. Spend this card on removal.
                            var host = Visible(target);
                            if (host is { IsHidden: false, IsCovert: false, CurrentDefense: > 0 } &&
                                host.ControllerId == 3 - seat && host.CurrentDefense - host.Damage == 1)
                                Candidate(tactics.RenownAnswer(host, sacrifice: false) +
                                    (saveAnswers ? tactics.AnswerPriority(card, host, hand) : 0), null, target);
                            continue;
                        }
                        if (context?.Archetype == "yellow-white-spells" && Control(target) == seat &&
                            (BotTactics.IsCard(card, "JC006") || BotTactics.IsCard(card, "XQ003")) &&
                            BotTactics.IsCard(Visible(target), "XG001"))
                        {
                            int save = tactics.SaveSilver(card, target, mana, context.PlayCost ?? costOf);
                            if (save > 0) Candidate(save - score, null, target);
                            continue;
                        }
                        if (!FitsSide(target, side, allUnknown)) continue;
                        if ((tactics.PlanOptions & BotPlanOptions.HostSafety) != 0 && category.HasFlag(CardCategory.Attachment)
                            && tactics.HarmfulHost(template, target)) continue;
                        if (context?.Archetype == "green-black-renown" && BotTactics.IsCard(card, "BQ020"))
                        {
                            double move = tactics.NightPatrol(target);
                            if (move > 0) Candidate(move - score, null, target);
                            continue;
                        }
                        if (resource && (BotTactics.IsCard(card, "JC091") || BotTactics.IsCard(card, "JZ055")))
                        {
                            int removal = tactics.TimedRemoval(Visible(target), BotTactics.IsCard(card, "JZ055"));
                            if (saveAnswers && removal > 0) removal += tactics.AnswerPriority(card, Visible(target), hand);
                            if (removal > 0) Candidate(removal, null, target);
                            continue;
                        }
                        if ((renown & BotPlanOptions.Answer) != 0 && BotTactics.IsCard(card, "JZ055"))
                        {
                            int answer = tactics.RenownAnswer(Visible(target), sacrifice: false);
                            if (answer > 0) Candidate(answer, null, target);
                            continue;
                        }
                        bool threatened = Threatened(target);
                        double response = quick && (threatened || snap.Stack?.Any(entry =>
                            EnemyEntry(entry) && entry.SourceUid == target) == true) ? 20 : 0;
                        if ((!ownStep || !stackEmpty) && side == TargetSide.Own && !threatened &&
                            (!quick || tactics.QuickBattleIntervention(target, cast, printedCost, uid) <= 0)) response -= 65;
                        Candidate(6 + response + TargetPriority(target, side), null, target);
                    }
                    if (shape?.AllowsArea != true) return;
                }

                var landingCategory = template?.CategoryFlag ?? (CardCategory)(categoryOf?.Invoke(uid) ?? 0);
                bool defaultAreaLanding = (landingCategory & CardCategory.Character) != 0
                    || (shape == null && (landingCategory & CardCategory.Attachment) != 0);
                if (!isTask && shape?.ServerDriven != true &&
                    (core || shape?.AreaOnly == true || shape?.AllowsArea == true || defaultAreaLanding))
                {
                    foreach (var area in OrderAreasForLanding(snap, seat, uid, areas, powerOf, side == TargetSide.Enemy))
                        if (area != uid) Candidate(3, area);
                    if (projectedPlay?.OptionalArea == true) Candidate(0, null);
                    return;
                }

                if (shape?.RequiresTarget == true && shape?.ServerDriven != true) return;
                // 无目标的快速牌保留到自己的行动窗口，除非卡组策略给出了更好的出牌理由。
                bool refill = (tactics.PlanOptions & BotPlanOptions.Recycle) != 0 &&
                    template?.ExtraCost?.Kind == ExtraCostKind.SacrificeCharacter && template.CanPlayAsResponse() &&
                    effects?.Any(e => BotTactics.CardActions(e).Any(a => a?.Verb == ActionVerb.DrawFromBottom)) == true;
                if (refill && (tactics.LibraryBudget() < 2 || ownStep && stackEmpty && hand.Count >= 3 &&
                    (tactics.PlanOptions & BotPlanOptions.Patient) != 0)) return;
                bool salvage = refill && (!ownStep || !stackEmpty) && tactics.DeferredRefill(printedCost);
                if (refill && (tactics.PlanOptions & BotPlanOptions.ProtectInvestigator) != 0 &&
                    BotTactics.IsCard(card, "JC049") && !salvage &&
                    (!ownStep || !stackEmpty || tactics.WhisperSpare() == null)) return;
                Candidate(salvage ? -20 : !ownStep || !stackEmpty ? -65 : 0, null);
            }

            foreach (var card in hand) OfferPlay(card, 60);
            if (view != null)
            {
                void FromZone(List<string> uids, double score, bool core = false)
                {
                    if (uids == null) return;
                    foreach (var uid in uids)
                        if (uid != null && Visible(uid) is { } card) OfferPlay(card, score, core);
                }

                FromZone(view.CorePlayUids, 90, core: true);
                FromZone(view.GraveyardPlayUids, 70);
                FromZone(view.SealedPlayUids, 67);
                FromZone(view.AssetPlayUids, 48);

                foreach (var ab in CollectAbilities(snap))
                {
                    // 同一面同一实例的旧转变会因版本锁失效。不要为同一转变重复付费。
                    if (ab.EffectId is "WM048_2_QuickTransform" or "ZHWM048_2_QuickTransform" &&
                        snap.Stack?.Any(e => e?.ControllerId == seat && !e.FaceDown && !e.PlayFaceDown &&
                            e.SourceUid == ab.Uid && e.EffectId == ab.EffectId) == true) continue;
                    if (context?.CalibrationRules == true && ab.EffectId == "MSLC04_2_TapMonkThenMark") continue;
                    string key = "act:" + ab.Uid + ":" + ab.EffectId + (ab.Target != null ? "@" + ab.Target : "");
                    if (Excluded(key)) continue;
                    var ability = context?.AbilityOf?.Invoke(ab.Uid, ab.EffectId);
                    opportunities?.Ability(ab, key, ability);
                    if (context?.Archetype == "yellow-white-spells" && ab.EffectId is
                        "MSJC001_1_DrawIfFirstPlayer" or "MSJC001_2_SearchUniqueCard" or "XG022_5_TapFindShield" &&
                        (tactics.LibraryBudget() <= tactics.SilverDraws ||
                         (tactics.FullSpellHand || tactics.ProtectLead && hand.Count >= 4) &&
                            ab.EffectId != "XG022_5_TapFindShield")) continue;
                    bool meditation = ab.EffectId == BotTactics.MeditationAbility;
                    if (!(anglicanScore && meditation) && tactics.BlockedDrawOnly(ability)) continue;
                    if (meditation && !anglicanScore && tactics.HoldMeditation(ab.Uid, Spendable(), context?.PlayCost ?? costOf)) continue;
                    if (ab.EffectId == "MSLC04_2_TapMonkThenMark")
                    {
                        if (abilityIsSafe?.Invoke(ab.Uid, ab.EffectId) == false) continue;
                        // 发动前只估算收益，实际选僧侣由结算请求驱动。
                        double mark = tactics.BestAnglicanMonk();
                        if (mark > 0) monkActions.Add((ab.Uid, ab.EffectId, mark));
                        continue;
                    }
                    var side = context?.AbilitySide?.Invoke(ab.Uid, ab.EffectId) ?? TargetSide.Any;
                    if (curveEnabled && ab.EffectId == "JZ040_1_PlaceTimeMarkerThenMaybeDestroyArea") side = TargetSide.Any;
                    int preserve = 0;
                    if (context?.Archetype == "yellow-white-spells" && ab.EffectId == "BQ005_3_QuickTapAnyPermanent" &&
                        ab.Target != null && Control(ab.Target) == seat)
                    {
                        preserve = tactics.SaveSilver(Visible(ab.Uid), ab.Target, mana, context.PlayCost ?? costOf);
                        if (preserve == 0) continue;
                        side = TargetSide.Any;
                    }
                    if (ab.Target != null && !FitsSide(ab.Target, side, allUnknown: Control(ab.Target) <= 0)) continue;
                    var quote = view.ActivationAbilities.Find(row => row.SourceUid == ab.Uid && row.EffectId == ab.EffectId);
                    if (ab.EffectId == "MSJC010_3_UnsealCharacterToArea" && context?.Archetype == "yellow-purple-baku")
                    {
                        int price = quote?.ManaPayment ?? ability?.Cost ?? 4;
                        if (!ownStep || !stackEmpty || mana < price ||
                            context.CanPayScoredAbilityCost?.Invoke(ab.Uid, ab.EffectId) != true) continue;
                        foreach (var area in quote?.LegalAreaUids ?? new())
                        {
                            var plan = tactics.BakuUnsealPlan(quote, area);
                            if (plan.Value <= 0) continue;
                            OfferPlan(new PlannedAction
                            {
                                Kind = PlayerIntent.Kind.ActivateAbility,
                                Args = new[] { ab.Uid, ab.EffectId },
                                Key = key + "@" + area,
                                ActivationArea = area,
                                ActivationPayload = plan.Payload,
                                ActivationMaterials = new Dictionary<ActivationCostSlot, ActivationPaymentSnap[]>
                                {
                                    [ActivationCostSlot.Cards] = plan.Payments,
                                },
                            }, 42 + plan.Value);
                        }
                        continue;
                    }
                    if ((renown & BotPlanOptions.Boxer) != 0 && ab.EffectId == "BH007_3_QuickGainBlackBlade" &&
                        !tactics.BoxerPayment(ab.Uid)) continue;
                    if (revival && (ab.EffectId == "MSJC009_1_DrawIfFirstPlayer" && tactics.StopOptionalDraw ||
                        BotTactics.IsCard(Visible(ab.Uid), "BQ074") && tactics.LibraryBudget() <= 4)) continue;
                    double bonus = policy.AbilityBonus(ab.Uid, ab.EffectId, ab.Target);
                    if (mages && ab.EffectId == BotTactics.GuardTap)
                    {
                        int tap = tactics.GuardValue(ab.Uid, ab.Target);
                        if (tap <= 0) continue;
                        bonus = tap;
                    }
                    if (throne && ab.EffectId is BotTactics.Funds or BotTactics.Crest)
                    {
                        if (tactics.FundThroneReveal(ab.EffectId)) bonus = 145;
                        else if (tactics.FundThronePlay(ab.EffectId, hand, context.PlayCost ?? costOf)) bonus = 50;
                        else continue;
                    }
                    if (throne && ab.EffectId == "JC039_2_LatentAlly" && !Threatened(ab.Target)) continue;
                    if (throne && ab.EffectId == "JC028_A_ReturnAsBloodAttachment")
                    {
                        bonus = tactics.LaterBattleTransfer(ab.Uid, ab.Target, 1);
                        if (bonus <= 0) bonus = tactics.BloodServantReturn(ab.Uid, ab.Target, false);
                        if (bonus <= 0) continue;
                    }
                    if (resource && ab.EffectId == BotTactics.ManagerMana)
                    {
                        if (!canFund || fundedScore < 35) continue;
                        bonus = fundedScore - 42 + 8;
                    }
                    if (anglicanScore && meditation)
                    {
                        bonus = tactics.MeditationValue(ab.Uid, hand.Count, anglicanOrder);
                        if (bonus <= BotArchetypePolicy.Hold) continue;
                    }
                    if (ab.EffectId == "JC028_A_ReturnAsBloodAttachment" && context?.Archetype == "blue-dragon-feast")
                    {
                        bonus = tactics.BloodServantReturn(ab.Uid, ab.Target, ownStep && stackEmpty);
                        if (bonus <= 0) continue;
                    }
                    if (ab.EffectId == "BH032_4_SacrificeTopDeckSearch")
                    {
                        if (abilityIsSafe?.Invoke(ab.Uid, ab.EffectId) != false ||
                            context?.CanPayScoredAbilityCost?.Invoke(ab.Uid, ab.EffectId) == true)
                            turnPlanner?.ConsiderGenesisFinish(new PlannedAction
                            {
                                Kind = PlayerIntent.Kind.ActivateAbility,
                                Key = key,
                                Args = new[] { ab.Uid, ab.EffectId },
                            }, !Excluded("advance:" + ab.Uid));
                        int finish = tactics.GenesisFinish(ab.Uid, Spendable());
                        if (finish == 0) continue;
                        bonus += finish;
                    }
                    if (ab.EffectId == "WM077_3_TapAdvanceTargetPlan")
                        bonus += tactics.GenesisSupport(ab.Target, 2);
                    if (ab.EffectId == "WM080_2_QuickSealLocalDomainCharacter")
                    {
                        double sealing = tactics.SealingRemoval(ab.Uid, Visible(ab.Target));
                        if (sealing <= 0) continue;
                        bonus += sealing;
                    }
                    if (ab.EffectId == "XQ022_2_TapOrUntapSelfBothSides")
                    {
                        bonus = !stackEmpty ? 0
                            : ownStep ? tactics.OpenSorceryWindow(ab.Uid, 2, Spendable(), context?.PlayCost ?? costOf)
                            : actionStep ? tactics.CloseSorceryWindow(ab.Uid, 2, Spendable(), context?.PlayCost ?? costOf) : 0;
                        if (bonus == 0) continue;
                    }
                    if (context?.Archetype == "yellow-white-spells" && ab.EffectId == "WM055_3_SacrificeIfSecret")
                    {
                        if (!ownStep || !stackEmpty) continue;
                        int recovery = tactics.StorageScore(ab.Uid, BotTactics.StorageRoute.Activate, mana, shieldFloor);
                        if (recovery == 0) continue;
                        bonus = recovery - 42; // OfferTargeted adds the standard activation score.
                    }
                    if (context?.Archetype == "blue-dragon-feast" && ab.EffectId == "BQ036_2_ActionSacrificeAttachedForDuel")
                    {
                        bonus = tactics.PhoenixDuel();
                        if (bonus == 0) continue;
                    }
                    if (context?.Archetype == "blue-dragon-feast" && ab.EffectId == "BH018_5_QuickDiscardBloodLatent")
                    {
                        bonus = tactics.BlueConcealResponse(ab.Uid);
                        if (bonus <= 0) continue;
                    }
                    if ((throne || context?.Archetype == "blue-dragon-feast") &&
                        ab.EffectId is "XG010_1_SearchBlood" or "BQ027_3_QuickSacrificeDrinkBlood")
                    {
                        var blood = tactics.BloodAbility(ab.Uid, ab.Target, ab.EffectId == "XG010_1_SearchBlood");
                        if (blood <= BotArchetypePolicy.Hold) continue;
                        bonus = blood;
                    }
                    if (context?.Archetype == "black-purple-criminals" && ab.EffectId.StartsWith("WM063_", StringComparison.Ordinal))
                    {
                        bonus = ownStep && stackEmpty ? tactics.CriminalMarket(ab.EffectId, ab.Target, Spendable()) : 0;
                        if (bonus < 35) continue;
                    }
                    if (context?.Archetype == "red-monastery" && ab.EffectId is
                        "JC042_1_CostReduce2" or "TK008_1_SacrificeThreeDestroyArea")
                    {
                        bonus = ab.EffectId == "JC042_1_CostReduce2" && ownStep && stackEmpty
                            ? tactics.CultistDiscountSequence(ab.Uid, context?.PlayCost ?? costOf)
                            : ab.EffectId == "TK008_1_SacrificeThreeDestroyArea" ? tactics.CultistRuinAbility() : 0;
                        if (bonus <= 0) continue;
                    }
                    if (ab.EffectId is "MSJZ03_1_TimeMarker" or "MSJZ03_2_PendulumPriest")
                    {
                        bonus = ab.EffectId == "MSJZ03_1_TimeMarker"
                            ? tactics.TimeMarkerValue(ab.Target)
                            : ab.Target == null ? areas.Select(tactics.PriestPlacement).DefaultIfEmpty(0).Max() : tactics.PriestPlacement(ab.Target);
                        if (bonus <= 0) continue;
                    }
                    if (ab.EffectId == "BH023_3_PayFourTimeChooseUpToTwo")
                    {
                        bonus = tactics.HugoActivation(ab.Uid);
                        if (bonus <= 0) continue;
                    }
                    if (ab.EffectId == "XG022_5_TapFindShield")
                    {
                        bool emergency = angel && tactics.ShieldSavesMatuta(ab.Uid);
                        if (emergency && hand.Any(card => BotTactics.IsCard(card, "JC078"))) continue;
                        bonus = tactics.SearchShield(ab.Uid, preparingAngel || seekShield,
                            angel ? context.SubmittedShields : null, emergency, angel ? context.RemainingShields : null);
                        if (bonus <= 0) continue;
                        if (seekShield) bonus += 210;
                    }
                    if (context?.Archetype == "purple-matriarch" && ab.EffectId.StartsWith("MSWM04_", StringComparison.Ordinal))
                    {
                        bonus = ownStep && stackEmpty ? tactics.MotherCouncil(ab.Uid, ab.EffectId) : 0;
                        if (bonus <= 0) continue;
                    }
                    if (context?.Archetype == "purple-matriarch" && ab.EffectId == "WM067_3_QuickSealOntoIconCharacter")
                    {
                        bonus = tactics.MutantSeal(ab.Uid, ab.Target);
                        if (bonus <= 0) continue;
                    }
                    if (context?.Archetype == "shoggoth-locking" && ab.EffectId == "MSBQ02_4_NextCommandDiscount")
                    {
                        bonus = ownStep && stackEmpty ? tactics.CommandDiscount(Spendable(), context?.PlayCost ?? costOf) : 0;
                        if (bonus <= 0) continue;
                    }
                    if (context?.Archetype == "shoggoth-locking" && ab.EffectId == "BQ045_2_TapTentacleDestroyLockedAndRenown")
                    {
                        bonus = tactics.LockedExecution(ab.Target);
                        if (bonus <= 0) continue;
                    }
                    if (context?.Archetype == "yellow-purple-baku" && ab.EffectId is
                        "BQ005_3_QuickTapAnyPermanent" or "BQ096_2_ActionTapSealTwoGraveDeal1" or "BQ070_3_QuickShuffleSpiritAnchorAndFlicker")
                    {
                        bonus = ab.EffectId switch
                        {
                            "BQ005_3_QuickTapAnyPermanent" => tactics.BakuTapTarget(ab.Target),
                            "BQ096_2_ActionTapSealTwoGraveDeal1" => tactics.BakuNymph(ab.Uid, ab.Target),
                            _ => tactics.BakuFlickerSequence(ab.Uid),
                        };
                        if (bonus <= 0) continue;
                    }
                    if (context?.Archetype == "grey-white-exposure")
                    {
                        double? exposure = ab.EffectId switch
                        {
                            "WM040_4_FastActionExposedThenClearTrauma" => tactics.CommitteeHeal(ab.Uid),
                            "WM077_2_RemoveMarkerSearchToDeckTop" => ownStep && stackEmpty ? tactics.BrainSearch() : 0,
                            "XQ023_1_BounceFriendlyAssetThenBecomeAsset" => tactics.ClerkSwap(ab.Uid, ab.Target, Spendable()),
                            "BQ059_4_RecruitByPrintedCost" => tactics.ClusterRecruit(ab.Uid, Spendable()).Value,
                            _ => null,
                        };
                        if (exposure is <= 0) continue;
                        bonus = exposure ?? bonus;
                    }
                    if (revival && ab.EffectId == BotTactics.Fleet)
                    {
                        if (!tactics.TapToKeepDistrict(ab.Uid)) continue;
                        bonus = 175;
                    }
                    if (radioLoop && tactics.RadioActivation(ab.Uid, ab.EffectId, mana, ownStep, context.ActivationSlots) is double radioBonus)
                    {
                        if (radioBonus <= 0 || ab.EffectId == BotTactics.RadioCurb && tactics.SaveCycleMana(mana, RadioReserve())) continue;
                        bonus = radioBonus;
                    }
                    if (context?.Archetype == "rumor-radio" && ab.EffectId is "WM004_2_QuickFlickerSelf" or "WM004_3_QuickDiscardReturnSelf")
                    {
                        bonus = tactics.RadioAnchorAbility(ab.Uid, ab.EffectId, mana);
                        if (bonus <= 0) continue;
                    }
                    if (curveEnabled && !stackLocked && bonus > BotArchetypePolicy.Hold &&
                        (turnPlanner != null || ab.EffectId == "JC096_1_SacrificeThenDraw" && (!stackEmpty || tactics.CanCashIn)))
                    {
                        if (ab.EffectId == "JC042_1_CostReduce2" && context.Archetype != "red-monastery")
                            bonus = Curve().Discount();
                        else if (tactics.PaidActionBonus(ab.Uid, ab.EffectId, ab.Target, mana) is double paid)
                            bonus = paid;
                    }
                    if (modern && !stackLocked && ab.EffectId=="JC042_1_CostReduce2" &&
                        tactics.RitualDiscount(hand,context.PlayCost ?? costOf)) bonus=185;
                    if (preserve > 0) bonus = preserve;
                    if (bonus <= BotArchetypePolicy.Hold) continue;
                    if (abilityIsSafe?.Invoke(ab.Uid, ab.EffectId) == false &&
                        (bonus < 35 || context?.CanPayScoredAbilityCost?.Invoke(ab.Uid, ab.EffectId) != true)) continue;
                    int cost = view.ActivationAbilities?.Find(quote => quote.SourceUid == ab.Uid &&
                        quote.EffectId == ab.EffectId)?.ManaPayment ?? context?.AbilityCost?.Invoke(ab.Uid, ab.EffectId) ?? 0;
                    double value = 42 + bonus + (ab.Target == null ? 0 : TargetPriority(ab.Target, side));
                    if (ownStep && stackEmpty && cost > 0 && cost <= Spendable() && value >= 30) hasPaidAction = true;
                    OfferTargeted(PlayerIntent.Kind.ActivateAbility, key, value, ab.Target, ability, cost,
                        ab.Target == null ? new[] { ab.Uid, ab.EffectId } : new[] { ab.Uid, ab.EffectId, ab.Target });
                }

                if (ownStep && stackEmpty && view.AdvancePlanUids != null)
                    foreach (var uid in view.AdvancePlanUids)
                    {
                        if (uid == null) continue;
                        if (mana > 0) opportunities?.Record(PlayerIntent.Kind.AdvancePlan, "advance:" + uid, uid);
                        if (Spendable() <= 0) continue;
                        int value = BotTactics.IsCard(Visible(uid), "BH032") ? tactics.GenesisAdvance(uid, Spendable()) : 23;
                        if (value > 0)
                        {
                            hasPaidAction |= value >= 30;
                            Offer(PlayerIntent.Kind.AdvancePlan, "advance:" + uid, value, uid);
                        }
                    }
                if (view.AreaAbilities != null)
                    foreach (var ability in view.AreaAbilities)
                        if (ability?.Activatable == true && ability.AreaUid != null)
                        {
                            if (opportunities != null && areas.Contains(ability.AreaUid))
                                opportunities.Record(PlayerIntent.Kind.ActivateAreaAbility, "area:" + ability.AreaUid,
                                    ability.AreaUid, ability.EffectId);
                            if (shieldFloor > 0 && tactics.AreaAbilityCost(ability.AreaUid, ability.EffectId) > mana - shieldFloor)
                                continue;
                            if (delayed != null && DelayedReserve() > 0 &&
                                tactics.AreaAbilityCost(ability.AreaUid, ability.EffectId) > mana - DelayedReserve()) continue;
                            Offer(PlayerIntent.Kind.ActivateAreaAbility, "area:" + ability.AreaUid, 20,
                                ability.AreaUid, ability.EffectId);
                        }
            }

            foreach (var card in cards.Values)
            {
                if (opportunities != null && card.ControllerId == seat && !card.IsTapped &&
                    (card.Zone == CardZone.AssetZone || card.Zone == CardZone.AttachedZone &&
                        context.CanTapForMana?.Invoke(card.Uid) == true))
                    opportunities.Record(PlayerIntent.Kind.TapForMana, "save-mana:" + card.Uid, card.Uid);
                if (card.ControllerId != seat || !card.IsCovert ||
                    !(context?.IsRevealSource?.Invoke(card.Uid) ?? SnapshotFilter.IsAreaCovert(card)) ||
                    ambush && view?.PayableRevealUids?.Contains(card.Uid) == false ||
                    delayed?.Uid == card.Uid && view?.PayableRevealUids?.Contains(card.Uid) != true ||
                    view?.PaidRevealBlockedUids?.Contains(card.Uid) == true) continue;
                var template = context?.TemplateOf?.Invoke(card.Uid);
                if ((context?.RevealCost?.Invoke(card.Uid) ?? costOf?.Invoke(card.Uid)) is not int cost || cost < 0 || cost > mana ||
                    template?.CannotBePlayedNormally == true || tactics.DoomBlocks(template) || tactics.RunawayBlocks(template)) continue;
                opportunities?.Record(PlayerIntent.Kind.RevealCovert, "reveal:" + card.Uid, card.Uid);
                if (WouldDuplicateUnique(card, template)) continue;
                if (tactics.WaitForAmbush(card) || tactics.WaitForEmployee(card, template) ||
                    !Threatened(card.Uid) && tactics.PreferConcealMatuta(card)) continue;
                if (resource && BotTactics.IsCard(card, "WM011") && !Threatened(card.Uid)) continue;
                if (!Threatened(card.Uid) && !tactics.RadioCanStart(card, mana, context?.RevealCost ?? costOf)) continue;
                if (context?.Archetype == "yellow-white-spells" && BotTactics.IsCard(card, "XG001")
                    && tactics.LibraryBudget() <= tactics.SilverDraws) continue;
                if (tactics.ProtectLead && !Threatened(card.Uid) &&
                    (BotTactics.IsCard(card, "XG001") || template?.Power <= 1 && template.Strength <= 0)) continue;
                bool shieldStart = stackEmpty && BotTactics.IsCard(card, "XG001") &&
                    tactics.ShieldStart(card.ZoneDetailId, mana - cost, context.PlayCost ?? costOf);
                bool peaceEnd = stackEmpty && !shieldStart && !Threatened(card.Uid) && tactics.PeaceSetup(card);
                if (peaceEnd && phase < TurnManager.TurnPhase.EndCleanup) continue;
                if (!peaceEnd && !shieldStart && (silverTrials & BotPlanOptions.SilverBudget) != 0 &&
                    stackEmpty && !Threatened(card.Uid) &&
                    tactics.WaitForSilverCover(card, mana - cost, context.PlayCost ?? costOf)) continue;
                double bonus = policy.RevealBonus(card, card.ZoneDetailId);
                if (radioLoop) bonus += tactics.RadioStartBonus(card, mana - cost);
                if (modern && BotTactics.IsCard(card,"JC119"))
                {
                    if (!tactics.KeeperReady(card)) continue;
                    bonus=235;
                }
                if (revival && BotTactics.IsCard(card, "BQ082"))
                {
                    if (tactics.DelayUntilCombat(Threatened(card.Uid), tactics.RevivalReady)) continue;
                    bonus = 180;
                }
                if (mages && tactics.SilencerReveal(card, Threatened(card.Uid)) is int silence)
                {
                    if (silence <= 0) continue;
                    bonus = silence;
                }
                else if (mages && tactics.MageWindow(card, Threatened(card.Uid)) is int window)
                {
                    if (window == 0) continue;
                    bonus = window;
                }
                else if (mages && tactics.MageWait(card)) continue;
                if (throne && BotTactics.Ambusher(card))
                {
                    if (view?.PayableRevealUids?.Contains(card.Uid) != true || !tactics.ThroneOpen(card)) continue;
                    bonus = 155;
                }
                if (shieldStart || peaceEnd) bonus = Math.Max(bonus, 95);
                if ((silverDevelopment & BotPlanOptions.SilverEntry) != 0 && ownStep && stackEmpty &&
                    !Threatened(card.Uid) && BotTactics.IsCard(card, "XG001"))
                {
                    int development = tactics.SilverDevelopment(card.ZoneDetailId, false, true,
                        mana - cost, context.PlayCost ?? costOf, silverDevelopment);
                    if (development >= 36) bonus = Math.Max(62, bonus) + development;
                }
                if (context?.Archetype == "yellow-purple-baku" && BotTactics.IsCard(card, "BQ001"))
                {
                    double reset = tactics.BakuResetRevealValue();
                    if (reset >= 30) bonus = Math.Max(bonus, reset);
                    else if (bonus > BotArchetypePolicy.Hold) bonus += reset;
                }
                if (context?.Archetype == "yellow-purple-baku" && BotTactics.IsCard(card, "BQ006"))
                {
                    double search = tactics.BakuSearchValue();
                    if (search <= 0 && !Threatened(card.Uid)) continue;
                    bonus += search * 0.4;
                }
                if (bonus <= BotArchetypePolicy.Hold) continue;
                double timing = tactics.PaidRevealTiming(card, template, ownStep, Threatened(card.Uid));
                if (delayed?.Uid == card.Uid && !Threatened(card.Uid) &&
                    DelayView().DelayedTiming(delayed, card, template) is double planned)
                {
                    if (planned <= BotArchetypePolicy.Hold) continue;
                    timing = planned;
                }
                if (ambush && tactics.AmbushTiming(card, template, Threatened(card.Uid)) is double plannedTiming)
                {
                    if (plannedTiming <= BotArchetypePolicy.Hold) continue;
                    timing = plannedTiming;
                }
                if (curveEnabled && !stackLocked && stackEmpty && cost > 0 && !Threatened(card.Uid) &&
                    (phase is TurnManager.TurnPhase.StartPrepare or TurnManager.TurnPhase.StartDraw ||
                        phase == TurnManager.TurnPhase.ActionFirst && !ownStep))
                    timing -= (curve ??= new BotCurvePlanner(snap, seat, hand, context, mana)).EarlySpend(cost);
                if (ownStep && stackEmpty && cost > 0 && cost <= Spendable() && timing + bonus - cost >= 30)
                    hasPaidAction = true;
                if ((defendPower || (defense & BotPlanOptions.DefendCover) != 0) &&
                    !card.IsTapped && !Threatened(card.Uid) && template != null)
                {
                    int delta = template.Power - (card.CovertPowerSuppressed ? 0 : 1);
                    int now = delta + (snap.FirstPlayerId == seat ? template.FirstStrikePower : 0);
                    int next = delta + (snap.FirstPlayerId != seat ? template.FirstStrikePower : 0);
                    timing += stackEmpty ? tactics.DefenseSwing(card.ZoneDetailId, now, next)
                        : tactics.DefenseReveal(card.ZoneDetailId, now, next);
                }
                if (tactics.ThronePlanning && !Threatened(card.Uid))
                    timing += tactics.RevealOutlook(card) - tactics.CovertPointCost(card) + tactics.RevealWindowValue(card, cost);
                double revealReserve = Threatened(card.Uid) ? 0 : ReservePenalty(cost, card.Uid, PlayerIntent.Kind.RevealCovert);
                OfferReserved(PlayerIntent.Kind.RevealCovert, "reveal:" + card.Uid, timing + bonus - cost
                    + (advanced?.CharacterPlay(template, card.ZoneDetailId, cost, revealingUid: card.Uid) ?? 0)
                    + tactics.PlacementPrivilege(card.ZoneDetailId, template, cost, Reserve(), replacingUid: card.Uid)
                    + tactics.DrawLockDeployment(template, card.Uid, cost, context?.PlayCost ?? costOf)
                    - tactics.BlockedDrawInvestment(template, revealing: true)
                    + tactics.SpiritPlacement(card.ZoneDetailId, template,
                        ownStep ? Spendable() - cost : -1, card.Uid, context?.PlayCost ?? costOf)
                    + (context?.Archetype == "purple-matriarch" ? tactics.MotherPairValue(card,
                        ownStep ? Spendable() - cost : -1, context?.PlayCost ?? costOf) : 0)
                    - revealReserve, revealReserve, card.Uid);
            }

            if (!stackEmpty)
                foreach (var asset in cards.Values)
                    if (asset.Zone == CardZone.AssetZone && asset.ControllerId == seat && !asset.IsTapped && tactics.ShouldSaveAssetMana(asset.Uid))
                        Offer(PlayerIntent.Kind.TapForMana, "save-mana:" + asset.Uid, 85, asset.Uid);

            if (ownStep && stackEmpty)
            {
                bool deploy = context?.CanDeploy != null && player?.DeployCovertBlocked != true
                    && player?.DeployCovertCount != 0 && canFundDeploy;
                int assets = snap.Zones?.Where(c => c?.Uid != null && !c.IsHidden &&
                    c.Zone == CardZone.AssetZone && c.ZoneOwnerId == seat).Select(c => c.Uid).Distinct().Count() ?? 0;
                foreach (var card in hand)
                {
                    string uid = card.Uid;
                    if (deploy && !preparingAngel && !(angel && BotTactics.IsCard(card, "JC081")) && context.CanDeploy(uid))
                        foreach (var area in OrderAreasForLanding(snap, seat, uid, areas, _ => 1))
                        {
                            int price = DeployCost(area);
                            if (price > mana) continue;
                            opportunities?.Record(PlayerIntent.Kind.DeployCovert, "deploy:" + uid + "@" + area, uid, area);
                            // A paid concealment followed immediately by a voluntary reveal
                            // loses mana without buying another response window.
                            if (price > 0 && directSilver?.Contains((uid, area)) == true &&
                                policy.WouldRevealSilverNow(mana - price, context.TemplateOf?.Invoke(uid)?.Cost ?? -1))
                                continue;
                            double bonus = policy.ConcealBonus(card, area);
                            if (mages) bonus += tactics.SilencerDeployment(card, area, mana - price) +
                                tactics.MageLane(card, area, mana - Math.Max(price,temporary));
                            if (revival) bonus += tactics.ExpertConceal(card, area, mana - price);
                            if (radioLoop && tactics.DuplicateStaging(card)) continue;
                            if (radioLoop && tactics.HoldRadioEye(card)) continue;
                            if (radioLoop && tactics.RadioKeep(card) > 0)
                                bonus += tactics.RadioCover(card, mana - Math.Max(price, temporary), area) - 90;
                            if (bonus <= BotArchetypePolicy.Hold || Excluded("deploy:" + uid + "@" + area)) continue;
                            if (throne) bonus += tactics.ThroneDeploy(card, area, mana - Math.Max(price, temporary));
                            if (tactics.ThronePlanning)
                            {
                                int lane = tactics.CovertLane(card, area);
                                if (tactics.StreetTrial && BotTactics.IsCard(card, "JC084") && lane <= BotArchetypePolicy.Hold) continue;
                                bonus += lane;
                            }
                            if (modern && tactics.HoldKeeperCargo(card)) continue;
                            if (modern && BotTactics.IsCard(card,"JC119"))
                            {
                                bonus=tactics.KeeperDeployment(area,mana-Math.Max(price,temporary));
                                if (bonus<=BotArchetypePolicy.Hold) continue;
                            }
                            bonus += tactics.GreenEmployeeSetup(card, area, Spendable(), context?.PlayCost ?? costOf);
                            if (resource && BotTactics.IsCard(card, "WM011"))
                                bonus += tactics.ManagerCovert(area, Spendable() - price, context.PlayCost ?? costOf);
                            bonus -= tactics.EarlyClaimPenalty(area, 1);
                            if ((tactics.PlanOptions & BotPlanOptions.ProtectStar) != 0 && !tactics.DecisiveStar(area))
                                bonus -= Curve()?.RouteLoss(uid, asset: false) ?? 0;
                            if ((tactics.PlanOptions & BotPlanOptions.Tempo) != 0)
                                bonus -= Curve()?.MidDeployLoss(uid, area) ?? 0;
                            bonus += tactics.RacePlacement(area, null, covert: true);
                            if (ambush)
                                bonus += tactics.ConcealOpportunity(card, context.TemplateOf(uid), area, price, Curve(), Spendable());
                            if (tactics.PlannedAmbush)
                                bonus += tactics.AmbushFollowUp(Curve(), uid, area, true, establish: false);
                            if (context?.Archetype == "yellow-white-spells")
                                bonus += tactics.SilverPlacement(card, area, 1, true) + tactics.QuietPower(area);
                            if ((silverDevelopment & BotPlanOptions.SilverLane) != 0 && BotTactics.IsCard(card, "XG001"))
                                bonus += tactics.SilverDevelopment(area, true, false, mana - price,
                                    context.PlayCost ?? costOf, silverDevelopment);
                            if (tactics.PreferConcealMatuta(card)) bonus += 48;
                            double deployReserve = ReservePenalty(price, uid, PlayerIntent.Kind.DeployCovert);
                            if (defendPower && ownStep) bonus += tactics.DefenseSwing(area, 1);
                            double value = 26 + bonus - (Curve()?.DeploymentLoss(uid) ?? 0) + tactics.Landing(area, null, covert: true)
                                + tactics.PlacementPrivilege(area, null, price, Reserve(), covert: true)
                                + (advanced?.CovertPlacement(area) ?? 0) - deployReserve;
                            hasPaidAction |= Spendable() > 0 && value >= 30;
                            OfferReserved(PlayerIntent.Kind.DeployCovert, "deploy:" + uid + "@" + area, value, deployReserve, uid, area);
                        }

                    if (player?.EstablishAssetCount == 0 || context?.CanEstablish?.Invoke(uid) == false) continue;
                    opportunities?.Record(PlayerIntent.Kind.EstablishAsset, "asset:" + uid, uid);
                    if (categoryOf?.Invoke(uid) == (int)CardCategory.QuestLand && !Excluded("play:" + uid)) continue;
                    // Keep the legal opportunity for diagnostics, but never offer a relic as a spell deck asset.
                    if (spellControl && BotTactics.IsCard(card, "XG006")) continue;
                    double assetBonus = policy.AssetBonus(card);
                    if (throne) assetBonus += mixedThrone ? tactics.MixedAsset(card, hand) : tactics.ThroneAsset(card, hand);
                    if (modern) assetBonus += tactics.ModernAsset(card,hand);
                    if (revival) assetBonus += tactics.RevivalAsset(card);
                    if (radioLoop) assetBonus += tactics.RadioAsset(card);
                    if (mages) assetBonus += tactics.MageAsset(card, hand);
                    if (spellControl)
                    {
                        if ((curseTrial & BotPlanOptions.SpellYellow) != 0)
                            assetBonus += tactics.ThirdYellowBonus(card, mana, shieldFloor);
                        if (tactics.SubmittedSpells != null && BotTactics.IsCard(card, "XQ002") &&
                            (tactics.SaveCycleWheel() || (context.PlanOptions & BotPlanOptions.SpellWheel) != 0 &&
                                tactics.KeepWheelInHand()))
                            assetBonus -= 135;
                        if (majorMemory && (context.PlanOptions & BotPlanOptions.MajorAsset) != 0 &&
                            tactics.KeepEraseAsset(card, context.CanEstablish)) assetBonus -= 72;
                        assetBonus -= tactics.SilverAssetPenalty(card, hand, assets, context.CanEstablish);
                        if (silverTrials != BotPlanOptions.None)
                            assetBonus -= tactics.SilverSetupAsset(card, hand, context.CanEstablish, silverTrials);
                        if (peacePlan && BotTactics.IsCard(card, "BQ073") && hand.Count(c => BotTactics.IsCard(c, "BQ073")) == 1 &&
                            hand.Any(c => c.Uid != uid && context.CanEstablish?.Invoke(c.Uid) == true &&
                                !BotTactics.IsCard(c, "XG001") && !BotTactics.IsCard(c, "XG006")))
                            assetBonus -= 85;
                        if (elderTrial && BotTactics.IsCard(card, "LC011") && tactics.BladePressure())
                            assetBonus -= 112;
                        if (peaceTrial && BotTactics.IsCard(card, "BQ073") && tactics.BladePressure())
                            assetBonus -= 86;
                    }
                    if (uid == major.Uid || uid == cover.Shield || uid == cover.Blink || answerTiming && tactics.ReserveDispel(card)) assetBonus -= 115;
                    if (tactics.ProtectLead && hand.Count <= 4 && assets >= 6) assetBonus -= 65;
                    if (context?.Archetype == "yellow-white-spells" && BotTactics.IsCard(card, "XQ002")
                        && hand.Count(c => BotTactics.IsCard(c, "XQ002")) == 1 && tactics.LibraryBudget() < 10)
                        assetBonus -= 140;
                    if (assetBonus <= BotArchetypePolicy.Hold) continue;
                    if (revival && assets < 5) assetBonus += reviveReserve > 0 ? 180 : 47;
                    if (resource) assetBonus += tactics.ResourceAsset(card, hand);
                    if (saveAnswers) assetBonus -= tactics.AnswerCommitment(card, hand);
                    if (readyRoles?.Contains(uid) == true && assets >= 4) assetBonus -= 78;
                    if (angel) assetBonus += tactics.AngelAsset(card, hand, preparingAngel);
                    if (anglicanScore) assetBonus += tactics.ScoringAsset(card, hand);
                    if (anglicanOrder) assetBonus += tactics.AnglicanReserve(card, hand);
                    if ((renown & BotPlanOptions.Street) != 0) assetBonus += tactics.StreetAsset(card, context.CanEstablish);
                    if (BotTactics.IsCard(card, "JZ054") && RitualReserve() > 0 &&
                        !hand.Any(c => c.Uid != uid && BotTactics.IsCard(c, "JZ054"))) assetBonus -= 180;
                    int expensive = Math.Clamp(costOf?.Invoke(uid) ?? 0, 0, 20);
                    int expendable = playTargetOf?.Invoke(uid)?.Effectless == true ? 23 : 0;
                    int economy = context != null && assets <= 2 && hand.Count >= 2 ? 31 : 0;
                    if (Spendable() == 0 && cards.Values.Any(c => c.ControllerId == seat
                        && c.Zone == CardZone.AttachedZone && BotTactics.IsCard(c, "BH032") && tactics.GenesisAdvance(c.Uid) > 0))
                        economy += 30;
                    double assetReserve = ReservePenalty(0, uid, PlayerIntent.Kind.EstablishAsset);
                    if (tactics.PlannedAmbush)
                        assetBonus += tactics.AmbushFollowUp(Curve(), uid, null, false, establish: true);
                    OfferReserved(PlayerIntent.Kind.EstablishAsset, "asset:" + uid,
                        14 + economy + expensive + expendable + assetBonus + (Curve()?.Asset(uid) ?? 0) - assetReserve -
                        tactics.NextWindowReactionValue(card, context?.TemplateOf?.Invoke(uid)) -
                        tactics.AssetCommitmentPenalty(card, mana, context?.PlayCost ?? costOf), assetReserve, uid);
                }
            }

            if (ownStep && stackEmpty && Reserve() == 0 && !hasPaidAction)
                foreach (var monk in monkActions)
                {
                    int cost = context?.AbilityCost?.Invoke(monk.Source, monk.Effect) ?? 3;
                    if (cost <= Spendable())
                        Offer(PlayerIntent.Kind.ActivateAbility, $"act:{monk.Source}:{monk.Effect}",
                            36 + monk.Score - cost, monk.Source, monk.Effect);
                }
            opportunities?.Record(PlayerIntent.Kind.Pass, "pass");
            Offer(PlayerIntent.Kind.Pass, "pass", 0);
            var plans = tracedOffers == null ? null : new Dictionary<string, PlanTrace>();
            var selected = turnPlanner?.Select(best, bestScore, plans) ?? best;
            if (orderReveals && selected is { Kind: PlayerIntent.Kind.RevealCovert } flip)
            {
                int rank = tactics.RevealOrder(Visible(flip.Args[0]));
                foreach (var offer in tracedOffers.Where(o => o.Action.Kind == PlayerIntent.Kind.RevealCovert &&
                    o.Score > 0 && view.PayableRevealUids.Contains(o.Action.Args[0])).OrderByDescending(o => o.Score))
                {
                    int next = tactics.RevealOrder(Visible(offer.Action.Args[0]));
                    if (next <= rank) continue;
                    rank = next;
                    selected = offer.Action;
                    plans[offer.Action.Key] = new PlanTrace(null, null, "reveal-order");
                }
            }
            if (tracedOffers != null && selected is { Args: { Length: 2 } } staged &&
                (tactics.SeparateLane && staged.Kind == PlayerIntent.Kind.DeployCovert ||
                 streetPlacement && staged.Kind == PlayerIntent.Kind.PlayCard && BotTactics.IsCard(Visible(staged.Args[0]), "JC084")) &&
                plans.GetValueOrDefault(staged.Key)?.Decision == null)
            {
                // Only rerank legal, equally priced destinations of the selected card.
                string uid = staged.Args[0];
                bool hidden = staged.Kind == PlayerIntent.Kind.DeployCovert;
                var costs = hidden ? null : view?.PlayTargets?.Find(row => row.SourceUid == uid)?.TargetCosts;
                int LanePrice(string region) => hidden ? DeployCost(region) : costs?.GetValueOrDefault(region, 1) ?? 1;
                int price = LanePrice(staged.Args[1]);
                // Deploying first still leaves the asset action if another card is available.
                int laneBudget = mana - Math.Max(price, temporary);
                if (hidden && tactics.ProjectLane && tracedOffers.Any(o => o.Action.Kind == PlayerIntent.Kind.EstablishAsset &&
                    o.Action.Args is { Length: 1 } && o.Action.Args[0] != uid && o.Score > 0)) laneBudget++;
                var ranked = tracedOffers.Where(o => o.Action.Kind == staged.Kind && o.Action.Args.Length == 2 &&
                    o.Action.Args[0] == uid && LanePrice(o.Action.Args[1]) == price &&
                    plans.GetValueOrDefault(o.Action.Key)?.Decision == null)
                    .OrderByDescending(o => hidden && tactics.ProjectLane
                        ? tactics.RevealLaneRank(Visible(uid), o.Action.Args[1], laneBudget) : default)
                    .ThenByDescending(o => (plans.GetValueOrDefault(o.Action.Key)?.PlanScore ?? o.Score) +
                        (hidden ? tactics.InvestigationLane(Visible(uid), o.Action.Args[1], mana - Math.Max(price, temporary))
                                : tactics.StreetLanding(o.Action.Args[1])))
                    .ThenByDescending(o => o.Action.Key == staged.Key).FirstOrDefault();
                if (ranked.Action.Key != null && ranked.Action.Key != staged.Key)
                {
                    selected = ranked.Action;
                    plans[ranked.Action.Key] = new PlanTrace(plans.GetValueOrDefault(ranked.Action.Key)?.PlanScore,
                        null, hidden ? "investigation-lane" : "street-landing");
                }
            }
            // Isolate placement from timing. Keep the chosen card, action, price and any explicit sequence.
            if (redirectSilver && selected is { } keyPlay && keyPlay.Args is { Length: 2 } &&
                keyPlay.Kind is PlayerIntent.Kind.PlayCard or PlayerIntent.Kind.DeployCovert &&
                BotTactics.IsCard(Visible(keyPlay.Args[0]), "XG001"))
            {
                string source = keyPlay.Args[0];
                bool hidden = keyPlay.Kind == PlayerIntent.Kind.DeployCovert;
                var prices = view?.PlayTargets?.Find(row => row.SourceUid == source)?.TargetCosts;
                int basePrice = hidden ? 0 : context.PlayCost?.Invoke(source) ?? costOf?.Invoke(source) ?? 3;
                int Price(string region) => hidden ? DeployCost(region) : prices?.GetValueOrDefault(region, basePrice) ?? basePrice;
                int price = Price(keyPlay.Args[1]);
                bool Eligible(PlannedAction a) => a.Kind == keyPlay.Kind && a.Args is { Length: 2 } &&
                    a.Args[0] == source && a.DelayedPlay == null && a.SacrificeUids == null &&
                    a.CoreRenown == null && a.VariableMana == null && a.ActivationMaterials == null &&
                    plans.GetValueOrDefault(a.Key)?.Decision == null && Price(a.Args[1]) == price;
                if (Eligible(keyPlay))
                {
                    var ranked = tracedOffers.Where(o => Eligible(o.Action))
                        .OrderByDescending(o => (plans.GetValueOrDefault(o.Action.Key)?.PlanScore ?? o.Score) +
                            tactics.SilverDevelopment(o.Action.Args[1], hidden, false, mana - price,
                                context.PlayCost ?? costOf, BotPlanOptions.SilverLane))
                        .ThenByDescending(o => o.Action.Key == keyPlay.Key).FirstOrDefault();
                    if (ranked.Action.Key != null && ranked.Action.Key != keyPlay.Key)
                    {
                        selected = ranked.Action;
                        plans[ranked.Action.Key] = new PlanTrace(plans.GetValueOrDefault(ranked.Action.Key)?.PlanScore,
                            null, "silver-redirect");
                    }
                }
            }
            if (planAngel && angelCover && selected is { Kind: PlayerIntent.Kind.PlayCard } play &&
                BotTactics.IsCard(Visible(play.Args[0]), "JC081") &&
                tactics.BeforeAngel(play, hand, tracedOffers, context, mana, !anglicanOrder) is { } first)
            {
                selected = first;
                if (plans != null) plans[first.Key] = new PlanTrace(plans.GetValueOrDefault(first.Key)?.PlanScore,
                    null, first.Kind == PlayerIntent.Kind.ActivateAbility ? "angel-search" : "angel-cover");
            }
            if (pivot && opportunities != null && selected is { Kind: PlayerIntent.Kind.Pass } pass &&
                opportunities.Includes(pass))
            {
                var replacement = tactics.Pivot(pass, opportunities.Rank(tracedOffers));
                if (replacement.Key != pass.Key && opportunities.Includes(replacement))
                {
                    selected = replacement;
                    if (!tracedOffers.Any(o => o.Action.Key == replacement.Key))
                        context.ObserveCandidate?.Invoke(replacement);
                }
            }
            if (opportunities != null && context.Exploration != null && selected is { } normal &&
                (!context.Exploration.PreserveBaseline || opportunities.Includes(normal)))
            {
                var options = opportunities.Rank(tracedOffers);
                if (!opportunities.Includes(normal))
                {
                    normal = options.Where(o => double.IsFinite(o.Score)).OrderByDescending(o => o.Score)
                        .Select(o => o.Action).FirstOrDefault();
                    if (normal.Key == null) return null;
                }
                selected = context.Exploration.Select(snap, seat, normal, options);
                if (!opportunities.Includes(selected.Value)) selected = normal;
                if (!tracedOffers.Any(offer => offer.Action.Key == selected.Value.Key))
                    context.ObserveCandidate?.Invoke(selected.Value);
            }
            if (competitive && context?.RankOffline != null && tracedOffers != null &&
                selected is { } original && original.Kind is PlayerIntent.Kind.PlayCard or
                    PlayerIntent.Kind.EstablishAsset or PlayerIntent.Kind.DeployCovert or PlayerIntent.Kind.RevealCovert)
            {
                // Never undo an explicit sequence, change the action type, or alter a payment.
                bool Simple(PlannedAction a) => a.Kind == original.Kind && a.SacrificeUids == null &&
                    a.CoreRenown == null && a.ActivationMaterials == null && a.VariableMana == null &&
                    a.ActivationArea == null && a.ActivationPayload == null && a.DelayedPlay == null &&
                    plans.GetValueOrDefault(a.Key)?.Decision == null;
                if (Simple(original))
                {
                    var eligible = tracedOffers.Where(o => Simple(o.Action)).GroupBy(o => o.Action.Key)
                        .Where(g => g.Count() == 1).Select(g => g.First()).ToArray();
                    double Utility((PlannedAction Action, double Score) o) =>
                        plans.GetValueOrDefault(o.Action.Key)?.PlanScore ?? o.Score;
                    var current = eligible.FirstOrDefault(o => o.Action.Key == original.Key);
                    if (current.Action.Key != null)
                    {
                        var options = eligible.Where(o => Math.Abs(Utility(o) - Utility(current)) <= 6)
                            .Select(o => o.Action).ToArray();
                        if (options.Length > 1)
                        {
                            int index = context.RankOffline(snap, original, options);
                            if ((uint)index < (uint)options.Length) selected = options[index];
                        }
                    }
                }
            }
            if (context?.Trace != null && selected is { } decision)
            {
                if (forecast?.StageTrace(decision) is string reason)
                    plans[decision.Key] = new PlanTrace(plans.GetValueOrDefault(decision.Key)?.PlanScore, null, reason);
                var candidates = tracedOffers.OrderByDescending(offer => offer.Action.Key == decision.Key)
                    .ThenByDescending(offer => plans.GetValueOrDefault(offer.Action.Key)?.PlanScore ?? offer.Score)
                    .Select(offer => new CandidateTrace(offer.Action.Key, offer.Action.Kind.ToString(),
                        offer.Action.Args, offer.Score, plans.GetValueOrDefault(offer.Action.Key))).Take(5).ToList();
                if (!candidates.Any(offer => offer.Key == decision.Key))
                    candidates.Insert(0, new CandidateTrace(decision.Key, decision.Kind.ToString(), decision.Args,
                        null, plans.GetValueOrDefault(decision.Key)));
                context.Trace(decision, candidates.Take(5).ToArray());
            }
            return selected;
        }
        /// <summary>
        /// 回答一条服务端决策请求（永不返回 null —— 总给一条回包，避免服务端按超时挂起）。
        /// 以服务端候选和本座位可见局面为输入，比较目标、手牌、触发和伤害分配的收益。
        /// </summary>
        public static ChoiceResult DecideChoice(ChoiceRequest req, GameSnapshot snap, int seat, Func<string, int?> costOf = null,
            Func<string, PlayerCardData> templateOf = null, Func<string, string, EffectData> effectOf = null,
            Func<ZoneCardRef, int> acquisitionBonus = null, BotDifficulty difficulty = BotDifficulty.Normal)
            => DecideChoice(req, snap, seat, costOf, templateOf, effectOf, acquisitionBonus, difficulty, null, null);

        internal static ChoiceResult DecideChoice(ChoiceRequest req, GameSnapshot snap, int seat, Func<string, int?> costOf,
            Func<string, PlayerCardData> templateOf, Func<string, string, EffectData> effectOf,
            Func<ZoneCardRef, int> acquisitionBonus, BotDifficulty difficulty, string archetype, BotOpponentInfo opponent,
            IReadOnlyDictionary<string, int> ownLibrary = null, bool duelBudget = false, bool duelStakes = false, BotPlanOptions paymentOptions = BotPlanOptions.None,
            IReadOnlyDictionary<string, int> submittedSpells = null)
        {
            var r = new ChoiceResult { RequestId = req?.RequestId };
            if (req == null) { r.Cancelled = true; return r; }
            var tactics = new BotTactics(snap, seat, archetype, opponent, ownLibrary)
            {
                SubmittedSpells = archetype == "yellow-white-spells" && (paymentOptions & BotPlanOptions.SpellReserve) != 0
                    ? submittedSpells : null,
                PlanOptions = archetype == "white-anglican"
                    ? paymentOptions & (BotPlanOptions.Angel | BotPlanOptions.AnglicanScore) : BotPlanOptions.None
            };
            if (BotTactics.IsMixedThrone(archetype) && tactics.MixedChoice(req, r)) return r;
            if (tactics.KeeperChoice(req,r,templateOf)) return r;
            if (req.RequestKind == ChoiceRequest.Kind.SelectTarget && req.ForceChoice &&
                string.IsNullOrEmpty(req.SourceEffectId) && tactics.StorageVictim(req.SourceUid, req.OptionUids) is string stored)
            {
                r.SelectedUid = stored;
                return r;
            }
            if ((paymentOptions & BotPlanOptions.Recycle) != 0 && req.RequestKind == ChoiceRequest.Kind.SelectTarget && req.ForceChoice &&
                string.IsNullOrEmpty(req.SourceEffectId) && req.SourceUid != null &&
                templateOf?.Invoke(req.SourceUid)?.ExtraCost?.Kind == ExtraCostKind.SacrificeCharacter)
            {
                var victim = tactics.RefillVictim(req.OptionUids, (paymentOptions & BotPlanOptions.Patient) != 0);
                if (victim == null && (paymentOptions & BotPlanOptions.ProtectInvestigator) != 0 &&
                    templateOf(req.SourceUid)?.UID?.StartsWith("JC049_", StringComparison.Ordinal) == true &&
                    req.OptionUids != null)
                    victim = tactics.WhisperSpare(req.OptionUids);
                if (victim != null)
                {
                    r.SelectedUid = victim;
                    return r;
                }
            }
            if ((paymentOptions & BotPlanOptions.Answer) != 0 && archetype == "green-black-renown" &&
                req.RequestKind == ChoiceRequest.Kind.SelectPlayer &&
                req.SourceEffectId == "JZ054_1_TargetPlayerSacrificesCharacter" && req.OptionPlayerIds?.Contains(3 - seat) == true)
            {
                r.SelectedPlayerId = 3 - seat;
                return r;
            }
            var policy = new BotChoicePolicy(req, snap, seat, costOf, templateOf, effectOf, acquisitionBonus, difficulty, tactics, opponent, archetype);

            switch (req.RequestKind)
            {
                case ChoiceRequest.Kind.Concede:
                    // 永不投降
                    r.Cancelled = true;
                    return r;

                case ChoiceRequest.Kind.PayOrTap:
                    r.Pay = req.PayAllowed;
                    r.Cancelled = false;
                    return r;

                case ChoiceRequest.Kind.SelectPlayer:
                    r.SelectedPlayerId = policy.PlayerTarget();
                    r.Cancelled = r.SelectedPlayerId <= 0;
                    return r;

                case ChoiceRequest.Kind.SelectCounter:
                case ChoiceRequest.Kind.TextInput:
                    // 指示物类别 / 卡名：候选在 OptionLabels（不是 UID）
                    if (req.OptionLabels != null && req.OptionLabels.Count > 0) r.SelectedUid = req.OptionLabels[0];
                    else r.Cancelled = true;
                    return r;

                case ChoiceRequest.Kind.SelectEffectMode:
                    int mode = policy.Mode();
                    if (mode >= 0) r.SelectedIndices.Add(mode);
                    else r.Cancelled = true;
                    return r;

                case ChoiceRequest.Kind.SelectTriggerOrder:
                    policy.OrderTriggers(r);
                    return r;

                case ChoiceRequest.Kind.CombatInvestigation:
                case ChoiceRequest.Kind.Prediction:
                    policy.Predict(r);
                    return r;

                case ChoiceRequest.Kind.CombatStrength:
                    policy.AssignDamage(r);
                    return r;

                case ChoiceRequest.Kind.CurbMarks:
                    if (!policy.AssignCurb(r)) AssignCurbMarks(req, r);
                    return r;

                case ChoiceRequest.Kind.AreaAllocation:
                    // 【NP79·2026-11-21】按地区分配一个总量（CQ014②）：Bot 只求"合法且确定"。
                    AssignAreaAllocation(req, r);
                    return r;

                case ChoiceRequest.Kind.TieBreak:
                    r.Cancelled = !tactics.PlansCurrentTie(req, tactics.ReactionOptions(HandCards(snap, seat), templateOf, costOf, effectOf));
                    return r;

                case ChoiceRequest.Kind.DeckBottomOrder:
                    if (req.OptionUids != null)
                        r.SelectedUids.AddRange(policy.OrderForBottom(req.OptionUids));
                    return r;

                case ChoiceRequest.Kind.NumberInput:
                    r.SelectedAmounts.Add(policy.Number());
                    return r;

                case ChoiceRequest.Kind.SelectMulligan:
                    // 保留整手（不换牌）
                    r.Confirmed = true;
                    return r;

                case ChoiceRequest.Kind.InspectCards:
                    r.Cancelled = false;   // 确认查看
                    return r;

                case ChoiceRequest.Kind.MultiTargetSlot:
                    if (req.OptionUids?.Count > 0)
                    {
                        var areas = new HashSet<string>(AreaUids(snap));
                        r.SelectedUid = BotTactics.IsRevival(archetype) && req.SourceEffectId == BotTactics.Corpse &&
                            req.OptionUids.All(areas.Contains)
                            ? req.OptionUids.OrderByDescending(a => tactics.RevivalLanding(a, BotTactics.Corpse)).First()
                            : req.OptionUids.All(areas.Contains) && req.SourceEffectId is not
                                ("BQ049_1_CoreCommandModes" or "BQ109_1_CoreCommandModes")
                            ? OrderAreasForLanding(snap, seat, req.SourceUid, req.OptionUids, null)
                                .OrderByDescending(area => tactics.Landing(area, templateOf?.Invoke(req.SourceUid))).First()
                            : policy.OrderTargets(req.OptionUids).First();
                        if (policy.SkipIndependentSlot(r.SelectedUid)) r.SelectedUid = "";
                    }
                    else if (req.SlotOptional) r.SelectedUid = "";   // 可留空的槽：留空
                    else r.Cancelled = true;
                    return r;

                case ChoiceRequest.Kind.ConfirmTargets:
                    r.Confirmed = true;
                    return r;

                case ChoiceRequest.Kind.FieldMultiPick:
                    {
                        int want = req.MultiMinCards > 0 ? req.MultiMinCards : 1;
                        if (req.MultiMaxCards > 0) want = Math.Min(want, req.MultiMaxCards);
                        if (req.OptionUids != null)
                        {
                            var controllers = BuildControllerMap(snap);
                            var selectedControllers = new HashSet<int>();
                            foreach (var uid in policy.OrderTargets(req.OptionUids))
                            {
                                if (r.SelectedUids.Count >= want) break;
                                if (req.MultiSameControllerOnce && controllers.TryGetValue(uid, out int controller)
                                    && controller > 0 && !selectedControllers.Add(controller)) continue;
                                r.SelectedUids.Add(uid);
                            }
                        }
                        if (req.MultiAreaRequired && req.OptionAreaUids != null && req.OptionAreaUids.Count > 0)
                        {
                            var areas = OrderAreasForLanding(snap, seat, req.SourceUid, req.OptionAreaUids, null);
                            var effect = templateOf?.Invoke(req.SourceUid)?.EffectDataList?
                                .FirstOrDefault(e => e?.EffectId == req.SourceEffectId);
                            // 同窗的地区与角色候选是各自的并集，移动不能把选中的角色放回原地。
                            if (effect?.TargetSlots?.Any(s => s?.ExcludeInChosenArea == true) == true)
                                areas = areas.Where(area => !req.OptionCardRefs.Any(c => c != null &&
                                    r.SelectedUids.Contains(c.Uid) && c.ZoneDetailId == area)).ToList();
                            if (areas.Count > 0) r.SelectedAreaUids.Add(areas[0]);
                        }
                        r.Cancelled = r.SelectedUids.Count < req.MultiMinCards || (req.MultiAreaRequired && r.SelectedAreaUids.Count == 0);
                        r.Confirmed = !r.Cancelled;
                        return r;
                    }

                case ChoiceRequest.Kind.SelectDeckCard when req.SourceEffectId == "BH051_1_DuelSearchAndSeal":
                    policy.ChooseGiftPayloads(r);
                    return r;

                case ChoiceRequest.Kind.SelectDeckCard when req.SelectCount > 1:
                case ChoiceRequest.Kind.SelectZoneCard when req.SelectCount > 1:
                    if (req.OptionUids != null)
                        r.SelectedUids.AddRange(policy.OrderMultiChoice(req.OptionUids, req.SelectCount));
                    r.Cancelled = r.SelectedUids.Count < (req.SelectMin < 0 ? req.SelectCount : req.SelectMin);
                    r.Confirmed = !r.Cancelled;
                    return r;

                case ChoiceRequest.Kind.SelectHandCards when !string.IsNullOrEmpty(req.DrinkBloodRecipientUid):
                    // 饮血的下限也为 0。只给己方接收者结附，候选和上限由服务端逐个接收者提供。
                    if (snap?.Zones?.Any(c => c.Uid == req.DrinkBloodRecipientUid && c.Zone == CardZone.AreaZone &&
                        !c.IsHidden && !c.IsCovert && c.ControllerId == seat) == true && req.OptionUids != null)
                    {
                        r.SelectedUids.AddRange(req.OptionUids.Where(id => !string.IsNullOrEmpty(id))
                            .Distinct().Take(Math.Max(0, req.NumberMax)));
                        r.SelectedUid = r.SelectedUids.FirstOrDefault();
                    }
                    r.Confirmed = true;
                    return r;

                case ChoiceRequest.Kind.SelectHandCards when req.OptionCostDiscounts?.Count > 0:
                    policy.RevealForDiscount(r);
                    return r;

                case ChoiceRequest.Kind.SelectHandCards when req.DiscardDrawsEqual:
                    policy.RedrawRegionHand(r);
                    return r;

                case ChoiceRequest.Kind.SelectHandCards:
                    {
                        // 【张数以下限为准】`NumberMin` 才是"必须选几张"；`SelectHandCards` 上 `Amount` 通常没填。
                        // 旧实现只看 `Amount`（缺省 0 ⇒ 当 1 张）⇒ 手牌上限要求弃 3 张时只弃 1 张，
                        // 服务端认为仍超上限 → 重新询问 → 弃牌循环原地打转（无决策 UI 的座位更是直接请求风暴，
                        // 2026-11-06 实测整局停滞）。
                        // 非强制（"弃任意数量"/"展示任意数量"）⇒ 下限为 0，一张都不选是合法且最省的选择。
                        int need = req.NumberMin > 0 ? req.NumberMin : (req.ForceChoice ? Math.Max(1, req.Amount) : 0);
                        if (req.NumberMax > 0) need = Math.Min(need, req.NumberMax);

                        if (need > 0 && req.OptionUids != null && req.OptionUids.Count > 0)
                        {
                            var order = policy.OrderHand(req.OptionUids,
                                req.HandCardsPurpose == ChoiceRequest.HandCardsPurposes.HandLimitDiscard);
                            if (archetype == "yellow-white-spells" &&
                                req.HandCardsPurpose == ChoiceRequest.HandCardsPurposes.HandLimitDiscard &&
                                need < req.OptionUids.Count)
                            {
                                if ((paymentOptions & BotPlanOptions.SpellKeepCurse) != 0)
                                    order = tactics.KeepPlayableCurses(order, need);
                                // Preserve one refill, leaving duplicate copies in the ordinary discard order.
                                string wheel = req.OptionUids.FirstOrDefault(uid => snap?.Zones?.Any(c => c.Uid == uid &&
                                    c.ZoneOwnerId == seat && c.Zone == CardZone.Hand && BotTactics.IsCard(c, "XQ002")) == true);
                                if (wheel != null) order = order.OrderBy(uid => uid == wheel);
                                if ((paymentOptions & BotPlanOptions.RelicDiscard) != 0)
                                    order = tactics.KeepThirdRelic(order, need, wheel,
                                        (paymentOptions & BotPlanOptions.RelicNeedsCurse) != 0);
                            }
                            foreach (var u in order) { if (r.SelectedUids.Count >= need) break; r.SelectedUids.Add(u); }
                            r.SelectedUid = r.SelectedUids.Count > 0 ? r.SelectedUids[0] : null;
                        }
                        r.Confirmed = true;
                        return r;
                    }

                case ChoiceRequest.Kind.ForceChoice:
                    if (req.OptionUids != null && req.OptionUids.Count > 0)
                    {
                        string option = req.SourceEffectId == "XG006_3_ChooseDomain"
                            ? tactics.RelicDomain(req.SourceUid, paymentOptions).ToString()
                            : req.SourceEffectId == "WM071_4_EndSearchDreamCharacter" && req.SearchPayload != null
                                ? tactics.DreamDestination(req.SearchPayload, req.SourceUid, req.OptionUids)
                            : req.OptionalActionVerb.HasValue ? (policy.ExecuteOptionalAction()
                                ? Script.Manager.EffectEngine.DirectAskYesUid : Script.Manager.EffectEngine.DirectAskNoUid)
                            : req.OptionUids.Contains(Script.Manager.SecretDuelRule.OwnSecretOption)
                            ? policy.SecretDuelReward(archetype)
                            : req.OptionUids.Contains("skip") && req.OptionUids.Contains("pay")
                            ? (tactics.PayOptionalPlayCost(req.SourceUid, req.Amount) ? "pay" : "skip")
                            : policy.WantsOptionalPayment() ? "__optpay_yes" : "__optpay_no";
                        r.SelectedUid = req.OptionUids.Contains(option) ? option : req.OptionUids[0];
                        r.Cancelled = false;
                    }
                    else r.Cancelled = true;
                    return r;

                case ChoiceRequest.Kind.SelectActivationCost when req.OptionMaxAmounts?.Count > 0:
                    int remaining = policy.MarkerPayment();
                    foreach (var uid in policy.OrderTargets(req.OptionUids ?? new List<string>()))
                    {
                        if (remaining <= 0) break;
                        int i = req.OptionUids.IndexOf(uid);
                        if (i >= req.OptionMaxAmounts.Count) continue;
                        int paid = Math.Min(remaining, req.OptionMaxAmounts[i]);
                        if (paid <= 0) continue;
                        r.SelectedUids.Add(uid);
                        r.SelectedAmounts.Add(paid);
                        remaining -= paid;
                    }
                    r.Cancelled = remaining != 0;
                    return r;

                case ChoiceRequest.Kind.SelectActivationCost when req.ActivationSacrificeCount > 0:
                    r.SelectedUids.AddRange(policy.OrderTargets(req.OptionUids ?? new List<string>())
                        .Distinct().Take(req.ActivationSacrificeCount));
                    r.Cancelled = r.SelectedUids.Count != req.ActivationSacrificeCount;
                    r.Confirmed = !r.Cancelled;
                    if (r.Cancelled) r.SelectedUids.Clear();
                    else r.SelectedUid = r.SelectedUids[0];
                    return r;

                case ChoiceRequest.Kind.SelectHandCard when req.SecretDuelScores?.Count > 0:
                    r.SelectedUid = policy.SecretDuelCard(duelBudget, duelStakes,
                        (paymentOptions & BotPlanOptions.SpellWheel) != 0);
                    r.Cancelled = r.SelectedUid == null;
                    return r;

                case ChoiceRequest.Kind.SelectTarget when req.SourceEffectId == "BH032_4_SacrificeTopDeckSearch":
                    if (req.OptionUids?.Count > 0)
                        r.SelectedUid = req.OptionUids.OrderByDescending(tactics.GenesisLanding).First();
                    r.Cancelled = r.SelectedUid == null;
                    return r;

                default:
                    // SelectTarget / SelectHandCard / SelectDeckCard / SelectZoneCard / SelectActivationCost / ...
                    if (req.OptionUids != null && req.OptionUids.Count > 0)
                    {
                        r.SelectedUid = policy.OrderTargets(req.OptionUids).First();
                        if (archetype == "yellow-white-spells" && (paymentOptions & BotPlanOptions.RelicSearch) != 0 &&
                            req.RequestKind == ChoiceRequest.Kind.SelectDeckCard && req.SourceEffectId is
                                "DQ001_A_WinTriggerSearchToDeckTop" or "DQ027_A_WinTriggerSearchToHand" or
                                "DQ010_A_WinTriggerOptionalSearchAttachment" or "DQ028_A_WinTriggerSearchAttachment")
                            r.SelectedUid = tactics.SearchRelic(req, r.SelectedUid);
                        r.Cancelled = policy.DeclineTarget(r.SelectedUid);
                        if (r.Cancelled) r.SelectedUid = null;
                    }
                    else r.Cancelled = true;
                    return r;
            }
        }

        // ==================== 内部工具 ====================

        /// <summary>
        /// 卡 UID → 控制者（`ZoneCardRef.ControllerId`）。**一次决策内只建一次**（每帧都会重跑 `DecideAction`）。
        ///
        /// 为什么用控制者而不是拥有者：结附/控制权转移（JC129 操控心智）之后"这张卡听谁的"由控制者决定，
        /// 阵营判据必须与控制者一致，否则会把已经抢过来的敌方角色当成敌人再打一遍。
        /// 快照里查不到（隐藏占位/未投影）时由调用方按"归属未知"跳过，不擅自归类。
        /// </summary>
        private static Dictionary<string, int> BuildControllerMap(GameSnapshot snap)
        {
            var map = new Dictionary<string, int>();
            if (snap?.Zones == null) return map;
            foreach (var card in snap.Zones)
                if (card?.Uid != null) map[card.Uid] = card.ControllerId;
            return map;
        }

        private static List<ZoneCardRef> HandCards(GameSnapshot snap, int seat)
        {
            var list = new List<ZoneCardRef>();
            if (snap?.Zones == null) return list;
            foreach (var z in snap.Zones)
                if (z != null && z.Zone == CardZone.Hand && z.ZoneOwnerId == seat && !z.IsHidden)
                    list.Add(z);
            return list;
        }

        private static Dictionary<string, List<string>> CollectPlayTargets(GameSnapshot snap)
        {
            var map = new Dictionary<string, List<string>>();
            if (snap?.View?.PlayTargets == null) return map;
            foreach (var pt in snap.View.PlayTargets)
                if (pt?.SourceUid != null) map[pt.SourceUid] = pt.TargetUids ?? new List<string>();
            return map;
        }

        /// <summary>
        /// 可作为打出落点的已注册地区。势力标志不能证明地区仍在场。
        ///
        /// 为什么必须由快照给：地区的权威游标/注册表都在服务端，客户端只拿到投影。
        /// 顺序按快照顺序（服务端 `_areas` 的枚举顺序），保证同一局面下 Bot 的选择确定。
        /// </summary>
        private static List<string> AreaUids(GameSnapshot snap)
        {
            var list = new List<string>();
            var seen = new HashSet<string>();
            if (snap?.AreaCards != null)
                foreach (var a in snap.AreaCards)
                    if (!string.IsNullOrEmpty(a?.Uid) && seen.Add(a.Uid)) list.Add(a.Uid);
            return list;
        }

        /// <summary>
        /// 按"这一张落下去能换来什么"给地区排序（降序；同分保持快照顺序，保证同一局面下选择确定）。
        ///
        /// 口径来自 UWM `engine/bot-policy.mjs:356` 的 `districtScore` 里与"落点"有关的两条：
        ///   ① `star &lt;= theirStar &amp;&amp; star + gainStar &gt; theirStar` ⇒ **这一张就能翻盘**，加分；
        ///   ② `- max(0, star - theirStar - 1)` ⇒ **已经领先 2 点以上还继续堆**，扣分（该去抢别的地区）。
        /// `gainStar` 就是这张卡的势力值（UWM 读卡面图标数）；UWPro 由调用方的 `powerOf` 从卡模板给
        /// （`PlayerCardData.Power` + 先手加成），拿不到时按 1 估。
        /// UWM 还有 `region.points`（地区分值）这一项，UWPro 的 `AreaMarkSnap` 没有对应字段 ⇒ 未纳入。
        /// 这是"近似"而不是"另立口径"：真正能不能落仍由服务端裁决，Bot 只决定试哪一处先试。
        /// </summary>
        /// <param name="hitThem">
        /// **换一套打分**：为 true 时按"敌方势力厚、我方势力薄"排序，供**去除类事务卡**
        /// （"选择目标地区，把该地区上的…"）择地。落点打分是给角色进场用的（我方越多越值得加人），
        /// 事务卡正好相反 —— 敌人越密越值得打。默认 false ⇒ 既有角色落点逐字不变。
        /// </param>
        private static List<string> OrderAreasForLanding(
            GameSnapshot snap, int seat, string cardUid, List<string> areas, Func<string, int> powerOf,
            bool hitThem = false)
        {
            var result = new List<string>(areas);
            if (snap?.AreaMarks == null || snap.AreaMarks.Count == 0) return result;   // 没下发标记就不排序（保持快照序）

            int gain = powerOf != null ? Math.Max(1, powerOf(cardUid)) : 1;

            var marks = new Dictionary<string, int[]>();
            foreach (var m in snap.AreaMarks)
            {
                if (m?.AreaUid == null) continue;
                marks[m.AreaUid] = seat == 1 ? new[] { m.P1, m.P2 } : new[] { m.P2, m.P1 };   // [我方, 对方]
            }

            var order = new List<(string uid, int idx, double score)>();
            for (int i = 0; i < result.Count; i++)
            {
                double score = 0;
                if (marks.TryGetValue(result[i], out var mk))
                {
                    int mine = mk[0], theirs = mk[1];
                    if (hitThem)
                    {
                        // 去除类事务卡：只问"哪儿敌人最厚、自己人最少"。
                        // **不套**下面那两项边际收益 —— 它们是"加人抢地"的口径（已经领先 ≥2 就别再堆），
                        // 套到去除上会把"敌人堆成 4 而我们空着"的地区判成负分（实测：那正是最该打的地方）。
                        score = theirs * 2 - mine;
                    }
                    else
                    {
                        if (mine <= theirs && mine + gain > theirs) score += 6;          // ① 这一张就能翻
                        score += Math.Min(gain, Math.Max(0, theirs - mine)) * 0.5;       // 缩小差距
                        score -= Math.Max(0, mine - theirs - 1);                         // ② 已领先 ≥2 别再堆
                    }
                }
                order.Add((result[i], i, score));
            }
            order.Sort((a, b) =>
            {
                int c = b.score.CompareTo(a.score);
                return c != 0 ? c : a.idx.CompareTo(b.idx);
            });

            var sorted = new List<string>(order.Count);
            foreach (var x in order) sorted.Add(x.uid);
            return sorted;
        }

        /// <summary>一条"现在就能发"的能力（来源卡 + EffectId + 可选卡目标）。</summary>
        private struct AbilityPick
        {
            public string Uid;
            public string EffectId;
            public string Target;
        }

        /// <summary>
        /// 从投影里挑出"此刻能盲发"的能力：`Activatable` 为真、需要目标时有候选、且调用方的安全筛放行。
        ///
        /// 顺序＝投影顺序（服务端 `EnumerateViewerFieldCards` 的争夺区→附属区→秘社区顺序），
        /// 同层内按卡在区内的枚举序，故同一局面下选择确定。被服务端拒过的 key 由上层拉黑跳过。
        /// </summary>
        private static IEnumerable<AbilityPick> CollectAbilities(GameSnapshot snap)
        {
            var view = snap?.View;
            if (view?.ActivationAbilities == null || view.ActivationAbilities.Count == 0) yield break;

            var targets = new Dictionary<string, List<string>>();
            if (view.AbilityTargets != null)
                foreach (var t in view.AbilityTargets)
                {
                    if (t?.SourceUid == null || t.EffectId == null) continue;
                    if (t.TargetUids == null || t.TargetUids.Count == 0) continue;
                    targets[AbilityKey(t.SourceUid, t.EffectId)] = t.TargetUids;
                }

            foreach (var ab in view.ActivationAbilities)
            {
                if (ab == null || string.IsNullOrEmpty(ab.SourceUid) || string.IsNullOrEmpty(ab.EffectId)) continue;
                if (!ab.Activatable) continue;                       // 服务端结论：此刻不可发动（费用/次数/时机/目标/代价）
                if (!ab.NeedsSelection || ab.PlayerTarget || ab.TargetKindValue == (int)TargetKind.Area)
                {
                    yield return new AbilityPick { Uid = ab.SourceUid, EffectId = ab.EffectId };
                    continue;
                }
                if (!targets.TryGetValue(AbilityKey(ab.SourceUid, ab.EffectId), out var candidates)) continue;
                foreach (string target in candidates)
                    if (target != null) yield return new AbilityPick { Uid = ab.SourceUid, EffectId = ab.EffectId, Target = target };
            }
        }

        /// <summary>(来源卡, EffectId) 的复合键。用不可见分隔符避免卡 UID 里含冒号时撞键。</summary>
        private static string AbilityKey(string uid, string effectId) => uid + "\u0001" + effectId;

        internal static bool CanPlanAction(GameSnapshot snap, int seat)
        {
            if (snap == null || seat is not (1 or 2) ||
                snap.View?.ViewerPlayerId is > 0 and var viewer && viewer != seat ||
                snap.PendingInput != null || snap.ActionWindowLocked ||
                snap.Players?.Exists(p => p?.IsGameOver == true) == true) return false;
            var phase = (TurnManager.TurnPhase)snap.CurrentPhase;
            if (phase == TurnManager.TurnPhase.Mulligan) return true;
            return snap.PriorityPlayerId == seat && (PhaseAllowsPass(phase) ||
                snap.Stack?.Exists(entry => entry != null && !entry.Resolving) == true);
        }

        private static bool PhaseAllowsPass(TurnManager.TurnPhase p)
        {
            // These steps advance automatically once their pending stack entries settle.
            return p != TurnManager.TurnPhase.StartReset
                && p != TurnManager.TurnPhase.EndRecover
                && p != TurnManager.TurnPhase.EndPassTurn
                && p != TurnManager.TurnPhase.Mulligan;
        }

        private static void AssignCurbMarks(ChoiceRequest req, ChoiceResult r, IEnumerable<int> order = null)
        {
            if (req.OptionUids == null || req.OptionUids.Count == 0) return;
            int remaining = Math.Max(0, req.Amount);
            foreach (int i in order ?? Enumerable.Range(0, req.OptionUids.Count))
            {
                if (remaining <= 0) break;
                int cap = (req.OptionMaxAmounts != null && i < req.OptionMaxAmounts.Count) ? req.OptionMaxAmounts[i] : remaining;
                int take = Math.Min(remaining, Math.Max(0, cap));
                if (take <= 0) continue;
                r.SelectedUids.Add(req.OptionUids[i]);
                r.SelectedAmounts.Add(take);
                remaining -= take;
            }
        }

        /// <summary>
        /// 【NP79】"按地区分配一个总量"的 Bot 决策：
        ///  · **至多**语义（`AmountIsMax`，如生成指示物）⇒ **每个地区各 1 个**，凑到 `Amount` 为止
        ///    （与引擎无网关时的 `AreaAllocationRule.DeterministicPlan` 同一形态，便于两边日志对照）；
        ///    若这样还不够 `AmountMin`（例如 `AmountMin` 大于地区数），再用贪心补齐。
        ///  · **恰好**语义 ⇒ 直接贪心填满（与遏制同款）。
        /// </summary>
        private static void AssignAreaAllocation(ChoiceRequest req, ChoiceResult r)
        {
            if (req.OptionUids == null || req.OptionUids.Count == 0) return;
            if (!req.AmountIsMax) { AssignCurbMarks(req, r); return; }

            int budget = Math.Max(0, req.Amount);
            for (int i = 0; i < req.OptionUids.Count && r.SelectedUids.Count < budget; i++)
            {
                int cap = (req.OptionMaxAmounts != null && i < req.OptionMaxAmounts.Count) ? req.OptionMaxAmounts[i] : budget;
                if (cap <= 0) continue;
                r.SelectedUids.Add(req.OptionUids[i]);
                r.SelectedAmounts.Add(1);
            }
            int need = Math.Max(0, req.AmountMin);
            int got = 0;
            foreach (var v in r.SelectedAmounts) got += v;
            if (got < need)
            {
                r.SelectedUids.Clear();
                r.SelectedAmounts.Clear();
                AssignCurbMarks(req, r);
            }
        }

    }
}
