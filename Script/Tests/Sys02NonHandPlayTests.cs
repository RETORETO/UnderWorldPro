using System.Collections.Generic;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;

namespace Script.Tests
{
    /// <summary>
    /// 【SYS-03a · B2-2 非手牌打出（2026-11-26）】按《旧卡新规范接入总方案》批次 2 补齐
    /// 「从声明和权限投影枚举墓地、封印及其他支持区位，打通选目标、扣费与入栈」的**真实链路**证据。
    ///
    /// <para>**为什么另开一套**：这批卡的既有用例只查权限函数（`HasPlaySourcePermission` /
    /// `IsOwnHandCharacterPlayBlocked`）或直接 `ResolveEffect`，证明的是「声明对了」；
    /// 但一条都没走 `TurnManager.PlayCard` 完成一次**从墓地／封印区打出**。声明对而入口没接，
    /// 玩家看到的就是「墓地面板双击没反应」，而所有既有用例照样全绿（JZ052 就曾是这个症状）。</para>
    ///
    /// <para>**落点口径（B2-1 已固化，本批直接用）**：打出的落点＝本次声明的**目标地区**，
    /// 与来源区（手牌／墓地／封印区）无关。卡文「如同其在你手中一样」＝完全按手牌规则，
    /// 因此落点由玩家选、绝不固定回墓地或封印宿主所在地区。</para>
    ///
    /// <para>**判据**：每条至少含一条「入口没接就必然红」的断言（成功打出＋落点地区正确＋源区清空），
    /// 并配负例（无法定条件 / 无合法额外费用 / 缺落点）验「拒的时候无副作用」——
    /// 卡仍在源区、费用未扣、堆叠为空。</para>
    /// </summary>
    public class Sys02NonHandPlayTests : TestRunner
    {
        // ==================== 夹具 ====================

        /// <summary>三地区对局：非手牌打出的落点必须是**玩家声明的那个地区**，两地区不够做对照。</summary>
        private static GameInitializer Game()
        {
            var g = new GameInitializer { DebugSeed = 20261126 };
            g.InitializeAll();
            g.StartMatch();
            g.PlayerActionService.SetupInitialAreas(3);
            g.TurnManager.SetTriggerView(new EnterAllTriggerView());
            return g;
        }

        private static List<string> Areas(GameInitializer g) => g.AreaManager.GetOrderedAreaUids();

        private static PlayerCardData LoadCq(string name) => JzWmFixture.Load("CQ", name);

        private static PlayerCardData Probe(string uid, int cost = 0)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = "探针_" + uid,
                Cost = cost,
                CategoryFlag = CardCategory.Character,
                Defense = 20,
                SubCategories = new Array<string>(),
                Colors = new Array<CardColor>(),
                MagicDomains = new Array<MagicDomain>(),
            };
            t._effectsInjected = true;
            return t;
        }

        /// <summary>
        /// 「操控名为 X 的角色」这类前提的探针。
        /// 【CQ-F08·2026-11-30】之后前提种类是 `PrereqKind.ControlsUniqueCharacter`，比的是
        /// **独有身份**（`UniqueField`），不是完整卡名：真实 CQ012 的 `CardName` 是「深渊惧影盖罗涅」，
        /// 只有 `UniqueField` 才是「盖罗涅」。探针两个字段都写——只写 `CardName` 会让前提永远不成立，
        /// 用例便以「许可不成立」的形式假红（本套件 2026-12-01 全量就是这样红的）。
        /// </summary>
        private static PlayerCardData Named(string cardName)
        {
            var t = Probe("T_b22_named_" + cardName);
            t.CardName = cardName;
            t.UniqueField = cardName;
            return t;
        }

        /// <summary>手牌里的探针（带指定颜色，供「弃一张【红】牌」这类代价用）。</summary>
        private static CardInstance HandOf(GameInitializer g, int pid, CardColor color, string uid)
        {
            var t = Probe(uid);
            t.CategoryFlag = CardCategory.Attachment;
            t.Colors = new Array<CardColor> { color };
            var c = g.CardManager.CreateCardInstance(t, pid);
            g.ZoneManager.MoveToHand(c, pid);
            return c;
        }

        private static void GiveAssets(GameInitializer g, int pid, int n, CardColor color)
        {
            for (int i = 0; i < n; i++)
            {
                var t = Probe($"T_b22_asset_{pid}_{color}_{i}");
                t.CategoryFlag = CardCategory.Attachment;
                t.Colors = new Array<CardColor> { color };
                var a = g.CardManager.CreateCardInstance(t, pid);
                g.ZoneManager.MoveToAsset(a, pid);
            }
        }

        /// <summary>清空双方手牌与牌库——**移到牌库底而不是墓地**：本套件要用墓地断言，不能让噪声混进去。</summary>
        private static void ClearHandsToDeck(GameInitializer g)
        {
            for (int pid = 1; pid <= 2; pid++)
            {
                foreach (var c in new List<CardInstance>(g.CardManager.GetHandCardsByOwner(pid)))
                    g.ZoneManager.MoveToDeckBottom(c, pid);
                foreach (var c in new List<CardInstance>(g.TurnManager.GetDeckOf(pid)))
                {
                    g.TurnManager.RemoveCardFromDeckOf(pid, c);
                    g.ZoneManager.MoveToDeckBottom(c, pid);
                }
            }
        }

        private static void BeginAction(GameInitializer g, int pid = 1)
        {
            g.TurnManager.PriorityPlayerId = pid;
            g.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
        }

        private static void Pump(GameInitializer g, PendingGateway gw = null, int max = 40)
        {
            for (int i = 0; i < max; i++)
            {
                if (gw != null && gw.PendingCount > 0) return;
                if (g.StackManager.IsEmpty) return;
                JzWmFixture.Invoke(g, "ResolveStackTop");
            }
        }

        private static int GraveyardCount(GameInitializer g, int pid, string uid)
        {
            int n = 0;
            foreach (var c in g.ZoneManager.GetZoneCards(CardZone.Graveyard, pid))
                if (string.Equals(c.UID, uid, System.StringComparison.Ordinal)) n++;
            return n;
        }

        private static int InArea(GameInitializer g, string area)
            => g.ZoneManager.GetZoneCards(CardZone.AreaZone, 0, area).Count;

        private static int Markers(CardInstance c, string name)
            => c?.Counters != null && c.Counters.TryGetValue(name, out int n) ? n : 0;

        // ==================== CQ014 盖罗涅的召令 ====================

        /// <summary>
        /// CQ014①②：操控盖罗涅时从**墓地**打出，代价＝弃一张【红】牌（手牌打出不收）。
        /// 负例①没有红牌 ⇒ 拒且卡仍在墓地；负例②不指定弃牌 ⇒ 不替玩家挑，同样拒。
        /// </summary>
        [Scenario("SCN-CQ014-GRAVE-REAL-PLAY")]
        public void TestCQ014_墓地真实打出_弃红牌为额外费用()
        {
            var g = Game();
            ClearHandsToDeck(g);
            GiveAssets(g, 1, 6, CardColor.Red);
            JzWmFixture.Field(g, Named("盖罗涅"), 1, 0);

            var spell = g.CardManager.CreateCardInstance(LoadCq("CQ014_gailuoniedezhaoling"), 1);
            g.ZoneManager.MoveToGraveyard(spell, 1);
            BeginAction(g);

            Assert.IsTrue(g.EffectEngine.HasPlaySourcePermission(spell, 1),
                "前置：操控盖罗涅 ⇒ 墓地自许可成立");

            // 负例①：手牌里没有红牌 ⇒ 「必须支付」的额外费用付不出，整次打出被拒。
            HandOf(g, 1, CardColor.Blue, "T_b22_cq014_blue");
            int manaBefore = g.PlayerManager.GetAvailableMana(1);
            Assert.IsFalse(g.TurnManager.PlayCard(1, spell.UID), "★无【红】牌 ⇒ 不得从墓地打出");
            Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone, "被拒后卡仍在墓地（无副作用）");
            Assert.AreEqual(manaBefore, g.PlayerManager.GetAvailableMana(1), "被拒后费用不扣");
            Assert.IsTrue(g.StackManager.IsEmpty, "被拒后不进堆叠");

            // 负例②：有红牌但不指定弃哪张 ⇒ 弃牌是玩家的选择，实现不得替玩家挑。
            var red = HandOf(g, 1, CardColor.Red, "T_b22_cq014_red");
            Assert.IsFalse(g.TurnManager.PlayCard(1, spell.UID), "★有红牌但未指定弃哪张 ⇒ 同样拒");

            // 正例：指定弃这张红牌 ⇒ 打出成功，红牌进墓地、事务卡离开墓地进堆叠。
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            Assert.IsTrue(g.TurnManager.PlayCard(1, spell.UID, extraRevealUids: new List<string> { red.UID }),
                "★指定红牌 ⇒ 从墓地真实打出成功");
            Assert.AreEqual(CardZone.Graveyard, red.CurrentZone, "★代价真的付了：那张红牌进墓地");
            Assert.AreEqual(0, GraveyardCount(g, 1, spell.UID), "★事务卡已离开墓地（进堆叠等待结算）");

            Pump(g, gw);
            Assert.AreEqual(1, gw.CountOf(ChoiceRequest.Kind.AreaAllocation),
                "★真的进入②的分配窗 ⇒ 证明打出后在跑结算，不是只入栈就没了");
            // 分配窗挂在结算中途 ⇒ 事务卡**还没送墓**（`EventToGraveyard` 是先结算再置墓，
            // 与 XQ044「检索窗挂起时事务卡暂缓送墓」同一条纪律）。若这里已在墓地，说明又回到了
            // "先入墓、再结算"的旧顺序——那会让"从墓地取牌"类效果把本卡自己当候选。
            Assert.AreEqual(CardZone.Stack, spell.CurrentZone,
                "★分配窗挂起期间事务卡仍在堆叠区（不得提前送墓）");
        }

        /// <summary>前提不成立（不操控盖罗涅）⇒ 墓地不可打出，且被拒无副作用。</summary>
        [Scenario("SCN-CQ014-GRAVE-NO-PREREQ")]
        public void TestCQ014_盖罗涅不在场_墓地不可打出()
        {
            var g = Game();
            ClearHandsToDeck(g);
            GiveAssets(g, 1, 6, CardColor.Red);
            var spell = g.CardManager.CreateCardInstance(LoadCq("CQ014_gailuoniedezhaoling"), 1);
            g.ZoneManager.MoveToGraveyard(spell, 1);
            HandOf(g, 1, CardColor.Red, "T_b22_cq014_red2");
            BeginAction(g);

            Assert.IsFalse(g.EffectEngine.HasPlaySourcePermission(spell, 1),
                "前提：没有盖罗涅 ⇒ 墓地自许可不成立");
            int mana = g.PlayerManager.GetAvailableMana(1);
            Assert.IsFalse(g.TurnManager.PlayCard(1, spell.UID), "★前提不成立 ⇒ 拒");
            Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone, "卡仍在墓地");
            Assert.AreEqual(mana, g.PlayerManager.GetAvailableMana(1), "费用不扣");
            Assert.IsTrue(g.StackManager.IsEmpty, "不进堆叠");
        }

        // ==================== JZ052 大维齐尔迈哈穆德 ====================

        /// <summary>
        /// JZ052 ②③：领袖在场 ⇒ 本方墓地【死】领域角色可正面打出到**指定地区**；
        /// 非【死】领域不获许可；来源离场后许可随之撤销（撤权无副作用）。
        /// </summary>
        [Scenario("SCN-JZ052-GRAVE-REAL-PLAY")]
        [Scenario("SCN-JZ052-HAND-BLOCK")]
        public void TestJZ052_墓地真实打出死领域角色到指定地区()
        {
            var g = Game();
            ClearHandsToDeck(g);
            var leader = JzWmFixture.Field(g, JzWmFixture.Load("JZ", "JZ052_daweiqiermaihamude"), 1, 0);
            GiveAssets(g, 1, 4, CardColor.Black);

            var deathT = Probe("T_b22_jz052_death");
            deathT.MagicDomains.Add(MagicDomain.Death);
            var dead = g.CardManager.CreateCardInstance(deathT, 1);
            g.ZoneManager.MoveToGraveyard(dead, 1);

            var aliveT = Probe("T_b22_jz052_alive");
            aliveT.MagicDomains.Add(MagicDomain.Blood);
            var alive = g.CardManager.CreateCardInstance(aliveT, 1);
            g.ZoneManager.MoveToGraveyard(alive, 1);
            BeginAction(g);

            Assert.IsTrue(g.EffectEngine.HasPlaySourcePermission(dead, 1), "前置：【死】领域角色获墓地许可");
            Assert.IsFalse(g.EffectEngine.HasPlaySourcePermission(alive, 1), "负例：非【死】领域不获许可");

            // 与墓地许可互为正反面的那条：领袖在场时**本方手牌角色**不能正面打出。
            var handCharT = Probe("T_b22_jz052_handchar");
            handCharT.Colors = new Array<CardColor> { CardColor.Black };
            var handChar = g.CardManager.CreateCardInstance(handCharT, 1);
            g.ZoneManager.MoveToHand(handChar, 1);
            int manaBeforeHand = g.PlayerManager.GetAvailableMana(1);
            Assert.IsFalse(g.TurnManager.PlayCard(1, handChar.UID, targetUid: Areas(g)[0]),
                "★JZ052 在场：本方手牌角色被禁正面打出");
            Assert.AreEqual(CardZone.Hand, handChar.CurrentZone, "被拒后仍在手牌");
            Assert.AreEqual(manaBeforeHand, g.PlayerManager.GetAvailableMana(1), "被拒后费用不扣");

            var targetArea = Areas(g)[2];
            Assert.AreEqual(0, InArea(g, targetArea), "前置：目标地区原本为空（落地断言才有判别力）");
            Assert.IsTrue(g.TurnManager.PlayCard(1, dead.UID, targetUid: targetArea),
                "★从墓地真实打出成功");
            Pump(g);

            Assert.AreEqual(CardZone.AreaZone, dead.CurrentZone, "★牌真的落地了");
            Assert.AreEqual(targetArea, dead.ZoneDetailId, "★落点＝玩家声明的地区（不是墓地固定回某处）");
            Assert.AreEqual(1, InArea(g, targetArea), "目标地区确实多了一个角色");
            Assert.AreEqual(0, GraveyardCount(g, 1, dead.UID), "墓地已清空这张");

            // 撤权：领袖离场 ⇒ 许可消失，且被拒不产生副作用。
            g.ZoneManager.MoveToGraveyard(leader, 1);
            var dead2T = Probe("T_b22_jz052_death2");
            dead2T.MagicDomains.Add(MagicDomain.Death);
            var dead2 = g.CardManager.CreateCardInstance(dead2T, 1);
            g.ZoneManager.MoveToGraveyard(dead2, 1);
            int mana = g.PlayerManager.GetAvailableMana(1);
            Assert.IsFalse(g.TurnManager.PlayCard(1, dead2.UID, targetUid: Areas(g)[0]),
                "★来源离场 ⇒ 撤权，墓地打出被拒");
            Assert.AreEqual(CardZone.Graveyard, dead2.CurrentZone, "撤权后卡仍在墓地");
            Assert.AreEqual(mana, g.PlayerManager.GetAvailableMana(1), "撤权后费用不扣");

            // 同一次离场也让「手牌角色禁令」消失——两条持续效果同源，撤权必须一起撤。
            Assert.IsTrue(g.TurnManager.PlayCard(1, handChar.UID, targetUid: Areas(g)[0]),
                "★领袖离场后同一张手牌角色可以正常打出（禁令随来源撤销）");
            Pump(g);
        }

        // ==================== JZ063 噬想兽 ====================

        /// <summary>
        /// JZ063②：被封印中可「如同其在手上一样」正面打出。落点必须由玩家声明——
        /// 缺落点直接拒（不能拿封印宿主所在地区兜底），补齐后才落地。
        /// </summary>
        [Scenario("SCN-JZ063-SEALED-REAL-PLAY")]
        public void TestJZ063_封印中真实打出必须声明落点()
        {
            var g = Game();
            ClearHandsToDeck(g);
            GiveAssets(g, 1, 4, CardColor.Purple);
            var host = JzWmFixture.Field(g, Probe("T_b22_jz063_host"), 1, 0);

            var beast = g.CardManager.CreateCardInstance(JzWmFixture.Load("JZ", "JZ063_shixiangshou"), 1);
            g.ZoneManager.MoveToHand(beast, 1);
            g.TurnManager.SealCard(beast, host);
            BeginAction(g);

            Assert.AreEqual(CardZone.SealedZone, beast.CurrentZone, "前置：噬想兽处于封印区");
            Assert.IsTrue(g.EffectEngine.HasPlaySourcePermission(beast, 1), "前置：封印区自许可成立");

            int mana = g.PlayerManager.GetAvailableMana(1);
            Assert.IsFalse(g.TurnManager.PlayCard(1, beast.UID),
                "★不声明落点 ⇒ 拒（不得拿封印宿主所在地区兜底）");
            Assert.AreEqual(CardZone.SealedZone, beast.CurrentZone, "被拒后仍在封印区");
            Assert.AreEqual(mana, g.PlayerManager.GetAvailableMana(1), "被拒后费用不扣");

            var targetArea = Areas(g)[1];
            Assert.IsTrue(g.TurnManager.PlayCard(1, beast.UID, targetUid: targetArea, freePlay: true),
                "★声明落点后从封印区真实打出成功");
            Pump(g);

            Assert.AreEqual(CardZone.AreaZone, beast.CurrentZone, "★噬想兽真的进场了");
            Assert.AreEqual(targetArea, beast.ZoneDetailId, "★落点＝声明的地区，不是封印宿主的地区");
            Assert.IsTrue(host.SealedCards == null || !host.SealedCards.Contains(beast),
                "封印关系随出场解除（宿主不再挂着它）");
        }

        // ==================== JZ036 血祭 ====================

        /// <summary>
        /// JZ036：额外费用牺牲 X 个角色 ⇒ 目标（角色/附属/地区）上放 X 个时间标志，
        /// 然后若**该地区**有 ≥4 个时间标志则毁灭该地区。
        ///
        /// <para>本用例验「目标是**结附于角色的附属**」时，「该地区」＝**宿主角色所在地区**：
        /// 附属的 `ZoneDetailId` 生产路径写的就是宿主所在地区（`MoveToAttachedZone(card, host.ZoneDetailId, …)`），
        /// 因此标志放附属上、计数按宿主地区算，凑满 4 个必须毁灭**那个**地区。</para>
        /// </summary>
        [Scenario("SCN-JZ036-ATTACH-HOST-AREA")]
        public void TestJZ036_目标附属时该地区按宿主角色所在地()
        {
            var g = Game();
            ClearHandsToDeck(g);
            GiveAssets(g, 1, 3, CardColor.Red);

            var hostArea = Areas(g)[1];
            var host = JzWmFixture.Field(g, Probe("T_b22_jz036_host"), 1, 1);
            var att = g.CardManager.CreateCardInstance(
                new PlayerCardData
                {
                    UID = "T_b22_jz036_att",
                    CardName = "探针附属",
                    Cost = 0,
                    CategoryFlag = CardCategory.Attachment,
                    SubCategories = new Array<string>(),
                    Colors = new Array<CardColor>(),
                    _effectsInjected = true,
                }, 1);
            g.ZoneManager.MoveToHand(att, 1);
            g.ZoneManager.AttachAndRegister(att, host);

            Assert.AreEqual(hostArea, att.ZoneDetailId, "前置：附属的 ZoneDetailId ＝宿主所在地区");

            // 地区上先放 1 个时间标志：牺牲 3 个 + 原有 1 个 ＝ 4 ⇒ 恰好触发毁灭。
            var areaCard = g.CardManager.GetInstance(hostArea);
            Assert.IsNotNull(areaCard, "地区卡实例应存在");
            g.CardManager.AddCounter(areaCard, "时间标志", 1);

            var victims = new List<string>();
            for (int i = 0; i < 3; i++)
                victims.Add(JzWmFixture.Field(g, Probe("T_b22_jz036_v" + i), 1, 0).UID);

            var spell = g.CardManager.CreateCardInstance(JzWmFixture.Load("JZ", "JZ036_xueji"), 1);
            g.ZoneManager.MoveToHand(spell, 1);
            BeginAction(g);

            Assert.IsTrue(g.TurnManager.PlayCard(1, spell.UID, targetCardUid: att.UID,
                    extraRevealUids: victims),
                "★真实打出（牺牲 3 个角色）成功");
            Pump(g);

            Assert.AreEqual(3, Markers(att, "时间标志"), "★3 个时间标志落在**目标附属**上");
            Assert.AreEqual(1, Markers(areaCard, "时间标志"), "地区卡自身那 1 个不被搬走");
            Assert.IsTrue(g.AreaManager.IsAreaDestroyed(hostArea),
                "★该地区标志合计 4 ⇒ 毁灭宿主角色所在的地区（不是别的地区）");
            Assert.IsFalse(g.AreaManager.IsAreaDestroyed(Areas(g)[0]), "其他地区不受影响");
        }

        /// <summary>
        /// 【用户裁定 2026-11-26·A】目标是**结附于秘社**的附属时：秘社不属于任何地区 ⇒
        /// 「该地区」不存在，**标志照放，毁灭段不成立**（fail-closed，不猜一个地区去毁灭）。
        /// </summary>
        [Scenario("SCN-JZ036-COUNCIL-HOST-FAIL-CLOSED")]
        public void TestJZ036_附属结附秘社_标志照放但毁灭不成立()
        {
            var g = Game();
            ClearHandsToDeck(g);
            GiveAssets(g, 1, 3, CardColor.Red);
            var council = g.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0];
            Assert.IsNotNull(council, "前置：本方秘社在场");

            var att = g.CardManager.CreateCardInstance(
                new PlayerCardData
                {
                    UID = "T_b22_jz036_att_council",
                    CardName = "探针秘社附属",
                    Cost = 0,
                    CategoryFlag = CardCategory.Attachment,
                    SubCategories = new Array<string>(),
                    Colors = new Array<CardColor>(),
                    _effectsInjected = true,
                }, 1);
            g.ZoneManager.MoveToHand(att, 1);
            g.ZoneManager.AttachAndRegister(att, council);
            Assert.AreEqual("", att.ZoneDetailId ?? "", "前置：结附秘社的附属没有地区归属");

            // 每个地区都先塞 3 个时间标志：若实现"猜一个地区"，这一条就会把它们推过阈值而暴露。
            foreach (var area in Areas(g))
                g.CardManager.AddCounter(g.CardManager.GetInstance(area), "时间标志", 3);

            var victims = new List<string>();
            for (int i = 0; i < 2; i++)
                victims.Add(JzWmFixture.Field(g, Probe("T_b22_jz036_cv" + i), 1, 0).UID);

            var spell = g.CardManager.CreateCardInstance(JzWmFixture.Load("JZ", "JZ036_xueji"), 1);
            g.ZoneManager.MoveToHand(spell, 1);
            BeginAction(g);

            Assert.IsTrue(g.TurnManager.PlayCard(1, spell.UID, targetCardUid: att.UID, extraRevealUids: victims),
                "★目标为秘社附属时同样可以打出（目标本身合法）");
            Pump(g);

            Assert.AreEqual(2, Markers(att, "时间标志"), "★标志照放：该附属拿到 2 个");
            foreach (var area in Areas(g))
            {
                Assert.AreEqual(3, Markers(g.CardManager.GetInstance(area), "时间标志"),
                    "地区标志保持 3（没有从附属所在地'挪'过去）");
                Assert.IsFalse(g.AreaManager.IsAreaDestroyed(area),
                    "★「该地区」不存在 ⇒ 毁灭段不成立，任何地区都不得被毁灭");
            }
        }

        // ==================== 用例注册外的说明 ====================
        // JZ036「目标是角色」的分支与「目标是附属」共用同一实现（`AreaUidOfTarget` 对角色返回其
        // `ZoneDetailId`），由上面两条用例已覆盖两侧；再补一条只会重复同一段代码路径。

        // ==================== XG018 欧米伽小姐·资产区打出声望角色 ====================

        /// <summary>带无条件「声望」词条的探针（`关键字:` 走运行时∪模板固有，与真实卡同一判据）。</summary>
        private static CardInstance RenownInAsset(GameInitializer g, string uid, bool renown)
        {
            var t = Probe(uid, 1);
            if (renown)
            {
                t.EffectDataList.Add(new EffectData
                {
                    EffectId = uid + "_renown",
                    Timing = EffectTiming.Continuous,
                    ContinuousEffect = "声望",
                    ContinuousGrants = new Array<EffectGrant> { new EffectGrant { Kind = "Keyword", Value = "声望", Amount = 1 } },
                    Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                });
            }
            var c = g.CardManager.CreateCardInstance(t, 1);
            g.ZoneManager.MoveToAsset(c, 1);
            return c;
        }

        /// <summary>
        /// XG018②「你可以从本方资产区中打出声望角色牌，就如同其在你手中一样」。
        ///
        /// 原先记为工单 NP58「无扩展源区通道」，但 `HasPlaySourcePermission` 早已支持
        /// `PlayPermissionZone=资产区` ⇒ 本批补齐声明并用真实 `PlayCard` 验：
        /// 许可只放行**声望角色**，落点由玩家声明，来源离场立即撤权。
        /// </summary>
        [Scenario("SCN-XG018-ASSET-PLAY", "SOURCE_ZONE_PLAY")]
        public void TestXG018_资产区真实打出声望角色()
        {
            var g = Game();
            ClearHandsToDeck(g);
            var omega = JzWmFixture.Field(g, JzWmFixture.Load("XG", "XG018_oumigaxiaojie"), 1, 0);
            GiveAssets(g, 1, 6, CardColor.Brown);
            var renown = RenownInAsset(g, "T_b23_xg018_renown", true);
            var plain = RenownInAsset(g, "T_b23_xg018_plain", false);
            BeginAction(g);

            Assert.IsTrue(g.EffectEngine.HasPlaySourcePermission(renown, 1),
                "前置：声望角色牌在资产区获许可");
            Assert.IsFalse(g.EffectEngine.HasPlaySourcePermission(plain, 1),
                "负例：资产区里的**非声望**角色牌不获许可（许可不是「资产区全放行」）");

            var target = Areas(g)[2];
            Assert.AreEqual(0, InArea(g, target), "前置：目标地区为空");
            Assert.IsTrue(g.TurnManager.PlayCard(1, renown.UID, targetUid: target),
                "★从资产区真实打出成功");
            Pump(g);
            Assert.AreEqual(CardZone.AreaZone, renown.CurrentZone, "★牌真的落地了");
            Assert.AreEqual(target, renown.ZoneDetailId, "★落点＝玩家声明的地区（如同其在你手中一样）");
            Assert.AreEqual(1, InArea(g, target), "目标地区多了一个角色");

            // 撤权：来源离场 ⇒ 资产区许可消失，且被拒不产生副作用。
            g.ZoneManager.MoveToGraveyard(omega, 1);
            var renown2 = RenownInAsset(g, "T_b23_xg018_renown2", true);
            int mana = g.PlayerManager.GetAvailableMana(1);
            Assert.IsFalse(g.TurnManager.PlayCard(1, renown2.UID, targetUid: Areas(g)[0]),
                "★来源离场 ⇒ 撤权，资产区打出被拒");
            Assert.AreEqual(CardZone.AssetZone, renown2.CurrentZone, "被拒后仍在资产区");
            Assert.AreEqual(mana, g.PlayerManager.GetAvailableMana(1), "被拒后费用不扣");
        }
    }
}
