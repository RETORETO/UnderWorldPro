using System.Linq;
using Godot.Collections;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;
using Script.UI;

namespace Script.Tests
{
    public class JzWmPermissionAndValueTests : TestRunner
    {
        public void TestLegalityProjectionRefreshesPermissionsAndTargets()
        {
            var game = BtFixture.Game();
            try
            {
                var zone = game.ZoneManager;
                var source = JzWmFixture.Probe("projection-provider");
                source.EffectDataList.Add(new EffectData
                {
                    Timing = EffectTiming.Continuous, PlayPermissionZone = "资产区", PlayPermissionFilter = "子类别:梦魇"
                });
                var provider = JzWmFixture.Field(game, source);
                var asset = game.CardManager.CreateCardInstance(JzWmFixture.Probe("test-asset", "梦魇"), 1);
                zone.MoveToAsset(asset, 1);
                var radio = BtFixture.Hand(game, "WM095_wuyediantai");
                var dream = BtFixture.Hand(game, "XQ041_qidizhimeng");
                var phase = JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM004_xiangweizhuanhuashi"));
                GameViewSnap Build(int seat) => LegalityProjection.Build(game.CardManager,
                    game.PlayerManager, game.TurnManager, zone, seat, game.PlayerActionService);
                var view = Build(1);
                Assert.IsTrue(view.AssetPlayUids.Contains(asset.UID));
                Assert.IsFalse(Build(2).AssetPlayUids.Contains(asset.UID));
                var target = CouncilMarks.GetCouncil(zone, 1);
                Assert.IsTrue(view.PlayTargets.Single(p => p.SourceUid == radio.UID).TargetUids.Contains(target.UID));
                Assert.AreEqual(0, view.PlayTargets.Single(p => p.SourceUid == dream.UID).TargetUids.Count);
                foreach (int seat in new[] { 1, 2 })
                {
                    game.TurnManager.PriorityPlayerId = seat;
                    Assert.AreEqual(ActivateEligibility.CanActivate(phase, game.TurnManager, game.PlayerManager,
                        game.CardManager, 1), Build(1).ActivatableUids.Contains(phase.UID));
                }
                zone.MoveToGraveyard(provider, 1);
                Assert.IsFalse(game.EffectEngine.HasPlaySourcePermission(asset, 1));
                Assert.IsFalse(Build(1).AssetPlayUids.Contains(asset.UID));
            }
            finally { game.Free(); }
        }

        [Scenario("SCN-WM093-WIRING-D2087BFF98")]
        [Scenario("SCN-WM093-BOUNDARY-D2087BFF98")]
        public void TestWM093_每位玩家按自己的秘社标志派遣减费或禁止()
        {
            var g = JzWmFixture.Game();
            var source = g.CardManager.CreateCardInstance(JzWmFixture.Load("WM", "WM093_weimuzhihou"), 1);
            g.ZoneManager.AttachAndRegister(source, g.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0]);
            CouncilMarks.Add(g.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0], g.CardManager, CouncilMarks.Secret, 2);
            CouncilMarks.Add(g.ZoneManager.GetZoneCards(CardZone.CouncilZone, 2)[0], g.CardManager, CouncilMarks.Exposed, 2);
            Assert.AreEqual(-1, g.EffectEngine.DeployCovertExtraCost(1, JzWmFixture.Area(g)), "本方隐秘2使基础1变0");
            Assert.IsTrue(g.EffectEngine.IsDeployCovertBlocked(2), "敌方自己的暴露2封敌方");
            Assert.IsFalse(g.EffectEngine.IsDeployCovertBlocked(1), "不把来源控制者一起封住");
            var role = g.CardManager.CreateCardInstance(JzWmFixture.Probe("deploy"), 1); g.ZoneManager.MoveToHand(role, 1);
            g.TurnManager.PriorityPlayerId = 1; g.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            Assert.IsTrue(g.TurnManager.DeployCovert(1, role.UID, JzWmFixture.Area(g)), "没有资产也能实际支付0费用派遣");
            g.ZoneManager.MoveToHand(source, 1);
            Assert.AreEqual(0, g.EffectEngine.DeployCovertExtraCost(1, JzWmFixture.Area(g)), "来源离场撤销减费");
            Assert.IsFalse(g.EffectEngine.IsDeployCovertBlocked(2), "来源离场撤销禁令");
        }

        public void TestJZ063_WM086_显式封印自身及资产区许可不扩大其他来源()
        {
            var g = JzWmFixture.Game(); var t = JzWmFixture.Probe("sealed-self");
            t.EffectDataList.Add(new EffectData { Timing = EffectTiming.Continuous, Scope = ZoneScope.SealedZone,
                PlayPermissionZone = "封印区", PlayPermissionSelfOnly = true });
            var self = g.CardManager.CreateCardInstance(t, 1); g.ZoneManager.MoveToHand(self, 1);
            var host = JzWmFixture.Field(g, JzWmFixture.Probe("host")); g.TurnManager.SealCard(self, host);
            Assert.IsTrue(g.EffectEngine.HasPlaySourcePermission(self, 1), "封印区的显式自许可生效");
            var other = g.CardManager.CreateCardInstance(JzWmFixture.Probe("other"), 1); g.ZoneManager.MoveToHand(other, 1); g.TurnManager.SealCard(other, host);
            Assert.IsFalse(g.EffectEngine.HasPlaySourcePermission(other, 1), "自身许可不授权其他封印牌");
            var providerData = JzWmFixture.Probe("asset-provider"); providerData.EffectDataList.Add(new EffectData
                { Timing = EffectTiming.Continuous, PlayPermissionZone = "资产区", PlayPermissionFilter = "类别:角色;子类别:梦魇" });
            JzWmFixture.Field(g, providerData);
            var asset = g.CardManager.CreateCardInstance(JzWmFixture.Probe("nightmare", "梦魇"), 1); g.ZoneManager.MoveToAsset(asset, 1);
            Assert.IsTrue(g.EffectEngine.HasPlaySourcePermission(asset, 1), "授权匹配资产牌");
            Assert.IsFalse(g.EffectEngine.HasPlaySourcePermission(asset, 2), "不允许对手打出本方资产");
        }

        private static EffectData Action(EffectAction a) => new EffectData
        { Timing = EffectTiming.OnSorceryCast, Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
          Actions = new Array<EffectAction> { a } };

        public void TestWM073_同一群体各自图标加一而非共用X()
        {
            var g = JzWmFixture.Game(); var t = JzWmFixture.Probe("seer"); t.Investigation = 2;
            var a = JzWmFixture.Field(g, t); var u = JzWmFixture.Probe("seer2"); u.FirstStrikeInvestigation = 4;
            var b = JzWmFixture.Field(g, u, 2);
            var e = Action(new EffectAction { Verb = ActionVerb.DealDamage,
                PerTargetValueExpr = "加算:1:计数:图标:黑眼,白眼:目标", Args = new Array<string> { "$X", "创伤" } });
            e.Target = new TargetSpec { Kind = TargetKind.Character, MassMode = MassMode.AllInArea, NeedsSelection = false, CanTargetSelf = true };
            g.EffectEngine.ResolveEffect(e, a, null, a.ZoneDetailId);
            Assert.AreEqual(3, a.Trauma, "第一目标2+1");
            Assert.AreEqual(5, b.Trauma, "第二目标4+1，不能复用第一目标的3");
        }
        [Scenario("SCN-WM025-BOUNDARY-1EA2A80A19")]
        public void TestWM025_持续动态减费按通道阵营类别实时变化()
        {
            var g = JzWmFixture.Game();
            var source = JzWmFixture.Field(g, JzWmFixture.Load("WM", "WM025_angelamanniu"));
            var card = JzWmFixture.Field(g, JzWmFixture.Probe("vampire", "吸血鬼"));
            var human = JzWmFixture.Field(g, JzWmFixture.Probe("human", "人类"));
            Assert.AreEqual(0, g.EffectEngine.GetCostModification(1, card, "", "", "现身"), "无隐秘时无减费");
            CouncilMarks.Add(g.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0], g.CardManager, CouncilMarks.Secret, 2);
            Assert.AreEqual(2, g.EffectEngine.GetCostModification(1, card, "", "", "现身"), "两枚隐秘减2");
            Assert.AreEqual(0, g.EffectEngine.GetCostModification(1, card, "", "", "打出"), "不串打出通道");
            Assert.AreEqual(0, g.EffectEngine.GetCostModification(2, card, "", "", "现身"), "不惠及敌方");
            Assert.AreEqual(0, g.EffectEngine.GetCostModification(1, human, "", "", "现身"), "不惠及非吸血鬼");
            g.ZoneManager.MoveToHand(source, 1);
            Assert.AreEqual(0, g.EffectEngine.GetCostModification(1, card, "", "", "现身"), "离场撤销动态减费");
        }
        [Scenario("SCN-WM025-PAID-REVEAL-AND-PLAY-CHANNELS")]
        public void TestWM025_实际现身只减本方吸血鬼费用且正常打出不减()
        {
            foreach (var (seat, isVampire, isReveal, secret, expectedCost) in new[]
                { (1, true, true, 2, 2), (1, true, true, 0, 4), (1, false, true, 2, 4),
                  (2, true, true, 2, 4), (1, true, false, 2, 4) })
            {
                var game = JzWmFixture.Game();
                TestGateway.Install(game, new AutoAnswerGateway());
                JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM025_angelamanniu"));
                if (secret > 0) CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, secret);
                var template = JzWmFixture.Probe("wm025_pay_probe", isVampire ? "吸血鬼" : "人类");
                template.Cost = 4;
                var card = game.CardManager.CreateCardInstance(template, seat);
                var area = JzWmFixture.Area(game);
                BtFixture.Action(game);
                game.TurnManager.PriorityPlayerId = seat;
                int before = game.PlayerManager.GetAvailableMana(seat);
                game.PlayerManager.GrantTemporaryMana(seat, System.Math.Max(0, expectedCost - before));
                before = game.PlayerManager.GetAvailableMana(seat);

                if (isReveal)
                {
                    card.SetCovert(true);
                    game.ZoneManager.MoveToArea(card, area, seat);
                    Assert.IsTrue(game.PlayerActionService.RevealCovert(seat, card.UID));
                }
                else
                {
                    game.ZoneManager.MoveToHand(card, seat);
                    Assert.IsTrue(game.PlayerActionService.PlayCard(seat, card.UID, area, null));
                }

                BtFixture.AssertStacked(game, card);
                Assert.AreEqual(before - expectedCost, game.PlayerManager.GetAvailableMana(seat), "实际支付的费用");
                JzWmFixture.Settle(game);
                Assert.AreEqual(CardZone.AreaZone, card.CurrentZone);
                Assert.IsFalse(card.IsCovert);
                Assert.AreEqual(secret, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Secret), "减费不移除标志");
                Assert.IsFalse(game.TurnManager.IsAtomicLocked);
            }
        }

        public void TestJZ052_仅本方手牌角色被禁而墓地许可按领域筛选()
        {
            var g = JzWmFixture.Game(); var provider = JzWmFixture.Field(g, JzWmFixture.Load("JZ", "JZ052_daweiqiermaihamude"));
            var t = JzWmFixture.Probe("dead"); t.MagicDomains.Add(MagicDomain.Death);
            var card = g.CardManager.CreateCardInstance(t, 1); g.ZoneManager.MoveToHand(card, 1);
            Assert.IsTrue(g.EffectEngine.IsOwnHandCharacterPlayBlocked(card, 1), "只封自己从手牌正面打出");
            Assert.IsFalse(g.EffectEngine.IsOwnHandCharacterPlayBlocked(card, 2), "敌方不受禁令");
            g.ZoneManager.MoveToGraveyard(card, 1);
            Assert.IsTrue(g.EffectEngine.HasPlaySourcePermission(card, 1), "本方死领域墓地角色获许可");
            var other = g.CardManager.CreateCardInstance(JzWmFixture.Probe("other"), 1); g.ZoneManager.MoveToGraveyard(other, 1);
            Assert.IsFalse(g.EffectEngine.HasPlaySourcePermission(other, 1), "非死领域不获许可");
            g.ZoneManager.MoveToHand(provider, 1);
            Assert.IsFalse(g.EffectEngine.HasPlaySourcePermission(card, 1), "来源离场许可消失");
        }
        [Scenario("SCN-WM065-WIRING-801AAE7FA3")]
        [Scenario("SCN-WM065-BOUNDARY-801AAE7FA3")]
        public void TestWM065_调查反转按较少方数量奖励且回合末失效()
        {
            var g = JzWmFixture.Game(); string area = JzWmFixture.Area(g);
            var t = JzWmFixture.Probe("high"); t.Investigation = 7;
            var u = JzWmFixture.Probe("low"); u.Investigation = 2;
            JzWmFixture.Field(g, t); JzWmFixture.Field(g, u, 2);
            var compute = typeof(CombatManager).GetMethod("ComputeResult", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var before = ((int, int))compute.Invoke(g.CombatManager, new object[] { area, CombatManager.CombatType.Investigation });
            Assert.AreEqual((1, 5), before, "原对抗保持高者胜差值5");
            var source = g.CardManager.CreateCardInstance(JzWmFixture.Load("WM", "WM065_guibianjia"), 1);
            source.SetCovert(true);
            g.ZoneManager.MoveToArea(source, area, 1);
            Assert.IsFalse(g.EffectEngine.IsInvestigationInverted(area), "仅以暗藏状态进场不触发");
            g.CardManager.RevealCard(source);
            JzWmFixture.Settle(g);
            var after = ((int, int))compute.Invoke(g.CombatManager, new object[] { area, CombatManager.CombatType.Investigation });
            Assert.AreEqual((2, 2), after, "低者胜，奖励按低方2而非差5");
            Assert.IsFalse(g.EffectEngine.IsInvestigationInverted(JzWmFixture.Area(g, 1)), "不反转另一个地区");
            g.EffectEngine.ExpireTurnEndEffects(g.EffectEngine.CurrentTurn);
            Assert.IsFalse(g.EffectEngine.IsInvestigationInverted(area), "回合末还原");
        }
        public void TestJZ073_地区屏障禁止直到回合末()
        {
            var g = JzWmFixture.Game(); var source = JzWmFixture.Field(g, JzWmFixture.Probe("source"));
            var enemy = JzWmFixture.Field(g, JzWmFixture.Probe("guard"), 2); enemy.SetGuard(true);
            g.EffectEngine.ResolveEffect(Action(new EffectAction { Verb = ActionVerb.DenyKeywordUntilTurnEnd,
                Args = new Array<string> { "屏障", "本地区" } }), source, null, source.ZoneDetailId);
            Assert.IsFalse(TargetValidity.IsBarrierBlocking(enemy, 1), "期限内被禁止");
            g.EffectEngine.ExpireTurnEndEffects(g.EffectEngine.CurrentTurn);
            Assert.IsTrue(TargetValidity.IsBarrierBlocking(enemy, 1), "到期恢复已有屏障");
        }
        [Scenario("SCN-WM076-WIRING-755D3564A0")]
        [Scenario("SCN-WM076-BOUNDARY-755D3564A0")]
        [Scenario("SCN-WM076-WIRING-77A63C4CD1")]
        [Scenario("SCN-WM076-BOUNDARY-77A63C4CD1")]
        [Scenario("SCN-R187-INSPECT")]
        public void TestWM076_许可投影和撤销且秘密计划仍可被选择()
        {
            var g = JzWmFixture.Game();
            var gateway = TestGateway.InstallAny(g, new PendingGateway { SuspendPlayer = true });
            var source = JzWmFixture.Field(g, JzWmFixture.Load("WM", "WM076_wodi"), 2);
            var request = gateway.PendingRequestAt(0);
            Assert.IsNotNull(request, "进场经实际目标玩家窗口");
            Assert.AreEqual(ChoiceRequest.Kind.SelectPlayer, request.RequestKind);
            Assert.AreEqual(2, request.PlayerId);
            Assert.IsTrue(request.OptionPlayerIds.SequenceEqual(new[] { 1 }), "只允许目标敌方");
            gateway.AnswerPlayerAt(0, 1);
            JzWmFixture.Settle(g);
            Assert.AreEqual(1, source.EffectiveControllerId, "真实卧底进场能力将控制权交给目标敌方");
            var plan = g.CardManager.CreateCardInstance(JzWmFixture.Load("WM", "WM092_jihuashenmixueyanjiu"), 1);
            g.ZoneManager.AttachAndRegister(plan, g.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0]);
            plan.IsPlanFaceDown = true;
            var real = global::ZoneManager.ProjectCard(plan, CardZone.AttachedZone, -1);
            Assert.AreEqual(2, real.InspectionViewerId, "仅授权对手");
            Assert.IsFalse(SnapshotFilter.IsHiddenFor(real, 2), "授权后可拿检视面，常态仍由卡背规则渲染");
            Assert.IsTrue(CovertInspectRule.CanViewerSeeCardFace(plan, 2, g.CardManager), "授权可悬浮");
            var local = JzWmFixture.Field(g, JzWmFixture.Probe("local_covert"));
            var distant = JzWmFixture.Field(g, JzWmFixture.Probe("distant_covert"), 1, 1);
            var child = g.CardManager.CreateCardInstance(JzWmFixture.Load("JZ", "JZ072_daoheshenshetongzi"), 1);
            g.ZoneManager.AttachAndRegister(child, null, local.ZoneDetailId);
            local.SetCovert(true);
            distant.SetCovert(true);
            child.SetCovert(true);
            Assert.AreEqual(2, child.AuthorizedInspectionViewer);
            Assert.AreEqual(child.PlayerTemplate.UID, g.BuildSnapshotFor(2).Zones.Single(c => c.Uid == child.UID).TemplateUid);
            Assert.IsTrue(g.PlayerActionService.InspectByHover(2, child.UID), "卧底同区的地区附属潜伏后也可检视");
            Assert.IsTrue(g.PlayerActionService.InspectByHover(2, local.UID), "本地区暗藏者可经实际悬浮入口检视");
            Assert.IsFalse(g.PlayerActionService.InspectByHover(2, distant.UID), "异区暗藏者无授权");
            Assert.IsTrue(g.PlayerActionService.InspectByHover(2, plan.UID), "秘密计划经实际悬浮入口检视");
            g.ZoneManager.MoveToHand(source, 1);
            real = global::ZoneManager.ProjectCard(plan, CardZone.AttachedZone, -1);
            Assert.IsTrue(SnapshotFilter.IsHiddenFor(real, 2), "撤销后恢复隔离");
            Assert.IsFalse(g.PlayerActionService.InspectByHover(2, local.UID), "来源离场后撤销授权");
            Assert.IsFalse(g.PlayerActionService.InspectByHover(2, child.UID));
            Assert.IsTrue(g.BuildSnapshotFor(2).Zones.Single(c => c.Uid == child.UID).IsHidden);
            var hidden = SnapshotFilter.MakeHiddenRef(real, 0);
            Assert.AreEqual(plan.UID, g.CardManager.ResolvePublicTargetUid(hidden.Uid), "公开计划占位可作为目标，不暴露身份");
            Assert.IsTrue(hidden.IsHidden && string.IsNullOrEmpty(hidden.TemplateUid), "可选中不等于检视授权");
        }
        public void TestWM092_悬浮检视意图复检授权且同次悬浮只报一次()
        {
            var g = JzWmFixture.Game(); var t = JzWmFixture.Probe("undercover");
            t.EffectDataList.Add(new EffectData { Timing = EffectTiming.Continuous, AllowOpponentInspectOwnPlansAndLocalCovert = true });
            var source = JzWmFixture.Field(g, t); var card = JzWmFixture.Field(g, JzWmFixture.Probe("covert")); card.SetCovert(true);
            Assert.IsTrue(g.PlayerActionService.InspectByHover(2, card.UID), "有权限且无需行动权");
            Assert.IsFalse(g.PlayerActionService.InspectByHover(1, card.UID), "自己的悬浮不算敌方检视");
            g.ZoneManager.MoveToHand(source, 1);
            Assert.IsFalse(g.PlayerActionService.InspectByHover(2, card.UID), "撤销权限后拒绝旧客户端请求");
            int calls = 0; var owner = new object(); CardPreviewBus.ViewerPlayerId = 2;
            CardPreviewBus.AuthorizedHover = _ => calls++;
            try
            {
                CardPreviewBus.ReportAuthorizedHover(owner, card); CardPreviewBus.ReportAuthorizedHover(owner, card);
                Assert.AreEqual(1, calls, "同一悬浮重复刷新不重复报");
                CardPreviewBus.EndInspectionHover(owner); CardPreviewBus.ReportAuthorizedHover(owner, card);
                Assert.AreEqual(2, calls, "重新移入才是新一次检视");
            }
            finally { CardPreviewBus.EndInspectionHover(owner); CardPreviewBus.AuthorizedHover = null; CardPreviewBus.ViewerPlayerId = 0; }
        }
    }
}
