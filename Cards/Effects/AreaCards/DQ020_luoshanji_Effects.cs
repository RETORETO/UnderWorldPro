using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.AreaCards
{
    /// <summary>
    /// DQ020 洛杉矶 —— 地区卡"赢取触发"效果。
    ///
    /// 卡文：赢取触发：每位玩家预测X。X 为该玩家操控的**所有角色**拥有的［黑眼］和［白眼］图标数量之和 **+2**。
    ///
    /// 实现：`Predict{"图标:黑眼,白眼","每位玩家","2"}`
    ///  · `Args[0]="图标:黑眼,白眼"` ⇒ X 逐玩家计算：该玩家每个**正面角色**的【黑眼】(调查) +【白眼】(先手调查)
    ///    图标数求和（用户 2026-11-02 口径：**含授予总值**，＝印刷值 ＋ 7c 授予账本）；
    ///  · `Args[2]="2"` ⇒ 附加常数 +2；
    ///  · 逐位**串行 await**：预测的分配窗不能并发下发（会互相覆盖）。
    /// 口径说明：只统计**正面**角色（暗藏者效果休眠、不提供图标）；图标名走唯一映射 `IconToAttribute`。
    /// </summary>
    public static class DQ020_luoshanji_Effects
    {
        public static void RegisterAll()
            => AreaEffectFactory.Register("DQ020_luoshanji", Build);

        private static void Build(AreaCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "DQ020_A_WinTriggerPredictByIcons",
                Timing = EffectTiming.AreaWinTrigger,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.None,
                    MassMode = MassMode.Single,
                    NeedsSelection = false,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Predict,
                        // X = 该玩家所有正面角色的【黑眼】+【白眼】图标数之和（含授予），再 +2
                        Args = new Array<string> { "图标:黑眼,白眼", "每位玩家", "2" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "赢取洛杉矶：每位玩家各预测X，X＝该玩家所有角色的［黑眼］［白眼］图标数量之和 +2。",
            });
        }
    }
}
