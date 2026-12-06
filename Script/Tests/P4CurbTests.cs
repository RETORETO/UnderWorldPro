using System.Collections.Generic;
using System.Threading.Tasks;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Interfaces;
using Script.Manager;
using Script.Net;

namespace Script.Tests
{
    /// <summary>
    /// 【P4·遏制X】回归（用户 2026-09 规则文本）：
    ///  · 底层减法唯一出口 `AreaManager.RemovePowerMark`（返回实际移除数、按现有量钳制、不影响对方）；
    ///  · **X ≥ 被遏制者标记总数 → 自动全清（不弹窗）**；
    ///  · **X &lt; 总数 → 被遏制者按地区分配**，**每地区上限＝该地区该玩家的标记数**；
    ///  · **被遏制者默认＝施术者的对手**（`自己` 为可选方位）；
    ///  · 三条决策路径：单机 `PromptCurbMarks` 逐次询问 / 联机 `ChoiceRequest.Kind.CurbMarks`（服务端权威复检）/
    ///    无 UI·网关时确定性兜底（按地区序号贪心）。
    /// </summary>
    public class P4CurbTests : TestRunner
    {
        /// <summary>记录请求并按脚本回答的网关（CurbMarks = 按脚本回分配；其余按默认）。</summary>
        private sealed class CurbGateway : IInputGateway
        {
            public readonly List<ChoiceRequest> Requests = new List<ChoiceRequest>();
            public List<string> AnswerUids = new List<string>();
            public List<int> AnswerAmounts = new List<int>();
            public bool CancelCurb;

            public Task<ChoiceResult> RequestChoice(int playerId, ChoiceRequest req)
            {
                Requests.Add(req);
                if (req.RequestKind == ChoiceRequest.Kind.SelectTriggerOrder)
                {
                    var r0 = new ChoiceResult { RequestId = req.RequestId, Cancelled = false };
                    for (int i = 0; i < (req.OptionUids?.Count ?? 0); i++) r0.SelectedIndices.Add(i);
                    return Task.FromResult(r0);
                }
                if (req.RequestKind == ChoiceRequest.Kind.CurbMarks)
                {
                    if (CancelCurb) return Task.FromResult(new ChoiceResult { RequestId = req.RequestId, Cancelled = true });
                    var r = new ChoiceResult { RequestId = req.RequestId, Cancelled = false };
                    r.SelectedUids.AddRange(AnswerUids);
                    r.SelectedAmounts.AddRange(AnswerAmounts);
                    return Task.FromResult(r);
                }
                return Task.FromResult(new ChoiceResult { RequestId = req.RequestId, Cancelled = false });
            }

            public bool HasCurbRequest => Requests.Exists(r => r.RequestKind == ChoiceRequest.Kind.CurbMarks);
            public ChoiceRequest CurbRequest => Requests.Find(r => r.RequestKind == ChoiceRequest.Kind.CurbMarks);
        }



        // ==================== 装配辅助 ====================

        private static GameInitializer NewGame(int areas = 2)
        {
            var game = new GameInitializer { DebugSeed = 53 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            return game;
        }

        private static List<string> Areas(GameInitializer game) => game.AreaManager.GetOrderedAreaUids();

        private static PlayerCardData Probe(string uid)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = 1,
                CategoryFlag = CardCategory.Character, Defense = 1,
            };
            tmpl._effectsInjected = true;
            return tmpl;
        }

        private static CardInstance Source(GameInitializer game, int controllerId = 1)
            => game.CardManager.CreateCardInstance(Probe($"T_curb_src_{controllerId}"), controllerId);

        /// <summary>遏制效果（事务口径：无目标、条件恒真）。</summary>
        private static EffectData CurbEffect(string id, string x, string who = null)
        {
            var args = new Array<string> { x };
            if (who != null) args.Add(who);
            return new EffectData
            {
                EffectId = id,
                Timing = EffectTiming.OnSorceryCast,
                Target = new TargetSpec { NeedsSelection = false },
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.Curb, Args = args } },
            };
        }

        // ==================== ① RemovePowerMark：底层减法 ====================

        public void TestP4_遏制_RemovePowerMark返回实际移除数并钳制()
        {
            var game = NewGame(2);
            var areas = Areas(game);

            game.AreaManager.AddPowerMark(areas[0], 2, 3);
            Assert.AreEqual(3, game.AreaManager.GetPowerMark(areas[0], 2), "前置：玩家2 在地区1 有 3 个标记");

            Assert.AreEqual(1, game.AreaManager.RemovePowerMark(areas[0], 2, 1), "移除 1 个 → 返回实际移除 1");
            Assert.AreEqual(2, game.AreaManager.GetPowerMark(areas[0], 2), "剩余 2 个");

            Assert.AreEqual(2, game.AreaManager.RemovePowerMark(areas[0], 2, 9), "请求超量 → 按现有量钳制（返回 2）");
            Assert.AreEqual(0, game.AreaManager.GetPowerMark(areas[0], 2), "已全清");
            Assert.AreEqual(0, game.AreaManager.RemovePowerMark(areas[0], 2, 1), "无标记可移除 → 返回 0（不会变负）");

            Assert.AreEqual(0, game.AreaManager.RemovePowerMark("no_such_area", 2, 1), "未知地区 → 0");
            Assert.AreEqual(0, game.AreaManager.RemovePowerMark(areas[0], 2, 0), "数量 0 → 0");
            Assert.AreEqual(0, game.AreaManager.RemovePowerMark(areas[0], 0, 1), "非法玩家 → 0");
        }

        /// <summary>遏制是**纯移除**：只减被遏制者自己的标记，不影响对方（与 `AddPowerMark` 的净差抵扣语义不同）。</summary>
        public void TestP4_遏制_只移除被遏制者的标记()
        {
            var game = NewGame(2);
            var areas = Areas(game);

            // 两个地区分开放置，避免 AddPowerMark 的"新增量先抵扣对方"逻辑互相抵消
            game.AreaManager.AddPowerMark(areas[0], 1, 2);   // 玩家1：地区1
            game.AreaManager.AddPowerMark(areas[1], 2, 3);   // 玩家2：地区2

            game.AreaManager.RemovePowerMark(areas[1], 2, 2);

            Assert.AreEqual(2, game.AreaManager.GetPowerMark(areas[0], 1), "玩家1 的标记不受影响");
            Assert.AreEqual(1, game.AreaManager.GetPowerMark(areas[1], 2), "玩家2 被移除了 2 个");
        }

        // ==================== ② X ≥ 总数 → 自动全清（不弹窗） ====================

        public void TestP4_遏制_X不小于总数时自动全清不弹窗()
        {
            var game = NewGame(2);
            var gateway = new CurbGateway();
            game.SetInputGateway(gateway);
            var areas = Areas(game);

            game.AreaManager.AddPowerMark(areas[0], 2, 2);
            game.AreaManager.AddPowerMark(areas[1], 2, 1);
            Assert.AreEqual(3, CurbRule.TotalMarks(game.AreaManager, 2), "前置：玩家2 共 3 个标记");

            EffectEngine.Instance.ResolveEffect(CurbEffect("T_curb_all", "3"), Source(game), null);

            Assert.AreEqual(0, game.AreaManager.GetPowerMark(areas[0], 2), "X=总数 → 全部清除（地区1）");
            Assert.AreEqual(0, game.AreaManager.GetPowerMark(areas[1], 2), "X=总数 → 全部清除（地区2）");
            Assert.IsFalse(gateway.HasCurbRequest, "X ≥ 总数 → 自动全清，**不弹窗/不下发决策请求**");
        }

        public void TestP4_遏制_X大于总数也自动全清()
        {
            var game = NewGame(2);
            var gateway = new CurbGateway();
            game.SetInputGateway(gateway);
            var areas = Areas(game);
            game.AreaManager.AddPowerMark(areas[0], 2, 2);

            EffectEngine.Instance.ResolveEffect(CurbEffect("T_curb_over", "7"), Source(game), null);

            Assert.AreEqual(0, game.AreaManager.GetPowerMark(areas[0], 2), "X 超过总数 → 仍全清（不会溢出）");
            Assert.IsFalse(gateway.HasCurbRequest, "X ≥ 总数 → 不询问");
        }

        // ==================== ③ X < 总数 → 被遏制者按地区分配 ====================

        public void TestP4_遏制_X小于总数时联机按回包分配()
        {
            var game = NewGame(2);
            var gateway = new CurbGateway();
            game.SetInputGateway(gateway);
            var areas = Areas(game);

            game.AreaManager.AddPowerMark(areas[0], 2, 2);
            game.AreaManager.AddPowerMark(areas[1], 2, 2);
            Assert.AreEqual(4, CurbRule.TotalMarks(game.AreaManager, 2), "前置：玩家2 共 4 个标记");

            // 被遏制者（玩家2）选择：从地区2 移除 2 个
            gateway.AnswerUids = new List<string> { areas[1] };
            gateway.AnswerAmounts = new List<int> { 2 };

            EffectEngine.Instance.ResolveEffect(CurbEffect("T_curb_split", "2"), Source(game, 1), null);

            Assert.IsTrue(gateway.HasCurbRequest, "X < 总数 → 应下发遏制分配决策请求");
            var req = gateway.CurbRequest;
            Assert.AreEqual(2, req.PlayerId, "被遏制者默认＝施术者的对手（玩家2）");
            Assert.AreEqual(2, req.Amount, "请求携带 X");
            Assert.AreEqual(2, req.OptionUids.Count, "候选=该玩家有标记的全部地区");
            Assert.AreEqual(2, req.OptionMaxAmounts[0], "每地区上限＝该地区标记数（地区1）");
            Assert.AreEqual(2, req.OptionMaxAmounts[1], "每地区上限＝该地区标记数（地区2）");

            Assert.AreEqual(2, game.AreaManager.GetPowerMark(areas[0], 2), "未被选中的地区不受影响");
            Assert.AreEqual(0, game.AreaManager.GetPowerMark(areas[1], 2), "按回包从地区2 移除 2 个");
        }

        /// <summary>服务端权威复检：回包超过每地区上限 → 按上限钳制；回包总量超过 X → 按 X 钳制。</summary>
        public void TestP4_遏制_回包超上限与超总量被服务端钳制()
        {
            var game = NewGame(2);
            var gateway = new CurbGateway();
            game.SetInputGateway(gateway);
            var areas = Areas(game);

            game.AreaManager.AddPowerMark(areas[0], 2, 2);
            game.AreaManager.AddPowerMark(areas[1], 2, 3);   // 总数 5，遏制 2

            // 非法回包：地区1 要 9 个（上限 2）、地区2 要 9 个（上限 3）→ 总量也不得超过 X=2
            gateway.AnswerUids = new List<string> { areas[0], areas[1] };
            gateway.AnswerAmounts = new List<int> { 9, 9 };

            EffectEngine.Instance.ResolveEffect(CurbEffect("T_curb_clamp", "2"), Source(game, 1), null);

            int removed = (2 - game.AreaManager.GetPowerMark(areas[0], 2)) + (3 - game.AreaManager.GetPowerMark(areas[1], 2));
            Assert.AreEqual(2, removed, "服务端复检后总移除量必须正好等于 X（超量被钳制）");
            Assert.AreEqual(0, game.AreaManager.GetPowerMark(areas[0], 2), "地区1 按其上限 2 钳制后清空");
            Assert.AreEqual(3, game.AreaManager.GetPowerMark(areas[1], 2), "已用满 X，地区2 不再被移除");
        }

        /// <summary>主动确认的分配全部无效时，不能代玩家扣标志。</summary>
        [Scenario("SCN-CURB-ACTIVE-INVALID-REJECTED")]
        public void TestP4_遏制_主动确认全非法不扣标志()
        {
            var game = NewGame(2);
            var gateway = new CurbGateway();
            game.SetInputGateway(gateway);
            var areas = Areas(game);

            game.AreaManager.AddPowerMark(areas[0], 2, 2);
            game.AreaManager.AddPowerMark(areas[1], 2, 2);

            gateway.AnswerUids = new List<string> { "no_such_area" };
            gateway.AnswerAmounts = new List<int> { 2 };

            EffectEngine.Instance.ResolveEffect(CurbEffect("T_curb_bad", "2"), Source(game, 1), null);

            Assert.AreEqual(2, game.AreaManager.GetPowerMark(areas[0], 2), "主动确认没有合法分配，不得代扣");
            Assert.AreEqual(2, game.AreaManager.GetPowerMark(areas[1], 2));
        }

        public void TestP4_遏制_回包取消按确定性兜底()
        {
            var game = NewGame(2);
            var gateway = new CurbGateway { CancelCurb = true };
            game.SetInputGateway(gateway);
            var areas = Areas(game);

            game.AreaManager.AddPowerMark(areas[0], 2, 1);
            game.AreaManager.AddPowerMark(areas[1], 2, 3);

            EffectEngine.Instance.ResolveEffect(CurbEffect("T_curb_cancel", "2"), Source(game, 1), null);

            Assert.AreEqual(0, game.AreaManager.GetPowerMark(areas[0], 2), "取消 → 兜底先按地区序号填满（地区1 的 1 个）");
            Assert.AreEqual(2, game.AreaManager.GetPowerMark(areas[1], 2), "剩余 1 个从地区2 移除");
        }

        // ==================== ⑤ 被遏制者方位 ====================

        public void TestP4_遏制_默认被遏制者是施术者对手()
        {
            var game = NewGame(2);
            var gateway = new CurbGateway();
            game.SetInputGateway(gateway);
            var areas = Areas(game);

            game.AreaManager.AddPowerMark(areas[0], 1, 2);   // 施术者（玩家1）
            game.AreaManager.AddPowerMark(areas[1], 2, 2);   // 对手（玩家2）
            gateway.AnswerUids = new List<string> { areas[1] };
            gateway.AnswerAmounts = new List<int> { 1 };

            // 施术者=玩家1，被遏制者缺省=对手（玩家2）；X=1 < 对手总数 2 → 走分配询问
            EffectEngine.Instance.ResolveEffect(CurbEffect("T_curb_default", "1"), Source(game, 1), null);

            Assert.AreEqual(2, game.AreaManager.GetPowerMark(areas[0], 1), "施术者自己的标记绝不被移除");
            Assert.AreEqual(1, game.AreaManager.GetPowerMark(areas[1], 2), "被遏制者（对手）的标记被移除 1 个");
            Assert.IsNotNull(gateway.CurbRequest, "X < 总数 → 应下发遏制分配请求");
            Assert.AreEqual(2, gateway.CurbRequest.PlayerId, "遏制请求发给对手（玩家2）");
        }

        public void TestP4_遏制_可指定遏制自己()
        {
            var game = NewGame(2);
            var gateway = new CurbGateway();
            game.SetInputGateway(gateway);
            var areas = Areas(game);

            game.AreaManager.AddPowerMark(areas[0], 1, 2);
            game.AreaManager.AddPowerMark(areas[1], 2, 2);
            gateway.AnswerUids = new List<string> { areas[0] };
            gateway.AnswerAmounts = new List<int> { 1 };

            EffectEngine.Instance.ResolveEffect(CurbEffect("T_curb_self", "1", "自己"), Source(game, 1), null);

            Assert.IsNotNull(gateway.CurbRequest, "X < 总数 → 应下发遏制分配请求");
            Assert.AreEqual(1, gateway.CurbRequest.PlayerId, "『自己』= 施术者（玩家1）");
            Assert.AreEqual(1, game.AreaManager.GetPowerMark(areas[0], 1), "施术者自己的标记被移除 1 个");
            Assert.AreEqual(2, game.AreaManager.GetPowerMark(areas[1], 2), "对手标记不变");
        }

        /// <summary>被遏制者没有任何标记 → 无操作、不发请求（X ≥ 0 全清也算空操作）。</summary>
        public void TestP4_遏制_被遏制者无标记时无操作()
        {
            var game = NewGame(2);
            var gateway = new CurbGateway();
            game.SetInputGateway(gateway);
            var areas = Areas(game);
            game.AreaManager.AddPowerMark(areas[0], 1, 2);

            EffectEngine.Instance.ResolveEffect(CurbEffect("T_curb_none", "1"), Source(game, 1), null);

            Assert.IsFalse(gateway.HasCurbRequest, "被遏制者（玩家2）无标记 → 不询问");
            Assert.AreEqual(2, game.AreaManager.GetPowerMark(areas[0], 1), "施术者标记不变");
        }

        // ==================== ⑥ 动词接线 ====================

        /// <summary>`ActionVerb.Curb` 应真正接到 `CurbRule`（Args=[X, 被遏制者] 解析正确）。</summary>
        public void TestP4_遏制_动词接线生效()
        {
            var game = NewGame(2);
            var areas = Areas(game);
            game.AreaManager.AddPowerMark(areas[0], 2, 4);

            EffectEngine.Instance.ResolveEffect(CurbEffect("T_curb_verb", "1"), Source(game, 1), null);

            Assert.AreEqual(3, game.AreaManager.GetPowerMark(areas[0], 2), "遏制1 → 无 UI 时确定性兜底移除 1 个");
        }

        // ==================== ⑦【2026-10-27 用户口径】遏制分配＝点选场上高亮地区（源码契约） ====================

        private static string ReadSource(string resRelative)
        {
            using var f = global::Godot.FileAccess.Open("res://" + resRelative,
                global::Godot.FileAccess.ModeFlags.Read);
            return f == null ? string.Empty : f.GetAsText();
        }

        /// <summary>
        /// 用户口径：遏制X 的分配**改成点选场上高亮地区**（不要再弹数值框）。
        ///
        /// 为什么是源码契约而不是行为断言：这条链路要真场景树（`AreaSlot` 命中 / `TargetSelectionWindow`
        /// 多选态 / 点击派发），headless 里无法合成"点地区"的原生 GUI 事件（同 `ArenaInputFocusTests` 第 ③ 条）。
        /// 故锚住**唯一实现入口与关键接线**，防止回潮成 SpinBox：
        ///   ① `ArenaOl` 的分发表必须把 `Kind.CurbMarks` 接到 `OpenOnlineCurbMarksWindow`；
        ///   ② 左键 = `BumpAreaAllocation(uid, +1)`、右键 = `BumpAreaAllocation(uid, -1)`（场上点选）。
        ///      【NP79·2026-11-21】原 `BumpOnlineCurbMark` 已随"遏制/生成共用同一份分配状态机"改名，
        ///      语义未变（左键 +1 / 右键 −1）；本断言随实现改名同步，仍守"点地区即增减"这条。
        ///   ③ 地区槽位有"已移除 n"角标（`AreaSlot.SetPickBadge`）；
        ///   ④ 通用面板 `BuildCurbMarks` 兜底**不再含 `SpinBox`**（Web 红线），改为 ± 按钮。
        /// </summary>
        public void TestP4_遏制_分配改为点选场上高亮地区_源码契约()
        {
            string arena = ReadSource("Script/UI/ArenaOl.cs");
            Assert.IsFalse(string.IsNullOrEmpty(arena), "必须能读到 ArenaOl.cs");
            Assert.IsTrue(arena.Contains("Kind.CurbMarks"),
                "ArenaOl 的分发表必须显式处理 Kind.CurbMarks");
            Assert.IsTrue(arena.Contains("OpenOnlineCurbMarksWindow(req)"),
                "Kind.CurbMarks 必须接到 OpenOnlineCurbMarksWindow（场上点选），不得直接落到通用面板");
            Assert.IsTrue(arena.Contains("BumpAreaAllocation(uid, +1)"),
                "左键点地区必须 +1（BumpAreaAllocation(uid, +1)）");
            Assert.IsTrue(arena.Contains("BumpAreaAllocation(uid, -1)"),
                "右键点地区必须 −1（BumpAreaAllocation(uid, -1)）");
            Assert.IsTrue(arena.Contains("slot.SetPickBadge("),
                "地区槽位必须显示『已移除 n』角标（AreaSlot.SetPickBadge）");
            Assert.IsTrue(arena.Contains("OpenMultiPick("),
                "必须复用 TargetSelectionWindow 的多选态（与 FieldMultiPick 同一套窗）");

            string slot = ReadSource("Script/UI/AreaSlot.cs");
            Assert.IsTrue(slot.Contains("public void SetPickBadge(string text)"),
                "AreaSlot 必须提供计数角标 API");
            Assert.IsTrue(slot.Contains("Name = \"PickBadge\""),
                "角标必须用固定节点名（便于排查）");

            string panel = ReadSource("Script/UI/ChoicePromptPanel.cs");
            // 【NP79·2026-11-21】兜底的**实现**已抽成 `BuildAreaAllocation(request, curb)`（遏制与"按地区分配"共用），
            // `BuildCurbMarks` 退化成一行转发 ⇒ 断言锚到实现体（4000 字符窗口在转发之后再取会漏掉 ± 按钮）。
            Assert.IsTrue(panel.Contains("private void BuildCurbMarks"),
                "ChoicePromptPanel 必须保留 BuildCurbMarks 兜底入口");
            int at = panel.IndexOf("private void BuildAreaAllocation", System.StringComparison.Ordinal);
            Assert.IsTrue(at >= 0, "ChoicePromptPanel 必须有分配兜底实现（BuildAreaAllocation）");
            string body = panel.Substring(at, System.Math.Min(6000, panel.Length - at));
            Assert.IsFalse(body.Contains("new SpinBox"),
                "遏制分配的兜底面板**不得再用 SpinBox**（Web 红线：滚轮/触摸手感差）");
            Assert.IsTrue(body.Contains("minus.Pressed") && body.Contains("plus.Pressed"),
                "兜底面板必须是 ± 按钮式逐次分配");
            Assert.IsTrue(body.Contains("confirm.Disabled = total < need"),
                "兜底面板必须『分配满 X 才能确认』");
        }
    }
}
