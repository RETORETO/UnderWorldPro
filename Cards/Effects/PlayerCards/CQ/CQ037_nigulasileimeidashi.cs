using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.CQ
{
    /// <summary>
    /// CQ037 尼古拉斯·勒梅大师 效果（角色，费用 5 ＋ 棕忠诚 1；人类/法师/炼金；炼金师学会）。
    /// 卡文：**【隐秘】领袖　【隐秘】传闻　进场触发：进行一次隐秘对抗。本次隐秘对抗中你所展示的牌获得+4。
    ///        触发：当你赢得一次隐秘对抗时，在目标地区上生成一个炼金巨像角色指示物。**
    ///
    /// 本轮实现第③④条（首轮），第①②条待读取侧修复（本轮 NP42 后已补齐）：
    ///  ③ 进场触发：先给"下一次隐秘对抗"挂 +4 加成，**然后**进行一次隐秘对抗。
    ///     · 顺序不可颠倒（`NextSecretDuelBonus` 是"下一次对抗"的一次性修正，先挂后打）；
    ///     · 加成只作用于**你所展示的牌**（`NextSecretDuelBonus` 按玩家登记，先例 CQ009/CQ025 同款）。
    ///  ④ 赢得隐秘对抗（`OnSecretDuelWon` ＋ `WinnerIsSelf`）→ 目标地区生成炼金巨像角色指示物
    ///     （模板 `TK004_lianjinjuxiang`）。
    ///
    /// 【2026-11-16 更新·NP42 落地后已补齐 ①②】曾因"前提门禁在关键词读取侧没打通"而整段不做：
    /// 旧 `CardInstance.HasInherentKeyword` 无视 `PrereqSpec` ⇒ 照现状声明会"没【隐秘】标志也照样有领袖/传闻"。
    /// 该缺陷已修（`HasActiveKeyword` 的模板回退只认无条件印刷词条），且 `LeaderRule.IsLeader` 改走
    /// `InherentKeywordRule`（读前提）——于是本条按 `WM006` 的成熟写法声明：
    /// 持续授予 `Keyword` ＋ `PrereqSpec = CouncilMark(隐秘)`，标志在则成立、消失即撤销
    /// （`CardManager.AddCounter/RemoveCounter` 已挂重判钩子）。
    /// 传闻的触发形态仍由 `KeywordEffects._triggerTemplates` 按关键词合成，前提由
    /// `FamousKeywordRule.HasInherentFamous` 单独把门（卡侧不另写触发）。
    /// </summary>
    public static class CQ037_nigulasileimeidashi_Effects
    {
        /// <summary>炼金巨像角色指示物的模板 UID（`Cards/Data/PlayerCards/TK/TK004_lianjinjuxiang.tres`）。</summary>
        public const string GolemTokenUid = "TK004_lianjinjuxiang";

        public static void Register()
            => CardEffectFactory.Register("CQ037_nigulasileimeidashi", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 【隐秘】领袖 —— 前提：本方秘社上有【隐秘】标志
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ037_1_LeaderIfSecret",
                CardText = "【隐秘】领袖",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "本方秘社有【隐秘】标志",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.CouncilMark,
                    Param = CouncilMarks.Secret,
                    Amount = 1,
                },
                ContinuousEffect = "【隐秘】领袖",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = LeaderRule.Keyword, Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "本方秘社有【隐秘】标志时才具有领袖（第 16.3.10 条：同一**控制者**至多 1 个领袖）；" +
                          "标志消失即失去，领袖上限当场重算。",
            });

            // ② 【隐秘】传闻 —— 同上前提；触发形态由关键词合成通道提供
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ037_2_FamousIfSecret",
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

            // ③ 进场触发：本次隐秘对抗 +4，然后进行一次隐秘对抗
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ037_3_SecretDuelWithBonus4",
                CardText = "进场触发：进行一次隐秘对抗。本次隐秘对抗中你所展示的牌获得+4。",
                Timing = EffectTiming.EnterTrigger,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    // ① 先挂"下一次隐秘对抗"的展示值 +4（一次性修正，`ExpireTurn` 清）
                    new EffectAction { Verb = ActionVerb.NextSecretDuelBonus, Args = new Array<string> { "4" } },
                    // ② 再进行隐秘对抗（内部含"置入手牌→秘密展示→比价→奖励→回牌库底"全套）
                    new EffectAction { Verb = ActionVerb.SecretDuel },
                },
                Duration = "瞬时",
                FaqNote = "加成与对抗是**同一条效果内的两个动作**，先挂加成再打对抗；" +
                          "加成本身只影响本次对抗中本方展示牌的比较值，对抗结束后自然过期。",
            });

            // ④ 赢得隐秘对抗 → 目标地区生成炼金巨像指示物
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ037_4_GolemTokenOnDuelWon",
                CardText = "触发：当你赢得一次隐秘对抗时，在目标地区上生成一个炼金巨像角色指示物。",
                Timing = EffectTiming.OnSecretDuelWon,
                Forced = false,
                Condition = new EffectCondition { Predicate = "WinnerIsSelf" },
                Target = new TargetSpec { Kind = TargetKind.Area, NeedsSelection = true },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.GenerateToken,
                        Args = new Array<string> { GolemTokenUid, "1", "目标地区" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "只在**本方获胜**时触发；与③的进场对抗可以是同一次（进场触发打赢也算）。",
            });
        }
    }
}
