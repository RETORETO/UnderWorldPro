using System.Collections.Generic;
using Script.Enums;

namespace Script.UI
{
    /// <summary>
    /// 【2026-11-06·A3】账本所属的**卡池**。
    ///
    /// 为什么必须分开：地区卡（`WorldDeckCards` 里的地区牌堆 + `AreaCards` 里的槽位卡）与玩家卡的
    /// `Zone` 值会撞车 —— 地区牌堆的 `Zone` 也是 `Deck`。合并成一个命名空间的话，
    /// "玩家牌库 → 手牌"与"地区牌堆 → 槽位"会互相串台（两边都会被判成 `DeckDraw` 并抢同一个锚点）。
    /// </summary>
    public enum CardPool
    {
        /// <summary>玩家卡（快照 `Zones`：手牌/牌库/墓地/资产/分数/争夺区/附属/封印/堆叠）。</summary>
        Player = 0,

        /// <summary>地区卡（快照 `AreaCards` + `WorldDeckCards`）。</summary>
        Area = 1,
    }

    /// <summary>
    /// 【2026-11-06·A3】一张卡的**上一帧姿态**（账本条目）。
    ///
    /// 与 `CardPose` 的区别：`CardPose` 只描述"眼睛看到的样子"（位置/朝向/缩略系数），
    /// 账本条目还要回答"它当时在哪个桶里、属于谁、藏在谁身上"，因为下一份快照要靠这三项判断
    /// "有没有发生迁移、迁移该往哪条通道走"。
    /// </summary>
    public struct LedgerEntry
    {
        /// <summary>稳定身份（`ZoneCardRef.StableId`）。账本的主键，跨 `ClearAllUI` 不变。</summary>
        public int StableId;

        /// <summary>上一帧的**节点键**（`_cardUIMap` 等表里的 uid）。
        /// "旧节点要飞走"的方向（回牌库 / 入堆叠）必须靠它找回那个即将被销毁的节点。</summary>
        public string NodeKey;

        public CardPose Pose;

        /// <summary>本条目是否真的记到了位置。false ⇒ 下一份快照不为它造起点（宁可不播，也不要从 (0,0) 飞）。</summary>
        public bool HasPose;

        public CardZone Zone;

        /// <summary>**归属座位**（`CardZoneSeat.Of`）：决定"哪个牌堆"，用于取锚点。</summary>
        public int Seat;

        /// <summary>
        /// **视觉座位**（`CardZoneSeat.ForLayout`）：决定"画在桌子的哪半边"，用于判"桶有没有变"。
        ///
        /// 夺控只改 `ControllerId`（`OwnerId` 不变）⇒ 只看 `Seat` 会漏掉"卡换了半边"这件事，
        /// 表现为瞬移。0 表示"没写"（旧数据/手搓账本），调用方应回落 <see cref="Seat"/>。
        /// </summary>
        public int LayoutSeat;

        /// <summary>上一帧是否为隐藏占位（对手手牌 / 双方牌库）：决定朝向按卡背算。</summary>
        public bool Hidden;

        /// <summary>cat-2 宿主 uid（结附/封印于**卡**）；cat-1 与平铺卡为空。</summary>
        public string HostUid;

        public CardPool Pool;
    }

    /// <summary>
    /// 【2026-11-06·A3】客户端姿态账本：**以 `StableId` 为键**的"上一帧姿态"表。
    ///
    /// ================== 它取代了什么，以及为什么必须换键 ==================
    ///
    /// 之前三轮的做法是"每份快照前扫一遍 `_cardUIMap`，键＝uid"，然后按 uid 去新快照里配对。
    /// 这条路有**两处必然断裂**，都已真机验证：
    ///  · **牌库**里的卡没有独立节点（只是一摞卡背缩略牌）⇒ 扫不到它，"抽牌"永远没有起点；
    ///  · **对手手牌**在客户端是占位条目，uid 形如 `hidden_0_2_97`；一旦它被打到公开区，
    ///    新 uid 变成 `inst_97` ⇒ 两端键不同，`TryGetValue` 恒失败 ⇒ 瞬移。
    ///
    /// 换成 `StableId` 后这两处同时消失：牌库里的卡身份已知（entry 由区域锚点生成），
    /// 占位 → 真卡的身份连续（A2 让占位 uid 里就刻着 `StableId`）。
    ///
    /// ================== 写入时机 ==================
    ///
    /// 每份快照 **排版完成之后、回跳飞行之前**（此时节点的 `GlobalPosition` 就是静止位）。
    /// 写进去的是**目标姿态**，不是飞行中途的位置 —— 这样下一份快照的起点是"上一次排版想去的地方"，
    /// 连发多份快照不会把动画起点越拽越偏。
    ///
    /// 生命周期：跨 `ClearAllUI` 存活（它就是为这个而存在的）；`SwitchViewTo` / 重连 / 新对局清空。
    /// 每份快照结束按"本份还存在的 StableId"剪枝，不会无界增长。
    /// </summary>
    public sealed class CardPoseLedger
    {
        private readonly Dictionary<int, LedgerEntry> _byStableId = new Dictionary<int, LedgerEntry>();
        private readonly List<int> _garbage = new List<int>();

        /// <summary>当前账本条目数（诊断/测试用）。</summary>
        public int Count => _byStableId.Count;
        internal IReadOnlyDictionary<int, LedgerEntry> Entries => _byStableId;

        public void Clear() => _byStableId.Clear();

        public bool TryGet(int stableId, out LedgerEntry entry)
        {
            if (stableId <= 0) { entry = default; return false; }
            return _byStableId.TryGetValue(stableId, out entry);
        }

        /// <summary>写入（同 StableId 覆盖）。`StableId &lt;= 0` 一律丢弃 —— 那是"身份未知"，不是一张卡。</summary>
        public void Set(in LedgerEntry entry)
        {
            if (entry.StableId <= 0) return;
            _byStableId[entry.StableId] = entry;
        }

        public bool Remove(int stableId) => stableId > 0 && _byStableId.Remove(stableId);

        /// <summary>
        /// 剪枝：只保留本份快照里还存在的 `StableId`。
        /// 卡被放逐 / 移出对局后它的条目就该消失，否则"回到场上"会从一张早就不在的位置起飞。
        /// </summary>
        public void Prune(HashSet<int> alive)
        {
            if (alive == null) return;
            if (alive.Count == 0)
            {
                if (_byStableId.Count > 0) _byStableId.Clear();
                return;
            }

            _garbage.Clear();
            foreach (var kv in _byStableId)
                if (!alive.Contains(kv.Key)) _garbage.Add(kv.Key);
            for (int i = 0; i < _garbage.Count; i++) _byStableId.Remove(_garbage[i]);
            _garbage.Clear();
        }

        /// <summary>
        /// 只读快照（规划器的输入）。刻意**拷贝**一份：
        /// 规划发生在写账本之前，若直接暴露内部字典，"规划中顺手写账本"会边迭代边修改。
        /// 每份快照一次拷贝，量级 O(卡数)，可忽略。
        /// </summary>
        public Dictionary<int, LedgerEntry> Snapshot() => new Dictionary<int, LedgerEntry>(_byStableId);
    }
}
