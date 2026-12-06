using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.BH
{
    /// <summary>
    /// BH016 堕落神父（角色 / 吸血鬼·僧侣 / 王座会 / 费用 2 / 蓝忠诚 1 / 战 1 / 势 1 / 防 1）。
    ///
    /// 卡文：**【隐秘】屏障
    ///        进场触发：若本方秘社上有【隐秘】，饮血1。
    ///        持续：若有其他附属结附于其上，堕落神父获得［黑眼］。**
    ///
    /// 落地十问要点：
    ///  · ① `【隐秘】屏障`：`Timing = Continuous` ＋ `Scope = AreaZone` ＋ `PrereqKind.CouncilMark(CouncilMarks.Secret, 1)`
    ///    → 授予 `Keyword:"屏障"`（秘社失【隐秘】即自动撤销）；
    ///  · ② `进场触发`：`Timing = EnterTrigger` ＋ `Forced = false` ＋ `Condition = CouncilMarkAtLeast("隐秘,1")`
    ///    ＋ `ActionVerb.DrinkBlood{"1","自身"}`（可从本方墓地或本方秘社封印区选至多 1 张「鲜血」结附至自身）；
    ///  · ③ `持续`：`Timing = Continuous` ＋ `Scope = AreaZone` ＋ `PrereqKind.HasAttachedSub("", 1)`
    ///    → 双通道授予 `Icon:"黑眼"` 1 ＋ `Attribute:"调查"` 1（任意附属结附于其上即生效，附属脱离即撤销）。
    /// </summary>
    public static class BH016_duoluoshenfu_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BH016_duoluoshenfu", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 【隐秘】屏障
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH016_1_SecretBarrier",
                CardText = "【隐秘】屏障",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "本方秘社上有【隐秘】",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.CouncilMark,
                    Param = CouncilMarks.Secret,
                    Amount = 1,
                },
                ContinuousEffect = "若本方秘社上有【隐秘】，堕落神父获得屏障",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "屏障", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "仅当本方秘社上具有至少 1 个【隐秘】标志时获得屏障；标志抵消/移除后实时撤销。",
            });

            // ② 进场触发：若本方秘社上有【隐秘】，饮血1
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH016_2_EnterDrinkBloodIfSecret",
                CardText = "进场触发：若本方秘社上有【隐秘】，饮血1。",
                Timing = EffectTiming.EnterTrigger,
                Scope = ZoneScope.AreaZone,
                Forced = false,
                Condition = new EffectCondition
                {
                    Predicate = "CouncilMarkAtLeast",
                    Param = "隐秘,1",
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.DrinkBlood,
                        Args = new Array<string> { "1", "自身" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "仅在本方秘社上有【隐秘】时触发饮血 1：从本方墓地或本方秘社封印区选至多 1 张名为「鲜血」的牌放置进场并结附于堕落神父上。",
            });

            // ③ 持续：若有其他附属结附于其上，堕落神父获得［黑眼］
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH016_3_BlackEyeIfAttached",
                CardText = "持续：若有其他附属结附于其上，堕落神父获得［黑眼］。",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "有附属结附于其上",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.HasAttachedSub,
                    Param = "",
                    Amount = 1,
                },
                ContinuousEffect = "若有其他附属结附于其上，堕落神父获得［黑眼］",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Icon", Value = "黑眼", Amount = 1 },
                    new EffectGrant { Kind = "Attribute", Value = "调查", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "任意附属（如饮血结附的「鲜血」或其他附属）结附于堕落神父上时获得［黑眼］（图标与调查双通道，仅生效一次不叠加）。",
            });
        }
    }
}
