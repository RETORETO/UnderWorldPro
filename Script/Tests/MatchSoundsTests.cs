using System.Collections.Generic;
using Script.Enums;
using Script.Net;
using Script.UI;

namespace Script.Tests
{
    public class MatchSoundsTests : TestRunner
    {
        private static string Cues(GameSnapshot before, GameSnapshot after, int seat = 1)
        {
            var ids = new List<string>();
            new MatchSounds().Apply(before, after, seat, ids.Add);
            return string.Join(",", ids);
        }

        public void TestSound_切换视角和重复快照不重放历史()
        {
            var s = new GameSnapshot { PublicHistoryMatchId = "A" };
            s.PublicHistory.Add(new() { Seq = 7, Kind = PublicHistoryKind.Play });
            Assert.AreEqual("", Cues(null, s));
            Assert.AreEqual("", Cues(s, s));
            Assert.AreEqual("", Cues(new GameSnapshot { PublicHistoryMatchId = "B" }, s));
            Assert.AreEqual("card_play", Cues(new GameSnapshot { PublicHistoryMatchId = "A" }, s));
        }

        public void TestSound_只有实际计分才区分双方()
        {
            var a = new GameSnapshot();
            var b = new GameSnapshot();
            b.PublicHistory.Add(new() { Seq = 1, Kind = PublicHistoryKind.WinArea, Seat = 1 });
            Assert.AreEqual("", Cues(a, b));
            b.PublicHistory.Add(new() { Seq = 2, Kind = PublicHistoryKind.Score, Seat = 1 });
            Assert.AreEqual("area_score", Cues(a, b));
            Assert.AreEqual("area_score_opponent", Cues(a, b, 2));
            b.Players.Add(new() { IsGameOver = true });
            Assert.AreEqual("", Cues(a, b));
        }

        public void TestSound_手动让过由输入层反馈且自动让过静音()
        {
            var b = new GameSnapshot();
            b.PublicHistory.Add(new() { Seq = 1, Kind = PublicHistoryKind.Pass });
            Assert.AreEqual("", Cues(new GameSnapshot(), b));
        }

        public void TestSound_批量抽牌合并且覆盖通用结算()
        {
            var a = new GameSnapshot();
            var b = new GameSnapshot();
            for (int i = 1; i <= 3; i++)
            {
                a.Zones.Add(new() { StableId = i, Zone = CardZone.Deck, IsHidden = true });
                b.Zones.Add(new() { StableId = i, Zone = CardZone.Hand, IsHidden = true });
            }
            b.PublicHistory.Add(new() { Seq = 1, Kind = PublicHistoryKind.Resolved, Outcome = PublicHistoryOutcome.Succeeded });
            Assert.AreEqual("card_draw", Cues(a, b));
            Assert.AreEqual("", Cues(b, b));
        }

        public void TestSound_暗藏到真正翻面才响现身()
        {
            var a = new GameSnapshot();
            var b = new GameSnapshot();
            a.Zones.Add(new() { StableId = 7, Zone = CardZone.AreaZone, IsCovert = true, IsHidden = true });
            b.Zones.Add(new() { StableId = 7, Zone = CardZone.AreaZone });
            Assert.AreEqual("covert_reveal", Cues(a, b));
            Assert.AreEqual("", Cues(b, b));
        }
    }
}
