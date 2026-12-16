using Script.Enums;
using Script.Net;
using Script.UI;
using Step = TurnManager.TurnPhase;

namespace Script.Tests
{
    public class MatchSoundsTests : TestRunner
    {
        private readonly MatchSounds _sounds = new();
        private static GameSnapshot At(Step step) => new() { CurrentPhase = (int)step, TurnCount = 1 };

        public void TestSound_四种音效均可解码()
        {
            foreach (var id in new[] { GameSfx.Click, GameSfx.Move, GameSfx.Shuffle, GameSfx.Phase })
            {
                using var clip = GameSfx.LoadClip(id);
                Assert.IsTrue(clip != null && clip.GetLength() > 0, id);
            }
        }

        public void TestSound_连续推进超过常驻声道仍全部起音()
        {
            var last = new System.Collections.Generic.Dictionary<string, ulong> { [GameSfx.Shuffle] = 1000 };
            for (int i = 0; i < 6; i++)
            {
                Assert.IsFalse(GameSfx.ShouldSkip(GameSfx.Phase, 1000, i >= 3, last));
                last[GameSfx.Phase] = 1000;
            }
            Assert.IsTrue(GameSfx.ShouldSkip(GameSfx.Move, 1000, false, last));
            Assert.IsTrue(GameSfx.ShouldSkip(GameSfx.Click, 1000, true, last));
        }

        public void TestSound_推进声长度匹配横幅且不等待牌面出队()
        {
            using var clip = GameSfx.LoadClip(GameSfx.Phase);
            Assert.IsTrue(System.Math.Abs(clip.GetLength() - PhaseBanner.Duration) < 0.001);
            var queue = new SnapshotApplicationQueue { IsDeferred = true };
            var start = At(Step.StartDraw);
            var action = At(Step.ActionFirst);
            queue.Enqueue(start);
            Assert.AreEqual(GameSfx.Phase, _sounds.Choose(queue.Latest, action, bannerOnly: true));
            queue.Enqueue(action);
            Assert.AreEqual(GameSfx.Phase, _sounds.Choose(queue.Latest, At(Step.ActionSecond), bannerOnly: true));
            var next = At(Step.CombatInvestigation);
            next.DeckShuffleSeq = 1;
            Assert.AreEqual(GameSfx.Phase, _sounds.Choose(action, next, bannerOnly: true));
            Assert.AreEqual(GameSfx.Shuffle, _sounds.Choose(action, next));
            var area = At(Step.CombatInvestigation);
            area.CombatAreaNo = next.CombatAreaNo + 1;
            Assert.AreEqual(GameSfx.Phase, _sounds.Choose(next, area, bannerOnly: true));
            Assert.IsNull(_sounds.Choose(area, area, bannerOnly: true));
            Assert.IsNull(_sounds.Choose(null, area, bannerOnly: true));
            queue.Reset();
            Assert.IsNull(queue.Latest);
        }

        public void TestSound_切换视角和重复快照不重放历史()
        {
            var s = new GameSnapshot { PublicHistoryMatchId = "A", DeckShuffleSeq = 1 };
            s.PublicHistory.Add(new() { Seq = 7, Kind = PublicHistoryKind.Mulligan });
            Assert.IsNull(_sounds.Choose(null, s));
            Assert.IsNull(_sounds.Choose(s, s));
            Assert.IsNull(_sounds.Choose(new GameSnapshot { PublicHistoryMatchId = "B" }, s));
        }

        public void TestSound_让过能力和计分不叠加提示音()
        {
            var b = new GameSnapshot();
            foreach (var kind in new[] { PublicHistoryKind.Pass, PublicHistoryKind.Activate, PublicHistoryKind.Trigger,
                PublicHistoryKind.Resolved, PublicHistoryKind.Score, PublicHistoryKind.Terminated })
                b.PublicHistory.Add(new() { Seq = b.PublicHistory.Count + 1, Kind = kind });
            Assert.IsNull(_sounds.Choose(new GameSnapshot(), b));
        }

        public void TestSound_批量移牌共用一声且不重复播放()
        {
            var a = At(Step.StartPrepare);
            var b = At(Step.StartDraw);
            for (int i = 1; i <= 3; i++)
            {
                a.Zones.Add(new() { StableId = i, Zone = CardZone.Deck, IsHidden = true });
                b.Zones.Add(new() { StableId = i, Zone = CardZone.Hand, IsHidden = true });
            }
            Assert.AreEqual(GameSfx.Move, _sounds.Choose(a, b));
            Assert.IsNull(_sounds.Choose(b, b));
            b.DeckShuffleSeq = 2;
            Assert.AreEqual(GameSfx.Shuffle, _sounds.Choose(a, SnapshotFilter.ForPlayer(b, 1)));
        }

        public void TestSound_阶段内步骤及跨地区安静()
        {
            Assert.IsNull(_sounds.Choose(At(Step.ActionFirst), At(Step.ActionSecond)));
            Assert.IsNull(_sounds.Choose(At(Step.CombatPower), At(Step.CombatInvestigation)));
            Assert.IsNull(_sounds.Choose(At(Step.EndCleanup), At(Step.EndPassTurn)));
            Assert.AreEqual(GameSfx.Phase, _sounds.Choose(At(Step.ActionSecond), At(Step.PreCombat)));
            Assert.AreEqual(GameSfx.Phase, _sounds.Choose(At(Step.StartDraw), At(Step.ActionFirst)));
            Assert.AreEqual(GameSfx.Phase, _sounds.Choose(At(Step.CombatPower), At(Step.EndCleanup)));
            Assert.AreEqual(GameSfx.Phase, _sounds.Choose(At(Step.EndPassTurn), At(Step.StartReset)));
        }

        public void TestSound_开局调度和暗藏洗混覆盖阶段声()
        {
            var a = At(Step.Mulligan);
            var b = At(Step.StartReset);
            b.PublicHistory.Add(new() { Seq = 1, Kind = PublicHistoryKind.Mulligan });
            Assert.AreEqual(GameSfx.Shuffle, _sounds.Choose(a, b));
            b.PublicHistory.Clear();
            b.CovertShuffles.Add(new() { Seq = 2, Count = 3 });
            Assert.AreEqual(GameSfx.Shuffle, _sounds.Choose(a, b));
        }
    }
}
