using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Effects;
using Script.Enums;
using Script.Net;

namespace Script.Manager
{
    /// <summary>Describes the deterministic, single-target effects the BOT can forecast.</summary>
    internal static class QuickResponseForecast
    {
        internal static IEnumerable<QuickResponseSnap> Describe(EffectData effect, int cost, string source, string area = null)
        {
            if (effect == null || !SimplePayment(effect)) yield break;
            if (effect.Modes?.Count is not > 0)
            {
                if (DescribeBranch(effect, effect.Target, effect.Actions, cost, source, area) is { } direct) yield return direct;
                yield break;
            }
            foreach (var mode in effect.Modes)
            {
                if (mode == null || !string.IsNullOrEmpty(mode.RequirePredicate)) continue;
                var branch = mode.Effect;
                if (branch != null && (!SimplePayment(branch) || branch.Modes?.Count is > 0 ||
                    !string.IsNullOrEmpty(branch.ActivateCondition) ||
                    branch.Condition?.Predicate is not (null or "" or "Always"))) continue;
                if (DescribeBranch(effect, branch?.Target ?? mode.Target ?? effect.Target, branch?.Actions ?? mode.Actions,
                        cost, source, area) is { } response) yield return response;
            }
        }

        private static QuickResponseSnap DescribeBranch(EffectData effect, TargetSpec target, IList<EffectAction> actions,
            int cost, string source, string area)
        {
            if (target is not { NeedsSelection: true, Optional: false } ||
                target.Kind is not (TargetKind.StackCard or TargetKind.Character or TargetKind.Attachment) ||
                target.KindAlt != TargetKind.None || target.SpecAlt != null || target.AdjacentToSourceArea ||
                target.ExcludeAttachHost || actions is not { Count: 1 } ||
                actions[0] is not { Optional: false, ThenDependent: false, MassInArea: false,
                    PauseForConfirm: false, RequireActualSacrifice: false } action ||
                action.TargetSlot > 0 || action.DamageSourceSlot > 0 ||
                !string.IsNullOrEmpty(action.RequirePredicate) || !string.IsNullOrEmpty(action.PerTargetValueExpr)) return null;

            bool counter = action.Verb == ActionVerb.TerminateStackPlay;
            if (counter != (target.Kind == TargetKind.StackCard) || action.Verb is not
                (ActionVerb.TerminateStackPlay or ActionVerb.Destroy or ActionVerb.Bounce or ActionVerb.PutCardOnDeckTop or ActionVerb.DealDamage)) return null;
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

            if (action.Args?.Any(arg => arg is "自身" or "结附宿主" or "本地区所有角色") == true) return null;
            int damage = 0;
            if (action.Verb == ActionVerb.DealDamage && (!Script.IO.WebSafeText.TryParseInt(action.Args?.FirstOrDefault(), out damage) || damage <= 0))
                return null;
            bool trauma = action.Verb == ActionVerb.DealDamage && action.Args?.Contains("创伤") == true;
            return new QuickResponseSnap(source, effect.EffectId, effect.ActivateCondition == "横置本角色" ? source : null,
                effect.MaxUsesPerTurn == 1 || effect.MaxUsesPerGame == 1, cost, (int)target.Kind, (int)action.Verb, damage,
                action.Args?.Contains("不可防止") == true, area, target.Restrictions?.Select(rule => (int)rule).ToArray(),
                target.Filter, target.Param) { Trauma = trauma, Uncounterable = effect.PreventStackTermination };
        }

        private static bool SimplePayment(EffectData effect) => !effect.NeedsAreaTarget && !MultiTargetSlots.IsMultiTarget(effect) &&
            effect.SacrificeCost == null && effect.SacrificeManyCost == null && effect.CardCost == null && effect.CounterCost == null &&
            effect.RenownCost == 0 && effect.RenownAltCost == 0 && string.IsNullOrEmpty(effect.TapCharacterCostFilter) &&
            !effect.TargetPendingEntryAimingAtFriendlyCharacter &&
            (string.IsNullOrEmpty(effect.ActivateCondition) || effect.ActivateCondition == "横置本角色");
    }
}
