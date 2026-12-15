using System.Linq;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;
using Script.Net.Godot;

namespace Script.Tests
{
    public class BqTacticalFollowupTests : TestRunner
    {
        private static GameInitializer NewGame()
        {
            var game = BtFixture.Game();
            foreach (MagicDomain domain in System.Enum.GetValues(typeof(MagicDomain)))
                JzWmFixture.Asset(game, 1, CardColor.Brown, domain);
            return game;
        }

        private static CardInstance DuelCard(GameInitializer game, int playerId, int secret)
        {
            var template = JzWmFixture.Probe($"bq-tactical-duel-{playerId}");
            template.SecretValue = secret;
            var card = game.CardManager.CreateCardInstance(template, playerId);
            game.ZoneManager.MoveToHand(card, playerId);
            return card;
        }

        private static void PlayRealDuel(GameInitializer game, PendingGateway gate, CardInstance own, CardInstance enemy)
        {
            var gambit = BtFixture.Hand(game, "BQ002_minruidemaotouying");
            BtFixture.Action(game);
            new GodotIntentRouter(game.PlayerActionService, game.CardManager)
                .ActivateAbility(gambit.UID, "BQ002_2_MysticGambit2", null, 1);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Graveyard, gambit.CurrentZone);
            foreach (var card in new[] { own, enemy })
            {
                Assert.AreEqual(ChoiceRequest.Kind.SelectHandCard, gate.PendingRequestAt(0)?.RequestKind);
                gate.AnswerAt(0, card.UID);
            }
        }

        [Scenario("SCN-BQ029-BQ031-EXPOSED-ASSET-DENIAL-AND-REAL-STRIKE")]
        public void TestBQ029_BQ031_暴露下不能建立资产_付费现身实际袭击()
        {
            foreach (string uid in new[] { "BQ029_chilinjinwei", "BQ031_wuyuqianjun" })
            {
                var game = NewGame();
                var card = BtFixture.Hand(game, uid);
                var target = JzWmFixture.Field(game, JzWmFixture.Probe("bq-strike-local"), 2, 0);
                var distant = JzWmFixture.Field(game, JzWmFixture.Probe("bq-strike-distant"), 2, 1);
                Assert.IsTrue(EstablishAssetEligibility.IsEligible(card));
                CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Exposed, 1);
                Assert.IsFalse(game.TurnManager.EstablishAsset(1, card.UID));
                Assert.IsTrue(game.TurnManager.DeployCovert(1, card.UID, JzWmFixture.Area(game)));
                JzWmFixture.Settle(game);
                var gate = TestGateway.InstallAny(game, new PendingGateway());
                BtFixture.Action(game);
                Assert.IsTrue(game.TurnManager.RevealCovert(1, card.UID));
                JzWmFixture.Settle(game);
                var pick = gate.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, pick?.RequestKind);
                Assert.IsTrue(pick.OptionUids.Contains(target.UID));
                Assert.IsFalse(pick.OptionUids.Contains(distant.UID));
                gate.AnswerAt(0, target.UID);
                JzWmFixture.Settle(game);
                Assert.AreEqual(1, target.Damage);
                Assert.AreEqual(0, distant.Damage);
            }
        }

        [Scenario("SCN-BQ031-REAL-SECRET-DUEL-ONLY-WIN-DRINKS-BLOOD")]
        public void TestBQ031_只有本方赢得真实隐秘对抗才饮血()
        {
            foreach (int difference in new[] { -1, 0, 1 })
            {
                var game = NewGame();
                var actor = JzWmFixture.Field(game, JzWmFixture.Load("BQ", "BQ031_wuyuqianjun"));
                var blood = BtFixture.Grave(game, JzWmFixture.Load("BQ", "BQ040_xianxue"));
                var gate = TestGateway.InstallAny(game, new PendingGateway());
                PlayRealDuel(game, gate, DuelCard(game, 1, 2 + difference), DuelCard(game, 2, 2));
                if (difference != 0)
                {
                    var reward = gate.PendingRequestAt(0);
                    Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, reward?.RequestKind);
                    Assert.AreEqual(difference > 0 ? 1 : 2, reward.PlayerId);
                    gate.AnswerAt(0, SecretDuelRule.OwnSecretOption);
                    JzWmFixture.Settle(game);
                }
                if (difference > 0)
                {
                    Assert.IsTrue(gate.PendingRequestAt(0)?.OptionUids.Contains(blood.UID) == true);
                    gate.DeclineTriggerOrder = true;
                    gate.AnswerManyAt(0, blood.UID);
                    Assert.AreEqual(actor, blood.AttachedTo);
                }
                else
                {
                    Assert.AreEqual(0, gate.PendingCount);
                    Assert.AreEqual(CardZone.Graveyard, blood.CurrentZone);
                }
            }
        }

        [Scenario("SCN-BQ035-REAL-MANEUVER-AND-BATTLE-WEIMING")]
        public void TestBQ035_实际机动与战斗胜利各生效一次()
        {
            var game = NewGame();
            var knight = BtFixture.Hand(game, "BQ035_youmingqishi");
            string original = JzWmFixture.Area(game);
            string destination = JzWmFixture.Area(game, 1);
            Assert.IsTrue(game.TurnManager.PlayCard(1, knight.UID, targetUid: original), game.TurnManager.LastPlayDenyReason);
            JzWmFixture.Settle(game);
            var gate = TestGateway.InstallAny(game, new PendingGateway());
            game.TurnManager.EnterPhase(TurnManager.TurnPhase.PreCombat);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, gate.PendingRequestAt(0)?.RequestKind);
            gate.AnswerAt(0, destination);
            JzWmFixture.Settle(game);
            Assert.AreEqual(destination, knight.ZoneDetailId);
            Assert.AreEqual(0, gate.PendingCount);
            int before = game.AreaManager.GetPowerMark(destination, 1);
            game.CombatManager.ResolveAreaCombat(CombatManager.CombatType.Strength, destination, 2, () => { });
            JzWmFixture.Settle(game);
            Assert.AreEqual(before + 1, game.AreaManager.GetPowerMark(destination, 1));
        }

        [Scenario("SCN-BQ033-REAL-PLAY-AND-REVEAL-PAY-FRIENDLY-SEAL-RANDOM-DISCARD")]
        public void TestBQ033_正常打出及现身都须洗回拥有者锚点_随机弃实际目标玩家一张()
        {
            foreach (bool reveal in new[] { false, true })
            {
                var game = NewGame();
                string area = JzWmFixture.Area(game);
                var dream = BtFixture.Hand(game, "BQ033_reyezhimeng");
                var own = CouncilMarks.GetCouncil(game.ZoneManager, 1);
                var enemy = CouncilMarks.GetCouncil(game.ZoneManager, 2);
                var ordinary = DuelCard(game, 1, 0);
                Assert.IsTrue(game.TurnManager.SealCard(ordinary, own));
                var wrong = BtFixture.Hand(game, "BQ009_jingshenmaodian");
                Assert.IsTrue(game.TurnManager.SealCard(wrong, enemy));
                if (reveal)
                {
                    Assert.IsTrue(game.TurnManager.DeployCovert(1, dream.UID, area));
                    JzWmFixture.Settle(game);
                }
                BtFixture.Action(game);
                int mana = game.PlayerManager.GetAvailableMana(1);
                Assert.IsFalse(reveal
                    ? game.TurnManager.RevealCovert(1, dream.UID)
                    : game.TurnManager.PlayCard(1, dream.UID, targetUid: area));
                Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(1));

                var anchor = BtFixture.Hand(game, "BQ009_jingshenmaodian", 2);
                Assert.IsTrue(game.TurnManager.SealCard(anchor, own));
                var gate = TestGateway.InstallAny(game, new PendingGateway { SuspendPlayer = true });
                int opponentHand = game.TurnManager.GetHandOf(2).Count;
                var pay = reveal ? game.TurnManager.RevealCovertWithExtraCostAsync(1, dream.UID)
                    : game.TurnManager.PlayWithExtraCostAsync(1, dream.UID, area, null);
                var offer = gate.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.SelectActivationCost, offer?.RequestKind);
                Assert.AreEqual(1, offer.OptionUids.Count);
                Assert.IsTrue(offer.OptionUids.Contains(anchor.UID));
                gate.CancelAt(0);
                Assert.IsFalse(pay.GetAwaiter().GetResult());
                Assert.AreEqual(own, anchor.SealedBy);
                Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(1));

                pay = reveal ? game.TurnManager.RevealCovertWithExtraCostAsync(1, dream.UID)
                    : game.TurnManager.PlayWithExtraCostAsync(1, dream.UID, area, null);
                gate.AnswerAt(0, anchor.UID);
                Assert.IsTrue(pay.GetAwaiter().GetResult(), game.TurnManager.LastPlayDenyReason);
                Assert.AreEqual(CardZone.Stack, dream.CurrentZone);
                Assert.AreEqual(CardZone.Deck, anchor.CurrentZone);
                Assert.AreEqual(2, anchor.OwnerId);
                Assert.IsTrue(game.TurnManager.GetDeckOf(2).Contains(anchor));
                Assert.AreEqual(enemy, wrong.SealedBy);
                Assert.AreEqual(own, ordinary.SealedBy);
                JzWmFixture.Settle(game);
                Assert.IsTrue(dream.HasActiveKeyword("灵体"));
                Assert.AreEqual(ChoiceRequest.Kind.SelectPlayer, gate.PendingRequestAt(0)?.RequestKind);
                gate.AnswerPlayerAt(0, 2);
                JzWmFixture.Settle(game);
                Assert.AreEqual(opponentHand - 1, game.TurnManager.GetHandOf(2).Count);
                Assert.AreEqual(0, gate.CountOf(ChoiceRequest.Kind.SelectHandCard));
            }
        }

        [Scenario("SCN-BQ070-REAL-FRIENDLY-SEAL-TRANSFER-AND-SHUFFLE-COST-FLICKER")]
        public void TestBQ070_真实进场转封印_本方秘社的敌方锚点支付后闪烁()
        {
            var game = NewGame();
            var own = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            var enemy = CouncilMarks.GetCouncil(game.ZoneManager, 2);
            var movable = DuelCard(game, 1, 0);
            var wrong = DuelCard(game, 1, 0);
            Assert.IsTrue(game.TurnManager.SealCard(movable, own));
            Assert.IsTrue(game.TurnManager.SealCard(wrong, enemy));
            var library = BtFixture.Hand(game, "BQ070_mowendewujincangshu");
            string area = JzWmFixture.Area(game);
            var gate = TestGateway.InstallAny(game, new PendingGateway());
            Assert.IsTrue(game.TurnManager.PlayCard(1, library.UID, targetUid: area), game.TurnManager.LastPlayDenyReason);
            JzWmFixture.Settle(game);
            var target = gate.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, target?.RequestKind);
            Assert.IsTrue(target.OptionUids.Contains(movable.UID));
            Assert.IsFalse(target.OptionUids.Contains(wrong.UID));
            gate.AnswerAt(0, movable.UID);
            JzWmFixture.Settle(game);
            Assert.AreEqual(library, movable.SealedBy);
            Assert.IsTrue(library.HasActiveKeyword("灵体"));

            var anchor = BtFixture.Hand(game, "BQ009_jingshenmaodian", 2);
            Assert.IsTrue(game.TurnManager.SealCard(anchor, own));
            var quick = BtFixture.Effect(library, "BQ070_3_QuickShuffleSpiritAnchorAndFlicker");
            BtFixture.Action(game);
            int version = library.VersionId;
            Assert.IsTrue(game.EffectEngine.ActivateAbility(library, quick, null, -1, null, null, null, null,
                new System.Collections.Generic.List<string> { anchor.UID }));
            Assert.AreEqual(CardZone.Deck, anchor.CurrentZone);
            Assert.IsTrue(game.TurnManager.GetDeckOf(2).Contains(anchor));
            JzWmFixture.Settle(game);
            Assert.AreEqual(area, library.ZoneDetailId);
            Assert.IsTrue(library.VersionId > version);
            Assert.AreEqual(enemy, wrong.SealedBy);
        }

        [Scenario("SCN-BQ034-REAL-ENEMY-PLAY-SACRIFICE-TARGET-HOST-ATTACHMENT-TO-TERMINATE")]
        public void TestBQ034_仅敌方实际卡牌可终止_只能牺牲目标身上本方附属()
        {
            foreach (string branch in new[] { "pay", "decline", "ability", "friendly" })
            {
                var game = NewGame();
                var vampire = JzWmFixture.Field(game, JzWmFixture.Probe("bq034-protected", "吸血鬼"));
                var other = JzWmFixture.Field(game, JzWmFixture.Probe("bq034-other", "吸血鬼"));
                var ownBlood = BtFixture.Hand(game, "BQ040_xianxue");
                var otherBlood = BtFixture.Hand(game, "BQ040_xianxue");
                Assert.IsTrue(game.TurnManager.PlayCard(1, ownBlood.UID, targetCardUid: vampire.UID));
                JzWmFixture.Settle(game);
                Assert.IsTrue(game.TurnManager.PlayCard(1, otherBlood.UID, targetCardUid: other.UID));
                JzWmFixture.Settle(game);
                var rivalAttachment = BtFixture.Hand(game, "JC019_mierdundezhenmoqiang", 2);
                game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionSecond;
                game.TurnManager.PriorityPlayerId = 2;
                Assert.IsTrue(game.TurnManager.PlayCard(2, rivalAttachment.UID, targetCardUid: vampire.UID));
                JzWmFixture.Settle(game);
                Assert.AreEqual(vampire, rivalAttachment.AttachedTo);
                var watcher = JzWmFixture.Field(game, JzWmFixture.Load("BQ", "BQ034_wuyumisheng"));
                JzWmFixture.Settle(game);

                var gate = TestGateway.InstallAny(game, new PendingGateway());
                CardInstance played = null;
                if (branch == "friendly")
                {
                    BtFixture.Action(game);
                    played = BtFixture.Hand(game, "BH013_xingyedejueyi");
                    Assert.IsTrue(game.TurnManager.PlayCard(1, played.UID, targetCardUid: vampire.UID));
                }
                else if (branch == "ability")
                {
                    game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionSecond;
                    game.TurnManager.PriorityPlayerId = 2;
                    var caster = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC003_weimuhuwei"), 2);
                    Assert.IsTrue(game.PlayerActionService.ActivateAbility(caster, BtFixture.Effect(caster, "JC003_1_Tap"), vampire));
                }
                else
                {
                    game.TurnManager.PriorityPlayerId = 2;
                    played = BtFixture.Hand(game, "BH034_siweitongbuyi", 2);
                    Assert.IsTrue(game.TurnManager.PlayCard(2, played.UID, targetCardUid: vampire.UID));
                    JzWmFixture.Invoke(game, "ResolveStackTop");
                    var cost = gate.PendingRequestAt(0);
                    Assert.AreEqual(ChoiceRequest.Kind.SelectZoneCard, cost?.RequestKind);
                    Assert.AreEqual(1, cost.OptionUids.Count);
                    Assert.IsTrue(cost.OptionUids.Contains(ownBlood.UID));
                    if (branch == "pay") gate.AnswerAt(0, ownBlood.UID);
                    else gate.CancelAt(0);
                }
                JzWmFixture.Settle(game);
                Assert.AreEqual(branch == "pay" ? CardZone.Graveyard : CardZone.AttachedZone, ownBlood.CurrentZone);
                Assert.AreEqual(other, otherBlood.AttachedTo);
                Assert.AreEqual(vampire, rivalAttachment.AttachedTo);
                Assert.AreEqual(CardZone.AreaZone, watcher.CurrentZone);
                if (branch == "pay") Assert.AreEqual(CardZone.Graveyard, played.CurrentZone);
                if (branch == "decline") Assert.AreEqual(vampire, played.AttachedTo);
                if (branch == "friendly") Assert.AreEqual(vampire, played.AttachedTo);
                if (branch is "ability" or "friendly") Assert.AreEqual(0, gate.CountOf(ChoiceRequest.Kind.SelectZoneCard));
            }
        }

        [Scenario("SCN-BQ016-REAL-SACRIFICE-GRANTS-TEMPORARY-ROLE-DEATH-DRAW")]
        public void TestBQ016_公开不能移动_实牺牲让本方两类角色获得临时黑刀和死亡抓牌()
        {
            var game = NewGame();
            var fairy = BtFixture.Hand(game, "BQ016_shoukunxianzi");
            var first = JzWmFixture.Area(game);
            Assert.IsFalse(game.TurnManager.DeployCovert(1, fairy.UID, first));
            Assert.IsTrue(game.TurnManager.PlayCard(1, fairy.UID, targetUid: first), game.TurnManager.LastPlayDenyReason);
            JzWmFixture.Settle(game);
            Assert.IsFalse(game.CardManager.MoveCardToArea(fairy, JzWmFixture.Area(game, 1)));

            var both = JzWmFixture.Field(game, JzWmFixture.Probe("bq016-both", "仙灵", "猎手"));
            var hunter = JzWmFixture.Field(game, JzWmFixture.Probe("bq016-hunter", "猎手"), 1, 1);
            var foreign = JzWmFixture.Field(game, JzWmFixture.Probe("bq016-enemy", "仙灵"), 2, 0);
            var unrelated = JzWmFixture.Field(game, JzWmFixture.Probe("bq016-unrelated", "人类"));
            BtFixture.Action(game);
            Assert.IsTrue(game.PlayerActionService.ActivateAbility(fairy,
                BtFixture.Effect(fairy, "BQ016_2_QuickSacrificeGrantBladeAndDeathDraw"), null));
            Assert.AreEqual(CardZone.Graveyard, fairy.CurrentZone);
            JzWmFixture.Settle(game);
            Assert.AreEqual(1, both.CurrentStrength);
            Assert.AreEqual(1, hunter.CurrentStrength);
            Assert.AreEqual(0, foreign.CurrentStrength);
            Assert.AreEqual(0, unrelated.CurrentStrength);
            int hand = game.TurnManager.GetHandOf(1).Count;
            Assert.IsTrue(game.CardManager.ResolveDeath(both, CardManager.DeathCause.Sacrifice));
            JzWmFixture.Settle(game);
            Assert.AreEqual(hand + 1, game.TurnManager.GetHandOf(1).Count);
            game.EffectEngine.ExpireTurnEndEffects(game.TurnManager.TurnCount);
            Assert.AreEqual(0, hunter.CurrentStrength);
            Assert.IsTrue(game.CardManager.DestroyInstance(hunter, 2));
            JzWmFixture.Settle(game);
            Assert.AreEqual(hand + 1, game.TurnManager.GetHandOf(1).Count);
        }

        [Scenario("SCN-BQ071-SACRIFICE-LOCKS-ONE-DEATH-AT-ORIGINAL-AREA-AND-VERSION")]
        public void TestBQ071_牺牲后敌方目标首次死亡原地区横置回场_换版本不回场()
        {
            foreach (bool changed in new[] { false, true })
            {
                var game = NewGame();
                string area = JzWmFixture.Area(game, 1);
                var scholar = BtFixture.Hand(game, "BQ071_laomaidekaoguxuejia");
                Assert.IsFalse(game.TurnManager.DeployCovert(1, scholar.UID, JzWmFixture.Area(game)));
                Assert.IsTrue(game.TurnManager.PlayCard(1, scholar.UID, targetUid: JzWmFixture.Area(game)));
                JzWmFixture.Settle(game);
                var enemy = JzWmFixture.Field(game, JzWmFixture.Probe("bq071-enemy-target"), 2, 1);
                BtFixture.Action(game);
                Assert.IsTrue(game.PlayerActionService.ActivateAbility(scholar,
                    BtFixture.Effect(scholar, "BQ071_2_SacrificeToReturnOneTargetWhenItDies"), enemy));
                Assert.AreEqual(CardZone.Graveyard, scholar.CurrentZone);
                JzWmFixture.Settle(game);
                if (changed)
                {
                    game.ZoneManager.MoveToHand(enemy, 2);
                    game.ZoneManager.MoveToArea(enemy, area, 2);
                }
                Assert.IsTrue(game.CardManager.DestroyInstance(enemy, 1));
                JzWmFixture.Settle(game);
                Assert.AreEqual(changed ? CardZone.Graveyard : CardZone.AreaZone, enemy.CurrentZone);
                if (changed) continue;
                Assert.AreEqual(area, enemy.ZoneDetailId);
                Assert.AreEqual(2, enemy.ControllerId);
                Assert.IsTrue(enemy.IsTapped);
                Assert.IsTrue(game.CardManager.DestroyInstance(enemy, 1));
                JzWmFixture.Settle(game);
                Assert.AreEqual(CardZone.Graveyard, enemy.CurrentZone);
            }
        }

        [Scenario("SCN-BQ071-SELF-TARGET-LOST-AFTER-SACRIFICE")]
        public void TestBQ071_可选自身但支付牺牲后旧版本目标丢失()
        {
            foreach (bool returnsBeforeResolution in new[] { false, true })
            {
                var game = NewGame();
                string area = JzWmFixture.Area(game);
                var scholar = BtFixture.Hand(game, "BQ071_laomaidekaoguxuejia");
                Assert.IsTrue(game.TurnManager.PlayCard(1, scholar.UID, targetUid: area));
                JzWmFixture.Settle(game);
                BtFixture.Action(game);

                var effect = BtFixture.Effect(scholar, "BQ071_2_SacrificeToReturnOneTargetWhenItDies");
                Assert.IsTrue(game.TurnManager.GetTargetUidsForSpec(effect.Target, scholar).Contains(scholar.UID));
                int chosenVersion = scholar.VersionId;
                Assert.IsTrue(game.PlayerActionService.ActivateAbility(scholar, effect, scholar));
                Assert.AreEqual(CardZone.Graveyard, scholar.CurrentZone, "入栈前实际支付牺牲代价");
                Assert.IsTrue(chosenVersion != scholar.VersionId);
                var entry = game.StackManager.Entries.Single(item => item.EffectDataEffect?.EffectId == effect.EffectId);
                Assert.AreEqual(chosenVersion, entry.TargetVersionId, "锁定支付前的所选目标版本");

                if (returnsBeforeResolution) game.ZoneManager.MoveToArea(scholar, area, 1);
                JzWmFixture.Settle(game);
                Assert.AreEqual(returnsBeforeResolution ? CardZone.AreaZone : CardZone.Graveyard, scholar.CurrentZone);
                if (!returnsBeforeResolution) continue;
                Assert.IsTrue(game.CardManager.DestroyInstance(scholar, 2));
                JzWmFixture.Settle(game);
                Assert.AreEqual(CardZone.Graveyard, scholar.CurrentZone, "新版本后来死亡时也不回场");
            }
        }

        [Scenario("SCN-BQ038-COUNCIL-ATTACHMENT-DRINKS-ON-TWO-SEPARATE-STRIKE-ENTRIES")]
        public void TestBQ038_本方秘社结附后卡面袭击和真实光环授予袭击分别先饮血()
        {
            var game = NewGame();
            var own = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            var enemy = CouncilMarks.GetCouncil(game.ZoneManager, 2);
            var moment = BtFixture.Hand(game, "BQ038_lveshishike");
            Assert.IsFalse(game.TurnManager.PlayCard(1, moment.UID, targetCardUid: enemy.UID));
            Assert.IsTrue(game.TurnManager.PlayCard(1, moment.UID, targetCardUid: own.UID), game.TurnManager.LastPlayDenyReason);
            JzWmFixture.Settle(game);
            Assert.AreEqual(own, moment.AttachedTo);
            JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC038_lieenaifuluode"));
            var enemyTarget = JzWmFixture.Field(game, JzWmFixture.Probe("bq038-strike-enemy"), 2);
            var striker = BtFixture.Hand(game, "BQ029_chilinjinwei");
            Assert.IsTrue(game.TurnManager.DeployCovert(1, striker.UID, JzWmFixture.Area(game)));
            JzWmFixture.Settle(game);
            var firstBlood = BtFixture.Grave(game, JzWmFixture.Load("BQ", "BQ040_xianxue"));
            var secondBlood = BtFixture.Grave(game, JzWmFixture.Load("BQ", "BQ040_xianxue"));
            var gate = TestGateway.InstallAny(game, new PendingGateway());
            BtFixture.Action(game);
            Assert.IsTrue(game.TurnManager.RevealCovert(1, striker.UID));
            JzWmFixture.Settle(game);
            for (int i = 0; i < 2; i++)
            {
                Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, gate.PendingRequestAt(0)?.RequestKind);
                gate.AnswerAt(0, enemyTarget.UID);
            }
            foreach (var blood in new[] { firstBlood, secondBlood })
            {
                JzWmFixture.Invoke(game, "ResolveStackTop");
                Assert.AreEqual(0, enemyTarget.Damage, "两个饮血在已入栈的袭击结算前等待");
                Assert.IsTrue(gate.PendingRequestAt(0)?.OptionUids.Contains(blood.UID) == true);
                gate.AnswerManyAt(0, blood.UID);
                Assert.AreEqual(striker, blood.AttachedTo);
            }
            JzWmFixture.Settle(game);
            Assert.AreEqual(2, enemyTarget.Damage);
        }

        [Scenario("SCN-BQ038-LIVE-DUEL-COUNTS-EQUIPPED-FRIENDLY-HOSTS-ONCE")]
        public void TestBQ038_装备武器状态按本方角色计数_实际对抗胜平随宿主变化()
        {
            var game = NewGame();
            var moment = BtFixture.Hand(game, "BQ038_lveshishike");
            Assert.IsTrue(game.TurnManager.PlayCard(1, moment.UID, targetCardUid: CouncilMarks.GetCouncil(game.ZoneManager, 1).UID));
            JzWmFixture.Settle(game);
            var one = JzWmFixture.Field(game, JzWmFixture.Probe("bq038-host-a", "吸血鬼"));
            var two = JzWmFixture.Field(game, JzWmFixture.Probe("bq038-host-b", "吸血鬼"), 1, 1);
            var opposing = JzWmFixture.Field(game, JzWmFixture.Probe("bq038-enemy-host", "吸血鬼"), 2, 1);
            var status = BtFixture.Hand(game, "BQ040_xianxue");
            game.ZoneManager.AttachAndRegister(BtFixture.Hand(game, "JC019_mierdundezhenmoqiang"), one);
            game.ZoneManager.AttachAndRegister(BtFixture.Hand(game, "BQ040_xianxue"), one);
            game.ZoneManager.AttachAndRegister(status, two);
            game.ZoneManager.AttachAndRegister(BtFixture.Hand(game, "BQ040_xianxue", 2), opposing);
            for (int round = 0; round < 2; round++)
            {
                var gate = TestGateway.InstallAny(game, new PendingGateway());
                PlayRealDuel(game, gate, DuelCard(game, 1, 1), DuelCard(game, 2, 2));
                if (round == 0)
                {
                    var reward = gate.PendingRequestAt(0);
                    Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, reward?.RequestKind);
                    Assert.AreEqual(1, reward.PlayerId);
                    gate.AnswerAt(0, SecretDuelRule.OwnSecretOption);
                    game.ZoneManager.MoveToGraveyard(status, 1);
                }
                else Assert.AreEqual(0, gate.PendingCount, "移除第二位宿主上的附属后只剩 +1，重复挂件与敌方均不计");
            }
        }

        [Scenario("SCN-BQ041-FRIENDLY-LOCAL-BLOOD-ENEMY-PAYS-OR-DISCARDS-AND-WITHDRAW")]
        public void TestBQ041_本地区鲜血触发敌方实付或弃牌_赢区真实撤回()
        {
            var game = NewGame();
            string area = JzWmFixture.Area(game);
            var feast = BtFixture.Hand(game, "BQ041_huanyan");
            Assert.IsTrue(game.TurnManager.PlayCard(1, feast.UID, targetUid: area), game.TurnManager.LastPlayDenyReason);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AttachedZone, feast.CurrentZone);
            Assert.AreEqual(area, feast.ZoneDetailId);
            Assert.AreEqual(1, feast.CurrentPower);
            var local = JzWmFixture.Field(game, JzWmFixture.Probe("bq041-local", "吸血鬼"));
            var distant = JzWmFixture.Field(game, JzWmFixture.Probe("bq041-distant", "吸血鬼"), 1, 1);
            var gate = TestGateway.InstallAny(game, new PendingGateway());
            var rivalHand = DuelCard(game, 2, 1);
            var farBlood = BtFixture.Hand(game, "BQ040_xianxue");
            Assert.IsTrue(game.TurnManager.PlayCard(1, farBlood.UID, targetCardUid: distant.UID));
            JzWmFixture.Settle(game);
            Assert.AreEqual(0, gate.PendingCount);
            foreach (bool pay in new[] { true, false })
            {
                var blood = BtFixture.Hand(game, "BQ040_xianxue");
                BtFixture.Action(game);
                int mana = game.PlayerManager.GetAvailableMana(2);
                Assert.IsTrue(game.TurnManager.PlayCard(1, blood.UID, targetCardUid: local.UID));
                JzWmFixture.Settle(game);
                var question = gate.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, question?.RequestKind);
                Assert.AreEqual(2, question.PlayerId);
                int chosen = question.OptionLabels.IndexOf(pay ? "支付 2" : "不支付");
                Assert.IsTrue(chosen >= 0);
                gate.AnswerAt(0, question.OptionUids[chosen]);
                JzWmFixture.Settle(game);
                Assert.AreEqual(pay ? mana - 2 : mana, game.PlayerManager.GetAvailableMana(2));
                if (pay) Assert.AreEqual(CardZone.Hand, rivalHand.CurrentZone);
                else
                {
                    Assert.AreEqual(ChoiceRequest.Kind.SelectHandCard, gate.PendingRequestAt(0)?.RequestKind);
                    gate.AnswerAt(0, rivalHand.UID);
                    Assert.AreEqual(CardZone.Graveyard, rivalHand.CurrentZone);
                }
            }
            var region = game.AreaManager.GetAreaInstance(area);
            game.AreaManager.AddPowerMark(area, 2, region.AreaTemplate.RequiredPower);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.ScoreZone, region.CurrentZone);
            Assert.AreEqual(CardZone.Hand, feast.CurrentZone);
        }

        [Scenario("SCN-BQ082-EXPOSED-PUBLIC-REAL-DUEL-WIN-REVIVES-TAPPED-ONCE")]
        public void TestBQ082_暴露时不可暗藏_进场真实对抗仅胜方横置复活()
        {
            foreach (var (win, becomesScholar) in new[] { (false, false), (true, false), (true, true) })
            {
                var game = NewGame();
                string local = JzWmFixture.Area(game, 1);
                var chemist = BtFixture.Hand(game, "BQ082_duyaozhuanjiasaibasidian");
                CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Exposed, 1);
                Assert.IsFalse(game.TurnManager.DeployCovert(1, chemist.UID, local));
                var deceased = BtFixture.Grave(game, JzWmFixture.Probe("bq082-grave-character"));
                var ownShow = DuelCard(game, 1, 1);
                var rivalShow = DuelCard(game, 2, win ? 2 : 4);
                var gate = TestGateway.InstallAny(game, new PendingGateway());
                Assert.IsTrue(game.TurnManager.PlayCard(1, chemist.UID, targetUid: local), game.TurnManager.LastPlayDenyReason);
                JzWmFixture.Settle(game);
                Assert.AreEqual(ChoiceRequest.Kind.SelectZoneCard, gate.PendingRequestAt(0)?.RequestKind);
                gate.AnswerAt(0, deceased.UID);
                if (becomesScholar) deceased.Grant("SubCategory", "学者");
                JzWmFixture.Settle(game);
                foreach (var shown in new[] { ownShow, rivalShow })
                {
                    Assert.AreEqual(ChoiceRequest.Kind.SelectHandCard, gate.PendingRequestAt(0)?.RequestKind);
                    gate.AnswerAt(0, shown.UID);
                }
                var reward = gate.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, reward?.RequestKind);
                Assert.AreEqual(win ? 1 : 2, reward.PlayerId);
                gate.AnswerAt(0, SecretDuelRule.OwnSecretOption);
                Assert.AreEqual(win && !becomesScholar ? CardZone.AreaZone : CardZone.Graveyard, deceased.CurrentZone);
                if (win && !becomesScholar)
                {
                    Assert.AreEqual(local, deceased.ZoneDetailId);
                    Assert.IsTrue(deceased.IsTapped);
                }
            }
        }

        [Scenario("SCN-BQ034-PLAY-ENTER-AND-SHOWN-VAMPIRE-DRINK")]
        public void TestBQ034_实际进场自身饮血并在展示后的平局让另一本方吸血鬼饮血()
        {
            const string uid = "BQ034_wuyumisheng";
            var game = NewGame();
            var gate = TestGateway.InstallAny(game, new PendingGateway());
            var played = BtFixture.Hand(game, uid);
            var blood = BtFixture.Grave(game, JzWmFixture.Load("BQ", "BQ040_xianxue"));
            var ownVampire = JzWmFixture.Field(game, JzWmFixture.Probe("bq034-own-vampire", "吸血鬼"));
            var enemyVampire = JzWmFixture.Field(game, JzWmFixture.Probe("bq034-enemy-vampire", "吸血鬼"), 2);

            Assert.IsTrue(game.TurnManager.PlayCard(1, played.UID, targetUid: JzWmFixture.Area(game)), game.TurnManager.LastPlayDenyReason);
            JzWmFixture.Settle(game);
            Assert.IsTrue(gate.PendingRequestAt(0)?.OptionUids.Contains(blood.UID) == true);
            gate.AnswerManyAt(0, blood.UID);
            Assert.AreEqual(played, blood.AttachedTo);

            var secondBlood = BtFixture.Grave(game, JzWmFixture.Load("BQ", "BQ040_xianxue"));
            var shown = BtFixture.Hand(game, uid);
            var rival = DuelCard(game, 2, SecretDuelRule.Score(shown));
            PlayRealDuel(game, gate, shown, rival);
            Assert.AreEqual(CardZone.Deck, shown.CurrentZone);
            var target = gate.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, target?.RequestKind);
            Assert.IsTrue(target.OptionUids.Contains(ownVampire.UID));
            Assert.IsFalse(target.OptionUids.Contains(enemyVampire.UID));
            gate.AnswerAt(0, ownVampire.UID);
            JzWmFixture.Settle(game);
            gate.AnswerManyAt(0, secondBlood.UID);
            Assert.AreEqual(ownVampire, secondBlood.AttachedTo);
            Assert.AreEqual(0, gate.PendingCount, "场上未展示的同名卡不得另起一次后置触发");
        }

        [Scenario("SCN-BQ081-SHOWN-REAL-DUEL-MILLS-ORIGINAL-TOP")]
        [Scenario("SCN-BQ081-OPTIONAL-DUEL-AFTEREFFECT")]
        public void TestBQ081_仅本次展示者使本方磨一张且展示牌已归库底()
        {
            const string uid = "BQ081_diaolingshifuguai";
            foreach (bool decline in new[] { false, true })
            {
                var game = NewGame();
                var shown = BtFixture.Hand(game, uid);
                var oldTop = game.CardManager.CreateCardInstance(JzWmFixture.Probe("bq081-milled"), 1);
                game.ZoneManager.MoveToDeckTop(oldTop, 1, true);
                var takenForDuel = game.CardManager.CreateCardInstance(JzWmFixture.Probe("bq081-duel-draw"), 1);
                game.ZoneManager.MoveToDeckTop(takenForDuel, 1, true);
                var idle = JzWmFixture.Field(game, shown.PlayerTemplate);
                var gate = TestGateway.InstallAny(game, new PendingGateway { SuspendTriggerOrder = true });
                PlayRealDuel(game, gate, shown, DuelCard(game, 2, SecretDuelRule.Score(shown)));
                var order = gate.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.SelectTriggerOrder, order?.RequestKind);
                Assert.AreEqual(1, order.OptionForced.Count);
                Assert.IsFalse(order.OptionForced[0]);
                if (decline) gate.CancelAt(0);
                else gate.AnswerOrderAt(0, 0);
                JzWmFixture.Settle(game);
                Assert.AreEqual(decline ? CardZone.Deck : CardZone.Graveyard, oldTop.CurrentZone);
                Assert.AreEqual(CardZone.Hand, takenForDuel.CurrentZone);
                Assert.AreEqual(shown, game.TurnManager.GetDeckOf(1).Last());
                Assert.AreEqual(CardZone.AreaZone, idle.CurrentZone);
                Assert.AreEqual(decline ? 0 : 1,
                    game.ZoneManager.GetGraveyardCards(1).Count(c => c == oldTop || c == shown || c == takenForDuel));
            }
        }

        [Scenario("SCN-BQ081-ENTRY-GRAVEYARD-BEFORE-TARGET-AND-MAY-OMIT-ONLY-EMPTY")]
        public void TestBQ081_有墓地角色才可入栈_无附属也确实置底()
        {
            const string uid = "BQ081_diaolingshifuguai";
            foreach (var (hasGrave, hasAttachment) in new[] { (false, true), (true, false), (true, true) })
            {
                var game = NewGame();
                var gate = TestGateway.InstallAny(game, new PendingGateway());
                CardInstance grave = hasGrave ? BtFixture.Grave(game, JzWmFixture.Probe("bq081-grave-character")) : null;
                CardInstance item = null;
                if (hasAttachment)
                {
                    var host = JzWmFixture.Field(game, JzWmFixture.Probe("bq081-attachment-host"));
                    item = BtFixture.Hand(game, "JC019_mierdundezhenmoqiang");
                    Assert.IsTrue(game.TurnManager.PlayCard(1, item.UID, targetCardUid: host.UID), game.TurnManager.LastPlayDenyReason);
                    JzWmFixture.Settle(game);
                    Assert.AreEqual(host, item.AttachedTo);
                }
                var creature = BtFixture.Hand(game, uid);
                BtFixture.Action(game);
                Assert.IsTrue(game.TurnManager.PlayCard(1, creature.UID, targetUid: JzWmFixture.Area(game)), game.TurnManager.LastPlayDenyReason);
                JzWmFixture.Settle(game);
                if (!hasGrave)
                {
                    Assert.AreEqual(0, gate.CountOf(ChoiceRequest.Kind.SelectTarget));
                    Assert.AreEqual(CardZone.AttachedZone, item.CurrentZone);
                    continue;
                }
                if (hasAttachment)
                {
                    var request = gate.PendingRequestAt(0);
                    Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, request?.RequestKind);
                    Assert.IsTrue(request.ForceChoice);
                    gate.AnswerAt(0, item.UID);
                    JzWmFixture.Settle(game);
                    Assert.AreEqual(CardZone.AttachedZone, item.CurrentZone);
                }
                Assert.AreEqual(ChoiceRequest.Kind.SelectZoneCard, gate.PendingRequestAt(0)?.RequestKind);
                gate.AnswerAt(0, grave.UID);
                JzWmFixture.Settle(game);
                Assert.AreEqual(grave, game.TurnManager.GetDeckOf(1).Last());
                if (hasAttachment) Assert.AreEqual(CardZone.Graveyard, item.CurrentZone);
            }
        }
    }
}
