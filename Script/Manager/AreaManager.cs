using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Enums;
using Script.Game.Entities;
using Script.Data.Effects;
using Script.Data.Effects.Contracts;

/// <summary>
/// AreaManager - 地区管理器（纯逻辑层）
/// 职责：管理世界牌库、地区生命周期（创建/赢取/替换）、势力标记
/// 不直接持有或操作任何 UI 节点；所有 UI 刷新通过事件通知 Arena 订阅。
/// </summary>
public partial class AreaManager : Node
{
    // ============================================================
    // 事件（供 Arena UI 订阅，参数均为纯数据，不泄漏 UI 类型）
    // ============================================================
    /// <summary>地区被赢取：携带地区 UID 与是否为任务地区（UI 层处理得分区移动等）。
    /// 若是普通地区被替换，新地区数据通过 OnAreaReplaced 事件外抛。</summary>
    public event Action<string, bool> OnAreaWon;
    /// <summary>普通地区被替换为新地区：携带旧地区 UID 与新地区实例（UI 层负责刷新 AreaSlot 显示）</summary>
    public event Action<string, CardInstance> OnAreaReplaced;
    /// <summary>地区从战场移除（任务地区赢取或牌库空）：携带地区索引（1-based）</summary>
    public event Action<int> OnAreaRemoved;
    /// <summary>需要刷新世界牌库显示</summary>
    public event Action OnWorldDeckChanged;
    /// <summary>某地区势力标记变化：携带地区 UID 与双方标记数（UI 层刷新对应 AreaSlot）</summary>
    public event Action<string, int, int> OnMarksChanged;

    /// <summary>基础地区赢取完成（5步结算后）：携带 (areaUid, winnerId, scoreGained)，供 UI 刷新计分区与总分显示</summary>
    public event Action<string, int, int> OnAreaWonResolved;
    public event Action<CardInstance, int> OnTaskAreaWonResolved;

    // ============================================================
    // 依赖
    // ============================================================
    private WorldDeckManager _worldDeckManager;
    private ZoneManager _zoneManager;
    private StackManager _stackManager;
    private PlayerManager _playerManager;

    /// <summary>【P1】触发广播封装层（由 GameInitializer 注入）：用于 OnAreaWon / OnMarkerPlaced 发点。</summary>
    private Script.Manager.TriggerEmitPoints _triggerEmitPoints;
    public void SetTriggerEmitPoints(Script.Manager.TriggerEmitPoints emitPoints) => _triggerEmitPoints = emitPoints;
    private CardManager _cardManager; // 跨进程投影：ApplySnapshot 用 RebuildFromRef 重建地区卡实例

    // 势力标记数据：按地区 UID 记录双方标记数（不实现赢取，仅累记）
    private Dictionary<string, (int p1, int p2)> _marks = new Dictionary<string, (int p1, int p2)>();

    /// <summary>
    /// 【NP74·2026-11-21】"**效果直接赢得本地区**"的排队请求（CQ033 血肉之屋②）。
    ///
    /// 为什么需要队列：`TryStartAreaWin` 第一行就是 `if (!stackManager.IsEmpty) return;`
    /// （赢取地区只在堆叠为空时启动，防止同一次结算里重入第二个赢取条目）；
    /// 而效果动作**永远在结算期间**执行（堆叠非空）⇒ 直接调会被**静默 return**，连一行日志都没有，
    /// 表现就是"卡文写了赢取、结算也走了、地区没动"。故动作只**登记**，由收尾点统一兑现。
    ///
    /// 判据仍收在 `TryStartAreaWin` 里（它已覆盖三处收尾：`ResolveStackTop` /
    /// `OnEngineChainSettled` / `GrantPriorityAfterCombatStep`），所以调用方一处都不用改。
    /// </summary>
    private readonly List<(string AreaUid, int WinnerId)> _pendingWins = new List<(string, int)>();

    // 纯逻辑地区注册表：地区 UID → 槽位信息（与 UI 的 AreaSlot 同步，但本类不持有 UI 引用）
    private class AreaInfo
    {
        public int SlotIndex;            // 1-based 槽位编号（动态，任务地区销毁后前移）
        public int RequiredPower;        // 赢取所需势力值
        public CardCategory Category;    // Land=基础地区；Quest|Land=任务地区
        public int Score;                // 计入总分的分数
        public CardInstance Instance;    // 彻底方案B：地区卡实例（赢取时 MoveToScore 进分数区）
    }
    private Dictionary<string, AreaInfo> _areas = new Dictionary<string, AreaInfo>();
    private readonly Dictionary<int, int> _taskAreaWins = new Dictionary<int, int>();

    public int GetTaskAreaWinCount(int playerId)
        => _taskAreaWins.TryGetValue(playerId, out int count) ? count : 0;

    public Dictionary<int, int> GetTaskAreaWinSnapshot() => new(_taskAreaWins);

    /// <summary>注册/更新一个地区到逻辑注册表（Arena 在创建/替换/前移槽位时调用）。
    /// areaUid 即 CardInstance.UID（彻底方案B：用实例 UID 作为槽位身份 ID）。</summary>
    public void RegisterArea(string areaUid, int slotIndex, CardInstance instance)
    {
        if (string.IsNullOrEmpty(areaUid) || instance == null) return;
        var data = instance.AreaTemplate;
        if (data == null) return;
        _areas[areaUid] = new AreaInfo
        {
            SlotIndex = slotIndex,
            RequiredPower = data.RequiredPower,
            Category = data.Category,
            Score = data.Score,
            Instance = instance,
        };
    }

    internal void AppendTaskArea(CardInstance card)
    {
        int slot = _areas.Count == 0 ? 1 : _areas.Values.Max(area => area.SlotIndex) + 1;
        RegisterArea(card.UID, slot, card);
    }

    /// <summary>移除一个地区（任务地区销毁时调用）</summary>
    public void UnregisterArea(string areaUid)
    {
        if (!string.IsNullOrEmpty(areaUid)) _areas.Remove(areaUid);
    }

    /// <summary>返回当前所有地区 UID，按【真实槽位编号 SlotIndex 升序】排列。
    /// 这是"地区编号"的权威顺序（与 Arena._areaSlots / UI 显示一致），
    /// 不受卡牌插入顺序影响，避免对抗阶段结算串地区。</summary>
    public List<string> GetOrderedAreaUids()
    {
        var list = _areas.Keys.ToList();
        list.Sort((a, b) => _areas[a].SlotIndex.CompareTo(_areas[b].SlotIndex));
        return list;
    }

    /// <summary>返回当前所有地区卡实例，按【真实槽位编号 SlotIndex 升序】排列。
    /// 供 UI（含联机 ArenaOl 快照驱动）按场上顺序渲染地区槽位。</summary>
    public List<CardInstance> GetOrderedAreaInstances()
    {
        var ordered = GetOrderedAreaUids();
        var list = new List<CardInstance>(ordered.Count);
        foreach (var uid in ordered)
            if (_areas.TryGetValue(uid, out var info)) list.Add(info.Instance);
        return list;
    }

    /// <summary>查询某地区 UID 对应的真实槽位编号（1-based）；未注册返回 0。</summary>
    public int GetSlotIndex(string areaUid)
        => (!string.IsNullOrEmpty(areaUid) && _areas.TryGetValue(areaUid, out var info)) ? info.SlotIndex : 0;

    /// <summary>某地区 UID 的**地区卡实例**（未注册返回 null）。</summary>
    public CardInstance GetAreaInstance(string areaUid)
        => (!string.IsNullOrEmpty(areaUid) && _areas.TryGetValue(areaUid, out var info)) ? info.Instance : null;

    /// <summary>
    /// 【P3·K21·JC041】该地区是否具有指定**地区子类别**（"水域"是**地区卡**的子类别，例：
    /// `Cards/Data/AreaCards/DQ001_chenmodefeixu.tres` 的 `SubCategories = ["遗迹","水域"]`）。
    /// 判定**两段**（MSLC05 起）：先读地区**实例**上的运行期授予（`CardInstance.HasSubCategory`，
    /// 供 TK002 黄昏界域这类"受此结附的地区额外具有X类别"），再回落到**模板** `AreaCardData.SubCategories`。
    /// ⇒ 地区**有**实例级形态，"只看模板"是旧口径，已作废。
    /// </summary>
    public bool AreaHasSubCategory(string areaUid, string subCategory)
    {
        if (string.IsNullOrWhiteSpace(areaUid) || string.IsNullOrWhiteSpace(subCategory)) return false;
        string want = subCategory.Trim();
        var inst = GetAreaInstance(areaUid);
        if (inst == null) return false;
        // 【LC 秘社批2·2026-11-08·MSLC05】先认**实例上的运行期授予**：
        // TK002 黄昏界域「受此结附的地区额外具有黄昏和异界类别」这类效果是给**地区实例**
        // 授予子类别（`CardInstance.Grant("SubCategory", …)`），模板里没有、不能用上面的模板扫描代替。
        // 旧行为不变：没被授予时 `CurrentSubCategories` 不含该子类别，自然落到下面的模板判定。
        if (inst.HasSubCategory(want)) return true;
        var subs = inst.AreaTemplate?.SubCategories;
        if (subs == null) return false;
        foreach (var s in subs)
            if (string.Equals(s, want, System.StringComparison.Ordinal)) return true;
        return false;
    }

    /// <summary>任务地区销毁后，其后的槽位编号前移（Arena 在前移 AreaSlot 时同步调用）</summary>
    public void ShiftSlotIndicesFrom(int removedSlotIndex)
    {
        foreach (var kv in _areas)
            if (kv.Value.SlotIndex > removedSlotIndex) kv.Value.SlotIndex--;
    }

    // ============================================================
    // 初始化
    // ============================================================
    public void Initialize(WorldDeckManager worldDeckManager, ZoneManager zoneManager, StackManager stackManager,
        PlayerManager playerManager = null)
    {
        _worldDeckManager = worldDeckManager;
        _zoneManager = zoneManager;
        _stackManager = stackManager;
        _playerManager = playerManager;
        GD.Print("✅ AreaManager 初始化完成");
    }

    /// <summary>
    /// 对局级重置（B2：单场景常驻 + 显式 Reset）。
    /// 由 GameInitializer.ResetMatch 调用：清空地区注册表与势力标记（AreaInfo 持有的地区卡实例引用随之释放）。
    /// </summary>
    public void Reset()
    {
        _areas.Clear();
        _marks.Clear();
        _taskAreaWins.Clear();
        // 【NP74】对局级重置必须清空"效果指定赢取"的排队请求：地区注册表已清，
        // 残留请求只会在下一次收尾时被当作"地区已注销"逐条丢弃（打三条 PrintErr），换局日志会被污染。
        if (_pendingWins.Count > 0)
            GD.Print($"[AreaManager] Reset: 丢弃 {_pendingWins.Count} 条未兑现的赢取请求");
        _pendingWins.Clear();
        GD.Print("[AreaManager] Reset: 地区注册表与势力标记已清空");
    }

    // ============================================================
    // 世界牌库查询
    // ============================================================
    public int WorldDeckCount => _worldDeckManager?.Count ?? 0;

    // ============================================================
    // 初始地区抽取（彻底方案B：返回地区卡实例列表）
    // ============================================================
    public List<CardInstance> DrawInitialAreas(int count = 3)
    {
        return _worldDeckManager?.DrawTop(count) ?? new List<CardInstance>();
    }

    // ============================================================
    // 新增地区：从世界牌库顶抽一张，返回实例（UI 层负责创建 AreaSlot）
    // ============================================================
    public CardInstance DrawNewArea()
    {
        CardInstance instance = _worldDeckManager?.DrawTop();
        if (instance == null)
        {
            GD.Print("⚠️ [AreaManager] 世界牌库已空，无法新增地区");
            return null;
        }
        GD.Print($"[AreaManager] 抽出新地区: {instance.AreaTemplate?.CardName}（牌库剩余 {WorldDeckCount} 张）");
        OnWorldDeckChanged?.Invoke();
        return instance;
    }

    // ============================================================
    // 打出任务地区：从牌库抽一张，返回实例（UI 层负责创建 AreaSlot）
    // ============================================================
    public CardInstance DrawTaskArea()
    {
        CardInstance instance = _worldDeckManager?.DrawTop();
        if (instance == null)
        {
            GD.Print("⚠️ [AreaManager] 世界牌库已空，无法打出任务地区");
            return null;
        }
        GD.Print($"[AreaManager] 抽出任务地区: {instance.AreaTemplate?.CardName}");
        OnWorldDeckChanged?.Invoke();
        return instance;
    }

    // ============================================================
    // 地区赢取处理（核心需求 6.6 + 用户补充5步流程）
    // 规则简化版：堆叠为空时，扫描所有【基础地区】(Category==Land)，
    // 取编号最小、且某方标记 ≥ RequiredPower 者，将其"赢取地区"条目入栈（复制 UI），
    // 经响应窗口后执行步骤1~5结算。任务地区(Quest|Land)走独立规则（本期沿用移除逻辑）。
    // ============================================================

    /// <summary>检查当前可赢取的地区列表（按槽位编号升序），返回 (areaUid, winnerId)。</summary>
    public List<(string areaUid, int winnerId)> CheckWinableAreas()
    {
        var result = new List<(string areaUid, int winnerId)>();
        foreach (var kv in _areas)
        {
            var info = kv.Value;
            if ((info.Category & CardCategory.Land) == 0) continue;
            var m = GetPowerForAreaWin(kv.Key);
            int required = info.RequiredPower;
            if (required <= 0) continue;

            int winner = 0;
            if (m.p1 >= required && m.p1 > m.p2) winner = 1;
            else if (m.p2 >= required && m.p2 > m.p1) winner = 2;
            else if (m.p1 >= required && m.p1 == m.p2) winner = 0; // 平局标记不可能同时≥且相等除非 >0；安全默认
            if (winner == 0) continue;

            result.Add((kv.Key, winner));
        }
        // 按槽位编号升序
        result.Sort((a, b) =>
            _areas[a.areaUid].SlotIndex.CompareTo(_areas[b.areaUid].SlotIndex));
        return result;
    }

    /// <summary>
    /// 尝试启动赢取：仅当堆叠为空时，从可赢取基础地区中取编号最小者入栈。
    /// 由 TurnManager 在"势力对抗后"及"每次堆叠结算清空后"调用。
    ///
    /// 【规则书·赢取地区流程（`文档/需求与规则/赢取地区流程.txt`）】
    ///   1 先手获得行动权（双方可在有行动权时发动快速行动）→ 2 地区牌进赢取者计分区
    ///   → 3 区内角色/附属回各自牌库底 → 4 翻新地区补充 → 5 赢取者可选择是否发动该地区的赢取触发能力。
    ///
    /// 【广播点＝第1步（用户口径 2026-10-21）】"广播就是在第一步，先手玩家获得行动权、双方玩家可以在具有行动权时
    /// 发动快速行动这个时候，并且第一步结算完才会进入第二步。"
    /// ⇒ 本方法先把 `StackEntry{Kind=AreaWon}` 入栈（该条目的**优先权窗口就是第1步**），**随即**广播 `OnAreaWon`：
    ///   收集到的"当你赢取本地区时…"触发**入堆叠在该条目之上**（`触发效果相关需求.txt` §一.1：
    ///   赢取地区效果"检测到的瞬间直接入堆叠，永远在堆叠底部〔最先入、最后结算〕"）。
    /// ⇒ 堆叠 LIFO ⇒ **赢取触发先结算**，然后才轮到该条目结算步骤2~4（计分 → 区内卡归位 → 换新地区）。
    ///   这正是"第一步结算完才会进入第二步"，也让 JC079/JC120 的落地动作在**卡还在场上**时执行
    ///   （不需要任何"兜底去处替代"）。
    /// </summary>
    public void TryStartAreaWin(StackManager stackManager)
    {
        // JC079 等先于赢区条目计分并结束游戏。终局清栈不能被当作新的空栈赢区窗口。
        if (_playerManager?.IsGameOver == true) return;
        if (stackManager == null || !stackManager.IsEmpty) return;

        // 【NP74·2026-11-21】先兑现"效果指定赢取"的排队请求（CQ033 ②「你赢得本地区」）。
        // 放在势力达标检查**之前**：效果指定的赢取是"卡文直接命令"，不参与 `CheckWinableAreas`
        // 的势力值比较（CQ033 的达标条件写在卡侧门禁里，不是势力标记）。
        // 一次只入一个（入栈后堆叠非空，剩下的一条留到下一次收尾），语义与"逐条结算"一致。
        if (TryFlushPendingWins(stackManager)) return;

        var winable = CheckWinableAreas();
        if (winable.Count == 0) return;

        var (areaUid, winnerId) = winable[0];   // 编号最小者
        StartAreaWin(stackManager, areaUid, winnerId, "势力标记达标");
    }

    /// <summary>
    /// 【NP74】登记一条"效果直接赢得某地区"的请求（`ActionVerb.Win` 的唯一入口）。
    ///
    /// · 堆叠为空 ⇒ 立即入栈（理论上只在非结算期被调用时才走到这里）；
    /// · 堆叠非空 ⇒ 排队，由 `TryStartAreaWin` 在收尾点兑现。
    /// · 同一地区**只排一次**：两个来源同时赢同一地区时先到者生效，后到者丢弃并留痕（不静默）。
    /// </summary>
    public void RequestAreaWin(string areaUid, int winnerId)
    {
        if (_playerManager?.IsGameOver == true) return;
        if (string.IsNullOrEmpty(areaUid) || winnerId < 1)
        {
            GD.PrintErr($"[AreaManager] ⚠ 赢取请求参数非法：地区='{areaUid}'，赢取者=P{winnerId} → 忽略");
            return;
        }
        if (!_areas.ContainsKey(areaUid))
        {
            GD.PrintErr($"[AreaManager] ⚠ 赢取请求被忽略：地区 {areaUid} 未注册（已换新/未落地）");
            return;
        }
        if (_stackManager != null && _stackManager.IsEmpty)
        {
            StartAreaWin(_stackManager, areaUid, winnerId, "效果指定");
            return;
        }
        foreach (var p in _pendingWins)
        {
            if (!string.Equals(p.AreaUid, areaUid, System.StringComparison.Ordinal)) continue;
            GD.Print($"[AreaManager] ⏹ 赢取请求去重：地区 {areaUid} 已在队列中（先到者 P{p.WinnerId} 生效）" +
                     $"，本次 P{winnerId} 忽略");
            return;
        }
        _pendingWins.Add((areaUid, winnerId));
        GD.Print($"⚑ [AreaManager] 地区 {areaUid} 由效果直接判定\"赢得本地区\"（赢取者 P{winnerId}）" +
                 "→ 结算进行中，排队等堆叠清空");
    }

    /// <summary>出队并兑现一条排队请求；返回是否兑现（false ＝ 队列空或全被丢弃）。</summary>
    private bool TryFlushPendingWins(StackManager stackManager)
    {
        while (_pendingWins.Count > 0)
        {
            var (areaUid, winnerId) = _pendingWins[0];
            _pendingWins.RemoveAt(0);
            if (!_areas.ContainsKey(areaUid))
            {
                GD.PrintErr($"[AreaManager] ⛔ 排队的赢取请求被丢弃：地区 {areaUid} 已注销（可能已被赢走/换新）");
                continue;
            }
            StartAreaWin(stackManager, areaUid, winnerId, "效果指定（排队兑现）");
            return true;
        }
        return false;
    }

    /// <summary>
    /// 【NP74】入栈一条 `AreaWon` 并广播第 1 步的赢取触发。
    ///
    /// 两个入口（势力达标 / 效果指定）**共用**本方法：入栈字段、广播时机、槽位快照三件事
    /// 必须只有一份实现——各写一份的话，"效果指定"那条迟早会漏掉 `OnAreaWon` 或漏填 `WonAreaSlotIndex`。
    /// </summary>
    private void StartAreaWin(StackManager stackManager, string areaUid, int winnerId, string why)
    {
        if (stackManager == null || !_areas.TryGetValue(areaUid, out var info))
        {
            GD.PrintErr($"[AreaManager] ⚠ 赢取入栈被跳过：地区 {areaUid} 未注册");
            return;
        }
        var entry = new StackEntry
        {
            OwnerId = winnerId,
            IsCard = false,
            Kind = ResolveKind.AreaWon,
            EffectText = $"赢取地区（槽位{info.SlotIndex}）",
            WonAreaUid = areaUid,
            WonAreaSlotIndex = info.SlotIndex,
            WinnerId = winnerId,
        };
        stackManager.Push(entry);
        GD.Print($"⚑ [AreaManager] 地区 {areaUid} (槽位{entry.WonAreaSlotIndex}) {why}，入栈等待结算（赢取者 P{winnerId}）");

        // 【步骤1·赢取地区触发】先手获得行动权这一时机：收集/派发"当你赢取本地区时…"触发。
        // 此刻区内卡都还在原地区（步骤3 的归位尚未跑）⇒ 条件（本地区）与目标都能正确取到。
        // 这些触发入堆叠在"赢取地区"条目**之上** ⇒ 先结算触发，再结算条目的步骤2~4。
        _triggerEmitPoints?.OnAreaWon(areaUid, winnerId);
    }

    /// <summary>
    /// 【P3·撤回】判定一张卡是否"拥有撤回能力"（**当前有效**）：运行期授予的 `撤回` 关键字 ∪ 卡面固有声明；
    /// 【2026-09 用户口径·通用】背面朝上的卡（暗藏者）不提供其效果 ⇒ `撤回` 同样休眠，故走 `HasActiveKeyword`。
    /// </summary>
    private static bool HasWithdraw(CardInstance card) => card != null && card.HasActiveKeyword("撤回");

    /// <summary>【P3·撤回】把带撤回能力的卡移回其 OWNER 手牌（地区被赢取时的去向替代）。</summary>
    private void ReturnWithdrawToHand(CardInstance card)
    {
        if (card == null) return;
        // 走 CardManager 的"退回手牌"收口（解持续效果 + 复位状态 + 移动），语义与"回手"完全一致。
        if (_cardManager != null) _cardManager.ReturnCardToHand(card);
        else _zoneManager?.MoveToHand(card, card.OwnerId);
        GD.Print($"[AreaManager] 撤回：{card.PlayerTemplate?.CardName} 回 OWNER(P{card.OwnerId}) 手牌（而非牌库底）");
    }

    // ============================================================
    // 【6-1·2026-11-08】步骤3 归位顺序（拥有者自定）— 候选收集 / 询问 / 按序落地
    //
    // 规则依据：`文档/需求与规则/赢取地区流程.txt` 第 3 步原文
    //   "将所有原本位于该地区的角色和附属牌置于其所属玩家的牌库底（**这些牌的顺序由其拥有者决定**）"。
    // 此前实现是"按场上顺序"的简化版（下方旧注 `TODO UI`）。
    //
    // 排序单位＝**区内独立顶层条目**：角色 / 暗藏者 / 结附**地区**的附属。
    //   · 结附于**角色**的附属随宿主连带回底（顺序由宿主决定），不单独参与排序；
    //   · 带「撤回」能力的卡回 OWNER 手牌、封印卡回 OWNER 手牌 ⇒ 两者都不进候选。
    // 🔴 **归属一律用 `OwnerId`**（不是 `ControllerId`）：库底按拥有者算，与 `MoveToDeckBottom` 的最终落地一致。
    // ============================================================

    /// <summary>一个排序单位（区内独立顶层条目）。</summary>
    private sealed class AwayUnit
    {
        public CardInstance Card;
        public int Owner;
        public bool Withdraw;   // true ⇒ 回 OWNER 手牌，不参与排序
    }

    /// <summary>暂存的归位顺序：areaUid → (owner → 有序 UID)。询问流程写入，`SendAreaCardsAway` 取用并清除。</summary>
    private readonly Dictionary<string, Dictionary<int, List<string>>> _awayOrder
        = new Dictionary<string, Dictionary<int, List<string>>>();
    private int _awaySeq;

    /// <summary>区内"排序单位"（顶层卡 + 结附地区的附属），按场上顺序返回。</summary>
    private List<AwayUnit> CollectAwayUnits(string areaUid)
    {
        var units = new List<AwayUnit>();
        if (_zoneManager == null || string.IsNullOrEmpty(areaUid)) return units;

        foreach (var card in _zoneManager.GetZoneCards(CardZone.AreaZone, 0, areaUid))
        {
            if (card == null || card.IsAttached) continue;   // 附属卡不在 _area，此判断保留防御性
            units.Add(new AwayUnit { Card = card, Owner = card.OwnerId, Withdraw = HasWithdraw(card) });
        }
        // 附属于**地区**的附属（AttachedTo==null，挂地区容器，不在任何角色 SealedCards/AttachedCards 里）
        // ⇒ 是独立的顶层条目，参与排序。
        foreach (var att in _zoneManager.GetZoneCards(CardZone.AttachedZone, 0, areaUid))
        {
            if (att == null || att.AttachedTo != null) continue;
            units.Add(new AwayUnit { Card = att, Owner = att.OwnerId, Withdraw = HasWithdraw(att) });
        }
        return units;
    }

    /// <summary>
    /// 【6-1】赢取地区结算的**挂起入口**：区内卡的归位顺序要问拥有者 ⇒ 先问、拿到顺序后再跑整条结算。
    ///
    /// 返回 **true ＝ 已挂起**（请求已异步下发，`onDone` 会在结算落地后被调用）：
    /// 调用方（`TurnManager.ResolveEntry` 的 `AreaWon` 分支）必须**立即 return**，不能继续同步结算。
    /// 返回 **false ＝ 无需询问**（无网关 / 双方候选都不足 2 张），调用方照旧同步跑 `ResolveAreaWon`。
    ///
    /// 🔴 **不能把 await 放进 `EnterAreaWonMode` 的 body**：`DetachMode` 是跨卡操作的**全局开关**，
    /// 一旦跨 await，等待玩家选顺序期间（几十秒）任何别的移动（弃牌/封印/伤害致死）都会按
    /// "归牌库底"处理 —— 附属会整批错进牌库底而不是墓地。故本方法**只负责先问**，
    /// 把顺序存进 `_awayOrder`，真正执行仍由 `ResolveAreaWon → SendAreaCardsAway` **同步**完成。
    /// </summary>
    public bool TryDeferResolveAreaWonForOrdering(string areaUid, int winnerId, Action onDone,
        Script.Manager.EffectEngine effectEngine = null)
    {
        var ee = effectEngine ?? Script.Manager.EffectEngine.Instance;
        if (ee == null || !ee.HasGateway) return false;      // headless / 无网关：按原序同步结算
        if (string.IsNullOrEmpty(areaUid) || !_areas.ContainsKey(areaUid)) return false;

        // 逐 owner 分候选（撤回卡不参与排序）
        var groups = new Dictionary<int, List<AwayUnit>>();
        foreach (var u in CollectAwayUnits(areaUid))
        {
            if (u.Withdraw || u.Card == null) continue;
            if (!groups.TryGetValue(u.Owner, out var list))
            {
                list = new List<AwayUnit>();
                groups[u.Owner] = list;
            }
            list.Add(u);
        }
        // 0/1 张没什么可排 ⇒ 不问（"选择顺序"对单张没有意义，弹窗只会白等 60 秒）
        bool needAsk = false;
        foreach (var kv in groups) if (kv.Value.Count >= 2) needAsk = true;
        if (!needAsk) return false;

        // 真实堆叠条目从本局引擎开启自己的会话；按原序同步结算的分支无需挂起。
        var settlement = effectEngine?.BeginSettlementIfNeeded();
        _ = AskAwayOrderThenResolveAsync(ee, areaUid, winnerId, groups, onDone, settlement);
        return true;
    }

    /// <summary>
    /// 【6-1】双方**并行**下发归位顺序请求 → 都回包后按序落地。
    /// 双方各收自己那一包（`PlayerId` 决定投递座位），**互不可见**；一方超时/取消只影响自己那组
    /// （`NormalizeOrder` 会按原序补齐），不会卡住另一方。
    /// </summary>
    private async System.Threading.Tasks.Task AskAwayOrderThenResolveAsync(
        Script.Manager.EffectEngine ee, string areaUid, int winnerId,
        Dictionary<int, List<AwayUnit>> groups, Action onDone, SettlementSession settlement)
    {
        string ctx = $"dbo_{areaUid}_{++_awaySeq}";
        int generation = ee.SettlementGeneration;
        settlement?.AwaitInput(ctx); // 两席各有 request ID，本次结算等两份顺序共同完成。
        var order = new Dictionary<int, List<string>>();
        bool settled = false;

        // 顺序到手后才真正结算（步骤2~4 全在 ResolveAreaWon 里，同步完成）。
        void Settle()
        {
            // 过期回包不能移动旧地区的卡，也不能关闭当前结算的原子段。
            if (settled || generation != ee.SettlementGeneration) return;
            if (settlement != null && (!ReferenceEquals(settlement, ee.CurrentSettlement) || !settlement.Resume(ctx))) return;
            settled = true;
            if (order.Count > 0) _awayOrder[areaUid] = order;
            GD.Print($"[6-1] 地区 {areaUid} 归位顺序已就绪：{DescribeOrder(order)}");
            try
            {
                ResolveAreaWon(areaUid, winnerId);
            }
            finally
            {
                // 🔴 收尾（赢取触发 / TryStartAreaWin / 解原子锁 / 免费打出队列 / 推快照）必须在 finally：
                //    漏掉一次 `OnEngineChainSettled` 就是整局卡死（原子锁不放、堆叠不再推进）。
                onDone?.Invoke();
            }
        }

        try
        {
            await ee.HoldDecisionAsync(async () =>
            {
                try
                {
                    var owners = new List<int>(groups.Keys);
                    owners.Sort();
                    var waiting = new List<int>();
                    var tasks = new List<System.Threading.Tasks.Task<Script.Net.ChoiceResult>>();
                    foreach (int owner in owners)
                    {
                        if (groups[owner].Count < 2)
                        {
                            order[owner] = UidsOf(groups[owner]);   // 0/1 张：默认原序，不发请求
                            continue;
                        }
                        waiting.Add(owner);
                        tasks.Add(AskOneAsync(ee, ctx, owner, groups[owner]));
                    }
                    if (tasks.Count > 0)
                    {
                        var results = await System.Threading.Tasks.Task.WhenAll(tasks);
                        for (int i = 0; i < waiting.Count; i++)
                            order[waiting[i]] = NormalizeOrder(results[i], groups[waiting[i]]);
                    }
                }
                catch (Exception ex)
                {
                    GD.PrintErr($"[6-1] ⚠ 归位顺序询问异常：{ex.GetType().Name}: {ex.Message}（按场上原序归底）");
                    order.Clear();
                }

                // 🔴 结算放在持锁**之内**：等待期间持锁、结算本身也是原子段，两者必须连续，
                //    中间不能出现"锁已放开但地区还没赢走"的窗口（对手能出牌 ⇒ 在旧地区上继续动作）。
                Settle();
            });
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[6-1] ⚠ 归位顺序流程异常：{ex.GetType().Name}: {ex.Message}（按场上原序归底）");
            order.Clear();
            Settle();     // 兜底：任何异常都必须把地区结算掉，不能让整局卡在"地区还没赢走"
        }
    }

    /// <summary>给一个 owner 下发归位顺序请求（候选＝他拥有的区内顶层条目，附展示引用）。</summary>
    private async System.Threading.Tasks.Task<Script.Net.ChoiceResult> AskOneAsync(
        Script.Manager.EffectEngine ee, string ctx, int owner, List<AwayUnit> mine)
    {
        var req = new Script.Net.ChoiceRequest
        {
            PlayerId = owner,
            RequestKind = Script.Net.ChoiceRequest.Kind.DeckBottomOrder,
            Amount = mine.Count,
            OrderContextId = ctx,     // 双方两包共用同一 ctx（客户端据此知道是同一次地区赢取）
            ForceChoice = false,      // 可以让窗（＝这些卡按原序归底）
            Prompt = "选择这些卡回到牌库底的顺序",
        };
        foreach (var u in mine)
        {
            req.OptionUids.Add(u.Card.UID);
            req.OptionLabels.Add(u.Card.PlayerTemplate?.CardName ?? u.Card.UID);
            req.OptionCardRefs.Add(global::ZoneManager.ProjectCard(u.Card, u.Card.CurrentZone, u.Card.OwnerId));
        }

        try
        {
            return await ee.InputGateway.RequestChoice(owner, req);
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[6-1] ⚠ 玩家{owner} 归位顺序请求异常：{ex.GetType().Name}: {ex.Message}（该玩家按原序归底）");
            return null;
        }
    }

    /// <summary>把回包归一化成"本组内的有序 UID"：非法/过期 UID 忽略，未列出的按场上原序补到末尾（防丢牌）。</summary>
    private static List<string> NormalizeOrder(Script.Net.ChoiceResult r, List<AwayUnit> mine)
    {
        var left = new List<AwayUnit>(mine);
        var ordered = new List<string>();
        if (r != null && !r.Cancelled && r.SelectedUids != null)
        {
            foreach (var uid in r.SelectedUids)
            {
                if (string.IsNullOrEmpty(uid)) continue;
                int idx = left.FindIndex(u => u.Card != null && u.Card.UID == uid);
                if (idx < 0) continue;      // 服务端权威复检：不属于本组的 UID 一律忽略
                ordered.Add(uid);
                left.RemoveAt(idx);
            }
        }
        foreach (var u in left) if (u.Card != null) ordered.Add(u.Card.UID);
        return ordered;
    }

    private static List<string> UidsOf(List<AwayUnit> units)
    {
        var list = new List<string>();
        foreach (var u in units) if (u.Card != null) list.Add(u.Card.UID);
        return list;
    }

    private static string DescribeOrder(Dictionary<int, List<string>> order)
    {
        if (order == null || order.Count == 0) return "（无，按场上原序）";
        var sb = new System.Text.StringBuilder();
        foreach (var kv in order)
        {
            if (sb.Length > 0) sb.Append("；");
            sb.Append($"P{kv.Key} {kv.Value.Count} 张: {string.Join("→", kv.Value)}");
        }
        return sb.ToString();
    }

    /// <summary>把待归底的条目按 owner 分组、组内按玩家给的顺序重排（未列出的按场上原序补到末尾）。</summary>
    private static List<List<AwayUnit>> OrderByOwner(List<AwayUnit> units, Dictionary<int, List<string>> order)
    {
        var owners = new List<int>();
        foreach (var u in units) if (!owners.Contains(u.Owner)) owners.Add(u.Owner);
        owners.Sort();   // 跨玩家的先后无意义（不同牌库），固定顺序只为可复现

        var result = new List<List<AwayUnit>>();
        foreach (int owner in owners)
        {
            var mine = units.FindAll(u => u.Owner == owner);
            var reordered = new List<AwayUnit>();
            if (order != null && order.TryGetValue(owner, out var uids) && uids != null)
            {
                foreach (var uid in uids)
                {
                    int idx = mine.FindIndex(u => u.Card != null && u.Card.UID == uid);
                    if (idx < 0) continue;
                    reordered.Add(mine[idx]);
                    mine.RemoveAt(idx);
                }
            }
            reordered.AddRange(mine);
            result.Add(reordered);
        }
        return result;
    }

    /// <summary>取出并清除某地区的暂存顺序（同一次赢取只消费一次）。</summary>
    private Dictionary<int, List<string>> TakeAwayOrder(string areaUid)
    {
        if (string.IsNullOrEmpty(areaUid)) return null;
        if (!_awayOrder.TryGetValue(areaUid, out var order)) return null;
        _awayOrder.Remove(areaUid);
        return order;
    }

    /// <summary>【2026-10·步骤3 收口】赢取地区后"区内卡归位"（撤回/送牌库底/解封印）。
    /// 【6-1·2026-11-08】送去牌库底的**顺序改为由拥有者决定**（规则书第 3 步原文），
    /// 顺序由 `TryDeferResolveAreaWonForOrdering` 预先问好并暂存在 `_awayOrder`；未暂存时按场上原序。</summary>
    private void SendAreaCardsAway(string areaUid, int winnerId)
    {
        var order = TakeAwayOrder(areaUid);      // 取出即清除
        var units = CollectAwayUnits(areaUid);
        var cardsInArea = _zoneManager != null
            ? _zoneManager.GetZoneCards(CardZone.AreaZone, 0, areaUid)
            : new List<CardInstance>();

        _zoneManager?.EnterAreaWonMode(() =>
        {
            // 【P3·撤回】规则文本："一个地区被赢取时，拥有撤回能力的卡回到 OWNER 手牌，而不是回到 OWNER 卡组"。
            // 处理顺序：先摘出"带撤回的附属卡"（否则它会被宿主的连带回库一起带走），再判定顶层卡本身是否带撤回。
            foreach (var card in cardsInArea)
            {
                if (card?.AttachedCards == null) continue;
                foreach (var att in new List<CardInstance>(card.AttachedCards))
                {
                    if (HasWithdraw(att)) ReturnWithdrawToHand(att);
                }
            }
            // 1) 撤回 → 回 OWNER 手牌（**不参与排序**）；其余按 owner 分组、组内按玩家给的顺序**依次**归库底。
            // 【2026-10-21 用户口径】"赢取本地区时改去处"（JC079 计分区 / JC120 资产区）是 `OnAreaWon` **触发**，
            // 已在步骤1（`TryStartAreaWin` 入栈后立刻广播）结算完 ⇒ 走到这里时它们已不在本地区，扫不到；
            // 因此这里**只剩"撤回 / 送库底"两条规则**（兜底"去处替代 K3"已删除）。
            // 🔴 逐张 `MoveToDeckBottom` 是 `Add` 到牌库列表**末尾** ⇒ 先处理的更靠近牌库顶
            // ⇒ "界面左→右"与"库底组内从顶到底"**同序**，不需要反转。
            var bottom = new List<AwayUnit>();
            foreach (var u in units)
            {
                if (u.Card == null) continue;
                if (u.Withdraw) { ReturnWithdrawToHand(u.Card); continue; }
                bottom.Add(u);
            }
            foreach (var group in OrderByOwner(bottom, order))
                foreach (var u in group) _zoneManager.MoveToDeckBottom(u.Card, u.Owner, false);

            // 2) 封印卡：封印于角色（角色的 SealedCards）与封印于地区（SealedZone 桶中 ZoneDetailId==地区）均回 OWNER 手牌（需求④）
            foreach (var role in cardsInArea)
            {
                if (role?.SealedCards == null) continue;
                foreach (var seal in role.SealedCards)
                    if (seal.CurrentZone == CardZone.SealedZone) _zoneManager.MoveToHand(seal, seal.OwnerId);
            }
            foreach (var seal in _zoneManager.GetZoneCards(CardZone.SealedZone, 0, areaUid))
                _zoneManager.MoveToHand(seal, seal.OwnerId);
        });
    }
    /// <summary>结算赢取地区5步：步骤2 计分 → 步骤3 区内卡归位 → 步骤4 换新地区 → **步骤5 赢取触发**。
    /// （步骤1 响应窗口/优先权已由堆叠机制在结算前处理，见 `TryStartAreaWin` + `StackEntry{Kind=AreaWon}`。）
    /// 规则依据：`文档/需求与规则/赢取地区流程.txt`。</summary>
    public void ResolveAreaWon(string areaUid, int winnerId)
    {
        if (string.IsNullOrEmpty(areaUid) || !_areas.TryGetValue(areaUid, out var info))
        {
            // 【6-1·可观测性】以前这里静默 return ⇒ 日志上只剩"顺序已就绪"而没有"结算"，看起来像卡住。
            // 两种真实来源：① 同一次赢取被结算了两遍（第二次时地区已换新、旧 uid 已注销）；
            // ② 序列表里的地区在等待期间被别的结算挪走。留痕 + 清掉暂存顺序，避免同 uid 残留误用。
            GD.PrintErr($"[AreaManager] ⛔ 结算赢取地区被跳过：{areaUid} 未注册（可能已换地区/重复结算）");
            if (!string.IsNullOrEmpty(areaUid)) _awayOrder.Remove(areaUid);
            return;
        }
        bool isTaskArea = (info.Category & CardCategory.Quest) != 0;

        GD.Print($"[AreaManager] 结算赢取地区: {areaUid} (赢取者 P{winnerId}, 任务地区={isTaskArea})");

        // 步骤2：地区卡实例置入赢取者计分区（ScoreZone）。
        // 彻底方案B：通过 ZoneManager.MoveToScore 把真实实例移入分数区，
        // 触发 OnCardMoved → 胜利判定自动检测 ScoreZone 总分；分数由 GetScoreTotal 实时计算。
        OnAreaWon?.Invoke(areaUid, isTaskArea);   // 通知 UI 把 AreaCardUI 移入计分区容器（显示层）
        if (info.Instance != null && _zoneManager != null)
        {
            // 【毁灭·2026-11-08 用户口径】"地区被赢取的时候会把毁灭标志**一起加入玩家计分区**"。
            // 毁灭标志本就存在这张地区卡实例的 `Counters` 上，但 `MoveToScore` 会先
            // `CardInstance.ResetToBaseState()`（清空计数器）再入区 ⇒ 必须在搬完后**补写**回去，
            // 否则标志会在赢取瞬间凭空消失、扣分也就不发生。
            // 只有毁灭标志需要跟着走：时间标志等属于"该地区上的标志"，随地区被赢取一并清掉（规则如此）。
            int carriedDestroyMarks = GetDestroyMarkCount(areaUid);
            info.Instance.ControllerId = winnerId;
            _zoneManager.MoveToScore(info.Instance, winnerId, carriedDestroyMarks);
            GD.Print($"[AreaManager] 地区卡实例 {info.Instance.UID} 已进入玩家P{winnerId} 分数区");
        }

        // 清除本地区势力标记（赢取后标记归零，避免残留并随新地区/移除一并清理）
        if (_marks.ContainsKey(areaUid))
        {
            _marks[areaUid] = (0, 0);
            GD.Print($"[AreaManager.Mark] 地区 {areaUid} 被赢取，势力标记已清零");
            OnMarksChanged?.Invoke(areaUid, 0, 0);   // 通知 UI 刷新标记显示
        }

        // 步骤3：本地区内所有卡返回各自拥有者牌库底，**顺序由拥有者决定**（6-1 已落地，2026-11-08）。
        // Q1 递归规则由 ZoneManager 自动处理：仅遍历【顶层卡】（角色 + 结附地区的附属），
        // 跳过"结附于角色的附属"——它们会在宿主 MoveToDeckBottom 时由 ZoneManager 自动连带回库，
        // 避免重复移动。层级顺序：角色 → 其附属 → 其附属的附属 → 结附地区的附属，均按序送入。
        // 【6-1】顺序由 `TryDeferResolveAreaWonForOrdering` 预先问好并暂存在 `_awayOrder`（按 owner 分组），
        // `SendAreaCardsAway` 取用；无暂存（无网关 / 单张 / 超时）时按场上原序 —— 与旧行为等价。
        // 【2026-10-21 用户口径】**卡归位同步跑在本方法里**（地区赢取流程本身不改）：
        // 赢取地区是一个 `StackEntry{Kind=AreaWon}`——由 `TryStartAreaWin` 在触发结算完之后入栈，
        // 走正常堆叠流程（优先权时机里可插入别的效果 → 按堆叠顺序结算）→ 本 entry 结算时才跑步骤2~4
        // （计分 → 卡归位 → 换新地区）。"赢取本地区时改去处"类效果（JC079/JC120）是**触发**，
        // 早已在本条目入栈后（第1步广播时）结算完并把卡落地，故此处不再有"去处替代(K3)"通道。
        SendAreaCardsAway(areaUid, winnerId);
        // 分数累计'：计分区总分由 PlayerManager.GetScoreTotal 实时计算（分数区内所有卡 Score 之和），
        // 因此只需确保地区卡已进入 ScoreZone 即可，无需单独累计字段。
        int scoreGained = info.Score;

        // 步骤4：从世界牌库翻开新地区补充（基础地区不销毁槽位；任务地区走移除逻辑）
        if (isTaskArea)
        {
            UnregisterArea(areaUid);
            OnAreaRemoved?.Invoke(info.SlotIndex);
            ShiftSlotIndicesFrom(info.SlotIndex);
        }
        else
        {
            CardInstance newInstance = _worldDeckManager?.DrawTop();
            if (newInstance != null)
            {
                // 方案B修正：被赢走的旧地区实例已 MoveToScore 进分数区（旧 UID），
                // 新区必须用新实例 UID 作为槽位身份 ID，否则 AreaManager._areas 的 key 与
                // Arena.slot.AreaUID 错位 → 势力标记/对抗流程落到失效 UID（标记加了却赢不走、对抗不触发）。
                UnregisterArea(areaUid);                                    // 清理旧 UID 注册
                RegisterArea(newInstance.UID, info.SlotIndex, newInstance); // 用新实例 UID 重新注册
                OnAreaReplaced?.Invoke(areaUid, newInstance);               // 旧 UID 供 Arena 定位原槽位
            }
            else
            {
                // 牌库空：移除槽位
                UnregisterArea(areaUid);
                OnAreaRemoved?.Invoke(info.SlotIndex);
                ShiftSlotIndicesFrom(info.SlotIndex);
            }
        }
        OnWorldDeckChanged?.Invoke();

        // 注：`OnAreaWon`（赢取地区触发）**不在这里**——它已在**步骤1**（`TryStartAreaWin` 入栈后立刻广播）
        // 收集并入堆叠在本条目之上 ⇒ 触发先结算完，本方法（步骤2~4）随后才跑（用户口径 2026-10-21）。

        // 通知 UI 刷新分数
        OnAreaWonResolved?.Invoke(areaUid, winnerId, scoreGained);
        if (isTaskArea && info.Instance?.CurrentZone == CardZone.ScoreZone
            && _zoneManager?.GetZoneCards(CardZone.ScoreZone, winnerId).Contains(info.Instance) == true)
        {
            int total = GetTaskAreaWinCount(winnerId) + 1;
            _taskAreaWins[winnerId] = total;
            _triggerEmitPoints?.OnTaskAreaWon(info.Instance, winnerId, total);
            OnTaskAreaWonResolved?.Invoke(info.Instance, winnerId);
        }
        GD.Print($"✅ [AreaManager] 地区 {areaUid} 赢取结算完成，P{winnerId} 获得 {scoreGained} 分");
    }

    // ============================================================
    // 【PM·更换地区】
    // ============================================================
    /// <summary>
    /// 【PM·更换地区】把第 <paramref name="slotIndex"/> 个槽位上的地区换成地区卡组里编号 <paramref name="areaNumber"/> 的那张。
    ///
    /// 与「赢取地区后换新地区」（<see cref="ResolveAreaWon"/> 步骤4）**同一套路**，唯一差别是旧地区的去向：
    ///  · 赢取 ⇒ 旧地区进赢取者计分区（`MoveToScore`）；
    ///  · 更换 ⇒ 旧地区**放回地区卡组底**（<see cref="WorldDeckManager.PutOnBottom"/>），不进任何人的计分区。
    /// 其余完全一致：区内卡先按步骤3归位（撤回→回手 / 其余→各自牌库底 / 封印→回手）、势力标记清零、
    /// 旧 UID 注销 → 新实例按**原槽位号**注册 → 抛 <see cref="OnAreaReplaced"/> 让 UI 换卡。
    ///
    /// **先取后动**：地区卡组里没有对应编号 ⇒ 返回 false 且**不改动任何状态**
    /// （用户口径 2026-10-31："地区卡组内没有对应卡的时候无效"）。
    /// </summary>
    public bool TryReplaceAreaCard(int slotIndex, string areaNumber, WorldDeckManager worldDeck, out string error)
    {
        error = null;
        if (worldDeck == null) { error = "地区卡组（WorldDeckManager）未注入"; return false; }
        if (slotIndex < 1) { error = $"地区号必须是 1 起的整数（收到 {slotIndex}）"; return false; }

        string oldUid = null;
        foreach (var kv in _areas)
            if (kv.Value != null && kv.Value.SlotIndex == slotIndex) { oldUid = kv.Key; break; }
        if (oldUid == null)
        {
            error = $"当前没有地区{slotIndex}（场上有 {_areas.Count} 个地区）";
            return false;
        }

        // ① 先取新地区：取不到 ⇒ 整条命令无效，场上一个字都不动
        CardInstance newInstance = worldDeck.TakeByNumber(areaNumber);
        if (newInstance == null || newInstance.AreaTemplate == null)
        {
            error = $"地区卡组里没有编号「{areaNumber}」的地区卡 ⇒ 本次更换无效（场上地区未改动）";
            return false;
        }

        var info = _areas[oldUid];
        CardInstance oldInstance = info.Instance;
        GD.Print($"[AreaManager] 更换地区：槽位{slotIndex} {oldInstance?.AreaTemplate?.CardName}（{oldUid}）" +
                 $" → {newInstance.AreaTemplate.CardName}（{newInstance.UID}，编号 {WorldDeckManager.AreaNumberOf(newInstance.AreaTemplate.UID)}）");

        // ② 区内卡归位（复用赢取地区步骤3：撤回→手牌 / 其余→各自牌库底 / 封印→拥有者手牌）
        SendAreaCardsAway(oldUid, 0);

        // ③ 旧地区放回地区卡组底；势力标记清零（旧 UID 不会再回到场上，留着只会污染快照）
        worldDeck.PutOnBottom(oldInstance);
        _marks.Remove(oldUid);
        OnMarksChanged?.Invoke(oldUid, 0, 0);

        // ④ 换注册（槽位号不变）+ 通知 UI 换卡 + 地区卡组变化
        UnregisterArea(oldUid);
        RegisterArea(newInstance.UID, slotIndex, newInstance);
        OnAreaReplaced?.Invoke(oldUid, newInstance);
        OnWorldDeckChanged?.Invoke();

        GD.Print($"✅ [AreaManager] 地区更换完成：槽位{slotIndex} 现为 {newInstance.AreaTemplate.CardName}" +
                 $"（地区卡组剩余 {WorldDeckCount} 张）");
        return true;
    }

    // ============================================================
    // 势力标记管理（6.4-c）
    // 添加本方标记时，优先移除等量对方标记（净差逻辑），剩余才累加本方。
    // （原注"当前阶段【不实现地区赢取】"已过期：`ResolveAreaWon` 已完整实现赢取结算——计分/触发/归位/清标记。）
    // ============================================================
    public void AddPowerMark(string areaUid, int playerId, int amount, string sourceTag = null)
    {
        if (amount <= 0) return;
        if (!_marks.TryGetValue(areaUid, out var m)) m = (0, 0);

        int self = playerId == 1 ? m.p1 : m.p2;
        int opp = playerId == 1 ? m.p2 : m.p1;

        // 优先用本方新增量抵扣对方已有标记
        int deducted = Math.Min(amount, opp);
        opp -= deducted;
        int remain = amount - deducted;
        self += remain;

        if (playerId == 1) m = (self, opp);
        else m = (opp, self);
        _marks[areaUid] = m;

        int slotIndex = _areas.TryGetValue(areaUid, out var areaInfo) ? areaInfo.SlotIndex : -1;
        GD.Print($"[AreaManager.Mark] 向 AreaSlot_{slotIndex}({areaUid}) 添加势力标记：玩家{playerId} +{amount} → " +
                 $"当前标记 P1={m.p1}, P2={m.p2}");

        // 通过事件通知 UI 层刷新对应地区标记（不直接操作 UI 节点）
        OnMarksChanged?.Invoke(areaUid, m.p1, m.p2);

        // 【P1·触发时机接线】标志放置触发（OnMarkerPlaced）：势力标志放置后广播。
        // 该时机高频（对抗结算/威名/效果放置都会走），消费方需防止自指递归。
        // 【BH 批4·BH-R01】透传放置来源标签（如 威名 / 声望 / 智谋；普通/额外放置为空串）。
        _triggerEmitPoints?.OnMarkerPlaced("势力标志", amount, playerId, areaUid, placementSourceTag: sourceTag);

        // 注：赢取地区检查（TryStartAreaWin）不再在 AddPowerMark 内触发。
        // 原因：AddPowerMark 多从 EffectEngine 执行动作（如 JC035 的 PlaceToken）的嵌套调用中进入，
        // 若此时直接入栈"赢取地区"会嵌套进当前 ResolveStackTop 栈帧，打乱阶段优先权节拍。
        // 统一改由 TurnManager.ResolveStackTop 收尾点（堆叠清空后）调用，与势力对抗路径同一时机。
        // 纯调试命令 ExecuteAddMark 如需立即结算，请在其末尾自行调用 TryStartAreaWin(_stackManager)。
    }

    /// <summary>查询某地区当前双方势力标记（便于调试/结算）</summary>
    public (int p1, int p2) GetMarks(string areaUid)
        => _marks.TryGetValue(areaUid, out var m) ? m : (0, 0);

    public static string AttachedPowerMarkName(int playerId)
        => playerId == 1 ? "红方势力标志" : "蓝方势力标志";

    public (int p1, int p2) GetPowerForAreaWin(string areaUid)
    {
        var total = GetMarks(areaUid);
        if (_zoneManager == null) return total;
        foreach (var attachment in _zoneManager.GetZoneCards(CardZone.AttachedZone, 0, areaUid))
        {
            if (attachment == null || attachment.AttachedTo != null || attachment.IsDying || attachment.IsCovert
                || attachment.TextBlanked) continue;
            if (!Script.Manager.EffectEngine.EffectsOf(attachment).Any(effect => effect?.AttachedPowerCountsForAreaWin == true)) continue;
            if (attachment.Counters.TryGetValue(AttachedPowerMarkName(1), out int p1)) total.p1 += p1;
            if (attachment.Counters.TryGetValue(AttachedPowerMarkName(2), out int p2)) total.p2 += p2;
        }
        return total;
    }

    /// <summary>查询某地区某玩家当前的势力标志数（0 = 无）。</summary>
    public int GetPowerMark(string areaUid, int playerId)
    {
        if (string.IsNullOrEmpty(areaUid) || playerId <= 0) return 0;
        if (!_marks.TryGetValue(areaUid, out var m)) return 0;
        return playerId == 1 ? m.p1 : m.p2;
    }

    // ==================== 【毁灭·2026-11-08 用户口径】地区上的毁灭标志 ====================
    // 用户原话（三条，全部照此实现）：
    //  ① "毁灭指在地区上**放置一个毁灭标志**"；
    //  ② "地区被赢取的时候会把毁灭标志**一起加入玩家计分区**，每个毁灭标志 **-1 分**"；
    //  ③ "每个地区最多只会有一个毁灭标志，地区**再次被毁灭标志不会增加**"。
    //
    // 存储选择：直接放在**地区卡实例**的 `Counters["毁灭标志"]` 上（不是 `_marks` 那种旁表）。
    // 理由：② 要求标志"跟着地区卡一起进计分区"，指标志与地区卡是**同一件东西的两个部分**；
    // 放实例上，赢取时 `MoveToScore` 搬的就是同一张卡，天然一起走（只有 `ResetToBaseState` 会清计数，
    // 故 `ResolveAreaWon` 里在搬完**补写**一次，见那里的注释）。
    // 计分侧唯一消费点：`PlayerManager.GetScoreTotal` 减掉计分区里的毁灭标志数。

    /// <summary>地区上的毁灭标志名（全工程唯一字面量）。</summary>
    public const string DestroyMarkName = "毁灭标志";

    /// <summary>【JZ-RF03·2026-11-23】地区上的"时间标志"标志名（与卡上/地区卡实例 `Counters` 的键一致）。
    /// 只作为 UI 投影的读取键；规则判定仍走 `EffectCondition`/动作参数里的字面量。</summary>
    public const string TimeMarkName = "时间标志";

    /// <summary>
    /// 毁灭一个地区：放一个毁灭标志。**每个地区最多 1 个**——已有标志时什么都不做。
    /// 返回是否真的新放了标志（裁判"毁灭了没有"用这个，不要用"地区存在"代替）。
    /// </summary>
    public bool AddDestroyMark(string areaUid)
    {
        if (string.IsNullOrEmpty(areaUid)) return false;
        if (!_areas.TryGetValue(areaUid, out var info) || info?.Instance == null)
        {
            GD.Print($"[AreaManager.Destroy] ⚠ 毁灭失败：地区 {areaUid} 未注册（已换地区/已移除）");
            return false;
        }
        int now = GetDestroyMarkCount(areaUid);
        if (now > 0)
        {
            GD.Print($"[AreaManager.Destroy] 地区 {areaUid} 已有毁灭标志（每地区最多 1 个）→ 本次不增加");
            return false;
        }
        info.Instance.AddCounter(DestroyMarkName, 1);
        int slot = info.SlotIndex;
        GD.Print($"[AreaManager.Destroy] 地区 {areaUid}(槽位{slot}) 被毁灭：放置毁灭标志（当前 {1}）");
        // 地区上的标志变化统一走 OnMarksChanged（UI 只需"这一格重画一次"，不区分标志种类）
        var m = GetMarks(areaUid);
        OnMarksChanged?.Invoke(areaUid, m.p1, m.p2);
        return true;
    }

    /// <summary>某地区上的毁灭标志数（0/1）。</summary>
    public int GetDestroyMarkCount(string areaUid)
    {
        if (string.IsNullOrEmpty(areaUid) || !_areas.TryGetValue(areaUid, out var info)) return 0;
        var inst = info?.Instance;
        if (inst?.Counters == null) return 0;
        return inst.Counters.TryGetValue(DestroyMarkName, out var n) ? n : 0;
    }

    /// <summary>
    /// 【JZ-RF03·2026-11-23】地区卡实例上某类标志的当前数量（**只读**）。
    /// 与 `GetDestroyMarkCount` 同一取数口径（都读地区卡实例的 `Counters`），供 UI 投影"时间标志"等角标；
    /// 不另设规则判定——"这个标志算不算时间标志"仍由卡文/动作声明决定，本方法只数实例上的已有值。
    /// </summary>
    public int GetAreaCounter(string areaUid, string marker)
    {
        if (string.IsNullOrEmpty(areaUid) || string.IsNullOrEmpty(marker)) return 0;
        if (!_areas.TryGetValue(areaUid, out var info)) return 0;
        var inst = info?.Instance;
        if (inst?.Counters == null) return 0;
        return inst.Counters.TryGetValue(marker, out var n) ? n : 0;
    }

    /// <summary>该地区是否"已毁灭"（＝其上有至少一个毁灭标志）。</summary>
    public bool IsAreaDestroyed(string areaUid) => GetDestroyMarkCount(areaUid) > 0;

    /// <summary>场上当前**已毁灭**的地区 UID（按槽位序）。</summary>
    public List<string> GetDestroyedAreaUids()
    {
        var list = new List<string>();
        foreach (var uid in GetOrderedAreaUids())
            if (IsAreaDestroyed(uid)) list.Add(uid);
        return list;
    }

    /// <summary>场上已毁灭的地区数量（"每有一个已毁灭的地区…"类效果的唯一取数口）。</summary>
    public int CountDestroyedAreas() => GetDestroyedAreaUids().Count;

    /// <summary>
    /// 【JZ006 时空浪潮】移除该地区上的**所有非势力标志**（毁灭标志 / 时间标志等），势力标志保留。
    /// 返回实际移除的标志总数。
    /// </summary>
    public int ClearAreaCountersExceptPower(string areaUid)
    {
        if (string.IsNullOrEmpty(areaUid) || !_areas.TryGetValue(areaUid, out var info)) return 0;
        var inst = info?.Instance;
        if (inst?.Counters == null || inst.Counters.Count == 0) return 0;

        var kinds = new List<string>();
        foreach (var kv in inst.Counters) if (kv.Value > 0) kinds.Add(kv.Key);
        int removed = 0;
        foreach (var kind in kinds)
        {
            removed += inst.Counters[kind];
            inst.RemoveCounter(kind, inst.Counters[kind]);
        }
        if (removed > 0)
        {
            var m = GetMarks(areaUid);
            OnMarksChanged?.Invoke(areaUid, m.p1, m.p2);
            GD.Print($"[AreaManager.Destroy] 地区 {areaUid} 清除非势力标志：共 {removed} 个（{string.Join("、", kinds)}）");
        }
        return removed;
    }

    /// <summary>
    /// 【P4·遏制】从某地区**移除**某玩家的势力标志（标记系统的减法侧；K6）。
    /// 语义与 `AddPowerMark` 明确区分：`AddPowerMark` 带"新增量先抵扣对方标记"的净差逻辑，
    /// 而**遏制是纯移除**——只减少被遏制者自己的标志，不影响对方。
    /// 返回**实际移除数**（不足时按现有数量钳制，不会变成负数）。
    /// 移除后同样经 `OnMarksChanged` 通知 UI（与放置对称）。
    /// </summary>
    public int RemovePowerMark(string areaUid, int playerId, int amount)
    {
        if (amount <= 0 || string.IsNullOrEmpty(areaUid) || playerId <= 0) return 0;
        if (!_marks.TryGetValue(areaUid, out var m)) return 0;

        int have = playerId == 1 ? m.p1 : m.p2;
        int removed = Math.Min(amount, have);
        if (removed <= 0) return 0;

        if (playerId == 1) m = (m.p1 - removed, m.p2);
        else m = (m.p1, m.p2 - removed);
        _marks[areaUid] = m;

        // 【P3·事件记忆位】"本回合中，玩家 P 的势力标志曾被移除"（JC053 鸣钟教派徽记的激活前提）：
        // 只在**真的移除了 >0 个**时置位（请求但无可移除 → 不置位，与卡文"曾被移除"一致）。
        MarkPowerMarkRemovedThisTurn(playerId);

        int slotIndex = _areas.TryGetValue(areaUid, out var areaInfo) ? areaInfo.SlotIndex : -1;
        GD.Print($"[AreaManager.Mark] 从 AreaSlot_{slotIndex}({areaUid}) 移除势力标记：玩家{playerId} -{removed}（请求 {amount}）→ " +
                 $"当前标记 P1={m.p1}, P2={m.p2}");
        OnMarksChanged?.Invoke(areaUid, m.p1, m.p2);
        return removed;
    }

    // ==================== 【P3】本回合"势力标志曾被移除"记忆位 ====================
    /// <summary>
    /// 本回合内"其势力标志曾被移除"的玩家集合（每次真实移除 &gt;0 个即置位；**每个回合开始时清空**，
    /// 由 `TurnManager` 的重置步骤调用 <see cref="ResetPowerMarkRemovedThisTurn"/>）。
    /// 用途：JC053 鸣钟教派徽记「本回合中，若有**敌方**势力标志曾被移除，你可以抓一张牌」——
    /// 记录的是"回合内的既成事实"，与"由谁造成"无关（卡文只要求"曾被移除"）。
    /// </summary>
    private readonly System.Collections.Generic.HashSet<int> _powerMarkRemovedThisTurn
        = new System.Collections.Generic.HashSet<int>();

    /// <summary>登记"玩家 playerId 的势力标志本回合曾被移除"。</summary>
    public void MarkPowerMarkRemovedThisTurn(int playerId)
    {
        if (playerId <= 0) return;
        _powerMarkRemovedThisTurn.Add(playerId);
    }

    /// <summary>玩家 playerId 的势力标志本回合是否曾被移除。</summary>
    public bool HasPowerMarkRemovedThisTurn(int playerId) => _powerMarkRemovedThisTurn.Contains(playerId);

    /// <summary>清空记忆位（回合开始的重置步骤调用）。</summary>
    public void ResetPowerMarkRemovedThisTurn()
    {
        if (_powerMarkRemovedThisTurn.Count == 0) return;
        _powerMarkRemovedThisTurn.Clear();
        GD.Print("[AreaManager.Mark] 重置：本回合『势力标志曾被移除』记忆位已清空");
    }

    /// <summary>清空所有地区标记（重置/测试用），通过事件通知 UI 层刷新</summary>
    public void ClearAllMarks()
    {
        foreach (var kv in _marks)
            OnMarksChanged?.Invoke(kv.Key, 0, 0);
        _marks.Clear();
    }

    // ==================== C/S 化·第三批：地区投影 ====================
    /// <summary>注入 CardManager 引用（跨进程投影：ApplySnapshot 用 RebuildFromRef 重建地区卡实例）。</summary>
    public void SetCardManager(CardManager cardManager) => _cardManager = cardManager;

    /// <summary>导出已注册地区卡快照（含槽位），供快照下行（客户端从模板重建地区卡并注册）。</summary>
    public System.Collections.Generic.List<Script.Net.ZoneCardRef> ToSnapshot()
    {
        var list = new System.Collections.Generic.List<Script.Net.ZoneCardRef>();
        foreach (var kv in _areas)
        {
            var info = kv.Value;
            if (info?.Instance == null) continue;
            list.Add(new Script.Net.ZoneCardRef
            {
                Uid = kv.Key,
                // 【2026-11-06·A3】地区卡也带稳定身份：与 WorldDeckCards 配对，供"补位 / 赢取 / 回地区牌堆"
                // 走与玩家卡同一套迁移规划（此前靠 `_prevAreaCardUids` 的 uid 集合差，重连/换视角会误判）。
                StableId = info.Instance.StableId,
                TemplateUid = info.Instance.Template?.UID ?? "",
                OwnerId = info.Instance.OwnerId,
                Zone = Script.Enums.CardZone.AreaZone,
                ZoneDetailId = info.SlotIndex.ToString(), // 槽位编号（1-based）
                // 【毁灭·2026-11-08】地区卡上的标志（毁灭标志 / 时间标志）随快照下行：
                // 毁灭标志是**公开信息**（双方都能看到哪个地区已被毁灭），不下行则客户端画不出来，
                // 而"已毁灭地区"又是大量卡文的判定条件，两端不同解会直接导致规则分叉。
                Counters = new System.Collections.Generic.Dictionary<string, int>(),
                // 【TK002·2026-11-28】地区**运行期授予的子类别**必须随快照下行：
                // 「黄昏界域」结附后地区实例获得「黄昏/异界」，客户端不跑 EffectEngine，
                // 不下行则客户端这块地区永远不是黄昏地区（卡面不显示、落点高亮不出现），
                // 与"黄昏＝地区子类别"的口径分叉。印刷类别由客户端按模板自行还原，这里只送实例层。
                SubCategories = new System.Collections.Generic.List<string>(),
            });
            if (info.Instance.PlayerTemplate?.IsTaskArea == true)
            {
                var taskRef = list[list.Count - 1];
                taskRef.BaseTemplateUid = info.Instance.BaseTemplate?.UID ?? "";
                taskRef.ControllerId = info.Instance.ControllerId;
                taskRef.VersionId = info.Instance.VersionId;
            }
            if (info.Instance.Counters != null)
                foreach (var cnt in info.Instance.Counters)
                    if (!string.IsNullOrEmpty(cnt.Key) && cnt.Value > 0) list[list.Count - 1].Counters[cnt.Key] = cnt.Value;
            var grantedSubs = info.Instance.EffectiveSubCategories;
            if (grantedSubs != null)
                foreach (var s in grantedSubs)
                    if (!string.IsNullOrEmpty(s) && !list[list.Count - 1].SubCategories.Contains(s))
                        list[list.Count - 1].SubCategories.Add(s);
        }
        return list;
    }

    /// <summary>导出各地区势力标记，供快照下行。</summary>
    public System.Collections.Generic.List<Script.Net.AreaMarkSnap> ToSnapshotMarks()
    {
        var list = new System.Collections.Generic.List<Script.Net.AreaMarkSnap>();
        foreach (var kv in _marks)
        {
            var claim = GetPowerForAreaWin(kv.Key);
            list.Add(new Script.Net.AreaMarkSnap { AreaUid = kv.Key, P1 = kv.Value.p1, P2 = kv.Value.p2,
                P1ForClaim = claim.p1, P2ForClaim = claim.p2 });
        }
        return list;
    }

    /// <summary>
    /// 从快照重建客户端投影的地区注册表与势力标记（仅联网投影/重连调用，对单机零影响）。
    /// 地区注册表：从快照 AreaCards（含模板+槽位）用 CardManager.RebuildFromRef 重建地区卡实例再 RegisterArea，
    ///   跨进程独立 CardManager（NetClientCardManager）走 ResolveInstance 从模板按权威 UID 重建；
    ///   不再依赖 ZoneManager 的 AreaZone（地区卡本就不进 Zone 桶）。
    /// 势力标记：从 AreaMarkSnap 快照直接恢复。
    /// </summary>
    public void ApplySnapshot(System.Collections.Generic.List<Script.Net.ZoneCardRef> areaCards,
        System.Collections.Generic.List<Script.Net.AreaMarkSnap> marks,
        Dictionary<int, int> taskAreaWins = null)
    {
        // 1) 重建地区注册表（从快照 AreaCards 重建实例 + 槽位）
        _areas.Clear();
        _taskAreaWins.Clear();
        if (taskAreaWins != null)
            foreach (var (playerId, count) in taskAreaWins)
                if ((playerId is 1 or 2) && count > 0) _taskAreaWins[playerId] = count;
        if (areaCards != null)
        {
            foreach (var r in areaCards)
            {
                var inst = _cardManager?.RebuildFromRef(r); // 命中共享实例或从模板重建
                if (inst == null || inst.AreaTemplate == null) continue;
                int slot = 0;
                if (r.ZoneDetailId != null) foreach (char c in r.ZoneDetailId) if (c >= '0' && c <= '9') slot = slot * 10 + (c - '0');
                RegisterArea(r.Uid, slot, inst);
                if (inst.PlayerTemplate?.IsTaskArea == true) inst.ZoneDetailId = r.Uid;
            }
        }
        // 2) 恢复势力标记
        _marks.Clear();
        if (marks != null)
        {
            foreach (var m in marks)
                if (!string.IsNullOrEmpty(m.AreaUid)) _marks[m.AreaUid] = (m.P1, m.P2);
        }
    }
}
