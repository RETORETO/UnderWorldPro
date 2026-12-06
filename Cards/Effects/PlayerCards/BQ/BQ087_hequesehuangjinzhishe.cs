using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ087 赫雀瑟，黄金之蛇（角色 / 人类·法师 / 费用 7 / 方碑序列 / 副名：魔特之子 / 独有：赫雀瑟）。
    /// 卡文：
    ///   【暴露】领袖
    ///   【隐秘】传闻
    ///   准备阶段触发：将你墓地中的目标角色放置进场并置于随机地区。
    ///
    /// 实现要点：
    ///  ① `【暴露】领袖`：`KeywordEffects.Leader()` ＋ `PrereqKind.CouncilMark(Exposed, 1)`，
    ///     由 `LeaderRule` 经 `InherentKeywordRule.HasActiveInherentKeyword` 实时校验【暴露】前提。
    ///  ② `【隐秘】传闻`：持续授予关键词 `FamousKeywordRule.Keyword` ＋ `PrereqKind.CouncilMark(Hidden, 1)`，
    ///     由 `FamousKeywordRule` / `TriggerRegistry` 经 `InherentKeywordRule.HasActiveInherentKeyword` 实时校验【隐秘】前提。
    ///  ③ 准备阶段触发：`OnTurnStarted` ＋ `Scope = ZoneScope.AreaZone` ＋ `Forced = false` ＋
    ///     目标 `TargetKind.Graveyard`（`Filter = "类别:角色"`, `Friendly`）＋ `PutToArea{"正面", "", "随机地区"}`
    ///     （落点由 `EffectEngine` 经 `TurnManager.RandomSource` 自全部合法可进入地区随机抽取）。
    /// </summary>
    public static class BQ087_hequesehuangjinzhishe_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ087_hequesehuangjinzhishe", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 【暴露】领袖
            var leader = KeywordEffects.Leader();
            leader.EffectId = "BQ087_1_LeaderIfExposed";
            leader.CardText = "【暴露】领袖";
            leader.ContinuousPrereq = "本方秘社有【暴露】标志";
            leader.PrereqSpec = new ContinuousPrereqSpec
            {
                Kind = PrereqKind.CouncilMark,
                Param = CouncilMarks.Exposed,
                Amount = 1,
            };
            leader.FaqNote = "本方秘社上有【暴露】标志时本卡具有「领袖」；无【暴露】时不计入领袖唯一性。";
            data.EffectDataList.Add(leader);

            // ② 【隐秘】传闻
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ087_2_FamousIfHidden",
                CardText = "【隐秘】传闻",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "本方秘社有【隐秘】标志",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.CouncilMark,
                    Param = CouncilMarks.Hidden,
                    Amount = 1,
                },
                ContinuousEffect = "传闻",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = FamousKeywordRule.Keyword, Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "本方秘社上有【隐秘】标志时本卡具有「传闻」（被效果从手牌或牌库置入墓地时可封印在目标角色上）；无【隐秘】时不触发传闻。",
            });

            // ③ 准备阶段触发：将你墓地中的目标角色放置进场并置于随机地区
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ087_3_PrepStepReviveToRandomArea",
                CardText = "准备阶段触发：将你墓地中的目标角色放置进场并置于随机地区。",
                Timing = EffectTiming.OnTurnStarted,
                Scope = ZoneScope.AreaZone,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Graveyard,
                    NeedsSelection = true,
                    Filter = "类别:角色",
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.PutToArea,
                        Args = new Array<string> { "正面", "", "随机地区" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "每回合准备阶段可指定本方墓地中一张角色牌，将其正面放置进场并经本局随机源落入任意合法地区。",
            });
        }
    }
}
