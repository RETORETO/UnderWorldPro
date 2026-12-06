using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【WM 对局反馈·D4】WM024「阿剌穆特杀手」现身袭击的两件事：
    ///
    /// ① **S05·X 取值时点**。用户裁定：现身触发是**一个完整效果**——先按**触发那一刻**的 X 打这一下，
    ///    再看这一下有没有打死声望角色。旧实现收集期只为"X=0 不收集"求值一次然后丢弃，结算期再算一遍
    ///    ⇒ 响应窗口里「对手把【暴露】从 2 降到 0」会让整次袭击变成"不发动"（玩家看到"袭击消失了"）；
    ///    反向增加暴露则会凭空多打。
    ///    修法：`TriggerRegistry` 收集时把求得的 X 锁进 `StackEffectInstance.EventAmount`
    ///    （袭击不使用"事件携带数量"这个通道），`EffectEngine.EvaluateDynamicValue` 见到 `IsStrike`
    ///    且已有锁定值就直接用，不再重算。费用减免仍读**付费时**的暴露，与本条无关。
    ///
    /// ② **致死归因**。「若有声望角色因此效果死亡，抓一张牌」是同一次袭击的**附加结果**
    ///    （`EffectAction.RequirePredicate="本次袭击致死了声望角色"`），不是独立 `OnCardDied` 触发
    ///    ——写成触发会多给玩家一次排序选择权。归因必须绑定**本次袭击的来源**：同一归因窗口内
    ///    其它来源造成的同步死亡不能被算进来。
    /// </summary>
    public class WmFeedbackD4Tests : TestRunner
    {
        private const string KillerUid = "WM024_alamuteshashou";
        private const string IndiraUid = "WM048_lindongzhifengyingdila";

        private static CardInstance PlaceKiller(GameInitializer game, out CardInstance victim)
        {
            var killer = JzWmFixture.Field(game, JzWmFixture.Load("WM", KillerUid), 1, 0);
            killer.SetCovert(true);
            var t = JzWmFixture.Probe("s05_victim", "罪犯");
            t.Defense = 5;
            victim = JzWmFixture.Field(game, t, 2, 0);
            return killer;
        }

        /// <summary>
        /// 「袭击X」的目标选择走触发取目标窗（`TargetSpec.CanTargetSelf=true` ＋ 同地区），
        /// 默认桩取**第一个候选**＝杀手自己（自伤 2 点直接死）。这里把首选目标钉到受害者，
        /// 其余照旧全真实：收集 → 入栈 → 响应 → 结算。
        /// </summary>
        private static void PreferTarget(GameInitializer game, CardInstance victim)
        {
            RecordingTriggerView.LastGame = game;
            game.TurnManager.SetTriggerView(new RecordingTriggerView { PreferredUid = victim.UID });
        }

        /// <summary>
        /// ① 收集时 X=2，响应期把敌方【暴露】降到 0 ⇒ 本次袭击仍按 X=2。
        /// 这是玩家反馈的那一侧：旧实现在结算期重算成 X=0 ⇒ 整次袭击"消失"。
        /// </summary>
        [Scenario("SCN-WM-S05-STRIKE-X-LOCKED-LOWER")]
        public void TestS05_响应期暴露降到零不影响本次袭击()
        {
            var game = JzWmFixture.Game();
            BtFixture.Action(game);
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 2, CouncilMarks.Exposed, 2);
            var killer = PlaceKiller(game, out var victim);
            PreferTarget(game, victim);
            Assert.AreEqual(2, CouncilMarks.CountFor(game.ZoneManager, 2, CouncilMarks.Exposed),
                "前置：敌方秘社 2 个【暴露】⇒ 收集时 X=2");

            Assert.IsTrue(game.CardManager.RevealCard(killer), "现身应成功");
            Assert.IsTrue(game.StackManager.Entries.Any(e => e.SourceCardUid == killer.UID),
                "★现身触发必须已经入栈（收集完成、还没结算）");
            Assert.AreEqual(2, game.StackManager.Entries.First(e => e.SourceCardUid == killer.UID).EventAmount,
                "★收集时把 X 锁进条目的 `EventAmount`（袭击不使用『事件数量』这个通道）");

            // 响应期：敌方把两个【暴露】全撤掉
            Assert.AreEqual(2, CouncilMarks.Remove(game.ZoneManager, game.CardManager, 2,
                CouncilMarks.Exposed, 2), "前置：暴露确实清空");
            Assert.AreEqual(0, CouncilMarks.CountFor(game.ZoneManager, 2, CouncilMarks.Exposed));

            JzWmFixture.Settle(game);
            Assert.AreEqual(2, victim.Damage,
                "★X 在收集时锁定 ⇒ 响应期把暴露降到 0，本次袭击仍按 X=2 造成 2 点伤害"
                + "（旧实现会重算成 X=0 ⇒ 整次袭击不发动）");
        }

        /// <summary>
        /// ② 收集时 X=1，响应期把敌方【暴露】加到 3 ⇒ 本次袭击仍按 X=1（不追加伤害）。
        /// 反向那一侧：重算会让玩家凭空多点 2 点伤害。
        /// </summary>
        [Scenario("SCN-WM-S05-STRIKE-X-LOCKED-RAISE")]
        public void TestS05_响应期暴露增加不追加伤害()
        {
            var game = JzWmFixture.Game();
            BtFixture.Action(game);
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 2, CouncilMarks.Exposed, 1);
            var killer = PlaceKiller(game, out var victim);
            PreferTarget(game, victim);
            Assert.AreEqual(1, CouncilMarks.CountFor(game.ZoneManager, 2, CouncilMarks.Exposed));

            Assert.IsTrue(game.CardManager.RevealCard(killer));
            Assert.IsTrue(game.StackManager.Entries.Any(e => e.SourceCardUid == killer.UID));

            CouncilMarks.Add(game.ZoneManager, game.CardManager, 2, CouncilMarks.Exposed, 2);
            Assert.AreEqual(3, CouncilMarks.CountFor(game.ZoneManager, 2, CouncilMarks.Exposed),
                "响应期暴露 1 → 3");

            JzWmFixture.Settle(game);
            Assert.AreEqual(1, victim.Damage,
                "★不追加伤害：本次袭击仍按收集时锁定的 X=1（旧实现会改成 3）");
        }

        /// <summary>
        /// 零值起始不收集：敌方没有【暴露】时，袭击连"排序窗条目"都不该出现（X=0 不算发动）。
        /// 这条守住"锁定"不能把 X=0 也锁进去当成一次合法袭击。
        /// </summary>
        [Scenario("SCN-WM-S05-ZERO-X-NOT-COLLECTED")]
        public void TestS05_无暴露时袭击不收集()
        {
            var game = JzWmFixture.Game();
            BtFixture.Action(game);
            var killer = PlaceKiller(game, out var victim);
            // 敌方秘社没有【暴露】⇒ 收集时 X=0 ⇒ 不收集
            Assert.AreEqual(0, CouncilMarks.CountFor(game.ZoneManager, 2, CouncilMarks.Exposed));

            int stackBefore = game.StackManager.Entries.Count;
            Assert.IsTrue(game.CardManager.RevealCard(killer), "现身本身应成功（只是袭击不发动）");
            Assert.AreEqual(stackBefore, game.StackManager.Entries.Count,
                "★X=0 ⇒ 袭击不收集（排序窗/堆叠里都不该出现这一条）");

            JzWmFixture.Settle(game);
            Assert.AreEqual(0, victim.Damage, "★没有袭击 ⇒ 目标不受伤害");
        }

        // ==================== ② 致死归因与抓牌 ====================

        /// <summary>
        /// WM024 袭击的完整布置：P2 秘社 2 个【暴露】⇒ X=2；受害者＝**真实 WM048**（防御 1）。
        ///
        /// 为什么有声望的 WM048 挂在 **P1 本方**：它的【声望】是**条件授予**
        /// （`PrereqKind.CouncilMark` / 本方秘社有【隐秘】），而【隐秘】与【暴露】在同一秘社上
        /// **等量抵消**（规则书 12.3）⇒ 不可能让 P2 同时持有 2 暴露（供 X）和隐秘（供声望）。
        /// 卡文 FAQ 明确「仅能选择同一地区的**敌方／友方**角色目标」，打己方角色合法。
        /// </summary>
        private static (CardInstance killer, CardInstance victim) ArmStrike(
            GameInitializer game, bool withSecret)
        {
            BtFixture.Action(game);
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 2, CouncilMarks.Exposed, 2);
            if (withSecret)
                CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 1);
            var killer = JzWmFixture.Field(game, JzWmFixture.Load("WM", KillerUid), 1, 0);
            killer.SetCovert(true);
            var victim = JzWmFixture.Field(game, JzWmFixture.Load("WM", IndiraUid), 1, 0);
            PreferTarget(game, victim);
            return (killer, victim);
        }

        private static int HandCount(GameInitializer game, int pid)
            => game.ZoneManager.GetZoneCards(CardZone.Hand, pid).Count;

        /// <summary>
        /// 真实现身 → 致死**有声望**的 WM048 ⇒ 抓一张，且**只抓一张**（同一条目只兑现一次）。
        /// 同时钉住"排序窗/堆叠条目卡文是完整的"（含抓牌后段）。
        /// </summary>
        [Scenario("SCN-WM-S05-KILL-RENOWN-DRAWS-ONCE")]
        public void TestS05_袭击致死真实声望角色只抓一张()
        {
            var game = JzWmFixture.Game();
            var (killer, victim) = ArmStrike(game, withSecret: true);
            Assert.IsTrue(victim.HasActiveKeyword("声望"),
                "前置：真实 WM048 在本方秘社有【隐秘】时具有【声望】（条件授予，不是印刷词条）");
            int hand = HandCount(game, 1);

            Assert.IsTrue(game.CardManager.RevealCard(killer), "真实现身应成功");
            var entry = game.StackManager.Entries.FirstOrDefault(e => e.SourceCardUid == killer.UID);
            Assert.IsNotNull(entry, "现身触发必须入栈");
            // 排序窗与堆叠区共用 `EffectDisplayText.CardText`（两个窗口的卡文口径唯一真源）
            string shown = EffectDisplayText.CardText(entry.EffectDataEffect, entry.ModeIndex,
                entry.StackEffect?.Source);
            Assert.IsTrue((shown ?? "").Contains("抓一张牌"),
                "★排序窗/堆叠条目必须显示**完整**卡文（含抓牌后段），实际：" + shown);

            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Graveyard, victim.CurrentZone, "防御 1 吃 X=2 ⇒ 致死");
            Assert.AreEqual(hand + 1, HandCount(game, 1),
                "★致死声望角色 ⇒ 抓一张牌；+1 而不是 +2（同一条目只兑现一次）");
        }

        /// <summary>
        /// 真实 WM048 在**没有**【隐秘】时没有【声望】⇒ 被打死也不抓牌。
        /// 这条守住"死的是有声望的角色"这个条件，别退化成"打死人就抓"。
        /// </summary>
        [Scenario("SCN-WM-S05-KILL-NO-RENOWN-NO-DRAW")]
        public void TestS05_无隐秘的真实WM048被致死不抓牌()
        {
            var game = JzWmFixture.Game();
            var (killer, victim) = ArmStrike(game, withSecret: false);
            Assert.IsFalse(victim.HasActiveKeyword("声望"),
                "前置：本方秘社没有【隐秘】⇒ 这张真实卡没有【声望】");
            int hand = HandCount(game, 1);

            Assert.IsTrue(game.CardManager.RevealCard(killer));
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Graveyard, victim.CurrentZone, "前置：确实被打死了");
            Assert.AreEqual(hand, HandCount(game, 1), "★死的是**没有**声望的角色 ⇒ 不抓牌");
        }

        /// <summary>
        /// 「若**有声望角色因此**死亡」的两个反例：
        /// ① 有声望但没打死（防御 5 只吃 2 点）；② 真 WM048 有声望、伤害被防止（根本没死）。
        /// </summary>
        [Scenario("SCN-WM-S05-NO-LETHAL-NO-DRAW")]
        public void TestS05_未致死与伤害被防止都不抓牌()
        {
            // ① 有声望，但 2 点伤害没打死
            {
                var game = JzWmFixture.Game();
                BtFixture.Action(game);
                CouncilMarks.Add(game.ZoneManager, game.CardManager, 2, CouncilMarks.Exposed, 2);
                var killer = JzWmFixture.Field(game, JzWmFixture.Load("WM", KillerUid), 1, 0);
                killer.SetCovert(true);
                var tankT = JzWmFixture.Probe("s05_renown_tank", "罪犯");
                tankT.Defense = 5;
                tankT.EffectDataList.Add(KeywordEffects.RenownKeyword());
                var tank = JzWmFixture.Field(game, tankT, 1, 0);
                Assert.IsTrue(tank.HasActiveKeyword("声望"), "前置：这是声望角色");
                PreferTarget(game, tank);
                int hand = HandCount(game, 1);

                Assert.IsTrue(game.CardManager.RevealCard(killer));
                JzWmFixture.Settle(game);
                Assert.AreEqual(2, tank.Damage, "前置：X=2 的伤害确实落地");
                Assert.AreEqual(CardZone.AreaZone, tank.CurrentZone, "前置：没致死");
                Assert.AreEqual(hand, HandCount(game, 1), "★没致死 ⇒ 不抓牌");
            }

            // ② 真实 WM048 有声望，但伤害被防止（伤害没落地 ⇒ 没有死亡）
            {
                var game = JzWmFixture.Game();
                var (killer, victim) = ArmStrike(game, withSecret: true);
                game.CardManager.DamagePreventer = (c, _, _) => ReferenceEquals(c, victim);
                int hand = HandCount(game, 1);

                Assert.IsTrue(game.CardManager.RevealCard(killer));
                JzWmFixture.Settle(game);
                Assert.AreEqual(CardZone.AreaZone, victim.CurrentZone, "前置：伤害被防止 ⇒ 不死亡");
                Assert.AreEqual(0, victim.Damage, "前置：伤害没落地");
                Assert.AreEqual(hand, HandCount(game, 1), "★伤害被防止 ⇒ 不抓牌");
            }
        }

        /// <summary>
        /// 「因**此效果**死亡」必须绑定**本次袭击的来源**：归因窗口开在 `DealDamage` 动作执行期，
        /// 窗口内**别的来源**打死的声望角色不能被算成本次袭击的结果。
        /// </summary>
        [Scenario("SCN-WM-S05-OTHER-SOURCE-DEATH-NOT-ATTRIBUTED")]
        public void TestS05_同窗口其它来源致死不算本次袭击()
        {
            var game = JzWmFixture.Game();
            BtFixture.Action(game);
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 2, CouncilMarks.Exposed, 2);
            var killer = JzWmFixture.Field(game, JzWmFixture.Load("WM", KillerUid), 1, 0);
            killer.SetCovert(true);

            var tankT = JzWmFixture.Probe("s05_tank", "罪犯");
            tankT.Defense = 9;                       // 袭击打不死它
            var tank = JzWmFixture.Field(game, tankT, 2, 0);

            var other = JzWmFixture.Field(game, JzWmFixture.Probe("s05_other_source"), 1, 0);
            var renownT = JzWmFixture.Probe("s05_renown_b", "罪犯");
            renownT.Defense = 1;
            renownT.EffectDataList.Add(KeywordEffects.RenownKeyword());
            var renown = JzWmFixture.Field(game, renownT, 2, 0);
            Assert.IsTrue(renown.HasActiveKeyword("声望"), "前置：另一个来源要打死的是声望角色");
            PreferTarget(game, tank);

            int hand = HandCount(game, 1);
            bool fired = false;
            game.CardManager.DamagePreventer = (c, _, _) =>
            {
                // 在本次袭击的归因窗口内、用**另一个来源**打死一个声望角色（不是防止伤害）
                if (!ReferenceEquals(c, tank) || fired) return false;
                fired = true;
                game.CardManager.DealDamageFrom(other, renown, 9, fromStrike: false);
                return false;
            };

            Assert.IsTrue(game.CardManager.RevealCard(killer));
            JzWmFixture.Settle(game);
            Assert.IsTrue(fired, "前置：归因窗口内确实发生了另一起致死");
            Assert.AreEqual(CardZone.Graveyard, renown.CurrentZone, "前置：声望角色被**别的来源**打死了");
            Assert.AreEqual(CardZone.AreaZone, tank.CurrentZone, "前置：袭击目标没死");
            Assert.AreEqual(hand, HandCount(game, 1),
                "★不是本次袭击致死 ⇒ 不抓牌（归因必须核对致死来源，不能只看『窗口内有声望角色死了』）");
        }

        /// <summary>
        /// 响应期把来源的**控制者**换掉 ⇒ 抓牌仍归**入栈时**的控制者。
        ///
        /// 口径来源：`TurnManager.ResolveStackTop` 把 `sourceControllerAtTrigger = TriggerChooserSeat(entry.StackEffect)`
        /// （＝收集时记下的 `ControllerId`）下发给 `EffectEngine`，`EffectController` 优先读它而不是实时
        /// `source.ControllerId`（JZ016 的口径：卡进墓地还会把控制者复位成拥有者）。
        /// 卡文的"你"＝触发那一刻的效果控制者，不是结算时碰巧控着这张牌的人。
        /// </summary>
        [Scenario("SCN-WM-S05-CONTROLLER-CHANGE-KEEPS-DRAWER")]
        public void TestS05_响应期来源控制者变化不影响抓牌者()
        {
            var game = JzWmFixture.Game();
            var (killer, victim) = ArmStrike(game, withSecret: true);
            int hand1 = HandCount(game, 1);
            int hand2 = HandCount(game, 2);

            Assert.IsTrue(game.CardManager.RevealCard(killer));
            Assert.IsTrue(game.StackManager.Entries.Any(e => e.SourceCardUid == killer.UID), "前置：已入栈");

            // 响应期：来源被对手夺控
            killer.ControllerId = 2;
            JzWmFixture.Settle(game);

            Assert.AreEqual(CardZone.Graveyard, victim.CurrentZone, "前置：声望角色因本次袭击死亡");
            Assert.AreEqual(hand1 + 1, HandCount(game, 1),
                "★抓牌归**触发时**的效果控制者（P1）");
            Assert.AreEqual(hand2, HandCount(game, 2),
                "★夺控发生在响应期 ⇒ 不改变这次抓牌的归属（P2 不抓）");
        }
    }
}
