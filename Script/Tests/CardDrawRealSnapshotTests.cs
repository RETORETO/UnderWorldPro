using System.Collections.Generic;
using Script.Enums;
using Script.Net;
using Script.UI;

namespace Script.Tests
{
    /// <summary>
    /// 【2026-11-05】抽牌判定 —— **用真实引擎快照**（`ZoneManager.ToSnapshot()`）而不是手搓数据，
    /// 并且全程走 **客户端视角**（`SnapshotFilter` 过滤后）。
    ///
    /// 为什么必须补这一层（两次翻车记录）：
    ///  · 早先的判据单测里全是"我按理解构造的占位 uid"，它只证明"在这个数据形态下判据成立"，
    ///    **证明不了真实快照长这样**；
    ///  · 真机反馈"从卡组抽牌还是原地刷新"两次：
    ///    ① 第一次：牌库条目被换成占位 uid，按 uid 匹配恒不成立（死代码）；
    ///    ② 第二次：判据改成"手牌新增 uid"，但真实快照里卡从牌库到手牌 **uid 不变**，
    ///       它在上一份牌库里就已存在 ⇒ 判据恒假。手搓数据用占位 uid 把这条掩盖了。
    ///
    /// 【2026-11-06·A3】判据换成 `CardTransitionPlanner`（按 `StableId` 换桶），本文件的立场不变：
    /// **只用真实快照**。这里用 `CardTransitionPlanner.Index(prev)` 把上一份快照编成账本索引 ——
    /// 与运行时唯一的差别是"没有屏幕坐标"（`HasPose=false`），判据本身完全同一份代码。
    /// </summary>
    public class CardDrawRealSnapshotTests : TestRunner
    {
        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 73 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(1);
            return game;
        }

        /// <summary>按客户端视角过滤（直接走生产代码 `SnapshotFilter.FilterZonesForViewer`）。</summary>
        private static List<ZoneCardRef> ClientView(List<ZoneCardRef> zones)
            => SnapshotFilter.FilterZonesForViewer(zones, 1);

        /// <summary>用"上一份快照"当账本（与运行时同一条判据，只是没有屏幕坐标）。</summary>
        private static List<CardTransition> Plan(List<ZoneCardRef> prev, List<ZoneCardRef> next)
            => CardTransitionPlanner.Plan(
                CardTransitionPlanner.Index(prev, CardPool.Player), next, CardPool.Player);

        private static int CountKind(List<CardTransition> list, TransitionKind kind)
        {
            int n = 0;
            foreach (var t in list) if (t.Kind == kind) n++;
            return n;
        }

        private static int CountHand(List<ZoneCardRef> zones, int seat, bool hidden)
        {
            int n = 0;
            foreach (var c in zones)
                if (c != null && c.Zone == CardZone.Hand && c.ZoneOwnerId == seat && c.IsHidden == hidden) n++;
            return n;
        }

        private static int CountDeck(List<ZoneCardRef> zones, int seat)
        {
            int n = 0;
            foreach (var c in zones)
                if (c != null && c.Zone == CardZone.Deck && c.ZoneOwnerId == seat) n++;
            return n;
        }

        // ============================================================
        // ① 我方抽牌（客户端视角：自己手牌是真卡，牌库是占位）
        // ============================================================

        public void TestDraw_真实快照_我方抽一张必须识别()
        {
            var game = NewGame();
            var prev = ClientView(game.ZoneManager.ToSnapshot());

            game.TurnManager.DrawCardsForPlayer(1, 1);
            var next = ClientView(game.ZoneManager.ToSnapshot());

            Assert.IsTrue(CountHand(prev, 1, false) + 1 == CountHand(next, 1, false),
                "前置条件：我方手牌真卡应 +1（否则这条用例本身没测到抽牌）");
            Assert.IsTrue(CountDeck(prev, 1) - 1 == CountDeck(next, 1),
                "前置条件：我方牌库应 -1");

            var draws = Plan(prev, next);
            Assert.IsTrue(draws.Count == 1,
                $"我方从牌库抽 1 张必须识别为 1 条迁移，实得 {draws.Count} 条");
            if (draws.Count != 1) return;

            Assert.IsTrue(draws[0].Kind == TransitionKind.DeckDraw,
                $"类别必须是 DeckDraw（实得 {draws[0].Kind}）");
            Assert.IsTrue(draws[0].ToSeat == 1, $"座位必须是 1（实得 {draws[0].ToSeat}）");

            bool inHand = false;
            foreach (var c in next)
                if (c != null && c.Uid == draws[0].ToUid && c.Zone == CardZone.Hand) inHand = true;
            Assert.IsTrue(inHand, $"起点 uid 必须是本份手牌里的那张真卡（实得 {draws[0].ToUid}）");
        }

        public void TestDraw_真实快照_连抽三张必须识别三条()
        {
            var game = NewGame();
            var prev = ClientView(game.ZoneManager.ToSnapshot());
            game.TurnManager.DrawCardsForPlayer(1, 3);
            var next = ClientView(game.ZoneManager.ToSnapshot());

            var draws = Plan(prev, next);
            Assert.IsTrue(CountKind(draws, TransitionKind.DeckDraw) == 3,
                $"连抽 3 张必须识别 3 条抽牌，实得 {CountKind(draws, TransitionKind.DeckDraw)} 条");

            var seen = new HashSet<string>();
            foreach (var d in draws)
                if (d.Kind == TransitionKind.DeckDraw)
                    Assert.IsTrue(seen.Add(d.ToUid), $"同一次抽牌不得重复报同一张（重复 {d.ToUid}）");
        }

        // ============================================================
        // ② 对手抽牌：我方看不到正面（收到的是占位），但**位置必须飞**
        // ============================================================

        public void TestDraw_真实快照_对手抽牌也必须识别()
        {
            var game = NewGame();
            var prev = ClientView(game.ZoneManager.ToSnapshot());

            game.TurnManager.DrawCardsForPlayer(2, 1);
            var next = ClientView(game.ZoneManager.ToSnapshot());

            Assert.IsTrue(CountHand(prev, 2, true) + 1 == CountHand(next, 2, true),
                "前置条件：对手手牌在客户端应为占位，且条数 +1");
            Assert.IsTrue(CountDeck(prev, 2) - 1 == CountDeck(next, 2),
                "前置条件：对手牌库应 -1");

            var draws = Plan(prev, next);
            Assert.IsTrue(draws.Count == 1,
                $"对手抽 1 张必须识别为 1 条抽牌（否则对手抽牌只有数字跳变、没有任何位移），实得 {draws.Count} 条");
            if (draws.Count != 1) return;

            Assert.IsTrue(draws[0].Kind == TransitionKind.DeckDraw, $"类别必须是 DeckDraw（实得 {draws[0].Kind}）");
            Assert.IsTrue(draws[0].ToSeat == 2, $"座位必须是 2（实得 {draws[0].ToSeat}）");

            // 起点必须是本份快照里**真实存在**的占位 uid（否则 UI 找不到节点、白飞）
            bool inSnap = false;
            foreach (var c in next)
                if (c != null && c.Uid == draws[0].ToUid) inSnap = true;
            Assert.IsTrue(inSnap, $"起点 uid 必须能在本份快照里找到（实得 {draws[0].ToUid}）");
        }

        public void TestDraw_真实快照_对手连抽两张必须识别两条()
        {
            var game = NewGame();
            var prev = ClientView(game.ZoneManager.ToSnapshot());
            game.TurnManager.DrawCardsForPlayer(2, 2);
            var next = ClientView(game.ZoneManager.ToSnapshot());

            var draws = Plan(prev, next);
            Assert.IsTrue(CountKind(draws, TransitionKind.DeckDraw) == 2,
                $"对手连抽 2 张必须识别 2 条，实得 {CountKind(draws, TransitionKind.DeckDraw)} 条");
            foreach (var d in draws)
                Assert.IsTrue(d.ToSeat == 2, $"座位必须是 2（实得 {d.ToSeat}）");
        }

        // ============================================================
        // ③ 反例
        // ============================================================

        public void TestDraw_真实快照_牌库未减少不得误判()
        {
            var game = NewGame();
            var prev = ClientView(game.ZoneManager.ToSnapshot());
            var next = ClientView(game.ZoneManager.ToSnapshot());   // 什么都没有发生

            Assert.IsTrue(Plan(prev, next).Count == 0,
                "无变化的快照不得产生任何迁移（桶一个都没变）");
        }

        // ============================================================
        // ④ 占位 uid 稳定性（这是"抽牌动画被整体闪烁干扰"的根因）
        // ============================================================

        private static HashSet<string> HandUids(List<ZoneCardRef> zones, int seat)
        {
            var s = new HashSet<string>();
            foreach (var c in zones)
                if (c != null && c.Zone == CardZone.Hand && c.ZoneOwnerId == seat) s.Add(c.Uid);
            return s;
        }

        private static List<string> DeckUidsInOrder(List<ZoneCardRef> zones, int seat)
        {
            var s = new List<string>();
            foreach (var c in zones)
                if (c != null && c.Zone == CardZone.Deck && c.ZoneOwnerId == seat) s.Add(c.Uid);
            return s;
        }

        /// <summary>
        /// 占位 uid 必须按**区内序号**编号。原先用整份 `Zones` 列表的下标 ⇒ 任何桶条数一变，
        /// 其后所有占位 uid 全漂移 ⇒ 对手手牌 / 场上封印占位每份快照被判成"全新卡"整批重建。
        /// </summary>
        public void TestFilter_占位uid_他区变化不得漂移()
        {
            var game = NewGame();
            var prevOpp = HandUids(ClientView(game.ZoneManager.ToSnapshot()), 2);
            Assert.IsTrue(prevOpp.Count > 0, "前置条件：对手手牌应有占位");

            game.TurnManager.DrawCardsForPlayer(1, 1);   // 我方抽一张：手牌桶与牌库桶条数都变了
            var nextOpp = HandUids(ClientView(game.ZoneManager.ToSnapshot()), 2);

            Assert.IsTrue(prevOpp.SetEquals(nextOpp),
                $"我方抽牌不得让对手手牌的占位 uid 变化（否则整批被当成新卡重建）。"
                + $"新增 {nextOpp.Count - prevOpp.Count} 条");
        }

        /// <summary>牌库占位是"栈"：抽牌只允许末尾少一条，前面几十条的 uid 必须原样不动。</summary>
        public void TestFilter_牌库占位_抽牌只砍末尾()
        {
            var game = NewGame();
            var prev = DeckUidsInOrder(ClientView(game.ZoneManager.ToSnapshot()), 1);
            game.TurnManager.DrawCardsForPlayer(1, 1);
            var next = DeckUidsInOrder(ClientView(game.ZoneManager.ToSnapshot()), 1);

            Assert.IsTrue(prev.Count - 1 == next.Count, $"前置条件：牌库占位应 -1（{prev.Count}→{next.Count}）");

            // 【2026-11-06·A2】占位 uid 现在由 `StableId` 生成，**不是桶内序号**。
            // 于是这条断言的口径必须改：不是"第 i 条相同"（序号编号下这句永远成立、等于没测），
            // 而是"**剩余卡片一条都不许变**，只是少了一条"——
            // 这才是客户端能不能复用同一批占位节点（不闪、不重建）的真正条件。
            var prevSet = new HashSet<string>(System.StringComparer.Ordinal);
            foreach (var u in prev) prevSet.Add(u);
            foreach (var u in next)
                Assert.IsTrue(prevSet.Contains(u),
                    $"抽牌只该让被抽走的那一条消失，其余占位 uid 不得变化（{u} 是新的 ⇒ 客户端会重建节点）");
        }

        /// <summary>反例：墓地 → 手牌（回手）不是抽牌，即便手牌条数增加了。</summary>
        public void TestDraw_真实快照_墓地回手不得误判()
        {
            var game = NewGame();
            var prev = ClientView(game.ZoneManager.ToSnapshot());

            // 先抽一张到手牌，再把它送进墓地 —— 此时"手牌 +1"确实发生过，但牌库也减少了，
            // 所以这一次确实该飞（第一次抽牌）。再做一次"墓地 → 手牌"回手，牌库不再减少，
            // 这时绝不能再报一条抽牌。
            game.TurnManager.DrawCardsForPlayer(1, 1);
            var mid = ClientView(game.ZoneManager.ToSnapshot());

            var hand = new List<ZoneCardRef>();
            foreach (var c in mid)
                if (c != null && c.Zone == CardZone.Hand && c.ZoneOwnerId == 1 && !c.IsHidden) hand.Add(c);
            Assert.IsTrue(hand.Count > 0, "前置条件：手牌应有真卡");
            if (hand.Count == 0) return;

            var inst = game.CardManager.GetInstance(hand[hand.Count - 1].Uid);
            Assert.IsTrue(inst != null, "前置条件：应能取到实例");
            if (inst == null) return;

            game.ZoneManager.MoveToGraveyard(inst, 1);
            var afterGrave = ClientView(game.ZoneManager.ToSnapshot());
            game.ZoneManager.MoveToHand(inst, 1);
            var afterBack = ClientView(game.ZoneManager.ToSnapshot());

            var moves = Plan(afterGrave, afterBack);
            Assert.IsTrue(CountKind(moves, TransitionKind.DeckDraw) == 0,
                $"墓地回手不是抽牌（牌库未减少），不得产出 DeckDraw，实得 {CountKind(moves, TransitionKind.DeckDraw)} 条");
            // 【2026-11-06·A3】但它**确实**是一次换区，必须有一条普通迁移
            // （旧实现这里返回 0 条 ⇒ 墓地回手是瞬移，正是用户说的"与对手互动动画不对"的一类）。
            Assert.IsTrue(CountKind(moves, TransitionKind.ZoneChange) == 1,
                $"墓地 → 手牌必须识别为 1 条 ZoneChange（否则卡瞬移），实得 {CountKind(moves, TransitionKind.ZoneChange)} 条");
        }
    }
}
