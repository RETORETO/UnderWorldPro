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
    /// 【XQ 卡效果·批 I 之一】XQ018 计时人（2026-11-02）。
    /// 卡文：「**现身触发：在目标角色或附属上放置或移除一个时间标志。**」
    ///
    /// **零新原语**，全靠现成的两条链：
    ///  · 「放置**或**移除」＝`EffectData.Modes` 二选一（K16 触发版，与 JC110 闲人的绿地同款）；
    ///  · 「时间标志」＝卡上 `Counters`（`PlaceCounter` / `RemoveCounter`），**不是** `PlaceToken` 的地区势力标志。
    ///
    /// 顺带锁住判据㉕：卡文没写"其他/另一个" ⇒ `CanTargetSelf = true`，计时人自己也是合法目标。
    /// </summary>
    public class XQCardBatchITests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/XQ/";

        // ==================== 夹具 ====================

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261112 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(2);
            return game;
        }

        private static PlayerCardData Load(string uid)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(Dir + uid + ".tres");
            Assert.IsNotNull(tmpl, $"{uid} 的 .tres 应可加载");
            CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static EffectData Find(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        private static PlayerCardData Probe(string uid, CardCategory cat = CardCategory.Character)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = "探针_" + uid,
                Cost = 0,
                CategoryFlag = cat,
                Defense = cat == CardCategory.Attachment ? -1 : 2,
            };
            t.SubCategories.Add("人类");
            t._effectsInjected = true;
            return t;
        }

        private static CardInstance OnField(GameInitializer game, PlayerCardData tpl, int pid, string area)
        {
            var c = game.CardManager.CreateCardInstance(tpl, pid);
            game.ZoneManager.MoveToArea(c, area, pid);
            return c;
        }

        private static string Area(GameInitializer game, int index)
            => game.AreaManager.GetOrderedAreaUids()[index];

        private static void ResolveStack(GameInitializer game)
        {
            for (int i = 0; i < 12 && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
        }

        private static int TimeMarkers(CardInstance c)
            => (c?.Counters != null && c.Counters.TryGetValue("时间标志", out int n)) ? n : 0;

        /// <summary>触发排序桩：全部触发按默认顺序直接入堆叠（**不弹模式窗** ⇒ 走确定性兜底＝模式 1）。</summary>
        private sealed class EnterAllTriggerView : Script.Interfaces.ITriggerView
        {
            public void OpenTriggerOrderForPlayer(int ownerPlayerId,
                List<Script.Data.Effects.StackEffectInstance> triggers,
                System.Action<List<Script.Data.Effects.StackEffectInstance>> onEnterStack, System.Action onDone)
                => onEnterStack?.Invoke(triggers);

            /// <summary>优先选它（在候选里时）；为空则取第一个。用于把"目标到底绑没绑上"测出来。</summary>
            public string PreferUid;

            public void RequestTargetSelection(Script.Data.Effects.StackEffectInstance trigger, List<string> validTargetUids,
                System.Action<string> onPicked)
            {
                string pick = null;
                if (!string.IsNullOrEmpty(PreferUid) && validTargetUids != null && validTargetUids.Contains(PreferUid))
                    pick = PreferUid;
                else if (validTargetUids != null && validTargetUids.Count > 0)
                    pick = validTargetUids[0];
                onPicked?.Invoke(pick);
            }

            public void RemoveOrderEntries(List<Script.Data.Effects.StackEffectInstance> pushed) { }
        }

        /// <summary>联机网关桩：`SelectEffectMode` 按 `ModeAnswer` 回包，其余请求一律取第一个候选。</summary>
        private sealed class ModeStubGateway : Script.Net.IInputGateway
        {
            public readonly List<Script.Net.ChoiceRequest> Requests = new List<Script.Net.ChoiceRequest>();
            public int ModeAnswer;
            public string PreferUid;   // 目标选择时优先选它（在候选里时）

            public System.Threading.Tasks.Task<Script.Net.ChoiceResult> RequestChoice(int playerId, Script.Net.ChoiceRequest req)
            {
                Requests.Add(req);
                if (req.RequestKind == Script.Net.ChoiceRequest.Kind.SelectEffectMode)
                {
                    var r = new Script.Net.ChoiceResult { RequestId = req.RequestId };
                    r.SelectedIndices.Add(ModeAnswer);
                    return System.Threading.Tasks.Task.FromResult(r);
                }
                if (req.RequestKind == Script.Net.ChoiceRequest.Kind.SelectTriggerOrder)
                    return System.Threading.Tasks.Task.FromResult(new Script.Net.ChoiceResult { RequestId = req.RequestId });

                string pick = null;
                if (!string.IsNullOrEmpty(PreferUid) && req.OptionUids != null && req.OptionUids.Contains(PreferUid))
                    pick = PreferUid;
                else if (req.OptionUids != null && req.OptionUids.Count > 0)
                    pick = req.OptionUids[0];
                return System.Threading.Tasks.Task.FromResult(new Script.Net.ChoiceResult
                {
                    RequestId = req.RequestId,
                    SelectedUid = pick,
                });
            }
        }

        /// <summary>把关卡以**暗藏**状态放在场上（供"现身"用）。</summary>
        private static CardInstance CovertOnField(GameInitializer game, PlayerCardData tpl, int pid, string area)
        {
            var c = OnField(game, tpl, pid, area);
            c.SetCovert(true);
            return c;
        }

        // ==================== ① 结构 ====================

        /// <summary>结构：现身触发 + 强制 + 两个模式（放置/移除）+ 模式内目标＝角色或附属 + 时间标志。</summary>
        public void TestXQ018_结构_现身时放置或移除时间标志()
        {
            var tmpl = Load("XQ018_jishiren");

            var e = Find(tmpl, "XQ018_1_OnRevealPlaceOrRemoveTimeMarker");
            Assert.IsNotNull(e, "应有『现身触发：在目标角色或附属上放置或移除一个时间标志』");
            Assert.AreEqual(EffectTiming.UncoverTrigger, e.Timing, "现身触发（暗藏→正面）");
            Assert.IsFalse(e.Forced, "卡文只写『现身触发：』、无『强制』⇒ 可放弃（十问 §三-3）");

            Assert.IsNotNull(e.Modes, "『放置**或**移除』＝二选一，必须以 Modes 表达");
            Assert.AreEqual(2, e.Modes.Count, "两个模式");
            Assert.AreEqual(1, e.Modes[0].Actions.Count, "模式1 一条动作");
            Assert.AreEqual(1, e.Modes[1].Actions.Count, "模式2 一条动作");

            Assert.AreEqual(ActionVerb.PlaceCounter, e.Modes[0].Actions[0].Verb, "模式1＝放置");
            Assert.AreEqual("时间标志", e.Modes[0].Actions[0].Args[0], "标志名＝时间标志（卡上 Counters）");
            Assert.AreEqual("目标", e.Modes[0].Actions[0].Args[2], "作用于选中的目标");

            Assert.AreEqual(ActionVerb.RemoveCounter, e.Modes[1].Actions[0].Verb, "模式2＝移除");
            Assert.AreEqual("时间标志", e.Modes[1].Actions[0].Args[0], "移除的也是时间标志");
            Assert.AreEqual("目标", e.Modes[1].Actions[0].Args[2], "作用于选中的目标");

            foreach (var m in e.Modes)
            {
                Assert.IsNotNull(m.Target, "模式内必须自带目标声明（否则取不到候选）");
                Assert.AreEqual(TargetKind.Character, m.Target.Kind, "目标大类＝角色");
                Assert.AreEqual(TargetKind.Attachment, m.Target.KindAlt, "『或附属』⇒ KindAlt＝附属（OR）");
                Assert.IsTrue(m.Target.NeedsSelection, "需要选目标");
                Assert.IsTrue(m.Target.CanTargetSelf,
                    "卡文没写『其他/另一个』⇒ 按判据㉕ 默认允许取自身（计时人自己也是角色）");
            }
        }

        // ==================== ② 行为：无 UI 兜底取模式 1（放置） ====================

        /// <summary>现身 ⇒ 兜底模式 1（放置），唯一候选是计时人自己 ⇒ 自己获得 1 个时间标志。</summary>
        [Scenario("SCN-XQ018-ADMISSION-C6F6B43BA7")]
        public void TestXQ018_现身默认放置一个时间标志()
        {
            var game = NewGame();
            var a0 = Area(game, 0);

            // 放一张**旁观角色**并把目标钉在它身上：这样"目标到底有没有绑上"才测得出来——
            // 若绑定失效（target 为空），动作会回落到**来源卡**，那旁观者不会被加、计时人自己会被加。
            var holder = OnField(game, Probe("T_xqi_018_place_holder"), 1, a0);
            game.TurnManager.SetTriggerView(new EnterAllTriggerView { PreferUid = holder.UID });

            var jishiren = CovertOnField(game, Load("XQ018_jishiren"), 1, a0);
            Assert.AreEqual(0, TimeMarkers(jishiren), "前置：身上没有时间标志");
            Assert.AreEqual(0, TimeMarkers(holder), "前置：旁观者身上也没有");

            game.CardManager.RevealCard(jishiren);      // 现身 → UncoverTrigger
            Assert.IsTrue(game.StackManager.Entries.Count > 0, "现身触发应入堆叠");
            ResolveStack(game);

            Assert.AreEqual(1, TimeMarkers(holder), "兜底走模式1（放置）⇒ **被选中的目标** +1 个时间标志");
            Assert.AreEqual(0, TimeMarkers(jishiren),
                "目标绑对了 ⇒ 不会回落成来源卡自己（这是本批 `EffectiveTarget` 缺口的观测点）");
            Assert.IsFalse(jishiren.IsCovert, "已翻回正面");
        }

        // ==================== ③ 行为：选模式 2（移除） ====================

        /// <summary>联机选模式 2 ⇒ 移除目标身上的一个时间标志（2 → 1，不是清零）。</summary>
        [Scenario("SCN-XQ018-ADMISSION-869F3298E7")]
        public void TestXQ018_选移除模式时减少一个时间标志()
        {
            var game = NewGame();
            var a0 = Area(game, 0);
            // 只有"另一张角色"有标志，并把目标钉死它（不靠候选顺序）
            var holder = OnField(game, Probe("T_xqi_018_holder"), 1, a0);
            holder.AddCounter("时间标志", 2);

            var gw = new ModeStubGateway { ModeAnswer = 1, PreferUid = holder.UID };   // 选"移除"
            game.TurnManager.InputGateway = gw;

            var jishiren = CovertOnField(game, Load("XQ018_jishiren"), 1, a0);

            game.CardManager.RevealCard(jishiren);
            for (int i = 0; i < 50 && game.StackManager.Entries.Count == 0; i++)
                System.Threading.Thread.Sleep(5);
            ResolveStack(game);

            Assert.AreEqual(1, TimeMarkers(holder), "模式2（移除）对被选中的目标生效：2 → 1");
            Assert.AreEqual(0, TimeMarkers(jishiren), "计时人自己没被误加/误减");
        }
    }
}
