using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ023_sirenjunxieku_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ023_sirenjunxieku", Build);

        private static void Build(PlayerCardData data)
        {
            const string equipmentOrWeapon = "类别:附属;子类别:装备,武器";
            data.TargetRules = new Array<TargetRule> { TargetRule.Make(TargetKind.Council, TargetRestriction.Friendly) };
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ023_2_QuickEquipmentAndWeapon",
                Timing = EffectTiming.Static,
                Scope = ZoneScope.AttachTarget,
                QuickPlayAttachmentFilter = equipmentOrWeapon,
                CardText = "持续：你可以在【快速】行动的时机打出装备和武器附属。",
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ023_3_SearchEquipmentOrWeapon",
                Timing = EffectTiming.AttachmentActivated,
                Scope = ZoneScope.AttachTarget,
                ActivateWindow = "行动",
                ActivateCondition = "横置本角色",
                Cost = 3,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new()
                    {
                        Verb = ActionVerb.Search,
                        Args = new Array<string> { equipmentOrWeapon, "手牌", "展示" },
                        PauseForConfirm = true,
                    },
                },
                CardText = "行动3，横置：从你的牌库中寻找一张装备或武器牌，展示该牌后将其置于你的手中，然后洗牌。",
            });
        }
    }
}
