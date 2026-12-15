using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using static Script.Tests.JzWmFixture;

namespace Script.Tests
{
    public sealed partial class BotCombinationTests
    {
        private static void Aura(string code, string partner, bool combined = false)
        {
            var g = BtFixture.Game();
            if (partner is "WM048" or "CQ021")
                CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, CouncilMarks.Secret, 1);
            var ally = Unit(g, partner);
            // 独有角色不能用另一张同名牌作对照。外区和敌方用同样具备声望的非独有角色。
            string control = partner == "JC076" ? "LC005" : "JC076";
            var enemy = Unit(g, control, 2);
            var far = Unit(g, control, 1, 1);
            int outside = far.CurrentDefense;
            int baseline = ally.CurrentDefense;
            bool local = code == "JC059";
            bool barrier = code == "XQ031";
            if (!local) Assert.IsTrue(ally.HasActiveKeyword("声望"), "受益者须有声望");
            void Check(bool present, int extra = 0)
            {
                int delta = present ? 1 : 0;
                Assert.AreEqual(baseline + delta + extra, ally.CurrentDefense, "本区受益者");
                Assert.AreEqual(outside + (local ? 0 : delta), far.CurrentDefense, "外区角色");
                Assert.AreEqual(outside, enemy.CurrentDefense, "敌方角色");
                Assert.AreEqual(present && barrier, TargetValidity.IsBarrierBlocking(ally, 2), "屏障");
            }
            Check(false);
            var provider = Unit(g, code);
            Check(true);
            if (combined)
            {
                var guard = Unit(g, "JC059");
                Check(true, 1);
                g.ZoneManager.MoveToHand(provider, 1);
                Check(false, 1);
                g.ZoneManager.MoveToArea(provider, Area(g), 1);
                Check(true, 1);
                g.ZoneManager.MoveToHand(guard, 1);
            }
            else if (local)
            {
                g.ZoneManager.MoveToArea(provider, Area(g, 1), 1);
                Assert.AreEqual(baseline, ally.CurrentDefense, "换区应失去加成");
                Assert.AreEqual(outside + 1, far.CurrentDefense, "换区应转移加成");
                g.ZoneManager.MoveToArea(provider, Area(g), 1);
            }
            Check(true);
            g.ZoneManager.MoveToGraveyard(provider, 1);
            Check(false);
        }

        private static int Blades(CardInstance c)
            => IconCountRule.CountOnCard(c, "黑刀") + IconCountRule.CountOnCard(c, "白刀");

        private static void Mist(string partner, bool withGear = false)
        {
            var g = BtFixture.Game();
            var ally = Unit(g, partner);
            var other = Unit(g, partner, 2, 1);
            int defense = ally.CurrentDefense, blades = Blades(ally);
            Assert.IsTrue(blades > 0, "须有可移除的刀图标");
            var council = CouncilMarks.GetCouncil(g.ZoneManager, 1);
            var mist = Cast(g, "XQ030", null, council);
            Assert.AreEqual(0, Blades(ally), "失去全部刀图标");
            Assert.AreEqual(defense + 1, ally.CurrentDefense, "迷雾防御");
            Assert.AreEqual(blades, Blades(other), "敌方图标");
            var gear = withGear ? Cast(g, "BH013", null, ally) : null;
            Assert.AreEqual(0, Blades(ally), "封锁中不得从附属获得刀");
            g.ZoneManager.MoveToGraveyard(mist, 1);
            Assert.AreEqual(blades + (withGear ? 1 : 0), Blades(ally), "恢复印刷及附属图标");
            if (withGear)
            {
                g.ZoneManager.AttachAndRegister(mist, council);
                Assert.AreEqual(0, Blades(ally), "先有附属再封锁");
                g.ZoneManager.MoveToGraveyard(gear, 1);
                Assert.AreEqual(0, Blades(ally), "封锁内移除附属");
                g.ZoneManager.MoveToGraveyard(mist, 1);
            }
            Assert.AreEqual(defense, ally.CurrentDefense, "防御恢复");
            Assert.AreEqual(blades, Blades(ally), "原始图标");
        }

        private static void Bond(string code, string partner, bool dispel = false)
        {
            var g = BtFixture.Game();
            var host = Unit(g, partner);
            var other = Unit(g, partner == "JC125" ? "JC076" : "JC125", 1, 1);
            Settle(g);
            int outside = other.CurrentDefense;
            int defense = host.CurrentDefense, blades = Blades(host);
            int bonus = code switch { "JC089" => -1, "BH014" => 1, _ => 2 };
            int icons = code switch { "BH013" => 1, "BH014" => 0, _ => 2 };
            bool criminal = host.HasSubCategory("罪犯"), fame = host.HasActiveKeyword("声望");
            void Check(bool present)
            {
                Assert.AreEqual(defense + (present ? bonus : 0), host.CurrentDefense, "宿主防御");
                Assert.AreEqual(blades + (present ? icons : 0), Blades(host), "宿主刀图标");
                Assert.AreEqual(outside, other.CurrentDefense, "非宿主不受影响");
                Assert.AreEqual(criminal || present && code == "WM064", host.HasSubCategory("罪犯"), "罪犯类别");
                Assert.AreEqual(fame || present && code == "WM064", host.HasActiveKeyword("声望"), "声望");
            }
            Check(false);
            var gear = Cast(g, code, null, host);
            Assert.AreEqual(host.UID, gear.AttachedTo?.UID, "宿主身份");
            Check(true);
            if (dispel)
            {
                g.PlayerManager.GrantTemporaryMana(1, 3);
                Cast(g, "JC107", null, gear);
                Assert.AreEqual(CardZone.Graveyard, gear.CurrentZone, "先消灭附属");
                Check(false);
                Assert.AreEqual(CardZone.AreaZone, host.CurrentZone, "宿主仍在场");
            }
            else
            {
                g.ZoneManager.MoveToHand(gear, 1);
                Check(false);
            }
            g.ZoneManager.AttachAndRegister(gear, host);
            Check(true);
            g.ZoneManager.MoveToHand(host, 1);
            Assert.AreEqual(CardZone.Graveyard, gear.CurrentZone, "先移走宿主，附属连带进墓");
            Assert.IsTrue(gear.AttachedTo == null, "解除结附");
            g.ZoneManager.MoveToArea(host, Area(g), 1);
            Check(false);
        }

        [Scenario("SCN-BOT-PAIR-JC059-JC125")]
        public void TestPair_JC059_JC125() => Aura("JC059", "JC125");
        [Scenario("SCN-BOT-PAIR-JC059-BH039")]
        public void TestPair_JC059_BH039() => Aura("JC059", "BH039");
        [Scenario("SCN-BOT-PAIR-JC059-BH021")]
        public void TestPair_JC059_BH021() => Aura("JC059", "BH021");
        [Scenario("SCN-BOT-PAIR-JC059-JC084")]
        public void TestPair_JC059_JC084() => Aura("JC059", "JC084");
        [Scenario("SCN-BOT-PAIR-JC059-LC006")]
        public void TestPair_JC059_LC006() => Aura("JC059", "LC006");
        [Scenario("SCN-BOT-PAIR-JC059-WM077")]
        public void TestPair_JC059_WM077() => Aura("JC059", "WM077");
        [Scenario("SCN-BOT-PAIR-JC059-JC057")]
        public void TestPair_JC059_JC057() => Aura("JC059", "JC057");
        [Scenario("SCN-BOT-PAIR-JC059-XQ051")]
        public void TestPair_JC059_XQ051() => Aura("JC059", "XQ051");
        [Scenario("SCN-BOT-PAIR-JC059-LC005")]
        public void TestPair_JC059_LC005() => Aura("JC059", "LC005");
        [Scenario("SCN-BOT-PAIR-JC059-XG022")]
        public void TestPair_JC059_XG022() => Aura("JC059", "XG022");
        [Scenario("SCN-BOT-PAIR-JC059-JC076")]
        public void TestPair_JC059_JC076() => Aura("JC059", "JC076");
        [Scenario("SCN-BOT-PAIR-JC059-JC080")]
        public void TestPair_JC059_JC080() => Aura("JC059", "JC080");
        [Scenario("SCN-BOT-PAIR-XG017-JC076")]
        public void TestPair_XG017_JC076() => Aura("XG017", "JC076");
        [Scenario("SCN-BOT-TRIPLE-XG017-JC076-JC059")]
        public void TestTriple_XG017_JC076_JC059() => Aura("XG017", "JC076", true);
        [Scenario("SCN-BOT-PAIR-XG017-JC080")]
        public void TestPair_XG017_JC080() => Aura("XG017", "JC080");
        [Scenario("SCN-BOT-TRIPLE-XG017-JC080-JC059")]
        public void TestTriple_XG017_JC080_JC059() => Aura("XG017", "JC080", true);
        [Scenario("SCN-BOT-PAIR-XG017-XQ051")]
        public void TestPair_XG017_XQ051() => Aura("XG017", "XQ051");
        [Scenario("SCN-BOT-TRIPLE-XG017-XQ051-JC059")]
        public void TestTriple_XG017_XQ051_JC059() => Aura("XG017", "XQ051", true);
        [Scenario("SCN-BOT-PAIR-XG017-LC005")]
        public void TestPair_XG017_LC005() => Aura("XG017", "LC005");
        [Scenario("SCN-BOT-TRIPLE-XG017-LC005-JC059")]
        public void TestTriple_XG017_LC005_JC059() => Aura("XG017", "LC005", true);
        [Scenario("SCN-BOT-PAIR-XG017-XG022")]
        public void TestPair_XG017_XG022() => Aura("XG017", "XG022");
        [Scenario("SCN-BOT-PAIR-XG017-BH042")]
        public void TestPair_XG017_BH042() => Aura("XG017", "BH042");
        [Scenario("SCN-BOT-PAIR-XG017-JC011")]
        public void TestPair_XG017_JC011() => Aura("XG017", "JC011");
        [Scenario("SCN-BOT-PAIR-XG017-JC067")]
        public void TestPair_XG017_JC067() => Aura("XG017", "JC067");
        [Scenario("SCN-BOT-PAIR-XQ031-JC076")]
        public void TestPair_XQ031_JC076() => Aura("XQ031", "JC076");
        [Scenario("SCN-BOT-TRIPLE-XQ031-JC076-JC059")]
        public void TestTriple_XQ031_JC076_JC059() => Aura("XQ031", "JC076", true);
        [Scenario("SCN-BOT-PAIR-XQ031-JC080")]
        public void TestPair_XQ031_JC080() => Aura("XQ031", "JC080");
        [Scenario("SCN-BOT-TRIPLE-XQ031-JC080-JC059")]
        public void TestTriple_XQ031_JC080_JC059() => Aura("XQ031", "JC080", true);
        [Scenario("SCN-BOT-PAIR-XQ031-XQ051")]
        public void TestPair_XQ031_XQ051() => Aura("XQ031", "XQ051");
        [Scenario("SCN-BOT-TRIPLE-XQ031-XQ051-JC059")]
        public void TestTriple_XQ031_XQ051_JC059() => Aura("XQ031", "XQ051", true);
        [Scenario("SCN-BOT-PAIR-XQ031-LC005")]
        public void TestPair_XQ031_LC005() => Aura("XQ031", "LC005");
        [Scenario("SCN-BOT-TRIPLE-XQ031-LC005-JC059")]
        public void TestTriple_XQ031_LC005_JC059() => Aura("XQ031", "LC005", true);
        [Scenario("SCN-BOT-PAIR-XQ031-XG022")]
        public void TestPair_XQ031_XG022() => Aura("XQ031", "XG022");
        [Scenario("SCN-BOT-PAIR-XQ031-BH042")]
        public void TestPair_XQ031_BH042() => Aura("XQ031", "BH042");
        [Scenario("SCN-BOT-PAIR-XQ031-WM048")]
        public void TestPair_XQ031_WM048() => Aura("XQ031", "WM048");
        [Scenario("SCN-BOT-PAIR-XQ031-CQ021")]
        public void TestPair_XQ031_CQ021() => Aura("XQ031", "CQ021");
        [Scenario("SCN-BOT-PAIR-XQ030-BH002")]
        public void TestPair_XQ030_BH002() => Mist("BH002");
        [Scenario("SCN-BOT-TRIPLE-XQ030-BH002-BH013")]
        public void TestTriple_XQ030_BH002_BH013() => Mist("BH002", true);
        [Scenario("SCN-BOT-PAIR-XQ030-BH007")]
        public void TestPair_XQ030_BH007() => Mist("BH007");
        [Scenario("SCN-BOT-TRIPLE-XQ030-BH007-BH013")]
        public void TestTriple_XQ030_BH007_BH013() => Mist("BH007", true);
        [Scenario("SCN-BOT-PAIR-XQ030-BH008")]
        public void TestPair_XQ030_BH008() => Mist("BH008");
        [Scenario("SCN-BOT-TRIPLE-XQ030-BH008-BH013")]
        public void TestTriple_XQ030_BH008_BH013() => Mist("BH008", true);
        [Scenario("SCN-BOT-PAIR-XQ030-BH010")]
        public void TestPair_XQ030_BH010() => Mist("BH010");
        [Scenario("SCN-BOT-TRIPLE-XQ030-BH010-BH013")]
        public void TestTriple_XQ030_BH010_BH013() => Mist("BH010", true);
        [Scenario("SCN-BOT-PAIR-XQ030-BH011")]
        public void TestPair_XQ030_BH011() => Mist("BH011");
        [Scenario("SCN-BOT-PAIR-XQ030-BH016")]
        public void TestPair_XQ030_BH016() => Mist("BH016");
        [Scenario("SCN-BOT-PAIR-XQ030-BH017")]
        public void TestPair_XQ030_BH017() => Mist("BH017");
        [Scenario("SCN-BOT-PAIR-XQ030-JC084")]
        public void TestPair_XQ030_JC084() => Mist("JC084");
        [Scenario("SCN-BOT-PAIR-BH013-JC125")]
        public void TestPair_BH013_JC125() => Bond("BH013", "JC125");
        [Scenario("SCN-BOT-TRIPLE-BH013-JC125-JC107")]
        public void TestTriple_BH013_JC125_JC107() => Bond("BH013", "JC125", true);
        [Scenario("SCN-BOT-PAIR-BH013-BH039")]
        public void TestPair_BH013_BH039() => Bond("BH013", "BH039");
        [Scenario("SCN-BOT-TRIPLE-BH013-BH039-JC107")]
        public void TestTriple_BH013_BH039_JC107() => Bond("BH013", "BH039", true);
        [Scenario("SCN-BOT-PAIR-BH013-JC084")]
        public void TestPair_BH013_JC084() => Bond("BH013", "JC084");
        [Scenario("SCN-BOT-PAIR-BH013-LC006")]
        public void TestPair_BH013_LC006() => Bond("BH013", "LC006");
        [Scenario("SCN-BOT-PAIR-BH013-WM077")]
        public void TestPair_BH013_WM077() => Bond("BH013", "WM077");
        [Scenario("SCN-BOT-PAIR-BH013-JC057")]
        public void TestPair_BH013_JC057() => Bond("BH013", "JC057");
        [Scenario("SCN-BOT-PAIR-BH013-XQ051")]
        public void TestPair_BH013_XQ051() => Bond("BH013", "XQ051");
        [Scenario("SCN-BOT-PAIR-BH013-JC076")]
        public void TestPair_BH013_JC076() => Bond("BH013", "JC076");
        [Scenario("SCN-BOT-PAIR-BH014-JC125")]
        public void TestPair_BH014_JC125() => Bond("BH014", "JC125");
        [Scenario("SCN-BOT-TRIPLE-BH014-JC125-JC107")]
        public void TestTriple_BH014_JC125_JC107() => Bond("BH014", "JC125", true);
        [Scenario("SCN-BOT-PAIR-BH014-BH021")]
        public void TestPair_BH014_BH021() => Bond("BH014", "BH021");
        [Scenario("SCN-BOT-TRIPLE-BH014-BH021-JC107")]
        public void TestTriple_BH014_BH021_JC107() => Bond("BH014", "BH021", true);
        [Scenario("SCN-BOT-PAIR-BH014-JC084")]
        public void TestPair_BH014_JC084() => Bond("BH014", "JC084");
        [Scenario("SCN-BOT-PAIR-BH014-LC006")]
        public void TestPair_BH014_LC006() => Bond("BH014", "LC006");
        [Scenario("SCN-BOT-PAIR-BH014-WM077")]
        public void TestPair_BH014_WM077() => Bond("BH014", "WM077");
        [Scenario("SCN-BOT-PAIR-BH014-JC057")]
        public void TestPair_BH014_JC057() => Bond("BH014", "JC057");
        [Scenario("SCN-BOT-PAIR-BH014-XQ051")]
        public void TestPair_BH014_XQ051() => Bond("BH014", "XQ051");
        [Scenario("SCN-BOT-PAIR-BH014-JC076")]
        public void TestPair_BH014_JC076() => Bond("BH014", "JC076");
        [Scenario("SCN-BOT-PAIR-JC089-JC059")]
        public void TestPair_JC089_JC059() => Bond("JC089", "JC059");
        [Scenario("SCN-BOT-TRIPLE-JC089-JC059-JC107")]
        public void TestTriple_JC089_JC059_JC107() => Bond("JC089", "JC059", true);
        [Scenario("SCN-BOT-PAIR-JC089-WM013")]
        public void TestPair_JC089_WM013() => Bond("JC089", "WM013");
        [Scenario("SCN-BOT-TRIPLE-JC089-WM013-JC107")]
        public void TestTriple_JC089_WM013_JC107() => Bond("JC089", "WM013", true);
        [Scenario("SCN-BOT-PAIR-JC089-WM080")]
        public void TestPair_JC089_WM080() => Bond("JC089", "WM080");
        [Scenario("SCN-BOT-PAIR-JC089-LC006")]
        public void TestPair_JC089_LC006() => Bond("JC089", "LC006");
        [Scenario("SCN-BOT-PAIR-JC089-JC080")]
        public void TestPair_JC089_JC080() => Bond("JC089", "JC080");
        [Scenario("SCN-BOT-PAIR-JC089-BH042")]
        public void TestPair_JC089_BH042() => Bond("JC089", "BH042");
        [Scenario("SCN-BOT-PAIR-JC089-JC011")]
        public void TestPair_JC089_JC011() => Bond("JC089", "JC011");
        [Scenario("SCN-BOT-PAIR-JC089-XQ022")]
        public void TestPair_JC089_XQ022() => Bond("JC089", "XQ022");
        [Scenario("SCN-BOT-PAIR-WM064-JC125")]
        public void TestPair_WM064_JC125() => Bond("WM064", "JC125");
        [Scenario("SCN-BOT-TRIPLE-WM064-JC125-JC107")]
        public void TestTriple_WM064_JC125_JC107() => Bond("WM064", "JC125", true);
        [Scenario("SCN-BOT-PAIR-WM064-BH039")]
        public void TestPair_WM064_BH039() => Bond("WM064", "BH039");
        [Scenario("SCN-BOT-TRIPLE-WM064-BH039-JC107")]
        public void TestTriple_WM064_BH039_JC107() => Bond("WM064", "BH039", true);
        [Scenario("SCN-BOT-PAIR-WM064-JC084")]
        public void TestPair_WM064_JC084() => Bond("WM064", "JC084");
        [Scenario("SCN-BOT-PAIR-WM064-LC006")]
        public void TestPair_WM064_LC006() => Bond("WM064", "LC006");
        [Scenario("SCN-BOT-PAIR-WM064-WM077")]
        public void TestPair_WM064_WM077() => Bond("WM064", "WM077");
        [Scenario("SCN-BOT-PAIR-WM064-JC057")]
        public void TestPair_WM064_JC057() => Bond("WM064", "JC057");
        [Scenario("SCN-BOT-PAIR-WM064-XQ051")]
        public void TestPair_WM064_XQ051() => Bond("WM064", "XQ051");
        [Scenario("SCN-BOT-PAIR-WM064-JC076")]
        public void TestPair_WM064_JC076() => Bond("WM064", "JC076");
    }
}
