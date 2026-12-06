using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    public class HostSubCategoryPrereqTests : TestRunner
    {
        private static (GameInitializer G, CardInstance Host, CardInstance Buff) Setup(bool isHost)
        {
            var g = JzWmFixture.Game();
            var t = JzWmFixture.Probe("host", isHost ? "宿主" : "人类");
            var host = JzWmFixture.Field(g, t);
            var buff = g.CardManager.CreateCardInstance(JzWmFixture.Load("WM", "WM075_diliugan"), 1);
            g.ZoneManager.AttachAndRegister(buff, host);
            return (g, host, buff);
        }
        private static int Icons(CardInstance card, string icons) => IconCountRule.CountOnCard(card, icons);
        public void TestWM075_非宿主只获得白眼且数值生效()
        {
            var (g, host, _) = Setup(false);
            Assert.AreEqual(1, Icons(host, "白眼"), "白眼不是仅展示关键词");
            Assert.AreEqual(0, Icons(host, "黑眼"), "非宿主不同时拿黑眼");
        }
        public void TestWM075_宿主只获得黑眼且数值生效()
        {
            var (g, host, _) = Setup(true);
            Assert.AreEqual(1, Icons(host, "黑眼"), "宿主拿黑眼");
            Assert.AreEqual(0, Icons(host, "白眼"), "不叠加无条件白眼");
        }
        [Scenario("SCN-WM075-WIRING-E5072DF35D")]
        [Scenario("SCN-WM075-BOUNDARY-E5072DF35D")]
        [Scenario("SCN-WM075-WIRING-AF24B1CE93")]
        [Scenario("SCN-WM075-BOUNDARY-AF24B1CE93")]
        public void TestWM075_类别变化双向切换且反复重算不叠加()
        {
            var (g, host, _) = Setup(false);
            host.Grant("SubCategory", "宿主");
            for (int i = 0; i < 3; i++) g.EffectEngine.ReevaluatePrereqs(1);
            Assert.AreEqual(1, Icons(host, "黑眼"), "获得宿主后切黑眼且不重复累加");
            Assert.AreEqual(0, Icons(host, "白眼"), "旧白眼撤销");
            host.Revoke("SubCategory", "宿主"); g.EffectEngine.ReevaluatePrereqs(1);
            Assert.AreEqual(0, Icons(host, "黑眼"), "失去宿主后撤销黑眼");
            Assert.AreEqual(1, Icons(host, "白眼"), "恢复白眼");
        }
        public void TestWM075_附属离场撤销自身授予()
        {
            var (g, host, buff) = Setup(true);
            g.ZoneManager.MoveToHand(buff, 1);
            Assert.AreEqual(0, Icons(host, "黑眼"), "离场不残留黑眼");
            Assert.AreEqual(0, Icons(host, "白眼"), "离场也不补白眼");
        }
        public void TestWM075_只撤销本卡授予不抹掉原有图标()
        {
            var g = JzWmFixture.Game(); var t = JzWmFixture.Probe("printed");
            t.Investigation = 2; t.FirstStrikeInvestigation = 3;
            var host = JzWmFixture.Field(g, t);
            var buff = g.CardManager.CreateCardInstance(JzWmFixture.Load("WM", "WM075_diliugan"), 1);
            g.ZoneManager.AttachAndRegister(buff, host);
            Assert.AreEqual(4, Icons(host, "白眼"), "原有3加本卡1");
            host.Grant("SubCategory", "宿主"); g.EffectEngine.ReevaluatePrereqs(1);
            Assert.AreEqual(3, Icons(host, "白眼"), "只撤销本卡1");
            Assert.AreEqual(3, Icons(host, "黑眼"), "原有2加本卡1");
        }
        public void Test宿主子类别前提_无宿主或空参数不反转为真()
        {
            var g = JzWmFixture.Game(); var source = g.CardManager.CreateCardInstance(JzWmFixture.Probe("unattached"), 1);
            foreach (string p in new[] { "宿主", "!宿主", "", "!", "!!宿主" })
                Assert.IsFalse(g.EffectEngine.EvaluatePrereq(source, new EffectData
                {
                    PrereqSpec = new ContinuousPrereqSpec { Kind = PrereqKind.HostSubCategory, Param = p },
                }), "缺宿主或参数无效：" + p);
        }
    }
}
