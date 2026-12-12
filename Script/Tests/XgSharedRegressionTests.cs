using System.Linq;
using Script.Data.Cards;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>XG 第三轮共享规则回归。</summary>
    public class XgSharedRegressionTests : TestRunner
    {
        private static CardInstance ToHand(GameInitializer game, string pack, string uid, int player = 1)
        {
            var card = game.CardManager.CreateCardInstance(JzWmFixture.Load(pack, uid), player);
            game.ZoneManager.MoveToHand(card, player);
            return card;
        }

        private static void GiveLoyalty(GameInitializer game, int player, PlayerCardData template)
        {
            foreach (var r in template.ColorLoyaltyRequirements)
                for (int i = 0; i < r.Amount; i++) JzWmFixture.Asset(game, player, r.Color);
            foreach (var r in template.DomainLoyaltyRequirements)
                for (int i = 0; i < r.Amount; i++) JzWmFixture.Asset(game, player, CardColor.Gray, r.Domain);
        }

        private static void Pump(GameInitializer game)
        {
            for (int i = 0; i < 40 && !game.StackManager.IsEmpty; i++)
                JzWmFixture.Invoke(game, "ResolveStackTop");
        }

        [Scenario("SCN-XG002-ATTACHED-SPELL-BARRIER-PAYMENT")]
        public void TestXG002_真实弃掉法术附属后结算才横置和获得屏障()
        {
            var g = BtFixture.Game();
            var source = JzWmFixture.Field(g, JzWmFixture.Load("XG", "XG002_wuxiadesuofeiya"));
            var spell = ToHand(g, "BQ", "BQ039_donghezhitong");
            var ordinary = ToHand(g, "JC", "JC125_wuzhiluren");
            var gateway = TestGateway.InstallAny(g, new PendingGateway());
            var activation = g.TurnManager.ActivateAbilityWithChoicesAsync(1, source.UID,
                "XG002_3_BarrierByDiscardingSpell", null, -1);
            var choice = gateway.PendingRequestAt(0);
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectZoneCard, choice?.RequestKind);
            Assert.IsTrue(choice.OptionUids.Contains(spell.UID) && !choice.OptionUids.Contains(ordinary.UID));
            Assert.IsTrue(g.StackManager.IsEmpty);
            gateway.AnswerAt(0, spell.UID);
            Assert.IsTrue(activation.IsCompleted && activation.Result);
            Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone);
            Assert.AreEqual(CardZone.Hand, ordinary.CurrentZone);
            Assert.IsFalse(source.IsTapped || TargetValidity.IsBarrierBlocking(source, 2));
            Assert.AreEqual("XG002_3_BarrierByDiscardingSpell", g.StackManager.Top?.EffectDataEffect?.EffectId);
            JzWmFixture.Settle(g);
            Assert.IsTrue(source.IsTapped && TargetValidity.IsBarrierBlocking(source, 2));
            g.TurnManager.EnterPhase(TurnManager.TurnPhase.EndRecover);
            Assert.IsFalse(TargetValidity.IsBarrierBlocking(source, 2));
            Assert.IsFalse(g.TurnManager.IsAtomicLocked);
        }

        [Scenario("SCN-XG016-PREPARE-ATTACHMENT-MARKERS")]
        public void TestXG016_准备时可给实际附属加已毁灭地区数的时间标志()
        {
            var g = BtFixture.Game();
            var source = JzWmFixture.Field(g, JzWmFixture.Load("XG", "XG016_jishirendaisenpazuo"));
            JzWmFixture.Settle(g);
            var attachment = ToHand(g, "XG", "XG047_shishuizhenghouqun");
            g.ZoneManager.AttachAndRegister(attachment, null, JzWmFixture.Area(g));
            var character = JzWmFixture.Field(g, JzWmFixture.Probe("xg016_alternative"), 2);
            Assert.IsTrue(g.AreaManager.AddDestroyMark(JzWmFixture.Area(g, 1)));
            var gateway = TestGateway.InstallAny(g, new AutoAnswerGateway { PreferUid = attachment.UID });
            JzWmFixture.Invoke(g, "DoPrepare");
            JzWmFixture.Settle(g);
            var pick = gateway.LastOf(Script.Net.ChoiceRequest.Kind.SelectTarget);
            Assert.IsTrue(pick != null && pick.OptionUids.Contains(attachment.UID) && pick.OptionUids.Contains(character.UID));
            Assert.AreEqual(1, attachment.Counters["时间标志"]);
            Assert.IsFalse(character.Counters.ContainsKey("时间标志"));
            Assert.AreEqual(1, source.Counters["时间标志"]);
        }

        [Scenario("SCN-XG016-TIME-DEFENSE-CURRENT-CHARACTERS")]
        public void TestXG016_仅正面角色按时间标志调整防御且资格失去时清除()
        {
            var g = BtFixture.Game();
            var source = JzWmFixture.Field(g, JzWmFixture.Load("XG", "XG016_jishirendaisenpazuo"));
            JzWmFixture.Settle(g);
            var friend = JzWmFixture.Field(g, JzWmFixture.Probe("xg016_friend"));
            var attached = ToHand(g, "JZ", "JZ072_daoheshenshetongzi");
            var plain = ToHand(g, "XG", "XG028_weijinpinlinshishourongsuo");
            g.ZoneManager.AttachAndRegister(attached, null, JzWmFixture.Area(g));
            g.ZoneManager.AttachAndRegister(plain, null, JzWmFixture.Area(g));
            foreach (var card in new[] { friend, attached, plain }) g.CardManager.AddCounter(card, "时间标志", 1);
            Assert.AreEqual(1, friend.MarkerDefenseDelta);
            Assert.AreEqual(1, attached.MarkerDefenseDelta);
            Assert.AreEqual(0, plain.MarkerDefenseDelta);
            friend.SetCovert(true);
            attached.SetCovert(true);
            foreach (var card in new[] { friend, attached })
            {
                g.CardManager.AddCounter(card, "时间标志", 1);
                Assert.IsTrue(card.Counters["时间标志"] > 0);
                Assert.AreEqual(0, card.MarkerDefenseDelta, "暗藏者不获得时间标志对应的防御增量");
            }
            attached.SetCovert(false);
            g.CardManager.AddCounter(attached, "时间标志", 1);
            Assert.AreEqual(attached.Counters["时间标志"], attached.MarkerDefenseDelta);
            g.ZoneManager.MoveToGraveyard(source, 1);
            Assert.AreEqual(0, attached.MarkerDefenseDelta);
        }

        [Scenario("SCN-XG020-POLITICIAN-ASSET-DUEL-BONUS")]
        public void TestXG020_隐秘加三只认本方资产区政治家()
        {
            var g = BtFixture.Game();
            var ban = ToHand(g, "XG", "XG020_jinling");
            var foe = ToHand(g, "XQ", "XQ051_kaitelinnvshi", 2);
            var mine = ToHand(g, "XQ", "XQ051_kaitelinnvshi");
            int Score() => g.EffectEngine.QuoteBotDuelPoints(ban, 1);
            g.ZoneManager.MoveToAsset(foe, 2);
            Assert.AreEqual(3, Score(), "敌方有政治家资产，本方仅有政治家手牌");
            g.ZoneManager.MoveToAsset(mine, 1);
            Assert.AreEqual(6, Score());
            g.ZoneManager.MoveToGraveyard(mine, 1);
            Assert.AreEqual(3, Score());
            Assert.IsTrue(g.CardManager.IsLegalPlayTarget(ban, CouncilMarks.GetCouncil(g.ZoneManager, 1)));
            Assert.IsFalse(g.CardManager.IsLegalPlayTarget(ban, CouncilMarks.GetCouncil(g.ZoneManager, 2)));
        }

        [Scenario("SCN-XG021-SECRET-PLAN-AND-ADVANCE")]
        public void TestXG021_秘密打出取本方隐秘且可实际推进()
        {
            var g = BtFixture.Game();
            var plan = ToHand(g, "XG", "XG021_jihuahuanyingyingxiong");
            var own = CouncilMarks.GetCouncil(g.ZoneManager, 1);
            var enemy = CouncilMarks.GetCouncil(g.ZoneManager, 2);
            Assert.IsFalse(g.CardManager.IsLegalPlayTarget(plan, enemy));
            CouncilMarks.Add(g.ZoneManager, g.CardManager, 2, CouncilMarks.Secret);
            Assert.IsFalse(g.TurnManager.PlayCard(1, plan.UID, targetCardUid: own.UID, playFaceDown: true));
            Assert.AreEqual(CardZone.Hand, plan.CurrentZone);
            CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, CouncilMarks.Secret);
            Assert.IsTrue(g.TurnManager.PlayCard(1, plan.UID, targetCardUid: own.UID, playFaceDown: true));
            JzWmFixture.Settle(g);
            Assert.IsTrue(plan.IsPlanFaceDown && plan.AttachedTo == own);
            BtFixture.Action(g);
            Assert.IsTrue(g.TurnManager.AdvancePlan(1, plan.UID, out string error), error);
            Assert.AreEqual(1, plan.Counters["推进标志"]);
        }

        [Scenario("SCN-XG021-SACRIFICE-NO-LOYALTY")]
        public void TestXG021_牺牲前推进数严格大于印刷费才可免忠诚置入地区一()
        {
            foreach (int counters in new[] { 3, 4 })
            {
                var g = JzWmFixture.Game();
                var plan = ToHand(g, "XG", "XG021_jihuahuanyingyingxiong");
                g.ZoneManager.AttachAndRegister(plan, CouncilMarks.GetCouncil(g.ZoneManager, 1));
                g.CardManager.AddCounter(plan, "推进标志", counters);
                var monk = ToHand(g, "JC", "JC076_wudaosengren");
                Assert.AreEqual(3, monk.PlayerTemplate.Cost);
                Assert.IsFalse(g.PlayerManager.CanPayLoyalty(1, monk.PlayerTemplate));
                g.ZoneManager.MoveToDeckTop(monk, 1);
                TestGateway.InstallAny(g, new AutoAnswerGateway { PreferUid = monk.UID });
                BtFixture.Action(g);
                Assert.IsTrue(g.TurnManager.ActivateAbilityWithChoicesAsync(1, plan.UID,
                    "XG021_4_SacrificeSearchRenown", null, -1).GetAwaiter().GetResult());
                Assert.AreEqual(CardZone.Graveyard, plan.CurrentZone);
                JzWmFixture.Settle(g);
                Assert.AreEqual(counters == 4 ? CardZone.AreaZone : CardZone.Deck, monk.CurrentZone);
                if (counters == 4) Assert.AreEqual(JzWmFixture.Area(g), monk.ZoneDetailId);
            }
        }

        [Scenario("SCN-XG027-SPIRIT-DAMAGE")]
        public void TestXG027_本方领域领先时灵体防止伤害且持平不防()
        {
            var g = BtFixture.Game();
            var template = JzWmFixture.Load("XG", "XG027_hanlangdeyuanling");
            var wolf = JzWmFixture.Field(g, template);
            Assert.IsTrue(DamageRules.IsSpirit(wolf));
            g.CardManager.DealDamageToInstance(wolf, 1);
            Assert.AreEqual(0, wolf.Damage);
            Assert.AreEqual(CardZone.AreaZone, wolf.CurrentZone);
            JzWmFixture.Field(g, template, 2);
            g.CardManager.DealDamageToInstance(wolf, 1);
            Assert.AreEqual(CardZone.Graveyard, wolf.CurrentZone);
        }

        [Scenario("SCN-XG048-RUMOR-DISCARD-SECRET-GATE")]
        public void TestXG048_效果弃牌只在本方隐秘时按传闻封印()
        {
            foreach (bool secret in new[] { false, true })
            {
                var g = BtFixture.Game();
                CouncilMarks.Add(g.ZoneManager, g.CardManager, secret ? 1 : 2, CouncilMarks.Secret);
                var victim = JzWmFixture.Field(g, JzWmFixture.Probe("xg048_victim"), 2);
                var arena = ToHand(g, "XG", "XG048_tielongquanjisaichang");
                var gateway = TestGateway.InstallAny(g, new AutoAnswerGateway { PreferUid = victim.UID });
                g.TurnManager.DiscardCards(1, new System.Collections.Generic.List<CardInstance> { arena }, byEffect: true);
                JzWmFixture.Settle(g);
                Assert.AreEqual(secret ? 1 : 0, gateway.CountOf(Script.Net.ChoiceRequest.Kind.SelectTarget));
                Assert.AreEqual(secret ? CardZone.SealedZone : CardZone.Graveyard, arena.CurrentZone);
                Assert.AreEqual(secret, arena.SealedBy == victim);
            }
        }

        [Scenario("SCN-XG013-SACRIFICE-ACTUAL-DISCOUNT")]
        public void TestXG013_牺牲后只减下一张匹配牌且双命中不叠减()
        {
            foreach (int mode in new[] { 1, 2, 3 })
            {
                var g = BtFixture.Game();
                var source = JzWmFixture.Field(g, JzWmFixture.Load("XG", "XG013_malilindeboge"));
                var ally = JzWmFixture.Field(g, JzWmFixture.Probe("xg013_cult", "邪教徒"));
                TestGateway.InstallAny(g, new AutoAnswerGateway { PreferUid = ally.UID });
                Assert.IsTrue(g.TurnManager.ActivateAbilityWithChoicesAsync(1, source.UID,
                    "XG013_2_CostReduceForBellOrBlood", null, -1).GetAwaiter().GetResult());
                Assert.AreEqual(CardZone.Graveyard, ally.CurrentZone);
                BtFixture.AssertStacked(g, source);
                JzWmFixture.Settle(g);
                g.PlayerManager.GrantTemporaryMana(1, 30);
                int Pay(string id, int flags)
                {
                    var template = JzWmFixture.Probe("xg013_" + id);
                    template.Cost = 4;
                    if ((flags & 1) != 0) template.Organization = "鸣钟教派";
                    if ((flags & 2) != 0) template.MagicDomains.Add(MagicDomain.Blood);
                    var card = g.CardManager.CreateCardInstance(template, 1);
                    g.ZoneManager.MoveToHand(card, 1);
                    BtFixture.Action(g);
                    int before = g.PlayerManager.GetAvailableMana(1);
                    Assert.IsTrue(g.TurnManager.PlayCard(1, card.UID, JzWmFixture.Area(g)));
                    JzWmFixture.Settle(g);
                    return before - g.PlayerManager.GetAvailableMana(1);
                }
                Assert.AreEqual(4, Pay("ordinary", 0), "不匹配时不消耗减费");
                Assert.AreEqual(2, Pay("first", mode), $"命中方式 {mode} 只减二");
                Assert.AreEqual(4, Pay("second", mode), "同一回合不再减费");
            }
        }

        [Scenario("SCN-XG023-DUEL-THEN-PREDICTION")]
        public void TestXG023_先对抗再按隐秘等级决定是否预测一张()
        {
            foreach (bool win in new[] { true, false })
            {
                var g = BtFixture.Game();
                var gateway = TestGateway.InstallAny(g, new AutoAnswerGateway());
                var next = g.CardManager.CreateCardInstance(JzWmFixture.Probe("xg023_next"), 1);
                g.ZoneManager.MoveToDeckTop(next, 1);
                foreach (int pid in new[] { 1, 2 })
                {
                    foreach (var c in g.CardManager.GetHandCardsByOwner(pid).ToArray())
                        g.ZoneManager.MoveToGraveyard(c, pid);
                    var shown = JzWmFixture.Probe($"xg023_shown_{pid}");
                    shown.Cost = win && pid == 1 ? 4 : 2;
                    g.ZoneManager.MoveToDeckTop(g.CardManager.CreateCardInstance(shown, pid), pid);
                }
                var foe = ToHand(g, "XG", "XG043_anyemimou", 2);
                var reply = ToHand(g, "XG", "XG023_abaiduosidewange");
                g.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.ActionSecond;
                g.TurnManager.PriorityPlayerId = 2;
                Assert.IsTrue(g.TurnManager.PlayCard(2, foe.UID, targetPlayerId: 1, freePlay: true));
                g.TurnManager.PriorityPlayerId = 1;
                Assert.IsTrue(g.TurnManager.PlayCard(1, reply.UID, freePlay: true));
                JzWmFixture.Invoke(g, "ResolveStackTop");
                Assert.IsTrue(g.EffectEngine.HasPlayerTargetBarrier(1));
                Assert.AreEqual(win ? 1 : 0, gateway.CountOf(Script.Net.ChoiceRequest.Kind.Prediction));
                if (win) Assert.AreEqual(next.UID, gateway.LastOf(Script.Net.ChoiceRequest.Kind.Prediction).OptionUids.Single());
                JzWmFixture.Settle(g);
            }
        }

        [Scenario("SCN-XG031-TAP-FOR-TRAUMA")]
        public void TestXG031_无眼不支付横置而白眼合法并在结算受创()
        {
            var g = BtFixture.Game();
            var source = JzWmFixture.Field(g, JzWmFixture.Load("XG", "XG031_mizhicuimilakuiya"));
            var ordinary = JzWmFixture.Field(g, JzWmFixture.Probe("xg031_no_eye"), 2);
            var whiteEye = JzWmFixture.Probe("xg031_white_eye");
            whiteEye.FirstStrikeInvestigation = 1;
            var victim = JzWmFixture.Field(g, whiteEye, 2);
            bool Activate(CardInstance target) => g.TurnManager.ActivateAbilityWithChoicesAsync(1, source.UID,
                "XG031_5_TraumaIconCharacter", target.UID, -1).GetAwaiter().GetResult();
            Assert.IsFalse(Activate(ordinary));
            Assert.IsFalse(source.IsTapped);
            Assert.IsTrue(Activate(victim));
            Assert.IsTrue(source.IsTapped);
            BtFixture.AssertStacked(g, source);
            Assert.AreEqual(0, victim.Trauma);
            JzWmFixture.Settle(g);
            Assert.AreEqual(1, victim.Trauma);
            Assert.AreEqual(0, ordinary.Trauma);
        }

        // 【B-JC073-1】授予宿主的屏障只授给宿主。
        [Scenario("SCN-XG003-GRANT-TO-HOST-NOT-SELF")]
        public void TestXG003_授予宿主的屏障不该算作来源卡自身词条()
        {
            var game = BtFixture.Game();
            TestGateway.InstallAny(game, new PendingGateway());
            BtFixture.Action(game);
            game.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.ActionSecond;
            game.TurnManager.PriorityPlayerId = 2;
            game.PlayerManager.GrantTemporaryMana(1, 30);
            game.PlayerManager.GrantTemporaryMana(2, 30);

            var host = JzWmFixture.Field(game, JzWmFixture.Probe("xg003_leak_host"), 2, 0);
            var dreamcatcher = ToHand(game, "JC", "JC073_suzubumengwang", 2);
            GiveLoyalty(game, 2, dreamcatcher.PlayerTemplate);
            Assert.IsTrue(game.TurnManager.PlayCard(2, dreamcatcher.UID, targetCardUid: host.UID, freePlay: true));
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AttachedZone, dreamcatcher.CurrentZone);

            // 正向：宿主真的拿到【屏障】（这条现在就成立，保证红点定位在"来源卡自身"那一半）
            Assert.IsTrue(host.HasActiveKeyword("屏障"), "前置：卡文说宿主获得屏障");

            // 反例：捕梦网自己没印屏障，卡面也没说它自己有 ⇒ 敌方事务牌必须能指定它
            Assert.IsFalse(dreamcatcher.HasActiveKeyword("屏障"),
                "★「受此结附的角色获得屏障」⇒ 屏障属于**宿主**，来源卡自身不得具有");
            dreamcatcher.SnapshotKeywordFactsAtDeath();
            Assert.IsFalse(dreamcatcher.HadActiveKeywordAtDeath("屏障"), "死亡快照的模板回退也不能补宿主词条");
            game.TurnManager.PriorityPlayerId = 1;
            game.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;
            var spell = ToHand(game, "XG", "XG003_aliadeniedemozhou", 1);
            GiveLoyalty(game, 1, spell.PlayerTemplate);
            Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID, targetCardUid: dreamcatcher.UID),
                $"★敌方事务牌必须能指定结附中的捕梦网（拒绝原因：{game.TurnManager.LastPlayDenyReason}）");
            Pump(game);
            Assert.AreEqual(CardZone.Deck, dreamcatcher.CurrentZone);
            Assert.IsFalse(host.HasActiveKeyword("屏障"), "附属离场后宿主失去屏障");
        }

        // 【B-XG003-1】第三备选资产在取目标与结算均有效。
        [Scenario("SCN-XG003-ASSET-THIRD-KIND")]
        public void TestXG003_资产作为第三备选大类也必须能结算()
        {
            var game = BtFixture.Game();
            TestGateway.InstallAny(game, new PendingGateway());
            BtFixture.Action(game);
            game.PlayerManager.GrantTemporaryMana(1, 30);
            var asset = game.CardManager.CreateCardInstance(JzWmFixture.Load("JC", "JC093_yuanlingzhouren"), 2);
            game.ZoneManager.MoveToAsset(asset, 2);
            Assert.AreEqual(CardZone.AssetZone, asset.CurrentZone);

            var spell = ToHand(game, "XG", "XG003_aliadeniedemozhou", 1);
            GiveLoyalty(game, 1, spell.PlayerTemplate);
            Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID, targetCardUid: asset.UID),
                "目标资产必须能作为目标打出");
            Pump(game);
            Assert.AreEqual(CardZone.Deck, asset.CurrentZone, "★「具有魔法领域图标的资产」必须被置于牌库");
            Assert.AreEqual(asset.UID, game.ZoneManager.GetZoneCards(CardZone.Deck, 2).Last().UID,
                "★落点必须是拥有者的牌库底");
        }

        // 【B-XG035-1】检索落点使用宿主死亡时的地区，挂起后也保持。
        [Scenario("SCN-XG035-DEATH-AREA-AFTER-MOVE")]
        public void TestXG035_宿主移区后死亡时检索按死亡地区落位且无需忠诚()
        {
            var game = BtFixture.Game();
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            BtFixture.Action(game);
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 1);
            string attachArea = JzWmFixture.Area(game, 0);
            string deathArea = JzWmFixture.Area(game, 1);
            var host = JzWmFixture.Field(game, JzWmFixture.Probe("xg035_host_b", "人类"), 1, 0);
            var source = ToHand(game, "XG", "XG035_tongkudezhuanbian", 1);
            GiveLoyalty(game, 1, source.PlayerTemplate);
            Assert.IsTrue(game.TurnManager.PlayCard(1, source.UID, targetCardUid: host.UID, freePlay: true));
            JzWmFixture.Settle(game);
            Assert.AreEqual(attachArea, host.ZoneDetailId);

            var candidate = game.CardManager.CreateCardInstance(
                JzWmFixture.Load("BQ", "BQ002_minruidemaotouying"), 1);
            Assert.IsTrue(candidate.PlayerTemplate.ColorLoyaltyRequirements.Count > 0
                          || candidate.PlayerTemplate.DomainLoyaltyRequirements.Count > 0,
                "前置：该真实非人类角色带忠诚要求（用于证明无需支付忠诚）");
            game.TurnManager.ReturnCardToDeck(candidate, 1, toTop: true);
            var human = game.CardManager.CreateCardInstance(
                JzWmFixture.Load("JC", "JC076_wudaosengren"), 1);
            game.TurnManager.ReturnCardToDeck(human, 1, toTop: true);

            game.ZoneManager.MoveToArea(host, deathArea, 1);
            game.CardManager.DestroyInstance(host, 2);
            for (int i = 0; i < 40 && !game.StackManager.IsEmpty && gateway.PendingCount == 0; i++)
                JzWmFixture.Invoke(game, "ResolveStackTop");
            var request = gateway.Requests.LastOrDefault(r => r != null
                && r.RequestKind == Script.Net.ChoiceRequest.Kind.SelectDeckCard);
            Assert.IsNotNull(request, "★有【隐秘】⇒ 宿主死亡必须触发检索");
            Assert.AreEqual(CardZone.Graveyard, source.CurrentZone, "死亡触发回复前来源已离场");
            Assert.AreEqual(CardZone.Deck, candidate.CurrentZone, "选择挂起时候选仍在牌库");
            var options = request.OptionUids == null ? new System.Collections.Generic.List<string>() : request.OptionUids.ToList();
            Assert.IsTrue(options.Contains(candidate.UID), "非人类角色牌入候选");
            Assert.IsFalse(options.Contains(human.UID), "★人类角色牌不入候选（「非人类角色牌」）");
            for (int i = 0; i < gateway.PendingCount; i++)
            {
                var req = gateway.PendingRequestAt(i);
                if (req != null && req.RequestKind == Script.Net.ChoiceRequest.Kind.SelectDeckCard)
                { gateway.AnswerAt(i, candidate.UID); break; }
            }
            Pump(game);
            while (gateway.PendingCount > 0) gateway.AnswerAt(0, "");
            Assert.AreEqual(CardZone.AreaZone, candidate.CurrentZone, "★「放置进场」");
            Assert.AreEqual(deathArea, candidate.ZoneDetailId,
                "★「位于**本地区**」＝宿主死亡时所在地区（不是结附时地区）");
            Assert.AreNotEqual(attachArea, candidate.ZoneDetailId, "反证：不是结附时的地区");
            Assert.AreEqual(CardZone.Deck, human.CurrentZone, "没被选的人类牌仍在牌库");
        }
    }
}
