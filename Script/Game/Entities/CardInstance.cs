using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Script.Game.Entities
{
    /// <summary>
    /// 【XQ 批M·2026-11-04】外部"拥有者级类别改写"对某个子类别名的裁决结果。
    /// 由 `EffectEngine` 的常驻规则（XQ015 爱弗罗德庄园）给出，`CardInstance.HasSubCategory` /
    /// `EffectiveSubCategories` 消费。缺省 <see cref="None"/> ＝ 不改写（旧行为逐字不变）。
    /// </summary>
    public enum SubCategoryOverride
    {
        /// <summary>没有外部规则涉及这个类别名 ⇒ 按实例账本判。</summary>
        None = 0,
        /// <summary>外部规则**赋予**该类别（即使实例账本里没有，也算具有）。</summary>
        Added = 1,
        /// <summary>外部规则**抹除**该类别（即使实例账本里有，也算不具有）。</summary>
        Removed = 2,
    }

    public class CardInstance
    {
        public bool ScoreGainPrevented { get; set; }
        // ---------- 静态数据 ----------
        /// <summary>
        /// 【转变·2026-11-08 用户口径】当前**有效模板**＝"转变后那一面"优先，没有转变就是印刷面。
        ///
        /// 转变的语义（用户原话）：**卡直接变为另一张卡**（MSJZ02 盛夏王廷 → ZHMSJZ02 凛冬王廷），
        /// **失去原来的效果、获得新的效果**；再次转变则变回原来的卡。
        ///
        /// 实现取"换模板"而非"换实例"：`UID / StableId / OwnerId / 所在区 / 结附封印关系 / 卡上标志`全部保留
        /// —— 规则上它是**同一张卡**，只是两面不同。因为所有规则读取都经 `PlayerTemplate` / `CouncilTemplate`
        /// 等派生属性，模板一换，效果、卡名、费用、类别、分数随之整体切换，不需要在效果层逐个特判。
        /// ⚠ 不要把转变做成"新实例替换"：那会让"失去原来的效果"变成"旧卡离场 + 新卡进场"，
        /// 连带触发离场/进场时机，与卡文不符。
        /// </summary>
        public BaseCardData Template => _copyTemplate != null
            ? _copyTemplate
            : (_transformTemplate ?? _baseTemplate);

        /// <summary>
        /// 【CQ005·2026-11-30 用户裁定】**复制品模板**（实例私有副本；未复制时为 null）。
        ///
        /// 口径原文：「复制只改变卡片实例 CQ005，**不改模板**，只复制目标的模板，包括效果、能力图标、
        /// 子类别、魔法领域、副卡名（除了卡名和编号以外几乎所有模板属性），**不复制标志等动态属性**」。
        ///
        /// 为什么是"实例私有副本"而不是"把 `_baseTemplate` 换成目标的模板"：
        ///  · 模板是 `PlayerCardData` 资源，多张同名牌共享同一个对象——直接换会把**牌库里所有同名牌**一起改掉；
        ///  · 也不能直接指向目标的模板对象：复制者必须保留**自己的卡名与编号**（卡文），而目标的卡名就在那份模板上；
        ///    共享引用改不了，改了就污染目标卡。
        /// 因此由 `PlayerCardData.CloneForCopy` 造一份新模板（卡名/编号换成自己的、其余按目标拷），挂在这里。
        ///
        /// 优先级：复制 > 转变 > 印刷。复制中的卡再"转变"不会生效（`Template` 被复制品挡住）——
        /// 这也正是 `CloneForCopy` 不带 `AlternateForm*` 的原因（不留死开关）。
        /// 生命周期：**离场即作废**（`ResetToBaseState` 清）；翻面/换区等版本号变动**不**作废
        /// （与转变不同：卡文没有"复制品一离开那个状态就失效"的语义，复制是"它变成了什么"）。
        /// </summary>
        public PlayerCardData CopyTemplate => _copyTemplate;

        /// <summary>本卡当前是否是"某张牌的复制品"。</summary>
        public bool IsCopying => _copyTemplate != null;

        /// <summary>复制来源那**印刷模板的 UID**（快照投影用：客户端据此重建同一份复制品模板）。</summary>
        public string CopySourceTemplateUid => _copySourceTemplateUid;
        private string _copySourceTemplateUid = "";

        /// <summary>复制时按卡文"仍然具有此能力"保留的那条效果（`EffectId`；空＝无）。</summary>
        public string CopyRetainedEffectId => _copyRetainedEffectId ?? "";
        private string _copyRetainedEffectId;
        private PlayerCardData _copyTemplate;

        /// <summary>印刷面模板（转变前的那一面；未转变时与 <see cref="Template"/> 相同）。</summary>
        public BaseCardData BaseTemplate => _baseTemplate;

        /// <summary>转变后的模板（未转变为 null）；UI 据 <see cref="IsTransformed"/> 把卡倒置。</summary>
        public BaseCardData TransformTemplate => _transformTemplate;

        /// <summary>当前是否处于"转变后"的一面。</summary>
        public bool IsTransformed => _transformTemplate != null;

        public PlayerCardData PlayerTemplate => Template as PlayerCardData;
        public AreaCardData AreaTemplate => Template as AreaCardData
            ?? (CurrentZone is CardZone.AreaZone or CardZone.ScoreZone ? PlayerTemplate?.GetTaskAreaView() : null);
        public CouncilCardData CouncilTemplate => Template as CouncilCardData;

        // 模板双面账本：`_baseTemplate` 是构造时给的印刷面（不可变），`_transformTemplate` 是转变后的一面。
        private BaseCardData _baseTemplate;
        private BaseCardData _transformTemplate;

        // ---------- 唯一标识 ----------
        public string UID { get; private set; }

        /// <summary>
        /// 【2026-11-06·A2】**不透明稳定身份**（同一局内恒定，隐藏占位也带）。
        ///
        /// 与 `UID` 的分工：`UID` 是"这张卡的键"，但在客户端会因信息隔离被换成 `hidden_...` 占位；
        /// `StableId` 是"这还是不是同一张卡"，永不被抹掉，服务端建实例时按单调计数器分配
        /// （`CardManager.CreateCardInstance`），客户端从快照回填（`CardManager.RebuildFromRef`）。
        /// 表现层据此把"牌库/对手手牌 → 公开区"这两段身份断裂接起来（见 `CardPoseLedger`）。
        /// </summary>
        public int StableId { get; set; }

        // ---------- 目标有效性版本号（D16 丢失目标新方案） ----------
        // 每当卡的"会改变其作为目标合法性"的状态发生变化（区域移动 / 翻面 / 控制者变化 /
        // 子类别授予或撤销等）时自增。堆叠条目入栈时记录此值；结算时若目标实例仍存在但
        // VersionId 与入栈时不同，即判目标丢失（无需再为每个属性效果单独广播）。
        // 与 UID 互补：UID=身份（整局不变，定位"哪张卡"）；VersionId=状态版本（判"是否还是入栈时那张合法目标"）。
        public int VersionId { get; private set; } = 0;
        internal bool IsCopiedSpellSource { get; set; }
        /// <summary>自增状态版本号。**附带效果**：按用户 2026-09 口径，版本号变动时该卡的
        /// "每回合只能发动一次/两次"限制**重新可用**（`_abilityUsesThisTurn` 一并清空）。</summary>
        public void BumpVersion()
        {
            int? faceUpFieldVersion = CaptureFaceUpFieldVersion();
            BumpVersionForTransition();
            if (faceUpFieldVersion.HasValue) FaceUpFieldVersionAdvancedHook?.Invoke(this, faceUpFieldVersion.Value);
        }

        internal void BumpVersionForTransition(bool preserveTransform = false)
        {
            AdvanceVersion(preserveTransform);
            ClearCountersOnVersionChange();
        }

        // 区位迁移与翻面需等动作完成后再开返核窗，所以由这些调用方保存变版前的事实。
        internal int? CaptureFaceUpFieldVersion()
            => (CurrentZone is CardZone.AreaZone or CardZone.AttachedZone) && !IsCovert && !IsPlanFaceDown
                ? VersionId : null;

        private void AdvanceVersion(bool preserveTransform = false)
        {
            // 【JZ065·2026-11-26 用户口径】"转变卡版本号变动需要变回原来的卡，包括翻面、离开地区
            // 等所有会导致版本号变动的效果。"
            //
            // 判据挂在**版本号自增处**（唯一真源），而不是各条迁区/翻面路径上——与上面指示物消失
            // （`VersionAdvancedHook`）同一理由：只补 `MoveTo*` 会漏掉"只刷版本号、不换区"的翻面
            // （`SetCovert`），而翻面恰恰是最常见的一种。
            // 两个闸门：
            //  · `_applyingTransform`：`ApplyTransform` 自己那一次 bump 不能把刚换上的面回退掉；
            //  · `_revertingTransform`：回退过程会经 `RefreshAfterTemplateChange`，防止再进本分支。
            if (IsTransformed && !preserveTransform && !_applyingTransform && !_revertingTransform)
                RevertTransformOnVersionChange();

            VersionId++;
            ResetAbilityUsesThisTurn();   // 【K23】版本号变动 → 使用次数限制重置（用户口径）
            // 【指示物·2026-11-25 用户口径】"指示物角色/附属**只要改变了版本号**就消失（含翻面）"。
            // 钩子挂在**版本号自增处**（唯一真源），而不是各条迁区路径——否则"只刷版本号、不换区"的
            // 翻面／转变必然漏（2026-11-24 那版只接在 `MoveTo*` 首行，翻面后指示物仍留在场上，实测复现）。
            // 表现层/规则层的实际消失动作由 Controller 侧（`ZoneManager.VanishTokenOnVersionChange`）执行。
            VersionAdvancedHook?.Invoke(this);
        }

        /// <summary>
        /// 普通区位迁移和潜伏／现身在变版时清除卡上标志。地区毁灭状态按既有例外保留。
        /// 卡面转变及转回沿用版本和次数规则，同时保留全部标志；客户端恢复只同步权威状态。
        /// </summary>
        private void ClearCountersOnVersionChange()
        {
            if (_counters == null || _counters.Count == 0) return;
            int cleared = 0, kept = 0;
            foreach (var key in new System.Collections.Generic.List<string>(_counters.Keys))
            {
                if (IsCardStateCounter(key)) { kept++; continue; }
                _counters.Remove(key);
                cleared++;
            }
            if (cleared == 0) return;
            Godot.GD.Print($"[CardInstance] 版本号变化 ⇒ 清空指示物（{PlayerTemplate?.CardName ?? UID}，{cleared} 种，v{VersionId}"
                + (kept > 0 ? $"，保留状态标志 {kept} 种" : "") + "）");
            RebuildAttributeFields();
        }

        /// <summary>
        /// **不属于"卡身上的指示物"、必须随卡走的规则状态标志**。
        ///
        /// 目前只有 `毁灭标志`：它的语义是**地区被毁灭**这个规则状态（`AreaManager.IsAreaDestroyed`），
        /// 存在地区卡实例的 `Counters` 上只是存储选择（见 `AreaManager` 的"存储选择"注释）。
        /// 用户 2026-11-08 口径：「地区被赢取的时候会把毁灭标志**一起加入玩家计分区**，每个毁灭标志 -1 分」
        /// ⇒ 它必须跟着地区卡进得分区；若在这里被清掉，赢取瞬间扣分就凭空不发生
        /// （实测：`JzRemainderCardTests.TestJZ042…` 期望 -2、实际 0）。
        ///
        /// ⚠ 与用户 2026-11-23 口径（"任何理由导致版本号变化都直接消失"）不冲突：
        /// 那条针对的是**角色/附属身上的指示物**（时间标志、锁定标志、图标标志、创伤标志…）；
        /// 毁灭标志是"地区的属性"，不是"卡上的挂件"，规则上本来就跨区跟随。
        /// ⚠ 字面量必须与 `AreaManager.DestroyMarkName` 一致——由 `CounterLifetimeTests` 的
        /// `TestCounter_毁灭标志不随版本号消失` 与反射比对守住，改一处不改另一处会红。
        /// </summary>
        public const string AreaDestroyStateCounter = "毁灭标志";

        private static bool IsCardStateCounter(string key)
            => string.Equals(key, AreaDestroyStateCounter, System.StringComparison.Ordinal);
        // C/S 化·第一批：快照重建时按权威态恢复版本号（覆盖自增，保证双端一致）
        internal void SyncVersion(int v) => VersionId = v;
        // C/S 化·第一批：快照重建时按权威态恢复 UID（极端路径：实例晚于快照建立）
        internal void SetUid(string uid) => UID = uid;

        // ---------- 所属与控制 ----------
        public int OwnerId { get; set; }
        public int ControllerId { get; set; }

        /// <summary>
        /// **有效控制者**＝"谁在操控这张牌"的唯一口径：`ControllerId > 0 ? ControllerId : OwnerId`。
        /// 附属卡**同样有控制者**（＝打出它的玩家）；结附于**地区**时没有宿主卡，控制者依旧成立
        /// （`AttachAndRegister(host=null)` 走 `MoveToAttachedZone`，控制者＝打出者）。
        /// 仅当两者都无效（0）时才返回 0，调用方须自行兜底。
        /// 消费点：结附（`ZoneManager.AttachAndRegister`）、效果去处（`EffectEngine.MoveToZone`）、
        /// 触发归属（`TriggerRegistry`）、"你赢取本地区"类谓词——避免"控制者为 0"时
        /// 卡被塞进"玩家0 的资产区"或被判成别人的附属。
        /// </summary>
        public int EffectiveControllerId => ControllerId > 0 ? ControllerId : OwnerId;

        // ---------- 区域信息 ----------
        public CardZone CurrentZone { get; set; } = CardZone.Deck;
        public string ZoneDetailId { get; set; } // 如地区ID、附属目标UID等

        // ---------- 动态能力值（当前实际值） ----------
        public int CurrentInvestigation { get; set; }
        public int CurrentStrength { get; set; }
        public int CurrentPower { get; set; }
        public int CurrentDefense { get; set; }

        /// <summary>
        /// 【XQ 批1·2026-10-31】**印刷防御力的临时覆盖值**（-1 ＝无覆盖，回落到 `PlayerTemplate.Defense`）。
        /// 卡文出处：XQ007 圣水「所有…具有魔法领域图标的角色，其**印刷防御力成为1**直到回合结束」。
        /// **为什么不能直接用 `CurrentDefense = 1`**：`CurrentDefense` 是**派生值**，任何一次
        /// `RebuildAttributeFields`（先手重算/光环重算/形态重算/授予变化）都会把它从模板重算回去，
        /// 覆盖会凭空消失；而"印刷值"是重算的**输入**，必须改在输入层才对重算免疫。
        /// **与 `Gain{"防御", N}` 的区别**：那是"±N 修正"（叠加，走 7c 账本）；本字段是"**成为 N**"
        /// （替换基准，不叠加）——两者语义不同，按判据 B 不可替代，故单开字段而非复用数量通道。
        /// 生效范围：只影响**基础防御**；已授予的 `Attribute:防御` 仍照常在其上叠加
        /// （对应 XQ007 FAQ：圣水生效回合中，防御力仍可被其他改变防御力的能力影响）。
        /// 生命周期：由 `EffectEngine.ApplyGain` 设置并在"直到回合结束"时效项里还原（`Kind = "PrintedDefense"`）。
        /// </summary>
        public int PrintedDefenseOverride { get; set; } = -1;

        /// <summary>
        /// 【XQ 批1·2026-10-31】设置"印刷防御力覆盖值"并**立刻重算**（`-1` ＝清除覆盖、回落模板值）。
        /// 走 `RebuildAttributeFields` 而不是直接改 `CurrentDefense`：印刷值是重算的**输入**，
        /// 只改派生字段会在下一次重算时被冲掉（这就是本字段存在的理由）。
        /// 唯一调用方＝`EffectEngine.ApplyGain` 的 `"印刷防御力"` 分支与时效撤销。
        /// </summary>
        public void SetPrintedDefenseOverride(int value)
        {
            PrintedDefenseOverride = value;
            RebuildAttributeFields();
        }

        /// <summary>
        /// 【⑯ 动态防御力·2026-11-11 用户裁定】「其防御力**等于**某动态值」的**基准覆盖值**
        /// （-1 ＝无该效果，回落到 `PrintedDefenseOverride` / 印刷值）。
        ///
        /// 卡文出处：ZHJZ065「持续：其防御力等于葛丽特和汉塞尔上封印着的牌的数量」、
        /// JZ018-5「冬将军的防御力等于本方仙灵角色数量」、
        /// JZ073-2「道祖神的防御力等于其所结附地区上的本方势力标志数量」。
        ///
        /// 与 `PrintedDefenseOverride` 的分工：那个是"**印刷**值成为 N"（一次性时效，谁都能读到"印刷值变了"），
        /// 本字段是"**当前**防御力成为 N"（持续设定，随局面实时变化）。两者都是**基准覆盖**而不是 ±N 修正
        /// —— 已授予的 `Attribute:防御` 与「防御力标志」仍照常在其上叠加（与 XQ007 圣水同一口径：
        /// "成为 N"之后仍可被其他改变防御力的能力影响）。
        ///
        /// 优先级：动态 > 印刷覆盖 > 模板印刷。之所以动态最高：卡文写的是"防御力**等于**"，是持续生效的
        /// 设定值；若被一次"印刷值成为1"压住会直接答错。
        ///
        /// 生命周期：唯一写入口＝`EffectEngine.RefreshDynamicDefense`（登记 `StaticKind.DefenseSetByDynamic`
        /// 的卡在局面变化时重算）；离场/转变/注销时由引擎复位成 -1。
        /// ⚠ 不能写成"直接把 `CurrentDefense` 设成 N"——`CurrentDefense` 是派生值，任何一次重算都会冲掉它。
        /// </summary>
        public int DynamicDefenseOverride { get; set; } = -1;

        /// <summary>设置动态防御基准覆盖值并立刻重算（-1 ＝清除）。唯一调用方＝`EffectEngine.RefreshDynamicDefense`。</summary>
        public void SetDynamicDefenseOverride(int value)
        {
            if (DynamicDefenseOverride == value) return;
            DynamicDefenseOverride = value;
            RebuildAttributeFields();
        }

        /// <summary>
        /// 【NP57·2026-11-17】**外部来源按"本卡自己身上的标志数"给出的防御力增量**（可正可负，0 ＝无）。
        /// 卡文出处：XG016「在本方角色上每有一个时间标志，该本方角色就获得+1防御力；在敌方角色上每有一个时间标志，
        /// 该敌方角色就获得-1防御力」——增减量随**每张卡自己的标志数**变，且本方加、敌方减。
        ///
        /// 与 `DynamicDefenseOverride` 的分工：那个是"**成为** N"（替换基准，优先级最高）；
        /// 本字段是"**±N 修正**"，叠加在"基础防御 ＋ 授予属性 ＋ 防御力标志"之上、**创伤削减之前**
        /// （顺序与 `EffectEngine.MarkerScaledDefenseDeltaOf` 的口径一致：先加满再削减上限）。
        ///
        /// 生命周期：**唯一写入口**＝`EffectEngine.RefreshMarkerScaledDefense`（声明
        /// `StaticKind.DefensePerMarkerBySide` 的来源在局面变化时全场重算）。注销/离场/转变时由引擎归零。
        /// ⚠ 不能改成"遍历一次直接加 `CurrentDefense`"：`CurrentDefense` 是派生值，任何一次重算都会冲掉。
        /// </summary>
        public int MarkerDefenseDelta { get; private set; }

        /// <summary>设置"按标志数缩放"的防御增量并立刻重算（0 ＝清除）。唯一调用方＝`EffectEngine.RefreshMarkerScaledDefense`。</summary>
        public void SetMarkerDefenseDelta(int value)
        {
            if (MarkerDefenseDelta == value) return;   // 幂等：高频重算下避免无谓的整卡重算
            MarkerDefenseDelta = value;
            RebuildAttributeFields();
        }

        // ---------- 魔法领域（实例层，JC060 光环可运行时授予） ----------
        // 初始化时从模板静态 MagicDomains 拷贝；运行时授予（如 JC060 给无领域角色加"心"）经 GrantMagicDomain 追加。
        // 规则/UI 判断"是否具有某领域图标"统一读此集合（而非仅模板），确保光环授予后对其他效果可见。
        public List<MagicDomain> MagicDomains { get; } = new List<MagicDomain>();
        public bool HasMagicDomain(MagicDomain d) => MagicDomains.Contains(d);

        /// <summary>
        /// 【P1】是否"具有魔法领域图标"（供 `TargetRestriction.HasMagicDomainIcon` 等复用，两端同源）。
        /// 判定顺序：实例当前领域（已含运行时授予）非空 → 真；否则回退模板印刷领域，并忽略 `-1` 哨兵（= 印刷"无领域"）。
        /// 之所以回退模板：`MagicDomains` 仅由 `ResetToBaseValues` 从模板拷入，未经过该步的实例（如尚在手牌）会是空表。
        /// </summary>
        public bool HasAnyMagicDomainIcon
        {
            get
            {
                if (MagicDomains.Count > 0) return true;
                var tmplDomains = PlayerTemplate?.MagicDomains;
                if (tmplDomains == null) return false;
                foreach (var d in tmplDomains)
                    if ((int)d != -1) return true;
                return false;
            }
        }

        // ---------- 先手能力值（当前实际值，含持续效果加成） ----------
        // 白眼=先手调查能力：持续效果满足前提时，每"白眼"给 FirstStrikeInvestigation +1（对应卡文"白眼白眼"叠加）。
        public int CurrentFirstStrikeInvestigation { get; set; }
        
        
        public int CurrentFirstStrikeStrength { get; set; }

        // ---------- 【2026-10 用户口径·层级计算】7 种属性的"先手三条"统一读法 ----------
        // 先手属性＝**印刷先手值 ＋ 运行期授予的先手属性**（不再折进基础属性）；
        // 对抗/UI 的加算点在 `AreaStatsCalculator.ValueOf`（层序之后），三处（结算/卡面/合计）同源。
        /// <summary>先手调查（白眼）总值＝印刷 `FirstStrikeInvestigation` ＋ 授予的"先手调查" ＋ ［白眼］图标标志数。</summary>
        public int FirstStrikeInvestigationTotal
            => CurrentIconCount("先手调查");
        /// <summary>先手战斗（白刀）总值＝印刷 `FirstStrikeStrength` ＋ 授予的"先手战斗" ＋ ［白刀］图标标志数。</summary>
        public int FirstStrikeStrengthTotal
            => CurrentIconCount("先手战斗");
        /// <summary>有效先手势力（白星）。暗藏期间为零，翻回正面时按当前图层取值。</summary>
        public int FirstStrikePowerTotal
            => CurrentIconCount("先手势力");

        // 暗藏者只按规则提供势力。保留印刷和原始授予账本，读取及转换时屏蔽白星。
        private bool IsInactiveCovertAttribute(string attr) => IsCovert && attr == "先手势力";

        // ============================================================
        // 【2026-10 用户口径·层级计算】7e 交换 / 近似交换层（JC106「黑星+白星 → 黑刀」）
        // ------------------------------------------------------------
        // 语义：**对"图标集合"整体改写**，且**在层序的最后施加**（层0→7a→7b→7c→7d→7e）
        // ⇒ 改写永远看得见前面各层的全部结果（含光环在改写之后才发的图标）。
        // 每次重算先撤销上一轮的输出，从失去层之后的六类能力图标开始，按生效顺序应用转换与倍增。
        // HasIconRaw 只读授予账本，供持续授予的自愈逻辑使用。
        // ============================================================

        private sealed class IconRewriteRecord
        {
            public string Key;                    // "来源图标清单|目标图标"（与时效项一致，便于到期移除）
            public string[] SrcIcons;             // 来源图标名（读侧过滤用）
            public string[] SrcAttrs;             // 来源属性名（计数与清零用）
            public string DstIcon;
            public string DstAttr;
            public long Order;
            public int Multiplier;
        }

        internal static readonly IReadOnlyList<string> IconLayerAttributes = Array.AsReadOnly(new[]
        {
            "调查", "战斗", "势力", "先手调查", "先手战斗", "先手势力",
        });

        private readonly List<IconRewriteRecord> _iconRewrites = new();
        // 叠加层每次从零重建，和授予账本、标志账本各自独立。
        private readonly System.Collections.Generic.Dictionary<string, int> _rewriteAttrDelta = new();
        private bool _applyingIconRewrites;

        public bool HasIconRewrite => _iconRewrites.Count > 0;

        /// <summary>登记一条 7e 图标改写（幂等：同 Key 不重复登记）。</summary>
        public void AddIconRewrite(string key, string[] srcIcons, string[] srcAttrs, string dstIcon, string dstAttr,
            long order = 0)
        {
            if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(dstIcon) || !IconLayerAttributes.Contains(dstAttr)) return;
            if (srcAttrs != null && srcAttrs.Any(attr => !IconLayerAttributes.Contains(attr))) return;
            foreach (var r in _iconRewrites) if (r.Key == key) return;
            _iconRewrites.Add(new IconRewriteRecord
            {
                Key = key,
                SrcIcons = srcIcons ?? System.Array.Empty<string>(),
                SrcAttrs = srcAttrs ?? System.Array.Empty<string>(),
                DstIcon = dstIcon,
                DstAttr = dstAttr,
                Order = order > 0 ? order : NextLocalIconOrder(),
            });
            RebuildAttributeFields();   // 派生字段（Current*）同步 ⇒ 卡面/合计立刻可见
        }

        private long NextLocalIconOrder() => _iconRewrites.Count == 0 ? 1 : _iconRewrites.Max(r => r.Order) + 1;

        internal bool HasIconLayerOperation(string key) => _iconRewrites.Any(r => r.Key == key);

        internal void AddIconMultiplier(string key, int multiplier, long order)
        {
            if (multiplier <= 1 || HasIconLayerOperation(key)) return;
            _iconRewrites.Add(new IconRewriteRecord
            {
                Key = key, Order = order, Multiplier = multiplier,
                SrcIcons = Array.Empty<string>(), SrcAttrs = Array.Empty<string>(),
            });
            RebuildAttributeFields();
        }

        internal void ClearIconMultipliers()
        {
            if (_iconRewrites.RemoveAll(r => r.Multiplier > 1) > 0) RebuildAttributeFields();
        }

        /// <summary>移除一条 7e 图标改写（时效到期）；随后**立刻撤销其输出**（精确还原）。</summary>
        public bool RemoveIconRewrite(string key)
        {
            int removed = _iconRewrites.RemoveAll(r => r.Key == key);
            if (removed == 0) return false;
            RebuildAttributeFields();   // 派生字段同步
            return true;
        }

        /// <summary>读侧过滤判据：该图标是否被某条生效的 7e 改写覆盖（覆盖 ⇒ 报告"不存在"）。</summary>
        public bool IsIconRewritten(string icon)
        {
            if (_iconRewrites.Count == 0 || string.IsNullOrEmpty(icon)) return false;
            foreach (var r in _iconRewrites)
                foreach (var src in r.SrcIcons)
                    if (src == icon) return true;
            return false;
        }

        /// <summary>账本视图（**不过滤** 7e 改写）：持续授予自愈判定用（"我的授予还在账本里"）。</summary>
        public bool HasIconRaw(string icon) => _grantedIcons.Contains(icon);

        /// <summary>该属性是否为当前生效的 7e 改写的**来源属性**（如 势力/先手势力）。
        /// 持续授予自愈判定用它：来源属性的"净账"会被改写清零，但**条目仍在账本里** ⇒ 不算"授予丢了"，
        /// 否则光环会反复补授（实测：白星被改写后光环每一轮都重授一次 ⇒ 战斗被多算）。</summary>
        public bool IsRewriteSourceAttribute(string attr)
        {
            if (_iconRewrites.Count == 0 || string.IsNullOrEmpty(attr)) return false;
            foreach (var r in _iconRewrites)
                foreach (var src in r.SrcAttrs)
                    if (src == attr) return true;
            return false;
        }

        /// <summary>读取失去层之后的有符号值，并包含本轮早于当前记录的输出。</summary>
        private int LayerCountOf(string attr)
        {
            if (IsInactiveCovertAttribute(attr)) return 0;
            int value = PrintedBaseOf(attr) + GetAttributeRaw(attr) + IconMarkDeltaFor(attr);
            if (IsIconLost(attr)) value = Math.Min(value, 0);
            return value + DeltaOf(attr);
        }

        /// <summary>按生效先后重建改写层。后续记录读取前一条的输出，只转换或倍增正数量。</summary>
        internal void ApplyIconRewrites()
        {
            if (_applyingIconRewrites) return;
            if (_iconRewrites.Count == 0 && _rewriteAttrDelta.Count == 0) return;
            _applyingIconRewrites = true;
            try
            {
                _rewriteAttrDelta.Clear();
                if (_iconRewrites.Count == 0) return;
                foreach (var rw in _iconRewrites.OrderBy(r => r.Order))
                {
                    if (rw.Multiplier > 1)
                    {
                        foreach (var attr in IconLayerAttributes)
                        {
                            int amount = LayerCountOf(attr);
                            if (amount > 0) _rewriteAttrDelta[attr] = DeltaOf(attr) + amount * (rw.Multiplier - 1);
                        }
                        continue;
                    }
                    int total = 0;
                    foreach (var srcAttr in rw.SrcAttrs.Distinct())
                    {
                        int n = LayerCountOf(srcAttr);
                        if (n <= 0) continue;
                        _rewriteAttrDelta[srcAttr] = DeltaOf(srcAttr) - n;
                        total += n;
                    }
                    if (total <= 0) continue;
                    _rewriteAttrDelta[rw.DstAttr] = DeltaOf(rw.DstAttr) + total;
                    global::Godot.GD.Print($"[图层 7e] ⇄ 图标改写：{PlayerTemplate?.CardName} 的 " +
                                           $"[{string.Join(",", rw.SrcIcons)}]×{total} → [{rw.DstIcon}]（本回合）" +
                                           $" ⇒ 战斗={EffectiveAfterRewrite("战斗")} 势力={EffectiveAfterRewrite("势力")}" +
                                           $" 先手势力={EffectiveAfterRewrite("先手势力")}");
                }
            }
            finally { _applyingIconRewrites = false; }
        }

        private int DeltaOf(string attr) => _rewriteAttrDelta.TryGetValue(attr, out var d) ? d : 0;

        /// <summary>诊断用：叠加层重建后的某属性有效值（账本 ＋ 叠加层）。</summary>
        private int EffectiveAfterRewrite(string attr) => GetAttributeRaw(attr) + DeltaOf(attr);
        /// <summary>来源属性变动（7c 授予/撤销）时重算 7e 改写 —— 保证"改写之后再冒出来的来源图标"同样被改写；
        /// 重算后**顺带重建派生字段**（`Current*`），使卡面/合计立刻读到新值。</summary>
        private void ReapplyRewritesIfSourceChanged(string attr)
        {
            if (_applyingIconRewrites || _iconRewrites.Count == 0 || string.IsNullOrEmpty(attr)) return;
            foreach (var r in _iconRewrites)
            {
                if (r.Multiplier > 1 && IconLayerAttributes.Contains(attr)) { RebuildAttributeFields(); return; }
                foreach (var src in r.SrcAttrs)
                    if (src == attr) { RebuildAttributeFields(); return; }
            }
        }

        // ---------- 静止/禁止标记（D19-⑤） ----------
        // 与持续关键字授予(_granted*)分离：静止效果是规则约束（不能被装备结附等），常驻、不授出能力。
        private HashSet<StaticKind> _staticFlags = new HashSet<StaticKind>();
        public IReadOnlyCollection<StaticKind> StaticFlags => _staticFlags;
        public bool HasStaticFlag(StaticKind flag) => _staticFlags.Contains(flag);
        public void AddStaticFlag(StaticKind flag) => _staticFlags.Add(flag);
        public void RemoveStaticFlag(StaticKind flag) => _staticFlags.Remove(flag);

        // ---------- 状态标记 ----------
        public bool IsTapped { get; set; }

        /// <summary>
        /// 【触发语义】"正在死亡"标记：`CardManager.ResolveDeath` 在**广播死亡事件期间**置位、离场完成后清除。
        /// 用途：死亡触发窗口是在卡还留在场上时打开的（触发条件"卡在场上"天然成立），此时它**已不再是合法目标**，
        /// 故候选收集（`TurnManager.GetLocalZoneTargets` / `LegalityProjection`）需按本标记排除"正在死的卡"。
        /// 常态为 false，不参与快照投影。
        /// </summary>
        public bool IsDying { get; set; }
        public bool IsSealed { get; set; }
        public bool IsAttached { get; set; }
        public bool IsSeal { get; set; }   // 本卡是否为"封印卡"（封印了别的对象），镜像 IsAttached

        /// <summary>
        /// 【P2·封印信息隔离】本封印卡是否为"背面朝上"封印（JC119：**你的对手不能检视该牌**）。
        /// 仅对封印卡（<see cref="IsSeal"/>==true）有意义：为 true 时，快照投影对**非控制者**隐藏其牌面
        /// （`ZoneCardRef.IsSealedFaceDown` → `SnapshotFilter`/客户端只画卡背），控制者本人始终可见。
        /// 与 <see cref="IsCovert"/> 区分：暗藏是场上正/背面状态、影响对抗与承伤；本标记纯信息隔离，不影响任何规则判定。
        /// </summary>
        public bool IsSealedFaceDown { get; set; }

        /// <summary>
        /// 【秘密计划·2026-11-09 用户口径】本卡是否**背面朝上结附在秘社上**（秘密计划）。
        ///
        /// 🔴 **与 <see cref="IsCovert"/> 完全无关，禁止互相复用**：
        ///  · 暗藏者（IsCovert）：影响对抗能力值/承伤/死亡判定，且所有效果休眠；
        ///  · 秘密计划（本字段）：**只是看不见牌面**，规则上照常参与，且用户明确要求
        ///    "背面朝上的附属所有效果都正常生效"（与暗藏者相反）。
        /// 消费点：`SecretPlanRule`（资格/展示）、`IsExertingEffects`（豁免）、
        /// `ZoneCardRef.IsPlanFaceDown` → `SnapshotFilter` / `CardFaceRule`（对手只画卡背）。
        /// </summary>
        public bool IsPlanFaceDown { get; set; }
        public bool HasGuard { get; set; }
        public bool IsCovert { get; set; }        // 暗藏状态(背面朝上,场上暗藏者)
        public bool ExtraCostPaid { get; set; }   // 额外费用是否已支付(结算时玩家选择)

        /// <summary>
        /// 【S09】印刷文本视作空白（＝失去效果）。**派生状态**：只由 `EffectEngine.ApplyTextBlank` 写 true、
        /// `ReapplySuppressions` 重算时对该批卡写 false（与 `EffectEngine.IsTextBlank` 的集合同时在同两处变化）。
        ///
        /// 为什么要在实例上再放一份：`CovertInspectRule`／`DeckTopInspectRule` 是**静态纯函数**
        /// （刻意不持有 `EffectEngine` 实例，保证单机/客户端/服务端同解），但它们必须让"文本失活"
        /// 参与查看授权判定——JC057 被 JC101 清空文本后仍能检视对手暗藏者就是越权（J08）。
        /// 印刷关键词、静止限制及可见性查询读取此状态。引擎内部仍以 `_textBlankedCards` 为准。
        /// </summary>
        public bool TextBlanked { get; internal set; }

        // ---------- C/S 化·Phase B：信息隔离占位 ----------
        /// <summary>
        /// 是否为"隐藏信息占位实例"（对手手牌/牌库等不可见区域）：只承载"存在与数量"，
        /// `Template` 为 null（无名称/费用/效果），UI 只画卡背，不参与任何规则与交互。
        /// 仅由快照投影路径设置（`ZoneCardRef.IsHidden`），单机恒为 false。
        /// </summary>
        public bool IsHidden { get; set; }

        // ---------- C/S 化·第一批：快照补全字段 ----------
        // 这两项为卡的回合级状态，原仅存在于运行时（无持久属性），快照需携带以免重连后
        // 进场时机判定（EnterTrigger 过滤）与能力使用限制失真。
        public bool EnteredThisTurn { get; set; }
        public bool AbilityUsedThisTurn { get; set; }

        // ---------- 【K23】每回合"每张卡每能力"使用次数（"该能力每回合只能发动一次/两次"） ----------
        // 用户 2026-09 口径：计数基准 = **每张卡 · 每回合 · 每能力**（按 EffectId 分别计数）；
        // 且**该卡版本号变动时，限制重新可用**（见 BumpVersion）。
        // 回合重置：`TurnManager.DoReset`（重置步骤）→ `CardManager.ResetAllAbilityUsesThisTurn()`。
        // 声明：`EffectData.MaxUsesPerTurn`（0 = 不限次）。
        private readonly Dictionary<string, int> _abilityUsesThisTurn = new Dictionary<string, int>();

        /// <summary>本回合某能力（EffectId）已发动次数；未发动过返回 0。</summary>
        public int GetAbilityUsesThisTurn(string effectId)
            => (!string.IsNullOrEmpty(effectId) && _abilityUsesThisTurn.TryGetValue(effectId, out var n)) ? n : 0;

        /// <summary>登记一次发动（计数 +1）。调用点＝"发动被接受"的那一刻（激活=入堆叠前；触发=入堆叠结算前）。</summary>
        public void MarkAbilityUsedThisTurn(string effectId)
        {
            if (string.IsNullOrEmpty(effectId)) return;
            _abilityUsesThisTurn[effectId] = GetAbilityUsesThisTurn(effectId) + 1;
        }

        /// <summary>该能力本回合是否已达上限（max &lt;= 0 = 不限次）。</summary>
        public bool IsAbilityLimitReached(string effectId, int maxPerTurn)
            => maxPerTurn > 0 && GetAbilityUsesThisTurn(effectId) >= maxPerTurn;

        /// <summary>清空本卡的本回合能力计数（回合重置 / 版本号变动时调用）。</summary>
        public void ResetAbilityUsesThisTurn()
        {
            _abilityUsesThisTurn.Clear();
            // 【P05】"下一次…时"的机会同属"本回合中"的状态 ⇒ 与次数同口径到期（回合重置/版本号变动清空）。
            _opportunitiesThisTurn.Clear();
        }

        /// <summary>快照投影用：本回合已使用的能力与次数（只读）。</summary>
        public IReadOnlyDictionary<string, int> AbilityUsesThisTurn => _abilityUsesThisTurn;

        /// <summary>快照恢复（客户端投影）：以权威态覆盖本卡的本回合能力计数。</summary>
        public void SetAbilityUsesThisTurn(IEnumerable<KeyValuePair<string, int>> pairs)
        {
            _abilityUsesThisTurn.Clear();
            if (pairs == null) return;
            foreach (var kv in pairs)
                if (!string.IsNullOrEmpty(kv.Key) && kv.Value > 0) _abilityUsesThisTurn[kv.Key] = kv.Value;
        }

        internal void RestoreAbilityUses(Script.Net.ZoneCardRef source)
        {
            Restore(_abilityUsesThisTurn, source._usedAbilityIds.Existing, source._usedAbilityCounts.Existing);
            Restore(_abilityUsesThisGame, source._usedAbilityIdsGame.Existing, source._usedAbilityCountsGame.Existing);

            static void Restore(Dictionary<string, int> target, List<string> ids, List<int> counts)
            {
                target.Clear();
                int length = System.Math.Min(ids?.Count ?? 0, counts?.Count ?? 0);
                for (int i = 0; i < length; i++)
                    if (!string.IsNullOrEmpty(ids[i]) && counts[i] > 0) target[ids[i]] = counts[i];
            }
        }

        // ---------- 【P05·2026-11-13】"下一次…时"的一次性机会（机会态） ----------
        // 场景（用户裁定 R01，JC082 索亚之书·收藏）：卡文「本回合中，当你赢得**下一次**调查对抗时，你可以抓一张牌」。
        //  · **登记**：能力发动被接受、代价付清之后（与 `MarkAbilityUsedThisTurn` 同点，见
        //    `EffectEngine.ActivateAbility` 第 4 步）⇒ 费用不足／横置失败／门禁不满足都**不会**留下机会；
        //  · **消费**：触发**收集成功**的那一刻（`TriggerRegistry` 的 `collected.Add` 之前，即
        //    `ConfirmPrompt` 询问**之前**）——玩家选"否"同样消费。卡文写的是"当**你赢得下一次**…时"，
        //    这次获胜已经把"下一次"用掉了；反过来用 `MaxUsesPerTurn=1` 冒充会漏掉"拒绝也要消费"
        //    （拒绝不入堆叠 ⇒ 计数不变 ⇒ 下一场获胜会再问一次，实测即此 bug）；
        //  · **到期**：与"本回合能力次数"完全同口径（回合重置 / 版本号变动一律清空，见
        //    `ResetAbilityUsesThisTurn`）——机会是"本回合中"的承诺，不是跨回合的常驻状态。
        private readonly HashSet<string> _opportunitiesThisTurn
            = new HashSet<string>(System.StringComparer.Ordinal);

        /// <summary>本卡本回合是否持有该机会（`EffectData.GrantOpportunityId` 登记、`ConsumeOpportunityId` 消费）。</summary>
        public bool HasOpportunityThisTurn(string opportunityId)
            => !string.IsNullOrEmpty(opportunityId) && _opportunitiesThisTurn.Contains(opportunityId);

        /// <summary>登记一次机会（同一 id 重复登记无副作用：一次发动＝一次机会，不叠加兑现次数）。</summary>
        public void GrantOpportunityThisTurn(string opportunityId)
        {
            if (string.IsNullOrEmpty(opportunityId)) return;
            _opportunitiesThisTurn.Add(opportunityId);
        }

        /// <summary>消费一次机会；返回**是否确实消费到了**（未持有时返回 false，供收集期判"首次匹配"）。</summary>
        public bool TryConsumeOpportunityThisTurn(string opportunityId)
            => !string.IsNullOrEmpty(opportunityId) && _opportunitiesThisTurn.Remove(opportunityId);

        /// <summary>快照投影用：本回合持有的机会（只读）。</summary>
        public IReadOnlyCollection<string> OpportunitiesThisTurn => _opportunitiesThisTurn;

        /// <summary>快照恢复（客户端投影）：以权威态覆盖本卡的机会集合。</summary>
        public void SetOpportunitiesThisTurn(IEnumerable<string> ids)
        {
            _opportunitiesThisTurn.Clear();
            if (ids == null) return;
            foreach (var id in ids)
                if (!string.IsNullOrEmpty(id)) _opportunitiesThisTurn.Add(id);
        }

        // ---------- 【A57】每局游戏"每张卡每能力"使用次数（"该能力每局游戏只能发动一次"） ----------
        // 与 K23 平行，差别只在重置时机：**不随回合重置**（DoReset 不动它）、**不因版本号变动/离场清零**
        // （`ResetToBaseState`/`BumpVersion` 只清回合计数），只有重开一局才恢复。
        // 声明：`EffectData.MaxUsesPerGame`（0 = 不限次）。
        private readonly Dictionary<string, int> _abilityUsesThisGame = new Dictionary<string, int>();

        /// <summary>本局某能力（EffectId）已发动次数；未发动过返回 0。</summary>
        public int GetAbilityUsesThisGame(string effectId)
            => (!string.IsNullOrEmpty(effectId) && _abilityUsesThisGame.TryGetValue(effectId, out var n)) ? n : 0;

        /// <summary>登记一次发动（计数 +1）。调用点与 `MarkAbilityUsedThisTurn` 同点（激活入堆叠前 / 触发结算前）。</summary>
        public void MarkAbilityUsedThisGame(string effectId)
        {
            if (string.IsNullOrEmpty(effectId)) return;
            _abilityUsesThisGame[effectId] = GetAbilityUsesThisGame(effectId) + 1;
        }

        /// <summary>该能力本局是否已达上限（max &lt;= 0 = 不限次）。</summary>
        public bool IsGameAbilityLimitReached(string effectId, int maxPerGame)
            => maxPerGame > 0 && GetAbilityUsesThisGame(effectId) >= maxPerGame;

        /// <summary>清空本卡的本局能力计数（**只在重开一局时**调用）。</summary>
        public void ResetAbilityUsesThisGame() => _abilityUsesThisGame.Clear();

        /// <summary>快照投影用：本局已使用的能力与次数（只读）。</summary>
        public IReadOnlyDictionary<string, int> AbilityUsesThisGame => _abilityUsesThisGame;

        // ---------- 【状态触发·2026-11-10】"条件达成即触发"的已触发记账 ----------
        // 语义：一条 `EffectData.Timing == StateCondition` 的效果，条件一旦成立就入堆叠**一次**，
        // 之后无论条件是否反复为真都**不再触发**（`StateTriggerRule` 的唯一判据）。
        // 为什么必须记在这里而不是写在效果上：效果是模板（`PlayerCardData`，双端共享、不可变），
        // "这张卡已经触发过"是**实例态**；写进模板会在同一进程的下一局/另一张同名卡上串味。
        // 重置时机：与"每局次数"同口径 —— **不随回合重置、不因离场/版本号变动清零**，
        // 只有重开一局（`ResetAbilityUsesThisGame`）才恢复。
        // ⚠ 不能改成"条件转 false 就重新武装"：状态触发卡的典型形态是「达成即转变/置入计分区」，
        //   重新武装会让"条件来回抖动"（如标志被反复增减）变成反复入堆，而卡文只在达成那一刻生效一次。
        private readonly System.Collections.Generic.HashSet<string> _firedStateTriggers
            = new System.Collections.Generic.HashSet<string>(System.StringComparer.Ordinal);

        /// <summary>该状态触发（按 `EffectId`）本局是否已经触发过。</summary>
        public bool HasFiredStateTrigger(string effectId)
            => !string.IsNullOrEmpty(effectId) && _firedStateTriggers.Contains(effectId);

        /// <summary>登记一条状态触发已入堆（**必须在入堆叠之前**调用，见 `TriggerRegistry.EvaluateStateTriggers`）。</summary>
        public void MarkStateTriggerFired(string effectId)
        {
            if (string.IsNullOrEmpty(effectId)) return;
            _firedStateTriggers.Add(effectId);
        }

        /// <summary>清空本卡的状态触发记账（**只在重开一局时**调用，与 `ResetAbilityUsesThisGame` 同点）。</summary>
        public void ResetFiredStateTriggers() => _firedStateTriggers.Clear();

        /// <summary>快照恢复（客户端投影）：以权威态覆盖本卡的本局能力计数。</summary>
        public void SetAbilityUsesThisGame(IEnumerable<KeyValuePair<string, int>> pairs)
        {
            _abilityUsesThisGame.Clear();
            if (pairs == null) return;
            foreach (var kv in pairs)
                if (!string.IsNullOrEmpty(kv.Key) && kv.Value > 0) _abilityUsesThisGame[kv.Key] = kv.Value;
        }

        // ---------- 状态变更中枢（Model 自身事件，供 Controller 订阅转发） ----------
        // 【MVC 修复】原实现直接调用 CardManager.Notify* 静态总线，形成 Model→Controller 反向依赖。
        // 现改为 Model 声明自身事件（OnStateChanged），由 CardManager.CreateCardInstance 工厂订阅并转发到全局总线，
        // 解除 Model 对 Controller 的编译期耦合（依赖倒置）。TurnManager/Arena 对 CardManager 总线的订阅不变。
        // 注（2026-08-11）：原 OnSubCategoriesChanged 事件已删除——子类别/领域变化判丢失改由 D16 版本号方案覆盖，
        // 不再需要 Model→总线事件；此处仅保留 OnStateChanged 供通用状态变更（含 UI 刷新）使用。
        /// <summary>状态变更事件（暗藏/屏障/移动等），签名与 CardManager.OnCardStateChanged 一致。</summary>
        public event Action<CardInstance, CardChangeKind> OnStateChanged;

        /// <summary>
        /// 【⑯·2026-11-11】换面**中间钩子**：`RefreshAfterTemplateChange` 重建完属性、但在
        /// `BumpVersion` / `OnStateChanged(Transformed)` **之前**调用，由 `CardManager.CreateCardInstance`
        /// 工厂装配为 `RefreshPersistentAfterTransform`（引擎侧三本账重注册）。
        ///
        /// **为什么必须是"广播之前"**：`Transformed` 广播会引到 `EffectEngine.ReevaluateAuras`，
        /// 而该方法尾部有"减防 ⇒ 补死亡判定"（`RecheckDeathsAfterDefenseDrop`）。若新面的持续规则
        /// 还没登记（例：ZHJZ065「防御力＝其上封印牌数」），此刻读到的就是新面印刷防御 0
        /// ⇒ 换面瞬间被自己的 0 防御判死（实测 `💀 防御力下降后满足死亡判据（伤害0＋创伤0 ≥ 防御0）`）。
        /// 放在广播后 ⇒ 卡已在墓地，`RegisterPersistent` 的区域门禁一条都挂不上（`flags=0`）。
        /// </summary>
        internal Action<CardInstance> AfterTemplateSwap;

        /// <summary>
        /// 【A13·2026-11-19 用户裁定】**正面翻面为背面也算"离场"**。
        ///
        /// 用户原话："任意形式从争夺区前往非争夺区都算离场，此外卡从正面翻面为背面也算离场。"
        ///  · "从争夺区前往非争夺区"：死亡（→墓地）也在此列 ⇒ `ZoneManager.MoveToGraveyard` 现在同样广播
        ///    `OnCardLeft`（此前只广播 `OnCardDied`，两条时机是**互斥**的）；
        ///  · "正面翻面为背面"：本钩子在 `SetCovert(true)` 之后触发，由 Controller 层的 `ZoneManager`
        ///    判断"卡此刻是否在场上"并广播 `OnCardLeft`（在手牌/牌库翻面不算离场）。
        ///
        /// 为什么做成钩子：`CardInstance` 是纯 Model，不持有 `ZoneManager`/事件总线；
        /// 与 `AfterTemplateSwap` 同一模式，由 `CardManager` 工厂装配。
        /// ⚠ 反方向（背面→正面，含 `ResetToBaseState` 的复位）**不算离场**，钩子不触发。
        /// </summary>
        internal Action<CardInstance, int?> CovertToFaceDownHook;
        internal Action<CardInstance, int> FaceUpFieldVersionAdvancedHook;

        /// <summary>
        /// 【指示物·2026-11-25】版本号自增的**唯一后置钩子**（`AdvanceVersion` 末尾调用）。
        ///
        /// 用户口径：「指示物角色/附属**只要改变了版本号**就消失，包括翻面行为」。
        /// 覆盖面因此必须等于"会刷版本号的全部路径"：迁区（`FireMoved`）、翻面（`SetCovert`，双向）、
        /// 换面/转变（`RefreshAfterTemplateChange`）。挂在版本号自增处是唯一不会漏的写法；
        /// 挂到各条迁区入口只能覆盖"离场"，翻面/转变这类"不换区但变版号"的行为永远接不上。
        ///
        /// 与 `ClearCountersOnVersionChange` 的分工：那个清"卡上的指示物"（标志），
        /// 本钩子处理"这张卡本身就是指示物"的情形——两者同一判据、同一时点，语义对齐。
        /// 由 `CardManager` 工厂装配（Model 不持有 `ZoneManager`，与 `CovertToFaceDownHook` 同一模式）。
        /// </summary>
        internal Action<CardInstance> VersionAdvancedHook;

        /// <summary>
        /// 【指示物·2026-11-25】**本次版本号变化之前**所在的区域（由 `ZoneManager` 在迁移前写入）。
        ///
        /// 为什么需要单独记一个"前区"：`FireMoved` 触发时 `CurrentZone` **已经是目的区**，
        /// 只有"目的区"无法区分这两种情形——
        ///  · 指示物**刚被放到场上**（手牌/牌库 → 争夺区）：这是它"开始存在"，绝不能判消失；
        ///  · 指示物**在场内变版号**（翻面/被封印/结附/换区）：用户口径要求它消失。
        /// 判据因此取"**变化前**在场上"（见 `TokenLifecycleRule.ShouldVanishOnVersionChange`）。
        /// 写入点只两处：`ZoneManager.RemoveFromAllZones`（所有迁区的统一出口）与 `SetCovert`（不换区的翻面）。
        /// </summary>
        internal CardZone? ZoneBeforeVersionChange;

        /// <summary>
        /// 设置暗藏状态(正面↔背面)。任何 flip 动作都必须经此方法。
        /// 规则③【翻面即丢失】（2026-08-11 收口）：此处调用 BumpVersion() 使目标版本号失效——
        /// 正→反与反→正双向均丢，且不论效果是否声明 IncludeCovert（能对暗藏者生效的效果也一样丢）。
        /// 原先该规则依赖 TurnManager 的 CovertChanged 总线即时置位，总线移除后改由版本号承载，
        /// 结算时 IsTargetLost 比对 TargetVersionId 不一致即判丢失。
        /// OnStateChanged 仍照常发出，但仅供 UI 刷新（Arena 箭头重绘）使用。
        /// <summary>
        /// 【CQ-F10·离场前快照】`SetCovert(true)` 在 `IsCovert=true` 与 `BumpVersion()`（会清标志）**之前**
        /// 捕获的离场前事实，由 `ZoneManager.ResolveFaceDownFlip` 经离场事件发点一次性读取并清零。
        /// 这样既不改 `CovertToFaceDownHook` 签名，也不回退通用"翻面变版清标志"规则。
        /// </summary>
        internal readonly struct FlipLeaveSnapshot
        {
            public readonly bool WasCharacter;
            public readonly bool WasCovert;
            public readonly int ControllerId;
            public readonly System.Collections.Generic.Dictionary<string, int> Counters;

            public FlipLeaveSnapshot(bool wasCharacter, bool wasCovert, int controllerId,
                System.Collections.Generic.Dictionary<string, int> counters)
            {
                WasCharacter = wasCharacter;
                WasCovert = wasCovert;
                ControllerId = controllerId;
                Counters = counters;
            }
        }

        internal FlipLeaveSnapshot? PendingFlipLeaveSnapshot { get; set; }

        /// <summary>
        /// 设置暗藏状态（潜伏 / 现身）。
        /// </summary>
        public void SetCovert(bool covert)
        {
            if (IsCovert == covert) return;
            int? faceUpFieldVersion = CaptureFaceUpFieldVersion();
            // 【CQ-F10】正→背属于离场（A13）：必须在修改 `IsCovert` 与 `BumpVersion()`（清空卡上标志）**之前**
            // 抓取角色资格、控制者与卡上标志快照，供翻背时的 `OnCardLeft` 收集门禁使用。
            if (covert)
            {
                bool wasChar = CurrentZone == CardZone.AreaZone
                    && (EffectiveCategoryFlag & CardCategory.Character) != 0;
                var counterSnap = Counters != null && Counters.Count > 0
                    ? new System.Collections.Generic.Dictionary<string, int>(Counters, System.StringComparer.Ordinal)
                    : null;
                PendingFlipLeaveSnapshot = new FlipLeaveSnapshot(wasChar, wasCovert: false, ControllerId, counterSnap);
            }
            IsCovert = covert;
            // 【闪烁动画·2026-11-22】翻面**次数**（累计计数，不取反）：唯一用途是让表现层看见
            // "**净朝向没变但中间翻过面**"的情形。`Flicker`（闪烁）在一个结算内走
            // `SetCovert(true)` → `RevealCard`（内部 `ResetToBaseState` → `SetCovert(false)`），
            // 前后都是正面 ⇒ 快照里 `IsCovert` 一模一样、`CardPose.FaceUp` 也一模一样，
            // 于是现有"朝向对比"判据（`CardFlipAnim.ShouldFlip`）判成"不用翻"，玩家什么都看不到。
            // 随快照下行的这个计数一旦 +2（且朝向不变），就代表"翻了两次" ⇒ UI 播一次闪烁动画。
            FaceFlipCount++;
            // 【指示物·2026-11-23 收口】清空指示物**不在这里**做，统一由下方 `BumpVersion()`
            // 的 `ClearCountersOnVersionChange()` 负责。卡面转变是保留所有标志的独立入口。
            // 翻面必然 bump 版本号 ⇒ 覆盖不变，且"换地区"等其余路径也一并覆盖，不再各打一处补丁。
            // ⚠ 方向不区分：正→背（A13 已裁定＝离场）与背→正都清。
            // 【B-JC123-1】"暗藏者规则势力被抑制"只对**暗藏者**那一档有效（正面角色走 `CurrentPower` 账本）⇒
            // 翻面时先摘掉，由 `EffectEngine.ReapplyIconSuppressions` 按新形态重算（Latent/Uncover 两处已接线）。
            CovertPowerSuppressed = false;
            // 【指示物·2026-11-25】翻面不换区 ⇒ 本方法自己写"变化前区域"，供 `VersionAdvancedHook`
            // 判"这张指示物原本在场上吗"（在场上 ⇒ 版本号一变即消失；手牌/牌库里的翻面不算）。
            ZoneBeforeVersionChange = CurrentZone;
            BumpVersionForTransition();   // 规则③：翻面使目标版本号失效（结算时判丢失）
            OnStateChanged?.Invoke(this, CardChangeKind.CovertChanged);
            // 先通知持续规则重算，再由翻背钩子收集触发并处理连带离场。
            if (covert)
            {
                try { CovertToFaceDownHook?.Invoke(this, faceUpFieldVersion); }
                finally { PendingFlipLeaveSnapshot = null; }
            }
        }

        /// <summary>
        /// 【闪烁动画·2026-11-22】**累计翻面次数**（单调递增，不重置）。
        ///
        /// 为什么要单开一个计数而不是看 `IsCovert`：`Flicker`（雪鸮信使"闪烁"、闪烁法术）
        /// 是"潜伏 → 立刻现身"，一次结算内翻两次面，**净朝向与翻面前完全相同**。
        /// 如果表现层只比 `IsCovert`/`FaceUp`，这种"中间态"永远不会被画出来（用户口径：
        /// "不能因为卡前后状态是一致的自动省略中间态动画"）。
        ///
        /// 消费链：`CardInstance` → `ZoneManager.ProjectCard` → `ZoneCardRef.FaceFlipCount`
        /// → `SnapshotDiff`/`CardVisualChange` 判"变了" → `ArenaOl` 对 delta≥2 的卡播
        /// `CardUI.BeginFlicker()`。两端一致：服务端/客户端都只读快照值，不再各自猜。
        /// </summary>
        public int FaceFlipCount { get; private set; }


        /// <summary>【B-JC123-1】"暗藏者按规则提供的 1 点势力"是否被**持续失去图标**（JC123 饮魂者朱迪②）抹掉。
        /// 暗藏者的三项能力按规则被改写为 `0 / 0 / 1`（见 `AreaStatsCalculator`），那 1 点**不来自**任何属性字段
        /// ⇒ 属性减法的抑制对它无效（实测：带锁定标记的暗藏者仍保留 1 点势力）。本标记由
        /// `EffectEngine.ReapplyIconSuppressions` 施加/还原，`AreaStatsCalculator.ValueOf` 读它。
        /// **只对暗藏者生效**：正面角色的图标抑制仍走"属性账本减法"。</summary>
        public bool CovertPowerSuppressed { get; private set; }

        public void SetCovertPowerSuppressed(bool suppressed) => CovertPowerSuppressed = suppressed;

        /// <summary>
        /// 设置屏障状态。任何屏障授予/移除都必须经此方法，以便经 OnStateChanged 发出 GuardChanged。
        /// 【P3 已接入】`Gain{"屏障"}`（JC017 等）与关键字 `屏障`（`KeywordEffects.Barrier()`）都经此置位。
        /// ⚠ **不刷 `VersionId`**：屏障属于"目标合法性"（`TargetValidity.IsBarrierBlocking`），
        /// 不属于"身份是否还是同一张卡"（判据⑥-2 的版本号闸门）。两条闸门各判各的，别混。
        /// </summary>
        public void SetGuard(bool guard)
        {
            if (HasGuard == guard) return;
            HasGuard = guard;
            OnStateChanged?.Invoke(this, CardChangeKind.GuardChanged);
        }

        /// <summary>设置横置/重置状态（IsTapped 布尔变化）。任何横置/竖置动作都应经此方法，
        /// 以发出 TappedChanged 事件驱动持续效果重判（JC068 阿格斯IV"未横置封锁"即时开关）。</summary>
        public void SetTapped(bool tapped)
        {
            if (IsTapped == tapped) return;
            IsTapped = tapped;
            OnStateChanged?.Invoke(this, CardChangeKind.TappedChanged);
        }

        // ---------- 计数器 ----------
        private Dictionary<string, int> _counters = new Dictionary<string, int>();
        public IReadOnlyDictionary<string, int> Counters => _counters;

        /// <summary>
        /// 【A14·2026-11-19 用户裁定】**能力图标标志**（键名＝图标名）各提供 **+1 该图标**。
        ///
        /// 用户原话："放置一个能力图标标志是，放置一个**战斗**能力图标标志，这个标志的效果是
        /// **+1 战斗能力图标**。标志可以被复制标志的效果复制。"
        ///
        /// 因此「［黑刀］能力图标标志」与「［黑刀］图标」在**数量**上是同一种东西：
        ///  · 对抗数值：按本表折进 `Current*`（与「防御力标志」折进 `CurrentDefense` 同款做法）；
        ///  · 图标计数：`IconCountRule.CountOnCard` 另加 `IconMarkCount`（它读"印刷＋账本"，看不到 `Counters`）；
        ///  · `HasIcon`：图标标志同样算"具有该图标"；
        ///  · 复制/搬运标志（`CopyCounter` / `MoveAllCounters`）走 `Counters` 字典 ⇒ 属性与计数**自动跟随**，
        ///    不需要第二本账（这正是"标志"而不是"直接授予属性"的意义，同 LC005 防御力标志的裁定）。
        ///
        /// ⚠ **唯一真源**：与 `EffectEngine.IconToAttribute` 的"图标名"一侧逐条对应（守卫用例
        /// `IconMarkAttributeTests` 会反射比对两边，新增图标时漏改这里会红）。
        /// ⚠ 只收"图标名"，不收属性名——`Counters` 里出现 `"战斗"` 这种属性名不是图标标志。
        /// </summary>
        private static readonly Dictionary<string, string> IconMarkToAttribute =
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "黑刀", "战斗" },
                { "黑眼", "调查" },
                { "黑星", "势力" },
                { "白眼", "先手调查" },
                { "白刀", "先手战斗" },
                { "白星", "先手势力" },
            };

        /// <summary>该卡上名为 `icon` 的**能力图标标志**个数（不是图标个数，只是标志个数）。</summary>
        public int IconMarkCount(string icon)
            => !string.IsNullOrEmpty(icon) && _counters.TryGetValue(icon, out int n) ? n : 0;

        /// <summary>本卡上所有能力图标标志折算到 `attr` 的增量（`RebuildAttributeFields` 用）。</summary>
        private int IconMarkDeltaFor(string attr)
        {
            if (_counters == null || _counters.Count == 0) return 0;
            int sum = 0;
            foreach (var kv in _counters)
            {
                if (kv.Value == 0) continue;
                if (IconMarkToAttribute.TryGetValue(kv.Key, out var a) && string.Equals(a, attr, StringComparison.Ordinal))
                    sum += kv.Value;
            }
            return sum;
        }

        /// <summary>
        /// 【LC005·2026-11-09 用户裁定】「+1 防御力标志」在 `Counters` 里的标志名——**每个提供 +1 防御力**。
        ///
        /// 为什么是标志而不是 `Gain{"防御",N}`：用户口径「放置一个 +1 防御标志，这个标志提供 +1 防御
        /// （**不按直接 +1 防御处理，因为标志本身可以和其他效果互动**）」——标志要能被"移除标志""搬运标志"
        /// （`ActionVerb.MoveAllCounters` / `RemoveCounter`）单独取走，而 7c 账本的属性授予不行。
        /// 加算点：`RebuildAttributeFields`（与 7c 的"防御"属性分开累计，两者可叠加）。
        /// </summary>
        public const string DefenseMarkCounter = "防御力标志";

        /// <summary>
        /// 【创伤模型改造·2026-11-16 用户裁定】「创伤标志」在 `Counters` 里的标志名——**每个使防御上限 -1**。
        ///
        /// 用户原话："原本对一个角色造成创伤是直接扣减防御上限。改为放置一个创伤标志，创伤标志会导致角色
        /// 少一点血量上限……创伤变为了可以被复制标志的效果复制的一种标志，可以被 XQ020、XQ021 影响。伤害不变。"
        ///
        /// 为什么必须是 `Counters` 里的真标志：
        ///  · `CopyCounter`（XQ021 臣服于命运）/ `MoveAllCounters`（XQ020 灵魂通道）/ `RemoveCounter` /
        ///    `HasCounter` 目标门槛全部只认 `Counters` 字典 —— 创伤写在别的字段里就永远参与不了这些互动；
        ///  · 卡文「移除一个/所有**创伤标志**」（LC010/LC019/LC020）与"地区内对手卡上有**创伤标志**"
        ///    （`EffectEngine.MeetsLocalEnemyMarker`）本来就按"标志"表述，改前只有这两个消费点被特判成字段。
        ///
        /// 数值语义：**不再是并列计数**，而是**上限削减**（见 `RebuildAttributeFields` 末尾的扣减、
        /// `IsDead` 的判据）。`Trauma` 属性是该标志个数的派生视图，**不另存一份**（双份账必然漂移）。
        /// </summary>
        public const string TraumaMarkCounter = "创伤标志";

        /// <summary>
        /// 【XQ010·2026-11-09 用户裁定】本卡**最近一次被弃**时的**致因玩家**
        /// （＝造成这次弃牌的效果控制者；`-1`＝无对手致因，如自己付费弃牌 / 回合结束弃牌）。
        ///
        /// 与 `TriggerContext.TriggeringPlayerId` 的区别：后者是"**谁弃的**"（弃牌者＝手牌拥有者，
        /// `DiscardCards(discarderId=…)`），本字段是"**谁逼他弃的**"。
        /// XQ010 邪物克星「当**对手的卡牌或能力**令你弃掉…时」按本字段判定（谓词 `DiscardCausedByEnemy`）。
        /// 生命周期：每次 `TurnManager.DiscardCards` 覆盖写入（不清理，只在下一次弃牌时更新）；
        /// 结算阶段读它，因为 `ResolveEffect` 拿不到收集期的 `TriggerContext`（收集期另有 ctx 直读，见谓词）。
        /// </summary>
        public int LastDiscardCausePlayerId { get; set; } = -1;

        /// <summary>
        /// 【JC124·死亡瞬间的计数器快照】死亡触发在"卡仍在场上"时广播，但**结算发生在卡已进墓地之后**，
        /// 而进墓地会 `ResetToBaseState()` 清空计数器 —— 于是"**具有哲人石标志的角色**死亡时…"这类
        /// 以"标志"为条件的死亡触发，在结算阶段复检条件时标志已经消失（条件必然不成立）。
        /// 故由 `CardManager.ResolveDeath` 在**广播死亡事件之前**抓取一份快照；谓词 `DiedWithCounter` 读它。
        /// （快照在**每一次**死亡时重写，因此不会因上一次死亡而残留误判。）
        /// </summary>
        private Dictionary<string, int> _countersAtDeath = new Dictionary<string, int>();

        /// <summary>【JC124】死亡瞬间的计数器快照（只读；未死亡过为空）。</summary>
        public IReadOnlyDictionary<string, int> CountersAtDeath => _countersAtDeath;
        private readonly Dictionary<string, int> _movableDeathCounters = new();
        public int DeathCounterVersion { get; set; } = -1;
        public IReadOnlyDictionary<string, int> MovableDeathCounters => _movableDeathCounters;
        public void ConsumeDeathCounter(string type) => _movableDeathCounters.Remove(type);

        /// <summary>
        /// 【JZ011·2026-11-11】**死亡瞬间所结附的宿主卡 UID**（未结附＝空串）。
        ///
        /// 为什么需要：附属卡「牺牲**本卡**：受此结附的角色获得…」这类**发动代价＝牺牲自己**的效果，
        /// 代价在**入堆叠之前**支付（`EffectEngine.ActivateAbility` 3.5 步 → `ResolveDeath(Sacrifice)`），
        /// 而结算发生在卡已经进墓地之后 —— 此刻 `AttachedTo` 已被 `ZoneManager` 的"附属自身离场"清理置空
        /// （D49），动作里的 `"结附宿主"` 解析成 null ⇒ 收益静默丢失（日志之外没有任何报错）。
        /// 与 `_countersAtDeath`/`_subCategoriesAtDeath`/`LastDeathAreaUid` **同一时点、同一理由**：
        /// 在死亡广播之前抓一份，供结算阶段解析 `"结附宿主"` 的兜底。
        /// 只用于"本卡自己刚死"的场景，**不**参与目标合法性/身份判据（那两条读实时 `AttachedTo`）。
        /// </summary>
        public string AttachHostUidAtDeath { get; private set; } = "";

        /// <summary>【JZ011】死亡瞬间抓取所结附宿主（由 `CardManager.ResolveDeath` 在广播之前调用）。</summary>
        public void SnapshotAttachHostAtDeath()
            => AttachHostUidAtDeath = AttachedTo?.UID ?? "";

        // ==================== 【S06·2026-11-14】死亡瞬间的**当前有效关键词**事实快照 ====================
        // 卡文形态：「当另一个本方**灵体**角色死亡时…」（JC105）——"灵体"是**死亡那一刻**的当前有效关键词
        // （＝压制层 ∪ 运行期授予 ∪ 卡面固有，见 `HasActiveKeyword`），而死亡触发的**结算**发生在
        // 卡已进墓地之后：`ResetToBaseState()` 会清掉运行期授予，光环/剥夺提供方也可能已经不在场
        // ⇒ 结算阶段用 `HasActiveKeyword` 现算会得到"不是灵体"（静默不触发）。
        // 与 `_countersAtDeath`/`_subCategoriesAtDeath` 同一时点、同一理由：`ResolveDeath` 在**广播之前**抓。
        //
        // 只快照"可能为真的关键词"：`HasActiveKeyword(kw)` 为真当且仅当 `kw` 在本卡**授予集合 ∪ 卡面固有**里，
        // 故候选集合＝这两者；对每个候选在死亡瞬间问一次"是否被压制/剥夺"（`IsKeywordSuppressed`），
        // 记下被按掉的那些。结算时 `HadActiveKeywordAtDeath` 用快照重算，不读任何外部实时状态。
        private readonly HashSet<string> _grantedKeywordsAtDeath = new HashSet<string>();
        private readonly HashSet<string> _deniedKeywordsAtDeath = new HashSet<string>();
        private bool _wasCovertAtDeath;
        private bool _wasTextBlankedAtDeath;
        private bool _keywordFactsAtDeathCaptured;
        /// <summary>【S06·2026-11-15】死亡瞬间的控制者快照（`_controllerAtDeathCaptured=false` ⇒ 未抓，回落实时值）。</summary>
        private int _controllerAtDeathSnapshot;
        private bool _controllerAtDeathCaptured;

        /// <summary>【S06】是否已抓过"死亡瞬间关键词事实"（旧存档/未走死亡流程的实例为 false ⇒ 回落实时判定）。</summary>
        public bool KeywordFactsAtDeathCaptured => _keywordFactsAtDeathCaptured;

        /// <summary>【S06】死亡瞬间抓取当前有效关键词事实（由 `CardManager.ResolveDeath` 在广播之前调用）。</summary>
        public void SnapshotKeywordFactsAtDeath()
        {
            _grantedKeywordsAtDeath.Clear();
            _deniedKeywordsAtDeath.Clear();
            foreach (var kw in _grantedKeywords)
                if (!string.IsNullOrEmpty(kw)) _grantedKeywordsAtDeath.Add(kw);
            _wasCovertAtDeath = IsCovert;
            _wasTextBlankedAtDeath = TextBlanked;
            _keywordFactsAtDeathCaptured = true;
            // 候选＝运行期授予 ∪ 卡面固有（其余关键词恒不成立，无需快照）；逐个问"此刻是否被压制"。
            var candidates = new HashSet<string>(_grantedKeywordsAtDeath);
            if (PlayerTemplate?.EffectDataList != null)
            {
                foreach (var e in PlayerTemplate.EffectDataList)
                {
                    if (e?.ContinuousGrants == null) continue;
                    if (e.Timing != Script.Data.Effects.EffectTiming.Continuous) continue;
                    foreach (var g in e.ContinuousGrants)
                        if (g != null && g.Kind == "Keyword" && !string.IsNullOrEmpty(g.Value))
                            candidates.Add(g.Value);
                }
            }
            foreach (var kw in candidates)
                if (IsKeywordSuppressed(kw)) _deniedKeywordsAtDeath.Add(kw);
        }

        /// <summary>
        /// 【S06】死亡瞬间该卡是否**当前有效**地具有某关键词（快照优先；无快照回落实时 `HasActiveKeyword`）。
        /// 与 `HadSubCategoryAtDeath`／`HadCounterAtDeath` 同款口径：只代表**最后一次死亡**，不累积。
        /// </summary>
        public bool HadActiveKeywordAtDeath(string kw)
        {
            if (string.IsNullOrEmpty(kw)) return false;
            if (!_keywordFactsAtDeathCaptured) return HasActiveKeyword(kw);
            if (_deniedKeywordsAtDeath.Contains(kw)) return false;
            if (_grantedKeywordsAtDeath.Contains(kw)) return true;
            // 【NP42】无快照/未命中账本时的模板回退同样只认"无条件印刷词条"——
            // 带前提的授予在死亡瞬间若成立，`SnapshotKeywordFactsAtDeath` 已把它收进 `_grantedKeywordsAtDeath`；
            // 没进集合就说明那一刻前提不成立，不能靠模板回退把「【隐秘】灵体」之类的词条凭空补回来。
            return !_wasCovertAtDeath && !_wasTextBlankedAtDeath && (PlayerTemplate?.HasUnconditionalInherentKeyword(kw) ?? false);
        }

        /// <summary>
        /// 【S06】**死亡瞬间的控制者**。语义用途：死亡触发的敌我判定必须以**死亡那一刻**的归属为准——
        /// 夺控角色死亡后进墓地会把 `ControllerId` 重置成拥有者，"另一个本方角色死亡"就会判错阵营。
        ///
        /// 【2026-11-15 修正·用户报障「敌方角色死亡也触发」】旧实现无条件优先 `LastControllerBeforeDeath`，
        /// 而那个字段是 `ZoneManager.MoveToGraveyard` **进墓地时**写的（死亡广播在**离场之前**）⇒
        /// 同一张卡**第二次**死亡时读到的是**上一次**死亡的控制者：一张"曾在本方控制下死亡、之后复活归敌方"
        /// 的卡，敌方正身死亡照样被判成"本方角色"，静默多触发（JC090 实机复现）。
        /// 现在改为：
        ///  ① 卡**仍在场上**（收集期/广播期）⇒ 实时控制者就是事实（迁区尚未发生）；
        ///  ② 已离场 ⇒ 读**死亡快照**（`SnapshotControllerAtDeath`，由 `CardManager.ResolveDeath` 在广播
        ///     **之前**抓）——收集期与结算期读同一份事实；
        ///  ③ 无快照（旧存档/手工构造）⇒ 墓地读 `LastControllerBeforeDeath`，其余读当前控制者→拥有者。
        /// </summary>
        public int ControllerAtDeathOrNow
        {
            get
            {
                // ① 卡**此刻仍在场上**（死亡广播期、收集期、未离场的同步结算）⇒ 实时控制者就是"死亡那一刻"的事实：
                //    此时迁区还没发生，`ControllerId` 尚未被重置成拥有者。
                //    ★ 这一分支同时修掉"上一次死亡的快照在复活后残留"：回场归敌方之后再判定，拿到的是当前的敌方。
                bool onFieldNow = CurrentZone == CardZone.AreaZone || CurrentZone == CardZone.AttachedZone
                                  || CurrentZone == CardZone.SealedZone;
                if (onFieldNow && ControllerId > 0) return ControllerId;
                // ② 已离场（结算阶段）⇒ 读死亡广播前抓的快照，不受"进墓地重置控制者"影响。
                if (_controllerAtDeathCaptured) return _controllerAtDeathSnapshot;
                // ③ 无快照（旧存档 / 手工构造的实例）⇒ 兼容旧口径：墓地读死前记录，其余读当前控制者。
                if (CurrentZone.IsGraveyardLike() && LastControllerBeforeDeath > 0) return LastControllerBeforeDeath;
                return ControllerId > 0 ? ControllerId : OwnerId;
            }
        }

        /// <summary>
        /// 【S06·2026-11-15】在**广播死亡事件之前**抓"死亡那一刻的控制者"（由 `CardManager.ResolveDeath` 调用）。
        ///
        /// 为什么必须抓：见 `ControllerAtDeathOrNow` 的注释——`LastControllerBeforeDeath` 写于进墓地，
        /// 晚于死亡广播，二次死亡会读到上一轮的旧值。与计数器／关键词／子类别／暗藏朝向快照同一时点、同一理由。
        /// 只在**本次**死亡覆盖，不累积。
        /// </summary>
        public void SnapshotControllerAtDeath()
        {
            _controllerAtDeathSnapshot = ControllerId > 0 ? ControllerId : OwnerId;
            _controllerAtDeathCaptured = true;
        }

        /// <summary>
        /// 【2026-11-15】**死亡瞬间是否处于暗藏（背面朝上）状态**。
        /// 规则书 §2.7：「角色」＝场上**正面朝上**的角色对象；暗藏者＝背面朝上的角色牌 ⇒
        /// 「每当一个本方**角色**死亡时」不包含暗藏者。读快照（离场会清 `IsCovert`），无快照回落实时值。
        /// </summary>
        public bool WasCovertAtDeath
            => _keywordFactsAtDeathCaptured ? _wasCovertAtDeath : IsCovert;

        /// <summary>【JC124】在**广播死亡事件之前**抓取计数器快照（由 `CardManager.ResolveDeath` 调用）。</summary>
        public void SnapshotCountersAtDeath()
        {
            _countersAtDeath.Clear();
            foreach (var kv in _counters) _countersAtDeath[kv.Key] = kv.Value;
            _movableDeathCounters.Clear();
            foreach (var kv in _counters) _movableDeathCounters[kv.Key] = kv.Value;
            DeathCounterVersion = -1;
        }

        /// <summary>【JC124】死亡瞬间是否具有某计数器（快照优先；无快照则看当前计数器）。</summary>
        public bool HadCounterAtDeath(string type)
        {
            if (string.IsNullOrEmpty(type)) return false;
            if (_countersAtDeath.Count > 0)
                return _countersAtDeath.TryGetValue(type, out var n) && n > 0;
            return _counters.TryGetValue(type, out var cur) && cur > 0;
        }

        /// <summary>
        /// 【2026-09 修复·JC030/JC031】**死亡瞬间的"当前子类别"集合快照**。
        /// 与 `_countersAtDeath` 同因同理：死亡触发在"卡仍在场上"时广播，但**结算发生在卡已进墓地之后**，
        /// 而离场会 `ResetToBaseState()` 清空**运行期授予**（含 `SubCategory` 授予，如 JC030「血领域忠诚≥2
        /// ⇒ 额外具有吸血鬼类别」）⇒ 以子类别为条件的死亡触发（`DiedVampireCharacter`）在结算阶段复检时
        /// 恒不成立（用户实测："JC030 可以触发 JC031 让对手随机弃牌的效果，现在不行"）。
        /// 由 `CardManager.ResolveDeath` 在**广播死亡事件之前**抓取；谓词读它。
        /// （快照在**每一次**死亡时重写，不会残留上一次死亡的数据。）
        /// </summary>
        private List<string> _subCategoriesAtDeath = new List<string>();

        /// <summary>
        /// 【XQ 批B·2026-10-31】**死亡瞬间所在的争夺区**（`ZoneDetailId` 在那一刻的值；未死亡过为 null）。
        ///
        /// 为什么需要：卡文常写「**其所在地区**」（XQ008 银弹爆头「若因此效果消灭的角色是吸血鬼，
        /// 则你可以在**其所在地区**上放置一个本方势力标志」）。而进墓地会 `ZoneDetailId = null`
        /// （`ZoneManager.MoveToGraveyard`），结算时再问"它原来在哪"已经问不出来了。
        /// `CardManager.ResolveDeath` 在广播死亡事件**之前**把 `areaAtDeath` 记到这里，
        /// 于是"上一条动作消灭的那张卡的死亡地"可以事后取到。
        ///
        /// 口径：**只代表"最后一次死亡"**（每次死亡重写，不累积、不清空——清空会让
        /// "先死亡、后结算"的跨动作取值落空）。非死亡类离场（回手/回牌库）**不写**本字段。
        /// </summary>
        public string LastDeathAreaUid { get; set; }

        /// <summary>
        /// 【NP44·2026-11-16】**死亡瞬间所在地区**的统一读取口径——条件谓词专用。
        ///
        /// 为什么不直接用 `ZoneDetailId`：死亡触发在"卡仍在场上"时广播、在"卡已进墓地"后结算
        /// （收集期与结算期是两个时点），直接读实时值等于把"广播早于迁区"这条**流程顺序**当成规则事实。
        /// 一旦哪天顺序调整，`「每当本地区的一个角色死亡时」`会静默失准（不报错、只是再也不触发）。
        /// 故与 `ControllerAtDeathOrNow` / `WasCovertAtDeath` 同款：**快照优先，无快照才回落实时值**。
        ///
        /// 快照来源＝`CardManager.ResolveDeath` 在广播**之前**写入的 `LastDeathAreaUid`
        /// （与计数器/控制者/子类别/关键词快照同一时点）。
        /// ⚠ 与 `ControllerAtDeathOrNow` 的差别：那边"仍在场"优先读实时（为了修"复活后快照残留"），
        /// 这里反过来**快照优先**——因为 `LastDeathAreaUid` 在每次死亡时都会被重写，
        /// 不存在"上一轮的旧值被当成本轮"的窗口；而"仍在场时实时值"恰恰是可能被后续迁区污染的那个。
        /// </summary>
        public string AreaAtDeathOrNow
            => !string.IsNullOrEmpty(LastDeathAreaUid) ? LastDeathAreaUid : ZoneDetailId;

        /// <summary>
        /// 【XQ010·2026-11-12 用户实测】**死亡瞬间的控制者**（未死亡过为 0）。
        ///
        /// 为什么需要：进墓地会走 `TransferOwnership(card, OwnerId)` ⇒ `ControllerId` **被重置成拥有者**。
        /// 而"死亡触发"的结算发生在卡已进墓地之后，若此时用 `source.ControllerId` 归因，
        /// 会把"我方夺控的敌方卡"算回**敌方**——用户实测正是这个：P1 夺控了 P2 的 XQ012，
        /// XQ012 的死亡触发令 P1 弃掉 XQ010，致因被算成 P2 ⇒ 误判"对手的卡牌或能力令你弃牌"。
        ///
        /// 口径：**只代表"最后一次死亡前"**的控制者（与 `LastDeathAreaUid` 同一时点、同一理由）。
        /// 消费点：`EffectEngine.AttributionController(source)`（弃牌类致因归因）。
        /// 非死亡类离场（回手/回牌库）不写本字段。
        /// </summary>
        public int LastControllerBeforeDeath { get; set; }

        /// <summary>
        /// 【XQ 批M·2026-11-04】本卡**说出的角色牌名称**（XQ026 通缉令「说出一个角色牌名称」＋
        /// 「每当**该名称**的角色进场时…」）。空＝还没说。
        ///
        /// 生命周期：说定时写入（`ActionVerb.RememberCardName`），本卡离场不清（回到手牌再打出仍是同一张牌的记忆）；
        /// 不进快照投影——通缉对象只有本卡控制者可见，客户端要显示就单独下发（当前不显示）。
        /// 消费点＝`TriggerRegistry.MatchesEventCardGate` 的 `EventCardNameMatchesRemembered`（收集阶段）。
        /// </summary>
        public string NamedCardName { get; set; } = "";

        /// <summary>
        /// 【XQ 批M·2026-11-04】**死亡回合号**（`-1`＝从未死亡）。由 `CardManager.ResolveDeath` 在广播死亡
        /// **之前**写入。用户 2026-11-04 口径：「XQ030 可以增加时间戳记录」。
        ///
        /// 与 `LastDeathAreaUid` 同款：只代表**最后一次死亡**，每次死亡重写，非死亡类离场不写、也不清空
        /// （进墓地时会 `ResetToBaseState()`，但那不清本字段——正因如此才能在被移回手牌前读到）。
        /// 消费点＝动作 `ReturnDiedThisTurnToHand`（XQ030「将**本回合中死亡**的【圣贤】角色从墓地移回手牌」）。
        /// "本回合"的判定＝`DiedTurn == TurnManager.TurnCount`；跨回合自然失效，不依赖清理。
        /// </summary>
        public int DiedTurn { get; set; } = -1;

        /// <summary>【2026-09】死亡瞬间的"当前子类别"快照（只读；未死亡过为空）。</summary>
        public IReadOnlyList<string> SubCategoriesAtDeath => _subCategoriesAtDeath;

        /// <summary>【2026-09】在**广播死亡事件之前**抓取当前子类别快照（由 `CardManager.ResolveDeath` 调用）。</summary>
        public void SnapshotSubCategoriesAtDeath(IReadOnlyList<string> simultaneousCategories = null)
        {
            _subCategoriesAtDeath.Clear();
            // 【XQ 批M】用**有效类别**（含拥有者级改写）：死亡瞬间的"是不是吸血鬼"要按当时实际生效的算。
            foreach (var s in simultaneousCategories ?? EffectiveSubCategories)
                if (!string.IsNullOrEmpty(s)) _subCategoriesAtDeath.Add(s);
        }

        /// <summary>【2026-09】死亡瞬间是否具有某子类别（快照优先；无快照则看当前集合）。</summary>
        public bool HadSubCategoryAtDeath(string sub)
        {
            if (string.IsNullOrEmpty(sub)) return false;
            if (_subCategoriesAtDeath.Count > 0) return _subCategoriesAtDeath.Contains(sub);
            return HasSubCategory(sub);
        }

        // ---------- 持续/修正效果动态授予（由 EffectEngine 持续注册表增删，离场/封印时还原） ----------
        // 与基础能力值(Current*)分离：此处记录"由效果赋予的"关键字/图标/标志属性，便于精确还原。
        private HashSet<string> _grantedKeywords = new HashSet<string>();   // 关键字：公开、先手、调查…
        /// <summary>【2026-11-01】被"失去X"压制掉的关键字（含**印刷**关键字）；回合结束由时效项恢复。</summary>
        private readonly HashSet<string> _suppressedKeywords = new HashSet<string>();
        private HashSet<string> _grantedIcons = new HashSet<string>();      // 图标：领域图标（心心/白眼/黑刀…）
        private Dictionary<string, int> _grantedAttributes = new Dictionary<string, int>(); // 标志属性增益计数
        /// <summary>
        /// 【2026-11·K13 修正】运行期授予的【袭击】**按来源逐条记账**（每条＝一次独立授予的点数）。
        ///
        /// 为什么不能只靠 `_grantedAttributes["袭击"]`：那是**求和**后的一个数，
        /// 无法区分"一次授予袭击2"与"两次各授予袭击1"——而用户口径要求
        /// **每个袭击来源独立触发**（袭击2 + 授予袭击1 ⇒ 先结算一次袭击2、再结算一次袭击1；
        /// 两次授予袭击1 ⇒ 结算两次袭击1），两者的目标选择与伤害吸收都不同。
        /// 故：`Grant("Attribute","袭击",N)` ⇒ 追加一条 `N`；`Revoke` ⇒ 移除一条（优先精确匹配 N）。
        /// 账本 `_grantedAttributes["袭击"]` 仍按原样累加（UI/快照/`GetAttribute` 继续读它）。
        /// </summary>
        private readonly List<int> _grantedStrikeAmounts = new List<int>();
        private HashSet<MagicDomain> _grantedDomains = new HashSet<MagicDomain>(); // 运行时授予的魔法领域（JC060 光环等），对称 _grantedAttributes
        /// <summary>【P3·K4】被"改写掉"的子类别（按来源计数）：JC036 初拥把受结附角色的**人类**类别改为**吸血鬼**。
        /// 只影响**当前实际**集合（`CurrentSubCategories`）；`HasStaticSubCategory`（印刷类别）读模板数据，**不受影响**
        /// （用户 2026-09 口径："印刷类别为人类"指模型数据；卡片实例失去该类别不改变模型数据）。</summary>
        private Dictionary<string, int> _suppressedSubCategories = new Dictionary<string, int>();

        public IReadOnlyCollection<string> GrantedKeywords => _grantedKeywords;
        public IReadOnlyCollection<string> GrantedIcons => _grantedIcons;
        public IReadOnlyDictionary<string, int> GrantedAttributes => _grantedAttributes;
        /// <summary>【2026-11】运行期授予的【袭击】点数，**按授予来源逐条**排列（每条独立触发一次）。
        /// 卡面自带的袭击不在此列表（由 `EffectDataList` 里的 `IsStrike` 条目自行收集）。</summary>
        public IReadOnlyList<int> GrantedStrikeAmounts => _grantedStrikeAmounts;
        /// <summary>【P3·K4】当前被"改写掉"的子类别（快照投影用，客户端据此重建同一份当前子类别集合）。</summary>
        public IEnumerable<string> SuppressedSubCategories => _suppressedSubCategories.Keys;

        // ==================== 【P3·K4】实例级"形态"（JC027 / JC028） ====================
        // 用户 2026-09 口径 **A32**：形态转换**只改实例**，**没有任何效果会改变卡的印刷类别**
        //（故不需要"印刷类别改写 CategoryOverride"）。本组字段即"实例级形态覆盖"：
        //  · 类别覆盖（附属↔角色，可组合）→ 影响**目标合法性**与"是不是角色"类判定；
        //  · 卡名覆盖（JC028「鲜血」）→ 影响**卡名判定**（`TargetRestriction.CardName` 等）；
        //  · 印刷效果失活（JC028"损失了原有的效果"）→ 该卡改用**形态效果表**（`FormEffects`）；
        //  · 印刷图标/防御清零（JC028"不具有能力图标和防御力"）。
        private CardCategory _categoryOverride = CardCategory.None;
        private string _nameOverride;
        private bool _printedEffectsSuppressed;
        private bool _zeroPrintedStatistics;
        private List<EffectData> _formEffects;

        // 仅供同步只读扫描。需要跨结算持有或修改列表的调用方仍用 EffectiveEffects。
        internal IReadOnlyList<EffectData> EffectiveEffectView =>
            _printedEffectsSuppressed ? _formEffects : PlayerTemplate?.EffectDataList;

        /// <summary>实例级类别覆盖（`None`＝未覆盖，用模板印刷类别）。</summary>
        public CardCategory CategoryFlagOverride => _categoryOverride;
        /// <summary>实例级卡名覆盖（空＝用模板卡名）。</summary>
        public string CardNameOverride => _nameOverride ?? "";
        /// <summary>印刷效果是否已失活（形态生效且该形态声明"损失原有效果"）。</summary>
        public bool IsPrintedEffectsSuppressed => _printedEffectsSuppressed;
        /// <summary>形态的**有效类别**：有覆盖用覆盖，否则用模板印刷类别。</summary>
        public CardCategory EffectiveCategoryFlag
            => _categoryOverride != CardCategory.None
                ? _categoryOverride
                : (PlayerTemplate?.CategoryFlag ?? CardCategory.None);
        /// <summary>形态的**有效卡名**：有覆盖用覆盖，否则用模板卡名。</summary>
        public string EffectiveCardName
            => string.IsNullOrEmpty(_nameOverride) ? (PlayerTemplate?.CardName ?? "") : _nameOverride;
        /// <summary>形态自己的效果表（`IsPrintedEffectsSuppressed` 时取代模板效果表；空＝无效果）。</summary>
        public List<EffectData> FormEffects => _formEffects;

        /// <summary>
        /// 【2026-09·JC027】**形态自带授予的记账**（`FormChangeSpec.Grants` 已实际施加的那些）。
        /// 用于两件事：① 重复施加同一形态时**先撤销旧账再授予** ⇒ 幂等、不叠加；
        /// ② 形态到期/离场时按账撤销。条目＝`(Kind, Value, Amount)`。
        /// </summary>
        private readonly List<(string Kind, string Value, int Amount)> _formGrants = new();
        public IReadOnlyList<(string Kind, string Value, int Amount)> FormGrants => _formGrants;
        public void RecordFormGrant(string kind, string value, int amount)
        {
            if (string.IsNullOrEmpty(kind) || string.IsNullOrEmpty(value) || amount == 0) return;
            _formGrants.Add((kind, value, amount));
        }
        public void ClearFormGrants() => _formGrants.Clear();
        /// <summary>是否存在实例级形态覆盖（用于投影/判定短路）。</summary>
        public bool HasFormOverride
            => _categoryOverride != CardCategory.None || !string.IsNullOrEmpty(_nameOverride)
               || _printedEffectsSuppressed;

        /// <summary>
        /// 【P3·K4】施加**实例级形态**（JC027 附属→地精角色 / JC028 角色→"鲜血"附属）。
        /// `zeroPrintedStatistics`：清空实例的印刷能力值与防御（"不具有能力图标和防御力"）——
        /// 由 `ResetToBaseValues` 共同尊重，避免任何一次属性重算把图标/防御"复活"。
        /// </summary>
        public void ApplyFormOverride(CardCategory category, string name, bool suppressPrintedEffects,
            bool zeroPrintedStatistics, IEnumerable<EffectData> formEffects)
        {
            _categoryOverride = category;
            _nameOverride = string.IsNullOrEmpty(name) ? null : name;
            _printedEffectsSuppressed = suppressPrintedEffects;
            _zeroPrintedStatistics = zeroPrintedStatistics;
            _formEffects = formEffects == null ? null : new List<EffectData>(formEffects);
            if (_zeroPrintedStatistics)
            {
                CurrentInvestigation = 0;
                CurrentStrength = 0;
                CurrentFirstStrikeInvestigation = 0;
                CurrentFirstStrikeStrength = 0;
                CurrentDefense = -1;      // "-1"＝无防御（与模板哨兵一致）
            }
        }

        /// <summary>清除实例级形态（到期/离场复位）：恢复模板类别/卡名/效果表，并按模板重建能力值。</summary>
        public void ClearFormOverride()
        {
            if (!HasFormOverride && _formEffects == null) return;
            _categoryOverride = CardCategory.None;
            _nameOverride = null;
            _printedEffectsSuppressed = false;
            _formEffects = null;
            if (_zeroPrintedStatistics)
            {
                _zeroPrintedStatistics = false;
                ResetToBaseValues(false);   // 恢复印刷能力值/防御（先手加成的重算由调用方负责）
            }
        }

        /// <summary>该卡当前应使用的**效果表**：形态失活印刷效果时用形态效果表，否则用模板效果表。</summary>
        public List<EffectData> EffectiveEffects
        {
            get
            {
                if (_printedEffectsSuppressed) return _formEffects ?? new List<EffectData>();
                var list = new List<EffectData>();
                var tmpl = PlayerTemplate as PlayerCardData;
                if (tmpl?.EffectDataList != null)
                    foreach (var e in tmpl.EffectDataList) list.Add(e);
                return list;
            }
        }

        /// <summary>
        /// 当前实际子类型集合（可变，实例唯一真相源）。
        ///  - 实例化时从模板静态 SubCategories 拷贝初始值；
        ///  - 后续持续效果（如 JC030 授予"吸血鬼"）追加进入；
        ///  - 离场/封印时重置回静态拷贝。
        /// 规则/UI 判断是否"当前具有某子类型"统一读此集合。
        /// </summary>
        public HashSet<string> CurrentSubCategories { get; } = new HashSet<string>();

        internal Func<string, bool> HasRuleGrantedKeyword { get; set; }
        public bool HasKeyword(string kw) => _grantedKeywords.Contains(kw) || HasRuleGrantedKeyword?.Invoke(kw) == true;
        /// <summary>是否具有某能力图标（**读侧过滤**：被 7e 改写的来源图标一律报告为不存在）。
        /// 账本视图见 `HasIconRaw`（持续授予自愈判定用）。
        /// 【A14】图标**标志**同样算"具有该图标"（一个［黑刀］标志＝一个战斗图标）。</summary>
        public bool HasIcon(string icon)
        {
            string attr = Script.Manager.EffectEngine.IconToAttribute(icon);
            if (IsInactiveCovertAttribute(attr)) return false;
            if (attr != null && (HasIconRewrite || HasIconLoss || _projectedIconCounts != null))
                return CurrentIconCount(attr) > 0;
            return _grantedIcons.Contains(icon) || (attr != null && IconMarkCount(icon) > 0);
        }

        private static bool IsDefenseLabel(string value)
            => value is "防御" or "防御图标" or "防御力" or DefenseMarkCounter;

        /// <summary>**账本视图**（不含 7e 改写叠加层）：自愈判定 / 改写计数用（"授予条目还在不在"）。</summary>
        public int GetAttributeRaw(string attr) => _grantedAttributes.TryGetValue(attr, out var v) ? v : 0;

        // ============================================================
        // 【图标失去层·2026-11-19 裁定 R12】"失去所有［X］"＝**独立的一层**，位置在
        //   印刷基准 → 普通授予（7c） → 图标标志贡献（7d） → **失去** → 属性转换（7e） → 当前查询。
        // ------------------------------------------------------------
        // 为什么必须单开一层，而不是"给属性账本发一条负授予"（旧实现）：
        //  · 旧实现只抹 `GetAttribute`（＝授予量），**印刷值抹不到** ⇒ XQ030"所有本方角色失去［黑刀］［白刀］"
        //    对印刷黑刀/白刀完全无效（实测：期望 0、实际 2）；
        //  · 负授予进了账本 ⇒ 转换层（7e）读到的来源值是"已被抹过"的，与"失去之后仍可被转换重新产出"
        //    （裁定 §3.1：`失去黑刀` 之后 `黑星→黑刀` 仍应得到黑刀 1）直接冲突；
        //  · 负授予还要求"每次增删都精确配对还原"，多来源叠加时容易留残账。
        // 本层是**派生量**（不写账本、不删标志实体、不改印刷）：`GetAttribute` 每次都按
        // 「印刷 ＋ 7c 账本 ＋ 7d 标志」现算一次"清掉正贡献"，因此"失去期间新增授予"天然仍为 0，
        // 不需要靠时间戳或重算顺序兜。
        // ============================================================

        /// <summary>当前被"失去"层清零的属性名集合（`战斗`/`先手战斗`/`势力`…；由 `EffectEngine` 施加/撤销）。</summary>
        private readonly System.Collections.Generic.HashSet<string> _iconLossAttrs = new();

        /// <summary>本卡是否有任何属性处于"失去"层（引擎清理残留时用）。</summary>
        public bool HasIconLoss => _iconLossAttrs.Count > 0;

        /// <summary>该属性当前是否被"失去所有［X］"清零。</summary>
        public bool IsIconLost(string attr) => !string.IsNullOrEmpty(attr) && _iconLossAttrs.Contains(attr);

        /// <summary>
        /// 【R11·快照投影】当前"失去层"覆盖的属性名（只读视图）。
        /// 联机下必须随快照下行（`ZoneManager.ToSnapshot` → `ZoneCardRef.IconLossAttrs`），
        /// 否则客户端只有"印刷 ＋ 授予 ＋ 标志"三份输入，`CurrentIconCount` 会把已被抹掉的黑白刀又算成"有"
        /// （与 `CovertPowerSuppressed` 同款：客户端不跑 `EffectEngine`，派生抑制态只能靠快照搬）。
        /// </summary>
        public System.Collections.Generic.IReadOnlyCollection<string> IconLossAttributes => _iconLossAttrs;

        /// <summary>施加/撤销"失去"层（幂等）。变更后立刻重算派生字段（`Current*`）与 7e 转换。</summary>
        public bool SetIconLoss(string attr, bool on)
        {
            if (!IconLayerAttributes.Contains(attr)) return false;
            bool changed = on ? _iconLossAttrs.Add(attr) : _iconLossAttrs.Remove(attr);
            if (!changed) return false;
            RebuildAttributeFields();
            return true;
        }

        /// <summary>撤销本卡全部"失去"层（来源离场 / 换局卫生）。</summary>
        public void ClearIconLoss()
        {
            if (_iconLossAttrs.Count == 0) return;
            _iconLossAttrs.Clear();
            RebuildAttributeFields();
        }

        /// <summary>【快照还原】用快照值**全量**重建失去层（快照是权威态：先清再设，不做增量）。</summary>
        public void RestoreIconLosses(System.Collections.Generic.IEnumerable<string> attrs)
        {
            _iconLossAttrs.Clear();
            if (attrs != null)
                foreach (var a in attrs)
                    if (IconLayerAttributes.Contains(a)) _iconLossAttrs.Add(a);
            RebuildAttributeFields();
        }

        /// <summary>能力图标对应属性的印刷基准。</summary>
        private int PrintedBaseOf(string attr)
        {
            var t = PlayerTemplate;
            return attr switch
            {
                "调查" => t?.Investigation ?? 0,
                "战斗" => t?.Strength ?? 0,
                "势力" => t?.Power ?? 0,
                "先手调查" => t?.FirstStrikeInvestigation ?? 0,
                "先手战斗" => t?.FirstStrikeStrength ?? 0,
                "先手势力" => t?.FirstStrikePower ?? 0,
                _ => 0,
            };
        }

        /// <summary>
        /// 【失去层】该属性本层的**增量**（0＝不受影响）：失去时清掉"此前的全部正贡献"
        /// （印刷 ＋ 7c 授予 ＋ 7d 图标标志），**保留负值**（裁定 §4：内部保留带符号值，对外逐类取 max(0,…)）。
        /// ⚠ 输入只取「印刷 ＋ 7c ＋ 7d」，**不含 7e 转换产出**——转换在失去层**之后**，仍可重新产出。
        /// </summary>
        private int LossDeltaOf(string attr)
        {
            if (!IsIconLost(attr)) return 0;
            int preLoss = PrintedBaseOf(attr) + GetAttributeRaw(attr) + IconMarkDeltaFor(attr);
            return preLoss > 0 ? -preLoss : 0;
        }

        /// <summary>
        /// 【R13/R14】**某属性的当前最终数量**（印刷 ＋ 授予 ＋ 标志 ＋ 失去 ＋ 转换），逐类下限 0。
        /// 这是"具有／数量／失去／替换"这类**没写「印刷」**的查询的唯一口径
        /// （`IconCountRule.CountOnCard` 就转发到这里）。与 `GetAttributeRaw`（账本）／
        /// `CountPrintedOnCard`（印刷）刻意分开，避免"一处读印刷、一处读账本再以 OR 冒充最终结果"。
        /// </summary>
        public int CurrentIconCount(string attr)
        {
            if (IsInactiveCovertAttribute(attr) || !IconLayerAttributes.Contains(attr) || PlayerTemplate == null) return 0;
            if (_projectedIconCounts != null && _projectedIconCounts.TryGetValue(attr, out int projected))
                return projected;
            int v = PrintedBaseOf(attr) + GetAttribute(attr) + IconMarkDeltaFor(attr);
            return v > 0 ? v : 0;   // R14：对外逐类取 max(0,…)，内部负值仍在账本里
        }

        private Dictionary<string, int> _projectedIconCounts;

        internal void RestoreProjectedIconCounts(Dictionary<string, int> counts)
            => _projectedIconCounts = counts == null ? null : new Dictionary<string, int>(counts);

        private int CalculateDefense()
        {
            int defense = DynamicDefenseOverride >= 0 ? DynamicDefenseOverride
                : PrintedDefenseOverride >= 0 ? PrintedDefenseOverride : PlayerTemplate?.Defense ?? -1;
            int granted = GetAttributeRaw("防御");
            if (granted != 0) defense = Math.Max(-1, Math.Max(0, defense) + granted);
            if (_counters.TryGetValue(DefenseMarkCounter, out int marks) && marks > 0)
                defense = Math.Max(0, defense) + marks;
            if (MarkerDefenseDelta != 0 && defense >= 0)
                defense = Math.Max(0, defense + MarkerDefenseDelta);
            return defense >= 0 ? Math.Max(0, defense - Trauma) : defense;
        }

        /// <summary>属性**有效值** ＝ 7c 账本 ＋ 7e 改写叠加层（JC106 把 势力/先手势力 改投 战斗）。
        /// 叠加层**不写进账本**——否则"来源清零"会与光环的授予互相抵消到 0、下次重算就再也还原不回来
        /// （实测：第二次施放 JC106 时白星计数变成 0 ⇒ 战斗从 3 掉回 2）。</summary>
        public int GetAttribute(string attr)
            => IsInactiveCovertAttribute(attr) ? 0
                : GetAttributeRaw(attr) + LossDeltaOf(attr) + (_rewriteAttrDelta.TryGetValue(attr, out var d) ? d : 0);

        // ============================================================
        // 【2026-09 用户口径·通用红线】"效果只在场上（正面）提供"
        // ------------------------------------------------------------
        // 用户原话要点：「效果除非明确描述了在其他地方生效，比如暗藏者触发、墓地行动等，
        // 才能在不是场上的情况触发；其他情况都只能在场上触发。」
        // 推论（与既有 D27「暗藏者的持续/静止效果不生效」同一条）：**背面朝上的卡不提供任何效果**——
        // 既不提供关键字/图标/属性，也不提供印刷规则（它们由 `RegisterPersistent` 注销，
        // 但"读卡面印刷"的判定点绕过了注册表，因此必须显式走下面两个入口）。
        // ============================================================

        /// <summary>
        /// 【2026-09】该卡此刻**是否正在发挥其效果**（＝在场上且正面朝上）：
        ///  · 争夺区 / 附属区 且 `!IsCovert` → true；
        ///  · 背面朝上（暗藏者，其效果休眠）→ false；
        ///  · 不在场上（手牌/牌库/墓地/封印区/堆叠）→ false——这些区域的生效必须由效果**显式声明**
        ///    （`ZoneScope.HandZone`/`Graveyard`/`DeckZone`/`SealedZone`、`PlayableFromGraveyard`、
        ///    构筑级 `DeckLevelTriggerRule` 等），不是默认行为。
        /// 用途：印刷规则（如"不能移动"）、词条计数（领袖/道途/声望）等**离线判定点**的"在场"门禁。
        /// </summary>
        public bool IsExertingEffects
            => !IsCovert && (CurrentZone == CardZone.AreaZone || CurrentZone == CardZone.AttachedZone);

        /// <summary>
        /// 【2026-09】该卡此刻**实际提供**的关键字判定：运行期授予 ∪ 卡面固有声明——
        /// 但**背面朝上（暗藏）时不提供卡面固有**（暗藏者的效果休眠，见 D27 / `IsExertingEffects`）。
        /// 与 <see cref="HasPublicKeyword"/>（手牌期必须按卡面判定）区分：
        ///  · 场上卡（含对抗/词条计数/目标筛选）用本方法；
        ///  · 手牌/牌库等**跨区语义**（派遣暗藏拦"公开"、检索按关键字筛选、构筑限制）继续直读
        ///    `PlayerTemplate.HasInherentKeyword`（那些是卡文显式声明的跨区判定）。
        ///
        /// 【NP42·2026-11-16】**模板回退只认"无条件印刷词条"**（`HasUnconditionalInherentKeyword`）：
        /// 旧写法回退到 `HasInherentKeyword`，它不看 `PrereqSpec` ⇒ 带前提的词条（「【隐秘】领袖」
        /// 「【隐秘】灵体」「【暴露】声望」…）在没有对应标志时**照样报真**，本方法于是把
        /// 撤回／灵体／屏障／机动／领袖等一整批规则都放开成"无视前提"。
        /// 带前提的授予在 `ReevaluatePrereqs` 里按当前局面实时授予/撤销 ⇒ **只在运行期账本判**（`HasKeyword`）。
        /// </summary>
        public bool HasActiveKeyword(string kw)
            => !IsKeywordSuppressed(kw)
               && (HasKeyword(kw) || (!IsCovert && !TextBlanked && (PlayerTemplate?.HasUnconditionalInherentKeyword(kw) ?? false)));

        /// <summary>
        /// 【2026-11-01 用户实测·貘组②"剥夺灵体后依然按灵体处理"】**关键字压制层**。
        ///
        /// 为什么需要第三层：`HasActiveKeyword` ＝ "运行期授予 ∪ 模板固有声明"，
        /// 而 `Revoke("Keyword", …)` 只清**运行期授予**那半边 ⇒ 卡面**印刷**的【灵体】永远剥夺不掉，
        /// "目标角色失去灵体直到回合结束"对绝大多数灵体角色（灵体本来就印在卡上）**完全无效**。
        /// 压制层就是"本回合它被按掉了"的显式记录：先查压制，再看授予/印刷。
        /// 生命周期由时效项（`TimedMod{Kind="KeywordSuppress"}`）在回合结束时撤销 —— 见 `ExpireTurnEndEffects`。
        /// </summary>
        public bool IsKeywordSuppressed(string kw)
            => !string.IsNullOrEmpty(kw) && (_suppressedKeywords.Contains(kw)
                || ExternalKeywordDenial?.Invoke(this, kw) == true);

        /// <summary>持续禁止获得层，独立于可被 Gain 解除的临时失去层。</summary>
        public System.Func<CardInstance, string, bool> ExternalKeywordDenial { get; set; }
        public System.Func<CardInstance, int> ExternalInspectionViewer { get; set; }
        /// <summary>快照投影的检视许可，0 表示未授权；服务端实时查询优先。</summary>
        public int InspectionViewerId { get; set; }
        public int AuthorizedInspectionViewer => ExternalInspectionViewer?.Invoke(this) ?? InspectionViewerId;

        /// <summary>设置/解除关键字压制（`on=true`＝失去；`false`＝恢复）。</summary>
        public void SuppressKeyword(string kw, bool on)
        {
            if (string.IsNullOrEmpty(kw)) return;
            bool changed = on ? _suppressedKeywords.Add(kw) : _suppressedKeywords.Remove(kw);
            if (!changed) return;
            Godot.GD.Print($"[CardInstance] {(on ? "失去" : "恢复")}关键字【{kw}】：{PlayerTemplate?.CardName ?? UID}");
            Script.Manager.UiNotificationBus.Instance?.NotifyVisualDirty();
        }

        /// <summary>当前实际是否具有某子类型（含静态 + 运行时授予 + **外部拥有者级改写**）。规则/UI 统一入口。</summary>
        public bool HasSubCategory(string sub)
        {
            // 【XQ 批M·2026-11-04】外部"拥有者级类别改写"（XQ015 爱弗罗德庄园）：按 `OwnerId` 影响的常驻规则，
            // 作用范围是**该玩家拥有的每一张牌，不管它在哪个区域**（牌库/手牌/墓地/场上/堆叠）。
            // 交给 `EffectEngine` 判（单一真相源），本类只做"叠加顺序"：**先看改写，再落到实例集合**。
            var over = ExternalSubCategoryOverride?.Invoke(this, sub) ?? SubCategoryOverride.None;
            if (over == SubCategoryOverride.Removed) return false;
            if (over == SubCategoryOverride.Added) return true;
            return CurrentSubCategories.Contains(sub);
        }

        /// <summary>
        /// 【XQ 批M】**有效子类别集合**（＝`CurrentSubCategories` ＋外部改写 −被抹除项）。
        ///
        /// 为什么要有它：`CurrentSubCategories` 只是**实例账本**（授予/离场还原是它维护的），
        /// 而用户 2026-11-04 口径是"**所有读实例类别的地方统一读有效类别**"（参考 JC036 初拥）。
        /// 凡"列举/计数/展示类别"的地方读本属性，凡"是否具有某类别"的地方读 <see cref="HasSubCategory"/>，
        /// 两者由同一个外部钩子驱动 ⇒ 不会出现"显示是吸血鬼、检索还当人类"。
        /// </summary>
        public System.Collections.Generic.List<string> EffectiveSubCategories
        {
            get
            {
                var list = new System.Collections.Generic.List<string>();
                CopyEffectiveSubCategoriesTo(list);
                return list;
            }
        }

        internal void CopyEffectiveSubCategoriesTo(List<string> list)
        {
            foreach (var s in CurrentSubCategories)
                if ((ExternalSubCategoryOverride?.Invoke(this, s) ?? SubCategoryOverride.None)
                    != SubCategoryOverride.Removed) list.Add(s);
            var added = ExternalSubCategoryAdds?.Invoke(this);
            if (added != null)
                foreach (var s in added)
                    if (!string.IsNullOrEmpty(s) && !list.Contains(s)) list.Add(s);
        }

        /// <summary>
        /// 【XQ 批M】外部类别改写钩子（由 `GameInitializer` 装配成 `EffectEngine` 的查询）。
        /// 只在**实例账本之上**叠加，不写回 `CurrentSubCategories`：离场 `ResetToBaseState()` 无需关心它，
        /// 规则来源一离场钩子自然返回 `None`（不会留下"改过的类别"）。
        /// </summary>
        public System.Func<CardInstance, string, SubCategoryOverride> ExternalSubCategoryOverride { get; set; }

        /// <summary>【XQ 批M】外部"额外具有"的类别名（供 <see cref="EffectiveSubCategories"/> 列举用）。</summary>
        public System.Func<CardInstance, System.Collections.Generic.IList<string>> ExternalSubCategoryAdds { get; set; }

        /// <summary>仅判断模板【静态】子类型（不含运行时授予）。用于需要区分"固有身份"的场景。</summary>
        public bool HasStaticSubCategory(string sub) => PlayerTemplate?.SubCategories.Contains(sub) ?? false;

        /// <summary>当前公开状态，供暗藏派遣及打出事件使用。</summary>
        public bool HasPublicKeyword
            => !IsCovert && (HasActiveKeyword("公开")
                || !IsKeywordSuppressed("公开") && ExternalConditionalPublic?.Invoke(this) == true);

        /// <summary>
        /// 【S07·2026-12-03】"**当前**是否具有某关键词"的**唯一消费入口**——凡"此刻它算不算 X 角色"
        /// 的判定（光环的 `AuraFilterKeyword`、目标筛选、计数）都读这里。
        ///
        /// 与 <see cref="HasActiveKeyword"/> 的唯一差别是【公开】：公开有两个来源，
        ///  · 运行期授予 ∪ 无条件印刷词条 → `HasActiveKeyword`；
        ///  · 模板里带 `PrereqSpec` 的**条件公开** → <see cref="HasPublicKeyword"/> 的
        ///    `ExternalConditionalPublic` 分支（`InherentKeywordRule.HasCouncilGatedPublic`，扫模板不区区域）。
        /// 条件公开的声明可能只写在**手牌区**（WM050「【暴露】公开」`Scope=HandZone`，用途是"不能秘密派遣"），
        /// 场上不会登记运行期授予 ⇒ 只看 `HasActiveKeyword` 会把"权威是公开角色"的牌筛掉：
        /// WM041「所有本方公开角色获得声望」于是漏授予（真实卡红例见 `WmFeedbackD5Tests`）。
        /// 卡文的「公开」没有区限定，场上同样是公开角色 ⇒ 公开一律以 `HasPublicKeyword` 为准。
        ///
        /// ⚠ 不要把这个口径塞进 `HasActiveKeyword`：检索/构筑/派遣要的是"卡面是否印着公开"，
        /// 与"此刻是否算公开角色"是两件事（`HasActiveKeyword` 还被压制层与规则门禁共用）。
        /// </summary>
        public bool HasCurrentKeyword(string kw)
        {
            if (!string.IsNullOrEmpty(kw) && kw == "公开") return HasPublicKeyword;
            return HasActiveKeyword(kw);
        }

        /// <summary>由卡片管理器读取本局秘社条件，客户端实例读取投影。</summary>
        public Func<CardInstance, bool> ExternalConditionalPublic { get; set; }

        /// <summary>持续效果注册：授予关键字/图标/属性（+1 计数）。</summary>
        public void Grant(string kind, string value, int amount = 1)
        {
            if (amount == 0) return;
            switch (kind)
            {
                case "Keyword": _grantedKeywords.Add(value); break;
                case "Icon" when !IsDefenseLabel(value): _grantedIcons.Add(value); break;
                case "Attribute":
                    if (!_grantedAttributes.ContainsKey(value)) _grantedAttributes[value] = 0;
                    _grantedAttributes[value] += amount;
                    if (_grantedAttributes[value] == 0) _grantedAttributes.Remove(value);
                    // 【2026-11·K13】袭击按**来源逐条**记账：每条授予独立成为一个触发（不求和合并）
                    if (value == "袭击") AddGrantedStrike(amount);

                    // 白眼=先手调查：每"白眼"(Attribute="先手调查")给先手调查+1（卡文"白眼白眼"叠加）
                    if (value == "先手调查") CurrentFirstStrikeInvestigation += amount;
                    // 【2026-09·JC051】白星=先手势力：与白眼同款即时叠加（重算时也会按属性重建，双保险）
                    // 黑眼=调查：每"黑眼"(Attribute="调查")给基础调查+1（JC030 等，不受先手限制）
                    else if (value == "调查") CurrentInvestigation += amount;
                    // 黑刀=战力：每"黑刀"(Attribute="战斗")给基础战力+1（JC060 光环，对称调查做法；实际结算经 AreaStatsCalculator 读 CurrentStrength）
                    else if (value == "战斗") CurrentStrength += amount;
                    // 【P1】白刀=先手战力：与"先手调查"同构——记入 CurrentFirstStrikeStrength，
                    // 由 AreaStatsCalculator 在"本卡控制者恰为先手"时叠加（不折进 CurrentStrength，避免非先手时误加）。
                    else if (value == "先手战斗") CurrentFirstStrikeStrength += amount;
                    // 【P1】黑星=势力：折进 CurrentPower（与"调查"折进 CurrentInvestigation 对称）。
                    else if (value == "势力") CurrentPower += amount;
                    // 【P1】白星=先手势力：无对应实例字段（模板只有 FirstStrikePower），由 AreaStatsCalculator 实时读取。
                    // 注：以上 6 个是"能力图标 ↔ 属性"的完整映射——黑刀/白眼/黑眼/白刀/黑星/白星。
                    // 【P3·E】防御力：光环类"获得+N防御力"（JC059）经此调整 `CurrentDefense`，
                    // 语义与 `EffectEngine` 的 `Gain{"防御"}` 完全一致（原本无防御则先归 0，下限钳到 -1）。
                    else if (value == "防御")
                    {
                        if (CurrentDefense < 0) CurrentDefense = 0;
                        // 【创伤模型改造·2026-11-16 用户裁定】"获得 -N 防御力"＝**单纯压低上限**，
                        // 不再按"剩余生命"吸收已受伤害（旧实现：`dmg -= min(N,dmg)` 再 `max -= N`，
                        // 用户原话："之前有计算角色剩余血量来判断角色是否死亡的逻辑，改为单纯判断
                        // 角色受到的伤害 + 创伤 ≥ 防御即死亡"）。
                        // 例（新口径）：2 防御受 1 伤 → −1 上限 ⇒ 伤害仍为 1、上限 1 ⇒ 1 ≥ 1 ⇒ **死亡**
                        // （旧口径会吸收掉这 1 点伤害而"不死"，与"单纯比较"相反）。
                        // 注："撤销**正向**授予"（光环消失 / `Revoke`）不吃这条分支，行为不变。
                        CurrentDefense += amount;
                        if (CurrentDefense < -1) CurrentDefense = -1;
                    }
                    // 【2026-10·7e】来源属性变动 ⇒ 立刻重算改写（"改写之后才冒出来的来源图标"同样被改写）
                    ReapplyRewritesIfSourceChanged(value);
                    break;
                case "MagicDomain":
                    // JC060 光环：给被影响角色实例层追加魔法领域（如"心"=心灵领域），供其他效果/UI 识别
                    if (Enum.TryParse<MagicDomain>(value, out var d) && !_grantedDomains.Contains(d))
                    {
                        _grantedDomains.Add(d);
                        if (!MagicDomains.Contains(d)) MagicDomains.Add(d);
                    }
                    break;
                case "SubCategory":
                    // 运行时子类型（如 JC030 授予"吸血鬼"）：写入 CurrentSubCategories（当前实际子类型集合）。
                    // 不 BumpVersion：子类别合法性由 TargetValidity.Check 结算时实时复检（如 NotStaticSubCategory/StaticSubCategory/CurrentSubCategory），
                    // 不再依赖版本号（原 Bump 为旧"总线通知"遗留，总线已移除）。见 2026-08-15 JC030 修复。
                    CurrentSubCategories.Add(value);
                    break;
                case "SubCategoryRemove":
                    // 【P3·K4】"类别改写"的**移除侧**（JC036 初拥"将该角色的人类类别改为吸血鬼类别"）：
                    // 与 `SubCategory` 的"追加"相反——把该子类别从**当前实际**集合里抹掉（即使它是**模板固有**的，
                    // 这正是"改写"与"额外具有"的区别），并按来源**计数**登记，撤销时计数归零才还原。
                    // 注：`HasStaticSubCategory`（印刷类别）**不受影响**（读模板数据；用户 2026-09 口径）。
                    if (!_suppressedSubCategories.ContainsKey(value)) _suppressedSubCategories[value] = 0;
                    _suppressedSubCategories[value] += amount;
                    if (_suppressedSubCategories[value] > 0) CurrentSubCategories.Remove(value);
                    else _suppressedSubCategories.Remove(value);
                    break;
            }
        }

        /// <summary>持续效果注销：撤销授予（amount 为负向计数，用于多源叠加时精确还原）。</summary>
        public void Revoke(string kind, string value, int amount = 1)
        {
            if (amount == 0) return;
            switch (kind)
            {
                case "Keyword": _grantedKeywords.Remove(value); break;
                case "Icon": _grantedIcons.Remove(value); break;
                case "Attribute":
                    // 【幂等护栏】只有"确实登记过该属性授予"时才回退派生数值：
                    // 否则重复撤销（如光环撤销 + 自愈/换区清空后的重算）会把 `CurrentDefense` 等数值扣穿
                    // （表现为"防御力变成 0/负值"）。Grant/Revoke 必须成对，且多源叠加时按 amount 精确还原。
                    if (!_grantedAttributes.ContainsKey(value)) break;
                    _grantedAttributes[value] -= amount;
                    if (_grantedAttributes[value] <= 0) _grantedAttributes.Remove(value);
                    // 【2026-11·K13】撤销一条授予的袭击（与 `AddGrantedStrike` 对称）
                    if (value == "袭击") RemoveGrantedStrike(amount);

                    // 白眼=先手调查：撤销时回退先手调查
                    if (value == "先手调查") CurrentFirstStrikeInvestigation -= amount;
                    // 【2026-09·JC051】白星=先手势力：撤销时同步回退
                    // 黑眼=调查：撤销时回退基础调查
                    else if (value == "调查") CurrentInvestigation -= amount;
                    // 黑刀=战力：撤销时回退基础战力
                    else if (value == "战斗") CurrentStrength -= amount;
                    // 【P1】白刀=先手战力：撤销时回退（与 Grant 对称）
                    else if (value == "先手战斗") CurrentFirstStrikeStrength -= amount;
                    // 【P1】黑星=势力：撤销时回退基础势力（与 Grant 对称）
                    else if (value == "势力") CurrentPower -= amount;
                    // 【P3·E】防御力：撤销时回退（与 Grant 对称；防御不得低于 -1 哨兵）
                    else if (value == "防御")
                    {
                        CurrentDefense -= amount;
                        if (CurrentDefense < -1) CurrentDefense = -1;
                    }
                    // 【2026-10·7e】来源属性变动（含撤销）⇒ 立刻重算改写
                    ReapplyRewritesIfSourceChanged(value);
                    break;
                case "MagicDomain":
                    // JC060 光环撤销：仅移除"运行时授予"的域（来自 _grantedDomains），模板固有域不动
                    if (Enum.TryParse<MagicDomain>(value, out var d) && _grantedDomains.Contains(d))
                    {
                        _grantedDomains.Remove(d);
                        // 仅当该域不是模板固有（即纯运行时授予）才从 MagicDomains 移除，避免误删静态域
                        if (PlayerTemplate == null || PlayerTemplate.MagicDomains == null || !PlayerTemplate.MagicDomains.Contains(d))
                            MagicDomains.Remove(d);
                    }
                    break;
                case "SubCategory":
                    // 撤销时回退：仅当该子类型非模板固有（避免误删静态子类型）才从 CurrentSubCategories 移除。
                    // 不 BumpVersion：同 Grant("SubCategory")，子类别合法性由结算复检覆盖，不依赖版本号（2026-08-15 JC030 修复）。
                    if (!HasStaticSubCategory(value)) CurrentSubCategories.Remove(value);
                    break;
                case "SubCategoryRemove":
                    // 【P3·K4】复原"被改写掉的子类别"：计数归零才还原；模板固有者补回当前集合
                    // （运行时授予的那一份由它自己的 `SubCategory` 授予/撤销负责，此处不越权）。
                    // 条目不存在＝已被 `ResetToBaseState`（离场复位）连同集合一起清掉 → 无需还原（幂等）。
                    if (!_suppressedSubCategories.ContainsKey(value)) break;
                    _suppressedSubCategories[value] -= amount;
                    if (_suppressedSubCategories[value] <= 0)
                    {
                        _suppressedSubCategories.Remove(value);
                        if (HasStaticSubCategory(value)) CurrentSubCategories.Add(value);
                    }
                    break;
            }
        }

        /// <summary>【2026-11·K13】追加一条授予的袭击（`amount`＝该来源的点数）。</summary>
        private void AddGrantedStrike(int amount)
        {
            if (amount > 0) { _grantedStrikeAmounts.Add(amount); return; }
            if (amount < 0) RemoveGrantedStrike(-amount);
        }

        /// <summary>【2026-11·K13】撤销一条授予的袭击：优先移除**点数精确匹配**的那条，
        /// 找不到（来源点数被改写等）则移除最后一条，保证"账本与列表同源、不残留幽灵袭击"。</summary>
        private void RemoveGrantedStrike(int amount)
        {
            if (_grantedStrikeAmounts.Count == 0) return;
            int idx = _grantedStrikeAmounts.LastIndexOf(amount);
            if (idx < 0) idx = _grantedStrikeAmounts.Count - 1;
            _grantedStrikeAmounts.RemoveAt(idx);
        }

        /// <summary>
        /// 【P1·C/S 投影回填】按快照恢复"运行时状态"（静止/禁止标记、当前子类别、运行时授予、先手能力值）。
        ///
        /// 存在意义：真跨进程客户端**不运行 EffectEngine**（没有持续效果注册表），若这些状态不入快照，
        /// 客户端上任何读取它们的判定/展示都会与服务端不一致。典型三例：
        ///  · JC001-A/JC030-B 的 CannotBeAttached 静止标记缺失 → 客户端以为可以装备结附，服务端拒绝；
        ///  · JC030-C 授予的"吸血鬼"子类别缺失 → 卡面子类别/基于子类别的判定两端不同；
        ///  · JC001 白眼 / JC030 黑眼 / JC060 光环的授予属性缺失 → 客户端地区统计（AreaStatsCalculator）
        ///    与 CardUI 白眼标签少算数值。
        ///
        /// 关键纪律：这里【直接覆盖】各集合，**不走 Grant()/Revoke()**——Grant 对"调查/战斗/先手调查"
        /// 会就地叠加 Current*，而 Current*（CurrentInvestigation / CurrentStrength / CurrentFirstStrike*）
        /// 已随快照独立投影到位，再走 Grant 就二次叠加了。
        /// </summary>
        public void RestoreProjectedState(
            IEnumerable<StaticKind> staticFlags,
            IEnumerable<string> currentSubCategories,
            IEnumerable<string> removedSubCategories,
            IEnumerable<string> grantedKeywords,
            IEnumerable<string> grantedIcons,
            IDictionary<string, int> grantedAttributes,
            int currentFirstStrikeInvestigation,
            // 【2026-09·JC051】先手临时势力（白星）投影字段（与"先手调查/先手战斗"并列）
            int currentFirstStrikeStrength,
            // 【B-JC123-1】暗藏者"规则势力被抑制"标记（JC123）：客户端 `AreaStatsCalculator` 要读它，
            // 不投影会导致"服务端算 0 势力、客户端仍显示 1"⇒ 两端不同解。
            bool covertPowerSuppressed = false)
        {
            _staticFlags.Clear();
            if (staticFlags != null)
                foreach (var f in staticFlags) _staticFlags.Add(f);

            // 【P3·K4】"被改写掉的子类别"（JC036 初拥）必须先于并集重建登记：
            // 服务端"印刷类别"仍在（模板数据不变），故客户端重建时**不能**只靠"模板固有"就把它加回来。
            _suppressedSubCategories.Clear();
            if (removedSubCategories != null)
                foreach (var s in removedSubCategories)
                    if (!string.IsNullOrEmpty(s)) _suppressedSubCategories[s] = 1;

            // 当前子类别 = （模板固有 ∪ 快照运行时值）− 被改写掉的（并集而非覆盖：模板固有项在服务端恒成立，
            // 漏掉只会造成假阴性；被"改写"掉的则必须减掉，否则客户端会多出服务端已失去的类别）
            CurrentSubCategories.Clear();
            if (PlayerTemplate?.SubCategories != null)
                foreach (var s in PlayerTemplate.SubCategories)
                    if (!_suppressedSubCategories.ContainsKey(s)) CurrentSubCategories.Add(s);
            if (currentSubCategories != null)
                foreach (var s in currentSubCategories)
                    if (!string.IsNullOrEmpty(s) && !_suppressedSubCategories.ContainsKey(s)) CurrentSubCategories.Add(s);

            _grantedKeywords.Clear();
            if (grantedKeywords != null)
                foreach (var k in grantedKeywords)
                    if (!string.IsNullOrEmpty(k)) _grantedKeywords.Add(k);
            _grantedIcons.Clear();
            if (grantedIcons != null)
                foreach (var i in grantedIcons)
                    if (!string.IsNullOrEmpty(i) && !IsDefenseLabel(i)) _grantedIcons.Add(i);
            _grantedAttributes.Clear();
            if (grantedAttributes != null)
                foreach (var kv in grantedAttributes)
                    if (!string.IsNullOrEmpty(kv.Key) && kv.Value != 0) _grantedAttributes[kv.Key] = kv.Value;
            // 【2026-11·K13】授予的【袭击】逐条列表按快照重建：快照只带求和后的点数（`战斗`/`袭击` 等
            // 属性通道本身是求和账本），故这里按 1 点一条还原。客户端**不跑触发收集**，该列表只影响
            // `GrantedStrikeAmounts` 的读取一致性；真正的"每来源独立触发"发生在权威端（服务端 EffectEngine）。
            _grantedStrikeAmounts.Clear();
            if (grantedAttributes != null && grantedAttributes.TryGetValue("袭击", out var strikeAttr) && strikeAttr > 0)
                for (int i = 0; i < strikeAttr; i++) _grantedStrikeAmounts.Add(1);

            CurrentFirstStrikeInvestigation = currentFirstStrikeInvestigation;
            // 【2026-09·JC051】先手临时势力（白星）同样随投影还原（联机客户端卡面靠它显示）
            CurrentFirstStrikeStrength = currentFirstStrikeStrength;
            // 【B-JC123-1】快照是权威态 ⇒ 全量赋值（不写"为真才保留"）
            CovertPowerSuppressed = covertPowerSuppressed;
        }

        // ---------- 伤害/创伤 ----------
        private int _damage = 0;
        public int Damage
        {
            get => _damage;
            internal set => _damage = Math.Max(0, value);
        }

        /// <summary>
        /// 【创伤模型改造·2026-11-16 用户裁定】创伤＝卡上「创伤标志」的**个数**（派生视图，不另存字段）。
        ///
        /// 改前是独立计数 `_trauma`（与伤害并列相加后与防御比），改后是**标志**：每个标志让防御上限 -1
        /// （见 `RebuildAttributeFields`）。两者在"仅由伤害与创伤致死"这一场景下结果等价——
        /// `伤害 ≥ 上限(＝防御−创伤)` ⟺ `伤害 + 创伤 ≥ 防御`——所以死亡判据读起来仍是老的加法式，
        /// 但**绝不能两边同时算**（防御已含创伤削减，判据里再加一次创伤就是重复计数，会提前判死）。
        ///
        /// setter 语义＝**把标志个数设为该值**（不是增量），供快照还原与"移除 N 点创伤"使用；
        /// 它**不触发**属性重算 —— 调用方改完必须自己 `RebuildAttributeFields()`（`ResetTrauma`/`TakeTrauma`
        /// 已内置，`CardManager` 的还原路径随后会直写 `CurrentDefense`）。
        /// </summary>
        public int Trauma
        {
            get => _counters != null && _counters.TryGetValue(TraumaMarkCounter, out int n) ? n : 0;
            internal set => SetTraumaMarks(value);
        }

        /// <summary>把「创伤标志」个数设为 <paramref name="value"/>（0 ⇒ 摘掉该标志条目）。</summary>
        private void SetTraumaMarks(int value)
        {
            if (_counters == null) return;
            value = Math.Max(0, value);
            if (value == 0) _counters.Remove(TraumaMarkCounter);
            else _counters[TraumaMarkCounter] = value;
        }

        // ---------- 关联关系 ----------
        public CardInstance AttachedTo { get; set; }
        public List<CardInstance> AttachedCards { get; set; } = new List<CardInstance>();
        public CardInstance SealedBy { get; set; }
        public List<CardInstance> SealedCards { get; set; } = new List<CardInstance>();

        /// <summary>
        /// 【JC119 守秘人】本卡**因宿主离场而从封印回手**时记录**封印它的那张宿主卡 UID**
        /// （"刚刚由于封印效果回到手牌的牌"）——死亡触发的"展示并免费打出其中一张"据此识别候选。
        /// 生命周期：宿主离场连带回手时置位；该卡**离开手牌**（打出/弃掉/移动）时清除。
        /// </summary>
        public string ReturnedFromSealHostUid { get; set; }
        internal DeathEventVersion LastSealReturnEvent { get; set; }

        // ---------- 死亡事件（纯数据事件字段，由 Controller 在规则判定后触发，Model 不自触发）----------
        // 注：使用普通委托字段（非 event）以便 Controller 层在死亡判定后显式触发；
        //     订阅方仍通过 += 订阅，但触发权收口于 Controller。
        public Action<CardInstance> OnDeath;

        // ============================================================
        // 构造函数
        // ============================================================
        public CardInstance(BaseCardData template, string customUid = null)
        {
            _baseTemplate = template;   // 印刷面；`Template` 是"转变后优先"的计算属性
            UID = customUid ?? Guid.NewGuid().ToString();

            // 默认值：无防御
            CurrentDefense = -1;

            // 只有 PlayerTemplate 不为空时才从模板读取能力值
            if (PlayerTemplate != null)
            {
                CurrentInvestigation = PlayerTemplate.Investigation;
                CurrentStrength = PlayerTemplate.Strength;
                CurrentPower = PlayerTemplate.Power;
                // 【XQ 批1】印刷防御覆盖值一并清掉——它是"直到回合结束"的临时状态，
                // 离场（回手/进墓地/被封印）或重新构造时都不该继承。时效到期时也会清一次，
                // 但离场路径不经过时效表，故在此兜底。
                PrintedDefenseOverride = -1;
                CurrentDefense = PlayerTemplate.Defense >= 0 ? PlayerTemplate.Defense : -1;
                // 初始化当前子类型集合：拷贝模板静态 SubCategories（后续持续效果可追加运行时子类型）
                foreach (var s in PlayerTemplate.SubCategories) CurrentSubCategories.Add(s);
            }

            // 【2026-09 修复·秘社批次实测暴露】`MagicDomains` 原先**只在 `ResetToBaseValues`（进场路径）**里
            // 从模板拷入 ⇒ 尚未进过争夺区的实例（牌库/手牌/墓地中的牌）领域列表是**空**的：
            //  · `DeckSearchFilter` 的 `领域:…` 段（MSJC016②"墓地中的目标【死】领域角色牌"）永远匹配不上；
            //  · 任何"按领域筛选牌库/墓地/手牌的牌"的效果都会静默失败。
            // 按"模板固有 + 运行期授予"统一重建（`RebuildDomains` 已处理 `-1` 哨兵与"领域被抑制"两种情形）。
            RebuildDomains();
        }

        // ============================================================
        // 能力值计算
        // ============================================================
        public void ResetToBaseValues(bool isFirstPlayer)
        {
            if (PlayerTemplate == null) return;
            RebuildAttributeFields();
            RebuildDomains();
        }

        /// <summary>按"7c 账本 ＋ 7e 叠加层"重建全部属性字段（`Current*`）；清零形态（JC028）保持全 0。</summary>
        internal void RebuildAttributeFields()
        {
            if (PlayerTemplate == null) return;
            // 【P3·K4】形态声明"不具有能力图标和防御力"（JC028「鲜血」）→ 复位也保持清零
            if (_zeroPrintedStatistics)
            {
                ApplyIconRewrites();
                CurrentInvestigation = 0;
                CurrentStrength = 0;
                CurrentPower = 0;
                CurrentFirstStrikeInvestigation = 0;
                CurrentFirstStrikeStrength = 0;
                CurrentDefense = -1;
                return;
            }
            // 【2026-10·7e】**先**从零重建改写叠加层（只依赖"印刷 ＋ 7c 账本"，不碰账本），
            // 再让下面的字段从 `GetAttribute`（＝账本 ＋ 叠加层）取值 ⇒ 改写结果自然进入卡面与合计。
            ApplyIconRewrites();
            // 【2026-10 用户口径·层级计算】**7 种属性各自独立**：4 基础（调查/战斗/势力/防御）
            // ＋ 3 先手（先手调查/先手战斗/先手势力）。
            // **基础值里不再折入印刷的先手值**——先手属性在层序（层0→7a→7b→7c→7d→7e）**之后**
            // 才加到"用于对抗的那条属性"上（`AreaStatsCalculator.ValueOf` 是唯一加算点，
            // 卡面 UI 复用同一函数 ⇒ 显示与结算同口径）。
            CurrentInvestigation = PlayerTemplate.Investigation;
            CurrentStrength = PlayerTemplate.Strength;
            CurrentPower = PlayerTemplate.Power;
            // 通常没有图标增减。移动、发牌时全场重算仍需刷新印刷值及防御。
            if (_grantedAttributes.Count == 0 && _iconLossAttrs.Count == 0 &&
                _rewriteAttrDelta.Count == 0 && _counters.Count == 0)
            {
                CurrentFirstStrikeInvestigation = PlayerTemplate.FirstStrikeInvestigation;
                CurrentFirstStrikeStrength = PlayerTemplate.FirstStrikeStrength;
                CurrentDefense = CalculateDefense();
                return;
            }
            CurrentInvestigation += GetAttribute("调查") + IconMarkDeltaFor("调查");
            CurrentStrength += GetAttribute("战斗") + IconMarkDeltaFor("战斗");
            CurrentFirstStrikeInvestigation = PlayerTemplate.FirstStrikeInvestigation
                + GetAttribute("先手调查") + IconMarkDeltaFor("先手调查");
            CurrentFirstStrikeStrength = PlayerTemplate.FirstStrikeStrength;

            CurrentDefense = CalculateDefense();
            // 【P1】白刀/黑星：先手战力与势力同样按"基础 + 授予"重建（保持与 调查/战斗 对称）
            // 【A14】白刀/白星标志同样计入（每个 +1）。
            CurrentFirstStrikeStrength += GetAttribute("先手战斗") + IconMarkDeltaFor("先手战斗");
            // 【2026-09·JC051 用户口径】白星＝先手势力：与上面"先手调查/先手战斗"同款重建
            // （基础 FirstStrikePower + 已授予的"先手势力"），否则授予的白星在重算后丢失、卡面/投影看不到。
            CurrentPower += GetAttribute("势力") + IconMarkDeltaFor("势力");

            // 【2026-09·JC051 卡面 UI】记录"最近一次重算时本卡控制者是否为先手玩家"：卡面按**与对抗结算
            // 同一口径**补算【先手势力】（`AreaStatsCalculator` 也是 `isFirst ? GetAttribute("先手势力") : 0`），
            // 而**不改 `CurrentPower` 的既有语义**（避免影响对抗数值与既有用例）。
            // 实例魔法领域的重建由 `ResetToBaseValues` 末尾的 `RebuildDomains()` 负责（对称 JC001 白眼机制）。
        }

        /// <summary>
        /// 是否有防御力＝**能否受伤 / 能否被分配伤害**的统一判据（`CardManager.DealDamageToInstance`、
        /// `CombatManager.IsLegalStrengthTarget`、强度窗口候选都用它把关）。
        /// 【2026-09 修复·JC027】原先只看**印刷**防御（`Defense >= 0`）⇒ 形态赋予 "1 防御力" 的附属角色
        /// （印刷无防御＝-1 哨兵）**完全无法受伤**（连"对地区所有角色造成伤害"也打不到它）。
        /// 现同时认"实例当前有防御力"（`CurrentDefense >= 0`，含 `Gain{"防御"}` 授予）——
        /// 与"原本无防御的卡获得 +N 防御力后就能承伤"的直觉一致。
        /// </summary>
        public bool HasDefense => PlayerTemplate != null && (PlayerTemplate.Defense >= 0 || CurrentDefense >= 0);

        /// <summary>【P3·K20】**魔法领域图标被抑制**（"失去所有魔法领域图标"：JC099 / JC101）：
        /// 抑制期间实例的 `MagicDomains` 为空，且 `ResetToBaseValues` 重建时也会**跳过**领域重填
        /// （否则任何一次属性重算都会把图标"复活"）。`RestoreDomains()` 精确恢复。</summary>
        public bool AreDomainsSuppressed { get; private set; }

        public void SuppressAllDomains()
        {
            if (AreDomainsSuppressed) return;
            AreDomainsSuppressed = true;
            MagicDomains.Clear();
        }

        public void RestoreDomains()
        {
            if (!AreDomainsSuppressed) return;
            AreDomainsSuppressed = false;
            RebuildDomains();
        }

        /// <summary>按"模板固有（去 -1 哨兵）+ 运行期授予"重建领域集合；抑制期间不填。</summary>
        private void RebuildDomains()
        {
            MagicDomains.Clear();
            if (AreDomainsSuppressed) return;
            var printed = PlayerTemplate?.MagicDomains;
            int count = printed?.Count ?? 0;
            for (int i = 0; i < count; i++)
            {
                var domain = printed[i];
                if ((int)domain != -1) MagicDomains.Add(domain);
            }
            foreach (var d in _grantedDomains)
                if (!MagicDomains.Contains(d)) MagicDomains.Add(d);
        }

        // ============================================================
        // 伤害/创伤管理（纯数据写入，不包含规则判定与死亡流程）
        // 注：原 HasDefense 守卫、死亡判定(CheckDeath/IsDead) 与 OnDeath 触发
        //     已上移至 Controller 层（CardManager.DealDamageToInstance / HandleDeath），
        //     本类仅负责把数值写入 Damage/Trauma 字段。
        // ============================================================
        public void TakeDamage(int amount)
        {
            if (amount == 0) return;
            if (amount > 0)
            {
                Damage += amount;
            }
            else
            {
                // 负值：减少伤害
                Damage = Math.Max(0, Damage + amount); // amount 是负数
            }
        }

        public void TakeTrauma(int amount)
        {
            if (amount <= 0) return;
            // 【创伤模型改造·2026-11-16】创伤＝标志 ⇒ 放置标志并**立刻重算防御上限**。
            // 不重算的话，本次落地后 `IsDead()` 读到的还是削减前的防御 ⇒ "创伤致死"要等到下一次
            // 任何属性重算才发生（表现为"打到 0 血量却还站在场上"）。
            Trauma += amount;
            RebuildAttributeFields();
        }

        public void ResetDamage()
        {
            Damage = 0;
        }

        public void ResetTrauma()
        {
            Trauma = 0;
            RebuildAttributeFields();   // 上限随标志一起回来（"移除所有创伤标志"后防御力必须回升）
        }

        // ============================================================
        // 死亡判定（纯查询，无副作用；由 Controller 调用以驱动死亡流程）
        // ============================================================
        public bool IsDead()
        {
            if (!HasDefense) return false;
            // 【创伤模型改造·2026-11-16】判据＝**伤害 ≥ 防御上限**，其中 `CurrentDefense` 已在
            // `RebuildAttributeFields` 里扣掉了创伤（每个「创伤标志」-1）。等价于卡文口径
            // "伤害 + 创伤 ≥ 防御"，但**不能**写成 `Damage + Trauma >= CurrentDefense`——
            // 那样创伤会被算两次（上限里减一次、判据里加一次），2 创伤的 5 防御角色会被 1 点伤害打死。
            return Damage >= CurrentDefense;
        }

        // ============================================================
        // 计数器管理（纯数据写入，不含规则判定）
        // 本类只负责字典增删；**参与属性计算的两个标志**（「防御力标志」/「创伤标志」）改完就地重算，
        // 否则卡面/承伤/死亡判据读到的还是旧上限（死亡流程仍由 Controller 负责）。
        // ============================================================
        public void AddCounter(string type, int amount = 1)
        {
            if (!_counters.ContainsKey(type)) _counters[type] = 0;
            _counters[type] += amount;
            if (AffectsComputedAttributes(type)) RebuildAttributeFields();
        }

        /// <summary>
        /// 该标志是否会改变**派生属性**（增删后必须重算 `Current*`）。
        ///  · 「防御力标志」/「创伤标志」：直接参与 `CurrentDefense`；
        ///  · **能力图标标志**（A14）：每个提供 +1 对应图标 ⇒ 参与 `Current*` 与先手总值。
        /// 其它标志（时间/锁定/推进/势力…）不参与属性，保持零开销。
        /// </summary>
        private static bool AffectsComputedAttributes(string type)
            => string.Equals(type, DefenseMarkCounter, System.StringComparison.Ordinal)
            || string.Equals(type, TraumaMarkCounter, System.StringComparison.Ordinal)
            || (!string.IsNullOrEmpty(type) && IconMarkToAttribute.ContainsKey(type));

        public void RemoveCounter(string type, int amount = 1)
        {
            if (!_counters.ContainsKey(type)) return;
            _counters[type] = Math.Max(0, _counters[type] - amount);
            if (_counters[type] == 0) _counters.Remove(type);
            // 「创伤标志」被移除/搬走 ⇒ 上限回升（不重算的话，被"移除所有创伤标志"救回来的角色
            // 卡面与判据都还停在削减后的上限）。
            // 【A14】能力图标标志被移除/搬走 ⇒ 对应图标数回落（`Current*` 与先手总值同步）。
            if (AffectsComputedAttributes(type)) RebuildAttributeFields();
        }

        /// <summary>移除卡上所有指示物（含「防御力标志」/「创伤标志」⇒ 一并重算防御上限）。
        /// 调用方若随后还要直写 `Current*`（快照还原／离场复位），重算结果会被覆盖，无害。</summary>
        public void ClearCounters()
        {
            _counters.Clear();
            RebuildAttributeFields();
        }

        // ============================================================
        // 【转变·2026-11-08 用户口径】同一张卡换成另一面
        // ------------------------------------------------------------
        // 口径："转变是卡**直接变为另一张卡**（例：MSJZ02 → ZHMSJZ02），失去原来的效果、获得新的效果；
        // 再次转变则**变回原来的卡**。" —— 所以这里存的是"双面账本"，不是"替换实例"：
        // · `_baseTemplate` 是印刷面（构造时定，永不改）；
        // · `_transformTemplate` 是转变后的一面（未转变为 null）。
        // `Template` 取值时优先后者 ⇒ 效果/卡名/费用/类别/分数一次全切。
        // 角色／附属切换时推进版本并重置能力次数，秘社沿用现有版本；三者均保留所有标志。
        // ============================================================

        /// <summary>把这张卡转到 <paramref name="form"/> 那一面。返回值＝是否真的发生了改变。</summary>
        public bool ApplyTransform(BaseCardData form)
        {
            if (form == null) return false;
            if (ReferenceEquals(_transformTemplate, form)) return false;
            // 【JZ065·2026-11-26】`RefreshAfterTemplateChange` 末尾会 bump 版本号，而 bump 又会
            // 强制"变回原卡"（见 `AdvanceVersion`）⇒ 这一次必须让它跳过，否则刚转过去就弹回来。
            _applyingTransform = true;
            try
            {
                _transformTemplate = form;
                RefreshAfterTemplateChange();
            }
            finally { _applyingTransform = false; }
            return true;
        }

        /// <summary>变回印刷面（"转变卡再次转变则变回原来的卡"）。</summary>
        public bool RevertTransform()
        {
            if (_transformTemplate == null) return false;
            // 【JZ065·2026-11-27 线上复现】状态触发的"本局只触发一次"记账必须跟着回退一起清：
            // 不清的话，变回原卡后**再也没有机会**再次满足条件（实测：转变 → 翻面 → 翻回 → 再封印三张，
            // 卡停在印刷面永远不变）。秘社与玩家卡同一口径——回退就是"这一次形态状态作废并重开"。
            ResetFiredStateTriggers();
            _transformTemplate = null;
            RefreshAfterTemplateChange();
            return true;
        }

        /// <summary>【JZ065·2026-11-26】`ApplyTransform` 那一次 bump 期间跳过"版本号变动⇒回退"。</summary>
        private bool _applyingTransform;

        /// <summary>【JZ065·2026-11-26】回退过程自身的闸门（回退会再走 `RefreshAfterTemplateChange`）。</summary>
        private bool _revertingTransform;

        /// <summary>
        /// 版本号变动引发的**强制回退**（JZ065：转变面不是"永久形态"，一离开那个状态就作废）。
        ///
        /// 与 <see cref="RevertTransform"/> 的区别：**不二次 bump 版本号**——本次 bump 由外层
        /// `AdvanceVersion` 负责，本方法只把模板账本清回印刷面并刷新派生字段（子类别/属性/领域），
        /// 否则一次翻面会变成"版本号 +2"，`IsTargetLost` 的版本比对与指示物消失钩子都要跟着跑两遍。
        /// </summary>
        private void RevertTransformOnVersionChange()
        {
            if (_transformTemplate == null) return;
            _revertingTransform = true;
            try
            {
                // 同 `RevertTransform`：回退即"重开形态状态"，状态触发记账一并清掉。
                ResetFiredStateTriggers();
                _transformTemplate = null;
                RefreshAfterTemplateChange(advanceVersion: false);
            }
            finally { _revertingTransform = false; }
            Godot.GD.Print($"[CardInstance] ↩ 版本号变动 ⇒ 变回原卡：{PlayerTemplate?.CardName}（{PlayerTemplate?.UID}）");
        }

        /// <summary>
        /// 【CQ005·2026-11-30 用户裁定】**成为 <paramref name="form"/> 的复制品**（只改本实例，不改任何模板）。
        ///
        /// 做的事：按 `PlayerCardData.CloneForCopy` 造一份"**卡名/编号/独有卡名是自己的**、其余是目标的"副本 →
        /// 换到 `Template` → 走 `RefreshAfterTemplateChange` 重建子类别/领域/属性并重注册持续与触发。
        /// **不动**：卡上标志、伤害/创伤、横置、朝向、控制者、所在区、结附/封印关系、版本号（除刷新派生字段那一次自增）。
        ///
        /// `retainedAbility`：卡文「**且仍然具有此能力**」＝复制后仍保留**正在结算的这一条**能力
        /// （否则目标的效果表会把"成为复制品"自己覆盖掉，复制只能做一次）。
        /// </summary>
        public bool ApplyCopyOf(PlayerCardData form, EffectData retainedAbility)
        {
            if (form == null) return false;
            // "卡名与编号保留自己"里的**编号＝模板编号**（`CQ005_huanshenglingmakeximu`），
            // 不是引擎内的实例身份 `UID`（`inst_N`）——后者本来就不随模板走，无需也不该抄进来。
            string keepName = PlayerTemplate?.CardName ?? UID;
            string keepUid = PlayerTemplate?.UID ?? UID;
            // 独有卡名同样**不复制**：取**印刷面**（自己）的独有身份，而不是目标的。
            var own = BaseTemplate as PlayerCardData;
            var copy = form.CloneForCopy(keepName, keepUid,
                own?.UniqueField, own?.IsUnique ?? false);
            if (retainedAbility != null)
            {
                // 幂等：目标就是自己那张模板时，副本里**已经**带着这一条（否则会出现两条同 ID 效果）。
                bool already = false;
                foreach (var e in copy.EffectDataList)
                    if (ReferenceEquals(e, retainedAbility)) { already = true; break; }
                if (!already) copy.EffectDataList.Add(retainedAbility);
                _copyRetainedEffectId = retainedAbility.EffectId ?? "";
            }
            else _copyRetainedEffectId = null;

            // 自选已存在的复制面时，副本编号仍是自己。保留用于重建副本的真实来源编号。
            if (!ReferenceEquals(form, _copyTemplate)) _copySourceTemplateUid = form.UID ?? "";
            // `RefreshAfterTemplateChange` 末尾会自增版本号，而自增又会触发"转变面强制回退"
            // （见 `AdvanceVersion`）⇒ 这一次必须让它跳过，否则转变中的卡复制后会被弹回印刷面。
            _applyingTransform = true;
            try
            {
                _copyTemplate = copy;
                RefreshAfterTemplateChange();
            }
            finally { _applyingTransform = false; }
            Godot.GD.Print($"[CardInstance] 🎭 成为复制品：{copy.CardName}（{UID}）← 模板 {form.UID}"
                + $"（{copy.SubCardName}；{copy.CategoryFlag}；防御 {copy.Defense}；"
                + $"{copy.EffectDataList.Count} 条效果）");
            return true;
        }

        /// <summary>清除复制品（离场复位用；**不发事件、不刷版本号**，纯账本回印刷面）。</summary>
        public bool ClearCopy()
        {
            if (_copyTemplate == null) return false;
            _copyTemplate = null;
            _copySourceTemplateUid = "";
            _copyRetainedEffectId = null;
            RefreshAfterTemplateChange();
            return true;
        }

        /// <summary>
        /// 快照还原专用：客户端按服务端下行的"复制来源模板 UID ＋ 保留效果 ID"重建同一份复制品模板。
        /// 与 <see cref="ApplyCopyOf"/> 的差别＝**不发事件、不刷版本号、不重注册**
        /// （本方法只在 `CardManager.RebuildFromRef` 的纯覆盖段里调用）。
        /// </summary>
        internal void RestoreCopyProjection(PlayerCardData form, EffectData retainedAbility)
        {
            if (form == null)
            {
                _copyTemplate = null;
                _copySourceTemplateUid = "";
                _copyRetainedEffectId = null;
                return;
            }
            var selfForm = BaseTemplate as PlayerCardData;
            var copy = form.CloneForCopy(PlayerTemplate?.CardName ?? UID, PlayerTemplate?.UID ?? UID,
                selfForm?.UniqueField, selfForm?.IsUnique ?? false);
            if (retainedAbility != null)
            {
                bool already = false;
                foreach (var e in copy.EffectDataList)
                    if (ReferenceEquals(e, retainedAbility)) { already = true; break; }
                if (!already) copy.EffectDataList.Add(retainedAbility);
                _copyRetainedEffectId = retainedAbility.EffectId ?? "";
            }
            else _copyRetainedEffectId = null;
            _copySourceTemplateUid = form.UID ?? "";
            _copyTemplate = copy;
            // 子类别/领域/属性由紧随其后的快照字段覆盖（`RebuildFromRef` 的运行时字段段），此处不再自算，
            // 否则"先算一遍再被覆盖"会白白触发一次属性重算。
        }

        /// <summary>
        /// 快照还原专用：只改账本、**不发事件、不刷版本号**（客户端重建时本来就在覆盖权威态）。
        /// <paramref name="baseForm"/> 为 null 时保留现有印刷面。
        /// </summary>
        internal void RestoreTemplateProjection(BaseCardData baseForm, BaseCardData transformForm)
        {
            if (baseForm != null) _baseTemplate = baseForm;
            _transformTemplate = transformForm;
        }

        /// <summary>
        /// 换面后的实例状态刷新。
        ///
        /// 必须显式重建的项：子类别（两面子类别不同，如【仙灵】⇄ 非仙灵）、魔法领域、基础属性/防御、先手值。
        /// **不清**的项：卡上指示物/标志、伤害/创伤、结附与封印关系、控制者、所在区
        /// —— 规则上它还是同一张卡，转个面不该把身上的东西抖掉。
        ///
        /// 【⑯·2026-11-11 用户裁定"转变目前并没有经过任何测试，可以改"】属性一律走 `RebuildAttributeFields`
        /// 而不是在这里裸赋模板值。旧写法直接 `CurrentDefense = PlayerTemplate.Defense` ⇒ 换面会把
        /// 已授予的「防御」属性（`GetAttribute("防御")`）、「防御力标志」加算、图标改写**一并抹掉**
        /// （实测 ZHJZ065 转完防御力仍是 0，当场满足 0 ≥ 0 的死亡判据而暴毙）。
        /// 改成同一重建口径后，"换面"与"其它任何一次属性重算"结果一致。
        /// </summary>
        private void RefreshAfterTemplateChange(bool advanceVersion = true)
        {
            int? faceUpFieldVersion = CaptureFaceUpFieldVersion();
            CurrentSubCategories.Clear();
            if (PlayerTemplate != null)
                foreach (var s in PlayerTemplate.SubCategories) CurrentSubCategories.Add(s);
            RebuildDomains();
            RebuildAttributeFields();

            // 【⑯·2026-11-11】引擎侧重注册必须在广播**之前**：新面的持续/静止规则（含动态防御力）
            // 先就位，`Transformed` 广播引出的光环重算与死亡复查才拿得到正确的当前防御力。
            // 否则 ZHJZ065 这类"印刷防御 0、靠持续规则撑起来"的卡会在换面瞬间被自己的 0 防御判死。
            AfterTemplateSwap?.Invoke(this);

            // 【JZ065·2026-11-26】`advanceVersion:false` 只有"版本号变动引发的强制回退"用：
            // 那一次 bump 由外层 `AdvanceVersion` 负责，这里再 bump 就成了一次事件两次版本号。
            if (advanceVersion && CouncilTemplate == null) AdvanceVersion();
            OnStateChanged?.Invoke(this, CardChangeKind.Transformed);
            if (advanceVersion && CouncilTemplate == null && faceUpFieldVersion.HasValue)
                FaceUpFieldVersionAdvancedHook?.Invoke(this, faceUpFieldVersion.Value);
        }

        /// <summary>换面时清空静止规则标记（旧面的静态规则不得残留到新面）。唯一调用方＝`CardManager.TransformCard`。</summary>
        internal void ClearStaticFlagsForTransform() => _staticFlags.Clear();

        // ============================================================
        // 常规重置(回合重置步骤调用)
        // ============================================================
        /// <summary>
        /// 常规重置(回合重置步骤调用):解除横置。
        /// 规则：所有暗藏者在不受其他效果影响时均可被常规重置解除横置（与正常角色一致）；
        /// 仅被特定效果标记为"不可重置"的卡才跳过。本方法为纯状态清零，不含该判定，
        /// 判定由调用方(回合重置逻辑)在需要时负责。
        /// </summary>
        public void Untap()
        {
            // 统一走 SetTapped 事件链，避免绕过 TappedChanged 导致持续效果（JC068 阿格斯封锁）不同步。
            // 注意：当前无调用者；回合重置实际走 CardManager.UntapAll（亦经 SetTapped）。
            SetTapped(false);
        }

        // ============================================================
        // 状态清理（进入手牌/卡组时调用；翻面/现身穿 preserveTapped:true 时保留横置）
        // ============================================================
        /// <param name="preserveTapped">
        /// 【需求·翻面保留横置】true＝**保留** `IsTapped` 不清零，供"翻面 / 现身 / 效果翻面"路径使用
        /// （角色横置翻面后仍横置、重置翻面后仍重置，正→背/背→正一致）；其余属性/指示物/运行期授予照常重置。
        /// 默认 false＝离场（进手牌/墓地/牌库/得分/秘社等）时横置一并清零，与既有行为一致。
        /// </param>
        public string ChosenSubCategory { get; set; } = "";
        public int? RememberedPrintedCost { get; internal set; }
        public MagicDomain? RememberedMagicDomain { get; internal set; }
        private int _lastMarkerTurn = -1;
        public int ExtraSacrificedCount { get; set; } = -1;
        public bool NoteFirstMarkerThisTurn(int turn)
        { bool first = _lastMarkerTurn != turn; _lastMarkerTurn = turn; return first; }
        public int StateResetSerial { get; private set; }
        public void ResetToBaseState(bool preserveTapped = false)
        {
            StateResetSerial++;
            _lastMarkerTurn = -1;
            ExtraSacrificedCount = -1;
            ChosenSubCategory = "";
            RememberedPrintedCost = null;
            RememberedMagicDomain = null;
            // 清除伤害和创伤
            Damage = 0;
            Trauma = 0;

            // 清除状态
            if (!preserveTapped) IsTapped = false;   // 翻面/现身传 true 以保留横置状态
            IsSealed = false;
            IsAttached = false;
            IsSeal = false;   // 重置时清除封印卡标记
            IsSealedFaceDown = false;   // 【P2】离场/回手即不再是封印卡，背面标记一并清除
            IsPlanFaceDown = false;     // 【秘密计划】离场/回手即不再是秘密计划（再次打出由玩家重新选正面/背面）
            HasGuard = false;
            SetCovert(false);       // 暗藏只存在于场上,离开时解除(经 SetCovert 发 CovertChanged 事件)
            ExtraCostPaid = false;  // 重新进入手牌/卡组时重置额外费用支付态

            // 清除计数器
            _counters.Clear();

            // 清除持续/修正效果动态授予（离场时还原）
            _grantedKeywords.Clear();
            // 【2026-11-01】"失去关键字直到回合结束"的压制也属运行期状态：离场即失效
            // （否则同一张牌换个地区后仍被按着，且时效项到期时白跑一次）。
            _suppressedKeywords.Clear();
            _grantedIcons.Clear();
            _grantedAttributes.Clear();
            // 【R12·失去层】与运行期授予同属"离场即失效"：不给这里清，一张被 XQ030 抹掉黑白刀的角色
            // 回手/进墓地后再进场会带着旧的失去层（`EffectEngine.ReapplyIconSuppressions` 的卫生步也会清，
            // 但那条只在有抑制源在册时跑 —— 单靠它等于把正确性押在"来源还在不在"上）。
            _iconLossAttrs.Clear();
            _grantedStrikeAmounts.Clear();   // 【2026-11·K13】授予的袭击逐条账本随离场清空
            _grantedDomains.Clear();
            // 【2026-09 修复·秘社批次实测暴露】`_grantedDomains` 清空后必须**立刻按模板重建** `MagicDomains`，
            // 否则该实例的领域列表会被清成空（只有再次进争夺区走 `ResetToBaseValues` 才会填回）——
            // 于是"从墓地/牌库/手牌按领域筛牌"的效果在**卡离开争夺区之后**全部失效
            // （实测：MSJC016②"墓地中的目标【死】领域角色牌"零候选）。`RebuildDomains` 会跳过"领域被抑制"态。
            RebuildDomains();
            // 【P3·K4】"被改写掉的子类别"同属运行期状态：离场一并清零（下方按模板重建当前集合）
            _suppressedSubCategories.Clear();
            // 【P3·K4】实例级形态（JC027/JC028）同属运行期状态：离场复位即还原为印刷形态
            _categoryOverride = CardCategory.None;
            _nameOverride = null;
            _printedEffectsSuppressed = false;
            _zeroPrintedStatistics = false;
            _formEffects = null;
            // 【CQ005·2026-11-30 用户裁定】"成为复制品"同样是**只属于本实例的在场状态**：
            // 离场（回手/进墓地/进牌库…）即作废，回印刷面。必须在下面按模板重建子类别**之前**清，
            // 否则会把复制品目标的子类别带出场地。
            _copyTemplate = null;
            _copySourceTemplateUid = "";
            _copyRetainedEffectId = null;

            // 重置当前子类型集合：清空后恢复为模板静态 SubCategories（移除运行时授予的如"吸血鬼"）
            CurrentSubCategories.Clear();
            if (PlayerTemplate != null)
                foreach (var s in PlayerTemplate.SubCategories) CurrentSubCategories.Add(s);

            // 清除静止/禁止标记（D19-⑦：离场/封印时清位，防止状态泄漏）
            _staticFlags.Clear();

            // 清除临时能力值（恢复为基础值，先手加成由调用者决定）
            if (PlayerTemplate != null)
            {
                CurrentInvestigation = PlayerTemplate.Investigation;
                CurrentStrength = PlayerTemplate.Strength;
                CurrentPower = PlayerTemplate.Power;
                // 【XQ 批1】印刷防御覆盖值一并清掉——它是"直到回合结束"的临时状态，
                // 离场（回手/进墓地/被封印）或重新构造时都不该继承。时效到期时也会清一次，
                // 但离场路径不经过时效表，故在此兜底。
                PrintedDefenseOverride = -1;
                // 【⑯ 动态防御力】离场/封印同样清掉"防御力等于…"的基准覆盖（该持续效果随离场失效）
                DynamicDefenseOverride = -1;
                CurrentDefense = PlayerTemplate.Defense >= 0 ? PlayerTemplate.Defense : -1;
                CurrentFirstStrikeInvestigation = PlayerTemplate.FirstStrikeInvestigation;
            // 【2026-09·JC051】先手临时势力（白星）：复位到印刷值
                CurrentFirstStrikeStrength = PlayerTemplate.FirstStrikeStrength;
            }

            // 注意：结附关系(AttachedCards/AttachedTo)与封印关系(SealedCards/SealedBy)的清除
            // 在此【不再处理】——其单一真相源是 ZoneManager 的 detach 逻辑（离开区域时按规则处置），
            // 本方法只负责卡自身状态字段的清零，避免与 ZoneManager 重复管理关系造成漂移。
            // 若未来出现"不经由 ZoneManager 移动"的特殊入口，需在此补兜底，但目前所有离场均走 ZoneManager。

            // 重置区域（由调用者设置）
            // CurrentZone 和 ZoneDetailId 由调用者设置
        }
    }
}
