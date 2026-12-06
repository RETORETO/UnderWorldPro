using System.Collections.Generic;
using System.Linq;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    internal static class BtFixture
    {
        public static GameInitializer Game()
        {
            var g = JzWmFixture.Game(); TestGateway.Install(g, new AutoAnswerGateway());
            for (int pid = 1; pid <= 2; pid++)
                for (int i = 0; i < 8; i++)
                {
                    var t = JzWmFixture.Probe($"bt-asset-{pid}-{i}");
                    foreach (CardColor color in System.Enum.GetValues(typeof(CardColor))) t.Colors.Add(color);
                    var c = g.CardManager.CreateCardInstance(t, pid); g.ZoneManager.MoveToAsset(c, pid);
                }
            Action(g); return g;
        }
        public static void Action(GameInitializer g)
        { g.TurnManager.FirstPlayerId = 1; g.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst; g.TurnManager.PriorityPlayerId = 1; }
        public static CardInstance Hand(GameInitializer g, string uid, int pid = 1)
        {
            var c = g.CardManager.CreateCardInstance(JzWmFixture.Load(uid.Substring(0, 2), uid), pid);
            g.ZoneManager.MoveToHand(c, pid); return c;
        }
        public static CardInstance Grave(GameInitializer g, PlayerCardData t)
        { var c = g.CardManager.CreateCardInstance(t, 1); g.ZoneManager.MoveToGraveyard(c, 1); return c; }
        public static EffectData Effect(CardInstance c, string id)
            => c.PlayerTemplate.EffectDataList.First(e => e.EffectId == id);
        public static void Response(GameInitializer g, string uid, CardInstance target)
        {
            var response = Hand(g, uid, 2); g.TurnManager.PriorityPlayerId = 2;
            Assert.IsFalse(g.TurnManager.IsAtomicLocked, "只在正常入栈后响应，不新增原子锁内窗口");
            Assert.IsTrue(g.PlayerActionService.PlayCard(2, response.UID, null, target.UID), "真实响应牌应能打出：" + uid);
        }
        public static void AssertStacked(GameInitializer g, CardInstance c)
            => Assert.IsTrue(g.StackManager.Entries.Any(e => e.SourceCardUid == c.UID), "必须经过生产入栈入口");
    }

    // T02只保留复现，不修效果代码、不挂KnownDefect以隐藏失败。
    public class BtSourceLockReproTests : TestRunner
    {
        private static void Blood(bool changed)
        {
            var g = BtFixture.Game();
            var host = JzWmFixture.Field(g, JzWmFixture.Probe("bt-vampire", "吸血鬼"));
            var source = JzWmFixture.Field(g, JzWmFixture.Load("JC", "JC028_xianxuenupu"));
            Assert.IsTrue(g.EffectEngine.ActivateAbility(source, BtFixture.Effect(source, "JC028_A_ReturnAsBloodAttachment"), host), "发动并牺牲来源");
            BtFixture.AssertStacked(g, source);
            Assert.AreEqual(CardZone.Graveyard, source.CurrentZone, "牺牲代价在入栈前支付");
            if (changed) BtFixture.Response(g, "XQ049_zangli", source);
            JzWmFixture.Settle(g);
            Assert.AreEqual(changed ? CardZone.Deck : CardZone.AttachedZone, source.CurrentZone, "来源变版不得从新区域回场；未变版正常结附");
        }
        public void TestJC028_牺牲后被葬礼移走不再回场() => Blood(true);
        public void TestJC028_来源不变版正常成功() => Blood(false);

        private static void Discarded(bool changed)
        {
            var g = BtFixture.Game(); var source = BtFixture.Hand(g, "XQ010_xiewukexing");
            g.TurnManager.DiscardCards(1, new List<CardInstance> { source }, causePlayerId: 2, byEffect: true);
            BtFixture.AssertStacked(g, source);
            if (changed) BtFixture.Response(g, "XQ049_zangli", source);
            JzWmFixture.Settle(g);
            Assert.AreEqual(changed ? CardZone.Deck : CardZone.AreaZone, source.CurrentZone, "旧弃牌触发不能处理已变版来源");
            if (!changed) Assert.AreEqual(JzWmFixture.Area(g), source.ZoneDetailId, "正常进入地区一");
        }
        [Scenario("SCN-XQ010-ADMISSION-05931FBD51")]
        public void TestXQ010_弃牌触发后被移出墓地不再进场() => Discarded(true);
        [Scenario("SCN-XQ010-ADMISSION-5D4CA10616")]
        public void TestXQ010_来源不变版正常成功() => Discarded(false);

        private static void Asset(bool changed)
        {
            var g = BtFixture.Game(); var source = JzWmFixture.Field(g, JzWmFixture.Load("XQ", "XQ023_jinshendebanshiyuan"));
            var target = g.ZoneManager.GetZoneCards(CardZone.AssetZone, 1)[0];
            Assert.IsTrue(g.EffectEngine.ActivateAbility(source, BtFixture.Effect(source, "XQ023_1_BounceFriendlyAssetThenBecomeAsset"), target), "真实能力入栈");
            BtFixture.AssertStacked(g, source);
            if (changed) BtFixture.Response(g, "JC091_mousha", source);
            JzWmFixture.Settle(g);
            Assert.AreEqual(changed ? CardZone.Graveyard : CardZone.AssetZone, source.CurrentZone, "旧能力不能把死亡的新身份拉进资产区");
            Assert.AreEqual(CardZone.Hand, target.CurrentZone,
                "与本卡身份无关的『资产回手』照常执行（**不把单个来源动作失败扩大为整条取消**）");
        }
        [Scenario("SCN-XQ023-ADMISSION-CB9B01FAFF")]
        public void TestXQ023_入栈后死亡不转为资产() => Asset(true);
        [Scenario("SCN-XQ023-ADMISSION-9EA6432408")]
        public void TestXQ023_来源不变版正常成功() => Asset(false);

        private static void Bone(bool changed)
        {
            var g = BtFixture.Game();
            var source = BtFixture.Grave(g, JzWmFixture.Load("XQ", "XQ035_baigupuren"));
            var fodder = BtFixture.Grave(g, JzWmFixture.Probe("bt-bone-fodder"));
            Assert.IsTrue(g.EffectEngine.ActivateAbility(source, BtFixture.Effect(source, "XQ035_2_GraveyardActionSealThenReturn"), null,
                -1, null, null, null, null, new List<string> { fodder.UID }), "真实墓地能力支付后入栈");
            BtFixture.AssertStacked(g, source);
            Assert.AreEqual(CardZone.SealedZone, fodder.CurrentZone, "封印代价已支付");
            if (changed) BtFixture.Response(g, "XQ049_zangli", source);
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.SealedZone, fodder.CurrentZone, "已付代价不退");
            Assert.AreEqual(changed ? CardZone.Deck : CardZone.AreaZone, source.CurrentZone, "变版后不得从牌库复活");
            if (!changed) { Assert.IsTrue(source.IsTapped, "正常回场横置"); Assert.AreEqual(JzWmFixture.Area(g), source.ZoneDetailId, "地区一"); }
        }
        [Scenario("SCN-XQ035-ADMISSION-B6F3E758B5")]
        public void TestXQ035_墓地行动后被葬礼移走不再复活() => Bone(true);
        [Scenario("SCN-XQ035-ADMISSION-A2070FB7EE")]
        public void TestXQ035_来源不变版正常成功() => Bone(false);

        // ==================== 挂起-续算不丢版本（文档 P03 验收项） ====================

        /// <summary>手动应答网关：在**回包之前**执行钩子（用来模拟"挂起期间来源变版"）。</summary>
        private sealed class AskBranchGateway : Script.Net.IInputGateway
        {
            private readonly AutoAnswerGateway _inner = new AutoAnswerGateway();
            public System.Action<Script.Net.ChoiceRequest> BeforeAnswer;

            public System.Threading.Tasks.Task<Script.Net.ChoiceResult> RequestChoice(
                int playerId, Script.Net.ChoiceRequest req)
            {
                BeforeAnswer?.Invoke(req);
                return _inner.RequestChoice(playerId, req);
            }
        }

        /// <summary>
        /// 【P03·2026-11-13】挂起-续算必须**带回**入栈时记录的来源版本号（`PendingResolve.SourceVersionId`）。
        ///
        /// 判据：结算开始记快照 → `AskBranch` 挂起 → **挂起期间来源 `BumpVersion`** → 续算。
        ///  · 传回版本号 ⇒ 重入时快照重算为 false ⇒ 带 `RequireSourceVersionUnchanged` 的动作作废（抓 0 张）；
        ///  · 旧写法（重入不传、退化为 -1）⇒ 快照恒 true ⇒ 动作照做（抓 1 张）——这正是要挡住的"丢版本"。
        /// 对照一半保证门禁没有被写成"一律作废"（来源未变时照常执行）。
        /// </summary>
        public void TestP03_挂起续算不丢版本()
        {
            Assert.AreEqual(0, SuspendThenDraw(changeVersionWhileSuspended: true),
                "挂起期间来源变版 ⇒ 续算时该动作作废");
            Assert.AreEqual(1, SuspendThenDraw(changeVersionWhileSuspended: false),
                "来源未变 ⇒ 续算照常执行（门禁不得误杀）");
        }

        private static int SuspendThenDraw(bool changeVersionWhileSuspended)
        {
            var g = BtFixture.Game();
            for (int i = 0; i < 3; i++)
            {
                var d = g.CardManager.CreateCardInstance(JzWmFixture.Probe($"bt-suspend-deck-{i}"), 1);
                g.ZoneManager.MoveToDeckTop(d, 1);
            }
            var source = JzWmFixture.Field(g, JzWmFixture.Probe("bt-suspend-source"));
            var effect = new EffectData
            {
                EffectId = "bt_suspend_source_version",
                // 只看动作级门禁：不声明 `EffectData.RequireSourceVersionUnchanged`（那是整条取消，另一条路）。
                // `BranchPredicate` 必须非空：`Predicate=="Always"` 且分支谓词为空时，
                // `ResolveEffectCore` 整段跳过（不进入 `AskBranch` 询问），本条就验不到挂起通道。
                Condition = new EffectCondition
                {
                    AskBranch = true,
                    AskPrompt = "是否执行主分支？",
                    BranchPredicate = "Always",
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Draw,
                        Args = new Array<string> { "1" },
                        RequireSourceVersionUnchanged = true,
                    },
                },
            };
            var gateway = TestGateway.InstallAny(g, new AskBranchGateway());
            bool suspended = false;
            gateway.BeforeAnswer = req =>
            {
                if (suspended || req?.RequestKind != Script.Net.ChoiceRequest.Kind.SelectEffectMode) return;
                suspended = true;
                if (changeVersionWhileSuspended) source.BumpVersion();   // 挂起期间"换了身份"
            };
            int before = g.TurnManager.GetHandOf(1).Count;
            g.EffectEngine.ResolveEffect(effect, source, null, "", -1, -1, -1, null, -1, -1, source.VersionId);
            JzWmFixture.Settle(g);
            Assert.IsTrue(suspended, "应经『分支询问』挂起-续算通道（否则本条验不到版本透传）");
            return g.TurnManager.GetHandOf(1).Count - before;
        }
    }
}
