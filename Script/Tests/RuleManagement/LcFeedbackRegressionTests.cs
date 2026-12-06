using System;
using System.Linq;
using System.Reflection;
using Godot;
using Script.Data.Cards;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;
using Script.UI;

namespace Script.Tests
{
    public sealed class LcFeedbackRegressionTests : TestRunner
    {
        private static PlayerCardData Load(string id) => ChoiceSpecTextSource.LoadByCardId(id);
        private static void Top(GameInitializer g) => JzWmFixture.Invoke(g, "ResolveStackTop");
        private static Node Parent => GameManager.Instance != null && GodotObject.IsInstanceValid(GameManager.Instance)
            ? GameManager.Instance : (Engine.GetMainLoop() as SceneTree).Root;

        [Scenario("SCN-LC016-FEEDBACK-TRAUMA-TWO")]
        public void TestLC016_真实卡创伤二实际参战提供两点转换上限()
        {
            var g = BtFixture.Game(); var c = JzWmFixture.Field(g, Load("LC016"));
            Assert.AreEqual(2, c.GetAttribute("创伤"), "用户2026-11-20明确为创伤2；不能固化旧资源的1");
            Assert.AreEqual(2, g.CombatManager.TraumaCapacity(c.ZoneDetailId, 1));
            c.SetTapped(true); Assert.AreEqual(0, g.CombatManager.TraumaCapacity(c.ZoneDetailId, 1), "横置不参战");
        }

        [Scenario("SCN-LC024-FEEDBACK-RESOLVING-SNAPSHOT")]
        public void TestLC024_真实进场预测挂起期间效果仍在堆叠展示槽与快照()
        {
            var g = BtFixture.Game(); var gw = TestGateway.InstallAny(g, new PendingGateway());
            var c = JzWmFixture.Field(g, Load("LC024")); Top(g);
            Assert.AreEqual(ChoiceRequest.Kind.Prediction, gw.PendingRequestAt(0)?.RequestKind);
            Assert.IsNotNull(g.StackManager.Resolving, "出栈不等于结算完成；触发效果也需保留展示");
            Assert.IsTrue(g.StackManager.ToSnapshot().Any(s => s.SourceUid == c.UID && s.Resolving));
            gw.AnswerManyAt(0, gw.PendingRequestAt(0).OptionUids.ToArray());
            Assert.IsFalse(g.EffectEngine.HasPendingSettlement);
            Assert.IsNull(g.StackManager.Resolving, "真正完成后才清理展示");
        }

        [Scenario("SCN-LC030-FEEDBACK-STOLEN-UNIQUE")]
        public void TestLC030_夺控后真实打出第二张同独有身份必须收敛()
        {
            var g = BtFixture.Game(); JzWmFixture.Asset(g, 1, CardColor.White, Enum.GetValues<MagicDomain>());
            var taken = JzWmFixture.Field(g, Load("LC030"), 2);
            g.ZoneManager.ChangeController(taken, 1);
            Assert.AreEqual(2, taken.OwnerId); Assert.AreEqual(1, taken.ControllerId);
            var second = g.CardManager.CreateCardInstance(Load("LC030"), 1); g.ZoneManager.MoveToHand(second, 1);
            Assert.IsTrue(g.PlayerActionService.PlayCard(1, second.UID, JzWmFixture.Area(g)));
            JzWmFixture.Settle(g);
            int count = new[] { taken, second }.Count(c => c.ControllerId == 1 && c.CurrentZone == CardZone.AreaZone);
            Assert.AreEqual(1, count, "卡面金色J·罗伯茨独有身份不能因拥有者不同而失效");
        }

        [Scenario("SCN-LC030-FEEDBACK-UNIQUE-INDEX")]
        public void TestLC030_独有身份也必须进入真实能力覆盖索引()
        {
            var nodes = AbilityNodeExporter.ExportAll().Nodes;
            Assert.IsTrue(nodes.Any(n => n.CardUid == "LC030" && n.NodePath == "Cards/UniqueField"),
                "独有身份是卡级规则，不能在制作验收中只看到护卫和武器加值");
        }

        [Scenario("SCN-LC030-FEEDBACK-CONTROL-ONTO-EXISTING")]
        public void TestLC030_先有本方同名独有再夺控也必须收敛()
        {
            var g = BtFixture.Game(); var own = JzWmFixture.Field(g, Load("LC030"));
            var enemy = JzWmFixture.Field(g, Load("LC030"), 2);
            Assert.AreEqual(CardZone.AreaZone, own.CurrentZone); Assert.AreEqual(CardZone.AreaZone, enemy.CurrentZone);
            g.ZoneManager.ChangeController(enemy, 1);
            Assert.AreEqual(1, new[] { own, enemy }.Count(c => c.CurrentZone == CardZone.AreaZone && c.ControllerId == 1),
                "改变控制者也是独有名额需要重新收敛的入口");
        }

        [Scenario("SCN-LC030-FEEDBACK-MOVE-CONTROL")]
        public void TestLC030_移动换边不得在中间态牺牲后又把卡放回场上()
        {
            var g = JzWmFixture.Game(); // 无网关：规则兜底牺牲最新的换边卡。
            var own = JzWmFixture.Field(g, Load("LC030"));
            var enemy = JzWmFixture.Field(g, Load("LC030"), 2);
            g.ZoneManager.MoveToArea(enemy, JzWmFixture.Area(g, 1), 1);
            Assert.AreEqual(CardZone.AreaZone, own.CurrentZone);
            Assert.AreEqual(CardZone.Graveyard, enemy.CurrentZone, "应在落点定稿后规则牺牲，不能复活到移动落点");
            Assert.IsFalse(g.ZoneManager.GetZoneCards(CardZone.AreaZone, 1).Any(c => c.UID == enemy.UID));
            Assert.IsTrue(g.ZoneManager.GetZoneCards(CardZone.Graveyard, 2).Any(c => c.UID == enemy.UID));
        }

        [Scenario("SCN-JC055-UNIQUE-OLD-USER")]
        [Scenario("SCN-JC082-UNIQUE-OLD-USER")]
        [Scenario("SCN-JC110-UNIQUE-OLD-USER")]
        public void TestLC关联_旧独有角色和附属仍按控制者分别计数()
        {
            foreach (string id in new[] { "JC055", "JC082", "JC110" })
            {
                var g = BtFixture.Game(); var template = Load(id);
                string expected = id == "JC055" ? "安妮斯朵拉" : id == "JC082" ? "索亚之书" : "闲人的绿地";
                Assert.AreEqual(expected, template.UniqueField, "既有卡面金色身份不重定义");
                CardInstance Place(int controller)
                {
                    if ((template.CategoryFlag & CardCategory.Attachment) == 0) return JzWmFixture.Field(g, template, controller);
                    var c = g.CardManager.CreateCardInstance(template, controller);
                    g.ZoneManager.AttachAndRegister(c, g.ZoneManager.GetZoneCards(CardZone.CouncilZone, controller)[0]);
                    return c;
                }
                Place(1); Place(2);
                Assert.AreEqual(1, UniqueRule.SameIdentityOnField(g.CardManager, 1, expected).Count);
                Assert.AreEqual(1, UniqueRule.SameIdentityOnField(g.CardManager, 2, expected).Count, "双方各一张不冲突");
                Place(1);
                Assert.AreEqual(1, UniqueRule.SameIdentityOnField(g.CardManager, 1, expected).Count, "同控制者超限收敛");
                Assert.AreEqual(1, UniqueRule.SameIdentityOnField(g.CardManager, 2, expected).Count);
            }
        }

        [Scenario("SCN-LC-FEEDBACK-ALLOCATION-LABEL")]
        public void TestLC战斗_伤害创伤护卫三行向上展开并处于卡牌上层且不吃鼠标()
        {
            var ui = ResourceLoader.Load<PackedScene>("res://Scenes/UI/CardUI.tscn").Instantiate<CardUI>();
            try
            {
                Parent.AddChild(ui); ui.Setup(new CardInstance(JzWmFixture.Probe("allocation-label")));
                ui.SetAllocationDisplay(1, 2, "护卫2（已分伤害1/2）");
                var label = ui.GetNode<Label>("DamageAllocationLabel");
                Assert.AreEqual(3, label.Text.Split('\n').Length);
                Assert.IsTrue(label.Position.Y + Math.Max(label.Size.Y, label.GetMinimumSize().Y) <= 0,
                    "多行不能从卡顶向下长入卡图");
                Assert.IsFalse(label.ZAsRelative, "独立于各卡牌父容器的相对层序");
                Assert.IsTrue(label.ZIndex > Layers.CardDragging && label.ZIndex < Layers.CommandInput, "压住卡牌且不压住最上层交互");
                Assert.AreEqual(Control.MouseFilterEnum.Ignore, label.MouseFilter);
                ui.ClearDamageDisplay(); Assert.IsFalse(label.Visible);
            }
            finally { ui.Free(); }
        }

        [Scenario("SCN-LC-FEEDBACK-ALLOCATION-UNDO")]
        public void TestLC战斗_切换模式且同UID投影重绑后仍可右键撤销伤害()
        {
            var win = ResourceLoader.Load<PackedScene>("res://Scenes/Net/OnlineStrengthWindow.tscn").Instantiate<OnlineStrengthWindow>();
            var ui = ResourceLoader.Load<PackedScene>("res://Scenes/UI/CardUI.tscn").Instantiate<CardUI>();
            try
            {
                Parent.AddChild(win); Parent.AddChild(ui);
                var template = JzWmFixture.Probe("allocation-target");
                var c = new CardInstance(template, "stable-allocation-uid"); ui.Setup(c);
                win.IsLegalTarget = x => x.UID == c.UID; win.FindCardUI = _ => ui;
                win.Configure(1, 4, "test-area", 1, 1);
                Assert.IsTrue(win.TryAllocate(ui, 1));
                var mode = win.GetNode<Button>("RootControl/ModeButton");
                mode.EmitSignal(BaseButton.SignalName.Pressed);
                // 客户端实例重绑允许换C#引用；权威UID保持同一张卡。
                ui.Setup(new CardInstance(template, c.UID));
                mode.EmitSignal(BaseButton.SignalName.Pressed);
                Assert.IsTrue(win.TryAllocate(ui, 2), "伤害池不能按旧C#引用查找分配而拒绝撤销");
                Assert.IsFalse(ui.GetNode<Label>("DamageAllocationLabel").Visible);
                Assert.IsTrue(win.TryAllocate(ui, 1));
            }
            finally { win.Free(); ui.Free(); }
        }

        [Scenario("SCN-LC-FEEDBACK-ALLOCATION-UNDO")]
        public void TestLC战斗_自动切模式重绑后伤害创伤确认不重复发送同UID()
        {
            var win = ResourceLoader.Load<PackedScene>("res://Scenes/Net/OnlineStrengthWindow.tscn").Instantiate<OnlineStrengthWindow>();
            var ui = ResourceLoader.Load<PackedScene>("res://Scenes/UI/CardUI.tscn").Instantiate<CardUI>();
            try
            {
                Parent.AddChild(win); Parent.AddChild(ui);
                var template = JzWmFixture.Probe("mixed-allocation");
                ui.Setup(new CardInstance(template, "mixed-allocation-uid"));
                win.IsLegalTarget = _ => true; win.FindCardUI = _ => ui;
                win.Configure(1, 2, "test-area", 1, 1);
                Assert.IsTrue(win.TryAllocate(ui, 1), "分完伤害自动切到创伤");
                ui.Setup(new CardInstance(template, "mixed-allocation-uid"));
                Assert.IsTrue(win.TryAllocate(ui, 1));
                bool confirmed = false;
                win.OnConfirmed = (damage, trauma) =>
                {
                    confirmed = true;
                    Assert.AreEqual(1, damage.Count); Assert.AreEqual(1, trauma.Count);
                    Assert.AreEqual(1, damage.Single().Value); Assert.AreEqual(1, trauma.Single().Value);
                    Assert.AreEqual(damage.Single().Key.UID, trauma.Single().Key.UID);
                };
                win.GetNode<Button>("RootControl/ConfirmButton").EmitSignal(BaseButton.SignalName.Pressed);
                Assert.IsTrue(confirmed);
            }
            finally { win.Free(); ui.Free(); }
        }
    }
}
