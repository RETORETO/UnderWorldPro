using System.Collections.Generic;
using System.Linq;
using Script.Data.Effects;
using Script.Enums;
using Script.Net;
using Script.Net.Godot;

namespace Script.Tests
{
    /// <summary>
    /// 【对战自动机 · 路线B】**Bot 决策大脑**纯逻辑单测。
    ///
    /// 只测 `BotBrain` 的"输入→决策"映射，不启动任何服务端/会话（不占端口、可随 fast 层跑）。
    /// 覆盖两个入口：
    ///   · `DecideChoice`：每种 `ChoiceRequest.Kind` 的回包形状（这是当前 `NetBotClient` 一律取消、
    ///     导致对局卡在第一个决策窗的根因）；
    ///   · `DecideAction`：行动窗口的操作优先级（出牌→建立资产→让过）与"不是我的窗口不动"。
    /// </summary>
    public class BotBrainTests : TestRunner
    {
        // ==================== 夹具 ====================

        private static GameSnapshot Snap(int seat = 1, TurnManager.TurnPhase phase = TurnManager.TurnPhase.ActionFirst, int priority = 1)
        {
            return new GameSnapshot
            {
                TurnCount = 1,
                FirstPlayerId = 1,
                PriorityPlayerId = priority,
                CurrentPhase = (int)phase,
                Players = new List<PlayerSnapshot>
                {
                    new PlayerSnapshot { PlayerId = 1, AvailableMana = 5, EstablishAssetCount = 1, DeployCovertCount = 1 },
                    new PlayerSnapshot { PlayerId = 2, AvailableMana = 5, EstablishAssetCount = 1, DeployCovertCount = 1 },
                },
                Zones = new List<ZoneCardRef>(),
                Stack = new List<StackEntrySnap>(),
                View = new GameViewSnap(),
            };
        }

        private static ZoneCardRef HandCard(GameSnapshot s, string uid, int seat = 1)
        {
            var c = new ZoneCardRef { Uid = uid, Zone = CardZone.Hand, ZoneOwnerId = seat, IsHidden = false };
            s.Zones.Add(c);
            return c;
        }

        public void TestBotOnlyDeploysCovertInItsOwnActionStep()
        {
            var snapshot = Snap(seat: 2, priority: 2);
            snapshot.Players[1].EstablishAssetCount = 0;
            HandCard(snapshot, "covert", 2);
            AddArea(snapshot, "area");
            var context = new BotBrain.ActionContext { CanDeploy = _ => true };
            var excluded = new[] { "play:covert" };

            Assert.AreEqual(PlayerIntent.Kind.Pass, BotBrain.DecideAction(snapshot, 2, excluded: excluded, context: context).Value.Kind,
                "蓝方在红方先手步骤中拿到优先权时仍不能派遣");
            snapshot.CurrentPhase = (int)TurnManager.TurnPhase.ActionSecond;
            Assert.AreEqual(PlayerIntent.Kind.DeployCovert, BotBrain.DecideAction(snapshot, 2, excluded: excluded, context: context).Value.Kind);
            snapshot.Stack.Add(new StackEntrySnap());
            Assert.AreEqual(PlayerIntent.Kind.Pass, BotBrain.DecideAction(snapshot, 2, excluded: excluded, context: context).Value.Kind,
                "自己的步骤也要等堆叠清空");
        }

        public void TestBotDifficultyChangesLandingDecision()
        {
            var snapshot = Snap();
            HandCard(snapshot, "character");
            AddArea(snapshot, "a");
            AddArea(snapshot, "b");
            snapshot.Zones.Add(new ZoneCardRef { Uid = "own", Zone = CardZone.AreaZone, ZoneDetailId = "a",
                ControllerId = 1, CurrentStrength = 2, CurrentInvestigation = 2, CurrentPower = 2 });
            snapshot.Zones.Add(new ZoneCardRef { Uid = "foe", Zone = CardZone.AreaZone, ZoneDetailId = "b",
                ControllerId = 2, CurrentStrength = 2, CurrentInvestigation = 1 });
            var card = JzWmFixture.Probe("character");
            card.Cost = 1;
            card.Strength = 4;
            card.Investigation = 2;
            card.Power = 2;

            string Land(BotDifficulty difficulty, BotOpponentInfo opponent = null) =>
                BotBrain.DecideAction(snapshot, 1, categoryOf: _ => (int)CardCategory.Character,
                    context: new BotBrain.ActionContext
                    {
                        Difficulty = difficulty, Opponent = opponent, TemplateOf = _ => card,
                    }).Value.Args[1];

            Assert.AreEqual("a", Land(BotDifficulty.Normal));
            Assert.AreEqual("a", Land(BotDifficulty.Medium));
            Assert.AreEqual("b", Land(BotDifficulty.Hard), "困难档应争取能被这张牌翻转的对抗");
            Assert.AreEqual("b", Land(BotDifficulty.Medium, new BotOpponentInfo
            {
                CovertCards = new[] { ("a", 2, 6, 0, 0) },
            }), "中等档应评估对手暗藏牌的威胁");
        }

        private static ChoiceRequest Req(ChoiceRequest.Kind kind) => new ChoiceRequest
        {
            RequestId = "r1",
            PlayerId = 1,
            RequestKind = kind,
            OptionUids = new List<string>(),
            OptionLabels = new List<string>(),
            OptionPlayerIds = new List<int>(),
            OptionAreaUids = new List<string>(),
            OptionMaxAmounts = new List<int>(),
        };

        // ==================== DecideChoice ====================

        /// <summary>
        /// 【手牌上限弃牌】**强制多选的张数以下限为准**（`NumberMin`），不是 `Amount`。
        ///
        /// 旧实现只看 `Amount`（`SelectHandCards` 上通常没填 ⇒ 缺省 0 ⇒ 当 1 张）：
        /// 服务端要求弃 3 张时 Bot 只回 1 张 ⇒ 仍超上限 ⇒ 服务端重新询问 ⇒ 弃牌循环原地打转，
        /// 无决策 UI 的座位更会刷出请求风暴（2026-11-06 实测整局停滞）。
        /// </summary>
        public void TestChoiceHandLimitDiscardHonorsNumberMin()
        {
            var req = Req(ChoiceRequest.Kind.SelectHandCards);
            req.ForceChoice = true;
            req.NumberMin = 3;
            req.NumberMax = 3;
            req.HandCardsPurpose = ChoiceRequest.HandCardsPurposes.HandLimitDiscard;
            req.OptionUids.AddRange(new[] { "cheap1", "pricey", "cheap2", "mid" });

            var r = BotBrain.DecideChoice(req, null, 1, uid => uid == "pricey" ? 7 : (uid == "mid" ? 3 : 1));
            Assert.AreEqual(3, r.SelectedUids.Count, "必须凑够 NumberMin 张，否则服务端会判定仍超上限并重问");
            Assert.AreEqual("pricey", r.SelectedUids[0], "手牌上限弃牌先弃最贵的（当回合基本吃不下）");
        }

        /// <summary>
        /// 与上一条成对：**非强制**（"弃任意数量"/"展示任意数量"）一张都不选，
        /// 保持旧行为（不擅自付代价）。
        /// </summary>
        public void TestChoiceOptionalHandCardsSelectsNothing()
        {
            var req = Req(ChoiceRequest.Kind.SelectHandCards);
            req.ForceChoice = false;
            req.NumberMax = 4;
            req.OptionUids.AddRange(new[] { "a", "b" });

            var r = BotBrain.DecideChoice(req, null, 1, _ => 1);
            Assert.AreEqual(0, r.SelectedUids.Count, "非强制多选不替玩家选牌");
            Assert.IsTrue(r.Confirmed, "仍需确认（确认＝一张都不选）");
        }

        public void TestChoiceRevealsOnlyCardsThatReduceCost()
        {
            var request = Req(ChoiceRequest.Kind.SelectHandCards);
            request.SourceUid = "source";
            request.OptionUids.AddRange(new[] { "ineligible", "discount" });
            request.OptionCostDiscounts.AddRange(new[] { 0, 1 });

            var result = BotBrain.DecideChoice(request, Snap(), 1, uid => uid == "source" ? 1 : 0);

            Assert.AreEqual("discount", result.SelectedUids.Single(), "只展示实际能减费的牌");
            Assert.IsTrue(result.Confirmed, "减费后提交打出或现身");
        }

        public void TestChoicePayOrTapPaysWhenAllowed()
        {
            var req = Req(ChoiceRequest.Kind.PayOrTap); req.PayAllowed = true;
            Assert.IsTrue(BotBrain.DecideChoice(req, Snap(), 1).Pay, "能支付时应选支付");
            req.PayAllowed = false;
            Assert.IsFalse(BotBrain.DecideChoice(req, Snap(), 1).Pay, "不能支付时应选横置");
        }

        public void TestChoicePicksFirstCandidate()
        {
            var req = Req(ChoiceRequest.Kind.SelectTarget);
            req.OptionUids.AddRange(new[] { "c1", "c2" });
            var r = BotBrain.DecideChoice(req, Snap(), 1);
            Assert.IsFalse(r.Cancelled, "有候选不应取消");
            Assert.AreEqual("c1", r.SelectedUid, "应选第一个候选");
        }

        public void TestChoiceTriggerOrderStacksAll()
        {
            var req = Req(ChoiceRequest.Kind.SelectTriggerOrder);
            req.OptionUids.AddRange(new[] { "t1", "t2", "t3" });
            var r = BotBrain.DecideChoice(req, Snap(), 1);
            Assert.AreEqual(3, r.SelectedIndices.Count, "应把全部触发放入堆叠");
            Assert.AreEqual(0, r.SelectedIndices[0], "首项下标 0");
            Assert.AreEqual(2, r.SelectedIndices[2], "末项下标 2");
        }

        public void TestChoiceForceChoicePicksOptionalYes()
        {
            var req = Req(ChoiceRequest.Kind.ForceChoice);
            req.OptionUids.AddRange(new[] { "__optpay_no", "__optpay_yes" });
            var r = BotBrain.DecideChoice(req, Snap(), 1);
            Assert.AreEqual("__optpay_yes", r.SelectedUid, "可选支付应选支付");
        }

        public void TestChoiceCombatStrengthDistributes()
        {
            var req = Req(ChoiceRequest.Kind.CombatStrength);
            req.Amount = 3;
            req.OptionUids.AddRange(new[] { "a", "b" });
            var r = BotBrain.DecideChoice(req, Snap(), 1);
            int total = 0;
            foreach (var n in r.SelectedAmounts) total += n;
            Assert.AreEqual(3, total, "分配总额必须等于 Amount");
            Assert.AreEqual(2, r.SelectedAmounts.Count, "有两个目标时各分到点（先每目标 1 点，余量追加）");
        }

        public void TestChoiceNumberInputClamps()
        {
            var req = Req(ChoiceRequest.Kind.NumberInput);
            req.NumberMin = 0; req.NumberMax = 3; req.NumberDefault = 9;
            var r = BotBrain.DecideChoice(req, Snap(), 1);
            Assert.AreEqual(3, r.SelectedAmounts[0], "默认值应被钳到最大值");
        }

        public void TestChoiceMulliganKeepsHand()
        {
            var req = Req(ChoiceRequest.Kind.SelectMulligan);
            req.OptionUids.AddRange(new[] { "h1", "h2" });
            var r = BotBrain.DecideChoice(req, Snap(), 1);
            Assert.IsTrue(r.Confirmed, "调度应确认");
            Assert.AreEqual(0, r.SelectedUids.Count, "不换牌＝不选");
        }

        public void TestChoiceNeverConcedes()
        {
            var r = BotBrain.DecideChoice(Req(ChoiceRequest.Kind.Concede), Snap(), 1);
            Assert.IsTrue(r.Cancelled, "永不投降");
        }

        public void TestChoiceSkipsDisabledMode()
        {
            var request = Req(ChoiceRequest.Kind.SelectEffectMode);
            request.OptionLabels.AddRange(new[] { "无合法目标", "可结算" });
            request.OptionDisabled.AddRange(new[] { false, true });

            var result = BotBrain.DecideChoice(request, Snap(), 1);

            Assert.AreEqual(1, result.SelectedIndices.Single(), "无候选的模式不能选");
        }

        public void TestChoicePredictsAffordableCardToTop()
        {
            var request = Req(ChoiceRequest.Kind.Prediction);
            request.OptionUids.AddRange(new[] { "late", "early" });

            var result = BotBrain.DecideChoice(request, Snap(), 1, uid => uid == "late" ? 10 : 2);

            Assert.AreEqual("early", result.SelectedUids.Single(), "把当前能展开的牌留在顶上");
            Assert.AreEqual("late", result.BottomUids.Single(), "暂时打不起的牌置底");
        }

        public void TestChoiceRetainsMandatoryDrawOverOptionalDraw()
        {
            var snapshot = Snap();
            for (int index = 0; index < 3; index++)
                snapshot.Zones.Add(new ZoneCardRef { Uid = $"hidden_{index}", Zone = CardZone.Deck, ZoneOwnerId = 1, IsHidden = true });
            var request = Req(ChoiceRequest.Kind.SelectTriggerOrder);
            request.OptionUids.AddRange(new[] { "same-source", "same-source" });
            request.OptionEffectIds.AddRange(new[] { "optional", "forced" });
            request.OptionForced.AddRange(new[] { false, true });
            request.ForceChoice = true;
            var draw = new EffectData { Actions = { new EffectAction { Verb = ActionVerb.Draw } } };

            var result = BotBrain.DecideChoice(request, snapshot, 1, effectOf: (_, _) => draw);

            Assert.AreEqual(1, result.SelectedIndices.Single(), "预留保底和强制抓牌，只入栈强制触发");
        }

        public void TestChoiceBansCostOfSeenOpponentCard()
        {
            var snapshot = Snap();
            FieldCardOf(snapshot, "seen", 2);
            snapshot.Zones.Single(card => card.Uid == "seen").TemplateUid = "opponent-card";
            var request = Req(ChoiceRequest.Kind.NumberInput);
            request.SourceEffectId = "XG020_2_ChoosePrintedCost";
            request.NumberMax = 10;

            var result = BotBrain.DecideChoice(request, snapshot, 1, uid => uid == "seen" ? 2 : null);

            Assert.AreEqual(2, result.SelectedAmounts.Single(), "禁令封锁已观察到、敌方近期可用的费用档");
        }

        public void TestChoiceUsesTraumaWithoutCountingItAsGuardDamage()
        {
            var snapshot = Snap();
            FieldCardOf(snapshot, "guard", 2, defense: 3);
            FieldCardOf(snapshot, "spirit", 2, defense: 2);
            var spirit = snapshot.Zones.Single(card => card.Uid == "spirit");
            spirit.GrantedKeywords.Add("灵体");
            spirit.MagicDomains.Add(MagicDomain.Star);
            var request = Req(ChoiceRequest.Kind.CombatStrength);
            request.OptionUids.AddRange(new[] { "spirit", "guard" });
            request.GuardAmounts.AddRange(new[] { 0, 2 });
            request.Amount = 4;
            request.TraumaCapacity = 2;

            var result = BotBrain.DecideChoice(request, snapshot, 1, uid => uid == "spirit" ? 5 : 1);

            Assert.AreEqual(2, result.SelectedTraumaAmounts[result.SelectedUids.IndexOf("spirit")], "使用创伤杀死受灵体保护的目标");
            Assert.AreEqual(2, result.SelectedAmounts[result.SelectedUids.IndexOf("guard")], "护卫必须收到两点普通伤害");
            Assert.AreEqual(request.Amount, result.SelectedAmounts.Sum() + result.SelectedTraumaAmounts.Sum(), "总分配守恒");
        }

        // ==================== DecideAction ====================

        public void TestActionMulliganReports()
        {
            var s = Snap(phase: TurnManager.TurnPhase.Mulligan, priority: 0);
            var a = BotBrain.DecideAction(s, 1);
            Assert.IsTrue(a.HasValue, "调度阶段应给出动作");
            Assert.AreEqual(PlayerIntent.Kind.MulliganReport, a.Value.Kind, "调度阶段应上报调度");
        }

        public void TestActionIgnoresWhenNotMyPriority()
        {
            var s = Snap(priority: 2);
            HandCard(s, "h1");
            Assert.IsNull(BotBrain.DecideAction(s, 1), "不是我的优先权不得动作");
        }

        public void TestProjectedQuickPlayCanCounterEnemyStack()
        {
            var snap = Snap(phase: TurnManager.TurnPhase.ActionSecond);
            HandCard(snap, "counter");
            snap.Stack.Add(new StackEntrySnap { SourceUid = "enemy-spell", ControllerId = 2 });
            snap.View.QuickPlayUids.Add("counter");
            snap.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = "counter", TargetUids = { "enemy-spell" } });

            var action = BotBrain.DecideAction(snap, 1, _ => 2,
                playTargetOf: _ => new BotBrain.PlayTargetInfo { RequiresTarget = true, Side = BotBrain.TargetSide.Enemy });

            Assert.AreEqual(PlayerIntent.Kind.PlayCard, action.Value.Kind);
            Assert.AreEqual("enemy-spell", action.Value.Args[2]);

            snap.View.PlayLockedByStack = true;
            action = BotBrain.DecideAction(snap, 1, _ => 2);
            Assert.AreEqual(PlayerIntent.Kind.Pass, action.Value.Kind, "不能响应的堆叠应阻止快速打出");
        }

        public void TestRejectedPlayTargetRetriesSameCardAgainstAnotherTarget()
        {
            var snap = Snap();
            HandCard(snap, "spell");
            snap.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = "spell", TargetUids = { "rejected", "other" } });

            var action = BotBrain.DecideAction(snap, 1, _ => 2, new HashSet<string> { "play:spell@rejected" });

            Assert.AreEqual(PlayerIntent.Kind.PlayCard, action.Value.Kind);
            Assert.AreEqual("other", action.Value.Args[2]);
        }

        public void TestProjectedGraveyardPlayUsesArea()
        {
            var snap = Snap();
            AddArea(snap, "area");
            snap.Zones.Add(new ZoneCardRef { Uid = "reanimate", Zone = CardZone.Graveyard, ZoneOwnerId = 1 });
            snap.View.GraveyardPlayUids.Add("reanimate");

            var action = BotBrain.DecideAction(snap, 1, _ => 2, categoryOf: _ => (int)CardCategory.Character);

            Assert.AreEqual(PlayerIntent.Kind.PlayCard, action.Value.Kind);
            Assert.AreEqual("reanimate", action.Value.Args[0]);
            Assert.AreEqual("area", action.Value.Args[1]);
        }

        public void TestActionPlaysCardWithProjectedTarget()
        {
            var s = Snap();
            HandCard(s, "h1");
            s.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = "h1", TargetUids = new List<string> { "t1", "t2" } });

            var a = BotBrain.DecideAction(s, 1, _ => 1);
            Assert.IsTrue(a.HasValue, "有可打的牌应出牌");
            Assert.AreEqual(PlayerIntent.Kind.PlayCard, a.Value.Kind);
            Assert.AreEqual("h1", a.Value.Args[0], "出的是手牌 h1");
            Assert.AreEqual("t1", a.Value.Args[2], "目标取投影的第一个合法目标");
        }

        /// <summary>
        /// 【目标阵营·增益】**本方**卡：候选里敌方角色排在最前，也必须挑自己的。
        ///
        /// 用户实测（2026-11-06）："事务卡的目标不分敌我" —— 光能盾（防止目标角色受到的伤害）
        /// 被套到敌方角色上，等于白送一张牌。旧实现无条件取 `TargetUids[0]`，
        /// 而候选池是双方的卡（`LegalityProjection` 不按控制者过滤）、按争夺区顺序排。
        /// </summary>
        public void TestActionPicksOwnCharacterForBeneficialSorcery()
        {
            var s = Snap();
            HandCard(s, "shield");
            FieldCardOf(s, "enemyRole", controller: 2);
            FieldCardOf(s, "ownRole", controller: 1);
            s.View.PlayTargets.Add(new PlayTargetSnap
            {
                SourceUid = "shield",
                TargetUids = new List<string> { "enemyRole", "ownRole" },   // 故意把敌方放前面
            });

            var a = BotBrain.DecideAction(s, 1, _ => 1, null, _ => (int)CardCategory.Sorcery, null, null,
                _ => new BotBrain.PlayTargetInfo { RequiresTarget = true, Side = BotBrain.TargetSide.Own });

            Assert.IsTrue(a.HasValue);
            Assert.AreEqual(PlayerIntent.Kind.PlayCard, a.Value.Kind);
            Assert.AreEqual("ownRole", a.Value.Args[2], "增益事务卡必须套自己的角色");
        }

        /// <summary>【目标阵营·去除】对称的另一半：本方角色排在前面，也必须挑敌方的。</summary>
        public void TestActionPicksEnemyCharacterForRemovalSorcery()
        {
            var s = Snap();
            HandCard(s, "murder");
            FieldCardOf(s, "ownRole", controller: 1);
            FieldCardOf(s, "enemyRole", controller: 2);
            s.View.PlayTargets.Add(new PlayTargetSnap
            {
                SourceUid = "murder",
                TargetUids = new List<string> { "ownRole", "enemyRole" },
            });

            var a = BotBrain.DecideAction(s, 1, _ => 1, null, _ => (int)CardCategory.Sorcery, null, null,
                _ => new BotBrain.PlayTargetInfo { RequiresTarget = true, Side = BotBrain.TargetSide.Enemy });

            Assert.IsTrue(a.HasValue);
            Assert.AreEqual(PlayerIntent.Kind.PlayCard, a.Value.Kind);
            Assert.AreEqual("enemyRole", a.Value.Args[2], "去除类事务卡只能打敌方（打自家角色是纯亏损）");
        }

        /// <summary>
        /// 增益卡只剩敌方候选 ⇒ **这张先不打**（不是"凑合打出去"）。
        /// 打出去等于给对手加防，比"留着当建立资产的费用"差得远。
        /// </summary>
        public void TestActionSkipsBeneficialSorceryWhenOnlyEnemyTargets()
        {
            var s = Snap();
            HandCard(s, "shield");
            FieldCardOf(s, "enemyRole", controller: 2);
            s.View.PlayTargets.Add(new PlayTargetSnap
            {
                SourceUid = "shield",
                TargetUids = new List<string> { "enemyRole" },
            });

            var a = BotBrain.DecideAction(s, 1, _ => 1, null, _ => (int)CardCategory.Sorcery, null, null,
                _ => new BotBrain.PlayTargetInfo { RequiresTarget = true, Side = BotBrain.TargetSide.Own });

            Assert.IsTrue(a.HasValue);
            Assert.IsFalse(a.Value.Kind == PlayerIntent.Kind.PlayCard,
                "没有本方候选时不得把增益套给敌方角色");
            Assert.AreEqual(PlayerIntent.Kind.EstablishAsset, a.Value.Kind, "该牌留作建立资产");
        }

        /// <summary>
        /// 候选**一个都没有控制者投影**（精简快照/旧服务端）⇒ 退回旧行为（取第一个），
        /// 不能因为"查不到归属"就把整手增益/去除牌憋死在手里。
        /// </summary>
        public void TestActionFallsBackWhenOwnershipUnknown()
        {
            var s = Snap();
            HandCard(s, "shield");
            // 目标卡不进 Zones ⇒ ControllerId 查不到
            s.View.PlayTargets.Add(new PlayTargetSnap
            {
                SourceUid = "shield",
                TargetUids = new List<string> { "t1" },
            });

            var a = BotBrain.DecideAction(s, 1, _ => 1, null, _ => (int)CardCategory.Sorcery, null, null,
                _ => new BotBrain.PlayTargetInfo { RequiresTarget = true, Side = BotBrain.TargetSide.Own });

            Assert.IsTrue(a.HasValue);
            Assert.AreEqual(PlayerIntent.Kind.PlayCard, a.Value.Kind, "归属未知时维持旧行为");
            Assert.AreEqual("t1", a.Value.Args[2]);
        }

        public void TestActionAttemptsOtherHandCards()        {
            var s = Snap();
            HandCard(s, "h9");   // 不在 PlayTargets 里（无目标/地区目标，尝试后由服务端裁决）
            var a = BotBrain.DecideAction(s, 1, _ => 1);
            Assert.IsTrue(a.HasValue);
            Assert.AreEqual(PlayerIntent.Kind.PlayCard, a.Value.Kind);
            Assert.AreEqual("h9", a.Value.Args[0]);
        }

        /// <summary>
        /// **投影里有条目但目标为空**的手牌，仍然要尝试"无目标打出"。
        ///
        /// 服务端投影给**每一张**手牌都建一条 `PlayTargets`（无目标卡就是 `SourceUid` 有、`TargetUids` 空）。
        /// 旧实现用 `ContainsKey` 当"① 已处理过"的判据 ⇒ 这类牌全被跳过，一张都打不出去，
        /// 表现为"被拒一张之后，手上有 1 费牌也不打，直接让过"（2026-11-06 实局复现）。
        /// </summary>
        public void TestActionPlaysTargetlessCardWithEmptyProjectionEntry()
        {
            var s = Snap();
            HandCard(s, "fire");                                        // 1 费无目标法术
            s.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = "fire" });   // 条目在，但 TargetUids 为空

            var a = BotBrain.DecideAction(s, 1, _ => 1, null, _ => (int)CardCategory.Sorcery);
            Assert.IsTrue(a.HasValue);
            Assert.AreEqual(PlayerIntent.Kind.PlayCard, a.Value.Kind,
                "投影条目存在但无目标 ≠ 这张牌不能打（无目标法术必须继续尝试无目标打出）");
            Assert.AreEqual(1, a.Value.Args.Length, "无目标打出只带 cardUid");
            Assert.AreEqual("fire", a.Value.Args[0]);
        }

        public void TestActionEstablishesAssetWhenCardsBlacklisted()
        {
            var s = Snap();
            HandCard(s, "h2");
            // 把唯一手牌"出牌"拉黑后，应落到"建立资产"
            var excluded = new HashSet<string> { "play:h2" };
            var a = BotBrain.DecideAction(s, 1, _ => 1, excluded);
            Assert.IsTrue(a.HasValue);
            Assert.AreEqual(PlayerIntent.Kind.EstablishAsset, a.Value.Kind, "无可打牌且有次数时应建立资产");
            Assert.AreEqual("h2", a.Value.Args[0]);
        }

        /// <summary>
        /// 建立资产要**先烧贵的牌**：拿最便宜的牌当资产＝把"能打的牌"换成 1 点费用，越换越没牌可打。
        /// </summary>
        public void TestActionEstablishesWorstCardFirst()
        {
            var s = Snap();
            s.Players[0].AvailableMana = 0;   // 一分钱都没有 → 只能建立资产
            HandCard(s, "cheap");             // 1 费
            HandCard(s, "pricey");            // 6 费

            var a = BotBrain.DecideAction(s, 1, uid => uid == "cheap" ? 1 : 6);
            Assert.IsTrue(a.HasValue);
            Assert.AreEqual(PlayerIntent.Kind.EstablishAsset, a.Value.Kind);
            Assert.AreEqual("pricey", a.Value.Args[0], "建立资产应挑最贵的牌，把便宜可打的留在手里");
        }

        public void TestActionPassesWhenNothingToDo()        {
            var s = Snap();
            s.Players[0].EstablishAssetCount = 0;   // 没有建立资产次数
            var a = BotBrain.DecideAction(s, 1);
            Assert.IsTrue(a.HasValue, "我的优先权且无动作时应让过");
            Assert.AreEqual(PlayerIntent.Kind.Pass, a.Value.Kind);
        }

        public void TestActionWaitsDuringPendingChoice()
        {
            var s = Snap();
            HandCard(s, "h1");
            s.PendingInput = Req(ChoiceRequest.Kind.SelectTarget);
            Assert.IsNull(BotBrain.DecideAction(s, 1), "服务端在等决策回包时不应再发意图");
        }

        public void TestActionDoesNothingInAutoAdvancePhase()
        {
            var s = Snap(phase: TurnManager.TurnPhase.EndRecover);
            Assert.IsNull(BotBrain.DecideAction(s, 1), "免让过自动推进阶段不应发动作");
        }

        // ==================== 地区落点（角色/附属打不出牌的根因）====================

        private static void AddArea(GameSnapshot s, string uid)
            => s.AreaCards.Add(new ZoneCardRef { Uid = uid, Zone = CardZone.AreaZone });

        /// <summary>
        /// 【负例守护 · 核心】角色牌的落点是**地区**，服务端投影只给"卡目标"（此处为空）。
        /// 若 Bot 只按卡目标/无目标两种方式打，就永远打不出角色 ⇒ 表现为"只会建立资产"。
        /// 本用例要求：角色必须把地区 UID 填进 `Args[1]`。
        /// </summary>
        public void TestActionPlaysCharacterIntoArea()
        {
            var s = Snap();
            AddArea(s, "area1");
            AddArea(s, "area2");
            HandCard(s, "role1");
            s.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = "role1" });   // 条目存在但无卡目标

            var a = BotBrain.DecideAction(s, 1, _ => 1, null, _ => (int)CardCategory.Character);
            Assert.IsTrue(a.HasValue, "有钱且是角色牌时应尝试打出");
            Assert.AreEqual(PlayerIntent.Kind.PlayCard, a.Value.Kind);
            Assert.AreEqual("role1", a.Value.Args[0], "打的是该手牌");
            Assert.AreEqual("area1", a.Value.Args[1], "角色必须带落点地区（取快照第一个地区）");
        }

        /// <summary>某地区被服务端拒过 ⇒ 换下一个地区，而不是放弃这张牌。</summary>
        public void TestActionSkipsRejectedAreaAndPicksNext()
        {
            var s = Snap();
            AddArea(s, "area1");
            AddArea(s, "area2");
            HandCard(s, "role1");
            var excluded = new HashSet<string> { "play:role1@area1" };

            var a = BotBrain.DecideAction(s, 1, _ => 1, excluded, _ => (int)CardCategory.Character);
            Assert.IsTrue(a.HasValue);
            Assert.AreEqual("area2", a.Value.Args[1], "第一个地区被拒后应换下一个地区");
        }

        /// <summary>
        /// 【负例守护】事务卡的落点**不由地区表达**：不允许把地区 UID 塞进事务卡的 `Args[1]`
        /// （服务端会把它当"目标地区"写成 `TargetAreaId`，静默改变结算落点）。
        /// </summary>
        public void TestActionSorceryDoesNotTakeArea()
        {
            var s = Snap();
            AddArea(s, "area1");
            HandCard(s, "sorc1");

            var a = BotBrain.DecideAction(s, 1, _ => 1, null, _ => (int)CardCategory.Sorcery);
            Assert.IsTrue(a.HasValue);
            Assert.AreEqual(PlayerIntent.Kind.PlayCard, a.Value.Kind);
            Assert.AreEqual(1, a.Value.Args.Length, "事务卡不得带地区/卡目标参数");
        }

        /// <summary>
        /// 没有任何地区可落（快照没下地区）时，角色牌**不许**退化成"无目标打出"——
        /// 那会让服务端把卡移到空地区（卡消失），必须退到建立资产。
        /// </summary>
        public void TestActionCharacterWithoutAnyAreaFallsBackToAsset()
        {
            var s = Snap();
            HandCard(s, "role1");

            var a = BotBrain.DecideAction(s, 1, _ => 1, null, _ => (int)CardCategory.Character);
            Assert.IsTrue(a.HasValue);
            Assert.AreEqual(PlayerIntent.Kind.EstablishAsset, a.Value.Kind,
                "没有地区可落时角色不应无目标硬打，应改为建立资产");
        }

        // ==================== 行动步骤归属（2026-11-06 实测缺陷的哨兵）====================
        /// <summary>
        /// **后手在先手行动步骤（`ActionFirst`）里不能出牌**——只能建立资产 / 发动快速能力 / 让过。
        ///
        /// 这是"人机只会建立资产"的真实根因（不是缺卡）：服务端 `CanEnterBasicActionMask` 要求
        /// 「先手→ActionFirst，后手→ActionSecond」，而 `EstablishAsset` 只要求"处于行动阶段"。
        /// 于是后手在 `ActionFirst` 拿到优先权时，**出牌必被拒、建立资产一定成功**；
        /// 旧 Bot 不知道这条，会把每张手牌挨个撞一遍，整局退化成"只会建立资产"。
        /// </summary>
        public void TestActionSecondPlayerDoesNotPlayDuringFirstPlayerStep()
        {
            var s = Snap(phase: TurnManager.TurnPhase.ActionFirst, priority: 2);
            AddArea(s, "areaA");
            HandCard(s, "role1", seat: 2);
            s.Players[1].EstablishAssetCount = 1;

            var a = BotBrain.DecideAction(s, 2, _ => 1, null, _ => (int)CardCategory.Character,
                null, _ => 1);
            Assert.IsTrue(a.HasValue);
            Assert.AreEqual(PlayerIntent.Kind.EstablishAsset, a.Value.Kind,
                "后手在先手行动步骤里出牌必被服务端拒绝，应直接走建立资产（而不是白撞一次）");
        }

        /// <summary>
        /// 后手在自己的行动步骤（`ActionSecond`）里必须能正常出牌——
        /// 与上一条成对：证明"跳过出牌"只在错误的步骤生效，不是永久禁用出牌。
        /// </summary>
        public void TestActionSecondPlayerPlaysDuringOwnStep()
        {
            var s = Snap(phase: TurnManager.TurnPhase.ActionSecond, priority: 2);
            AddArea(s, "areaA");
            HandCard(s, "role1", seat: 2);

            var a = BotBrain.DecideAction(s, 2, _ => 1, null, _ => (int)CardCategory.Character,
                null, _ => 1);
            Assert.IsTrue(a.HasValue);
            Assert.AreEqual(PlayerIntent.Kind.PlayCard, a.Value.Kind,
                "后手在自己的行动步骤里应正常打出角色");
            Assert.AreEqual("areaA", a.Value.Args[1], "角色落点必须是地区");
        }

        /// <summary>
        /// **堆叠非空时不出牌**：`CanEnterBasicActionMask` 第 ① 条要求堆叠空，
        /// 角色/默认事务卡（A 档）在堆叠非空时打出必被拒（2026-11-06 冒烟里连撞两次）。
        /// 响应卡（C 档）虽可插队，但投影不下发"这张是不是响应卡" ⇒ MVP 一律不插队，等结算。
        /// </summary>
        public void TestActionDoesNotPlayWhileStackIsBusy()
        {
            var s = Snap();
            AddArea(s, "areaA");
            HandCard(s, "role1");
            s.Stack.Add(new StackEntrySnap());   // 堆叠上还有一条没结算

            var a = BotBrain.DecideAction(s, 1, _ => 1, null, _ => (int)CardCategory.Character,
                null, _ => 1);
            Assert.IsTrue(a.HasValue);
            Assert.IsFalse(a.Value.Kind == PlayerIntent.Kind.PlayCard,
                "堆叠非空时出牌必被服务端拒绝（A 档要求堆叠空），不应白撞");
        }

        // ==================== 打出目标的形态（"没目标也能打出去"的哨兵）====================

        /// <summary>
        /// 【负例守护 · 核心】**需要目标却没有任何合法候选的事务卡，不许裸打**。
        ///
        /// 服务端投影对每张手牌都建 `PlayTargets` 条目，需要目标而此刻无候选时 `TargetUids` 也是空；
        /// 而 `TurnManager.PlayCard` 的通用目标拦截是 else-if 链——**没给目标就整段跳过**，
        /// 于是裸打会被接受：卡进堆叠、结算时目标缺失、效果白丢（用户实测症状：
        /// "BOT 可以在没有目标的情况下打出需要目标的事务"）。
        /// </summary>
        public void TestActionDoesNotBarePlayTargetRequiringCard()
        {
            var s = Snap();
            HandCard(s, "dmg");                                                   // 2 费"对一个角色造成伤害"
            s.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = "dmg" });      // 条目在，但一个候选都没有

            var a = BotBrain.DecideAction(s, 1, _ => 2, null, _ => (int)CardCategory.Sorcery, null, null,
                _ => new BotBrain.PlayTargetInfo { RequiresTarget = true });

            Assert.IsTrue(a.HasValue);
            Assert.IsFalse(a.Value.Kind == PlayerIntent.Kind.PlayCard,
                "需要目标却没有候选时裸打会被服务端接受但效果空转（白烧一张牌）⇒ 不许打");
            Assert.AreEqual(PlayerIntent.Kind.EstablishAsset, a.Value.Kind,
                "打不出去就退到建立资产（这张牌正好当费用来源），而不是白撞");
        }

        /// <summary>
        /// 与上一条成对：**本来就不需要目标**的牌（抓牌/弃牌类）必须继续裸打，
        /// 证明上一条挡的是"假无目标"而不是把无目标卡一起禁了。
        /// </summary>
        public void TestActionStillBarePlaysTargetlessCard()
        {
            var s = Snap();
            HandCard(s, "draw2");
            s.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = "draw2" });

            var a = BotBrain.DecideAction(s, 1, _ => 1, null, _ => (int)CardCategory.Sorcery, null, null,
                _ => new BotBrain.PlayTargetInfo { RequiresTarget = false });

            Assert.IsTrue(a.HasValue);
            Assert.AreEqual(PlayerIntent.Kind.PlayCard, a.Value.Kind, "无目标卡必须继续裸打");
            Assert.AreEqual(1, a.Value.Args.Length, "无目标打出只带 cardUid");
        }

        /// <summary>
        /// 服务端接管"打出前选择"的卡（多目标槽 / 选择一项 / 只要玩家目标）：
        /// `RequiresTarget` 也是真，但**裸打是对的**（服务端会回环收目标），不得被误挡。
        /// </summary>
        public void TestActionBarePlaysServerDrivenCard()
        {
            var s = Snap();
            HandCard(s, "multi");
            s.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = "multi" });

            var a = BotBrain.DecideAction(s, 1, _ => 3, null, _ => (int)CardCategory.Sorcery, null, null,
                _ => new BotBrain.PlayTargetInfo { RequiresTarget = true, ServerDriven = true });

            Assert.IsTrue(a.HasValue);
            Assert.AreEqual(PlayerIntent.Kind.PlayCard, a.Value.Kind,
                "服务端接管的卡必须裸打（目标由服务端逐槽/选模式后回环收集）");
            Assert.AreEqual(1, a.Value.Args.Length);
        }

        /// <summary>
        /// "选择目标地区"的**事务卡**（`TargetRules` 只声明 Area）也得把地区填进 `Args[1]`：
        /// 原来只有角色/附属走地区路，这类事务卡会掉到"裸打"分支 ⇒ 地区目标丢失。
        /// </summary>
        public void TestActionPlaysAreaOnlySorceryIntoArea()
        {
            var s = Snap();
            AddArea(s, "area1");
            AddArea(s, "area2");
            HandCard(s, "quell");
            s.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = "quell" });     // 投影不给卡目标

            var a = BotBrain.DecideAction(s, 1, _ => 2, null, _ => (int)CardCategory.Sorcery, null, null,
                _ => new BotBrain.PlayTargetInfo { RequiresTarget = true, AreaOnly = true });

            Assert.IsTrue(a.HasValue);
            Assert.AreEqual(PlayerIntent.Kind.PlayCard, a.Value.Kind, "只缺目标 → 自己填地区后打出");
            Assert.AreEqual("area1", a.Value.Args[1], "地区目标必须填进 Args[1]");
        }

        /// <summary>
        /// 【目标阵营·地区版】去除类事务卡（"选择目标地区，把该地区上的…"）该挑**敌方势力最厚**的地区。
        ///
        /// 落点打分原本是给**角色进场**用的（我方越厚越值得加人，见 `OrderAreasForLanding` 的注释），
        /// 事务卡正好反着来 —— 敌人越密越值得打。旧实现两者共用一套打分，于是"慈悲"这类卡
        /// 会优先砸在自己人堆里（用户 2026-11-06 的同一类抱怨："目标不分敌我"）。
        /// </summary>
        public void TestActionAreaSorceryPrefersEnemyDenseArea()
        {
            var s = Snap();
            AddArea(s, "area1");
            AddArea(s, "area2");
            s.AreaMarks.Add(new AreaMarkSnap { AreaUid = "area1", P1 = 0, P2 = 0 });   // 空地区
            s.AreaMarks.Add(new AreaMarkSnap { AreaUid = "area2", P1 = 0, P2 = 4 });   // 敌方厚（4 个势力标志）
            s.AreaMarks.Add(new AreaMarkSnap { AreaUid = "won-area", P2 = 20 });        // 已离场，不是有效落点
            HandCard(s, "quell");
            s.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = "quell" });

            var a = BotBrain.DecideAction(s, 1, _ => 2, null, _ => (int)CardCategory.Sorcery, null, null,
                _ => new BotBrain.PlayTargetInfo
                {
                    RequiresTarget = true, AreaOnly = true, Side = BotBrain.TargetSide.Enemy,
                });

            Assert.IsTrue(a.HasValue);
            Assert.AreEqual(PlayerIntent.Kind.PlayCard, a.Value.Kind);
            Assert.AreEqual("area2", a.Value.Args[1], "去除类事务卡应打在敌方势力最厚的地方");
        }

        /// <summary>
        /// 与上一条成对：阵营为 `Any`（角色进场 / 增益类地区卡）时**仍是旧口径**（我方最厚的地区），
        /// 证明翻转只由 `Side` 驱动，不是把落点打分整体改了。
        /// </summary>
        public void TestActionAreaChoiceKeepsOwnDenseAreaWhenSideIsAny()
        {
            var s = Snap();
            AddArea(s, "area1");
            AddArea(s, "area2");
            s.AreaMarks.Add(new AreaMarkSnap { AreaUid = "area1", P1 = 0, P2 = 0 });
            s.AreaMarks.Add(new AreaMarkSnap { AreaUid = "area2", P1 = 0, P2 = 4 });
            HandCard(s, "role");
            s.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = "role" });

            var a = BotBrain.DecideAction(s, 1, _ => 2, null, _ => (int)CardCategory.Character);

            Assert.IsTrue(a.HasValue);
            Assert.AreEqual(PlayerIntent.Kind.PlayCard, a.Value.Kind);
            Assert.AreEqual("area1", a.Value.Args[1], "角色进场仍按我方势力最厚择地（旧口径不变）");
        }

        /// <summary>
        /// 没给"目标形态"信息时保持旧行为（不筛）：纯逻辑用例与缺模板场景都不应因新判据而退化。
        /// </summary>
        public void TestActionWithoutShapeInfoKeepsBarePlay()
        {
            var s = Snap();
            HandCard(s, "h7");
            var a = BotBrain.DecideAction(s, 1, _ => 1, null, _ => (int)CardCategory.Sorcery);
            Assert.IsTrue(a.HasValue);
            Assert.AreEqual(PlayerIntent.Kind.PlayCard, a.Value.Kind, "无形态信息时不得凭空拦截");
        }

        // ==================== "打出去什么都不会发生"的废牌 ====================

        /// <summary>
        /// 【负例守护】**没有任何已实现效果的事务卡，不许打**。
        ///
        /// 服务端不会拒（没有目标规则要校验），卡照样进堆叠、结算时一条效果都没有、直接进墓地 ——
        /// 用户实测症状："会打出完全没效果的事务卡"（山火 / 安宁 / 破除，BQ·LC 包尚未实现）。
        /// 处置＝永远不打，留作建立资产的费用来源。
        /// </summary>
        public void TestActionSkipsEffectlessSorcery()
        {
            var s = Snap();
            HandCard(s, "shell");                                            // 只有卡面文本、没有效果
            s.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = "shell" });

            var a = BotBrain.DecideAction(s, 1, _ => 1, null, _ => (int)CardCategory.Sorcery, null, null,
                _ => new BotBrain.PlayTargetInfo { Effectless = true });

            Assert.IsTrue(a.HasValue);
            Assert.IsFalse(a.Value.Kind == PlayerIntent.Kind.PlayCard,
                "打出去一条效果都没有 ⇒ 白烧一张牌，必须在决策层就挡掉（不是靠服务端拒绝）");
        }

        /// <summary>
        /// 与上一条成对：**有实现效果**的无目标事务卡必须继续裸打，
        /// 证明上一条挡的是"没有效果"而不是把无目标法术一起禁了。
        /// </summary>
        public void TestActionPlaysSorceryThatHasEffect()
        {
            var s = Snap();
            HandCard(s, "draw2");
            s.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = "draw2" });

            var a = BotBrain.DecideAction(s, 1, _ => 1, null, _ => (int)CardCategory.Sorcery, null, null,
                _ => new BotBrain.PlayTargetInfo { Effectless = false });

            Assert.IsTrue(a.HasValue);
            Assert.AreEqual(PlayerIntent.Kind.PlayCard, a.Value.Kind, "有效果的无目标法术必须继续打");
        }

        /// <summary>
        /// 废牌要**优先**当建立资产的费用来源：它只剩费用价值，
        /// 拿一张"还能打"的贵牌去换费用是净亏损（旧实现只按费用从贵到便宜烧）。
        /// </summary>
        public void TestActionBurnsEffectlessCardAsAssetFirst()
        {
            var s = Snap();
            s.Players[0].AvailableMana = 0;                  // 付不起任何费用 ⇒ 只能建资产/让过
            HandCard(s, "shell");                            // 1 费废牌
            HandCard(s, "bomb");                             // 5 费有效牌（更能打）

            var a = BotBrain.DecideAction(s, 1,
                uid => uid == "bomb" ? 5 : 1, null,
                _ => (int)CardCategory.Sorcery, null, null,
                uid => new BotBrain.PlayTargetInfo { Effectless = uid == "shell" });

            Assert.IsTrue(a.HasValue);
            Assert.AreEqual(PlayerIntent.Kind.EstablishAsset, a.Value.Kind);
            Assert.AreEqual("shell", a.Value.Args[0],
                "废牌没有别的用处 ⇒ 先烧它，别把能打的贵牌换成费用");
        }

        // ==================== 能力发动（UWM bot-policy.mjs:890 的同构物）====================

        private static void AddAbility(GameSnapshot s, string uid, string effectId,
            bool activatable = true, bool needsSelection = false)
            => s.View.ActivationAbilities.Add(new ActivationAbilitySnap
            {
                SourceUid = uid,
                EffectId = effectId,
                Activatable = activatable,
                NeedsSelection = needsSelection,
            });

        /// <summary>
        /// 服务端投影说"可发动" ⇒ Bot 就该发（旧实现完全不看投影，场上能力一条都不用）。
        /// 优先级：出牌 → 能力 → 建立资产 ⇒ 手里没牌可打时先发动能力，不是直接建资产。
        /// </summary>
        public void TestActionActivatesReadyAbility()
        {
            var s = Snap();
            s.Players[0].EstablishAssetCount = 1;   // 还有资产次数，但能力应当优先
            HandCard(s, "role1");
            AddAbility(s, "onfield1", "eff1");

            // 手上那张角色打不出去（无地区）⇒ 落到能力分支
            var a = BotBrain.DecideAction(s, 1, _ => 1, null, _ => (int)CardCategory.Character);
            Assert.IsTrue(a.HasValue);
            Assert.AreEqual(PlayerIntent.Kind.ActivateAbility, a.Value.Kind,
                "投影有可发动的能力时应发动能力，而不是先建立资产");
            Assert.AreEqual("onfield1", a.Value.Args[0], "Args[0]＝来源卡 UID");
            Assert.AreEqual("eff1", a.Value.Args[1], "Args[1]＝EffectId");
            Assert.AreEqual(2, a.Value.Args.Length, "无需目标时不带第三个参数");
        }

        /// <summary>需要选目标的能力：把投影给的第一个合法目标填进 `Args[2]`。</summary>
        public void TestActionAbilityTakesProjectedTarget()
        {
            var s = Snap();
            s.Players[0].EstablishAssetCount = 0;
            AddAbility(s, "onfield1", "eff1", needsSelection: true);
            s.View.AbilityTargets.Add(new AbilityTargetSnap
            {
                SourceUid = "onfield1",
                EffectId = "eff1",
                TargetUids = new List<string> { "victim1", "victim2" },
            });

            var a = BotBrain.DecideAction(s, 1);
            Assert.IsTrue(a.HasValue);
            Assert.AreEqual(PlayerIntent.Kind.ActivateAbility, a.Value.Kind);
            Assert.AreEqual("victim1", a.Value.Args[2], "目标取投影第一个合法目标");
        }

        /// <summary>
        /// 【负例守护】需要目标但投影**没有候选** ⇒ 不许发（发出去必被拒，白烧黑名单）。
        /// </summary>
        public void TestActionAbilityWithoutCandidateIsSkipped()
        {
            var s = Snap();
            s.Players[0].EstablishAssetCount = 0;
            AddAbility(s, "onfield1", "eff1", needsSelection: true);   // 没有 AbilityTargets 条目

            var a = BotBrain.DecideAction(s, 1);
            Assert.IsTrue(a.HasValue);
            Assert.AreEqual(PlayerIntent.Kind.Pass, a.Value.Kind,
                "需要目标却没有候选的能力不得盲发，应让过");
        }

        /// <summary>
        /// 【负例守护】服务端说"不可发动"（费用不足/次数用尽/时机不对/代价候选不足）⇒ 不许发。
        /// </summary>
        public void TestActionSkipsInactiveAbility()
        {
            var s = Snap();
            s.Players[0].EstablishAssetCount = 0;
            AddAbility(s, "onfield1", "eff1", activatable: false);

            var a = BotBrain.DecideAction(s, 1);
            Assert.IsTrue(a.HasValue);
            Assert.AreEqual(PlayerIntent.Kind.Pass, a.Value.Kind, "投影标记不可发动时不得发");
        }

        /// <summary>
        /// 【负例守护】调用方的安全筛说不安全（带牺牲/牌作代价）⇒ 跳过，哪怕服务端说合法。
        /// 这道筛是"别拿真卡去换一个没评估过的收益"的唯一防线。
        /// </summary>
        public void TestActionRespectsAbilitySafetyFilter()
        {
            var s = Snap();
            s.Players[0].EstablishAssetCount = 0;
            AddAbility(s, "onfield1", "eff1");

            var a = BotBrain.DecideAction(s, 1, null, null, null, (uid, eff) => false);
            Assert.IsTrue(a.HasValue);
            Assert.AreEqual(PlayerIntent.Kind.Pass, a.Value.Kind,
                "安全筛拒绝的能力不得发动（否则会拿角色/手牌当代价）");
        }

        /// <summary>被服务端拒过的能力（同一条）下一轮不再试，改让过。</summary>
        public void TestActionSkipsBlacklistedAbility()
        {
            var s = Snap();
            s.Players[0].EstablishAssetCount = 0;
            AddAbility(s, "onfield1", "eff1");
            var excluded = new HashSet<string> { "act:onfield1:eff1" };

            var a = BotBrain.DecideAction(s, 1, null, excluded);
            Assert.IsTrue(a.HasValue);
            Assert.AreEqual(PlayerIntent.Kind.Pass, a.Value.Kind);
        }

        // ==================== 地区落点排序（UWM districtScore 的两条核心）====================

        /// <summary>
        /// 落点不取"快照第一个地区"，而是取**这一张就能把势力翻过来**的地区
        /// （UWM `bot-policy.mjs:365`：`star &lt;= theirStar &amp;&amp; star + gainStar &gt; theirStar`）。
        /// 已领先 2 点以上的地区要被扣分（别把兵力堆在稳赢的地区）。
        /// </summary>
        public void TestActionLandsAreaWhereItCanFlip()
        {
            var s = Snap();
            AddArea(s, "areaA");   // 我方 3 : 对方 0 —— 已经领先 3，别再堆
            AddArea(s, "areaB");   // 我方 0 : 对方 1 —— 这张 2 势力下去就翻
            s.AreaMarks.Add(new AreaMarkSnap { AreaUid = "areaA", P1 = 3, P2 = 0 });
            s.AreaMarks.Add(new AreaMarkSnap { AreaUid = "areaB", P1 = 0, P2 = 1 });
            HandCard(s, "role1");

            var a = BotBrain.DecideAction(s, 1, _ => 1, null, _ => (int)CardCategory.Character, null,
                _ => 2);   // 该角色 2 势力 ⇒ 落在 areaB 就是 2 : 1，直接反超
            Assert.IsTrue(a.HasValue);
            Assert.AreEqual(PlayerIntent.Kind.PlayCard, a.Value.Kind);
            Assert.AreEqual("areaB", a.Value.Args[1],
                "应落到能翻盘的地区（我 0 对 1、本卡 2 势力），而不是已经领先 3 点的地区");
        }

        /// <summary>没有下发势力标记（`AreaMarks` 空）时保持快照顺序，不得抛错也不得乱序。</summary>
        public void TestActionLandingKeepsSnapshotOrderWithoutMarks()
        {
            var s = Snap();
            AddArea(s, "area1");
            AddArea(s, "area2");
            HandCard(s, "role1");

            var a = BotBrain.DecideAction(s, 1, _ => 1, null, _ => (int)CardCategory.Character);
            Assert.IsTrue(a.HasValue);
            Assert.AreEqual("area1", a.Value.Args[1], "没有标记投影时按快照顺序取第一个");
        }

        // ==================== 战斗伤害分配（UWM damage() 的同构物，方向相反）====================

        private static void FieldCard(GameSnapshot s, string uid, int defense, int damage = 0)
            => s.Zones.Add(new ZoneCardRef
            {
                Uid = uid,
                Zone = CardZone.AreaZone,
                ZoneDetailId = "area1",
                CurrentDefense = defense,
                Damage = damage,
            });

        /// <summary>场上卡（带**控制者**）：阵营判据读的就是 `ZoneCardRef.ControllerId`。</summary>
        private static void FieldCardOf(GameSnapshot s, string uid, int controller, int defense = 2)
            => s.Zones.Add(new ZoneCardRef
            {
                Uid = uid,
                Zone = CardZone.AreaZone,
                ZoneDetailId = "area1",
                ControllerId = controller,
                CurrentDefense = defense,
            });

        /// <summary>
        /// 【核心】伤害要**集中打死对方最值钱的卡**，不是每张各 1 点（旧实现一个都打不死）。
        /// 候选是**败方**的卡（`CombatManager` 把请求推给胜者）⇒ 按"价值/剩余生命"降序。
        /// </summary>
        public void TestChoiceCombatStrengthKillsMostValuableFirst()
        {
            var s = Snap();
            FieldCard(s, "threat", defense: 5, damage: 0);   // 6 费 5 血
            FieldCard(s, "chaff", defense: 1, damage: 0);    // 1 费 1 血

            var req = Req(ChoiceRequest.Kind.CombatStrength);
            req.Amount = 5;
            req.OptionUids.AddRange(new[] { "chaff", "threat" });   // 故意把杂兵放前面

            var r = BotBrain.DecideChoice(req, s, 1, uid => uid == "threat" ? 6 : 1);
            Assert.AreEqual(1, r.SelectedUids.Count, "5 点伤害正好打死 5 血的威胁，不必分摊");
            Assert.AreEqual("threat", r.SelectedUids[0], "应先杀价值/生命比最高的威胁");
            Assert.AreEqual(5, r.SelectedAmounts[0], "补足致命伤害");
        }

        /// <summary>
        /// 余量不足一击致死时**不浪费**：先把能打死的打死，剩下的倒给比值最高的那个（打成残血也是收益）。
        /// </summary>
        public void TestChoiceCombatStrengthDoesNotWasteOnUnkillable()
        {
            var s = Snap();
            FieldCard(s, "big", defense: 5);   // 6 费 5 血
            FieldCard(s, "small", defense: 2); // 2 费 2 血

            var req = Req(ChoiceRequest.Kind.CombatStrength);
            req.Amount = 3;
            req.OptionUids.AddRange(new[] { "big", "small" });

            var r = BotBrain.DecideChoice(req, s, 1, uid => uid == "big" ? 6 : 2);
            int total = 0;
            var byUid = new Dictionary<string, int>();
            for (int i = 0; i < r.SelectedUids.Count; i++)
            {
                total += r.SelectedAmounts[i];
                byUid[r.SelectedUids[i]] = r.SelectedAmounts[i];
            }
            Assert.AreEqual(3, total, "分配总额必须等于 Amount（伤害不能流失）");
            Assert.AreEqual(2, r.SelectedUids.Count, "先杀小兵、余量倒给大目标");
            byUid.TryGetValue("small", out int smallGot);
            byUid.TryGetValue("big", out int bigGot);
            Assert.AreEqual(2, smallGot, "能一击致死的小兵补足 2 点（不能因为大目标更值钱就把伤害全压在打不死的目标上）");
            Assert.AreEqual(1, bigGot, "余下 1 点倒给威胁，打成残血");
        }

        /// <summary>快照没有该卡的生命投影（未下发）时不得崩，也不得把伤害全丢掉。</summary>
        public void TestChoiceCombatStrengthHandlesMissingProjection()
        {
            var req = Req(ChoiceRequest.Kind.CombatStrength);
            req.Amount = 3;
            req.OptionUids.AddRange(new[] { "a", "b" });

            var r = BotBrain.DecideChoice(req, Snap(), 1);
            int total = 0;
            foreach (var n in r.SelectedAmounts) total += n;
            Assert.AreEqual(3, total, "缺投影时总额仍须等于 Amount");
            Assert.IsTrue(r.SelectedUids.Count > 0, "至少落在一个目标上");
        }
    }
}
