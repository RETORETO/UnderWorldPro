using Godot;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Script.CouncilCards.LC
{
    /// <summary>
    /// MSLC01_lianxihui（联席会议观察员）—— 洛城（LC）秘社批次 1。
    ///
    /// 卡文（来源 Card.xml，`<set num="201">洛城`，`黄·帷幕守望`）：
    ///   持续：构筑时你的牌组中只能包含【黄】和【中立】派系的牌。
    ///   准备步骤触发：若你具有【先手标志】，则你可以检视危机方手牌区顶的一张牌。
    ///   行动2，横置：预测1。
    ///   行动6，横置：若敌方角色数量大于本方角色，则从你的牌库中寻找一张名为防暴构装体的角色牌，
    ///                将该牌放置于敌方角色最多的地区，然后洗牌。
    ///   初始手牌：6。
    ///
    /// FAQ（官方原文）："危机方为洛城惊变**战役模式专用**，故联席会议观察员的准备步骤触发能力在**对战中无法生效**。"
    ///   ⇒ 准备步骤触发 **不实现**（沿用 LC029 先例：战役专用能力明确省略，不补假资源/假状态）。
    ///     这一条**不是**"漏做"：卡面自己写了它在对战里无效，实现出来只会凭空读一个不存在的"危机方手牌区"。
    ///
    /// 实现要点：
    ///  · 构筑限制＝`.tres` 的 `Restrictions`（`CouncilRestriction{UseWhitelist, AllowedColors=[黄,中立]}`）；
    ///  · 初始手牌＝`StartingHandSize = 6`；
    ///  · ①「行动2，横置：预测1」＝`Predict{1}`（复用 `PredictionRule`：检视牌库顶 1 张，任意置顶/底）；
    ///  · ②「行动6，横置：…」＝条件谓词 **`敌方角色多于本方`**（全部争夺区、按控制者分边、暗藏者计入）
    ///    ＋ `Search{筛选, 去向="进场", 附加="敌方角色最多地区", 范围="牌库"}`
    ///    （附加串是**卡文指定的落点**：由 `EffectEngine.ResolveAreaWithMostEnemyCharacters` 挑地区，
    ///     不是玩家选地区 ⇒ 本效果**不**声明 `NeedsAreaTarget`）；
    ///  · 筛选写 `卡名:防暴构装体`（**包含**匹配）：卡池里现存「防暴构装体，八」（CQ036）与
    ///    「防暴构装体，九」（LC018）两张，卡文只写基名"防暴构装体"——用 `名称:`（完全相等）会一张都检索不到。
    /// </summary>
    [GlobalClass]
    public partial class MSLC01_lianxihui : CouncilCardData
    {
        public MSLC01_lianxihui()
        {
            // —— 选项1：行动2，横置本秘社；预测1 ——
            var opt1 = new CouncilActivationOption { OptionName = "横置·2费·预测1" };
            opt1.EffectDataList.Add(new EffectData
            {
                EffectId = "MSLC01_1_PredictOne",
                Timing = EffectTiming.CouncilActivated,
                ActivateWindow = "行动",
                ActivateCondition = "横置本角色",
                Cost = 2,
                Forced = false,
                Target = null,                                   // 无目标（A57 防呆：必须显式 null）
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Predict, Args = new Array<string> { "1" } },
                },
                Duration = "瞬时",
            });

            // —— 选项2：行动6，横置本秘社；若敌方角色多于本方 → 检索防暴构装体并放进敌方角色最多的地区 ——
            var opt2 = new CouncilActivationOption { OptionName = "横置·6费·敌方角色更多时检索防暴构装体入场（敌方最厚地区）" };
            opt2.EffectDataList.Add(new EffectData
            {
                EffectId = "MSLC01_2_SearchRiotGolem",
                Timing = EffectTiming.CouncilActivated,
                ActivateWindow = "行动",
                ActivateCondition = "横置本角色",
                Cost = 6,
                Forced = false,
                Target = null,
                // "若敌方角色数量大于本方角色" —— 发动前门禁（`CanActivateEffect`）与结算各判一次。
                Condition = new EffectCondition { Predicate = "敌方角色多于本方" },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Search,
                        // [筛选, 去向, 附加, 范围]：
                        //  筛选＝卡名含"防暴构装体"的角色牌；去向＝正面进场；附加＝卡文指定落点；范围＝整库。
                        Args = new Array<string>
                        {
                            "卡名:防暴构装体;类别:角色", "进场", "敌方角色最多地区", "牌库",
                        },
                    },
                },
                Duration = "瞬时",
                FaqNote = "落点由卡文指定（敌方角色最多的地区），不是玩家选地区；检索后照常洗牌。"
                          + "平手时取地区顺序中最先出现的那一个（确定性，便于复现）。",
            });

            ActivationOptions.Add(opt1);
            ActivationOptions.Add(opt2);
        }
    }
}
