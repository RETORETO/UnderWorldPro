using Godot;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;

namespace Script.Manager
{
    /// <summary>
    /// 【传闻·2026-11-09 用户口径】关键词「**传闻**」的语义唯一收口。
    ///
    /// 用户原话：「触发效果，带传闻的卡**被效果从手牌或卡组丢弃进墓地**时触发，
    /// 以场上一个角色为目标，墓地这张卡封印到该角色身上。」
    ///
    /// 分工（别在这里写第二套）：
    ///  · 触发形态（时机 / 目标 / 动作）＝`KeywordEffects.Famous()` 的数据模板，
    ///    由 `TriggerRegistry` 的"卡面固有关键词"通道合成实例 ⇒ 与普通触发走**完全相同**的管线
    ///    （生效区 → 排序窗 → 入堆叠 → 让过 → 结算），不存在"关键词特判直接结算"的第二条路；
    ///  · 本类只提供两个**判定**：这张卡算不算传闻、这次进墓地算不算"从手牌/牌库进来"。
    ///
    /// 为什么来源区判定不能就地写成 `card.CurrentZone`：触发时机是 `OnEnterGraveyard`，
    /// 广播时卡**已经在墓地**（`MoveToGraveyard` 先改区、再 `FireMoved`、最后发触发），
    /// 用实时区判定等于"恒为墓地"⇒ 门禁形同虚设。唯一可用的依据是发点带上来的
    /// `TriggerContext.PreviousZone`（进墓地**之前**所在的区）。
    /// </summary>
    public static class FamousKeywordRule
    {
        /// <summary>关键词名（卡面文本就是这两个字）。</summary>
        public const string Keyword = "传闻";

        /// <summary>该卡此刻是否具有【传闻】（运行期授予 ∪ 卡面固有；背面朝上的暗藏者不提供卡面固有）。</summary>
        public static bool HasFamous(CardInstance card) => card != null && card.HasActiveKeyword(Keyword);

        /// <summary>
        /// 【WM095·2026-11-30】"这张牌**现在**算不算传闻牌"的**唯一判定**（印刷 ∪ 前提成立 ∪ 外部授予）。
        ///
        /// 为什么需要第三个来源：WM095 午夜电台「持续：所有**你拥有**的梦境、梦魇和幽灵牌获得【传闻】」
        /// 是**跨卡授予**，既不进卡自己的模板（`HasInherentKeyword` 看不到），
        /// 也不进它的运行期账本（那本账由 `ReevaluatePrereqs` 按**自身**声明维护）。
        /// 判定委托 `EffectEngine.HasGrantedLegend`（唯一的跨卡授予查询）。
        ///
        /// 三分支顺序即语义：运行期账本（在场卡，已按前提重算）→ 卡面固有且前提成立
        /// （场外卡没有账本，只能现算 `PrereqSpec`）→ 外部授予。
        ///
        /// 消费点必须**都**走这里，不要再各写一套（否则"触发器认、封印不认"这类分叉会静默发生）：
        ///  · `ZoneManager.MoveToGraveyard`（记录入墓前是传闻牌的事实）；
        ///  · `TriggerRegistry.CollectInherentKeywordTriggers`（被授予的传闻要能真的触发）。
        /// </summary>
        public static bool HasEffectiveFamous(CardInstance card)
        {
            if (card == null) return false;
            var ee = Script.Manager.EffectEngine.Instance;
            if (card.HasActiveKeyword(Keyword)) return true;         // 在场卡：运行期账本已含前提结果
            if (HasInherentFamous(card, ee)) return true;            // 卡面固有（尊重 PrereqSpec）
            return ee?.HasGrantedLegend(card) == true;               // 外部授予（WM095）
        }

        internal static bool IsFamousAbility(EffectData effect)
            => effect?.Timing == EffectTiming.OnEnterGraveyard && effect.CollectOnInherentKeyword;

        internal static bool WasFamousAtGraveyardOrigin(CardInstance card)
        {
            if (HasEffectiveFamous(card)) return true;
            if (card == null || card.IsCovert || card.IsPlanFaceDown || card.IsKeywordSuppressed(Keyword)) return false;
            var engine = EffectEngine.Instance;
            if (engine?.IsTextBlank(card) == true) return false;
            // 兼容直接声明传闻触发模板的卡牌（XG022），并检查其前提。
            foreach (var effect in card.EffectiveEffects)
                if (IsFamousAbility(effect) && (engine == null || engine.EvaluatePrereq(card, effect))) return true;
            return false;
        }

        /// <summary>
        /// **卡面固有**的【传闻】是否成立——**并且尊重该持续条目的前提**。
        ///
        /// 为什么不能直接用 `HasActiveKeyword` / `HasInherentKeyword`：这两个入口只看
        /// "模板里有没有一条 `ContinuousGrants` 授予这个词"，**不看那条持续效果的前提**。
        /// 而卡面上「**【隐秘】**传闻」（WM006/016/033/050/066/073 等）正是
        /// "秘社有【隐秘】标志时才算有这个关键词"（`PrereqSpec.Kind = CouncilMark`）——
        /// 用 `HasActiveKeyword` 会让这些卡在**没有隐秘标志时照样触发传闻**（多触发一半的场合，且不报错）。
        ///
        /// 判定复用 `EffectEngine.EvaluatePrereq`（前提的唯一判据），不另写一套计数逻辑。
        /// `ee == null`（极端降级）⇒ 按老口径只看声明（不静默拒绝）。
        /// </summary>
        public static bool HasInherentFamous(CardInstance card, EffectEngine ee)
        {
            // 【2026-11-10 泛化】前提判定已收口到 `InherentKeywordRule`，对所有卡面固有关键词一视同仁。
            // 保留本方法名是为了不破坏既有调用方与 `FamousKeywordTests` 的门禁，但不再各自扫一遍模板。
            return InherentKeywordRule.HasActiveInherentKeyword(card, Keyword, ee);
        }

        /// <summary>
        /// `EffectData.EnterGraveyardFromZones` 的匹配（空清单＝不限）。
        /// 只认 `PreviousZone`；名单里出现不认识的区名时按"不匹配"处理（fail-closed，不静默放行）。
        /// </summary>
        public static bool MatchesEnterGraveyardFromZones(EffectData template, TriggerContext ctx)
        {
            if (template == null || string.IsNullOrWhiteSpace(template.EnterGraveyardFromZones)) return true;
            if (ctx?.PreviousZone == null) return false;      // 来源区未知 ⇒ 不收（不能默认放行）
            var zone = ctx.PreviousZone.Value;
            foreach (var raw in template.EnterGraveyardFromZones.Split(',', '，'))
            {
                var name = raw.Trim();
                if (name.Length == 0) continue;
                if (ParseZoneName(name) == zone) return true;
            }
            return false;
        }

        /// <summary>
        /// 传闻接受效果送墓和卡牌要求的弃牌代价，排除恢复步骤手牌上限及普通搬运。
        /// 两者均读取入墓事件记录的事实，规则弃牌沿同一弃牌出口也不会混入。
        /// </summary>
        public static bool MatchesGraveyardEntryCause(TriggerContext ctx)
            => ctx is { GraveyardByEffect: true } or { GraveyardCause: GraveyardEntryCause.DiscardCost };

        /// <summary>区名 → `CardZone`；不认识的名字落到 `Exiled`（不会与任何真实来源区相等）。</summary>
        public static CardZone ParseZoneName(string name) => name switch
        {
            "手牌" => CardZone.Hand,
            "牌库" => CardZone.Deck,
            "墓地" => CardZone.Graveyard,
            "争夺区" or "场上" => CardZone.AreaZone,
            "附属区" => CardZone.AttachedZone,
            "封印区" => CardZone.SealedZone,
            "资产区" => CardZone.AssetZone,
            "计分区" => CardZone.ScoreZone,
            "秘社区" => CardZone.CouncilZone,
            "堆叠" => CardZone.Stack,
            _ => CardZone.Exiled,
        };
    }
}
