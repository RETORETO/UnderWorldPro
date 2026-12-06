using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM037 戴森的计谋（事务卡 / 阴谋 / 鸣钟教派 / 费用2）。
    ///
    /// 卡文：
    ///   隐秘：+1
    ///   在本次隐秘对抗后，若本方秘社为计时者，在目标角色或附属上放置一个时间标志。
    ///   行动：弃一张牌，然后将你牌库底的两张牌置于手中。若场上有四个或更多时间标志，
    ///         你可以进行一次隐秘对抗。
    ///   FAQ：若玩家没有手牌，则发动戴森的计谋的行动能力无需弃置手牌。
    ///
    /// 落地十问要点：
    ///  · ① 「隐秘：+1」是**卡数据**（`.tres` 的 `SecretValue = 1`），不是效果条目
    ///    （规则书 12.2：比较值＝展示牌印刷费用 ＋ `SecretValue`）。
    ///  · ② 「在本次隐秘对抗后」的门禁**由引擎内建**：`OnSecretDuelEnded` 收集侧只扫本次两张展示牌
    ///    （`TriggerContext.SecretDuelShown`）并豁免生效区判定 ⇒ 卡脚本**不写**"是否参与"的条件，
    ///    也**不能**用"赢了"类谓词（本时机含平手）。
    ///  · ② 「本方秘社为计时者」＝谓词 `秘社是`（`Param` 是秘社**卡名**，读 `CouncilTemplate.CardName`；
    ///    计时者＝`MSJC013_jishizhe`）。⚠ 不要用 `秘社组织`／`秘社为`——那两个比对的是**组织名**
    ///    （如"盛夏王廷"），与卡名不是同一维度。
    ///  · ② 「目标角色或附属」＝`Kind = Character` ＋ `KindAlt = Attachment`（两个大类是 OR）。
    ///  · ③ 「将牌库底的两张牌**置于手中**」＝`DrawFromBottom{"2","不计抓牌"}`：FAQ 与原卡文都没说"抓牌"，
    ///    带上 `不计抓牌` 才不会广播 `OnDraw`（否则会误触发"对手抓牌时"一类效果）。
    ///  · ③ 「若场上有四个或更多时间标志」＝**动作级**条件 `RequirePredicate = BoardMarkerAtLeast`：
    ///    它判的是"全场所有卡（角色/地区/秘社/附属）上的时间标志之和"（`CountMarkersOnBoard`），
    ///    不是某一个地区。⚠ 写成 `AreaMarkerAtLeast` 会把范围缩成本地区（数字偏小、效果静默失效）。
    ///  · ③ 「**你可以**进行一次隐秘对抗」＝动作 `Optional`（可以不做）。
    /// </summary>
    public static class WM037_daisendejimou_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM037_daisendejimou", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 「隐秘：+1」已由 .tres 的 `SecretValue = 1` 承载，本文件不重复声明。

            // ② 在本次隐秘对抗后，若本方秘社为计时者，在目标角色或附属上放置一个时间标志
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM037_2_TimeMarkerIfChronologist",
                CardText = "在本次隐秘对抗后，若本方秘社为计时者，在目标角色或附属上放置一个时间标志。",
                Timing = EffectTiming.OnSecretDuelEnded,
                Condition = new EffectCondition
                {
                    Predicate = "秘社是",          // 秘社**卡名**（不是组织名）
                    Param = "计时者",
                },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    KindAlt = TargetKind.Attachment,   // "角色或附属"＝两个大类 OR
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

            // ③ 行动：弃一张牌，然后将牌库底两张置于手中；场上时间标志≥4 时可再进行一次隐秘对抗
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM037_3_DiscardThenDrawBottom",
                CardText = "行动：弃一张牌，然后将你牌库底的两张牌置于手中。"
                         + "若场上有四个或更多时间标志，你可以进行一次隐秘对抗。",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.MainPhase,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    // FAQ：结算时空手可跳过弃牌。有手牌时仍须实际弃成，才能执行「然后」。
                    new EffectAction
                    {
                        Verb = ActionVerb.Discard,
                        Args = new Array<string> { "1", "自己" },
                        RequirePredicate = "HandAtLeast",
                        RequireParam = "1",
                    },
                    new EffectAction
                    {
                        // "置于手中"不是"抓牌" ⇒ 带 `不计抓牌`，不广播 OnDraw
                        Verb = ActionVerb.DrawFromBottom,
                        Args = new Array<string> { "2", "不计抓牌" },
                        ThenDependent = true,
                    },
                    new EffectAction
                    {
                        Verb = ActionVerb.SecretDuel,
                        // 动作级条件：全场（角色/地区/秘社/附属）时间标志之和 ≥ 4
                        RequirePredicate = "BoardMarkerAtLeast",
                        RequireParam = "时间标志,4",
                        Optional = true,          // 卡文"你可以"
                    },
                },
                Duration = "瞬时",
                FaqNote = "有手牌时实际弃成才将牌库底两张置于手中（不算抓牌）；空手时按卡面 FAQ 跳过弃牌。"
                        + "场上时间标志合计≥4 时可独立选择进行隐秘对抗。",
            });
        }
    }
}
