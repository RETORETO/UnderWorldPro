using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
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
            var informed = BotOpponentInfo.Read(game, opponent, 2, BotDifficulty.Hard);
            Assert.AreEqual(1, informed.CovertCards.Single(card => card.Area == role.ZoneDetailId).RevealCost);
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
            var filler = JzWmFixture.Probe("filler");
            var lockCard = new PlayerCardData { EffectDataList = { new EffectData
                { StaticEffects = { new StaticEffect { Kind = StaticKind.BlockDrawOutsideDrawStep } } } } };
            double Value(PlayerCardData top, bool loyaltyBlocked)
            {
                var info = new BotOpponentInfo
                {
                    Hand = new[] { new BotKnownCard(spell, CardZone.Hand, null, 2, null) { BlockedByLoyalty = loyaltyBlocked } },
                    OpponentDeck = new[] { new BotKnownCard(spell, CardZone.Deck, null, 1, 1),
                        new BotKnownCard(top, CardZone.Deck, null, 1, 0) },
                };
                return new BotTactics(snap, 1, opponent: info).DrawLockDeployment(lockCard);
            }
            double noChain = Value(filler, loyaltyBlocked: false);
            Assert.AreEqual(noChain, Value(spell, loyaltyBlocked: true));
            Assert.IsTrue(Value(spell, loyaltyBlocked: false) > noChain);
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
            string Choose(QuickResponseSnap response)
            {
                snapshot.View.OpponentQuickResponses = new() { response };
                var context = new BotBrain.ActionContext { Difficulty = BotDifficulty.Normal,
                    TemplateOf = uid => uid == "core" ? core : bait };
                var planner = new BotTurnPlanner(snapshot, 1, 5, new List<ZoneCardRef>(), context, new BotTactics(snapshot, 1));
                BotBrain.PlannedAction Play(string uid) => new() { Kind = PlayerIntent.Kind.PlayCard, Key = uid, Args = new[] { uid, "area" } };
                planner.Add(Play("core"), 104);
                planner.Add(Play("bait"), 55);
                return planner.Select(Play("core"), 104).Value.Key;
            }
            Assert.AreEqual("bait", Choose(answer));
            Assert.AreEqual("pass", Choose(answer with { TapSourceUid = null }));
            Assert.AreEqual("core", Choose(answer with { LocalArea = "other" }));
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
            Assert.AreEqual("b", Land(BotDifficulty.Medium, new BotOpponentInfo
            {
                CovertCards = new[] { ("a", 2, 6, 0, 0) },
            }), "中等档应评估对手暗藏牌的威胁");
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
            FieldCardOf(snap, "spare", 1);
            snap.Zones.Last().ZoneDetailId = "area2";
            const string ability = "MSLC04_2_TapMonkThenMark";
            AddAbility(snap, "council", ability, needsSelection: true);
            snap.View.AbilityTargets.Add(new AbilityTargetSnap
                { SourceUid = "council", EffectId = ability, TargetUids = { "winner", "spare" } });
            var context = new BotBrain.ActionContext
            {
                Archetype = "white-anglican",
                AbilitySide = (_, _) => BotBrain.TargetSide.Enemy,
                AbilityCost = (_, _) => 3,
            };
            BotBrain.PlannedAction Decide() => BotBrain.DecideAction(snap, 1, _ => 2, context: context).Value;
            Assert.AreEqual("spare", Decide().Args[2]);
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

        public void TestBotCanCycleFreeShieldWithSilverEngine()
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
            Assert.AreEqual(PlayerIntent.Kind.PlayCard, BotBrain.DecideAction(snapshot, 1, context: context).Value.Kind);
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
            var context = new BotBrain.ActionContext { Opponent = opponent, TemplateOf = _ => null };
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
