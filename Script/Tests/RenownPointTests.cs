using System.Collections.Generic;
using Godot;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【名誉点＝秘社上的指示物】2026-11-08 用户口径：
    ///
    /// 「**名誉点**后续改为了对战可以使用的资源，当做一种**放置在秘社上的指示物**」
    ///
    /// 此前 LC029②「获得 2 名誉点」、BH/BQ 大量「支付 N 名誉点」卡全部按"战役专用"挂起。
    /// 现在名誉点是一等资源，落地口径：
    ///  · **存储**＝秘社卡实例的 `Counters["名誉点"]`（不另设资源字段，避免 UI 与引擎分叉）；
    ///  · **获得**＝`PlaceCounter{名誉点, N, 己方秘社}`（`PlacePlainCouncilCounter`）；
    ///  · **支付**＝`EffectEngine.SpendRenown`（不足则一点不动，fail-closed）；
    ///  · **作为费用**＝`EffectData.RenownAltCost`（"支付 N 名誉点**或** M"），
    ///    门禁与实扣**同源**判 `HasRenown`。
    ///
    /// 本套件只测**基础设施**，不依赖任何具体卡（卡侧由各卡的批次用例覆盖）。
    /// </summary>
    public class RenownPointTests : TestRunner
    {
        private const string JcDir = "res://Cards/Data/CouncilCards/JC/";

        // ==================== 夹具 ====================

        private static GameInitializer NewGame(int areas = 2)
        {
            var game = new GameInitializer { DebugSeed = 20261108 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            return game;
        }

        private static CouncilCardData CouncilTmpl()
        {
            var t = ResourceLoader.Load<CouncilCardData>(JcDir + "MSJC001_weimushouwang.tres");
            Assert.IsNotNull(t, "MSJC001 应可加载（本套件用它当秘社载体）");
            return t;
        }

        /// <summary>把秘社放到指定玩家的秘社区（先清空：`StartMatch` 已按卡组实例化过一张）。</summary>
        private static CardInstance PutCouncil(GameInitializer game, int pid = 1)
        {
            game.ZoneManager.ClearCouncilZone(pid);
            var c = game.CardManager.CreateCardInstance(CouncilTmpl(), pid);
            game.ZoneManager.MoveToCouncil(c, pid);
            return c;
        }

        private static PlayerCardData Probe(string uid, CardCategory cat = CardCategory.Attachment)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = "探针_" + uid,
                Cost = 1,
                CategoryFlag = cat,
                Defense = cat == CardCategory.Character ? 2 : -1,
            };
            t._effectsInjected = true;
            return t;
        }

        private static void GiveAssets(GameInitializer game, int playerId, int n)
        {
            for (int i = 0; i < n; i++)
            {
                var asset = game.CardManager.CreateCardInstance(
                    Probe($"TS_renown_asset_{playerId}_{i}"), playerId);
                game.ZoneManager.MoveToAsset(asset, playerId);
            }
        }

        private static void EnterActionStep(GameInitializer game, int playerId = 1)
        {
            game.TurnManager.FirstPlayerId = playerId;
            game.TurnManager.PriorityPlayerId = playerId;
            game.TurnManager.EnterPhase(playerId == 1
                ? TurnManager.TurnPhase.ActionFirst
                : TurnManager.TurnPhase.ActionSecond);
        }

        /// <summary>"支付 N 名誉点**或** M" 的探针能力（无窗口/无卡片目标，只留费用分支）。</summary>
        private static EffectData PaidAbility(int cost, int renown)
            => new EffectData
            {
                EffectId = "T_renown_paid",
                Timing = EffectTiming.CouncilActivated,
                Cost = cost,
                RenownAltCost = renown,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "1" } },
                },
                Forced = true,
            };

        // ==================== ① 存储与基本读写 ====================

        /// <summary>开局名誉点为 0（不是"未初始化"）。</summary>
        public void TestRenown_初始为零()
        {
            var game = NewGame();
            PutCouncil(game, 1);
            Assert.AreEqual(0, game.EffectEngine.GetRenown(1), "开局名誉点应为 0");
            Assert.IsFalse(game.EffectEngine.HasRenown(1, 1), "0 点不满足『至少 1 点』");
            Assert.IsTrue(game.EffectEngine.HasRenown(1, 0), "0 点满足『至少 0 点』（空需求恒真）");
        }

        /// <summary>
        /// 「获得 N 名誉点」＝在**本方秘社**上放 N 个「名誉点」指示物。
        /// ★负例：把对象改成 `对手秘社` ⇒ 第一条红；把标志名写错 ⇒ 两条都红（GetRenown 恒 0）。
        /// </summary>
        public void TestRenown_获得即秘社上的指示物()
        {
            var game = NewGame();
            var council = PutCouncil(game, 1);
            PutCouncil(game, 2);

            var gain = new EffectData
            {
                EffectId = "T_renown_gain",
                Timing = EffectTiming.Continuous,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceCounter,
                        Args = new Array<string> { EffectEngine.RenownMarker, "2", "己方秘社" },
                    },
                },
            };
            game.EffectEngine.ResolveEffect(gain, council, null, "", -1);

            Assert.AreEqual(2, game.EffectEngine.GetRenown(1), "★2 个名誉点应落在本方秘社上");
            Assert.AreEqual(0, game.EffectEngine.GetRenown(2), "对手秘社不受影响");

            // 存储位置必须就是秘社卡的普通标志字典（用户口径"放置在秘社上的指示物"）
            Assert.IsTrue(council.Counters != null && council.Counters.ContainsKey(EffectEngine.RenownMarker),
                "★名誉点必须真的存在**秘社卡的 Counters** 里（不是另设的资源字段）");
            Assert.AreEqual(2, council.Counters[EffectEngine.RenownMarker]);
        }

        /// <summary>支付：够就扣、不够则**一点不动**（fail-closed，绝不出现"付了一半"的秘社）。</summary>
        public void TestRenown_支付不足时一点不动()
        {
            var game = NewGame();
            var council = PutCouncil(game, 1);
            game.CardManager.AddCounter(council, EffectEngine.RenownMarker, 2);

            Assert.IsFalse(game.EffectEngine.SpendRenown(1, 3), "只有 2 点却要付 3 点 ⇒ 应失败");
            Assert.AreEqual(2, game.EffectEngine.GetRenown(1), "★失败时**一点都不能扣**（不是扣到 0）");

            Assert.IsTrue(game.EffectEngine.SpendRenown(1, 2), "付 2 点应成功");
            Assert.AreEqual(0, game.EffectEngine.GetRenown(1), "付完归零");
        }

        // ==================== ② 作为费用（"支付 N 名誉点或 M"） ====================

        /// <summary>
        /// 名誉点够 ⇒ 可发动，且**不扣普通费用**（两条支付方式只需要成立一条）。
        /// ★负例：把 `RenownAltCost` 去掉 ⇒ 费用不足 ⇒ 不可发动（本用例会红在"应可发动"）。
        /// </summary>
        public void TestRenown_名誉点够则替代费用()
        {
            var game = NewGame();
            var council = PutCouncil(game, 1);
            EnterActionStep(game, 1);
            GiveAssets(game, 1, 0);                                     // 一点可用费用都没有
            game.CardManager.AddCounter(council, EffectEngine.RenownMarker, 2);

            var e = PaidAbility(cost: 3, renown: 2);
            Assert.IsTrue(ActivateEligibility.CanActivateEffect(council, e, game.TurnManager,
                    game.PlayerManager, game.CardManager),
                "★名誉点够 ⇒ 费用分支成立，应可发动");

            int manaBefore = game.PlayerManager.GetAvailableMana(1);
            bool ok = game.EffectEngine.ActivateAbility(council, e, null, -1);
            Assert.IsTrue(ok, "应发动成功");
            Assert.AreEqual(0, game.EffectEngine.GetRenown(1), "★扣掉 2 名誉点");
            Assert.AreEqual(manaBefore, game.PlayerManager.GetAvailableMana(1), "★名誉点付清 ⇒ 不再扣费用");
        }

        /// <summary>
        /// 名誉点不够 ⇒ 退回普通费用（够则照常发动、名誉点不动）。
        /// ★负例：把 `Cost` 改成 9 ⇒ 两条路都不通 ⇒ 不可发动。
        /// </summary>
        public void TestRenown_名誉点不够则走费用()
        {
            var game = NewGame();
            var council = PutCouncil(game, 1);
            EnterActionStep(game, 1);
            GiveAssets(game, 1, 5);
            game.CardManager.AddCounter(council, EffectEngine.RenownMarker, 1);   // 只有 1 点，不够 2

            var e = PaidAbility(cost: 3, renown: 2);
            Assert.IsTrue(ActivateEligibility.CanActivateEffect(council, e, game.TurnManager,
                    game.PlayerManager, game.CardManager), "费用够 ⇒ 应可发动");

            int manaBefore = game.PlayerManager.GetAvailableMana(1);
            bool ok = game.EffectEngine.ActivateAbility(council, e, null, -1);
            Assert.IsTrue(ok, "应发动成功");
            Assert.AreEqual(1, game.EffectEngine.GetRenown(1), "名誉点不够 ⇒ 不扣名誉点");
            Assert.AreEqual(manaBefore - 3, game.PlayerManager.GetAvailableMana(1), "★改扣 3 点费用");
        }

        /// <summary>
        /// 两条路都不通 ⇒ 门禁**明确拒绝**并给出原因（不能"按钮亮着、点了被拒"）。
        /// ★负例：门禁退回只判 `Cost`（不认名誉点）⇒ 第一条断言红（明明付得起名誉点却说不可发动）。
        /// </summary>
        public void TestRenown_两条路都不通则不可发动()
        {
            var game = NewGame();
            var council = PutCouncil(game, 1);
            EnterActionStep(game, 1);
            GiveAssets(game, 1, 1);                                     // 1 点费用，不够 3
            game.CardManager.AddCounter(council, EffectEngine.RenownMarker, 1);   // 1 点名誉点，不够 2

            var e = PaidAbility(cost: 3, renown: 2);
            bool can = ActivateEligibility.CheckActivateEffect(council, e, game.TurnManager,
                game.PlayerManager, game.CardManager, out string reason);
            Assert.IsFalse(can, "两边都不够 ⇒ 不可发动");
            Assert.IsTrue(reason != null && reason.Contains("名誉点"), $"原因里应点明名誉点路径：{reason}");

            int manaBefore = game.PlayerManager.GetAvailableMana(1);
            bool ok = game.EffectEngine.ActivateAbility(council, e, null, -1);
            Assert.IsFalse(ok, "权威侧也必须拒绝");
            Assert.AreEqual(1, game.EffectEngine.GetRenown(1), "被拒 ⇒ 名誉点不动");
            Assert.AreEqual(manaBefore, game.PlayerManager.GetAvailableMana(1), "被拒 ⇒ 费用不动");
        }

        // ==================== ③ 与既有秘社标志的边界 ====================

        /// <summary>
        /// 【隐秘】/【暴露】仍走 `CouncilMarks`（互斥抵消），名誉点是**普通指示物**、两者互不干扰。
        /// ★负例：把 `PlaceCounterOnCouncilSet` 的非秘社标志分支也塞进 `CouncilMarks.Add`
        /// （它只认隐秘/暴露会直接返回 0）⇒ 名誉点一条都放不上去，第一条断言红。
        /// </summary>
        public void TestRenown_与隐秘暴露互不干扰()
        {
            var game = NewGame();
            var council = PutCouncil(game, 1);
            PutCouncil(game, 2);

            var eff = new EffectData
            {
                EffectId = "T_renown_vs_marks",
                Timing = EffectTiming.Continuous,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceCounter,
                        Args = new Array<string> { EffectEngine.RenownMarker, "2", "己方秘社" },
                    },
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceCounter,
                        Args = new Array<string> { "隐秘", "1", "己方秘社" },
                    },
                },
            };
            game.EffectEngine.ResolveEffect(eff, council, null, "", -1);

            Assert.AreEqual(2, game.EffectEngine.GetRenown(1), "名誉点照常 +2");
            Assert.IsTrue(council.Counters != null && council.Counters.ContainsKey("隐秘"),
                "★【隐秘】仍走 `CouncilMarks`（两者不能互相顶掉）");
            Assert.AreEqual(1, council.Counters["隐秘"]);
        }
    }
}
