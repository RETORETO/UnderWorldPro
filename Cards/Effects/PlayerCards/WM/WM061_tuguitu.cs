using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM061 土归土（事务卡 / 仪式·灾难 / 方碑序列 / 费用2）。
    ///
    /// 卡文：
    ///   隐秘：+2，在本次隐秘对抗后，将你牌库顶的一张牌置于本方墓地。
    ///   非资产
    ///   行动：将每位玩家牌库顶的五张牌置于其墓地。
    ///
    /// 落地情况：
    ///  · ① 「隐秘：+2」＝卡数据 `SecretValue = 2`（隐秘对抗比较值，**不走效果条目**）。
    ///  · ② 「在**本次**隐秘对抗后，将你牌库顶的一张牌置于本方墓地」⇒ `OnSecretDuelEnded`，
    ///    门禁＝**本卡是本次对抗的展示牌**（2026-11-10 用户口径：「隐秘：」开头的整段效果只在
    ///    "这张卡被用于隐秘对抗"时成立）。该门禁由引擎内建，**卡脚本不用写条件**：
    ///    · 广播点在展示牌**回牌库底之后**（`EffectEngine.SecretDuelApplyRewardAndFinish`）；
    ///    · `TriggerContext.SecretDuelShown` 带本次两张展示牌，收集侧只扫这两张、并豁免生效区判定
    ///      （来源在牌库底是规则结果，不是离场）；
    ///    · "你"＝本卡控制者（不是对抗胜者——本时机含平手）。
    ///    见 `原语需求-WM.md` §13.3（原 ⛔ 阻塞已解除）。
    ///  · ③ 「非资产」＝`KeywordEffects.NonAsset()`（卡面无资产区标记，影响对手赢取时能否拿走它）。
    ///  · ④ 「行动：将每位玩家牌库顶的五张牌置于其墓地」＝`MillTopToGraveyard{"5","双方"}`，
    ///    `ResolvePlayerSide` 支持"双方"且**逐玩家串行、先手优先**（与 Draw/Discard 同口径）。
    ///    是事务卡 ⇒ 时机 `OnSorceryCast`；"行动"＝`PlayTiming.MainPhase`（不是快速行动）。
    /// </summary>
    public static class WM061_tuguitu_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM061_tuguitu", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 隐秘：+2 —— **卡数据字段** `SecretValue`（`PlayerCardData` 专为「隐秘：+N」设的，
            //    规则书 12.2：比较值＝展示牌的印刷费用 ＋ 本值）。**不要**写成 `EffectData.SecretDuelShownBonus`
            //    ——那是"你在隐秘对抗中**展示的某类牌**获得 +N"（WM021 的形态），与本卡"本卡自身 +2"不是一回事。
            data.SecretValue = 2;

            // ③ 非资产
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "WM061_3_NonAsset";
            data.EffectDataList.Add(nonAsset);

            // ④ 行动：每位玩家牌库顶五张 → 其墓地
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM061_4_MillFiveEachPlayer",
                CardText = "行动：将每位玩家牌库顶的五张牌置于其墓地。",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.MainPhase,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.MillTopToGraveyard,
                        // [张数, 谁]；"双方"＝每位玩家各磨 5 张（先手优先、逐玩家串行）
                        Args = new Array<string> { "5", "双方" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "每位玩家各把自己牌库顶的 5 张牌置入其墓地；牌库不足则磨到空为止。",
            });

            // ② 隐秘：在本次隐秘对抗后，将你牌库顶的一张牌置于本方墓地
            //    门禁内建（参与者身份），**不要**再写 `Condition`/`PrereqSpec`：
            //    本时机含平手，任何"赢了"类谓词都是错的；"资产区有【黄】"这类条件才是该写在 Condition 的东西。
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM061_2_MillOneAfterSecretDuel",
                CardText = "隐秘：在本次隐秘对抗后，将你牌库顶的一张牌置于本方墓地。",
                Timing = EffectTiming.OnSecretDuelEnded,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.MillTopToGraveyard,
                        // [张数, 谁]；"自己"＝本卡控制者（展示牌拥有者）
                        Args = new Array<string> { "1", "自己" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "本卡作为展示牌参与过一次隐秘对抗（胜、负、平手皆可）后触发；对手发起而未用本卡参与则不触发。",
            });
        }
    }
}
