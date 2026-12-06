using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM030 狂热信众（角色 / 人类·邪教徒 / 费用 2 / 鸣钟教派）。
    ///
    /// 卡文：
    ///   持续：所有位于已毁灭的地区的本方邪教徒角色获得［黑星］。
    ///   持续：若本方秘社上有【隐秘】【隐秘】，则所有本方邪教徒角色获得［黑眼］。
    ///
    /// 落地：
    ///  · ②「若本方秘社上有【隐秘】【隐秘】」＝持续前提 `PrereqSpec{CouncilMark,隐秘,**2**}`
    ///    （`Amount` 就是"几个"，缺省 1 ⇒ 两个必须写 2）；
    ///    「所有本方邪教徒角色」＝光环（`IsAura` ＋ `AuraFilterSubCategory="邪教徒"`），
    ///    来源自身也经过光环候选筛选，当前类别及所在地区均按自身状态求值；
    ///    ［黑眼］＝`EffectGrant{Kind="Icon", Value="黑眼"}`。
    ///  · ①「所有位于**已毁灭的地区**的本方邪教徒角色获得［黑星］」＝光环 ＋
    ///    **`AuraRequiresAreaDestroyed`**（2026-11-28 新增：逐卡按**目标自己**所在地区判
    ///    `AreaManager.IsAreaDestroyed`）。旧实现没有这条筛选——`AuraLocalZoneOnly` 比的是
    ///    **来源卡**的地区、`PrereqKind.SelfAreaDestroyed` 读的也是来源自己 ⇒ "谁站在废墟上就给谁"
    ///    写不出来，于是整条被阻塞（写成无条件会白送［黑星］且不报错）。
    ///  · ［黑星］＝`EffectGrant{Kind="Icon", Value="黑星"}`（＝势力图标）。
    /// </summary>
    public static class WM030_kuangrexinzhong_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM030_kuangrexinzhong", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 所有位于已毁灭地区的本方邪教徒角色获得［黑星］
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM030_1_BlackStarInDestroyedArea",
                CardText = "持续：所有位于已毁灭的地区的本方邪教徒角色获得［黑星］。",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "所有位于已毁灭的地区的本方邪教徒角色获得［黑星］",
                IsAura = true,
                AuraRelation = "本方",
                AuraFilterSubCategory = "邪教徒",
                AuraRequiresAreaDestroyed = true,   // 逐卡按目标所在地区判：已毁灭才授予
                AuraFiltersApplyToSource = true,
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Icon", Value = "黑星", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "只给**站在已毁灭地区上**的本方邪教徒角色（按每张卡自己所在地区判）；"
                        + "未毁灭地区的本方邪教徒、敌方邪教徒、非邪教徒一律不给。"
                        + "地区在获得/失去毁灭标志时立即重算（`ReevaluatePrereqs` 同上）。",
            });

            // ② 若本方秘社上有【隐秘】【隐秘】 ⇒ 所有本方邪教徒角色获得［黑眼］
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM030_2_BlackEyeIfTwoSecret",
                CardText = "持续：若本方秘社上有【隐秘】【隐秘】，则所有本方邪教徒角色获得［黑眼］。",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "本方秘社上有两个【隐秘】标志",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.CouncilMark,
                    Param = CouncilMarks.Secret,
                    Amount = 2,                 // 「【隐秘】【隐秘】」＝两个，缺省 1 会少判
                },
                ContinuousEffect = "所有本方邪教徒角色获得［黑眼］",
                IsAura = true,
                AuraKeyByEffect = true,
                AuraRelation = "本方",
                AuraFilterSubCategory = "邪教徒",
                AuraFiltersApplyToSource = true,
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Icon", Value = "黑眼", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "前提是**本方秘社**上同时有**两个**【隐秘】标志；标志被移除后光环立即失效"
                        + "（【隐秘】与【暴露】是互斥双标志，`CouncilMarks` 等量抵消后计数才会变）。"
                        + "不限地区；源卡自身仍为邪教徒时也获得［黑眼］。",
            });
        }
    }
}
