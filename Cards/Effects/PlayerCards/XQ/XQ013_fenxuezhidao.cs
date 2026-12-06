using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XQ
{
    /// <summary>
    /// XQ013 焚血之道 效果（附属卡，子类别 道途/吸血鬼，费用 1，紫；结附于本方秘社）。
    /// 卡文：**结附于本方秘社　你只能操控至多一个道途。
    ///       持续：所有本方吸血鬼角色，其能力框内的［黑眼］［黑星］和［白眼］［白星］能力图标都替换成［黑刀］。**
    ///
    /// 实现：
    ///  · 前缀「结附于本方秘社」＝打出目标规则 `Council + Friendly`（与 JC034 心兽之道同款；
    ///    **不能省**——`CardManager.IsLegalPlayTarget` 逐条裁决 `TargetRules`，空表＝任何目标都不合法）。
    ///  · 「你只能操控至多一个道途」＝ `StaticKind.UniquePathAtMostOne`（`Timing = Static`），
    ///    消费点＝`PathRule`（与【领袖】同一套：超出上限由该控制者选择一个牺牲）。
    ///  · 持续图标替换＝**本批新增**的 `EffectData.IconRewrites`（`IconRewriteSpec`）：
    ///    卡文把这四类图标**都**换成［黑刀］ ⇒ **一条映射、四个来源图标**（一条记录只承载一个目标图标；
    ///    拆成两条会让 7e 叠加层按"每条记录各自计数"重复转移数值）。
    ///    受影响范围＝`IconRewriteVictim.AllyCharactersOfSubCategory` + `Param="吸血鬼"`（本方、正面角色）。
    ///    引擎侧由 `EffectEngine.ReapplyPersistentIconRewrites` 统一重算（随来源/受害集合变化幂等重建）。
    /// </summary>
    public static class XQ013_fenxuezhidao_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XQ013_fenxuezhidao", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Godot.Collections.Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Council, TargetRestriction.Friendly),
            };

            // ① 你只能操控至多一个道途（静止规则）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ013_A_UniquePathAtMostOne",
                Timing = EffectTiming.Static,
                StaticEffects = new Array<StaticEffect>
                {
                    new StaticEffect { Kind = StaticKind.UniquePathAtMostOne },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "同一玩家至多操控 1 个道途；超出上限时立刻由该玩家选择一个牺牲（规则性结算，不入堆叠）。",
            });

            // ② 持续：本方吸血鬼角色的 黑眼/黑星/白眼/白星 → 黑刀
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ013_B_RewriteAllyVampireIcons",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AttachTarget,   // 结附在秘社上时生效（显式声明，避免生效区判定漏收集）
                ContinuousPrereq = "常驻",
                ContinuousEffect = "所有本方吸血鬼角色的［黑眼］［黑星］［白眼］［白星］都替换成［黑刀］",
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                IconRewrites = new Array<IconRewriteSpec>
                {
                    new IconRewriteSpec
                    {
                        SrcIcons = new Array<string> { "黑眼", "黑星", "白眼", "白星" },
                        DstIcon = "黑刀",
                        Victim = IconRewriteVictim.AllyCharactersOfSubCategory,
                        Param = "吸血鬼",
                    },
                },
                Duration = "常驻",
                FaqNote = "所有本方吸血鬼角色的 黑眼/黑星/白眼/白星 图标全部替换为黑刀（调查/势力/先手调查/先手势力 ⇒ 战斗）。"
                        + "替换是持续状态：本卡离场或不再结附时立即还原。",
            });
        }
    }
}
