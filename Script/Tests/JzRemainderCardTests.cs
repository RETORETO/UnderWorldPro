using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;

namespace Script.Tests
{
    public sealed class JzRemainderCardTests : TestRunner
    {
        private static Script.Data.Cards.PlayerCardData Load(string id)
        {
            var card = ChoiceSpecTextSource.LoadByCardId(id);
            Assert.IsNotNull(card, id);
            return card;
        }

        private static void Top(GameInitializer game) => JzWmFixture.Invoke(game, "ResolveStackTop");

        [Scenario("SCN-JZ-CITY-PLAY-GATE")]
        public void TestJZ043_JZ044_JZ045_JZ075_城市门禁在打出前拒绝非城市且不扣费()
        {
            foreach (var id in new[] { "JZ043", "JZ044", "JZ045", "JZ075" })
            {
                var game = BtFixture.Game();
                string area = JzWmFixture.Area(game);
                var location = game.AreaManager.GetAreaInstance(area);
                var isolated = (Script.Data.Cards.AreaCardData)location.AreaTemplate.Duplicate();
                isolated.SubCategories = new Godot.Collections.Array<string>(location.AreaTemplate.SubCategories);
                isolated.SubCategories.Remove("城市");
                Assert.IsTrue(location.ApplyTransform(isolated));
                var card = game.CardManager.CreateCardInstance(Load(id), 1);
                game.ZoneManager.MoveToHand(card, 1);
                int mana = game.PlayerManager.GetAvailableMana(1);
                Assert.IsFalse(game.TurnManager.PlayCard(1, card.UID, area), id);
                Assert.AreEqual(CardZone.Hand, card.CurrentZone);
                Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(1));
                Assert.IsTrue(game.StackManager.IsEmpty);
                isolated.SubCategories.Add("城市");
                Assert.IsTrue(game.TurnManager.PlayCard(1, card.UID, area), id);
                Assert.AreEqual(CardZone.Stack, card.CurrentZone);
                Top(game);
                Assert.AreEqual(id == "JZ075" ? CardZone.AttachedZone : CardZone.AreaZone, card.CurrentZone);
                Assert.AreEqual(area, card.ZoneDetailId);
            }
        }

        [Scenario("SCN-JZ058-JZ074-CURB-SETTLEMENT")]
        public void TestJZ058_JZ074_零标志不牺牲角色且多地区由对手分配后续算()
        {
            foreach (bool uncover in new[] { false, true })
            foreach (bool distribute in new[] { false, true })
            {
                var game = BtFixture.Game();
                string here = JzWmFixture.Area(game), other = JzWmFixture.Area(game, 1);
                var survivor = JzWmFixture.Field(game, JzWmFixture.Probe("curb-survivor"), 2);
                if (distribute)
                {
                    game.AreaManager.AddPowerMark(here, 2, 1);
                    game.AreaManager.AddPowerMark(other, 2, 1);
                }
                var gateway = TestGateway.InstallAny(game, new PendingGateway());
                var card = game.CardManager.CreateCardInstance(Load(uncover ? "JZ058" : "JZ074"), 1);
                game.ZoneManager.MoveToHand(card, 1);
                if (uncover)
                {
                    Assert.IsTrue(game.PlayerActionService.DeployCovert(1, card.UID, here));
                    Assert.IsTrue(game.TurnManager.RevealCovert(1, card.UID));
                    Top(game);
                    BtFixture.AssertStacked(game, card);
                }
                else Assert.IsTrue(game.PlayerActionService.PlayCard(1, card.UID, null, null));
                int hand = game.TurnManager.GetHandOf(1).Count;
                Top(game);
                if (distribute)
                {
                    var request = gateway.PendingRequestAt(0);
                    Assert.AreEqual(ChoiceRequest.Kind.CurbMarks, request?.RequestKind);
                    Assert.AreEqual(2, request.PlayerId);
                    Assert.AreEqual(card.UID, game.StackManager.Resolving?.SourceCardUid);
                    Assert.AreEqual(hand, game.TurnManager.GetHandOf(1).Count);
                    gateway.AnswerAllocationAt(0, (other, 1));
                }
                Assert.AreEqual(distribute ? 1 : 0, game.AreaManager.GetPowerMark(here, 2));
                Assert.AreEqual(0, game.AreaManager.GetPowerMark(other, 2));
                Assert.AreEqual(hand + (uncover ? 0 : 1), game.TurnManager.GetHandOf(1).Count);
                Assert.AreEqual(CardZone.AreaZone, survivor.CurrentZone);
                Assert.AreEqual(0, gateway.PendingCount);
                Assert.IsFalse(game.TurnManager.IsAtomicLocked);
                Assert.IsTrue(game.StackManager.IsEmpty);
            }
        }

        [Scenario("SCN-JZ064-CURRENT-SPIRIT-ENTER")]
        public void TestJZ064_进场资格读取事件时有效灵体()
        {
            foreach (var (id, marked, covert, expected) in new[]
            {
                ("XQ041", false, false, true),
                ("XQ041", false, true, false),
                ("WM066", false, false, false),
                ("WM066", true, false, true),
            })
            {
                var game = BtFixture.Game();
                var watcher = JzWmFixture.Field(game, Load("JZ064"));
                var entering = game.CardManager.CreateCardInstance(Load(id), 1);
                game.ZoneManager.MoveToHand(entering, 1);
                if (marked) CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret);
                var area = JzWmFixture.Area(game);
                if (covert)
                    Assert.IsTrue(game.PlayerActionService.DeployCovert(1, entering.UID, area));
                else
                {
                    Assert.IsTrue(game.PlayerActionService.PlayCard(1, entering.UID, area));
                    Top(game);
                }

                var entry = game.StackManager.Top;
                Assert.AreEqual(expected, entry?.SourceCardUid == watcher.UID
                    && entry.EffectDataEffect?.EffectId == "JZ064_2_SelfTriggerOnOtherSpiritEnter",
                    $"{id}, 隐秘={marked}, 暗藏={covert}");
                if (!expected) continue;
                if (marked)
                {
                    CouncilMarks.Remove(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 1);
                    Assert.IsFalse(entering.HasActiveKeyword("灵体"), "收集后失去前提不撤销旧触发");
                }
                int cards = game.TurnManager.GetHandOf(1).Count;
                Top(game);
                Assert.AreEqual(cards + 1, game.TurnManager.GetHandOf(1).Count);
            }
        }

        [Scenario("SCN-JZ064-MOZU-FLICKER-REFRESH")]
        public void TestJZ064_貘组失去灵体后闪烁按新版本触发()
        {
            var game = BtFixture.Game();
            Assert.IsTrue(game.EffectEngine.ReplaceCouncil(1, ChoiceSpecTextSource.LoadCouncilByCardId("MSJC010")));
            var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            var entering = JzWmFixture.Field(game, Load("XQ041"));
            var watcher = JzWmFixture.Field(game, Load("JZ064"));
            JzWmFixture.Settle(game);

            var payment = game.TurnManager.GetHandOf(1)[0];
            Assert.IsTrue(game.TurnManager.SealCard(payment, council));
            JzWmFixture.Settle(game);
            BtFixture.Action(game);
            var lose = council.CouncilTemplate.ActivationOptions[1].EffectDataList
                .Single(e => e.EffectId == "MSJC010_2b_RemoveSpirit");
            Assert.IsTrue(game.EffectEngine.ActivateAbility(council, lose, entering, -1,
                null, null, null, null, new List<string> { payment.UID }, null));
            Top(game);
            Assert.IsFalse(entering.HasActiveKeyword("灵体"), "貘组本次结算确实剥夺了灵体");

            BtFixture.Action(game);
            var flicker = JzBatchMFixture.Hand(game, Load("JZ005"));
            int version = entering.VersionId;
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, flicker.UID, targetCardUid: entering.UID));
            Top(game);
            Assert.IsTrue(entering.VersionId > version);
            Assert.IsTrue(entering.HasActiveKeyword("灵体"), "重新现身清掉原版本的失去灵体");
            Assert.AreEqual(watcher.UID, game.StackManager.Top?.SourceCardUid);
            Assert.AreEqual("JZ064_2_SelfTriggerOnOtherSpiritEnter", game.StackManager.Top?.EffectDataEffect?.EffectId);
        }

        [Scenario("SCN-JZ009-VARIABLE-MANA-RAPTOR")]
        [Scenario("SCN-JZ009-ADMISSION-TURN-LIMIT-VERSION", "TURN_INSTANCE_LIMIT")]
        public void TestJZ009_先选并支付X只检索对应印刷费用的猛禽角色()
        {
            var game = BtFixture.Game();
            var source = JzWmFixture.Field(game, Load("JZ009"));
            Assert.IsTrue(source.PlayerTemplate.HasInherentKeyword("领袖"));
            var exact = JzWmFixture.Probe("raptor-cost-two");
            exact.Cost = 2;
            exact.SubCardName = "“猛禽”战术小组";
            var wrong = JzWmFixture.Probe("raptor-wrong-subtitle");
            wrong.Cost = 2;
            wrong.SubCardName = "精英猎团";
            var pick = game.CardManager.CreateCardInstance(exact, 1);
            game.ZoneManager.MoveToDeckTop(pick, 1);
            game.ZoneManager.MoveToDeckTop(game.CardManager.CreateCardInstance(wrong, 1), 1);
            var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendNumberInput = true });
            string id = "JZ009_2_RecruitRaptor";
            int mana = game.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(game.PlayerActionService.TryBeginActivationChoiceOnline(1, source.UID, id, null, -1));
            Assert.AreEqual(ChoiceRequest.Kind.NumberInput, gateway.PendingRequestAt(0)?.RequestKind);
            Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(1));
            gateway.AnswerAmountAt(0, 2);
            Assert.AreEqual(mana - 2, game.PlayerManager.GetAvailableMana(1));
            Top(game);
            Assert.IsTrue(gateway.PendingRequestAt(0).OptionUids.SequenceEqual(new[] { pick.UID }));
            gateway.AnswerAt(0, pick.UID);
            Assert.AreEqual(source.ZoneDetailId, pick.ZoneDetailId);
            BtFixture.Action(game);
            int turn = game.TurnManager.TurnCount;
            int version = source.VersionId;
            int remainingMana = game.PlayerManager.GetAvailableMana(1);
            int stackCount = game.StackManager.Entries.Count;
            // 选择路由的返回值只表示接管。以异步发动的结果、费用和入栈判定成功或拒绝。
            var rejected = game.TurnManager.ActivateAbilityWithChoicesAsync(1, source.UID, id, null, -1);
            if (gateway.PendingRequestAt(0)?.RequestKind == ChoiceRequest.Kind.NumberInput)
                gateway.AnswerAmountAt(0, 1);
            Assert.IsTrue(rejected.IsCompletedSuccessfully, "选择结束后本次发动已完成判定");
            Assert.IsFalse(rejected.Result, "同回合、同一版本再次发动应被拒绝");
            Assert.AreEqual(remainingMana, game.PlayerManager.GetAvailableMana(1), "拒绝时未扣费");
            Assert.AreEqual(stackCount, game.StackManager.Entries.Count, "拒绝时未入栈");

            source.SetCovert(true);
            game.CardManager.RevealCard(source);
            Assert.IsFalse(source.IsCovert, "已合法现身");
            Assert.IsTrue(source.VersionId != version, "潜伏及现身经过实际变版");
            Assert.AreEqual(turn, game.TurnManager.TurnCount, "次数恢复发生在同回合");
            BtFixture.Action(game);
            int manaAfterReveal = game.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(game.PlayerActionService.TryBeginActivationChoiceOnline(1, source.UID, id, null, -1),
                "同回合变版后可经生产入口重新发动");
            Assert.AreEqual(ChoiceRequest.Kind.NumberInput, gateway.PendingRequestAt(0)?.RequestKind);
            gateway.AnswerAmountAt(0, 1);
            Assert.AreEqual(manaAfterReveal - 1, game.PlayerManager.GetAvailableMana(1));
            Top(game);
        }

        [Scenario("SCN-JZ009-PRINTED-COST-AND-CHARACTER")]
        public void TestJZ009_同副名不同印刷费用及非角色均不进入候选()
        {
            var game = BtFixture.Game();
            var source = JzWmFixture.Field(game, Load("JZ009"), 1, 1);
            CardInstance Add(string id, int price, CardCategory category)
            {
                var template = JzWmFixture.Probe(id);
                template.CategoryFlag = category;
                template.SubCardName = "“猛禽”战术小组";
                template.Cost = price;
                var card = game.CardManager.CreateCardInstance(template, 1);
                game.ZoneManager.MoveToDeckTop(card, 1);
                return card;
            }
            var exact = Add("raptor-local", 2, CardCategory.Character);
            var dearer = Add("raptor-dearer", 3, CardCategory.Character);
            var equipment = Add("raptor-attachment", 2, CardCategory.Attachment);
            var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendNumberInput = true });
            Assert.IsTrue(game.PlayerActionService.TryBeginActivationChoiceOnline(1, source.UID,
                "JZ009_2_RecruitRaptor", null, -1));
            gateway.AnswerAmountAt(0, 2);
            Top(game);
            Assert.IsTrue(gateway.PendingRequestAt(0).OptionUids.SequenceEqual(new[] { exact.UID }));
            gateway.AnswerAt(0, exact.UID);
            Assert.AreEqual(CardZone.AreaZone, exact.CurrentZone);
            Assert.IsFalse(exact.IsCovert);
            Assert.AreEqual(source.ZoneDetailId, exact.ZoneDetailId);
            Assert.AreEqual(CardZone.Deck, dearer.CurrentZone);
            Assert.AreEqual(CardZone.Deck, equipment.CurrentZone);
        }

        [Scenario("SCN-JZ042-OPTIONAL-DISCOUNT-PLAY")]
        public void TestJZ042_真实打出选择减费后进入不可响应栈并替换秘社()
        {
            foreach (string choice in new[] { "none", "zero", "pay", "cancel", "stale", "short", "invalid" })
            {
                var game = BtFixture.Game();
                var areas = game.AreaManager.GetOrderedAreaUids();
                game.AreaManager.AddDestroyMark(areas[0]);
                game.AreaManager.AddDestroyMark(areas[1]);
                if (choice != "short") game.PlayerManager.GrantTemporaryMana(1, 11);
                var oldCouncil = CouncilMarks.GetCouncil(game.ZoneManager, 1);
                var spell = game.CardManager.CreateCardInstance(Load("JZ042"), 1);
                game.ZoneManager.MoveToHand(spell, 1);
                var holder = JzWmFixture.Field(game, JzWmFixture.Probe("time-holder"));
                if (choice != "none") game.CardManager.AddCounter(holder, "时间标志", 3);
                var gateway = new JzWmChoiceGateway
                {
                    Choose = req =>
                    {
                        Assert.AreEqual(ChoiceRequest.Kind.SelectActivationCost, req.RequestKind);
                        Assert.AreEqual(0, req.NumberMin);
                        Assert.AreEqual(3, req.NumberMax);
                        Assert.IsTrue(req.OptionUids.SequenceEqual(new[] { holder.UID }));
                        var answer = new ChoiceResult { RequestId = req.RequestId, Cancelled = choice == "cancel" };
                        if (choice is "pay" or "stale" or "short" or "invalid")
                        {
                            if (choice == "stale")
                            {
                                holder.BumpVersion();
                                game.CardManager.AddCounter(holder, "时间标志", 3);
                            }
                            answer.SelectedUids.Add(choice == "invalid" ? "foreign" : holder.UID);
                            answer.SelectedAmounts.Add(2);
                        }
                        return answer;
                    },
                };
                TestGateway.InstallAny(game, gateway);
                int mana = game.PlayerManager.GetAvailableMana(1);
                var router = new Script.Net.Godot.GodotIntentRouter(game.PlayerActionService, game.CardManager, null);
                Assert.IsTrue(router.PlayCard(1, spell.UID, "", "", out var error), error);
                Assert.AreEqual(choice == "none" ? 0 : 1, gateway.Seen.Count);
                Assert.IsFalse(game.TurnManager.IsAtomicLocked);

                bool success = choice is "none" or "zero" or "pay";
                int paid = choice == "pay" ? 2 : 0;
                Assert.AreEqual(success ? CardZone.Stack : CardZone.Hand, spell.CurrentZone, choice);
                Assert.AreEqual(success ? mana - (11 - paid) : mana, game.PlayerManager.GetAvailableMana(1), choice);
                Assert.AreEqual(choice == "none" ? 0 : 3 - paid,
                    holder.Counters.TryGetValue("时间标志", out int marks) ? marks : 0, choice);
                Assert.AreEqual(oldCouncil, CouncilMarks.GetCouncil(game.ZoneManager, 1));
                if (!success) continue;

                Assert.IsTrue(game.TurnManager.IsStackLockedByNonResponsivePlay());
                var reply = game.CardManager.GetHandCardsByOwner(2).First();
                Assert.IsFalse(router.PlayCard(2, reply.UID, "", "", out _));
                for (int i = 0; i < 4 && !game.StackManager.IsEmpty; i++)
                    game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
                Assert.IsTrue(game.StackManager.IsEmpty, choice);
                Assert.IsFalse(game.TurnManager.IsStackLockedByNonResponsivePlay());
                Assert.IsFalse(game.TurnManager.IsAtomicLocked);
                Assert.AreEqual(CardZone.Exiled, oldCouncil.CurrentZone);
                Assert.AreEqual("末日钟", CouncilMarks.GetCouncil(game.ZoneManager, 1).CouncilTemplate.CardName);
                Assert.AreEqual(1, game.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1).Count);
            }
        }

        [Scenario("SCN-JZ042-DOOMSDAY-COUNCIL")]
        public void TestJZ042_实际费用和不可响应替换秘社后以第三个毁灭标志判胜()
        {
            var game = BtFixture.Game();
            var thirdArea = game.AreaManager.DrawNewArea();
            game.AreaManager.RegisterArea(thirdArea.UID, 3, thirdArea);
            var areas = game.AreaManager.GetOrderedAreaUids();
            Assert.IsTrue(areas.Count >= 3);
            var holder = JzWmFixture.Field(game, JzWmFixture.Probe("time-mark-holder"));
            foreach (var area in areas.Take(3)) game.AreaManager.AddDestroyMark(area);
            game.CardManager.AddCounter(holder, "时间标志", 7);
            var spell = game.CardManager.CreateCardInstance(Load("JZ042"), 1);
            Assert.IsTrue(spell.PlayerTemplate.IsUnique);
            game.ZoneManager.MoveToHand(spell, 1);
            var previous = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            int mana = game.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID,
                extraCounterAllocation: new Dictionary<string, int> { [holder.UID] = 7 }));
            Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(1));
            Assert.IsTrue(game.TurnManager.IsStackLockedByNonResponsivePlay());
            Assert.IsFalse(holder.Counters.ContainsKey("时间标志"));
            Top(game);
            Assert.AreEqual(CardZone.Exiled, previous.CurrentZone);
            Assert.AreEqual("末日钟", CouncilMarks.GetCouncil(game.ZoneManager, 1).CouncilTemplate.CardName);
            var ordinary = JzWmFixture.Probe("not-a-calamity");
            var hand = game.CardManager.CreateCardInstance(ordinary, 1);
            game.ZoneManager.MoveToHand(hand, 1);
            BtFixture.Action(game);
            Assert.IsFalse(game.TurnManager.PlayCard(1, hand.UID, areas[0]));
            var covert = game.CardManager.CreateCardInstance(ordinary, 1);
            covert.SetCovert(true);
            game.ZoneManager.MoveToArea(covert, areas[0], 1);
            game.CardManager.RevealCard(covert);
            Assert.IsTrue(covert.IsCovert);

            game.AreaManager.ResolveAreaWon(areas[0], 1);
            game.AreaManager.ResolveAreaWon(areas[1], 1);
            Assert.AreEqual(-2, game.PlayerManager.GetScoreTotal(1));
            Assert.IsFalse(game.PlayerManager.IsGameOver);
            game.AreaManager.ResolveAreaWon(areas[2], 1);
            Assert.AreEqual(3, game.PlayerManager.GetScoreZoneDestroyMarks(1));
            Assert.IsTrue(game.PlayerManager.IsGameOver);
        }

        [Scenario("SCN-JZ010-LETHAL-STRIKE-RELOCATION")]
        public void TestJZ010_本卡袭击致死后可选另一区移动并潜伏()
        {
            var game = BtFixture.Game();
            var victimTemplate = JzWmFixture.Probe("strike-victim");
            victimTemplate.Defense = 1;
            var victim = JzWmFixture.Field(game, victimTemplate, 2);
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            var source = game.CardManager.CreateCardInstance(Load("JZ010"), 1);
            source.SetCovert(true);
            game.ZoneManager.MoveToArea(source, victim.ZoneDetailId, 1);
            game.CardManager.RevealCard(source);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, gateway.PendingRequestAt(0)?.RequestKind);
            gateway.AnswerAt(0, victim.UID);
            Top(game);
            Assert.AreEqual(CardZone.Graveyard, victim.CurrentZone);
            var relocate = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, relocate?.RequestKind);
            string destination = JzWmFixture.Area(game, 1);
            Assert.IsTrue(relocate.OptionUids.SequenceEqual(new[] { destination }));
            gateway.AnswerAt(0, destination);
            Top(game);
            Assert.AreEqual(destination, source.ZoneDetailId);
            Assert.IsTrue(source.IsCovert);
        }

        [Scenario("SCN-JZ014-PLACE-FAIRY")]
        public void TestJZ014_真实发动按黑白刀总数筛手牌()
        {
            var game = BtFixture.Game();
            var source = JzWmFixture.Field(game, Load("JZ014"));
            var acceptable = game.CardManager.CreateCardInstance(JzWmFixture.Probe("eligible-fairy", "仙灵"), 1);
            var high = game.CardManager.CreateCardInstance(JzWmFixture.Probe("large-fairy", "仙灵"), 1);
            var other = game.CardManager.CreateCardInstance(JzWmFixture.Probe("non-fairy"), 1);
            foreach (var card in new[] { high, acceptable, other }) game.ZoneManager.MoveToHand(card, 1);
            game.CardManager.AddCounter(high, "黑刀", 20);
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            var ability = BtFixture.Effect(source, "JZ014_1_ShowAndPlaceFairy");
            int mana = game.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(game.EffectEngine.ActivateAbility(source, ability, null));
            Assert.AreEqual(mana - 2, game.PlayerManager.GetAvailableMana(1));
            Assert.IsTrue(source.IsTapped);
            Top(game);
            var request = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectHandCard, request?.RequestKind);
            Assert.IsTrue(request.OptionUids.SequenceEqual(new[] { acceptable.UID }));
            gateway.AnswerAt(0, acceptable.UID);
            Assert.AreEqual(source.ZoneDetailId, acceptable.ZoneDetailId);
            Assert.AreEqual(CardZone.AreaZone, acceptable.CurrentZone);
            Assert.IsFalse(acceptable.IsCovert);
        }

        [Scenario("SCN-JZ014-HAND-DISPLAY-AND-SEAT")]
        public void TestJZ014_原发动席位独享手牌候选且公开展示后才进场()
        {
            foreach (bool stolen in new[] { false, true })
            {
                var game = BtFixture.Game();
                var source = JzWmFixture.Field(game, Load("JZ014"));
                var own = game.CardManager.CreateCardInstance(JzWmFixture.Probe("own-fairy", "仙灵"), 1);
                var enemy = game.CardManager.CreateCardInstance(JzWmFixture.Probe("enemy-fairy", "仙灵"), 2);
                game.ZoneManager.MoveToHand(own, 1);
                game.ZoneManager.MoveToHand(enemy, 2);
                string area = source.ZoneDetailId;
                var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendInspect = true });
                Assert.IsTrue(game.EffectEngine.ActivateAbility(source, BtFixture.Effect(source, "JZ014_1_ShowAndPlaceFairy"), null));
                if (stolen) game.ZoneManager.ChangeController(source, 2);
                Top(game);
                var choose = gateway.PendingRequestAt(0);
                Assert.AreEqual(1, choose?.PlayerId, "候选请求只发给发动者");
                Assert.IsTrue(choose.OptionUids.Contains(own.UID));
                Assert.IsFalse(choose.OptionUids.Contains(enemy.UID));
                gateway.AnswerAt(0, own.UID);
                Assert.IsTrue(game.BuildSnapshotFor(2).RevealLog.Any(e => e.Card?.Uid == own.UID), "公开记录必须在等待确认时已下发");
                Assert.AreEqual(CardZone.Hand, own.CurrentZone);
                Assert.AreEqual(source.UID, game.StackManager.Resolving?.SourceCardUid);
                Assert.AreEqual(1, gateway.PendingRequestAt(0)?.PlayerId);
                gateway.AnswerAt(0, own.UID);
                Assert.AreEqual(2, gateway.PendingRequestAt(0)?.PlayerId);
                Assert.AreEqual(CardZone.Hand, own.CurrentZone);
                gateway.AnswerAt(0, own.UID);
                Assert.AreEqual(CardZone.AreaZone, own.CurrentZone);
                Assert.AreEqual(area, own.ZoneDetailId);
                Assert.AreEqual(CardZone.Hand, enemy.CurrentZone);
                Assert.AreEqual(0, game.TurnManager.DecisionHoldDepth);
            }
        }

        [Scenario("SCN-JZ017-UNTARGETABLE-SLUGGISH")]
        public void TestJZ017_双方不能取目标但群体可选中且同区死亡领域横置进场()
        {
            var game = BtFixture.Game();
            var unicorn = JzWmFixture.Field(game, Load("JZ017"));
            Assert.IsTrue(TargetValidity.BlocksTargeting(unicorn, 1));
            Assert.IsTrue(TargetValidity.BlocksTargeting(unicorn, 2));
            Assert.IsTrue(TargetValidity.CheckRestrictions(null, "", unicorn, 2, isTargeting: false));

            var death = JzWmFixture.Probe("death-domain");
            death.MagicDomains.Add(MagicDomain.Death);
            var local = JzWmFixture.Field(game, death, 2);
            var distant = JzWmFixture.Field(game, death, 1, 1);
            Assert.IsTrue(local.IsTapped);
            Assert.IsFalse(distant.IsTapped);
            game.ZoneManager.MoveToHand(unicorn, 1);
            Assert.IsFalse(local.HasActiveKeyword("迟缓"));
        }

        [Scenario("SCN-JZ017-PRINTED-DOMAIN-ENTRY")]
        public void TestJZ017_印刷鲜血正常进场_同区死亡领域角色横置()
        {
            var game = BtFixture.Game();
            var unicorn = JzWmFixture.Field(game, Load("JZ017"));
            Assert.IsTrue(unicorn.PlayerTemplate.MagicDomains.SequenceEqual(new[] { MagicDomain.Blood }));
            Assert.IsFalse(unicorn.HasActiveKeyword(SlowKeywordRule.Keyword));
            Assert.IsFalse(unicorn.IsTapped);

            var death = JzWmFixture.Probe("death");
            death.MagicDomains.Add(MagicDomain.Death);
            var ally = JzWmFixture.Field(game, death);
            var enemy = JzWmFixture.Field(game, death, 2);
            Assert.IsTrue(ally.IsTapped && enemy.IsTapped);
            Assert.IsFalse(JzWmFixture.Field(game, death, 1, 1).IsTapped);
            Assert.IsFalse(JzWmFixture.Field(game, JzWmFixture.Probe("ordinary")).IsTapped);

            var printed = JzWmFixture.Probe("printed");
            printed.EffectDataList.Add(KeywordEffects.Slow());
            Assert.IsTrue(JzWmFixture.Field(game, printed, 1, 1).IsTapped);

            var independent = game.CardManager.CreateCardInstance(JzWmFixture.Probe("independent"), 1);
            independent.Grant("Keyword", SlowKeywordRule.Keyword);
            game.ZoneManager.MoveToArea(independent, JzWmFixture.Area(game, 1), 1);
            Assert.IsTrue(independent.IsTapped);
            game.ZoneManager.MoveToHand(unicorn, 1);
            Assert.IsFalse(ally.HasActiveKeyword(SlowKeywordRule.Keyword));
            Assert.IsFalse(enemy.HasActiveKeyword(SlowKeywordRule.Keyword));
        }

        private static CardInstance InstallSummerCouncil(GameInitializer game)
            => InstallCouncil(game, "MSJZ02_shengxiawangting");

        private static CardInstance InstallCouncil(GameInitializer game, string uid)
        {
            var template = Script.IO.CardTemplateLookup.LoadCouncilByPath($"res://Cards/Data/CouncilCards/JZ/{uid}.tres");
            Assert.IsTrue(game.EffectEngine.ReplaceCouncil(1, template));
            return CouncilMarks.GetCouncil(game.ZoneManager, 1);
        }

        [Scenario("SCN-MSJZ03-TIME-AND-PRIEST")]
        public void TestMSJZ03_地区为单一合法目标且弃鸣钟教派牌是入栈前代价()
        {
            var game = BtFixture.Game();
            var council = InstallCouncil(game, "MSJZ03_morizhong");
            Assert.IsFalse(council.CouncilTemplate.CanBeInitialCouncil);
            var area = game.AreaManager.GetAreaInstance(JzWmFixture.Area(game, 1));
            game.CardManager.AddCounter(area, "时间标志", 3);
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            Assert.IsTrue(game.PlayerActionService.TryBeginActivationChoiceOnline(1, council.UID, "MSJZ03_1_TimeMarker", null, -1));
            Assert.IsTrue(gateway.PendingRequestAt(0).OptionUids.Contains(area.UID), "空场也可以选择地区");
            gateway.AnswerAt(0, area.UID);
            Top(game);
            Assert.IsTrue(game.AreaManager.IsAreaDestroyed(area.UID));

            council.IsTapped = false;
            BtFixture.Action(game);
            var eligible = JzWmFixture.Probe("discard-cultist");
            eligible.Organization = "鸣钟教派";
            var discard = game.CardManager.CreateCardInstance(eligible, 1);
            game.ZoneManager.MoveToHand(discard, 1);
            Assert.IsTrue(game.PlayerActionService.TryBeginActivationChoiceOnline(1, council.UID, "MSJZ03_2_PendulumPriest", null, -1));
            gateway.AnswerAt(0, area.UID);
            Assert.IsTrue(gateway.PendingRequestAt(0).OptionUids.Contains(discard.UID));
            gateway.AnswerAt(0, discard.UID);
            Assert.AreEqual(CardZone.Graveyard, discard.CurrentZone);
            Top(game);
            Assert.IsTrue(game.ZoneManager.GetZoneCards(CardZone.AreaZone, 1, area.UID)
                .Any(c => c.PlayerTemplate?.UID == "TK009_zhongbaijisi"));
        }

        [Scenario("SCN-MSJZ03-CHARACTER-AND-ATTACHMENT-TIME")]
        public void TestMSJZ03_角色与附属目标按所在地区合计时间且不累计外区()
        {
            foreach (bool pickAttachment in new[] { false, true })
            {
                var game = BtFixture.Game();
                var council = InstallCouncil(game, "MSJZ03_morizhong");
                var host = JzWmFixture.Field(game, JzWmFixture.Probe("time-host"), 2, 1);
                var template = JzWmFixture.Probe("time-attachment");
                template.CategoryFlag = CardCategory.Attachment;
                var attached = game.CardManager.CreateCardInstance(template, 2);
                game.ZoneManager.AttachAndRegister(attached, host);
                string area = host.ZoneDetailId;
                var remote = game.AreaManager.GetAreaInstance(JzWmFixture.Area(game));
                game.CardManager.AddCounter(remote, "时间标志", 3);
                game.CardManager.AddCounter(game.AreaManager.GetAreaInstance(area), "时间标志", 1);
                game.CardManager.AddCounter(host, "时间标志", 1);
                if (pickAttachment) game.CardManager.AddCounter(attached, "时间标志", 1);
                var gateway = TestGateway.InstallAny(game, new PendingGateway());
                Assert.IsTrue(game.PlayerActionService.TryBeginActivationChoiceOnline(1, council.UID,
                    "MSJZ03_1_TimeMarker", null, -1));
                var pool = gateway.PendingRequestAt(0).OptionUids;
                Assert.IsTrue(pool.Contains(host.UID) && pool.Contains(attached.UID) && pool.Contains(area));
                gateway.AnswerAt(0, pickAttachment ? attached.UID : host.UID);
                Top(game);
                Assert.IsTrue(council.IsTapped);
                Assert.IsFalse(game.AreaManager.IsAreaDestroyed(remote.UID));
                Assert.AreEqual(pickAttachment, game.AreaManager.IsAreaDestroyed(area));
                if (!pickAttachment) Assert.AreEqual(2, host.Counters["时间标志"]);
            }
        }

        [Scenario("SCN-MSJZ01-RAPTOR-RECRUIT-AND-EQUIP")]
        public void TestMSJZ01_构筑按副名且牺牲资产检索及下一张装备依宿主判定费用()
        {
            var game = BtFixture.Game();
            var council = InstallCouncil(game, "MSJZ01_mengqinzhanshuxiaozu");
            var raptor = JzWmFixture.Probe("council-raptor");
            raptor.SubCardName = "“猛禽”战术小组";
            Assert.IsFalse(council.CouncilTemplate.ValidateDeck(Enumerable.Repeat(raptor, 14).ToList()));
            Assert.IsTrue(council.CouncilTemplate.ValidateDeck(Enumerable.Repeat(raptor, 15).ToList()));
            var searched = game.CardManager.CreateCardInstance(raptor, 1);
            game.ZoneManager.MoveToDeckTop(searched, 1);
            var victim = game.ZoneManager.GetZoneCards(CardZone.AssetZone, 1).Last();
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            Assert.IsTrue(game.PlayerActionService.TryBeginActivationChoiceOnline(1, council.UID, "MSJZ01_1_RecruitRaptor", null, -1));
            Assert.IsTrue(gateway.PendingRequestAt(0).OptionUids.Contains(victim.UID));
            gateway.AnswerAt(0, victim.UID);
            Assert.AreEqual(CardZone.Graveyard, victim.CurrentZone);
            Top(game);
            gateway.AnswerAt(0, searched.UID);
            Assert.AreEqual(CardZone.Hand, searched.CurrentZone);

            var regularHost = JzWmFixture.Field(game, JzWmFixture.Probe("ordinary-host"));
            var raptorHost = JzWmFixture.Field(game, raptor);
            var equipment = JzWmFixture.Probe("equipment", "装备");
            equipment.CategoryFlag = CardCategory.Attachment;
            equipment.Cost = 1;
            equipment.TargetRules.Add(TargetRule.Make(TargetKind.Character));
            foreach (bool firstIsRaptor in new[] { false, true })
            {
                council.IsTapped = false;
                BtFixture.Action(game);
                Assert.IsTrue(game.PlayerActionService.ActivateAbility(council,
                    council.CouncilTemplate.ActivationOptions[1].EffectDataList[0], null));
                Top(game);
                var card = game.CardManager.CreateCardInstance(equipment, 1);
                game.ZoneManager.MoveToHand(card, 1);
                var host = firstIsRaptor ? raptorHost : regularHost;
                int mana = game.PlayerManager.GetAvailableMana(1);
                BtFixture.Action(game);
                Assert.IsTrue(game.TurnManager.PlayCard(1, card.UID, host.ZoneDetailId, host.UID));
                Assert.AreEqual(mana - (firstIsRaptor ? 0 : 1), game.PlayerManager.GetAvailableMana(1));
                Assert.AreEqual(0, game.EffectEngine.GetCostModification(1, card, equipment.CardName, attachmentHost: raptorHost));
                Top(game);
            }
        }

        [Scenario("SCN-MSJZ04-BEFORE-HAND-AND-HOST-DEATH")]
        public void TestMSJZ04_起手前私有检索去重且本方宿主死于异地区时置入暗藏者()
        {
            const string path = "res://Cards/Data/CouncilCards/JZ/MSJZ04_pojianzhejiaotuan.tres";
            const string mainCard = "res://Cards/Data/PlayerCards/JZ/JZ058_emengcanxiang.tres";
            var deck = new Script.IO.DeckList();
            deck.Councils.Add(new Script.IO.DeckList.DeckEntry { TemplatePath = path });
            deck.Cards.Add(new Script.IO.DeckList.DeckEntry { TemplatePath = mainCard, Copies = 12 });
            var game = new GameInitializer { DebugSeed = 20261112, P1DeckOverride = deck };
            game.InitializeAll();
            game.PlayerActionService.SetupInitialAreas(2);
            game.TurnManager.SetTriggerView(new EnterAllTriggerView());
            var other = game.CardManager.CreateCardInstance(JzWmFixture.Probe("second-nightmare", "梦魇"), 1);
            game.ZoneManager.MoveToDeckTop(other, 1);
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            var deal = game.DealOpeningHandsAsync();
            Assert.IsFalse(deal.IsCompleted);
            Assert.AreEqual(0, game.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count);
            Assert.IsTrue(gateway.PendingRequestAt(0).BeforeOpeningHand);
            var first = game.CardManager.GetInstance(gateway.PendingRequestAt(0).OptionUids.First(uid => uid != other.UID));
            Assert.IsTrue(gateway.PendingRequestAt(0).OptionUids.Contains(other.UID));
            gateway.AnswerManyAt(0, first.UID);
            Assert.IsTrue(deal.IsCompletedSuccessfully);
            Assert.AreEqual(6, game.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count);
            var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            Assert.AreEqual(1, council.SealedCards.Count);

            game.TurnManager.StartGame();
            BtFixture.Action(game);
            var enemy = JzWmFixture.Field(game, JzWmFixture.Probe("enemy-host", "宿主"), 2);
            var ally = JzWmFixture.Field(game, JzWmFixture.Probe("ally-host", "宿主"), 1, 1);
            JzWmFixture.Asset(game, 1, CardColor.Red);
            game.CardManager.ResolveDeath(enemy, CardManager.DeathCause.Sacrifice);
            var hostAsset = game.CardManager.CreateCardInstance(ally.PlayerTemplate, 1);
            game.ZoneManager.MoveToAsset(hostAsset, 1);
            game.CardManager.ResolveDeath(hostAsset, CardManager.DeathCause.Sacrifice);
            Assert.AreEqual(0, gateway.PendingCount);
            string location = ally.ZoneDetailId;
            game.CardManager.ResolveDeath(ally, CardManager.DeathCause.Sacrifice);
            var payment = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, payment?.RequestKind);
            gateway.AnswerAt(0, "__optpay_yes");
            Top(game);
            Assert.AreEqual(1, gateway.PendingRequestAt(0)?.PlayerId);
            Assert.AreEqual(council.UID, game.StackManager.Resolving?.SourceCardUid);
            Assert.AreEqual(CardZone.SealedZone, first.CurrentZone);
            gateway.AnswerAt(0, first.UID);
            Assert.IsFalse(game.EffectEngine.HasPendingSettlement);
            Assert.IsTrue(first.IsCovert);
            Assert.AreEqual(location, first.ZoneDetailId);
            Assert.AreEqual(0, council.SealedCards.Count);
        }

        [Scenario("SCN-MSJZ04-OPENING-SEARCH-LIMIT")]
        public void TestMSJZ04_真实开局检索最多五张且拒绝越权回包()
        {
            foreach (string selection in new[] { "five", "zero", "unconfirmed", "not-a-candidate", "same-card", "same-name", "six", "stale", "bot" })
            {
                var deck = new Script.IO.DeckList();
                deck.Councils.Add(new Script.IO.DeckList.DeckEntry
                {
                    TemplatePath = "res://Cards/Data/CouncilCards/JZ/MSJZ04_pojianzhejiaotuan.tres"
                });
                deck.Cards.Add(new Script.IO.DeckList.DeckEntry
                {
                    TemplatePath = "res://Cards/Data/PlayerCards/JZ/JZ058_emengcanxiang.tres", Copies = 12
                });
                var game = new GameInitializer { DebugSeed = 20261112, P1DeckOverride = deck };
                game.InitializeAll();
                var gateway = TestGateway.InstallAny(game, new PendingGateway());
                var different = Enumerable.Range(0, 6).Select(i =>
                {
                    var card = game.CardManager.CreateCardInstance(JzWmFixture.Probe($"nightmare-{i}", "梦魇"), 1);
                    game.ZoneManager.MoveToDeckTop(card, 1);
                    return card;
                }).ToArray();
                var disallowed = game.CardManager.CreateCardInstance(JzWmFixture.Probe("not-a-nightmare"), 1);
                game.ZoneManager.MoveToDeckTop(disallowed, 1);
                var duplicate = game.CardManager.CreateCardInstance(different[0].PlayerTemplate, 1);
                game.ZoneManager.MoveToDeckTop(duplicate, 1);
                var deal = game.DealOpeningHandsAsync();
                Assert.IsFalse(deal.IsCompleted);
                var request = gateway.PendingRequestAt(0);
                Assert.AreEqual(1, request.PlayerId);
                Assert.IsTrue(request.BeforeOpeningHand && request.SelectDistinctCardNames);
                Assert.AreEqual(0, request.SelectMin);
                Assert.AreEqual(5, request.SelectCount);
                Assert.IsTrue(different.All(card => request.OptionUids.Contains(card.UID)));
                Assert.IsTrue(request.OptionUids.Contains(duplicate.UID));
                Assert.IsFalse(request.OptionUids.Contains(disallowed.UID));
                if (selection == "stale") game.ZoneManager.MoveToHand(different[1], 1);
                var bot = selection == "bot" ? Script.Net.Godot.BotBrain.DecideChoice(request, game.BuildSnapshotFor(1), 1) : null;
                if (bot != null) Assert.IsTrue(bot.Confirmed && !bot.Cancelled);
                var answer = selection switch
                {
                    "five" => different.Take(5).Select(card => card.UID).ToArray(),
                    "not-a-candidate" => new[] { different[0].UID, disallowed.UID },
                    "same-card" => new[] { different[0].UID, different[0].UID },
                    "same-name" => new[] { different[0].UID, duplicate.UID },
                    "six" => different.Select(card => card.UID).ToArray(),
                    "stale" => new[] { different[0].UID, different[1].UID },
                    "bot" => bot.SelectedUids.ToArray(),
                    _ => Array.Empty<string>(),
                };
                if (selection == "unconfirmed") gateway.AnswerAt(0, different[0].UID);
                else gateway.AnswerManyAt(0, answer);
                Assert.IsTrue(deal.IsCompletedSuccessfully, selection);
                var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
                Assert.AreEqual("MSJZ04_pojianzhejiaotuan", council.CouncilTemplate.UID);
                Assert.AreEqual(1, gateway.CountOf(ChoiceRequest.Kind.SelectDeckCard), selection);
                Assert.AreEqual(0, gateway.PendingCount, selection);
                Assert.AreEqual(selection is "five" or "bot" ? 5 : 0, council.SealedCards.Count, selection);
                Assert.AreEqual(council.SealedCards.Count, council.SealedCards.Select(card => card.PlayerTemplate.CardName).Distinct().Count());
                Assert.IsFalse(council.SealedCards.Contains(disallowed));
                if (selection == "five") Assert.IsTrue(council.SealedCards.Select(card => card.UID).SequenceEqual(answer));
                Assert.AreEqual(selection == "stale" ? 7 : 6, game.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count);
            }
        }

        [Scenario("SCN-JZ020-FAIRY-COST-AND-TRANSFORM")]
        public void TestJZ020_牺牲仙灵锁定检索费用并在结算后转变本方秘社()
        {
            var game = BtFixture.Game();
            var council = InstallSummerCouncil(game);
            var spell = game.CardManager.CreateCardInstance(Load("JZ020"), 1);
            game.ZoneManager.MoveToHand(spell, 1);
            var cost = JzWmFixture.Field(game, JzWmFixture.Probe("fairy-cost", "仙灵"));
            var nonFairy = JzWmFixture.Field(game, JzWmFixture.Probe("not-a-fairy"));
            var affordable = JzWmFixture.Probe("fairy-cost-one", "仙灵");
            affordable.Cost = 1;
            var expensive = JzWmFixture.Probe("fairy-cost-two", "仙灵");
            expensive.Cost = 2;
            var picked = game.CardManager.CreateCardInstance(affordable, 1);
            game.ZoneManager.MoveToDeckTop(picked, 1);
            game.ZoneManager.MoveToDeckTop(game.CardManager.CreateCardInstance(expensive, 1), 1);
            string area = JzWmFixture.Area(game, 1);
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            Assert.IsFalse(game.TurnManager.PlayCard(1, spell.UID, area, extraRevealUids: new List<string> { nonFairy.UID }));
            Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID, area, extraRevealUids: new List<string> { cost.UID }));
            Assert.AreEqual(CardZone.Graveyard, cost.CurrentZone);
            int version = council.VersionId;
            Top(game);
            var search = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectDeckCard, search?.RequestKind);
            Assert.IsTrue(search.OptionUids.SequenceEqual(new[] { picked.UID }));
            gateway.AnswerAt(0, picked.UID);
            Assert.AreEqual(area, picked.ZoneDetailId);
            Assert.AreEqual("凛冬王廷", council.CouncilTemplate.CardName);
            Assert.AreEqual(version, council.VersionId);
        }

        [Scenario("SCN-MSJZ02-SEASONAL-TRANSFORM")]
        public void TestMSJZ02_第四位正面仙灵强制转变且凛冬无角色时转回()
        {
            var game = BtFixture.Game();
            var council = InstallSummerCouncil(game);
            int version = council.VersionId;
            game.CardManager.AddCounter(council, CouncilMarks.Exposed);
            var fodder = game.CardManager.CreateCardInstance(JzWmFixture.Probe("season-council-seal"), 2);
            Assert.IsTrue(game.TurnManager.SealCard(fodder, council));
            var fairy = JzWmFixture.Probe("season-fairy", "仙灵");
            for (int i = 0; i < 3; i++) JzWmFixture.Field(game, fairy);
            Assert.IsTrue(game.StackManager.IsEmpty);
            var fourth = JzWmFixture.Field(game, fairy, 1, 1);
            game.TurnManager.TryEvaluateStateTriggers();
            BtFixture.AssertStacked(game, council);
            Top(game);
            Assert.AreEqual("凛冬王廷", council.CouncilTemplate.CardName);
            Assert.IsFalse(council.CouncilTemplate.CanBeInitialCouncil);
            Assert.AreEqual(version, council.VersionId, "秘社转变不变版");
            Assert.AreEqual(1, council.Counters[CouncilMarks.Exposed]);
            Assert.AreEqual(council, fodder.SealedBy);

            foreach (var card in game.ZoneManager.GetZoneCards(CardZone.AreaZone, 1).Where(card => card != fourth).ToArray())
                game.ZoneManager.MoveToHand(card, 1);
            game.TurnManager.EmitPoints.OnTurnStarted();
            BtFixture.AssertStacked(game, council);
            Top(game);
            Assert.AreEqual(CardZone.Graveyard, fourth.CurrentZone);
            Assert.AreEqual("盛夏王廷", council.CouncilTemplate.CardName);
            Assert.AreEqual(version, council.VersionId, "秘社转回也不变版");
            Assert.AreEqual(1, council.Counters[CouncilMarks.Exposed]);
            Assert.AreEqual(council, fodder.SealedBy);
        }

        [Scenario("SCN-ZHMSJZ02-ATTACHED-CHARACTER-PREVENTS-REVERT")]
        public void TestZHMSJZ02_场上仍有正面地区附属角色则不转回()
        {
            var game = BtFixture.Game();
            var council = InstallSummerCouncil(game);
            Assert.IsTrue(game.CardManager.TransformCard(council));
            var ordinary = JzWmFixture.Field(game, JzWmFixture.Probe("winter-sacrifice"), 2);
            var covert = JzWmFixture.Field(game, JzWmFixture.Probe("winter-covert"), 2);
            covert.SetCovert(true);
            string area = JzWmFixture.Area(game, 1);
            var attachment = JzWmFixture.Probe("winter-attachment");
            attachment.CategoryFlag = CardCategory.Attachment;
            var pureAttachment = game.CardManager.CreateCardInstance(attachment, 2);
            game.ZoneManager.AttachAndRegister(pureAttachment, null, area);
            var attachedCharacter = game.CardManager.CreateCardInstance(Load("JZ072"), 2);
            game.ZoneManager.AttachAndRegister(attachedCharacter, null, area);
            var gateway = TestGateway.InstallAny(game, new PendingGateway());

            game.TurnManager.EmitPoints.OnTurnStarted();
            BtFixture.AssertStacked(game, council);
            Top(game);
            var choice = gateway.PendingRequestAt(0);
            Assert.AreEqual(2, choice?.PlayerId);
            Assert.IsTrue(new HashSet<string>(choice.OptionUids).SetEquals(new[] { ordinary.UID, attachedCharacter.UID }));
            gateway.AnswerAt(0, ordinary.UID);
            Assert.AreEqual(CardZone.Graveyard, ordinary.CurrentZone);
            Assert.AreEqual(CardZone.AttachedZone, attachedCharacter.CurrentZone);
            Assert.AreEqual("凛冬王廷", council.CouncilTemplate.CardName);

            game.TurnManager.EmitPoints.OnTurnStarted();
            Top(game);
            Assert.IsTrue(gateway.PendingRequestAt(0).OptionUids.SequenceEqual(new[] { attachedCharacter.UID }));
            gateway.AnswerAt(0, attachedCharacter.UID);
            Assert.AreEqual(CardZone.Graveyard, attachedCharacter.CurrentZone);
            Assert.AreEqual(CardZone.AreaZone, covert.CurrentZone);
            Assert.AreEqual(CardZone.AttachedZone, pureAttachment.CurrentZone);
            Assert.AreEqual("盛夏王廷", council.CouncilTemplate.CardName);
        }

        [Scenario("SCN-MSJZ02-PAID-FAIRY-TOKEN")]
        public void TestMSJZ02_先手时支付三费横置并在指定地区生成斗士()
        {
            var game = BtFixture.Game();
            var council = InstallSummerCouncil(game);
            var ability = council.CouncilTemplate.ActivationOptions[0].EffectDataList[0];
            string area = JzWmFixture.Area(game, 1);
            int mana = game.PlayerManager.GetAvailableMana(1);
            game.TurnManager.FirstPlayerId = 2;
            game.PlayerManager.SetFirstPlayer(game.TurnManager.FirstPlayerId);
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionSecond;
            Assert.IsFalse(ActivateEligibility.CanActivateEffect(council, ability, game.TurnManager,
                game.PlayerManager, game.CardManager, 1));
            Assert.IsFalse(game.EffectEngine.ActivateAbility(council, ability, null, -1, null, area));
            Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(1));
            Assert.IsFalse(council.IsTapped);
            Assert.IsTrue(game.StackManager.IsEmpty);
            BtFixture.Action(game);
            game.PlayerManager.SetFirstPlayer(game.TurnManager.FirstPlayerId);
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            Assert.IsTrue(game.PlayerActionService.TryBeginActivationChoiceOnline(1, council.UID, ability.EffectId, null, -1));
            Assert.IsTrue(gateway.PendingRequestAt(0).OptionUids.Contains(area));
            gateway.AnswerAt(0, area);
            Assert.AreEqual(mana - 3, game.PlayerManager.GetAvailableMana(1));
            Assert.IsTrue(council.IsTapped);
            Top(game);
            Assert.IsTrue(game.ZoneManager.GetZoneCards(CardZone.AreaZone, 1, area)
                .Any(c => c.PlayerTemplate?.UID == "TK006_xianlingdoushi"));
        }

        [Scenario("SCN-JZ023-PAID-UNCOVER")]
        public void TestJZ023_真实现身选自己为弃牌目标再付一费()
        {
            var game = BtFixture.Game();
            var source = JzWmFixture.Field(game, Load("JZ023"));
            var vampire = game.CardManager.CreateCardInstance(JzWmFixture.Probe("new-vampire", "吸血鬼"), 1);
            vampire.SetCovert(true);
            game.ZoneManager.MoveToArea(vampire, source.ZoneDetailId, 1);
            var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendPlayer = true });
            int mana = game.PlayerManager.GetAvailableMana(1);
            game.CardManager.RevealCard(vampire);
            Assert.AreEqual(ChoiceRequest.Kind.SelectPlayer, gateway.PendingRequestAt(0)?.RequestKind);
            gateway.AnswerPlayerAt(0, 1);
            var pay = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, pay?.RequestKind);
            Assert.IsTrue(game.StackManager.IsEmpty);
            gateway.AnswerAt(0, pay.OptionUids[0]);
            Assert.AreEqual(mana - 1, game.PlayerManager.GetAvailableMana(1));
            BtFixture.AssertStacked(game, source);
            Top(game);
            Assert.AreEqual(1, vampire.Counters["黑刀"]);
            var discard = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectHandCard, discard?.RequestKind);
            Assert.AreEqual(1, discard.PlayerId);
            gateway.AnswerLast();
            JzWmFixture.Settle(game);
        }

        [Scenario("SCN-JZ023-UNCOVERED-ROLE-VERSION")]
        public void TestJZ023_触发角色在响应期间变版不收标志也不弃牌()
        {
            var game = BtFixture.Game();
            var source = JzWmFixture.Field(game, Load("JZ023"));
            var vampire = game.CardManager.CreateCardInstance(JzWmFixture.Probe("changed-vampire", "吸血鬼"), 1);
            vampire.SetCovert(true);
            game.ZoneManager.MoveToArea(vampire, source.ZoneDetailId, 1);
            var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendPlayer = true });
            game.CardManager.RevealCard(vampire);
            gateway.AnswerPlayerAt(0, 1);
            gateway.AnswerAt(0, "__optpay_yes");
            BtFixture.AssertStacked(game, source);
            var entry = game.StackManager.Entries.Single(e => e.SourceCardUid == source.UID);
            Assert.AreEqual(vampire.VersionId, entry.ContextCardVersionId);

            game.CardManager.ReturnCardToHand(vampire);
            game.ZoneManager.MoveToArea(vampire, source.ZoneDetailId, 1);
            Assert.AreNotEqual(entry.ContextCardVersionId, vampire.VersionId);
            int handCount = game.TurnManager.GetHandOf(1).Count;
            Top(game);
            Assert.IsFalse(vampire.Counters.ContainsKey("黑刀"), "旧现身效果不能写入当前版本");
            Assert.AreEqual(0, gateway.PendingCount, "前一段失败，跳过弃牌窗口");
            Assert.AreEqual(handCount, game.TurnManager.GetHandOf(1).Count);
        }

        [Scenario("SCN-JZ027-SOURCE-BOUND-CONTROL")]
        public void TestJZ027_现身夺控与奴仆类别持续到来源离场()
        {
            var game = BtFixture.Game();
            var local = JzWmFixture.Field(game, JzWmFixture.Probe("local-human", "人类"), 2);
            var remote = JzWmFixture.Field(game, JzWmFixture.Probe("remote-human", "人类"), 2, 1);
            var source = game.CardManager.CreateCardInstance(Load("JZ027"), 1);
            source.SetCovert(true);
            game.ZoneManager.MoveToArea(source, JzWmFixture.Area(game), 1);
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            game.CardManager.RevealCard(source);
            var request = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, request?.RequestKind);
            Assert.IsTrue(request.OptionUids.Contains(local.UID));
            Assert.IsFalse(request.OptionUids.Contains(remote.UID));
            gateway.AnswerAt(0, local.UID);
            JzWmFixture.Settle(game);
            Assert.AreEqual(1, local.ControllerId);
            Assert.IsTrue(local.HasSubCategory("奴仆"));
            game.EffectEngine.ExpireTurnEndEffects(game.EffectEngine.CurrentTurn);
            Assert.AreEqual(1, local.ControllerId);
            game.ZoneManager.MoveToHand(source, 1);
            Assert.AreEqual(2, local.ControllerId);
            Assert.IsFalse(local.HasSubCategory("奴仆"));
        }

        [Scenario("SCN-JZ027-SOURCE-VERSION-BEFORE-CONTROL")]
        public void TestJZ027_现身夺控入栈后来源潜伏则不夺控或授予奴仆()
        {
            var game = BtFixture.Game();
            var victim = JzWmFixture.Field(game, JzWmFixture.Probe("local-human", "人类"), 2);
            var source = game.CardManager.CreateCardInstance(Load("JZ027"), 1);
            source.SetCovert(true);
            game.ZoneManager.MoveToArea(source, victim.ZoneDetailId, 1);
            var gateway = TestGateway.InstallAny(game, new PendingGateway());

            game.CardManager.RevealCard(source);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, gateway.PendingRequestAt(0)?.RequestKind);
            gateway.AnswerAt(0, victim.UID);
            var entry = game.StackManager.Top;
            Assert.AreEqual(source.UID, entry?.SourceCardUid);
            Assert.AreEqual(source.VersionId, entry.SourceVersionId);

            var pursuit = BtFixture.Hand(game, "JC063_jingchezhuibu", 2);
            game.PlayerManager.GrantTemporaryMana(2, 10);
            game.TurnManager.PriorityPlayerId = 2;
            Assert.IsTrue(game.TurnManager.PlayCard(2, pursuit.UID, targetCardUid: source.UID, modeIndex: 0));
            Top(game);
            Assert.IsTrue(source.IsCovert);
            Assert.IsTrue(source.VersionId != entry.SourceVersionId);
            Assert.AreEqual(victim.UID, game.StackManager.Top.TargetCardUid);

            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AreaZone, victim.CurrentZone);
            Assert.AreEqual(2, victim.ControllerId);
            Assert.IsFalse(victim.HasSubCategory("奴仆"));
        }

        [Scenario("SCN-JZ027-TARGET-VERSION-BEFORE-CONTROL")]
        public void TestJZ027_目标翻面后旧触发不得夺控()
        {
            var game = BtFixture.Game();
            var victim = JzWmFixture.Field(game, Load("XQ052"), 2);
            var source = StackHadassahControl(game, victim);
            var entry = game.StackManager.Top;
            Assert.AreEqual(victim.VersionId, entry.TargetVersionId);

            FlipByPursuit(game, victim);
            game.CardManager.RevealCard(victim);
            Assert.IsFalse(victim.IsCovert, "目标再度现身，以当前朝向仍符合原选目标条件");
            Assert.IsTrue(victim.HasSubCategory("人类"));
            Assert.AreNotEqual(entry.TargetVersionId, victim.VersionId);
            Assert.AreEqual(entry.SourceVersionId, source.VersionId);
            Assert.AreEqual(entry, game.StackManager.Top);

            JzWmFixture.Settle(game);
            Assert.AreEqual(2, victim.ControllerId);
            Assert.IsFalse(victim.HasSubCategory("奴仆"));
        }

        [Scenario("SCN-JZ027-TARGET-FLIP-RETURNS-CONTROL")]
        public void TestJZ027_夺控后目标潜伏归还控制权并撤销奴仆()
        {
            var game = BtFixture.Game();
            var victim = JzWmFixture.Field(game, Load("XQ052"), 2);
            var source = StackHadassahControl(game, victim);
            JzWmFixture.Settle(game);
            Assert.AreEqual(1, victim.ControllerId);
            Assert.IsTrue(victim.HasSubCategory("奴仆"));
            int beforeFlip = victim.VersionId;
            string area = victim.ZoneDetailId;

            FlipByPursuit(game, victim);
            Assert.AreNotEqual(beforeFlip, victim.VersionId);
            Assert.AreEqual(area, victim.ZoneDetailId);
            Assert.AreEqual(2, victim.ControllerId);
            Assert.IsFalse(victim.CurrentSubCategories.Contains("奴仆"));
            Assert.IsFalse(source.IsCovert, "来源仍在场且正面");

            game.CardManager.RevealCard(victim);
            Assert.AreEqual(2, victim.ControllerId);
            Assert.IsFalse(victim.HasSubCategory("奴仆"));
        }

        [Scenario("SCN-JZ027-TARGET-FLIP-OVERLAPPING-CONTROL")]
        public void TestJZ027_目标潜伏后其他夺控按其期限结束且不会恢复旧奴仆效果()
        {
            foreach (bool temporaryFirst in new[] { false, true })
            {
                var game = BtFixture.Game();
                var victim = JzWmFixture.Field(game, Load("XQ052"), 2);
                int temporaryController = temporaryFirst ? 1 : 2;
                if (temporaryFirst) CastTemporaryControl(game, victim, temporaryController);

                int hadassahController = 3 - temporaryController;
                StackHadassahControl(game, victim, hadassahController);
                JzWmFixture.Settle(game);
                Assert.AreEqual(hadassahController, victim.ControllerId);
                Assert.IsTrue(victim.HasSubCategory("奴仆"));

                if (!temporaryFirst) CastTemporaryControl(game, victim, temporaryController);

                FlipByPursuit(game, victim);
                Assert.AreEqual(temporaryController, victim.ControllerId, "潜伏后仍受操控心智影响");
                Assert.IsFalse(victim.CurrentSubCategories.Contains("奴仆"));
                game.CardManager.RevealCard(victim);
                Assert.AreEqual(temporaryController, victim.ControllerId);
                game.EffectEngine.ExpireTurnEndEffects(game.EffectEngine.CurrentTurn);
                Assert.AreEqual(2, victim.ControllerId, "操控心智到期后不得恢复已经失效的哈达莎夺控");
                Assert.IsFalse(victim.HasSubCategory("奴仆"));
            }
        }

        private static void CastTemporaryControl(GameInitializer game, CardInstance victim, int player)
        {
            var temporaryControl = BtFixture.Hand(game, "JC129_caokongxinzhi", player);
            game.TurnManager.FirstPlayerId = player;
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            game.TurnManager.PriorityPlayerId = player;
            game.PlayerManager.GrantTemporaryMana(player, 10);
            Assert.IsTrue(game.TurnManager.PlayCard(player, temporaryControl.UID, targetCardUid: victim.UID),
                game.TurnManager.LastPlayDenyReason);
            JzWmFixture.Settle(game);
            Assert.AreEqual(player, victim.ControllerId, "操控心智已经生效");
        }

        internal static CardInstance StackHadassahControl(GameInitializer game, CardInstance victim, int player = 1)
        {
            var source = game.CardManager.CreateCardInstance(Load("JZ027"), player);
            source.SetCovert(true);
            game.ZoneManager.MoveToArea(source, victim.ZoneDetailId, player);
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            game.CardManager.RevealCard(source);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, gateway.PendingRequestAt(0)?.RequestKind);
            gateway.AnswerAt(0, victim.UID);
            BtFixture.AssertStacked(game, source);
            TestGateway.Install(game, new AutoAnswerGateway());
            return source;
        }

        private static void FlipByPursuit(GameInitializer game, CardInstance victim)
        {
            var pursuit = BtFixture.Hand(game, "JC063_jingchezhuibu", 2);
            game.PlayerManager.GrantTemporaryMana(2, 10);
            game.TurnManager.PriorityPlayerId = 2;
            Assert.IsTrue(game.TurnManager.PlayCard(2, pursuit.UID, targetCardUid: victim.UID, modeIndex: 0),
                game.TurnManager.LastPlayDenyReason);
            Top(game);
            Assert.IsTrue(victim.IsCovert);
        }

        [Scenario("SCN-JZ036-SINGLE-CARD-OR-AREA")]
        public void TestJZ036_选一个角色附属或地区并在支付牺牲后累计标志()
        {
            foreach (TargetKind kind in new[] { TargetKind.Character, TargetKind.Attachment, TargetKind.Area })
            {
                var game = BtFixture.Game();
                var spell = game.CardManager.CreateCardInstance(Load("JZ036"), 1);
                game.ZoneManager.MoveToHand(spell, 1);
                var sacrifice = JzWmFixture.Field(game, JzWmFixture.Probe("blood-cost"), 1, 1);
                var host = JzWmFixture.Field(game, JzWmFixture.Probe("blood-target"), 2);
                var area = game.AreaManager.GetAreaInstance(host.ZoneDetailId);
                var target = host;
                if (kind == TargetKind.Attachment)
                {
                    var attachment = JzWmFixture.Probe("area-attachment");
                    attachment.CategoryFlag = CardCategory.Attachment;
                    target = game.CardManager.CreateCardInstance(attachment, 2);
                    game.ZoneManager.AttachAndRegister(target, host);
                }
                else if (kind == TargetKind.Area) target = area;
                game.CardManager.AddCounter(host, "时间标志", 3);
                var cost = new System.Collections.Generic.List<string> { sacrifice.UID };
                Assert.IsFalse(game.TurnManager.PlayCard(1, spell.UID, area.UID, host.UID, extraRevealUids: cost));
                Assert.AreEqual(CardZone.AreaZone, sacrifice.CurrentZone);
                Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID, kind == TargetKind.Area ? area.UID : null,
                    kind == TargetKind.Area ? null : target.UID, extraRevealUids: cost));
                Assert.AreEqual(CardZone.Graveyard, sacrifice.CurrentZone);
                Top(game);
                Assert.AreEqual(kind == TargetKind.Character ? 4 : 1, target.Counters["时间标志"]);
                Assert.IsTrue(game.AreaManager.IsAreaDestroyed(area.UID));
            }
        }

        [Scenario("SCN-JZ036-ZERO-COST-AND-LOST-TARGET")]
        public void TestJZ036_零张牺牲仍判阈值但响应令目标换版则不毁灭()
        {
            foreach (bool response in new[] { false, true })
            {
                var game = BtFixture.Game();
                var spell = BtFixture.Hand(game, "JZ036_xueji");
                var target = JzWmFixture.Field(game, JzWmFixture.Probe("blood-zero-target"), 2);
                var area = game.AreaManager.GetAreaInstance(target.ZoneDetailId);
                game.CardManager.AddCounter(area, "时间标志", 4);
                int version = target.VersionId;
                Assert.IsFalse(game.AreaManager.IsAreaDestroyed(area.UID));
                Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID, targetCardUid: target.UID,
                    extraRevealUids: new List<string>()));
                if (response)
                {
                    BtFixture.Response(game, "JZ005_shanshuo", target);
                    Top(game);
                    Assert.IsTrue(target.VersionId != version);
                    Assert.AreEqual(area.UID, target.ZoneDetailId);
                    Assert.IsFalse(target.IsCovert);
                }

                Top(game);
                Assert.AreEqual(4, area.Counters["时间标志"]);
                Assert.IsFalse(target.Counters.ContainsKey("时间标志"));
                Assert.AreEqual(!response, game.AreaManager.IsAreaDestroyed(area.UID));
            }
        }

        [Scenario("SCN-JZ051-TOP-EIGHT-CORPSES")]
        public void TestJZ051_只从牌库顶八张中取任意张完整同名牌()
        {
            var game = BtFixture.Game();
            var corpse = JzWmFixture.Probe("corpse");
            corpse.CardName = "无名尸体";
            var decoy = JzWmFixture.Probe("decoy");
            decoy.CardName = "另一具无名尸体";
            var below = game.CardManager.CreateCardInstance(corpse, 1);
            game.ZoneManager.MoveToDeckTop(below, 1);
            for (int i = 0; i < 6; i++)
                game.ZoneManager.MoveToDeckTop(game.CardManager.CreateCardInstance(decoy, 1), 1);
            var first = game.CardManager.CreateCardInstance(corpse, 1);
            var second = game.CardManager.CreateCardInstance(corpse, 1);
            game.ZoneManager.MoveToDeckTop(first, 1);
            game.ZoneManager.MoveToDeckTop(second, 1);

            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            var wendigo = game.CardManager.CreateCardInstance(Load("JZ051"), 1);
            game.ZoneManager.MoveToArea(wendigo, JzWmFixture.Area(game), 1);
            BtFixture.AssertStacked(game, wendigo);
            Top(game);
            var request = gateway.PendingRequestAt(0);
            Assert.IsTrue(new HashSet<string>(request.OptionUids).SetEquals(new[] { first.UID, second.UID }));
            Assert.AreEqual(0, request.SelectMin);
            gateway.AnswerAt(0, first.UID);
            Assert.AreEqual(wendigo.ZoneDetailId, first.ZoneDetailId);
            Assert.AreEqual(CardZone.Deck, second.CurrentZone);
            Assert.AreEqual(CardZone.Deck, below.CurrentZone);
        }

        [Scenario("SCN-JZ051-GRAVEYARD-RETURN")]
        public void TestJZ051_墓地行动先封印三张同名牌再于选定地区回场()
        {
            var game = BtFixture.Game();
            var source = BtFixture.Grave(game, Load("JZ051"));
            var corpse = Load("XQ046");
            var costs = Enumerable.Range(0, 3).Select(_ => BtFixture.Grave(game, corpse)).ToArray();
            var invalid = BtFixture.Grave(game, JzWmFixture.Probe("wrong-name"));
            var area = JzWmFixture.Area(game, 1);
            var effect = BtFixture.Effect(source, "JZ051_2_SealThreeCorpsesToReturn");
            var view = LegalityProjection.Build(game.CardManager, game.PlayerManager, game.TurnManager, game.ZoneManager, 1);
            Assert.IsTrue(view.ActivatableUids.Contains(source.UID));
            Assert.IsFalse(game.EffectEngine.ActivateAbility(source, effect, null, -1, null, area, null, null,
                new System.Collections.Generic.List<string> { costs[0].UID, costs[1].UID, invalid.UID }));
            Assert.IsTrue(costs.All(card => card.CurrentZone == CardZone.Graveyard));
            Assert.IsTrue(game.EffectEngine.ActivateAbility(source, effect, null, -1, null, area, null, null,
                costs.Select(card => card.UID).ToList()));
            var council = game.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0];
            Assert.IsTrue(costs.All(card => card.SealedBy == council));
            Assert.AreEqual(CardZone.Graveyard, source.CurrentZone);
            Top(game);
            Assert.AreEqual(area, source.ZoneDetailId);
            Assert.AreEqual(CardZone.AreaZone, source.CurrentZone);
        }

        [Scenario("SCN-JZ051-GRAVEYARD-PAYMENT-REPLIES")]
        public void TestJZ051_墓地窗口拒绝错误数量重复失效及取消且恰好三张才支付()
        {
            foreach (string reply in new[] { "three", "two", "four", "duplicate", "foreign", "stale", "cancel" })
            {
                var game = BtFixture.Game();
                var source = BtFixture.Grave(game, Load("JZ051"));
                var costs = Enumerable.Range(0, 4).Select(_ => BtFixture.Grave(game, Load("XQ046"))).ToArray();
                var other = BtFixture.Grave(game, JzWmFixture.Probe("not-a-nameless-corpse"));
                var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
                var gateway = TestGateway.InstallAny(game, new PendingGateway());
                string area = JzWmFixture.Area(game, 1);
                var activation = game.TurnManager.ActivateAbilityWithChoicesAsync(1, source.UID,
                    "JZ051_2_SealThreeCorpsesToReturn", null, -1);
                Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, gateway.PendingRequestAt(0)?.RequestKind);
                gateway.AnswerAt(0, area);
                var request = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.SelectZoneCard, request?.RequestKind);
                Assert.AreEqual(3, request.SelectCount);
                Assert.IsTrue(new HashSet<string>(request.OptionUids).SetEquals(costs.Select(card => card.UID)));
                Assert.IsTrue(game.TurnManager.IsAtomicLocked);

                if (reply == "stale")
                {
                    game.ZoneManager.MoveToHand(costs[0], 1);
                    game.ZoneManager.MoveToGraveyard(costs[0], 1);
                }
                var answer = reply switch
                {
                    "two" => new[] { costs[0].UID, costs[1].UID },
                    "four" => costs.Select(card => card.UID).ToArray(),
                    "duplicate" => new[] { costs[0].UID, costs[0].UID, costs[2].UID },
                    "foreign" => new[] { costs[0].UID, costs[1].UID, other.UID },
                    _ => costs.Take(3).Select(card => card.UID).ToArray(),
                };
                if (reply == "cancel") gateway.CancelAt(0);
                else gateway.AnswerManyAt(0, answer);
                bool paid = reply == "three";
                Assert.IsTrue(activation.IsCompletedSuccessfully, reply);
                Assert.AreEqual(paid, activation.Result, reply);
                Assert.IsFalse(game.TurnManager.IsAtomicLocked, reply);
                Assert.AreEqual(0, gateway.PendingCount, reply);
                Assert.AreEqual(paid ? 3 : 0, council.SealedCards.Count, reply);
                Assert.IsTrue(costs.Take(3).All(card => paid
                    ? card.CurrentZone == CardZone.SealedZone && card.SealedBy == council
                    : card.CurrentZone == CardZone.Graveyard), reply);
                Assert.AreEqual(CardZone.Graveyard, costs[3].CurrentZone, reply);
                Assert.AreEqual(CardZone.Graveyard, source.CurrentZone, reply);
                Assert.AreEqual(!paid, game.StackManager.IsEmpty, reply);
                if (!paid) continue;
                Top(game);
                Assert.AreEqual(area, source.ZoneDetailId);
                Assert.AreEqual(CardZone.AreaZone, source.CurrentZone);
            }
        }

        [Scenario("SCN-JZ071-SHIKIGAMI-TRIGGER")]
        public void TestJZ071_分别侦听自身及本方式神进场()
        {
            var game = BtFixture.Game();
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            var source = JzWmFixture.Field(game, Load("JZ071"));
            var target = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, target?.RequestKind);
            gateway.AnswerAt(0, source.UID);
            Top(game);
            var prediction = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.Prediction, prediction?.RequestKind);
            gateway.AnswerManyAt(0, prediction.OptionUids.AsEnumerable().Reverse().ToArray());
            Assert.AreEqual(1, source.SealedCards.Count);
            JzWmFixture.Field(game, JzWmFixture.Probe("enemy-shikigami", "式神"), 2);
            Assert.AreEqual(0, gateway.PendingCount);
            var friendly = JzWmFixture.Field(game, JzWmFixture.Probe("friendly-shikigami", "式神"));
            Assert.AreEqual(1, game.EffectEngine.GetCostModification(1, friendly, friendly.PlayerTemplate.CardName));
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, gateway.PendingRequestAt(0)?.RequestKind);
            gateway.AnswerAt(0, source.UID);
            Top(game);
            var secondPrediction = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.Prediction, secondPrediction?.RequestKind);
            gateway.AnswerManyAt(0, secondPrediction.OptionUids.AsEnumerable().Reverse().ToArray());
            Assert.AreEqual(2, source.SealedCards.Count);
        }

        [Scenario("SCN-JZ046-INSPECT-SEAT-AND-SETTLEMENT")]
        public void TestJZ046_原发动席位先检视再放标志()
        {
            foreach (var (printedCrook, targetChanges) in new[] { (true, false), (true, true), (false, false) })
            {
                var game = BtFixture.Game();
                BtFixture.Action(game);
                var hidden = JzWmFixture.Field(game, JzWmFixture.Probe("hidden-card", printedCrook ? "罪犯" : "人类"), 2);
                hidden.SetCovert(true);
                if (!printedCrook) hidden.Grant("SubCategory", "罪犯");
                var source = game.CardManager.CreateCardInstance(Load("JZ046"), 1);
                game.ZoneManager.AttachAndRegister(source, null, hidden.ZoneDetailId);
                var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendInspect = true });
                Assert.IsTrue(game.EffectEngine.ActivateAbility(source, source.EffectiveEffects.First(), hidden));
                game.ZoneManager.ChangeController(source, 2);
                Top(game);
                var request = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.InspectCards, request?.RequestKind);
                Assert.AreEqual(1, request.PlayerId, "检视属于原发动者");
                Assert.IsTrue(request.OptionUids.SequenceEqual(new[] { hidden.UID }), "印刷非罪犯也照常检视");
                Assert.AreEqual(1, gateway.CountOf(ChoiceRequest.Kind.InspectCards), "只向原发动席下发检视");
                Assert.IsFalse(hidden.IsTapped, "等检视确认才横置");
                Assert.IsFalse(hidden.Counters.ContainsKey("锁定标志"));
                if (targetChanges) hidden.BumpVersion();
                gateway.AnswerAt(0, hidden.UID);
                Assert.AreEqual(printedCrook && !targetChanges, hidden.IsTapped);
                Assert.AreEqual(printedCrook && !targetChanges, hidden.Counters.ContainsKey("锁定标志"));
                Assert.IsFalse(game.EffectEngine.HasPendingSettlement);
            }
        }

        [Scenario("SCN-JZ056-CATEGORY-TRIGGER-SEAT")]
        public void TestJZ056_结附后夺控仍由原触发席位选择类别()
        {
            var game = BtFixture.Game();
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            var night = game.CardManager.CreateCardInstance(Load("JZ056"), 1);
            game.ZoneManager.AttachAndRegister(night, CouncilMarks.GetCouncil(game.ZoneManager, 1));
            BtFixture.AssertStacked(game, night);
            int before = night.VersionId;
            game.ZoneManager.ChangeController(night, 2);
            Assert.AreEqual(before, night.VersionId);
            Top(game);
            var request = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, request?.RequestKind);
            Assert.AreEqual(1, request.PlayerId, "选择类别属于原触发座位");
            Assert.IsTrue(string.IsNullOrEmpty(night.ChosenSubCategory), "未确认时不写入");
            Assert.AreEqual(night.UID, game.StackManager.Resolving?.SourceCardUid);
            gateway.AnswerAt(0, "行尸");
            Assert.AreEqual("行尸", night.ChosenSubCategory, "夺控未换身份，仍可写入原触发座位的选择");
            Assert.IsFalse(game.EffectEngine.HasPendingSettlement);
        }

        [Scenario("SCN-JZ056-CHOSEN-CATEGORY-AURAS")]
        public void TestJZ056_真实结附记住类别并动态增撤墓地光环()
        {
            var game = BtFixture.Game();
            var local = JzWmFixture.Field(game, JzWmFixture.Probe("zombie", "行尸"));
            var enemy = JzWmFixture.Field(game, JzWmFixture.Probe("enemy-zombie", "行尸"), 2);
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            var night = game.CardManager.CreateCardInstance(Load("JZ056"), 1);
            var council = game.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0];
            game.ZoneManager.AttachAndRegister(night, council);
            BtFixture.AssertStacked(game, night);
            Top(game);
            var choose = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, choose?.RequestKind);
            gateway.AnswerAt(0, "行尸");
            Assert.AreEqual(21, local.CurrentDefense);
            Assert.AreEqual(20, enemy.CurrentDefense);
            for (int i = 0; i < 7; i++) BtFixture.Grave(game, JzWmFixture.Probe("grave-" + i));
            Assert.AreEqual(1, local.GetAttribute("创伤"));
            game.ZoneManager.MoveToHand(game.ZoneManager.GetZoneCards(CardZone.Graveyard, 1).Last(), 1);
            Assert.AreEqual(0, local.GetAttribute("创伤"));
            Assert.AreEqual(21, local.CurrentDefense);
            game.ZoneManager.MoveToGraveyard(night, 1);
            Assert.AreEqual(20, local.CurrentDefense);
            Assert.AreEqual(0, local.GetAttribute("创伤"));
        }

        [Scenario("SCN-JZ068-ENEMY-CHOOSES-TRAUMA")]
        public void TestJZ068_检视或消灭者选择自己的本地区角色()
        {
            foreach (bool destroy in new[] { false, true })
            {
                var game = BtFixture.Game();
                var source = game.CardManager.CreateCardInstance(Load("JZ068"), 1);
                source.SetCovert(true);
                string area = JzWmFixture.Area(game);
                game.ZoneManager.MoveToArea(source, area, 1);
                var local = JzWmFixture.Field(game, JzWmFixture.Probe("enemy-local"), 2);
                JzWmFixture.Field(game, JzWmFixture.Probe("enemy-remote"), 2, 1);
                JzWmFixture.Field(game, JzWmFixture.Probe("ally-local"), 1);
                var hidden = JzWmFixture.Field(game, JzWmFixture.Probe("enemy-covert"), 2);
                hidden.SetCovert(true);
                var attachment = JzWmFixture.Probe("enemy-attachment");
                attachment.CategoryFlag = CardCategory.Attachment;
                game.ZoneManager.AttachAndRegister(game.CardManager.CreateCardInstance(attachment, 2), null, area);
                var shrineChild = game.CardManager.CreateCardInstance(Load("JZ072"), 2);
                game.ZoneManager.AttachAndRegister(shrineChild, null, area);
                game.AreaManager.AddPowerMark(area, 2, 2);
                var roadGod = game.CardManager.CreateCardInstance(Load("JZ073"), 2);
                game.ZoneManager.AttachAndRegister(roadGod, null, area);
                Assert.AreEqual(CardZone.AttachedZone, shrineChild.CurrentZone);
                Assert.AreEqual(CardZone.AttachedZone, roadGod.CurrentZone);
                var gateway = TestGateway.InstallAny(game, new PendingGateway());
                if (destroy) game.CardManager.DestroyInstance(source, 2);
                else
                {
                    var inspection = BtFixture.Hand(game, "JC062_diaochadangan", 2);
                    game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionSecond;
                    game.TurnManager.PriorityPlayerId = 2;
                    Assert.IsTrue(game.TurnManager.PlayCard(2, inspection.UID,
                        multiChoices: new[] { TargetChoice.Card(source.UID), TargetChoice.Empty }));
                    Top(game);
                }
                BtFixture.AssertStacked(game, source);
                Top(game);
                var choose = gateway.PendingRequestAt(0);
                Assert.AreEqual(2, choose?.PlayerId);
                // 【2026-11-27·用户实测】提示曾写成"移回手中"——处置执行是对的（下方 Trauma==1 已锁），
                // 错的是 `DisposeName` 缺 `创伤:N` 分支。这里直接锁**玩家看到的那句话**。
                Assert.IsTrue(choose.Prompt.Contains("分配1点创伤", System.StringComparison.Ordinal),
                    $"★提示必须说「分配1点创伤」，实得：{choose.Prompt}");
                Assert.IsFalse(choose.Prompt.Contains("移回手中", System.StringComparison.Ordinal),
                    $"★不得再出现「移回手中」，实得：{choose.Prompt}");
                Assert.IsTrue(choose.OptionUids.SequenceEqual(new[] { local.UID, shrineChild.UID, roadGod.UID }));
                Assert.AreEqual(source.UID, game.StackManager.Resolving?.SourceCardUid);
                gateway.AnswerAt(0, destroy ? roadGod.UID : shrineChild.UID);
                if (destroy) Assert.AreEqual(1, roadGod.Trauma);
                else Assert.AreEqual(CardZone.Graveyard, shrineChild.CurrentZone);
                Assert.AreEqual(0, local.Trauma);
                Assert.IsFalse(game.EffectEngine.HasPendingSettlement);
                Assert.AreEqual(0, game.TurnManager.DecisionHoldDepth);
            }
        }

        [Scenario("SCN-JZ070-TATTOO-SEARCH")]
        public void TestJZ070_从墓地找纹身结附给自己且动态增加图标防御()
        {
            var game = BtFixture.Game();
            var francisco = JzWmFixture.Field(game, Load("JZ070"));
            var tattoo = BtFixture.Grave(game, Load("JZ021"));
            int defense = francisco.CurrentDefense;
            int eye = francisco.GetAttribute("调查");
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            var effect = BtFixture.Effect(francisco, "JZ070_2_SearchTattoo");
            var deckOrder = game.TurnManager.GetDeckOf(1).Select(c => c.UID).ToArray();
            Assert.IsTrue(game.EffectEngine.ActivateAbility(francisco, effect, francisco));
            Top(game);
            Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, gateway.PendingRequestAt(0)?.RequestKind);
            gateway.AnswerAt(0, "墓地");
            Assert.AreEqual(ChoiceRequest.Kind.SelectDeckCard, gateway.PendingRequestAt(0)?.RequestKind);
            gateway.AnswerAt(0, tattoo.UID);
            Assert.IsTrue(deckOrder.SequenceEqual(game.TurnManager.GetDeckOf(1).Select(c => c.UID)));
            Assert.AreEqual(francisco, tattoo.AttachedTo);
            Assert.AreEqual(defense + 1, francisco.CurrentDefense);
            Assert.AreEqual(eye + 1, francisco.GetAttribute("调查"));
        }

        [Scenario("SCN-JZ070-TATTOO-SEARCH-DECK")]
        public void TestJZ070_从牌库找纹身并结附且洗牌()
        {
            var game = BtFixture.Game();
            var francisco = JzWmFixture.Field(game, Load("JZ070"));
            var tattoo = game.CardManager.CreateCardInstance(Load("JZ021"), 1);
            game.ZoneManager.MoveToDeckTop(tattoo, 1);
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            var effect = BtFixture.Effect(francisco, "JZ070_2_SearchTattoo");
            Assert.IsTrue(game.EffectEngine.ActivateAbility(francisco, effect, francisco));
            Top(game);
            Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, gateway.PendingRequestAt(0)?.RequestKind,
                "第一步＝选择检索区域（牌库或墓地）");
            Assert.IsTrue(gateway.PendingRequestAt(0).OptionUids.Contains("牌库"),
                "★牌库必须是可选区域（卡文'从你的牌库或墓地中寻找'）");
            gateway.AnswerAt(0, "牌库");
            var pick = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectDeckCard, pick?.RequestKind, "★选牌库后必须开出选牌窗");
            Assert.IsTrue(pick.OptionUids.Contains(tattoo.UID),
                "★牌库里的纹身附属必须是候选（筛选用'类别:附属;子类别:纹身'）");
            gateway.AnswerAt(0, tattoo.UID);
            Assert.AreEqual(francisco, tattoo.AttachedTo, "★必须结附到入栈时选定的目标人类角色");
            Assert.IsFalse(game.TurnManager.GetDeckOf(1).Contains(tattoo), "取出后不得留在牌库");
        }

        private sealed class DeckShuffleRecorder : Script.Game.IRandomSource
        {
            public List<int> ShuffledSeats { get; } = new();
            public int Next(int maxExclusive) => 0;
            public int Next(int minInclusive, int maxExclusive) => minInclusive;
            public void Shuffle<T>(IList<T> list) => ShuffledSeats.Add(list.OfType<CardInstance>().First().OwnerId);
        }

        [Scenario("SCN-JZ070-UNION-SEARCH-ACTIVATOR")]
        public void TestJZ070_夺控后两区仅向原发动座位提供候选及洗牌()
        {
            foreach (var (pickDeck, blocked) in new[] { (true, false), (false, false), (false, true) })
            {
                var game = BtFixture.Game();
                string area = JzWmFixture.Area(game);
                var source = JzWmFixture.Field(game, Load("JZ070"));
                var target = JzWmFixture.Field(game, JzWmFixture.Probe("jz070-human", "人类"));
                var ownDeck = game.CardManager.CreateCardInstance(Load("JZ021"), 1);
                var enemyDeck = game.CardManager.CreateCardInstance(Load("JZ021"), 2);
                var ownGrave = game.CardManager.CreateCardInstance(Load("JZ057"), 1);
                var enemyGrave = game.CardManager.CreateCardInstance(Load("JZ057"), 2);
                game.ZoneManager.MoveToDeckTop(ownDeck, 1);
                game.ZoneManager.MoveToDeckTop(enemyDeck, 2);
                game.ZoneManager.MoveToGraveyard(ownGrave, 1);
                game.ZoneManager.MoveToGraveyard(enemyGrave, 2);
                if (blocked)
                {
                    var prohibition = game.CardManager.CreateCardInstance(Load("JZ072"), 1);
                    game.ZoneManager.AttachAndRegister(prohibition, null, area);
                }
                var shuffle = new DeckShuffleRecorder();
                game.DeckManager.Initialize(game.CardManager, shuffle);
                var gateway = TestGateway.InstallAny(game, new PendingGateway());

                var activation = game.TurnManager.ActivateAbilityWithChoicesAsync(
                    1, source.UID, "JZ070_2_SearchTattoo", target.UID, -1);
                Assert.IsTrue(activation.IsCompletedSuccessfully && activation.Result,
                    "已指定合法目标，快速发动应当直接支付并入栈");
                BtFixture.AssertStacked(game, source);
                game.ZoneManager.ChangeController(source, 2);
                Top(game);

                var scope = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, scope?.RequestKind);
                Assert.AreEqual(1, scope.PlayerId, "私有检索选择仍属于发动者");
                Assert.IsTrue(scope.OptionUids.SequenceEqual(blocked ? new[] { "墓地" } : new[] { "牌库", "墓地" }));
                gateway.AnswerAt(0, pickDeck ? "牌库" : "墓地");
                var pick = gateway.PendingRequestAt(0);
                var chosen = pickDeck ? ownDeck : ownGrave;
                Assert.AreEqual(ChoiceRequest.Kind.SelectDeckCard, pick?.RequestKind);
                Assert.AreEqual(1, pick.PlayerId);
                Assert.IsTrue(pick.OptionUids.SequenceEqual(new[] { chosen.UID }));
                Assert.AreEqual(1, pick.OptionCardRefs.Count, "私有卡数据也只包含选定区域的合法候选");
                gateway.AnswerAt(0, chosen.UID);
                Assert.AreEqual(target, chosen.AttachedTo);
                Assert.AreEqual(CardZone.Deck, enemyDeck.CurrentZone);
                Assert.AreEqual(CardZone.Graveyard, enemyGrave.CurrentZone);
                Assert.IsTrue(shuffle.ShuffledSeats.SequenceEqual(pickDeck ? new[] { 1 } : System.Array.Empty<int>()));
                Assert.IsFalse(game.EffectEngine.HasPendingSettlement);
            }
        }

        [Scenario("SCN-JZ071-PREDICT-SEAL-TRIGGER-SEAT")]
        public void TestJZ071_自身及式神触发夺控后只重排并封印原座位新库顶()
        {
            foreach (bool other in new[] { false, true })
                CheckJz071PredictThenSeal(other, loseHost: false);
        }

        [Scenario("SCN-JZ071-PREDICT-SEAL-HOST-VERSION")]
        public void TestJZ071_预测挂起期间被指定的自身换版则不封印()
            => CheckJz071PredictThenSeal(other: false, loseHost: true);

        [Scenario("SCN-JZ071-PREDICT-SEAL-RESPONSE-TARGET-LOSS")]
        public void TestJZ071_响应期阴阳师回手再进场仍丢失原目标()
        {
            var game = BtFixture.Game();
            var target = JzWmFixture.Field(game, JzWmFixture.Probe("jz071-returning-onmyoji", "阴阳师"));
            var deck = game.TurnManager.GetDeckOf(1).ToArray();
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            var source = JzWmFixture.Field(game, Load("JZ071"));
            gateway.AnswerAt(0, target.UID);
            BtFixture.AssertStacked(game, source);
            int originalVersion = target.VersionId;
            game.ZoneManager.MoveToHand(target, 1);
            game.ZoneManager.MoveToArea(target, JzWmFixture.Area(game), 1);
            Assert.IsTrue(target.VersionId != originalVersion);
            Top(game);
            Assert.AreEqual(0, gateway.PendingCount);
            Assert.AreEqual(0, target.SealedCards.Count);
            Assert.IsTrue(deck.SequenceEqual(game.TurnManager.GetDeckOf(1)));
        }

        private static void CheckJz071PredictThenSeal(bool other, bool loseHost)
        {
            var game = BtFixture.Game();
            var host = JzWmFixture.Field(game, JzWmFixture.Probe("jz071-onmyoji", "阴阳师"));
            var ownTop = game.TurnManager.PeekDeckOf(1, 3).ToArray();
            var otherDeck = game.TurnManager.GetDeckOf(2).ToArray();
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            var source = JzWmFixture.Field(game, Load("JZ071"));
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, gateway.PendingRequestAt(0)?.RequestKind);
            if (other)
            {
                gateway.AnswerAt(0, host.UID);
                Top(game);
                var enterPrediction = gateway.PendingRequestAt(0);
                gateway.AnswerManyAt(0, enterPrediction.OptionUids.ToArray());
                host = JzWmFixture.Field(game, JzWmFixture.Probe("jz071-second-onmyoji", "阴阳师"));
                ownTop = game.TurnManager.PeekDeckOf(1, 3).ToArray();
                JzWmFixture.Field(game, JzWmFixture.Probe("jz071-shikigami", "式神"));
            }
            if (loseHost) host = source;
            gateway.AnswerAt(0, host.UID);
            BtFixture.AssertStacked(game, source);
            if (!loseHost) game.ZoneManager.ChangeController(source, 2);
            Top(game);

            var prediction = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.Prediction, prediction?.RequestKind);
            Assert.AreEqual(1, prediction.PlayerId);
            Assert.IsTrue(prediction.OptionUids.SequenceEqual(ownTop.Select(c => c.UID)));
            if (loseHost)
            {
                int oldVersion = host.VersionId;
                host.BumpVersion();
                Assert.IsTrue(host.VersionId != oldVersion, "预测期间发生真正换版，而非只改操控者");
            }
            gateway.AnswerManyAt(0, ownTop.Reverse().Select(c => c.UID).ToArray());

            Assert.IsTrue(otherDeck.SequenceEqual(game.TurnManager.GetDeckOf(2)), "另一方牌库没有重排或移牌");
            Assert.AreEqual(loseHost ? 0 : 1, host.SealedCards.Count);
            if (!loseHost) Assert.AreEqual(ownTop[2], host.SealedCards.Single(), "取预测完成后排到最上面的牌");
            Assert.AreEqual(ownTop[loseHost ? 2 : 1], game.TurnManager.PeekDeckOf(1, 1).Single());
            Assert.IsFalse(game.EffectEngine.HasPendingSettlement);
        }

        /// <summary>
        /// 【2026-11-27 用户实测】"JZ072/JZ073 同时作为角色/附属存在，可以被潜伏、可以被派遣暗藏"。
        ///
        /// 这两张卡的 `CategoryFlag = 5`（角色|附属）是**原脚本声明的类别**（`JZ卡包脚本反向翻译.md`
        /// 明写"角色、附属 / 式神"），所以"能当目标/被两类效果影响"是双类别的必然结果。
        /// 但「**公开**」这条关键词必须与类别无关地生效——手牌期就该拦住"派遣暗藏"。
        /// 本用例锁这个不变量：若哪天【公开】对复合类别失效，暗藏资格会被误放开。
        /// </summary>
        [Scenario("SCN-JZ072-PUBLIC-BLOCKS-COVERT")]
        public void TestJZ072_公开关键词必须拦住暗藏派遣()
        {
            var game = BtFixture.Game();
            var c = BtFixture.Hand(game, "JZ072_daoheshenshetongzi");
            Assert.IsTrue(c.HasPublicKeyword, "手牌期【公开】必须生效");
            Assert.IsFalse(game.TurnManager.CanDeployCovert(c),
                "★有【公开】⇒ 不得具备暗藏派遣资格（与类别是否含角色无关）");
            Assert.IsTrue((c.PlayerTemplate.CategoryFlag & CardCategory.Attachment) != 0,
                "现状：类别含附属（原脚本声明）");
            Assert.IsTrue((c.PlayerTemplate.CategoryFlag & CardCategory.Character) != 0,
                "现状：类别同时含角色（原脚本声明）");
        }

        [Scenario("SCN-JZ072-STATIC-SEARCH-LOCK")]
        public void TestJZ072_地区神社授黑刀且离场撤销双方牌库搜索限制()
        {
            var game = BtFixture.Game();
            string area = JzWmFixture.Area(game);
            var source = game.CardManager.CreateCardInstance(Load("JZ072"), 1);
            game.ZoneManager.AttachAndRegister(source, null, area);
            int combat = source.GetAttribute("战斗");
            var shrineData = JzWmFixture.Probe("shrine", "神社");
            shrineData.CategoryFlag = CardCategory.Attachment;
            var shrine = game.CardManager.CreateCardInstance(shrineData, 2);
            game.ZoneManager.AttachAndRegister(shrine, null, area);
            Assert.AreEqual(combat + 1, source.GetAttribute("战斗"));
            var searcher = JzWmFixture.Field(game, JzWmFixture.Probe("searcher"), 2);
            int hand = game.TurnManager.GetHandOf(2).Count;
            JzWmGroupPrimitiveTests.Run(game, searcher, ActionVerb.Search, new[] { "", "手牌" });
            Assert.AreEqual(hand, game.TurnManager.GetHandOf(2).Count);
            game.ZoneManager.MoveToGraveyard(shrine, 2);
            Assert.AreEqual(combat, source.GetAttribute("战斗"));
            game.ZoneManager.MoveToGraveyard(source, 1);
            TestGateway.InstallAny(game, new AutoAnswerGateway());
            JzWmGroupPrimitiveTests.Run(game, searcher, ActionVerb.Search, new[] { "", "手牌" });
            Assert.AreEqual(hand + 1, game.TurnManager.GetHandOf(2).Count);
        }
    }
}
