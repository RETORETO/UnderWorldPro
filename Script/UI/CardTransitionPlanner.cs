using System;
using System.Collections.Generic;
using Script.Enums;
using Script.Net;

namespace Script.UI
{
    /// <summary>
    /// 【2026-11-06·A3】一次"卡迁移"的类别。
    ///
    /// 这不是"四种猜测判据"的翻版，而是**同一份事实的标签**：`StableId` 在两份快照里的桶变了，
    /// 按"从哪个桶到哪个桶"命名，消费端据此只决定"起点从哪儿取"。判定本身只有一条规则
    /// （见 <see cref="CardTransitionPlanner"/>）。
    /// </summary>
    public enum TransitionKind
    {
        None = 0,

        /// <summary>牌库 → 其它（抽到手 / 直接检索上场）。牌库条目没有独立节点 ⇒ 起点＝牌堆锚点 + 缩略系数 + 背面。</summary>
        DeckDraw = 1,

        /// <summary>其它 → 牌库（洗回 / 放回牌顶）。旧节点要飞向牌堆面板并缩小 ⇒ 走 `CardFlyLayer`。</summary>
        DeckReturn = 2,

        /// <summary>其它 → 堆叠。堆叠条目不是卡节点 ⇒ 旧节点飞向堆叠面板。</summary>
        StackIn = 3,

        /// <summary>堆叠 → 其它。结算出栈：条目淡出，卡从堆叠面板起飞落到墓地/争夺区/手牌。</summary>
        StackOut = 4,

        /// <summary>cat-2 内部区域 → 外部（解除结附 / 揭露封印）。上一帧它只是宿主的角标，起点＝宿主位置。</summary>
        AttachReveal = 5,

        /// <summary>外部 → cat-2 内部区域（结附 / 封印到某张卡）。终点是角标，无位移语义，一般不播。</summary>
        AttachHide = 6,

        /// <summary>普通换区（含"换座位归属"与"换地区"）。起点＝账本里那张卡上一帧的位置。</summary>
        ZoneChange = 7,
    }

    /// <summary>
    /// 【2026-11-06·A3】一条迁移事件（规划器的输出）。
    ///
    /// 纯数据、不含 Godot 节点 —— 消费端（`ArenaOl`）按 <see cref="Kind"/> 分派到
    /// `CardMoveAnim.ApplyAll`（起点型）或 `CardFlyLayer.Adopt`（终点型）。
    /// </summary>
    public readonly struct CardTransition
    {
        public readonly int StableId;

        /// <summary>上一帧的节点键（找"即将被销毁的那个节点"用；可能为空＝上一帧没有节点）。</summary>
        public readonly string FromNodeKey;

        /// <summary>本份快照的 uid（新节点键）。</summary>
        public readonly string ToUid;

        public readonly CardZone FromZone;
        public readonly CardZone ToZone;
        public readonly int FromSeat;
        public readonly int ToSeat;

        public readonly TransitionKind Kind;

        /// <summary>账本里记下的上一帧姿态。被迁移的卡照它起飞。</summary>
        public readonly CardPose FromPose;

        /// <summary>上一帧这份姿态是否可信（false ⇒ 不播，宁可不飞也不要从 (0,0) 飞）。</summary>
        public readonly bool HasFromPose;

        public readonly CardPool Pool;

        public CardTransition(int stableId, string fromNodeKey, string toUid,
            CardZone fromZone, CardZone toZone, int fromSeat, int toSeat,
            TransitionKind kind, in CardPose fromPose, bool hasFromPose, CardPool pool)
        {
            StableId = stableId;
            FromNodeKey = fromNodeKey;
            ToUid = toUid;
            FromZone = fromZone;
            ToZone = toZone;
            FromSeat = fromSeat;
            ToSeat = toSeat;
            Kind = kind;
            FromPose = fromPose;
            HasFromPose = hasFromPose;
            Pool = pool;
        }

        /// <summary>
        /// 方向：**旧节点要整块飞走**（不是给新节点补起点）。
        /// 这两种方向必须由 `CardFlyLayer` 接管旧节点 —— 新快照里那张卡没有对应的新节点
        /// （牌库/堆叠都不是 `CardUI`），`ApplyAll` 无从下手。
        /// </summary>
        public bool LeavesField => Kind == TransitionKind.DeckReturn || Kind == TransitionKind.StackIn;
    }

    /// <summary>
    /// 【2026-11-06·A3】迁移规划器：**纯函数**，输入"上一帧账本 + 本份快照"，输出迁移事件表。
    ///
    /// ================== 设计要点 ==================
    ///
    /// 判定规则**只有一条**：
    /// ```
    /// 同一个 StableId 在两份快照里的桶（区域 / 座位 / 宿主）不同 ⇒ 一条迁移
    /// ```
    /// 这条规则之所以能成立，是因为 A2 把"卡的身份"从 uid 里剥出来做成了 `StableId`：
    ///  · 牌库对双方隐藏、对手手牌是占位 —— 身份都还在；
    ///  · "对手手牌 → 争夺区"时 uid 从 `hidden_0_2_97` 变 `inst_97`，`StableId` 仍是 97。
    ///
    /// ================== 为什么不再需要"预算"和"优先级" ==================
    ///
    /// 旧实现有四条独立判据（抽牌/回牌库/宿主展开/堆叠），各自往同一张 `Dictionary&lt;uid, CardPose&gt;`
    /// 里塞起点，于是必须靠"牌库条数预算"防重复、靠"谁先写谁赢"防冲突 —— 那些补丁正是
    /// "与对手互动时动画错位"的来源。
    /// 现在一张卡在一份快照里**最多产出一条迁移**（按 StableId 遍历、桶不变就跳过），
    /// 冲突从结构上不存在；条数预算也不需要了，因为"哪张牌从牌堆出来了"已经是确定事实。
    ///
    /// ================== 反例守卫（保留，仍然必要） ==================
    ///  · `StableId &lt;= 0`（旧服务端 / 手搓数据）一律跳过 —— **不猜**；
    ///  · 上一帧账本里没有这个 StableId ⇒ 它是真正新出现的卡（衍生物/重连首帧），不播；
    ///  · 桶没变 ⇒ 不产事件（同区重排/翻面/横置由 `ApplyAll` 按 uid 比对处理，不能重复播）。
    ///
    /// 纯函数、不依赖 Godot 节点 ⇒ headless 可直测（`CardTransitionPlannerTests`）。
    /// </summary>
    public static class CardTransitionPlanner
    {
        /// <summary>
        /// 规划一份快照里的全部迁移。
        /// </summary>
        /// <param name="prev">上一帧账本（`CardPoseLedger.Snapshot()`）。为空 ⇒ 首帧，返回空表。</param>
        /// <param name="next">本份快照的卡列表（玩家卡传 `Zones`，地区卡传 `AreaCards` / `WorldDeckCards`）。</param>
        /// <param name="pool">这批卡属于哪个池（决定"牌库"指的是玩家牌库还是地区牌堆）。</param>
        public static List<CardTransition> Plan(
            Dictionary<int, LedgerEntry> prev, List<ZoneCardRef> next, CardPool pool)
        {
            var result = new List<CardTransition>();
            if (prev == null || prev.Count == 0 || next == null) return result;

            var seen = new HashSet<int>();
            foreach (var r in next)
            {
                if (r == null) continue;
                if (r.StableId <= 0) continue;                       // 身份未知：不猜
                if (!seen.Add(r.StableId)) continue;                 // 同快照重复（理论上不会）
                if (!prev.TryGetValue(r.StableId, out var p)) continue;  // 真正新出现：没有"上一帧"
                if (p.Pool != pool) continue;                        // 跨池不是迁移（玩家牌库 ≠ 地区牌堆）

                int toSeat = CardZoneSeat.Of(r);
                int toLayoutSeat = CardZoneSeat.ForLayout(r);
                string toHost = HostOf(r);

                bool zoneChanged = p.Zone != r.Zone;
                // 【D1】"换了哪半边"必须用**视觉座位**判：夺控只改 `ControllerId`，
                // `Zone`/`ZoneOwnerId`/`OwnerId` 全都不变 ⇒ 只看 `Seat` 会漏掉整件事，
                // 排版已经把卡搬到另一半边、而这里认为"没变"⇒ 卡瞬移、没有位移。
                // `LayoutSeat <= 0` 是"账本没写"（旧条目/测试手搓）⇒ 回落归属座位，行为与改动前一致。
                int prevLayoutSeat = p.LayoutSeat > 0 ? p.LayoutSeat : p.Seat;
                bool layoutSeatChanged = prevLayoutSeat != toLayoutSeat;
                bool hostChanged = !string.Equals(p.HostUid ?? "", toHost ?? "", StringComparison.Ordinal);
                if (!zoneChanged && !layoutSeatChanged && !hostChanged) continue;   // 桶没变

                var kind = Classify(p, r, toHost, pool);
                if (kind == TransitionKind.None) continue;

                result.Add(new CardTransition(
                    r.StableId, p.NodeKey, r.Uid,
                    p.Zone, r.Zone, p.Seat, toSeat,
                    kind, p.Pose, p.HasPose, pool));
            }
            return result;
        }

        /// <summary>
        /// 把"上一份快照"直接编成账本索引（`StableId → 桶位置`，**不含屏幕姿态**）。
        ///
        /// 用途只有一个：**测试与离线取证**。运行时账本还带真实姿态（`HasPose=true`），
        /// 而这里没有节点可问，位置一律留空（`HasPose=false`）—— 迁移仍然被识别出来，
        /// 只是消费端不会为它回跳。这样"判据对不对"与"起点坐标对不对"就能分开测，
        /// 不会像以前那样被"UI 里刚好有这张卡"掩盖。
        /// </summary>
        public static Dictionary<int, LedgerEntry> Index(List<ZoneCardRef> zones, CardPool pool)
        {
            var map = new Dictionary<int, LedgerEntry>();
            if (zones == null) return map;
            foreach (var c in zones)
            {
                if (c == null || c.StableId <= 0) continue;
                map[c.StableId] = new LedgerEntry
                {
                    StableId = c.StableId,
                    NodeKey = c.Uid,
                    Pose = default,
                    HasPose = false,
                    Zone = c.Zone,
                    Seat = CardZoneSeat.Of(c),
                    LayoutSeat = CardZoneSeat.ForLayout(c),
                    Hidden = c.IsHidden,
                    HostUid = HostOf(c),
                    Pool = pool,
                };
            }
            return map;
        }

        /// <summary>
        /// 按"从哪个桶到哪个桶"给迁移贴标签。**只影响起点怎么取，不影响要不要播**。
        /// 顺序有意义（牌库/堆叠优先于宿主），但四类互斥，不会互相覆盖。
        /// </summary>
        private static TransitionKind Classify(LedgerEntry p, ZoneCardRef r, string toHost, CardPool pool)
        {
            // 【2026-11-06·B6】**无 → 无 不产事件**：牌库与堆叠都没有"这张卡"的节点，
            // 两端口都看不到任何主体 ⇒ 播不了，也看不出少了什么（规划文档 §3 原话）。
            // 之前"牌库 → 堆叠"会被贴成 `DeckDraw`、"堆叠 → 牌库"被贴成 `DeckReturn`，
            // 而 `DeckReturn.LeavesField=true` 会让下游去"把旧节点交给飞行层" ——
            // 靠 `FindUiByKey` 找不到节点才没出事，属于运气而非契约。
            bool fromNoNode = p.Zone == CardZone.Deck || p.Zone == CardZone.Stack;
            bool toNoNode = r.Zone == CardZone.Deck || r.Zone == CardZone.Stack;
            if (fromNoNode && toNoNode) return TransitionKind.None;

            // 地区池：牌堆 ↔ 槽位（`Zone == Deck` 在这里指地区牌堆，靠 pool 区分）
            if (pool == CardPool.Area)
            {
                if (p.Zone == CardZone.Deck && r.Zone != CardZone.Deck) return TransitionKind.DeckDraw;
                if (p.Zone != CardZone.Deck && r.Zone == CardZone.Deck) return TransitionKind.DeckReturn;
                return TransitionKind.ZoneChange;
            }

            if (p.Zone == CardZone.Deck) return TransitionKind.DeckDraw;
            if (r.Zone == CardZone.Deck) return TransitionKind.DeckReturn;
            if (r.Zone == CardZone.Stack) return TransitionKind.StackIn;
            if (p.Zone == CardZone.Stack) return TransitionKind.StackOut;

            // cat-2：上一帧藏在某个宿主身上（只是角标），本份不再是 ⇒ 从宿主体内展开
            bool wasInside = !string.IsNullOrEmpty(p.HostUid);
            bool isInside = !string.IsNullOrEmpty(toHost);
            if (wasInside && !isInside) return TransitionKind.AttachReveal;
            if (!wasInside && isInside) return TransitionKind.AttachHide;

            return TransitionKind.ZoneChange;
        }

        /// <summary>
        /// 该卡是否"藏在某个宿主身上"，是则返回宿主 uid。
        ///
        /// 🔴 cat-1（结附/封印于**地区**）返回 null：那种卡 `AttachedToUid/SealedByUid` 为空，
        /// 且在地区内**平铺可见**（用户明确要求"结附/封印于地区一律不折叠"）⇒ 它有真位置，
        /// 走 `ZoneChange` 常规路径即可，不能当成"从宿主体内展开"。
        /// </summary>
        public static string HostOf(ZoneCardRef c)
        {
            if (c == null) return null;
            if (c.IsAttached && !string.IsNullOrEmpty(c.AttachedToUid)) return c.AttachedToUid;
            if (c.IsSeal && !string.IsNullOrEmpty(c.SealedByUid)) return c.SealedByUid;
            return null;
        }
    }
}
