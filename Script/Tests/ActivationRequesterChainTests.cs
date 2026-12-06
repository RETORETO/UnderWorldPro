using System.Collections.Generic;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;

namespace Script.Tests
{
    /// <summary>
    /// 【2026-11-17·R01＋用户实报 1】激活意图的**请求者身份链**，以及"可发动高亮"的**按座位**语义。
    ///
    /// <para>用户实报（单人模式）：</para>
    /// <list type="number">
    ///   <item>F1/F2 切视角后不更新 XQ022 的高亮；</item>
    ///   <item>P2 **没有行动权**时，从 P2 视角双击 XQ022 会**直接跳到 P1 视角**。</item>
    /// </list>
    ///
    /// <para>两条同源（第三轮报告 R01）："谁在发动"被服务端用 `PriorityPlayerId` 顶替，而不是
    /// 沿意图链传递的**已认证请求者**。后果有两层：</para>
    /// <list type="bullet">
    ///   <item>投影（`LegalityProjection`）按查看者逐份生成，但可发动判定恒按"优先权玩家"算 ⇒
    ///     优先权在 P1 时，P2 那份投影也把 P1 的 XQ022 标成可发动 ⇒ P2 视角亮绿框却按不动；</item>
    ///   <item>P2 真按下去时，服务端把模式窗发给 P1（`PlayerActionService` 取 `PriorityPlayerId`）；
    ///     客户端热座又会"把视角切到答者"⇒ 画面跳到 P1（`ArenaOl.OnClientChoiceRequest`）。</item>
    /// </list>
    ///
    /// <para>本套件钉住四件事：① 非优先权座位的激活意图**在路由层被拒**（不发任何决策窗、不扣费、
    /// 不入堆叠）；② 正对照——优先权座位自己发起时，模式窗发给**它本人**、由**它**付费；
    /// ③ 投影的可发动清单**随查看者变化**；④ 普通卡仍然"只能由控制者发动"（不是只堵双向发动）。</para>
    /// </summary>
    public class ActivationRequesterChainTests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/XQ/";
        private const string Xq022 = "XQ022_zhouyiyuanbeilunxiensi";
        private const string Ability = "XQ022_2_TapOrUntapSelfBothSides";

        // ==================== 夹具 ====================

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261117 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(2);
            return game;
        }

        private static PlayerCardData Load(string uid)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(Dir + uid + ".tres");
            Assert.IsNotNull(tmpl, $"{uid} 的 .tres 应可加载");
            CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static PlayerCardData Probe(string uid, CardCategory cat = CardCategory.Character)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = "探针_" + uid,
                Cost = 1,
                CategoryFlag = cat,
                Defense = 3,
            };
            t._effectsInjected = true;
            return t;
        }

        private static CardInstance OnField(GameInitializer game, PlayerCardData tpl, int pid, string area)
        {
            var c = game.CardManager.CreateCardInstance(tpl, pid);
            game.ZoneManager.MoveToArea(c, area, pid);
            return c;
        }

        private static void Priority(TurnManager tm, int pid)
        {
            tm.FirstPlayerId = pid;
            tm.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;
            tm.PriorityPlayerId = pid;
        }

        /// <summary>把一条激活意图经**真实** `IntentHub`（含会话座位校验）送进真实路由。</summary>
        private static IntentResult Send(IntentHub hub, int sessionSeat, int declaredPlayerId,
            string sourceUid, string effectId, string targetUid)
        {
            var intent = PlayerIntent.Create(declaredPlayerId, PlayerIntent.Kind.ActivateAbility,
                sourceUid, effectId, targetUid);
            string json = IntentSerializer.SerializeIntent(intent);
            return IntentSerializer.DeserializeResult(
                hub.HandleIntent($"session-{sessionSeat}", sessionSeat, json));
        }

        private static IntentHub NewHub(GameInitializer game)
            => new IntentHub(new Script.Net.Godot.GodotIntentRouter(game.PlayerActionService,
                game.CardManager, null));

        public void Test快速能力_后手发动后先手可响应且双方重新让过()
        {
            var game = NewGame();
            var tm = game.TurnManager;
            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var template = Probe("T_quick_priority");
            var ability = new EffectData
            {
                EffectId = "T_quick_priority_tap",
                Timing = EffectTiming.CharacterActivated,
                ActivateWindow = "快速",
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Godot.Collections.Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Tap, Args = new Godot.Collections.Array<string> { "自身" } },
                },
            };
            template.EffectDataList.Add(ability);
            var first = OnField(game, template, 1, area);
            var second = OnField(game, template, 2, area);
            var hub = NewHub(game);
            Priority(tm, 1);
            Assert.IsTrue(game.StackManager.IsEmpty, "前置：堆叠为空");

            tm.Pass(1);
            Assert.AreEqual(2, tm.PriorityPlayerId);
            var activation = Send(hub, 2, 2, second.UID, ability.EffectId, "");
            Assert.IsTrue(activation.Success, $"后手可以发动快速能力：{activation.Error}");
            Assert.AreEqual(1, tm.PriorityPlayerId, "后手发动后先手重新获得优先权");
            tm.Pass(2);
            Assert.AreEqual(1, game.StackManager.Entries.Count, "后手此时让过不能结算");
            Assert.IsFalse(second.IsTapped);

            var response = Send(hub, 1, 1, first.UID, ability.EffectId, "");
            Assert.IsTrue(response.Success, $"先手可插入快速响应：{response.Error}");
            Assert.AreEqual(2, game.StackManager.Entries.Count);
            Assert.AreEqual(1, tm.PriorityPlayerId, "本步骤的优先玩家发动后仍先响应");
            tm.Pass(1);
            Assert.AreEqual(2, game.StackManager.Entries.Count, "新条目须等双方重新让过");
            tm.Pass(2);
            Assert.AreEqual(1, game.StackManager.Entries.Count, "双方让过只结算栈顶的响应");
            Assert.IsTrue(first.IsTapped);
            Assert.IsFalse(second.IsTapped);
            Assert.AreEqual(1, tm.PriorityPlayerId, "结算一条后先手可再响应");
            tm.Pass(1);
            tm.Pass(2);
            Assert.IsTrue(game.StackManager.IsEmpty);
            Assert.IsTrue(second.IsTapped);
            Assert.AreEqual(TurnManager.TurnPhase.ActionFirst, tm.CurrentPhase);
        }

        public void Test快速能力_后手行动步骤选择模式后重新开启响应窗口()
        {
            var game = NewGame();
            var tm = game.TurnManager;
            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var card = OnField(game, Load(Xq022), 1, area);
            Priority(tm, 1);
            tm.CurrentPhase = TurnManager.TurnPhase.ActionSecond;
            tm.PriorityPlayerId = 2;
            game.PlayerManager.GrantTemporaryMana(1, 3);
            tm.InputGateway = new AutoAnswerGateway { ModeChoice = 0 };
            var hub = NewHub(game);
            var earlier = new StackEntry(2, "先前待结算效果");
            Assert.IsTrue(game.StackManager.Push(earlier));

            tm.Pass(2);
            Assert.AreEqual(1, tm.PriorityPlayerId);
            Assert.IsTrue(Send(hub, 1, 1, card.UID, Ability, "").Success);
            Assert.AreEqual(2, game.StackManager.Entries.Count);
            Assert.AreEqual(2, tm.PriorityPlayerId, "后手行动步骤由后手先响应");
            tm.Pass(2);
            Assert.AreEqual(2, game.StackManager.Entries.Count, "先前的让过已清除");
            tm.Pass(1);
            Assert.AreEqual(1, game.StackManager.Entries.Count);
            Assert.AreEqual(earlier, game.StackManager.Top, "前一条效果仍可响应");
            Assert.AreEqual(2, tm.PriorityPlayerId);
        }

        // ==================== ① 非优先权座位不得替优先权玩家发起 ====================

        /// <summary>
        /// R01 最小复现（第三轮报告 §三「最小复现用例」的落地版）：
        /// XQ022 由 P1 控制、**行动权在 P2**；P1 会话发一条声明 `PlayerId=P1` 的激活意图。
        ///
        /// 期望：**在路由层被拒**（`ResolveActivationActivator`）——不发 `SelectEffectMode`、
        /// 双方费用不变、堆叠为空、卡状态不变。
        /// 修前：身份校验只比"会话座位 vs 声明 PlayerId"（P1 自己发自己，必过），
        /// 下游取 `PriorityPlayerId` ⇒ 模式窗发给了 **P2**、由 P2 付费并横置 P1 的卡。
        /// </summary>
        [Scenario("SCN-XQ022-ADMISSION-2E4881AFA4")]
        public void TestXQ022_非优先权座位不能替优先权玩家发起模式选择()
        {
            var game = NewGame();
            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var card = OnField(game, Load(Xq022), 1, area);
            Priority(game.TurnManager, 2);                 // 行动权在对手 P2
            game.PlayerManager.GrantTemporaryMana(2, 3);   // 只有 P2 有费用
            game.PlayerManager.GrantTemporaryMana(1, 0);

            var gw = new AutoAnswerGateway { ModeChoice = 0 };
            game.TurnManager.InputGateway = gw;
            var hub = NewHub(game);

            var res = Send(hub, sessionSeat: 1, declaredPlayerId: 1, card.UID, Ability, "");

            Assert.IsFalse(res.Success, "★P1 没有行动权，这条激活意图必须被拒（不得代为发动）");
            Assert.IsTrue((res.Error ?? "").Contains("行动权在 P2"),
                "拒绝原因必须点名行动权在谁手上，实际：" + (res.Error ?? "（无错误信息）"));
            Assert.AreEqual(0, gw.Requests.Count, "★不得给任何人下发决策窗（修前：模式窗发给了 P2）");
            Assert.AreEqual(3, game.PlayerManager.GetAvailableMana(2), "P2 的费用不得被扣（没人该替 P1 付钱）");
            Assert.AreEqual(0, game.PlayerManager.GetAvailableMana(1), "P1 的费用不动（本来就是 0）");
            Assert.IsTrue(game.StackManager.IsEmpty, "不得入堆叠");
            Assert.IsFalse(card.IsTapped, "卡状态不得改变");
        }

        /// <summary>
        /// 正对照：**持有行动权的座位自己发起**时，模式窗发给它本人、由它付费、条目锁定所选模式。
        /// 没有这条，"一律拒绝激活"也能让上面那条通过。
        /// </summary>
        [Scenario("SCN-XQ022-ADMISSION-655FC2A2A3")]
        public void TestXQ022_优先权座位自己发起_模式窗发给本人且由本人付费()
        {
            var game = NewGame();
            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var card = OnField(game, Load(Xq022), 1, area);   // 卡仍归 P1（双向可发动）
            Priority(game.TurnManager, 2);
            game.PlayerManager.GrantTemporaryMana(2, 3);

            var gw = new AutoAnswerGateway { ModeChoice = 0 };   // 模式 1＝横置
            game.TurnManager.InputGateway = gw;
            var hub = NewHub(game);

            var res = Send(hub, sessionSeat: 2, declaredPlayerId: 2, card.UID, Ability, "");

            Assert.IsTrue(res.Success, "P2 有行动权，且该能力『双方玩家都能够发动』⇒ 必须放行，实际：" +
                                      (res.Error ?? "（无错误信息）"));
            var modeReq = gw.LastOf(ChoiceRequest.Kind.SelectEffectMode);
            Assert.IsNotNull(modeReq, "必须先问『横置 / 重置』");
            Assert.AreEqual(2, modeReq.PlayerId, "★模式窗必须发给**发起意图的座位** P2（不是来源控制者 P1）");
            Assert.AreEqual(1, game.PlayerManager.GetAvailableMana(2), "由发起者付费：3 → 1（费用 2）");
            Assert.AreEqual(0, game.PlayerManager.GetAvailableMana(1), "来源控制者的费用不动");
            Assert.AreEqual(0, game.StackManager.Top?.ModeIndex ?? -1, "入堆叠锁定所选模式（0＝横置）");
        }

        /// <summary>普通能力：非控制者发起同样被拒（证明这次收口不是只堵"双向发动"这一种）。</summary>
        public void Test普通角色_非控制者发起被拒()
        {
            var game = NewGame();
            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var plain = OnField(game, Probe("T_r01_plain"), 1, area);
            Priority(game.TurnManager, 2);
            game.PlayerManager.GrantTemporaryMana(2, 3);

            var gw = new AutoAnswerGateway();
            game.TurnManager.InputGateway = gw;
            var hub = NewHub(game);

            // 探针没有能力 ⇒ 路由在"解析效果"处就会拒（`发动能力参数无效`）——先给它一条真能力再测。
            var effect = new EffectData
            {
                EffectId = "T_r01_tap_self",
                Timing = EffectTiming.CharacterActivated,
                ActivateWindow = "快速",
                Cost = 0,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Godot.Collections.Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Tap, Args = new Godot.Collections.Array<string> { "自身" } },
                },
                Duration = "瞬时",
            };
            plain.PlayerTemplate.EffectDataList.Add(effect);

            var res = Send(hub, sessionSeat: 2, declaredPlayerId: 2, plain.UID, effect.EffectId, "");

            Assert.IsFalse(res.Success, "P2 不是该卡控制者 ⇒ 不得代为发动");
            Assert.IsTrue((res.Error ?? "").Contains("越权"),
                "拒绝原因应是越权（实际：" + (res.Error ?? "（无错误信息）") + "）");
            Assert.AreEqual(0, gw.Requests.Count, "不得下发决策窗");
            Assert.IsFalse(plain.IsTapped, "卡状态不得改变");
        }

        // ==================== ② 高亮来源：投影必须按查看者判 ====================

        /// <summary>
        /// F1/F2 切视角后"高亮不更新"的**根因判据**：客户端高亮读 `view.ActivatableUids`
        /// （`ArenaOl.IsActivatableForClient`），而投影是逐座位生成的。
        /// 修前：可发动判定恒按 `PriorityPlayerId` ⇒ 优先权在 P1 时，P2 那份投影也含 XQ022。
        /// 修后：只有**当前持有行动权**的那一份投影含它；行动权翻转后两份一起翻转。
        /// </summary>
        [Scenario("SCN-XQ022-ADMISSION-7BF4B66F53")]
        public void TestXQ022_投影的可发动清单随查看者变化()
        {
            var game = NewGame();
            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var card = OnField(game, Load(Xq022), 1, area);
            game.PlayerManager.GrantTemporaryMana(1, 3);
            game.PlayerManager.GrantTemporaryMana(2, 3);

            Priority(game.TurnManager, 1);
            var viewP1 = LegalityProjection.Build(game.CardManager, game.PlayerManager, game.TurnManager,
                game.ZoneManager, 1);
            var viewP2 = LegalityProjection.Build(game.CardManager, game.PlayerManager, game.TurnManager,
                game.ZoneManager, 2);
            Assert.IsNotNull(viewP1, "P1 的投影应可生成");
            Assert.IsNotNull(viewP2, "P2 的投影应可生成");
            Assert.IsTrue(viewP1.ActivatableUids.Contains(card.UID),
                "行动权在 P1 ⇒ P1 视角必须高亮（他自己能发动）");
            Assert.IsFalse(viewP2.ActivatableUids.Contains(card.UID),
                "★行动权在 P1 ⇒ P2 视角不得高亮（他此刻不能发动；修前两边都亮）");
            var p2Ability = viewP2.ActivationAbilities.Find(a => a != null && a.SourceUid == card.UID);
            Assert.IsNotNull(p2Ability, "XQ022 的能力仍应下发给 P2（用于置灰显示，不是隐藏）");
            Assert.IsFalse(p2Ability.Activatable, "P2 那份投影里该能力必须标为不可发动");
            Assert.IsTrue((p2Ability.BlockReason ?? "").Contains("优先权"),
                "置灰原因应说明没有优先权，实际：" + (p2Ability.BlockReason ?? "（空）"));

            // 行动权翻转 ⇒ 两份投影一起翻转（证明是"按座位"而不是"按卡"）
            Priority(game.TurnManager, 2);
            var viewP1b = LegalityProjection.Build(game.CardManager, game.PlayerManager, game.TurnManager,
                game.ZoneManager, 1);
            var viewP2b = LegalityProjection.Build(game.CardManager, game.PlayerManager, game.TurnManager,
                game.ZoneManager, 2);
            Assert.IsFalse(viewP1b.ActivatableUids.Contains(card.UID), "行动权转到 P2 ⇒ P1 视角不再高亮");
            Assert.IsTrue(viewP2b.ActivatableUids.Contains(card.UID), "行动权在 P2 ⇒ P2 视角必须高亮");
        }

        // ==================== ③ 费用：卡面『行动②』＝2 ====================

        /// <summary>
        /// 用户实报第 2 条：激活费用错成 1（卡面印 ②）。
        /// 三层一起钉：数据（`.tres`/代码 `Cost`）、卡面文字、以及**真扣费行为**。
        /// </summary>
        [Scenario("SCN-XQ022-ADMISSION-5693CDCE81")]
        public void TestXQ022_激活费用为2()
        {
            var tmpl = Load(Xq022);
            EffectData act = null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == Ability) { act = e; break; }
            Assert.IsNotNull(act, "XQ022 应有『横置或重置』激活能力");
            Assert.AreEqual(2, act.Cost, "卡面『行动②』⇒ 费用必须是 2");

            string rules = "";
            foreach (var line in tmpl.Effects) rules += line;
            Assert.IsTrue(rules.Contains("快速行动2"),
                "卡面文字必须与费用一致（写了 1 就是自相矛盾），实际：" + rules);

            var game = NewGame();
            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var card = OnField(game, tmpl, 1, area);
            Priority(game.TurnManager, 1);
            game.PlayerManager.GrantTemporaryMana(1, 3);

            Assert.IsTrue(game.EffectEngine.ActivateAbility(card, act, null, -1, null, null), "控制者应能发动");
            Assert.AreEqual(1, game.PlayerManager.GetAvailableMana(1), "★真扣费：3 → 1（费用 2；修前只扣 1 剩 2）");
        }

        // 普通能力同样必须在询问之前检查优先权；不能等回包后由引擎拒绝。
        private sealed class HoldingChoiceGateway : IInputGateway
        {
            public int RequestCount { get; private set; }
            private string _requestId;
            private System.Threading.Tasks.TaskCompletionSource<ChoiceResult> _pending;

            public System.Threading.Tasks.Task<ChoiceResult> RequestChoice(int playerId, ChoiceRequest request)
            {
                RequestCount++;
                _requestId = request.RequestId;
                _pending = new System.Threading.Tasks.TaskCompletionSource<ChoiceResult>();
                return _pending.Task;
            }

            public void Answer(bool cancelled)
            {
                var pending = _pending;
                if (pending == null) return;
                var result = new ChoiceResult { RequestId = _requestId, Cancelled = cancelled };
                if (!cancelled) result.SelectedIndices.Add(0);
                _pending = null;
                _requestId = null;
                pending.TrySetResult(result);
            }
        }

        private static (GameInitializer game, CardInstance source, EffectData ability, HoldingChoiceGateway gateway)
            OrdinaryModeActivation(int priority)
        {
            var game = NewGame();
            var source = OnField(game, Probe("T_requester_ordinary"), 1,
                game.AreaManager.GetOrderedAreaUids()[0]);
            var ability = new EffectData
            {
                EffectId = "T_requester_ordinary_mode",
                Timing = EffectTiming.CharacterActivated,
                ActivateWindow = "快速",
                Cost = 1,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Modes = new Godot.Collections.Array<EffectMode>
                {
                    new EffectMode
                    {
                        Label = "横置自身",
                        Actions = new Godot.Collections.Array<EffectAction>
                        {
                            new EffectAction { Verb = ActionVerb.Tap, Args = new Godot.Collections.Array<string> { "自身" } },
                        },
                    },
                },
            };
            source.PlayerTemplate.EffectDataList.Add(ability);
            Priority(game.TurnManager, priority);
            game.PlayerManager.GrantTemporaryMana(1, 2);
            var gateway = TestGateway.InstallAny(game, new HoldingChoiceGateway());
            return (game, source, ability, gateway);
        }

        public void Test普通能力_无优先权不得询问或持锁()
        {
            var (game, source, ability, gateway) = OrdinaryModeActivation(2);
            var result = Send(NewHub(game), 1, 1, source.UID, ability.EffectId, "");
            try
            {
                Assert.AreEqual(0, gateway.RequestCount, "无优先权必须在模式选择前拒绝");
                Assert.IsFalse(result.Success, "无优先权意图必须被拒绝");
                Assert.IsFalse(game.TurnManager.IsAtomicLocked, "无效意图不得持锁");
                Assert.AreEqual(2, game.PlayerManager.GetAvailableMana(1), "拒绝不得扣费");
                Assert.IsTrue(game.StackManager.IsEmpty, "拒绝不得入栈");
                Assert.IsFalse(source.IsTapped, "拒绝不得执行模式动作");
            }
            finally { gateway.Answer(cancelled: true); }
        }

        public void Test普通能力_有优先权可选择付费并执行()
        {
            var (game, source, ability, gateway) = OrdinaryModeActivation(1);
            try
            {
                var result = Send(NewHub(game), 1, 1, source.UID, ability.EffectId, "");
                Assert.IsTrue(result.Success, "控制者持有优先权应能发动");
                Assert.AreEqual(1, gateway.RequestCount, "合法发动应询问模式");
                Assert.IsTrue(game.TurnManager.IsAtomicLocked, "合法选择期间持锁");
                Assert.AreEqual(2, game.PlayerManager.GetAvailableMana(1), "选择之前不扣费");
                gateway.Answer(cancelled: false);
                Assert.AreEqual(1, game.PlayerManager.GetAvailableMana(1), "选择后支付1费");
                Assert.IsFalse(game.StackManager.IsEmpty, "选择后真正入栈");
                for (int i = 0; i < 6 && !game.StackManager.IsEmpty; i++)
                    game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
                Assert.IsTrue(source.IsTapped, "结算实际执行所选模式");
            }
            finally { gateway.Answer(cancelled: true); }
        }

        public void TestJC117_无优先权不得询问地区或持锁()
        {
            var game = NewGame();
            Cards.Effects.AllEffects.RegisterAll();
            var template = Godot.ResourceLoader.Load<PlayerCardData>(
                "res://Cards/Data/PlayerCards/JC/JC117_hongyanhangban.tres");
            Assert.IsNotNull(template, "真实JC117资源应存在");
            CardEffectFactory.EnsureEffects(template);
            var source = game.CardManager.CreateCardInstance(template, 1);
            game.ZoneManager.AttachAndRegister(source, game.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0]);
            OnField(game, Probe("T_requester_jc117_target"), 1, game.AreaManager.GetOrderedAreaUids()[0]);
            const string effectId = "JC117_1_MoveFriendlyToTargetArea";
            Assert.IsNotNull(game.CardManager.GetEffectData(source.UID, effectId), "真实脚本能力应可解析");
            Priority(game.TurnManager, 2);
            game.PlayerManager.GrantTemporaryMana(1, 2);
            var gateway = TestGateway.InstallAny(game, new HoldingChoiceGateway());
            var result = Send(NewHub(game), 1, 1, source.UID, effectId, "");
            try
            {
                Assert.AreEqual(0, gateway.RequestCount, "无优先权JC117应在地区选择前拒绝");
                Assert.IsFalse(result.Success, "无优先权真实能力必须被拒绝");
                Assert.IsFalse(game.TurnManager.IsAtomicLocked, "无效请求不得抢占原子锁");
                Assert.AreEqual(2, game.PlayerManager.GetAvailableMana(1), "拒绝不得扣费");
                Assert.IsFalse(source.IsTapped, "拒绝不得横置来源支付代价");
                Assert.IsTrue(game.StackManager.IsEmpty, "拒绝不得入栈");
            }
            finally { gateway.Answer(cancelled: true); }
        }
    }
}
