using System.Collections.Generic;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【2026-11-22·用户报障】出牌拒绝的两条体验缺陷：
    ///  ① 「出牌被拒只弹一句总话术」⇒ 现在 `PlayCard` 每处拒绝都写下可读原因（`LastPlayDenyReason`），
    ///     经 `IntentResult.Error` 原样展示给玩家；
    ///  ② 「没有行动权 / 门禁不满足 / 忠诚不足时，仍先让玩家选分支、付费用、选目标」⇒ 入口先过
    ///     `CheckPlayCardGate`（顺序：**行动权 → 门禁 → 忠诚**），服务端在任何选择请求下发之前拒绝。
    ///
    /// 本套件锁定 6 组（均为**行为可观测**的判据，不是文案硬编码）：
    ///  · 拒绝分类与优先级：行动权 &gt; 门禁 &gt; 忠诚；
    ///  · 原因具体：包含"行动权 / 行动步骤 / 忠诚＋差多少"，且**不含**旧总话术的关键词；
    ///  · `PlayCard` 与前置检查共用同一份判据（同一函数）；通过时不留陈旧原因；
    ///  · 客户端投影模式（`fullAuthority:false`）**不判忠诚**——客户端拿不到忠诚替代许可，
    ///    判了会误拦"有替代"的卡（CQ029），故这一层刻意交给服务端；
    ///  · 路由层：无行动权时**不登记**"打出前选择流程"（＝不会给玩家下发模式/多目标/额外费用选择窗）。
    /// </summary>
    public class PlayGateDiagnosticsTests : TestRunner
    {
        // ==================== 装配 ====================

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261122 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(2);
            return game;
        }

        private static PlayerCardData Probe(string uid, CardCategory category = CardCategory.Sorcery, int cost = 0)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = cost,
                CategoryFlag = category, Defense = category == CardCategory.Character ? 4 : -1,
            };
            tmpl._effectsInjected = true;   // 否则 CardEffectFactory.EnsureEffects 会清空注入的效果
            return tmpl;
        }

        private static CardInstance ToHand(GameInitializer game, PlayerCardData tmpl, int playerId)
        {
            var card = game.CardManager.CreateCardInstance(tmpl, playerId);
            game.ZoneManager.MoveToHand(card, playerId);
            return card;
        }

        /// <summary>把对局调成"玩家1 持有行动权、正在自己的先手行动步骤"（A 档卡可打出的正常局面）。</summary>
        private static void SetPlayer1ActionStep(GameInitializer game)
        {
            var tm = game.TurnManager;
            tm.FirstPlayerId = 1;
            tm.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;
            tm.PriorityPlayerId = 1;
        }

        /// <summary>给玩家放一张"有颜色忠诚需求"的手牌（无任何资产 ⇒ 精确匹配必然不足）。</summary>
        private static CardInstance LoyaltyHungryCard(GameInitializer game, int playerId, string uid,
            int need = 3, CardColor color = CardColor.Red)
        {
            var tmpl = Probe(uid);
            tmpl.ColorLoyaltyRequirements.Add(new ColorLoyaltyRequirement { Color = color, Amount = need });
            return ToHand(game, tmpl, playerId);
        }

        /// <summary>声明了"选择一项"（`Modes`）的事务卡探针：会被 `TryBeginModeCardPlayOnline` 接管。</summary>
        private static CardInstance ModeCard(GameInitializer game, int playerId, string uid)
        {
            var tmpl = Probe(uid);
            var effect = new EffectData
            {
                EffectId = uid + "_e",
                Timing = EffectTiming.OnSorceryCast,
                Target = new TargetSpec { NeedsSelection = false },
            };
            effect.Modes.Add(new EffectMode { Label = "分支甲" });
            effect.Modes.Add(new EffectMode { Label = "分支乙" });
            tmpl.EffectDataList.Add(effect);
            return ToHand(game, tmpl, playerId);
        }

        // ==================== ① 行动权：第一优先 + 原因具体 ====================

        [Scenario("SCN-PLAY-GATE-ATOMIC-AUTHORITY")]
        public void TestGate_原子锁只由权威入口拦普通打出且优先报行动权()
        {
            var game = NewGame();
            var tm = game.TurnManager;
            SetPlayer1ActionStep(game);
            var card = ToHand(game, Probe("PG_atomic"), 1);
            tm.BeginAtomicSection();
            try
            {
                Assert.IsFalse(tm.CheckPlayCardGate(2, card.UID, out _, out var stage));
                Assert.AreEqual(global::TurnManager.PlayDenyStage.ActionRight, stage);
                Assert.IsFalse(tm.CheckPlayCardGate(1, card.UID, out _, out stage));
                Assert.AreEqual(global::TurnManager.PlayDenyStage.Gate, stage);
                Assert.IsTrue(tm.CheckPlayCardGate(1, card.UID, out _, out _, fullAuthority: false));
                Assert.IsTrue(tm.PlayCard(1, card.UID, freePlay: true, asIfQuick: true));
                Assert.AreEqual(CardZone.Stack, card.CurrentZone);
            }
            finally { tm.ReleaseAtomicAndFlushTriggers(); }
        }

        [Scenario("SCN-WM086-ASSET-COST-BEFORE-TAP")]
        public void TestWM086_资产打出准备在服务端先验费用再横置()
        {
            var game = NewGame();
            TestGateway.Install(game);
            JzWmFixture.Field(game, JzWmFixture.Load("CQ", "CQ018_renqiuyu"), 1);
            JzWmFixture.Settle(game);
            SetPlayer1ActionStep(game);
            var source = game.CardManager.CreateCardInstance(JzWmFixture.Load("WM", "WM086_gekongyuwu"), 1);
            game.ZoneManager.MoveToAsset(source, 1);
            var gear = game.CardManager.CreateCardInstance(JzWmFixture.Load("CQ", "CQ015_yuantuabishuangjian"), 1);
            game.ZoneManager.MoveToGraveyard(gear, 1);
            var otherAsset = JzWmFixture.Asset(game, 1, CardColor.White);
            var router = new Script.Net.Godot.GodotIntentRouter(game.PlayerActionService, game.CardManager);
            var hub = new Script.Net.IntentHub(router);
            Script.Net.IntentResult Prepare()
            {
                var intent = Script.Net.PlayerIntent.Create(1, Script.Net.PlayerIntent.Kind.TapForMana,
                    source.UID, Script.Net.PlayerIntent.AssetPlayPreparation);
                return Script.Net.IntentSerializer.DeserializeResult(
                    hub.HandleIntent("p1", 1, Script.Net.IntentSerializer.SerializeIntent(intent)));
            }

            var loyaltyDenied = Prepare();
            Assert.IsFalse(loyaltyDenied.Success, "不足心灵忠诚不能提前横置");
            Assert.IsTrue(loyaltyDenied.Error?.Contains("忠诚") == true, loyaltyDenied.Error);
            Assert.IsFalse(source.IsTapped);
            Assert.AreEqual(0, game.PlayerManager.GetTemporaryMana(1));

            game.ZoneManager.MoveToHand(otherAsset, 1);
            JzWmFixture.Asset(game, 1, CardColor.White, MagicDomain.Mind);
            Assert.AreEqual(2, game.PlayerManager.GetAvailableMana(1));
            var view = LegalityProjection.Build(game.CardManager, game.PlayerManager, tm: game.TurnManager,
                zm: game.ZoneManager, viewerPlayerId: 1);
            Assert.IsTrue(view.AssetPlayUids.Contains(source.UID));
            Assert.IsTrue(view.AssetPlayBlockReasons.TryGetValue(source.UID, out var reason) && reason.Contains("费用"), reason);
            var denied = Prepare();
            Assert.IsFalse(denied.Success, "只有两张资产时不得为打出提前横置");
            Assert.IsTrue(denied.Error.Contains("费用"));
            Assert.IsFalse(source.IsTapped);
            Assert.AreEqual(0, game.PlayerManager.GetTemporaryMana(1));

            JzWmFixture.Asset(game, 1, CardColor.White);
            Assert.AreEqual(3, game.PlayerManager.GetAvailableMana(1));
            var accepted = Prepare();
            Assert.IsTrue(accepted.Success, accepted.Error);
            Assert.IsTrue(source.IsTapped);
            Assert.AreEqual(1, game.PlayerManager.GetTemporaryMana(1));
            Assert.IsTrue(router.PlayCard(1, source.UID, null, gear.UID, out var error), error);
            Assert.AreEqual(CardZone.Stack, source.CurrentZone);
            Assert.AreEqual(0, game.PlayerManager.GetTemporaryMana(1));
        }

        public void TestGate_没有行动权时给出行动权原因()
        {
            var game = NewGame();
            var tm = game.TurnManager;
            SetPlayer1ActionStep(game);
            tm.PriorityPlayerId = 2;                    // 行动权在对手
            var card = ToHand(game, Probe("PG_act1"), 1);

            bool ok = tm.CheckPlayCardGate(1, card.UID, out string reason, out var stage);

            Assert.IsFalse(ok, "没有行动权必须拒绝");
            Assert.AreEqual(global::TurnManager.PlayDenyStage.ActionRight, stage,
                "拒绝分类应是 ActionRight（供 UI/测试区分第一优先项）");
            Assert.IsTrue(reason != null && reason.Contains("行动权"),
                $"原因必须点明『行动权』，实际：{reason ?? "(null)"}");
        }

        public void TestGate_优先级_行动权高于忠诚()
        {
            var game = NewGame();
            var tm = game.TurnManager;
            SetPlayer1ActionStep(game);
            tm.PriorityPlayerId = 2;                                 // ① 无行动权
            var card = LoyaltyHungryCard(game, 1, "PG_pri1", need: 3); // ② 忠诚也不足

            tm.CheckPlayCardGate(1, card.UID, out string reason, out var stage);

            Assert.AreEqual(global::TurnManager.PlayDenyStage.ActionRight, stage,
                "同时不满足时，弹窗必须是『没有行动权』（用户裁定：优先弹出没有行动权）");
            Assert.IsFalse(reason.Contains("忠诚"), $"不得先报忠诚，实际：{reason}");
        }

        // ==================== ② 门禁：第二优先 + 原因具体 ====================

        public void TestGate_不在自己的行动步骤时给出步骤原因()
        {
            var game = NewGame();
            var tm = game.TurnManager;
            tm.FirstPlayerId = 1;
            tm.CurrentPhase = global::TurnManager.TurnPhase.ActionSecond;   // 后手步骤
            tm.PriorityPlayerId = 1;                                        // 优先权却在玩家1
            // 角色卡＝A 档：要求"自己的行动步骤"
            var card = ToHand(game, Probe("PG_step1", CardCategory.Character), 1);

            bool ok = tm.CheckPlayCardGate(1, card.UID, out string reason, out var stage);

            Assert.IsFalse(ok, "A 档卡在自己的行动步骤之外必须拒绝");
            Assert.AreEqual(global::TurnManager.PlayDenyStage.Gate, stage, "拒绝分类应是 Gate");
            Assert.IsTrue(reason != null && reason.Contains("行动步骤"),
                $"原因必须点明『行动步骤』，实际：{reason ?? "(null)"}");
            Assert.IsTrue(reason.Contains(global::TurnManager.GetPhaseDisplayName(
                    global::TurnManager.TurnPhase.ActionSecond)),
                $"原因应带上当前阶段名（唯一出口 GetPhaseDisplayName），实际：{reason}");
        }

        public void TestGate_优先级_门禁高于忠诚()
        {
            var game = NewGame();
            var tm = game.TurnManager;
            tm.FirstPlayerId = 1;
            tm.CurrentPhase = global::TurnManager.TurnPhase.ActionSecond;   // ① 步骤不对
            tm.PriorityPlayerId = 1;
            var card = LoyaltyHungryCard(game, 1, "PG_pri2", need: 3);      // ② 忠诚也不足（事务卡 A 档）

            tm.CheckPlayCardGate(1, card.UID, out string reason, out var stage);

            Assert.AreEqual(global::TurnManager.PlayDenyStage.Gate, stage,
                "门禁与忠诚同时不满足时，必须先报门禁（用户裁定：其次门禁）");
            Assert.IsFalse(reason.Contains("忠诚"), $"不得先报忠诚，实际：{reason}");
        }

        // ==================== ③ 忠诚：第三优先 + 差额可读 ====================

        public void TestGate_忠诚不足时给出缺少的颜色与差额()
        {
            var game = NewGame();
            var tm = game.TurnManager;
            SetPlayer1ActionStep(game);                                   // 行动权/步骤都正常
            var card = LoyaltyHungryCard(game, 1, "PG_loy1", need: 3, color: CardColor.Red);

            bool ok = tm.CheckPlayCardGate(1, card.UID, out string reason, out var stage);

            Assert.IsFalse(ok, "忠诚不足必须拒绝");
            Assert.AreEqual(global::TurnManager.PlayDenyStage.Loyalty, stage, "拒绝分类应是 Loyalty");
            Assert.IsTrue(reason.Contains("忠诚"), $"原因必须点明『忠诚』，实际：{reason}");
            Assert.IsTrue(reason.Contains(Script.Data.Cards.CouncilRestriction.ColorName(CardColor.Red)),
                $"原因应给出缺少的颜色中文名（唯一映射 CouncilRestriction.ColorName），实际：{reason}");
            Assert.IsTrue(reason.Contains("3"),
                $"原因应给出需求点数，实际：{reason}");
        }

        // ==================== ④ PlayCard 与前置检查同源 ====================

        public void TestPlayCard_失败原因是具体理由而非总话术()
        {
            var game = NewGame();
            var tm = game.TurnManager;
            SetPlayer1ActionStep(game);
            tm.PriorityPlayerId = 2;
            var card = ToHand(game, Probe("PG_pc1"), 1);

            Assert.IsFalse(tm.PlayCard(1, card.UID), "没有行动权时 PlayCard 必须失败");
            string deny = tm.LastPlayDenyReason;
            Assert.IsTrue(deny != null && deny.Contains("行动权"),
                $"PlayCard 必须落下具体原因（供 IntentResult.Error），实际：{deny ?? "(null)"}");
            Assert.IsFalse(deny.Contains("费用或目标不合法"),
                "不得再回旧版总话术（用户报障①）");
            Assert.AreEqual(global::TurnManager.PlayDenyStage.ActionRight, tm.LastPlayDenyStage,
                "分类与前置检查一致（同一份判据）");
        }

        public void TestGate_通过时不留下陈旧拒绝原因()
        {
            var game = NewGame();
            var tm = game.TurnManager;
            SetPlayer1ActionStep(game);
            var card = ToHand(game, Probe("PG_ok1"), 1);

            bool ok = tm.CheckPlayCardGate(1, card.UID, out string reason, out var stage);

            Assert.IsTrue(ok, "行动权/步骤/忠诚都满足时应通过");
            Assert.IsTrue(reason == null, "通过时不得给出原因");
            Assert.AreEqual(global::TurnManager.PlayDenyStage.None, stage, "通过时分类应为 None");
            Assert.IsTrue(tm.LastPlayDenyReason == null, "通过时必须清掉上一次的拒绝原因");
        }

        // ==================== ⑤ 客户端投影：不判忠诚（防误拦替代许可） ====================

        public void TestGate_客户端投影不判忠诚()
        {
            var game = NewGame();
            var tm = game.TurnManager;
            SetPlayer1ActionStep(game);
            var card = LoyaltyHungryCard(game, 1, "PG_client1", need: 3);

            Assert.IsFalse(tm.CheckPlayCardGate(1, card.UID, out _, out _),
                "前置：服务端权威模式判忠诚不足");
            Assert.IsTrue(tm.CheckPlayCardGate(1, card.UID, out _, out _, fullAuthority: false),
                "客户端投影模式**不得**以忠诚为由拦截：客户端拿不到忠诚替代许可（CQ029），"
                + "本地判会误拦『有替代』的卡；这一层由服务端入口检查兜住");
        }

        // ==================== ⑥ 路由层：拒绝发生在任何选择流程之前 ====================

        public void TestRouter_没有行动权时不会进入模式分支接管()
        {
            var game = NewGame();
            var tm = game.TurnManager;
            SetPlayer1ActionStep(game);
            tm.PriorityPlayerId = 2;
            tm.InputGateway = new NeverGateway();   // 让 TryBeginModeCardPlayOnline 具备接管条件
            var card = ModeCard(game, 1, "PG_route1");

            var router = new Script.Net.Godot.GodotIntentRouter(game.PlayerActionService, game.CardManager);
            bool ok = router.PlayCard(1, card.UID, null, null, out string error);

            // ★核心断言放在最前：顺序回归（把 `CheckPlayGate` 移到四条 `TryBegin*` 之后）会先在这里红，
            // 因为那时模式分支已接管并登记了"打出前选择流程"——正是用户报障的"先弹选分支窗"。
            Assert.IsFalse(game.PlayerActionService.IsPlayFlowPending(card.UID),
                "★核心：拒绝必须发生在『模式分支接管』之前 ⇒ 不得登记打出前选择流程，"
                + "否则玩家会先收到选分支窗（用户报障②）；"
                + "转红方式：把 `GodotIntentRouter.PlayCard` 里的 `CheckPlayGate` 调用移到四条 `TryBegin*` 之后。");
            Assert.IsFalse(ok, "没有行动权时路由层必须拒绝");
            Assert.IsTrue(error != null && error.Contains("行动权"),
                $"回给客户端的 Error 必须是具体原因，实际：{error ?? "(null)"}");
        }

        /// <summary>什么都不选的网关：只用于让 `HasGateway == true`（本用例不应真的下发请求）。</summary>
        private sealed class NeverGateway : Script.Net.IInputGateway
        {
            public System.Threading.Tasks.Task<Script.Net.ChoiceResult> RequestChoice(
                int playerId, Script.Net.ChoiceRequest req)
                => System.Threading.Tasks.Task.FromResult(new Script.Net.ChoiceResult());
        }
    }
}
