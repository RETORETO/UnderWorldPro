using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM036 烬归烬（事务卡 / 仪式·灾难 / 鸣钟教派 / 费用 1 / 红2 / 隐秘＋2）。
    ///
    /// 卡文：
    ///   隐秘：+2
    ///   在本次隐秘对抗后，若本方秘社为计时者，你可以在目标角色或附属上放置一个时间标志。
    ///   非资产
    ///   行动：每位玩家牺牲一个角色。
    ///
    /// 落地十问要点：
    ///  · 第 1 问（主体）＝事务卡（`CategoryFlag = 2`，非角色）⇒ 触发不写 `Scope`（生效区由打出/结算决定）。
    ///  · 第 2 问（关键词）：
    ///    「隐秘：+2」是**卡数据**（`.tres` 的 `SecretValue = 2`），不是效果条目；
    ///    「非资产」＝`KeywordEffects.NonAsset()`（手牌期生效，`TurnManager.EstablishAsset` 的门禁消费它）。
    ///  · 第 3 问（时机）：
    ///    ① 「在**本次**隐秘对抗后」＝`OnSecretDuelEnded`，门禁由引擎内建（收集侧只扫本次两张展示牌），
    ///      卡侧不写"是否参与"，也不能用"赢了"类谓词——该时机**含平手**；
    ///    ② 「行动：」＝`OnSorceryCast` ＋ `PlayTiming.MainPhase`（主阶段的行动发动）。
    ///  · 第 4 问（目标）：① 「目标角色**或**附属」＝`Kind = Character` ＋ `KindAlt = Attachment`（两大类 OR）；
    ///    ② 无目标（牺牲由每位玩家各自选择，见动作参数）。
    ///  · 第 6 问（强制/可选）：① 卡文写「你可以」⇒ `Forced = false`；② 没有"可以"⇒ `Forced = true`。
    ///  · 第 8 问（取值时点）：「本方秘社为计时者」＝谓词 `秘社是`，`Param` 是秘社**卡名**
    ///    （读 `CouncilTemplate.CardName`，计时者＝`MSJC013_jishizhe`）；
    ///    ⚠ 不要用 `秘社组织`／`秘社为`——那两个比对的是**组织名**（如"鸣钟教派"），不是卡名。
    /// </summary>
    public static class WM036_jinguijin_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM036_jinguijin", Build);

        private static void Build(PlayerCardData data)
        {
            // 「非资产」＝不能用于建立资产基础行动
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "WM036_3_NonAsset";
            nonAsset.CardText = "[前缀] 非资产";
            data.EffectDataList.Add(nonAsset);

            // ① 在本次隐秘对抗后，若本方秘社为计时者，你可以在目标角色或附属上放置一个时间标志
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM036_2_TimeMarkerIfChronologist",
                CardText = "在本次隐秘对抗后，若本方秘社为计时者，你可以在目标角色或附属上放置一个时间标志。",
                Timing = EffectTiming.OnSecretDuelEnded,
                Forced = false,                          // 卡文"你可以"
                Condition = new EffectCondition
                {
                    Predicate = "秘社是",                 // 秘社**卡名**（不是组织名）
                    Param = "计时者",
                },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    KindAlt = TargetKind.Attachment,     // "角色或附属"＝两个大类 OR
                    NeedsSelection = true,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceCounter,
                        Args = new Array<string> { "时间标志", "1", "目标" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "只有本卡作为展示牌参与了本次隐秘对抗才触发；本方秘社不是「计时者」时整条不触发。",
            });

            // ② 行动：每位玩家牺牲一个角色
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM036_4_EachPlayerSacrificesCharacter",
                CardText = "行动：每位玩家牺牲一个角色。",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.MainPhase,
                // 事务卡「行动」直接走事务结算、**不参与触发排序**；强制性由动作层保证
                // （`SacrificeChoice` ＋「每位玩家」，没有角色的玩家跳过）。此处置 false，避免被读成"可放弃的触发"。
                Forced = false,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        // A81：先手先选，牺牲落地后再由下一位自选，整条事务结束时统一派发触发；
                        // 没有角色的玩家跳过、什么都不付出；牺牲＝死亡，照常触发死亡时机。
                        Verb = ActionVerb.SacrificeChoice,
                        Args = new Array<string> { "角色", "每位玩家", "任意" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "由先手开始，各玩家选择一名自己的角色并立即牺牲，然后轮到下一位；没有角色的玩家跳过。",
            });
        }
    }
}
