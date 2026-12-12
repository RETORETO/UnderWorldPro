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
    /// 【K11】"可选支付"两条通道，按用户 2026-09 口径分别锁定：
    ///
    ///  **① 结算时的数值输入（既有 K11）**：`PayOptional{默认,最小,最大}` 作为**动作**在结算时执行——
    ///  弹**数值输入框**（输入的数字即为 N）→ 支付则扣 N 并继续后续动作；不支付/N=0/费用不足 →
    ///  不扣费且其后标了 `ThenDependent` 的『若你如此做』从属段跳过（`_priorSegmentFailed`）。单机
    ///  `（已删除的）IGameUIHooks.PromptNumberInput`（动作链挂起续算）；联机 `ChoiceRequest.Kind.NumberInput`；
    ///  无 UI → 确定性兜底＝不支付。覆盖卡：**JC100 尖牙幻象**。
    ///
    ///  **② 触发入堆叠前的可选固定费用（2026-09 用户口径 JC061 修）**：`EffectData.OptionalPayCost=N` ——
    ///  这是"**额外费用**"性质：在**触发入堆叠之前**问一次"**是否支付 N**"（**只有是/否两个选项，
    ///  不需要输入金额**，选"是"就付 N）；**不支付 ⇒ 该触发不入堆叠**（整条效果不结算、也不扣费）；
    ///  **费用不足 → 不弹窗**，直接按"不支付"处理；放弃整条效果由**触发排序窗**负责（费用窗无"取消"）。
    ///  收口＝`TurnManager.EnsureOptionalPayThenPush` / `...Async`（位置在取目标之后、`PushTriggerToStack`
    ///  之前）。单机 `（已删除的）IGameUIHooks.PromptOptionalPay`；联机 `ChoiceRequest.Kind.ForceChoice` 两按钮列表；
    ///  无 UI/无网关 → 兜底＝不支付。覆盖卡：**JC061 危机处理特派小组**。
    ///  用户实测报障原文："JC061 的消灭暗藏者的支付①是**额外费用**，玩家把 JC061 加入堆叠时候就要
    ///  弹出选择是否支付。不支付的话结算时不结算。此外支付弹窗只需要**是否两个选项**，不需要输入支付的
    ///  费用，选是就支付①费。这里可能**用错了选择弹窗**。"
    /// </summary>
    public class P3OptionalPayTests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/JC/";

        private static GameInitializer NewGame(int areas = 2)
        {
            var game = new GameInitializer { DebugSeed = 113 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            return game;
        }

        private static PlayerCardData Load(string fileName)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(Dir + fileName + ".tres");
            if (tmpl != null) CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static List<string> Areas(GameInitializer game) => game.AreaManager.GetOrderedAreaUids();

        private static PlayerCardData Probe(string uid, CardCategory category = CardCategory.Character)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = 0,
                CategoryFlag = category, Defense = 1,
            };
            tmpl._effectsInjected = true;
            return tmpl;
        }

        /// <summary>给玩家放 n 张资产（提供无色费用与颜色忠诚）。</summary>
        private static void GiveAssets(GameInitializer game, int playerId, int n, CardColor color)
        {
            for (int i = 0; i < n; i++)
            {
                var tmpl = Probe($"TS_op_asset_{playerId}_{i}", CardCategory.Attachment);
                tmpl.Colors.Add(color);
                var asset = game.CardManager.CreateCardInstance(tmpl, playerId);
                game.ZoneManager.MoveToAsset(asset, playerId);
            }
        }

        private static EffectData FindEffect(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        // ==================== ① 结构 ====================

        public void TestOptionalPay_JC061结构()
        {
            var tmpl = Load("JC061_weijichulitepaixiaozu");
            Assert.IsNotNull(tmpl, "JC061 模板应可加载");

            // 【2026-11】"进入一个地区"拆成两条互斥时机（见卡脚本注释）：
            //   ① EnterTrigger＝进场（含暗藏者翻正）；② OnMove（受限）＝地区间移动（机动/夺控）。
            var e = FindEffect(tmpl, "JC061_1_PayToDestroyCovertOnEnter");
            Assert.IsNotNull(e, "JC061 应有『支付1 → 消灭目标暗藏者』的**进场**变体");
            Assert.AreEqual(EffectTiming.EnterTrigger, e.Timing,
                "进场变体：常规进场触发时点（手牌/堆叠进场、暗藏者翻正都覆盖）");
            Assert.IsFalse(e.OnMoveFromAreaOnly, "进场变体不受『仅地区间移动』门禁");
            Assert.AreEqual(TargetKind.Covert, e.Target.Kind, "目标＝暗藏者");
            Assert.IsTrue(e.Target.IsLocalZone, "限该地区");
            // 【2026-09 用户口径·修】"支付1"＝**额外费用**（入堆叠前问是/否），不再是结算时的 `PayOptional` 动作
            Assert.AreEqual(1, e.OptionalPayCost, "费用＝可选固定 1（入堆叠前询问『是否支付 1』）");
            Assert.AreEqual(1, e.Actions.Count, "动作只剩『消灭』（支付改为入堆叠前的可选费用，不再占动作位）");
            Assert.AreEqual(ActionVerb.Destroy, e.Actions[0].Verb, "动作＝消灭");

            var move = FindEffect(tmpl, "JC061_2_PayToDestroyCovertOnMove");
            Assert.IsNotNull(move, "JC061 应有**移动**变体（机动/夺控后仍能触发）");
            Assert.AreEqual(EffectTiming.OnMove, move.Timing, "移动变体时机＝OnMove（位置变更之后）");
            Assert.IsTrue(move.OnMoveFromAreaOnly,
                "移动变体只处理『从另一个地区移动而来』——否则打出（会同时发 EnterTrigger 与 OnMove）会**双触发**");
            Assert.AreEqual(1, move.OptionalPayCost, "移动变体同样是可选固定费用 1");
        }

        // ==================== ② JC061：**入堆叠前**问『是否支付1』（是/否两选项） ====================
        // 口径（用户 2026-09）：支付＝额外费用，在**加入堆叠之前**问；不支付 ⇒ 该触发**不入堆叠**
        // （结算时自然什么都不发生）；放弃整条效果请用**触发排序窗**，费用窗不提供"取消"。

        /// <summary>把 JC061 摆到「进场地已有暗藏者」的场景，走**生产路径**（进场 → 收集 → 取目标 → 问支付）。</summary>
        private static CardInstance SetupJC061EnterWithCovert(GameInitializer game, out CardInstance unit,
            bool giveAssets = true, string covertUid = "TS_op_cov")
        {
            string area = Areas(game)[0];
            if (giveAssets) GiveAssets(game, 1, 3, (CardColor)4);   // JC061 颜色忠诚 4:2 → 3 张同色资产够

            var covert = game.CardManager.CreateCardInstance(Probe(covertUid), 2);
            game.ZoneManager.MoveToArea(covert, area, 2);
            covert.SetCovert(true);

            game.TurnManager.SetTriggerView(new PushAllTriggerView());
            unit = game.CardManager.CreateCardInstance(Load("JC061_weijichulitepaixiaozu"), 1);
            return covert;
        }

        // 【① 支付 / ② 不支付 两条已删】与 ④ 段的 `联机_两选项回包支付则消灭` / `联机_回包不支付则不入堆叠`
        // 是**同场景、同卡、同断言**的两套实现（都验"入堆叠前问一次是否支付 1 → 扣费/不扣费 → 入堆叠/不入堆叠"）；
        // 保留走网关的那一份，因为它验的是服务端真实下发的 `Kind.ForceChoice` 协议（含"只有两个按钮、无取消"）。

        /// <summary>③ 费用不足：**不下发请求**、直接按"不支付"处理（该触发不入堆叠；绝不替玩家花钱）。</summary>
        public void TestOptionalPay_JC061费用不足不下发请求()
        {
            var game = NewGame();
            var gw = new OptionalPayGateway { Pay = true };   // 即使网关"愿意付"，也不该被问到
            game.SetInputGateway(gw);

            var covert = SetupJC061EnterWithCovert(game, out var unit, giveAssets: false, covertUid: "TS_op_cov3");
            Assert.AreEqual(0, game.PlayerManager.GetAvailableMana(1), "前置：玩家当前可用费用＝0");
            game.ZoneManager.MoveToArea(unit, Areas(game)[0], 1);

            int payAsks = 0;
            foreach (var r in gw.Requests)
                if (r.RequestKind == Script.Net.ChoiceRequest.Kind.ForceChoice) payAsks++;
            Assert.AreEqual(0, payAsks, "付不起 1 → **不下发『是否支付』请求**");
            Assert.IsTrue(game.StackManager.IsEmpty, "付不起 → 该触发不入堆叠");
            Assert.AreEqual(CardZone.AreaZone, covert.CurrentZone, "目标暗藏者仍在场上");
        }

        /// <summary>④ 无 UI（headless）→ 确定性兜底＝不支付（绝不替玩家花钱），该触发不入堆叠。</summary>
        public void TestOptionalPay_JC061无UI兜底不支付()
        {
            var game = NewGame();

            var covert = SetupJC061EnterWithCovert(game, out var unit, covertUid: "TS_op_cov4");
            int manaBefore = game.PlayerManager.GetAvailableMana(1);
            game.ZoneManager.MoveToArea(unit, Areas(game)[0], 1);

            Assert.AreEqual(manaBefore, game.PlayerManager.GetAvailableMana(1), "兜底不扣费");
            Assert.IsTrue(game.StackManager.IsEmpty, "兜底 → 不入堆叠");
            Assert.AreEqual(CardZone.AreaZone, covert.CurrentZone, "兜底不消灭");
        }

        // ==================== ②b JC061：**移动到另一地区**时触发，且目标是**新地区**的暗藏者 ====================
        // 回归（P1 缺陷）：原挂 `ManeuverTrigger`（＝对抗前窗口打开时、移动尚未发生）且被判成"取目标地区"，
        // 效果实际变成"消灭**移动前**地区（＝离开的地区）的暗藏者"，与卡文"进入一个地区…消灭位于**该地区**的
        // 目标暗藏者"不符。现挂 `OnMove`（位置变更**之后**广播，带 `SourceAreaAtTrigger`＝新地区）。

        /// 【B-JC061-1】报障原话：「没触发」——① 机动前缀原先完全没登记；② 进场只挂 `OnMove`，现身/翻正不发 `OnMove`。
        [Scenario("SCN-JC-ADMIT-061-MOVED")]
        public void TestOptionalPay_JC061移动后针对新地区触发()
        {
            var game = NewGame();
            var areas = Areas(game);
            GiveAssets(game, 1, 3, (CardColor)4);          // JC061 颜色忠诚 4:2

            var gw = new OptionalPayGateway { Pay = true };                 // 支付 1
            game.SetInputGateway(gw);
            game.TurnManager.SetTriggerView(new PushAllTriggerView());

            var unit = game.CardManager.CreateCardInstance(Load("JC061_weijichulitepaixiaozu"), 1);
            game.ZoneManager.MoveToArea(unit, areas[0], 1);   // 先进场（此时旧/新地区都还没有暗藏者）

            // 旧地区（出发地）与新地区（目的地）各放一个暗藏者
            var oldCovert = game.CardManager.CreateCardInstance(Probe("TS_op_jc061_old", CardCategory.Character), 2);
            game.ZoneManager.MoveToArea(oldCovert, areas[0], 2);
            oldCovert.SetCovert(true);
            var newCovert = game.CardManager.CreateCardInstance(Probe("TS_op_jc061_new", CardCategory.Character), 2);
            game.ZoneManager.MoveToArea(newCovert, areas[1], 2);
            newCovert.SetCovert(true);

            int manaBefore = game.PlayerManager.GetAvailableMana(1);
            int asksBefore = CountPayAsks(gw);

            game.CardManager.MoveCardToArea(unit, areas[1]);   // 移动到新地区 → 广播 OnMove

            Assert.IsFalse(game.StackManager.IsEmpty, "『进入一个地区』应已收集触发并入堆叠");
            Assert.AreEqual(1, CountPayAsks(gw) - asksBefore, "入堆叠前询问了一次是否支付 1");
            Assert.AreEqual(manaBefore - 1, game.PlayerManager.GetAvailableMana(1), "支付 1 费");

            ResolveStackOnce(game);

            Assert.AreEqual(CardZone.Graveyard, newCovert.CurrentZone,
                "消灭的是**新进入地区**的暗藏者（回归：旧实现会打到出发地）");
            Assert.AreEqual(CardZone.AreaZone, oldCovert.CurrentZone,
                "出发地（移动前所在地区）的暗藏者不受影响");
        }

        /// <summary>
        /// 【2026-09 用户口径·修复】JC061 卡面 [前缀] 的**『机动』必须登记**（卡文"**机动** 触发：当危机处理特派小组
        /// 进入一个地区时…"）：`机动` 是对抗前窗口的动作（`ManeuverTrigger` + `Move` + 目标地区），
        /// 与后半段 `OnMove` 触发是**两条独立效果**。
        /// 用户实测报障："JC061 的机动效果没有触发"——根因＝只写了 `OnMove` 触发，**`机动` 关键词从未登记**
        /// （`.tres` 不承载关键词，关键词一律由卡脚本写进 `EffectDataList`，见 JC014/JC023 同款）
        /// ⇒ 对抗前窗口收集不到本卡任何效果，玩家根本没有"机动过去"这个动作可用。
        /// </summary>
        [Scenario("SCN-JC-ADMIT-061-MOVE")]
        public void TestOptionalPay_JC061机动前缀已登记并在对抗前收集()
        {
            var tmpl = Load("JC061_weijichulitepaixiaozu");
            Assert.IsNotNull(tmpl, "JC061 模板应可加载");

            // ① 结构：存在『机动』（ManeuverTrigger + Move + 取地区目标）
            EffectData maneuver = null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.Timing == EffectTiming.ManeuverTrigger) { maneuver = e; break; }
            Assert.IsNotNull(maneuver, "JC061 应有『机动』效果（ManeuverTrigger）");
            Assert.AreEqual(TargetKind.Area, maneuver.Target.Kind, "机动目标＝地区");
            Assert.IsTrue(maneuver.Target.NeedsSelection, "机动需要选地区");
            Assert.AreEqual(ActionVerb.Move, maneuver.Actions[0].Verb, "机动动作＝移动");

            // ② 行为：生产路径 —— 对抗前优先权窗口真的把本卡的『机动』收集入堆叠
            var game = NewGame();
            string area = Areas(game)[0];
            game.TurnManager.SetTriggerView(new PushAllTriggerView());

            var unit = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.MoveToArea(unit, area, 1);

            AdvanceToPhase(game, global::TurnManager.TurnPhase.PreCombat);

            Assert.IsNotNull(FindEntryPrefix(game, "JC061_0_Maneuver"),
                "对抗前窗口应收集到 JC061 的『机动』并入堆叠（修复前：一条也没有 ⇒ 机动不触发）");
        }

        public void TestOptionalPay_JC100结构()        {
            var tmpl = Load("JC100_jianyahuanxiang");
            Assert.IsNotNull(tmpl, "JC100 模板应可加载");
            var e = FindEffect(tmpl, "JC100_3_PayToWeakenSealingHost");
            Assert.IsNotNull(e, "JC100 应有『被封印时支付1 → 该角色-1防御』效果");
            Assert.AreEqual(EffectTiming.OnSealed, e.Timing, "时机＝被封印时");
            Assert.AreEqual("TriggerBySelf", e.Condition.Predicate, "条件＝本方封印动作");
            Assert.AreEqual("直到回合结束", e.Duration, "时效＝直到回合结束");
            // 【2026-10 用户口径】"支付1"＝**发动能力时**的额外费用（入堆叠前问是/否，两选项）
            Assert.AreEqual(1, e.OptionalPayCost, "费用＝发动时的可选固定 1（入堆叠前问『是否支付 1』）");
            Assert.AreEqual(1, e.Actions.Count, "动作只剩『-1 防御』（支付不再占结算动作位）");
            Assert.AreEqual(ActionVerb.Gain, e.Actions[0].Verb, "动作＝获得（-1防御）");
            Assert.AreEqual("-1", e.Actions[0].Args[1], "防御 -1");
            Assert.AreEqual("封印宿主", e.Actions[0].Args[2], "主体＝封印宿主（『该角色』）");
        }

        // ==================== ③ JC100：被封印时支付 → 封印宿主 -1 防御（直到回合结束） ====================

        /// <summary>
        /// 【2026-10 用户口径】支付发生在**发动能力时**（封印动作 → 入堆叠之前问是/否）：
        /// 生产路径 `SealCard` 一趟走完后 ⇒ 已问一次"是否支付 1"、费用已扣、触发已入堆叠，
        /// 而**效果尚未结算**（宿主防御还没变）；随后结算才 -1 防御。
        /// </summary>
        public void TestOptionalPay_JC100支付则宿主减防御()
        {
            var game = NewGame();
            string area = Areas(game)[0];
            GiveAssets(game, 1, 3, (CardColor)5);   // JC100 颜色忠诚 5:1

            var hostTmpl = Probe("TS_op_host");
            hostTmpl.Defense = 3;   // 3 防御：-1 后可观察（1 防御会被减到 0 而死亡，死亡由行为批次用例覆盖）
            var host = game.CardManager.CreateCardInstance(hostTmpl, 2);
            game.ZoneManager.MoveToArea(host, area, 2);
            int defBefore = host.CurrentDefense;

            var fang = game.CardManager.CreateCardInstance(Load("JC100_jianyahuanxiang"), 1);
            game.ZoneManager.MoveToArea(fang, area, 1);

            var gw = new OptionalPayGateway { Pay = true };   // 支付 1（二选一：ForceChoice 的第一个按钮）
            game.SetInputGateway(gw);
            // 触发排序视图：把收集到的触发**真的入堆叠**（`EnterAllTriggerView` 是"只看不推"的空实现）
            game.TurnManager.SetTriggerView(new PushAllTriggerView());

            int manaBefore = game.PlayerManager.GetAvailableMana(1);
            // 封印：走唯一出口（会广播 OnSealed → 收集触发 → 问支付 → 入堆叠）
            Assert.IsTrue(game.TurnManager.SealCard(fang, host, false), "前置：封印成功");

            int numberAsks = 0;
            foreach (var r in gw.Requests)
                if (r.RequestKind == Script.Net.ChoiceRequest.Kind.NumberInput) numberAsks++;
            Assert.AreEqual(0, numberAsks, "**不走数值输入框**（卡文『你可以支付1』＝是/否 ⇒ 两按钮列表；见 A117）");
            Assert.AreEqual(1, CountPayAsks(gw), "封印（发动）时下发一次『是否支付 1』（`Kind.ForceChoice` 两按钮）");
            Assert.AreEqual(manaBefore - 1, game.PlayerManager.GetAvailableMana(1), "支付 1 → **发动时**（入堆叠前）就扣 1 费");
            Assert.IsFalse(game.StackManager.IsEmpty, "支付后该触发入堆叠");
            Assert.AreEqual(defBefore, host.CurrentDefense, "尚未结算 ⇒ 宿主防御不变（费用在发动时付、效果在结算时做）");

            ResolveStackOnce(game);
            Assert.AreEqual(defBefore - 1, host.CurrentDefense, "结算后封印宿主（『该角色』）获得 -1 防御力");
        }

        // ==================== ④ 联机：触发入堆叠前 `Kind.ForceChoice` 两选项回包 ====================
        // 【2026-09 用户口径】联机复用既有**按钮列表**（`Kind.ForceChoice`）：面板 `BuildOptions` 对
        // ForceChoice **不追加"取消"按钮** ⇒ 严格只有"支付 N / 不支付"两个选项（用户："复用现有选择一项，
        // 不需要取消按钮，因为这是触发效果，玩家可以通过放弃框放弃效果，而不是取消"）。

        /// <summary>联机网关桩：自动通过触发排序/选目标，并按脚本回答"是否支付"（`Kind.ForceChoice`）。</summary>
        private sealed class OptionalPayGateway : Script.Net.IInputGateway
        {
            public readonly List<Script.Net.ChoiceRequest> Requests = new List<Script.Net.ChoiceRequest>();
            public bool Pay = true;
            public bool CancelPayOnly;   // 只让"是否支付"这一问回取消/超时（模拟客户端不回包）

            public System.Threading.Tasks.Task<Script.Net.ChoiceResult> RequestChoice(int playerId, Script.Net.ChoiceRequest req)
            {
                Requests.Add(req);
                var r = new Script.Net.ChoiceResult { RequestId = req.RequestId };
                if (req.RequestKind == Script.Net.ChoiceRequest.Kind.SelectTriggerOrder)
                {
                    for (int i = 0; i < (req.OptionUids?.Count ?? 0); i++) r.SelectedIndices.Add(i);
                    return System.Threading.Tasks.Task.FromResult(r);
                }
                if (req.RequestKind == Script.Net.ChoiceRequest.Kind.ForceChoice)
                {
                    if (CancelPayOnly) { r.Cancelled = true; return System.Threading.Tasks.Task.FromResult(r); }
                    // 两个按钮：0＝支付 / 1＝不支付（直接回协议下发的候选 UID，测试不硬编码哨兵）
                    r.SelectedUid = Pay ? req.OptionUids[0] : req.OptionUids[1];
                    return System.Threading.Tasks.Task.FromResult(r);
                }
                if (req.OptionUids != null && req.OptionUids.Count > 0) r.SelectedUid = req.OptionUids[0];
                return System.Threading.Tasks.Task.FromResult(r);
            }
        }

        /// <summary>统计网关收到的"是否支付"请求数（`Kind.ForceChoice` ＝可选固定费用的两按钮列表）。</summary>
        private static int CountPayAsks(OptionalPayGateway gw)
        {
            int n = 0;
            foreach (var r in gw.Requests)
                if (r.RequestKind == Script.Net.ChoiceRequest.Kind.ForceChoice) n++;
            return n;
        }

        /// <summary>支付：服务端下发 `Kind.ForceChoice` 两按钮 → 回包"支付" → 扣费、入堆叠、结算消灭。</summary>
        [Scenario("SCN-JC-ADMIT-061-ENTER")]
        public void TestOptionalPay_联机_两选项回包支付则消灭()
        {
            var game = NewGame();
            string area = Areas(game)[0];
            GiveAssets(game, 1, 3, (CardColor)4);

            var covert = game.CardManager.CreateCardInstance(Probe("TS_op_on1"), 2);
            game.ZoneManager.MoveToArea(covert, area, 2);
            covert.SetCovert(true);

            var gw = new OptionalPayGateway { Pay = true };
            game.SetInputGateway(gw);   // 联机：触发阶段走网关（异步路径，服务端权威）
            int manaBefore = game.PlayerManager.GetAvailableMana(1);

            var unit = game.CardManager.CreateCardInstance(Load("JC061_weijichulitepaixiaozu"), 1);
            game.ZoneManager.MoveToArea(unit, area, 1);   // 进场 → 收集触发 → 取目标 → 问支付

            Script.Net.ChoiceRequest payReq = null;
            foreach (var r in gw.Requests)
                if (r.RequestKind == Script.Net.ChoiceRequest.Kind.ForceChoice) payReq = r;
            Assert.IsNotNull(payReq, "应下发一次『是否支付1』请求（Kind.ForceChoice）");
            Assert.AreEqual(2, payReq.OptionUids.Count, "**只有两个选项**（面板对 ForceChoice 不追加『取消』）");
            Assert.AreEqual(2, payReq.OptionLabels.Count, "按钮文案＝两个");
            Assert.AreEqual("支付 1", payReq.OptionLabels[0], "按钮 1＝支付 1（不需要输入金额）");
            Assert.AreEqual("不支付", payReq.OptionLabels[1], "按钮 2＝不支付");

            Assert.AreEqual(manaBefore - 1, game.PlayerManager.GetAvailableMana(1), "支付 1 → 入堆叠前扣清 1 费");
            Assert.IsFalse(game.StackManager.IsEmpty, "支付后该触发入堆叠");

            ResolveStackOnce(game);
            Assert.AreEqual(CardZone.Graveyard, covert.CurrentZone, "结算时消灭目标暗藏者");
        }

        /// <summary>不支付：该触发**不入堆叠**（不扣费、结算时什么都不发生）。</summary>
        public void TestOptionalPay_联机_回包不支付则不入堆叠()
        {
            var game = NewGame();
            string area = Areas(game)[0];
            GiveAssets(game, 1, 3, (CardColor)4);

            var covert = game.CardManager.CreateCardInstance(Probe("TS_op_on2"), 2);
            game.ZoneManager.MoveToArea(covert, area, 2);
            covert.SetCovert(true);

            var gw = new OptionalPayGateway { Pay = false };
            game.SetInputGateway(gw);
            int manaBefore = game.PlayerManager.GetAvailableMana(1);

            var unit = game.CardManager.CreateCardInstance(Load("JC061_weijichulitepaixiaozu"), 1);
            game.ZoneManager.MoveToArea(unit, area, 1);

            Assert.AreEqual(manaBefore, game.PlayerManager.GetAvailableMana(1), "不支付 → 不扣费");
            Assert.IsTrue(game.StackManager.IsEmpty, "不支付 → **该触发不入堆叠**");
            Assert.AreEqual(CardZone.AreaZone, covert.CurrentZone, "目标暗藏者仍在场上");
        }

        /// <summary>回包取消/超时 → 按"不支付"处理（fail-closed，绝不替玩家花钱）。</summary>
        public void TestOptionalPay_联机_支付回包取消按不支付()
        {
            var game = NewGame();
            string area = Areas(game)[0];
            GiveAssets(game, 1, 3, (CardColor)4);

            var covert = game.CardManager.CreateCardInstance(Probe("TS_op_on3"), 2);
            game.ZoneManager.MoveToArea(covert, area, 2);
            covert.SetCovert(true);

            var gw = new OptionalPayGateway { CancelPayOnly = true };
            game.SetInputGateway(gw);
            int manaBefore = game.PlayerManager.GetAvailableMana(1);

            var unit = game.CardManager.CreateCardInstance(Load("JC061_weijichulitepaixiaozu"), 1);
            game.ZoneManager.MoveToArea(unit, area, 1);

            Assert.AreEqual(manaBefore, game.PlayerManager.GetAvailableMana(1), "取消 → 不扣费");
            Assert.IsTrue(game.StackManager.IsEmpty, "取消 → 不入堆叠");
            Assert.AreEqual(CardZone.AreaZone, covert.CurrentZone, "目标暗藏者仍在场上");
        }

        /// <summary>协议往返：NumberInput 的 Kind / 范围字段 / 回包数值。</summary>
        public void TestOptionalPay_联机_协议字段往返()
        {
            var req = new Script.Net.ChoiceRequest
            {
                RequestId = "req_n", PlayerId = 1,
                RequestKind = Script.Net.ChoiceRequest.Kind.NumberInput,
                Prompt = "是否支付？可支付 0～3",
                NumberMin = 0, NumberMax = 3, NumberDefault = 1,
            };
            req.OptionLabels.Add("支付");
            req.OptionLabels.Add("不支付");

            var back = Script.Net.ChoiceSerializer.DeserializeRequest(Script.Net.ChoiceSerializer.Serialize(req));
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.NumberInput, back.RequestKind, "Kind 往返");
            Assert.AreEqual(0, back.NumberMin, "NumberMin 往返");
            Assert.AreEqual(3, back.NumberMax, "NumberMax 往返");
            Assert.AreEqual(1, back.NumberDefault, "NumberDefault 往返");
            Assert.AreEqual("支付", back.OptionLabels[0], "按钮文案往返");

            var res = new Script.Net.ChoiceResult { RequestId = "req_n" };
            res.SelectedAmounts.Add(2);
            var rback = Script.Net.ChoiceSerializer.DeserializeResult(Script.Net.ChoiceSerializer.SerializeResult(res));
            Assert.AreEqual(2, rback.SelectedAmounts[0], "回包数值 N 往返");
        }

        // ==================== 桩件 ====================

        private sealed class EnterAllGateway : Script.Net.IInputGateway
        {
            public System.Threading.Tasks.Task<Script.Net.ChoiceResult> RequestChoice(int playerId, Script.Net.ChoiceRequest req)
            {
                var r = new Script.Net.ChoiceResult { RequestId = req?.RequestId, Cancelled = false };
                for (int i = 0; i < (req?.OptionUids?.Count ?? 0); i++) r.SelectedIndices.Add(i);
                if (req?.OptionUids != null && req.OptionUids.Count > 0) r.SelectedUid = req.OptionUids[0];
                return System.Threading.Tasks.Task.FromResult(r);
            }
        }

        private sealed class EnterAllTriggerView : Script.Interfaces.ITriggerView
        {
            public void OpenTriggerOrderForPlayer(int ownerPlayerId, List<Script.Data.Effects.StackEffectInstance> triggers,
                System.Action<List<Script.Data.Effects.StackEffectInstance>> onEnterStack, System.Action onDone) { }
            public void RequestTargetSelection(Script.Data.Effects.StackEffectInstance trigger, List<string> validTargetUids,
                System.Action<string> onPicked)
                => onPicked?.Invoke(validTargetUids != null && validTargetUids.Count > 0 ? validTargetUids[0] : null);
            public void RemoveOrderEntries(List<Script.Data.Effects.StackEffectInstance> pushed) { }
        }

        /// <summary>触发视图：排序窗口**全部入堆叠**（观察"该时机是否真的收集到本卡效果"）。</summary>
        private sealed class PushAllTriggerView : Script.Interfaces.ITriggerView
        {
            public void OpenTriggerOrderForPlayer(int ownerPlayerId, List<Script.Data.Effects.StackEffectInstance> triggers,
                System.Action<List<Script.Data.Effects.StackEffectInstance>> onEnterStack, System.Action onDone)
            {
                onEnterStack?.Invoke(triggers);
                onDone?.Invoke();
            }

            public void RequestTargetSelection(Script.Data.Effects.StackEffectInstance trigger, List<string> validTargetUids,
                System.Action<string> onPicked)
                => onPicked?.Invoke(validTargetUids != null && validTargetUids.Count > 0 ? validTargetUids[0] : null);

            public void RemoveOrderEntries(List<Script.Data.Effects.StackEffectInstance> pushed) { }
        }

        /// <summary>连续让过推进到指定阶段（用于"对抗前优先权窗口"这类由阶段驱动的时机）。</summary>
        private static void AdvanceToPhase(GameInitializer game, global::TurnManager.TurnPhase phase)
        {
            for (int i = 0; i < 40 && game.TurnManager.CurrentPhase != phase; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
        }

        /// <summary>连续让过直到堆叠清空（触发/效果结算收尾）。</summary>
        private static void ResolveStackOnce(GameInitializer game)
        {
            for (int i = 0; i < 8 && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
        }

        private static StackEntry FindEntryPrefix(GameInitializer game, string prefix)
        {
            foreach (var e in game.StackManager.Entries)
                if (e.EffectDataEffect?.EffectId != null && e.EffectDataEffect.EffectId.StartsWith(prefix)) return e;
            return null;
        }

        // ==================== ⑤ 费用时点（批2）：COST 必须付在入堆叠**之前** ====================
        // 【B-JC061-2】【B-JC100-1】用户口径：「支付是 COST，效果发动才支付」——支付发生在**发动时**，
        // 不是效果处理（结算）时。
        //
        // 上面 ②③④ 三组用例只断言「流程跑完后费用已扣、效果尚未结算」，**证明不了时刻**：
        // 支付窗弹在「入堆叠之前」还是「结算之中」，跑完之后的堆叠状态与资产余额长得一模一样。
        // 本段用**请求时刻快照**把它钉死：每次下发请求的同一瞬间记录 `StackManager.IsEmpty`，
        // 并要求「是否支付」那一问发生时的堆叠必须为空（＝该触发还没进堆叠）。

        /// <summary>
        /// 借 `IInputGateway` 在**下发请求的瞬间**给堆叠拍快照。
        /// `StackEmptyAt[i]` 与 `Requests[i]` 一一对应——这是唯一能证明"费用付在入堆叠之前"的观测点。
        /// </summary>
        private sealed class CostTimingGateway : Script.Net.IInputGateway
        {
            public readonly List<Script.Net.ChoiceRequest> Requests = new List<Script.Net.ChoiceRequest>();
            public readonly List<bool> StackEmptyAt = new List<bool>();
            public System.Func<bool> StackEmpty = () => true;
            public bool Pay = true;
            public bool CancelSelectTarget;   // 只让"选目标"这一问回取消（模拟玩家在选目标阶段放弃）

            public System.Threading.Tasks.Task<Script.Net.ChoiceResult> RequestChoice(int playerId, Script.Net.ChoiceRequest req)
            {
                Requests.Add(req);
                StackEmptyAt.Add(StackEmpty());
                var r = new Script.Net.ChoiceResult { RequestId = req.RequestId };
                if (req.RequestKind == Script.Net.ChoiceRequest.Kind.SelectTriggerOrder)
                {
                    for (int i = 0; i < (req.OptionUids?.Count ?? 0); i++) r.SelectedIndices.Add(i);
                    return System.Threading.Tasks.Task.FromResult(r);
                }
                if (req.RequestKind == Script.Net.ChoiceRequest.Kind.ForceChoice)
                {
                    r.SelectedUid = Pay ? req.OptionUids[0] : req.OptionUids[1];
                    return System.Threading.Tasks.Task.FromResult(r);
                }
                if (req.RequestKind == Script.Net.ChoiceRequest.Kind.SelectTarget && CancelSelectTarget)
                {
                    r.Cancelled = true;
                    return System.Threading.Tasks.Task.FromResult(r);
                }
                if (req.OptionUids != null && req.OptionUids.Count > 0) r.SelectedUid = req.OptionUids[0];
                return System.Threading.Tasks.Task.FromResult(r);
            }
        }

        private static int IndexOfKind(CostTimingGateway gw, Script.Net.ChoiceRequest.Kind kind)
        {
            for (int i = 0; i < gw.Requests.Count; i++)
                if (gw.Requests[i].RequestKind == kind) return i;
            return -1;
        }

        /// <summary>
        /// 【B-JC061-2】JC061 的「是否支付 1」必须弹在**选完目标之后、入堆叠之前**。
        ///
        /// 三段断言：① 前一条请求是选目标（先选目标再问钱 ⇒ 选目标阶段取消不会白扣费）；
        /// ② 支付窗弹出**那一刻**堆叠为空（费用是 COST，不是结算动作）；
        /// ③ 支付后堆叠才非空。
        /// </summary>
        [Scenario("SCN-JC-ADMIT-061-ENTER")]
        public void TestCostTiming_JC061支付窗在选目标之后且当时堆叠为空()
        {
            var game = NewGame();
            string area = Areas(game)[0];
            GiveAssets(game, 1, 3, (CardColor)4);            // JC061 颜色忠诚 4:2

            var covert = game.CardManager.CreateCardInstance(Probe("TS_ct_cov1"), 2);
            game.ZoneManager.MoveToArea(covert, area, 2);
            covert.SetCovert(true);

            var gw = new CostTimingGateway { Pay = true };
            gw.StackEmpty = () => game.StackManager.IsEmpty;
            game.SetInputGateway(gw);
            game.TurnManager.SetTriggerView(new PushAllTriggerView());

            var unit = game.CardManager.CreateCardInstance(Load("JC061_weijichulitepaixiaozu"), 1);
            game.ZoneManager.MoveToArea(unit, area, 1);       // 进场 → 收集 → 选目标 → 问支付

            int payIdx = IndexOfKind(gw, Script.Net.ChoiceRequest.Kind.ForceChoice);
            Assert.IsTrue(payIdx >= 0, "应下发一次『是否支付 1』（Kind.ForceChoice）");
            Assert.IsTrue(payIdx < gw.Requests.Count, "快照长度必须与请求一一对应");

            int targetIdx = IndexOfKind(gw, Script.Net.ChoiceRequest.Kind.SelectTarget);
            Assert.IsTrue(targetIdx >= 0, "前置：JC061 应先下发选目标窗（消灭目标暗藏者）");
            Assert.IsTrue(targetIdx < payIdx,
                "**必须先选完目标再问支付**（顺序反了 ⇒ 玩家在选目标阶段取消时会白扣 1 费）："
                + $"选目标 #{targetIdx} / 支付 #{payIdx}");

            Assert.IsTrue(gw.StackEmptyAt[payIdx],
                "【费用时点】支付窗弹出**那一刻**堆叠必须为空 ⇒ 这笔钱是 COST（入堆叠前付清），"
                + "不是结算动作；若为 false，说明支付被推迟到了效果处理阶段");

            Assert.IsFalse(game.StackManager.IsEmpty, "支付后该触发入堆叠");
            Assert.AreEqual(CardZone.AreaZone, covert.CurrentZone, "尚未结算 ⇒ 目标暗藏者仍在场上");

            ResolveStackOnce(game);
            Assert.AreEqual(CardZone.Graveyard, covert.CurrentZone, "结算后消灭目标暗藏者");
        }

        /// <summary>
        /// 【B-JC061-2 反向】玩家在**选目标阶段取消** ⇒ 不再问支付、不扣费、不入堆叠、目标原封不动。
        /// 这条与上一条是一对：只测"顺序"不测"取消"，顺序错了也照样绿（两个请求都在，只是先后有别）。
        /// </summary>
        [Scenario("SCN-JC-ADMIT-061-ENTER")]
        public void TestCostTiming_JC061取消选目标则不扣费不入堆叠()
        {
            var game = NewGame();
            string area = Areas(game)[0];
            GiveAssets(game, 1, 3, (CardColor)4);

            var covert = game.CardManager.CreateCardInstance(Probe("TS_ct_cov2"), 2);
            game.ZoneManager.MoveToArea(covert, area, 2);
            covert.SetCovert(true);

            var gw = new CostTimingGateway { Pay = true, CancelSelectTarget = true };
            gw.StackEmpty = () => game.StackManager.IsEmpty;
            game.SetInputGateway(gw);
            game.TurnManager.SetTriggerView(new PushAllTriggerView());

            int manaBefore = game.PlayerManager.GetAvailableMana(1);
            var unit = game.CardManager.CreateCardInstance(Load("JC061_weijichulitepaixiaozu"), 1);
            game.ZoneManager.MoveToArea(unit, area, 1);

            Assert.AreEqual(-1, IndexOfKind(gw, Script.Net.ChoiceRequest.Kind.ForceChoice),
                "取消选目标 ⇒ **不再下发『是否支付』**（不当场替玩家决定花钱）");
            Assert.AreEqual(manaBefore, game.PlayerManager.GetAvailableMana(1), "取消 ⇒ 1 费不得被扣");
            Assert.IsTrue(game.StackManager.IsEmpty, "取消 ⇒ 该触发不入堆叠");
            Assert.AreEqual(CardZone.AreaZone, covert.CurrentZone, "取消 ⇒ 目标暗藏者原封不动");
        }

        /// <summary>
        /// 【B-JC100-1】JC100「被封印时支付 1」同样必须弹在入堆叠**之前**（该触发没有前置选目标，
        /// 所以只能验"时刻"，不能验顺序）。
        /// </summary>
        public void TestCostTiming_JC100支付窗当时堆叠为空()
        {
            var game = NewGame();
            string area = Areas(game)[0];
            GiveAssets(game, 1, 3, (CardColor)5);            // JC100 颜色忠诚 5:1

            var hostTmpl = Probe("TS_ct_host");
            hostTmpl.Defense = 3;
            var host = game.CardManager.CreateCardInstance(hostTmpl, 2);
            game.ZoneManager.MoveToArea(host, area, 2);
            int defBefore = host.CurrentDefense;

            var fang = game.CardManager.CreateCardInstance(Load("JC100_jianyahuanxiang"), 1);
            game.ZoneManager.MoveToArea(fang, area, 1);

            var gw = new CostTimingGateway { Pay = true };
            gw.StackEmpty = () => game.StackManager.IsEmpty;
            game.SetInputGateway(gw);
            game.TurnManager.SetTriggerView(new PushAllTriggerView());

            Assert.IsTrue(game.TurnManager.SealCard(fang, host, false), "前置：封印成功");

            int payIdx = IndexOfKind(gw, Script.Net.ChoiceRequest.Kind.ForceChoice);
            Assert.IsTrue(payIdx >= 0, "封印（发动）时应下发一次『是否支付 1』");
            Assert.IsTrue(gw.StackEmptyAt[payIdx],
                "【费用时点】支付窗弹出那一刻堆叠必须为空 ⇒ 费用在发动时付，不在效果处理时付");
            Assert.AreEqual(defBefore, host.CurrentDefense, "尚未结算 ⇒ 宿主防御不变");

            ResolveStackOnce(game);
            Assert.AreEqual(defBefore - 1, host.CurrentDefense, "结算后宿主 -1 防御");
        }
    }
}
