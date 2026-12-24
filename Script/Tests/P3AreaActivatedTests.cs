using System.Collections.Generic;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【地区卡·批次4（2026-11）】**地区行动能力**（玩家双击地区发动）——DQ014 古城瓦莱塔 / DQ019 梦之回廊。
    ///
    /// 卡文（两张卡的行动能力一字不差）：
    /// 「行动1，横置一个位于本地区的角色：进行一次隐秘对抗。**双方玩家都可以发动本能力，
    ///   且每回合只能各发动一次**。」
    ///
    /// 用户口径（本轮明确）：
    ///  · 双击地区激活；使用次数**双方玩家单独计数**（A 用过之后 B 依然可以再发动一次）；
    ///  · 「作为费用支付的角色只能横置发动效果的玩家自己的」。
    ///
    /// 覆盖：
    ///  ① 结构（时机/费用/代价标志/次数/动作）；
    ///  ② 端到端：入堆叠 + 横置本方角色 + 扣 1 费（对方角色不动）；
    ///  ③ 双方各自计数（P1 第二次被拒、P2 仍可发动）；
    ///  ④ 代价候选只能是发动者自己操控的角色；
    ///  ⑤ 结算真的走隐秘对抗管线（可控牌库顶 ⇒ 确定胜者 ⇒ 秘社 +1【隐秘】）。
    /// </summary>
    public class P3AreaActivatedTests : TestRunner
    {
        private const string Dq014Tres = "res://Cards/Data/AreaCards/DQ014_guchengwalaita.tres";
        private const string Dq019Tres = "res://Cards/Data/AreaCards/DQ019_mengzhihuilang.tres";
        private const string CouncilDir = "res://Cards/Data/CouncilCards/JC/";

        // ==================== 助手 ====================

        private static GameInitializer NewGame(int areas = 3)
        {
            var game = new GameInitializer { DebugSeed = 20261103 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            game.TurnManager.SetTriggerView(new PushAllTriggerView());
            return game;
        }

        private static AreaCardData LoadArea(string tresPath)
        {
            Cards.Effects.AllEffects.RegisterAll();
            Cards.Effects.AreaEffects.RegisterAll();
            var data = Godot.ResourceLoader.Load<AreaCardData>(tresPath);
            Assert.IsNotNull(data, "地区模板应可加载: " + tresPath);
            AreaEffectFactory.EnsureEffects(data);
            return data;
        }

        private static string PlantAreaAtSlot0(GameInitializer game, AreaCardData data, int controllerId)
        {
            var old = game.AreaManager.GetOrderedAreaInstances()[0];
            game.AreaManager.UnregisterArea(old.UID);
            var inst = game.CardManager.CreateCardInstance(data, controllerId);
            inst.OwnerId = controllerId;
            inst.ControllerId = controllerId;
            game.AreaManager.RegisterArea(inst.UID, 1, inst);
            return inst.UID;
        }

        private static PlayerCardData Probe(string uid, int cost = 1)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = cost,
                CategoryFlag = CardCategory.Character, Defense = 3,
                _effectsInjected = true,
            };
            tmpl.SubCategories.Add("人类");
            return tmpl;
        }

        /// <summary>造一个角色并放进指定地区（正面朝上、未横置）。</summary>
        private static CardInstance PutInArea(GameInitializer game, string uid, string areaUid, int playerId, int cost = 1)
        {
            var c = game.CardManager.CreateCardInstance(Probe(uid, cost), playerId);
            game.ZoneManager.MoveToArea(c, areaUid, playerId);
            return c;
        }

        private static CardInstance PutOnDeckTop(GameInitializer game, string uid, int playerId, int cost)
        {
            var c = game.CardManager.CreateCardInstance(Probe(uid, cost), playerId);
            game.ZoneManager.MoveToDeckTop(c, playerId, toTop: true);
            return c;
        }

        private static void PutCouncils(GameInitializer game)
        {
            for (int pid = 1; pid <= 2; pid++) game.ZoneManager.ClearCouncilZone(pid);
            var t = Godot.ResourceLoader.Load<CouncilCardData>(CouncilDir + "MSJC015_yinshi.tres");
            var c1 = game.CardManager.CreateCardInstance(t, 1);
            game.ZoneManager.MoveToCouncil(c1, 1);
            var c2 = game.CardManager.CreateCardInstance(t, 2);
            game.ZoneManager.MoveToCouncil(c2, 2);
        }

        /// <summary>清空双方手牌与牌库 ⇒ 让"步骤①取牌库顶"的输入完全可控。</summary>
        private static void ClearHandsAndDecks(GameInitializer game)
        {
            for (int pid = 1; pid <= 2; pid++)
            {
                foreach (var c in new List<CardInstance>(game.CardManager.GetHandCardsByOwner(pid)))
                    game.ZoneManager.MoveToGraveyard(c, pid);
                foreach (var c in new List<CardInstance>(game.TurnManager.GetDeckOf(pid)))
                {
                    game.TurnManager.RemoveCardFromDeckOf(pid, c);
                    game.ZoneManager.MoveToGraveyard(c, pid);
                }
            }
        }

        private static void Drain(GameInitializer game, int max = 40)
        {
            for (int i = 0; i < max && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
        }

        /// <summary>把某玩家摆到"自己的行动步骤 + 持有优先权"（「行动」窗口的前置）。
        /// 地区行动能力是**行动**（不是快速行动）⇒ 必须在自己行动步骤、且堆叠为空。
        /// 先手恒为 P1：P1 走 `ActionFirst`、P2 走 `ActionSecond`（与 `CanEnterBasicActionMask` 的口径一致）。</summary>
        private static void EnterActionStep(GameInitializer game, int playerId = 1)
        {
            game.TurnManager.FirstPlayerId = 1;
            game.TurnManager.PriorityPlayerId = playerId;
            game.TurnManager.EnterPhase(playerId == 1
                ? TurnManager.TurnPhase.ActionFirst
                : TurnManager.TurnPhase.ActionSecond);
        }

        // ==================== ① 结构 ====================

        public void TestDQ014行动能力结构调整()
        {
            var data = LoadArea(Dq014Tres);
            EffectData e = null;
            foreach (var x in data.EffectDataList) if (x?.EffectId == "DQ014_A_AreaActionSecretDuel") e = x;
            Assert.IsNotNull(e, "DQ014 应有地区行动能力");
            Assert.AreEqual(EffectTiming.AreaActivated, e.Timing, "时机＝地区行动能力（双击地区发动）");
            Assert.AreEqual(1, e.Cost, "费用 1（由发动者支付）");
            Assert.IsTrue(e.TapAreaCharacterCost, "代价＝横置一个位于本地区的（本方）角色");
            Assert.AreEqual(1, e.MaxUsesPerTurn, "每回合 1 次（按玩家分桶）");
            Assert.AreEqual("行动", e.ActivateWindow, "行动窗口");
            Assert.AreEqual(ActionVerb.SecretDuel, e.Actions[0].Verb, "动作＝进行一次隐秘对抗");
        }

        public void TestDQ019同时具备行动能力与赢取触发()
        {
            var data = LoadArea(Dq019Tres);
            EffectData act = null, win = null;
            foreach (var x in data.EffectDataList)
            {
                if (x?.EffectId == "DQ019_B_AreaActionSecretDuel") act = x;
                if (x?.EffectId == "DQ019_A_WinTriggerClearCouncilMarks") win = x;
            }
            Assert.IsNotNull(act, "DQ019 应有地区行动能力");
            Assert.AreEqual(EffectTiming.AreaActivated, act.Timing, "行动能力时机");
            Assert.IsTrue(act.TapAreaCharacterCost, "行动能力代价＝横置本地区本方角色");
            Assert.AreEqual(ActionVerb.SecretDuel, act.Actions[0].Verb, "行动能力＝隐秘对抗");
            Assert.IsNotNull(win, "赢取触发应仍在（不能被行动能力顶掉）");
            Assert.AreEqual(EffectTiming.AreaWinTrigger, win.Timing, "赢取触发时机不变");
        }

        // ==================== ② 端到端：入堆叠 + 横置 + 扣费 ====================

        public void Test地区能力选择代价期间锁定行动()
        {
            var game = NewGame();
            string area = PlantAreaAtSlot0(game, LoadArea(Dq014Tres), 1);
            var first = PutInArea(game, "d14_cost_first", area, 1);
            PutInArea(game, "d14_cost_second", area, 1);
            EnterActionStep(game);
            game.PlayerManager.GrantTemporaryMana(1, 3);
            var gateway = TestGateway.InstallAny(game, new PendingGateway());

            var activation = game.TurnManager.ActivateAreaAbilityAsync(1, area, null);
            Assert.AreEqual(1, gateway.PendingCount);
            Assert.IsTrue(game.TurnManager.IsAtomicLocked);
            game.TurnManager.Pass(1);
            Assert.AreEqual(1, game.TurnManager.PriorityPlayerId);
            Assert.IsFalse(game.PlayerActionService.TryActivateAreaAbility(1, area, null, out _));
            gateway.AnswerAt(0, first.UID);
            Assert.IsTrue(activation.IsCompletedSuccessfully && activation.Result);
            Assert.IsTrue(first.IsTapped);
        }

        public void Test地区行动_DQ014和DQ019可横置本方地区附属角色()
        {
            foreach (string path in new[] { Dq014Tres, Dq019Tres })
            {
                var game = NewGame();
                string area = PlantAreaAtSlot0(game, LoadArea(path), 1);
                var resident = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("JZ072"), 1);
                game.ZoneManager.AttachAndRegister(resident, null, area);
                var attachment = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("LC010"), 1);
                game.ZoneManager.AttachAndRegister(attachment, null, area);
                EnterActionStep(game, 1);
                game.PlayerManager.GrantTemporaryMana(1, 3);

                var candidates = game.EffectEngine.GetAreaTapCostCandidates(area, 1);
                Assert.AreEqual(1, candidates.Count);
                Assert.IsTrue(candidates.Contains(resident));
                Assert.IsTrue(game.EffectEngine.ActivateAreaAbility(1, area, null, resident.UID, out string error), error);
                Assert.IsTrue(resident.IsTapped);
                Assert.IsFalse(attachment.IsTapped);
                Assert.IsFalse(game.StackManager.IsEmpty);
            }
        }

        public void Test地区行动能力发动后横置本方角色并扣费()
        {
            var game = NewGame();
            string area = PlantAreaAtSlot0(game, LoadArea(Dq014Tres), 1);
            var mine = PutInArea(game, "d14_mine", area, 1);
            EnterActionStep(game, 1);
            game.PlayerManager.GrantTemporaryMana(1, 3);
            int manaBefore = game.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(game.TurnManager.CanEnterBasicActionMask(1),
                "前置：起始态玩家1应有行动权（否则本用例如期无法验证发动）");

            bool ok = game.EffectEngine.ActivateAreaAbility(1, area, null, mine.UID, out string err);
            Assert.IsTrue(ok, "发动应成功：" + err);
            Assert.IsTrue(mine.IsTapped, "代价：本方角色被横置");
            Assert.AreEqual(manaBefore - 1, game.PlayerManager.GetAvailableMana(1), "费用 1 由发动者支付");
            Assert.IsFalse(game.StackManager.IsEmpty, "效果应已入堆叠（不是立即结算）");
            Assert.AreEqual(1, game.EffectEngine.AreaAbilityUsesThisTurn(area, "DQ014_A_AreaActionSecretDuel", 1),
                "本回合已发动 1 次");
            Drain(game);
            Assert.IsTrue(game.StackManager.IsEmpty, "让过后堆叠应清空（条目被正常结算而非丢弃）");
        }

        // ==================== ③ 双方各自计数 ====================

        public void Test地区行动能力使用次数双方各自计数()
        {
            var game = NewGame();
            string area = PlantAreaAtSlot0(game, LoadArea(Dq014Tres), 1);
            var mine1 = PutInArea(game, "d14_cnt_p1", area, 1);
            var mine2 = PutInArea(game, "d14_cnt_p2", area, 2);

            EnterActionStep(game, 1);
            game.PlayerManager.GrantTemporaryMana(1, 3);
            Assert.IsTrue((game.BuildSnapshotFor(1).View.ActionCues[area] & Script.Net.ActionCue.Ready) != 0);
            Assert.IsTrue(game.EffectEngine.ActivateAreaAbility(1, area, null, mine1.UID, out string e1),
                "P1 第一次发动应成功：" + e1);
            Drain(game);

            // P1 第二次：次数上限（每回合 1 次），且**只影响 P1 自己**
            Assert.AreEqual(Script.Net.ActionCue.None,game.BuildSnapshotFor(1).View.ActionCues[area] & Script.Net.ActionCue.Ready);
            Assert.IsNull(game.EffectEngine.GetAreaActivatableEffect(area, 1, out string r1),
                "P1 本回合已用过 ⇒ 不可再发动");
            Assert.IsTrue(r1 != null && r1.Contains("上限"), "拒绝原因应指明次数上限，实际：" + r1);

            EnterActionStep(game, 2);
            game.PlayerManager.GrantTemporaryMana(2, 3);
            Assert.IsTrue(game.EffectEngine.ActivateAreaAbility(2, area, null, mine2.UID, out string e2),
                "P2 独立计数 ⇒ 依然可以发动：" + e2);
            Assert.AreEqual(1, game.EffectEngine.AreaAbilityUsesThisTurn(area, "DQ014_A_AreaActionSecretDuel", 1),
                "P1 计数＝1");
            Assert.AreEqual(1, game.EffectEngine.AreaAbilityUsesThisTurn(area, "DQ014_A_AreaActionSecretDuel", 2),
                "P2 计数＝1（各算各的）");
        }

        // ==================== ④ 代价候选只含发动者自己的角色 ====================

        public void Test地区行动能力只能横置发动者自己的角色()
        {
            var game = NewGame();
            string area = PlantAreaAtSlot0(game, LoadArea(Dq014Tres), 1);
            var mine = PutInArea(game, "d14_own", area, 1);
            var theirs = PutInArea(game, "d14_enemy", area, 2);
            EnterActionStep(game, 1);
            game.PlayerManager.GrantTemporaryMana(1, 3);

            var cands = game.EffectEngine.GetAreaTapCostCandidates(area, 1);
            Assert.AreEqual(1, cands.Count, "P1 的代价候选只有自己的 1 个角色");
            Assert.AreEqual(mine.UID, cands[0].UID, "候选＝自己那张");

            bool ok = game.EffectEngine.ActivateAreaAbility(1, area, null, theirs.UID, out string err);
            Assert.IsFalse(ok, "指定对手角色作代价 ⇒ 必须拒绝");
            Assert.IsTrue(err != null && err.Contains("不是合法候选"), "拒绝原因应指明候选非法，实际：" + err);
            Assert.IsFalse(theirs.IsTapped, "对手角色不得被横置");
            Assert.IsFalse(mine.IsTapped, "被拒绝时本方角色也不该被横置（代价在门禁之后）");
        }

        // ==================== ⑤ 结算真的走隐秘对抗 ====================

        public void Test地区行动能力结算进行一次隐秘对抗()
        {
            var game = NewGame();
            PutCouncils(game);
            string area = PlantAreaAtSlot0(game, LoadArea(Dq014Tres), 1);
            var mine = PutInArea(game, "d14_duel", area, 1);
            ClearHandsAndDecks(game);
            EnterActionStep(game, 1);
            game.PlayerManager.GrantTemporaryMana(1, 3);
            // 步骤①：双方各把牌库顶一张置入手牌 ⇒ 恰好这两张；点数＝印刷费用 ⇒ P1(9) 必胜 P2(0)
            PutOnDeckTop(game, "d14_top_p1", 1, 9);
            PutOnDeckTop(game, "d14_top_p2", 2, 0);
            int secretBefore = CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Secret);

            Assert.IsTrue(game.EffectEngine.ActivateAreaAbility(1, area, null, mine.UID, out string err),
                "发动应成功：" + err);
            Drain(game);

            int secretAfter = CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Secret);
            Assert.AreEqual(secretBefore + 1, secretAfter,
                "隐秘对抗由 P1 获胜 ⇒ 无网关兜底取『己方秘社 +【隐秘】』⇒ 恰好 +1");
            Assert.IsTrue(game.StackManager.IsEmpty, "堆叠应已清空");
        }

        /// <summary>"玩家点『全部入堆叠』并关窗"＝玩家选择发动赢取触发。</summary>
        private sealed class PushAllTriggerView : Script.Interfaces.ITriggerView
        {
            public void OpenTriggerOrderForPlayer(int ownerPlayerId,
                List<StackEffectInstance> triggers,
                System.Action<List<StackEffectInstance>> onEnterStack, System.Action onDone)
            {
                onEnterStack?.Invoke(new List<StackEffectInstance>(triggers ?? new List<StackEffectInstance>()));
                onDone?.Invoke();
            }

            public void RequestTargetSelection(StackEffectInstance trigger, List<string> validTargetUids,
                System.Action<string> onPicked)
                => onPicked?.Invoke(validTargetUids != null && validTargetUids.Count > 0 ? validTargetUids[0] : null);

            public void RemoveOrderEntries(List<StackEffectInstance> pushed) { }
        }
    }
}
