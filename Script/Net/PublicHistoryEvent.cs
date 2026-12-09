namespace Script.Net
{
    public enum PublicHistoryKind
    {
        Phase, Play, Activate, Trigger, Pass, Resolved, Terminated, Reveal, Score, GameOver, TargetLost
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
        public string EffectText;
        public string TargetText;
        public PublicHistoryOutcome Outcome;
        public long ActionSeq;
        public long RevealSeq;
        public int Points;
    }
}
