namespace Script.Net
{
    public enum PublicHistoryKind
    {
        Phase, Play, Activate, Trigger, Pass, Resolved, Terminated, Reveal, Score, GameOver, TargetLost,
        DeployCovert, RevealCovert, PlayPlan, AdvancePlan, EstablishAsset, TapForMana, Mulligan, Concede, Combat,
        EffectDetail, WinArea
    }

    public enum PublicHistoryOutcome { Unspecified, Succeeded, Skipped, Incomplete }

    /// <summary>Display-only information public at the moment of declaration or settlement.</summary>
    public sealed class PublicHistoryEvent
    {
        public const int Capacity = 100;
        public long Seq;
        public int Turn;
        public int Phase;
        public int CombatArea;
        public int Seat;
        public PublicHistoryKind Kind;
        public string PublicName;
        public string PublicTemplateUid;
        public string PublicEffectId;
        public int TargetPlayerId;
        public string EffectText;
        public string TargetText;
        public PublicHistoryOutcome Outcome;
        public long ActionSeq;
        public long RevealSeq;
        public int Points;
        public PublicHistoryKind? ActionKind;
        public string ActionText;
        public string ResultText;
        public int? PaidMana;
        public string CostText;
        public int SettlementOrder;
        public bool FaceDown;
        public int ViewerSeat;
        public string ViewerName;
        public string ViewerResult;

        // Stored only on the authority. Public fields never contain these values until projected for that seat.
        internal int PrivateSeat;
        internal string PrivateName;
        internal string SeatOneResult;
        internal string SeatTwoResult;

        internal PublicHistoryEvent ForViewer(int seat)
        {
            string privateResult = seat == 1 ? SeatOneResult : seat == 2 ? SeatTwoResult : null;
            string privateName = PrivateSeat == seat ? PrivateName : null;
            if (ViewerSeat == seat && privateName == null && privateResult == null) return this;
            if (ViewerSeat == 0 && PrivateSeat == 0 && SeatOneResult == null && SeatTwoResult == null) return this;
            var projected = (PublicHistoryEvent)MemberwiseClone();
            projected.ViewerSeat = privateName != null || privateResult != null ? seat : 0;
            projected.ViewerName = privateName;
            projected.ViewerResult = privateResult;
            projected.PrivateSeat = 0;
            projected.PrivateName = null;
            projected.SeatOneResult = null;
            projected.SeatTwoResult = null;
            return projected;
        }

        internal string NameForViewer(int seat) => ViewerSeat == seat ? ViewerName ?? PublicName : PublicName;
        internal string ResultForViewer(int seat) => ViewerSeat == seat ? ViewerResult ?? ResultText : ResultText;

        internal PublicHistoryEvent CopyForLocal()
        {
            var copy = (PublicHistoryEvent)MemberwiseClone();
            copy.PrivateSeat = 0;
            copy.PrivateName = copy.SeatOneResult = copy.SeatTwoResult = null;
            return copy;
        }
    }
}
