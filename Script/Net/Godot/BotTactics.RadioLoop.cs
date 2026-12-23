using System;
using System.Linq;
using Script.Enums;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        internal const string RadioStyle = "radio-loop";
        internal const string RadioVersion = "radio-v1";
        internal const string RadioCurb = "WM063_2_DiscardCharacterCurb";
        internal const string RadioReturn = "WM004_3_QuickDiscardReturnSelf";
        private const string RadioFlash = "WM004_2_QuickFlickerSelf";

        private bool RadioHand(ZoneCardRef card) => card.Zone == CardZone.Hand && card.ZoneOwnerId == _seat;
        private bool RadioAccess(string code) => RadioLive(code) || _cards.Any(c => RadioHand(c) && IsCard(c, code));

        internal bool SaveRadioBid(ZoneCardRef c) => _radioHandSafe && c != null && RadioHand(c) &&
            !NeedCurbNow && (SavePiece(c) || IsCard(c,"WM095") && RadioKeep(c)>0);
        internal int? StudentLoss(ZoneCardRef c) => _radioHandSafe && c != null && RadioHand(c)
            ? RadioKeep(c) : null;

        // Re-evaluate after each discard. The opponent can pay curb from other lanes first.
        private bool? _marketPriority;
        private bool MarketPriority => _balanceRadio && (_marketPriority ??= PreferMarket());
        private bool PreferMarket()
        {
            if (_phase > TurnManager.TurnPhase.ActionSecond || !RadioAccess("WM063")) return false;
            int mana = _player.AvailableMana;
            int spare = mana - (RadioLive("WM063") ? 0 : 2);
            if (spare < 1) return false;
            var fuel = _cards.Where(c => RadioHand(c) && !SavePiece(c) &&
                Template(c)?.CategoryFlag.HasFlag(CardCategory.Character) == true).ToArray();
            int bids = Math.Min(fuel.Length,spare);
            if (bids == 0) return false;
            int marks = _snapshot.AreaMarks.Sum(m => _seat == 1 ? m.P2 : m.P1);
            bool ready = BothReady(mana);
            int supply = ready && _snapshot.FirstPlayerId == _seat ? NightmareBudget(8) : 0;
            bool urgent=false, close=false, finish=false;
            foreach (var a in _snapshot.AreaCards)
            {
                string area=a?.Uid;
                if (area==null || !Pending(area,CombatManager.CombatType.Power) ||
                    _stack.Any(e=>e.WonAreaUid==area)) continue;
                var (us,them)=ClaimMarks(area);
                int gap=SilverPower(area,3-_seat)-SilverPower(area,_seat);
                int enemy=them+Math.Max(0,gap), mine=us+Math.Max(0,-gap);
                int local=Marks(area).Enemy;
                int remove=Math.Min(local,Math.Max(0,2*bids-(marks-local)));
                if (remove>0 && Claimable(area,enemy,mine) && !Claimable(area,enemy-remove,mine))
                {
                    close=true;
                    urgent |= IsWinningClaim(area,3-_seat);
                }
                if (supply>0 && IsWinningClaim(area,_seat) && NeededPower(area)<=supply) finish=true;
            }
            if (urgent) return true;
            if (ready && (finish || supply>=2 || !close)) return false;
            if (_reserveRadio && !close && marks >= 2 && DeckSize(3-_seat)>8 &&
                !fuel.Any(k=>IsCard(k,"JC100") && spare>=2 && _cards.Any(t=>FangScore(t)>=120)))
                return false;
            if (close || marks>=2 && DeckSize(3-_seat)<=8 && DeckSize(_seat)>DeckSize(3-_seat)) return true;
            return RadioLive("WM095") && (marks>=2 ||
                fuel.Any(k=>IsCard(k,"JC100")) && spare>=2 && _cards.Any(k=>FangScore(k)>=120));
        }

        internal bool HatchReturnsSoon(string uid) => _hatch && Find(uid) is { ZoneDetailId: { } area } host &&
            IsCard(host,"JZ062") && host.ControllerId == _seat && ProjectedClaimant(area) != 0;

        internal int? HatchSearch(ZoneCardRef card,string host)
        {
            if (!_hatch || card == null) return null;
            if (_balanceRadio && !RadioAccess("WM095") && !RadioLive("WM063") &&
                IsCard(card,"JZ062") && !RadioHand(card) && _cards.Count(RadioHand)<=4) return 180;
            if (_reserveRadio)
            {
                // Sealing a dream draws immediately. Other pieces usually need the host to leave.
                bool soon = HatchReturnsSoon(host);
                if (soon && IsCard(card,"WM066") && AccessiblePiece("WM004") && !AccessiblePiece("WM066"))
                    return 340;
                if (soon && IsCard(card,"JC100") && RadioAccess("WM095") && RadioAccess("WM063") &&
                    !RadioAccess("JC100") && _cards.Any(k=>FangScore(k)>=120)) return 310;
                if (IsCard(card,"XQ041") && !DrawBlocked(_seat) && LibraryBudget()>7 &&
                    (!RadioAccess("WM095") || !RadioAccess("WM063") || _cards.Count(RadioHand)<=3)) return 280;
                if (IsCard(card,"JZ062") && soon && !RadioAccess("WM095") &&
                    !_cards.Any(k=>RadioHand(k) && IsCard(k,"JZ062"))) return 235;
                if (IsCard(card,"JZ063") && (RadioAccess("JZ063") || _cards.Any(k=>
                    k.OwnerId==_seat && k.Zone==CardZone.SealedZone && IsCard(k,"JZ063")))) return 15;
            }
            bool needDraw = _cards.Count(RadioHand) <= 3 || !RadioAccess("WM095");
            if (IsCard(card,"WM066"))
                return HatchReturnsSoon(host) && AccessiblePiece("WM004") && !AccessiblePiece("WM066") ? 300 : -200;
            if (IsCard(card,"XQ041")) return DrawBlocked(_seat) || LibraryBudget() <= 5 ? -300 : needDraw ? 250 : 165;
            if (IsCard(card,"JZ063"))
                return !_cards.Any(k => k.OwnerId==_seat && k.Zone==CardZone.SealedZone && IsCard(k,"JZ063")) &&
                    _cards.Any(k => RadioEnemy(k) && !k.IsTapped && Stat(k,CombatManager.CombatType.Investigation)>0)
                    ? 210 : 100;
            if (IsCard(card,"JC100") && HatchReturnsSoon(host) && RadioLive("WM095")) return 145;
            return 10;
        }

        internal bool HoldRadioEye(ZoneCardRef c) => _hatch && _snapshot.TurnCount <= 4 &&
            (IsCard(c,"JZ062") || IsCard(c,"JZ063")) && !RadioLive("JZ062");

        private bool RadioDangerLane(string area,ZoneCardRef c) => area != null &&
            (ProjectedClaimant(area) != 0 || Pending(area,CombatManager.CombatType.Strength) &&
                FoeBlades(area) >= Math.Max(1,Template(c)?.Defense ?? 1) &&
                !(IsCard(c,"WM066") && DomainBalance(area,_seat) + (Template(c)?.MagicDomains.Count ?? 0)>0));

        internal int RadioLane(ZoneCardRef c,string area)
        {
            if (string.IsNullOrEmpty(area) || !_guardRadio && !_hatch) return 0;
            if (_guardRadio && RadioPiece(c) && RadioDangerLane(area,c) && !NeedCurbNow &&
                !BothReady(_player.AvailableMana)) return -245;
            if (!_hatch || !Pending(area,CombatManager.CombatType.Investigation) ||
                !(IsCard(c,"JZ062") || IsCard(c,"JZ063") || IsCard(c,"WM004"))) return 0;
            int gap=Total(area,3-_seat,CombatManager.CombatType.Investigation)-Total(area,_seat,CombatManager.CombatType.Investigation);
            int gain=PrintedStat(Template(c),CombatManager.CombatType.Investigation,_snapshot.FirstPlayerId==_seat);
            if (IsCard(c,"JZ063"))
            {
                int tap=_field[area].Where(k=>RadioEnemy(k) && !k.IsTapped)
                    .Select(k=>Stat(k,CombatManager.CombatType.Investigation)).DefaultIfEmpty().Max();
                if (tap==0) return -95;
                gain+=tap;
            }
            return gap>=0 && gain>gap ? 92 : -20;
        }

        internal int RadioKeep(ZoneCardRef c)
        {
            if (_balanceRadio && IsCard(c,"JC100") && RadioAccess("WM095") &&
                _cards.Count(k=>RadioHand(k) && IsCard(k,"JC100"))==1) return 205;
            if (_balanceRadio && IsCard(c,"JZ062") && RadioLive("WM095") &&
                _cards.Any(k=>RadioHand(k) && IsCard(k,"JC100")) && !RadioAccess("WM063")) return 47;
            if (_radioCocoon && IsCard(c,"JZ062") && _snapshot.TurnCount <= 4 &&
                _cards.Count(x => RadioHand(x) && IsCard(x,"JZ062")) == 1 &&
                !RadioLive("JZ062")) return 195;
            if (_earlyRadio && RadioPiece(c) && !AccessiblePiece(IsCard(c,"WM004") ? "WM066" : "WM004") &&
                !RadioLive("WM095")) return IsCard(c,"WM004") ? 80 : 47;
            if (ChainPlan && SavePiece(c)) return IsCard(c,"WM004") ? 235 : 118;
            if (IsCard(c, "WM071") && DeckSize(_seat) <= 10) return 240;
            if (_cards.Count(other => RadioHand(other) && other.TemplateUid == c.TemplateUid) > 1) return 0;
            if (IsCard(c, "WM095") && !RadioLive("WM095") || IsCard(c, "WM063") && !RadioLive("WM063")) return 160;
            if (IsCard(c, "WM004") && !RadioLive("WM004")) return 80;
            if (IsCard(c, "JZ062") || IsCard(c, "WM066") && !RadioLive("WM066")) return 47;
            return (IsCard(c, "JC100") || IsCard(c, "XQ041")) && RadioAccess("WM095") ? 58 : 0;
        }

        internal int RadioAsset(ZoneCardRef card)
        {
            var assets = _cards.Where(c => c.Zone == CardZone.AssetZone && c.ZoneOwnerId == _seat).ToArray();
            int Count(CardColor color) => assets.Count(c => Template(c)?.Colors.Contains(color) == true);
            // Do not reserve every purple card at the expense of the first purple asset.
            if (_purplePlan && Count(CardColor.Purple)==0 && Template(card)?.Colors.Contains(CardColor.Purple)==true &&
                _cards.Any(k=>RadioHand(k) && k.Uid!=card.Uid && Template(k)?.Colors.Contains(CardColor.Purple)==true))
            {
                if (RadioKeep(card)==0) return 185;
                if (IsCard(card,"JZ062")) return 118;
                if (IsCard(card,"WM066") && !AccessiblePiece("WM004")) return 85;
            }
            var next = Count(CardColor.Purple) == 0 ? CardColor.Purple :
                Count(CardColor.Black) == 0 && RadioAccess("WM063") ? CardColor.Black :
                Count(CardColor.Yellow) == 0 && (RadioAccess("WM004") || ChainPlan && Staged("WM004")) ? CardColor.Yellow :
                Count(CardColor.Purple) < 2 ? CardColor.Purple :
                Count(CardColor.Black) == 0 ? CardColor.Black : CardColor.Yellow;
            int reserve = 0;
            if (_reserveRadio && _cards.Count(k=>RadioHand(k) && k.TemplateUid==card.TemplateUid)==1)
            {
                bool online = RadioAccess("WM095") && RadioAccess("WM063");
                if (IsCard(card,"JZ055") || IsCard(card,"JZ054"))
                {
                    bool targets = _snapshot.View?.PlayTargets?.Any(p=>p.SourceUid==card.Uid &&
                        !p.NormalPlayBlocked && p.TargetUids?.Any()==true)==true;
                    reserve = targets ? -150 : online ? -60 : -25;
                }
                if (online && IsCard(card,"JZ062") && (RadioAccess("JC100") || AccessiblePiece("WM004")))
                    reserve = RadioKeep(card) - 30;
                if (IsCard(card,"XQ041") && online && LibraryBudget()>8) reserve = -38;
            }
            return reserve + (Count(next) < (next == CardColor.Purple ? 2 : 1) && Template(card)?.Colors.Contains(next) == true ? 85 : 0)
                + (IsCard(card, "WM071") && DeckSize(_seat) > 10 && LibraryBudget() > 8 ? 75 : 0) - RadioKeep(card);
        }

        private bool ChainPlan => _trialVersion is RadioChain or RadioSync;
        private bool SafeRadio => ChainPlan || _trialVersion is RadioTrial or RadioSetupTrial;
        private bool Staged(string id) => _cards.Any(c => c.ControllerId == _seat && c.Zone == CardZone.AreaZone &&
            c.IsCovert && IsCard(c,id));
        private bool AccessiblePiece(string id) => RadioAccess(id) || Staged(id);
        internal bool DuplicateStaging(ZoneCardRef c) => ChainPlan && RadioPiece(c) &&
            (Staged(IsCard(c,"WM004") ? "WM004" : "WM066") || RadioLive(IsCard(c,"WM004") ? "WM004" : "WM066"));
        private bool SavePiece(ZoneCardRef c) => RadioPiece(c) && !DuplicateStaging(c) &&
            !_cards.Any(k => RadioHand(k) && k.Uid != c.Uid && k.TemplateUid == c.TemplateUid);
        internal bool SaveCycleMana(int mana,int reserve) => ChainPlan && !MarketPriority && reserve > 0 && mana <= reserve && !RadioDanger;
        internal int RadioSpendPenalty(string uid) => !ChainPlan ? 56 : Find(uid) is { } c && RadioPiece(c) ? 0 : 175;

        private bool CycleFuel(ZoneCardRef c) => RadioHand(c) && RumorPayload(c) &&
            !SavePiece(c) && (!IsCard(c,"XQ041") || LibraryBudget() > (_trialVersion == RadioSync ? 10 : 7) && !DrawBlocked(_seat));
        // One discard costs no mana. Reserve a single flash for the whole stack.
        internal int NightmareBudget(int slots) => Math.Min(Math.Max(0,slots-1),_cards.Count(CycleFuel));
        private bool CanCycle => RadioLive("WM095") && _cards.Any(CycleFuel);
        private bool HasMarketSeal => RadioLive("WM063") && _cards.Any(c => CycleFuel(c) &&
            Template(c)?.CategoryFlag.HasFlag(CardCategory.Character) == true && !IsCard(c,"JC100"));

        // Keep the fragile shepherd face down while waiting for the engine. An active
        // investigation from the shifter still matters if there is no combo to protect.
        private bool PrepareShepherd => _trialVersion == RadioSetupTrial && !RadioLive("WM066") &&
            (RadioAccess("WM095") || RadioAccess("WM004")) && !LosingBoard &&
            (!RadioLive("WM095") || !RadioLive("WM004") || !HasCycleCard);

        private bool ConcealAnchor => _trialVersion == RadioSetupTrial && !RadioLive("WM004") &&
            RadioLive("WM095") && BlackSacrificeRisk() && EnemyHand > 0;
        private static bool RadioPiece(ZoneCardRef c) => IsCard(c,"WM004") || IsCard(c,"WM066");
        private bool EscapesSeal(ZoneCardRef c) => SafeRadio && RadioEnemy(c) &&
            (IsCard(c,"JC028") || IsCard(c,"JC042"));

        private bool MurderWindow => _phase < TurnManager.TurnPhase.PreCombat && EnemyHand > 0 &&
            _snapshot.Players.Any(x => x.PlayerId == 3-_seat && x.AvailableMana >= 3) &&
            _cards.Any(c => !c.IsHidden && c.Zone == CardZone.AssetZone && c.ZoneOwnerId == 3-_seat && BlackCard(c));

        private bool RadioDanger => _stack.Any(e => IsEnemy(e) &&
            _cards.Any(c => c.ControllerId == _seat && Character(c) && RadioPiece(c) && AimsAt(e,c.Uid) &&
                (e.Impact.HasFlag(StackImpact.Removal) || PendingLethalTargeting(c))));

        private bool HasCycleCard => _cards.Any(k => RadioHand(k) && RumorPayload(k) &&
            !RadioPiece(k) && RadioDiscard(k.Uid) > 0 && (!IsCard(k,"XQ041") || LibraryBudget() > 7));

        internal int RadioCover(ZoneCardRef card, int left, string area = null)
        {
            if (_earlyRadio && _snapshot.TurnCount <= 5 && RadioPiece(card) &&
                (!AccessiblePiece(IsCard(card,"WM004") ? "WM066" : "WM004") || !CanCycle)) return -145;
            if (ChainPlan && IsCard(card,"XQ041") && RadioAccess("WM095")) return -150;
            if (ChainPlan && RadioPiece(card))
            {
                if (DuplicateStaging(card) || !RadioAccess("WM095")) return -120;
                int risk = area != null && ProjectedClaimant(area) != 0 ? 120 : 0;
                if (_guardRadio && RadioDangerLane(area,card) && !NeedCurbNow) return -180;
                if (IsCard(card,"WM066") && (AccessiblePiece("WM004") || !HasMarketSeal) && left >= 1)
                    return 220-risk;
                if (IsCard(card,"WM004") && left >= 2 && AccessiblePiece("WM066") &&
                    (BlackSacrificeRisk() || MurderWindow || left < 4)) return 208-risk;
            }
            if (IsCard(card,"WM066") && PrepareShepherd) return 194;
            if (IsCard(card,"WM004") && ConcealAnchor && left >= 4 && MeetsLoyalty(Template(card))) return 230;
            if (!SafeRadio || !RadioPiece(card) || !RadioLive("WM095") || !MurderWindow ||
                Template(card) is not { } body || !MeetsLoyalty(body) || left < body.Cost) return 0;
            return IsCard(card,"WM004") || RadioLive("WM004") ? 185 : 0;
        }

        internal int RadioStartBonus(ZoneCardRef c, int left)
        {
            if (!SafeRadio || !RadioPiece(c) || !RadioLive("WM095")) return 0;
            if (_rush && RadioPiece(c) && left >= 2 && CanCycle &&
                RadioLive(IsCard(c,"WM066") ? "WM004" : "WM066")) return 355;
            if (_trialVersion == RadioSync && IsCard(c,"WM066") && RadioLive("WM004") && left >= 2 && CanCycle)
                return 275;
            if (ChainPlan && (ContestWindow || RadioDanger) && CanCycle)
                return IsCard(c,"WM004") ? 245 : 225;
            if (RadioDanger && IsCard(c,"WM066") && RadioLive("WM004") && HasCycleCard) return 255;
            return ContestWindow && left >= 2 && HasCycleCard &&
                RadioLive(IsCard(c,"WM004") ? "WM066" : "WM004") ? 120 : 0;
        }

        private bool BothReady(int funds) => _rush && CanCycle && RadioPairPrice(null) is int cost &&
            cost + 2 <= funds;
        private bool NeedCurbNow => _snapshot.AreaCards.Any(a => a?.Uid != null &&
            ProjectedClaimant(a.Uid) == 3-_seat && IsWinningClaim(a.Uid,3-_seat));

        internal int RadioPlay(ZoneCardRef c)
        {
            if (_guardRadio && IsCard(c,"WM066") && SavePiece(c) && !NeedCurbNow &&
                (!RadioLive("WM095") || !AccessiblePiece("WM004") && !HasMarketSeal)) return -225;
            if (IsCard(c, "WM071") && DeckSize(_seat) <= 10) return -160;
            if (IsCard(c, "WM095")) return RadioLive("WM095") ? -110 : 138;
            if (_balanceRadio && IsCard(c,"WM063") && !RadioLive("WM063") && MarketPriority) return 405;
            if (IsCard(c,"WM063") && BothReady(_player.AvailableMana) && !NeedCurbNow) return -250;
            if (IsCard(c, "WM063")) return RadioLive("WM063") ? -110 : 115;
            if (ChainPlan && RadioPiece(c) && RadioLive("WM095"))
            {
                if (DuplicateStaging(c)) return -195;
                if (IsCard(c,"WM004") && (Staged("WM066") || RadioLive("WM066")) && !MurderWindow) return 168;
                if (IsCard(c,"WM066") && AccessiblePiece("WM004") && !RadioLive("WM004")) return -120;
            }
            if (IsCard(c,"WM066") && PrepareShepherd) return -145;
            if (IsCard(c,"WM004") && ConcealAnchor && MurderWindow && !LosingBoard) return -110;
            if (IsCard(c, "WM004") && !RadioLive("WM004")) return 66;
            if (IsCard(c, "WM066") && !RadioLive("WM066")) return 62;
            if (_balanceRadio && IsCard(c,"JZ062") && (MarketPriority || BothReady(_player.AvailableMana))) return -180;
            if (IsCard(c, "JZ062")) return _radioCocoon && _snapshot.TurnCount <= 4 && !RadioLive("JZ062") ? 168 : 55;
            if (IsCard(c, "JC100") || IsCard(c, "XQ041") || IsCard(c, "WM069"))
                return RadioAccess("WM095") && (RadioAccess("WM063") || RadioAccess("WM004")) ? -110 : 0;
            return 0;
        }

        private bool RadioEnemy(ZoneCardRef c) => c != null && c.ControllerId == 3 - _seat && Character(c);
        private double FangScore(ZoneCardRef c)
        {
            if (!RadioEnemy(c) || EscapesSeal(c)) return -200;
            int hp = RemainingDefense(c);
            if (hp <= 0) return -100;
            return (hp == 1 ? 120 : hp == 2 && _cards.Any(k => RadioHand(k) && IsCard(k, "JC100")) ? 42 : 0)
                + Math.Min(20, (Template(c)?.Investigation ?? 0) * 9 + (Template(c)?.Cost ?? 0));
        }

        internal bool RadioFangPay(ZoneCardRef fang)
        {
            var host = Find(fang?.SealedByUid);
            if (_trialVersion == RadioSync && _player.AvailableMana == 2 &&
                _stack.Any(e => !IsEnemy(e) && e.EffectId == RadioReturn)) return false;
            if (_poolVersion == NightmareVersion && RecyclableToken(host) && TokenCargo(host) > 0) return true;
            return RadioEnemy(host) && (RemainingDefense(host) == 1 ||
                RemainingDefense(host) == 2 && (_player?.AvailableMana ?? 0) >= 3 &&
                RadioLive("WM063") && _cards.Any(c => RadioHand(c) && IsCard(c, "JC100")));
        }

        internal double RadioCarrier(string uid, ZoneCardRef payload)
        {
            var host = Find(uid);
            if (host == null || !Character(host) || EscapesSeal(host)) return -250;
            if (_poolVersion == NightmareVersion && RecyclableToken(host) && _stack.Any(e => !IsEnemy(e) && e.EffectId == RadioReturn))
            {
                int cargo = TokenCargo(host);
                if (IsCard(payload, "JC100") && cargo > 0) return 390 + cargo;
                if (!IsCard(payload, "JC100") && CanUseToken(_player?.AvailableMana ?? 0)) return 240 + cargo;
            }
            // Anchor the first payload on the shifter so the final flash recycles it.
            if (_trialVersion == RadioSync && host.ControllerId == _seat && IsCard(host,"WM004") &&
                _player.AvailableMana >= 2 && _stack.Any(e => e.SourceUid == uid && e.EffectId == RadioReturn))
                return 185;
            if (IsCard(payload, "JC100")) return FangScore(host);
            if (IsCard(payload, "WM069") && RadioEnemy(host)) return 80 + (Template(host)?.Cost ?? 0);
            if (host.ControllerId == _seat) return IsCard(host, "WM004") ? 165 : 50;
            return 0;
        }

        internal double RadioMaterial(ZoneCardRef card, string effect, int mana)
        {
            if (card == null || !RadioHand(card)) return -200;
            bool market = effect == RadioCurb;
            if (_trialVersion == RadioSync && IsCard(card,"XQ041") && LibraryBudget() <= 10) return -360;
            if (ChainPlan && SavePiece(card)) return -350;
            if (ChainPlan && market && Staged("WM066") && AccessiblePiece("WM004") && CycleFuel(card) &&
                _cards.Count(CycleFuel) == 1 && !IsCard(card,"XQ041") && !IsCard(card,"JC100")) return -160;
            if (ChainPlan && !market && RadioLive("WM066") && RadioLive("WM095") && CycleFuel(card))
                return IsCard(card,"XQ041") ? 160 : IsCard(card,"JC100") ? 55 : 96;
            if (market && Template(card)?.CategoryFlag.HasFlag(CardCategory.Character) != true) return -200;
            // With few cards left, a discard returns the rebirth card to the library even without radio.
            if (market && IsCard(card, "WM071") && DeckSize(_seat) <= 5) return 185;
            if (RadioLive("WM095") && RumorPayload(card) && _cards.Any(Character))
            {
                if (IsCard(card, "XQ041") && DeckSize(_seat) <= 7) return -200;
                if (IsCard(card, "XQ041") && LibraryBudget() > 3 && !DrawBlocked(_seat))
                    return market && mana >= 3 ? 158 : 100;
                if (!market && _poolVersion == NightmareVersion && IsCard(card, "JC100") && mana >= 1 &&
                    _cards.Any(k => RecyclableToken(k) && TokenCargo(k) > 0)) return 175;
                if (market && IsCard(card, "JC100") && mana >= 2 && _cards.Any(c => FangScore(c) >= 120)) return 145;
                if (market && IsCard(card, "WM069") && _cards.Any(RadioEnemy)) return 68;
                if (RadioLive("WM066") && !IsCard(card, "JC100") && !IsCard(card, "WM069") &&
                    !IsCard(card, "XQ041") && RadioKeep(card) == 0) return 46;
            }
            return -RadioKeep(card) - (Template(card)?.Cost ?? 0);
        }

        internal double? RadioActivation(string uid, string effect, int mana, bool ownStep, int slots)
        {
            if (effect == RadioCurb)
            {
                if (!MarketPriority && BothReady(mana) && slots >= 2 && !NeedCurbNow) return 0;
                if (!ownStep || _stack.Length != 0 || mana < 1) return 0;
                int marks = _snapshot.AreaMarks.Sum(m => _seat == 1 ? m.P2 : m.P1);
                double best = _cards.Where(RadioHand).Select(c => RadioMaterial(c, effect, mana)).DefaultIfEmpty(-200).Max();
                if (MarketPriority && best >= -10) return 480;
                // Preserve investigation and the last discard if curb cannot prevent a claim.
                // A paid fang kill or draw still has independent value.
                if (_reserveRadio && !MarketPriority && !NeedCurbNow && best < 100 &&
                    (marks < 2 || _cards.Count(RadioHand)<=3 || mana<=2 && AccessiblePiece("WM004"))) return 0;
                if (best >= 100) return best + (marks > 0 ? 34 : 0);
                if (marks == 0 || best < -10 || best <= 0 && marks < 2) return 0;
                return marks >= 2 ? 102 : 62;
            }
            if (effect.StartsWith("WM063_", StringComparison.Ordinal)) return 0;
            if (effect is not (RadioReturn or RadioFlash)) return null;
            if (_stack.Any(e => e.SourceUid == uid && e.EffectId == RadioFlash)) return 0;
            if (_rush && effect == RadioFlash && _stack.Length == 0 && Staged("WM066") &&
                !RadioLive("WM066") && BothReady(mana)) return 0;
            // A standalone draw loop can consume the flash budget before the shepherd is turned up.
            // Do not interrupt an existing stack or a rescue.
            if (_trialVersion == RadioSync && effect == RadioReturn && _stack.Length == 0 &&
                !RadioLive("WM066") && Staged("WM066") && CanCycle &&
                RadioPrice("WM066",null) is int cost && cost >= 0 && cost + 2 <= mana) return 0;
            bool protect = _trialVersion == RadioSync && mana >= 2;
            if (protect && effect == RadioReturn && slots < 2) return 0;
            if (_poolVersion == NightmareVersion && (!protect || mana >= 3 && slots >= 2) && TokenCycle(uid, effect, mana, ownStep || ChainPlan && ContestWindow, slots) is double route) return route;
            bool pair = SafeRadio && RadioLive("WM095") && RadioLive("WM066");
            bool response = pair && RadioDanger;
            if (_balanceRadio && effect==RadioReturn && !response && _stack.Length==0 &&
                (MarketPriority || pair && _snapshot.FirstPlayerId!=_seat && !ContestWindow &&
                    !NeedCurbNow && !LosingBoard)) return 0;
            if (mana < 2 && !response) return 0;
            int pending = _stack.Count(e => e.SourceUid == uid && e.EffectId == RadioReturn);
            // Resolve each rumor and its draw before adding a new cost above the old returns.
            bool chain = _stack.Length == pending || response && _stack.All(e => IsEnemy(e) ||
                e.SourceUid == uid && e.EffectId == RadioReturn);
            bool ready = (slots >= 2 || response && slots > 0) && chain && (ChainPlan && pair ? NightmareBudget(slots) > 0 || response : pending < 3) && RadioLive("WM095") &&
                _cards.Any(c => RadioHand(c) && RadioMaterial(c, RadioReturn, mana) > 0);
            bool sealedHere = _cards.Any(c => c.Zone == CardZone.SealedZone && c.SealedByUid == uid && c.OwnerId == _seat);
            // After flicker the old returns are still visible until they fizzle. Do not flash twice.
            if (pending > 0 && !sealedHere) return 0;
            if (effect == RadioFlash)
            {
                if (mana < 2 || response && ready) return 0;
                if (protect && pending > 0 && !ready && chain) return 285;
                if (PendingLethalTargeting(Find(uid))) return 205;
                if (pending > 0) return !ready && _stack.Length == pending ? 195 : 0;
                return sealedHere && _stack.Length == 0 && ownStep && LibraryBudget() > 4 &&
                    _cards.Any(c => c.SealedByUid == uid && c.OwnerId == _seat && IsCard(c, "XQ041")) ? 72 : 0;
            }
            bool contest = pair && ContestWindow && (_snapshot.FirstPlayerId == _seat ||
                EnemyHand == 0 || !BlackSacrificeRisk() ||
                _trialVersion == RadioSync && _cards.Any(c => c.ControllerId == _seat && ActiveFieldCard(c)
                    && RadioPiece(c) && (ProjectedClaimant(c.ZoneDetailId) != 0 || NaturalDeath(c) ||
                        Pending(c.ZoneDetailId,CombatManager.CombatType.Strength) &&
                        FoeBlades(c.ZoneDetailId) >= Math.Max(1,RemainingDefense(c)))));
            if (!ready || pending == 0 && !ownStep && !contest && !response) return 0;
            if (response) return 245;
            if (_rush && pair && _snapshot.FirstPlayerId == _seat) return 360;
            if (ChainPlan && pair && (_snapshot.FirstPlayerId == _seat || ContestWindow)) return 240;
            return pending > 0 ? 200 : 86;
        }
    }
}
