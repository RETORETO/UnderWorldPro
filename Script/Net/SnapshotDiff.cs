using System.Collections.Generic;

namespace Script.Net
{
    /// <summary>
    /// 【C/S 化 P3·模块B】快照差异引擎：对比前后两个 GameSnapshot，产出增量 RenderCommand 列表。
    ///
    /// 这是"客户端消费快照而非本地 Model"的核心算法：
    /// 服务端权威模式下，服务端把全量快照经网络下发；客户端用本引擎对比"上次渲染的快照"与
    /// "新到的快照"，得到最小增量指令集，再交给渲染层
    /// （**实际消费者**：`SnapshotApplicationQueue`（同帧合并/延后应用）＋
    /// `ArenaOl.ApplySnapshot → SnapshotDiff.Diff → RouteRenderCommands`；早先注释里的
    /// `SnapshotRenderDriver`/`ISnapshotView` 已随旧渲染管线删除）
    /// 增量刷新 UI，避免全量重建。
    ///
    /// 纯函数、纯托管、无状态：输入两个快照，输出指令列表。可序列化、可单测，Headless / 独立
    /// 客户端进程均可复用，不依赖 Godot 或具体 UI。
    /// </summary>
    public static class SnapshotDiff
    {
        /// <summary>对比前快照 prev 与后快照 next，产出增量指令。prev 传 null 视为"空初始态"（全部为 Add）。</summary>
        public static List<RenderCommand> Diff(GameSnapshot prev, GameSnapshot next)
            => Diff(prev, next, new Dictionary<string, ZoneCardRef>(prev?.Zones?.Count ?? 0),
                new HashSet<string>(next?.Zones?.Count ?? 0));

        // Each arena owns its buffers. No snapshot references survive the comparison.
        internal sealed class Workspace
        {
            private readonly Dictionary<string, ZoneCardRef> _previous = new();
            private readonly HashSet<string> _current = new();

            internal List<RenderCommand> Compare(GameSnapshot prev, GameSnapshot next)
            {
                try { return Diff(prev, next, _previous, _current); }
                finally
                {
                    _previous.Clear();
                    _current.Clear();
                }
            }
        }

        private static List<RenderCommand> Diff(GameSnapshot prev, GameSnapshot next,
            Dictionary<string, ZoneCardRef> prevByUid, HashSet<string> currentUids)
        {
            var cmds = new List<RenderCommand>();
            if (next == null) return cmds;

            // ---------- 卡牌：按 UID 求差集（增/删/移动/属性更新） ----------
            if (prev != null)
                foreach (var c in prev.Zones) prevByUid[c.Uid] = c;

            // 新增卡
            foreach (var c in next.Zones)
            {
                if (prev != null) currentUids.Add(c.Uid);
                if (!prevByUid.ContainsKey(c.Uid))
                    cmds.Add(BuildCard(RenderCommand.CmdKind.AddCard, c));
            }

            // 移除卡
            if (prev != null)
                foreach (var c in prev.Zones)
                    if (!currentUids.Contains(c.Uid))
                        cmds.Add(new CardRenderCommand { Kind = RenderCommand.CmdKind.RemoveCard, Uid = c.Uid });

            // 同 UID 存在：比较位置/属性
            foreach (var c in next.Zones)
            {
                if (!prevByUid.TryGetValue(c.Uid, out var p)) continue; // 已是新增
                if (Moved(p, c))
                    cmds.Add(BuildCard(RenderCommand.CmdKind.MoveCard, c));
                else if (Changed(p, c))
                    cmds.Add(BuildCard(RenderCommand.CmdKind.UpdateCard, c));
            }

            // ---------- 堆叠：按条目内容逐条比对（新增=Push，减少=Pop） ----------
            var nextStack = next.Stack ?? new List<StackEntrySnap>();
            var prevStack = prev?.Stack ?? new List<StackEntrySnap>();
            if (nextStack.Count > prevStack.Count)
            {
                // 简单近似：尾部新增条目视为 Push（堆叠后进先出，新条目总是压顶）
                for (int i = prevStack.Count; i < nextStack.Count; i++)
                    cmds.Add(BuildStack(RenderCommand.CmdKind.StackPush, nextStack[i]));
            }
            else if (nextStack.Count < prevStack.Count)
            {
                for (int i = 0; i < prevStack.Count - nextStack.Count; i++)
                    cmds.Add(new StackRenderCommand { Kind = RenderCommand.CmdKind.StackPop });
            }

            // ---------- 玩家级状态 ----------
            if (next.Players != null)
                foreach (var np in next.Players)
                {
                    PlayerSnapshot pp = null;
                    if (prev?.Players != null)
                        pp = prev.Players.Find(x => x.PlayerId == np.PlayerId);
                    if (pp == null || pp.AvailableMana != np.AvailableMana || pp.StorybookCount != np.StorybookCount || pp.IsGameOver != np.IsGameOver)
                        cmds.Add(new PlayerRenderCommand
                        {
                            Kind = RenderCommand.CmdKind.PlayerUpdate,
                            PlayerId = np.PlayerId,
                            AvailableMana = np.AvailableMana,
                            StorybookCount = np.StorybookCount,
                            IsGameOver = np.IsGameOver,
                        });
                }

            // ---------- 回合/优先权/阶段 ----------
            if (prev == null
                || prev.TurnCount != next.TurnCount
                || prev.FirstPlayerId != next.FirstPlayerId
                || prev.PriorityPlayerId != next.PriorityPlayerId
                || prev.CurrentPhase != next.CurrentPhase)
            {
                cmds.Add(new PhaseRenderCommand
                {
                    Kind = RenderCommand.CmdKind.PhaseChange,
                    TurnCount = next.TurnCount,
                    FirstPlayerId = next.FirstPlayerId,
                    PriorityPlayerId = next.PriorityPlayerId,
                    CurrentPhase = next.CurrentPhase,
                });
            }

            return cmds;
        }

        private static bool Moved(ZoneCardRef p, ZoneCardRef n)
            => p.Zone != n.Zone || p.ZoneOwnerId != n.ZoneOwnerId || p.ZoneDetailId != n.ZoneDetailId;

        /// <summary>
        /// 同 UID 的卡"卡面显示值"是否变了 ⇒ 产出 <see cref="RenderCommand.CmdKind.UpdateCard"/>。
        ///
        /// 🔴 【FIX02·2026-11-14 用户实测"XQ021 选完指示物类别后 UI 没刷新"】**指示物必须在这里比**。
        /// 中断链条（已逐层取证，不是"缺刷新通知"，也不是"delta 不含 Counters"）：
        ///  · 服务端 `CardManager.AddCounter` 之后 `Counters` 变了，`SnapshotDelta` 的 FNV 指纹
        ///    从来就含 `MixIntMap(c.Counters)` ⇒ 该卡**确实**作为"变了的卡"下发给客户端；
        ///  · 客户端 `RebuildFromRef` 也**确实**全量覆盖了 `Counters`（模型/快照/实例三层都是对的）；
        ///  · 但本方法不比 `Counters` ⇒ "只多了一个指示物"的那份快照产出 **0 条指令**；
        ///  · `ArenaOl` 消费快照时有一条零变化捷径（`cmds.Count == 0 && !animate && …` ⇒
        ///    只 `ApplySnapshotChrome`、**卡片层整层不重建**）⇒ 卡面右下角角标停在旧值，
        ///    要等下一次出牌（顺带改了横置/伤害等已进本方法的字段）才补上。
        /// 与 `Damage`/`Trauma`/`CurrentStrength` 等**同属"只改卡面角标文字"**的字段同一口径：
        /// 它们早就在本方法里，指示物是同一类漏项。反过来**不要**塞进 `CardVisualChange.Changed`——
        /// 那里决定"要不要抓换区起点播位移动画"，指示物数量变化不引起任何位移。
        /// </summary>
        private static bool Changed(ZoneCardRef p, ZoneCardRef n)
            => p.IsCovert != n.IsCovert || p.IsTapped != n.IsTapped
            // 【闪烁·2026-11-22】`Flicker`（潜伏→立刻现身）净朝向不变 ⇒ 上面那条判不出来。
            // 不认这一行，整份快照 `cmds` 为空 ⇒ `ArenaOl` 走"零变化捷径"卡片层不重建、
            // `BeginFlicker` 也没人调 ⇒ 玩家看到"闪烁什么都没发生"。
            || p.FaceFlipCount != n.FaceFlipCount
            || p.IsAttached != n.IsAttached || p.IsSealed != n.IsSealed
            || p.Damage != n.Damage || p.Trauma != n.Trauma
            || p.CurrentInvestigation != n.CurrentInvestigation
            || p.CurrentStrength != n.CurrentStrength
            || p.CurrentPower != n.CurrentPower || p.CurrentDefense != n.CurrentDefense
            // 比较把未创建的集合视为空，不要为每张未变化的卡创建空列表和字典。
            || !SameDomains(p._magicDomains.Existing, n._magicDomains.Existing)
            || !SameCounters(p._counters.Existing, n._counters.Existing);

        private static bool SameDomains(List<Script.Enums.MagicDomain> a, List<Script.Enums.MagicDomain> b)
        {
            if ((a?.Count ?? 0) != (b?.Count ?? 0)) return false;
            if (a != null)
                for (int i = 0; i < a.Count; i++)
                    if (a[i] != b[i]) return false;
            return true;
        }

        /// <summary>
        /// 指示物表是否相同（**与枚举顺序无关**：底层是 `Dictionary`，顺序随增删历史漂移，
        /// 逐序比较会让内容没变的快照也白重画一张卡）。
        /// 只比**数量 &gt; 0** 的条目：与 UI 口径一致（`CardBadges.BuildCounterTexts` 跳过 ≤0 的条目），
        /// 且"从 2 减到 0"仍会被判成变了（正条目集合不同），移除指示物能照常刷新。
        /// </summary>
        private static bool SameCounters(Dictionary<string, int> a, Dictionary<string, int> b)
        {
            int na = 0, nb = 0;
            if (a != null) foreach (var kv in a) if (kv.Value > 0 && !string.IsNullOrEmpty(kv.Key)) na++;
            if (b != null) foreach (var kv in b) if (kv.Value > 0 && !string.IsNullOrEmpty(kv.Key)) nb++;
            if (na != nb) return false;
            if (na == 0) return true;
            foreach (var kv in a)
            {
                if (kv.Value <= 0 || string.IsNullOrEmpty(kv.Key)) continue;
                if (b == null || !b.TryGetValue(kv.Key, out var v) || v != kv.Value) return false;
            }
            return true;
        }

        private static CardRenderCommand BuildCard(RenderCommand.CmdKind kind, ZoneCardRef c) => new CardRenderCommand
        {
            Kind = kind,
            Uid = c.Uid,
            Zone = c.Zone,
            ZoneOwnerId = c.ZoneOwnerId,
            ZoneDetailId = c.ZoneDetailId,
            ControllerId = c.ControllerId,
            IsCovert = c.IsCovert,
            IsTapped = c.IsTapped,
            IsAttached = c.IsAttached,
            IsSealed = c.IsSealed,
            Damage = c.Damage,
            Trauma = c.Trauma,
            CurrentInvestigation = c.CurrentInvestigation,
            CurrentStrength = c.CurrentStrength,
            CurrentPower = c.CurrentPower,
            // 【2026-09·JC051】卡面显示势力（与 ZoneManager 同口径；diff 路径也必须填，否则客户端还原成 0）
            CurrentDefense = c.CurrentDefense,
            MagicDomains = c.MagicDomains,
        };

        private static StackRenderCommand BuildStack(RenderCommand.CmdKind kind, StackEntrySnap s) => new StackRenderCommand
        {
            Kind = kind,
            OwnerId = s.OwnerId,
            SourceUid = s.SourceUid,
            EffectText = s.EffectText,
            EffectCardText = s.EffectCardText,
        };
    }
}
