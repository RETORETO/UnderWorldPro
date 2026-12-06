using Godot;
using Script.Data.Cards;

namespace Cards.Script.CouncilCards.BQ
{
    /// <summary>
    /// MSBQ04_tianwenshanzhuang（天闻山庄）—— 秘社卡**数据占位**（`秘社-宗门`）。
    ///
    /// 卡文（来源 文档/附件/Card.xml，简体段）：
    /// 持续：构筑时你的牌组中只能包含任意一个颜色派系和中立派系的牌。
    /// 持续：若你具有【先手标志】，则在进行隐秘对抗时你所展示的牌获得+1。
    /// 行动，2，横置：检视目标玩家的手牌，或检视目标暗藏者，或检视目标秘密计划。
    /// 初始手牌：6
    ///
    /// 当前状态：**仅 `.tres` 数据**（卡文 / 构筑限制 / 初始手牌 / 副名已入库），
    /// `ActivationOptions` 与持续、触发通道**尚未实现**。
    /// 该卡登记在 `Script/Tests/CouncilEffectAuditTests.PendingCards`；
    /// 实现效果后**必须**从该表移除，并同步 `效果台账/秘社卡.md`。
    /// </summary>
    [GlobalClass]
    public partial class MSBQ04_tianwenshanzhuang : CouncilCardData
    {
        public MSBQ04_tianwenshanzhuang()
        {
            // 效果未实现（数据占位）。卡文见类注释。
        }
    }
}
