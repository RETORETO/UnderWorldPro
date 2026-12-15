using Godot;
using Godot.Collections;
using Script.Data.Effects;
using Script.Enums;

namespace Script.Data.Cards
{
    /// <summary>
    /// 玩家卡牌数据类（PlayerCardData）
    /// 继承自基础卡牌数据（BaseCardData），用于定义玩家可使用的卡牌的所有静态属性。
    /// </summary>
    [GlobalClass]
    public partial class PlayerCardData : BaseCardData
    {
        // ==================== 基本标识与费用 ====================

        /// <summary>
        /// **独有卡名（UniqueField）**：本卡所属的"独有"标识——**非空即视为"独有牌"**（用户 2026-09 口径）。
        /// 用途：秘社检索（如 MSJC001『帷幕守望』行动4「寻找一张【帷幕守望】独有牌」＝筛选 `独有;组织:帷幕守望`，
        /// 见 `DeckSearchFilter`）。数据由卡表回填；未回填的卡一律按"非独有"处理。
        ///
        /// ⚠ 历史注释勘误：本字段早期注释写成"唯一标识字段（如 UID 或特定代码）"，那是**错的**——
        /// 唯一标识是 `UID`；本字段的实际语义是**独有卡名/独有标识**（也正因注释误导，全卡库长期 0 处赋值）。
        /// </summary>
        [Export] public string UniqueField { get; set; }

        // ==================== 构筑规则标记（同名张数，规则见 文档/规则书/04_构筑和游戏准备.md §4.1.1）====================
        // 唯一实现：`DeckCopyLimit`（客户端构筑界面与服务端 `GameDeckValidator` 共用，禁止两端各写一份）。

        /// <summary>
        /// **【构筑·唯一】** 牌面带「唯一」→ 该**卡名**在卡组中合计最多 **1** 张（默认上限 3 张）。
        ///
        /// ⚠ 三个"唯一/独有"必须分清，别再混：
        ///  · `IsUnique`（本字段）＝构筑期同名张数限制，只在组卡时生效；
        ///  · `UniqueField`（上方）＝**独有**卡名，构筑上**不**限同名张数（独有由在场复数裁决处理）；
        ///  · `UniqueRule`＝**在场**同名复数裁决（进场时牺牲到只剩 1），与构筑无关。
        ///
        /// 数据由卡表回填（卡文带「唯一」才置 true）；**未回填一律按"非唯一"**处理，即默认 3 张上限。
        /// </summary>
        [Export] public bool IsUnique { get; set; } = false;

        /// <summary>卡级秘社组织限定；与 CouncilCardData.Organization 同口径，空串不限。</summary>
        [Export] public string RequiredCouncilOrganization { get; set; } = "";

        /// <summary>在构筑时要求指定的秘社卡 UID。</summary>
        [Export] public string RequiredCouncilUid { get; set; } = "";

        /// <summary>
        /// **【构筑·数量不限】** 卡文「持续：名称为〈某卡名〉的牌，构筑时在牌组中的数量没有限制」。
        /// 命中后该**卡名**完全豁免"每名 ≤3 / 唯一 ≤1"（与卡文口径一致：按卡名豁免，跨编号同名一并生效）。
        /// 现行唯一实例：JC125 无知路人。消费点＝`DeckCopyLimit`。
        /// </summary>
        [Export] public bool UnlimitedDeckCopies { get; set; } = false;

        /// <summary>打出费用（Cost），-1 表示该卡不可直接打出（例如需要特殊条件）</summary>
        [Export] public int Cost { get; set; } = -1;

        // ==================== 忠诚度需求（颜色与领域） ====================

        /// <summary>颜色忠诚度需求列表（ColorLoyaltyRequirements）—— 需要拥有的各颜色忠诚度点数</summary>
        [Export] public Array<ColorLoyaltyRequirement> ColorLoyaltyRequirements { get; set; } = new Array<ColorLoyaltyRequirement>();

        /// <summary>领域忠诚度需求列表（DomainLoyaltyRequirements）—— 需要拥有的各魔法领域忠诚度点数</summary>
        [Export] public Array<DomainLoyaltyRequirement> DomainLoyaltyRequirements { get; set; } = new Array<DomainLoyaltyRequirement>();

        /// <summary>卡面印刷的独立「核」忠诚需求。</summary>
        [Export] public bool RequiresCoreLoyalty { get; set; }

        // ==================== 分类与颜色/领域归属 ====================

        /// <summary>卡牌主类别标志（CategoryFlag）—— 使用位掩码表示卡牌类型（角色事务附属任务）</summary>
        [Export] public CardCategory CategoryFlag { get; set; }

        /// <summary>任务地区印刷的赢取势力门槛（独立于分值）。</summary>
        [Export] public int TaskRequiredPower { get; set; }

        internal bool IsTaskArea => (CategoryFlag & CardCategory.QuestLand) == CardCategory.QuestLand;

        private AreaCardData _taskAreaView;

        /// <summary>供地区槽位和计分区沿用地区卡投影，原实例仍持有本玩家卡模板。</summary>
        internal AreaCardData GetTaskAreaView()
        {
            if (!IsTaskArea || TaskRequiredPower <= 0) return null;
            return _taskAreaView ??= new AreaCardData
            {
                UID = UID,
                CardName = CardName,
                Category = CardCategory.QuestLand,
                Score = Score,
                RequiredPower = TaskRequiredPower,
                SubCategories = SubCategories,
            };
        }

        /// <summary>
        /// 【JC121·2026-11-27】**以附属形式结附于角色时，仍保留「角色」资格**（卡面声明，双端同解）。
        ///
        /// 背景：空鸣御守是「角色／附属」双类别（`CategoryFlag = Character | Attachment`）。它先按角色打进争夺区，
        /// 再由自己的进场触发结附出去；结附后 `CurrentZone = AttachedZone`，而
        /// `CardManager.MapInstanceToTargetKind` 的**互斥映射**（`IsAttached` → 附属）会把它一律看成附属
        /// ⇒ 一切「目标角色」「牺牲一个角色」「消灭角色」的候选与复检都漏掉它。
        ///
        /// 口径（用户 2026-11-27 反馈核查）：**只有这张卡自己**声明了这一条，普通附属卡的互斥映射逐字不变；
        /// 判定仍要求「确实结附在**角色**上」（宿主是角色或秘社卡时不算），且**只影响角色资格**——
        /// 防御/参战/持续计数/附属脱落等其它消费者继续按各自规则（不因本字段改口径）。
        /// </summary>
        [Export] public bool CharacterWhileAttached { get; set; }

        /// <summary>子类别列表（SubCategories）—— 用于更细粒度的分类（如"人类"、"士兵"等）</summary>
        [Export] public Array<string> SubCategories { get; set; } = new Array<string>();

        /// <summary>卡牌所属颜色列表（Colors）—— 默认棕色（中立），可包含多种颜色</summary>
        [Export] public Array<CardColor> Colors { get; set; } = new Array<CardColor> { CardColor.Brown };

        /// <summary>卡牌所属魔法领域列表（MagicDomains）—— 如神圣，心灵等</summary>
        [Export] public Array<MagicDomain> MagicDomains { get; set; } = new Array<MagicDomain>();

        /// <summary>组织/阵营（Organization）—— 卡牌所属的势力或团体</summary>
        [Export] public string Organization { get; set; }

        // ==================== 战斗与调查属性 ====================

        /// <summary>基础调查值（Investigation）—— 用于调查类行动的能力值</summary>
        [Export] public int Investigation { get; set; }

        /// <summary>基础战力值（Strength）—— 用于战斗对抗的能力值（战力，与"势力 Power/调查 Investigation"并列的能力属性）</summary>
        [Export] public int Strength { get; set; }

        /// <summary>基础力量值（Power）—— 代表影响力</summary>
        [Export] public int Power { get; set; }

        /// <summary>先攻调查加成（FirstStrikeInvestigation）—— 在先攻时额外增加的调查值</summary>
        [Export] public int FirstStrikeInvestigation { get; set; }

        /// <summary>先攻战力加成（FirstStrikeStrength）—— 在先攻时额外增加的战力值</summary>
        [Export] public int FirstStrikeStrength { get; set; }

        /// <summary>先攻力量加成（FirstStrikePower）—— 在先攻时额外增加的影响力</summary>
        [Export] public int FirstStrikePower { get; set; }

        /// <summary>防御值（Defense），-1 表示无防御能力（即不能阻挡或承受伤害）</summary>
        [Export] public int Defense { get; set; } = -1;

        // ==================== 隐秘能力值（隐秘对抗·用户 2026-10-31）====================

        /// <summary>
        /// **隐秘能力值**（卡面「隐秘：+N」）—— 隐秘对抗比较点数时，与**印刷费用**相加后比大小
        /// （规则书 12.2：`展示牌的印刷费用 ＋ 隐秘能力值`，大者获胜；相等则无人获胜）。
        ///
        /// 数据来源：卡文 `Effects` 里的 `隐秘：+N`；**未写即 0**（卡面没有隐秘能力框）。
        /// 比较按**印刷费用**（`Cost` 模板值，不受当前费用修正影响），不是能力值、也不是影响力。
        ///
        /// ⚠ 特殊形态：
        ///  · `隐秘：若…，+3`（**有条件**的隐秘值）—— 本字段只承载**无条件**部分（通常为 0），
        ///    条件部分见下方 `SecretValueConditional` / `SecretValueCondition`；
        ///  · `隐秘：+2，在本次隐秘对抗后…`（点数修正 + 附加效果）—— 附加效果另开 `EffectData`，
        ///    本字段只取点数部分。
        /// </summary>
        [Export] public int SecretValue { get; set; } = 0;

        /// <summary>
        /// **有条件**的隐秘能力值（卡文 `隐秘：若{条件}，+N` 的 N）—— 条件满足时**叠加**在 `SecretValue` 之上。
        ///
        /// 用户 2026-10-31 口径：卡面这两种写法都会记进隐秘能力值，区别只是"什么时候算"：
        ///  · `隐秘：+3` ⇒ 无条件，写 `SecretValue`；
        ///  · `隐秘：若你的手牌数量等于或大于四张，+3` ⇒ 写 `SecretValueConditional=3`
        ///    ＋ `SecretValueCondition="HandAtLeast=4"`。
        /// 条件判定走 `EffectEngine.EvaluateCondition`（**同一个谓词系统**，不另造表达式），
        /// 故新条件只需登记谓词名，不必改对抗流程。
        /// </summary>
        [Export] public int SecretValueConditional { get; set; } = 0;

        /// <summary>
        /// 有条件隐秘值的**条件**：`谓词名` 或 `谓词名=参数`（如 `HandAtLeast=4` / `资产区有=子类别:政治家` /
        /// `秘社是=隐士`）。空 ⇒ `SecretValueConditional` 不生效（fail-closed，不静默变成无条件）。
        /// </summary>
        [Export] public string SecretValueCondition { get; set; } = "";

        /// <summary>是否有隐秘能力值（卡面写了「隐秘：+N」且 N≠0）。</summary>
        public bool HasSecretValue => SecretValue != 0;

        // ==================== 额外费用与效果 ====================

        /// <summary>额外费用描述（ExtraCostDescription）—— 打出此卡可能需要支付额外代价的文字说明</summary>
        [Export] public string ExtraCostDescription { get; set; }

        /// <summary>额外费用是否强制（IsExtraCostMandatory）—— true 表示必须支付额外费用才能打出</summary>
        [Export] public bool IsExtraCostMandatory { get; set; }

        /// <summary>
        /// 【P3·K10】**额外费用**结构化声明（用户 2026-09 口径 A21–A24）：打出这张牌的**费用之一**，
        /// 在付费阶段、**卡入堆叠之前**付清、不可被响应。消费点＝`TurnManager.PlayCard`。
        /// 例：JC049（牺牲一个角色，必须支付）/ JC081（展示任意数量手牌减费，可选）/ JC135（支付 X 费，X＝目标印刷费用）。
        /// 注：上面两个文本字段（`ExtraCostDescription`/`IsExtraCostMandatory`）为早期占位，保留兼容。
        /// </summary>
        [Export] public Script.Data.Effects.ExtraCostSpec ExtraCost { get; set; }

        /// <summary>效果列表（Effects）—— 卡牌产生的效果ID或描述字符串列表</summary>
        [Export] public Array<string> Effects { get; set; } = new Array<string>();

        /// <summary>
        /// 【秘密计划·推进·2026-11-09 用户口径】这张卡**可被推进**（卡面「可推进」）。
        ///
        /// 推进＝**标准行动能力**：门禁与建立资产/秘密派遣一致（行动阶段 + 行动权），
        /// 但要**支付 1 点费用**（用户明确"只付1点法力"，**不消耗行动次数**），
        /// 且**不入堆叠 ⇒ 对手无法响应**。每次推进在该卡上放 1 个「推进标志」。
        ///
        /// 为什么用独立字段而不是解析卡面文本：卡面 `Effects` 是给人看的原文（
        /// "智谋 可推进" / "【隐秘】秘密计划 可推进" 等多种写法），按字符串匹配
        /// 一旦括号/空格变体不同就会**静默判成不可推进**（按钮消失但不报错）。
        /// 缺省 false ⇒ 老卡行为逐字不变。
        /// </summary>
        [Export] public bool CanAdvance { get; set; } = false;

        /// <summary>
        /// 【秘密计划·2026-11-09 用户口径】这张卡是「**秘密计划**」——可以**背面朝上**结附在秘社上打出
        /// （`SubCategories` 含"计划" 且卡面写了"秘密计划"）。
        ///
        /// 背面朝上时：牌面只对拥有者可见（`IsPlanFaceDown` → 快照占位），但**效果照常生效**
        /// （与暗藏者相反）；发动"推进"以外的效果时自动展示（翻为正面）。
        /// 打出时由玩家在"正面打出 / 秘密打出"里二选一（`SecretPlanRule.BuildPlayChoiceEffect`）。
        /// 缺省 false ⇒ 老卡行为逐字不变。
        /// </summary>
        [Export] public bool SecretPlan { get; set; } = false;

        /// <summary>
        /// 【秘密计划·2026-11-09 用户口径】卡面写作「**【隐秘】**秘密计划」的卡：**只有本方秘社有【隐秘】标志时**
        /// 它才算秘密计划（才能选"秘密打出"）。没有标志 ⇒ 该项置灰，只能正面打出。
        /// 判定由 `SecretPlanRule.MeetsCovertMarkPrereq` 统一读取，不要各处去数 `Counters`。
        /// </summary>
        [Export] public bool SecretPlanNeedsCovertMark { get; set; } = false;


        /// <summary>通用效果数据列表（EffectDataList）—— 新效果系统的统一结构化载体，
        /// 覆盖持续效果（B组）/ 角色·附属触发与激活（C组）/ 事务卡打出结算（F组）。
        /// 由卡片效果（旧：C# 构造函数；新：CardEffectFactory.EnsureEffects）填充，
        /// 不序列化进 .tres（EffectData 是 RefCounted 而非 Resource），
        /// 因此不使用 [Export]，避免 Godot 导出数组要求元素可序列化而导致加载异常。</summary>
        public Array<Script.Data.Effects.EffectData> EffectDataList { get; set; }
            = new Array<Script.Data.Effects.EffectData>();

        /// <summary>效果注入标记（内部）：由 CardEffectFactory.EnsureEffects 置位，
        /// 保证共享 .tres 模板只填充一次效果，避免重复 Clear/Add 污染。</summary>
        internal bool _effectsInjected = false;

        /// <summary>快速打出门禁档位配置（D9 卡级）：
        ///  - false（默认）：事务卡默认取 A档（有门禁，先手限ActionFirst/后手限ActionSecond，堆叠必须空）；
        ///  - true           ：事务卡取 B档（限行动阶段不分先后手，不需堆叠空，可在响应窗口打出）。
        /// 角色/附属永不读此字段，恒为 A档（有门禁）。
        /// 含 PlayTiming.Response 效果的事务卡直接取 C档（取消门禁，任意有优先权时打出），忽略本开关。</summary>
        [Export] public bool LimitToActionPhaseOnly { get; set; } = false;

        /// <summary>
        /// 【P3·K27】"**墓地行动**"：该卡可以**从墓地中正面打出**（就如同其在你的手上一样）。
        /// 卡文例：JC085 复生行尸「墓地行动：你可以从墓地中正面打出复生行尸，就如同其在你的手上一样。
        /// （你仍需要支付其费用，且需满足其忠诚需求。）」。
        /// 消费点：① `TurnManager.PlayCard` 的**来源门禁**（默认只允许从手牌打出，本标志额外放行"墓地"来源）；
        /// ② `LegalityProjection` 的打出候选（把墓地中声明了本标志的卡也列为可打出源）。
        /// 费用/忠诚/行动步骤等其余门禁**照常**（卡文"就如同其在你的手上一样"）。
        /// </summary>
        [Export] public bool PlayableFromGraveyard { get; set; } = false;
        [Export] public bool PlayFromGraveyardOnly { get; set; }

        /// <summary>
        /// 【XQ 批J·2026-11-03】卡文「**不能正面打出或付费现身**」（XQ019 熵力化身 / XQ035 白骨仆人，全库 2 张）。
        /// 语义：**只能**由效果（或"从墓地/手牌以能力放置进场"）进入场上；
        /// 一切"玩家主动打出"的入口都拒绝——① `TurnManager.PlayCard`（正面打出）；
        /// ② `TurnManager.RevealCovert`（把场上的暗藏者**付费现身**翻成正面）。
        /// 与 `PlayableFromGraveyard`（放行墓地来源）**不冲突**：本标志是"全部打出入口都关"，
        /// 两者同时为真时本标志优先（卡文既说"不能正面打出"又说"墓地行动"是矛盾的，不猜）。
        /// 不做 `StaticKind` 的原因：静止效果要求"来源卡在场才生效"（`SetStaticRuleRegistrations` 的前提链路），
        /// 而本限制恰恰要在卡**不在场上**（手牌/墓地）时生效 ⇒ 属卡数据级构筑性规则，不是场上效果。
        /// </summary>
        [Export] public bool CannotBePlayedNormally { get; set; } = false;

        /// <summary>事务卡是否含"可响应打出"效果（PlayTiming.Response）。
        /// 仅事务卡有意义；命中则返回 true（C档：取消门禁，可响应窗口打出）。
        /// 角色/附属永不调用此方法进入 C档。</summary>
        public bool CanPlayAsResponse()
        {
            if (EffectDataList == null) return false;
            foreach (var e in EffectDataList)
                if (e != null && e.PlayTiming == PlayTiming.Response) return true;
            return false;
        }

        /// <summary>
        /// Godot 反序列化后 / C# 构造函数链执行后，确保 EffectDataList 始终非空。
        /// 某些子类化资源的加载路径会先设 null 再回填字段，防御性兜底避免运行时 NRE。
        /// </summary>
        public PlayerCardData()
        {
            EffectDataList ??= new Array<Script.Data.Effects.EffectData>();
        }

        /// <summary>
        /// 查询该卡模板（固有文本能力）是否声明了某关键字——不依赖运行时持续效果注册时机。
        /// 用于"公开"等手牌期即应生效的固有约束（持续效果 RegisterContinuous 仅进场调用，
        /// 手牌期 HasKeyword 为 false，故此处直接从 EffectDataList 的 Continuous 授予中判定）。
        ///
        /// 🔴 **只回答"模板声明过这个词条"，不回答"此刻有没有这个词条"**：它**完全不看 `PrereqSpec`**，
        /// 「【隐秘】灵体」「【声望】（地区已毁灭）」这类带前提的授予在这里照样返回 true。
        /// 要判"此刻有没有"必须用 <see cref="HasUnconditionalInherentKeyword"/>（场下）
        /// 或运行期账本 `CardInstance.HasKeyword`／`HasActiveKeyword`（场上）。
        /// 已有两处因为用错它而出过全局缺陷：NP42 的 `HasActiveKeyword`（2026-11-16）、
        /// 检索侧 `DeckSearchFilter` 的 `关键字:`（2026-11-23）。**唯一允许继续用它的是构筑期**
        /// （`CouncilRestriction`：那里没有局面，前提无从判定）。
        /// </summary>
        public bool HasInherentKeyword(string kw)
        {
            if (EffectDataList == null || string.IsNullOrEmpty(kw)) return false;
            foreach (var e in EffectDataList)
            {
                if (e == null || e.Timing != Script.Data.Effects.EffectTiming.Continuous) continue;
                if (e.ContinuousGrants == null) continue;
                foreach (var g in e.ContinuousGrants)
                {
                    if (g != null && g.Kind == "Keyword" && g.Value == kw) return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 【NP42·2026-11-16】**只统计"无条件印刷词条"的模板声明**——带前提的持续授予一律跳过。
        ///
        /// 存在理由：`HasInherentKeyword` 只看 `ContinuousGrants`，**完全不看 `PrereqSpec`**
        /// ⇒「【隐秘】领袖」这类"前提成立才具有"的词条在模板层被当成"卡面印刷词条"，
        /// 于是 `HasActiveKeyword`（＝压制 ∪ 运行期账本 ∪ 模板回退）在没有【隐秘】标志时仍然报 true，
        /// 所有走它的规则（撤回／灵体／屏障／机动／领袖／声望…）全部**无视前提**。
        ///
        /// 判据＝"该授予**是否由运行期前提门控**"，与 `EffectEngine.HasPrereqSpec` 逐字同口径：
        /// `PrereqSpec.Kind != None` 或声明了 `ScaleExpr`／`MirrorSealedIcons`。
        /// · 门控的授予**只**能在运行期账本里判（`ReevaluatePrereqs` 按当前局面授予/撤销）；
        /// · 非门控的授予（真·印刷词条）照旧从这里回退。
        /// ⚠ 只看结构化 `PrereqSpec`，**不看**兼容用的文本字段 `ContinuousPrereq`：
        /// 文本字段不参与运行期重判，把它当门控会让那些卡**彻底拿不到**词条（旧行为虽错但至少恒真）。
        /// ⚠ 若某张卡故意要"无条件印刷词条 ＋ 另一条同名有前提的授予"，用不同 `EffectId` 分开写，
        /// 本方法会保留前者（不提供"回退旧行为"开关）。
        /// </summary>
        public bool HasUnconditionalInherentKeyword(string kw)
        {
            if (EffectDataList == null || string.IsNullOrEmpty(kw)) return false;
            foreach (var e in EffectDataList)
            {
                if (e == null || e.IsAura || e.GrantToHost || e.Timing != Script.Data.Effects.EffectTiming.Continuous) continue;
                if (e.ContinuousGrants == null) continue;
                var spec = e.PrereqSpec;
                if (spec != null
                    && (spec.Kind != Script.Data.Effects.PrereqKind.None
                        || !string.IsNullOrWhiteSpace(spec.ScaleExpr)
                        || spec.MirrorSealedIcons
                        || spec.AnyOf != null))   // 【WM050-3·2026-11-28】「或」组合也是门控（与 EffectEngine.HasPrereqSpec 同口径）
                {
                    continue; // 前提门控的授予：交给运行期账本，模板层不算"印刷词条"
                }
                foreach (var g in e.ContinuousGrants)
                {
                    if (g != null && g.Kind == "Keyword" && g.Value == kw) return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 语义化封装：该卡模板是否声明了"公开"关键字（固有文本能力）。
        /// 直接代理 HasInherentKeyword("公开") —— 从效果数据结构层判定，而非从牌面文本判断。
        /// 用途：手牌派遣暗藏校验时判断"这张卡有没有公开效果"（效果失效/授予被移除时自然为 false）。
        /// 注意：本方法基于模板（卡定义）的固有持续授予；运行期若需判断"当前实例此刻是否实际处于公开约束"，
        /// 应查询持续效果注册表（ContinuousRegistry）对该实例的实际授予，而非本模板方法。
        /// </summary>
        public bool HasPublicKeyword()
        {
            return HasInherentKeyword("公开");
        }

        /// <summary>关联卡牌唯一标识（RelatedCardUID）—— 用于指向另一张卡牌（转变卡等）</summary>
        [Export] public string RelatedCardUID { get; set; }

        // ==================== 打出目标元数据（初期粗筛，未来由效果精确化） ====================

        /// <summary>打出时可选择的目标种类集合（旧粗筛字段，保留兼容）。空=按 CategoryFlag 类别默认推导。</summary>
        [Export]
        public Godot.Collections.Array<TargetKind> AllowedTargets { get; set; } = new Godot.Collections.Array<TargetKind>();

        /// <summary>打出时是否必须选择目标。Default=按类别默认（附属=Required、事务按是否含目标、角色=None）。</summary>
        [Export]
        public TargetRequirement TargetRequirement { get; set; } = TargetRequirement.Default;

        // ==================== 数据驱动目标规则（方案 A 主入口） ====================
        // TargetRules：声明式目标规则列表，tres Inspector 可直接配置，cs 也可构造。
        // 每条规则 = 一个粗筛大类(TargetKind) + 0..N 个精筛条件(TargetRestriction, AND)。
        // 合法目标 = 满足【任一】规则即可（OR）。evaluator 见 CardManager.IsLegalPlayTarget / MatchesRule。
        //
        // ───── 已确认的全部目标种类 → TargetRule 配置对照（后续新增只需加枚举+case，不改单卡）─────
        // ① 本方秘社（出现最多）      : TargetRule{ Kind=Council,   Restrictions=[Friendly] }
        // ② 目标角色                  : TargetRule{ Kind=Character }
        // ③ 目标本方角色              : TargetRule{ Kind=Character, Restrictions=[Friendly] }
        // ④ 目标敌方角色              : TargetRule{ Kind=Character, Restrictions=[Enemy] }
        // ⑤ 目标地区                  : TargetRule{ Kind=Area }   （地区非卡实例，走 TurnManager.PlayCard 的 Area 路径，
        //                                                         若需"城市地区"用下方 ⑥；城市子类别读 AreaCardData.SubCategories）
        // ⑥ 目标城市地区              : TargetRule{ Kind=Area,      Restrictions=[CurrentSubCategory], Param="城市" }
        // ⑦ 目标非核心角色            : TargetRule{ Kind=Character }（暂等同所有角色，无需额外条件）
        // ⑧ 目标本方暗藏者            : TargetRule{ Kind=Covert,    Restrictions=[Friendly] }
        // ⑨ 目标人类角色              : TargetRule{ Kind=Character, Restrictions=[CurrentSubCategory], Param="人类" }
        // ⑩ 目标人类或吸血鬼角色      : 两条规则 OR：
        //        TargetRule{ Kind=Character, Restrictions=[CurrentSubCategory], Param="人类" }
        //      + TargetRule{ Kind=Character, Restrictions=[CurrentSubCategory], Param="吸血鬼" }
        // ⑪ 目标吸血鬼角色            : TargetRule{ Kind=Character, Restrictions=[CurrentSubCategory], Param="吸血鬼" }
        // ⑫ 目标本方人类角色          : TargetRule{ Kind=Character, Restrictions=[Friendly, CurrentSubCategory], Param="人类" }
        // ⑬ 目标印刷类别为人类的角色  : TargetRule{ Kind=Character, Restrictions=[StaticSubCategory],  Param="人类" }
        // ⑭ 目标副名为"圣甲虫产业"的本方附属 : 两条规则 AND 于同一 rule：
        //        TargetRule{ Kind=Attachment, Restrictions=[Friendly, SubCardName], Param="圣甲虫产业" }
        // ⑮ （扩展位）目标名为某卡的附属 : TargetRule{ Kind=Attachment, Restrictions=[CardName], Param="卡名" }
        // ⑯ （组合精筛示例）敌方 + 非人类 + 印刷费用≥3：一条规则 AND 三个限制，
        //    NotCurrentSubCategory 与 CostAtLeast 共用 rule.Param，按 '|' 分段（第0段=子类别，第1段=费用门槛）：
        //        TargetRule{ Kind=Character,
        //                    Restrictions=[Enemy, NotCurrentSubCategory, CostAtLeast],
        //                    Param="人类|3" }   // NotCurrentSubCategory→"人类"；CostAtLeast→"3"
        //    ⚑ [2026-10-18] 本字段**只承载「打出目标」**（附属选宿主 / 事务选目标卡）。
        //      角色/附属的**激活目标**精筛请写在 `EffectData.Target.Restrictions/Param`（JC015 驱魔人即此形态）——
        //      两处判定同源 `TargetValidity.CheckRestrictions`，功能完全等价，但给角色卡配 TargetRules 会让
        //      `GetRequiresTarget()` 判为 true（角色卡被误判"打出需选目标"）⇒ JC119 免费打出链路会卡在
        //      "无任何合法目标 → 留在手牌"。
        //
        // 注：Friendly/Enemy 的"本方"以打出者/激活者 ControllerId 为准（见 MatchesRule 取 sourceController）。
        [Export]
        public Godot.Collections.Array<Script.Data.Effects.TargetRule> TargetRules { get; set; }
            = new Godot.Collections.Array<Script.Data.Effects.TargetRule>();

        /// <summary>
        /// 【JC082·"选择一项"的**打出**入口】打出时先让玩家**选一项**，再为所选项选目标
        /// （选项＝本卡 `TargetRules` 里**各类别**各一项，标签取该类别的中文名）。
        ///
        /// 与 `EffectData.Modes`（卡牌效果内部"选择一项"）的区别：那些模式的差异在**效果动作**，
        /// 本标志的差异在**结附目标类别**（JC082：借阅＝结附于角色／收藏＝结附于本方秘社），
        /// 效果本身按宿主种类各自生效 ⇒ 只能用"打出目标"表达，无法用 `Modes` 表达。
        /// 打出流程与 JC063 同款：`TurnManager.BeginModeCardPlay`（模式窗 → 该模式目标窗 → `PlayCard(modeIndex)`）。
        /// </summary>
        [Export]
        public bool PlayChoice { get; set; } = false;

        // ==================== 逻辑方法 ====================

        /// <summary>
        /// 取得该卡打出时允许的目标【大类】集合（供需要大类列表的调用方，如 UI 高亮）。
        /// 优先级：TargetRules(方案A) > 单卡 AllowedTargets 覆盖 > EffectData.Target 聚合 > 类别默认。
        /// 精确合法性仍由 CardManager.IsLegalPlayTarget 按 TargetRules 逐条 MatchesRule 裁决。
        /// </summary>
        public System.Collections.Generic.List<TargetKind> GetAllowedTargets()
        {
            // 0. 方案 A：从 TargetRules 聚合大类（去重）
            if (TargetRules != null && TargetRules.Count > 0)
            {
                var fromRules = new System.Collections.Generic.List<TargetKind>();
                foreach (var r in TargetRules)
                    if (r != null && r.Kind != TargetKind.None && !fromRules.Contains(r.Kind))
                        fromRules.Add(r.Kind);
                if (fromRules.Count > 0) return fromRules;
            }

            // 1. 单卡显式覆盖优先
            if (AllowedTargets != null && AllowedTargets.Count > 0)
                return new System.Collections.Generic.List<TargetKind>(AllowedTargets);

            // 2. 从 EffectDataList 聚合【打出时机】目标大类（仅事务卡 OnSorceryCast 打出结算）。
            //【打出/效果目标分离】角色/附属的激活、触发能力目标（CharacterActivated/AttachmentActivated/
            // EnterTrigger 等）是"激活时"选，与"打出时"无关，绝不在此聚合——否则 JC003（角色·激活能力）、
            // JC020/JC012（附属·激活能力）的激活目标会污染打出允许目标大类。
            //【K15】多目标槽位（`EffectData.TargetSlots`）的大类同样纳入聚合：
            //  卡文"选择目标本方角色和/或目标敌方角色 + 目标地区" 需要 UI 知道"要选角色与地区"。
            var fromEffects = new System.Collections.Generic.List<TargetKind>();
            if (EffectDataList != null)
            {
                foreach (var e in EffectDataList)
                {
                    if (e == null || e.Timing != EffectTiming.OnSorceryCast) continue;
                    if (Manager.MultiTargetSlots.IsMultiTarget(e))
                    {
                        foreach (var slot in e.TargetSlots)
                        {
                            var sk = slot?.Spec?.Kind ?? TargetKind.None;
                            if (sk != TargetKind.None && !fromEffects.Contains(sk)) fromEffects.Add(sk);
                        }
                        continue;
                    }
                    var t = e?.Target;
                    // 【WM052/072·2026-12-08】`NeedsAreaTarget`＝"打出时让玩家选一个地区"（十问 §4.2）。
                    // 它独立于 `Target.Kind`：WM052「置于**目标地区**」/ WM072「目标地区上的势力标志」
                    // 都写 `Kind=None` ＋ `NeedsAreaTarget=true`。旧聚合只看 `Target.Kind` ⇒ 客户端
                    // 允许的目标大类里根本没有 `Area`，空地区也能送进 `PlayCard`（用户实测）。
                    if (e?.NeedsAreaTarget == true && !fromEffects.Contains(TargetKind.Area))
                        fromEffects.Add(TargetKind.Area);
                    if (t == null || t.Kind == TargetKind.None) continue;
                    if (!fromEffects.Contains(t.Kind)) fromEffects.Add(t.Kind);
                }
            }
            if (fromEffects.Count > 0) return fromEffects;

            // 3. 类别默认推导
            var list = new System.Collections.Generic.List<TargetKind>();
            if ((CategoryFlag & CardCategory.Attachment) != 0)
            {
                list.Add(TargetKind.Character);
                list.Add(TargetKind.Attachment);
                list.Add(TargetKind.Council);
                list.Add(TargetKind.Area);
                list.Add(TargetKind.Covert);
            }
            // 角色/事务默认无 AllowedTargets（角色落点=地区，事务默认无目标）
            return list;
        }

        // 选地区的群体事务在结算时按 Kind 筛选地区内的对象。这个集合不产生额外的打出目标。
        internal bool CastTargetsAreaOnlyForMass()
        {
            if ((CategoryFlag & CardCategory.Sorcery) == 0 || TargetRules == null ||
                TargetRules.Count == 0 || EffectDataList == null) return false;
            bool area = false;
            foreach (var rule in TargetRules)
            {
                if (rule == null || rule.Kind == TargetKind.None) continue;
                if (rule.Kind != TargetKind.Area) return false;
                area = true;
            }
            if (!area) return false;
            bool group = false;
            foreach (var effect in EffectDataList)
            {
                if (effect?.Timing != EffectTiming.OnSorceryCast) continue;
                if (Manager.MultiTargetSlots.IsMultiTarget(effect) || effect.Modes?.Count > 0) return false;
                if (effect.Target is not { } target || target.Kind == TargetKind.None) continue;
                if (target.MassMode != MassMode.AllInArea || target.NeedsSelection) return false;
                group = true;
            }
            return group;
        }

        /// <summary>
        /// 该卡打出时是否需要选择目标。
        /// 职责划分：
        ///  - 玩家卡（角色/附属）为单目标，合法性由 TargetRules 判定；配置了任一 Kind != None 即需选目标。
        ///  - 事务卡可能需多目标，其目标合法性改由效果系统（EffectDataList 中 Target）判定，不再读 TargetRules。
        /// 优先级：单卡 TargetRequirement 覆盖 > EffectData.Target.NeedsSelection 聚合（事务卡等统一走此）> 类别默认。
        /// </summary>
        public bool GetRequiresTarget()
        {
            switch (TargetRequirement)
            {
                case TargetRequirement.Required: return true;
                case TargetRequirement.None: return false;
                default:
                    // 附属必须选目标
                    if ((CategoryFlag & CardCategory.Attachment) != 0) return true;

                    // 玩家卡方案 A 主入口：配置了任一 TargetRule(Kind != None) 即需选单目标。
                    // 注意：事务卡不在此分支判定，改由下方 EffectDataList 聚合（效果系统统一裁决）。
                    if (TargetRules != null)
                    {
                        foreach (var r in TargetRules)
                            if (r != null && r.Kind != TargetKind.None)
                                return true;
                    }

                    // 从 EffectDataList 聚合【打出时机】目标（仅事务卡 OnSorceryCast 打出结算）。
                    //【打出/效果目标分离】激活/触发能力目标（CharacterActivated 等）是"激活时"选，
                    // 与"打出时"无关，绝不在此判定——否则 JC003 角色卡会被其激活能力误判为"需要目标"。
                    //【K15】声明了多目标槽位的效果 → 一定需要选目标（逐槽收集）。
                    if (EffectDataList != null)
                    {
                        bool anyNeeds = false;
                        bool anyTarget = false;
                        foreach (var e in EffectDataList)
                        {
                            if (e == null || e.Timing != EffectTiming.OnSorceryCast) continue;
                            if (Manager.MultiTargetSlots.IsMultiTarget(e)) return true;
                            // 【WM052/072·2026-12-08】"打出时选一个目标地区"＝**必选**（与 `Target.Kind`
                            // 无关，见 `GetAllowedTargets` 同一注释）。地区槽由 `NeedsAreaTarget` 提供，
                            // 缺了它 ⇒ 空地区意图能一路走到 `PlaceHandCardToArea` 才退出（用户实测）。
                            if (e.NeedsAreaTarget) { anyTarget = true; anyNeeds = true; }
                            var t = e?.Target;
                            if (t == null || t.Kind == TargetKind.None) continue;
                            anyTarget = true;
                            if (t.NeedsSelection) anyNeeds = true;
                        }
                        if (anyTarget) return anyNeeds;   // 有目标声明则按 NeedsSelection 决定
                    }

                    // 兜底：有允许目标才需选（默认无目标则不打出时选择）；角色无需选（地区即落点）
                    return GetAllowedTargets().Count > 0;
            }
        }

        /// <summary>
        /// 验证当前可用的颜色和领域忠诚度是否满足卡牌需求（精确匹配，无替代）。
        /// </summary>
        /// <param name="availableColors">可用颜色及点数字典</param>
        /// <param name="availableDomains">可用领域及点数字典</param>
        /// <returns>满足所有需求返回 true，否则 false</returns>
        public bool ValidateLoyalty(
            System.Collections.Generic.Dictionary<CardColor, int> availableColors,
            System.Collections.Generic.Dictionary<MagicDomain, int> availableDomains)
            => ValidateLoyalty(availableColors, availableDomains, null, "打出");

        /// <summary>
        /// 【CQ029·2026-11-21 用户裁定】**带忠诚替代**的校验（1:1 点数替代）。
        ///
        /// 判定顺序（**不可颠倒**）：
        ///  ① 精确匹配满足 ⇒ 直接通过（旧路径逐字不变，替代规则不参与）；
        ///  ② 否则逐条试 `substitutions`，**任一条**能补齐即通过（多条并存＝"任一份许可"，
        ///     不做池子叠加——叠加会把同一批资产点数用两次，与 1:1 直接冲突）；
        ///  ③ 都没有 ⇒ 不满足。
        ///
        /// 单条替代的算法见 <see cref="SubstitutionCovers"/>：先本色自顶、缺口再吃替代池。
        /// </summary>
        /// <param name="channel">付费通道：`打出` / `现身`（决定该条替代许可是否适用本通道）。</param>
        public bool ValidateLoyalty(
            System.Collections.Generic.Dictionary<CardColor, int> availableColors,
            System.Collections.Generic.Dictionary<MagicDomain, int> availableDomains,
            System.Collections.Generic.IReadOnlyList<LoyaltySubstitutionSpec> substitutions,
            string channel = "打出")
        {
            if (SatisfiesLoyaltyExactly(availableColors, availableDomains)) return true;
            if (substitutions == null || substitutions.Count == 0) return false;
            foreach (var spec in substitutions)
                if (spec != null && SubstitutionCovers(spec, availableColors, availableDomains, channel)) return true;
            return false;
        }

        /// <summary>精确匹配（颜色与领域都要各自够数）。原 `ValidateLoyalty` 的判定体，一字未改。</summary>
        private bool SatisfiesLoyaltyExactly(
            System.Collections.Generic.Dictionary<CardColor, int> availableColors,
            System.Collections.Generic.Dictionary<MagicDomain, int> availableDomains,
            System.Collections.Generic.HashSet<CardColor> ignoreColors = null)
        {
            // 检查所有颜色忠诚度需求
            // 【MSWM04②·2026-12-01】`ignoreColors` ＝ 秘社持续"忽略某颜色忠诚需求"（梦魇主母忽略【紫】）：
            // 被忽略颜色的需求**视同不存在**（既不算缺口、也不要求点数），其余需求逐字不变。
            foreach (var req in ColorLoyaltyRequirements)
            {
                if (ignoreColors != null && ignoreColors.Contains(req.Color)) continue;
                if (availableColors == null || !availableColors.TryGetValue(req.Color, out int c) || c < req.Amount)
                    return false;
            }
            // 检查所有领域忠诚度需求
            foreach (var req in DomainLoyaltyRequirements)
                if (availableDomains == null || !availableDomains.TryGetValue(req.Domain, out int d) || d < req.Amount)
                    return false;
            return true;
        }

        /// <summary>
        /// 【MSWM04②·2026-12-01】**忽略指定颜色忠诚需求**的校验（秘社持续"忽略所有本方卡牌上的
        /// 所有【紫】忠诚需求"）。语义：`ignoreColors` 中的颜色需求视同不存在，其余颜色/领域需求
        /// 仍须精确满足（不做替代）。调用方＝`PlayerManager.CanPayLoyalty`（精确匹配不满足时、
        /// 替代判定之前的第二段）。
        /// </summary>
        public bool ValidateLoyaltyIgnoringColors(
            System.Collections.Generic.Dictionary<CardColor, int> availableColors,
            System.Collections.Generic.Dictionary<MagicDomain, int> availableDomains,
            System.Collections.Generic.HashSet<CardColor> ignoreColors)
        {
            if (ignoreColors == null || ignoreColors.Count == 0) return false;
            return SatisfiesLoyaltyExactly(availableColors, availableDomains, ignoreColors);
        }

        /// <summary>
        /// 【CQ029】单条替代许可能否补齐本卡的忠诚需求。
        ///
        /// 算法（1:1 点数替代）：
        ///  1. 复制一份可用点数当"余额"；
        ///  2. **每条需求先用自己的本色顶**（`use = min(余额, 需求)`）——这一步保证多色需求不会
        ///     把同一批点数重复计入（否则"绿1红1紫1"会被算成只需 1 点）；
        ///  3. 顶不上的部分＝缺口；若该需求种类**不在**允许替代的范围（`AppliesTo`）⇒ 直接不通过；
        ///  4. 替代池＝替代源颜色**剩余**的点数之和；`缺口 ≤ 池` 即通过。
        ///
        /// 例（用户裁定原话）：需求【黄】3、资产区绿1红1紫1 ⇒ 缺口 3（黄0点）、池 3 ⇒ 通过。
        /// 例：需求【黄】1＋【绿】3、资产区黄3绿1 ⇒ 黄顶1（剩黄2，非替代源不计池）、绿顶1、
        ///     绿缺2、池＝绿0 ⇒ 不通过（总量 4=4 但黄的点数不能替代绿）。
        /// </summary>
        private bool SubstitutionCovers(
            LoyaltySubstitutionSpec spec,
            System.Collections.Generic.Dictionary<CardColor, int> availableColors,
            System.Collections.Generic.Dictionary<MagicDomain, int> availableDomains,
            string channel)
        {
            // —— 适用范围三重门禁（任一不成立 ⇒ 本许可不适用，不是"报错"而是"换下一条"） ——
            if (!ChannelMatches(spec.Channels, channel)) return false;
            if (spec.RequireUnique && string.IsNullOrWhiteSpace(UniqueField)) return false;
            if (spec.RequireCategory != CardCategory.None && (CategoryFlag & spec.RequireCategory) == 0) return false;
            if (string.IsNullOrWhiteSpace(spec.SourceColors)) return false;   // 没写替代源 ⇒ fail-closed

            bool allowColor, allowDomain;
            switch ((spec.AppliesTo ?? "").Trim())
            {
                case "全部": case "": allowColor = true; allowDomain = true; break;
                case "颜色": allowColor = true; allowDomain = false; break;
                case "领域": allowColor = false; allowDomain = true; break;
                default:
                    Godot.GD.PrintErr($"[PlayerCardData] ⚠ LoyaltySubstitution.AppliesTo='{spec.AppliesTo}' 未登记"
                        + "（只支持 颜色/领域/全部）→ 本条替代不生效（fail-closed）");
                    return false;
            }

            // —— 替代源颜色解析（全库唯一映射 `CardColorNames`） ——
            var sources = new System.Collections.Generic.List<CardColor>();
            foreach (var raw in spec.SourceColors.Split(';'))
            {
                string s = raw.Trim();
                if (s.Length == 0) continue;
                if (!Script.Manager.CardColorNames.TryParse(s, out var srcColor))
                {
                    Godot.GD.PrintErr($"[PlayerCardData] ⚠ LoyaltySubstitution.SourceColors 含未登记颜色「{s}」"
                        + " → 本条替代不生效（fail-closed）");
                    return false;
                }
                if (!sources.Contains(srcColor)) sources.Add(srcColor);
            }
            if (sources.Count == 0) return false;

            // 余额副本（不修改调用方字典）
            var colorLeft = new System.Collections.Generic.Dictionary<CardColor, int>();
            if (availableColors != null)
                foreach (var kv in availableColors) colorLeft[kv.Key] = kv.Value;
            var domainLeft = new System.Collections.Generic.Dictionary<MagicDomain, int>();
            if (availableDomains != null)
                foreach (var kv in availableDomains) domainLeft[kv.Key] = kv.Value;

            int deficit = 0;

            foreach (var req in ColorLoyaltyRequirements)
            {
                int have = colorLeft.TryGetValue(req.Color, out int cv) ? cv : 0;
                int use = System.Math.Min(have, req.Amount);
                colorLeft[req.Color] = have - use;
                int missing = req.Amount - use;
                if (missing <= 0) continue;
                if (!allowColor) return false;   // 颜色需求不可替代 ⇒ 必须本色满足
                deficit += missing;
            }

            foreach (var req in DomainLoyaltyRequirements)
            {
                int have = domainLeft.TryGetValue(req.Domain, out int dv) ? dv : 0;
                int use = System.Math.Min(have, req.Amount);
                domainLeft[req.Domain] = have - use;
                int missing = req.Amount - use;
                if (missing <= 0) continue;
                if (!allowDomain) return false;  // 领域需求不可替代 ⇒ 必须本色满足
                deficit += missing;
            }

            if (deficit <= 0) return true;

            int pool = 0;
            foreach (var c in sources)
                if (colorLeft.TryGetValue(c, out int left) && left > 0) pool += left;

            if (pool < deficit)
            {
                Godot.GD.Print($"[PlayerCardData] 忠诚替代不足：{CardName} 缺口 {deficit}，"
                    + $"替代池 {pool}（源={spec.SourceColors}）→ 不满足");
                return false;
            }
            Godot.GD.Print($"[PlayerCardData] ✓ 忠诚替代成立：{CardName} 缺口 {deficit} ≤ 替代池 {pool}"
                + $"（源={spec.SourceColors}，通道={channel}）");
            return true;
        }

        /// <summary>该条替代许可是否覆盖本次付费通道（`Channels` 空＝两条都覆盖）。</summary>
        private static bool ChannelMatches(string channels, string channel)
        {
            if (string.IsNullOrWhiteSpace(channels) || string.IsNullOrWhiteSpace(channel)) return true;
            foreach (var raw in channels.Split(','))
                if (string.Equals(raw.Trim(), channel.Trim(), System.StringComparison.Ordinal)) return true;
            return false;
        }

        /// <summary>获取总调查值（基础 + 先攻加成，若为先攻）</summary>
        public int GetTotalInvestigation(bool isFirst) => Investigation + (isFirst ? FirstStrikeInvestigation : 0);

        /// <summary>获取总战力值（基础 + 先攻加成，若为先攻）</summary>
        public int GetTotalStrength(bool isFirst) => Strength + (isFirst ? FirstStrikeStrength : 0);

        /// <summary>获取总力量值（基础 + 先攻加成，若为先攻）</summary>
        public int GetTotalPower(bool isFirst) => Power + (isFirst ? FirstStrikePower : 0);

        /// <summary>是否具有防御能力（Defense >= 0）</summary>
        public bool HasDefense => Defense >= 0;

        // ==================== 复制品（CQ005 用户裁定 2026-11-30）====================

        /// <summary>
        /// 【CQ005·2026-11-30 用户裁定】为"**成为某张牌的复制品**"造一份**实例私有**的模板副本。
        ///
        /// 口径原文：「复制只改变卡片实例 CQ005，不改模板，只复制目标的模板，包括效果、能力图标、子类别、
        /// 魔法领域、副卡名（除了卡名和编号以外几乎所有模板属性），不复制标志等动态属性」。
        /// 追加裁定（同一日）：「**卡名和独有卡名都不复制**」⇒ `UniqueField` 与 `IsUnique` 也保留复制者自己的。
        ///
        /// 因此本方法**只读** <paramref name="source"/>（＝被复制目标那张卡的印刷模板／它自己的模板），
        /// **绝不修改**它，返回一个全新 <see cref="PlayerCardData"/> 挂到实例上（`CardInstance.ApplyCopyOf`）。
        ///  · 卡名与编号**不复制**（`keepCardName` / `keepUid` 保留复制者自己的）——卡文"其名称仍为换生灵马克西姆"；
        ///  · **独有卡名也不复制**（`keepUniqueField` / `keepIsUnique` 同样保留复制者自己的，用户 2026-11-30 追加裁定）；
        ///  · 标记/指示物/伤害/横置/控制者/所在区/授予等**动态状态根本不在模板上**，天然不会被复制；
        ///  · `EffectDataList` **按引用共享**（效果是声明式数据、运行期按实例记账），并在调用方追加"仍然具有此能力"。
        ///  · **不复制** `RelatedCardUID` / `AlternateFormPath` / `AlternateFormUid`：这三个是**身份指针**
        ///    （指向另一张卡的编号／另一面），与"编号"同类；且复制模板在 `CardInstance.Template` 里优先级高于转变面，
        ///    把它们带过来只会造出一个永远不生效的死开关（误导后续维护者）。
        /// </summary>
        public PlayerCardData CloneForCopy(string keepCardName, string keepUid,
            string keepUniqueField = null, bool keepIsUnique = false)
        {
            var c = new PlayerCardData
            {
                UID = keepUid,
                CardName = keepCardName,
                SubCardName = SubCardName,
                Score = Score,

                Cost = Cost,
                ColorLoyaltyRequirements = CopyArr(ColorLoyaltyRequirements),
                DomainLoyaltyRequirements = CopyArr(DomainLoyaltyRequirements),
                RequiresCoreLoyalty = RequiresCoreLoyalty,

                CategoryFlag = CategoryFlag,
                CharacterWhileAttached = CharacterWhileAttached,
                SubCategories = CopyArr(SubCategories),
                Colors = CopyArr(Colors),
                MagicDomains = CopyArr(MagicDomains),
                Organization = Organization,

                Investigation = Investigation,
                Strength = Strength,
                Power = Power,
                FirstStrikeInvestigation = FirstStrikeInvestigation,
                FirstStrikeStrength = FirstStrikeStrength,
                FirstStrikePower = FirstStrikePower,
                Defense = Defense,

                SecretValue = SecretValue,
                SecretValueConditional = SecretValueConditional,
                SecretValueCondition = SecretValueCondition,

                ExtraCostDescription = ExtraCostDescription,
                IsExtraCostMandatory = IsExtraCostMandatory,
                ExtraCost = ExtraCost,
                Effects = CopyArr(Effects),
                CanAdvance = CanAdvance,
                SecretPlan = SecretPlan,
                SecretPlanNeedsCovertMark = SecretPlanNeedsCovertMark,
                LimitToActionPhaseOnly = LimitToActionPhaseOnly,
                PlayableFromGraveyard = PlayableFromGraveyard,
                PlayFromGraveyardOnly = PlayFromGraveyardOnly,
                CannotBePlayedNormally = CannotBePlayedNormally,

                // 独有卡名**不复制**（用户 2026-11-30 裁定：「卡名和独有卡名都不复制」）⇒ 由调用方传入
                // **自己**的独有身份；缺省 null/false 表示复制品不带独有身份（不会进独有复数裁决）。
                UniqueField = keepUniqueField,
                IsUnique = keepIsUnique,
                UnlimitedDeckCopies = UnlimitedDeckCopies,
                RequiredCouncilOrganization = RequiredCouncilOrganization,
                RequiredCouncilUid = RequiredCouncilUid,

                AllowedTargets = CopyArr(AllowedTargets),
                TargetRequirement = TargetRequirement,
                TargetRules = CopyArr(TargetRules),
                PlayChoice = PlayChoice,
            };

            // 效果：**共享同一批 `EffectData` 引用**（不是深拷贝）。效果是声明式数据，运行期状态
            // （使用次数/时机登记）全在实例账本上，共享不会串台；深拷贝反而会让"同一条 EffectId"
            // 在注册表里出现两份、且卡文文本对不上号。
            if (EffectDataList != null)
                foreach (var e in EffectDataList)
                    if (e != null) c.EffectDataList.Add(e);
            c._effectsInjected = true;   // 副本不是卡池模板，绝不再走 `EnsureEffects`
            return c;
        }

        private static Array<T> CopyArr<T>(Array<T> src)
        {
            var a = new Array<T>();
            if (src != null) foreach (var v in src) a.Add(v);
            return a;
        }
    }
}
