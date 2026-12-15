using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;
using Script.Net.Godot;
using static Script.Net.Godot.BotBrain;
using Kind = Script.Net.PlayerIntent.Kind;

namespace Script.Tests
{
    public sealed class BotExplorationTests : TestRunner
    {
        private static GameSnapshot Window(string code)
        {
            return new GameSnapshot
            {
                TurnCount = 3, FirstPlayerId = 1, PriorityPlayerId = 1,
                CurrentPhase = (int)TurnManager.TurnPhase.ActionFirst,
                Players = new() { new PlayerSnapshot { PlayerId = 1, AvailableMana = 5 }, new PlayerSnapshot { PlayerId = 2 } },
                View = new GameViewSnap { ViewerPlayerId = 1, PlayTargets = { new PlayTargetSnap { SourceUid = "goal" } } },
                Zones = new() { new ZoneCardRef { Uid = "goal", Zone = CardZone.Hand, ZoneOwnerId = 1,
                    OwnerId = 1, ControllerId = 1, TemplateUid = code + "_test" } },
            };
        }

        private static PlannedAction Pass => new() { Kind = Kind.Pass, Key = "pass", Args = System.Array.Empty<string>() };

        public void TestContinuousKeywordFollowsMarksAndLossOfSource()
        {
            var game = JzWmFixture.Game();
            var mine = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            var other = CouncilMarks.GetCouncil(game.ZoneManager, 2);
            CouncilMarks.Remove(mine, game.CardManager, CouncilMarks.Secret);
            var wm048 = JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM048_lindongzhifengyingdila"));
            var wm066 = JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM066_yuanchumuzhebeilasikesi"));
            void Expect(bool on)
            {
                Assert.AreEqual(on, wm048.HasActiveKeyword("声望"), "WM048 声望");
                Assert.AreEqual(on, wm066.HasActiveKeyword("灵体"), "WM066 灵体");
                Assert.AreEqual(on, wm066.HasActiveKeyword("传闻"), "WM066 传闻");
            }
            Expect(false);
            CouncilMarks.Add(other, game.CardManager, CouncilMarks.Secret);
            Expect(false);
            CouncilMarks.Add(mine, game.CardManager, CouncilMarks.Secret);
            Expect(true);
            CouncilMarks.Remove(mine, game.CardManager, CouncilMarks.Secret);
            Expect(false);
            CouncilMarks.Add(mine, game.CardManager, CouncilMarks.Secret);
            Expect(true);
            game.ZoneManager.MoveToGraveyard(wm048, 1);
            game.ZoneManager.MoveToGraveyard(wm066, 1);
            Expect(false);
        }

        public void TestContinuousBlankingStopsOnTapAndLeavingField()
        {
            var game = JzWmFixture.Game();
            Assert.IsFalse(game.EffectEngine.IsSecretBoxBlanked());
            var card = JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM067_jianmingtubianti"));
            Assert.IsTrue(game.EffectEngine.IsSecretBoxBlanked());
            card.SetTapped(true);
            Assert.IsFalse(game.EffectEngine.IsSecretBoxBlanked());
            card.SetTapped(false);
            Assert.IsTrue(game.EffectEngine.IsSecretBoxBlanked());
            game.ZoneManager.MoveToGraveyard(card, 1);
            Assert.IsFalse(game.EffectEngine.IsSecretBoxBlanked());
        }

        public void TestTransformDoesNotRespondToItsOwnPendingCopy()
        {
            var snap = Window("WM048");
            snap.Zones[0].Zone = CardZone.AreaZone;
            const string effect = "WM048_2_QuickTransform";
            snap.View.ActivationAbilities.Add(new ActivationAbilitySnap { SourceUid = "goal", EffectId = effect, ManaPayment = 1 });
            bool Offers(bool exploration)
            {
                var moves = new List<PlannedAction>();
                var action = DecideAction(snap, 1, abilityIsSafe: (_, _) => true, context: new ActionContext
                {
                    CanPayScoredAbilityCost = (_, _) => true, ObserveCandidate = moves.Add,
                    Exploration = exploration ? new BotExplorationPolicy("WM048", true, effect, "AreaZone", "activate") : null,
                });
                return action?.Kind == Kind.ActivateAbility || moves.Any(m => m.Kind == Kind.ActivateAbility);
            }
            var pending = new StackEntrySnap { ControllerId = 1, SourceUid = "other", EffectId = effect };
            snap.Stack.Add(pending);
            Assert.IsTrue(Offers(true));
            pending.SourceUid = "goal";
            Assert.IsFalse(Offers(false), "普通席在同一实例的转变未结算时重复支付");
            Assert.IsFalse(Offers(true), "探索席不能抢在同一实例的转变前再转变");
            pending.EffectId = "another";
            Assert.IsTrue(Offers(true));
        }

        public void TestReviveRequiresOwnGraveCharacterBeforeStartingMultiTargetChoice()
        {
            var snap = Window("JC092");
            var t = JzWmFixture.Load("JC", "JC092_silingzhaohuan");
            snap.Zones[0].TemplateUid = t.UID;
            snap.AreaCards.Add(new ZoneCardRef { Uid = "area" });
            Kind? Pick() => DecideAction(snap, 1, _ => t.Cost, context: new ActionContext
            {
                TemplateOf = uid => uid == "goal" ? t : null, CanEstablish = _ => false,
                Exploration = new BotExplorationPolicy("JC092", true, null, "Hand", "play"),
            })?.Kind;
            var c = new ZoneCardRef { Uid = "dead", OwnerId = 2, ZoneOwnerId = 2,
                TemplateUid = "JZ060_shikongsuzhu", Zone = CardZone.Graveyard };
            snap.Zones.Add(c);
            Assert.AreEqual(Kind.Pass, Pick());
            c.OwnerId = c.ZoneOwnerId = 1;
            Assert.AreEqual(Kind.PlayCard, Pick());
            c.IsHidden = true;
            Assert.AreEqual(Kind.Pass, Pick());
        }
        private static PlannedAction Play(string area, string card = null) => new()
        {
            Kind = Kind.PlayCard, Args = new[] { "goal", area, card }, Key = "play:goal@" + (area ?? card),
        };

        public void TestTargetedExplorationPreparesThenChoosesOnlyMatchingSourceZoneAndMode()
        {
            var snap = Window("TEST01");
            var policy = new BotExplorationPolicy("TEST01", true, "requested", "AreaZone", "activate:mode:1");
            var play = Play("a1");
            PlannedAction Activation(string id) => new()
            {
                Kind = Kind.ActivateAbility, Args = new[] { "goal", id }, Key = "act:" + id,
            };
            var other = Activation("other");
            var target = Activation("requested");
            var options = new[] { (Pass, 0d), (play, -4d), (other, 90d), (target, double.NegativeInfinity) };
            Assert.AreEqual(play.Key, policy.Select(snap, 1, Pass, options).Key);
            Assert.IsFalse(policy.Submitted);
            snap.Zones[0].Zone = CardZone.AreaZone;
            Assert.AreEqual(target.Key, policy.Select(snap, 1, other, options).Key);
            Assert.IsTrue(policy.Submitted);
            var request = new ChoiceRequest
            {
                RequestKind = ChoiceRequest.Kind.SelectEffectMode, PlayerId = 1, RequestId = "mode", SourceUid = "goal",
                SourceEffectId = "requested", OptionLabels = { "模式二", "模式一" },
                ModeOptionIndices = new() { 1, 0 }, OptionDisabled = { true, true },
            };
            var normal = new ChoiceResult { RequestId = "mode", SelectedIndices = { 1 } };
            int Choose() => policy.SelectChoice(snap, 1, request, normal).SelectedIndices.Single();
            Assert.AreEqual(0, Choose());
            request.OptionDisabled[0] = false;
            Assert.AreEqual(1, Choose());
            request.OptionDisabled[0] = true;
            request.SourceEffectId = "other";
            Assert.AreEqual(1, Choose());
        }

        public void TestPoolProbeKeepsGoalAndChoosesUsefulAssetBeforePassing()
        {
            var snap = Window("BH001");
            snap.Zones[0].TemplateUid = "BH001_xunilangyouzhe";
            snap.Zones.Add(new ZoneCardRef { Uid = "other", TemplateUid = "JC080_kailagediyajiaoshou", Zone = CardZone.Hand, ZoneOwnerId = 1 });
            snap.Zones.Add(new ZoneCardRef { Uid = "yellow", TemplateUid = "BH004_huanmieshizhi", Zone = CardZone.Hand, ZoneOwnerId = 1 });
            var policy = new BotExplorationPolicy("BH001", true, null, "Hand", "play");
            PlannedAction Asset(string uid) => new() { Kind = Kind.EstablishAsset, Args = new[] { uid }, Key = uid };
            var offers = new[] { (Asset("goal"), 70d), (Asset("other"), 10d), (Asset("yellow"), 0d), (Pass, 0d) };
            Assert.AreEqual("yellow", policy.Select(snap, 1, Asset("goal"), offers).Key);
            Assert.AreEqual(Pass.Key, policy.Select(snap, 1, Asset("goal"), new[] { (Asset("goal"), 70d), (Pass, 0d) }).Key);
            Assert.IsFalse(policy.Submitted);
        }

        public void TestPublicCovertBackIsTargetableOnlyWhenQuoted()
        {
            var snap = Window("LC028");
            var target = new ZoneCardRef { Uid = "back", IsCovert = true, IsHidden = true,
                Zone = CardZone.AreaZone, ZoneOwnerId = 2, ControllerId = 2 };
            snap.Zones.Add(target);
            Cards.Effects.AllEffects.RegisterAll();
            var template = Script.IO.CardTemplateLookup.ResolveByUid("LC028_xingxun") as PlayerCardData;
            Assert.IsNotNull(template);
            CardEffectFactory.EnsureEffects(template);
            snap.Zones[0].TemplateUid = template.UID;
            Assert.IsTrue(BotPlayProfile.Describe(template)?.RequiresTarget == true, "刑讯的暗藏者目标规则未加载");
            string Decide() => DecideAction(snap, 1, _ => template.Cost,
                playTargetOf: uid => uid == "goal" ? BotPlayProfile.Describe(template) : null, context: new ActionContext
            {
                TemplateOf = uid => uid == "goal" ? template : null, CanEstablish = _ => false,
                Exploration = new BotExplorationPolicy("LC028", true, null, "Hand", "play"),
            })?.Key;
            Assert.AreEqual("pass", Decide());
            snap.View.PlayTargets[0].TargetUids.Add("back");
            Assert.AreEqual("play:goal@back", Decide());
            target.Zone = CardZone.Hand;
            Assert.AreEqual("pass", Decide());
            Assert.IsNull(target.TemplateUid);
        }

        public void TestActivatedAbilityUsesOnlyQuotedPublicCovertBack()
        {
            const string effect = "JC020_1_TapCovert";
            var snap = Window("JC020");
            snap.Zones[0].Zone = CardZone.AttachedZone;
            var back = new ZoneCardRef { Uid = "back", IsCovert = true, IsHidden = true,
                Zone = CardZone.AreaZone, ZoneOwnerId = 2, ControllerId = 2 };
            snap.Zones.Add(back);
            var ability = new ActivationAbilitySnap { SourceUid = "goal", EffectId = effect,
                NeedsSelection = true, TargetKindValue = (int)TargetKind.Covert };
            snap.View.ActivationAbilities.Add(ability);
            var targets = new AbilityTargetSnap { SourceUid = "goal", EffectId = "other", TargetUids = new() { "back" } };
            snap.View.AbilityTargets.Add(targets);
            string Decide() => DecideAction(snap, 1, context: new ActionContext
            {
                CanPayScoredAbilityCost = (_, _) => true,
                Exploration = new BotExplorationPolicy("JC020", true, effect, "AttachedZone", "activate"),
            })?.Key;
            Assert.AreEqual("pass", Decide());
            targets.EffectId = effect;
            Assert.AreEqual("act:goal:" + effect + "@back", Decide());
            ability.TargetKindValue = (int)TargetKind.Character;
            Assert.AreEqual("pass", Decide());
            ability.TargetKindValue = (int)TargetKind.Covert;
            back.Zone = CardZone.Hand;
            Assert.AreEqual("pass", Decide());
            Assert.IsNull(back.TemplateUid);
        }

        public void TestWM008OnlyRespondsToProjectedUnprotectedEnemySpell()
        {
            var snap = Window("WM008");
            var brain = new BotExplorationPolicy("WM008", true);
            var victim = new StackEntrySnap { IsCard = true, ControllerId = 2, SourceUid = "victim",
                Kind = (int)ResolveKind.EventToGraveyard };
            snap.Stack.Add(victim);
            var choices = new List<(PlannedAction, double)> { (Pass, 0), (Play(null, "victim"), -99) };
            bool Selected() => brain.Select(snap, 1, Pass, choices).Kind == Kind.PlayCard;
            Assert.IsFalse(Selected(), "服务端没给目标");
            snap.View.PlayTargets[0].TargetUids.Add("victim");
            victim.ControllerId = 1;
            Assert.IsFalse(Selected());
            victim.ControllerId = 2;
            victim.PlayFaceDown = true;
            Assert.IsFalse(Selected());
            victim.PlayFaceDown = false;
            victim.IntrinsicTerminationProtection = true;
            Assert.IsFalse(Selected());
            victim.IntrinsicTerminationProtection = false;
            victim.TerminationProtectors = new() { "guard" };
            Assert.IsFalse(Selected());
            victim.TerminationProtectors = null;
            snap.ActionWindowLocked = true;
            Assert.IsFalse(Selected());
            snap.ActionWindowLocked = false;
            snap.PriorityPlayerId = 2;
            Assert.IsFalse(Selected());
            snap.PriorityPlayerId = 1;
            Assert.IsTrue(Selected());
            Assert.IsFalse(Selected(), "只干预第一次目标提交");
        }

        public void TestXQ033UsesFinalIconsAndDoesNotInspectHiddenTargets()
        {
            var snap = Window("XQ033");
            snap.AreaCards.Add(new ZoneCardRef { Uid = "A" });
            snap.AreaCards.Add(new ZoneCardRef { Uid = "B" });
            var member = new ZoneCardRef { Uid = "body", ZoneDetailId = "B", ControllerId = 2,
                Zone = CardZone.AttachedZone, CategoryFlagOverride = (int)CardCategory.Character,
                CurrentStrength = 2, FinalIconCounts = new() { ["战斗"] = 0 } };
            snap.Zones.Add(member);
            var choices = new List<(PlannedAction, double)> { (Pass, 0), (Play("A"), 99), (Play("B"), 1) };
            var policy = new BotExplorationPolicy("XQ033", true);
            string Pick() => policy.Select(snap, 1, Pass, choices).Key;
            Assert.AreEqual("pass", Pick());
            member.FinalIconCounts["先手战斗"] = 1;
            member.IsHidden = true;
            Assert.AreEqual("pass", Pick());
            member.IsHidden = false;
            member.IsCovert = true;
            Assert.AreEqual("pass", Pick());
            member.IsCovert = false;
            member.CategoryFlagOverride = (int)CardCategory.Attachment;
            Assert.AreEqual("pass", Pick());
            member.CategoryFlagOverride |= (int)CardCategory.Character;
            Assert.AreEqual("play:goal@B", Pick());
        }

        public void TestExplorerRequiresPairAndForbidsCalibrationAndHigherDifficulty()
        {
            var pair = "--bot-pair=yellow-white-spells,white-anglican";
            var probe = "--bot-explore=WM008";
            Assert.IsNotNull(TestRunOptions.Parse(new[] { probe }).Error);
            Assert.IsNotNull(TestRunOptions.Parse(new[] { pair, probe, "--bot-calibration" }).Error);
            Assert.IsNotNull(TestRunOptions.Parse(new[] { pair, probe, "--bot-difficulty=hard" }).Error);
            Assert.IsNotNull(TestRunOptions.Parse(new[] { pair, "--bot-explore-seat=2" }).Error);
            Assert.IsNotNull(TestRunOptions.Parse(new[] { pair, "--bot-explore=../bad" }).Error);
            Assert.IsNull(TestRunOptions.Parse(new[] { pair, probe, "--bot-explore-seat=2" }).Error);
            Assert.IsNull(TestRunOptions.Parse(new[] { pair }).ExploreCard);
        }

        public void TestNoExplorationInNormalContextOrUnrequestedMulligan()
        {
            var snap = Window("WM008");
            var other = new ZoneCardRef { Uid = "other", Zone = CardZone.Hand, ZoneOwnerId = 1, TemplateUid = "XQ033_test" };
            snap.Zones.Add(other);
            var normal = new[] { "goal" };
            Assert.IsNull(new ActionContext().Exploration);
            Assert.AreEqual("goal", new BotExplorationPolicy("WM008", false).Mulligan(snap.Zones, normal)[0]);
            Assert.AreEqual("other", new BotExplorationPolicy("WM008", true).Mulligan(snap.Zones, normal)[0]);
        }

        public void TestFilteredShieldIsAnOpportunityBeforeItIsACandidate()
        {
            var snap = Window("JC078");
            var shield = JzWmFixture.Load("JC", "JC078_guangnengdun");
            snap.Zones[0].TemplateUid = shield.UID;
            snap.Zones.Add(new ZoneCardRef { Uid = "ally", Zone = CardZone.AreaZone, ControllerId = 1, OwnerId = 1 });
            var quote = snap.View.PlayTargets[0];
            var opportunities = new List<string>();
            var scored = new List<string>();
            string Decide(bool explore, string blocked = null)
            {
                opportunities.Clear();
                scored.Clear();
                return DecideAction(snap, 1, excluded: new[] { blocked }, context: new ActionContext
                {
                    CanEstablish = _ => false, TemplateOf = uid => uid == "goal" ? shield : null,
                    Exploration = explore ? new BotExplorationPolicy("JC078", true) : null,
                    ObserveOpportunity = a => opportunities.Add(a.Key), ObserveCandidate = a => scored.Add(a.Key),
                })?.Key;
            }
            const string play = "play:goal@ally";
            Assert.AreEqual("pass", Decide(true), "需要目标但投影为空时不能裸打");
            quote.TargetUids.Add("ally");
            Assert.AreEqual("pass", Decide(false), "常规局在没有威胁时仍须保留光能盾");
            Assert.IsTrue(opportunities.Contains(play));
            Assert.IsFalse(scored.Contains(play));
            Assert.AreEqual(play, Decide(true));
            Assert.AreEqual(1, scored.Count(k => k == play), "探索选中未评分的候选也记录一次");
            Assert.AreEqual("pass", Decide(true, play));
            quote.TargetCosts = new() { ["ally"] = 6 };
            Assert.AreEqual("pass", Decide(true));
            quote.TargetCosts["ally"] = 5;
            Assert.AreEqual(play, Decide(true));
            snap.Zones[1].IsHidden = true;
            Assert.AreEqual("pass", Decide(true));
            snap.Zones[1].IsHidden = false;
            quote.ChoicePending = true;
            Assert.AreEqual("pass", Decide(true));
            quote.ChoicePending = false;
            quote.NormalPlayBlocked = true;
            Assert.AreEqual("pass", Decide(true));
            snap.View.ViewerPlayerId = 2;
            Assert.IsNull(Decide(true));
            Assert.AreEqual(0, opportunities.Count);
            snap.View.ViewerPlayerId = 1;
            snap.PendingInput = new ChoiceRequest { PlayerId = 2, RequestId = "pending" };
            Assert.IsNull(Decide(true));
            Assert.AreEqual(0, opportunities.Count);
        }

        public void TestExplorationReordersExistingOffersAndKeepsModeAndTargetPermissions()
        {
            var snap = Window("TEST01");
            snap.Zones.Add(new ZoneCardRef { Uid = "cheap", Zone = CardZone.Hand, ZoneOwnerId = 1, ControllerId = 1 });
            snap.View.PlayTargets.Add(new PlayTargetSnap { SourceUid = "cheap" });
            var scored = new List<string>();
            string Decide(BotExplorationPolicy policy) => DecideAction(snap, 1, uid => uid == "goal" ? 4 : 1,
                playTargetOf: _ => new PlayTargetInfo { ServerDriven = true }, context: new ActionContext
                {
                    CanEstablish = _ => false, Exploration = policy, ObserveCandidate = action => scored.Add(action.Key),
                }).Value.Key;
            Assert.AreEqual("play:cheap", Decide(null));
            Assert.IsTrue(scored.Contains("play:goal"));
            scored.Clear();
            var explorer = new BotExplorationPolicy("TEST01", true);
            Assert.AreEqual("play:goal", Decide(explorer));
            Assert.AreEqual(1, scored.Count(k => k == "play:goal"));
            var request = new ChoiceRequest
            {
                RequestKind = ChoiceRequest.Kind.SelectEffectMode, PlayerId = 1, RequestId = "mode", SourceUid = "goal",
                OptionLabels = { "禁止", "跳过", "可选" }, ModeOptionIndices = new() { 1, -1, 0 },
                OptionDisabled = { false, true, true },
            };
            var skip = new ChoiceResult { RequestId = "mode", SelectedIndices = { 1 } };
            ChoiceResult Choose() => explorer.SelectChoice(snap, 1, request, skip);
            Assert.AreEqual(2, Choose().SelectedIndices.Single());
            request.PlayerId = 2;
            Assert.AreEqual(1, Choose().SelectedIndices.Single());
            request.PlayerId = 1;
            snap.PendingInput = new ChoiceRequest { PlayerId = 1, RequestId = "newer" };
            Assert.AreEqual(1, Choose().SelectedIndices.Single());
            snap.PendingInput = null;
            request.RequestKind = ChoiceRequest.Kind.MultiTargetSlot;
            request.OptionUids.AddRange(new[] { "hidden", "cheap" });
            request.OptionCardRefs.Add(new ZoneCardRef { Uid = "hidden", IsHidden = true });
            skip = new ChoiceResult { RequestId = "mode", SelectedUid = "" };
            Assert.AreEqual("cheap", Choose().SelectedUid);
            request.SourceUid = "other";
            Assert.AreEqual("", Choose().SelectedUid);
        }

        public void TestExplorationRequiresEnoughDistinctProjectedMaterials()
        {
            var snap = Window("TK008");
            snap.Zones[0].Zone = CardZone.AreaZone;
            snap.View.PlayTargets.Clear();
            snap.AreaCards.Add(new ZoneCardRef { Uid = "area" });
            var victims = new List<ActivationPaymentSnap>();
            foreach (var uid in new[] { "a", "b", "c" })
            {
                snap.Zones.Add(new ZoneCardRef { Uid = uid, Zone = CardZone.AreaZone, ControllerId = 1 });
                victims.Add(new ActivationPaymentSnap(uid, ActionVerb.Sacrifice));
            }
            var quote = new ActivationAbilitySnap
            {
                SourceUid = "goal", EffectId = "TK008_1_SacrificeThreeDestroyArea",
                LegalAreaUids = new() { "area" }, ManaPayment = 2,
                PaymentOptions = new() { new(ActivationCostSlot.SacrificeMany, 3, false, false, victims) },
            };
            snap.View.ActivationAbilities.Add(quote);
            PlannedAction Decide() => DecideAction(snap, 1, abilityIsSafe: (_, _) => false, context: new ActionContext
            {
                Exploration = new BotExplorationPolicy("TK008", true), CanPayScoredAbilityCost = (_, _) => true,
            }).Value;
            var choice = Decide();
            Assert.AreEqual(Kind.ActivateAbility, choice.Kind);
            Assert.AreEqual("area", choice.ActivationArea);
            Assert.AreEqual(3, choice.ActivationMaterials[ActivationCostSlot.SacrificeMany].Select(c => c.Uid).Distinct().Count());
            victims.RemoveAt(2);
            Assert.AreEqual(Kind.Pass, Decide().Kind);
            victims.Add(victims[0]);
            Assert.AreEqual(Kind.Pass, Decide().Kind, "同一张卡不能抵两次牺牲");
            victims[2] = new ActivationPaymentSnap("c", ActionVerb.Sacrifice);
            quote.ManaPayment = 6;
            Assert.AreEqual(Kind.Pass, Decide().Kind);
            quote.ManaPayment = 2;
            quote.Activatable = false;
            Assert.AreEqual(Kind.Pass, Decide().Kind);
        }

        public void TestPaymentVariantsShareActionKeyAndCannotExceedProjectedBudget()
        {
            var snap = Window("TEST02");
            snap.AreaCards.Add(new ZoneCardRef { Uid = "area" });
            var moves = new List<PlannedAction>();
            var context = new ActionContext { CanEstablish = _ => false, ObserveOpportunity = moves.Add };
            void Capture()
            {
                moves.Clear();
                DecideAction(snap, 1, _ => 7, categoryOf: _ => (int)CardCategory.Character, context: context);
            }
            foreach (var uid in new[] { "a", "b", "c" })
                snap.Zones.Add(new ZoneCardRef { Uid = uid, Zone = CardZone.AreaZone, ControllerId = 1 });
            var quote = snap.View.PlayTargets[0];
            quote.SacrificeDiscount = new(7, 1, new() { "a", "a", "b", "c" });
            Capture();
            var payments = moves.Where(m => m.Key == "play:goal@area").ToArray();
            Assert.AreEqual(4, payments.Length);
            Assert.AreEqual(3, payments.Count(m => m.SacrificePrice == 5 && m.SacrificeUids.Length == 2));
            Assert.AreEqual(1, payments.Count(m => m.SacrificePrice == 4 && m.SacrificeUids.Length == 3));
            snap.Players[0].AvailableMana = 7;
            Capture();
            payments = moves.Where(m => m.Key == "play:goal@area").ToArray();
            Assert.AreEqual(8, payments.Length);
            Assert.AreEqual(1, payments.Count(m => m.SacrificeUids == null), "全额支付无需重复记录牺牲 0 张");
            snap.Players[0].AvailableMana = 5;
            quote.SacrificeDiscount = null;
            snap.Zones[0].Zone = CardZone.CoreZone;
            snap.View.CorePlayUids.Add("goal");
            quote.CorePayment = new(3, 4, 2, 4);
            Capture();
            Assert.AreEqual("2,3,4", string.Join(",", moves.Where(m => m.Key == "play:goal@area").Select(m => m.CoreRenown)));
            snap.View.CorePlayUids.Clear();
            snap.Zones[0].Zone = CardZone.AreaZone;
            snap.View.ActivationAbilities.Add(new ActivationAbilitySnap
            {
                SourceUid = "goal", EffectId = "variable", ManaPayment = 3,
                PaymentOptions = new()
                {
                    new(ActivationCostSlot.VariableMana, 2, false, false, null),
                    new(ActivationCostSlot.Sacrifice, 1, false, false, new()
                    {
                        new("a", ActionVerb.Sacrifice), new("b", ActionVerb.Sacrifice),
                    }),
                },
            });
            Capture();
            var variants = moves.Where(m => m.Key == "act:goal:variable").ToArray();
            Assert.AreEqual(6, variants.Length);
            foreach (string uid in new[] { "a", "b" })
                Assert.AreEqual("2,1,0", string.Join(",", variants.Where(m =>
                    m.ActivationMaterials[ActivationCostSlot.Sacrifice].Single().Uid == uid).Select(m => m.VariableMana)));
        }

        public void TestSupportSeatDoesNotSpendAnUnscoredShield()
        {
            var snap = Window("JC078");
            snap.Zones[0].TemplateUid = JzWmFixture.Load("JC", "JC078_guangnengdun").UID;
            var policy = new BotExplorationPolicy("WM008", false);
            var choices = new List<(PlannedAction, double)> { (Pass, 0), (Play(null, "ally"), double.NegativeInfinity) };
            Assert.AreEqual(Kind.Pass, policy.Select(snap, 1, Pass, choices).Kind);
            choices[1] = (Play(null, "ally"), -2);
            Assert.AreEqual(Kind.PlayCard, policy.Select(snap, 1, Pass, choices).Kind);
        }

        public void TestAnnouncedHandPlacementRequiresAnEligibleCardInOwnHand()
        {
            var game = BtFixture.Game();
            foreach (var card in game.TurnManager.GetHandOf(1))
                game.ZoneManager.MoveToAsset(card, 1);
            var spell = BtFixture.Hand(game, "WM052_yinju");
            BtFixture.Hand(game, "WM007_tianguozhihuo");
            BtFixture.Hand(game, "WM001_cuxinxuesheng", 2);
            bool Blocked() => game.BuildSnapshotFor(1).View.PlayTargets.Single(p => p.SourceUid == spell.UID).NormalPlayBlocked;
            Assert.IsTrue(Blocked(), "本方只有事务，不能把对手角色用于隐居");
            var eligible = BtFixture.Hand(game, "WM001_cuxinxuesheng");
            Assert.IsFalse(Blocked(), "公开角色可由隐居置于地区");
            Assert.AreEqual(eligible, game.TurnManager.AnnouncedHandPlacementCandidates(1, spell, out _).Single());
            game.ZoneManager.MoveToAsset(eligible, 1);
            Assert.IsTrue(Blocked(), "最后一个可选手牌离开后不能再宣告");
        }

        public void TestXG041RequiresMarkersAndRoutesRealIntentToAllocation()
        {
            var game = BtFixture.Game();
            var spell = BtFixture.Hand(game, "XG041_yushiqingling");
            var character = JzWmFixture.Field(game, JzWmFixture.Probe("marker_cost_source"));
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            game.PlayerManager.GrantTemporaryMana(1, 10);
            bool Blocked() => game.BuildSnapshotFor(1).View.PlayTargets.Single(p => p.SourceUid == spell.UID).NormalPlayBlocked;
            Assert.IsTrue(Blocked(), "没有标志时不能支付 X");
            game.CardManager.AddCounter(character, "时间标志", 2);
            Assert.IsFalse(Blocked());
            var router = new GodotIntentRouter(game.PlayerActionService, game.CardManager);
            Assert.IsTrue(router.PlayCard(1, spell.UID, null, null, out var error), error);
            var choice = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectActivationCost, choice.RequestKind);
            Assert.AreEqual(1, choice.NumberMin);
            Assert.AreEqual(2, choice.NumberMax);
            gateway.AnswerAllocationAt(0, (character.UID, 1));
            Assert.AreEqual(1, character.Counters["时间标志"]);
            Assert.AreEqual(1, game.StackManager.Top.EventAmount);
            Assert.IsFalse(game.TurnManager.IsAtomicLocked);
        }

        public void TestSealedTransferNeedsBothSourceSealAndAnotherHost()
        {
            var game = BtFixture.Game();
            var source = JzWmFixture.Field(game, JzWmFixture.Load("XG", "XG029_xiriyinying"));
            var host = JzWmFixture.Field(game, JzWmFixture.Probe("other_host"), 2);
            bool Available() => game.BuildSnapshotFor(1).View.ActivationAbilities.Single(p =>
                p.SourceUid == source.UID && p.EffectId == "XG029_2_TransferSealedCard").Activatable;
            var other = game.CardManager.CreateCardInstance(JzWmFixture.Probe("other_seal"), 2);
            Assert.IsTrue(game.TurnManager.SealCard(other, host));
            Assert.IsFalse(Available(), "别处的封印牌不能填本卡的必选槽");
            var own = game.CardManager.CreateCardInstance(JzWmFixture.Probe("own_seal"), 1);
            Assert.IsTrue(game.TurnManager.SealCard(own, source));
            Assert.IsTrue(Available(), "本卡有封印且另有合法宿主");
            game.ZoneManager.MoveToGraveyard(host, 2);
            Assert.IsFalse(Available(), "不可移动给自己");
        }

        public void TestDeployCostProjectionFiltersEachAreaAndAllowsDiscountToZero()
        {
            var game = BtFixture.Game();
            string taxed = JzWmFixture.Area(game), other = JzWmFixture.Area(game, 1);
            var monitor = BtFixture.Hand(game, "XQ025_jiankongtantou", 2);
            game.ZoneManager.AttachAndRegister(monitor, null, taxed);
            var snap = Window("LC002");
            var covert = JzWmFixture.Load("LC", "LC002_chenganguohuangque");
            snap.Zones[0].TemplateUid = covert.UID;
            snap.View.DeployCosts = game.BuildSnapshotFor(1).View.DeployCosts;
            Assert.AreEqual(2, snap.View.DeployCosts[taxed]);
            snap.AreaCards.Add(new ZoneCardRef { Uid = taxed });
            snap.AreaCards.Add(new ZoneCardRef { Uid = other });
            void Check(int mana, bool paid, bool allowed)
            {
                snap.Players[0].AvailableMana = mana;
                var candidates = new List<PlannedAction>();
                var offers = new List<PlannedAction>();
                DecideAction(snap, 1, _ => covert.Cost, context: new ActionContext
                {
                    CanDeploy = _ => true, CanEstablish = _ => false, TemplateOf = _ => covert,
                    ObserveCandidate = candidates.Add, ObserveOpportunity = offers.Add,
                });
                foreach (var list in new[] { candidates, offers })
                {
                    var areas = list.Where(a => a.Kind == Kind.DeployCovert).Select(a => a.Args[1]).ToArray();
                    Assert.AreEqual(paid, areas.Contains(taxed));
                    Assert.AreEqual(allowed, areas.Contains(other));
                }
            }
            Check(1, false, true);
            Check(2, true, true);
            snap.View.DeployCosts[other] = 0;
            Check(0, false, true);
        }

        public void TestAreaRestrictionsFilterOrdinaryAndExplorationCandidates()
        {
            var game = BtFixture.Game();
            var city = BtFixture.Hand(game, "JZ075_qunzhongxiesidili");
            var dusk = BtFixture.Hand(game, "LC013_yuanguxianzudehuiying");
            string first = JzWmFixture.Area(game);
            game.AreaManager.GetAreaInstance(first).Grant("SubCategory", "黄昏");
            var projection = game.BuildSnapshotFor(1);
            foreach (var card in new[] { city, dusk })
            {
                var quote = projection.View.PlayTargets.Single(p => p.SourceUid == card.UID);
                Assert.IsNotNull(quote.LegalAreaUids);
                Assert.AreEqual(card == dusk, quote.OptionalArea);
                foreach (string uid in game.AreaManager.GetOrderedAreaUids())
                    Assert.AreEqual(game.EffectEngine.IsLegalPlayAreaTarget(uid, card.PlayerTemplate), quote.AllowsArea(uid));
                if (card == dusk) Assert.IsTrue(quote.AllowsArea(first), "运行期授予的黄昏也能选");

                var snap = Window(card.Template.UID.Split('_')[0]);
                snap.Zones[0].TemplateUid = card.Template.UID;
                snap.AreaCards.Add(new ZoneCardRef { Uid = "wrong" });
                snap.AreaCards.Add(new ZoneCardRef { Uid = "legal" });
                var play = snap.View.PlayTargets[0];
                play.LegalAreaUids = new();
                play.OptionalArea = quote.OptionalArea;
                var scored = new List<PlannedAction>();
                var offered = new List<PlannedAction>();
                void Check(bool withArea)
                {
                    scored.Clear();
                    offered.Clear();
                    DecideAction(snap, 1, _ => 1, playTargetOf: _ => BotPlayProfile.Describe(card.PlayerTemplate),
                        context: new ActionContext
                        {
                            TemplateOf = uid => uid == "goal" ? card.PlayerTemplate : null,
                            CanEstablish = _ => false, ObserveCandidate = scored.Add, ObserveOpportunity = offered.Add,
                        });
                    foreach (var list in new[] { scored, offered })
                    {
                        var plays = list.Where(a => a.Kind == Kind.PlayCard).ToArray();
                        Assert.IsFalse(plays.Any(a => a.Args.Contains("wrong")));
                        Assert.AreEqual(withArea, plays.Any(a => a.Args.Contains("legal")), card.Template.UID);
                        Assert.AreEqual(card == dusk, plays.Any(a => a.Args.Length == 1), "仅可选地区可不指定");
                    }
                }
                Check(false);
                play.LegalAreaUids.Add("legal");
                Check(true);
            }
        }

        public void TestBH004RejectsWrongStackKindAndRequiresExposedOpposingAttachment()
        {
            var snap = Window("BH004");
            var brain = new BotExplorationPolicy("BH004", true, "BH004_1_TerminateStackAttachmentAndPredict2", "Hand", "play");
            var victim = new StackEntrySnap { IsCard = true, ControllerId = 2, SourceUid = "victim",
                Kind = (int)ResolveKind.EventToGraveyard };
            snap.Stack.Add(victim);
            var choices = new[] { (Pass, 0d), (Play(null, "victim"), double.NegativeInfinity) };
            bool Selected() => brain.Select(snap, 1, Pass, choices).Kind == Kind.PlayCard;
            snap.View.PlayTargets[0].TargetUids.Add("victim");
            Assert.IsFalse(Selected(), "事务牌不满足附属目标");
            victim.Kind = (int)ResolveKind.Attachment;
            victim.FaceDown = true;
            Assert.IsFalse(Selected());
            victim.FaceDown = false;
            victim.ControllerId = 1;
            Assert.IsFalse(Selected());
            victim.ControllerId = 2;
            snap.View.PlayTargets[0].NormalPlayBlocked = true;
            Assert.IsFalse(Selected());
            snap.View.PlayTargets[0].NormalPlayBlocked = false;
            Assert.IsTrue(Selected());
        }

        public void TestCooperationUsesOnlyOwnChoicesAndCannotDiscardHiddenCards()
        {
            var snap = Window("CQ031");
            const string effect = "CQ031_3_PutIntoPlayFromGraveOnDuelWon";
            var policy = new BotExplorationPolicy("CQ031", true, effect, "Graveyard", "trigger");
            var support = new BotExplorationPolicy("CQ031", false, effect, "Graveyard", "trigger");
            var choice = new ChoiceRequest { PlayerId = 1, RequestId = "r", RequestKind = ChoiceRequest.Kind.SelectHandCard,
                CardLoss = ChoiceLossKind.Discard, OptionUids = { "other", "goal" } };
            var original = new ChoiceResult { RequestId = "r", SelectedUid = "other" };
            string Pick(BotExplorationPolicy p) => p.SelectChoice(snap, 1, choice, original).SelectedUid;
            Assert.AreEqual("goal", Pick(policy));
            Assert.AreEqual("other", Pick(support));
            snap.Zones[0].IsHidden = true;
            Assert.AreEqual("other", Pick(policy));
            snap.Zones[0].IsHidden = false;
            choice.SecretDuelScores = new() { 5, -2 };
            Assert.AreEqual("other", Pick(policy));
            Assert.AreEqual("goal", Pick(support));
            snap.View.ViewerPlayerId = 2;
            Assert.AreEqual("other", Pick(support));
            Assert.IsFalse(policy.Submitted);
        }

        public void TestWM089NegativeGateRequiresBlockedPlayProjectionAndNeverSubmits()
        {
            var snap = Window("WM089");
            var policy = new BotExplorationPolicy("WM089", true, null, "Hand", "forbidden");
            var offers = new[] { (Pass, 0d) };
            policy.Select(snap, 1, Pass, offers);
            Assert.IsNull(policy.ForbiddenUid);
            snap.View.PlayTargets[0].NormalPlayBlocked = true;
            policy.Select(snap, 1, Pass, offers);
            Assert.AreEqual("goal", policy.ForbiddenUid);
            Assert.IsFalse(policy.Submitted);
            Assert.IsFalse(policy.ForbiddenOffered);
            policy.Select(snap, 1, Pass, new[] { (Pass, 0d), (Play(null), 99d) });
            Assert.IsTrue(policy.ForbiddenOffered);
        }

        public void TestDuelParticipantKeptInHandAndNeverInferredFromHiddenOptions()
        {
            var snap = Window("WM007");
            var p = new BotExplorationPolicy("WM007", true, "WM007_1_TapAfterDuelIfYellowOrHeart", "DuelShown", "trigger");
            var choice = new ChoiceRequest { PlayerId = 1, RequestId = "r", RequestKind = ChoiceRequest.Kind.SelectHandCard,
                SecretDuelScores = new() { 5, 1 }, OptionUids = { "other", "goal" } };
            var normal = new ChoiceResult { RequestId = "r", SelectedUid = "other" };
            var play = new PlannedAction { Kind = Kind.PlayCard, Args = new[] { "goal", "a" }, Key = "play:goal" };
            Assert.AreEqual(Pass.Key, p.Select(snap, 1, play, new[] { (play, 30d), (Pass, 0d) }).Key);
            Assert.AreEqual("goal", p.SelectChoice(snap, 1, choice, normal).SelectedUid);
            snap.Zones[0].IsHidden = true;
            var order = new ChoiceRequest { RequestKind = ChoiceRequest.Kind.SelectTriggerOrder, PlayerId = 1,
                RequestId = "o", OptionUids = { "other", "goal", "goal" }, OptionEffectIds = new() { p.Effect, "other", p.Effect } };
            ChoiceResult Decline() => new() { RequestId = "o", Cancelled = true };
            var unseen = new BotExplorationPolicy("WM007", true, p.Effect, "DuelShown", "trigger");
            Assert.IsTrue(unseen.SelectChoice(snap, 1, order, Decline()).Cancelled);
            var accepted = p.SelectChoice(snap, 1, order, Decline());
            Assert.IsFalse(accepted.Cancelled);
            Assert.AreEqual(1, accepted.SelectedIndices.Count);
            Assert.AreEqual(2, accepted.SelectedIndices[0], "只匹配此前展示的自身实例及准确效果");
            Assert.AreEqual("other", p.SelectChoice(snap, 1, choice, normal).SelectedUid);
            Assert.IsFalse(p.Submitted);
        }

        public void TestPreparationRespectsPriorityVisibilityAndOfferedActions()
        {
            var snap = Window("BQ017");
            string[] steps = { "before:WM001", "discard:XQ047", "search:BQ009" };
            Assert.IsTrue(BotExplorationPolicy.ValidSetup(steps));
            Assert.IsFalse(BotExplorationPolicy.ValidSetup(new[] { "before:DebugCommand" }));
            var policy = new BotExplorationPolicy("BQ017", true, "BQ017_1_EnterAttachEquipFromGraveyard", "AreaZone", "trigger", steps);
            var support = new ZoneCardRef { Uid = "s", Zone = CardZone.Hand, OwnerId = 1, ControllerId = 1,
                ZoneOwnerId = 1, TemplateUid = "WM001_probe", IsHidden = true };
            snap.Zones.Add(support);
            var play = new PlannedAction { Kind = Kind.PlayCard, Args = new[] { "s", "a" }, Key = "support" };
            var offers = new[] { (play, -20d), (Pass, 0d) };
            Assert.AreEqual(Pass.Key, policy.Select(snap, 1, Pass, offers).Key);
            support.IsHidden = false;
            snap.PriorityPlayerId = 2;
            Assert.AreEqual(Pass.Key, policy.Select(snap, 1, Pass, offers).Key);
            snap.PriorityPlayerId = 1;
            Assert.AreEqual(Pass.Key, policy.Select(snap, 1, Pass, new[] { (Pass, 0d) }).Key);
            Assert.AreEqual(play.Key, policy.Select(snap, 1, Pass, offers).Key);
            Assert.IsFalse(policy.Submitted);
            var option = new ZoneCardRef { Uid = "anchor", TemplateUid = "BQ009_probe", IsHidden = true };
            var search = new ChoiceRequest { RequestId = "r", PlayerId = 1, RequestKind = ChoiceRequest.Kind.SelectDeckCard,
                SelectCount = 1, OptionUids = { "other", "anchor" }, OptionCardRefs = { option } };
            var normal = new ChoiceResult { RequestId = "r", SelectedUid = "other" };
            Assert.AreEqual("other", policy.SelectChoice(snap, 1, search, normal).SelectedUid);
            option.IsHidden = false;
            Assert.AreEqual("anchor", policy.SelectChoice(snap, 1, search, normal).SelectedUid);
            search.PlayerId = 2;
            Assert.AreEqual("other", policy.SelectChoice(snap, 1, search, normal).SelectedUid);
        }

        public void TestPreparedModeAndPaymentNeedVisibleSourceAndMatchingQuote()
        {
            var snap = Window("WM092");
            string[] route = { "mode:WM092-1", "rival:plan", "hold:10", "local:2" };
            Assert.IsTrue(BotExplorationPolicy.ValidSetup(route));
            Assert.IsFalse(BotExplorationPolicy.ValidSetup(new[] { "hold:999" }));
            var explorer = new BotExplorationPolicy("WM092", true, "WM092_5_Inspect", "AttachedZone", "trigger", route);
            var req = new ChoiceRequest { RequestId = "r", PlayerId = 1, RequestKind = ChoiceRequest.Kind.SelectEffectMode,
                SourceUid = "goal", SourceEffectId = "WM092_test_secretplan_playchoice",
                OptionLabels = { "正面", "背面" }, ModeOptionIndices = new() { 0, 1 }, OptionDisabled = { true, true } };
            var fallback = new ChoiceResult { RequestId = "r", SelectedIndices = { 0 } };
            int Pick() => explorer.SelectChoice(snap, 1, req, fallback).SelectedIndices.Single();
            Assert.AreEqual(1, Pick());
            req.OptionDisabled[1] = false;
            Assert.AreEqual(0, Pick());
            req.OptionDisabled[1] = true;
            snap.Zones[0].IsHidden = true;
            Assert.AreEqual(0, Pick());
            var rival = new BotExplorationPolicy("BH057", false, "BH057_3_OpponentMayPayToDrawWhenChosenCategoryEnters",
                "AttachedZone", "trigger", new[] { "hold:8" });
            snap.Zones.Add(new ZoneCardRef { Uid = "pact", ControllerId = 2, Zone = CardZone.AttachedZone, TemplateUid = "BH057_test" });
            req = new ChoiceRequest { RequestId = "r", PlayerId = 1, RequestKind = ChoiceRequest.Kind.NumberInput,
                SourceUid = "pact", SourceEffectId = rival.Effect, NumberMax = 1 };
            fallback = new ChoiceResult { RequestId = "r", SelectedAmounts = { 0 } };
            int Pay() => rival.SelectChoice(snap, 1, req, fallback).SelectedAmounts.Single();
            Assert.AreEqual(1, Pay());
            req.SourceUid = "goal";
            Assert.AreEqual(0, Pay());
            req.SourceUid = "pact";
            snap.TurnCount = 9;
            Assert.AreEqual(0, Pay());
        }

        public void TestJZ020_OnlyUseFairiesForTheMatchingPlaySacrificeWindow()
        {
            var snap = Window("JZ020");
            var p = new BotExplorationPolicy("JZ020", true, "JZ020_1_SacrificeSearchAndTransform", "Hand", "play",
                new[] { "hold:7" });
            snap.Zones.Add(new ZoneCardRef { Uid = "fairy", ControllerId = 1, Zone = CardZone.AreaZone, TemplateUid = "JZ012_tiexinlvban" });
            var play = new PlannedAction { Kind = Kind.PlayCard, Args = new[] { "goal", "area" }, Key = "play:goal@area" };
            Assert.AreEqual(play.Key, p.Select(snap, 1, Pass, new[] { (play, 10d), (Pass, 0d) }).Key);
            var req = new ChoiceRequest { RequestId = "r", PlayerId = 1, RequestKind = ChoiceRequest.Kind.SelectHandCards,
                SourceUid = "goal", OptionUids = { "fairy" }, NumberMax = 1 };
            ChoiceResult Answer() => p.SelectChoice(snap, 1, req, new ChoiceResult { RequestId = "r" });
            Assert.AreEqual(0, Answer().SelectedUids.Count);
            req.HandCardsPurpose = ChoiceRequest.HandCardsPurposes.PlaySacrifice;
            Assert.AreEqual("fairy", Answer().SelectedUids.Single());
            req.SourceUid = "unrelated";
            Assert.AreEqual(0, Answer().SelectedUids.Count);
        }

        public void TestPreparedSacrificeKeepsBloodRitualTargetAndMatchesHackersTemplate()
        {
            var snap = Window("JZ036");
            var p = new BotExplorationPolicy("JZ036", true, "JZ036_1_BloodRitual", "Hand", "play", new[] { "hold:7" });
            foreach (string uid in new[] { "target", "other" })
                snap.Zones.Add(new ZoneCardRef { Uid = uid, ControllerId = 1, Zone = CardZone.AreaZone, TemplateUid = "BH021_test" });
            var play = new PlannedAction { Kind = Kind.PlayCard, Args = new[] { "goal", null, "target" }, Key = "play:goal@target" };
            Assert.AreEqual(play.Key, p.Select(snap, 1, Pass, new[] { (play, 10d), (Pass, 0d) }).Key);
            var req = new ChoiceRequest { RequestId = "r", PlayerId = 1, RequestKind = ChoiceRequest.Kind.SelectHandCards,
                SourceUid = "goal", OptionUids = { "target", "other" }, NumberMax = 2 };
            Assert.AreEqual("other", p.SelectChoice(snap, 1, req, new ChoiceResult { RequestId = "r" }).SelectedUids.Single());
            snap = Window("JC114");
            snap.Zones[0].Zone = CardZone.AreaZone;
            p = new BotExplorationPolicy("JC114", true, "JC114_1_RevealHandOptionalSacrificeDiscard", "AreaZone", "activate",
                new[] { "hold:7" });
            var act = new PlannedAction { Kind = Kind.ActivateAbility, Args = new[] { "goal", p.Effect }, Key = "act:goal" };
            Assert.AreEqual(act.Key, p.Select(snap, 1, Pass, new[] { (act, 10d), (Pass, 0d) }).Key);
            req = new ChoiceRequest { RequestId = "r", PlayerId = 1, RequestKind = ChoiceRequest.Kind.NumberInput,
                SourceUid = "JC114_test", SourceEffectId = p.Effect, NumberMax = 1 };
            int Pay() => p.SelectChoice(snap, 1, req, new ChoiceResult { RequestId = "r", SelectedAmounts = { 0 } }).SelectedAmounts.Single();
            Assert.AreEqual(1, Pay());
            req.SourceEffectId = "other";
            Assert.AreEqual(0, Pay());
        }

        public void TestPreparedPaymentAndInspectRequireTheRightWindow()
        {
            var snap = Window("XQ034");
            snap.Zones[0].Zone = CardZone.Graveyard;
            var target = new BotExplorationPolicy("XQ034", true, "XQ034_2_DrawOnDiscardFromHand",
                "Graveyard", "trigger", new[] { "before:WM001" });
            var request = new ChoiceRequest { RequestId = "r", PlayerId = 1, RequestKind = ChoiceRequest.Kind.ForceChoice,
                SourceUid = "goal", SourceEffectId = target.Effect, OptionUids = { "__optpay_no", "__optpay_yes" } };
            var normal = new ChoiceResult { RequestId = "r", SelectedUid = "__optpay_no" };
            Assert.AreEqual("__optpay_yes", target.SelectChoice(snap, 1, request, normal).SelectedUid);
            request.SourceEffectId = "other";
            Assert.AreEqual("__optpay_no", target.SelectChoice(snap, 1, request, normal).SelectedUid);
            request.SourceEffectId = target.Effect;
            request.OptionUids.Remove("__optpay_yes");
            Assert.AreEqual("__optpay_no", target.SelectChoice(snap, 1, request, normal).SelectedUid);

            var partner = new BotExplorationPolicy("JZ068", false, "JZ068_3_Inspected", "AreaZone", "trigger",
                new[] { "rival:WM090" });
            var inspect = new ChoiceRequest { RequestId = "r", PlayerId = 1, RequestKind = ChoiceRequest.Kind.SelectEffectMode,
                SourceEffectId = "WM090_2_InspectOrPredict", OptionLabels = { "手牌", "暗藏" },
                ModeOptionIndices = new() { 0, 1 }, OptionDisabled = { true, true } };
            var fallback = new ChoiceResult { RequestId = "r", SelectedIndices = { 0 } };
            Assert.AreEqual(0, partner.SelectChoice(snap, 1, inspect, fallback).SelectedIndices[0]);
            snap.Zones.Add(new ZoneCardRef { Uid = "unknown", Zone = CardZone.AreaZone, ControllerId = 2,
                IsCovert = true, IsHidden = true });
            Assert.AreEqual(1, partner.SelectChoice(snap, 1, inspect, fallback).SelectedIndices[0]);
            inspect.OptionDisabled[1] = false;
            Assert.AreEqual(0, partner.SelectChoice(snap, 1, inspect, fallback).SelectedIndices[0]);
        }

        public void TestUncoverTriggerPreparesCovertInsteadOfOrdinaryPlay()
        {
            Cards.Effects.AllEffects.RegisterAll();
            var snap = Window("BH017");
            var p = new BotExplorationPolicy("BH017", true, "BH017_1_UncoverCreateTwoBloodToGrave", "AreaZone", "trigger");
            var play = new PlannedAction { Kind = Kind.PlayCard, Args = new[] { "goal", "a" }, Key = "play:goal" };
            var deploy = new PlannedAction { Kind = Kind.DeployCovert, Args = play.Args, Key = "deploy:goal@a" };
            var reveal = new PlannedAction { Kind = Kind.RevealCovert, Args = new[] { "goal" }, Key = "reveal:goal" };
            Assert.AreEqual(deploy.Key, p.Select(snap, 1, play, new[] { (play, 60d), (deploy, -30d), (Pass, 0d) }).Key);
            snap.Zones[0].Zone = CardZone.AreaZone;
            snap.Zones[0].IsCovert = true;
            var offers = new[] { (Pass, 0d), (reveal, -20d) };
            snap.PriorityPlayerId = 2;
            Assert.AreEqual(Pass.Key, p.Select(snap, 1, Pass, offers).Key);
            snap.PriorityPlayerId = 1;
            Assert.AreEqual(reveal.Key, p.Select(snap, 1, Pass, offers).Key);
            Assert.IsFalse(p.Submitted, "暗藏与现身只是准备，仍需匹配触发入栈和结算");
        }

        public void TestLC002DeployPreparesButDoesNotSatisfyReveal()
        {
            var snap = Window("LC002");
            var policy = new BotExplorationPolicy("LC002", true, null, "AreaZone", "reveal");
            var deploy = new PlannedAction { Kind = Kind.DeployCovert, Args = new[] { "goal", "a" }, Key = "deploy:goal@a" };
            var reveal = new PlannedAction { Kind = Kind.RevealCovert, Args = new[] { "goal" }, Key = "reveal:goal" };
            Assert.AreEqual(deploy.Key, policy.Select(snap, 1, Pass, new[] { (Pass, 0d), (deploy, -30d) }).Key);
            Assert.IsFalse(policy.Submitted);
            snap.Zones[0].Zone = CardZone.AreaZone;
            snap.Zones[0].IsCovert = true;
            snap.PriorityPlayerId = 2;
            var offers = new[] { (Pass, 0d), (reveal, -20d) };
            Assert.AreEqual(Pass.Key, policy.Select(snap, 1, Pass, offers).Key);
            snap.PriorityPlayerId = 1;
            Assert.AreEqual(reveal.Key, policy.Select(snap, 1, Pass, offers).Key);
            Assert.IsTrue(policy.Submitted);
        }
    }
}
