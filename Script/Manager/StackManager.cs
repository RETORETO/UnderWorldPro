using Godot;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Net;
using System.Collections.Generic;
using System.Linq;

public partial class StackManager : Node
{
    // 堆叠数据：列表末尾 = 堆叠顶（LIFO）
    private List<StackEntry> _stack = new List<StackEntry>();

    /// <summary>堆叠内容变化（增/删/清空）时触发，UI 订阅以刷新</summary>
    public event System.Action OnStackChanged;
    internal event System.Action<StackEntry> OnEntryPushed;
    // 摘除尚未结算的条目与换局清栈是两个不同的终态。
    internal event System.Action<StackEntry> OnEntryRemoved;
    internal event System.Action OnEntriesCleared;

    // ─────────────────────────────────────────────────────────────
    // 【D16 统一收口】目标版本号登记
    // 目的：任何取目标效果经 Push 入栈时，自动把目标卡当前 VersionId 记入 entry.TargetVersionId，
    // 供结算时 D16 版本号比对（实际变版即判丢失；原地夺控不变版，只复检敌我关系）。
    // 此前只有 TurnManager.CaptureTargetSnapshot（触发/出牌入栈）会登记，激活能力入栈
    // （EffectEngine.Instance.PushActivationToStack）绕过它导致漏记；统一收口到 Push 后所有入栈路径都不可能漏。
    // 依赖：CardManager 引用（运行时由 GameInitializer 注入；无注入的单测跳过登记，不影响行为）。
    // ─────────────────────────────────────────────────────────────
    private CardManager _cardManager;
    /// <summary>注入卡牌管理器，供 Push 时自动登记目标版本号（D16 统一收口）。</summary>
    public void SetCardManager(CardManager cm) => _cardManager = cm;

    /// <summary>当前堆叠是否为空</summary>
    public bool IsEmpty => _stack.Count == 0;

    /// <summary>
    /// 卸载未结算条目时的归位回调（逐条调用，先于清空）。
    ///
    /// 【为什么需要】2026-10 起角色/附属/事务卡的**卡本体在响应窗口期间就位于 `CardZone.Stack`**
    /// （`TurnManager.PlayCard` → `MoveCardToStackForPlay`）。若 `ClearAll` 只清空条目列表，
    /// 那些卡的 `CurrentZone` 会永远停在 `Stack`：界面上条目一删卡面即消失（既不在手牌也不在场上），
    /// 逻辑层却仍把它算作"在堆叠"。对局重置复用 Manager 时更糟——`CardManager.Reset` 把 UID 归 1，
    /// 旧实例与新卡**撞号**（`GetInstance` 返回新卡、区域桶里躺着旧卡）。
    /// 由 `TurnManager` 订阅并把卡片型条目的卡送入墓地（未结算＝被丢弃）。
    /// </summary>
    public System.Action<StackEntry> OnDiscardEntry;

    /// <summary>
    /// 清空所有未结算堆叠效果（游戏结束即时结算时调用，不经过堆叠）。
    /// 广播 OnStackChanged 让 UI 刷新。
    /// **先逐条通知归位再清空**：卡片型条目的卡本体仍在 Stack 区，必须由订阅方带走。
    /// </summary>
    public void ClearAll()
    {
        if (OnDiscardEntry != null && _stack.Count > 0)
        {
            // 快照遍历：归位回调会移动卡（可能再触发堆叠事件），直接遍历 _stack 有被改动的风险
            var snapshot = new List<StackEntry>(_stack);
            foreach (var entry in snapshot)
            {
                if (entry == null) continue;
                try { OnDiscardEntry(entry); }
                catch (System.Exception ex) { GD.PrintErr($"[Stack] 丢弃条目归位异常（忽略）：{ex.Message}"); }
            }
        }
        _stack.Clear();
        // 【XQ044】换局/清空：结算中条目一并丢弃，否则新局第一份快照会带出上一局的幽灵条目。
        _resolving = null;
        OnEntriesCleared?.Invoke();
        OnStackChanged?.Invoke();
    }

    /// <summary>堆叠顶条目（LIFO 顶部）</summary>
    public StackEntry Top => _stack.Count > 0 ? _stack[^1] : null;

    /// <summary>当前堆叠快照（只读遍历用）</summary>
    public IReadOnlyList<StackEntry> Entries => _stack;

    // ─────────────────────────────────────────────────────────────
    // 【XQ044·2026-11-16 用户口径】"正在结算、尚未收尾"的那一条（**仅供展示**）
    //
    // 缺陷：`ResolveTop()` 把条目从 `_stack` 弹出后立刻广播快照 ⇒ 客户端在**结算刚开始**就
    // 看不到它了。同步结算只差一帧，看不出问题；但事务卡/激活效果一旦因"数值/指示物/卡名/分支
    // 询问/检视确认"而**挂起若干秒**（`HasPendingSettlement`），客户端会连续收到若干份"堆叠少一条"
    // 的快照 ⇒ `RefreshStackUI` 的签名差异把这条判成"消失" → `RetireStackEntry` 淡出
    // （用户实测："XQ044 加入堆叠后，开始结算后过几秒，堆叠区内的 XQ044 UI 就自动淡出了"）。
    //
    // 口径：条目**出栈 ≠ 结算完毕**。出栈只是"轮到它了"，卡本体此期间仍停在 `CardZone.Stack`；
    // 真正收尾（效果链跑完、卡送墓）才是它该从堆叠区消失的时刻。
    //
    // 实现纪律（不碰行为，只补展示）：
    //  · `_resolving` 不进 `_stack`，不影响 `IsEmpty`/`Top`/`Entries`/`RemoveWhere`；
    //  · 只有 `ToSnapshot()`（C/S 唯一展示出口）会把它**按原栈顶位置追加在末尾**；
    //  · 收尾由 `TurnManager` 的两个终态出口显式调用 `MarkResolutionFinished()`
    //    （同步段尾 + `OnEngineChainSettled`），换局/清空时无条件丢弃。
    // ─────────────────────────────────────────────────────────────
    private StackEntry _resolving;

    /// <summary>正在结算、尚未收尾的条目（仅展示用；null＝没有）。</summary>
    public StackEntry Resolving => _resolving;

    /// <summary>
    /// 结算收尾：把"结算中条目"从展示快照里摘掉并广播一次刷新。
    /// 幂等（无可摘对象时返回 false 且不广播），由 `TurnManager` 在**效果链真正结束**时调用。
    /// </summary>
    public bool MarkResolutionFinished()
    {
        var done = _resolving;
        if (done == null) return false;
        _resolving = null;
        GD.Print($"[Stack] 结算收尾：{done.EffectText} 从堆叠展示中移除");
        OnStackChanged?.Invoke();
        return true;
    }

    /// <summary>
    /// 将条目压入堆叠顶部。卡片或效果均通过 StackEntry 构造。
    /// 堆叠深度和累计入栈次数均无规则上限。空条目返回 false。
    /// </summary>
    public bool Push(StackEntry entry)
    {
        if (entry == null) return false;

        _stack.Add(entry);   // 末尾为顶

        // D16 统一收口：入栈时自动登记目标状态版本号（供结算 D16 比对；无 CardManager 注入则跳过）。
        //
        // 【2026-11-27 用户口径】**调用方已在"取目标那一刻"登记过的，不再用入栈现值覆盖**。
        // 取目标与入栈之间要支付代价，代价可以**合法地**改变目标（最典型＝牺牲宿主把结附其上的
        // 附属一起带走，D49；JC036「以角色上的附属为目标」实测）。若这里用入栈时的现值覆盖，
        // 记下的就成了"已经变过"的版本 ⇒ 结算比对必然相等 ⇒ 丢失目标永远判不出来，效果照常生效。
        // 判据用 `< 0`：字段默认 -1＝未登记；`VersionId` 从 0 起算，故 0 是合法的已登记值。
        if (_cardManager != null && !string.IsNullOrEmpty(entry.TargetCardUid) && entry.TargetVersionId < 0)
        {
            var target = _cardManager.GetInstance(entry.TargetCardUid);
            if (target != null)
            {
                entry.TargetVersionId = target.VersionId;
            }
        }

        // 【K15·多目标】逐目标登记版本号（与 `TargetCardUids` 同序；任一目标版本变化即该目标丢失）
        // 同款纪律：调用方已按槽登记好（长度对齐）就保留，不用入栈现值覆盖。
        if (_cardManager != null && entry.TargetCardUids != null && entry.TargetCardUids.Count > 0
            && entry.TargetVersionIds.Count != entry.TargetCardUids.Count)
        {
            entry.TargetVersionIds.Clear();
            foreach (var uid in entry.TargetCardUids)
            {
                var t = string.IsNullOrEmpty(uid) ? null : _cardManager.GetInstance(uid);
                entry.TargetVersionIds.Add(t?.VersionId ?? -1);
            }
        }
        OnEntryPushed?.Invoke(entry);
        OnStackChanged?.Invoke();
        return true;
    }

    /// <summary>
    /// 【XQ 批M·2026-11-04】按条件**摘除**尚未结算的条目（不结算、不触发）。返回被摘掉的条目。
    ///
    /// 用途：XQ004 抹除现实「终止目标堆叠中的卡牌」——被终止的卡**整个效果不结算**
    /// （用户 2026-11-04 口径："终止效果是整个效果不结算，不像有的效果目标丢失还能部分结算"），
    /// 且"打出事件仍算发生"（已经因打出而入堆的其它触发照常结算，故这里**只摘条目**、不回滚任何触发）。
    /// 与 `ResolveTop` 的区别：那个是"轮到它结算"，本方法是"取消它"。
    /// </summary>
    public List<StackEntry> RemoveWhere(System.Func<StackEntry, bool> predicate)
    {
        var removed = new List<StackEntry>();
        if (predicate == null) return removed;
        for (int i = _stack.Count - 1; i >= 0; i--)
        {
            var e = _stack[i];
            if (e == null || !predicate(e)) continue;
            _stack.RemoveAt(i);
            removed.Add(e);
        }
        if (removed.Count > 0)
        {
            if (OnEntryRemoved != null)
                foreach (var entry in removed) OnEntryRemoved?.Invoke(entry);
            OnStackChanged?.Invoke();
        }
        return removed;   // 顺序＝从栈顶往下（便于日志阅读）
    }

    /// <summary>弹出并结算堆叠顶条目（LIFO）。返回被弹出的条目。</summary>
    public StackEntry ResolveTop()
    {
        if (_stack.Count == 0) return null;
        var top = _stack[^1];
        _stack.RemoveAt(_stack.Count - 1);
        // 【XQ044】出栈 ≠ 结算完毕：登记为"结算中"，让快照继续带着它，直到 `MarkResolutionFinished()`。
        _resolving = top;
        GD.Print($"[Stack] 结算顶部: {(top.IsCard ? "卡片 " + top.EffectText : "效果 " + top.EffectText)} (剩{_stack.Count})");

        OnStackChanged?.Invoke();
        return top;
    }

    /// <summary>清空堆叠（如阶段结束）</summary>
    public void Clear()
    {
        _stack.Clear();
        _resolving = null;   // 【XQ044】清空堆叠＝这一批不再展示
        OnEntriesCleared?.Invoke();
        OnStackChanged?.Invoke();
    }

    /// <summary>占位兼容旧调用</summary>

    public void PassPriority(int playerId) => GD.Print($"玩家{playerId}让过");

    // ==================== C/S 化·第二批：客户端投影堆叠恢复 ====================
    /// <summary>
    /// 从服务端堆叠快照重建客户端投影的堆叠（仅联网投影/重连调用，对单机零影响）。
    /// 按 SourceUid 从 CardManager 解析卡片型条目的 SourceCard；效果型仅保留 EffectText。
    /// 重建不触发 OnStackChanged（纯数据覆盖，避免投影刷新反向驱动 UI）。
    /// </summary>
    public void ApplySnapshot(List<StackEntrySnap> entries) => RestoreSnapshot(entries, false);

    // 只有只读客户端展示可以沿用旧条目。权威还原必须丢弃旧的结算委托和规则状态。
    internal void ApplyClientSnapshot(List<StackEntrySnap> entries) => RestoreSnapshot(entries, true);

    private static bool SameDisplayEntry(StackEntry old, StackEntrySnap s, CardInstance source)
    {
        if (old == null || old.OwnerId != s.OwnerId || old.EffectText != (s.EffectText ?? "") ||
            old.IsCard != s.IsCard || old.NonResponsiveCoreEntry != s.NonResponsiveCoreEntry ||
            old.Kind != (ResolveKind)s.Kind || old.ControllerId != (s.ControllerId > 0 ? s.ControllerId : s.OwnerId) ||
            old.WonAreaUid != s.WonAreaUid || !ReferenceEquals(old.SourceCard, source) ||
            old.SourceCardUid != s.SourceUid || old.FaceDown != s.FaceDown || old.EffectCardText != s.EffectCardText ||
            old.Targets == null || old.Targets.Count != (s.Targets?.Count ?? 0)) return false;
        for (int i = 0; i < old.Targets.Count; i++)
        {
            var a = old.Targets[i];
            var b = s.Targets[i];
            if (a == null || b == null || (int)a.Kind != b.Kind || a.CardUid != b.CardUid ||
                a.AreaSlotId != b.AreaSlotId || a.AreaUid != b.AreaUid || a.PlayerId != b.PlayerId || a.Seat != b.Seat)
                return false;
        }
        return true;
    }

    private void RestoreSnapshot(List<StackEntrySnap> entries, bool reuse)
    {
        int count = 0;
        var resolving = _resolving;
        _resolving = null;
        if (entries != null)
        {
            foreach (var s in entries)
            {
                if (s == null) continue;
                var source = string.IsNullOrEmpty(s.SourceUid) ? null : _cardManager?.GetInstance(s.SourceUid);
                var previous = s.Resolving ? resolving : count < _stack.Count ? _stack[count] : null;
                if (reuse && SameDisplayEntry(previous, s, source))
                {
                    if (s.Resolving) _resolving = previous;
                    else count++;
                    continue;
                }
                var entry = new Script.Game.Entities.StackEntry(s.OwnerId, s.EffectText ?? "");
                entry.IsCard = s.IsCard;
                entry.NonResponsiveCoreEntry = s.NonResponsiveCoreEntry;
                entry.Kind = (Script.Game.Entities.ResolveKind)s.Kind;
                entry.ControllerId = s.ControllerId > 0 ? s.ControllerId : s.OwnerId;
                entry.WonAreaUid = s.WonAreaUid;
                entry.SourceCard = source;
                entry.SourceCardUid = s.SourceUid;
                // 【2026-11-30·秘密计划堆叠脱敏】对手侧条目牌面隐藏 ⇒ UI 画卡背（来源卡实例是占位，无模板）。
                entry.FaceDown = s.FaceDown;
                // 【2026-11·堆叠区精确卡文】服务端算好的真实卡文（空＝客户端回退 EffectText）
                entry.EffectCardText = s.EffectCardText;
                // 目标引用（箭头绘制用）：按快照重建 StackTargetRef 列表
                if (s.Targets is { Count: > 0 }) entry.Targets.EnsureCapacity(s.Targets.Count);
                if (s.Targets != null)
                {
                    foreach (var t in s.Targets)
                    {
                        if (t == null) continue;
                        entry.Targets.Add(new Script.Game.Entities.StackTargetRef
                        {
                            Kind = (Script.Game.Entities.StackTargetRef.RefKind)t.Kind,
                            CardUid = t.CardUid,
                            AreaSlotId = t.AreaSlotId,
                            AreaUid = t.AreaUid,
                            PlayerId = t.PlayerId,
                            Seat = t.Seat,
                        });
                    }
                }
                // 【XQ044】`Resolving=true` 的那条进**展示槽位**、不进待结算表 ——
                // `Entries` 表示"还有几条待结算"，必须与服务端逐条相等（投影比对用例也据此对齐）。
                if (s.Resolving) _resolving = entry;
                else
                {
                    if (count < _stack.Count) _stack[count] = entry;
                    else _stack.Add(entry);
                    count++;
                }
            }
        }
        if (count < _stack.Count) _stack.RemoveRange(count, _stack.Count - count);
    }


    // ==================== C/S 化 P1-A：堆叠快照导出 ====================
    /// <summary>
    /// 导出当前堆叠为纯数据结构（避开不可序列化的 OnResolve 委托，仅取结构化 Kind+负载）。
    ///
    /// 【XQ044·2026-11-16】末尾追加"正在结算、尚未收尾"的那一条（`Resolving=true`）：
    /// 它已经不在 `_stack` 里（`ResolveTop` 弹出），但卡本体仍在 `CardZone.Stack`、效果也还没跑完——
    /// 不带上它，客户端在挂起期收到的每一份快照都会认为"堆叠少了一条" ⇒ 条目提前淡出。
    /// 位置＝原栈顶（列表末尾），UI 的"下标 ↔ `ClientStackSnapshot` 同序"约定因此不用改。
    /// </summary>
    public List<Script.Net.StackEntrySnap> ToSnapshot()
    {
        // 每条公开效果都会查询友方终止保护。只在本次只读投影内共享持续效果扫描，
        // 条目自身的保护、来源可见性和目标仍逐条计算，下一次快照重新读取场面。
        using var projection = _stack.Count > 1
            ? Script.Manager.EffectEngine.Instance?.JoinReadOnlyProjection() : null;
#if GODOT_WEB && !UWPRO_WEB_RELEASE
        using var stackAudit = new FrameAuditSpan("audit.stack");
#endif
        var shared = _stack.Count > 1 ? new SnapshotFacts() : null;
        var list = new List<StackEntrySnap>(_stack.Count + (_resolving == null ? 0 : 1));
        foreach (var e in _stack)
        {
            var snap = BuildSnap(e, shared);
            if (snap != null) list.Add(snap);
        }
        // 【XQ044】结算中条目：仅展示，`Resolving` 标记让客户端把它放进展示槽位而非待结算表。
        if (_resolving != null)
        {
            var snap = BuildSnap(_resolving, shared);
            if (snap != null)
            {
                snap.Resolving = true;
                list.Add(snap);
            }
        }
        return list;
    }

    /// <summary>单条堆叠条目 → 纯数据快照（`null`＝空条目，跳过）。</summary>
    // One synchronous projection only. Never cache targets, version checks, or mutable output DTOs.
    private sealed class SnapshotFacts
    {
        internal readonly Dictionary<(EffectData, int), EffectAction[]> Actions = new();
        private readonly Dictionary<int, (bool Hidden, string[] Sources)> _protection = new();

        internal (bool Hidden, string[] Sources) Protection(StackEntry entry)
        {
            int seat = entry.ControllerId > 0 ? entry.ControllerId : entry.OwnerId;
            if (!_protection.TryGetValue(seat, out var value))
                _protection[seat] = value = Script.Manager.EffectEngine.Instance?.ReadControllerTerminationProtection(seat) ?? default;
            return value;
        }
    }

    private Script.Net.StackEntrySnap BuildSnap(StackEntry e, SnapshotFacts shared)
    {
        if (e == null) return null;
        // 【2026-11·赢取触发卡图】地区卡来源（AreaWon 条目 / AreaWinTrigger 触发）：
        // 客户端要用横版 AreaCardUI 显示，故单独标记 + 下发卡表里的精确卡图路径。
        var areaSrc = AreaSourceOf(e);
        bool hideCovertShieldFace = Script.Manager.TriggerRegistry.KeepsCovertShieldSourceFaceHidden(e);
        var actions = SnapshotActions(e, shared);
        var pending = hideCovertShieldFace || e.PlayFaceDown ? default : ReadPendingDraws(e, actions);
        var fixedHit = hideCovertShieldFace || e.PlayFaceDown ? default : ReadFixedHit(e, actions);
        var discard = hideCovertShieldFace || e.PlayFaceDown ? default : ReadPendingDiscard(e, actions);
        bool publicFace = !hideCovertShieldFace && !e.PlayFaceDown;
        var boardChange = publicFace ? ReadBoardChange(e, actions, fixedHit.Damage.HasValue) : null;
        var boardSteps = publicFace && boardChange == null ? ReadBoardSteps(e, actions) : null;
        var protection = publicFace && shared != null ? shared.Protection(e) : default;
        return new Script.Net.StackEntrySnap(StackTargetsToSnap(e.Targets))
        {
            OwnerId = e.OwnerId,
            SourceUid = e.SourceCardUid,
            EffectText = e.EffectText,
            EffectId = hideCovertShieldFace || e.PlayFaceDown ? null : e.EffectDataEffect?.EffectId ?? e.StackEffect?.EffectDataRef?.EffectId,
            SelectedModeIndex = !hideCovertShieldFace && !e.PlayFaceDown && e.ModeIndex >= 0 ? e.ModeIndex : null,
            Impact = hideCovertShieldFace ? StackImpact.None : ReadImpact(actions),
            BoardChange = boardChange,
            BoardSteps = boardSteps,
            BoardArrival = publicFace ? ReadBoardArrival(e) : null,
            IntrinsicTerminationProtection = protection.Hidden ||
                publicFace && Script.Manager.EffectEngine.HasIntrinsicStackTerminationProtection(e),
            TerminationProtectors = protection.Sources == null ? null : new List<string>(protection.Sources),
            BoardForecastOpaque = publicFace && boardChange == null && (boardSteps == null ||
                boardSteps.Any(step => step.Change == null)) && actions.Any(a => a?.Verb is
                ActionVerb.Tap or ActionVerb.Untap or ActionVerb.DealDamage or ActionVerb.PreventDamage or
                ActionVerb.Destroy or ActionVerb.Bounce or ActionVerb.Latent or ActionVerb.Seal or
                ActionVerb.TerminateStackPlay or ActionVerb.TerminateSelectedStackEntry or ActionVerb.SpendShieldToTerminateCause or
                ActionVerb.Gain or ActionVerb.Lose or ActionVerb.SuppressPrintedTextAndIcons),
            FixedTargetDamage = fixedHit.Damage,
            P1PendingDiscard = discard.P1,
            P2PendingDiscard = discard.P2,
            FixedTargetTrauma = fixedHit.Trauma,
            FixedTargetUnpreventableDamage = fixedHit.Unpreventable,
            LowestCostDestructionAreaUid = !hideCovertShieldFace && !e.PlayFaceDown &&
                actions is [ { Verb: ActionVerb.DestroyLowestCostCharacter, Optional: false, ThenDependent: false,
                    PauseForConfirm: false, RequireActualSacrifice: false } destruction ] &&
                string.IsNullOrEmpty(destruction.RequirePredicate)
                    ? (string.IsNullOrEmpty(e.TargetAreaId) ? (e.StackEffect?.Source ?? e.SourceCard)?.ZoneDetailId : e.TargetAreaId)
                    : null,
            P1PendingDraw = pending.P1Draw,
            P2PendingDraw = pending.P2Draw,
            P1PendingTake = pending.P1Take,
            P2PendingTake = pending.P2Take,
            OrderedLibraryAccess = pending.Order,
            // 【2026-11·堆叠区精确卡文】分支 → 单条 → 来源卡整段 → 空（客户端回退 EffectText）
            EffectCardText = BuildEffectCardText(e),
            IsCard = e.IsCard,
            NonResponsive = publicFace && TurnManager.IsNonResponsiveEntry(e),
            NonResponsiveCoreEntry = e.NonResponsiveCoreEntry,
            Kind = (int)e.Kind,
            // 客户端堆叠 UI 对齐单机所需（箭头/地区卡面/来源卡图）
            ControllerId = e.ControllerId,
            WonAreaUid = e.WonAreaUid,
            // 【2026-10-20】来源模板同时支持玩家卡与**秘社卡**（秘社没有 PlayerTemplate，
            // 旧实现只取 PlayerTemplate ⇒ 秘社发动效果时客户端拿不到卡图）。
            // 【2026-11】再补**地区卡**（地区卡既非玩家卡也非秘社卡）。
            SourceTemplateUid = hideCovertShieldFace ? null : e.SourceCard?.PlayerTemplate?.UID
                                ?? e.StackEffect?.Source?.PlayerTemplate?.UID
                                ?? e.SourceCard?.CouncilTemplate?.UID
                                ?? e.StackEffect?.Source?.CouncilTemplate?.UID
                                ?? areaSrc?.AreaTemplate?.UID,
            SourceIsCouncil = (e.SourceCard?.PlayerTemplate == null && e.StackEffect?.Source?.PlayerTemplate == null)
                              && (e.SourceCard?.CouncilTemplate != null || e.StackEffect?.Source?.CouncilTemplate != null),
            SourceIsArea = areaSrc != null,
            // 【2026-11-30·秘密计划堆叠脱敏】本条的"秘密打出"标记随快照下行：
            // `SnapshotFilter` 按座位据此把条目与区域载荷一起脱敏（对手只看卡背）。
            PlayFaceDown = e.PlayFaceDown,
            SourceStableId = e.SourceCard?.StableId ?? 0,
            // 【2026-10-20】秘社卡图目录与 UID 前缀不一致（`CouncilCards/JC` vs `MSJC`），
            // 客户端只有 UID 时拼不出正确路径 ⇒ 服务端把卡表里的完整路径直接下发。
            // 【2026-11】地区卡同理：卡图路径只在卡表 `AreaCardData.CardImagePath`，按 UID 也拼不出来。
            SourceArtPath = hideCovertShieldFace ? "" : e.SourceCard?.CouncilTemplate?.CardImagePath
                            ?? e.StackEffect?.Source?.CouncilTemplate?.CardImagePath
                            ?? areaSrc?.AreaTemplate?.CardImagePath
                            ?? "",
        };
    }

    private static EffectAction[] SnapshotActions(StackEntry entry, SnapshotFacts shared)
    {
        var effect = entry.EffectDataEffect ?? entry.StackEffect?.EffectDataRef;
        if (entry.OrderedActivationModes != null || entry.ModePicks?.Count > 0 || effect == null)
            return ReadActions(entry).ToArray();
        var key = (effect, entry.ModeIndex);
        if (shared != null && shared.Actions.TryGetValue(key, out var cached)) return cached;
        var actions = effect.ActionsFor(entry.ModeIndex)?.ToArray() ?? System.Array.Empty<EffectAction>();
        if (shared != null) shared.Actions[key] = actions;
        return actions;
    }

    private static IEnumerable<EffectAction> ReadActions(StackEntry entry)
    {
        var effect = entry.EffectDataEffect ?? entry.StackEffect?.EffectDataRef;
        var effects = effect != null ? new[] { effect } : entry.Kind == ResolveKind.EventToGraveyard
            ? entry.SourceCard?.PlayerTemplate?.EffectDataList?.Where(e => e?.Timing == EffectTiming.OnSorceryCast)
            : null;
        IEnumerable<EffectAction> actions = entry.OrderedActivationModes != null
            ? entry.OrderedActivationModes.SelectMany(mode => mode.Actions)
            : effects?.SelectMany(e => entry.ModePicks?.Count > 0
                ? entry.ModePicks.SelectMany(pick => e.ActionsFor(pick.ModeIndex))
                : e.ActionsFor(entry.ModeIndex));
        return actions ?? Enumerable.Empty<EffectAction>();
    }

    private StackBoardChangeSnap ReadBoardChange(StackEntry entry, EffectAction[] actions, bool fixedDamage)
    {
        if (actions is not [ { } action ] || entry.ModePicks?.Count > 0 || action.Optional || action.ThenDependent ||
            action.PauseForConfirm || action.RequireActualSacrifice || action.MassInArea || action.TargetSlot > 0 ||
            !string.IsNullOrEmpty(action.RequirePredicate) || !string.IsNullOrEmpty(action.PerTargetValueExpr))
            return null;
        var effect = entry.EffectDataEffect ?? entry.StackEffect?.EffectDataRef;
        if (effect == null && entry.Kind == ResolveKind.EventToGraveyard &&
            entry.SourceCard?.PlayerTemplate?.EffectDataList?.Where(e => e?.Timing == EffectTiming.OnSorceryCast)
                .Take(2).ToArray() is [ { } single ])
            effect = single;
        if (effect?.TargetFor(entry.ModeIndex)?.MassMode == MassMode.AllInArea ||
            !string.IsNullOrEmpty(effect?.Condition?.BranchPredicate)) return null;
        string uid = string.IsNullOrEmpty(entry.TargetCardUid) ? entry.Targets?.FirstOrDefault()?.CardUid : entry.TargetCardUid;
        if (entry.Targets?.Count > 1) return null;
        return BindBoardChange(entry, action, effect, uid, entry.TargetVersionId, fixedDamage);
    }

    private StackBoardChangeSnap BindBoardChange(StackEntry entry, EffectAction action, EffectData effect,
        string uid, int version, bool fixedDamage)
    {
        var source = entry.StackEffect?.Source ?? entry.SourceCard;
        bool requiresSource = effect?.RequireSourceVersionUnchanged == true || action.RequireSourceVersionUnchanged;
        bool staleSource = requiresSource && entry.SourceVersionId >= 0 && source?.VersionId != entry.SourceVersionId;
        // 不参与棋盘预测的动作无需跨引擎读取参数。
        if (action.Verb is ActionVerb.GenerateToken or ActionVerb.Draw or ActionVerb.DrawFromBottom) return null;
        string subject = action.Args is { Count: > 0 } args ? args[0] : null;
        if (action.Verb == ActionVerb.EachPlayerSacrificeAssetBatch ||
            action.Verb == ActionVerb.SacrificeChoice && subject == "资产" &&
            action.Args?.ElementAtOrDefault(2) is null or "" or "任意")
        {
            int actor = entry.ControllerId > 0 ? entry.ControllerId : entry.OwnerId;
            if (actor is not (1 or 2)) return null;
            int seats = action.Verb == ActionVerb.EachPlayerSacrificeAssetBatch ? 3 :
                action.Args?.ElementAtOrDefault(1) switch
                {
                    null or "" or "每位玩家" => 3,
                    "自己" => 1 << (actor - 1),
                    "对手" => 1 << (2 - actor),
                    _ => 0,
                };
            int count = 1;
            if (seats == 0 || action.Verb == ActionVerb.EachPlayerSacrificeAssetBatch &&
                (!Script.IO.WebSafeText.TryParseInt(subject, out count) || count <= 0)) return null;
            return new StackBoardChangeSnap(action.Verb, null, null, requiresSource, staleSource)
            {
                AssetSacrificeSeats = seats,
                Amount = count,
                Attribute = action.RequirePredicate == "秘社是" ? action.RequireParam : null,
            };
        }

        if (action.Verb == ActionVerb.SacrificeTargetHostAttachmentToTerminate)
        {
            // 结算时才选择附属。只关联同一快照内的公开原卡和仍在场的正面宿主。
            var cause = entry.CausePlay;
            if (cause?.IsCard != true || cause.PlayFaceDown || Script.Manager.TriggerRegistry.KeepsCovertShieldSourceFaceHidden(cause)
                || string.IsNullOrEmpty(uid) || version < 0) return null;
            int index = _stack.IndexOf(cause);
            var subjectCard = _cardManager?.GetInstance(uid);
            if (index < 0 || !CardManager.IsFaceUpAreaCharacter(subjectCard) || subjectCard.IsPlanFaceDown) return null;
            return new StackBoardChangeSnap(action.Verb, uid, index, requiresSource, staleSource || subjectCard.VersionId != version);
        }

        if (action.Verb is ActionVerb.TerminateStackPlay or ActionVerb.TerminateSelectedStackEntry or
            ActionVerb.SpendShieldToTerminateCause)
        {
            var victim = action.Verb switch
            {
                ActionVerb.TerminateSelectedStackEntry => entry.ChosenStackEntry,
                ActionVerb.SpendShieldToTerminateCause => entry.CausePlay,
                _ => _stack.LastOrDefault(candidate => candidate.IsCard && !string.IsNullOrEmpty(candidate.SourceCardUid) &&
                    candidate.SourceCardUid == (subject == "自身" ? entry.SourceCardUid : entry.TargetCardUid)),
            };
            int index = _stack.IndexOf(victim);
            string payer = action.Verb == ActionVerb.SpendShieldToTerminateCause ? source?.UID : null;
            if (payer != null)
            {
                // A visible shield spends its marker even when the cause was already countered.
                bool canCounter = index >= 0 && !victim.PlayFaceDown &&
                    !Script.Manager.TriggerRegistry.KeepsCovertShieldSourceFaceHidden(victim);
                return new StackBoardChangeSnap(action.Verb, payer, canCounter ? index : null, true, staleSource);
            }
            if (index < 0 || victim.PlayFaceDown || Script.Manager.TriggerRegistry.KeepsCovertShieldSourceFaceHidden(victim))
                return null;
            return new StackBoardChangeSnap(action.Verb, null, index, requiresSource, staleSource);
        }

        string attribute = null, host = null;
        int amount = 0;
        if (action.Verb is ActionVerb.Gain or ActionVerb.Lose)
        {
            attribute = subject;
            if (attribute is not ("防御" or "防御图标" or "战力" or "战力图标" or "屏障" or "灵体" or "永恒")) return null;
            string quantity = action.Args?.ElementAtOrDefault(1);
            if (string.IsNullOrEmpty(quantity)) amount = 1;
            else if (!Script.IO.WebSafeText.TryParseInt(quantity, out amount) || amount is < -100 or > 100) return null;
            if (action.Verb == ActionVerb.Lose) amount = -System.Math.Abs(amount);
            subject = action.Args?.ElementAtOrDefault(2);
            if (subject is not (null or "" or "目标" or "自身")) return null;
        }
        if (action.Verb == ActionVerb.SuppressPrintedTextAndIcons)
        {
            if (subject is "封印宿主" or "事件封印宿主" && entry.SealedHostLock is { IsLocked: true } seal)
            {
                uid = seal.Uid;
                version = seal.Version;
                subject = "目标";
            }
            if (subject is not ("目标" or "自身")) return null;
        }
        if (action.Verb == ActionVerb.Seal)
        {
            var destination = action.Args?.ElementAtOrDefault(1);
            if (subject == "目标" && destination == "自身") host = source?.UID;
            else if (subject == "自身" && destination is null or "" or "目标")
            {
                host = uid;
                requiresSource = true;
                staleSource = entry.SourceVersionId >= 0 && source?.VersionId != entry.SourceVersionId;
            }
            if (string.IsNullOrEmpty(host)) return null;
        }
        bool supported = action.Verb switch
        {
            ActionVerb.DealDamage => fixedDamage,
            ActionVerb.Destroy or ActionVerb.Bounce or ActionVerb.Gain or ActionVerb.Lose or
                ActionVerb.SuppressPrintedTextAndIcons or ActionVerb.Seal => true,
            ActionVerb.Tap or ActionVerb.Untap or ActionVerb.PreventDamage => subject is null or "" or "目标" or "自身",
            ActionVerb.PutCardOnDeckTop or ActionVerb.GainControl => subject is null or "" or "目标" or "自身",
            ActionVerb.ShuffleIntoDeck => subject == "目标" && string.IsNullOrEmpty(action.Args?.ElementAtOrDefault(1)),
            ActionVerb.MoveToZone => subject == "目标" &&
                action.Args?.ElementAtOrDefault(1) is "手牌" or "牌库顶" or "牌库底" or "墓地",
            _ => false,
        };
        if (!supported) return null;
        if (subject == "自身") uid = source?.UID;
        if (action.Verb is ActionVerb.PutCardOnDeckTop or ActionVerb.ShuffleIntoDeck or ActionVerb.MoveToZone or ActionVerb.GainControl &&
            (string.IsNullOrEmpty(uid) || _cardManager?.GetInstance(uid)?.CurrentZone != CardZone.AssetZone)) return null;
        bool staleTarget = string.IsNullOrEmpty(uid) || subject != "自身" && version >= 0 && _cardManager != null &&
            _cardManager.GetInstance(uid)?.VersionId != version;
        return new StackBoardChangeSnap(action.Verb, uid, null, requiresSource, staleSource || staleTarget)
        {
            Attribute = attribute, Amount = amount, HostUid = host,
        };
    }

    private StackArrivalSnap ReadBoardArrival(StackEntry entry)
    {
        if (!entry.IsCard || entry.Kind is not (ResolveKind.PlayToArea or ResolveKind.Attachment) ||
            entry.SourceCard?.PlayerTemplate == null) return null;
        bool attachment = entry.Kind == ResolveKind.Attachment;
        string hostUid = attachment ? entry.TargetCardUid : null;
        if (string.IsNullOrEmpty(entry.TargetAreaId) && string.IsNullOrEmpty(hostUid)) return null;
        var host = string.IsNullOrEmpty(hostUid) ? null : _cardManager?.GetInstance(hostUid);
        bool invalid = hostUid != null && _cardManager != null && (host == null ||
            entry.TargetVersionId >= 0 && host.VersionId != entry.TargetVersionId ||
            Script.Manager.EffectEngine.IsAttachmentBlocked(entry.SourceCard, host));
        return new StackArrivalSnap(entry.TargetAreaId, hostUid, attachment, invalid);
    }

    private List<StackBoardStepSnap> ReadBoardSteps(StackEntry entry, EffectAction[] projectedActions)
    {
        var source = entry.StackEffect?.Source ?? entry.SourceCard;
        var effect = entry.EffectDataEffect ?? entry.StackEffect?.EffectDataRef;
        if (effect == null && entry.Kind == ResolveKind.EventToGraveyard)
        {
            var effects = source?.PlayerTemplate?.EffectDataList?.Where(e => e?.Timing == EffectTiming.OnSorceryCast).ToArray();
            if (effects is [ { } single ]) effect = single;
        }
        if (effect == null) return null;

        List<StackBoardStepSnap> steps = null;
        static (string, int) DirectTarget(StackEntry entry, int slot)
        {
            if (slot <= 0) return (entry.TargetCardUid, entry.TargetVersionId);
            int index = slot - 1;
            return index < (entry.TargetCardUids?.Count ?? 0)
                ? (entry.TargetCardUids[index], index < (entry.TargetVersionIds?.Count ?? 0) ? entry.TargetVersionIds[index] : -1)
                : (null, -1);
        }
        void AddGroup(EffectData selected, int mode, int group, System.Func<int, (string Uid, int Version)> binding,
            IEnumerable<EffectAction> chosenActions = null)
        {
            if (selected == null) return;
            var condition = selected.Condition?.BranchPredicate;
            if (!string.IsNullOrEmpty(condition) && condition != "已支付额外费用") return;
            var actions = condition == "已支付额外费用" && source?.ExtraCostPaid != true
                ? selected.Condition.ElseBranch : chosenActions ?? selected.ActionsFor(mode);
            if (actions == null) return;
            if (selected.TargetFor(mode) is { MassMode: MassMode.AllInArea } sweep)
            {
                if (ReadStackSweep(entry, source, selected, sweep, actions) is { } change)
                    (steps ??= new()).Add(new StackBoardStepSnap(change, group, false));
                return;
            }
            foreach (var action in actions)
            {
                if (action == null) continue;
                bool fixedDamage = TryBoardDamage(action, out int normal, out int trauma, out int unstoppable);
                bool doomAssetBatch = action.Verb == ActionVerb.EachPlayerSacrificeAssetBatch &&
                    action.RequirePredicate == "秘社是" && action.RequireParam == "末日钟";
                bool deterministic = !action.Optional && !action.PauseForConfirm && !action.MassInArea &&
                    !action.RequireActualSacrifice && string.IsNullOrEmpty(action.PerTargetValueExpr) &&
                    (string.IsNullOrEmpty(action.RequirePredicate) || action.RequirePredicate == "已支付额外费用" || doomAssetBatch);
                if (deterministic && action.RequirePredicate == "已支付额外费用" && source?.ExtraCostPaid != true) continue;
                var (uid, version) = binding == null ? DirectTarget(entry, action.TargetSlot) : binding(action.TargetSlot);
                var change = deterministic ? BindBoardChange(entry, action, selected, uid, version, fixedDamage) : null;
                // 单动作且没有可预测变化时，省去最终会被丢弃的占位。多组仍保留依赖顺序。
                if (change == null && actions is EffectAction[] { Length: 1 } && entry.ModePicks is not { Count: > 0 }) return;
                (steps ??= new()).Add(new StackBoardStepSnap(change, group, action.ThenDependent, normal, trauma, unstoppable,
                    action.Verb == ActionVerb.Tap && action.Args?.ElementAtOrDefault(1) == "须改变朝向"));
            }
        }

        if (entry.ModePicks?.Count > 0)
        {
            for (int i = 0; i < entry.ModePicks.Count; i++)
            {
                var pick = entry.ModePicks[i];
                var selected = pick == null ? null : effect.ModeAt(pick.ModeIndex)?.Effect;
                AddGroup(selected, -1, i, slot =>
                {
                    var choices = pick.Choices;
                    if (choices == null) return (null, -1);
                    int index = slot > 0 ? slot - 1 : choices.FindIndex(c => !c.IsEmpty && !c.IsPlayer && !c.IsArea);
                    if (index < 0 || index >= choices.Count || choices[index].IsArea || choices[index].IsPlayer) return (null, -1);
                    return (choices[index].Uid, index < (pick.SelectedCardVersions?.Count ?? 0) ? pick.SelectedCardVersions[index] : -1);
                });
            }
        }
        else
        {
            if (effect.TargetSlots?.Count > 0 && (!effect.SequentialSlots || !effect.ContinueWithoutLostTarget)) return null;
            AddGroup(effect, entry.ModeIndex, 0, null, entry.OrderedActivationModes != null || entry.EffectDataEffect != null ||
                entry.StackEffect?.EffectDataRef != null ? projectedActions : null);
        }
        return steps != null && steps.Exists(step => step.Change != null) ? steps : null;
    }

    private static StackBoardChangeSnap ReadStackSweep(StackEntry entry, Script.Game.Entities.CardInstance source,
        EffectData effect, TargetSpec rule, IEnumerable<EffectAction> actions)
    {
        if (source == null || rule.SpecAlt != null || rule.AreaMustBeDestroyed || rule.VersionSkipsSelf ||
            rule.Restrictions.Any(restriction => restriction is not
                (TargetRestriction.None or TargetRestriction.Friendly or TargetRestriction.Enemy or TargetRestriction.Tapped or
                 TargetRestriction.CurrentSubCategory or TargetRestriction.StaticSubCategory or TargetRestriction.HasMagicDomainIcon or
                 TargetRestriction.CostAtLeast or TargetRestriction.CostAtMost))) return null;
        var projected = new List<StackSweepActionSnap>();
        bool requiresSource = effect.RequireSourceVersionUnchanged;
        foreach (var action in actions)
        {
            if (action == null || action.Optional || action.PauseForConfirm || action.RequireActualSacrifice ||
                !string.IsNullOrEmpty(action.PerTargetValueExpr) || !string.IsNullOrEmpty(action.RequirePredicate) ||
                action.Args?.Any(arg => arg is "自身" or "结附宿主" or "须改变朝向") == true ||
                action.Verb is not (ActionVerb.Destroy or ActionVerb.Tap or ActionVerb.Untap or ActionVerb.DealDamage)) return null;
            bool damage = TryBoardDamage(action, out int normal, out int trauma, out int unstoppable);
            if (action.Verb == ActionVerb.DealDamage && !damage) return null;
            projected.Add(new StackSweepActionSnap(action.Verb, normal, trauma, unstoppable, action.ThenDependent));
            requiresSource |= action.RequireSourceVersionUnchanged;
        }
        if (projected.Count == 0) return null;
        string area = rule.AllAreas ? null : entry.TargetAreaId ?? source.ZoneDetailId ?? source.LastDeathAreaUid;
        if (!rule.AllAreas && string.IsNullOrEmpty(area)) return null;
        string marker = null;
        int count = 0;
        if (!string.IsNullOrEmpty(rule.MinCounters))
        {
            var minimum = rule.MinCounters.Split(':');
            if (minimum.Length != 2 || !Script.IO.WebSafeText.TryParseInt(minimum[1], out count) || count <= 0) return null;
            marker = minimum[0];
        }
        bool friendly = rule.Restrictions.Contains(TargetRestriction.Friendly);
        bool enemy = rule.Restrictions.Contains(TargetRestriction.Enemy);
        if (friendly && enemy) return null;
        return new StackBoardChangeSnap(projected[0].Verb, null, null, requiresSource,
            requiresSource && entry.SourceVersionId >= 0 && source.VersionId != entry.SourceVersionId)
        {
            Sweep = new StackSweepSnap(area, rule.Kind, rule.KindAlt, friendly ? 1 : enemy ? -1 : 0,
                rule.IncludeCovert, rule.CanTargetSelf, marker, count)
            {
                Filter = string.IsNullOrEmpty(rule.Filter) ? null : rule.Filter,
                Restrictions = rule.Restrictions.Where(r => r is not (TargetRestriction.None or
                    TargetRestriction.Friendly or TargetRestriction.Enemy)).ToArray(),
                Parameter = string.IsNullOrEmpty(rule.Param) ? null : rule.Param,
                Actions = projected,
            },
        };
    }

    private static bool TryBoardDamage(EffectAction action, out int normal, out int trauma, out int unstoppable)
    {
        normal = trauma = unstoppable = 0;
        if (action.Verb != ActionVerb.DealDamage ||
            !Script.IO.WebSafeText.TryParseInt(action.Args?.FirstOrDefault(), out int amount) || amount < 0 ||
            action.Args?.Any(arg => arg is "自身" or "结附宿主" or "目标玩家自选其角色" or "本地区所有角色") == true) return false;
        if (action.Args.Contains("创伤")) trauma = amount;
        else if (action.Args.Contains("不可防止")) unstoppable = amount;
        else normal = amount;
        return true;
    }

    private static (int P1Draw, int P2Draw, int P1Take, int P2Take, List<LibraryAccessSnap> Order) ReadPendingDraws(StackEntry entry,
        EffectAction[] actions)
    {
        var budget = (P1Draw: 0, P2Draw: 0, P1Take: 0, P2Take: 0, Order: (List<LibraryAccessSnap>)null);
        int controller = entry.ControllerId > 0 ? entry.ControllerId : entry.OwnerId;
        if (controller is not (1 or 2)) return budget;
        List<LibraryAccessSnap> order = null;

        foreach (var action in actions)
        {
            if (action == null || action.Verb is not (ActionVerb.Draw or ActionVerb.DrawFromBottom) ||
                action.Optional || action.PauseForConfirm || action.ThenDependent || action.RequireActualSacrifice ||
                !string.IsNullOrEmpty(action.RequirePredicate) || !string.IsNullOrEmpty(action.PerTargetValueExpr)) continue;
            string amount = action.Args?.ElementAtOrDefault(0);
            int count = amount == null ? 1 : Script.IO.WebSafeText.TryParseInt(amount, out int parsed) ? System.Math.Clamp(parsed, 0, 100) : 0;
            bool bottom = action.Verb == ActionVerb.DrawFromBottom;
            string side = bottom ? "自己" : action.Args?.ElementAtOrDefault(1) ?? "自己";
            int seat = side switch
            {
                "对手" => 3 - controller,
                "目标玩家" => entry.TargetPlayerId,
                "双方" or "每位玩家" => 0,
                _ => controller,
            };
            if (bottom && action.Args?.Contains("不计抓牌") == true)
            {
                if (seat == 1) budget.P1Take += count;
                if (seat == 2) budget.P2Take += count;
                if (count > 0 && seat is 1 or 2) (order ??= new()).Add(new LibraryAccessSnap(seat, count, false));
                continue;
            }
            if (seat == 1 || side is "双方" or "每位玩家")
            {
                budget.P1Draw += count;
                if (count > 0) (order ??= new()).Add(new LibraryAccessSnap(1, count, true));
            }
            if (seat == 2 || side is "双方" or "每位玩家")
            {
                budget.P2Draw += count;
                if (count > 0) (order ??= new()).Add(new LibraryAccessSnap(2, count, true));
            }
        }
        if (budget.P1Draw > 0 && budget.P1Take > 0 || budget.P2Draw > 0 && budget.P2Take > 0)
            budget.Order = order;
        return budget;
    }

    private static (int P1, int P2) ReadPendingDiscard(StackEntry entry, EffectAction[] actions)
    {
        int controller = entry.ControllerId > 0 ? entry.ControllerId : entry.OwnerId;
        if (controller is not (1 or 2) || entry.ModePicks?.Count > 0) return default;
        int p1 = 0, p2 = 0;
        foreach (var action in actions)
        {
            if (action?.Verb != ActionVerb.Discard || action.Optional || action.PauseForConfirm || action.ThenDependent ||
                action.RequireActualSacrifice || !string.IsNullOrEmpty(action.RequirePredicate) ||
                !string.IsNullOrEmpty(action.PerTargetValueExpr) || action.Args?.Contains("可以不弃") == true) continue;
            string amount = action.Args?.ElementAtOrDefault(0);
            int count = amount switch
            {
                "全部" => int.MaxValue,
                null => 1,
                _ => Script.IO.WebSafeText.TryParseInt(amount, out int parsed) ? System.Math.Max(1, parsed) : 0,
            };
            string side = action.Args?.ElementAtOrDefault(1);
            int seat = side switch { "对手" => 3 - controller, "目标玩家" => entry.TargetPlayerId, _ => controller };
            if (seat == 1 || side is "双方" or "每位玩家") p1 = System.Math.Max(p1, count);
            if (seat == 2 || side is "双方" or "每位玩家") p2 = System.Math.Max(p2, count);
        }
        return (p1, p2);
    }

    private static StackImpact ReadImpact(EffectAction[] actions)
    {
        StackImpact impact = StackImpact.None;
        foreach (var action in actions)
        {
            if (action == null) continue;
            if (action.Verb == ActionVerb.DealDamage
                && action.Args?.Any(arg => arg is "自身" or "结附宿主" or "目标玩家自选其角色") != true)
                impact |= action.Args?.Any(arg => arg is "创伤" or "不可防止") == true ? StackImpact.Removal : StackImpact.Damage;
            if (action.Verb is ActionVerb.Destroy or ActionVerb.Bounce or ActionVerb.Seal
                or ActionVerb.Latent)
                impact |= StackImpact.Removal;
            if (action.Verb == ActionVerb.PreventDamage) impact |= StackImpact.Shield;
        }
        return impact;
    }

    private static (int? Damage, int Trauma, int Unpreventable) ReadFixedHit(StackEntry entry, EffectAction[] actions)
    {
        if (entry.Targets?.Count != 1 || string.IsNullOrEmpty(entry.Targets[0]?.CardUid) ||
            entry.ModePicks?.Count > 0) return default;
        var spec = entry.EffectDataEffect?.TargetFor(entry.ModeIndex) ?? entry.StackEffect?.EffectDataRef?.TargetFor(entry.ModeIndex);
        if (spec?.MassMode == MassMode.AllInArea) return default;
        if (actions.Any(action => action?.Verb is ActionVerb.Destroy or ActionVerb.Bounce or ActionVerb.Seal or ActionVerb.Latent))
            return default;
        int? damage = null;
        int trauma = 0, unpreventable = 0;
        foreach (var action in actions)
        {
            if (action?.Verb != ActionVerb.DealDamage) continue;
            if (action.Optional || action.ThenDependent || action.MassInArea || action.TargetSlot > 0 ||
                !string.IsNullOrEmpty(action.RequirePredicate) || !string.IsNullOrEmpty(action.PerTargetValueExpr) ||
                action.Args?.Any(arg => arg is "自身" or "结附宿主" or "目标玩家自选其角色" or "本地区所有角色") == true) return default;
            if (!Script.IO.WebSafeText.TryParseInt(action.Args?.FirstOrDefault(), out int amount) || amount < 0) return default;
            damage ??= 0;
            if (action.Args.Contains("创伤")) trauma += amount;
            else if (action.Args.Contains("不可防止")) unpreventable += amount;
            else damage += amount;
        }
        return (damage, trauma, unpreventable);
    }

    /// <summary>
    /// 【2026-11】取堆叠条目对应的**地区卡实例**——用于堆叠区显示地区卡面/卡文。
    ///  · `Kind=AreaWon`（赢取动作本身）：按 `WonAreaUid` 查（该条目没有 SourceCard）；
    ///  · `AreaWinTrigger`（地区卡自身的赢取触发）：来源实例就是地区卡。
    /// 返回 null＝不是地区卡来源（玩家卡/秘社卡/无来源），调用方按旧逻辑处理。
    /// </summary>
    private CardInstance AreaSourceOf(StackEntry e)
    {
        if (e == null) return null;
        if (e.Kind == ResolveKind.AreaWon && !string.IsNullOrEmpty(e.WonAreaUid))
        {
            var won = _cardManager?.GetInstance(e.WonAreaUid);
            if (won?.AreaTemplate != null) return won;
        }
        var src = e.StackEffect?.Source ?? e.SourceCard;
        return src?.AreaTemplate != null ? src : null;
    }

    /// <summary>
    /// 【2026-11·堆叠区精确卡文】效果型条目要显示的真实卡文。
    /// **口径唯一真源在 `EffectDisplayText.CardText`**（触发排序窗共用同一函数，两窗不得各写一套）：
    /// `Modes[ModeIndex].CardText` → `EffectData.CardText` → 来源卡整段卡文（去 FAQ）→ 空（客户端回退 `EffectText`）。
    /// </summary>
    internal static string BuildEffectCardText(StackEntry e)
    {
        if (e.OrderedActivationModes != null)
        {
            var choices = new System.Collections.Generic.List<string>();
            foreach (var mode in e.OrderedActivationModes) choices.Add(mode.CardText);
            return choices.Count == 0 ? "未选择任何一项。" : string.Join("\n", choices);
        }
        // 【NP02-E·2026-11-21】多模式条目：显示**实际选中的两项**（`ModeIndex=-1` 会回退成整段卡文，看不出选了什么）。
        if (e.ModePicks != null && e.ModePicks.Count > 0)
        {
            var src = e.StackEffect?.Source ?? e.SourceCard;
            var data = e.EffectDataEffect
                       ?? (src?.PlayerTemplate is Script.Data.Cards.PlayerCardData pcd
                           ? Script.Manager.MultiTargetSlots.FindModeEffect(pcd, Script.Data.Effects.EffectTiming.OnSorceryCast)
                           : null);
            string picked = Script.Data.Effects.EffectDisplayText.CardTextForPicks(data, e.ModePicks, src);
            if (!string.IsNullOrEmpty(picked)) return picked;
        }
        return Script.Data.Effects.EffectDisplayText.CardText(
            e.EffectDataEffect, e.ModeIndex, e.StackEffect?.Source ?? e.SourceCard);
    }

    /// <summary>堆叠目标引用 → 纯数据投影（供客户端绘制"条目 → 目标"箭头）。</summary>
    private static System.Collections.Generic.List<Script.Net.StackTargetSnap> StackTargetsToSnap(
        System.Collections.Generic.List<Script.Game.Entities.StackTargetRef> targets)
    {
        var list = new System.Collections.Generic.List<Script.Net.StackTargetSnap>(targets?.Count ?? 0);
        if (targets == null) return list;
        foreach (var t in targets)
        {
            if (t == null) continue;
            list.Add(new Script.Net.StackTargetSnap
            {
                Kind = (int)t.Kind,
                CardUid = t.CardUid,
                AreaSlotId = t.AreaSlotId,
                AreaUid = t.AreaUid,
                PlayerId = t.PlayerId,
                Seat = t.Seat,
            });
        }
        return list;
    }
}
