using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM012 皓月歌者（角色）。
    ///
    /// 卡文：
    ///   传闻
    ///   进场触发：若本方秘社上没有【暴露】，所有其他本方仙灵和猎手角色获得屏障直到本回合结束。
    ///
    /// 落地十问要点：
    ///  · 「传闻」无条件 ⇒ 只有持续授予关键词一条，触发模板由引擎按关键词合成，卡侧不再写 `Famous()`。
    ///  · 必须是 `Continuous` 条目里的 `ContinuousGrants`，`HasInherentKeyword` 只认这一处。
    /// </summary>
    public static class WM012_haoyuegezhe_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM012_haoyuegezhe", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM012_1_Famous",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "传闻",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = FamousKeywordRule.Keyword, Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                CardText = "传闻",
                FaqNote = "被丢进墓地时由传闻触发（前提不满足时改封印）。",
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM012_2_EnterGrantBarrier",
                CardText = "进场触发：若本方秘社上没有【暴露】，所有其他本方仙灵和猎手角色获得屏障直到本回合结束。",
                Timing = EffectTiming.EnterTrigger,
                Forced = false,   // 普通触发默认可放弃（规则书 8.3.3／十问 §6.4；卡文无「强制」）
                Condition = new EffectCondition { Predicate = "CouncilMarkEquals", Param = CouncilMarks.Exposed + ",0" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = false,
                    MassMode = MassMode.AllInArea,
                    AllAreas = true,
                    CanTargetSelf = false,
                    Filter = "子类别:仙灵,猎手",
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Gain, Args = new Array<string> { "屏障", "1", "目标" } },
                },
                Duration = "直到本回合结束",
            });
        }
    }
}
