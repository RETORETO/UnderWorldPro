using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ078 专业清理员（角色 / 人类·雇员 / 费用 2 / 方碑序列）。
    /// 卡文：**【暴露】公开
    ///        进场触发：将目标玩家牌库顶的四张牌置于该玩家的墓地。
    ///        死亡触发：将你墓地中一张名为无名尸体的牌置于你的手中。**
    ///
    /// 实现要点：
    ///  ① 【暴露】公开：`KeywordEffects.Public()` ＋ `PrereqSpec{CouncilMark, 暴露, 1}`（同 WM060）。
    ///  ② 进场触发：目标为任意玩家（`TargetKind.Player`, `NeedsSelection = true`），
    ///     动作 `MillTopToGraveyard{"4","目标玩家"}`（同 JZ049）。
    ///  ③ 死亡触发：`Timing = OnCardDied` ＋ `Scope = ZoneScope.AreaZone` ＋ `EventCardMustBeSelf = true`
    ///     （`CardManager.ResolveDeath` 在卡离场前广播 `OnCardDied`，此时 `CurrentZone` 与 `zoneAtDeath` 均为 `AreaZone`，
    ///     若声明为 `Graveyard` 会被 `IsEffectActiveInZone` 静默跳过）；
    ///     动作采用 NP51 墓地集合短语 `MoveToZone{"我方墓地:名称:无名尸体","手牌","正面","自己"}`。
    /// </summary>
    public static class BQ078_zhuanyeqingliyuan_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ078_zhuanyeqingliyuan", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 【暴露】公开
            var pub = KeywordEffects.Public("BQ078_1_ExposedPublic");
            pub.CardText = "【暴露】公开";
            pub.ContinuousPrereq = "本方秘社有【暴露】标志";
            pub.PrereqSpec = new ContinuousPrereqSpec
            {
                Kind = PrereqKind.CouncilMark,
                Param = CouncilMarks.Exposed,
                Amount = 1,
            };
            pub.FaqNote = "本方秘社上有【暴露】标志时本卡才具有「公开」；标志被移除后立即失去。";
            data.EffectDataList.Add(pub);

            // ② 进场触发：目标玩家牌库顶四张 → 该玩家墓地
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ078_2_EnterMillTargetPlayer4",
                CardText = "进场触发：将目标玩家牌库顶的四张牌置于该玩家的墓地。",
                Timing = EffectTiming.EnterTrigger,
                Scope = ZoneScope.AreaZone,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Player,
                    NeedsSelection = true,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.MillTopToGraveyard,
                        Args = new Array<string> { "4", "目标玩家" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "可指定任意玩家（含自己），将其牌库顶至多四张牌置于该玩家的墓地。",
            });

            // ③ 死亡触发：本方墓地中一张名为「无名尸体」的牌 → 手中
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ078_3_DeathReturnUnnamedCorpse",
                CardText = "死亡触发：将你墓地中一张名为无名尸体的牌置于你的手中。",
                Timing = EffectTiming.OnCardDied,
                Scope = ZoneScope.AreaZone,
                EventCardMustBeSelf = true,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.MoveToZone,
                        Args = new Array<string> { "我方墓地:名称:无名尸体", "手牌", "正面", "自己" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "仅本角色自身死亡时触发（`OnCardDied` 在离场前广播，`Scope = AreaZone` + `EventCardMustBeSelf`）；"
                        + "从本方墓地精确筛选卡名为「无名尸体」的牌置入手牌，墓地无该牌时不生效。",
            });
        }
    }
}
