using System.Collections.Generic;
using System.Linq;
using Script.Enums;
using Script.Manager;

namespace Script.Net
{
    /// <summary>
    /// 【Phase B·信息隔离】按"观看者玩家"过滤整局快照：隐藏信息（对手手牌、双方牌库、地区牌堆）只下发
    /// **占位引用**，客户端据此建立只承载数量的占位实例（只画卡背），从而：
    ///   - 阻断"客户端可见对手手牌/牌库/牌堆内容"的信息泄露；
    ///   - 保持既有投影链路的"数量/顺序"语义不变（占位引用与真实引用一一对应，桶内计数一致），
    ///     使 UI（手牌卡背数量、牌库剩余数、地区牌堆数量）无需额外字段即可正确显示。
    ///
    /// 设计要点：
    ///   - **纯函数**：不修改传入的快照（服务端侧仍持有完整真相，供自省/重连使用）；
    ///   - **viewerPlayerId &lt;= 0 表示"不过滤"**（服务端内部/测试/调试取完整快照）；
    ///   - 隐藏判定：`Hand`/`Deck` 区且 `ZoneOwnerId != viewer`；`WorldDeckCards`（地区牌堆）对所有人隐藏。
    ///   - 公开区（争夺区/附属/封印/墓地/资产/分数/秘社/堆叠/地区注册表/势力标记）原样下发。
    /// </summary>
    public static class SnapshotFilter
    {
        /// <summary>占位引用的 UID 前缀（不含任何真实卡牌身份信息）。</summary>
        public const string HiddenUidPrefix = "hidden_";

        /// <summary>该区域是否属于"按玩家隐藏"的区域（仅手牌：自己可见、对手不可见）。</summary>
        public static bool IsPlayerOwnedHiddenZone(CardZone zone)
            => zone == CardZone.Hand;

        /// <summary>某条引用对观看者是否应隐藏。</summary>
        public static bool IsHiddenFor(ZoneCardRef r, int viewerPlayerId)
        {
            if (r == null) return false;
            if (viewerPlayerId <= 0) return false;          // 不过滤
            if (r.IsHidden) return true;                     // 已是占位
            // 【秘密计划·2026-11-09 用户口径⑤ / 2026-11-10 口径变更后的分工】
            // 背面朝上的计划：**对手拿不到牌面数据**（只画卡背）；**控制者仍拿完整数据**。
            //
            // 🔴 这不是"泄露"：用户 2026-11-10 口径是「秘密态对双方常态都不可见，但**控制者鼠标悬浮
            // 可以看到正面**」。控制者要悬浮看得见正面，客户端就必须持有模板/卡图数据 ⇒ 本层
            // **必须**继续放行控制者。**"常态也不可见"是渲染层的职责**（`UI.CardFaceRule.IsFaceUpCore`
            // 对双方一律返回背面），不是数据层的。改本行会让控制者的悬浮预览变成一张空白卡。
            if (r.IsPlanFaceDown && r.ControllerId != viewerPlayerId && r.InspectionViewerId != viewerPlayerId) return true;
            // 牌库：对**双方**都不可见（单机也只看卡背与数量，从不暴露牌序）
            if (r.Zone == CardZone.Deck) return true;
            // 【P2】背面朝上封印卡（JC119「你的对手不能检视该牌」）：仅封印者本人可见牌面，
            // 其他人只收到占位（"这儿有一张封印牌"，不知是什么牌）。封印关系本身是公开信息，仍随占位下发。
            if (r.Zone == CardZone.SealedZone && r.IsSealedFaceDown && r.ControllerId != viewerPlayerId)
                return true;
            // 手牌：自己的可见、对手的隐藏
            return IsPlayerOwnedHiddenZone(r.Zone) && r.ZoneOwnerId != viewerPlayerId;
        }

        // 缓存仅包含公开编号的字符串，卡背对象和其中的集合仍由每份快照独占。
        [System.ThreadStatic] private static (int Zone, int Owner, int Number, string Uid)[] _hiddenIds;

        private static string HiddenId(int zone, int owner, int number)
        {
            var ids = _hiddenIds ??= new (int, int, int, string)[512];
            ref var item = ref ids[unchecked(number + owner * 131 + zone * 47) & (ids.Length - 1)];
            if (item.Uid != null && item.Zone == zone && item.Owner == owner && item.Number == number)
                return item.Uid;
            string uid = $"{HiddenUidPrefix}{Script.IO.WebSafeText.Int(zone)}_{Script.IO.WebSafeText.Int(owner)}_{Script.IO.WebSafeText.Int(number)}";
            item = (zone, owner, number, uid);
            return uid;
        }

        /// <summary>构造一条占位引用：保留"区域/归属/顺序"语义，抹掉一切卡牌身份与运行时状态。</summary>
        /// <param name="index">桶内序号（仅当来源没有 `StableId` 时兜底使用）。</param>
        public static ZoneCardRef MakeHiddenRef(ZoneCardRef src, int index)
        {
            // 占位 UID 稳定可复现，便于客户端跨快照复用同一占位实例。
            // 【Web 安全 · 2026-10-13】ZoneOwnerId 默认就是 **-1**，`(-1).ToString()` 要取
            // NumberFormatInfo.NegativeSign → ICU → Web 上直接 abort；改用 WebSafeText.Int。
            // 【2026-11-06·A2】序号优先用 `StableId`：它随卡走，**中间删一张不会让其余占位整体前移**。
            // 没有 `StableId`（旧服务端 / 手搓数据）才退回桶内序号，行为与改造前一致。
            int stable = src != null ? src.StableId : 0;
            // 【P2】封印卡的"封印在谁身上/哪个地区"是公开信息（否则客户端画不出卡背的挂载位置），
            // 只有牌面身份属于隐藏信息，故 SealedZone 的占位保留宿主/地区引用。
            // 【秘密计划】同理：结附在秘社上的位置是公开的，只有卡面身份隐藏 ⇒ AttachedZone 保留挂载引用。
            bool sealZone = src != null && src.Zone == CardZone.SealedZone;
            bool attachZone = src != null && src.Zone == CardZone.AttachedZone;
            return new ZoneCardRef
            {
                Uid = HiddenId(src == null ? 0 : (int)src.Zone, src?.ZoneOwnerId ?? -1, stable > 0 ? stable : index),
                StableId = stable,   // 【A2】占位也带：客户端据此把"隐藏区 → 公开区"接起来
                TemplateUid = null,
                Zone = src?.Zone ?? CardZone.Hand,
                ZoneOwnerId = src?.ZoneOwnerId ?? -1,
                ZoneDetailId = (sealZone || attachZone) ? src.ZoneDetailId : null,
                OwnerId = attachZone && src.IsPlanFaceDown ? src.OwnerId : src?.ZoneOwnerId ?? -1,
                ControllerId = attachZone && src.IsPlanFaceDown ? src.ControllerId : src?.ZoneOwnerId ?? -1,
                VersionId = attachZone && src.IsPlanFaceDown ? src.VersionId : 0,
                IsSeal = sealZone && (src?.IsSeal ?? false),
                IsSealedFaceDown = sealZone && (src?.IsSealedFaceDown ?? false),
                SealedByUid = sealZone ? src.SealedByUid : null,
                // 【秘密计划】挂载位置公开（否则对手视角里那张卡背会浮空）
                IsAttached = attachZone && (src?.IsAttached ?? false),
                AttachedToUid = attachZone ? src.AttachedToUid : null,
                IsPlanFaceDown = attachZone && (src?.IsPlanFaceDown ?? false),
                IsHidden = true,
            };
        }

        /// <summary>
        /// 为指定观看者过滤快照：隐藏区替换为占位引用，其余字段按引用复用（不改动原快照）。
        /// </summary>
        /// <param name="view">【P2】服务端为该观看者算好的合法性投影（见 `LegalityProjection`）；
        /// null = 不附带（旧服务端/测试路径），客户端将退回调用同一份规则函数本地判定。</param>
        public static GameSnapshot ForPlayer(GameSnapshot full, int viewerPlayerId, GameViewSnap view = null)
            => Project(full, viewerPlayerId, view, false);

        // 本地传输在过滤时就复制可见卡。新建的遮蔽占位与世界牌库无需再次深拷贝。
        internal static GameSnapshot ForLocalPlayer(GameSnapshot full, int viewerPlayerId, GameViewSnap view = null)
        {
#if GODOT_WEB && !UWPRO_WEB_RELEASE
            using var filterAudit = new FrameAuditSpan("audit.filter");
#endif
            if (viewerPlayerId <= 0) return full?.CopyForLocal();
            var result = Project(full, viewerPlayerId, view, true);
            return result?.CopyWithOwnedProjection(result.Zones, result.WorldDeckCards, result.Stack, result.PublicHistory);
        }

        // Only for BuildPlayerProjectionSource and a newly built per-seat view.
        // Seat 1 takes copies. Seat 2 is the last reader of this disposable source
        // and may take its visible zone and stack rows. History remains server-owned.
        internal static GameSnapshot ForFreshLocalSeat(GameSnapshot full, int seat, GameViewSnap ownedView)
        {
            if (seat is not (1 or 2) || ownedView?.ViewerPlayerId != seat)
                return ForLocalPlayer(full, seat, ownedView);
#if GODOT_WEB && !UWPRO_WEB_RELEASE
            using var filterAudit = new FrameAuditSpan("audit.filter");
#endif
            var result = Project(full, seat, ownedView, true, transferRows: seat == 2);
            return result?.CopyWithOwnedProjection(result.Zones, result.WorldDeckCards, result.Stack,
                result.PublicHistory, ownsView: true);
        }

        private static GameSnapshot Project(GameSnapshot full, int viewerPlayerId, GameViewSnap view, bool copyVisible,
            bool transferRows = false)
        {
            if (full == null) return null;
            if (viewerPlayerId <= 0) return full;   // 不过滤（服务端自省/测试）

            // 【2026-11-30·秘密计划堆叠脱敏】先算"哪些堆叠条目的牌面对本观看者隐藏"，
            // 再让区域过滤与条目过滤**共用**同一张占位表（同一条目的两份载荷必须指向同一个占位 UID，
            // 否则客户端会把它当成两张卡，卡背节点每份快照重建一次）。
            HashSet<string> hiddenStackUids = null;
            if (full.Stack != null)
            {
                foreach (var s in full.Stack)
                {
                    if (!IsStackFaceDownFor(s, viewerPlayerId)) continue;
                    if (!string.IsNullOrEmpty(s.SourceUid)) (hiddenStackUids ??= new()).Add(s.SourceUid);
                }
            }
            var stackPlaceholders = hiddenStackUids == null ? null : new Dictionary<string, string>();
            // 🔴 顺序不可颠倒：Zones 先跑，把"原 UID → 占位 UID"填进表；Stack 条目再按表映射来源引用。
            var projection = view ?? full.View;
            bool ownProjection = projection?.ViewerPlayerId == viewerPlayerId;
            var zones = FilterZonesForViewer(full.Zones, viewerPlayerId, hiddenStackUids, stackPlaceholders,
                ownProjection ? projection.InspectableCovertUids : null,
                ownProjection ? projection.SealedPlayUids : null, copyVisible && !transferRows);
            var stack = FilterStackForViewer(full.Stack, viewerPlayerId, stackPlaceholders, copyVisible && !transferRows);
            var history = new List<PublicHistoryEvent>(full.PublicHistory?.Count ?? 0);
            if (full.PublicHistory != null)
                foreach (var ev in full.PublicHistory)
                {
                    var visible = ev?.ForViewer(viewerPlayerId);
                    if (visible != null)
                        history.Add(copyVisible && ReferenceEquals(visible, ev) ? visible.CopyForLocal() : visible);
                }

            var filtered = new GameSnapshot
            {
                ExportSeed = full.ExportSeed,
                Timeline = full.Timeline,
                UndoRequestedBy = full.UndoRequestedBy,
                UndoEnabled = full.UndoEnabled,
                CanUndo = full.CanUndo,
                UndoLimitReached = full.UndoLimitReached,
                TurnCount = full.TurnCount,
                GraveyardLocked = full.GraveyardLocked,
                OwnDeckSearchBlocked = full.OwnDeckSearchBlocked,
                ActionWindowLocked = full.ActionWindowLocked,
                FirstPlayerId = full.FirstPlayerId,
                PriorityPlayerId = full.PriorityPlayerId,
                PassedSeatsMask = full.PassedSeatsMask,
                CurrentPhase = full.CurrentPhase,
                CombatAreaNo = full.CombatAreaNo,
                NextContestHasNoAttributes = full.NextContestHasNoAttributes,
                Players = full.Players,
                Stack = stack,
                AreaMarks = full.AreaMarks,
                AreaCards = full.AreaCards,
                SkippedAreaContests = full.SkippedAreaContests,
                TaskAreaWins = full.TaskAreaWins,
                CoreAreaPlayers = full.CoreAreaPlayers,
                CoreRestMarks = full.CoreRestMarks,
                HeadquartersPlayers = full.HeadquartersPlayers,
                PendingInput = full.PendingInput is { } pending && pending.PlayerId != viewerPlayerId &&
                    (pending.SecretDuelScores?.Count > 0 || pending.MovingCardUid != null || pending.SealHostUid != null ||
                     pending.SearchPayload != null ||
                     pending.OptionSealedHostControllers?.Any(seat => seat > 0) == true) ? null : full.PendingInput,
                // 玩家视图不能经旧的随机流快照绕过种子导出权限。
                Random = full.ExportSeed.HasValue ? full.Random : null,
                CostMods = full.CostMods?.Where(mod => mod != null
                    && (string.IsNullOrEmpty(mod.AffectedCardUid) || mod.PlayerId == viewerPlayerId)).ToList(),
                Zones = zones,
                // 【2026-11-03·DQ011】公开展示事件流是**公开信息**（双方都该看到），原样下发、不做隐藏替换。
                // 漏带这一行会让客户端永远收不到"展示"，用户读作"赢取效果没有生效"。
                RevealLog = full.RevealLog ?? new List<RevealEventSnap>(),
                PublicHistoryMatchId = full.PublicHistoryMatchId,
                PublicHistory = history,
                PublicZoneMoves = full.PublicZoneMoves ?? new List<PublicZoneMoveSnap>(),
                DeckShuffleSeq = full.DeckShuffleSeq,
                CovertShuffles = full.CovertShuffles ?? new List<CovertShuffleSnap>(),
                DeckRepositions = full.DeckRepositions ?? new List<DeckRepositionSnap>(),
                // 【P2·合法性投影】服务端算好的候选集合随本查看者的快照下发（客户端只读不算）
                View = projection,
            };

            // 地区牌堆对双方都隐藏（只看数量）
            if (full.WorldDeckCards != null)
            {
                filtered.WorldDeckCards = new List<ZoneCardRef>(full.WorldDeckCards.Count);
                for (int i = 0; i < full.WorldDeckCards.Count; i++)
                    filtered.WorldDeckCards.Add(MakeHiddenRef(full.WorldDeckCards[i], i));
            }

            // 待分配的调查卡：只发给决策者本人
            FilterInvestigation(full, filtered, viewerPlayerId);

            // 【LC001 西比尔】"随时检视你自己的牌库顶"：只把**顶那一张**单独发给授权者，
            // 牌库其余条目仍是 hidden_ 占位（不泄露顺序、不改变信息隔离口径）
            FilterDeckTopPeek(full, filtered, viewerPlayerId);

            return filtered;
        }

        /// <summary>
        /// 【2026-11-30·秘密计划堆叠脱敏】这条堆叠条目的**牌面**是否要对观看者隐藏。
        ///
        /// 判据只有一条：本条以「秘密打出」入栈，且观看者既不是控制者也不是拥有者。
        /// （授权检视者与区域载荷里的 `IsPlanFaceDown` 判定保持同一套放行口径，见 `IsHiddenFor`。）
        /// </summary>
        public static bool IsStackFaceDownFor(StackEntrySnap s, int viewerPlayerId)
        {
            if (s == null || viewerPlayerId <= 0) return false;
            if (!s.PlayFaceDown) return false;
            return s.ControllerId != viewerPlayerId && s.OwnerId != viewerPlayerId;
        }

        /// <summary>
        /// 【2026-11-30·秘密计划堆叠脱敏】按观看者过滤**堆叠条目**：
        /// 需要隐藏的条目替换为一份"只有卡背"的投影——来源引用换成**不透明占位 UID**（与区域载荷一致），
        /// 模板 / 卡图路径 / 卡文 / 地区与秘社来源标记全部清空；保留归属、控制者、结算类型、
        /// 目标引用与"结算中"标记（落点与响应权是规则公开信息）。
        ///
        /// 🔴 必须**新建对象**：`full` 是服务端权威真相，另一个座位还要用它，就地改写会互相污染。
        /// </summary>
        public static List<StackEntrySnap> FilterStackForViewer(List<StackEntrySnap> src, int viewerPlayerId,
            IDictionary<string, string> placeholders) => FilterStackForViewer(src, viewerPlayerId, placeholders, false);

        private static List<StackEntrySnap> FilterStackForViewer(List<StackEntrySnap> src, int viewerPlayerId,
            IDictionary<string, string> placeholders, bool copyVisible)
        {
            if (src == null) return null;
            var result = new List<StackEntrySnap>(src.Count);
            foreach (var s in src)
            {
                if (s == null) { result.Add(null); continue; }
                if (!IsStackFaceDownFor(s, viewerPlayerId)) { result.Add(copyVisible ? s.CopyForLocal() : s); continue; }

                string placeholderUid = null;
                if (!string.IsNullOrEmpty(s.SourceUid) && placeholders != null)
                    placeholders.TryGetValue(s.SourceUid, out placeholderUid);
                // 兜底：区域载荷里没有这条（异常/旧服务端）时用同一套公式自算，保证跨快照稳定
                //（与 `MakeHiddenRef` 完全同构：`hidden_{zone}_{owner}_{stable}`，Stack 桶的 owner 恒为 -1）。
                if (string.IsNullOrEmpty(placeholderUid))
                    placeholderUid = $"{HiddenUidPrefix}{Script.IO.WebSafeText.Int((int)CardZone.Stack)}_"
                                     + $"{Script.IO.WebSafeText.Int(-1)}_"
                                     + $"{Script.IO.WebSafeText.Int(s.SourceStableId)}";

                result.Add(new StackEntrySnap(copyVisible ? s.Targets?.ConvertAll(static t => t?.CopyForLocal()) : s.Targets)
                {
                    OwnerId = s.OwnerId,
                    ControllerId = s.ControllerId,
                    Kind = s.Kind,
                    IsCard = s.IsCard,
                    NonResponsiveCoreEntry = s.NonResponsiveCoreEntry,
                    Resolving = s.Resolving,
                    WonAreaUid = s.WonAreaUid,
                    // 牌面身份全部抹掉
                    SourceUid = placeholderUid,
                    SourceStableId = s.SourceStableId,
                    SourceTemplateUid = null,
                    SourceIsCouncil = false,
                    SourceIsArea = false,
                    SourceArtPath = "",
                    EffectText = "",
                    EffectCardText = "",
                    // 保持公开的"这是秘密打出的一张牌"，并标记对本人隐藏
                    PlayFaceDown = true,
                    FaceDown = true,
                });
            }
            return result;
        }

        /// <summary>【LC001】授权者可以拿到**自己**牌库顶那张卡的引用（其余人恒为 null）。</summary>
        private static void FilterDeckTopPeek(GameSnapshot full, GameSnapshot view, int viewerPlayerId)
        {
            if (viewerPlayerId <= 0) return;
            if (full.DeckTopPeekPlayers == null || !full.DeckTopPeekPlayers.Contains(viewerPlayerId)) return;
            if (full.Zones == null) return;
            // 牌库桶的顺序＝自顶向下（`DeckManager` 取 `[0]` 作抽牌口）⇒ 第一条即牌库顶
            foreach (var r in full.Zones)
            {
                if (r == null || r.IsHidden) continue;
                if (r.Zone != CardZone.Deck || r.ZoneOwnerId != viewerPlayerId) continue;
                view.DeckTopReveal = r;
                return;
            }
        }

        /// <summary>待分配的调查卡只发给决策者本人（其他人收到空表，避免泄露对手牌库内容）。</summary>
        private static void FilterInvestigation(GameSnapshot full, GameSnapshot view, int viewerPlayerId)
        {
            if (full.InvestigationOwnerPlayerId == viewerPlayerId)
            {
                view.InvestigationCards = full.InvestigationCards;
                view.InvestigationOwnerPlayerId = full.InvestigationOwnerPlayerId;
            }
        }

        /// <summary>
        /// 按观看者过滤区域列表（`ForPlayer` 的唯一实现，公开以便测试走同一条生产路径）。
        ///
        /// 🔴 **占位序号必须是"区内序号"，不能用全表下标**（2026-11-05 修复）。
        /// 原先传的是 `i`（整份 `Zones` 列表里的下标），而 Zones 是"手牌1/牌库1/墓地1/…/手牌2/牌库2/…"
        /// 的固定拼接顺序 ⇒ **任何一个桶的条数变化（哪怕只是我方抽一张牌）都会让其后的所有占位 uid 整体漂移**：
        ///  · 客户端按 uid 建节点 ⇒ 对手手牌、场上封印占位会被判成"全新卡"，每份快照整批重建 → 闪一下；
        ///  · `CardMoveAnim` 的起点表按 uid 匹配 ⇒ 漂移后全部匹配不上，"没人动却全在跳"。
        /// 改成 `(区域, 归属, 宿主)` 三元组内的序号：桶内前缀稳定，只有末尾增删那几条会变。
        /// </summary>
        public static List<ZoneCardRef> FilterZonesForViewer(List<ZoneCardRef> src, int viewerPlayerId,
            ISet<string> extraHiddenStackUids = null, IDictionary<string, string> stackPlaceholders = null,
            IReadOnlyCollection<string> inspectableCovertUids = null,
            IReadOnlyCollection<string> playableSealUids = null, bool copyVisible = false)
        {
            var result = new List<ZoneCardRef>(src?.Count ?? 0);
            if (src == null) return result;

            // 仅旧数据缺少稳定编号时才需要桶内序号。混合输入仍从头计数。
            var seq = src.Exists(static c => c != null && c.StableId <= 0)
                ? new Dictionary<(CardZone, int, string), int>() : null;
            for (int i = 0; i < src.Count; i++)
            {
                var r = src[i];
                if (r == null) continue;
                if (r.Zone == CardZone.SealedZone && playableSealUids?.Contains(r.Uid) == true)
                {
                    result.Add(copyVisible ? r.CopyForLocal() : r);
                    continue;
                }
                if (viewerPlayerId > 0 && IsAreaCovert(r)
                    && r.OwnerId != viewerPlayerId && r.ControllerId != viewerPlayerId
                    && r.InspectionViewerId != viewerPlayerId && inspectableCovertUids?.Contains(r.Uid) != true)
                {
                    result.Add(ConcealCovertFace(r));
                    continue;
                }
                // 【2026-11-30·秘密计划堆叠脱敏】堆叠区里"秘密打出、尚未落位"的那张牌：
                // 卡本体仍公开在 `CardZone.Stack`（对手看得到"这里有一张卡背"），但牌面身份属于隐藏信息。
                bool extraHidden = extraHiddenStackUids != null
                                   && r.Zone == CardZone.Stack
                                   && !string.IsNullOrEmpty(r.Uid)
                                   && extraHiddenStackUids.Contains(r.Uid);
                if (!IsHiddenFor(r, viewerPlayerId) && !extraHidden) { result.Add(copyVisible ? r.CopyForLocal() : r); continue; }

                // 桶键：区域 + 归属 + 宿主（封印占位按宿主分开编号，否则两个宿主的封印卡会互相顶号）
                int n = 0;
                if (seq != null)
                {
                    var key = (r.Zone, r.ZoneOwnerId, r.ZoneDetailId ?? string.Empty);
                    seq.TryGetValue(key, out n);
                    seq[key] = n + 1;
                }
                var placeholder = MakeHiddenRef(r, n);
                result.Add(placeholder);
                // 同一条目在堆叠载荷里的来源引用必须指向这个占位（两份载荷同一个 UID ⇒ 卡背节点稳定）
                if (extraHidden && stackPlaceholders != null) stackPlaceholders[r.Uid] = placeholder.Uid;
            }
            return result;
        }

        internal static ChoiceRequest ProjectChoiceTargets(ChoiceRequest request, int viewer, CardManager cards)
        {
            if (request.RequestKind is not (ChoiceRequest.Kind.SelectTarget or ChoiceRequest.Kind.SelectZoneCard
                or ChoiceRequest.Kind.MultiTargetSlot or ChoiceRequest.Kind.ConfirmTargets or ChoiceRequest.Kind.FieldMultiPick
                or ChoiceRequest.Kind.SelectActivationCost or ChoiceRequest.Kind.CombatStrength)) return request;

            var concealed = request.OptionUids.Distinct().Select(cards.GetInstance)
                .Where(card => CardManager.IsCovertOnFieldForPaidReveal(card)
                    && !CovertInspectRule.CanViewerSeeCardFace(card, viewer, cards))
                .ToDictionary(card => card.UID, card => card.PlayerTemplate?.CardName ?? card.EffectiveCardName);
            if (concealed.Count == 0) return request;

            var refs = request.OptionCardRefs.Select(card => concealed.ContainsKey(card.Uid)
                ? ConcealCovertFace(card) : card).ToList();
            var labels = new List<string>(request.OptionLabels);
            var texts = new List<string>(request.OptionTexts);
            if (request.RequestKind == ChoiceRequest.Kind.ConfirmTargets)
            {
                for (int i = 0; i < labels.Count; i++)
                    foreach (string name in concealed.Values.Where(name => !string.IsNullOrEmpty(name)).Distinct())
                        labels[i] = labels[i]?.Replace(name, "暗藏者");
            }
            else
            {
                for (int i = 0; i < request.OptionUids.Count; i++)
                {
                    if (!concealed.ContainsKey(request.OptionUids[i])) continue;
                    if (i < labels.Count) labels[i] = "暗藏者";
                    if (i < texts.Count) texts[i] = "";
                }
            }
            return request.WithOptionProjection(refs, labels, texts);
        }

        // 暗藏的地区附属也在同一行洗混。未获检视许可的一侧只知道它是该地区的暗藏者。
        internal static bool IsAreaCovert(ZoneCardRef card)
            => card?.IsCovert == true && (card.Zone == CardZone.AreaZone
                || (card.Zone == CardZone.AttachedZone && !card.IsPlanFaceDown
                    && string.IsNullOrEmpty(card.AttachedToUid) && !string.IsNullOrEmpty(card.ZoneDetailId)));

        internal static ZoneCardRef ConcealCovertFace(ZoneCardRef card) => new()
        {
            Uid = card.Uid,
            StableId = card.StableId,
            Zone = CardZone.AreaZone,
            ZoneOwnerId = card.ZoneOwnerId,
            ZoneDetailId = card.ZoneDetailId,
            OwnerId = card.OwnerId,
            ControllerId = card.ControllerId,
            VersionId = card.VersionId,
            IsHidden = true,
            IsCovert = true,
            FaceFlipCount = card.FaceFlipCount,
            IsTapped = card.IsTapped,
            EnteredThisTurn = card.EnteredThisTurn,
            AttachedToUid = null,
            SealedByUid = card.SealedByUid,
            IsAttached = false,
            IsSealed = card.IsSealed,
            IsSeal = card.IsSeal,
            Counters = card.Counters == null ? null : new(card.Counters),
            Damage = card.Damage,
            Trauma = card.Trauma,
            CovertPowerSuppressed = card.CovertPowerSuppressed,
        };
    }
}
