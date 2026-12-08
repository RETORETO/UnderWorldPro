using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ026_xixuebianfuqun_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ026_xixuebianfuqun", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(KeywordEffects.Public("BQ026_1_Public"));
            var maneuver = KeywordEffects.Maneuver();
            maneuver.EffectId = "BQ026_2_Maneuver";
            maneuver.Scope = ZoneScope.AreaZone;
            data.EffectDataList.Add(maneuver);
            var noEquipment = KeywordEffects.CannotBeAttached();
            noEquipment.EffectId = "BQ026_3_CannotBeEquipped";
            data.EffectDataList.Add(noEquipment);

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ026_4_AttachToLocalVampire",
                Timing = EffectTiming.OnMove,
                Scope = ZoneScope.AreaZone,
                EventCardRequiresFieldCharacter = true,
                Forced = false,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = true,
                    IsLocalZone = true,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.CurrentSubCategory },
                    Param = "吸血鬼",
                },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.Attach, Args = new Array<string> { "目标" }, RequireSourceVersionUnchanged = true },
                },
                CardText = "触发：当吸血蝙蝠群进入一个地区时，你可以将其结附于本地区的目标吸血鬼角色。",
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ026_5_AttachedMovementAndProtection",
                Timing = EffectTiming.Static,
                Scope = ZoneScope.AttachTarget,
                StaticEffects = new Array<StaticEffect> { new() { Kind = StaticKind.CannotMoveWhileAttached } },
                BlocksEnemySorceryTargetingHost = true,
                CardText = "持续：若结附于角色上，吸血蝙蝠群不能移动。受此结附的角色不能成为敌方事务牌的目标。",
            });
        }
    }
}
