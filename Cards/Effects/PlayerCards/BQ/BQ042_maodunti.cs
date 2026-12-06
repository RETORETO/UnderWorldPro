using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ042 矛盾体（角色，熵/法师/罪犯，鸣钟教派，费用 1，红，死领域）。
    /// 卡文：
    ///   【隐秘】灵体
    ///   时间标志1
    ///   行动，自矛盾体上移除一个时间标志：消灭目标结附于本地区或秘社上的附属。该能力每回合只能发动一次。
    /// </summary>
    public static class BQ042_maodunti_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ042_maodunti", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 【隐秘】灵体
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ042_1_SecretSpirit",
                CardText = "【隐秘】灵体",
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
                FaqNote = "本方秘社上有【隐秘】标志时，本角色获得关键词「灵体」。",
            });

            // ② 时间标志1（强制进场触发，给本卡添加 1 个时间标志）
            var marker = KeywordEffects.Marker("时间标志", 1, "BQ042_2_TimeMarker1");
            data.EffectDataList.Add(marker);

            // ③ 行动，自矛盾体上移除一个时间标志：消灭目标结附于本地区或秘社上的附属。该能力每回合只能发动一次。
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ042_3_RemoveTimeMarkerDestroyAttachment",
                CardText = "行动，自矛盾体上移除一个时间标志：消灭目标结附于本地区或秘社上的附属。该能力每回合只能发动一次。",
                Timing = EffectTiming.CharacterActivated,
                ActivateWindow = "行动",
                Cost = 0,
                MaxUsesPerTurn = 1,
                Forced = false,
                CounterCost = new CounterCostSpec
                {
                    Markers = new Array<string> { "时间标志", "时间标记" },
                    Amount = 1,
                    SelfOnly = true, // 卡文点名「自矛盾体上移除」：仅限本卡自身的时间标志
                },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Attachment,
                    NeedsSelection = true,
                    IsLocalZone = true,
                    Restrictions = new Array<TargetRestriction>
                    {
                        TargetRestriction.LocalZone,
                        TargetRestriction.AttachedToArea,
                    },
                    SpecAlt = new TargetSpec
                    {
                        Kind = TargetKind.Attachment,
                        NeedsSelection = true,
                        Restrictions = new Array<TargetRestriction> { TargetRestriction.HostIsCouncil },
                    },
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Destroy },
                },
                Duration = "瞬时",
                FaqNote = "仅能从矛盾体自身移除时间标志（SelfOnly=true）；目标为结附于本地区或任一方秘社上的附属（JC043 同款 SpecAlt）；每回合限一次。",
            });
        }
    }
}
