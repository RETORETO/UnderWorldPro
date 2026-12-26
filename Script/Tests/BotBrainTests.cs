using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.IO;
using Script.Manager;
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

        public void TestNeuralViewMasksPrivateCardsAndChecksWindow()
        {
            var s = Snap();
            s.View.ViewerPlayerId = 1;
            var rival = HandCard(s, "private-hand", 2);
            var top = HandCard(s, "private-top");
            top.Zone = CardZone.Deck;
            var covert = HandCard(s, "field", 2);
            covert.Zone = CardZone.AreaZone;
            covert.ControllerId = 2;
            covert.IsCovert = true;
            var secret = new StackEntrySnap { FaceDown = true };
            s.Stack.Add(secret);
            string Frame() => BotNeuralTrace.Encode(s, 1, 0, false);
            var before = Frame();
            Assert.IsTrue(!before.Contains("private-"));
            rival.TemplateUid = top.TemplateUid = covert.TemplateUid = secret.SourceTemplateUid = "secret";
            covert.CurrentPower = 99;
            Assert.AreEqual(before, Frame());
            foreach (bool wrongViewer in new[] { false, true })
            {
                s.PriorityPlayerId = wrongViewer ? 1 : 2;
                s.View.ViewerPlayerId = wrongViewer ? 2 : 1;
                bool refused = false;
                try { Frame(); }
                catch (System.IO.InvalidDataException) { refused = true; }
                Assert.IsTrue(refused);
            }
        }

        public void TestRegionRewardUsesBothProjectedHandsAndProtectsEmptyLibrary()
        {
            Cards.Effects.AllEffects.RegisterAll();
            var snap = Snap(phase: TurnManager.TurnPhase.EndCleanup);
            snap.AreaCards.Add(new ZoneCardRef { Uid = "shanghai", TemplateUid = "DQ008_shanghai" });
            snap.View.ViewerPlayerId = 1;
            for (int i = 0; i < 7; i++) HandCard(snap, "mine" + i);
            HandCard(snap, "foe", 2);
            for (int i = 0; i < 20; i++)
                snap.Zones.Add(new ZoneCardRef { Uid = "deck" + i, Zone = CardZone.Deck, ZoneOwnerId = i < 10 ? 1 : 2 });
            var request = Req(ChoiceRequest.Kind.SelectEffectMode);
            request.SourceUid = "shanghai";
            request.SourceEffectId = "DQ008_A_WinTriggerChooseOne";
            request.OptionLabels.AddRange(new[] { "draw", "discard" });
            int Mode() => BotBrain.DecideChoice(request, snap, 1).SelectedIndices.Single();
            Assert.AreEqual(1, Mode());
            snap.Zones.RemoveAll(card => card.Zone == CardZone.Hand && card.ZoneOwnerId == 1);
            for (int i = 0; i < 6; i++) HandCard(snap, "foe-extra" + i, 2);
            Assert.AreEqual(0, Mode());
            snap.Zones.RemoveAll(card => card.Zone == CardZone.Deck && card.ZoneOwnerId == 1);
            Assert.AreEqual(1, Mode());
        }

        public void TestSharedWindowBudgetCannotUseSameSourceWindowOrPrivilegeTwice()
        {
            var options = new BotTactics.WindowSpend[]
            {
                new("shield", "battle:a", 2, 14),
                new("shield", "battle:b", 2, 13),
                new("other", "battle:a", 1, 9),
                new("counter", "stack", 2, 11),
                new("tie-a", "power:a", 1, 22, true),
                new("tie-b", "power:b", 1, 19, true),
            };
            Assert.AreEqual(new BotTactics.WindowBudget(4, 44), BotTactics.PlanWindowBudget(options, 4, 1));
            Assert.AreEqual(new BotTactics.WindowBudget(3, 36), BotTactics.PlanWindowBudget(options, 3, 1));
        }

        public void TestSharedBudgetCannotRecoverAndReattachTheSamePayload()
        {
            var options = new[]
            {
                new BotTactics.WindowSpend("restore", "next:recovery", 2, 14, Payload: "grave"),
                new BotTactics.WindowSpend("return", "next:attach", 1, 12, Payload: "grave"),
                new BotTactics.WindowSpend("response", "next:response", 1, 7),
            };
            Assert.AreEqual(new BotTactics.WindowBudget(3, 21), BotTactics.PlanWindowBudget(options, 4));
        }

        public void TestStackTimingFindsADeclaredAlternativeAtAnIntermediateBoundary()
        {
            var snap = Snap();
            FieldCardOf(snap, "current", 2);
            FieldCardOf(snap, "alternative", 2);
            snap.Zones[^1].IsTapped = true;
            snap.Zones[^1].CurrentPower = 6;
            snap.Stack.AddRange(new[] { BoardChange(ActionVerb.Tap, "alternative"), BoardChange(ActionVerb.Untap, "alternative") });
            var tap = new EffectData { Actions = { new EffectAction { Verb = ActionVerb.Tap, Args = { "目标" } } } };
            var tactics = new BotTactics(snap, 1);
            Assert.IsTrue(tactics.FastRemovalTiming("current", "source", tap, false, new[] { "current", "alternative" }) < 0);
            Assert.AreEqual(0.0, tactics.FastRemovalTiming("current", "source", tap, false, new[] { "current" }));
            snap.Stack.Reverse();
            Assert.IsTrue(new BotTactics(snap, 1).FastRemovalTiming("current", "source", tap, false,
                new[] { "current", "alternative" }) < 0);
        }

        public void TestStackTimingWaitsForAPublicArrivalWithoutDeclaringItEarly()
        {
            var snap = Snap();
            AddArea(snap, "area1");
            FieldCardOf(snap, "current", 2);
            var entrant = new PlayerCardData { UID = "probe_arrival_tail", CategoryFlag = CardCategory.Character,
                Strength = 8, Defense = 3, Power = 8 };
            CardTemplateLookup.RegisterTemplate(entrant);
            snap.Stack.Add(new StackEntrySnap { SourceUid = "arriving", SourceTemplateUid = entrant.UID,
                OwnerId = 2, ControllerId = 2, BoardArrival = new StackArrivalSnap("area1", null, false, false) });
            var tap = new EffectData { Target = new TargetSpec { Kind = TargetKind.Character },
                Actions = { new EffectAction { Verb = ActionVerb.Tap, Args = { "目标" } } } };
            double Score() => new BotTactics(snap, 1).FastRemovalTiming("current", "spell", tap, false, new[] { "current" });
            Assert.IsTrue(Score() < 0);
            snap.Stack[0].FaceDown = true;
            Assert.AreEqual(0.0, Score());
            snap.Stack[0].FaceDown = false;
            tap.Target.AdjacentToSourceArea = true;
            Assert.AreEqual(0.0, Score());
            Assert.AreEqual(0.0, new BotTactics(snap, 1).FastRemovalTiming("arriving", "spell", tap, false));
        }

        public void TestVisibleTargetProtectionChangesTheRemovalScore()
        {
            var snap = Snap();
            AddArea(snap, "area1");
            var vampire = new PlayerCardData { UID = "probe_vampire_tail", CategoryFlag = CardCategory.Character,
                SubCategories = { "吸血鬼" } };
            CardTemplateLookup.RegisterTemplate(vampire);
            FieldCardOf(snap, "target", 2);
            snap.Zones[^1].TemplateUid = vampire.UID;
            FieldCardOf(snap, "watcher", 2);
            snap.Zones[^1].TemplateUid = "BQ034_wuyumisheng";
            snap.Zones.Add(new ZoneCardRef { Uid = "payment", Zone = CardZone.AttachedZone, IsAttached = true,
                AttachedToUid = "target", ControllerId = 2, TemplateUid = "BH058_xianxue" });
            HandCard(snap, "answer");
            var tactics = new BotTactics(snap, 1);
            Assert.IsTrue(tactics.TargetTriggerCost("target", "answer", true, 1) > 30);
            Assert.AreEqual(0.0, tactics.TargetTriggerCost("target", "answer", false, 1));
            snap.Zones[^2].IsHidden = true;
            Assert.AreEqual(0.0, new BotTactics(snap, 1).TargetTriggerCost("target", "answer", true, 1));
        }

        public void TestEndHandForecastBudgetsGuaranteedRefillWithTheCast()
        {
            var snap = Snap();
            AddArea(snap, "area1");
            snap.Players[0].EstablishAssetCount = 0;
            var spell = new PlayerCardData { UID = "test_tail_refill", CategoryFlag = CardCategory.Sorcery, Cost = 1,
                EffectDataList = { new EffectData { Timing = EffectTiming.OnSorceryCast,
                    Actions = { new EffectAction { Verb = ActionVerb.Draw, Args = { "2", "自己" } } } } } };
            Script.IO.CardTemplateLookup.RegisterTemplate(spell);
            HandCard(snap, "spell").TemplateUid = spell.UID;
            for (int i = 0; i < 6; i++)
                snap.Zones.Add(new ZoneCardRef { Uid = "deck" + i, Zone = CardZone.Deck, ZoneOwnerId = 1 });
            Assert.AreEqual(2, new BotTactics(snap, 1).EndHandForecast(1).Projected);
            snap.Players[0].DrawEffectsBlocked = true;
            Assert.AreEqual(1, new BotTactics(snap, 1).EndHandForecast(1).Projected);
        }

        public void TestEndHandForecastRecomputesInvestigationAfterANonTargetingSweep()
        {
            var snap = Snap(phase: TurnManager.TurnPhase.PreCombat);
            AddArea(snap, "area1");
            snap.CombatAreaNo = 1;
            FieldCardOf(snap, "investigator", 1);
            snap.Zones[^1].CurrentInvestigation = 2;
            snap.Zones[^1].HasGuard = true;
            snap.Zones.Add(new ZoneCardRef { Uid = "draw", Zone = CardZone.Deck, ZoneOwnerId = 1 });
            int Forecast() => new BotTactics(snap, 1).EndHandForecast(1).Projected;
            Assert.AreEqual(1, Forecast());
            snap.Stack.Add(new StackEntrySnap { ControllerId = 2, SourceUid = "sweep",
                BoardSteps = new() { new(new StackBoardChangeSnap(ActionVerb.Tap, null, null, false, false)
                {
                    Sweep = new StackSweepSnap("area1", TargetKind.Character, TargetKind.None, -1, false, false, null, 0),
                }, 0, false) } });
            Assert.AreEqual(0, Forecast());
            snap.Stack[0].FaceDown = true;
            Assert.AreEqual(1, Forecast());
        }

        public void TestRadioFundsBothRevealsBeforeStartingTheSealCycle()
        {
            var snap = Snap(phase: TurnManager.TurnPhase.CombatInvestigation);
            snap.AreaCards.Add(new ZoneCardRef { Uid = "area1", TemplateUid = "DQ001_chenmodefeixu", ZoneDetailId = "1" });
            snap.AreaMarks.Add(new AreaMarkSnap { AreaUid = "area1", P1 = 3 });
            foreach (var code in new[] { "WM004", "WM066" })
            {
                var role = new PlayerCardData { UID = code + "_test_tail", CategoryFlag = CardCategory.Character, Cost = 2 };
                Script.IO.CardTemplateLookup.RegisterTemplate(role);
                FieldCardOf(snap, code, 1);
                snap.Zones[^1].TemplateUid = role.UID;
                snap.Zones[^1].IsCovert = true;
                snap.Zones[^1].CovertPowerSuppressed = true;
            }
            var tactics = new BotTactics(snap, 1, "rumor-radio");
            Assert.IsFalse(tactics.RadioCanStart(snap.Zones[0], 5, _ => 2));
            Assert.IsTrue(tactics.RadioCanStart(snap.Zones[0], 6, _ => 2));
        }

        public void TestRigolettoPairsAUsefulHostWithANonMonsterNightmare()
        {
            var snap = Snap();
            AddArea(snap, "area1");
            FieldCardOf(snap, "host", 2);
            snap.Zones[^1].CurrentPower = 8;
            var nightmare = new PlayerCardData { UID = "test_tail_nightmare", CategoryFlag = CardCategory.Character,
                SubCategories = { "梦魇" } };
            Script.IO.CardTemplateLookup.RegisterTemplate(nightmare);
            var payload = new ZoneCardRef { Uid = "payload", TemplateUid = nightmare.UID, Zone = CardZone.Graveyard, ZoneOwnerId = 1 };
            snap.Zones.Add(payload);
            var request = Req(ChoiceRequest.Kind.SelectZoneCard);
            request.SourceUid = "host";
            request.SourceEffectId = "CQ032_3_SealGraveCardOnEnemyThenStealIfNightmare";
            snap.Zones.Add(new ZoneCardRef { Uid = "monster", TemplateUid = "CQ031_shishaguaike", Zone = CardZone.Graveyard, ZoneOwnerId = 1 });
            request.OptionUids.AddRange(new[] { "monster", "payload" });
            var chosen = BotBrain.DecideChoice(request, snap, 1, null, null, null, null, BotDifficulty.Hard, "black-purple-criminals", null);
            Assert.AreEqual("payload", chosen.SelectedUid);
            var tactics = new BotTactics(snap, 1, "black-purple-criminals");
            Assert.IsTrue(tactics.RigolettoHost(snap.Zones[0]) > 0);
            snap.Zones[0].HasGuard = true;
            Assert.AreEqual(0.0, new BotTactics(snap, 1, "black-purple-criminals").RigolettoHost(snap.Zones[0]));
        }

        public void TestRegionDrawBatchUsesScoresWhenBothPlayersRunOut()
        {
            var snap = Snap(phase: TurnManager.TurnPhase.EndCleanup);
            snap.View.ViewerPlayerId = 1;
            var draw = new EffectAction { Verb = ActionVerb.Draw, Args = { "2", "每位玩家" } };
            double Reward() => new BotTactics(snap, 1).RegionReward(new[] { draw });
            snap.Players[0].ScoreTotal = 5;
            snap.Players[1].ScoreTotal = 4;
            Assert.IsTrue(Reward() > 500, "己方分高时同批抓空应获胜");
            snap.FirstPlayerId = 2;
            Assert.IsTrue(Reward() > 500, "换先手不改变结果");
            snap.Players[0].ScoreTotal = 3;
            Assert.IsTrue(Reward() < -500, "对方分高时不能因其先抓空判己方获胜");
            snap.Players[0].ScoreTotal = 4;
            Assert.IsTrue(Reward() is > -500 and < 500, "同分同批抓空为平局");
            snap.Players[1].DrawEffectsBlocked = true;
            Assert.IsTrue(Reward() < -500, "被禁抓者不进入抓空批次");
            snap.Players[1].DrawEffectsBlocked = false;
            snap.Players[0].ScoreTotal = snap.Players[0].VictoryThreshold;
            Assert.IsTrue(Reward() > 500, "已达到分数胜利时先处理分数胜利");
        }

        public void TestBotAvoidsDuplicateUniqueAcrossAreasAndReveal()
        {
            var s = Snap();
            s.Players[0].EstablishAssetCount = 0;
            s.AreaCards.Add(new ZoneCardRef { Uid = "area2", ZoneDetailId = "2" });
            var copy = HandCard(s, "copy");
            FieldCardOf(s, "existing", 1);
            var field = s.Zones.Last();
            field.IsTapped = true;
            field.PrintedEffectsSuppressed = true;
            var context = new BotBrain.ActionContext
            {
                TemplateOf = uid => new PlayerCardData { UID = uid, Cost = 0, UniqueField = "shared", CategoryFlag = CardCategory.Character, Defense = 3, Power = 2 },
                IsRevealSource = uid => uid == "copy",
            };
            PlayerIntent.Kind Next() => BotBrain.DecideAction(s, 1, _ => 0, context: context).Value.Kind;
            Assert.AreEqual(PlayerIntent.Kind.Pass, Next());
            field.ControllerId = 2;
            Assert.AreEqual(PlayerIntent.Kind.PlayCard, Next());
            field.ControllerId = 1;
            field.IsCovert = true;
            Assert.AreEqual(PlayerIntent.Kind.PlayCard, Next());
            copy.Zone = CardZone.AreaZone;
            copy.ControllerId = 1;
            copy.ZoneDetailId = "area2";
            copy.IsCovert = true;
            field.IsCovert = false;
            Assert.AreEqual(PlayerIntent.Kind.Pass, Next());
            field.Zone = CardZone.Graveyard;
            Assert.AreEqual(PlayerIntent.Kind.RevealCovert, Next());
        }

        public void TestBotOnlyTapsMissingAssetSacrifices()
        {
            var s = Snap();
            foreach (string id in new[] { "a", "b", "c", "d" })
                s.Zones.Add(new ZoneCardRef { Uid = id, ControllerId = 1, ZoneOwnerId = 1, Zone = CardZone.AssetZone });
            var stack = new global::StackManager();
            try
            {
                stack.Push(new StackEntry { OwnerId = 2, EffectDataEffect = new EffectData { Actions = {
                    new EffectAction { Verb = ActionVerb.EachPlayerSacrificeAssetBatch, Args = { "2" } },
                } } });
                s.Stack = SnapshotSerializer.Deserialize(SnapshotSerializer.Serialize(
                    new GameSnapshot { Stack = stack.ToSnapshot() })).Stack;
                Assert.AreEqual(2, s.Stack[0].BoardChange.Amount);
                for (int i = 0; i < 2; i++)
                {
                    var tap = BotBrain.DecideAction(s, 1).Value;
                    Assert.AreEqual(PlayerIntent.Kind.TapForMana, tap.Kind);
                    s.Zones.Single(c => c.Uid == tap.Args[0]).IsTapped = true;
                }
                Assert.AreEqual(PlayerIntent.Kind.Pass, BotBrain.DecideAction(s, 1).Value.Kind);
                var choice = Req(ChoiceRequest.Kind.SelectTarget);
                choice.CardLoss = ChoiceLossKind.Sacrifice;
                choice.OptionUids.AddRange(new[] { "d", "a" });
                Assert.AreEqual("a", BotBrain.DecideChoice(choice, s, 1).SelectedUid);
                var batch = Req(ChoiceRequest.Kind.SelectHandCards);
                batch.CardLoss = ChoiceLossKind.Sacrifice;
                batch.NumberMin = batch.NumberMax = 2;
                batch.OptionUids.AddRange(new[] { "d", "a", "c", "b" });
                Assert.IsTrue(BotBrain.DecideChoice(batch, s, 1).SelectedUids.OrderBy(x => x)
                    .SequenceEqual(new[] { "a", "b" }));
            }
            finally { stack.Free(); }
        }

        public void TestBotSavesManaBeforeUnassignedAssetSacrificeUnlessCountered()
        {
            var snap = Snap();
            snap.Zones.Add(new ZoneCardRef { Uid = "ready", ControllerId = 1, ZoneOwnerId = 1, Zone = CardZone.AssetZone });
            snap.Zones.Add(new ZoneCardRef { Uid = "spent", ControllerId = 1, ZoneOwnerId = 1, Zone = CardZone.AssetZone, IsTapped = true });
            var stack = new global::StackManager();
            try
            {
                var sacrifice = new StackEntry
                {
                    OwnerId = 1,
                    EffectDataEffect = new EffectData { Actions = {
                        new EffectAction { Verb = ActionVerb.SacrificeChoice, Args = { "资产", "每位玩家", "任意" } },
                    } },
                };
                stack.Push(sacrifice);
                snap.Stack = SnapshotSerializer.Deserialize(SnapshotSerializer.Serialize(
                    new GameSnapshot { Stack = stack.ToSnapshot() })).Stack;
                Assert.AreEqual(3, snap.Stack[0].BoardChange.AssetSacrificeSeats);
                Assert.AreEqual(1, snap.Stack[0].BoardChange.Amount);
                Assert.AreEqual(PlayerIntent.Kind.Pass, BotBrain.DecideAction(snap, 1).Value.Kind);
                snap.Zones.RemoveAt(1);
                var action = BotBrain.DecideAction(snap, 1).Value;
                Assert.AreEqual(PlayerIntent.Kind.TapForMana, action.Kind);
                Assert.AreEqual("ready", action.Args[0]);
                snap.Stack.Add(BoardChange(ActionVerb.TerminateSelectedStackEntry, null, 0));
                Assert.AreEqual(PlayerIntent.Kind.Pass, BotBrain.DecideAction(snap, 1).Value.Kind);
                snap.Stack.Clear();
                snap.Stack.Add(BoardChange(ActionVerb.Untap, "ready"));
                Assert.AreEqual(PlayerIntent.Kind.Pass, BotBrain.DecideAction(snap, 1).Value.Kind);
                snap.Stack[0] = BoardChange(ActionVerb.Bounce, "ready");
                Assert.AreEqual(PlayerIntent.Kind.TapForMana, BotBrain.DecideAction(snap, 1).Value.Kind);
            }
            finally { stack.Free(); }
        }

        public void TestLossChoicesKeepUsefulCardsWithoutAnEffectTemplate()
        {
            var snap = Snap();
            HandCard(snap, "useful");
            HandCard(snap, "costly");
            PlayerCardData Template(string uid) => new() { CategoryFlag = CardCategory.Character, Cost = uid == "useful" ? 1 : 12 };
            var request = Req(ChoiceRequest.Kind.SelectHandCard);
            request.OptionUids.AddRange(new[] { "useful", "costly" });
            foreach (var loss in new[] { ChoiceLossKind.Discard, ChoiceLossKind.Seal })
            {
                request.CardLoss = loss;
                Assert.AreEqual("costly", BotBrain.DecideChoice(request, snap, 1, templateOf: Template).SelectedUid);
            }
            foreach (var card in snap.Zones) card.ZoneOwnerId = 2;
            request.CardLoss = ChoiceLossKind.Discard;
            Assert.AreEqual("useful", BotBrain.DecideChoice(request, snap, 1, templateOf: Template).SelectedUid);

            FieldCardOf(snap, "engine", 1, defense: 1);
            FieldCardOf(snap, "healthy", 1, defense: 4);
            request = Req(ChoiceRequest.Kind.SelectTarget);
            request.OptionUids.AddRange(new[] { "engine", "healthy" });
            request.CardLoss = ChoiceLossKind.Trauma;
            request.CardLossAmount = 1;
            Assert.AreEqual("healthy", BotBrain.DecideChoice(request, snap, 1).SelectedUid);
            request = Req(ChoiceRequest.Kind.SelectHandCards);
            request.OptionUids.AddRange(new[] { "fresh", "spent", "spent-too" });
            snap.Zones.Add(new ZoneCardRef { Uid = "fresh", ZoneOwnerId = 1, ControllerId = 1, Zone = CardZone.AssetZone });
            snap.Zones.Add(new ZoneCardRef { Uid = "spent", ZoneOwnerId = 1, ControllerId = 1, Zone = CardZone.AssetZone, IsTapped = true });
            snap.Zones.Add(new ZoneCardRef { Uid = "spent-too", ZoneOwnerId = 1, ControllerId = 1, Zone = CardZone.AssetZone, IsTapped = true });
            request.NumberMin = request.NumberMax = 2;
            request.CardLoss = ChoiceLossKind.Sacrifice;
            Assert.IsTrue(BotBrain.DecideChoice(request, snap, 1).SelectedUids.SequenceEqual(new[] { "spent", "spent-too" }));
        }

        public void TestRegionRedrawPreservesPlayableCardsAndAvoidsUnsafeDraw()
        {
            var snap = Snap(phase: TurnManager.TurnPhase.EndCleanup);
            snap.View.ViewerPlayerId = 1;
            HandCard(snap, "good");
            HandCard(snap, "expensive");
            for (int i = 0; i < 6; i++)
                snap.Zones.Add(new ZoneCardRef { Uid = "deck" + i, Zone = CardZone.Deck, ZoneOwnerId = 1 });
            var req = Req(ChoiceRequest.Kind.SelectHandCards);
            req.DiscardDrawsEqual = true;
            req.NumberMax = 2;
            req.OptionUids.AddRange(new[] { "good", "expensive" });
            PlayerCardData Template(string uid) => new()
            {
                CategoryFlag = CardCategory.Character, Cost = uid == "good" ? 1 : 13, Defense = 2,
            };
            Assert.IsTrue(BotBrain.DecideChoice(req, snap, 1, templateOf: Template).SelectedUids.SequenceEqual(new[] { "expensive" }));
            snap.Zones.RemoveAll(card => card.Zone == CardZone.Deck);
            Assert.AreEqual(0, BotBrain.DecideChoice(req, snap, 1, templateOf: Template).SelectedUids.Count);
        }

        public void TestOptionalLocalStrikeDoesNotHitLoneSource()
        {
            var snap = Snap();
            var req = Req(ChoiceRequest.Kind.SelectTriggerOrder);
            req.OptionUids.Add("ambusher");
            req.OptionEffectIds.Add("LC002_3_TraumaStrike1");
            req.OptionForced.Add(false);
            var effect = KeywordEffects.TraumaStrike(1);
            var striker = new ZoneCardRef { Uid = "ambusher", Zone = CardZone.AreaZone, ControllerId = 1, ZoneDetailId = "a" };
            var enemy = new ZoneCardRef { Uid = "visitor", Zone = CardZone.AreaZone, ControllerId = 2, ZoneDetailId = "b" };
            snap.Zones.AddRange(new[] { striker, enemy });
            ChoiceResult Order() => BotBrain.DecideChoice(req, snap, 1, effectOf: (_, _) => effect);
            Assert.IsTrue(Order().Cancelled);
            req.OptionForced[0] = true;
            Assert.IsTrue(Order().SelectedIndices.SequenceEqual(new[] { 0 }));
            req.OptionForced[0] = false;
            enemy.ZoneDetailId = "a";
            Assert.IsTrue(Order().SelectedIndices.SequenceEqual(new[] { 0 }));
            enemy.IsCovert = true;
            Assert.IsTrue(Order().Cancelled);
        }

        public void TestCriminalTriggerOrdersDiscardAboveMurderAndPreservesRevival()
        {
            var snap = Snap();
            var request = Req(ChoiceRequest.Kind.SelectTriggerOrder);
            request.OptionUids.AddRange(new[] { "discard", "murder" });
            request.OptionEffectIds.AddRange(new[] { "discard", "CQ031_2_DestroyLowestCost" });
            request.OptionForced.AddRange(new[] { true, true });
            var discard = new EffectData { Actions = { new EffectAction { Verb = ActionVerb.Discard } } };
            var result = BotBrain.DecideChoice(request, snap, 1, null, null, (uid, _) => uid == "discard" ? discard : null,
                null, BotDifficulty.Hard, "black-purple-criminals", null);
            Assert.IsTrue(result.SelectedIndices.SequenceEqual(new[] { 1, 0 }));
            var tactics = new BotTactics(snap, 1, "black-purple-criminals");
            var batch = new[] { "CQ032_3_SealGraveCardOnEnemyThenStealIfNightmare", "CQ031_3_PutIntoPlayFromGraveOnDuelWon" };
            Assert.IsTrue(tactics.DeckTriggerOrder(batch[0], "a", null, batch) < tactics.DeckTriggerOrder(batch[1], "b", null, batch));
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

        public void TestBotRecognizesReturnedPriorityOnAnUnchangedBoard()
        {
            var snapshot = Snap(phase: TurnManager.TurnPhase.CombatInvestigation);
            snapshot.PublicHistory.Add(new PublicHistoryEvent { Seq = 10, Kind = PublicHistoryKind.Pass, Seat = 1 });
            int prior = SmartBotClient.Signature(snapshot);
            snapshot.PublicHistory.Add(new PublicHistoryEvent { Seq = 11, Kind = PublicHistoryKind.Pass, Seat = 2 });
            Assert.IsFalse(prior == SmartBotClient.Signature(snapshot));
            snapshot.ActionWindowLocked = true;
            Assert.IsFalse(BotBrain.DecideAction(snapshot, 1).HasValue);
            int locked = SmartBotClient.Signature(snapshot);
            snapshot.ActionWindowLocked = false;
            Assert.IsFalse(locked == SmartBotClient.Signature(snapshot));
            Assert.AreEqual(PlayerIntent.Kind.Pass, BotBrain.DecideAction(snapshot, 1).Value.Kind);
        }

        public void TestBotSkipsBattleOnlyWhenItProtectsItsCharacters()
        {
            var snap = Snap(phase: TurnManager.TurnPhase.CombatInvestigation);
            snap.AreaCards.Add(new ZoneCardRef { Uid = "area1", ZoneDetailId = "1" });
            snap.CombatAreaNo = 1;
            FieldCardOf(snap, "elder", 1);
            var elder = snap.Zones.Last();
            elder.CurrentStrength = 3;
            FieldCardOf(snap, "enemy", 2);
            var enemy = snap.Zones.Last();
            enemy.CurrentStrength = 2;
            var request = Req(ChoiceRequest.Kind.SelectTriggerOrder);
            request.OptionUids.Add("elder");
            request.OptionEffectIds.Add("LC011_1_SkipCombatAfterInvestigationWon");
            Assert.IsTrue(BotBrain.DecideChoice(request, snap, 1).Cancelled);
            enemy.CurrentStrength = 5;
            Assert.IsFalse(BotBrain.DecideChoice(request, snap, 1).Cancelled);
            elder.HasDamageShield = true;
            Assert.IsTrue(BotBrain.DecideChoice(request, snap, 1).Cancelled);
            enemy.GrantedAttributes["创伤"] = 1;
            Assert.IsFalse(BotBrain.DecideChoice(request, snap, 1).Cancelled);
        }

        public void TestBotQuickRemovalProtectsItsCharactersBeforeBattle()
        {
            var snap = Snap(phase: TurnManager.TurnPhase.CombatInvestigation);
            snap.AreaCards.Add(new ZoneCardRef { Uid = "area1", ZoneDetailId = "1" });
            snap.AreaCards.Add(new ZoneCardRef { Uid = "other", ZoneDetailId = "2" });
            snap.CombatAreaNo = 1;
            FieldCardOf(snap, "ally", 1);
            snap.Zones.Last().CurrentStrength = 1;
            FieldCardOf(snap, "attacker", 2);
            snap.Zones.Last().CurrentStrength = 4;
            FieldCardOf(snap, "later", 2);
            snap.Zones.Last().ZoneDetailId = "other";
            snap.Zones.Last().CurrentStrength = 5;
            snap.Zones.Last().CurrentPower = 3;
            var spell = new PlayerCardData { UID = "probe_quick", CategoryFlag = CardCategory.Sorcery, Cost = 1 };
            spell.EffectDataList.Add(new EffectData
            {
                Timing = EffectTiming.OnSorceryCast,
                Target = new TargetSpec { Kind = TargetKind.Character, NeedsSelection = true },
                Actions = { new EffectAction { Verb = ActionVerb.Destroy } },
            });
            HandCard(snap, "quick");
            snap.View.QuickPlayUids.Add("quick");
            snap.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = "quick", TargetUids = { "later", "attacker" } });
            string Choose() => BotBrain.DecideAction(snap, 1,
                playTargetOf: _ => new BotBrain.PlayTargetInfo { RequiresTarget = true, Side = BotBrain.TargetSide.Enemy },
                context: new BotBrain.ActionContext { TemplateOf = uid => uid == "quick" ? spell : null }).Value.Args[2];
            Assert.AreEqual("attacker", Choose());
            snap.Zones.First(c => c.Uid == "ally").HasDamageShield = true;
            Assert.AreEqual("later", Choose());
        }

        public void TestCovertPowerStaysOneAcrossFirstPlayerChange()
        {
            var snap = Snap(phase: TurnManager.TurnPhase.EndCleanup);
            snap.FirstPlayerId = 2; // 下一回合本方先手，只看下回合的赢取预测。
            snap.AreaCards.Add(new ZoneCardRef { Uid = "area1", TemplateUid = "DQ001_chenmodefeixu" });
            var threshold = ((AreaCardData)CardTemplateLookup.ResolveByUid("DQ001_chenmodefeixu")).RequiredPower;
            var marks = new AreaMarkSnap { AreaUid = "area1", P1 = threshold - 2 };
            snap.AreaMarks.Add(marks);
            HandCard(snap, "doom").TemplateUid = "JZ042_morizhongjianglin";
            FieldCardOf(snap, "covert", 1);
            var role = snap.Zones[^1];
            role.IsCovert = true;
            role.CurrentPower = 1;
            role.FinalIconCounts = new() { ["先手势力"] = 3 };
            double Forecast() => new BotTactics(snap, 1).RuinPlacement("area1");
            double shortOfClaim = Forecast();
            role.IsCovert = false;
            Assert.IsTrue(Forecast() > shortOfClaim, "正面保留白星，暗藏者不能以白星补足第二点势力");
            role.IsCovert = true;
            marks.P1 = threshold - 1;
            Assert.IsTrue(Forecast() > shortOfClaim, "未压制时仍有一点基础势力");
            role.CovertPowerSuppressed = true;
            Assert.AreEqual(shortOfClaim, Forecast(), "被压制后不能贡献势力");
            role.CovertPowerSuppressed = false;
            role.Zone = CardZone.AttachedZone;
            snap.Stack.Add(new StackEntrySnap { ControllerId = 2, SourceUid = "sweep",
                BoardChange = new StackBoardChangeSnap(ActionVerb.Bounce, null, null, false, false)
                {
                    Sweep = new StackSweepSnap("area1", TargetKind.Covert, TargetKind.None, -1, false, false, null, 0),
                } });
            Assert.AreEqual(shortOfClaim, Forecast(), "地区附属潜伏后也属于即将回手的暗藏者");
            role.Zone = CardZone.AreaZone;
            role.IsHidden = true;
            Assert.AreEqual(shortOfClaim, Forecast(), "只看到卡背也能按公开身份预测回手");
        }

        public void TestHardBotCovertPowerCountsReadyCardsOnceIncludingWhenOneReveals()
        {
            var snap = Snap();
            var entrant = new PlayerCardData { Power = 1 };
            FieldCardOf(snap, "other", 2);
            var hidden = snap.Zones[^1];
            hidden.IsHidden = hidden.IsCovert = true;
            hidden.CurrentPower = 9;
            hidden.FinalIconCounts = new() { ["先手势力"] = 4 };
            double Value(BotOpponentInfo info = null) =>
                new BotDifficultyPolicy(BotDifficulty.Hard, snap, 1, info).CharacterPlay(entrant, "area1", 0);
            double tie = Value();
            Assert.IsTrue(tie > 0, "一星对一名暗藏者应形成平手");
            Assert.AreEqual(tie, Value(new BotOpponentInfo { Mana = 2, CovertCards = new[] { ("area1", 2, 0, 0, 0) } }),
                "现身的一星替换背面的一点，不重复加入");
            hidden.IsTapped = true;
            double ahead = Value();
            Assert.IsTrue(ahead > tie);
            hidden.IsTapped = false;
            hidden.CovertPowerSuppressed = true;
            Assert.AreEqual(ahead, Value());
            hidden.CovertPowerSuppressed = false;
            FieldCardOf(snap, "mine", 1);
            snap.Zones[^1].IsCovert = true;
            Assert.AreEqual(ahead, Value(), "本方暗藏者同样只提供一点");
            double Reveal() => new BotDifficultyPolicy(BotDifficulty.Hard, snap, 1, null)
                .CharacterPlay(entrant, "area1", 0, revealingUid: "mine");
            Assert.AreEqual(0.0, Reveal(), "己方一星现身后仍平手，不能再奖励一次反超");
            snap.Zones[^1].CovertPowerSuppressed = true;
            Assert.AreEqual(tie, Reveal(), "受压制者原本无势力，一星现身可追平");
        }

        public void TestHardBotRevealOnlyReplacesItsOwnCovertPower()
        {
            var game = JzWmFixture.Game();
            var regular = JzWmFixture.Probe("regular");
            regular.Power = 1;
            regular.Cost = 2;
            var locked = JzWmFixture.Probe("locked");
            locked.Power = 1;
            locked.Cost = 1;
            var other = JzWmFixture.Field(game, regular, 2);
            var target = JzWmFixture.Field(game, locked, 2);
            other.SetCovert(true);
            target.SetCovert(true);
            JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC057_jiankongyuan"));
            var snap = game.BuildSnapshotFor(1);
            target.SetCovertPowerSuppressed(true);
            var options = BotOpponentInfo.Read(game, snap, 1, BotDifficulty.Hard).CovertCards;
            Assert.AreEqual(0, options.Single(c => c.RevealCost == 2).PowerDelta);
            Assert.AreEqual(1, options.Single(c => c.RevealCost == 1).PowerDelta);

            var area = target.ZoneDetailId;
            var board = Snap();
            FieldCardOf(board, "regular", 2);
            board.Zones[^1].ZoneDetailId = area;
            board.Zones[^1].IsCovert = true;
            FieldCardOf(board, "locked", 2);
            board.Zones[^1].ZoneDetailId = area;
            board.Zones[^1].IsCovert = board.Zones[^1].CovertPowerSuppressed = true;
            var policy = new BotDifficultyPolicy(BotDifficulty.Hard, board, 1,
                new BotOpponentInfo { Mana = 1, CovertCards = options });
            Assert.AreEqual(0.0, policy.CharacterPlay(new PlayerCardData { Power = 1 }, area, 0),
                "对方只能现身受压制者，另一张仍有一点，自己一星追不平");
            Assert.IsTrue(policy.CharacterPlay(new PlayerCardData { Power = 2 }, area, 0) > 0);
        }

        public void TestSpiritIgnoresCovertDomainsForBothSeatsAndProjectedDamage()
        {
            var snap = Snap();
            FieldCardOf(snap, "spirit", 1);
            var spirit = snap.Zones[^1];
            spirit.SpiritActive = true;
            FieldCardOf(snap, "support", 1);
            var support = snap.Zones[^1];
            support.MagicDomains.Add(MagicDomain.Mind);
            support.IsCovert = true;
            snap.Stack.Add(new StackEntrySnap { ControllerId = 2, Impact = StackImpact.Damage, FixedTargetDamage = 2,
                Targets = { new StackTargetSnap { CardUid = spirit.Uid } } });
            void Check(bool protectedNow)
            {
                var tactics = new BotTactics(snap, 1);
                Assert.AreEqual(protectedNow, tactics.PreventsDamage(spirit));
                Assert.AreEqual(!protectedNow, tactics.Shield(spirit.Uid) > 0, "堆叠中的致死伤害应按同一领域差决定是否需要防伤");
            }
            Check(false);
            support.IsCovert = false;
            support.IsTapped = true;
            Check(true);
            var attachment = new ZoneCardRef { Uid = "enemy", ControllerId = 2, Zone = CardZone.AttachedZone,
                ZoneDetailId = "area1", MagicDomains = { MagicDomain.Blood }, IsCovert = true };
            snap.Zones.Add(attachment);
            Check(true);
            attachment.IsCovert = false;
            Check(false);
        }

        public void TestSpiritSupportStartsAtRevealAndTravelsOnlyFaceUp()
        {
            var snap = Snap();
            FieldCardOf(snap, "spirit", 1);
            snap.Zones[^1].SpiritActive = true;
            FieldCardOf(snap, "attacker", 2);
            snap.Zones[^1].CurrentStrength = 3;
            FieldCardOf(snap, "support", 1);
            var support = snap.Zones[^1];
            support.MagicDomains.Add(MagicDomain.Mind);
            support.IsCovert = true;
            var template = new PlayerCardData { MagicDomains = { MagicDomain.Mind } };
            var remove = new EffectData { Actions = { new EffectAction { Verb = ActionVerb.Bounce } } };
            var hidden = new BotTactics(snap, 1);
            Assert.IsTrue(hidden.SpiritPlacement("area1", template, 0, support.Uid) > 0);
            Assert.AreEqual(0.0, hidden.MovementSpirit(support.Uid, "far"));
            Assert.AreEqual(0.0, hidden.SpiritRemoval("spell", support.Uid, remove, 0, null));
            support.IsCovert = false;
            var visible = new BotTactics(snap, 1);
            Assert.AreEqual(0.0, visible.SpiritPlacement("area1", template, 0, support.Uid));
            Assert.IsTrue(visible.MovementSpirit(support.Uid, "far") < 0);
            Assert.IsTrue(visible.SpiritRemoval("spell", support.Uid, remove, 0, null) < 0);
        }

        public void TestBotBreaksSpiritDomainAdvantageOnlyWithAnAffordableFollowup()
        {
            var snap = Snap();
            FieldCardOf(snap, "spirit", 2);
            var spirit = snap.Zones.Last();
            spirit.GrantedKeywords.Add("灵体");
            spirit.MagicDomains.Add(MagicDomain.Mind);
            var spell = HandCard(snap, "blast");
            spell.TemplateUid = JzWmFixture.Load("WM", "WM007_tianguozhihuo").UID;
            spirit.IsTapped = true;
            snap.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = spell.Uid, TargetUids = { spirit.Uid } });
            for (int i = 0; i < 2; i++)
                snap.Zones.Add(new ZoneCardRef { Uid = $"asset{i}", Zone = CardZone.AssetZone,
                    ZoneOwnerId = 1, ControllerId = 1, TemplateUid = spell.TemplateUid });
            var damage = new EffectData { Actions = { new EffectAction { Verb = ActionVerb.DealDamage } } };
            var landing = new PlayerCardData { MagicDomains = { MagicDomain.Mind } };
            var tactics = new BotTactics(snap, 1);
            Assert.IsTrue(tactics.DamageWastedBySpirit(spirit.Uid, damage));
            damage.Actions[0].Args.Add("创伤");
            Assert.IsFalse(tactics.DamageWastedBySpirit(spirit.Uid, damage));
            Assert.AreEqual(0.0, tactics.SpiritPlacement("area1", landing, 0, quote: _ => 1));
            Assert.IsTrue(tactics.SpiritPlacement("area1", landing, 1, quote: _ => 1) > 0);

            FieldCardOf(snap, "attacker", 1);
            snap.Zones.Last().CurrentStrength = 3;
            tactics = new BotTactics(snap, 1);
            Assert.IsTrue(tactics.SpiritPlacement("area1", landing, 0) > 0);
            Assert.AreEqual(0.0, tactics.SpiritPlacement("different-area", landing, 3));
        }

        public void TestMovementCountsTheDomainsOnAttachmentsThatFollowTheirHost()
        {
            var snap = Snap();
            FieldCardOf(snap, "spirit", 1, defense: 2);
            snap.Zones.Last().GrantedKeywords.Add("灵体");
            FieldCardOf(snap, "attacker", 2);
            snap.Zones.Last().CurrentStrength = 3;
            FieldCardOf(snap, "carrier", 1);
            var sigil = new ZoneCardRef { Uid = "sigil", Zone = CardZone.AttachedZone, ControllerId = 1,
                AttachedToUid = "carrier", ZoneDetailId = "area1", MagicDomains = { MagicDomain.Mind } };
            snap.Zones.Add(sigil);
            Assert.IsTrue(new BotTactics(snap, 1).MovementSpirit("carrier", "far") < 0);
            sigil.AttachedToUid = "spirit";
            Assert.AreEqual(0.0, new BotTactics(snap, 1).MovementSpirit("carrier", "far"));
        }

        public void TestShieldCombinesQueuedPreventableDamageAndIgnoresTraumaOnly()
        {
            var snap = Snap();
            FieldCardOf(snap, "ours", 1, defense: 5);
            var damage = new StackEntrySnap { ControllerId = 2, Impact = StackImpact.Damage, FixedTargetDamage = 1,
                Targets = { new StackTargetSnap { CardUid = "ours" } } };
            snap.Stack.Add(damage);
            Assert.AreEqual(0.0, new BotTactics(snap, 1).Shield("ours"));
            snap.Stack.Add(new StackEntrySnap { ControllerId = 2, Impact = StackImpact.Removal, FixedTargetDamage = 0,
                FixedTargetTrauma = 4, Targets = { new StackTargetSnap { CardUid = "ours" } } });
            Assert.IsTrue(new BotTactics(snap, 1).Shield("ours") > 70);
            damage.FixedTargetDamage = 0;
            Assert.AreEqual(0.0, new BotTactics(snap, 1).Shield("ours"));
            Assert.AreEqual(4, SnapshotFilter.ForPlayer(snap, 1).Stack.Last().FixedTargetTrauma);
        }

        public void TestCounterSavesACharacterOnlyIfRemovingTheHitChangesSurvival()
        {
            var snap = Snap();
            FieldCardOf(snap, "ours", 1, defense: 5);
            StackEntrySnap Damage(string uid, int amount) => new StackEntrySnap
            {
                SourceUid = uid, ControllerId = 2, Impact = StackImpact.Damage, FixedTargetDamage = amount,
                Targets = { new StackTargetSnap { CardUid = "ours" } },
            };
            snap.Stack.Add(Damage("first", 3));
            snap.Stack.Add(Damage("second", 2));
            double Counter() => new BotTactics(snap, 1).Counter("second", "answer", null, 1, new ZoneCardRef[0], null, null);
            Assert.IsTrue(Counter() > 70);
            snap.Stack[0].FixedTargetDamage = 5;
            Assert.AreEqual(0.0, Counter());
            snap.Stack[0].FixedTargetDamage = 3;
            snap.Stack.Add(new StackEntrySnap { Impact = StackImpact.Shield,
                Targets = { new StackTargetSnap { CardUid = "ours" } } });
            Assert.AreEqual(0.0, Counter());
        }

        private static StackEntrySnap BoardChange(ActionVerb verb, string target, int? counterIndex = null) => new()
        {
            ControllerId = 2,
            BoardChange = new StackBoardChangeSnap(verb, target, counterIndex, false, false),
            Targets = { new StackTargetSnap { CardUid = target } },
        };

        public void TestVisibleStackUsesAQueuedShieldOnlyBeforeTheHit()
        {
            var snap = Snap();
            FieldCardOf(snap, "ours", 1, defense: 2);
            var hit = BoardChange(ActionVerb.DealDamage, "ours");
            hit.FixedTargetDamage = 2;
            var shield = BoardChange(ActionVerb.PreventDamage, "ours");
            snap.Stack.AddRange(new[] { hit, shield });
            Assert.AreEqual(0.0, new BotTactics(snap, 1).Shield("ours"));
            snap.Stack.Reverse();
            Assert.IsTrue(new BotTactics(snap, 1).Shield("ours") > 70);
        }

        public void TestVisibleStackKeepsPrintedDefenseWhenAbilityIconsAreSuppressed()
        {
            var snap = Snap();
            FieldCardOf(snap, "ours", 1, defense: 1);
            snap.Zones[^1].TemplateUid = "JC125_wuzhiluren";
            Assert.AreEqual(1, (CardTemplateLookup.ResolveByUid(snap.Zones[^1].TemplateUid) as PlayerCardData)?.Defense ?? -1);

            var hit = BoardChange(ActionVerb.DealDamage, "ours");
            hit.FixedTargetDamage = 1;
            snap.Stack.Add(hit);
            snap.Stack.Add(BoardChange(ActionVerb.SuppressPrintedTextAndIcons, "ours"));

            Assert.IsTrue(new BotTactics(snap, 1).Shield("ours") > 70,
                "文本与能力图标被压制后，护盾仍能让拥有 1 点印刷防御力的角色活过 1 点伤害。");
        }

        public void TestVisibleStackRecalculatesBarrierAndDefenseWhenAttachmentResolves()
        {
            var snap = Snap();
            AddArea(snap, "area1");
            FieldCardOf(snap, "ours", 1, defense: 2);
            var hit = BoardChange(ActionVerb.DealDamage, "ours");
            hit.FixedTargetDamage = 2;
            var tattoo = new StackEntrySnap
            {
                SourceUid = "tattoo", SourceTemplateUid = "BH014_budongmingwangwenshen", IsCard = true,
                OwnerId = 1, BoardArrival = new StackArrivalSnap(null, "ours", true, false),
            };
            snap.Stack.AddRange(new[] { hit, tattoo });
            Assert.AreEqual(0.0, new BotTactics(snap, 1).Shield("ours"));
            snap.Stack.Reverse();
            Assert.IsTrue(new BotTactics(snap, 1).Shield("ours") > 70);

            snap.Stack.Clear();
            snap.Zones[^1].CurrentDefense = 3;
            snap.Zones[^1].HasGuard = true;
            snap.Zones.Add(new ZoneCardRef { Uid = "tattoo", ControllerId = 1, Zone = CardZone.AttachedZone,
                ZoneDetailId = "area1", AttachedToUid = "ours", CurrentDefense = -1 });
            snap.View.StackAuraGrants = new() { new("tattoo", "ours", "防御", 1), new("tattoo", "ours", "屏障", 1) };
            snap.Stack.AddRange(new[] { hit, BoardChange(ActionVerb.Bounce, "tattoo") });
            Assert.IsTrue(new BotTactics(snap, 1).Shield("ours") > 70);
        }

        public void TestVisibleCounterTracksProtectionEnteringAndLeavingTheBoard()
        {
            var snap = Snap();
            AddArea(snap, "area1");
            FieldCardOf(snap, "ours", 1);
            var hit = BoardChange(ActionVerb.DealDamage, "ours");
            hit.FixedTargetDamage = 2;
            var counter = BoardChange(ActionVerb.TerminateSelectedStackEntry, null, 0);
            counter.ControllerId = 1;
            var incoming = new StackEntrySnap
            {
                SourceUid = "protector", SourceTemplateUid = "BH036_saiyilazhebizhe", IsCard = true,
                OwnerId = 2, BoardArrival = new StackArrivalSnap("area1", null, false, false),
            };
            snap.Stack.AddRange(new[] { hit, counter, incoming });
            Assert.IsTrue(new BotTactics(snap, 1).Shield("ours") > 70);
            snap.Stack.Remove(incoming);
            FieldCardOf(snap, "protector", 2);
            hit.TerminationProtectors = new() { "protector" };
            Assert.IsTrue(new BotTactics(snap, 1).Shield("ours") > 70);
            snap.Stack.Add(BoardChange(ActionVerb.Bounce, "protector"));
            Assert.AreEqual(0.0, new BotTactics(snap, 1).Shield("ours"));
        }

        public void TestDistrictConcessionPreservesDeploymentOnlyAgainstNonWinningEngineClaim()
        {
            var snap = Snap();
            snap.AreaCards.Add(new ZoneCardRef { Uid = "area1", TemplateUid = "DQ024_bali" });
            snap.AreaCards.Add(new ZoneCardRef { Uid = "area2", TemplateUid = "DQ024_bali" });
            FieldCardOf(snap, "engine", 2);
            var engine = snap.Zones[^1];
            engine.TemplateUid = "XG001_yinyaotanqiuzhe";
            engine.CurrentPower = 4;
            engine.CurrentInvestigation = 8;
            var entrant = new PlayerCardData { CategoryFlag = CardCategory.Character, Power = 1, Defense = 3 };
            var tactics = new BotTactics(snap, 1);
            Assert.IsTrue(tactics.DistrictConcession("area1") > 0);
            Assert.IsTrue(tactics.Landing("area2", entrant) > tactics.Landing("area1", entrant));
            Assert.IsTrue(tactics.DistrictAttachmentTenure("area1") > tactics.DistrictAttachmentTenure("area2"));
            snap.Players[1].ScoreTotal = snap.Players[1].VictoryThreshold - 4;
            tactics = new BotTactics(snap, 1);
            Assert.AreEqual(0.0, tactics.DistrictConcession("area1"));
            Assert.IsTrue(tactics.Landing("area1", entrant) > tactics.Landing("area2", entrant));
        }

        public void TestCompoundStackSkipsFailedDependencyAndKeepsOtherTargetsAndModes()
        {
            var snap = Snap();
            FieldCardOf(snap, "a", 1, defense: 2);
            FieldCardOf(snap, "b", 1, defense: 2);
            FieldCardOf(snap, "c", 1, defense: 2);
            var entry = new StackEntrySnap { ControllerId = 2, BoardSteps = new() {
                new(new StackBoardChangeSnap(ActionVerb.Tap, "gone", null, false, true), 0, false),
                new(new StackBoardChangeSnap(ActionVerb.DealDamage, "a", null, false, false), 0, true, Damage: 2),
                new(new StackBoardChangeSnap(ActionVerb.DealDamage, "b", null, false, false), 0, false, Damage: 2),
                new(new StackBoardChangeSnap(ActionVerb.DealDamage, "c", null, false, false), 1, true, Damage: 2),
            } };
            snap.Stack.Add(entry);
            var tactics = new BotTactics(snap, 1);
            Assert.AreEqual(0.0, tactics.Shield("a"));
            Assert.IsTrue(tactics.Shield("b") > 70);
            Assert.IsTrue(tactics.Shield("c") > 70);
        }

        public void TestCompoundBoardStepsBindEachSelectedSlot()
        {
            var stack = new global::StackManager();
            try
            {
                var effect = new EffectData
                {
                    SequentialSlots = true, ContinueWithoutLostTarget = true,
                    TargetSlots = { new TargetSlot(), new TargetSlot() },
                    Actions = {
                        new EffectAction { Verb = ActionVerb.Tap, TargetSlot = 1 },
                        new EffectAction { Verb = ActionVerb.DealDamage, TargetSlot = 2, ThenDependent = true, Args = { "2" } },
                    },
                };
                stack.Push(new StackEntry { EffectDataEffect = effect, ControllerId = 2, TargetCardUids = { "first", "second" } });
                var steps = stack.ToSnapshot().Single().BoardSteps;
                Assert.AreEqual("first", steps[0].Change.CardUid);
                Assert.AreEqual("second", steps[1].Change.CardUid);
                Assert.AreEqual(2, steps[1].Damage);
                Assert.IsTrue(steps[1].DependsOnPrior);
            }
            finally { stack.Free(); }
        }

        public void TestBotUsesTheQuoteOfEachTargetBeforeOfferingThePlay()
        {
            var snap = Snap();
            snap.Players[0].AvailableMana = 4;
            HandCard(snap, "spell");
            FieldCardOf(snap, "expensive", 2);
            FieldCardOf(snap, "cheap", 2);
            snap.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = "spell", TargetUids = { "expensive", "cheap" },
                TargetCosts = new Dictionary<string, int> { ["expensive"] = 6, ["cheap"] = 3 } });
            var spell = new PlayerCardData { Cost = 5, CategoryFlag = CardCategory.Sorcery };
            var result = BotBrain.DecideAction(snap, 1, costOf: _ => 5,
                playTargetOf: _ => new BotBrain.PlayTargetInfo { RequiresTarget = true, Side = BotBrain.TargetSide.Enemy },
                context: new BotBrain.ActionContext { TemplateOf = uid => uid == "spell" ? spell : null });
            Assert.AreEqual(PlayerIntent.Kind.PlayCard, result.Value.Kind);
            Assert.AreEqual("cheap", result.Value.Args[2]);
        }

        public void TestPlanSharesACounterBudgetAcrossAllThreeSteps()
        {
            var snap = Snap();
            FieldCardOf(snap, "payer", 1);
            var payer = snap.Zones[^1];
            var context = new BotBrain.ActionContext { Difficulty = BotDifficulty.Hard, TemplateOf = _ => null };
            var moves = new[] { "one", "two", "three" }.Select(uid => new BotBrain.PlannedAction {
                Kind = PlayerIntent.Kind.ActivateAbility, Key = uid, Args = new[] { uid, "ability" },
            }).ToArray();
            foreach (var move in moves)
                snap.View.ActivationAbilities.Add(new ActivationAbilitySnap { SourceUid = move.Args[0], EffectId = "ability",
                    FixedPayment = new() { new("payer", ActionVerb.RemoveCounter, GameMarkers.Time, 1) } });
            double Plan(int counters)
            {
                payer.Counters[GameMarkers.Time] = counters;
                var planner = new BotTurnPlanner(snap, 1, 5, new List<ZoneCardRef>(), context, new BotTactics(snap, 1));
                foreach (var move in moves) planner.Add(move, 50);
                var trace = new Dictionary<string, BotBrain.PlanTrace>();
                planner.Select(moves[0], 50, trace);
                return trace["one"].PlanScore.Value;
            }
            Assert.AreEqual(50.0, Plan(1));
            Assert.IsTrue(Plan(2) > 50 && Plan(3) > Plan(2));
        }

        public void TestPlanChoosesAQuotedPaymentThatKeepsItsFollowUpSource()
        {
            var snap = Snap();
            FieldCardOf(snap, "follow", 1);
            FieldCardOf(snap, "spare", 1);
            snap.View.ActivationAbilities.Add(new ActivationAbilitySnap { SourceUid = "first", EffectId = "pay",
                PaymentOptions = new() { new(ActivationCostSlot.Sacrifice, 1, false, false,
                    new() { new("follow", ActionVerb.Sacrifice), new("spare", ActionVerb.Sacrifice) }) } });
            var first = new BotBrain.PlannedAction { Kind = PlayerIntent.Kind.ActivateAbility, Key = "first", Args = new[] { "first", "pay" } };
            var next = new BotBrain.PlannedAction { Kind = PlayerIntent.Kind.ActivateAbility, Key = "next", Args = new[] { "follow", "next" } };
            var context = new BotBrain.ActionContext { Difficulty = BotDifficulty.Hard, TemplateOf = _ => null };
            var planner = new BotTurnPlanner(snap, 1, 5, new List<ZoneCardRef>(), context, new BotTactics(snap, 1));
            planner.Add(first, 60);
            planner.Add(next, 50);
            var picked = planner.Select(first, 60);
            Assert.AreEqual("spare", picked.Value.ActivationMaterials[ActivationCostSlot.Sacrifice].Single().Uid);
            var request = Req(ChoiceRequest.Kind.SelectActivationCost);
            request.SourceUid = "first";
            request.SourceEffectId = "pay";
            request.ActivationCost = ActivationCostSlot.Sacrifice;
            request.OptionUids.AddRange(new[] { "follow", "spare" });
            Assert.AreEqual("spare", SmartBotClient.PlannedActivationAnswer(request, picked).SelectedUid);
            request.OptionUids.Remove("spare");
            Assert.IsNull(SmartBotClient.PlannedActivationAnswer(request, picked));
        }

        public void TestSplitMarkerPaymentRequiresTheQuotedAmountsAndCurrentCandidates()
        {
            var action = new BotBrain.PlannedAction { Args = new[] { "source", "effect" },
                ActivationMaterials = new Dictionary<ActivationCostSlot, ActivationPaymentSnap[]>
                {
                    [ActivationCostSlot.Markers] = new[] { new ActivationPaymentSnap("one", ActionVerb.RemoveCounter, GameMarkers.Time, 1),
                        new ActivationPaymentSnap("two", ActionVerb.RemoveCounter, GameMarkers.Time, 2) },
                } };
            var request = Req(ChoiceRequest.Kind.SelectActivationCost);
            request.SourceUid = "source";
            request.SourceEffectId = "effect";
            request.ActivationCost = ActivationCostSlot.Markers;
            request.OptionUids.AddRange(new[] { "two", "one" });
            request.OptionMaxAmounts.AddRange(new[] { 2, 1 });
            request.NumberMax = 3;
            var answer = SmartBotClient.PlannedActivationAnswer(request, action);
            Assert.IsTrue(answer.SelectedUids.SequenceEqual(new[] { "one", "two" }));
            Assert.IsTrue(answer.SelectedAmounts.SequenceEqual(new[] { 1, 2 }));
            request.OptionMaxAmounts[0] = 1;
            Assert.IsNull(SmartBotClient.PlannedActivationAnswer(request, action));
        }

        public void TestPlanDropsAnUnspentAssetAfterItIsSacrificed()
        {
            var snap = Snap();
            for (int i = 0; i < 3; i++)
                snap.Zones.Add(new ZoneCardRef { Uid = $"asset-{i}", Zone = CardZone.AssetZone, ZoneOwnerId = 1 });
            var first = new BotBrain.PlannedAction { Kind = PlayerIntent.Kind.ActivateAbility, Key = "one", Args = new[] { "one", "a" } };
            var next = new BotBrain.PlannedAction { Kind = PlayerIntent.Kind.ActivateAbility, Key = "two", Args = new[] { "two", "b" } };
            var quote = new ActivationAbilitySnap { SourceUid = "one", EffectId = "a" };
            snap.View.ActivationAbilities.Add(quote);
            var context = new BotBrain.ActionContext { Difficulty = BotDifficulty.Hard, TemplateOf = _ => null,
                AbilityCost = (uid, _) => uid == "one" ? 1 : 2 };
            double Plan(string asset)
            {
                quote.FixedPayment = new() { new(asset, ActionVerb.Sacrifice) };
                var planner = new BotTurnPlanner(snap, 1, 3, new List<ZoneCardRef>(), context, new BotTactics(snap, 1));
                planner.Add(first, 50);
                planner.Add(next, 50);
                var trace = new Dictionary<string, BotBrain.PlanTrace>();
                planner.Select(first, 50, trace);
                return trace[first.Key].PlanScore.Value;
            }
            Assert.AreEqual(50.0, Plan("asset-2"));
            Assert.IsTrue(Plan("asset-0") > 50);
        }

        public void TestBotFindsSacrificeDiscountWithoutGivingUpAnExistingClaim()
        {
            var snap = Snap();
            var area = new ZoneCardRef { Uid = "area1", TemplateUid = "DQ024_bali" };
            snap.AreaCards.Add(area);
            var region = (AreaCardData)Script.IO.CardTemplateLookup.ResolveByUid(area.TemplateUid);
            snap.AreaMarks.Add(new AreaMarkSnap { AreaUid = "area1", P1 = region.RequiredPower - 1 });
            snap.Players[0].AvailableMana = 4;
            HandCard(snap, "entrant");
            FieldCardOf(snap, "valuable", 1);
            snap.Zones[^1].CurrentPower = 1;
            FieldCardOf(snap, "spare", 1);
            var quote = new SacrificeDiscountSnap(5, 1, new() { "valuable", "spare" });
            snap.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = "entrant", SacrificeDiscount = quote });
            var entrant = new PlayerCardData { CategoryFlag = CardCategory.Character, Cost = 5, Defense = 4, Strength = 3 };
            var action = BotBrain.DecideAction(snap, 1, context: new BotBrain.ActionContext
            {
                TemplateOf = uid => uid == "entrant" ? entrant : null,
            }).Value;
            Assert.AreEqual(PlayerIntent.Kind.PlayCard, action.Kind);
            Assert.AreEqual(4, action.SacrificePrice);
            Assert.AreEqual("spare", action.SacrificeUids.Single());
            var request = Req(ChoiceRequest.Kind.SelectHandCards);
            request.SourceUid = "entrant";
            request.HandCardsPurpose = ChoiceRequest.HandCardsPurposes.PlaySacrifice;
            request.OptionUids.Add("spare");
            request.NumberMax = 1;
            Assert.AreEqual("spare", SmartBotClient.PlannedSacrificeAnswer(request, action.Args[0], action.SacrificeUids).SelectedUids.Single());
            request.OptionUids.Clear();
            Assert.IsTrue(SmartBotClient.PlannedSacrificeAnswer(request, action.Args[0], action.SacrificeUids).Cancelled);
        }

        public void TestUnknownDrawUsesCopiesWithoutReplacementAndIgnoresListOrder()
        {
            var hit = new PlayerCardData { UID = "hit", Cost = 1 };
            var miss = new PlayerCardData { UID = "miss", Cost = 4 };
            var cards = new[] { hit, miss, miss, miss }.Select(card => new BotKnownCard(card, CardZone.Deck, null, card.Cost, null)).ToArray();
            BotTactics.LibraryEstimate Rate(BotKnownCard[] stock, bool shuffled = false) =>
                new BotTactics(Snap(), 1, opponent: new BotOpponentInfo { OwnDeck = stock })
                    .EstimateLibrary(1, new[] { 0, 1 }, c => c == hit ? 1 : 0, c => c == hit, afterShuffle: shuffled).Value;
            Assert.AreEqual(0.5, Rate(cards).HitChance);
            Assert.AreEqual(Rate(cards), Rate(cards.Reverse().ToArray()));
            cards[0] = cards[0] with { Position = 0 };
            Assert.AreEqual(1.0, Rate(cards).HitChance);
            Assert.AreEqual(0.5, Rate(cards, shuffled: true).HitChance);
        }

        public void TestNextWindowKeepsAResponseOnlyWhenResetAssetsCanFundIt()
        {
            var snap = Snap(phase: TurnManager.TurnPhase.EndCleanup);
            snap.Players[0].AvailableMana = 0;
            var held = HandCard(snap, "answer");
            var answer = new PlayerCardData { Cost = 2, CategoryFlag = CardCategory.Sorcery,
                EffectDataList = { new EffectData { Timing = EffectTiming.OnSorceryCast, PlayTiming = PlayTiming.Response,
                    Actions = { new EffectAction { Verb = ActionVerb.TerminateStackPlay } } } } };
            var threat = new PlayerCardData { Cost = 3, CategoryFlag = CardCategory.Character };
            var info = new BotOpponentInfo { Hand = new[] { new BotKnownCard(threat, CardZone.Hand, null, threat.Cost, null) } };
            for (int i = 0; i < 5; i++)
                snap.Zones.Add(new ZoneCardRef { Uid = $"asset-{i}", Zone = CardZone.AssetZone, ZoneOwnerId = i < 2 ? 1 : 2,
                    ControllerId = i < 2 ? 1 : 2, IsTapped = true });
            double Value() => new BotTactics(snap, 1, opponent: info).NextWindowReactionValue(held, answer);
            double beforeOpponent = Value();
            Assert.IsTrue(beforeOpponent > 0);
            snap.FirstPlayerId = 2;
            Assert.IsTrue(Value() < beforeOpponent && Value() > 0);
            snap.Stack.Add(BoardChange(ActionVerb.Destroy, "asset-0"));
            Assert.AreEqual(0.0, Value());
        }

        public void TestVisibleStackCountersTheCounterAndRecomputesTheThreat()
        {
            var snap = Snap();
            FieldCardOf(snap, "ours", 1, defense: 2);
            var hit = BoardChange(ActionVerb.DealDamage, "ours");
            hit.SourceUid = "blast";
            hit.FixedTargetDamage = 2;
            var answer = BoardChange(ActionVerb.TerminateStackPlay, null, 0);
            snap.Stack.AddRange(new[] { hit, answer });
            double Counter() => new BotTactics(snap, 1).Counter("blast", "answer", null, 1,
                System.Array.Empty<ZoneCardRef>(), null, null);
            Assert.AreEqual(0.0, Counter());
            snap.Stack.Add(BoardChange(ActionVerb.TerminateSelectedStackEntry, null, 1));
            Assert.IsTrue(Counter() > 70);
        }

        public void TestVisibleStackCannotSpendTheSameShieldMarkerTwice()
        {
            var snap = Snap();
            FieldCardOf(snap, "ours", 1, defense: 2);
            var card = snap.Zones[^1];
            card.Counters[GameMarkers.Shield] = 1;
            var first = BoardChange(ActionVerb.DealDamage, "ours");
            first.FixedTargetDamage = 2;
            var second = BoardChange(ActionVerb.DealDamage, "ours");
            second.FixedTargetDamage = 2;
            snap.Stack.AddRange(new[] { first, second,
                BoardChange(ActionVerb.SpendShieldToTerminateCause, "ours", 0),
                BoardChange(ActionVerb.SpendShieldToTerminateCause, "ours", 1) });
            Assert.IsTrue(new BotTactics(snap, 1).Shield("ours") > 70);
            card.Counters[GameMarkers.Shield] = 2;
            Assert.AreEqual(0.0, new BotTactics(snap, 1).Shield("ours"));
        }

        public void TestVisibleStackRecalculatesSpiritAfterAttachmentLeaves()
        {
            var snap = Snap();
            FieldCardOf(snap, "ours", 1, defense: 2);
            snap.Zones[^1].SpiritActive = true;
            snap.Zones.Add(new ZoneCardRef { Uid = "domain", ControllerId = 1, Zone = CardZone.AttachedZone,
                ZoneDetailId = "area1", AttachedToUid = "ours", MagicDomains = { MagicDomain.Mind } });
            var hit = BoardChange(ActionVerb.DealDamage, "ours");
            hit.FixedTargetDamage = 2;
            snap.Stack.AddRange(new[] { hit, BoardChange(ActionVerb.Destroy, "domain") });
            Assert.IsTrue(new BotTactics(snap, 1).Shield("ours") > 70);
            snap.Stack.Reverse();
            Assert.AreEqual(0.0, new BotTactics(snap, 1).Shield("ours"));
        }

        public void TestVisibleStackWaitsOnDuplicateTapAndFindsAnAlternativeTarget()
        {
            var snap = Snap(phase: TurnManager.TurnPhase.ActionSecond);
            FieldCardOf(snap, "first", 2);
            FieldCardOf(snap, "second", 2);
            snap.Stack.Add(BoardChange(ActionVerb.Tap, "first"));
            var tap = new EffectData { Actions = { new EffectAction { Verb = ActionVerb.Tap } } };
            var tactics = new BotTactics(snap, 1);
            double first = tactics.FastRemovalTiming("first", "tap", tap, false);
            double second = tactics.FastRemovalTiming("second", "tap", tap, false);
            Assert.IsTrue(first < 0 && second > first);
            tap.ActivateWindow = "快速";
            AddAbility(snap, "tapper", "tap", needsSelection: true);
            var options = new AbilityTargetSnap { SourceUid = "tapper", EffectId = "tap", TargetUids = { "first", "second" } };
            snap.View.AbilityTargets.Add(options);
            var context = new BotBrain.ActionContext { AbilityOf = (_, _) => tap };
            Assert.AreEqual("second", BotBrain.DecideAction(snap, 1, context: context).Value.Args[2]);
            options.TargetUids.Remove("second");
            Assert.AreEqual(PlayerIntent.Kind.Pass, BotBrain.DecideAction(snap, 1, context: context).Value.Kind);
            snap.Stack.Insert(0, BoardChange(ActionVerb.Untap, "first"));
            Assert.IsTrue(new BotTactics(snap, 1).FastRemovalTiming("first", "tap", tap, false) < 0);
            snap.Stack.Clear();
            Assert.AreEqual(0.0, new BotTactics(snap, 1).FastRemovalTiming("first", "tap", tap, false));
        }

        public void TestVisibleStackRespondsToProtectionBeforeItResolves()
        {
            var snap = Snap();
            FieldCardOf(snap, "enemy", 2);
            snap.Stack.Add(BoardChange(ActionVerb.PreventDamage, "enemy"));
            var damage = new EffectData { Actions = { new EffectAction { Verb = ActionVerb.DealDamage, Args = { "2" } } } };
            Assert.IsTrue(new BotTactics(snap, 1).FastRemovalTiming("enemy", "spell", damage, false) > 0);
            snap.Stack[0].BoardChange = snap.Stack[0].BoardChange with { AlreadyInvalid = true };
            Assert.AreEqual(0.0, new BotTactics(snap, 1).FastRemovalTiming("enemy", "spell", damage, false));
        }

        public void TestVisibleStackProjectionIsSerializedAndHiddenEntriesAreRedacted()
        {
            var stack = new global::StackManager();
            try
            {
                StackEntry TapEntry(bool secret) => new()
                {
                    OwnerId = 2, IsCard = true, PlayFaceDown = secret, TargetCardUid = "enemy",
                    EffectDataEffect = new EffectData { Actions = { new EffectAction { Verb = ActionVerb.Tap } } },
                };
                var publicTap = TapEntry(false);
                stack.Push(publicTap);
                stack.Push(TapEntry(true));
                stack.Push(new StackEntry
                {
                    OwnerId = 1, ChosenStackEntry = publicTap,
                    EffectDataEffect = new EffectData { Actions = {
                        new EffectAction { Verb = ActionVerb.TerminateSelectedStackEntry },
                    } },
                });
                var snap = Snap();
                snap.Stack = stack.ToSnapshot();
                var filtered = SnapshotFilter.ForPlayer(snap, 1);
                var roundTrip = SnapshotSerializer.Deserialize(SnapshotSerializer.Serialize(filtered));
                Assert.AreEqual(new StackBoardChangeSnap(ActionVerb.Tap, "enemy", null, false, false), roundTrip.Stack[0].BoardChange);
                Assert.IsTrue(roundTrip.Stack[1].FaceDown);
                Assert.IsTrue(roundTrip.Stack[1].BoardChange == null);
                Assert.AreEqual(0, roundTrip.Stack[2].BoardChange.CounterIndex.Value);
            }
            finally { stack.Free(); }
        }

        public void TestControlValuesAnUntappedTemporaryManaProducerOnAnAttachment()
        {
            var snap = Snap();
            snap.Players[1].EstablishAssetCount = 0;
            snap.Zones.Add(new ZoneCardRef { Uid = "asset", Zone = CardZone.AssetZone, ControllerId = 2, ZoneOwnerId = 2 });
            var template = JzWmFixture.Load("JC", "JC115_beiyongzijin");
            var producer = new ZoneCardRef { Uid = "producer", TemplateUid = template.UID, Zone = CardZone.AttachedZone,
                ZoneOwnerId = 2, ControllerId = 2 };
            snap.Zones.Add(producer);
            var threat = new PlayerCardData { Cost = 2, CategoryFlag = CardCategory.Character, Power = 4 };
            var known = new BotOpponentInfo { Mana = 1, Hand = new[] { new BotKnownCard(threat, CardZone.Hand, null, 2, null) } };
            var tap = new EffectData { Actions = { new EffectAction { Verb = ActionVerb.Tap } } };
            Assert.IsTrue(new BotTactics(snap, 1, opponent: known).ControlGain(producer.Uid, tap) > 10);
            producer.IsTapped = true;
            Assert.AreEqual(0.0, new BotTactics(snap, 1, opponent: known).ControlGain(producer.Uid, tap));
        }

        public void TestRemovingAHostValuesProtectedAndUnprotectedAttachmentsInTheChain()
        {
            var snap = Snap();
            FieldCardOf(snap, "host", 2);
            var template = JzWmFixture.Load("JC", "JC115_beiyongzijin");
            snap.Zones.Add(new ZoneCardRef { Uid = "first", TemplateUid = template.UID, Zone = CardZone.AttachedZone,
                ZoneDetailId = "area1", AttachedToUid = "host", ControllerId = 2 });
            var second = new ZoneCardRef { Uid = "second", TemplateUid = template.UID, Zone = CardZone.AttachedZone,
                ZoneDetailId = "area1", AttachedToUid = "first", ControllerId = 2 };
            snap.Zones.Add(second);
            double full = new BotTactics(snap, 1).DistrictSweep("area1");
            second.GrantedKeywords.Add("永恒");
            Assert.AreEqual(0.0, new BotTactics(snap, 1).AttachmentRemovalValue(second));
            Assert.AreEqual(full, new BotTactics(snap, 1).DistrictSweep("area1"));
            snap.Zones.Remove(second);
            Assert.IsTrue(new BotTactics(snap, 1).DistrictSweep("area1") < full);
        }

        public void TestBlueConcealsOnlyWhenTheHostWouldOtherwiseBeLost()
        {
            var snap = Snap();
            FieldCardOf(snap, "host", 1, defense: 4);
            var host = snap.Zones.Last();
            host.TemplateUid = "BH018_yihuaegui";
            var blood = HandCard(snap, "blood");
            blood.TemplateUid = "BQ040_xianxue";
            var entry = new StackEntrySnap { ControllerId = 2, Impact = StackImpact.Damage, FixedTargetDamage = 1,
                Targets = { new StackTargetSnap { CardUid = host.Uid } } };
            snap.Stack.Add(entry);
            Assert.AreEqual(0.0, new BotTactics(snap, 1).BlueConcealResponse(host.Uid));
            entry.FixedTargetDamage = 4;
            Assert.IsTrue(new BotTactics(snap, 1).BlueConcealResponse(host.Uid) >= 59);
            snap.Zones.Remove(blood);
            Assert.AreEqual(0.0, new BotTactics(snap, 1).BlueConcealResponse(host.Uid));
        }

        public void TestRevivalCloseProtectsNextTurnAndWinsBeforeDeckOut()
        {
            var s = Snap(phase: TurnManager.TurnPhase.CombatStrength);
            s.CombatAreaNo = 1;
            s.Players[0].VictoryThreshold = 8;
            var council = new ZoneCardRef { Uid = "c", Zone = CardZone.CouncilZone, ZoneOwnerId = 1 };
            council.Counters[Script.Manager.CouncilMarks.Secret] = 6;
            s.Zones.Add(council);
            var area = new ZoneCardRef { Uid = "area1", ZoneDetailId = "1", TemplateUid = "DQ024_bali" };
            s.AreaCards.Add(area);
            var region = (AreaCardData)Script.IO.CardTemplateLookup.ResolveByUid(area.TemplateUid);
            s.AreaMarks.Add(new AreaMarkSnap { AreaUid = area.Uid, P1 = region.RequiredPower - 1 });
            FieldCardOf(s, "fleet", 1);
            s.Zones[^1].CurrentPower = 2;
            s.Zones[^1].CurrentInvestigation = 2;
            for (int n = 0; n < 11; n++) HandCard(s, $"deck{n}").Zone = CardZone.Deck;
            HandCard(s, "foe", 2).IsHidden = true;
            BotTactics Plan() => new(s, 1, BotTactics.RevivalEndStyle);
            Assert.IsTrue(Plan().SkipRevivalTrigger(BotTactics.JudgeDraw));
            Assert.IsTrue(Plan().TapToKeepDistrict("fleet"));
            Assert.IsFalse(new BotTactics(s, 1, BotTactics.FleetControl).TapToKeepDistrict("fleet"));
            for (int n = 0; n < 6; n++) HandCard(s, $"held{n}");
            Assert.IsFalse(Plan().TapToKeepDistrict("fleet"));
            FieldCardOf(s, "unknown", 2);
            s.Zones[^1].IsHidden = s.Zones[^1].IsCovert = true;
            s.Zones[^1].ZoneDetailId = "area2";
            Assert.IsTrue(Plan().TapToKeepDistrict("fleet"));
            s.Players[0].ScoreTotal = 5;
            Assert.IsFalse(Plan().TapToKeepDistrict("fleet"));
            Assert.IsTrue(Plan().RevivalMark("area1") >= 180);
            for (int n = 11; n < 25; n++) HandCard(s, $"deck{n}").Zone = CardZone.Deck;
            s.Players[0].ScoreTotal = 0;
            Assert.IsFalse(Plan().SkipRevivalTrigger(BotTactics.JudgeDraw));
        }

        public void TestRevivalDistrictTimingAndZeroMana()
        {
            var s = Snap(phase: TurnManager.TurnPhase.CombatStrength);
            s.TurnCount = 9;
            s.CombatAreaNo = 1;
            var area = new ZoneCardRef { Uid = "area1", ZoneDetailId = "1", TemplateUid = "DQ024_bali" };
            s.AreaCards.Add(area);
            var region = (AreaCardData)Script.IO.CardTemplateLookup.ResolveByUid(area.TemplateUid);
            s.AreaMarks.Add(new AreaMarkSnap { AreaUid = area.Uid, P1 = region.RequiredPower - 1 });
            s.Players[0].VictoryThreshold = s.Players[1].VictoryThreshold = 8;
            FieldCardOf(s, "fleet", 1);
            s.Zones[^1].TemplateUid = "BQ059_yierjizhandoujiqun";
            s.Zones[^1].CurrentPower = 2;
            BotTactics Plan() => new(s, 1, BotTactics.RevivalStyle);
            Assert.IsTrue(Plan().TapToKeepDistrict("fleet"));
            var options = new ActivationCostOptions(ActivationCostSlot.VariableMana, 7, false, false, new());
            Assert.AreEqual(0, Plan().ActivationPlans("fleet", BotTactics.Fleet, null, new[] { options }).Single().Variable ?? -1);
            var last = HandCard(s, "last");
            last.Zone = CardZone.Deck;
            Assert.IsTrue(Plan().StopOptionalDraw);
            Assert.IsFalse(Plan().TapToKeepDistrict("fleet"));
            s.Zones.Remove(last);
            s.Players[0].ScoreTotal = 7;
            Assert.IsFalse(Plan().TapToKeepDistrict("fleet"));
            s.Players[0].ScoreTotal = 0;
            FieldCardOf(s, "enemy", 2);
            s.Zones[^1].CurrentPower = 1;
            s.AreaMarks[0].P2 = region.RequiredPower - 1;
            Assert.IsFalse(Plan().TapToKeepDistrict("fleet"));
            s.CurrentPhase = (int)TurnManager.TurnPhase.ActionSecond;
            Assert.IsTrue(Plan().DelayUntilCombat(false, true));
            Assert.IsFalse(Plan().DelayUntilCombat(true, true));
            s.CurrentPhase = (int)TurnManager.TurnPhase.CombatInvestigation;
            Assert.IsFalse(Plan().DelayUntilCombat(false, true));
        }

        public void TestRevivalPreservesBidAndChoosesByBoard()
        {
            var s = Snap();
            HandCard(s, "expert").TemplateUid = "BQ082_duyaozhuanjiasaibasidian";
            var bid = HandCard(s, "bid");
            bid.TemplateUid = "LC014_midalun";
            var fleet = HandCard(s, "fleet");
            fleet.TemplateUid = "BQ059_yierjizhandoujiqun";
            var judge = HandCard(s, "judge");
            judge.TemplateUid = "CQ010_zhusudelanapishentimu";
            HandCard(s, "enemy-hand", 2).IsHidden = true;
            BotTactics Plan() => new(s, 1, BotTactics.RevivalStyle);
            Assert.IsTrue(Plan().RevivalDiscard(judge) > Plan().RevivalDiscard(bid));
            fleet.Zone = judge.Zone = CardZone.Graveyard;
            Assert.IsTrue(Plan().RevivalDiscard(bid) < 0);
            double Score(ZoneCardRef c) => Plan().RevivalValue(c, "area1", BotTactics.Expert);
            Assert.IsTrue(Score(judge) > Score(fleet));
            for (int n = 0; n < 4; n++)
            {
                FieldCardOf(s, $"enemy{n}", 2);
                s.Zones[^1].CurrentStrength = 1;
            }
            Assert.IsTrue(Score(fleet) > Score(judge));
        }

        public void TestPoolSilencerWaitsForLocalVisibleArrival()
        {
            var s = Snap();
            FieldCardOf(s, "silencer", 1);
            var unit = s.Zones.Last();
            unit.TemplateUid = "XQ001_lianhuijinyinshi";
            unit.IsCovert = true;
            int? Reveal() => new BotTactics(s, 1, BotTactics.SilencerVersion).SilencerReveal(unit, false);
            Assert.IsTrue(Reveal() == 0);
            var e = new StackEntrySnap { ControllerId = 2, SourceUid = "foe",
                BoardArrival = new StackArrivalSnap("area1", null, false, false) };
            s.Stack.Add(e);
            Assert.IsTrue(Reveal() == 0);
            e.SourceTemplateUid = "JC052_zhongyandeshikoudi";
            Assert.IsTrue(Reveal() > 0);
            e.BoardArrival = new StackArrivalSnap("area2", null, false, false);
            Assert.IsTrue(Reveal() == 0);
        }

        public void TestPoolFangOnlyPaysForLoadedFriendlyNightmare()
        {
            var s = Snap();
            FieldCardOf(s, "token", 1, 1);
            s.Zones.Last().TemplateUid = "TK005_mengyan";
            var fang = new ZoneCardRef { Uid = "fang", OwnerId = 1, Zone = CardZone.SealedZone,
                TemplateUid = "JC100_jianyahuanxiang", SealedByUid = "token" };
            s.Zones.Add(fang);
            bool Pay() => new BotTactics(s, 1, BotTactics.NightmareVersion).RadioFangPay(fang);
            Assert.IsFalse(Pay());
            s.Zones.Add(new ZoneCardRef { Uid = "dream", OwnerId = 1, Zone = CardZone.SealedZone,
                TemplateUid = "XQ041_qidizhimeng", SealedByUid = "token" });
            Assert.IsTrue(Pay());
            s.Zones[0].TemplateUid = "WM004_xiangweizhuanhuashi";
            Assert.IsFalse(Pay());
        }

        public void TestRadioKeepsRebirthWhenLibraryRunsLow()
        {
            var snap = Snap();
            var mother = HandCard(snap, "mother");
            mother.TemplateUid = "WM071_beilandanna";
            var t = new BotTactics(snap, 1, BotTactics.RadioStyle);
            Assert.IsTrue(t.RadioAsset(mother) < -100);
            Assert.IsTrue(t.RadioMaterial(mother, BotTactics.RadioCurb, 1) > 100);
            for (int n = 0; n < 16; n++) HandCard(snap, $"deck{n}").Zone = CardZone.Deck;
            t = new BotTactics(snap, 1, BotTactics.RadioStyle);
            Assert.IsTrue(t.RadioAsset(mother) > 0);
            Assert.IsTrue(t.RadioMaterial(mother, BotTactics.RadioCurb, 1) <= 0);
        }

        public void TestRadioPlannedPaymentAndLastActivation()
        {
            var snap = Snap();
            foreach (var (uid, template) in new[] { ("anchor", "WM004_xiangweizhuanhuashi"),
                ("radio", "WM095_wuyediantai") })
            {
                FieldCardOf(snap, uid, 1);
                snap.Zones[^1].TemplateUid = template;
            }
            for (int n = 0; n < 16; n++) HandCard(snap, $"deck{n}").Zone = CardZone.Deck;
            HandCard(snap, "cheap").TemplateUid = "JC005_liejieshu";
            HandCard(snap, "dream").TemplateUid = "XQ041_qidizhimeng";
            var options = new ActivationCostOptions(ActivationCostSlot.Cards, 1, false, false,
                new() { new("cheap", ActionVerb.Discard), new("dream", ActionVerb.Discard) });
            var tactics = new BotTactics(snap, 1, BotTactics.RadioStyle);
            var plan = tactics.ActivationPlans("anchor", BotTactics.RadioReturn, null, new[] { options }).First();
            Assert.AreEqual("dream", plan.Materials[ActivationCostSlot.Cards].Single().Uid);
            snap.Zones.Add(new ZoneCardRef { Uid = "seal", OwnerId = 1, SealedByUid = "anchor", Zone = CardZone.SealedZone });
            snap.Stack.Add(new StackEntrySnap { SourceUid = "anchor", ControllerId = 1, EffectId = BotTactics.RadioReturn });
            tactics = new BotTactics(snap, 1, BotTactics.RadioStyle);
            const string flash = "WM004_2_QuickFlickerSelf";
            Assert.IsTrue(tactics.RadioActivation("anchor", BotTactics.RadioReturn, 2, true, 2) > 0);
            Assert.IsTrue(tactics.RadioActivation("anchor", flash, 2, true, 2) == 0);
            Assert.IsTrue(tactics.RadioActivation("anchor", BotTactics.RadioReturn, 2, true, 1) == 0);
            Assert.IsTrue(tactics.RadioActivation("anchor", flash, 2, true, 1) > 0);
            snap.Zones.RemoveAt(snap.Zones.Count - 1);
            Assert.IsTrue(new BotTactics(snap, 1, BotTactics.RadioStyle).RadioActivation("anchor", flash, 2, true, 2) == 0);
        }

        public void TestRadioAnchorFlickersToRecoverSealedCardsOnce()
        {
            const string flicker = "WM004_2_QuickFlickerSelf";
            var snap = Snap();
            FieldCardOf(snap, "anchor", 1);
            snap.Zones.Last().TemplateUid = "WM004_xiangweizhuanhuashi";
            snap.Zones.Add(new ZoneCardRef { Uid = "sealed", Zone = CardZone.SealedZone, OwnerId = 1, SealedByUid = "anchor" });
            snap.Stack.Add(new StackEntrySnap { SourceUid = "anchor", ControllerId = 1,
                EffectId = "WM004_3_QuickDiscardReturnSelf" });
            Assert.AreEqual(0.0, new BotTactics(snap, 1).RadioAnchorAbility("anchor", flicker, 1));
            Assert.IsTrue(new BotTactics(snap, 1).RadioAnchorAbility("anchor", flicker, 2) > 0);
            snap.Stack.Add(new StackEntrySnap { SourceUid = "anchor", ControllerId = 1, EffectId = flicker });
            Assert.AreEqual(0.0, new BotTactics(snap, 1).RadioAnchorAbility("anchor", flicker, 2));
        }

        public void TestRadioRecoversTwoReusableSealsAtEndOfTurnWhenHandHasSpace()
        {
            const string flicker = "WM004_2_QuickFlickerSelf";
            var snap = Snap(phase: TurnManager.TurnPhase.EndRecover);
            foreach (var (uid, template) in new[] { ("anchor", "WM004_xiangweizhuanhuashi"),
                ("shepherd", "WM066_yuanchumuzhebeilasikesi"), ("radio", "WM095_wuyediantai") })
            {
                FieldCardOf(snap, uid, 1);
                snap.Zones[^1].TemplateUid = template;
            }
            for (int i = 0; i < 2; i++) snap.Zones.Add(new ZoneCardRef
                { Uid = $"seal-{i}", Zone = CardZone.SealedZone, OwnerId = 1, SealedByUid = "anchor", GrantedKeywords = { "传闻" } });
            double Score() => new BotTactics(snap, 1, "rumor-radio").RadioAnchorAbility("anchor", flicker, 2);
            Assert.IsTrue(Score() > 0);
            snap.Players[0].HandLimit = 2;
            HandCard(snap, "held");
            Assert.AreEqual(0d, Score());
        }

        public void TestCommitteeHealsTraumaButDoesNotSpendTheLastSecretWithoutBenefit()
        {
            var snap = Snap();
            var council = new ZoneCardRef { Zone = CardZone.CouncilZone, ZoneOwnerId = 1 };
            council.Counters[Script.Manager.CouncilMarks.Secret] = 1;
            snap.Zones.Add(council);
            FieldCardOf(snap, "committee", 1);
            FieldCardOf(snap, "ally", 1);
            Assert.AreEqual(0.0, new BotTactics(snap, 1).CommitteeHeal("committee"));
            snap.Zones.Last().Trauma = 3;
            Assert.IsTrue(new BotTactics(snap, 1).CommitteeHeal("committee") > 18);
        }

        public void TestMutantDeclinesTappingTheHostWhenItWouldLoseTheWinningClaim()
        {
            var snap = Snap();
            snap.Players[0].ScoreTotal = 4;
            snap.Players[0].VictoryThreshold = 8;
            snap.AreaCards.Add(new ZoneCardRef { Uid = "area1", ZoneDetailId = "1", TemplateUid = "DQ024_bali" });
            snap.AreaMarks.Add(new AreaMarkSnap { AreaUid = "area1", P1 = 3 });
            FieldCardOf(snap, "host", 1);
            snap.Zones.Last().CurrentPower = 1;
            snap.Zones.Add(new ZoneCardRef { Uid = "mutant", Zone = CardZone.SealedZone, SealedByUid = "host" });
            Assert.IsFalse(new BotTactics(snap, 1).MutantTap("mutant"));
            FieldCardOf(snap, "support", 1);
            snap.Zones.Last().CurrentPower = 1;
            Assert.IsTrue(new BotTactics(snap, 1).MutantTap("mutant"));
        }

        public void TestBotTormentAccountsForBothSidesAndUsesAnAlreadyWoundedVictim()
        {
            var snap = Snap();
            var council = new ZoneCardRef { Zone = CardZone.CouncilZone, ZoneOwnerId = 1 };
            council.Counters[Script.Manager.CouncilMarks.Secret] = 2;
            snap.Zones.Add(council);
            FieldCardOf(snap, "hurt-enemy", 2, defense: 4);
            snap.Zones.Last().Trauma = 1;
            snap.Zones.Last().CurrentPower = 5;
            FieldCardOf(snap, "fresh-enemy", 2, defense: 4);
            Assert.IsTrue(new BotTactics(snap, 1).Torment("spell", 3) > 0);
            var choice = Req(ChoiceRequest.Kind.SelectTarget);
            choice.PlayerId = 2;
            choice.SourceEffectId = "XG033_1_TraumaDuelAndDestroy";
            choice.OptionUids.AddRange(new[] { "fresh-enemy", "hurt-enemy" });
            Assert.AreEqual("hurt-enemy", BotBrain.DecideChoice(choice, snap, 2).SelectedUid);

            FieldCardOf(snap, "hurt-ally", 1, defense: 3);
            snap.Zones.Last().Trauma = 1;
            snap.Zones.Last().CurrentPower = 10;
            Assert.AreEqual(0.0, new BotTactics(snap, 1).Torment("spell", 3));
        }

        public void TestBotValuesBothSidesOfADistrictSweepAndAttachmentSacrifice()
        {
            var snap = Snap();
            FieldCardOf(snap, "enemy", 2);
            snap.Zones.Last().CurrentPower = 5;
            FieldCardOf(snap, "friend", 1);
            snap.Zones.Last().CurrentPower = 2;
            Assert.IsTrue(new BotTactics(snap, 1).DistrictSweep("area1") > 0);
            snap.Zones.Last().CurrentPower = 6;
            Assert.IsTrue(new BotTactics(snap, 1).DistrictSweep("area1") < 0);

            var weak = new ZoneCardRef { Uid = "weak", Zone = CardZone.AttachedZone, ControllerId = 1 };
            var strong = new ZoneCardRef { Uid = "strong", Zone = CardZone.AttachedZone, ControllerId = 1,
                TemplateUid = "JC078_guangnengdun" };
            var safeEnemy = new ZoneCardRef { Uid = "safe", Zone = CardZone.AttachedZone, ControllerId = 2 };
            safeEnemy.GrantedKeywords.Add("永恒");
            snap.Zones.AddRange(new[] { weak, strong, safeEnemy });
            var request = Req(ChoiceRequest.Kind.SelectTarget);
            request.SourceEffectId = "BQ108_1_EachSacrificeAttachmentAndCurb1";
            request.OptionUids.AddRange(new[] { weak.Uid, strong.Uid });
            snap.Zones.Add(new ZoneCardRef { Zone = CardZone.SealedZone, SealedByUid = weak.Uid, OwnerId = 1 });
            Assert.AreEqual(weak.Uid, BotBrain.DecideChoice(request, snap, 1).SelectedUid);
            Assert.AreEqual(0.0, new BotTactics(snap, 1).Wildfire(1));
        }

        public void TestBotUsesInformedDeckCostAndAvoidsWasteInLostDuels()
        {
            var snap = Snap();
            var guess = Req(ChoiceRequest.Kind.NumberInput);
            guess.SourceEffectId = "JC083_A_GuessTopDeckCost";
            guess.NumberMax = 20;
            var known = new BotOpponentInfo
            {
                OwnDeck = new[] { new BotKnownCard(new PlayerCardData { Cost = 6 }, CardZone.Deck, null, 6, 0) },
                ChosenDuelStrength = 9,
            };
            ChoiceResult Choose(ChoiceRequest request, BotOpponentInfo info) => BotBrain.DecideChoice(request, snap, 1,
                uid => uid == "expendable" ? 9 : 2, null, null, null, BotDifficulty.Medium, null, info);
            Assert.AreEqual(3, Choose(guess, null).SelectedAmounts[0]);
            Assert.AreEqual(6, Choose(guess, known).SelectedAmounts[0]);

            var duel = Req(ChoiceRequest.Kind.SelectHandCard);
            duel.OptionUids.AddRange(new[] { "useful", "expendable" });
            duel.SecretDuelScores = new List<int> { 8, 2 };
            Assert.AreEqual("expendable", Choose(duel, known).SelectedUid);
            duel.SecretDuelScores[0] = 9;
            Assert.AreEqual("useful", Choose(duel, known).SelectedUid);
        }

        public void TestHardLibraryKeepsObservedSlotsAndOnlyChangesItsDeck()
        {
            var game = JzWmFixture.Game();
            var manager = game.DeckManager;
            var deck = manager.GetDeckPlayer1();
            deck.Clear();
            Script.Game.Entities.CardInstance Card(string name, int strength)
            {
                var template = JzWmFixture.Probe(name);
                template.Strength = strength;
                return game.CardManager.CreateCardInstance(template, 1);
            }
            var observed = Card("observed", 0);
            var weak = Card("weak", 1);
            var best = Card("best", 6);
            var otherDeck = manager.GetPlayer2DeckData();
            deck.AddRange(new[] { observed, weak, best });
            manager.PeekPlayer1(1);
            manager.BotLibrary.Configure(1, (candidate, _) => candidate.PlayerTemplate.Strength);

            manager.PrepareBotDeck(1, Script.Game.BotLibraryPurpose.Duel);
            Assert.IsTrue(deck.SequenceEqual(new[] { observed, best, weak }));
            Assert.IsTrue(otherDeck.SequenceEqual(manager.GetDeckPlayer2()), "只有困难 BOT 自己的牌库可重排");
            Assert.AreEqual(observed, manager.DrawPlayer1());
            Assert.AreEqual(best, manager.DrawPlayer1());
            Assert.AreEqual(weak, manager.DrawPlayer1());

            deck.AddRange(new[] { weak, best, observed });
            manager.BotLibrary.Observe(1, observed);
            manager.ShufflePlayer1();
            Assert.IsFalse(manager.BotLibrary.IsObserved(1, observed), "洗牌后清除已知牌位");
        }

        public void TestHardDrawBatchDiversifiesUnseenCardsAcrossPinnedSlots()
        {
            var game = JzWmFixture.Game();
            var manager = game.DeckManager;
            var deck = manager.GetDeckPlayer1();
            deck.Clear();
            var high = JzWmFixture.Probe("shared-template");
            var alternative = JzWmFixture.Probe("alternative");
            var a = game.CardManager.CreateCardInstance(high, 1);
            var b = game.CardManager.CreateCardInstance(high, 1);
            var c = game.CardManager.CreateCardInstance(alternative, 1);
            deck.AddRange(new[] { a, b, c });
            manager.BotLibrary.Observe(1, a);
            manager.BotLibrary.ConfigureContext(1, (card, request) =>
                (card.PlayerTemplate == high ? 10 : 5) - request.AdditionalCopies * 8);
            Assert.AreEqual(2, game.TurnManager.DrawCardsForPlayer(1, 2));
            Assert.AreEqual(CardZone.Hand, a.CurrentZone);
            Assert.AreEqual(CardZone.Hand, c.CurrentZone);
            Assert.AreEqual(b, deck.Single());
        }

        public void TestHardMixedSearchReservesOneUsefulHandCardAndMillsOnlyWithinTheRevealedSegment()
        {
            var game = JzWmFixture.Game();
            var manager = game.DeckManager;
            var deck = manager.GetDeckPlayer1();
            deck.Clear();
            var cards = Enumerable.Range(0, 5).Select(i => game.CardManager.CreateCardInstance(JzWmFixture.Probe("mixed_tail_" + i), 1)).ToArray();
            deck.AddRange(cards);
            manager.BotLibrary.Observe(1, cards[1]);
            manager.BotLibrary.ConfigureContext(1, (card, request) => request.Purpose == Script.Game.BotLibraryPurpose.Graveyard
                ? card == cards[4] ? 10 : 0
                : card == cards[3] ? 10 : 0);
            manager.PrepareBotDeck(1, new Script.Game.BotLibraryRequest(Script.Game.BotLibraryPurpose.Search,
                Count: 3, KeepBeforeMill: 1), card => card != cards[4]);
            Assert.IsTrue(deck.Take(3).SequenceEqual(new[] { cards[3], cards[1], cards[4] }));
            Assert.IsTrue(deck.Skip(3).SequenceEqual(new[] { cards[0], cards[2] }));
        }

        public void TestHardAnglicanPrioritizesTheFirstMeditatorOnlyOnItsEarlyCurve()
        {
            CardInstance Pick(int turn, bool duplicateInHand, out CardInstance meditator)
            {
                var game = JzWmFixture.Game();
                game.TurnManager.TurnCount = turn;
                var manager = game.DeckManager;
                var deck = manager.GetDeckPlayer1();
                deck.Clear();
                var ordinary = JzWmFixture.Probe("curve_ordinary");
                ordinary.Strength = 7;
                var target = JzWmFixture.Probe("XQ028_curve");
                target.UID = "XQ028_curve";
                meditator = game.CardManager.CreateCardInstance(target, 1);
                deck.AddRange(new[] { game.CardManager.CreateCardInstance(ordinary, 1), meditator });
                if (duplicateInHand)
                    game.ZoneManager.MoveToHand(game.CardManager.CreateCardInstance(target, 1), 1);
                HardBotLibraryPolicy.Attach(game, 1, "white-anglican");
                manager.PrepareBotDeck(1, Script.Game.BotLibraryPurpose.Draw);
                return deck[0];
            }
            Assert.AreEqual(Pick(2, false, out var early), early);
            Assert.IsTrue(Pick(2, true, out var repeated) != repeated);
            Assert.IsTrue(Pick(4, false, out var late) != late);
        }

        public void TestHardDrawPrefersAnAffordableCounterAgainstPublicThreatWithoutMovingObservedSlot()
        {
            var game = JzWmFixture.Game();
            game.TurnManager.TurnCount = 2;
            var manager = game.DeckManager;
            var deck = manager.GetDeckPlayer1();
            deck.Clear();
            var neutral = new PlayerCardData { UID = "probe_neutral", CategoryFlag = CardCategory.Sorcery, Cost = 0,
                EffectDataList = { new EffectData { Timing = EffectTiming.OnSorceryCast, PlayTiming = PlayTiming.Response,
                    Actions = { new EffectAction { Verb = ActionVerb.Gain } } } } };
            var answer = new PlayerCardData { UID = "probe_counter", CategoryFlag = CardCategory.Sorcery, Cost = 0,
                EffectDataList = { new EffectData { Timing = EffectTiming.OnSorceryCast, PlayTiming = PlayTiming.Response,
                    Actions = { new EffectAction { Verb = ActionVerb.TerminateStackPlay } } } } };
            var pinned = game.CardManager.CreateCardInstance(neutral, 1);
            var ordinary = game.CardManager.CreateCardInstance(neutral, 1);
            var counter = game.CardManager.CreateCardInstance(answer, 1);
            deck.AddRange(new[] { pinned, ordinary, counter });
            for (int i = 0; i < 3; i++)
            {
                var asset = game.CardManager.CreateCardInstance(JzWmFixture.Probe("tail_asset_" + i), 2);
                game.ZoneManager.MoveToAsset(asset, 2);
                var held = game.CardManager.CreateCardInstance(JzWmFixture.Probe("tail_held_" + i), 2);
                game.ZoneManager.MoveToHand(held, 2);
            }
            manager.BotLibrary.Observe(1, pinned);
            HardBotLibraryPolicy.Attach(game, 1);
            game.TurnManager.DrawCardsForPlayer(1, 2);
            Assert.AreEqual(CardZone.Hand, pinned.CurrentZone);
            Assert.AreEqual(CardZone.Hand, counter.CurrentZone);
            Assert.AreEqual(ordinary, deck.Single());
        }

        public void TestHardPlacementPrefersTheCardThatCanFlipTheTargetDistrict()
        {
            var game = JzWmFixture.Game();
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            var strength = JzWmFixture.Probe("strength");
            strength.Strength = 4;
            var power = JzWmFixture.Probe("power");
            power.Power = 1;
            var enemy = JzWmFixture.Probe("enemy");
            enemy.Strength = 8;
            JzWmFixture.Field(game, enemy, 2);
            var manager = game.DeckManager;
            var deck = manager.GetDeckPlayer1();
            deck.Clear();
            var first = game.CardManager.CreateCardInstance(strength, 1);
            var second = game.CardManager.CreateCardInstance(power, 1);
            deck.AddRange(new[] { first, second });
            HardBotLibraryPolicy.Attach(game, 1);
            manager.PrepareBotDeck(1, new Script.Game.BotLibraryRequest(Script.Game.BotLibraryPurpose.Placement,
                AreaUid: JzWmFixture.Area(game)));
            Assert.AreEqual(second, deck[0]);
        }

        public void TestHardPlannerRanksThreeAffordableIndependentActions()
        {
            var snap = Snap();
            var tactics = new BotTactics(snap, 1);
            string Decide(BotDifficulty difficulty)
            {
                var context = new BotBrain.ActionContext { Difficulty = difficulty, TemplateOf = _ => null,
                    PlayCost = uid => uid == "expensive" ? 2 : 1 };
                var planner = new BotTurnPlanner(snap, 1, 3, new List<ZoneCardRef>(), context, tactics);
                foreach (var (uid, value) in new[] { ("expensive", 80), ("first", 74), ("second", 73), ("third", 70) })
                    planner.Add(new BotBrain.PlannedAction { Kind = PlayerIntent.Kind.PlayCard, Key = "play:" + uid, Args = new[] { uid } }, value);
                return planner.Select(null, 0)?.Args[0];
            }
            Assert.AreEqual("expensive", Decide(BotDifficulty.Medium));
            Assert.AreEqual("first", Decide(BotDifficulty.Hard));
        }

        public void TestHardAgainstHardKnowsCardPoolButNotUnseenOrder()
        {
            var game = JzWmFixture.Game();
            var manager = game.DeckManager;
            var privateCard = game.CardManager.CreateCardInstance(JzWmFixture.Probe("private-hand"), 2);
            game.ZoneManager.MoveToHand(privateCard, 2);
            HardBotLibraryPolicy.Attach(game, 2);
            var observed = manager.PeekPlayer2(1).Single();
            var snap = SnapshotFilter.ForPlayer(game.BuildSnapshot(), 1);
            var view = BotOpponentInfo.Read(game, snap, 1, BotDifficulty.Hard);
            Assert.IsTrue(view.Hand.Any(c => c.Card.UID == "private-hand"));
            Assert.IsFalse(snap.Zones.Any(c => c.TemplateUid == "private-hand"));
            Assert.AreEqual(manager.GetPlayer2DeckCount(), view.OpponentDeck.Count);
            Assert.AreEqual(observed.PlayerTemplate.UID, view.OpponentDeck.Single(c => c.Position == 0).Card.UID);
            Assert.IsTrue(view.OpponentDeck.SkipWhile(c => c.Position.HasValue).Any(c => c.Position == null));
            var medium = BotOpponentInfo.Read(game, snap, 1, BotDifficulty.Medium);
            Assert.IsTrue(medium.OpponentDeck.All(c => c.Position.HasValue));
        }

        public void TestRevealQuoteUsesNativeDiscountWithoutPublishingItToTheOpponent()
        {
            var game = JzWmFixture.Game();
            var template = JzWmFixture.Probe("covert-quote");
            template.Cost = 3;
            var role = JzWmFixture.Field(game, template, 1);
            role.SetCovert(true);
            game.EffectEngine.ApplyCostModification(1, 2, game.TurnManager.TurnCount + 1, "", false,
                renewable: false, sourceUid: null, costScope: "现身");
            var owner = game.BuildSnapshotFor(1);
            var opponent = game.BuildSnapshotFor(2);
            Assert.AreEqual(1, owner.View.BasicPaidRevealQuotes[role.UID]);
            Assert.IsFalse(opponent.View.BasicPaidRevealQuotes.ContainsKey(role.UID));
            foreach (var level in new[] { BotDifficulty.Medium, BotDifficulty.Hard })
            {
                var hidden = BotOpponentInfo.Read(game, opponent, 2, level);
                Assert.AreEqual(0, hidden.CovertCards.Count, "未获检视许可时，不可推断对方的现身费用");
                Assert.IsFalse(hidden.FaceDown.Any(c => c.Card == template));
            }
            var inspector = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC057_jiankongyuan"), 2);
            var allowed = game.BuildSnapshotFor(2);
            Assert.AreEqual(1, BotOpponentInfo.Read(game, allowed, 2, BotDifficulty.Hard)
                .CovertCards.Single(card => card.Area == role.ZoneDetailId).RevealCost);
            inspector.SetTapped(true);
            Assert.AreEqual(0, BotOpponentInfo.Read(game, allowed, 2, BotDifficulty.Hard).CovertCards.Count,
                "授权失效时旧快照也不能继续提供现身情报");
        }

        public void TestBotCannotDistinguishOpposingCovertFacesWithoutInspection()
        {
            var game = JzWmFixture.Game();
            var regular = JzWmFixture.Probe("unknown-covert");
            regular.Cost = 1;
            regular.Strength = 6;
            var enemy = JzWmFixture.Field(game, regular, 2);
            var child = game.CardManager.CreateCardInstance(JzWmFixture.Load("JZ", "JZ072_daoheshenshetongzi"), 2);
            game.ZoneManager.AttachAndRegister(child, null, enemy.ZoneDetailId);
            enemy.SetCovert(true);
            child.SetCovert(true);
            var knownHand = game.CardManager.CreateCardInstance(JzWmFixture.Probe("known-hand"), 2);
            game.ZoneManager.MoveToHand(knownHand, 2);
            void Check(bool canSee)
            {
                var snapshot = game.BuildSnapshotFor(1);
                foreach (var level in new[] { BotDifficulty.Medium, BotDifficulty.Hard })
                {
                    var opponent = BotOpponentInfo.Read(game, snapshot, 1, level);
                    Assert.IsTrue(opponent.Hand.Any(c => c.Card == knownHand.PlayerTemplate), "保留手牌特权");
                    Assert.AreEqual(canSee ? 2 : 0, opponent.CovertCards.Count);
                    Assert.AreEqual(canSee, opponent.FaceDown.Any(c => c.Card == child.PlayerTemplate));
                    Assert.AreEqual(canSee, opponent.FaceDown.Any(c => c.Card == regular));
                    var score = new BotDifficultyPolicy(level, snapshot, 1, opponent).CovertPlacement(enemy.ZoneDetailId);
                    if (canSee) Assert.IsTrue(score < 0, "能检视才可以评估对方暗藏牌面的战斗威胁");
                    else Assert.AreEqual(0.0, score);
                }
            }
            Check(false);
            regular.Cost = 8;
            regular.Strength = 9;
            Check(false);
            var watcher = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC057_jiankongyuan"));
            Check(true);
            watcher.SetTapped(true);
            Check(false);
        }

        public void TestOwnLibraryInventoryIncludesCountsWithoutOpponentCards()
        {
            var game = JzWmFixture.Game();
            var manager = game.DeckManager;
            var own = JzWmFixture.Probe("own-card");
            var opponent = JzWmFixture.Probe("opponent-card");
            manager.GetDeckPlayer1().Clear();
            manager.GetDeckPlayer2().Clear();
            for (int i = 0; i < 2; i++) manager.GetDeckPlayer1().Add(game.CardManager.CreateCardInstance(own, 1));
            manager.GetDeckPlayer2().Add(game.CardManager.CreateCardInstance(opponent, 2));
            var inventory = BotTactics.ReadOwnLibrary(game, game.BuildSnapshotFor(1), 1);
            Assert.AreEqual(1, inventory.Count);
            Assert.AreEqual(2, inventory["own-card"]);
        }

        public void TestDrawLockValuesWhichPlayerWillWinThePendingInvestigation()
        {
            var snap = Snap();
            AddArea(snap, "area1");
            FieldCardOf(snap, "enemy", 2);
            snap.Zones.Last().CurrentInvestigation = 2;
            var lockCard = new PlayerCardData { EffectDataList = { new EffectData
                { StaticEffects = { new StaticEffect { Kind = StaticKind.BlockDrawOutsideDrawStep } } } } };
            Assert.IsTrue(new BotTactics(snap, 1).DrawLockDeployment(lockCard) > 0);
            FieldCardOf(snap, "own", 1);
            snap.Zones.Last().CurrentInvestigation = 3;
            Assert.IsTrue(new BotTactics(snap, 1).DrawLockDeployment(lockCard) < 0);
        }

        public void TestDrawLockCountsTiedInvestigationsOnlyWhileFirstPlayerCanBreakThem()
        {
            var snap = Snap();
            snap.FirstPlayerId = 2;
            for (int i = 1; i <= 2; i++)
            {
                var area = "area" + i;
                AddArea(snap, area);
                for (int player = 1; player <= 2; player++)
                {
                    FieldCardOf(snap, $"role-{i}-{player}", player);
                    snap.Zones.Last().ZoneDetailId = area;
                    snap.Zones.Last().CurrentInvestigation = 1;
                }
            }
            var lockCard = new PlayerCardData { EffectDataList = { new EffectData
                { StaticEffects = { new StaticEffect { Kind = StaticKind.BlockDrawOutsideDrawStep } } } } };
            var enemy = snap.Players[1];
            enemy.RemainingTieBreaks = 2;
            enemy.AvailableMana = 1;
            double one = new BotTactics(snap, 1).DrawLockDeployment(lockCard);
            Assert.IsTrue(one > 0);
            enemy.AvailableMana = 2;
            Assert.AreEqual(one * 2, new BotTactics(snap, 1).DrawLockDeployment(lockCard));
            enemy.TemporaryMana = 2;
            Assert.AreEqual(0d, new BotTactics(snap, 1).DrawLockDeployment(lockCard));
        }

        public void TestDrawLockForecastRequiresACastableStarterAndKeepsKnownDeckPositions()
        {
            var snap = Snap();
            var engine = JzWmFixture.Load("XG", "XG001_yinyaotanqiuzhe");
            FieldCardOf(snap, "refill", 2);
            snap.Zones.Last().TemplateUid = engine.UID;
            var spell = JzWmFixture.Probe("chain", "法术");
            spell.CategoryFlag = CardCategory.Sorcery;
            spell.Cost = 1;
            var enchantment = JzWmFixture.Probe("enchantment", "法术");
            enchantment.CategoryFlag = CardCategory.Attachment;
            enchantment.Cost = 1;
            var filler = JzWmFixture.Probe("filler");
            filler.CategoryFlag = CardCategory.Attachment;
            filler.Cost = 1;
            var lockCard = new PlayerCardData { EffectDataList = { new EffectData
                { StaticEffects = { new StaticEffect { Kind = StaticKind.BlockDrawOutsideDrawStep } } } } };
            double Value(PlayerCardData top, bool loyaltyBlocked, PlayerCardData starter = null)
            {
                var info = new BotOpponentInfo
                {
                    Hand = new[] { new BotKnownCard(starter ?? spell, CardZone.Hand, null, 2, null) { BlockedByLoyalty = loyaltyBlocked } },
                    OpponentDeck = new[] { new BotKnownCard(spell, CardZone.Deck, null, 1, 1),
                        new BotKnownCard(top, CardZone.Deck, null, 1, 0) },
                };
                return new BotTactics(snap, 1, opponent: info).DrawLockDeployment(lockCard);
            }
            double noChain = Value(filler, loyaltyBlocked: false);
            Assert.AreEqual(noChain, Value(spell, loyaltyBlocked: true));
            Assert.IsTrue(Value(spell, loyaltyBlocked: false) > noChain);
            Assert.IsTrue(Value(enchantment, false) > noChain, "法术附属可承接事务打出的抓牌");
            Assert.IsTrue(Value(spell, false, enchantment) > noChain, "法术附属能启动抓牌链");
            Assert.AreEqual(noChain, Value(spell, true, enchantment), "忠诚不足的法术附属不能启动");
            Assert.AreEqual(noChain, Value(spell, false, filler), "非术附属不能启动");
        }

        public void TestDrawLockPenalizesLostMixedDrawButKeepsTransfersAndAlternativeModes()
        {
            var snap = Snap();
            snap.Players[0].DrawEffectsBlocked = true;
            var draw = new EffectAction { Verb = ActionVerb.Draw, Args = { "2" } };
            var transfer = new EffectAction { Verb = ActionVerb.DrawFromBottom, Args = { "2", "不计抓牌" } };
            var effect = new EffectData { Timing = EffectTiming.EnterTrigger,
                Actions = { draw, new EffectAction { Verb = ActionVerb.Tap } } };
            var card = new PlayerCardData { EffectDataList = { effect } };
            var tactics = new BotTactics(snap, 1);
            Assert.AreEqual(20, tactics.BlockedDrawInvestment(card));
            Assert.AreEqual(0, tactics.BlockedDrawInvestment(card, revealing: true));
            effect.Modes.Add(new EffectMode { Actions = { draw } });
            Assert.IsTrue(tactics.BlockedDrawOnly(effect));
            effect.Modes.Add(new EffectMode { Actions = { transfer } });
            Assert.IsFalse(tactics.BlockedDrawOnly(effect));
            Assert.AreEqual(0, tactics.BlockedDrawInvestment(card));
        }

        public void TestOpeningMatutaRiskDistinguishesPublicFactionFromInformedHand()
        {
            var snap = Snap();
            var template = JzWmFixture.Load("XG", "XG022_matutapadukeni");
            var matuta = HandCard(snap, "matuta");
            matuta.TemplateUid = template.UID;
            var council = new ZoneCardRef { Zone = CardZone.CouncilZone, ZoneOwnerId = 2, ControllerId = 2,
                TemplateUid = "MSLC04_shenggonghui" };
            snap.Zones.Add(council);
            BotTactics Tactics(BotOpponentInfo info = null) => new BotTactics(snap, 1, "white-anglican", info,
                new Dictionary<string, int> { ["JC078_guangnengdun"] = 1 });
            Assert.IsFalse(Tactics().PreferConcealMatuta(matuta));
            council.TemplateUid = "MSJZ03_morizhong";
            Assert.IsTrue(Tactics().PreferConcealMatuta(matuta));
            Assert.IsFalse(Tactics(new BotOpponentInfo()).PreferConcealMatuta(matuta));
            var threat = new PlayerCardData { Cost = 1, Strength = 1, CategoryFlag = CardCategory.Character };
            var info = new BotOpponentInfo { Hand = new[] { new BotKnownCard(threat, CardZone.Hand, null, 1, null) } };
            Assert.IsTrue(Tactics(info).PreferConcealMatuta(matuta));
            snap.TurnCount = 2;
            Assert.IsFalse(Tactics(info).PreferConcealMatuta(matuta));
        }

        public void TestBotPlansTwoAffordablePlaysOverSpendingEverything()
        {
            var snapshot = Snap();
            var templates = new Dictionary<string, Script.Data.Cards.PlayerCardData>();
            foreach (var (id, cost) in new[] { ("big", 3), ("early", 1), ("follow", 2) })
            {
                var card = JzWmFixture.Probe(id);
                card.Cost = cost;
                templates.Add(id, card);
            }
            var context = new BotBrain.ActionContext { TemplateOf = uid => templates.GetValueOrDefault(uid) };
            var planner = new BotTurnPlanner(snapshot, 1, 3, new List<ZoneCardRef>(), context, new BotTactics(snapshot, 1));
            BotBrain.PlannedAction Play(string uid) => new() { Kind = PlayerIntent.Kind.PlayCard, Args = new[] { uid } };
            planner.Add(Play("big"), 68);
            planner.Add(Play("early"), 65);
            planner.Add(Play("follow"), 59);

            Assert.AreEqual("early", planner.Select(Play("big"), 68).Value.Args[0]);
        }

        public void TestTurnPlannerDoesNotCountTwoRemovalsOfTheSameTarget()
        {
            var snap = Snap();
            FieldCardOf(snap, "foe", 2);
            var removal = new PlayerCardData { Cost = 2, EffectDataList = { new EffectData
            {
                Timing = EffectTiming.OnSorceryCast,
                Target = new TargetSpec { Kind = TargetKind.Character, NeedsSelection = true },
                Actions = { new EffectAction { Verb = ActionVerb.Destroy } },
            } } };
            var costly = new PlayerCardData { Cost = 4 };
            var context = new BotBrain.ActionContext { TemplateOf = uid => uid == "costly" ? costly : removal };
            var planner = new BotTurnPlanner(snap, 1, 5, new List<ZoneCardRef>(), context, new BotTactics(snap, 1));
            var first = new BotBrain.PlannedAction { Kind = PlayerIntent.Kind.PlayCard, Key = "first", Args = new[] { "first", null, "foe" } };
            var second = new BotBrain.PlannedAction { Kind = PlayerIntent.Kind.PlayCard, Key = "second", Args = new[] { "second", null, "foe" } };
            var fallback = new BotBrain.PlannedAction { Kind = PlayerIntent.Kind.PlayCard, Key = "costly", Args = new[] { "costly" } };
            planner.Add(first, 50);
            planner.Add(second, 47);
            planner.Add(fallback, 60);
            Assert.AreEqual("costly", planner.Select(fallback, 60)?.Key);
        }

        public void TestThreatSequencingUsesPublicOneUseRemovalButDoesNotAssumeRepeatableRemovalIsSpent()
        {
            var snapshot = Snap();
            var core = JzWmFixture.Probe("core");
            core.Cost = 4;
            core.Power = 4;
            var bait = JzWmFixture.Probe("bait");
            bait.Cost = 1;
            bait.Strength = 2;
            var answer = new QuickResponseSnap("enemy", "destroy", "enemy", false, 0,
                (int)TargetKind.Character, (int)ActionVerb.Destroy, 0, false, "area", null, null, null);
            var trace = new Dictionary<string, BotBrain.PlanTrace>();
            string Choose(QuickResponseSnap response)
            {
                snapshot.View.OpponentQuickResponses = new() { response };
                var context = new BotBrain.ActionContext { Difficulty = BotDifficulty.Normal,
                    TemplateOf = uid => uid == "core" ? core : bait };
                var planner = new BotTurnPlanner(snapshot, 1, 5, new List<ZoneCardRef>(), context, new BotTactics(snapshot, 1));
                BotBrain.PlannedAction Play(string uid) => new() { Kind = PlayerIntent.Kind.PlayCard, Key = uid, Args = new[] { uid, "area" } };
                planner.Add(Play("core"), 104);
                planner.Add(Play("bait"), 55);
                trace.Clear();
                return planner.Select(Play("core"), 104, trace).Value.Key;
            }
            Assert.AreEqual("bait", Choose(answer));
            Assert.IsTrue(trace["bait"].PlanScore.HasValue && trace["bait"].ResponseSequenceAdvantage > 2);
            Assert.AreEqual("pass", Choose(answer with { TapSourceUid = null }));
            Assert.AreEqual("retain-core", trace["pass"].Decision);
            Assert.AreEqual("bait", Choose(answer with { TapSourceUid = null, ExpendsEffect = true }));
            Assert.AreEqual("core", Choose(answer with { LocalArea = "other" }));
            Assert.AreEqual("core", Choose(answer with { Cost = snapshot.Players[1].AvailableMana + 1 }));
            core.Defense = 3;
            core.EffectDataList.Add(new EffectData { Timing = EffectTiming.Continuous,
                ContinuousGrants = { new EffectGrant { Kind = "Keyword", Value = "灵体" } } });
            core.MagicDomains.Add(MagicDomain.Mind);
            var damage = answer with { Verb = (int)ActionVerb.DealDamage, Damage = 3 };
            Assert.AreEqual("core", Choose(damage));
            Assert.AreEqual("bait", Choose(damage with { Unpreventable = true }));
        }

        public void TestPublicResponseForecastUsesAuthorityAndDoesNotGrantOpponentPriority()
        {
            var game = JzWmFixture.Game();
            var turn = game.TurnManager;
            turn.FirstPlayerId = 1;
            turn.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            turn.PriorityPlayerId = 1;
            var card = JzWmFixture.Load("JC", "JC010_qingshoufeinandier");
            var role = JzWmFixture.Field(game, card, 2);
            GameViewSnap View(int seat, bool forecast = true) => LegalityProjection.Build(game.CardManager, game.PlayerManager,
                turn, game.ZoneManager, seat, includeQuickResponseForecast: forecast);

            Assert.IsTrue(View(1).OpponentQuickResponses?.Any(response => response.SourceUid == role.UID) == true);
            Assert.IsNull(View(1, forecast: false).OpponentQuickResponses);
            Assert.IsNull(View(2).OpponentQuickResponses);
            Assert.IsFalse(View(2).ActivationAbilities.Any(ability => ability.SourceUid == role.UID && ability.Activatable));
            role.SetTapped(true);
            Assert.IsFalse(View(1).OpponentQuickResponses?.Any(response => response.SourceUid == role.UID) == true);
            role.SetTapped(false);
            role.SetCovert(true);
            Assert.IsFalse(View(1).OpponentQuickResponses?.Any(response => response.SourceUid == role.UID) == true);
            var grave = JzWmFixture.Probe("public_grave_trauma");
            grave.EffectDataList.Add(new EffectData
            {
                EffectId = "public_grave_trauma", Timing = EffectTiming.CharacterActivated,
                ActivateWindow = "快速行动", Scope = ZoneScope.Graveyard, MaxUsesPerTurn = 1,
                Target = new TargetSpec { Kind = TargetKind.Character, NeedsSelection = true, Restrictions = { TargetRestriction.Enemy } },
                Actions = { new EffectAction { Verb = ActionVerb.DealDamage, Args = { "2", "创伤" } } },
            });
            var graveCard = JzWmFixture.Field(game, grave, 2);
            game.ZoneManager.MoveToGraveyard(graveCard, 2);
            var forecast = View(1).OpponentQuickResponses?.SingleOrDefault(response => response.SourceUid == graveCard.UID);
            Assert.IsTrue(forecast is { Trauma: true, Damage: 2, Unpreventable: false, ExpendsEffect: true });
            graveCard.MarkAbilityUsedThisTurn(grave.EffectDataList[0].TurnUseKey(2));
            Assert.IsFalse(View(1).OpponentQuickResponses?.Any(response => response.SourceUid == graveCard.UID) == true);
            Assert.AreEqual(1, turn.PriorityPlayerId);
        }

        public void TestDeploymentTimingKeepsRecurringEngineForSaferInitiative()
        {
            var snap = Snap(seat: 2, phase: TurnManager.TurnPhase.ActionSecond, priority: 2);
            snap.AreaCards.Add(new ZoneCardRef { Uid = "area1", ZoneDetailId = "1" });
            FieldCardOf(snap, "foe", 1);
            snap.Zones[^1].CurrentFirstStrikeStrength = 4;
            for (int i = 0; i < 2; i++) snap.Zones.Add(new ZoneCardRef
                { Uid = $"asset-{i}", Zone = CardZone.AssetZone, ZoneOwnerId = 2 });
            var engine = new PlayerCardData { Cost = 2, Defense = 2, CategoryFlag = CardCategory.Character,
                EffectDataList = { new EffectData { Timing = EffectTiming.OnTurnStarted,
                    Actions = { new EffectAction { Verb = ActionVerb.Draw } } } } };
            var hand = new List<ZoneCardRef> { HandCard(snap, "engine", 2) };
            var context = new BotBrain.ActionContext { TemplateOf = uid => uid == "engine" ? engine : null };
            var planner = new BotTurnPlanner(snap, 2, 4, hand, context, new BotTactics(snap, 2));
            var deploy = new BotBrain.PlannedAction { Kind = PlayerIntent.Kind.PlayCard, Key = "engine", Args = new[] { "engine", "area1" } };
            var productive = new BotBrain.PlannedAction { Kind = PlayerIntent.Kind.ActivateAbility, Key = "other", Args = new[] { "other", "draw" } };
            planner.Add(deploy, 55);
            planner.Add(productive, 35);
            var trace = new Dictionary<string, BotBrain.PlanTrace>();
            Assert.AreEqual("other", planner.Select(deploy, 55, trace).Value.Key);
            Assert.AreEqual("retain-for-next-action", trace["other"].Decision);
            snap.Zones.Find(role => role.Uid == "foe").CurrentFirstStrikeStrength = 0;
            Assert.AreEqual("engine", planner.Select(deploy, 55).Value.Key);
        }

        public void TestShieldSequenceKeepsAffordableBreakerCombination()
        {
            var snap = Snap();
            var costs = new Dictionary<string, int> { ["big"] = 2, ["small-a"] = 1, ["small-b"] = 1, ["finish"] = 2 };
            var context = new BotBrain.ActionContext { TemplateOf = _ => null, AbilityCost = (uid, _) => costs[uid] };
            var planner = new BotTurnPlanner(snap, 1, 4, new List<ZoneCardRef>(), context, new BotTactics(snap, 1));
            void Add(string uid, int expense, bool removal) => planner.AddShield(
                new BotBrain.PlannedAction { Kind = PlayerIntent.Kind.ActivateAbility, Key = uid, Args = new[] { uid, uid, "host" } },
                "host", 68, new BotTactics.ShieldPressure(2, removal, expense, 60));
            Add("big", 2, false);
            Add("small-a", 6, false);
            Add("small-b", 6, false);
            Add("finish", 7, true);
            Assert.AreEqual("small-a", planner.Select(null, 0).Value.Key);
        }

        public void TestDuelBudgetProtectsTheLastFinisherUnlessTheBoardCanSwing()
        {
            var snap = Snap();
            snap.Players[0].AvailableMana = 7;
            var request = Req(ChoiceRequest.Kind.SelectHandCard);
            request.OptionUids.AddRange(new[] { "core", "spare" });
            request.SecretDuelScores = new List<int> { 7, 3 };
            var core = JzWmFixture.Probe("core");
            core.Cost = 7;
            core.Power = 2;
            var spare = JzWmFixture.Probe("spare");
            spare.Cost = 3;
            var payoff = JzWmFixture.Probe("payoff");
            payoff.EffectDataList.Add(new EffectData { Scope = ZoneScope.Graveyard,
                Timing = EffectTiming.OnSecretDuelWon, Condition = new EffectCondition { Predicate = "WinnerIsSelf" } });
            PlayerCardData Template(string uid) => uid switch { "core" or "copy" => core, "spare" => spare,
                "payoff" => payoff, _ => null };
            string Bid() => BotBrain.DecideChoice(request, snap, 1, null, Template, null, null,
                BotDifficulty.Medium, null, new BotOpponentInfo(), duelBudget: true).SelectedUid;
            Assert.AreEqual("spare", Bid());
            snap.Zones.Add(new ZoneCardRef { Uid = "enemy", Zone = CardZone.AreaZone, ControllerId = 2, CurrentPower = 4 });
            var hidden = new ZoneCardRef { Uid = "payoff", Zone = CardZone.Graveyard, ZoneOwnerId = 2, IsHidden = true };
            snap.Zones.Add(hidden);
            Assert.AreEqual("spare", Bid(), "不能根据不可见牌面放弃核心");
            hidden.IsHidden = false;
            Assert.AreEqual("core", Bid(), "场面落后且对手可能取得墓地收益时争胜");
            snap.Zones.Clear();
            request.OptionUids.Add("copy");
            request.SecretDuelScores.Add(7);
            Assert.AreEqual("core", Bid(), "手里有第二份时可用一份争胜");
        }

        public void TestInformedDuelUsesOpponentSelectionToKeepBetterHandCard()
        {
            var request = Req(ChoiceRequest.Kind.SelectHandCard);
            request.OptionUids.AddRange(new[] { "expendable", "playable" });
            request.SecretDuelScores = new List<int> { 3, 8 };
            var snapshot = Snap();
            int? Cost(string uid) => uid == "expendable" ? 10 : 1;
            Assert.AreEqual("playable", BotBrain.DecideChoice(request, snapshot, 1, Cost).SelectedUid);
            var opponent = new BotOpponentInfo { EstimatedDuelStrength = 8, ChosenDuelStrength = 2 };
            Assert.AreEqual("expendable", BotBrain.DecideChoice(request, snapshot, 1, Cost, null, null,
                null, BotDifficulty.Hard, null, opponent).SelectedUid);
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

            Assert.AreEqual("b", Land(BotDifficulty.Normal), "所有难度都应争取能被这张牌翻转的公开对抗");
            Assert.AreEqual("b", Land(BotDifficulty.Hard));
            snapshot.Zones.RemoveAll(c => c.Zone == CardZone.AreaZone);
            Assert.AreEqual("a", Land(BotDifficulty.Normal));
            Assert.AreEqual("a", Land(BotDifficulty.Medium));
            Assert.AreEqual("a", Land(BotDifficulty.Medium, new BotOpponentInfo()),
                "没有检视情报时，中等档保持相同落点");
        }


        private sealed class MatutaProtectionGateway : IInputGateway
        {
            internal readonly AutoAnswerGateway Base = new() { DeclineTriggerOrder = true };
            public System.Threading.Tasks.Task<ChoiceResult> RequestChoice(int playerId, ChoiceRequest req)
            {
                if (req.RequestKind != ChoiceRequest.Kind.CombatStrength) return Base.RequestChoice(playerId, req);
                var result = new ChoiceResult { RequestId = req.RequestId, Confirmed = true };
                result.SelectedUids.Add(req.OptionUids.Single());
                result.SelectedAmounts.Add(req.Amount);
                return System.Threading.Tasks.Task.FromResult(result);
            }
        }
        public void TestAnglicanMatutaSearchesAndPlaysBeforeLethalDamage()
        {
            const string fx = "XG022_5_TapFindShield";
            const string path = "res://Decks/圣公会 BOT.json";
            foreach (bool battle in new[] { false, true })
            foreach (int copies in new[] { 0, 1, 2 })
            {
                var game = BtFixture.Game();
                var gateway = TestGateway.InstallAny(game, new MatutaProtectionGateway());
                game.CombatManager.InputGateway = gateway;
                var tm = game.TurnManager;
                tm.TurnCount = 2;
                for (int seat = 1; seat <= 2; seat++)
                    foreach (var asset in game.ZoneManager.GetZoneCards(CardZone.AssetZone, seat).Skip(2))
                        asset.SetTapped(true);
                var matuta = JzWmFixture.Field(game, JzWmFixture.Load("XG", "XG022_matutapadukeni"), 2);
                matuta.SetTapped(false);
                var shields = Enumerable.Range(0, copies).Select(_ => game.CardManager.CreateCardInstance(
                    JzWmFixture.Load("JC", "JC078_guangnengdun"), 2)).ToArray();
                foreach (var shield in shields) game.ZoneManager.MoveToDeckTop(shield, 2);

                if (battle)
                {
                    JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC038_lieenaifuluode"));
                    tm.CurrentPhase = TurnManager.TurnPhase.ActionSecond;
                    Pass();
                    Pass();
                    Assert.AreEqual(TurnManager.TurnPhase.PreCombat, tm.CurrentPhase);
                }
                else
                {
                    var fire = BtFixture.Hand(game, "JC102_yaohuo");
                    Assert.IsTrue(game.PlayerActionService.PlayCard(1, fire.UID, null, matuta.UID));
                    BtFixture.AssertStacked(game, fire);
                }

                void Pass()
                {
                    Assert.IsFalse(tm.IsAtomicLocked);
                    Assert.IsTrue(tm.PriorityPlayerId is 1 or 2);
                    tm.Pass(tm.PriorityPlayerId);
                }

                PlayerCardData Card(string uid) => game.CardManager.GetInstance(uid)?.PlayerTemplate;
                EffectData Ability(string uid, string id) => Card(uid)?.EffectDataList.FirstOrDefault(e => e.EffectId == id);
                var release = BotRelease.Resolve(path, BotDifficulty.Normal);
                BotBrain.PlannedAction Decide()
                {
                    Assert.AreEqual(2, tm.PriorityPlayerId);
                    var snap = game.BuildSnapshotFor(2);
                    return BotBrain.DecideAction(snap, 2, costOf: uid => Card(uid)?.Cost,
                        categoryOf: uid => (int)(Card(uid)?.CategoryFlag ?? 0),
                        playTargetOf: uid => Card(uid) is { } template ? BotPlayProfile.Describe(template) : null,
                        context: new BotBrain.ActionContext
                        {
                            Archetype = "white-anglican", Difficulty = BotDifficulty.Normal,
                            PlanCurve = BotCurvePlanner.IsCurve(release.Strategy),
                            PlanOptions = BotCurvePlanner.Options(release.Strategy), Parameters = release.Parameters,
                            SubmittedShields = 3, RemainingShields = shields.Count(c => c.CurrentZone == CardZone.Deck),
                            TemplateOf = Card, PlayCost = uid => Card(uid)?.Cost,
                            AbilityOf = Ability, AbilityCost = (uid, id) => Ability(uid, id)?.Cost,
                        }).Value;
                }

                if (tm.PriorityPlayerId != 2) Pass();
                Assert.IsTrue(game.BuildSnapshotFor(2).View.ActivationAbilities.Any(a =>
                    a.SourceUid == matuta.UID && a.EffectId == fx));
                var decision = Decide();
                if (copies == 0) Assert.AreEqual(PlayerIntent.Kind.Pass, decision.Kind);
                else
                {
                    Assert.AreEqual(PlayerIntent.Kind.ActivateAbility, decision.Kind);
                    Assert.AreEqual(fx, decision.Args[1]);
                    Assert.IsNotNull(tm.ActivateAbilityWithChoicesAsync(2, decision.Args[0], decision.Args[1], null, -1));
                    for (int i = 0; i < 6 && !shields.Any(c => c.CurrentZone == CardZone.Hand); i++) Pass();
                    var retrieved = shields.Single(c => c.CurrentZone == CardZone.Hand);
                    Assert.IsTrue(matuta.IsTapped);
                    Assert.AreEqual(CardZone.AreaZone, matuta.CurrentZone);
                    if (tm.PriorityPlayerId != 2) Pass();
                    decision = Decide();
                    if (copies == 1) Assert.AreEqual(PlayerIntent.Kind.Pass, decision.Kind, "保留手上最后一张盾");
                    else
                    {
                        Assert.AreEqual(PlayerIntent.Kind.PlayCard, decision.Kind);
                        Assert.AreEqual(retrieved.UID, decision.Args[0]);
                        Assert.AreEqual(matuta.UID, decision.Args[2]);
                        Assert.IsTrue(game.PlayerActionService.PlayCard(2, decision.Args[0], null, decision.Args[2]));
                    }
                }

                for (int i = 0; i < 12 && matuta.CurrentZone == CardZone.AreaZone; i++)
                {
                    if (battle ? tm.CurrentPhase == TurnManager.TurnPhase.CombatStrength : game.StackManager.IsEmpty) break;
                    Pass();
                }
                Assert.AreEqual(copies >= 2 ? CardZone.AreaZone : CardZone.Graveyard, matuta.CurrentZone);
                if (copies >= 2)
                {
                    Assert.AreEqual(0, matuta.Damage);
                    Assert.IsTrue(game.EffectEngine.IsDamagePrevented(matuta));
                }
            }
        }

        public void TestAnglicanMatutaShieldKeepsAnAffordableAngelThisTurn()
        {
            foreach (var (mana, trauma, afterAction, cast) in new[] {
                (3, false, false, false), (4, false, false, true),
                (3, false, true, true), (4, true, false, false) })
            {
                var snap = Snap(phase: afterAction ? TurnManager.TurnPhase.PreCombat :
                    TurnManager.TurnPhase.ActionFirst, seat: 2, priority: 2);
                snap.View.ViewerPlayerId = 2;
                snap.TurnCount = 3;
                snap.Players[1].AvailableMana = mana;
                snap.Players[1].EstablishAssetCount = 0;
                FieldCardOf(snap, "matuta", 2, defense: 1);
                var matuta = JzWmFixture.Load("XG", "XG022_matutapadukeni");
                var shield = JzWmFixture.Load("JC", "JC078_guangnengdun");
                var angel = JzWmFixture.Load("JC", "JC081_yaluoer");
                snap.Zones.Last().TemplateUid = matuta.UID;
                HandCard(snap, "shield", 2).TemplateUid = shield.UID;
                HandCard(snap, "angel", 2).TemplateUid = angel.UID;
                for (int i = 0; i < 4; i++) HandCard(snap, "reveal" + i, 2);
                for (int i = 0; i < 10; i++) snap.Zones.Add(new ZoneCardRef {
                    Uid = "deck" + i, Zone = CardZone.Deck, ZoneOwnerId = 2, IsHidden = true });
                foreach (var color in angel.ColorLoyaltyRequirements)
                    for (int i = 0; i < color.Amount; i++)
                        snap.Zones.Add(new ZoneCardRef { Uid = "asset" + i, Zone = CardZone.AssetZone,
                            ZoneOwnerId = 2, ControllerId = 2, TemplateUid = shield.UID });
                snap.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = "shield", TargetUids = { "matuta" } });
                snap.Stack.Add(new StackEntrySnap { ControllerId = 1, Impact = StackImpact.Damage,
                    FixedTargetDamage = trauma ? 0 : 1, FixedTargetTrauma = trauma ? 1 : 0,
                    Targets = { new StackTargetSnap { CardUid = "matuta" } } });
                PlayerCardData Card(string uid) => uid == "shield" ? shield : uid == "angel" ? angel :
                    uid == "matuta" ? matuta : null;
                var decision = BotBrain.DecideAction(snap, 2, costOf: uid => Card(uid)?.Cost,
                    context: new BotBrain.ActionContext
                    {
                        Archetype = "white-anglican", PlanCurve = true,
                        PlanOptions = BotCurvePlanner.Options("angel-tenure"),
                        SubmittedShields = 3, RemainingShields = 1,
                        TemplateOf = Card, PlayCost = uid => Card(uid)?.Cost,
                        QualifiesForReveal = (uid, _) => uid == "shield" || uid.StartsWith("reveal", System.StringComparison.Ordinal),
                    }).Value;
                Assert.AreEqual(cast ? PlayerIntent.Kind.PlayCard : PlayerIntent.Kind.Pass, decision.Kind,
                    $"费用={mana} 创伤={trauma} 已过行动阶段={afterAction}；打盾后亚洛尔需要 3 费");
                if (cast) Assert.AreEqual("shield", decision.Args[0]);
            }
        }

        public void TestBotSavesShieldForActualDamage()
        {
            var snapshot = Snap();
            snapshot.Players[0].EstablishAssetCount = 0;
            var shield = JzWmFixture.Load("JC", "JC078_guangnengdun");
            HandCard(snapshot, "shield").TemplateUid = shield.UID;
            FieldCardOf(snapshot, "ally", 1, defense: 3);
            snapshot.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = "shield", TargetUids = { "ally" } });
            PlayerIntent.Kind Decide() => BotBrain.DecideAction(snapshot, 1,
                context: new BotBrain.ActionContext { TemplateOf = _ => shield }).Value.Kind;

            Assert.AreEqual(PlayerIntent.Kind.Pass, Decide(), "没有战斗和伤害威胁时保留光能盾");
            var entry = new StackEntrySnap { ControllerId = 2, Impact = StackImpact.Removal,
                Targets = { new StackTargetSnap { CardUid = "ally" } } };
            snapshot.Stack.Add(entry);
            Assert.AreEqual(PlayerIntent.Kind.Pass, Decide(), "消灭或创伤无法用防伤盾阻止");
            entry.Impact = StackImpact.Damage;
            Assert.AreEqual(PlayerIntent.Kind.PlayCard, Decide());
            snapshot.Zones.Single(c => c.Uid == "ally").HasDamageShield = true;
            Assert.AreEqual(PlayerIntent.Kind.Pass, Decide(), "有效护盾存续时不重复施放");
        }

        public void TestBotSequencesShieldPressureOnlyWithAffordableDistinctSources()
        {
            var snap = Snap();
            snap.Players[0].EstablishAssetCount = 0;
            FieldCardOf(snap, "shielded", 2, 5);
            var target = snap.Zones.Last();
            target.CurrentPower = 4;
            target.CurrentStrength = 3;
            target.Counters[GameMarkers.Shield] = 1;
            FieldCardOf(snap, "breaker", 1);
            const string tap = "tap";
            AddAbility(snap, "breaker", tap, needsSelection: true);
            snap.View.AbilityTargets.Add(new AbilityTargetSnap { SourceUid = "breaker", EffectId = tap, TargetUids = { target.Uid } });
            var tapEffect = new EffectData { Actions = { new EffectAction { Verb = ActionVerb.Tap } } };
            var removal = new PlayerCardData { UID = "probe_removal", Cost = 4, CategoryFlag = CardCategory.Sorcery };
            removal.EffectDataList.Add(new EffectData
            {
                Timing = EffectTiming.OnSorceryCast,
                Target = new TargetSpec { Kind = TargetKind.Character, NeedsSelection = true },
                Actions = { new EffectAction { Verb = ActionVerb.Destroy } },
            });
            HandCard(snap, "finish").TemplateUid = removal.UID;
            snap.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = "finish", TargetUids = { target.Uid } });
            var context = new BotBrain.ActionContext
            {
                TemplateOf = uid => uid == "finish" ? removal : null,
                AbilitySide = (_, _) => BotBrain.TargetSide.Enemy,
                AbilityOf = (_, _) => tapEffect,
                AbilityCost = (_, _) => 1,
            };
            BotBrain.PlannedAction Decide() =>
                BotBrain.DecideAction(snap, 1, costOf: uid => uid == "finish" ? 4 : null, context: context).Value;
            Assert.AreEqual("breaker", Decide().Args[0]);
            snap.View.AreaAbilities.Add(new AreaAbilitySnap { AreaUid = "safe-area", EffectId = "safe", Activatable = true });
            target.Counters[GameMarkers.Shield] = 2;
            Assert.AreEqual(PlayerIntent.Kind.ActivateAreaAbility, Decide().Kind, "同一来源不能连续打掉两枚护盾");
            target.Counters[GameMarkers.Shield] = 1;
            snap.Players[0].AvailableMana = 4;
            Assert.AreEqual(PlayerIntent.Kind.ActivateAreaAbility, Decide().Kind, "缺少连招费用时保留去除");
            target.Counters.Clear();
            Assert.AreEqual("finish", Decide().Args[0]);
        }

        public void TestBotMovesCovertHuangqueIntoAnIncomingAmbush()
        {
            var snap = Snap();
            for (int slot = 1; slot <= 3; slot++)
                snap.AreaCards.Add(new ZoneCardRef { Uid = $"area{slot}", ZoneDetailId = slot.ToString() });
            var huangque = JzWmFixture.Load("LC", "LC002_chenganguohuangque");
            var entrant = JzWmFixture.Load("BQ", "BQ008_feinandierhaliman");
            Assert.IsTrue(entrant.Cost >= 5);
            var patrol = JzWmFixture.Load("BQ", "BQ020_yexun");
            snap.Zones.Add(new ZoneCardRef { Uid = "ambush", Zone = CardZone.AreaZone,
                TemplateUid = huangque.UID, ControllerId = 1, IsCovert = true, ZoneDetailId = "area2" });
            for (int i = 0; i < 5; i++)
                snap.Zones.Add(new ZoneCardRef { Uid = $"asset{i}", Zone = CardZone.AssetZone, ZoneOwnerId = 1, TemplateUid = huangque.UID });
            HandCard(snap, "patrol").TemplateUid = patrol.UID;
            snap.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = "patrol", TargetUids = { "ambush" } });
            var incoming = new StackEntrySnap { IsCard = true, Kind = (int)ResolveKind.PlayToArea, ControllerId = 2,
                SourceTemplateUid = entrant.UID, Targets = { new StackTargetSnap { AreaUid = "area3" } } };
            snap.Stack.Add(incoming);
            var context = new BotBrain.ActionContext { Archetype = "green-black-renown", TemplateOf = uid => uid == "patrol" ? patrol : huangque };
            BotBrain.PlannedAction Decide() => BotBrain.DecideAction(snap, 1, _ => 1,
                playTargetOf: uid => uid == "patrol" ? BotPlayProfile.Describe(patrol) : null, context: context).Value;
            Assert.AreEqual("patrol", Decide().Args[0]);
            var move = Req(ChoiceRequest.Kind.SelectTarget);
            move.SourceEffectId = "BQ020_2_QuickMoveCovertAdjacentAndDraw";
            move.MovingCardUid = "ambush";
            move.OptionUids.AddRange(new[] { "area1", "area3" });
            Assert.AreEqual("area3", BotBrain.DecideChoice(move, snap, 1).SelectedUid);
            move.PlayerId = 1;
            snap.PendingInput = move;
            Assert.AreEqual("ambush", SnapshotFilter.ForPlayer(snap, 1).PendingInput.MovingCardUid);
            Assert.IsNull(SnapshotFilter.ForPlayer(snap, 2).PendingInput);
            snap.PendingInput = null;
            incoming.Targets[0].AreaUid = "area2";
            Assert.AreEqual(PlayerIntent.Kind.Pass, Decide().Kind, "敌人已在进入黄雀当前地区时应等待免费现身");
        }

        public void TestDrinkBloodUsesActualRecipientAndOnlyCurrentCandidates()
        {
            var snap = Snap();
            var host = new ZoneCardRef { Uid = "host", Zone = CardZone.AreaZone, ControllerId = 1 };
            snap.Zones.Add(host);
            var choice = Req(ChoiceRequest.Kind.SelectHandCards);
            choice.SourceUid = "other-source";
            choice.OptionUids.AddRange(new[] { "a", "a", "b", "c" });
            choice.NumberMax = 2;
            ChoiceResult Decide() => BotBrain.DecideChoice(choice, snap, 1);
            Assert.AreEqual(0, Decide().SelectedUids.Count, "一般可选多选不自动取牌");
            choice.DrinkBloodRecipientUid = host.Uid;
            Assert.IsTrue(Decide().SelectedUids.SequenceEqual(new[] { "a", "b" }));
            choice.NumberMax = 1;
            Assert.AreEqual("a", Decide().SelectedUids.Single());
            host.ControllerId = 2;
            Assert.AreEqual(0, Decide().SelectedUids.Count, "不为对手结附");
            host.ControllerId = 1;
            host.Zone = CardZone.Graveyard;
            Assert.AreEqual(0, Decide().SelectedUids.Count, "接收者已离场");
        }

        public void TestBotChecksTotalQuoteAndBloodForOptionalPlayPayment()
        {
            var snap = Snap();
            HandCard(snap, "guard").TemplateUid = "BQ029_chilinjinwei";
            var choice = Req(ChoiceRequest.Kind.ForceChoice);
            choice.SourceUid = "guard";
            choice.OptionUids.AddRange(new[] { "pay", "skip" });
            choice.Amount = 3;
            string Decide() => BotBrain.DecideChoice(choice, snap, 1).SelectedUid;
            var blood = new ZoneCardRef { Uid = "blood", Zone = CardZone.Graveyard, ZoneOwnerId = 1,
                TemplateUid = "BQ040_xianxue" };
            snap.Zones.Add(blood);
            snap.Players[0].AvailableMana = 2;
            Assert.AreEqual("skip", Decide(), "只有基础费用，不能默认选第一项");
            snap.Players[0].AvailableMana = 3;
            Assert.AreEqual("pay", Decide());
            blood.ZoneOwnerId = 2;
            Assert.AreEqual("skip", Decide(), "对方墓地不能供饮血");
            var council = new ZoneCardRef { Uid = "council", Zone = CardZone.CouncilZone, ZoneOwnerId = 1 };
            snap.Zones.Add(council);
            blood.Zone = CardZone.SealedZone;
            blood.SealedByUid = council.Uid;
            blood.TemplateUid = "XQ014_xianxue";
            Assert.AreEqual("pay", Decide(), "本方秘社上封印的同名鲜血");
            council.Counters[Script.Manager.CouncilMarks.Secret] = 1;
            Assert.AreEqual("skip", Decide(), "隐秘已满足饮血条件");
            choice.Amount = 0;
            snap.Players[0].AvailableMana = 0;
            Assert.AreEqual("pay", Decide(), "免费声明不检查印刷费用");
        }

        public void TestBotPaysForCarmenOnlyWhenTheftRequiresIt()
        {
            var snap = Snap();
            HandCard(snap, "carmen").TemplateUid = "CQ024_kamen";
            snap.Players[0].AvailableMana = 4;
            var choice = Req(ChoiceRequest.Kind.ForceChoice);
            choice.SourceUid = "carmen";
            choice.Amount = 4;
            choice.OptionUids.AddRange(new[] { "pay", "skip" });
            string Decide() => BotBrain.DecideChoice(choice, snap, 1).SelectedUid;
            Assert.AreEqual("skip", Decide());
            snap.Zones.Add(new ZoneCardRef { Uid = "blood", Zone = CardZone.AttachedZone,
                ControllerId = 2, TemplateUid = "BQ040_xianxue" });
            Assert.AreEqual("pay", Decide());
            snap.Players[0].AvailableMana--;
            Assert.AreEqual("skip", Decide());
            snap.Players[0].AvailableMana++;
            snap.Zones.Add(new ZoneCardRef { Zone = CardZone.CouncilZone, ZoneOwnerId = 1,
                Counters = { [Script.Manager.CouncilMarks.Secret] = 1 } });
            Assert.AreEqual("skip", Decide());
        }

        public void TestBlueBotSearchesBloodForTheBattleAndDiscardSwing()
        {
            var snap = Snap();
            var scout = JzWmFixture.Load("XG", "XG010_lingdixunchashi");
            const string effectId = "XG010_1_SearchBlood";
            snap.Zones.Add(new ZoneCardRef { Uid = "scout", TemplateUid = scout.UID, ControllerId = 1,
                Zone = CardZone.AreaZone, ZoneDetailId = "other", CurrentDefense = 2 });
            snap.Zones.Add(new ZoneCardRef { Uid = "ready", TemplateUid = scout.UID, ControllerId = 1,
                Zone = CardZone.AreaZone, ZoneDetailId = "area", CurrentStrength = 1, CurrentDefense = 2 });
            snap.Zones.Add(new ZoneCardRef { Uid = "tapped", TemplateUid = scout.UID, ControllerId = 1, IsTapped = true,
                Zone = CardZone.AreaZone, ZoneDetailId = "area", CurrentStrength = 5, CurrentDefense = 3 });
            snap.Zones.Add(new ZoneCardRef { Uid = "enemy", ControllerId = 2,
                Zone = CardZone.AreaZone, ZoneDetailId = "area", CurrentStrength = 1, CurrentDefense = 2 });
            snap.Zones.Add(new ZoneCardRef { Uid = "discard-attachment", TemplateUid = "BQ039_donghezhitong",
                ControllerId = 1, Zone = CardZone.AttachedZone, AttachedToUid = "ready" });
            snap.Zones.Add(new ZoneCardRef { Zone = CardZone.Deck, ZoneOwnerId = 1, IsHidden = true });
            snap.Zones.Add(new ZoneCardRef { Zone = CardZone.Hand, ZoneOwnerId = 2, IsHidden = true });
            AddAbility(snap, "scout", effectId, needsSelection: true);
            snap.View.AbilityTargets.Add(new AbilityTargetSnap { SourceUid = "scout", EffectId = effectId, TargetUids = { "tapped", "ready" } });
            var context = new BotBrain.ActionContext { Archetype = "blue-dragon-feast", CanPayScoredAbilityCost = (_, _) => true };
            var action = BotBrain.DecideAction(snap, 1, abilityIsSafe: (_, _) => false, context: context).Value;
            Assert.AreEqual(PlayerIntent.Kind.ActivateAbility, action.Kind);
            Assert.AreEqual("ready", action.Args[2]);

            var move = Req(ChoiceRequest.Kind.SelectTarget);
            move.SourceUid = "bats";
            move.SourceEffectId = "BQ026_2_Maneuver";
            move.OptionUids.AddRange(new[] { "empty", "area" });
            Assert.AreEqual("area", BotBrain.DecideChoice(move, snap, 1,
                null, null, null, null, BotDifficulty.Normal, "blue-dragon-feast", null).SelectedUid);
        }

        public void TestRadioBotDeclinesOwnBlankingAndPrioritizesDreamInCocoonSearch()
        {
            var snap = Snap();
            ChoiceResult Decide(ChoiceRequest request) => BotBrain.DecideChoice(request, snap, 1,
                null, null, null, null, BotDifficulty.Normal, "rumor-radio", null);
            var trigger = Req(ChoiceRequest.Kind.SelectTriggerOrder);
            trigger.OptionUids.AddRange(new[] { "calamity", "mandatory" });
            trigger.OptionEffectIds.AddRange(new[] { "WM069_2_BlankSealedHost", null });
            trigger.OptionSealedHostControllers.AddRange(new[] { 1, 0 });
            trigger.OptionForced.AddRange(new[] { false, true });
            trigger.ForceChoice = true;
            Assert.IsTrue(Decide(trigger).SelectedIndices.SequenceEqual(new[] { 1 }));
            trigger.OptionSealedHostControllers[0] = 2;
            Assert.AreEqual(2, Decide(trigger).SelectedIndices.Count);
            trigger.OptionEffectIds[0] = "CQ032_2_SecretDuelWithBonus2ForNightmare";
            snap.Zones.Add(new ZoneCardRef { Zone = CardZone.CouncilZone, ZoneOwnerId = 1,
                Counters = { [Script.Manager.CouncilMarks.Secret] = 1 } });
            Assert.IsTrue(Decide(trigger).SelectedIndices.SequenceEqual(new[] { 1 }));

            var search = Req(ChoiceRequest.Kind.SelectDeckCard);
            search.SourceEffectId = "JZ062_2_EnterSearchPurpleNonHumanSealSelf";
            search.OptionUids.AddRange(new[] { "shepherd", "dream" });
            search.OptionCardRefs.Add(new ZoneCardRef { Uid = "shepherd", TemplateUid = "WM066_yuanchumuzhebeilasikesi" });
            search.OptionCardRefs.Add(new ZoneCardRef { Uid = "dream", TemplateUid = "XQ041_qidizhimeng" });
            Assert.AreEqual("dream", Decide(search).SelectedUid);
            search.OptionUids.Remove("dream");
            search.ForceChoice = false;
            Assert.IsTrue(Decide(search).Cancelled);
            search.ForceChoice = true;
            Assert.AreEqual("shepherd", Decide(search).SelectedUid);
        }

        public void TestBotPreservesCounterManaAndTargetsRealThreat()
        {
            var snapshot = Snap();
            snapshot.Players[0].EstablishAssetCount = 0;
            var counter = JzWmFixture.Load("WM", "WM008_niuqumingyun");
            snapshot.Players[0].AvailableMana = counter.Cost;
            var filler = JzWmFixture.Probe("filler");
            filler.Cost = counter.Cost;
            HandCard(snapshot, "counter").TemplateUid = counter.UID;
            HandCard(snapshot, "other");
            snapshot.Zones.Add(new ZoneCardRef { Uid = "loyalty-asset", Zone = CardZone.AssetZone, ZoneOwnerId = 1,
                ControllerId = 1, TemplateUid = "XG001_yinyaotanqiuzhe" });
            FieldCardOf(snapshot, "ally", 1, defense: 3);
            AddArea(snapshot, "area");
            BotBrain.PlannedAction Decide() => BotBrain.DecideAction(snapshot, 1,
                categoryOf: uid => (int)(uid == "counter" ? CardCategory.Sorcery : CardCategory.Character),
                context: new BotBrain.ActionContext { TemplateOf = uid => uid == "counter" ? counter : filler }).Value;

            Assert.AreEqual(PlayerIntent.Kind.Pass, Decide().Kind, "留出唯一可用反制的费用");
            snapshot.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = "counter", TargetUids = { "minor", "threat" } });
            snapshot.Stack.Add(new StackEntrySnap { ControllerId = 2, SourceUid = "minor" });
            snapshot.Stack.Add(new StackEntrySnap { ControllerId = 2, SourceUid = "threat", Impact = StackImpact.Removal,
                Targets = { new StackTargetSnap { CardUid = "ally" } } });
            Assert.AreEqual("threat", Decide().Args[2], "保人反制要选真正的威胁");
        }

        public void TestAnglicanMonkUsesSpareManaAndAvoidsTappingTheWinningMonk()
        {
            var snap = Snap();
            snap.Players[0].EstablishAssetCount = 0;
            foreach (string area in new[] { "area1", "area2" })
                snap.AreaCards.Add(new ZoneCardRef { Uid = area, TemplateUid = "DQ024_bali" });
            FieldCardOf(snap, "winner", 1);
            snap.Zones.Last().CurrentPower = 2;
            snap.Zones.Last().SubCategories.Add("僧侣");
            FieldCardOf(snap, "spare", 1);
            snap.Zones.Last().ZoneDetailId = "area2";
            snap.Zones.Last().SubCategories.Add("僧侣");
            snap.Zones.Last().Zone = CardZone.AttachedZone;
            snap.Zones.Last().IsTapped = true;
            const string ability = "MSLC04_2_TapMonkThenMark";
            AddAbility(snap, "council", ability);
            var context = new BotBrain.ActionContext
            {
                Archetype = "white-anglican",
                AbilitySide = (_, _) => BotBrain.TargetSide.Enemy,
                AbilityCost = (_, _) => 3,
            };
            BotBrain.PlannedAction Decide() => BotBrain.DecideAction(snap, 1, _ => 2, context: context).Value;
            Assert.IsTrue(Decide().Args.SequenceEqual(new[] { "council", ability }));
            var request = new ChoiceRequest
            {
                SourceUid = "council", SourceEffectId = ability, RequestKind = ChoiceRequest.Kind.SelectTarget,
                OptionUids = { "winner", "spare" }, PlayerId = 1, ForceChoice = true,
            };
            Assert.AreEqual("spare", BotBrain.DecideChoice(request, snap, 1).SelectedUid);
            var mark = new AreaMarkSnap { AreaUid = "area2", P2 = 1 };
            snap.AreaMarks.Add(mark);
            Assert.AreEqual(PlayerIntent.Kind.Pass, Decide().Kind);
            mark.P2 = 0;
            HandCard(snap, "paid-play");
            Assert.AreEqual("paid-play", Decide().Args[0]);
        }

        public void TestPhoenixOnlyBuysACompetitiveDuelAndPaysWithBlood()
        {
            var snap = Snap();
            snap.Players[0].EstablishAssetCount = 0;
            FieldCardOf(snap, "phoenix", 1);
            var phoenix = snap.Zones.Last();
            phoenix.TemplateUid = "BQ036_feinikesi";
            foreach (var (uid, template) in new[] { ("discard", "BQ039_donghezhitong"), ("blood", "BQ040_xianxue") })
                snap.Zones.Add(new ZoneCardRef { Uid = uid, TemplateUid = template, ControllerId = 1,
                    Zone = CardZone.AttachedZone, AttachedToUid = phoenix.Uid });
            const string ability = "BQ036_2_ActionSacrificeAttachedForDuel";
            AddAbility(snap, "phoenix", ability);
            var strong = HandCard(snap, "show");
            strong.TemplateUid = "BQ008_feinandierhaliman";
            PlayerIntent.Kind Decide(BotOpponentInfo info) => BotBrain.DecideAction(snap, 1, _ => 6,
                abilityIsSafe: (_, _) => false, context: new BotBrain.ActionContext
                {
                    Archetype = "blue-dragon-feast",
                    Opponent = info,
                    CanPayScoredAbilityCost = (_, _) => true,
                }).Value.Kind;
            Assert.AreEqual(PlayerIntent.Kind.ActivateAbility, Decide(null));
            Assert.AreEqual(PlayerIntent.Kind.Pass, Decide(new BotOpponentInfo { EstimatedDuelStrength = 12 }));

            var payment = Req(ChoiceRequest.Kind.SelectZoneCard);
            payment.SourceEffectId = ability;
            payment.ForceChoice = true;
            payment.OptionUids.AddRange(new[] { "discard", "blood" });
            Assert.AreEqual("blood", BotBrain.DecideChoice(payment, snap, 1, null, null, null, null,
                BotDifficulty.Normal, "blue-dragon-feast", null).SelectedUid);
        }

        public void TestExposureCommitteeKeepsItsMarkerUnlessCurbCanPreventAClaim()
        {
            var snap = Snap();
            snap.AreaCards.Add(new ZoneCardRef { Uid = "area1", TemplateUid = "DQ024_bali" });
            snap.Zones.Add(new ZoneCardRef { Uid = "our-council", Zone = CardZone.CouncilZone, ZoneOwnerId = 1,
                Counters = { [Script.Manager.CouncilMarks.Exposed] = 1 } });
            FieldCardOf(snap, "engine", 1);
            snap.Zones.Last().TemplateUid = "WM050_gaowenkaersen";
            FieldCardOf(snap, "rival", 2);
            snap.Zones.Last().CurrentPower = 1;
            var request = Req(ChoiceRequest.Kind.SelectTriggerOrder);
            request.OptionUids.Add("committee");
            request.OptionEffectIds.Add("WM040_3_EnterRemoveExposedThenCurb");
            ChoiceResult Decide() => BotBrain.DecideChoice(request, snap, 1, null, null, null, null,
                BotDifficulty.Normal, "grey-white-exposure", null);
            Assert.IsTrue(Decide().Cancelled);
            snap.AreaMarks.Add(new AreaMarkSnap { AreaUid = "area1", P2 = 3 });
            Assert.IsFalse(Decide().Cancelled);
            snap.AreaCards.Add(new ZoneCardRef { Uid = "elsewhere", TemplateUid = "DQ024_bali" });
            snap.AreaMarks.Add(new AreaMarkSnap { AreaUid = "elsewhere", P2 = 1 });
            Assert.IsTrue(Decide().Cancelled, "对手能从另一处移除标志时不能假定遏制会保住巴黎");
        }

        public void TestInformedBotReservesItsOnlyUnconditionalCounterForAKnownFollowUp()
        {
            var snap = Snap(phase: TurnManager.TurnPhase.ActionSecond);
            var counter = JzWmFixture.Load("XQ", "XQ004_mochuxianshi");
            var current = JzWmFixture.Load("LC", "LC006_waerdexiushi");
            HandCard(snap, "counter").TemplateUid = counter.UID;
            var entry = new StackEntrySnap { IsCard = true, ControllerId = 2, SourceUid = "current", SourceTemplateUid = current.UID };
            snap.Stack.Add(entry);
            snap.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = "counter", TargetUids = { "current" } });
            var future = new PlayerCardData { Cost = 5, CategoryFlag = CardCategory.Character, Power = 7, Strength = 5, Defense = 4 };
            var info = new BotOpponentInfo { Mana = 5,
                Hand = new[] { new BotKnownCard(future, CardZone.Hand, null, 5, null) } };
            PlayerIntent.Kind Decide(BotOpponentInfo opponent) => BotBrain.DecideAction(snap, 1,
                context: new BotBrain.ActionContext { TemplateOf = _ => counter, Opponent = opponent }).Value.Kind;
            Assert.AreEqual(PlayerIntent.Kind.Pass, Decide(info));
            Assert.AreEqual(PlayerIntent.Kind.PlayCard, Decide(null));
            FieldCardOf(snap, "ally", 1);
            entry.Targets.Add(new StackTargetSnap { CardUid = "ally" });
            entry.Impact = StackImpact.Removal;
            Assert.AreEqual(PlayerIntent.Kind.PlayCard, Decide(info));
        }

        public void TestBotDeclinesOptionalSymmetricDrawThatMostlyHelpsItsOpponent()
        {
            var snap = Snap();
            for (int i = 0; i < 6; i++)
            {
                HandCard(snap, "own" + i);
                snap.Zones.Add(new ZoneCardRef { Zone = CardZone.Deck, ZoneOwnerId = 1, IsHidden = true });
            }
            HandCard(snap, "rival", 2);
            var effect = new EffectData { Actions = { new EffectAction { Verb = ActionVerb.Draw, Args = { "1", "双方" } } } };
            var request = Req(ChoiceRequest.Kind.SelectTriggerOrder);
            request.OptionUids.Add("source");
            request.OptionEffectIds.Add("shared-draw");
            ChoiceResult Decide() => BotBrain.DecideChoice(request, snap, 1, effectOf: (_, _) => effect);
            Assert.IsTrue(Decide().Cancelled);
            request.OptionForced.Add(true);
            request.ForceChoice = true;
            Assert.IsTrue(Decide().SelectedIndices.SequenceEqual(new[] { 0 }));
        }

        public void TestBotUnlocksSorceryOnlyIfItCanAffordAFollowUp()
        {
            var snap = Snap();
            snap.Players[0].EstablishAssetCount = 0;
            const string unlock = "XQ022_2_TapOrUntapSelfBothSides";
            FieldCardOf(snap, "senator", 2);
            var senator = snap.Zones.Last();
            senator.TemplateUid = "XQ022_zhouyiyuanbeilunxiensi";
            var spell = JzWmFixture.Load("JC", "JC005_liejieshu");
            HandCard(snap, "spell").TemplateUid = spell.UID;
            snap.Zones.Add(new ZoneCardRef { Uid = "matching-asset", TemplateUid = spell.UID,
                Zone = CardZone.AssetZone, ZoneOwnerId = 1 });
            snap.Zones.Add(new ZoneCardRef { Uid = "attachment", TemplateUid = "BQ039_donghezhitong",
                Zone = CardZone.AttachedZone, ControllerId = 2 });
            snap.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = "spell", TargetUids = { "attachment" } });
            snap.Players[0].AvailableMana = spell.Cost + 2;
            AddAbility(snap, "senator", unlock);
            var context = new BotBrain.ActionContext { TemplateOf = uid => uid == "spell" ? spell : null };
            PlayerIntent.Kind Decide() => BotBrain.DecideAction(snap, 1,
                playTargetOf: uid => uid == "spell" ? BotPlayProfile.Describe(spell) : null, context: context).Value.Kind;
            Assert.AreEqual(PlayerIntent.Kind.ActivateAbility, Decide());
            snap.Players[0].AvailableMana--;
            Assert.AreEqual(PlayerIntent.Kind.Pass, Decide());
            snap.Players[0].AvailableMana++;
            var mode = Req(ChoiceRequest.Kind.SelectEffectMode);
            mode.SourceUid = "senator";
            mode.SourceEffectId = unlock;
            mode.OptionLabels.AddRange(new[] { "横置", "重置" });
            Assert.AreEqual(0, BotBrain.DecideChoice(mode, snap, 1).SelectedIndices[0]);
            senator.IsTapped = true;
            Assert.AreEqual(PlayerIntent.Kind.PlayCard, Decide());
        }

        public void TestBotValuesAttachmentLossAndSealedCardRecoveryWhenPickingRemoval()
        {
            var snap = Snap();
            FieldCardOf(snap, "plain", 2);
            FieldCardOf(snap, "host", 2);
            snap.Zones.Add(new ZoneCardRef { Uid = "discard", TemplateUid = "BQ039_donghezhitong",
                Zone = CardZone.AttachedZone, ControllerId = 2, AttachedToUid = "host" });
            var destroy = new EffectData { Actions = { new EffectAction { Verb = ActionVerb.Destroy } } };
            var choice = Req(ChoiceRequest.Kind.SelectTarget);
            choice.SourceUid = "source";
            choice.SourceEffectId = "destroy";
            choice.OptionUids.AddRange(new[] { "plain", "host" });
            string Decide() => BotBrain.DecideChoice(choice, snap, 1, effectOf: (_, _) => destroy).SelectedUid;
            Assert.AreEqual("host", Decide());
            for (int i = 0; i < 3; i++)
                snap.Zones.Add(new ZoneCardRef { Uid = $"seal{i}", Zone = CardZone.SealedZone,
                    OwnerId = 2, SealedByUid = "host", IsHidden = true });
            Assert.AreEqual("plain", Decide(), "不为了拆一张附属而让对手收回三张封印");
        }

        public void TestGreenBotKeepsEmployeeOnAWinningCovertExceptToAnswerAThreat()
        {
            var snap = Snap();
            snap.Players[0].EstablishAssetCount = 0;
            var employee = JzWmFixture.Load("BH", "BH012_yebanyuangong");
            var role = JzWmFixture.Load("LC", "LC006_waerdexiushi");
            FieldCardOf(snap, "host", 1);
            var host = snap.Zones.Last();
            host.TemplateUid = role.UID;
            host.IsCovert = true;
            FieldCardOf(snap, "rival", 2);
            var rival = snap.Zones.Last();
            for (int i = 0; i < 8; i++)
                snap.Zones.Add(new ZoneCardRef { Zone = CardZone.Deck, ZoneOwnerId = 1, IsHidden = true });
            var worker = HandCard(snap, "employee");
            worker.TemplateUid = employee.UID;
            snap.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = worker.Uid, TargetUids = { host.Uid } });
            var context = new BotBrain.ActionContext
            {
                Archetype = "green-black-renown",
                TemplateOf = uid => uid == worker.Uid ? employee : uid == host.Uid ? role : null,
            };
            PlayerIntent.Kind Decide() => BotBrain.DecideAction(snap, 1, _ => 1,
                playTargetOf: uid => uid == worker.Uid ? BotPlayProfile.Describe(employee) : null,
                context: context).Value.Kind;
            Assert.AreEqual(PlayerIntent.Kind.PlayCard, Decide());
            worker.Zone = CardZone.AttachedZone;
            worker.ControllerId = 1;
            worker.AttachedToUid = host.Uid;
            Assert.AreEqual(PlayerIntent.Kind.Pass, Decide());
            rival.CurrentPower = 2;
            Assert.AreEqual(PlayerIntent.Kind.RevealCovert, Decide());
            rival.CurrentPower = 0;
            snap.Stack.Add(new StackEntrySnap { ControllerId = 2, Impact = StackImpact.Removal,
                Targets = { new StackTargetSnap { CardUid = host.Uid } } });
            Assert.AreEqual(PlayerIntent.Kind.RevealCovert, Decide());
        }

        public void TestBotDistinguishesBlockedDrawFromTakingCards()
        {
            var snap = Snap();
            for (int i = 0; i < 6; i++)
                snap.Zones.Add(new ZoneCardRef { Zone = CardZone.Deck, ZoneOwnerId = 1, IsHidden = true });
            snap.Players[0].DrawEffectsBlocked = true;
            var request = Req(ChoiceRequest.Kind.SelectTriggerOrder);
            request.OptionUids.AddRange(new[] { "draw", "take" });
            request.OptionEffectIds.AddRange(new[] { "draw", "take" });
            var draw = new EffectData { Actions = { new EffectAction { Verb = ActionVerb.Draw } } };
            var take = new EffectData
                { Actions = { new EffectAction { Verb = ActionVerb.DrawFromBottom, Args = { "1", "不计抓牌" } } } };
            var choice = BotBrain.DecideChoice(request, snap, 1, effectOf: (_, effect) => effect == "draw" ? draw : take);
            Assert.IsTrue(choice.SelectedIndices.SequenceEqual(new[] { 1 }));
        }

        public void TestMandatoryLibraryMarginResolvesInvestigationBeforeReturn()
        {
            var snap = Snap();
            snap.View.ViewerPlayerId = 1;
            snap.Players[0].VictoryThreshold = snap.Players[1].VictoryThreshold = 20;
            snap.AreaCards.Add(new ZoneCardRef { Uid = "area1", ZoneDetailId = "1", TemplateUid = "DQ024_bali" });
            snap.AreaMarks.Add(new AreaMarkSnap { AreaUid = "area1", P2 = 3 });
            FieldCardOf(snap, "ours", 1);
            var ours = snap.Zones.Last();
            ours.OwnerId = 1;
            ours.CurrentInvestigation = 1;
            FieldCardOf(snap, "theirs", 2);
            snap.Zones.Last().CurrentPower = 1;

            var tactics = new BotTactics(snap, 1);
            Assert.AreEqual(-1, tactics.MandatoryLibraryMargin(0));
            Assert.AreEqual(0, tactics.MandatoryLibraryMargin(0, ours));
            var tap = new EffectData { Actions = { new EffectAction { Verb = ActionVerb.Tap } } };
            Assert.IsTrue(tactics.InvestigationRelief(ours.Uid, "answer", tap) > 0);
            ours.OwnerId = 2;
            Assert.AreEqual(-1, tactics.MandatoryLibraryMargin(0, ours));
        }

        public void TestLibraryBudgetReservesPendingDrawsAndRespectsSkippedContests()
        {
            var snap = Snap();
            snap.View.ViewerPlayerId = 1;
            snap.AreaCards.Add(new ZoneCardRef { Uid = "area1", ZoneDetailId = "1" });
            for (int i = 0; i < 6; i++)
                snap.Zones.Add(new ZoneCardRef { Zone = CardZone.Deck, ZoneOwnerId = 1 });
            FieldCardOf(snap, "ours", 1);
            snap.Zones.Last().CurrentInvestigation = 1;
            snap.Stack.Add(new StackEntrySnap { P1PendingDraw = 2, P2PendingDraw = 3 });
            Assert.AreEqual(1, new BotTactics(snap, 1).LibraryBudget());
            snap.SkippedAreaContests = new() { ["area1"] = 1 << (int)CombatManager.CombatType.Investigation };
            Assert.AreEqual(2, new BotTactics(SnapshotFilter.ForPlayer(snap, 1), 1).LibraryBudget());
            snap.Players[0].DrawEffectsBlocked = true;
            snap.Stack[0].P1PendingTake = 1;
            Assert.AreEqual(3, new BotTactics(snap, 1).LibraryBudget());
        }

        public void TestInformedBotForecastsOnlyAffordableGraveyardRoutesWithMatchingTargets()
        {
            var snap = Snap();
            snap.Zones.AddRange(new[]
            {
                new ZoneCardRef { Uid = "eligible", Zone = CardZone.Graveyard, ZoneOwnerId = 2, TemplateUid = "XQ046_wumingshiti" },
                new ZoneCardRef { Uid = "other", Zone = CardZone.Graveyard, ZoneOwnerId = 2, TemplateUid = "JC052_zhongyandeshikoudi" },
            });
            var spell = new PlayerCardData
            {
                EffectDataList = { new EffectData { Timing = EffectTiming.OnSorceryCast, Actions =
                {
                    new EffectAction { Verb = ActionVerb.MoveToZone, Args = { "我方墓地:名称:无名尸体", "争夺区" } },
                } } },
            };
            var hand = new[] { new BotKnownCard(spell, CardZone.Hand, null, 2, null) };
            Assert.IsNull(new BotTactics(snap, 1, opponent: new BotOpponentInfo { Hand = hand, Mana = 1 }).LikelyEnemyGraveArrival());
            var opponent = new BotOpponentInfo { Hand = hand, Mana = 2 };
            Assert.AreEqual("XQ046_wumingshiti", new BotTactics(snap, 1, opponent: opponent).LikelyEnemyGraveArrival()?.UID);
            snap.GraveyardLocked = true;
            Assert.IsNull(new BotTactics(snap, 1, opponent: opponent).LikelyEnemyGraveArrival());
        }

        public void TestForecastUsesTheNativeSecretMarkerRevivalCap()
        {
            var snap = Snap();
            const string payload = "BQ082_duyaozhuanjiasaibasidian";
            snap.Zones.Add(new ZoneCardRef { Uid = "eligible", Zone = CardZone.Graveyard, ZoneOwnerId = 2, TemplateUid = payload });
            for (int i = 0; i < 2; i++)
                snap.Zones.Add(new ZoneCardRef { Uid = $"asset{i}", Zone = CardZone.AssetZone, ZoneOwnerId = 2,
                    ControllerId = 2, TemplateUid = payload });
            var council = new ZoneCardRef { Uid = "council", Zone = CardZone.CouncilZone, ZoneOwnerId = 2, ControllerId = 2 };
            snap.Zones.Add(council);
            var spell = JzWmFixture.Load("BQ", "BQ089_shenghuagaizaoshoushu");
            var info = new BotOpponentInfo { Mana = 2, Hand = new[] { new BotKnownCard(spell, CardZone.Hand, null, 2, null) } };
            Assert.IsNull(new BotTactics(snap, 1, opponent: info).LikelyEnemyGraveArrival());
            council.Counters[Script.Manager.CouncilMarks.Secret] = 1;
            Assert.AreEqual(payload, new BotTactics(snap, 1, opponent: info).LikelyEnemyGraveArrival()?.UID);
        }

        public void TestDuelRevivalForecastUsesNativeWinBonusAndTappedEntry()
        {
            var snap = Snap();
            HandCard(snap, "our-card");
            var sebastian = JzWmFixture.Load("BQ", "BQ082_duyaozhuanjiasaibasidian");
            var shown = JzWmFixture.Probe("their-duel-card");
            shown.Cost = 6;
            snap.Zones.Add(new ZoneCardRef { Uid = "payload", Zone = CardZone.Graveyard, ZoneOwnerId = 2,
                TemplateUid = "XQ046_wumingshiti" });
            var opponent = new BotOpponentInfo { Mana = sebastian.Cost, Hand = new[]
                { new BotKnownCard(sebastian, CardZone.Hand, null, sebastian.Cost, null), new BotKnownCard(shown, CardZone.Hand, null, 6, null) } };
            var arrival = new BotTactics(snap, 1, opponent: opponent).LikelyEnemyRecovery();
            Assert.IsNotNull(arrival);
            Assert.AreEqual("XQ046_wumingshiti", arrival.Card.UID);
            Assert.AreEqual(sebastian.Cost, arrival.TotalCost);
            Assert.AreEqual(0.85, arrival.Confidence);
            Assert.IsTrue(arrival.EntersTapped);
            var payload = snap.Zones.Single(c => c.Uid == "payload");
            Assert.IsTrue(BotTactics.SebastianTarget(payload));
            payload.SubCategories.Add("学者");
            Assert.IsFalse(BotTactics.SebastianTarget(payload));
            Assert.IsNull(new BotTactics(snap, 1, opponent: opponent).LikelyEnemyRecovery());
            payload.SubCategories.Clear();
            Assert.IsNotNull(new BotTactics(snap, 1, opponent: opponent).LikelyEnemyRecovery());
            payload.TemplateUid = sebastian.UID;
            Assert.IsFalse(BotTactics.SebastianTarget(payload));
            Assert.IsNull(new BotTactics(snap, 1, opponent: opponent).LikelyEnemyRecovery(), "毒药专家不能复活另一位学者");
        }

        public void TestFuneralValuesDuelGraveReturnOnlyWithAnOpenRouteAndRecastBudget()
        {
            var snap = Snap();
            var flute = JzWmFixture.Load("WM", "WM010_jihuasaergongzhidi");
            var sebastian = JzWmFixture.Load("BQ", "BQ082_duyaozhuanjiasaibasidian");
            var shown = JzWmFixture.Probe("their-duel-card");
            shown.Cost = 5;
            HandCard(snap, "our-card");
            for (int i = 0; i < 5; i++)
                foreach (int seat in new[] { 1, 2 }) snap.Zones.Add(new ZoneCardRef { Zone = CardZone.Deck, ZoneOwnerId = seat, IsHidden = true });
            snap.Zones.Add(new ZoneCardRef { Uid = "flute", Zone = CardZone.Graveyard, OwnerId = 2, ZoneOwnerId = 2,
                TemplateUid = flute.UID });
            snap.Zones.Add(new ZoneCardRef { Uid = "asset", Zone = CardZone.AssetZone, ControllerId = 2, ZoneOwnerId = 2,
                TemplateUid = flute.UID });
            double Value(int enemyMana) => new BotTactics(snap, 1, opponent: new BotOpponentInfo { Mana = enemyMana,
                Hand = new[] { new BotKnownCard(shown, CardZone.Hand, null, 5, null) } }).Funeral("flute", 1, ownWindow: true);
            Assert.AreEqual(0d, Value(1));
            snap.Stack.Add(new StackEntrySnap { ControllerId = 2, SourceTemplateUid = sebastian.UID,
                EffectId = "BQ082_2_EnterDuelPlusTwoThenReviveIfWon" });
            Assert.AreEqual(0d, Value(0));
            Assert.IsTrue(Value(1) > 0);
            snap.GraveyardLocked = true;
            Assert.AreEqual(0d, Value(1));
        }

        public void TestBotAvoidsMillingItsLastDrawOrAnOpponentWithHeadquarters()
        {
            var snap = Snap();
            snap.Zones.Add(new ZoneCardRef { Zone = CardZone.Deck, ZoneOwnerId = 1 });
            for (int i = 0; i < 6; i++) snap.Zones.Add(new ZoneCardRef { Zone = CardZone.Deck, ZoneOwnerId = 2 });
            var mill = new EffectData { Target = new TargetSpec { Kind = TargetKind.Player }, Actions =
            {
                new EffectAction { Verb = ActionVerb.MillTopToGraveyard, Args = { "2", "目标玩家" } },
            } };
            var request = Req(ChoiceRequest.Kind.SelectPlayer);
            request.SourceUid = "miller";
            request.SourceEffectId = "mill";
            request.OptionPlayerIds.AddRange(new[] { 1, 2 });
            Assert.AreEqual(2, BotBrain.DecideChoice(request, snap, 1, effectOf: (_, _) => mill).SelectedPlayerId);
            snap.HeadquartersPlayers.Add(2);
            Assert.AreEqual(0.0, new BotTactics(snap, 1).MillValue(mill, 2));
            Assert.IsTrue(new BotTactics(snap, 1).MillValue(mill, 1) < -80);

            mill.Actions[0].Args[1] = "双方";
            var order = Req(ChoiceRequest.Kind.SelectTriggerOrder);
            order.OptionUids.Add("miller");
            order.OptionEffectIds.Add("mill");
            Assert.IsTrue(BotBrain.DecideChoice(order, snap, 1, effectOf: (_, _) => mill).Cancelled);
        }

        public void TestCriminalMarketUsesRevivalPayloadOnlyWhenCurbIsWorthItsCost()
        {
            var snap = Snap();
            var payload = HandCard(snap, "payload");
            payload.TemplateUid = "BQ086_yajiadadesadijin";
            var engine = HandCard(snap, "engine");
            engine.TemplateUid = "BQ082_duyaozhuanjiasaibasidian";
            const string effectId = "WM063_2_DiscardCharacterCurb";
            Assert.AreEqual(0.0, new BotTactics(snap, 1).CriminalMarket(effectId, null, 1));

            snap.Players[1].ScoreTotal = 4;
            snap.Players[1].VictoryThreshold = 8;
            snap.AreaCards.Add(new ZoneCardRef { Uid = "area1", ZoneDetailId = "1", TemplateUid = "DQ024_bali" });
            snap.AreaMarks.Add(new AreaMarkSnap { AreaUid = "area1", P2 = 3 });
            FieldCardOf(snap, "enemy", 2);
            snap.Zones.Last().CurrentPower = 1;
            Assert.IsTrue(new BotTactics(snap, 1).CriminalMarket(effectId, null, 1) >= 90);
            var choice = Req(ChoiceRequest.Kind.SelectZoneCard);
            choice.SourceEffectId = effectId;
            choice.OptionUids.AddRange(new[] { engine.Uid, payload.Uid });
            Assert.AreEqual(payload.Uid, BotBrain.DecideChoice(choice, snap, 1, null, null, null, null,
                BotDifficulty.Normal, "black-purple-criminals", null).SelectedUid);
        }

        public void TestMonasteryRuinDeniesAWinningPointAndDoomPaysOnlyNeededTime()
        {
            var snap = Snap();
            snap.Players[1].ScoreTotal = 4;
            snap.Players[1].VictoryThreshold = 8;
            snap.AreaCards.Add(new ZoneCardRef { Uid = "area1", ZoneDetailId = "1", TemplateUid = "DQ024_bali" });
            snap.AreaMarks.Add(new AreaMarkSnap { AreaUid = "area1", P2 = 4 });
            Assert.AreEqual(110.0, new BotTactics(snap, 1).RuinPlacement("area1"));

            for (int i = 2; i <= 4; i++)
            {
                var area = new ZoneCardRef { Uid = $"area{i}", ZoneDetailId = i.ToString() };
                area.Counters[AreaManager.DestroyMarkName] = 1;
                snap.AreaCards.Add(area);
            }
            var doom = HandCard(snap, "doom");
            doom.TemplateUid = "JZ042_morizhongjianglin";
            FieldCardOf(snap, "priest", 1);
            var priest = snap.Zones.Last();
            priest.TemplateUid = "JC045_zhongbaijisi";
            priest.Counters[GameMarkers.Time] = 3;
            FieldCardOf(snap, "ordinary", 1);
            snap.Zones.Last().Counters[GameMarkers.Time] = 4;
            var pay = Req(ChoiceRequest.Kind.SelectActivationCost);
            pay.SourceUid = doom.Uid;
            pay.NumberMin = 0;
            pay.NumberMax = 7;
            pay.OptionUids.AddRange(new[] { "priest", "ordinary" });
            pay.OptionMaxAmounts.AddRange(new[] { 3, 4 });
            var result = BotBrain.DecideChoice(pay, snap, 1, costOf: _ => 19);
            Assert.IsFalse(result.Cancelled);
            Assert.IsTrue(result.SelectedUids.SequenceEqual(new[] { "ordinary" }));
            Assert.IsTrue(result.SelectedAmounts.SequenceEqual(new[] { 2 }));
        }

        public void TestMatriarchChoosesASealPayoffWithAPrivateDreamPayload()
        {
            var snap = Snap();
            snap.View.ViewerPlayerId = 1;
            for (int i = 0; i < 8; i++) snap.Zones.Add(new ZoneCardRef { Zone = CardZone.Deck, ZoneOwnerId = 1 });
            FieldCardOf(snap, "matriarch", 1);
            FieldCardOf(snap, "host", 1);
            snap.Zones.Last().TemplateUid = "WM068_youmingsheng";
            var request = Req(ChoiceRequest.Kind.ForceChoice);
            request.SourceUid = "matriarch";
            request.SourceEffectId = "WM071_4_EndSearchDreamCharacter";
            request.SearchPayload = new ZoneCardRef { Uid = "dream", Zone = CardZone.Deck, ZoneOwnerId = 1,
                TemplateUid = "XQ041_qidizhimeng" };
            request.OptionUids.AddRange(new[] { "手牌", "封印", "暗藏进场" });
            snap.PendingInput = request;
            Assert.AreEqual("封印", BotBrain.DecideChoice(request, snap, 1).SelectedUid);
            Assert.AreEqual("dream", SnapshotFilter.ForPlayer(snap, 1).PendingInput.SearchPayload.Uid);
            Assert.IsNull(SnapshotFilter.ForPlayer(snap, 2).PendingInput);
        }

        public void TestShoggothClaimsItsThirdTaskAndDoesNotRepeatTheQueuedCommand()
        {
            var snap = Snap();
            var task = (PlayerCardData)Script.IO.CardTemplateLookup.ResolveByUid("BQ112_bingfenggulingqin");
            snap.AreaCards.Add(new ZoneCardRef { Uid = "task", TemplateUid = task.UID, ZoneDetailId = "1", ControllerId = 1 });
            snap.AreaMarks.Add(new AreaMarkSnap { AreaUid = "task", P1 = task.TaskRequiredPower - 1 });
            snap.TaskAreaWins[1] = 2;
            var request = Req(ChoiceRequest.Kind.SelectEffectMode);
            request.SourceEffectId = "BQ109_1_CoreCommandModes";
            request.OptionLabels.AddRange(new[] { "移动核心", "防御与抓牌", "放置势力" });
            Assert.AreEqual(2, BotBrain.DecideChoice(request, snap, 1, null, null, null, null, BotDifficulty.Normal,
                "shoggoth-locking", null).SelectedIndices.Single());
            snap.Stack.Add(new StackEntrySnap
            {
                ControllerId = 1, SourceTemplateUid = "BQ109_jichuceshi",
                Targets = { new StackTargetSnap { AreaUid = "task" } },
            });
            Assert.AreEqual(0.0, new BotTactics(snap, 1).CommandPoint("task", tentacle: false));
        }

        public void TestBakuRoundsOutASealBatchInsteadOfTakingDuplicateEngines()
        {
            var snap = Snap();
            var request = Req(ChoiceRequest.Kind.SelectDeckCard);
            request.SourceEffectId = "BQ011_1_SearchDeckSealOnCouncil";
            request.SelectCount = 2;
            request.OptionCardRefs.AddRange(new[]
            {
                new ZoneCardRef { Uid = "maze1", TemplateUid = "BQ005_duozhongmengjingmigong" },
                new ZoneCardRef { Uid = "maze2", TemplateUid = "BQ005_duozhongmengjingmigong" },
                new ZoneCardRef { Uid = "anchor", TemplateUid = "BQ009_jingshenmaodian" },
            });
            request.OptionUids.AddRange(request.OptionCardRefs.Select(c => c.Uid));
            var result = BotBrain.DecideChoice(request, snap, 1, null, null, null, null,
                BotDifficulty.Normal, "yellow-purple-baku", null);
            Assert.IsTrue(result.SelectedUids.SequenceEqual(new[] { "maze1", "anchor" }));
        }

        public void TestBakuResetRequiresAWorthwhileTapAfterTheSeal()
        {
            var snap = Snap();
            HandCard(snap, "anchor").TemplateUid = "BQ009_jingshenmaodian";
            FieldCardOf(snap, "maze", 1);
            snap.Zones[^1].TemplateUid = "BQ005_duozhongmengjingmigong";
            snap.Zones[^1].IsTapped = true;
            FieldCardOf(snap, "enemy", 2);
            var enemy = snap.Zones[^1];
            enemy.CurrentStrength = 4;
            enemy.CurrentPower = 4;
            Assert.IsTrue(new BotTactics(snap, 1).BakuResetRevealValue() >= 30);
            enemy.HasGuard = true;
            Assert.IsTrue(new BotTactics(snap, 1).BakuResetRevealValue() < 30);
        }

        public void TestCoreMoveCountsAnAttachedContactForTheThirdTask()
        {
            var snap = Snap();
            AddArea(snap, "area1");
            var task = (PlayerCardData)Script.IO.CardTemplateLookup.ResolveByUid("BQ112_bingfenggulingqin");
            snap.AreaCards.Add(new ZoneCardRef { Uid = "task", TemplateUid = task.UID, ControllerId = 1 });
            snap.AreaMarks.Add(new AreaMarkSnap { AreaUid = "task", P1 = task.TaskRequiredPower - 1 });
            snap.TaskAreaWins[1] = 2;
            snap.Zones.Add(new ZoneCardRef { Uid = "council", TemplateUid = "MSBQ02_xiugesi", Zone = CardZone.CouncilZone,
                ZoneOwnerId = 1, ControllerId = 1 });
            FieldCardOf(snap, "core", 1);
            snap.Zones[^1].TemplateUid = "BQ043_fanrongzheyisenhade";
            snap.Zones.Add(new ZoneCardRef { Uid = "contact", TemplateUid = "BQ066_jietouxianren", Zone = CardZone.AttachedZone,
                ControllerId = 1, ZoneDetailId = "area1", IsAttached = true, AttachedToUid = "core" });
            Assert.IsTrue(new BotTactics(snap, 1).CoreMoveValue("task") >= 150);
            snap.Zones[^1].PrintedEffectsSuppressed = true;
            Assert.IsTrue(new BotTactics(snap, 1).CoreMoveValue("task") < 150);
        }

        public void TestDoomMarkerCountsAttachmentsInTheSameArea()
        {
            var snap = Snap();
            AddArea(snap, "area1");
            snap.AreaCards[0].Counters[GameMarkers.Time] = 2;
            snap.Zones.Add(new ZoneCardRef { Uid = "attachment", Zone = CardZone.AttachedZone,
                ZoneDetailId = "area1", CurrentDefense = -1, Counters = { [GameMarkers.Time] = 1 } });
            double ready = new BotTactics(snap, 1).TimeMarkerValue("area1");
            snap.Zones[0].ZoneDetailId = "another-area";
            Assert.IsTrue(ready > new BotTactics(snap, 1).TimeMarkerValue("area1") + 10);
        }

        public void TestWhaleBenefitsFromShepherdOnlyWithSecrecy()
        {
            var snap = Snap();
            var council = new ZoneCardRef { Uid = "council", Zone = CardZone.CouncilZone,
                ControllerId = 1, ZoneOwnerId = 1 };
            snap.Zones.Add(council);
            FieldCardOf(snap, "whale", 1);
            snap.Zones[^1].TemplateUid = "JZ064_youlingjing";
            var shepherd = HandCard(snap, "shepherd");
            shepherd.TemplateUid = "WM066_yuanchumuzhebeilasikesi";
            Assert.AreEqual(0.0, new BotTactics(snap, 1).MotherPairValue(shepherd, 0));
            council.Counters[CouncilMarks.Secret] = 1;
            Assert.IsTrue(new BotTactics(snap, 1).MotherPairValue(shepherd, 0) > 0);
            snap.View.ViewerPlayerId = 1;
            Assert.AreEqual(0.0, new BotTactics(snap, 1).MotherPairValue(shepherd, 0));
        }

        public void TestMatriarchWhalesShareTheNextRoundLibraryReserve()
        {
            var snap = Snap();
            for (int i = 0; i < 3; i++) AddArea(snap, $"area-{i}");
            for (int i = 0; i < 6; i++) HandCard(snap, $"hand-{i}");
            for (int i = 0; i < 7; i++)
                snap.Zones.Add(new ZoneCardRef { Uid = $"deck-{i}", Zone = CardZone.Deck, ZoneOwnerId = 1 });
            var request = Req(ChoiceRequest.Kind.SelectTriggerOrder);
            request.OptionUids.AddRange(new[] { "whale1", "whale2" });
            request.OptionEffectIds.AddRange(new[] { "bottom", "bottom" });
            var take = new EffectData { Actions = {
                new EffectAction { Verb = ActionVerb.DrawFromBottom, Args = { "1", "不计抓牌" } },
            } };
            ChoiceResult Decide() => BotBrain.DecideChoice(request, snap, 1, null, null, (_, _) => take,
                null, BotDifficulty.Normal, "purple-matriarch", null);
            Assert.AreEqual(1, Decide().SelectedIndices.Count);
            snap.Zones.RemoveAt(snap.Zones.Count - 1);
            Assert.IsTrue(Decide().Cancelled);
            snap.Zones.RemoveAll(c => c.Uid == "hand-0");
            Assert.AreEqual(2, Decide().SelectedIndices.Count);
        }

        public void TestFlickerRequiresRealRecoveryOrAHostileTarget()
        {
            var snap = Snap();
            snap.Players[0].EstablishAssetCount = 0;
            var flicker = JzWmFixture.Load("JZ", "JZ005_shanshuo");
            HandCard(snap, "flicker").TemplateUid = flicker.UID;
            FieldCardOf(snap, "host", 1, defense: 6);
            var host = snap.Zones.Last();
            snap.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = "flicker", TargetUids = { host.Uid } });
            var context = new BotBrain.ActionContext { TemplateOf = uid => uid == "flicker" ? flicker : null };
            PlayerIntent.Kind Decide() => BotBrain.DecideAction(snap, 1, context: context).Value.Kind;
            Assert.AreEqual(PlayerIntent.Kind.Pass, Decide());
            host.Damage = 4;
            Assert.AreEqual(PlayerIntent.Kind.PlayCard, Decide());
            host.Damage = 0;
            snap.Stack.Add(new StackEntrySnap { ControllerId = 2, Impact = StackImpact.Removal,
                Targets = { new StackTargetSnap { CardUid = host.Uid } } });
            Assert.AreEqual(PlayerIntent.Kind.PlayCard, Decide());
        }

        public void TestWheelRefillsOwnLibraryOncePerActionStep()
        {
            var snap = Snap();
            snap.Players[0].EstablishAssetCount = 0;
            var wheel = JzWmFixture.Load("XQ", "XQ002_lunhuimiyi");
            HandCard(snap, "wheel").TemplateUid = wheel.UID;
            snap.Zones.Add(new ZoneCardRef { Zone = CardZone.Deck, ZoneOwnerId = 1, IsHidden = true });
            for (int i = 0; i < 3; i++)
                snap.Zones.Add(new ZoneCardRef { Zone = CardZone.Graveyard, ZoneOwnerId = 1 });
            var context = new BotBrain.ActionContext { Archetype = "yellow-white-spells", TemplateOf = _ => wheel };
            PlayerIntent.Kind Decide() => BotBrain.DecideAction(snap, 1, context: context).Value.Kind;
            Assert.AreEqual(PlayerIntent.Kind.PlayCard, Decide());
            var pick = Req(ChoiceRequest.Kind.SelectPlayer);
            pick.SourceEffectId = "XQ002_1_ShuffleSelfAndGraveyardThenCurb";
            pick.OptionPlayerIds.AddRange(new[] { 2, 1 });
            Assert.AreEqual(1, BotBrain.DecideChoice(pick, snap, 1).SelectedPlayerId);
            snap.PublicHistory.Add(new PublicHistoryEvent { Turn = snap.TurnCount, Phase = snap.CurrentPhase,
                Seat = 1, Kind = PublicHistoryKind.Play, PublicTemplateUid = wheel.UID, TargetPlayerId = 1 });
            Assert.AreEqual(PlayerIntent.Kind.Pass, Decide());
            snap.TurnCount++;
            Assert.AreEqual(PlayerIntent.Kind.PlayCard, Decide());
        }

        public void TestHardWheelRecoveryDrawUsesOnlySafeLibraryMargin()
        {
            var snap = Snap();
            snap.View.ViewerPlayerId = 1;
            var wheel = JzWmFixture.Load("XQ", "XQ002_lunhuimiyi");
            var info = new BotOpponentInfo { OwnDeck = new[] { new BotKnownCard(wheel, CardZone.Deck, null, 3, null) } };
            snap.Zones.Add(new ZoneCardRef { Uid = "deck-a", Zone = CardZone.Deck, ZoneOwnerId = 1, IsHidden = true });
            snap.Zones.Add(new ZoneCardRef { Uid = "deck-b", Zone = CardZone.Deck, ZoneOwnerId = 1, IsHidden = true });
            snap.Zones.Add(new ZoneCardRef { Uid = "grave", Zone = CardZone.Graveyard, ZoneOwnerId = 1 });
            snap.PublicHistory.Add(new PublicHistoryEvent { Turn = snap.TurnCount, Phase = snap.CurrentPhase,
                Seat = 1, Kind = PublicHistoryKind.Play, PublicTemplateUid = wheel.UID, TargetPlayerId = 2 });
            BotTactics Tactics() => new BotTactics(snap, 1, "yellow-white-spells", info);
            Assert.AreEqual(0, Tactics().LibraryBudget());
            Assert.AreEqual(0, Tactics().WheelRecoveryAllowance(2));
            Assert.AreEqual(1, Tactics().WheelRecoveryAllowance(3));
            snap.Stack.Add(new StackEntrySnap { P1PendingDraw = 1 });
            Assert.AreEqual(0, Tactics().WheelRecoveryAllowance(3));
        }

        public void TestSearchForecastDistinguishesDeckLockAndGraveRetrieval()
        {
            var snap = Snap();
            snap.View.ViewerPlayerId = 1;
            const string uid = "JC043_zonghuokuang";
            for (int i = 0; i < 5; i++) snap.Zones.Add(new ZoneCardRef
                { Uid = $"deck-{i}", Zone = CardZone.Deck, ZoneOwnerId = 1, IsHidden = true });
            snap.Zones.Add(new ZoneCardRef { Uid = "grave", Zone = CardZone.Graveyard, ZoneOwnerId = 1, TemplateUid = uid });
            var search = new EffectAction { Verb = ActionVerb.Search, Args = { "类别:角色", "手牌", "", "牌库" } };
            double? Score() => new BotTactics(snap, 1, ownLibrary: new Dictionary<string, int> { [uid] = 1 })
                .SearchToHandValue(search);
            Assert.IsTrue(Score() > 0);
            snap.OwnDeckSearchBlocked = true;
            Assert.IsTrue(Score() < 0);
            search.Args[3] = "墓地";
            Assert.IsTrue(Score() > 0);
            snap.GraveyardLocked = true;
            Assert.IsTrue(Score() > 0, "单纯检索进手不属于选择墓地目标或从墓地进场");
        }

        public void TestTopSearchUsesOnlyReachableLibrarySlots()
        {
            var snap = Snap();
            snap.View.ViewerPlayerId = 1;
            for (int i = 0; i < 6; i++) snap.Zones.Add(new ZoneCardRef { Uid = $"deck-{i}", Zone = CardZone.Deck, ZoneOwnerId = 1 });
            var spell = new PlayerCardData { CategoryFlag = CardCategory.Sorcery };
            var role = new PlayerCardData { CategoryFlag = CardCategory.Character };
            var info = new BotOpponentInfo { OwnDeck = new[]
            {
                new BotKnownCard(spell, CardZone.Deck, null, 1, 0),
                new BotKnownCard(role, CardZone.Deck, null, 1, 1),
            } };
            var search = new EffectAction { Verb = ActionVerb.Search, Args = { "类别:角色", "手牌", "", "牌库顶:1" } };
            var tactics = new BotTactics(snap, 1, opponent: info);
            Assert.IsTrue(tactics.SearchToHandValue(search) < 0);
            search.Args[3] = "牌库顶:2";
            Assert.IsTrue(tactics.SearchToHandValue(search) > 0);
        }

        public void TestMandatoryLibraryBudgetKeepsCompoundAccessOrder()
        {
            var snap = Snap();
            AddArea(snap, "area1");
            FieldCardOf(snap, "returns", 1);
            snap.Zones[^1].OwnerId = 1;
            snap.Stack.Add(new StackEntrySnap { WonAreaUid = "area1", ControllerId = 2 });
            var effect = new EffectData { Actions = {
                new EffectAction { Verb = ActionVerb.Draw, Args = { "1" } },
                new EffectAction { Verb = ActionVerb.DrawFromBottom, Args = { "2", "不计抓牌" } },
            } };
            var stack = new global::StackManager();
            try
            {
                stack.Push(new StackEntry { ControllerId = 1, EffectDataEffect = effect });
                var entry = stack.ToSnapshot().Single();
                Assert.IsTrue(entry.OrderedLibraryAccess[0].CountsAsDraw);
                snap.Stack.Add(entry);
                Assert.AreEqual(0, new BotTactics(snap, 1).MandatoryLibraryMargin(2));
                entry.OrderedLibraryAccess.Reverse();
                Assert.IsTrue(new BotTactics(snap, 1).MandatoryLibraryMargin(2) < 0);
            }
            finally { stack.Free(); }
        }

        public void TestHugoModesKeepTheirMeaningAfterAnEarlierChoiceIsRemoved()
        {
            var snap = Snap();
            FieldCardOf(snap, "hugo", 1);
            FieldCardOf(snap, "wounded", 2, defense: 1);
            var pick = Req(ChoiceRequest.Kind.SelectEffectMode);
            pick.SourceUid = "hugo";
            pick.SourceEffectId = "BH023_3_PayFourTimeChooseUpToTwo";
            pick.OptionLabels.AddRange(new[] { "牺牲资产", "造成伤害", "完成选择" });
            pick.ModeOptionIndices = new List<int> { 2, 1, -1 };
            Assert.AreEqual(1, BotBrain.DecideChoice(pick, snap, 1).SelectedIndices.Single());
            snap.Zones.Last().HasDamageShield = true;
            Assert.AreEqual(2, BotBrain.DecideChoice(pick, snap, 1).SelectedIndices.Single());
        }

        public void TestJz019DoesNotSpendWithOnlyAnAreaAndNoCharacter()
        {
            var snap = Snap();
            snap.Players[0].EstablishAssetCount = 0;
            AddArea(snap, "area1");
            var spell = JzWmFixture.Load("JZ", "JZ019_akadiyazhiqiao");
            HandCard(snap, "spell").TemplateUid = spell.UID;
            var quote = new PlayTargetSnap { SourceUid = "spell" };
            snap.View.PlayTargets.Add(quote);
            var shape = BotPlayProfile.Describe(spell);
            Assert.IsTrue(shape?.RequiresAreaAndCard == true);
            BotBrain.PlannedAction Decide() => BotBrain.DecideAction(snap, 1, playTargetOf: _ => shape,
                context: new BotBrain.ActionContext { TemplateOf = _ => spell, PlayCost = _ => 1 }).Value;
            Assert.AreEqual(PlayerIntent.Kind.Pass, Decide().Kind);
            FieldCardOf(snap, "host", 1);
            quote.TargetUids.Add("host");
            Assert.IsTrue(Decide().Args.SequenceEqual(new[] { "spell", "area1", "host" }));
        }

        public void TestHugoSpellSuppliesBothLegalTargets()
        {
            var snap = Snap();
            snap.Players[0].EstablishAssetCount = 0;
            AddArea(snap, "area1");
            FieldCardOf(snap, "host", 1);
            snap.Zones.Last().Counters[GameMarkers.Time] = 3;
            var spell = JzWmFixture.Load("BH", "BH024_yuguodeshijianliu");
            HandCard(snap, "spell").TemplateUid = spell.UID;
            snap.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = "spell", TargetUids = { "host" } });
            var shape = BotPlayProfile.Describe(spell);
            Assert.IsTrue(shape?.RequiresAreaAndCard == true);
            var action = BotBrain.DecideAction(snap, 1, playTargetOf: _ => shape,
                context: new BotBrain.ActionContext { TemplateOf = _ => spell, PlayCost = _ => 1 });
            Assert.AreEqual(PlayerIntent.Kind.PlayCard, action.Value.Kind);
            Assert.IsTrue(action.Value.Args.SequenceEqual(new[] { "spell", "area1", "host" }));
        }

        public void TestGateRepeatsWeakeningOnlyWhenDamageBecomesLethal()
        {
            var snap = Snap();
            AddArea(snap, "area1");
            FieldCardOf(snap, "enemy", 2, defense: 2);
            snap.View.ViewerPlayerId = 1;
            for (int i = 0; i < 3; i++)
                snap.Zones.Add(new ZoneCardRef { Zone = CardZone.Deck, ZoneOwnerId = 1, IsHidden = true });
            var tactics = new BotTactics(snap, 1);
            Assert.IsTrue(tactics.GateMode(3) > tactics.GateMode(2));
            Assert.IsTrue(tactics.GateMode(2, new[] { 2 }, new[] { "enemy" }) > tactics.GateMode(3));
            Assert.IsTrue(tactics.GateMode(3, new[] { 3 }) < 0);
        }

        public void TestPredictionConsidersTheCopiesItAlreadyKeptOnTop()
        {
            var snap = Snap();
            snap.Players[0].AvailableMana = 3;
            var role = new PlayerCardData { UID = "role", Cost = 3, CategoryFlag = CardCategory.Character };
            var response = new PlayerCardData { UID = "response", Cost = 2, CategoryFlag = CardCategory.Sorcery };
            var req = Req(ChoiceRequest.Kind.Prediction);
            req.OptionUids.AddRange(new[] { "first", "copy", "response" });
            foreach (var uid in req.OptionUids)
                req.OptionCardRefs.Add(new ZoneCardRef { Uid = uid, Zone = CardZone.Deck, ZoneOwnerId = 1,
                    TemplateUid = uid == "response" ? response.UID : role.UID });
            var result = BotBrain.DecideChoice(req, snap, 1, templateOf: uid => uid == "response" ? response : role);
            Assert.IsTrue(result.SelectedUids.SequenceEqual(new[] { "first", "response" }));
            Assert.IsTrue(result.BottomUids.SequenceEqual(new[] { "copy" }));
        }

        public void TestGiftPayloadSelectionBudgetsLibraryUseAcrossAllPicks()
        {
            var snap = Snap();
            snap.View.ViewerPlayerId = 1;
            for (int i = 0; i < 5; i++)
                snap.Zones.Add(new ZoneCardRef { Zone = CardZone.Deck, ZoneOwnerId = 1, IsHidden = true });
            snap.Zones.Add(new ZoneCardRef { Uid = "council", Zone = CardZone.CouncilZone, ControllerId = 1 });
            var pick = Req(ChoiceRequest.Kind.SelectDeckCard);
            pick.SourceEffectId = "BH051_1_DuelSearchAndSeal";
            pick.SelectCount = 2;
            pick.SelectMin = 2;
            pick.SealHostUid = "council";
            pick.OptionUids.AddRange(new[] { "dream1", "dream2", "simple" });
            foreach (var uid in pick.OptionUids)
                pick.OptionCardRefs.Add(new ZoneCardRef
                    { Uid = uid, TemplateUid = uid == "simple" ? "LC006_waerdexiushi" : "XQ041_qidizhimeng" });
            var chosen = BotBrain.DecideChoice(pick, snap, 1);
            Assert.IsTrue(chosen.SelectedUids.SequenceEqual(new[] { "dream1", "simple" }));
        }

        public void TestControlDenialUsesTheOpponentsBudgetAndKnownThreat()
        {
            var snap = Snap();
            snap.Players[1].EstablishAssetCount = 0;
            for (int i = 0; i < 2; i++)
                snap.Zones.Add(new ZoneCardRef { Uid = "asset" + i, Zone = CardZone.AssetZone,
                    ControllerId = 2, ZoneOwnerId = 2 });
            var future = new PlayerCardData { Cost = 2, CategoryFlag = CardCategory.Character, Strength = 4 };
            var informed = new BotOpponentInfo { Mana = 5,
                Hand = new[] { new BotKnownCard(future, CardZone.Hand, null, 2, null) } };
            var effect = new EffectData { Actions = { new EffectAction { Verb = ActionVerb.Destroy } } };
            Assert.IsTrue(new BotTactics(snap, 1, opponent: informed).ControlGain("asset0", effect) > 10);
            snap.Zones[0].IsTapped = true;
            Assert.AreEqual(0d, new BotTactics(snap, 1, opponent: informed).ControlGain("asset0", effect));
        }

        public void TestPlacementOnlyCountsPrivilegeWhenPaymentLeavesAnAsset()
        {
            var snap = Snap();
            snap.Players[0].AvailableMana = 4;
            snap.AreaCards.Add(new ZoneCardRef { Uid = "area1", ZoneDetailId = "1", TemplateUid = "DQ024_bali" });
            FieldCardOf(snap, "opposing", 2);
            snap.Zones.Last().CurrentPower = 1;
            var role = new PlayerCardData { Power = 1 };
            Assert.IsTrue(new BotTactics(snap, 1).PlacementPrivilege("area1", role, 3, 0) > 0);
            Assert.AreEqual(0d, new BotTactics(snap, 1).PlacementPrivilege("area1", role, 4, 0));
            snap.Players[0].RemainingTieBreaks = 0;
            Assert.AreEqual(0d, new BotTactics(snap, 1).PlacementPrivilege("area1", role, 1, 0));
        }

        public void TestPrivilegeProjectionReplacesCovertPowerWhenRevealing()
        {
            var snap = Snap();
            snap.Players[0].AvailableMana = 4;
            snap.AreaCards.Add(new ZoneCardRef { Uid = "area1", ZoneDetailId = "1", TemplateUid = "DQ024_bali" });
            FieldCardOf(snap, "covert", 1);
            snap.Zones.Last().IsCovert = true;
            FieldCardOf(snap, "opposing", 2);
            snap.Zones.Last().CurrentPower = 2;
            var role = new PlayerCardData { Power = 2 };
            Assert.AreEqual(0d, new BotTactics(snap, 1).PlacementPrivilege("area1", role, 1, 0));
            Assert.IsTrue(new BotTactics(snap, 1).PlacementPrivilege("area1", role, 1, 0, replacingUid: "covert") > 0);
        }

        public void TestCurbDistributesLossToKeepBothClaims()
        {
            var snap = Snap();
            snap.AreaCards.Add(new ZoneCardRef { Uid = "one", TemplateUid = "DQ024_bali" });
            snap.AreaCards.Add(new ZoneCardRef { Uid = "two", TemplateUid = "DQ001_chenmodefeixu" });
            snap.AreaMarks.Add(new AreaMarkSnap { AreaUid = "one", P1 = 5, P2 = 3 });
            snap.AreaMarks.Add(new AreaMarkSnap { AreaUid = "two", P1 = 5 });
            var pick = Req(ChoiceRequest.Kind.CurbMarks);
            pick.OptionUids.AddRange(new[] { "one", "two" });
            pick.OptionMaxAmounts.AddRange(new[] { 5, 5 });
            pick.Amount = 2;
            var result = BotBrain.DecideChoice(pick, snap, 1);
            Assert.IsTrue(result.SelectedUids.SequenceEqual(new[] { "one", "two" }));
            Assert.IsTrue(result.SelectedAmounts.SequenceEqual(new[] { 1, 1 }));
        }

        public void TestAnchorPrefersCurbOnlyWhenItCanMatter()
        {
            var snap = Snap();
            snap.AreaCards.Add(new ZoneCardRef { Uid = "area1", TemplateUid = "DQ024_bali" });
            snap.Zones.Add(new ZoneCardRef { Zone = CardZone.Deck, ZoneOwnerId = 1, IsHidden = true });
            var request = Req(ChoiceRequest.Kind.SelectEffectMode);
            request.SourceEffectId = "BQ009_3_WhenSealedOnOwnCouncil";
            request.OptionLabels.AddRange(new[] { "遏制", "预测" });
            Assert.AreEqual(1, BotBrain.DecideChoice(request, snap, 1).SelectedIndices[0]);
            snap.AreaMarks.Add(new AreaMarkSnap { AreaUid = "area1", P2 = 4 });
            Assert.AreEqual(0, BotBrain.DecideChoice(request, snap, 1).SelectedIndices[0]);
        }

        public void TestCoreMoveDoesNotAbandonAWinningTaskForAnUnfinishedOne()
        {
            var snap = Snap();
            snap.AreaCards.Add(new ZoneCardRef { Uid = "area1", TemplateUid = "DQ024_bali" });
            snap.AreaCards.Add(new ZoneCardRef { Uid = "next-task", TemplateUid = "DQ001_chenmodefeixu" });
            snap.AreaMarks.Add(new AreaMarkSnap { AreaUid = "area1", P1 = 3 });
            var next = new AreaMarkSnap { AreaUid = "next-task" };
            snap.AreaMarks.Add(next);
            FieldCardOf(snap, "core", 1);
            snap.Zones.Last().CurrentPower = 1;
            var request = Req(ChoiceRequest.Kind.ForceChoice);
            request.SourceUid = "next-task";
            request.SourceEffectId = "BQ112_3_DrawAndOptionalMoveCore";
            request.MovingCardUid = "core";
            request.OptionalActionVerb = (int)ActionVerb.Move;
            request.OptionUids.AddRange(new[] { Script.Manager.EffectEngine.DirectAskYesUid, Script.Manager.EffectEngine.DirectAskNoUid });
            Assert.AreEqual(Script.Manager.EffectEngine.DirectAskNoUid, BotBrain.DecideChoice(request, snap, 1).SelectedUid);
            next.P1 = 3;
            Assert.AreEqual(Script.Manager.EffectEngine.DirectAskYesUid, BotBrain.DecideChoice(request, snap, 1).SelectedUid);
        }

        public void TestSilverEngineCanUseSpellAttachmentThroughSorceryLockOnlyWithLegalHost()
        {
            var snap = Snap();
            HandCard(snap, "silver").TemplateUid = JzWmFixture.Load("XG", "XG001_yinyaotanqiuzhe").UID;
            var eye = JzWmFixture.Load("BQ", "BQ039_donghezhitong");
            HandCard(snap, "eye").TemplateUid = eye.UID;
            for (int i = 0; i < 2; i++)
                snap.Zones.Add(new ZoneCardRef { Zone = CardZone.AssetZone, ZoneOwnerId = 1, Uid = "asset" + i,
                    TemplateUid = eye.UID });
            FieldCardOf(snap, "host", 2);
            snap.Zones.Last().TemplateUid = "XQ022_zhouyiyuanbeilunxiensi";
            var play = new PlayTargetSnap { SourceUid = "eye" };
            snap.View.PlayTargets.Add(play);
            double Score() => new BotTactics(snap, 1, "yellow-white-spells").RefillEngine("silver", null, 1, null);
            double noHost = Score();
            play.TargetUids.Add("host");
            Assert.IsTrue(Score() > noHost, "事务禁令不影响法术附属打出并触发银钥探求者");
            play.NormalPlayBlocked = true;
            Assert.AreEqual(noHost, Score());
        }

        public void TestReadMindChoosesOpponentAndExpiresOnConceal()
        {
            var snap = Snap();
            snap.View.ViewerPlayerId = 1;
            var pick = Req(ChoiceRequest.Kind.SelectPlayer);
            pick.SourceEffectId = "BQ010_3_InspectHandAndDraw";
            pick.OptionPlayerIds.AddRange(new[] { 1, 2 });
            Assert.AreEqual(2, BotBrain.DecideChoice(pick, snap, 1).SelectedPlayerId);
            var inspect = Req(ChoiceRequest.Kind.InspectCards);
            HandCard(snap, "placeholder", 2).IsHidden = true;
            inspect.OptionCardRefs.Add(new ZoneCardRef { ZoneOwnerId = 2, Zone = CardZone.Hand,
                TemplateUid = "JC091_mousha", Uid = "private" });
            var memory = new BotHandInspection();
            inspect.PlayerId = 2;
            memory.Observe(snap, 1, inspect);
            Assert.IsTrue(memory.Current(snap, 1) == null);
            inspect.PlayerId = 1;
            memory.Observe(snap, 1, inspect);
            Assert.IsTrue(memory.Current(snap, 1)?.Contains("JC091") == true);
            snap.PublicHistory.Add(new PublicHistoryEvent { Seq = 1, Seat = 2, Kind = PublicHistoryKind.DeployCovert });
            Assert.IsTrue(memory.Current(snap, 1) == null);
            memory.Observe(snap, 1, inspect);
            snap.DeckShuffleSeq++;
            Assert.IsTrue(memory.Current(snap, 1) == null);
        }

        public void TestStackGainUsesOnlySurvivingSacrificesAndIncludesBothSeats()
        {
            var s = Snap();
            ZoneCardRef Attachment(string id, int seat) => new()
            {
                Uid = id, ControllerId = seat, Zone = CardZone.AttachedZone,
                TemplateUid = "XQ032_mianbikuxiu"
            };
            s.Zones.Add(Attachment("one", 2));
            var fire = new StackEntrySnap { IsCard = true, SourceTemplateUid = "BQ108_shanhuo", ControllerId = 1 };
            double Value() => new BotTactics(s, 1).Wildfire(1);
            Assert.IsTrue(Value() > 0);
            s.Stack.Add(fire);
            Assert.AreEqual(0.0, Value());
            s.Stack.Add(BoardChange(ActionVerb.TerminateSelectedStackEntry, null, 0));
            Assert.IsTrue(Value() > 0, "第一张将被终止时仍可补第二张");
            s.Stack.Clear();
            fire.FaceDown = true;
            s.Stack.Add(fire);
            Assert.IsTrue(Value() > 0);
            fire.FaceDown = false;
            fire.BoardForecastOpaque = true;
            Assert.IsTrue(Value() > 0);
            fire.BoardForecastOpaque = false;
            s.Zones.Add(Attachment("two", 2));
            Assert.IsTrue(Value() > 0);
            s.Zones[1].AttachedToUid = "one";
            Assert.IsTrue(Value() > 0, "对手可先牺牲挂件，仍有宿主值得处理");
            s.Zones[0].ControllerId = 1;
            s.Zones.Add(Attachment("valuable", 2));
            s.Zones[2].CurrentPower = 4;
            s.FirstPlayerId = 1;
            Assert.AreEqual(0.0, Value(), "先手宿主离场带走挂件，后手必须牺牲另一个附属");
            s.FirstPlayerId = 2;
            Assert.IsTrue(Value() > 0, "换先手后对手可先牺牲挂件，保住高价值附属");
            s.Zones.RemoveAt(2);
            s.Zones[0].ControllerId = 2;
            s.Zones[1].AttachedToUid = null;
            s.Stack.Add(new StackEntrySnap { EffectId = "JC113_A_EnterEachPlayerSacrificesAttachment", ControllerId = 2 });
            Assert.AreEqual(0.0, Value());
            s.Stack.Clear();
            s.Zones.Add(Attachment("own", 1));
            Assert.AreEqual(0.0, Value(), "双方等值牺牲不能只算对方损失");
        }

        public void TestStackGainReservesEachDistrictMarkOnce()
        {
            var s = Snap();
            s.AreaMarks.Add(new AreaMarkSnap { AreaUid = "a", P2 = 1 });
            double Value() => new BotTactics(s, 1).Wildfire(0);
            Assert.IsTrue(Value() > 0);
            var time = new StackEntrySnap { ControllerId = 1, EffectId = "JC044_B_RemoveTimeMarkerToCurb" };
            s.Stack.Add(time);
            Assert.AreEqual(0.0, Value());
            s.AreaMarks.Add(new AreaMarkSnap { AreaUid = "b", P2 = 1 });
            Assert.IsTrue(Value() > 0);
            s.AreaMarks.RemoveAt(1);
            time.ControllerId = 2;
            Assert.IsTrue(Value() > 0, "对方遏制己方，不消耗对方的标志");
            s.Stack.Clear();
            var accident = new StackEntrySnap { ControllerId = 1, SourceTemplateUid = "JZ074_yiwaishigu" };
            s.Stack.Add(accident);
            Assert.IsTrue(Value() > 0, "来源卡名无法证明是该法术本身");
            accident.IsCard = true;
            Assert.AreEqual(0.0, Value(), "意外事故的遏制已覆盖唯一标志");
            accident.Resolving = true;
            Assert.IsTrue(Value() > 0, "结算中的层不重复扣减快照中的标志");
        }

        public void TestStackGainPreservesShieldBreakersAndNonlethalHits()
        {
            var s = Snap();
            FieldCardOf(s, "victim", 2, 3);
            var top = BoardChange(ActionVerb.DealDamage, "victim");
            top.ControllerId = 1;
            s.Stack.Add(top);
            var hit = new EffectData { Actions = { new EffectAction { Verb = ActionVerb.DealDamage, Args = { "2" } } } };
            var tap = new EffectData { Actions = { new EffectAction { Verb = ActionVerb.Tap } } };
            bool Covered(EffectData effect) => new BotTactics(s, 1).RedundantTarget("victim", effect);
            top.FixedTargetDamage = 2;
            Assert.IsFalse(Covered(hit));
            top.FixedTargetDamage = 3;
            Assert.IsTrue(Covered(hit));
            s.Zones[0].Counters[GameMarkers.Shield] = 1;
            Assert.IsFalse(Covered(hit));
            s.Zones[0].Counters.Clear();
            top.BoardChange = new StackBoardChangeSnap(ActionVerb.Tap, "victim", null, false, false);
            top.FixedTargetDamage = null;
            Assert.IsTrue(Covered(tap));
            Assert.IsFalse(Covered(hit));
            top.BoardForecastOpaque = true;
            Assert.IsFalse(Covered(tap));
            top.BoardForecastOpaque = false;
            s.Stack.Add(BoardChange(ActionVerb.TerminateSelectedStackEntry, null, 0));
            Assert.IsFalse(Covered(tap));
        }

        public void TestRemovalSkipsOnlySamePendingVictim()
        {
            var s = Snap();
            FieldCardOf(s, "first", 2);
            FieldCardOf(s, "other", 2);
            var gate = BotTactics.CastEffect(JzWmFixture.Load("JC", "JC006_nizhuanyijiezhimen"));
            var e = BoardChange(ActionVerb.Bounce, "first");
            e.ControllerId = 1;
            s.Stack.Add(e);
            bool Skip(string uid) => new BotTactics(s, 1).RedundantRemoval(uid, gate);
            Assert.IsTrue(Skip("first"));
            Assert.IsTrue(!Skip("other"));
            s.Stack.Add(BoardChange(ActionVerb.TerminateSelectedStackEntry, null, 0));
            Assert.IsTrue(!Skip("first"));
            s.Stack.Clear();
            s.Stack.Add(e);
            e.ControllerId = 2;
            Assert.IsTrue(!Skip("first"));
            e.ControllerId = 1;
            e.BoardChange = e.BoardChange with { AlreadyInvalid = true };
            Assert.IsTrue(!Skip("first"));
            e.BoardChange = null;
            e.IsCard = true;
            e.SourceTemplateUid = "BQ073_anning";
            Assert.IsTrue(Skip("first"));
            e.SourceTemplateUid = "XG003_aliadeniedemozhou";
            Assert.IsTrue(Skip("first"));
            e.FaceDown = true;
            Assert.IsTrue(!Skip("first"));
        }

        public void TestGateWaitsForPreCombatUnlessSafeRefillNeeded()
        {
            var s = Snap();
            s.View.ViewerPlayerId = 1;
            var gate = HandCard(s, "gate");
            gate.TemplateUid = "JC006_nizhuanyijiezhimen";
            FieldCardOf(s, "enemy", 2);
            FieldCardOf(s, "friend", 1);
            bool Delay(string uid = "enemy") => new BotTactics(s, 1).DelayGate(gate, uid);
            Assert.IsTrue(Delay());
            Assert.IsTrue(!Delay("friend"));
            s.CurrentPhase = (int)TurnManager.TurnPhase.ActionSecond;
            s.Stack.Add(new StackEntrySnap { ControllerId = 2, IsCard = true, SourceUid = "prayer" });
            Assert.IsTrue(Delay());
            s.Stack.Clear();
            FieldCardOf(s, "silver", 1);
            s.Zones.Last().TemplateUid = "XG001_yinyaotanqiuzhe";
            Assert.IsTrue(Delay());
            for (int i = 0; i < 15; i++)
                s.Zones.Add(new ZoneCardRef { Uid = "d" + i, ZoneOwnerId = 1, Zone = CardZone.Deck });
            Assert.IsTrue(!Delay());
            s.Players[0].DrawEffectsBlocked = true;
            Assert.IsTrue(Delay());
            s.Players[0].DrawEffectsBlocked = false;
            for (int i = 0; i < 4; i++) HandCard(s, "held" + i);
            Assert.IsTrue(Delay());
            s.CurrentPhase = (int)TurnManager.TurnPhase.PreCombat;
            Assert.IsTrue(!Delay());
            s.CurrentPhase = (int)TurnManager.TurnPhase.CombatInvestigation;
            Assert.IsTrue(!Delay());
        }

        public void TestAngelBounceUsesPublicReplayCostAndSafeDraw()
        {
            var s = Snap();
            FieldCardOf(s, "angel", 2);
            var body = s.Zones.Last();
            body.TemplateUid = "JC081_yaluoer";
            body.CurrentInvestigation = 1;
            var gate = JzWmFixture.Load("JC", "JC006_nizhuanyijiezhimen");
            HandCard(s, "gate").TemplateUid = gate.UID;
            Assert.AreEqual(6, new BotTactics(s, 1).ReplayFloor(body));
            for (int i = 0; i < 6; i++) HandCard(s, "hidden" + i, 2).IsHidden = true;
            Assert.AreEqual(0, new BotTactics(s, 1).ReplayFloor(body));
            int Value() => new BotTactics(s, 1).BounceValue("angel", "gate", BotTactics.CastEffect(gate), true, false);
            Assert.IsTrue(Value() < -100);
            s.Stack.Add(new StackEntrySnap { ControllerId = 2, IsCard = true,
                SourceTemplateUid = "XQ032_mianbikuxiu", SourceUid = "prayer" });
            Assert.IsTrue(Value() < -100);
            s.Stack.Clear();
            s.CurrentPhase = (int)TurnManager.TurnPhase.PreCombat;
            Assert.IsTrue(Value() < 0);
            FieldCardOf(s, "silver", 1);
            s.Zones.Last().TemplateUid = "XG001_yinyaotanqiuzhe";
            Assert.AreEqual(0, Value());
            s.View.ViewerPlayerId = 1;
            Assert.IsTrue(Value() < 0);
        }

        public void TestLastDispelBeforeMeditationPayment()
        {
            var s = Snap();
            s.Zones.Add(new ZoneCardRef { Uid = "rival", ZoneOwnerId = 2, Zone = CardZone.CouncilZone,
                TemplateUid = "MSLC04_shenggonghui" });
            var dispel = HandCard(s, "break");
            dispel.TemplateUid = "JC005_liejieshu";
            var prayer = new ZoneCardRef { Uid = "pray", ControllerId = 2, Zone = CardZone.AttachedZone,
                TemplateUid = "XQ032_mianbikuxiu", Counters = new() { ["冥想标志"] = 3 } };
            s.Zones.Add(prayer);
            var plan = new BotTactics(s, 1);
            Assert.IsTrue(plan.LastDispel(dispel));
            Assert.IsTrue(plan.DispelValue(dispel, prayer) > 200);
            prayer.Counters["冥想标志"] = 4;
            Assert.IsTrue(plan.DispelValue(dispel, prayer) < 0);
            Assert.IsTrue(plan.DispelValue(dispel, s.Zones[0]) < 0);
            HandCard(s, "copy").TemplateUid = dispel.TemplateUid;
            Assert.IsTrue(!new BotTactics(s, 1).LastDispel(dispel));
        }

        public void TestKeepLastEraseOnlyForAffordableSubstitute()
        {
            var s = Snap(phase: TurnManager.TurnPhase.ActionSecond);
            var angel = JzWmFixture.Load("JC", "JC081_yaluoer");
            HandCard(s, "erase").TemplateUid = "XQ004_mochuxianshi";
            HandCard(s, "peace").TemplateUid = JzWmFixture.Load("BQ", "BQ073_anning").UID;
            s.Zones.Add(new ZoneCardRef { Uid = "white", ZoneOwnerId = 1, Zone = CardZone.AssetZone,
                TemplateUid = "JC078_guangnengdun" });
            var plan = new BotTactics(s, 1);
            Assert.IsTrue(plan.CanSaveErase(angel, _ => 2));
            Assert.IsTrue(!plan.CanSaveErase(angel, _ => 6));
            Assert.IsTrue(!plan.CanSaveErase(JzWmFixture.Load("LC", "LC011_huangyezhanglao"), _ => 2));
        }

        public void TestFullHandSeeksLiveAnswerOnce()
        {
            var s = Snap();
            FieldCardOf(s, "silver", 1);
            s.Zones.Last().TemplateUid = "XG001_yinyaotanqiuzhe";
            s.Zones.Last().ZoneDetailId = "area2";
            FieldCardOf(s, "eye", 2);
            s.Zones.Last().CurrentInvestigation = 1;
            for (int i = 0; i < 7; i++) HandCard(s, "filler" + i);
            var anchor = JzWmFixture.Load("BQ", "BQ009_jingshenmaodian");
            var src = HandCard(s, "anchor");
            src.TemplateUid = anchor.UID;
            s.View.ViewerPlayerId = 1;
            for (int i = 0; i < 15; i++)
                s.Zones.Add(new ZoneCardRef { Uid = "deck" + i, ZoneOwnerId = 1, Zone = CardZone.Deck });
            Assert.IsTrue(new BotTactics(s, 1, "yellow-white-spells").HoldSpell(src, anchor, true));
            bool Hold() => new BotTactics(s, 1, "yellow-white-spells") { UseAnswerTiming = true }
                .HoldSpell(src, anchor, true);
            Assert.IsTrue(!Hold());
            var peace = JzWmFixture.Load("BQ", "BQ073_anning");
            s.Zones.Find(c => c.Uid == "filler0").TemplateUid = peace.UID;
            s.Zones.Find(c => c.Uid == "eye").CurrentStrength = 1;
            s.Zones.Add(new ZoneCardRef { Uid = "white", ZoneOwnerId = 1, Zone = CardZone.AssetZone,
                TemplateUid = "JC078_guangnengdun" });
            s.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = "filler0", TargetUids = { "eye" } });
            Assert.IsTrue(Hold());
            s.View.PlayTargets[0].NormalPlayBlocked = true;
            Assert.IsTrue(!Hold());
            s.PublicHistory = new() { new PublicHistoryEvent { Kind = PublicHistoryKind.Play, Turn = 1,
                Seat = 1, PublicTemplateUid = anchor.UID } };
            Assert.IsTrue(Hold());
        }

        public void TestSpellNoExtraCycleOrUnsafeQuickResponse()
        {
            var snap = Snap();
            snap.View.ViewerPlayerId = 1;
            FieldCardOf(snap, "silver", 1);
            snap.Zones.Last().TemplateUid = "XG001_yinyaotanqiuzhe";
            var anchor = JzWmFixture.Load("BQ", "BQ009_jingshenmaodian");
            var src = HandCard(snap, "anchor");
            src.TemplateUid = anchor.UID;
            for (int i = 0; i < 10; i++)
            {
                HandCard(snap, "filler" + i);
                snap.Zones.Add(new ZoneCardRef { Uid = "deck" + i, ZoneOwnerId = 1, Zone = CardZone.Deck });
            }
            BotTactics Plan() => new BotTactics(snap, 1, "yellow-white-spells");
            Assert.IsTrue(Plan().HoldSpell(src, anchor, true));
            var gate = JzWmFixture.Load("JC", "JC006_nizhuanyijiezhimen");
            var quick = HandCard(snap, "gate");
            quick.TemplateUid = gate.UID;
            Assert.IsTrue(!Plan().HoldSpell(quick, gate, false));
            snap.Stack.Add(new StackEntrySnap { ControllerId = 2, SourceUid = "incoming" });
            snap.Zones.RemoveAll(c => c.Zone == CardZone.Deck && c.Uid is not ("deck1" or "deck2" or "deck3"));
            Assert.IsTrue(Plan().HoldSpell(quick, gate, false));
        }

        public void TestSpellWheelPaysSilverTriggersBeforeShuffling()
        {
            var snap = Snap();
            snap.View.ViewerPlayerId = 1;
            var wheel = JzWmFixture.Load("XQ", "XQ002_lunhuimiyi");
            var source = HandCard(snap, "wheel");
            source.TemplateUid = wheel.UID;
            for (int i = 0; i < 3; i++)
            {
                FieldCardOf(snap, "silver" + i, 1);
                snap.Zones.Last().TemplateUid = "XG001_yinyaotanqiuzhe";
                snap.Zones.Add(new ZoneCardRef { Uid = "g" + i, ZoneOwnerId = 1, Zone = CardZone.Graveyard });
            }
            BotTactics Plan() => new BotTactics(snap, 1, "yellow-white-spells");
            for (int i = 0; i < 3; i++)
            {
                Assert.AreEqual(0, Plan().WheelDecision(3).Seat);
                Assert.IsTrue(Plan().HoldSpell(source, wheel, true));
                snap.Zones.Add(new ZoneCardRef { Uid = "d" + i, ZoneOwnerId = 1, Zone = CardZone.Deck });
            }
            Assert.AreEqual(1, Plan().WheelDecision(3).Seat);
            Assert.IsTrue(!Plan().HoldSpell(source, wheel, true));
        }

        public void TestSpellCloseWithHiddenPowerAndStopCycling()
        {
            var snap = Snap();
            snap.TurnCount = 9;
            FieldCardOf(snap, "silver", 1);
            snap.Zones.Last().TemplateUid = "XG001_yinyaotanqiuzhe";
            var draw = JzWmFixture.Load("BQ", "BQ010_duxinshu");
            var source = HandCard(snap, "mind");
            source.TemplateUid = draw.UID;
            for (int i = 0; i < 7; i++)
                snap.Zones.Add(new ZoneCardRef { Uid = "d" + i, ZoneOwnerId = 1, Zone = CardZone.Deck });
            var plan = new BotTactics(snap, 1, "yellow-white-spells");
            Assert.IsTrue(plan.HoldSpell(source, draw, true));
            Assert.IsTrue(plan.QuietPower("area2") > plan.QuietPower("area1"));
            for (int i = 0; i < 6; i++)
                snap.Zones.Add(new ZoneCardRef { Uid = "a" + i, ZoneOwnerId = 2, Zone = CardZone.AssetZone });
            Assert.IsTrue(!new BotTactics(snap, 1, "yellow-white-spells").HoldSpell(source, draw, true));
        }

        public void TestCurseMustCloseProfessorAndBishopIncludingRemainingBuild()
        {
            var s = Snap();
            s.Zones.Add(new ZoneCardRef { ZoneOwnerId = 2, Zone = CardZone.CouncilZone, TemplateUid = "MSLC04_shenggonghui" });
            HandCard(s, "hidden1", 2).IsHidden = true;
            HandCard(s, "hidden2", 2).IsHidden = true;
            var white = JzWmFixture.Load("JC", "JC078_guangnengdun");
            for (int i = 0; i < 6; i++)
                s.Zones.Add(new ZoneCardRef { Uid = "white" + i, ZoneOwnerId = 2, ControllerId = 2,
                    Zone = CardZone.AssetZone, TemplateUid = white.UID });
            var target = s.Zones.Last();
            var foe = s.Players[1];
            foe.AvailableMana = 6;
            bool Closes(BotOpponentInfo info) => new BotTactics(s, 1, "yellow-white-spells", info).CurseClosesMajorWindow(target);
            var professor = new BotOpponentInfo { InspectedHand = new HashSet<string> { "JC080" } };
            Assert.IsFalse(Closes(professor));
            foe.EstablishAssetCount = 0;
            Assert.IsTrue(Closes(professor));
            Assert.IsFalse(Closes(null));
            target.IsTapped = true;
            Assert.IsFalse(Closes(professor));
            target.IsTapped = false;
            foe.AvailableMana = 5;
            Assert.IsTrue(Closes(null));
        }

        public void TestEraseAssetAlternativeMustMaintainYellow()
        {
            var s = Snap();
            s.Zones.Add(new ZoneCardRef { ZoneOwnerId = 2, Zone = CardZone.CouncilZone,
                TemplateUid = "MSJC004_mingzhongjiaopai" });
            var erase = HandCard(s, "erase");
            erase.TemplateUid = JzWmFixture.Load("XQ", "XQ004_mochuxianshi").UID;
            var other = HandCard(s, "other");
            bool Keep() => new BotTactics(s, 1, "yellow-white-spells").KeepEraseAsset(erase, _ => true);
            other.TemplateUid = JzWmFixture.Load("JC", "JC078_guangnengdun").UID;
            Assert.IsFalse(Keep());
            other.TemplateUid = JzWmFixture.Load("JC", "JC006_nizhuanyijiezhimen").UID;
            Assert.IsTrue(Keep());
            HandCard(s, "spare").TemplateUid = erase.TemplateUid;
            Assert.IsFalse(Keep());
        }

        public void TestInspectedThreatPreservesLastEraseOnlyWithAffordableAnswer()
        {
            var s = Snap();
            var angel = JzWmFixture.Load("JC", "JC081_yaluoer");
            var peace = JzWmFixture.Load("BQ", "BQ073_anning");
            var erase = JzWmFixture.Load("XQ", "XQ004_mochuxianshi");
            HandCard(s, "erase").TemplateUid = erase.UID;
            HandCard(s, "peace").TemplateUid = peace.UID;
            for (int i = 0; i < 3; i++)
                s.Zones.Add(new ZoneCardRef { Uid = "asset" + i, ZoneOwnerId = 1, Zone = CardZone.AssetZone, TemplateUid = peace.UID });
            s.Stack.Add(new StackEntrySnap { IsCard = true, OwnerId = 2, SourceUid = "angel", SourceTemplateUid = angel.UID });
            var known = new BotOpponentInfo { RecentThreats = new HashSet<string> { "JC080" } };
            bool Save(int price, BotOpponentInfo info) => new BotTactics(s, 1, "yellow-white-spells", info)
                .SaveLastErase("angel", "erase", true, _ => price);
            Assert.IsFalse(Save(2, null));
            Assert.IsFalse(Save(6, known));
            Assert.IsTrue(Save(2, known));
            HandCard(s, "second").TemplateUid = erase.UID;
            Assert.IsFalse(Save(2, known));
        }

        public void TestSpellThreatMemoryDoesNotGrantPermanentHandAccess()
        {
            var snap = Snap();
            snap.View.ViewerPlayerId = 1;
            snap.PublicHistoryMatchId = "match";
            var memory = new BotHandInspection();
            var inspect = Req(ChoiceRequest.Kind.InspectCards);
            inspect.PlayerId = 1;
            HandCard(snap, "unknown", 2).IsHidden = true;
            inspect.OptionCardRefs.Add(new ZoneCardRef { ZoneOwnerId = 2, Zone = CardZone.Hand,
                TemplateUid = "JC080_professor" });
            memory.Observe(snap, 1, inspect);
            snap.TurnCount++;
            Assert.IsTrue(memory.Current(snap, 1) == null);
            Assert.IsTrue(memory.Recent(snap, 1)?.Contains("JC080") == true);
            inspect.OptionCardRefs[0].TemplateUid = "JC094_bell";
            memory.Observe(snap, 1, inspect);
            Assert.IsFalse(memory.Recent(snap, 1).Contains("JC080"));
            snap.PublicHistory.Add(new PublicHistoryEvent { Seq = 1, Seat = 2,
                Kind = PublicHistoryKind.Play, PublicTemplateUid = "JC094_bell" });
            Assert.IsTrue(memory.Recent(snap, 1) == null);
            memory.Observe(snap, 1, inspect);
            snap.TurnCount += 3;
            Assert.IsTrue(memory.Recent(snap, 1) == null);
            memory.Observe(snap, 1, inspect);
            snap.PublicHistoryMatchId = "other";
            Assert.IsTrue(memory.Recent(snap, 1) == null);
        }

        public void TestSpellThreatRequiresPublicManaEvenWhenInspected()
        {
            var s = Snap();
            s.Zones.Add(new ZoneCardRef { ZoneOwnerId = 2, Zone = CardZone.CouncilZone,
                TemplateUid = "MSLC04_shenggonghui" });
            HandCard(s, "unknown", 2).IsHidden = true;
            var white = JzWmFixture.Load("JC", "JC078_guangnengdun");
            for (int i = 0; i < 3; i++)
                s.Zones.Add(new ZoneCardRef { Uid = "a" + i, ZoneOwnerId = 2, Zone = CardZone.AssetZone, TemplateUid = white.UID });
            bool Seen(string code) => new BotTactics(s, 1, "yellow-white-spells",
                new BotOpponentInfo { RecentThreats = new HashSet<string> { code } }).MajorThreatWindow(true);
            Assert.IsTrue(Seen("XQ031"));
            Assert.IsFalse(Seen("JC080"));
            s.Players[1].AvailableMana = 6;
            Assert.IsTrue(Seen("JC080"));
            Assert.IsFalse(Seen("JC094"));
            Assert.IsTrue(BotCurvePlanner.Options("spell-major-memory").HasFlag(BotPlanOptions.MajorMemory));
        }

        public void TestSpellReserveCounterUsesPublicLoyaltyAndUnspentMana()
        {
            var snap = Snap();
            var council = new ZoneCardRef { Uid = "rival", ZoneOwnerId = 2, Zone = CardZone.CouncilZone,
                TemplateUid = "MSLC04_shenggonghui" };
            snap.Zones.Add(council);
            HandCard(snap, "unknown", 2).IsHidden = true;
            var answer = JzWmFixture.Load("XQ", "XQ004_mochuxianshi");
            HandCard(snap, "erase").TemplateUid = answer.UID;
            snap.Zones.Add(new ZoneCardRef { Uid = "yellow", ZoneOwnerId = 1, Zone = CardZone.AssetZone, TemplateUid = answer.UID });
            var white = JzWmFixture.Load("JC", "JC078_guangnengdun");
            var red = JzWmFixture.Load("JC", "JC052_zhongyandeshikoudi");
            for (int i = 0; i < 4; i++)
                snap.Zones.Add(new ZoneCardRef { Uid = "a" + i, ZoneOwnerId = 2, Zone = CardZone.AssetZone, TemplateUid = white.UID });
            int Reserve() => new BotTactics(snap, 1, "yellow-white-spells").MajorReserve(null).Cost;
            Assert.AreEqual(4, Reserve());
            snap.Players[1].AvailableMana = 4;
            Assert.AreEqual(0, Reserve());
            HandCard(snap, "unknown2", 2).IsHidden = true;
            Assert.AreEqual(4, Reserve());
            council.TemplateUid = "MSJC004_mingzhongjiaopai";
            snap.Players[1].AvailableMana = 6;
            Assert.AreEqual(0, Reserve());
            foreach (var card in snap.Zones.Where(c => c.Zone == CardZone.AssetZone && c.ZoneOwnerId == 2))
                card.TemplateUid = red.UID;
            Assert.AreEqual(4, Reserve());
        }

        public void TestSpellPeaceOrShieldRequiresOnlyOneProtectionPayment()
        {
            var snap = Snap();
            FieldCardOf(snap, "silver", 1);
            snap.Zones.Last().TemplateUid = "XG001_yinyaotanqiuzhe";
            FieldCardOf(snap, "blade", 2);
            snap.Zones.Last().CurrentStrength = 2;
            var shield = JzWmFixture.Load("JC", "JC078_guangnengdun");
            snap.Zones.Add(new ZoneCardRef { Uid = "white", Zone = CardZone.AssetZone, ZoneOwnerId = 1, TemplateUid = shield.UID });
            HandCard(snap, "shield").TemplateUid = shield.UID;
            HandCard(snap, "peace").TemplateUid = JzWmFixture.Load("BQ", "BQ073_anning").UID;
            snap.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = "peace", TargetUids = { "blade" } });
            var plan = new BotTactics(snap, 1, "yellow-white-spells");
            Assert.AreEqual("shield", plan.SilverProtection(null).Shield);
            Assert.AreEqual("peace", plan.SilverProtection(uid => uid == "peace" ? 0 : 1).Shield);
            Assert.AreEqual(1, plan.SilverProtection(null).Cost);
        }

        public void TestSpellInvestigationBeforeSurplusAssetDenial()
        {
            var snap = Snap();
            FieldCardOf(snap, "eye", 2);
            var eye = snap.Zones.Last();
            eye.CurrentInvestigation = 1;
            var asset = new ZoneCardRef { Uid = "a", ControllerId = 2, ZoneOwnerId = 2, Zone = CardZone.AssetZone };
            snap.Zones.Add(asset);
            var plan = new BotTactics(snap, 1, "yellow-white-spells");
            Assert.IsTrue(plan.SpellControlTarget(eye) > plan.SpellControlTarget(asset));
            eye.IsTapped = true;
            Assert.IsTrue(plan.SpellControlTarget(eye) < plan.SpellControlTarget(asset));
            eye.IsCovert = true;
            Assert.AreEqual(0, plan.SpellControlTarget(eye));
        }

        public void TestSpellProtectionUsesVisibleBladesAndOpenMana()
        {
            var snap = Snap();
            FieldCardOf(snap, "silver", 1);
            snap.Zones.Last().TemplateUid = JzWmFixture.Load("XG", "XG001_yinyaotanqiuzhe").UID;
            FieldCardOf(snap, "blade", 2);
            var blade = snap.Zones.Last();
            blade.CurrentStrength = 2;
            HandCard(snap, "shield").TemplateUid = JzWmFixture.Load("JC", "JC078_guangnengdun").UID;
            HandCard(snap, "blink").TemplateUid = JzWmFixture.Load("JZ", "JZ005_shanshuo").UID;
            foreach (string code in new[] { "JC078_guangnengdun", "JZ005_shanshuo" })
                snap.Zones.Add(new ZoneCardRef { Zone = CardZone.AssetZone, ZoneOwnerId = 1, Uid = code, TemplateUid = code });
            int Budget() => new BotTactics(snap, 1, "yellow-white-spells").SilverProtection(null).Cost;
            Assert.AreEqual(1, Budget());
            blade.IsCovert = true;
            blade.IsHidden = true;
            Assert.AreEqual(2, Budget());
            snap.Players[1].AvailableMana = 1;
            Assert.AreEqual(0, Budget());
            blade.IsCovert = false;
            blade.CurrentStrength = 0;
            HandCard(snap, "unknown", 2).IsHidden = true;
            snap.Zones.Add(new ZoneCardRef { Zone = CardZone.AssetZone, ZoneOwnerId = 2, Uid = "black",
                TemplateUid = JzWmFixture.Load("JC", "JC091_mousha").UID });
            snap.Players[1].AvailableMana = 3;
            Assert.AreEqual(2, Budget());
            snap.Players[1].AvailableMana = 2;
            Assert.AreEqual(0, Budget());
        }

        private static GameSnapshot CurseTrialPosition()
        {
            var s = Snap();
            for (int i = 0; i < 2; i++)
                s.Zones.Add(new ZoneCardRef { Uid = "asset" + i, ZoneOwnerId = 1, ControllerId = 1,
                    Zone = CardZone.AssetZone, TemplateUid = "BQ009_jingshenmaodian" });
            s.Zones.Add(new ZoneCardRef { Uid = "target", ZoneOwnerId = 2, ControllerId = 2,
                Zone = CardZone.AssetZone, TemplateUid = "XQ028_mingxiangzhe" });
            HandCard(s, "curse").TemplateUid = "XG003_aliadeniedemozhou";
            HandCard(s, "yellow").TemplateUid = "BQ009_jingshenmaodian";
            return s;
        }

        public void TestSpellYellowTrialOnlyUnlocksThirdYellow()
        {
            var s = CurseTrialPosition();
            var candidate = s.Zones.Last();
            var curse = s.Zones.Single(c => c.Uid == "curse");
            var target = s.Zones.Single(c => c.Uid == "target");
            int Bonus(ZoneCardRef c) => new BotTactics(s, 1, "yellow-white-spells").ThirdYellowBonus(c, 2, 0);
            Assert.IsTrue(Bonus(candidate) > 0);
            Assert.AreEqual(0, Bonus(curse));
            Assert.AreEqual(0, new BotTactics(s, 1, "white-anglican").ThirdYellowBonus(candidate, 2, 0));
            target.IsHidden = true;
            Assert.AreEqual(0, Bonus(candidate));
            target.IsHidden = false;
            foreach (var id in new[] { "XQ002_lunhuimiyi", "XG001_yinyaotanqiuzhe", "XG006_cioushicanpianyiwu" })
            {
                var protectedCard = HandCard(s, id);
                protectedCard.TemplateUid = id;
                Assert.AreEqual(0, Bonus(protectedCard));
            }
            curse.Zone = CardZone.SealedZone;
            curse.OwnerId = 1;
            curse.SealedByUid = "store";
            Assert.AreEqual(0, Bonus(candidate));
            s.Zones.Add(new ZoneCardRef { Uid = "store", Zone = CardZone.AttachedZone, ControllerId = 1,
                TemplateUid = "WM055_walundingdechucunka" });
            Assert.IsTrue(Bonus(candidate) > 0);
            s.Zones.Add(new ZoneCardRef { Uid = "third", ZoneOwnerId = 1, ControllerId = 1,
                Zone = CardZone.AssetZone, TemplateUid = candidate.TemplateUid });
            Assert.AreEqual(0, Bonus(candidate));
        }

        public void TestSpellCurseCleanupKeepsManaSourceAndWheelOnlyInTrial()
        {
            var s = CurseTrialPosition();
            HandCard(s, "wheel").TemplateUid = "XQ002_lunhuimiyi";
            HandCard(s, "extra").TemplateUid = "XQ028_mingxiangzhe";
            var req = Req(ChoiceRequest.Kind.SelectHandCards);
            req.HandCardsPurpose = ChoiceRequest.HandCardsPurposes.HandLimitDiscard;
            req.NumberMin = req.NumberMax = 1;
            foreach (var id in new[] { "curse", "yellow", "wheel", "extra" }) req.OptionUids.Add(id);
            string Discard(string version) => BotBrain.DecideChoice(req, s, 1, _ => 1, null, null, null,
                BotDifficulty.Medium, "yellow-white-spells", null, paymentOptions: BotCurvePlanner.Options(version)).SelectedUid;
            Assert.AreEqual("curse", Discard("baseline"));
            Assert.AreEqual("curse", Discard("spell-yellow"));
            Assert.AreEqual("extra", Discard("spell-keep-curse"));
            Assert.AreEqual("extra", Discard("spell-curse-pair"));
            req.HandCardsPurpose = 0;
            Assert.AreEqual(Discard("baseline"), Discard("spell-curse-pair"));
        }

        public void TestSpellCurseCleanupNeedsAnEligibleYellowSource()
        {
            var s = CurseTrialPosition();
            var source = s.Zones.Single(c => c.Uid == "yellow");
            HandCard(s, "extra").TemplateUid = "XQ028_mingxiangzhe";
            string Discard() => new BotTactics(s, 1, "yellow-white-spells")
                .KeepPlayableCurses(new[] { "curse", "yellow", "extra" }, 1).First();
            source.TemplateUid = "WM008_niuqumingyun";
            Assert.AreEqual("curse", Discard());
            source.TemplateUid = "BQ010_duxinshu";
            Assert.AreEqual("extra", Discard());
            var council = new ZoneCardRef { Uid = "society", ZoneOwnerId = 1, Zone = CardZone.CouncilZone };
            council.Counters[CouncilMarks.Exposed] = 1;
            s.Zones.Add(council);
            Assert.AreEqual("curse", Discard());
        }

        public void TestSpellCurseCleanupLimitsCopiesByNextTurnMana()
        {
            var s = CurseTrialPosition();
            HandCard(s, "second").TemplateUid = "XG003_aliadeniedemozhou";
            HandCard(s, "spare").TemplateUid = "XQ028_mingxiangzhe";
            string Discard() => new BotTactics(s, 1, "yellow-white-spells")
                .KeepPlayableCurses(new[] { "curse", "second", "yellow", "spare" }, 1).First();
            Assert.AreEqual("curse", Discard());
            for (int i = 0; i < 2; i++)
                s.Zones.Add(new ZoneCardRef { Uid = "mind" + i, ControllerId = 1, Zone = CardZone.AttachedZone,
                    TemplateUid = "XG006_cioushicanpianyiwu", RememberedMagicDomain = MagicDomain.Mind });
            Assert.AreEqual("spare", Discard());
            s.Zones.Add(new ZoneCardRef { Uid = "silver", Zone = CardZone.AreaZone, ControllerId = 1,
                TemplateUid = "XG001_yinyaotanqiuzhe" });
            s.View.ViewerPlayerId = 1;
            Assert.AreEqual("curse", Discard());
        }

        public void TestSpellHandLimitKeepsOneWheel()
        {
            var snap = Snap();
            var request = Req(ChoiceRequest.Kind.SelectHandCards);
            request.HandCardsPurpose = ChoiceRequest.HandCardsPurposes.HandLimitDiscard;
            request.NumberMin = request.NumberMax = 2;
            foreach (var uid in new[] { "w1", "w2", "body" })
            {
                request.OptionUids.Add(uid);
                HandCard(snap, uid).TemplateUid = uid == "body" ? "LC011_huangyezhanglao" : "XQ002_lunhuimiyi";
            }
            var choice = BotBrain.DecideChoice(request, snap, 1, null, null, null, null,
                BotDifficulty.Medium, "yellow-white-spells", null);
            Assert.AreEqual(2, choice.SelectedUids.Count);
            Assert.IsTrue(choice.SelectedUids.Contains("body"));
        }

        public void TestSpellThirdRelicKeepsMindAgainstGraveyardThreat()
        {
            var s = SilverWindow();
            for (int i = 0; i < 5; i++) HandCard(s, "enemyDeck" + i, 2).Zone = CardZone.Deck;
            for (int i = 0; i < 2; i++)
            {
                var grave = HandCard(s, "zombie" + i, 2);
                grave.Zone = CardZone.Graveyard;
                grave.TemplateUid = "JC085_fushengxingshi";
                s.Zones.Add(new ZoneCardRef { Uid = "relic" + i, TemplateUid = "XG006_cioushicanpianyiwu",
                    Zone = CardZone.AttachedZone, ControllerId = 1, ZoneOwnerId = 1,
                    RememberedMagicDomain = MagicDomain.Mind });
            }
            var req = Req(ChoiceRequest.Kind.ForceChoice);
            req.SourceEffectId = "XG006_3_ChooseDomain";
            req.OptionUids.AddRange(new[] { nameof(MagicDomain.Star), nameof(MagicDomain.Mind) });
            foreach (var difficulty in new[] { BotDifficulty.Normal, BotDifficulty.Medium, BotDifficulty.Hard })
                Assert.AreEqual(nameof(MagicDomain.Mind), BotBrain.DecideChoice(req, s, 1,
                    null, null, null, null, difficulty, "yellow-white-spells", null).SelectedUid);
        }

        private static GameSnapshot SpellCyclePosition()
        {
            var s = CurseTrialPosition();
            s.Players[0].HandLimit = 7;
            s.Zones.Add(new ZoneCardRef { Uid = "asset2", ZoneOwnerId = 1, ControllerId = 1,
                Zone = CardZone.AssetZone, TemplateUid = "BQ009_jingshenmaodian" });
            for (int i = 0; i < 3; i++)
                s.Zones.Add(new ZoneCardRef { Uid = "mind" + i, Zone = CardZone.AttachedZone,
                    ControllerId = 1, OwnerId = 1, TemplateUid = "XG006_cioushicanpianyiwu",
                    RememberedMagicDomain = MagicDomain.Mind });
            for (int i = 0; i < 13; i++)
                s.Zones.Add(new ZoneCardRef { Uid = "deck" + i, Zone = CardZone.Deck, ZoneOwnerId = 1, IsHidden = true });
            HandCard(s, "peace").TemplateUid = "BQ073_anning";
            return s;
        }

        private static BotTactics SpellCyclePlan(GameSnapshot s) => new BotTactics(s, 1, "yellow-white-spells")
        {
            SubmittedSpells = new Dictionary<string, int> { ["XG003"] = 3, ["BQ073"] = 3, ["XQ002"] = 2 }
        };

        public void TestSpellSupplySeparatesVisibleZonesWithoutReadingDeck()
        {
            var s = SpellCyclePosition();
            s.Zones.Add(new ZoneCardRef { Uid = "storage", TemplateUid = "WM055_walundingdechucunka",
                ControllerId = 1, Zone = CardZone.AttachedZone });
            var sealedCard = new ZoneCardRef { Uid = "seal", TemplateUid = "XG003_aliadeniedemozhou",
                OwnerId = 1, Zone = CardZone.SealedZone, SealedByUid = "storage" };
            s.Zones.Add(sealedCard);
            var plan = SpellCyclePlan(s);
            var expected = new BotTactics.Supply(1, 1, 0, 1);
            Assert.AreEqual(expected, plan.SpellSupply("XG003"));
            var hidden = s.Zones.First(c => c.Zone == CardZone.Deck);
            hidden.TemplateUid = sealedCard.TemplateUid;
            hidden.OwnerId = 1;
            var enemy = HandCard(s, "enemy", 2);
            enemy.TemplateUid = sealedCard.TemplateUid;
            enemy.IsHidden = true;
            Assert.AreEqual(expected, SpellCyclePlan(s).SpellSupply("XG003"));
            sealedCard.Zone = CardZone.Graveyard;
            sealedCard.ZoneOwnerId = 1;
            Assert.AreEqual(new BotTactics.Supply(1, 0, 1, 1), SpellCyclePlan(s).SpellSupply("XG003"));
            sealedCard.Zone = CardZone.AssetZone;
            Assert.AreEqual(new BotTactics.Supply(1, 0, 0, 1), SpellCyclePlan(s).SpellSupply("XG003"));
        }

        public void TestSpellCycleSharesTargetsWithoutDoubleSpending()
        {
            var s = SpellCyclePosition();
            var both = new ZoneCardRef { Uid = "both", Zone = CardZone.AreaZone, ControllerId = 2,
                TemplateUid = "XQ028_mingxiangzhe", CurrentDefense = 2, CurrentStrength = 1 };
            s.Zones.Add(both);
            var curse = s.Zones.Single(c => c.Uid == "curse");
            var peace = s.Zones.Single(c => c.Uid == "peace");
            var target = s.Zones.Single(c => c.Uid == "target");
            var plan = SpellCyclePlan(s);
            Assert.IsTrue(plan.CycleTarget(peace, both) > 0 && plan.CycleTarget(curse, both) < 0);
            Assert.IsTrue(plan.CycleTarget(curse, target) > 0);
            var onlyBlade = new ZoneCardRef { Uid = "blade", Zone = CardZone.AreaZone, ControllerId = 2,
                TemplateUid = "JC086_qieshiren", CurrentStrength = 2, CurrentDefense = 1 };
            s.Zones.Add(onlyBlade);
            plan = SpellCyclePlan(s);
            Assert.IsTrue(plan.CycleTarget(peace, onlyBlade) > 0 && plan.CycleTarget(curse, target) > 0);
            Assert.AreEqual(0, plan.CycleTarget(curse, both));
            onlyBlade.IsCovert = true;
            Assert.AreEqual(0, SpellCyclePlan(s).CycleTarget(peace, onlyBlade));
            s.Zones.First(c => c.Uid == "mind2").IsTapped = true;
            Assert.AreEqual(0, SpellCyclePlan(s).CycleTarget(curse, target));
        }

        public void TestRelicOpeningAndPlayAreIndependent()
        {
            var s = SpellCyclePosition();
            s.Zones.RemoveAll(c => c.Uid == "mind2");
            var hand = new[] { HandCard(s, "r1"), HandCard(s, "r2"), HandCard(s, "r3") };
            foreach (var c in hand) c.TemplateUid = "XG006_cioushicanpianyiwu";
            BotArchetypePolicy Plan(string version) => new BotArchetypePolicy(s, 1, "yellow-white-spells")
                { RelicTrials = BotCurvePlanner.Options(version) };
            Assert.AreEqual(2, Plan("spell-reserve").Mulligan(hand, null, null).Length);
            Assert.AreEqual(1, Plan("spell-opening").Mulligan(hand, null, null).Length);
            Assert.AreEqual(2, Plan("spell-third").Mulligan(hand, null, null).Length);
            Assert.AreEqual(Plan("spell-opening").PlayBonus(hand[0]), Plan("spell-reserve").PlayBonus(hand[0]));
            Assert.IsTrue(Plan("spell-third").PlayBonus(hand[0]) > Plan("spell-reserve").PlayBonus(hand[0]));
        }

        public void TestRelicSearchUsesOnlyOfferedCardsAndKeepsMissingSilver()
        {
            var s = SpellCyclePosition();
            s.Zones.RemoveAll(c => c.Uid == "mind2");
            var req = Req(ChoiceRequest.Kind.SelectDeckCard);
            req.OptionUids.AddRange(new[] { "storage", "relic", "key" });
            req.OptionCardRefs.Add(new ZoneCardRef { Uid = "relic", TemplateUid = "XG006_cioushicanpianyiwu" });
            req.OptionCardRefs.Add(new ZoneCardRef { Uid = "key", TemplateUid = "XG001_yinyaotanqiuzhe" });
            Assert.AreEqual("key", SpellCyclePlan(s).SearchRelic(req, "key"));
            HandCard(s, "key2").TemplateUid = "XG001_yinyaotanqiuzhe";
            Assert.AreEqual("relic", SpellCyclePlan(s).SearchRelic(req, "storage"));
            req.OptionUids.Remove("relic");
            Assert.AreEqual("storage", SpellCyclePlan(s).SearchRelic(req, "storage"));
            req.OptionUids.Add("relic");
            HandCard(s, "third").TemplateUid = "XG006_cioushicanpianyiwu";
            Assert.AreEqual("storage", SpellCyclePlan(s).SearchRelic(req, "storage"));
        }

        public void TestThirdRelicPairDoesNotDisplaceItsOnlyCurse()
        {
            var pair = BotCurvePlanner.Options("spell-relic-pair");
            Assert.AreEqual(BotCurvePlanner.Options("spell-reserve") | BotPlanOptions.RelicOpening |
                BotPlanOptions.RelicDiscard, pair);
            Assert.AreEqual(pair | BotPlanOptions.RelicNeedsCurse, BotCurvePlanner.Options("spell-relic-curse"));
            var s = SpellCyclePosition();
            s.Zones.RemoveAll(c => c.Uid == "mind2");
            HandCard(s, "third").TemplateUid = "XG006_cioushicanpianyiwu";
            string Drop(params string[] ids) => SpellCyclePlan(s).KeepThirdRelic(ids, 1, needsCurse: true).First();
            Assert.AreEqual("third", Drop("third", "curse"));
            Assert.AreEqual("third", Drop("third", "peace"));
            Assert.AreEqual("peace", Drop("third", "peace", "curse"));
            Assert.AreEqual("peace", SpellCyclePlan(s).KeepThirdRelic(new[] { "third", "peace" }, 1).First());
        }

        public void TestThirdRelicDiscardKeepsOneSilverAndWheel()
        {
            var s = SpellCyclePosition();
            s.Zones.RemoveAll(c => c.Uid == "mind2");
            HandCard(s, "third").TemplateUid = "XG006_cioushicanpianyiwu";
            HandCard(s, "key").TemplateUid = "XG001_yinyaotanqiuzhe";
            HandCard(s, "wheel").TemplateUid = "XQ002_lunhuimiyi";
            var order = new[] { "third", "key", "peace" };
            Assert.AreEqual("peace", SpellCyclePlan(s).KeepThirdRelic(order, 1).First());
            Assert.AreEqual("key", SpellCyclePlan(s).KeepThirdRelic(order, 2).Last());
            // Moving the wheel out of the discard set can displace a previously safe third relic.
            var afterWheel = new[] { "third", "peace", "wheel" };
            Assert.AreEqual("peace", SpellCyclePlan(s).KeepThirdRelic(afterWheel, 1, "wheel").First());
            Assert.AreEqual("wheel", SpellCyclePlan(s).KeepThirdRelic(afterWheel, 2, "wheel").Last());
            var req = Req(ChoiceRequest.Kind.SelectHandCards);
            req.HandCardsPurpose = ChoiceRequest.HandCardsPurposes.HandLimitDiscard;
            req.NumberMin = req.NumberMax = 2;
            req.OptionUids.AddRange(new[] { "third", "key", "wheel" });
            var result = BotBrain.DecideChoice(req, s, 1, null, null, null, null, BotDifficulty.Medium,
                "yellow-white-spells", null, paymentOptions: BotCurvePlanner.Options("spell-combined"));
            Assert.IsFalse(result.SelectedUids.Contains("wheel"));
        }

        public void TestWheelReserveRechecksHandAfterEstablishingAsset()
        {
            var s = SpellCyclePosition();
            var wheel = HandCard(s, "wheel");
            wheel.TemplateUid = "XQ002_lunhuimiyi";
            var spare = HandCard(s, "spare");
            spare.TemplateUid = wheel.TemplateUid;
            s.Zones.RemoveAll(c => c.Uid == "deck12");
            s.Zones.Add(new ZoneCardRef { Uid = "silver", ControllerId = 1, ZoneOwnerId = 1,
                Zone = CardZone.AreaZone, TemplateUid = "XG001_yinyaotanqiuzhe" });
            Assert.IsFalse(SpellCyclePlan(s).KeepWheelInHand());
            spare.Zone = CardZone.AssetZone;
            Assert.IsTrue(SpellCyclePlan(s).KeepWheelInHand());
            var req = Req(ChoiceRequest.Kind.SelectHandCard);
            req.OptionUids.AddRange(new[] { "wheel", "yellow" });
            req.SecretDuelScores = new List<int> { 3, 1 };
            string Bid(string version) => BotBrain.DecideChoice(req, s, 1, _ => 1, null, null, null,
                BotDifficulty.Medium, "yellow-white-spells", null, paymentOptions: BotCurvePlanner.Options(version),
                submittedSpells: SpellCyclePlan(s).SubmittedSpells).SelectedUid;
            Assert.AreEqual("wheel", Bid("spell-reserve"));
            Assert.AreEqual("yellow", Bid("spell-wheel"));
            req.OptionUids.RemoveAt(1);
            Assert.AreEqual("wheel", Bid("spell-wheel"));
            s.Zones.RemoveAll(c => c.Uid == "silver");
            Assert.IsFalse(SpellCyclePlan(s).KeepWheelInHand());
        }

        public void TestSpellCycleWheelOnlyRecyclesStrandedAnswers()
        {
            var s = SpellCyclePosition();
            s.Zones.Add(new ZoneCardRef { Uid = "silver", Zone = CardZone.AreaZone, ControllerId = 1,
                TemplateUid = "XG001_yinyaotanqiuzhe" });
            s.Zones.RemoveAll(c => c.Uid == "curse");
            for (int i = 0; i < 3; i++)
                s.Zones.Add(new ZoneCardRef { Uid = "grave" + i, Zone = CardZone.Graveyard,
                    ZoneOwnerId = 1, OwnerId = 1, TemplateUid = "XG003_aliadeniedemozhou" });
            Assert.AreEqual(1, SpellCyclePlan(s).WheelDecision(3).Seat);
            s.Zones.RemoveAll(c => c.Uid == "grave2");
            Assert.AreEqual(0, SpellCyclePlan(s).WheelDecision(3).Seat);
            s.Zones.RemoveAll(c => c.Zone == CardZone.Deck);
            Assert.AreEqual(0, SpellCyclePlan(s).WheelDecision(3).Seat);
        }

        public void TestSpellDivineIsIsolatedToThirdRelic()
        {
            var s = SpellCyclePosition();
            var req = Req(ChoiceRequest.Kind.ForceChoice);
            req.SourceEffectId = "XG006_3_ChooseDomain";
            req.SourceUid = "mind2";
            req.OptionUids.AddRange(new[] { "Mind", "Divine", "Star" });
            string Choose(string label) => BotBrain.DecideChoice(req, s, 1, null, null, null, null,
                BotDifficulty.Medium, "yellow-white-spells", null, paymentOptions: BotCurvePlanner.Options(label)).SelectedUid;
            Assert.AreEqual("Mind", Choose("spell-curse-pair"));
            Assert.AreEqual("Mind", Choose("spell-reserve"));
            Assert.AreEqual("Star", Choose("spell-reserve-star"));
            Assert.AreEqual("Divine", Choose("spell-reserve-divine"));
            s.Zones.Single(c => c.Uid == "mind0").IsTapped = true;
            Assert.AreEqual("Divine", Choose("spell-reserve-divine"));
            s.Zones.RemoveAll(c => c.Uid == "mind1");
            Assert.AreEqual("Mind", Choose("spell-reserve-divine"));
            Assert.AreEqual("Mind", Choose("spell-reserve-star"));
        }

        public void TestSpellAssetsNeverSpendRelics()
        {
            foreach (var difficulty in new[] { BotDifficulty.Normal, BotDifficulty.Medium, BotDifficulty.Hard })
            {
                var s = Snap();
                s.View.ViewerPlayerId = 1;
                s.Players[0].AvailableMana = 0;
                s.Players[0].DeployCovertCount = 0;
                var context = new BotBrain.ActionContext { Archetype = "yellow-white-spells",
                    Difficulty = difficulty, CanEstablish = _ => true };
                BotBrain.PlannedAction Pick() => BotBrain.DecideAction(s, 1, costOf: _ => 1, context: context).Value;
                HandCard(s, "relic").TemplateUid = "XG006_cioushicanpianyiwu";
                Assert.AreEqual(PlayerIntent.Kind.Pass, Pick().Kind);
                HandCard(s, "duplicate").TemplateUid = "XG006_cioushicanpianyiwu";
                Assert.AreEqual(PlayerIntent.Kind.Pass, Pick().Kind);
                HandCard(s, "other").TemplateUid = "LC011_huangyezhanglao";
                Assert.AreEqual("asset:other", Pick().Key);
            }
        }

        public void TestSpellOpeningKeepsEnginesAndReturnsExtraCopies()
        {
            var snap = Snap();
            foreach (var code in new[] { "XG001_yinyaotanqiuzhe", "XG006_cioushicanpianyiwu", "XG022_matutapadukeni",
                "XQ028_mingxiangzhe", "WM055_walundingdechucunka", "LC011_huangyezhanglao" })
                HandCard(snap, code).TemplateUid = code;
            HandCard(snap, "extra").TemplateUid = "XG022_matutapadukeni";
            var plan = new BotArchetypePolicy(snap, 1, "yellow-white-spells");
            var swap = plan.Mulligan(snap.Zones, null, null);
            Assert.IsTrue(swap.Length == 2 && swap.Contains("extra") && swap.Contains("LC011_huangyezhanglao"));
            Assert.IsTrue(plan.AssetBonus(snap.Zones[5]) > plan.AssetBonus(snap.Zones[0]));
        }

        public void TestBellMageAssetRouteAndFirePriority()
        {
            var s = Snap();
            var red = HandCard(s, "red");
            red.TemplateUid = "JC052_zhongyandeshikoudi";
            var star = HandCard(s, "star");
            star.TemplateUid = JzWmFixture.Load("XQ", "XQ006_rumengdefeinandier").UID;
            var fire = HandCard(s, "fire");
            fire.TemplateUid = JzWmFixture.Load("XQ", "XQ005_tianhuodejieliewa").UID;
            var hand = new[] { red, star, fire };
            for (int n = 0; n < 5; n++)
            {
                var t = new BotTactics(s, 1, BotTactics.MageStyle);
                Assert.AreEqual(n < 2, t.MageAsset(red, hand) > t.MageAsset(star, hand));
                Assert.IsTrue(t.MageAsset(star, hand) > t.MageAsset(fire, hand));
                Assert.IsTrue(t.MagePlay(fire, "area1") > t.MagePlay(star, "area1"));
                var asset = HandCard(s, "a" + n);
                asset.Zone = CardZone.AssetZone;
                asset.TemplateUid = n < 2 ? red.TemplateUid : star.TemplateUid;
            }
        }

        public void TestBellGuardSavesInvestigationAndTapsAcrossAreas()
        {
            var s = SilverWindow();
            var guard = s.Zones.First(c => c.Uid == "silver");
            guard.TemplateUid = "JC003_weimuhuwei";
            guard.CurrentInvestigation = 1;
            s.AreaCards.Add(new ZoneCardRef { Uid = "area2", ZoneDetailId = "2" });
            var enemy = s.Zones.Last();
            enemy.ZoneDetailId = "area2";
            enemy.CurrentInvestigation = 1;
            s.View.AbilityTargets.Add(new AbilityTargetSnap { SourceUid = guard.Uid, EffectId = BotTactics.GuardTap,
                TargetUids = new() { enemy.Uid } });
            s.View.ActivationAbilities.Add(new ActivationAbilitySnap { SourceUid = guard.Uid, EffectId = BotTactics.GuardTap,
                ManaPayment = 2, Activatable = true, NeedsSelection = true });
            BotTactics Plan() => new BotTactics(s, 1, BotTactics.MageStyle);
            s.CurrentPhase = (int)TurnManager.TurnPhase.ActionFirst;
            Assert.IsTrue(Plan().ReserveGuard());
            Assert.IsTrue(Plan().GuardValue(guard.Uid, enemy.Uid) <= 0);
            s.CurrentPhase = (int)TurnManager.TurnPhase.CombatInvestigation;
            Assert.IsTrue(Plan().GuardValue(guard.Uid, enemy.Uid) <= 0);
            s.CurrentPhase = (int)TurnManager.TurnPhase.CombatPower;
            Assert.IsTrue(Plan().GuardValue(guard.Uid, enemy.Uid) > 0);
            var action = BotBrain.DecideAction(s, 1, context: new BotBrain.ActionContext
                { Archetype = BotTactics.MageStyle });
            Assert.AreEqual(PlayerIntent.Kind.ActivateAbility, action.Value.Kind);
            Assert.AreEqual(enemy.Uid, action.Value.Args[2]);
            enemy.IsTapped = true;
            Assert.IsTrue(Plan().GuardValue(guard.Uid, enemy.Uid) <= 0);
        }

        public void TestBellMageBlinkWindowAndTriggerOrder()
        {
            var s = SilverWindow();
            var force = s.Zones.First(c => c.Uid == "silver");
            force.TemplateUid = "JC004_lichangfashi";
            force.CurrentInvestigation = 1;
            var enemy = s.Zones.Last();
            enemy.CurrentInvestigation = 1;
            var pair = new[] { BotTactics.MageTap, BotTactics.MageBounce };
            BotTactics Plan() => new BotTactics(s, 1, BotTactics.MageStyle);
            Assert.IsTrue(Plan().DeckTriggerOrder(pair[0], "fire", null, pair) >
                Plan().DeckTriggerOrder(pair[1], force.Uid, null, pair));
            s.CurrentPhase = (int)TurnManager.TurnPhase.ActionFirst;
            Assert.AreEqual(0, Plan().MageFlicker(force.Uid, 2, null));
            s.CurrentPhase = (int)TurnManager.TurnPhase.PreCombat;
            Assert.IsTrue(Plan().MageFlicker(force.Uid, 2, null) > 0);
            enemy.IsTapped = true;
            Assert.AreEqual(0, Plan().MageFlicker(force.Uid, 2, null));
            Assert.IsTrue(Plan().DeclineMageTrigger(BotTactics.MageTap, force.Uid));
            Assert.IsFalse(Plan().DeclineMageTrigger(BotTactics.MageBounce, force.Uid));
            enemy.ZoneDetailId = "area2";
            enemy.IsTapped = false;
            Assert.IsFalse(Plan().DeclineMageTrigger(BotTactics.MageTap, force.Uid));
            Assert.IsTrue(Plan().DeclineMageTrigger(BotTactics.MageBounce, force.Uid));
            s.Stack.Add(new StackEntrySnap { ControllerId = 2, Impact = StackImpact.Removal,
                Targets = { new StackTargetSnap { CardUid = force.Uid } } });
            Assert.IsTrue(Plan().MageFlicker(force.Uid, 2, null) > 0);
        }

        public void TestBellMageReleaseCounterNeedsBothPaymentsAndVisibleThreat()
        {
            var s = Snap();
            var blink = JzWmFixture.Load("JZ", "JZ005_shanshuo");
            var erase = JzWmFixture.Load("XQ", "XQ004_mochuxianshi");
            var threat = JzWmFixture.Load("JC", "JC052_zhongyandeshikoudi");
            HandCard(s, "blink").TemplateUid = blink.UID;
            var yellow = HandCard(s, "yellow");
            yellow.Zone = CardZone.AssetZone;
            yellow.TemplateUid = blink.UID;
            FieldCardOf(s, "jiang", 1);
            var host = s.Zones.Last();
            host.TemplateUid = "LC017_jianglian";
            var stored = new ZoneCardRef { Uid = "stored", OwnerId = 1, ZoneOwnerId = 1,
                TemplateUid = erase.UID, Zone = CardZone.SealedZone, SealedByUid = host.Uid };
            s.Zones.Add(stored);
            s.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = "blink", TargetUids = { host.Uid } });
            var entry = new StackEntrySnap { SourceUid = "threat", SourceTemplateUid = threat.UID,
                IsCard = true, ControllerId = 2 };
            s.Stack.Add(entry);
            var context = new BotBrain.ActionContext { Archetype = BotTactics.MageStyle,
                TemplateOf = uid => uid == "blink" ? blink : uid == "stored" ? erase : null };
            string Pick() => BotBrain.DecideAction(s, 1, context: context).Value.Key;
            Assert.AreEqual("pass", Pick());
            s.Players[0].AvailableMana = 6;
            Assert.AreEqual("play:blink@jiang", Pick());
            stored.IsHidden = true;
            Assert.AreEqual("pass", Pick());
            stored.IsHidden = false;
            entry.FaceDown = true;
            Assert.AreEqual("pass", Pick());
            entry.FaceDown = false;
            yellow.TemplateUid = threat.UID;
            Assert.AreEqual("pass", Pick());
            yellow.TemplateUid = blink.UID;
            stored.Zone = CardZone.Hand;
            stored.SealedByUid = null;
            s.Players[0].AvailableMana = 4;
            s.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = "stored", TargetUids = { "threat" } });
            Assert.AreEqual("play:stored@threat", Pick());
        }

        public void TestThroneOpeningAndBloodDomains()
        {
            var s = Snap();
            ZoneCardRef Add(string name, string pack, string code)
            {
                var c = HandCard(s, name);
                c.TemplateUid = JzWmFixture.Load(pack, code).UID;
                return c;
            }
            var bat = Add("bat", "JC", "JC030_juxingbianfu");
            var crest = Add("crest", "JC", "JC039_wangzuohuihuiji");
            var embrace = Add("high", "JC", "JC036_chuyong");
            var path = Add("path", "JC", "JC034_xinshouzhidao");
            Add("other", "JC", "JC033_jiazuchuancheng");
            var swap = BotTactics.ThroneMulligan(s.Zones);
            Assert.AreEqual(1, swap.Length);
            Assert.AreEqual("other", swap[0]);
            var t = new BotTactics(s, 1);
            Assert.IsTrue(t.ThroneAsset(embrace, s.Zones) > t.ThroneAsset(bat, s.Zones));
            Assert.IsTrue(t.ThroneAsset(embrace, s.Zones) > t.ThroneAsset(crest, s.Zones));
            Assert.IsTrue(t.ThronePlay(crest, null) > t.ThronePlay(s.Zones.Last(), null));
            crest.Zone = embrace.Zone = CardZone.AssetZone;
            Assert.AreEqual(1, new BotTactics(s, 1).BloodAssets);
            path.Zone = CardZone.AssetZone;
            Assert.AreEqual(2, new BotTactics(s, 1).BloodAssets);
            Assert.AreEqual(3, JzWmFixture.Load("JC", "JC034_xinshouzhidao").ColorLoyaltyRequirements[0].Amount);
        }

        public void TestTrackerOpensAloneAndRanksAlternativesByRemoval()
        {
            var s = SilverWindow();
            s.CurrentPhase = (int)TurnManager.TurnPhase.PreCombat;
            var tracker = s.Zones.First(c => c.Uid == "silver");
            tracker.TemplateUid = JzWmFixture.Load("JZ", "JZ024_kadinazhuijiren").UID;
            tracker.IsCovert = true;
            var foe = s.Zones.Last();
            foe.Zone = CardZone.Graveyard;
            BotTactics Plan() => new BotTactics(s, 1, BotTactics.NightThroneV2);
            Assert.IsTrue(Plan().ThroneOpen(tracker));
            FieldCardOf(s, "ally", 1);
            s.Zones.Last().CurrentInvestigation = 1;
            Assert.IsTrue(Plan().ThroneOpen(tracker));
            var other = s.Zones.Last();
            other.IsCovert = true;
            other.TemplateUid = JzWmFixture.Load("JC", "JC028_xianxuenupu").UID;
            Assert.IsTrue(Plan().RevealOrder(other) > Plan().RevealOrder(tracker));
            foe.Zone = CardZone.AreaZone;
            Assert.IsTrue(Plan().ThroneOpen(tracker));
            Assert.IsTrue(Plan().RevealOrder(tracker) > Plan().RevealOrder(other));
            for (int i = 0; i < 4; ++i) HandCard(s, "hidden" + i, 2).IsHidden = true;
            Assert.IsTrue(Plan().RevealOrder(other) > Plan().RevealOrder(tracker));
            Assert.IsTrue(Plan().ThroneOpen(tracker));
        }

        public void TestTrackerAndBatCompareHandDefenseAndQuotedPrice()
        {
            var s = SilverWindow();
            s.CurrentPhase = (int)TurnManager.TurnPhase.PreCombat;
            s.Zones[0].TemplateUid = s.Zones[1].TemplateUid = JzWmFixture.Load("JC", "JC036_chuyong").UID;
            var tracker = s.Zones.First(c => c.Uid == "silver");
            tracker.TemplateUid = JzWmFixture.Load("JZ", "JZ024_kadinazhuijiren").UID;
            var foe = s.Zones.Last();
            FieldCardOf(s, "bat", 1);
            var bat = s.Zones.Last();
            bat.TemplateUid = JzWmFixture.Load("JC", "JC030_juxingbianfu").UID;
            bat.IsCovert = tracker.IsCovert = true;
            s.View.BasicPaidRevealQuotes[bat.Uid] = 3;
            s.View.BasicPaidRevealQuotes[tracker.Uid] = 4;
            BotTactics Plan() => new BotTactics(s, 1, BotTactics.NightThroneV2);
            bool TrackerFirst() => Plan().RevealOrder(tracker) > Plan().RevealOrder(bat);
            Assert.IsTrue(TrackerFirst());
            foe.CurrentDefense = 1;
            Assert.IsFalse(TrackerFirst());
            foe.CurrentDefense = 2;
            for (int i = 0; i < 5; i++) HandCard(s, "secret" + i, 2).IsHidden = true;
            Assert.IsTrue(TrackerFirst());
            s.Players[0].AvailableMana = 3;
            Assert.IsFalse(TrackerFirst());
            Assert.IsTrue(Plan().ThroneOpen(bat));
            s.View.BasicPaidRevealQuotes[tracker.Uid] = 3;
            Assert.IsTrue(TrackerFirst());
        }

        public void TestTrackerClearCheapTargetWithEnoughMana()
        {
            var s = SilverWindow();
            s.CurrentPhase = (int)TurnManager.TurnPhase.ActionFirst;
            var tracker = s.Zones.First(c => c.Uid == "silver");
            tracker.TemplateUid = JzWmFixture.Load("JZ", "JZ024_kadinazhuijiren").UID;
            tracker.IsCovert = true;
            s.View.BasicPaidRevealQuotes[tracker.Uid] = 4;
            s.Zones[0].TemplateUid = tracker.TemplateUid;
            var cheap = s.Zones.Last();
            cheap.CurrentDefense = 1;
            var curse = HandCard(s, "curse");
            curse.TemplateUid = JzWmFixture.Load("JC", "JC089_duxuezuzhou").UID;
            s.Zones[1].TemplateUid = curse.TemplateUid;
            int Score() => new BotTactics(s, 1, BotTactics.NightThroneV2).MixedRemoval(curse, cheap, 2) ?? -1;
            Assert.AreEqual(0, Score());
            FieldCardOf(s, "priority", 2);
            s.Zones.Last().CurrentInvestigation = 2;
            int regular = Score();
            s.Players[0].AvailableMana = 6;
            Assert.IsTrue(Score() > regular);
        }

        public void TestDistrictOutlookStopsTwoClaimsAndKeepsCovertPoint()
        {
            var s = SilverWindow();
            s.AreaCards.Add(new ZoneCardRef { Uid = "area2", ZoneDetailId = "2",
                TemplateUid = "DQ001_chenmodefeixu" });
            s.AreaMarks.Add(new AreaMarkSnap { AreaUid = "area1", P2 = 3 });
            s.AreaMarks.Add(new AreaMarkSnap { AreaUid = "area2", P2 = 3 });
            s.Zones.First(c => c.Uid == "silver").CurrentPower = 0;
            s.Zones.Last().CurrentPower = 1;
            FieldCardOf(s, "second", 2);
            s.Zones.Last().ZoneDetailId = "area2";
            s.Zones.Last().CurrentPower = 1;
            BotTactics Plan() => new BotTactics(s, 1, BotTactics.NightThroneV2);
            Assert.IsTrue(Plan().FinishSwing("area1", 1) > 0);
            Assert.IsTrue(Plan().FinishSwing("area2", 1) > 0);
            s.Zones.Last().CurrentPower = 0;
            Assert.AreEqual(0, Plan().FinishSwing("area1", 1));
            Assert.IsTrue(Plan().FinishSwing("area2", -1) < 0);
        }

        public void TestCovertPressureSpreadsAndPricesLostMarker()
        {
            var s = SilverWindow();
            s.CurrentPhase = (int)TurnManager.TurnPhase.PreCombat;
            var tracker = s.Zones.First(c => c.Uid == "silver");
            tracker.TemplateUid = JzWmFixture.Load("JZ", "JZ024_kadinazhuijiren").UID;
            tracker.IsCovert = true;
            s.Zones.Last().Zone = CardZone.Graveyard;
            s.AreaCards.Add(new ZoneCardRef { Uid = "area2", ZoneDetailId = "2", TemplateUid = "DQ001_chenmodefeixu" });
            BotTactics Plan() => new BotTactics(s, 1, BotTactics.NightPressure);
            Assert.IsTrue(Plan().CovertPressure("area2") > Plan().CovertPressure("area1"));
            Assert.AreEqual(0, Plan().CovertPointCost(tracker));
            s.CurrentPhase = (int)TurnManager.TurnPhase.CombatInvestigation;
            Assert.IsTrue(Plan().CovertPointCost(tracker) > 0);
            Assert.AreEqual(0, new BotTactics(s, 1, BotTactics.NightThroneV2).CovertPointCost(tracker));
            s.AreaMarks.Add(new AreaMarkSnap { AreaUid = "area1", P1 = 3 });
            Assert.IsTrue(Plan().CovertPointCost(tracker) > 80);
        }

        public void TestThroneLaneAndTimingAreIndependent()
        {
            var s = SilverWindow();
            s.CurrentPhase = (int)TurnManager.TurnPhase.PreCombat;
            s.AreaCards.Add(new ZoneCardRef { Uid = "area2", ZoneDetailId = "2", TemplateUid = "DQ001_chenmodefeixu" });
            var bat = s.Zones.First(c => c.Uid == "silver");
            bat.TemplateUid = JzWmFixture.Load("JC", "JC030_juxingbianfu").UID;
            bat.IsCovert = true;
            s.Zones[0].TemplateUid = s.Zones[1].TemplateUid = JzWmFixture.Load("JC", "JC036_chuyong").UID;
            BotTactics Plan(string version) => new BotTactics(s, 1, version);
            var lane = Plan(BotTactics.ThroneLane);
            var timing = Plan(BotTactics.ThroneTiming);
            Assert.AreEqual(0, lane.RevealWindowValue(bat, 3));
            Assert.AreEqual(0, timing.InvestigationLane(bat, "area1", 3));
            Assert.IsTrue(lane.InvestigationLane(bat, "area1", 3) > lane.InvestigationLane(bat, "area2", 2));
            Assert.IsTrue(timing.RevealWindowValue(bat, 3) > 60);
            s.CurrentPhase = (int)TurnManager.TurnPhase.CombatInvestigation;
            Assert.IsTrue(Plan(BotTactics.ThroneBoth).RevealWindowValue(bat, 3) <= 0);
        }

        public void TestThroneProtectsLaterDrawAndPathWindow()
        {
            var s = SilverWindow();
            s.AreaCards.Add(new ZoneCardRef { Uid = "area2", ZoneDetailId = "2", TemplateUid = "DQ001_chenmodefeixu" });
            var slave = s.Zones.First(c => c.Uid == "silver");
            slave.IsCovert = true;
            slave.TemplateUid = JzWmFixture.Load("JC", "JC028_xianxuenupu").UID;
            s.Zones[0].TemplateUid = s.Zones[1].TemplateUid = slave.TemplateUid;
            FieldCardOf(s, "bat", 1);
            var bat = s.Zones.Last();
            bat.IsCovert = true;
            bat.ZoneDetailId = "area2";
            bat.TemplateUid = JzWmFixture.Load("JC", "JC030_juxingbianfu").UID;
            s.View.BasicPaidRevealQuotes[bat.Uid] = 3;
            s.Players[0].AvailableMana = 3;
            var path = HandCard(s, "path");
            path.Zone = CardZone.AttachedZone;
            path.ControllerId = 1;
            path.TemplateUid = JzWmFixture.Load("JC", "JC034_xinshouzhidao").UID;
            HandCard(s, "enemy", 2).IsHidden = true;
            int Value() => new BotTactics(s, 1, BotTactics.ThroneBoth).RevealWindowValue(slave, 1);
            Assert.IsTrue(Value() < 0);
            s.Players[0].AvailableMana = 4;
            Assert.IsTrue(Value() > 0);
        }

        public void TestStreetPrefersExposedKillOrEnemyMarkerOverCovert()
        {
            var s = SilverWindow();
            s.CurrentPhase = (int)TurnManager.TurnPhase.ActionFirst;
            s.AreaCards.Add(new ZoneCardRef { Uid = "area2", ZoneDetailId = "2", TemplateUid = "DQ001_chenmodefeixu" });
            var enemy = s.Zones.Last();
            enemy.TemplateUid = JzWmFixture.Load("JC", "JC042_morixintu").UID;
            enemy.CurrentDefense = 1;
            var street = HandCard(s, "street");
            street.TemplateUid = JzWmFixture.Load("JC", "JC084_jietouhunhun").UID;
            BotTactics Plan() => new BotTactics(s, 1, BotTactics.ThroneStreet);
            Assert.IsTrue(Plan().StreetLanding("area1") > Plan().StreetLanding("area2"));
            Assert.AreEqual(BotArchetypePolicy.Hold, Plan().CovertLane(street, "area1"));
            enemy.IsCovert = true;
            enemy.IsHidden = true;
            Assert.IsTrue(Plan().StreetLanding("area1") > Plan().StreetLanding("area2"));
            s.AreaMarks.Add(new AreaMarkSnap { AreaUid = "area2", P2 = 1 });
            Assert.IsTrue(Plan().StreetLanding("area2") > Plan().StreetLanding("area1"));
            s.Players[0].ScoreTotal = 4;
            s.AreaMarks.Add(new AreaMarkSnap { AreaUid = "area1", P1 = 3 });
            Assert.IsTrue(Plan().CovertLane(street, "area1") > 150);
        }

        public void TestTrackerLaneComparesGuaranteedInvestigationBeforeSacrifice()
        {
            var s = SilverWindow();
            s.CurrentPhase = (int)TurnManager.TurnPhase.ActionFirst;
            s.AreaCards.Add(new ZoneCardRef { Uid = "area2", ZoneDetailId = "2", TemplateUid = "DQ001_chenmodefeixu" });
            var tracker = HandCard(s, "tracker");
            tracker.TemplateUid = JzWmFixture.Load("JZ", "JZ024_kadinazhuijiren").UID;
            foreach (var asset in s.Zones.Take(3)) asset.TemplateUid = tracker.TemplateUid;
            var blade = s.Zones.First(x => x.Uid == "blade");
            foreach (var version in new[] { BotTactics.TimingLane, BotTactics.StreetLane })
            {
                var plan = new BotTactics(s, 1, version);
                var occupied = plan.RevealLaneRank(tracker, "area1", 5);
                var clear = plan.RevealLaneRank(tracker, "area2", 5);
                Assert.IsTrue(clear.Eye > 0 && occupied.Eye == clear.Eye);
                Assert.IsTrue(occupied.CompareTo(clear) > 0 && occupied.Kill > 0);
                Assert.AreEqual(0, plan.RevealLaneRank(tracker, "area1", 0).Kill);
            }
            blade.CurrentInvestigation = 2;
            FieldCardOf(s, "spare", 2);
            var choice = new BotTactics(s, 1, BotTactics.TimingLane);
            Assert.IsTrue(choice.RevealLaneRank(tracker, "area2", 5).CompareTo(
                choice.RevealLaneRank(tracker, "area1", 5)) > 0);
        }

        public void TestMixedPathMaintainsPressureAtEmptyHands()
        {
            var s = SilverWindow();
            var path = HandCard(s, "path");
            path.TemplateUid = JzWmFixture.Load("JC", "JC034_xinshouzhidao").UID;
            foreach (var c in s.Zones.Take(3)) c.TemplateUid = path.TemplateUid;
            var body = s.Zones.First(c => c.Uid == "silver");
            body.TemplateUid = JzWmFixture.Load("JC", "JC031_huanlingshi").UID;
            body.CurrentStrength = 2;
            Assert.IsTrue(new BotTactics(s, 1, BotTactics.NightThroneV2).MixedPlay(path, null, new[] { path }) > 0);
            Assert.AreEqual(BotArchetypePolicy.Hold,
                new BotTactics(s, 1, BotTactics.NightThrone).MixedPlay(path, null, new[] { path }));
        }

        public void TestMixedThroneGraveChainAndScavenger()
        {
            var s = SilverWindow();
            s.Zones[0].TemplateUid = JzWmFixture.Load("JC", "JC086_qieshiren").UID;
            var thief = HandCard(s, "thief");
            thief.TemplateUid = s.Zones[0].TemplateUid;
            var bat = HandCard(s, "bat");
            bat.TemplateUid = JzWmFixture.Load("JC", "JC030_juxingbianfu").UID;
            var street = HandCard(s, "street");
            street.TemplateUid = JzWmFixture.Load("JC", "JC084_jietouhunhun").UID;
            thief.Zone = bat.Zone = street.Zone = CardZone.Graveyard;
            var req = new ChoiceRequest { RequestKind = ChoiceRequest.Kind.SelectZoneCard,
                OptionUids = { "bat", "street", "thief" }, SourceEffectId = "JC086_1_GraveyardToHand" };
            string Pick()
            {
                var result = new ChoiceResult();
                Assert.IsTrue(new BotTactics(s, 1, BotTactics.NightThrone).MixedChoice(req, result));
                return result.SelectedUid;
            }
            s.Players[0].AvailableMana = 3;
            Assert.AreEqual("thief", Pick());
            s.Players[0].AvailableMana = 2;
            Assert.AreEqual("bat", Pick());
            s.Players[0].AvailableMana = 5;
            HandCard(s, "a"); HandCard(s, "b"); HandCard(s, "c");
            Assert.AreEqual("bat", Pick());
            req.SourceEffectId = "BQ081_3_GraveyardCharacterThenDestroyAttachment";
            Assert.AreEqual("street", Pick());
        }

        public void TestMixedThroneCurseRequiresFundedStrike()
        {
            var s = SilverWindow();
            s.CurrentPhase = (int)TurnManager.TurnPhase.ActionFirst;
            s.Zones[0].TemplateUid = s.Zones[1].TemplateUid = JzWmFixture.Load("JC", "JC036_chuyong").UID;
            var bat = s.Zones.First(c => c.Uid == "silver");
            bat.IsCovert = true;
            bat.TemplateUid = JzWmFixture.Load("JC", "JC030_juxingbianfu").UID;
            s.View.BasicPaidRevealQuotes[bat.Uid] = 3;
            var target = s.Zones.First(c => c.Uid == "blade");
            var curse = HandCard(s, "curse");
            curse.TemplateUid = JzWmFixture.Load("JC", "JC089_duxuezuzhou").UID;
            s.Zones[2].TemplateUid = curse.TemplateUid;
            int Score() => new BotTactics(s, 1, BotTactics.NightThrone).MixedRemoval(curse, target, 2) ?? -1;
            Assert.IsTrue(Score() > 0);
            s.Players[0].AvailableMana = 4;
            Assert.AreEqual(0, Score());
            s.Players[0].AvailableMana = 5;
            target.HasDamageShield = true;
            Assert.AreEqual(0, Score());
            target.CurrentDefense = 1;
            Assert.IsTrue(Score() > 0);
            Assert.AreEqual(0, new BotTactics(s, 1, BotTactics.NightThrone).MixedRemoval(curse, bat, 2) ?? -1);
        }

        public void TestMixedThroneBloodAndPathLoyalty()
        {
            var s = SilverWindow();
            s.CurrentPhase = (int)TurnManager.TurnPhase.ActionFirst;
            var path = HandCard(s, "path");
            path.TemplateUid = JzWmFixture.Load("JC", "JC034_xinshouzhidao").UID;
            var blood = HandCard(s, "blood");
            blood.TemplateUid = JzWmFixture.Load("JC", "JC036_chuyong").UID;
            var other = HandCard(s, "other");
            other.TemplateUid = JzWmFixture.Load("JC", "JC031_huanlingshi").UID;
            var hand = new[] { path, blood, other };
            s.Zones[0].TemplateUid = s.Zones[1].TemplateUid = other.TemplateUid;
            s.Zones[2].TemplateUid = JzWmFixture.Load("JC", "JC086_qieshiren").UID;
            HandCard(s, "enemy", 2).IsHidden = true;
            var body = s.Zones.First(c => c.Uid == "silver");
            body.TemplateUid = other.TemplateUid;
            body.CurrentStrength = 2;
            BotTactics Plan() => new BotTactics(s, 1, BotTactics.NightThrone);
            Assert.IsTrue(Plan().MixedAsset(blood, hand) > Plan().MixedAsset(other, hand));
            Assert.AreEqual(BotArchetypePolicy.Hold, Plan().MixedPlay(path, null, hand));
            blood.Zone = CardZone.AssetZone;
            Assert.IsTrue(Plan().MixedPlay(path, null, hand) > 0);
        }

        public void TestKeeperEyesSkipsEqualCostCargo()
        {
            var s = SilverWindow();
            s.CurrentPhase = (int)TurnManager.TurnPhase.ActionFirst;
            var skull = HandCard(s,"skull");
            skull.TemplateUid = JzWmFixture.Load("JZ","JZ040_shiketougu").UID;
            var plan = new BotTactics(s,1,BotTactics.KeeperEyes);
            Assert.IsTrue(plan.KeeperDeployment("area1",4) <= BotArchetypePolicy.Hold);
            Assert.IsTrue(plan.DirectSkull(skull,"area1") > 0);
        }

        public void TestRadioExtendedBudgetReservesSlot128ForFlash()
        {
            Assert.AreEqual(8,SmartBotClient.RadioLimit(BotTactics.RadioRush));
            Assert.AreEqual(16,SmartBotClient.RadioLimit(BotTactics.RadioLong));
            Assert.AreEqual(128,SmartBotClient.RadioLimit(BotTactics.RadioNest));
            var s=SilverWindow();
            s.CurrentPhase=(int)TurnManager.TurnPhase.ActionFirst;
            s.FirstPlayerId=1;
            s.Players[0].AvailableMana=2;
            foreach (var (id,code) in new[] {("anchor","WM004_xiangweizhuanhuashi"),
                ("radio","WM095_wuyediantai"),("shepherd","WM066_yuanchumuzhebeilasikesi")})
            {
                FieldCardOf(s,id,1);
                s.Zones.Last().TemplateUid=code;
            }
            s.Zones.Add(new ZoneCardRef { Uid="sealed",Zone=CardZone.SealedZone,OwnerId=1,SealedByUid="anchor" });
            HandCard(s,"fuel").TemplateUid="WM095_wuyediantai";
            for(int n=0;n<127;n++)
            {
                var t=new BotTactics(s,1,BotTactics.RadioNest);
                Assert.IsTrue(t.RadioActivation("anchor",BotTactics.RadioReturn,2,true,128-n)>0);
                s.Stack.Add(new StackEntrySnap {SourceUid="anchor",ControllerId=1,EffectId=BotTactics.RadioReturn});
            }
            var last=new BotTactics(s,1,BotTactics.RadioNest);
            Assert.IsTrue(last.RadioActivation("anchor",BotTactics.RadioReturn,2,true,1)==0);
            Assert.IsTrue(last.RadioActivation("anchor","WM004_2_QuickFlickerSelf",2,true,1)>0);
        }

        public void TestRadioHatchPrefersImmediateDrawOrPlayableTap()
        {
            var s=SilverWindow();
            s.Zones.Last().CurrentInvestigation=1;
            s.Zones.Last().TemplateUid="JC044_zainanshizhe";
            var req=Req(ChoiceRequest.Kind.SelectDeckCard);
            req.SourceEffectId="JZ062_2_EnterSearchPurpleNonHumanSealSelf";
            req.ForceChoice=true;
            req.OptionUids.AddRange(new[]{"beast","dream","shepherd"});
            req.OptionCardRefs.Add(new ZoneCardRef {Uid="beast",TemplateUid="JZ063_shixiangshou"});
            req.OptionCardRefs.Add(new ZoneCardRef {Uid="dream",TemplateUid="XQ041_qidizhimeng"});
            req.OptionCardRefs.Add(new ZoneCardRef {Uid="shepherd",TemplateUid="WM066_yuanchumuzhebeilasikesi"});
            string Pick()=>BotBrain.DecideChoice(req,s,1,null,null,null,null,BotDifficulty.Normal,BotTactics.RadioHatch,null).SelectedUid;
            Assert.AreEqual("dream",Pick());
            for(int i=0;i<4;i++) HandCard(s,"radio"+i).TemplateUid="WM095_wuyediantai";
            Assert.AreEqual("beast",Pick());
        }

        public void TestRadioHandPreservesShifterOnCloseBid()
        {
            var s=SilverWindow();
            HandCard(s,"anchor").TemplateUid="WM004_xiangweizhuanhuashi";
            HandCard(s,"spare").TemplateUid="JZ062_huanjingzhijian";
            var req=Req(ChoiceRequest.Kind.SelectHandCard);
            req.OptionUids.AddRange(new[]{"anchor","spare"});
            req.SecretDuelScores=new List<int>{4,3};
            string Pick()=>BotBrain.DecideChoice(req,s,1,null,null,null,null,BotDifficulty.Normal,BotTactics.RadioHandSafe,null).SelectedUid;
            Assert.AreEqual("spare",Pick());
            req.SecretDuelScores=new List<int>{4,1};
            Assert.AreEqual("anchor",Pick());
            req.SecretDuelScores=null;
            req.SourceEffectId="WM001_4_EnterDrawThenDiscard";
            req.ForceChoice=true;
            Assert.AreEqual("spare",Pick());
        }

        public void TestRadioFirstPurpleFunding()
        {
            var s=SilverWindow();
            s.TurnCount=2;
            var egg=HandCard(s,"egg");
            egg.TemplateUid="JZ062_huanjingzhijian";
            HandCard(s,"shepherd").TemplateUid="WM066_yuanchumuzhebeilasikesi";
            HandCard(s,"radio").TemplateUid="WM095_wuyediantai";
            var t=new BotTactics(s,1,BotTactics.RadioPurple);
            Assert.IsTrue(t.RadioAsset(egg)>0);
            s.Zones[0].TemplateUid=egg.TemplateUid;
            Assert.IsTrue(new BotTactics(s,1,BotTactics.RadioPurple).RadioAsset(egg)<0);
        }

        public void TestRadioGuardAvoidsExposingLastShepherd()
        {
            var s=SilverWindow();
            var c=HandCard(s,"shepherd");
            c.TemplateUid="WM066_yuanchumuzhebeilasikesi";
            var enemy=s.Zones.First(z=>z.Uid=="blade");
            enemy.CurrentStrength=4;
            enemy.MagicDomains.Add(MagicDomain.Mind);
            var t=new BotTactics(s,1,BotTactics.RadioGuard);
            Assert.IsTrue(t.RadioPlay(c)<0);
            Assert.IsTrue(t.RadioLane(c,"area1")<0);
        }

        public void TestRadioReserveProtectsRemovalAndSearchesForFuel()
        {
            var s=SilverWindow();
            s.CurrentPhase=(int)TurnManager.TurnPhase.ActionFirst;
            var foe=s.Zones.Last();
            foe.TemplateUid="JC044_zainanshizhe";
            foe.CurrentInvestigation=1;
            HandCard(s,"radio").TemplateUid="WM095_wuyediantai";
            HandCard(s,"market").TemplateUid="WM063_heishi";
            HandCard(s,"fang").TemplateUid="JC100_jianyahuanxiang";
            var answer=HandCard(s,"answer");
            answer.TemplateUid="JZ055_chuanqiluomu";
            var cocoon=HandCard(s,"cocoon");
            cocoon.TemplateUid="JZ062_huanjingzhijian";
            var before=new BotTactics(s,1,BotTactics.RadioBalance);
            var plan=new BotTactics(s,1,BotTactics.RadioReserve);
            Assert.IsTrue(plan.RadioAsset(answer)<before.RadioAsset(answer));
            Assert.IsTrue(plan.RadioAsset(cocoon)>before.RadioAsset(cocoon));
            s.Zones.RemoveAll(c=>c.Uid=="market");
            for(int i=0;i<5;i++) HandCard(s,"lib"+i).Zone=CardZone.Deck;
            plan=new BotTactics(s,1,BotTactics.RadioReserve);
            var dream=new ZoneCardRef {Uid="draw",TemplateUid="XQ041_qidizhimeng"};
            var beast=new ZoneCardRef {Uid="tap",TemplateUid="JZ063_shixiangshou"};
            Assert.IsTrue(plan.HatchSearch(dream,"cocoon")>plan.HatchSearch(beast,"cocoon"));
        }

        public void TestRadioReserveKeepsLastDiscardUntilCurbChangesClaim()
        {
            var s=SilverWindow();
            s.CurrentPhase=(int)TurnManager.TurnPhase.ActionFirst;
            s.Players[0].AvailableMana=2;
            s.Zones.RemoveAll(c=>c.Uid=="silver");
            s.Zones.Last().CurrentPower=1;
            FieldCardOf(s,"market",1);
            s.Zones.Last().TemplateUid="WM063_heishi";
            HandCard(s,"fuel").TemplateUid="JZ063_shixiangshou";
            // An almost empty opponent library is a separate reason to prolong the game.
            for(int i=0;i<12;i++) HandCard(s,"foeDeck"+i,2).Zone=CardZone.Deck;
            var marks=new AreaMarkSnap {AreaUid="area1",P2=2};
            s.AreaMarks.Add(marks);
            double? Curb()=>new BotTactics(s,1,BotTactics.RadioReserve)
                .RadioActivation("market",BotTactics.RadioCurb,2,true,8);
            Assert.IsTrue(Curb()==0,"Save the last character");
            marks.P2=3;
            Assert.IsTrue(Curb()>0,"Prevent the area claim");
        }

        public void TestRadioBalanceStopsLethalThenReturnsToNightmares()
        {
            var s=SilverWindow();
            s.CurrentPhase=(int)TurnManager.TurnPhase.ActionFirst;
            s.FirstPlayerId=1;
            s.Players[0].AvailableMana=3;
            s.Players[1].ScoreTotal=7;
            s.Zones.RemoveAll(c=>c.Uid=="silver");
            // Shifter and first-player shepherd total two power against three.
            s.Zones.First(c=>c.Uid=="blade").CurrentPower=3;
            var marks=new AreaMarkSnap {AreaUid="area1",P2=3};
            s.AreaMarks.Add(marks);
            foreach (var (uid,code) in new[] {("market","WM063_heishi"),("anchor","WM004_xiangweizhuanhuashi"),
                ("radio","WM095_wuyediantai"),("shepherd","WM066_yuanchumuzhebeilasikesi")})
            {
                FieldCardOf(s,uid,1);
                s.Zones.Last().TemplateUid=code;
                if(uid=="anchor") s.Zones.Last().CurrentPower=1;
            }
            for(int i=0;i<2;i++) HandCard(s,"fuel"+i).TemplateUid="JC100_jianyahuanxiang";
            BotTactics Plan()=>new BotTactics(s,1,BotTactics.RadioBalance);
            Assert.IsTrue(Plan().RadioActivation("market",BotTactics.RadioCurb,3,true,8)>0, "Curb lethal");
            Assert.IsTrue(Plan().RadioActivation("anchor",BotTactics.RadioReturn,3,true,8)==0, "Delay loop");
            marks.P2=1;
            s.Players[0].AvailableMana=2;
            Assert.IsTrue(Plan().RadioActivation("market",BotTactics.RadioCurb,2,true,7)==0, "Stop curb");
            Assert.IsTrue(Plan().RadioActivation("anchor",BotTactics.RadioReturn,2,true,7)>0, "Start loop");
        }

        public void TestRadioBalancePreservesFangAndUsesMarketBeforeCocoon()
        {
            var s=SilverWindow();
            s.CurrentPhase=(int)TurnManager.TurnPhase.ActionFirst;
            s.Players[0].AvailableMana=3;
            s.AreaMarks.Add(new AreaMarkSnap {AreaUid="area1",P2=2});
            FieldCardOf(s,"radio",1);
            s.Zones.Last().TemplateUid="WM095_wuyediantai";
            var market=HandCard(s,"market");
            market.TemplateUid="WM063_heishi";
            var fang=HandCard(s,"fang");
            fang.TemplateUid="JC100_jianyahuanxiang";
            var egg=HandCard(s,"egg");
            egg.TemplateUid="JZ062_huanjingzhijian";
            var t=new BotTactics(s,1,BotTactics.RadioBalance);
            Assert.IsTrue(t.RadioPlay(market)>t.RadioPlay(egg));
            Assert.IsTrue(t.RadioKeep(fang)>t.RadioKeep(egg));
            s.Players[0].AvailableMana=2;
            Assert.IsTrue(new BotTactics(s,1,BotTactics.RadioBalance).RadioPlay(market)<300);
        }

        public void TestRadioRushPrefersFundedLoopToStandaloneDrawAndMarket()
        {
            var s=SilverWindow();
            s.CurrentPhase=(int)TurnManager.TurnPhase.ActionFirst;
            s.FirstPlayerId=1;
            s.Players[0].AvailableMana=4;
            var shepherd=s.Zones.First(c=>c.Uid=="silver");
            shepherd.TemplateUid=s.Zones[0].TemplateUid=s.Zones[1].TemplateUid="WM066_yuanchumuzhebeilasikesi";
            shepherd.IsCovert=true;
            FieldCardOf(s,"anchor",1);
            s.Zones.Last().TemplateUid="WM004_xiangweizhuanhuashi";
            FieldCardOf(s,"radio",1);
            s.Zones.Last().TemplateUid="WM095_wuyediantai";
            s.Zones.Add(new ZoneCardRef { Uid="draw",Zone=CardZone.SealedZone,OwnerId=1,SealedByUid="anchor",
                TemplateUid="XQ041_qidizhimeng" });
            HandCard(s,"fuel").TemplateUid="WM095_wuyediantai";
            var rush=new BotTactics(s,1,BotTactics.RadioRush);
            Assert.IsTrue(rush.RadioCanStart(shepherd,4,null));
            Assert.IsTrue(rush.RadioActivation("anchor","WM004_2_QuickFlickerSelf",4,true,6)==0);
            Assert.IsTrue(rush.RadioActivation("market",BotTactics.RadioCurb,4,true,6)==0);
            shepherd.IsCovert=false;
            Assert.IsTrue(new BotTactics(s,1,BotTactics.RadioRush)
                .RadioActivation("anchor",BotTactics.RadioReturn,2,true,6)>0);
        }

        public void TestRadioEarlyAvoidsStagingIsolatedShepherd()
        {
            var s=SilverWindow();
            s.TurnCount=3;
            var shepherd=HandCard(s,"shepherd");
            shepherd.TemplateUid="WM066_yuanchumuzhebeilasikesi";
            HandCard(s,"radio").TemplateUid="WM095_wuyediantai";
            Assert.IsTrue(new BotTactics(s,1,BotTactics.RadioEarly).RadioCover(shepherd,2)<0);
            Assert.IsTrue(new BotTactics(s,1,BotTactics.RadioSync).RadioCover(shepherd,2)>0);
        }

        public void TestRadioSyncSpendsLastSlotOnFlash()
        {
            var s=SilverWindow();
            s.CurrentPhase=(int)TurnManager.TurnPhase.PreCombat;
            s.FirstPlayerId=1;
            s.Players[0].AvailableMana=2;
            foreach (var (id,code) in new[] {("anchor","WM004_xiangweizhuanhuashi"),
                ("radio","WM095_wuyediantai"),("shepherd","WM066_yuanchumuzhebeilasikesi")})
            {
                FieldCardOf(s,id,1);
                s.Zones.Last().TemplateUid=code;
            }
            s.Zones.Add(new ZoneCardRef { Uid="sealed",Zone=CardZone.SealedZone,OwnerId=1,SealedByUid="anchor" });
            s.Stack.Add(new StackEntrySnap { SourceUid="anchor",ControllerId=1,EffectId=BotTactics.RadioReturn });
            HandCard(s,"fuel").TemplateUid="WM095_wuyediantai";
            var t=new BotTactics(s,1,BotTactics.RadioSync);
            Assert.IsTrue(t.RadioActivation("anchor",BotTactics.RadioReturn,2,false,1)==0);
            Assert.IsTrue(t.RadioActivation("anchor","WM004_2_QuickFlickerSelf",2,false,1)>0);
            Assert.IsTrue(t.RadioActivation("anchor","WM004_2_QuickFlickerSelf",1,false,1)==0);
        }

        public void TestRadioSyncCountsNightmaresOnFirstSeatOnly()
        {
            var s=SilverWindow();
            s.CurrentPhase=(int)TurnManager.TurnPhase.PreCombat;
            s.FirstPlayerId=1;
            var core=s.Zones.First(c=>c.Uid=="silver");
            core.TemplateUid="WM066_yuanchumuzhebeilasikesi";
            core.CurrentPower=0;
            double Score()=>new BotTactics(s,1,BotTactics.RadioSync).RadioTokenLanding("area1",1);
            double before=Score();
            for(int i=0;i<8;i++)
            {
                FieldCardOf(s,"token"+i,1);
                s.Zones.Last().TemplateUid="TK005_mengyan";
                s.Zones.Last().CurrentPower=0;
            }
            Assert.IsTrue(before>0 && Score()<0);
            foreach(var c in s.Zones.Where(c=>c.TemplateUid=="TK005_mengyan")) c.IsTapped=true;
            Assert.IsTrue(Score()==before);
            s.FirstPlayerId=2;
            Assert.IsTrue(Score()<=0);
        }

        public void TestRadioChainReservesFlashAndUsesPrintedLoyalty()
        {
            var s = SilverWindow();
            s.CurrentPhase = (int)TurnManager.TurnPhase.ActionFirst;
            s.Players[0].AvailableMana = 8;
            s.FirstPlayerId = 1;
            s.Zones.First(c=>c.Uid=="silver").TemplateUid = "WM095_wuyediantai";
            var anchor = HandCard(s,"anchor");
            anchor.TemplateUid = s.Zones[0].TemplateUid = "WM004_xiangweizhuanhuashi";
            var shepherd = HandCard(s,"shepherd");
            shepherd.TemplateUid = s.Zones[1].TemplateUid = s.Zones[2].TemplateUid = "WM066_yuanchumuzhebeilasikesi";
            for(int i=0;i<3;i++) HandCard(s,"fuel"+i).TemplateUid = "WM095_wuyediantai";
            var t = new BotTactics(s,1,BotTactics.RadioChain);
            Assert.IsTrue(t.RadioAsset(anchor)<-150);
            Assert.AreEqual(8,t.RadioRevealReserve(null));
            Assert.AreEqual(2,t.NightmareBudget(3));
            Assert.AreEqual(0,t.NightmareBudget(1));
            shepherd.Zone=anchor.Zone=CardZone.AreaZone;
            shepherd.ControllerId=anchor.ControllerId=1;
            shepherd.ZoneDetailId=anchor.ZoneDetailId="area1";
            shepherd.IsCovert=anchor.IsCovert=true;
            s.CurrentPhase=(int)TurnManager.TurnPhase.PreCombat;
            t=new BotTactics(s,1,BotTactics.RadioChain);
            Assert.IsTrue(t.RadioCanStart(shepherd,8,null));
            Assert.IsTrue(!t.RadioCanStart(shepherd,7,null));
            var copy=HandCard(s,"copy");
            copy.TemplateUid=shepherd.TemplateUid;
            Assert.IsTrue(t.DuplicateStaging(copy));
            anchor.IsCovert=false;
            s.CurrentPhase=(int)TurnManager.TurnPhase.ActionSecond;
            t=new BotTactics(s,1,BotTactics.RadioSync);
            Assert.AreEqual(4,t.RadioRevealReserve(null));
            Assert.IsTrue(t.RadioActivation("anchor",BotTactics.RadioReturn,5,true,5)==0);
            s.CurrentPhase=(int)TurnManager.TurnPhase.PreCombat;
            Assert.IsTrue(new BotTactics(s,1,BotTactics.RadioSync).RadioCanStart(shepherd,4,null));
            shepherd.IsCovert=false;
            t=new BotTactics(s,1,BotTactics.RadioSync);
            Assert.IsTrue(t.RadioActivation("anchor",BotTactics.RadioReturn,2,false,5)>0);
            var dream = HandCard(s,"lowDream");
            dream.TemplateUid = "XQ041_qidizhimeng";
            Assert.IsTrue(new BotTactics(s,1,BotTactics.RadioSync).RadioMaterial(dream,BotTactics.RadioReturn,4)<0);
        }

        public void TestKeeperTrialPrefersSingleEyeAndAvoidsLethalLanding()
        {
            var s = SilverWindow();
            var target = s.Zones.Last();
            target.CurrentInvestigation = 1;
            target.CurrentStrength = 3;
            var sweep = HandCard(s,"sweep");
            sweep.TemplateUid = JzWmFixture.Load("JC","JC052_zhongyandeshikoudi").UID;
            var late = HandCard(s,"late");
            late.TemplateUid = JzWmFixture.Load("JC","JC094_weidadetingbabadi").UID;
            for (int i = 0; i < 7; i++) s.Zones[i].Zone = CardZone.AssetZone;
            for (int i = 0; i < 7; i++) s.Zones[i].TemplateUid = i < 4 ? sweep.TemplateUid : late.TemplateUid;
            s.Zones.First(x => x.Uid=="silver").TemplateUid = "JC119_shoumiren";
            s.CurrentPhase = (int)TurnManager.TurnPhase.PreCombat;
            var picks = new[] {late.Uid,sweep.Uid};
            var t = new BotTactics(s,1,BotTactics.KeeperTrial);
            Assert.AreEqual(late.Uid,new BotTactics(s,1,BotTactics.ModernBell).KeeperPick(picks,null,false));
            Assert.AreEqual(sweep.Uid,t.KeeperPick(picks,null,false));
            var body = JzWmFixture.Load("JC","JC094_weidadetingbabadi");
            Assert.IsTrue(t.KeeperLanding("area1",body)<0);
            s.CurrentPhase = (int)TurnManager.TurnPhase.CombatStrength;
            Assert.IsTrue(new BotTactics(s,1,BotTactics.KeeperTrial).KeeperLanding("area1",body)>=0);
        }

        public void TestMageTrialPaysForInvestigationBeforeFlipping()
        {
            var s = SilverWindow();
            var mage = s.Zones.First(c => c.Uid=="silver");
            mage.TemplateUid = JzWmFixture.Load("JC","JC004_lichangfashi").UID;
            mage.IsCovert = true;
            s.Zones[0].TemplateUid = s.Zones[1].TemplateUid = mage.TemplateUid;
            s.Zones.Last().CurrentInvestigation = 1;
            BotTactics Plan() => new BotTactics(s,1,BotTactics.MageTrial);
            s.CurrentPhase = (int)TurnManager.TurnPhase.ActionFirst;
            Assert.AreEqual(0,Plan().MageLane(mage,"area1",3));
            Assert.IsTrue(Plan().MageLane(mage,"area1",4)>=120);
            Assert.IsTrue(Plan().MageWindow(mage,false)==0);
            s.CurrentPhase = (int)TurnManager.TurnPhase.PreCombat;
            s.Players[0].AvailableMana = 4;
            Assert.IsTrue(Plan().MageWindow(mage,false)>0);
        }

        public void TestRadioTrialCanChainInCombatAndSkipsEscapingHosts()
        {
            var s = SilverWindow();
            s.CurrentPhase = (int)TurnManager.TurnPhase.PreCombat;
            s.FirstPlayerId = 1;
            var enemy = s.Zones.Last();
            enemy.TemplateUid = "JC042_morixintu";
            foreach (var id in new[] {"WM004_xiangweizhuanhuashi","WM095_wuyediantai","WM066_yuanchumuzhebeilasikesi"})
            {
                FieldCardOf(s,id,1);
                s.Zones.Last().TemplateUid=id;
            }
            var dream = HandCard(s,"dream");
            dream.TemplateUid="XQ041_qidizhimeng";
            var plan = new BotTactics(s,1,BotTactics.RadioTrial);
            Assert.IsTrue(plan.RadioCarrier(enemy.Uid,dream)<0);
            Assert.IsTrue(plan.RadioActivation("WM004_xiangweizhuanhuashi",BotTactics.RadioReturn,2,false,2)>0);
            Assert.IsTrue(plan.RadioActivation("WM004_xiangweizhuanhuashi",BotTactics.RadioReturn,2,false,1)==0);
        }

        public void TestKeeperSetupProtectsLastSweepAndRadioCanStageShepherd()
        {
            var s = SilverWindow();
            s.CurrentPhase = (int)TurnManager.TurnPhase.ActionFirst;
            var keeper = HandCard(s,"keeper");
            keeper.TemplateUid = "JC119_shoumiren";
            var sweep = HandCard(s,"sweep");
            sweep.TemplateUid = "JC052_zhongyandeshikoudi";
            var low = HandCard(s,"low");
            low.TemplateUid = "JC042_morixintu";
            var plan = new BotTactics(s,1,BotTactics.KeeperSetupTrial);
            Assert.IsTrue(plan.HoldKeeperCargo(sweep));
            Assert.IsTrue(plan.ModernAsset(sweep,new[] {keeper,sweep,low}) < plan.ModernAsset(low,new[] {keeper,sweep,low}));
            HandCard(s,"radio").TemplateUid = "WM095_wuyediantai";
            var shepherd = HandCard(s,"shepherd");
            shepherd.TemplateUid = "WM066_yuanchumuzhebeilasikesi";
            var t = new BotTactics(s,1,BotTactics.RadioSetupTrial);
            Assert.IsTrue(t.RadioCover(shepherd,1)>0);
            Assert.IsTrue(t.RadioPlay(shepherd)<0);
            Assert.IsTrue(new BotTactics(s,1,BotTactics.NightmareVersion).RadioPlay(shepherd)>0);
        }

        public void TestKeeperSealAndDeathRecheckLoyalty()
        {
            var s = SilverWindow();
            var keeper = s.Zones.First(c => c.Uid == "silver");
            keeper.TemplateUid = JzWmFixture.Load("JC", "JC119_shoumiren").UID;
            keeper.IsCovert = true;
            var low = HandCard(s, "low");
            low.TemplateUid = JzWmFixture.Load("JC", "JC042_morixintu").UID;
            s.Zones[0].TemplateUid = s.Zones[1].TemplateUid = low.TemplateUid;
            BotTactics Plan() => new BotTactics(s, 1, BotTactics.ModernBell);
            Assert.IsFalse(Plan().KeeperReady(keeper));
            Assert.IsTrue(Plan().KeeperPick(new[] { "low" }, null, false) == null);
            var cargo = HandCard(s, "cargo");
            cargo.TemplateUid = JzWmFixture.Load("JC", "JC045_zhongbaijisi").UID;
            s.CurrentPhase = (int)TurnManager.TurnPhase.ActionSecond;
            Assert.IsFalse(Plan().KeeperReady(keeper));
            s.CurrentPhase = (int)TurnManager.TurnPhase.CombatInvestigation;
            Assert.IsTrue(Plan().KeeperReady(keeper));
            Assert.AreEqual("cargo", Plan().KeeperPick(new[] { "low", "cargo" }, null, false));
            keeper.IsCovert = false;
            cargo.Zone = CardZone.SealedZone;
            cargo.IsSeal = true;
            cargo.SealedByUid = keeper.Uid;
            Assert.AreEqual(keeper.Uid, Plan().KeeperVictim());
            s.Zones[1].Zone = CardZone.Graveyard;
            Assert.IsTrue(Plan().KeeperPick(new[] { "cargo" }, null, true) == null);
        }

        public void TestKeeperDiscountNeedsActualRitualGap()
        {
            var s = SilverWindow();
            s.CurrentPhase = (int)TurnManager.TurnPhase.PreCombat;
            var ritual = HandCard(s, "ritual");
            ritual.TemplateUid = JzWmFixture.Load("JZ", "JZ054_atamasifengxianyishi").UID;
            s.Zones[0].TemplateUid = ritual.TemplateUid;
            s.Zones.First(c => c.Uid == "blade").CurrentInvestigation = 2;
            s.Players[0].AvailableMana = 1;
            var t = new BotTactics(s, 1, BotTactics.ModernBell);
            Assert.IsTrue(t.RitualDiscount(new[] { ritual }, _ => 2));
            Assert.IsFalse(t.RitualDiscount(new[] { ritual }, _ => 0));
        }

        public void TestThroneRampTargetCreatesEarlyRevealWindow()
        {
            var s = SilverWindow();
            s.CurrentPhase = (int)TurnManager.TurnPhase.ActionSecond;
            var bat = s.Zones.First(c => c.Uid == "silver");
            bat.TemplateUid = JzWmFixture.Load("JC", "JC030_juxingbianfu").UID;
            bat.IsCovert = true;
            s.Zones[0].TemplateUid = s.Zones[1].TemplateUid = "JC036_chuyong";
            var ramp = HandCard(s, "funds");
            ramp.Zone = CardZone.AttachedZone;
            ramp.ControllerId = 1;
            ramp.TemplateUid = JzWmFixture.Load("JC", "JC115_beiyongzijin").UID;
            s.Players[0].AvailableMana = 2;
            s.View.BasicPaidRevealQuotes[bat.Uid] = 3;
            s.View.ActivationAbilities.Add(new ActivationAbilitySnap { SourceUid = ramp.Uid,
                EffectId = BotTactics.Funds, Activatable = true });
            BotTactics Plan() => new BotTactics(s, 1, BotTactics.ThroneResponse);
            Assert.IsFalse(Plan().ThroneOpen(bat));
            s.Stack.Add(new StackEntrySnap { ControllerId = 2, Impact = StackImpact.Removal,
                Targets = { new StackTargetSnap { CardUid = ramp.Uid } } });
            Assert.IsFalse(new BotTactics(s, 1).ThroneOpen(bat));
            Assert.IsTrue(Plan().ThroneOpen(bat));
            Assert.IsTrue(Plan().FundThroneReveal(BotTactics.Funds));
        }

        public void TestThroneBatWaitsAndUsesQuotedManaBeforeInvestigation()
        {
            var s = SilverWindow();
            var bat = s.Zones.First(c => c.Uid == "silver");
            bat.TemplateUid = JzWmFixture.Load("JC", "JC030_juxingbianfu").UID;
            bat.IsCovert = true;
            s.Zones[0].TemplateUid = s.Zones[1].TemplateUid = "JC036_chuyong";
            s.Players[0].AvailableMana = 2;
            s.View.BasicPaidRevealQuotes[bat.Uid] = 3;
            var a = new ActivationAbilitySnap { SourceUid = "ramp", EffectId = BotTactics.Funds, Activatable = true };
            s.View.ActivationAbilities.Add(a);
            BotTactics Plan() => new BotTactics(s, 1);
            s.CurrentPhase = (int)TurnManager.TurnPhase.ActionSecond;
            Assert.AreEqual(2, Plan().ThroneReserve());
            Assert.IsFalse(Plan().ThroneOpen(bat));
            Assert.IsFalse(Plan().FundThroneReveal(a.EffectId));
            s.CurrentPhase = (int)TurnManager.TurnPhase.PreCombat;
            s.CombatAreaNo = 0;
            Assert.IsTrue(Plan().ThroneOpen(bat));
            Assert.IsTrue(Plan().FundThroneReveal(a.EffectId));
            a.EffectId = BotTactics.Crest;
            Assert.IsTrue(Plan().FundThroneReveal(a.EffectId));
            s.Players[0].AvailableMana = 3;
            Assert.IsFalse(Plan().FundThroneReveal(a.EffectId));
            s.AreaCards.Add(new ZoneCardRef { Uid = "area2", ZoneDetailId = "2" });
            bat.ZoneDetailId = "area2";
            Assert.IsFalse(Plan().ThroneOpen(bat));
            s.CurrentPhase = (int)TurnManager.TurnPhase.CombatPower;
            s.CombatAreaNo = 1;
            Assert.IsTrue(Plan().ThroneOpen(bat));
            s.CombatAreaNo = 2;
            Assert.IsFalse(Plan().ThroneOpen(bat));
        }

        public void TestBattleTransferBetweenResolvedAndPendingAreas()
        {
            var s = SilverWindow();
            var source = s.Zones.First(c => c.Uid == "silver");
            source.TemplateUid = "JC028_xianxuenupu";
            source.CurrentStrength = 1;
            source.CurrentPower = 0;
            s.AreaCards.Add(new ZoneCardRef { Uid = "area2", ZoneDetailId = "2" });
            FieldCardOf(s, "spirit", 1);
            var host = s.Zones.Last();
            host.TemplateUid = "JC031_huanlingshi";
            host.ZoneDetailId = "area2";
            int Transfer() => new BotTactics(s, 1).LaterBattleTransfer(source.Uid, host.Uid, 1);
            Assert.AreEqual(0, Transfer());
            s.CurrentPhase = (int)TurnManager.TurnPhase.CombatStrength;
            Assert.IsTrue(Transfer() > 0);
            host.IsTapped = true;
            Assert.AreEqual(0, Transfer());
            host.IsTapped = false;
            s.CombatAreaNo = 2;
            Assert.AreEqual(0, Transfer());
            s.CurrentPhase = (int)TurnManager.TurnPhase.CombatInvestigation;
            Assert.IsTrue(Transfer() > 0);
            host.CurrentStrength = 1;
            Assert.AreEqual(0, Transfer());
        }

        private static GameSnapshot SilverWindow()
        {
            var s = Snap(phase: TurnManager.TurnPhase.CombatInvestigation);
            s.CombatAreaNo = 1;
            s.View.ViewerPlayerId = 1;
            s.Players[0].VictoryThreshold = s.Players[1].VictoryThreshold = 8;
            s.AreaCards.Add(new ZoneCardRef { Uid = "area1", TemplateUid = "DQ001_chenmodefeixu", ZoneDetailId = "1" });
            for (int i = 0; i < 12; i++) HandCard(s, "d" + i).Zone = i < 3 ? CardZone.AssetZone : CardZone.Deck;
            FieldCardOf(s, "silver", 1, defense: 2);
            var silver = s.Zones.Last();
            silver.TemplateUid = "XG001_yinyaotanqiuzhe";
            silver.OwnerId = silver.CurrentPower = 1;
            s.Zones[0].TemplateUid = "JC078_guangnengdun";
            s.Zones[1].TemplateUid = "JC006_nizhuanyijiezhimen";
            FieldCardOf(s, "blade", 2);
            return s;
        }

        public void TestPeaceTimingKeepsUrgentResponsesAndChecksTheSameArea()
        {
            var s = SilverWindow();
            s.CurrentPhase = (int)TurnManager.TurnPhase.ActionSecond;
            var silver = s.Zones.First(c => c.Uid == "silver");
            silver.IsCovert = true;
            var blade = s.Zones.Last();
            blade.TemplateUid = "JC042_morixintu";
            blade.CurrentStrength = 1;
            HandCard(s, "peace").TemplateUid = "BQ073_anning";
            bool Wait() => new BotTactics(s, 1, "yellow-white-spells").WaitForPeace("peace", "blade");
            s.PassedSeatsMask = 2;
            Assert.IsTrue(Wait());
            FieldCardOf(s, "other", 1);
            var other = s.Zones.Last();
            other.ZoneDetailId = "area2";
            Assert.IsTrue(Wait());
            other.ZoneDetailId = silver.ZoneDetailId;
            Assert.IsFalse(Wait());
            s.PassedSeatsMask = 0;
            Assert.IsTrue(Wait());
            s.Stack.Add(new StackEntrySnap { ControllerId = 2, SourceUid = "discard", P1PendingDiscard = 1 });
            Assert.IsFalse(Wait());
            s.Stack.Clear();
            s.CurrentPhase = (int)TurnManager.TurnPhase.ActionFirst;
            Assert.IsTrue(Wait());
            s.Players[0].TemporaryMana = 2;
            Assert.IsFalse(Wait());
        }

        public void TestPeaceWaitsForArrivalAndIgnoresBladesAgainstCovertOnly()
        {
            var s = SilverWindow();
            s.CurrentPhase = (int)TurnManager.TurnPhase.ActionSecond;
            s.Players[0].EstablishAssetCount = 0;
            var silver = s.Zones.First(c => c.Uid == "silver");
            var blade = s.Zones.Last();
            blade.TemplateUid = "JC042_morixintu";
            blade.CurrentStrength = 1;
            var peace = JzWmFixture.Load("BQ", "BQ073_anning");
            HandCard(s, "peace").TemplateUid = peace.UID;
            var row = new PlayTargetSnap { SourceUid = "peace", TargetUids = { "blade" } };
            s.View.PlayTargets.Add(row);
            BotBrain.PlannedAction Pick() => BotBrain.DecideAction(s, 1,
                playTargetOf: _ => BotPlayProfile.Describe(peace),
                context: new BotBrain.ActionContext { Archetype = "yellow-white-spells",
                    PlanCurve = true, PlanOptions = BotCurvePlanner.Options("spell-force-window"),
                    TemplateOf = uid => uid == "peace" ? peace : null, PlayCost = _ => 2 }).Value;
            s.PassedSeatsMask = 2;
            silver.IsCovert = true;
            Assert.AreEqual(PlayerIntent.Kind.Pass, Pick().Kind);
            silver.IsCovert = false;
            Assert.AreEqual("play:peace@blade", Pick().Key);
            s.Stack.Add(new StackEntrySnap { IsCard = true, ControllerId = 2, SourceUid = "herald",
                SourceTemplateUid = "JC044_zainanshizhe" });
            Assert.AreEqual(PlayerIntent.Kind.Pass, Pick().Kind);
            s.Stack.Clear();
            FieldCardOf(s, "herald", 2);
            var herald = s.Zones.Last();
            herald.TemplateUid = "JC044_zainanshizhe";
            herald.CurrentInvestigation = herald.CurrentStrength = herald.CurrentPower = 1;
            row.TargetUids.Add("herald");
            s.PassedSeatsMask = 2;
            Assert.AreEqual("play:peace@herald", Pick().Key);
            s.FirstPlayerId = 2;
            s.PassedSeatsMask = 0;
            Assert.AreEqual("play:peace@herald", Pick().Key);
        }

        public void TestSpellCurseSkipsFriendlyTargetsButKeepsEnemyAssets()
        {
            var s = SilverWindow();
            s.CurrentPhase = (int)TurnManager.TurnPhase.ActionFirst;
            s.Players[0].EstablishAssetCount = 0;
            var curse = JzWmFixture.Load("XG", "XG003_aliadeniedemozhou");
            HandCard(s, "curse").TemplateUid = curse.UID;
            var row = new PlayTargetSnap { SourceUid = "curse", TargetUids = { "silver", "d0" } };
            s.View.PlayTargets.Add(row);
            BotBrain.PlannedAction Pick() => BotBrain.DecideAction(s, 1,
                playTargetOf: _ => BotPlayProfile.Describe(curse),
                context: new BotBrain.ActionContext { Archetype = "yellow-white-spells",
                    TemplateOf = uid => uid == "curse" ? curse : null, PlayCost = _ => 3 }).Value;
            Assert.AreEqual(PlayerIntent.Kind.Pass, Pick().Kind);
            var rival = HandCard(s, "rival", 2);
            rival.Zone = CardZone.AssetZone;
            rival.ControllerId = 2;
            rival.TemplateUid = "JC017_chuzhoushi";
            row.TargetUids.Add("rival");
            Assert.AreEqual("play:curse@rival", Pick().Key);
        }

        public void TestSilverKeepsLastShieldAgainstPossibleSecondBlade()
        {
            var s = SilverWindow();
            s.CurrentPhase = (int)TurnManager.TurnPhase.ActionFirst;
            var blade = s.Zones.Last();
            blade.CurrentStrength = 1;
            HandCard(s, "unknown", 2).IsHidden = true;
            var shield = HandCard(s, "shield");
            shield.TemplateUid = "JC078_guangnengdun";
            var spare = HandCard(s, "spare");
            spare.TemplateUid = "XG006_cioushicanpianyiwu";
            BotTactics Plan() => new(s, 1, "yellow-white-spells");
            int Penalty(int assets) => Plan().SilverAssetPenalty(shield,
                new List<ZoneCardRef> { shield, spare }, assets, _ => true);
            Assert.AreEqual(0, Penalty(3));
            spare.TemplateUid = "LC011_huangyezhanglao";
            Assert.IsTrue(Penalty(3) > 0);
            Assert.AreEqual(0, Penalty(2));
            Assert.AreEqual(1, Plan().SilverProtection(_ => 1).Cost);
            Assert.AreEqual(0, Plan().ShieldFloor("shield", _ => 1));
            s.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = "shield", TargetUids = { "silver" } });
            Assert.AreEqual(1, Plan().ShieldFloor("shield", _ => 1));
            Assert.AreEqual(0, Plan().ShieldFloor("shield", _ => 0));
            Assert.AreEqual(0d, Plan().Shield("silver"));
            spare.TemplateUid = shield.TemplateUid;
            Assert.AreEqual(0, Penalty(3));
            spare.TemplateUid = "LC011_huangyezhanglao";
            blade.IsTapped = true;
            Assert.AreEqual(0, Penalty(3));
        }

        public void TestSilverImmediateRevealNeedsFuelAndSpareMana()
        {
            var s = SilverWindow();
            s.CurrentPhase = (int)TurnManager.TurnPhase.ActionFirst;
            bool Reveal(int mana) => new BotArchetypePolicy(s, 1, "yellow-white-spells")
                .WouldRevealSilverNow(mana, 3);
            Assert.IsTrue(!Reveal(4));
            HandCard(s, "anchor").TemplateUid = "BQ009_jingshenmaodian";
            Assert.IsTrue(Reveal(4) && !Reveal(3));
            s.CurrentPhase = (int)TurnManager.TurnPhase.PreCombat;
            Assert.IsTrue(!Reveal(4));
        }

        public void TestSpellTrialsValueVisibleContestsOnly()
        {
            var s = SilverWindow();
            s.CurrentPhase = (int)TurnManager.TurnPhase.ActionFirst;
            var foe = s.Zones.Last();
            foe.TemplateUid = "WM015_shentanleimengdehamite";
            foe.CurrentStrength = 1;
            FieldCardOf(s, "second", 2);
            s.Zones.Last().CurrentStrength = 1;
            BotTactics Plan() => new(s, 1, "yellow-white-spells");
            Assert.IsTrue(Plan().PeaceInvestigation("blade") > 0);
            Assert.IsTrue(Plan().ElderLanding("area1") > 0);
            foe.CurrentStrength = 2;
            Assert.AreEqual(0, Plan().ElderLanding("area1"));
            foe.IsHidden = foe.IsCovert = true;
            Assert.AreEqual(0, Plan().PeaceInvestigation("blade"));
            Assert.IsTrue(!Plan().BladePressure());
        }

        public void TestSilverPlacementValuesContestedPowerAndAffordableProtection()
        {
            var s = SilverWindow();
            s.CurrentPhase = (int)TurnManager.TurnPhase.ActionFirst;
            var silver = s.Zones.First(c => c.Uid == "silver");
            silver.Zone = CardZone.Hand;
            silver.ZoneOwnerId = 1;
            silver.ZoneDetailId = null;
            var foe = s.Zones.Last();
            int Value(int spare) => new BotTactics(s, 1, "yellow-white-spells")
                .SilverPlacement(silver, "area1", 1, false, spare);
            int empty = Value(0);
            foe.CurrentPower = 2;
            foe.CurrentStrength = 1;
            Assert.IsTrue(Value(0) > empty);
            foe.CurrentStrength = 2;
            HandCard(s, "shield").TemplateUid = "JC078_guangnengdun";
            s.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = "shield" });
            Assert.IsTrue(Value(0) < empty && Value(1) > empty);
            s.View.PlayTargets.Last().NormalPlayBlocked = true;
            Assert.AreEqual(Value(0), Value(1));
        }

        public void TestSilverShieldWaitsForLocalLethalOrStackHit()
        {
            var s = SilverWindow();
            double Shield() => new BotTactics(s, 1, "yellow-white-spells").Shield("silver");
            s.Zones.Last().CurrentStrength = 1;
            Assert.AreEqual(0d, Shield());
            s.Zones.Last().CurrentStrength = 2;
            Assert.IsTrue(Shield() > 0);
            s.CurrentPhase = (int)TurnManager.TurnPhase.PreCombat;
            Assert.AreEqual(0d, Shield());
            s.Stack.Add(BoardChange(ActionVerb.DealDamage, "silver"));
            s.Stack.Last().FixedTargetDamage = 2;
            Assert.IsTrue(Shield() > 0);
        }

        public void TestSilverRescueUsesLegalTargetsAndPrefersShield()
        {
            var s = SilverWindow();
            s.Zones.Last().CurrentStrength = 2;
            var gate = JzWmFixture.Load("JC", "JC006_nizhuanyijiezhimen");
            var shield = JzWmFixture.Load("JC", "JC078_guangnengdun");
            HandCard(s, "gate").TemplateUid = gate.UID;
            s.View.QuickPlayUids.Add("gate");
            PlayerCardData Data(string uid) => uid == "gate" ? gate : uid == "shield" ? shield : null;
            BotBrain.PlannedAction Pick() => BotBrain.DecideAction(s, 1,
                playTargetOf: uid => BotPlayProfile.Describe(Data(uid)),
                context: new BotBrain.ActionContext { Archetype = "yellow-white-spells",
                    TemplateOf = Data, PlayCost = uid => Data(uid)?.Cost }).Value;
            s.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = "gate", TargetUids = { "silver" } });
            Assert.AreEqual("play:gate@silver", Pick().Key);
            HandCard(s, "shield").TemplateUid = shield.UID;
            s.View.QuickPlayUids.Add("shield");
            s.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = "shield", TargetUids = { "silver" } });
            Assert.AreEqual("play:shield@silver", Pick().Key);
            s.CurrentPhase = (int)TurnManager.TurnPhase.PreCombat;
            Assert.AreEqual(PlayerIntent.Kind.Pass, Pick().Kind);
        }

        public void TestForceFieldWaitsForRelevantLocalContest()
        {
            var s = SilverWindow();
            var blade = s.Zones.Last();
            blade.CurrentStrength = 2;
            int Value() => new BotTactics(s, 1, "yellow-white-spells").ForceFieldValue("blade", 2);
            s.CurrentPhase = (int)TurnManager.TurnPhase.ActionFirst;
            Assert.AreEqual(0, Value());
            s.CurrentPhase = (int)TurnManager.TurnPhase.PreCombat;
            Assert.AreEqual(0, Value());
            blade.CurrentInvestigation = 1;
            Assert.IsTrue(Value() > 0);
            s.CurrentPhase = (int)TurnManager.TurnPhase.CombatInvestigation;
            Assert.IsTrue(Value() > 0);
            s.CurrentPhase = (int)TurnManager.TurnPhase.CombatStrength;
            Assert.AreEqual(0, Value());
            blade.CurrentPower = 1;
            Assert.IsTrue(Value() > 0);
            blade.IsTapped = true;
            Assert.AreEqual(0, Value());
            blade.IsTapped = false;
            s.CurrentPhase = (int)TurnManager.TurnPhase.CombatPower;
            Assert.AreEqual(0, Value());
        }

        public void TestForceFieldArsonistMustActuallyClosePaymentWindow()
        {
            var s = SilverWindow();
            s.CurrentPhase = (int)TurnManager.TurnPhase.ActionFirst;
            s.Zones.Last().CurrentStrength = 2;
            s.Players[0].AvailableMana = 0;
            void AddRelic(string uid) => s.Zones.Add(new ZoneCardRef { Uid = uid, ControllerId = 1, ZoneOwnerId = 1,
                Zone = CardZone.AttachedZone, TemplateUid = "XG006_cioushicanpianyiwu", RememberedMagicDomain = MagicDomain.Mind });
            AddRelic("r1");
            AddRelic("r2");
            var trigger = new StackEntrySnap { OwnerId = 2, EffectId = "JC043_1_DestroyAttachmentOnCouncilOrArea",
                Targets = new List<StackTargetSnap> { new StackTargetSnap { CardUid = "other" } } };
            s.Stack.Add(trigger);
            int Tap() => new BotTactics(s, 1, "yellow-white-spells").ForceFieldValue("blade", 0);
            Assert.AreEqual(0, Tap());
            trigger.Targets[0].CardUid = "r1";
            Assert.IsTrue(Tap() > 0);
            var tap = JzWmFixture.Load("XQ", "XQ003_lichangshufu");
            HandCard(s, "field").TemplateUid = tap.UID;
            s.View.QuickPlayUids.Add("field");
            s.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = "field", TargetUids = { "blade" } });
            var context = new BotBrain.ActionContext { Archetype = "yellow-white-spells",
                TemplateOf = uid => uid == "field" ? tap : null, PlayCost = _ => 0 };
            string Decide() => BotBrain.DecideAction(s, 1,
                playTargetOf: _ => BotPlayProfile.Describe(tap), context: context)?.Key;
            Assert.AreEqual("play:field@blade", Decide());
            s.Players[0].AvailableMana = 1;
            Assert.AreEqual(0, Tap());
            Assert.IsTrue(Decide() != "play:field@blade");
            s.Players[0].AvailableMana = 0;
            AddRelic("r3");
            Assert.AreEqual(0, Tap());
            Assert.IsTrue(Decide() != "play:field@blade");
        }

        public void TestSilverTapSpellsAndMazeUseProjectedTargets()
        {
            var s = SilverWindow();
            s.CurrentPhase = (int)TurnManager.TurnPhase.CombatStrength;
            s.AreaMarks.Add(new AreaMarkSnap { AreaUid = "area1", P1 = 3 });
            var tap = JzWmFixture.Load("XQ", "XQ003_lichangshufu");
            HandCard(s, "tap").TemplateUid = tap.UID;
            s.View.QuickPlayUids.Add("tap");
            s.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = "tap", TargetUids = { "silver" } });
            var context = new BotBrain.ActionContext { Archetype = "yellow-white-spells",
                TemplateOf = uid => uid == "tap" ? tap : null, PlayCost = _ => 2 };
            Assert.AreEqual("play:tap@silver", BotBrain.DecideAction(s, 1,
                playTargetOf: _ => BotPlayProfile.Describe(tap), context: context).Value.Key);
            s.Zones.RemoveAt(s.Zones.Count - 1);
            s.View.QuickPlayUids.Clear();
            s.View.PlayTargets.Clear();
            FieldCardOf(s, "maze", 1);
            s.Zones.Last().TemplateUid = "BQ005_duozhongmengjingmigong";
            const string effect = "BQ005_3_QuickTapAnyPermanent";
            AddAbility(s, "maze", effect, needsSelection: true);
            s.View.AbilityTargets.Add(new AbilityTargetSnap { SourceUid = "maze", EffectId = effect, TargetUids = { "silver" } });
            Assert.AreEqual("act:maze:" + effect + "@silver", BotBrain.DecideAction(s, 1, context: context).Value.Key);
        }

        public void TestSilverGateOnlyForLethalLoss()
        {
            var s = SilverWindow();
            var blade = s.Zones.Last();
            var gate = HandCard(s, "gate");
            gate.TemplateUid = "JC006_nizhuanyijiezhimen";
            int Save() => new BotTactics(s, 1, "yellow-white-spells").SaveSilver(gate, "silver", 2, null);
            blade.CurrentStrength = 1;
            Assert.AreEqual(0, Save());
            blade.CurrentStrength = 2;
            Assert.IsTrue(Save() > 0);
            blade.CurrentStrength = 0;
            s.Stack.Add(BoardChange(ActionVerb.Destroy, "silver"));
            Assert.IsTrue(Save() > 0);
            s.Stack.Add(BoardChange(ActionVerb.Bounce, "silver"));
            Assert.AreEqual(0, Save());
        }

        public void TestDistrictDefenseMeasuresOnePowerAndLossOnReveal()
        {
            var s = SilverWindow();
            s.CurrentPhase = (int)TurnManager.TurnPhase.ActionSecond;
            s.FirstPlayerId = 2;
            s.Players[1].ScoreTotal = 6;
            s.AreaMarks.Add(new AreaMarkSnap { AreaUid = "area1", P2 = 3 });
            var enemy = s.Zones.Last();
            enemy.CurrentPower = 2;
            var plan = new BotTactics(s, 1);
            Assert.IsTrue(plan.DefenseSwing("area1", 1) > 100);
            Assert.AreEqual(0, plan.DefenseSwing("other", 1));
            enemy.CurrentPower = 1;
            Assert.IsTrue(new BotTactics(s, 1).DefenseSwing("area1", -1) < -100);
            enemy.CurrentPower = 4;
            Assert.AreEqual(0, new BotTactics(s, 1).DefenseSwing("area1", 1));
        }

        public void TestDistrictDefenseDoesNotGiveUpCovertPowerOnStack()
        {
            var s = SilverWindow();
            s.CurrentPhase = (int)TurnManager.TurnPhase.ActionSecond;
            s.FirstPlayerId = 2;
            s.Players[1].ScoreTotal = 6;
            s.AreaMarks.Add(new AreaMarkSnap { AreaUid = "area1", P2 = 3 });
            s.Zones.First(c => c.Uid == "silver").IsCovert = true;
            s.Zones.Last().CurrentPower = 1;
            s.Stack.Add(new StackEntrySnap { OwnerId = 1 });
            var plan = new BotTactics(s, 1);
            Assert.AreEqual(0, plan.DefenseSwing("area1", -1));
            Assert.IsTrue(plan.DefenseReveal("area1", -1, -1) < -100);
            Assert.AreEqual(0, plan.DefenseReveal("area1", 0, 1));
            s.Stack[0].WonAreaUid = "area1";
            Assert.AreEqual(0, new BotTactics(s, 1).DefenseReveal("area1", -1, -1));
        }

        public void TestDistrictDefenseCountsNextDistrictAfterConcession()
        {
            var s = SilverWindow();
            s.CurrentPhase = (int)TurnManager.TurnPhase.ActionSecond;
            s.Zones.Last().CurrentPower = 6;
            s.AreaCards.Add(new ZoneCardRef { Uid = "area2", TemplateUid = "DQ001_chenmodefeixu", ZoneDetailId = "2" });
            FieldCardOf(s, "second", 2);
            s.Zones.Last().ZoneDetailId = "area2";
            s.Zones.Last().CurrentPower = 2;
            var plan = new BotTactics(s, 1);
            Assert.IsTrue(plan.DefenseSwing("area2", 1) is > 0 and < 100);
            s.CurrentPhase = (int)TurnManager.TurnPhase.CombatPower;
            s.CombatAreaNo = 2;
            Assert.AreEqual(0, new BotTactics(s, 1).DefenseSwing("area2", 1));
        }

        public void TestSilverConcessionCountsOtherDistrictsAndPublicPoints()
        {
            var s = SilverWindow();
            s.CurrentPhase = (int)TurnManager.TurnPhase.ActionSecond;
            var blade = s.Zones.Last();
            blade.CurrentPower = 2;
            blade.CurrentInvestigation = 1;
            s.AreaMarks.Add(new AreaMarkSnap { AreaUid = "area1", P2 = 3 });
            s.AreaCards.Add(new ZoneCardRef { Uid = "area2", TemplateUid = "DQ001_chenmodefeixu", ZoneDetailId = "2" });
            BotTactics Plan() => new BotTactics(s, 1, "yellow-white-spells");
            Assert.IsTrue(Plan().SilverConcession().Value > 0);
            s.Players[1].ScoreTotal = 3;
            Assert.IsFalse(Plan().SilverConcession().Race);
            blade.TemplateUid = "JC079_child";
            Assert.IsTrue(Plan().SilverConcession().Race);
            blade.TemplateUid = null;
            s.Players[1].ScoreTotal = 0;
            FieldCardOf(s, "other", 2);
            s.Zones.Last().ZoneDetailId = "area2";
            s.Zones.Last().CurrentPower = 4;
            Assert.IsTrue(Plan().SilverConcession().Race);
            Assert.AreEqual(0, Plan().SilverConcession().Value);
        }

        public void TestSilverConcessionRespectsWulingyuanThreshold()
        {
            var s = SilverWindow();
            s.CurrentPhase = (int)TurnManager.TurnPhase.ActionSecond;
            s.AreaCards[0].TemplateUid = "DQ012_wulingyuan";
            s.Zones.Last().CurrentPower = 9;
            s.Players[1].ScoreTotal = 6;
            Assert.IsTrue(new BotTactics(s, 1, "yellow-white-spells").SilverConcession().Race);
        }

        public void TestSilverPlacementSpreadsKeysAndPreservesWinningClaim()
        {
            var s = SilverWindow();
            s.CurrentPhase = (int)TurnManager.TurnPhase.ActionSecond;
            var blade = s.Zones.Last();
            blade.CurrentStrength = 3;
            int Lane() => new BotTactics(s, 1, "yellow-white-spells").SilverDevelopment(
                "area1", false, false, 0, null, BotPlanOptions.SilverLane);
            Assert.IsTrue(Lane() < -100);
            s.AreaMarks.Add(new AreaMarkSnap { AreaUid = "area1", P1 = 2 });
            s.Players[0].VictoryThreshold = 4;
            Assert.AreEqual(0, Lane());
            Assert.AreEqual(BotPlanOptions.RelicPair | BotPlanOptions.SilverBudget | BotPlanOptions.SilverBackup,
                BotCurvePlanner.Options("spell-silver-base"));
            Assert.AreEqual(BotPlanOptions.SilverBase | BotPlanOptions.SilverDevelopment,
                BotCurvePlanner.Options("spell-silver-space"));
        }

        public void TestSilverEntryCanSpendLastManaBeforeFreeSpell()
        {
            var s = SilverWindow();
            s.CurrentPhase = (int)TurnManager.TurnPhase.ActionSecond;
            s.Zones.First(c => c.Uid == "silver").IsCovert = true;
            int Entry(int cost) => new BotTactics(s, 1, "yellow-white-spells").SilverDevelopment(
                "area1", false, true, 0, _ => cost, BotPlanOptions.SilverEntry);
            Assert.AreEqual(0, Entry(0));
            HandCard(s, "fuel").TemplateUid = "BQ010_duxinshu";
            Assert.IsTrue(Entry(0) > 0);
            Assert.AreEqual(0, Entry(1));
            s.Zones.First(c => c.Uid == "blade").CurrentStrength = 3;
            Assert.AreEqual(0, Entry(0));
        }

        public void TestSilverTrialsProtectPeaceOnlyWithVisibleBladeAndAlternative()
        {
            var s = SilverWindow();
            var blade = s.Zones.Last();
            var peace = HandCard(s, "peace");
            peace.TemplateUid = "BQ073_anning";
            var spare = HandCard(s, "extra");
            spare.TemplateUid = "JC005_liejieshu";
            int Value(bool legal = true) => new BotTactics(s, 1, "yellow-white-spells")
                .SilverSetupAsset(peace, new[] { peace, spare }, _ => legal, BotPlanOptions.PeaceAsset);
            Assert.AreEqual(0, Value());
            blade.CurrentStrength = 2;
            Assert.IsTrue(Value() > 0);
            Assert.AreEqual(0, Value(false));
            blade.IsCovert = true;
            Assert.AreEqual(0, Value());
            blade.IsCovert = false;
            spare.TemplateUid = peace.TemplateUid;
            Assert.AreEqual(0, Value());
        }

        public void TestMobileThreatUsesVisibleUprightRemainingMovesOnly()
        {
            var s = SilverWindow();
            s.CurrentPhase = (int)TurnManager.TurnPhase.ActionSecond;
            var rider = s.Zones.Last();
            rider.TemplateUid = "JC014_gongluqishi";
            rider.ZoneDetailId = "area2";
            rider.CurrentStrength = 2;
            s.AreaCards.Add(new ZoneCardRef { Uid = "area2", ZoneDetailId = "2" });
            int Risk() => new BotTactics(s, 1).ManeuverRisk("area1");
            Assert.AreEqual(2, Risk());
            rider.IsCovert = true;
            Assert.AreEqual(0, Risk());
            rider.IsCovert = false;
            rider.IsTapped = true;
            Assert.AreEqual(0, Risk());
            rider.IsTapped = false;
            s.CurrentPhase = (int)TurnManager.TurnPhase.PreCombat;
            Assert.AreEqual(0, Risk());
            s.Stack.Add(new StackEntrySnap { OwnerId = 2, SourceUid = rider.Uid, EffectId = "JC014_3_Maneuver",
                Targets = new List<StackTargetSnap> { new StackTargetSnap { AreaUid = "area1", Kind = 1 } } });
            Assert.AreEqual(2, Risk());
            s.Stack.Clear();
            rider.ZoneDetailId = "area1";
            Assert.AreEqual(2, Risk());
            s.CurrentPhase = (int)TurnManager.TurnPhase.CombatStrength;
            Assert.AreEqual(0, Risk());
        }

        public void TestSilverTrialsReachDecisionAfterCurveScoringIsDisabled()
        {
            var s = SilverWindow();
            s.TurnCount = 5;
            s.CurrentPhase = (int)TurnManager.TurnPhase.ActionFirst;
            s.Players[0].AvailableMana = 4;
            s.Zones.First(c => c.Uid == "silver").IsCovert = true;
            var rider = s.Zones.Last();
            rider.TemplateUid = "JC014_gongluqishi";
            rider.CurrentStrength = 2;
            s.View.PayableRevealUids = new() { "silver" };
            var silver = JzWmFixture.Load("XG", "XG001_yinyaotanqiuzhe");
            var response = HandCard(s, "response");
            response.TemplateUid = "JC078_guangnengdun";
            string Choose(string strategy) => BotBrain.DecideAction(s, 1,
                context: new BotBrain.ActionContext
                {
                    Archetype = "yellow-white-spells", PlanCurve = true,
                    PlanOptions = BotCurvePlanner.Options(strategy),
                    Survival = BotCurvePlanner.SurvivalOptions(strategy),
                    TemplateOf = uid => uid == "silver" ? silver : null,
                    CanEstablish = _ => false, RevealCost = _ => 3, PlayCost = _ => 1
                })?.Key;
            Assert.IsTrue(Choose("spell-force-window") != "reveal:silver");
            Assert.AreEqual("reveal:silver", Choose("spell-shield-start"));
            s.Players[0].AvailableMana = 3;
            Assert.IsTrue(Choose("spell-shield-start") != "reveal:silver");
            response.TemplateUid = "BQ073_anning";
            Assert.IsTrue(Choose("spell-peace-end") != "reveal:silver");
            s.CurrentPhase = (int)TurnManager.TurnPhase.EndCleanup;
            Assert.IsTrue(Choose("spell-force-window") != "reveal:silver");
            Assert.AreEqual("reveal:silver", Choose("spell-peace-end"));
            s.View.PaidRevealBlockedUids = new() { "silver" };
            Assert.IsTrue(Choose("spell-peace-end") != "reveal:silver");
        }

        public void TestSilverShieldAndPeaceHaveSeparateWindows()
        {
            var s = SilverWindow();
            s.CurrentPhase = (int)TurnManager.TurnPhase.ActionFirst;
            var key = s.Zones.First(c => c.Uid == "silver");
            key.IsCovert = true;
            s.Zones.Last().TemplateUid = "JC014_gongluqishi";
            s.Zones.Last().CurrentStrength = 2;
            HandCard(s, "shield").TemplateUid = "JC078_guangnengdun";
            HandCard(s, "peace").TemplateUid = "BQ073_anning";
            BotTactics Plan(string name) => new BotTactics(s, 1, "yellow-white-spells")
                { Survival = BotCurvePlanner.SurvivalOptions(name) };
            Assert.IsFalse(Plan("spell-force-window").ShieldStart("area1", 1, _ => 1));
            Assert.IsTrue(Plan("spell-shield-start").ShieldStart("area1", 1, _ => 1));
            Assert.IsFalse(Plan("spell-shield-start").ShieldStart("area1", 0, _ => 1));
            Assert.IsFalse(Plan("spell-shield-start").PeaceSetup(key));
            Assert.IsTrue(Plan("spell-peace-end").PeaceSetup(key));
            s.CurrentPhase = (int)TurnManager.TurnPhase.EndCleanup;
            Assert.IsTrue(Plan("spell-survival").PeaceSetup(key));
            Assert.IsFalse(Plan("spell-survival").ShieldStart("area1", 1, _ => 1));
        }

        public void TestFlickerDoesNotBreakOwnGate()
        {
            var s = SilverWindow();
            var gate = new StackEntrySnap { OwnerId = 1, SourceTemplateUid = "JC006_nizhuanyijiezhimen",
                Targets = new List<StackTargetSnap> { new StackTargetSnap { CardUid = "silver" } } };
            s.Stack.Add(gate);
            bool Hold() => new BotTactics(s, 1).PendingFriendlyGate("silver");
            Assert.IsTrue(Hold());
            gate.OwnerId = 2;
            Assert.IsFalse(Hold());
            gate.OwnerId = 1;
            gate.Targets[0].CardUid = "blade";
            Assert.IsFalse(Hold());
        }

        public void TestSilverTrialsReserveShieldBeforeReveal()
        {
            var s = SilverWindow();
            s.CurrentPhase = (int)TurnManager.TurnPhase.ActionSecond;
            var key = s.Zones.First(c => c.Uid == "silver");
            key.IsCovert = true;
            s.Zones.Last().CurrentStrength = 3;
            BotTactics Plan() => new BotTactics(s, 1, "yellow-white-spells");
            Assert.IsTrue(Plan().WaitForSilverCover(key, 0, null));
            HandCard(s, "shield").TemplateUid = "JC078_guangnengdun";
            Assert.AreEqual(1, Plan().SeekerShieldCost("silver", 1, _ => 1));
            Assert.IsFalse(Plan().WaitForSilverCover(key, 1, _ => 1));
            Assert.IsTrue(Plan().WaitForSilverCover(key, 0, _ => 1));
        }

        public void TestSilverTrialsRetainBackupOnlyForNonLethalClaim()
        {
            var s = SilverWindow();
            var key = HandCard(s, "backup");
            key.TemplateUid = "XG001_yinyaotanqiuzhe";
            var spare = HandCard(s, "other");
            spare.TemplateUid = "BQ009_jingshenmaodian";
            int Value() => new BotTactics(s, 1, "yellow-white-spells")
                .SilverSetupAsset(key, new[] { key, spare }, _ => true, BotPlanOptions.SilverBackup);
            Assert.AreEqual(0, Value());
            s.AreaMarks.Add(new AreaMarkSnap { AreaUid = "area1", P1 = 3 });
            Assert.IsTrue(Value() > 0);
            s.Players[0].VictoryThreshold = 4;
            Assert.AreEqual(0, Value());
            Assert.AreEqual(BotPlanOptions.RelicPair | BotPlanOptions.SilverTrials,
                BotCurvePlanner.Options("spell-silver-all"));
        }

        public void TestSilverTapOnlyDelaysNonWinningSafeClaim()
        {
            var s = SilverWindow();
            s.CurrentPhase = (int)TurnManager.TurnPhase.CombatStrength;
            var blade = s.Zones.Last();
            var tap = HandCard(s, "tap");
            tap.TemplateUid = "XQ003_lichangshufu";
            int Save() => new BotTactics(s, 1, "yellow-white-spells").SaveSilver(tap, "silver", 2, null);
            Assert.AreEqual(0, Save());
            s.AreaMarks.Add(new AreaMarkSnap { AreaUid = "area1", P1 = 3 });
            Assert.IsTrue(Save() > 0);
            tap.TemplateUid = "BQ005_duozhongmengjingmigong";
            Assert.IsTrue(Save() > 0);
            blade.CurrentStrength = 1;
            Assert.AreEqual(0, Save());
            blade.CurrentStrength = 0;
            s.Players[0].VictoryThreshold = 4;
            Assert.AreEqual(0, Save());
        }

        public void TestSpellSilverAvoidsRegionsThatWillCloseBeforeReveal()
        {
            var snap = Snap();
            snap.Players[0].VictoryThreshold = 8;
            snap.Players[1].VictoryThreshold = 8;
            snap.AreaCards.Add(new ZoneCardRef { Uid = "area1", TemplateUid = "DQ001_chenmodefeixu", ZoneDetailId = "1" });
            snap.AreaMarks.Add(new AreaMarkSnap { AreaUid = "area1", P1 = 2 });
            for (int i = 0; i < 10; i++) snap.Zones.Add(new ZoneCardRef { ZoneOwnerId = 1, Zone = CardZone.Deck, Uid = "d" + i });
            var silver = HandCard(snap, "silver");
            silver.TemplateUid = "XG001_yinyaotanqiuzhe";
            int Placement() => new BotTactics(snap, 1, "yellow-white-spells").SilverPlacement(silver, "area1", 1, true);
            int closing = Placement();
            snap.AreaMarks.Clear();
            Assert.IsTrue(closing < Placement());
        }

        public void TestSpellSilverWaitsForEndEvenWithoutCheapSpell()
        {
            var snap = Snap();
            snap.TurnCount = 3;
            var silver = HandCard(snap, "silver");
            silver.TemplateUid = "XG001_yinyaotanqiuzhe";
            silver.Zone = CardZone.AreaZone;
            silver.IsCovert = true;
            for (int i = 0; i < 5; i++) snap.Zones.Add(new ZoneCardRef { ZoneOwnerId = 1, Zone = CardZone.Deck, Uid = "d" + i });
            var plan = new BotArchetypePolicy(snap, 1, "yellow-white-spells");
            snap.CurrentPhase = (int)TurnManager.TurnPhase.CombatStrength;
            Assert.AreEqual(BotArchetypePolicy.Hold, plan.RevealBonus(silver));
            snap.CurrentPhase = (int)TurnManager.TurnPhase.EndCleanup;
            Assert.IsTrue(plan.RevealBonus(silver) > 0);
        }

        public void TestSpellStorageRecoveryRequiresPayloadAndPrefersReplacement()
        {
            var snap = Snap();
            var store = HandCard(snap, "storage");
            store.TemplateUid = "WM055_walundingdechucunka";
            store.Zone = CardZone.AttachedZone;
            store.ControllerId = 1;
            var next = HandCard(snap, "next");
            next.TemplateUid = store.TemplateUid;
            BotArchetypePolicy Plan() => new BotArchetypePolicy(snap, 1, "yellow-white-spells");
            Assert.IsTrue(Plan().PlayBonus(next) < 0);
            for (int i = 0; i < 2; i++) snap.Zones.Add(new ZoneCardRef { Zone = CardZone.SealedZone,
                OwnerId = 1, SealedByUid = store.Uid, Uid = "spell" + i });
            var t = new BotTactics(snap, 1, "yellow-white-spells");
            int replace = t.StorageScore(store.Uid, BotTactics.StorageRoute.Replace, 4);
            int split = t.StorageScore(store.Uid, BotTactics.StorageRoute.Dispel, 3);
            Assert.IsTrue(Plan().PlayBonus(next) > 0 && replace > split && split > 0);
            next.Zone = CardZone.AttachedZone;
            next.ControllerId = 1;
            t = new BotTactics(snap, 1, "yellow-white-spells");
            Assert.AreEqual(0, t.StorageScore(next.Uid, BotTactics.StorageRoute.Activate, 5));
            Assert.AreEqual(store.Uid, t.StorageVictim(next.Uid, new[] { next.Uid, store.Uid }));
            Assert.AreEqual(store.Uid, t.StorageVictim(next.Uid, new[] { store.Uid, next.Uid }));
        }

        public void TestStorageChainUsesActualMindDiscountAndVisibleTargets()
        {
            var snap = Snap();
            for (int i = 0; i < 9; i++) HandCard(snap, "h" + i);
            snap.Zones.Add(new ZoneCardRef { Uid = "old", Zone = CardZone.AttachedZone, ControllerId = 1,
                TemplateUid = "WM055_walundingdechucunka" });
            snap.Zones.Add(new ZoneCardRef { Uid = "sealed", Zone = CardZone.SealedZone, OwnerId = 1,
                TemplateUid = "BQ073_anning", SealedByUid = "old" });
            snap.Zones.Add(new ZoneCardRef { Uid = "asset", Zone = CardZone.AssetZone, ZoneOwnerId = 1,
                TemplateUid = "BQ073_anning" });
            var council = new ZoneCardRef { Uid = "council", Zone = CardZone.CouncilZone, ZoneOwnerId = 1 };
            snap.Zones.Add(council);
            var foe = new ZoneCardRef { Uid = "foe", Zone = CardZone.AreaZone, ControllerId = 2,
                CurrentDefense = 2, CurrentStrength = 1 };
            snap.Zones.Add(foe);
            int Score(int mana, int reserve = 0) => new BotTactics(snap, 1, "yellow-white-spells")
                .StorageScore("old", BotTactics.StorageRoute.Replace, mana, reserve);
            Assert.IsTrue(Score(2) > 0);
            council.Counters[CouncilMarks.Exposed] = 1;
            Assert.IsTrue(Score(2) > 0);
            Assert.AreEqual(0, Score(2, 1));
            for (int i = 0; i < 2; i++) snap.Zones.Add(new ZoneCardRef { Uid = "mind" + i,
                Zone = CardZone.AttachedZone, ControllerId = 1, TemplateUid = "XG006_cioushicanpianyiwu",
                RememberedMagicDomain = MagicDomain.Mind });
            Assert.IsTrue(Score(0) > 0);
            snap.Zones.Last().IsTapped = true;
            Assert.AreEqual(0, Score(0));
            foe.IsCovert = true;
            Assert.AreEqual(0, Score(2));
            foe.IsCovert = false;
            HandCard(snap, "spare").TemplateUid = "BQ073_anning";
            Assert.AreEqual(0, Score(2));
        }

        public void TestStorageDispelCyclesOnlyWithEnoughLibrary()
        {
            var s = Snap();
            s.View.ViewerPlayerId = 1;
            s.Zones.Add(new ZoneCardRef { Uid = "old", Zone = CardZone.AttachedZone, ControllerId = 1,
                TemplateUid = "WM055_walundingdechucunka" });
            s.Zones.Add(new ZoneCardRef { Uid = "spell", Zone = CardZone.SealedZone, OwnerId = 1, SealedByUid = "old" });
            for (int i = 0; i < 2; i++) s.Zones.Add(new ZoneCardRef { Uid = "silver" + i,
                Zone = CardZone.AreaZone, ControllerId = 1, TemplateUid = "XG001_yinyaotanqiuzhe" });
            void DrawPile(int i) => s.Zones.Add(new ZoneCardRef { Uid = "d" + i, ZoneOwnerId = 1, Zone = CardZone.Deck });
            DrawPile(0);
            int Score(BotTactics.StorageRoute route) => new BotTactics(s, 1, "yellow-white-spells").StorageScore("old", route, 3);
            Assert.AreEqual(0, Score(BotTactics.StorageRoute.Dispel));
            Assert.IsTrue(Score(BotTactics.StorageRoute.Replace) > 0);
            for (int i = 1; i < 20; i++) DrawPile(i);
            Assert.IsTrue(Score(BotTactics.StorageRoute.Dispel) > Score(BotTactics.StorageRoute.Activate));
            Assert.IsTrue(Score(BotTactics.StorageRoute.Replace) > Score(BotTactics.StorageRoute.Dispel));
        }

        public void TestBotKeepsEvenFreeShieldWithSilverEngine()
        {
            var snapshot = Snap();
            snapshot.Players[0].EstablishAssetCount = 0;
            var shield = JzWmFixture.Load("JC", "JC078_guangnengdun");
            HandCard(snapshot, "shield").TemplateUid = shield.UID;
            FieldCardOf(snapshot, "silver", 1);
            snapshot.Zones.Last().TemplateUid = "XG001_yinyaotanqiuzhe";
            snapshot.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = "shield", TargetUids = { "silver" } });
            var context = new BotBrain.ActionContext { Archetype = "yellow-white-spells",
                TemplateOf = _ => shield, PlayCost = _ => 0 };
            Assert.AreEqual(PlayerIntent.Kind.Pass, BotBrain.DecideAction(snapshot, 1, context: context).Value.Kind);
            snapshot.View.ViewerPlayerId = 1;
            Assert.AreEqual(PlayerIntent.Kind.Pass, BotBrain.DecideAction(snapshot, 1, context: context).Value.Kind);
        }

        public void TestStackTacticsProjectPreventableDamageWithoutLeakingSecretPlays()
        {
            var stack = new StackManager();
            try
            {
                var action = new EffectAction { Verb = ActionVerb.DealDamage, Args = { "1" } };
                var entry = new Script.Game.Entities.StackEntry(2, "test") { PlayFaceDown = true,
                    EffectDataEffect = new EffectData { Actions = { action } } };
                stack.Push(entry);
                var full = stack.ToSnapshot();
                Assert.AreEqual(StackImpact.Damage, full.Single().Impact);
                Assert.AreEqual(StackImpact.None, SnapshotFilter.FilterStackForViewer(full, 1, null).Single().Impact);
                action.Args.Add("创伤");
                Assert.AreEqual(StackImpact.Removal, stack.ToSnapshot().Single().Impact);
            }
            finally { stack.Free(); }
        }

        public void TestBotUsesOnlyPublicUnconditionalDiscardToForecastHandLoss()
        {
            var stack = new StackManager();
            try
            {
                var discard = new EffectAction { Verb = ActionVerb.Discard, Args = { "2", "对手" } };
                var entry = new StackEntry(2, "discard") { EffectDataEffect = new EffectData { Actions = { discard } } };
                stack.Push(entry);
                var snap = Snap();
                HandCard(snap, "fast-card");
                HandCard(snap, "another-card");
                HandCard(snap, "enemy-card", 2);
                snap.Stack = stack.ToSnapshot();
                Assert.AreEqual(2, snap.Stack.Single().P1PendingDiscard);
                Assert.AreEqual(0, snap.Stack.Single().P2PendingDiscard);
                Assert.IsTrue(new BotTactics(snap, 1).ImminentHandLoss("fast-card"));
                Assert.IsFalse(new BotTactics(snap, 1).ImminentHandLoss("enemy-card"));
                snap.Players[0].EnemyEffectDiscardBlocked = true;
                Assert.IsFalse(new BotTactics(snap, 1).ImminentHandLoss("fast-card"));
                snap.Players[0].EnemyEffectDiscardBlocked = false;
                discard.Optional = true;
                Assert.AreEqual(0, stack.ToSnapshot().Single().P1PendingDiscard);
                discard.Optional = false;
                entry.PlayFaceDown = true;
                Assert.AreEqual(0, stack.ToSnapshot().Single().P1PendingDiscard);
            }
            finally { stack.Free(); }
        }

        public void TestReactionReserveUsesTheProjectedPaidFieldResponse()
        {
            var snap = Snap();
            FieldCardOf(snap, "source", 1);
            FieldCardOf(snap, "enemy", 2);
            snap.Zones.Last().CurrentPower = 5;
            var response = new EffectData { EffectId = "hit", ActivateWindow = "快速行动", Cost = 1,
                Actions = { new EffectAction { Verb = ActionVerb.Destroy } } };
            AddAbility(snap, "source", "hit", needsSelection: true);
            snap.View.AbilityTargets.Add(new AbilityTargetSnap { SourceUid = "source", EffectId = "hit", TargetUids = { "enemy" } });
            var tactics = new BotTactics(snap, 1);
            var options = tactics.ReactionOptions(new ZoneCardRef[0], null, null, (_, _) => response).ToArray();
            Assert.AreEqual(1, options.Length);
            Assert.AreEqual("hit", options[0].EffectId);
            snap.View.ActivationAbilities[0].Activatable = false;
            Assert.AreEqual(0, tactics.ReactionOptions(new ZoneCardRef[0], null, null, (_, _) => response).Count());
        }

        public void TestBotTieBreakBudgetsBattleAndLibrary()
        {
            var snapshot = Snap(phase: TurnManager.TurnPhase.CombatStrength);
            var request = Req(ChoiceRequest.Kind.TieBreak);
            request.AreaUid = "area";
            request.CombatTypeValue = (int)CombatManager.CombatType.Strength;
            Assert.IsTrue(BotBrain.DecideChoice(request, snapshot, 1).Cancelled);
            snapshot.Zones.Add(new ZoneCardRef { Uid = "foe", ControllerId = 2, Zone = CardZone.AreaZone,
                ZoneDetailId = "area", CurrentDefense = 3 });
            Assert.IsFalse(BotBrain.DecideChoice(request, snapshot, 1).Cancelled);

            request.CombatTypeValue = (int)CombatManager.CombatType.Investigation;
            snapshot.View.ViewerPlayerId = 1;
            snapshot.Zones.Add(new ZoneCardRef { Uid = "last", Zone = CardZone.Deck, ZoneOwnerId = 1, IsHidden = true });
            Assert.IsTrue(BotBrain.DecideChoice(request, snapshot, 1).Cancelled);
        }

        public void TestBotSharesPrivilegeBudgetAcrossFutureContests()
        {
            var snap = Snap(phase: TurnManager.TurnPhase.CombatStrength);
            snap.CombatAreaNo = 1;
            snap.Players[0].RemainingTieBreaks = 2;
            snap.Players[0].AvailableMana = 2;
            snap.AreaCards.Add(new ZoneCardRef { Uid = "area1", ZoneDetailId = "1", TemplateUid = "DQ001_chenmodefeixu" });
            FieldCardOf(snap, "defender", 2, defense: 3);
            var request = new ChoiceRequest { AreaUid = "area1", CombatTypeValue = (int)CombatManager.CombatType.Strength };
            void FutureTie(string area, string slot)
            {
                snap.AreaCards.Add(new ZoneCardRef { Uid = area, ZoneDetailId = slot, TemplateUid = "DQ001_chenmodefeixu" });
                snap.AreaMarks.Add(new AreaMarkSnap { AreaUid = area, P1 = 3 });
                for (int seat = 1; seat <= 2; seat++) snap.Zones.Add(new ZoneCardRef
                    { Uid = $"{area}-{seat}", Zone = CardZone.AreaZone, ZoneDetailId = area, ControllerId = seat, CurrentPower = 1, CurrentDefense = 2 });
            }
            bool Pay() => new BotTactics(snap, 1).PlansCurrentTie(request, System.Array.Empty<BotTactics.ReactionOption>());
            FutureTie("future1", "2");
            Assert.IsTrue(Pay());
            FutureTie("future2", "3");
            Assert.IsFalse(Pay());
            snap.Players[0].TemporaryMana = 1;
            Assert.IsTrue(Pay(), "当前使用即将清除的临时费用，不会占掉下一地区的资产费用");
            snap.Players[0].RemainingTieBreaks = 3;
            snap.Players[0].TemporaryMana = 1;
            snap.Players[0].AvailableMana = 3;
            Assert.IsTrue(Pay());
        }

        public void TestBotSequencesGenesisAdvanceAndFinish()
        {
            var snapshot = Snap();
            var plan = new ZoneCardRef { Uid = "plan", TemplateUid = "BH032_jihuachuangshiji",
                ControllerId = 1, Zone = CardZone.AttachedZone, Counters = { [GameMarkers.Advance] = 2 } };
            snapshot.Zones.Add(plan);
            snapshot.View.AdvancePlanUids.Add(plan.Uid);
            snapshot.View.ActivationAbilities.Add(new ActivationAbilitySnap
                { SourceUid = plan.Uid, EffectId = "BH032_4_SacrificeTopDeckSearch" });
            var context = new BotBrain.ActionContext { Difficulty = BotDifficulty.Hard,
                Opponent = new BotOpponentInfo { OwnTopCharacterCosts = new[] { -1, 4, 3 } } };

            Assert.AreEqual(PlayerIntent.Kind.AdvancePlan, BotBrain.DecideAction(snapshot, 1, context: context).Value.Kind);
            plan.Counters[GameMarkers.Advance] = 3;
            Assert.AreEqual(PlayerIntent.Kind.ActivateAbility, BotBrain.DecideAction(snapshot, 1, context: context).Value.Kind);
        }

        public void TestGenesisPlannerBuildsAssetBeforeAdvancingWhenManaIsExhausted()
        {
            var snapshot = Snap();
            snapshot.Zones.Add(new ZoneCardRef { Uid = "council", ControllerId = 1, Zone = CardZone.CouncilZone });
            snapshot.Zones.Add(new ZoneCardRef { Uid = "plan", AttachedToUid = "council", ControllerId = 1,
                Zone = CardZone.AttachedZone, Counters = { [GameMarkers.Advance] = 2 } });
            var opponent = new BotOpponentInfo { OwnTopCharacterCosts = new[] { -1, 4, 3 } };
            var routeCandidates = new HashSet<string>();
            var context = new BotBrain.ActionContext { Opponent = opponent, TemplateOf = _ => null,
                ObserveCandidate = move => routeCandidates.Add(move.Key) };
            var planner = new BotTurnPlanner(snapshot, 1, 0, new List<ZoneCardRef>(), context,
                new BotTactics(snapshot, 1, opponent: opponent));
            var asset = new BotBrain.PlannedAction { Kind = PlayerIntent.Kind.EstablishAsset,
                Key = "asset:fund", Args = new[] { "fund" } };
            var other = new BotBrain.PlannedAction { Kind = PlayerIntent.Kind.PlayCard, Key = "play:other",
                Args = new[] { "other" } };
            planner.Add(other, 50);
            planner.ConsiderGenesisFinish(new BotBrain.PlannedAction { Kind = PlayerIntent.Kind.ActivateAbility,
                Key = "act:plan:finish", Args = new[] { "plan", "finish" } }, mayAdvance: true);
            Assert.AreEqual("play:other", planner.Select(other, 50).Value.Key);
            planner.Add(asset, 20);
            Assert.AreEqual("asset:fund", planner.Select(other, 50).Value.Key);
            Assert.IsTrue(routeCandidates.Contains("asset:fund"));
            Assert.IsFalse(routeCandidates.Contains("act:plan:finish"), "未来步骤不能计成当前候选");
            snapshot.Zones[1].Counters[GameMarkers.Advance] = 3;
            var ready = new BotTurnPlanner(snapshot, 1, 4, new List<ZoneCardRef>(), context,
                new BotTactics(snapshot, 1, opponent: opponent));
            ready.ConsiderGenesisFinish(new BotBrain.PlannedAction { Kind = PlayerIntent.Kind.ActivateAbility,
                Key = "act:plan:finish", Args = new[] { "plan", "finish" } }, mayAdvance: false);
            ready.Select(other, 500);
            Assert.IsTrue(routeCandidates.Contains("act:plan:finish"), "即便落选也应记录规划产生的当下候选");
        }

        public void TestBotChoosesDuelStrengthAndSavesLibraryForInvestigation()
        {
            var snapshot = Snap();
            var duel = Req(ChoiceRequest.Kind.SelectHandCard);
            duel.OptionUids.AddRange(new[] { "cheap", "strong" });
            duel.SecretDuelScores = new List<int> { 2, 7 };
            Assert.AreEqual("strong", BotBrain.DecideChoice(duel, snapshot, 1, _ => 2).SelectedUid);
            snapshot.PendingInput = duel;
            Assert.AreEqual(2, SnapshotFilter.ForPlayer(snapshot, 1).PendingInput.SecretDuelScores.Count);
            Assert.IsNull(SnapshotFilter.ForPlayer(snapshot, 2).PendingInput, "对手不能收到展示候选和点数");

            for (int i = 0; i < 3; i++)
                snapshot.Zones.Add(new ZoneCardRef { Zone = CardZone.Deck, ZoneOwnerId = 1, IsHidden = true });
            var draw = new EffectData { Actions = { new EffectAction { Verb = ActionVerb.Draw } } };
            var trigger = Req(ChoiceRequest.Kind.SelectTriggerOrder);
            trigger.OptionUids.Add("draw");
            trigger.OptionEffectIds.Add("optional");
            Assert.IsFalse(BotBrain.DecideChoice(trigger, snapshot, 1, effectOf: (_, _) => draw).Cancelled);
            snapshot.AreaCards.Add(new ZoneCardRef { Uid = "area", ZoneDetailId = "1" });
            snapshot.Zones.Add(new ZoneCardRef { Uid = "eye", ControllerId = 1, Zone = CardZone.AreaZone,
                ZoneDetailId = "area", CurrentInvestigation = 2 });
            Assert.IsTrue(BotBrain.DecideChoice(trigger, snapshot, 1, effectOf: (_, _) => draw).Cancelled);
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
            request.NumberMax = int.MaxValue;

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

        public void TestQuickBattleInterventionValuesAvoidedLossForFriendlyRole()
        {
            var snap = Snap(phase: TurnManager.TurnPhase.CombatInvestigation);
            snap.CombatAreaNo = 1;
            snap.AreaCards.Add(new ZoneCardRef { Uid = "area1", ZoneDetailId = "1" });
            FieldCardOf(snap, "own", 1);
            snap.Zones.Last().CurrentStrength = 3;
            FieldCardOf(snap, "enemy", 2);
            snap.Zones.Last().CurrentStrength = 6;
            var destroy = new EffectData { Actions = { new EffectAction { Verb = ActionVerb.Destroy } } };
            var bounce = new EffectData { Actions = { new EffectAction { Verb = ActionVerb.Bounce } } };
            var tactics = new BotTactics(snap, 1);
            Assert.IsTrue(tactics.QuickBattleIntervention("enemy", destroy, 0) > 0);
            Assert.IsTrue(tactics.QuickBattleIntervention("own", bounce, 0) > 0);
            destroy.Actions[0].Verb = ActionVerb.DealDamage;
            destroy.Actions[0].Args.Add("1");
            Assert.AreEqual(0d, tactics.QuickBattleIntervention("enemy", destroy, 0));
        }

        public void TestPassStateSurvivesSnapshotFilteringAndOnlyPromotesActionLimitedRemovalAtClosing()
        {
            var snap = Snap(phase: TurnManager.TurnPhase.ActionSecond);
            FieldCardOf(snap, "enemy", 2);
            var effect = new EffectData { Actions = { new EffectAction { Verb = ActionVerb.Destroy } } };
            Assert.AreEqual(0d, new BotTactics(snap, 1).FastRemovalTiming("enemy", "spell", effect, true));
            snap.PassedSeatsMask = 2;
            var filtered = SnapshotSerializer.Deserialize(SnapshotSerializer.Serialize(SnapshotFilter.ForPlayer(snap, 1)));
            Assert.IsTrue(new BotTactics(filtered, 1).FastRemovalTiming("enemy", "spell", effect, true) > 0);
            Assert.AreEqual(0d, new BotTactics(filtered, 1).FastRemovalTiming("enemy", "spell", effect, false));
        }

        public void TestQuickForecastKeepsOnlyDeterministicResponseModes()
        {
            var effect = new EffectData { EffectId = "mode-response", Modes =
            {
                new EffectMode { Actions = { new EffectAction { Verb = ActionVerb.Draw } } },
                new EffectMode { Target = new TargetSpec { Kind = TargetKind.Character },
                    Actions = { new EffectAction { Verb = ActionVerb.Destroy } } },
            } };
            var choices = QuickResponseForecast.Describe(effect, 2, "opponent").ToArray();
            Assert.AreEqual(1, choices.Length);
            Assert.AreEqual((int)ActionVerb.Destroy, choices[0].Verb);
            Assert.AreEqual("mode-response", choices[0].EffectId);
        }

        public void TestLowestCostDestructionProjectionOnlyThreatensEligibleCharacters()
        {
            var effect = JzWmFixture.Load("CQ", "CQ031_shishaguaike").EffectDataList
                .Single(e => e.EffectId == "CQ031_2_DestroyLowestCost");
            var stack = new global::StackManager();
            try
            {
                stack.Push(new StackEntry { EffectDataEffect = effect, TargetAreaId = "area1", ControllerId = 2, SourceCardUid = "sweeper" });
                var snap = Snap();
                snap.Stack = stack.ToSnapshot();
                Assert.AreEqual("area1", snap.Stack.Single().LowestCostDestructionAreaUid);
                Assert.AreEqual(0, snap.Stack.Single().Targets.Count);
                FieldCardOf(snap, "own", 1);
                snap.Zones[^1].TemplateUid = "LC006_waerdexiushi";
                FieldCardOf(snap, "enemy", 2);
                snap.Zones[^1].TemplateUid = "JC043_zonghuokuang";
                double Threat() => new BotTactics(snap, 1).Counter("sweeper", null, null, 0, null, null, null);
                Assert.AreEqual(0d, Threat(), "费用更低的对手角色先进入候选池");
                snap.Zones[^1].IsCovert = true;
                Assert.IsTrue(Threat() > 0, "暗藏者不进入最低费用角色池");
            }
            finally { stack.Free(); }
        }

        public void TestIndependentSlotCanSkipHarmfulFriendlyBounce()
        {
            var snap = Snap();
            FieldCardOf(snap, "own", 1);
            FieldCardOf(snap, "enemy", 2);
            var effect = new EffectData
            {
                SequentialSlots = true,
                ContinueWithoutLostTarget = true,
                TargetSlots = { new TargetSlot { Optional = true, Spec = new TargetSpec { Kind = TargetKind.Character } } },
                Actions = { new EffectAction { Verb = ActionVerb.Draw }, new EffectAction { Verb = ActionVerb.Bounce, TargetSlot = 1 } },
            };
            var request = new ChoiceRequest
            {
                RequestKind = ChoiceRequest.Kind.MultiTargetSlot, SourceUid = "source", SourceEffectId = "slots",
                SlotOptional = true, OptionUids = { "own", "enemy" },
            };
            string Pick() => BotBrain.DecideChoice(request, snap, 1, effectOf: (_, _) => effect).SelectedUid;
            Assert.AreEqual("enemy", Pick());
            request.OptionUids.Remove("enemy");
            Assert.AreEqual("", Pick(), "留空不影响这条效果的独立抓牌");
            request.SlotOptional = false;
            Assert.AreEqual("own", Pick(), "必选槽仍须从服务端候选里选出目标");
        }

        public void TestStormCanPayWithTheAssetItWillSacrificeAfterPayment()
        {
            var snap = Snap();
            var storm = JzWmFixture.Load("XQ", "XQ050_diancifengbao");
            snap.Players[0].AvailableMana = storm.Cost;
            var low = new ZoneCardRef { Uid = "low", Zone = CardZone.AssetZone, ZoneOwnerId = 1,
                TemplateUid = "BH012_yebanyuangong", IsTapped = true };
            var high = new ZoneCardRef { Uid = "high", Zone = CardZone.AssetZone, ZoneOwnerId = 1,
                TemplateUid = "JZ063_shixiangshou", IsTapped = true };
            snap.Zones.AddRange(new[] { low, high });
            for (int i = 0; i < 5; i++)
                snap.Zones.Add(new ZoneCardRef { Uid = $"attach-{i}", ControllerId = 2,
                    Zone = CardZone.AttachedZone, IsAttached = true, TemplateUid = "XQ044_suifengrumeng" });
            double Value(ZoneCardRef asset) => new BotTactics(snap, 1).StormAssetValue(asset, storm, storm.Cost);
            Assert.IsTrue(Value(high) > Value(low));
            high.IsTapped = false;
            Assert.IsTrue(Value(high) > Value(low), "权威侧先付费后牺牲，未横置资产也可参与付费");
            snap.Players[0].AvailableMana--;
            Assert.IsTrue(double.IsNegativeInfinity(Value(high)));
        }

        public void TestSequentialMillingUsesTheKnownCardAfterTheDraw()
        {
            var snap = Snap();
            for (int i = 0; i < 8; i++)
                snap.Zones.Add(new ZoneCardRef { Zone = CardZone.Deck, ZoneOwnerId = 1, IsHidden = true });
            var opponent = new BotOpponentInfo
            {
                OwnTopCharacterCosts = new[] { 6, 1 },
                OwnDeck = new[]
                {
                    new BotKnownCard(new PlayerCardData { Cost = 6 }, CardZone.Deck, null, 6, 0),
                    new BotKnownCard(new PlayerCardData { Cost = 1, PlayableFromGraveyard = true }, CardZone.Deck, null, 1, 1),
                },
            };
            var tactics = new BotTactics(snap, 1, opponent: opponent);
            var mill = new EffectAction { Verb = ActionVerb.MillTopToGraveyard };
            var plain = new EffectData { Actions = { mill } };
            var afterDraw = new EffectData { Actions = { new EffectAction { Verb = ActionVerb.Draw }, mill } };
            Assert.IsTrue(tactics.MillValue(afterDraw) > tactics.MillValue(plain));
            snap.Players[0].DrawEffectsBlocked = true;
            var blocked = new BotTactics(snap, 1, opponent: opponent);
            Assert.AreEqual(blocked.MillValue(plain), blocked.MillValue(afterDraw));
        }

        public void TestDuelTopForecastRespectsObservedPositions()
        {
            var strong = new BotKnownCard(new PlayerCardData { Cost = 7 }, CardZone.Deck, null, 7, null);
            var observed = new BotKnownCard(new PlayerCardData { Cost = 2 }, CardZone.Deck, null, 2, 0)
                { DuelPoints = 4 };
            Assert.AreEqual(4, BotOpponentInfo.TopDuelPoints(new[] { strong, observed }));
            Assert.AreEqual(7, BotOpponentInfo.TopDuelPoints(new[] { strong, observed with { Position = 1 } }));
        }

        public void TestSpiritForecastUsesAuthoritativeKeywordAndCountsNonCharacterAttachments()
        {
            var snap = Snap();
            FieldCardOf(snap, "role", 1);
            var role = snap.Zones.Last();
            role.SpiritActive = true;
            snap.Zones.Add(new ZoneCardRef { Uid = "domain", ZoneDetailId = role.ZoneDetailId,
                Zone = CardZone.AttachedZone, ControllerId = 1, CurrentDefense = -1, MagicDomains = { MagicDomain.Mind } });
            Assert.IsTrue(new BotTactics(snap, 1).PreventsDamage(role));
            role.GrantedKeywords.Add("灵体");
            role.SpiritActive = false;
            Assert.IsFalse(new BotTactics(snap, 1).PreventsDamage(role));
        }

        public void TestBotSkipsPlayBlockedByAuthoritativePlayGate()
        {
            var s = Snap();
            s.Players[0].EstablishAssetCount = 0;
            HandCard(s, "h1");
            var projection = new PlayTargetSnap { SourceUid = "h1", NormalPlayBlocked = true };
            s.View.PlayTargets.Add(projection);
            Assert.AreEqual(PlayerIntent.Kind.Pass, BotBrain.DecideAction(s, 1).Value.Kind);
            projection.NormalPlayBlocked = false;
            Assert.AreEqual(PlayerIntent.Kind.PlayCard, BotBrain.DecideAction(s, 1).Value.Kind);
        }

        public void TestNormalPlayProjectionRespectsPhaseAndConcealOnlyRules()
        {
            var game = JzWmFixture.Game();
            var turn = game.TurnManager;
            turn.FirstPlayerId = 1;
            turn.PriorityPlayerId = 1;
            foreach (var color in System.Enum.GetValues<CardColor>())
                JzWmFixture.Asset(game, 1, color);
            var peaceful = game.CardManager.CreateCardInstance(JzWmFixture.Load("BQ", "BQ073_anning"), 1);
            var covertOnly = game.CardManager.CreateCardInstance(JzWmFixture.Load("BH", "BH018_yihuaegui"), 1);
            game.ZoneManager.MoveToHand(peaceful, 1);
            game.ZoneManager.MoveToHand(covertOnly, 1);
            bool Blocked(string uid) => game.BuildSnapshotFor(1).View.PlayTargets.Single(play => play.SourceUid == uid).NormalPlayBlocked;

            turn.CurrentPhase = TurnManager.TurnPhase.CombatStrength;
            Assert.IsTrue(Blocked(peaceful.UID));
            turn.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            Assert.IsFalse(Blocked(peaceful.UID));
            Assert.IsTrue(Blocked(covertOnly.UID));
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

        public void TestPlayProjectionGatesBh003UntilAtLeastOneModeHasATarget()
        {
            var game = JzWmFixture.Game();
            var turn = game.TurnManager;
            turn.FirstPlayerId = 1;
            turn.PriorityPlayerId = 1;
            turn.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            foreach (var color in System.Enum.GetValues<CardColor>())
                JzWmFixture.Asset(game, 1, color);
            var spell = game.CardManager.CreateCardInstance(JzWmFixture.Load("BH", "BH003_magelitedenengliangguanzhu"), 1);
            game.ZoneManager.MoveToHand(spell, 1);
            bool Blocked() => game.BuildSnapshotFor(1).View.PlayTargets.Single(row => row.SourceUid == spell.UID).NormalPlayBlocked;
            Assert.IsTrue(Blocked(), "没有合法角色目标时不应反复打开模式窗");
            var role = game.CardManager.CreateCardInstance(JzWmFixture.Probe("tail_mode_target"), 1);
            game.ZoneManager.MoveToArea(role, game.AreaManager.GetOrderedAreaUids()[0], 1);
            Assert.IsFalse(Blocked(), "出现合法目标后恢复打出");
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
            s.Stack.Add(new StackEntrySnap { ControllerId = 1, Resolving = true });
            Assert.IsNull(BotBrain.DecideAction(s, 1));
            s.Stack.Add(new StackEntrySnap { ControllerId = 1 });
            Assert.AreEqual(PlayerIntent.Kind.Pass, BotBrain.DecideAction(s, 1).Value.Kind);
            Assert.IsNull(BotBrain.DecideAction(s, 2));
            s.ActionWindowLocked = true;
            Assert.IsNull(BotBrain.DecideAction(s, 1));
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
        /// 后手在先手的行动步骤中即使有响应优先权，也不能发起默认行动。
        /// </summary>
        public void TestActionSecondPlayerDoesNotPlayDuringFirstPlayerStep()
        {
            var s = Snap(phase: TurnManager.TurnPhase.ActionFirst, priority: 2);
            AddArea(s, "areaA");
            HandCard(s, "role1", seat: 2);
            s.Players[1].EstablishAssetCount = 1;
            s.View.AdvancePlanUids = new List<string> { "stale-plan" };

            var a = BotBrain.DecideAction(s, 2, _ => 1, null, _ => (int)CardCategory.Character,
                null, _ => 1);
            Assert.IsTrue(a.HasValue);
            Assert.AreEqual(PlayerIntent.Kind.Pass, a.Value.Kind,
                "响应窗口不能发起普通出牌、建立资产或付费推进");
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

        public void TestCardOnlyAttachmentWithoutHostDoesNotFallBackToArea()
        {
            var snap = Snap();
            snap.Players[0].EstablishAssetCount = 0;
            AddArea(snap, "area1");
            HandCard(snap, "worker");
            snap.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = "worker" });
            var worker = JzWmFixture.Load("BH", "BH012_yebanyuangong");

            var action = BotBrain.DecideAction(snap, 1, _ => 1,
                categoryOf: _ => (int)worker.CategoryFlag, playTargetOf: _ => BotPlayProfile.Describe(worker));

            Assert.AreEqual(PlayerIntent.Kind.Pass, action.Value.Kind);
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
