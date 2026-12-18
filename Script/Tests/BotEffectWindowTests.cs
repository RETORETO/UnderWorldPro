using System.Linq;
using Script.Manager;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using static Script.Tests.JzWmFixture;

namespace Script.Tests
{
    // 固定环境向正式事件总线发事件。通过栈结算并读取实际区域和数值，禁止直接执行效果。
    public sealed class BotEffectWindowTests : TestRunner
    {
        private static int HandCount(GameInitializer g) => g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count;
        private static void Aim(GameInitializer g, string uid) =>
            TestGateway.Install(g, new AutoAnswerGateway { PreferUid = uid });

        public void TestJC048_CountAfterPlacementThenSacrifice()
        {
            var g = BtFixture.Game();
            var glass = g.CardManager.CreateCardInstance(Load("JC", "JC048_zuzhoushalou"), 1);
            g.ZoneManager.MoveToAttachedZone(glass, Area(g), 1);
            var one = Field(g, Probe("one"));
            var two = Field(g, Probe("two"), 2);
            var remote = Field(g, Probe("remote"), 1, 1);
            g.CardManager.AddCounter(glass, "时间标志", 2);
            g.TurnManager.EmitPoints.OnTurnStarted();
            Settle(g);
            Assert.AreEqual(3, one.Damage);
            Assert.AreEqual(3, two.Damage);
            Assert.AreEqual(0, remote.Damage);
            Assert.AreEqual(CardZone.Graveyard, glass.CurrentZone);
        }

        public void TestJC127_RemoveBothMarksThenDestroy()
        {
            var g = BtFixture.Game();
            var mine = Field(g, Probe("mine"));
            var enemy = Field(g, Probe("enemy"), 2);
            var remote = Field(g, Probe("remote"), 1, 1);
            var spell = BtFixture.Hand(g, "JC127_zhongju");
            g.CardManager.AddCounter(mine, "时间标志", 1);
            g.CardManager.AddCounter(enemy, "时间标志", 2);
            g.AreaManager.AddPowerMark(Area(g), 1, 2);
            g.AreaManager.AddPowerMark(Area(g), 2, 1);
            Aim(g, Area(g));
            g.PlayerManager.GrantTemporaryMana(1, 6);
            Assert.IsTrue(g.PlayerActionService.PlayCard(1, spell.UID, Area(g)));
            Settle(g);
            Assert.AreEqual(0, g.AreaManager.GetPowerMark(Area(g), 1));
            Assert.AreEqual(0, g.AreaManager.GetPowerMark(Area(g), 2));
            Assert.AreEqual(CardZone.Graveyard, mine.CurrentZone);
            Assert.AreEqual(CardZone.Graveyard, enemy.CurrentZone);
            Assert.AreEqual(CardZone.AreaZone, remote.CurrentZone);
        }

        public void TestWM067_SealThenTapAndDrawWithSecret()
        {
            var g = BtFixture.Game();
            var source = Field(g, Load("WM", "WM067_jianmingtubianti"));
            var icon = Probe("eye");
            icon.Investigation = 1;
            var enemy = Field(g, icon, 2);
            CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, CouncilMarks.Secret, 1);
            var before = HandCount(g);
            var skill = BtFixture.Effect(source, "WM067_3_QuickSealOntoIconCharacter");
            Assert.IsTrue(g.EffectEngine.ActivateAbility(source, skill, enemy));
            Settle(g);
            Assert.AreEqual(CardZone.SealedZone, source.CurrentZone);
            Assert.AreEqual(enemy.UID, source.SealedBy.UID);
            Assert.IsTrue(enemy.IsTapped);
            Assert.AreEqual(before + 1, HandCount(g));
        }

        public void TestWM024_LethalStrikeOnRenownDraws()
        {
            var g = BtFixture.Game();
            var source = Field(g, Load("WM", "WM024_alamuteshashou"));
            CouncilMarks.Add(g.ZoneManager, g.CardManager, 2, CouncilMarks.Exposed, 2);
            var t = Probe("renown");
            t.Defense = 2;
            t.EffectDataList.Add(KeywordEffects.RenownKeyword());
            var victim = Field(g, t, 2);
            Aim(g, victim.UID);
            int before = HandCount(g);
            g.TurnManager.EmitPoints.UncoverTrigger(source, 1, Area(g));
            Settle(g);
            Assert.AreEqual(CardZone.Graveyard, victim.CurrentZone);
            Assert.AreEqual(before + 1, HandCount(g));
        }

        public void TestJZ044_OnlyLocalCriminalThenDraw()
        {
            var g = BtFixture.Game();
            var criminal = Field(g, Probe("local", "罪犯"), 2);
            var remote = Field(g, Probe("remote", "罪犯"), 2, 1);
            Aim(g, criminal.UID);
            int before = HandCount(g);
            Field(g, Load("JZ", "JZ044_luoshanjixunjing"));
            Settle(g);
            Assert.IsTrue(criminal.IsCovert);
            Assert.IsFalse(remote.IsCovert);
            Assert.AreEqual(before + 1, HandCount(g));
        }

        public void TestXQ006_SealOnlyLocalTappedTarget()
        {
            var g = BtFixture.Game();
            var victim = Field(g, Probe("tapped"), 2);
            var ready = Field(g, Probe("ready"), 2);
            victim.SetTapped(true);
            Aim(g, victim.UID);
            Field(g, Load("XQ", "XQ006_rumengdefeinandier"));
            Settle(g);
            Assert.AreEqual(CardZone.SealedZone, victim.CurrentZone);
            Assert.AreEqual(CouncilMarks.GetCouncil(g.ZoneManager, 1).UID, victim.SealedBy.UID);
            Assert.AreEqual(CardZone.AreaZone, ready.CurrentZone);
        }

        public void TestLC002_WinnerMustBeLocal()
        {
            var g = BtFixture.Game();
            Field(g, Load("LC", "LC002_chenganguohuangque"));
            g.TurnManager.EmitPoints.OnCombatWon(1, Area(g, 1));
            Settle(g);
            Assert.AreEqual(0, g.AreaManager.GetPowerMark(Area(g, 1), 1));
            g.TurnManager.EmitPoints.OnCombatWon(1, Area(g));
            Settle(g);
            Assert.AreEqual(1, g.AreaManager.GetPowerMark(Area(g), 1));
        }

        public void TestCQ027_GraveReturnCreatesOneZombie()
        {
            var g = BtFixture.Game();
            var source = Field(g, Load("CQ", "CQ027_gugenlingzhu"));
            var buried = BtFixture.Grave(g, Probe("buried"));
            Aim(g, buried.UID);
            var count = g.ZoneManager.GetZoneCards(CardZone.AreaZone, 1).Count;
            g.TurnManager.EmitPoints.OnTurnStarted();
            Settle(g);
            Assert.AreEqual(CardZone.Deck, buried.CurrentZone);
            Assert.AreEqual(count + 1, g.ZoneManager.GetZoneCards(CardZone.AreaZone, 1).Count);
            Assert.IsTrue(g.ZoneManager.GetZoneCards(CardZone.AreaZone, 1)
                .Any(c => c.Template.UID.StartsWith("TK001_") && c.ZoneDetailId == source.ZoneDetailId));
        }

        public void TestCQ010_HandLeadAtTurnStart()
        {
            var g = BtFixture.Game();
            Field(g, Load("CQ", "CQ010_zhusudelanapishentimu"));
            Settle(g);
            while (HandCount(g) <= g.ZoneManager.GetZoneCards(CardZone.Hand, 2).Count)
                BtFixture.Hand(g, "JC125_wuzhiluren");
            Aim(g, Area(g));
            g.TurnManager.EmitPoints.OnTurnStarted();
            Settle(g);
            Assert.AreEqual(1, g.AreaManager.GetPowerMark(Area(g), 1));
        }

        public void TestCQ021_DeathUsesIconSnapshot()
        {
            var g = BtFixture.Game();
            var source = Field(g, Load("CQ", "CQ021_sheshengrengongtailang"));
            CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, CouncilMarks.Secret, 1);
            g.CardManager.AddCounter(source, "黑刀", 2);
            int blades = IconCountRule.CountPrintedOnCard(source, "黑刀,白刀") + 2;
            int before = HandCount(g);
            g.CardManager.DestroyInstance(source, 2);
            Settle(g);
            Assert.AreEqual(before + blades, HandCount(g));
        }

        public void TestCQ013_DoomsdayDestroyedAreaGetsMark()
        {
            var g = BtFixture.Game();
            g.ZoneManager.ClearCouncilZone(1);
            var council = new CouncilCardData { CardName = "末日钟", UID = "test_clock" };
            g.ZoneManager.MoveToCouncil(g.CardManager.CreateCardInstance(council, 1), 1);
            g.AreaManager.AddDestroyMark(Area(g, 1));
            Aim(g, Area(g, 1));
            Field(g, Load("CQ", "CQ013_mingdingdeweierdandi"));
            Settle(g);
            Assert.AreEqual(1, g.AreaManager.GetPowerMark(Area(g, 1), 1));
            Assert.AreEqual(1, g.AreaManager.GetDestroyMarkCount(Area(g, 1)));
        }

        public void TestCQ032_SealNightmareBeforeTakingControl()
        {
            var g = BtFixture.Game();
            Field(g, Load("CQ", "CQ032_xunyoudeligelaituo"));
            Settle(g);
            var enemy = Field(g, Probe("enemy"), 2);
            var nightmare = BtFixture.Grave(g, Probe("nightmare", "梦魇"));
            Aim(g, nightmare.UID);
            int before = enemy.VersionId;
            g.TurnManager.EmitPoints.SecretDuelWon(1);
            Settle(g);
            Assert.AreEqual(CardZone.SealedZone, nightmare.CurrentZone);
            Assert.AreEqual(enemy.UID, nightmare.SealedBy.UID);
            Assert.AreEqual(1, enemy.ControllerId);
            Assert.AreEqual(before, enemy.VersionId, "格莱托的夺控不变版，前段刚附着的封印也不会回手");
            g.EffectEngine.ExpireTurnEndEffects(g.TurnManager.TurnCount);
            Assert.AreEqual(2, enemy.ControllerId);
            Assert.AreEqual(before, enemy.VersionId);
            Assert.AreEqual(enemy, nightmare.SealedBy, "归还也不解除封印");
        }

        public void TestCQ006_FriendlySpellCreatesOneToken()
        {
            var g = BtFixture.Game();
            Field(g, Load("CQ", "CQ006_maibunvwang"));
            var spell = new PlayerCardData { UID = "test_spell", CardName = "test_spell",
                CategoryFlag = CardCategory.Sorcery, Cost = 0, _effectsInjected = true };
            spell.SubCategories.Add("法术");
            spell.EffectDataList.Add(new EffectData { EffectId = "spell_noop", Timing = EffectTiming.OnSorceryCast,
                Target = new TargetSpec { Kind = TargetKind.None },
                Actions = new Godot.Collections.Array<EffectAction>() });
            var c = g.CardManager.CreateCardInstance(spell, 1);
            g.ZoneManager.MoveToHand(c, 1);
            Aim(g, Area(g));
            int before = g.ZoneManager.GetZoneCards(CardZone.AreaZone, 1).Count;
            Assert.IsTrue(g.PlayerActionService.PlayCard(1, c.UID));
            Settle(g);
            Assert.AreEqual(before + 1, g.ZoneManager.GetZoneCards(CardZone.AreaZone, 1).Count);
        }
    }
}
