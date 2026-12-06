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
    /// 【WM 卡效果·批 J】2026-11-17 —— 对台账里「缺基础件」的 7 条逐条复核后的**解阻塞**部分。
    ///
    /// 复核结论（前三条：旧备注过期，通道其实已具备）：
    ///  · WM010-5「墓地触发：当你赢得隐秘对抗时，你可以将本卡从墓地置于手中」——
    ///    `CardManager.GetAllInstances()` 包含墓地，`ScopeMatchesZone(Graveyard, …)` 已有分支，
    ///    `MoveToZone{"自身","手牌"}` 已有 ⇒ 原备注「TriggerRegistry 无墓地区分支」是把
    ///    「通用 Scope 分支」误读成「缺分支」。
    ///  · WM041-4「当你打出一张公开角色牌时…」—— **代码早已写好**（`WM041_4_…`，
    ///    `EventCardFilter = "关键字:公开;类别:角色"`），旧备注「过滤器无关键词维度」是批G 之前的旧状态
    ///    （`DeckSearchFilter` 的 `关键字:` 段判 `HasKeyword ∪ HasInherentKeyword`，
    ///     而「公开」走的是 `ContinuousGrants` ⇒ `HasInherentKeyword` 恒可判，与卡在哪个区无关）。
    ///  · WM069-1「若你赢得本次隐秘对抗，将本卡封印在目标角色上」——
    ///    展示牌回底后由 `OnSecretDuelEnded` 收集，`WinnerIsSelf` 读取本次胜者。
    ///
    /// 其余四条仍缺（本批**不写近似实现**，缺口登记在 `原语需求-WM.md` §十七）：
    ///  WM017-2（图形计数缺"本效果选定的来源角色"主体）、WM025-3／WM032-1（`PlaceToken` 无集合落点）、
    ///  WM046-4 的取值半边（触发点已通：`AdvancePlan` 走 `CardManager.AddCounter` 会广播 `OnMarkerPlaced`）。
    /// </summary>
    public class WMCardBatchJTests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/WM/";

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

        private static List<StackEffectInstance> Collect(GameInitializer g, CardInstance self, GameEvent evt, TriggerContext ctx)
        {
            var bus = new GameEventBus();
            var found = new List<StackEffectInstance>();
            var registry = new TriggerRegistry(bus)
            {
                EffectEngineRef = g.EffectEngine,
                GetAllInstances = () => new List<CardInstance> { self },
                RunTriggerPhase = list => found.AddRange(list),
            };
            bus.Emit(evt, ctx);
            return found;
        }

        private static int CountCollected(GameInitializer g, CardInstance self, string effectId, GameEvent evt, TriggerContext ctx)
            => Collect(g, self, evt, ctx).WithEffectId(effectId).Count;

        // ==================== WM010-5 墓地触发＝赢隐抗回手 ====================

        [Scenario("SCN-WM010-WIRING-8494F8AB23")]
        public void TestWM010_墓地触发声明()
        {
            var e = Find(Load("WM010_jihuasaergongzhidi"), "WM010_5_GraveyardReturnOnDuelWon");
            Assert.IsNotNull(e, "WM010-5 必须存在（墓地触发要独立成条）");
            Assert.AreEqual(EffectTiming.OnSecretDuelWon, e.Timing, "「当你赢得隐秘对抗时」＝OnSecretDuelWon（平手不广播）");
            Assert.AreEqual(ZoneScope.Graveyard, e.Scope, "墓地生效效果必须显式声明 Scope=Graveyard");
            Assert.AreEqual("WinnerIsSelf", e.Condition.Predicate, "「**你**赢得」＝本卡控制者即胜者");
            Assert.IsFalse(e.Forced, "卡文「你可以」⇒ 可选");
            Assert.AreEqual(ActionVerb.MoveToZone, e.Actions[0].Verb, "从墓地取回＝MoveToZone");
            Assert.AreEqual("自身", e.Actions[0].Args[0], "对象是效果来源自身（不是选出来的卡）");
            Assert.AreEqual("手牌", e.Actions[0].Args[1], "去向＝手牌");
        }

        public void TestWM010_只有在墓地且本方获胜才收集()
        {
            var g = JzWmFixture.Game();
            var card = g.CardManager.CreateCardInstance(Load("WM010_jihuasaergongzhidi"), 1);
            g.ZoneManager.MoveToGraveyard(card, 1);
            const string id = "WM010_5_GraveyardReturnOnDuelWon";

            Assert.AreEqual(1, CountCollected(g, card, id, GameEvent.OnSecretDuelWon,
                new TriggerContext { TriggeringPlayerId = 1 }), "在墓地 ＋ 本方获胜 ⇒ 收集");

            Assert.AreEqual(0, CountCollected(g, card, id, GameEvent.OnSecretDuelWon,
                new TriggerContext { TriggeringPlayerId = 2 }), "对手获胜 ⇒ 不收集（WinnerIsSelf）");

            g.ZoneManager.MoveToHand(card, 1);
            Assert.AreEqual(0, CountCollected(g, card, id, GameEvent.OnSecretDuelWon,
                new TriggerContext { TriggeringPlayerId = 1 }),
                "已回手 ⇒ 生效区（墓地）不匹配，不再收集");
        }

        // ==================== WM041-4 公开角色牌打出（代码早已存在，本批验证） ====================

        public void TestWM041_公开角色牌触发声明与筛选可用()
        {
            var tmpl = Load("WM041_aerfaxiansheng");
            var e = Find(tmpl, "WM041_4_ExposedOnPublicCharacterPlay");
            Assert.IsNotNull(e, "WM041-4 必须存在（批G 前就已写好，台账 ⛔ 属过期）");
            Assert.AreEqual(EffectTiming.OnCardPlayed, e.Timing, "「当你打出…时」＝OnCardPlayed");
            Assert.AreEqual("本方", e.EventCardRelation, "「**你**打出」＝本方");
            Assert.AreEqual("类别:角色", e.EventCardFilter);
            Assert.IsTrue(e.EventCardMustBePublic, "事件检查当前公开");

            var g = JzWmFixture.Game();
            // 正例：WM001 装载了「公开」（ContinuousGrants 授予，手牌期声明）
            var pub = g.CardManager.CreateCardInstance(Load("WM001_cuxinxuesheng"), 1);
            Assert.IsTrue(TemplateHasKeyword(pub, "公开"), "WM001 模板层应有「公开」授予");
            Assert.IsTrue(pub.HasPublicKeyword && DeckSearchFilter.Matches(e.EventCardFilter, pub));

            // 负例：WM011 是角色但没装载「公开」
            var plain = g.CardManager.CreateCardInstance(Load("WM011_yataiqutouzibuzhuguan"), 1);
            Assert.IsFalse(plain.HasPublicKeyword && DeckSearchFilter.Matches(e.EventCardFilter, plain),
                "非公开的角色牌 ⇒ 不命中（不能退化成『只要是角色就触发』）");
        }

        private static bool TemplateHasKeyword(CardInstance card, string keyword)
        {
            if (card?.PlayerTemplate?.EffectDataList == null) return false;
            foreach (var e in card.PlayerTemplate.EffectDataList)
            {
                if (e?.ContinuousGrants == null) continue;
                foreach (var grant in e.ContinuousGrants)
                    if (grant != null && grant.Kind == "Keyword" && grant.Value == keyword) return true;
            }
            return false;
        }

        // ==================== WM069 蠕动的灾祸 ====================

        public void TestWM069_灵体关键字与赢得后封印自身()
        {
            var tmpl = Load("WM069_rudongdezaihuo");
            Assert.AreEqual(1, tmpl.SecretValue, "「隐秘：+1」是卡数据");

            bool hasSpirit = false;
            foreach (var e in tmpl.EffectDataList)
            {
                if (e?.ContinuousGrants == null) continue;
                foreach (var grant in e.ContinuousGrants)
                    if (grant != null && grant.Kind == "Keyword" && grant.Value == "灵体") hasSpirit = true;
            }
            Assert.IsTrue(hasSpirit, "「灵体」必须由脚本装载（KeywordEffects 无 Spirit 辅助，直接授 Keyword）");

            var e1 = Find(tmpl, "WM069_1_SealSelfOnDuelWon");
            Assert.IsNotNull(e1, "隐秘后续句要独立成条");
            Assert.AreEqual(EffectTiming.OnSecretDuelEnded, e1.Timing, "隐秘段走展示牌归位后的收集通道");
            Assert.AreEqual("WinnerIsSelf", e1.Condition.Predicate, "本次获胜方可判");
            Assert.IsFalse(e1.Forced, "隐秘段可以放弃");
            Assert.IsTrue(e1.RequireSourceVersionUnchanged, "封印锁定归位后的原展示实例");
            Assert.AreEqual(TargetKind.Character, e1.Target.Kind, "目标＝角色");
            Assert.IsTrue(e1.Target.NeedsSelection, "要选一个角色");
            Assert.AreEqual(ActionVerb.Seal, e1.Actions[0].Verb, "动作＝封印");
            Assert.AreEqual("自身", e1.Actions[0].Args[0], "被封印者＝本卡自身");
            Assert.AreEqual("目标", e1.Actions[0].Args[1], "宿主＝目标角色（JC100 同款形态）");
        }

        [Scenario("SCN-WM069-WIRING-BF2151D990")]
        [Scenario("SCN-WM069-BOUNDARY-BF2151D990")]
        public void TestWM069_只有参与者且本方获胜才收集()
        {
            var g = JzWmFixture.Game();
            var card = g.CardManager.CreateCardInstance(Load("WM069_rudongdezaihuo"), 1);
            g.ZoneManager.MoveToDeckTop(card, 1, toTop: false);
            var shown = new List<CardInstance> { card };
            const string id = "WM069_1_SealSelfOnDuelWon";

            Assert.AreEqual(1, CountCollected(g, card, id, GameEvent.OnSecretDuelEnded,
                new TriggerContext { TriggeringPlayerId = 1, SecretDuelShown = shown }),
                "本卡是已归位的展示牌 ＋ 本方获胜 ⇒ 收集");

            Assert.AreEqual(0, CountCollected(g, card, id, GameEvent.OnSecretDuelEnded,
                new TriggerContext { TriggeringPlayerId = 2, SecretDuelShown = shown }),
                "本方落败 ⇒ 不收集（WinnerIsSelf）");

            Assert.AreEqual(0, CountCollected(g, card, id, GameEvent.OnSecretDuelEnded,
                new TriggerContext { TriggeringPlayerId = 1, SecretDuelShown = new List<CardInstance>() }),
                "没有参与本次对抗 ⇒ 不收集（「本次」由参与者列表锁定）");
            Assert.AreEqual(0, CountCollected(g, card, id, GameEvent.OnSecretDuelWon,
                new TriggerContext { TriggeringPlayerId = 1, SecretDuelShown = shown }),
                "独立的获胜广播不收集隐秘段");
        }
    }
}
