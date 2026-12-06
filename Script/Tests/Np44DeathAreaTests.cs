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
    /// 【NP44·2026-11-16】"每当**本地区的一个敌方角色**死亡时…"（CQ025 伥虎第③句）。
    ///
    /// 原语实际交付的内容（比工单 `NP44` §2 的预估**小得多**，见 §6 回执的更正）：
    ///  · **地区快照本来就有**——`CardInstance.LastDeathAreaUid` 由 `CardManager.ResolveDeath` 在广播
    ///    **之前**写入（2026-10-31 为 XQ008 加的），本工单只补了一条统一读取口径 `AreaAtDeathOrNow`
    ///    （快照优先、无快照回落实时值），**没有新造快照字段、也没动 `ResolveDeath`**；
    ///  · 真正新增的是**条件谓词** `DiedEnemyCharacterInSourceArea`：角色（`DiedAsCharacter`，暗藏者不算）
    ///    ∧ 敌方（`ControllerAtDeathOrNow`）∧ 本地区（`AreaAtDeathOrNow` ＝ 来源卡所在地区）。
    ///
    /// 覆盖纪律：结构断言（声明形态）＋ 谓词直测（1 正 4 反）＋ 端到端（真死一次，看触发收集与封印落地）。
    /// 反向验证写在 §"负例"对应用例的注释里。
    /// </summary>
    public class Np44DeathAreaTests : TestRunner
    {
        private const string CqDir = "res://Cards/Data/PlayerCards/CQ/";

        private static GameInitializer NewGame(int areas = 2)
        {
            var game = new GameInitializer { DebugSeed = 20261117 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            return game;
        }

        private static PlayerCardData Load(string name)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(CqDir + name + ".tres");
            if (tmpl != null) CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static List<string> Areas(GameInitializer game) => game.AreaManager.GetOrderedAreaUids();

        private static PlayerCardData Probe(string uid, string cardName = null, params string[] subs)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid,
                CardName = cardName ?? "探针_" + uid,
                Cost = 1,
                CategoryFlag = CardCategory.Character,
                Defense = 1,
            };
            foreach (var s in subs) tmpl.SubCategories.Add(s);
            tmpl._effectsInjected = true;
            return tmpl;
        }

        /// <summary>静默网关：触发排序按默认顺序全收；其余请求取第一项；从不取消。</summary>
        private sealed class FirstOptionGateway : Script.Net.IInputGateway
        {
            public int OrderRequests;
            public int DeckPickRequests;
            public readonly List<string> LastOrderUids = new();

            public System.Threading.Tasks.Task<Script.Net.ChoiceResult> RequestChoice(int playerId,
                Script.Net.ChoiceRequest req)
            {
                var r = new Script.Net.ChoiceResult { RequestId = req?.RequestId, Cancelled = false };
                switch (req?.RequestKind)
                {
                    case Script.Net.ChoiceRequest.Kind.SelectTriggerOrder:
                        OrderRequests++;
                        LastOrderUids.Clear();
                        if (req.OptionUids != null) LastOrderUids.AddRange(req.OptionUids);
                        // 不填 SelectedIndices ⇒ 服务端按默认顺序全部入栈
                        break;
                    case Script.Net.ChoiceRequest.Kind.SelectDeckCard:
                        DeckPickRequests++;
                        if (req.OptionUids != null && req.OptionUids.Count > 0) r.SelectedUid = req.OptionUids[0];
                        break;
                    default:
                        if (req?.OptionUids != null && req.OptionUids.Count > 0) r.SelectedUid = req.OptionUids[0];
                        break;
                }
                return System.Threading.Tasks.Task.FromResult(r);
            }
        }

        private static void ResolveStackOnce(GameInitializer game)
        {
            for (int i = 0; i < 2 && !game.StackManager.IsEmpty; i++)
            {
                int p = game.TurnManager.PriorityPlayerId;
                game.TurnManager.Pass(p);
            }
        }

        /// <summary>布置：本卡（CQ025）在地区 A；返回三个地区的引用。</summary>
        private static (CardInstance self, string areaA, string areaB) Setup(GameInitializer game)
        {
            var areas = Areas(game);
            var self = game.CardManager.CreateCardInstance(Load("CQ025_changhu"), 1);
            game.ZoneManager.MoveToArea(self, areas[0], 1);
            EffectEngine.Instance.RegisterPersistent(self);
            return (self, areas[0], areas[1]);
        }

        private static CardInstance Field(GameInitializer game, PlayerCardData tmpl, int playerId, string area)
        {
            var card = game.CardManager.CreateCardInstance(tmpl, playerId);
            game.ZoneManager.MoveToArea(card, area, playerId);
            return card;
        }

        // ==================== ① 结构 ====================

        /// <summary>CQ025 三条效果齐了；③ 的时机/谓词/检索参数逐一钉住。</summary>
        public void TestNp44_结构_CQ025三条效果()
        {
            var tmpl = Load("CQ025_changhu");
            Assert.AreEqual(3, tmpl.EffectDataList.Count, "①词条 ②进场对抗 ③死亡触发，三条都在");

            EffectData e = null;
            foreach (var x in tmpl.EffectDataList)
                if (x != null && x.EffectId == "CQ025_3_SealChangguiOnEnemyDeathInArea") e = x;
            Assert.IsNotNull(e, "应有③死亡触发");
            Assert.AreEqual(EffectTiming.OnCardDied, e.Timing, "时机＝死亡触发");
            Assert.AreEqual("DiedEnemyCharacterInSourceArea", e.Condition?.Predicate, "谓词＝本地区敌方角色死亡");
            Assert.AreEqual(1, e.Actions.Count, "一条动作：检索并封印");
            Assert.AreEqual(ActionVerb.Search, e.Actions[0].Verb, "动作＝检索");
            Assert.AreEqual("卡名:伥鬼", e.Actions[0].Args[0], "筛选＝名为伥鬼");
            Assert.AreEqual("封印", e.Actions[0].Args[1], "去向＝封印");
            Assert.AreEqual("自身", e.Actions[0].Args[2], "封印在伥虎（自身）上");
            Assert.AreEqual("牌库或墓地", e.Actions[0].Args[3], "范围＝牌库或墓地");
            Assert.IsTrue(e.RequireSourceVersionUnchanged, "宿主是自身 ⇒ 来源离场后不许硬结算");
        }

        // ==================== ② 谓词直测 ====================

        /// <summary>正例：本地区敌方正面角色死亡 ⇒ 满足。</summary>
        public void TestNp44_谓词_本地区敌方角色成立()
        {
            var game = NewGame();
            var (self, areaA, _) = Setup(game);
            var foe = Field(game, Probe("np44_foe"), 2, areaA);
            game.CardManager.ResolveDeath(foe, CardManager.DeathCause.Destroy);
            Assert.IsTrue(EffectEngine.Instance.EvaluateCondition(
                    "DiedEnemyCharacterInSourceArea", self, foe, foe, -1, areaA),
                "本地区敌方角色死亡 ⇒ 满足");
        }

        /// <summary>反例：本地区**本方**角色死亡 ⇒ 不满足（把"敌方"改成"任意"即红）。</summary>
        public void TestNp44_谓词_本方角色不成立()
        {
            var game = NewGame();
            var (self, areaA, _) = Setup(game);
            var own = Field(game, Probe("np44_own"), 1, areaA);
            game.CardManager.ResolveDeath(own, CardManager.DeathCause.Destroy);
            Assert.IsFalse(EffectEngine.Instance.EvaluateCondition(
                    "DiedEnemyCharacterInSourceArea", self, own, own, -1, areaA),
                "本方角色死亡 ⇒ 不满足");
        }

        /// <summary>反例：**其他地区**的敌方角色死亡 ⇒ 不满足（把"本地区"判定拆掉即红）。</summary>
        public void TestNp44_谓词_其他地区不成立()
        {
            var game = NewGame();
            var (self, areaA, areaB) = Setup(game);
            Assert.AreNotEqual(areaA, areaB, "前置：两个不同地区");
            var far = Field(game, Probe("np44_far"), 2, areaB);
            game.CardManager.ResolveDeath(far, CardManager.DeathCause.Destroy);
            Assert.AreEqual(areaB, far.LastDeathAreaUid, "死亡地快照＝地区 B");
            Assert.IsFalse(EffectEngine.Instance.EvaluateCondition(
                    "DiedEnemyCharacterInSourceArea", self, far, far, -1, areaB),
                "其他地区 ⇒ 不满足");
        }

        /// <summary>反例：敌方**暗藏者**死亡 ⇒ 不满足（暗藏者不是"角色"，规则书 §2.7）。</summary>
        public void TestNp44_谓词_敌方暗藏者不成立()
        {
            var game = NewGame();
            var (self, areaA, _) = Setup(game);
            var covert = Field(game, Probe("np44_covert"), 2, areaA);
            covert.SetCovert(true);
            int zoneBefore = covert.CurrentZone == CardZone.AreaZone ? 1 : 0;
            Assert.AreEqual(1, zoneBefore, "前置：暗藏者已在场上");
            game.CardManager.ResolveDeath(covert, CardManager.DeathCause.Destroy);
            Assert.IsTrue(covert.WasCovertAtDeath, "前置：死亡瞬间是暗藏状态");
            Assert.IsFalse(EffectEngine.Instance.EvaluateCondition(
                    "DiedEnemyCharacterInSourceArea", self, covert, covert, -1, areaA),
                "暗藏者不是角色 ⇒ 不满足");
        }

        /// <summary>反例：**夺控**后死亡 ⇒ 按死亡瞬间的控制者判"敌方"（拥有者是 P1，但当时归 P2 操作）。</summary>
        public void TestNp44_谓词_夺控后按死亡瞬间控制者()
        {
            var game = NewGame();
            var (self, areaA, _) = Setup(game);
            // 拥有者＝P1，但由 P2 操控进场 ⇒ 对 P1 而言是"敌方"
            var hijacked = Field(game, Probe("np44_hijack"), 2, areaA);
            Assert.AreEqual(2, hijacked.ControllerAtDeathOrNow, "前置：死亡瞬间控制者＝P2");
            game.CardManager.ResolveDeath(hijacked, CardManager.DeathCause.Destroy);
            Assert.IsTrue(EffectEngine.Instance.EvaluateCondition(
                    "DiedEnemyCharacterInSourceArea", self, hijacked, hijacked, -1, areaA),
                "控制者不是来源控制者 ⇒ 敌方成立");
        }

        /// <summary>来源已离场（不在地争夺区）⇒ 不满足：没有"本地区"这个参照物，不能放水成任意地区。</summary>
        public void TestNp44_谓词_来源离场fail_closed()
        {
            var game = NewGame();
            var (self, areaA, _) = Setup(game);
            var foe = Field(game, Probe("np44_foe2"), 2, areaA);
            game.ZoneManager.MoveToHand(self, 1);
            Assert.AreEqual(CardZone.Hand, self.CurrentZone, "前置：来源不在争夺区");
            game.CardManager.ResolveDeath(foe, CardManager.DeathCause.Destroy);
            Assert.IsFalse(EffectEngine.Instance.EvaluateCondition(
                    "DiedEnemyCharacterInSourceArea", self, foe, foe, -1, areaA),
                "来源离场 ⇒ 不满足（fail-closed）");
        }

        // ==================== ③ 端到端 ====================

        /// <summary>
        /// 本地区敌方角色死亡 ⇒ 触发被收集（网关收到排序请求，含本卡 UID）⇒ 解栈后伥鬼被封在本卡上。
        /// 反向验证：把谓词的"本地区"判定拆掉 ⇒ 第二条端到端用例（其他地区）会连同本条一起变绿/变红。
        /// </summary>
        [Scenario("SCN-CQ025-DEATH-SEAL-CHANGGUI")]
        public void TestNp44_端到端_本地区敌方死亡封印伥鬼()
        {
            var game = NewGame();
            var (self, areaA, _) = Setup(game);
            var gw = new FirstOptionGateway();
            game.SetInputGateway(gw);
            game.TurnManager.SetTriggerView(new EnterAllTriggerView());

            var changgui = game.CardManager.CreateCardInstance(Probe("np44_changgui", "伥鬼"), 1);
            game.ZoneManager.MoveToDeckTop(changgui, 1);
            var foe = Field(game, Probe("np44_foe3"), 2, areaA);

            game.CardManager.ResolveDeath(foe, CardManager.DeathCause.Destroy);

            Assert.AreEqual(1, gw.OrderRequests, "应收集到一条死亡触发（本卡③）");
            Assert.IsTrue(gw.LastOrderUids.Contains(self.UID), "收集的来源就是伥虎本身");
            ResolveStackOnce(game);

            Assert.AreEqual(1, self.SealedCards.Count, "伥鬼被封在伥虎上");
            Assert.IsTrue(ReferenceEquals(changgui, self.SealedCards[0]), "封的是那张伥鬼（实例身份，不是模板 UID）");
            Assert.AreEqual(CardZone.SealedZone, changgui.CurrentZone, "伥鬼离开牌库进入封印区");
        }

        /// <summary>其他地区的敌方角色死亡 ⇒ **零触发**（不弹排序窗、不封印）。</summary>
        public void TestNp44_端到端_其他地区不触发()
        {
            var game = NewGame();
            var (self, _, areaB) = Setup(game);
            var gw = new FirstOptionGateway();
            game.SetInputGateway(gw);

            var changgui = game.CardManager.CreateCardInstance(Probe("np44_changgui2", "伥鬼"), 1);
            game.ZoneManager.MoveToDeckTop(changgui, 1);
            var far = Field(game, Probe("np44_foe4"), 2, areaB);

            game.CardManager.ResolveDeath(far, CardManager.DeathCause.Destroy);
            ResolveStackOnce(game);

            Assert.AreEqual(0, gw.OrderRequests, "其他地区死亡 ⇒ 不该收集到本卡的触发");
            Assert.AreEqual(0, self.SealedCards.Count, "也不该封印任何牌");
        }

        /// <summary>触发排序窗桩（注入网关后实际不走它，仅避免 NRE，与 P3DeathBranchTests 同款）。</summary>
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
    }
}
