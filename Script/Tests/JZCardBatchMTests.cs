using System;
using System.Linq;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;

namespace Script.Tests
{
    internal static class JzBatchMFixture
    {
        internal static PlayerCardData Load(string code)
        {
            string stem = code switch {
                "JZ001" => "furuiyadi", "JZ018" => "dongjiangjun", "JZ028" => "huowateaifuluode",
                "JZ033" => "shirixingmo", "JZ055" => "chuanqiluomu", "JZ063" => "shixiangshou", "JZ067" => "shiyi",
                _ => throw new ArgumentException(code),
            };
            return JzWmFixture.Load("JZ", code + "_" + stem);
        }
        internal static CardInstance Hand(GameInitializer g, PlayerCardData data, int player = 1)
        {
            var card = g.CardManager.CreateCardInstance(data, player);
            g.ZoneManager.MoveToHand(card, player);
            foreach (var req in data.ColorLoyaltyRequirements)
                for (int n = 0; n < req.Amount; n++) JzWmFixture.Asset(g, player, req.Color);
            foreach (var req in data.DomainLoyaltyRequirements)
                for (int n = 0; n < req.Amount; n++) JzWmFixture.Asset(g, player, (CardColor)0, req.Domain);
            g.PlayerManager.GrantTemporaryMana(player, 30);
            g.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            g.TurnManager.PriorityPlayerId = player;
            return card;
        }
        internal static void Council(GameInitializer g, int player, string org)
            => Assert.IsTrue(g.EffectEngine.ReplaceCouncil(player, new CouncilCardData {
                UID = "test-only-" + Guid.NewGuid().ToString("N"), CardName = "测试秘社", Organization = org }), "测试局面替换秘社");
        internal static CardInstance Requirement(GameInitializer g, bool covert = false)
        {
            var t = JzWmFixture.Probe("continuous-legality");
            t.EffectDataList.Add(new EffectData { Timing = EffectTiming.Continuous,
                SacrificeUnlessCouncilOrganization = "凛冬王廷" });
            var card = g.CardManager.CreateCardInstance(t, 1); card.SetCovert(covert);
            g.ZoneManager.MoveToArea(card, JzWmFixture.Area(g), 1);
            return card;
        }
    }

    public class CouncilOrganizationLegalityTests : TestRunner
    {
        public void Test不符组织进场立即规则牺牲而不入堆叠()
        {
            var g = JzWmFixture.Game(); JzBatchMFixture.Council(g, 1, "测试其他组织");
            int deaths = 0; g.CardManager.OnCardDied += _ => deaths++;
            var card = JzBatchMFixture.Requirement(g);
            Assert.AreEqual(CardZone.Graveyard, card.CurrentZone, "直接规则牺牲");
            Assert.AreEqual(1, deaths, "仍产生死亡事件，且不重入重复死亡");
            Assert.IsTrue(g.StackManager.IsEmpty, "没有可被响应的牺牲效果条目");
        }
        public void Test秘社改变立即重查而非等准备步骤()
        {
            var g = JzWmFixture.Game(); JzBatchMFixture.Council(g, 1, "凛冬王廷");
            var card = JzBatchMFixture.Requirement(g);
            Assert.AreEqual(CardZone.AreaZone, card.CurrentZone, "满足时保留");
            JzBatchMFixture.Council(g, 1, "测试其他组织");
            Assert.AreEqual(CardZone.Graveyard, card.CurrentZone, "中途改变后直接牺牲");
        }
        public void Test暗藏休眠且现身后重新检查()
        {
            var g = JzWmFixture.Game(); JzBatchMFixture.Council(g, 1, "测试其他组织");
            var card = JzBatchMFixture.Requirement(g, covert: true);
            Assert.AreEqual(CardZone.AreaZone, card.CurrentZone, "暗藏持续效果休眠");
            g.CardManager.RevealCard(card);
            Assert.AreEqual(CardZone.Graveyard, card.CurrentZone, "现身后不符组织则牺牲");
        }
        public void Test夺控后按新控制者秘社检查()
        {
            var g = JzWmFixture.Game(); JzBatchMFixture.Council(g, 1, "凛冬王廷");
            JzBatchMFixture.Council(g, 2, "测试其他组织");
            var card = JzBatchMFixture.Requirement(g); g.ZoneManager.ChangeController(card, 2);
            Assert.AreEqual(CardZone.Graveyard, card.CurrentZone, "不能继续用旧控制者组织放行");
        }
    }

    public class QuickNonResponsivePlayTests : TestRunner
    {
        private static CardInstance Spell(GameInitializer g, PlayTiming timing, bool locked)
        {
            var t = JzWmFixture.Probe("quick-lock"); t.CategoryFlag = CardCategory.Sorcery; t.Cost = 0;
            t.EffectDataList.Add(new EffectData { Timing = EffectTiming.OnSorceryCast, PlayTiming = timing,
                CannotBeRespondedTo = locked, Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false } });
            return JzBatchMFixture.Hand(g, t);
        }
        public void Test快速与不可响应可同时成立并随出栈解除()
        {
            var g = JzWmFixture.Game(); var card = Spell(g, PlayTiming.Response, true);
            g.TurnManager.CurrentPhase = TurnManager.TurnPhase.StartDraw;
            Assert.IsTrue(g.TurnManager.PlayCard(1, card.UID), "可在非行动步骤快速打出");
            Assert.IsTrue(g.TurnManager.IsStackLockedByNonResponsivePlay(), "在栈中禁止响应");
            JzWmFixture.Settle(g);
            Assert.IsFalse(g.TurnManager.IsStackLockedByNonResponsivePlay(), "出栈不留下禁令");
        }
        public void Test默认快速牌不锁且旧枚举仍兼容()
        {
            var g = JzWmFixture.Game(); var card = Spell(g, PlayTiming.Response, false);
            Assert.IsTrue(g.TurnManager.PlayCard(1, card.UID), "普通快速牌打出");
            Assert.IsFalse(g.TurnManager.IsStackLockedByNonResponsivePlay(), "默认不锁"); JzWmFixture.Settle(g);
            var legacy = Spell(g, PlayTiming.NonResponsive, false); g.TurnManager.PriorityPlayerId = 1;
            Assert.IsTrue(g.TurnManager.PlayCard(1, legacy.UID), "旧枚举路径仍可打出");
            Assert.IsTrue(g.TurnManager.IsStackLockedByNonResponsivePlay(), "旧枚举仍提供禁令");
        }
    }

    public class UniqueTargetRestrictionTests : TestRunner
    {
        public void Test独有标识与构筑唯一分开且双方角色均可指定()
        {
            var g = JzWmFixture.Game();
            var spell = JzWmFixture.Probe("target-rule"); spell.CategoryFlag = CardCategory.Sorcery; spell.Cost = 0;
            spell.TargetRules = new Array<TargetRule> { TargetRule.Make(TargetKind.Character, TargetRestriction.UniqueCard) };
            var source = JzBatchMFixture.Hand(g, spell);
            var unique = JzWmFixture.Probe("unique"); unique.UniqueField = "独有标识";
            var own = JzWmFixture.Field(g, unique); var foe = JzWmFixture.Field(g, unique, 2);
            var buildOnly = JzWmFixture.Probe("build-only"); buildOnly.IsUnique = true;
            var normal = JzWmFixture.Field(g, buildOnly, 2);
            Assert.IsTrue(g.CardManager.IsLegalPlayTarget(source, own), "本方独有角色合法");
            Assert.IsTrue(g.CardManager.IsLegalPlayTarget(source, foe), "敌方独有角色也合法");
            Assert.IsFalse(g.CardManager.IsLegalPlayTarget(source, normal), "构筑唯一不能冒充独有");
        }
        public void Test候选和复检使用同一独有判据()
        {
            var g = JzWmFixture.Game(); var t = JzWmFixture.Probe("unique-live"); t.UniqueField = "独有标识";
            var card = JzWmFixture.Field(g, t);
            var restrictions = new Array<TargetRestriction> { TargetRestriction.UniqueCard };
            Assert.IsTrue(TargetValidity.CheckRestrictions(restrictions, "", card, 1, g.PlayerManager), "初始合法");
            t.UniqueField = "";
            Assert.IsFalse(TargetValidity.CheckRestrictions(restrictions, "", card, 1, g.PlayerManager), "独有条件不再满足则复检不合法");
        }
    }

    public class JZCardBatchMTests : TestRunner
    {
        public void TestJZ036_裁定地区计数含地区本体与层级结附且不重复()
        {
            var g = JzWmFixture.Game(); string area = JzWmFixture.Area(g);
            var role = JzWmFixture.Field(g, JzWmFixture.Probe("role"));
            CardInstance Attach(string name, CardInstance host)
            {
                var t = JzWmFixture.Probe(name); t.CategoryFlag = CardCategory.Attachment;
                var c = g.CardManager.CreateCardInstance(t, 1);
                g.ZoneManager.AttachAndRegister(c, host, area); return c;
            }
            var attached = Attach("attached", role); var nested = Attach("nested", attached);
            var areaAttachment = Attach("area-attachment", null);
            foreach (var c in new[] { g.AreaManager.GetAreaInstance(area), role, attached, nested, areaAttachment })
                g.CardManager.AddCounter(c, "时间标志", 1);
            var outside = JzWmFixture.Field(g, JzWmFixture.Probe("outside"), 1, 1);
            g.CardManager.AddCounter(outside, "时间标志", 9);
            Assert.AreEqual(5, EffectValueResolver.CountMarkersInArea(area, "时间标志", g.CardManager), "五个实体各计一次");
            Assert.IsTrue(g.EffectEngine.EvaluateCondition("目标所在地区标志至少", role, nested, param: "时间标志,5"), "层级附属也定位到该地区");
            g.ZoneManager.MoveToHand(nested, 1);
            Assert.AreEqual(4, EffectValueResolver.CountMarkersInArea(area, "时间标志", g.CardManager), "离场者不再贡献");
        }
        [Scenario("SCN-JZ001-ENEMY-TAP-FLICKER")]
        public void TestJZ001_敌方横置后可支付2并选择全场本方法师闪烁()
        {
            var g = JzWmFixture.Game(); var source = JzWmFixture.Field(g, JzBatchMFixture.Load("JZ001"));
            var mage = JzWmFixture.Field(g, JzWmFixture.Probe("mage", "法师"), 1, 1);
            var enemy = JzWmFixture.Field(g, JzWmFixture.Probe("enemy"), 2);
            g.CardManager.AddCounter(mage, "时间标志", 2); g.PlayerManager.GrantTemporaryMana(1, 2);
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            enemy.SetTapped(true);
            Assert.AreEqual(1, gw.PendingCount, "先挂起等待合法目标");
            Assert.IsTrue(gw.PendingRequestAt(0).OptionUids.Contains(mage.UID), "不限本地区");
            gw.AnswerAt(0, mage.UID);
            Assert.AreEqual(1, gw.PendingCount, "目标确认后问是否支付");
            Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, gw.PendingRequestAt(0).RequestKind, "费用是两按钮");
            gw.AnswerOldest(); JzWmFixture.Settle(g);
            Assert.IsFalse(mage.Counters.ContainsKey("时间标志"), "闪烁复位标志");
            Assert.AreEqual(0, g.PlayerManager.GetTemporaryMana(1), "支付2发生在入堆前");
        }
        public void TestJZ001_付不起不闪烁且本方横置不触发()
        {
            var g = JzWmFixture.Game(); JzWmFixture.Field(g, JzBatchMFixture.Load("JZ001"));
            var mage = JzWmFixture.Field(g, JzWmFixture.Probe("mage", "法师"));
            g.CardManager.AddCounter(mage, "时间标志", 2); mage.SetTapped(true);
            Assert.IsTrue(g.StackManager.IsEmpty, "本方横置不触发");
            var enemy = JzWmFixture.Field(g, JzWmFixture.Probe("enemy"), 2); enemy.SetTapped(true); JzWmFixture.Settle(g);
            Assert.AreEqual(2, mage.Counters["时间标志"], "付不起不获得收益");
        }
        public void TestJZ001_拒绝支付不入栈并解除决策持锁()
        {
            var g = JzWmFixture.Game(); JzWmFixture.Field(g, JzBatchMFixture.Load("JZ001"));
            var mage = JzWmFixture.Field(g, JzWmFixture.Probe("mage", "法师"));
            g.CardManager.AddCounter(mage, "时间标志", 2); g.PlayerManager.GrantTemporaryMana(1, 2);
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            JzWmFixture.Field(g, JzWmFixture.Probe("enemy"), 2).SetTapped(true);
            gw.AnswerAt(0, mage.UID); gw.AnswerLast();
            Assert.AreEqual(2, mage.Counters["时间标志"], "不支付不闪烁");
            Assert.AreEqual(2, g.PlayerManager.GetTemporaryMana(1), "没有扣费");
            Assert.IsTrue(g.StackManager.IsEmpty, "拒绝后不入栈");
            Assert.AreEqual(0, g.TurnManager.DecisionHoldDepth, "决策收尾解锁");
        }
        public void TestJZ001_目标换版本后不作用于重新进场的新对象()
        {
            var g = JzWmFixture.Game(); JzWmFixture.Field(g, JzBatchMFixture.Load("JZ001"));
            var mage = JzWmFixture.Field(g, JzWmFixture.Probe("mage", "法师")); string area = mage.ZoneDetailId;
            g.PlayerManager.GrantTemporaryMana(1, 2); var gw = TestGateway.InstallAny(g, new PendingGateway());
            JzWmFixture.Field(g, JzWmFixture.Probe("enemy"), 2).SetTapped(true);
            gw.AnswerAt(0, mage.UID); gw.AnswerOldest();
            g.ZoneManager.MoveToHand(mage, 1); g.ZoneManager.MoveToArea(mage, area, 1);
            g.CardManager.AddCounter(mage, "时间标志", 4); JzWmFixture.Settle(g);
            Assert.AreEqual(4, mage.Counters["时间标志"], "旧目标已丢失，不能闪烁新版本");
            Assert.AreEqual(0, g.PlayerManager.GetTemporaryMana(1), "合法付出的费用不退还");
        }
        [Scenario("SCN-JZ018-REQUIRES-WINTER-COURT")]
        public void TestJZ018_真实冬将军按持续口径执行()
        {
            var g = JzWmFixture.Game();
            var summer = ChoiceSpecTextSource.LoadCouncilByCardId("MSJZ02");
            Assert.IsTrue(g.EffectEngine.ReplaceCouncil(1, summer));
            Assert.IsTrue(g.CardManager.TransformCard(CouncilMarks.GetCouncil(g.ZoneManager, 1)));
            JzWmFixture.Field(g, JzWmFixture.Probe("fae", "仙灵"));
            var winter = JzWmFixture.Field(g, JzBatchMFixture.Load("JZ018"));
            Assert.AreEqual(CardZone.AreaZone, winter.CurrentZone, "本方秘社是凛冬王廷时留场");
            Assert.IsTrue(g.EffectEngine.ReplaceCouncil(1, summer));
            Assert.AreEqual("仙灵", CouncilMarks.GetCouncil(g.ZoneManager, 1).CouncilTemplate.Organization);
            Assert.AreEqual(CardZone.Graveyard, winter.CurrentZone, "真实卡执行规则牺牲");
            Assert.IsTrue(g.StackManager.IsEmpty, "没有把持续写成触发");
        }

        [Scenario("SCN-JZ018-BARRIER-AND-MANEUVER")]
        public void TestJZ018_屏障分敌我且机动触发可跨区()
        {
            var game = JzWmFixture.Game();
            Assert.IsTrue(game.EffectEngine.ReplaceCouncil(1, ChoiceSpecTextSource.LoadCouncilByCardId("MSJZ02")));
            Assert.IsTrue(game.CardManager.TransformCard(CouncilMarks.GetCouncil(game.ZoneManager, 1)));
            JzWmFixture.Field(game, JzWmFixture.Probe("winter-guard", "仙灵"));
            var source = JzWmFixture.Field(game, JzBatchMFixture.Load("JZ018"));
            Assert.IsFalse(TargetValidity.BlocksTargeting(source, 1));
            Assert.IsTrue(TargetValidity.BlocksTargeting(source, 2));
            var destination = JzWmFixture.Area(game, 1);
            JzWmFixture.Invoke(game, "DoPreCombat");
            Assert.AreEqual("JZ018_B_Maneuver", game.StackManager.Top?.EffectDataEffect?.EffectId);
            Assert.AreEqual(destination, game.StackManager.Top?.TargetAreaId);
            JzWmFixture.Settle(game);
            Assert.AreEqual(destination, source.ZoneDetailId);
        }
        [Scenario("SCN-JZ018-REAL-WINTER-FAIRY")]
        public void TestJZ018_真实凛冬有本方仙灵时正常打出并留场()
        {
            // 2026-11-27 反馈：「有仙灵仍死亡」。静态核查结论：`SacrificeUnlessCouncilName` 已按**牌名**
            // 比较（`EnforceCouncilLegality` 读 `CouncilTemplate.CardName`），规则牺牲与"有没有仙灵"无关；
            // 真正可疑的是**真实打出时的顺序**——JZ018 印刷防御 -1，动态防御「＝本方仙灵角色数」若在
            // 进场致死检查之前没重算，就会以 -1/0 判死。本用例走完整链路（支付→入栈→让过→落地）复现。
            var g = JzWmFixture.Game();
            Assert.IsTrue(g.EffectEngine.ReplaceCouncil(1, ChoiceSpecTextSource.LoadCouncilByCardId("MSJZ02")));
            Assert.IsTrue(g.CardManager.TransformCard(CouncilMarks.GetCouncil(g.ZoneManager, 1)));
            Assert.AreEqual("凛冬王廷", CouncilMarks.CurrentCouncilName(g.ZoneManager, 1), "前提：秘社已转成凛冬王廷");

            var fae = JzWmFixture.Field(g, JzWmFixture.Probe("fae-local", "仙灵"));
            var card = JzBatchMFixture.Hand(g, JzBatchMFixture.Load("JZ018"));
            string area = JzWmFixture.Area(g);

            Assert.IsTrue(g.TurnManager.PlayCard(1, card.UID, area), "真实付费打出");
            JzWmFixture.Settle(g);

            Assert.AreEqual(CardZone.AreaZone, card.CurrentZone,
                "★凛冬王廷 ＋ 一名本方正面仙灵 ⇒ 正常留场（不被规则牺牲、不被零/负防御判死）");
            Assert.AreEqual(1, card.CurrentDefense, "防御力＝本方仙灵角色数（1），不是印刷值 -1");
            Assert.IsTrue(card.HasIcon("黑刀"), "每操控一个仙灵获得一个黑刀（图标存在性）");
            Assert.AreEqual(1, card.GetAttribute("战斗"), "黑刀数值＝仙灵数（走 Attribute:战斗，不是图标计数）");
            Assert.IsTrue(card.HasIcon("黑星"), "每操控一个仙灵获得一个黑星");
            Assert.AreEqual(1, card.GetAttribute("势力"), "黑星数值＝仙灵数（走 Attribute:势力）");

            // ---- 对照：只认**本方、正面**的仙灵；外地区照样计入（卡文没有「本地区」） ----
            JzWmFixture.Field(g, JzWmFixture.Probe("fae-enemy", "仙灵"), 2);
            var covert = JzWmFixture.Field(g, JzWmFixture.Probe("fae-covert", "仙灵"));
            covert.SetCovert(true);
            var far = JzWmFixture.Field(g, JzWmFixture.Probe("fae-far", "仙灵"), 1, 1);
            g.EffectEngine.ReevaluatePrereqs(1);
            Assert.AreEqual(2, card.CurrentDefense,
                "★本方正面仙灵＝本地 1 ＋ 外地区 1 ＝ 2；敌方与**暗藏者**都不算（六段旧写法会把暗藏算进来 ⇒ 3）");

            var local2 = JzWmFixture.Field(g, JzWmFixture.Probe("fae-local2", "仙灵"));
            g.EffectEngine.ReevaluatePrereqs(1);
            Assert.AreEqual(3, card.CurrentDefense, "再加一名本方正面仙灵 ⇒ 防御 3（实时重算）");
            Assert.AreEqual(3, card.GetAttribute("战斗"), "黑刀数值同样跟到 3");

            // ---- 对照：最后一名仙灵离场 ⇒ 防御回落到 0（规则上的 0 防御，不是"无防御"） ----
            g.ZoneManager.MoveToGraveyard(fae, 1);
            g.ZoneManager.MoveToGraveyard(local2, 1);
            g.EffectEngine.ReevaluatePrereqs(1);
            Assert.AreEqual(1, card.CurrentDefense, "外地区那名还在 ⇒ 防御 1（不因本地清空而归零）");

            g.ZoneManager.MoveToGraveyard(far, 1);
            g.EffectEngine.ReevaluatePrereqs(1);
            // 卡文 FAQ：没有本方仙灵时防御力就是 **0**（不是"无防御"）⇒ 按现行零防御规则死亡。
            // 这里不断言 `CurrentDefense`：卡已进墓地，动态覆盖被复位成 -1（印刷值），读不到 0。
            Assert.AreEqual(CardZone.Graveyard, card.CurrentZone,
                "★最后一名仙灵离场 ⇒ 防御归 0 ⇒ 遵守现行零防御规则死亡");

            // ---- 对照：秘社转回盛夏 ⇒ 规则牺牲（卡文「若你的秘社不是凛冬王廷，牺牲冬将军」） ----
            Assert.IsTrue(g.CardManager.TransformCard(CouncilMarks.GetCouncil(g.ZoneManager, 1)));
            g.EffectEngine.ReevaluatePrereqs(1);
            Assert.AreEqual(CardZone.Graveyard, card.CurrentZone, "秘社不再是凛冬王廷 ⇒ 规则牺牲");
        }

        [Scenario("SCN-JZ028-DISCARD-SEARCH-TOP")]
        public void TestJZ028_敌方弃牌仅检索顶4并真实挂起选牌()
        {
            var g = JzWmFixture.Game(); var source = JzWmFixture.Field(g, JzBatchMFixture.Load("JZ028")); JzWmFixture.Settle(g);
            var vamp = g.CardManager.CreateCardInstance(JzWmFixture.Probe("top-vamp", "吸血鬼"), 1);
            var fifth = g.CardManager.CreateCardInstance(JzWmFixture.Probe("fifth-vamp", "吸血鬼"), 1);
            g.ZoneManager.MoveToDeckTop(fifth, 1, true);
            for (int i = 0; i < 3; i++) g.ZoneManager.MoveToDeckTop(g.CardManager.CreateCardInstance(JzWmFixture.Probe("filler" + i), 1), 1, true);
            g.ZoneManager.MoveToDeckTop(vamp, 1, true);
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            g.TurnManager.DiscardCards(2, new[] { g.CardManager.GetHandCardsByOwner(2)[0] }); JzWmFixture.Settle(g);
            Assert.AreEqual(1, gw.PendingCount, "检索窗真的挂起");
            Assert.IsTrue(gw.PendingRequestAt(0).OptionUids.Contains(vamp.UID), "顶4吸血鬼入候选");
            Assert.IsFalse(gw.PendingRequestAt(0).OptionUids.Contains(fifth.UID), "第5张不可见");
            gw.AnswerAt(0, vamp.UID);
            Assert.IsTrue(vamp.IsCovert && vamp.ZoneDetailId == source.ZoneDetailId, "展示后暗藏进本地区");
            Assert.AreEqual(0, g.TurnManager.DecisionHoldDepth, "结束检索撤持锁");
        }
        /// <summary>B2-1：真实正面打出（不是手工 ResolveEffect）⇒ 进场触发真的被收集并按「已毁灭地区」筛。</summary>
        [Scenario("SCN-JZ033-ENTER-REAL-DAMAGE")]
        [Scenario("SCN-JZ033-DISCOUNT-EXPR")]
        public void TestJZ033_打出减费且进场只伤害已毁灭地区角色()
        {
            var g = JzWmFixture.Game(); string area = JzWmFixture.Area(g);
            g.AreaManager.AddDestroyMark(area); var local = JzWmFixture.Field(g, JzWmFixture.Probe("local"), 2);
            var far = JzWmFixture.Field(g, JzWmFixture.Probe("far"), 2, 1);
            var card = JzBatchMFixture.Hand(g, JzBatchMFixture.Load("JZ033")); int before = g.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(g.TurnManager.PlayCard(1, card.UID, area), "真实正面打出");
            Assert.AreEqual(Math.Max(0, card.PlayerTemplate.Cost - 2), before - g.PlayerManager.GetAvailableMana(1), "一个毁灭地区减2");
            JzWmFixture.Settle(g); Assert.AreEqual(1, local.Damage, "毁灭地区受伤");
            Assert.AreEqual(1, card.Damage, "包括符合条件的来源自身"); Assert.AreEqual(0, far.Damage, "未毁灭地区排除");
        }
        [Scenario("SCN-JZ055-DESTROY-UNIQUE")]
        public void TestJZ055_快速不可响应并只消灭独有角色()
        {
            var g = JzWmFixture.Game(); var t = JzWmFixture.Probe("unique"); t.UniqueField = "测试独有标识";
            var victim = JzWmFixture.Field(g, t, 2); var normal = JzWmFixture.Field(g, JzWmFixture.Probe("normal"), 2);
            var card = JzBatchMFixture.Hand(g, JzBatchMFixture.Load("JZ055")); g.TurnManager.CurrentPhase = TurnManager.TurnPhase.StartDraw;
            Assert.IsFalse(g.TurnManager.PlayCard(1, card.UID, null, normal.UID), "无独有标识不可指定");
            Assert.IsTrue(g.TurnManager.PlayCard(1, card.UID, null, victim.UID), "快速打出");
            Assert.IsTrue(g.TurnManager.IsStackLockedByNonResponsivePlay(), "不能响应本牌");
            JzWmFixture.Settle(g); Assert.AreEqual(CardZone.Graveyard, victim.CurrentZone, "消灭独有角色");
        }
        [Scenario("SCN-JZ063-LOCAL-EYE-TARGET")]
        public void TestJZ063_进场仅选择本地区实际眼图标且封印可正常打出()
        {
            var g = JzWmFixture.Game(); var eyes = JzWmFixture.Field(g, JzWmFixture.Probe("eyes")); eyes.Grant("Attribute", "调查", 1);
            var far = JzWmFixture.Field(g, JzWmFixture.Probe("far"), 1, 1); far.Grant("Attribute", "调查", 1);
            var card = JzBatchMFixture.Hand(g, JzBatchMFixture.Load("JZ063"));
            g.TurnManager.SealCard(card, eyes);
            Assert.IsTrue(g.EffectEngine.HasPlaySourcePermission(card, 1), "封印自身持续授权");
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            Assert.IsTrue(g.TurnManager.PlayCard(1, card.UID, eyes.ZoneDetailId), "照常付费并从封印打出");
            JzWmFixture.Invoke(g, "ResolveStackTop");
            Assert.AreEqual(1, gw.PendingCount, "真实等待进场目标");
            Assert.IsFalse(gw.PendingRequestAt(0).OptionUids.Contains(far.UID), "不能扩到外地区");
            gw.AnswerAt(0, eyes.UID); JzWmFixture.Settle(g);
            Assert.IsTrue(eyes.IsTapped, "目标被横置"); Assert.AreEqual(CardZone.AreaZone, card.CurrentZone, "正面在场");
        }
        [Scenario("SCN-JZ067-PREDICT-SHUFFLE-MODEL")]
        public void TestJZ067_预测真实挂起期间锁住随后可选洗牌()
        {
            var g = JzWmFixture.Game(); JzWmFixture.Field(g, JzWmFixture.Probe("nightmare", "梦魇"));
            var card = JzBatchMFixture.Hand(g, JzBatchMFixture.Load("JZ067"));
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            Assert.IsTrue(g.TurnManager.PlayCard(1, card.UID, targetPlayerId: 2), "指定敌方玩家打出");
            int hand = g.CardManager.GetHandCardsByOwner(2).Count; JzWmFixture.Invoke(g, "ResolveStackTop");
            Assert.AreEqual(hand - 1, g.CardManager.GetHandCardsByOwner(2).Count, "随机一张已展示置顶");
            Assert.AreEqual(ChoiceRequest.Kind.Prediction, gw.PendingRequestAt(0).RequestKind, "先完成预测");
            Assert.IsTrue(g.TurnManager.DecisionHoldDepth > 0, "挂起期间持锁");
            gw.AnswerOldest();
            Assert.AreEqual(1, gw.PendingCount, "预测后才问洗牌意愿");
            Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, gw.PendingRequestAt(0).RequestKind, "纯意愿用两按钮");
            gw.AnswerLast();
            Assert.AreEqual(0, g.TurnManager.DecisionHoldDepth, "拒绝可选洗牌后解除持锁");
            Assert.IsFalse(g.TurnManager.IsAtomicLocked, "收尾撤原子锁");
        }
        public void TestJZ067_对手空手仍预测且无梦魇不问洗牌()
        {
            var g = JzWmFixture.Game(); g.TurnManager.DiscardCards(2, g.CardManager.GetHandCardsByOwner(2).ToArray());
            var card = JzBatchMFixture.Hand(g, JzBatchMFixture.Load("JZ067"));
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            Assert.IsTrue(g.TurnManager.PlayCard(1, card.UID, targetPlayerId: 2), "空手玩家仍可作为目标");
            JzWmFixture.Invoke(g, "ResolveStackTop");
            Assert.AreEqual(ChoiceRequest.Kind.Prediction, gw.PendingRequestAt(0).RequestKind, "随机无牌不阻断独立预测");
            gw.AnswerLast();
            Assert.AreEqual(0, gw.PendingCount, "没有梦魇不问洗牌");
            Assert.AreEqual(0, g.TurnManager.DecisionHoldDepth, "预测后正常收尾");
        }
    }
}
