using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.CQ
{
    /// <summary>
    /// CQ034 灵能海豚基森 效果（角色，费用 3 ＋ 白忠诚 1；海豚/超能力者）。
    /// 卡文：**非资产　【隐秘】传闻　现身触发：进行一次隐秘对抗。本次隐秘对抗中你所展示的牌获得+2。
    ///        准备步骤触发：若本方秘社上有【隐秘】，检视目标敌方玩家的手牌和牌库顶牌。**
    ///
    /// 四条（全部走既有原语，无新原语）：
    ///  ① 非资产 → `KeywordEffects.NonAsset()`；
    ///  ② 【隐秘】传闻 → 持续授予 `Keyword` ＋ `PrereqSpec=CouncilMark(隐秘)`（NP42 落地后才可能正确成立，
    ///     写法与 `WM006` 逐字同源；传闻的触发形态由关键词合成通道提供，卡侧不另写触发）；
    ///  ③ 现身触发 → `NextSecretDuelBonus 2` **然后** `SecretDuel`：加成本身按"你展示的那张牌"生效，
    ///     而每个玩家在一次隐秘对抗中只展示**一张**牌，故"所展示的牌获得+2"落到总值上就是 +2；
    ///  ④ 准备步骤触发（`OnTurnStarted`，先例 JC055）→ 条件 `CouncilMarkAtLeast(隐秘,1)`，
    ///     目标＝**目标敌方玩家**（`TargetKind.Player` ＋ `Restrictions=Enemy`），
    ///     动作＝`Inspect{"目标玩家手牌"}` ＋ `Inspect{"目标玩家牌库顶"}`（先例 JC057 / JC111，都是私密检视、不改状态）。
    /// </summary>
    public static class CQ034_lingnenghaitunjisen_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("CQ034_lingnenghaitunjisen", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 非资产
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "CQ034_1_NonAsset";
            nonAsset.CardText = "非资产";
            data.EffectDataList.Add(nonAsset);

            // ② 【隐秘】传闻
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ034_2_FamousIfSecret",
                CardText = "【隐秘】传闻",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "本方秘社有【隐秘】标志",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.CouncilMark,
                    Param = CouncilMarks.Secret,
                    Amount = 1,
                },
                ContinuousEffect = "【隐秘】传闻",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = FamousKeywordRule.Keyword, Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "本方秘社有【隐秘】标志时才具有传闻；没有标志时被丢进墓地不触发封印。",
            });

            // ③ 现身触发：本次隐秘对抗中你所展示的牌获得+2，然后进行一次隐秘对抗
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ034_3_SecretDuelWithBonus2",
                CardText = "现身触发：进行一次隐秘对抗。本次隐秘对抗中你所展示的牌获得+2。",
                Timing = EffectTiming.UncoverTrigger,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    // 先挂"下一次隐秘对抗"的展示值 +2，再打对抗（顺序不可颠倒，同 CQ037③）
                    new EffectAction { Verb = ActionVerb.NextSecretDuelBonus, Args = new Array<string> { "2" } },
                    new EffectAction { Verb = ActionVerb.SecretDuel },
                },
                Duration = "瞬时",
                FaqNote = "加成只作用于**本方展示的那张牌**（一次对抗每位玩家只展示一张），对抗结束后自然过期。",
            });

            // ④ 准备步骤触发：本方秘社有【隐秘】⇒ 检视目标敌方玩家的手牌与牌库顶牌
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ034_4_PrepareInspectEnemyHandAndTop",
                CardText = "准备步骤触发：若本方秘社上有【隐秘】，检视目标敌方玩家的手牌和牌库顶牌。",
                Timing = EffectTiming.OnTurnStarted,       // 准备步骤（先例 JC055）
                Forced = false,                            // 卡文只写"触发"，无"强制"⇒ 可选（8.3.3）
                Condition = new EffectCondition { Predicate = "CouncilMarkAtLeast", Param = "隐秘,1" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Player,
                    NeedsSelection = true,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Enemy },   // 卡文点名"敌方玩家"
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Inspect, Args = new Array<string> { "目标玩家手牌" } },
                    new EffectAction { Verb = ActionVerb.Inspect, Args = new Array<string> { "目标玩家牌库顶" } },
                },
                Duration = "瞬时",
                FaqNote = "两条检视都是**私密**查看（只有检视者可见），不改变任何状态、不移动牌；" +
                          "秘社没有【隐秘】标志时整条不收集（条件不满足）。",
            });
        }
    }
}
