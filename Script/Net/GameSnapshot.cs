using System.Linq;
using System.Collections.Generic;
using Script.Enums;
using Script.Data.Effects;

namespace Script.Net
{
    /// <summary>
    /// 【C/S 化 P0-A】整局状态快照（纯数据，不依赖 Godot / CardInstance）。
    ///
    /// 用途：服务端权威模式下，将 Manager 层的"唯一真相"抽取为可序列化结构，
    /// 经网络下发给客户端渲染（客户端不重算规则，只按快照重建/更新 UI）。
    /// 同时作为断线重连、历史回溯（D44）的状态恢复基础。
    ///
    /// 设计纪律：本文件及 Net/ 目录下的类型**不得** using Godot / Script.UI / Script.Game.Entities，
    /// 以保证可被 System.Text.Json 等纯托管序列化器处理（Headless 服务端无 Godot 运行时）。
    /// 注：TurnPhase 为全局命名空间枚举，此处用 int 承载以避免 Net/ 对 Manager 层类型的直接依赖；
    ///     序列化/反序列化时由调用方做 (int) / (TurnPhase) 显式转换。
    /// </summary>
    public class GameSnapshot
    {
        // 随机局的种子仅在允许撤销时发送。操作日志和完整局面留在宿主内。
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public int? ExportSeed;
        public int Timeline;
        public int UndoRequestedBy;
        public bool UndoEnabled;
        public bool CanUndo;
        public bool UndoLimitReached;
        public int TurnCount;
        public int FirstPlayerId;
        public int PriorityPlayerId;
        public int PassedSeatsMask;
        public int CurrentPhase;   // 对应 TurnManager.TurnPhase（全局枚举），用 int 承载
        /// <summary>对抗步骤的当前地区序号（1-based；0＝非对抗步骤）。客户端没有权威地区游标
        /// （`TurnManager._combatAreaUids` / `AreaManager` 均为服务端构造），故由服务端算出随快照下行，
        /// 供联机回合标签显示"1地区调查步骤"。</summary>
        public int CombatAreaNo;
        /// <summary>空堆叠连续让过后，实际进入的对抗是否双方对应属性均为零。</summary>
        public bool NextContestHasNoAttributes;
        public bool GraveyardLocked;
        public bool OwnDeckSearchBlocked;
        /// <summary>当前结算持有服务端原子锁，玩家应继续回答选择，但不能提交行动或让过。</summary>
        public bool ActionWindowLocked;
        public List<PlayerSnapshot> Players = new List<PlayerSnapshot>();
        public List<ZoneCardRef> Zones = new List<ZoneCardRef>();
        /// <summary>有持久核心区的座位。核心角色在别处时保留该区，区内牌由 Zones 表示。</summary>
        public List<int> CoreAreaPlayers = new List<int>();
        public Dictionary<int, int> CoreRestMarks = new Dictionary<int, int>();
        /// <summary>本局已把墓地改为集团总部的座位；区域为空时仍保留其身份。</summary>
        public List<int> HeadquartersPlayers = new List<int>();
        public List<StackEntrySnap> Stack = new List<StackEntrySnap>();
        /// <summary>世界牌库（地区牌堆）剩余地区卡快照，自顶向下顺序（第三批：客户端投影重建地区牌堆）。
        /// 用 ZoneCardRef（含 TemplateUid）使客户端能跨进程从模板重建地区卡实例（仅 UID 在独立 CardManager 下无法解析）。</summary>
        public List<ZoneCardRef> WorldDeckCards = new List<ZoneCardRef>();
        /// <summary>各地区的势力标记（第三批：客户端投影重建势力标记）。</summary>
        public List<AreaMarkSnap> AreaMarks = new List<AreaMarkSnap>();
        /// <summary>已注册的地区卡快照（第三批·跨进程修复）：含地区卡模板与槽位，客户端从模板重建并注册，使 AreaManager 投影完整。</summary>
        public List<ZoneCardRef> AreaCards = new List<ZoneCardRef>();

        // Bit per CombatManager.CombatType. An omitted area skips no contests.
        public Dictionary<string, int> SkippedAreaContests;
        /// <summary>各座位本局通过地区赢取结算取得的任务牌数。</summary>
        public Dictionary<int, int> TaskAreaWins = new Dictionary<int, int>();
        /// <summary>服务端当前"挂起等待某玩家输入"的请求（若有），用于断线重连恢复 pending 结算。</summary>
        public ChoiceRequest PendingInput;

        /// <summary>服务端当前随机源状态（MasterSeed + 各流步数），用于断线重连精确复原随机中间态（P3·模块E）。</summary>
        public RandomSnapshot Random;

        /// <summary>玩家级费用修正（JC012① 等"下一张费用-X"）：仅用于客户端展示减费提示，结算仍以服务端为准。</summary>
        public List<CostModSnap> CostMods = new List<CostModSnap>();

        /// <summary>
        /// 【调查对抗·客户端 UI 对齐】当前待分配的调查卡（仅下发给决策者本人，其他人收到空表）。
        /// 客户端据此复刻单机 InvestigationWindow（显示这些卡面并分配放回牌库顶/底）。
        /// </summary>
        public List<ZoneCardRef> InvestigationCards = new List<ZoneCardRef>();
        /// <summary>上述调查卡的决策者玩家编号（0=无待决）。</summary>
        public int InvestigationOwnerPlayerId;

        /// <summary>
        /// 【LC001 西比尔·2026-11-08】当前**有权检视自己牌库顶**的玩家号（`DeckTopInspectRule`）。
        ///
        /// 为什么放在快照里而不是客户端自己算：客户端没有"场上卡 → 印刷规则"的完整视图（隐藏占位无模板），
        /// 且这条授权本身是**规则判定**（必须服务端权威）。列表只说"谁能看自己的顶牌"，是公开信息
        /// （西比尔正面在场上，双方都看得见），不泄露牌库内容。
        /// </summary>
        public List<int> DeckTopPeekPlayers = new List<int>();

        /// <summary>
        /// 【LC001】**该查看者的牌库顶**（仅在 `ForPlayer` 过滤时对授权者填入，其余人恒为 null）。
        ///
        /// 语义边界：只下发**顶那一张**的身份（TemplateUid 等），牌库其余部分与**顺序**仍然隐藏
        /// （`Zones` 里的牌库条目照旧是 `hidden_` 占位）。客户端用它**临时重建**一张实例喂给悬浮预览，
        /// 不得把它当成"牌库可见"或长期留在牌库桶里。
        /// </summary>
        public ZoneCardRef DeckTopReveal;

        /// <summary>
        /// 【2026-11-03·用户报障 DQ011】**公开展示**的滚动事件流（最近 N 条，按发生顺序，`Seq` 递增）。
        ///
        /// 为什么必须走快照：`UiNotificationBus.CardRevealed` 是**进程内**事件，联机下由服务端 `EffectEngine`
        /// 触发、服务端却没有战场 UI（无订阅者），客户端只有快照 ⇒ "展示"这一步在双方屏幕上**完全没有呈现**。
        /// 用户实测 DQ011「每位玩家各展示其牌库顶牌」时看到的是"牌库顶没动、也没有任何提示" ⇒
        /// 判定为"赢取效果没有生效"。展示本身是**公开信息**（不涉及隐藏），故随快照原样下发、不做过滤。
        ///
        /// 客户端只消费"`Seq` 大于上次已呈现值"的条目（`ArenaOl` 侧维护水位），历史条目用于断线重连补台词。
        /// </summary>
        public List<RevealEventSnap> RevealLog = new List<RevealEventSnap>();
        public string PublicHistoryMatchId;
        public List<PublicHistoryEvent> PublicHistory = new();

        /// <summary>同一结算内的公开换区。初次同步只建立水位。</summary>
        public List<PublicZoneMoveSnap> PublicZoneMoves = new List<PublicZoneMoveSnap>();
        public int DeckShuffleSeq; // 每局归零，仅记录牌库洗混次数，不携带牌序或卡牌身份。
        public List<CovertShuffleSnap> CovertShuffles = new List<CovertShuffleSnap>();
        public List<DeckRepositionSnap> DeckRepositions = new List<DeckRepositionSnap>();


        /// <summary>
        /// 【P2·合法性投影】服务端**为该查看者预先算好**的操作合法性视图（可发动 / 合法目标集合）。        ///
        /// 存在的意义（消灭"两套判定"）：客户端原本自己调 `CardManager.IsLegalPlayTarget` /
        /// `ActivateEligibility.CanActivate` 做提前判断，而那要求客户端把服务端全部输入都投影齐
        /// （本局 PlayerManager、静止标记、运行时授予…）。只要漏一项就会两端不一致。
        /// 改为服务端用**同一份规则函数**算好候选集合下发后，客户端只做"渲染 + 成员判断"，
        /// 规则实现只剩服务端一份；且候选范围由服务端决定，客户端不再有自己的枚举范围（曾经的窄范围缺口）。
        ///
        /// null 表示服务端未生成（旧服务端 / 纯测试路径）→ 客户端**退回调用同一份规则函数**本地判定
        /// （该路径在 P0/P1 之后输入已补齐，同样一致）。
        /// </summary>
        public GameViewSnap View;

        internal GameSnapshot ShallowCopy() => (GameSnapshot)MemberwiseClone();

        // 只用于已按座位过滤的视图。新增可变引用字段时必须在对应的 CopyForLocal
        // 中复制，避免服务端与两个客户端共享集合或牌实例。
        internal GameSnapshot CopyForLocal() =>
            CopyWithOwnedProjection(Zones?.ConvertAll(x => x?.CopyForLocal()),
                WorldDeckCards?.ConvertAll(x => x?.CopyForLocal()),
                Stack?.ConvertAll(x => x?.CopyForLocal()), PublicHistory?.ConvertAll(x => x?.CopyForLocal()));

        // 仅接收尚未发布、由当前座位独占的区域、堆叠与历史列表。其它字段仍逐一隔离。
        internal GameSnapshot CopyWithOwnedProjection(List<ZoneCardRef> zones, List<ZoneCardRef> world,
            List<StackEntrySnap> stack, List<PublicHistoryEvent> history, bool ownsView = false)
        {
            var copy = ShallowCopy();
            copy.Players = Players?.ConvertAll(x => x?.CopyForLocal());
            copy.Zones = zones;
            copy.CoreAreaPlayers = CoreAreaPlayers == null ? null : new(CoreAreaPlayers);
            copy.CoreRestMarks = CoreRestMarks == null ? null : new(CoreRestMarks);
            copy.HeadquartersPlayers = HeadquartersPlayers == null ? null : new(HeadquartersPlayers);
            copy.Stack = stack;
            copy.WorldDeckCards = world;
            copy.AreaMarks = AreaMarks?.ConvertAll(x => x?.CopyForLocal());
            copy.AreaCards = AreaCards?.ConvertAll(x => x?.CopyForLocal());
            copy.SkippedAreaContests = SkippedAreaContests == null ? null : new(SkippedAreaContests);
            copy.TaskAreaWins = TaskAreaWins == null ? null : new(TaskAreaWins);
            copy.PendingInput = PendingInput?.CopyForLocal();
            copy.Random = Random?.CopyForLocal();
            copy.CostMods = CostMods?.ConvertAll(x => x?.CopyForLocal());
            copy.InvestigationCards = InvestigationCards?.ConvertAll(x => x?.CopyForLocal());
            copy.DeckTopPeekPlayers = DeckTopPeekPlayers == null ? null : new(DeckTopPeekPlayers);
            copy.DeckTopReveal = DeckTopReveal?.CopyForLocal();
            copy.RevealLog = RevealLog?.ConvertAll(x => x?.CopyForLocal());
            copy.PublicHistory = history;
            copy.PublicZoneMoves = PublicZoneMoves?.ConvertAll(x => x?.CopyForLocal());
            copy.CovertShuffles = CovertShuffles?.ConvertAll(x => x?.CopyForLocal());
            copy.DeckRepositions = DeckRepositions?.ConvertAll(x => x?.CopyForLocal());
            copy.View = ownsView ? View : View?.CopyForLocal();
            return copy;
        }
    }

    /// <summary>
    /// 【2026-11-03·DQ011】**一条"公开展示"事件**：某玩家把某张牌公开给双方看。
    /// 与 `UiNotificationBus.CardRevealed`（进程内事件，联机服务端无 UI 订阅）互补：
    /// 这里是**跨进程**的唯一通道，客户端据 `Seq` 水位增量呈现（不重复弹、断线重连能补）。
    /// </summary>
    public class RevealEventSnap
    {
        /// <summary>单调递增序号（服务端自增；客户端只处理 &gt; 上次水位 的条目）。</summary>
        public long Seq;
        /// <summary>展示者玩家号。</summary>
        public int PlayerId;
        /// <summary>被展示的牌（公开信息，含模板与卡面引用，客户端可直接渲染）。</summary>
        public ZoneCardRef Card;
        /// <summary>补充说明（如"来自牌库顶"）；空＝无。</summary>
        public string Note;

        internal RevealEventSnap CopyForLocal()
        {
            var copy = (RevealEventSnap)MemberwiseClone();
            copy.Card = Card?.CopyForLocal();
            return copy;
        }
    }

    /// <summary>【P2】一条能力级合法目标投影（激活类效果：来源卡 + EffectId → 目标卡 UID）。</summary>
    public class AbilityTargetSnap
    {
        public string SourceUid;
        public string EffectId;
        public List<string> TargetUids = new List<string>();

        internal AbilityTargetSnap CopyForLocal()
        {
            var copy = (AbilityTargetSnap)MemberwiseClone();
            copy.TargetUids = TargetUids == null ? null : new(TargetUids);
            return copy;
        }
    }

    /// <summary>【P2】一条打出级合法目标投影（手牌 → 目标卡 UID）。</summary>
    public class PlayTargetSnap
    {
        public string SourceUid;
        public List<string> TargetUids = new List<string>();
        /// <summary>正面打出的地区白名单。null 代表无限制，空表代表没有合法落点。仅可选目标允许不指定地区。</summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public List<string> LegalAreaUids;
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        public bool OptionalArea;
        public bool AllowsArea(string uid) => LegalAreaUids == null ||
            (string.IsNullOrEmpty(uid) ? OptionalArea : LegalAreaUids.Contains(uid));
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public Dictionary<string, int> TargetCosts;
        /// <summary>服务端按实际打出规则计算的最低法力费用，含静止减费与无需选择的额外费用。</summary>
        public int? MinimumPlayMana;
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public SacrificeDiscountSnap SacrificeDiscount;
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public CorePaymentSnap CorePayment;
        /// <summary>该来源牌的打出流程仍在等待选择或完成费用校验。</summary>
        public bool ChoicePending;
        /// <summary>服务端常规打出前置门禁的结果，与具体目标和费用无关。</summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        public bool NormalPlayBlocked;

        internal PlayTargetSnap CopyForLocal()
        {
            var copy = (PlayTargetSnap)MemberwiseClone();
            copy.TargetUids = TargetUids == null ? null : new(TargetUids);
            copy.LegalAreaUids = LegalAreaUids == null ? null : new(LegalAreaUids);
            copy.TargetCosts = TargetCosts == null ? null : new(TargetCosts);
            copy.SacrificeDiscount = SacrificeDiscount == null ? null : SacrificeDiscount with { Candidates = SacrificeDiscount.Candidates?.ToList() };
            return copy;
        }
    }

    public sealed record SacrificeDiscountSnap(int BaseCost, int PerCard, List<string> Candidates);
    public sealed record CorePaymentSnap(int OrdinaryMana, int RestTotal, int MinRenown, int MaxRenown);

    /// <summary>Publicly visible quick effect that could answer a future play.</summary>
    public sealed record QuickResponseSnap(string SourceUid, string EffectId, string TapSourceUid, bool ExpendsEffect,
        int Cost, int TargetKind, int Verb, int Damage, bool Unpreventable, string LocalArea, int[] Restrictions, string Filter, string Parameter)
    {
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        public bool Trauma { get; init; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        public bool Uncounterable { get; init; }
    }

    /// <summary>【2026-09】来源卡当前的一条**激活能力**（模板 ∪ 运行期授予）。
    /// 必要性：客户端的 `ActivateEligibility.GetAllActivateAbilities` 依赖服务端才有的
    /// "运行期授予"表（JC019 授予宿主的能力）⇒ 纯客户端看不到该能力，
    /// 表现为"宿主拿到效果却无法拖拽/双击无菜单"。故由服务端把能力清单与
    /// **可否用拖拽表达**（`ActivateEligibility.CanDragActivate`）一并投影下来，客户端只读不算。</summary>
    public sealed record ActivationPaymentSnap(string Uid, ActionVerb Verb, string Marker = null, int Count = 0);
    public enum ActivationCostSlot { None, Sacrifice, SacrificeMany, Markers, TapCharacter, Cards, VariableMana }
    public sealed record ActivationCostOptions(ActivationCostSlot Slot, int Amount, bool Split,
        bool ExcludesTarget, List<ActivationPaymentSnap> Candidates);

    public class ActivationAbilitySnap
    {
        public string SourceUid;
        public string EffectId;
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public List<ActivationPaymentSnap> FixedPayment;
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public List<ActivationCostOptions> PaymentOptions;
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public List<string> LegalAreaUids;
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public int? ManaPayment;
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        public int RenownPayment;
        /// <summary>服务端结论：该能力**可用拖拽表达**（恰好 1 条能力 ＋ 需选场上卡目标）。</summary>
        public bool Draggable;
        /// <summary>展示名（服务端取 `FaqNote`，缺省回退 EffectId）——供客户端"效果选择窗"显示。</summary>
        public string Label;
        /// <summary>是否需要选择目标（`TargetSpec.NeedsSelection`）。</summary>
        public bool NeedsSelection;
        /// <summary>目标大类（`int` 承载 `TargetKind`）。</summary>
        public int TargetKindValue;
        /// <summary>目标是否为"玩家"（由服务端 `PlayerTargetPool.IsPlayerSpec` 判定）。</summary>
        public bool PlayerTarget;
        /// <summary>
        /// 【2026-11-01 收敛】**服务端结论：这一条能力此刻能不能发动**（`ActivateEligibility.CanActivateEffect`）。
        ///
        /// 此前投影**只下发"前置条件满足"的能力**，客户端靠"投影里有这张卡但没有这条能力 ⇒ 置灰"来推断；
        /// 这只看得到 `Condition.Predicate`，看不到费用／牌作代价候选／封印手牌候选／目标地区候选／
        /// 次数上限／横置等一大票门禁 ⇒ 两端必然不同步（用户实测：秘社卡"满足前置时按钮灰色"与
        /// "没有候选时却能点"同时存在）。
        /// 现在**所有激活类能力都下发**（含不可发动的），由本字段携带权威结论，客户端只读不算。
        /// 缺省 `true` 是为了兼容"老服务端没带该字段"的旧快照（缺省不可发动会让整张卡全灰）。
        /// </summary>
        public bool Activatable = true;

        /// <summary>
        /// 【2026-11-01】**不可发动的第一条原因**（`Activatable == false` 时才有值；可直接显示给玩家）。
        ///
        /// 由服务端 `ActivateEligibility.CheckActivateEffect` 在**判定发生的地方**产出，客户端只负责显示。
        /// 为什么必须有：旧 UI 的置灰文案只按"次数/前置/已横置"三条猜，其余一律显示"（无合法目标）"——
        /// 于是"费用不足""不在你的行动步骤""牌作代价不足"全被伪装成"无合法目标"，用户只能反复报同一个症状。
        /// </summary>
        public string BlockReason;

        internal ActivationAbilitySnap CopyForLocal()
        {
            var copy = (ActivationAbilitySnap)MemberwiseClone();
            copy.FixedPayment = FixedPayment == null ? null : new(FixedPayment);
            copy.PaymentOptions = PaymentOptions?.ConvertAll(o => o == null ? null : o with { Candidates = o.Candidates?.ToList() });
            copy.LegalAreaUids = LegalAreaUids == null ? null : new(LegalAreaUids);
            return copy;
        }
    }

    /// <summary>只公布洗混组和张数，动画不依赖任何卡牌身份。</summary>
    public class CovertShuffleSnap
    {
        public long Seq;
        public string AreaUid;
        public int ControllerId;
        public int Count;

        internal CovertShuffleSnap CopyForLocal() => (CovertShuffleSnap)MemberwiseClone();
    }

    /// <summary>牌库内端点换位的公开表现，只携带座位和方向。</summary>
    public class DeckRepositionSnap
    {
        public long Seq;
        public int Seat;
        public bool ToTop;

        internal DeckRepositionSnap CopyForLocal() => (DeckRepositionSnap)MemberwiseClone();
    }

    /// <summary>展示用的真实公开目的地区位。</summary>
    public class PublicZoneMoveSnap
    {
        public long Seq;
        public string CardUid;
        public CardZone Zone;
        public int Seat;
        public string AreaUid;

        internal PublicZoneMoveSnap CopyForLocal() => (PublicZoneMoveSnap)MemberwiseClone();
    }

    [System.Flags]
    public enum ActionCue : byte
    {
        None = 0, Action = 1, Quick = 2, ActionReady = 4, QuickReady = 8,
        Ready = ActionReady | QuickReady
    }

    /// <summary>服务端用生产规则函数计算的查看者操作合法性。</summary>
    public class GameViewSnap
    {
        /// <summary>本视图对应的查看者座位。</summary>
        public int ViewerPlayerId;

        /// <summary>该席当前获准查看牌面的敌方暗藏者。</summary>
        public List<string> InspectableCovertUids = new List<string>();

        /// <summary>该席位获得快速打出时机许可的卡。其它打出门禁继续复检。</summary>
        public List<string> QuickPlayUids = new List<string>();

        public List<QuickResponseSnap> OpponentQuickResponses;
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public List<StackAuraGrantSnap> StackAuraGrants;

        /// <summary>堆叠含不能被响应的条目，暂停打出牌。</summary>
        public bool PlayLockedByStack;

        /// <summary>当前"可发动"的场上卡 UID（服务端 `ActivateEligibility.CanActivate` 的结论）。
        /// 客户端据此做可发动高亮与激活拖拽起手门禁，不再自行判定。</summary>
        public List<string> ActivatableUids = new List<string>();

        /// <summary>该座位控制的暗藏者中，受规则限制暂不能付费现身的卡。</summary>
        public List<string> PaidRevealBlockedUids = new List<string>();
        // 仅下发给暗藏者控制方，沿用原来的受限卡列表兼容旧客户端。
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public Dictionary<string, string> PaidRevealBlockReasons;
        public Dictionary<string, int> BasicPaidRevealQuotes = new Dictionary<string, int>();
        /// <summary>本座位此刻可付费现身的暗藏者，含有合法且付得起的额外费用选择。</summary>
        public List<string> PayableRevealUids;
        /// <summary>下一场对抗的己方当前或可现身贡献判定，null 表示当前不在该窗口。</summary>
        public bool? PassBeforeNextContest;
        /// <summary>仅供让过按钮显示。当前窗口首次让过时，去向以对方也让过为条件。</summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public string PassDestination;
        /// <summary>仅下发与基础费用 1 不同的秘密派遣落点（含减至 0）。</summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public Dictionary<string, int> DeployCosts;

        /// <summary>激活类效果各自的可选目标（来源卡 UID + EffectId → 目标卡 UID 集合）。
        /// 只包含"至少有一个合法目标"的条目。</summary>
        public List<AbilityTargetSnap> AbilityTargets = new List<AbilityTargetSnap>();

        /// <summary>手牌打出时的合法目标卡 UID 集合（含场上卡与秘社；地区目标仍由落点位置表达）。</summary>
        public List<PlayTargetSnap> PlayTargets = new List<PlayTargetSnap>();

        /// <summary>该查看者有来源许可的封印牌。打出时仍复检时机、忠诚、费用与目标。</summary>
        public List<string> SealedPlayUids = new List<string>();

        /// <summary>
        /// 【JZ-F03·2026-11-24】该查看者**实际可从墓地正面打出**的卡（印刷 `PlayableFromGraveyard`
        /// ∪ 效果授予的 `PlayPermissionZone`，后者如 JZ052 大维齐尔迈哈穆德 / CQ014 盖罗涅）。
        ///
        /// 为什么必须由服务端投影：授权表（`EffectEngine` 的运行期声明）只在服务端存在，
        /// 客户端原先只能看印刷标志 ⇒ "效果授予的墓地行动"在面板上**根本不可双击**（点了没反应）。
        /// 客户端据此决定"是否提供操作"，提交后仍由服务端复检时机/费用/忠诚/落点与来源有效性。
        /// </summary>
        public List<string> GraveyardPlayUids = new List<string>();

        /// <summary>
        /// 【WM086·2026-12-01】该查看者**实际可从本方资产区打出**的卡（`PlayPermissionZone="资产区"`）。
        ///
        /// 与 `GraveyardPlayUids` 同一条权威判据（`EffectEngine.HasPlaySourcePermission`），只是来源区不同：
        /// WM086 隔空御物「持续：若你操控超能力者，你可以从本方资产区中打出隔空御物」。
        /// 为什么必须由服务端投影：许可表（运行期声明 + `PrereqSpec` 前提）只在服务端，
        /// 客户端连"这张资产区的牌能不能打"都判不出来 ⇒ 资产面板双击只能固定走"横置取费"
        /// （旧实现甚至硬 return 一句"资产区卡没有可发动效果"），玩家永远打不出去。
        /// 客户端据此决定是否提供"打出"手势；提交后服务端仍会按费用/忠诚/目标/来源复检。
        /// </summary>
        public List<string> AssetPlayUids = new List<string>();

        /// <summary>该席位当前能从核心区打出的角色。</summary>
        public List<string> CorePlayUids = new List<string>();

        /// <summary>已有来源许可，但当前无法开始打出的资产及服务端原因。</summary>
        public Dictionary<string, string> AssetPlayBlockReasons = new Dictionary<string, string>();

        /// <summary>【2026-09】各来源卡的**激活能力清单**（模板 ∪ 运行期授予；含"可否拖拽"）。
        /// 客户端据此在"本地看不到运行期授予"时仍能起手拖拽并上行正确的 EffectId。</summary>
        public List<ActivationAbilitySnap> ActivationAbilities = new List<ActivationAbilitySnap>();

        /// <summary>
        /// 【地区行动能力·2026-11-02】各地区「双击发动」能力的状态投影（DQ014 古城瓦莱塔 / DQ019 梦之回廊）。
        ///
        /// 为什么要投影而不是客户端自己算：玩家卡的可发动走 `ActivatableUids`（服务端
        /// `ActivateEligibility` 结论），地区卡此前**完全没有对应条目** ⇒ 客户端只能靠自己的粗筛
        /// （"本地有可横置角色吗"）猜，既无法显示"可发动"提示，也无法把不可发动的原因告诉玩家
        /// （"本回合已用过"/"不是你的行动步骤"/"费用不足"…）。
        /// 与玩家卡同标准：**可发动与否由服务端判定，客户端只显示**。
        /// </summary>
        public List<AreaAbilitySnap> AreaAbilities = new List<AreaAbilitySnap>();

        // Only include capabilities visible to this viewer. Absence never implies a disabled ability.
        public Dictionary<string, ActionCue> ActionCues;
        internal void Offer(string uid, bool quick, bool available)
        {
            if (string.IsNullOrEmpty(uid)) return;
            ActionCues ??= new();
            ActionCues.TryGetValue(uid, out var current);
            var kind = quick ? ActionCue.Quick : ActionCue.Action;
            if (available) kind |= quick ? ActionCue.QuickReady : ActionCue.ActionReady;
            ActionCues[uid] = current | kind;
        }

        /// <summary>
        /// 【WM010·2026-11-30】**付费推进**（标准行动能力）的逐座位投影：该查看者此刻可以推进的计划 UID。
        ///
        /// 为什么必须投影而不是客户端读卡数据自己算：`CanAdvance` 只是"这张卡允许被推进"，
        /// 真正的资格还含**行动权 / 行动阶段 / 原子操作 / 结附于本方秘社 / 费用足够**五条，
        /// 客户端拼不齐这些输入（尤其原子锁只在服务端）。判据唯一实现在 `TurnManager.CanAdvancePlan`，
        /// 本投影只是把它的结论下发给客户端点亮/置灰；提交后服务端仍会复检一次。
        /// </summary>
        public List<string> AdvancePlanUids = new List<string>();

        internal GameViewSnap CopyForLocal()
        {
            var copy = (GameViewSnap)MemberwiseClone();
            copy.InspectableCovertUids = InspectableCovertUids == null ? null : new(InspectableCovertUids);
            copy.ActionCues = ActionCues == null ? null : new(ActionCues);
            copy.QuickPlayUids = QuickPlayUids == null ? null : new(QuickPlayUids);
            copy.OpponentQuickResponses = OpponentQuickResponses?.ConvertAll(q => q == null ? null : q with { Restrictions = q.Restrictions?.Clone() as int[] });
            copy.StackAuraGrants = StackAuraGrants == null ? null : new(StackAuraGrants);
            copy.ActivatableUids = ActivatableUids == null ? null : new(ActivatableUids);
            copy.PaidRevealBlockReasons = PaidRevealBlockReasons == null ? null : new(PaidRevealBlockReasons);
            copy.PaidRevealBlockedUids = PaidRevealBlockedUids == null ? null : new(PaidRevealBlockedUids);
            copy.BasicPaidRevealQuotes = BasicPaidRevealQuotes == null ? null : new(BasicPaidRevealQuotes);
            copy.PayableRevealUids = PayableRevealUids == null ? null : new(PayableRevealUids);
            copy.DeployCosts = DeployCosts == null ? null : new(DeployCosts);
            copy.AbilityTargets = AbilityTargets?.ConvertAll(x => x?.CopyForLocal());
            copy.PlayTargets = PlayTargets?.ConvertAll(x => x?.CopyForLocal());
            copy.SealedPlayUids = SealedPlayUids == null ? null : new(SealedPlayUids);
            copy.GraveyardPlayUids = GraveyardPlayUids == null ? null : new(GraveyardPlayUids);
            copy.AssetPlayUids = AssetPlayUids == null ? null : new(AssetPlayUids);
            copy.CorePlayUids = CorePlayUids == null ? null : new(CorePlayUids);
            copy.AssetPlayBlockReasons = AssetPlayBlockReasons == null ? null : new(AssetPlayBlockReasons);
            copy.ActivationAbilities = ActivationAbilities?.ConvertAll(x => x?.CopyForLocal());
            copy.AreaAbilities = AreaAbilities?.ConvertAll(x => x?.CopyForLocal());
            copy.AdvancePlanUids = AdvancePlanUids == null ? null : new(AdvancePlanUids);
            return copy;
        }
    }

    /// <summary>
    /// 一条"地区行动能力"的投影（纯数据）。聚合粒度＝**地区实例**（一张地区卡只有一条 `AreaActivated`，
    /// 见 `EffectEngine.GetAreaActivatedEffect`）。`Activatable=false` 时 `BlockReason` 给玩家可读的原因。
    /// </summary>
    public class AreaAbilitySnap
    {
        public string AreaUid;
        /// <summary>行动效果的 `EffectId`（双击上行 `ActivateAreaAbility` 时原样带回）。</summary>
        public string EffectId;
        /// <summary>此刻该查看者能否发动（服务端 `GetAreaActivatableEffect` 的结论）。</summary>
        public bool Activatable;
        /// <summary>不可发动的原因（可发动时为 null）。UI 只显示，不自行推断。</summary>
        public string BlockReason;
        /// <summary>是否需要"横置本地区一个角色"作为代价（客户端据此决定是否提示"先留一个未横置角色"）。</summary>
        public bool TapAreaCharacterCost;
        /// <summary>本回合该查看者已发动次数 / 上限（0 上限表示未声明）。</summary>
        public int UsesThisTurn;
        public int MaxUsesPerTurn;

        internal AreaAbilitySnap CopyForLocal() => (AreaAbilitySnap)MemberwiseClone();
    }

    /// <summary>一条玩家级费用修正的快照投影（纯数据，对应 EffectEngine.TimedMod 中 Kind==CostMod 的条目）。</summary>
    public class CostModSnap
    {
        public int PlayerId;
        public int Amount;         // 修正量（负数为增费）
        public string FilterText;  // 匹配过滤：空=全匹配；否则卡名含该串 或 Organization 等于该串
        public string AttachmentHostFilter;
        public string AffectedCardUid; // 精确实例修正，只投影给该玩家
        public bool ConsumeOnce;   // 一次性（"下一张"）
        public int ExpireTurn;     // 到期回合

        internal CostModSnap CopyForLocal() => (CostModSnap)MemberwiseClone();
    }

    public class PlayerSnapshot
    {
        public int PlayerId;
        public int AvailableMana;
        /// <summary>当前时点是否有规则禁止该玩家抓牌。</summary>
        public bool DrawEffectsBlocked;
        public int HandLimit = 7;
        public bool EnemyEffectDiscardBlocked;
        public int VictoryThreshold = PlayerManager.VICTORY_SCORE_THRESHOLD;
        public int RemainingTieBreaks = 1;
        /// <summary>
        /// 【2026-10-30】临时费用池当前点数（`PlayerManager.GetTemporaryMana`）。
        /// `AvailableMana` **已含**该值（＝未横置资产数 + 临时费用）；本字段单独下发只为**显示**：
        /// 费用池标签按用户口径显示「费用：(可用-临时)/总　临时+临时」，两笔账分开看，
        /// 规则判定仍统一用 `AvailableMana`（含临时）。
        /// </summary>
        public int TemporaryMana;
        public int StorybookCount;   // 故事书/资源计数（按实际字段定）
        public bool IsGameOver;
        public int ScoreTotal;       // 胜利分数（分数区总分，联机客户端展示/结算用）
        public bool CharacterLeftGraveyardThisTurn;

        /// <summary>【P1】该玩家当前是否被"未横置的阿格斯IV"封锁秘密派遣（JC068-B 全局封锁）。
        /// 权威来源是服务端 `EffectEngine.IsDeployCovertBlocked`（持续效果注册表），客户端无该引擎，
        /// 故必须随快照下行；否则客户端派遣门禁（DeployCovertEligibility）会放行、直到服务端才拒绝。</summary>
        public bool DeployCovertBlocked;

        /// <summary>【2026-11-05】本步骤剩余**派遣暗藏**次数（权威＝`PlayerManager.PlayerData.DeployCovertCount`）。
        /// 客户端没有权威 PlayerManager 的步骤结算事件，只能靠快照拿到次数；
        /// 消费点＝智能让过判「还有没有基础行动可做」（次数用尽后手上有角色卡也不能算可操作）。
        /// **缺省 -1 ＝ 未下发**（老服务端）：客户端按"还有次数"处理（保守，绝不替玩家跳过基础行动）。</summary>
        public int DeployCovertCount = -1;

        /// <summary>【2026-11-05】本步骤剩余**建立资产**次数（同上，缺省 -1 ＝ 未下发）。</summary>
        public int EstablishAssetCount = -1;

        internal PlayerSnapshot CopyForLocal() => (PlayerSnapshot)MemberwiseClone();
    }

    /// <summary>一张卡在某一时刻的运行时状态投影（纯数据）。</summary>
    public class ZoneCardRef
    {
        // 默认空集合延迟到首次公开访问。显式 null 在指纹中与空集合不同，不能被 getter 改写。
        // 指纹和本地还原可通过 Existing 只读访问，避免为每个占位或未使用的能力分配集合。
        internal struct Deferred<T> where T : class, new()
        {
            // 每张区域牌有多组延迟集合。用私有哨兵区分显式 null 与尚未分配，
            // 每组只需一个引用。哨兵始终留在内部，不能跨快照暴露可写集合。
            private static readonly T ExplicitNull = new();
            private T _value;
            internal readonly T Existing => ReferenceEquals(_value, ExplicitNull) ? null : _value;
            internal readonly bool IsDeferred => _value == null;
            internal T Value
            {
                get
                {
                    _value ??= new T();
                    return Existing;
                }
                set => _value = value ?? ExplicitNull;
            }

            internal readonly Deferred<T> Copy(System.Func<T, T> clone)
            {
                if (Existing == null) return this;
                var value = clone(Existing);
                return value == null ? default : new Deferred<T> { Value = value };
            }
        }
        internal Deferred<List<MagicDomain>> _magicDomains;
        internal Deferred<List<int>> _staticFlags;
        internal Deferred<List<string>> _subCategories;
        // Most zone entries have no grants, counters or usage history. Reads by
        // filters and hashing must leave the optional storage unallocated.
        private sealed class ExtraFields
        {
            // 牌库占位和多数普通牌不使用这些字段。写回默认值时不为它们创建扩展块。
            internal int InspectionViewerId;
            internal string ChosenSubCategory;
            internal int? RememberedPrintedCost;
            internal Script.Enums.MagicDomain? RememberedMagicDomain;
            internal int CurrentFirstStrikeInvestigation;
            internal int CurrentFirstStrikeStrength;
            internal List<string> IconLossAttrs;
            internal Dictionary<string, int> FinalIconCounts;
            internal string CopySourceTemplateUid;
            internal string CopyRetainedEffectId;
            internal Deferred<List<string>> _removedSubCategories;
            internal Deferred<List<string>> _grantedKeywords;
            internal Deferred<List<string>> _grantedIcons;
            internal Deferred<Dictionary<string, int>> _grantedAttributes;
            internal Deferred<Dictionary<string, int>> _counters;
            internal Deferred<List<string>> _usedAbilityIds;
            internal Deferred<List<int>> _usedAbilityCounts;
            internal Deferred<List<string>> _usedAbilityIdsGame;
            internal Deferred<List<int>> _usedAbilityCountsGame;
            internal Deferred<List<string>> _opportunityIds;

            internal ExtraFields Clone()
            {
                var copy = (ExtraFields)MemberwiseClone();
                copy.IconLossAttrs = IconLossAttrs == null ? null : new(IconLossAttrs);
                copy.FinalIconCounts = FinalIconCounts == null ? null : new(FinalIconCounts);
                copy._removedSubCategories = _removedSubCategories.Copy(static x => x.Count == 0 ? null : new(x));
                copy._grantedKeywords = _grantedKeywords.Copy(static x => x.Count == 0 ? null : new(x));
                copy._grantedIcons = _grantedIcons.Copy(static x => x.Count == 0 ? null : new(x));
                copy._grantedAttributes = _grantedAttributes.Copy(static x => x.Count == 0 ? null : new(x));
                copy._counters = _counters.Copy(static x => x.Count == 0 ? null : new(x));
                copy._usedAbilityIds = _usedAbilityIds.Copy(static x => x.Count == 0 ? null : new(x));
                copy._usedAbilityCounts = _usedAbilityCounts.Copy(static x => x.Count == 0 ? null : new(x));
                copy._usedAbilityIdsGame = _usedAbilityIdsGame.Copy(static x => x.Count == 0 ? null : new(x));
                copy._usedAbilityCountsGame = _usedAbilityCountsGame.Copy(static x => x.Count == 0 ? null : new(x));
                copy._opportunityIds = _opportunityIds.Copy(static x => x.Count == 0 ? null : new(x));
                return copy;
            }
        }

        private ExtraFields _extra;
        private ExtraFields Extra => _extra ??= new();
        internal Deferred<List<string>> _removedSubCategories => _extra?._removedSubCategories ?? default;
        internal Deferred<List<string>> _grantedKeywords => _extra?._grantedKeywords ?? default;
        internal Deferred<List<string>> _grantedIcons => _extra?._grantedIcons ?? default;
        internal Deferred<Dictionary<string, int>> _grantedAttributes => _extra?._grantedAttributes ?? default;
        internal Deferred<Dictionary<string, int>> _counters => _extra?._counters ?? default;
        internal Deferred<List<string>> _usedAbilityIds => _extra?._usedAbilityIds ?? default;
        internal Deferred<List<int>> _usedAbilityCounts => _extra?._usedAbilityCounts ?? default;
        internal Deferred<List<string>> _usedAbilityIdsGame => _extra?._usedAbilityIdsGame ?? default;
        internal Deferred<List<int>> _usedAbilityCountsGame => _extra?._usedAbilityCountsGame ?? default;
        internal Deferred<List<string>> _opportunityIds => _extra?._opportunityIds ?? default;

        public string Uid;

        /// <summary>
        /// 【2026-11-06·A2】**不透明稳定身份**：同一局内每张卡恒定，隐藏占位也带，**不含**模板/牌名/类别。
        ///
        /// 为什么需要它（连续三轮"抽牌/换区动画不生效"的根因）：表现层一直拿 `Uid` 当身份用，但
        ///  · 牌库对**双方**都隐藏 ⇒ 牌库条目的 `Uid` 被换成 `hidden_...` 占位，与真卡毫无对应；
        ///  · 对手手牌在客户端**连真 Uid 都没有**（整条占位）；
        ///  · 同一张牌"手牌 → 公开区"时，`Uid` 会从 `hidden_x` 变成 `inst_N` —— 两端对不上。
        /// 于是"哪张牌从哪儿到哪儿"在客户端根本无法精确判定，只能靠条数预算猜。
        /// `StableId` 是纯计数器：只能说明"和上一份是同一张"，而这一点在卡离开隐藏区的瞬间本就公开。
        /// </summary>
        public int StableId;

        public string TemplateUid;   // 指向 Card.xml / .tres 静态数据
        public int ControllerId;
        public int OwnerId;
        public CardZone Zone;
        public int ZoneOwnerId = -1; // 区域归属玩家（手牌/牌库/墓地/资产/分数/秘社按 playerId 分桶）
        public string ZoneDetailId;  // 所在地区 UID / 宿主 UID（争夺区/附属/封印用）
        /// <summary>
        /// 【Phase B 信息隔离】是否为隐藏占位引用：对手手牌/牌库（以及地区牌堆）只下发"占位"，
        /// 客户端据此建立只承载数量的占位实例（`CardInstance.IsHidden`），只画卡背、不泄露卡牌身份。
        /// </summary>
        public bool IsHidden;
        public bool IsCovert;
        /// <summary>
        /// 【闪烁动画·2026-11-22】**累计翻面次数**（`CardInstance.FaceFlipCount`，单调递增）。
        ///
        /// 为什么必须有这个字段：`Flicker`（闪烁）在一个结算内"潜伏 → 立刻现身"，**净朝向不变**
        /// ⇒ 只比 `IsCovert` 的话，前后两份快照完全一样，客户端根本收不到任何"变过"的信号，
        /// 玩家看到的就是"闪烁没有任何动画"（用户口径：不许因为前后状态一致就省略中间态）。
        /// 客户端比对 prev/next 的这个数：差值 ≥2 且朝向不变 ⇒ 播"翻面再翻面"（`CardUI.BeginFlicker`）。
        /// 🔴 加字段必须同步 `ZoneCardHash`（守门 `SnapshotDeltaTests`）。
        /// </summary>
        public int FaceFlipCount;
        public bool IsSealed;
        public bool IsAttached;
        public bool IsSeal;          // 本卡是封印卡（镜像 IsAttached）
        /// <summary>【P2】封印卡是否"背面朝上"封印（JC119）：为 true 时对非控制者做信息隔离（只画卡背）。
        /// 与 IsCovert 无关：暗藏影响规则，本字段只影响可见性。</summary>
        public bool IsSealedFaceDown;

        /// <summary>【秘密计划】计划卡是否**背面朝上结附于秘社**（`CardInstance.IsPlanFaceDown`）。
        /// 为 true 时对**非控制者**做信息隔离：服务端下发占位、客户端只画卡背（`SnapshotFilter` / `CardFaceRule`）。
        /// 与暗藏（`IsCovert`）无关：秘密计划在规则上照常生效，本字段只影响可见性。</summary>
        public bool IsPlanFaceDown;
        public int InspectionViewerId
        {
            get => (_extra?.InspectionViewerId ?? 0);
            set { if (value != 0 || _extra != null) Extra.InspectionViewerId = value; }
        }
        public string ChosenSubCategory
        {
            get => _extra?.ChosenSubCategory;
            set { if (value != null || _extra != null) Extra.ChosenSubCategory = value; }
        }
        public int? RememberedPrintedCost
        {
            get => _extra?.RememberedPrintedCost;
            set { if (value != null || _extra != null) Extra.RememberedPrintedCost = value; }
        }
        public Script.Enums.MagicDomain? RememberedMagicDomain
        {
            get => _extra?.RememberedMagicDomain;
            set { if (value != null || _extra != null) Extra.RememberedMagicDomain = value; }
        }
        /// <summary>【P3】屏障（`CardInstance.HasGuard`）：不能被敌方卡牌或能力指定为目标。
        /// 客户端本地目标合法性判定（`TargetValidity.IsBarrierBlocking`）要读它，不投影会导致两端判定分叉。</summary>
        public bool HasGuard;
        /// <summary>附属卡结附的宿主 UID（IsAttached=true 且结附于卡时有效；结附地区则为空）。</summary>
        public string AttachedToUid;
        /// <summary>封印卡封印的宿主 UID（IsSeal=true 且封印于卡时有效；封印地区则为空）。</summary>
        public string SealedByUid;
        public bool IsTapped;
        public int Damage;
        public int Trauma;
        public bool HasDamageShield;
        public int CurrentInvestigation;
        public int CurrentStrength;
        public int CurrentPower;
        /// <summary>【2026-09·JC051 终极修法】卡面要显示的势力＝服务端按与 AreaStatsCalculator 同一算式算好的标量
        /// （CurrentPower ＋（先手 ? 先手势力 : 0））。客户端**原样显示**，不再本地拼算式 ⇒ 与地区总势力显示同构，
        /// 不受客户端是否重算影响（此前卡面显示不对的结构性根因）。</summary>
        
/// <summary>【2026-09·JC051】本卡控制者最近一次重算时是否为先手玩家（服务端算；客户端算显示值时要用）。</summary>

        public int CurrentDefense;
        public List<MagicDomain> MagicDomains { get => _magicDomains.Value; set => _magicDomains.Value = value; }

        // ---- 【P1·运行时状态投影补全】----
        // 背景：客户端不运行 EffectEngine，因此凡"由持续/静止效果在服务端写入实例"的状态，
        // 若不随快照下行，客户端上的同一份规则函数（IsLegalPlayTarget / AreaStatsCalculator / CardUI …）
        // 必然算出与服务端不同的结果。以下字段即为该补齐集。
        /// <summary>静止/禁止标记（`Script.Data.Effects.StaticKind` 的整数值，如 CannotBeAttached=0）。
        /// 用 int 承载以免 Net/ 直接依赖 Manager 层枚举类型（对齐 CurrentPhase 的既有约定）。
        /// 消费点：`CardManager.IsLegalPlayTarget` 的"不能被装备结附"拦截。</summary>
        public List<int> StaticFlags { get => _staticFlags.Value; set => _staticFlags.Value = value; }
        /// <summary>当前实际子类别（模板固有 + 运行时授予，如 JC030 授予"吸血鬼"）。
        /// 消费点：`CardInstance.HasSubCategory` / `TargetRestriction.CurrentSubCategory` / 卡面子类别显示。</summary>
        public List<string> SubCategories { get => _subCategories.Value; set => _subCategories.Value = value; }
        /// <summary>【P3·K4】被"改写掉"的子类别（JC036 初拥把宿主的人类类别改为吸血鬼）。
        /// 客户端 `RestoreProjectedState` 重建当前集合时按"（模板固有 ∪ SubCategories）− 本表"计算——
        /// **不能**只靠"模板固有即成立"的并集，否则客户端会多出服务端已失去的类别，导致两端判定分叉。
        /// 注：**印刷类别**（`HasStaticSubCategory`，读模型数据）不受本表影响。</summary>
        public List<string> RemovedSubCategories { get => Extra._removedSubCategories.Value; set => Extra._removedSubCategories.Value = value; }
        /// <summary>【P3·K4】**实例级形态覆盖**的类别位（`CardCategory` 整数值；0＝未覆盖；JC027"成为一个地精角色"）。
        /// 消费点：客户端 `CardInstance.EffectiveCategoryFlag` / 本地目标合法性判定，保证与服务端同解。</summary>
        public int CategoryFlagOverride;
        /// <summary>【P3·K4】实例级形态覆盖的**卡名**（JC028「鲜血」；空＝未覆盖）。
        /// 消费点：`CardInstance.EffectiveCardName` / `TargetRestriction.CardName` 等卡名判定。</summary>
        public string CardNameOverride = "";
        /// <summary>【P3·K4】形态是否**失活了印刷效果**（JC028"损失了原有的效果"）。</summary>
        public bool PrintedEffectsSuppressed;
        /// <summary>运行时授予的关键字（如持续效果授予的【公开】）。消费点：`HasKeyword` / `HasPublicKeyword`。</summary>
        public List<string> GrantedKeywords { get => Extra._grantedKeywords.Value; set => Extra._grantedKeywords.Value = value; }
        public bool? SpiritActive;
        public bool? BarrierActive;
        public bool ShieldTriggerBlocked;
        /// <summary>运行时授予的图标。消费点：`HasIcon` 与卡面图标显示。</summary>
        public List<string> GrantedIcons { get => Extra._grantedIcons.Value; set => Extra._grantedIcons.Value = value; }
        /// <summary>运行时授予的属性计数（"先手调查"/"调查"/"战斗"等）。
        /// 消费点：`CardInstance.GetAttribute`（如 `AreaStatsCalculator` 的白眼先手调查加成）。</summary>
        public Dictionary<string, int> GrantedAttributes { get => Extra._grantedAttributes.Value; set => Extra._grantedAttributes.Value = value; }
        /// <summary>先手调查/先手战斗当前值（模板固有 + 运行时授予，Grant 已折入）。
        /// 消费点：CardUI 白眼标签等读取 `CurrentFirstStrike*` 的展示。</summary>
        public int CurrentFirstStrikeInvestigation
        {
            get => (_extra?.CurrentFirstStrikeInvestigation ?? 0);
            set { if (value != 0 || _extra != null) Extra.CurrentFirstStrikeInvestigation = value; }
        }
        public int CurrentFirstStrikeStrength
        {
            get => (_extra?.CurrentFirstStrikeStrength ?? 0);
            set { if (value != 0 || _extra != null) Extra.CurrentFirstStrikeStrength = value; }
        }
        /// <summary>【B-JC123-1】暗藏者的"规则势力（＝1 点）"是否被持续失去图标（JC123）抹掉。
        /// 暗藏者的势力不走 `CurrentPower`（`AreaStatsCalculator` 直接按规则给 1）⇒ 抑制状态只能靠本字段下行，
        /// 否则客户端仍显示/结算 1 点势力（两端不同解）。消费点：`CardInstance.CovertPowerSuppressed` →
        /// `AreaStatsCalculator.ValueOf`。</summary>
        public bool CovertPowerSuppressed;
        /// <summary>
        /// 【2026-11-19·裁定 R11/R12】**"失去所有［X］"失去层**覆盖的属性名（`战斗`/`先手战斗`/`调查`…）。
        ///
        /// 为什么必须下行：失去层是 `CardInstance` 里的**派生状态**——`CurrentIconCount` 每次都按
        /// 「印刷 ＋ 授予 ＋ 标志 − 失去 ＋ 转换」现算。客户端只拿到印刷/授予（`GrantedAttributes` 等），
        /// 没有这一层 ⇒ 被 XQ030 抹掉黑白刀的角色在客户端**仍然"具有"黑刀**，凡是在客户端跑同一份
        /// 规则函数的地方（本地目标合法性 `TargetValidity`、图标计数展示）都会与服务端不同解。
        /// 与 `CovertPowerSuppressed` 同款：派生的"被抑制"状态只能靠快照搬。
        /// 消费点：`CardInstance.RestoreIconLosses` → `CurrentIconCount` / `GetAttribute`。
        /// </summary>
        public List<string> IconLossAttrs
        {
            get => _extra?.IconLossAttrs;
            set { if (value != null || _extra != null) Extra.IconLossAttrs = value; }
        }

        /// <summary>改写层生效时的六类能力图标最终数量，由权威端算好后投影给客户端。</summary>
        public Dictionary<string, int> FinalIconCounts
        {
            get => _extra?.FinalIconCounts;
            set { if (value != null || _extra != null) Extra.FinalIconCounts = value; }
        }

        // ---- 规则深化字段（M3）：用于门禁/结算判定 ----
        /// <summary>本回合是否登场过（登场同回合不可攻击/不可额外行动）。</summary>
        public bool EnteredThisTurn;

        /// <summary>版本号：卡每次进入不同区域自增，用于"目标丢失"判定（D16 等价）。</summary>
        public int VersionId;

        /// <summary>
        /// 【2026-10-20】卡上的指示物/标志计数（名称 → 数量，如 `"时间标志" → 2`）。
        /// 客户端要用它在卡面角标上显示「时间标志×2」；不下行则联机端永远看不到指示物。
        /// 隐藏占位（`IsHidden`）为空表——不泄露身份即不泄露指示物。
        /// </summary>
        public Dictionary<string, int> Counters { get => Extra._counters.Value; set => Extra._counters.Value = value; }

        // ---- 【转变·2026-11-08】同一张卡的双面身份 ----
        /// <summary>印刷面模板 UID（未转变时与 <see cref="TemplateUid"/> 相同）。
        /// 客户端只凭 `TemplateUid` 无法还原"它本来是哪张卡"，转回原来的面就无从下手。</summary>
        public string BaseTemplateUid;

        /// <summary>当前是否处于"转变后"的一面。UI 据此把卡**倒置 180°**（悬浮预览同样倒置）。</summary>
        public bool IsTransformed;

        /// <summary>
        /// 【CQ005·2026-11-30】**复制品的来源模板 UID**（空＝不是复制品）。
        ///
        /// 为什么单开一个字段而不复用 `TemplateUid`：复制品**不改模板**，`TemplateUid` 仍是它自己的编号
        /// （卡文"其名称仍为换生灵马克西姆"），所以客户端只凭 `TemplateUid` 拿不到"它现在按哪张卡的模板运作"。
        /// 客户端按本字段 `CardTemplateLookup.ResolveByUid` 取出同一份模板，再走
        /// `CardInstance.RestoreCopyProjection` 重建实例私有副本 ⇒ 卡面数值/子类别/领域与服务端同解。
        /// 🔴 加字段必须同步 `ZoneCardHash`（守门 `SnapshotDeltaTests`）。
        /// </summary>
        public string CopySourceTemplateUid
        {
            get => _extra?.CopySourceTemplateUid;
            set { if (value != null || _extra != null) Extra.CopySourceTemplateUid = value; }
        }

        /// <summary>【CQ005】复制时按卡文"仍然具有此能力"保留的那条效果 `EffectId`（空＝无）。
        /// 客户端据此从自己的模板里找回同一条 `EffectData` 挂进副本，避免"服务端还能再复制、客户端看不出"。</summary>
        public string CopyRetainedEffectId
        {
            get => _extra?.CopyRetainedEffectId;
            set { if (value != null || _extra != null) Extra.CopyRetainedEffectId = value; }
        }

        /// <summary>本卡是否已发动过能力（每回合重置，简化）。</summary>
        public bool AbilityUsedThisTurn;

        /// <summary>
        /// 【K23】本回合"每能力"使用次数的投影（与 <see cref="UsedAbilityCounts"/> **同序一一对应**）：
        /// EffectId 列表。客户端 `ActivateEligibility.CanActivate` 需要它来判断"每回合一次/两次"是否已用满，
        /// 否则客户端会给出与服务端相反的"可发动"高亮。
        /// </summary>
        public List<string> UsedAbilityIds { get => Extra._usedAbilityIds.Value; set => Extra._usedAbilityIds.Value = value; }
        /// <summary>与 <see cref="UsedAbilityIds"/> 同序的已使用次数（&gt;0 才会下发）。</summary>
        public List<int> UsedAbilityCounts { get => Extra._usedAbilityCounts.Value; set => Extra._usedAbilityCounts.Value = value; }

        /// <summary>
        /// 【A57】本局"每能力"使用次数的投影（与 <see cref="UsedAbilityCountsGame"/> **同序一一对应**）：
        /// "该能力每局游戏只能发动一次"（秘社 MSJC001 行动4）——**不随回合重置**，
        /// 客户端 `ActivateEligibility.CanActivate` 要读同一份真值，否则"本局已用过却仍高亮可发动"。
        /// </summary>
        public List<string> UsedAbilityIdsGame { get => Extra._usedAbilityIdsGame.Value; set => Extra._usedAbilityIdsGame.Value = value; }
        /// <summary>与 <see cref="UsedAbilityIdsGame"/> 同序的本局已使用次数（&gt;0 才会下发）。</summary>
        public List<int> UsedAbilityCountsGame { get => Extra._usedAbilityCountsGame.Value; set => Extra._usedAbilityCountsGame.Value = value; }

        /// <summary>
        /// 【P05·2026-11-13】"本回合中，当**你**赢得**下一次**X时…"的**机会态**投影
        /// （`EffectData.GrantOpportunityId` 登记 / `ConsumeOpportunityId` 消费）。
        /// 与 <see cref="UsedAbilityIds"/> 同款理由：客户端在收集/高亮侧要读同一份真值，
        /// 否则"服务端还有待兑现机会、客户端以为已被消费"。
        /// </summary>
        public List<string> OpportunityIds { get => Extra._opportunityIds.Value; set => Extra._opportunityIds.Value = value; }

        internal ZoneCardRef CopyForLocal()
        {
            var copy = (ZoneCardRef)MemberwiseClone();
            copy._extra = _extra?.Clone();
            copy._magicDomains = _magicDomains.Copy(static x => x.Count == 0 ? null : new(x));
            copy._staticFlags = _staticFlags.Copy(static x => x.Count == 0 ? null : new(x));
            copy._subCategories = _subCategories.Copy(static x => x.Count == 0 ? null : new(x));
            return copy;
        }
    }

    [System.Flags]
    public enum StackImpact { None = 0, Damage = 1, Removal = 2, Shield = 4 }

    public sealed record LibraryAccessSnap(int Seat, int Count, bool CountsAsDraw);

    /// <summary>A deterministic public action bound to a card or an entry in this same stack snapshot.</summary>
    public sealed record StackBoardChangeSnap(ActionVerb Verb, string CardUid, int? CounterIndex,
        bool RequiresSource, bool AlreadyInvalid)
    {
        public string Attribute { get; init; }
        public int Amount { get; init; }
        public string HostUid { get; init; }
        public int AssetSacrificeSeats { get; init; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public StackSweepSnap Sweep { get; init; }
    }
    public sealed record StackSweepSnap(string AreaUid, TargetKind Kind, TargetKind KindAlt, int Side,
        bool IncludeCovert, bool IncludeSource, string MinimumMarker, int MinimumCount)
    {
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public string Filter { get; init; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public TargetRestriction[] Restrictions { get; init; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public string Parameter { get; init; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public List<StackSweepActionSnap> Actions { get; init; }
    }
    public sealed record StackSweepActionSnap(ActionVerb Verb, int Damage, int Trauma, int Unpreventable, bool DependsOnPrior);
    public sealed record StackArrivalSnap(string AreaUid, string HostUid, bool Attachment, bool AlreadyInvalid);
    public sealed record StackAuraGrantSnap(string SourceUid, string TargetUid, string Attribute, int Amount);
    public sealed record StackBoardStepSnap(StackBoardChangeSnap Change, int Group, bool DependsOnPrior,
        int Damage = 0, int Trauma = 0, int Unpreventable = 0, bool RequiresFacingChange = false);

    public class StackEntrySnap
    {
        public int OwnerId;
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        public bool NonResponsive;
        public bool NonResponsiveCoreEntry;
        public StackImpact Impact;
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public StackBoardChangeSnap BoardChange;
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public List<StackBoardStepSnap> BoardSteps;
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public StackArrivalSnap BoardArrival;
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public List<string> TerminationProtectors;
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        public bool IntrinsicTerminationProtection;
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        public bool BoardForecastOpaque;
        public int? FixedTargetDamage;
        public int FixedTargetTrauma;
        public int FixedTargetUnpreventableDamage;
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public string LowestCostDestructionAreaUid;
        public int P1PendingDraw;
        public int P2PendingDraw;
        public int P1PendingTake;
        public int P2PendingTake;
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public List<LibraryAccessSnap> OrderedLibraryAccess;
        public int P1PendingDiscard;
        public int P2PendingDiscard;
        public string EffectText;
        public string EffectId;
        public int? SelectedModeIndex;
        /// <summary>
        /// 【2026-11·堆叠区精确卡文】效果型条目要显示的真实卡文（由服务端 `StackManager.ToSnapshot`
        /// 按"分支 CardText → EffectData.CardText → 来源卡整段卡文"算出）。空＝客户端回退 `EffectText`。
        /// </summary>
        public string EffectCardText;
        public string SourceUid;     // 来源卡 UID（若有）
        /// <summary>true=卡片进堆叠（显示卡面）；false=效果进堆叠（显示文字）。</summary>
        public bool IsCard;
        /// <summary>ResolveKind 枚举值（PlayToArea / Trigger / AreaWon ...），客户端投影重建显示用。</summary>
        public int Kind;

        // ---- 客户端堆叠 UI 对齐单机所需的补充字段（2026-09-05）----
        /// <summary>控制者玩家（堆叠箭头按控制者着色；夺控场景与 OwnerId 不同）。</summary>
        public int ControllerId;
        /// <summary>Kind=AreaWon 时被赢取地区的 UID（客户端据此显示地区卡面）。</summary>
        public string WonAreaUid;
        /// <summary>效果型条目的来源卡模板 UID（客户端据此显示来源卡卡图；空则不显示）。</summary>
        public string SourceTemplateUid;
        /// <summary>
        /// 【2026-10-20】`SourceTemplateUid` 指向的是**秘社卡**（`CouncilCardData`）还是玩家卡。
        /// 秘社卡的卡图不在 `PlayerCards/` 下，客户端拼路径时必须分开（旧实现一律按玩家卡拼 ⇒
        /// 秘社发动效果时堆叠区永远取不到卡图，用户实测"秘社效果入堆叠没有正确显示"）。
        /// </summary>
        public bool SourceIsCouncil;
        /// <summary>
        /// 【2026-11·赢取触发卡图】来源是**地区卡**（`AreaCardData`）——包括赢取地区的 `AreaWon` 条目、
        /// 以及地区卡自身的赢取触发（`AreaWinTrigger`）。
        /// 客户端据此用横版 `AreaCardUI` 显示地区卡面（地区卡 560×400 是横卡，塞进堆叠条目的竖框会严重变形）。
        /// 与 `SourceIsCouncil` 一样，旧服务端不传时默认 false（保持旧行为）。
        /// </summary>
        public bool SourceIsArea;
        /// <summary>
        /// 【2026-10-20】来源卡卡图**精确路径**（服务端按卡表现成路径下发，如秘社卡的
        /// `CouncilCardData.CardImagePath` = `res://Cards/Image/CouncilCards/JC/MSJC016_songwangzhe.webp`）。
        ///
        /// 为什么需要：秘社卡图目录（`CouncilCards/JC`）与秘社卡 UID 前缀（`MSJC`）**不一致**，
        /// 客户端只有 UID 时推不出目录，按前缀拼会得到不存在的
        /// `CouncilCards/MSJC/...`（实测日志直接报 `Resource file not found`）。
        /// 空串＝无（玩家卡依赖 UID 前缀约定，不需要本字段）。
        /// </summary>
        public string SourceArtPath;
        /// <summary>堆叠条目的目标引用（客户端据此绘制"条目 → 目标"箭头）。</summary>
        public StackEntrySnap() : this(new List<StackTargetSnap>()) { }
        internal StackEntrySnap(List<StackTargetSnap> targets) => Targets = targets;
        public List<StackTargetSnap> Targets;

        /// <summary>
        /// 【2026-11-30·秘密计划堆叠脱敏】本条以「**秘密打出**」方式入栈（`StackEntry.PlayFaceDown`）。
        ///
        /// 权威语义：打出者**尚未**公开这张牌是什么 ⇒ 对手只能看到堆叠区里的一张卡背。
        /// 本字段是"是否需要按座位置藏"的输入，由 `SnapshotFilter` 读取；
        /// 服务端内部/测试（viewer&lt;=0）拿到的仍是完整条目。
        /// 旧服务端不下发本字段 ⇒ 默认 false，行为与改动前一致。
        /// </summary>
        public bool PlayFaceDown;

        /// <summary>
        /// 【2026-11-30】该条目**对本次观看者**牌面隐藏（`SnapshotFilter` 已在按座位过滤时脱敏：
        /// `SourceUid` 换成不透明占位、`SourceTemplateUid`/`SourceArtPath`/卡文全部清空）。
        ///
        /// 客户端据此画**卡背**并不提供卡面预览；控制者收到的同一条目 `FaceDown=false`（正常显示牌面）。
        /// </summary>
        public bool FaceDown;

        /// <summary>
        /// 【2026-11-30】来源卡的不透明稳定身份（`CardInstance.StableId`）。隐藏牌面时用它生成
        /// **稳定可复现**的占位 UID（与区域载荷里那条占位一致），使客户端跨快照复用同一个卡背节点。
        /// 不含任何卡牌身份信息，可安全下发。
        /// </summary>
        public int SourceStableId;
        /// <summary>
        /// 【XQ044·2026-11-16】这条是**正在结算、尚未收尾**的条目（"出栈 ≠ 结算完毕"）。
        ///
        /// 服务端由 `StackManager.ToSnapshot()` 追加在列表末尾（＝它原来的栈顶位置）；
        /// 客户端 `ApplySnapshot` 必须把它放进 `Resolving` 槽位而**不**进 `_stack` ——
        /// `Entries`（＝"还有几条待结算"）在服务端与客户端必须逐条相等，否则
        /// "堆叠为空"这类判据（地区赢取、自动推进、投影比对用例）会两边不同口径。
        /// 旧服务端不下发本字段 ⇒ 默认 false，行为与改动前完全一致。
        /// </summary>
        public bool Resolving;

        internal StackEntrySnap CopyForLocal()
        {
            var copy = (StackEntrySnap)MemberwiseClone();
            copy.BoardChange = CopyChange(BoardChange);
            // Steps are immutable records. Only a sweep carries mutable nested collections.
            copy.BoardSteps = BoardSteps?.ConvertAll(s => s?.Change?.Sweep == null ? s :
                s with { Change = CopyChange(s.Change) });
            copy.TerminationProtectors = TerminationProtectors == null ? null : new(TerminationProtectors);
            copy.OrderedLibraryAccess = OrderedLibraryAccess == null ? null : new(OrderedLibraryAccess);
            copy.Targets = Targets?.ConvertAll(x => x?.CopyForLocal());
            return copy;
        }

        private static StackBoardChangeSnap CopyChange(StackBoardChangeSnap change)
        {
            if (change?.Sweep is not { } sweep) return change;
            return change with { Sweep = sweep with
            {
                Restrictions = sweep.Restrictions?.ToArray(),
                Actions = sweep.Actions?.ToList()
            }};
        }
    }

    /// <summary>堆叠条目目标引用的纯数据投影（对应 StackTargetRef）。</summary>
    public class StackTargetSnap
    {
        /// <summary>StackTargetRef.RefKind：0=Card / 1=Area / 2=Player / 3=Hand。</summary>
        public int Kind;
        public string CardUid;
        public int AreaSlotId;
        public string AreaUid;
        public int PlayerId;
        /// <summary>【2026-11-05】这一条目标由谁做出选择（0＝回落条目 `ControllerId`）；
        /// "每位玩家各选一次"类效果（DQ029）据此**逐条**着色（红方选的画红、蓝方选的画蓝）。</summary>
        public int Seat;

        internal StackTargetSnap CopyForLocal() => (StackTargetSnap)MemberwiseClone();
    }

    /// <summary>某地区的势力标记快照（第三批：p1=玩家1标记数，p2=玩家2标记数）。</summary>
    public class AreaMarkSnap
    {
        public string AreaUid;
        public int P1;
        public int P2;
        public int? P1ForClaim;
        public int? P2ForClaim;

        internal AreaMarkSnap CopyForLocal() => (AreaMarkSnap)MemberwiseClone();
    }
}
