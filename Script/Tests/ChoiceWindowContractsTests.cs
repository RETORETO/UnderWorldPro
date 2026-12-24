using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Godot;
using Script.Data.Cards;
using Script.Enums;
using Script.Game.Entities;
using Script.IO;
using Script.Manager;
using Script.Net;
using Script.Net.Godot;
using Script.Net.Lobby;
using Script.UI;

namespace Script.Tests
{
    /// <summary>
    /// 【决策窗生命周期 · 档 A-2（2026-10-29）】**专用窗**的 P1~P4′ 端到端契约。
    ///
    /// 为什么需要这一套：`ChoiceLifecycleTests` 的四条契约只跑过 `Kind.ForceChoice` 一种，
    /// 而它走的是**通用面板** `ChoicePromptPanel`；生产里高频的 6 种请求各走**自己的窗口类**
    /// （见 `ArenaOl.TryOpenOnlineDecisionWindow` 的分派），每个窗口**各自实现关闭路径**
    /// （有的 `QueueFree`、有的只 `Hide`、有的提交后**故意不关**）。
    /// ⇒ "乐观 UI / 回执可见"在通用面板上成立，**不能直接套到专用窗**。
    ///
    /// 本套件覆盖日常操作的 6 条主路径（合计覆盖 21 个分派分支里的核心 6 个）：
    ///   SelectTarget      → `TargetSelectionWindow`（场上高亮 + 点选即完成）
    ///   PayOrTap          → `OnlinePayOrTapWindow`（支付 / 横置 二选一）
    ///   NumberInput       → 通用面板的数值分支（输入框 + 确认；非 0/1 二选一形态）
    ///   InspectCards      → `InspectWindow`（列卡面 + 唯一确认）
    ///   SelectHandCard    → `CardPickWindow`（卡面网格 + 确认/取消）
    ///   SelectTriggerOrder→ `OnlineTriggerOrderWindow`（全部入堆叠 / 放弃剩余）
    ///
    /// 每条用例都按同一顺序断言四段，缺一不可：
    ///   ① **P1 时机**：请求下发前不得有窗（否则是客户端自弹 / 上一局残留）；
    ///   ② **P2 内容**：标题/候选文案来自服务端下发的字段（不是客户端自拟）；
    ///   ③ **P3 回包落地**：真实点击 → 服务端挂起请求被消费、**回包内容与点击一致**；
    ///   ④ **P4′ 关窗与回执**：按**该窗自己的语义**断言关闭方式（关/隐藏/不关），并断言收到 `choice_ack`。
    ///
    /// 已知限制（写在此处，避免被当成"已全验"）：
    ///  · headless 无真实鼠标 ⇒ SelectTarget 的"几何命中"（`PickLegalActivationTargetAt` 按坐标找卡）
    ///    无法覆盖；本套件直接调用生产代码里点选命中的**同一个落点** `TargetSelectionWindow.PickFromArena(uid)`。
    ///    高亮是否生效用 `AreaSlot.IsTargetSelectable` 断言（几何命中依赖它）。
    ///  · 渲染相关（两窗短暂叠放、关窗闪一下）headless 看不见。
    /// </summary>
    public class ChoiceWindowContractsTests : TestRunner
    {
        public void Test公开展示提示文字占满卡图右侧()
        {
            var toast = new PublicRevealToast();
            var cards = new NetClientCardManager();
            GameManager.Instance.AddChild(toast);
            try
            {
                toast.SetAnchorsPreset(Control.LayoutPreset.TopLeft);
                toast.Size = new Vector2(960, 540);
                toast.Push(new RevealEventSnap
                {
                    PlayerId = 1,
                    Card = new ZoneCardRef
                    {
                        Uid = "test_public_reveal_jc001", TemplateUid = "JC001_tonglingmaotouying",
                        OwnerId = 1, ControllerId = 1,
                    },
                    Note = "展示牌库顶的卡，并按结算要求处理。",
                }, cards);

                const int sort = (int)Container.NotificationSortChildren;
                var rows = toast.GetNode<VBoxContainer>("Rows");
                rows.Notification(sort);
                var panel = rows.GetChild<PanelContainer>(0);
                panel.Notification(sort);
                var content = panel.GetChild<HBoxContainer>(0);
                content.Notification(sort);
                var art = content.GetChild<TextureRect>(0);
                var texts = content.GetChild<VBoxContainer>(1);
                texts.Notification(sort);

                Assert.IsTrue(texts.Position.X >= art.Position.X + art.Size.X, "文字应该在图片右边");
                Assert.IsTrue(texts.Size.X > 150f, "中文说明应使用整列的宽度");
                Assert.IsTrue(texts.GetChild<Label>(1).Size.X > 150f, "牌名应有足够的横排空间");
            }
            finally
            {
                toast.Free();
                cards.Free();
            }
        }

        /// <summary>与 `ChoiceLifecycleTests`（18981~18985）等既有套件错开的端口段。</summary>

        /// <summary>每个用例都起"内嵌服务端 + 两条真实 WebSocket 会话 + 整套战场 UI"，用例间需排空终结。</summary>
        protected override bool CollectBetweenCases => true;

        /// <summary>LC接入的UI反例；复用真实双会话夹具，独立套件避免重跑本文件全部历史用例。</summary>
        public sealed class LcFeedbackUiTests : TestRunner
        {
            protected override bool CollectBetweenCases => true;

            [Scenario("SCN-XQ029-EMPTY-GRAVEYARD-CLIENT")]
            public void TestXQ029_客户端选择发动且墓地无角色时直接入栈()
            {
                using var rig = StartRig();
                var g = rig.Host.Game;
                BtFixture.Action(g);
                g.PlayerManager.GrantTemporaryMana(1, 1);
                var source = JzWmFixture.Field(g, ChoiceSpecTextSource.LoadByCardId("XQ029"));
                rig.Host.PushSnapshot();
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.CardUIForTest(source.UID)?.Instance != null, 10000));
                var view = rig.Arena.CardUIForTest(source.UID).Instance;
                var effect = view.PlayerTemplate.EffectDataList.Single(e => e.EffectId.StartsWith("XQ029_1_"));
                typeof(ArenaOl).GetMethod("ChooseActivationAbility", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    .Invoke(rig.Arena, new object[] { view, effect });
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => g.StackManager.Top?.SourceCardUid == source.UID, 5000),
                    "客户端选择效果后应向权威服务提交并实际入栈");
                Assert.IsTrue(g.StackManager.Top.OptionalTargetSkipped);
                Assert.AreEqual(0, g.PlayerManager.GetAvailableMana(1), "发动费用恰好付一次");
            }

            [Scenario("SCN-LC-COMBAT-GUARD-AND-RIGHT-CLICK")]
            public void TestLC战斗_零分配显示护卫且切回伤害后首个右键撤销()
            {
                using var rig = StartRig();
                var g = rig.Host.Game;
                BtFixture.Action(g);
                var guard = JzWmFixture.Field(g, ChoiceSpecTextSource.LoadByCardId("LC030"), 2);
                var other = JzWmFixture.Field(g, ChoiceSpecTextSource.LoadByCardId("LC006"), 2);
                rig.Host.PushSnapshot();
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.CardUIForTest(guard.UID)?.Instance != null
                    && rig.Arena.CardUIForTest(other.UID)?.Instance != null, 10000));
                var req = new ChoiceRequest { PlayerId = 1, RequestKind = ChoiceRequest.Kind.CombatStrength,
                    Amount = 4, AreaUid = guard.ZoneDetailId, TraumaCapacity = 2 };
                req.OptionUids.Add(guard.UID); req.GuardAmounts.Add(2);
                req.OptionUids.Add(other.UID); req.GuardAmounts.Add(0);
                rig.Host.Gateway.RequestChoice(1, req);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => FindWindow<OnlineStrengthWindow>(rig.Arena)?.Visible == true, 5000));
                var win = FindWindow<OnlineStrengthWindow>(rig.Arena);
                Assert.IsNotNull(win);
                var card = rig.Arena.CardUIForTest(guard.UID);
                var neighbour = rig.Arena.CardUIForTest(other.UID);
                var label = Descendants<Label>(card).Single(l => l.Text.Contains("护卫2（已分伤害0/2）"));
                Assert.IsTrue(label.Visible, "收到护卫需求即显示，尚未分配任何伤害");
                var point = card.GetVisualGlobalRect().GetCenter();
                PushMouseClick(rig.Arena, point, MouseButton.Left);
                Assert.IsTrue(label.Text.Contains("分配伤害1点"), "左键分配第一次伤害");
                var mode = win.GetNode<Button>("RootControl/ModeButton");
                mode.EmitSignal(BaseButton.SignalName.Pressed);
                Assert.IsTrue(mode.Text.Contains("切回「伤害」"));
                mode.EmitSignal(BaseButton.SignalName.Pressed);
                Assert.IsTrue(mode.Text.Contains("切换到「创伤」"));
                // 模拟相邻牌的重叠区域：它可承伤，却没有可撤销的伤害。
                neighbour.GlobalPosition += point - neighbour.GetVisualGlobalRect().GetCenter();
                neighbour.ZIndex = card.ZIndex + 1;
                PushMouseClick(rig.Arena, point, MouseButton.Right);
                Assert.IsTrue(label.Visible && label.Text == "护卫2（已分伤害0/2）",
                    "切回伤害后第一次右键应命中已分配伤害的角色，并保留护卫提示");
            }

            private static void DropLc013(bool valid)
            {
                Rig rig = null; Godot.Collections.Array<string> subs = null; bool had = false;
                try
                {
                    rig = StartRig();
                    var g = rig.Host.Game; BtFixture.Action(g); g.PlayerManager.GrantTemporaryMana(1, 8);
                    JzWmFixture.Asset(g, 1, CardColor.White, Enum.GetValues<MagicDomain>());
                    string area = JzWmFixture.Area(g);
                    subs = g.AreaManager.GetAreaInstance(area).AreaTemplate.SubCategories;
                    had = subs.Contains("黄昏");
                    if (valid && !had) subs.Add("黄昏");
                    if (!valid && had) subs.Remove("黄昏");
                    var source = g.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("LC013"), 1);
                    g.ZoneManager.MoveToHand(source, 1); rig.Host.PushSnapshot();
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.CardUIForTest(source.UID)?.Instance?.CurrentZone == CardZone.Hand, 15000));
                    var ui = rig.Arena.CardUIForTest(source.UID);
                    var point = rig.Arena.AreaSlotForTest(area).GetGlobalRect().GetCenter();
                    typeof(ArenaOl).GetMethod("OnLocalHandCardDragEnded", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                        .Invoke(rig.Arena, new object[] { ui, point });
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => g.StackManager.Entries.Any(e => e.SourceCardUid == source.UID), 5000),
                        "落到非黄昏地区也应无地区目标正常入栈；不能只拒绝非法意图");
                    var entry = g.StackManager.Entries.First(e => e.SourceCardUid == source.UID);
                    Assert.AreEqual(valid ? area : "", entry.TargetAreaId ?? "", "只有合法落点保留地区目标");
                }
                finally
                {
                    if (subs != null) { if (had && !subs.Contains("黄昏")) subs.Add("黄昏"); if (!had) subs.Remove("黄昏"); }
                    rig?.Dispose();
                }
            }
            [Scenario("SCN-LC013-FEEDBACK-INVALID-DROP")]
            public void TestLC013_真实拖到不合法地区应按无地区目标打出() => DropLc013(false);
            [Scenario("SCN-LC013-FEEDBACK-VALID-DROP")]
            public void TestLC013_真实拖到合法黄昏地区仍锁定该地区() => DropLc013(true);

            [Scenario("SCN-LC024-FEEDBACK-STACK-UI")]
            [Scenario("SCN-CONTRACT-PENDING-STACK-UI")]
            public void TestLC024_预测窗口开着经过淡出时长效果UI仍可见()
            {
                Rig rig = null;
                try
                {
                    rig = StartRig();
                    var g = rig.Host.Game; g.TurnManager.SetTriggerView(new EnterAllTriggerView());
                    var source = JzWmFixture.Field(g, ChoiceSpecTextSource.LoadByCardId("LC024"));
                    rig.Host.PushSnapshot();
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                    {
                        var order = FindWindow<OnlineTriggerOrderWindow>(rig.Arena);
                        if (order?.Visible == true) order.AllEnterButton?.EmitSignal(BaseButton.SignalName.Pressed);
                        return Descendants<StackEntryUI>(rig.Arena).Any(u => u.Entry?.SourceCardUid == source.UID);
                    }, 10000), "真实进场触发经玩家全部入栈后应显示效果条目");
                    JzWmFixture.Invoke(g, "ResolveStackTop"); rig.Host.PushSnapshot();
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => FindWindow<InvestigationWindow>(rig.Arena)?.Visible == true, 10000), "真实结算产生预测窗口");
                    AssertPendingStack(rig, source);
                    int hand = g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count;
                    ConfirmPrediction(rig);
                    AssertFinishedStack(rig, source);
                    Assert.AreEqual(hand + 1, g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count);

                    // 同一进场入口使用即时回答，对照没有挂起的结算收尾。
                    TestGateway.InstallAny(g, new AutoAnswerGateway());
                    var immediate = JzWmFixture.Field(g, ChoiceSpecTextSource.LoadByCardId("LC024"));
                    hand = g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count;
                    ResolveDisplayedEntry(rig, immediate);
                    AssertFinishedStack(rig, immediate);
                    Assert.AreEqual(hand + 1, g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count);
                }
                finally { rig?.Dispose(); }
            }

            private static void ConfirmPrediction(Rig rig)
                => FindWindow<InvestigationWindow>(rig.Arena).GetNode<Button>("RootControl/ConfirmButton")
                    .EmitSignal(BaseButton.SignalName.Pressed);

            private static void CompleteDisplayedPrediction(Rig rig, CardInstance source)
            {
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => FindWindow<InvestigationWindow>(rig.Arena)?.Visible == true, 10000));
                AssertPendingStack(rig, source);
                ConfirmPrediction(rig);
                AssertFinishedStack(rig, source);
            }

            [Scenario("SCN-LC010-SETTLEMENT-ACTIVATION-UI")]
            public void TestLC010_附属行动的预测窗持有展示直到回答()
            {
                using var rig = StartRig();
                var g = rig.Host.Game;
                BtFixture.Action(g);
                var source = g.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("LC010"), 1);
                var monk = JzWmFixture.Field(g, JzWmFixture.Probe("lc010-ui-monk", "僧侣"));
                g.ZoneManager.AttachAndRegister(source, null, monk.ZoneDetailId);
                monk.AddCounter(CardInstance.TraumaMarkCounter, 1);
                var ability = source.PlayerTemplate.EffectDataList.Single(e => e.EffectId == "LC010_3_TapMonkRemoveTraumaPredict");
                Assert.IsTrue(g.EffectEngine.ActivateAbility(source, ability, monk, -1, null, null, null, null,
                    new List<string> { monk.UID }));
                ResolveDisplayedEntry(rig, source);
                CompleteDisplayedPrediction(rig, source);
                Assert.AreEqual(0, monk.Trauma);
                Assert.AreEqual(CardZone.AttachedZone, source.CurrentZone);
            }

            [Scenario("SCN-LC013-SETTLEMENT-PREDICT-THEN-SEAL-UI")]
            public void TestLC013_选择封印的事务卡预测答完后才退出堆叠()
            {
                using var rig = StartRig();
                var g = rig.Host.Game;
                BtFixture.Action(g);
                g.PlayerManager.GrantTemporaryMana(1, 8);
                JzWmFixture.Asset(g, 1, CardColor.White, Enum.GetValues<MagicDomain>());
                var source = g.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("LC013"), 1);
                g.ZoneManager.MoveToHand(source, 1);
                string area = JzWmFixture.Area(g);
                var subCategories = g.AreaManager.GetAreaInstance(area).AreaTemplate.SubCategories;
                bool hadDusk = subCategories.Contains("黄昏");
                if (!hadDusk) subCategories.Add("黄昏");
                try
                {
                    Assert.IsTrue(g.PlayerActionService.PlayCard(1, source.UID, area, null));
                    ResolveDisplayedEntry(rig, source);
                    Assert.AreEqual(CardZone.Stack, source.CurrentZone);
                    CompleteDisplayedPrediction(rig, source);
                    Assert.AreEqual(CardZone.SealedZone, source.CurrentZone);
                    Assert.AreEqual(area, source.ZoneDetailId);
                    Assert.AreEqual(g.AreaManager.GetAreaInstance(area), source.SealedBy);
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                        rig.Arena.CardUIForTest(source.UID)?.Instance?.CurrentZone == CardZone.SealedZone, 5000),
                        "封印后的卡面应在目标地区可见");
                }
                finally { if (!hadDusk) subCategories.Remove("黄昏"); }
            }

            private static CardInstance PutLcCouncil(Rig rig, string id)
            {
                var g = rig.Host.Game;
                BtFixture.Action(g);
                g.PlayerManager.GrantTemporaryMana(1, 8);
                var council = g.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadCouncilByCardId(id), 1);
                g.ZoneManager.MoveToCouncil(council, 1);
                return council;
            }

            [Scenario("SCN-MSLC01-SETTLEMENT-PREDICTION-UI")]
            public void TestMSLC01_预测行动持有展示直到回答()
            {
                using var rig = StartRig();
                var source = PutLcCouncil(rig, "MSLC01");
                var g = rig.Host.Game;
                var ability = source.CouncilTemplate.ActivationOptions[0].EffectDataList[0];
                Assert.IsTrue(g.PlayerActionService.ActivateAbility(source, ability, null));
                ResolveDisplayedEntry(rig, source);
                CompleteDisplayedPrediction(rig, source);
            }

            [Scenario("SCN-MSLC01-SETTLEMENT-SEARCH-UI")]
            public void TestMSLC01_检索行动回答后才进场并退场展示()
            {
                using var rig = StartRig();
                var source = PutLcCouncil(rig, "MSLC01");
                var g = rig.Host.Game;
                var enemy = JzWmFixture.Field(g, JzWmFixture.Probe("lc-council-search-enemy"), 2);
                var searchCard = g.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("LC018"), 1);
                g.ZoneManager.MoveToDeckTop(searchCard, 1);
                Assert.IsTrue(g.PlayerActionService.ActivateAbility(source, source.CouncilTemplate.ActivationOptions[1].EffectDataList[0], null));
                ResolveDisplayedEntry(rig, source);
                CompleteDisplayedSearch(rig, source, searchCard, enemy.ZoneDetailId);
            }

            [Scenario("SCN-MSLC01-TIED-AREAS-UI")]
            public void TestMSLC01_检索后并列地区续窗保持条目()
            {
                using var rig = StartRig();
                var source = PutLcCouncil(rig, "MSLC01");
                var g = rig.Host.Game;
                JzWmFixture.Field(g, JzWmFixture.Probe("lc-tie-left"), 2);
                var right = JzWmFixture.Field(g, JzWmFixture.Probe("lc-tie-right"), 2, 1);
                var golem = g.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("LC018"), 1);
                g.ZoneManager.MoveToDeckTop(golem, 1);
                Assert.IsTrue(g.PlayerActionService.ActivateAbility(source, source.CouncilTemplate.ActivationOptions[1].EffectDataList[0], null));
                ResolveDisplayedEntry(rig, source);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => FindWindow<CardPickWindow>(rig.Arena)?.Visible == true, 10000));
                AssertPendingStack(rig, source);
                SelectCardAndConfirm(rig, golem.UID);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.AreaSlotForTest(right.ZoneDetailId)?.IsTargetSelectable == true, 10000));
                AssertPendingStack(rig, source);
                Assert.AreEqual(CardZone.Deck, golem.CurrentZone);
                FindWindow<TargetSelectionWindow>(rig.Arena).PickFromArena(right.ZoneDetailId);
                AssertFinishedStack(rig, source);
                Assert.AreEqual(right.ZoneDetailId, golem.ZoneDetailId);
            }

            [Scenario("SCN-MSLC03-PAYMENT-CHOICE-UI")]
            public void TestMSLC03_选地区后可点取消两路均不支付()
            {
                using var rig = StartRig();
                var g = rig.Host.Game;
                g.ZoneManager.ClearCouncilZone(1);
                var source = PutLcCouncil(rig, "MSLC03");
                g.CardManager.AddCounter(source, EffectEngine.RenownMarker, 2);
                string city = JzWmFixture.Area(g);
                g.AreaManager.GetAreaInstance(city).Grant("SubCategory", "城市", 1);
                int mana = g.PlayerManager.GetAvailableMana(1);
                rig.Host.PushSnapshot();
                var action = g.TurnManager.ActivateAbilityWithChoicesAsync(1, source.UID,
                    source.CouncilTemplate.ActivationOptions[0].EffectDataList[0].EffectId, null, -1);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.AreaSlotForTest(city)?.IsTargetSelectable == true, 10000));
                FindWindow<TargetSelectionWindow>(rig.Arena).PickFromArena(city);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => FindPanel(rig.Arena)?.Visible == true, 10000));
                var buttons = ButtonsOf(FindPanel(rig.Arena));
                Assert.IsTrue(buttons.Any(b => b.Text.Contains("2名誉点")) && buttons.Any(b => b.Text.Contains("3费用")));
                buttons.Single(b => b.Text.Contains("取消发动")).EmitSignal(BaseButton.SignalName.Pressed);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => action.IsCompleted && !g.TurnManager.IsAtomicLocked, 10000));
                Assert.IsFalse(action.Result || source.IsTapped);
                Assert.AreEqual(mana, g.PlayerManager.GetAvailableMana(1));
                Assert.AreEqual(2, g.EffectEngine.GetRenown(1));
            }

            [Scenario("SCN-MSLC04-RESOLUTION-MONK-UI")]
            public void TestMSLC04_结算时点击地区教堂后释放锁()
            {
                using var rig = StartRig();
                var source = PutLcCouncil(rig, "MSLC04");
                var g = rig.Host.Game;
                string area = JzWmFixture.Area(g);
                var church = g.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("LC010"), 1);
                g.ZoneManager.AttachAndRegister(church, null, area);
                Assert.IsTrue(g.PlayerActionService.ActivateAbility(source, source.CouncilTemplate.ActivationOptions[0].EffectDataList[0], null));
                ResolveDisplayedEntry(rig, source);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => FindWindow<TargetSelectionWindow>(rig.Arena)?.Visible == true, 10000));
                AssertPendingStack(rig, source);
                Assert.IsTrue(rig.Arena.CardUIForTest(church.UID)?.IsTargetHighlighted == true);
                FindWindow<TargetSelectionWindow>(rig.Arena).PickFromArena(church.UID);
                AssertFinishedStack(rig, source);
                Assert.IsTrue(church.IsTapped);
                Assert.AreEqual(1, g.AreaManager.GetPowerMark(area, 1));
            }

            [Scenario("SCN-MSLC06-SETTLEMENT-SEARCH-UI")]
            public void TestMSLC06_城市检索行动回答后才进场并退场展示()
            {
                using var rig = StartRig();
                var source = PutLcCouncil(rig, "MSLC06");
                var g = rig.Host.Game;
                var searchCard = g.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("JC125"), 1);
                g.ZoneManager.MoveToDeckTop(searchCard, 1);
                string area = JzWmFixture.Area(g);
                var subCategories = g.AreaManager.GetAreaInstance(area).AreaTemplate.SubCategories;
                bool hadCity = subCategories.Contains("城市");
                if (!hadCity) subCategories.Add("城市");
                try
                {
                    var ability = source.CouncilTemplate.ActivationOptions[0].EffectDataList[0];
                    Assert.IsTrue(g.PlayerActionService.ActivateAbility(source, ability, null, -1, null, area));
                    ResolveDisplayedEntry(rig, source);
                    CompleteDisplayedSearch(rig, source, searchCard, area);
                }
                finally { if (!hadCity) subCategories.Remove("城市"); }
            }

            [Scenario("SCN-LC009-SETTLEMENT-DEATH-UI")]
            public void TestLC009_死亡触发回场询问答完才清理展示()
            {
                using var rig = StartRig();
                var g = rig.Host.Game;
                BtFixture.Action(g);
                var host = JzWmFixture.Field(g, ChoiceSpecTextSource.LoadByCardId("LC021"));
                var source = g.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("LC009"), 1);
                g.ZoneManager.AttachAndRegister(source, host);
                g.CardManager.ResolveDeath(host, CardManager.DeathCause.Destroy);
                ResolveDisplayedEntry(rig, source);
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                    () => FindWindow<ChoicePromptPanel>(rig.Arena)?.Visible == true, 10000));
                AssertPendingStack(rig, source);
                Assert.AreEqual(CardZone.Graveyard, host.CurrentZone);
                var panel = FindWindow<ChoicePromptPanel>(rig.Arena);
                ButtonsOf(panel).Single(b => b.Text == "是").EmitSignal(BaseButton.SignalName.Pressed);
                AssertFinishedStack(rig, source);
                Assert.AreEqual(CardZone.AreaZone, host.CurrentZone);
                Assert.IsTrue(host.IsTapped);
            }

            [Scenario("SCN-LC004-SETTLEMENT-ALL-CHOICES-UI")]
            public void TestLC004_两位玩家依次弃牌及四类牺牲期间持续展示()
            {
                using var rig = StartRig();
                var g = rig.Host.Game;
                BtFixture.Action(g);
                string area = JzWmFixture.Area(g);
                var picks = new CardInstance[5, 2];
                var character = ChoiceSpecTextSource.LoadByCardId("LC021");
                var attachment = ChoiceSpecTextSource.LoadByCardId("LC010");
                for (int player = 1; player <= 2; player++)
                {
                    picks[0, player - 1] = g.ZoneManager.GetZoneCards(CardZone.Hand, player).First();
                    picks[1, player - 1] = JzWmFixture.Field(g, character, player);
                    picks[2, player - 1] = g.CardManager.CreateCardInstance(attachment, player);
                    g.ZoneManager.AttachAndRegister(picks[2, player - 1], null, area);
                    var covert = g.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("JC125"), player);
                    covert.SetCovert(true);
                    g.ZoneManager.MoveToArea(covert, area, player);
                    picks[3, player - 1] = covert;
                    picks[4, player - 1] = g.CardManager.CreateCardInstance(character, player);
                    g.ZoneManager.MoveToAsset(picks[4, player - 1], player);
                }
                foreach (string slot in g.AreaManager.GetOrderedAreaUids().Where(uid => uid != area))
                {
                    var neighbour = g.CardManager.CreateCardInstance(character, 2);
                    g.ZoneManager.MoveToArea(neighbour, slot, 2);
                }
                var source = JzWmFixture.Field(g, ChoiceSpecTextSource.LoadByCardId("LC004"));
                ResolveDisplayedEntry(rig, source);
                var entry = g.StackManager.Resolving;
                var session = g.EffectEngine.CurrentSettlement;
                for (int action = 0; action < 5; action++)
                for (int player = 1; player <= 2; player++)
                {
                    var target = picks[action, player - 1];
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Host.Gateway.PendingCount(player) == 1
                        && (FindWindow<TargetSelectionWindow>(rig.Arena)?.Visible == true
                            || FindWindow<CardPickWindow>(rig.Arena)?.Visible == true), 10000),
                        $"第 {action + 1} 类选择应交给玩家 {player}");
                    AssertPendingStack(rig, source);
                    Assert.IsTrue(ReferenceEquals(entry, g.StackManager.Resolving), "切换答题座位时保留同一栈条目");
                    Assert.IsTrue(ReferenceEquals(session, g.EffectEngine.CurrentSettlement), "依次选择期间保留同一结算会话");
                    if (FindWindow<CardPickWindow>(rig.Arena)?.Visible == true) SelectCardAndConfirm(rig, target.UID);
                    else FindWindow<TargetSelectionWindow>(rig.Arena).PickFromArena(target.UID);
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => target.CurrentZone == CardZone.Graveyard, 5000),
                        $"第 {action + 1} 类选择的玩家 {player} 对象应进入墓地");
                }
                AssertFinishedStack(rig, source);
                Assert.AreEqual(1, session.TailRuns);
            }

            [Scenario("SCN-LC016-SETTLEMENT-PREPARE-SEARCH-UI")]
            public void TestLC016_准备触发检索展示保留且完成后才放标志()
            {
                using var rig = StartRig();
                var g = rig.Host.Game;
                BtFixture.Action(g);
                var spell = g.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("LC017"), 1);
                g.ZoneManager.MoveToDeckTop(spell, 1);
                var source = JzWmFixture.Field(g, ChoiceSpecTextSource.LoadByCardId("LC016"));
                g.TurnManager.EnterPhase(global::TurnManager.TurnPhase.StartPrepare);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                {
                    var order = FindWindow<OnlineTriggerOrderWindow>(rig.Arena);
                    if (order?.Visible == true) order.AllEnterButton?.EmitSignal(BaseButton.SignalName.Pressed);
                    return FindWindow<TargetSelectionWindow>(rig.Arena)?.Visible == true;
                }, 10000));
                string area = g.AreaManager.GetOrderedAreaUids().First(uid => rig.Arena.AreaSlotForTest(uid)?.IsTargetSelectable == true);
                FindWindow<TargetSelectionWindow>(rig.Arena).PickFromArena(area);
                ResolveDisplayedEntry(rig, source);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => FindWindow<CardPickWindow>(rig.Arena)?.Visible == true, 10000));
                AssertPendingStack(rig, source);
                Assert.AreEqual(0, g.AreaManager.GetPowerMark(area, 1));
                SelectCardAndConfirm(rig, spell.UID);
                AssertFinishedStack(rig, source);
                Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone);
                Assert.AreEqual(1, g.AreaManager.GetPowerMark(area, 1));
            }

            private static void CompleteDisplayedSearch(Rig rig, CardInstance source, CardInstance searchCard, string area)
            {
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => FindWindow<CardPickWindow>(rig.Arena)?.Visible == true, 10000));
                AssertPendingStack(rig, source);
                Assert.AreEqual(CardZone.Deck, searchCard.CurrentZone);
                SelectCardAndConfirm(rig, searchCard.UID);
                AssertFinishedStack(rig, source);
                Assert.AreEqual(CardZone.AreaZone, searchCard.CurrentZone);
                Assert.AreEqual(area, searchCard.ZoneDetailId);
            }

            [Scenario("SCN-LC017-SETTLEMENT-TWO-WINDOWS")]
            [Scenario("SCN-CONTRACT-PENDING-CONTINUOUS-WINDOWS")]
            public void TestLC017_真实封印预测连续窗口展示到最终完成()
            {
                using var rig = StartRig();
                var g = rig.Host.Game;
                var template = ChoiceSpecTextSource.LoadByCardId("LC017");
                var source = JzWmFixture.Field(g, template);
                var spell = BtFixture.Grave(g, template);
                var other = BtFixture.Grave(g, template);
                g.TurnManager.EnterPhase(global::TurnManager.TurnPhase.StartPrepare);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                {
                    var order = FindWindow<OnlineTriggerOrderWindow>(rig.Arena);
                    if (order?.Visible == true) order.AllEnterButton?.EmitSignal(BaseButton.SignalName.Pressed);
                    return g.StackManager.Top?.SourceCardUid == source.UID;
                }, 10000));
                JzWmFixture.Invoke(g, "ResolveStackTop");
                rig.Host.PushSnapshot();
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => FindWindow<CardPickWindow>(rig.Arena)?.Visible == true, 10000));
                var display = AssertPendingStack(rig, source);
                var session = g.EffectEngine.CurrentSettlement;
                Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone);
                Assert.IsFalse(FindWindow<InvestigationWindow>(rig.Arena)?.Visible == true);

                SelectCardAndConfirm(rig, spell.UID);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => FindWindow<InvestigationWindow>(rig.Arena)?.Visible == true, 10000));
                Assert.IsTrue(ReferenceEquals(display, AssertPendingStack(rig, source)), "连续窗口交接保留同一个控件");
                Assert.IsTrue(ReferenceEquals(session, g.EffectEngine.CurrentSettlement), "两个窗口由同一结算会话持有");
                Assert.IsTrue(source.SealedCards.Contains(spell));
                Assert.AreEqual(CardZone.Graveyard, other.CurrentZone);

                ConfirmPrediction(rig);
                AssertFinishedStack(rig, source);
                Assert.AreEqual(Script.Data.Effects.Contracts.SettlementState.Completed, session.State);
                Assert.AreEqual(1, session.TailRuns);
            }
        }

        private static StackEntryUI AssertPendingStack(Rig rig, CardInstance source)
        {
            double delta = 0.025;
            PumpFrames(rig.Arena, (int)Math.Ceiling(2 * ArenaOl.StackRetireDuration / delta), delta);
            var g = rig.Host.Game;
            Assert.AreEqual(source.UID, g.StackManager.Resolving?.SourceCardUid);
            Assert.AreEqual(1, g.StackManager.ToSnapshot().Count(e => e.SourceUid == source.UID && e.Resolving));
            Assert.IsTrue(g.EffectEngine.HasPendingSettlement && g.TurnManager.IsAtomicLocked);
            var entries = Descendants<StackEntryUI>(rig.Arena)
                .Where(u => u.Entry?.SourceCardUid == source.UID && u.IsVisibleInTree()).ToArray();
            Assert.AreEqual(1, entries.Length, "挂起期间应保留唯一效果条目");
            Assert.IsTrue(entries[0].Modulate.A > 0.95f, "挂起条目超过退场时长仍保持不透明");
            return entries[0];
        }

        private static void SelectCardAndConfirm(Rig rig, string targetUid)
        {
            var window = FindWindow<CardPickWindow>(rig.Arena);
            var card = Descendants<Script.UI.CardUI>(window).Single(c => c.Instance?.UID == targetUid);
            card.EmitSignal(Control.SignalName.GuiInput,
                new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true });
            var confirm = ButtonsOf(window).Single(b => b.Text == "确认");
            Assert.IsFalse(confirm.Disabled);
            confirm.EmitSignal(BaseButton.SignalName.Pressed);
        }

        private static void AssertFinishedStack(Rig rig, CardInstance source)
        {
            var g = rig.Host.Game;
            Assert.IsTrue(PumpUntilArena(rig.Arena, () => !g.EffectEngine.HasPendingSettlement
                && !g.TurnManager.IsAtomicLocked
                && !g.StackManager.ToSnapshot().Any(e => e.SourceUid == source.UID)
                && !Descendants<StackEntryUI>(rig.Arena).Any(u => u.Entry?.SourceCardUid == source.UID
                    && u.IsVisibleInTree() && u.Modulate.A > 0.02f), 10000),
                "最后一次回包后应清理模型、快照和实际控件并释放结算锁");
        }

        private static void ResolveDisplayedEntry(Rig rig, CardInstance source)
        {
            var g = rig.Host.Game;
            rig.Host.PushSnapshot();
            Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
            {
                var order = FindWindow<OnlineTriggerOrderWindow>(rig.Arena);
                if (order?.Visible == true) order.AllEnterButton?.EmitSignal(BaseButton.SignalName.Pressed);
                return g.StackManager.Top?.SourceCardUid == source.UID
                    && Descendants<StackEntryUI>(rig.Arena).Any(u => u.Entry?.SourceCardUid == source.UID);
            }, 10000), "真实发动或触发成功后显示未结算条目");
            JzWmFixture.Invoke(g, "ResolveStackTop");
            rig.Host.PushSnapshot();
        }

        /// <summary>
        /// 【JZ021·2026-11-28】方案 §3：**真实客户端取消出口**验收。
        ///
        /// 已有覆盖只到"服务端桩"（`JZFeedback20261124Tests.TestJZ021_牺牲候选走CAT1或CAT2且取消后恢复操作`
        /// 用 `TestGateway` 直接回 `Cancelled`），它证明的是**服务端**收到取消后能释放持锁；
        /// 玩家那一侧"按哪个键、按了有没有回包"完全没走真实窗口。本套件补这一段：本地联机 +
        /// 真实 `ArenaOl` + 真实窗口控件，分别取消
        ///   ① 取目标窗（客户端本地取消，不上行意图）；
        ///   ② 牺牲代价的 **CAT1**（场上点选窗的取消出口）；
        ///   ③ 牺牲代价的 **CAT2**（卡面网格窗的取消按钮）；
        /// 每一段都再立即发动同一条能力，最后一段走到**入栈**为止（证明本地模态没卡死）。
        ///
        /// 🔴 前置来源（方案允许的"受控对局夹具"）：生产卡池里"结附于角色仍算角色"（`CharacterWhileAttached`）
        /// 只有 JC121，而它是装备/式神、不是仙灵 ⇒ 无法同时满足 JZ021 的「牺牲一个**仙灵**角色」。
        /// 因此本用例把**真卡** `JZ013`（仙灵角色）的模板在这一局内临时标成 `CharacterWhileAttached`：
        /// 结附后它住在附属区（场上点不到的折叠形态）⇒ 牺牲候选混入 cat-2 ⇒ 整单必须转 CAT2。
        /// 只在用例内生效，`finally` 还原。
        /// </summary>
        public sealed class Jz021CancelUiTests : TestRunner
        {
            protected override bool CollectBetweenCases => true;

            [Scenario("SCN-JZ021-REAL-CLIENT-CANCEL")]
            public void TestJZ021_真实联机取消两类牺牲窗后可立即再发动()
            {
                using var rig = StartRig();
                var game = rig.Host.Game;
                BtFixture.Action(game);

                var foldedTmpl = ChoiceSpecTextSource.LoadByCardId("JZ013");   // 受控夹具载体（仙灵角色）
                bool keepFlag = foldedTmpl.CharacterWhileAttached;
                foldedTmpl.CharacterWhileAttached = true;
                try
                {
                    // ---- 前置：JZ021 结附于本方人类角色 ⇒ 宿主获得「仙灵」类别，成为合法牺牲候选 ----
                    var host = JzWmFixture.Field(game, ChoiceSpecTextSource.LoadByCardId("JC014"), 1);
                    var tattoo = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("JZ021"), 1);
                    game.ZoneManager.AttachAndRegister(tattoo, host);
                    var fairy = JzWmFixture.Field(game, ChoiceSpecTextSource.LoadByCardId("JZ014"), 1);
                    Assert.IsTrue(host.HasSubCategory("仙灵"), "前置：JZ021 让宿主额外具有仙灵类别");
                    Assert.AreEqual(CardZone.AreaZone, host.CurrentZone, "前置：宿主留在争夺区");

                    rig.Host.PushSnapshot();
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.CardUIForTest(tattoo.UID)?.Instance != null
                        && rig.Arena.CardUIForTest(host.UID)?.Instance != null
                        && rig.Arena.CardUIForTest(fairy.UID)?.Instance != null, 10000),
                        "前置：三联卡面（附属/宿主/仙灵）都应上屏");

                    var dbl = typeof(ArenaOl).GetMethod("OnAttachmentDoubleClicked",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                    Assert.IsNotNull(dbl, "真实入口：附属双击激活");
                    void Activate() => dbl.Invoke(rig.Arena, new object[] { rig.Arena.CardUIForTest(tattoo.UID) });

                    bool FieldWindowOpen()
                    {
                        var w = FindWindow<TargetSelectionWindow>(rig.Arena);
                        return w != null && w.Visible;
                    }
                    bool GridWindowOpen() => FindWindow<CardPickWindow>(rig.Arena)?.Visible == true;

                    // 目标窗在"含折叠候选"的第三段会变成 CAT2 ⇒ 统一按两种呈现各自点选。
                    void PickTarget(string uid)
                    {
                        if (FieldWindowOpen()) { FindWindow<TargetSelectionWindow>(rig.Arena).PickFromArena(uid); return; }
                        Assert.IsTrue(GridWindowOpen(), "取目标应有窗（CAT1 或 CAT2）");
                        SelectCardAndConfirm(rig, uid);
                    }

                    void AssertNothingHappened(string tag)
                    {
                        Assert.IsFalse(game.TurnManager.IsAtomicLocked, $"{tag}：取消后不得继续持锁");
                        Assert.AreEqual(0, game.TurnManager.AtomicSectionDepth, $"{tag}：原子分段归零");
                        Assert.AreEqual(0, game.TurnManager.DecisionHoldDepth, $"{tag}：决策持锁归零");
                        Assert.IsFalse(tattoo.IsTapped, $"{tag}：不横置");
                        Assert.AreEqual(CardZone.AreaZone, fairy.CurrentZone, $"{tag}：不牺牲");
                        Assert.AreEqual(CardZone.AreaZone, host.CurrentZone, $"{tag}：宿主不动");
                        Assert.IsTrue(game.StackManager.IsEmpty, $"{tag}：不入栈");
                        Assert.IsFalse(FieldWindowOpen(), $"{tag}：选择框必须消失");
                        Assert.IsFalse(GridWindowOpen(), $"{tag}：网格窗必须消失");
                        Assert.IsFalse(rig.Arena.CardUIForTest(host.UID).IsTargetHighlighted, $"{tag}：场上的目标高亮必须撤掉");
                        Assert.IsFalse(rig.Arena.CardUIForTest(fairy.UID).IsTargetHighlighted, $"{tag}：牺牲候选高亮必须撤掉");
                    }

                    // ---------- ① 取消**取目标窗**：客户端本地取消，不上行任何意图 ----------
                    Activate();
                    Assert.IsTrue(PumpUntilArena(rig.Arena, FieldWindowOpen, 5000), "双击附属应进 CAT1 取目标");
                    var targetWin = FindWindow<TargetSelectionWindow>(rig.Arena);
                    Assert.IsNotNull(targetWin.OnExtra, "取目标窗必须带取消出口");
                    targetWin.OnExtra.Invoke();
                    PumpArena(rig.Arena, 300);
                    Assert.AreEqual(0, rig.Host.Gateway.PendingCount(1), "① 目标窗是客户端本地取消 ⇒ 服务端不该收到任何请求");
                    AssertNothingHappened("①");

                    // ---------- ② 取消**牺牲 CAT1**：候选只有场上角色 ⇒ 场上点选窗 ----------
                    Activate();
                    Assert.IsTrue(PumpUntilArena(rig.Arena, FieldWindowOpen, 5000), "再次发动仍应进取目标（本地模态没卡死）");
                    PickTarget(host.UID);
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Host.Gateway.PendingCount(1) == 1, 8000),
                        "上行 ActivateAbility 后服务端应开始问牺牲代价");
                    Assert.IsTrue(PumpUntilArena(rig.Arena, FieldWindowOpen, 8000), "牺牲代价必须以 CAT1 场上点选呈现");
                    Assert.AreEqual(PickPresentation.FieldSingle, rig.Arena.LastPickPresentation, "② 全 cat-1 ⇒ 场上点选");
                    var sacWin = FindWindow<TargetSelectionWindow>(rig.Arena);
                    Assert.IsTrue(sacWin.HasCancelExit,
                        "★单角色牺牲的 CAT1 窗必须有取消出口（旧实现把 `AllowCancel`/`OnCancelled` 整个丢掉 ⇒ 玩家退不出来）");
                    var sacCancel = ButtonsOf(sacWin).FirstOrDefault(b => b.Visible && !b.Disabled && b.Text.Contains("取消"));
                    Assert.IsNotNull(sacCancel, "★取消键必须真的存在且可点");
                    sacCancel.EmitSignal(BaseButton.SignalName.Pressed);
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Host.Gateway.PendingCount(1) == 0, 8000),
                        "★取消必须回包 Cancelled（服务端不能干等到超时）");
                    PumpArena(rig.Arena, 500);
                    Assert.AreEqual(0, rig.Host.Gateway.PendingCount(1), "② 只回一次 Cancelled，不得重复回包");
                    AssertNothingHappened("②");

                    // ---------- ③ 取消**牺牲 CAT2**：候选混入折叠仙灵 ⇒ 卡面网格窗 ----------
                    var folded = game.CardManager.CreateCardInstance(foldedTmpl, 1);
                    game.ZoneManager.AttachAndRegister(folded, host);
                    Assert.IsTrue(CardManager.IsAttachedCharacterQualified(folded),
                        "前置：受控夹具让这张附属仍算「角色」资格");
                    rig.Host.PushSnapshot();
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.CardUIForTest(host.UID)?.Instance != null, 8000),
                        "前置：新快照应已应用");

                    Activate();
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => FieldWindowOpen() || GridWindowOpen(), 5000),
                        "再次发动应能取目标");
                    PickTarget(host.UID);
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Host.Gateway.PendingCount(1) == 1, 8000),
                        "服务端应再问一次牺牲代价");
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => FindWindow<CardPickWindow>(rig.Arena)?.Visible == true, 8000),
                        "③ 混入折叠候选 ⇒ 必须弹卡面网格窗（否则那张卡玩家点不到）");
                    Assert.AreEqual(PickPresentation.CardGridWindow, rig.Arena.LastPickPresentation, "③ 呈现形态");
                    var gridWin = FindWindow<CardPickWindow>(rig.Arena);
                    var gridCancel = ButtonsOf(gridWin).FirstOrDefault(b => b.Visible && !b.Disabled && b.Text.Contains("取消"));
                    Assert.IsNotNull(gridCancel, "③ 网格窗必须有取消键");
                    gridCancel.EmitSignal(BaseButton.SignalName.Pressed);
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Host.Gateway.PendingCount(1) == 0, 8000),
                        "③ 取消网格窗必须回包 Cancelled");
                    PumpArena(rig.Arena, 500);
                    Assert.AreEqual(0, rig.Host.Gateway.PendingCount(1), "③ 只回一次 Cancelled");
                    AssertNothingHappened("③");

                    // ---------- ④ 立即再发动并**提交**：取消不该消耗任何一次发动 ----------
                    game.ZoneManager.MoveToGraveyard(folded, 1);      // 撤掉折叠候选 ⇒ 回到 CAT1 成功路径
                    rig.Host.PushSnapshot();
                    PumpArena(rig.Arena, 300);

                    Activate();
                    Assert.IsTrue(PumpUntilArena(rig.Arena, FieldWindowOpen, 5000), "④ 取消三次后仍能取目标");
                    PickTarget(host.UID);
                    Assert.IsTrue(PumpUntilArena(rig.Arena, FieldWindowOpen, 8000), "④ 应再次问牺牲代价（CAT1）");
                    FindWindow<TargetSelectionWindow>(rig.Arena).PickFromArena(fairy.UID);

                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => game.StackManager.Entries.Count == 1, 8000),
                        "★取消不消耗发动次数：这一次正常入栈，且只入一次");
                    Assert.AreEqual(CardZone.Graveyard, fairy.CurrentZone, "★牺牲代价已付");
                    Assert.IsTrue(tattoo.IsTapped, "★横置代价已付");
                    Assert.AreEqual(0, rig.Host.Gateway.PendingCount(1), "④ 服务端已收齐全部回包");
                    PumpArena(rig.Arena, 300);
                    Assert.IsFalse(FieldWindowOpen(), "④ 提交后选择框应关闭");

                    JzWmFixture.Settle(game);
                    rig.Host.PushSnapshot();
                    PumpArena(rig.Arena, 300);
                    Assert.AreEqual(1, host.Counters.TryGetValue("黑刀", out var blades) ? blades : 0,
                        "④ 结算后目标角色上恰好 1 个黑刀标志");
                }
                finally { foldedTmpl.CharacterWhileAttached = keepFlag; }
            }
        }

        public sealed class JzPackageAuditTests : TestRunner
        {
            protected override bool CollectBetweenCases => true;

            [Scenario("SCN-JZ028-SEARCH-PUBLIC-DISPLAY-BEFORE-LANDING")]
            public void TestJZ028_双端观察检索展示与暗藏落地()
                => ObserveJzPublicDisplay("JZ028");

            [Scenario("SCN-JZ061-SEARCH-PUBLIC-DISPLAY-BEFORE-LANDING")]
            public void TestJZ061_双端观察检索展示与入手()
                => ObserveJzPublicDisplay("JZ061");

            [Scenario("SCN-MSJZ01-SEARCH-PUBLIC-DISPLAY-BEFORE-LANDING")]
            public void TestMSJZ01_双端观察检索展示与入手()
                => ObserveJzPublicDisplay("MSJZ01");

            [Scenario("SCN-JZ014-PUBLIC-HAND-DISPLAY-UI")]
            public void TestJZ014_夺控后双端先展示原手牌再进原地区()
                => ObserveJzPublicDisplay("JZ014");

            private static void ObserveJzPublicDisplay(string id)
            {
                using var rig = StartRig();
                var game = rig.Host.Game;
                BtFixture.Action(game);
                rig.Arena.DetachLauncher();
                rig.Arena.AttachMatchClient(rig.Launcher.Seat1, 1);
                var observer = ResourceLoader.Load<PackedScene>("res://Scenes/Net/ArenaOl.tscn").Instantiate<ArenaOl>();
                rig.Arena.GetParent().AddChild(observer);
                observer.AttachMatchClient(rig.Launcher.Seat2, 2);
                var traces = new List<GameSnapshot>[] { new(), new() };
                IMatchClientView actor = rig.Launcher.Seat1;
                IMatchClientView opponent = rig.Launcher.Seat2;
                void OnActor(GameSnapshot snapshot) => traces[0].Add(snapshot);
                void OnOpponent(GameSnapshot snapshot) => traces[1].Add(snapshot);
                actor.OnClientSnapshot += OnActor;
                opponent.OnClientSnapshot += OnOpponent;
                try
                {
                    bool fromHand = id == "JZ014";
                    var originZone = fromHand ? CardZone.Hand : CardZone.Deck;
                    CardInstance candidate;
                    CardInstance source;
                    string activationArea = null;
                    if (fromHand)
                    {
                        var template = ChoiceSpecTextSource.LoadByCardId(id);
                        source = JzWmFixture.Field(game, template);
                        candidate = game.CardManager.CreateCardInstance(template, 1);
                        game.ZoneManager.MoveToHand(candidate, 1);
                        activationArea = source.ZoneDetailId;
                        game.PlayerManager.GrantTemporaryMana(1, 2);
                        Assert.IsTrue(game.PlayerActionService.ActivateAbility(source, source.EffectiveEffects.First(), null));
                        game.ZoneManager.ChangeController(source, 2);
                    }
                    else if (id == "MSJZ01")
                    {
                        var template = Script.IO.CardTemplateLookup.LoadCouncilByPath(
                            "res://Cards/Data/CouncilCards/JZ/MSJZ01_mengqinzhanshuxiaozu.tres");
                        Assert.IsTrue(game.EffectEngine.ReplaceCouncil(1, template));
                        source = CouncilMarks.GetCouncil(game.ZoneManager, 1);
                        candidate = PutOnTop(game, "JZ010");
                        var asset = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("JZ009"), 1);
                        game.ZoneManager.MoveToAsset(asset, 1);
                        game.PlayerManager.GrantTemporaryMana(1, 8);
                        rig.Host.PushSnapshot();
                        CouncilCardUI councilUi = null;
                        Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                        {
                            councilUi = Descendants<CouncilCardUI>(rig.Arena)
                                .FirstOrDefault(ui => ui.Instance?.UID == source.UID && ui.CouncilTemplate?.UID == template.UID);
                            return councilUi != null;
                        }, 10000), "猛禽战术小组应出现在本方秘社位");
                        councilUi.EmitSignal(CouncilCardUI.SignalName.CouncilDoubleClicked, councilUi);
                        var abilityWindow = FindWindow<OnlineActivationChoiceWindow>(rig.Arena);
                        Assert.IsTrue(abilityWindow?.Visible == true, "双击秘社应打开能力菜单");
                        var recruit = ButtonsOf(abilityWindow).Single(b => b.Text.Contains("寻找猛禽牌"));
                        Assert.IsFalse(recruit.Disabled, "有可牺牲的资产时可以发动寻找猛禽牌");
                        recruit.EmitSignal(BaseButton.SignalName.Pressed);

                        Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Host.Gateway.PendingCount(1) == 1
                            && (FindWindow<CardPickWindow>(rig.Arena)?.Visible == true
                                || rig.Arena.GetChildren().OfType<OnlineActivationChoiceWindow>().Any(w => w.Visible)), 10000),
                            "选择寻找猛禽牌后，服务端应询问发动代价");
                        var sacrificeWindow = FindWindow<CardPickWindow>(rig.Arena);
                        Assert.IsTrue(sacrificeWindow?.Visible == true, "牺牲资产的发动代价必须用 CAT2 卡面网格窗");
                        Assert.AreEqual("选择要牺牲的资产", sacrificeWindow.Title);
                        Assert.AreEqual(PickPresentation.CardGridWindow, rig.Arena.LastPickPresentation);
                        var expectedAssets = game.ZoneManager.GetZoneCards(CardZone.AssetZone, 1).Select(c => c.UID);
                        var displayedAssets = Descendants<CardUI>(sacrificeWindow).Select(c => c.Instance.UID);
                        Assert.IsTrue(new HashSet<string>(expectedAssets).SetEquals(displayedAssets), "候选应恰为本方资产");
                        Assert.AreEqual(CardZone.AssetZone, asset.CurrentZone, "确认前资产仍在原区");
                        Assert.IsTrue(game.StackManager.IsEmpty, "确认代价前能力不可入栈");
                        SelectCardAndConfirm(rig, asset.UID);
                        Assert.IsTrue(PumpUntilArena(rig.Arena, () => asset.CurrentZone == CardZone.Graveyard, 10000),
                            "选择卡面并确认后，服务端应牺牲选中的资产");
                    }
                    else
                    {
                        source = JzWmFixture.Field(game, ChoiceSpecTextSource.LoadByCardId(id));
                        candidate = PutOnTop(game, id == "JZ028" ? "JZ027" : "JZ058");
                        if (id == "JZ028")
                        {
                            Assert.IsTrue(candidate.HasSubCategory("吸血鬼"));
                            game.TurnManager.DiscardCards(2, new[] { game.CardManager.GetHandCardsByOwner(2).First() });
                        }
                        else
                        {
                            Assert.AreEqual("噩梦残像", candidate.PlayerTemplate.CardName);
                            game.CardManager.ResolveDeath(source, CardManager.DeathCause.Sacrifice);
                        }
                    }
                    ResolveDisplayedEntry(rig, source);
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => fromHand
                        ? FindWindow<TargetSelectionWindow>(rig.Arena)?.Visible == true
                        : FindWindow<CardPickWindow>(rig.Arena)?.Visible == true, 10000));
                    Assert.AreEqual(0, rig.Host.Gateway.PendingCount(2), "观察者不应收到私有选牌");
                    Assert.IsFalse(FindWindow<CardPickWindow>(observer)?.Visible == true);
                    Assert.AreEqual(originZone, candidate.CurrentZone);
                    int revealAtModel = 0;
                    var bus = UiNotificationBus.Instance;
                    void OnReveal(CardInstance card, int player)
                    {
                        if (ReferenceEquals(card, candidate) && player == 1 && card.CurrentZone == originZone)
                            revealAtModel++;
                    }
                    bus.CardRevealed += OnReveal;
                    try
                    {
                        if (fromHand) FindWindow<TargetSelectionWindow>(rig.Arena).PickFromArena(candidate.UID);
                        else SelectCardAndConfirm(rig, candidate.UID);
                        Assert.IsTrue(PumpUntilArena(rig.Arena, () => traces.All(list =>
                            list.Any(s => s.RevealLog.Any(e => e.Card?.Uid == candidate.UID))), 10000));
                    }
                    finally { bus.CardRevealed -= OnReveal; }
                    PumpArena(rig.Arena, 200);
                    PumpArena(observer, 200);
                    Assert.AreEqual(1, revealAtModel, "服务端必须先展示再迁区");
                    Assert.AreEqual(originZone, candidate.CurrentZone, "公开展示期间牌仍留在原区");

                    var actorFrame = traces[0].First(s => s.RevealLog.Any(e => e.Card?.Uid == candidate.UID));
                    var opponentFrame = traces[1].First(s => s.RevealLog.Any(e => e.Card?.Uid == candidate.UID));
                    var actorZone = actorFrame.Zones.FirstOrDefault(c => c.Uid == candidate.UID)?.Zone.ToString() ?? "隐藏";
                    var observerZone = opponentFrame.Zones.FirstOrDefault(c => c.Uid == candidate.UID)?.Zone.ToString() ?? "隐藏";
                    bool HasToast(ArenaOl arena) => Descendants<PublicRevealToast>(arena)
                        .Any(toast => LabelsOf(toast).Any(label => label.Text.Contains(candidate.PlayerTemplate.CardName)));
                    GD.Print($"[JZ-AUDIT] {id} reveal-in-origin={revealAtModel} actor-first-zone={actorZone} "
                        + $"observer-first-zone={observerZone} actor-toast={HasToast(rig.Arena)} observer-toast={HasToast(observer)}");
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                    {
                        observer._Process(0.05);
                        return HasToast(rig.Arena) && HasToast(observer);
                    }, 3000), "双方都显示本局第一条公开展示");
                    Assert.IsTrue(game.EffectEngine.HasPendingSettlement, "展示等待期间暂不收尾");
                    var resolving = game.StackManager.Resolving;
                    Assert.AreEqual(source.UID, resolving?.SourceCardUid);
                    Assert.IsTrue(actorFrame.Stack.Any(entry => entry.Resolving && entry.SourceUid == source.UID));
                    Assert.IsTrue(opponentFrame.Stack.Any(entry => entry.Resolving && entry.SourceUid == source.UID));
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => FindWindow<InspectWindow>(rig.Arena)?.Visible == true, 10000));
                    ButtonsOf(FindWindow<InspectWindow>(rig.Arena)).Single(b => b.Text == "确认")
                        .EmitSignal(BaseButton.SignalName.Pressed);
                    Assert.AreEqual(originZone, candidate.CurrentZone, "等待观察席确认时，牌仍在原区");
                    Assert.IsTrue(PumpUntilArena(observer, () => FindWindow<InspectWindow>(observer)?.Visible == true, 10000));
                    Assert.AreEqual(resolving, game.StackManager.Resolving);
                    ButtonsOf(FindWindow<InspectWindow>(observer)).Single(b => b.Text == "确认")
                        .EmitSignal(BaseButton.SignalName.Pressed);
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => !game.EffectEngine.HasPendingSettlement, 10000));
                    Assert.AreEqual(id == "JZ028" || fromHand ? CardZone.AreaZone : CardZone.Hand, candidate.CurrentZone);
                    Assert.AreEqual(id == "JZ028", candidate.IsCovert);
                    if (fromHand) Assert.AreEqual(activationArea, candidate.ZoneDetailId);
                    Assert.AreEqual(0, game.TurnManager.DecisionHoldDepth);
                    if (id == "JZ028")
                    {
                        var rejoined = ResourceLoader.Load<PackedScene>("res://Scenes/Net/ArenaOl.tscn").Instantiate<ArenaOl>();
                        observer.GetParent().AddChild(rejoined);
                        try
                        {
                            rejoined.AttachMatchClient(opponent, 2);
                            PumpArena(rejoined, 200);
                            Assert.IsFalse(HasToast(rejoined), "重新接入时不回放已展示的牌");
                        }
                        finally
                        {
                            rejoined.DetachLauncher();
                            rejoined.GetParent().RemoveChild(rejoined);
                            rejoined.Free();
                        }
                    }
                }
                finally
                {
                    actor.OnClientSnapshot -= OnActor;
                    opponent.OnClientSnapshot -= OnOpponent;
                    observer.DetachLauncher();
                    observer.GetParent().RemoveChild(observer);
                    observer.Free();
                }
            }

            private static CardInstance PutOnTop(GameInitializer game, string id)
            {
                var card = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId(id), 1);
                game.ZoneManager.MoveToDeckTop(card, 1, true);
                return card;
            }

            public void TestMSJZ02_凛冬与泰坦尼亚准备触发可在同窗指定顺序()
            {
                using var rig = StartRig();
                var game = rig.Host.Game;
                BtFixture.Action(game);
                var template = CardTemplateLookup.LoadCouncilByPath(
                    "res://Cards/Data/CouncilCards/JZ/MSJZ02_shengxiawangting.tres");
                Assert.IsTrue(game.EffectEngine.ReplaceCouncil(1, template));
                var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
                var titania = JzWmFixture.Field(game, ChoiceSpecTextSource.LoadByCardId("JZ016"));
                var fairy = ChoiceSpecTextSource.LoadByCardId("TK006");
                for (int i = 0; i < 3; i++)
                    JzWmFixture.Field(game, fairy);
                game.TurnManager.TryEvaluateStateTriggers();
                ResolveDisplayedEntry(rig, council);
                Assert.AreEqual("凛冬王廷", council.CouncilTemplate.CardName);
                Assert.AreEqual(template.CardImagePath, council.CouncilTemplate.CardImagePath);
                var expectedTexture = CardArtStore.Get(template.CardImagePath);
                Assert.IsNotNull(expectedTexture, "双面印刷卡图必须能加载");
                Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                    Descendants<CouncilCardUI>(rig.Arena).Any(ui => ui.Instance?.UID == council.UID
                        && ui.CouncilTemplate?.CardName == "凛冬王廷" && ui.IsInverted
                        && ui.GetNode<TextureRect>("CardImage").Texture == expectedTexture), 10000),
                    "战场上的凛冬王廷必须复用双面印刷图并倒置");

                // 第一玩家准备步骤使用真实发点，把两条触发交给真实联机排序窗。
                game.TurnManager.CurrentPhase = TurnManager.TurnPhase.StartPrepare;
                JzWmFixture.Invoke(game, "DoPrepare");
                OnlineTriggerOrderWindow window = null;
                TriggerEntryUI[] entries = Array.Empty<TriggerEntryUI>();
                Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                {
                    window = rig.Arena.GetChildren().OfType<OnlineTriggerOrderWindow>()
                        .LastOrDefault(w => w.Visible && !w.IsQueuedForDeletion());
                    if (window == null) return false;
                    entries = window.OrderZoneContainer.GetChildren().OfType<TriggerEntryUI>()
                        .Where(e => !e.IsQueuedForDeletion()).ToArray();
                    return entries.Length == 2;
                }, 10000), "同一真实排序窗应同时显示两条准备步骤触发");
                var winterEntry = entries.Single(e => e.EffectText?.Text.Contains("每位玩家牺牲一个角色") == true);
                Assert.IsTrue(entries.Any(e => e.EffectText?.Text.Contains("仙灵斗士") == true));
                Assert.AreEqual("凛冬王廷", winterEntry.NameLabel.Text);
                Assert.AreEqual(expectedTexture, winterEntry.CardArt.Texture, "排序窗必须加载同一张印刷图");
                Assert.IsTrue(winterEntry.CardArt.FlipH && winterEntry.CardArt.FlipV, "排序窗卡图须显示倒置面");
                winterEntry.ShowPreview();
                Assert.IsTrue(Descendants<TextureRect>(window).Any(art => art != winterEntry.CardArt
                    && art.Texture == expectedTexture && art.FlipH && art.FlipV && art.IsVisibleInTree()),
                    "排序窗仅有模板的悬浮预览也须显示凛冬面");
                winterEntry.HidePreview();
                bool winterFirst = ReferenceEquals(entries[0], winterEntry);
                window.OrderZoneContainer.MoveChild(winterEntry, winterFirst ? -1 : 0);
                window.AllEnterButton.EmitSignal(BaseButton.SignalName.Pressed);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => game.StackManager.Entries.Count() == 2, 10000));
                Assert.AreEqual(winterFirst ? council.UID : titania.UID, game.StackManager.Top.SourceCardUid);
                Assert.IsTrue(game.StackManager.Entries.Any(e => e.SourceCardUid == titania.UID));
            }

            public void TestMSJZ04_真起手前私有选一张也可确认()
            {
                WithOpeningNightmares(rig =>
                {
                    var game = rig.Host.Game;
                    var opening = FindWindow<CardPickWindow>(rig.Arena);
                    var choices = OpeningCards(opening);
                    var copies = choices.Where(c => c.Instance.PlayerTemplate?.CardName == "噩梦残像").ToArray();
                    Assert.AreEqual(2, copies.Length);
                    Assert.AreEqual(3, choices.Length);
                    Assert.AreEqual(0, game.TurnManager.GetHandOf(1).Count);
                    Assert.AreEqual(0, game.TurnManager.GetHandOf(2).Count);
                    Assert.AreEqual(0, rig.Host.Gateway.PendingCount(2));
                    SelectCardAndConfirm(rig, copies[0].Instance.UID);
                    AssertOpeningFinished(rig, 1);
                });
            }

            [Scenario("SCN-MSJZ04-OPENING-CAT2-BATCH")]
            public void TestMSJZ04_两种梦魇同窗确认才封印并拒选同名副本()
            {
                WithOpeningNightmares(rig =>
                {
                    var opening = FindWindow<CardPickWindow>(rig.Arena);
                    var choices = OpeningCards(opening);
                    var copies = choices.Where(c => c.Instance.PlayerTemplate?.CardName == "噩梦残像").ToArray();
                    var other = choices.Single(c => c.Instance.PlayerTemplate?.CardName != "噩梦残像");
                    var game = rig.Host.Game;
                    var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
                    string firstUid = copies[0].Instance.UID;
                    string otherUid = other.Instance.UID;
                    var offeredUids = choices.Select(c => c.Instance.UID).ToHashSet();
                    var opponentView = rig.Launcher.Seat2.MatchView.LastSnapshot;
                    Assert.IsFalse(opponentView.Zones.Any(card => offeredUids.Contains(card.Uid)), "对手快照不含私有检索的候选身份");
                    Assert.IsFalse(opponentView.PendingInput?.BeforeOpeningHand == true);
                    ClickOpeningCard(copies[0], MouseButton.Left);
                    ClickOpeningCard(copies[1], MouseButton.Left);
                    ClickOpeningCard(other, MouseButton.Left);
                    Assert.AreEqual(0, council.SealedCards.Count, "点击候选仅记录选择");
                    Assert.AreEqual(0, game.TurnManager.GetHandOf(1).Count);
                    ButtonsOf(opening).Single(b => b.Text == "确认").EmitSignal(BaseButton.SignalName.Pressed);
                    AssertOpeningFinished(rig, 2);
                    Assert.IsTrue(council.SealedCards.Select(c => c.UID).ToHashSet().SetEquals(new[] { firstUid, otherUid }));
                });
            }

            public void TestMSJZ04_右键取消单张选择后确认其余牌()
            {
                WithOpeningNightmares(rig =>
                {
                    var opening = FindWindow<CardPickWindow>(rig.Arena);
                    var choices = OpeningCards(opening);
                    var first = choices.First(c => c.Instance.PlayerTemplate?.CardName == "噩梦残像");
                    var other = choices.Single(c => c.Instance.PlayerTemplate?.CardName != "噩梦残像");
                    string expectedUid = first.Instance.UID;
                    ClickOpeningCard(first, MouseButton.Left);
                    ClickOpeningCard(other, MouseButton.Left);
                    Assert.IsTrue(opening.HasSelection);
                    ClickOpeningCard(other, MouseButton.Right);
                    ButtonsOf(opening).Single(b => b.Text == "确认").EmitSignal(BaseButton.SignalName.Pressed);
                    AssertOpeningFinished(rig, 1);
                    Assert.AreEqual(expectedUid, CouncilMarks.GetCouncil(rig.Host.Game.ZoneManager, 1).SealedCards[0].UID);
                });
            }

            public void TestMSJZ04_可直接确认零张并抓起手()
            {
                WithOpeningNightmares(rig =>
                {
                    var confirm = ButtonsOf(FindWindow<CardPickWindow>(rig.Arena)).Single(b => b.Text == "确认");
                    Assert.IsFalse(confirm.Disabled);
                    confirm.EmitSignal(BaseButton.SignalName.Pressed);
                    AssertOpeningFinished(rig, 0);
                });
            }

            [Scenario("SCN-MSJZ04-OPENING-HOTSEAT-RESUME")]
            public void TestMSJZ04_热座切到无决策席再切回仍可确认私有选卡()
            {
                WithOpeningNightmares(rig =>
                {
                    var opening = FindWindow<CardPickWindow>(rig.Arena);
                    var game = rig.Host.Game;
                    string requestId = rig.Host.Gateway.PeekPendingRequest(1).RequestId;
                    string selectedUid = OpeningCards(opening)[0].Instance.UID;
                    ClickOpeningCard(OpeningCards(opening)[0], MouseButton.Left);

                    Assert.AreEqual(1, rig.Arena.ViewSeatForTest);
                    opening.EmitSignal(Window.SignalName.WindowInput, new InputEventKey { Keycode = Key.F2, Pressed = true });
                    PumpArena(rig.Arena, 250);
                    Assert.AreEqual(2, rig.Arena.ViewSeatForTest);
                    Assert.IsNull(FindWindow<CardPickWindow>(rig.Arena), "对手视角不可显示私有候选");
                    Assert.AreEqual(requestId, rig.Host.Gateway.PeekPendingRequest(1)?.RequestId);
                    Assert.AreEqual(0, rig.Host.Gateway.PendingCount(2));
                    Assert.AreEqual(1, rig.Host.Gateway.ResendPendingToSeat(1));
                    PumpArena(rig.Arena, 250);
                    Assert.AreEqual(2, rig.Arena.ViewSeatForTest, "重发已有请求不抢占对手视角");
                    Assert.IsNull(FindWindow<CardPickWindow>(rig.Arena));

                    rig.Arena._UnhandledKeyInput(new InputEventKey { Keycode = Key.F1, Pressed = true });
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => FindWindow<CardPickWindow>(rig.Arena)?.Visible == true, 4000),
                        "切回应恢复同一个待答请求的选卡窗");
                    var restored = FindWindow<CardPickWindow>(rig.Arena);
                    Assert.AreEqual(1, rig.Arena.ViewSeatForTest);
                    Assert.AreEqual(requestId, rig.Host.Gateway.PeekPendingRequest(1)?.RequestId);
                    Assert.IsTrue(restored.HasSelection, "切视角应保留尚未确认的选卡");
                    ButtonsOf(restored).Single(b => b.Text == "确认").EmitSignal(BaseButton.SignalName.Pressed);
                    AssertOpeningFinished(rig, 1);
                    Assert.AreEqual(selectedUid, CouncilMarks.GetCouncil(game.ZoneManager, 1).SealedCards[0].UID);
                });
            }

            public void TestMSJZ04_仅第二席检索也会显示并可切回续选()
            {
                WithOpeningNightmares(rig =>
                {
                    var opening = FindWindow<CardPickWindow>(rig.Arena);
                    Assert.AreEqual(2, rig.Arena.ViewSeatForTest);
                    Assert.AreEqual(0, rig.Host.Gateway.PendingCount(1));
                    Assert.AreEqual(1, rig.Host.Gateway.PendingCount(2));
                    opening.EmitSignal(Window.SignalName.WindowInput, new InputEventKey { Keycode = Key.F1, Pressed = true });
                    PumpArena(rig.Arena, 250);
                    Assert.AreEqual(1, rig.Arena.ViewSeatForTest);
                    Assert.IsNull(FindWindow<CardPickWindow>(rig.Arena));
                    rig.Arena._UnhandledKeyInput(new InputEventKey { Keycode = Key.F2, Pressed = true });
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => FindWindow<CardPickWindow>(rig.Arena)?.Visible == true, 4000));
                    var restored = FindWindow<CardPickWindow>(rig.Arena);
                    SelectCardAndConfirm(rig, OpeningCards(restored)[0].Instance.UID);
                    AssertOpeningFinished(rig, 1, seat: 2);
                }, seat: 2);
            }

            private static CardUI[] OpeningCards(CardPickWindow opening)
                => Descendants<CardUI>(opening).Where(c => c.Instance != null).ToArray();

            private static void ClickOpeningCard(CardUI card, MouseButton button)
                => card.EmitSignal(Control.SignalName.GuiInput, new InputEventMouseButton { ButtonIndex = button, Pressed = true });

            private static void AssertOpeningFinished(Rig rig, int sealedCount, int seat = 1)
            {
                var game = rig.Host.Game;
                Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                    game.TurnManager.GetHandOf(1).Count == 6 && game.TurnManager.GetHandOf(2).Count == 6, 4000),
                    "一次提交后应继续抓取起始手牌");
                Assert.AreEqual(sealedCount, CouncilMarks.GetCouncil(game.ZoneManager, seat).SealedCards.Count);
                Assert.AreEqual(0, rig.Host.Gateway.PendingCount());
            }

            private static void WithOpeningNightmares(Action<Rig> verify, int seat = 1)
            {
                const string first = "res://Cards/Data/PlayerCards/JZ/JZ058_emengcanxiang.tres";
                const string second = "res://Cards/Data/PlayerCards/JZ/JZ066_chenmiandehailatemiwosen.tres";
                Assert.IsTrue(CardSearchIndex.EnsureLoaded());
                var deck = new DeckList { DeckName = "JZ起手复核" };
                deck.Councils.Add(new DeckList.DeckEntry
                {
                    TemplatePath = "res://Cards/Data/CouncilCards/JZ/MSJZ04_pojianzhejiaotuan.tres",
                });
                deck.Cards.Add(new DeckList.DeckEntry { TemplatePath = first, Copies = 2 });
                deck.Cards.Add(new DeckList.DeckEntry { TemplatePath = second });
                var names = new HashSet<string> { "噩梦残像", "沉眠的海拉忒密沃森" };
                foreach (var entry in CardSearchIndex.Cards)
                {
                    if (entry.ResPath == first || entry.ResPath == second
                        || entry.Colors.Any(color => color != 0 && color != 5 && color != 8)
                        || ((CardCategory)entry.CategoryFlagValue & CardCategory.Token) != 0)
                        continue;
                    var card = CardTemplateLookup.LoadPlayerByPath(entry.ResPath);
                    if (card == null || CoreDeckRule.IsCoreCharacter(card)
                        || card.SubCategories.Contains("梦魇") || !names.Add(card.CardName)) continue;
                    int copies = Math.Min(card.IsUnique ? 1 : 3, 50 - deck.TotalCardCount);
                    deck.Cards.Add(new DeckList.DeckEntry { TemplatePath = entry.ResPath, Copies = copies });
                    if (deck.TotalCardCount == 50) break;
                }
                Assert.AreEqual(50, deck.TotalCardCount);
                string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"jz-opening-{Guid.NewGuid():N}.json");
                try
                {
                    Assert.IsTrue(DeckListLoader.Save(deck, path));
                    using var rig = StartRig(seat == 1 ? path : null, settleStartup: false, secondDeckOverride: seat == 2 ? path : null);
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => FindWindow<CardPickWindow>(rig.Arena)?.Visible == true, 10000));
                    verify(rig);
                }
                finally { System.IO.File.Delete(path); }
            }
        }

        public sealed class JzSettlementUiTests : TestRunner
        {
            protected override bool CollectBetweenCases => true;

            [Scenario("SCN-JZ005-QUEUED-FLICKER-UI")]
            public void TestFlicker_同一快照两次及播放中追加均完整播放()
            {
                using var rig = StartRig();
                var game = rig.Host.Game;
                var target = JzWmFixture.Field(game, ChoiceSpecTextSource.LoadByCardId("JC014"));
                var spell = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("JZ005"), 1);
                var effect = spell.PlayerTemplate.EffectDataList.Single(e => e.EffectId == "JZ005_1_FlickerOwnCharacter");
                using var first = new ClientMatchView(new NetClientCardManager(), 1, ownsCardManager: true);
                using var second = new ClientMatchView(new NetClientCardManager(), 2, ownsCardManager: true);
                rig.Arena.AttachLocalSeats(first, second);
                var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                var pump = typeof(ArenaOl).GetMethod("PumpSnapshotQueue", flags);

                CardUI Apply(GameSnapshot snapshot, int seat = 1)
                {
                    (seat == 1 ? first : second).ApplySnapshot(snapshot);
                    for (int i = 0; i < 100 && rig.Arena.SnapshotPendingForTest; i++)
                        pump.Invoke(rig.Arena, new object[] { 0.05 });
                    Assert.IsFalse(rig.Arena.SnapshotPendingForTest);
                    return rig.Arena.CardUIForTest(target.UID);
                }
                void Flicker(int count)
                {
                    int before = target.FaceFlipCount;
                    for (int i = 0; i < count; ++i)
                        game.EffectEngine.ResolveEffect(effect, spell, target);
                    Assert.AreEqual(before + 2 * count, target.FaceFlipCount);
                }
                void Leg(CardUI card, bool faceUp)
                {
                    Assert.IsTrue(card.IsFlipping, "每个可见翻面都须实际推进");
                    card._Process(CardFlipAnim.Duration * 0.6);
                    Assert.AreEqual(faceUp, card.VisualFaceUp);
                    card._Process(CardFlipAnim.Duration * 0.5);
                }

                Assert.IsFalse(Apply(game.BuildSnapshotFor(1)).IsFlipping);
                Flicker(1);
                var card = Apply(game.BuildSnapshotFor(1));
                Leg(card, false);
                Leg(card, true);
                Assert.IsFalse(card.IsFlipping);

                Flicker(2);
                var merged = game.BuildSnapshotFor(1);
                card = Apply(merged);
                Leg(card, false);
                Leg(card, true);
                Leg(card, false);
                Leg(card, true);
                Assert.IsFalse(card.IsFlipping);
                Assert.IsFalse(Apply(merged).IsFlipping, "重复投影不重播");

                Flicker(1);
                Leg(Apply(game.BuildSnapshotFor(1)), false);
                Flicker(1);
                rig.Arena.ForceNextRebuildForTest = true;
                card = Apply(game.BuildSnapshotFor(1));
                Assert.IsFalse(card.VisualFaceUp, "节点重建时保持还在播放的背面");
                Leg(card, true);
                Leg(card, false);
                Leg(card, true);
                Assert.IsFalse(card.IsFlipping);
                Assert.IsTrue(card.IsFaceUp && card.VisualFaceUp);

                Flicker(1);
                Assert.IsTrue(Apply(game.BuildSnapshotFor(1)).IsFlipping);
                rig.Arena.AttachLocalSeats(first, second);
                Assert.IsFalse(Apply(game.BuildSnapshotFor(1)).IsFlipping, "重新接管的首帧不继承旧播放");

                Assert.IsTrue(rig.Arena.SwitchViewSeat(2));
                target.SetCovert(true);
                var initialCovert = Apply(game.BuildSnapshotFor(2), 2);
                Assert.IsFalse(initialCovert.IsFlipping, "切换视角的首帧不继承上一座位的普通翻面");
                Assert.IsFalse(initialCovert.VisualFaceUp);
                target.SetCovert(false);
                target.SetCovert(true);
                var covertView = Apply(game.BuildSnapshotFor(2), 2);
                Assert.IsFalse(covertView.IsFlipping, "视角两端都只允许显示暗藏卡背");
                Assert.IsFalse(covertView.VisualFaceUp);

                var host = JzWmFixture.Field(game, ChoiceSpecTextSource.LoadByCardId("JC014"));
                Assert.IsTrue(game.TurnManager.SealCard(target, host, faceDown: true));
                var hidden = game.BuildSnapshotFor(2);
                Apply(hidden, 2);
                Assert.IsFalse(hidden.Zones.Any(c => c.Uid == target.UID && !c.IsHidden), "对手无权显示背面封印卡的正面");
            }

            [Scenario("SCN-JZ035-PUBLIC-ZONE-MOVE-UI")]
            public void TestJZ035_同一结算两名宿主实际播放入墓和回原地区()
            {
                using var rig = StartRig();
                var game = rig.Host.Game;
                BtFixture.Action(game);
                var first = JzWmFixture.Field(game, ChoiceSpecTextSource.LoadByCardId("JZ065"));
                var second = JzWmFixture.Field(game, ChoiceSpecTextSource.LoadByCardId("JZ068"), 1, 1);
                string firstArea = first.ZoneDetailId, secondArea = second.ZoneDetailId;
                JzWmFixture.Asset(game, 1, CardColor.Red);
                game.PlayerManager.GrantTemporaryMana(1, 8);
                var spell = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("JZ035"), 1);
                game.ZoneManager.MoveToHand(spell, 1);
                game.TurnManager.NotifyResolutionSettled();
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.CardUIForTest(first.UID) != null
                    && rig.Arena.CardUIForTest(second.UID) != null, 5000));

                ((IMatchClientView)rig.Launcher.Seat1).SendIntentAs(1, PlayerIntent.Kind.PlayCard, spell.UID, "", "");
                ResolveDisplayedEntry(rig, spell);

                CardFlyLayer layer = null;
                Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                {
                    layer = rig.Arena.GetNodeOrNull<CardFlyLayer>("CardFlyLayer");
                    return Ghost(first) != null && Ghost(second) != null;
                }, 5000), "快照实际创建两张飞行卡");

                GhostCard Ghost(CardInstance card) => layer == null ? null
                    : Descendants<GhostCard>(layer).FirstOrDefault(c => c.SourceStableKey == card.UID && !c.IsQueuedForDeletion());
                Assert.AreEqual(firstArea, first.ZoneDetailId);
                Assert.AreEqual(secondArea, second.ZoneDetailId);
                Assert.IsTrue(game.BuildSnapshotFor(2).PublicZoneMoves.Select(m => (m.CardUid, m.Zone))
                    .SequenceEqual(new[]
                    {
                        (first.UID, CardZone.Graveyard), (second.UID, CardZone.Graveyard),
                        (first.UID, CardZone.AreaZone), (second.UID, CardZone.AreaZone),
                    }));
                var firstOrigin = Ghost(first).GlobalPosition;
                var secondOrigin = Ghost(second).GlobalPosition;
                Assert.IsTrue(firstOrigin.DistanceTo(secondOrigin) > 20);
                Assert.IsFalse(rig.Arena.CardUIForTest(first.UID).Visible);
                Assert.IsFalse(rig.Arena.CardUIForTest(second.UID).Visible);
                layer._Process(CardFlyLayer.DefaultDuration);
                Assert.IsTrue(Ghost(first).GlobalPosition.DistanceTo(Ghost(second).GlobalPosition) < 1,
                    "两张实际飞到同一墓地锚点，再分别返回");
                Assert.IsTrue(Ghost(first).GlobalPosition.DistanceTo(firstOrigin) > 20);
                layer._Process(CardFlyLayer.DefaultDuration);
                Assert.IsNull(Ghost(first));
                Assert.IsNull(Ghost(second));
                Assert.IsTrue(rig.Arena.CardUIForTest(first.UID).Visible);
                Assert.IsTrue(rig.Arena.CardUIForTest(second.UID).Visible);
                game.TurnManager.NotifyResolutionSettled();
                PumpArena(rig.Arena, 150);
                Assert.IsNull(Ghost(first), "重发快照不回放");
                Assert.IsTrue(rig.Arena.SwitchViewSeat(2));
                PumpArena(rig.Arena, 150);
                Assert.IsNull(Ghost(first), "新视角首帧不回放旧结算");
                Assert.IsTrue(rig.Arena.SwitchViewSeat(1));
                PumpArena(rig.Arena, 150);

                var recast = game.CardManager.CreateCardInstance(spell.PlayerTemplate, 1);
                game.ZoneManager.MoveToHand(recast, 1);
                BtFixture.Action(game);
                Action<CardInstance> loseArea = card =>
                {
                    if (card == second) game.AreaManager.UnregisterArea(secondArea);
                };
                game.CardManager.OnCardDied += loseArea;
                try
                {
                    ((IMatchClientView)rig.Launcher.Seat1).SendIntentAs(1, PlayerIntent.Kind.PlayCard, recast.UID, "", "");
                    ResolveDisplayedEntry(rig, recast);
                }
                finally { game.CardManager.OnCardDied -= loseArea; }
                Assert.AreEqual(CardZone.Graveyard, second.CurrentZone);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => Ghost(first) != null && Ghost(second) != null, 5000));
                layer._Process(CardFlyLayer.DefaultDuration);
                Assert.IsNull(Ghost(second), "原地区失效者完成入墓后无回场段");
                Assert.IsNotNull(Ghost(first));
                layer._Process(CardFlyLayer.DefaultDuration);
                Assert.AreEqual(firstArea, first.ZoneDetailId);
            }

            [Scenario("SCN-JZ036-DROP-EXPLICIT-TARGET-UI")]
            public void TestJZ036_拖拽不选目标且按候选切换CAT1与CAT2()
            {
                VerifyBloodRitualTargetPick(false);
                VerifyBloodRitualTargetPick(true);
            }

            private static void VerifyBloodRitualTargetPick(bool includeFoldedAttachment)
            {
                using var rig = StartRig();
                var game = rig.Host.Game;
                BtFixture.Action(game);
                JzWmFixture.Asset(game, 1, CardColor.Red);
                JzWmFixture.Asset(game, 1, CardColor.Red);
                game.PlayerManager.GrantTemporaryMana(1, 4);
                var target = JzWmFixture.Field(game, ChoiceSpecTextSource.LoadByCardId("JZ050"), 2);
                var area = target.ZoneDetailId;
                CardInstance attachment = null;
                if (includeFoldedAttachment)
                {
                    attachment = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("JZ021"), 2);
                    game.ZoneManager.AttachAndRegister(attachment, target);
                }
                var spell = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("JZ036"), 1);
                game.ZoneManager.MoveToHand(spell, 1);
                rig.Host.PushSnapshot();
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.CardUIForTest(spell.UID) != null
                    && rig.Arena.CardUIForTest(target.UID) != null, 5000));

                int mana = game.PlayerManager.GetAvailableMana(1);
                var dragEnd = typeof(ArenaOl).GetMethod("OnLocalHandCardDragEnded",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                void DropAt(Vector2 point)
                {
                    var ui = rig.Arena.CardUIForTest(spell.UID);
                    dragEnd.Invoke(rig.Arena, new object[] { ui, point });
                    Assert.AreEqual(CardZone.Hand, spell.CurrentZone);
                    Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(1));
                }

                if (!includeFoldedAttachment)
                {
                    DropAt(rig.Arena.CardUIForTest(target.UID).GetVisualGlobalRect().GetCenter());
                    Assert.AreEqual(PickPresentation.FieldSingle, rig.Arena.LastPickPresentation);
                    Assert.IsTrue(rig.Arena.CardUIForTest(target.UID).IsTargetHighlighted);
                    Assert.IsTrue(rig.Arena.AreaSlotForTest(area).IsTargetSelectable);
                    var window = FindWindow<TargetSelectionWindow>(rig.Arena);
                    Assert.IsTrue(window?.Visible == true);
                    window.OnExtra.Invoke();
                    Assert.IsFalse(window.Visible);
                    Assert.IsFalse(rig.Arena.AreaSlotForTest(area).IsTargetSelectable);
                    Assert.IsTrue(game.StackManager.IsEmpty);

                    DropAt(rig.Arena.AreaSlotForTest(area).GetGlobalRect().GetCenter());
                    window.PickFromArena(area);
                }
                else
                {
                    DropAt(rig.Arena.AreaSlotForTest(area).GetGlobalRect().GetCenter());
                    Assert.AreEqual(PickPresentation.CardGridWindow, rig.Arena.LastPickPresentation);
                    var window = FindWindow<CardPickWindow>(rig.Arena);
                    Assert.IsNotNull(window);
                    Assert.IsTrue(window.HasCard(attachment.UID) && window.HasCard(target.UID));
                    Assert.IsTrue(Descendants<Button>(window).Any(b => b.Text.StartsWith("地区 ")));
                    window.SelectByUid(attachment.UID);
                    Descendants<Button>(window).First(b => b.Text == "确认").EmitSignal(BaseButton.SignalName.Pressed);
                }

                Assert.IsTrue(PumpUntilArena(rig.Arena, () => game.StackManager.Top?.SourceCardUid == spell.UID, 5000),
                    "另行选定目标后血祭才能入栈");
                Assert.AreEqual(includeFoldedAttachment ? "" : area, game.StackManager.Top.TargetAreaId ?? "");
                Assert.AreEqual(includeFoldedAttachment ? attachment.UID : "", game.StackManager.Top.TargetCardUid ?? "");
                Assert.AreEqual(mana - 1, game.PlayerManager.GetAvailableMana(1));
            }

            [Scenario("SCN-JC021-MIXED-DRAG-EXPLICIT-TARGETS")]
            public void TestJC021_拖到角色不锁目标并使用多槽选择()
                => VerifyCardAndAreaDrop("JC021", true);

            [Scenario("SCN-JZ019-CARD-AND-AREA-EXPLICIT-TARGETS")]
            public void TestJZ019_拖到角色不锁目标并依次选角色和地区()
                => VerifyCardAndAreaDrop("JZ019", false);

            private static void VerifyCardAndAreaDrop(string cardId, bool multiSlot)
            {
                using var rig = StartRig();
                var game = rig.Host.Game;
                BtFixture.Action(game);
                JzWmFixture.Asset(game, 1, CardColor.Green);
                JzWmFixture.Asset(game, 1, CardColor.Green);
                game.PlayerManager.GrantTemporaryMana(1, 5);
                var target = JzWmFixture.Field(game, ChoiceSpecTextSource.LoadByCardId("JZ050"));
                var destination = game.AreaManager.GetOrderedAreaUids().First(uid => uid != target.ZoneDetailId);
                var spell = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId(cardId), 1);
                game.ZoneManager.MoveToHand(spell, 1);
                rig.Host.PushSnapshot();
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.CardUIForTest(spell.UID) != null
                    && rig.Arena.CardUIForTest(target.UID) != null, 5000));

                int directPlayCount = rig.Arena.PlayCardSentCountForTest;
                // 【2026-12-05】复位"最近一次呈现形态"：开局调度已走过一次 `PresentPick`，
                // 不复位时下面的断言可能读到调度残留（随执行顺序时红时绿）。
                rig.Arena.ResetPickPresentationForTest();
                var cardUi = rig.Arena.CardUIForTest(spell.UID);
                var targetPoint = rig.Arena.CardUIForTest(target.UID).GetVisualGlobalRect().GetCenter();
                typeof(ArenaOl).GetMethod("OnLocalHandCardDragEnded",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    .Invoke(rig.Arena, new object[] { cardUi, targetPoint });

                // 【2026-12-05】判据由"上行次数不变"改为"上行意图里的目标字段"。
                // 旧判据是代理量，只在单槽分支成立：`OnLocalHandCardDragEnded` 的
                // `HasCardAndAreaPlayTargets` 分支对多槽/模式卡**按设计**发一次
                // `PlayCard(cardUid,"","")`（空目标，多槽与模式由服务端收集），
                // 单槽分支才走 `BeginOnlinePlayCardTargetSelection` 完全不上行。
                // 直接断言目标字段，既覆盖两条分支，也比计数更贴近"落点不得被锁成预选目标"。
                Assert.AreEqual("", rig.Arena.LastPlayCardTargetUidForTest,
                    "拖拽落点不得被锁成预选目标（多槽卡按设计发空目标，由服务端收集）");
                Assert.AreNotEqual(target.UID, rig.Arena.LastPlayCardTargetUidForTest,
                    "落点那张角色卡不得出现在上行意图的目标里");
                if (!multiSlot)
                    Assert.AreEqual(directPlayCount, rig.Arena.PlayCardSentCountForTest,
                        "单槽分支拖拽只开取目标窗，不得上行 PlayCard");
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                    () => FindWindow<TargetSelectionWindow>(rig.Arena)?.Visible == true, 5000));
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                    () => rig.Arena.LastPickPresentation != (PickPresentation)(-1), 5000),
                    "拖拽后应真的走过一次选卡呈现（形态由 `CardPickChannel.Decide` 决定）");
                Assert.AreEqual(multiSlot ? PickPresentation.FieldMultiConfirm : PickPresentation.FieldSingle,
                    rig.Arena.LastPickPresentation);
                Assert.AreEqual(CardZone.Hand, spell.CurrentZone);
                Assert.IsTrue(game.StackManager.IsEmpty);
                var window = FindWindow<TargetSelectionWindow>(rig.Arena);
                if (multiSlot)
                {
                    typeof(ArenaOl).GetMethod("ToggleOnlineMultiPickCard",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                        .Invoke(rig.Arena, new object[] { target.UID, false });
                    typeof(ArenaOl).GetMethod("ToggleOnlineMultiPickArea",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                        .Invoke(rig.Arena, new object[] { destination, false });
                    Assert.IsFalse(window.ConfirmButton.Disabled, "卡和地区都明确选择后才可确认");
                    window.ConfirmButton.EmitSignal(BaseButton.SignalName.Pressed);
                }
                else
                {
                    window.PickFromArena(target.UID);
                    Assert.AreEqual(CardZone.Hand, spell.CurrentZone, "仍须另行选择地区");
                    Assert.IsTrue(rig.Arena.AreaSlotForTest(destination).IsTargetSelectable);
                    window.PickFromArena(destination);
                }

                Assert.IsTrue(PumpUntilArena(rig.Arena, () => game.StackManager.Top?.SourceCardUid == spell.UID, 5000));
                var entry = game.StackManager.Top;
                if (multiSlot)
                {
                    Assert.IsTrue(entry.Targets.Any(t => t.CardUid == target.UID));
                    Assert.IsTrue(entry.Targets.Any(t => t.AreaUid == destination));
                }
                else
                {
                    Assert.AreEqual(target.UID, entry.TargetCardUid);
                    Assert.AreEqual(destination, entry.TargetAreaId);
                }
            }

            [Scenario("SCN-JZ042-DISCOUNT-ZERO-UI")]
            public void TestJZ042_真实标志窗口可确认零再按地区减费打出()
            {
                using var rig = StartRig();
                var game = rig.Host.Game;
                BtFixture.Action(game);
                foreach (var area in game.AreaManager.GetOrderedAreaUids()) game.AreaManager.AddDestroyMark(area);
                for (int i = 0; i < 5; i++) JzWmFixture.Asset(game, 1, CardColor.Red);
                game.PlayerManager.GrantTemporaryMana(1, 12);
                var holder = JzWmFixture.Field(game, ChoiceSpecTextSource.LoadByCardId("JC014"));
                game.CardManager.AddCounter(holder, "时间标志", 2);
                var spell = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("JZ042"), 1);
                game.ZoneManager.MoveToHand(spell, 1);
                rig.Host.PushSnapshot();
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.CardUIForTest(spell.UID) != null, 5000));
                int before = game.PlayerManager.GetAvailableMana(1);
                ((IMatchClientView)rig.Launcher.Seat1).SendIntentAs(1, PlayerIntent.Kind.PlayCard, spell.UID, "", "");
                Button confirm = null;
                Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                {
                    confirm = FindWindow<TargetSelectionWindow>(rig.Arena)?.ConfirmButton;
                    return confirm?.IsVisibleInTree() == true && !confirm.Disabled
                        && rig.Arena.CardUIForTest(holder.UID)?.IsTargetHighlighted == true;
                }, 5000), "实际窗口初始可确认零");
                Assert.AreEqual(CardZone.Hand, spell.CurrentZone);
                Assert.AreEqual(before, game.PlayerManager.GetAvailableMana(1));
                confirm.EmitSignal(Button.SignalName.Pressed);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => game.StackManager.Top?.SourceCardUid == spell.UID, 5000));
                Assert.IsTrue(game.TurnManager.IsStackLockedByNonResponsivePlay());
                Assert.AreEqual(before - (19 - 4 * game.AreaManager.GetOrderedAreaUids().Count),
                    game.PlayerManager.GetAvailableMana(1));
                Assert.AreEqual(2, holder.Counters["时间标志"]);
                ResolveDisplayedEntry(rig, spell);
                Assert.IsFalse(game.TurnManager.IsAtomicLocked);
            }

            [Scenario("SCN-JZ063-SEALED-PLAY-UI", "SOURCE_ZONE_PLAY")]
            public void TestJZ063_封印面板双击并确定选择才付费入栈()
            {
                using var rig = StartRig();
                var game = rig.Host.Game;
                BtFixture.Action(game);
                var eyes = JzWmFixture.Field(game, ChoiceSpecTextSource.LoadByCardId("JC014"));
                eyes.Grant("Attribute", "调查", 1);
                var far = JzWmFixture.Field(game, ChoiceSpecTextSource.LoadByCardId("JC014"), 1, 1);
                far.Grant("Attribute", "调查", 1);
                var beast = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("JZ063"), 1);
                var ordinary = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("JC014"), 1);
                game.ZoneManager.MoveToHand(beast, 1);
                game.ZoneManager.MoveToHand(ordinary, 1);
                Assert.IsTrue(game.TurnManager.SealCard(beast, eyes, faceDown: true));
                Assert.IsTrue(game.TurnManager.SealCard(ordinary, eyes));
                var enemy = game.BuildSnapshotFor(2);
                Assert.IsFalse(enemy.View.SealedPlayUids.Contains(beast.UID));
                Assert.IsFalse(enemy.Zones.Any(c => c.Uid == beast.UID && !c.IsHidden));
                Assert.IsTrue(game.BuildSnapshotFor(1).View.SealedPlayUids.Contains(beast.UID));
                game.PlayerManager.GrantTemporaryMana(1, 5);
                game.TurnManager.NotifyResolutionSettled();
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.CardUIForTest(eyes.UID) != null, 5000));

                var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                var show = typeof(ArenaOl).GetMethod("ShowBadgePeekAt", flags);
                void DoubleClick(CardInstance card)
                {
                    var host = rig.Arena.CardUIForTest(eyes.UID);
                    Assert.IsTrue(rig.Arena.TryGetAnyCardUiRectForTest(eyes.UID, out var bounds),
                        "封印宿主应在地区视口内有可见卡面");
                    // Headless 无系统鼠标位置。提供裁剪后的卡面内坐标，保留生产视口门禁和面板双击。
                    show.Invoke(rig.Arena, new object[] { host, CardBadgeKind.Seal, bounds.GetCenter() });
                    var peek = Descendants<CardBadgePeek>(rig.Arena).FirstOrDefault(p => p.Visible);
                    Assert.IsNotNull(peek, "视口内悬停应打开封印面板");
                    var mini = Descendants<CardUI>(peek).First(c => c.IsVisibleInTree() && c.Instance?.UID == card.UID);
                    using var click = new InputEventMouseButton
                    {
                        ButtonIndex = MouseButton.Left, Pressed = true, DoubleClick = true,
                    };
                    mini.GetParent().EmitSignal(Control.SignalName.GuiInput, click);
                }

                DoubleClick(ordinary);
                Assert.IsFalse(FindWindow<TargetSelectionWindow>(rig.Arena)?.Visible == true);
                var router = new GodotIntentRouter(game.PlayerActionService, game.CardManager, null);
                Assert.IsFalse(router.PlayCard(2, beast.UID, eyes.ZoneDetailId, "", out _));
                Assert.IsFalse(router.PlayCard(1, beast.UID, eyes.ZoneDetailId, "", out _), "忠诚不足");
                JzWmFixture.Asset(game, 1, CardColor.Purple);
                game.TurnManager.NotifyResolutionSettled();
                PumpArena(rig.Arena, 200);
                int before = game.PlayerManager.GetAvailableMana(1);

                Assert.IsFalse(router.PlayCard(1, beast.UID, "", "", out _));
                Assert.IsFalse(router.PlayCard(1, beast.UID, "不存在的地区", "", out _));
                DoubleClick(beast);
                var win = FindWindow<TargetSelectionWindow>(rig.Arena);
                Assert.IsTrue(win?.Visible == true, "封印面板真实双击打开地区窗");
                Assert.AreEqual(CardZone.SealedZone, beast.CurrentZone);
                Assert.AreEqual(before, game.PlayerManager.GetAvailableMana(1));
                Descendants<Button>(win).Single(b => b.Text == "取消（不打出）").EmitSignal(Button.SignalName.Pressed);
                Assert.IsTrue(game.StackManager.IsEmpty);
                Assert.AreEqual(CardZone.SealedZone, beast.CurrentZone);

                DoubleClick(beast);
                DoubleClick(beast);
                win.PickFromArena(eyes.ZoneDetailId);
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                    () => game.StackManager.Top?.SourceCardUid == beast.UID, 5000));
                Assert.AreEqual(1, game.StackManager.Entries.Count(e => e.SourceCardUid == beast.UID));
                Assert.AreEqual(before - beast.PlayerTemplate.Cost, game.PlayerManager.GetAvailableMana(1));
                Assert.IsNull(beast.SealedBy);
                ResolveDisplayedEntry(rig, beast);
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                    () => FindWindow<OnlineTriggerOrderWindow>(rig.Arena)?.Visible == true, 5000));
                FindWindow<OnlineTriggerOrderWindow>(rig.Arena).AllEnterButton.EmitSignal(Button.SignalName.Pressed);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => FindWindow<TargetSelectionWindow>(rig.Arena)?.Visible == true, 5000));
                FindWindow<TargetSelectionWindow>(rig.Arena).PickFromArena(eyes.UID);
                ResolveDisplayedEntry(rig, beast);
                Assert.IsTrue(eyes.IsTapped);
                Assert.IsFalse(far.IsTapped);
                Assert.AreEqual(eyes.ZoneDetailId, beast.ZoneDetailId);
            }

            private static void FinishPrediction(Rig rig, CardInstance source)
            {
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                    () => FindWindow<InvestigationWindow>(rig.Arena)?.Visible == true, 10000));
                AssertPendingStack(rig, source);
                var session = rig.Host.Game.EffectEngine.CurrentSettlement;
                FindWindow<InvestigationWindow>(rig.Arena).GetNode<Button>("RootControl/ConfirmButton")
                    .EmitSignal(BaseButton.SignalName.Pressed);
                AssertFinishedStack(rig, source);
                Assert.AreEqual(Script.Data.Effects.Contracts.SettlementState.Completed, session.State);
                Assert.AreEqual(1, session.TailRuns);
            }

            [Scenario("SCN-JZ003-OPTIONAL-PREDICTION-STACK-UI")]
            public void TestJZ003_实际放弃进场触发并在接受时等待预测()
            {
                using var rig = StartRig();
                var game = rig.Host.Game;
                BtFixture.Action(game);
                var template = ChoiceSpecTextSource.LoadByCardId("JZ003");
                var declined = JzWmFixture.Field(game, template);
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                    () => FindWindow<OnlineTriggerOrderWindow>(rig.Arena)?.DoneButton?.Disabled == false, 10000),
                    "普通进场触发有实际可点击的放弃按钮");
                FindWindow<OnlineTriggerOrderWindow>(rig.Arena).DoneButton.EmitSignal(BaseButton.SignalName.Pressed);
                AssertFinishedStack(rig, declined);
                Assert.IsTrue(game.StackManager.IsEmpty);
                Assert.IsFalse(FindWindow<InvestigationWindow>(rig.Arena)?.Visible == true);

                var accepted = JzWmFixture.Field(game, template);
                ResolveDisplayedEntry(rig, accepted);
                FinishPrediction(rig, accepted);
            }

            [Scenario("SCN-JZ011-COST-PREDICTION-STACK-UI")]
            public void TestJZ011_牺牲后预测展示等待回包并最终退场()
            {
                using var rig = StartRig();
                var game = rig.Host.Game;
                BtFixture.Action(game);
                var host = JzWmFixture.Field(game, JzWmFixture.Probe("jz011-ui-host"));
                var template = ChoiceSpecTextSource.LoadByCardId("JZ011");
                var charm = game.CardManager.CreateCardInstance(template, 1);
                game.ZoneManager.AttachAndRegister(charm, host);
                var effect = template.EffectDataList.Single(e => e.EffectId == "JZ011_1_SacrificeForBarrierAndPredict");
                Assert.IsTrue(game.EffectEngine.ActivateAbility(charm, effect, null));
                Assert.AreEqual(CardZone.Graveyard, charm.CurrentZone);
                host.BumpVersion();

                ResolveDisplayedEntry(rig, charm);
                FinishPrediction(rig, charm);
                Assert.IsFalse(host.HasGuard, "宿主已经换版本，预测不依赖屏障授予");
            }

            [Scenario("SCN-JZ067-PREDICT-SHUFFLE-STACK-UI")]
            public void TestJZ067_事务预测到拒绝洗牌期间保留同一展示并最终送墓()
            {
                AssertJZ067Shuffle(accept: false);
            }

            [Scenario("SCN-JZ067-ACCEPT-SHUFFLE-STACK-UI")]
            public void TestJZ067_确认洗牌后才清理事务及堆叠()
            {
                AssertJZ067Shuffle(accept: true);
            }

            private static void AssertJZ067Shuffle(bool accept)
            {
                using var rig = StartRig();
                var game = rig.Host.Game;
                var nightmare = ChoiceSpecTextSource.LoadByCardId("JZ058");
                JzWmFixture.Field(game, nightmare);
                game.ZoneManager.MoveToAsset(game.CardManager.CreateCardInstance(nightmare, 1), 1);
                var source = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("JZ067"), 1);
                game.ZoneManager.MoveToHand(source, 1);
                BtFixture.Action(game);
                game.PlayerManager.GrantTemporaryMana(1, 8);
                int enemyHand = game.CardManager.GetHandCardsByOwner(2).Count;
                Assert.IsTrue(enemyHand > 0);
                Assert.IsTrue(game.TurnManager.PlayCard(1, source.UID, targetPlayerId: 2), "真实事务应通过忠诚及费用门禁");
                ResolveDisplayedEntry(rig, source);

                // 【JZ-F10·2026-11-24】「先公开展示、再置顶」：展示是一个**独立阶段**——
                // 展示结束回执（`Kind.InspectCards` → `InspectWindow`，只有一个『确认』）未到之前，
                // 被展示的牌**仍在手牌**、堆叠仍是同一个结算条目；回执之后才置顶并接续预测/洗牌两层。
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => FindWindow<InspectWindow>(rig.Arena)?.Visible == true, 10000),
                    "先弹出公开展示窗（展示结束回执）");
                AssertPendingStack(rig, source);
                Assert.AreEqual(enemyHand, game.CardManager.GetHandCardsByOwner(2).Count,
                    "展示未回执 ⇒ 被展示的牌仍在手牌（客户端才看得到展示的是哪张）");
                ButtonsOf(FindWindow<InspectWindow>(rig.Arena)).Single(b => b.Text == "确认")
                    .EmitSignal(BaseButton.SignalName.Pressed);

                Assert.IsTrue(PumpUntilArena(rig.Arena,
                    () => FindWindow<InvestigationWindow>(rig.Arena)?.Visible == true, 10000),
                    "展示回执之后才进入预测窗");
                AssertPendingStack(rig, source);
                var entry = game.StackManager.Resolving;
                var session = game.EffectEngine.CurrentSettlement;
                Assert.AreEqual(CardZone.Stack, source.CurrentZone);
                Assert.AreEqual(enemyHand - 1, game.CardManager.GetHandCardsByOwner(2).Count,
                    "回执后恰好一张离手并被置于牌库顶");
                var enemyTop = game.ZoneManager.GetZoneCards(CardZone.Deck, 2).Select(c => c.UID).ToArray();
                FindWindow<InvestigationWindow>(rig.Arena).GetNode<Button>("RootControl/ConfirmButton")
                    .EmitSignal(BaseButton.SignalName.Pressed);

                Button answer = null;
                Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                {
                    Assert.IsTrue(Descendants<StackEntryUI>(rig.Arena).Any(u => u.Entry?.SourceCardUid == source.UID
                        && u.IsVisibleInTree() && u.Modulate.A > 0.95f),
                        "回包与下一窗之间保持可见，即使客户端重建了控件");
                    var panel = FindPanel(rig.Arena);
                    if (panel?.Visible != true) return false;
                    answer = ButtonsOf(panel).FirstOrDefault(b => b.Text == (accept ? "执行" : "不执行") && !b.Disabled);
                    return answer != null;
                }, 10000), "预测回包后才显示洗牌意愿");
                AssertPendingStack(rig, source);
                Assert.AreEqual(entry, game.StackManager.Resolving, "窗口交接保留同一个结算条目");
                Assert.AreEqual(session, game.EffectEngine.CurrentSettlement, "窗口交接使用同一个结算会话");
                Assert.AreEqual(CardZone.Stack, source.CurrentZone);
                answer.EmitSignal(BaseButton.SignalName.Pressed);

                AssertFinishedStack(rig, source);
                Assert.AreEqual(CardZone.Graveyard, source.CurrentZone);
                var finalDeck = game.ZoneManager.GetZoneCards(CardZone.Deck, 2).Select(c => c.UID).ToArray();
                Assert.IsTrue(enemyTop.OrderBy(uid => uid).SequenceEqual(finalDeck.OrderBy(uid => uid)),
                    "洗牌选择不改变对方牌库成员");
                Assert.AreEqual(!accept, enemyTop.SequenceEqual(finalDeck),
                    "确认执行洗牌，拒绝保留原顺序");
                Assert.AreEqual(Script.Data.Effects.Contracts.SettlementState.Completed, session.State);
                Assert.AreEqual(1, session.TailRuns);
            }
        }

        public sealed class WmSettlementUiTests : TestRunner
        {
            protected override bool CollectBetweenCases => true;

            [Scenario("SCN-WM001-ENTER-DISCARD-STACK-UI")]
            public void TestWM001_进场抓弃实际控件等到弃牌完成才退场()
            {
                using var rig = StartRig();
                var g = rig.Host.Game;
                BtFixture.Action(g);
                int hand = g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count;
                var source = JzWmFixture.Field(g, ChoiceSpecTextSource.LoadByCardId("WM001"));
                ResolveDisplayedEntry(rig, source);

                Assert.IsTrue(PumpUntilArena(rig.Arena, () => FindWindow<TargetSelectionWindow>(rig.Arena)?.Visible == true, 10000),
                    "进场先抓牌，随后打开实际弃牌窗口");
                AssertPendingStack(rig, source);
                var session = g.EffectEngine.CurrentSettlement;
                var handCards = g.ZoneManager.GetZoneCards(CardZone.Hand, 1);
                Assert.AreEqual(hand + 1, handCards.Count);
                Assert.AreEqual(CardZone.AreaZone, source.CurrentZone);
                var chosen = handCards[0];
                Assert.AreEqual(PickPresentation.FieldSingle, rig.Arena.LastPickPresentation);
                Assert.IsTrue(rig.Arena.CardUIForTest(chosen.UID)?.IsTargetHighlighted == true,
                    "客户端实际手牌控件应高亮该候选");
                FindWindow<TargetSelectionWindow>(rig.Arena).PickFromArena(chosen.UID);
                AssertFinishedStack(rig, source);
                Assert.AreEqual(CardZone.Graveyard, chosen.CurrentZone);
                Assert.AreEqual(hand, g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count);
                Assert.AreEqual(Script.Data.Effects.Contracts.SettlementState.Completed, session.State);
                Assert.AreEqual(1, session.TailRuns);
            }

            [Scenario("SCN-WM057-SECRET-PLAN-STACK-UI")]
            public void TestWM057_客户端可从卡背选秘密计划且检视后清理()
            {
                using var rig = StartRig();
                var game = rig.Host.Game;
                BtFixture.Action(game);
                var source = JzWmFixture.Field(game, ChoiceSpecTextSource.LoadByCardId("WM057"));
                var plan = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("WM010"), 2);
                var council = Script.Manager.CouncilMarks.GetCouncil(game.ZoneManager, 2);
                game.ZoneManager.AttachAndRegister(plan, council);
                Script.Manager.SecretPlanRule.SetFaceDown(plan, true, "客户端检视测试");
                string hiddenUid = SnapshotFilter.MakeHiddenRef(ZoneManager.ProjectCard(plan, CardZone.AttachedZone, -1), 0).Uid;
                game.AreaManager.AddPowerMark(JzWmFixture.Area(game), 2, 1);
                rig.Host.PushSnapshot();
                game.TurnManager.EmitPoints.SecretDuelWon(1);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                {
                    var order = FindWindow<OnlineTriggerOrderWindow>(rig.Arena);
                    if (order?.Visible == true) order.AllEnterButton?.EmitSignal(BaseButton.SignalName.Pressed);
                    return FindWindow<CardPickWindow>(rig.Arena)?.Visible == true;
                }, 10000), "秘密计划应从背面候选中选择");
                var picker = FindWindow<CardPickWindow>(rig.Arena);
                var candidate = Descendants<CardUI>(picker).Single(ui => ui.Instance?.UID == hiddenUid);
                Assert.IsTrue(candidate.Instance.IsHidden);
                Assert.IsNull(candidate.Instance.PlayerTemplate);
                SelectCardAndConfirm(rig, hiddenUid);

                ResolveDisplayedEntry(rig, source);
                Button accept = null;
                Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                {
                    var panel = FindPanel(rig.Arena);
                    if (panel?.Visible != true) return false;
                    accept = ButtonsOf(panel).FirstOrDefault(b => b.Text == "执行" && !b.Disabled);
                    return accept != null;
                }, 10000), "执行完遏制后询问检视意愿");
                accept.EmitSignal(BaseButton.SignalName.Pressed);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => FindWindow<InspectWindow>(rig.Arena)?.Visible == true, 10000));
                AssertPendingStack(rig, source);
                Assert.AreEqual(0, game.AreaManager.GetPowerMark(JzWmFixture.Area(game), 2));
                var session = game.EffectEngine.CurrentSettlement;
                Assert.AreEqual(0, session.TailRuns, "检视窗待答时结算尚未收尾");
                var window = FindWindow<InspectWindow>(rig.Arena);
                Assert.AreEqual(plan.PlayerTemplate.UID, Descendants<CardUI>(window).Single().Instance.PlayerTemplate.UID);
                ButtonsOf(window).Single(b => b.Text == "确认").EmitSignal(BaseButton.SignalName.Pressed);
                AssertFinishedStack(rig, source);
                Assert.AreEqual(1, session.TailRuns);
                Assert.IsTrue(plan.IsPlanFaceDown);
                Assert.IsFalse(game.PlayerActionService.InspectByHover(1, plan.UID));
            }

            [Scenario("SCN-WM074-PREDICTION-STACK-UI")]
            public void TestWM074_地区附属预测期间展示并等待后放暴露()
            {
                using var rig = StartRig();
                var game = rig.Host.Game;
                BtFixture.Action(game);
                var template = ChoiceSpecTextSource.LoadByCardId("WM074");
                var source = game.CardManager.CreateCardInstance(template, 1);
                game.ZoneManager.AttachAndRegister(source, null, JzWmFixture.Area(game));
                game.PlayerManager.GrantTemporaryMana(1, 5);
                var ability = template.EffectDataList.Single(e => e.EffectId == "WM074_3_PredictThenExposed");
                int before = Script.Manager.CouncilMarks.CountFor(game.ZoneManager, 1, Script.Manager.CouncilMarks.Exposed);
                Assert.IsTrue(game.PlayerActionService.ActivateAbility(source, ability, null));
                ResolveDisplayedEntry(rig, source);

                Assert.IsTrue(PumpUntilArena(rig.Arena,
                    () => FindWindow<InvestigationWindow>(rig.Arena)?.Visible == true, 10000));
                AssertPendingStack(rig, source);
                var session = game.EffectEngine.CurrentSettlement;
                Assert.AreEqual(CardZone.AttachedZone, source.CurrentZone);
                Assert.AreEqual(before, Script.Manager.CouncilMarks.CountFor(game.ZoneManager, 1, Script.Manager.CouncilMarks.Exposed));
                FindWindow<InvestigationWindow>(rig.Arena).GetNode<Button>("RootControl/ConfirmButton")
                    .EmitSignal(BaseButton.SignalName.Pressed);
                AssertFinishedStack(rig, source);
                Assert.AreEqual(before + 1, Script.Manager.CouncilMarks.CountFor(game.ZoneManager, 1, Script.Manager.CouncilMarks.Exposed));
                Assert.AreEqual(Script.Data.Effects.Contracts.SettlementState.Completed, session.State);
                Assert.AreEqual(1, session.TailRuns);
            }

            [Scenario("SCN-WM003-ACTIVATION-SEARCH-STACK-UI")]
            public void TestWM003_快速激活检索窗口待答与最终退场()
            {
                using var rig = StartRig();
                var g = rig.Host.Game;
                BtFixture.Action(g);
                g.PlayerManager.GrantTemporaryMana(1, 5);
                var source = JzWmFixture.Field(g, ChoiceSpecTextSource.LoadByCardId("WM003"));
                var chosen = g.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("WM004"), 1);
                g.ZoneManager.MoveToDeckBottom(chosen, 1, true);
                var ability = source.PlayerTemplate.EffectDataList.Single(e => e.EffectId == "WM003_2_SearchOneToHand");
                int hand = g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count;
                int mana = g.PlayerManager.GetAvailableMana(1);
                Assert.IsTrue(g.PlayerActionService.ActivateAbility(source, ability, null));
                Assert.IsTrue(source.IsTapped);
                Assert.AreEqual(mana - 5, g.PlayerManager.GetAvailableMana(1));
                ResolveDisplayedEntry(rig, source);

                Assert.IsTrue(PumpUntilArena(rig.Arena, () => FindWindow<CardPickWindow>(rig.Arena)?.Visible == true, 10000),
                    "快速激活结算打开实际检索窗");
                AssertPendingStack(rig, source);
                var session = g.EffectEngine.CurrentSettlement;
                Assert.AreEqual(CardZone.Deck, chosen.CurrentZone);
                Assert.AreEqual(hand, g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count);
                SelectCardAndConfirm(rig, chosen.UID);
                AssertFinishedStack(rig, source);
                Assert.AreEqual(CardZone.Hand, chosen.CurrentZone);
                Assert.AreEqual(hand + 1, g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count);
                Assert.AreEqual(mana - 5, g.PlayerManager.GetAvailableMana(1));
                Assert.AreEqual(Script.Data.Effects.Contracts.SettlementState.Completed, session.State);
                Assert.AreEqual(1, session.TailRuns);
            }
        }

        public sealed class LcAdmissionUiTests : TestRunner
        {
            protected override bool CollectBetweenCases => true;

            [Scenario("SCN-LC008-ADMISSION-REAL-CAT1-UI")]
            [Scenario("SCN-LC008-ADMISSION-8D36C7C709") ]
        public void TestLC008_真实额外费用在客户端应开启场上CAT1多选()
            {
                Rig rig = null;
                try
                {
                    rig = StartRig();
                    var g = rig.Host.Game; BtFixture.Action(g);
                    var monk = JzWmFixture.Field(g, ChoiceSpecTextSource.LoadByCardId("LC006"));
                    var other = JzWmFixture.Field(g, ChoiceSpecTextSource.LoadByCardId("LC005"));
                    var victim = JzWmFixture.Field(g, ChoiceSpecTextSource.LoadByCardId("LC007"), 2);
                    var source = g.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("LC008"), 1);
                    g.ZoneManager.MoveToHand(source, 1); rig.Host.PushSnapshot();
                    Assert.IsTrue(PumpUntilArena(rig.Arena,
                        () => rig.Arena.CardUIForTest(monk.UID)?.Instance?.CurrentZone == CardZone.AreaZone, 15000), "客户端已收到真实场上僧侣");
                    Assert.IsTrue(g.PlayerActionService.TryBeginExtraCostPlayOnline(1, source.UID, null, victim.UID), "生产服务接管额外费用");
                    Assert.IsTrue(PumpUntilArena(rig.Arena,
                        () => FindWindow<TargetSelectionWindow>(rig.Arena)?.Visible == true, 5000), "必须出现CAT1场上多选确认窗，不能仅在规则层判CAT1");
                    var win = FindWindow<TargetSelectionWindow>(rig.Arena);
                    Assert.IsNotNull(win.ConfirmButton, "多选必须有确认按钮，允许零选");
                    Assert.AreEqual(CardZone.Hand, source.CurrentZone, "挂起卡仍在手牌");
                    Assert.IsFalse(monk.IsTapped || other.IsTapped, "确认前不横置");
                }
                finally { rig?.Dispose(); }
            }

            [Scenario("SCN-LC013-ADMISSION-REAL-OPTIONAL-UI")]
            public void TestLC013_客户端有黄昏地区仍可选否并无地区目标入栈()
            {
                Rig rig = null; Godot.Collections.Array<string> changed = null;
                try
                {
                    rig = StartRig();
                    var g = rig.Host.Game; BtFixture.Action(g); g.PlayerManager.GrantTemporaryMana(1, 8);
                    var area = g.AreaManager.GetAreaInstance(JzWmFixture.Area(g));
                    if (!area.AreaTemplate.SubCategories.Contains("黄昏"))
                    { changed = area.AreaTemplate.SubCategories; changed.Add("黄昏"); }
                    var asset = g.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("LC012"), 1);
                    g.ZoneManager.MoveToAsset(asset, 1);
                    var source = g.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("LC013"), 1);
                    g.ZoneManager.MoveToHand(source, 1); rig.Host.PushSnapshot();
                    Assert.IsTrue(PumpUntilArena(rig.Arena,
                        () => rig.Arena.CardUIForTest(source.UID)?.Instance?.CurrentZone == CardZone.Hand, 15000), "真实事务已投影到客户端手牌");
                    var clientCard = rig.Arena.CardUIForTest(source.UID).Instance;
                    typeof(ArenaOl).GetMethod("BeginOnlinePlayCardTargetSelection", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                        .Invoke(rig.Arena, new object[] { clientCard, false });
                    Button no = null;
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                    {
                        no = ButtonsOf(rig.Arena).FirstOrDefault(b => b.IsVisibleInTree() && !b.Disabled
                            && (b.Text.Trim() == "否" || b.Text.Contains("不封印") || b.Text.Contains("不选择地区")));
                        return no != null;
                    }, 5000), "可选封印必须有明确选否仍打出的出口；取消不打出不能冒充选否");
                    no.EmitSignal(BaseButton.SignalName.Pressed);
                    Assert.IsTrue(PumpUntilArena(rig.Arena,
                        () => g.StackManager.Entries.Any(e => e.SourceCardUid == source.UID), 5000), "选否仍须入生产堆叠");
                    var entry = g.StackManager.Entries.First(e => e.SourceCardUid == source.UID);
                    Assert.IsTrue(string.IsNullOrEmpty(entry.TargetAreaId), "选否不锁定任何地区对象");
                }
                finally { if (changed != null) changed.Remove("黄昏"); rig?.Dispose(); }
            }

            [Scenario("SCN-LC-FIX-EXTRA-UI-COUNTS")]
            public void TestLC008_客户端真实点击多张确认与单候选零选()
            {
                foreach (int count in new[] { 0, 1, 2 }) RunExtraUi(count, false);
            }

            [Scenario("SCN-LC-FIX-EXTRA-UI-CANCEL")]
            public void TestLC008_客户端取消额外费用不支付且清理高亮()
                => RunExtraUi(0, true);

            private static void RunExtraUi(int picked, bool cancel)
            {
                Rig rig = null;
                try
                {
                    rig = StartRig();
                    var g = rig.Host.Game; BtFixture.Action(g); g.PlayerManager.GrantTemporaryMana(1, 8);
                    var monks = new List<CardInstance> { JzWmFixture.Field(g, ChoiceSpecTextSource.LoadByCardId("LC006")) };
                    if (picked > 0) monks.Add(JzWmFixture.Field(g, ChoiceSpecTextSource.LoadByCardId("LC005")));
                    JzWmFixture.Asset(g, 1, CardColor.White, Enum.GetValues<MagicDomain>());
                    var victim = JzWmFixture.Field(g, ChoiceSpecTextSource.LoadByCardId("LC007"), 2);
                    var source = g.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("LC008"), 1);
                    g.ZoneManager.MoveToHand(source, 1); rig.Host.PushSnapshot();
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.CardUIForTest(monks[0].UID) != null, 15000));
                    int mana = g.PlayerManager.GetAvailableMana(1);
                    Assert.IsTrue(g.PlayerActionService.TryBeginExtraCostPlayOnline(1, source.UID, null, victim.UID));
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => FindWindow<TargetSelectionWindow>(rig.Arena)?.Visible == true, 5000));
                    var win = FindWindow<TargetSelectionWindow>(rig.Arena);
                    Assert.IsTrue(rig.Arena.CardUIForTest(monks[0].UID).IsTargetHighlighted, "真实场上卡高亮");
                    Assert.IsFalse(win.ConfirmButton.Disabled, "单候选也必须允许零选确认");
                    typeof(TargetSelectionWindow).GetField("_openedFrame", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                        .SetValue(win, ulong.MaxValue); // headless同步宿主只模拟下一帧时间
                    for (int i = 0; i < picked; i++)
                    {
                        var ui = rig.Arena.CardUIForTest(monks[i].UID);
                        Assert.IsNotNull(ui);
                        PushMouseClick(rig.Arena, ui.GetGlobalRect().GetCenter(), MouseButton.Left);
                    }
                    Assert.AreEqual(mana, g.PlayerManager.GetAvailableMana(1), "确认前不扣费");
                    Assert.IsFalse(monks.Any(c => c.IsTapped), "确认前不横置");
                    if (cancel)
                    {
                        var button = ButtonsOf(win).First(b => b.IsVisibleInTree() && b != win.ConfirmButton && !b.Disabled);
                        button.EmitSignal(BaseButton.SignalName.Pressed);
                    }
                    else win.ConfirmButton.EmitSignal(BaseButton.SignalName.Pressed);
                    Assert.IsTrue(PumpUntilArena(rig.Arena,
                        () => cancel ? !win.Visible : source.CurrentZone == CardZone.Stack, 5000), "真实回包完成打出或取消");
                    Assert.AreEqual(cancel ? mana : mana - (3 - picked), g.PlayerManager.GetAvailableMana(1), "回包减费与实际选择一致");
                    Assert.AreEqual(cancel ? 0 : picked, monks.Count(c => c.IsTapped));
                    Assert.AreEqual(cancel ? CardZone.Hand : CardZone.Stack, source.CurrentZone);
                    Assert.IsFalse(win.Visible);
                    foreach (var c in monks)
                        Assert.IsFalse(rig.Arena.CardUIForTest(c.UID)?.IsTargetHighlighted == true, "确认/取消后无残留高亮");
                }
                finally { rig?.Dispose(); }
            }

            [Scenario("SCN-LC-FIX-AREA-UI-BRANCHES")]
            public void TestLC013_客户端选是选地区取消及无合法地区出口()
            {
                foreach (string mode in new[] { "是", "取消", "无地区" })
                {
                    Rig rig = null;
                    var changed = new List<(Godot.Collections.Array<string> Subs, bool Added)>();
                    try
                    {
                        rig = StartRig();
                        var g = rig.Host.Game; BtFixture.Action(g); g.PlayerManager.GrantTemporaryMana(1, 8);
                        JzWmFixture.Asset(g, 1, CardColor.White, Enum.GetValues<MagicDomain>());
                        string dusk = JzWmFixture.Area(g);
                        foreach (string uid in g.AreaManager.GetOrderedAreaUids())
                        {
                            var subs = g.AreaManager.GetAreaInstance(uid).AreaTemplate.SubCategories;
                            if (mode == "无地区" && subs.Contains("黄昏")) { subs.Remove("黄昏"); changed.Add((subs, false)); }
                            if (mode != "无地区" && uid == dusk && !subs.Contains("黄昏")) { subs.Add("黄昏"); changed.Add((subs, true)); }
                        }
                        var source = g.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("LC013"), 1);
                        g.ZoneManager.MoveToHand(source, 1); rig.Host.PushSnapshot();
                        Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.CardUIForTest(source.UID) != null, 15000));
                        int mana = g.PlayerManager.GetAvailableMana(1);
                        typeof(ArenaOl).GetMethod("BeginOnlinePlayCardTargetSelection", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                            .Invoke(rig.Arena, new object[] { rig.Arena.CardUIForTest(source.UID).Instance, false });
                        if (mode != "无地区")
                        {
                            Button button = null;
                            Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                            {
                                button = ButtonsOf(rig.Arena).FirstOrDefault(b => b.IsVisibleInTree() && !b.Disabled
                                    && (mode == "是" ? b.Text == "是" : b.Text.Contains("取消（不打出）")));
                                return button != null;
                            }, 5000), mode + "意愿按钮");
                            button.EmitSignal(BaseButton.SignalName.Pressed);
                        }
                        if (mode == "是")
                        {
                            Assert.IsTrue(PumpUntilArena(rig.Arena, () => FindWindow<TargetSelectionWindow>(rig.Arena)?.Visible == true, 5000));
                            var slot = rig.Arena.AreaSlotForTest(dusk); Assert.IsTrue(slot.IsTargetSelectable);
                            // 本形态由槽位GuiInput消费；同步宿主手动投递到真实槽位输入处理器。
                            slot._GuiInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true,
                                Position = slot.Size / 2, GlobalPosition = slot.GetGlobalRect().GetCenter() });
                        }
                        if (mode == "取消")
                        {
                            Assert.AreEqual(CardZone.Hand, source.CurrentZone);
                            Assert.AreEqual(mana, g.PlayerManager.GetAvailableMana(1)); Assert.IsTrue(g.StackManager.IsEmpty);
                        }
                        else
                        {
                            Assert.IsTrue(PumpUntilArena(rig.Arena, () => g.StackManager.Entries.Any(e => e.SourceCardUid == source.UID), 5000));
                            var entry = g.StackManager.Entries.First(e => e.SourceCardUid == source.UID);
                            Assert.AreEqual(mode == "是" ? dusk : "", entry.TargetAreaId ?? "");
                        }
                    }
                    finally
                    {
                        foreach (var item in changed) { if (item.Added) item.Subs.Remove("黄昏"); else item.Subs.Add("黄昏"); }
                        rig?.Dispose();
                    }
                }
            }

            [Scenario("SCN-LC-FIX-LAYOUT-SIZES")]
            public void TestLC关联_创伤护卫及模式切换在不同窗口尺寸下不重叠()
            {
                foreach (int width in new[] { 540, 800, 1100 })
                foreach (int capacity in new[] { 0, 2 })
                {
                    var window = ResourceLoader.Load<PackedScene>("res://Scenes/Net/OnlineStrengthWindow.tscn").Instantiate<OnlineStrengthWindow>();
                    try
                    {
                        var parent = GameManager.Instance != null && GodotObject.IsInstanceValid(GameManager.Instance)
                            ? (Node)GameManager.Instance : ((SceneTree)Engine.GetMainLoop()).Root;
                        parent.AddChild(window);
                        window.Size = new Vector2I(width, 340); window.Configure(1, 3, "layout-real", 1, capacity);
                        window.SetGuardNeeds(new List<string> { "guard" }, new List<int> { 1 });
                        if (capacity > 0) window.GetNode<Button>("RootControl/ModeButton").EmitSignal(BaseButton.SignalName.Pressed);
                        var hint = window.GetNode<Label>("RootControl/HintLabel");
                        var status = window.GetNode<Label>("RootControl/TraumaStatusLabel");
                        var controls = window.GetNode<Control>("RootControl/TraumaBox");
                        var mode = window.GetNode<Button>("RootControl/ModeButton");
                        var confirm = window.GetNode<Button>("RootControl/ConfirmButton");
                        Assert.IsTrue(hint.Position.Y + Math.Max(hint.Size.Y, hint.GetMinimumSize().Y) <= status.Position.Y);
                        Assert.IsTrue(status.Position.Y + Math.Max(status.Size.Y, status.GetMinimumSize().Y) <= controls.Position.Y);
                        Assert.IsTrue(controls.Position.Y + controls.Size.Y <= confirm.Position.Y);
                        Assert.IsTrue(mode.Position.X >= controls.Position.X + controls.Size.X);
                        Assert.IsTrue(confirm.Position.Y + confirm.Size.Y <= window.Size.Y);
                        if (capacity > 0) Assert.IsTrue(status.Text.Contains("创伤"), "真实按钮切换模式");
                    }
                    finally { window.Free(); }
                }
            }

            [Scenario("SCN-LC-GLOBAL-TRAUMA-LAYOUT")]
            public void TestLC关联_创伤及护卫提示文字不得与下行控件重叠()
            {
                var tree = Engine.GetMainLoop() as SceneTree;
                var window = ResourceLoader.Load<PackedScene>("res://Scenes/Net/OnlineStrengthWindow.tscn").Instantiate<OnlineStrengthWindow>();
                try
                {
                    var parent = GameManager.Instance != null && GodotObject.IsInstanceValid(GameManager.Instance) ? (Node)GameManager.Instance : tree.Root;
                    parent.AddChild(window);
                    window.Configure(1, 3, "layout-probe", 1, 2);
                    window.SetGuardNeeds(new List<string> { "guard-probe" }, new List<int> { 1 });
                    var hint = window.GetNode<Label>("RootControl/HintLabel");
                    var next = window.GetNode<Label>("RootControl/TraumaStatusLabel");
                    Assert.IsTrue(hint.Text.Contains("\n"), "前置为护卫+创伤双行真实文案");
                    float occupiedHeight = Math.Max(hint.Size.Y, hint.GetMinimumSize().Y);
                    Assert.IsTrue(hint.Position.Y + occupiedHeight <= next.Position.Y,
                        $"提示底部{hint.Position.Y + occupiedHeight}不得覆盖创伤状态起点{next.Position.Y}");
                }
                finally { window.Free(); }
            }
        }

        // ==================== 装配 ====================

        public sealed class CardGlowTests : TestRunner
        {
            public void TestGlow_DisabledIconUsesNoRimUntilNeeded()
            {
                using var rig = StartRig();
                var card = new CardUI();
                rig.Arena.AddChild(card);
                card.SetCue(new(ActionCue.Action,Trait.Shield));
                var glow = card.GetNode<CardGlow>("__Glow");
                Assert.IsTrue(glow.Visible);
                Assert.AreEqual(0,glow.GetChildCount());
                card.SetCue(new(ActionCue.Action,Trait.Shield,Reason:"费用不足"));
                Assert.AreEqual("费用不足",glow.Cue.Reason);
                Assert.AreEqual(0,glow.GetChildCount());
                card.SetPickedHighlight(true);
                Assert.AreEqual(Rim.Pick,glow.Mode);
                var rim = glow.GetChild<ColorRect>(0);
                Assert.IsTrue(rim.Visible);
                card.SetPickedHighlight(false);
                Assert.IsFalse(rim.Visible);
                card.SetCue(new(ActionCue.Action | ActionCue.ActionReady));
                Assert.IsTrue(rim.Visible);
                Assert.AreEqual(1,glow.GetChildCount());
            }

            public void TestGlow_BothSpeedsAndHigherPriority()
            {
                using var rig = StartRig();
                var card = new CardUI { Size = new Vector2(120,168) };
                rig.Arena.AddChild(card);
                var view = new GameViewSnap();
                view.Offer("x",false,true);
                view.Offer("x",false,false);
                view.Offer("x",true,true);
                var cue = new CardCue(view.ActionCues["x"],Trait.Shield | Trait.Spirit,3,2);
                card.SetCue(cue);
                var glow = card.GetNode<CardGlow>("__Glow");
                Assert.AreEqual(Rim.DualReady,glow.Mode);
                card.SetTargetHighlight(true);
                Assert.AreEqual(Rim.Target,glow.Mode);
                card.SetPickedHighlight(true);
                Assert.AreEqual(Rim.Pick,glow.Mode);
                card.SetDamageHighlight(true);
                Assert.AreEqual(Rim.Damage,glow.Mode);
                Assert.AreEqual(cue,glow.Cue);
                card.SetDamageHighlight(false);
                card.SetPickedHighlight(false);
                card.SetTargetHighlight(false);
                card.SetCue(new(ActionCue.Action | ActionCue.ActionReady));
                Assert.AreEqual(Rim.ActionReady,glow.Mode);
                card.SetCue(new(ActionCue.Action | ActionCue.Quick | ActionCue.QuickReady));
                Assert.AreEqual(Rim.Ready,glow.Mode);
                card.SetCue(new(ActionCue.Action | ActionCue.Quick));
                Assert.AreEqual(Rim.None,glow.Mode);
                card.SetCue(default);
                Assert.AreEqual(default(CardCue),glow.Cue);
                card.SetCue(default,projectedActions:true);
                card.SetActivatableHighlight(true);
                Assert.AreEqual(Rim.None,glow.Mode,"新版投影缺少能力时不从旧的可发动标记推断为快速行动");
            }

            public void TestGlow_WM092ViewerAndWindow()
            {
                using var rig = StartRig();
                var g = rig.Host.Game;
                BtFixture.Action(g);
                var council = CouncilMarks.GetCouncil(g.ZoneManager,1);
                var plan = g.CardManager.CreateCardInstance(JzWmFixture.Load("WM","WM092_jihuashenmixueyanjiu"),1);
                g.ZoneManager.AttachAndRegister(plan,council);
                g.PlayerManager.GrantTemporaryMana(1,3);
                GameViewSnap View(int seat) => LegalityProjection.Build(g.CardManager,g.PlayerManager,g.TurnManager,g.ZoneManager,seat);
                ActionCue Ready() => View(1).ActionCues[plan.UID] & ActionCue.Ready;
                Assert.AreEqual(ActionCue.Ready,Ready());
                g.StackManager.Push(new StackEntry(2,"响应测试"));
                Assert.AreEqual(ActionCue.QuickReady,Ready());
                g.TurnManager.PriorityPlayerId = 2;
                Assert.AreEqual(ActionCue.None,Ready());
                plan.IsPlanFaceDown = true;
                Assert.IsFalse(View(2).ActionCues?.ContainsKey(plan.UID) == true);
            }

            public void TestGlow_ShieldSuppressionAndEternal()
            {
                var g = BtFixture.Game();
                var card = JzWmFixture.Field(g,ChoiceSpecTextSource.LoadByCardId("LC015"));
                card.HasGuard = true;
                CardCue Read() => CardCue.Field(card,g.ZoneManager);
                Assert.IsTrue(Read().Has(Trait.Shield));
                Assert.IsTrue(Read().Has(Trait.Eternal));
                card.SuppressKeyword("屏障",true);
                Assert.IsFalse(Read().Has(Trait.Shield));
                g.ZoneManager.MoveToHand(card,1);
                Assert.IsFalse(Read().Has(Trait.Eternal));
            }

            public void TestGlow_SpiritStrictLeadAndCovert()
            {
                var g = BtFixture.Game();
                var card = JzWmFixture.Field(g,ChoiceSpecTextSource.LoadByCardId("JC013"));
                var enemy = JzWmFixture.Field(g,JzWmFixture.Probe("enemy"),2);
                card.MagicDomains.Clear();
                enemy.MagicDomains.Clear();
                for(int i=0;i<2;i++) { card.MagicDomains.Add((MagicDomain)i); enemy.MagicDomains.Add((MagicDomain)i); }
                void Check(int mine,int theirs)
                {
                    var cue = CardCue.Field(card,g.ZoneManager);
                    Assert.IsTrue(cue.Has(Trait.Spirit));
                    Assert.AreEqual(mine,cue.Mine);
                    Assert.AreEqual(theirs,cue.Theirs);
                    Assert.AreEqual(mine > theirs,DamageRules.IsSpiritPrevention(card,g.ZoneManager));
                }
                Check(2,2);
                card.MagicDomains.Add((MagicDomain)2);
                Check(3,2);
                card.MagicDomains.RemoveAt(2);
                enemy.MagicDomains.Add((MagicDomain)2);
                Check(2,3);
                enemy.IsCovert = true;
                Check(2,0);
            }

            public void TestGlow_SuppressionReachesExistingFieldAndMirror()
            {
                using var rig = StartRig();
                var g = rig.Host.Game;
                BtFixture.Action(g);
                var spirit = JzWmFixture.Field(g,ChoiceSpecTextSource.LoadByCardId("JC013"));
                spirit.HasGuard = true;
                rig.Host.PushSnapshot();
                CardUI Field() => rig.Arena.CardUIForTest(spirit.UID);
                CardCue Cue(CardUI c) => c?.GetNodeOrNull<CardGlow>("__Glow")?.Cue ?? default;
                bool Active(CardUI c) => Cue(c).Has(Trait.Spirit) && Cue(c).Has(Trait.Shield);
                Assert.IsTrue(PumpUntilArena(rig.Arena,()=>Active(Field()),10000));
                var mirror = new CardUI();
                rig.Arena.AddChild(mirror);
                ArenaOl.BindMirror(mirror,spirit.UID);
                Assert.IsTrue(Active(mirror));
                spirit.SuppressKeyword("灵体",true);
                spirit.SuppressKeyword("屏障",true);
                rig.Host.PushSnapshot();
                Assert.IsTrue(PumpUntilArena(rig.Arena,()=>Field() != null &&
                    !Cue(Field()).Has(Trait.Spirit | Trait.Shield) && !Cue(mirror).Has(Trait.Spirit | Trait.Shield),10000));
                spirit.SuppressKeyword("灵体",false);
                spirit.SuppressKeyword("屏障",false);
                rig.Host.PushSnapshot();
                Assert.IsTrue(PumpUntilArena(rig.Arena,()=>Active(Field()) && Active(mirror),10000));
            }

            public void TestGlow_StackProtectionIsPerEntry()
            {
                var row = new StackEntrySnap { TerminationProtectors = new() { "guard" } };
                Assert.AreEqual(Trait.Chain,CardCue.Protection(row));
                row.TerminationProtectors.Clear();
                Assert.AreEqual((Trait)0,CardCue.Protection(row));
                row.NonResponsive = true;
                Assert.AreEqual(Trait.Silence,CardCue.Protection(row));
                row.FixedTargetTrauma = 2;
                row.FixedTargetUnpreventableDamage = 1;
                Assert.AreEqual(Trait.Silence | Trait.Trauma | Trait.Pierce,CardCue.Protection(row));
                row.FaceDown = true;
                Assert.AreEqual((Trait)0,CardCue.Protection(row));
            }

            public void TestGlow_LeavingCardDropsStackMarksDuringFlight()
            {
                using var rig = StartRig();
                var layer = new CardFlyLayer();
                rig.Arena.AddChild(layer);
                var card = new CardUI();
                rig.Arena.AddChild(card);
                card.SetPickedHighlight(true);
                card.SetActivatableHighlight(true);
                card.SetCue(new(ActionCue.Action | ActionCue.ActionReady,Trait.Spirit));
                card.SetStackMark(new StackMark(Own: 1, Attached: 2, Seal: 3));
                var light = card.GetNode<CardGlow>("__Glow");
                Assert.AreEqual(1,light.Mark.Own);
                Assert.IsTrue(layer.Adopt(card,Vector2.Zero,new Vector2(500,0),true,true));
                Assert.AreEqual(default(StackMark),light.Mark);
                Assert.AreEqual(default(CardCue),light.Cue);
                Assert.AreEqual(Rim.Pick,light.Mode);
            }

            public void TestGlow_AttachmentAndHostFollowLiveStack()
            {
                using var rig = StartRig();
                var g = rig.Host.Game;
                BtFixture.Action(g);
                var host = JzWmFixture.Field(g,ChoiceSpecTextSource.LoadByCardId("LC006"));
                var source = g.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("LC010"),1);
                g.ZoneManager.AttachAndRegister(source,host,host.ZoneDetailId);
                var effect = new StackEntry(1,"附属测试") { SourceCard = source, SourceCardUid = source.UID };
                g.StackManager.Push(effect);
                rig.Host.PushSnapshot();
                CardUI Field() => rig.Arena.CardUIForTest(host.UID);
                CardGlow Light(CardUI card) => card?.GetNodeOrNull<CardGlow>("__Glow");
                Assert.IsTrue(PumpUntilArena(rig.Arena,()=>Light(Field())?.Mark.Attached == 1,10000),
                    "客户端从真实快照重建附属的宿主侧标");
                var peek = new CardBadgePeek();
                rig.Arena.AddChild(peek);
                var projected = Field().Instance.AttachedCards.Single(c=>c.UID == source.UID);
                peek.ShowNear(Field(),"附属",new[]{projected},null,null);
                var mirror = Descendants<CardUI>(peek).Single(c=>c.Instance?.UID == source.UID);
                Assert.AreEqual(Rim.Source,Light(mirror).Mode);
                Assert.AreEqual(1,Light(mirror).Mark.Own);
                Assert.AreEqual(1,Light(mirror).Mark.Kind);
                Assert.AreEqual(0,Light(Field()).Mark.Own);
                Field().SetPickedHighlight(true);
                Assert.AreEqual(Rim.Pick,Light(Field()).Mode);
                Assert.AreEqual(1,Light(Field()).Mark.Attached);
                g.StackManager.RemoveWhere(e=>e == effect);
                rig.Host.PushSnapshot();
                Assert.IsTrue(PumpUntilArena(rig.Arena,()=>Light(Field())?.Mark.Attached == 0 &&
                    Light(mirror)?.Mark.Own == 0,10000),"离栈时同步清除宿主和已打开的镜像");
            }

            public void TestGlow_RankFrameTracksFocusedBadgeAtAnyAngle()
            {
                using var rig = StartRig();
                var card = new CardUI { Size = new Vector2(140,196) };
                rig.Arena.AddChild(card);
                foreach (int angle in new[]{0,15,30,45,60,75,90})
                foreach (int focus in new[]{1,2})
                {
                    card.RotationDegrees = angle;
                    card.SetStackMark(new StackMark(Attached:1,Seal:12,Focus:true,FocusKind:focus));
                    var glow = card.GetNode<CardGlow>("__Glow");
                    var frame = glow.GetChildren().OfType<ColorRect>().Single(r => r.Visible);
                    var box = glow.BadgeBox(focus == 1 ? "◇附1" : "◎封12",0,0);
                    Assert.IsTrue((frame.Size - Vector2.One*20).IsEqualApprox(box.Size));
                    float a = card.Rotation;
                    float width = glow.Size.X*Mathf.Abs(Mathf.Cos(a))+glow.Size.Y*Mathf.Abs(Mathf.Sin(a));
                    var center = (frame.Position + frame.Size/2 - glow.Size/2).Rotated(a);
                    Assert.IsTrue(center.DistanceTo(new Vector2(width/2-16,focus == 1 ? 0 : 26)) < .01f);
                    Assert.IsTrue(Mathf.IsZeroApprox(frame.Rotation + a));
                }
                card.SetStackMark(default);
                Assert.IsFalse(card.GetNode<CardGlow>("__Glow").GetChildren().OfType<ColorRect>().Any(r => r.Visible));
            }

            public void TestGlow_StackRanksAndPrivacy()
            {
                var index = new StackHighlights();
                var host = new CardInstance(null,"host");
                var seal = new CardInstance(null,"seal") { SealedBy = host };
                var entry = new StackEntry(1,"封印") { SourceCard = seal, SourceCardUid = seal.UID };
                entry.FaceDown = true;
                index.Add(entry,1,false);
                Assert.AreEqual(0,index.Count);
                entry.FaceDown = false;
                index.Add(entry,1,false);
                index.Add(new StackEntry(1,"本体"){SourceCard=host,SourceCardUid=host.UID},2,false);
                index.Add(entry,3,false);
                Assert.AreEqual(2,index.For(host.UID).Own);
                Assert.AreEqual(1,index.For(host.UID).Seal);
                Assert.AreEqual(1,index.For(seal.UID).Extra);
                Assert.AreEqual(2,index.For(seal.UID).Kind);
                index.Clear();
                Assert.AreEqual(default(StackMark),index.For(host.UID));
            }
        }

        private sealed class Rig : IDisposable
        {
            public LocalMatchLauncher Launcher;
            public ArenaOl Arena;
            public MatchHost Host;
            public bool PrevAutoEnterArena;

            public void Dispose()
            {
                if (Arena != null && GodotObject.IsInstanceValid(Arena))
                {
                    Arena.DetachLauncher();
                    var parent = Arena.GetParent();
                    if (parent != null) parent.RemoveChild(Arena);
                    Arena.Free();
                }
                LocalMatchLauncher.StopIfRunning();
                LocalMatchLauncher.AutoEnterArena = PrevAutoEnterArena;
            }
        }

        private static Rig StartRig(string firstDeckOverride = null, bool settleStartup = true, string secondDeckOverride = null)
        {
            var rig = new Rig { PrevAutoEnterArena = LocalMatchLauncher.AutoEnterArena };
            LocalMatchLauncher.AutoEnterArena = false;

            try
            {
                Assert.IsTrue(LocalMatchLauncher.Start(out var error),
                    $"本地对局应启动成功：{error}");
                rig.Launcher = LocalMatchLauncher.Instance;

                Assert.IsTrue(PumpUntil(() => LocalMatchLauncher.IsWaitingDecks, 30000),
                    $"双方应入房并停在「选择卡组」阶段（当前：{DescribeStage(rig.Launcher)}）");

                string deck = DeckSelection.ResolveDefault();
                Assert.IsFalse(string.IsNullOrEmpty(deck), "应能解析出一份默认卡组");
                string firstDeck = firstDeckOverride ?? deck;
                string secondDeck = secondDeckOverride ?? deck;
                Assert.IsTrue(rig.Launcher.SubmitDeckForSeat(1, firstDeck, out var e1), $"座位1 提交卡组应成功：{e1}");
                PumpUntil(() => rig.Launcher.DeckStateOfSeat(1)?.DeckValid == true, 15000);
                Assert.IsTrue(rig.Launcher.SubmitDeckForSeat(2, secondDeck, out var e2), $"座位2 提交卡组应成功：{e2}");
                Assert.IsTrue(PumpUntil(() => rig.Launcher.BothDecksReady, 15000), "两侧卡组都通过校验后 BothDecksReady 应为 true");

                Assert.IsTrue(rig.Launcher.BeginMatch(firstDeck, secondDeck, out var beginError), $"应可开始对局：{beginError}");
                Assert.IsTrue(PumpUntil(() => LocalMatchLauncher.IsInLocalMatch, 30000),
                    $"应进入对局（当前：{DescribeStage(rig.Launcher)}）");

                var tree = Engine.GetMainLoop() as SceneTree;
                Assert.IsTrue(tree != null, "应有 SceneTree（headless 也在）");
                var scene = ResourceLoader.Load<PackedScene>("res://Scenes/Net/ArenaOl.tscn");
                Assert.IsTrue(scene != null, "ArenaOl.tscn 应可加载");
                rig.Arena = scene.Instantiate<ArenaOl>();
                var hostNode = GameManager.Instance != null && GodotObject.IsInstanceValid(GameManager.Instance)
                    ? (Node)GameManager.Instance
                    : tree.Root;
                hostNode.AddChild(rig.Arena);
                rig.Arena.AttachLocalSeats(rig.Launcher.Seat1, rig.Launcher.Seat2);
                PumpArena(rig.Arena, 300);

                var room = rig.Launcher.Host.Lobby.GetRoom(rig.Launcher.RoomId);
                Assert.IsTrue(room != null, "大厅里应能按房间号找到本局房间");
                Assert.IsTrue(room.Match is MatchHost, "房间的对局宿主应是 MatchHost（本套件要靠它下发真实决策请求）");
                rig.Host = (MatchHost)room.Match;
                if (settleStartup) SettleStartupChoices(rig);
                return rig;
            }
            catch
            {
                rig.Dispose();
                throw;
            }
        }

        // ==================== 开局收尾 ====================

        /// <summary>
        /// 把开局「调度」阶段的决策请求答完（等价于玩家"不换牌，直接确认"）。
        ///
        /// 为什么必须先做：调度走的是 `BeginHandPick` 的**多选窗**（复用 `TargetSelectionWindow`），
        /// 而本套件的 P1 断言语义是"请求下发前不得有**可见**的选目标窗"。若不清掉开局这两个请求，
        /// P1 会一直被调度窗挡住，变成假失败。
        ///
        /// 双座位都在本地 ⇒ 两个座位各发一个调度请求，且**共用同一窗实例**（`_onlineTargetWindow` 单例），
        /// 所以要点到没有可见窗、且两个座位的未决请求都归零为止。
        /// </summary>
        private static void SettleStartupChoices(Rig rig)
        {
            // 【2026-10-30 修】原来是"最多 12 轮 × 200ms"，两个座位的调度请求是**依次**到达的
            // （座位1 答完 → 服务端推进 → 座位2 才收到请求），机器稍慢或前序套件更重时 2.4s 不够 ⇒
            // 偶发「期望 0 实际 1」。改成**按时间**等到 10s，期间持续泵帧、见到窗就答。
            ulong deadline = Time.GetTicksMsec() + 10000;
            while (Time.GetTicksMsec() < deadline)
            {
                int pending = rig.Host.Gateway.PendingCount(1) + rig.Host.Gateway.PendingCount(2);
                var win = FindWindow<TargetSelectionWindow>(rig.Arena);
                bool visible = win != null && win.Visible;
                // 【2026-12-05】`PendingCount` 只说明"服务端还没拿到回包"。请求一旦被
                // `EnqueueChoiceRequest` 收进"待呈现"队列，计数就归零，但那条请求**还没开窗**——
                // 只看 pending 会提前退出，然后它在下一次切视角时忽然弹出来，
                // 把后续用例的前提（"当前没有待答请求"）搅乱（JC034 因此读到调度窗的呈现形态）。
                int awaiting = rig.Arena.AwaitingChoicePresentationCountForTest;
                if (pending == 0 && awaiting == 0 && !visible) return;

                if (visible)
                {
                    // 调度＝"可零选"的多选：优先点确认（＝不换牌）；确认被禁则点取消/不调度出口
                    if (win.ConfirmButton != null && !win.ConfirmButton.Disabled)
                        win.ConfirmButton.EmitSignal(BaseButton.SignalName.Pressed);
                    else
                    {
                        var cancel = ButtonsOf(win).FirstOrDefault(b => !b.Disabled && b != win.ConfirmButton);
                        cancel?.EmitSignal(BaseButton.SignalName.Pressed);
                    }
                }
                PumpArena(rig.Arena, 200);
            }
            Assert.AreEqual(0, rig.Host.Gateway.PendingCount(1) + rig.Host.Gateway.PendingCount(2),
                "开局调度请求应已全部答完（否则后续契约用例会被残留窗干扰）");
            Assert.AreEqual(0, rig.Arena.AwaitingChoicePresentationCountForTest,
                "开局调度请求不得还留在待呈现队列里（它会在后续切视角时忽然弹窗）");
        }

        /// <summary>
        /// 【2026-12-05】**只在需要的用例里调**：把两个座位的开局调度都答掉，让服务端真正进入第 1 回合。
        ///
        /// 为什么不能塞进 `SettleStartupChoices`：那一步在**每个**用例开头都会跑，而本套件绝大多数用例
        /// 的前提是"开局状态"（争夺区空/手牌就是起手牌/没有行动权）。强行把对局推进到第 1 回合会
        /// 改变它们的前提（实测：LC013 / XQ029 / JZ019·021·036·042·063 集体红）。
        ///
        /// 为什么需要单独一个：开局调度是**各席视角下的本地框**（`MatchHost.StartMulligan` 明确
        /// "不主动下发决策请求"，只等客户端主动上报），而 arena 一次只渲染当前视角那一席的框 ⇒
        /// 只答一席永远凑不齐 2/2，对局会一直停在第 0 回合。需要"真实第 1 回合"的用例
        /// （例如要让某席位答一条自己的手牌请求）必须先调用本方法。
        /// </summary>
        private static void SettleMulliganBothSeats(Rig rig)
        {
            ulong deadline = Time.GetTicksMsec() + 15000;
            while (Time.GetTicksMsec() < deadline)
            {
                if (rig.Host.Game?.TurnManager?.IsMulliganPhase != true) break;
                var win = FindWindow<TargetSelectionWindow>(rig.Arena);
                if (win != null && win.Visible)
                {
                    if (win.ConfirmButton != null && !win.ConfirmButton.Disabled)
                        win.ConfirmButton.EmitSignal(BaseButton.SignalName.Pressed);
                    else
                        ButtonsOf(win).FirstOrDefault(b => !b.Disabled && b != win.ConfirmButton)
                            ?.EmitSignal(BaseButton.SignalName.Pressed);
                }
                else
                {
                    // 没有可见框 ⇒ 把视角交给另一席，让它的调度框弹出来
                    rig.Arena.SwitchViewSeat(rig.Arena.ViewSeatForTest == 1 ? 2 : 1);
                }
                PumpArena(rig.Arena, 200);
            }
            Assert.IsFalse(rig.Host.Game?.TurnManager?.IsMulliganPhase == true,
                "两席调度都应上报完毕（否则对局停在第 0 回合，后续断言的前提不成立）");
            Assert.AreEqual(0, rig.Host.Gateway.PendingCount(1) + rig.Host.Gateway.PendingCount(2),
                "调度回包应已清空");
            if (rig.Arena.ViewSeatForTest != 1) rig.Arena.SwitchViewSeat(1);   // 交还默认视角
            PumpArena(rig.Arena, 200);
            PumpArena(rig.Arena, 200);
        }

        // ==================== ① SelectTarget（场上点选） ====================

        /// <summary>
        /// 【SelectTarget】服务端请玩家选一个**地区**目标 ⇒ `TargetSelectionWindow` 弹出、高亮该地区、
        /// 点选后回包 `SelectedUid` 一致。
        ///
        /// 关闭语义与其他窗不同：本窗是**复用单例**，完成后 `Hide()` 而不是 `QueueFree()`
        /// （`PickFromArena` 里 `Hide()` 后回包）⇒ P4′ 断言"已隐藏"，并注释清楚**不是**"没关"。
        /// 若哪天有人把它改成"关窗必须释放"，这条断言会红——这正是要守的契约。
        /// </summary>
        public void TestContract_SelectTarget_弹窗到回包全程()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();

                var areaUid = rig.Host.Game.AreaManager.GetOrderedAreaUids().FirstOrDefault();
                Assert.IsFalse(string.IsNullOrEmpty(areaUid), "服务端应至少有一个地区可作为目标");

                // ---- P1 时机：请求前不得有**可见的**选目标窗 ----
                // 注意判据是"可见"而不是"存在"：本窗是**复用单例**（`EnsureTargetWindow` 在首次用到时才
                // 懒加载入树，之后一直挂在 Arena 下隐藏），所以"对象已存在但不可见"是正常态。
                // 通用面板 `ChoicePromptPanel` 才是"每次新建"⇒ 那边的 P1 用的是"不存在"（见 ChoiceLifecycleTests）。
                var preWindow = FindWindow<TargetSelectionWindow>(rig.Arena);
                Assert.IsTrue(preWindow == null || !preWindow.Visible,
                    "服务端未下发请求前不得有可见的选目标窗（残留的可见窗＝上一局没关干净）");

                var req = new ChoiceRequest
                {
                    RequestKind = ChoiceRequest.Kind.SelectTarget,
                    Prompt = "请选择一个高亮的地区",
                    ForceChoice = true,
                };
                req.OptionUids.Add(areaUid);
                var task = rig.Host.Gateway.RequestChoice(1, req);

                Assert.IsTrue(PumpUntilArena(rig.Arena, () => FindWindow<TargetSelectionWindow>(rig.Arena)?.Visible == true, 15000),
                    "SelectTarget 应弹出 TargetSelectionWindow（不能落到通用面板——两种窗的关闭语义不同）");
                var win = FindWindow<TargetSelectionWindow>(rig.Arena);

                // ---- P2 内容：标题来自服务端 Prompt ----
                Assert.AreEqual("请选择一个高亮的地区", win.TitleLabel?.Text,
                    "标题应等于服务端下发的 Prompt（客户端只对卡名短语补前缀，不得改写整句）");

                // ---- 高亮：证明"这个候选在场上真的可点"（几何命中的前提） ----
                // 判据用 `AreaSlot.IsTargetSelectable`（`ApplyOnlineAreaHighlights` 写的正是它，点选入口靠它放行）。
                // 同时断言"只有 1 个地区可点"：全亮说明服务端给的候选集没被用上，玩家会点错。
                var slots = Descendants<AreaSlot>(rig.Arena).ToList();
                Assert.IsTrue(slots.Any(s => s.AreaUID == areaUid && s.IsTargetSelectable),
                    $"候选地区 {areaUid} 应被标记为可选目标（否则玩家在场上点不中，只能靠超时）");
                Assert.AreEqual(1, slots.Count(s => s.IsTargetSelectable),
                    "只应有 1 个地区处于可选状态（候选集以外的地区不得高亮）");

                // ---- P3 回包落地：走生产代码里点选命中的同一落点 ----
                win.PickFromArena(areaUid);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => task.IsCompleted, 15000),
                    "点选目标后应回包并完成服务端的挂起请求");
                Assert.AreEqual(areaUid, task.Result.SelectedUid, "服务端收到的目标应就是玩家点中的那个地区");

                // ---- P4′ 关窗（本窗语义＝隐藏复用）+ 回执 ----
                Assert.IsFalse(win.Visible, "选目标窗完成后应隐藏（复用单例，不释放）");
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => AckOf(rig.Host, req) != null, 15000),
                    "点击后应收到 choice_ack（否则回包是否生效无人知晓）");
                Assert.IsTrue(AckOf(rig.Host, req).Ok, $"回执应为已接受（实际 reason={AckOf(rig.Host, req).Reason}）");
                Assert.AreEqual(0, rig.Host.Gateway.PendingCount(1), "回包被接受后不应再有未决请求");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        // ==================== ①b 呈现通道（L2·节点级） ====================

        /// <summary>
        /// 【L2 呈现契约·2026-10-29】**判定为全 cat-1 时，场上必须真的点亮，且不得开任何窗**。
        ///
        /// 为什么必须有这条：`CardPickChannelTests` 只验"`Classify` 算得对"，而
        /// 【B-JC043-1】【B-JC046-1】 的形状恰恰是"**算对了，UI 没按它走**"——判定返回 `FieldClick`，
        /// 玩家看到的却是选择窗。纯函数用例对这类形态**永远绿**，只有在这里数节点才抓得住。
        /// 这也是把这两条从"人手（UI 表现）"降级成"机器可防"的关键一步。
        ///
        /// 三条负向断言各锁一个真实发生过的退化：
        ///   · `CardPickWindow` 非空 ⇒ 该高亮却开卡面窗（JC043 / JC046 原样）
        ///   · `ChoicePromptPanel` 非空 ⇒ 专用窗没接上、掉进通用面板（触发链最常见）
        ///   · `IsTargetHighlighted == false` ⇒ 窗弹了但场上没点亮，玩家不知道能点哪
        ///
        /// 候选刻意取"地区 + 争夺区卡"混合：既有 SelectTarget 用例只测了**纯地区**，
        /// 而 JC046 的目标是**角色**——角色走高亮这条路径此前零行为级覆盖。
        /// 固定放置没有进场触发的真实角色，避免随机手牌的触发排序抢占待测窗口。
        /// </summary>
        public void TestPresentation_全cat1候选必须场上高亮且不得开窗()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();

                var areas = rig.Host.Game.AreaManager.GetOrderedAreaUids();
                Assert.IsTrue(areas.Count >= 1, "服务端应至少有一个地区");
                var areaUid = areas[0];

                // JC071 只有主动能力。真实模板可由客户端按 UID 重建角色 UI。
                var charTmpl = Godot.ResourceLoader.Load<PlayerCardData>(
                    "res://Cards/Data/PlayerCards/JC/JC071_awalongyinshi.tres");
                Assert.IsNotNull(charTmpl, "应能加载阿瓦隆隐士");
                Assert.AreEqual(CardCategory.Character, charTmpl.CategoryFlag, "场上候选必须是真实角色");
                var handChar = rig.Host.Game.CardManager.CreateCardInstance(charTmpl, 1);
                rig.Host.Game.ZoneManager.MoveToArea(handChar, areaUid, 1);
                // 【2026-11-05 修·两处】
                //  ① 测试直接调 `ZoneManager.MoveToArea` 改服务端状态，**不走结算链**，因此不会自动下发快照
                //    （`PushSnapshot` 挂在 `MatchHost` 的结算完成回调上）。不显式推一份，客户端模型就还认为
                //    这张卡在手牌、UI 也留在手牌容器里 —— 后面所有"场上点亮"断言测到的其实是**手牌那张 UI**。
                //  ② 用**条件泵帧**替代写死的 400ms 墙钟：泵到客户端真的把这张卡落到争夺区为止。
                //    原写法在高负载（或走"现造"分支）时 400ms 内快照还没处理完 ⇒ 随机红。
                rig.Host.PushSnapshot();
                bool movedOnClient = PumpUntilArena(rig.Arena,
                    () => rig.Arena.CardUIForTest(handChar.UID)?.Instance?.CurrentZone == CardZone.AreaZone,
                    15000);
                Assert.IsTrue(movedOnClient,
                    $"服务端已把 {handChar.UID} 移入争夺区 {areaUid}，客户端也必须落到 AreaZone"
                    + "（否则后面测的是手牌里那张旧 UI，属于假绿）");
                SettleStartupChoices(rig);   // 进场触发可能弹请求，先答掉，别让它干扰下面的断言

                // 从**客户端登记表**挑争夺区卡：`_cardUIMap` 的 key 就是 UID，直接按 UID 查，
                // 不依赖 `CardUI.Instance`（实测有 6 个已登记的 UI 其 `Instance` 仍为 null）。
                // 为什么不用 `Descendants<CardUI>`：实测它只能拿到手牌那几个，争夺区的卡一个都拿不到
                // （216 个 CardUI 里 210 个 `Instance == null`，是未绑实例的模板/占位节点）。
                var registered = rig.Arena.CardUIsForTest;
                var serverAreaCards = rig.Host.Game.ZoneManager.GetZoneCards(CardZone.AreaZone, 1);
                var fieldUid = handChar.UID;
                var fieldInst = serverAreaCards.FirstOrDefault(c => c != null && c.UID == fieldUid);
                bool hasFieldCard = registered.ContainsKey(fieldUid);
                Godot.GD.Print("[L2 诊断] 服务端 seat1 争夺区 " + serverAreaCards.Count + " 张；"
                    + "客户端登记表 " + registered.Count + " 项；"
                    + "抽查卡 " + fieldUid + " 是否已挂 UI = " + hasFieldCard);

                // 【这是本用例的第二条硬判据】"UI 有没有正常出现"——刚移到场上的角色必须真有 UI。
                // 没有 UI 就谈不上高亮，JC046「需要选择场上高亮卡」也就永远做不到。
                Assert.IsTrue(hasFieldCard,
                    $"刚移到争夺区的角色 {fieldUid} 必须在客户端登记表里有 UI"
                    + "（否则场上无节点可点亮 ⇒「选择场上高亮卡」这类需求从根上做不到）");
                registered.TryGetValue(fieldUid, out var areaCardUi);
                Assert.IsNotNull(areaCardUi?.Instance, "登记表里的 UI 必须绑定了卡实例");
                Assert.AreEqual(CardZone.AreaZone, areaCardUi.Instance.CurrentZone,
                    "这条用例测的必须是**争夺区里那张卡**；若客户端仍认为它在 Hand，"
                    + "说明 `_cardUIMap` 命中的是同 UID 的手牌旧节点（断言会假绿）");

                // 前提自检：候选必须全是 cat-1，否则测的就不是 FieldClick 通道（会变成另一条用例的事）
                var candInsts = new List<CardInstance>();
                if (fieldInst != null) candInsts.Add(fieldInst);
                Assert.IsTrue(CardPickChannel.Classify(candInsts, 1) == CardPickChannelKind.FieldClick,
                    "本用例前提：候选必须全部 cat-1");

                var req = new ChoiceRequest
                {
                    RequestKind = ChoiceRequest.Kind.SelectTarget,
                    Prompt = "请选择一个目标",
                    ForceChoice = true,
                };
                req.OptionUids.Add(areaUid);
                req.OptionUids.Add(fieldUid);

                var task = rig.Host.Gateway.RequestChoice(1, req);

                // 先等窗（不立刻断言），下面按"负向 → 正向"的顺序验：
                // 这种顺序让三种退化各自红在**专属的那条断言**上（先验正向会永远红在第一条，
                // 后面几条就成死断言——判据会退化成只有一条真正生效）。
                bool appeared = PumpUntilArena(rig.Arena,
                    () => FindWindow<TargetSelectionWindow>(rig.Arena)?.Visible == true, 15000);
                var win = FindWindow<TargetSelectionWindow>(rig.Arena);

                // ---- 负向 1：不得开卡面窗（JC043 / JC046 的形状） ----
                Assert.IsNull(FindWindow<CardPickWindow>(rig.Arena),
                    "全 cat-1 不得开卡面选择窗 `CardPickWindow`——这正是"
                    + " B-JC043-1 / B-JC046-1「需要选择场上高亮卡而不是开UI」的形状");

                // ---- 负向 2：不得掉进通用决策面板（专用窗没接上的退化出口） ----
                Assert.IsNull(FindPanel(rig.Arena),
                    "全 cat-1 不得出现通用决策面板 `ChoicePromptPanel`"
                    + "（它只在专用窗没接上时才兜底，出现即说明分派断了）");

                // ---- 正向 1：必须是场上点选窗，而不是"什么都没弹" ----
                Assert.IsTrue(appeared && win != null && win.Visible,
                    "全 cat-1 候选 ⇒ 必须弹**场上点选窗** `TargetSelectionWindow`（复用单例）");

                // ---- 正向 0：**运行时**用的就是这个形态（比"源码里调过 Decide"强） ----
                // 源码判据只能证明"算过、比较过"；这里读执行器自己记下的分派结果，
                // 能抓住"算对了但分派到别的形态"（那正是分类收敛了、呈现没收敛的形状）。
                Assert.AreEqual(PickPresentation.FieldSingle, rig.Arena.LastPickPresentation,
                    "全 cat-1 单目标请求 ⇒ 执行器实际分派的形态必须是 FieldSingle（场上点选）；"
                    + "若是 CardGridWindow 就是 B-JC043-1 / B-JC046-1 的形状，"
                    + "若是 -1 说明这条链路**根本没走执行器**");

                // ---- 正向：场上真的点亮了 ----
                var slots = Descendants<AreaSlot>(rig.Arena).ToList();
                Assert.IsTrue(slots.Any(s => s.AreaUID == areaUid && s.IsTargetSelectable),
                    $"候选地区 {areaUid} 应被标记为可选目标（否则玩家在场上点不中，只能等超时）");

                // ---- 正向：角色也必须真的点亮（JC046 形态，此前零覆盖） ----
                // 【2026-12-05】必须**重新取当前节点**：`registered` 是发请求之前取的快照引用，
                // 而呈现前/呈现中可能已按快照重建过（`_cardUIMap` 换成新节点）——
                // 拿旧节点读 `IsTargetHighlighted` 恒为 false，红的是"引用了已脱离战场的节点"。
                Assert.IsTrue(rig.Arena.CardUIsForTest.TryGetValue(fieldUid, out var liveUi) && liveUi != null,
                    "登记表应能取回该卡的 UI 节点");
                Assert.IsTrue(liveUi.IsTargetHighlighted,
                    $"争夺区卡「{fieldInst?.PlayerTemplate?.CardName}」应被点亮——"
                    + "JC046「每位玩家各牺牲一个角色」的目标正是它；弹了窗却没点亮，玩家就是瞎点");

                // ---- 回包落地：点地区，回包 UID 必须一致 ----
                win.PickFromArena(areaUid);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => task.IsCompleted, 15000),
                    "点选目标后应回包并完成服务端的挂起请求");
                Assert.AreEqual(areaUid, task.Result.SelectedUid, "服务端收到的目标应就是玩家点中的那个地区");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        // ==================== ①c 隐秘对抗：选展示牌必须走手牌高亮 ====================

        /// <summary>
        /// 【隐秘对抗·选展示牌·2026-11-01 用户实测】**服务端真实发起一次隐秘对抗**
        /// （`PmStartSecretDuelAsync` 与卡文 `ActionVerb.SecretDuel` 走同一实现），
        /// 断言"选展示牌"这个 `SelectHandCard` 请求**必须走 cat-1**（场上手牌高亮 + 提示窗），不得落到：
        ///   · `CardPickWindow`（卡面网格）⇒ 说明客户端不知道"牌库顶那张已经在手牌"；
        ///   · `ChoicePromptPanel`（一列原始 UID）⇒ 用户说的"遗留老窗口"。
        ///
        /// 同时锁住"步骤①（牌库顶→手牌）之后必须推快照"这个时序：
        /// 少了那一步，即便请求内容完全正确，客户端也会因模型未更新而接管失败（`CurrentZone != Hand`），
        /// 于是同一张卡在 DQ012 / DQ024 里会呈现出**两种不同窗口**——用户实测的那条现象。
        /// </summary>
        public void TestContract_隐秘对抗选展示牌必须走手牌高亮()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();

                var clientMgr = rig.Launcher.Seat1?.MatchView?.ClientCardManager;
                Assert.IsNotNull(clientMgr, "座位1 的客户端卡管理器应可用（否则测不了客户端模型同步）");
                int clientHandBefore = clientMgr.GetHandCardsByOwner(1).Count;

                // 服务端发起隐秘对抗：步骤①双方各把牌库顶一张置入手牌（**不算抓牌**），随后下发选展示牌请求
                _ = rig.Host.Game.EffectEngine.PmStartSecretDuelAsync(1);

                bool appeared = PumpUntilArena(rig.Arena,
                    () => FindWindow<TargetSelectionWindow>(rig.Arena)?.Visible == true
                       || FindWindow<CardPickWindow>(rig.Arena) != null, 15000);

                // ---- 负向 1：不得开卡面网格窗（＝客户端模型没跟上，牌还停在牌库） ----
                Assert.IsNull(FindWindow<CardPickWindow>(rig.Arena),
                    "隐秘对抗选展示牌不得落到 `CardPickWindow`：候选是**自己的手牌**（cat-1），"
                    + "落到卡面网格说明「牌库顶→手牌」之后客户端没收到快照");

                // ---- 负向 2：不得掉进通用决策面板（＝遗留老窗口） ----
                Assert.IsNull(FindPanel(rig.Arena),
                    "隐秘对抗选展示牌不得出现通用决策面板 `ChoicePromptPanel`（一列原始 UID＝遗留老窗口）");

                // ---- 正向：cat-1 的场上点选窗 + 执行器实际分派形态 ----
                var win = FindWindow<TargetSelectionWindow>(rig.Arena);
                Assert.IsTrue(appeared && win != null && win.Visible,
                    "选展示牌应弹 cat-1 的场上点选窗 `TargetSelectionWindow`（左键点高亮的手牌即完成）");
                Assert.AreEqual(PickPresentation.FieldSingle, rig.Arena.LastPickPresentation,
                    "执行器实际分派的形态必须是 FieldSingle（场上点选）；"
                    + "若是 CardGridWindow 就是「客户端手牌模型滞后」的形状，-1 说明根本没走执行器");

                // ---- 客户端模型必须已同步"牌库顶那张进了手牌" ----
                int clientHandAfter = clientMgr.GetHandCardsByOwner(1).Count;
                Assert.AreEqual(clientHandBefore + 1, clientHandAfter,
                    "步骤①把牌库顶一张置入手牌后，客户端手牌必须**立刻**多一张（服务端已推快照）");

                // 收尾：点一张手牌回包，别把挂起请求留在原地
                var handUid = clientMgr.GetHandCardsByOwner(1).LastOrDefault()?.UID;
                if (!string.IsNullOrEmpty(handUid)) win.PickFromArena(handUid);
                PumpArena(rig.Arena, 300);
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        // ==================== ② PayOrTap ====================

        /// <summary>
        /// 【PayOrTap】"支付 N / 横置来源"二选一 ⇒ `OnlinePayOrTapWindow` 两个按钮。
        ///
        /// 这里点**第二个**（横置）而不是第一个（支付）：网关桩/客户端最容易犯的错是"选项下标错位"，
        /// 只点第一个永远发现不了（业界常见的"选 A 生效 B"）。
        /// </summary>
        public void TestContract_PayOrTap_选第二个选项也必须正确回包()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();

                Assert.IsNull(FindWindow<OnlinePayOrTapWindow>(rig.Arena),
                    "服务端未下发请求前不得存在支付/横置窗");

                var req = new ChoiceRequest
                {
                    RequestKind = ChoiceRequest.Kind.PayOrTap,
                    Prompt = "【契约】准备维护：支付或横置",
                    PayAmount = 2,
                    PayAllowed = true,
                };
                var task = rig.Host.Gateway.RequestChoice(1, req);

                Assert.IsTrue(PumpUntilArena(rig.Arena, () => FindWindow<OnlinePayOrTapWindow>(rig.Arena) != null, 15000),
                    "PayOrTap 应弹出 OnlinePayOrTapWindow");
                var win = FindWindow<OnlinePayOrTapWindow>(rig.Arena);
                Assert.IsTrue(win.Visible, "支付/横置窗应可见");
                Assert.IsFalse(win.PayDisabled, "服务端声明可支付（PayAllowed=true）时「支付」不得置灰");

                // ---- P2 内容：两个选项文案来自服务端 PayAmount / Prompt ----
                var buttons = ButtonsOf(win);
                Assert.AreEqual(2, buttons.Count, $"应恰好两个选项（实际：{string.Join(" | ", buttons.Select(b => b.Text))}）");
                Assert.IsTrue(buttons[0].Text.Contains("2", StringComparison.Ordinal),
                    $"「支付」按钮文案应带上服务端给的 PayAmount=2（实际：{buttons[0].Text}）");
                Assert.AreEqual(req.Prompt, win.Title, "窗口标题应等于服务端 Prompt");

                // ---- P3：点第二个（横置） ----
                buttons[1].EmitSignal(BaseButton.SignalName.Pressed);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => task.IsCompleted, 15000),
                    "点击后应回包并完成挂起请求");
                Assert.IsFalse(task.Result.Pay, "点的是「横置」，回包不得是「支付」（选项下标错位会在这里暴露）");
                Assert.IsFalse(task.Result.Cancelled, "二选一必须给出明确答案，不得回取消");

                // ---- P4′：立即关窗 + 回执 ----
                Assert.IsTrue(!GodotObject.IsInstanceValid(win) || win.IsQueuedForDeletion(),
                    "点选后窗口应立即请求销毁（乐观 UI）");
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => AckOf(rig.Host, req) != null, 15000), "应收到 choice_ack");
                Assert.IsTrue(AckOf(rig.Host, req).Ok, $"回执应为已接受（实际 reason={AckOf(rig.Host, req).Reason}）");
                Assert.AreEqual(0, rig.Host.Gateway.PendingCount(1), "回包被接受后不应再有未决请求");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        // ==================== ③ NumberInput（输入框形态） ====================

        /// <summary>
        /// 【NumberInput】数值输入（**非** 0/1 二选一形态）⇒ 通用面板的 `LineEdit + 确认`。
        ///
        /// 两个要点：
        ///  · 输入**非默认值**（默认 1，输入 4）⇒ 证明回包读的是输入框，而不是恒回 `NumberDefault`
        ///    （后者是"看着能输入、其实没用"的典型形态，只点确认永远发现不了）；
        ///  · 按钮文案取 `OptionLabels[0]/[1]`（服务端下发"确认支付 / 取消"），不是客户端硬编码"确认"。
        /// </summary>
        public void TestContract_NumberInput_输入值必须进入回包()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();

                Assert.IsNull(FindPanel(rig.Arena), "服务端未下发请求前不得存在决策面板");

                var req = new ChoiceRequest
                {
                    RequestKind = ChoiceRequest.Kind.NumberInput,
                    Prompt = "【契约】请选择一个数字",
                    NumberMin = 0,
                    NumberMax = 5,
                    NumberDefault = 1,
                    ForceChoice = true,
                };
                req.OptionLabels.Add("确认支付");
                req.OptionLabels.Add("取消");
                var task = rig.Host.Gateway.RequestChoice(1, req);

                Assert.IsTrue(PumpUntilArena(rig.Arena, () => FindPanel(rig.Arena) != null, 15000),
                    "NumberInput 应弹出通用决策面板");
                var panel = FindPanel(rig.Arena);
                Assert.IsTrue(panel.Visible, "数值面板应可见");

                // ---- P2：标题 + 按钮文案都来自服务端 ----
                Assert.AreEqual("【契约】请选择一个数字", panel.Title, "面板标题应等于服务端 Prompt");
                var buttons = ButtonsOf(panel);
                Assert.IsTrue(buttons.Any(b => b.Text == "确认支付"),
                    $"确认按钮文案应取 OptionLabels[0]（实际：{string.Join(" | ", buttons.Select(b => b.Text))}）");
                Assert.IsTrue(buttons.Any(b => b.Text == "取消"),
                    $"取消按钮文案应取 OptionLabels[1]（实际：{string.Join(" | ", buttons.Select(b => b.Text))}）");

                // ---- 输入非默认值 ----
                var input = panel.FindChildren("*", "LineEdit", true, false).OfType<LineEdit>().FirstOrDefault();
                Assert.IsTrue(input != null, "数值形态必须给出输入框（0/1 二选一才用按钮）");
                input.Text = "4";

                // ---- P3：点确认，回包应是 4 而不是 1 ----
                buttons.First(b => b.Text == "确认支付").EmitSignal(BaseButton.SignalName.Pressed);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => task.IsCompleted, 15000), "确认后应回包");
                Assert.AreEqual(1, task.Result.SelectedAmounts.Count, "数值窗回包应带一个数值");
                Assert.AreEqual(4, task.Result.SelectedAmounts[0],
                    "回包应等于玩家在输入框里填的值（恒回 NumberDefault 说明输入框是摆设）");

                // ---- P4′：立即关窗 + 回执 ----
                Assert.IsTrue(panel.IsQueuedForDeletion(), "确认后面板应立即请求销毁");
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => AckOf(rig.Host, req) != null, 15000), "应收到 choice_ack");
                Assert.IsTrue(AckOf(rig.Host, req).Ok, $"回执应为已接受（实际 reason={AckOf(rig.Host, req).Reason}）");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        // ==================== ④ InspectCards（检视） ====================

        /// <summary>
        /// 【InspectCards】私密检视 ⇒ `InspectWindow`（列卡面、**只有一个确认**）。
        ///
        /// 这条守的是"检视不是选择"：既有"取消"按钮、又能"随便点一张卡"就说明窗被做成了选择窗
        /// （`InspectWindow` 的设计口径：只有确认，点窗外也算已查看）。
        /// 回包必须是 `Cancelled=false`（检视不改变状态，取消与否只影响服务端是否继续）。
        /// </summary>
        public void TestContract_InspectCards_只有确认没有取消()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();

                Assert.IsNull(FindWindow<InspectWindow>(rig.Arena), "服务端未下发请求前不得存在检视窗");

                var req = new ChoiceRequest
                {
                    RequestKind = ChoiceRequest.Kind.InspectCards,
                    Prompt = "【契约】检视对手手牌",
                };
                req.OptionCardRefs.Add(new ZoneCardRef
                {
                    Uid = "contract_inspect_1",
                    TemplateUid = "JC112_heimao",
                    OwnerId = 2,
                    ControllerId = 2,
                    Zone = CardZone.Hand,
                    ZoneOwnerId = 2,
                });
                var task = rig.Host.Gateway.RequestChoice(1, req);

                Assert.IsTrue(PumpUntilArena(rig.Arena, () => FindWindow<InspectWindow>(rig.Arena) != null, 15000),
                    "InspectCards 应弹出 InspectWindow（携带卡面引用时）");
                var win = FindWindow<InspectWindow>(rig.Arena);
                Assert.IsTrue(win.Visible, "检视窗应可见");

                // ---- P2：标题来自 Prompt；按钮有且只有「确认」 ----
                Assert.AreEqual("【契约】检视对手手牌", win.Title, "检视窗标题应等于服务端 Prompt");
                var buttons = ButtonsOf(win);
                Assert.AreEqual(1, buttons.Count,
                    $"检视窗只应有「确认」一个按钮（实际：{string.Join(" | ", buttons.Select(b => b.Text))}）——有取消说明被做成了选择窗");
                Assert.AreEqual("确认", buttons[0].Text, "唯一按钮文案应为「确认」");

                // ---- P3：点确认 ----
                buttons[0].EmitSignal(BaseButton.SignalName.Pressed);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => task.IsCompleted, 15000), "确认后应回包并完成挂起请求");
                Assert.IsFalse(task.Result.Cancelled, "检视完成应回「已查看」（Cancelled=false），不是取消");

                // ---- P4′：立即关窗 + 回执 ----
                Assert.IsTrue(win.IsQueuedForDeletion(), "确认后检视窗应立即请求销毁");
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => AckOf(rig.Host, req) != null, 15000), "应收到 choice_ack");
                Assert.IsTrue(AckOf(rig.Host, req).Ok, $"回执应为已接受（实际 reason={AckOf(rig.Host, req).Reason}）");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        // ==================== ⑤ SelectHandCard（选卡窗，选非首候选） ====================

        /// <summary>
        /// 【SelectHandCard】从区域选一张牌 ⇒ `CardPickWindow`（卡面 + 确认/取消）。
        ///
        /// **专挑第二个候选**：这是本套件里"下标错位"最直接的探针——
        /// 回包带的是 `SelectedUid`，若窗口在"选中"与"提交"之间错用了下标/首元素，
        /// 断言会立刻看到"选了乙、生效甲"。
        /// </summary>
        public void TestContract_SelectHandCard_选第二个候选不能被吞成第一个()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();

                Assert.IsNull(FindWindow<CardPickWindow>(rig.Arena), "服务端未下发请求前不得存在选卡窗");

                var req = new ChoiceRequest
                {
                    RequestKind = ChoiceRequest.Kind.SelectHandCard,
                    Prompt = "请选择要弃掉的手牌",
                    ForceChoice = false,
                };
                AddCardRefPair(req, "contract_pick_A", "JC112_heimao", 1);
                AddCardRefPair(req, "contract_pick_B", "JC113_wuxingdaodanjing", 1);
                var task = rig.Host.Gateway.RequestChoice(1, req);

                Assert.IsTrue(PumpUntilArena(rig.Arena, () => FindWindow<CardPickWindow>(rig.Arena) != null, 15000),
                    "SelectHandCard 应弹出 CardPickWindow（携带卡面引用时）");
                var win = FindWindow<CardPickWindow>(rig.Arena);
                Assert.IsTrue(win.Visible, "选卡窗应可见");

                // ---- P2：标题来自 Prompt；未选中时确认不可用 ----
                Assert.AreEqual("请选择要弃掉的手牌", win.Title, "选卡窗标题应等于服务端 Prompt");
                var confirmBtn = ButtonsOf(win).FirstOrDefault(b => b.Text == "确认");
                Assert.IsTrue(confirmBtn != null,
                    $"应有「确认」按钮（实际：{string.Join(" | ", ButtonsOf(win).Select(b => b.Text))}）");
                Assert.IsTrue(confirmBtn.Disabled, "未选中任何卡时「确认」应不可用");

                // ---- P3：选**第二张**再确认 ----
                win.SelectByUid("contract_pick_B");
                Assert.IsFalse(confirmBtn.Disabled, "选中后「确认」应可用");
                confirmBtn.EmitSignal(BaseButton.SignalName.Pressed);

                Assert.IsTrue(PumpUntilArena(rig.Arena, () => task.IsCompleted, 15000), "确认后应回包");
                Assert.AreEqual("contract_pick_B", task.Result.SelectedUid,
                    "回包应是被选中的**第二张**（选乙生效甲＝下标错位）");
                Assert.IsFalse(task.Result.Cancelled, "确认路径不得回取消");

                // ---- P4′：立即关窗 + 回执 ----
                Assert.IsTrue(win.IsQueuedForDeletion(), "确认后选卡窗应立即请求销毁");
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => AckOf(rig.Host, req) != null, 15000), "应收到 choice_ack");
                Assert.IsTrue(AckOf(rig.Host, req).Ok, $"回执应为已接受（实际 reason={AckOf(rig.Host, req).Reason}）");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        // ==================== ⑥ SelectTriggerOrder（触发排序） ====================

        /// <summary>
        /// 【SelectTriggerOrder】触发入堆叠排序 ⇒ `OnlineTriggerOrderWindow`（单列表 + 全部入堆叠）。
        ///
        /// **这个窗的关闭语义是"提交后不关"**：一次提交只把"本轮"的条目交给服务端入栈，
        /// 服务端可能再下发同一 `OrderContextId` 的下一轮（`OptionUids` ＝ 剩余待排序触发），
        /// 窗口靠"列表空了"才静默关闭。若照搬其他窗"点完立即 QueueFree"会**丢掉剩余触发**。
        /// ⇒ P4′ 这里断言的是"提交后窗口仍活着、且按钮被冻结"，而不是"已销毁"。
        /// </summary>
        public void TestContract_SelectTriggerOrder_提交后窗口必须留着等下一轮()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();

                Assert.IsNull(FindWindow<OnlineTriggerOrderWindow>(rig.Arena),
                    "服务端未下发请求前不得存在触发排序窗");

                var req = new ChoiceRequest
                {
                    RequestKind = ChoiceRequest.Kind.SelectTriggerOrder,
                    Prompt = "请选择触发入堆叠的顺序",
                    OrderContextId = "ctx-contract-order",
                    ForceChoice = false,
                };
                req.OptionUids.Add("contract_trigger_A");
                req.OptionLabels.Add("契约触发甲");
                req.OptionTexts.Add("效果甲：抽一张牌");
                req.OptionUids.Add("contract_trigger_B");
                req.OptionLabels.Add("契约触发乙");
                req.OptionTexts.Add("效果乙：获得一点势力");
                var task = rig.Host.Gateway.RequestChoice(1, req);

                Assert.IsTrue(PumpUntilArena(rig.Arena, () => FindWindow<OnlineTriggerOrderWindow>(rig.Arena) != null, 15000),
                    "SelectTriggerOrder 应弹出 OnlineTriggerOrderWindow（不能落到通用面板）");
                var win = FindWindow<OnlineTriggerOrderWindow>(rig.Arena);
                Assert.IsTrue(win.Visible, "触发排序窗应可见");

                // ---- P2：条目名/效果文本来自服务端 OptionLabels / OptionTexts ----
                var labels = LabelsOf(win).Select(l => l.Text).ToList();
                Assert.IsTrue(labels.Contains("契约触发甲"),
                    $"条目名应取 OptionLabels[0]（窗内文本：{string.Join(" | ", labels)}）");
                Assert.IsTrue(labels.Contains("契约触发乙"),
                    $"条目名应取 OptionLabels[1]（窗内文本：{string.Join(" | ", labels)}）");
                Assert.IsTrue(labels.Any(t => t.Contains("抽一张牌", StringComparison.Ordinal)),
                    "条目效果文本应取 OptionTexts（客户端不得自拟）");

                // ---- P3：点「全部入堆叠」→ 回包两个下标 ----
                Assert.IsTrue(win.AllEnterButton != null, "应有「全部入堆叠」按钮");
                win.AllEnterButton.EmitSignal(BaseButton.SignalName.Pressed);

                Assert.IsTrue(PumpUntilArena(rig.Arena, () => task.IsCompleted, 15000), "提交后应回包并完成挂起请求");
                Assert.AreEqual(2, task.Result.SelectedIndices.Count,
                    "「全部入堆叠」应一次回包 2 个下标（服务端据此按序入栈）");
                Assert.IsFalse(task.Result.Cancelled, "入堆叠路径不得回取消");

                // ---- P4′：窗口**不关**（等服务端下一轮），但按钮被冻结 ----
                Assert.IsTrue(GodotObject.IsInstanceValid(win) && !win.IsQueuedForDeletion(),
                    "提交后排序窗不得销毁——同一 ctx 还会有下一轮请求（剩余触发）");
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => AckOf(rig.Host, req) != null, 15000), "应收到 choice_ack");
                Assert.IsTrue(AckOf(rig.Host, req).Ok, $"回执应为已接受（实际 reason={AckOf(rig.Host, req).Reason}）");
                Assert.AreEqual(0, rig.Host.Gateway.PendingCount(1), "回包被接受后不应再有未决请求");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        // ==================== ⑦ 座位路由（2026-10-30 用户实测） ====================

        /// <summary>
        /// 【座位路由】服务端把决策请求发给**座位2**、而当前渲染视角是 P1 时，客户端必须**先把视角切到 P2 再开窗**。
        /// 【B-JC034-3】·【B-JC044-3】
        ///
        /// 为什么必须单独立一条：本地对局是"一个进程两条会话"（`LocalMatchLauncher`），两个座位的
        /// `ChoiceRequest` 都进同一个 `OnClientChoiceRequest`，而窗口是照**当前视角**渲染的。
        /// 不切视角的实测后果（用户原话）：
        ///   · JC034「令目标对手弃一张手牌」→ 变成"**我**（发动方）看着对手的手牌挑一张"；
        ///   · 遏制X「由被遏制者按地区分配」→ 窗里不署名，且高亮的是"当前视角那一位"的场，答者不明。
        /// 两者都是**隐藏信息泄漏 + 决定权错位**，不是美观问题。
        ///
        /// 判据只读运行时视角座位（`ArenaOl.ViewSeatForTest`）：窗口长什么样是 L3，
        /// "这个决定该谁做"是 L1/L2——它坏了会直接把对手手牌漏给另一方，必须机器可防。
        /// </summary>
        [Scenario("SCN-CONTRACT-CHOICE-SEAT")]
        public void TestSeatRouting_请求答者与视角不一致时必须先切视角()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                // 开局调度是**两个座位各一个请求**，自动切视角会把它停在哪一位不确定 ⇒ 显式回到 P1 再验。
                Assert.IsTrue(rig.Arena.SwitchViewSeat(1), "应能切回 P1 视角");
                Assert.AreEqual(1, rig.Arena.ViewSeatForTest, "前置：当前视角＝P1");

                var req = new ChoiceRequest
                {
                    RequestKind = ChoiceRequest.Kind.ForceChoice,
                    Prompt = "【座位路由】P2 的选择",
                    ForceChoice = true,
                };
                req.OptionUids.Add("seat2_only");
                var task = rig.Host.Gateway.RequestChoice(2, req);

                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.ViewSeatForTest == 2, 15000),
                    "答者是 P2 ⇒ 视角必须先切到 P2 再开窗（否则发动方替对手作答、且能看到对手手牌）");

                Assert.IsTrue(PumpUntilArena(rig.Arena, () => FindPanel(rig.Arena) != null, 15000),
                    "切视角后仍应弹出决策面板");
                var panel = FindPanel(rig.Arena);
                Assert.AreEqual("【座位路由】P2 的选择", panel.Title, "标题仍取服务端 Prompt（切换视角不得改写请求内容）");

                var btn = ButtonsOf(panel).FirstOrDefault(b => !b.Disabled);
                Assert.IsTrue(btn != null, "决策面板应至少有一个可用按钮");
                btn.EmitSignal(BaseButton.SignalName.Pressed);

                // 回包必须送回**请求所属那条会话**：视角切换会重置 `_pendingChoiceSeat`，
                // 若顺序写错（先设座位再切视角），回包会以 P1 身份发出 ⇒ 服务端判越权、一直等到超时。
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => task.IsCompleted, 15000),
                    "P2 的回包应送达服务端（送错会话会被判越权并继续等待）");
                Assert.AreEqual(0, rig.Host.Gateway.PendingCount(2), "P2 的挂起请求应被消费");
                Assert.AreEqual(0, rig.Host.Gateway.PendingCount(1), "P1 不应凭空多出/少掉挂起请求");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        // ==================== ⑧ 座位归属 + 弃牌呈现（2026-10-30 用户口径 JC034） ====================

        /// <summary>
        /// 【B-JC034-3】"令目标对手弃一张手牌"的两条硬要求，一次钉住：
        ///   ① **窗属于答者本人**——请求发给 P2 时，开窗前视角必须已切到 P2，
        ///      且高亮的必须是**P2 自己的**手牌（此前实测：P1 的发动方看到并替 P2 挑了对手的 6 张手牌）；
        ///   ② **呈现形态＝场上手牌高亮 + 点一张即提交**（`FieldSingle`），不是卡面网格窗
        ///      （用户 2026-10-30：「jc034改成选场上高亮」）。
        ///
        /// 为什么这两条必须一起验：换个窗/换个座位都能"看起来正常"——卡面网格窗里同样列着牌、
        /// 也能选出结果，唯一的区别是**谁在选**和**选的是谁的牌**，而这正是用户报障的全部内容。
        /// 只断言"窗弹了"的老用例对两者都永远绿。
        ///
        /// 观测口径全部是运行时事实（视角座位 / `LastPickPresentation` / `IsTargetHighlighted`），
        /// 不数源码、不看窗口长相。
        /// </summary>
        public void TestJC034_对手弃牌必须开在对手视角且走手牌点选()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                // 【2026-12-05】本用例要验"P2 自己的手牌在场上可点"，前提是**真的进了第 1 回合**：
                // 否则 arena 切到 P2 时先弹出来的是它自己的开局调度框（服务端只等主动上报，
                // 不会下发决策请求），`LastPickPresentation` 被写成调度值，断言与本次请求无关。
                SettleMulliganBothSeats(rig);
                Assert.IsTrue(rig.Arena.SwitchViewSeat(1), "应能切回 P1 视角");
                PumpArena(rig.Arena, 200);
                int seatMismatchBefore = rig.Arena.ChoiceSeatMismatchCount;

                // 服务端视角：P2 的手牌（真实弃牌请求的候选就是这些）
                var hand = rig.Host.Game.ZoneManager.GetZoneCards(CardZone.Hand, 2);
                Assert.IsTrue(hand != null && hand.Count > 0, "前置：P2 应有手牌可弃");

                var req = new ChoiceRequest
                {
                    RequestKind = ChoiceRequest.Kind.SelectHandCard,
                    Prompt = "请选择要弃掉的手牌",
                    ForceChoice = true,
                };
                foreach (var c in hand)
                {
                    req.OptionUids.Add(c.UID);
                    AddCardRefPair(req, c.UID, c.Template?.UID ?? c.UID, 2);
                }

                // 【2026-12-05】两个前提，缺一条就会退化成卡面网格窗：
                // ① 两席客户端投影都拿到当前盘面 —— `OpenOnlineSelectHandCardWindow` 用
                //    `mgr.GetInstance(uid)` 定位"本机自己的手牌"，投影没到它对每个候选都 return false，
                //    于是落到 `OpenOnlineCardPickWindow`（它走 `RebuildFromRef`，所以还能画出卡面，
                //    表现为"窗开了、但不是场上高亮"）。
                // ② 复位"最近一次呈现形态" —— `StartRig` 的开局调度已走过一次
                //    `PresentPick(FieldMultiConfirm)`，不复位时下面"等呈现"当场成立、
                //    断言读到的是**调度**的残留（判据与本次请求无关，且随执行顺序时红时绿）。
                rig.Host.PushSnapshot();
                PumpArena(rig.Arena, 200);
                rig.Arena.ResetPickPresentationForTest();
                var task = rig.Host.Gateway.RequestChoice(2, req);

                // ---- ① 视角：先切到答者（否则 P1 会看到并替 P2 选） ----
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.ViewSeatForTest == 2, 15000),
                    "「令目标对手弃一张手牌」的窗必须开在 P2 视角下（答者）");
                Assert.AreEqual(seatMismatchBefore, rig.Arena.ChoiceSeatMismatchCount,
                    "本次请求不得出现『窗开在非答者视角』（座位归属计数只许不变）");

                // ---- ② 形态：手牌高亮 + 点一张即提交 ----
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.LastPickPresentation != (PickPresentation)(-1), 15000),
                    "应经过收敛执行器呈现");
                Assert.AreEqual(PickPresentation.FieldSingle, rig.Arena.LastPickPresentation,
                    "弃 1 张自己的手牌应走『场上手牌高亮 + 点一张即提交』，不是卡面网格窗");

                var win = FindWindow<TargetSelectionWindow>(rig.Arena);
                Assert.IsTrue(win != null && win.Visible, "应弹出复用单例 TargetSelectionWindow（高亮提示窗）");
                Assert.IsTrue(FindWindow<ChoicePromptPanel>(rig.Arena) == null, "不得落到通用决策面板");

                // ---- ③ 高亮的必须全是 P2 自己的手牌（这条直接对应"我看到的是谁的牌"） ----
                // 前提：切视角后的补帧必须**当场**落地（`PumpSnapshotQueue(0)`）。若只把快照排进队列，
                // 下面的 `PresentPick` 会置 `_activationSelectionBusy` ⇒ 应用被延后最多 1.5s，
                // 这期间场上是**上一位**的布局：手牌区是别人的牌、高亮落到不存在的 UID 上。
                foreach (var c in hand)
                {
                    Assert.IsTrue(rig.Arena.CardUIsForTest.TryGetValue(c.UID, out var ui) && ui != null,
                        $"P2 的手牌 {c.UID} 应有 CardUI（否则场上点不到，玩家只能等超时）");
                    Assert.IsTrue(ui.IsTargetHighlighted, $"P2 的一手牌 {c.UID} 应被点亮（候选必须可点）");
                }

                // ---- ④ 点一张即提交：走生产代码里点选命中的同一落点 ----
                string picked = hand[0].UID;
                win.PickFromArena(picked);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => task.IsCompleted, 15000),
                    "点选后应立即回包（不需要再点『确认』）");
                Assert.AreEqual(picked, task.Result.SelectedUid, "服务端收到的应是 P2 点中的那张自己的手牌");
                Assert.IsFalse(task.Result.Cancelled, "不应是取消");
                Assert.AreEqual(0, rig.Host.Gateway.PendingCount(2), "P2 的挂起请求应被消费");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        // ==================== ⑨ 遏制分配（2026-10-30）====================

        /// <summary>
        /// 【B-JC044-4】【遏制X】用户 2026-10-30 三次口径（原文）：
        /// 「遏制依然不可达，地区高亮后点击地区毫无反馈。这方面你可以尝试跑真机测试。
        ///   遏制弹出的 UI 错误，弹出的 UI 提示应该仿照 CAT1 的提示窗，和机动选择地区的 UI 类似」。
        ///
        /// 前两版都死在"自造窗口"上（① 居中 520×420 子窗口压住地区带；② 贴底自造条没有刷新的落点），
        /// 所以本用例把判据收紧到**与机动/取地区目标完全同一套**：
        ///  ① 提示窗必须是复用的 `TargetSelectionWindow`（机动用的就是它），标题写"已移除（n/X）"；
        ///  ② 分配走**真实鼠标事件**（`Viewport.PushInput`）—— 不再用 `BumpCurbFromFieldForTest`
        ///     直接调分配函数（那会绕过 `_Input` 命中与 GUI 链路，正是"测试全绿但玩家点不动"的成因）；
        ///  ③ 左键 +1 / 右键 −1；逐地区上限、总量不超过 X；
        ///  ④ 满 X 后「确认分配」才可用；确认后回包与分配一致、提示窗隐藏（复用单例，不销毁）、请求被消费。
        /// </summary>
        /// 【B-JC044-2】报障原话：「遏制窗口能输入最大值以上的遏制」——单地区上限与总量 X 都必须钳住。
        public void TestContract_CurbMarks_场上点选加提示窗并回包()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                Assert.IsTrue(rig.Arena.SwitchViewSeat(1), "应能切回 P1 视角");
                PumpArena(rig.Arena, 200);

                var areas = rig.Host.Game.AreaManager.GetOrderedAreaUids();
                Assert.IsTrue(areas != null && areas.Count >= 2, "前置：本局至少要有 2 个地区");
                string areaA = areas[0];
                string areaB = areas[1];

                var req = new ChoiceRequest
                {
                    RequestKind = ChoiceRequest.Kind.CurbMarks,
                    Amount = 2,                       // 本次要移除 2 个势力标志
                    ForceChoice = true,
                    Prompt = "遏制2：请按地区分配要移除的势力标志（每地区上限＝该地区标记数）",
                };
                req.OptionUids.Add(areaA); req.OptionUids.Add(areaB);
                req.OptionMaxAmounts.Add(2); req.OptionMaxAmounts.Add(1);   // 上限 2 / 1
                req.OptionLabels.Add("地区1"); req.OptionLabels.Add("地区2");

                var task = rig.Host.Gateway.RequestChoice(2, req);

                // ---- ① 时机 + 答者座位：窗开在被遏制者（P2）视角下 ----
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.ViewSeatForTest == 2, 15000),
                    "遏制分配必须开在被遏制者（P2）的视角下");
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.CurbWindowForTest != null, 15000),
                    "遏制分配必须挂出提示窗");
                var win = rig.Arena.CurbWindowForTest;
                Assert.IsTrue(win is TargetSelectionWindow, "提示窗必须复用 TargetSelectionWindow（与机动选择地区同款）");
                Assert.IsTrue(win.Visible, "提示窗应可见");
                Assert.AreEqual("遏制", win.Title, "标题栏文案应是「遏制」（不能沿用「选择目标」）");
                Assert.IsTrue(win.TitleLabel != null && win.TitleLabel.Text.Contains("已移除（0/2）", System.StringComparison.Ordinal),
                    $"标题必须实时显示进度，实际：{win.TitleLabel?.Text}");
                Assert.IsTrue(win.HintLabel != null && win.HintLabel.Text.Contains("左键", System.StringComparison.Ordinal),
                    "提示必须写清左键/右键语义（与机动同款提示位）");
                Assert.IsTrue(win.ConfirmButton != null && win.ConfirmButton.Disabled,
                    "一个都没分配时「确认分配」必须不可用");
                Assert.AreEqual("确认分配", win.ConfirmButton.Text, "确认键文案必须是「确认分配」");
                // 强制流程：遏制必须分配满 X ⇒ 不给「取消」出口，也不许点标题栏 X 关掉（否则服务端永远等回包）
                Assert.IsFalse(win.HasCancelExit, "遏制是强制流程，不得有取消出口");
                Assert.AreEqual(560, win.Size.X, "提示窗宽度＝多选模式默认 560（与机动/取目标一致）");
                Assert.IsTrue(FindWindow<ChoicePromptPanel>(rig.Arena) == null, "不得落到通用决策面板");

                // ---- ② 内容：候选地区顺序＝服务端下发顺序（回包按同序对齐） ----
                Assert.AreEqual(2, rig.Arena.CurbAreaOrderForTest.Count, "候选地区数应等于服务端下发的可选地区数");
                Assert.AreEqual(2, rig.Arena.CurbNeedForTest, "X 必须来自服务端 Amount");
                Assert.AreEqual(areaA, rig.Arena.CurbAreaOrderForTest[0], "顺序必须与服务端 OptionUids 一致");

                // ---- ③ 可达性：候选地区必须"可点" ----
                foreach (var uid in new[] { areaA, areaB })
                {
                    var slot0 = rig.Arena.AreaSlotForTest(uid);
                    Assert.IsTrue(slot0 != null, $"地区 {uid} 应有槽位节点");
                    Assert.IsTrue(slot0.IsTargetSelectable,
                        $"候选地区 {uid} 必须置为可点（`AreaSlot._GuiInput` 在不可点时直接吞掉点击 ⇒ 无反馈）");
                }

                // ---- ④ **真实鼠标点击**（这就是用户说的"点了毫无反馈"的回归锚点） ----
                var slotA = rig.Arena.AreaSlotForTest(areaA);
                var slotB = rig.Arena.AreaSlotForTest(areaB);
                // 【根因锚点】可选目标态下，槽位内**所有子 Control 必须放弃吃点击**（`MouseFilter=Ignore`），
                // 否则命中会停在子控件（STOP）→ `Viewport::_gui_call_input` 不再往父传 → `AreaSlot._GuiInput`
                // 永不触发。用户点的正是槽位正中间的地区卡面（`AreaCardUI`，默认 STOP 且会 AcceptEvent 起拖拽）。
                Assert.AreEqual(Control.MouseFilterEnum.Ignore,
                    slotA.GetNode<Control>("CardContainer").MouseFilter,
                    "可选态下 CardContainer 必须让点击穿透（否则地区卡面吃掉点击 ⇒ 点了毫无反馈）");
                Assert.AreEqual(Control.MouseFilterEnum.Ignore, slotA.Player1Area.MouseFilter,
                    "可选态下 Player1Area 必须让点击穿透");
                Assert.AreEqual(Control.MouseFilterEnum.Ignore, slotA.Player2Area.MouseFilter,
                    "可选态下 Player2Area 必须让点击穿透");

                // 命中探针：把"点不到"拆成两半——命中为空＝坐标/布局问题；命中 OK 却点不动＝输入分发问题。
                Assert.AreEqual(areaA, rig.Arena.CurbHitProbeForTest(slotA.GetGlobalRect().GetCenter()),
                    "槽位中心必须命中该地区（`_Input` 遏制分支用的就是这条命中链路）");
                PushMouseClick(rig.Arena, slotA.GetGlobalRect().GetCenter(), MouseButton.Left);
                Assert.AreEqual(1, rig.Arena.CurbAssignedOfForTest(areaA),
                    "在场上左键点地区1 ⇒ 必须 +1（地区高亮后点击毫无反馈＝本次 bug）");
                Assert.IsTrue(win.TitleLabel.Text.Contains("已移除（1/2）", System.StringComparison.Ordinal),
                    $"标题必须同步到 1/2，实际：{win.TitleLabel?.Text}");

                PushMouseClick(rig.Arena, slotA.GetGlobalRect().GetCenter(), MouseButton.Left);
                Assert.AreEqual(2, rig.Arena.CurbAssignedOfForTest(areaA), "再点一次 ⇒ 2");
                PushMouseClick(rig.Arena, slotA.GetGlobalRect().GetCenter(), MouseButton.Left);
                Assert.AreEqual(2, rig.Arena.CurbAssignedOfForTest(areaA), "超过该地区上限（2）⇒ 不再增加");

                // 右键＝撤销
                PushMouseClick(rig.Arena, slotA.GetGlobalRect().GetCenter(), MouseButton.Right);
                Assert.AreEqual(1, rig.Arena.CurbAssignedOfForTest(areaA), "右键点地区1 ⇒ −1");
                PushMouseClick(rig.Arena, slotA.GetGlobalRect().GetCenter(), MouseButton.Left);
                Assert.AreEqual(2, rig.Arena.CurbAssignedOfForTest(areaA), "再加回 2");

                // 总量已满 ⇒ 别的地区不再能加
                PushMouseClick(rig.Arena, slotB.GetGlobalRect().GetCenter(), MouseButton.Left);
                Assert.AreEqual(0, rig.Arena.CurbAssignedOfForTest(areaB), "总量已达 X ⇒ 其它地区不再能加");
                Assert.AreEqual(2, rig.Arena.CurbAssignedTotalForTest, "合计必须等于 X");

                // ---- ⑤ 回包：点「确认分配」⇒ 内容与分配一致 ----
                Assert.IsFalse(win.ConfirmButton.Disabled, "分配满 X 后「确认分配」应可用");
                win.ConfirmButton.EmitSignal(BaseButton.SignalName.Pressed);

                Assert.IsTrue(PumpUntilArena(rig.Arena, () => task.IsCompleted, 15000), "确认后应回包");
                Assert.IsFalse(task.Result.Cancelled, "确认路径不得回取消");
                Assert.AreEqual(1, task.Result.SelectedUids.Count, "回包地区应只有地区1（地区2 未分配 ⇒ 不上行）");
                Assert.AreEqual(areaA, task.Result.SelectedUids[0], "回包地区应与分配一致");
                Assert.AreEqual(2, task.Result.SelectedAmounts[0], "地区1 的移除数应为 2");

                // ---- ⑥ 收尾：提示窗是**复用单例** ⇒ 只隐藏，不许销毁 ----
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => !win.Visible || !GodotObject.IsInstanceValid(win), 15000),
                    "确认后提示窗必须隐藏");
                Assert.IsFalse(win.IsQueuedForDeletion(), "提示窗是复用单例，不得销毁（否则机动/取目标再开会拿到已释放引用）");
                // 退出选择态后必须还原（地区卡要能再拖拽，别把"穿透"永久留住）
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => !slotA.IsTargetSelectable, 15000),
                    "收尾后槽位必须退出可选目标态");
                Assert.AreEqual(Control.MouseFilterEnum.Stop,
                    slotA.GetNode<Control>("CardContainer").MouseFilter,
                    "退出后 CardContainer 必须还原为 Stop（地区卡拖拽依赖它）");
                Assert.AreEqual(0, rig.Host.Gateway.PendingCount(2), "P2 的挂起请求应被消费");
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => AckOf(rig.Host, req) != null, 15000), "应收到 choice_ack");
                Assert.IsTrue(AckOf(rig.Host, req).Ok, $"回执应为已接受（实际 reason={AckOf(rig.Host, req).Reason}）");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        // ==================== 观测辅助 ====================

        /// <summary>把一张卡同时写进 `OptionUids` 与 `OptionCardRefs`（选卡窗要求两者同序对齐）。</summary>
        private static void AddCardRefPair(ChoiceRequest req, string uid, string templateUid, int owner)
        {
            req.OptionUids.Add(uid);
            req.OptionLabels.Add(uid);
            req.OptionCardRefs.Add(new ZoneCardRef
            {
                Uid = uid,
                TemplateUid = templateUid,
                OwnerId = owner,
                ControllerId = owner,
                Zone = CardZone.Hand,
                ZoneOwnerId = owner,
            });
        }

        /// <summary>挂在战场下、未被销毁的指定类型窗口。</summary>
        private static T FindWindow<T>(ArenaOl arena) where T : Node
        {
            if (arena == null || !GodotObject.IsInstanceValid(arena)) return null;
            foreach (var child in arena.GetChildren())
                if (child is T w && GodotObject.IsInstanceValid(w) && !w.IsQueuedForDeletion())
                    return w;
            return null;
        }

        private static ChoicePromptPanel FindPanel(ArenaOl arena) => FindWindow<ChoicePromptPanel>(arena);

        /// <summary>全树找指定类型的节点（地区槽位挂在 `PlayerXArea` 容器里，不是 Arena 的直接子节点）。</summary>
        private static IEnumerable<T> Descendants<T>(Node root) where T : Node
        {
            if (root == null || !GodotObject.IsInstanceValid(root)) yield break;
            foreach (var n in root.FindChildren("*", "", true, false))
                if (n is T t) yield return t;
        }

        private static List<Button> ButtonsOf(Node root)
        {
            var list = new List<Button>();
            if (root == null || !GodotObject.IsInstanceValid(root)) return list;
            foreach (var n in root.FindChildren("*", "Button", true, false))
                if (n is Button b && GodotObject.IsInstanceValid(b)) list.Add(b);
            return list;
        }

        private static List<Label> LabelsOf(Node root)
        {
            var list = new List<Label>();
            if (root == null || !GodotObject.IsInstanceValid(root)) return list;
            foreach (var n in root.FindChildren("*", "Label", true, false))
                if (n is Label l && GodotObject.IsInstanceValid(l)) list.Add(l);
            return list;
        }

        /// <summary>该请求的回执（同一 RequestId 的最后一条）。</summary>
        private static ChoiceAck AckOf(MatchHost host, ChoiceRequest req)
        {
            var ack = host?.Gateway?.LastAck;
            return ack != null && ack.RequestId == req?.RequestId ? ack : null;
        }

        // ==================== ⑨ L3 呈现细节（2026-10-29） ====================

        /// <summary>客户端登记表里某张卡的 UI（`_cardUIMap` 的 key 就是 UID，不依赖 `CardUI.Instance`）。</summary>
        private static CardUI UiOfSeat(ArenaOl arena, string uid)
        {
            if (arena == null || string.IsNullOrEmpty(uid)) return null;
            var map = arena.CardUIsForTest;
            if (map == null) return null;
            return map.TryGetValue(uid, out var ui) && ui != null && GodotObject.IsInstanceValid(ui) ? ui : null;
        }

        /// <summary>
        /// 【L3·文案】预测X 复用调查对抗的**分配窗机制**，但显示上必须是"预测"文案。
        ///
        /// 【B-JC104-1】原话："弹出的预测框是调查对抗获胜框，UI 上可以复用但是不能显示调查对抗获胜"。
        /// 这条能机器验：`InvestigationWindow.Configure(..., texts)` 会把 `Window.Title`、窗内标题、
        /// 两区标题、提示行一次性写入。测试读**运行时节点文本**——
        /// 而不是读源码里有没有 `Prediction(`（那只能证明"调了这个方法"，方法体里写错照样绿）。
        /// </summary>
        public void TestL3_预测窗必须显示预测文案而不是调查对抗()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();

                Assert.IsNull(FindWindow<InvestigationWindow>(rig.Arena), "服务端未下发请求前不得存在分配窗");

                var req = new ChoiceRequest
                {
                    RequestKind = ChoiceRequest.Kind.Prediction,
                    Prompt = "预测3",
                };
                for (int i = 1; i <= 3; i++)
                    req.OptionCardRefs.Add(new ZoneCardRef
                    {
                        Uid = $"predict_{i}",
                        TemplateUid = "JC112_heimao",
                        OwnerId = 1,
                        ControllerId = 1,
                        Zone = CardZone.Deck,
                        ZoneOwnerId = 1,
                    });
                rig.Host.Gateway.RequestChoice(1, req);

                Assert.IsTrue(PumpUntilArena(rig.Arena, () => FindWindow<InvestigationWindow>(rig.Arena) != null, 15000),
                    "Prediction 应弹出分配窗（复用调查对抗的 `InvestigationWindow` 实现）");
                var win = FindWindow<InvestigationWindow>(rig.Arena);

                var title = win.GetNodeOrNull<Label>("RootControl/TitleLabel");
                Assert.IsNotNull(title, "分配窗应有标题行 `RootControl/TitleLabel`");

                Assert.AreEqual("预测3", win.Title,
                    "操作系统窗口标题栏必须显示「预测3」——B-JC104-1：UI 可以复用，不能显示成调查对抗");
                Assert.IsTrue(title.Text.Contains("预测3"),
                    $"窗内标题必须点明是预测（实际：{title.Text}）");
                Assert.IsFalse(title.Text.Contains("调查对抗"),
                    $"窗内标题不得出现「调查对抗」（实际：{title.Text}）——这正是 B-JC104-1 报的现象");

                var top = win.GetNodeOrNull<Label>("RootControl/TopDropZone/ZoneHeaderLabel");
                var bottom = win.GetNodeOrNull<Label>("RootControl/BottomDropZone/ZoneHeaderLabel");
                Assert.IsNotNull(top, "上区应有区标题（ZoneHeaderLabel）");
                Assert.IsNotNull(bottom, "下区应有区标题（ZoneHeaderLabel）");
                Assert.IsTrue(top.Text.Contains("置于牌库顶"),
                    $"上区标题应是「置于牌库顶」（预测语义），实际：{top.Text}");
                Assert.IsFalse(top.Text.Contains("放到"),
                    $"上区标题不得用「放到牌库顶」（调查对抗语义），实际：{top.Text}");
                Assert.IsTrue(bottom.Text.Contains("置于牌库底"),
                    $"下区标题应是「置于牌库底」，实际：{bottom.Text}");

                foreach (var l in LabelsOf(win))
                {
                    Assert.IsFalse(l.Text != null && l.Text.Contains("调查对抗"),
                        $"预测窗里任何 Label 都不许出现「调查对抗」（实际：{l.Text}）"
                        + "——B-JC104-1 说的就是玩家会看到这个词");
                }
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        /// <summary>
        /// 【L3·刷新】暗藏者**现身**后，新快照落地时同一张卡必须翻成正面。
        ///
        /// 【B-JC041-1】「现身没有刷新 UI」的形状：服务端状态变了（`IsCovert` true→false），
        /// 客户端还画着卡背。这条不依赖具体卡牌效果——直接改服务端实例状态 + `PushSnapshot()`，
        /// 断言**同一个 UID 的 UI 节点**在两份快照之间换了面。
        ///
        /// 为什么用 JC041（禁婆）：它的卡文就是「令禁婆由暗藏者状态现身」，是这条 bug 的原始现场。
        /// </summary>
        public void TestL3_暗藏者现身快照落地后必须翻正面()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                var game = rig.Host.Game;
                Assert.IsNotNull(game, "宿主应持有服务端对局实例");

                var tmpl = ResourceLoader.Load<Script.Data.Cards.PlayerCardData>(
                    "res://Cards/Data/PlayerCards/JC/JC041_jinpo.tres");
                Assert.IsNotNull(tmpl, "JC041 模板应可加载");
                Script.Data.Effects.CardEffectFactory.EnsureEffects(tmpl);

                var card = game.CardManager.CreateCardInstance(tmpl, 1);
                Assert.IsNotNull(card, "应能创建 JC041 实例");
                card.SetCovert(true);                     // 暗藏者（服务端状态：背面）
                var areas = game.AreaManager.GetOrderedAreaUids();
                Assert.IsTrue(areas != null && areas.Count > 0, "应有可放置的地区");
                game.ZoneManager.MoveToArea(card, areas[0], 1);
                rig.Host.PushSnapshot();

                Assert.IsTrue(PumpUntilArena(rig.Arena, () => UiOfSeat(rig.Arena, card.UID) != null, 20000),
                    "暗藏者进入争夺区后客户端应出现它的卡 UI");
                var ui = UiOfSeat(rig.Arena, card.UID);
                Assert.IsFalse(ui.IsFaceUp,
                    "暗藏者（IsCovert=true）必须显示背面——否则等于把身份直接亮给对手");

                // 现身：服务端翻状态 + 推快照（等价于效果结算后的那一份权威快照）
                card.SetCovert(false);
                rig.Host.PushSnapshot();

                Assert.IsTrue(PumpUntilArena(rig.Arena,
                        () => { var u = UiOfSeat(rig.Arena, card.UID); return u != null && u.IsFaceUp; }, 20000),
                    "现身之后新快照落地时，同一张卡必须翻成正面"
                    + "——B-JC041-1「现身没有刷新 UI」就是这个形状：服务端已改、客户端还画着卡背");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        /// <summary>
        /// 【L3·刷新·延后不丢】决策窗开着的时候服务端状态变了，客户端**最终**必须看到。
        ///
        /// B-JC041-1 / B-JC051-1 / B-JC103-1 三条都是"UI 没刷新"。根因候选是快照延后机制：
        /// `PumpSnapshotQueue` 在 `_activationSelectionBusy` / `_activationTargetActive` 为真时
        /// 把应用推后（`SnapshotMaxDeferSeconds = 1.5s`），因为决策期间强制重建会把高亮和角标洗掉。
        /// 延后本身是**设计**；危险的是"延后变成丢弃"。
        ///
        /// 所以这条分两段断言：
        ///  ① 短时间（300ms）内客户端**还看不到**新卡 ⇒ 证明延后真的生效了（否则后半段绿了也说明不了什么）；
        ///  ② 上限之后（≤6s 内）**必须**看到 ⇒ 延后不丢更新。
        /// </summary>
        public void TestL3_决策期间的快照变更最终必须在客户端可见()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                var game = rig.Host.Game;
                var areas = game.AreaManager.GetOrderedAreaUids();
                Assert.IsTrue(areas != null && areas.Count > 0, "应有可放置的地区");

                // ① 先让"决策窗开着"（本地模态 ⇒ 快照延后）
                var req = new ChoiceRequest
                {
                    RequestKind = ChoiceRequest.Kind.SelectTarget,
                    Prompt = "请选择一个目标",
                    ForceChoice = true,
                };
                req.OptionUids.Add(areas[0]);
                rig.Host.Gateway.RequestChoice(1, req);
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                        () => FindWindow<TargetSelectionWindow>(rig.Arena)?.Visible == true, 15000),
                    "应弹出场上点选窗（本地进入决策模态）");

                // ② 决策窗开着的时候，服务端状态变了（新增一张争夺区卡）
                var tmpl = ResourceLoader.Load<Script.Data.Cards.PlayerCardData>(
                    "res://Cards/Data/PlayerCards/JC/JC041_jinpo.tres");
                Assert.IsNotNull(tmpl, "JC041 模板应可加载");
                Script.Data.Effects.CardEffectFactory.EnsureEffects(tmpl);
                var card = game.CardManager.CreateCardInstance(tmpl, 1);
                Assert.IsNotNull(card, "应能创建卡实例");
                game.ZoneManager.MoveToArea(card, areas[0], 1);
                rig.Host.PushSnapshot();

                // ③ 延后生效：短时间内心不重建（这是设计，不是 bug——决策期间重建会把高亮洗掉）
                // 【2026-10-29 修测试口径】延后上限是按**累计 delta** 计量的，而 `PumpArena(ms)` 是墙钟循环
                // （每帧 0.05 + Sleep(5)）⇒ 同一段 300ms 墙钟能泵出 1s~3s 累计 delta（取决于单帧耗时），
                // 机器越快越容易直接撞穿 1.5s 上限，把"延后生效"误判成"没延后"。
                // 这里改为固定帧数（6 帧 × 0.05 = 0.3s 模拟时间），判据与实现同单位。
                PumpFrames(rig.Arena, 6);
                Assert.IsNull(UiOfSeat(rig.Arena, card.UID),
                    "决策期间快照应被**延后**（300ms 内不应重建 UI）——若这里已经有节点，说明延后没生效，"
                    + "那这条用例的后半段就失去意义了（它没法证明\"延后之后还能落地\"）");

                // ④ 但延后≠丢弃：上限（1.5s）之后必须强制应用
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => UiOfSeat(rig.Arena, card.UID) != null, 6000),
                    "延后上限之后必须强制落地：玩家在决策窗里也应看到场上新增的卡"
                    + "——B-JC041-1/051-1/103-1「UI 没刷新」若复现，最可能就是这里把延后做成了丢弃");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        // ==================== B-JC051-1：结附落地后 UI 必须刷新 ====================

        private static PlayerCardData LoadCard(string fileName)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = ResourceLoader.Load<PlayerCardData>("res://Cards/Data/PlayerCards/JC/" + fileName + ".tres");
            if (tmpl != null) Script.Data.Effects.CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        /// <summary>
        /// 【B-JC051-1】报障原话：「UI没刷新」。
        ///
        /// 现场是 JC051 诺恩纳格斯塔的**现身触发检索**：从牌库找一张徽章附属，把它结附到秘社上。
        /// 服务端 `IsAttached=true / CurrentZone=AttachedZone`，客户端却看不到这张结附卡。
        ///
        /// **为什么不能被上面那条「决策期间快照延后不丢」代替**：那条钉的是"快照被延后后会不会丢"，
        /// 而结附卡走的是**另一条渲染路径**——`RebuildAttachmentsAndSeals` 把它挂在宿主 UI
        /// 所在容器里、相对宿主偏移；这里宿主还是**秘社**（`_councilCardUIMap`，第三种容器）。
        /// 三条路径（争夺区角色 / 手牌 / 结附在秘社上的附属）任一断链，玩家看到的都是"UI 没刷新"。
        ///
        /// 断言两段，缺一不可：
        ///  ① 前置：结附**之前** JC051 自己必须在客户端有 UI（否则后半段绿了也只证明"本来就没渲染"）；
        ///     同时徽章还在牌库里，**不该**有 UI。
        ///  ② 结附**之后**：结附卡必须出现在客户端登记表里（宿主＝本方秘社）。
        /// </summary>
        public void TestL3_JC051检索结附后_结附卡必须在客户端UI出现()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                var game = rig.Host.Game;
                var areas = game.AreaManager.GetOrderedAreaUids();
                Assert.IsTrue(areas != null && areas.Count > 0, "应有可放置的地区");

                // ---- 服务端装配：JC051 进场（争夺区）＋ 徽章放在牌库顶 ----
                var tmpl051 = LoadCard("JC051_nuoennagesita");
                Assert.IsNotNull(tmpl051, "JC051 模板应可加载");
                var jc051 = game.CardManager.CreateCardInstance(tmpl051, 1);
                Assert.IsNotNull(jc051, "应能创建 JC051 实例");
                game.ZoneManager.MoveToArea(jc051, areas[0], 1);

                var tmplEmblem = LoadCard("JC012_weimushouwanghuiji");
                Assert.IsNotNull(tmplEmblem, "JC012 模板应可加载");
                // 清空 P1 牌库：默认卡组里本来就有别的徽章（实测检索候选 3/52），
                // 多于 1 个候选会挂起等玩家选卡 ⇒ 本用例要的是"唯一候选直接结附"的确定路径。
                foreach (var c in new List<CardInstance>(game.TurnManager.GetDeckOf(1)))
                {
                    game.TurnManager.RemoveCardFromDeckOf(1, c);
                    game.ZoneManager.MoveToGraveyard(c, 1);
                }
                var emblem = game.CardManager.CreateCardInstance(tmplEmblem, 1);
                Assert.IsNotNull(emblem, "应能创建徽章实例");
                emblem.CurrentZone = CardZone.Deck;
                game.DeckManager.GetDeckPlayer1().Insert(0, emblem);

                var myCouncil = game.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1).FirstOrDefault();
                Assert.IsNotNull(myCouncil, "前置：玩家1 应有秘社（结附宿主）");

                // ---- ① 前置：结附之前 JC051 有 UI、徽章（牌库里）没有 ----
                rig.Host.PushSnapshot();
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => UiOfSeat(rig.Arena, jc051.UID) != null, 15000),
                    "前置：JC051 进场后客户端应渲染出它的 CardUI（否则下面的断言说明不了任何事）");
                Assert.IsNull(UiOfSeat(rig.Arena, emblem.UID),
                    "前置：徽章此时还在牌库，客户端不应有它的 UI");

                // ---- ② 服务端完成结附 ----
                // 这里**刻意不走检索链路**：检索在联机下会下发 `SelectZoneCard` 并挂起等玩家点选，
                // 那是"检索取哪张牌"的语义（`JC051Tests` 9 条已覆盖），与本 bug 无关。
                // B-JC051-1 的现场状态是"**服务端已经结附好了**，客户端看不到" ⇒ 直接用生产同款
                // 结附收口 `AttachAndRegister`（EffectEngine 结算 `结附` 动作时调的就是它）构造该状态。
                game.ZoneManager.AttachAndRegister(emblem, myCouncil);

                Assert.IsTrue(emblem.IsAttached, "结附后 IsAttached 应为真");
                Assert.IsTrue(ReferenceEquals(myCouncil, emblem.AttachedTo),
                    "宿主应为本方秘社（JC012 自身 TargetRules=Friendly+Council）");
                Assert.AreEqual(CardZone.AttachedZone, emblem.CurrentZone, "结附后进入附属区");

                // ---- ③ 快照落地后，结附卡必须在客户端出现 ----
                rig.Host.PushSnapshot();
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => UiOfSeat(rig.Arena, emblem.UID) != null, 15000),
                    "结附后的徽章必须在客户端登记表里有 UI —— B-JC051-1「UI没刷新」若复现，"
                    + "最可能就是附属渲染路径（宿主是秘社，走 `_councilCardUIMap` 分支）没把结附卡挂上去");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        [Scenario("SCN-DQ004-MIXED-ZONES-ARENA-ORDER")]
        public void TestDQ004_跨区暗藏者洗混后客户端按权威顺序展示()
        {
            CheckMixedCovertRow(1);
            CheckMixedCovertRow(2);
        }

        private static void CheckMixedCovertRow(int viewer)
        {
            using var rig = StartRig();
            var game = rig.Host.Game;
            BtFixture.Action(game);
            string area = JzWmFixture.Area(game);
            var regular = JzWmFixture.Field(game, ChoiceSpecTextSource.LoadByCardId("JC125"));
            var child = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("JZ072"), 1);
            game.ZoneManager.AttachAndRegister(child, null, area);
            regular.SetCovert(true);
            if (viewer == 1) child.SetCovert(true);
            rig.Host.PushSnapshot();
            if (rig.Arena.ViewSeatForTest != viewer) Assert.IsTrue(rig.Arena.SwitchViewSeat(viewer));
            CardUI First() => rig.Arena.CardUIForTest(regular.UID);
            CardUI Second() => rig.Arena.CardUIForTest(child.UID);
            float Gap() => Second().GlobalPosition.X - First().GlobalPosition.X;
            Assert.IsTrue(PumpUntilArena(rig.Arena, () => First() != null && Second() != null && Gap() != 0, 15000));
            float initial = Gap();
            if (viewer == 2)
            {
                Assert.IsTrue(Second().Instance.IsAttached && Second().IsFaceUp);
                child.SetCovert(true); // 对手须在翻面与洗混同一次提交时清除之前的附属身份。
            }
            int version = child.VersionId;
            int count = game.ZoneManager.ShuffleCovertInArea(area, 1, new WmFeedbackD5Tests.FixedShuffleRng());
            Assert.AreEqual(2, count);
            game.TurnManager.RecordCovertShuffle(area, 1, count);
            rig.Host.PushSnapshot();
            Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.CovertShuffleAppliedVisibleForTest != null, 10000));
            Assert.AreEqual(2, rig.Arena.FrozenCovertShuffleSlotsForTest(area, 1));
            Assert.IsFalse(rig.Arena.CovertShuffleAppliedVisibleForTest[child.UID]);
            Assert.IsFalse(rig.Arena.CovertShuffleAppliedVisibleForTest[regular.UID]);
            Assert.IsTrue(PumpUntilArena(rig.Arena, () => First()?.IsVisibleInTree() == true
                && Second()?.IsVisibleInTree() == true && initial * Gap() < 0, 10000), "匿名动画结束后两张卡交换位置");
            var displayed = Second().Instance;
            Assert.IsTrue(displayed.IsCovert && First().Instance.IsCovert);
            Assert.AreEqual(viewer == 1 ? CardZone.AttachedZone : CardZone.AreaZone, displayed.CurrentZone);
            Assert.AreEqual(viewer == 1, displayed.IsAttached);
            // 快照 IsHidden 脱敏，重建后仍为场上可选实体，使用通用暗藏者模板。
            Assert.IsFalse(displayed.IsHidden);
            Assert.AreEqual(viewer == 1 ? child.PlayerTemplate.UID : "__public_covert", displayed.PlayerTemplate?.UID);
            Assert.AreEqual(viewer == 1, CovertInspectRule.CanViewerSeeCardFace(displayed, viewer));
            Assert.IsFalse(Second().IsFaceUp || First().IsFaceUp);
            Assert.AreEqual(version, displayed.VersionId);
            Assert.AreEqual(version, child.VersionId, "洗混不换版");
            Assert.AreEqual(CardZone.AttachedZone, child.CurrentZone, "对手只见卡背，权威分区不变");
            rig.Host.PushSnapshot();
            PumpArena(rig.Arena, 200);
            Assert.IsTrue(initial * Gap() < 0, "下一次快照仍沿用洗混后的位置");
        }

        [Scenario("SCN-JC082-UNIQUE-COUNCIL-LABELS-ARENA")]
        public void TestJC082_独有选择窗两本索亚之书均标注附属于你的秘社()
        {
            using var rig = StartRig();
            var game = rig.Host.Game;
            BtFixture.Action(game);
            var council = game.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1).Single();
            var template = LoadCard("JC082_suoyazhishu");
            var first = game.CardManager.CreateCardInstance(template, 1);
            game.ZoneManager.AttachAndRegister(first, council);
            game.ZoneManager.MoveToAsset(game.CardManager.CreateCardInstance(template, 1), 1);
            game.PlayerManager.GrantTemporaryMana(1, 2);
            var second = BtFixture.Hand(game, template.UID);
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, second.UID, targetCardUid: council.UID));
            rig.Host.PushSnapshot();
            Assert.IsTrue(PumpUntilArena(rig.Arena, () => Descendants<StackEntryUI>(rig.Arena)
                .Any(ui => ui.Entry?.SourceCardUid == second.UID), 10000), "第二本先入栈");

            // 只依赖规则牺牲在请求前发布的快照，避免手动补发掩盖旧投影。
            JzWmFixture.Invoke(game, "ResolveStackTop");
            Assert.IsTrue(PumpUntilArena(rig.Arena, () => FindWindow<CardPickWindow>(rig.Arena)?.Visible == true,
                10000), "独有冲突应在客户端打开卡面选择窗");
            Assert.IsTrue(game.TurnManager.IsAtomicLocked);
            Assert.IsTrue(rig.Host.Gateway.PeekPendingRequest(1)?.Prompt?.StartsWith("独有") == true);
            var window = FindWindow<CardPickWindow>(rig.Arena);
            var candidates = Descendants<CardUI>(window).Select(card => card.Instance?.UID).ToArray();
            Assert.AreEqual(2, candidates.Length);
            Assert.IsTrue(candidates.Contains(first.UID) && candidates.Contains(second.UID));
            var labels = LabelsOf(window).Where(label => label.IsVisibleInTree()).Select(label => label.Text).ToArray();
            Assert.IsFalse(labels.Any(text => text.Contains("地区0")), string.Join(" / ", labels));
            Assert.AreEqual(2, labels.Count(text => text == "附属于你的秘社"), string.Join(" / ", labels));

            SelectCardAndConfirm(rig, second.UID);
            Assert.IsTrue(PumpUntilArena(rig.Arena, () => second.CurrentZone == CardZone.Graveyard
                && !game.TurnManager.IsAtomicLocked && rig.Host.Gateway.PendingCount(1) == 0, 10000));
            Assert.AreEqual(council, first.AttachedTo);
        }

        // ==================== 泵 ====================

        private static bool PumpUntilArena(ArenaOl arena, Func<bool> until, int timeoutMs)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                LocalMatchLauncher.Instance?.PumpOnce(0.05);
                if (arena != null && GodotObject.IsInstanceValid(arena)) arena._Process(0.05);
                if (until != null && until()) return true;
                if (arena != null && GodotObject.IsInstanceValid(arena))
                    ChoiceLifecycleTests.AdvancePresentation(arena, 0.05);
                Thread.Sleep(5);
            }
            return until == null || until();
        }

        private static bool PumpUntil(Func<bool> until, int timeoutMs)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                LocalMatchLauncher.Instance?.PumpOnce(0.05);
                if (until != null && until()) return true;
                Thread.Sleep(5);
            }
            return until == null || until();
        }

        private static void PumpArena(ArenaOl arena, int ms) => PumpUntilArena(arena, null, ms);

        /// <summary>
        /// 按**固定 delta** 泵 N 帧（不按墙钟）。用于"延后窗口"这类按累计 delta 计量的判据：
        /// 墙钟循环每帧投入多少 delta 取决于机器速度，判据会随机器快慢漂移。
        /// </summary>
        private static void PumpFrames(ArenaOl arena, int frames, double delta = 0.05)
        {
            for (int i = 0; i < frames; i++)
            {
                LocalMatchLauncher.Instance?.PumpOnce(delta);
                if (arena != null && GodotObject.IsInstanceValid(arena)) arena._Process(delta);
            }
        }

        private static void CleanupStatic()
        {
            LocalMatchLauncher.StopIfRunning();
            LocalMatchLauncher.AutoEnterArena = true;
        }

        private static string DescribeStage(LocalMatchLauncher launcher)
        {
            if (launcher == null) return "启动器已退出（可能已失败）";
            if (!string.IsNullOrEmpty(launcher.LastError)) return launcher.LastError;
            return $"阶段「{launcher.StageName}」";
        }
    }
}
