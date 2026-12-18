using System.Collections.Generic;
using System.Threading.Tasks;

namespace Script.Net
{
    /// <summary>
    /// 【统一决策接口】核心规则层唯一的"需要玩家决策"抽象（单机/联机共用契约）。
    ///
    /// 规则结算引擎（EffectEngine / TurnManager）遇到"等待玩家选择"时，不应阻塞线程去等本地 UI，
    /// 而应挂起当前结算上下文、向目标玩家发起一个 ChoiceRequest、await 其 ChoiceResult 回来后续算。
    ///
    /// 决策语义一律以单机模式为准：
    /// - 单机：不注入本接口（InputGateway == null），核心走本地 （已删除的）IGameUIHooks / ITriggerView 的同步窗口路径
    ///   （现有行为不变，向后兼容）。
    /// - 联机：服务端注入 NetworkInputGateway，把同一份 ChoiceRequest 经网络下发客户端、await 回包续算。
    ///
    /// 实现：
    /// - NetworkInputGateway：联机服务端，经 INetTransport 下发/回收。
    /// - AutoInputGateway：测试用预设答案。
    ///
    /// 【2026-10-27】原 `LocalInputGateway`（包装 `（已删除的）IGameUIHooks` 的兼容桥）已删除：全仓零引用，
    /// 且 23 种 Kind 只真实现 `PayOrTap`。**本接口是唯一的生产决策通道**；`（已删除的）IGameUIHooks`
    /// 仅剩测试桩在用（正在按 §批4 计划迁移出去）。
    ///
    /// 纪律：规则层只依赖本接口，绝不在 Controller 内 new UI 类或 await Godot 节点。
    /// </summary>
    public interface IInputGateway
    {
        /// <summary>
        /// 向指定玩家请求一个选择，返回当该玩家回应后的结果。
        /// 实现可同步返回（Auto/Local）或真正异步等待网络（Network）。
        /// </summary>
        Task<ChoiceResult> RequestChoice(int playerId, ChoiceRequest req);
    }

    public enum ChoiceLossKind { None, Discard, Sacrifice, Seal, Trauma, Destroy }

    public class ChoiceRequest
    {
        public enum Kind
        {
            PayOrTap,          // JC068 准备维护：支付 N / 横置二选一
            SelectTarget,      // 选目标（触发/效果）
            SelectHandCard,    // 【P2】从手牌中选一张（弃牌；JC114 由施术者从对手手牌中指定；封印取手牌）
            SelectDeckCard,    // 【P2】从牌库中选一张（检索取牌；候选随 OptionCardRefs 下发，因牌库对双方不可见）
            SelectTriggerOrder,// 触发排序窗口
            ForceChoice,       // 强制二选一/多选一
                               //   【2026-09 起亦用于】触发入堆叠前的"**是否支付 N**"（`EffectData.OptionalPayCost`，
                               //   见 `TurnManager.EnsureOptionalPayThenPushAsync`）：`OptionUids` 用哨兵
                               //   `__optpay_yes`/`__optpay_no`，`OptionLabels` 给出按钮文案（"支付 N"/"不支付"），
                               //   `ForceChoice=true` ⇒ 面板（`BuildOptions`）**不追加"取消"按钮**，
                               //   严格只有两个选项；回包 `SelectedUid`；取消/非法 → 按"不支付"（fail-closed）。
            Concede,           // 认输
            CombatInvestigation,// 调查对抗：胜者分配牌库顶 X 张（OptionUids=候选卡，Amount=X）
            CombatStrength,    // 战斗对抗：败者分配 Amount 点伤害（OptionUids=合法承伤目标）
            TieBreak,          // 先手破平确认（确认=回 Cancelled=false；取消=回 Cancelled=true）
            CurbMarks,         // 【P4】遏制X：被遏制者按地区分配 X 次「移除本方势力标志」
                               //   （OptionUids=地区 UID，OptionMaxAmounts=每地区上限，Amount=X；
                               //    回包 SelectedUids/SelectedAmounts 同序表达"某地区移除几个"）
            Prediction,        // 【P4】预测X：检视牌库顶 X 张，任意数量置顶/底
                               //   （OptionUids=这 X 张牌，OptionCardRefs=展示引用，Amount=X；
                               //    回包 SelectedUids=置于牌库顶的牌（有序），未列出的按原序置底——与调查对抗同口径）
            SelectZoneCard,    // 【K14】选"区域牌堆里的牌"作为目标（墓地/手牌）：
                               //   OptionUids=候选卡，OptionCardRefs=展示引用（这些卡不在场上、没有 CardUI，
                               //   故客户端走**通用决策面板的按钮式选卡**，而非"场上点选"）；回包 SelectedUid
            MultiTargetSlot,   // 【K15】多目标槽位的**逐槽**选择（服务端驱动）：
                               //   SlotIndex/SlotCount/SlotLabel/SlotOptional 描述当前槽；
                               //   OptionUids=该槽当前合法候选（地区槽＝地区 UID；卡槽＝卡 UID），
                               //   OptionCardRefs=卡槽候选的展示引用，OptionLabels=候选显示名（与 OptionUids 同序）；
                               //   OrderContextId=本次多目标选择的上下文 id（客户端据此复用同一面板）；
                               //   回包：SelectedUid＝选中项；**空串＋Cancelled=false＝该槽留空**（可留空的槽）；
                               //   Cancelled=true＝取消整次打出
            ConfirmTargets,    // 【K15】多目标**确认面板**（用户 2026-09 口径：确认后才把效果加入堆叠）：
                               //   OptionLabels=逐槽摘要（如"目标地区=地区2"），OptionUids=已选卡目标（可空），
                               //   OptionCardRefs=已选卡的展示引用；
                               //   回包：Confirmed=true＝确认；false/Cancelled=true＝取消（不打出）
            FieldMultiPick,    // 【2026-09 用户口径 JC062/JC021】多目标**一次性整窗选择**（服务端聚合下发）：
                               //   与单机 `Arena.TryPromptFieldMultiPick` **同款交互与文案**——"一个窗 + 场上高亮 +
                               //   左键选择/右键取消 + 确认/取消"（`MultiTargetSlots.ClassifyShape == FieldMultiPick` 的形状才走本请求）：
                               //   · OptionUids/OptionCardRefs/OptionLabels ＝ 全部**卡槽**候选（各未占用槽候选的并集）；
                               //   · OptionAreaUids ＝ **地区槽**候选（地区 UID）；
                               //   · MultiCardLabel/MultiAreaLabel ＝ 两组标题文案（如"目标暗藏者"／"目标角色"＋"目标地区"）；
                               //   · MultiMaxCards/MultiMaxAreas/MultiMinCards/MultiAreaRequired ＝ 上限/下限/地区是否必选；
                               //   · MultiSameControllerOnce ＝"每个玩家场上的角色至多 1 个"（JC021 口径）；
                               //   回包：SelectedUids＝已选**卡**（有序）、SelectedAreaUids＝已选**地区**；
                               //        Cancelled=true＝取消整次打出。
                               //   口径：本请求的"确认"**就是最终确认** ⇒ 不再另发 `ConfirmTargets` 面板（与单机一致）。
            NumberInput,       // 【K11】数值输入框（"你可以支付N" / "选择一个数字" / "展示任意数量"）：
                               //   NumberMin/NumberMax/NumberDefault＝输入范围与初值；
                               //   OptionLabels[0]/OptionTexts[0] 可携带确认/取消按钮文案；
                               //   回包：SelectedAmounts[0]＝玩家输入的数字；Cancelled=true＝取消（如"不支付"）
            InspectCards,      // 【P3·H】检视（**私密**）：把被检视卡的面**只下发给检视者本人**，
                               //   OptionCardRefs=被检视卡的展示引用（服务端按座位寻址，天然只有该玩家能看到）；
                               //   回包：Cancelled=false＝已查看（客户端面板"确认"），Cancelled=true＝放弃查看
            SelectEffectMode,  // 【K16】模式分支："选择一项"（卡文"选择一项：·… ·…"）：
                               //   OptionLabels=各模式名（如"将目标角色潜伏"），Amount=模式数；
                               //   回包：SelectedIndices[0]＝选定模式下标（0-based）；Cancelled=true＝取消整次打出。
                               //   口径：模式在**打出时选定、付费之前**，入堆叠后不可更改。
            SelectPlayer,      // 【K24】玩家目标（"目标玩家/目标对手"）：
                               //   OptionPlayerIds=候选玩家号（升序，如 [2]），Prompt=提示；
                               //   回包：SelectedPlayerId＝选中的玩家号；Cancelled=true＝取消（该触发不入堆叠）。
                               //   口径：玩家不是场上的卡节点 → 独立选择窗口；目标**入堆叠时锁定**。
            SelectActivationCost, // 【P2·联机】**激活代价选择**（与单机 `Arena.BeginActivateWithSacrifice` /
                               //   `BeginActivateWithCounterCostChoice` / `BeginActivateWithCounterCostAllocation`
                               //   三套窗 **1:1** 对应；客户端用 `OnlineActivationChoiceWindow`＝单机 `ActivationChoiceWindow` 的联机孪生）：
                               //   · OptionUids=候选卡 UID；OptionLabels=与候选同序的按钮文案（服务端组装，如"牺牲 X"/
                               //     "从 X 上移除 1 个标志（已选 0 / 共 2）"）；
                               //   · Amount = **固定数量模式**下需要移除的标志数（>0）；**逐卡分配模式**传 ≤0（总量由玩家自选、至少 1）；
                               //   · OptionMaxAmounts = 逐卡分配模式：与候选同序的"该卡当前标志数"（客户端据此显示 `已选/共`）；
                               //   · ForceChoice=true（必须选一个或取消整次激活）；
                               //   回包：固定/单张模式 → SelectedUid；逐卡分配模式 → SelectedUids + SelectedAmounts（同序、>0 项）；
                               //        Cancelled=true ＝取消（**不发动**，不付任何代价）。
            SelectHandCards,   // 【K10·额外费用·JC081】"展示任意数量的手牌"（多选）：
                               //   OptionUids=候选手牌 UID（＝打出者当前手牌），OptionCardRefs=展示引用，
                               //   OptionLabels=与候选同序的显示名（含"（合格 -1）/（不合格）"标记），
                               //   NumberMax=最多可选张数（＝候选数），ForceChoice=false（允许"一张都不展示"）；
                               //   回包：Confirmed=true ＋ SelectedUids=**已选（有序）**的牌（**可空**＝不展示、全额支付）；
                               //        Cancelled=true ＝取消整次打出（不扣任何费用）。
                               //   口径（A22/A23）：不展示＝没有减免但照样能打出；取消＝不打出、卡不入堆叠、不扣费。
            SelectMulligan,    // 【开局·调度步骤】发完起手手牌后、第一回合开始前，双方各选择**任意数量**手牌调度：
                               //   OptionUids=该玩家当前全部手牌 UID，OptionCardRefs=展示引用，
                               //   NumberMax=可选上限（＝候选手牌数），ForceChoice=false（允许"一张都不换"）；
                               //   回包：Confirmed=true ＋ SelectedUids=**已选**的牌（可空）；
                               //        Cancelled=true ＝视同未选（等价空选择，**不阻塞开局**）。
                               //   服务端等**双方**都回包后统一结算：所选牌置牌库底 → 从牌库顶抽等量 → 洗牌。

            /// <summary>
            /// 【XQ 批M·2026-11-04】**选择指示物类别**（XQ021 臣服于命运「在其上放置一个**相同类别**的指示物标志」）：
            /// 目标身上有**多种**指示物时，"相同类别"指哪一种由**玩家**选（用户 2026-11-04 口径：
            /// "指示物需要的新玩家选择窗 ui 上列举所有可选指示物即可"）。
            ///
            /// · `OptionLabels` ＝ 目标身上**当前数量 &gt; 0** 的全部指示物名（同序、去重）；
            /// · `OptionUids` **留空**——指示物不是卡，没有 UID，不要拿名字冒充 UID；
            /// · `ForceChoice=true`（必须选一个；取消＝该效果不发动）。
            /// 回包：`SelectedUid` ＝ 选中的**指示物名原文**（客户端原样回传 `OptionLabels` 里的那个字符串）。
            /// </summary>
            SelectCounter,

            /// <summary>
            /// 【XQ 批M·2026-11-04】**卡名输入**（XQ026 通缉令「进场触发：说出一个角色牌名称」）：
            /// 输入框 + 模糊匹配下拉（用户 2026-11-04 口径："输入卡名在下拉窗模糊匹配卡名，点击自动填入卡名，
            /// 点击输入框内确认按钮完成卡名选择"）。
            ///
            /// · `OptionLabels` ＝ 候选卡名（本局全部**角色牌**名，去重 + 字典序）；
            /// · `OptionUids` **留空**——卡名不是卡实例，没有 UID；
            /// · `ForceChoice=true`（必须说一个；取消/说了不在候选里的名字＝该效果不发动，fail-closed）。
            /// 回包：`SelectedUid` ＝ 说出的**卡名原文**。
            /// </summary>
            TextInput,

            /// <summary>
            /// 【6-1·2026-11-08】**归位顺序**（赢取地区后"区内卡回各自牌库底"的顺序，规则书第 3 步原文：
            /// "将所有原本位于该地区的角色和附属牌置于其所属玩家的牌库底（**这些牌的顺序由其拥有者决定**）"）。
            ///
            /// · 服务端按**座位**分别下发：每个玩家只会收到**自己拥有**的候选卡（对手的卡一张都不下发），
            ///   双方各答一包、互不可见；
            /// · `OptionUids` ＝ 该玩家的候选卡 UID（**按当前场上顺序**给出，作为默认次序）；
            /// · `OptionCardRefs` ＝ 同序展示引用（决策等待期间不推快照，展示所需实例必须随请求下发）；
            /// · `OptionLabels` ＝ 同序卡名（客户端兜底面板用；卡面重建失败时仍能列名）；
            /// · `Amount` ＝ 候选数；`ForceChoice=false`（可以让窗）；`OrderContextId` ＝ 本次地区赢取的上下文 id
            ///   （双方两包共用，客户端据此把两个窗归到同一次赢取）。
            ///
            /// 回包：`SelectedUids` ＝ **已排好的卡 UID（有序，界面左→右 ＝ 牌库底组内从顶到底）**；
            ///       未列出的卡由服务端按**原场上顺序**追加到末尾（防丢牌，与 `Prediction` 同口径）。
            /// 无有效决策（`Cancelled=true` / 网关异常）⇒ 整组按原序归底（fail-open）。
            ///
            /// 注：**排序单位＝区内独立顶层条目**（角色 / 暗藏者 / 结附**地区**的附属）；
            /// 结附于**角色**的附属随宿主连带回底，不单独参与排序（其顺序由宿主决定）。
            /// 带「撤回」能力的卡回 OWNER 手牌、封印卡回 OWNER 手牌 ⇒ 两者都不进候选。
            /// </summary>
            DeckBottomOrder,

            /// <summary>
            /// 【NP79·2026-11-21】**按地区分配一个总量**（CQ014②「在至多三个目标地区上生成至多三个邪教徒角色指示物」）。
            ///
            /// 与 `CurbMarks` 的关系：两者是**同一个窗形**（场上高亮地区 + 左键 +1 / 右键 −1 + 确认），
            /// 但语义不同，故单开一种 Kind 而不是给 `CurbMarks` 打补丁：
            ///  · `CurbMarks` ＝**恰好** X 个（遏制：必须移除满 X，服务端按 X 补齐）；
            ///  · 本 Kind ＝**至多** `Amount` 个、**至少** `AmountMin` 个（生成：玩家可以只生成 1 个，
            ///    卡文写的是「至多三个」；`AmountMin` 的由来是卡文没有「可以」⇒ 至少要做一次）。
            ///
            /// 字段：`OptionUids`＝候选地区 UID（按地区序号）；`OptionMaxAmounts`＝每地区上限（与之一一对应）；
            /// `Amount`＝合计上限；`AmountMin`＝合计下限；`AmountIsMax=true`（本 Kind 恒为 true）。
            /// 文案由服务端给出（客户端不猜）：`WindowTitle`／`AmountVerb`／`AmountObject`／`ConfirmLabel`。
            /// 回包：`SelectedUids` ＋ `SelectedAmounts`（同序、只列 &gt;0 项）；`Cancelled=true` ＝放弃分配
            /// （服务端按"至多"语义的最小合法量确定性兜底，绝不让这条动作白做）。
            /// </summary>
            AreaAllocation,
        }

        /// <summary>请求唯一标识，用于服务端将回包与挂起请求匹配（correlation id）。</summary>
        public string RequestId;
        public int PlayerId;
        public bool BeforeOpeningHand;
        public Kind RequestKind;
        public string Prompt;
        public string SourceUid;                 // 发起方卡 UID
        /// <summary>
        /// 【A2 延伸·2026-10-29】发起本请求的**那一条效果**的 `EffectId`（卡内唯一，见判据⑳）。由发起方**自报**。
        ///
        /// 为什么必须自报，而不是事后推断：`SourceUid` 只说明"哪张卡"，同卡多条效果时
        /// （JC065/JC114/JC117/JC119）事后反查只能靠"卡内是否只有一条效果"来猜——
        /// 2 条以上就**拒绝猜**（`ChoiceProbe.ResolveFromTemplate`），于是这些期望只能标"Kind 待确认"。
        /// 现在由发起方在构造时给权威值：`EffectEngine` 自动补 `_currentEffectData.EffectId`，
        /// `TurnManager` 补 `t.EffectDataRef.EffectId` / `ability.EffectId`。
        ///
        /// 兼容：旧服务端不下发 ⇒ 空串 ⇒ 探针退回原反查逻辑（行为不变，不静默丢归因）。
        /// </summary>
        public string SourceEffectId;
        /// <summary>需要选择移动目的地时，实际移动的卡实例。</summary>
        public string MovingCardUid;
        /// <summary>饮血选择对应的场上接收者。效果来源可以是另一张卡。</summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public string DrinkBloodRecipientUid;
        /// <summary>封印选牌窗口中已经锁定的宿主。</summary>
        public string SealHostUid;
        public ZoneCardRef SearchPayload;
        public bool FreePlayTarget;
        public int? SelectedModeIndex;
        // Maps the displayed choices back to their printed modes when earlier picks were removed.
        public List<int> ModeOptionIndices;
        public List<int> PriorModeIndices;
        public List<string> PriorModeCardUids;
        /// <summary>强制二选一窗口当前确认的可选动作。</summary>
        public int? OptionalActionVerb;
        public List<string> OptionUids = new List<string>(); // 候选（目标/触发/对抗候选 UID 列表）
        public int PayAmount;                    // PayOrTap 用
        /// <summary>通用数值：CombatStrength=总伤害；CombatInvestigation=查看张数。</summary>
        public int Amount;
        /// <summary>
        /// 【LC·创伤 N·2026-11-07】`CombatStrength` 专用：本次可**转换**的创伤上限
        /// ＝获胜方在该地区**参与战斗**角色的「创伤 N」之和（多个角色叠加）。
        /// 0（缺省/旧服务端未下发）⇒ 窗口不出现创伤分配控件，行为与旧版**逐字一致**。
        /// 客户端只据此渲染，**不重算**规则（判据一律走 `TraumaAllocationRule`）。
        /// </summary>
        public int TraumaCapacity;
        /// <summary>
        /// 【LC·护卫 N·2026-11-07】`CombatStrength` 专用：与 <see cref="OptionUids"/> **同序**的"护卫 N"
        /// （`0` ＝该目标没有护卫）。空列表（缺省/旧服务端未下发）⇒ 无任何护卫约束，行为与旧版**逐字一致**。
        ///
        /// 语义（用户 2026-11-07 口径）：玩家分**伤害**时必须先把每个护卫目标分满各自 N 点，才能分给其他目标；
        /// **只约束伤害，不约束创伤**（创伤可无视护卫分配），且创伤划转出来的点数**不计入**护卫需求。
        /// 客户端只据此渲染（灰按钮/提示），**不重算**规则；判据一律走 `GuardAllocationRule`，
        /// 服务端在回收时还会整批复检一次。
        /// </summary>
        public List<int> GuardAmounts = new List<int>();
        /// <summary>是否强制选择（不可取消/跳过）。触发排序窗口内若存在 Forced 触发，客户端应隐藏"放弃"。</summary>
        public bool ForceChoice;

        /// <summary>
        /// 【JZ021·2026-11-27】**本请求的候选是"要被牺牲的卡"**（`Kind.SelectActivationCost` 的一个结构化子用途）。
        ///
        /// 为什么必须结构化：客户端此前只能靠 `Prompt` 文案（"选择要牺牲的角色"）猜用途 ⇒ 文案一改就分叉。
        /// 置位后客户端**不再走"一列文字按钮"的代价窗**，而是把候选交给统一分流的
        /// `CardPickChannel.Decide`＋`ArenaOl.PresentPick`：全部候选能在场上点 ⇒ CAT1（高亮 + 点一张即提交）；
        /// 混有折叠/不可直接点选的候选（资产区、结附于卡的附属…）⇒ CAT2（卡面网格窗）。
        ///
        /// **可回包形状完全不变**（`SelectedUid` / `Cancelled`），服务端权威复检逐字复用，无需分叉。
        /// 不置位的 `SelectActivationCost`（标志代价固定数量／逐卡分配、多选 N 张）
        /// 仍走各自的既有窗口与选数规则。
        /// </summary>
        public bool PickIsSacrifice;
        public ChoiceLossKind CardLoss;
        public int CardLossAmount;

        // ---- 对抗类请求的补充上下文（客户端复用单机对抗窗口所需；2026-09-05）----
        /// <summary>对抗所属地区 UID（CombatStrength/CombatInvestigation/TieBreak 用）。</summary>
        public string AreaUid;
        /// <summary>对抗所属地区序号（1-based，窗口标题显示用）。</summary>
        public int AreaNo;
        /// <summary>败方玩家（CombatStrength：承伤方；窗口标题/提示用）。</summary>
        public int LoserPlayerId;
        /// <summary>对抗类型（CombatManager.CombatType 的整数值：0=Investigation/1=Strength/2=Power）。</summary>
        public int CombatTypeValue;
        /// <summary>
        /// 候选对象的**展示引用**（与 OptionUids 同序、一一对应）：供客户端在"服务端等待决策期间"直接重建
        /// 展示用卡实例（典型：调查对抗里要被分配放回牌库顶/底的 X 张卡）。
        /// 说明：决策等待期间服务端不会推快照，故这些卡必须随请求下发，否则客户端无法显示单机同款窗口。
        /// </summary>
        public List<ZoneCardRef> OptionCardRefs = new List<ZoneCardRef>();

        // ---- 决策面板对齐单机的补充字段（2026-09-05 · 第 3 版）----
        /// <summary>
        /// PayOrTap：服务端权威判定的"是否支付得起"（`EffectEngine.CanPayPrepareUpkeep`）。
        /// 客户端仅据此置灰"支付"选项（对齐单机 `Arena.PromptPayOrTap` 的费用不足置灰），**不重算规则**。
        /// </summary>
        public bool PayAllowed;
        /// <summary>
        /// SelectEffectMode：与 OptionLabels 同序的可用性表。true 表示可选，false 表示置灰。
        /// 旧字段名保留以兼容现有协议。未下发对应项时视为可选。
        /// </summary>
        public List<bool> OptionDisabled = new List<bool>();

        /// <summary>
        /// SelectTriggerOrder：与 <see cref="OptionUids"/> 同序的"是否强制"标记（真=不可放弃/不可拖入放弃区）。
        /// </summary>
        public List<bool> OptionForced = new List<bool>();
        /// <summary>触发排序候选各自的效果 ID，与 OptionUids 同序。</summary>
        public List<string> OptionEffectIds = new List<string>();
        /// <summary>触发来源为己方凯拉时，本次自己实际抓牌的数量。其他条目为零。</summary>
        public List<int> OptionDrawCounts;
        /// <summary>与触发候选同序。已知封印宿主的控制者，未知或无宿主时为 0。</summary>
        public List<int> OptionSealedHostControllers = new List<int>();
        /// <summary>
        /// SelectTriggerOrder：本次排序窗口的**上下文 id**（同一 owner、同一次触发阶段的排序窗口保持不变）。
        /// 客户端据此**复用同一窗口**：逐次入堆叠会产生多轮请求-响应，窗口不应反复关闭重开（对齐单机窗口保持打开）。
        /// </summary>
        public string OrderContextId;
        /// <summary>与 OptionUids 同序的条目名（SelectTriggerOrder：触发名 = `StackEffectInstance.DisplayName`）。</summary>
        public List<string> OptionLabels = new List<string>();
        /// <summary>与 OptionUids 同序的效果文本（SelectTriggerOrder：`StackEffectInstance.DisplayText`）。</summary>
        public List<string> OptionTexts = new List<string>();
        /// <summary>
        /// 与 OptionUids 同序的**每项上限**（CurbMarks：某地区当前可被移除的本方势力标志数）。
        /// 客户端据此钳制输入框上限（与单机逐次询问的"每地区上限＝该地区标记数"同解）；
        /// 服务端仍会按同一下限/上限**权威复检**回包，客户端只做展示。
        /// </summary>
        public List<int> OptionMaxAmounts = new List<int>();
        /// <summary>展示手牌作为额外费用时，每个候选对应的减费点数。其他选择留空。</summary>
        public List<int> OptionCostDiscounts = new List<int>();
        /// <summary>隐秘对抗展示候选的本方预计点数，与 OptionUids 同序，仅发送给选择者。</summary>
        public List<int> SecretDuelScores;

        // ---- 【NP79】`Kind.AreaAllocation` 专用（"至多 / 至少"语义 + 窗面文案由服务端给） ----

        /// <summary>
        /// 【NP79·2026-11-21】`Amount` 是"**至多**上限"（true）还是"**恰好**"（false，缺省）。
        /// `CurbMarks` 恒为 false（遏制必须移除满 X）；`AreaAllocation` 恒为 true。
        /// 客户端据此决定"确认键"可用条件：恰好 ⇒ 分配量 == 需要量；至多 ⇒ `AmountMin` ≤ 分配量 ≤ `Amount`。
        /// </summary>
        public bool AmountIsMax;

        /// <summary>
        /// 【NP79】`Kind.AreaAllocation` 的**合计下限**（缺省 0＝可以一个都不分配）。
        /// CQ014② 传 1：卡文「生成至多三个」没有「可以」⇒ 这条动作至少要生成 1 个，不能空过。
        /// 客户端确认键要求"分配量 ≥ 本值"；服务端权威复检同口径（低于下限 ⇒ 按确定性兜底补足）。
        /// </summary>
        public int AmountMin;

        /// <summary>【NP79】`AreaAllocation` 的窗标题（如"生成邪教徒"）；空＝沿用"分配"。</summary>
        public string WindowTitle;

        /// <summary>【NP79】`AreaAllocation` 文案里的**动作词**（"生成"/"移除"），用于进度行与地区角标。</summary>
        public string AmountVerb;

        /// <summary>【NP79】`AreaAllocation` 文案里的**受事对象**（"指示物"/"势力标志"）。</summary>
        public string AmountObject;

        /// <summary>【NP79】`AreaAllocation` 确认键文案；空＝"确认分配"。</summary>
        public string ConfirmLabel;

        /// <summary>
        /// 【2026-11-01 用户口径】**需要一次选几张卡的统一参数**（缺省 1＝沿用所有旧窗的单选语义）。
        ///
        /// 背景：貘组③"将两张封印在貘组上的牌置于牌库底"原先**弹两次单张选择窗**，玩家要在两个
        /// 长得一样的窗里各点一次，很容易以为点错了。用户要求："这个选择窗需要多一个参数，代表需要
        /// 选择几张卡，默认为1适配之前所有的选择窗，需要选择两张卡的时候参数为2，并且选下两张卡才能点击确认"。
        ///
        /// 消费方：客户端卡面选卡窗（`CardPickWindow`）在 `SelectCount &gt; 1` 时进入多选模式
        /// （点击＝切换选中、选满才允许"确认"）；服务端一次下发全部候选、回包 `SelectedUids`（有序）。
        /// 单张窗（`SelectCount == 1`）的行为**逐字不变**：仍回 `SelectedUid`。
        /// </summary>
        public int SelectCount = 1;

        /// <summary>
        /// 【XQ 批G·2026-11-03】**至多 N 张**的最低选取数：`-1`（缺省）＝必须**恰好** `SelectCount` 张
        /// （沿用 `SelectCount` 的全部旧语义，逐字不变）；`0` ＝可以一张都不选。
        ///
        /// 用处：卡文「寻找**至多**三张…」（XQ048 街头演说家）——上限 3、下限 0，玩家选不满也能确认，
        /// 而旧的 `SelectCount` 只有"恰好"一种语义（`CardPickWindow` 里 `Disabled = got != NeedCount`）。
        /// 消费方：`CardPickRequest.MinPick`（缺省 -1）→ `CardPickWindow` 的确认可用性判定。
        /// 服务端仍按同一下限**权威复检**回包（低于下限 ⇒ 该动作不生效，fail-closed）。
        /// </summary>
        public int SelectMin = -1;

        /// <summary>多选时同一印刷名称只可选一张，候选中仍展示所有可选的实体牌。</summary>
        public bool SelectDistinctCardNames;

        /// <summary>
        /// 【2026-11-03】**`Kind.SelectHandCards` 的用途**（服务端自报，客户端只读；0＝未指定）。
        ///
        /// 为什么需要它：`SelectHandCards` 现在被两类完全不同的语义共用，而它们在
        /// `NumberMin`/`NumberMax`/`ForceChoice` 上**可以完全同形**，客户端无法自行分辨——
        ///  · **手牌上限弃牌**（恢复步骤，`TurnManager.DiscardToHandLimitAsync`）：强制恰好 N 张、
        ///    候选＝该玩家**全部**手牌；客户端除了照常选牌，还要给"弃牌"专用的标题/提示，
        ///    并做"确认瞬间本地摘手牌"的乐观回显（`ArenaOl.TryOptimisticEchoHandLimitDiscard`）。
        ///  · **从手牌选牌去放置/展示**（如 DQ029 华盛顿「从手中把一张角色或附属牌放置进场」）：
        ///    同样是强制恰好 1 张、候选也是全部手牌 ⇒ 旧判据把它误判成弃牌，用户实测
        ///    "提示选择要弃掉的牌，而且牌先被弃掉了"。
        ///
        /// 取值：`0`＝通用（一律走场上手牌高亮 CAT1 窗，文案取 `Prompt`，**不做**弃牌乐观回显）；
        ///      `1`＝手牌上限弃牌（允许专用文案 + 乐观回显）。
        /// 兼容：旧服务端不下发 ⇒ 0 ⇒ 一律通用通道。这比"误判成弃牌并乐观摘牌"更保守——
        /// 最坏情况只是文案少了"手牌上限"字样，绝不会凭空把一张牌从手牌视觉上摘掉。
        /// </summary>
        public int HandCardsPurpose;
        public bool DiscardDrawsEqual;
        public int ActivationSacrificeCount;
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        public ActivationCostSlot ActivationCost;
        /// <summary>仅用于选卡界面定位时间标志页，支付条件仍由服务端校验。</summary>
        public bool IsTimeMarkerCost;

        /// <summary>`ChoiceRequest.HandCardsPurpose` 的取值常量（避免各处散落魔术数字）。</summary>
        public static class HandCardsPurposes
        {
            public const int PlaySacrifice = 2;
            public const int Unspecified = 0;
            /// <summary>恢复步骤·手牌上限弃牌（唯一消费者：`TurnManager.DiscardToHandLimitAsync`）。</summary>
            public const int HandLimitDiscard = 1;
        }

        // ---- 【K15·多目标】逐槽选择 / 确认面板 ----
        /// <summary>MultiTargetSlot：当前槽序号（0-based）。</summary>
        public int SlotIndex;
        /// <summary>
        /// 【K15·多目标·2026-09 用户口径 A86】当前槽的候选**在场上看得见**吗——
        /// 服务端用**同一份判定**（`MultiTargetSlots.ShouldPickOnField`：地区槽 / 非区域牌堆的卡槽，且候选非空）
        /// 算好后下发，客户端据此把该槽渲染成"**场上高亮 + 点击**"（与单机
        /// `Arena.PromptMultiTargets` 的 `AskSlotByFieldClick` 同款），而不是候选按钮列表。
        /// 兜底：未下发（旧服务端）=false → 客户端继续用按钮列表（不静默丢选择）。
        /// </summary>
        public bool SlotFieldVisible;
        /// <summary>MultiTargetSlot：本效果的槽总数。</summary>
        public int SlotCount;
        /// <summary>MultiTargetSlot：该槽是否可留空（true 时客户端应提供"留空"入口）。</summary>
        public bool SlotOptional;
        /// <summary>MultiTargetSlot：槽位提示（如"目标地区""本方角色""敌方角色"）。</summary>
        public string SlotLabel;
        /// <summary>
        /// 【2026-10·JC092】MultiTargetSlot：该槽的**动作提示**（`TargetSlot.Hint` 原文，如
        /// "将你墓地中的角色牌以暗藏者状态置于该地区"）。客户端在场点选窗口里作为括号补充展示，
        /// **不再硬编码**"将移动至该地区"（那是移动类效果的说法，JC092 是"置于地区"）。
        /// 空＝客户端用中性兜底文案。
        /// </summary>
        public string SlotHint;

        // ---- 【2026-09·FieldMultiPick】"一个窗多选取目标"（JC062/JC021；服务端聚合下发）----
        /// <summary>FieldMultiPick：**地区槽**候选（地区 UID）。卡槽候选仍走 `OptionUids`。</summary>
        public List<string> OptionAreaUids = new List<string>();
        /// <summary>FieldMultiPick：卡槽组标题（JC062＝"目标暗藏者"；JC021＝"目标角色"）。</summary>
        public string MultiCardLabel;
        /// <summary>FieldMultiPick：地区槽组标题（如"目标地区"）；无地区槽时为空。</summary>
        public string MultiAreaLabel;
        /// <summary>FieldMultiPick：至多可选几张卡（＝卡槽数）。</summary>
        public int MultiMaxCards;
        /// <summary>FieldMultiPick：至多可选几个地区（0 或 1）。</summary>
        public int MultiMaxAreas;
        /// <summary>FieldMultiPick：至少需要选几张卡（JC062＝0「只为抓一张牌」；JC021＝1）。</summary>
        public int MultiMinCards;
        /// <summary>FieldMultiPick：地区槽是否**必选**（JC021=true ⇒ 没选地区时"确认"应置灰）。</summary>
        public bool MultiAreaRequired;
        /// <summary>FieldMultiPick：是否"**每个玩家场上的角色只能选择一个**"（JC021 口径；JC062=false）。</summary>
        public bool MultiSameControllerOnce;

        // ---- 【K11】数值输入框 ----
        /// <summary>NumberInput：允许的最小值。</summary>
        public int NumberMin;
        /// <summary>NumberInput：允许的最大值（如"可支付的最大费用"）。</summary>
        public int NumberMax;
        /// <summary>核心休整附加费用，名誉点只用于这一部分。</summary>
        public int CoreRestTotal;
        public int CoreRegularMana;
        /// <summary>NumberInput：输入框初始值（已钳制到 [Min,Max]）。</summary>
        public int NumberDefault;

        // ---- 【K24】玩家目标 ----
        /// <summary>
        /// SelectPlayer：候选**玩家号**（升序）。玩家不是场上的卡节点、也没有 UID，故单列一字段
        /// （不用 `OptionUids` 硬塞；与 `OptionLabels` 可选同序给出显示名）。
        /// </summary>
        public List<int> OptionPlayerIds = new List<int>();

        internal ChoiceRequest WithOptionProjection(List<ZoneCardRef> cards, List<string> labels, List<string> texts)
        {
            var copy = (ChoiceRequest)MemberwiseClone();
            copy.OptionCardRefs = cards;
            copy.OptionLabels = labels;
            copy.OptionTexts = texts;
            return copy;
        }

        internal ChoiceRequest CopyForLocal()
        {
            var copy = (ChoiceRequest)MemberwiseClone();
            copy.SearchPayload = SearchPayload?.CopyForLocal();
            copy.ModeOptionIndices = ModeOptionIndices == null ? null : new(ModeOptionIndices);
            copy.PriorModeIndices = PriorModeIndices == null ? null : new(PriorModeIndices);
            copy.PriorModeCardUids = PriorModeCardUids == null ? null : new(PriorModeCardUids);
            copy.OptionUids = OptionUids == null ? null : new(OptionUids);
            copy.GuardAmounts = GuardAmounts == null ? null : new(GuardAmounts);
            copy.OptionCardRefs = OptionCardRefs?.ConvertAll(x => x?.CopyForLocal());
            copy.OptionDisabled = OptionDisabled == null ? null : new(OptionDisabled);
            copy.OptionForced = OptionForced == null ? null : new(OptionForced);
            copy.OptionEffectIds = OptionEffectIds == null ? null : new(OptionEffectIds);
            copy.OptionDrawCounts = OptionDrawCounts == null ? null : new(OptionDrawCounts);
            copy.OptionSealedHostControllers = OptionSealedHostControllers == null ? null : new(OptionSealedHostControllers);
            copy.OptionLabels = OptionLabels == null ? null : new(OptionLabels);
            copy.OptionTexts = OptionTexts == null ? null : new(OptionTexts);
            copy.OptionMaxAmounts = OptionMaxAmounts == null ? null : new(OptionMaxAmounts);
            copy.OptionCostDiscounts = OptionCostDiscounts == null ? null : new(OptionCostDiscounts);
            copy.SecretDuelScores = SecretDuelScores == null ? null : new(SecretDuelScores);
            copy.OptionAreaUids = OptionAreaUids == null ? null : new(OptionAreaUids);
            copy.OptionPlayerIds = OptionPlayerIds == null ? null : new(OptionPlayerIds);
            return copy;
        }
    }

    public class ChoiceResult
    {
        /// <summary>对应请求的 RequestId，用于服务端将回包与挂起请求匹配（correlation id）。</summary>
        public string RequestId;
        public string SelectedUid;   // 选中的目标/触发 UID（SelectTarget/Order 用）
        public bool Pay;             // PayOrTap：true=支付，false=横置
        public bool Cancelled;       // 明确的取消回包。服务器等待超时直接判负，不生成回包。
        /// <summary>多选结果（有序）：CombatInvestigation=放牌库顶的卡 UID 顺序；CombatStrength=分配伤害的目标 UID。</summary>
        public List<string> SelectedUids = new List<string>();
        /// <summary>与 SelectedUids 一一对应的数值：CombatStrength=各目标分配伤害点数。</summary>
        public List<int> SelectedAmounts = new List<int>();
        /// <summary>
        /// 【LC·创伤 N·2026-11-07】与 `SelectedUids` **同序一一对应**的"各目标分配**创伤**点数"。
        /// 与 `SelectedAmounts`（伤害）**并列而非相加**：同一张卡可以同时被分配"X 点伤害 + Y 点创伤"，
        /// 两者在规则上是两笔（创伤永久、不被"防止伤害"拦截、与伤害并计死亡判定）。
        /// 未回传（null/空）＝全为 0 ⇒ 纯伤害分配，旧行为逐字不变。
        /// 服务端校验不通过（守恒/越权）时整批拒绝并记日志（`TraumaAllocationRule.Validate`）。
        /// </summary>
        public List<int> SelectedTraumaAmounts = new List<int>();
        /// <summary>
        /// 【2026-10】CombatInvestigation / Prediction 回包：**置于牌库底的卡 UID（有序，顺序＝底组内上→下）**。
        /// 与 `SelectedUids`（＝置于牌库顶的卡，有序）一起表达两个框各自的内部顺序。
        /// 未回传（null/空）时服务端退化为"未选中的卡按原牌序置底"（旧行为；
        /// 兼容旧客户端 / 客户端兜底面板 / Bot，且保证不丢牌）。
        /// </summary>
        public List<string> BottomUids = new List<string>();
        /// <summary>
        /// SelectTriggerOrder：本次要入堆叠的条目**下标序列**（指向该次请求的 `OptionUids`，顺序即入栈先后）。
        /// 语义：本次请求里"玩家已放入入堆叠区"的触发；未列出的条目视为仍在排序窗（服务端据此续发下一轮请求）。
        /// 空列表 + `Cancelled=false` 表示"没有要入堆叠的条目"；`Cancelled=true` 表示放弃剩余。
        /// 兼容：旧客户端不回本字段时，服务端退化为"全部、默认顺序"（与旧行为一致）。
        /// 注：不能用 `SelectedUids` 表达顺序——同一来源卡可能有多个触发，UID 会重复。
        /// </summary>
        public List<int> SelectedIndices = new List<int>();

        /// <summary>
        /// 【K15】确认类请求的回包：`ConfirmTargets` 用 true＝确认；false/Cancelled=true＝取消（不打出）。
        /// 必须是 **public 字段**才能被 `ChoiceSerializer`（`IncludeFields`）往返。
        /// </summary>
        public bool Confirmed;

        /// <summary>
        /// 【K24】`SelectPlayer` 的回包：选中的**玩家号**；≤0 视同未选（配合 `Cancelled` 一起判）。
        /// </summary>
        public int SelectedPlayerId = -1;

        /// <summary>
        /// 【2026-09·FieldMultiPick】回包：已选**地区** UID（与 `SelectedUids`＝已选**卡**分开表达，
        /// 因为两者是不同类别的槽，且同一列表混装会丢失类别信息）。
        /// </summary>
        public List<string> SelectedAreaUids = new List<string>();
    }
}
