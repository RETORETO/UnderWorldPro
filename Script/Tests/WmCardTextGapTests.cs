using System.Linq;
using System.Collections.Generic;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;

namespace Script.Tests
{
    /// <summary>
    /// 【WM 十问·§2 已制作卡的卡文差异】按 D 编号逐条补齐声明并验收。
    ///
    /// 纪律（复核报告 §2）：**先核对现有原语能否表达完整卡文**，历史阻塞注释不作为新原语立项依据；
    /// 每条用例同时验「声明形态」与「行为」，并保留反例（敌方／异区／不适用形态）。
    /// </summary>
    public class WmCardTextGapTests : TestRunner
    {
        [Scenario("SCN-WM021-BOUNDARY-D43E4F527E")]
        [Scenario("SCN-WM076-WIRING-0A1AEC5DFD")]
        [Scenario("SCN-WM076-BOUNDARY-0A1AEC5DFD")]
        [Scenario("SCN-WM083-BOUNDARY-6D86BB2E63")]
        public void TestWM021_WM076_WM083_实卡对抗按展示牌类别和现操控者计分()
        {
            foreach (var (vampireSeat, mole, winner) in new[]
            {
                (1, false, 1), (2, false, 0), (0, true, 1), (1, true, 1),
            })
            {
                var game = GameWithAreas(2);
                if (!mole || vampireSeat == 1)
                    JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM021_miwenjiluguan"));
                if (mole)
                {
                    var source = JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM076_wodi"));
                    JzWmFixture.Settle(game);
                    Assert.AreEqual(2, source.ControllerId);
                }

                var chosen = new CardInstance[3];
                foreach (int seat in new[] { 1, 2 })
                {
                    var template = seat == vampireSeat ? JzWmFixture.Probe($"vampire-{seat}", "吸血鬼")
                        : JzWmFixture.Probe($"human-{seat}", "人类");
                    template.Cost = 5;
                    chosen[seat] = game.CardManager.CreateCardInstance(template, seat);
                    game.ZoneManager.MoveToHand(chosen[seat], seat);
                }
                var duel = BtFixture.Hand(game, "WM083_yinmiduikang");
                var input = TestGateway.InstallAny(game, new PendingGateway());
                Assert.IsTrue(game.TurnManager.PlayCard(1, duel.UID, freePlay: true));
                BtFixture.AssertStacked(game, duel);
                JzWmFixture.Settle(game);
                var shownSeats = new HashSet<int>();
                for (int i = 0; i < 2; i++)
                {
                    var selection = input.PendingRequestAt(0);
                    Assert.IsNotNull(selection);
                    Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectHandCard, selection.RequestKind);
                    Assert.IsTrue(shownSeats.Add(selection.PlayerId));
                    Assert.IsTrue(selection.OptionUids.Contains(chosen[selection.PlayerId].UID));
                    Assert.AreEqual(CardZone.Stack, duel.CurrentZone);
                    input.AnswerAt(0, chosen[selection.PlayerId].UID);
                }
                if (winner != 0)
                {
                    var reward = input.PendingRequestAt(0);
                    Assert.IsNotNull(reward);
                    Assert.AreEqual(winner, reward.PlayerId);
                    input.AnswerAt(0, reward.OptionUids[0]);
                }
                JzWmFixture.Settle(game);
                Assert.AreEqual(0, input.PendingCount);
                Assert.AreEqual(CardZone.Graveyard, duel.CurrentZone);
                Assert.AreEqual(CardZone.Deck, chosen[1].CurrentZone);
                Assert.AreEqual(CardZone.Deck, chosen[2].CurrentZone);
                Assert.AreEqual(winner == 1 ? 1 : 0, CouncilMark(game, 1, CouncilMarks.Secret));
                Assert.AreEqual(0, CouncilMark(game, 2, CouncilMarks.Secret));
                Assert.IsFalse(game.TurnManager.IsAtomicLocked);
            }
        }

        [Scenario("SCN-WM002-BOUNDARY-BB3EE19AD3")]
        public void TestWM002_只有本方暴露时获得隐匿并在移除后撤销()
        {
            var game = BtFixture.Game();
            var observer = BtFixture.Hand(game, "WM002_lianhuiguanchayuan");
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 2, CouncilMarks.Exposed, 1);
            Assert.IsFalse(observer.HasActiveKeyword("隐匿"));
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Exposed, 1);
            Assert.IsTrue(observer.HasActiveKeyword("隐匿"));
            int mana = game.PlayerManager.GetAvailableMana(1);
            string area = JzWmFixture.Area(game);
            Assert.IsFalse(game.PlayerActionService.PlayCard(1, observer.UID, targetUid: area));
            Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(1));
            Assert.AreEqual(CardZone.Hand, observer.CurrentZone);
            var ownCouncil = game.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1).Single();
            game.CardManager.RemoveCounter(ownCouncil, CouncilMarks.Exposed, 1);
            Assert.IsFalse(observer.HasActiveKeyword("隐匿"));
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, observer.UID, targetUid: area));
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AreaZone, observer.CurrentZone);
            game.CardManager.AddCounter(ownCouncil, CouncilMarks.Exposed, 1);
            Assert.IsFalse(observer.HasActiveKeyword("隐匿"), "手牌授予不会泄漏到场上");
        }

        [Scenario("SCN-WM006-BOUNDARY-2C56DF982E")]
        public void TestWM006_真实抓牌仅响应对手步骤外批次且按实际张数选抓()
        {
            var game = GameWithAreas(2);
            var source = JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM006_alansituomanv30"));
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.StartDraw;
            Assert.AreEqual(2, game.TurnManager.DrawCardsForPlayer(2, 2));
            Assert.IsTrue(game.StackManager.IsEmpty);
            BtFixture.Action(game);
            Assert.AreEqual(1, game.TurnManager.DrawCardsForPlayer(1, 1));
            Assert.IsTrue(game.StackManager.IsEmpty);
            var ownCouncil = game.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1).Single();
            game.CardManager.AddCounter(ownCouncil, CouncilMarks.Exposed, 1);
            Assert.AreEqual(2, game.TurnManager.DrawCardsForPlayer(2, 2));
            Assert.IsTrue(game.StackManager.IsEmpty);
            game.CardManager.RemoveCounter(ownCouncil, CouncilMarks.Exposed, 1);
            int before = game.TurnManager.GetHandOf(1).Count;
            Assert.AreEqual(2, game.TurnManager.DrawCardsForPlayer(2, 2));
            BtFixture.AssertStacked(game, source);
            Assert.AreEqual(before, game.TurnManager.GetHandOf(1).Count);
            JzWmFixture.Settle(game);
            Assert.AreEqual(before + 2, game.TurnManager.GetHandOf(1).Count);
        }

        [Scenario("SCN-WM049-BOUNDARY-7EA7F47163")]
        public void TestWM049_准备阶段只在本方有三枚隐秘时计分()
        {
            foreach (int ownSecret in new[] { 2, 3 })
            {
                var game = BtFixture.Game();
                var source = JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM049_dengtakanhuren"));
                CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, ownSecret);
                CouncilMarks.Add(game.ZoneManager, game.CardManager, 2, CouncilMarks.Secret, 3);
                JzWmFixture.Invoke(game, "DoPrepare");
                Assert.AreEqual(CardZone.AreaZone, source.CurrentZone);
                Assert.AreEqual(ownSecret == 3, game.StackManager.Entries.Any(entry =>
                    entry.EffectDataEffect?.EffectId == "WM049_3_PrepToScoreIfTripleSecret"));
                JzWmFixture.Settle(game);
                Assert.AreEqual(ownSecret == 3 ? CardZone.ScoreZone : CardZone.AreaZone, source.CurrentZone);
            }
        }

        [Scenario("SCN-WM004-BOUNDARY-8B91E0FAE7")]
        [Scenario("SCN-WM004-BOUNDARY-078907FBD4")]
        public void TestWM004_两个快速行动分别支付费用与指定弃牌且等待结算()
        {
            var game = BtFixture.Game();
            var source = JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM004_xiangweizhuanhuashi"));
            var other = JzWmFixture.Field(game, JzWmFixture.Probe("wm004_unaffected"));
            int version = source.VersionId;
            int otherVersion = other.VersionId;
            int mana = game.PlayerManager.GetAvailableMana(1);
            var flicker = BtFixture.Effect(source, "WM004_2_QuickFlickerSelf");
            Assert.IsTrue(game.PlayerActionService.ActivateAbility(source, flicker, null));
            Assert.AreEqual(mana - 2, game.PlayerManager.GetAvailableMana(1));
            Assert.AreEqual(version, source.VersionId);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AreaZone, source.CurrentZone);
            Assert.IsFalse(source.IsCovert);
            Assert.AreNotEqual(version, source.VersionId);
            Assert.AreEqual(otherVersion, other.VersionId);

            BtFixture.Action(game);
            var bounce = BtFixture.Effect(source, "WM004_3_QuickDiscardReturnSelf");
            var cost = BtFixture.Hand(game, "WM005_jiangongshijie");
            var illegal = BtFixture.Hand(game, "WM005_jiangongshijie", 2);
            var input = TestGateway.InstallAny(game, new PendingGateway());
            var canceled = game.TurnManager.ActivateAbilityWithChoicesAsync(1, source.UID, bounce.EffectId, null, -1);
            Assert.IsNotNull(input.PendingRequestAt(0));
            input.AnswerAt(0, "");
            Assert.IsTrue(canceled.IsCompleted);
            Assert.IsFalse(canceled.Result);
            Assert.IsFalse(game.TurnManager.IsAtomicLocked);
            Assert.AreEqual(CardZone.Hand, cost.CurrentZone);
            Assert.IsTrue(game.StackManager.IsEmpty);

            var activation = game.TurnManager.ActivateAbilityWithChoicesAsync(1, source.UID, bounce.EffectId, null, -1);
            var request = input.PendingRequestAt(0);
            Assert.IsNotNull(request);
            Assert.IsTrue(request.OptionUids.Contains(cost.UID));
            Assert.IsFalse(request.OptionUids.Contains(illegal.UID));
            input.AnswerAt(0, cost.UID);
            Assert.IsTrue(activation.IsCompleted);
            Assert.IsTrue(activation.Result);
            Assert.AreEqual(CardZone.Graveyard, cost.CurrentZone);
            Assert.AreEqual(CardZone.AreaZone, source.CurrentZone);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Hand, source.CurrentZone);
        }

        [Scenario("SCN-WM064-BOUNDARY-0D7E80001B")]
        public void TestWM064_实际结附只给宿主整组授予且离场撤销()
        {
            var game = BtFixture.Game();
            var host = JzWmFixture.Field(game, JzWmFixture.Probe("wm064_human", "人类"));
            var other = JzWmFixture.Field(game, JzWmFixture.Probe("wm064_other", "人类"));
            var tattoo = BtFixture.Hand(game, "WM064_jumangwenshen");
            int defense = host.CurrentDefense;
            game.ZoneManager.AttachAndRegister(tattoo, host);
            JzWmFixture.Settle(game);
            Assert.AreEqual(host, tattoo.AttachedTo);
            Assert.AreEqual(defense + 2, host.CurrentDefense);
            Assert.AreEqual(1, host.GetAttribute("调查"));
            Assert.AreEqual(2, host.GetAttribute("战斗"));
            Assert.AreEqual(1, host.GetAttribute("势力"));
            Assert.IsTrue(host.HasIcon("黑眼") && host.HasIcon("黑刀") && host.HasIcon("黑星"));
            Assert.IsTrue(host.HasActiveKeyword("领袖") && host.HasActiveKeyword("声望"));
            Assert.IsTrue(host.HasSubCategory("罪犯"));
            Assert.IsFalse(other.HasSubCategory("罪犯"));
            Assert.AreEqual(0, other.GetAttribute("战斗"));

            game.ZoneManager.MoveToGraveyard(tattoo, 1);
            Assert.AreEqual(defense, host.CurrentDefense);
            Assert.AreEqual(0, host.GetAttribute("调查"));
            Assert.AreEqual(0, host.GetAttribute("战斗"));
            Assert.AreEqual(0, host.GetAttribute("势力"));
            Assert.IsFalse(host.HasActiveKeyword("领袖") || host.HasActiveKeyword("声望") || host.HasSubCategory("罪犯"));
        }

        [Scenario("SCN-WM093-WIRING-405B71B7B6")]
        [Scenario("SCN-WM093-BOUNDARY-405B71B7B6")]
        public void TestWM093_双方各自支付并用发动者座位入栈结算隐秘对抗()
        {
            foreach (int activator in new[] { 1, 2 })
            {
                var game = BtFixture.Game();
                var source = BtFixture.Hand(game, "WM093_weimuzhihou");
                game.ZoneManager.AttachAndRegister(source, CouncilMarks.GetCouncil(game.ZoneManager, 1));
                game.TurnManager.CurrentPhase = activator == 1 ? TurnManager.TurnPhase.ActionFirst : TurnManager.TurnPhase.ActionSecond;
                game.TurnManager.PriorityPlayerId = activator;
                int other = 3 - activator;
                var shown = new CardInstance[3];
                foreach (int seat in new[] { 1, 2 })
                {
                    var template = JzWmFixture.Probe($"wm093_shown_{seat}");
                    template.Cost = seat == activator ? 9 : 0;
                    shown[seat] = game.CardManager.CreateCardInstance(template, seat);
                    game.ZoneManager.MoveToHand(shown[seat], seat);
                }

                int ownMana = game.PlayerManager.GetAvailableMana(activator);
                int otherMana = game.PlayerManager.GetAvailableMana(other);
                var gateway = TestGateway.InstallAny(game, new PendingGateway());
                var activation = game.TurnManager.ActivateAbilityWithChoicesAsync(activator, source.UID,
                    "WM093_1_DuelBothSides", null, -1);
                Assert.IsTrue(activation.IsCompleted && activation.Result);
                Assert.AreEqual(ownMana - 2, game.PlayerManager.GetAvailableMana(activator));
                Assert.AreEqual(otherMana, game.PlayerManager.GetAvailableMana(other));
                Assert.IsTrue(source.IsTapped);
                Assert.AreEqual(activator, game.StackManager.Entries.Single().ControllerId);
                Assert.AreEqual(0, gateway.PendingCount);
                JzWmFixture.Settle(game);
                foreach (int seat in new[] { 1, 2 })
                {
                    var choice = gateway.PendingRequestAt(0);
                    Assert.IsNotNull(choice);
                    Assert.AreEqual(seat, choice.PlayerId);
                    Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectHandCard, choice.RequestKind);
                    gateway.AnswerAt(0, shown[seat].UID);
                }
                var reward = gateway.PendingRequestAt(0);
                Assert.IsNotNull(reward);
                Assert.AreEqual(activator, reward.PlayerId);
                gateway.AnswerAt(0, SecretDuelRule.OwnSecretOption);
                Assert.AreEqual(1, CouncilMark(game, activator, CouncilMarks.Secret));
                Assert.AreEqual(0, CouncilMark(game, other, CouncilMarks.Secret));
                Assert.AreEqual(0, gateway.PendingCount);
                Assert.IsFalse(game.TurnManager.IsAtomicLocked);
            }
        }

        [Scenario("SCN-WM049-BOUNDARY-8B1DE0B159")]
        public void TestWM049_付费现身强制对抗且加一仅用于本次()
        {
            var game = BtFixture.Game();
            var source = BtFixture.Hand(game, "WM049_dengtakanhuren");
            var input = TestGateway.Install(game, new AutoAnswerGateway());
            var show = JzWmFixture.Probe("wm049_equal_shown");
            show.Cost = 3;
            game.ZoneManager.MoveToHand(game.CardManager.CreateCardInstance(show, 1), 1);
            game.ZoneManager.MoveToHand(game.CardManager.CreateCardInstance(show, 2), 2);
            Assert.IsTrue(game.PlayerActionService.DeployCovert(1, source.UID, JzWmFixture.Area(game)));
            JzWmFixture.Settle(game);
            Assert.AreEqual(0, CouncilMark(game, 1, CouncilMarks.Secret));
            BtFixture.Action(game);
            Assert.IsTrue(game.PlayerActionService.RevealCovert(1, source.UID));
            JzWmFixture.Invoke(game, "ResolveStackTop");
            Assert.IsTrue(game.StackManager.Entries.Any(e => e.EffectDataEffect?.EffectId == "WM049_2_UncoverSecretDuelPlus1"));
            input.PreferUid = game.TurnManager.GetHandOf(1).Single(c => c.PlayerTemplate?.UID == show.UID).UID;
            foreach (int seat in new[] { 1, 2 })
                foreach (var handCard in game.TurnManager.GetHandOf(seat).Where(c => c.PlayerTemplate?.UID != show.UID).ToArray())
                    game.ZoneManager.MoveToGraveyard(handCard, seat);
            foreach (int seat in new[] { 1, 2 })
                game.ZoneManager.MoveToDeckTop(game.CardManager.CreateCardInstance(show, seat), seat);
            JzWmFixture.Settle(game);
            Assert.AreEqual(1, CouncilMark(game, 1, CouncilMarks.Secret));
            Assert.AreEqual(0, CouncilMark(game, 2, CouncilMarks.Secret));

            var followup = BtFixture.Hand(game, "WM083_yinmiduikang");
            foreach (int seat in new[] { 1, 2 })
                game.ZoneManager.MoveToDeckTop(game.CardManager.CreateCardInstance(show, seat), seat);
            BtFixture.Action(game);
            Assert.IsTrue(game.TurnManager.PlayCard(1, followup.UID, freePlay: true));
            JzWmFixture.Settle(game);
            Assert.AreEqual(1, CouncilMark(game, 1, CouncilMarks.Secret));
            Assert.AreEqual(0, CouncilMark(game, 2, CouncilMarks.Secret));
        }

        [Scenario("SCN-WM049-BOUNDARY-8B1DE0B159")]
        public void TestWM049_现身对抗取消展示后本次加一不会泄漏给下一次()
        {
            var game = BtFixture.Game();
            var source = BtFixture.Hand(game, "WM049_dengtakanhuren");
            var show = JzWmFixture.Probe("wm049_equal_after_cancel");
            show.Cost = 3;
            Assert.IsTrue(game.PlayerActionService.DeployCovert(1, source.UID, JzWmFixture.Area(game)));
            JzWmFixture.Settle(game);
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            BtFixture.Action(game);
            Assert.IsTrue(game.PlayerActionService.RevealCovert(1, source.UID));
            JzWmFixture.Settle(game);
            foreach (int seat in new[] { 1, 2 })
            {
                var choose = gateway.PendingRequestAt(0);
                Assert.IsNotNull(choose);
                Assert.AreEqual(seat, choose.PlayerId);
                Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectHandCard, choose.RequestKind);
                gateway.AnswerAt(0, "");
                foreach (var card in game.TurnManager.GetHandOf(seat).ToArray())
                    game.ZoneManager.MoveToGraveyard(card, seat);
                game.ZoneManager.MoveToDeckTop(game.CardManager.CreateCardInstance(show, seat), seat);
            }
            Assert.IsFalse(game.TurnManager.IsAtomicLocked);
            TestGateway.Install(game, new AutoAnswerGateway());
            var followup = BtFixture.Hand(game, "WM083_yinmiduikang");
            BtFixture.Action(game);
            Assert.IsTrue(game.TurnManager.PlayCard(1, followup.UID, freePlay: true));
            JzWmFixture.Settle(game);
            Assert.AreEqual(0, CouncilMark(game, 1, CouncilMarks.Secret), "现身加成不能影响下一次原本平手的对抗");
            Assert.AreEqual(0, CouncilMark(game, 2, CouncilMarks.Secret));
        }

        [Scenario("SCN-WM023-BOUNDARY-A230B970AE")]
        public void TestWM023_只可选择本方手牌的独有法师或吸血鬼置入所选地区()
        {
            var game = BtFixture.Game();
            var source = JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM023_jinzhidezhenzhu"));
            source.SetTapped(false);
            var ordinary = JzWmFixture.Probe("wm023_ordinary_mage", "法师");
            var unique = JzWmFixture.Load("CQ", "CQ007_feibi");
            var invalid = game.CardManager.CreateCardInstance(ordinary, 1);
            var valid = game.CardManager.CreateCardInstance(unique, 1);
            var opponent = game.CardManager.CreateCardInstance(unique, 2);
            foreach (var card in new[] { invalid, valid, opponent }) game.ZoneManager.MoveToHand(card, card.OwnerId);
            string area = JzWmFixture.Area(game, 1);
            var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendInspect = true });
            var activation = game.TurnManager.ActivateAbilityWithChoicesAsync(1, source.UID, "WM023_3_ActionPlayFromHand", null, -1);
            var areaRequest = gateway.PendingRequestAt(0);
            Assert.IsNotNull(areaRequest);
            Assert.IsTrue(areaRequest.OptionUids.Contains(area));
            gateway.AnswerAt(0, area);
            Assert.IsTrue(activation.IsCompleted && activation.Result);
            Assert.IsTrue(source.IsTapped);
            Assert.AreEqual(CardZone.Hand, valid.CurrentZone);
            JzWmFixture.Settle(game);
            var cardRequest = gateway.PendingRequestAt(0);
            Assert.IsNotNull(cardRequest);
            Assert.IsTrue(cardRequest.OptionUids.Contains(valid.UID));
            Assert.IsFalse(cardRequest.OptionUids.Contains(invalid.UID), "非独有法师不符合卡文");
            Assert.IsFalse(cardRequest.OptionUids.Contains(opponent.UID));
            gateway.AnswerAt(0, valid.UID);
            Assert.AreEqual(CardZone.AreaZone, valid.CurrentZone);
            Assert.AreEqual(area, valid.ZoneDetailId);
            Assert.IsFalse(valid.IsCovert);
            Assert.AreEqual(0, gateway.CountOf(ChoiceRequest.Kind.InspectCards));
            JzWmFixture.Settle(game);
            Assert.AreEqual(1, CouncilMark(game, 1, CouncilMarks.Secret), "正面进场后照常结算菲碧的进场触发");
            Assert.AreEqual(CardZone.Hand, invalid.CurrentZone);
        }

        [Scenario("SCN-WM004-BOUNDARY-2F1F579736")]
        public void TestWM004_对抗结束只在有三个黄时可闪烁本方目标()
        {
            var game = GameWithAreas(2);
            var card = BtFixture.Hand(game, "WM004_xiangweizhuanhuashi");
            game.ZoneManager.MoveToDeckBottom(card, 1);
            var target = JzWmFixture.Field(game, JzWmFixture.Probe("wm004_duel_ally"));
            var enemy = JzWmFixture.Field(game, JzWmFixture.Probe("wm004_duel_enemy"), 2);
            var input = TestGateway.Install(game, new AutoAnswerGateway { PreferUid = target.UID });
            var shown = new List<CardInstance> { card };
            for (int i = 0; i < 2; i++) JzWmFixture.Asset(game, 1, CardColor.Yellow);
            JzWmFixture.Asset(game, 2, CardColor.Yellow);
            game.TurnManager.EmitPoints.SecretDuelEnded(2, shown);
            Assert.IsTrue(game.StackManager.IsEmpty);

            JzWmFixture.Asset(game, 1, CardColor.Yellow);
            int version = target.VersionId;
            int enemyVersion = enemy.VersionId;
            game.TurnManager.EmitPoints.SecretDuelEnded(0, shown);
            BtFixture.AssertStacked(game, card);
            Assert.AreEqual(version, target.VersionId);
            JzWmFixture.Settle(game);
            Assert.AreNotEqual(version, target.VersionId);
            Assert.AreEqual(enemyVersion, enemy.VersionId);
            Assert.IsFalse(target.IsCovert);
            Assert.AreEqual(CardZone.Deck, card.CurrentZone);
            var selection = input.Requests.FirstOrDefault(r => r.OptionUids.Contains(target.UID));
            if (selection != null) Assert.IsFalse(selection.OptionUids.Contains(enemy.UID));
        }

        [Scenario("SCN-WM039-BOUNDARY-D6E8C298E6")]
        public void TestWM039_移除本方暴露后获得黑眼且同回合限一次并到期撤销()
        {
            var game = BtFixture.Game();
            var card = JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM039_PSCjingshenfenxishi"));
            var ability = BtFixture.Effect(card, "WM039_2_RemoveExposedGainBlackEye");
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Exposed, 2);
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 2, CouncilMarks.Exposed, 1);
            int mana = game.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(game.PlayerActionService.ActivateAbility(card, ability, null));
            Assert.AreEqual(mana - 1, game.PlayerManager.GetAvailableMana(1));
            Assert.AreEqual(2, CouncilMark(game, 1, CouncilMarks.Exposed));
            Assert.IsFalse(card.HasIcon("黑眼"));
            JzWmFixture.Settle(game);
            Assert.AreEqual(1, CouncilMark(game, 1, CouncilMarks.Exposed));
            Assert.AreEqual(1, CouncilMark(game, 2, CouncilMarks.Exposed));
            Assert.IsTrue(card.HasIcon("黑眼"));
            BtFixture.Action(game);
            Assert.IsFalse(game.PlayerActionService.ActivateAbility(card, ability, null));
            Assert.AreEqual(mana - 1, game.PlayerManager.GetAvailableMana(1));
            game.EffectEngine.ExpireTurnEndEffects(game.TurnManager.TurnCount);
            Assert.IsFalse(card.HasIcon("黑眼"));
        }

        [Scenario("SCN-WM066-BOUNDARY-86CD0656BD")]
        [Scenario("SCN-WM066-BOUNDARY-B33BB3FE39")]
        public void TestWM066_真实封印只收自身或旁观之一并在所选地区生成梦魇()
        {
            foreach (var (self, purple, ownHost) in new[]
                { (false, false, true), (false, true, false), (false, true, true), (true, true, true) })
            {
                var game = GameWithAreas(2);
                var card = self ? BtFixture.Hand(game, "WM066_yuanchumuzhebeilasikesi") :
                    JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM066_yuanchumuzhebeilasikesi"));
                var sealedCard = self ? card : game.CardManager.CreateCardInstance(JzWmFixture.Probe("wm066_other"), 2);
                var host = JzWmFixture.Field(game, JzWmFixture.Probe("wm066_host"), ownHost ? 1 : 2);
                if (purple) JzWmFixture.Asset(game, 1, CardColor.Purple);
                var input = TestGateway.InstallAny(game, new PendingGateway());
                Assert.IsTrue(game.TurnManager.SealCard(sealedCard, host));
                Assert.AreEqual(CardZone.SealedZone, sealedCard.CurrentZone);
                if (!purple || !ownHost)
                {
                    Assert.IsTrue(game.StackManager.IsEmpty);
                    Assert.AreEqual(0, input.PendingCount);
                    continue;
                }
                string destination = JzWmFixture.Area(game, 1);
                var selection = input.PendingRequestAt(0);
                if (selection != null)
                {
                    Assert.IsTrue(selection.OptionUids.Contains(destination));
                    input.AnswerAt(0, destination);
                }
                BtFixture.AssertStacked(game, card);
                Assert.AreEqual(1, game.StackManager.Entries.Count(entry =>
                    entry.SourceCardUid == card.UID && (entry.EffectDataEffect?.EffectId?.StartsWith("WM066_3") ?? false)));
                JzWmFixture.Settle(game);
                Assert.AreEqual(1, game.ZoneManager.GetZoneCards(CardZone.AreaZone, 1)
                    .Count(token => token.ZoneDetailId == destination && token.PlayerTemplate?.UID == "TK005_mengyan"));
                Assert.AreEqual(0, input.PendingCount);
            }
        }

        private static GameInitializer GameWithAreas(int areaCount, AutoAnswerGateway gateway = null)
        {
            var g = new GameInitializer { DebugSeed = 20261128 };
            g.InitializeAll();
            g.StartMatch();
            g.PlayerActionService.SetupInitialAreas(areaCount);
            g.TurnManager.SetTriggerView(new EnterAllTriggerView());
            TestGateway.Install(g, gateway ?? new AutoAnswerGateway());
            g.TurnManager.FirstPlayerId = 1;
            g.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            g.TurnManager.PriorityPlayerId = 1;
            return g;
        }

        private static CardInstance SetTestCouncil(GameInitializer game, int seat, string uid)
        {
            var template = Godot.ResourceLoader.Load<CouncilCardData>($"res://Cards/Data/CouncilCards/JC/{uid}.tres");
            Assert.IsNotNull(template);
            game.ZoneManager.ClearCouncilZone(seat);
            var council = game.CardManager.CreateCardInstance(template, seat);
            game.ZoneManager.MoveToCouncil(council, seat);
            return council;
        }

        [Scenario("SCN-WM036-BOUNDARY-4CA41011FB")]
        [Scenario("SCN-WM037-BOUNDARY-A84BD29A46")]
        [Scenario("SCN-WM043-BOUNDARY-F395885064")]
        public void TestWM036_WM037_WM043_展示后按本方秘社卡名选择正确类型并放标志()
        {
            foreach (var (uid, council, marker) in new[]
            {
                ("WM036_jinguijin", "MSJC013_jishizhe", "时间标志"),
                ("WM037_daisendejimou", "MSJC013_jishizhe", "时间标志"),
                ("WM043_jingzhundaji", "MSJC014_shaobing", "锁定标志"),
            })
            {
                var game = GameWithAreas(2);
                var shown = BtFixture.Hand(game, uid);
                game.ZoneManager.MoveToDeckBottom(shown, 1);
                var host = JzWmFixture.Field(game, JzWmFixture.Probe("wm_council_mark_host", "人类"));
                var target = JzWmFixture.Field(game, JzWmFixture.Probe("wm_council_mark_target"), 2);
                if (uid.StartsWith("WM036"))
                {
                    target = BtFixture.Hand(game, "WM038_xintulaoyin");
                    game.ZoneManager.AttachAndRegister(target, host);
                    JzWmFixture.Settle(game);
                }
                else if (uid.StartsWith("WM043")) target.SetCovert(true);
                int hostBefore = host.Counters.TryGetValue(marker, out int held) ? held : 0;
                TestGateway.Install(game, new AutoAnswerGateway { PreferUid = target.UID });
                game.TurnManager.SetTriggerView(new RecordingTriggerView { PreferredUid = target.UID });
                SetTestCouncil(game, 2, council);
                var participants = new List<CardInstance> { shown };
                game.TurnManager.EmitPoints.SecretDuelEnded(2, participants);
                Assert.IsTrue(game.StackManager.IsEmpty);
                SetTestCouncil(game, 1, council);
                game.TurnManager.EmitPoints.SecretDuelEnded(0, participants);
                BtFixture.AssertStacked(game, shown);
                Assert.IsFalse(target.Counters.ContainsKey(marker));
                JzWmFixture.Settle(game);
                Assert.AreEqual(1, target.Counters.TryGetValue(marker, out int actual) ? actual : 0, uid);
                Assert.AreEqual(hostBefore, host.Counters.TryGetValue(marker, out int after) ? after : 0);
            }
        }

        [Scenario("SCN-WM009-BOUNDARY-B7E05106FD")]
        public void TestWM009_展示后可拒绝支付并仅在支付后二费入栈消灭附属()
        {
            foreach (bool pay in new[] { false, true })
            {
                var game = BtFixture.Game();
                var card = BtFixture.Hand(game, "WM009_chenguichen");
                game.ZoneManager.MoveToDeckBottom(card, 1);
                var host = JzWmFixture.Field(game, JzWmFixture.Probe("wm009_duel_host", "人类"), 2);
                var attachment = BtFixture.Hand(game, "WM038_xintulaoyin", 2);
                game.ZoneManager.AttachAndRegister(attachment, host);
                JzWmFixture.Settle(game);
                TestGateway.Install(game, new AutoAnswerGateway { ForceChoiceFirst = pay, PreferUid = attachment.UID });
                int mana = game.PlayerManager.GetAvailableMana(1);
                game.TurnManager.EmitPoints.SecretDuelEnded(0, new List<CardInstance> { card });
                Assert.AreEqual(!pay, game.StackManager.IsEmpty);
                Assert.AreEqual(mana - (pay ? 2 : 0), game.PlayerManager.GetAvailableMana(1));
                Assert.AreEqual(CardZone.AttachedZone, attachment.CurrentZone);
                JzWmFixture.Settle(game);
                Assert.AreEqual(pay ? CardZone.Graveyard : CardZone.AttachedZone, attachment.CurrentZone);
                Assert.AreEqual(CardZone.AreaZone, host.CurrentZone);
                Assert.AreEqual(CardZone.Deck, card.CurrentZone);
            }
        }

        [Scenario("SCN-WM010-BOUNDARY-F7B582BD6A")]
        public void TestWM010_推进二牺牲后将合格目标送到拥有者牌库顶()
        {
            var game = BtFixture.Game();
            var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            CouncilMarks.Add(council, game.CardManager, CouncilMarks.Secret);
            var plan = BtFixture.Hand(game, "WM010_jihuasaergongzhidi");
            Assert.IsTrue(game.TurnManager.PlayCard(1, plan.UID, targetCardUid: council.UID, playFaceDown: true));
            JzWmFixture.Settle(game);
            var belowThreshold = JzWmFixture.Probe("wm010_cost_two");
            belowThreshold.Cost = 2;
            var low = JzWmFixture.Field(game, belowThreshold);
            var atThreshold = JzWmFixture.Probe("wm010_cost_three");
            atThreshold.Cost = 3;
            var high = JzWmFixture.Field(game, atThreshold, 2);
            game.ZoneManager.ChangeController(high, 1);
            TestGateway.Install(game, new AutoAnswerGateway { PreferUid = high.UID });
            var view = new RecordingTriggerView { PreferredUid = high.UID };
            game.TurnManager.SetTriggerView(view);
            BtFixture.Action(game);
            Assert.IsTrue(game.TurnManager.AdvancePlan(1, plan.UID, out string first), first);
            Assert.IsTrue(game.StackManager.IsEmpty);
            Assert.IsTrue(game.TurnManager.AdvancePlan(1, plan.UID, out string second), second);
            BtFixture.AssertStacked(game, plan);
            Assert.AreEqual(CardZone.AttachedZone, plan.CurrentZone);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Graveyard, plan.CurrentZone);
            Assert.AreEqual(CardZone.AreaZone, low.CurrentZone);
            Assert.AreEqual(CardZone.Deck, high.CurrentZone);
            Assert.AreEqual(high.UID, game.TurnManager.GetDeckOf(2).First().UID);
        }

        [Scenario("SCN-WM062-BOUNDARY-791FEB57AA")]
        public void TestWM062_本方罪犯先潜伏且选择不移动仍保持潜伏()
        {
            foreach (var (move, distance) in new[] { (false, 1), (true, 1), (true, 2) })
            {
                var game = GameWithAreas(3);
                game.PlayerManager.GrantTemporaryMana(1, 10);
                JzWmFixture.Asset(game, 1, CardColor.Black);
                var target = JzWmFixture.Field(game, JzWmFixture.Probe("wm062_criminal", "罪犯"));
                var enemy = JzWmFixture.Field(game, JzWmFixture.Probe("wm062_enemy", "罪犯"), 2);
                var nonCriminal = JzWmFixture.Field(game, JzWmFixture.Probe("wm062_not_criminal"));
                var card = BtFixture.Hand(game, "WM062_paolu");
                string origin = target.ZoneDetailId;
                string destination = JzWmFixture.Area(game, distance);
                var input = TestGateway.InstallAny(game, new PendingGateway());
                Assert.IsFalse(game.TurnManager.PlayCard(1, card.UID, targetCardUid: enemy.UID));
                Assert.IsFalse(game.TurnManager.PlayCard(1, card.UID, targetCardUid: nonCriminal.UID));
                Assert.IsTrue(game.TurnManager.PlayCard(1, card.UID, targetCardUid: target.UID));
                Assert.IsFalse(target.IsCovert);
                Assert.AreEqual(0, input.PendingCount, "打出时不先选择落点");
                JzWmFixture.Settle(game);
                Assert.IsTrue(target.IsCovert);
                var request = input.PendingRequestAt(0);
                Assert.IsNotNull(request);
                Assert.IsFalse(request.ForceChoice);
                Assert.IsTrue(request.OptionUids.SequenceEqual(new[] { JzWmFixture.Area(game, 1) }));
                Assert.AreEqual(CardZone.Stack, card.CurrentZone);
                input.AnswerAt(0, move ? destination : "");
                Assert.AreEqual(move && distance == 1 ? destination : origin, target.ZoneDetailId);
                Assert.AreEqual(CardZone.Graveyard, card.CurrentZone);
                Assert.IsFalse(game.TurnManager.IsAtomicLocked);
            }
        }

        [Scenario("SCN-WM037-BOUNDARY-88F9F469D9")]
        public void TestWM037_先弃再实际取牌库底两张并按全场四标志选择对抗()
        {
            foreach (var (marks, accept) in new[] { (3, false), (4, false), (4, true) })
            {
                var game = BtFixture.Game();
                var spell = BtFixture.Hand(game, "WM037_daisendejimou");
                var discarded = BtFixture.Hand(game, "WM005_jiangongshijie");
                var first = JzWmFixture.Field(game, JzWmFixture.Probe("wm037_mark1"));
                var second = JzWmFixture.Field(game, JzWmFixture.Probe("wm037_mark2"), 2, 1);
                game.CardManager.AddCounter(first, "时间标志", 2);
                game.CardManager.AddCounter(second, "时间标志", marks - 2);
                var bottom = game.TurnManager.GetDeckOf(1).TakeLast(2).ToArray();
                var input = TestGateway.Install(game, new AutoAnswerGateway { PreferUid = discarded.UID, ForceChoiceFirst = accept });
                JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM006_alansituomanv30"), 2);
                int opposingHand = game.TurnManager.GetHandOf(2).Count;
                Assert.IsTrue(game.PlayerActionService.PlayCard(1, spell.UID));
                Assert.AreEqual(CardZone.Hand, discarded.CurrentZone);
                JzWmFixture.Settle(game);
                Assert.AreEqual(CardZone.Graveyard, discarded.CurrentZone);
                Assert.AreEqual(opposingHand, game.TurnManager.GetHandOf(2).Count, "非抓牌移动不能触发对方 WM006 跟抓");
                if (!accept) Assert.IsTrue(bottom.All(card => card.CurrentZone == CardZone.Hand));
                Assert.AreEqual(marks == 4, input.Requests.Any(r => r.Prompt.Contains("是否") && r.OptionUids.Contains("__direct_yes")));
                Assert.AreEqual(accept, input.Requests.Any(r => r.Prompt.StartsWith("隐秘对抗：秘密选择")));
            }
        }

        [Scenario("SCN-WM037-BOTTOM-REQUIRES-DISCARD-UNLESS-HAND-EMPTY")]
        public void TestWM037_空手按FAQ取牌底_有手牌但未实际弃牌则不取()
        {
            foreach (bool hasDiscardCandidate in new[] { false, true })
            {
                var game = BtFixture.Game();
                foreach (var card in game.TurnManager.GetHandOf(1).ToArray())
                    game.ZoneManager.MoveToGraveyard(card, 1);
                var spell = BtFixture.Hand(game, "WM037_daisendejimou");
                var candidate = hasDiscardCandidate ? BtFixture.Hand(game, "WM005_jiangongshijie") : null;
                var bottom = game.TurnManager.GetDeckOf(1).TakeLast(2).ToArray();
                Assert.AreEqual(2, bottom.Length);
                var input = TestGateway.Install(game, new AutoAnswerGateway { CancelAll = true });
                Assert.IsTrue(game.PlayerActionService.PlayCard(1, spell.UID));
                Assert.AreEqual(hasDiscardCandidate ? 1 : 0, game.TurnManager.GetHandOf(1).Count);
                JzWmFixture.Settle(game);
                Assert.AreEqual(hasDiscardCandidate, input.Requests.Any(r => r.RequestKind == Script.Net.ChoiceRequest.Kind.SelectHandCard));
                if (hasDiscardCandidate) Assert.AreEqual(CardZone.Hand, candidate.CurrentZone);
                foreach (var card in bottom)
                    Assert.AreEqual(hasDiscardCandidate ? CardZone.Deck : CardZone.Hand, card.CurrentZone,
                        "无牌可弃时 FAQ 放行。有牌但弃牌未完成时不能取牌库底");
                Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone);
                Assert.IsFalse(game.TurnManager.IsAtomicLocked);
            }
        }

        [Scenario("SCN-WM038-BOUNDARY-41E358E7D6")]
        public void TestWM038_横置并牺牲邪教徒后仅减下一张同组织的打出费用()
        {
            var game = BtFixture.Game();
            var host = JzWmFixture.Field(game, JzWmFixture.Probe("wm038_discount_host", "人类"));
            var wrong = JzWmFixture.Field(game, JzWmFixture.Probe("wm038_not_cultist"));
            var cultist = JzWmFixture.Field(game, JzWmFixture.Probe("wm038_cultist", "邪教徒"));
            var source = BtFixture.Hand(game, "WM038_xintulaoyin");
            game.ZoneManager.AttachAndRegister(source, host);
            JzWmFixture.Settle(game);
            BtFixture.Action(game);
            var effect = BtFixture.Effect(source, "WM038_3_TapSacCultistDiscount");
            Assert.IsFalse(game.PlayerActionService.ActivateAbility(source, effect, null, -1, wrong.UID));
            Assert.IsFalse(source.IsTapped);
            Assert.IsTrue(game.PlayerActionService.ActivateAbility(source, effect, null, -1, cultist.UID));
            Assert.IsTrue(source.IsTapped);
            Assert.AreEqual(CardZone.Graveyard, cultist.CurrentZone);
            Assert.AreEqual(0, game.EffectEngine.GetCostModification(1, "烬归烬", "鸣钟教派"));
            JzWmFixture.Settle(game);
            Assert.AreEqual(2, game.EffectEngine.GetCostModification(1, "烬归烬", "鸣钟教派"));
            Assert.AreEqual(0, game.EffectEngine.GetCostModification(1, "精准打击", "国家机构"));
            Assert.AreEqual(0, game.EffectEngine.GetCostModification(1, "烬归烬", "鸣钟教派", "现身"));
            BtFixture.Action(game);
            var spell = BtFixture.Hand(game, "WM036_jinguijin");
            int mana = game.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, spell.UID));
            Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(1));
            Assert.AreEqual(0, game.EffectEngine.GetCostModification(1, "烬归烬", "鸣钟教派"));
        }

        [Scenario("SCN-WM064-BOUNDARY-C6D2A5A9C0")]
        [Scenario("SCN-WM064-REVEAL-USES-CURRENT-INSTANCE-CATEGORY")]
        public void TestWM064_本方暗藏者可选且只按结算时的实例类别现身()
        {
            foreach (var (printedCriminal, changeAfterActivation) in new[]
                     { (false, false), (true, false), (false, true), (true, true) })
            {
                var game = BtFixture.Game();
                var host = JzWmFixture.Field(game, JzWmFixture.Probe("wm064_reveal_host", "人类"));
                var target = JzWmFixture.Field(game, JzWmFixture.Probe("wm064_hidden", printedCriminal ? "罪犯" : "人类"), 1, 1);
                target.SetCovert(true);
                var payment = JzWmFixture.Field(game, JzWmFixture.Probe("wm064_payment", "罪犯"));
                var source = BtFixture.Hand(game, "WM064_jumangwenshen");
                game.ZoneManager.AttachAndRegister(source, host);
                JzWmFixture.Settle(game);
                BtFixture.Action(game);
                var effect = BtFixture.Effect(source, "WM064_3_RevealCriminalCovert");
                int mana = game.PlayerManager.GetAvailableMana(1);
                Assert.IsTrue(game.PlayerActionService.ActivateAbility(source, effect, target, -1, payment.UID));
                Assert.AreEqual(mana - 1, game.PlayerManager.GetAvailableMana(1));
                Assert.AreEqual(CardZone.Graveyard, payment.CurrentZone);
                Assert.IsTrue(source.IsTapped);
                Assert.IsFalse(host.IsTapped);
                Assert.IsTrue(target.IsCovert);
                if (changeAfterActivation)
                {
                    int version = target.VersionId;
                    target.Grant(printedCriminal ? "SubCategoryRemove" : "SubCategory", "罪犯", 1);
                    Assert.AreEqual(version, target.VersionId, "隔离类别变化与目标换版");
                }
                JzWmFixture.Settle(game);
                Assert.AreEqual(!(printedCriminal ^ changeAfterActivation), target.IsCovert);
            }
        }

        [Scenario("SCN-WM063-BOUNDARY-B9F15E1300")]
        [Scenario("SCN-WM063-BOUNDARY-BE9607561E")]
        [Scenario("SCN-WM063-BOUNDARY-867D17D0E3")]
        public void TestWM063_对手有隐秘才可发动且三种代价与效果均按发动者结算()
        {
            var ids = new[] { "WM063_1_DiscardSorceryDraw", "WM063_2_DiscardCharacterCurb", "WM063_3_DiscardAttachmentPlaceBlackBlade" };
            for (int mode = 0; mode < ids.Length; mode++)
            {
                var game = BtFixture.Game();
                var market = BtFixture.Hand(game, "WM063_heishi");
                game.ZoneManager.AttachAndRegister(market, CouncilMarks.GetCouncil(game.ZoneManager, 1));
                var target = JzWmFixture.Field(game, JzWmFixture.Probe("wm063_marker_target"), 1);
                var material = new[] { BtFixture.Hand(game, "WM083_yinmiduikang", 2),
                    BtFixture.Hand(game, "WM005_jiangongshijie", 2), BtFixture.Hand(game, "WM038_xintulaoyin", 2) };
                var input = TestGateway.Install(game, new AutoAnswerGateway { PreferUid = material[mode].UID });
                game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionSecond;
                game.TurnManager.PriorityPlayerId = 2;
                string area = JzWmFixture.Area(game, 1);
                game.AreaManager.AddPowerMark(area, 1, 3);
                int mana = game.PlayerManager.GetAvailableMana(2);
                string targetUid = mode == 2 ? target.UID : null;
                var denied = game.TurnManager.ActivateAbilityWithChoicesAsync(2, market.UID, ids[mode], targetUid, -1);
                Assert.IsTrue(denied.IsCompleted && !denied.Result);
                Assert.AreEqual(CardZone.Hand, material[mode].CurrentZone);
                Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(2));
                Assert.IsTrue(game.StackManager.IsEmpty);

                CouncilMarks.Add(game.ZoneManager, game.CardManager, 2, CouncilMarks.Secret, 1);
                input.Requests.Clear();
                int before = game.TurnManager.GetHandOf(2).Count;
                int controllerHand = game.TurnManager.GetHandOf(1).Count;
                var allowed = game.TurnManager.ActivateAbilityWithChoicesAsync(2, market.UID, ids[mode], targetUid, -1);
                Assert.IsTrue(allowed.IsCompleted && allowed.Result, ids[mode]);
                Assert.AreEqual(2, game.StackManager.Entries.Single().ControllerId);
                var costRequest = input.Requests.First(r => r.OptionUids.Contains(material[mode].UID));
                Assert.IsTrue(material.Where((_, index) => index != mode).All(card => !costRequest.OptionUids.Contains(card.UID)));
                Assert.AreEqual(mana - (mode == 0 ? 2 : 1), game.PlayerManager.GetAvailableMana(2));
                Assert.AreEqual(CardZone.Graveyard, material[mode].CurrentZone);
                Assert.AreEqual(before - 1, game.TurnManager.GetHandOf(2).Count);
                JzWmFixture.Settle(game);
                Assert.AreEqual(controllerHand, game.TurnManager.GetHandOf(1).Count);
                Assert.AreEqual(before - (mode == 0 ? 0 : 1), game.TurnManager.GetHandOf(2).Count);
                Assert.AreEqual(mode == 1 ? 1 : 3, game.AreaManager.GetPowerMark(area, 1));
                Assert.AreEqual(mode == 2 ? 1 : 0, target.Counters.TryGetValue("黑刀", out int count) ? count : 0);
            }
        }

        [Scenario("SCN-WM044-BOUNDARY-260C2DEE1D")]
        public void TestWM044_哨兵控制进场触发只锁暗藏者()
        {
            foreach (bool withSentinel in new[] { false, true })
            {
                var game = BtFixture.Game();
                var council = withSentinel ? SetTestCouncil(game, 1, "MSJC014_shaobing") : CouncilMarks.GetCouncil(game.ZoneManager, 1);
                var hidden = JzWmFixture.Field(game, JzWmFixture.Probe("wm044_hidden"), 2);
                hidden.SetCovert(true);
                var faceUp = JzWmFixture.Field(game, JzWmFixture.Probe("wm044_face_up"), 2);
                var source = BtFixture.Hand(game, "WM044_qingbaofenxizhongxin");
                game.ZoneManager.AttachAndRegister(source, council);
                Assert.AreEqual(withSentinel, game.StackManager.Entries.Any(entry =>
                    entry.EffectDataEffect?.EffectId == "WM044_4_LockCovertIfSentinel"));
                Assert.IsFalse(hidden.Counters.ContainsKey("锁定标志"));
                JzWmFixture.Settle(game);
                Assert.AreEqual(withSentinel ? 1 : 0, hidden.Counters.TryGetValue("锁定标志", out int count) ? count : 0);
                Assert.IsFalse(faceUp.Counters.ContainsKey("锁定标志"));
            }
        }

        [Scenario("SCN-R187-HISTORY")]
        public void TestWM044_公开记录不区分潜伏前是否为地区附属()
        {
            string reference = null;
            foreach (bool attachment in new[] { false, true })
            {
                var game = BtFixture.Game();
                var council = SetTestCouncil(game, 1, "MSJC014_shaobing");
                var target = BtFixture.Hand(game, attachment ? "JZ072_daoheshenshetongzi" : "JC125_wuzhiluren", 2);
                string area = JzWmFixture.Area(game);
                if (attachment) game.ZoneManager.AttachAndRegister(target, null, area);
                else game.ZoneManager.MoveToArea(target, area, 2);
                target.SetCovert(true);
                game.ZoneManager.AttachAndRegister(BtFixture.Hand(game, "WM044_qingbaofenxizhongxin"), council);
                Assert.AreEqual(target.UID, game.StackManager.Entries.Single(entry =>
                    entry.EffectDataEffect?.EffectId == "WM044_4_LockCovertIfSentinel").TargetCardUid);
                foreach (int seat in new[] { 1, 2 })
                {
                    var row = game.BuildSnapshotFor(seat).PublicHistory.Single(e =>
                        e.PublicEffectId == "WM044_4_LockCovertIfSentinel");
                    Assert.IsTrue(row.TargetText?.Contains("暗藏者") == true);
                    reference ??= row.TargetText;
                    Assert.AreEqual(reference, row.TargetText);
                }
            }
        }

        [Scenario("SCN-WM007-BOUNDARY-55F9B99E2D")]
        public void TestWM007_真实对抗后黄色或两个心灵都能横置敌方角色()
        {
            foreach (string assets in new[] { "单心", "黄", "双心" })
            {
                var game = GameWithAreas(2);
                var shown = BtFixture.Hand(game, "WM007_tianguozhihuo");
                game.ZoneManager.MoveToDeckBottom(shown, 1);
                var target = JzWmFixture.Field(game, JzWmFixture.Probe("wm007_duel_target"), 2);
                if (assets == "黄") JzWmFixture.Asset(game, 1, CardColor.Yellow);
                else
                {
                    JzWmFixture.Asset(game, 1, CardColor.Brown, MagicDomain.Mind);
                    if (assets == "双心") JzWmFixture.Asset(game, 1, CardColor.Brown, MagicDomain.Mind);
                }
                game.TurnManager.EmitPoints.SecretDuelEnded(0, new List<CardInstance> { shown });
                Assert.IsFalse(target.IsTapped);
                Assert.AreEqual(assets == "单心", game.StackManager.IsEmpty, assets);
                JzWmFixture.Settle(game);
                Assert.AreEqual(assets != "单心", target.IsTapped, assets);
            }
        }

        private static EffectData Find(PlayerCardData t, string effectId)
        {
            Assert.IsNotNull(t, "模板必须存在");
            var e = t.EffectDataList.FirstOrDefault(x => x.EffectId == effectId);
            Assert.IsNotNull(e, $"{t.UID} 缺少效果节点 {effectId}");
            return e;
        }

        private static CardInstance Trauma(GameInitializer g, int pid, int areaIndex, int amount)
        {
            var c = JzWmFixture.Field(g, JzWmFixture.Probe($"p_trauma_{pid}_{areaIndex}_{amount}", "人类"), pid, areaIndex);
            g.CardManager.AddCounter(c, CardInstance.TraumaMarkCounter, amount);
            return c;
        }

        private static StackEntry EntryOf(GameInitializer g, CardInstance card)
            => g.StackManager.Entries.FirstOrDefault(e => e.SourceCardUid == card.UID);

        private static int CouncilMark(GameInitializer g, int pid, string mark)
        {
            var council = CouncilMarks.GetCouncil(g.ZoneManager, pid);
            if (council?.Counters == null) return 0;
            return council.Counters.TryGetValue(mark, out int n) ? n : 0;
        }

        private sealed class FixedChoiceRandom(int index) : Script.Game.IRandomSource
        {
            public int Next(int maxExclusive) => System.Math.Min(index, System.Math.Max(0, maxExclusive - 1));
            public int Next(int minInclusive, int maxExclusive) => minInclusive + Next(maxExclusive - minInclusive);
            public void Shuffle<T>(System.Collections.Generic.IList<T> list) { }
        }

        [Scenario("SCN-WM069-SEALED-HOST-SUPPRESSION")]
        public void TestWM069_封印角色后只压制当次宿主且到期恢复()
        {
            const string icons = "黑眼,白眼,黑刀,白刀,黑星,白星";
            foreach (string branch in new[] { "无防御宿主", "有防御宿主", "无紫", "非角色宿主", "宿主换版" })
            {
                var game = GameWithAreas(1);
                string area = JzWmFixture.Area(game);
                if (branch != "无紫") JzWmFixture.Asset(game, 1, CardColor.Purple);
                var source = BtFixture.Hand(game, "WM069_rudongdezaihuo");
                var template = JzWmFixture.Probe("wm069_host", "人类");
                if (branch == "无防御宿主") template.Defense = -1;
                template.Investigation = template.Strength = template.Power = 1;
                template.FirstStrikeInvestigation = template.FirstStrikeStrength = template.FirstStrikePower = 1;
                var role = JzWmFixture.Field(game, template, 2);
                var bystander = JzWmFixture.Field(game, JzWmFixture.Probe("wm069_bystander"), 1);
                game.CardManager.AddCounter(role, "黑刀", 1);
                if (branch == "有防御宿主") game.CardManager.AddCounter(role, GameMarkers.Defense, 1);
                int originalIcons = IconCountRule.CountOnCard(role, icons);
                int originalDefense = role.CurrentDefense;
                Assert.AreEqual(7, originalIcons, "包含六类图标及黑刀标志");
                var host = branch == "非角色宿主" ? CouncilMarks.GetCouncil(game.ZoneManager, 2) : role;
                Assert.IsTrue(game.TurnManager.SealCard(source, host));
                if (branch == "宿主换版")
                {
                    Assert.IsNotNull(EntryOf(game, source));
                    game.ZoneManager.MoveCard(role, CardZone.Hand, 2);
                    game.ZoneManager.MoveToArea(role, area, 2);
                }
                JzWmFixture.Settle(game);
                Assert.IsFalse(game.EffectEngine.IsTextBlank(bystander), branch);
                bool suppressed = branch is "无防御宿主" or "有防御宿主";
                Assert.AreEqual(suppressed, game.EffectEngine.IsTextBlank(role), branch);
                if (!suppressed)
                {
                    int expectedIcons = branch == "宿主换版" ? originalIcons - 1 : originalIcons;
                    Assert.AreEqual(expectedIcons, IconCountRule.CountOnCard(role, icons), branch);
                    continue;
                }
                Assert.AreEqual(CardZone.AreaZone, role.CurrentZone, branch);
                Assert.AreEqual(originalDefense, role.CurrentDefense, branch);
                Assert.AreEqual(0, IconCountRule.CountOnCard(role, icons));
                Assert.AreEqual(1, role.Counters["黑刀"]);
                if (branch == "有防御宿主") Assert.AreEqual(1, role.Counters[GameMarkers.Defense]);
                game.EffectEngine.ReapplySuppressions();
                Assert.IsTrue(game.EffectEngine.IsTextBlank(role), "重算仍保留当回合效果");
                Assert.AreEqual(originalDefense, role.CurrentDefense, branch);
                game.EffectEngine.ExpireTurnEndEffects(game.EffectEngine.CurrentTurn);
                Assert.IsFalse(game.EffectEngine.IsTextBlank(role));
                Assert.AreEqual(originalIcons, IconCountRule.CountOnCard(role, icons));
                Assert.AreEqual(originalDefense, role.CurrentDefense, branch);
            }
        }

        [Scenario("SCN-WM070-AREA-ARRIVAL", "AREA_ARRIVAL_REVEAL")]
        public void TestWM070_进入地区按当前图标取值并持续压制到回合结束()
        {
            foreach (string route in new[] { "打出", "付费现身", "效果现身", "移动" })
            {
                var game = GameWithAreas(2);
                string area = JzWmFixture.Area(game);
                var source = BtFixture.Hand(game, "WM070_siqi");
                if (route == "移动")
                {
                    game.TurnManager.SetRandomSource(new FixedChoiceRandom(1));
                    game.ZoneManager.MoveToArea(source, JzWmFixture.Area(game, 1), 1);
                    JzWmFixture.Settle(game);
                    Assert.AreNotEqual(area, source.ZoneDetailId);
                }
                game.TurnManager.SetRandomSource(new FixedChoiceRandom(0));
                var targetData = JzWmFixture.Probe("stars");
                targetData.Power = 2;
                targetData.FirstStrikePower = 1;
                var target = JzWmFixture.Field(game, targetData, 2);
                game.CardManager.AddCounter(target, "黑星", 1);
                TestGateway.Install(game, new AutoAnswerGateway { PreferUid = target.UID });
                int sourceStars = IconCountRule.CountOnCard(source, "黑星,白星");
                if (route is "打出" or "付费现身")
                {
                    JzWmFixture.Asset(game, 1, CardColor.Purple);
                    JzWmFixture.Asset(game, 1, CardColor.Purple);
                    game.PlayerManager.GrantTemporaryMana(1, source.PlayerTemplate.Cost);
                }
                if (route is "付费现身" or "效果现身")
                {
                    source.SetCovert(true);
                    game.ZoneManager.MoveToArea(source, area, 1);
                    Assert.IsTrue(game.StackManager.IsEmpty, "暗藏入区不触发");
                    sourceStars = source.PlayerTemplate.Power + source.PlayerTemplate.FirstStrikePower;
                }
                switch (route)
                {
                    case "打出":
                        Assert.IsTrue(game.PlayerActionService.PlayCard(1, source.UID, targetUid: area));
                        break;
                    case "付费现身":
                        Assert.IsTrue(game.PlayerActionService.RevealCovert(1, source.UID));
                        break;
                    case "效果现身":
                        game.CardManager.RevealCard(source);
                        break;
                    case "移动":
                        Assert.IsTrue(game.CardManager.MoveCardToArea(source, area));
                        break;
                }
                JzWmFixture.Settle(game);
                Assert.AreEqual(0, IconCountRule.CountOnCard(target, "黑星,白星"), route);
                Assert.AreEqual(sourceStars + 4, IconCountRule.CountOnCard(source, "黑星,白星"), route);
                Assert.AreEqual(1, target.Counters["黑星"], "图标标志本体仍在");
                target.Grant("Attribute", "势力", 1);
                Assert.AreEqual(0, IconCountRule.CountOnCard(target, "黑星,白星"), "普通后授予仍在失去层之下");
                game.EffectEngine.ExpireTurnEndEffects(game.EffectEngine.CurrentTurn);
                Assert.AreEqual(5, IconCountRule.CountOnCard(target, "黑星,白星"));
                Assert.AreEqual(sourceStars, IconCountRule.CountOnCard(source, "黑星,白星"));
            }
        }

        [Scenario("SCN-WM070-HUMAN-SEAL-PREPAY")]
        public void TestWM070_人类手牌先封印再入栈且无合法代价时不能发动()
        {
            var game = GameWithAreas(2);
            var source = JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM070_siqi"));
            var ability = Find(source.PlayerTemplate, "WM070_3_SealHumanForManeuver");
            JzWmFixture.Settle(game);
            BtFixture.Action(game);
            foreach (var card in game.TurnManager.GetHandOf(1).ToArray())
                game.ZoneManager.MoveToGraveyard(card, 1);
            Assert.IsFalse(game.PlayerActionService.ActivateAbility(source, ability, null));
            Assert.IsTrue(game.StackManager.IsEmpty);
            var human = game.CardManager.CreateCardInstance(JzWmFixture.Probe("human-payment", "人类"), 1);
            game.ZoneManager.MoveToHand(human, 1);
            var input = TestGateway.InstallAny(game, new PendingGateway());
            var attempt = game.TurnManager.ActivateAbilityWithChoicesAsync(1, source.UID, ability.EffectId, null, -1);
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectZoneCard, input.PendingRequestAt(0)?.RequestKind);
            input.AnswerAt(0, null);
            Assert.IsFalse(attempt.GetAwaiter().GetResult());
            Assert.IsFalse(game.TurnManager.IsAtomicLocked);
            Assert.AreEqual(CardZone.Hand, human.CurrentZone);

            attempt = game.TurnManager.ActivateAbilityWithChoicesAsync(1, source.UID, ability.EffectId, null, -1);
            input.AnswerAt(0, human.UID);
            Assert.IsTrue(attempt.GetAwaiter().GetResult());
            Assert.AreEqual(source.UID, human.SealedBy?.UID, "开放响应前封印已完成");
            Assert.IsFalse(source.HasActiveKeyword("机动"), "响应期间机动尚未生效");
            JzWmFixture.Settle(game);
            Assert.IsTrue(source.HasActiveKeyword("机动"));
            game.EffectEngine.ExpireTurnEndEffects(game.EffectEngine.CurrentTurn);
            Assert.IsFalse(source.HasActiveKeyword("机动"));
            Assert.AreEqual(source.UID, human.SealedBy?.UID);
        }

        [Scenario("SCN-WM091-DEATH-COUNTERS-IMMUTABLE")]
        public void TestWM091_两只宝瓶各自按死前快照放置且不受死者换版影响()
        {
            var game = GameWithAreas(2);
            var template = JzWmFixture.Load("WM", "WM091_guandingbaoping");
            var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            var bottles = new[] { game.CardManager.CreateCardInstance(template, 1), game.CardManager.CreateCardInstance(template, 1) };
            foreach (var bottle in bottles) game.ZoneManager.AttachAndRegister(bottle, council);
            var dying = JzWmFixture.Field(game, JzWmFixture.Probe("dying"));
            game.CardManager.AddCounter(dying, "时间标志", 2);
            game.CardManager.AddCounter(dying, "黑星", 1);
            Assert.IsTrue(game.CardManager.ResolveDeath(dying, CardManager.DeathCause.Destroy));
            Assert.AreEqual(2, game.StackManager.Entries.Count(entry => bottles.Any(bottle => bottle.UID == entry.SourceCardUid)));
            game.CardManager.ReturnCardToHand(dying);
            game.ZoneManager.MoveToGraveyard(dying, 1);
            JzWmFixture.Settle(game);
            foreach (var bottle in bottles)
            {
                Assert.AreEqual(2, bottle.Counters.GetValueOrDefault("时间标志"));
                Assert.AreEqual(1, bottle.Counters.GetValueOrDefault("黑星"));
            }
        }

        [Scenario("SCN-WM026-DEATH-RETURN-TRANSFORM")]
        public void TestWM026_正常死亡入墓清创伤后回原地转变并拒绝过期死亡事件()
        {
            foreach (bool versionChanged in new[] { false, true })
            {
                var game = GameWithAreas(2);
                var card = JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM026_guniweier"), 1, 1);
                var area = card.ZoneDetailId;
                game.CardManager.AddCounter(card, "时间标志", 1);
                int version = card.VersionId;
                game.CardManager.DealDamageToInstance(card, 1, isTrauma: true, allowRedirect: false,
                    unpreventable: false, isCombat: false);
                Assert.AreEqual(CardZone.Graveyard, card.CurrentZone, "有正常入墓，结算前尚未转变");
                Assert.IsTrue(card.VersionId > version);
                Assert.IsFalse(card.Counters.ContainsKey("时间标志"));
                Assert.AreEqual(0, card.Trauma);
                Assert.IsNotNull(EntryOf(game, card), "自身死亡应收集回场触发");
                if (versionChanged)
                {
                    game.CardManager.ReturnCardToHand(card);
                    game.ZoneManager.MoveToGraveyard(card, 1);
                }
                JzWmFixture.Settle(game);
                Assert.AreEqual(versionChanged ? CardZone.Graveyard : CardZone.AreaZone, card.CurrentZone);
                Assert.AreEqual(!versionChanged, card.IsTransformed);
                if (!versionChanged)
                {
                    Assert.AreEqual(area, card.ZoneDetailId);
                    Assert.IsTrue(card.HasActiveKeyword("灵体"));
                    Assert.IsFalse(card.Counters.ContainsKey("时间标志"));
                }
            }
        }

        [Scenario("SCN-WM058-ENEMY-CARD-PLAY-TAX")]
        public void TestWM058_敌方卡牌指定罪犯后由打出者追加付费或终止()
        {
            foreach (var (available, accepts) in new[] { (true, true), (true, false), (false, false) })
            {
                var game = GameWithAreas(2);
                var input = TestGateway.Install(game, new AutoAnswerGateway { ForceChoiceFirst = accepts });
                var source = JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM058_tanhuangdaoqiansi"));
                var target = JzWmFixture.Field(game, JzWmFixture.Probe("criminal", "罪犯"));
                var prison = BtFixture.Hand(game, "WM096_hupoqiulong", 2);
                var loyalty = JzWmFixture.Asset(game, 2, CardColor.Brown, MagicDomain.Star);
                loyalty.SetTapped(true);
                game.PlayerManager.GrantTemporaryMana(2, prison.PlayerTemplate.Cost + (available ? 1 : 0));
                game.PlayerManager.GrantTemporaryMana(1, 2);
                game.TurnManager.FirstPlayerId = 2;
                game.TurnManager.PriorityPlayerId = 2;
                Assert.IsTrue(game.PlayerActionService.PlayCard(2, prison.UID, targetCardUid: target.UID));
                Assert.IsNotNull(EntryOf(game, source), "卡牌取目标应入栈征收");
                JzWmFixture.Settle(game);
                Assert.AreEqual(accepts ? CardZone.AttachedZone : CardZone.Graveyard, prison.CurrentZone);
                Assert.AreEqual(available ? 1 : 0, input.CountOf(Script.Net.ChoiceRequest.Kind.ForceChoice));
                if (available)
                    Assert.AreEqual(2, input.LastOf(Script.Net.ChoiceRequest.Kind.ForceChoice).PlayerId);
                Assert.AreEqual(available && !accepts ? 1 : 0, game.PlayerManager.GetTemporaryMana(2));
                Assert.AreEqual(2, game.PlayerManager.GetTemporaryMana(1));
            }
        }

        [Scenario("SCN-WM058-ENEMY-CARD-PLAY-TAX")]
        public void TestWM058_拒付终止事务牌且敌方能力取目标不征收()
        {
            var game = GameWithAreas(2);
            var input = TestGateway.Install(game, new AutoAnswerGateway { ForceChoiceFirst = false });
            var source = JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM058_tanhuangdaoqiansi"));
            source.SetTapped(true);
            var spell = BtFixture.Hand(game, "WM007_tianguozhihuo", 2);
            JzWmFixture.Asset(game, 2, CardColor.Yellow);
            JzWmFixture.Asset(game, 2, CardColor.Yellow);
            game.TurnManager.FirstPlayerId = 2;
            game.TurnManager.PriorityPlayerId = 2;
            Assert.IsTrue(game.TurnManager.PlayCard(2, spell.UID, targetCardUid: source.UID, freePlay: true));
            Assert.IsNotNull(EntryOf(game, source), "本卡也是本方罪犯");
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone);
            Assert.AreEqual(CardZone.AreaZone, source.CurrentZone, "被终止的事务不造成伤害");

            input.PreferUid = source.UID;
            var helicopter = JzWmFixture.Field(game, JzWmFixture.Load("JZ", "JZ045_jingyongzhishengji"), 2);
            Assert.AreEqual(source.UID, EntryOf(game, helicopter)?.TargetCardUid);
            Assert.IsNull(EntryOf(game, source), "敌方进场触发指定罪犯不征收");
            JzWmFixture.Settle(game);
            Assert.AreEqual(1, input.CountOf(Script.Net.ChoiceRequest.Kind.ForceChoice));
        }

        [Scenario("SCN-WM058-BOUNDARY-285275A118")]
        public void TestWM058_效果现身只清本地区敌方势力()
        {
            var game = GameWithAreas(2);
            var card = game.CardManager.CreateCardInstance(JzWmFixture.Load("WM", "WM058_tanhuangdaoqiansi"), 1);
            var origin = JzWmFixture.Area(game);
            var far = JzWmFixture.Area(game, 1);
            card.SetCovert(true);
            game.ZoneManager.MoveToArea(card, origin, 1);
            game.AreaManager.AddPowerMark(origin, 2, 2);
            game.AreaManager.AddPowerMark(far, 1, 1);
            game.AreaManager.AddPowerMark(far, 2, 1);
            game.CardManager.RevealCard(card);
            JzWmFixture.Settle(game);
            Assert.AreEqual(0, game.AreaManager.GetPowerMark(origin, 2));
            Assert.AreEqual(0, game.AreaManager.GetPowerMark(far, 2), "双方标志按规则已相消");
            game.AreaManager.AddPowerMark(origin, 1, 2);
            game.AreaManager.AddPowerMark(far, 2, 1);
            card.SetCovert(true);
            game.CardManager.RevealCard(card);
            JzWmFixture.Settle(game);
            Assert.AreEqual(2, game.AreaManager.GetPowerMark(origin, 1), "自己的标志不移除");
            Assert.AreEqual(1, game.AreaManager.GetPowerMark(far, 2), "异区敌方标志不移除");
        }

        [Scenario("SCN-WM015-CONTEST-CHOICE-ORDER")]
        public void TestWM015_按行动顺位在每次适用对抗前独立确认图标用途()
        {
            var game = GameWithAreas(2);
            var input = TestGateway.InstallAny(game, new PendingGateway());
            game.CombatManager.InputGateway = input;
            var template = JzWmFixture.Load("WM", "WM015_shentanleimengdehamite");
            var first = JzWmFixture.Field(game, template);
            var second = JzWmFixture.Field(game, template, 2);
            first.Grant("Attribute", "先手战斗", 3);
            second.Grant("Attribute", "先手战斗", 2);
            game.TurnManager.FirstPlayerId = 2;
            game.PlayerManager.SetFirstPlayer(2);
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.CombatPower;
            string area = JzWmFixture.Area(game);
            var power = game.CombatManager.ResolveAreaCombatAsync(CombatManager.CombatType.Power, area, 1);
            var firstRequest = input.PendingRequestAt(0);
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.ForceChoice, firstRequest?.RequestKind);
            Assert.AreEqual(2, firstRequest.PlayerId);
            Assert.AreEqual(0, game.AreaManager.GetPowerMark(area, 2), "回包前不得算分");
            input.AnswerAt(0, EffectEngine.DirectAskYesUid);
            Assert.AreEqual(1, input.PendingRequestAt(0)?.PlayerId);
            input.AnswerAt(0, EffectEngine.DirectAskNoUid);
            power.GetAwaiter().GetResult();
            Assert.AreEqual(3, game.AreaManager.GetPowerMark(area, 2), "黑刀1与先手白刀2均计入");
            Assert.AreEqual(0, IconCountRule.CountOnCard(second, "黑星,白星"), "只影响当前对抗计算");

            CouncilMarks.Add(CouncilMarks.GetCouncil(game.ZoneManager, 1), game.CardManager, CouncilMarks.Exposed, 1);
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.CombatInvestigation;
            var investigation = game.CombatManager.ResolveAreaCombatAsync(CombatManager.CombatType.Investigation, area, 1);
            Assert.AreEqual(2, input.PendingRequestAt(0)?.PlayerId, "调查另行决定，不沿用势力选择");
            input.AnswerAt(0, EffectEngine.DirectAskNoUid);
            investigation.GetAwaiter().GetResult();
            Assert.AreEqual(3, input.CountOf(Script.Net.ChoiceRequest.Kind.ForceChoice), "有暴露的一方不询问");
            Assert.AreEqual(0, input.PendingCount);
        }

        [Scenario("SCN-WM071-END-STEP-SEARCH-DESTINATIONS")]
        public void TestWM071_结束步骤检索按选择去向且待答期间不迁区()
        {
            foreach (string destination in new[] { "手牌", "封印", "暗藏进场", null })
            {
                var game = GameWithAreas(2);
                game.TurnManager.SetRandomSource(new FixedChoiceRandom(0));
                var input = TestGateway.InstallAny(game, new PendingGateway());
                var source = JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM071_beilandanna"));
                var host = JzWmFixture.Field(game, JzWmFixture.Probe("legal-host"), 2, 1);
                var candidate = game.CardManager.CreateCardInstance(JzWmFixture.Probe("dream-character", "梦境"), 1);
                game.ZoneManager.MoveToDeckTop(candidate, 1);
                var rejected = game.CardManager.CreateCardInstance(JzWmFixture.Probe("ordinary", "人类"), 1);
                game.ZoneManager.MoveToDeckTop(rejected, 1);
                Assert.IsTrue(game.StackManager.IsEmpty);
                game.TurnManager.CurrentPhase = TurnManager.TurnPhase.EndCleanup;
                JzWmFixture.Invoke(game, "DoCleanup");
                Assert.IsNotNull(EntryOf(game, source), "结束步骤应收集实卡的检索");
                string triggeringArea = source.ZoneDetailId;
                JzWmFixture.Invoke(game, "ResolveStackTop");
                var search = input.PendingRequestAt(0);
                Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectDeckCard, search?.RequestKind);
                Assert.IsTrue(search.OptionUids.Contains(candidate.UID));
                Assert.IsFalse(search.OptionUids.Contains(rejected.UID));
                input.AnswerAt(0, candidate.UID);
                Assert.AreEqual(Script.Net.ChoiceRequest.Kind.ForceChoice, input.PendingRequestAt(0)?.RequestKind);
                Assert.AreEqual(CardZone.Deck, candidate.CurrentZone);
                Assert.IsTrue(game.TurnManager.IsAtomicLocked);
                if (destination == "暗藏进场")
                {
                    game.TurnManager.SetRandomSource(new FixedChoiceRandom(1));
                    Assert.IsTrue(game.CardManager.MoveCardToArea(source, JzWmFixture.Area(game, 1)));
                    Assert.AreNotEqual(triggeringArea, source.ZoneDetailId);
                }
                input.AnswerAt(0, destination);
                if (destination == "封印")
                {
                    Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectTarget, input.PendingRequestAt(0)?.RequestKind);
                    Assert.IsTrue(input.PendingRequestAt(0).OptionUids.Contains(host.UID));
                    input.AnswerAt(0, host.UID);
                    Assert.AreEqual(host.UID, candidate.SealedBy?.UID);
                }
                else if (destination == "暗藏进场")
                {
                    Assert.AreEqual(CardZone.AreaZone, candidate.CurrentZone);
                    Assert.AreEqual(triggeringArea, candidate.ZoneDetailId);
                    Assert.IsTrue(candidate.IsCovert);
                }
                else Assert.AreEqual(destination == "手牌" ? CardZone.Hand : CardZone.Deck, candidate.CurrentZone);
                Assert.IsFalse(game.TurnManager.IsAtomicLocked);
            }
        }

        [Scenario("SCN-WM006-DYNAMIC-DEFENSE-AND-DUEL")]
        public void TestWM006_其他本方三个子类别的并集同时用于防御与隐秘对抗()
        {
            var game = GameWithAreas(2);
            var template = JzWmFixture.Load("WM", "WM006_alansituomanv30");
            var source = JzWmFixture.Field(game, template);
            var first = JzWmFixture.Field(game, JzWmFixture.Probe("internet-media", "互联网", "媒体"));
            JzWmFixture.Field(game, JzWmFixture.Probe("outside-engineer", "工程师"), 1, 1);
            JzWmFixture.Field(game, JzWmFixture.Probe("enemy-engineer", "工程师"), 2);
            JzWmFixture.Field(game, JzWmFixture.Probe("unrelated"));
            Assert.AreEqual(template.Defense + 2, source.CurrentDefense);
            game.CardManager.ReturnCardToHand(first);
            Assert.AreEqual(template.Defense + 1, source.CurrentDefense);
            var virtualAttachment = Godot.ResourceLoader.Load<PlayerCardData>(
                "res://Cards/Data/PlayerCards/CQ/CQ039_chaoyuanyu.tres");
            game.ZoneManager.MoveToScore(game.CardManager.CreateCardInstance(virtualAttachment, 2), 2);
            Assert.AreEqual(template.Defense + 1, source.CurrentDefense);
            game.ZoneManager.MoveToScore(game.CardManager.CreateCardInstance(virtualAttachment, 1), 1);
            Assert.AreEqual(template.Defense + 2, source.CurrentDefense, "同一虚拟附属有两个符合的子类别也只计一次");

            foreach (int seat in new[] { 1, 2 })
            {
                foreach (var c in game.TurnManager.GetHandOf(seat).ToArray())
                    game.ZoneManager.MoveToGraveyard(c, seat);
                var show = JzWmFixture.Probe($"duel-{seat}");
                show.Cost = 2;
                game.ZoneManager.MoveToDeckTop(game.CardManager.CreateCardInstance(show, seat), seat);
            }
            var duel = BtFixture.Hand(game, "WM083_yinmiduikang");
            BtFixture.Action(game);
            Assert.IsTrue(game.TurnManager.PlayCard(1, duel.UID, freePlay: true));
            JzWmFixture.Settle(game);
            Assert.AreEqual(1, CouncilMark(game, 1, CouncilMarks.Secret), "同费展示牌由 +X 分出胜负");
            Assert.AreEqual(0, CouncilMark(game, 2, CouncilMarks.Secret));
        }

        [Scenario("SCN-WM059-AREA-ARRIVAL-REVEAL", "AREA_ARRIVAL_REVEAL")]
        public void TestWM059_效果现身和跨区移动各触发一次且同区移动不触发()
        {
            var game = GameWithAreas(2);
            var role = game.CardManager.CreateCardInstance(JzWmFixture.Load("WM", "WM059_yuyetufu"), 1);
            role.SetCovert(true);
            string origin = JzWmFixture.Area(game);
            string other = JzWmFixture.Area(game, 1);
            game.ZoneManager.MoveToArea(role, origin, 1);
            CardInstance Enemy(int cost, int area)
            {
                var data = JzWmFixture.Probe($"enemy-{cost}-{area}");
                data.Cost = cost;
                return JzWmFixture.Field(game, data, 2, area);
            }
            var cheap = Enemy(1, 0);
            var costly = Enemy(2, 0);
            var distant = Enemy(0, 1);
            game.CardManager.RevealCard(role);
            Assert.AreEqual(1, game.StackManager.Entries.Count(e => e.SourceCardUid == role.UID));
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Graveyard, cheap.CurrentZone);
            Assert.AreEqual(CardZone.AreaZone, costly.CurrentZone);
            Assert.AreEqual(CardZone.AreaZone, distant.CurrentZone);

            var remaining = Enemy(0, 0);
            Assert.IsTrue(game.CardManager.MoveCardToArea(role, origin));
            Assert.IsTrue(game.StackManager.IsEmpty);
            Assert.AreEqual(CardZone.AreaZone, remaining.CurrentZone);
            Assert.IsTrue(game.CardManager.MoveCardToArea(role, other));
            Assert.AreEqual(1, game.StackManager.Entries.Count(e => e.SourceCardUid == role.UID));
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Graveyard, distant.CurrentZone);
        }

        [Scenario("SCN-WM059-AREA-ARRIVAL-REVEAL", "AREA_ARRIVAL_REVEAL")]
        public void TestWM059_正常打出和付费现身各消灭一次()
        {
            foreach (bool reveal in new[] { false, true })
            {
                var game = GameWithAreas(2);
                string area = JzWmFixture.Area(game);
                var victimData = JzWmFixture.Probe("cheap-enemy");
                victimData.Cost = 1;
                var victim = JzWmFixture.Field(game, victimData, 2);
                var role = BtFixture.Hand(game, "WM059_yuyetufu");
                var loyalty = JzWmFixture.Probe("matching-asset");
                loyalty.Colors.Add(role.PlayerTemplate.ColorLoyaltyRequirements[0].Color);
                game.ZoneManager.MoveToAsset(game.CardManager.CreateCardInstance(loyalty, 1), 1);
                game.PlayerManager.GrantTemporaryMana(1, role.PlayerTemplate.Cost);
                if (reveal)
                {
                    role.SetCovert(true);
                    game.ZoneManager.MoveToArea(role, area, 1);
                    Assert.IsTrue(game.StackManager.IsEmpty, "背面落点本身尚未触发");
                    Assert.IsTrue(game.PlayerActionService.RevealCovert(1, role.UID));
                }
                else Assert.IsTrue(game.PlayerActionService.PlayCard(1, role.UID, targetUid: area));
                Assert.AreEqual(CardZone.AreaZone, victim.CurrentZone, "响应期间尚未消灭目标");
                JzWmFixture.Settle(game);
                Assert.IsFalse(role.IsCovert);
                Assert.AreEqual(CardZone.Graveyard, victim.CurrentZone);
                Assert.IsTrue(game.StackManager.IsEmpty);
            }
        }

        [Scenario("SCN-WM090-THREE-MODES")]
        public void TestWM090_真实打出三种模式各自只做所选动作()
        {
            foreach (var (mode, secretPlan) in new[] { (0, false), (1, false), (1, true), (2, false) })
            {
                var game = GameWithAreas(2);
                var input = new AutoAnswerGateway { ModeChoice = mode };
                TestGateway.Install(game, input);
                var spell = BtFixture.Hand(game, "WM090_chayezhanbufa");
                Assert.IsTrue(spell.HasActiveKeyword("非资产"));
                Assert.IsFalse(game.PlayerActionService.EstablishAsset(1, spell.UID));
                Assert.AreEqual(CardZone.Hand, spell.CurrentZone);
                var asset = JzWmFixture.Probe("yellow-asset");
                asset.Colors.Add(CardColor.Yellow);
                game.ZoneManager.MoveToAsset(game.CardManager.CreateCardInstance(asset, 1), 1);
                var enemy = CouncilMarks.GetCouncil(game.ZoneManager, 2);
                var faceUp = game.CardManager.CreateCardInstance(JzWmFixture.Load("WM", "WM044_qingbaofenxizhongxin"), 2);
                game.ZoneManager.AttachAndRegister(faceUp, enemy);
                var target = secretPlan
                    ? game.CardManager.CreateCardInstance(JzWmFixture.Load("WM", "WM010_jihuasaergongzhidi"), 2)
                    : JzWmFixture.Field(game, JzWmFixture.Probe("inspect-covert"), 2);
                if (secretPlan)
                {
                    target.IsPlanFaceDown = true;
                    game.ZoneManager.AttachAndRegister(target, enemy);
                }
                else target.SetCovert(true);
                Assert.IsTrue(game.TurnManager.PlayModeCardAsync(1, spell.UID).GetAwaiter().GetResult(),
                    $"模式 {mode} 应从正式询问入口入栈");
                Assert.AreEqual(1, input.CountOf(Script.Net.ChoiceRequest.Kind.SelectEffectMode));
                var playerRequest = input.LastOf(Script.Net.ChoiceRequest.Kind.SelectPlayer);
                Assert.AreEqual(mode == 0, playerRequest != null);
                if (playerRequest != null)
                {
                    Assert.IsTrue(playerRequest.OptionPlayerIds.Contains(1) && playerRequest.OptionPlayerIds.Contains(2));
                    Assert.AreEqual(playerRequest.OptionPlayerIds[0], EntryOf(game, spell).TargetPlayerId);
                }
                JzWmFixture.Settle(game);
                var inspect = input.LastOf(Script.Net.ChoiceRequest.Kind.InspectCards);
                var predict = input.LastOf(Script.Net.ChoiceRequest.Kind.Prediction);
                if (mode == 2)
                {
                    Assert.IsNotNull(predict, "该模式只预测");
                    Assert.IsNull(inspect);
                }
                else
                {
                    Assert.IsNotNull(inspect, "该模式只检视");
                    Assert.AreEqual(1, inspect.PlayerId, "只向施术者呈现");
                    Assert.IsNull(predict);
                    if (mode == 1)
                    {
                        var targets = input.LastOf(Script.Net.ChoiceRequest.Kind.SelectTarget);
                        Assert.IsTrue(targets.OptionUids.Contains(target.UID));
                        Assert.IsFalse(targets.OptionUids.Contains(faceUp.UID), "正面附属不能选");
                        Assert.IsTrue(inspect.OptionUids.Contains(target.UID));
                    }
                }
                Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone);
            }
        }

        [Scenario("SCN-WM090-INSPECT-STAYS-ON-STACK")]
        public void TestWM090_拒绝无效玩家回包且检视待确认期间留栈()
        {
            foreach (int selectedSeat in new[] { 9, 2 })
            {
                var game = GameWithAreas(2);
                var input = TestGateway.InstallAny(game, new PendingGateway { SuspendPlayer = true, SuspendInspect = true });
                JzWmFixture.Asset(game, 1, CardColor.Yellow);
                var spell = BtFixture.Hand(game, "WM090_chayezhanbufa");
                var playing = game.TurnManager.PlayModeCardAsync(1, spell.UID);
                Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectPlayer, input.PendingRequestAt(0)?.RequestKind);
                Assert.IsTrue(game.TurnManager.IsAtomicLocked);
                Assert.AreEqual(CardZone.Hand, spell.CurrentZone);

                input.AnswerPlayerAt(0, selectedSeat);
                Assert.AreEqual(selectedSeat == 2, playing.GetAwaiter().GetResult());
                if (selectedSeat != 2)
                {
                    Assert.AreEqual(CardZone.Hand, spell.CurrentZone);
                    Assert.IsFalse(game.TurnManager.IsAtomicLocked);
                    Assert.IsTrue(game.StackManager.IsEmpty);
                    continue;
                }

                JzWmFixture.Invoke(game, "ResolveStackTop");
                var inspect = input.PendingRequestAt(0);
                Assert.AreEqual(Script.Net.ChoiceRequest.Kind.InspectCards, inspect?.RequestKind);
                Assert.AreEqual(1, inspect.PlayerId);
                Assert.AreEqual(CardZone.Stack, spell.CurrentZone);
                Assert.IsTrue(game.TurnManager.IsAtomicLocked);
                input.AnswerAt(0, inspect.OptionUids[0]);
                Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone);
                Assert.IsFalse(game.TurnManager.IsAtomicLocked);
            }
        }

        [Scenario("SCN-WM044-WIN-INSPECT-COVERT-OR-SECRET-PLAN")]
        public void TestWM044_本方获胜后检视暗藏者或秘密计划()
        {
            foreach (bool secretPlan in new[] { false, true })
            {
                var game = GameWithAreas(2);
                var input = TestGateway.Install(game, new AutoAnswerGateway());
                var source = game.CardManager.CreateCardInstance(JzWmFixture.Load("WM", "WM044_qingbaofenxizhongxin"), 1);
                game.ZoneManager.AttachAndRegister(source, CouncilMarks.GetCouncil(game.ZoneManager, 1));
                var target = secretPlan
                    ? game.CardManager.CreateCardInstance(JzWmFixture.Load("WM", "WM010_jihuasaergongzhidi"), 2)
                    : JzWmFixture.Field(game, JzWmFixture.Probe("inspect-covert"), 2, 1);
                if (secretPlan)
                {
                    target.IsPlanFaceDown = true;
                    game.ZoneManager.AttachAndRegister(target, CouncilMarks.GetCouncil(game.ZoneManager, 2));
                }
                else target.SetCovert(true);
                var visible = JzWmFixture.Field(game, JzWmFixture.Probe("visible"), 2);
                input.PreferUid = target.UID;
                game.TurnManager.EmitPoints.SecretDuelWon(2);
                Assert.IsNull(EntryOf(game, source), "敌方获胜不触发");
                game.TurnManager.EmitPoints.SecretDuelWon(1);
                Assert.AreEqual(target.UID, EntryOf(game, source)?.TargetCardUid);
                Assert.IsFalse(input.LastOf(Script.Net.ChoiceRequest.Kind.SelectTarget).OptionUids.Contains(visible.UID));
                JzWmFixture.Settle(game);
                var inspect = input.LastOf(Script.Net.ChoiceRequest.Kind.InspectCards);
                Assert.IsNotNull(inspect);
                Assert.AreEqual(1, inspect.PlayerId);
                Assert.IsTrue(inspect.OptionUids.Contains(target.UID));
            }
        }

        [Scenario("SCN-WM044-COVERT-SLOW-LIFECYCLE")]
        public void TestWM044_双方暗藏者获得迟缓且闪烁后保留横置()
        {
            var game = GameWithAreas(2);
            var source = game.CardManager.CreateCardInstance(JzWmFixture.Load("WM", "WM044_qingbaofenxizhongxin"), 1);
            game.ZoneManager.AttachAndRegister(source, CouncilMarks.GetCouncil(game.ZoneManager, 1));
            foreach (int player in new[] { 1, 2 })
            {
                var arriving = game.CardManager.CreateCardInstance(JzWmFixture.Probe($"arrive-{player}"), player);
                arriving.SetCovert(true);
                game.ZoneManager.MoveToArea(arriving, JzWmFixture.Area(game, player - 1), player);
                Assert.IsTrue(arriving.HasActiveKeyword("迟缓"));
                Assert.IsTrue(arriving.IsTapped, "暗藏入场应横置");
            }

            var role = JzWmFixture.Field(game, JzWmFixture.Probe("flicker-target"));
            Assert.IsFalse(role.HasActiveKeyword("迟缓"));
            Assert.IsFalse(role.IsTapped);
            var spell = BtFixture.Hand(game, "JZ005_shanshuo");
            var loyalty = JzWmFixture.Probe("yellow-asset");
            loyalty.Colors.Add(CardColor.Yellow);
            game.ZoneManager.MoveToAsset(game.CardManager.CreateCardInstance(loyalty, 1), 1);
            BtFixture.Action(game);
            Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID, targetCardUid: role.UID, freePlay: true));
            JzWmFixture.Settle(game);
            Assert.IsFalse(role.IsCovert);
            Assert.IsFalse(role.HasActiveKeyword("迟缓"));
            Assert.IsTrue(role.IsTapped, "FAQ：闪烁后已正面但保留横置");

            game.CardManager.ReturnCardToHand(source);
            foreach (int player in new[] { 1, 2 })
                Assert.IsFalse(game.ZoneManager.GetZoneCards(CardZone.AreaZone, player)
                    .Any(card => card.IsCovert && card.HasActiveKeyword("迟缓")), "来源离场后失去授予");
        }

        [Scenario("SCN-WM054-ENEMY-DISCARD-PROTECTION")]
        public void TestWM054_挡敌方能力弃牌但允许己方弃牌与离场后弃牌()
        {
            foreach (bool attached in new[] { true, false })
            {
                var game = GameWithAreas(2);
                var input = TestGateway.Install(game, new AutoAnswerGateway());
                var source = BtFixture.Hand(game, "WM054_zongci");
                var loyalty = JzWmFixture.Probe("white-asset");
                loyalty.Colors.Add(CardColor.White);
                game.ZoneManager.MoveToAsset(game.CardManager.CreateCardInstance(loyalty, 1), 1);
                var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
                var enemyCouncil = CouncilMarks.GetCouncil(game.ZoneManager, 2);
                int mana = game.PlayerManager.GetAvailableMana(1);
                Assert.IsFalse(game.PlayerActionService.PlayCard(1, source.UID, targetCardUid: enemyCouncil.UID));
                Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(1), "非法目标在任何扣费之前被拒绝");
                Assert.IsTrue(game.PlayerActionService.PlayCard(1, source.UID, targetCardUid: council.UID));
                JzWmFixture.Settle(game);
                Assert.AreEqual(council.UID, source.AttachedTo?.UID);
                if (!attached) game.CardManager.ReturnCardToHand(source);
                JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM022_yinyingzhizi"), 2);
                var handCard = game.CardManager.CreateCardInstance(JzWmFixture.Probe("discard-target"), 1);
                game.ZoneManager.MoveToHand(handCard, 1);
                input.PreferUid = handCard.UID;
                game.TurnManager.EmitPoints.SecretDuelWon(2, isFirstWinThisTurn: true);
                JzWmFixture.Settle(game);
                Assert.AreEqual(attached ? CardZone.Hand : CardZone.Graveyard, handCard.CurrentZone);
                Assert.AreEqual(attached ? 0 : 1, input.CountOf(Script.Net.ChoiceRequest.Kind.SelectHandCard),
                    "不能弃牌时也不询问手牌");
                if (attached)
                {
                    Assert.AreEqual(1, game.TurnManager.DiscardCards(1, new[] { handCard }, causePlayerId: 1));
                    Assert.AreEqual(CardZone.Graveyard, handCard.CurrentZone);
                }
            }
        }

        [Scenario("SCN-WM054-SECRET-DUEL-HAND-THRESHOLD")]
        public void TestWM054_隐秘对抗恰有四张手牌才加二()
        {
            foreach (int handSizeAtDuel in new[] { 3, 4 })
            {
                var game = GameWithAreas(2);
                var input = TestGateway.Install(game, new AutoAnswerGateway());
                foreach (int seat in new[] { 1, 2 })
                    foreach (var card in game.TurnManager.GetHandOf(seat).ToArray())
                        game.ZoneManager.MoveToGraveyard(card, seat);
                for (int i = 1; i < handSizeAtDuel; i++)
                {
                    var filler = game.CardManager.CreateCardInstance(JzWmFixture.Probe($"filler-{i}"), 1);
                    game.ZoneManager.MoveToHand(filler, 1);
                }
                var shrine = game.CardManager.CreateCardInstance(JzWmFixture.Load("WM", "WM054_zongci"), 1);
                game.ZoneManager.MoveToDeckTop(shrine, 1);
                input.PreferUid = shrine.UID;
                var opponent = JzWmFixture.Probe("duel-opponent");
                opponent.Cost = 2;
                game.ZoneManager.MoveToDeckTop(game.CardManager.CreateCardInstance(opponent, 2), 2);
                var duel = BtFixture.Hand(game, "WM083_yinmiduikang");
                Assert.IsTrue(game.TurnManager.PlayCard(1, duel.UID, freePlay: true));
                JzWmFixture.Settle(game);
                Assert.AreEqual(1, CouncilMark(game, handSizeAtDuel == 4 ? 1 : 2, CouncilMarks.Secret));
            }
        }

        [Scenario("SCN-WM054-GRAVE-CHARACTER-TO-OWNER-DECK")]
        public void TestWM054_付费横置后将任一墓地的角色置于其拥有者牌库底()
        {
            foreach (int seat in new[] { 1, 2 })
            {
                var game = GameWithAreas(2);
                var source = game.CardManager.CreateCardInstance(JzWmFixture.Load("WM", "WM054_zongci"), 1);
                game.ZoneManager.AttachAndRegister(source, CouncilMarks.GetCouncil(game.ZoneManager, 1));
                var effect = Find(source.PlayerTemplate, "WM054_3_GraveCharacterToBottom");
                var role = game.CardManager.CreateCardInstance(JzWmFixture.Probe("grave-character"), seat);
                game.ZoneManager.MoveToGraveyard(role, seat);
                var illegal = BtFixture.Hand(game, "WM083_yinmiduikang", seat);
                game.ZoneManager.MoveToGraveyard(illegal, seat);
                game.PlayerManager.GrantTemporaryMana(1, 1);
                Assert.IsFalse(game.PlayerActionService.ActivateAbility(source, effect, illegal));
                Assert.IsFalse(source.IsTapped);
                Assert.IsTrue(game.PlayerActionService.ActivateAbility(source, effect, role));
                Assert.IsTrue(source.IsTapped);
                Assert.AreEqual(0, game.PlayerManager.GetTemporaryMana(1));
                Assert.AreEqual(CardZone.Graveyard, role.CurrentZone, "响应期间未迁区");
                JzWmFixture.Settle(game);
                Assert.AreEqual(CardZone.Deck, role.CurrentZone);
                Assert.AreEqual(role.UID, game.TurnManager.GetDeckOf(seat).Last().UID);
            }
        }

        // ==================== D06 WM040 ====================

        /// <summary>
        /// 【D06】WM040「快速行动1，横置：在本方秘社上放置一个【暴露】标志，然后移除本地区上的所有本方角色上的创伤标志」。
        ///
        /// 原状态：只有条件公开／机动／进场移除暴露+遏制，**快速段整条缺失**（旧注释称
        /// `RemoveTrauma` 是单体动作、"本地区本方角色群体"写不出来）。
        ///
        /// 判别力：
        ///  · 不给 `RemoveTrauma` 加群体选择器 ⇒ 只能清一张卡（或整条报错）⇒ ② 红；
        ///  · 选择器口径错（不限本方／不限本地区）⇒ ③④ 反例红。
        /// </summary>
        [Scenario("SCN-WM040-FAST-ACTION-CLEAR-TRAUMA")]
        public void TestWM040_快速行动放暴露并清本地区本方创伤()
        {
            const string eid = "WM040_4_FastActionExposedThenClearTrauma";
            var g = GameWithAreas(2);
            var card = JzWmFixture.Field(g, JzWmFixture.Load("WM", "WM040_xinlishenchaweiyuan"), 1, 0);
            var e = Find(card.PlayerTemplate, eid);
            // ① 声明形态：快速档 + 横置 + 1 费
            Assert.AreEqual(EffectTiming.CharacterActivated, e.Timing, "角色激活能力");
            Assert.AreEqual("快速行动", e.ActivateWindow, "「快速行动」必须写成快速档（含\"行动\"但不得被锁进行动窗口）");
            Assert.AreEqual("横置本角色", e.ActivateCondition, "横置本角色是代价");
            Assert.AreEqual(1, e.Cost, "快速行动1");
            Assert.AreEqual(2, e.Actions.Count, "两件事：先放【暴露】，再清创伤");
            Assert.AreEqual(ActionVerb.PlaceCounter, e.Actions[0].Verb, "顺序①放【暴露】");
            Assert.AreEqual(ActionVerb.RemoveTrauma, e.Actions[1].Verb, "顺序②清创伤");
            JzWmFixture.Settle(g); // 先完成本卡自己的进场移除暴露能力。
            BtFixture.Action(g);

            // ② 行为：本地区两张本方角色各带创伤 ⇒ 全部清空
            var mineA = Trauma(g, 1, 0, 2);
            var mineB = Trauma(g, 1, 0, 1);
            Assert.AreEqual(2, mineA.Trauma, "前置：A 有 2 点创伤");

            Assert.IsFalse(g.PlayerActionService.ActivateAbility(card, e, null), "没有可用费用时不能发动");
            Assert.IsFalse(card.IsTapped);
            g.PlayerManager.GrantTemporaryMana(1, 1);
            Assert.IsTrue(g.PlayerActionService.ActivateAbility(card, e, null));
            Assert.IsTrue(card.IsTapped);
            Assert.AreEqual(0, g.PlayerManager.GetTemporaryMana(1));
            Assert.AreEqual(0, CouncilMark(g, 1, CouncilMarks.Exposed), "等待结算期间不放暴露");
            JzWmFixture.Settle(g);

            Assert.AreEqual(0, mineA.Trauma, "★本地区本方角色①的创伤全部移除");
            Assert.AreEqual(0, mineB.Trauma, "★本地区本方角色②的创伤全部移除");
            Assert.AreEqual(1, CouncilMark(g, 1, CouncilMarks.Exposed), "★本方秘社得到 1 个【暴露】");
            Assert.AreEqual(0, CouncilMark(g, 2, CouncilMarks.Exposed), "敌方秘社不受影响");

            // ③ 反例：敌方角色（同地区）与异区的本方角色都不该被清
            var g2 = GameWithAreas(2);
            var card2 = JzWmFixture.Field(g2, JzWmFixture.Load("WM", "WM040_xinlishenchaweiyuan"), 1, 0);
            JzWmFixture.Settle(g2);
            BtFixture.Action(g2);
            var enemy = Trauma(g2, 2, 0, 2);
            var allyFar = Trauma(g2, 1, 1, 2);
            var hidden = JzWmFixture.Field(g2, ChoiceSpecTextSource.LoadByCardId("JC031"));
            hidden.SetCovert(true);
            g2.CardManager.AddCounter(hidden, CardInstance.TraumaMarkCounter, 1);
            Assert.AreEqual(1, hidden.Trauma, "潜伏后才放创伤，确保过滤的是实际携带标志的背面牌");
            g2.AreaManager.AddPowerMark(JzWmFixture.Area(g2), 1, 2);
            var attached = g2.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("JZ073"), 1);
            g2.ZoneManager.AttachAndRegister(attached, null, JzWmFixture.Area(g2));
            g2.CardManager.AddCounter(attached, CardInstance.TraumaMarkCounter, 1);
            Assert.AreEqual(1, attached.Trauma);
            g2.PlayerManager.GrantTemporaryMana(1, 1);
            Assert.IsTrue(g2.PlayerActionService.ActivateAbility(card2, Find(card2.PlayerTemplate, eid), null));
            JzWmFixture.Settle(g2);
            Assert.AreEqual(2, enemy.Trauma, "★敌方角色的创伤保留（「本方」限定）");
            Assert.AreEqual(2, allyFar.Trauma, "★异区的本方角色创伤保留（「本地区」限定）");
            Assert.AreEqual(1, hidden.Trauma, "本地区暗藏者不计为本方角色");
            Assert.AreEqual(0, attached.Trauma, "本地区正面且保留角色资格的附属也受益");
            Assert.AreEqual(1, CouncilMark(g2, 1, CouncilMarks.Exposed), "本方秘社仍得到【暴露】");
        }

        // ==================== D05 WM030 ====================

        /// <summary>
        /// 【D05】WM030「持续：所有位于**已毁灭的地区**的本方邪教徒角色获得［黑星］」。
        ///
        /// 原状态：只有第二条（双【隐秘】→［黑眼］），第一条整条阻塞——`IsAura` 的筛选只认静态属性
        /// 与"**来源卡**所在地区"，没有"按**目标自己**所在地区判毁灭"的口径。
        ///
        /// 判别力：去掉 `AuraRequiresAreaDestroyed` 的消费（光环照发）⇒ ① 反例红（未毁灭地区的邪教徒也拿到黑星）。
        /// </summary>
        [Scenario("SCN-WM030-DESTROYED-AREA-BLACKSTAR")]
        public void TestWM030_只有站在已毁灭地区的本方邪教徒获得黑星()
        {
            var g = GameWithAreas(2);
            var source = JzWmFixture.Field(g, JzWmFixture.Load("WM", "WM030_kuangrexinzhong"), 1, 0);
            string a0 = JzWmFixture.Area(g, 0), a1 = JzWmFixture.Area(g, 1);
            Assert.IsTrue(g.AreaManager.AddDestroyMark(a0), "前置：a0 已毁灭");
            Assert.IsTrue(g.AreaManager.IsAreaDestroyed(a0), "前置：毁灭标志生效");

            var inRuin = JzWmFixture.Field(g, JzWmFixture.Probe("p_ruin_cultist", "邪教徒"), 1, 0);
            var alive = JzWmFixture.Field(g, JzWmFixture.Probe("p_intact_cultist", "邪教徒"), 1, 1);
            var enemy = JzWmFixture.Field(g, JzWmFixture.Probe("p_enemy_cultist", "邪教徒"), 2, 0);
            var other = JzWmFixture.Field(g, JzWmFixture.Probe("p_ruin_human", "人类"), 1, 0);

            g.EffectEngine.ReevaluatePrereqs(1);
            g.EffectEngine.ReevaluatePrereqs(2);

            var e = Find(source.PlayerTemplate, "WM030_1_BlackStarInDestroyedArea");
            Assert.IsTrue(e.IsAura, "卡文「所有…角色」＝光环");
            Assert.IsTrue(e.AuraRequiresAreaDestroyed, "必须声明『目标在已毁灭地区』这条筛选");
            Assert.AreEqual("邪教徒", e.AuraFilterSubCategory, "只给邪教徒");

            Assert.AreEqual(1, inRuin.GrantedIcons.Count(i => i == "黑星"),
                "★站在已毁灭地区的本方邪教徒获得［黑星］");
            Assert.AreEqual(0, alive.GrantedIcons.Count(i => i == "黑星"),
                "★未毁灭地区的本方邪教徒**不**获得（按目标自己所在地区判）");
            Assert.AreEqual(0, enemy.GrantedIcons.Count(i => i == "黑星"), "★敌方邪教徒不获得（本方限定）");
            Assert.AreEqual(0, other.GrantedIcons.Count(i => i == "黑星"), "★非邪教徒不获得（子类别限定）");
        }

        // ==================== D10 WM057 ====================

        /// <summary>
        /// 【D10】WM057「触发：当你赢得隐秘对抗时，遏制1，然后你**可以**检视目标暗藏者或秘密计划」。
        ///
        /// 原状态：顶层 `NeedsSelection=true` **没有** `Optional` ⇒ 场上没有暗藏者/秘密计划（空候选）时，
        /// 触发路径把整条丢弃（`EnsureTargetThenPush` 的 `valid.Count == 0` → `onPushed`），
        /// 连必做的「遏制1」也一起没了。卡文明明是"遏制1，**然后你可以**检视"。
        ///
        /// 判别力：去掉 `Target.Optional`（或触发路径不认它）⇒ ② 条目根本不存在、敌方势力标志不减 ⇒ 红。
        /// </summary>
        [Scenario("SCN-WM057-EMPTY-POOL-STILL-CURBS")]
        public void TestWM057_无可检视目标时仍遏制()
        {
            var g = GameWithAreas(2);
            var gateway = TestGateway.Install(g, new AutoAnswerGateway());
            string a0 = JzWmFixture.Area(g, 0);
            var source = JzWmFixture.Field(g, JzWmFixture.Load("WM", "WM057_xinxiqianke"), 1, 0);
            // 敌方在本地区有 2 个势力标志：遏制 1 可观测（由被遏制者分配移除）
            g.AreaManager.AddPowerMark(a0, 2, 2);
            Assert.AreEqual(2, g.AreaManager.GetPowerMark(a0, 2), "前置：敌方 2 枚势力标志");

            g.TurnManager.EmitPoints.SecretDuelWon(1);

            var entry = EntryOf(g, source);
            Assert.IsNotNull(entry, "★无可检视目标（空候选）时触发仍必须入栈，不能整条丢弃");
            Assert.IsTrue(entry.OptionalTargetSkipped, "★记为『可选目标未选』：结算只跳过检视那一段");
            Assert.IsNull(gateway.LastOf(Script.Net.ChoiceRequest.Kind.SelectTarget),
                "空候选时不必弹选目标窗");

            JzWmFixture.Settle(g);
            Assert.AreEqual(1, g.AreaManager.GetPowerMark(a0, 2),
                "★遏制 1 照常兑现（敌方 2 枚 → 1 枚）");
            Assert.AreEqual(0, gateway.CountOf(Script.Net.ChoiceRequest.Kind.ForceChoice),
                "没有检视对象就不询问是否检视");

            // 对照：有一个暗藏者候选时，目标不是"空选择"，玩家取消才记 skip
            var g2 = GameWithAreas(2);
            TestGateway.Install(g2, new AutoAnswerGateway());
            var src2 = JzWmFixture.Field(g2, JzWmFixture.Load("WM", "WM057_xinxiqianke"), 1, 0);
            var covert = JzWmFixture.Field(g2, JzWmFixture.Probe("p_covert", "人类"), 2, 0);
            covert.SetCovert(true);
            g2.AreaManager.AddPowerMark(JzWmFixture.Area(g2, 0), 2, 2);
            g2.TurnManager.EmitPoints.SecretDuelWon(1);
            var e2 = EntryOf(g2, src2);
            Assert.IsNotNull(e2, "有候选时同样入栈");
            JzWmFixture.Settle(g2);
            Assert.AreEqual(1, g2.AreaManager.GetPowerMark(JzWmFixture.Area(g2, 0), 2), "对照：遏制同样生效");
        }

        // ==================== NW07 · WM040-3 / WM051-2 专项证据（2026-12-01）====================

        /// <summary>
        /// 【NW07／WN06】WM040-3「进场触发：移除**所有秘社**上的所有【暴露】标志，然后遏制X，X＝本次实际移除数」。
        ///
        /// 台账原标 ⛔，理由写的是「`RemoveToken` 落点没有『所有秘社』集合」＋「移除总数跨秘社累加无通道」。
        /// 两条都已被现有原语覆盖，属于**陈旧阻塞注释**：
        ///  · 落点＝`RemoveCounter{暴露, 全部, 所有秘社}`（不是 `RemoveToken`，那个只管地区势力标志）；
        ///  · 总数＝`ValueExpr="上一条动作数量"`＋`ValueAtResolve=true`（开头 X=0 不判死，每条动作前重算）。
        ///
        /// 【WN06 收紧】原布景对手只有 1 枚势力标志 ⇒ 遏制 3 ≥ 总数，走「自动全清」，**分配窗一次都不弹**，
        /// 于是"X 取成 1 或 2"也能全绿（错扣 1/2 看不出来）。现改为：
        ///  · 对手 4 枚可移除（地区1=3、地区2=1），双方【暴露】2+1=**实际移除 3** ⇒ X=3 &lt; 4 必走真实分配窗；
        ///  · 回包按**非贪心**分配（地区2 取 1、地区1 取 2；贪心会是 3+0）⇒ 证明按玩家回包落地；
        ///  · 断言剩余恰好 1 ⇒ 错扣 1（剩 3）或错扣 2（剩 2）当场红。
        /// 判别力：落点写成本方单侧 ⇒ ① 里对手标志留场，红；X 读错 ⇒ 遏制窗 Amount 与剩余数同时红。
        /// </summary>
        [Scenario("SCN-WM040-ENTER-REMOVE-ALL-COUNCIL-EXPOSED")]
        public void TestWM040_进场移除双方秘社全部暴露并按实际移除数遏制()
        {
            var g = GameWithAreas(2);
            string a0 = JzWmFixture.Area(g, 0);
            string a1 = JzWmFixture.Area(g, 1);
            // 对手 4 枚势力标志（3+1）：X＝实际移除 3 < 总数 4 ⇒ 只能由被遏制者按地区分配（真实选择）
            g.AreaManager.AddPowerMark(a0, 2, 3);
            g.AreaManager.AddPowerMark(a1, 2, 1);
            Assert.AreEqual(4, g.AreaManager.GetPowerMark(a0, 2) + g.AreaManager.GetPowerMark(a1, 2),
                "前置：对手有 4 枚可移除的势力标志");

            CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, CouncilMarks.Exposed, 2);
            CouncilMarks.Add(g.ZoneManager, g.CardManager, 2, CouncilMarks.Exposed, 1);
            Assert.AreEqual(2, CouncilMark(g, 1, CouncilMarks.Exposed), "前置：本方 2 个【暴露】");
            Assert.AreEqual(1, CouncilMark(g, 2, CouncilMarks.Exposed), "前置：对手 1 个【暴露】");

            var gw = TestGateway.InstallAny(g, new Wm040CurbGateway { Plan = new[] { 2, 1 } });
            var card = JzWmFixture.Field(g, JzWmFixture.Load("WM", "WM040_xinlishenchaweiyuan"), 1, 0);
            var e = Find(card.PlayerTemplate, "WM040_3_EnterRemoveExposedThenCurb");
            Assert.IsNotNull(e, "WM040-3 必须存在");
            Assert.AreEqual(EffectTiming.EnterTrigger, e.Timing, "进场触发");
            Assert.AreEqual(ActionVerb.RemoveCounter, e.Actions[0].Verb, "顺序①移除标志");
            Assert.AreEqual("所有秘社", e.Actions[0].Args[2], "★落点必须是『所有秘社』（不是本方/对手单侧）");
            Assert.AreEqual(ActionVerb.Curb, e.Actions[1].Verb, "顺序②遏制");
            Assert.AreEqual("$X", e.Actions[1].Args[0], "遏制数取 X");
            Assert.AreEqual("上一条动作数量", e.ValueExpr, "★X＝本次**实际**移除总数");
            Assert.IsTrue(e.ValueAtResolve, "X 依赖前一条动作 ⇒ 必须结算期求值（否则开头 X=0 判死整条）");

            JzWmFixture.Settle(g);

            Assert.AreEqual(0, CouncilMark(g, 1, CouncilMarks.Exposed), "★本方秘社的【暴露】被清空");
            Assert.AreEqual(0, CouncilMark(g, 2, CouncilMarks.Exposed), "★对手秘社的【暴露】也被清空（『所有秘社』）");

            var curb = gw.CurbRequest;
            Assert.IsNotNull(curb, "★X=3 < 4 ⇒ 必须下发遏制分配窗（自动全清走不到这里）");
            Assert.AreEqual(2, curb.PlayerId, "被遏制者＝施术者的对手（玩家2）");
            Assert.AreEqual(3, curb.Amount, "★X＝本次实际移除的【暴露】总数（2+1），不是 1 或 2");
            Assert.AreEqual(2, curb.OptionUids.Count, "候选＝该玩家有标志的两个地区");
            Assert.AreEqual(3, curb.OptionMaxAmounts[0], "地区1 上限＝3");
            Assert.AreEqual(1, curb.OptionMaxAmounts[1], "地区2 上限＝1");

            // 非贪心回包（地区1 取 2、地区2 取 1）⇒ 落地必须照玩家分配，而不是按序号贪心填满
            Assert.AreEqual(1, g.AreaManager.GetPowerMark(a0, 2), "★4−3 ⇒ 地区1 恰好剩 1（错扣 1/2 会剩 3/2）");
            Assert.AreEqual(0, g.AreaManager.GetPowerMark(a1, 2), "★地区2 的那 1 枚按回包被移除（贪心会留在场上）");

            // ② 零移除（X=0）：一张标志都不该被移除。
            //    ⚠ 共享入口遗留（记入交付说明，不在本卡门禁内）：`CurbRule.PrepareFor` 的
            //    "amount≤0 → 1" 归一化只作用于它自己的形参，调用方仍拿着 0 去判 `X ≥ 总数`
            //    ⇒ 遏制 0 时仍会下发一条 `Amount=0` 的分配窗（玩家只能取消）。规则上应直接不问；
            //    修在共享消费者，按分工交 Codex，这里只钉"零移除不得动标志"。
            var g2 = GameWithAreas(2);
            string b0 = JzWmFixture.Area(g2, 0);
            g2.AreaManager.AddPowerMark(b0, 2, 1);
            var gw2 = TestGateway.InstallAny(g2, new Wm040CurbGateway());
            var card2 = JzWmFixture.Field(g2, JzWmFixture.Load("WM", "WM040_xinlishenchaweiyuan"), 1, 0);
            JzWmFixture.Settle(g2);
            Assert.AreEqual(1, g2.AreaManager.GetPowerMark(b0, 2), "★零移除 ⇒ X=0，遏制 0，对方标志不动");
            Assert.AreEqual(CardZone.AreaZone, card2.CurrentZone, "本卡自己仍在场");
            Assert.IsTrue(gw2.CurbRequest == null || gw2.CurbRequest.Amount == 0,
                "即使共享入口下发 0 分配窗，其 Amount 也只能是 0（不得凭 0 移除任何标志）");
        }

        /// <summary>
        /// 【NW07／WN06】WM051-2「行动：将印刷费用小于或等于X的目标角色或附属封印在**其拥有者的秘社**上，
        /// X＝本方秘社上【隐秘】的数量＋1」。
        ///
        /// 台账原标 `⬜ 未开始`，实际脚本早已接线（`Restrictions=CostAtMostByCouncilMark`＋`Param=隐秘,1`
        /// ＋`Seal{目标, 目标拥有者的秘社}`），只是没有独立用例 —— 属**假缺口**。
        ///
        /// 【WN06 收紧】原例只验"一个自造角色 + 直接传 targetCardUid"，没覆盖附属、改控、换版与双方秘社差异。现补：
        ///  ① 超上限（费用 4 &gt; X=3）不得成为目标 —— 同时证明**只读本方**秘社（对手 5 个【隐秘】若被误读，X 会变 6）；
        ///  ② 角色（费用 3 ＝ X）走正式打出取目标 ⇒ 封印在**拥有者**秘社；
        ///  ③ **真附属卡**（JC020，费用 2）走同一入口 ⇒ 同样可封印；
        ///  ④ 改控后（控制者=本方、拥有者仍是对手）⇒ 仍封印在**拥有者**秘社；
        ///  ⑤ 响应期间目标真实迁区换版 ⇒ 结算判目标丢失，不得封印。
        /// </summary>
        [Scenario("SCN-WM051-SEAL-COST-AT-MOST-SECRET-PLUS-ONE")]
        public void TestWM051_按本方隐秘数加一封印刷费用不超过的目标()
        {
            var g = GameWithAreas(2);
            JzWmFixture.Asset(g, 1, CardColor.White);        // 忠诚：【白色】1（`.tres` 里 Colors=[2] ⇒ 白）
            g.PlayerManager.GrantTemporaryMana(1, 6);
            // 本方【隐秘】=2 ⇒ X＝2+1＝3；对手【隐秘】=5（误读对手会把 X 算成 6）
            CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, CouncilMarks.Secret, 2);
            CouncilMarks.Add(g.ZoneManager, g.CardManager, 2, CouncilMarks.Secret, 5);
            var ownCouncil = CouncilMarks.GetCouncil(g.ZoneManager, 1);
            var enemyCouncil = CouncilMarks.GetCouncil(g.ZoneManager, 2);
            Assert.IsNotNull(ownCouncil, "本方秘社存在");
            Assert.IsNotNull(enemyCouncil, "对手秘社存在");

            var roleTmpl = JzWmFixture.Probe("p_wm051_role");
            roleTmpl.Cost = 3;                                // ＝X ⇒ 合法上限
            var role = JzWmFixture.Field(g, roleTmpl, 2, 0);

            var overTmpl = JzWmFixture.Probe("p_wm051_over");
            overTmpl.Cost = 4;                                // ＞X ⇒ 不得成为目标
            var over = JzWmFixture.Field(g, overTmpl, 2, 0);

            // 真附属：JC020「隐蔽的飞刀」印刷费用 2，结附在对手角色上
            var gear = g.CardManager.CreateCardInstance(
                JzWmFixture.Load("JC", "JC020_yinbidefeidao"), 2);
            g.ZoneManager.AttachAndRegister(gear, role);
            Assert.AreEqual(CardZone.AttachedZone, gear.CurrentZone, "前置：真附属已结附");

            // 改控角色：拥有者仍是 2，控制者已是 1 ⇒ 落点必须按**拥有者**秘社
            var swappedTmpl = JzWmFixture.Probe("p_wm051_swapped");
            swappedTmpl.Cost = 2;
            var swapped = JzWmFixture.Field(g, swappedTmpl, 2, 1);
            g.ZoneManager.ChangeController(swapped, 1);
            Assert.AreEqual(2, swapped.OwnerId, "前置：改控后拥有者仍是玩家2");
            Assert.AreEqual(1, swapped.ControllerId, "前置：改控后控制者是玩家1");

            var template = JzWmFixture.Load("WM", "WM051_menghuanpaoying");
            var e = Find(template, "WM051_2_SealAtMostSecretPlusOne");
            Assert.IsNotNull(e, "WM051-2 必须存在（台账曾误标『未开始』）");
            bool costCapped = false;
            foreach (var r in e.Target.Restrictions)
                if (r == TargetRestriction.CostAtMostByCouncilMark) costCapped = true;
            Assert.IsTrue(costCapped, "印刷费用上限由秘社标志筛选（`CostAtMostByCouncilMark`）");
            Assert.AreEqual(CouncilMarks.Secret + ",1", e.Target.Param, "X＝【隐秘】数＋1");
            Assert.AreEqual(TargetKind.Attachment, e.Target.KindAlt, "「角色**或附属**」两类目标");
            Assert.AreEqual(ActionVerb.Seal, e.Actions[0].Verb, "落地＝封印");
            Assert.AreEqual("目标拥有者的秘社", e.Actions[0].Args[1], "★落点＝目标拥有者的秘社（不是本方）");

            CardInstance NewSpell()
            {
                var s = g.CardManager.CreateCardInstance(template, 1);
                g.ZoneManager.MoveToHand(s, 1);
                g.PlayerManager.GrantTemporaryMana(1, 1);     // 每次打出 1 费（印刷 Cost=1）
                return s;
            }

            // ① 超上限：费用 4 ＞ X=3 ⇒ 不得被选为目标（若误读对手 5 个【隐秘】就会放行）
            var rejected = NewSpell();
            Assert.IsFalse(g.TurnManager.PlayCard(1, rejected.UID, targetCardUid: over.UID),
                "★印刷费用 4 > X=3 ⇒ 不得被选为目标（只读本方秘社的【隐秘】）");

            // ② 附属：走同一正式入口（真附属卡）⇒ 同样封印在拥有者秘社
            //    （先测附属、后测宿主角色：宿主一旦被封印离场，结附其上的附属会随宿主一起进墓地）
            var spellGear = NewSpell();
            Assert.IsTrue(g.TurnManager.PlayCard(1, spellGear.UID, targetCardUid: gear.UID),
                "★真附属（JC020，费用 2 ≤ X）应可作为目标并被正式打出");
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.SealedZone, gear.CurrentZone, "★目标附属被封印");
            Assert.IsTrue(ReferenceEquals(gear.SealedBy, enemyCouncil), "★附属同样封印在其拥有者秘社");
            Assert.AreEqual(CardZone.AreaZone, role.CurrentZone,
                "结附宿主不受影响（本卡只封印被指定的那一张）");

            // ③ 角色：费用 3 ＝ X ⇒ 正式打出取目标，封印在拥有者（对手）秘社
            var spellRole = NewSpell();
            Assert.IsTrue(g.TurnManager.PlayCard(1, spellRole.UID, targetCardUid: role.UID),
                "印刷费用 3 ＝ X ⇒ 可指定");
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.SealedZone, role.CurrentZone, "★目标角色被封印");
            Assert.IsTrue(ReferenceEquals(role.SealedBy, enemyCouncil),
                "★封印在**其拥有者**（对手）的秘社上，不是本方秘社");

            // ④ 改控：控制者＝本方、拥有者＝对手 ⇒ 仍封印在拥有者秘社
            var spellSwap = NewSpell();
            Assert.IsTrue(g.TurnManager.PlayCard(1, spellSwap.UID, targetCardUid: swapped.UID),
                "改控后的角色仍可被指定（卡文没有敌我限制）");
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.SealedZone, swapped.CurrentZone, "★改控目标被封印");
            Assert.IsTrue(ReferenceEquals(swapped.SealedBy, enemyCouncil),
                "★落点按**拥有者**秘社，不按当前控制者（否则会封到本方秘社）");

            // ⑤ 响应换版：入栈后目标翻面（规则③：翻面使目标版本号失效）⇒ 结算判目标丢失，不封印
            //    注：争夺区之间的迁区**不刷版本号**（同区换边口径），故这里必须用翻面这种真实换版动作。
            var flipTmpl = JzWmFixture.Probe("p_wm051_flip");
            flipTmpl.Cost = 3;
            var flip = JzWmFixture.Field(g, flipTmpl, 2, 0);
            int versionBefore = flip.VersionId;
            var spellFlip = NewSpell();
            Assert.IsTrue(g.TurnManager.PlayCard(1, spellFlip.UID, targetCardUid: flip.UID),
                "前置：换版前目标合法");
            flip.SetCovert(true);                                      // 响应期间真实翻面
            Assert.AreNotEqual(versionBefore, flip.VersionId, "前置：翻面确实换了版");
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.AreaZone, flip.CurrentZone,
                "★换版后不得封印（身份闸：锁定版本与当前版本不一致）");
            Assert.IsFalse(ReferenceEquals(flip.SealedBy, enemyCouncil), "换版目标不得落到秘社封印区");

            // 宿主离场时已选附属失效，旧事务不能从墓地封印它。
            var departingHost = JzWmFixture.Field(g, JzWmFixture.Probe("wm051_departing_host"), 2);
            var departedGear = g.CardManager.CreateCardInstance(JzWmFixture.Load("JC", "JC020_yinbidefeidao"), 2);
            g.ZoneManager.AttachAndRegister(departedGear, departingHost);
            int attachedVersion = departedGear.VersionId;
            var spellLostAttachment = NewSpell();
            Assert.IsTrue(g.TurnManager.PlayCard(1, spellLostAttachment.UID, targetCardUid: departedGear.UID));
            g.CardManager.MoveCardToGraveyard(departingHost);
            Assert.AreEqual(CardZone.Graveyard, departedGear.CurrentZone);
            Assert.AreNotEqual(attachedVersion, departedGear.VersionId);
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.Graveyard, departedGear.CurrentZone);
            Assert.IsNull(departedGear.SealedBy);
            Assert.AreEqual(CardZone.Graveyard, spellLostAttachment.CurrentZone);
            Assert.IsFalse(g.TurnManager.IsAtomicLocked);

            // ⑥ 被拒绝的那次不得产生半支付/半结算：事务还在手上，只有真正结算过的四张进墓地
            Assert.AreEqual(CardZone.Hand, rejected.CurrentZone,
                "★取目标阶段被拒 ⇒ 事务留在手上（不扣费、不送墓）");
            Assert.AreEqual(5, g.ZoneManager.GetZoneCards(CardZone.Graveyard, 1)
                    .Count(c => c.PlayerTemplate?.UID == "WM051_menghuanpaoying"),
                "只有已打出的五张事务进墓地");
        }

        /// <summary>
        /// 【NW07】WM012-2「进场触发：若本方秘社上没有【暴露】，所有**其他本方**仙灵和猎手角色获得屏障**直到本回合结束**」。
        ///
        /// 台账原标 ⛔，理由写的是「Aura 走常驻授予，`Duration=直到本回合结束` 对光环路径无效 ⇒
        /// 『群体授予＋回合末失效』写不出」。实际落地根本不走光环：用 `TargetSpec{MassMode=AllInArea,
        /// AllAreas, Filter=子类别:仙灵,猎手, Restrictions=Friendly, CanTargetSelf=false}` 一次性挑出群体，
        /// 逐目标 `Gain 屏障 1`，限时交给 `Duration` —— 这条路本来就能表达，所以 ⛔ 是陈旧的。
        ///
        /// 判别力：`CanTargetSelf` 写成 true ⇒ ① 里本卡自己拿到屏障，红；
        /// 少写 `AllAreas` ⇒ 异地区猎手拿不到，红；少写 `Restrictions=Friendly` ⇒ 敌方仙灵也拿到，红。
        /// </summary>
        [Scenario("SCN-WM012-ENTER-GRANT-BARRIER-UNTIL-EOT")]
        public void TestWM012_进场按子类别跨区授予本方屏障()
        {
            var g = GameWithAreas(2);
            var fairy = JzWmFixture.Field(g, JzWmFixture.Probe("p_fairy", "仙灵"), 1, 0);
            var hunter = JzWmFixture.Field(g, JzWmFixture.Probe("p_hunter", "猎手"), 1, 1);
            var human = JzWmFixture.Field(g, JzWmFixture.Probe("p_human", "人类"), 1, 0);
            var enemyFairy = JzWmFixture.Field(g, JzWmFixture.Probe("p_enemy_fairy", "仙灵"), 2, 0);
            var src = JzWmFixture.Field(g, JzWmFixture.Load("WM", "WM012_haoyuegezhe"), 1, 0);
            JzWmFixture.Settle(g);

            Assert.IsTrue(fairy.HasGuard, "★本方仙灵获得屏障（`Gain` 走 `SetGuard`，不是关键词账本）");
            Assert.IsTrue(hunter.HasGuard, "★异地区的本方猎手也获得（`AllAreas`）");
            Assert.IsFalse(human.HasGuard, "人类不在子类别里");
            Assert.IsFalse(enemyFairy.HasGuard, "★敌方仙灵不获得（`Restrictions=Friendly`）");
            Assert.IsFalse(src.HasGuard, "★「**其他**本方」⇒ 本卡自己不在内");

            var e = Find(src.PlayerTemplate, "WM012_2_EnterGrantBarrier");
            Assert.IsNotNull(e, "WM012-2 必须存在");
            Assert.AreEqual("直到本回合结束", e.Duration, "限时授予（不走光环，故 Duration 有效）");
            Assert.IsTrue(e.Target.AllAreas, "「所有其他本方」跨地区");
            Assert.IsFalse(e.Target.CanTargetSelf, "「其他」不含自身");

            // 反例：本方秘社有【暴露】⇒ 触发条件不成立，一个都不授予
            var g2 = GameWithAreas(2);
            CouncilMarks.Add(g2.ZoneManager, g2.CardManager, 1, CouncilMarks.Exposed, 1);
            var fairy2 = JzWmFixture.Field(g2, JzWmFixture.Probe("p_fairy2", "仙灵"), 1, 0);
            JzWmFixture.Field(g2, JzWmFixture.Load("WM", "WM012_haoyuegezhe"), 1, 0);
            JzWmFixture.Settle(g2);
            Assert.IsFalse(fairy2.HasGuard, "★本方秘社有【暴露】⇒ 条件不成立，不授予");
        }

        /// <summary>
        /// 【WP03】WM012-2 的**玩家主动放弃**反例：普通触发（卡文没有「强制」二字 ⇒ `Forced=false`）
        /// 在排序窗里可以一条都不入堆叠；放弃后必须**什么都没发生**。
        ///
        /// 为什么单独一条：`WN04`／原进场用例都跑在"自动接受"的触发视图上（`EnterAllTriggerView`／
        /// `AutoAnswerGateway`），于是"能放弃"这一半**从来没有被走过**——而它正是十问 §6.4 的默认口径
        /// （早期把"没有『可以』⇒ 强制"当规则，方向是反的）。这条与 `SCN-WM012-ENTER-GRANT-BARRIER-UNTIL-EOT`
        /// 配成一对：同一次进场，答"是"⇒ 逐目标授予并登记限时；答"否"⇒ 不入栈、不授予。
        ///
        /// 判别力：
        ///  · 若把 `Forced` 改成 `true`（或引擎把普通触发当强制收集）⇒ 排序窗根本不会被问，`Asked==0` 红；
        ///  · 若"放弃"被实现成"入栈后再取消"⇒ `Entries.Count != 0` 红；
        ///  · 若放弃只拦了悬挂而未拦登记 ⇒ `HasGuard` 红（且真实回合结束后仍然挂着）。
        /// </summary>
        [Scenario("SCN-WM012-DECLINE-ENTER-TRIGGER")]
        public void TestWM012_主动放弃进场触发则不入栈也不授予屏障()
        {
            // 装了网关的装配里触发排序**不走 `ITriggerView`**，而由网关下发 `SelectTriggerOrder`
            // （`AutoAnswerGateway` 默认把全部条目填进 `SelectedIndices` ＝ 全部入栈）；
            // 放弃通过 Cancelled 回包，空 SelectedIndices 仍表示按默认顺序入栈。
            var gw = new AutoAnswerGateway { DeclineTriggerOrder = true };
            var g = GameWithAreas(2, gw);
            // 布景必须在 WM012 进场**之前**就位（触发按进场那一刻的场面收集）
            var fairy = JzWmFixture.Field(g, JzWmFixture.Probe("p_fairy_decline", "仙灵"), 1, 0);
            var hunter = JzWmFixture.Field(g, JzWmFixture.Probe("p_hunter_decline", "猎手"), 1, 1);
            var src = JzWmFixture.Field(g, JzWmFixture.Load("WM", "WM012_haoyuegezhe"), 1, 0);

            // 判别力前置：玩家**真的被问过**、且看到的就是那条进场触发。
            // 少了这一层，"什么都没发生"既可能是"放弃生效"，也可能是"触发压根没被收集"（后者是缺陷）。
            var orderAsk = gw.LastOf(Script.Net.ChoiceRequest.Kind.SelectTriggerOrder);
            Assert.IsNotNull(orderAsk,
                "★普通触发必须进标准触发管线并问玩家（可放弃，不能静默自动执行）");
            int option = orderAsk.OptionUids.IndexOf(src.UID);
            Assert.IsTrue(option >= 0, "排序候选应来自本次进场的 WM012 实例");
            Assert.IsTrue(orderAsk.OptionTexts[option].Contains("所有其他本方仙灵和猎手角色获得屏障"));
            Assert.IsFalse(orderAsk.OptionForced[option], "WM012 的这条普通触发允许放弃");

            Assert.AreEqual(0, g.StackManager.Entries.Count, "★放弃 ⇒ 一条都不入堆叠");
            Assert.IsFalse(fairy.HasGuard, "★放弃 ⇒ 本方仙灵不获得屏障");
            Assert.IsFalse(hunter.HasGuard, "★放弃 ⇒ 异地区本方猎手也不获得屏障");
            Assert.AreEqual(CardZone.AreaZone, src.CurrentZone, "放弃的是触发，卡本身照常进场留场");

            // 放弃不留下"到期才还"的尾巴：真实走到回合结束，屏障不会在这一步冒出来。
            g.TurnManager._Ready();
            int turnBefore = g.TurnManager.TurnCount;
            g.TurnManager.EnterPhase(TurnManager.TurnPhase.EndPassTurn);
            Assert.AreEqual(turnBefore + 1, g.TurnManager.TurnCount, "前置：已真实换回合");
            Assert.IsFalse(fairy.HasGuard, "★换回合后依然没有屏障（放弃不得留下待兑现的授予）");
        }

        /// <summary>
        /// 【WN04】WM012 限时屏障的**真实回合到期**回归（原例只断言立即授予与 `Duration` 字段）。
        ///
        /// 生产链：`TurnManager.EnterPhase(EndPassTurn)` → `DoPassTurn` → `OnTurnEnded` →
        /// `EffectEngine.ExpireTurnEndEffects` → `TimedMod{Kind=Guard}` 走 `SetGuard(false)`。
        /// 三件必须同时成立：
        ///  ① 普通目标到期后**可被敌方用单体效果指定**（同一张妖火：到期前被拒、到期后放行）；
        ///  ② 另一条通道（持续关键字"屏障"，JC073 结附）的目标**仍然受保护** —— 证明到期清理只清自己的限时授予；
        ///  ③ 换版反例：目标在回合内翻面（版本号 +1）后，到期**仍必须清除**（防止有人给时效项加版本闸 ⇒ 屏障永久泄漏）。
        ///
        /// 来源分账的判定依据：生产里所有"限时屏障"都是"直到回合结束"，同回合到期，不存在
        /// "更晚到期的同通道授予被提前抹掉"的场景；持续屏障走关键字通道（`HasActiveKeyword`），
        /// 与 `HasGuard` 分账 —— 故本卡**不需要**扩展来源分账，JC017／WM029 的既有行为即对照。
        /// </summary>
        [Scenario("SCN-WM012-BARRIER-EXPIRES-END-OF-TURN")]
        public void TestWM012_限时屏障随真实回合结束失效且不清持续屏障()
        {
            var g = GameWithAreas(2);
            var fairy = JzWmFixture.Field(g, JzWmFixture.Probe("p_fairy_eot", "仙灵"), 1, 0);
            var durable = JzWmFixture.Field(g, JzWmFixture.Probe("p_durable_eot", "人类"), 1, 0);
            // 持续屏障：JC073 苏族捕梦网结附 ⇒ 宿主经 `ContinuousGrants` 获得关键字"屏障"（另一条通道）
            var amulet = g.CardManager.CreateCardInstance(JzWmFixture.Load("JC", "JC073_suzubumengwang"), 1);
            g.ZoneManager.AttachAndRegister(amulet, durable);
            JzWmFixture.Field(g, JzWmFixture.Load("WM", "WM012_haoyuegezhe"), 1, 0);
            JzWmFixture.Settle(g);

            Assert.IsTrue(fairy.HasGuard, "前置：WM012 已授予限时屏障（`HasGuard` 通道）");
            Assert.IsFalse(durable.HasGuard, "对照：持续屏障不写 `HasGuard`（走关键字通道）");
            Assert.IsTrue(TargetValidity.IsBarrierBlocking(durable, 2), "前置：持续屏障同样拦敌方指定");

            // 【装配】测试宿主的 Manager 不入场景树 ⇒ `TurnManager._Ready()`（生产**唯一**的到期订阅点：
            // `OnTurnEnded → ExpireTurnEndEffects`）不会自动执行。按既有套件做法手动跑一次 `_Ready()`，
            // 之后走 `EnterPhase(EndPassTurn)` 的真实回合结束链，而不是直接调到期函数。
            g.TurnManager._Ready();

            // 敌方单体指定（JC102 妖火：对目标角色造成 1 点伤害，无地区/敌我限制）
            var fire = g.CardManager.CreateCardInstance(JzWmFixture.Load("JC", "JC102_yaohuo"), 2);
            g.ZoneManager.MoveToHand(fire, 2);
            g.PlayerManager.GrantTemporaryMana(2, 6);
            JzWmFixture.Asset(g, 2, CardColor.Purple);      // JC102 忠诚【紫】1
            g.TurnManager.PriorityPlayerId = 2;
            g.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;

            Assert.IsFalse(g.TurnManager.PlayCard(2, fire.UID, targetCardUid: fairy.UID),
                "★屏障还在 ⇒ 敌方不得指定该角色（否则后面的'到期后可指定'没有说服力）");
            Assert.IsFalse(g.TurnManager.PlayCard(2, fire.UID, targetCardUid: durable.UID),
                "★持续屏障目标此时也被拦（两条通道都生效）");

            // ---- 真实回合结束 ----
            int turnBefore = g.TurnManager.TurnCount;
            g.TurnManager.EnterPhase(TurnManager.TurnPhase.EndPassTurn);
            Assert.AreEqual(turnBefore + 1, g.TurnManager.TurnCount, "前置：已真实换到下一回合");

            Assert.IsFalse(fairy.HasGuard, "★限时屏障在回合结束时清除");
            Assert.IsFalse(TargetValidity.IsBarrierBlocking(fairy, 2), "★到期后该目标不再拦敌方指定");
            Assert.IsTrue(TargetValidity.IsBarrierBlocking(durable, 2),
                "★持续屏障仍然有效（到期清理不得抹掉另一条通道的授予）");

            // ---- 到期后真打：同一张妖火可以指定；仍受保护的目标继续被拒 ----
            g.PlayerManager.GrantTemporaryMana(2, 2);
            g.TurnManager.PriorityPlayerId = 2;
            g.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            Assert.IsTrue(g.TurnManager.PlayCard(2, fire.UID, targetCardUid: fairy.UID),
                "★到期后普通目标可被敌方正式指定");
            JzWmFixture.Settle(g);
            Assert.AreEqual(1, fairy.Damage, "效果真实落地（1 点伤害）");

            var fire2 = g.CardManager.CreateCardInstance(JzWmFixture.Load("JC", "JC102_yaohuo"), 2);
            g.ZoneManager.MoveToHand(fire2, 2);
            g.PlayerManager.GrantTemporaryMana(2, 2);
            g.TurnManager.PriorityPlayerId = 2;
            g.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            Assert.IsFalse(g.TurnManager.PlayCard(2, fire2.UID, targetCardUid: durable.UID),
                "★同一入口、同一时机：仍有持续屏障的目标继续被拒（对照）");

            // ---- ③ 换版反例 ----
            var g2 = GameWithAreas(2);
            var flipped = JzWmFixture.Field(g2, JzWmFixture.Probe("p_flip_eot", "仙灵"), 1, 0);
            JzWmFixture.Field(g2, JzWmFixture.Load("WM", "WM012_haoyuegezhe"), 1, 0);
            JzWmFixture.Settle(g2);
            g2.TurnManager._Ready();                                   // 同上：补齐生产的回合结束订阅
            Assert.IsTrue(flipped.HasGuard, "前置：翻面之前先拿到限时屏障");
            int versionBefore = flipped.VersionId;
            flipped.SetCovert(true);                                   // 回合内真实翻面 ⇒ 版本号 +1
            Assert.AreNotEqual(versionBefore, flipped.VersionId, "前置：翻面确实换了版");
            int turn2 = g2.TurnManager.TurnCount;
            g2.TurnManager.EnterPhase(TurnManager.TurnPhase.EndPassTurn);
            Assert.AreEqual(turn2 + 1, g2.TurnManager.TurnCount, "前置：已真实换回合");
            Assert.IsFalse(flipped.HasGuard,
                "★换版后到期仍必须清除屏障（时效项不得按版本号跳过 ⇒ 否则屏障永久泄漏）");
        }

        /// <summary>
        /// 【WN06】尊重玩家分配的遏制网关：`Plan[i]` ＝ 从 `OptionUids[i]` 移除几个（缺省＝空＝不分配）。
        ///
        /// 为什么不能直接用 `AutoAnswerGateway`：它对 `CurbMarks` 只填 `SelectedUid`（选项 0），
        /// **不填 `SelectedAmounts`** ⇒ 服务端复检读到 0，按"少分配"确定性兜底补齐——
        /// 于是"玩家把标志分配在哪个地区"这一维永远测不到，只剩"总量对不对"。
        /// </summary>
        private sealed class Wm040CurbGateway : Script.Net.IInputGateway
        {
            private readonly AutoAnswerGateway _inner = new AutoAnswerGateway();

            /// <summary>逐候选分配量（下标与 `OptionUids` 同序）；null ＝ 不分配（走服务端兜底）。</summary>
            public int[] Plan;

            public Script.Net.ChoiceRequest CurbRequest { get; private set; }

            public System.Threading.Tasks.Task<Script.Net.ChoiceResult> RequestChoice(int playerId,
                Script.Net.ChoiceRequest req)
            {
                if (req == null || req.RequestKind != Script.Net.ChoiceRequest.Kind.CurbMarks)
                    return _inner.RequestChoice(playerId, req);

                CurbRequest = req;
                var r = new Script.Net.ChoiceResult { RequestId = req.RequestId };
                if (Plan == null || req.OptionUids == null) { r.Cancelled = true; return System.Threading.Tasks.Task.FromResult(r); }
                for (int i = 0; i < req.OptionUids.Count && i < Plan.Length; i++)
                {
                    if (Plan[i] <= 0) continue;
                    r.SelectedUids.Add(req.OptionUids[i]);
                    r.SelectedAmounts.Add(Plan[i]);
                }
                return System.Threading.Tasks.Task.FromResult(r);
            }
        }
    }
}
