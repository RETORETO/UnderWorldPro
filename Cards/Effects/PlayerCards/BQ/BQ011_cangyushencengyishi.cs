using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ011 藏于深层意识（事务，法术/心灵，帷幕守望，费用 1，白忠诚 1，心领域）。
    /// 卡文：
    ///   行动：从你的牌库中寻找一张牌，将该牌封印在本方秘社上，然后洗牌。若本方秘社上有【隐秘】，则改为寻找三张牌，
    ///   神秘学博弈2。（手牌行动2，从你手中弃掉此牌：进行一次隐秘对抗。）
    /// </summary>
    public static class BQ011_cangyushencengyishi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ011_cangyushencengyishi", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 行动：从牌库寻找 1 张（本方秘社有【隐秘】时改为 3 张）牌封印在本方秘社上，然后洗牌
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ011_1_SearchDeckSealOnCouncil",
                CardText = "行动：从你的牌库中寻找一张牌，将该牌封印在本方秘社上，然后洗牌。若本方秘社上有【隐秘】，则改为寻找三张牌。",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.MainPhase,
                Forced = true,
                Condition = new EffectCondition
                {
                    Predicate = "Always",
                    BranchPredicate = "CouncilMarkAtLeast",
                    Param = "隐秘,1",
                    ElseBranch = new Array<EffectAction>
                    {
                        new EffectAction
                        {
                            Verb = ActionVerb.Search,
                            Args = new Array<string> { "", "封印", "本方秘社", "牌库", "自己", "", "" },
                        },
                    },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Search,
                        Args = new Array<string> { "", "封印", "本方秘社", "牌库", "自己", "", "3" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "结算时若本方秘社有【隐秘】标志则从本方牌库强制寻找 3 张（不足则取全部）任意牌封印在本方秘社上并洗牌；否则寻找 1 张封印在本方秘社上并洗牌（不展示）。",
            });

            // ② 神秘学博弈2
            data.EffectDataList.Add(KeywordEffects.MysticGambit(
                cost: 2,
                effectId: "BQ011_2_MysticGambit2"));
        }
    }
}
