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
    /// 【地区卡·2026-11-02 复核】**参照玩家卡标准**对全部地区效果做的一轮一致性检查，本轮锁死三件事：
    ///
    ///  ① **逐人决策的落地刷新**：联机"每位玩家各自检索"（DQ001 沉没的废墟 /
    ///     DQ021 墨尔本 / DQ027 失落的神庙 / DQ028 长滩）此前一位都不推快照 ⇒ 第一位取牌+洗牌+落位后
    ///     客户端仍是旧局面（第二位打开检索窗看不到第一位已把牌拿走、第一位自己也看不到新手牌）。
    ///     判据：**第二位玩家的选牌请求发出之前**，结算收尾（＝服务端推快照）必须已经发生过。
    ///     DQ010 香港按 R138 在双方选定后同时展示，另由 P3AreaWinTriggerEffectsTests 验证。
    ///
    ///  ② **决策顺序＝由赢取者开始**：DQ002 佛罗伦萨 / DQ009 死者之城 / DQ029 华盛顿 D．C． 卡文都明写
    ///     "由赢取某地区的玩家开始"，而通用通道 `ResolvePlayerSide("每位玩家")` 原先恒按**先手**排序
    ///     ⇒ 赢取者是后手时顺序整体反掉。判据：第一个决策请求的 playerId 必须是赢取者。
    ///
    ///  ③ **地区行动能力的合法性投影**（DQ014 古城瓦莱塔 / DQ019 梦之回廊）：玩家卡有
    ///     `ActivatableUids`，地区卡此前完全没有对应条目 ⇒ 客户端只能自己猜。现在由服务端算进
    ///     `GameViewSnap.AreaAbilities`，且**按玩家分别计数**（A 用过不影响 B）。
    /// </summary>
    public class P3AreaAuditTests : TestRunner
    {
        private const string Dq001Tres = "res://Cards/Data/AreaCards/DQ001_chenmodefeixu.tres";
        private const string Dq002Tres = "res://Cards/Data/AreaCards/DQ002_fuluolunsa.tres";
        private const string Dq014Tres = "res://Cards/Data/AreaCards/DQ014_guchengwalaita.tres";

        // ==================== 助手 ====================

        private static GameInitializer NewGame(int areas = 3, int seed = 20261103)
        {
            var game = new GameInitializer { DebugSeed = seed };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            game.TurnManager.SetTriggerView(new PushAllTriggerView());
            return game;
        }

        private static AreaCardData LoadArea(string tresPath)
        {
            Cards.Effects.AllEffects.RegisterAll();
            Cards.Effects.AreaEffects.RegisterAll();
            var data = Godot.ResourceLoader.Load<AreaCardData>(tresPath);
            Assert.IsNotNull(data, "地区模板应可加载: " + tresPath);
            AreaEffectFactory.EnsureEffects(data);
            return data;
        }

        private static string Areas(GameInitializer game, int i) => game.AreaManager.GetOrderedAreaUids()[i];

        private static string PlantAreaAtSlot0(GameInitializer game, AreaCardData data, int controllerId)
        {
            var old = game.AreaManager.GetOrderedAreaInstances()[0];
            game.AreaManager.UnregisterArea(old.UID);
            var inst = game.CardManager.CreateCardInstance(data, controllerId);
            inst.OwnerId = controllerId;
            inst.ControllerId = controllerId;
            game.AreaManager.RegisterArea(inst.UID, 1, inst);
            return inst.UID;
        }

        private static PlayerCardData Probe(string uid, int cost = 1, bool covert = false)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = cost,
                CategoryFlag = CardCategory.Character, Defense = 3,
                _effectsInjected = true,
            };
            tmpl.SubCategories.Add("人类");
            return tmpl;
        }

        private static CardInstance PutInArea(GameInitializer game, string uid, string areaUid, int playerId,
            bool covert = false)
        {
            var inst = game.CardManager.CreateCardInstance(Probe(uid), playerId);
            inst.OwnerId = playerId;
            inst.ControllerId = playerId;
            game.ZoneManager.MoveToArea(inst, areaUid, playerId);
            if (covert) inst.SetCovert(true);
            return inst;
        }

        private static void ClearDecks(GameInitializer game, int playerId, int count, int cost = 1)
        {
            // 先取快照再逐张移走：不能写 `while (deck.Count > 0) MoveToGraveyard(deck[0])`——
            // 只要移动被任何规则拦下（或触发把它送回牌库），`deck[0]` 就恒为同一张 ⇒ 死循环。
            var deck = game.TurnManager.GetDeckOf(playerId);
            var snapshot = deck == null ? new List<CardInstance>() : new List<CardInstance>(deck);
            foreach (var c in snapshot) game.ZoneManager.MoveToGraveyard(c, playerId);
            for (int i = 0; i < count; i++)
            {
                var c = game.CardManager.CreateCardInstance(Probe("audit_deck_" + playerId + "_" + i, cost), playerId);
                game.ZoneManager.MoveToDeckBottom(c, playerId);
            }
        }

        private static void MakeWinable(GameInitializer game, string area, int winnerId)
            => game.AreaManager.AddPowerMark(area, winnerId, 30);

        private static void Drain(GameInitializer game, int max = 40)
        {
            for (int i = 0; i < max && !game.StackManager.IsEmpty; i++)
            {
                if (game.TurnManager.PriorityPlayerId <= 0) break;
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
            }
        }

        // ==================== ① 逐人决策：每位落地即推快照 ====================

        /// <summary>
        /// DQ001 沉没的废墟（每位玩家各检索一张牌放各自牌库顶）。
        ///
        /// 判据不是"总结算次数"，而是**时序**：第二位玩家的 `SelectDeckCard` 请求被下发的那一刻，
        /// 第一位玩家的检索必须已经落地并被推过快照。为此在桩里记录"每次请求发出时已发生过几次结算收尾"，
        /// 然后断岩第二个检索请求之前 ≥1 次。
        /// </summary>
        public void TestDQ001每位玩家检索逐位推送快照()
        {
            var gw = new SearchOrderGateway();
            var game = NewGame();
            game.EffectEngine.InputGateway = gw;
            gw.Game = game;

            string won = PlantAreaAtSlot0(game, LoadArea(Dq001Tres), 1);
            ClearDecks(game, 1, 2);
            ClearDecks(game, 2, 2);

            int settled = 0;
            game.TurnManager.OnAsyncSettlementCompleted += () => settled++;
            gw.SettledCounter = () => settled;

            MakeWinable(game, won, 1);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Drain(game);

            int deckReq = 0;
            foreach (var rec in gw.Records)
                if (rec.Kind == ChoiceRequest.Kind.SelectDeckCard) deckReq++;
            Assert.IsTrue(deckReq >= 2, "两位玩家都应被问一次检索，实际 " + deckReq + " 次");

            // 第二个检索请求出发时，第一个必须已经推过快照
            int seen = 0;
            bool ok = false;
            foreach (var rec in gw.Records)
            {
                if (rec.Kind != ChoiceRequest.Kind.SelectDeckCard) continue;
                seen++;
                if (seen == 2)
                {
                    ok = rec.SettledAtDispatch >= 1;
                    break;
                }
            }
            Assert.IsTrue(ok,
                "第二位玩家的检索请求下发前，第一位玩家的检索必须已推送过结算收尾（服务端据此推快照）——" +
                "否则客户端看到的还是旧局面（手牌/牌库顶/洗牌全部滞后）");
        }

        // ==================== ② 决策顺序：由赢取者开始 ====================

        /// <summary>
        /// DQ002 佛罗伦萨：「**由赢取佛罗伦萨的玩家开始**，每位玩家可以各将一个由其操控的暗藏者翻面」。
        ///
        /// 把赢取者设为 **P2**（先手仍是 P1）：第一位被问的必须是 P2。
        /// 这条锁的是 `ResolvePlayerSide("每位玩家")` 对**地区卡来源**的特判（赢取者优先）；
        /// 玩家卡来源的"每位玩家"仍按先手优先，行为不变。
        /// </summary>
        public void TestDQ002决策顺序由赢取者开始()
        {
            var gw = new SearchOrderGateway();
            var game = NewGame();
            game.EffectEngine.InputGateway = gw;
            gw.Game = game;

            string won = PlantAreaAtSlot0(game, LoadArea(Dq002Tres), 1);

            // 【关键】暗藏者必须放在**别的地区**：赢取流程第3步会先把被赢取地区内的卡送回牌库底，
            // 地区卡的赢取触发是第5步才结算（`文档/需求与规则/赢取地区流程.txt`）⇒ 本地区此刻必然已空。
            // DQ002 卡文只说"由其操控的暗藏者"，不限定地区，所以候选本来就是全场争夺区。
            string other = Areas(game, 1);
            PutInArea(game, "audit_p1_covert", other, 1, covert: true);
            PutInArea(game, "audit_p2_covert", other, 2, covert: true);

            Assert.AreEqual(1, game.TurnManager.FirstPlayerId, "前提：先手是 P1（赢取者是 P2，两者不同）");

            MakeWinable(game, won, 2);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Drain(game);

            int firstPick = 0;
            foreach (var rec in gw.Records)
            {
                if (rec.Kind == ChoiceRequest.Kind.ForceChoice || rec.Kind == ChoiceRequest.Kind.SelectTarget)
                {
                    firstPick = rec.PlayerId;
                    break;
                }
            }
            Assert.IsTrue(gw.Records.Count > 0,
                "DQ002 应至少发起一次决策请求（触发排序/选牌）；实际 0 次 ⇒ 效果没进堆叠");
            Assert.AreEqual(2, firstPick,
                "赢取者是 P2 ⇒ 第一位做出选择的必须是 P2（卡文『由赢取佛罗伦萨的玩家开始』），" +
                "不能按先手 P1 排序");
        }

        // ==================== ③ 地区行动能力的合法性投影 ====================

        /// <summary>
        /// DQ014 古城瓦莱塔的行动能力：投影里必须出现该地区，且**按玩家分别判定**——
        /// P1 发动过之后 P1 视角变不可发动（原因含"上限"），P2 视角仍可发动。
        /// </summary>
        public void TestDQ014行动能力投影按玩家分别判定()
        {
            var game = NewGame();
            string area = PlantAreaAtSlot0(game, LoadArea(Dq014Tres), 1);
            PutInArea(game, "audit_p1_tap", area, 1);
            PutInArea(game, "audit_p2_tap", area, 2);

            // 摆到 P1 自己的行动步骤
            game.TurnManager.FirstPlayerId = 1;
            game.TurnManager.PriorityPlayerId = 1;
            game.TurnManager.EnterPhase(TurnManager.TurnPhase.ActionFirst);
            game.PlayerManager.GrantTemporaryMana(1, 3);

            var viewP1 = LegalityProjection.Build(game.CardManager, game.PlayerManager,
                game.TurnManager, game.ZoneManager, 1);
            Assert.IsNotNull(viewP1, "投影应可生成");
            var snap = viewP1.AreaAbilities?.Find(a => a != null && a.AreaUid == area);
            Assert.IsNotNull(snap, "地区行动能力必须进入合法性投影（否则客户端无从显示『可发动』）");
            Assert.IsTrue(snap.Activatable, "P1 有可横置角色 + 有费用 + 行动步骤 ⇒ 应可发动；原因：" + snap.BlockReason);
            Assert.AreEqual(0, snap.UsesThisTurn, "尚未发动，已用次数应为 0");

            // P1 真的发动一次
            Assert.IsTrue(game.EffectEngine.ActivateAreaAbility(1, area, null, null, out string err), "P1 应能发动：" + err);
            Drain(game);

            var viewP1b = LegalityProjection.Build(game.CardManager, game.PlayerManager,
                game.TurnManager, game.ZoneManager, 1);
            var snap1b = viewP1b.AreaAbilities?.Find(a => a != null && a.AreaUid == area);
            Assert.IsNotNull(snap1b, "地区条目应继续在投影里");
            Assert.IsFalse(snap1b.Activatable, "P1 本回合已发动过 ⇒ 不可再发动");
            Assert.IsTrue((snap1b.BlockReason ?? "").Contains("上限"),
                "不可发动的原因必须由服务端给出（应含『上限』），实际：" + snap1b.BlockReason);
            Assert.AreEqual(1, snap1b.UsesThisTurn, "P1 已用 1 次");

            var viewP2 = LegalityProjection.Build(game.CardManager, game.PlayerManager,
                game.TurnManager, game.ZoneManager, 2);
            var snap2 = viewP2.AreaAbilities?.Find(a => a != null && a.AreaUid == area);
            Assert.IsNotNull(snap2, "P2 视角同样要有该地区条目");
            Assert.AreEqual(0, snap2.UsesThisTurn,
                "次数**按玩家分别计数**：P1 用过不影响 P2（用户口径：A 用过 B 依然可以发动）");
        }

        /// <summary>
        /// 【2026-11-03·用户指正】**门禁不放宽**：投影与权威入口用同一串谓词，原子段内一律不可发动。
        ///
        /// 关键点：这只是"瞬时时序"，不是永久失效——`MatchHost.TryHandleIntent` 里 `PushSnapshot()`
        /// 发生在 `_hub.HandleIntent(...)` **之后**（同步路径 `ResolveStackTop` 内部已 `ExitAtomicWhenIdle`），
        /// `OnEngineChainSettled()` 也是先 `ExitAtomicWhenIdle()` 再 `NotifyResolutionSettled()`
        /// ⇒ **最终态快照恒在锁外生成**，此刻投影自然给出可发动。
        /// 锁内生成的只有"逐人决策中间态"快照，而那种时刻玩家本就该被冻结，显示"原子操作进行中"是真相。
        /// </summary>
        public void TestDQ014原子段内不可发动锁外自然可发动()
        {
            var game = NewGame();
            string area = PlantAreaAtSlot0(game, LoadArea(Dq014Tres), 1);
            PutInArea(game, "audit_p1_tap2", area, 1);

            game.TurnManager.FirstPlayerId = 1;
            game.TurnManager.PriorityPlayerId = 1;
            game.TurnManager.EnterPhase(TurnManager.TurnPhase.ActionFirst);
            game.PlayerManager.GrantTemporaryMana(1, 3);

            // ① 原子段内：投影照实说"不可发动（原子操作进行中）"，与权威入口结论一致
            game.TurnManager.EnterAtomic();
            try
            {
                var view = LegalityProjection.Build(game.CardManager, game.PlayerManager,
                    game.TurnManager, game.ZoneManager, 1);
                var snap = view.AreaAbilities?.Find(a => a != null && a.AreaUid == area);
                Assert.IsNotNull(snap, "原子段内投影仍应包含地区条目（条目存在、只是标记不可发动）");
                Assert.IsFalse(snap.Activatable,
                    "门禁不放宽 ⇒ 原子段内投影必须与权威入口同结论：不可发动");
                Assert.IsTrue((snap.BlockReason ?? "").Contains("原子"),
                    "不可发动原因应指明原子锁，实际：" + snap.BlockReason);

                Assert.IsFalse(game.EffectEngine.ActivateAreaAbility(1, area, null, null, out string err),
                    "权威入口同样拒绝");
                Assert.IsTrue((err ?? "").Contains("原子"), "拒绝原因应为原子操作进行中，实际：" + err);
            }
            finally
            {
                game.TurnManager.ExitAtomicWhenIdle();
            }

            // ② 锁释放后：同一份投影自然恢复"可发动"（不需要任何放宽开关）
            {
                var view = LegalityProjection.Build(game.CardManager, game.PlayerManager,
                    game.TurnManager, game.ZoneManager, 1);
                var snap = view.AreaAbilities?.Find(a => a != null && a.AreaUid == area);
                Assert.IsNotNull(snap, "锁外投影应有地区条目");
                Assert.IsTrue(snap.Activatable,
                    "锁释放后投影应给出可发动（证明放宽原子锁是多余的口子），实际原因："
                    + (snap.BlockReason ?? "<null>"));
            }
        }

        // ==================== 桩 ====================

        /// <summary>记录"请求发出时已经发生过多少次结算收尾"的网关（用于断言逐位刷新时序）。</summary>
        private sealed class SearchOrderGateway : IInputGateway
        {
            public GameInitializer Game;
            public System.Func<int> SettledCounter = () => 0;
            public readonly List<(int PlayerId, ChoiceRequest.Kind Kind, int SettledAtDispatch)> Records
                = new List<(int, ChoiceRequest.Kind, int)>();

            public System.Threading.Tasks.Task<ChoiceResult> RequestChoice(int playerId, ChoiceRequest req)
            {
                Records.Add((playerId, req.RequestKind, SettledCounter()));
                var r = new ChoiceResult();

                switch (req.RequestKind)
                {
                    case ChoiceRequest.Kind.SelectDeckCard:
                        // 取牌库顶那张（候选顺序＝牌库顺序）
                        r.SelectedUid = req.OptionUids.Count > 0 ? req.OptionUids[0] : null;
                        break;

                    case ChoiceRequest.Kind.ForceChoice:
                        // 所有"是否执行/是否放置"一律选"执行"，让流程继续往下走
                        if (req.OptionUids.Contains("__pick_yes")) r.SelectedUid = "__pick_yes";
                        else if (req.OptionUids.Contains("__place_yes")) r.SelectedUid = "__place_yes";
                        else r.SelectedUid = req.OptionUids.Count > 0 ? req.OptionUids[0] : null;
                        break;

                    case ChoiceRequest.Kind.SelectTriggerOrder:
                        r.SelectedIndices = new List<int>();
                        foreach (var _ in req.OptionUids) r.SelectedIndices.Add(r.SelectedIndices.Count);
                        break;

                    default:
                        r.SelectedUid = req.OptionUids.Count > 0 ? req.OptionUids[0] : null;
                        break;
                }
                return System.Threading.Tasks.Task.FromResult(r);
            }
        }

        private sealed class PushAllTriggerView : Script.Interfaces.ITriggerView
        {
            public void OpenTriggerOrderForPlayer(int ownerPlayerId,
                List<StackEffectInstance> triggers,
                System.Action<List<StackEffectInstance>> onEnterStack, System.Action onDone)
            {
                onEnterStack?.Invoke(new List<StackEffectInstance>(triggers ?? new List<StackEffectInstance>()));
                onDone?.Invoke();
            }

            public void RequestTargetSelection(StackEffectInstance trigger, List<string> validTargetUids,
                System.Action<string> onPicked)
                => onPicked?.Invoke(validTargetUids != null && validTargetUids.Count > 0 ? validTargetUids[0] : null);

            public void RemoveOrderEntries(List<StackEffectInstance> pushed) { }
        }
    }
}
