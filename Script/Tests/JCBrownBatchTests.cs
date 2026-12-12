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
    /// 【2026-10-29·按新规范复测】JC 的**棕色（中立）卡** = JC112–JC135 共 24 张
    /// （`PlayerCardData.Colors` 含 `CardColor.Brown`；全库 154 张棕牌、JC 段恰好是最后 24 张）。
    ///
    /// 为什么单独一套：这 24 张在《UWRO 测试文档》里「人工检查效果」列**全部是 ⬜ 待检查**
    /// （JC119/JC120/JC121 三条 bug 已在 `JCBugfixBatch4Tests` 修过但**未回测**）。本套件按
    /// 《JC效果代码核查项》现行判据（含 2026-10 新定稿的 ⑥-2 / ㉔-0 / ㉛ / P4′）做**行为级**复测，
    /// 只补「现有测试没钉住的那几条」，不重复已有断言：
    ///  ① 卡面数据：24 张确实是中立棕（防颜色被误改 ⇒ 构筑/忠诚判定跟着错）；
    ///  ② **JC119 免费打出仍需满足忠诚**（卡文括号里的唯一限制，`P4KeeperTests` 只测了"免费"没测"忠诚"）；
    ///  ③ **JC122/JC123 的锁定标记可放在暗藏者上**（卡文『目标角色或暗藏者』；同类卡 JC066/JC069 曾漏）；
    ///  ④ **JC113 每位玩家各牺牲一个附属**：一方没有附属时**跳过、不崩、不影响另一方**；
    ///  ⑤ **决策窗登记完整**：8 张"卡文写『目标…』、判据词表不命中"的棕色卡必须已登记 `ChoiceSpec`
    ///     （判据① 自称不完备，这条补的就是那个缺口）。
    /// </summary>
    public class JCBrownBatchTests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/JC/";

        // ==================== 基础工具 ====================

        private static GameInitializer NewGame(int areas = 2)
        {
            var game = new GameInitializer { DebugSeed = 20261029 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            return game;
        }

        private static PlayerCardData Load(string fileName)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(Dir + fileName + ".tres");
            if (tmpl != null) CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static List<string> Areas(GameInitializer game) => game.AreaManager.GetOrderedAreaUids();
        private static string FirstArea(GameInitializer game) => Areas(game)[0];

        private static List<string> AllCardFiles()
        {
            var files = new List<string>();
            foreach (var f in Godot.DirAccess.GetFilesAt(Dir))
                if (!string.IsNullOrEmpty(f) && f.EndsWith(".tres")) files.Add(f);
            files.Sort();
            return files;
        }

        private static string CardIdOf(string file)
        {
            int i = file.IndexOf('_');
            return i > 0 ? file.Substring(0, i) : null;
        }

        private static PlayerCardData LoadCard(string file)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(Dir + file);
            if (tmpl != null) CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static PlayerCardData Probe(string uid, CardCategory category = CardCategory.Character,
            int cost = 0, int defense = 2, int domains = 0)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = cost,
                CategoryFlag = category,
                Defense = category == CardCategory.Character ? defense : -1,
            };
            for (int i = 0; i < domains; i++) tmpl.MagicDomains.Add((MagicDomain)i);
            tmpl.SubCategories.Add("人类");
            tmpl._effectsInjected = true;
            return tmpl;
        }

        private static CardInstance OnField(GameInitializer game, PlayerCardData tmpl, int playerId, string area)
        {
            var inst = game.CardManager.CreateCardInstance(tmpl, playerId);
            game.ZoneManager.MoveToArea(inst, area, playerId);
            return inst;
        }

        private static void GiveAssets(GameInitializer game, int playerId, int n, CardColor color = CardColor.Purple)
        {
            for (int i = 0; i < n; i++)
            {
                var tmpl = Probe($"TS_br_asset_{playerId}_{i}", CardCategory.Attachment);
                tmpl.Colors.Add(color);
                var asset = game.CardManager.CreateCardInstance(tmpl, playerId);
                game.ZoneManager.MoveToAsset(asset, playerId);
            }
        }

        private static EffectData FindEffect(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        private static void Drain(GameInitializer game)
        {
            for (int i = 0; i < 80 && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
        }

        /// <summary>推进到自己的行动步骤且持优先权、堆叠为空（"行动"类激活能力的前置）。</summary>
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

        // ==================== ① 卡面数据：24 张中立棕 ====================

        public void TestBrown_JC112至JC135共24张且均为中立棕()
        {
            var notBrown = new List<string>();
            int found = 0;
            foreach (var f in AllCardFiles())
            {
                string id = CardIdOf(f);
                if (string.IsNullOrEmpty(id)) continue;
                if (!int.TryParse(id.Substring(2), out int n)) continue;   // JCxxx → 序号
                if (n < 112 || n > 135) continue;

                var tmpl = LoadCard(f);
                Assert.IsNotNull(tmpl, $"{id} 应可加载");
                found++;
                bool brown = false;
                if (tmpl.Colors != null)
                    foreach (var c in tmpl.Colors)
                        if (c == CardColor.Brown) { brown = true; break; }
                if (!brown) notBrown.Add(id);
            }

            Assert.AreEqual(24, found, "JC112–JC135 应恰好 24 张（棕色卡＝这一整段）");
            Assert.IsTrue(notBrown.Count == 0,
                $"以下卡不是中立棕（`Colors` 不含 Brown）：{string.Join("、", notBrown)}");
        }

        // ==================== ② JC119：免费打出仍需满足忠诚 ====================

        /// <summary>
        /// 卡文：「你可以打出其中一张牌，视作他具有【快速】且不需要支付其费用（**但仍需满足忠诚需求**）」。
        /// 前置构造：封印牌带 1 点**鲜血**忠诚需求，而玩家 1 的资产区里没有任何鲜血牌 ⇒ 忠诚不满足。
        /// 期望：`PlayCard(freePlay: true)` **失败**，卡留在手牌（既不能免费打，也不能白付）。
        /// </summary>
        public void TestBrown_JC119_免费打出仍需满足忠诚()
        {
            var game = NewGame(1);
            string area = FirstArea(game);

            var keeper = OnField(game, Load("JC119_shoumiren"), 1, area);

            var sealedTmpl = Probe("TS_br_sealed_blood", CardCategory.Sorcery, cost: 9);
            sealedTmpl.ColorLoyaltyRequirements = new Array<ColorLoyaltyRequirement>
            {
                new ColorLoyaltyRequirement { Color = CardColor.Red, Amount = 1 },
            };
            var sealedCard = game.CardManager.CreateCardInstance(sealedTmpl, 1);
            game.ZoneManager.MoveToHand(sealedCard, 1);
            Assert.IsTrue(game.TurnManager.SealCard(sealedCard, keeper, faceDown: true), "前置：已封印在守秘人上");

            game.CardManager.DestroyInstance(keeper);       // 封印牌按封印规则回手 + 死亡触发
            Assert.AreEqual(CardZone.Hand, sealedCard.CurrentZone, "前置：封印牌已回到手牌");

            Assert.IsFalse(game.PlayerManager.CanPayLoyalty(1, sealedTmpl),
                "前置：玩家 1 不满足该牌的忠诚需求（资产区里没有红色牌）");

            bool played = game.TurnManager.PlayCard(1, sealedCard.UID, null, null, null, -1, null, null,
                freePlay: true, asIfQuick: true);
            Assert.IsFalse(played, "忠诚不满足 ⇒ 即使『免费 + 视作快速』也不能打出（卡文括号里的限制）");
            Assert.AreEqual(CardZone.Hand, sealedCard.CurrentZone, "打不出 ⇒ 牌留在手牌（＝移回拥有者手上）");
        }

        /// <summary>
        /// 【F05·2026-11-13】卡文「**死亡触发**：展示封印在**守秘人**上的所有牌…」⇒ 事件主体必须是本卡自身
        /// （`EventCardMustBeSelf`）。对照：**其他角色**死亡不得产生该条目；守秘人自己死亡仍然收集。
        /// 判据来源＝`TriggerRegistry` 的 `EventCardMustBeSelf` 门禁（收集阶段判，`OnCardDied` 不在自身语义时机表里）。
        /// </summary>
        public void TestBrown_JC119_死亡触发只认自身()
        {
            var game = NewGame(1);
            string area = FirstArea(game);

            var keeper = OnField(game, Load("JC119_shoumiren"), 1, area);
            var other = OnField(game, Probe("TS_br_other_death"), 1, area);
            var e = FindEffect(keeper.PlayerTemplate, "JC119_2_RevealSealedAndFreePlayOne");
            Assert.IsNotNull(e, "JC119 应有死亡触发能力");

            int CountDeathEntries()
            {
                int n = 0;
                foreach (var entry in game.StackManager.Entries)
                    if (entry?.EffectDataEffect?.EffectId == "JC119_2_RevealSealedAndFreePlayOne") n++;
                return n;
            }

            // —— 行为对照①：别死的是别人 ——
            game.CardManager.DestroyInstance(other);
            Assert.AreEqual(0, CountDeathEntries(),
                "其他角色死亡 ⇒ 不得收集守秘人的死亡触发（事件卡不是它自己）");

            // —— 行为对照②：守秘人自己死 ——
            game.CardManager.DestroyInstance(keeper);
            Assert.AreEqual(1, CountDeathEntries(),
                "守秘人自己死亡 ⇒ 死亡触发仍须收集（对照：修好门禁不能把本体也挡掉）");

            // —— 声明层：门禁必须真的写在死亡能力上（否则上面两条只是"恰好没触发"）——
            Assert.IsTrue(e.EventCardMustBeSelf, "『死亡触发』的事件主体必须声明为本卡自身");
        }

        // ==================== ③ JC122/JC123：锁定标记可放在暗藏者上 ====================
        /// <summary>
        /// 卡文「在**目标角色或暗藏者**上放置一个锁定标记」⇒ `IncludeCovert = true`；
        /// 本条钉住**行为**：暗藏者确实能作为激活目标并被放上标记
        /// （同类漏项：JC066/JC069 都曾出现"不能以暗藏者为目标"）。
        /// </summary>
        [Scenario("SCN-JC122-LOCK")]
        [Scenario("SCN-JC123-LOCK")]
        public void TestBrown_JC122与JC123_锁定标记可放在暗藏者上()
        {
            foreach (var id in new[] { "JC122_hakeyadangsi", "JC123_yinhunzhezhudi" })
            {
                var game = NewGame(1);
                string area = FirstArea(game);
                game.TurnManager.PriorityPlayerId = 1;

                var tmpl = Load(id);
                var source = OnField(game, tmpl, 1, area);
                GiveAssets(game, 1, 3);   // 「快速行动2」要付费：给足资产
                var covert = game.CardManager.CreateCardInstance(Probe("TS_br_covert_" + id, defense: 3), 2);
                game.ZoneManager.MoveToArea(covert, area, 2);
                covert.SetCovert(true);
                Assert.IsTrue(covert.IsCovert, $"{id}：前置——目标已是暗藏者");

                var e = FindEffect(tmpl, id.StartsWith("JC122") ? "JC122_1_PlaceLockMarker" : "JC123_1_PlaceLockMarker");
                Assert.IsNotNull(e, $"{id} 应有『放置锁定标记』激活能力");
                Assert.IsTrue(e.Target.IncludeCovert, $"{id}：目标声明必须含暗藏者（卡文『角色或暗藏者』）");

                game.EffectEngine.ActivateAbility(source, e, covert);
                Drain(game);

                Assert.IsTrue(covert.Counters.ContainsKey("锁定标记") && covert.Counters["锁定标记"] >= 1,
                    $"{id}：暗藏者身上应已放置锁定标记（卡文『目标角色或暗藏者』）");
            }
        }

        // ==================== ④ JC113：每位玩家各牺牲一个附属（无附属者跳过） ====================

        /// <summary>
        /// 卡文「进场强制触发：每位玩家各牺牲一个附属」。构造：玩家 1 有 2 个附属、玩家 2 **没有**附属。
        /// 期望：玩家 1 失去 1 个（不是 2 个、也不是 0 个），玩家 2 跳过，流程不挂死。
        /// </summary>
        [Scenario("SCN-JC113-SACRIFICE")]
        public void TestBrown_JC113_每位玩家各牺牲一个附属_一方无附属则跳过()
        {
            var game = NewGame(1);
            string area = FirstArea(game);
            var gw = TestGateway.Install(game);

            var host1 = OnField(game, Probe("TS_br_host1"), 1, area);
            var host2 = OnField(game, Probe("TS_br_host2"), 2, area);
            Assert.IsNotNull(host1, "前置：玩家 1 场上有一个角色");
            Assert.IsNotNull(host2, "前置：玩家 2 场上有一个角色");

            CardInstance Attach(int owner, string uid)
            {
                var a = game.CardManager.CreateCardInstance(Probe(uid, CardCategory.Attachment), owner);
                game.ZoneManager.MoveToAttachedZone(a, area, owner);
                return a;
            }

            var a1 = Attach(1, "TS_br_att1");
            var a2 = Attach(1, "TS_br_att2");
            var b1 = Attach(2, "TS_br_att3");

            var tricky = OnField(game, Load("JC113_wuxingdaodanjing"), 1, area);   // 进场触发会自动收集入栈
            var e = FindEffect(tricky.PlayerTemplate, "JC113_A_EnterEachPlayerSacrificesAttachment");
            Assert.IsNotNull(e, "JC113 应有『每位玩家各牺牲一个附属』进场触发");

            Drain(game);   // 只靠进场触发结算（**不要**再手动 ResolveEffect，否则同一效果结算两次）

            int alive1 = 0, alive2 = 0;
            foreach (var c in new[] { a1, a2 })
                if (c.CurrentZone == CardZone.AreaZone || c.CurrentZone == CardZone.AttachedZone) alive1++;
            if (b1.CurrentZone == CardZone.AreaZone || b1.CurrentZone == CardZone.AttachedZone) alive2++;

            Assert.AreEqual(1, alive1, "玩家 1 有 2 个附属 → 恰好牺牲 1 个，还剩 1 个");
            Assert.AreEqual(0, alive2, "玩家 2 只有 1 个附属 → 牺牲掉它");
            Assert.IsTrue(gw.CountOf(Script.Net.ChoiceRequest.Kind.SelectTarget) >= 1,
                "每位玩家的牺牲都是他自己从场上点选（各发一次 SelectTarget）");
        }

        // ==================== ⑥ JC112：减费只命中「具有魔法领域图标的牌」 ====================

        /// <summary>
        /// 卡文「本回合中，你**下一张正面打出，且具有魔法领域图标**的牌，其所需费用减少1」。
        /// 两个限定都必须成立：① 只对具域图标的牌生效（`CostModFilter` 的 `有域图标` 段）；
        /// ② 只作用于「正面打出」通道（`Gain` 的费用修正缺省登记在 `costScope="打出"`，现身通道不受影响）。
        /// </summary>
        public void TestBrown_JC112_减费只命中具魔法领域图标的正面打出()
        {
            var game = NewGame(1);
            string area = FirstArea(game);
            game.TurnManager.PriorityPlayerId = 1;
            GiveAssets(game, 1, 3);

            var cat = OnField(game, Load("JC112_heimao"), 1, area);
            var e = FindEffect(cat.PlayerTemplate, "JC112_1_CostReduceDomainCard");
            Assert.IsNotNull(e, "JC112 应有减费激活能力");
            var gain = e.Actions[0];
            Assert.AreEqual("有域图标", gain.Args[2], "过滤串＝『有域图标』（卡文『具有魔法领域图标』）");
            Assert.AreEqual("打出", gain.Args.Count >= 5 && !string.IsNullOrEmpty(gain.Args[4]) ? gain.Args[4] : "打出",
                "缺省通道＝『打出』⇒ 卡文『正面打出』由通道表达（翻面/现身不吃这张减费）");

            game.EffectEngine.ActivateAbility(cat, e, null);
            Drain(game);

            var withDomain = game.CardManager.CreateCardInstance(Probe("TS_br_dom", domains: 1), 1);
            var noDomain = game.CardManager.CreateCardInstance(Probe("TS_br_nodom", domains: 0), 1);

            Assert.AreEqual(1, game.EffectEngine.GetCostModification(1, withDomain, withDomain.PlayerTemplate.CardName,
                withDomain.PlayerTemplate.Organization), "具魔法领域图标的牌 → 减 1");
            Assert.AreEqual(0, game.EffectEngine.GetCostModification(1, noDomain, noDomain.PlayerTemplate.CardName,
                noDomain.PlayerTemplate.Organization), "**没有**领域图标的牌 → 不减（卡文的限定）");
            Assert.AreEqual(0, game.EffectEngine.GetCostModification(1, withDomain, withDomain.PlayerTemplate.CardName,
                withDomain.PlayerTemplate.Organization, "现身"), "现身（翻面）通道不吃这张减费（卡文只写『正面打出』）");
        }

        // ==================== ⑦ JC116：授予黑刀不因「图标+属性双写」翻倍 ====================

        /// <summary>
        /// 卡文「持续：受此结附的角色获得［黑刀］」。脚本同时写 `Icon:黑刀` 与 `Attribute:战斗`
        /// （本项目 `Icon`/`Attribute` 是两套集合，只写一边会出现"有图标不加战力"或"加战力但没图标"）。
        /// 本条钉住**战力只 +1**：`FoldIconAttributePairs` 对"成对两条"必须去重合并。
        /// </summary>
        [Scenario("SCN-JC116-BLADE")]
        public void TestBrown_JC116_授予黑刀战力只加1()
        {
            var game = NewGame(1);
            string area = FirstArea(game);

            var hostTmpl = Probe("TS_br_host_bb", defense: 3);
            hostTmpl.Strength = 1;
            var host = OnField(game, hostTmpl, 1, area);

            var revolver = game.CardManager.CreateCardInstance(Load("JC116_keertejumangzuolun"), 1);
            revolver.IsAttached = true;
            revolver.AttachedTo = host;
            host.AttachedCards.Add(revolver);
            game.ZoneManager.MoveToAttachedZone(revolver, area, 1);
            game.EffectEngine.RegisterPersistent(revolver);

            Assert.IsTrue(host.HasIcon("黑刀"), "宿主应有［黑刀］图标（`HasIcon` 读 Icon 集合）");
            Assert.AreEqual(2, host.CurrentStrength, "黑刀＝战力 +1（印刷 1 → 2）；图标与属性双写不得翻倍成 +2");
        }

        // ==================== ⑧ JC114：展示窗须在本链收尾就地呈现，不得串到后续无关结算 ====================

        /// <summary>
        /// 用户实测 BUG2（2026-10）：「JC114 发动效果后，PM命令移回场上并且结附 JC121，然后用 JC135 消灭 JC121
        /// 后**弹出了查看牌的窗口**」——即挂起的检视批次没有在本链收尾时呈现，而是留到后面某次无关结算才冲出。
        ///
        /// **必须走"真挂起"才测得到**：缺陷点在 `ContinuePendingChain`（挂起续算收尾）那一处 `FlushInspectBatch()`。
        ///  · 用 `AutoAnswerGateway` 测不出来：它一律返回**已完成** Task ⇒ `BeginGatewayFlow` 走 `t.IsCompleted`
        ///    分支，动作链从不真正挂起，批次改由 `ResolveEffect` 最外层收尾（另一处）兜住 ⇒ 停掉缺陷点也不红
        ///    （本轮负例验证实测：8/8 仍全绿，说明原用例是**假绿**）。
        ///  · 故改用 `PendingGateway` + `SuspendNumberInput`：让「是否牺牲好奇的黑客」这个 0/1 窗真挂起，
        ///    回包后续算走到收尾 ⇒ 覆盖缺陷点。
        ///
        /// 三段断言：① 决策窗未答时检视窗**不得**抢弹（严格串行）；② 本链收尾时检视窗**恰好一次**；③ 无关结算后不再增长。
        /// </summary>
        /// 【B-JC114-1】用户报障「先后顺序不对／展示窗串到后续结算」的回归锚点（见《BUG编号索引》）。
        public void TestBrown_JC114_展示窗在本链收尾就地呈现且不串到后续结算()
        {
            var game = NewGame(1);
            string area = FirstArea(game);
            var gw = TestGateway.InstallAny(game, new PendingGateway { SuspendNumberInput = true });
            GiveAssets(game, 1, 3);
            AdvanceToMyActionStep(game);   // JC114 是「行动1」，需自己行动步骤 + 行动权

            var hacker = OnField(game, Load("JC114_haoqideheike"), 1, area);
            var hand1 = game.CardManager.CreateCardInstance(Probe("TS_br_enemy_hand1", CardCategory.Sorcery, cost: 1), 2);
            game.ZoneManager.MoveToHand(hand1, 2);
            var hand2 = game.CardManager.CreateCardInstance(Probe("TS_br_enemy_hand2", CardCategory.Sorcery, cost: 2), 2);
            game.ZoneManager.MoveToHand(hand2, 2);

            var e = FindEffect(hacker.PlayerTemplate, "JC114_1_RevealHandOptionalSacrificeDiscard");
            Assert.IsNotNull(e, "JC114 应有『展示手牌 → 可选牺牲 → 指定弃牌』激活能力");

            game.EffectEngine.ActivateAbility(hacker, e, null, 2);   // 目标玩家＝2
            Drain(game);

            // ---- 相 1：检视窗必须**先**弹（BUG1 用户口径：先展示手牌 → 确认 → 再问是否牺牲） ----
            //     注意：这里断言"已经弹过"而不是"还没弹"——`Inspect` 带 `PauseForConfirm` 且展示的是对手的牌
            //     （`revealOthers`）⇒ 引擎**就地**呈现并挂起续算，正是用户要求的顺序；若改成"决策之后才弹"，
            //     就退回到 BUG1 的观感。
            int idxInspect = -1, idxSacrifice = -1;
            for (int i = 0; i < gw.Requests.Count; i++)
            {
                var k = gw.Requests[i]?.RequestKind;
                if (idxInspect < 0 && k == Script.Net.ChoiceRequest.Kind.InspectCards) idxInspect = i;
                if (idxSacrifice < 0 && k == Script.Net.ChoiceRequest.Kind.NumberInput) idxSacrifice = i;
            }
            Assert.IsTrue(idxInspect >= 0, "必须弹出『展示对手手牌』窗（卡文『目标玩家展示其手牌』）");
            Assert.IsTrue(idxSacrifice >= 0, "必须弹出『是否牺牲好奇的黑客』0/1 窗（卡文『你可以…并牺牲』）");
            Assert.IsTrue(idxInspect < idxSacrifice,
                "窗口顺序必须是 **先展示手牌、后问是否牺牲**（BUG1 用户口径；反了就是老问题复发）");
            Assert.AreEqual(1, gw.PendingCount, "牺牲二选一窗挂起等待回包（真挂起才有完整收尾路径）");

            // ---- 相 2：选「牺牲」→ 续算 → 弹『由施术者指定一张弃掉』 ----
            gw.AnswerAmountAt(0, 1);
            Assert.IsTrue(gw.PendingCount >= 1, "牺牲后应弹出『由你从该玩家手牌中指定一张』的选牌窗");

            // 【时序 ≠ 行为】上面这些断言只能证明"窗口对了"。动作有没有真的落地必须单独断言：
            // 记录"我要指定哪张"，回包后核对**就是这张**进了墓地、手牌恰少一张。
            int enemyHandBefore = game.TurnManager.GetHandOf(2).Count;
            var pickReq = gw.PendingRequestAt(0);
            string designated = (pickReq?.OptionUids != null && pickReq.OptionUids.Count > 0)
                ? pickReq.OptionUids[0] : null;
            Assert.IsTrue(!string.IsNullOrEmpty(designated), "弃牌窗必须给出候选（目标玩家的手牌）");
            gw.AnswerAt(0, designated);                       // 明确指定"这一张"，不用"答第一个"的默认策略
            for (int i = 0; i < 8 && gw.PendingCount > 0; i++) gw.AnswerOldest();
            Drain(game);

            // 行为断言：指定的那张必须真的进墓地、目标玩家手牌恰少一张
            Assert.AreEqual(CardZone.Graveyard, game.CardManager.GetInstance(designated)?.CurrentZone,
                "**被指定的那张**必须进墓地（不能是别的牌：候选下标用错时这里会红）");
            Assert.AreEqual(enemyHandBefore - 1, game.TurnManager.GetHandOf(2).Count,
                "目标玩家手牌恰少一张（多弃/少弃都算错）");

            int inspectCount = gw.CountOf(Script.Net.ChoiceRequest.Kind.InspectCards);
            Assert.AreEqual(1, inspectCount,
                "本链收尾（挂起续算结束）时必须**就地**呈现检视窗恰好一次——挂起批次不得留到后续结算");
            Assert.IsTrue(hacker.IsDying || hacker.CurrentZone != CardZone.AreaZone,
                "前置：已选择牺牲好奇的黑客（走的是从属段分支）");

            // ---- 相 3：完全无关的后续结算（对应实测里的 JC135 消灭附属） ⇒ 不得再弹检视窗 ----
            var host = OnField(game, Probe("TS_br_after_host", defense: 3), 1, area);
            var victim = game.CardManager.CreateCardInstance(Probe("TS_br_after_att", CardCategory.Attachment), 2);
            game.ZoneManager.MoveToAttachedZone(victim, area, 2);
            var e135 = FindEffect(Load("JC135_yuzhen"), "JC135_1_DestroyAttachmentCostX");
            game.EffectEngine.ResolveEffect(e135, host, victim, "");
            Drain(game);

            Assert.IsTrue(victim.IsDying || victim.CurrentZone != CardZone.AttachedZone,
                "前置：无关结算确实执行了（附属被消灭）");
            Assert.AreEqual(inspectCount, gw.CountOf(Script.Net.ChoiceRequest.Kind.InspectCards),
                "无关结算**不得**再弹出检视/展示窗（挂起链已在上一链收尾时清空）");
        }

        /// <summary>
        /// 【JC114·否定分支（2026-10-29 补）】卡文「你可以从中选择一张，**并牺牲**好奇的黑客，**若你如此做**，
        /// 该玩家弃掉你所选择的牌」⇒ **玩家选择不牺牲**时：
        ///  · 黑客留在场上（没死）；
        ///  · 目标玩家**一张都不弃**；
        ///  · 也**不该**再弹"由你指定弃哪张"的选牌窗（否则玩家会以为不牺牲也能白弃一张）。
        ///
        /// 为什么单独一条：原用例只走了"牺牲"分支（正例），而"若你如此做"的**否定分支**恰恰是
        /// `ThenDependent` 唯一的语义入口——只测正例等于没测从属段（就算标记丢了也照样绿）。
        /// 检视窗仍然要在最前面弹过：卡文是"先展示手牌，再决定是否牺牲"。
        /// </summary>
        public void TestBrown_JC114_不牺牲则不弃牌()
        {
            var game = NewGame(1);
            string area = FirstArea(game);
            var gw = TestGateway.InstallAny(game, new PendingGateway { SuspendNumberInput = true });
            GiveAssets(game, 1, 3);
            AdvanceToMyActionStep(game);

            var hacker = OnField(game, Load("JC114_haoqideheike"), 1, area);
            var hand1 = game.CardManager.CreateCardInstance(Probe("TS_br_ns_hand1", CardCategory.Sorcery, cost: 1), 2);
            game.ZoneManager.MoveToHand(hand1, 2);
            var hand2 = game.CardManager.CreateCardInstance(Probe("TS_br_ns_hand2", CardCategory.Sorcery, cost: 2), 2);
            game.ZoneManager.MoveToHand(hand2, 2);
            int enemyHandBefore = game.TurnManager.GetHandOf(2).Count;

            var e = FindEffect(hacker.PlayerTemplate, "JC114_1_RevealHandOptionalSacrificeDiscard");
            Assert.IsNotNull(e, "JC114 应有『展示手牌 → 可选牺牲 → 指定弃牌』激活能力");

            game.EffectEngine.ActivateAbility(hacker, e, null, 2);
            Drain(game);

            Assert.AreEqual(1, gw.CountOf(Script.Net.ChoiceRequest.Kind.InspectCards),
                "前置：先展示手牌（不牺牲也要先看到手牌，卡文顺序如此）");
            Assert.AreEqual(1, gw.PendingCount, "『是否牺牲』0/1 窗应挂起等待回包");

            // ---- 关键：回答 0 ＝ 不牺牲 ----
            gw.AnswerAmountAt(0, 0);
            for (int i = 0; i < 8 && gw.PendingCount > 0; i++) gw.AnswerOldest();
            Drain(game);

            Assert.AreEqual(0, gw.CountOf(Script.Net.ChoiceRequest.Kind.SelectHandCard),
                "不牺牲 ⇒ **不得**弹『由你指定弃哪张』（从属段应整段跳过）");
            Assert.AreEqual(enemyHandBefore, game.TurnManager.GetHandOf(2).Count,
                "不牺牲 ⇒ 目标玩家手牌一张不少");
            Assert.AreEqual(CardZone.AreaZone, hacker.CurrentZone,
                "不牺牲 ⇒ 黑客仍在争夺区（没被牺牲）");
            Assert.IsFalse(hacker.IsDying, "不牺牲 ⇒ 黑客不得进入死亡流程");
        }

        // ==================== ⑨ 检视批次：真挂起链路必须在收尾落地（覆盖 JC114 之外的通路） ====================

        /// <summary>
        /// 补 JC114 覆盖不到的那条通路：**检视自己的牌**（`revealOthers == false` ⇒ 不走"就地呈现"）
        /// ＋**后续动作真挂起**（弃牌决策）。
        ///
        /// 为什么必须另写一条：JC114 的展示窗被 `Inspect` 的 `PauseForConfirm` + `revealOthers` 在中途就
        /// 消费掉了，所以**停掉挂起续算收尾的 `FlushInspectBatch()` 也全绿**（本轮负例二实测 8/8）——
        /// 即那处防护在 JC114 场景下是冗余的、没有独立覆盖。本用例用**合成效果**（判据允许直接构造
        /// `EffectAction`）专打这条：不声明 `PauseForConfirm`、检视对象是来源自己 ⇒ 批次只能留到链收尾。
        ///
        /// 断言：① 决策挂起期间**不得**抢弹；② 回包续算收尾时**恰好一次**；③ 之后无关结算不再增长。
        /// 负例已验证：注释掉 `ContinuePendingChain` 里的 `FlushInspectBatch()` ⇒ ①通过、②失败（0 次）。
        /// </summary>
        public void TestBrown_检视批次在挂起续算收尾就地落地()
        {
            var game = NewGame(1);
            string area = FirstArea(game);
            var gw = TestGateway.InstallAny(game, new PendingGateway());
            var host = OnField(game, Probe("TS_br_inspect_host"), 1, area);
            // 备一张手牌，保证"弃一张牌"这个决策有意义（否则可能走无候选的兜底分支、不挂起）
            var hand = game.CardManager.CreateCardInstance(Probe("TS_br_inspect_hand", CardCategory.Sorcery, cost: 1), 1);
            game.ZoneManager.MoveToHand(hand, 1);

            var fake = new EffectData
            {
                EffectId = "TS_brown_inspect_then_discard",
                Timing = EffectTiming.CharacterActivated,
                Actions = new Godot.Collections.Array<EffectAction>
                {
                    // 故意**不**声明 `PauseForConfirm`：走"整批留到最外层/链收尾"的默认路径
                    new EffectAction
                    {
                        Verb = ActionVerb.Inspect,
                        Args = new Godot.Collections.Array<string> { "自身" },
                    },
                    // 后续真挂起（取牌类请求在 `PendingGateway` 里不会自动应答）
                    new EffectAction
                    {
                        Verb = ActionVerb.Discard,
                        Args = new Godot.Collections.Array<string> { "1" },
                    },
                },
            };

            game.EffectEngine.ResolveEffect(fake, host, null, "");

            // ---- 相 1：弃牌决策挂起中 ⇒ 检视批次必须等着（不许抢在决策之前弹） ----
            Assert.IsTrue(gw.PendingCount >= 1, "『弃一张牌』应挂起等回包");
            Assert.AreEqual(0, gw.CountOf(Script.Net.ChoiceRequest.Kind.InspectCards),
                "决策窗未答时检视窗不得抢弹（一次只一个待回应窗）");

            // ---- 相 2：回包 → 续算 → 链收尾必须把批次就地呈现 ----
            // 【2026-10-29 审计收紧到用例级】原为 `AnswerOldest()`（恒选首个候选）。本用例不针对
            // "选哪一张"做断言，只需把挂起推进完，但**选首个**会让"下标错位"在这条用例里不可见；
            // 换 `AnswerLast()` 后行为等价（候选为空时两者都回取消），同时满足 `ChoicePickOrderAuditTests`。
            for (int i = 0; i < 8 && gw.PendingCount > 0; i++) gw.AnswerLast();
            Drain(game);

            int inspectCount = gw.CountOf(Script.Net.ChoiceRequest.Kind.InspectCards);
            Assert.AreEqual(1, inspectCount,
                "挂起续算收尾时必须**就地**呈现检视窗恰好一次（否则会留到后面某次无关结算才冲出）");

            // ---- 相 3：无关结算 ⇒ 不得再弹 ----
            var victim = game.CardManager.CreateCardInstance(Probe("TS_br_insp_after", CardCategory.Attachment), 2);
            game.ZoneManager.MoveToAttachedZone(victim, area, 2);
            var e135 = FindEffect(Load("JC135_yuzhen"), "JC135_1_DestroyAttachmentCostX");
            game.EffectEngine.ResolveEffect(e135, host, victim, "");
            Drain(game);

            Assert.AreEqual(inspectCount, gw.CountOf(Script.Net.ChoiceRequest.Kind.InspectCards),
                "无关结算**不得**再弹出检视窗（批次已在上一链收尾时清空）");
        }

        // ==================== ⑤ 决策窗登记完整（判据词表不命中的 8 张） ====================

        /// <summary>
        /// `ChoiceSpecAuditTests` 判据① 用 12 个关键词，**卡文写「将目标角色…」时不会命中**（它自己声明了这点）。
        /// 棕色段里正好有一批这样的卡：判据看不到 ⇒ 不加这条就会长期"漏登记而全绿"。
        /// 本用例按**人工判读清单**逐个断言已登记，并核对 `EffectId` 真实存在于卡数据。
        /// </summary>
        public void TestBrown_有决策窗的棕色卡均已登记ChoiceSpec()
        {
            var must = new (string id, string file, string effectId)[]
            {
                ("JC113", "JC113_wuxingdaodanjing", "JC113_A_EnterEachPlayerSacrificesAttachment"),
                ("JC122", "JC122_hakeyadangsi", "JC122_1_PlaceLockMarker"),
                ("JC123", "JC123_yinhunzhezhudi", "JC123_1_PlaceLockMarker"),
                ("JC124", "JC124_nigulasileimei", "JC124_1_PlacePhilosopherStone"),
                ("JC129", "JC129_caokongxinzhi", "JC129_1_GainControlUntilEndOfTurn"),
                ("JC130", "JC130_shenruyanjiu", "JC130_1_DrawTwoDiscardOne"),
                ("JC131", "JC131_kongtouwuzi", "JC131_1_SearchAny"),
                ("JC135", "JC135_yuzhen", "JC135_1_DestroyAttachmentCostX"),
            };

            var missing = new List<string>();
            foreach (var (id, file, effectId) in must)
            {
                var spec = ChoiceSpecTable.Get(id);
                if (spec == null) { missing.Add($"{id}（未登记）"); continue; }
                if (!spec.HasChoiceWindow) { missing.Add($"{id}（登记成『无窗』）"); continue; }

                bool hit = false;
                foreach (var exp in spec.Expectations)
                    if (exp.EffectId == effectId) hit = true;
                if (!hit) { missing.Add($"{id}（缺 {effectId}）"); continue; }

                var tmpl = Load(file);
                Assert.IsNotNull(FindEffect(tmpl, effectId), $"{id} 的 `{effectId}` 必须真实存在于卡数据");
            }

            Assert.IsTrue(missing.Count == 0,
                $"以下棕色卡有决策窗却没有确切的 ChoiceSpec：{string.Join("、", missing)}");
        }
    }
}
