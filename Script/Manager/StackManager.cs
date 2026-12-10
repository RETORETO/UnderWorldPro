using Godot;
using Script.Data.Effects;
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

    // ─────────────────────────────────────────────────────────────
    // 【D16 统一收口】目标版本号登记
    // 目的：任何取目标效果经 Push 入栈时，自动把目标卡当前 VersionId 记入 entry.TargetVersionId，
    // 供结算时 D16 版本号比对（目标翻面/移动/夺控/子类别变更均 BumpVersion → 版本号不一致即判丢失）。
    // 此前只有 TurnManager.CaptureTargetSnapshot（触发/出牌入栈）会登记，激活能力入栈
    // （EffectEngine.Instance.PushActivationToStack）绕过它导致漏记；统一收口到 Push 后所有入栈路径都不可能漏。
    // 依赖：CardManager 引用（运行时由 GameInitializer 注入；无注入的单测跳过登记，不影响行为）。
    // ─────────────────────────────────────────────────────────────
    private CardManager _cardManager;
    /// <summary>注入卡牌管理器，供 Push 时自动登记目标版本号（D16 统一收口）。</summary>
    public void SetCardManager(CardManager cm) => _cardManager = cm;

    // ─────────────────────────────────────────────────────────────
    // 【D-1 防御性熔断】堆叠累计计数器
    // 目的：防止效果互相触发导致无限递归（如 A 死亡触发 B、B 又致 A 死亡）。
    // 语义：统计"本次堆叠序列"累计压入的条目数，而非当前堆叠深度——
    //       递归爆炸时条目会边压边结算，深度可能始终很浅，只有累计值能反映失控。
    // 归零：堆叠清空时（ResolveTop 结算至空 / Clear），一个完整序列结束即重置。
    // 现状：正常对局远达不到 20，触发即视为逻辑缺陷，仅作防御，不做常规流程依赖。
    // ─────────────────────────────────────────────────────────────

    /// <summary>单次堆叠序列的累计压入上限，达到即熔断。</summary>
    public const int MaxStackSequence = 20;

    private int _sequenceCount = 0;

    /// <summary>本次堆叠序列累计压入的条目数（堆叠清空时归零）。</summary>
    public int SequenceCount => _sequenceCount;

    /// <summary>
    /// 是否已熔断。为 true 时禁止：任何效果触发、打出新卡、激活新效果。
    /// 调用方应在入栈/出牌/激活前检查此标志。
    /// </summary>
    public bool IsCircuitBroken => _sequenceCount >= MaxStackSequence;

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
    /// 同时重置熔断序列计数（一个完整序列结束），并广播 OnStackChanged 让 UI 刷新。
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
        _sequenceCount = 0;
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
    //  · `_resolving` 不进 `_stack` ⇒ `IsEmpty`/`Top`/`Entries`/`RemoveWhere`/熔断计数**全部不变**；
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
    /// 已熔断（累计达 MaxStackSequence）时拒绝压入并返回 false。
    /// </summary>
    public bool Push(StackEntry entry)
    {
        if (entry == null) return false;

        // D-1 熔断：达到上限后拒绝一切新条目，避免递归失控
        if (IsCircuitBroken)
        {
            GD.PrintErr($"⛔ [Stack] 已熔断（累计 {_sequenceCount}/{MaxStackSequence}），拒绝压入: {entry.EffectText}");
            return false;
        }

        _stack.Add(entry);   // 末尾为顶
        _sequenceCount++;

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


        if (_sequenceCount >= MaxStackSequence)
            GD.PrintErr($"⛔ [Stack] 累计压入达上限 {MaxStackSequence}，触发熔断：后续禁止触发效果／打出卡牌／激活能力，直至堆叠清空");
        else if (_sequenceCount >= MaxStackSequence - 5)
            GD.PrintErr($"⚠️ [Stack] 累计压入 {_sequenceCount}/{MaxStackSequence}，接近熔断阈值（疑似效果递归）");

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
        if (removed.Count > 0) OnStackChanged?.Invoke();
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

        // 堆叠清空 = 本次序列结束，计数归零
        if (_stack.Count == 0) ResetSequence("堆叠结算至空");

        OnStackChanged?.Invoke();
        return top;
    }

    /// <summary>清空堆叠（如阶段结束）</summary>
    public void Clear()
    {
        _stack.Clear();
        _resolving = null;   // 【XQ044】清空堆叠＝这一批不再展示
        ResetSequence("堆叠清空");
        OnStackChanged?.Invoke();
    }

    /// <summary>累计计数归零（堆叠清空时调用）。</summary>
    private void ResetSequence(string reason)
    {
        if (_sequenceCount == 0) return;
        GD.Print($"[Stack] 累计计数归零（{reason}，原值 {_sequenceCount}）");
        _sequenceCount = 0;
    }

    /// <summary>占位兼容旧调用</summary>

    public void PassPriority(int playerId) => GD.Print($"玩家{playerId}让过");

    // ==================== C/S 化·第二批：客户端投影堆叠恢复 ====================
    /// <summary>
    /// 从服务端堆叠快照重建客户端投影的堆叠（仅联网投影/重连调用，对单机零影响）。
    /// 按 SourceUid 从 CardManager 解析卡片型条目的 SourceCard；效果型仅保留 EffectText。
    /// 重建不触发 OnStackChanged（纯数据覆盖，避免投影刷新反向驱动 UI）。
    /// </summary>
    public void ApplySnapshot(System.Collections.Generic.List<Script.Net.StackEntrySnap> entries)
    {
        _stack.Clear();
        // 【XQ044】服务端快照里"结算中"的那条已经**包含在 entries 末尾**（见 `ToSnapshot`），
        // 客户端投影把它当普通条目重建即可 ⇒ 本地这个展示槽位必须清掉，否则会重复显示。
        _resolving = null;
        _sequenceCount = 0;
        if (entries != null)
        {
            foreach (var s in entries)
            {
                if (s == null) continue;
                var entry = new Script.Game.Entities.StackEntry(s.OwnerId, s.EffectText ?? "");
                entry.IsCard = s.IsCard;
                entry.NonResponsiveCoreEntry = s.NonResponsiveCoreEntry;
                entry.Kind = (Script.Game.Entities.ResolveKind)s.Kind;
                entry.ControllerId = s.ControllerId > 0 ? s.ControllerId : s.OwnerId;
                entry.WonAreaUid = s.WonAreaUid;
                if (!string.IsNullOrEmpty(s.SourceUid) && _cardManager != null)
                    entry.SourceCard = _cardManager.GetInstance(s.SourceUid);
                entry.SourceCardUid = s.SourceUid;
                // 【2026-11-30·秘密计划堆叠脱敏】对手侧条目牌面隐藏 ⇒ UI 画卡背（来源卡实例是占位，无模板）。
                entry.FaceDown = s.FaceDown;
                // 【2026-11·堆叠区精确卡文】服务端算好的真实卡文（空＝客户端回退 EffectText）
                entry.EffectCardText = s.EffectCardText;
                // 目标引用（箭头绘制用）：按快照重建 StackTargetRef 列表
                entry.Targets = new System.Collections.Generic.List<Script.Game.Entities.StackTargetRef>();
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
                else _stack.Add(entry);
            }
        }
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
        var list = new System.Collections.Generic.List<Script.Net.StackEntrySnap>();
        foreach (var e in _stack)
        {
            var snap = BuildSnap(e);
            if (snap != null) list.Add(snap);
        }
        // 【XQ044】结算中条目：仅展示，`Resolving` 标记让客户端把它放进展示槽位而非待结算表。
        if (_resolving != null)
        {
            var snap = BuildSnap(_resolving);
            if (snap != null)
            {
                snap.Resolving = true;
                list.Add(snap);
            }
        }
        return list;
    }

    /// <summary>单条堆叠条目 → 纯数据快照（`null`＝空条目，跳过）。</summary>
    private Script.Net.StackEntrySnap BuildSnap(StackEntry e)
    {
        if (e == null) return null;
        // 【2026-11·赢取触发卡图】地区卡来源（AreaWon 条目 / AreaWinTrigger 触发）：
        // 客户端要用横版 AreaCardUI 显示，故单独标记 + 下发卡表里的精确卡图路径。
        var areaSrc = AreaSourceOf(e);
        bool hideCovertShieldFace = Script.Manager.TriggerRegistry.KeepsCovertShieldSourceFaceHidden(e);
        var actions = ReadActions(e).ToArray();
        var pending = hideCovertShieldFace || e.PlayFaceDown ? default : ReadPendingDraws(e, actions);
        var fixedHit = hideCovertShieldFace || e.PlayFaceDown ? default : ReadFixedHit(e, actions);
        var discard = hideCovertShieldFace || e.PlayFaceDown ? default : ReadPendingDiscard(e, actions);
        return new Script.Net.StackEntrySnap
        {
            OwnerId = e.OwnerId,
            SourceUid = e.SourceCardUid,
            EffectText = e.EffectText,
            EffectId = hideCovertShieldFace || e.PlayFaceDown ? null : e.EffectDataEffect?.EffectId ?? e.StackEffect?.EffectDataRef?.EffectId,
            SelectedModeIndex = !hideCovertShieldFace && !e.PlayFaceDown && e.ModeIndex >= 0 ? e.ModeIndex : null,
            Impact = hideCovertShieldFace ? StackImpact.None : ReadImpact(actions),
            FixedTargetDamage = fixedHit.Damage,
            P1PendingDiscard = discard.P1,
            P2PendingDiscard = discard.P2,
            FixedTargetTrauma = fixedHit.Trauma,
            FixedTargetUnpreventableDamage = fixedHit.Unpreventable,
            P1PendingDraw = pending.P1Draw,
            P2PendingDraw = pending.P2Draw,
            P1PendingTake = pending.P1Take,
            P2PendingTake = pending.P2Take,
            // 【2026-11·堆叠区精确卡文】分支 → 单条 → 来源卡整段 → 空（客户端回退 EffectText）
            EffectCardText = BuildEffectCardText(e),
            IsCard = e.IsCard,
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
            Targets = StackTargetsToSnap(e.Targets),
        };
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

    private static (int P1Draw, int P2Draw, int P1Take, int P2Take) ReadPendingDraws(StackEntry entry,
        IEnumerable<EffectAction> actions)
    {
        var budget = (P1Draw: 0, P2Draw: 0, P1Take: 0, P2Take: 0);
        int controller = entry.ControllerId > 0 ? entry.ControllerId : entry.OwnerId;
        if (controller is not (1 or 2)) return budget;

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
                continue;
            }
            if (seat == 1 || side is "双方" or "每位玩家") budget.P1Draw += count;
            if (seat == 2 || side is "双方" or "每位玩家") budget.P2Draw += count;
        }
        return budget;
    }

    private static (int P1, int P2) ReadPendingDiscard(StackEntry entry, IEnumerable<EffectAction> actions)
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

    private static StackImpact ReadImpact(IEnumerable<EffectAction> actions)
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

    private static (int? Damage, int Trauma, int Unpreventable) ReadFixedHit(StackEntry entry, IEnumerable<EffectAction> actions)
    {
        if (entry.Targets?.Count != 1 || string.IsNullOrEmpty(entry.Targets[0]?.CardUid) ||
            entry.ModePicks?.Count > 0) return default;
        var spec = entry.EffectDataEffect?.TargetFor(entry.ModeIndex) ?? entry.StackEffect?.EffectDataRef?.TargetFor(entry.ModeIndex);
        if (spec?.MassMode == MassMode.AllInArea) return default;
        if (actions.Any(action => action?.Verb is ActionVerb.Destroy or ActionVerb.Bounce or ActionVerb.Seal or ActionVerb.Latent))
            return default;
        int? damage = null;
        int trauma = 0, unpreventable = 0;
        foreach (var action in actions.Where(a => a?.Verb == ActionVerb.DealDamage))
        {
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
        var list = new System.Collections.Generic.List<Script.Net.StackTargetSnap>();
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
