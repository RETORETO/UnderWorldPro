using Godot;
using Script.Data.Cards;

namespace Cards.Script.CouncilCards.CQ
{
    /// <summary>
    /// MSCQ01_shuiyue（水月）—— 秘社卡**数据占位**（`秘社-法师结社/宗门`）。
    ///
    /// 卡文（来源 文档/附件/Card.xml，简体段）：
    /// 持续：构筑时你的牌组中只能包含【黄】和【中立】派系的牌，以及其他派系的法师和法术牌。
    /// 行动2：在水月上放置一个卜卦标志。
    /// 触发：当你打出一张法术牌时，预测X。X等于水月上的卜卦标志数量。
    /// 行动3，横置：若水月上有卜卦标志，进行一次隐秘对抗。本次隐秘对抗中你所展示的牌获得+X。X等于水月上的卜卦标志数量。
    /// 初始手牌：6
    ///
    /// 当前状态：**仅 `.tres` 数据**（卡文 / 构筑限制 / 初始手牌 / 副名已入库），
    /// `ActivationOptions` 与持续、触发通道**尚未实现**。
    /// 该卡登记在 `Script/Tests/CouncilEffectAuditTests.PendingCards`；
    /// 实现效果后**必须**从该表移除，并同步 `效果台账/秘社卡.md`。
    /// </summary>
    [GlobalClass]
    public partial class MSCQ01_shuiyue : CouncilCardData
    {
        public MSCQ01_shuiyue()
        {
            // 效果未实现（数据占位）。卡文见类注释。
        }
    }
}
