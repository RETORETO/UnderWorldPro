using System;
using System.Linq;
using Script.Data.Effects;
using Script.Enums;
using Script.Net;

namespace Script.Manager
{
    /// <summary>Describes the deterministic, single-target effects the BOT can forecast.</summary>
    internal static class QuickResponseForecast
    {
        internal static QuickResponseSnap Describe(EffectData effect, int cost, string source, string area = null)
        {
            if (effect?.Target is not { NeedsSelection: true, Optional: false } target ||
                target.Kind is not (TargetKind.StackCard or TargetKind.Character or TargetKind.Attachment) ||
                target.KindAlt != TargetKind.None || target.SpecAlt != null || target.AdjacentToSourceArea ||
                target.ExcludeAttachHost || effect.NeedsAreaTarget || effect.Modes?.Count is > 0 ||
                MultiTargetSlots.IsMultiTarget(effect) || effect.Actions is not { Count: 1 } actions ||
                actions[0] is not { Optional: false, ThenDependent: false, MassInArea: false } action ||
                !string.IsNullOrEmpty(action.RequirePredicate) || !string.IsNullOrEmpty(action.PerTargetValueExpr)) return null;

            bool counter = action.Verb == ActionVerb.TerminateStackPlay;
            if (counter != (target.Kind == TargetKind.StackCard) || action.Verb is not
                (ActionVerb.TerminateStackPlay or ActionVerb.Destroy or ActionVerb.Bounce or ActionVerb.DealDamage)) return null;
            if (!string.IsNullOrEmpty(target.Filter) && target.Filter is not ("类别:角色" or "类别:附属" or "类别:事务") ||
                target.Restrictions?.Any(rule => rule is not (TargetRestriction.None or TargetRestriction.Enemy or
                    TargetRestriction.Tapped or TargetRestriction.LocalZone or TargetRestriction.StaticSubCategory or
                    TargetRestriction.NotStaticSubCategory or TargetRestriction.CurrentSubCategory or TargetRestriction.NotCurrentSubCategory)) == true)
                return null;
            if (target.IsLocalZone || target.Restrictions?.Contains(TargetRestriction.LocalZone) == true)
            {
                if (area == null) return null;
            }
            else area = null;

            if (effect.SacrificeCost != null || effect.SacrificeManyCost != null || effect.CardCost != null ||
                effect.CounterCost != null || effect.RenownCost > 0 || effect.RenownAltCost > 0 ||
                !string.IsNullOrEmpty(effect.TapCharacterCostFilter) || effect.TargetPendingEntryAimingAtFriendlyCharacter ||
                effect.ActivateCondition is { Length: > 0 } condition && condition != "横置本角色") return null;
            if (action.Args?.Any(arg => arg is "自身" or "结附宿主" or "本地区所有角色") == true) return null;
            int damage = 0;
            if (action.Verb == ActionVerb.DealDamage && (!Script.IO.WebSafeText.TryParseInt(action.Args?.FirstOrDefault(), out damage) || damage <= 0))
                return null;
            return new QuickResponseSnap(source, effect.EffectId, effect.ActivateCondition == "横置本角色" ? source : null,
                effect.MaxUsesPerTurn == 1 || effect.MaxUsesPerGame == 1, cost, (int)target.Kind, (int)action.Verb, damage,
                action.Args?.Any(arg => arg is "不可防止" or "创伤") == true, area, target.Restrictions?.Select(rule => (int)rule).ToArray(),
                target.Filter, target.Param);
        }
    }
}
