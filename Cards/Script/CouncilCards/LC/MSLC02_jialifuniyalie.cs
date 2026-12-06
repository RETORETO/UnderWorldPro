using Godot;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Script.CouncilCards.LC
{
    /// <summary>
    /// MSLC02_jialifuniyalie（加利福尼亚猎团）—— 洛城（LC）秘社批次 1。
    ///
    /// 卡文（来源 Card.xml，`<set num="202">洛城`，`绿·猎魔人`）：
    ///   持续：构筑时你的牌组中只能包含【绿】和【中立】派系的牌。
    ///   持续：你可以额外进行一个支线剧情。（将该支线剧情放置于你的秘社区。）
    ///   触发：当你完成一个支线剧情**或**赢取一个地区时，你可以支付1，若你如此做，则抓一张牌。
    ///   初始手牌：6。
    ///
    /// FAQ（官方原文）："支线剧情为洛城惊变**战役模式专用**，故加利福尼亚猎团的持续能力及
    /// 触发能力中**完成支线剧情的条件**均无法生效和触发。"
    ///   ⇒ ①「额外进行一个支线剧情」**不实现**（战役专用，沿用 LC029 先例）；
    ///     ② 触发里"**或赢取一个地区**"这半边是**对战可用**的，必须实现（不能因为另一半无效就整条砍掉）；
    ///        "完成一个支线剧情"那半边因为没有支线剧情实体，天然不会发生（无需写额外判空）。
    ///
    /// 实现要点：
    ///  · 构筑限制＝`.tres` 白名单（`AllowedColors = [绿, 中立]`）；初始手牌 6；
    ///  · **本卡没有任何"行动N"能力** ⇒ `ActivationOptions` 为空（秘社双击无选项窗）；
    ///  · 触发挂在 `StaticEffectList`（`Timing = OnAreaWon`）。为什么不是 `TurnStartEffectList`：
    ///    那个列表带"**第一个**回合的准备步骤"一次性门禁（`ShouldCollectCouncilTurnStart`），
    ///    每回合都可能发生的赢取触发挂进去会被永久挡掉；
    ///    收集由 `TriggerRegistry.CollectCouncilEventTriggers` 负责（只认 `CouncilStatic == null` 的条目）。
    ///  · "当你…赢取一个地区时"＝条件谓词 `WinnerIsSelf`（赢取方是秘社控制者）；
    ///  · "**你可以**支付1，**若你如此做**，则抓一张牌"＝ **`OptionalPayCost = 1`**（入堆叠**之前**
    ///    问一次"是否支付 1"，只有是/否两个按钮）＋ 结算动作只有 `Draw{1}`。
    ///    为什么不用"动作级 `Optional` 的 `Pay` ＋ `ThenDependent` 的 `Draw`"：引擎口径里
    ///    **玩家放弃可选动作不算"动作失败"**（`Optional` 的语义就是主动放弃，它不置 `_priorSegmentFailed`），
    ///    于是 `ThenDependent` 拦不住后面的抓牌 ⇒ 实际会变成"不付钱也抓一张"，与卡面相反。
    ///    `OptionalPayCost` 是 JC061 起就有的"触发版可选固定费用"唯一通道：不支付 ⇒ **整条触发不入堆叠**。
    /// </summary>
    [GlobalClass]
    public partial class MSLC02_jialifuniyalie : CouncilCardData
    {
        public MSLC02_jialifuniyalie()
        {
            StaticEffectList.Add(new EffectData
            {
                EffectId = "MSLC02_1_AreaWonPayOneDraw",
                Timing = EffectTiming.OnAreaWon,
                // "当你…赢取一个地区时" —— 守方也收得到 OnAreaWon 广播，必须按获胜方过滤。
                Condition = new EffectCondition { Predicate = "WinnerIsSelf" },
                Target = null,
                Forced = false,          // 卡文"你可以"，排序窗可放弃
                // "你可以支付1，若你如此做" —— 入堆叠前的可选固定费用（是/否两按钮，拒绝则不结算）。
                OptionalPayCost = 1,
                Actions = new Array<EffectAction>
                {
                    // 支付成功才会走到这里：抓一张牌。
                    new EffectAction
                    {
                        Verb = ActionVerb.Draw,
                        Args = new Array<string> { "1" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "触发条件的两半里『完成一个支线剧情』为战役模式专用（官方 FAQ 明写对战中无法触发），"
                          + "对战里实际成立的是『赢取一个地区』。",
            });
        }
    }
}
