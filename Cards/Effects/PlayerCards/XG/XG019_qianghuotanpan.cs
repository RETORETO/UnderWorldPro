using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XG
{
    public static class XG019_qianghuotanpan_Effects
    {
        public static void Register() => CardEffectFactory.Register("XG019_qianghuotanpan", Build);

        private static TargetSlot SharedArea() => new TargetSlot
        {
            Label = "目标地区", Optional = false,
            Spec = new TargetSpec { Kind = TargetKind.Area, NeedsSelection = true },
        };

        private static TargetSlot Covert(string label) => new TargetSlot
        {
            Label = label, Optional = true, SameAsChosenArea = true,
            Spec = new TargetSpec { Kind = TargetKind.Covert, NeedsSelection = true },
        };

        private static void Build(PlayerCardData data)
        {
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "XG019_1_NonAsset";
            data.EffectDataList.Add(nonAsset);
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG019_2_SelectAreaThenModes", Timing = EffectTiming.OnSorceryCast,
                CardText = "行动：选择目标地区，然后选择一项。若敌方秘社上有【暴露】【暴露】，则改为两项全选。",
                ModePickSharedArea = true, ModePickAllAtOpponentExposure = 2,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Modes = new Array<EffectMode>
                {
                    new EffectMode
                    {
                        Label = "消灭该地区上的至多两个目标暗藏者",
                        CardText = "消灭该地区上的至多两个目标暗藏者。",
                        Effect = new EffectData
                        {
                            EffectId = "XG019_2_DestroyCovert", Timing = EffectTiming.OnSorceryCast,
                            Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false }, SequentialSlots = true,
                            TargetSlots = new Array<TargetSlot> { SharedArea(), Covert("第一个暗藏者"), Covert("第二个暗藏者") },
                            Actions = new Array<EffectAction>
                            {
                                new EffectAction { Verb = ActionVerb.Destroy, TargetSlot = 2 },
                                new EffectAction { Verb = ActionVerb.Destroy, TargetSlot = 3 },
                            },
                        },
                    },
                    new EffectMode
                    {
                        Label = "在该地区生成两个警察指示物角色",
                        CardText = "在该地区生成两个警察指示物角色。",
                        Effect = new EffectData
                        {
                            EffectId = "XG019_2_GeneratePolice", Timing = EffectTiming.OnSorceryCast,
                            Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false }, SequentialSlots = true,
                            TargetSlots = new Array<TargetSlot> { SharedArea() },
                            Actions = new Array<EffectAction>
                            {
                                new EffectAction { Verb = ActionVerb.GenerateToken,
                                    Args = new Array<string> { "TK003_jingcha", "2", "目标地区" } },
                            },
                        },
                    },
                },
            });
        }
    }
}
