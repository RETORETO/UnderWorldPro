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
    /// 【S11.3·2026-11-16】把 `规则/场景缺口.json` 里排队的能力场景**逐条变成真实断言**。
    ///
    /// <para>**这个套件是什么**：缺口文件里每条 `SCN-*` 都是"已确认但还没有任何用例以 `[Scenario]`
    /// 证明过"的必要场景。把 `[Scenario]` 贴到一条**并不真的断言该行为**的用例上，等于造假证据；
    /// 所以这里的每条用例都自己摆场、走真实引擎路径、断言**可观察事实**（标志数、区域、是否横置、
    /// 是否入堆叠、代价是否已付），不读日志、不断言私有字段。</para>
    ///
    /// <para>**为什么集中在一个套件**：这些场景原本散在 13 张卡的 11 个行为套件里，每个都只有"结构断言"
    /// （字段对不对）而没有"行为断言"（跑起来对不对）。集中在这里，缺口清完就能整段删掉本套件，
    /// 不必回到 11 个老文件里找哪条是老断言。</para>
    ///
    /// <para>**纪律**：① 每条用例贴的 `[Scenario]` 必须与断言一一对应，不能一条用例给三条场景背书；
    /// ② 需要"反例"的地方同时给正对照（否则"永远不触发"也能全绿）；③ 卡自己实现的缺口（真 BUG）
    /// 不在这里糊过去——发现就报，不在测试里放宽判据。</para>
    /// </summary>
    public class RuleManagementScenarioGapTests : TestRunner
    {
        private const string JcDir = "res://Cards/Data/PlayerCards/JC/";
        private const string XqDir = "res://Cards/Data/PlayerCards/XQ/";

        // ==================== 夹具 ====================

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261116 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(2);
            return game;
        }

        private static PlayerCardData Load(string dir, string file)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = ResourceLoader.Load<PlayerCardData>(dir + file + ".tres");
            Assert.IsNotNull(tmpl, "应能加载模板：" + file);
            CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static PlayerCardData Probe(string uid, CardCategory cat = CardCategory.Character,
            int defense = 3, params string[] subs)
        {
            var t = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = 0, CategoryFlag = cat, Defense = defense,
            };
            foreach (var s in subs) t.SubCategories.Add(s);
            t._effectsInjected = true;
            return t;
        }

        private static EffectData Effect(PlayerCardData tpl, string id)
        {
            foreach (var e in tpl?.EffectDataList ?? new Array<EffectData>())
                if (e != null && e.EffectId == id) return e;
            return null;
        }

        private static CardInstance OnField(GameInitializer game, PlayerCardData tpl, int pid, string area)
        {
            var c = game.CardManager.CreateCardInstance(tpl, pid);
            game.ZoneManager.MoveToArea(c, area, pid);
            return c;
        }

        private static CardInstance ToHand(GameInitializer game, PlayerCardData tpl, int pid)
        {
            var c = game.CardManager.CreateCardInstance(tpl, pid);
            game.ZoneManager.MoveToHand(c, pid);
            return c;
        }

        private static string Area(GameInitializer game, int index = 0)
            => game.AreaManager.GetOrderedAreaUids()[index];

        private static int MarkersOf(CardInstance c, string name)
            => c?.Counters != null && c.Counters.TryGetValue(name, out int n) ? n : 0;

        private static int HandCount(GameInitializer game, int pid)
            => game.ZoneManager.GetZoneCards(CardZone.Hand, pid).Count;

        /// <summary>给玩家 n 个可横置资产（全色全领域忠诚，等价"任意费用"）。</summary>
        private static void GiveMana(GameInitializer game, int pid, int n)
        {
            for (int i = 0; i < n; i++)
            {
                var asset = new PlayerCardData
                {
                    UID = $"T_sg_asset_{pid}_{i}", CardName = $"探针资产_{pid}_{i}",
                    Cost = 0, CategoryFlag = CardCategory.Attachment, Defense = -1,
                };
                foreach (CardColor c in System.Enum.GetValues<CardColor>()) asset.Colors.Add(c);
                foreach (MagicDomain d in System.Enum.GetValues<MagicDomain>()) asset.MagicDomains.Add(d);
                asset._effectsInjected = true;
                var inst = game.CardManager.CreateCardInstance(asset, pid);
                game.ZoneManager.MoveToAsset(inst, pid);
            }
        }

        private static void AdvanceToAction(GameInitializer game, int pid)
        {
            var tm = game.TurnManager;
            tm.FirstPlayerId = pid;
            tm.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;
            tm.PriorityPlayerId = pid;
        }

        private static void ResolveStack(GameInitializer game)
        {
            for (int i = 0; i < 12 && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
        }

        /// <summary>堆叠里是否有某个效果（来源 UID ＋ EffectId）。用真实条目判定，不看日志。</summary>
        private static bool StackHasEffect(GameInitializer game, string effectId, string sourceUid)
        {
            foreach (var e in game.StackManager.Entries)
            {
                if (e == null) continue;
                // 触发条目的 EffectData 在 `EffectDataEffect`，也挂在 `StackEffect.EffectDataRef` 上（两条都认）
                var eff = e.EffectDataEffect ?? e.StackEffect?.EffectDataRef;
                if (!string.Equals(eff?.EffectId, effectId)) continue;
                string src = e.SourceCard?.UID ?? e.SourceCardUid;
                if (sourceUid != null && !string.Equals(src, sourceUid)) continue;
                return true;
            }
            return false;
        }

        /// <summary>把一张牌封印到宿主上（走唯一出口 `TurnManager.SealCard`）。</summary>
        private static CardInstance SealOnto(GameInitializer game, CardInstance host, int ownerPid, string uid)
        {
            var c = game.CardManager.CreateCardInstance(Probe(uid, CardCategory.Character, 1), ownerPid);
            game.ZoneManager.MoveToHand(c, ownerPid);
            game.TurnManager.SealCard(c, host);
            return c;
        }

        // ==================== ① JC013 貘 ====================

        /// <summary>
        /// 【SCN-JC013-1-TAP-ALREADY-TAPPED-CONTINUES】目标**已横置**时，再次横置也算完成前段，
        /// 「然后消灭其上封印的所有牌」照常执行。
        ///
        /// 正对照（同套件 `P3DestroyOnTargetTests` 的竖置目标用例）证明这条链本来就通；
        /// 本条只加"已横置"这个前提——没有它，"后段依赖前段实际改变状态"这种写法在已横置时会静默跳过消灭。
        /// </summary>
        [Scenario("SCN-JC013-1-TAP-ALREADY-TAPPED-CONTINUES")]
        public void TestJC013_目标已横置仍消灭其上封印牌()
        {
            var game = NewGame();
            var area = Area(game);
            var mo = OnField(game, Load(JcDir, "JC013_mo"), 1, area);
            var host = OnField(game, Probe("T_sg_jc013_host", defense: 3), 2, area);
            host.SetTapped(true);
            Assert.IsTrue(host.IsTapped, "前置：目标**已横置**");

            var sealedCard = SealOnto(game, host, 2, "T_sg_jc013_seal");
            Assert.AreEqual(1, host.SealedCards.Count, "前置：宿主上有 1 张封印牌");

            var e = Effect(mo.PlayerTemplate, "JC013_1_TapThenDestroySealed");
            Assert.IsNotNull(e, "JC013 应有『横置→消灭其上封印牌』");
            game.EffectEngine.ResolveEffect(e, mo, host, area);

            Assert.IsTrue(host.IsTapped, "① 已横置再横置＝前段完成（状态不变但不算失败）");
            Assert.AreEqual(CardZone.Graveyard, sealedCard.CurrentZone,
                "★② 后段必须照常执行：其上封印的牌被消灭（不能因为『没真的改变状态』就跳过）");
            Assert.AreEqual(0, host.SealedCards.Count, "宿主封印列表已清空");
        }

        /// <summary>
        /// 【SCN-JC013-B-ATTACH-REJECTED / SCN-JC013-B-OTHER-TARGET-OK】
        /// 「不能被装备结附」＝**结附这个动作**不成立：以本卡为宿主的装备在**选取阶段**就不合法，
        /// 同时别处角色仍然合法（后半条是防"整条结附都坏了"的假绿对照）。
        /// </summary>
        [Scenario("SCN-JC013-B-ATTACH-REJECTED")]
        [Scenario("SCN-JC013-B-OTHER-TARGET-OK")]
        public void TestJC013_不能被装备结附_拒绝且别处合法()
        {
            var game = NewGame();
            var area = Area(game);
            var mo = OnField(game, Load(JcDir, "JC013_mo"), 1, area);
            var other = OnField(game, Probe("T_sg_jc013_other", defense: 3), 1, area);

            // 装备类附属：子类别含"装备"，落点＝角色（与真卡同款声明方式）
            var gearTpl = Probe("T_sg_jc013_gear", CardCategory.Attachment, -1, "装备");
            gearTpl.TargetRules.Add(TargetRule.Make(TargetKind.Character));
            var gear = ToHand(game, gearTpl, 1);
            Assert.IsTrue(gearTpl.GetRequiresTarget(), "前置：装备类附属要求玩家选目标");

            Assert.IsFalse(game.CardManager.IsLegalPlayTarget(gear, mo),
                "★以 JC013 为宿主不合法（『不能被装备结附』＝结附动作被拦，不是『不能被指定为目标』）");
            Assert.IsTrue(game.CardManager.IsLegalPlayTarget(gear, other),
                "★对照：同一个装备对普通角色仍然合法（否则这条只证明『结附整体坏了』）");
        }

        /// <summary>
        /// 【SCN-JC013-KW-PRESENT / SCN-JC013-KW-SUPPRESSED】印刷【灵体】的当前有效状态：
        /// 在场时 JC105 的光环照常授白星；被压制后**必须撤回**；恢复后只回一份。
        /// 判据取**光环效果**而不是 `HasActiveKeyword` 单点，才能证明"相关筛选不再命中"。
        /// </summary>
        [Scenario("SCN-JC013-KW-PRESENT")]
        [Scenario("SCN-JC013-KW-SUPPRESSED")]
        public void TestJC013_灵体在当前层生效且被压制后撤回()
        {
            AssertSpiritKeywordFollowsAura(JcDir, "JC013_mo", "T_sg_jc013_kw");
        }

        // ==================== ② JC045 钟摆祭司 ====================

        /// <summary>
        /// 【SCN-JC045-1-OTHER-DEATH-PLACES】别的角色死亡 ⇒ 在自己身上放 1 个时间标志；
        /// 【SCN-JC045-1-SELF-DEATH-NO-TRIGGER】本卡自身死亡 ⇒ **不触发**（R03 单卡特例，卡文写"每当**一个**角色"）。
        ///
        /// 两条绑在同一个用例里是**故意的**：只有"别人死会触发"+"自己死不触发"同时成立，
        /// 才排得掉"触发条件写反/写成无条件"这两种错法。
        /// </summary>
        [Scenario("SCN-JC045-1-OTHER-DEATH-PLACES")]
        [Scenario("SCN-JC045-1-SELF-DEATH-NO-TRIGGER")]
        public void TestJC045_他人死亡放标志而自身死亡不触发()
        {
            // ---- 正例：别的角色死亡 → 触发并放标志 ----
            var game = NewGame();
            var area = Area(game);
            game.TurnManager.SetTriggerView(new EnterAllTriggerView());
            TestGateway.Install(game, new AutoAnswerGateway());
            var priest = OnField(game, Load(JcDir, "JC045_zhongbaijisi"), 1, area);
            var victim = OnField(game, Probe("T_sg_jc045_victim", defense: 2), 2, area);

            game.CardManager.ResolveDeath(victim, CardManager.DeathCause.Destroy);
            Assert.IsTrue(StackHasEffect(game, "JC045_1_DeathPlaceTimeMarker", priest.UID),
                "★别的角色死亡必须触发『每当一个角色死亡时』");
            ResolveStack(game);
            Assert.AreEqual(1, MarkersOf(priest, "时间标志"), "★触发结算后在钟摆祭司上放 1 个时间标志");

            // ---- 反例：自身死亡 → 不触发 ----
            var game2 = NewGame();
            var area2 = Area(game2);
            game2.TurnManager.SetTriggerView(new EnterAllTriggerView());
            TestGateway.Install(game2, new AutoAnswerGateway());
            var priest2 = OnField(game2, Load(JcDir, "JC045_zhongbaijisi"), 1, area2);

            game2.CardManager.ResolveDeath(priest2, CardManager.DeathCause.Destroy);
            Assert.IsFalse(StackHasEffect(game2, "JC045_1_DeathPlaceTimeMarker", priest2.UID),
                "★自身死亡不得触发本效果（R03：卡文『每当一个角色死亡』排除自身）");
            ResolveStack(game2);
            Assert.AreEqual(0, MarkersOf(priest2, "时间标志"), "自身死亡后也不得给自己补标志");
        }

        // ==================== ③ JC055 安妮斯朵拉 ====================

        /// <summary>
        /// 【SCN-JC055-A-PLACES-ONCE-PER-TURN】准备步骤触发每次只放**一个**时间标志，
        /// 且两个准备步骤（两个回合）累计两个 ⇒ 是"每回合一次"而不是"一次就永久失效"或"每步放多个"。
        ///
        /// **口径说明（写清楚免得后人误读）**：引擎的"每回合一次"由"准备步骤每回合只广播一次
        /// `OnTurnStarted`"保证（`TurnManager.DoPrepare` 单点调用 `EmitPoints.OnTurnStarted()`），
        /// 没有额外的次数计数器。所以本条按"一个准备步骤＝一次广播"建模：第 1 次广播后恰好 1 个，
        /// 第 2 次广播后恰好 2 个；既排除"同一次广播放两个"，也排除"只放一次就再也不放"。
        /// </summary>
        [Scenario("SCN-JC055-A-PLACES-ONCE-PER-TURN")]
        public void TestJC055每个准备步骤只放一个时间标志()
        {
            var game = NewGame();
            var area = Area(game);
            game.TurnManager.SetTriggerView(new EnterAllTriggerView());
            TestGateway.Install(game, new AutoAnswerGateway());
            var anna = OnField(game, Load(JcDir, "JC055_annisiduola"), 1, area);
            var foe = OnField(game, Probe("T_sg_jc055_foe", defense: 2), 2, area);

            int Total() => MarkersOf(anna, "时间标志") + MarkersOf(foe, "时间标志");

            game.TurnManager.EmitPoints.OnTurnStarted();
            ResolveStack(game);
            Assert.AreEqual(1, Total(), "★第 1 个准备步骤：全场上只多出 1 个时间标志（不能放两个）");

            game.TurnManager.EmitPoints.OnTurnStarted();
            ResolveStack(game);
            Assert.AreEqual(2, Total(), "★第 2 个准备步骤再放 1 个（累计 2）——证明是『每回合一次』而不是一次性");
        }

        // ==================== ④ JC082 索亚之书 ====================

        /// <summary>
        /// 【SCN-JC082-A-HOST-LEFT-REVOKED】借阅（结附于角色 ⇒ 宿主获得〈白眼〉）随宿主离场撤销：
        /// 宿主被移回手牌后，增益必须撤回，且附属不再指向宿主。
        /// </summary>
        [Scenario("SCN-JC082-A-HOST-LEFT-REVOKED")]
        public void TestJC082宿主离场后白眼撤销()
        {
            var game = NewGame();
            var area = Area(game);
            var host = OnField(game, Probe("T_sg_jc082_host", defense: 3), 1, area);
            var book = game.CardManager.CreateCardInstance(Load(JcDir, "JC082_suoyazhishu"), 1);
            game.ZoneManager.AttachAndRegister(book, host);

            Assert.IsTrue(host.HasIcon("白眼"), "前置：结附于角色 ⇒ 宿主获得白眼（借阅）");

            game.ZoneManager.MoveToHand(host, 1);

            Assert.IsNull(book.AttachedTo, "宿主离场 ⇒ 附属不再结附（关系已断）");
            Assert.IsFalse(host.HasIcon("白眼"), "★宿主离场后白眼必须撤销（不能挂在已离场的身份上）");
        }

        /// <summary>
        /// 【SCN-JC082-B-NO-PAY-NO-STACK / SCN-JC082-B-PAY2-ACTIVATES】收藏＝「快速行动2，横置」：
        /// 费用不足 ⇒ 发动被拒且**不入堆叠**；付得起 ⇒ 扣 2 点、横置、入堆叠。
        ///
        /// 两条一起绑：只有"拒得干净"＋"付得正确"同时成立，才排得掉"根本不检查费用"这种实现。
        /// </summary>
        [Scenario("SCN-JC082-B-NO-PAY-NO-STACK")]
        [Scenario("SCN-JC082-B-PAY2-ACTIVATES")]
        public void TestJC082收藏_未付费不入栈付费二正常入栈()
        {
            // ---- 反例：费用不足 ----
            var game = NewGame();
            var area = Area(game);
            var council = MakeCouncil(game, 1);
            var poor = game.CardManager.CreateCardInstance(Load(JcDir, "JC082_suoyazhishu"), 1);
            game.ZoneManager.AttachAndRegister(poor, council);
            game.TurnManager.PriorityPlayerId = 1;
            int manaBefore = game.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(manaBefore < 2, $"前置：可用费用 {manaBefore} < 2（否则测不到『付不出』）");

            Assert.IsFalse(game.EffectEngine.ActivateAbility(poor, Effect(poor.PlayerTemplate, "JC082_B_KeepPledgeActivate"), null),
                "费用不足 ⇒ 发动必须被拒");
            Assert.IsTrue(game.StackManager.IsEmpty, "★被拒 ⇒ 不得入堆叠");
            Assert.AreEqual(manaBefore, game.PlayerManager.GetAvailableMana(1), "被拒 ⇒ 一点费用都不扣");
            Assert.IsFalse(poor.IsTapped, "被拒 ⇒ 不横置");

            // ---- 正例：付得起 2 点 ----
            var game2 = NewGame();
            var area2 = Area(game2);
            GiveMana(game2, 1, 3);
            var council2 = MakeCouncil(game2, 1);
            var rich = game2.CardManager.CreateCardInstance(Load(JcDir, "JC082_suoyazhishu"), 1);
            game2.ZoneManager.AttachAndRegister(rich, council2);
            game2.TurnManager.PriorityPlayerId = 1;
            int mana2 = game2.PlayerManager.GetAvailableMana(1);

            Assert.IsTrue(game2.EffectEngine.ActivateAbility(rich, Effect(rich.PlayerTemplate, "JC082_B_KeepPledgeActivate"), null),
                "★费用足够 ⇒ 收藏应能发动");
            Assert.IsFalse(game2.StackManager.IsEmpty, "★发动被接受 ⇒ 入堆叠");
            Assert.AreEqual(mana2 - 2, game2.PlayerManager.GetAvailableMana(1), "扣 2 点（卡文『快速行动2』）");
            Assert.IsTrue(rich.IsTapped, "横置本卡为代价");
        }

        // ==================== ⑤ JC100 / JC110 关键词 ====================

        /// <summary>【SCN-JC100-KW-PRESENT / SUPPRESSED】JC100 的印刷【灵体】在当前层生效、被压制后光环撤回。</summary>
        [Scenario("SCN-JC100-KW-PRESENT")]
        [Scenario("SCN-JC100-KW-SUPPRESSED")]
        public void TestJC100_灵体在当前层生效且被压制后撤回()
        {
            AssertSpiritKeywordFollowsAura(JcDir, "JC100_jianyahuanxiang", "T_sg_jc100_kw");
        }

        /// <summary>【SCN-JC110-KW-PRESENT / SUPPRESSED】JC110 同上。</summary>
        [Scenario("SCN-JC110-KW-PRESENT")]
        [Scenario("SCN-JC110-KW-SUPPRESSED")]
        public void TestJC110_灵体在当前层生效且被压制后撤回()
        {
            AssertSpiritKeywordFollowsAura(JcDir, "JC110_xianrendelvdi", "T_sg_jc110_kw");
        }

        /// <summary>【SCN-JC100-2-HOST-LEFT-RETURNS】「把自身封印到目标角色上；宿主离场时本卡回手」。</summary>
        [Scenario("SCN-JC100-2-HOST-LEFT-RETURNS")]
        public void TestJC100宿主离场后封印卡回手()
        {
            var game = NewGame();
            var area = Area(game);
            var host = OnField(game, Probe("T_sg_jc100_host", defense: 3), 2, area);
            var illusion = ToHand(game, Load(JcDir, "JC100_jianyahuanxiang"), 1);

            var e = Effect(illusion.PlayerTemplate, "JC100_2_SealSelfOnCharacter");
            Assert.IsNotNull(e, "JC100 应有『封印自身到目标角色』");
            game.EffectEngine.ResolveEffect(e, illusion, host, area);

            Assert.AreEqual(CardZone.SealedZone, illusion.CurrentZone, "前置：本卡已封印在宿主上");
            Assert.IsTrue(ReferenceEquals(illusion.SealedBy, host) || host.SealedCards.Contains(illusion),
                "前置：封印关系已建立（宿主可查）");

            game.ZoneManager.MoveToHand(host, 2);

            Assert.AreEqual(CardZone.Hand, illusion.CurrentZone, "★宿主离场 ⇒ 封印卡回其拥有者手牌");
        }

        // ==================== ⑥ XQ011 伊丽莎白 ====================

        /// <summary>
        /// 【SCN-XQ011-1-ALREADY-TAPPED-CONTINUES】本卡**已横置**时进入地区：
        /// "你可以将其横置"的前段已完成，后段「消灭本地区防御≥3 的角色」照常执行。
        /// </summary>
        [Scenario("SCN-XQ011-1-ALREADY-TAPPED-CONTINUES")]
        public void TestXQ011_已横置仍消灭高防御目标()
        {
            var game = NewGame();
            var area = Area(game);
            game.TurnManager.SetTriggerView(new EnterAllTriggerView());
            TestGateway.Install(game, new AutoAnswerGateway());
            var eliz = ToHand(game, Load(XqDir, "XQ011_yilishabaizhigengniao"), 1);
            eliz.SetTapped(true);
            var big = OnField(game, Probe("T_sg_xq011_big", defense: 4), 2, area);
            Assert.IsFalse(big.IsTapped, "前置：目标竖置、防御 4（≥3 合法）");

            game.ZoneManager.MoveToArea(eliz, area, 1);
            ResolveStack(game);

            Assert.IsTrue(big.IsDying || big.CurrentZone == CardZone.Graveyard,
                "★已横置 ⇒ 前段完成，后段仍须消灭防御≥3 的目标");
        }

        /// <summary>
        /// 【SCN-XQ011-1-SOURCE-VERSION-CHANGED】效果已入堆叠后本卡换了身份（`BumpVersion`）：
        /// 旧条目不得横置／消灭**新身份**，也不得把后段落到目标上。
        ///
        /// 判据取"目标既没被横置也没被消灭"——这正是 `RequireSourceVersionUnchanged` 的失败语义
        /// （不生效、不回落到新对象），而不是"随便报个错"。
        /// </summary>
        [Scenario("SCN-XQ011-1-SOURCE-VERSION-CHANGED")]
        public void TestXQ011_来源变版后不作用于新身份()
        {
            var game = NewGame();
            var area = Area(game);
            game.TurnManager.SetTriggerView(new EnterAllTriggerView());
            TestGateway.Install(game, new AutoAnswerGateway());
            var eliz = ToHand(game, Load(XqDir, "XQ011_yilishabaizhigengniao"), 1);
            var big = OnField(game, Probe("T_sg_xq011_big2", defense: 4), 2, area);

            game.ZoneManager.MoveToArea(eliz, area, 1);
            Assert.IsFalse(game.StackManager.IsEmpty, "前置：进入地区的触发已入堆叠（尚未结算）");

            eliz.BumpVersion();      // 入堆叠之后、结算之前：本卡换身份

            ResolveStack(game);

            Assert.IsFalse(big.IsTapped, "★不得横置目标（前段因来源变版而不生效）");
            Assert.IsFalse(big.IsDying || big.CurrentZone == CardZone.Graveyard,
                "★后段不得执行：来源变版后旧条目不许把消灭落到目标上");
        }

        /// <summary>【SCN-XQ011-KW-WITHDRAW / SCN-XQ011-KW-KILL1】两个关键词的当前有效状态。</summary>
        [Scenario("SCN-XQ011-KW-WITHDRAW")]
        [Scenario("SCN-XQ011-KW-KILL1")]
        public void TestXQ011_撤回与杀伤在压制层生效()
        {
            var game = NewGame();
            var area = Area(game);
            var eliz = OnField(game, Load(XqDir, "XQ011_yilishabaizhigengniao"), 1, area);

            Assert.IsTrue(eliz.HasActiveKeyword("撤回"), "前置：当前具有【撤回】");
            // 「杀伤1」在引擎里是**属性**通道（`Attribute:杀伤`），不是 Keyword 通道 ⇒ 判据读当前属性值。
            Assert.AreEqual(1, eliz.GetAttribute("杀伤"), "前置：当前具有【杀伤1】（属性通道，值＝1）");

            eliz.SuppressKeyword("撤回", true);
            Assert.IsFalse(eliz.HasActiveKeyword("撤回"), "★压制后【撤回】不再当前有效");
            Assert.AreEqual(1, eliz.GetAttribute("杀伤"), "另一关键词/属性不受影响（压制是逐关键词的）");

            eliz.SuppressKeyword("撤回", false);
            Assert.IsTrue(eliz.HasActiveKeyword("撤回"), "恢复后【撤回】重新有效");
        }

        // ==================== ⑦ XQ031 墨兰大主教 ====================

        /// <summary>【SCN-XQ031-KW-LEADER / SCN-XQ031-KW-PUBLIC】〈领袖〉与〈公开〉的当前有效状态。</summary>
        [Scenario("SCN-XQ031-KW-LEADER")]
        [Scenario("SCN-XQ031-KW-PUBLIC")]
        public void TestXQ031_领袖与公开在压制层生效()
        {
            var game = NewGame();
            var area = Area(game);
            var bishop = OnField(game, Load(XqDir, "XQ031_molandazhujiao"), 1, area);

            Assert.IsTrue(bishop.HasActiveKeyword("领袖"), "前置：当前具有【领袖】");
            Assert.IsTrue(bishop.HasActiveKeyword("公开"), "前置：当前具有【公开】");

            bishop.SuppressKeyword("领袖", true);
            Assert.IsFalse(bishop.HasActiveKeyword("领袖"), "★压制后【领袖】不再当前有效");
            Assert.IsTrue(bishop.HasActiveKeyword("公开"), "【公开】不受影响");

            bishop.SuppressKeyword("领袖", false);
            bishop.SuppressKeyword("公开", true);
            Assert.IsTrue(bishop.HasActiveKeyword("领袖"), "恢复后【领袖】重新有效");
            Assert.IsFalse(bishop.HasActiveKeyword("公开"), "★压制后【公开】不再当前有效");
        }

        // ==================== ⑧ XQ008 引弹包头 ====================

        /// <summary>
        /// 【SCN-XQ008-1-CLEANUP-ONCE】可选动作窗的**两条出口**（确认／放弃）各只清理一次：
        /// 事务卡进墓一次、堆叠不留残余。
        /// </summary>
        [Scenario("SCN-XQ008-1-CLEANUP-ONCE")]
        public void TestXQ008_确认与放弃各只清理一次()
        {
            AssertXq008CleanupOnce(giveMarker: true);
            AssertXq008CleanupOnce(giveMarker: false);
        }

        private static void AssertXq008CleanupOnce(bool giveMarker)
        {
            var game = NewGame();
            var area = Area(game);
            var gw = TestGateway.InstallAny(game, new PendingGateway { SuspendNumberInput = true });
            var xq008 = ToHand(game, Load(XqDir, "XQ008_yindanbaotou"), 1);
            GiveMana(game, 1, 4);        // XQ008 费用 3
            // 目标必须是**吸血鬼**：卡文的可选动作只在"被消灭者是吸血鬼"时开启（否则测不到清理出口）
            var victim = OnField(game, Probe("T_sg_xq008_victim", CardCategory.Character, 2, "吸血鬼"), 2, area);
            AdvanceToAction(game, 1);

            Assert.IsTrue(game.PlayerActionService.PlayCard(1, xq008.UID, null, victim.UID),
                "前置：XQ008 应能打出（目标由打出意图携带）");

            for (int step = 0; step < 12; step++)
            {
                while (gw.PendingCount > 0) gw.AnswerAmountAt(0, giveMarker ? 1 : 0);
                if (game.StackManager.IsEmpty) break;
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
            }
            while (gw.PendingCount > 0) gw.AnswerAmountAt(0, giveMarker ? 1 : 0);

            Assert.IsTrue(victim.IsDying || victim.CurrentZone == CardZone.Graveyard, "前置：非人类目标已被消灭");
            Assert.AreEqual(CardZone.Graveyard, xq008.CurrentZone, "事务卡已进墓");
            int inGrave = 0;
            foreach (var c in game.ZoneManager.GetZoneCards(CardZone.Graveyard, 1))
                if (ReferenceEquals(c, xq008)) inGrave++;
            Assert.AreEqual(1, inGrave, "★清理只发生一次：墓地里的本卡恰好 1 张（不能重复入墓）");
            Assert.IsTrue(game.StackManager.IsEmpty, "★清理只发生一次：堆叠不得留残余");
        }

        // ==================== ⑨ XQ017 极贫 ====================

        /// <summary>
        /// 【SCN-XQ017-1-DRAW-BLOCKED-NO-DISCARD】「抓一张牌，然后弃一张手牌」：
        /// 抓牌**没有真正发生**（牌库空）时，从属段"然后弃"必须不执行。
        ///
        /// 正对照是 `XQCardBatchETests.TestXQ017_自己死亡时抓一张弃一张`（抓得到时照常弃）；
        /// 本条只把牌库清空，看"未完成是否阻断从属段"。
        /// </summary>
        [Scenario("SCN-XQ017-1-DRAW-BLOCKED-NO-DISCARD")]
        public void TestXQ017_抓牌未发生则不弃牌()
        {
            var game = NewGame();
            var area = Area(game);
            TestGateway.Install(game, new AutoAnswerGateway());
            var self = OnField(game, Load(XqDir, "XQ017_jipin"), 1, area);
            ToHand(game, Probe("T_sg_xq017_h1"), 1);
            ToHand(game, Probe("T_sg_xq017_h2"), 1);

            // 牌库清空：抓一张不可能发生
            foreach (var c in new List<CardInstance>(game.ZoneManager.GetZoneCards(CardZone.Deck, 1)))
                game.ZoneManager.MoveToGraveyard(c, 1);
            Assert.AreEqual(0, game.ZoneManager.GetZoneCards(CardZone.Deck, 1).Count, "前置：牌库已空");

            int handBefore = HandCount(game, 1);
            game.CardManager.ResolveDeath(self, CardManager.DeathCause.Destroy);
            ResolveStack(game);

            Assert.AreEqual(handBefore, HandCount(game, 1),
                "★抓牌未发生 ⇒ 从属的『然后弃一张手牌』不得执行（手牌数不变）");
        }

        // ==================== ⑩ XQ021 臣服于命运 ====================

        /// <summary>
        /// 【SCN-XQ021-EXTRA-SACRIFICE-REQUIRED】额外费用「牺牲一个角色」是**强制**的：
        /// 场上没有可牺牲的角色时，XQ021 根本打不出来（不是"打出来再跳过费用"）。
        /// </summary>
        [Scenario("SCN-XQ021-EXTRA-SACRIFICE-REQUIRED")]
        public void TestXQ021_无可牺牲角色时不得打出()
        {
            var game = NewGame();
            var area = Area(game);
            TestGateway.Install(game, new AutoAnswerGateway());
            GiveMana(game, 1, 3);
            AdvanceToAction(game, 1);

            var target = OnField(game, Probe("T_sg_xq021_t", defense: 2), 2, area);
            game.CardManager.AddCounter(target, "时间标志", 1);
            var spell = ToHand(game, Load(XqDir, "XQ021_chenfuyumingyun"), 1);

            // 双方场上都只有"目标"这一张角色（P2 的），P1 没有任何可牺牲角色 ⇒ 额外费用付不出
            int handBefore = HandCount(game, 1);
            bool played = game.TurnManager.PlayCard(1, spell.UID, null, null,
                new List<TargetChoice> { TargetChoice.Card(target.UID) });

            Assert.IsFalse(played, "★额外费用付不出 ⇒ 打出必须被拒（费用是强制的，不能先打出再跳过）");
            Assert.AreEqual(handBefore, HandCount(game, 1), "牌留在手牌");
            Assert.AreEqual(1, MarkersOf(target, "时间标志"), "目标身上的指示物不变（效果未发动）");

            // ---- 正对照：P1 场上有角色可牺牲 ⇒ 打得出来，且那个角色真的被牺牲 ----
            var game2 = NewGame();
            var area2 = Area(game2);
            TestGateway.Install(game2, new AutoAnswerGateway());
            GiveMana(game2, 1, 3);
            AdvanceToAction(game2, 1);
            var enemy2 = OnField(game2, Probe("T_sg_xq021_t2", defense: 2), 2, area2);
            game2.CardManager.AddCounter(enemy2, "时间标志", 1);
            var fodder = OnField(game2, Probe("T_sg_xq021_fodder", defense: 2), 1, area2);
            var spell2 = ToHand(game2, Load(XqDir, "XQ021_chenfuyumingyun"), 1);

            bool played2 = game2.TurnManager.PlayCard(1, spell2.UID, null, null,
                new List<TargetChoice> { TargetChoice.Card(enemy2.UID) });
            Assert.IsTrue(played2, "★有可牺牲角色 ⇒ 打得出来（否则上一条『永远打不出』也能过）");
            Assert.IsTrue(fodder.IsDying || fodder.CurrentZone == CardZone.Graveyard,
                "★额外费用已付：被牺牲的角色进墓地");
        }

        // ==================== ⑪ XQ039 防北回归 ====================

        /// <summary>
        /// 【SCN-XQ039-2-NO-COST-ON-REJECT】非法目标在发动前就被拒，且**不产生代价**：
        /// 不横置、不扣费、不入栈、目标不被移动。
        ///
        /// 与 `TestXQ038_伪造非角色目标发动前拒绝且无代价` 同一口径（XQ038 是同类写法的另一张卡），
        /// 本条针对 XQ039 的「快速行动2，横置：墓地角色牌置牌库顶」。
        /// </summary>
        [Scenario("SCN-XQ039-2-NO-COST-ON-REJECT")]
        public void TestXQ039_非法目标拒绝且无代价()
        {
            var game = NewGame();
            var council = game.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0];
            Assert.IsNotNull(council, "前置：玩家1 秘社区有秘社");
            GiveMana(game, 1, 3);
            AdvanceToAction(game, 1);
            var card = ToHand(game, Load(XqDir, "XQ039_fangbeihuiji"), 1);
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, card.UID, null, council.UID),
                "前置：结附于本方秘社应能打出");
            ResolveStack(game);
            Assert.AreEqual(CardZone.AttachedZone, card.CurrentZone, "前置：已在附属区");
            game.TurnManager.PriorityPlayerId = 1;

            // 非法目标：**敌方**墓地里的角色牌（卡文写"你墓地"）
            var enemyDead = game.CardManager.CreateCardInstance(Probe("T_sg_xq039_enemy", defense: 2), 2);
            game.ZoneManager.MoveToGraveyard(enemyDead, 2);
            int manaBefore = game.PlayerManager.GetAvailableMana(1);

            bool ok = game.EffectEngine.ActivateAbility(card,
                Effect(card.PlayerTemplate, "XQ039_2_GraveyardCharacterToDeckTop"), enemyDead);

            Assert.IsFalse(ok, "★非法目标（敌方墓地）⇒ 发动必须被拒");
            Assert.IsFalse(card.IsTapped, "★被拒 ⇒ 不横置（代价不得先付）");
            Assert.AreEqual(manaBefore, game.PlayerManager.GetAvailableMana(1), "★被拒 ⇒ 一点费用都不扣");
            Assert.IsTrue(game.StackManager.IsEmpty, "★被拒 ⇒ 不入堆叠");
            Assert.AreEqual(CardZone.Graveyard, enemyDead.CurrentZone, "敌方墓地的牌不得被移动");
        }

        // ==================== 共用：灵体关键词的当前层判据 ====================

        /// <summary>
        /// 灵体角色在场 ⇒ JC105 的光环授白星（证明"当前具有灵体"）；压制 ⇒ 白星撤回；恢复 ⇒ 只回一份。
        /// 用真实卡（JC105）当判据，而不是只读 `HasActiveKeyword`——后者只能证明字段，不能证明"筛选不再命中"。
        /// </summary>
        private static void AssertSpiritKeywordFollowsAura(string dir, string cardFile, string probeUid)
        {
            var game = NewGame();
            var area = Area(game);
            OnField(game, Load(JcDir, "JC105_emenglingzhu"), 1, area);
            var spirit = OnField(game, Load(dir, cardFile), 1, area);
            Recompute(game);

            Assert.IsTrue(spirit.HasActiveKeyword("灵体"), "前置：当前具有【灵体】");
            Assert.IsTrue(spirit.HasIcon("白星"), "★在场 ⇒ 光环照常授予白星（当前灵体生效的口径）");

            spirit.SuppressKeyword("灵体", true);
            Recompute(game);
            Assert.IsFalse(spirit.HasActiveKeyword("灵体"), "压制后当前不再具有灵体");
            Assert.IsFalse(spirit.HasIcon("白星"), "★压制后白星必须撤回（筛选不得再命中）");

            spirit.SuppressKeyword("灵体", false);
            Recompute(game);
            Assert.IsTrue(spirit.HasActiveKeyword("灵体"), "恢复后重新具有灵体");
            Assert.IsTrue(spirit.HasIcon("白星"), "★恢复后白星只回一份");
        }

        private static void Recompute(GameInitializer game)
        {
            game.EffectEngine.ReevaluateAuras(1);
            game.EffectEngine.ReevaluateAuras(2);
            game.EffectEngine.ReapplyPersistentIconRewrites();
        }

        /// <summary>给某玩家一张真实秘社（语料已有 MSJC001；不造探针——秘社有白名单/上限等字段）。</summary>
        private static CardInstance MakeCouncil(GameInitializer game, int pid)
        {
            var tmpl = ResourceLoader.Load<Script.Data.Cards.CouncilCardData>(
                "res://Cards/Data/CouncilCards/JC/MSJC001_weimushouwang.tres");
            Assert.IsNotNull(tmpl, "应能加载秘社模板 MSJC001");
            var inst = game.CardManager.CreateCardInstance(tmpl, pid);
            game.ZoneManager.MoveToCouncil(inst, pid);
            return inst;
        }
    }
}
