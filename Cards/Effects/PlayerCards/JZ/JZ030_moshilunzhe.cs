using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// JZ030 末世论者 效果（角色，`Cost = 1`，人类／流浪者，`Defense = 1`）。
    /// 卡文：**公开 时间标志1** 死亡触发：预测X，X 等于末世论者上的时间标志数量。
    ///
    /// 逐条（《卡文落地十问》）：
    ///  · 「公开」＝关键词 → `KeywordEffects.Public()`（手牌区持续，不可用于派遣暗藏行动）；
    ///  · 「时间标志1」＝**进场时给自己放 1 个时间标志** → `KeywordEffects.Marker("时间标志", 1)`
    ///    （`EnterTrigger` + 强制 + `PlaceCounter{时间标志,1,自身}`）；
    ///  · 「**死亡触发**」＝ `Timing = OnCardDied` ＋ `EventCardMustBeSelf = true`
    ///    （memory 口径：「死亡触发：」＝**本卡自己**死；不写 `EventCardMustBeSelf` 会变成"任何角色死亡都触发"）；
    ///  · 「预测X，X 等于…其上时间标志数量」＝ `Predict{"卡上标志:时间标志"}`。
    ///    ⚠ 这是本批给 `Predict` 新加的**取值写法**：死亡触发的结算晚于"进墓地"，
    ///    而进墓地会 `ResetToBaseState()` 清空计数器 ⇒ 取值必须走 `CountersAtDeath` 快照
    ///    （`CardManager.ResolveDeath` 在死亡广播前抓），否则 X 恒 0 且**不报错**。
    ///    结算读取本次死亡事件的标志快照，预测 0 不检视。
    /// </summary>
    public static class JZ030_moshilunzhe_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JZ030_moshilunzhe", Build);

        private static void Build(PlayerCardData data)
        {
            // 「公开」
            // 【2026-11-25】此前 `Public()` / `Marker()` 不传 ID，导出成 `Effects/<无ID>#0` / `#1`，
            // 这两条因此无法按 `cardUid + nodePath` 进受管范围与承诺。
            // 编号是**接入顺序**（死亡触发的 `_1_` 是既有 ID，不能改——改名会让旧节点从导出里消失，
            // 门禁按 `RemovedUnitNeedsReview` 拦截）；`FormerAnonymousOrdinal` 告诉门禁
            // "这条具名效果就是原来的第 N 个匿名效果"，声明未变时可自动认定为替换而非删除。
            var pub = KeywordEffects.Public("JZ030_2_PublicKeyword");
            pub.FormerAnonymousOrdinal = 0;      // 原 Effects/<无ID>#0
            data.EffectDataList.Add(pub);
            // 「时间标志1」
            var marker = KeywordEffects.Marker("时间标志", 1, "JZ030_3_TimeMarkerOnEnter");
            marker.FormerAnonymousOrdinal = 1;   // 原 Effects/<无ID>#1
            data.EffectDataList.Add(marker);

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ030_1_DeathPredictByTimeMarkers",
                CardText = "死亡触发：预测X，X 等于末世论者上的时间标志数量。",
                Timing = EffectTiming.OnCardDied,
                EventCardMustBeSelf = true,              // 「死亡触发：」＝本卡自己死
                Forced = false,                          // 卡文没写「强制」
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Predict,
                        // X＝本卡身上的时间标志数；死亡后走 `CountersAtDeath` 快照
                        Args = new Array<string> { "卡上标志:时间标志" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "本卡死亡时，按其**死亡瞬间**身上的时间标志数进行预测（标志数含进场时放的那个）。",
            });
        }
    }
}
