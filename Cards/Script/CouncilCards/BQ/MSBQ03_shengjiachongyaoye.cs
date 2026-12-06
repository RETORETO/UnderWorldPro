using Godot;
using Script.Data.Cards;

namespace Cards.Script.CouncilCards.BQ
{
    /// <summary>
    /// MSBQ03_shengjiachongyaoye（圣甲虫药业）—— 秘社卡**数据占位**（`秘社-企业`）。
    ///
    /// 卡文（来源 文档/附件/Card.xml，简体段）：
    /// 持续：构筑时你的牌组中只能包含【黑】、【白】和【中立】派系的牌。名称为无名尸体的牌，构筑时在牌组中的数量没有限制。
    /// 行动，2，横置：将你墓地中的一张名为无名尸体的牌封印在目标副名为圣甲虫产业的本方附属上。
    /// 持续：每有一张角色牌封印在其上，副名为圣甲虫产业的本方附属就获得一个［黑星］。
    /// 行动，3，横置：从你的牌库中寻找一张副名为圣甲虫产业的牌，展示该牌后置于你的手中，然后洗牌。该能力每局游戏只能发动一次。
    /// 初始手牌：6
    ///
    /// 当前状态：**仅 `.tres` 数据**（卡文 / 构筑限制 / 初始手牌 / 副名已入库），
    /// `ActivationOptions` 与持续、触发通道**尚未实现**。
    /// 该卡登记在 `Script/Tests/CouncilEffectAuditTests.PendingCards`；
    /// 实现效果后**必须**从该表移除，并同步 `效果台账/秘社卡.md`。
    /// </summary>
    [GlobalClass]
    public partial class MSBQ03_shengjiachongyaoye : CouncilCardData
    {
        public MSBQ03_shengjiachongyaoye()
        {
            // 效果未实现（数据占位）。卡文见类注释。
        }
    }
}
