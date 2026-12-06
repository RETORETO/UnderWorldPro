using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM097 衰变计时器（附属 / 法器）。
    ///
    /// 卡文：
    ///   结附于本方秘社
    ///   快速行动，横置：在衰变计时器上放置一个时间标志。
    ///   快速行动，横置：将衰变计时器上的所有时间标志移动到目标角色或附属上。
    ///                 你只能在本方秘社上有【隐秘】时才能发动本能力。
    ///
    /// 落地十问要点：
    ///  · 「横置」的落点＝**本附属自己** ⇒ `ActivateCondition="横置本角色"`（附属走同一段逻辑）。
    ///  · 「放在本卡上」＝ `PlaceCounter{"时间标志","1","自身"}`（缺省主体就是来源，但显式写更清楚）。
    ///  · 「把本卡上所有时间标志移到目标」用第三个参数限定类别。
    ///  · 发动前判断本方秘社的隐秘。合法入栈后沿用发动时的许可。
    /// </summary>
    public static class WM097_shuaibianjishiqi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM097_shuaibianjishiqi", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Array<TargetRule>
            {
                new TargetRule
                {
                    Kind = TargetKind.Council,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },
                },
            };

            // ① 快速行动，横置：在本卡上放一个时间标志
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM097_1_TapPlaceTimeMarker",
                Timing = EffectTiming.AttachmentActivated,
                RequireSourceVersionUnchanged = true,
                ActivateWindow = "快速",
                ActivateCondition = "横置本角色",
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceCounter,
                        Args = new Array<string> { "时间标志", "1", "自身" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "快速行动＋横置本附属：在本附属上放置一个时间标志。",
            });

            // ② 快速行动，横置：把本卡上所有时间标志移到目标角色或附属（需本方秘社有【隐秘】）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM097_2_MoveAllTimeMarkersToTarget",
                Timing = EffectTiming.AttachmentActivated,
                RequireSourceVersionUnchanged = true,
                ActivateWindow = "快速",
                ActivateCondition = "横置本角色",
                Condition = new EffectCondition
                {
                    Predicate = "CouncilMarkAtLeast",
                    Param = "隐秘,1",
                    PredicateAtTriggerOnly = true,
                },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    KindAlt = TargetKind.Attachment,
                    NeedsSelection = true,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.MoveAllCounters,
                        Args = new Array<string> { "自身", "目标", "时间标志" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "快速行动＋横置本附属：把本附属上的**所有**时间标志移到目标角色或附属上；"
                        + "只在本方秘社有【隐秘】标志时可以发动。"
                        + "本附属没有时间标志时移动 0 个。",
            });
        }
    }
}
