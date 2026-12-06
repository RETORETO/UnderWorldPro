using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ089 生化改造手术（事务 / 研究 / 费用 2 / 方碑序列）。
    /// 卡文：
    ///   非资产
    ///   行动：选择目标地区，将你墓地中印刷费用小于或等于3的目标角色牌放置进场并置于该地区。
    ///         若本方秘社上有【隐秘】，则改为将你墓地中印刷费用小于或等于5的目标角色牌放置进场并置于该地区。
    ///
    /// 实现要点：
    ///  ① `非资产`：`KeywordEffects.NonAsset()`。
    ///  ② `行动`（`OnSorceryCast` ＋ `PlayTiming.MainPhase` ＋ `TargetSlots` 双槽，同 JC092/JC133）：
    ///     · 槽 0：`TargetKind.Area`（必选目标地区）；
    ///     · 槽 1：`TargetKind.Graveyard`（必选，`Filter = "类别:角色"`，`Friendly` ＋
    ///       `TargetRestriction.CostAtMostWithCouncilMarkBonus`，`Param = "隐秘,3,5"`）：
    ///       无【隐秘】时印刷费用 ≤ 3；本方秘社有 ≥1 枚【隐秘】标志时印刷费用 ≤ 5（二段阶跃，不随标志数累加）。
    ///     · 动作：`PutToArea{"正面"}`。
    /// </summary>
    public static class BQ089_shenghuagaizaoshoushu_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ089_shenghuagaizaoshoushu", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 非资产
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "BQ089_1_NonAsset";
            nonAsset.CardText = "非资产";
            data.EffectDataList.Add(nonAsset);

            // ② 行动：选目标地区 + 本方墓地印刷费用 ≤3（有【隐秘】则 ≤5）的目标角色牌放置进场
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ089_2_ReviveGraveyardCharacterByHiddenCap",
                CardText = "行动：选择目标地区，将你墓地中印刷费用小于或等于3的目标角色牌放置进场并置于该地区。若本方秘社上有【隐秘】，则改为将你墓地中印刷费用小于或等于5的目标角色牌放置进场并置于该地区。",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.MainPhase,
                Forced = true,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                TargetSlots = new Array<TargetSlot>
                {
                    new TargetSlot
                    {
                        Label = "目标地区",
                        Hint = "将你墓地中的目标角色牌放置进场并置于该地区",
                        Optional = false,
                        Spec = new TargetSpec { Kind = TargetKind.Area, NeedsSelection = true },
                    },
                    new TargetSlot
                    {
                        Label = "你墓地中的角色牌",
                        Optional = false,
                        Spec = new TargetSpec
                        {
                            Kind = TargetKind.Graveyard,
                            NeedsSelection = true,
                            Filter = "类别:角色",
                            Restrictions = new Array<TargetRestriction>
                            {
                                TargetRestriction.Friendly,
                                TargetRestriction.CostAtMostWithCouncilMarkBonus,
                            },
                            Param = "隐秘,3,5",
                        },
                    },
                },
                MinChosenSlots = 1,
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.PutToArea,
                        Args = new Array<string> { "正面" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "双槽目标（目标地区＋本方墓地角色牌）；无【隐秘】标志时费用上限为 3，本方秘社有 ≥1 枚【隐秘】标志时上限阶跃为 5（多枚【隐秘】仍为 5）。",
            });
        }
    }
}
