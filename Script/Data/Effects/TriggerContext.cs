using System.Collections.Generic;
using Script.Enums;
using Script.Game.Entities;

namespace Script.Data.Effects
{
    public enum GraveyardTriggerMatch
    {
        Any,
        OwnResolvedHandSorcery,
        EnemyFamousDiscardOrDeckEntry,
    }

    /// <summary>发动支付时固定的牌面、地区与横置角色身份，随该次发动入栈。</summary>
    public sealed record ActivationCardPayment(string AreaUid, int? PrintedCost,
        System.Collections.Generic.IReadOnlyList<string> SubCategories,
        string TappedUid = null, int TappedVersion = -1);

    /// <summary>
    /// 【MSBQ01·MS-R01 裁定 B】宿主离场时结附其上的「鲜血」附属引用与入墓后版本号锁：
    /// 宿主离场广播 `OnCardLeft` 时先登记实例，紧接着拆附属进墓地并完成 `BumpVersion` 后由 `ZoneManager`
    /// 回填 `VersionId` 与 `LandedInGraveyard = true`；触发结算时仅将仍在墓地且版本号匹配的对应「鲜血」封入秘社。
    /// </summary>
    public sealed class LeftAttachedCardRef
    {
        public CardInstance Card { get; }
        public string CardUid { get; }
        public int VersionId { get; internal set; }
        public bool LandedInGraveyard { get; internal set; }

        public LeftAttachedCardRef(CardInstance card)
        {
            Card = card;
            CardUid = card?.UID ?? "";
            VersionId = card?.VersionId ?? -1;
            LandedInGraveyard = false;
        }

        public bool MatchesCurrentGraveVersion(CardInstance attachment)
            => LandedInGraveyard && attachment != null && ReferenceEquals(Card, attachment) && attachment.CurrentZone.IsGraveyardLike()
                && attachment.VersionId == VersionId;
    }

    /// <summary>一次死亡的上下文版本，去向落实后由该次死亡更新一次。</summary>
    public sealed class DeathEventVersion
    {
        public DeathEventVersion(CardInstance card, string areaUid, bool wasCharacter, bool wasSacrificed = false)
        {
            OriginZone = card.CurrentZone;
            VersionId = card.VersionId;
            CardUid = card.UID;
            ControllerId = card.ControllerId;
            AreaUid = areaUid;
            WasCharacter = wasCharacter;
            WasCovert = card.IsCovert;
            WasSacrificed = wasSacrificed;
            WasSpirit = card.HadActiveKeywordAtDeath("灵体");
            SubCategories = new System.Collections.Generic.List<string>(card.SubCategoriesAtDeath).AsReadOnly();
            var counters = new System.Collections.Generic.Dictionary<string, int>();
            foreach (var item in card.CountersAtDeath) counters.Add(item.Key, item.Value);
            Counters = new System.Collections.ObjectModel.ReadOnlyDictionary<string, int>(counters);
        }
        public int VersionId { get; internal set; }
        // 进入墓地后 VersionId 会更新为可追踪的墓地版本，死亡时的生效区必须独立保留。
        public CardZone OriginZone { get; }
        public string CardUid { get; }
        public int ControllerId { get; }
        public string AreaUid { get; }
        public bool WasCharacter { get; }
        public bool WasCovert { get; }
        public bool WasSacrificed { get; }
        public bool WasSpirit { get; }
        public System.Collections.ObjectModel.ReadOnlyCollection<string> SubCategories { get; }
        public System.Collections.Generic.IReadOnlyDictionary<string, int> Counters { get; }
        public bool HasSubCategory(string name) => SubCategories.Contains(name);
        public bool HasCounter(string name) => !string.IsNullOrEmpty(name) && Counters.TryGetValue(name.Trim(), out int n) && n > 0;

        internal IReadOnlyList<LeftAttachedCardRef> DetachedAttachments { get; set; }
        // 守秘人的死亡效果保留该次封印退回手牌后的版本。来源复活、再次死亡不改写栈上的旧事件。
        internal IReadOnlyList<(CardInstance Card, int Version)> ReturnedSeals { get; set; }
    }

    /// <summary>
    /// 触发事件的上下文载体：业务点 Emit(GameEvent, TriggerContext) 时携带，
    /// 供 TriggerRegistry 做条件判定与构建 StackEffectInstance 使用。
    /// 新增时机若需新上下文，直接在此类追加属性即可，不影响旧字段。
    ///
    /// 字段语义约定（务必遵守，否则条件判定会取错卡）：
    ///  - ContextCard = "事件的宾语/被作用对象"，即触发条件要检查的那张卡。
    ///    例：OnCardPlayed → 刚被打出的卡；EnterTrigger → 进场卡结附/指定的目标卡（可为 null）。
    ///  - SourceCard  = "事件的主语/引发者"，即引发该事件的卡本身。
    ///    例：EnterTrigger → 刚进场的那张卡；OnCardDied → 死亡的那张卡。
    ///  - 反应类事件（OnCardPlayed）二者可同为"被打出的卡"：它既是引发者也是被检查对象。
    /// </summary>
    public class TriggerContext
    {
        internal SecretDuelReturn DuelShownReturn { get; set; }
        internal StackEntry CausePlay { get; set; }

        /// <summary>暗藏者由效果直接现身产生的打出事实。没有可被终止的独立打出条目。</summary>
        public bool PlayedByEffectReveal { get; set; }

        /// <summary>触发上下文卡（事件宾语，如"刚被打出的卡"，供反应触发条件判定 PlayedSorcery 等）。</summary>
        public CardInstance ContextCard { get; set; }

        /// <summary>触发来源卡（事件主语/引发者，如进场触发的"刚进场的卡"、死亡触发的"死亡卡"）。</summary>
        public CardInstance SourceCard { get; set; }

        /// <summary>同一批实际弃掉的手牌。旁观效果仍只使用首张和 ExtraInt。</summary>
        internal System.Collections.Generic.IReadOnlyList<CardInstance> DiscardedCards { get; set; }

        /// <summary>
        /// 【2026-11-28·成为目标】**引发事件的"另一张牌"**——目前只有 `OnBecomeTarget` 会填：
        /// 值为**指定了目标的那个牌**（`SourceCard`/`ContextCard` 此时是被指定的目标卡）。
        ///
        /// 为什么不能复用 `ContextCard`：那个字段是"事件主体"（被指定的卡），
        /// 而卡文要求同时筛"**事件卡**是什么"（CQ007「敌方**事务牌**」）。
        /// 而 `EventCardIsAttachHost`（CQ022「受此结附的角色」）判的是"宿主是不是事件主体"——
        /// 若把事件卡塞进 `ContextCard`，那条门禁就会变成"宿主是被打出的牌"，永远不成立。
        /// 故两者分开：**主体进 ContextCard、事件卡进 CauseCard**。
        ///
        /// 消费侧：`TriggerRegistry.MatchesEventCardGate` 取 `CauseCard ?? EffectiveContextCard` 作事件卡
        /// ⇒ 其它时机（CauseCard 恒 null）行为逐字不变。
        /// </summary>
        public CardInstance CauseCard { get; set; }
        public DeathEventVersion DeathVersion { get; set; }

        /// <summary>
        /// 【SYS-01 补项·2026-11-24】本事件所属"同时死亡批次"的**离场前事实快照**（null＝非死亡批次）。
        ///
        /// 消费者＝触发收集器（`TriggerRegistry.HandleEvent`）：对**非事件主体**的候选卡，
        /// 生效区/横置/暗藏/控制者按这份快照判，而不是按实时值——同批已经离场的监听者
        /// 因此保有"该批原本有效的监听资格"（契约见《卡文落地十问》§10.2 末段）。
        /// </summary>
        public DeathBatchSnapshot DeathBatchListeners { get; set; }

        /// <summary>目标地区 UID（如赢区触发的"被赢取地区"、进场触发的"进入的地区"）。</summary>
        public string TargetAreaId { get; set; }

        /// <summary>
        /// 引发该事件的玩家 Id（如打出卡的玩家、回合归属玩家、赢取地区的玩家）。
        /// 约定：-1 表示"无归属/系统事件"（如 ManeuverTrigger 这类不由单个玩家引发的窗口事件）。
        /// 供触发条件做敌我判定（如"当对手打出…"）使用。
        /// </summary>
        public int TriggeringPlayerId { get; set; } = NoPlayer;

        /// <summary>TriggeringPlayerId 的"无归属"哨兵值。</summary>
        public const int NoPlayer = -1;

        /// <summary>
        /// 【XQ010·2026-11-09 用户裁定】事件的**致因玩家**（谁"逼成"了这件事），与
        /// <see cref="TriggeringPlayerId"/>（**执行者**）区分：
        ///  · 弃牌例：`TriggeringPlayerId`＝**弃牌者**（手牌拥有者），`CausePlayerId`＝**效果控制者**
        ///    （「对手的卡牌或能力令你弃掉」⇒ 这里是对手）；
        ///  · 无致因（规则自身造成，如回合结束手牌上限、自己付费弃牌）⇒ `NoPlayer`。
        /// 消费者：谓词 `DiscardCausedByEnemy`（XQ010）。
        /// </summary>
        public int CausePlayerId { get; set; } = NoPlayer;

        /// <summary>是否存在明确的致因玩家。</summary>
        public bool HasCausePlayer => CausePlayerId != NoPlayer;

        /// <summary>
        /// 【S04·2026-12-03】入墓事件的**致因**（`OnEnterGraveyard` 专用，其余事件保持 `Unknown`）。
        ///
        /// 为什么必须由事件携带而不是收集时现算：收集发生在入墓**之后**，那时既没有"结算中的效果"上下文，
        /// 也读不到"它当初是被谁弄进去的"。传闻类效果要区分"效果结算或支付代价"与"规则弃牌 / 普通搬运"，
        /// 唯一可靠的时点就是入墓那一刻（`ZoneManager.MoveToGraveyard` 的 `cause` 形参）。
        /// </summary>
        public global::GraveyardEntryCause GraveyardCause { get; set; }
            = global::GraveyardEntryCause.Unknown;

        /// <summary>
        /// 【S04·2026-12-03】入墓是否由**效果造成**（`OnEnterGraveyard` 专用）。
        ///
        /// 与 <see cref="GraveyardCause"/> 正交：`Discard` 既可能是效果弃牌（true）也可能是规则弃牌（false），
        /// 支付弃牌代价使用 `DiscardCost`，此字段仍为 false。
        /// </summary>
        public bool GraveyardByEffect { get; set; }

        /// <summary>打出或弃牌的玩家，或来源牌库的拥有者。入墓后卡的控制者可能已重置。</summary>
        public int GraveyardOriginPlayerId { get; set; } = NoPlayer;

        /// <summary>手牌或牌库中的事件卡在这次移动前具有传闻。</summary>
        public bool WasFamousBeforeGraveyardEntry { get; set; }

        /// <summary>是否存在明确的引发玩家。</summary>
        public bool HasTriggeringPlayer => TriggeringPlayerId != NoPlayer;

        // ==================== 【隐秘对抗·2026-11-10 用户口径】「隐秘：」段的参与者 ====================
        // 卡文形态：「隐秘：+2，在**本次**隐秘对抗后，将你牌库顶的一张牌置于本方墓地」（WM061）。
        // 「隐秘：」开头的整段效果**只在"这张卡被用于隐秘对抗"时成立** —— 即它必须是本次对抗的
        // **展示牌**之一；不是"任何一次隐秘对抗结束时场上所有同名卡都触发"。
        //
        // 为什么必须由事件上下文携带（不能靠收集时扫场上）：
        //  ① 展示牌来自**手牌**，对抗结束按规则**先回牌库底**（`SecretDuelReturnShownToBottom`）
        //     ⇒ 广播时它已经在 `CardZone.Deck`，而 `TriggerRegistry` 的常规扫描只遍历场上实例，
        //     牌库里的那张**永远扫不到**（＝效果静默永不触发）；
        //  ② 反方向也不行：场上结算成"任何一次对抗结束全场同名卡都触发"（静默多触发，日志全正常）。
        // 因此由 `SecretDuelApplyRewardAndFinish` 把**本次的实际展示牌**带进来，收集侧**只扫这两张**。

        /// <summary>
        /// 【隐秘对抗·2026-11-10】**本次隐秘对抗的展示牌**（按座位顺序，至多 2 张）。
        /// `null` ＝本次事件未携带参与者信息（旧调用/其它时机）⇒ 收集侧回退到常规场上扫描；
        /// 空表 ＝携带了但确实没有展示牌 ⇒ **一张都不收集**（fail-closed）。
        /// 仅对 `GameEvent.OnSecretDuelEnded` 有意义，其它时机忽略本字段。
        /// </summary>
        public System.Collections.Generic.List<CardInstance> SecretDuelShown { get; set; }

        public bool IsFirstSecretDuelWinThisTurn { get; set; }
        public string LethalStrikeSourceUid { get; set; }

        /// <summary>本卡是否是本次隐秘对抗的展示牌之一（「隐秘：」段的唯一门禁）。</summary>
        public bool IsSecretDuelParticipant(CardInstance card)
        {
            if (card == null || SecretDuelShown == null) return false;
            foreach (var c in SecretDuelShown)
                if (c != null && ReferenceEquals(c, card)) return true;
            return false;
        }

        /// <summary>附加整数参数（如回合号、标志数量），扩展用。</summary>
        public int ExtraInt { get; set; }
        /// <summary>在行为发生时捕获的朝向，不能依赖离场复位后的当前态。</summary>
        public bool EventWasFaceDown { get; set; }
        public bool IsFirstMarkerThisTurn { get; set; }

        /// <summary>
        /// 【WM006·2026-11-17】**本次抓牌是否发生在抓牌步骤**（`TurnManager.TurnPhase.StartDraw`）。
        ///
        /// 卡文依据：WM006④「当对手**在非抓牌步骤**抓牌时…」——只靠 `OnDraw` 无法区分
        /// "步骤抓牌"与"效果抓牌"（两者走同一个广播入口），需要在**广播那一刻**把阶段事实带下去。
        /// 取值时点＝`TriggerEmitPoints.OnDraw` 由 `TurnManager` 传入（当时阶段），
        /// **不在收集/结算时回读 `CurrentPhase`**：那时阶段可能已经推进（响应窗口、续算挂起）。
        /// 消费方：`EffectData.NotInDrawStepOnly`（收集期过滤）；其余时机/旧调用点缺省 false（＝非步骤抓牌）。
        /// </summary>
        public bool IsDrawStepDraw { get; set; }
        /// <summary>实际封印宿主引用；ExtraString 的 UID 约定不变。</summary>
        public CardInstance SealedHost { get; set; }

        /// <summary>【BQ 批4A·BQ030】附属结附落地时的宿主引用（结附地区时为 null；`OnAttached` 专用）。</summary>
        public CardInstance AttachHost { get; set; }

        /// <summary>封印移动清除持续授予之前，被封印牌是否具有有效灵体关键词。</summary>
        public bool WasSpiritBeforeSeal { get; set; }

        /// <summary>
        /// 【S06·2026-11-14】**封印宿主的事件事实锁**（UID ＋ 封印发生时的版本 ＋ 锁定点）。
        ///
        /// 为什么必须有：`SealedHost` 是**实时引用**，而 JC100/JC110 的"该角色"是**事件里的那个宿主**。
        /// 宿主被响应回手/换身份/换控制者之后，`Source.SealedBy` 可能已变或已空：
        ///  · 变了 ⇒ 旧触发把减防/横置落到**另一个身份**上（看起来"还生效"，最难查）；
        ///  · 空了 ⇒ 解析回落 `target`（＝封印卡自己）⇒ 减防落到封印卡身上。
        /// 故在**封印动作发生那一刻**（`TriggerEmitPoints.OnSealed`）锁一次，跨入栈/挂起/续算携带，
        /// 生效前用 `LockedCardRef.Check` 复核；不符即失败（**不重选新宿主、不回落来源**）。
        /// 旧数据缺本字段 ⇒ `null`/未锁定 ⇒ 走原有实时解析（兼容路径）。
        /// </summary>
        public Script.Data.Effects.Contracts.LockedCardRef SealedHostRef { get; set; }


        /// <summary>
        /// 附加字符串参数（扩展用）：用于承载"标志/计数器类型名"（`OnMarkerPlaced`）、
        /// "离开去向区名"（`OnCardLeft`）等文本上下文，避免为每个新时机再加字段。
        /// </summary>
        public string ExtraString { get; set; }

        /// <summary>
        /// 【BH 批4·BH010/011/055】标志放置的来源能力标签（`OnMarkerPlaced` 专用，缺省空串）：
        /// 由 `EffectEngine.PlaceToken` → `AreaManager.AddPowerMark` → `TriggerEmitPoints.OnMarkerPlaced` 透传
        /// （如 `PlacementDedupTags.WeiMing` / `PlacementDedupTags.Renown` / `PlacementDedupTags.ZhiMou`）。
        /// 供 `TriggerRegistry` 按 `EffectData.RequiredPlacementSourceTags` 区分「因威名/声望能力放置」与普通放置，
        /// 同时防止 `BH010` 额外放置（无威名来源标签）引发无限循环。
        /// </summary>
        public string PlacementSourceTag { get; set; } = "";

        /// <summary>
        /// 【NP40·2026-11-17】本次事件**不应**再收集的那一条效果，写成 `"卡UID#EffectId"`。
        ///
        /// 用途：CQ023 断钢剑「每当在受此结附的角色上放置一个指示物标志时，额外放置一个相同类别的
        /// 指示物标志。**FAQ：断钢剑的强制触发能力不会被其自身的强制触发能力触发。**」
        /// —— 复制动作本身也会「放置标志」⇒ 会再触发它自己，无功夫就是无限循环。
        ///
        /// 为什么是"精确到一条效果"而不是"整条事件不发"：FAQ 只说**它自己**不被自己触发；
        /// 其它卡监听"当有标志被放置时"**照常该触发**（标志是真的被放下了）。
        /// 整条事件抑制属于过度抑制 —— 会静默吃掉别人的反应触发，且从日志上完全看不出来。
        /// </summary>
        public string SuppressEffectKey { get; set; }

        // ==================== 触发时场景快照（"触发不看当前场景"语义） ====================
        // 规则：触发效果只判"触发条件是否满足过"，**不看来源卡此刻身在何处**；
        // 但收集触发时会做"来源卡是否在其生效区"的判定，若直接用 `card.CurrentZone` 会误杀以下两类：
        //  ① 死亡触发：卡在**进入墓地之后**才有触发窗口（死亡处理完才广播）→ 角色卡（默认生效区=争夺区）
        //     会被判"不在生效区"而整条丢触发；
        //  ② 进场即死：卡进场后被持续效果立即消灭，进场触发窗口打开时它已在墓地 → 同上丢失。
        // 因此由发点把"**触发条件满足那一刻**的来源场景"带进上下文，收集侧与结算侧都以它为准。

        /// <summary>触发条件满足时，来源卡所在的**区域**（null=未快照，回退实时 CurrentZone）。
        /// 仅对"事件主体卡"（`SourceCard`）生效：旁观者（反应类）仍按实时区域判定。</summary>
        public Script.Enums.CardZone? SourceZoneAtTrigger { get; set; }

        /// <summary>
        /// 【传闻·2026-11-09 用户口径】来源卡**进入本区域之前**所在的区（`null`＝未快照/未知）。
        ///
        /// 与 <see cref="SourceZoneAtTrigger"/> 的区别：那个是"**触发那一刻**它在哪"（进入墓地触发＝墓地），
        /// 本字段记的是"**从哪进来的**"。传闻要判的就是这条：
        /// 「带传闻的卡**被从手牌或牌库**置入墓地时触发」——只看触发时的区永远成立（都在墓地），
        /// 必须知道来源区才能区分"从手牌/牌库丢的"与"本来就死在墓地的"。
        /// 消费者：`FamousKeywordRule`（传闻）。
        /// </summary>
        public Script.Enums.CardZone? PreviousZone { get; set; }

        /// <summary>此牌作为闪烁宿主的附属，因本次闪烁进入墓地；由入墓发点捕获，不在结算时重查。</summary>
        public bool EnteredGraveyardByHostFlicker { get; set; }

        /// <summary>触发条件满足时，来源卡所在的**地区 UID**——即"本地区"语义的唯一基准
        /// （死亡＝死亡时所处地区；进场＝进入的地区；机动＝移动到的地区；离场＝离开前所在地区）。
        /// 空=未快照（回退实时 ZoneDetailId）。</summary>
        public string SourceAreaAtTrigger { get; set; }

        // ==================== 【CQ-F10】离场前快照（OnCardLeft 专用） ====================
        /// <summary>是否携带离场变更前捕获的事实快照（角色资格/暗藏状态/控制者/标志）。</summary>
        public bool HasLeaveSnapshot { get; set; }
        /// <summary>离场前是否为争夺区正面角色。</summary>
        public bool LeftWasCharacter { get; set; }
        /// <summary>离场前是否为争夺区暗藏者。</summary>
        public bool LeftWasCovert { get; set; }
        /// <summary>离场前的控制者座位（＞0 有效）。</summary>
        public int LeftControllerId { get; set; } = NoPlayer;
        /// <summary>离场前（翻面清标志 / 入墓复位之前）卡上标志数量快照。</summary>
        public System.Collections.Generic.Dictionary<string, int> LeftCounters { get; set; }

        /// <summary>【MSBQ01·MS-R01 裁定 B】本方角色离场时结附其上的名为「鲜血」的附属实例与入墓后版本号快照。</summary>
        public System.Collections.Generic.List<LeftAttachedCardRef> LeftAttachedBloodRefs { get; set; }

        // ==================== 【CQ-F02·NP09】牌库入墓批次事实 ====================
        /// <summary>同一次牌库入墓动作中实际从牌库进入墓地的卡牌列表（`OnDeckCardsEnteredGraveyard` 专用）。</summary>
        public System.Collections.Generic.List<CardInstance> BatchCards { get; set; }

        /// <summary>
        /// 条件判定用的"被检查对象"：优先 ContextCard，缺省回落到 SourceCard。
        /// 用于 EnterTrigger 这类"无结附目标时 ContextCard 为 null"的场景，
        /// 使条件谓词仍能拿到进场卡本身而非 null。
        /// </summary>
        public CardInstance EffectiveContextCard => ContextCard ?? SourceCard;

        public override string ToString()
            => $"TriggerContext[ctx={ContextCard?.PlayerTemplate?.CardName ?? "null"}, "
             + $"src={SourceCard?.PlayerTemplate?.CardName ?? "null"}, "
             + $"area={TargetAreaId ?? "null"}, byP{Script.IO.WebSafeText.Int(TriggeringPlayerId)}, "
             + $"extra={Script.IO.WebSafeText.Int(ExtraInt)}]";
    }
}
