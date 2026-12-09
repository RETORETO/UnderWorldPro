using System.Linq;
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
    /// 【NP65·2026-11-28】**「成为目标」时机**（`EffectTiming.OnBecomeTarget`）的行为门禁。
    ///
    /// 这个时机解的是同一根因下的三张卡：CQ007-2／CQ022-2 只缺时机，WM058-1 另需征收窗
    /// （见《WM卡文十问修复实施回执》§十二）。
    ///
    /// 被测的核心语义（每条都能独立退化成红）：
    ///  · 事件**主体**（被指定的那张卡）与事件**卡**（指定它的那张牌）是**两个**判定对象 ——
    ///    CQ007 的「本方吸血鬼或法师角色」判前者、「敌方事务牌」判后者；写反了永远不成立；
    ///  · 逐**卡目标**各广播一次（一次打出指定 A、B 两个目标 ⇒ 两次事件），不是"有牌被打出"就算；
    ///  · 附属要收"受此结附的角色成为目标"走 `EventCardIsAttachHost`，收藏形态（结附秘社）不触发。
    /// </summary>
    public class CqBecomeTargetTests : TestRunner
    {
        private static PlayerCardData ProbeCharacter(string id, int defense = 20, params string[] subs)
        {
            var t = JzWmFixture.Probe(id, subs);
            t.Defense = defense;
            t.Cost = 0;   // 探针角色也可能被**打出**（用例③要打一张非事务牌），缺省 -1 会被判“没有正常费用”
            return t;
        }

        /// <summary>0 费、以「场上角色」为目标的事务卡探针（过得了忠诚/费用门禁，无需组织）。</summary>
        private static PlayerCardData ProbeSorcery(string id, TargetKind kind = TargetKind.Character)
        {
            var t = new PlayerCardData
            {
                UID = id,
                CardName = id,
                Cost = 0,
                CategoryFlag = CardCategory.Sorcery,
                _effectsInjected = true,
            };
            t.TargetRules = new Array<TargetRule> { TargetRule.Make(kind) };
            t.EffectDataList.Add(new EffectData
            {
                EffectId = id + "_cast",
                Timing = EffectTiming.OnSorceryCast,
                Target = new TargetSpec { Kind = kind, NeedsSelection = true },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "0" } },
                },
                Duration = "瞬时",
            });
            return t;
        }

        /// <summary>把「打出权」交给玩家 2（先手是 1 ⇒ 玩家 2 的行动步骤）。</summary>
        private static void GiveActionTo(GameInitializer g, int pid)
        {
            g.TurnManager.FirstPlayerId = 1;
            g.TurnManager.CurrentPhase = pid == 1 ? global::TurnManager.TurnPhase.ActionFirst
                                                 : global::TurnManager.TurnPhase.ActionSecond;
            g.TurnManager.PriorityPlayerId = pid;
        }

        /// <summary>把手牌里的一张事务卡打到 `target` 上（真实 `PlayCard`，走完整门禁与入栈）。</summary>
        private static void PlayAt(GameInitializer g, int pid, PlayerCardData sorcery, CardInstance target)
        {
            var inst = g.CardManager.CreateCardInstance(sorcery, pid);
            g.ZoneManager.MoveToHand(inst, pid);
            GiveActionTo(g, pid);
            Assert.IsTrue(g.PlayerActionService.PlayCard(pid, inst.UID, null, target.UID),
                $"前置：玩家{pid} 应能打出事务牌并指定目标（{sorcery.CardName} → {target.PlayerTemplate?.CardName}）");
            JzWmFixture.Settle(g);
        }

        private static int HandOf(GameInitializer g, int pid)
            => g.ZoneManager.GetZoneCards(CardZone.Hand, pid).Count;

        /// <summary>
        /// CQ007-2 正向：敌方事务牌指定**本方吸血鬼**角色 ⇒ 菲碧抓一张。
        /// 同时钉住"事件主体判角色、事件卡判打出的牌"这一分工。
        /// </summary>
        [Scenario("SCN-CQ007-BECOME-TARGET-ENEMY-SORCERY")]
        public void TestCQ007_本方吸血鬼被敌方事务牌指定抓牌()
        {
            var g = JzWmFixture.Game();
            var feibi = JzWmFixture.Field(g, JzWmFixture.Load("CQ", "CQ007_feibi"), 1);
            JzWmFixture.Settle(g);   // 先结算它的进场触发（放【隐秘】），否则堆叠非空 ⇒ 后续打出被门禁拒
            Assert.IsTrue(feibi.IsExertingEffects, "前置：菲碧在场上生效");

            var vamp = JzWmFixture.Field(g, ProbeCharacter("vamp", 20, "吸血鬼"), 1);
            int handBefore = HandOf(g, 1);

            PlayAt(g, 2, ProbeSorcery("t_enemy_sorcery"), vamp);

            Assert.AreEqual(handBefore + 1, HandOf(g, 1),
                "★ 本方吸血鬼成为**敌方事务牌**的目标 ⇒ 菲碧抓一张");
        }

        /// <summary>
        /// CQ007-2 的三条反向：只有"敌方"或只有"吸血鬼/法师"都不够，必须同时成立。
        /// 每条都用一个独立的探针角色/法术，避免"上一条已经抓过了"混淆结论。
        /// </summary>
        [Scenario("SCN-CQ007-BECOME-TARGET-NEGATIVE")]
        public void TestCQ007_条件缺一不触发()
        {
            // ① 主体不是吸血鬼/法师（普通人类）
            {
                var g = JzWmFixture.Game();
                JzWmFixture.Field(g, JzWmFixture.Load("CQ", "CQ007_feibi"), 1);
                JzWmFixture.Settle(g);
                var plain = JzWmFixture.Field(g, ProbeCharacter("plain", 20, "人类"), 1);
                int before = HandOf(g, 1);
                PlayAt(g, 2, ProbeSorcery("t_s1"), plain);
                Assert.AreEqual(before, HandOf(g, 1), "① 主体不是吸血鬼/法师 ⇒ 不抓");
            }
            // ② 主体是法师、但指定它的是**本方**事务牌
            {
                var g = JzWmFixture.Game();
                JzWmFixture.Field(g, JzWmFixture.Load("CQ", "CQ007_feibi"), 1);
                JzWmFixture.Settle(g);
                var mage = JzWmFixture.Field(g, ProbeCharacter("mage", 20, "法师"), 1);
                int before = HandOf(g, 1);
                PlayAt(g, 1, ProbeSorcery("t_friendly"), mage);
                Assert.AreEqual(before, HandOf(g, 1), "② 本方事务牌指定本方法师 ⇒ 不抓（卡文要求“敌方事务牌”）");
            }
            // ③ 主体与来源都合格，但打出的不是**事务牌**（角色牌指定目标不触发）
            {
                var g = JzWmFixture.Game();
                JzWmFixture.Field(g, JzWmFixture.Load("CQ", "CQ007_feibi"), 1);
                JzWmFixture.Settle(g);
                var vamp = JzWmFixture.Field(g, ProbeCharacter("vamp2", 20, "吸血鬼"), 1);
                int before = HandOf(g, 1);
                var charT = ProbeCharacter("enemy_char", 5, "人类");
                var charInst = g.CardManager.CreateCardInstance(charT, 2);
                g.ZoneManager.MoveToHand(charInst, 2);
                GiveActionTo(g, 2);
                // 角色牌以「地区」为目标进场（不是"指定 vamp 为目标"）⇒ 事件卡的类别也不满足
                Assert.IsTrue(g.PlayerActionService.PlayCard(2, charInst.UID, JzWmFixture.Area(g), null),
                    "前置：敌方角色牌打出到你所在地区");
                JzWmFixture.Settle(g);
                Assert.AreEqual(before, HandOf(g, 1), "③ 非事务牌 ⇒ 不抓（与 vamp 是否在场无关）");
            }
            // ④ 主体是**敌方**吸血鬼（事件卡同样是敌方事务牌）⇒ 唯一不满足的是"主体＝本方"
            {
                var g = JzWmFixture.Game();
                JzWmFixture.Field(g, JzWmFixture.Load("CQ", "CQ007_feibi"), 1);
                JzWmFixture.Settle(g);
                var enemyVamp = JzWmFixture.Field(g, ProbeCharacter("enemy_vamp", 20, "吸血鬼"), 2);
                int before = HandOf(g, 1);
                PlayAt(g, 2, ProbeSorcery("t_enemy_own"), enemyVamp);
                Assert.AreEqual(before, HandOf(g, 1),
                    "④ 目标是**敌方**吸血鬼 ⇒ 不抓（卡文要求“本方”；主体关系与事件卡关系是两个判定）");
            }
        }

        [Scenario("SCN-CQ007-BECOME-TARGET-VAMPIRE-ATTACHMENT")]
        public void TestCQ007_敌方崩塌的时空指定家族传承时不抓牌()
        {
            var game = BtFixture.Game();
            var listener = JzWmFixture.Field(game, JzWmFixture.Load("CQ", "CQ007_feibi"));
            JzWmFixture.Settle(game);
            var heritage = BtFixture.Hand(game, "JC033_jiazuchuancheng");
            var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            GiveActionTo(game, 1);
            Assert.IsTrue(game.TurnManager.PlayCard(1, heritage.UID, targetCardUid: council.UID, freePlay: true),
                "家族传承可打出并指定本方秘社");
            JzWmFixture.Settle(game);
            Assert.AreEqual(council, heritage.AttachedTo);
            Assert.IsTrue(heritage.HasSubCategory("吸血鬼"));

            int handBefore = HandOf(game, 1);
            var collapse = BtFixture.Hand(game, "JC107_bengtadeshikong", 2);
            GiveActionTo(game, 2);
            Assert.IsTrue(game.TurnManager.PlayCard(2, collapse.UID, targetCardUid: heritage.UID, freePlay: true),
                "崩塌的时空可打出并指定敌方家族传承");
            Assert.IsTrue(game.StackManager.Entries.All(entry => entry.SourceCardUid != listener.UID));
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Graveyard, heritage.CurrentZone);
            Assert.AreEqual(handBefore, HandOf(game, 1));
        }

        /// <summary>
        /// CQ022-2：`EventCardIsAttachHost` 必须精确到**本卡的宿主**。
        /// 借阅形态（结附角色）在宿主被指定时抓，指定别的角色不抓。
        /// </summary>
        [Scenario("SCN-CQ022-BECOME-TARGET-HOST")]
        public void TestCQ022_受结附角色成为事务牌目标抓牌()
        {
            var g = BtFixture.Game();
            var host = JzWmFixture.Field(g, ProbeCharacter("host", 20, "罪犯"), 1);
            var other = JzWmFixture.Field(g, ProbeCharacter("other", 20, "罪犯"), 1);

            var book = BtFixture.Hand(g, "CQ022_feilumengdechaoben");
            Assert.IsTrue(g.TurnManager.PlayCard(1, book.UID, targetCardUid: host.UID, modeIndex: 0));
            JzWmFixture.Settle(g);
            Assert.IsTrue(ReferenceEquals(book.AttachedTo, host), "前置：抄本结附在 host 上");
            Assert.AreEqual(CardZone.AttachedZone, book.CurrentZone, "前置：附属在附属区");

            int before = HandOf(g, 1);
            PlayAt(g, 2, ProbeSorcery("t_at_host"), host);
            Assert.AreEqual(before + 1, HandOf(g, 1), "★ 受结附的角色成为事务牌目标 ⇒ 抓一张");

            before = HandOf(g, 1);
            PlayAt(g, 2, ProbeSorcery("t_at_other"), other);
            Assert.AreEqual(before, HandOf(g, 1), "别的角色成为目标 ⇒ 不抓（必须精确到本卡宿主）");

            before = HandOf(g, 1);
            var ownSpell = g.CardManager.CreateCardInstance(ProbeSorcery("t_friendly_host"), 1);
            g.ZoneManager.MoveToHand(ownSpell, 1);
            GiveActionTo(g, 1);
            Assert.IsTrue(g.PlayerActionService.PlayCard(1, ownSpell.UID, null, host.UID));
            Assert.AreEqual(1, g.StackManager.Entries.Count(e => e.SourceCardUid == book.UID));
            Assert.AreEqual(before, HandOf(g, 1), "触发入栈时尚未抓牌");
            g.CardManager.MoveCardToGraveyard(book);
            JzWmFixture.Settle(g);
            Assert.AreEqual(before + 1, HandOf(g, 1), "本方事务也触发，已经入栈的抓牌在抄本离场后照常结算");
        }

        [Scenario("SCN-CQ022-COLLECTION-COUNCIL-TARGET-NO-DRAW")]
        public void TestCQ022_收藏宿主成为事务目标与借阅宿主被附属指定均不抓牌()
        {
            foreach (bool collected in new[] { false, true })
            {
                var g = BtFixture.Game();
                var host = collected ? CouncilMarks.GetCouncil(g.ZoneManager, 1)
                    : JzWmFixture.Field(g, ProbeCharacter("cq022_borrower", 20, "人类"), 1);
                var book = BtFixture.Hand(g, "CQ022_feilumengdechaoben");
                Assert.IsTrue(g.TurnManager.PlayCard(1, book.UID, targetCardUid: host.UID, modeIndex: collected ? 1 : 0));
                JzWmFixture.Settle(g);
                Assert.AreEqual(host, book.AttachedTo);
                int before = HandOf(g, 1);
                if (collected)
                {
                    PlayAt(g, 2, ProbeSorcery("cq022_council_target", TargetKind.Council), host);
                }
                else
                {
                    var attachment = BtFixture.Hand(g, "WM038_xintulaoyin");
                    GiveActionTo(g, 1);
                    Assert.IsTrue(g.PlayerActionService.PlayCard(1, attachment.UID, targetCardUid: host.UID));
                    Assert.IsTrue(g.StackManager.Entries.All(entry => entry.SourceCardUid != book.UID));
                    JzWmFixture.Settle(g);
                    Assert.AreEqual(host, attachment.AttachedTo);
                }
                Assert.AreEqual(before, HandOf(g, 1));
            }
        }

        /// <summary>
        /// 结构面：时机与字段落到声明上（防止"行为绿了但位置写错"）。
        /// </summary>
        public void Test声明_时机与两侧门禁各就各位()
        {
            var cq007 = JzWmFixture.Load("CQ", "CQ007_feibi");
            var e1 = System.Linq.Enumerable.FirstOrDefault(cq007.EffectDataList, e => e.EffectId == "CQ007_2_DrawWhenAllyBecomesEnemySorceryTarget");
            Assert.IsNotNull(e1, "CQ007-2 必须存在");
            Assert.AreEqual(EffectTiming.OnBecomeTarget, e1.Timing, "时机＝成为目标");
            Assert.IsTrue(e1.EventSubjectRequiresFaceUpCharacter);
            Assert.AreEqual("本方", e1.EventSubjectRelation, "主体关系＝本方");
            Assert.AreEqual("子类别:吸血鬼,法师", e1.EventSubjectFilter, "主体筛选＝吸血鬼或法师");
            Assert.AreEqual("敌方", e1.EventCardRelation, "事件卡关系＝敌方");
            Assert.AreEqual("类别:事务", e1.EventCardFilter, "事件卡筛选＝事务牌");

            var cq022 = JzWmFixture.Load("CQ", "CQ022_feilumengdechaoben");
            var e2 = System.Linq.Enumerable.FirstOrDefault(cq022.EffectDataList, e => e.EffectId == "CQ022_2_DrawWhenHostBecomesSorceryTarget");
            Assert.IsNotNull(e2, "CQ022-2 必须存在");
            Assert.AreEqual(EffectTiming.OnBecomeTarget, e2.Timing, "时机＝成为目标");
            Assert.IsTrue(e2.EventCardIsAttachHost, "宿主身份门禁");
            Assert.AreEqual("类别:事务", e2.EventCardFilter, "事件卡筛选＝事务牌");
            Assert.AreEqual("", e2.EventCardRelation, "卡文没说敌方 ⇒ 不限阵营");
        }
    }
}
