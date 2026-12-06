using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ031 雾羽千军（独有角色 / 吸血鬼·忍者 / 副名“红色獠牙” / 王座会 / 费用 3 / 蓝忠诚 1 / 先手调 1 / 战 1 / 先手势 1 / 防 1）。
    ///
    /// 卡文：**【暴露】非资产
    ///        袭击1
    ///        触发：当一个附属结附于本方吸血鬼或忍者上时，目标敌方玩家弃一张手牌。该能力每回合只能发动一次。
    ///        触发：当你赢得一次隐秘对抗时，饮血1（将一张本方墓地中或封印在本方秘社上，名为鲜血的牌放置进场并结附于该角色上）。**
    ///
    /// 落地十问要点：
    ///  · ① `【暴露】非资产`：`KeywordEffects.NonAsset()` ＋ `PrereqKind.CouncilMark(CouncilMarks.Exposed, 1)`；
    ///  · ② `袭击1`：`KeywordEffects.Strike(1)`；
    ///  · ③ 旁观结附触发（`BQ031_2_OnAttachedDiscardEnemy`）：复用 `EffectTiming.OnAttached`（同 `BQ030`）
    ///    ＋ `AttachHostKind = TargetKind.Character` ＋ `AttachHostRelation = "本方"` ＋ `AttachHostFilter = "子类别:吸血鬼,忍者"`
    ///    ＋ `MaxUsesPerTurn = 1` ＋ 目标 `Player + Enemy` ＋ `ActionVerb.Discard{"1","目标玩家","自选"}`；
    ///  · ④ 隐秘对抗获胜触发（`BQ031_3_OnSecretDuelWonDrinkBlood`）：`EffectTiming.OnSecretDuelWon` ＋ `Condition = WinnerIsSelf`
    ///    ＋ `ActionVerb.DrinkBlood{"1","自身"}`。
    /// </summary>
    public static class BQ031_wuyuqianjun_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ031_wuyuqianjun", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 【暴露】非资产
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "BQ031_1a_ExposedNonAsset";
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
            strike.EffectId = "BQ031_1b_Strike1";
            data.EffectDataList.Add(strike);

            // ③ 触发：当一个附属结附于本方吸血鬼或忍者上时，目标敌方玩家弃一张手牌（每回合一次）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ031_2_OnAttachedDiscardEnemy",
                CardText = "触发：当一个附属结附于本方吸血鬼或忍者上时，目标敌方玩家弃一张手牌。该能力每回合只能发动一次。",
                Timing = EffectTiming.OnAttached,
                Scope = ZoneScope.AreaZone,
                Forced = false,
                MaxUsesPerTurn = 1,
                AttachHostKind = TargetKind.Character,
                AttachHostRelation = "本方",
                AttachHostFilter = "子类别:吸血鬼,忍者",
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Player,
                    NeedsSelection = true,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Enemy },
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Discard,
                        Args = new Array<string> { "1", "目标玩家", "自选" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "任意附属结附于本方正面吸血鬼或忍者角色（含自身）时触发，令目标敌方玩家自选弃一张手牌；每回合限发动一次。",
            });

            // ④ 触发：当你赢得一次隐秘对抗时，饮血1
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ031_3_OnSecretDuelWonDrinkBlood",
                CardText = "触发：当你赢得一次隐秘对抗时，饮血1（将一张本方墓地中或封印在本方秘社上，名为鲜血的牌放置进场并结附于该角色上）。",
                Timing = EffectTiming.OnSecretDuelWon,
                Scope = ZoneScope.AreaZone,
                Forced = false,
                Condition = new EffectCondition { Predicate = "WinnerIsSelf" },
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
                FaqNote = "控制者赢得隐秘对抗（不含平局或对手获胜）且雾羽千军正面在场时，触发令雾羽千军饮血 1。",
            });
        }
    }
}
