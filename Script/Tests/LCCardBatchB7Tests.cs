using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【LC 卡效果·批 B7】2026-11-08：LC015 莲月合一。
    ///
    /// 本批三个新原语（都按"纯加、缺省老行为逐字不变"落地）：
    ///  ① **永恒**（`StaticKind.Eternal`）＝**替代式**，收口在 `ZoneManager.MoveToGraveyard`
    ///     （进墓地的唯一出口）⇒ 消灭/牺牲/弃置/搬运一处全拦，不在各动作里各判一遍。
    ///     判据＝`EternalCardRule.IsProtectedFromGraveyard`；"已置入场中"才保护（堆叠中可被抹除现实指定）。
    ///  ② **免付费＋免忠诚**（`StaticKind.FreeCastSpellAndShadow`）＝静态授权，判据＝`SorceryFreeCastRule`，
    ///     消费点＝`TurnManager.PlayCard`（复用 `freePlay` 通道 ＋ 只作用于本判定的 `skipLoyalty` 位）。
    ///     ⚠ 与 LC002④「免付费但仍需忠诚」**正好相反**，两条口径别混。
    ///  ③ **墓地整组回手**（`ActionVerb.TakeAllMatchingFromGraveyard`）＋ 条件谓词 `封印有`。
    ///
    /// 硬约束：`TakeAllMatchingFromGraveyard` 的「所有」允许 0 张（合法结果，不置动作无效），
    /// 且必须**先快照再逐张回手**（回手会改 `CurrentZone`）。
    /// </summary>
    public class LCCardBatchB7Tests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/LC/";

        // ==================== 夹具 ====================

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261108 };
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

        private static PlayerCardData Probe(string uid, string name, CardCategory cat, int cost,
            int defense = -1, params string[] subs)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = name,
                Cost = cost,
                CategoryFlag = cat,
                Defense = defense,
            };
            foreach (var s in subs ?? System.Array.Empty<string>()) t.SubCategories.Add(s);
            t._effectsInjected = true;
            return t;
        }

        private static CardInstance OnField(GameInitializer game, PlayerCardData tpl, int pid, string area)
        {
            var c = game.CardManager.CreateCardInstance(tpl, pid);
            game.ZoneManager.MoveToArea(c, area, pid);
            return c;
        }

        private static string FirstArea(GameInitializer game)
            => game.AreaManager.GetOrderedAreaUids()[0];

        /// <summary>造一张真实莲月合一并结附在本方秘社（`AttachedZone`）。</summary>
        private static CardInstance AttachLianYue(GameInitializer game, int pid)
        {
            var inst = game.CardManager.CreateCardInstance(Load("LC015_lianyueheyi"), pid);
            game.ZoneManager.MoveToAttachedZone(inst, "", pid);
            Drain(game); // R24：强制扫描即使空集合也会入栈，先完成本次真实进场
            return inst;
        }

        /// <summary>把一张「江莲」/「江月」封到宿主上（走生产唯一出口 `SealCard`）。</summary>
        private static CardInstance SealNamed(GameInitializer game, CardInstance host, string uid, int pid)
        {
            var sealedCard = game.CardManager.CreateCardInstance(Load(uid), pid);
            game.ZoneManager.MoveToArea(sealedCard, FirstArea(game), pid);
            bool ok = game.TurnManager.SealCard(sealedCard, host);
            Assert.IsTrue(ok, $"前置：{uid} 应能封到莲月合一上");
            return sealedCard;
        }

        /// <summary>给玩家铺若干"只提供【鲜血】领域"的资产（能付费用，**不**满足【星空】忠诚）。</summary>
        private static void GiveBloodAssets(GameInitializer game, int playerId, int n)
        {
            for (int i = 0; i < n; i++)
            {
                var tpl = Probe($"T_b7_asset_{playerId}_{i}", "血资产", CardCategory.Attachment, 0);
                tpl.Colors.Add(CardColor.Red);
                tpl.MagicDomains.Add(MagicDomain.Blood);
                var asset = game.CardManager.CreateCardInstance(tpl, playerId);
                game.ZoneManager.MoveToAsset(asset, playerId);
            }
        }

        /// <summary>一张"费用 4、要求【星空】2"的法术牌（子类别＝法术），放进手牌。</summary>
        private static CardInstance MakeStarSpell(GameInitializer game, int pid, string uid = "T_b7_spell")
        {
            var tpl = Probe(uid, "测试法术", CardCategory.Sorcery, 4, -1, "法术");
            tpl.Colors.Add(CardColor.Red);
            tpl.DomainLoyaltyRequirements.Add(new DomainLoyaltyRequirement
            {
                Domain = MagicDomain.Star,
                Amount = 2,
            });
            var c = game.CardManager.CreateCardInstance(tpl, pid);
            game.ZoneManager.MoveToHand(c, pid);
            return c;
        }

        private static void AdvanceToMyActionStep(GameInitializer game, int playerId = 1, int maxPasses = 120)
        {
            for (int i = 0; i < maxPasses; i++)
            {
                bool ready = (game.TurnManager.CurrentPhase == global::TurnManager.TurnPhase.ActionFirst
                              || game.TurnManager.CurrentPhase == global::TurnManager.TurnPhase.ActionSecond)
                             && game.TurnManager.PriorityPlayerId == playerId
                             && game.StackManager.IsEmpty;
                if (ready) return;
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
            }
        }

        private static void Drain(GameInitializer game)
        {
            for (int i = 0; i < 80 && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
        }

        private static int HandCount(GameInitializer game, int pid)
            => game.ZoneManager.GetZoneCards(CardZone.Hand, pid)?.Count ?? 0;

        /// <summary>墓地桶里是否有一张**模板 UID** 为 <paramref name="uid"/> 的卡（按 `PlayerTemplate.UID` 比，
        /// **不是**实例 UID——实例 UID 是每张卡唯一的运行时编号）。</summary>
        private static bool GraveyardHas(GameInitializer game, int pid, string uid)
        {
            var g = game.ZoneManager.GetZoneCards(CardZone.Graveyard, pid);
            if (g == null) return false;
            foreach (var c in g)
                if (c != null && c.PlayerTemplate != null && c.PlayerTemplate.UID == uid) return true;
            return false;
        }

        // ==================== ① 结构 ====================

        /// <summary>
        /// R24：结附秘社（卡级TargetRules）／永恒／屏障／一条进场强制非目标扫描／持续免付费／准备步骤回收。
        /// ★保持强制性、群体范围和名称筛选；R24取代旧的两条目标触发断言。
        /// </summary>
        public void TestLC015_结构_R24单条扫描与持续能力齐备()
        {
            var tmpl = Load("LC015_lianyueheyi");

            // 结附于本方秘社：必须由**卡级 TargetRules** 承担（效果里的 Target 管不到打出合法性）
            Assert.IsNotNull(tmpl.TargetRules, "★『结附于本方秘社』⇒ 卡级打出目标规则");
            Assert.AreEqual(1, tmpl.TargetRules.Count);
            Assert.AreEqual(TargetKind.Council, tmpl.TargetRules[0].Kind, "★目标大类＝秘社");
            Assert.IsTrue(tmpl.TargetRules[0].Restrictions.Contains(TargetRestriction.Friendly),
                "★只结附**本方**秘社");
            Assert.IsTrue(tmpl.IsUnique, "『唯一』＝构筑唯一（`DeckCopyLimit`），不在卡脚本重复");

            // 永恒
            var eternal = Find(tmpl, "LC015_1_Eternal");
            Assert.IsNotNull(eternal, "应有『永恒』");
            Assert.AreEqual(EffectTiming.Static, eternal.Timing, "永恒是静止规则（替代式），不是触发");
            Assert.AreEqual(1, eternal.StaticEffects.Count);
            Assert.AreEqual(StaticKind.Eternal, eternal.StaticEffects[0].Kind);

            // 屏障
            var barrier = Find(tmpl, "LC015_2_Barrier");
            Assert.IsNotNull(barrier, "应有『屏障』");
            Assert.AreEqual(EffectTiming.Continuous, barrier.Timing);
            Assert.AreEqual(ZoneScope.AttachTarget, barrier.Scope, "★结附于秘社 ⇒ 生效区是结附区（不是争夺区）");
            Assert.AreEqual(1, barrier.ContinuousGrants.Count);
            Assert.AreEqual("屏障", barrier.ContinuousGrants[0].Value);

            // R24：一条强制、非目标扫描；卡级结附与持续能力断言保留。
            var scan = Find(tmpl, "LC015_3_SealJiangLianAndYue");
            Assert.IsNotNull(scan);
            Assert.AreEqual(EffectTiming.EnterTrigger, scan.Timing);
            Assert.IsTrue(scan.Forced);
            Assert.IsFalse(scan.Target.NeedsSelection);
            Assert.AreEqual(MassMode.AllInArea, scan.Target.MassMode);
            Assert.IsTrue(scan.Target.AllAreas);
            Assert.AreEqual("名称:江莲,江月", scan.Target.Filter, "R24 按完整卡名扫描两名角色");
            Assert.IsTrue(scan.Target.Restrictions.Contains(TargetRestriction.Friendly));
            Assert.AreEqual(ActionVerb.Seal, scan.Actions[0].Verb);
            Assert.AreEqual("自身", scan.Actions[0].Args[1]);

            // 持续：免付费＋免忠诚（静态授权）
            var freeCast = Find(tmpl, "LC015_5_FreeSpellAndShadowWithJiangLian");
            Assert.IsNotNull(freeCast, "应有『持续：若江莲封印在其上…』");
            Assert.AreEqual(EffectTiming.Static, freeCast.Timing);
            Assert.AreEqual(StaticKind.FreeCastSpellAndShadow, freeCast.StaticEffects[0].Kind);

            // 准备步骤回收
            var recycle = Find(tmpl, "LC015_6_ReturnSpellsOnPrepareStep");
            Assert.IsNotNull(recycle, "应有『准备步骤触发：若江月封印在其上…』");
            Assert.AreEqual(EffectTiming.OnTurnStarted, recycle.Timing, "★『准备步骤触发』＝回合开始");
            Assert.IsFalse(recycle.Forced, "卡文没写『强制』⇒ 可选（同 LC017）");
            Assert.AreEqual("封印有", recycle.Condition.Predicate, "★『若江月封印在其上』");
            Assert.AreEqual("江月", recycle.Condition.Param, "★前提是**江月**（免付费才是江莲，别串）");
            Assert.AreEqual(1, recycle.Actions.Count);
            Assert.AreEqual(ActionVerb.TakeAllMatchingFromGraveyard, recycle.Actions[0].Verb);
            Assert.AreEqual("子类别:法术,阴", recycle.Actions[0].Args[0], "★『法术牌和阴牌』＝`子类别` 的 OR");
            Assert.AreEqual("自己", recycle.Actions[0].Args[1], "★『**你**墓地』");
        }

        // ==================== ② 永恒（替代式） ====================

        /// <summary>
        /// 已置入场中的永恒卡**不进墓地**；未置入场（不在场）时照常进墓地（FAQ：堆叠中可被抹除现实指定）。
        /// ★负例：去掉 `ZoneManager.MoveToGraveyard` 的门禁 ⇒ 第一条红；去掉 `IsOnField` 判定 ⇒ 第二条红。
        /// </summary>
        [Scenario("SCN-LC015-ADMISSION-78313B8EA5") ]
        public void TestLC015_永恒_在场受保护_不在场照常进墓地()
        {
            // —— 在场（结附于秘社）⇒ 被拦下，留在原处 ——
            {
                var game = NewGame();
                var lianYue = AttachLianYue(game, 1);
                Assert.AreEqual(CardZone.AttachedZone, lianYue.CurrentZone, "前置：已结附在场");

                game.ZoneManager.MoveToGraveyard(lianYue, 1);

                Assert.AreEqual(CardZone.AttachedZone, lianYue.CurrentZone,
                    "★永恒：已置入场中 ⇒ 『置入墓地』被替代为『留在原处』");
                Assert.IsFalse(GraveyardHas(game, 1, "LC015_lianyueheyi"), "★墓地里不能出现莲月合一");
            }
            // —— 不在场（还在手牌）⇒ 照常进墓地 ——
            {
                var game = NewGame();
                var lianYue = game.CardManager.CreateCardInstance(Load("LC015_lianyueheyi"), 1);
                game.ZoneManager.MoveToHand(lianYue, 1);

                game.ZoneManager.MoveToGraveyard(lianYue, 1);

                Assert.AreEqual(CardZone.Graveyard, lianYue.CurrentZone,
                    "★『**已置入场中**』才保护：手牌里的永恒卡照常进墓地");
                Assert.IsTrue(GraveyardHas(game, 1, "LC015_lianyueheyi"));
            }
        }

        // ==================== ③ 免付费 ＋ 免忠诚 ====================

        /// <summary>
        /// 江莲封印在其上 ⇒ 法术牌**免付费且免忠诚**（本例刻意让忠诚不满足）。
        /// ★负例：去掉 `PlayCard` 的 `freeByLianYue` ⇒ 第一条红；只免费用不跳忠诚 ⇒ 第一条同样红
        /// （费用能付、忠诚付不出 ⇒ 仍然打不出）。
        /// </summary>
        [Scenario("SCN-LC015-ADMISSION-EFFCE234A7") ]
        public void TestLC015_行为_封印江莲后法术牌免付费免忠诚()
        {
            var game = NewGame();
            GiveBloodAssets(game, 1, 8);          // 费用够付（鲜血），但【星空】忠诚为 0
            var spell = MakeStarSpell(game, 1);

            game.TurnManager.FirstPlayerId = 1;
            game.TurnManager.PriorityPlayerId = 1;
            game.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;
            AdvanceToMyActionStep(game, 1);

            Assert.IsFalse(game.PlayerManager.CanPayLoyalty(1, spell.PlayerTemplate),
                "前置：【星空】忠诚确实不足（本题只有鲜血资产）");

            // 没有莲月合一 ⇒ 打不出（基准）
            bool before = game.TurnManager.PlayCard(1, spell.UID);
            Assert.IsFalse(before, "★没有授权源 ⇒ 忠诚不足，打不出（基准不能假绿）");

            // 放上莲月合一 + 封江莲 ⇒ 免付费免忠诚
            var lianYue = AttachLianYue(game, 1);
            SealNamed(game, lianYue, "LC017_jianglian", 1);
            Assert.IsTrue(SorceryFreeCastRule.IsFreeCast(1, spell.PlayerTemplate, game.CardManager),
                "★判据：法术牌 + 江莲封印在莲月合一上 ⇒ 免付费免忠诚");

            bool ok = game.TurnManager.PlayCard(1, spell.UID);
            Assert.IsTrue(ok, "★免付费＋免忠诚 ⇒ 即使忠诚不足也能打出");
            Drain(game);
        }

        /// <summary>
        /// 边界：封的是**江月**（不是江莲）⇒ 不授权；受益卡必须是**法术/阴**（人类角色不享受）。
        /// ★负例：把 `HasSealedNamed` 的卡名写成江月、或去掉 `IsBeneficiary` ⇒ 对应断言红。
        /// </summary>
        [Scenario("SCN-LC015-ADMISSION-C1EA6377C5") ]
        public void TestLC015_行为_免付费的两条边界()
        {
            var game = NewGame();
            var spell = MakeStarSpell(game, 1);
            var lianYue = AttachLianYue(game, 1);
            SealNamed(game, lianYue, "LC016_jiangyue", 1);   // 封的是江月

            Assert.IsFalse(SorceryFreeCastRule.IsFreeCast(1, spell.PlayerTemplate, game.CardManager),
                "★封的是江月 ⇒ **不**提供『法术/阴牌免付费』（那条只认江莲）");

            // 换封江莲，但受益卡是「人类角色」⇒ 不享受
            SealNamed(game, lianYue, "LC017_jianglian", 1);
            var human = Probe("T_b7_human", "人类角色", CardCategory.Character, 2, 3, "人类");
            human.Colors.Add(CardColor.Red);
            Assert.IsFalse(SorceryFreeCastRule.IsFreeCast(1, human, game.CardManager),
                "★受益卡必须是**法术/阴**（子类别），人类角色不享受");
            Assert.IsTrue(SorceryFreeCastRule.IsFreeCast(1, spell.PlayerTemplate, game.CardManager),
                "对照：法术牌享受");
        }

        // ==================== ④ 准备步骤：墓地整组回手 ====================

        /// <summary>
        /// 江月封印其上 ⇒ 把墓地中**所有**法术/阴牌回手，非该类别的牌留着；墓地 0 张也不报错。
        /// ★负例：把 `Args[0]` 改成 `子类别:人类`（筛错）⇒ 第一条红；把「所有」改成「第一张」⇒ 第二条红。
        /// </summary>
        [Scenario("SCN-LC015-ADMISSION-E585799D47") ]
        public void TestLC015_行为_准备步骤回收墓地法术阴牌()
        {
            var game = NewGame();
            var lianYue = AttachLianYue(game, 1);
            var effect = Find(Load("LC015_lianyueheyi"), "LC015_6_ReturnSpellsOnPrepareStep");
            Assert.IsNotNull(effect);

            // 先验：条件不满足时（未封江月）判据为 false
            Assert.IsFalse(game.EffectEngine.EvaluateCondition("封印有", lianYue, null, null, 1, null, "江月"),
                "★未封江月 ⇒ 『若江月封印在其上』不成立");

            SealNamed(game, lianYue, "LC016_jiangyue", 1);
            Assert.IsTrue(game.EffectEngine.EvaluateCondition("封印有", lianYue, null, null, 1, null, "江月"),
                "★封了江月 ⇒ 前提成立");

            // 墓地：2 张法术/阴 + 1 张人类角色（不该被拿走）
            int handBefore = HandCount(game, 1);
            var s1 = game.CardManager.CreateCardInstance(
                Probe("T_b7_gv_spell1", "墓地法术一", CardCategory.Sorcery, 1, -1, "法术"), 1);
            var s2 = game.CardManager.CreateCardInstance(
                Probe("T_b7_gv_spell2", "墓地阴牌", CardCategory.Sorcery, 1, -1, "阴"), 1);
            var human = game.CardManager.CreateCardInstance(
                Probe("T_b7_gv_human", "墓地人类", CardCategory.Character, 1, 2, "人类"), 1);
            foreach (var c in new[] { s1, s2, human }) game.ZoneManager.MoveToGraveyard(c, 1);

            game.EffectEngine.ResolveEffect(effect, lianYue, null);

            Assert.AreEqual(handBefore + 2, HandCount(game, 1),
                "★『**所有**法术牌和阴牌』⇒ 两张一起回手（只拿一张＝把'所有'写成了'一张'）");
            Assert.IsTrue(HandCount(game, 1) >= 2);
            Assert.IsFalse(GraveyardHas(game, 1, "T_b7_gv_spell1"), "★法术一已离开墓地");
            Assert.IsFalse(GraveyardHas(game, 1, "T_b7_gv_spell2"), "★阴牌已离开墓地");
            Assert.IsTrue(GraveyardHas(game, 1, "T_b7_gv_human"),
                "★非『法术/阴』的牌留在墓地（筛选不能退化成'全拿'）");

            // 墓地清空后再结算一次：0 张是合法结果，不许炸
            game.EffectEngine.ResolveEffect(effect, lianYue, null);
            Assert.AreEqual(handBefore + 2, HandCount(game, 1), "★墓地已无命中牌 ⇒ 什么都不做（0 张合法）");
        }
    }
}
