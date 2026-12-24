using Godot;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;

namespace Script.Manager
{
    /// <summary>
    /// 目标丢失校验链（目标系统·丢失规则，2026-08-07）。
    /// 统一收口"结算前目标是否仍合法"的判断，玩家卡(TargetRule)与效果系统(TargetSpec)
    /// 经 ITargetDesc 共用此链，无需关心数据来源。
    ///
    /// 规则覆盖（取自需求）：
    ///  ① 角色离场/翻面 → 丢失
    ///  ② 暗藏者离场/翻面 → 丢失
    ///  ③ 角色或暗藏者目标，翻面仍丢（正面→背面 COVERT / 背面→正面 UNCOVER 任一方向均判丢失）
    ///  ④ 附属离开原附属区 → 丢失
    ///  ⑤ 封印离开原封印区 → 丢失
    ///  ⑥ 本地区限定，来源移动 → 丢失（仅 desc.IsLocalZone 为 true 的卡/效果才判）
    ///  ⑦ 目标获屏障 → 非法被反击（实现上等同丢失）
    ///  ⑧ 以墓地内卡为目标，目标离墓地 → 丢失
    ///  ⑨ 以手牌卡为目标，目标离手牌 → 丢失
    /// 以上规则可经新增 checker 扩展，调用方不感知。
    ///
    /// 注意：本类只判定"是否仍合法"，不负责"丢失后怎么处置"（进墓地/不结算/部分跳过），
    /// 那是调用方（TurnManager.ResolveEntryTargetIsLost / EffectEngine.Instance.ValidateTargetAtResolve）按 ResolveKind 决定的事。
    ///
    /// 关于"结算前属性变化"（控制者变化/子类别获得失去）：本类不再做方向性过程记忆判定
    /// （不记"曾经是友方/曾经是人类"），一律按**结算那一刻**的状态判。
    ///
    /// 🔴 **纠正一处过期注释（2026-11-11 查证）**：这里曾写"子类别变更由 BumpVersion 覆盖"，与实现相反——
    /// `CardInstance` 的子类别授予/撤销路径**明确不调 `BumpVersion`**（`Grant("SubCategory")` 与
    /// `RemoveSubCategory` 两处注释：*"子类别合法性由 `TargetValidity.Check` 结算时实时复检"*，2026-08-15 JC030 定案）。
    /// 所以子类别这一维**永远不会**走到 `IsTargetLost` 的第②段（版本号比对），
    /// 它必须由本类的 `NotCurrentSubCategory / StaticSubCategory / CurrentSubCategory` 分支在结算复检（第③段）里接住。
    /// 换句话说：**本类在"子类别"这一维上是主判定，不是补充判定**，改这几个分支等于改规则。
    /// （翻面、实际离场等会变版；夺控不变版，按 `TargetSnapshot.SourceControllerId` 快照和目标当前操控者比敌我。）
    /// </summary>
    public static class TargetValidity
    {
        /// <summary>注入的 PlayerManager 引用（由 GameInitializer 在装配时赋值）。
        /// 用于"条件式限制"（如 AttachedToCharacterIfNoMind）在取目标阶段评估"资产区是否具【心】"等打出时状态。
        ///
        /// 【批次 2·多对局隔离】本字段是**进程级兜底**：一个服务端进程同时跑多场对局时，它只会指向"最后构造的那一局"。
        /// 因此所有生产调用点都应显式传入本局的 PlayerManager（见 `CheckRestrictions`/`Check` 的 `pm` 形参，
        /// 由 `CardManager.PlayerManagerRef` / `TurnManager.PlayerManagerRef` 提供）；本字段仅服务于未注入的旧路径与单测。</summary>
        public static PlayerManager PlayerManagerRef;

        /// <summary>
        /// 入栈时【来源】快照（结算复检的比较基准）。由 TurnManager.CaptureTargetSnapshot 在目标锁定入栈时记录。
        ///
        /// 设计（2026-08-11 定稿）：只记录"来源侧"的两项基准，不再记录目标侧属性快照——
        /// 目标自身的属性变化（控制者/子类别/朝向/离场）已由 D16 版本号方案统一覆盖，
        /// 这里只需保留那些"版本号刷不到"的比较基准：
        ///  · SourceZoneDetailId —— 规则⑥"本地区"：以【效果发动时所在地区】为唯一基准；
        ///  · SourceControllerId —— Friendly/Enemy：以【效果发动时来源控制者】为基准，
        ///    这样来源自己事后被夺控也不改变入栈时确定的敌我关系。
        /// 原 ControllerId / SubCategories（目标侧快照）已随方向性记忆判定一并删除。
        /// </summary>
        public readonly struct TargetSnapshot
        {
            /// <summary>入栈时【来源(自身)地区】快照，规则⑥"本地区"的唯一比较基准。null=未记录。</summary>
            public readonly string SourceZoneDetailId;
            /// <summary>入栈时【来源控制者】快照，Friendly/Enemy 的比较基准。-1=未记录。</summary>
            public readonly int SourceControllerId;
            public TargetSnapshot(string sourceZoneDetailId, int sourceControllerId = -1)
            {
                SourceZoneDetailId = sourceZoneDetailId;
                SourceControllerId = sourceControllerId;
            }
        }

        /// <summary>
        /// 校验结算前目标是否仍合法。
        /// </summary>
        /// <param name="source">效果/卡牌来源（用于本地区/控制者判定）。</param>
        /// <param name="target">当前目标实例。</param>
        /// <param name="desc">目标描述（TargetRule 或 TargetSpec）。</param>
        /// <param name="snapshot">目标入栈时快照；用于"结算前变化"类（控制者/子类别）判定。为 null 则跳过此类判定（兜底场景）。</param>
        /// <param name="pm">本对局的 PlayerManager（**多对局隔离**：由调用方传入；null 时退回进程级 `PlayerManagerRef` 兜底）。</param>
        /// <returns>(仍合法?, 丢失原因)。</returns>
        public static (bool valid, TargetLossReason reason) Check(
            CardInstance source, CardInstance target, ITargetDesc desc, TargetSnapshot? snapshot = null,
            PlayerManager pm = null)
        {
            // 【S03·薄适配】结算复检＝"用入栈快照造上下文 → 统一评估"。
            // 不再保留独立实现：快照为空时 `Resolution` 工厂退回来源当前值，与旧行为逐字一致。
            var ctx = TargetEvaluationContext.Resolution(source, pm,
                snapshotZoneDetailId: snapshot?.SourceZoneDetailId,
                snapshotControllerId: snapshot?.SourceControllerId ?? -1);
            return Evaluate(desc, target, ctx);
        }

        /// <summary>
        /// 【S03·单一评估入口】判"这个实例是否满足这份目标声明"。取目标／发动／结算三个阶段共用，
        /// 差异**全部**由 <paramref name="ctx"/> 表达，不再按阶段各写一套：
        ///  ① 敌我/屏障基准：`ctx.SourceControllerId`（结算＝入栈快照，来源事后被夺控不改结论）；
        ///  ② 本地区基准：`ctx.SourceZoneDetailId`（结算＝发动地快照；null/空＝该阶段不判本地区）；
        ///  ③ 仅取目标阶段求值的条件式限制（`AttachedToCharacterIfNoMind` 的【心】）在 `Resolution` 剔除；
        ///  ④ 屏障只在"被指定为目标"时生效（`ctx.IsTargeting=false`＝群体枚举，`MassTargetPool` 用）。
        /// `SpecAlt` 是**整条**声明的 OR（卡文"目标……或……"两侧条件不同）；`KindAlt` 只换大类，层次不同。
        /// </summary>
        public static (bool valid, TargetLossReason reason) Evaluate(
            ITargetDesc desc, CardInstance target, in TargetEvaluationContext ctx)
        {
            if (desc == null) return (false, TargetLossReason.Illegal);
            var primary = EvaluateOne(desc, target, ctx);
            if (primary.valid) return primary;
            // 【P3·复合目标限制】`SpecAlt`＝第二条**整条**目标声明：本体整条不通过时，改用别名那条整条复检
            // （卡文"目标……或……"且两侧条件不同，如 JC043「结附于秘社**或**本地区」）。
            if (desc is TargetSpec specAltHolder && specAltHolder.SpecAlt != null)
            {
                var alt = EvaluateOne(specAltHolder.SpecAlt, target, ctx);
                if (alt.valid) return alt;
            }
            return primary;
        }

        /// <summary>
        /// 【S03】只判"大类/朝向"这一维（含 `SpecAlt` 的大类与"或暗藏者"放宽）。
        /// 供不做属性复检、只补大类复检的调用点复用（如 `EffectEngine.ValidateTargetAtResolve` 的第二次大类别判），
        /// 保证那一处与 `Evaluate` 的大类口径同源，而不是各自写一份 `MapInstanceToTargetKind` 比较。
        /// </summary>
        public static bool KindAccepts(ITargetDesc desc, CardInstance target)
            => desc != null
                && (CheckKind(desc, target, requireCategory: false, out _)
                    || desc is TargetSpec { SpecAlt: {} alternative }
                        && CheckKind(alternative, target, requireCategory: false, out _));

        public static string CurrentAbilityOriginArea(CardInstance source)
            => source?.CurrentZone == CardZone.SealedZone ? source.SealedBy?.ZoneDetailId : source?.ZoneDetailId;

        public static bool IsAdjacentToArea(string areaUid, string originAreaUid, AreaManager areas)
        {
            if (string.IsNullOrEmpty(areaUid) || string.IsNullOrEmpty(originAreaUid) || areas == null) return false;
            int origin = areas.GetSlotIndex(originAreaUid);
            int target = areas.GetSlotIndex(areaUid);
            return origin > 0 && target > 0 && System.Math.Abs(target - origin) == 1;
        }

        private static (bool valid, TargetLossReason reason) EvaluateOne(
            ITargetDesc desc, CardInstance target, in TargetEvaluationContext ctx)
        {
            // 0. 实例不存在 / 已移出游戏
            if (target == null || target.CurrentZone == CardZone.Exiled)
                return (false, TargetLossReason.Gone);
            if (ctx.IsTargeting && EffectEngine.Instance?.IsTargetBlockedBySourceDomain(ctx.Source, target) == true)
                return (false, TargetLossReason.Illegal);

            // 【WM018-3·2026-11-30】「所有墓地中的牌不能成为卡牌或能力的目标」。
            // 放在最前（早于大类/朝向判定）：封锁是**资格性**的，"墓地里的角色牌"连大类都不该通过。
            // 三处（取目标/发动/结算）共用本函数 ⇒ 候选里给不出、选中后被拒、结算时判丢失，三者同源。
            if (target.CurrentZone == CardZone.HeadquartersZone && target.EffectiveControllerId != ctx.SourceControllerId)
                return (false, TargetLossReason.Illegal);
            if (target.CurrentZone.IsGraveyardLike() && EffectEngine.Instance?.IsGraveyardLocked(target) == true)
                return (false, TargetLossReason.Illegal);

            // 1. 大类对应的合法区域（含翻面朝向判定）：离场或翻面都在此合一处理
            // "角色"类别校验只在取目标／发动阶段做（与候选侧 `MapInstanceToTargetKind` 同解）；
            // 结算阶段保持历史口径"区域+朝向"，因为它还要负责报出 `LeftZone`/`Covert` 这类丢失原因，
            // 且 `TargetLossTests` 一类的既有用例是拿"无模板的裸实例"断言区域的（旧行为不可无谓改动）。
            if (!CheckKind(desc, target, requireCategory: !ctx.IsResolution, out var kindReason))
                return (false, kindReason);

            // 1.5 【XQ 批C·2026-10-31】「结附在**另一个**目标角色上」⇒ 目标不得是本卡当前的结附宿主。
            // 与取候选侧（`TurnManager.AppendAreaZoneCandidates`）同一口径；放在这里是为了兜住
            // "取目标时合法、结算前宿主变了"的竞态（附属被别人重新结附到同一张卡上）。
            if (desc is TargetSpec tsExcludeHost && tsExcludeHost.ExcludeAttachHost
                && ctx.Source != null && ctx.Source.AttachedTo != null && target == ctx.Source.AttachedTo)
            {
                GD.Print($"⚑ [目标复检] 目标 {target.PlayerTemplate?.CardName} 是本卡的当前结附宿主 ⇒ 不合法（卡文要求『另一个』）");
                return (false, TargetLossReason.Illegal);
            }

            // 2. 本地区限定（规则⑥）：以【ctx 给的地区基准】为唯一基准（结算＝发动地快照，2026-08-11 定稿）。
            //    语义：效果发动时来源所在的那个地区是唯一基准；之后只判断【目标】是否仍在该地区，
            //    不再判断【来源(发动角色)】的地区——效果发动后即与发动角色分离，发动角色去哪（如回手牌）
            //    不影响本地区判定的结果。基准为空＝该阶段不判本地区（旧 `Check` 在无快照时即如此）。
            if (desc.IsLocalZone)
            {
                string snapZone = ctx.SourceZoneDetailId;
                if (!string.IsNullOrEmpty(snapZone) && target.ZoneDetailId != snapZone)
                    return (false, TargetLossReason.OutOfLocalZone);
            }

            if (desc is TargetSpec { AdjacentToSourceArea: true }
                && !IsAdjacentToArea(target.ZoneDetailId,
                    ctx.IsResolution && !string.IsNullOrEmpty(ctx.SourceZoneDetailId)
                        ? ctx.SourceZoneDetailId : CurrentAbilityOriginArea(ctx.Source),
                    ctx.PlayerManager?.EffectEngineRef?.TurnManagerRef?.AreaManagerRef))
                return (false, TargetLossReason.OutOfLocalZone);

            // 3. 合法性丧失（规则⑦·屏障）：**已在 CheckRestrictions 开头统一判定**（三阶段共用，见 IsBarrierBlocking），
            //    此处不重复实现。`ctx.IsTargeting` 决定"群体枚举"是否受屏障约束（2026-11-10·E1）。

            // 4. 精筛条件（方案 B·单一真相源）：Friendly/Enemy/子类别/卡名/费用… 与取目标阶段共用
            //    `CheckRestrictions`。结算阶段先剔除"仅取目标阶段"的条件式限制（【心】判定不复检）。
            System.Collections.Generic.IEnumerable<TargetRestriction> restrictions = desc.Restrictions;
            if (ctx.IsResolution) restrictions = ExcludePlayTimeOnlyRestrictions(desc.Restrictions);
            if (!CheckRestrictions(restrictions, desc.Param, target, ctx.SourceControllerId,
                    ctx.PlayerManager, ctx.IsTargeting))
                return (false, TargetLossReason.Illegal);

            // 4.5 【FIX05·2026-11-14 / S03】pile 目标的结构化 `Filter` 与候选侧同解
            //（否则"取目标时按 Filter 过滤，结算/发动却只看 Restrictions"：XQ038、XQ039）。
            if (desc is TargetSpec specFilter && !MatchesPileFilter(specFilter, target))
            {
                GD.Print($"⚑ [目标判定·{ctx.Stage}] 目标 {target.PlayerTemplate?.CardName} 不满足 Filter「{specFilter.Filter}」⇒ 不合法");
                return (false, TargetLossReason.Illegal);
            }

            return (true, TargetLossReason.None);
        }

        /// <summary>
        /// 大类判定：`Kind` 通过即过；否则若有 `KindAlt` 再试，两者都不行才失败。
        /// **命中「角色」大类的那一次**还要额外确认"真的是角色类别"——与候选侧
        /// `CardManager.MapInstanceToTargetKind` 同解（实例级形态覆盖优先：JC027"成为一个地精角色"），
        /// 否则区域里一张未结附的附属也会被当成"角色"。
        /// </summary>
        private static bool CheckKind(ITargetDesc desc, CardInstance target, bool requireCategory,
            out TargetLossReason reason)
        {
            reason = TargetLossReason.None;
            if (target == null) { reason = TargetLossReason.Gone; return false; }
            bool includeCovert = EffectiveIncludeCovert(desc);
            // 0. 无大类声明＝不约束（玩家/无目标等由调用方另判）
            if (desc.Kind == TargetKind.None && desc.KindAlt == TargetKind.None) return true;

            // 【F07】`Kind` 与 `KindAlt` 是**两个独立的备选**：各自做完整校验，任一通过即通过。
            // 旧实现把"地区大类不接受卡实例"这条守卫写成了优先级高于主分支的提前返回，
            // 于是 `Kind=Character, KindAlt=Area` 在**主分支本来就成立**时被误杀——
            // 这是把"某一种类自身的限制"错当成"整条声明的限制"。
            bool ok = CheckOneKind(desc.Kind, target, includeCovert, requireCategory, out var primaryReason);
            reason = primaryReason;
            if (ok) return true;
            if (desc.KindAlt == TargetKind.None) return false;

            if (CheckOneKind(desc.KindAlt, target, includeCovert, requireCategory, out var altReason))
            {
                reason = TargetLossReason.None;
                return true;
            }
            // 两个都不成立：主分支不是"种类不符"时优先报主分支（更具体），
            // 否则报第二分支的原因（玩家看到"不是目标角色"比"不是地区"更贴近卡文）。
            if (reason == TargetLossReason.None || reason == TargetLossReason.Illegal) reason = altReason;
            return false;
        }

        /// <summary>单个大类的完整校验：地区槽位限制 → 区域／朝向 → （按阶段）角色类别。</summary>
        private static bool CheckOneKind(TargetKind kind, CardInstance target, bool includeCovert,
            bool requireCategory, out TargetLossReason reason)
        {
            reason = TargetLossReason.None;
            if (kind == TargetKind.None) return false;

            // 地区大类（`TargetKind.Area`）指的是**地区槽位**，不是"在争夺区里的某张卡"。
            // 旧实现靠 `MapInstanceToTargetKind` 永不返回 Area 来保证"角色不能当地区目标"；
            // 这里把这条判据显式写出来，避免"区域相同就都算地区"的误判（JC014 机动）。
            if (kind == TargetKind.Area && IsPlayerOrCouncilCard(target))
            {
                reason = TargetLossReason.Illegal;
                return false;
            }

            var zoneCheck = CheckZoneAndFace(target, kind, includeCovert);
            if (!zoneCheck.valid)
            {
                reason = zoneCheck.reason;
                return false;
            }
            if (requireCategory && kind == TargetKind.Character && !CharacterCategoryOk(target, includeCovert))
            {
                reason = TargetLossReason.Illegal;
                return false;
            }
            return true;
        }

        /// <summary>该实例是不是"玩家卡 / 秘社卡"（而不是地区槽位）。</summary>
        private static bool IsPlayerOrCouncilCard(CardInstance target)
            => target.PlayerTemplate != null || target.CouncilTemplate != null;

        /// <summary>"角色"这一大类是否真的落在角色类别上（候选侧 `MapInstanceToTargetKind` 的同一口径）。</summary>
        private static bool CharacterCategoryOk(CardInstance target, bool includeCovert)
        {
            if (includeCovert && target.IsCovert) return true;      // "角色或暗藏者"
            if ((target.CategoryFlagOverride & CardCategory.Character) != 0) return true;   // 形态覆盖优先
            return (target.EffectiveCategoryFlag & CardCategory.Character) != 0;
        }

        /// <summary>
        /// "角色或暗藏者"有两处表达：正规是 `IncludeCovert`，历史包袱是往 `Filter` 里写"或暗藏者"
        /// （JC003 两者都写）。非 pile 的 `Filter` 不参与结构化筛选（里面是自然语言），故这里只做定向兼容。
        /// </summary>
        private static bool EffectiveIncludeCovert(ITargetDesc desc)
        {
            if (desc.IncludeCovert) return true;
            if (desc is TargetSpec ts && !TargetZonePool.IsZonePileSpec(ts)
                && !string.IsNullOrEmpty(ts.Filter) && ts.Filter.Contains("暗藏者"))
                return true;
            return false;
        }

        /// <summary>
        /// 【P3·屏障】该目标是否"因屏障而不能被该来源指定为目标"。
        /// 规则文本：拥有屏障的卡**不能被敌方卡牌或能力指定为目标**（己方来源不受限制）。
        /// 屏障来源两类：① `CardInstance.HasGuard`（由 `Gain{"屏障"}` / `SetGuard` 设置，如 JC017）；
        /// ② 运行期授予的关键字 `屏障`（`KeywordEffects.Barrier()`，如 JC073 的"获得屏障"），以及卡面固有声明。
        /// <paramref name="sourceController"/> &lt;= 0（来源控制者未知）时**不拦**，避免把"无法判定敌我"误判为非法。
        /// </summary>
        public static bool IsBarrierBlocking(CardInstance target, int sourceController)
        {
            if (target == null) return false;
            if (sourceController <= 0) return false;                     // 来源控制者未知 → 不判
            if (target.ControllerId == sourceController) return false;    // 己方来源不受屏障限制
            // 只有场上正面卡可凭印刷词条提供屏障。明确跨区授予的屏障（如 XG023 保护墓地牌）仍有效。
            bool onField = target.CurrentZone is CardZone.AreaZone or CardZone.AttachedZone or CardZone.CouncilZone;
            bool guarded = target.HasGuard || (onField ? target.HasActiveKeyword("屏障") : target.HasKeyword("屏障"));
            return guarded && !target.IsKeywordSuppressed("屏障");
        }

        public static bool BlocksTargeting(CardInstance target, int sourceController)
            => (target?.CurrentZone == CardZone.AreaZone && target.HasActiveKeyword("不能被指定为目标"))
                || IsBarrierBlocking(target, sourceController);

        /// <summary>剔除"仅取目标阶段"类限制（结算复检跳过），返回剩余限制列表。</summary>
        private static System.Collections.Generic.List<TargetRestriction> ExcludePlayTimeOnlyRestrictions(
            System.Collections.Generic.IEnumerable<TargetRestriction> restrictions)
        {
            var list = new System.Collections.Generic.List<TargetRestriction>();
            if (restrictions == null) return list;
            foreach (var r in restrictions)
            {
                // 条件式限制（【心】判定）仅在取目标阶段评估，结算复检跳过
                if (r == TargetRestriction.AttachedToCharacterIfNoMind) continue;
                list.Add(r);
            }
            return list;
        }

        /// <summary>
        /// 目标【精筛条件】统一判定（方案 B 单一真相源，2026-08-11）。
        /// 取目标阶段（CardManager.MatchesRule）与结算复检阶段（TargetValidity.Check）共用本方法，
        /// 保证"能选中的目标"与"结算时仍合法的目标"用同一份逻辑；新增限制只需在此加一个 case。
        ///
        /// 【不含大类粗筛】：大类判定由各调用方按自身语义负责——
        ///  · MatchesRule 用 MapInstanceToTargetKind（互斥映射，适合拖拽期快速筛候选）；
        ///  · Check 用 CheckZoneAndFace（按区域+朝向，含 IncludeCovert 放宽，适合结算期精确判定）。
        /// 若在此重复做 MapInstanceToTargetKind 粗筛，会导致"可对暗藏者生效(IncludeCovert=true)"的效果
        /// 在结算时被误判丢失（暗藏者映射为 Covert ≠ Character），故本方法刻意不碰大类。
        ///
        /// 【LocalZone 不在此判】：本地区的比较基准在两个阶段不同（取目标=来源当前地区、结算=发动地快照），
        /// 故本方法遇 LocalZone 直接跳过，由调用方各自处理（Check 内规则⑥即为结算侧实现）。
        /// </summary>
        /// <param name="restrictions">限制集合（AND 关系，全部满足才通过）。</param>
        /// <param name="param">限制参数（部分限制共用，按 '|' 分段，见各 case 注释）。</param>
        /// <param name="t">被判定的目标实例。</param>
        /// <param name="sourceController">敌我判定基准控制者（取目标=来源当前控制者；结算=入栈来源控制者快照）。</param>
        /// <param name="pm">本对局的 PlayerManager（**多对局隔离**：由调用方传入；null 时退回进程级 `PlayerManagerRef` 兜底）。</param>
        /// <summary>
        /// 【2026-11-01】多条限制共用同一个 `Param` 时的**分段匹配**：`Param="灵体|角色"` 按 '|' 切开，
        /// 任一段命中即通过（`HasKeyword` 命中"灵体"、`StaticSubCategory` 命中"角色"，各自只认自己那段）。
        ///
        /// 为什么用"任一段"而不是"按限制顺序取第 i 段"：同一个限制在不同卡上可能是第 0 段也可能独占整串
        /// （`Param="人类"` 无 '|'），按序取段一旦某张卡多写/少写一个限制就会**静默错位**；
        /// 而"灵体"不是子类别、"角色"不是关键字 ⇒ 两侧天然互斥，任一段命中即等价于正确分段。
        /// </summary>
        private static bool MatchesAnySegment(string param, System.Func<string, bool> match)
        {
            if (string.IsNullOrWhiteSpace(param)) return false;
            if (param.IndexOf('|') < 0) return match(param.Trim());
            foreach (var seg in param.Split('|'))
            {
                var s = seg?.Trim();
                if (string.IsNullOrEmpty(s)) continue;
                if (match(s)) return true;
            }
            return false;
        }

        /// <summary>
        /// 【2026-11-01·梦魇族群②/颂亡者②】`StaticSubCategory` 的**类别回退**：
        /// 卡文写"…的**角色牌**"说的是**类别**（`CardCategory`），不是 `SubCategories`（那里面是"人类/法师"）。
        /// 只认这三个卡文里当名词用的类别词；其余词（人类/城市/梦境…）照旧只查子类别，拼错仍 fail-closed。
        /// </summary>
        private static bool MatchesCategoryWord(CardInstance t, string word)
        {
            Script.Enums.CardCategory? want = word switch
            {
                "角色" => Script.Enums.CardCategory.Character,
                "附属" => Script.Enums.CardCategory.Attachment,
                "事务" => Script.Enums.CardCategory.Sorcery,
                _ => null,
            };
            if (want == null) return false;
            return (t.EffectiveCategoryFlag & want.Value) != 0;
        }

        /// <summary>
        /// 【FIX05·2026-11-14】非争夺区堆目标（墓地/手牌/资产/附属/秘社/封印）的**结构化 `Filter`** 判定。
        ///
        /// 为什么需要单独一条：`TargetZonePool`（候选侧）**消费** `TargetSpec.Filter`，而
        /// `ActivateEligibility.IsLegalActivateTarget` 与 `TargetValidity.CheckOne`（权威/结算复检）
        /// 此前只查 `Restrictions` ⇒ 「候选里按 Filter 过滤、发动与结算时却放行任意同类卡」。
        /// XQ038 用户反馈即此：墓地里的**事务/附属**以及敌方墓地角色都能被当作"你的墓地角色牌"。
        ///
        /// 缺省**只**对 pile 目标生效；StructuredFilter显式声明的场上目标也走同一判定。争夺区目标上存量的 `Filter` 里有用自然语言写的特例
        /// （如「或暗藏者」「敌方非人类且印刷费用≥3的角色」），那是给别处读的，不是 `DeckSearchFilter` 语法；
        /// 无条件套用会把它们 fail-closed 判死。pile 目标的 Filter 则全部是 `DeckSearchFilter` 结构语法
        /// （候选侧已按同一实现过滤），两边必须同解。
        /// </summary>
        public static bool MatchesPileFilter(TargetSpec spec, CardInstance target)
        {
            if (spec == null || target == null) return spec == null;
            if (string.IsNullOrWhiteSpace(spec.Filter)) return true;
            if (!spec.StructuredFilter && !TargetZonePool.IsZonePileSpec(spec)) return true;   // 争夺区目标：保持既有行为
            return DeckSearchFilter.Matches(spec.Filter, target);
        }

        public static bool CheckRestrictions(
            System.Collections.Generic.IEnumerable<TargetRestriction> restrictions,
            string param, CardInstance t, int sourceController, PlayerManager pm = null,
            bool isTargeting = true)
        {
            if (t == null) return false;
            // 【P3·屏障】规则文本："不能被敌方卡牌或能力指定为目标"。
            // 收口在此处 = 取目标阶段（CardManager.MatchesRule/MatchesSpec）与结算复检（Check）共用同一实现，
            // 因此"先被指定为目标、之后才获得屏障"的情形在结算复检时自然判为目标不合法（用户补充规则）。
            // 判定基准：源控制者已知（>=1）且与目标控制者不同 → 视作"敌方来源"；源控制者未知(-1)时不拦（避免误伤）。
            //
            // 🔴【2026-11-10·E1】`isTargeting` 区分"**被指定为目标**"与"**按条件扫集合**"：
            //   屏障的规则原文只拦"被指定为目标"，**不拦**群体/不取对象效果（"所有位于本地区的角色"
            //   并没有指定谁为目标）。旧实现在这里无条件判屏障 ⇒ `MassTargetPool.Collect` 枚举集合时
            //   把敌方屏障角色剔掉，"消灭所有角色"打不到屏障角色（用户实测 XQ007 圣水）。
            //   群体池调用时传 `isTargeting:false`；单目标取目标/多目标槽/结算复检一律保持 `true`。
            if (isTargeting && BlocksTargeting(t, sourceController))
            {
                GD.Print($"[目标] {t.PlayerTemplate?.CardName} 不能被玩家{sourceController}的效果指定");
                return false;
            }
            if (restrictions == null) return true;
            param = param ?? string.Empty;
            foreach (var res in restrictions)
            {
                switch (res)
                {
                    case TargetRestriction.None:
                        break;
                    case TargetRestriction.UniqueCard:
                        if (!DeckSearchFilter.IsUnique(t)) return false;
                        break;
                    case TargetRestriction.Friendly:
                        if (t.ControllerId != sourceController) return false;
                        break;
                    // 【P3·复合目标限制】目标须是**结附于秘社**的附属（JC043 的一条；另一条用 `LocalZone`）。
                    case TargetRestriction.HostIsCouncil:
                        if (t.AttachedTo == null || CardManager.MapInstanceToTargetKind(t.AttachedTo) != TargetKind.Council)
                        {
                            GD.Print($"⛔ [HostIsCouncil] 目标 {t.PlayerTemplate?.CardName} 未结附于秘社 → 不合法");
                            return false;
                        }
                        break;
                    case TargetRestriction.SealedOnFriendlyCouncil:
                        if (!TargetZonePool.IsSealedOnCouncilOf(t, sourceController)) return false;
                        break;
                    case TargetRestriction.HostIsEnemyCouncil:
                        if (t.AttachedTo?.CurrentZone != CardZone.CouncilZone || sourceController <= 0
                            || t.AttachedTo.EffectiveControllerId <= 0 || t.AttachedTo.EffectiveControllerId == sourceController)
                            return false;
                        break;
                    // 【P3·复合目标限制】目标须是**直接结附于地区**的附属（无宿主；JC043 的另一条
                    // 与 `LocalZone` 组合＝"结附于本地区的附属"，与"结附于该地区角色的附属"区分开）。
                    case TargetRestriction.AttachedToArea:
                        if (t.AttachedTo != null)
                        {
                            GD.Print($"⛔ [AttachedToArea] 目标 {t.PlayerTemplate?.CardName} 结附于卡（非地区）→ 不合法");
                            return false;
                        }
                        break;
                    case TargetRestriction.Enemy:
                        if (t.ControllerId == sourceController) return false;
                        break;
                    case TargetRestriction.CurrentSubCategory:
                        // 【XQ 批M】读**有效类别**（含拥有者级改写，XQ015）：`HasSubCategory` 是单一入口，
                    // 直接读 `CurrentSubCategories` 会漏掉外部改写 ⇒ "显示是吸血鬼、判定仍是人类"。
                    if (!MatchesAnySegment(param, t.HasSubCategory)) return false;
                        break;
                    case TargetRestriction.StaticSubCategory:
                        // 【2026-11-01 用户实测·梦魇族群②/颂亡者②】两个口径缺口：
                        //  ① 真实卡数据的 `SubCategories` 只有"人类/法师/城市"这类词，**从来没有"角色"**
                        //     ⇒ `StaticSubCategory("角色")` 恒 false，"墓地中有合法目标但按钮永远灰"。
                        //     卡文写"…的**角色牌**"说的是**类别**，故这里在子类别之外补一层类别回退
                        //     （角色/附属/事务，读 `EffectiveCategoryFlag`）。
                        //  ② `Param="灵体|角色"` 让两条限制共用一个参数（HasKeyword 取第 0 段、本限制取第 1 段），
                        //     但这里原先按**整串**比对 ⇒ 恒 false。改为按 '|' 分段，任一段命中即通过。
                        if (!MatchesAnySegment(param, s =>
                                t.HasStaticSubCategory(s) || MatchesCategoryWord(t, s))) return false;
                        break;
                    case TargetRestriction.CardName:
                        if (t.PlayerTemplate?.CardName != param
                            && t.CouncilTemplate?.CardName != param) return false;
                        break;
                    case TargetRestriction.SubCardName:
                        if (t.PlayerTemplate?.SubCardName != param) return false;
                        break;
                    case TargetRestriction.NotStaticSubCategory:
                        // "非某类别"：目标静态 SubCategories 含 Param 即不通过（如"非人类"）。
                        // 与 CostAtLeast 共用 param 时，按 '|' 分段：第0段为本限制的参数（如"人类"）。
                        if (t.HasStaticSubCategory(param.Split('|')[0])) return false;
                        break;
                    case TargetRestriction.NotCurrentSubCategory:
                        // 【P3·K4】"非某类别"的**实例口径**（当前实际子类别，含运行期授予与"被改写掉的类别"）。
                        // 用户 2026-09 口径：卡文只写"人类/非人类"的读实例；写"**印刷类别**为人类"的才读模板。
                        // 与 CostAtLeast 共用 param 时，按 '|' 分段：第0段为本限制的参数（如"人类"）。
                        if (t.HasSubCategory(param.Split('|')[0])) return false;
                        break;
                    case TargetRestriction.CovertOrFaceDownSecretPlan:
                        if (!CardManager.IsCovertOnFieldForPaidReveal(t)
                            && !(t.CurrentZone == CardZone.AttachedZone && t.IsPlanFaceDown
                                && t.AttachedTo?.CurrentZone == CardZone.CouncilZone))
                            return false;
                        break;
                    case TargetRestriction.CovertFaceSubCategory:
                    {
                        // 【BQ037·BQ-R03 裁定】仅限本方暗藏者且其正面为指定子类别的角色牌（私密校验，不向对手泄露信息）。
                        if (!CardManager.IsCovertOnFieldForPaidReveal(t)) return false;
                        if (sourceController <= 0 || t.ControllerId != sourceController) return false;
                        var tmplFace = t.PlayerTemplate;
                        if (tmplFace == null || (tmplFace.CategoryFlag & CardCategory.Character) == 0) return false;
                        if (!MatchesAnySegment(param, t.HasStaticSubCategory)) return false;
                        break;
                    }
                    case TargetRestriction.NotHasKeyword:
                        // 【JZ-D03】**"非某词条"的实例口径**（卡文「非灵体」）：与 `HasKeyword` 同一判定
                        // （`HasActiveKeyword`＝压制层 ∪ 运行期授予 ∪ 非暗藏时的无条件印刷词条）取反。
                        // 用 `MatchesAnySegment` 以支持与其它限制共用一个 Param（`灵体|角色` 这种写法）。
                        if (MatchesAnySegment(param, t.HasActiveKeyword)) return false;
                        break;
                    case TargetRestriction.CostAtLeast:
                        // 目标静态印刷费用门槛：低于 Param（整数文本）即不通过（读 PlayerTemplate.Cost 静态数据）。
                        // 与 NotStaticSubCategory 共用 param 时，按 '|' 分段：第1段为本限制的参数（如"3"）。
                        string costParam = param.Contains("|") ? param.Split('|')[1] : param;
                        if (!Script.IO.WebSafeText.TryParseInt(costParam, out int minCost) || t.PlayerTemplate?.Cost < minCost) return false;
                        break;
                    case TargetRestriction.LocalZone:                        // 本地区：比较基准随阶段不同，交由调用方判定（结算侧见 Check 规则⑥），此处跳过。
                        break;
                    case TargetRestriction.InFriendlyCoreOrTentacleArea:
                    {
                        var zones = pm?.EffectEngineRef?.ZoneManagerRef;
                        if (zones?.IsCoreOrTentacleArea(sourceController, t.ZoneDetailId) != true) return false;
                        break;
                    }
                    case TargetRestriction.NotRegisteredCoreCharacter:
                        if (pm?.IsRegisteredCoreCharacter(t) == true) return false;
                        break;
                    case TargetRestriction.FriendlyCoreOrTentacle:
                        if (pm?.EffectEngineRef?.ZoneManagerRef?.IsFriendlyCoreOrTentacle(t, sourceController) != true) return false;
                        break;
                    case TargetRestriction.TaskArea:
                        if (t.AreaTemplate == null || (t.AreaTemplate.Category & CardCategory.Quest) == 0) return false;
                        break;
                    // ---- 【P1】新增精筛条件 ----
                    case TargetRestriction.CostAtMost:
                    {
                        // 目标静态印刷费用上限：高于 Param（整数文本）即不通过。
                        // Param 约定：单独写门槛（"2"）；与其它限制共用 Param 时按 '|' 分段取第 2 段（第 0/1 段留给
                        // NotStaticSubCategory / CostAtLeast），避免与既有约定冲突。
                        string capParam = param.Contains("|")
                            ? (param.Split('|').Length > 2 ? param.Split('|')[2] : param.Split('|')[^1])
                            : param;
                        if (!Script.IO.WebSafeText.TryParseInt(capParam, out int maxCost) || t.PlayerTemplate?.Cost > maxCost) return false;
                        break;
                    }
                    case TargetRestriction.CostAtMostByCouncilMark:
                    {
                        var parts = param.Split(',');
                        if (parts.Length != 2 || !CouncilMarks.IsCouncilMark(parts[0])
                            || !Script.IO.WebSafeText.TryParseInt(parts[1], out int extra) || extra < 0
                            || t.PlayerTemplate == null || sourceController <= 0 || pm == null)
                            return false;
                        if (t.PlayerTemplate.Cost > (long)pm.CountCouncilMarks(sourceController, parts[0]) + extra)
                            return false;
                        break;
                    }
                    case TargetRestriction.CostAtMostWithCouncilMarkBonus:
                    {
                        // 【BQ 批4B·BQ089】二段阶跃费用上限：Param = "标志名,基础上限,有标志上限"（如 "隐秘,3,5"）。
                        // 来源方秘社有 ≥1 枚指定标志时使用阶跃上限（不随标志数累加），否则使用基础上限；缺参/非法标志/无 pm 均 fail-closed。
                        string stepParam = param.Contains("|") ? param.Split('|')[^1] : param;
                        var parts = stepParam.Split(',');
                        if (parts.Length != 3 || !CouncilMarks.IsCouncilMark(parts[0].Trim())
                            || !Script.IO.WebSafeText.TryParseInt(parts[1].Trim(), out int baseCap) || baseCap < 0
                            || !Script.IO.WebSafeText.TryParseInt(parts[2].Trim(), out int bonusCap) || bonusCap < 0
                            || t.PlayerTemplate == null || sourceController <= 0 || pm == null)
                            return false;
                        int cap = pm.CountCouncilMarks(sourceController, parts[0].Trim()) > 0 ? bonusCap : baseCap;
                        if (t.PlayerTemplate.Cost > cap)
                            return false;
                        break;
                    }
                    case TargetRestriction.Tapped:
                        if (!t.IsTapped) return false;
                        break;
                    case TargetRestriction.DefenseAtLeast:
                    {
                        // 【XQ011】"防御力大于或等于 N"：读**当前**防御力（卡文没写"印刷"），
                        // `CurrentDefense < 0`（-1 无防御哨兵，附属/事务牌）一律不通过。
                        // Param 与其它限制共用时按 '|' 分段取最后一段（与 CostAtMost 同款避让约定）。
                        string defParam = param.Contains("|") ? param.Split('|')[^1] : param;
                        if (!Script.IO.WebSafeText.TryParseInt(defParam, out int minDefense)) return false;   // 拼错 fail-closed
                        if (t.CurrentDefense < 0 || t.CurrentDefense < minDefense) return false;
                        break;
                    }
                    case TargetRestriction.HasMagicDomainIcon:
                        // 实例领域优先、回退模板；印刷"-1"（无领域）视为没有图标。
                        if (!t.HasAnyMagicDomainIcon) return false;
                        break;
                    case TargetRestriction.Organization:
                    {
                        string org = t.PlayerTemplate?.Organization ?? t.CouncilTemplate?.Organization ?? "";
                        if (!string.Equals(org, param, System.StringComparison.Ordinal)) return false;
                        break;
                    }
                    case TargetRestriction.HasSealedCards:
                    {
                        // 【XQ 批B·2026-10-31】目标"身上有牌封印"（XQ045：「若有其他卡牌被封印在其上」）。
                        // 判 `SealedCards` 里至少有一张未在死亡中的卡——正在死亡的那张已按规则离场，
                        // 不能算"被封印在其上"。`SealedCards` 天然只含别的卡（宿主自身不在其中），
                        // 故卡文的"其他"不需要额外排除。
                        if (t.SealedCards == null || t.SealedCards.Count == 0) return false;
                        bool anyAlive = false;
                        foreach (var sc in t.SealedCards)
                        {
                            if (sc == null || sc.IsDying) continue;
                            anyAlive = true;
                            break;
                        }
                        if (!anyAlive) return false;
                        break;
                    }
                    case TargetRestriction.HasCounter:
                    {
                        // 【P3·K21】目标须带指定**卡上标志**（JC069「具有锁定标志的角色」）：
                        // 判定 `Counters[Param] ≥ 1`；标志名未给出（Param 空）→ 不通过（fail-closed，防拼错静默放行）。
                        if (string.IsNullOrWhiteSpace(param))
                        {
                            Godot.GD.Print("[CheckRestrictions] HasCounter 缺少 Param（标志名）→ 不通过");
                            return false;
                        }
                        // 【XQ 批M·2026-11-04】`Param="*"` ＝「带有**任意**指示物标志」（XQ021 臣服于命运
                        // 「目标**具有指示物标志**的角色、附属或暗藏者」——卡文没写具体类别，不能随便挑一个名字）。
                        // 纯「加」：其余取值路径逐字不变，空 Param 仍 fail-closed。
                        if (param.Trim() == "*")
                        {
                            bool hasAnyCounter = false;
                            foreach (var kv in t.Counters) if (kv.Value > 0) { hasAnyCounter = true; break; }
                            if (!hasAnyCounter) return false;
                            break;
                        }
                        t.Counters.TryGetValue(param.Trim(), out int counterCount);
                        if (counterCount < 1) return false;
                        break;
                    }
                    case TargetRestriction.HasKeyword:
                        // 【2026-09】"当前有效"判定：运行时授予 ∪ 非暗藏时的模板固有声明
                        // （背面朝上的卡不提供其词条 —— 见用户口径「效果只在场上提供」）。
                        // 【2026-11-01】按 '|' 分段：`Param="灵体|角色"` 时本限制取"灵体"，另一段归 StaticSubCategory。
                        if (!MatchesAnySegment(param, t.HasActiveKeyword)) return false;
                        break;
                    case TargetRestriction.HasAbilityIcon:
                    {
                        // 【秘社批次·MSJC011②】"带有［黑刀］能力图标"——初版只认「黑刀」并按**战力 > 0** 判定
                        // （用户 2026-09 口径：数据层没有图标标签、只有数值，"注意不要计算先手战力"）。
                        //
                        // 【NP60·2026-11-17】扩成**通用能力图标**筛选：`Param` ＝ 图标清单（`,`/`+`/空格 分隔＝**并集**），
                        // 判定走 `IconCountRule.CountOnCard > 0`——它读**印刷值 ＋ 授予账本**（含运行期光环/授予），
                        // 且靠 `IconToAttribute` 把「黑刀/黑眼/黑星/白眼/白刀/白星」精确折到六个属性上
                        // ⇒ 天然把「先手战斗/先手调查/先手势力」与「战斗/调查/势力」分开，
                        // 正是旧口径"不要计算先手战力"的精确化（旧实现读 `CurrentStrength` 无法区分）。
                        // 消费点：XG031④「对目标具有［黑眼］或［白眼］图标的角色造成1点创伤」。
                        // 未登记的图标名 ⇒ fail-closed（`TryParseIconList` 返回 false，绝不"跳过按 0 算"）。
                        // `|` 也按并集认：卡库对"多条件共用一个 Param"惯用 `|`（见 `MatchesAnySegment`），
                        // 这里两种分隔符都当"或"，避免 `"黑眼|白眼"` 被当成一个不存在的图标名而静默失效。
                        string iconList = (param ?? "").Trim().Replace('|', ',');
                        if (!Script.Manager.IconCountRule.TryParseIconList(iconList, out var reqIcons, out var badIcon))
                        {
                            Godot.GD.Print($"[CheckRestrictions] ⚠ 未登记的能力图标「{badIcon}」→ 不通过（fail-closed）");
                            return false;
                        }
                        if (Script.Manager.IconCountRule.CountOnCard(t, reqIcons) <= 0) return false;
                        break;
                    }
                    case TargetRestriction.AttachedToCharacterIfNoMind:
                        // 条件式：仅取目标(打出)阶段评估。资产区【无】【心】(心灵领域忠诚≥1) 时，
                        // 目标须结附于角色（AttachedTo 为角色）；有【心】时放行任意附属。
                        // 结算复检阶段此限制【跳过】（见 Check 的过滤），故这里不区分阶段、直接按实时【心】判定——
                        // 因本方法只在取目标阶段被调用（结算侧 Check 会先剔除本限制再进 CheckRestrictions）。
                        {
                            bool hasMind = HasMindDomain(sourceController, pm);
                            if (hasMind) break;  // 有【心】→ 放行
                            // 无【心】→ 目标必须"结附于角色"：宿主存在、且为玩家卡（PlayerTemplate 非空）、且类别含 Character。
                            // 秘社宿主 PlayerTemplate 为 null（用 CouncilTemplate），地区附属 AttachedTo 为 null，均应拦截。
                            var host = t.AttachedTo;
                            bool attachedToCharacter = host != null
                                && host.PlayerTemplate != null
                                && (host.PlayerTemplate.CategoryFlag & CardCategory.Character) != 0;
                            if (!attachedToCharacter)
                                return false;
                        }
                        break;
                    default:
                        Godot.GD.Print($"[CheckRestrictions] 未实现的 TargetRestriction={res}，暂视为不通过");
                        return false;
                }
            }
            return true;
        }

        /// <summary>
        /// 按大类判定目标是否仍在合法区域、朝向是否正确（翻面=丢失）。
        /// 覆盖规则 ①②③④⑤⑧⑨。
        /// </summary>
        private static (bool valid, TargetLossReason reason) CheckZoneAndFace(
            CardInstance target, TargetKind kind, bool includeCovert = false)
        {
            switch (kind)
            {
                    case TargetKind.Character:
                    // 【JC121·2026-11-27】"角色"也接受**以附属形式结附于角色、但保留角色资格**的卡
                    // （空鸣御守结附形态：住在附属区，按卡面声明 `CharacterWhileAttached` 仍是角色本体）。
                    // 判据与候选侧同一个 `CardManager.IsAttachedCharacterQualified`，不另写一份。
                    if (target.CurrentZone == CardZone.AttachedZone)
                    {
                        if (!CardManager.IsAttachedCharacterQualified(target))
                            return (false, TargetLossReason.LeftZone);
                        if (!includeCovert && target.IsCovert) return (false, TargetLossReason.Covert);
                        return (true, TargetLossReason.None);
                    }
                    // 角色须正面在争夺区（AreaZone 且未翻面成暗藏）；翻面(正面→背面)即丢失
                    // includeCovert=true 时放宽：角色"或"暗藏者均合法（仅校验区域，不校验朝向）。
                    if (target.CurrentZone != CardZone.AreaZone)
                        return (false, TargetLossReason.LeftZone);
                    if (!includeCovert && target.IsCovert)
                        return (false, TargetLossReason.Covert);
                    return (true, TargetLossReason.None);

                case TargetKind.Covert:
                    // 包括仍在地区附属区的暗藏者。解除暗藏后即丢失。
                    if (!CardManager.IsCovertOnFieldForPaidReveal(target))
                        return (false, TargetLossReason.Uncover);
                    return (true, TargetLossReason.None);

                case TargetKind.Attachment:
                    // 地区附属潜伏后不具备附属目标资格，秘密计划不受影响。
                    if (CardManager.IsStandaloneAreaAttachment(target)) return (true, TargetLossReason.None);
                    if (target.CurrentZone != CardZone.AttachedZone)
                        return (false, TargetLossReason.LeftZone);
                    if (target.IsCovert) return (false, TargetLossReason.Covert);
                    return (true, TargetLossReason.None);

                case TargetKind.Seal:
                    // 封印须仍在封印区
                    if (target.CurrentZone != CardZone.SealedZone)
                        return (false, TargetLossReason.LeftZone);
                    return (true, TargetLossReason.None);

                case TargetKind.Asset:
                    if (target.CurrentZone != CardZone.AssetZone)
                        return (false, TargetLossReason.LeftZone);
                    return (true, TargetLossReason.None);

                case TargetKind.Council:
                    if (target.CurrentZone != CardZone.CouncilZone)
                        return (false, TargetLossReason.LeftZone);
                    return (true, TargetLossReason.None);

                case TargetKind.StackCard:
                    if (target.CurrentZone != CardZone.Stack)
                        return (false, TargetLossReason.LeftZone);
                    return (true, TargetLossReason.None);

                case TargetKind.Graveyard:
                    // 规则⑧：以墓地内卡为目标
                    if (!target.CurrentZone.IsGraveyardLike())
                        return (false, TargetLossReason.LeftZone);
                    return (true, TargetLossReason.None);

                case TargetKind.Hand:
                    // 规则⑨：以手牌卡为目标
                    if (target.CurrentZone != CardZone.Hand)
                        return (false, TargetLossReason.LeftZone);
                    return (true, TargetLossReason.None);

                case TargetKind.Area:
                    // 地区槽位：地区牌一般不翻面/获屏障，按存在性；若未来需细化再扩展
                    if (target.CurrentZone != CardZone.AreaZone)
                        return (false, TargetLossReason.LeftZone);
                    return (true, TargetLossReason.None);

                case TargetKind.Player:
                case TargetKind.None:
                default:
                    // 玩家/无目标：不判区域丢失
                    return (true, TargetLossReason.None);
            }
        }

        /// <summary>判定某控制者资产区是否具【心】（心灵领域忠诚 ≥ 1）。取目标阶段的条件式限制评估用。
        /// pm = 本对局的 PlayerManager（多对局隔离）；null 时退回进程级 `PlayerManagerRef`（旧路径/单测兜底）。</summary>
        private static bool HasMindDomain(int controllerId, PlayerManager pm = null)
        {
            pm ??= PlayerManagerRef;
            if (pm == null || controllerId < 0)
            {
                // 【P0·缺依赖要吵出来】条件式限制的求值必须拿到"本局" PlayerManager；两端任一装配漏注入都会
                // 得到与服务端相反的结果（历史上客户端就是因此把"有【心】"判成"无【心】"）。故这里显式告警，
                // 不再静默按"不满足"处理而无人察觉。
                Godot.GD.PushWarning("[TargetValidity] 条件式限制需要本局 PlayerManager，但调用方未传参且未注入 " +
                    "TargetValidity.PlayerManagerRef → 本次按【不满足】判定（请检查装配：生产路径应由 " +
                    "CardManager.PlayerManagerRef / 客户端 ClientMatchView 注入）");
                return false;
            }
            var loyalty = pm.GetDomainLoyalty(controllerId);
            return loyalty.TryGetValue(MagicDomain.Mind, out int v) && v >= 1;
        }
    }
}
