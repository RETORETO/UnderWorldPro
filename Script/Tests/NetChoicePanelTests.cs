using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;

namespace Script.Tests
{
    /// <summary>
    /// 【第 3 版·决策面板对齐单机】协议与服务端流程验证：
    ///  1) 新增协议字段（PayAllowed / OptionForced / OrderContextId / OptionLabels / OptionTexts / SelectedIndices）往返；
    ///  2) 触发排序：服务端**按客户端回包的下标顺序**入堆叠（此前顺序被忽略），且"放弃剩余"生效；
    ///  3) 触发排序：仍有强制触发时**忽略取消并重新请求**（等价单机 Done 按钮禁用）；
    ///  4) PayOrTap：服务端下发 PayAllowed（权威）且回包 Pay 正确落地到 ResolvePrepareUpkeep；
    ///  5) 蒙版拖起资格静态函数（DeployCovertEligibility）与 DeployCovert 的拒绝条件一致；
    ///  6) 联机专用决策窗口场景可加载、导出节点引用可解析。
    /// </summary>
    public class NetChoicePanelTests : TestRunner
    {
        // ==================== 桩网关：按脚本回答 ====================

        private sealed class ScriptedGateway : IInputGateway
        {
            /// <summary>(请求, 第几次调用) → 回包；返回 null 视为"取消"。</summary>
            public System.Func<ChoiceRequest, int, ChoiceResult> Respond;
            public int Calls;
            public readonly List<ChoiceRequest> Requests = new List<ChoiceRequest>();

            public Task<ChoiceResult> RequestChoice(int playerId, ChoiceRequest req)
            {
                int n = Calls++;
                Requests.Add(req);
                var r = Respond?.Invoke(req, n);
                r ??= new ChoiceResult { Cancelled = true };
                r.RequestId = req?.RequestId;
                return Task.FromResult(r);
            }
        }

        // ==================== 1) 协议字段往返 ====================

        public void TestChoiceRequestAndResultNewFieldsRoundTrip()
        {
            var req = new ChoiceRequest
            {
                RequestId = "req_1",
                PlayerId = 2,
                RequestKind = ChoiceRequest.Kind.SelectTriggerOrder,
                Prompt = "玩家2 排序触发（2 个）",
                SourceUid = "src_1",
                PayAmount = 3,
                PayAllowed = true,
                ForceChoice = true,
                OrderContextId = "trig_2_5_1",
            };
            req.OptionUids.Add("cardA");
            req.OptionUids.Add("cardB");
            req.OptionForced.Add(true);
            req.OptionForced.Add(false);
            req.OptionLabels.Add("触发A");
            req.OptionLabels.Add("触发B");
            req.OptionTexts.Add("效果文本A");
            req.OptionTexts.Add("效果B");

            // 走真实链路：信封 v2 包裹 + JSON 序列化/反序列化
            string wire = NetEnvelope.Wrap(NetEnvelope.Types.ChoiceRequest, ChoiceSerializer.Serialize(req));
            var back = ChoiceSerializer.DeserializeRequest(NetEnvelope.UnwrapPayload(wire));

            Assert.IsNotNull(back, "ChoiceRequest 应能往返");
            Assert.AreEqual(true, back.PayAllowed, "PayAllowed 应往返（服务端权威的「是否支付得起」标记）");
            Assert.AreEqual("trig_2_5_1", back.OrderContextId, "OrderContextId 应往返（客户端据此复用排序窗口）");
            Assert.AreEqual(2, back.OptionForced.Count, "OptionForced 数量应与 OptionUids 同序一致");
            Assert.IsTrue(back.OptionForced[0], "第 1 项应为强制");
            Assert.IsFalse(back.OptionForced[1], "第 2 项应为非强制");
            Assert.AreEqual("触发A", back.OptionLabels[0], "OptionLabels 应往返（条目名）");
            Assert.AreEqual("效果B", back.OptionTexts[1], "OptionTexts 应往返（效果文本）");

            var res = new ChoiceResult { RequestId = "req_1", Cancelled = false };
            res.SelectedIndices.Add(2);
            res.SelectedIndices.Add(0);
            string wire2 = NetEnvelope.Wrap(NetEnvelope.Types.ChoiceResult, ChoiceSerializer.SerializeResult(res));
            var back2 = ChoiceSerializer.DeserializeResult(NetEnvelope.UnwrapPayload(wire2));

            Assert.IsNotNull(back2, "ChoiceResult 应能往返");
            Assert.AreEqual(2, back2.SelectedIndices.Count, "SelectedIndices 应往返（本次入堆叠的下标顺序）");
            Assert.AreEqual(2, back2.SelectedIndices[0], "下标顺序应保持（0 号元素）");
            Assert.AreEqual(0, back2.SelectedIndices[1], "下标顺序应保持（1 号元素）");
        }

        // ==================== 2/3) 触发排序：顺序应用 + 强制触发忽略取消 ====================

        /// <summary>构造一个"无目标、无 EffectData"的最简触发（EffectDataRef=null ⇒ 非强制）。</summary>
        private static StackEffectInstance NewTrigger(string uid, int controllerId, bool forced, string effectId)
        {
            var tmpl = new PlayerCardData { UID = "T_" + uid, CardName = "测试卡" + uid, CategoryFlag = CardCategory.Character };
            var src = new CardInstance(tmpl, "src_" + uid) { OwnerId = controllerId, ControllerId = controllerId, CurrentZone = CardZone.AreaZone };
            var e = new EffectData
            {
                EffectId = effectId,
                Forced = forced,
                FaqNote = "效果" + uid,
                // 显式声明"无需选目标"：EffectData.Target 缺省 NeedsSelection=true，
                // 否则会被 EnsureTargetThenPush 判为需目标触发（测试里没有合法目标 → 跳过入栈）。
                Target = new TargetSpec { NeedsSelection = false },
            };
            return new StackEffectInstance
            {
                UID = "trig_" + uid,
                Source = src,
                OwnerPlayerId = controllerId,
                ControllerId = controllerId,
                EffectDataRef = e,
            };
        }

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 1 };
            game.InitializeAll();
            return game;
        }

        /// <summary>轮询等待异步触发流程结束（RunTriggerPhaseDispatch 是 fire-and-forget）。</summary>
        private static bool WaitUntil(System.Func<bool> cond, int timeoutMs = 3000)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                if (cond()) return true;
                System.Threading.Thread.Sleep(5);
            }
            return cond();
        }

        public void TestTriggerOrderAppliesClientChosenOrder()
        {
            var game = NewGame();
            var gateway = new ScriptedGateway();
            // 第 1 轮：本轮 3 个条目，客户端把"下标 1 先入堆栈，然后下标 0"（＝顺序 B,A），C 留在窗口
            // 第 2 轮：剩余 [C]，客户端"完成排序"（放弃剩余）
            gateway.Respond = (req, n) =>
            {
                if (n == 0)
                {
                    var r = new ChoiceResult { Cancelled = false };
                    r.SelectedIndices.Add(1);
                    r.SelectedIndices.Add(0);
                    return r;
                }
                return new ChoiceResult { Cancelled = true };
            };
            game.TurnManager.InputGateway = gateway;

            var bus = new GameEventBus();
            var registry = new TriggerRegistry(bus);
            game.TurnManager.SetTriggerSystem(registry, new TriggerEmitPoints(bus), bus);

            var triggers = new List<StackEffectInstance>
            {
                NewTrigger("A", 1, false, "effA"),
                NewTrigger("B", 1, false, "effB"),
                NewTrigger("C", 1, false, "effC"),
            };
            registry.RunTriggerPhase(triggers);

            // 轮数：第 1 轮入堆栈 2 个 → 剩余 [C] → 第 2 轮取消 → 结束（共 2 次请求）
            WaitUntil(() => gateway.Calls >= 2 && game.StackManager.Entries.Count >= 2);
            Assert.AreEqual(2, gateway.Calls, "应恰好两轮排序请求（先入堆栈 2 个，剩余 1 个再问一次）");

            var stack = game.StackManager.Entries;
            Assert.AreEqual(2, stack.Count, "入堆栈条目数应为 2（C 被放弃）");
            Assert.AreEqual("src_B", stack[0].SourceCardUid, "入堆栈顺序应按客户端回包的下标顺序：B 先");
            Assert.AreEqual("src_A", stack[1].SourceCardUid, "入堆栈顺序应按客户端回包的下标顺序：A 后");

            Assert.IsTrue((gateway.Requests[0].OrderContextId ?? "").StartsWith("trig_1_"),
                "OrderContextId 应形如 trig_<owner>_...");
            Assert.AreEqual(gateway.Requests[0].OrderContextId, gateway.Requests[1].OrderContextId,
                "同一 owner 的多轮请求应共用同一 OrderContextId（客户端据此复用同一窗口）");
            Assert.AreEqual(3, gateway.Requests[0].OptionUids.Count, "第 1 轮应下发 3 个候选");
            Assert.AreEqual(1, gateway.Requests[1].OptionUids.Count, "第 2 轮只应下发剩余 1 个候选");
        }

        public void TestTriggerOrderForcedIgnoresCancelAndReasks()
        {
            var game = NewGame();
            var gateway = new ScriptedGateway();
            gateway.Respond = (req, n) =>
            {
                switch (n)
                {
                    case 0: return new ChoiceResult { Cancelled = true };            // 有强制触发 → 服务端应忽略并重问
                    case 1: { var r = new ChoiceResult { Cancelled = false }; r.SelectedIndices.Add(0); return r; }  // 入堆栈 A
                    default: return new ChoiceResult { Cancelled = true };           // 剩余 [B] 无强制 → 放弃
                }
            };
            game.TurnManager.InputGateway = gateway;

            var bus = new GameEventBus();
            var registry = new TriggerRegistry(bus);
            game.TurnManager.SetTriggerSystem(registry, new TriggerEmitPoints(bus), bus);

            var triggers = new List<StackEffectInstance>
            {
                NewTrigger("A", 1, true, "effForced"),
                NewTrigger("B", 1, false, "effB"),
            };
            registry.RunTriggerPhase(triggers);

            WaitUntil(() => gateway.Calls >= 3 && game.StackManager.Entries.Count >= 1);
            Assert.AreEqual(3, gateway.Calls, "强制触发存在时取消应被忽略并重问（共 3 轮：取消被拒→入堆栈A→放弃B)");
            Assert.IsTrue(gateway.Requests[0].ForceChoice, "含强制触发时请求应带 ForceChoice=true");
            Assert.IsTrue(gateway.Requests[0].OptionForced[0], "第 1 项应标记为强制（客户端据此禁止拖入放弃区）");
            Assert.AreEqual(2, gateway.Requests[1].OptionUids.Count, "取消被忽略后仍应下发全部剩余候选");

            var stack = game.StackManager.Entries;
            Assert.AreEqual(1, stack.Count, "仅强制的 A 入堆栈，B 被放弃");
            Assert.AreEqual("src_A", stack[0].SourceCardUid, "入堆栈的应是强制触发 A");
        }

        // ==================== 4) PayOrTap：PayAllowed 下发 + 回包落地 ====================

        public void TestPayOrTapSendsPayAllowedAndAppliesChoice()
        {
            var game = NewGame();
            var gateway = new ScriptedGateway { Respond = (req, n) => new ChoiceResult { Cancelled = false, Pay = false } };

            var ee = new Script.Manager.EffectEngine();
            ee.TurnManagerRef = game.TurnManager;   // 供 CanPayPrepareUpkeep 读取可用费用
            ee.InputGateway = gateway;

            int before = game.TurnManager.PlayerManagerRef.GetAvailableMana(1);
            var eff = new EffectData
            {
                EffectId = "TEST_PrepareUpkeep",
                Timing = EffectTiming.OnTurnStarted,
                Scope = ZoneScope.AttachTarget,
                Target = new TargetSpec { NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.PrepareUpkeep, Args = new Array<string> { "2" } }
                },
            };
            var tmpl = new PlayerCardData { UID = "T_src", CardName = "阿格斯测试卡", CategoryFlag = CardCategory.Character };
            var src = new CardInstance(tmpl, "src_pay") { OwnerId = 1, ControllerId = 1, CurrentZone = CardZone.AreaZone };

            var task = ee.ResolveEffectAsync(eff, src, null);
            task.Wait(5000);

            Assert.AreEqual(1, gateway.Calls, "准备维护应恰好发起一次 PayOrTap 请求");
            var req = gateway.Requests[0];
            Assert.AreEqual(ChoiceRequest.Kind.PayOrTap, req.RequestKind, "请求种类应为 PayOrTap");
            Assert.AreEqual(2, req.PayAmount, "PayAmount 应为效果参数 2");
            Assert.AreEqual(before >= 2, req.PayAllowed, "PayAllowed 应等于服务端权威判定（可用费用 >= PayAmount）");
            Assert.IsTrue(req.ForceChoice, "单机 PromptPayOrTap 恒为强制二选一（联机应一致）");

            Assert.IsTrue(src.IsTapped, "回包 Pay=false 应落地为「横置来源卡」（ResolvePrepareUpkeep）");
            Assert.AreEqual(before, game.TurnManager.PlayerManagerRef.GetAvailableMana(1), "未支付则费用不变");
        }

        // ==================== 5) 蒙版技能资格静态函数 ====================

        /// <summary>
        /// 【2026-09 用户实测·JC064】"支付 N，否则牺牲本卡"在联机侧走 `AskZeroOrOneViaGatewayAsync`
        /// （`Kind.NumberInput`，值域 0..1 + 两个按钮文案）⇒ 客户端**应渲染两个按钮，而不是输入框**
        /// （用户口径："JC064 支付费用的触发弹窗**不需要输入框**，参考 JC061"）。判定收口在
        /// `Script.UI.ChoicePromptPanel.IsYesNoChoice`（单一入口，`BuildNumberInput` 消费）。
        /// </summary>
        public void TestYesNoChoice_0到1带按钮文案应渲染两个按钮()
        {
            var req = new ChoiceRequest
            {
                RequestKind = ChoiceRequest.Kind.NumberInput,
                NumberMin = 0, NumberMax = 1, NumberDefault = 1,
            };
            req.OptionLabels.Add("支付 1");
            req.OptionLabels.Add("牺牲");
            Assert.IsTrue(Script.UI.ChoicePromptPanel.IsYesNoChoice(req), "0..1 + 两个按钮文案 ⇒ **是/否二选一**（渲染按钮，不渲染输入框）");

            var numReq = new ChoiceRequest { NumberMin = 0, NumberMax = 5, NumberDefault = 0 };
            numReq.OptionLabels.Add("支付");
            numReq.OptionLabels.Add("取消");
            Assert.IsFalse(Script.UI.ChoicePromptPanel.IsYesNoChoice(numReq), "值域 0..5 ⇒ 真数值输入，保留输入框");

            var noLabels = new ChoiceRequest { NumberMin = 0, NumberMax = 1, NumberDefault = 0 };
            Assert.IsFalse(Script.UI.ChoicePromptPanel.IsYesNoChoice(noLabels), "没有按钮文案 ⇒ 不当作二选一");

            var singleLabel = new ChoiceRequest { NumberMin = 0, NumberMax = 1, NumberDefault = 0 };
            singleLabel.OptionLabels.Add("确认");
            Assert.IsFalse(Script.UI.ChoicePromptPanel.IsYesNoChoice(singleLabel), "只有一个按钮文案 ⇒ 不当作二选一");
            Assert.IsFalse(Script.UI.ChoicePromptPanel.IsYesNoChoice(null), "空请求安全返回 false");
        }

        public void TestDeployCovertEligibilityRule()
        {
            var charTmpl = new PlayerCardData { UID = "T_char", CardName = "角色", CategoryFlag = CardCategory.Character };
            var charInst = new CardInstance(charTmpl, "c1") { ControllerId = 1 };
            Assert.IsTrue(DeployCovertEligibility.IsEligible(charInst), "普通角色卡应可派遣暗藏");

            var publicTmpl = new PlayerCardData { UID = "T_public", CardName = "公开角色", CategoryFlag = CardCategory.Character };
            publicTmpl.EffectDataList.Add(KeywordEffects.Public());
            var publicInst = new CardInstance(publicTmpl, "c2") { ControllerId = 1 };
            Assert.IsFalse(DeployCovertEligibility.IsEligible(publicInst), "带【公开】关键字的卡不可派遣暗藏");

            var sorceryTmpl = new PlayerCardData { UID = "T_sor", CardName = "事务", CategoryFlag = CardCategory.Sorcery };
            var sorceryInst = new CardInstance(sorceryTmpl, "c3") { ControllerId = 1 };
            Assert.IsFalse(DeployCovertEligibility.IsEligible(sorceryInst), "非角色卡不可派遣暗藏");
            Assert.IsFalse(DeployCovertEligibility.IsEligible(null), "空实例不可派遣暗藏");

            // 与 TurnManager.CanDeployCovert（实例方法，已委托同一静态函数）结论一致
            var game = NewGame();
            Assert.AreEqual(game.TurnManager.CanDeployCovert(charInst), DeployCovertEligibility.IsEligible(charInst),
                "CanDeployCovert 应与静态函数结论一致（单机行为等价）");
            Assert.AreEqual(game.TurnManager.CanDeployCovert(publicInst), DeployCovertEligibility.IsEligible(publicInst),
                "公开卡两者的结论也应一致");
        }

        // ==================== 6) 联机专用决策窗口场景可加载 ====================

        public void TestOnlineChoiceScenesLoadAndExportsResolve()
        {
            var triggerScene = ResourceLoader.Load<PackedScene>("res://Scenes/Net/OnlineTriggerOrderWindow.tscn");
            Assert.IsNotNull(triggerScene, "OnlineTriggerOrderWindow.tscn 应可加载（解析无错误）");
            var win = triggerScene.Instantiate<Script.UI.OnlineTriggerOrderWindow>();
            Assert.IsNotNull(win, "应能实例化为 OnlineTriggerOrderWindow");
            Assert.IsNotNull(win.OrderZoneContainer, "导出引用 OrderZoneContainer 应可解析");
            // 【2026-10-22·用户口径】联机排序窗已**对齐单机的单列表改版**：放弃区下线、
            // 「第一张进入堆叠」下线、改「全部入堆叠」+「放弃剩余效果」。
            Assert.IsNull(win.DiscardZoneContainer, "单列表改版后联机也不再有放弃区（DiscardZoneContainer 应为 null）");
            Assert.IsNull(win.GetNodeOrNull("RootControl/Panel/FirstEnterButton"),
                "「第一张进入堆叠」按钮已下线（被双击入堆叠取代），场景中不应再有该节点");
            Assert.IsNull(win.GetNodeOrNull("RootControl/Panel/DiscardZone"),
                "放弃区域节点已下线（改为单列表）");
            Assert.IsNotNull(win.AllEnterButton, "「全部入堆叠」按钮应可解析");
            Assert.AreEqual("全部入堆叠", win.AllEnterButton.Text, "按钮文案应为「全部入堆叠」");
            Assert.IsNotNull(win.DoneButton, "导出引用 DoneButton 应可解析");
            Assert.AreEqual("放弃剩余效果", win.DoneButton.Text, "按钮文案应为「放弃剩余效果」");
            Assert.IsNotNull(win.GetNodeOrNull("RootControl"), "应存在 RootControl（TriggerOrderRoot 承载节点）");
            var root = win.GetNodeOrNull<Script.UI.TriggerOrderRoot>("RootControl");
            Assert.IsNotNull(root, "应存在 TriggerOrderRoot");
            // 【2026-11-23·用户口径】条目排布改成**单行叠排**（放不下就压缩步长、右卡压左卡），
            // 折行开关 `WrapEntries` 随之删除 —— 它若被加回来，说明排布又退回"多行"。
            Assert.IsNull(root.GetType().GetField("WrapEntries"),
                "排序窗条目已改单行叠排，不得再有折行开关 WrapEntries（放不下时靠重叠，不靠换行）");
            win.Free();

            var strengthScene = ResourceLoader.Load<PackedScene>("res://Scenes/Net/OnlineStrengthWindow.tscn");
            Assert.IsNotNull(strengthScene, "OnlineStrengthWindow.tscn 应可加载");

            var arenaScene = ResourceLoader.Load<PackedScene>("res://Scenes/Net/ArenaOl.tscn");
            Assert.IsNotNull(arenaScene, "ArenaOl.tscn 应可加载（解析无错误）");
        }

        // ==================== 7) 联机排序窗口自动关窗口径（列表为空） ====================

        /// <summary>
        /// 排序窗口自动关闭口径（2026-10-22 起与单机同构）：**待排序列表为空**时静默关闭
        /// （仅 Hide、不回包）；列表还有内容则保持打开。拖拽/提交导致列表清空时经
        /// `RefreshButtonStates` 触发判定。
        /// </summary>
        public void TestOnlineTriggerOrderAutoCloseWhenListEmpty()
        {
            var triggerScene = ResourceLoader.Load<PackedScene>("res://Scenes/Net/OnlineTriggerOrderWindow.tscn");
            Assert.IsNotNull(triggerScene, "OnlineTriggerOrderWindow.tscn 应可加载");
            var win = triggerScene.Instantiate<Script.UI.OnlineTriggerOrderWindow>();
            Assert.IsNotNull(win, "应能实例化为 OnlineTriggerOrderWindow");

            // 无条目（列表空）→ 拖拽变更刷新时即静默关闭，且不回调 OnDone（不回包）
            bool doneFired = false;
            win.OnDone = () => doneFired = true;
            win.RefreshButtonStates();
            Assert.IsFalse(win.Visible, "列表为空时应自动关窗");
            Assert.IsFalse(doneFired, "静默自动关窗不应回包（不触发 OnDone）");

            // 列表有内容 → 不关窗
            win.Show();
            var entry = new Godot.Control();
            win.OrderZoneContainer.AddChild(entry);
            win.RefreshButtonStates();
            Assert.IsTrue(win.Visible, "列表非空时不应自动关窗");

            // 列表清空 → 关窗
            win.OrderZoneContainer.RemoveChild(entry);
            entry.Free();
            win.RefreshButtonStates();
            Assert.IsFalse(win.Visible, "列表清空后应自动关窗");

            win.Free();
        }

        // ==================== 7')【2026-11-23】排序窗条目：单行叠排（不折行） ====================

        /// <summary>浮点近似断言（`Assert.AreEqual` 无容差重载）；数值格式化走 `WebSafeText`，
        /// 避免把 `$"{float}"` 这种 wasm 会 abort 的写法抄进新代码。</summary>
        private static void Near(float expected, float actual, string msg, float eps = 0.01f)
            => Assert.IsTrue(Mathf.Abs(expected - actual) <= eps,
                msg + "（期望 " + Script.IO.WebSafeText.Float(expected) + " 实际 " + Script.IO.WebSafeText.Float(actual) + "）");


        /// <summary>
        /// 【2026-11-23·用户口径】排序窗条目**只排一行**：放得下居中平铺，放不下压缩步长让相邻卡
        /// 部分重叠（右卡压左卡），观感与手牌区/资产区 `CardLayoutHelper.LayoutCardsEvenly` 一致。
        /// 旧实现是"按容器宽度折行"——触发一多整窗被行高撑开，且左→右＝先→后的语义被行切断。
        ///
        /// 钉三件事：① 放得下＝卡宽+间距（不重叠）；② 放不下＝整排恰好等于容器宽、步长 &lt; 卡宽（必重叠）；
        /// ③ 两种情况下 X 都严格递增、右端不越界（顺序不能被排布打乱）。
        /// </summary>
        public void TestTriggerOrder_单行叠排_放不下时相邻重叠()
        {
            const float w = 792f;   // 场景 `EntryListContainer` 的宽（offset_left 8 → offset_right 800）
            const float cw = Script.UI.TriggerOrderRoot.EntryWidth;

            // 6 张：6×110 + 5×14 = 730 ≤ 792 ⇒ 放得下
            const int fit = 6;
            float fitStep = Script.UI.TriggerOrderRoot.RowStep(fit, w);
            Near(cw + Script.UI.TriggerOrderRoot.EntryGap, fitStep,
                "放得下时步长＝卡宽+间距（与改版前一致，不重叠）");
            Assert.IsTrue(Script.UI.TriggerOrderRoot.EntryLeftX(fit - 1, fit, w) + cw <= w + 0.01f,
                "放得下时整排不得越出容器");

            // 10 张：10×110 + 9×14 = 1226 > 792 ⇒ 必须压缩步长（重叠），**不是**折行
            const int many = 10;
            float step = Script.UI.TriggerOrderRoot.RowStep(many, w);
            Assert.IsTrue(step < cw, "放不下时步长必须 < 卡宽 ⇒ 相邻卡部分重叠（不是再起一行）");
            Assert.IsTrue(step > 0f, "步长必须为正（否则整排叠成一张，读不出有几条触发）");
            Near(w, cw + step * (many - 1), "压缩后整排恰好等于容器宽（右端不溢出）");

            float prev = float.NegativeInfinity;
            for (int i = 0; i < many; i++)
            {
                float x = Script.UI.TriggerOrderRoot.EntryLeftX(i, many, w);
                Assert.IsTrue(x > prev, $"第 {i} 条的 X 必须严格大于前一条（左→右＝先→后的顺序）");
                Assert.IsTrue(x + cw <= w + 0.01f, $"第 {i} 条不得越出容器右缘");
                prev = x;
            }

            // 未完成布局（Size=0）时不能把整排叠到一点：退回"放得下"的步长
            Near(cw + Script.UI.TriggerOrderRoot.EntryGap,
                Script.UI.TriggerOrderRoot.RowStep(many, 0f),
                "容器尺寸还没算出来时不得压成 0 步长（会整排重叠成一张）");
        }

        /// <summary>
        /// 场景级：真把 10 个条目塞进联机排序窗 → 全部同一 Y（单行）、X 严格递增、层号＝序号
        /// （右卡压左卡）。这条防的是"几何函数对了，但 `ArrangeOrderZone` 还在按行排 / 忘了给层号"。
        ///
        /// 层号为什么必须显式给：叠排后两卡交界处要靠 `PickEntryAt` 按 ZIndex 取"看得见的那张"；
        /// 且拖拽会把层号抬到 `Layers.TriggerOrderDrag`(1500)，不复位就会永久压在最上层。
        /// </summary>
        public void TestTriggerOrder_场景单行叠排_层号右高左低()
        {
            var triggerScene = ResourceLoader.Load<PackedScene>("res://Scenes/Net/OnlineTriggerOrderWindow.tscn");
            Assert.IsNotNull(triggerScene, "OnlineTriggerOrderWindow.tscn 应可加载");
            var win = triggerScene.Instantiate<Script.UI.OnlineTriggerOrderWindow>();
            var root = win.GetNodeOrNull<Script.UI.TriggerOrderRoot>("RootControl");
            Assert.IsNotNull(root, "应存在 TriggerOrderRoot");
            var zone = win.OrderZoneContainer;
            Assert.IsNotNull(zone, "OrderZoneContainer 应可解析");
            zone.Size = new Vector2(792f, 152f);        // 场景未入树：显式给出容器尺寸，等价于场景里的 8..800 / 30..182

            var entries = new List<Script.UI.TriggerEntryUI>();
            for (int i = 0; i < 10; i++)
            {
                var e = new Script.UI.TriggerEntryUI();
                e.Setup("触发" + i, "", false, i);       // 不带模板：Setup 对空模板是静默跳过
                entries.Add(e);
            }
            root.Setup(entries);

            float firstTop = entries[0].OffsetTop;
            for (int i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                Near(firstTop, e.OffsetTop, $"第 {i} 条必须与首条同一行（单行排布，不折行）");
                Near(Script.UI.TriggerOrderRoot.EntryHeight, e.OffsetBottom - e.OffsetTop,
                    $"第 {i} 条高度必须是条目卡高（{Script.UI.TriggerOrderRoot.EntryHeight}）");
                Assert.AreEqual(i, e.ZIndex, $"第 {i} 条的层号必须是 {i}（右卡压左卡；拖拽残留层号必须被复位）");
                if (i > 0)
                    Assert.IsTrue(e.OffsetLeft > entries[i - 1].OffsetLeft,
                        $"第 {i} 条的 X 必须严格大于前一条");
                Assert.IsTrue(e.OffsetLeft + Script.UI.TriggerOrderRoot.EntryWidth <= 792f + 0.01f,
                    $"第 {i} 条不得越出容器右缘");
            }
            // 单行：整排高度只占一条卡高（旧折行实现里 10 张会占 2 行、Y 出现两个值）
            Assert.IsTrue(entries[9].OffsetTop + Script.UI.TriggerOrderRoot.EntryHeight <= 152f + 0.01f,
                "整排在容器高度内");
            win.Free();
        }

        /// <summary>
        /// 【2026-11-23·用户实测】双击把一条效果送进堆叠后，**剩下的条目整体偏向框内右侧**。
        ///
        /// 根因：`TriggerOrderRoot.Setup` 清容器只做 `QueueFree`（真正删除要到帧末），待删节点在
        /// **同一帧内仍然是容器的子节点**；`ArrangeOrderZone` 按 `GetChildren()` 数条数 ⇒ 服务端下一轮
        /// 刷新（`RebuildEntries` → `Setup`）时旧条目还挂着，条数被算成"旧的＋新的"，新条目分到后半排
        /// 的下标 ⇒ 整排只剩右侧一截（左侧那一截是待删的旧卡，帧末就消失）。删得越多偏得越远。
        ///
        /// 钉两件事：① 清容器必须**先 RemoveChild 再 QueueFree**（待删节点不得留在容器里被计数）；
        /// ② 刷新后剩余条目必须按"实际存活条数"整排居中。
        /// </summary>
        public void TestTriggerOrder_刷新后剩余条目整排居中()
        {
            var triggerScene = ResourceLoader.Load<PackedScene>("res://Scenes/Net/OnlineTriggerOrderWindow.tscn");
            Assert.IsNotNull(triggerScene, "OnlineTriggerOrderWindow.tscn 应可加载");
            var win = triggerScene.Instantiate<Script.UI.OnlineTriggerOrderWindow>();
            var root = win.GetNodeOrNull<Script.UI.TriggerOrderRoot>("RootControl");
            Assert.IsNotNull(root, "应存在 TriggerOrderRoot");
            var zone = win.OrderZoneContainer;
            Assert.IsNotNull(zone, "OrderZoneContainer 应可解析");
            zone.Size = new Vector2(792f, 152f);   // 场景未入树：显式给容器尺寸（等价于 8..800 / 30..182）

            List<Script.UI.TriggerEntryUI> Make(int count)
            {
                var list = new List<Script.UI.TriggerEntryUI>();
                for (int i = 0; i < count; i++)
                {
                    var e = new Script.UI.TriggerEntryUI();
                    e.Setup("触发" + i, "", false, i);
                    list.Add(e);
                }
                return list;
            }

            root.Setup(Make(6));   // 第一轮：6 条
            root.Setup(Make(3));   // 第二轮（服务端刷新，等同双击入堆叠后剩下的 3 条）

            Assert.AreEqual(3, zone.GetChildCount(),
                "清容器必须先 RemoveChild 再 QueueFree：待删节点不得留在容器里（帧末才消失，这一帧仍会被计数）");

            var live = new List<Script.UI.TriggerEntryUI>();
            foreach (var c in zone.GetChildren())
                if (c is Script.UI.TriggerEntryUI t && !t.IsQueuedForDeletion()) live.Add(t);
            Assert.AreEqual(3, live.Count, "容器里实际存活的条目应是 3 条");
            if (live.Count == 3)
            {
                Near(Script.UI.TriggerOrderRoot.EntryLeftX(0, 3, 792f), live[0].OffsetLeft,
                    "剩余 3 条必须按 3 条居中（若按 6 条算 ⇒ 整排被挤到右侧）");
                Near(Script.UI.TriggerOrderRoot.EntryLeftX(2, 3, 792f), live[2].OffsetLeft,
                    "最后一条必须落在 3 条排布的右端（不是 6 条排布的右端）");
            }
            win.Free();
        }

        /// <summary>
        /// 【2026-11-23】第二层守门：排布/命中/落点**只数存活条目**。
        ///
        /// `QueueFree()` 只是标记，节点在本帧内仍是容器的子节点。除了 <see cref="Script.UI.TriggerOrderRoot"/> 自己
        /// 清容器要"先摘再删"，任何别处留下的待删节点也不能被当成"还在列表里"——否则同样会把剩余条目算多、
        /// 整排挤到右侧（拖拽重排、PickEntryAt、落点下标共用这条口径）。
        /// 这里直接构造"只标删不摘除"的场景钉住它。
        /// </summary>
        public void TestTriggerOrder_排布只数存活条目()
        {
            var triggerScene = ResourceLoader.Load<PackedScene>("res://Scenes/Net/OnlineTriggerOrderWindow.tscn");
            var win = triggerScene.Instantiate<Script.UI.OnlineTriggerOrderWindow>();
            var root = win.GetNodeOrNull<Script.UI.TriggerOrderRoot>("RootControl");
            var zone = win.OrderZoneContainer;
            Assert.IsNotNull(root, "应存在 TriggerOrderRoot");
            Assert.IsNotNull(zone, "OrderZoneContainer 应可解析");
            zone.Size = new Vector2(792f, 152f);

            var entries = new List<Script.UI.TriggerEntryUI>();
            for (int i = 0; i < 4; i++)
            {
                var e = new Script.UI.TriggerEntryUI();
                e.Setup("触发" + i, "", false, i);
                entries.Add(e);
            }
            root.Setup(entries);

            entries[1].QueueFree();       // 只标删、不 RemoveChild（模拟别处留下的待删节点）
            root.ArrangeOrderZone();      // 重新排布：必须按"存活 3 条"算

            var live = new List<Script.UI.TriggerEntryUI>();
            foreach (var c in zone.GetChildren())
                if (c is Script.UI.TriggerEntryUI t && !t.IsQueuedForDeletion()) live.Add(t);
            Assert.AreEqual(3, live.Count, "存活条目应是 3 条（第 2 条已标删）");
            if (live.Count == 3)
            {
                Near(Script.UI.TriggerOrderRoot.EntryLeftX(0, 3, 792f), live[0].OffsetLeft,
                    "排布必须按存活条数（3 条）居中，待删节点不得占槽");
                Near(Script.UI.TriggerOrderRoot.EntryLeftX(2, 3, 792f), live[2].OffsetLeft,
                    "最后一条必须落在 3 条排布的右端");
                Assert.AreEqual(2, live[2].ZIndex, "层号按存活序号给（右卡压左卡），待删节点不得插队");
            }
            win.Free();
        }

        // ==================== ⑦【2026-10-27】决策面板 Web 红线：不得出现 SpinBox ====================

        /// <summary>
        /// 通用决策面板 `ChoicePromptPanel` 是 Web 导出的兜底 UI：`SpinBox` 在 Web 端
        /// （滚轮滚动页面/触摸设备无中键微调）手感极差，属于**渲染层红线**。
        ///
        /// 历史：`CurbMarks`（遏制分配）与 `CombatStrength`（战斗伤害分配）曾各挂一个 `SpinBox`；
        /// 2026-10-27 两处都改成 ± 按钮式逐次分配（`CurbMarks` 另有正式路径＝点选场上高亮地区）。
        /// 本用例钉住"面板里再也不能出现 `new SpinBox`"，防止后续新增 Kind 时又抄旧写法。
        /// </summary>
        public void TestChoicePanel_不得出现SpinBox_Web红线()
        {
            string src;
            using (var f = global::Godot.FileAccess.Open("res://Script/UI/ChoicePromptPanel.cs",
                       global::Godot.FileAccess.ModeFlags.Read))
            {
                Assert.IsNotNull(f, "必须能读到 ChoicePromptPanel.cs");
                src = f.GetAsText();
            }
            Assert.IsTrue(src.Contains("private void BuildCurbMarks"), "前置：遏制分配分支应仍在面板里（兜底）");
            Assert.IsTrue(src.Contains("private void BuildCombatStrength"), "前置：战斗对抗分支应仍在面板里（兜底）");
            Assert.IsFalse(src.Contains("new SpinBox"),
                "决策面板不得再使用 SpinBox（Web 红线）⇒ 用 ± 按钮逐次分配");
            Assert.IsFalse(src.Contains("SpinBox {"), "不允许任何 SpinBox 初始化写法");
        }
    }
}
