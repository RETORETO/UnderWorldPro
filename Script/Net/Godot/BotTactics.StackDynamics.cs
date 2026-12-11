using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.IO;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        private bool ApplyStackArrival(StackBoard board, StackEntrySnap entry)
        {
            var arrival = entry.BoardArrival;
            if (arrival.AlreadyInvalid || string.IsNullOrEmpty(entry.SourceUid) ||
                CardTemplateLookup.ResolveByUid(entry.SourceTemplateUid) is not PlayerCardData template) return false;
            int controller = entry.ControllerId > 0 ? entry.ControllerId : entry.OwnerId;
            StackCard host = null;
            if (arrival.HostUid != null && (!board.Cards.TryGetValue(arrival.HostUid, out host) ||
                host.Departure != null || host.Card.IsHidden ||
                host.Card.ControllerId != controller && ProjectedKeyword(host, board, "屏障"))) return false;
            string area = host?.Card.ZoneDetailId ?? arrival.AreaUid;
            if (Region(area) == null) return false;
            var card = new ZoneCardRef
            {
                Uid = entry.SourceUid,
                TemplateUid = template.UID,
                OwnerId = entry.OwnerId,
                ControllerId = controller,
                Zone = arrival.Attachment ? CardZone.AttachedZone : CardZone.AreaZone,
                ZoneDetailId = area,
                IsAttached = arrival.Attachment,
                AttachedToUid = arrival.HostUid,
                CurrentDefense = template.Defense,
                CurrentStrength = template.Strength,
                CurrentPower = template.Power + (controller == _snapshot.FirstPlayerId ? template.FirstStrikePower : 0),
                CurrentInvestigation = template.Investigation,
                CurrentFirstStrikeStrength = template.FirstStrikeStrength,
                CurrentFirstStrikeInvestigation = template.FirstStrikeInvestigation,
                MagicDomains = template.MagicDomains.ToList(),
            };
            bool tapped = !arrival.Attachment && template.HasUnconditionalInherentKeyword("迟缓");
            board.Cards[card.Uid] = new StackCard(card, card.CurrentDefense, tapped, false, 0, Entered: true);
            return true;
        }

        private static bool GrantSourceActive(StackCard source) =>
            source is { Departure: null, TextSuppressed: false } && !source.Card.IsHidden &&
            !source.Card.IsCovert && !source.Card.PrintedEffectsSuppressed;

        private static bool UnconditionalStackDeclaration(EffectData effect) =>
            effect?.Timing == EffectTiming.Continuous &&
            (effect.Condition?.Predicate is null or "" or "Always") &&
            string.IsNullOrEmpty(effect.Condition?.BranchPredicate) &&
            effect.ContinuousPrereq is null or "" or "常驻" &&
            (effect.PrereqSpec == null || effect.PrereqSpec.Kind == PrereqKind.None &&
                effect.PrereqSpec.AnyOf == null && !effect.PrereqSpec.MirrorSealedIcons &&
                string.IsNullOrEmpty(effect.PrereqSpec.ScaleExpr));

        private bool ConditionalStackPrereq(EffectData effect, int seat, StackBoard board)
        {
            var spec = effect.PrereqSpec;
            if (effect.Condition?.Predicate is not (null or "" or "Always") || spec is not
                { AnyOf: null, MirrorSealedIcons: false, ScaleByLoyalty: false } || !string.IsNullOrEmpty(spec.ScaleExpr)) return false;
            return spec.Kind switch
            {
                PrereqKind.GraveyardAtLeast => _cards.Count(card => card.Zone == CardZone.Graveyard && card.ZoneOwnerId == seat) +
                    (board?.Cards.Values.Count(state => state.Departure == ActionVerb.Destroy &&
                        state.Card.OwnerId == seat && !Script.Manager.TokenLifecycleRule.IsTokenTemplate(Template(state.Card))) ?? 0) >= spec.Amount,
                PrereqKind.DomainLoyalty when spec.Zone == CardZone.AssetZone =>
                    (board == null ? _cards : board.Cards.Values.Where(card => card.Departure == null).Select(card => card.Card))
                    .Count(card => card.Zone == CardZone.AssetZone && card.ZoneOwnerId == seat &&
                        card.MagicDomains?.Contains(spec.Domain) == true) >= spec.Amount,
                _ => false,
            };
        }

        private bool ConditionalGrantTarget(StackCard source, StackCard target, EffectData effect)
        {
            if (!effect.IsAura) return effect.GrantToHost ? source.Card.AttachedToUid == target.Card.Uid
                : source.Card.Uid == target.Card.Uid;
            if (effect.AuraRelation != "本方" || target.Card.ControllerId != source.Card.ControllerId ||
                !Character(target.Card) || target.Card.Zone != CardZone.AreaZone ||
                source.Card.Uid == target.Card.Uid && !effect.AuraFiltersApplyToSource && !effect.AuraIncludesSelf) return false;
            if (effect.AuraLocalZoneOnly && source.Card.ZoneDetailId != target.Card.ZoneDetailId) return false;
            if (!string.IsNullOrEmpty(effect.AuraFilterKeyword) &&
                target.Card.GrantedKeywords?.Contains(effect.AuraFilterKeyword) != true &&
                Template(target.Card)?.HasUnconditionalInherentKeyword(effect.AuraFilterKeyword) != true) return false;
            string subtype = effect.AuraFilterSubCategory == "$已选类别" ? source.Card.ChosenSubCategory : effect.AuraFilterSubCategory;
            return string.IsNullOrEmpty(effect.AuraFilterSubCategory) ||
                !string.IsNullOrEmpty(subtype) && target.Card.RemovedSubCategories?.Contains(subtype) != true &&
                (target.Card.SubCategories?.Contains(subtype) == true || Template(target.Card)?.SubCategories.Contains(subtype) == true);
        }

        private int ConditionalStackDelta(StackCard target, StackBoard board, string attribute)
        {
            if (_stack.Length == 0) return 0;
            int delta = 0;
            foreach (var source in board.Cards.Values)
            {
                if (source.Card.IsHidden || source.Card.IsCovert || source.Card.PrintedEffectsSuppressed ||
                    Template(source.Card)?.EffectDataList is not { } effects) continue;
                foreach (var effect in effects)
                {
                    if (effect?.Timing != EffectTiming.Continuous || effect.PrereqSpec?.Kind is not
                        (PrereqKind.GraveyardAtLeast or PrereqKind.DomainLoyalty) ||
                        !ConditionalGrantTarget(source, target, effect)) continue;
                    bool before = !source.Entered && !target.Entered && ConditionalStackPrereq(effect, source.Card.ControllerId, null);
                    bool after = GrantSourceActive(source) && ConditionalStackPrereq(effect, source.Card.ControllerId, board);
                    // Protection and defense already account for departed sources via the authoritative snapshot.
                    if (before && !GrantSourceActive(source) && attribute is "防御" or "屏障" or "永恒" or "灵体") continue;
                    if (before == after) continue;
                    delta += (after ? 1 : -1) * effect.ContinuousGrants.Where(grant => grant?.Value == attribute &&
                        grant.Kind is "Attribute" or "Keyword").Sum(grant => grant.Amount);
                }
            }
            return delta;
        }

        private IEnumerable<EffectGrant> ArrivingGrants(StackCard target, StackBoard board, string attribute)
        {
            foreach (var source in board.Cards.Values)
            {
                if (!source.Entered || !GrantSourceActive(source) ||
                    Template(source.Card)?.EffectDataList is not { } effects) continue;
                foreach (var effect in effects)
                {
                    // These bound declarations can be evaluated with public fields alone.
                    bool host = source.Card.AttachedToUid == target.Card.Uid && effect?.GrantToHost == true &&
                        effect.Scope == ZoneScope.AttachTarget && (UnconditionalStackDeclaration(effect) ||
                            effect.EffectId == "BH014_2_HostFirstPlayerBarrier" &&
                            source.Card.ControllerId == _snapshot.FirstPlayerId);
                    bool attachmentAndAssetAura = effect?.EffectId == "BH036_1_AttachmentAssetBarrier" &&
                        source.Card.ControllerId == target.Card.ControllerId &&
                        target.Card.Zone is CardZone.AttachedZone or CardZone.AssetZone;
                    if ((!host && !attachmentAndAssetAura) || effect.ContinuousGrants == null) continue;
                    foreach (var grant in effect.ContinuousGrants)
                        if (grant?.Value == attribute && grant.Kind == (attribute == "防御" ? "Attribute" : "Keyword"))
                            yield return grant;
                }
            }
        }

        private IEnumerable<StackAuraGrantSnap> ActiveSnapshotGrants(StackCard target, string attribute) =>
            _snapshot.View?.StackAuraGrants?.Where(grant => grant.TargetUid == target.Card.Uid && grant.Attribute == attribute)
            ?? Enumerable.Empty<StackAuraGrantSnap>();

        private bool ProjectedKeyword(StackCard target, StackBoard board, string keyword)
        {
            if (target.Card.IsHidden || target.Card.IsCovert) return false;
            bool? changed = keyword switch
            {
                "屏障" => target.Guard,
                "灵体" => target.Spirit,
                "永恒" => target.Eternal,
                _ => null,
            };
            if (changed.HasValue) return changed.Value;
            var known = ActiveSnapshotGrants(target, keyword);
            int conditional = ConditionalStackDelta(target, board, keyword);
            if (known.Count(grant => GrantSourceActive(board.Cards.GetValueOrDefault(grant.SourceUid))) + conditional > 0 ||
                ArrivingGrants(target, board, keyword).Any()) return true;
            if (!target.TextSuppressed && !target.Card.PrintedEffectsSuppressed &&
                Template(target.Card)?.HasUnconditionalInherentKeyword(keyword) == true) return true;
            return conditional >= 0 && !known.Any() && (target.Card.GrantedKeywords?.Contains(keyword) == true ||
                keyword == "屏障" && target.Card.HasGuard || keyword == "灵体" && target.Card.SpiritActive == true);
        }

        private int ProjectedHealth(StackCard target, StackBoard board)
        {
            // Runtime stats already contain grants from sources active at snapshot time.
            int lost = ActiveSnapshotGrants(target, "防御")
                .Where(grant => !GrantSourceActive(board.Cards.GetValueOrDefault(grant.SourceUid))).Sum(grant => grant.Amount);
            int entered = ArrivingGrants(target, board, "防御").Sum(grant => grant.Amount);
            return target.Health - lost + entered + ConditionalStackDelta(target, board, "防御");
        }

        private void RecheckProjectedDeaths(StackBoard board)
        {
            while (true)
            {
                var dead = board.Cards.Values.FirstOrDefault(card => card.Departure == null && Character(card.Card) &&
                    !card.Card.IsHidden && !card.Card.IsCovert && card.Card.CurrentDefense > 0 &&
                    ProjectedHealth(card, board) <= 0 && !ProjectedKeyword(card, board, "永恒"));
                if (dead == null) return;
                DepartStackCard(board, dead.Card.Uid, ActionVerb.Destroy);
            }
        }

        private bool ProjectedTerminationProtection(StackEntrySnap victim, StackBoard board)
        {
            if (victim.IntrinsicTerminationProtection || victim.TerminationProtectors?.Any(uid =>
                GrantSourceActive(board.Cards.GetValueOrDefault(uid))) == true) return true;
            int controller = victim.ControllerId > 0 ? victim.ControllerId : victim.OwnerId;
            return board.Cards.Values.Any(source => source.Entered && GrantSourceActive(source)
                && source.Card.ControllerId == controller && source.Card.Zone == CardZone.AreaZone &&
                Template(source.Card)?.EffectDataList?.Any(effect => effect?.PreventFriendlyStackTermination == true &&
                    effect.Scope == ZoneScope.AreaZone && UnconditionalStackDeclaration(effect)) == true);
        }
    }
}
