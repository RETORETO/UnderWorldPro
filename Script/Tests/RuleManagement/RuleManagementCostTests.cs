using System.Collections.Generic;
using Godot;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Data.Effects.Contracts;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【S08】费用共享消费（`COST.SHARED_ONESHOT`）——只补既有覆盖的缺口。
    ///
    /// <para>既有覆盖（不动）：`BtCostChannelTests` 已锁**五张翻面减费卡**（JC012／JC025／JC039／JC053／JC103）
    /// 的 `Args[4]="打出,现身"` 结构与「同一条目只消费一次」；`P4CounterCostXTEsts` 已锁 JC055 的 X 代价分配
    /// 与两通道查询值。本套件补的是**真实卡在真实打出／付费翻面路径上的消费顺序**，以及
    /// 「查询不是消费」「失败不消费」「同一笔不串台」三件容易假绿的事。</para>
    ///
    /// <para>**口径来源**：裁定 U01（`规则/裁定记录.json`）＝「JC055 保留打出与付费现身，两通道共用一次优惠；
    /// 不改成打出单通道，不泛化为『凡写打出即含现身』」。所以本套件里：
    ///  · 双通道只来自**卡自己的 `Args[4]` 声明**（`ScopeMatchesChannel` 的逗号组合），默认仍是 `"打出"`；
    ///  · 单通道用户（`JC033` 写 `CostScope="现身"`）必须保持只减现身 —— 见
    ///    `TestCost_单通道不串台_JC033持续只减现身`。</para>
    ///
    /// <para>场景绑定（供 S10 的 TestBinding 生成索引，命名即映射）：
    ///  · `SCN-JC055-B-PLAY-FIRST` → `TestCost_JC055_先打出后现身_只消费一笔`
    ///  · `SCN-JC055-B-REVEAL-FIRST` → `TestCost_JC055_先现身后打出_只消费一笔`
    ///  · `SCN-JC055-B-ONLY-ONCE` → 上面两条 + `TestCost_JC055_减免超过费用_实付为零且只消费一次`
    ///  · `SCN-XQ039-1-REDUCE-ONCE` / `SCN-XQ039-1-CHANNELS-SHARE-ONE` → `TestCost_XQ039_*` 两条
    ///  · `SCN-CONTRACT-COST-ONCE` → `TestCost_查询不消费`＋`TestCost_费用不足_查询后失败不消费`</para>
    /// </summary>
    public class RuleManagementCostTests : TestRunner
    {
        private const string JcDir = "res://Cards/Data/PlayerCards/JC/";
        private const string XqDir = "res://Cards/Data/PlayerCards/XQ/";

        // ==================== 夹具 ====================

        private static GameInitializer NewGame(int areas = 2)
        {
            var game = new GameInitializer { DebugSeed = 20261114 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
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

        private static EffectData Effect(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        private static string Area(GameInitializer game, int index = 0)
            => game.AreaManager.GetOrderedAreaUids()[index];

        /// <summary>合成探针（不落盘）。`organization` 供 `CostModFilter` 的 `组织:` 语法命中。</summary>
        private static PlayerCardData Probe(string uid, CardCategory cat, int cost,
            string organization = "", params string[] subCategories)
        {
            var t = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = cost,
                CategoryFlag = cat, Defense = cat == CardCategory.Character ? 5 : -1,
                Organization = organization,
            };
            foreach (var s in subCategories) t.SubCategories.Add(s);
            t._effectsInjected = true;
            return t;
        }

        /// <summary>给玩家 n 个可横置资产＝可用费用（本作没有有色费用，故同时给全色全领域满足忠诚）。</summary>
        private static void GiveMana(GameInitializer game, int pid, int n)
        {
            for (int i = 0; i < n; i++)
            {
                var t = Probe($"T_s08_asset_{pid}_{i}", CardCategory.Attachment, 0);
                foreach (CardColor c in System.Enum.GetValues<CardColor>()) t.Colors.Add(c);
                foreach (MagicDomain d in System.Enum.GetValues<MagicDomain>()) t.MagicDomains.Add(d);
                var c2 = game.CardManager.CreateCardInstance(t, pid);
                game.ZoneManager.MoveToAsset(c2, pid);
            }
        }

        private static CardInstance ToHand(GameInitializer game, PlayerCardData tpl, int pid)
        {
            var c = game.CardManager.CreateCardInstance(tpl, pid);
            game.ZoneManager.MoveToHand(c, pid);
            return c;
        }

        private static CardInstance OnField(GameInitializer game, PlayerCardData tpl, int pid, string area,
            int markers = 0, string marker = "时间标志")
        {
            var c = game.CardManager.CreateCardInstance(tpl, pid);
            game.ZoneManager.MoveToArea(c, area, pid);
            for (int i = 0; i < markers; i++) game.CardManager.AddCounter(c, marker);
            return c;
        }

        /// <summary>结附到本方秘社并登记（与生产 `AttachAndRegister` 同源）。</summary>
        private static CardInstance AttachToCouncil(GameInitializer game, string uid, int pid)
        {
            var card = game.CardManager.CreateCardInstance(Load(JcDir, uid), pid);
            var councils = game.ZoneManager.GetZoneCards(CardZone.CouncilZone, pid);
            Assert.IsTrue(councils.Count > 0, $"玩家{pid} 应有秘社");
            game.ZoneManager.AttachAndRegister(card, councils[0]);
            return card;
        }

        private static CardInstance AttachXq039ToCouncil(GameInitializer game, int pid)
        {
            var card = game.CardManager.CreateCardInstance(Load(XqDir, "XQ039_fangbeihuiji"), pid);
            var councils = game.ZoneManager.GetZoneCards(CardZone.CouncilZone, pid);
            Assert.IsTrue(councils.Count > 0, $"玩家{pid} 应有秘社");
            game.ZoneManager.AttachAndRegister(card, councils[0]);
            return card;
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

        private static int ModFor(GameInitializer game, CardInstance card, string channel, int pid = -1)
            => game.EffectEngine.GetCostModification(pid > 0 ? pid : card.ControllerId, card,
                card.PlayerTemplate?.CardName ?? "", card.PlayerTemplate?.Organization ?? "", channel);

        private static int ActiveCostModCount(GameInitializer game)
            => game.EffectEngine.GetActiveCostMods().Count;

        /// <summary>JC055②：移除 X 个时间标志 → 减费 X（代价支付 + 入堆叠；Gain 在结算时才登记）。</summary>
        private static void Jc055Reduce(GameInitializer game, CardInstance annie, CardInstance carrier, int x)
        {
            var ability = Effect(annie.PlayerTemplate, "JC055_B_RemoveMarkersReduceDisasterCost");
            Assert.IsNotNull(ability, "JC055 应有『移除 X 个时间标志 → 减费』能力");
            var allocation = new System.Collections.Generic.Dictionary<string, int> { { carrier.UID, x } };
            Assert.IsTrue(game.EffectEngine.ActivateAbility(annie, ability, null, -1, null, null, null, allocation),
                $"前置：移除 {x} 个时间标志应能发动");
            Assert.IsTrue(game.StackManager.IsEmpty == false, "前置：减费已入堆叠（结算时才登记）");
            ResolveStack(game);
        }

        /// <summary>XQ039①：快速行动，横置：下一张【方碑序列】牌 -1（结算时登记）。</summary>
        private static void Xq039Reduce(GameInitializer game, CardInstance emblem, int pid)
        {
            game.TurnManager.PriorityPlayerId = pid;
            var e = Effect(emblem.PlayerTemplate, "XQ039_1_NextFangbeiCostMinusOne");
            Assert.IsNotNull(e, "XQ039 应有减费能力");
            Assert.IsTrue(ActivateEligibility.CanActivate(emblem, game.TurnManager, game.PlayerManager,
                game.CardManager), "结附本方秘社的方碑徽记应可发动");
            Assert.IsTrue(game.EffectEngine.ActivateAbility(emblem, e, null), "减费能力应能发动");
            ResolveStack(game);
        }

        // ==================== ① JC055：先打出 → 现身不再享受 ====================

        /// <summary>
        /// `SCN-JC055-B-PLAY-FIRST`／`SCN-JC055-B-ONLY-ONCE`：X=2 的一笔减免，
        /// **正面打出**一张 4 费灾难牌（实付 2），随后**现身通道归零**。
        /// 若实现拆成两笔（打出／现身各一次），第二条断言就会红。
        /// </summary>
        [Scenario("SCN-CONTRACT-COST-ONCE")]
        [Scenario("SCN-JC055-B-PLAY-FIRST")]
        [Scenario("SCN-JC055-B-ONLY-ONCE")]
        public void TestCost_JC055_先打出后现身_只消费一笔()
        {
            var game = NewGame();
            GiveMana(game, 1, 8);
            string area = Area(game);
            var annie = OnField(game, Load(JcDir, "JC055_annisiduola"), 1, area);
            var carrier = OnField(game, Probe("T_s08_carrier_a", CardCategory.Character, 0), 1, area, markers: 3);
            AdvanceToAction(game, 1);
            Jc055Reduce(game, annie, carrier, 2);
            Assert.AreEqual(1, carrier.Counters["时间标志"], "代价已付：3 − 2 ＝ 1");

            var disaster = ToHand(game, Probe("T_s08_disaster_a", CardCategory.Sorcery, 4, "", "灾难"), 1);
            Assert.AreEqual(2, ModFor(game, disaster, "打出"), "前置：打出通道 −2");
            Assert.AreEqual(2, ModFor(game, disaster, "现身"), "前置：现身通道同样 −2（同一笔）");

            int before = game.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, disaster.UID, null, null),
                "前置：4 费灾难牌在 −2 后应能打出");
            Assert.AreEqual(before - 2, game.PlayerManager.GetAvailableMana(1), "实付＝4 − 2");

            Assert.AreEqual(0, ModFor(game, disaster, "打出"), "打出后该笔已消费");
            Assert.AreEqual(0, ModFor(game, disaster, "现身"),
                "同一笔只消费一次 ⇒ 现身通道不得再享受（拆成两笔会在这里露馅）");
            Assert.AreEqual(0, ActiveCostModCount(game), "条目已出栈，不是残留一条");
        }

        // ==================== ② JC055：先现身 → 打出不再享受 ====================

        /// <summary>
        /// `SCN-JC055-B-REVEAL-FIRST`／`SCN-JC055-B-ONLY-ONCE`：同一笔 X=2，
        /// 改由**暗藏者付费翻面**（`RevealCovert`，走"现身"通道）先消费（4 费实付 2），
        /// 随后正面打出一张灾难牌必须**付满 4**。
        /// </summary>
        [Scenario("SCN-JC055-B-REVEAL-FIRST")]
        public void TestCost_JC055_先现身后打出_只消费一笔()
        {
            var game = NewGame();
            GiveMana(game, 1, 10);
            string area = Area(game);
            var annie = OnField(game, Load(JcDir, "JC055_annisiduola"), 1, area);
            var carrier = OnField(game, Probe("T_s08_carrier_b", CardCategory.Character, 0), 1, area, markers: 3);
            AdvanceToAction(game, 1);
            Jc055Reduce(game, annie, carrier, 2);

            var covert = OnField(game, Probe("T_s08_covert_b", CardCategory.Character, 4, "", "灾难"), 1, area);
            covert.SetCovert(true);
            Assert.AreEqual(2, ModFor(game, covert, "现身"), "前置：现身通道 −2");

            int before = game.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(game.TurnManager.RevealCovert(1, covert.UID), "前置：付费翻面应成功");
            Assert.AreEqual(before - 2, game.PlayerManager.GetAvailableMana(1), "现身费＝4 − 2");
            ResolveStack(game);

            Assert.AreEqual(0, ModFor(game, covert, "现身"), "现身消费后条目已移除");
            var disaster = ToHand(game, Probe("T_s08_disaster_b", CardCategory.Sorcery, 4, "", "灾难"), 1);
            Assert.AreEqual(0, ModFor(game, disaster, "打出"),
                "同一笔只消费一次 ⇒ 打出通道不得再享受");

            int before2 = game.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, disaster.UID, null, null),
                "前置：付满 4 也应能打出");
            Assert.AreEqual(before2 - 4, game.PlayerManager.GetAvailableMana(1), "实付满 4（没有残余减免）");
        }

        // ==================== ③ 减免超过费用：实付 0 且仍只消费一次 ====================

        /// <summary>
        /// `SCN-JC055-B-ONLY-ONCE`：X=3 打 2 费灾难牌 ⇒ 费用夹到 0（不出现负数、不返还费用），
        /// 但**仍然消费这一笔**（口径：判据是"这张牌确实用到了减免"，与"是否真的扣了费"无关）。
        /// 旧坑：消费写在 `totalCost > 0` 分支里 ⇒ 费用被减到 0 时不消费，残留一笔继续减下一张。
        /// </summary>
        public void TestCost_JC055_减免超过费用_实付为零且只消费一次()
        {
            var game = NewGame();
            GiveMana(game, 1, 5);
            string area = Area(game);
            var annie = OnField(game, Load(JcDir, "JC055_annisiduola"), 1, area);
            var carrier = OnField(game, Probe("T_s08_carrier_c", CardCategory.Character, 0), 1, area, markers: 4);
            AdvanceToAction(game, 1);
            Jc055Reduce(game, annie, carrier, 3);

            var cheap = ToHand(game, Probe("T_s08_disaster_c", CardCategory.Sorcery, 2, "", "灾难"), 1);
            Assert.AreEqual(3, ModFor(game, cheap, "打出"), "前置：减免 3 ＞ 费用 2");

            int before = game.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, cheap.UID, null, null), "前置：应能打出");
            Assert.AreEqual(before, game.PlayerManager.GetAvailableMana(1), "费用夹到 0：一分不付也不返还");
            Assert.AreEqual(0, ModFor(game, cheap, "打出"), "减免被用到 ⇒ 必须消费（与是否扣费解耦）");
            Assert.AreEqual(0, ModFor(game, cheap, "现身"), "现身通道同样归零");
        }

        // ==================== ④ 查询不是消费；失败不消费 ====================

        /// <summary>
        /// `SCN-CONTRACT-COST-ONCE`：`GetCostModification` 是**只读查询**——
        /// 反复查（含另一通道）不得消耗条目；客户端做减费角标时会一遍遍查，查一次少一次就是 BUG。
        /// </summary>
        [Scenario("SCN-CONTRACT-COST-QUERY-NO-CONSUME")]
        public void TestCost_查询不消费()
        {
            var game = NewGame();
            GiveMana(game, 1, 6);
            string area = Area(game);
            var annie = OnField(game, Load(JcDir, "JC055_annisiduola"), 1, area);
            var carrier = OnField(game, Probe("T_s08_carrier_d", CardCategory.Character, 0), 1, area, markers: 2);
            AdvanceToAction(game, 1);
            Jc055Reduce(game, annie, carrier, 2);

            var disaster = ToHand(game, Probe("T_s08_disaster_d", CardCategory.Sorcery, 4, "", "灾难"), 1);
            int entries = ActiveCostModCount(game);
            Assert.AreEqual(1, entries, "前置：只登记了一笔");
            for (int i = 0; i < 3; i++)
            {
                Assert.AreEqual(2, ModFor(game, disaster, "打出"), $"第 {i + 1} 次查询仍为 2");
                Assert.AreEqual(2, ModFor(game, disaster, "现身"), $"第 {i + 1} 次现身查询仍为 2");
            }
            Assert.AreEqual(entries, ActiveCostModCount(game), "查询不改变条目数");
        }

        /// <summary>
        /// `SCN-CONTRACT-COST-ONCE`：**查询之后**因费用不足被拒 ⇒ 不得消费。
        /// 旧实现若把消费放在查询旁边（而不是支付成功之后），这条会红。
        /// </summary>
        public void TestCost_费用不足_查询后失败不消费()
        {
            var game = NewGame();
            GiveMana(game, 1, 1);                        // 只有 1 点可用费用
            string area = Area(game);
            var annie = OnField(game, Load(JcDir, "JC055_annisiduola"), 1, area);
            var carrier = OnField(game, Probe("T_s08_carrier_e", CardCategory.Character, 0), 1, area, markers: 2);
            AdvanceToAction(game, 1);
            Jc055Reduce(game, annie, carrier, 1);

            var disaster = ToHand(game, Probe("T_s08_disaster_e", CardCategory.Sorcery, 4, "", "灾难"), 1);
            Assert.AreEqual(1, ModFor(game, disaster, "打出"), "前置：减免 1");
            Assert.AreEqual(1, game.PlayerManager.GetAvailableMana(1), "前置：可用费用 1");

            Assert.IsFalse(game.PlayerActionService.PlayCard(1, disaster.UID, null, null),
                "4 − 1 ＝ 3 ＞ 可用 1 ⇒ 打出必须被拒");
            Assert.AreEqual(1, ModFor(game, disaster, "打出"), "被拒后减免仍在（查询不是消费）");
            Assert.AreEqual(1, ModFor(game, disaster, "现身"), "另一通道同样仍在");
            Assert.AreEqual(1, ActiveCostModCount(game), "条目未被摘掉");
            Assert.AreEqual(CardZone.Hand, disaster.CurrentZone, "卡没进堆叠，仍在手牌");
        }

        /// <summary>未进入付费阶段的拒绝（非暗藏者调 `RevealCovert`）同样不得消费。</summary>
        public void TestCost_被拒绝的发动不消费()
        {
            var game = NewGame();
            GiveMana(game, 1, 6);
            string area = Area(game);
            var annie = OnField(game, Load(JcDir, "JC055_annisiduola"), 1, area);
            var carrier = OnField(game, Probe("T_s08_carrier_f", CardCategory.Character, 0), 1, area, markers: 2);
            AdvanceToAction(game, 1);
            Jc055Reduce(game, annie, carrier, 2);

            var plain = OnField(game, Probe("T_s08_plain_f", CardCategory.Character, 3, "", "灾难"), 1, area);
            Assert.IsFalse(plain.IsCovert, "前置：这张不是暗藏者");
            Assert.IsFalse(game.TurnManager.RevealCovert(1, plain.UID), "非暗藏者不能付费翻面 ⇒ 被拒");
            Assert.AreEqual(2, ModFor(game, plain, "打出"), "被拒后减免仍在：" + "打出");
            Assert.AreEqual(2, ModFor(game, plain, "现身"), "被拒后减免仍在：现身");
            Assert.AreEqual(1, ActiveCostModCount(game), "条目未被摘掉");
        }

        // ==================== ⑤ 回合结束流失 ====================

        /// <summary>`SCN-JC055-B-ONLY-ONCE`：未使用的一次性减免随回合结束流失（"本回合中"的时效）。</summary>
        public void TestCost_回合结束未用即流失()
        {
            var game = NewGame();
            GiveMana(game, 1, 6);
            string area = Area(game);
            var annie = OnField(game, Load(JcDir, "JC055_annisiduola"), 1, area);
            var carrier = OnField(game, Probe("T_s08_carrier_g", CardCategory.Character, 0), 1, area, markers: 2);
            AdvanceToAction(game, 1);
            Jc055Reduce(game, annie, carrier, 2);

            var disaster = ToHand(game, Probe("T_s08_disaster_g", CardCategory.Sorcery, 4, "", "灾难"), 1);
            Assert.AreEqual(2, ModFor(game, disaster, "打出"), "前置：本回合内有效");

            game.EffectEngine.ExpireTurnEndEffects(game.TurnManager.TurnCount);
            Assert.AreEqual(0, ModFor(game, disaster, "打出"), "回合结束 → 流失");
            Assert.AreEqual(0, ModFor(game, disaster, "现身"), "两个通道一并流失");
            Assert.AreEqual(0, ActiveCostModCount(game), "条目已出栈");
        }

        // ==================== ⑥ XQ039：真实附属卡的双通道 ====================

        /// <summary>
        /// `SCN-XQ039-1-REDUCE-ONCE`／`SCN-XQ039-1-CHANNELS-SHARE-ONE`：
        /// 方碑徽记①（`组织:方碑序列`）先**打出**一张 2 费方碑序列牌（实付 1），现身通道随即归零。
        /// </summary>
        [Scenario("SCN-XQ039-1-REDUCE-ONCE")]
        public void TestCost_XQ039_先打出后现身_只消费一笔()
        {
            var game = NewGame();
            GiveMana(game, 1, 8);
            var emblem = AttachXq039ToCouncil(game, 1);
            AdvanceToAction(game, 1);
            Xq039Reduce(game, emblem, 1);

            var fangbei = ToHand(game, Probe("T_s08_fangbei_a", CardCategory.Sorcery, 2, "方碑序列"), 1);
            Assert.AreEqual(1, ModFor(game, fangbei, "打出"), "前置：打出通道 −1");
            Assert.AreEqual(1, ModFor(game, fangbei, "现身"), "前置：现身通道同样 −1（卡文『或翻面』）");

            int before = game.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, fangbei.UID, null, null), "前置：2 费牌应能打出");
            Assert.AreEqual(before - 1, game.PlayerManager.GetAvailableMana(1), "实付＝2 − 1");

            Assert.AreEqual(0, ModFor(game, fangbei, "打出"), "打出后已消费");
            Assert.AreEqual(0, ModFor(game, fangbei, "现身"), "同一笔只消费一次 ⇒ 现身归零");

            var otherOrg = ToHand(game, Probe("T_s08_otherog_a", CardCategory.Sorcery, 2, "帷幕守望"), 1);
            Assert.AreEqual(0, ModFor(game, otherOrg, "打出"), "只对【方碑序列】生效（条目已消费也让这条更严格）");
        }

        /// <summary>
        /// `SCN-XQ039-1-CHANNELS-SHARE-ONE`：先**付费翻面**一张 2 费方碑序列暗藏者（实付 1），
        /// 随后打出方碑序列牌必须付满 2。
        /// </summary>
        [Scenario("SCN-XQ039-1-CHANNELS-SHARE-ONE")]
        public void TestCost_XQ039_先现身后打出_只消费一笔()
        {
            var game = NewGame();
            GiveMana(game, 1, 8);
            var emblem = AttachXq039ToCouncil(game, 1);
            AdvanceToAction(game, 1);
            Xq039Reduce(game, emblem, 1);

            var covert = OnField(game, Probe("T_s08_fangbei_covert", CardCategory.Character, 2, "方碑序列"),
                1, Area(game));
            covert.SetCovert(true);
            Assert.AreEqual(1, ModFor(game, covert, "现身"), "前置：现身通道 −1");

            int before = game.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(game.TurnManager.RevealCovert(1, covert.UID), "前置：付费翻面应成功");
            Assert.AreEqual(before - 1, game.PlayerManager.GetAvailableMana(1), "现身费＝2 − 1");
            ResolveStack(game);

            var next = ToHand(game, Probe("T_s08_fangbei_b", CardCategory.Sorcery, 2, "方碑序列"), 1);
            Assert.AreEqual(0, ModFor(game, next, "打出"), "同一笔只消费一次 ⇒ 下一张不得再减");
            int before2 = game.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, next.UID, null, null), "前置：付满 2 应能打出");
            Assert.AreEqual(before2 - 2, game.PlayerManager.GetAvailableMana(1), "实付满 2");
        }

        // ==================== ⑦ 单通道默认不串台（U01 不许泛化） ====================

        /// <summary>
        /// U01 的红线：**默认仍是 `"打出"`**，只有卡自己写 `"打出,现身"` 才有双通道。
        /// 这里用 JC033（`ContinuousCostMod.CostScope="现身"`）做真实卡证据：
        /// 只减现身费、打出费一分不减 —— 反向也证明 `ScopeMatchesChannel` 没有退化成"任意通道都命中"。
        /// </summary>
        [Scenario("SCN-CONTRACT-COST-SINGLE-CHANNEL")]
        public void TestCost_单通道不串台_JC033持续只减现身()
        {
            var game = NewGame();
            GiveMana(game, 1, 6);
            var emblem = AttachToCouncil(game, "JC033_jiazuchuancheng", 1);
            Assert.IsNotNull(emblem, "前置：家族传承已结附本方秘社");

            var probe = OnField(game, Probe("T_s08_single_033", CardCategory.Character, 3), 1, Area(game));
            Assert.AreEqual(0, ModFor(game, probe, "打出"), "JC033 卡文只写『付费翻面』⇒ 打出通道不减");
            Assert.AreEqual(1, ModFor(game, probe, "现身"), "JC033 只减现身费 1");
            Assert.IsFalse(game.BuildSnapshot().CostMods.Exists(mod => mod.PlayerId == 1 && mod.Amount == 1),
                "只减现身的家族传承不得让客户端把一费手牌报价为零");

            // 引擎层默认值：不带通道参数的登记＝"打出"，现身侧不享受。
            var probe2 = OnField(game, Probe("T_s08_single_default", CardCategory.Character, 3), 1, Area(game));
            int revealBefore = ModFor(game, probe2, "现身");
            Assert.AreEqual(1, revealBefore, "前置：现身侧此刻只有 JC033 的 1 点");
            Assert.AreEqual(0, ModFor(game, probe2, "打出"), "前置：打出侧无减免");

            game.EffectEngine.ApplyCostModification(1, 1, game.TurnManager.TurnCount, "", consumeOnce: true);
            Assert.AreEqual(1, ModFor(game, probe2, "打出"), "缺省登记只作用于打出通道");
            Assert.AreEqual(1, game.BuildSnapshot().CostMods.FindAll(mod => mod.PlayerId == 1 && mod.Amount == 1).Count,
                "打出报价只含缺省登记的一笔");
            Assert.AreEqual(revealBefore, ModFor(game, probe2, "现身"),
                "缺省条目不得漏进现身通道（U01 不许把『凡写打出即含现身』泛化）");
        }

        /// <summary>
        /// 消费侧也按通道隔离：从"打出"通道消费，不得摘掉只服务"现身"的一次性条目
        /// （否则先打出一张牌就会顺手吃掉一张"只减翻面"的优惠）。
        /// </summary>
        public void TestCost_消费按通道隔离()
        {
            var game = NewGame();
            GiveMana(game, 1, 4);
            var solo = OnField(game, Probe("T_s08_solo", CardCategory.Character, 3, "T_s08_solo_org"),
                1, Area(game));
            game.EffectEngine.ApplyCostModification(1, 1, game.TurnManager.TurnCount, "T_s08_solo_org",
                consumeOnce: true, renewable: false, sourceUid: null, costScope: "现身");
            Assert.AreEqual(1, ModFor(game, solo, "现身"), "前置：现身侧一笔一次性");
            Assert.AreEqual(0, ModFor(game, solo, "打出"), "前置：该笔不服务打出通道");
            Assert.AreEqual(1, ActiveCostModCount(game), "前置：只有这一笔");

            game.EffectEngine.ConsumeCostModification(1, solo, "T_s08_solo_org", "打出");
            Assert.AreEqual(1, ModFor(game, solo, "现身"), "从打出通道消费不得摘掉现身侧条目");
            Assert.AreEqual(1, ActiveCostModCount(game), "条目仍在");

            game.EffectEngine.ConsumeCostModification(1, solo, "T_s08_solo_org", "现身");
            Assert.AreEqual(0, ModFor(game, solo, "现身"), "本通道消费才摘除");
            Assert.AreEqual(0, ActiveCostModCount(game), "条目已出栈");
        }
    }
}
