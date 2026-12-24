using Script.Enums;
using Script.Game.Entities;
using Script.Net;
using Script.UI;
using Step = TurnManager.TurnPhase;

namespace Script.Tests
{
    public class MatchSoundsTests : TestRunner
    {
        private readonly MatchSounds _sounds = new();
        private static GameSnapshot At(Step step) => new() { CurrentPhase = (int)step, TurnCount = 1 };

        public void TestSound_Web混音挂起时限制节点并允许空闲复用()
        {
            int voices = 0;
            for (int i = 0; i < 10000; i++)
                if (!GameSfx.WebVoiceLimitReached(voices, false)) voices++;
            Assert.AreEqual(8, voices);
            Assert.IsFalse(GameSfx.WebVoiceLimitReached(voices, true));
            Assert.IsTrue(GameSfx.WebVoiceLimitReached(voices + 1, false));
        }

        public void TestSound_七种音效均可解码()
        {
            foreach (var id in new[] { GameSfx.Click, GameSfx.Draw, GameSfx.Move, GameSfx.Shuffle, GameSfx.Phase,
                GameSfx.StackAdd, GameSfx.StackResolve })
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
            Assert.IsTrue(GameSfx.ShouldSkip(GameSfx.Draw, 1000, false, last));
            Assert.IsTrue(GameSfx.ShouldSkip(GameSfx.Move, 1000, false, last));
            Assert.IsTrue(GameSfx.ShouldSkip(GameSfx.Click, 1000, true, last));

            // 阶段横幅推进后，抓牌步骤的抽牌、出牌与效果入堆叠不被门限误吞。
            var phaseOnly = new System.Collections.Generic.Dictionary<string, ulong> { [GameSfx.Phase] = 1000 };
            Assert.IsFalse(GameSfx.ShouldSkip(GameSfx.Draw, 1020, false, phaseOnly));
            Assert.IsFalse(GameSfx.ShouldSkip(GameSfx.Move, 1020, false, phaseOnly));
            Assert.IsFalse(GameSfx.ShouldSkip(GameSfx.StackAdd, 1020, false, phaseOnly));
            phaseOnly[GameSfx.Draw] = 1020;
            Assert.IsTrue(GameSfx.ShouldSkip(GameSfx.Draw, 1100, false, phaseOnly));
            Assert.IsFalse(GameSfx.ShouldSkip(GameSfx.Move, 1100, false, phaseOnly));
            phaseOnly[GameSfx.Move] = 1100;
            Assert.IsFalse(GameSfx.ShouldSkip(GameSfx.StackAdd, 1120, false, phaseOnly));
            phaseOnly[GameSfx.StackAdd] = 1120;
            Assert.IsTrue(GameSfx.ShouldSkip(GameSfx.StackAdd, 1200, false, phaseOnly));
            Assert.IsFalse(GameSfx.ShouldSkip(GameSfx.StackAdd, 1300, false, phaseOnly));
            Assert.IsFalse(GameSfx.ShouldSkip(GameSfx.StackResolve, 1140, false, phaseOnly));
            phaseOnly[GameSfx.StackResolve] = 1140;
            Assert.IsTrue(GameSfx.ShouldSkip(GameSfx.StackResolve, 1220, false, phaseOnly));
            Assert.IsFalse(GameSfx.ShouldSkip(GameSfx.StackResolve, 1320, false, phaseOnly));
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

        public void TestSound_效果入堆叠出鞘与结算入鞘配对起音()
        {
            var quiet = new GameSnapshot();
            foreach (var kind in new[] { PublicHistoryKind.Pass, PublicHistoryKind.Score,
                PublicHistoryKind.Terminated, PublicHistoryKind.WinArea })
                quiet.PublicHistory.Add(new() { Seq = quiet.PublicHistory.Count + 1, Kind = kind });
            // 普通出牌结算（ActionKind=Play）不播入鞘声
            quiet.PublicHistory.Add(new() { Seq = quiet.PublicHistory.Count + 1, Kind = PublicHistoryKind.Resolved, ActionKind = PublicHistoryKind.Play });
            Assert.IsNull(_sounds.Choose(new GameSnapshot(), quiet));

            // 效果触发进入堆叠 -> 出鞘
            var triggered = new GameSnapshot();
            triggered.PublicHistory.Add(new() { Seq = 1, Kind = PublicHistoryKind.Trigger });
            Assert.AreEqual(GameSfx.StackAdd, _sounds.Choose(new GameSnapshot(), triggered));
            Assert.IsNull(_sounds.Choose(triggered, triggered));

            // 行动效果激活进入堆叠 -> 出鞘
            var activated = new GameSnapshot();
            activated.PublicHistory.Add(new() { Seq = 2, Kind = PublicHistoryKind.Activate });
            Assert.AreEqual(GameSfx.StackAdd, _sounds.Choose(triggered, activated));

            // 触发/激活效果结算完成 -> 入鞘
            var resolvedAct = new GameSnapshot();
            resolvedAct.PublicHistory.Add(new() { Seq = 3, Kind = PublicHistoryKind.Resolved, ActionKind = PublicHistoryKind.Activate });
            Assert.AreEqual(GameSfx.StackResolve, _sounds.Choose(activated, resolvedAct));

            var resolvedTrig = new GameSnapshot();
            resolvedTrig.PublicHistory.Add(new() { Seq = 4, Kind = PublicHistoryKind.Resolved, ActionKind = PublicHistoryKind.Trigger });
            Assert.AreEqual(GameSfx.StackResolve, _sounds.Choose(resolvedAct, resolvedTrig));

            // 仅通过 Stack 快照验证：新增非卡类效果条目出鞘，转入结算中不提前响，结算离栈播入鞘
            var s0 = At(Step.ActionFirst);
            var s1 = At(Step.ActionFirst);
            s1.Stack.Add(new StackEntrySnap { OwnerId = 1, IsCard = false, Kind = (int)ResolveKind.Trigger, SourceStableId = 7, EffectId = "E1" });
            Assert.AreEqual(GameSfx.StackAdd, _sounds.Choose(s0, s1));
            Assert.IsNull(_sounds.Choose(s1, s1));

            var s1Resolving = At(Step.ActionFirst);
            s1Resolving.Stack.Add(new StackEntrySnap { OwnerId = 1, IsCard = false, Kind = (int)ResolveKind.Trigger, SourceStableId = 7, EffectId = "E1", Resolving = true });
            Assert.IsNull(_sounds.Choose(s1, s1Resolving));
            Assert.AreEqual(GameSfx.StackResolve, _sounds.Choose(s1Resolving, s0));

            // 同效果叠加再逐条结算
            var s2Same = At(Step.ActionFirst);
            s2Same.Stack.Add(new StackEntrySnap { OwnerId = 1, IsCard = false, Kind = (int)ResolveKind.Trigger, SourceStableId = 7, EffectId = "E1" });
            s2Same.Stack.Add(new StackEntrySnap { OwnerId = 1, IsCard = false, Kind = (int)ResolveKind.Trigger, SourceStableId = 7, EffectId = "E1" });
            Assert.AreEqual(GameSfx.StackAdd, _sounds.Choose(s1, s2Same));
            Assert.AreEqual(GameSfx.StackResolve, _sounds.Choose(s2Same, s1));

            // 被终止/目标丢失出栈不播入鞘声
            var sTerminated = At(Step.ActionFirst);
            sTerminated.PublicHistory.Add(new() { Seq = 9, Kind = PublicHistoryKind.Terminated });
            Assert.IsNull(_sounds.Choose(s1, sTerminated));

            // 赢取地区条目出入栈不触发出鞘/入鞘
            var sAreaWon = At(Step.ActionFirst);
            sAreaWon.Stack.Add(new StackEntrySnap { OwnerId = 1, IsCard = false, Kind = (int)ResolveKind.AreaWon, WonAreaUid = "A1" });
            Assert.IsNull(_sounds.Choose(s0, sAreaWon));
            Assert.IsNull(_sounds.Choose(sAreaWon, s0));
        }

        public void TestSound_抽牌与出牌区分且批量合并()
        {
            var a = At(Step.StartPrepare);
            var b = At(Step.StartDraw);
            for (int i = 1; i <= 3; i++)
            {
                a.Zones.Add(new() { StableId = i, Zone = CardZone.Deck, IsHidden = true });
                b.Zones.Add(new() { StableId = i, Zone = CardZone.Hand, IsHidden = true });
            }
            Assert.AreEqual(GameSfx.Draw, _sounds.Choose(a, b));
            Assert.IsNull(_sounds.Choose(b, b));

            // 跨大阶段合并快照（启用横幅路径 includePhase=false）时，抽牌声不被阶段提前返回吞掉。
            var prevTurn = At(Step.EndPassTurn);
            prevTurn.Zones.Add(new() { StableId = 1, Zone = CardZone.Deck, IsHidden = true });
            var nextDraw = new GameSnapshot { TurnCount = 2, CurrentPhase = (int)Step.StartDraw };
            nextDraw.Zones.Add(new() { StableId = 1, Zone = CardZone.Hand, IsHidden = true });
            Assert.AreEqual(GameSfx.Phase, _sounds.Choose(prevTurn, nextDraw));
            Assert.AreEqual(GameSfx.Draw, _sounds.Choose(prevTurn, nextDraw, includePhase: false));

            // 出牌（手牌→堆叠/地区）与场上移位走 card_play；同批既有抽牌又有出牌时优先出牌声。
            var c = At(Step.ActionFirst);
            c.Zones.Add(new() { StableId = 1, Zone = CardZone.Stack });
            c.Zones.Add(new() { StableId = 2, Zone = CardZone.Hand });
            c.Zones.Add(new() { StableId = 3, Zone = CardZone.Hand });
            Assert.AreEqual(GameSfx.Move, _sounds.Choose(b, c, includePhase: false));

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
