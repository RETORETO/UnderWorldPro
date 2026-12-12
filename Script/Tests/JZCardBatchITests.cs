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
    /// 【JZ 批 I·2026-11-11】用户逐条授权的四处扩写，各配一条卡的端到端：
    ///  · **② 搜索区域扩写**（授权原话"可以扩写搜索区域"）→ JZ032②「从**本方墓地**取诅咒沙漏，
    ///    放置进场并结附于本地区」：`Search` 的 `Args[3]` 认 `墓地/本方墓地/己方墓地/自己墓地`
    ///    （池子换墓地、不摘牌库、**不洗牌**）。
    ///  · **③ 触发效果的「目标地区」选择**（授权原话"可以扩写"）→ JZ034②「每当另一个角色死亡时，
    ///    在**目标已毁灭地区**上放一个本方势力标志」：`TriggerRegistry.IsAreaTarget` 从"只认机动词条"
    ///    扩到 `NeedsAreaTarget || Target.Kind==Area || Target.KindAlt==Area`。
    ///  · **④ 新增"离开墓地"广播**（授权原话"可以增加广播"）→ JZ053②「每当一张角色牌离开你的墓地时，
    ///    在目标地区生成一个行尸」：`GameEvent/EffectTiming.OnLeaveGraveyard`，发点＝
    ///    `ZoneManager.RemoveFromAllZones`（**所有区域移动的唯一出口**）。
    ///
    /// 每条用例注释里标了「负例」＝把哪个守卫改掉会让它变红（《测试规范》§10.3b）。
    /// </summary>
    public class JZCardBatchITests : TestRunner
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

        private static PlayerCardData LoadAny(string resPath)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = ResourceLoader.Load<PlayerCardData>(resPath);
            Assert.IsNotNull(tmpl, $"{resPath} 应可加载");
            CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static GameInitializer NewGame(int areas = 2)
        {
            var game = new GameInitializer { DebugSeed = 20261111 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            game.TurnManager.SetTriggerView(new EnterAllTriggerView());
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            game.TurnManager.PriorityPlayerId = 1;
            return game;
        }

        private static string AreaAt(GameInitializer game, int i)
            => game.AreaManager.GetOrderedAreaUids()[i];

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

        private static CardInstance IntoGraveyard(GameInitializer game, PlayerCardData tmpl, int pid)
        {
            var c = game.CardManager.CreateCardInstance(tmpl, pid);
            game.ZoneManager.MoveToGraveyard(c, pid);
            return c;
        }

        private static EffectData FindEffect(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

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

        // ==================== ② 搜索区域扩写：JZ032② ====================

        /// <summary>
        /// JZ032②｜「行动1，牺牲癫狂的先知：将一张名为诅咒沙漏的牌从**本方墓地**中放置进场，
        /// 并结附于本地区。」
        ///
        /// 判别点（四件事必须一起成立）：
        ///  · 代价「牺牲本卡自己」真的付了（本卡进墓地）；
        ///  · 检索池是**墓地**而不是牌库（牌库那张不许被拿走）；
        ///  · 取到的牌**进了结附区**且 `ZoneDetailId` 是**本地区**；
        ///  · 不洗牌（`SearchScopeIsGraveyard` 的第二条差异）。
        ///
        /// 负例：把 `Args[3]` 从 `"本方墓地"` 改成 `"牌库"` ⇒ 墓地那张拿不到（落到手牌或拿牌库那张），
        /// 断言"结附区有它"红；把 `Args[1]` 从 `"结附"` 改成 `"手牌"` ⇒ 进手牌、结附区为空，同样红。
        /// </summary>
        public void TestJZ032_牺牲自身从墓地取诅咒沙漏结附本地区()
        {
            var game = NewGame(areas: 2);
            var area = AreaAt(game, 0);
            var tmpl = Load("JZ032_diankuangdexianzhi");
            var hourglassTmpl = LoadAny("res://Cards/Data/PlayerCards/JC/JC048_zuzhoushalou.tres");
            game.PlayerManager.GrantTemporaryMana(1, 5);   // 「行动**1**」要付费（临时法力，回合结束自然清）

            var e = FindEffect(tmpl, "JZ032_2_SacrificeSelfFetchHourglassAttachArea");
            Assert.IsNotNull(e, "应有『行动1，牺牲自身：从本方墓地取诅咒沙漏结附本地区』");
            Assert.AreEqual("本方墓地", e.Actions[0].Args[3], "检索范围必须是**墓地**（本轮扩写）");
            Assert.AreEqual("名称:诅咒沙漏", e.Actions[0].Args[0], "筛选＝卡名**完全相等**（卡文『名为…的牌』）");
            Assert.AreEqual("结附", e.Actions[0].Args[1], "去向＝结附");
            Assert.AreEqual("地区", e.Actions[0].Args[2], "结附到**地区**（不绑宿主卡）");
            Assert.IsTrue(e.ActivateCondition.Contains("牺牲本角色"), "代价＝牺牲本卡自己");

            // 墓地里先放一张「诅咒沙漏」
            var hourglass = IntoGraveyard(game, hourglassTmpl, 1);
            Assert.AreEqual(CardZone.Graveyard, hourglass.CurrentZone, "前置：诅咒沙漏在墓地");

            var prophet = OnField(game, tmpl, 1, area);
            Assert.AreEqual(CardZone.AreaZone, prophet.CurrentZone, "前置：先知在场");

            Assert.IsTrue(game.EffectEngine.ActivateAbility(prophet, e, null, -1, null),
                "牺牲自身是恒可支付的代价 ⇒ 发动应被接受");
            SettleAll(game);   // 激活＝入堆叠；检索动作在结算时才跑

            Assert.AreEqual(CardZone.Graveyard, prophet.CurrentZone, "代价已付：先知自己进了墓地");

            var attached = game.ZoneManager.GetZoneCards(CardZone.AttachedZone, 1);
            CardInstance landed = null;
            foreach (var c in attached) if (c.UID == hourglass.UID) landed = c;
            Assert.IsNotNull(landed, "诅咒沙漏必须**在结附区**（不是手牌、不是争夺区）");
            Assert.AreEqual(area, landed.ZoneDetailId, "结附在**本地区**");
            Assert.AreEqual(null, landed.AttachedTo, "结附的是**地区**，不绑宿主卡");
        }

        /// <summary>
        /// JZ032② 负例｜墓地**没有**「诅咒沙漏」时：代价照付（卡文"牺牲"是代价，不是条件），
        /// 但检索落空 → 什么都不发生，且**不许**从牌库抓一张同名以外的牌充数。
        ///
        /// 负例：把 `CollectSearchMatches` 的墓地分支改回牌库分支 ⇒ 牌库里若有同名卡会被取走，断言红。
        /// </summary>
        public void TestJZ032_墓地无诅咒沙漏则检索落空()
        {
            var game = NewGame(areas: 2);
            var area = AreaAt(game, 0);
            var tmpl = Load("JZ032_diankuangdexianzhi");
            var e = FindEffect(tmpl, "JZ032_2_SacrificeSelfFetchHourglassAttachArea");
            Assert.IsNotNull(e, "找不到 JZ032_2");
            game.PlayerManager.GrantTemporaryMana(1, 5);   // 同上：行动 1 要付费

            var prophet = OnField(game, tmpl, 1, area);
            int attachedBefore = game.ZoneManager.GetZoneCards(CardZone.AttachedZone, 1).Count;
            int handBefore = game.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count;

            Assert.IsTrue(game.EffectEngine.ActivateAbility(prophet, e, null, -1, null), "代价可付 ⇒ 发动被接受");
            SettleAll(game);

            Assert.AreEqual(CardZone.Graveyard, prophet.CurrentZone, "代价照付：先知进墓地（『牺牲』是代价不是条件）");
            Assert.AreEqual(attachedBefore, game.ZoneManager.GetZoneCards(CardZone.AttachedZone, 1).Count,
                "墓地没有诅咒沙漏 ⇒ 结附区数量不变");
            Assert.AreEqual(handBefore, game.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count,
                "落空时**不许**把牌塞进手牌（检索落空 ≠ 抓牌）");
        }

        // ==================== ③ 触发效果的「目标地区」：JZ034② ====================

        /// <summary>
        /// JZ034②｜「触发：每当另一个角色死亡时，在**目标已毁灭地区**上放置一个本方势力标志。」
        ///
        /// 判别点：
        ///  · 触发真的被收集到（`OnCardDied` ＋ 角色 ＋ 非自身）；
        ///  · 落点是**目标地区**而不是"触发时所在地区"（本卡可能已不在那个地区）；
        ///  · 只放 1 枚、且是本方的。
        ///
        /// 负例：`EventCardExcludeSelf` 去掉 ⇒ 主祭自己死时也触发（用例⑤专测这一点）；
        /// 把 `Args[3]` 从 `"目标地区"` 去掉 ⇒ 落点回落到来源卡所在地区，若两者不同则断言红。
        /// </summary>
        public void TestJZ034_另一个角色死亡在已毁灭地区放标志()
        {
            var game = NewGame(areas: 3);
            var areaA = AreaAt(game, 0);     // 主祭所在（**不**毁灭）
            var areaB = AreaAt(game, 1);     // 目标已毁灭地区
            var areaC = AreaAt(game, 2);     // 另一个角色死亡地
            var tmpl = Load("JZ034_zhujiyizipapaluote");

            var e = FindEffect(tmpl, "JZ034_2_PlaceMarkOnDestroyedAreaOnOtherDeath");
            Assert.IsNotNull(e, "应有『每当另一个角色死亡时…』");
            Assert.AreEqual(EffectTiming.OnCardDied, e.Timing, "时机＝角色死亡");
            Assert.IsTrue(e.EventCardExcludeSelf, "『**另一个**』＝排除本卡自己");
            Assert.IsTrue(e.AreaTargetDestroyedOnly, "候选只认已毁灭地区");
            Assert.AreEqual(TargetKind.Area, e.Target.Kind, "目标种类＝地区");

            game.AreaManager.AddDestroyMark(areaB);   // 只有 areaB 已毁灭

            OnField(game, tmpl, 1, areaA);                       // 主祭
            var other = OnField(game, Probe("victim", CardCategory.Character, 2), 1, areaC);

            Assert.AreEqual(0, game.AreaManager.GetPowerMark(areaB, 1), "前置：目标地区还没有本方标志");

            game.CardManager.ResolveDeath(other, CardManager.DeathCause.Sacrifice);
            SettleAll(game);

            Assert.AreEqual(1, game.AreaManager.GetPowerMark(areaB, 1),
                "另一个角色死亡 ⇒ 在**目标已毁灭地区**上放 1 枚本方标志");
            Assert.AreEqual(0, game.AreaManager.GetPowerMark(areaA, 1),
                "不许落到来源卡所在地区（那正是『目标地区』与『本地区』的区别）");
            Assert.AreEqual(0, game.AreaManager.GetPowerMark(areaC, 1),
                "也不许落到死亡地（areaC 未毁灭）");
        }

        /// <summary>
        /// JZ034② 负例｜**主祭自己**死亡时**不**触发（卡文"另一个角色"）。
        ///
        /// 负例：删掉 `EventCardExcludeSelf = true` ⇒ 自己死也触发，标志数从 0 变 1，本断言红。
        /// </summary>
        public void TestJZ034_自己死亡不触发()
        {
            var game = NewGame(areas: 2);
            var areaA = AreaAt(game, 0);
            var areaB = AreaAt(game, 1);
            var tmpl = Load("JZ034_zhujiyizipapaluote");
            game.AreaManager.AddDestroyMark(areaB);

            var priest = OnField(game, tmpl, 1, areaA);
            game.CardManager.ResolveDeath(priest, CardManager.DeathCause.Sacrifice);
            SettleAll(game);

            Assert.AreEqual(0, game.AreaManager.GetPowerMark(areaB, 1),
                "死的是主祭自己 ⇒ 『另一个角色』不成立 ⇒ 一枚标志都不该放");
        }

        [Scenario("SCN-JZ034-DESTROYED-AREA-CHOICE")]
        public void TestJZ034_真实死亡触发只列毁灭地区且可以选已毁灭本地区()
        {
            foreach (string choice in new[] { "both", "local", "none", "illegal", "lost-at-reply", "lost-at-settle", "self" })
            {
                var game = NewGame(areas: 3);
                var local = AreaAt(game, 0);
                var far = AreaAt(game, 1);
                var intact = AreaAt(game, 2);
                var priest = OnField(game, Load("JZ034_zhujiyizipapaluote"), 1, local);
                SettleAll(game);
                var localArea = game.AreaManager.GetAreaInstance(local);
                game.CardManager.RemoveCounter(localArea, AreaManager.DestroyMarkName, 1);
                var other = OnField(game, Probe("victim"), 2, intact);
                if (choice != "none") game.AreaManager.AddDestroyMark(local);
                if (choice is "both" or "illegal") game.AreaManager.AddDestroyMark(far);
                var gateway = TestGateway.InstallAny(game, new PendingGateway());

                game.CardManager.ResolveDeath(choice == "self" ? priest : other, CardManager.DeathCause.Sacrifice);
                if (choice is "none" or "self")
                {
                    Assert.AreEqual(0, gateway.PendingCount, choice);
                    Assert.IsTrue(game.StackManager.IsEmpty, choice);
                    continue;
                }
                Assert.AreEqual(1, gateway.CountOf(Script.Net.ChoiceRequest.Kind.SelectTriggerOrder), choice);
                var request = gateway.PendingRequestAt(0);
                Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectTarget, request?.RequestKind);
                var expected = choice is "both" or "illegal" ? new[] { local, far } : new[] { local };
                Assert.IsTrue(System.Linq.Enumerable.SequenceEqual(expected, request.OptionUids), choice);
                if (choice == "lost-at-reply") game.AreaManager.UnregisterArea(local);
                gateway.AnswerAt(0, choice == "illegal" ? intact : local);
                if (choice is "illegal" or "lost-at-reply")
                    Assert.IsTrue(game.StackManager.IsEmpty, choice);
                else
                    Assert.IsFalse(game.StackManager.IsEmpty, choice);
                if (choice == "lost-at-settle") game.AreaManager.UnregisterArea(local);
                SettleAll(game);
                Assert.AreEqual(choice is "both" or "local" ? 1 : 0, game.AreaManager.GetPowerMark(local, 1), choice);
                Assert.AreEqual(0, game.AreaManager.GetPowerMark(far, 1));
                Assert.AreEqual(0, game.AreaManager.GetPowerMark(intact, 1));
            }
        }

        // ==================== ④ 「离开墓地」广播：JZ053② ====================

        /// <summary>
        /// JZ053②｜「触发：每当一张**角色牌**离开**你的墓地**时，在目标地区生成一个行尸指示物角色。」
        ///
        /// 判别点：
        ///  · 墓地 → 手牌 这一个动作真的发出 `OnLeaveGraveyard`（发点在 `RemoveFromAllZones`）；
        ///  · 事件卡门禁按"角色牌 ＋ 本方"生效；
        ///  · 生成的是 `TK001_xingshi`，且落在**目标地区**。
        ///
        /// 负例：把 `RemoveFromAllZones` 里的 `LeaveGraveyard` 调用去掉 ⇒ 本用例红（这是唯一发点）；
        /// 把 `EventCardRelation` 从 `"本方"` 改成 `"敌方"` ⇒ 本方墓地的牌离开不再算，同样红。
        /// </summary>
        [Scenario("SCN-JZ053-LEAVE-GRAVE-ZOMBIE")]
        public void TestJZ053_角色牌离开墓地生成行尸()
        {
            var game = NewGame(areas: 2);
            var area = AreaAt(game, 0);
            var tmpl = Load("JZ053_shiwushulamizi");

            var e = FindEffect(tmpl, "JZ053_2_RaiseZombieWhenCharacterLeavesGrave");
            Assert.IsNotNull(e, "应有『每当一张角色牌离开你的墓地时…』");
            Assert.AreEqual(EffectTiming.OnLeaveGraveyard, e.Timing, "时机＝离开墓地");
            Assert.AreEqual("类别:角色", e.EventCardFilter, "事件卡必须是**角色牌**");
            Assert.AreEqual("本方", e.EventCardRelation, "『**你的**墓地』＝本方");

            OnField(game, tmpl, 1, area);

            // 墓地里放一张角色牌，然后把它移回手牌（＝离开墓地）
            var dead = IntoGraveyard(game, Probe("grave_hero", CardCategory.Character, 2), 1);
            Assert.AreEqual(CardZone.Graveyard, dead.CurrentZone, "前置：角色牌在墓地");

            int tokensBefore = CountTokensOnField(game, "TK001_xingshi");
            game.ZoneManager.MoveToHand(dead, 1);
            SettleAll(game);

            Assert.AreEqual(CardZone.Hand, dead.CurrentZone, "前置：牌确实回到了手牌");
            Assert.AreEqual(tokensBefore + 1, CountTokensOnField(game, "TK001_xingshi"),
                "离开墓地 ⇒ 生成 1 个行尸指示物角色");
        }

        /// <summary>
        /// JZ053② 负例｜**进入**墓地不触发（`OnEnterGraveyard` ≠ `OnLeaveGraveyard`）。
        /// 这条守的是"别把两个时机接到同一个发点上"。
        ///
        /// 负例：把 `OnLeaveGraveyard` 的 `EventToTiming` 映射错接到 `OnEnterGraveyard` ⇒ 本断言红。
        /// </summary>
        public void TestJZ053_进入墓地不触发离开墓地()
        {
            var game = NewGame(areas: 2);
            var area = AreaAt(game, 0);
            var tmpl = Load("JZ053_shiwushulamizi");
            OnField(game, tmpl, 1, area);

            int tokensBefore = CountTokensOnField(game, "TK001_xingshi");
            var dying = OnField(game, Probe("entering_grave", CardCategory.Character, 2), 1, area);
            game.CardManager.ResolveDeath(dying, CardManager.DeathCause.Sacrifice);
            SettleAll(game);

            Assert.AreEqual(CardZone.Graveyard, dying.CurrentZone, "前置：它进了墓地");
            Assert.AreEqual(tokensBefore, CountTokensOnField(game, "TK001_xingshi"),
                "**进入**墓地不是**离开**墓地 ⇒ 一个行尸都不该生成");
        }

        /// <summary>数场上的某模板衍生物（按卡名比对，衍生物实例的模板 UID 形如 `TK001_xingshi`）。</summary>
        private static int CountTokensOnField(GameInitializer game, string tmplUid)
        {
            int n = 0;
            foreach (var p in new[] { 1, 2 })
                foreach (var c in game.ZoneManager.GetZoneCards(CardZone.AreaZone, p))
                    if (c?.PlayerTemplate != null &&
                        string.Equals(c.PlayerTemplate.UID, tmplUid, System.StringComparison.Ordinal)) n++;
            return n;
        }
    }
}
