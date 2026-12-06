using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM001 粗心学生（角色 / 人类·法师·学生 / 帷幕守望 / 费用 1 / 调查0 / 战力1 / 防御1）。
    ///
    /// 卡文：
    ///   隐秘：+3
    ///   公开
    ///   在本次隐秘对抗后，若你的资产区具有【黄】，预测1。
    ///   进场触发：抓一张牌，然后弃一张牌。
    ///
    /// 落地十问要点：
    ///  · 第 1 问（主体）＝角色（`CategoryFlag = 1`），生效区默认争夺区 ⇒ 两条触发都不写 `Scope`。
    ///  · 第 2 问（关键词）：
    ///    「隐秘：+3」是**卡数据**（`.tres` 的 `SecretValue = 3`），不是效果条目
    ///      （规则书 12.2：比较值＝展示牌印刷费用 ＋ `SecretValue`）；
    ///    「公开」是手牌期常驻关键字 ⇒ **必须显式装载** `KeywordEffects.Public()`
    ///      （旧注释写过"关键字由数据自动识别"——那个说法是错的，引擎不读文本）。
    ///  · 第 3 问（时机）：
    ///    ① 「在**本次**隐秘对抗后」＝ `OnSecretDuelEnded`。门禁**由引擎内建**（收集侧只扫本次两张
    ///      展示牌 `TriggerContext.SecretDuelShown`，并豁免生效区判定）⇒ 卡侧既不写"是否参与"，
    ///      也不用"赢了"类谓词：该时机**含平手**。
    ///    ② 「进场触发」＝ `EnterTrigger`。
    ///  · 第 4 问（目标）：两条都没有"目标"字样 ⇒ `Kind = None`。
    ///  · 第 5 问（费用）：无发动费用（`Cost` 缺省 0）。
    ///  · 隐秘段可放弃，进场触发仍为强制。
    ///  · 第 7 问（原子性）：② 的「抓一张牌，**然后**弃一张牌」是同一次结算里的两段，
    ///    弃牌不依赖抓牌是否成功（没有"若你如此做"），故**不用** `ThenDependent`。
    ///  · 第 8 问（取值时点）：① 的资产区条件写在 `Condition.Predicate`（结算时按当时资产区重判）。
    /// </summary>
    public static class WM001_cuxinxuesheng_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM001_cuxinxuesheng", Build);

        private static void Build(PlayerCardData data)
        {
            // 「公开」＝手牌区常驻关键字（不可用此卡进行派遣暗藏行动）
            var pub = KeywordEffects.Public();
            pub.EffectId = "WM001_3_Public";
            pub.CardText = "[前缀] 公开";
            data.EffectDataList.Add(pub);

            // ① 在本次隐秘对抗后，若你的资产区具有【黄】，预测1
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM001_2_PredictAfterDuelIfYellow",
                CardText = "在本次隐秘对抗后，若你的资产区具有【黄】，预测1。",
                Timing = EffectTiming.OnSecretDuelEnded,
                Condition = new EffectCondition
                {
                    // 「资产区具有【黄】」＝资产区**颜色**忠诚黄色 ≥ 1
                    // ⚠ 是颜色忠诚（`AssetLoyaltyAtLeast`），不是领域忠诚（`DomainLoyaltyAtLeast` 只认五个魔法领域）
                    Predicate = "AssetLoyaltyAtLeast",
                    Param = "颜色:黄,1",
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Predict,
                        Args = new Array<string> { "1" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "只有本卡作为展示牌参与了本次隐秘对抗才触发（平手也算「本次对抗后」）；"
                        + "资产区没有黄色图标时整条不触发。",
            });

            // ② 进场触发：抓一张牌，然后弃一张牌
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM001_4_EnterDrawThenDiscard",
                CardText = "进场触发：抓一张牌，然后弃一张牌。",
                Timing = EffectTiming.EnterTrigger,
                Forced = false,   // 普通触发默认可放弃（规则书 8.3.3／十问 §6.4；卡文无「强制」）
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Draw,
                        Args = new Array<string> { "1" },
                    },
                    new EffectAction
                    {
                        // 结算内弃牌（**不是**发动代价）：走 `TurnManager.DiscardCards` 唯一出口，会广播 `OnDiscard`
                        Verb = ActionVerb.Discard,
                        Args = new Array<string> { "1", "自己" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "抓牌是固定 1 张（`Draw` 不是 `DrawTo` 补到上限）；若抓牌后手牌仍为空则弃牌段无事发生。",
            });
        }
    }
}
