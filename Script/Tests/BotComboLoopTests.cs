using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;
using static Script.Tests.JzWmFixture;
using Kind = Script.Net.ChoiceRequest.Kind;

namespace Script.Tests
{
    // 固定局面中由脚本选择真实网关候选。每个循环只在起始时备牌、备费，之后不补任何资源。
    public sealed class BotComboLoopTests : TestRunner
    {
        private sealed class Driver : IInputGateway
        {
            internal List<string> Priority = new();
            internal List<string> Log = new();
            internal int Wins, Limit = 9, Sacrifices;
            internal readonly List<string> PoisonOptions = new();
            internal string Flash;
            internal readonly AutoAnswerGateway Standard = new();
            public Task<ChoiceResult> RequestChoice(int playerId, ChoiceRequest req)
            {
                var opts = req.OptionUids ?? new();
                Log.Add($"{playerId}/{req.RequestKind}/{req.SourceEffectId}/{opts.Count}");
                var r = new ChoiceResult { RequestId = req.RequestId };
                if (Log.Count > 160) { r.Cancelled = true; return Task.FromResult(r); }
                if (req.RequestKind == Kind.SelectZoneCard && req.SourceEffectId == "BQ082_2_EnterDuelPlusTwoThenReviveIfWon")
                    PoisonOptions.AddRange(opts);
                var ranked = Priority.Where(opts.Contains).Concat(opts).Distinct().ToList();
                if (req.RequestKind == Kind.SelectTarget && req.Prompt?.StartsWith("独有：") == true)
                {
                    Sacrifices++;
                    r.SelectedUid = ranked.First();
                    Assert.IsTrue(opts.Contains(r.SelectedUid));
                }
                else if (req.RequestKind == Kind.SelectTriggerOrder && Wins >= Limit)
                    r.Cancelled = true;
                else if (req.RequestKind == Kind.ForceChoice && opts.Contains(SecretDuelRule.ExposeOpponentOption))
                {
                    if (playerId == 1) Wins++;
                    r.SelectedUid = Wins <= 7 ? SecretDuelRule.ExposeOpponentOption : SecretDuelRule.OwnSecretOption;
                }
                else if (req.RequestKind == Kind.SelectZoneCard && req.SourceEffectId == "BQ085_2_ReturnGhoulOnFriendlyDeath"
                         && opts.Contains(req.SourceUid))
                    r.SelectedUid = req.SourceUid;
                else if (req.RequestKind == Kind.SelectActivationCost && req.ActivationCost == ActivationCostSlot.SacrificeMany)
                {
                    r.SelectedUids.AddRange(ranked.Take(req.ActivationSacrificeCount));
                    r.Confirmed = true;
                }
                else if (req.RequestKind == Kind.AreaAllocation)
                {
                    r.SelectedUids.Add(opts.First());
                    r.SelectedAmounts.Add(3);
                }
                else if (req.RequestKind == Kind.SelectHandCards || req.RequestKind == Kind.SelectZoneCard && req.SelectCount > 1)
                {
                    int count = req.RequestKind == Kind.SelectHandCards ? req.NumberMin : req.SelectCount;
                    r.SelectedUids.AddRange(ranked.Take(count));
                    r.SelectedUid = r.SelectedUids.FirstOrDefault();
                    r.Confirmed = true;
                }
                else
                {
                    Standard.PreferUid = req.RequestKind == Kind.SelectTarget && opts.Contains(Flash)
                        ? Flash : ranked.FirstOrDefault();
                    return Standard.RequestChoice(playerId, req);
                }
                return Task.FromResult(r);
            }

            internal string Trace => string.Join(" → ", Log.TakeLast(9));
        }

        private static GameInitializer Table()
        {
            var g = BtFixture.Game();
            for (int seat = 1; seat <= 2; seat++)
            {
                foreach (var c in g.TurnManager.GetHandOf(seat).ToList()) g.ZoneManager.MoveToExiled(c);
                foreach (var c in g.TurnManager.GetDeckOf(seat).ToList())
                {
                    g.TurnManager.RemoveCardFromDeckOf(seat, c);
                    g.ZoneManager.MoveToExiled(c);
                }
            }
            return g;
        }

        private static CardInstance Deck(GameInitializer g, string code, int seat = 1)
        {
            var c = g.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId(code), seat);
            g.TurnManager.ReturnCardToDeck(c, seat, true);
            return c;
        }

        public void TestRadioFangReturnsRumorsOnNightmareWithoutFlicker()
        {
            var g = Table();
            var tm = g.TurnManager;
            var host = Field(g, ChoiceSpecTextSource.LoadByCardId("WM004"));
            Field(g, ChoiceSpecTextSource.LoadByCardId("WM066"));
            Asset(g, 1, CardColor.Purple);
            var radio = BtFixture.Hand(g, "WM095_wuyediantai");
            g.ZoneManager.MoveToAttachedZone(radio, CouncilMarks.GetCouncil(g.ZoneManager, 1).UID, 1);
            g.PlayerManager.GrantTemporaryMana(1, 1);
            var driver = TestGateway.InstallAny(g, new Driver());
            for (int n = 0; n < 5; n++) Deck(g, "JC125");
            var dreams = Enumerable.Range(0, 3).Select(_ => BtFixture.Hand(g, "XQ041_qidizhimeng")).ToArray();
            var fang = BtFixture.Hand(g, "JC100_jianyahuanxiang");
            int mana = g.PlayerManager.GetAvailableMana(1);
            var tokens = () => g.ZoneManager.GetZoneCards(CardZone.AreaZone, 1)
                .Where(c => c.PlayerTemplate?.UID == "TK005_mengyan").ToArray();
            void Seal(CardInstance payload, CardInstance target, int pending)
            {
                driver.Priority = new() { payload.UID, target.UID };
                if (tm.PriorityPlayerId == 2) tm.Pass(2);
                Assert.IsTrue(tm.ActivateAbilityWithChoicesAsync(1, host.UID, "WM004_3_QuickDiscardReturnSelf", null, -1)
                    .GetAwaiter().GetResult(), driver.Trace);
                for (int n = 0; n < 40 && g.StackManager.Entries.Count() > pending; n++) tm.Pass(tm.PriorityPlayerId);
                Assert.AreEqual(pending, g.StackManager.Entries.Count(), driver.Trace);
            }
            Seal(dreams[0], host, 1);
            Assert.AreEqual(1, tokens().Length, driver.Trace);
            var token = tokens().Single();
            Seal(dreams[1], token, 2);
            Seal(dreams[2], token, 3);
            Assert.AreEqual(3, tokens().Length, driver.Trace);
            Assert.IsTrue(dreams.Skip(1).All(c => c.SealedBy == token));
            Seal(fang, token, 4);
            Assert.IsFalse(tokens().Contains(token), driver.Trace);
            Assert.IsTrue(dreams.Skip(1).Append(fang).All(c => c.CurrentZone == CardZone.Hand), driver.Trace);
            Assert.AreEqual(1, mana - g.PlayerManager.GetAvailableMana(1));
            for (int n = 0; n < 24 && !g.StackManager.IsEmpty; n++) tm.Pass(tm.PriorityPlayerId);
            Assert.IsTrue(g.StackManager.IsEmpty);
            Assert.AreEqual(CardZone.Hand, host.CurrentZone);
            Assert.AreEqual(CardZone.Hand, dreams[0].CurrentZone);
        }

        public void TestRadioTwoDiscardsOneFlicker()
        {
            var g = Table();
            var tm = g.TurnManager;
            var host = Field(g, ChoiceSpecTextSource.LoadByCardId("WM004"));
            var radio = BtFixture.Hand(g, "WM095_wuyediantai");
            g.ZoneManager.MoveToAttachedZone(radio, CouncilMarks.GetCouncil(g.ZoneManager, 1).UID, 1);
            g.PlayerManager.GrantTemporaryMana(1, 2);
            var driver = TestGateway.InstallAny(g, new Driver());
            var draws = Enumerable.Range(0, 3).Select(_ => Deck(g, "JC125")).ToArray();
            var dreams = Enumerable.Range(0, 2).Select(_ => BtFixture.Hand(g, "XQ041_qidizhimeng")).ToArray();
            void Activate(string effect)
            {
                if (tm.PriorityPlayerId == 2) tm.Pass(2);
                Assert.IsTrue(tm.ActivateAbilityWithChoicesAsync(1, host.UID, effect, null, -1)
                    .GetAwaiter().GetResult(), effect + driver.Trace);
            }
            for (int i = 0; i < 2; i++)
            {
                driver.Priority = new() { dreams[i].UID, host.UID };
                Activate("WM004_3_QuickDiscardReturnSelf");
                for (int n = 0; n < 20 && g.StackManager.Entries.Count() > i + 1; n++)
                    tm.Pass(tm.PriorityPlayerId);
                Assert.AreEqual(i + 1, dreams.Count(c => c.SealedBy == host), driver.Trace);
                Assert.AreEqual(i + 1, draws.Count(c => c.CurrentZone == CardZone.Hand), driver.Trace);
                Assert.AreEqual(i + 1, g.StackManager.Entries.Count());
            }
            Activate("WM004_2_QuickFlickerSelf");
            for (int n = 0; n < 20 && !g.StackManager.IsEmpty; n++) tm.Pass(tm.PriorityPlayerId);
            Assert.IsTrue(g.StackManager.IsEmpty);
            Assert.IsTrue(dreams.All(c => c.CurrentZone == CardZone.Hand && c.SealedBy == null));
            Assert.AreEqual(CardZone.AreaZone, host.CurrentZone);
        }

        [Scenario("SCN-BOT-VISION-BQ015-MSJC010-WM004-WM002")]
        public void TestVision_BQ015_MSJC010_WM004_WM002()
        {
            var g = Table();
            Assert.IsTrue(g.EffectEngine.ReplaceCouncil(1, ChoiceSpecTextSource.LoadCouncilByCardId("MSJC010")));
            var council = CouncilMarks.GetCouncil(g.ZoneManager, 1);
            var a = Deck(g, "WM004");
            var b = Deck(g, "WM004");
            var unit = Deck(g, "WM002");
            Deck(g, "JC125", 2);
            Deck(g, "JC125", 2);
            BtFixture.Hand(g, "JC125_wuzhiluren", 2);
            g.PlayerManager.GrantTemporaryMana(1, 9);
            var vision = BtFixture.Hand(g, "BQ015_yuanjing");
            Assert.IsTrue(g.PlayerActionService.PlayCard(1, vision.UID), g.TurnManager.LastPlayDenyReason);
            Settle(g);
            Assert.AreEqual(0, g.TurnManager.GetDeckOf(1).Count);
            Assert.AreEqual(3, council.SealedCards.Count);
            var driver = TestGateway.InstallAny(g, new Driver
            {
                Priority = new() { a.UID, b.UID, unit.UID, Area(g) },
                Flash = unit.UID
            });
            BtFixture.Action(g);
            Assert.IsTrue(g.TurnManager.ActivateAbilityWithChoicesAsync(1, council.UID,
                "MSJC010_3_UnsealCharacterToArea", null, -1).GetAwaiter().GetResult(), driver.Trace);
            Assert.AreEqual(2, g.TurnManager.GetDeckOf(1).Count, driver.Trace);
            Assert.AreEqual(0, g.TurnManager.DrawCardsForPlayer(1, 1), "愿景仍禁止抓牌");
            Assert.AreEqual(0, g.TurnManager.GetHandOf(1).Count);
            Assert.IsTrue(council.IsTapped);
            int mana = g.PlayerManager.GetAvailableMana(1);
            Settle(g);
            Assert.AreEqual(driver.Limit, driver.Wins, driver.Trace);
            Assert.IsFalse(g.TurnManager.IsAtomicLocked);
            Assert.AreEqual(mana, g.PlayerManager.GetAvailableMana(1));
            Assert.AreEqual(CardZone.AreaZone, unit.CurrentZone);
            Assert.AreEqual(2, g.TurnManager.GetDeckOf(1).Count(c => c == a || c == b));
            Assert.AreEqual(7, CouncilMarks.CountFor(g.ZoneManager, 2, CouncilMarks.Exposed));
            Assert.AreEqual(2, CouncilMarks.CountFor(g.ZoneManager, 1, CouncilMarks.Secret));
            Assert.AreEqual(0, g.TurnManager.GetHandLimit(2));
            Assert.IsTrue(g.TurnManager.GetHandOf(2).Count > 0);
            g.TurnManager.EnterPhase(TurnManager.TurnPhase.EndRecover);
            Assert.AreEqual(0, g.TurnManager.GetHandOf(2).Count, driver.Trace);
        }

        [Scenario("SCN-BOT-VISION-PALACEALLOWSONLYONESEALEDROLE")]
        public void TestVision_PalaceAllowsOnlyOneSealedRole()
        {
            var g = Table();
            Assert.IsTrue(g.EffectEngine.ReplaceCouncil(1, ChoiceSpecTextSource.LoadCouncilByCardId("MSJC010")));
            var a = Deck(g, "JC125");
            var b = Deck(g, "JC125");
            var vision = BtFixture.Hand(g, "BQ015_yuanjing");
            var palace = BtFixture.Hand(g, "BQ100_wuyingongdian");
            g.PlayerManager.GrantTemporaryMana(1, 12);
            Assert.IsTrue(g.PlayerActionService.PlayCard(1, vision.UID));
            Settle(g);
            BtFixture.Action(g);
            Assert.IsFalse(g.PlayerActionService.PlayCard(1, a.UID, Area(g)));
            int before = g.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(g.PlayerActionService.PlayCard(1, palace.UID, Area(g, 1)));
            Settle(g);
            Assert.AreEqual(6, before - g.PlayerManager.GetAvailableMana(1));
            BtFixture.Action(g);
            Assert.IsTrue(g.PlayerActionService.PlayCard(1, a.UID, Area(g)));
            Settle(g);
            Assert.AreEqual(CardZone.AreaZone, a.CurrentZone);
            BtFixture.Action(g);
            Assert.IsFalse(g.PlayerActionService.PlayCard(1, b.UID, Area(g)));
            Assert.AreEqual(CardZone.SealedZone, b.CurrentZone);
        }

        [Scenario("SCN-BOT-CULTISTS-CQ012-CQ014-XG013-BQ047")]
        public void TestCultists_CQ012_CQ014_XG013_BQ047()
        {
            var g = Table();
            var driver = TestGateway.InstallAny(g, new Driver());
            var mary = Field(g, ChoiceSpecTextSource.LoadByCardId("XG013"));
            var boss = Field(g, ChoiceSpecTextSource.LoadByCardId("CQ012"));
            var order = BtFixture.Hand(g, "CQ014_gailuoniedezhaoling");
            var rumor = BtFixture.Hand(g, "BQ047_mieshimo");
            Settle(g);
            BtFixture.Action(g);
            Assert.IsTrue(g.PlayerActionService.PlayCard(1, order.UID), g.TurnManager.LastPlayDenyReason);
            Settle(g);
            List<CardInstance> Tokens() => g.ZoneManager.GetZoneCards(CardZone.AreaZone, 1)
                .Where(c => c.PlayerTemplate?.UID == "TK008_xiejiaotu").ToList();
            Assert.AreEqual(3, Tokens().Count, driver.Trace);
            int mana = g.PlayerManager.GetAvailableMana(1);
            for (int round = 1; round <= 10; round++)
            {
                foreach (int n in new[] { 0, 1 })
                {
                    var pay = n == 0 && round > 1 ? rumor.SealedBy : Tokens().First();
                    Assert.IsTrue(Tokens().Contains(pay));
                    driver.Priority = new() { pay.UID };
                    Assert.IsTrue(g.TurnManager.ActivateAbilityWithChoicesAsync(1, mary.UID,
                        "XG013_2_CostReduceForBellOrBlood", null, -1).GetAwaiter().GetResult(), driver.Trace);
                    Settle(g);
                    Assert.IsFalse(Tokens().Contains(pay), driver.Trace);
                }
                Assert.AreEqual(CardZone.Hand, rumor.CurrentZone, driver.Trace);
                var host = Tokens().First();
                driver.Priority = new() { rumor.UID, host.UID };
                Assert.IsTrue(g.TurnManager.PlayWithExtraCostAsync(1, order.UID, null, null).GetAwaiter().GetResult(),
                    g.TurnManager.LastPlayDenyReason + driver.Trace);
                Settle(g);
                Assert.AreEqual(mana, g.PlayerManager.GetAvailableMana(1), "应叠加两次减费");
                Assert.AreEqual(host, rumor.SealedBy, driver.Trace);
                Assert.AreEqual(3 + round, Tokens().Count);
                Assert.IsTrue(Tokens().All(t => t.IsTapped));
                Assert.AreEqual(CardZone.Graveyard, order.CurrentZone);
                Assert.AreEqual(CardZone.AreaZone, boss.CurrentZone);
            }
            // 已经没有其它红色手牌。牺牲封印宿主，确认同一张灭世魔回手，再移走盖罗涅。
            driver.Priority = new() { rumor.SealedBy.UID };
            Assert.IsTrue(g.TurnManager.ActivateAbilityWithChoicesAsync(1, mary.UID,
                "XG013_2_CostReduceForBellOrBlood", null, -1).GetAwaiter().GetResult());
            Settle(g);
            Assert.AreEqual(CardZone.Hand, rumor.CurrentZone);
            g.ZoneManager.MoveToGraveyard(boss, 1);
            Assert.IsFalse(g.TurnManager.PlayCard(1, order.UID, null, null, null, -1, null, new[] { rumor.UID }));
            Assert.AreEqual(CardZone.Hand, rumor.CurrentZone);
        }

        [Scenario("SCN-BOT-GRAVE-CQ027-BQ085-JZ053")]
        public void TestGrave_CQ027_BQ085_JZ053() => GraveCycle("");
        [Scenario("SCN-BOT-GRAVE-CQ027-BQ085-JZ053-BQ086")]
        public void TestGrave_CQ027_BQ085_JZ053_BQ086() => GraveCycle("BQ086");
        [Scenario("SCN-BOT-GRAVE-CQ027-BQ085-JZ053-JZ056")]
        public void TestGrave_CQ027_BQ085_JZ053_JZ056() => GraveCycle("JZ056");
        [Scenario("SCN-BOT-GRAVE-CQ027-BQ085-JZ053-TARGETCHANGED")]
        public void TestGrave_CQ027_BQ085_JZ053_TargetChanged() => GraveCycle("changed");
        [Scenario("SCN-BOT-GRAVE-CQ027-BQ085-JZ053-THIRDGHOUL")]
        public void TestGrave_CQ027_BQ085_JZ053_ThirdGhoul() => GraveCycle("ghoul", "021");
        [Scenario("SCN-BOT-GRAVE-CQ027-BQ085-JZ053-ORDERS")]
        public void TestGrave_CQ027_BQ085_JZ053_Orders()
        {
            foreach (string order in new[] { "012", "021", "102", "120", "201", "210" })
                GraveCycle("order", order);
        }

        private static void GraveCycle(string extra, string order = "012")
        {
            var g = Table();
            string local = Area(g);
            var driver = TestGateway.InstallAny(g, new Driver());
            var dancer = Field(g, ChoiceSpecTextSource.LoadByCardId("JZ053"));
            var pile = Field(g, ChoiceSpecTextSource.LoadByCardId("BQ085"));
            var root = Field(g, ChoiceSpecTextSource.LoadByCardId("CQ027"));
            var body = Field(g, ChoiceSpecTextSource.LoadByCardId(extra == "ghoul" ? "BQ079" : "JC125"));
            Settle(g);
            var grave = BtFixture.Grave(g, root.PlayerTemplate);
            if (extra == "BQ086")
            {
                Field(g, ChoiceSpecTextSource.LoadByCardId("BQ086"));
                for (int i = 0; i < 6; i++) Field(g, body.PlayerTemplate, 2, i % 2);
            }
            CardInstance night = null;
            if (extra == "JZ056")
            {
                night = BtFixture.Hand(g, "JZ056_wangzhezhiye");
                driver.Priority = new() { "行尸" };
                Assert.IsTrue(g.PlayerActionService.PlayCard(1, night.UID, null, CouncilMarks.GetCouncil(g.ZoneManager, 1).UID));
            }
            Settle(g);
            BtFixture.Action(g);
            int mana = g.PlayerManager.GetAvailableMana(1);
            List<CardInstance> Roles(int seat) => g.ZoneManager.GetZoneCards(CardZone.AreaZone, seat).ToList();
            List<CardInstance> Zombies() => Roles(1).Where(c => c.PlayerTemplate?.UID == "TK001_xingshi").ToList();
            int start = Roles(1).Count;
            for (int round = 1; round <= (extra == "order" ? 1 : 8); round++)
            {
                var pay = round == 1 ? body : Zombies().First();
                var previous = Zombies().Where(c => c != pay).ToHashSet();
                // 骨根灵主的混乱使落点随机。萨迪金只看牺牲前实际位于本区的角色。
                int deathsHere = new[] { root, pile, pay }.Count(c => c.ZoneDetailId == local);
                int enemies = Roles(2).Count;
                int pileVersion = pile.VersionId;
                var costs = new[] { root.UID, pile.UID, pay.UID };
                driver.Priority = order.Select(i => costs[i - '0']).Append(local).ToList();
                Assert.IsTrue(g.TurnManager.ActivateAbilityWithChoicesAsync(1, grave.UID,
                    "CQ027_5_GraveyardActionSacrificeThree", null, -1).GetAwaiter().GetResult(), driver.Trace);
                Assert.AreEqual(CardZone.Graveyard, pile.CurrentZone, "骸堆已支付");
                Assert.AreEqual(CardZone.Graveyard, root.CurrentZone, "本轮场上骨根已支付");
                Assert.IsTrue(g.StackManager.Entries.Any(e => e.SourceCardUid == pile.UID &&
                    e.TargetCardUid == pile.UID), "骸堆在场触发并以自身墓地版本为目标 " + driver.Trace);
                if (extra == "changed")
                {
                    g.ZoneManager.MoveToHand(pile, 1);
                    g.ZoneManager.MoveToGraveyard(pile, 1);
                }
                Settle(g);
                Assert.AreEqual(CardZone.AreaZone, grave.CurrentZone, driver.Trace);
                Assert.AreEqual(CardZone.Graveyard, root.CurrentZone);
                if (extra == "changed")
                {
                    Assert.AreEqual(CardZone.Graveyard, pile.CurrentZone, "失效墓地版本不回场");
                    Assert.AreEqual(2, Zombies().Count, "主动移出墓地和骨根回场各触发一次尸舞");
                    return;
                }
                Assert.AreEqual(CardZone.AreaZone, pile.CurrentZone, order + " 第" + round + "轮骸堆自复活 " + driver.Trace);
                Assert.AreEqual(local, pile.ZoneDetailId);
                Assert.IsTrue(pile.IsTapped && pile.VersionId > pileVersion);
                Assert.AreEqual(CardZone.AreaZone, dancer.CurrentZone);
                Assert.AreEqual(2, Zombies().Count(c => !previous.Contains(c)), "尸舞应生成两个新行尸");
                Assert.AreEqual(start + round, Roles(1).Count, "每轮角色净增1");
                Assert.AreEqual(round + 1, Zombies().Count);
                Assert.AreEqual(mana, g.PlayerManager.GetAvailableMana(1));
                Assert.IsTrue(Zombies().All(c => c.IsTapped && c.OwnerId == 1 && c.ZoneDetailId == local));
                if (extra == "BQ086")
                {
                    Assert.AreEqual(System.Math.Max(0, enemies - deathsHere), Roles(2).Count, "每次同区死亡，敌方依次牺牲");
                    if (round >= 3) Assert.AreEqual(0, Roles(2).Count);
                }
                Assert.AreEqual(night == null ? 0 : round + 1, Zombies().Sum(c => IconCountRule.CountOnCard(c, "白星")));
                Assert.IsTrue(Zombies().All(c => c.CurrentDefense == (night == null ? 1 : 2)));
                (root, grave) = (grave, root);
            }
            if (night != null)
            {
                g.ZoneManager.MoveToHand(night, 1);
                Assert.IsTrue(Zombies().All(c => c.CurrentDefense == 1 && IconCountRule.CountOnCard(c, "白星") == 0));
            }
        }

        [Scenario("SCN-BOT-POISON-BQ082-SCHOLARSONLY")]
        public void TestPoison_BQ082_ScholarsOnly() => Poison(scholarsOnly: true);
        [Scenario("SCN-BOT-POISON-BQ082-MIXEDGRAVE")]
        public void TestPoison_BQ082_MixedGrave() => Poison();
        [Scenario("SCN-BOT-POISON-BQ082-LOSTTARGET")]
        public void TestPoison_BQ082_LostTarget() => Poison(interrupted: true);

        private static void Poison(bool scholarsOnly = false, bool interrupted = false)
        {
            var g = Table();
            var first = BtFixture.Hand(g, "BQ082_duyaozhuanjiasaibasidian");
            var second = BtFixture.Grave(g, first.PlayerTemplate);
            var scholar = BtFixture.Grave(g, ChoiceSpecTextSource.LoadByCardId("JC060"));
            var spell = BtFixture.Grave(g, ChoiceSpecTextSource.LoadByCardId("BQ089"));
            var outsider = g.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("JC125"), 2);
            g.ZoneManager.MoveToGraveyard(outsider, 2);
            var legal = scholarsOnly ? null : BtFixture.Grave(g, outsider.PlayerTemplate);
            var target = first.PlayerTemplate.EffectDataList.Single(e => e.EffectId.StartsWith("BQ082_2_")).Target;
            var offered = g.TurnManager.GetTargetUidsForSpec(target, first);
            string[] expected = scholarsOnly ? System.Array.Empty<string>() : new[] { legal.UID };
            Assert.IsTrue(offered.SequenceEqual(expected), "只允许本方墓地的非学者角色");
            Deck(g, "BH039");
            Deck(g, "BH039");
            Deck(g, "JC125", 2);
            Deck(g, "JC125", 2);
            var driver = TestGateway.InstallAny(g, new Driver { Priority = new() { second.UID, scholar.UID } });
            string local = Area(g);
            Assert.IsTrue(g.PlayerActionService.PlayCard(1, first.UID, local), g.TurnManager.LastPlayDenyReason);
            if (interrupted)
            {
                Invoke(g, "ResolveStackTop");
                Assert.IsTrue(g.StackManager.Entries.Any(e => e.SourceCardUid == first.UID));
                g.ZoneManager.MoveToHand(legal, 1);
                g.ZoneManager.MoveToGraveyard(legal, 1);
            }
            Settle(g);
            Assert.IsTrue(driver.PoisonOptions.SequenceEqual(expected), driver.Trace);
            Assert.AreEqual(1, driver.Wins, driver.Trace);
            Assert.AreEqual(0, driver.Sacrifices, "学者不能被毒药专家复活，也不会引发独有牺牲");
            Assert.AreEqual(CardZone.AreaZone, first.CurrentZone);
            foreach (var excluded in new[] { second, scholar, spell, outsider })
                Assert.AreEqual(CardZone.Graveyard, excluded.CurrentZone);
            if (scholarsOnly) return;
            Assert.AreEqual(interrupted ? CardZone.Graveyard : CardZone.AreaZone, legal.CurrentZone);
            if (!interrupted)
            {
                Assert.AreEqual(local, legal.ZoneDetailId);
                Assert.IsTrue(legal.IsTapped);
            }
        }
    }
}
