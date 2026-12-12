using Godot.Collections;
using Script.Data.Effects;
using Script.Enums;

namespace Script.Tests
{
    public class BtPrintedDomainTests : TestRunner
    {
        [Scenario("SCN-JC-ADMIT-060-AURA")]
        public void TestT01_印刷无领域但当前获得领域仍受真实顾问影响()
        {
            var g = JzWmFixture.Game();
            var target = JzWmFixture.Field(g, JzWmFixture.Probe("bt-no-printed-domain"));
            target.Grant("MagicDomain", "Blood", 1);
            JzWmFixture.Field(g, JzWmFixture.Load("JC", "JC060_shenmixueguwen"));
            Assert.AreEqual(1, target.CurrentStrength, "印刷无领域，当前额外领域不能排除顾问黑刀");
            Assert.IsTrue(target.HasMagicDomain(MagicDomain.Mind), "仍获得心领域");
            Assert.IsTrue(target.HasMagicDomain(MagicDomain.Blood), "不移除别的来源授予的领域");
        }

        [Scenario("SCN-JC-ADMIT-060-AURA")]
        public void TestT01_印刷有领域但当前被抑制不受真实顾问影响()
        {
            var g = JzWmFixture.Game(); var printed = JzWmFixture.Probe("bt-printed-domain");
            printed.MagicDomains.Add(MagicDomain.Blood);
            var target = JzWmFixture.Field(g, printed); target.SuppressAllDomains();
            JzWmFixture.Field(g, JzWmFixture.Load("JC", "JC060_shenmixueguwen"));
            Assert.AreEqual(0, target.CurrentStrength, "领域被抑制不改变印刷资格，不能获得黑刀");
        }

        public void TestT01_旧实例无领域字段保持原行为()
        {
            var g = JzWmFixture.Game();
            var currentDomain = JzWmFixture.Field(g, JzWmFixture.Probe("bt-old-current"));
            currentDomain.Grant("MagicDomain", "Blood", 1);
            var printed = JzWmFixture.Probe("bt-old-suppressed"); printed.MagicDomains.Add(MagicDomain.Blood);
            var suppressed = JzWmFixture.Field(g, printed); suppressed.SuppressAllDomains();
            var oldAura = JzWmFixture.Probe("bt-old-aura");
            oldAura.EffectDataList.Add(new EffectData
            {
                EffectId = "bt-old-aura", Timing = EffectTiming.Continuous, IsAura = true,
                AuraRequiresNoDomain = true,
                ContinuousGrants = new Array<EffectGrant> { new EffectGrant { Kind = "Attribute", Value = "战斗", Amount = 2 } }
            });
            JzWmFixture.Field(g, oldAura);
            Assert.AreEqual(0, currentDomain.CurrentStrength, "旧字段仍按当前领域排除");
            Assert.AreEqual(2, suppressed.CurrentStrength, "旧字段仍按当前空领域放行");
        }
    }
}
