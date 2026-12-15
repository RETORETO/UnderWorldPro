using System.Collections.Generic;
using System.Reflection;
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
    /// 【JZ 批 B3/B2·2026-11-10】鸣钟教派（毁灭地区组）＋ 国家机构（城市警察组）＋ 方碑序列首张。
    ///
    /// 本批引入/首次使用的引擎能力：
    ///  · **`ActionVerb.DestroyAll`**（新动词）：无条件消灭全场角色/暗藏者/附属——
    ///    与 `DestroyAllWithCostAtMost` 同源同口径，唯一差别是不按印刷费用筛；
    ///  · **`SacrificeChoice{"另一个角色"…}`**（`Args[0]` 前缀"另一个" ⇒ 候选排除来源自身）；
    ///  · **谓词「目标具有标志」**（分支判据，走 `BranchPredicate` 而非 `Predicate`）；
    ///  · **谓词「目标具有类别」**（动作级 `RequirePredicate`，读实例当前类别）；
    ///  · **`EffectData.PlayAreaSubCategory`**（"只能打出在城市地区"的打出合法性）。
    ///
    /// 每条用例注释里标了「负例」＝把哪个守卫改掉会让它变红（《测试规范》§10.3b：假绿唯一解法＝负例）。
    /// </summary>
    public class JZCardBatchB3Tests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/JZ/";

        // ==================== 夹具 ====================

        private static PlayerCardData Load(string fileName)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = ResourceLoader.Load<PlayerCardData>(Dir + fileName + ".tres");
            Assert.IsNotNull(tmpl, $"{fileName}.tres 应可加载");
            CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static GameInitializer NewGame(int areas = 2)
        {
            var game = new GameInitializer { DebugSeed = 20261110 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            game.TurnManager.PriorityPlayerId = 1;
            return game;
        }

        private static string FirstArea(GameInitializer game)
            => game.AreaManager.GetOrderedAreaUids()[0];

        private static PlayerCardData Probe(string uid, CardCategory cat = CardCategory.Character,
            int defense = 2, params string[] subs)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = "探针_" + uid,
                Cost = 0,
                CategoryFlag = cat,
                Strength = 1,
                Defense = defense,
            };
            foreach (var s in subs ?? System.Array.Empty<string>()) t.SubCategories.Add(s);
            t._effectsInjected = true;
            return t;
        }

        private static CardInstance OnField(GameInitializer game, PlayerCardData tmpl, int pid, string area)
        {
            var c = game.CardManager.CreateCardInstance(tmpl, pid);
            game.ZoneManager.MoveToArea(c, area, pid);
            return c;
        }

        private static EffectData FindEffect(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        /// <summary>把堆叠跑空（无视图时触发按收集顺序入栈但不自动结算）。</summary>
        private static void SettleAll(GameInitializer game)
        {
            var m = typeof(TurnManager).GetMethod("ResolveStackTop", BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.IsNotNull(m, "找不到 ResolveStackTop（改名了就更新本用例）");
            for (int guard = 0; guard < 40; guard++)
            {
                if (game.TurnManager.StackManagerRef == null || game.TurnManager.StackManagerRef.IsEmpty) return;
                m.Invoke(game.TurnManager, null);
            }
            Assert.IsTrue(false, "堆叠 40 轮仍未跑空（疑似触发死循环）");
        }

        private static int HandCount(GameInitializer game, int pid)
            => game.ZoneManager.GetZoneCards(CardZone.Hand, pid)?.Count ?? 0;

        private static System.Collections.Generic.List<CardInstance> AreaCards(GameInitializer game, string area)
            => game.ZoneManager.GetZoneCards(CardZone.AreaZone, 0, area)
               ?? new System.Collections.Generic.List<CardInstance>();

        // ==================== ① JZ037 结构 ====================

        /// <summary>
        /// JZ037 终焉「行动：消灭所有角色、暗藏者和附属，毁灭所有地区。」
        /// 两个动作**并列**（卡文用逗号，没有"然后"）⇒ 都不置 `ThenDependent`。
        /// 负例：把 `DestroyAll` 换回 `DestroyAllWithCostAtMost`（必须传一个假上限）⇒ 无 `$X` 时动作无效、全灭断言红。
        /// </summary>
        public void TestJZ037_结构()
        {
            var t = Load("JZ037_zhongyan");
            var e = FindEffect(t, "JZ037_1_DestroyAllThenAllAreas");
            Assert.IsNotNull(e, "JZ037 应有『全灭 + 毁灭所有地区』效果");
            Assert.AreEqual(EffectTiming.OnSorceryCast, e.Timing, "事务卡：打出即结算");
            Assert.AreEqual(TargetKind.None, e.Target?.Kind, "「所有」是集合词 ⇒ 不取目标");
            Assert.IsFalse(e.Target.NeedsSelection, "不弹目标选择窗");

            Assert.AreEqual(2, e.Actions.Count, "两个动作：消灭 + 毁灭");
            Assert.AreEqual(ActionVerb.DestroyAll, e.Actions[0].Verb, "动作①＝全灭（新动词）");
            Assert.AreEqual("角色、暗藏者和附属", e.Actions[0].Args[0], "卡文明写暗藏者，必须独立列入");
            Assert.AreEqual("任意", e.Actions[0].Args[1], "不限敌我");
            Assert.AreEqual(ActionVerb.DestroyArea, e.Actions[1].Verb, "动作②＝毁灭地区");
            Assert.AreEqual("所有", e.Actions[1].Args[0], "毁灭**所有**地区");
            Assert.IsFalse(e.Actions[1].ThenDependent, "卡文是逗号并列、不是「然后」⇒ 前一段失败不阻断");
        }

        // ==================== ② JZ037 行为：全灭 + 全场毁灭标志 ====================

        /// <summary>
        /// 双方角色 + 一个附属全部被消灭；每个地区各得一个毁灭标志。
        /// 负例：`DestroyAll` 的集合只扫 `AreaZone`（漏掉 `AttachedZone`）⇒ 附属那条红；
        /// 只扫本方 ⇒ 敌方角色那条红。
        /// </summary>
        public void TestJZ037_全灭并毁灭所有地区()
        {
            var game = NewGame(areas: 2);
            var areas = game.AreaManager.GetOrderedAreaUids();
            Assert.IsTrue(areas.Count >= 2, "前置：至少两个地区");

            var mine = OnField(game, Probe("JZ037_mine"), 1, areas[0]);
            var enemy = OnField(game, Probe("JZ037_enemy"), 2, areas[1]);
            var host = OnField(game, Probe("JZ037_host"), 2, areas[0]);
            var att = game.CardManager.CreateCardInstance(Probe("JZ037_att", CardCategory.Attachment), 2);
            att.IsAttached = true;
            att.AttachedTo = host;
            host.AttachedCards.Add(att);
            game.ZoneManager.MoveToAttachedZone(att, areas[0], 2);

            // 【判据关键】孤儿附属：直接躺在附属区、**没有宿主**。
            // 有宿主的附属会被"宿主死亡 → 附属连带进墓地"顺带带走，测不出 `DestroyAll` 到底扫没扫附属区；
            // 孤儿附属只能靠 `DestroyAll` 自己扫 `AttachedZone` 才会被消灭。
            var orphan = game.CardManager.CreateCardInstance(Probe("JZ037_orphan", CardCategory.Attachment), 2);
            game.ZoneManager.MoveToAttachedZone(orphan, areas[1], 2);
            Assert.AreEqual(CardZone.AttachedZone, orphan.CurrentZone, "前置：孤儿附属在附属区");

            var covert = OnField(game, ChoiceSpecTextSource.LoadByCardId("JC125"), 1, areas[0]);
            covert.SetCovert(true);
            var attachedCovert = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("JZ072"), 2);
            game.ZoneManager.AttachAndRegister(attachedCovert, null, areas[1]);
            attachedCovert.SetCovert(true);

            var e = FindEffect(Load("JZ037_zhongyan"), "JZ037_1_DestroyAllThenAllAreas");
            game.EffectEngine.ResolveEffect(e, mine, null, "");
            SettleAll(game);

            Assert.AreEqual(CardZone.Graveyard, mine.CurrentZone, "本方角色被消灭");
            Assert.AreEqual(CardZone.Graveyard, enemy.CurrentZone, "敌方角色也被消灭（不分敌我）");
            Assert.AreEqual(CardZone.Graveyard, att.CurrentZone, "附属也被消灭");
            Assert.AreEqual(CardZone.Graveyard, orphan.CurrentZone,
                "**无宿主**的孤儿附属也被消灭 ⇒ 证明真的扫了附属区（不是靠宿主死亡连带带走）");
            Assert.AreEqual(CardZone.Graveyard, host.CurrentZone, "宿主角色同样被消灭");
            Assert.AreEqual(CardZone.Graveyard, covert.CurrentZone, "终焉明确消灭争夺区暗藏者");
            Assert.AreEqual(CardZone.Graveyard, attachedCovert.CurrentZone, "终焉也消灭附属区暗藏者");

            foreach (var a in areas)
                Assert.IsTrue(game.AreaManager.IsAreaDestroyed(a), $"地区 {a} 应已放毁灭标志");
        }

        // ==================== ③ JZ043 结构 ====================

        /// <summary>
        /// JZ043 武装市民「公开 只能打出在城市地区。进场触发：放锁定标志；若已有锁定标志则改为造成1点伤害。」
        /// 关键：`PlayAreaSubCategory="城市"` ＋ `BranchPredicate`（**不是** `Predicate`——后者在收集阶段求值，
        /// 那时还没有目标，整条触发会被丢掉，JC004 踩过）。
        /// </summary>
        [Scenario("SCN-JZ043-KEYWORD-PUBLIC")]
        public void TestJZ043_结构()
        {
            var t = Load("JZ043_wuzhuangshimin");

            bool hasPublic = false;
            foreach (var e in t.EffectDataList) if (e?.EffectId == "JZ043_K_Public") hasPublic = true;
            Assert.IsTrue(hasPublic, "「公开」关键词效果在");

            var e1 = FindEffect(t, "JZ043_1_EnterLockOrDamage");
            Assert.IsNotNull(e1, "JZ043 应有进场触发");
            Assert.AreEqual(EffectTiming.EnterTrigger, e1.Timing, "进场触发");
            Assert.AreEqual("城市", e1.PlayAreaSubCategory, "「只能打出在城市地区」走 PlayAreaSubCategory");
            Assert.AreEqual("Always", e1.Condition?.Predicate, "门禁恒真（收集阶段不得按目标状态过滤）");
            Assert.AreEqual("目标具有标志", e1.Condition?.BranchPredicate, "二选一走**分支**谓词");
            Assert.AreEqual("锁定标志", e1.Condition?.Param, "分支判的标志＝锁定标志");
            Assert.AreEqual(1, e1.Condition.ElseBranch.Count, "「否则」分支＝放锁定标志（一个动作）");
            Assert.AreEqual(ActionVerb.PlaceCounter, e1.Condition.ElseBranch[0].Verb, "否则分支放标志");
            Assert.AreEqual(1, e1.Actions.Count, "成立分支只有一个动作");
            Assert.AreEqual(ActionVerb.DealDamage, e1.Actions[0].Verb, "已有锁定标志 ⇒ 改为造成伤害");
            Assert.AreEqual("1", e1.Actions[0].Args[0], "1 点伤害");
            Assert.IsTrue(e1.Target.IsLocalZone, "目标限本地区");
            Assert.IsTrue(e1.Target.CanTargetSelf, "卡文未写「另一个」⇒ 可指定自己");
        }

        // ==================== ④ JZ043 行为：两条分支各走一次 ====================

        /// <summary>
        /// 同一张效果对两个不同目标求值：
        ///  · 目标身上**没有**锁定标志 ⇒ 走 `ElseBranch`，放 1 个锁定标志、伤害仍为 0；
        ///  · 目标身上**已有**锁定标志 ⇒ 走 `Actions`，造成 1 点伤害、标志数不变（不是"再放一个"）。
        /// 负例：把 `BranchPredicate` 改成 `Predicate` ⇒ 前半条在收集阶段被丢（手工 ResolveEffect 仍能红，因为分支不再生效，
        /// 两条断言会同时落到"放标志"分支）。把 `Param` 写成"锁定标记"以外的错名 ⇒ 已有标志那条红（别名已双向兜底）。
        /// </summary>
        public void TestJZ043_无标志放标志_有标志造成伤害()
        {
            var game = NewGame();
            var area = FirstArea(game);
            var e = FindEffect(Load("JZ043_wuzhuangshimin"), "JZ043_1_EnterLockOrDamage");

            var clean = OnField(game, Probe("JZ043_clean"), 2, area);
            game.EffectEngine.ResolveEffect(e, clean, clean, area);
            Assert.AreEqual(1, clean.Counters != null && clean.Counters.ContainsKey("锁定标志") ? clean.Counters["锁定标志"] : 0,
                "目标本来没有锁定标志 ⇒ 放一个");
            Assert.AreEqual(0, clean.Damage, "放标志分支**不**造成伤害");

            var marked = OnField(game, Probe("JZ043_marked"), 2, area);
            game.CardManager.AddCounter(marked, "锁定标志", 1);
            game.EffectEngine.ResolveEffect(e, marked, marked, area);
            Assert.AreEqual(1, marked.Counters != null && marked.Counters.ContainsKey("锁定标志") ? marked.Counters["锁定标志"] : 0,
                "已有锁定标志 ⇒ **不再增加**（改为伤害）");
            Assert.AreEqual(1, marked.Damage, "已有锁定标志 ⇒ 改为造成 1 点伤害");
        }

        // ==================== ⑤ JZ044 结构 ====================

        /// <summary>
        /// JZ044 洛杉矶巡警「公开 护卫1 只能打出在城市地区。进场触发：目标罪犯角色翻面为暗藏者，然后抓一张牌。」
        /// 负例：`Draw` 去掉 `ThenDependent` ⇒ 翻面失败时仍会抓牌（本用例的结构断言红）。
        /// </summary>
        public void TestJZ044_结构()
        {
            var t = Load("JZ044_luoshanjixunjing");
            var e = FindEffect(t, "JZ044_1_EnterLatentCriminalThenDraw");
            Assert.IsNotNull(e, "JZ044 应有进场触发");
            Assert.AreEqual("城市", e.PlayAreaSubCategory, "只能打出在城市地区");
            Assert.IsTrue(e.Target.IsLocalZone, "目标限本地区");
            Assert.IsTrue(e.Target.Restrictions.Contains(TargetRestriction.CurrentSubCategory),
                "「罪犯角色」按**实例当前类别**筛");
            Assert.AreEqual("罪犯", e.Target.Param, "子类别＝罪犯");
            Assert.AreEqual(2, e.Actions.Count, "两个动作：翻面 + 抓牌");
            Assert.AreEqual(ActionVerb.Latent, e.Actions[0].Verb, "翻面为暗藏者");
            Assert.AreEqual(ActionVerb.Draw, e.Actions[1].Verb, "然后抓一张牌");
            Assert.IsTrue(e.Actions[1].ThenDependent, "卡文「**然后**抓一张牌」⇒ 从属段");
        }

        // ==================== ⑥ JZ044 行为：翻面 + 抓牌 ====================

        /// <summary>
        /// 罪犯角色被翻面为暗藏者，且控制者抓一张牌。
        /// 负例：把 `Latent` 换成 `Uncover`（对正面卡是空操作）⇒ 翻面断言红；
        /// 把 `Draw` 的 `ThenDependent` 去掉 **不**影响本用例（这是正例）=&gt; 该守卫的判别力由 ⑤ 的结构断言覆盖。
        /// </summary>
        public void TestJZ044_罪犯翻面并抓牌()
        {
            var game = NewGame();
            var area = FirstArea(game);
            var e = FindEffect(Load("JZ044_luoshanjixunjing"), "JZ044_1_EnterLatentCriminalThenDraw");

            var crook = OnField(game, Probe("JZ044_crook", subs: "罪犯"), 2, area);
            Assert.IsFalse(crook.IsCovert, "前置：目标是正面角色");

            // 来源传巡警自己（玩家1 的手牌/场上都行，这里用一张探针当来源）——
            // 抓牌者＝**来源卡控制者**，与本效果的目标是谁无关。
            var cop = OnField(game, Probe("JZ044_cop"), 1, area);
            int hand0 = HandCount(game, 1);
            int enemyHand0 = HandCount(game, 2);
            game.EffectEngine.ResolveEffect(e, cop, crook, area);
            SettleAll(game);

            Assert.IsTrue(crook.IsCovert, "罪犯角色被翻面为暗藏者");
            Assert.AreEqual(hand0 + 1, HandCount(game, 1), "抓牌者是来源控制者（玩家1）");
            Assert.AreEqual(enemyHand0, HandCount(game, 2), "目标角色的控制者不抓牌");
        }

        // ==================== ⑦ JZ060 死亡触发生成指示物 ====================

        /// <summary>
        /// JZ060 时空宿主「死亡触发：在本地区生成一个梦魇角色指示物。」
        /// 关键：落点写 `"目标地区"`（＝触发条目里的死亡地快照 `SourceAreaAtTrigger`），
        /// **不能**写 `"本地区"`——那时来源卡已进墓地、`ZoneDetailId` 已清空，会 fail-closed。
        /// 负例：`Args[2]` 改成 `"本地区"` ⇒ 本用例红（指示物一个都不会生成）。
        /// </summary>
        [Scenario("SCN-JZ060-LOCAL-DEATH-NIGHTMARE")]
        public void TestJZ060_死亡在本地区生成梦魇()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            string here = areas[0];
            string elsewhere = areas.Count > 1 ? areas[1] : here;

            var host = OnField(game, Load("JZ060_shikongsuzhu"), 1, here);
            int beforeHere = AreaCards(game, here).Count;
            int beforeElse = AreaCards(game, elsewhere).Count;

            game.CardManager.DestroyInstance(host);      // 死亡触发收集 → 入栈
            SettleAll(game);

            var after = AreaCards(game, here);
            Assert.AreEqual(beforeHere, after.Count, "死掉的那张已经离场，本地区卡数应回到原值（指示物补上后仍是原值）");
            bool found = false;
            foreach (var c in after)
                if (c != null && (c.PlayerTemplate?.UID ?? "").Contains("TK005")) found = true;
            Assert.IsTrue(found, "本地区应生成一个梦魇（TK005）指示物角色");
            Assert.AreEqual(beforeElse, AreaCards(game, elsewhere).Count, "别的地区不该多出东西");
        }

        // ==================== ⑧ JZ019 移动 + 条件授予 ====================

        /// <summary>
        /// JZ019 阿卡迪亚之桥「行动：将目标本方角色移动到目标地区，然后若该角色是仙灵，则其获得［黑刀］直到回合结束。」
        /// 负例：把动作级 `RequirePredicate` 去掉 ⇒ 非仙灵也会拿到黑刀（第二条断言红）；
        /// 把 `Args={"目标"}` 改成 `"自身"` ⇒ 移动的是来源卡而不是目标（第一条断言红）。
        /// </summary>
        public void TestJZ019_移动后仙灵才获得黑刀()
        {
            var game = NewGame(areas: 2);
            var areas = game.AreaManager.GetOrderedAreaUids();
            var e = FindEffect(Load("JZ019_akadiyazhiqiao"), "JZ019_1_MoveFriendlyThenBlackBlade");
            Assert.IsTrue(e.NeedsAreaTarget, "「目标地区」＝移动落点");

            var fairy = OnField(game, Probe("JZ019_fairy", subs: "仙灵"), 1, areas[0]);
            var plain = OnField(game, Probe("JZ019_plain", subs: "人类"), 1, areas[0]);

            game.EffectEngine.ResolveEffect(e, fairy, fairy, areas[1]);
            Assert.AreEqual(areas[1], fairy.ZoneDetailId, "角色被移动到目标地区");
            Assert.IsTrue(fairy.HasIcon("黑刀"), "仙灵角色获得［黑刀］");

            game.EffectEngine.ResolveEffect(e, plain, plain, areas[1]);
            Assert.AreEqual(areas[1], plain.ZoneDetailId, "非仙灵角色同样被移动");
            Assert.IsFalse(plain.HasIcon("黑刀"), "非仙灵角色**不**获得［黑刀］（动作级条件拦下）");
        }

        // ==================== ⑨ JZ003 结构（旁观进场触发 + 闪烁） ====================

        /// <summary>
        /// JZ003 雪鸮信使「不能被装备结附 进场触发：预测1。 触发：每当一个敌方非人类角色进入本地区时，
        /// 你可以支付1，然后令雪鸮信使闪烁。」
        /// 负例：去掉 `EventCardRelation="敌方"` ⇒ 本方角色进场也会触发；
        /// 去掉 `EventCardSameAreaAsSelf` ⇒ 别处进场也会触发；
        /// `OptionalPayCost` 写成 0 ⇒ "你可以支付1"退化成白送闪烁。
        /// </summary>
        [Scenario("SCN-JZ003-KEYWORD-NO-EQUIP-ATTACH")]
        public void TestJZ003_结构()
        {
            var t = Load("JZ003_xuexiaoxinshi");

            bool hasNoAttach = false;
            foreach (var e in t.EffectDataList) if (e?.EffectId == "JZ003_K_CannotBeAttached") hasNoAttach = true;
            Assert.IsTrue(hasNoAttach, "「不能被装备结附」在");

            var predict = FindEffect(t, "JZ003_1_EnterPredict1");
            Assert.IsNotNull(predict, "进场触发：预测1");
            Assert.AreEqual(ActionVerb.Predict, predict.Actions[0].Verb, "预测动词");
            Assert.AreEqual("1", predict.Actions[0].Args[0], "预测1");

            var trig = FindEffect(t, "JZ003_2_EnemyNonHumanEntersPayFlicker");
            Assert.IsNotNull(trig, "旁观进场触发在");
            Assert.AreEqual(EffectTiming.EnterTriggerOther, trig.Timing, "「每当**一个**…角色进入」＝旁观进场");
            Assert.AreEqual("敌方", trig.EventCardRelation, "只对敌方进场触发");
            Assert.IsTrue(trig.EventCardSameAreaAsSelf, "只对进入**本地区**触发");
            Assert.IsTrue(trig.EventCardFilter != null && trig.EventCardFilter.Contains("!子类别:人类"),
                "「非人类」＝检索筛选的段取反写法");
            Assert.AreEqual(1, trig.OptionalPayCost, "「你可以支付1」＝发动时的可选固定费用");
            Assert.IsFalse(trig.Forced, "有「你可以」⇒ 非强制");
            Assert.AreEqual(1, trig.Actions.Count, "支付后只有一个动作");
            Assert.AreEqual(ActionVerb.Flicker, trig.Actions[0].Verb, "「令雪鸮信使闪烁」＝Flicker");
        }

        // ==================== ⑩ JZ034 结构（"另一个"与并列的"然后"） ====================

        /// <summary>
        /// JZ034 猪猡以自帕帕洛特「领袖 进场触发：牺牲另一个本地区的角色，然后毁灭本地区。」
        /// 负例：把 `Args[0]` 从 `"另一个角色"` 改成 `"角色"` ⇒ 可以牺牲自己（"另一个"失效）。
        /// 负例：`DestroyArea` 去掉 `ThenDependent` ⇒ 牺牲没做成也会毁灭。
        /// </summary>
        [Scenario("SCN-JZ034-KEYWORD-LEADER")]
        public void TestJZ034_结构()
        {
            var t = Load("JZ034_zhujiyizipapaluote");

            bool hasLeader = false;
            foreach (var e in t.EffectDataList) if (e?.EffectId == "JZ034_K_Leader") hasLeader = true;
            Assert.IsTrue(hasLeader, "「领袖」关键词在");

            var e1 = FindEffect(t, "JZ034_1_EnterSacrificeOtherThenDestroyArea");
            Assert.IsNotNull(e1, "进场触发在");
            Assert.IsFalse(e1.Forced, "普通进场触发可以放弃");
            Assert.AreEqual(2, e1.Actions.Count, "两个动作：牺牲 + 毁灭");
            Assert.AreEqual(ActionVerb.SacrificeChoice, e1.Actions[0].Verb, "牺牲由自己选（不是对手选）");
            Assert.AreEqual("另一个角色", e1.Actions[0].Args[0], "「**另一个**」＝候选排除来源自身");
            Assert.AreEqual("本地区", e1.Actions[0].Args[2], "限本地区");
            Assert.AreEqual(ActionVerb.DestroyArea, e1.Actions[1].Verb, "毁灭本地区");
            Assert.AreEqual("本地区", e1.Actions[1].Args[0], "对象＝本地区");
            Assert.IsTrue(e1.Actions[1].ThenDependent, "卡文「**然后**毁灭本地区」⇒ 从属段");
        }

        // ==================== ⑪ JZ034 行为：「另一个」真的排除自身 ====================

        /// <summary>
        /// 「牺牲**另一个**本地区的角色」：本地区只有"自己 + 另一个"两张时，
        /// 候选池里**只能有那个"另一个"**，牺牲落地后来源自己必须还在场。
        ///
        /// 负例判别力：把 `SacrificeChoice` 的 `Args[0]` 写回 `"角色"`（不含"另一个"）⇒
        /// 来源自己进候选池，无 UI 兜底取 `candidates[0]`（先建的那张＝来源自己）⇒ 本条红。
        /// </summary>
        public void TestJZ034_牺牲排除自身()
        {
            var game = NewGame();
            var area = FirstArea(game);
            var e = FindEffect(Load("JZ034_zhujiyizipapaluote"), "JZ034_1_EnterSacrificeOtherThenDestroyArea");

            // 来源先建（因此 `GetAllInstances` 顺序里它在前——兜底若没排除自身就会选中它）
            var self = OnField(game, Probe("JZ034_self"), 1, area);
            var other = OnField(game, Probe("JZ034_other"), 1, area);

            game.EffectEngine.ResolveEffect(e, self, null, area);
            SettleAll(game);

            Assert.AreEqual(CardZone.AreaZone, self.CurrentZone, "「**另一个**」⇒ 来源自己不能被牺牲，仍在场");
            Assert.AreEqual(CardZone.Graveyard, other.CurrentZone, "被牺牲的是那个「另一个」角色");
            Assert.IsTrue(game.AreaManager.IsAreaDestroyed(area), "「然后毁灭本地区」照常落地");
        }

        // ==================== ⑫ JZ032 已毁灭地区才获得黑星 ====================

        /// <summary>
        /// JZ032 癫狂的先知「持续：**若位于已毁灭的地区**，则获得［黑星］［黑星］和声望。」
        ///
        /// 三个判别点：
        ///  · 前提是**持续前提**（`PrereqKind.SelfAreaDestroyed`），地区没毁灭时一个都不给；
        ///  · 毁灭**之后立刻**生效——`DestroyArea` 收尾主动重算持续前提（`AreaManager.AddDestroyMark`
        ///    只改标志、不重算），否则会"标志放上了、属性没变"；
        ///  · ［黑星］两个通道都要有：`HasIcon` 真 **且** `GetAttribute("势力")` == 2
        ///    （只写 Icon 的写法会"图标在、势力没加"，JC045 踩过）。
        ///
        /// 负例：把 `PrereqSpec` 去掉 ⇒ 第一条断言红（未毁灭就有黑星）；
        /// 删掉 `DestroyArea` 里的 `ReevaluatePrereqs` ⇒ 第三条断言红（毁灭后仍没有）。
        /// </summary>
        public void TestJZ032_已毁灭地区才获得黑星()
        {
            var game = NewGame();
            var area = FirstArea(game);
            var prophet = OnField(game, Load("JZ032_diankuangdexianzhi"), 1, area);

            Assert.IsFalse(prophet.HasIcon("黑星"), "前置：地区未毁灭 ⇒ 没有［黑星］");
            Assert.AreEqual(0, prophet.GetAttribute("势力"), "前置：地区未毁灭 ⇒ 势力 0");
            Assert.IsFalse(prophet.HasKeyword("声望"), "前置：地区未毁灭 ⇒ 没有声望");

            // 走真实的毁灭动词（它才是"毁灭之后立刻重算"的落点）
            var destroyArea = new EffectData
            {
                EffectId = "T_JZ032_destroy_here",
                Timing = EffectTiming.OnSorceryCast,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.DestroyArea, Args = new Array<string> { "本地区" } },
                },
            };
            game.EffectEngine.ResolveEffect(destroyArea, prophet, null, area);

            Assert.IsTrue(game.AreaManager.IsAreaDestroyed(area), "前置：本地区已被毁灭");
            Assert.IsTrue(prophet.HasIcon("黑星"), "已毁灭 ⇒ 获得［黑星］图标");
            Assert.AreEqual(2, prophet.GetAttribute("势力"), "两个［黑星］＝势力 +2（图标通道之外必须还有数值通道）");
            Assert.IsTrue(prophet.HasKeyword("声望"), "并同时获得「声望」关键字");
        }

        // ==================== ⑬ JZ050 现身检索进墓 ====================

        /// <summary>
        /// JZ050 木血食尸鬼「现身触发：从你的牌库中寻找一张【死】领域的角色牌，将该牌置于你的墓地，然后洗牌。」
        ///
        /// 关键判读：筛选**必须写"死亡"**——`DeckSearchFilter.TryParseDomain` 只认
        /// 心灵/神圣/星空/**死亡**/鲜血 这五个全名，照卡面写"死"会 fail-closed 一条都搜不到。
        /// 负例：把筛选改成 `领域:死` ⇒ 检索动作找不到候选（本用例的结构断言先红）。
        /// </summary>
        public void TestJZ050_结构()
        {
            var t = Load("JZ050_muxueshishigui");
            var e = FindEffect(t, "JZ050_1_UncoverSearchDeathToGraveyard");
            Assert.IsNotNull(e, "JZ050 应有现身触发");
            Assert.AreEqual(EffectTiming.UncoverTrigger, e.Timing, "「**现身**触发」");
            Assert.AreEqual(1, e.Actions.Count, "只有一个动作（检索本身含洗牌）");
            Assert.AreEqual(ActionVerb.Search, e.Actions[0].Verb, "检索");

            var args = e.Actions[0].Args;
            Assert.IsTrue(args[0].Contains("领域:死亡"), "【死】领域必须写成「死亡」（全名）");
            Assert.IsTrue(args[0].Contains("类别:角色"), "只找角色牌");
            Assert.AreEqual("墓地", args[1], "去向＝墓地（不是手牌）");
            Assert.AreEqual("1", args[6], "恰好一张");
        }

        // ==================== ⑭ JZ015 结构（秘社组织双门禁） ====================

        /// <summary>
        /// JZ015 仙王奥伯龙「领袖 灵体 持续：若你的秘社为盛夏王廷，则你正面打出仙灵牌的费用减少2。
        /// 触发：若你的秘社为凛冬王廷，则每当一个本方仙灵角色死亡时，抓一张牌。」
        ///
        /// 两条效果**各带一个秘社门禁、且入口不同**：持续那条走 `PrereqKind.CouncilName`
        /// （持续前提），触发那条走条件谓词「本方秘社名称」（收集阶段）。两者判据同源（都读秘社
        /// **当前有效面的 `CardName`**）但不可合并。
        ///
        /// ⚠ 2026-11-27 修正：本用例原先断言的是 `CouncilOrganization` 与「秘社组织」——那是**组织名**口径
        /// （盛夏王廷 `MSJZ02` 与凛冬王廷 `ZHMSJZ02` 的组织都是「仙灵」），牌名喂进去永不命中，
        /// 两条门禁实际静默失效。现在只锁"牌名口径"这件事本身，行为正确性由
        /// `TestJZ015_真实盛夏与凛冬的两个能力分别生效` 证明。
        ///
        /// 负例：把减费的 `CostScope` 写成 `"现身"` ⇒ 打出通道不再减免（本用例断言红）；
        /// 把 `PerTurn` 留成缺省 true ⇒ 变成"每回合只能用一次的减费"（卡文没有这个限制）。
        /// </summary>
        public void TestJZ015_结构()
        {
            var t = Load("JZ015_xianwangaobolong");

            bool hasLeader = false, hasSpirit = false;
            foreach (var e in t.EffectDataList)
            {
                if (e?.EffectId == "JZ015_K_Leader") hasLeader = true;
                if (e?.EffectId == "JZ015_K_Spirit") hasSpirit = true;
            }
            Assert.IsTrue(hasLeader, "「领袖」在");
            Assert.IsTrue(hasSpirit, "「灵体」在（没有工厂方法，走持续关键字授予）");

            var discount = FindEffect(t, "JZ015_1_SummerCourtFairyDiscount");
            Assert.IsNotNull(discount, "盛夏王廷减费那条在");
            Assert.AreEqual(EffectTiming.Continuous, discount.Timing, "持续效果");
            Assert.AreEqual(PrereqKind.CouncilName, discount.PrereqSpec?.Kind,
                "门禁＝秘社**牌名**（持续前提）；用 CouncilOrganization 比组织名会永不命中");
            Assert.AreEqual("盛夏王廷", discount.PrereqSpec?.Param, "盛夏王廷");
            Assert.IsNotNull(discount.ContinuousCostMod, "带费用修正");
            Assert.AreEqual(2, discount.ContinuousCostMod.Amount, "减少 2");
            Assert.AreEqual("打出", discount.ContinuousCostMod.CostScope, "只减**打出**通道（不串到付费现身）");
            Assert.IsFalse(discount.ContinuousCostMod.PerTurn, "整回合不限张数（不是每回合一次）");
            Assert.IsTrue(discount.ContinuousCostMod.Filter.Contains("仙灵"), "只减仙灵牌");

            var deathDraw = FindEffect(t, "JZ015_2_WinterCourtFairyDeathDraw");
            Assert.IsNotNull(deathDraw, "凛冬王廷抓牌那条在");
            Assert.AreEqual(EffectTiming.OnCardDied, deathDraw.Timing, "死亡触发");
            Assert.AreEqual("本方秘社名称", deathDraw.Condition?.Predicate,
                "门禁＝秘社**牌名**（条件谓词）；用「秘社组织」比组织名会永不命中");
            Assert.AreEqual("凛冬王廷", deathDraw.Condition?.Param, "凛冬王廷");
            Assert.AreEqual("本方", deathDraw.EventCardRelation, "只认本方仙灵的死亡");
            Assert.IsTrue(deathDraw.EventCardFilter.Contains("仙灵"), "事件卡须是仙灵");
            Assert.AreEqual(ActionVerb.Draw, deathDraw.Actions[0].Verb, "抓一张牌");
        }

        // ==================== ⑮ JZ015 真实行为（2026-11-27 反馈核查） ====================

        /// <summary>
        /// JZ015 的两条秘社门禁**原先都在比组织名**（盛夏王廷 `MSJZ02` 与凛冬王廷 `ZHMSJZ02`
        /// 的组织都是「仙灵」），而卡文写的是**牌名** ⇒ 两条永不命中、减费与死亡抓牌双双**静默失效**。
        ///
        /// 本用例从**实际首面**建局，按卡文逐句验：盛夏减 2 且不限张数／非仙灵与非正面通道不减免／
        /// 只减本方；转面成凛冬后减费立即撤销、再转回盛夏恢复；凛冬下本方仙灵死亡真实入栈抓 1，
        /// 敌方仙灵与非仙灵死亡都不触发。
        /// 红证：把 `PrereqKind.CouncilName` 改回 `CouncilOrganization`（或谓词改回「秘社组织」）
        /// ⇒ 减费断言与抓牌断言分别红。
        /// </summary>
        [Scenario("SCN-JZ015-COURT-NAMED-PREREQ")]
        public void TestJZ015_真实盛夏与凛冬的两个能力分别生效()
        {
            var game = JzWmFixture.Game();
            var summer = ChoiceSpecTextSource.LoadCouncilByCardId("MSJZ02");
            Assert.IsTrue(game.EffectEngine.ReplaceCouncil(1, summer), "盛夏面秘社就位");
            var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            Assert.AreEqual("盛夏王廷", council.CouncilTemplate.CardName, "首面＝盛夏王廷");
            Assert.AreEqual("仙灵", council.CouncilTemplate.Organization,
                "★前提：这张面的**组织名**是「仙灵」，与牌名不同——旧声明把牌名喂给组织名口径，必然永不命中");

            JzWmFixture.Field(game, Load("JZ015_xianwangaobolong"));
            JzWmFixture.Settle(game);

            // ---------- ① 盛夏：正面打出的仙灵牌各减 2（不限张数） ----------
            var fae1 = game.CardManager.CreateCardInstance(Probe("fae1", subs: "仙灵"), 1);
            var fae2 = game.CardManager.CreateCardInstance(Probe("fae2", subs: "仙灵"), 1);
            var human = game.CardManager.CreateCardInstance(Probe("human", subs: "人类"), 1);

            Assert.AreEqual(2, game.EffectEngine.GetCostModification(1, fae1, "fae1", "", "打出"),
                "★盛夏王廷：仙灵牌正面打出减 2（旧声明下这里是 0）");
            Assert.AreEqual(2, game.EffectEngine.GetCostModification(1, fae2, "fae2", "", "打出"),
                "★第二张同样减 2（卡文不限张数，不是每回合一次）");
            Assert.AreEqual(0, game.EffectEngine.GetCostModification(1, human, "human", "", "打出"),
                "非仙灵不减");
            Assert.AreEqual(0, game.EffectEngine.GetCostModification(1, fae1, "fae1", "", "现身"),
                "付费现身通道不被减免（CostScope=打出）");
            Assert.AreEqual(0, game.EffectEngine.GetCostModification(2, fae1, "fae1", "", "打出"),
                "只减本方（对手的仙灵不减）");

            // ---------- ② 转面成凛冬王廷 ⇒ 盛夏减费撤销 ----------
            Assert.IsTrue(game.CardManager.TransformCard(council), "盛夏 → 凛冬（同一实例换面）");
            Assert.AreEqual("凛冬王廷", council.CouncilTemplate.CardName, "转面后当前面牌名");
            Assert.AreEqual("仙灵", council.CouncilTemplate.Organization, "组织名不变（仍是仙灵）");
            Assert.AreEqual(0, game.EffectEngine.GetCostModification(1, fae1, "fae1", "", "打出"),
                "★换面后盛夏减费立即撤销");

            // ---------- ③ 凛冬：本方仙灵死亡 → 抓 1 ----------
            for (int i = 0; i < 3; i++)
                game.ZoneManager.MoveToDeckTop(
                    game.CardManager.CreateCardInstance(Probe("deck" + i), 1), 1, true);

            var friendlyFae = JzWmFixture.Field(game, Probe("dead-fae", subs: "仙灵"));
            int handBefore = game.CardManager.GetHandCardsByOwner(1).Count;
            game.CardManager.DestroyInstance(friendlyFae);
            JzWmFixture.Settle(game);
            Assert.AreEqual(handBefore + 1, game.CardManager.GetHandCardsByOwner(1).Count,
                "★凛冬王廷：本方仙灵角色死亡 → 抓一张（旧声明下这里是 +0）");

            var enemyFae = JzWmFixture.Field(game, Probe("enemy-fae", subs: "仙灵"), 2);
            int handAfterFriendly = game.CardManager.GetHandCardsByOwner(1).Count;
            game.CardManager.DestroyInstance(enemyFae);
            JzWmFixture.Settle(game);
            Assert.AreEqual(handAfterFriendly, game.CardManager.GetHandCardsByOwner(1).Count,
                "敌方仙灵死亡不抓（EventCardRelation=本方）");

            var friendlyHuman = JzWmFixture.Field(game, Probe("dead-human", subs: "人类"));
            int handAfterEnemy = game.CardManager.GetHandCardsByOwner(1).Count;
            game.CardManager.DestroyInstance(friendlyHuman);
            JzWmFixture.Settle(game);
            Assert.AreEqual(handAfterEnemy, game.CardManager.GetHandCardsByOwner(1).Count,
                "本方非仙灵死亡不抓（事件卡须是仙灵）");

            // ---------- ④ 转回盛夏 ⇒ 减费恢复 ----------
            Assert.IsTrue(game.CardManager.TransformCard(council), "凛冬 → 盛夏（第二次转变变回）");
            Assert.AreEqual("盛夏王廷", council.CouncilTemplate.CardName, "回退后牌名");
            Assert.AreEqual(2, game.EffectEngine.GetCostModification(1, fae1, "fae1", "", "打出"),
                "★回退成盛夏后减费恢复（持续前提随当前面重算）");
        }

        [Scenario("SCN-JZ015-WINTER-DEATH-BEFORE-SUMMER")]
        public void TestJZ015_凛冬牺牲奥伯龙并转回盛夏后仍抓牌()
        {
            var game = BtFixture.Game();
            Assert.IsTrue(game.EffectEngine.ReplaceCouncil(1, ChoiceSpecTextSource.LoadCouncilByCardId("MSJZ02")));
            var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            var oberon = JzWmFixture.Field(game, Load("JZ015_xianwangaobolong"));
            var fairy = Probe("winter-court-fairy", subs: "仙灵");
            var others = new List<CardInstance>();
            for (int i = 0; i < 3; i++) others.Add(JzWmFixture.Field(game, fairy));
            game.TurnManager.TryEvaluateStateTriggers();
            BtFixture.AssertStacked(game, council);
            JzWmFixture.Settle(game);
            Assert.AreEqual("凛冬王廷", council.CouncilTemplate.CardName);
            foreach (var other in others) game.ZoneManager.MoveToHand(other, 1);

            var draw = game.CardManager.CreateCardInstance(Probe("winter-court-draw"), 1);
            game.ZoneManager.MoveToDeckTop(draw, 1);
            game.TurnManager.EmitPoints.OnTurnStarted();
            BtFixture.AssertStacked(game, council);
            JzWmFixture.Invoke(game, "ResolveStackTop");
            Assert.AreEqual(CardZone.Graveyard, oberon.CurrentZone, "凛冬王廷选择牺牲最后一位角色奥伯龙");
            Assert.AreEqual("盛夏王廷", council.CouncilTemplate.CardName, "同一准备触发随后转回盛夏");
            BtFixture.AssertStacked(game, oberon);
            Assert.AreEqual(CardZone.Deck, draw.CurrentZone, "奥伯龙的触发仍待结算");

            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Hand, draw.CurrentZone, "死亡时的凛冬门禁已满足，原触发席抓牌");
        }

        /// <summary>
        /// 【JZ015·2026-11-28】**实扣证据**：减费必须落在**真实支付**上，不是只体现在查询值里。
        ///
        /// 上面那条用例断言的是 `GetCostModification`（查询通道）。"查得到"与"扣得少"是两件事：
        /// 支付路径若没消费同一条修正（或按印刷费用扣款），查询仍然为 2 而余额按原价减少。
        /// 本用例逐笔核对 `AvailableMana` 的实际变化，并覆盖三个**不享受**的入口
        /// （非仙灵、付费现身、转凛冬后的背面/另一面），最后保留凛冬死亡抓牌回归。
        ///
        /// 判别力：把 `CostScope` 写成 `"现身"` 或把减费改成"只查不扣" ⇒ 第一、二段红；
        /// 把 `PrereqKind.CouncilName` 改回 `CouncilOrganization` ⇒ 全段按原价扣（红）。
        /// </summary>
        [Scenario("SCN-JZ015-PLAY-ACTUAL-PAY")]
        public void TestJZ015_正面仙灵真实打出扣减二且转面撤销()
        {
            var game = JzWmFixture.Game();
            var summer = ChoiceSpecTextSource.LoadCouncilByCardId("MSJZ02");
            Assert.IsTrue(game.EffectEngine.ReplaceCouncil(1, summer), "盛夏面秘社就位");
            var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            Assert.AreEqual("盛夏王廷", council.CouncilTemplate.CardName, "前置：首面＝盛夏王廷");
            JzWmFixture.Field(game, Load("JZ015_xianwangaobolong"));
            JzWmFixture.Settle(game);

            game.TurnManager.FirstPlayerId = 1;
            game.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;
            game.TurnManager.PriorityPlayerId = 1;
            game.PlayerManager.GrantTemporaryMana(1, 40);
            string area = JzWmFixture.Area(game, 0);

            CardInstance HandCard(string id, int cost, bool fairy)
            {
                var tmpl = Probe(id, CardCategory.Character, 2, fairy ? "仙灵" : "人类");
                tmpl.Cost = cost;
                var c = game.CardManager.CreateCardInstance(tmpl, 1);
                game.ZoneManager.MoveToHand(c, 1);
                return c;
            }

            // ① 第一张仙灵：印刷 4 ⇒ 实付 2
            var fae1 = HandCard("jz15_fae1", 4, true);
            int before = game.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, fae1.UID, area, null), "仙灵牌应能正面打出");
            Assert.AreEqual(before - 2, game.PlayerManager.GetAvailableMana(1),
                "★盛夏王廷：印刷 4 费实付 2（不是只查得到、扣款仍按 4）");
            JzWmFixture.Settle(game);

            // ② 第二张同样减 2（卡文不限张数）
            var fae2 = HandCard("jz15_fae2", 4, true);
            before = game.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, fae2.UID, area, null), "第二张仙灵牌");
            Assert.AreEqual(before - 2, game.PlayerManager.GetAvailableMana(1),
                "★第二张同样实付 2（整回合不限张数）");
            JzWmFixture.Settle(game);

            // ③ 非仙灵：全额
            var human = HandCard("jz15_human", 4, false);
            before = game.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, human.UID, area, null), "非仙灵牌");
            Assert.AreEqual(before - 4, game.PlayerManager.GetAvailableMana(1),
                "★非仙灵不减免：实付 4");
            JzWmFixture.Settle(game);

            // ④ 付费现身（暗藏者翻面）走的是"现身"通道 ⇒ 不减免
            var covertTmpl = Probe("jz15_covert", CardCategory.Character, 2, "仙灵");
            covertTmpl.Cost = 3;
            var covert = game.CardManager.CreateCardInstance(covertTmpl, 1);
            game.ZoneManager.MoveToArea(covert, area, 1);
            covert.SetCovert(true);
            Assert.AreEqual(0, game.EffectEngine.GetCostModification(1, covert, covert.UID, "", "现身"),
                "前置：现身通道没有这条减免（CostScope=打出）");
            before = game.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(game.TurnManager.RevealCovert(1, covert.UID), "付费现身应成功");
            Assert.AreEqual(before - 3, game.PlayerManager.GetAvailableMana(1),
                "★付费现身不享受打出减免：印刷 3 实付 3");
            JzWmFixture.Settle(game);

            // ⑤ 盛夏这一面自己还有一条状态触发：「当你操控四个或更多仙灵角色时，转变。」
            //    ③④ 之后本方仙灵正好凑够 4 个 ⇒ 转面由**生产路径**在④的结算里自行发生，
            //    这里不再手工 `TransformCard`（手工转会把"减费是否随真实转面撤销"这件事测成假的）。
            Assert.AreEqual("凛冬王廷", council.CouncilTemplate.CardName,
                "前置：凑到四个仙灵后秘社自行转变为凛冬王廷（MSJZ02_2_SummerToWinter）");

            var fae3 = HandCard("jz15_fae3", 4, true);
            Assert.AreEqual(0, game.EffectEngine.GetCostModification(1, fae3, fae3.UID, "", "打出"),
                "★转面后盛夏减费立即撤销（同一张仙灵不再有 -2）");
            before = game.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, fae3.UID, area, null), "凛冬下的仙灵牌");
            Assert.AreEqual(before - 4, game.PlayerManager.GetAvailableMana(1),
                "★转凛冬后恢复原扣费：实付 4");

            // ⑥ 回归：凛冬下本方仙灵死亡仍抓 1（同一张卡的另一条能力不被本轮改动影响）
            for (int i = 0; i < 3; i++)
                game.ZoneManager.MoveToDeckTop(
                    game.CardManager.CreateCardInstance(Probe("jz15_deck" + i), 1), 1, true);
            var deadFae = JzWmFixture.Field(game, Probe("jz15_dead_fae", CardCategory.Character, 2, "仙灵"));
            int handBefore = game.CardManager.GetHandCardsByOwner(1).Count;
            game.CardManager.DestroyInstance(deadFae);
            JzWmFixture.Settle(game);
            Assert.AreEqual(handBefore + 1, game.CardManager.GetHandCardsByOwner(1).Count,
                "凛冬王廷：本方仙灵角色死亡 → 抓一张（回归）");
        }
    }
}
