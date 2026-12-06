using Godot;
using Script.Enums;
using Script.Game.Entities;

namespace Script.Manager
{
    /// <summary>
    /// 【JZ 批C1·2026-11-10】**迟缓**（卡面括注：「该角色横置进场」）。
    ///
    /// 判据唯一收口本类——`ZoneManager.MoveToArea`（唯一进场出口）调用
    /// <see cref="ShouldEnterTapped"/>，决定是否把刚进场的角色置为横置。
    /// 与"进场即死 / 领袖 / 独有 / 道途"那几个进场规则同一层级（都是"进场那一刻的规则性状态"），
    /// 但**时机更早**：必须早于 `EnterTrigger` 广播（进场触发应当看到"已横置"）。
    ///
    /// 为什么不能只看 `HasKeyword`：`CardInstance.HasKeyword` **只读运行期授予**，
    /// 印刷在卡面上的迟缓（`KeywordEffects.Slow()` 落进模板 `ContinuousGrants`）不在其中
    /// ⇒ 必须并联 `CardInstance.HasActiveKeyword`（模板层）。
    /// 为什么不能只看模板：JZ017② 是"**本地区所有【死】角色获得迟缓**"＝光环**运行期授予**，
    /// 那一刻模板上没有该词条。两条通道**并联**（与光环筛 `AuraFilterKeyword` 的判定同款），
    /// 不是"二选一"，也不是"哪个优先"。
    ///
    /// ⚠ 只对**角色**生效：附属/地区/秘社没有横置语义，写了迟缓也不该被横置
    /// （`CardCategory.Character` 判定以**卡类别**为准，暗藏者也是角色卡，走同一个 `CategoryFlag`）。
    /// </summary>
    public static class SlowKeywordRule
    {
        /// <summary>关键字字面量（卡库统一用「迟缓」，勿另造「缓慢」等别名）。</summary>
        public const string Keyword = "迟缓";

        /// <summary>该实例此刻是否具有「迟缓」（模板固有 ∪ 运行期授予）。只判关键字，不判类别。</summary>
        public static bool HasSlow(CardInstance card)
            => card?.HasActiveKeyword(Keyword) == true;

        /// <summary>卡类别是否为角色（暗藏者是"翻面的角色卡"，`CategoryFlag` 仍是 Character）。</summary>
        private static bool IsCharacter(CardInstance card)
        {
            if (card?.PlayerTemplate == null) return false;
            return (card.PlayerTemplate.CategoryFlag & CardCategory.Character) != 0;
        }

        /// <summary>
        /// 进场那一刻是否应当横置。只做判定、不改状态（唯一消费点 `ZoneManager.MoveToArea`）。
        /// 已横置的卡重复进场也照常返回 true（调用方 `SetTapped` 同值短路，不重复广播）。
        /// </summary>
        public static bool ShouldEnterTapped(CardInstance card)
            => card != null && IsCharacter(card) && HasSlow(card);

        /// <summary>
        /// 进场落点执行：需要横置则横置并返回 true（供日志/测试断言）。
        /// 调用方必须**已**把卡放进争夺区、并已跑完 `FireMoved`（光环重算），
        /// 且**尚未**广播 `EnterTrigger`。
        /// </summary>
        public static bool ApplyOnEntry(CardInstance card)
        {
            if (!ShouldEnterTapped(card)) return false;
            card.SetTapped(true);
            GD.Print($"[ZoneManager] 🐢 迟缓：{card.PlayerTemplate?.CardName} 横置进场（地区 {card.ZoneDetailId}）");
            return true;
        }
    }
}
