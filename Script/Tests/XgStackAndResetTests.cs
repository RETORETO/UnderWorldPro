using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    public class XgStackAndResetTests : TestRunner
    {
        private static CardInstance ToHand(GameInitializer game, string uid, int player)
        {
            var card = game.CardManager.CreateCardInstance(JzWmFixture.Load("XG", uid), player);
            game.ZoneManager.MoveToHand(card, player);
            return card;
        }

        private static void GiveDeterministicDuelCards(GameInitializer game, int firstCost, int secondCost)
        {
            for (int player = 1; player <= 2; player++)
            {
                foreach (var card in game.TurnManager.GetHandOf(player).ToArray())
                    game.ZoneManager.MoveToGraveyard(card, player);
                foreach (var card in game.TurnManager.GetDeckOf(player).ToArray())
                {
                    game.TurnManager.RemoveCardFromDeckOf(player, card);
                    game.ZoneManager.MoveToGraveyard(card, player);
                }
                var shown = JzWmFixture.Probe($"xg_duel_shown_{player}");
                shown.Cost = player == 1 ? firstCost : secondCost;
                game.TurnManager.ReturnCardToDeck(game.CardManager.CreateCardInstance(shown, player), player, toTop: true);
            }
        }

        [Scenario("SCN-XG004-CHARACTER-TERMINATION-AFTER-DUEL")]
        public void TestXG004_只在己方隐秘领先且角色牌仍为原目标时终止()
        {
            foreach (var (higher, stale) in new[] { (false, false), (true, false), (true, true) })
            {
                var game = BtFixture.Game();
                GiveDeterministicDuelCards(game, 1, 1);
                var character = ToHand(game, "XG029_xiriyinying", 1);
                var reply = ToHand(game, "XG004_zhanduanyinguo", 2);
                foreach (var req in reply.PlayerTemplate.DomainLoyaltyRequirements)
                    for (int n = 0; n < req.Amount; n++) JzWmFixture.Asset(game, 2, CardColor.Gray, req.Domain);
                if (higher) CouncilMarks.Add(game.ZoneManager, game.CardManager, 2, CouncilMarks.Secret);
                string area = JzWmFixture.Area(game);
                Assert.IsTrue(game.TurnManager.PlayCard(1, character.UID, area, freePlay: true));
                game.TurnManager.PriorityPlayerId = 2;
                Assert.IsTrue(game.TurnManager.PlayCard(2, reply.UID, targetCardUid: character.UID, freePlay: true));
                if (stale) character.BumpVersion();

                JzWmFixture.Invoke(game, "ResolveStackTop");
                Assert.AreEqual(CardZone.Graveyard, reply.CurrentZone);
                Assert.IsTrue(game.TurnManager.PeekDeckOf(2, 1).Single().PlayerTemplate.UID == "xg_duel_shown_2",
                    "隐秘对抗始终结算，展示牌回牌库");
                Assert.AreEqual(higher && !stale ? CardZone.Graveyard : CardZone.Stack, character.CurrentZone);
                JzWmFixture.Settle(game);
                if (!higher || stale) Assert.AreEqual(CardZone.AreaZone, character.CurrentZone);
            }
        }

        [Scenario("SCN-XG038-DUEL-WINNER-CHOICE-AND-CONTINUATION")]
        public void TestXG038_对手获胜时奖励归对手且本方隐秘较高仍抓牌()
        {
            var game = BtFixture.Game();
            GiveDeterministicDuelCards(game, 0, 5);
            var extra = game.CardManager.CreateCardInstance(JzWmFixture.Probe("xg038_bonus_draw"), 1);
            game.TurnManager.ReturnCardToDeck(extra, 1, toTop: false);
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 2);
            var cat = ToHand(game, "XG038_mianyinmaogaoxing", 1);
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            Assert.IsTrue(game.TurnManager.PlayCard(1, cat.UID, JzWmFixture.Area(game), freePlay: true));
            JzWmFixture.Invoke(game, "ResolveStackTop");
            JzWmFixture.Invoke(game, "ResolveStackTop");

            var reward = gateway.PendingRequestAt(0);
            Assert.IsNotNull(reward);
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.ForceChoice, reward.RequestKind);
            Assert.AreEqual(2, reward.PlayerId);
            Assert.IsTrue(reward.OptionUids.Contains(SecretDuelRule.OwnSecretOption));
            Assert.IsTrue(reward.OptionUids.Contains(SecretDuelRule.ExposeOpponentOption));
            Assert.AreEqual(CardZone.Deck, extra.CurrentZone, "等待奖励时卡自身的后续抓牌尚未执行");
            gateway.AnswerAt(0, SecretDuelRule.OwnSecretOption);
            JzWmFixture.Settle(game);
            Assert.AreEqual(1, CouncilMarks.CountFor(game.ZoneManager, 2, CouncilMarks.Secret));
            Assert.AreEqual(CardZone.Hand, extra.CurrentZone, "奖励之后本方隐秘仍领先，继续抓牌");
            Assert.IsFalse(game.TurnManager.IsAtomicLocked);
        }

        [Scenario("SCN-XG-NONASSET-REAL-HAND-GATE")]
        public void TestXG_非资产真卡均被建立资产入口拒绝()
        {
            var game = BtFixture.Game();
            BtFixture.Action(game);
            foreach (string uid in new[]
            {
                "XG003_aliadeniedemozhou", "XG004_zhanduanyinguo",
                "XG019_qianghuotanpan", "XG020_jinling", "XG036_baoliudilieren", "XG037_meizhimixieer",
            })
            {
                var card = ToHand(game, uid, 1);
                Assert.IsTrue(game.PlayerManager.HasEstablishAssetCharge(1));
                Assert.IsFalse(game.TurnManager.EstablishAsset(1, card.UID), uid);
                Assert.AreEqual(CardZone.Hand, card.CurrentZone);
                Assert.IsTrue(game.PlayerManager.HasEstablishAssetCharge(1), "被拒绝不扣基础行动次数");
            }
        }

        [Scenario("SCN-XG-EXPOSED-NONASSET-REAL-HAND-GATE")]
        [Scenario("SCN-XG006-NONASSET-ONLY-WHEN-EXPOSED")]
        public void TestXG_暴露条件非资产按本方暴露开关()
        {
            foreach (bool exposed in new[] { false, true })
            {
                var game = BtFixture.Game();
                if (exposed) CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Exposed);
                else CouncilMarks.Add(game.ZoneManager, game.CardManager, 2, CouncilMarks.Exposed);
                foreach (string uid in new[]
                {
                    "XG006_cioushicanpianyiwu", "XG023_abaiduosidewange", "XG034_xuezhongyunsheng", "XG042_lianhuanbaozha",
                    "XG043_anyemimou", "XG048_tielongquanjisaichang",
                })
                {
                    game.PlayerManager.ResetActionCharges(1);
                    BtFixture.Action(game);
                    var card = ToHand(game, uid, 1);
                    Assert.AreEqual(!exposed, game.TurnManager.EstablishAsset(1, card.UID), uid);
                    Assert.AreEqual(exposed ? CardZone.Hand : CardZone.AssetZone, card.CurrentZone);
                }
            }
        }

        [Scenario("SCN-XG015-WATER-FINAL-LAYER-SIX-ICONS")]
        public void TestXG015_水域倍增六类当前图标且防御独立计算()
        {
            var game = BtFixture.Game();
            var areas = game.AreaManager.GetOrderedAreaUids();
            string dry = areas.First(uid => !game.AreaManager.AreaHasSubCategory(uid, "水域"));
            string water = areas.First(uid => uid != dry);
            game.AreaManager.GetAreaInstance(water).Grant("SubCategory", "水域", 1);
            var card = game.CardManager.CreateCardInstance(JzWmFixture.Load("XG", "XG015_wuyonghaiguai"), 1);
            game.ZoneManager.MoveToArea(card, dry, 1); // 真实进场先走混乱
            game.ZoneManager.MoveToArea(card, dry, 1);
            Assert.AreEqual(2, card.CurrentStrength);
            Assert.AreEqual(4, card.CurrentDefense);

            game.ZoneManager.MoveToArea(card, water, 1);
            Assert.AreEqual(4, card.CurrentStrength, "水域中的印刷黑刀翻倍");
            foreach (string attr in new[] { "调查", "战斗", "势力", "先手调查", "先手战斗", "先手势力", "防御" })
                card.Grant("Attribute", attr, 1);
            game.CardManager.AddCounter(card, "黑刀", 1);
            game.CardManager.AddCounter(card, CardInstance.DefenseMarkCounter, 1);
            game.CardManager.AddCounter(card, CardInstance.TraumaMarkCounter, 1);
            Assert.AreEqual(2, card.CurrentInvestigation);
            Assert.AreEqual(8, card.CurrentStrength);
            Assert.AreEqual(2, card.CurrentPower);
            Assert.AreEqual(4, card.FirstStrikeInvestigationTotal);
            Assert.AreEqual(2, card.FirstStrikeStrengthTotal);
            Assert.AreEqual(4, card.FirstStrikePowerTotal);
            Assert.AreEqual(5, card.CurrentDefense, "防御独立计算：印刷4＋授予1＋标志1−创伤1");
            Assert.AreEqual(1, card.IconMarkCount("黑刀"), "翻倍只参与计算");
            Assert.AreEqual(8, JzWmFixture.Count(game, card, "计数:图标:黑刀:自身"));
            Assert.AreEqual(2, JzWmFixture.Count(game, card, "计数:图标:黑刀:自身:印刷"));
            var context = JzWmFixture.Context(game, card);
            var iconTarget = new TargetSpec
            {
                Kind = TargetKind.Character,
                Restrictions = new Godot.Collections.Array<TargetRestriction> { TargetRestriction.HasAbilityIcon },
                Param = "黑刀",
            };
            Assert.IsTrue(TargetValidity.Check(null, card, iconTarget).valid);
            Assert.IsTrue(DeckSearchFilter.Matches("图标:黑刀", card));
            foreach (string defense in new[] { "防御", "防御图标" })
            {
                Assert.IsFalse(IconCountRule.TryParseIconList($"黑刀,{defense}", out _, out string badIcon));
                Assert.AreEqual(defense, badIcon);
                Assert.AreEqual(0, IconCountRule.CountOnCard(card, defense));
                Assert.AreEqual(0, IconCountRule.CountPrintedOnCard(card, defense));
                Assert.AreEqual(EffectValueResolver.ValueEvalResult.Fail,
                    EffectValueResolver.Evaluate($"计数:图标:{defense}:自身", in context, out _, out _));
                Assert.AreEqual(EffectValueResolver.ValueEvalResult.Fail,
                    EffectValueResolver.Evaluate($"计数:图标:{defense}:自身:印刷", in context, out _, out _));
                Assert.IsFalse(DeckSearchFilter.Matches($"图标:黑刀,{defense}", card));
                Assert.IsFalse(DeckSearchFilter.Matches($"!实际图标:{defense}", card));
                iconTarget.Param = $"黑刀,{defense}";
                Assert.IsFalse(TargetValidity.Check(null, card, iconTarget).valid);
            }
            var projection = ZoneManager.ProjectCard(card, CardZone.AreaZone, 1);
            Script.IO.CardTemplateLookup.RegisterTemplate(card.PlayerTemplate);
            var replicaManager = new Script.Net.Godot.NetClientCardManager();
            using var replicaManagerLifetime = new StandaloneNode(replicaManager);
            var replica = replicaManager.RebuildFromRef(projection);
            Assert.IsNotNull(replica);
            Assert.AreEqual(8, IconCountRule.CountOnCard(replica, "黑刀"));
            Assert.AreEqual(4, replica.FirstStrikePowerTotal);
            Assert.AreEqual(5, replica.CurrentDefense);

            var ritual = BtFixture.Hand(game, "JC106_jiushenmiyi");
            foreach (var requirement in ritual.PlayerTemplate.DomainLoyaltyRequirements)
                for (int n = 0; n < requirement.Amount; n++)
                    JzWmFixture.Asset(game, 1, CardColor.Gray, requirement.Domain);
            foreach (var requirement in ritual.PlayerTemplate.ColorLoyaltyRequirements)
                for (int n = 0; n < requirement.Amount; n++) JzWmFixture.Asset(game, 1, requirement.Color);
            BtFixture.Action(game);
            Assert.IsTrue(game.TurnManager.PlayCard(1, ritual.UID, targetCardUid: card.UID, freePlay: true));
            JzWmFixture.Settle(game);
            Assert.AreEqual(14, card.CurrentStrength, "后生效的酒神秘仪读取已翻倍的黑白星");
            Assert.AreEqual(0, card.CurrentPower + card.FirstStrikePowerTotal);
            Assert.IsFalse(DeckSearchFilter.Matches("图标:白星", card), "转走白星后不能退回印刷图标筛选");
            Assert.AreEqual(5, card.CurrentDefense);

            game.ZoneManager.MoveToArea(card, dry, 1);
            Assert.AreEqual(7, card.CurrentStrength, "失去水域倍增后酒神秘仪仍按未倍增的当前值转化");
            Assert.AreEqual(5, card.CurrentDefense);

            var tsunami = ToHand(game, "XG040_haixiao", 1);
            BtFixture.Action(game);
            Assert.IsTrue(game.TurnManager.PlayCard(1, tsunami.UID, dry, freePlay: true));
            JzWmFixture.Settle(game);
            Assert.AreEqual(14, card.CurrentStrength, "地区获授水域后重新激活，倍增读此前的转换结果");
            game.CardManager.MoveCardToGraveyard(tsunami);
            Assert.AreEqual(7, card.CurrentStrength, "地区失去后授的水域时立即停止倍增");
        }

        [Scenario("SCN-XG002-COPY-IS-EFFECT-AFTER-ORIGINAL-TERMINATED")]
        public void TestXG002_原法术被终止仍可独立复制并重选目标()
        {
            var game = BtFixture.Game();
            TestGateway.Install(game);
            JzWmFixture.Field(game, JzWmFixture.Load("XG", "XG002_wuxiadesuofeiya"));
            var firstProbe = JzWmFixture.Probe("xg002_original_target");
            firstProbe.Power = 2;
            var first = JzWmFixture.Field(game, firstProbe, 2);
            var nextProbe = JzWmFixture.Probe("xg002_new_target");
            nextProbe.Power = 3;
            var next = JzWmFixture.Field(game, nextProbe, 2);
            var ritual = BtFixture.Hand(game, "JC106_jiushenmiyi");
            var counter = game.CardManager.CreateCardInstance(JzWmFixture.Load("XQ", "XQ004_mochuxianshi"), 2);
            game.ZoneManager.MoveToHand(counter, 2);
            foreach (var card in new[] { ritual, counter })
            {
                foreach (var requirement in card.PlayerTemplate.ColorLoyaltyRequirements)
                    for (int n = 0; n < requirement.Amount; n++) JzWmFixture.Asset(game, card.OwnerId, requirement.Color);
                foreach (var requirement in card.PlayerTemplate.DomainLoyaltyRequirements)
                    for (int n = 0; n < requirement.Amount; n++)
                        JzWmFixture.Asset(game, card.OwnerId, CardColor.Gray, requirement.Domain);
            }
            BtFixture.Action(game);
            Assert.IsTrue(game.TurnManager.PlayCard(1, ritual.UID, targetCardUid: first.UID, freePlay: true));
            Assert.AreEqual("XG002_2_CopyPlayedSpell", game.StackManager.Top?.EffectDataEffect?.EffectId);

            game.TurnManager.PriorityPlayerId = 2;
            Assert.IsTrue(game.TurnManager.PlayCard(2, counter.UID, targetCardUid: ritual.UID, freePlay: true));
            JzWmFixture.Invoke(game, "ResolveStackTop");
            Assert.AreEqual(CardZone.Graveyard, ritual.CurrentZone);
            Assert.AreEqual(0, first.CurrentStrength);

            var choose = TestGateway.InstallAny(game, new PendingGateway());
            JzWmFixture.Invoke(game, "ResolveStackTop");
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.ForceChoice, choose.PendingRequestAt(0)?.RequestKind);
            Assert.IsTrue(game.TurnManager.IsAtomicLocked);
            Assert.IsTrue(game.StackManager.IsEmpty, "等待重选时尚未生成复制条目");
            Assert.IsTrue(game.StackManager.ToSnapshot().Single().Resolving, "复制能力正在等待选择，堆叠展示仍在");
            choose.AnswerAt(0, EffectEngine.DirectAskYesUid);
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectTarget, choose.PendingRequestAt(0)?.RequestKind);
            Assert.IsTrue(choose.PendingRequestAt(0).OptionUids.Contains(next.UID));
            choose.AnswerAt(0, next.UID);
            Assert.AreEqual(1, game.StackManager.Entries.Count, "只加入一个复制效果");
            var copy = game.StackManager.Top;
            Assert.IsFalse(copy.IsCard, "复制是效果条目，没有堆叠区实体卡");
            Assert.AreEqual(next.UID, copy.TargetCardUid);
            Assert.IsFalse(game.ZoneManager.GetZoneCards(CardZone.Stack, 0).Any(), "复制不会创造实体卡");
            var snapshot = game.StackManager.ToSnapshot().Single();
            Assert.IsFalse(snapshot.IsCard);
            Assert.AreEqual(ritual.PlayerTemplate.UID, snapshot.SourceTemplateUid);
            var secondCounter = game.CardManager.CreateCardInstance(counter.PlayerTemplate, 2);
            game.ZoneManager.MoveToHand(secondCounter, 2);
            game.TurnManager.PriorityPlayerId = 2;
            Assert.IsFalse(game.TurnManager.PlayCard(2, secondCounter.UID, targetCardUid: copy.SourceCardUid, freePlay: true),
                "XQ004 不能以复制效果为目标");
            JzWmFixture.Settle(game);
            Assert.AreEqual(0, first.CurrentStrength);
            Assert.AreEqual(3, next.CurrentStrength);
            Assert.AreEqual(1, game.ZoneManager.GetZoneCards(CardZone.Graveyard, 0)
                .Count(card => card.PlayerTemplate?.UID == ritual.PlayerTemplate.UID));
        }

        [Scenario("SCN-XG007-DEATH-COUNTER-TO-DECK-TOP")]
        public void TestXG007_死亡先入墓且只有死亡时有时间标志才可置顶()
        {
            foreach (var (hasCounter, accept) in new[] { (false, true), (true, false), (true, true) })
            {
                var game = BtFixture.Game();
                var source = JzWmFixture.Field(game, JzWmFixture.Load("XG", "XG007_yuxianqie"));
                JzWmFixture.Settle(game);
                if (hasCounter) game.CardManager.AddCounter(source, "时间标志", 1);
                TestGateway.Install(game, new AutoAnswerGateway { DeclineTriggerOrder = !accept });
                game.CardManager.DestroyInstance(source, 2);
                Assert.AreEqual(CardZone.Graveyard, source.CurrentZone);
                Assert.AreEqual(hasCounter && accept, game.StackManager.Entries.Any(e =>
                    e.EffectDataEffect?.EffectId == "XG007_4_DeathToDeckTop"));
                JzWmFixture.Settle(game);
                Assert.AreEqual(hasCounter && accept ? CardZone.Deck : CardZone.Graveyard, source.CurrentZone);
                if (hasCounter && accept) Assert.AreEqual(source, game.TurnManager.PeekDeckOf(1, 1).Single());
            }
        }

        [Scenario("SCN-XG007-CONDITIONAL-TIME-MARKER")]
        public void TestXG007_进场时只读本方隐秘并给本次进场放标志()
        {
            foreach (bool ownSecret in new[] { false, true })
            {
                var game = BtFixture.Game();
                CouncilMarks.Add(game.ZoneManager, game.CardManager, ownSecret ? 1 : 2, CouncilMarks.Secret);
                var source = JzWmFixture.Field(game, JzWmFixture.Load("XG", "XG007_yuxianqie"));
                JzWmFixture.Settle(game);
                Assert.AreEqual(ownSecret ? 1 : 0, source.Counters.TryGetValue("时间标志", out int count) ? count : 0);
            }
        }

        [Scenario("SCN-XG025-DEATH-SEALS-LOCKED-GRAVE-CARD")]
        public void TestXG025_死亡先入墓并锁定死亡对象与角色宿主()
        {
            foreach (var (hasTarget, moveCorpse) in new[] { (false, false), (true, false), (true, true) })
            {
                var game = BtFixture.Game();
                var source = JzWmFixture.Field(game, JzWmFixture.Load("XG", "XG025_changgui"));
                var host = hasTarget ? JzWmFixture.Field(game, JzWmFixture.Probe("xg025_death_host"), 2) : null;
                CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret);
                TestGateway.Install(game, new AutoAnswerGateway { PreferUid = host?.UID });
                game.CardManager.DestroyInstance(source, 2);
                Assert.AreEqual(CardZone.Graveyard, source.CurrentZone);
                Assert.AreEqual(hasTarget, game.StackManager.Entries.Any(e =>
                    e.EffectDataEffect?.EffectId == "XG025_3_DeathSealSelf" && e.TargetCardUid == host?.UID));
                if (moveCorpse) game.ZoneManager.MoveToHand(source, 1);
                JzWmFixture.Settle(game);
                Assert.AreEqual(moveCorpse ? CardZone.Hand : hasTarget ? CardZone.SealedZone : CardZone.Graveyard, source.CurrentZone);
                if (hasTarget && !moveCorpse) Assert.AreEqual(host, source.SealedBy);
            }
        }

        [Scenario("SCN-XG039-FIRST-QUALIFIED-PLAY-CONSUMES-AT-ZERO")]
        public void TestXG039_免费打出和其他减费降到零均消费两通道首张资格()
        {
            foreach (bool freePlay in new[] { true, false })
            {
                var game = BtFixture.Game();
                JzWmFixture.Field(game, JzWmFixture.Load("XG", "XG039_zhuchanggeshou"));
                var large = BtFixture.Hand(game, "WM006_alansituomanv30");
                foreach (var requirement in large.PlayerTemplate.ColorLoyaltyRequirements)
                    for (int n = 0; n < requirement.Amount; n++) JzWmFixture.Asset(game, 1, requirement.Color);
                if (!freePlay) game.EffectEngine.ApplyCostModification(1, large.PlayerTemplate.Cost, game.TurnManager.TurnCount, "");
                Assert.AreEqual(2, game.EffectEngine.GetCostModification(1, large, large.PlayerTemplate.CardName, costScope: "现身"));
                BtFixture.Action(game);
                int before = game.PlayerManager.GetAvailableMana(1);
                Assert.IsTrue(game.TurnManager.PlayCard(1, large.UID, JzWmFixture.Area(game), freePlay: freePlay));
                Assert.AreEqual(before, game.PlayerManager.GetAvailableMana(1));
                Assert.AreEqual(0, game.EffectEngine.GetCostModification(1, large, large.PlayerTemplate.CardName, costScope: "现身"),
                    "免费或费用为零的合格打出，仍消费与付费现身共用的首次资格");
                JzWmFixture.Settle(game);
            }
        }

        [Scenario("SCN-XG003-PROTECTED-PLAY-STILL-RESPONDABLE")]
        public void TestXG003_允许响应但免于终止且按拥有者置底()
        {
            var game = BtFixture.Game();
            BtFixture.Action(game);
            var spell = ToHand(game, "XG003_aliadeniedemozhou", 1);
            var counters = game.CardManager.CreateCardInstance(
                JzWmFixture.Load("XQ", "XQ004_mochuxianshi"), 2);
            game.ZoneManager.MoveToHand(counters, 2);
            foreach (var requirement in spell.PlayerTemplate.ColorLoyaltyRequirements)
                for (int count = 0; count < requirement.Amount; count++)
                    JzWmFixture.Asset(game, 1, requirement.Color);
            foreach (var requirement in counters.PlayerTemplate.ColorLoyaltyRequirements)
                for (int count = 0; count < requirement.Amount; count++)
                    JzWmFixture.Asset(game, 2, requirement.Color);
            game.PlayerManager.GrantTemporaryMana(1, 5);
            game.PlayerManager.GrantTemporaryMana(2, 5);
            var victimTemplate = JzWmFixture.Probe("xg003_domain_character");
            victimTemplate.MagicDomains.Add(MagicDomain.Mind);
            var victim = JzWmFixture.Field(game, victimTemplate, 2, 0);
            var plain = JzWmFixture.Field(game, JzWmFixture.Probe("xg003_plain_character"), 2, 0);

            Assert.IsFalse(game.TurnManager.PlayCard(1, spell.UID, targetCardUid: plain.UID));
            Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID, targetCardUid: victim.UID));
            Assert.IsFalse(game.TurnManager.IsStackLockedByNonResponsivePlay());
            game.TurnManager.PriorityPlayerId = 2;
            Assert.IsTrue(game.TurnManager.PlayCard(2, counters.UID, targetCardUid: spell.UID));
            JzWmFixture.Settle(game);
            Assert.AreEqual(victim.UID, game.ZoneManager.GetZoneCards(CardZone.Deck, 2).Last().UID);
            Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone);
        }

        [Scenario("SCN-XG008-REAL-TARGET-AREA-COMBAT")]
        public void TestXG008_在目标地区开启真实战斗且不推进回合()
        {
            var game = BtFixture.Game();
            BtFixture.Action(game);
            string area = JzWmFixture.Area(game, 1);
            var spell = ToHand(game, "XG008_shayijinran", 1);
            var attackerTemplate = JzWmFixture.Probe("xg008_attacker");
            attackerTemplate.Strength = 4;
            var attacker = JzWmFixture.Field(game, attackerTemplate, 1, 1);
            var defender = JzWmFixture.Field(game, JzWmFixture.Probe("xg008_defender"), 2, 1);
            var remote = JzWmFixture.Field(game, JzWmFixture.Probe("xg008_remote"), 2);
            var remoteAlly = JzWmFixture.Field(game, JzWmFixture.Probe("xg008_remote_ally"), 1);
            var phase = game.TurnManager.CurrentPhase;

            var gateway = TestGateway.InstallAny(game,
                new XgCombatAllocationGateway { AreaUid = area, TargetUid = defender.UID });
            game.CombatManager.InputGateway = gateway;
            Assert.IsTrue(game.TurnManager.PlayMultiTargetCardAsync(1, spell.UID, freePlay: true).GetAwaiter().GetResult());
            Assert.IsNotNull(gateway.CharacterSlot);
            Assert.IsTrue(gateway.CharacterSlot.SlotOptional);
            Assert.IsTrue(gateway.CharacterSlot.OptionUids.Contains(attacker.UID));
            Assert.IsFalse(gateway.CharacterSlot.OptionUids.Contains(remoteAlly.UID));
            Assert.IsFalse(gateway.CharacterSlot.OptionUids.Contains(defender.UID));
            JzWmFixture.Settle(game);
            var request = gateway.Request;
            Assert.IsNotNull(request, "正式战斗分配经战斗管理器开窗");
            Assert.AreEqual(area, request.AreaUid);
            Assert.IsTrue(request.OptionUids.Contains(defender.UID));
            Assert.IsFalse(request.OptionUids.Contains(remote.UID));
            Assert.AreEqual(phase, game.TurnManager.CurrentPhase);
        }

        [Scenario("SCN-XG008-LOCKED-PARTICIPANT-GRANT")]
        public void TestXG008_预选本方参战角色并只在战斗完毕后授予黑刀()
        {
            foreach (var (lost, exposed, tapped, killed) in new[]
            {
                (false, false, false, false), (true, false, false, false), (false, true, false, false),
                (false, false, true, false), (false, false, false, true),
            })
            {
                var game = BtFixture.Game();
                BtFixture.Action(game);
                var spell = ToHand(game, "XG008_shayijinran", 1);
                string area = JzWmFixture.Area(game, 1);
                var ally = JzWmFixture.Probe("xg008_ally");
                ally.Strength = 1;
                ally.Defense = 3;
                var chosen = JzWmFixture.Field(game, ally, 1, 1);
                var backup = JzWmFixture.Probe("xg008_backup");
                backup.Strength = killed ? 0 : 2;
                var other = JzWmFixture.Field(game, backup, 1, 1);
                var enemy = JzWmFixture.Probe("xg008_enemy");
                enemy.Strength = killed ? 4 : 0;
                var victim = JzWmFixture.Field(game, enemy, 2, 1);
                var combat = new XgCombatAllocationGateway { TargetUid = killed ? chosen.UID : victim.UID };
                game.CombatManager.InputGateway = combat;
                TestGateway.Install(game);
                if (exposed) CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Exposed);
                Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID, area,
                    multiChoices: new[] { TargetChoice.Area(area), TargetChoice.Card(chosen.UID) }, freePlay: true));
                if (lost) chosen.BumpVersion();
                if (tapped) chosen.SetTapped(true);

                JzWmFixture.Settle(game);

                Assert.IsNotNull(combat.Request, "预选目标失效也应执行真实战斗");
                Assert.AreEqual(tapped ? 2 : 3, combat.Request.Amount, "开始战斗时尚未授予黑刀");
                if (killed) Assert.AreEqual(CardZone.Graveyard, chosen.CurrentZone);
                else Assert.AreEqual(lost || exposed || tapped ? 1 : 2, chosen.CurrentStrength,
                    "只有实际参战且仍有效的预选角色在无暴露时获得黑刀");
                Assert.AreEqual(backup.Strength, other.CurrentStrength, "不得改授未预选的本方角色");
            }
        }

        [Scenario("SCN-XG030-OWN-CARD-SEALED-ON-ENEMY-CHARACTER")]
        public void TestXG030_仅将本方牌封在敌方角色上才横置宿主()
        {
            var game = BtFixture.Game();
            BtFixture.Action(game);
            TestGateway.Install(game);
            JzWmFixture.Field(game, JzWmFixture.Load("XG", "XG030_qiaozhipazuohuanxiangdashi"));
            var enemy = JzWmFixture.Field(game, JzWmFixture.Probe("xg030_enemy"), 2);
            var friendly = JzWmFixture.Field(game, JzWmFixture.Probe("xg030_friendly"));
            var ownCard = game.CardManager.CreateCardInstance(JzWmFixture.Probe("xg030_own_sealed"), 1);
            var enemyCard = game.CardManager.CreateCardInstance(JzWmFixture.Probe("xg030_enemy_sealed"), 2);

            Assert.IsTrue(game.TurnManager.SealCard(ownCard, friendly));
            JzWmFixture.Settle(game);
            Assert.IsFalse(friendly.IsTapped);
            Assert.IsTrue(game.TurnManager.SealCard(enemyCard, enemy));
            JzWmFixture.Settle(game);
            Assert.IsFalse(enemy.IsTapped);
            Assert.IsTrue(game.TurnManager.SealCard(ownCard, enemy));
            JzWmFixture.Settle(game);
            Assert.IsTrue(enemy.IsTapped);
        }

        [Scenario("SCN-XG030-FIRST-FINISHED-DUEL-LOCKS-SHOWN-CARD")]
        public void TestXG030_锁定首次隐秘展示牌且晚进场错过机会()
        {
            foreach (var (late, moveShown) in new[] { (false, false), (false, true), (true, false) })
            {
                var game = BtFixture.Game();
                var template = JzWmFixture.Load("XG", "XG030_qiaozhipazuohuanxiangdashi");
                if (!late) JzWmFixture.Field(game, template);
                var host = JzWmFixture.Field(game, JzWmFixture.Probe("xg030_selected_host"));
                TestGateway.Install(game, new AutoAnswerGateway { PreferUid = host.UID });

                (CardInstance ours, CardInstance theirs) Duel()
                {
                    foreach (int player in new[] { 1, 2 })
                        foreach (var hand in game.TurnManager.GetHandOf(player).ToArray()) game.ZoneManager.MoveToGraveyard(hand, player);
                    var ours = game.CardManager.CreateCardInstance(JzWmFixture.Load("WM", "WM005_jiangongshijie"), 1);
                    var theirs = game.CardManager.CreateCardInstance(ours.PlayerTemplate, 2);
                    game.TurnManager.ReturnCardToDeck(ours, 1, toTop: true);
                    game.TurnManager.ReturnCardToDeck(theirs, 2, toTop: true);
                    BtFixture.Action(game);
                    var duel = BtFixture.Hand(game, "WM083_yinmiduikang");
                    Assert.IsTrue(game.TurnManager.PlayCard(1, duel.UID, freePlay: true));
                    JzWmFixture.Invoke(game, "ResolveStackTop");
                    Assert.AreEqual(CardZone.Deck, ours.CurrentZone, "结束后先正常回牌库");
                    Assert.AreEqual(CardZone.Deck, theirs.CurrentZone);
                    return (ours, theirs);
                }

                var shown = Duel();
                const string effectId = "XG030_2_SealFirstDuelCard";
                Assert.AreEqual(!late, game.StackManager.Entries.Any(e => e.EffectDataEffect?.EffectId == effectId));
                if (moveShown) game.ZoneManager.MoveToHand(shown.ours, 1);
                JzWmFixture.Settle(game);
                Assert.AreEqual(late ? CardZone.Deck : moveShown ? CardZone.Hand : CardZone.SealedZone, shown.ours.CurrentZone);
                if (!late && !moveShown) Assert.AreEqual(host, shown.ours.SealedBy);
                Assert.AreEqual(CardZone.Deck, shown.theirs.CurrentZone);

                if (late) JzWmFixture.Field(game, template);
                Duel();
                Assert.IsFalse(game.StackManager.Entries.Any(e => e.EffectDataEffect?.EffectId == effectId));
            }
        }

        [Scenario("SCN-XG042-HOST-MODES-PRODUCTION")]
        public void TestXG042_打出时锁定模式且只消灭所选宿主上的附属()
        {
            foreach (int mode in new[] { 0, 1 })
            {
                var game = BtFixture.Game();
                var council = CouncilMarks.GetCouncil(game.ZoneManager, 2);
                string intact = JzWmFixture.Area(game), destroyed = JzWmFixture.Area(game, 1);
                Assert.IsTrue(game.AreaManager.AddDestroyMark(destroyed));

                var artifact = ToHand(game, "XG005_demositinidemofalifang", 2);
                game.ZoneManager.AttachAndRegister(artifact, council);
                var doomedArea = ToHand(game, "XG044_jielei", 2);
                game.ZoneManager.AttachAndRegister(doomedArea, null, destroyed);
                var intactArea = ToHand(game, "XG044_jielei", 2);
                game.ZoneManager.AttachAndRegister(intactArea, null, intact);

                var spell = ToHand(game, "XG042_lianhuanbaozha", 1);
                foreach (var requirement in spell.PlayerTemplate.ColorLoyaltyRequirements)
                    for (int n = 0; n < requirement.Amount; n++) JzWmFixture.Asset(game, 1, requirement.Color);
                var gateway = TestGateway.Install(game, new AutoAnswerGateway { ModeChoice = mode });
                BtFixture.Action(game);
                Assert.IsTrue(game.TurnManager.PlayModeCardAsync(1, spell.UID, freePlay: true).GetAwaiter().GetResult());
                Assert.AreEqual(2, gateway.LastOf(Script.Net.ChoiceRequest.Kind.SelectEffectMode)?.OptionLabels.Count);
                Assert.AreEqual(mode, game.StackManager.Top.ModeIndex);
                JzWmFixture.Settle(game);
                Assert.AreEqual(mode == 0 ? CardZone.Graveyard : CardZone.AttachedZone, artifact.CurrentZone);
                Assert.AreEqual(mode == 1 ? CardZone.Graveyard : CardZone.AttachedZone, doomedArea.CurrentZone);
                Assert.AreEqual(CardZone.AttachedZone, intactArea.CurrentZone);
            }
        }

        [Scenario("SCN-XG044-AREA-ATTACHMENT-GUARD")]
        public void TestXG044_正常结附目标地区且护卫不授给地区()
        {
            var game = BtFixture.Game();
            BtFixture.Action(game);
            TestGateway.Install(game);
            var barricade = ToHand(game, "XG044_jielei", 1);
            string area = JzWmFixture.Area(game, 1);
            var host = game.AreaManager.GetAreaInstance(area);

            Assert.IsTrue(game.TurnManager.PlayCard(1, barricade.UID, area, freePlay: true));
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AttachedZone, barricade.CurrentZone);
            Assert.AreEqual(area, barricade.ZoneDetailId);
            Assert.AreEqual(2, barricade.GetAttribute("护卫"));
            Assert.AreEqual(0, host.GetAttribute("护卫"));
        }

        [Scenario("SCN-XG044-COMBAT-DAMAGE-AND-LETHAL-ATTACHMENT")]
        public void TestXG044_真实战斗向街垒分配伤害并按印刷防御消灭()
        {
            foreach (int damage in new[] { 1, 2 })
            {
                var game = BtFixture.Game();
                BtFixture.Action(game);
                TestGateway.Install(game);
                var barricade = ToHand(game, "XG044_jielei", 1);
                string area = JzWmFixture.Area(game, 1);
                Assert.IsTrue(game.TurnManager.PlayCard(1, barricade.UID, area, freePlay: true));
                JzWmFixture.Settle(game);
                var enemy = JzWmFixture.Probe("xg044_attacker");
                enemy.Strength = damage;
                JzWmFixture.Field(game, enemy, 2, 1);

                var gateway = new XgCombatAllocationGateway { TargetUid = barricade.UID };
                game.CombatManager.InputGateway = gateway;
                Assert.IsTrue(game.TurnManager.ResolveEffectBattleAsync(area).GetAwaiter().GetResult());
                var request = gateway.Request;
                Assert.IsNotNull(request, "附属街垒有印刷防御，败方没有其他角色时仍能打开战斗分配");
                Assert.AreEqual(2, request.PlayerId);
                Assert.AreEqual(damage, request.Amount);
                Assert.IsTrue(request.OptionUids.Contains(barricade.UID));
                Assert.AreEqual(2, request.GuardAmounts[request.OptionUids.IndexOf(barricade.UID)]);
                Assert.AreEqual(damage == 2 ? CardZone.Graveyard : CardZone.AttachedZone, barricade.CurrentZone);
                if (damage == 1) Assert.AreEqual(1, barricade.Damage);
            }
        }

        private sealed class XgCombatAllocationGateway : Script.Net.IInputGateway
        {
            public string AreaUid;
            public string TargetUid;
            public Script.Net.ChoiceRequest Request;
            public Script.Net.ChoiceRequest CharacterSlot;

            public System.Threading.Tasks.Task<Script.Net.ChoiceResult> RequestChoice(int playerId, Script.Net.ChoiceRequest request)
            {
                var result = new Script.Net.ChoiceResult { RequestId = request.RequestId, Cancelled = true };
                if (request.RequestKind == Script.Net.ChoiceRequest.Kind.CombatStrength)
                {
                    Request = request;
                    result.Cancelled = false;
                    result.SelectedUids.Add(TargetUid);
                    result.SelectedAmounts.Add(request.Amount);
                    result.SelectedTraumaAmounts.Add(0);
                }
                else if (request.RequestKind == Script.Net.ChoiceRequest.Kind.MultiTargetSlot)
                {
                    result.Cancelled = false;
                    if (request.SlotIndex == 0) result.SelectedUid = AreaUid;
                    else CharacterSlot = request;
                }
                else if (request.RequestKind == Script.Net.ChoiceRequest.Kind.ConfirmTargets)
                {
                    result.Cancelled = false;
                    result.Confirmed = true;
                }
                return System.Threading.Tasks.Task.FromResult(result);
            }
        }

        [Scenario("SCN-XG027-GRAVEYARD-PLAY-AT-DEATH-AREA")]
        public void TestXG027_仅敌方死亡入栈并从墓地付费暗藏进入死亡地区()
        {
            var game = BtFixture.Game();
            BtFixture.Action(game);
            TestGateway.Install(game);
            var source = ToHand(game, "XG027_hanlangdeyuanling", 1);
            game.ZoneManager.MoveToGraveyard(source, 1);
            var friendly = JzWmFixture.Field(game, JzWmFixture.Probe("xg027_friendly"));
            var enemy = JzWmFixture.Field(game, JzWmFixture.Probe("xg027_enemy"), 2, 1);
            game.PlayerManager.GrantTemporaryMana(1, 3);
            int mana = game.PlayerManager.GetAvailableMana(1);

            game.CardManager.DestroyInstance(friendly, 2);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Graveyard, source.CurrentZone);
            Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(1));

            game.CardManager.DestroyInstance(enemy, 1);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AreaZone, source.CurrentZone);
            Assert.AreEqual(JzWmFixture.Area(game, 1), source.ZoneDetailId);
            Assert.IsTrue(source.IsCovert);
            Assert.AreEqual(mana - 1, game.PlayerManager.GetAvailableMana(1));
        }

        [Scenario("SCN-XG027-DECLINED-PAYMENT-AND-SOURCE-VERSION")]
        public void TestXG027_拒绝支付不入栈且已付款的失效来源不追回()
        {
            foreach (string action in new[] { "decline", "move", "return" })
            {
                bool accept = action != "decline";
                var game = BtFixture.Game();
                var gateway = TestGateway.InstallAny(game, new AutoAnswerGateway { ForceChoiceFirst = accept });
                var source = ToHand(game, "XG027_hanlangdeyuanling", 1);
                game.ZoneManager.MoveToGraveyard(source, 1);
                var enemy = JzWmFixture.Field(game, JzWmFixture.Probe("xg027_payment_enemy"), 2, 1);
                game.PlayerManager.GrantTemporaryMana(1, 3);
                int mana = game.PlayerManager.GetAvailableMana(1);
                game.CardManager.DestroyInstance(enemy, 1);
                Assert.AreEqual(1, gateway.LastOf(Script.Net.ChoiceRequest.Kind.ForceChoice)?.PlayerId);
                Assert.AreEqual(mana - (accept ? 1 : 0), game.PlayerManager.GetAvailableMana(1));
                Assert.AreEqual(accept, game.StackManager.Entries.Any(e => e.SourceCardUid == source.UID));
                if (accept) game.ZoneManager.MoveToDeckTop(source, 1);
                if (action == "return") game.ZoneManager.MoveToGraveyard(source, 1);
                JzWmFixture.Settle(game);
                Assert.AreEqual(action == "move" ? CardZone.Deck : CardZone.Graveyard, source.CurrentZone);
                Assert.AreEqual(mana - (accept ? 1 : 0), game.PlayerManager.GetAvailableMana(1));
            }
        }

        [Scenario("SCN-XG027-CURSE-PLAY-PAYS-DISCOUNT")]
        public void TestXG027_诅咒实付少一费且离场恢复原费用()
        {
            foreach (bool onField in new[] { true, false })
            {
                var game = BtFixture.Game();
                var spirit = JzWmFixture.Field(game, JzWmFixture.Load("XG", "XG027_hanlangdeyuanling"));
                Assert.IsTrue(DamageRules.IsSpirit(spirit));
                if (!onField) game.ZoneManager.MoveToGraveyard(spirit, 1);
                var target = JzWmFixture.Field(game, JzWmFixture.Probe("xg027_curse_host"), 2);
                var curse = BtFixture.Hand(game, "JC089_duxuezuzhou");
                foreach (var req in curse.PlayerTemplate.DomainLoyaltyRequirements)
                    for (int n = 0; n < req.Amount; n++) JzWmFixture.Asset(game, 1, CardColor.Gray, req.Domain);
                game.PlayerManager.GrantTemporaryMana(1, 5);
                int before = game.PlayerManager.GetAvailableMana(1);
                Assert.IsTrue(game.TurnManager.PlayCard(1, curse.UID, targetCardUid: target.UID));
                Assert.AreEqual(curse.PlayerTemplate.Cost - (onField ? 1 : 0), before - game.PlayerManager.GetAvailableMana(1));
                JzWmFixture.Settle(game);
            }
        }

        [Scenario("SCN-XG040-DESTROY-ATTACHED-AREA-AND-WATER")]
        public void TestXG040_结附后只毁灭该地区且水域在离场时撤销()
        {
            var game = BtFixture.Game();
            BtFixture.Action(game);
            TestGateway.Install(game);
            var tsunami = ToHand(game, "XG040_haixiao", 1);
            string area = game.AreaManager.GetOrderedAreaUids()
                .First(uid => !game.AreaManager.AreaHasSubCategory(uid, "水域"));
            string other = game.AreaManager.GetOrderedAreaUids().First(uid => uid != area);
            var top = game.TurnManager.GetDeckOf(1).First();
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 2);
            Assert.IsTrue(game.TurnManager.PlayCard(1, tsunami.UID, area, freePlay: true));
            JzWmFixture.Settle(game);

            Assert.IsTrue(game.AreaManager.IsAreaDestroyed(area));
            Assert.IsFalse(game.AreaManager.IsAreaDestroyed(other));
            Assert.IsTrue(game.AreaManager.AreaHasSubCategory(area, "水域"));
            Assert.AreEqual(CardZone.Hand, top.CurrentZone);
            game.CardManager.MoveCardToGraveyard(tsunami);
            Assert.IsFalse(game.AreaManager.AreaHasSubCategory(area, "水域"));
        }

        private static void OptionalCovertSlots(int count, bool reveal)
        {
            var game = BtFixture.Game();
            BtFixture.Action(game);
            var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendEffectMode = true });
            var spell = ToHand(game, "XG019_qianghuotanpan", 1);
            var cards = Enumerable.Range(0, count)
                .Select(_ => JzWmFixture.Field(game, JzWmFixture.Load("BH", "BH039_yunhepandeliulanger"), 2, 1))
                .ToArray();
            foreach (var card in cards) card.SetCovert(true);
            int dispatched = 0;
            game.EffectEngine.OnActionDispatched += (effect, verb) =>
            {
                if (effect?.EffectId == "XG019_2_DestroyCovert" && verb == ActionVerb.Destroy) dispatched++;
            };
            var play = game.TurnManager.PlayModeCardAsync(1, spell.UID, freePlay: true);
            gateway.AnswerAt(0, JzWmFixture.Area(game, 1));
            gateway.AnswerModeAt(0, 0);
            foreach (var card in cards) gateway.AnswerAt(0, card.UID);
            Assert.IsTrue(play.IsCompleted && play.GetAwaiter().GetResult(), "可选槽没有候选时应结束选牌");
            var entry = game.StackManager.Entries.Last();
            if (reveal) cards[0].SetCovert(false);
            JzWmFixture.Settle(game);
            for (int i = 0; i < count; i++)
                Assert.AreEqual(reveal && i == 0 ? CardZone.AreaZone : CardZone.Graveyard, cards[i].CurrentZone);
            Assert.AreEqual(reveal ? Script.Net.PublicHistoryOutcome.Incomplete : Script.Net.PublicHistoryOutcome.Succeeded,
                entry.HistoryOutcome, "合法留空不影响已选目标的结算，已选后失效单独记录");
            Assert.AreEqual(count - (reveal ? 1 : 0), dispatched, "空槽或失效槽不得派发消灭");
        }

        [Scenario("SCN-BOT-XG019-0")]
        public void TestXG019_零目标无需消灭() => OptionalCovertSlots(0, false);
        [Scenario("SCN-BOT-XG019-1")]
        public void TestXG019_单目标不向空槽派发() => OptionalCovertSlots(1, false);
        [Scenario("SCN-BOT-XG019-2")]
        public void TestXG019_两个同名实例各消灭一次() => OptionalCovertSlots(2, false);
        [Scenario("SCN-BOT-XG019-3")]
        public void TestXG019_已选目标失效保留另一槽() => OptionalCovertSlots(2, true);

        [Scenario("SCN-XG019-SHARED-AREA-THEN-MODE")]
        public void TestXG019_先选地区再选一项且无暗藏者仍可生成警察()
        {
            var game = BtFixture.Game();
            BtFixture.Action(game);
            var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendEffectMode = true });
            var spell = ToHand(game, "XG019_qianghuotanpan", 1);
            string area = JzWmFixture.Area(game, 1);

            var play = game.TurnManager.PlayModeCardAsync(1, spell.UID, freePlay: true);
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectTarget, gateway.PendingRequestAt(0)?.RequestKind);
            Assert.AreEqual(CardZone.Hand, spell.CurrentZone);
            gateway.AnswerAt(0, area);
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectEffectMode, gateway.PendingRequestAt(0)?.RequestKind);
            gateway.AnswerModeAt(0, 1);
            Assert.IsTrue(play.GetAwaiter().GetResult());
            Assert.AreEqual(1, game.StackManager.Entries.Last().ModePicks.Count);
            JzWmFixture.Settle(game);
            Assert.AreEqual(2, game.ZoneManager.GetZoneCards(CardZone.AreaZone, 0, area)
                .Count(card => card.PlayerTemplate?.UID == "TK003_jingcha"));
        }

        [Scenario("SCN-XG019-CANCEL-MODE-RELEASES-LOCK")]
        public void TestXG019_选地区后取消模式不入栈也不留锁()
        {
            var game = BtFixture.Game();
            var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendEffectMode = true });
            var spell = ToHand(game, "XG019_qianghuotanpan", 1);
            int mana = game.PlayerManager.GetAvailableMana(1);
            var play = game.TurnManager.PlayModeCardAsync(1, spell.UID, freePlay: true);
            gateway.AnswerAt(0, JzWmFixture.Area(game));
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectEffectMode, gateway.PendingRequestAt(0)?.RequestKind);
            Assert.IsTrue(game.TurnManager.IsAtomicLocked);
            gateway.AnswerAt(0, null);
            Assert.IsTrue(play.IsCompleted);
            Assert.IsFalse(play.GetAwaiter().GetResult());
            Assert.IsFalse(game.TurnManager.IsAtomicLocked);
            Assert.IsTrue(game.StackManager.IsEmpty);
            Assert.AreEqual(CardZone.Hand, spell.CurrentZone);
            Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(1));
        }

        [Scenario("SCN-XG019-TWO-EXPOSED-ALL-MODES-LOCK-TARGETS")]
        public void TestXG019_两暴露自动全选且只消灭仍符合同一地区和身份的暗藏者()
        {
            var game = BtFixture.Game();
            BtFixture.Action(game);
            var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendEffectMode = true });
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 2, CouncilMarks.Exposed, 2);
            var spell = ToHand(game, "XG019_qianghuotanpan", 1);
            var first = JzWmFixture.Field(game, JzWmFixture.Probe("xg019_first"), 2, 1);
            var second = JzWmFixture.Field(game, JzWmFixture.Probe("xg019_second"), 2, 1);
            var remote = JzWmFixture.Field(game, JzWmFixture.Probe("xg019_remote"), 2);
            first.SetCovert(true);
            second.SetCovert(true);
            remote.SetCovert(true);
            string area = first.ZoneDetailId;

            var play = game.TurnManager.PlayModeCardAsync(1, spell.UID, freePlay: true);
            gateway.AnswerAt(0, area);
            var target = gateway.PendingRequestAt(0);
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectTarget, target.RequestKind);
            Assert.IsTrue(target.OptionUids.ToHashSet().SetEquals(new[] { first.UID, second.UID }));
            gateway.AnswerAt(0, first.UID);
            Assert.IsTrue(gateway.PendingRequestAt(0).OptionUids.ToHashSet().SetEquals(new[] { second.UID }));
            gateway.AnswerAt(0, second.UID);
            Assert.IsTrue(play.GetAwaiter().GetResult());
            Assert.AreEqual(0, gateway.CountOf(Script.Net.ChoiceRequest.Kind.SelectEffectMode));
            Assert.AreEqual(2, game.StackManager.Entries.Last().ModePicks.Count);
            for (int seat = 1; seat <= 2; seat++)
            {
                var entry = Script.Net.SnapshotFilter.ForPlayer(game.BuildSnapshot(), seat).Stack.Single(s => s.SourceUid == spell.UID);
                Assert.IsTrue(entry.Targets.Any(t => t.AreaUid == area), "两席都收到共用地区箭头引用");
                Assert.IsTrue(entry.Targets.Where(t => !string.IsNullOrEmpty(t.CardUid))
                    .Select(t => t.CardUid).ToHashSet().SetEquals(new[] { first.UID, second.UID }), "两席收到同一组公开目标引用");
            }

            first.SetCovert(false);
            first.SetCovert(true);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AreaZone, first.CurrentZone);
            Assert.AreEqual(CardZone.Graveyard, second.CurrentZone);
            Assert.AreEqual(CardZone.AreaZone, remote.CurrentZone);
            Assert.AreEqual(2, game.ZoneManager.GetZoneCards(CardZone.AreaZone, 0, area)
                .Count(card => card.PlayerTemplate?.UID == "TK003_jingcha"));
        }

        [Scenario("SCN-XG020-CHOSEN-PRINTED-COST-PAYMENT-GATES")]
        public void TestXG020_选数前不封锁且选数后只封敌方印刷费用()
        {
            var game = BtFixture.Game();
            var choices = TestGateway.InstallAny(game, new AutoAnswerGateway { NumberAnswer = 3 });
            BtFixture.Action(game);
            var source = ToHand(game, "XG020_jinling", 1);
            var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            var template = JzWmFixture.Probe("xg020_cost_three");
            template.Cost = 3;
            var target = game.CardManager.CreateCardInstance(template, 2);
            game.ZoneManager.MoveToHand(target, 2);
            game.PlayerManager.GrantTemporaryMana(1, 15);
            game.PlayerManager.GrantTemporaryMana(2, 15);
            foreach (var requirement in source.PlayerTemplate.ColorLoyaltyRequirements)
                for (int count = 0; count < requirement.Amount; count++)
                    JzWmFixture.Asset(game, 1, requirement.Color);

            Assert.IsTrue(game.TurnManager.PlayCard(1, source.UID, targetCardUid: council.UID));
            Assert.IsFalse(game.EffectEngine.IsPlayBlockedByRememberedCost(target, 2));
            JzWmFixture.Settle(game);
            Assert.AreEqual(1, choices.LastOf(Script.Net.ChoiceRequest.Kind.NumberInput)?.PlayerId);
            Assert.AreEqual(3, source.RememberedPrintedCost);
            Assert.AreEqual(3, ZoneManager.ProjectCard(source, CardZone.AttachedZone, -1).RememberedPrintedCost);
            Assert.IsFalse(game.EffectEngine.IsPlayBlockedByRememberedCost(target, 1));

            game.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.ActionSecond;
            game.TurnManager.PriorityPlayerId = 2;
            var area = JzWmFixture.Area(game);
            int manaBefore = game.PlayerManager.GetAvailableMana(2);
            Assert.IsFalse(game.TurnManager.PlayCard(2, target.UID, area));
            Assert.IsTrue(game.TurnManager.LastPlayDenyReason.Contains("禁令"));
            Assert.AreEqual(manaBefore, game.PlayerManager.GetAvailableMana(2));

            game.ZoneManager.MoveToArea(target, area, 2);
            target.SetCovert(true);
            Assert.IsFalse(game.TurnManager.RevealCovert(2, target.UID));
            Assert.IsTrue(target.IsCovert);
            Assert.AreEqual(manaBefore, game.PlayerManager.GetAvailableMana(2));
            game.CardManager.RevealCard(target);
            Assert.IsFalse(target.IsCovert, "效果现身仍可执行");

            game.CardManager.MoveCardToGraveyard(source);
            Assert.IsFalse(game.EffectEngine.IsPlayBlockedByRememberedCost(target, 2));
        }

        [Scenario("SCN-XG009-MAGE-OR-NONHUMAN-PRODUCTION")]
        [Scenario("SCN-XG038-SORCERY-PROTECTION-ONLY")]
        public void TestXG009和XG038_事务目标保护与两条合法分支共用打出和结算判据()
        {
            var game = BtFixture.Game();
            BtFixture.Action(game);
            var nonhuman = JzWmFixture.Field(game, JzWmFixture.Probe("xg009_nonhuman", "机械"), 2);
            var mage = JzWmFixture.Field(game, JzWmFixture.Probe("xg009_human_mage", "人类", "法师"), 2);
            var human = JzWmFixture.Field(game, JzWmFixture.Probe("xg009_plain_human", "人类"), 2);
            TestGateway.Install(game);
            var cat = JzWmFixture.Field(game, JzWmFixture.Load("XG", "XG038_mianyinmaogaoxing"), 2);
            var spell = ToHand(game, "XG009_disiqiansanbaiershicichangshi", 1);
            foreach (var requirement in spell.PlayerTemplate.ColorLoyaltyRequirements)
                for (int count = 0; count < requirement.Amount; count++)
                    JzWmFixture.Asset(game, 1, requirement.Color);
            foreach (var requirement in spell.PlayerTemplate.DomainLoyaltyRequirements)
                for (int count = 0; count < requirement.Amount; count++)
                    JzWmFixture.Asset(game, 1, CardColor.Gray, requirement.Domain);
            game.PlayerManager.GrantTemporaryMana(1, 20);
            Assert.IsFalse(game.TurnManager.PlayCard(1, spell.UID, targetCardUid: human.UID));
            Assert.IsTrue(game.EffectEngine.IsSorceryTargetBlocked(cat));
            Assert.IsFalse(game.TurnManager.PlayCard(1, spell.UID, targetCardUid: cat.UID));

            var attachment = JzWmFixture.Probe("xg038_non_equipment");
            attachment.CategoryFlag = CardCategory.Attachment;
            attachment.TargetRules.Add(TargetRule.Make(TargetKind.Character));
            var curse = game.CardManager.CreateCardInstance(attachment, 1);
            Assert.IsTrue(game.CardManager.IsLegalPlayTarget(curse, cat), "非装备附属仍可以选择它");
            var equipment = JzWmFixture.Probe("xg038_equipment", "装备");
            equipment.CategoryFlag = CardCategory.Attachment;
            equipment.TargetRules.Add(TargetRule.Make(TargetKind.Character));
            var weapon = game.CardManager.CreateCardInstance(equipment, 1);
            Assert.IsFalse(game.CardManager.IsLegalPlayTarget(weapon, cat), "装备仍按独立规则禁止结附");

            JzWmFixture.Settle(game);
            game.TurnManager.PriorityPlayerId = 1;
            Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID, targetCardUid: nonhuman.UID));
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Graveyard, nonhuman.CurrentZone);

            game.TurnManager.PriorityPlayerId = 1;
            var second = ToHand(game, "XG009_disiqiansanbaiershicichangshi", 1);
            Assert.IsTrue(game.TurnManager.PlayCard(1, second.UID, targetCardUid: mage.UID));
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Graveyard, mage.CurrentZone);
            Assert.AreEqual(CardZone.AreaZone, cat.CurrentZone);
        }

        [Scenario("SCN-XG022-SECRET-SLOW-ENTRY")]
        public void TestXG022_有隐秘时进场不因迟缓横置()
        {
            var game = BtFixture.Game();
            var template = JzWmFixture.Load("XG", "XG022_matutapadukeni");
            var before = JzWmFixture.Field(game, template);
            Assert.IsTrue(before.IsTapped);
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 1);
            var after = JzWmFixture.Field(game, template, area: 1);
            Assert.IsFalse(after.IsTapped);
            Assert.IsFalse(after.HasActiveKeyword("迟缓"));
            var enemy = JzWmFixture.Field(game, template, 2);
            Assert.IsTrue(enemy.IsTapped, "对手没有隐秘，仍按迟缓入场");
        }

        [Scenario("SCN-XG005-SEARCH-DEMOSTINI-BY-IDENTITY")]
        public void TestXG005_检索带头衔的德莫斯提尼且排除名称相似牌()
        {
            var game = BtFixture.Game();
            BtFixture.Action(game);
            var gateway = TestGateway.InstallAny(game, new AutoAnswerGateway());
            var real = game.CardManager.CreateCardInstance(JzWmFixture.Load("JC", "JC011_demositinidamofashi"), 1);
            var decoy = game.CardManager.CreateCardInstance(JzWmFixture.Probe("德莫斯提尼的助手"), 1);
            game.TurnManager.ReturnCardToDeck(real, 1, toTop: true);
            game.TurnManager.ReturnCardToDeck(decoy, 1, toTop: true);
            var artifact = ToHand(game, "XG005_demositinidemofalifang", 1);
            var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            Assert.IsTrue(game.TurnManager.PlayCard(1, artifact.UID, targetCardUid: council.UID, freePlay: true));
            JzWmFixture.Settle(game);
            var request = gateway.LastOf(Script.Net.ChoiceRequest.Kind.SelectDeckCard);
            Assert.IsNotNull(request);
            Assert.IsTrue(request.OptionUids.Contains(real.UID));
            Assert.IsFalse(request.OptionUids.Contains(decoy.UID));
            Assert.AreEqual(CardZone.Hand, real.CurrentZone);
            Assert.AreEqual(CardZone.Deck, decoy.CurrentZone);
        }

        [Scenario("SCN-XG005-RESET-STEP-ASSETS-BEFORE-TAX")]
        public void TestXG005_重置步骤先恢复资产且仅向敌方角色控制者收费()
        {
            foreach (bool accept in new[] { false, true })
            {
                var game = BtFixture.Game();
                TestGateway.Install(game);
                PlayResetTax(game);
                var gateway = TestGateway.InstallAny(game, new PendingGateway());
                JzWmFixture.Asset(game, 2, CardColor.Gray);
                var assets = game.ZoneManager.GetZoneCards(CardZone.AssetZone, 2).ToArray();
                var enemy = JzWmFixture.Field(game, JzWmFixture.Probe("xg005_enemy"), 2);
                var ally = JzWmFixture.Field(game, JzWmFixture.Probe("xg005_ally"), 1);
                foreach (var asset in assets) asset.SetTapped(true);
                enemy.SetTapped(true);
                ally.SetTapped(true);
                game.TurnManager.NextTurn();

                var prompt = gateway.PendingRequestAt(0);
                Assert.IsNotNull(prompt, "资产恢复后足够支付，应向敌方角色控制者询问");
                Assert.AreEqual(2, prompt.PlayerId);
                Assert.AreEqual(1, gateway.CountOf(Script.Net.ChoiceRequest.Kind.ForceChoice));
                Assert.IsTrue(game.TurnManager.IsAtomicLocked);
                Assert.AreEqual(TurnManager.TurnPhase.StartReset, game.TurnManager.CurrentPhase);
                Assert.AreEqual(0, assets.Count(asset => asset.IsTapped), "等待回包期间资产已恢复");
                Assert.IsTrue(enemy.IsTapped, "支付前不提前重置角色");
                gateway.AnswerAt(0, accept ? EffectEngine.DirectAskYesUid : EffectEngine.DirectAskNoUid);
                Assert.AreEqual(!accept, enemy.IsTapped);
                Assert.AreEqual(accept ? 1 : 0, assets.Count(asset => asset.IsTapped));
                Assert.IsFalse(ally.IsTapped);
                Assert.IsFalse(game.TurnManager.IsAtomicLocked);
            }
        }

        [Scenario("SCN-XG005-EFFECT-RESET-PAYS-AT-EXECUTION")]
        public void TestXG005_效果只在实际重置时向被重置者的控制者收费()
        {
            foreach (var (tapAfterStack, accept) in new[] { (false, true), (true, false), (true, true) })
            {
                var game = BtFixture.Game();
                var gateway = TestGateway.Install(game, new AutoAnswerGateway { ModeChoice = 1, ForceChoiceFirst = accept });
                PlayResetTax(game);
                var senator = JzWmFixture.Field(game, JzWmFixture.Load("XQ", "XQ022_zhouyiyuanbeilunxiensi"), 2);
                var ability = senator.EffectiveEffects.Single(e => e.EffectId == "XQ022_2_TapOrUntapSelfBothSides");
                game.PlayerManager.GrantTemporaryMana(1, 2);
                game.PlayerManager.GrantTemporaryMana(2, 1);
                int payerMana = game.PlayerManager.GetAvailableMana(2);
                Assert.IsTrue(game.TurnManager.ActivateAbilityWithChoicesAsync(1, senator.UID, ability.EffectId, null, -1)
                    .GetAwaiter().GetResult());
                Assert.AreEqual(1, game.StackManager.Top?.ModeIndex ?? -1);
                Assert.AreEqual(0, gateway.CountOf(Script.Net.ChoiceRequest.Kind.ForceChoice));
                Assert.AreEqual(payerMana, game.PlayerManager.GetAvailableMana(2));
                if (tapAfterStack) senator.SetTapped(true);
                JzWmFixture.Settle(game);

                var prompt = gateway.LastOf(Script.Net.ChoiceRequest.Kind.ForceChoice);
                Assert.AreEqual(tapAfterStack, prompt != null);
                if (tapAfterStack) Assert.AreEqual(2, prompt.PlayerId);
                Assert.AreEqual(tapAfterStack && !accept, senator.IsTapped);
                Assert.AreEqual(payerMana - (tapAfterStack && accept ? 1 : 0), game.PlayerManager.GetAvailableMana(2));
                Assert.IsTrue(game.StackManager.IsEmpty);
            }
        }

        private static void PlayResetTax(GameInitializer game)
        {
            BtFixture.Action(game);
            var source = ToHand(game, "XG005_demositinidemofalifang", 1);
            var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            Assert.IsTrue(game.TurnManager.PlayCard(1, source.UID, targetCardUid: council.UID, freePlay: true));
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AttachedZone, source.CurrentZone);
            BtFixture.Action(game);
        }

        [Scenario("SCN-XG001-ATTACHED-SPELL-DRAWS")]
        [Scenario("SCN-XG002-ATTACHED-SPELL-NOT-COPIED")]
        [Scenario("SCN-XG006-ATTACHED-SPELL-DISCOUNT")]
        public void Test恫吓之瞳_法术附属享受同领域减费并触发抓牌但不复制()
        {
            var game = BtFixture.Game();
            TestGateway.InstallAny(game, new AutoAnswerGateway { PreferUid = nameof(MagicDomain.Mind) });
            var silver = JzWmFixture.Field(game, JzWmFixture.Load("XG", "XG001_yinyaotanqiuzhe"));
            var sophia = JzWmFixture.Field(game, JzWmFixture.Load("XG", "XG002_wuxiadesuofeiya"));
            var artifact = ToHand(game, "XG006_cioushicanpianyiwu", 1);
            game.ZoneManager.AttachAndRegister(artifact, CouncilMarks.GetCouncil(game.ZoneManager, 1));
            JzWmFixture.Settle(game);
            Assert.AreEqual(MagicDomain.Mind, artifact.RememberedMagicDomain);
            var spell = BtFixture.Hand(game, "BQ039_donghezhitong");
            var top = game.TurnManager.PeekDeckOf(1, 1).Single();
            BtFixture.Action(game);
            int mana = game.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID, targetCardUid: silver.UID));
            Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(1), "心灵法术附属由 1 费减为 0");
            BtFixture.AssertStacked(game, silver);
            Assert.IsFalse(game.StackManager.Entries.Any(entry => entry.SourceCardUid == sophia.UID));
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Hand, top.CurrentZone);
            Assert.AreEqual(silver, spell.AttachedTo);
        }

        [Scenario("SCN-XG006-SELECTED-DOMAIN-PLAY-DISCOUNT")]
        public void TestXG006_真实结附与选领域只减合格法术费用()
        {
            var game = BtFixture.Game();
            var gateway = TestGateway.InstallAny(game, new AutoAnswerGateway { PreferUid = nameof(MagicDomain.Mind) });
            BtFixture.Action(game);
            var artifact = ToHand(game, "XG006_cioushicanpianyiwu", 1);
            var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            foreach (var requirement in artifact.PlayerTemplate.ColorLoyaltyRequirements)
                for (int count = 0; count < requirement.Amount; count++)
                    JzWmFixture.Asset(game, 1, requirement.Color);
            foreach (var requirement in artifact.PlayerTemplate.DomainLoyaltyRequirements)
                for (int count = 0; count < requirement.Amount; count++)
                    JzWmFixture.Asset(game, 1, CardColor.Gray, requirement.Domain);
            game.PlayerManager.GrantTemporaryMana(1, 20);

            var match = ToHand(game, "XG032_beilandannadefuchu", 1);
            var wrongDomain = ToHand(game, "XG009_disiqiansanbaiershicichangshi", 1);
            int Quote(CardInstance card, string channel = "打出")
                => game.EffectEngine.GetCostModification(1, card, card.PlayerTemplate.CardName, "", channel);

            Assert.IsTrue(game.TurnManager.PlayCard(1, artifact.UID, targetCardUid: council.UID));
            Assert.AreEqual(0, Quote(match));
            JzWmFixture.Settle(game);
            Assert.AreEqual(1, gateway.LastOf(Script.Net.ChoiceRequest.Kind.ForceChoice)?.PlayerId);
            Assert.AreEqual(MagicDomain.Mind, artifact.RememberedMagicDomain);
            Assert.AreEqual(MagicDomain.Mind, ZoneManager.ProjectCard(artifact, CardZone.AttachedZone, -1).RememberedMagicDomain);
            Assert.AreEqual(1, Quote(match));
            Assert.AreEqual(0, Quote(wrongDomain));
            Assert.AreEqual(0, Quote(match, "现身"));
            var snapshot = game.EffectEngine.GetActiveCostMods().Single(mod => mod.FilterText.Contains("领域:Mind"));
            bool ClientMatches(CardInstance card) => CostModFilter.Matches(snapshot.FilterText, card,
                card.PlayerTemplate.CardName, card.PlayerTemplate.Organization);
            Assert.IsTrue(ClientMatches(match), "客户端应能识别快照中的心灵领域减费");
            Assert.IsFalse(ClientMatches(wrongDomain), "客户端不得减免其他领域法术");
            artifact.SetTapped(true);
            Assert.AreEqual(0, Quote(match));
            artifact.SetTapped(false);
            Assert.AreEqual(1, Quote(match));
            game.CardManager.MoveCardToGraveyard(artifact);
            Assert.IsTrue(artifact.RememberedMagicDomain == null);
            Assert.AreEqual(0, Quote(match));
        }

        [Scenario("SCN-XG023-BARRIER-PLAYER-AND-GRAVEYARD")]
        public void TestXG023_响应后保护玩家和结算时墓地牌()
        {
            var game = BtFixture.Game();
            BtFixture.Action(game);
            TestGateway.Install(game);
            var opponentSpell = ToHand(game, "XG043_anyemimou", 2);
            var reply = ToHand(game, "XG023_abaiduosidewange", 1);
            var protectedCard = game.CardManager.CreateCardInstance(JzWmFixture.Probe("xg023_in_grave"), 1);
            game.CardManager.MoveCardToGraveyard(protectedCard);

            game.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.ActionSecond;
            game.TurnManager.PriorityPlayerId = 2;
            Assert.IsTrue(game.TurnManager.PlayCard(2, opponentSpell.UID, targetPlayerId: 1, freePlay: true));
            game.TurnManager.PriorityPlayerId = 1;
            Assert.IsTrue(game.TurnManager.PlayCard(1, reply.UID, freePlay: true));
            JzWmFixture.Invoke(game, "ResolveStackTop");
            Assert.IsTrue(game.EffectEngine.HasPlayerTargetBarrier(1));
            Assert.IsTrue(TargetValidity.IsBarrierBlocking(protectedCard, 2));
            Assert.IsFalse(TargetValidity.IsBarrierBlocking(protectedCard, 1));
            Assert.IsFalse(PlayerTargetPool.Collect(new TargetSpec { Kind = TargetKind.Player }, 2, game.PlayerManager).Contains(1));
            var lateCard = game.CardManager.CreateCardInstance(JzWmFixture.Probe("xg023_later_grave"), 1);
            game.CardManager.MoveCardToGraveyard(lateCard);
            Assert.IsFalse(TargetValidity.IsBarrierBlocking(lateCard, 2), "只授予结算时墓地里的牌");

            var held = game.CardManager.CreateCardInstance(JzWmFixture.Probe("xg023_retain_hand"), 1);
            game.ZoneManager.MoveToHand(held, 1);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Hand, held.CurrentZone, "取得屏障前已入栈的敌方指定效果应丢失目标");
        }

        [Scenario("SCN-XG023-GRAVEYARD-TARGET-ADMISSION-AND-EXPIRY")]
        public void TestXG023_真实葬礼在入栈和结算均复检墓地屏障且到期恢复()
        {
            var game = BtFixture.Game();
            TestGateway.Install(game);
            var reply = ToHand(game, "XG023_abaiduosidewange", 1);
            var funeral = game.CardManager.CreateCardInstance(JzWmFixture.Load("XQ", "XQ049_zangli"), 2);
            var lateFuneral = game.CardManager.CreateCardInstance(funeral.PlayerTemplate, 2);
            game.ZoneManager.MoveToHand(funeral, 2);
            game.ZoneManager.MoveToHand(lateFuneral, 2);
            foreach (var req in funeral.PlayerTemplate.ColorLoyaltyRequirements)
                for (int i = 0; i < req.Amount; i++) JzWmFixture.Asset(game, 2, req.Color);
            foreach (var req in funeral.PlayerTemplate.DomainLoyaltyRequirements)
                for (int i = 0; i < req.Amount; i++) JzWmFixture.Asset(game, 2, CardColor.Gray, req.Domain);
            var early = game.CardManager.CreateCardInstance(JzWmFixture.Probe("xg023_early_grave"), 1);
            var late = game.CardManager.CreateCardInstance(JzWmFixture.Probe("xg023_late_grave"), 1);
            game.CardManager.MoveCardToGraveyard(early);
            BtFixture.Action(game);
            game.TurnManager.PriorityPlayerId = 2;
            Assert.IsTrue(game.TurnManager.PlayCard(2, funeral.UID, targetCardUid: early.UID, freePlay: true));
            game.TurnManager.PriorityPlayerId = 1;
            Assert.IsTrue(game.TurnManager.PlayCard(1, reply.UID, freePlay: true));
            JzWmFixture.Invoke(game, "ResolveStackTop");
            Assert.IsTrue(game.EffectEngine.HasPlayerTargetBarrier(1));
            int enemyHand = game.TurnManager.GetHandOf(2).Count;
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Graveyard, early.CurrentZone);
            Assert.AreEqual(enemyHand, game.TurnManager.GetHandOf(2).Count, "目标失效时葬礼不能抓牌");

            game.CardManager.MoveCardToGraveyard(late);
            game.TurnManager.PriorityPlayerId = 2;
            Assert.IsFalse(game.TurnManager.PlayCard(2, lateFuneral.UID, targetCardUid: early.UID, freePlay: true));
            Assert.AreEqual(CardZone.Hand, lateFuneral.CurrentZone);
            Assert.IsTrue(game.TurnManager.PlayCard(2, lateFuneral.UID, targetCardUid: late.UID, freePlay: true));
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Deck, late.CurrentZone);
            game.TurnManager.EnterPhase(TurnManager.TurnPhase.EndRecover);
            Assert.IsFalse(game.EffectEngine.HasPlayerTargetBarrier(1));
            Assert.IsFalse(TargetValidity.IsBarrierBlocking(early, 2));
            game.ZoneManager.MoveToHand(lateFuneral, 2);
            BtFixture.Action(game);
            game.TurnManager.PriorityPlayerId = 2;
            Assert.IsTrue(game.TurnManager.PlayCard(2, lateFuneral.UID, targetCardUid: early.UID, freePlay: true));
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Deck, early.CurrentZone);
        }

        [Scenario("SCN-XG024-HOST-ABILITY-SUPPRESSION-AND-RESTORE")]
        public void TestXG024_叠加压制可以恢复原宿主且保留印刷领域()
        {
            var game = BtFixture.Game();
            BtFixture.Action(game);
            TestGateway.Install(game);
            var vampire = JzWmFixture.Field(game, JzWmFixture.Probe("xg024_vampire", "吸血鬼"));
            var attachment = ToHand(game, "XG012_shouxingbianhua", 1);
            var first = ToHand(game, "XG024_jijingdeshangu", 1);
            var second = ToHand(game, "XG024_jijingdeshangu", 1);
            var printedDomains = attachment.MagicDomains.ToArray();

            void PlayAttached(CardInstance source, CardInstance target)
            {
                game.TurnManager.PriorityPlayerId = 1;
                Assert.IsTrue(game.TurnManager.PlayCard(1, source.UID, targetCardUid: target.UID, freePlay: true));
                JzWmFixture.Settle(game);
                Assert.AreEqual(target, source.AttachedTo);
            }

            PlayAttached(attachment, vampire);
            Assert.IsTrue(vampire.HasSubCategory("蝙蝠"));
            PlayAttached(first, attachment);
            Assert.IsTrue(game.EffectEngine.IsTextBlank(attachment));
            Assert.IsFalse(vampire.HasSubCategory("蝙蝠"), "宿主的持续授予已撤销");
            Assert.IsTrue(attachment.MagicDomains.SequenceEqual(printedDomains), "宿主魔法领域保留");
            PlayAttached(second, first);
            Assert.IsTrue(game.EffectEngine.IsTextBlank(first));
            Assert.IsFalse(game.EffectEngine.IsTextBlank(attachment));
            Assert.IsTrue(vampire.HasSubCategory("蝙蝠"), "旧压制源失活后，原宿主恢复");
            game.CardManager.MoveCardToGraveyard(second);
            Assert.IsTrue(game.EffectEngine.IsTextBlank(attachment), "上层压制离场，第一张恢复生效");
        }

        [Scenario("SCN-XG024-BLANKED-HOST-NEW-AND-QUEUED-ABILITIES")]
        public void TestXG024_新行动和新触发被压制而已入栈能力继续结算()
        {
            var game = BtFixture.Game();
            TestGateway.Install(game);
            var facility = ToHand(game, "XG028_weijinpinlinshishourongsuo", 1);
            var first = game.CardManager.CreateCardInstance(JzWmFixture.Probe("xg024_first_grave"), 1);
            var second = game.CardManager.CreateCardInstance(JzWmFixture.Probe("xg024_second_grave"), 1);
            game.CardManager.MoveCardToGraveyard(first);
            BtFixture.Action(game);
            Assert.IsTrue(game.TurnManager.PlayCard(1, facility.UID, JzWmFixture.Area(game), freePlay: true));
            JzWmFixture.Settle(game);
            const string ability = "XG028_2_ReturnCharacterAndUntap";
            bool Activate() => game.TurnManager.ActivateAbilityWithChoicesAsync(1, facility.UID, ability, null, -1)
                .GetAwaiter().GetResult();
            BtFixture.Action(game);
            game.PlayerManager.GrantTemporaryMana(1, 5);
            Assert.IsTrue(Activate());
            var silence = ToHand(game, "XG024_jijingdeshangu", 2);
            game.ZoneManager.AttachAndRegister(silence, facility);
            Assert.IsTrue(game.EffectEngine.IsTextBlank(facility));
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Hand, first.CurrentZone, "已经入栈的行动保留");

            game.CardManager.MoveCardToGraveyard(second);
            facility.SetTapped(false);
            BtFixture.Action(game);
            int mana = game.PlayerManager.GetAvailableMana(1);
            Assert.IsFalse(Activate(), "压制期间不能发动新行动");
            Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(1));
            var top = game.TurnManager.PeekDeckOf(1, 1).Single();
            game.TurnManager.EnterPhase(TurnManager.TurnPhase.StartPrepare);
            Assert.IsFalse(game.StackManager.Entries.Any(e => e.EffectDataEffect?.EffectId == "XG028_1_MillDuringPreparation"));
            Assert.AreEqual(CardZone.Deck, top.CurrentZone);

            game.CardManager.MoveCardToGraveyard(silence);
            game.TurnManager.EnterPhase(TurnManager.TurnPhase.StartPrepare);
            Assert.IsTrue(game.StackManager.Entries.Any(e => e.EffectDataEffect?.EffectId == "XG028_1_MillDuringPreparation"));
            game.ZoneManager.AttachAndRegister(silence, facility);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Graveyard, top.CurrentZone, "已入栈的准备触发仍磨牌");
        }

        [Scenario("SCN-XG024-ENTER-DRAW-OWN-SECRET")]
        [Scenario("SCN-XG024-ENTER-LOCKS-SECRET")]
        public void TestXG024_只有本方隐秘允许进场触发抓牌()
        {
            foreach (int secretSeat in new[] { 1, 2 })
            {
                var game = BtFixture.Game();
                TestGateway.Install(game);
                var host = ToHand(game, "XG028_weijinpinlinshishourongsuo", 1);
                game.ZoneManager.AttachAndRegister(host, null, JzWmFixture.Area(game));
                var source = ToHand(game, "XG024_jijingdeshangu", 1);
                CouncilMarks.Add(game.ZoneManager, game.CardManager, secretSeat, CouncilMarks.Secret);
                var top = game.TurnManager.PeekDeckOf(1, 1).Single();
                BtFixture.Action(game);
                Assert.IsTrue(game.TurnManager.PlayCard(1, source.UID, targetCardUid: host.UID, freePlay: true));
                JzWmFixture.Invoke(game, "ResolveStackTop");
                Assert.AreEqual(secretSeat == 1, game.StackManager.Entries.Any(entry =>
                    entry.EffectDataEffect?.EffectId == "XG024_2_DrawIfSecret"));
                CouncilMarks.Remove(game.ZoneManager, game.CardManager, secretSeat, CouncilMarks.Secret);
                JzWmFixture.Settle(game);
                Assert.AreEqual(host, source.AttachedTo);
                Assert.AreEqual(secretSeat == 1 ? CardZone.Hand : CardZone.Deck, top.CurrentZone);
            }
        }

        [Scenario("SCN-XG025-SEALED-SOURCE-ADJACENT-ORIGIN")]
        [Scenario("SCN-XG025-TURN-INSTANCE-LIMIT", "TURN_INSTANCE_LIMIT")]
        public void TestXG025_封印于角色可发动且结算依发动时地区()
        {
            var game = BtFixture.Game();
            BtFixture.Action(game);
            var gateway = TestGateway.InstallAny(game, new AutoAnswerGateway());
            var source = ToHand(game, "XG025_changgui", 1);
            var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            var host = JzWmFixture.Field(game, JzWmFixture.Probe("xg025_host"));
            var local = JzWmFixture.Field(game, JzWmFixture.Probe("xg025_wrong_district"), 2);
            var adjacent = JzWmFixture.Field(game, JzWmFixture.Probe("xg025_adjacent"), 2, 1);
            var ally = JzWmFixture.Field(game, JzWmFixture.Probe("xg025_adjacent_ally"), 1, 1);
            const string abilityId = "XG025_2_MoveAdjacentEnemy";
            game.PlayerManager.GrantTemporaryMana(1, 5);
            var ability = source.PlayerTemplate.EffectDataList.First(effect => effect.EffectId == abilityId);
            Assert.IsTrue(game.TurnManager.SealCard(source, council));
            Assert.IsFalse(ActivateEligibility.CanActivateEffect(source, ability, game.TurnManager, game.PlayerManager, game.CardManager));
            Assert.IsTrue(game.TurnManager.SealCard(source, host));
            var view = LegalityProjection.Build(game.CardManager, game.PlayerManager, game.TurnManager, game.ZoneManager, 1);
            Assert.IsTrue(view.ActivatableUids.Contains(source.UID));

            Assert.IsFalse(ActivateEligibility.IsLegalActivateTarget(source, ability, local, game.CardManager));
            Assert.IsFalse(ActivateEligibility.IsLegalActivateTarget(source, ability, ally, game.CardManager));
            Assert.IsTrue(ActivateEligibility.IsLegalActivateTarget(source, ability, adjacent, game.CardManager));
            int before = game.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(game.TurnManager.ActivateAbilityWithChoicesAsync(1, source.UID, abilityId, null, -1).GetAwaiter().GetResult());
            Assert.AreEqual(before - 1, game.PlayerManager.GetAvailableMana(1));
            var choice = gateway.LastOf(Script.Net.ChoiceRequest.Kind.SelectTarget);
            Assert.IsTrue(choice.OptionUids.ToHashSet().SetEquals(new[] { adjacent.UID }));
            string origin = host.ZoneDetailId;
            Assert.AreEqual(origin, game.StackManager.Entries.Last().SourceZoneDetailSnapshot);
            game.ZoneManager.MoveToArea(host, adjacent.ZoneDetailId, 1);
            JzWmFixture.Settle(game);
            Assert.AreEqual(origin, adjacent.ZoneDetailId);
            Assert.AreEqual(CardZone.SealedZone, source.CurrentZone);
            Assert.IsTrue(source.IsAbilityLimitReached(abilityId, 1));
            BtFixture.Action(game);
            Assert.IsTrue(ActivateEligibility.IsLegalActivateTarget(source, ability, adjacent, game.CardManager));
            Assert.IsFalse(game.TurnManager.ActivateAbilityWithChoicesAsync(1, source.UID, abilityId, null, -1)
                .GetAwaiter().GetResult(), "合法目标仍在，同回合相同版本也只能发动一次");

            int version = source.VersionId;
            game.ZoneManager.MoveToHand(source, 1);
            Assert.IsTrue(game.TurnManager.SealCard(source, host));
            Assert.IsTrue(source.VersionId > version, "真实换区重新封印形成新的版本");
            Assert.IsTrue(game.TurnManager.ActivateAbilityWithChoicesAsync(1, source.UID, abilityId, null, -1).GetAwaiter().GetResult());
            JzWmFixture.Settle(game);
            game.ZoneManager.MoveToArea(adjacent, origin, 2);

            game.TurnManager.NextTurn();
            BtFixture.Action(game);
            Assert.IsTrue(game.TurnManager.ActivateAbilityWithChoicesAsync(1, source.UID, abilityId, null, -1)
                .GetAwaiter().GetResult(), "下一回合原版本刷新次数");
            JzWmFixture.Settle(game);
        }

        [Scenario("SCN-XG031-ICON-DISCOUNT-PAID-BOTH-CHANNELS")]
        public void TestXG031_正面打出及付费现身均按敌方当前眼图标角色实付()
        {
            foreach (bool reveal in new[] { false, true })
            {
                var game = BtFixture.Game();
                TestGateway.Install(game);
                var doubleEye = JzWmFixture.Probe("xg031_two_icons");
                doubleEye.Investigation = 1;
                doubleEye.FirstStrikeInvestigation = 1;
                JzWmFixture.Field(game, doubleEye, 2);
                JzWmFixture.Field(game, doubleEye, 1);

                var markerOnly = JzWmFixture.Field(game, JzWmFixture.Probe("xg031_current_only"), 2);
                game.CardManager.AddCounter(markerOnly, "白眼", 1);
                var lostEye = JzWmFixture.Probe("xg031_suppressed");
                lostEye.Investigation = 1;
                JzWmFixture.Field(game, lostEye, 2).SetIconLoss("调查", true);

                string area = JzWmFixture.Area(game, 1);
                game.AreaManager.AddPowerMark(area, 2, 1);
                var roadGod = game.CardManager.CreateCardInstance(JzWmFixture.Load("JZ", "JZ073_daozushen"), 2);
                game.ZoneManager.AttachAndRegister(roadGod, null, area);
                Assert.IsTrue(CardManager.IsFaceUpAreaCharacter(roadGod), "附属区的道祖神是敌方正面角色");
                Assert.AreEqual(CardZone.AttachedZone, roadGod.CurrentZone);

                var card = ToHand(game, "XG031_mizhicuimilakuiya", 1);
                foreach (var requirement in card.PlayerTemplate.ColorLoyaltyRequirements)
                    for (int n = 0; n < requirement.Amount; n++) JzWmFixture.Asset(game, 1, requirement.Color);
                BtFixture.Action(game);
                if (reveal)
                {
                    card.SetCovert(true);
                    game.ZoneManager.MoveToArea(card, JzWmFixture.Area(game), 1);
                }
                game.PlayerManager.GrantTemporaryMana(1, 6);
                int before = game.PlayerManager.GetAvailableMana(1);
                Assert.IsTrue(reveal ? game.TurnManager.RevealCovert(1, card.UID)
                    : game.TurnManager.PlayCard(1, card.UID, JzWmFixture.Area(game)));
                Assert.AreEqual(3, before - game.PlayerManager.GetAvailableMana(1),
                    "双图标、标志图标、附属区道祖神各计一次，本方和失去图标者不计");
                JzWmFixture.Settle(game);
            }
        }

        [Scenario("SCN-XG029-SPIRIT-DAMAGE-PREVENTION")]
        public void TestXG029_灵体只在本方地区领域图标领先时防止伤害()
        {
            var game = BtFixture.Game();
            var template = JzWmFixture.Load("XG", "XG029_xiriyinying");
            var source = JzWmFixture.Field(game, template);
            Assert.IsTrue(DamageRules.IsSpirit(source));
            Assert.AreEqual(1, source.MagicDomains.Count);
            game.CardManager.DealDamageToInstance(source, 1);
            Assert.AreEqual(0, source.Damage);
            Assert.AreEqual(CardZone.AreaZone, source.CurrentZone, "本方领域领先，致死伤害被防止");

            var enemy = JzWmFixture.Field(game, template, 2);
            Assert.AreEqual(source.ZoneDetailId, enemy.ZoneDetailId);
            game.CardManager.DealDamageToInstance(source, 1);
            Assert.AreEqual(CardZone.Graveyard, source.CurrentZone, "领域数量持平，伤害照常致死");
        }

        [Scenario("SCN-XG029-TRANSFER-SEALED-NIGHTMARE")]
        public void TestXG029_只选自己封印的牌并移动梦魇后造成创伤()
        {
            var game = BtFixture.Game();
            BtFixture.Action(game);
            var gateway = TestGateway.InstallAny(game, new AutoAnswerGateway());
            var source = JzWmFixture.Field(game, JzWmFixture.Load("XG", "XG029_xiriyinying"));
            var target = JzWmFixture.Field(game, JzWmFixture.Probe("xg029_new_host"), 2);
            var another = game.CardManager.CreateCardInstance(JzWmFixture.Probe("xg029_other_seal", "梦魇"), 2);
            var nightmare = game.CardManager.CreateCardInstance(JzWmFixture.Probe("xg029_seal", "梦魇"), 1);
            Assert.IsTrue(game.TurnManager.SealCard(another, target));
            Assert.IsTrue(game.TurnManager.SealCard(nightmare, source));
            game.PlayerManager.GrantTemporaryMana(1, 5);
            gateway.PreferUid = target.UID;
            Assert.IsTrue(game.TurnManager.ActivateAbilityWithChoicesAsync(1, source.UID,
                "XG029_2_TransferSealedCard", null, -1).GetAwaiter().GetResult());
            var choice = gateway.LastOf(Script.Net.ChoiceRequest.Kind.SelectZoneCard);
            Assert.IsNotNull(choice);
            Assert.IsTrue(choice.OptionUids.ToHashSet().SetEquals(new[] { nightmare.UID }));
            Assert.AreEqual(0, target.Trauma);
            Assert.IsTrue(source.IsTapped);
            JzWmFixture.Settle(game);
            Assert.AreEqual(target, nightmare.SealedBy);
            Assert.AreEqual(target, another.SealedBy);
            Assert.AreEqual(1, target.Trauma);
        }

        [Scenario("SCN-XG029-TRANSFER-IDENTITY-AND-NONNIGHTMARE")]
        public void TestXG029_三处版本分别失效且非梦魇正常转移无创伤()
        {
            foreach (string changed in new[] { "", "来源", "封印牌", "新宿主" })
            {
                var (game, source, target, card) = StackXg029Transfer(nightmare: changed != "");
                // 只推进版本账本，隔离版本锁，不触发宿主离场解封。
                if (changed == "来源") source.BumpVersionForTransition();
                if (changed == "封印牌") card.BumpVersionForTransition();
                if (changed == "新宿主") target.BumpVersionForTransition();
                Assert.AreEqual(source, card.SealedBy, "结算前应仍保持封印关系：" + changed);
                Assert.AreEqual(CardZone.SealedZone, card.CurrentZone, changed);
                JzWmFixture.Settle(game);
                Assert.AreEqual(changed == "" ? target : source, card.SealedBy, changed);
                Assert.AreEqual(0, target.Trauma, changed);
            }
        }

        public void TestXG029_来源真实离场时封印回手且旧能力不转移()
        {
            var (game, source, target, card) = StackXg029Transfer(nightmare: true);
            game.ZoneManager.MoveToGraveyard(source, source.OwnerId);
            Assert.AreEqual(CardZone.Graveyard, source.CurrentZone);
            Assert.AreEqual(CardZone.Hand, card.CurrentZone, "宿主离场，封印牌应先回拥有者手牌");
            Assert.IsTrue(game.TurnManager.GetHandOf(card.OwnerId).Contains(card));
            Assert.IsNull(card.SealedBy);
            Assert.IsFalse(source.SealedCards.Contains(card));
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Hand, card.CurrentZone, "旧能力不能从手牌再转移这张牌");
            Assert.IsFalse(target.SealedCards.Contains(card));
            Assert.AreEqual(0, target.Trauma);
        }

        private static (GameInitializer Game, CardInstance Source, CardInstance Target, CardInstance Card)
            StackXg029Transfer(bool nightmare)
        {
            var game = BtFixture.Game();
            var source = JzWmFixture.Field(game, JzWmFixture.Load("XG", "XG029_xiriyinying"));
            var target = JzWmFixture.Field(game, JzWmFixture.Probe("xg029_version_host"), 2);
            var template = nightmare ? JzWmFixture.Probe("xg029_stale_nightmare", "梦魇")
                : JzWmFixture.Probe("xg029_plain");
            var card = game.CardManager.CreateCardInstance(template, 1);
            Assert.IsTrue(game.TurnManager.SealCard(card, source));
            var gateway = TestGateway.Install(game, new AutoAnswerGateway { PreferUid = target.UID });
            BtFixture.Action(game);
            game.PlayerManager.GrantTemporaryMana(1, 5);
            Assert.IsTrue(game.TurnManager.ActivateAbilityWithChoicesAsync(1, source.UID,
                "XG029_2_TransferSealedCard", null, -1).GetAwaiter().GetResult());
            Assert.IsTrue(gateway.LastOf(Script.Net.ChoiceRequest.Kind.SelectZoneCard).OptionUids.Contains(card.UID));
            var hostChoice = gateway.LastOf(Script.Net.ChoiceRequest.Kind.SelectTarget);
            Assert.IsTrue(hostChoice.OptionUids.Contains(target.UID));
            Assert.IsFalse(hostChoice.OptionUids.Contains(source.UID));
            return (game, source, target, card);
        }

        [Scenario("SCN-XG032-TAP-RESULT-OPTIONAL-RECOVERY")]
        public void TestXG032_只为实际横置的本方梦魇询问复苏()
        {
            var game = BtFixture.Game();
            var gateway = TestGateway.InstallAny(game, new AutoAnswerGateway());
            BtFixture.Action(game);
            var friendly = JzWmFixture.Field(game, JzWmFixture.Probe("xg032_friendly_dream", "梦魇"), 1);
            var enemy = JzWmFixture.Field(game, JzWmFixture.Probe("xg032_enemy_dream", "梦魇"), 2);
            var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            int initial = council.Counters.TryGetValue("复苏标志", out int count) ? count : 0;

            void PlayAt(CardInstance target)
            {
                var spell = ToHand(game, "XG032_beilandannadefuchu", 1);
                game.TurnManager.PriorityPlayerId = 1;
                Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID, targetCardUid: target.UID, freePlay: true));
                JzWmFixture.Settle(game);
            }

            PlayAt(friendly);
            Assert.IsTrue(friendly.IsTapped);
            Assert.AreEqual(1, gateway.CountOf(Script.Net.ChoiceRequest.Kind.ForceChoice));
            Assert.AreEqual(initial + 1, council.Counters["复苏标志"]);
            PlayAt(friendly);
            PlayAt(enemy);
            Assert.IsTrue(enemy.IsTapped);
            Assert.AreEqual(1, gateway.CountOf(Script.Net.ChoiceRequest.Kind.ForceChoice));
            Assert.AreEqual(initial + 1, council.Counters["复苏标志"]);
        }

        [Scenario("SCN-XG033-TARGET-PLAYER-SELECTS-OWN-CHARACTER")]
        public void TestXG033_仅敌方目标玩家选择自己的角色并造成创伤()
        {
            var game = BtFixture.Game();
            BtFixture.Action(game);
            var friendly = JzWmFixture.Field(game, JzWmFixture.Probe("xg033_casting_side"), 1);
            var first = JzWmFixture.Field(game, JzWmFixture.Probe("xg033_enemy_first"), 2);
            var selected = JzWmFixture.Field(game, JzWmFixture.Probe("xg033_enemy_selected"), 2);
            var gateway = TestGateway.InstallAny(game, new AutoAnswerGateway { PreferUid = selected.UID });
            var spell = ToHand(game, "XG033_jingshenzhemo", 1);
            Assert.IsFalse(game.TurnManager.PlayCard(1, spell.UID, targetPlayerId: 1, freePlay: true));
            Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID, targetPlayerId: 2, freePlay: true));
            JzWmFixture.Settle(game);
            var choice = gateway.LastOf(Script.Net.ChoiceRequest.Kind.SelectTarget);
            Assert.IsNotNull(choice);
            Assert.AreEqual(2, choice.PlayerId);
            Assert.IsTrue(choice.OptionUids.ToHashSet().SetEquals(new[] { first.UID, selected.UID }));
            Assert.AreEqual(1, selected.Trauma);
            Assert.AreEqual(0, first.Trauma);
            Assert.AreEqual(0, friendly.Trauma);
        }

        [Scenario("SCN-XG033-TRAUMA-THEN-DUEL-THEN-SWEEP")]
        public void TestXG033_创伤先于对抗且隐秘领先时清除双方有创伤角色()
        {
            foreach (bool higher in new[] { false, true })
            {
                var game = BtFixture.Game();
                GiveDeterministicDuelCards(game, 1, 1);
                var shown = new[] { game.TurnManager.PeekDeckOf(1, 1).Single(), game.TurnManager.PeekDeckOf(2, 1).Single() };
                for (int p = 1; p <= 2; p++)
                    game.ZoneManager.MoveToHand(game.CardManager.CreateCardInstance(JzWmFixture.Probe($"xg033_spare_{p}"), p), p);
                if (higher) CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret);
                var victim = JzWmFixture.Field(game, JzWmFixture.Probe("xg033_victim"), 2);
                var wounded = JzWmFixture.Field(game, JzWmFixture.Probe("xg033_wounded_ally"), 1, 1);
                var healthy = JzWmFixture.Field(game, JzWmFixture.Probe("xg033_healthy_enemy"), 2);
                game.CardManager.DealDamageToInstance(wounded, 1, isTrauma: true);
                var spell = ToHand(game, "XG033_jingshenzhemo", 1);
                var gateway = TestGateway.InstallAny(game, new PendingGateway());
                Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID, targetPlayerId: 2, freePlay: true));
                JzWmFixture.Invoke(game, "ResolveStackTop");
                var target = gateway.PendingRequestAt(0);
                Assert.AreEqual(2, target?.PlayerId);
                Assert.IsTrue(target.OptionUids.ToHashSet().SetEquals(new[] { victim.UID, healthy.UID }));
                gateway.AnswerAt(0, victim.UID);
                Assert.AreEqual(1, victim.Trauma, "首个展示选择挂起时创伤已落地");
                for (int p = 1; p <= 2; p++)
                {
                    var reveal = gateway.PendingRequestAt(0);
                    Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectHandCard, reveal?.RequestKind);
                    Assert.AreEqual(p, reveal.PlayerId);
                    Assert.IsTrue(reveal.OptionUids.Contains(shown[p - 1].UID));
                    Assert.IsFalse(reveal.OptionUids.Contains(shown[2 - p].UID));
                    gateway.AnswerAt(0, shown[p - 1].UID);
                }
                JzWmFixture.Settle(game);
                Assert.AreEqual(higher ? CardZone.Graveyard : CardZone.AreaZone, victim.CurrentZone);
                Assert.AreEqual(higher ? CardZone.Graveyard : CardZone.AreaZone, wounded.CurrentZone);
                Assert.AreEqual(CardZone.AreaZone, healthy.CurrentZone);
            }
        }

        [Scenario("SCN-XG034-TOP-TEN-WAIT-FOR-PUBLIC-REVEAL")]
        public void TestXG034_公开展示确认前两张仍留在牌库且法术留栈()
        {
            var game = BtFixture.Game();
            BtFixture.Action(game);
            var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendInspect = true });
            CardInstance Put(string uid, bool nightmare)
            {
                var template = nightmare ? JzWmFixture.Probe(uid, "梦魇") : JzWmFixture.Probe(uid);
                var card = game.CardManager.CreateCardInstance(template, 1);
                game.TurnManager.ReturnCardToDeck(card, 1, toTop: true);
                return card;
            }
            var outside = Put("xg034_outside", true);
            for (int i = 0; i < 8; i++) Put($"xg034_nonmatch_{i}", false);
            var first = Put("xg034_first_dream", true);
            var second = Put("xg034_second_dream", true);
            var spell = ToHand(game, "XG034_xuezhongyunsheng", 1);
            Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID, freePlay: true));

            JzWmFixture.Invoke(game, "ResolveStackTop");
            var selection = gateway.PendingRequestAt(0);
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectDeckCard, selection.RequestKind);
            Assert.IsFalse(selection.OptionUids.Contains(outside.UID));
            Assert.AreEqual(0, selection.SelectMin);
            gateway.AnswerManyAt(0, first.UID, second.UID);
            for (int seat = 1; seat <= 2; seat++)
            {
                var display = gateway.PendingRequestAt(0);
                Assert.AreEqual(Script.Net.ChoiceRequest.Kind.InspectCards, display.RequestKind);
                Assert.AreEqual(seat, display.PlayerId);
                Assert.AreEqual(CardZone.Deck, first.CurrentZone);
                Assert.AreEqual(CardZone.Deck, second.CurrentZone);
                Assert.AreEqual(CardZone.Stack, spell.CurrentZone);
                gateway.AnswerManyAt(0);
            }
            Assert.AreEqual(CardZone.Hand, first.CurrentZone);
            Assert.AreEqual(CardZone.Hand, second.CurrentZone);
            Assert.AreEqual(CardZone.Deck, outside.CurrentZone);
            Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone);
            Assert.IsFalse(game.TurnManager.IsAtomicLocked);
        }

        [Scenario("SCN-XG035-HOST-DEATH-SEARCH-AREA")]
        [Scenario("SCN-XG035-DEATH-LOCKS-SECRET")]
        public void TestXG035_宿主死亡后检索非人类并在原地区进场()
        {
            var game = BtFixture.Game();
            var gateway = TestGateway.InstallAny(game, new AutoAnswerGateway());
            BtFixture.Action(game);
            string originalArea = JzWmFixture.Area(game, 1);
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 1);
            var host = JzWmFixture.Field(game, JzWmFixture.Probe("xg035_human_host", "人类"), 1, 1);
            var source = ToHand(game, "XG035_tongkudezhuanbian", 1);
            foreach (var requirement in source.PlayerTemplate.ColorLoyaltyRequirements)
                for (int count = 0; count < requirement.Amount; count++)
                    JzWmFixture.Asset(game, 1, requirement.Color);
            foreach (var requirement in source.PlayerTemplate.DomainLoyaltyRequirements)
                for (int count = 0; count < requirement.Amount; count++)
                    JzWmFixture.Asset(game, 1, CardColor.Gray, requirement.Domain);
            game.PlayerManager.GrantTemporaryMana(1, 10);
            Assert.IsTrue(game.TurnManager.PlayCard(1, source.UID, targetCardUid: host.UID));
            JzWmFixture.Settle(game);
            Assert.AreEqual(host, source.AttachedTo);

            var human = game.CardManager.CreateCardInstance(JzWmFixture.Probe("xg035_human", "人类"), 1);
            var nonhuman = game.CardManager.CreateCardInstance(JzWmFixture.Probe("xg035_nonhuman", "机械"), 1);
            game.TurnManager.ReturnCardToDeck(human, 1, toTop: true);
            game.TurnManager.ReturnCardToDeck(nonhuman, 1, toTop: true);
            gateway.PreferUid = nonhuman.UID;
            game.CardManager.DestroyInstance(host, 2);
            BtFixture.AssertStacked(game, source);
            CouncilMarks.Remove(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret);
            JzWmFixture.Settle(game);

            var request = gateway.LastOf(Script.Net.ChoiceRequest.Kind.SelectDeckCard);
            Assert.IsNotNull(request);
            Assert.IsTrue(request.OptionUids.Contains(nonhuman.UID));
            Assert.IsFalse(request.OptionUids.Contains(human.UID));
            Assert.AreEqual(CardZone.AreaZone, nonhuman.CurrentZone);
            Assert.AreEqual(originalArea, nonhuman.ZoneDetailId);
            Assert.AreEqual(CardZone.Deck, human.CurrentZone);
        }

        [Scenario("SCN-XG041-PAID-MARKERS-ARE-DUEL-BONUS")]
        public void TestXG041_标志在入栈前实扣且不抵费用并改变对抗胜者()
        {
            var game = BtFixture.Game();
            BtFixture.Action(game);
            TestGateway.InstallAny(game, new AutoAnswerGateway());
            for (int player = 1; player <= 2; player++)
            {
                foreach (var hand in game.CardManager.GetHandCardsByOwner(player).ToArray())
                    game.ZoneManager.MoveToGraveyard(hand, player);
                foreach (var deck in game.TurnManager.GetDeckOf(player).ToArray())
                {
                    game.TurnManager.RemoveCardFromDeckOf(player, deck);
                    game.ZoneManager.MoveToGraveyard(deck, player);
                }
            }

            var spell = ToHand(game, "XG041_yushiqingling", 1);
            foreach (var requirement in spell.PlayerTemplate.ColorLoyaltyRequirements)
                for (int count = 0; count < requirement.Amount; count++)
                    JzWmFixture.Asset(game, 1, requirement.Color);
            foreach (var requirement in spell.PlayerTemplate.DomainLoyaltyRequirements)
                for (int count = 0; count < requirement.Amount; count++)
                    JzWmFixture.Asset(game, 1, CardColor.Gray, requirement.Domain);
            var contributor = JzWmFixture.Field(game, JzWmFixture.Probe("xg041_contributor"));
            var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            game.CardManager.AddCounter(contributor, "时间标志", 3);
            game.CardManager.AddCounter(council, "时间标志", 5);

            var ours = JzWmFixture.Probe("xg041_our_shown");
            ours.Cost = 1;
            var theirs = JzWmFixture.Probe("xg041_opposing_shown");
            theirs.Cost = 3;
            game.TurnManager.ReturnCardToDeck(game.CardManager.CreateCardInstance(ours, 1), 1, toTop: true);
            game.TurnManager.ReturnCardToDeck(game.CardManager.CreateCardInstance(theirs, 2), 2, toTop: true);
            game.PlayerManager.GrantTemporaryMana(1, 20);
            int manaBefore = game.PlayerManager.GetAvailableMana(1);
            int secretBefore = CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Secret);
            var invalid = new System.Collections.Generic.Dictionary<string, int> { [contributor.UID] = 1, [council.UID] = 2 };
            Assert.IsFalse(game.TurnManager.PlayCard(1, spell.UID, extraCounterAllocation: invalid));
            Assert.AreEqual(3, contributor.Counters["时间标志"]);
            Assert.AreEqual(manaBefore, game.PlayerManager.GetAvailableMana(1));

            var paid = new System.Collections.Generic.Dictionary<string, int> { [contributor.UID] = 3 };
            Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID, extraCounterAllocation: paid));
            Assert.AreEqual(CardZone.Stack, spell.CurrentZone);
            Assert.IsFalse(contributor.Counters.ContainsKey("时间标志"));
            Assert.AreEqual(5, council.Counters["时间标志"]);
            Assert.AreEqual(spell.PlayerTemplate.Cost, manaBefore - game.PlayerManager.GetAvailableMana(1));
            Assert.AreEqual(3, game.StackManager.Entries.Last().EventAmount);
            JzWmFixture.Settle(game);
            Assert.AreEqual(secretBefore + 1, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Secret));
        }

        [Scenario("SCN-XG041-COST-WINDOW-CANCEL-AND-MIXED-SOURCES")]
        public void TestXG041_取消分配解锁且可混用角色和附属支付()
        {
            var game = BtFixture.Game();
            GiveDeterministicDuelCards(game, 1, 2);
            var spell = ToHand(game, "XG041_yushiqingling", 1);
            foreach (var req in spell.PlayerTemplate.DomainLoyaltyRequirements)
                for (int n = 0; n < req.Amount; n++) JzWmFixture.Asset(game, 1, CardColor.Gray, req.Domain);
            var character = JzWmFixture.Field(game, JzWmFixture.Probe("xg041_cost_character"));
            var attachment = ToHand(game, "XG028_weijinpinlinshishourongsuo", 1);
            game.ZoneManager.AttachAndRegister(attachment, null, JzWmFixture.Area(game));
            game.CardManager.AddCounter(character, "时间标志", 2);
            game.CardManager.AddCounter(attachment, "时间标志", 2);
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            game.PlayerManager.GrantTemporaryMana(1, 10);
            int before = game.PlayerManager.GetAvailableMana(1);

            var cancelled = game.TurnManager.PlayWithExtraCostAsync(1, spell.UID, null, null);
            var window = gateway.PendingRequestAt(0);
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectActivationCost, window?.RequestKind);
            Assert.IsTrue(window.OptionUids.ToHashSet().SetEquals(new[] { character.UID, attachment.UID }));
            Assert.IsTrue(game.TurnManager.IsAtomicLocked);
            Assert.IsTrue(game.StackManager.IsEmpty);
            gateway.AnswerAt(0, null);
            Assert.IsTrue(cancelled.IsCompleted);
            Assert.IsFalse(cancelled.GetAwaiter().GetResult());
            Assert.IsFalse(game.TurnManager.IsAtomicLocked);
            Assert.AreEqual(CardZone.Hand, spell.CurrentZone);
            Assert.AreEqual(before, game.PlayerManager.GetAvailableMana(1));
            Assert.AreEqual(2, character.Counters["时间标志"]);
            Assert.AreEqual(2, attachment.Counters["时间标志"]);

            var paid = game.TurnManager.PlayWithExtraCostAsync(1, spell.UID, null, null);
            gateway.AnswerAllocationAt(0, (character.UID, 1), (attachment.UID, 1));
            Assert.IsTrue(paid.IsCompleted);
            Assert.IsTrue(paid.GetAwaiter().GetResult());
            Assert.IsFalse(game.TurnManager.IsAtomicLocked, "入栈后应允许响应");
            Assert.AreEqual(1, character.Counters["时间标志"]);
            Assert.AreEqual(1, attachment.Counters["时间标志"]);
            Assert.AreEqual(2, game.StackManager.Top.EventAmount);
            Assert.AreEqual(spell.PlayerTemplate.Cost, before - game.PlayerManager.GetAvailableMana(1));
            JzWmFixture.Invoke(game, "ResolveStackTop");
            Assert.AreEqual(1, gateway.PendingRequestAt(0)?.PlayerId);
            gateway.AnswerAt(0, SecretDuelRule.OwnSecretOption);
            JzWmFixture.Settle(game);

            GiveDeterministicDuelCards(game, 1, 2);
            var cat = ToHand(game, "XG038_mianyinmaogaoxing", 1);
            BtFixture.Action(game);
            Assert.IsTrue(game.TurnManager.PlayCard(1, cat.UID, JzWmFixture.Area(game), freePlay: true));
            JzWmFixture.Invoke(game, "ResolveStackTop");
            JzWmFixture.Invoke(game, "ResolveStackTop");
            Assert.AreEqual(2, gateway.PendingRequestAt(0)?.PlayerId, "下一场独立对抗不继承已支付的加值");
            gateway.AnswerAt(0, SecretDuelRule.OwnSecretOption);
            JzWmFixture.Settle(game);
        }

        [Scenario("SCN-XG046-OWNED-POWER-AND-SEPARATE-ACTIVATORS")]
        public void TestXG046_双方独立次数用自己手牌且俱乐部标志算入地区阈值()
        {
            var game = BtFixture.Game();
            BtFixture.Action(game);
            TestGateway.Install(game);
            string area = JzWmFixture.Area(game);
            var club = ToHand(game, "XG046_xingguangjulebu", 1);
            Assert.IsTrue(game.TurnManager.PlayCard(1, club.UID, area, freePlay: true));
            JzWmFixture.Settle(game);
            var action = club.PlayerTemplate.EffectDataList.First(effect => effect.MaxUsesPerTurnPerActivator);

            CardInstance Hand(string id, int player, string category)
            {
                var card = game.CardManager.CreateCardInstance(JzWmFixture.Probe(id, category), player);
                game.ZoneManager.MoveToHand(card, player);
                return card;
            }

            var performance = Hand("xg046_performance", 1, "演出");
            var artist = Hand("xg046_artist", 2, "艺术家");
            var remaining = Hand("xg046_remaining", 2, "艺术家");
            bool Activate(int player)
            {
                game.TurnManager.CurrentPhase = player == 1 ? global::TurnManager.TurnPhase.ActionFirst : global::TurnManager.TurnPhase.ActionSecond;
                game.TurnManager.PriorityPlayerId = player;
                return game.TurnManager.ActivateAbilityWithChoicesAsync(player, club.UID, action.EffectId, null, -1).GetAwaiter().GetResult();
            }

            Assert.IsTrue(Activate(1));
            Assert.AreEqual(CardZone.Graveyard, performance.CurrentZone);
            Assert.AreEqual(CardZone.Hand, artist.CurrentZone);
            JzWmFixture.Settle(game);
            Assert.AreEqual(1, club.Counters[AreaManager.AttachedPowerMarkName(1)]);
            Assert.AreEqual(0, game.AreaManager.GetPowerMark(area, 1), "标志留在俱乐部");
            Assert.AreEqual(1, game.AreaManager.GetPowerForAreaWin(area).p1);

            Assert.IsTrue(Activate(2));
            Assert.IsTrue(ActivateEligibility.IsAbilityUsesExhausted(club, action, 1));
            Assert.IsTrue(ActivateEligibility.IsAbilityUsesExhausted(club, action, 2));
            Assert.IsTrue(new[] { artist, remaining }.Count(card => card.CurrentZone == CardZone.Graveyard) == 1);
            JzWmFixture.Settle(game);
            Assert.AreEqual(0, game.AreaManager.GetPowerForAreaWin(area).p1);
            Assert.AreEqual(0, game.AreaManager.GetPowerForAreaWin(area).p2);
            GiveDeterministicDuelCards(game, 0, 5);
            var cat = ToHand(game, "XG038_mianyinmaogaoxing", 2);
            foreach (var req in cat.PlayerTemplate.DomainLoyaltyRequirements)
                for (int n = 0; n < req.Amount; n++) JzWmFixture.Asset(game, 2, CardColor.Gray, req.Domain);
            game.TurnManager.PriorityPlayerId = 2;
            Assert.IsTrue(game.TurnManager.PlayCard(2, cat.UID, area, freePlay: true));
            JzWmFixture.Settle(game);
            Assert.AreEqual(1, club.Counters[AreaManager.AttachedPowerMarkName(2)]);
            Assert.AreEqual(1, game.AreaManager.GetPowerForAreaWin(area).p2);
            Assert.AreEqual(0, game.AreaManager.GetPowerMark(area, 2));
            for (int seat = 1; seat <= 2; seat++)
            {
                var clubView = Script.Net.SnapshotFilter.ForPlayer(game.BuildSnapshot(), seat).Zones.Single(c => c.Uid == club.UID);
                Assert.AreEqual(1, clubView.Counters[AreaManager.AttachedPowerMarkName(2)], "两席看到俱乐部上的胜者标志");
            }
            game.TurnManager.NextTurn();
            Assert.IsFalse(ActivateEligibility.IsAbilityUsesExhausted(club, action, 1));
            Assert.IsFalse(ActivateEligibility.IsAbilityUsesExhausted(club, action, 2));
            int required = game.AreaManager.GetAreaInstance(area).AreaTemplate.RequiredPower;
            Assert.IsTrue(required > 0);
            game.AreaManager.AddPowerMark(area, 2, required - 1);
            Assert.IsTrue(game.AreaManager.CheckWinableAreas().Contains((area, 2)));
            game.CardManager.MoveCardToGraveyard(club);
            Assert.IsFalse(game.AreaManager.CheckWinableAreas().Contains((area, 2)));
            Assert.AreEqual(required - 1, game.AreaManager.GetPowerForAreaWin(area).p2);
        }

        [Scenario("SCN-XG047-UNCONDITIONAL-WITHDRAW")]
        public void TestXG047_无隐秘时赢区仍撤回而普通附属回库()
        {
            var game = BtFixture.Game();
            string area = JzWmFixture.Area(game);
            var spell = ToHand(game, "XG047_shishuizhenghouqun", 1);
            var ordinary = ToHand(game, "XG028_weijinpinlinshishourongsuo", 1);
            game.ZoneManager.AttachAndRegister(ordinary, null, area);
            game.ZoneManager.AttachAndRegister(spell, null, area);
            Assert.AreEqual(0, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Secret));
            Assert.IsTrue(spell.HasActiveKeyword("撤回"));
            game.AreaManager.ResolveAreaWon(area, 2);
            Assert.AreEqual(CardZone.Hand, spell.CurrentZone);
            Assert.AreEqual(CardZone.Deck, ordinary.CurrentZone);
        }

        [Scenario("SCN-XG047-RESET-STEP-ONLY")]
        public void TestXG047_结附地区正背面角色略过重置且离场恢复()
        {
            var game = BtFixture.Game();
            TestGateway.Install(game);
            BtFixture.Action(game);
            string area = JzWmFixture.Area(game, 0);
            string elsewhere = JzWmFixture.Area(game, 1);
            game.PlayerManager.GrantTemporaryMana(1, 3);
            var spell = ToHand(game, "XG047_shishuizhenghouqun", 1);
            var friendly = JzWmFixture.Field(game, JzWmFixture.Probe("xg047_friendly"), 1, 0);
            var covert = JzWmFixture.Field(game, JzWmFixture.Probe("xg047_covert"), 2, 0);
            covert.SetCovert(true);
            var distant = JzWmFixture.Field(game, JzWmFixture.Probe("xg047_distant"), 2, 1);

            Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID, area));
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AttachedZone, spell.CurrentZone);
            Assert.AreEqual(area, spell.ZoneDetailId);
            var child = game.CardManager.CreateCardInstance(JzWmFixture.Load("JZ", "JZ072_daoheshenshetongzi"), 2);
            game.ZoneManager.AttachAndRegister(child, null, area);
            Assert.IsTrue(CardManager.IsFaceUpAreaCharacter(child));
            child.SetTapped(true);
            spell.SetTapped(true);
            friendly.SetTapped(true);
            covert.SetTapped(true);
            distant.SetTapped(true);
            game.CardManager.UntapAll();
            Assert.IsTrue(friendly.IsTapped);
            Assert.IsTrue(covert.IsTapped);
            Assert.IsTrue(child.IsTapped, "同地区附属区的正面角色也略过重置");
            Assert.IsFalse(spell.IsTapped, "纯地区附属正常重置");
            child.SetCovert(true);
            child.SetTapped(true);
            Assert.IsTrue(child.IsCovert);
            game.CardManager.UntapAll();
            Assert.IsTrue(child.IsTapped, "同地区双类别牌潜伏后仍属暗藏者");
            Assert.IsFalse(distant.IsTapped, elsewhere);
            friendly.SetTapped(false);
            Assert.IsFalse(friendly.IsTapped, "跳过重置步骤不封锁其他重置");
            game.CardManager.MoveCardToGraveyard(spell);
            game.CardManager.UntapAll();
            Assert.IsFalse(covert.IsTapped);
            Assert.IsFalse(child.IsTapped);
        }
    }
}
