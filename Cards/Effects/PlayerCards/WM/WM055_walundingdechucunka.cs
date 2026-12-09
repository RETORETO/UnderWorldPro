using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM055 瓦伦丁的储存卡（附属 / 法器·设备 / 费用 1 / 圣贤 / 副名“新型魔法书”）。
    ///
    /// 卡文：**结附于本方秘社
    ///        触发：当你从手中打出一张法术牌时，在该牌结算并置于墓地后，将该牌从墓地封印在瓦伦丁的储存卡上。
    ///        行动，横置：若本方秘社上有【隐秘】，牺牲瓦伦丁的储存卡。**
    ///
    /// 法术正常结算后进入墓地时收集触发，控制者可在触发排序窗口放弃。入堆叠后按入墓时的版本封印该牌。
    /// </summary>
    public static class WM055_walundingdechucunka_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM055_walundingdechucunka", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 结附于本方秘社
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Council, TargetRestriction.Friendly),
            };

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM055_2_SealResolvedSorcery",
                CardText = "触发：当你从手中打出一张法术牌时，在该牌结算并置于墓地后，将该牌从墓地封印在瓦伦丁的储存卡上。",
                Timing = EffectTiming.OnEnterGraveyard,
                Scope = ZoneScope.AttachTarget,
                GraveyardMatch = GraveyardTriggerMatch.OwnResolvedHandSorcery,
                RequireSourceVersionUnchanged = true,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.Seal, Args = new Array<string> { "触发卡", "自身", "须在墓地" } },
                },
                Duration = "瞬时",
            });

            // ③ 行动，横置：若本方秘社上有【隐秘】，牺牲本卡
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM055_3_SacrificeIfSecret",
                CardText = "行动，横置：若本方秘社上有【隐秘】，牺牲瓦伦丁的储存卡。",
                Timing = EffectTiming.AttachmentActivated,
                Scope = ZoneScope.AttachTarget,
                ActivateWindow = "行动",
                ActivateCondition = "横置本角色",   // 惯例写法：横置本卡自身（附属同样走 IsTapped 判定）
                Cost = 0,                          // 卡文「行动，」后无数字
                Condition = new EffectCondition { Predicate = "CouncilMarkAtLeast", Param = "隐秘,1" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.Sacrifice } },
                Duration = "瞬时",
                FaqNote = "本方秘社没有【隐秘】时按钮不可点（Condition 同时作发动门禁）；牺牲的是本卡自己。",
            });
        }
    }
}
