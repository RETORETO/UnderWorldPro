using Godot;
using Script.Data.Cards;

namespace Cards.Script.CouncilCards.CQ
{
    /// <summary>
    /// MSCQ02_nuoerweiyinxiuhui（诺尔维隐修会）—— 秘社卡**数据占位**（`秘社-秘密教派`）。
    ///
    /// 卡文（来源 文档/附件/Card.xml，简体段）：
    /// 持续：构筑时你的牌组中只能包含【红】或【中立】派系的牌，以及灾难、时间和命运牌。
    /// 触发：在游戏开始时，设置初始地区牌后，毁灭地区三。
    /// 持续：如有地区上有四个或更多时间标志，毁灭该地区。
    /// 触发：当你赢得一个已毁灭的地区时，抓一张牌。
    /// 初始手牌：5
    ///
    /// 当前状态：**仅 `.tres` 数据**（卡文 / 构筑限制 / 初始手牌 / 副名已入库），
    /// `ActivationOptions` 与持续、触发通道**尚未实现**。
    /// 该卡登记在 `Script/Tests/CouncilEffectAuditTests.PendingCards`；
    /// 实现效果后**必须**从该表移除，并同步 `效果台账/秘社卡.md`。
    /// </summary>
    [GlobalClass]
    public partial class MSCQ02_nuoerweiyinxiuhui : CouncilCardData
    {
        public MSCQ02_nuoerweiyinxiuhui()
        {
            // 效果未实现（数据占位）。卡文见类注释。
        }
    }
}
