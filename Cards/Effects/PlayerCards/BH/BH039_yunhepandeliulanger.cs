using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BH
{
    /// <summary>
    /// BH039 运河畔的流浪儿（角色 / 人类·罪犯 / 方碑序列 / 费用 1 / 黑忠诚 1 / 死域 / 势力 1 / 防御 1）。
    ///
    /// 卡文：**持续：本方秘社上每有一个【隐秘】，运河畔的流浪儿获得一个［白眼］。
    ///        触发：当运河畔的流浪儿从任意区域置于本方墓地时，若你操控一个或更多副名为圣甲虫产业的本方附属，
    ///        在目标地区上放置一个本方势力标志。**
    ///
    /// 落地要点：
    ///  · ① 持续：`ScaleExpr = "计数:秘社标志:隐秘:自己"` ＋ 双通道授予 `Icon:白眼` ＋ `Attribute:先手调查`；
    ///  · ② 进墓地触发：`OnEnterGraveyard` ＋ `Scope = ZoneScope.Graveyard` ＋ `EventCardMustBeSelf = true`
    ///    （覆盖手牌弃置、牌库磨牌、场上死亡/牺牲等任意区域入墓）；
    ///  · 条件 `ControlsSubNameAttachment`（`Param = "圣甲虫产业"`）检查你是否操控副名精确为「圣甲虫产业」的本方附属；
    ///  · 目标 `NeedsAreaTarget = true` ＋ `Target{ Kind = TargetKind.Area, NeedsSelection = true, AllAreas = true }`
    ///    ＋ `PlaceToken{ "势力标志", "1", "", "目标地区" }`。
    /// </summary>
    public static class BH039_yunhepandeliulanger_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BH039_yunhepandeliulanger", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 持续：本方秘社上每有一个【隐秘】，获得一个［白眼］
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH039_1_ScaleWhiteEyePerSecret",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "本方秘社上每有一个【隐秘】",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    ScaleExpr = "计数:秘社标志:隐秘:自己",
                },
                ContinuousEffect = "本方秘社上每有一个【隐秘】，运河畔的流浪儿获得一个［白眼］",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Icon", Value = "白眼", Amount = 1 },
                    new EffectGrant { Kind = "Attribute", Value = "先手调查", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                CardText = "持续：本方秘社上每有一个【隐秘】，运河畔的流浪儿获得一个［白眼］。",
                FaqNote = "按本方秘社当前【隐秘】标志数实时缩放，每 1 个授予 1 个［白眼］（+1 先手调查）。",
            });

            // ② 触发：从任意区域置于本方墓地时，若操控副名为圣甲虫产业的本方附属，在目标地区放置本方势力标志
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH039_2_OnEnterGraveyardPlacePower",
                Timing = EffectTiming.OnEnterGraveyard,
                Scope = ZoneScope.Graveyard,
                EventCardMustBeSelf = true,
                Forced = false,
                Condition = new EffectCondition
                {
                    Predicate = "ControlsSubNameAttachment",
                    Param = "圣甲虫产业",
                },
                NeedsAreaTarget = true,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Area,
                    NeedsSelection = true,
                    AllAreas = true,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceToken,
                        Args = new Array<string> { "势力标志", "1", "", "目标地区" },
                    },
                },
                Duration = "瞬时",
                CardText = "触发：当运河畔的流浪儿从任意区域置于本方墓地时，若你操控一个或更多副名为圣甲虫产业的本方附属，在目标地区上放置一个本方势力标志。",
                FaqNote = "从场上死亡、手牌弃置或牌库置墓均触发；需操控至少一个副名为「圣甲虫产业」的本方附属，任选合法地区放置 1 枚本方势力标志。",
            });
        }
    }
}
