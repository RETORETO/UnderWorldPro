using Godot;
using Script.Data.Cards;

namespace Cards.Script.CouncilCards.BQ
{
    /// <summary>
    /// MSBQ01_longzhihuanyan（龙之欢宴）—— 秘社卡**数据占位**（`秘社-群体/吸血鬼`）。
    ///
    /// 卡文（来源 文档/附件/Card.xml，简体段）：
    /// 持续：构筑时你的牌组中只能包含【蓝】，【绿】和【中立】派系的牌。名称为鲜血的牌，构筑时在牌组中的数量没有限制。
    /// 触发：在抓取起始手牌前，从你的牌库中寻找一张名为鲜血的牌，将其封印在龙之欢宴上，然后洗牌。
    /// 触发：每当一个本方角色离场时，若有名为鲜血的附属结附于其上，将该附属封印在龙之欢宴上，而非置于墓地。
    /// 初始手牌：6
    ///
    /// 当前状态：**仅 `.tres` 数据**（卡文 / 构筑限制 / 初始手牌 / 副名已入库），
    /// `ActivationOptions` 与持续、触发通道**尚未实现**。
    /// 该卡登记在 `Script/Tests/CouncilEffectAuditTests.PendingCards`；
    /// 实现效果后**必须**从该表移除，并同步 `效果台账/秘社卡.md`。
    /// </summary>
    [GlobalClass]
    public partial class MSBQ01_longzhihuanyan : CouncilCardData
    {
        public MSBQ01_longzhihuanyan()
        {
            // 效果未实现（数据占位）。卡文见类注释。
        }
    }
}
