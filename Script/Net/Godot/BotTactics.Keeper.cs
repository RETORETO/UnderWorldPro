using System;
using System.Linq;
using System.Collections.Generic;
using Script.Data.Cards;
using Script.Enums;
using static CombatManager;
using static TurnManager.TurnPhase;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        internal const string ModernBell = "bell-keeper-v1";
        internal const string ThroneResponse = "throne-v2";
        private bool Modern => _poolVersion==ModernBell;
        private bool BlueV2 => _poolVersion == ThroneResponse || IsMixedThrone(_poolVersion);
        private bool ContestWindow => _phase>=PreCombat && _phase<=CombatPower;
        private bool LosingBoard
        {
            get
            {
                int bodies(int seat) => _cards.Count(c=>c.ControllerId==seat && (Character(c) ||
                    c.IsCovert && c.Zone==CardZone.AreaZone));
                int foe=bodies(3-_seat), mine=bodies(_seat);
                return foe>=mine+2 || foe>=mine && foe>0 &&
                    (_snapshot.Players.Find(p=>p.PlayerId!=_seat)?.ScoreTotal ?? 0)>=_player.ScoreTotal+3 ||
                    _snapshot.AreaCards.Any(a=>a?.Uid!=null && ProjectedClaimant(a.Uid)==3-_seat &&
                        IsWinningClaim(a.Uid,3-_seat));
            }
        }

        internal bool HardCastEnd() => LosingBoard && _player.AvailableMana>=9;
        private bool CargoTrial => _trialVersion is KeeperEyes or KeeperTrial or KeeperSetupTrial;
        private bool LoadingKeeper => _trialVersion == KeeperSetupTrial &&
            (StagedKeeper || KeeperHand.Any(x => IsCard(x,"JC119")));
        internal bool HoldKeeperCargo(ZoneCardRef card) => IsCard(card,"JC052") && LoadingKeeper &&
            KeeperHand.Count(x => IsCard(x,"JC052")) == 1 && _player.AvailableMana < 7 && !LosingBoard;

        internal int ModernAsset(ZoneCardRef c,IReadOnlyList<ZoneCardRef> hand)
        {
            if (_trialVersion == KeeperEyes && IsCard(c,"JZ040") && hand.Count(x=>IsCard(x,"JZ040"))==1 &&
                _snapshot.AreaCards.Any(a=>a?.Uid!=null && DirectSkull(c,a.Uid)>0)) return -180;
            if (_trialVersion == KeeperEyes && IsCard(c,"JC119") && !UsefulCargo) return 15;
            if (IsCard(c,"JC119")) return _snapshot.TurnCount<=7 ? -105 : -22;
            if (LoadingKeeper && hand.Any(x => IsCard(x,"JC052")))
            {
                if (IsCard(c,"JC052") && hand.Count(x => IsCard(x,"JC052")) == 1) return -175;
                bool red(ZoneCardRef x) => Template(x)?.Colors.Contains(CardColor.Red) == true;
                if (red(c) && ColorAssets(red)<4 && (ColorAssets(BlackCard)>0 || ColorAssets(red)<2))
                    return 92;
            }
            if (StagedKeeper && Template(c)?.Cost>=4 && !KeeperHand.Any(x=>x!=c && !IsCard(x,"JC119"))) return -135;
            if (IsCard(c,"JZ037") && (LosingBoard || hand.Any(x=>IsCard(x,"JC119")))) return -120;
            if (IsCard(c,"JZ054") && hand.Count(x=>IsCard(x,"JZ054"))==1 && RitualValue()>0) return -80;
            return 0;
        }

        private IEnumerable<ZoneCardRef> KeeperHand => _cards.Where(c=>!c.IsHidden &&
            c.Zone==CardZone.Hand && c.ZoneOwnerId==_seat && Template(c)?.Cost>=4);
        private bool StagedKeeper => _cards.Any(c=>c.Zone==CardZone.AreaZone && c.ControllerId==_seat &&
            c.IsCovert && IsCard(c,"JC119"));
        private bool SweepReady => _snapshot.AreaCards.Any(a=>a?.Uid!=null && HostileBodies(a.Uid)>=2);
        // Evaluate the destination again when the keeper dies. A later district may still fight.
        internal int KeeperLanding(string area, PlayerCardData body)
        {
            if (!CargoTrial || area == null || body == null) return 0;
            if (body.UID.StartsWith("JC094_", StringComparison.Ordinal))
            {
                int blades = PrintedStat(body, CombatType.Strength, _snapshot.FirstPlayerId == _seat);
                if (Pending(area, CombatType.Strength) && FoeBlades(area) - blades >= body.Defense) return -180;
                return _field[area].Any(c => c.ControllerId == _seat && Character(c) && !IsCard(c,"JC119")) ? 24 : 0;
            }
            if (!body.UID.StartsWith("JC052_", StringComparison.Ordinal)) return 0;
            int value = 0;
            foreach (var c in _field[area].Where(x => Character(x) || x.IsCovert))
            {
                if (c.ControllerId == _seat && IsCard(c,"JC119")) continue;
                int eye = !c.IsCovert && !c.IsTapped && Pending(area, CombatType.Investigation)
                    ? Stat(c, CombatType.Investigation) : 0;
                value += (c.ControllerId == _seat ? -1 : 1) * (30 + 18 * eye);
            }
            return value;
        }

        private bool UsefulCargo => KeeperHand.Any(c => CargoValue(Template(c)) > 0);
        internal int DirectSkull(ZoneCardRef card, string area)
        {
            if (_trialVersion != KeeperEyes || !IsCard(card,"JZ040") || area == null ||
                !Pending(area, CombatType.Investigation)) return 0;
            int gap = Total(area,3-_seat,CombatType.Investigation)-Total(area,_seat,CombatType.Investigation);
            return gap >= 0 && gap < PrintedStat(Template(card),CombatType.Investigation,_snapshot.FirstPlayerId==_seat)
                ? 145 : 0;
        }

        private int CargoValue(PlayerCardData t)
        {
            if (t==null || t.Cost<4 || !MeetsLoyalty(t)) return 0;
            if (_trialVersion == KeeperEyes && t.Cost == 4) return 0;
            if (CargoTrial && t.UID?.Split('_')[0] is "JC052" or "JC094")
            {
                int best = _snapshot.AreaCards.Where(a => a?.Uid != null && !_stack.Any(e => e.WonAreaUid == a.Uid))
                    .Select(a => KeeperLanding(a.Uid, t)).DefaultIfEmpty(0).Max();
                if (t.UID.StartsWith("JC052_", StringComparison.Ordinal))
                    return Math.Clamp(150 + best, 60, 220);
                return best < 0 ? 40 : 135 + best;
            }
            return t.UID?.Split('_')[0] switch
            {
                "JZ037" => LosingBoard ? 230 : 0,
                "JC052" => SweepReady ? 200 : 127,
                "JC050" => SweepReady ? 160 : 0,
                "JC094" => 140,
                "JC119" => 0,
                _ => 45+t.Cost
            };
        }

        internal string KeeperPick(IEnumerable<string> options,Func<string,PlayerCardData> lookup,bool death)
        {
            var eligible=(options ?? Array.Empty<string>()).Select(id=>(id,t:lookup?.Invoke(id) ?? Template(Find(id))))
                .Where(x=>x.t?.Cost>=4).Select(x=>(x.id,score:CargoValue(x.t)))
                .OrderByDescending(x=>x.score).FirstOrDefault();
            // A mandatory seal may lose its preferred option to an intervening effect.
            return death && eligible.score<=0 ? null : eligible.id;
        }

        private int FoeBlades(string area) => Total(area,3-_seat,CombatType.Strength)-Total(area,_seat,CombatType.Strength);
        private bool NaturalDeath(ZoneCardRef c)
        {
            var area=c.ZoneDetailId;
            if (area==null || !Pending(area,CombatType.Strength) || PreventsDamage(c) || HasBattleImmunity(c)) return false;
            int extra=c.IsCovert ? PrintedStat(Template(c),CombatType.Strength,_snapshot.FirstPlayerId==_seat) : 0;
            return FoeBlades(area)-extra>=Math.Max(1,RemainingDefense(c)) &&
                !_field[area].Any(x=>x.ControllerId==_seat && x.Uid!=c.Uid && Character(x));
        }
        internal int KeeperDeployment(string area,int remaining)
        {
            if (_trialVersion == KeeperEyes && !UsefulCargo) return BotArchetypePolicy.Hold;
            if (StagedKeeper || !KeeperHand.Any(c=>!IsCard(c,"JC119"))) return BotArchetypePolicy.Hold;
            int blades=FoeBlades(area);
            bool alone=!_field[area].Any(x=>x.ControllerId==_seat && Character(x));
            return (remaining>=4 ? 100 : _snapshot.TurnCount>=3 ? 38 : -55)
                + (blades>0 ? alone ? 54 : 14 : 0) + (AreaSlot(area)==1 ? 15 : 0);
        }
        internal bool KeeperReady(ZoneCardRef c)
        {
            if (!ContestWindow || _stack.Length!=0 || !KeeperHand.Any(x=>CargoValue(Template(x))>0)) return false;
            // If a red asset unlocks the sweep next turn, avoid cashing in for filler now.
            if (_trialVersion == KeeperSetupTrial && !LosingBoard && !HasPendingEnemyTarget(c.Uid) &&
                KeeperHand.Any(x => IsCard(x,"JC052") && !MeetsLoyalty(Template(x))) &&
                !KeeperHand.Any(x => CargoValue(Template(x)) >= 130) &&
                ColorAssets(x => Template(x)?.Colors.Contains(CardColor.Red) == true) >= 2) return false;
            return BeforeLocalContest(c.ZoneDetailId,CombatType.Strength) || NaturalDeath(c) ||
                KeeperHand.Any(x=>CargoValue(Template(x))>=140) ||
                _cards.Any(x=>x.ZoneOwnerId==_seat && x.Zone==CardZone.Hand && IsCard(x,"JC049"));
        }
        internal int KeeperReserve()
        {
            if (!Modern || _phase>CombatPower || !KeeperHand.Any(x=>CargoValue(Template(x))>0)) return 0;
            return _cards.Where(c=>c.ControllerId==_seat && c.IsCovert && IsCard(c,"JC119"))
                .Select(c=>_snapshot.View?.BasicPaidRevealQuotes?.GetValueOrDefault(c.Uid) ?? 0)
                .Where(price=>price<=_player.AvailableMana).DefaultIfEmpty().Max();
        }

        private bool KeeperCash(ZoneCardRef c,bool emergency=false)
        {
            if (!Modern || !IsCard(c,"JC119") || !Character(c) || c.ControllerId!=_seat ||
                c.PrintedEffectsSuppressed || _stack.Any(e=>e.SourceUid==c.Uid) || NaturalDeath(c) ||
                !ContestWindow && !LastUse(c)) return false;
            return _cards.Any(x=>x.IsSeal && !x.IsHidden && x.SealedByUid==c.Uid &&
                CargoValue(Template(x))>=(emergency ? 160 : 1));
        }
        internal string KeeperVictim(IEnumerable<string> options=null,bool emergency=false) =>
            _cards.FirstOrDefault(c=>(options==null || options.Contains(c.Uid)) && KeeperCash(c,emergency))?.Uid;
        internal bool SelfRitual() => Modern && KeeperVictim(emergency:true)!=null && RitualValue()<=0 &&
            !_cards.Any(c=>c.ZoneOwnerId==_seat && c.Zone==CardZone.Hand && IsCard(c,"JC049") &&
                _snapshot.View?.PlayTargets?.Any(t=>t.SourceUid==c.Uid && !t.NormalPlayBlocked &&
                    t.MinimumPlayMana<=_player.AvailableMana)==true && LibraryBudget()>=2);

        internal bool RitualDiscount(IReadOnlyList<ZoneCardRef> hand,Func<string,int?> cost)
        {
            if (!Modern || _stack.Length!=0 || _phase>CombatPower ||
                !(RitualValue()>0 || SelfRitual())) return false;
            return hand.Any(c=>IsCard(c,"JZ054") && MeetsLoyalty(Template(c)) &&
                (cost?.Invoke(c.Uid) ?? 2)-_player.AvailableMana is >0 and <=2);
        }

        internal bool KeeperChoice(ChoiceRequest req,ChoiceResult result,Func<string,PlayerCardData> lookup)
        {
            if (!Modern) return false;
            if (req.RequestKind==ChoiceRequest.Kind.SelectHandCard &&
                req.SourceEffectId is "JC119_1_SealHandFaceDown" or "JC119_2_RevealSealedAndFreePlayOne")
            {
                bool death=req.SourceEffectId.StartsWith("JC119_2",StringComparison.Ordinal);
                result.SelectedUid=KeeperPick(req.OptionUids,lookup,death);
                result.Cancelled=result.SelectedUid==null;
                return result.SelectedUid!=null || !req.ForceChoice;
            }
            bool ritual=req.SourceEffectId=="JZ054_1_TargetPlayerSacrificesCharacter";
            if (ritual && req.RequestKind==ChoiceRequest.Kind.SelectPlayer)
            {
                int chosen=SelfRitual() ? _seat : 3-_seat;
                if (req.OptionPlayerIds?.Contains(chosen)!=true) return false;
                result.SelectedPlayerId=chosen;
                return true;
            }
            if (req.RequestKind==ChoiceRequest.Kind.SelectTarget && req.OptionUids!=null &&
                (ritual || req.SourceUid!=null && lookup?.Invoke(req.SourceUid)?.UID?.StartsWith("JC049_")==true) &&
                KeeperVictim(req.OptionUids) is string id)
            {
                result.SelectedUid=id;
                return true;
            }
            return false;
        }

        private bool RampThreat => BlueV2 && _cards.Any(c=>c.ControllerId==_seat &&
            c.Zone==CardZone.AttachedZone && Ramp(c) && HasPendingEnemyTarget(c.Uid));
        private bool LostRamp => BlueV2 && _snapshot.TurnCount<=5 &&
            _cards.Any(c=>c.ZoneOwnerId==_seat && c.Zone==CardZone.Graveyard && Ramp(c)) &&
            !_cards.Any(c=>c.ControllerId==_seat && c.Zone==CardZone.AttachedZone && Ramp(c));
        internal int BlueTempo(ZoneCardRef c,string area)
        {
            if (!BlueV2) return 0;
            var t=Template(c);
            if (t==null) return 0;
            if (LostRamp && t.CategoryFlag.HasFlag(CardCategory.Attachment)) return -90;
            if (area==null || !t.CategoryFlag.HasFlag(CardCategory.Character)) return 0;
            if (IsCard(c,"JC032"))
                return 150 + (HostileBodies(area)>0 ? 48 : 0) + Math.Min(3,ClaimMarks(area).Enemy)*19;
            return LostRamp ? 55 : 0;
        }
        internal int BlueElderReserve(IReadOnlyList<ZoneCardRef> hand)
        {
            if (!BlueV2 || _phase>ActionSecond || _snapshot.TurnCount<5 ||
                !hand.Any(c=>IsCard(c,"JC032")) || _player.AvailableMana<5) return 0;
            return 5;
        }
    }
}
