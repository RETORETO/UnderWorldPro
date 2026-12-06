using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM066 原初牧者贝拉斯克斯（角色）。
    ///
    /// 卡文：
    ///   【隐秘】灵体
    ///   【隐秘】传闻
    ///   触发：当原初牧者贝拉斯克斯或另一张卡牌被封印在本方角色或附属上时，若你的资产区具有【紫】，
    ///         在目标地区上生成一个梦魇角色指示物。
    ///
    /// 本文件承载三条（第三条按"自身 / 旁观"拆成两条 `EffectData`，见下）：
    ///  · WM066-3「当**原初牧者贝拉斯克斯或另一张卡牌**被封印在本方角色或附属上时，若资产区具有【紫】，
    ///    在目标地区生成一个梦魇角色指示物」：
    ///    - 收集侧有两条互斥通道：`OnSealed`（**自身**被封印，来源区＝封印区）与
    ///      `OnSealedOther`（旁观：别人被封印）。引擎的自身语义门禁只放行 `card == ctx.SourceCard`，
    ///      所以"或另一张卡牌"必须用 `OnSealedOther` 单独写一条，否则旁观永远收不到；
    ///    - 宿主门禁 `SealedOnFriendlyCharacterOrAttachment=true`：宿主须属**本方**、非暗藏、
    ///      类别含"角色或附属"，与被封印的那张牌是谁无关（`TriggerRegistry.cs:711`）；
    ///    - 「资产区具有【紫】」＝ `AssetLoyaltyAtLeast{Param="颜色:紫,1"}`；
    ///    - 「生成梦魇角色指示物」＝ `GenerateToken{"TK005_mengyan","1","目标地区"}`，模板已在库
    ///      （`TK005_mengyan`：`CardName=梦魇`、`CategoryFlag=33`＝指示物角色）；
    ///    - 两条都 `Forced=false`（卡文写「当…时」无"必须"，触发排序窗可放弃）。
    /// </summary>
    public static class WM066_yuanchumuzhebeilasikesi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM066_yuanchumuzhebeilasikesi", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 【隐秘】灵体
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM066_1_SpiritIfSecret",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "本方秘社有【隐秘】标志",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.CouncilMark,
                    Param = CouncilMarks.Secret,
                    Amount = 1,
                },
                ContinuousEffect = "【隐秘】灵体",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "灵体", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                CardText = "【隐秘】灵体",
                FaqNote = "本方秘社有【隐秘】标志时获得灵体（伤害防止由 DamageRules 消费）。",
            });

            // ② 【隐秘】传闻
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM066_2_FamousIfSecret",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "本方秘社有【隐秘】标志",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.CouncilMark,
                    Param = CouncilMarks.Secret,
                    Amount = 1,
                },
                ContinuousEffect = "【隐秘】传闻",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = FamousKeywordRule.Keyword, Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                CardText = "【隐秘】传闻",
                FaqNote = "本方秘社有【隐秘】标志时本卡才具有传闻。",
            });

            // ③a 旁观：**另一张**卡牌被封印在本方角色或附属上
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM066_3a_NightmareWhenOtherSealed",
                CardText = "触发：当另一张卡牌被封印在本方角色或附属上时，"
                         + "若你的资产区具有【紫】，在目标地区上生成一个梦魇角色指示物。",
                Timing = EffectTiming.OnSealedOther,   // 旁观封印：与 OnSealed 共用同一次广播
                Scope = ZoneScope.AreaZone,            // 本卡此刻在场（争夺区）
                SealedOnFriendlyCharacterOrAttachment = true,   // 宿主＝本方角色或附属（不看被封印的是谁）
                Condition = new EffectCondition
                {
                    Predicate = "AssetLoyaltyAtLeast",
                    Param = "颜色:紫,1",
                },
                Target = new TargetSpec { Kind = TargetKind.Area, NeedsSelection = true },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.GenerateToken,
                        Args = new Array<string> { "TK005_mengyan", "1", "目标地区" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "被封印的可以是任意一方的任意卡（含对方封印自己的牌）；宿主必须是**本方**的角色或附属。"
                        + "本方资产区没有【紫】时不触发。目标地区由发动者选择。",
            });

            // ③b 自身：原初牧者贝拉斯克斯**自己**被封印在本方角色或附属上
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM066_3b_NightmareWhenSelfSealed",
                CardText = "触发：当原初牧者贝拉斯克斯被封印在本方角色或附属上时，"
                         + "若你的资产区具有【紫】，在目标地区上生成一个梦魇角色指示物。",
                Timing = EffectTiming.OnSealed,
                Scope = ZoneScope.SealedZone,          // 自身被封印时来源区＝封印区
                SealedOnFriendlyCharacterOrAttachment = true,
                Condition = new EffectCondition
                {
                    Predicate = "AssetLoyaltyAtLeast",
                    Param = "颜色:紫,1",
                },
                Target = new TargetSpec { Kind = TargetKind.Area, NeedsSelection = true },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.GenerateToken,
                        Args = new Array<string> { "TK005_mengyan", "1", "目标地区" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "本卡自己被封印在本方角色或附属上时同样触发（与「另一张卡牌」是两个互斥的来源，"
                        + "同一次封印不会触发两次）。资产区没有【紫】时不触发。",
            });
        }
    }
}
