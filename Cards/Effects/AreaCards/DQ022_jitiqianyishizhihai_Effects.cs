using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.AreaCards
{
    /// <summary>
    /// DQ022 集体潜意识之海 —— 地区卡"赢取触发"效果（**只做赢取部分**）。
    ///
    /// 卡文（赢取触发）：将所有**其他地区**上的角色移回其拥有者的手上。
    /// （该卡另有持续效果"所有位于本地区的角色获得灵体"——属**地区持续能力**子系统，本批次暂缓。）
    ///
    /// 实现：`Target{Kind=Character, MassMode=AllInArea, AllAreas=true}` + `Bounce`
    ///  · 群体集合 = 全部争夺区的所有**正面角色**（`IncludeCovert` 不开：暗藏者不是"角色"）；
    ///  · 每张各执行一次 `Bounce` ⇒ `CardManager.ReturnCardToHand`（回其**拥有者**手中）。
    ///
    /// 关于"**其他**地区"：赢取触发是流程**第5步**，此时被赢取地区内的卡已在本条目结算时
    /// （`AreaManager.ResolveAreaWon` 步骤3）全部归位离场 ⇒ 该地区已空，
    /// "所有其他地区上的角色"与"全场所有角色"在本时点等价（无需额外排除标志）。
    /// </summary>
    public static class DQ022_jitiqianyishizhihai_Effects
    {
        public static void RegisterAll()
            => AreaEffectFactory.Register("DQ022_jitiqianyishizhihai", Build);

        private static void Build(AreaCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "DQ022_A_WinTriggerBounceOtherAreas",
                Timing = EffectTiming.AreaWinTrigger,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    MassMode = MassMode.AllInArea,
                    AllAreas = true,               // 所有地区（含任务地区）
                    NeedsSelection = false,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Bounce,
                    },
                },
                Duration = "瞬时",
                FaqNote = "赢取集体潜意识之海：将所有其他地区上的角色移回其拥有者手中。",
            });

            // 【批次3·2026-11-02 补齐持续部分】卡文「持续：所有位于本地区的角色获得灵体」。
            // 走 `AreaWideGrants`：地区卡不在任何 Zone 里，故由 `EffectEngine.ReapplyAreaWideKeywordGrants`
            // 统一施加/撤销（范围＝该地区内**正面朝上**的全部角色，双方都在内）。
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "DQ022_B_ContinuousAreaSpirit",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "所有位于本地区的角色获得【灵体】",
                AreaWideGrants = true,
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "灵体", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "本地区内所有角色（含对手的）都获得【灵体】；暗藏者不获得持续规则。",
            });
        }
    }
}
