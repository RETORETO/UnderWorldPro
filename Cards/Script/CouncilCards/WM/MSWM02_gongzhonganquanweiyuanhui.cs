using Godot;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Script.CouncilCards.WM
{
    /// <summary>
    /// MSWM02_gongzhonganquanweiyuanhui（公众安全委员会）—— `秘社-机构`，组织「国家机构」，初始手牌 6。
    ///
    /// 卡文（来源 `MSWM02_gongzhonganquanweiyuanhui.tres` 的 `CardText`，逐行）：
    ///  ① 持续：构筑时你的牌组中只能包含【灰】【黄】【中立】派系的牌，以及其他派系的特工、媒体或互联网牌。
    ///  ② 行动，横置：移除目标秘社上的所有【暴露】或【隐秘】标志，该能力每局游戏只能发动一次。
    ///  ③ 行动2，横置，弃一张媒体或互联网牌：进行一次隐秘对抗。本次对抗中你获得+X，
    ///     X等于你所弃掉的牌之印刷费用。
    ///  初始手牌：6
    ///
    /// 落地要点：
    ///  · ① 构筑白名单＝`.tres` 的 `Restrictions`（白名单 {灰,黄,中立} ＋ 例外子类别 {特工, 媒体, 互联网}）；
    ///  · ② 目标＝**任意秘社**（`TargetKind.Council`，**不加阵营限制**——卡文写的是"目标秘社"，
    ///    可以清对手的，也可以清自己的）；两条 `RemoveCounter` 各以 `数量="全部"` 清空该类别，
    ///    "或"由"两类都尝试移除"实现（没有该类标志时该动作记 0，不影响另一类）；
    ///    `MaxUsesPerGame=1` 对应卡文"每局游戏只能发动一次"；
    ///  · ③ 代价＝**弃一张媒体或互联网牌**（`CardCostSpec{FromZone="手牌", Filter="子类别:媒体,互联网",
    ///    AsDiscard=true}` —— 走唯一弃牌出口 `TurnManager.DiscardCards`，会广播 `OnDiscard`）；
    ///    X ＝ 该弃牌的**印刷费用**：`ValueExpr="代价牌印刷费用"`（引擎在支付时记下代价牌实例）；
    ///    加成用 `SecretDuel` 的本次型参数 `加成|自己||+$X`（不写筛选＝本方本次对抗总值 +X）。
    /// </summary>
    [GlobalClass]
    public partial class MSWM02_gongzhonganquanweiyuanhui : CouncilCardData
    {
        public MSWM02_gongzhonganquanweiyuanhui()
        {
            // ② 行动，横置：移除目标秘社上的所有【暴露】或【隐秘】标志（每局一次）
            var opt2 = new CouncilActivationOption { OptionName = "横置·清除目标秘社上的全部【暴露】与【隐秘】（每局一次）" };
            opt2.EffectDataList.Add(new EffectData
            {
                EffectId = "MSWM02_2_ClearCouncilMarks",
                Timing = EffectTiming.CouncilActivated,
                ActivateWindow = "行动",
                ActivateCondition = "横置本角色",
                Cost = 0,
                Forced = false,
                MaxUsesPerGame = 1,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Council,
                    NeedsSelection = true,
                    // 目标＝**任意秘社**（含自己这张：卡文"目标秘社"不排除本方秘社，
                    // 而"目标＝来源自身"的默认门禁要求 `CanTargetSelf` 显式放行）
                    CanTargetSelf = true,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.RemoveCounter,
                        Args = new Array<string> { CouncilMarks.Exposed, "全部", "目标" },
                    },
                    new EffectAction
                    {
                        Verb = ActionVerb.RemoveCounter,
                        Args = new Array<string> { CouncilMarks.Secret, "全部", "目标" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "「或」按\"两类都清\"执行：目标秘社上有【暴露】就清【暴露】、有【隐秘】就清【隐秘】，"
                        + "两类都有则都清（卡文列的是两种标志，不是二选一）。可以清自己或对手的秘社。",
            });
            ActivationOptions.Add(opt2);

            // ③ 行动2，横置，弃一张媒体或互联网牌：隐秘对抗，本次你获得+X（X＝所弃牌的印刷费用）
            var opt3 = new CouncilActivationOption { OptionName = "横置·2费·弃媒体/互联网牌·隐秘对抗获得+X" };
            opt3.EffectDataList.Add(new EffectData
            {
                EffectId = "MSWM02_3_DiscardThenSecretDuel",
                Timing = EffectTiming.CouncilActivated,
                ActivateWindow = "行动",
                ActivateCondition = "横置本角色",
                Cost = 2,
                Forced = false,
                CardCost = new CardCostSpec
                {
                    FromZone = "手牌",
                    HostSelf = false,
                    Count = 1,
                    Filter = "子类别:媒体,互联网",
                    AsDiscard = true,        // 走唯一弃牌出口（广播 OnDiscard）
                    Mandatory = true,
                },
                ValueExpr = "代价牌印刷费用",
                Target = null,
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.SecretDuel,
                        // 不写筛选＝本方本次对抗总值 +X（卡文「本次对抗中**你**获得+X」）
                        Args = new Array<string> { "加成|自己||+$X" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "X＝所弃那张牌的**印刷费用**（不是当前费用、不是能力值）；手牌里没有媒体/互联网牌时"
                        + "不可发动（代价付不出）。对抗照常四步：各置一张入手、各秘密展示一张、比点数、胜者放标志。",
            });
            ActivationOptions.Add(opt3);
        }
    }
}
