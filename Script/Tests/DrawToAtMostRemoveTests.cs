using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【抓至 / 至多移除·2026-11-10】两条"看起来像已有动词、其实是另一回事"的原语。
    ///
    /// ① `ActionVerb.DrawTo`（抓牌**直到**手牌 N 张）——卡文的 N 是"手牌总数"，不是"还要抓几张"。
    ///    用 `Draw` 顶替会变成"不管手上已有几张都再抓 N 张"：**数字全错，且不报任何错**。
    /// ② `RemoveCounter` 的「**至多** N 个」——与既有的「**至少** N 个」是**相反的容量语义**：
    ///    「至少」是费用下限（不足 ⇒ 整段动作无效，fail-closed）；「至多」是容量上限（能移多少移多少，0 个也合法）。
    ///    两者用同一个动词、同一个参数位，唯一的区分就是 `Args` 里那个 `"至多"`。
    ///    写错方向的后果不对称：把"至多"写成"至少"⇒ 目标只有 1 个标志时玩家**什么也移不掉**（效果静默失效）；
    ///    把"至少"写成"至多"⇒ 费用型卡**付不出也能发动**（规则被绕过）。
    ///
    /// 每条断言都钉一个具体失败模式，另配两条负例（见各用例注释的「负例」标记）。
    /// </summary>
    public class DrawToAtMostRemoveTests : TestRunner
    {
        private const string Marker = "推进标志";

        // ==================== 装配 ====================

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261110 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(2);
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            game.TurnManager.PriorityPlayerId = 1;
            return game;
        }

        private static string FirstArea(GameInitializer game)
            => game.AreaManager.GetOrderedAreaUids()[0];

        private static CardInstance Probe(GameInitializer game, int owner, string uid)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid,
                CardName = "探针_" + uid,
                Cost = 0,
                CategoryFlag = CardCategory.Character,
                Defense = 1,
            };
            tmpl._effectsInjected = true;      // 阻止 EnsureEffects 清空手写效果
            var inst = game.CardManager.CreateCardInstance(tmpl, owner);
            game.ZoneManager.MoveToArea(inst, FirstArea(game), owner);
            return inst;
        }

        /// <summary>把单个动作包成一条可结算的 EffectData（Timing 只取一个合法值，本层不读它）。</summary>
        private static EffectData OneAction(string id, EffectAction action)
        {
            var arr = new Array<EffectAction> { action };
            return new EffectData
            {
                EffectId = id,
                Timing = EffectTiming.CouncilActivated,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = arr,
            };
        }

        private static int HandCount(GameInitializer game, int playerId)
            => game.ZoneManager.GetZoneCards(CardZone.Hand, playerId)?.Count ?? 0;

        private static int Counters(CardInstance card)
            => card.Counters != null && card.Counters.TryGetValue(Marker, out int v) ? v : 0;

        // ==================== ① DrawTo ====================

        /// <summary>「抓至 N 张」补的是**差额**，不是固定张数。</summary>
        public void TestDrawTo_补到目标手牌数()
        {
            var game = NewGame();
            var src = Probe(game, 1, "DT_A");
            int before = HandCount(game, 1);
            int target = before + 3;

            game.EffectEngine.ResolveEffect(OneAction("dt_a", new EffectAction
            {
                Verb = ActionVerb.DrawTo,
                Args = new Array<string> { target.ToString(), "自己" },
            }), src, null);

            Assert.AreEqual(target, HandCount(game, 1),
                $"抓至 {target} 张：手牌应从 {before} 补到 {target}（补的是差额，不是固定抓 {target} 张）");
        }

        /// <summary>
        /// 【负例·方向】手牌已经超过目标 ⇒ **一张都不抓**，且**不是**"动作无效"。
        /// 拆掉 `need &lt;= 0` 的守卫（改成"总是抓 N 张"）会让这条红在"手牌反而变多"。
        /// </summary>
        public void TestDrawTo_负例_手牌已够时一张不抓()
        {
            var game = NewGame();
            var src = Probe(game, 1, "DT_B");
            int before = HandCount(game, 1);
            Assert.IsTrue(before >= 2, $"用例前提：开局手牌至少 2 张（实际 {before}）");

            game.EffectEngine.ResolveEffect(OneAction("dt_b", new EffectAction
            {
                Verb = ActionVerb.DrawTo,
                Args = new Array<string> { (before - 2).ToString(), "自己" },
            }), src, null);

            Assert.AreEqual(before, HandCount(game, 1),
                "手牌已超过目标张数 ⇒ 一张不抓（既不能变少，也不能按「固定抓 N 张」再多出来）");
        }

        /// <summary>目标张数非法 ⇒ 动作无效、手牌不动（不许猜成 0 或 1）。</summary>
        public void TestDrawTo_目标张数非法时不抓()
        {
            var game = NewGame();
            var src = Probe(game, 1, "DT_C");
            int before = HandCount(game, 1);

            game.EffectEngine.ResolveEffect(OneAction("dt_c", new EffectAction
            {
                Verb = ActionVerb.DrawTo,
                Args = new Array<string> { "abc", "自己" },
            }), src, null);

            Assert.AreEqual(before, HandCount(game, 1), "目标张数非法 ⇒ 不抓，手牌数不变");
        }

        // ==================== ② 「至多 N」移除 ====================

        /// <summary>至多 2 个、实际有 5 个 ⇒ 正好移除 2 个，剩 3。</summary>
        public void TestAtMost_有足够时按上限移除()
        {
            var game = NewGame();
            var host = Probe(game, 1, "AT_A");
            game.CardManager.AddCounter(host, Marker, 5);
            Assert.AreEqual(5, Counters(host), "用例前提：5 个标志");

            game.EffectEngine.ResolveEffect(OneAction("at_a", new EffectAction
            {
                Verb = ActionVerb.RemoveCounter,
                Args = new Array<string> { Marker, "2", "自身", "至多" },
            }), host, null);

            Assert.AreEqual(3, Counters(host), "「至多 2 个」且有 5 个 ⇒ 移除 2 剩 3（按上限，不是移光）");
        }

        /// <summary>
        /// 【负例·核心】只有 1 个、「至多 2 个」⇒ **移光 1 个**（剩 0）。
        ///
        /// 这条是「至多」与「至少」的分界线：若 `"至多"` 没被识别（退化成"至少"语义），
        /// `have(1) &lt; need(2)` ⇒ 整段动作无效 ⇒ 剩 1 ⇒ **本用例红**。
        /// </summary>
        public void TestAtMost_不足时移光而不是动作无效()
        {
            var game = NewGame();
            var host = Probe(game, 1, "AT_B");
            game.CardManager.AddCounter(host, Marker, 1);
            Assert.AreEqual(1, Counters(host), "用例前提：1 个标志");

            game.EffectEngine.ResolveEffect(OneAction("at_b", new EffectAction
            {
                Verb = ActionVerb.RemoveCounter,
                Args = new Array<string> { Marker, "2", "自身", "至多" },
            }), host, null);

            Assert.AreEqual(0, Counters(host),
                "「至多 2 个」而只有 1 个 ⇒ 移光（不是「不足就整段无效」）");
        }

        /// <summary>
        /// 【负例·反向】**不写** `"至多"` 时，「移除 2 个」仍是费用型「至少」语义：
        /// 只有 1 个 ⇒ 一个都不移（保持 1），防止把旧语义一起改掉。
        /// </summary>
        public void TestAtMost_负例_不写至多仍是至少语义()
        {
            var game = NewGame();
            var host = Probe(game, 1, "AT_C");
            game.CardManager.AddCounter(host, Marker, 1);

            game.EffectEngine.ResolveEffect(OneAction("at_c", new EffectAction
            {
                Verb = ActionVerb.RemoveCounter,
                Args = new Array<string> { Marker, "2", "自身" },   // 没有 "至多"
            }), host, null);

            Assert.AreEqual(1, Counters(host),
                "缺省（不写「至多」）必须保持旧的「至少」语义：不足 ⇒ 一个都不移");
        }

        /// <summary>「至多」且一个都没有 ⇒ 合法完成（移除 0），不是动作无效（后续「然后」段不得被截断）。</summary>
        public void TestAtMost_零个也算合法结果()
        {
            var game = NewGame();
            var host = Probe(game, 1, "AT_D");
            Assert.AreEqual(0, Counters(host), "用例前提：没有标志");

            game.EffectEngine.ResolveEffect(OneAction("at_d", new EffectAction
            {
                Verb = ActionVerb.RemoveCounter,
                Args = new Array<string> { Marker, "2", "自身", "至多" },
            }), host, null);

            Assert.AreEqual(0, Counters(host), "「至多」语义下 0 个是合法结果（不崩、不改动）");
        }
    }
}
