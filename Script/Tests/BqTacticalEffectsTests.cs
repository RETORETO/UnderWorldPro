using System.Linq;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;

namespace Script.Tests
{
    public class BqTacticalEffectsTests : TestRunner
    {
        [Scenario("SCN-BQ007-UNCOVER-SEALS-OWN-ANCHORS")]
        public void TestBQ007_现身只封印本方墓地的全部精神锚点()
        {
            var game = BtFixture.Game();
            BtFixture.Action(game);
            var secelia = Field(game, "BQ", "BQ007_saixiliya", 1);
            JzWmFixture.Settle(game);
            Assert.AreEqual(1, Shields(secelia), "首次正面进场只放一枚护盾标志");
            secelia.SetCovert(true);
            var alliedAnchors = new[]
            {
                Hand(game, "BQ", "BQ009_jingshenmaodian", 1),
                Hand(game, "BQ", "BQ009_jingshenmaodian", 1),
            };
            foreach (var card in alliedAnchors) game.ZoneManager.MoveToGraveyard(card, 1);
            var enemyAnchor = Hand(game, "BQ", "BQ009_jingshenmaodian", 2);
            game.ZoneManager.MoveToGraveyard(enemyAnchor, 2);
            var retained = Hand(game, "BQ", "BQ009_jingshenmaodian", 1);
            var unrelated = Hand(game, "WM", "WM004_xiangweizhuanhuashi", 1);
            game.ZoneManager.MoveToGraveyard(unrelated, 1);

            Assert.IsTrue(game.CardManager.RevealCard(secelia));
            JzWmFixture.Settle(game);
            var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            Assert.IsTrue(alliedAnchors.All(card => card.CurrentZone == CardZone.SealedZone && card.SealedBy == council),
                "现身触发应当一次封印本方墓地的两张精神锚点");
            Assert.AreEqual(CardZone.Graveyard, enemyAnchor.CurrentZone);
            Assert.AreEqual(CardZone.Graveyard, unrelated.CurrentZone);
            Assert.AreEqual(CardZone.Hand, retained.CurrentZone);
            Assert.IsTrue(secelia.HasActiveKeyword("灵体"));
            Assert.AreEqual(1, Shields(secelia), "现身复用进场时机，刷新后重新放一枚护盾");
        }

        [Scenario("SCN-BQ085-PREPARE-TWO-GRAVE-CARDS-OR-SACRIFICE")]
        public void TestBQ085_准备阶段需要完整置底两张_失败不搬动任一候选()
        {
            foreach (string branch in new[] { "bottom", "decline", "short", "changed", "duplicate" })
            {
                var game = BtFixture.Game();
                BtFixture.Action(game);
                var king = Field(game, "BQ", "BQ085_sanhaohaidui", 1);
                var first = Grave(game, "JC", "JC125_wuzhiluren", 1);
                var second = branch == "short" ? null : Grave(game, "BQ", "BQ009_jingshenmaodian", 1);
                var enemy = Grave(game, "BQ", "BQ009_jingshenmaodian", 2);
                var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendTriggerOrder = true });

                game.TurnManager.EnterPhase(TurnManager.TurnPhase.StartPrepare);
                var order = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.SelectTriggerOrder, order?.RequestKind, branch);
                Assert.IsTrue(order.OptionForced[0]);
                Assert.AreEqual(king.UID, order.OptionUids[0]);
                gateway.AnswerOrderAt(0, 0);
                JzWmFixture.Settle(game);

                if (second != null)
                {
                    var pick = gateway.PendingRequestAt(0);
                    Assert.AreEqual(ChoiceRequest.Kind.SelectZoneCard, pick?.RequestKind);
                    Assert.AreEqual(2, pick.SelectCount);
                    Assert.IsFalse(pick.ForceChoice);
                    Assert.IsTrue(pick.OptionUids.ToHashSet().SetEquals(new[] { first.UID, second.UID }));
                    Assert.AreEqual(2, pick.OptionCardRefs.Count);
                    var bot = Script.Net.Godot.BotBrain.DecideChoice(pick, game.BuildSnapshotFor(1), 1);
                    Assert.IsTrue(bot.SelectedUids.ToHashSet().SetEquals(pick.OptionUids));
                    if (branch == "changed")
                    {
                        game.ZoneManager.MoveToHand(first, 1);
                        game.ZoneManager.MoveToGraveyard(first, 1);
                    }
                    if (branch == "decline") gateway.CancelAt(0);
                    else gateway.AnswerManyAt(0, second.UID, branch == "duplicate" ? second.UID : first.UID);
                }

                JzWmFixture.Settle(game);
                Assert.AreEqual(branch == "bottom" ? CardZone.AreaZone : CardZone.Graveyard, king.CurrentZone, branch);
                Assert.AreEqual(CardZone.Graveyard, enemy.CurrentZone);
                if (branch == "bottom")
                    Assert.IsTrue(game.TurnManager.GetDeckOf(1).TakeLast(2).SequenceEqual(new[] { second, first }));
                else
                {
                    Assert.AreEqual(CardZone.Graveyard, first.CurrentZone);
                    if (second != null) Assert.AreEqual(CardZone.Graveyard, second.CurrentZone);
                }
                Assert.AreEqual(0, gateway.PendingCount);
                Assert.IsFalse(game.TurnManager.IsAtomicLocked);
            }
        }

        [Scenario("SCN-BQ085-DEATH-RETURNS-OWN-GHOUL-TAPPED-ON-ENTRY")]
        public void TestBQ085_仅本方非食尸鬼死亡_锁定本方目标食尸鬼横置进场()
        {
            foreach (bool changesVersion in new[] { false, true })
            {
                var game = BtFixture.Game();
                BtFixture.Action(game);
                var king = Field(game, "BQ", "BQ085_sanhaohaidui", 1);
                var valid = Grave(game, "BQ", "BQ079_wanghaoshishigui", 1);
                Grave(game, "BQ", "BQ009_jingshenmaodian", 1);
                Grave(game, "BQ", "BQ079_wanghaoshishigui", 2);
                var enemy = Field(game, "JC", "JC125_wuzhiluren", 2);
                var alliedGhoul = Field(game, "BQ", "BQ079_wanghaoshishigui", 1);
                var allied = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC125_wuzhiluren"), 1, 1);
                var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendTriggerOrder = true });

                game.CardManager.DestroyInstance(enemy, 1);
                Assert.AreEqual(0, gateway.PendingCount, "敌方角色死亡不触发");
                game.CardManager.DestroyInstance(alliedGhoul, 2);
                Assert.AreEqual(0, gateway.PendingCount, "本方食尸鬼死亡不触发");
                game.ZoneManager.MoveToHand(alliedGhoul, 1);
                game.CardManager.DestroyInstance(allied, 2);
                var order = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.SelectTriggerOrder, order?.RequestKind);
                Assert.AreEqual(king.UID, order.OptionUids.Single());
                Assert.IsFalse(order.OptionForced[0]);
                gateway.AnswerOrderAt(0, 0);
                var target = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.SelectZoneCard, target?.RequestKind);
                Assert.AreEqual(valid.UID, target.OptionUids.Single());
                gateway.AnswerAt(0, valid.UID);
                Assert.AreEqual(king.UID, game.StackManager.Top?.SourceCardUid);
                if (changesVersion)
                {
                    game.ZoneManager.MoveToHand(valid, 1);
                    game.ZoneManager.MoveToGraveyard(valid, 1);
                }

                JzWmFixture.Settle(game);
                if (changesVersion) Assert.AreEqual(CardZone.Graveyard, valid.CurrentZone);
                else
                {
                    Assert.AreEqual(CardZone.AreaZone, valid.CurrentZone);
                    Assert.AreEqual(king.ZoneDetailId, valid.ZoneDetailId, "本地区取三号骸堆所在地区");
                    Assert.IsTrue(valid.IsTapped);
                    Assert.IsFalse(valid.IsCovert);
                }
                Assert.AreEqual(0, gateway.PendingCount);
            }
        }

        [Scenario("SCN-BQ055-PUBLIC-AND-CORE-PAID-CHANNELS")]
        public void TestBQ055_公开且仅减少本方登记核心的打出和付费现身费用()
        {
            foreach (bool paidReveal in new[] { false, true })
            {
                var game = Bq055CoreGame();
                var davis = Hand(game, "BQ", "BQ055_yanjiuyuandaiweisi", 1);
                var core = game.ZoneManager.GetCoreCharacter(1);
                var copy = Hand(game, "BH", "BH022_xiuzhengzhetijia", 1);
                var enemy = Hand(game, "BH", "BH022_xiuzhengzhetijia", 2);
                Assert.IsTrue(game.ZoneManager.PlaceOpeningCoreCharacter(enemy, 2));
                Assert.IsTrue(game.TurnManager.CanDeployCovert(copy));
                Assert.IsFalse(game.TurnManager.CanDeployCovert(davis), "公开禁止秘密派遣");
                game.ZoneManager.MoveToArea(davis, JzWmFixture.Area(game), 1);
                Assert.AreEqual(0, game.EffectEngine.GetCostModification(1, copy, copy.EffectiveCardName));
                Assert.AreEqual(0, game.EffectEngine.GetCostModification(2, enemy, enemy.EffectiveCardName));

                if (paidReveal)
                {
                    core.SetCovert(true);
                    game.ZoneManager.MoveToArea(core, JzWmFixture.Area(game), 1);
                }

                var ownView = SnapshotSerializer.Deserialize(SnapshotSerializer.Serialize(game.BuildSnapshotFor(1)));
                Assert.AreEqual(1, ownView.CostMods.Count(mod => mod.AffectedCardUid == core.UID && mod.Amount == 1));
                Assert.IsFalse(game.BuildSnapshotFor(2).CostMods.Any(mod => mod.AffectedCardUid == core.UID),
                    "精确实例费用只下发给有权看本牌的一方");
                JzWmFixture.Asset(game, 1, core.PlayerTemplate.ColorLoyaltyRequirements[0].Color);
                game.PlayerManager.GrantTemporaryMana(1, 2);
                int available = game.PlayerManager.GetAvailableMana(1);
                Assert.IsTrue(paidReveal ? game.TurnManager.RevealCovert(1, core.UID)
                    : game.TurnManager.PlayCard(1, core.UID, targetUid: JzWmFixture.Area(game)),
                    game.TurnManager.LastPlayDenyReason);
                Assert.AreEqual(available - (core.PlayerTemplate.Cost - 1), game.PlayerManager.GetAvailableMana(1));
                JzWmFixture.Settle(game);
                Assert.AreEqual(CardZone.AreaZone, core.CurrentZone);
                game.ZoneManager.MoveToHand(davis, 1);
                Assert.AreEqual(0, game.EffectEngine.GetCostModification(1, core, core.EffectiveCardName));
            }
        }

        [Scenario("SCN-BQ055-SECRET-DUEL-PLUS-THREE-ONLY-WITH-CORE-IN-PLAY")]
        public void TestBQ055_本方核心正面在场时对抗加三_暗藏和核心区不加()
        {
            foreach (string branch in new[] { "win", "exact-tie", "covert", "core-zone", "no-davis" })
            {
                var game = Bq055CoreGame();
                if (branch != "no-davis") Field(game, "BQ", "BQ055_yanjiuyuandaiweisi", 1);
                var core = game.ZoneManager.GetCoreCharacter(1);
                if (branch != "core-zone")
                {
                    core.SetCovert(branch == "covert");
                    game.ZoneManager.MoveToArea(core, JzWmFixture.Area(game, 1), 1);
                }
                var own = Hand(game, "BQ", "BQ055_yanjiuyuandaiweisi", 1);
                var enemy = branch == "exact-tie" ? Hand(game, "WM", "WM004_xiangweizhuanhuashi", 2)
                    : Hand(game, "BH", "BH022_xiuzhengzhetijia", 2);
                var gateway = TestGateway.InstallAny(game, new PendingGateway());
                RunDuel(game, gateway, own, enemy);
                Assert.AreEqual(branch == "win", game.EffectEngine.HasWonSecretDuelThisTurn(1), branch);
                Assert.AreEqual(branch is not ("win" or "exact-tie"), game.EffectEngine.HasWonSecretDuelThisTurn(2), branch);
                Assert.AreEqual(0, gateway.PendingCount);
            }
        }

        private static GameInitializer Bq055CoreGame()
        {
            var deck = BqCoreAreaTests.ShoggothDeck();
            deck.CoreCharacterPath = "res://Cards/Data/PlayerCards/BH/BH022_xiuzhengzhetijia.tres";
            var game = new GameInitializer { DebugSeed = 20261208, P1DeckOverride = deck };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(2);
            TestGateway.Install(game, new AutoAnswerGateway());
            BtFixture.Action(game);
            return game;
        }

        [Scenario("SCN-BQ007-R50-NORMAL-ORDER-ACCEPTS-SEAL")]
        public void TestBQ007_与展示牌血畜同窗排序_入栈响应后才封印本方展示牌()
        {
            var game = BtFixture.Game();
            BtFixture.Action(game);
            var secelia = Field(game, "BQ", "BQ007_saixiliya", 1);
            Field(game, "XG", "XG030_qiaozhipazuohuanxiangdashi", 1);
            var vampire = Field(game, "CQ", "CQ007_feibi", 1);
            JzWmFixture.Settle(game);
            var own = Hand(game, "BQ", "BQ027_xuechu", 1);
            var enemy = Hand(game, "WM", "WM004_xiangweizhuanhuashi", 2);
            var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendTriggerOrder = true });

            RunDuel(game, gateway, own, enemy);
            var order = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTriggerOrder, order?.RequestKind);
            Assert.AreEqual(1, order.PlayerId);
            Assert.IsTrue(order.OptionUids.ToHashSet().SetEquals(new[] { own.UID, secelia.UID }),
                "同一通常排序窗收齐血畜与塞西莉亚两条效果");
            Assert.AreEqual(CardZone.Hand, own.CurrentZone, "本方展示牌在排序期间尚未回底或封印");
            Assert.AreEqual(enemy, game.TurnManager.GetDeckOf(2).Last());
            gateway.AnswerOrderAt(0, order.OptionUids.IndexOf(own.UID), order.OptionUids.IndexOf(secelia.UID));
            var target = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, target?.RequestKind);
            gateway.AnswerAt(0, vampire.UID);
            Assert.AreEqual(secelia.UID, game.StackManager.Top?.SourceCardUid, "服从玩家选定的实际入栈顺序");
            Assert.AreEqual(CardZone.Hand, own.CurrentZone, "响应窗口中仍保留原展示牌");
            JzWmFixture.Settle(game);
            Assert.AreEqual(CouncilMarks.GetCouncil(game.ZoneManager, 1), own.SealedBy);
            Assert.AreEqual(enemy, game.TurnManager.GetDeckOf(2).Last());
            Assert.IsFalse(game.TurnManager.GetDeckOf(1).Contains(own));
            Assert.AreEqual(0, gateway.PendingCount, "本方展示牌从未进入牌库，幻象大师不收集牌库封印触发");
            Assert.IsFalse(game.TurnManager.IsAtomicLocked);
        }

        [Scenario("SCN-BQ007-R50-DECLINE-AND-VERSIONED-RETURN")]
        public void TestBQ007_拒绝触发照常回底_展示牌离手再回来也不会被追走()
        {
            foreach (var (hasKeeper, movesShown) in new[] { (false, false), (true, false), (true, true) })
            {
                var game = BtFixture.Game();
                BtFixture.Action(game);
                CardInstance secelia = hasKeeper ? Field(game, "BQ", "BQ007_saixiliya", 1) : null;
                var illusionist = Field(game, "XG", "XG030_qiaozhipazuohuanxiangdashi", 1);
                var shifter = movesShown ? Field(game, "WM", "WM004_xiangweizhuanhuashi", 1) : null;
                JzWmFixture.Settle(game);
                var own = Hand(game, "JC", "JC125_wuzhiluren", 1);
                var enemy = Hand(game, "JC", "JC125_wuzhiluren", 2);
                var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendTriggerOrder = true });
                RunDuel(game, gateway, own, enemy);

                if (hasKeeper)
                {
                    Assert.AreEqual(CardZone.Hand, own.CurrentZone);
                    var order = gateway.PendingRequestAt(0);
                    Assert.IsTrue(order.OptionUids.SequenceEqual(new[] { secelia.UID }));
                    if (movesShown)
                    {
                        gateway.AnswerOrderAt(0, 0);
                        int version = own.VersionId;
                        Assert.AreEqual(1, game.TurnManager.PriorityPlayerId);
                        var response = game.TurnManager.ActivateAbilityWithChoicesAsync(1, shifter.UID,
                            "WM004_3_QuickDiscardReturnSelf", null, -1);
                        var discard = gateway.PendingRequestAt(0);
                        Assert.IsTrue(discard?.OptionUids.Contains(own.UID) == true, "真实响应可以用尚在手中的展示牌支付弃牌代价");
                        gateway.AnswerAt(0, own.UID);
                        Assert.IsTrue(response.GetAwaiter().GetResult());
                        Assert.AreEqual(CardZone.Graveyard, own.CurrentZone);
                        game.ZoneManager.MoveToHand(own, 1);
                        Assert.IsTrue(own.VersionId != version, "原展示牌经过区域移动已换身份");
                        JzWmFixture.Settle(game);
                        Assert.AreEqual(CardZone.Hand, own.CurrentZone, "封印和规则回底均不能追踪新版本");
                        Assert.AreEqual(0, gateway.PendingCount);
                    }
                    else gateway.CancelAt(0);
                }

                if (!movesShown)
                {
                    Assert.AreEqual(own, game.TurnManager.GetDeckOf(1).Last());
                    var order = gateway.PendingRequestAt(0);
                    Assert.AreEqual(ChoiceRequest.Kind.SelectTriggerOrder, order?.RequestKind);
                    Assert.IsTrue(order.OptionUids.SequenceEqual(new[] { illusionist.UID }),
                        "仅真正回底后才收集幻象大师首次对抗结束触发");
                    gateway.AnswerOrderAt(0, 0);
                    Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, gateway.PendingRequestAt(0)?.RequestKind);
                    gateway.AnswerAt(0, illusionist.UID);
                    JzWmFixture.Settle(game);
                    Assert.AreEqual(illusionist, own.SealedBy);
                }
                Assert.AreEqual(enemy, game.TurnManager.GetDeckOf(2).Last());
                Assert.IsFalse(game.TurnManager.IsAtomicLocked);
                Assert.AreEqual(0, gateway.PendingCount);
            }
        }

        private static void RunDuel(GameInitializer game, PendingGateway gateway, CardInstance own, CardInstance enemy)
        {
            var duel = game.EffectEngine.PmStartSecretDuelAsync(1);
            foreach (var shown in new[] { own, enemy })
            {
                Assert.AreEqual(ChoiceRequest.Kind.SelectHandCard, gateway.PendingRequestAt(0)?.RequestKind);
                gateway.AnswerAt(0, shown.UID);
            }
            var reward = gateway.PendingRequestAt(0);
            if (reward?.RequestKind == ChoiceRequest.Kind.ForceChoice) gateway.AnswerAt(0, reward.OptionUids[0]);
            duel.GetAwaiter().GetResult();
        }

        [Scenario("SCN-BQ069-TERMINATES-SPELL-AND-ABILITY")]
        public void TestBQ069_快速发动锁定敌方事务或能力_取消零代价()
        {
            foreach (bool ability in new[] { false, true })
            {
                var game = BtFixture.Game();
                BtFixture.Action(game);
                var hound = Field(game, "BQ", "BQ069_zhongxinliequan", 2);
                var ally = Field(game, "WM", "WM004_xiangweizhuanhuashi", 2);
                var caster = Field(game, "JC", "JC003_weimuhuwei", 1);
                if (ability)
                {
                    game.PlayerManager.GrantTemporaryMana(1, 2);
                    Assert.IsTrue(game.PlayerActionService.ActivateAbility(caster, caster.PlayerTemplate.EffectDataList[0], ally));
                }
                else
                {
                    var fire = Hand(game, "WM", "WM007_tianguozhihuo", 1);
                    ally.SetTapped(true);
                    Fund(game, fire);
                    Assert.IsTrue(game.PlayerActionService.PlayCard(1, fire.UID, targetCardUid: ally.UID));
                }
                var original = game.StackManager.Top;
                game.TurnManager.Pass(1);
                Assert.AreEqual(2, game.TurnManager.PriorityPlayerId);
                game.PlayerManager.GrantTemporaryMana(2, 2);
                int mana = game.PlayerManager.GetAvailableMana(2);
                var gateway = TestGateway.InstallAny(game, new PendingGateway());
                var effect = hound.PlayerTemplate.EffectDataList.FirstOrDefault(e => e.Timing == EffectTiming.CharacterActivated);
                Assert.IsNotNull(effect, "忠心猎犬应提供真实快速行动能力");

                var cancel = game.TurnManager.ActivateAbilityWithChoicesAsync(2, hound.UID, effect.EffectId, null, -1);
                var selection = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, selection?.RequestKind);
                Assert.AreEqual(2, selection.PlayerId);
                Assert.AreEqual(1, selection.OptionUids.Count);
                gateway.CancelAt(0);
                Assert.IsFalse(cancel.GetAwaiter().GetResult());
                Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(2));
                Assert.AreEqual(CardZone.AreaZone, hound.CurrentZone);
                Assert.IsFalse(hound.IsTapped);
                Assert.AreEqual(original, game.StackManager.Top);

                var commit = game.TurnManager.ActivateAbilityWithChoicesAsync(2, hound.UID, effect.EffectId, null, -1);
                gateway.AnswerOnlyCandidate();
                Assert.IsTrue(commit.GetAwaiter().GetResult());
                Assert.AreEqual(mana - 1, game.PlayerManager.GetAvailableMana(2));
                Assert.AreEqual(CardZone.Graveyard, hound.CurrentZone, "牺牲是真正的宣告代价");
                Assert.IsTrue(game.StackManager.Entries.Contains(original), "忠心猎犬尚可被响应");
                JzWmFixture.Settle(game);
                Assert.IsFalse(game.StackManager.Entries.Contains(original));
                Assert.AreEqual(CardZone.AreaZone, ally.CurrentZone);
                if (ability)
                {
                    Assert.IsFalse(ally.IsTapped, "敌方发动的横置能力没有结算");
                    Assert.IsTrue(caster.IsTapped, "已经花掉的敌方横置代价未撤回");
                    Assert.AreEqual(CardZone.AreaZone, caster.CurrentZone);
                }
                else
                {
                    Assert.AreEqual(CardZone.Graveyard, original.SourceCard.CurrentZone);
                    Assert.AreEqual(0, ally.Damage, "敌方事务没有结算伤害");
                }
            }
        }

        [Scenario("SCN-BQ069-EXACT-STACK-ENTRY-AND-UNRELATED-FILTER")]
        public void TestBQ069_堆叠候选排除无关条目_牺牲后仍可锁定当初以自身为目标的能力()
        {
            foreach (bool chooseFirst in new[] { true, false })
            {
                var game = BtFixture.Game();
                BtFixture.Action(game);
                var hound = Field(game, "BQ", "BQ069_zhongxinliequan", 2);
                var ally = Field(game, "WM", "WM004_xiangweizhuanhuashi", 2);
                var outsider = Field(game, "JC", "JC125_wuzhiluren", 1);
                var caster = Field(game, "JC", "JC003_weimuhuwei", 1);
                var secondCaster = Field(game, "JC", "JC003_weimuhuwei", 1);
                game.PlayerManager.GrantTemporaryMana(1, 5);
                game.PlayerManager.GrantTemporaryMana(2, 2);
                var spell = Hand(game, "WM", "WM007_tianguozhihuo", 1);
                Fund(game, spell);
                ally.SetTapped(true);
                Assert.IsTrue(game.PlayerActionService.PlayCard(1, spell.UID, targetCardUid: ally.UID));
                var lower = game.StackManager.Top;
                Assert.IsTrue(game.PlayerActionService.ActivateAbility(caster, caster.PlayerTemplate.EffectDataList[0], outsider));
                var irrelevant = game.StackManager.Top;
                Assert.IsTrue(game.PlayerActionService.ActivateAbility(secondCaster, secondCaster.PlayerTemplate.EffectDataList[0], hound));
                var upper = game.StackManager.Top;
                game.TurnManager.Pass(1);
                var gateway = TestGateway.InstallAny(game, new PendingGateway());
                var effect = hound.PlayerTemplate.EffectDataList.First(e => e.Timing == EffectTiming.CharacterActivated);
                var activate = game.TurnManager.ActivateAbilityWithChoicesAsync(2, hound.UID, effect.EffectId, null, -1);
                var choice = gateway.PendingRequestAt(0);
                Assert.AreEqual(2, choice.OptionUids.Count, "仅列以本方角色为目标的两条，排除无关能力");
                gateway.AnswerAt(0, choice.OptionUids[chooseFirst ? 0 : 1]);
                Assert.IsTrue(activate.GetAwaiter().GetResult());
                Assert.AreEqual(CardZone.Graveyard, hound.CurrentZone);
                JzWmFixture.Invoke(game, "ResolveStackTop");
                Assert.AreEqual(!chooseFirst, game.StackManager.Entries.Contains(upper));
                Assert.AreEqual(chooseFirst, game.StackManager.Entries.Contains(lower));
                Assert.IsTrue(game.StackManager.Entries.Contains(irrelevant));
            }
        }

        [Scenario("SCN-BQ069-NO-EQUIPMENT-AND-GUARD")]
        public void TestBQ069_装备拒绝和护卫值进场生效()
        {
            var game = BtFixture.Game();
            BtFixture.Action(game);
            var hound = Field(game, "BQ", "BQ069_zhongxinliequan", 2);
            var ordinary = Field(game, "WM", "WM004_xiangweizhuanhuashi", 2);
            var equipment = Hand(game, "CQ", "CQ015_yuantuabishuangjian", 1);
            Fund(game, equipment);
            Assert.AreEqual(1, hound.GetAttribute("护卫"));
            Assert.IsTrue(game.CardManager.IsLegalPlayTarget(equipment, ordinary));
            Assert.IsFalse(game.PlayerActionService.PlayCard(1, equipment.UID, targetCardUid: hound.UID));
            Assert.AreEqual(CardZone.Hand, equipment.CurrentZone);
        }

        [Scenario("SCN-BQ028-INSPECT-AND-OPTIONAL-ATTACHMENT-DISCARD")]
        public void TestBQ028_私下检视后只可选择一张附属弃置()
        {
            foreach (bool discard in new[] { true, false })
            {
                var game = BtFixture.Game();
                BtFixture.Action(game);
                var spy = Field(game, "BQ", "BQ028_shuigoushuqunmitan", 1);
                spy.SetCovert(true);
                var playerHand = new[]
                {
                    Hand(game, "BQ", "BQ110_M16buqiang", 2),
                    Hand(game, "BQ", "BQ022_hejinzhihu", 2),
                    Hand(game, "WM", "WM004_xiangweizhuanhuashi", 2),
                };
                var gateway = TestGateway.InstallAny(game, new PendingGateway
                {
                    SuspendPlayer = true,
                    SuspendInspect = true,
                });

                Assert.IsTrue(game.CardManager.RevealCard(spy));
                JzWmFixture.Settle(game);
                var playerTarget = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.SelectPlayer, playerTarget?.RequestKind,
                    "现身触发必须在入栈前选择目标玩家");
                Assert.AreEqual(1, playerTarget.PlayerId);
                Assert.IsTrue(playerTarget.OptionPlayerIds.Contains(1) && playerTarget.OptionPlayerIds.Contains(2));
                gateway.AnswerPlayerAt(0, 2);
                JzWmFixture.Settle(game);

                var inspect = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.InspectCards, inspect?.RequestKind, "先完整检视，再选择弃牌");
                Assert.AreEqual(1, inspect.PlayerId, "只把手牌展示给现身触发的操控者");
                Assert.IsTrue(playerHand.All(c => inspect.OptionCardRefs.Any(r => r.Uid == c.UID)));
                Assert.AreEqual(0, gateway.CountOf(ChoiceRequest.Kind.SelectHandCard));
                Assert.IsTrue(playerHand.All(c => c.CurrentZone == CardZone.Hand));
                gateway.AnswerManyAt(0);
                JzWmFixture.Settle(game);

                var pick = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.SelectHandCard, pick?.RequestKind);
                Assert.AreEqual(1, pick.PlayerId);
                Assert.IsFalse(pick.ForceChoice, "可以直接放弃弃牌");
                Assert.IsTrue(pick.OptionUids.ToHashSet().SetEquals(playerHand.Take(2).Select(c => c.UID)));
                if (discard) gateway.AnswerAt(0, playerHand[1].UID);
                else gateway.CancelAt(0);
                JzWmFixture.Settle(game);

                Assert.AreEqual(discard ? CardZone.Graveyard : CardZone.Hand, playerHand[1].CurrentZone);
                Assert.AreEqual(CardZone.Hand, playerHand[0].CurrentZone);
                Assert.AreEqual(CardZone.Hand, playerHand[2].CurrentZone);
                Assert.IsFalse(game.BuildSnapshot().RevealLog.Any(e => playerHand.Any(c => c.UID == e.Card?.Uid)));
                Assert.AreEqual(0, gateway.PendingCount);
            }
        }

        [Scenario("SCN-BQ028-NO-EQUIPMENT-ATTACHMENT")]
        public void TestBQ028_实际装备不能结附_非装备附属仍可结附()
        {
            var game = BtFixture.Game();
            BtFixture.Action(game);
            var spy = Field(game, "BQ", "BQ028_shuigoushuqunmitan", 2);
            var ordinary = Field(game, "WM", "WM004_xiangweizhuanhuashi", 2);
            var equipment = Hand(game, "CQ", "CQ015_yuantuabishuangjian", 1);
            Fund(game, equipment);
            Assert.IsTrue(game.CardManager.IsLegalPlayTarget(equipment, ordinary));
            int available = game.PlayerManager.GetAvailableMana(1);
            Assert.IsFalse(game.PlayerActionService.PlayCard(1, equipment.UID, targetCardUid: spy.UID));
            Assert.AreEqual(available, game.PlayerManager.GetAvailableMana(1));
            Assert.AreEqual(CardZone.Hand, equipment.CurrentZone);

            var status = Hand(game, "BQ", "BQ039_donghezhitong", 1);
            Fund(game, status);
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, status.UID, targetCardUid: spy.UID));
            JzWmFixture.Settle(game);
            Assert.AreEqual(spy, status.AttachedTo);
        }

        [Scenario("SCN-BQ106-ENTER-AND-FRIENDLY-PLAY-GRANT-SHIELD")]
        public void TestBQ106_真实进场与本方法术可为暗藏者放置护盾标志()
        {
            var game = BtFixture.Game();
            BtFixture.Action(game);
            var master = Hand(game, "BQ", "BQ106_ruolayaluowenkedashi", 1);
            Fund(game, master);
            Assert.IsFalse(game.PlayerActionService.EstablishAsset(1, master.UID), "非资产不能当作资产使用");
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, master.UID, targetUid: JzWmFixture.Area(game)));
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AreaZone, master.CurrentZone);
            Assert.IsTrue(master.Counters.TryGetValue(Script.Data.Effects.GameMarkers.Shield, out int ownShield));
            Assert.AreEqual(1, ownShield, "护盾 1 的强制进场放一枚标志");

            var ally = Field(game, "WM", "WM004_xiangweizhuanhuashi", 1);
            ally.SetCovert(true);
            var opponent = Field(game, "WM", "WM004_xiangweizhuanhuashi", 2);
            opponent.SetTapped(true);
            var spell = Hand(game, "WM", "WM007_tianguozhihuo", 1);
            Fund(game, spell);
            var gateway = TestGateway.InstallAny(game, new PendingGateway());

            Assert.IsTrue(game.PlayerActionService.PlayCard(1, spell.UID, targetCardUid: opponent.UID));
            JzWmFixture.Settle(game);
            var target = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, target?.RequestKind);
            Assert.IsTrue(target.OptionUids.Contains(ally.UID), "本方暗藏者可选");
            Assert.IsTrue(target.OptionUids.Contains(master.UID), "本卡自身也是本方角色目标");
            Assert.IsFalse(target.OptionUids.Contains(opponent.UID));
            gateway.AnswerAt(0, ally.UID);
            JzWmFixture.Settle(game);
            Assert.IsTrue(ally.Counters.TryGetValue(Script.Data.Effects.GameMarkers.Shield, out int givenShield));
            Assert.AreEqual(1, givenShield);
            Assert.IsTrue(ally.IsCovert, "放置标志保持暗藏面");
            Assert.AreEqual(0, gateway.PendingCount);
        }

        [Scenario("SCN-BQ106-FRIENDLY-SECRET-DUEL-WINNER")]
        public void TestBQ106_本方赢得真实隐秘对抗才给本方角色加盾()
        {
            foreach (bool friendlyWins in new[] { true, false })
            {
                var game = BtFixture.Game();
                BtFixture.Action(game);
                var master = Field(game, "BQ", "BQ106_ruolayaluowenkedashi", 1);
                var target = Field(game, "WM", "WM004_xiangweizhuanhuashi", 1);
                JzWmFixture.Settle(game);
                foreach (int seat in new[] { 1, 2 })
                {
                    foreach (var old in game.TurnManager.GetHandOf(seat)) game.ZoneManager.MoveToGraveyard(old, seat);
                    bool wins = (seat == 1) == friendlyWins;
                    Hand(game, "WM", wins ? "WM035_andongnibuluoke" : "WM004_xiangweizhuanhuashi", seat);
                }
                var gateway = TestGateway.InstallAny(game, new AutoAnswerGateway { PreferUid = target.UID });
                game.EffectEngine.PmStartSecretDuelAsync(1).GetAwaiter().GetResult();
                JzWmFixture.Settle(game);
                Assert.AreEqual(1, Shields(master));
                Assert.AreEqual(friendlyWins ? 1 : 0, Shields(target), "只在大师操控者获胜时获得护盾");
                Assert.AreEqual(friendlyWins ? 1 : 0, gateway.Requests.Count(q =>
                    q.RequestKind == ChoiceRequest.Kind.SelectTarget && q.SourceUid == master.UID),
                    "仅本方获胜触发大师的目标窗口");
            }
        }

        [Scenario("SCN-BQ106-SHIELD-CONSUMED-BY-PROTECTED-SPELL")]
        public void TestShield_不能被终止的敌方事务仍消耗真实入场护盾()
        {
            var game = BtFixture.Game();
            BtFixture.Action(game);
            var shielded = Field(game, "BQ", "BQ106_ruolayaluowenkedashi", 2);
            JzWmFixture.Settle(game);
            Assert.AreEqual(1, Shields(shielded));
            var spell = Hand(game, "XG", "XG003_aliadeniedemozhou", 1);
            Fund(game, spell);
            var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendTriggerOrder = true });

            Assert.IsTrue(game.PlayerActionService.PlayCard(1, spell.UID, targetCardUid: shielded.UID));
            var order = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTriggerOrder, order?.RequestKind,
                "敌方事务入栈后，即收集护盾强制触发");
            Assert.AreEqual(2, order.PlayerId);
            Assert.AreEqual(1, order.OptionUids.Count);
            Assert.AreEqual(1, Shields(shielded), "排序期间未结算护盾");
            gateway.AnswerOrderAt(0, 0);
            JzWmFixture.Invoke(game, "ResolveStackTop");

            Assert.AreEqual(0, Shields(shielded));
            Assert.AreEqual(CardZone.Stack, spell.CurrentZone, "终止保护使原条目继续等候结算");
            Assert.AreEqual(CardZone.AreaZone, shielded.CurrentZone);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Deck, shielded.CurrentZone, "事务随后把角色放到拥有者的牌库底");
            Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone);
        }

        [Scenario("SCN-R66-COVERT-SHIELD-MARKER-ONLY-AND-REDACTED")]
        public void TestR66_敌方能力指定暗藏者时只消耗实体护盾且堆叠不公开底牌()
        {
            foreach (string branch in new[] { "enemy-marker", "printed-only", "friendly-marker" })
            {
                var game = BtFixture.Game();
                var host = Field(game, "JC", "JC125_wuzhiluren", 1);
                var blade = Hand(game, "JC", "JC020_yinbidefeidao", 1);
                game.ZoneManager.AttachAndRegister(blade, host, host.ZoneDetailId);
                int seat = branch == "friendly-marker" ? 1 : 2;
                var facedown = Hand(game, "BQ", "BQ007_saixiliya", seat);
                facedown.SetCovert(true);
                game.ZoneManager.MoveToArea(facedown, host.ZoneDetailId, seat);
                JzWmFixture.Settle(game);
                Assert.AreEqual(0, Shields(facedown), "暗藏进场时印刷护盾没有产生标志");
                if (branch != "printed-only") game.CardManager.AddCounter(facedown, GameMarkers.Shield, 2);
                var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendTriggerOrder = true });
                var ability = blade.PlayerTemplate.EffectDataList.Single(e => e.EffectId == "JC020_1_TapCovert");

                Assert.IsTrue(game.PlayerActionService.ActivateAbility(blade, ability, facedown));
                var original = game.StackManager.Top;
                if (branch == "enemy-marker")
                {
                    var order = gateway.PendingRequestAt(0);
                    Assert.AreEqual(ChoiceRequest.Kind.SelectTriggerOrder, order?.RequestKind);
                    Assert.AreEqual(2, order.PlayerId);
                    Assert.IsTrue(order.OptionForced.Single());
                    Assert.AreEqual(2, Shields(facedown), "响应与结算前保留两枚标志");
                    gateway.AnswerOrderAt(0, 0);
                    var projected = SnapshotSerializer.Deserialize(SnapshotSerializer.Serialize(game.BuildSnapshotFor(1)))
                        .Stack.Single(entry => entry.SourceUid == facedown.UID);
                    Assert.IsTrue(string.IsNullOrEmpty(projected.SourceTemplateUid));
                    Assert.IsTrue(string.IsNullOrEmpty(projected.SourceArtPath));
                    Assert.IsFalse(projected.EffectText.Contains(facedown.EffectiveCardName));
                    Assert.IsTrue(projected.EffectCardText.Contains("护盾标志"));
                    Assert.IsTrue(game.StackManager.Entries.Contains(original));
                    JzWmFixture.Settle(game);
                    Assert.AreEqual(1, Shields(facedown));
                    Assert.IsFalse(facedown.IsTapped, "原敌方激活被准确终止");
                }
                else
                {
                    Assert.AreEqual(0, gateway.PendingCount);
                    JzWmFixture.Settle(game);
                    Assert.IsTrue(facedown.IsTapped, "原目标能力正常结算");
                    Assert.AreEqual(branch == "printed-only" ? 0 : 2, Shields(facedown));
                }
                Assert.IsTrue(facedown.IsCovert);
                Assert.AreEqual(0, gateway.PendingCount);
            }
        }

        [Scenario("SCN-R51-SHIELD-TWO-EXPLICIT-TARGETS")]
        public void TestShield_一个敌方条目的两个目标均独立扣盾()
        {
            var game = BtFixture.Game();
            BtFixture.Action(game);
            var a = Field(game, "BQ", "BQ106_ruolayaluowenkedashi", 2);
            var b = Field(game, "WM", "WM004_xiangweizhuanhuashi", 2);
            JzWmFixture.Settle(game);
            game.CardManager.AddCounter(b, GameMarkers.Shield, 1);
            Assert.AreEqual(1, Shields(a));
            Assert.AreEqual(1, Shields(b));
            game.CardManager.AddCounter(a, GameMarkers.Time, 1);
            var spell = Hand(game, "XQ", "XQ020_linghuntongdao", 1);
            Fund(game, spell);
            var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendTriggerOrder = true });

            Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID, multiChoices: new[]
            {
                TargetChoice.Card(a.UID), TargetChoice.Card(b.UID),
            }));
            var order = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTriggerOrder, order?.RequestKind);
            Assert.AreEqual(2, order.PlayerId);
            Assert.AreEqual(2, order.OptionUids.Count, "同一排序窗收齐两名目标的独立强制触发");
            gateway.AnswerOrderAt(0, 1, 0);
            JzWmFixture.Settle(game);

            Assert.AreEqual(0, Shields(a));
            Assert.AreEqual(0, Shields(b), "原条目终止后，剩余护盾仍照常消耗");
            Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone);
            Assert.IsTrue(a.Counters.ContainsKey(GameMarkers.Time), "被终止的事务没有移动标志");
            Assert.IsFalse(b.Counters.ContainsKey(GameMarkers.Time));
        }

        [Scenario("SCN-BQ059-SHIELD-KEYWORD-AND-ACTIVATION")]
        public void TestShield_护盾二终止敌方激活_己方目标与范围效果不耗盾()
        {
            var game = BtFixture.Game();
            BtFixture.Action(game);
            var shielded = Field(game, "BQ", "BQ059_yierjizhandoujiqun", 2);
            JzWmFixture.Settle(game);
            Assert.AreEqual(2, Shields(shielded));
            var caster = Field(game, "JC", "JC003_weimuhuwei", 1);
            var ally = Field(game, "JC", "JC003_weimuhuwei", 2);
            var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendTriggerOrder = true });
            game.PlayerManager.GrantTemporaryMana(1, 3);

            Assert.IsTrue(game.PlayerActionService.ActivateAbility(caster, caster.PlayerTemplate.EffectDataList[0], shielded));
            var order = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTriggerOrder, order?.RequestKind);
            Assert.AreEqual(2, order.PlayerId);
            gateway.AnswerOrderAt(0, 0);
            JzWmFixture.Settle(game);
            Assert.IsTrue(caster.IsTapped, "已经付过的横置代价不回退");
            Assert.IsFalse(shielded.IsTapped, "敌方激活被终止");
            Assert.AreEqual(1, Shields(shielded));
            Assert.AreEqual(CardZone.AreaZone, caster.CurrentZone, "能力终止不会把其来源卡移除");

            game.TurnManager.PriorityPlayerId = 2;
            game.PlayerManager.GrantTemporaryMana(2, 3);
            int orders = gateway.CountOf(ChoiceRequest.Kind.SelectTriggerOrder);
            Assert.IsTrue(game.PlayerActionService.ActivateAbility(ally, ally.PlayerTemplate.EffectDataList[0], shielded));
            JzWmFixture.Settle(game);
            Assert.IsTrue(shielded.IsTapped, "同一能力由本方发动正常生效");
            Assert.AreEqual(1, Shields(shielded));
            Assert.AreEqual(orders, gateway.CountOf(ChoiceRequest.Kind.SelectTriggerOrder));

            var gear = Hand(game, "BQ", "BQ022_hejinzhihu", 2);
            Fund(game, gear);
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionSecond;
            game.TurnManager.FirstPlayerId = 1;
            game.TurnManager.PriorityPlayerId = 2;
            Assert.IsTrue(game.PlayerActionService.PlayCard(2, gear.UID, targetCardUid: ally.UID));
            JzWmFixture.Settle(game);
            game.CardManager.AddCounter(gear, GameMarkers.Shield, 1);
            var sweep = Hand(game, "WM", "WM009_chenguichen", 1);
            Fund(game, sweep);
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            game.TurnManager.PriorityPlayerId = 1;
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, sweep.UID));
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Graveyard, gear.CurrentZone, "无目标的群体效果照常消灭带盾附属");
            Assert.AreEqual(orders, gateway.CountOf(ChoiceRequest.Kind.SelectTriggerOrder));
        }

        [Scenario("SCN-BQ059-PUBLIC-COMBAT-AND-LOCAL-WITHDRAWAL")]
        public void TestBQ059_公开禁止暗藏且有护卫四与杀伤四_撤回覆盖自身及本地友军()
        {
            var game = BtFixture.Game();
            var fleet = Hand(game, "BQ", "BQ059_yierjizhandoujiqun", 1);
            Assert.IsFalse(game.TurnManager.CanDeployCovert(fleet), "公开牌不能秘密派遣");
            string area = JzWmFixture.Area(game);
            var friendly = JzWmFixture.Field(game, JzWmFixture.Probe("BQ059_local_ally"));
            var remote = JzWmFixture.Field(game, JzWmFixture.Probe("BQ059_remote_ally"), 1, 1);
            var enemy = JzWmFixture.Field(game, JzWmFixture.Probe("BQ059_local_enemy"), 2);

            game.ZoneManager.MoveToArea(fleet, area, 1);
            Assert.AreEqual(4, fleet.GetAttribute("杀伤"));
            Assert.AreEqual(4, game.CombatManager.GuardNeeds(new() { fleet }).Single());
            Assert.IsTrue(fleet.HasKeyword("撤回"));
            Assert.IsTrue(friendly.HasKeyword("撤回"));
            Assert.IsFalse(remote.HasKeyword("撤回"));
            Assert.IsFalse(enemy.HasKeyword("撤回"));

            game.ZoneManager.MoveToArea(fleet, remote.ZoneDetailId, 1);
            Assert.IsFalse(friendly.HasKeyword("撤回"), "换区后旧地区立刻失去撤回");
            Assert.IsTrue(remote.HasKeyword("撤回"), "新地区友军立刻获得撤回");
        }

        public void TestFleetZeroCostTapWithoutRecruit()
        {
            var g = BtFixture.Game();
            var fleet = Field(g, "BQ", "BQ059_yierjizhandoujiqun", 1);
            JzWmFixture.Settle(g);
            BtFixture.Action(g);
            g.TurnManager.CurrentPhase = TurnManager.TurnPhase.CombatStrength;
            var gateway = TestGateway.InstallAny(g, new PendingGateway { SuspendNumberInput = true });
            int mana = g.PlayerManager.GetAvailableMana(1);
            var task = g.TurnManager.ActivateAbilityWithChoicesAsync(1, fleet.UID,
                "BQ059_4_RecruitByPrintedCost", null, -1);
            Assert.AreEqual(ChoiceRequest.Kind.NumberInput, gateway.PendingRequestAt(0)?.RequestKind);
            gateway.AnswerAmountAt(0, 0);
            Assert.IsTrue(task.GetAwaiter().GetResult());
            JzWmFixture.Settle(g);
            Assert.IsTrue(fleet.IsTapped);
            Assert.AreEqual(mana, g.PlayerManager.GetAvailableMana(1));
        }

        [Scenario("SCN-BQ059-PAID-X-PRINTED-COST-AND-LOCAL-ENTRY")]
        public void TestBQ059_取消不横置_按实际支付X只找印刷费用相同角色进入本地区()
        {
            var game = BtFixture.Game();
            var fleet = Field(game, "BQ", "BQ059_yierjizhandoujiqun", 1);
            JzWmFixture.Settle(game);
            BtFixture.Action(game);
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionSecond;
            var soldier = Hand(game, "CQ", "CQ016_qianxianshiguan", 1);
            var engineerTemplate = JzWmFixture.Probe("bq059-wrong-cost", "工程师");
            engineerTemplate.Cost = 3;
            var wrongCost = game.CardManager.CreateCardInstance(engineerTemplate, 1);
            var outsiderTemplate = JzWmFixture.Probe("bq059-wrong-subcategory", "吸血鬼");
            outsiderTemplate.Cost = 2;
            var wrongCategory = game.CardManager.CreateCardInstance(outsiderTemplate, 1);
            game.ZoneManager.MoveToDeckTop(soldier, 1);
            game.ZoneManager.MoveToDeckTop(wrongCost, 1);
            game.ZoneManager.MoveToDeckTop(wrongCategory, 1);
            var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendNumberInput = true });
            int mana = game.PlayerManager.GetAvailableMana(1);
            const string id = "BQ059_4_RecruitByPrintedCost";

            var cancelled = game.TurnManager.ActivateAbilityWithChoicesAsync(1, fleet.UID, id, null, -1);
            Assert.AreEqual(ChoiceRequest.Kind.NumberInput, gateway.PendingRequestAt(0)?.RequestKind);
            gateway.AnswerAt(0, null);
            Assert.IsFalse(cancelled.GetAwaiter().GetResult());
            Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(1));
            Assert.IsFalse(fleet.IsTapped);
            Assert.IsTrue(game.StackManager.IsEmpty);

            var played = game.TurnManager.ActivateAbilityWithChoicesAsync(1, fleet.UID, id, null, -1);
            gateway.AnswerAmountAt(0, 2);
            Assert.IsTrue(played.GetAwaiter().GetResult());
            Assert.AreEqual(mana - 2, game.PlayerManager.GetAvailableMana(1));
            Assert.IsTrue(fleet.IsTapped);
            JzWmFixture.Invoke(game, "ResolveStackTop");
            var search = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectDeckCard, search?.RequestKind);
            Assert.IsTrue(search.OptionUids.Contains(soldier.UID));
            Assert.IsFalse(search.OptionUids.Contains(wrongCost.UID));
            Assert.IsFalse(search.OptionUids.Contains(wrongCategory.UID));
            gateway.AnswerAt(0, soldier.UID);
            Assert.AreEqual(CardZone.AreaZone, soldier.CurrentZone);
            Assert.AreEqual(fleet.ZoneDetailId, soldier.ZoneDetailId);
            Assert.IsTrue(soldier.HasKeyword("撤回"));
        }

        [Scenario("SCN-BQ111-HOST-DEATH-MILL-AND-RECYCLE")]
        public void TestBQ111_敌方宿主获得防御并在死亡时磨自己的牌库_面具回拥有者()
        {
            var game = BtFixture.Game();
            BtFixture.Action(game);
            var host = Field(game, "WM", "WM004_xiangweizhuanhuashi", 2);
            var invalid = Field(game, "BH", "BH022_xiuzhengzhetijia", 2);
            var mask = Hand(game, "BQ", "BQ111_shenghuafangdumianju", 1);
            Fund(game, mask);
            int defense = host.CurrentDefense;
            Assert.IsFalse(game.PlayerActionService.PlayCard(1, mask.UID, targetCardUid: invalid.UID), "非人类不是合法宿主");
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, mask.UID, targetCardUid: host.UID));
            JzWmFixture.Settle(game);
            Assert.AreEqual(host, mask.AttachedTo);
            Assert.AreEqual(defense + 1, host.CurrentDefense, "面具提供持续加一防御");

            var deckOne = game.TurnManager.PeekDeckOf(1, 2).ToArray();
            var deckTwo = game.TurnManager.PeekDeckOf(2, 3).ToArray();
            game.CardManager.DestroyInstance(invalid);
            JzWmFixture.Settle(game);
            Assert.AreEqual(host, mask.AttachedTo, "其他角色死亡不回收");
            Assert.IsTrue(deckTwo.All(card => card.CurrentZone == CardZone.Deck));
            game.CardManager.DestroyInstance(host);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Graveyard, host.CurrentZone);
            Assert.AreEqual(CardZone.Hand, mask.CurrentZone);
            Assert.AreEqual(1, mask.ControllerId, "回收把附属移回其拥有者手牌");
            Assert.IsTrue(deckOne.All(card => card.CurrentZone == CardZone.Deck), "磨牌不归面具控制者");
            Assert.IsTrue(deckTwo.Take(2).All(card => card.CurrentZone == CardZone.Graveyard));
            Assert.AreEqual(CardZone.Deck, deckTwo[2].CurrentZone);
        }

        [Scenario("SCN-R59-RECYCLE-CURRENT-HOST-AFTER-REATTACH")]
        public void TestR59_卡门重新结附后只有当前宿主死亡会回收()
        {
            foreach (string uid in new[] { "BQ022_hejinzhihu", "BQ110_M16buqiang", "BQ111_shenghuafangdumianju" })
            {
                var game = BtFixture.Game();
                BtFixture.Action(game);
                var oldHost = Field(game, "WM", "WM004_xiangweizhuanhuashi", 2);
                var newHost = Field(game, "JC", "JC003_weimuhuwei", 1);
                var gear = Hand(game, "BQ", uid, 1);
                Fund(game, gear);
                int oldDefense = oldHost.CurrentDefense;
                int newDefense = newHost.CurrentDefense;
                Assert.IsTrue(game.PlayerActionService.PlayCard(1, gear.UID, targetCardUid: oldHost.UID));
                JzWmFixture.Settle(game);
                Assert.AreEqual(oldHost, gear.AttachedTo);

                var council = CouncilMarks.GetCouncil(game.ZoneManager, 2);
                CouncilMarks.Add(council, game.CardManager, CouncilMarks.Secret, 1);
                var gateway = TestGateway.InstallAny(game, new PendingGateway());
                var carmen = Field(game, "CQ", "CQ024_kamen", 2);
                JzWmFixture.Settle(game);
                var gearTarget = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, gearTarget?.RequestKind);
                Assert.AreEqual(carmen.UID, gearTarget.SourceUid);
                gateway.AnswerAt(0, gear.UID);
                JzWmFixture.Settle(game);
                var hostTarget = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, hostTarget?.RequestKind);
                Assert.IsTrue(hostTarget.OptionUids.Contains(newHost.UID));
                Assert.IsFalse(hostTarget.OptionUids.Contains(oldHost.UID));
                gateway.AnswerAt(0, newHost.UID);
                JzWmFixture.Settle(game);
                Assert.AreEqual(newHost, gear.AttachedTo, "卡门真实结算为附属改换宿主");
                Assert.AreEqual(2, gear.ControllerId);
                if (uid.StartsWith("BQ111"))
                {
                    Assert.AreEqual(oldDefense, oldHost.CurrentDefense);
                    Assert.AreEqual(newDefense + 1, newHost.CurrentDefense);
                }

                int deckOne = game.TurnManager.GetDeckOf(1).Count;
                int deckTwo = game.TurnManager.GetDeckOf(2).Count;
                game.CardManager.DestroyInstance(oldHost);
                JzWmFixture.Settle(game);
                Assert.AreEqual(newHost, gear.AttachedTo, $"{uid} 的旧宿主离场不触发回收");
                Assert.AreEqual(deckTwo, game.TurnManager.GetDeckOf(2).Count, "旧宿主已失去面具授予的死亡能力");
                game.CardManager.DestroyInstance(newHost);
                JzWmFixture.Settle(game);
                Assert.AreEqual(CardZone.Hand, gear.CurrentZone, "真实新宿主离场仍正常回收");
                Assert.AreEqual(1, gear.ControllerId, "回到附属自己的拥有者手牌");
                Assert.AreEqual(deckOne - (uid.StartsWith("BQ111") ? 2 : 0), game.TurnManager.GetDeckOf(1).Count);
            }
        }

        [Scenario("SCN-BQ057-PAY-OR-OPTIONAL-DRAW")]
        public void TestBQ057_敌方先选择支付_拒付后由本方决定抓牌()
        {
            foreach (var (canPay, pays, draws) in new[]
                { (true, true, false), (true, false, true), (true, false, false), (false, false, true) })
            {
                var game = BtFixture.Game();
                BtFixture.Action(game);
                Field(game, "BQ", "BQ057_pitegangsaleisi", 2);
                var host = Field(game, "WM", "WM004_xiangweizhuanhuashi", 1);
                var gear = Hand(game, "BQ", "BQ022_hejinzhihu", 1);
                Fund(game, gear);
                if (!canPay)
                    Assert.IsTrue(game.PlayerManager.SpendMana(1, game.PlayerManager.GetAvailableMana(1) - gear.PlayerTemplate.Cost));
                var draw = game.TurnManager.PeekDeckOf(2, 1).Single();
                var gateway = TestGateway.InstallAny(game, new PendingGateway());
                Assert.IsTrue(game.PlayerActionService.PlayCard(1, gear.UID, targetCardUid: host.UID));
                int available = game.PlayerManager.GetAvailableMana(1);
                JzWmFixture.Invoke(game, "ResolveStackTop");

                if (canPay)
                {
                    var pay = gateway.PendingRequestAt(0);
                    Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, pay?.RequestKind, "先向附属打出者征收实际费用");
                    Assert.AreEqual(1, pay.PlayerId);
                    gateway.AnswerAt(0, pay.OptionUids[pays ? 0 : 1]);
                }
                else Assert.IsTrue(available < 2, "打出后确实付不起这次额外费用");
                Assert.AreEqual(available - (pays ? 2 : 0), game.PlayerManager.GetAvailableMana(1));
                if (!pays)
                {
                    var chooseDraw = gateway.PendingRequestAt(0);
                    Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, chooseDraw?.RequestKind);
                    Assert.AreEqual(2, chooseDraw.PlayerId);
                    gateway.AnswerAt(0, chooseDraw.OptionUids[draws ? 0 : 1]);
                }
                JzWmFixture.Settle(game);
                Assert.AreEqual(0, gateway.PendingCount);
                Assert.AreEqual(draws ? CardZone.Hand : CardZone.Deck, draw.CurrentZone);
                Assert.AreEqual(host, gear.AttachedTo, "支付与拒绝均不影响敌方附属原条目");
            }
        }

        [Scenario("SCN-BQ057-PUBLIC-AND-WITHDRAW")]
        public void TestBQ057_不能派遣暗藏且地区被赢取后回拥有者手牌()
        {
            var game = BtFixture.Game();
            BtFixture.Action(game);
            var senator = Hand(game, "BQ", "BQ057_pitegangsaleisi", 1);
            var ordinary = Hand(game, "WM", "WM004_xiangweizhuanhuashi", 1);
            string area = JzWmFixture.Area(game);
            Assert.IsFalse(game.PlayerActionService.DeployCovert(1, senator.UID, area), "公开禁止派遣暗藏");
            Assert.AreEqual(CardZone.Hand, senator.CurrentZone);
            Assert.IsTrue(game.PlayerActionService.DeployCovert(1, ordinary.UID, area), "相同席位可以派遣普通牌");
            JzWmFixture.Settle(game);

            BtFixture.Action(game);
            Fund(game, senator);
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, senator.UID, targetUid: area));
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AreaZone, senator.CurrentZone);
            game.AreaManager.RequestAreaWin(area, 2);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Hand, senator.CurrentZone, "地区由对手赢取，撤回仍返回拥有者手牌");
            Assert.IsTrue(game.TurnManager.GetHandOf(1).Contains(senator));
        }

        [Scenario("SCN-BQ057-THREE-RENOWN-ASSET-ENTRY")]
        public void TestBQ057_资产区选择地区后才付名誉点_取消保持资产和优先权()
        {
            var game = BtFixture.Game();
            BtFixture.Action(game);
            var senator = Hand(game, "BQ", "BQ057_pitegangsaleisi", 1);
            game.ZoneManager.MoveToAsset(senator, 1);
            var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            game.CardManager.AddCounter(council, EffectEngine.RenownMarker, 2);
            const string effect = "BQ057_4_AssetEntry";
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            Assert.IsFalse(game.TurnManager.ActivateAbilityWithChoicesAsync(1, senator.UID, effect, null, -1)
                .GetAwaiter().GetResult());
            Assert.AreEqual(0, gateway.PendingCount, "费用不足时不询问目标");
            Assert.AreEqual(2, game.EffectEngine.GetRenown(1));
            Assert.AreEqual(CardZone.AssetZone, senator.CurrentZone);

            game.CardManager.AddCounter(council, EffectEngine.RenownMarker, 1);
            Assert.IsTrue(LegalityProjection.Build(game.CardManager, game.PlayerManager, game.TurnManager,
                game.ZoneManager, 1).ActivatableUids.Contains(senator.UID), "服务端投影座位一可发动资产行动");
            Assert.IsFalse(LegalityProjection.Build(game.CardManager, game.PlayerManager, game.TurnManager,
                game.ZoneManager, 2).ActivatableUids.Contains(senator.UID));
            var attempt = game.TurnManager.ActivateAbilityWithChoicesAsync(1, senator.UID, effect, null, -1);
            var choose = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, choose?.RequestKind);
            Assert.IsFalse(choose.ForceChoice, "宣告付费前可以取消地区选择");
            gateway.CancelAt(0);
            Assert.IsFalse(attempt.GetAwaiter().GetResult());
            Assert.AreEqual(3, game.EffectEngine.GetRenown(1));
            Assert.IsTrue(game.StackManager.IsEmpty);
            Assert.IsFalse(game.TurnManager.IsAtomicLocked);
            Assert.AreEqual(1, game.TurnManager.PriorityPlayerId);

            var activate = game.TurnManager.ActivateAbilityWithChoicesAsync(1, senator.UID, effect, null, -1);
            var region = JzWmFixture.Area(game, 1);
            Assert.IsTrue(gateway.PendingRequestAt(0).OptionUids.Contains(region));
            Assert.AreEqual(3, game.EffectEngine.GetRenown(1));
            gateway.AnswerAt(0, region);
            Assert.IsTrue(activate.GetAwaiter().GetResult());
            Assert.AreEqual(0, game.EffectEngine.GetRenown(1));
            Assert.AreEqual(CardZone.AssetZone, senator.CurrentZone, "响应窗口前先付款，入场留到结算");
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AreaZone, senator.CurrentZone);
            Assert.AreEqual(region, senator.ZoneDetailId);
        }

        private static int Shields(CardInstance card)
            => card.Counters.TryGetValue(GameMarkers.Shield, out int amount) ? amount : 0;

        private static CardInstance Field(GameInitializer game, string pack, string uid, int player)
            => JzWmFixture.Field(game, JzWmFixture.Load(pack, uid), player, 0);

        private static CardInstance Hand(GameInitializer game, string pack, string uid, int player)
        {
            var card = game.CardManager.CreateCardInstance(JzWmFixture.Load(pack, uid), player);
            game.ZoneManager.MoveToHand(card, player);
            return card;
        }

        private static CardInstance Grave(GameInitializer game, string pack, string uid, int player)
        {
            var card = Hand(game, pack, uid, player);
            game.ZoneManager.MoveToGraveyard(card, player);
            return card;
        }

        private static void Fund(GameInitializer game, CardInstance card)
        {
            int player = card.ControllerId;
            foreach (var req in card.PlayerTemplate.ColorLoyaltyRequirements)
                for (int i = 0; i < req.Amount; i++) JzWmFixture.Asset(game, player, req.Color);
            foreach (var req in card.PlayerTemplate.DomainLoyaltyRequirements)
                for (int i = 0; i < req.Amount; i++) JzWmFixture.Asset(game, player, CardColor.Brown, req.Domain);
            game.PlayerManager.GrantTemporaryMana(player, card.PlayerTemplate.Cost + 2);
        }
    }
}
