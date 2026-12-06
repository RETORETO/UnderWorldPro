using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ013 召现雷霆（事务 / 法术·力场·灾难 / 费用 4 / 帷幕守望）。
    /// 卡文：
    ///   额外费用：横置任意数量的本方法师角色，你每横置一个角色，打出召现雷霆所需的费用就减少1。
    ///   行动：选择目标地区，对该地区上所有已横置的角色造成4点伤害，然后横置所有未横置的角色。
    ///
    /// 实现要点：
    ///  · 额外费用：`ExtraCostKind.TapAnySubCategory` ＋ `TapSubCategory = "法师"` ＋ `Mandatory = false`
    ///    （与 LC008 破除同源：横置任意数量未横置本方法师角色，每横置 1 个减 1 费，可横置 0 个）。
    ///  · 行动：`OnSorceryCast` ＋ `PlayTiming.MainPhase` ＋ `TargetRules = [Area]` ＋ `TargetSpec { MassMode.AllInArea, MassSequential = true }`：
    ///    ① `DealDamage{"4"}` ＋ `MassInArea = true` ＋ `MassFilter = "已横置"`；
    ///    ② `Tap` ＋ `MassInArea = true` ＋ `MassFilter = "未横置"` ＋ `ThenDependent = false`（遵循 `C-BQ013`：
    ///       即便目标地区没有已横置角色、第 1 段造成 0 伤，第 2 段仍照常横置该地区所有未横置角色）。
    /// </summary>
    public static class BQ013_zhaoxianleiting_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ013_zhaoxianleiting", Build);

        private static void Build(PlayerCardData data)
        {
            // 额外费用：横置任意数量的本方法师角色，每横置 1 个减 1 费
            data.ExtraCost = new ExtraCostSpec
            {
                Kind = ExtraCostKind.TapAnySubCategory,
                TapSubCategory = "法师",
                Mandatory = false,
            };

            // 打出目标：选择目标地区
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Area),
            };

            // 行动：对该地区上所有已横置的角色造成4点伤害，然后横置所有未横置的角色
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ013_1_DamageTappedAndTapUntappedInArea",
                CardText = "行动：选择目标地区，对该地区上所有已横置的角色造成4点伤害，然后横置所有未横置的角色。",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.MainPhase,
                Forced = true,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    MassMode = MassMode.AllInArea,
                    MassSequential = true,
                    CanTargetSelf = true,
                    NeedsSelection = false,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.DealDamage,
                        Args = new Array<string> { "4" },
                        MassInArea = true,
                        MassFilter = "已横置",
                    },
                    new EffectAction
                    {
                        Verb = ActionVerb.Tap,
                        MassInArea = true,
                        MassFilter = "未横置",
                        ThenDependent = false,
                    },
                },
                Duration = "瞬时",
                FaqNote = "按序执行两段群体动作：先对目标地区所有已横置角色造成 4 点伤害，再横置该地区所有未横置角色；"
                        + "两段独立（无已横置角色时第 2 段照常横置未横置角色），且群体效果不受屏障阻挡。",
            });
        }
    }
}
