using Godot;
using Script.Data.Cards;

namespace Cards.Script.CouncilCards.BQ
{
    /// <summary>
    /// MSBQ02_xiugesi（修格斯）—— 秘社卡**数据占位**（`秘社-神话生物/突变体`）。
    ///
    /// 卡文（来源 文档/附件/Card.xml，简体段）：
    /// 持续：构筑时选择一张副名称为修格斯的角色牌作为你的核心角色。你的牌组中只能包含【灰】、【红】和【中立】派系的牌，并必须包含12张以上命令牌。
    /// 强制触发：当你打出或付费翻面一张【红】牌时，在此秘社上放置一个失控标志。失控标志上限为三个。
    /// 持续：若此秘社上有三个失控标志，核心角色牌获得混乱，且你只能打出核心角色牌和命令牌。
    /// 快速行动，支付1【名誉点】：本回合中你下一张打出的命令牌的所需费用减少1。
    /// 触发：当你赢得三张或更多任务牌时，你赢得本局游戏的胜利。
    /// 核心 初始手牌：5
    ///
    /// 当前状态：**仅 `.tres` 数据**（卡文 / 构筑限制 / 初始手牌 / 副名已入库），
    /// `ActivationOptions` 与持续、触发通道**尚未实现**。
    /// 该卡登记在 `Script/Tests/CouncilEffectAuditTests.PendingCards`；
    /// 实现效果后**必须**从该表移除，并同步 `效果台账/秘社卡.md`。
    /// </summary>
    [GlobalClass]
    public partial class MSBQ02_xiugesi : CouncilCardData
    {
        public MSBQ02_xiugesi()
        {
            // 效果未实现（数据占位）。卡文见类注释。
        }
    }
}
