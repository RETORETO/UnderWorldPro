using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ032 宴会司仪（角色 / 吸血鬼 / 王座会 / 费用 3 / 蓝忠诚 1 / 先手调 1 / 先手势 1 / 防 1）。
    ///
    /// 卡文：**【暴露】非资产
    ///        袭击1
    ///        现身触发：饮血2（将至多两张本方墓地中和/或封印在本方秘社上，名为鲜血的牌放置进场并结附于该角色上）。
    ///        神秘学博弈2。（手牌行动2，从你手中弃掉此牌：进行一次隐秘对抗。）**
    ///
    /// 落地十问要点：
    ///  · ① `【暴露】非资产`：`KeywordEffects.NonAsset()` ＋ `PrereqKind.CouncilMark(CouncilMarks.Exposed, 1)`；
    ///  · ② `袭击1`：`KeywordEffects.Strike(1)`；
    ///  · ③ `现身触发：饮血2`：`Timing = UncoverTrigger` ＋ `Forced = false` ＋ `ActionVerb.DrinkBlood{"2","自身"}`
    ///    （支持从墓地与本方秘社封印区跨源混合选择 0..2 张「鲜血」依次结附至自身）；
    ///  · ④ `神秘学博弈2`：直接复用 `KeywordEffects.MysticGambit(cost: 2, effectId: "BQ032_3_MysticGambit2")`。
    /// </summary>
    public static class BQ032_yanhuisiyi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ032_yanhuisiyi", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 【暴露】非资产
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "BQ032_1a_ExposedNonAsset";
            nonAsset.CardText = "【暴露】非资产";
            nonAsset.ContinuousPrereq = "本方秘社上有【暴露】标志";
            nonAsset.PrereqSpec = new ContinuousPrereqSpec
            {
                Kind = PrereqKind.CouncilMark,
                Param = CouncilMarks.Exposed,
                Amount = 1,
            };
            nonAsset.FaqNote = "仅当本方秘社上有【暴露】标志时具有「非资产」；无【暴露】时可用于建立资产。";
            data.EffectDataList.Add(nonAsset);

            // ② 袭击1
            var strike = KeywordEffects.Strike(1);
            strike.EffectId = "BQ032_1b_Strike1";
            data.EffectDataList.Add(strike);

            // ③ 现身触发：饮血2
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ032_2_UncoverDrinkBlood2",
                CardText = "现身触发：饮血2（将至多两张本方墓地中和/或封印在本方秘社上，名为鲜血的牌放置进场并结附于该角色上）。",
                Timing = EffectTiming.UncoverTrigger,
                Scope = ZoneScope.AreaZone,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.DrinkBlood,
                        Args = new Array<string> { "2", "自身" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "仅在从暗藏态现身时触发（正面直接打出不触发）；可从本方墓地和/或本方秘社封印区选至多 2 张「鲜血」结附至宴会司仪。",
            });

            // ④ 神秘学博弈2（直接复用 KeywordEffects.MysticGambit）
            data.EffectDataList.Add(KeywordEffects.MysticGambit(
                cost: 2,
                effectId: "BQ032_3_MysticGambit2",
                cardText: "神秘学博弈2。（手牌行动2，从你手中弃掉此牌：进行一次隐秘对抗。）"));
        }
    }
}
