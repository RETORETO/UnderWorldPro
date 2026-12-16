using System.Collections.Generic;
using System.Linq;
using Script.Enums;
using Script.Game.Entities;

namespace Script.Tests
{
    internal sealed partial class BotExplorationAudit
    {
        // 裁判只保存同一条目相邻动作之间的差量。手牌和牌库不记录牌面或排列。
        internal sealed record Change(string Uid, string Field, string From, string To);
        internal sealed record ActionChanges(string Effect, string Verb, int ReplyStart)
        {
            public int ReplyEnd { get; set; }
            public List<Change> Changes { get; } = new();
            public Dictionary<string, int> Facts { get; } = new();
        }

        private Dictionary<(string Uid, string Field), string> _state;
        private string[][] _deck;

        private Dictionary<(string Uid, string Field), string> ReadState()
        {
            var values = new Dictionary<(string, string), string>();
            void Number(string id, string field, int n)
            {
                if (n != 0) values[(id, field)] = n.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
            for (int i = 1; i <= 2; i++)
            {
                string player = "P" + i;
                Number(player, "renown", Game.EffectEngine.GetRenown(i));
                Number(player, "mana", Game.PlayerManager.GetAvailableMana(i));
                Number(player, "barrier", Game.EffectEngine.HasPlayerTargetBarrier(i) ? 1 : 0);
                Number(player, "hand", Game.ZoneManager.GetZoneCards(CardZone.Hand, i).Count);
                Number(player, "headquarters", Game.ZoneManager.HasHeadquarters(i) ? 1 : 0);
                Number(player, "coreRest", Game.ZoneManager.GetCoreRestMarks(i));
            }
            var areas = Game.AreaManager.GetOrderedAreaInstances();
            foreach (var area in areas)
            {
                Number(area.UID, "power1", Game.AreaManager.GetPowerMark(area.UID, 1));
                Number(area.UID, "power2", Game.AreaManager.GetPowerMark(area.UID, 2));
                Number(area.UID, "destroy", Game.AreaManager.GetDestroyMarkCount(area.UID));
            }
            foreach (var pending in Game.StackManager.Entries)
                if (pending.SourceCardUid != null) Number(pending.SourceCardUid, "stack", 1);
            foreach (var c in Game.CardManager.GetAllInstances().Concat(areas))
            {
                string id = c.UID;
                if (string.IsNullOrEmpty(id)) continue;
                values[(id, "zone")] = c.CurrentZone.ToString();
                Number(id, "form", c.HasFormOverride ? 1 : 0);
                if (c.CurrentZone is CardZone.Deck or CardZone.Hand or CardZone.Graveyard or CardZone.HeadquartersZone)
                    continue;
                Number(id, "controller", c.EffectiveControllerId);
                Number(id, "guard", c.HasGuard ? 1 : 0);
                Number(id, "protection", Game.EffectEngine.HasDestructionProtection(c) ? 1 : 0);
                if (c.ZoneDetailId is { Length: > 0 }) values[(id, "area")] = c.ZoneDetailId;
                if (c.AttachedTo != null) values[(id, "host")] = c.AttachedTo.UID;
                if (c.SealedBy != null) values[(id, "seal")] = c.SealedBy.UID;
                Number(id, "tap", c.IsTapped ? 1 : 0);
                Number(id, "covert", c.IsCovert ? 1 : 0);
                Number(id, "face", c.IsTransformed ? 1 : 0);
                Number(id, "version", c.VersionId);
                Number(id, "damage", c.Damage);
                Number(id, "trauma", c.Trauma);
                Number(id, "defense", c.CurrentDefense);
                Number(id, "fight", c.CurrentStrength);
                Number(id, "investigate", c.CurrentInvestigation);
                Number(id, "power", c.CurrentPower);
                if (!c.IsCovert && !c.IsPlanFaceDown)
                {
                    Number(id, "named", string.IsNullOrEmpty(c.NamedCardName) ? 0 : 1);
                    Number(id, "costChosen", c.RememberedPrintedCost.HasValue ? 1 : 0);
                    Number(id, "domainChosen", c.RememberedMagicDomain.HasValue ? 1 : 0);
                }
                if (!c.IsCovert)
                    foreach (var sub in c.CurrentSubCategories) Number(id, "sub:" + sub, 1);
                if (c.CurrentZone == CardZone.AttachedZone && c.PlayerTemplate?.CardName == "鲜血")
                    Number(id, "blood", 1);
                if (c.Counters != null)
                    foreach (var pair in c.Counters) Number(id, "mark:" + pair.Key, pair.Value);
                foreach (var k in c.GrantedKeywords) Number(id, "keyword:" + k, 1);
                foreach (var k in c.StaticFlags) Number(id, "rule:" + k, 1);
                foreach (var pair in c.GrantedAttributes) Number(id, "attribute:" + pair.Key, pair.Value);
            }
            return values;
        }

        private void ObserveChanges(string effect = null, string verb = null)
        {
            var segments = _r.Resolution.ActionChanges;
            if (_state == null && verb == null) return;
            var now = ReadState();
            var deck = new[] { Game.DeckManager.GetDeckPlayer1(), Game.DeckManager.GetDeckPlayer2() }
                .Select(pile => pile.Select(c => c.UID).ToArray()).ToArray();
            if (_state != null)
            {
                var prior = segments[^1];
                FinishObservation(prior, deck);
                prior.ReplyEnd = _r.Choices.Count;
                // 只记同一批牌的相对顺序是否改变，正常抓牌、加牌不算重排。
                for (int i = 0; i < 2; i++)
                    if (!_deck[i].Intersect(deck[i]).SequenceEqual(deck[i].Intersect(_deck[i])))
                        prior.Changes.Add(new Change("P" + (i + 1), "reordered", null, "1"));
                foreach (var key in _state.Keys.Union(now.Keys))
                {
                    string left = _state.GetValueOrDefault(key), right = now.GetValueOrDefault(key);
                    if (left != right) prior.Changes.Add(new Change(key.Uid, key.Field, left, right));
                }
            }
            if (verb != null)
            {
                var step = new ActionChanges(effect, verb, _r.Choices.Count);
                segments.Add(step);
                BeginObservation(step);
            }
            _state = verb == null ? null : now;
            _deck = verb == null ? null : deck;
        }
    }
}
