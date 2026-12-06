using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ029 赤鳞近卫（角色 / 吸血鬼·忍者 / 王座会 / 费用 2 / 蓝忠诚 2 / 战 1 / 防 1）。
    ///
    /// 卡文：**【暴露】非资产
    ///        袭击1
    ///        额外费用：你可以支付1。
    ///        进场触发：若已支付该牌的额外费用，或本方秘社上有【隐秘】，饮血1（将一张本方墓地中或封印在本方秘社上，名为鲜血的牌放置进场并结附于该角色上）。**
    ///
    /// 落地十问要点：
    ///  · ① `【暴露】非资产`：`KeywordEffects.NonAsset()` ＋ `PrereqKind.CouncilMark(CouncilMarks.Exposed, 1)`；
    ///  · ② `袭击1`：`KeywordEffects.Strike(1)`；
    ///  · ③ `额外费用：你可以支付1`：`ExtraCostKind.PayFixedMana` ＋ `Mandatory = false` ＋ `FixedAmount = 1`
    ///    （支付后于实例写入 `ExtraCostPaid = true`）；
    ///  · ④ `进场触发`：`Timing = EnterTrigger` ＋ `Forced = false` ＋ `Condition = "已支付额外费用或本方秘社有隐秘"`
    ///    ＋ `ActionVerb.DrinkBlood{"1","自身"}`。
    /// </summary>
    public static class BQ029_chilinjinwei_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ029_chilinjinwei", Build);

        private static void Build(PlayerCardData data)
        {
            // 额外费用：你可以支付1
            data.ExtraCost = new ExtraCostSpec
            {
                Kind = ExtraCostKind.PayFixedMana,
                Mandatory = false,
                FixedAmount = 1,
            };

            // ① 【暴露】非资产
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "BQ029_1a_ExposedNonAsset";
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
            strike.EffectId = "BQ029_1b_Strike1";
            data.EffectDataList.Add(strike);

            // ③ 进场触发：若已支付该牌的额外费用，或本方秘社上有【隐秘】，饮血1
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ029_2_EnterDrinkBloodIfExtraOrSecret",
                CardText = "进场触发：若已支付该牌的额外费用，或本方秘社上有【隐秘】，饮血1（将一张本方墓地中或封印在本方秘社上，名为鲜血的牌放置进场并结附于该角色上）。",
                Timing = EffectTiming.EnterTrigger,
                Scope = ZoneScope.AreaZone,
                Forced = false,
                Condition = new EffectCondition
                {
                    Predicate = "已支付额外费用或本方秘社有隐秘",
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.DrinkBlood,
                        Args = new Array<string> { "1", "自身" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "支付了额外费用 1 或本方秘社上有【隐秘】（满足任一即可，两者皆满足亦只饮血 1）时，进场触发令赤鳞近卫饮血 1。",
            });
        }
    }
}
