using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.AreaCards
{
    /// <summary>
    /// DQ003 京都 —— 地区卡"赢取触发"效果（赢取流程第5步，赢取者可选是否发动）。
    ///
    /// 卡文（赢取触发）：将**所有非人类角色**翻面为暗藏者。
    ///
    /// 实现：群体 `Latent`——`MassMode.AllInArea` + `AllAreas=true`（全场，不限本地区），
    /// `Filter = "!子类别:人类"`（段前缀 `!` ＝对该段取反，见 `DeckSearchFilter`）。
    ///  · `Kind = Character` 且**不含**暗藏者（`IncludeCovert` 缺省 false）⇒ 已经是暗藏者的不会再翻一次；
    ///  · 引擎既有护栏照常生效：`Latent` 对"已带锁定标记且在静止规则下不能翻面"的卡不结算（由 `Latent` 自身判定）。
    /// </summary>
    public static class DQ003_jingdu_Effects
    {
        public static void RegisterAll()
            => AreaEffectFactory.Register("DQ003_jingdu", Build);

        private static void Build(AreaCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "DQ003_A_WinTriggerLatentNonHuman",
                Timing = EffectTiming.AreaWinTrigger,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,      // 角色（不含暗藏者：已是暗藏者无需再翻）
                    MassMode = MassMode.AllInArea,
                    AllAreas = true,                  // 全场（"所有"，不限本地区）
                    Filter = "!子类别:人类",           // 非人类
                    NeedsSelection = false,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Latent },
                },
                Duration = "瞬时",
                FaqNote = "赢取京都：将全场所有**非人类**角色翻面为暗藏者（已是暗藏者、以及被静止规则禁止翻面的卡不受影响）。",
            });
        }
    }
}
