using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM003 千机庙离 效果（角色 / 人类·法师·学生，费用 1，防御 1）。
    /// 卡文：**【暴露】公开 快速行动5，横置：从你的牌库中寻找一张牌，将该牌置于你的手中，然后洗牌。**
    ///
    /// 切句：
    ///  · 「【暴露】公开」＝关键词段：秘社有【暴露】时才"公开"（不能被秘密派遣为暗藏者）；
    ///  · 「快速行动5，横置：…」＝激活能力段：
    ///     - 「快速行动」⇒ `ActivateWindow = "快速"`（**不是** `PlayTiming`；那是事务卡的字段），
    ///     - 「5」⇒ `Cost = 5`，
    ///     - 「横置」⇒ `ActivateCondition = "横置本角色"`（入堆叠前付，不可被响应），
    ///     - 检索一张牌入手 → `Search`，去向＝手牌，不展示（卡文没写"展示"）。
    ///
    /// ⚠ 与 JZ061 的差别：JZ061 卡文写"展示该牌后置于你的手中"，故 `Args[2] = "展示"`；
    /// 本卡卡文**没有**"展示"，故不传该段 —— 多写"展示"会让对手白看一张牌。
    /// </summary>
    public static class WM003_qianjimiaoli_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM003_qianjimiaoli", Build);

        private static void Build(PlayerCardData data)
        {
            // ---- 关键词：【暴露】公开 ----
            var pub = KeywordEffects.Public();
            pub.EffectId = "WM003_1_PublicWhenExposed";
            pub.CardText = "【暴露】公开";
            pub.ContinuousEffect = "【暴露】关键字：公开（本方秘社有【暴露】标志时生效）";
            pub.PrereqSpec = new ContinuousPrereqSpec
            {
                Kind = PrereqKind.CouncilMark,
                Param = CouncilMarks.Exposed,
                Amount = 1,
            };
            data.EffectDataList.Add(pub);

            // ---- 激活能力：快速行动5，横置：检索一张牌入手，然后洗牌 ----
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM003_2_SearchOneToHand",
                Timing = EffectTiming.CharacterActivated,
                Scope = ZoneScope.AreaZone,
                ActivateWindow = "快速",              // 卡文「快速行动」
                ActivateCondition = "横置本角色",      // 卡文「横置」
                Cost = 5,                            // 卡文「5」
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Search,
                        // [筛选, 去向, 附加, 范围(缺省整库), 谁(缺省自己), 可以?, 数量]
                        Args = new Array<string>
                        {
                            "", "手牌", "", "", "", "", "1",
                        },
                    },
                },
                Duration = "瞬时",
                CardText = "快速行动5，横置：从你的牌库中寻找一张牌，将该牌置于你的手中，然后洗牌。",
                FaqNote = "检索**任意一张**牌（卡文不限类别），不展示给对手；找完照常洗牌。"
                        + "「快速行动」意味着只要有优先权就能发动（可在对手的行动步骤响应），不限于自己的行动阶段。",
            });
        }
    }
}
