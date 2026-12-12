using System.Collections.Generic;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【P3·"在下一个准备步骤开始时…"→ JC024 S．P．T董事局②】
    /// 卡文：快速行动2：将S．P．T董事局潜伏。在下一个准备步骤开始时，令其现身，且不需要支付其费用。
    ///
    /// 【2026-11 用户口径修正】不再复用**一次性待触发承诺**（`EffectData.Pending`：兑现时会被当成一条触发
    /// → 触发排序窗 → **入堆叠** → 双方让过 → 才结算），改为**直现身通道**
    /// （`EffectData.RevealSelfAtNextPrepare` → `EffectEngine.RegisterNextTurnReveal` →
    /// `TurnManager.DoPrepare` 在 `OnTurnStarted` 广播**之前** `ProcessNextTurnReveals`）：
    ///  · 时点＝"**准备步骤开始时**"（与"回合结束效果失效"同为自动时点，玩家没有响应窗口）；
    ///  · 执行＝`CardManager.RevealCard` 直接翻面 ⇒ **不入堆叠、不询问优先权、不支付任何费用**
    ///    （卡文"且不需要支付其费用"）；
    ///  · "**下一个**"由 `RegisterTurn &lt; 当前回合` 保证（登记当回合的准备步骤不会立刻兑现）；
    ///  · **版本号锁**（2026-11-05 用户口径）：登记时记下「**潜伏之后**」的 `VersionId`，兑现时
    ///    要求当期版本号与它一致；潜伏之后若又发生任何 BumpVersion（翻面现身再翻回去、离场回场、
    ///    夺控、子类别变更…）则承诺作废、不再现身——"令其现身"只对当初那个暗藏者状态成立；
    ///  · 兑现时卡已离场/已正面 ⇒ 静默丢弃（登记先消费，不留幽灵承诺）。
    /// </summary>
    public class P3StepPledgeTests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/JC/";

        private static GameInitializer NewGame(int areas = 2)
        {
            var game = new GameInitializer { DebugSeed = 173 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            // 触发窗桩必须在**任何卡进场之前**设置：JC024 现在带『进场触发』（授予机动），`_view` 为空会 NRE。
            game.TurnManager.SetTriggerView(new EnterAllTriggerView());
            return game;
        }

        private static PlayerCardData Load(string fileName)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(Dir + fileName + ".tres");
            if (tmpl != null) CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static List<string> Areas(GameInitializer game) => game.AreaManager.GetOrderedAreaUids();

        private static PlayerCardData Probe(string uid, CardCategory category = CardCategory.Character)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = 0,
                CategoryFlag = category, Defense = 1,
            };
            tmpl._effectsInjected = true;
            return tmpl;
        }

        private static void GiveAssets(GameInitializer game, int playerId, int n, CardColor color)
        {
            for (int i = 0; i < n; i++)
            {
                var tmpl = Probe($"TS_sp_asset_{playerId}_{i}", CardCategory.Attachment);
                tmpl.Colors.Add(color);
                var asset = game.CardManager.CreateCardInstance(tmpl, playerId);
                game.ZoneManager.MoveToAsset(asset, playerId);
            }
        }

        private static EffectData FindEffect(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        private sealed class EnterAllTriggerView : Script.Interfaces.ITriggerView
        {
            public void OpenTriggerOrderForPlayer(int ownerPlayerId,
                List<Script.Data.Effects.StackEffectInstance> triggers,
                System.Action<List<Script.Data.Effects.StackEffectInstance>> onEnterStack, System.Action onDone)
                => onEnterStack?.Invoke(triggers);

            public void RequestTargetSelection(Script.Data.Effects.StackEffectInstance trigger, List<string> validTargetUids,
                System.Action<string> onPicked)
                => onPicked?.Invoke(validTargetUids != null && validTargetUids.Count > 0 ? validTargetUids[0] : null);

            public void RemoveOrderEntries(List<Script.Data.Effects.StackEffectInstance> pushed) { }
        }

        private static void ResolveStackOnce(GameInitializer game)
        {
            for (int i = 0; i < 2 && !game.StackManager.IsEmpty; i++)
            {
                int p = game.TurnManager.PriorityPlayerId;
                game.TurnManager.Pass(p);
            }
        }

        /// <summary>把回合推进到**下一个准备步骤**（靠双方连续让过推进步骤机）。</summary>
        private static void AdvanceToNextPrepare(GameInitializer game)
        {
            game.TurnManager.NextTurn();
            for (int i = 0; i < 12 && game.TurnManager.CurrentPhase != global::TurnManager.TurnPhase.StartPrepare; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
            ResolveStackOnce(game);
        }

        // ==================== ① 结构 ====================

        public void TestStepPledge_JC024结构()
        {
            var tmpl = Load("JC024_SPTdongshiju");
            Assert.IsNotNull(tmpl, "JC024 模板应可加载");

            var e = FindEffect(tmpl, "JC024_2_LatentThenFreeUncoverNextPrepare");
            Assert.IsNotNull(e, "JC024 应有『潜伏 + 下个准备步骤免费现身』激活");
            Assert.AreEqual(EffectTiming.CharacterActivated, e.Timing, "角色激活");
            Assert.AreEqual("快速", e.ActivateWindow, "窗口＝快速");
            Assert.AreEqual(2, e.Cost, "卡文『快速行动2』→ 费用 2");
            Assert.AreEqual(ActionVerb.Latent, e.Actions[0].Verb, "动作 1＝潜伏自身");
            Assert.IsNull(e.Pending, "动作 2 **不再**走『一次性承诺』（那会被兑现成触发、入堆叠）");
            Assert.IsTrue(e.RevealSelfAtNextPrepare, "动作 2＝登记『下个准备步骤开始时**直接现身**』（不入堆叠）");
        }

        // ==================== ② 激活：潜伏 + 登记承诺（不立即现身） ====================

        public void TestStepPledge_激活则潜伏并登记承诺()
        {
            var game = NewGame();
            string area = Areas(game)[0];
            GiveAssets(game, 1, 3, (CardColor)3);
            var unit = game.CardManager.CreateCardInstance(Load("JC024_SPTdongshiju"), 1);
            game.ZoneManager.MoveToArea(unit, area, 1);
            game.TurnManager.PriorityPlayerId = 1;
            game.TurnManager.SetTriggerView(new EnterAllTriggerView());

            int manaBefore = game.PlayerManager.GetAvailableMana(1);
            var e = FindEffect(unit.PlayerTemplate, "JC024_2_LatentThenFreeUncoverNextPrepare");
            EffectEngine.Instance.ActivateAbility(unit, e, null);
            Assert.IsFalse(game.StackManager.IsEmpty, "激活入堆叠");
            ResolveStackOnce(game);

            Assert.IsTrue(unit.IsCovert, "① 已将自身潜伏（翻面为暗藏者）");
            Assert.AreEqual(manaBefore - 2, game.PlayerManager.GetAvailableMana(1), "支付 2 费（快速行动2）");
            Assert.AreEqual(1, EffectEngine.Instance.NextTurnRevealCount, "② 已登记『下个准备步骤直接现身』");
            Assert.IsTrue(unit.IsCovert, "登记承诺本身**不**现身");
        }

        [Scenario("SCN-JC-ADMIT-024-RETURN")]
        public void TestJC024_发动后结算前翻面再翻回_不得潜伏新身份()
        {
            var game = NewGame();
            string area = Areas(game)[0];
            GiveAssets(game, 1, 3, (CardColor)3);
            var unit = game.CardManager.CreateCardInstance(Load("JC024_SPTdongshiju"), 1);
            game.ZoneManager.MoveToArea(unit, area, 1);
            game.TurnManager.PriorityPlayerId = 1;
            var effect = FindEffect(unit.PlayerTemplate, "JC024_2_LatentThenFreeUncoverNextPrepare");
            Assert.IsTrue(game.EffectEngine.ActivateAbility(unit, effect, null), "真实发动自指能力并入栈");
            int activatedVersion = unit.VersionId;
            int manaAfterActivation = game.PlayerManager.GetAvailableMana(1);
            // 模拟堆叠等待期间已发生翻面；最终又是争夺区正面角色，仍不是原身份。
            unit.SetCovert(true);
            unit.SetCovert(false);
            Assert.AreNotEqual(activatedVersion, unit.VersionId, "前置：发动后已变版");
            ResolveStackOnce(game);
            Assert.IsFalse(unit.IsCovert, "旧自指效果不得让新身份潜伏");
            Assert.AreEqual(0, game.EffectEngine.NextTurnRevealCount, "首次动作失效，不得登记后续现身");
            Assert.AreEqual(manaAfterActivation, game.PlayerManager.GetAvailableMana(1), "失效不退还已付发动费用");
        }

        // ==================== ③ 兑现：下一个准备步骤 → 免费现身（不扣费） ====================

        [Scenario("SCN-JC-ADMIT-024-RETURN")]
        public void TestStepPledge_下个准备步骤免费现身()
        {
            var game = NewGame();
            string area = Areas(game)[0];
            // 只给 2 张资产：刚好够发动（快速行动2），**远不够**支付卡面费用 6 →
            // 若现身需要付费，则此刻根本付不起；现身仍成功即证明"不需要支付其费用"。
            GiveAssets(game, 1, 2, (CardColor)3);
            var unit = game.CardManager.CreateCardInstance(Load("JC024_SPTdongshiju"), 1);
            game.ZoneManager.MoveToArea(unit, area, 1);
            game.TurnManager.PriorityPlayerId = 1;
            game.TurnManager.SetTriggerView(new EnterAllTriggerView());

            var e = FindEffect(unit.PlayerTemplate, "JC024_2_LatentThenFreeUncoverNextPrepare");
            EffectEngine.Instance.ActivateAbility(unit, e, null);
            ResolveStackOnce(game);
            Assert.IsTrue(unit.IsCovert, "前置：已潜伏");
            Assert.AreEqual(0, game.PlayerManager.GetAvailableMana(1), "前置：费用已用尽（恰够发动）");
            Assert.IsTrue(unit.PlayerTemplate.Cost > game.PlayerManager.GetAvailableMana(1),
                "前置：当前可用费用**远低于**卡面费用 6");

            AdvanceToNextPrepare(game);

            Assert.IsFalse(unit.IsCovert, "下一个准备步骤 → 已现身（正面角色）");
            Assert.AreEqual(CardZone.AreaZone, unit.CurrentZone, "现身不移动（仍在原地区）");
            Assert.AreEqual(0, EffectEngine.Instance.NextTurnRevealCount, "登记已兑现并消费");
            // 准备步骤会重置（资产解横置）→ 可用费用回到 2，即**没有**为现身支付过 6 费
            // （若强行扣费，只会被拒绝而无法现身；现身成功本身即证明免费）。
            Assert.AreEqual(2, game.PlayerManager.GetAvailableMana(1), "现身未发生任何付费（重置后仍为 2）");
        }

        /// <summary>
        /// 【2026-11 用户口径】现身是**直接执行**（"类似回合结束效果失效的时点"）：
        /// 到达准备步骤时立刻翻正，**不产生对应的入堆叠条目**、不询问优先权。
        /// </summary>
        public void TestStepPledge_准备步骤直接现身_不入堆叠()
        {
            var game = NewGame();
            string area = Areas(game)[0];
            GiveAssets(game, 1, 3, (CardColor)3);
            var unit = game.CardManager.CreateCardInstance(Load("JC024_SPTdongshiju"), 1);
            game.ZoneManager.MoveToArea(unit, area, 1);
            game.TurnManager.PriorityPlayerId = 1;
            game.TurnManager.SetTriggerView(new EnterAllTriggerView());

            var e = FindEffect(unit.PlayerTemplate, "JC024_2_LatentThenFreeUncoverNextPrepare");
            EffectEngine.Instance.ActivateAbility(unit, e, null);
            ResolveStackOnce(game);
            Assert.IsTrue(unit.IsCovert, "前置：已潜伏");

            // 手动推进到准备步骤，但**先不结算堆叠**：现身必须已经在 DoPrepare 内完成
            game.TurnManager.NextTurn();
            for (int i = 0; i < 12 && game.TurnManager.CurrentPhase != global::TurnManager.TurnPhase.StartPrepare; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);

            Assert.IsFalse(unit.IsCovert, "准备步骤开始即已**直接现身**（早于任何堆叠结算）");
            foreach (var en in game.StackManager.Entries)
            {
                var id = en.EffectDataEffect?.EffectId;
                Assert.IsFalse(id != null && id.StartsWith("Pending_", System.StringComparison.Ordinal),
                    "现身**不入堆叠**：不应出现 Pending_ 条目");
            }
            ResolveStackOnce(game);
            Assert.IsFalse(unit.IsCovert, "结算后仍为正面");
        }

        /// <summary>
        /// 【2026-11·用户实测"JC024 完全无法激活效果"→ 转正的行为锁定用例】
        ///
        /// 锁三件事，缺一条这张卡就"看得见点不动"：
        ///  ① **可发动**：服务端口径（`CheckActivateEffect`＝投影/高亮/候选的同一实现）必须判可发动，
        ///     并且投影 `ActivatableUids` 收它、`ActivationAbilities` 里那一条 `Activatable=true`；
        ///  ② **不进拖拽**：「将自身潜伏」是自我指代、不需要目标（`Target.Kind=None / NeedsSelection=false`），
        ///     拖拽对它只可能"按下→无落点→取消"，而 `ArenaOl._Input` 会 `AcceptEvent()` 吞掉左键
        ///     ⇒ 双击永远到不了卡 UI。故须 `Draggable=false`、`ResolveProjectedDragAbility=null`；
        ///  ③ **双击可发**：`IsDoubleClickActivationSource=true` 且能力恰好 1 条 ⇒ 双击直发。
        ///
        /// ①③ 合起来才是用户要的"能发"；② 是"发得出去"的前提（旧实现就断在这里）。
        /// 之后继续验证效果本体：**发动入堆叠 → 结算潜伏 → 下个准备步骤直接现身（不入堆叠、不付费）**。
        /// </summary>
        public void TestStepPledge_可发动且要走双击不走拖拽()
        {
            var game = NewGame();
            string area = Areas(game)[0];
            GiveAssets(game, 1, 3, (CardColor)3);
            var unit = game.CardManager.CreateCardInstance(Load("JC024_SPTdongshiju"), 1);
            game.ZoneManager.MoveToArea(unit, area, 1);
            game.TurnManager.PriorityPlayerId = 1;

            var e = FindEffect(unit.PlayerTemplate, "JC024_2_LatentThenFreeUncoverNextPrepare");
            Assert.IsNotNull(e, "JC024 应有『潜伏 + 下个准备步骤免费现身』激活");

            // ---------- ① 可发动（服务端权威口径） ----------
            Assert.IsTrue(ActivateEligibility.CheckActivateEffect(unit, e, game.TurnManager, game.PlayerManager,
                    game.CardManager, out string why),
                $"JC024 的快速行动2 应可发动（不满足原因：{why}）");
            Assert.IsTrue(ActivateEligibility.CanActivate(unit, game.TurnManager, game.PlayerManager, game.CardManager),
                "整卡口径也应判可发动");

            var view = LegalityProjection.Build(game.CardManager, game.PlayerManager, game.TurnManager,
                game.ZoneManager, 1);
            Assert.IsNotNull(view, "应生成合法性投影");
            bool inActivatable = false;
            foreach (var uid in view.ActivatableUids)
                if (uid == unit.UID) { inActivatable = true; break; }
            Assert.IsTrue(inActivatable, "投影的可发动清单必须包含 JC024（否则联机下按钮恒灰＝用户报的『无法激活』）");

            bool foundAbility = false;
            foreach (var a in view.ActivationAbilities)
            {
                if (a == null || a.SourceUid != unit.UID || a.EffectId != e.EffectId) continue;
                foundAbility = true;
                Assert.IsTrue(a.Activatable, $"投影里这条能力应可发动（服务端原因：{a.BlockReason}）");
                Assert.IsFalse(a.Draggable, "不需要目标 ⇒ 投影也不得标『可拖拽』（否则客户端吞掉左键、双击不可达）");
            }
            Assert.IsTrue(foundAbility, "投影必须下发 JC024_2 这条能力");

            // ---------- ② 不进拖拽 ----------
            Assert.IsFalse(ActivateEligibility.CanDragActivate(unit, out _),
                "自我指代、无目标 ⇒ 不走拖拽（拖拽无落点，只会吞掉左键）");
            Assert.IsFalse(ActivateEligibility.IsDraggableAbility(e), "单条判据同样不可拖拽");
            Assert.IsNull(ActivateEligibility.ResolveProjectedDragAbility(unit, view),
                "当前投影下也不得解析出拖拽能力");

            // ---------- ③ 双击可发 ----------
            Assert.IsTrue(ActivateEligibility.IsDoubleClickActivationSource(unit), "争夺区正面角色可双击");
            Assert.AreEqual(1, ActivateEligibility.GetAllActivateAbilities(unit).Count,
                "只有 1 条激活能力 ⇒ 双击直发（不需要效果选择窗）");

            // ---------- 效果本体：入堆叠 → 潜伏 → 下个准备步骤直接现身 ----------
            int stackBefore = game.StackManager.Entries.Count;
            int manaBefore = game.PlayerManager.GetAvailableMana(1);   // 3 张资产 ⇒ 3
            EffectEngine.Instance.ActivateAbility(unit, e, null);
            bool pushed = false;
            foreach (var en in game.StackManager.Entries)
                if (en.EffectDataEffect?.EffectId == e.EffectId) { pushed = true; break; }
            Assert.IsTrue(pushed, "**回合内发动效果加入堆叠**（可被响应，不是直发）");
            Assert.IsTrue(game.StackManager.Entries.Count > stackBefore, "堆叠条目应增加");

            ResolveStackOnce(game);
            Assert.IsTrue(unit.IsCovert, "结算后自身潜伏（翻面为暗藏者）");
            Assert.AreEqual(1, EffectEngine.Instance.NextTurnRevealCount, "已登记『下个准备步骤直接现身』");

            AdvanceToNextPrepare(game);
            Assert.IsFalse(unit.IsCovert, "下个准备步骤开始即直接现身");
            Assert.AreEqual(0, EffectEngine.Instance.NextTurnRevealCount, "登记已兑现并消费");
            // 准备步骤会重置（资产解横置）⇒ 可用费用回到发动前的满额；
            // 若现身需要支付卡面费用 6，此刻会被拒绝而无法现身 ⇒ **现身成功本身即证明免费**。
            Assert.AreEqual(manaBefore, game.PlayerManager.GetAvailableMana(1), "现身未付费（重置后回到发动前的满额）");
            foreach (var en in game.StackManager.Entries)
            {
                var id = en.EffectDataEffect?.EffectId;
                Assert.IsFalse(id != null && id.StartsWith("Pending_", System.StringComparison.Ordinal),
                    "现身**不入堆叠**：不应出现 Pending_ 条目");
            }
        }

        /// <summary>
        /// 【2026-11-05·用户报障】**潜伏后版本号再变 ⇒ 承诺作废、不再现身**。
        /// 卡文"令其现身"指的是**当初潜伏的那一个状态**；登记时锁定「潜伏之后」的版本号
        /// （不是潜伏前的），兑现时与当期版本号不一致即丢弃。本用例用最小口径（直接 `BumpVersion`）锁这一条。
        /// </summary>
        [Scenario("SCN-JC-ADMIT-024-RETURN")]
        public void TestStepPledge_潜伏后版本号再变则不再现身()
        {
            var game = NewGame();
            string area = Areas(game)[0];
            GiveAssets(game, 1, 3, (CardColor)3);
            var unit = game.CardManager.CreateCardInstance(Load("JC024_SPTdongshiju"), 1);
            game.ZoneManager.MoveToArea(unit, area, 1);
            game.TurnManager.PriorityPlayerId = 1;
            game.TurnManager.SetTriggerView(new EnterAllTriggerView());

            var e = FindEffect(unit.PlayerTemplate, "JC024_2_LatentThenFreeUncoverNextPrepare");
            EffectEngine.Instance.ActivateAbility(unit, e, null);
            ResolveStackOnce(game);
            Assert.IsTrue(unit.IsCovert, "前置：已潜伏");
            Assert.AreEqual(1, EffectEngine.Instance.NextTurnRevealCount, "前置：已登记直现身");
            int locked = unit.VersionId;   // 潜伏之后的版本号（登记时锁定的就是它）

            unit.BumpVersion();            // 潜伏之后版本号再次变化
            Assert.AreNotEqual(locked, unit.VersionId, "前置：版本号确实变了");

            AdvanceToNextPrepare(game);

            Assert.IsTrue(unit.IsCovert, "潜伏后版本号再变 ⇒ 已不是当初那个暗藏者，**不再现身**");
            Assert.AreEqual(0, EffectEngine.Instance.NextTurnRevealCount, "登记仍被消费（不留到以后）");
        }

        /// <summary>
        /// 【2026-11-05·用户口径的原始触发】**卡翻面现身、再翻回去** ⇒ 版本号两次变动 ⇒ 不再现身。
        /// 这是"潜伏后版本号再次变化"的真实来源：背→正（现身）→ 正→背（再次潜伏），
        /// 中间任何一步都会 `BumpVersion`，与登记时锁定的版本号对不上。
        /// </summary>
        public void TestStepPledge_翻面又翻回则不再现身()
        {
            var game = NewGame();
            string area = Areas(game)[0];
            GiveAssets(game, 1, 3, (CardColor)3);
            var unit = game.CardManager.CreateCardInstance(Load("JC024_SPTdongshiju"), 1);
            game.ZoneManager.MoveToArea(unit, area, 1);
            game.TurnManager.PriorityPlayerId = 1;
            game.TurnManager.SetTriggerView(new EnterAllTriggerView());

            var e = FindEffect(unit.PlayerTemplate, "JC024_2_LatentThenFreeUncoverNextPrepare");
            EffectEngine.Instance.ActivateAbility(unit, e, null);
            ResolveStackOnce(game);
            Assert.IsTrue(unit.IsCovert, "前置：已潜伏");
            int locked = unit.VersionId;

            // 背→正（现身）
            game.CardManager.RevealCard(unit);
            Assert.IsFalse(unit.IsCovert, "前置：已翻为正面");
            ResolveStackOnce(game);
            // 正→背（再次潜伏）
            unit.SetCovert(true);
            Assert.IsTrue(unit.IsCovert, "前置：又翻回暗藏者");
            Assert.AreNotEqual(locked, unit.VersionId, "两次翻面 ⇒ 版本号已两次变动");

            AdvanceToNextPrepare(game);

            Assert.IsTrue(unit.IsCovert, "翻面现身又翻回去 ⇒ 承诺已作废，准备阶段**不再**自动现身");
            Assert.AreEqual(0, EffectEngine.Instance.NextTurnRevealCount, "登记仍被消费");
        }

        /// <summary>兑现前卡已离场 → 现身动作安全跳过（不改状态、不报错）。</summary>
        public void TestStepPledge_离场后兑现安全跳过()
        {
            var game = NewGame();
            string area = Areas(game)[0];
            GiveAssets(game, 1, 3, (CardColor)3);
            var unit = game.CardManager.CreateCardInstance(Load("JC024_SPTdongshiju"), 1);
            game.ZoneManager.MoveToArea(unit, area, 1);
            game.TurnManager.PriorityPlayerId = 1;
            game.TurnManager.SetTriggerView(new EnterAllTriggerView());

            var e = FindEffect(unit.PlayerTemplate, "JC024_2_LatentThenFreeUncoverNextPrepare");
            EffectEngine.Instance.ActivateAbility(unit, e, null);
            ResolveStackOnce(game);
            Assert.AreEqual(1, EffectEngine.Instance.NextTurnRevealCount, "前置：已登记『下个准备步骤直接现身』");

            // 潜伏期间被消灭（离开争夺区）
            game.CardManager.ResolveDeath(unit, CardManager.DeathCause.Destroy);
            ResolveStackOnce(game);

            AdvanceToNextPrepare(game);

            Assert.AreEqual(CardZone.Graveyard, unit.CurrentZone, "卡仍在墓地（未被错误移回场上）");
            Assert.AreEqual(0, EffectEngine.Instance.NextTurnRevealCount, "登记仍被消费（时机已出现）");
        }
    }
}
