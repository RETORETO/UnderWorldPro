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
    /// 【XG 二批·2026-11-17 裁定落地】XG043 暗夜密谋（待裁定 A8 ＋ A11）。
    ///
    /// 用户裁定：
    ///  · A8「行动：」是**常规写法**——所有非快速行动都这么印；门禁＝**与角色行动效果同一档**，
    ///    结算时结算行动内容（事务牌缺省 A 档即此档，不声明 `PlayTiming.Response`）。
    ///  · A11「`【X】` **只管紧邻词条**」⇒ 本卡只有 `非资产` 吃【暴露】，`行动` 不吃。
    ///
    /// 覆盖：结构（两条效果的声明形态／参数逐字）＋ 行为（非资产真的随【暴露】开关、
    /// 打出去真的让目标玩家弃两张）。
    /// 反向验证：把 `XG043_1_NonAssetIfExposed` 的 `PrereqSpec` 删掉 ⇒
    /// `TestXg043_非资产只在有暴露时成立` 的第一条（无标志应为 false）转红。
    /// </summary>
    public class XgSecondBatchTests : TestRunner
    {
        private const string XgDir = "res://Cards/Data/PlayerCards/XG/";

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261119 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(3);   // 三个地区：好区分"已毁灭数"与"地区总数"
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            game.TurnManager.PriorityPlayerId = 1;
            return game;
        }

        private static PlayerCardData Load(string name)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(XgDir + name + ".tres");
            if (tmpl != null) CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static EffectData Find(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        /// <summary>高防御探针：只当"受体"用（防 ④ 的 -N 防御把它压死）。</summary>
        private static PlayerCardData Xg016VictimProbe()
        {
            var t = new PlayerCardData
            {
                UID = "TS_xg016_victim", CardName = "探针_XG016受体", Cost = 1,
                CategoryFlag = CardCategory.Character, Defense = 9,
            };
            t._effectsInjected = true;
            return t;
        }

        private static void ResolveAll(GameInitializer game)
        {
            for (int i = 0; i < 60 && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
        }

        // ==================== ① XG043 行动：目标玩家弃两张手牌 ====================

        /// <summary>「行动：」＝常规行动的声明形态：`OnSorceryCast` ＋ 目标玩家 ＋ 弃两张。
        /// 且**不得**声明快速行动（`PlayTiming.Response` 是 C 档：任意优先权都能打出，与本卡不符）。</summary>
        public void TestXg043_行动按常规档结算()
        {
            var tmpl = Load("XG043_anyemimou");
            Assert.AreEqual(2, tmpl.EffectDataList.Count, "两条：①【暴露】非资产 ②行动");

            var act = Find(tmpl, "XG043_2_TargetPlayerDiscardsTwo");
            Assert.IsNotNull(act, "应有行动效果");
            Assert.AreEqual(EffectTiming.OnSorceryCast, act.Timing, "事务牌打出即结算行动内容");
            Assert.AreEqual(PlayTiming.MainPhase, act.PlayTiming, "「行动」是常规档（不是快速行动的 Response 档）");
            Assert.AreEqual(TargetKind.Player, act.Target?.Kind, "目标是玩家");
            Assert.AreEqual(1, act.Actions?.Count ?? 0, "一条动作");
            Assert.AreEqual(ActionVerb.Discard, act.Actions[0].Verb, "弃牌");
            Assert.AreEqual("2", act.Actions[0].Args[0], "两张");
            Assert.AreEqual("目标玩家", act.Actions[0].Args[1], "弃的是**目标玩家**的手牌");
            Assert.AreEqual("自选", act.Actions[0].Args[2], "由该玩家自己选");
        }

        /// <summary>端到端：P1 打出 XG043（目标＝P2）⇒ P2 手牌 -2、墓地 +2，卡自身进墓地。</summary>
        [Scenario("SCN-XG043-DISCARD-TWO")]
        public void TestXg043_打出后目标玩家弃两张()
        {
            var game = NewGame();
            var spellTmpl = Load("XG043_anyemimou");
            var loyaltyAsset = Load("XG011_yinhunshushi");   // Colors=[6] ⇒ 提供棕忠诚 1/张，兼作费用

            var spell = game.CardManager.CreateCardInstance(spellTmpl, 1);
            game.ZoneManager.MoveToHand(spell, 1);
            // 费用 3 ＋ 棕忠诚 1：三张同色资产正好同时满足（每张未横置＝1 点无色费用）
            for (int i = 0; i < 3; i++)
                game.ZoneManager.MoveToAsset(game.CardManager.CreateCardInstance(loyaltyAsset, 1), 1);
            Assert.IsTrue(game.PlayerManager.CanPayLoyalty(1, spellTmpl), "前置：忠诚够");
            int handBefore = game.ZoneManager.GetZoneCards(CardZone.Hand, 2)?.Count ?? 0;
            int graveBefore = game.ZoneManager.GetZoneCards(CardZone.Graveyard, 2)?.Count ?? 0;
            Assert.IsTrue(handBefore >= 2, "前置：P2 手里至少两张（开局手牌就够）");

            bool ok = game.TurnManager.PlayCard(1, spell.UID, null, null, null, -1, null, null,
                false, false, false, 2);
            Assert.IsTrue(ok, "行动窗口内应能打出");
            ResolveAll(game);

            Assert.AreEqual(handBefore - 2, game.ZoneManager.GetZoneCards(CardZone.Hand, 2)?.Count ?? 0,
                "目标玩家恰好弃两张");
            Assert.AreEqual(graveBefore + 2, game.ZoneManager.GetZoneCards(CardZone.Graveyard, 2)?.Count ?? 0,
                "弃掉的牌进目标玩家的墓地（走唯一弃牌出口）");
        }

        // ==================== ② A11：前缀只管紧邻词条 ====================

        /// <summary>【暴露】非资产：没有【暴露】标志 ⇒ 不是非资产（能建立资产）；加上 ⇒ 是非资产。</summary>
        public void TestXg043_非资产只在有暴露时成立()
        {
            var game = NewGame();
            var tmpl = Load("XG043_anyemimou");
            var nonAsset = Find(tmpl, "XG043_1_NonAssetIfExposed");
            Assert.IsNotNull(nonAsset, "应有非资产词条");
            Assert.AreEqual(PrereqKind.CouncilMark, nonAsset.PrereqSpec?.Kind ?? PrereqKind.None,
                "非资产吃【暴露】前提");
            Assert.AreEqual(CouncilMarks.Exposed, nonAsset.PrereqSpec.Param, "前提标志是【暴露】");

            var card = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.MoveToHand(card, 1);
            EffectEngine.Instance.RegisterPersistent(card);
            Assert.IsFalse(card.HasActiveKeyword("非资产"), "秘社没有【暴露】⇒ 不算非资产");

            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Exposed, 1);
            Assert.IsTrue(card.HasActiveKeyword("非资产"), "有【暴露】⇒ 成为非资产（不能用于建立资产）");
        }
        // ==================== ⑥ XG016 X＝已毁灭的地区数 ====================

        /// <summary>X 由 `计数:已毁灭地区` 取：两个地区被毁灭 ⇒ 目标身上恰好两个时间标志；
        /// 一个都没毁灭 ⇒ 一个都不放（X＝0 ⇒ 不算发动）。</summary>
        [Scenario("SCN-XG016-MARKERS-BY-DESTROYED")]
        public void TestXg016_已毁灭地区数决定标志数()
        {
            var game = NewGame();
            var tmpl = Load("XG016_jishirendaisenpazuo");
            var e = Find(tmpl, "XG016_3_TimeMarkersByDestroyedAreas");
            Assert.IsNotNull(e, "应有『准备步骤：放 X 个时间标志』");
            Assert.AreEqual(EffectTiming.OnTurnStarted, e.Timing, "准备步骤触发");
            Assert.AreEqual(TargetKind.Attachment, e.Target?.KindAlt ?? TargetKind.None,
                "目标可以是角色**或**附属");

            var host = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.MoveToArea(host, game.AreaManager.GetOrderedAreaUids()[0], 1);
            EffectEngine.Instance.RegisterPersistent(host);
            // 【2026-11-17 适配】受体不能用"防御不高"的真实卡：XG016 的 ④（每个时间标志 -1 防御）
            // 会把敌方受体压穿防御而当场死亡（0 ≥ 0 即死），标志随卡离场 ⇒ 本条要验的"放了几个"就看不见了。
            // 故改用高防御探针，隔离掉 ④ 的副作用（④ 本身由 `XgThirdBatchTests` 单独验）。
            var victim = game.CardManager.CreateCardInstance(Xg016VictimProbe(), 2);
            game.ZoneManager.MoveToArea(victim, game.AreaManager.GetOrderedAreaUids()[1], 2);
            EffectEngine.Instance.RegisterPersistent(victim);

            // 一个都没毁灭 ⇒ 放 0 个
            EffectEngine.Instance.ResolveEffect(e, host, victim, "", -1);
            victim.Counters.TryGetValue("时间标志", out int z);
            Assert.AreEqual(0, z, "没有已毁灭地区 ⇒ 一个都不放");

            // 毁灭两个地区 ⇒ 放 2 个
            var uids = game.AreaManager.GetOrderedAreaUids();
            Assert.IsTrue(game.AreaManager.AddDestroyMark(uids[0]), "毁灭第一个地区");
            Assert.IsTrue(game.AreaManager.AddDestroyMark(uids[1]), "毁灭第二个地区");
            EffectEngine.Instance.ResolveEffect(e, host, victim, "", -1);
            victim.Counters.TryGetValue("时间标志", out int n);
            Assert.AreEqual(2, n, "★两个已毁灭地区 ⇒ 两个时间标志（场上共 3 个地区，故不是按地区总数）");
            Assert.AreEqual("计数:已毁灭地区", e.ValueExpr,
                "X＝已毁灭的地区数（放在行为断言之后：若误改成「地区总数」，先撞上面那条行为断言）");
        }

        // ==================== ③ XG018 打出声望角色 ⇒ 双方秘社各【暴露】 ====================

        /// <summary>结构：强制触发 ＋ 事件卡门禁（本方角色＋声望）＋ 落点"双方秘社"。
        /// 行为：真结算 ⇒ **两边**秘社各 +1【暴露】（负例：落点写成"己方秘社" ⇒ 第二断言红）。</summary>
        [Scenario("SCN-XG018-EXPOSED-BOTH-COUNCILS")]
        public void TestXg018_双方秘社各放暴露()
        {
            var game = NewGame();
            var tmpl = Load("XG018_oumigaxiaojie");
            var e = Find(tmpl, "XG018_3_ExposedOnBothCouncils");
            Assert.IsNotNull(e, "应有『打出声望角色牌』的触发");
            Assert.AreEqual(EffectTiming.OnCardPlayed, e.Timing, "时机＝打出时");
            Assert.IsTrue(e.Forced, "卡文写『强制触发』⇒ 必须 Forced");
            Assert.AreEqual("类别:角色;关键字:声望", e.EventCardFilter, "只认声望角色牌");
            Assert.AreEqual("本方", e.EventCardRelation, "只认本方打出的");
            Assert.AreEqual(ActionVerb.PlaceCounter, e.Actions[0].Verb, "放标志");
            Assert.AreEqual("双方秘社", e.Actions[0].Args[2], "落点＝双方秘社");

            var card = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.MoveToArea(card, game.AreaManager.GetOrderedAreaUids()[0], 1);
            EffectEngine.Instance.RegisterPersistent(card);

            var mine = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            var foe = CouncilMarks.GetCouncil(game.ZoneManager, 2);
            Assert.IsNotNull(mine, "P1 秘社应存在");
            Assert.IsNotNull(foe, "P2 秘社应存在");

            EffectEngine.Instance.ResolveEffect(e, card, null, "", -1);

            mine.Counters.TryGetValue(CouncilMarks.Exposed, out int m1);
            foe.Counters.TryGetValue(CouncilMarks.Exposed, out int f1);
            Assert.AreEqual(1, m1, "本方秘社 +1【暴露】");
            Assert.AreEqual(1, f1, "★对手秘社同样 +1【暴露】（不是只放自己那侧）");
        }

        // ==================== ④ XG002 弃一张法术牌（代价候选筛选） ====================

        /// <summary>代价候选只认法术牌：手里有法术牌 ⇒ 恰好它一个候选；角色牌不是合法代价。</summary>
        [Scenario("SCN-XG002-BARRIER-DISCARD")]
        public void TestXg002_弃法术牌代价只认法术()
        {
            var game = NewGame();
            var tmpl = Load("XG002_wuxiadesuofeiya");
            var act = Find(tmpl, "XG002_3_BarrierByDiscardingSpell");
            Assert.IsNotNull(act, "应有『快速行动，弃一张法术牌』");
            Assert.AreEqual("快速行动", act.ActivateWindow, "快速行动窗口");
            Assert.AreEqual("子类别:法术", act.CardCost?.Filter, "代价候选包括法术附属");
            Assert.IsTrue(act.CardCost.AsDiscard, "代价是『弃』（走唯一弃牌出口）");
            Assert.AreEqual(ActionVerb.Gain, act.Actions[0].Verb, "先获得屏障");
            Assert.AreEqual(ActionVerb.Tap, act.Actions[1].Verb, "再横置自身");

            var host = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.MoveToArea(host, game.AreaManager.GetOrderedAreaUids()[0], 1);
            EffectEngine.Instance.RegisterPersistent(host);

            var spellTmpl = Load("XG003_aliadeniedemozhou");   // 事务 / 法术
            var spell = game.CardManager.CreateCardInstance(spellTmpl, 1);
            game.ZoneManager.MoveToHand(spell, 1);
            var charTmpl = Load("XG011_yinhunshushi");                  // 角色（不是法术牌）
            var chr = game.CardManager.CreateCardInstance(charTmpl, 1);
            game.ZoneManager.MoveToHand(chr, 1);

            var spec = act.CardCost;
            var cands = EffectEngine.Instance.GetCardCostCandidates(host, spec);
            Assert.IsTrue(cands.Exists(c => ReferenceEquals(c, spell)),
                "★那张法术牌必须是合法代价（开局手牌里可能还有别的法术牌，故只判是否包含）");
            Assert.IsFalse(cands.Exists(c => ReferenceEquals(c, chr)), "角色牌不得出现在法术牌代价候选里");
            Assert.IsFalse(EffectEngine.Instance.IsLegalCardCost(host, spec, chr), "角色牌不能当『法术牌』代价");
            var eyes = BtFixture.Hand(game, "BQ039_donghezhitong");
            Assert.IsTrue(game.EffectEngine.GetCardCostCandidates(host, spec).Contains(eyes));
            Assert.IsTrue(game.EffectEngine.IsLegalCardCost(host, spec, eyes));
        }

        // ==================== ⑤ XG013 另一个邪教徒（触发落点 / 牺牲候选） ====================

        /// <summary>
        /// ① 时间标志放在**推进场的那个角色**上（`PlaceCounter{"触发卡"}`），不是玛丽自己；
        /// ② 「牺牲**另一个**邪教徒」：候选只有邪教徒，且**排除**玛丽自己。
        /// </summary>
        public void TestXg013_另一个邪教徒与牺牲候选()
        {
            var game = NewGame();
            var tmpl = Load("XG013_malilindeboge");
            var trig = Find(tmpl, "XG013_1_TimeCounterOnOtherCultistEnter");
            var act = Find(tmpl, "XG013_2_CostReduceForBellOrBlood");
            Assert.IsNotNull(trig, "应有『另一个邪教徒进场』的触发");
            Assert.IsNotNull(act, "应有『快速行动，牺牲另一个邪教徒』");
            Assert.AreEqual(EffectTiming.EnterTriggerOther, trig.Timing, "时机＝他者进场");
            Assert.IsTrue(trig.EventCardExcludeSelf, "『另一个』⇒ 排除自身");
            Assert.AreEqual("子类别:邪教徒", trig.EventCardFilter, "只认邪教徒");
            Assert.AreEqual("触发卡", trig.Actions[0].Args[2], "标志放在进场的那个角色上");

            var mary = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.MoveToArea(mary, game.AreaManager.GetOrderedAreaUids()[0], 1);
            EffectEngine.Instance.RegisterPersistent(mary);

            var cultTmpl = Load("XG016_jishirendaisenpazuo");   // 人类/超能力者/邪教徒
            var cult = game.CardManager.CreateCardInstance(cultTmpl, 1);
            game.ZoneManager.MoveToArea(cult, game.AreaManager.GetOrderedAreaUids()[0], 1);
            EffectEngine.Instance.RegisterPersistent(cult);

            // ① 触发结算：前提＝本方秘社有【隐秘】；把"引发触发的卡"设为刚进场的邪教徒
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 1);
            EffectEngine.Instance.TriggerContextCard = cult;
            EffectEngine.Instance.ResolveEffect(trig, mary, null, "", -1);
            cult.Counters.TryGetValue("时间标志", out int cn);
            mary.Counters.TryGetValue("时间标志", out int mn);
            Assert.AreEqual(1, cn, "★标志落在**进场的那个邪教徒**身上");
            Assert.AreEqual(0, mn, "不是落在玛丽自己身上");

            // ② 牺牲代价候选：只有另一个邪教徒（不含玛丽自己、不含非邪教徒）
            var sac = act.SacrificeCost;
            Assert.AreEqual(1, sac.SubCategories?.Count ?? 0, "子类别筛选＝1 条");
            Assert.AreEqual("邪教徒", sac.SubCategories[0], "只认邪教徒");
            Assert.IsTrue(sac.ExcludeSource, "『另一个』⇒ 排除来源自身");
            var cands = EffectEngine.Instance.GetSacrificeCandidates(mary, sac);
            Assert.AreEqual(1, cands.Count, "只有一个合法牺牲者（那个邪教徒）");
            Assert.IsTrue(ReferenceEquals(cult, cands[0]), "候选就是刚进场的邪教徒，玛丽自己不算");

            // ③ 减费过滤串：组织与【血】图标两路**或**（`|`），且是一次性、只作用于正面打出
            var gain = act.Actions[0];
            Assert.AreEqual(ActionVerb.Gain, gain.Verb, "动作＝获得减费");
            Assert.AreEqual("组织:鸣钟教派|域:血", gain.Args[2], "两种条件任中其一（`|` 或语义）");
            Assert.AreEqual("一次性", gain.Args[3], "『下一张』⇒ 一次性");
            Assert.AreEqual("打出", gain.Args[4], "『正面打出』通道（不含现身）");
        }
    }
}
