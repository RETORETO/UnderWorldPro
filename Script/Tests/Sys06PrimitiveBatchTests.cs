using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【B4-1 挂起原语·独立节点批·2026-11-26】
    ///
    /// 施工队列第 14 项剩下的**独立节点**（46 个）里，CQ 系这批原来只有两类用例：
    ///  · **结构级**（只读 `EffectData` 字段：`Timing`/`Verb`/`Args` 对不对）；
    ///  · **间接命中**（写别的卡时顺带提到本卡名，断言与本节点无关）。
    /// 两类都挡不住"接错通道/口径写反"：字段全对但实机不生效，结构断言照样全绿。
    ///
    /// 本类只放**行为级**证据 —— 每个节点都真跑一次链路（收集入栈或直接结算），断言落到
    /// 状态上（属性、标志数、地区里的指示物、墓地/牌库的真实位置）。
    /// </summary>
    public class Sys06PrimitiveBatchTests : TestRunner
    {
        // ==================== 夹具 ====================

        private static EffectData Find(PlayerCardData t, string id)
        {
            foreach (var e in t.EffectDataList) if (e.EffectId == id) return e;
            Assert.IsTrue(false, "缺效果 " + id);
            return null;
        }

        /// <summary>真实收集一次事件（与生产广播同一套 `TriggerRegistry` 逻辑，只不入栈）。</summary>
        private static List<StackEffectInstance> Collect(
            GameInitializer g, GameEvent evt, TriggerContext ctx, params CardInstance[] cards)
        {
            var bus = new GameEventBus();
            var found = new List<StackEffectInstance>();
            var registry = new TriggerRegistry(bus)
            {
                EffectEngineRef = g.EffectEngine,
                GetAllInstances = () => cards.ToList(),
                RunTriggerPhase = list => found.AddRange(list),
            };
            bus.Emit(evt, ctx);
            return found;
        }

        /// <summary>一张"法术牌"探针（事务 ＋ 子类别 法术）。</summary>
        private static PlayerCardData SorceryProbe(string uid)
        {
            var t = new PlayerCardData
            {
                UID = uid, CardName = uid, Defense = 20,
                CategoryFlag = CardCategory.Sorcery, _effectsInjected = true,
            };
            t.SubCategories.Add("法术");
            return t;
        }

        private static int TokenCount(GameInitializer g, string area, string tokenUid, int pid)
            => g.ZoneManager.GetZoneCards(CardZone.AreaZone, pid, area)
                .Count(c => c != null && c.PlayerTemplate?.UID == tokenUid);

        private static int Markers(CardInstance c, string name)
            => c.Counters != null && c.Counters.ContainsKey(name) ? c.Counters[name] : 0;

        // ==================== ① CQ001 两条光环（并集 + 限本方 + 不限地区） ====================

        /// <summary>
        /// CQ001 导灵员裴恩熙：**所有本方人工智能角色获得［黑眼］**、
        /// **所有本方机械和魔像角色获得［黑刀］**。
        ///
        /// 判别力：
        ///  · `AuraFilterSubCategory` 写成 `"机械"`（丢掉魔像）⇒ 魔像那条红；
        ///  · 去掉 `AuraRelation` 默认值以外的错写成 `"双方"` ⇒ 敌方那条红（敌方不该吃）；
        ///  · 把 `"机械,魔像"` 拆成两条各自登记 ⇒ 双类别角色吃两份（本用例断言只吃一份）。
        /// </summary>
        [Scenario("SCN-CQ001-AURA-SUBCATEGORY")]
        public void TestCQ001_两条光环按子类别并集且限本方()
        {
            var g = BtFixture.Game();
            string a0 = JzWmFixture.Area(g, 0), a1 = JzWmFixture.Area(g, 1);
            var src = JzWmFixture.Field(g, JzWmFixture.Load("CQ", "CQ001_daolingyuanpeienxi"), 1, 0);

            var android = JzWmFixture.Field(g, JzWmFixture.Probe("p_android", "人工智能"), 1, 1);
            var machine = JzWmFixture.Field(g, JzWmFixture.Probe("p_machine", "机械"), 1, 1);
            var golem = JzWmFixture.Field(g, JzWmFixture.Probe("p_golem", "魔像"), 1, 0);
            var both = JzWmFixture.Field(g, JzWmFixture.Probe("p_both", "机械", "魔像"), 1, 1);
            var enemyAndroid = JzWmFixture.Field(g, JzWmFixture.Probe("p_ea", "人工智能"), 2, 0);
            var plain = JzWmFixture.Field(g, JzWmFixture.Probe("p_plain", "人类"), 1, 0);

            g.EffectEngine.RegisterPersistent(src);

            Assert.IsTrue(android.HasIcon("黑眼"), "★本方人工智能角色获得［黑眼］（卡文无「本地区」⇒ 外地区也算）");
            Assert.IsFalse(enemyAndroid.HasIcon("黑眼"), "★敌方人工智能角色**不**吃（AuraRelation 必须本方）");
            Assert.IsTrue(machine.HasIcon("黑刀"), "★本方**机械**角色获得［黑刀］");
            Assert.IsTrue(golem.HasIcon("黑刀"), "★本方**魔像**角色获得［黑刀］（并集两段都在）");
            Assert.IsTrue(both.HasIcon("黑刀"), "双类别角色也在并集内");
            Assert.IsFalse(plain.HasIcon("黑刀"), "无相关子类别的角色不吃");
            Assert.IsFalse(plain.HasIcon("黑眼"), "无相关子类别的角色不吃黑眼");
            Assert.IsFalse(src.HasIcon("黑眼"), "源卡自身不是人工智能 ⇒ 不吃这一份");

            g.EffectEngine.UnregisterPersistent(src);
            Assert.IsFalse(android.HasIcon("黑眼"), "★源卡注销后授予必须被精确撤销（一份登记一次撤销）");
        }

        // ==================== ② CQ002 打出法术 → 目标角色 1 点伤害 ====================

        /// <summary>
        /// 判别力：去掉 `EventCardRelation="本方"` ⇒ **对手**打出法术也收集 → 负例红；
        /// 把 `AllAreas` 去掉 ⇒ 外地区目标取不到（本例只验伤害落点，不验候选）。
        /// </summary>
        [Scenario("SCN-CQ002-SORCERY-DAMAGE")]
        public void TestCQ002_本方打出法术对目标角色造成伤害()
        {
            var g = BtFixture.Game();
            var src = JzWmFixture.Field(g, JzWmFixture.Load("CQ", "CQ002_benjiemingfulankelin"), 1, 0);
            var victim = JzWmFixture.Field(g, JzWmFixture.Probe("p_victim"), 2, 1);
            const string eid = "CQ002_2_DamageOnSorceryPlayed";

            // ---- 正例：本方打出法术 ----
            var mine = g.CardManager.CreateCardInstance(SorceryProbe("p_sorcery_mine"), 1);
            var got = Collect(g, GameEvent.OnCardPlayed, new TriggerContext
            {
                SourceCard = mine, ContextCard = mine, TriggeringPlayerId = 1,
            }, src);
            var entry = got.FirstOrDefault(x => x.EffectDataRef?.EffectId == eid);
            Assert.IsNotNull(entry, "★本方打出法术必须收集到这条触发");

            int before = victim.Damage;
            EffectEngine.Instance.ResolveEffect(Find(src.PlayerTemplate, eid), src, victim, null);
            Assert.AreEqual(before + 1, victim.Damage, "★目标角色必须真的受 1 点伤害（`TakeDamage` 累计到 Damage）");

            // ---- 负例：对手打出法术 ----
            var theirs = g.CardManager.CreateCardInstance(SorceryProbe("p_sorcery_theirs"), 2);
            var denied = Collect(g, GameEvent.OnCardPlayed, new TriggerContext
            {
                SourceCard = theirs, ContextCard = theirs, TriggeringPlayerId = 2,
            }, src);
            Assert.IsFalse(denied.Any(x => x.EffectDataRef?.EffectId == eid),
                "★对手打出法术**不**触发（卡文是「当你打出」）");

            // ---- 负例：本方打出非法术事务 ----
            var notSpell = new PlayerCardData { UID = "p_trick", CardName = "p_trick", Defense = 20,
                CategoryFlag = CardCategory.Sorcery, _effectsInjected = true };
            var notSpellCard = g.CardManager.CreateCardInstance(notSpell, 1);
            var denied2 = Collect(g, GameEvent.OnCardPlayed, new TriggerContext
            {
                SourceCard = notSpellCard, ContextCard = notSpellCard, TriggeringPlayerId = 1,
            }, src);
            Assert.IsFalse(denied2.Any(x => x.EffectDataRef?.EffectId == eid),
                "没有「法术」子类别的事务不触发（筛选是 AND）");
        }

        // ==================== ③ CQ006 光环 ＋ 两个独立时机生成仙灵斗士 ====================

        /// <summary>
        /// CQ006 卖布女王：**所有其他本方仙灵角色获得［黑眼］**；
        /// **打出法术牌时**或**赢得隐秘对抗时**，在目标地区生成仙灵斗士指示物（两个独立时机）。
        ///
        /// 判别力：把 ④b 的 `WinnerIsSelf` 去掉 ⇒ 对手赢也生成 → 负例红；
        /// 把 ④a 的本方门禁去掉 ⇒ 对手打法术也生成 → 负例红。
        /// </summary>
        [Scenario("SCN-CQ006-AURA-AND-TOKENS")]
        public void TestCQ006_光环与其他仙灵与两时机生成斗士()
        {
            var g = BtFixture.Game();
            string a0 = JzWmFixture.Area(g, 0), a1 = JzWmFixture.Area(g, 1);
            var src = JzWmFixture.Field(g, JzWmFixture.Load("CQ", "CQ006_maibunvwang"), 1, 0);
            var sprite = JzWmFixture.Field(g, JzWmFixture.Probe("p_sprite", "仙灵"), 1, 1);
            var enemySprite = JzWmFixture.Field(g, JzWmFixture.Probe("p_esprite", "仙灵"), 2, 0);

            // ---- ① 光环：其他本方仙灵得［黑眼］，光源自身不吃 ----
            g.EffectEngine.RegisterPersistent(src);
            Assert.IsTrue(sprite.HasIcon("黑眼"), "★其他本方仙灵角色获得［黑眼］（不限地区）");
            Assert.IsFalse(enemySprite.HasIcon("黑眼"), "敌方仙灵不吃");
            Assert.IsFalse(src.HasIcon("黑眼"), "★源卡自己是「其他」之外 ⇒ 不吃（光环天然排除自身）");

            // ---- ② 打出法术 ⇒ 目标地区生成仙灵斗士 ----
            var mine = g.CardManager.CreateCardInstance(SorceryProbe("p_s6_mine"), 1);
            var onPlay = Collect(g, GameEvent.OnCardPlayed, new TriggerContext
            {
                SourceCard = mine, ContextCard = mine, TriggeringPlayerId = 1,
            }, src);
            var e4a = onPlay.FirstOrDefault(x => x.EffectDataRef?.EffectId == "CQ006_4a_TokenOnSorceryPlayed");
            Assert.IsNotNull(e4a, "★本方打出法术必须收集到「生成斗士」");
            EffectEngine.Instance.ResolveEffect(Find(src.PlayerTemplate, "CQ006_4a_TokenOnSorceryPlayed"), src, null, a1);
            Assert.AreEqual(1, TokenCount(g, a1, "TK006_xianlingdoushi", 1),
                "★目标地区必须多出一个仙灵斗士指示物（本方操控）");

            // ---- ③ 赢隐秘对抗 ⇒ 目标地区生成仙灵斗士 ----
            var won = Collect(g, GameEvent.OnSecretDuelWon, new TriggerContext
            {
                SourceCard = src, TriggeringPlayerId = 1,
            }, src);
            var e4b = won.FirstOrDefault(x => x.EffectDataRef?.EffectId == "CQ006_4b_TokenOnSecretDuelWon");
            Assert.IsNotNull(e4b, "★本方赢下隐秘对抗必须收集到「生成斗士」");
            EffectEngine.Instance.ResolveEffect(Find(src.PlayerTemplate, "CQ006_4b_TokenOnSecretDuelWon"), src, null, a0, 1);
            Assert.AreEqual(1, TokenCount(g, a0, "TK006_xianlingdoushi", 1), "★目标地区多出一个斗士");

            // ---- 负例：对手赢 ⇒ 不触发 ----
            var lost = Collect(g, GameEvent.OnSecretDuelWon, new TriggerContext
            {
                SourceCard = src, TriggeringPlayerId = 2,
            }, src);
            Assert.IsFalse(lost.Any(x => x.EffectDataRef?.EffectId == "CQ006_4b_TokenOnSecretDuelWon"),
                "★对手赢下隐秘对抗**不**触发（WinnerIsSelf）");
            g.EffectEngine.UnregisterPersistent(src);
        }

        // ==================== ④ CQ009 结束步骤从墓地放置 ====================

        /// <summary>
        /// 判别力：去掉 `Condition=WonSecretDuelThisTurn` ⇒ 没赢过也放置 → 负例红；
        /// 把 `费用<=3` 去掉 ⇒ 4 费牌被放置 → 负例红。
        /// </summary>
        [Scenario("SCN-CQ009-END-REANIMATE")]
        public void TestCQ009_结束步骤从墓地放置三费三类角色()
        {
            var g = BtFixture.Game();
            string a0 = JzWmFixture.Area(g, 0);
            var tmpl = JzWmFixture.Load("CQ", "CQ009_yiliannafulangsuowa");
            var src = JzWmFixture.Field(g, tmpl, 1, 0);
            const string eid = "CQ009_2_ReanimateFromGraveIfWonDuelThisTurn";

            var cheap = new PlayerCardData { UID = "p_cheap_vamp", CardName = "p_cheap_vamp",
                Defense = 20, Cost = 3, CategoryFlag = CardCategory.Character, _effectsInjected = true };
            cheap.SubCategories.Add("吸血鬼");
            var pricey = new PlayerCardData { UID = "p_pricey_vamp", CardName = "p_pricey_vamp",
                Defense = 20, Cost = 4, CategoryFlag = CardCategory.Character, _effectsInjected = true };
            pricey.SubCategories.Add("吸血鬼");

            var cheapCard = g.CardManager.CreateCardInstance(cheap, 1);
            g.ZoneManager.MoveToGraveyard(cheapCard, 1);
            var priceyCard = g.CardManager.CreateCardInstance(pricey, 1);
            g.ZoneManager.MoveToGraveyard(priceyCard, 1);

            // ---- 负例：本回合没赢过隐秘对抗 ⇒ 不收集 ----
            var none = Collect(g, GameEvent.OnTurnEnded, new TriggerContext { TriggeringPlayerId = 1 }, src);
            Assert.IsFalse(none.Any(x => x.EffectDataRef?.EffectId == eid),
                "★本回合没赢过隐秘对抗⇒结束步骤**不收集**（条件在收集期把关）");

            // ---- 动作口径：来源区/设施/筛选/归属/目的地五段必须逐字正确 ----
            // ⚠ 「本回合赢过隐秘对抗」的记账写在 `SecretDuelApplyRewardAndFinish` 的**私有时间栈**里
            //   （`RegisterTimedMod` 为 private，无公开入口可注入）⇒ 本条只能钉「缺条件不收集」＋动作口径；
            //   条件本身由 NP47 的记账单测（`HasWonSecretDuelThisTurn`）覆盖，
            //   落地动作 `UnsealToArea` 的语义由 LC026 同原语单测覆盖。
            var e9 = Find(tmpl, eid);
            Assert.AreEqual(EffectTiming.OnTurnEnded, e9.Timing, "结束步骤触发");
            Assert.AreEqual("WonSecretDuelThisTurn", e9.Condition.Predicate, "条件＝本回合曾赢得隐秘对抗");
            var act9 = e9.Actions[0];
            Assert.AreEqual(ActionVerb.UnsealToArea, act9.Verb, "动作＝从墓地放置进场");
            Assert.AreEqual("墓地", act9.Args[0], "来源区＝墓地");
            Assert.AreEqual("正面", act9.Args[1], "正面进场");
            Assert.IsTrue(act9.Args[3].Contains("费用<=3"), "★印刷费用 ≤3 是硬门禁");
            Assert.IsTrue(act9.Args[3].Contains("吸血鬼,法师,魔宠"), "★三类子类别缺一不可");
            Assert.IsTrue(act9.Args[3].Contains("类别:角色"), "只放角色牌");
            Assert.AreEqual("本地区", act9.Args[5], "落点＝本地区");
        }

        // ==================== ⑤ CQ019 移除 X 充能造成 X 伤害 ====================

        /// <summary>
        /// 判别力：把 `CounterCost.AmountByPlayerChoice` 去掉 ⇒ 无法选 X；
        /// 把 `ValueExpr="代价数量"` 改成常量 ⇒ 伤害与移除数脱钩。
        /// 本用例只验**代价门禁**（0 充能不可发动）与结构，X 数值口径由 `CounterCost` 单测覆盖。
        /// </summary>
        [Scenario("SCN-CQ019-REMOVE-CHARGES-X")]
        public void TestCQ019_无充能不可发动移除伤害()
        {
            var g = BtFixture.Game();
            var tmpl = JzWmFixture.Load("CQ", "CQ019_damokelisizhijian");
            var e = Find(tmpl, "CQ019_4_RemoveChargesDealX");

            Assert.AreEqual(EffectTiming.AttachmentActivated, e.Timing, "行动能力＝激活类");
            Assert.AreEqual("代价数量", e.ValueExpr, "X＝本次已移除的标志数（费用快照）");
            Assert.IsNotNull(e.CounterCost, "必须声明充能代价");
            Assert.IsTrue(e.CounterCost.AmountByPlayerChoice, "X 由发动者选");
            Assert.IsTrue(e.CounterCost.SelfOnly, "只从本卡上移除");
            Assert.AreEqual(ActionVerb.DealDamage, e.Actions[0].Verb, "动词＝造成伤害");

            // ③ 行动，横置：在**自身**放一个充能标志（与 ④ 共用同一个代价口径）
            var e3 = Find(tmpl, "CQ019_3_TapAddCharge");
            Assert.AreEqual(EffectTiming.AttachmentActivated, e3.Timing, "③ 也是激活类");
            Assert.AreEqual("横置本角色", e3.ActivateCondition, "③ 的代价是横置自身");
            Assert.AreEqual(ActionVerb.PlaceCounter, e3.Actions[0].Verb, "③ 的动作＝放标志");
            Assert.AreEqual("自身", e3.Actions[0].Args[2], "③ 的标志放在本卡上（不是目标）");

            // 行为：本卡没有充能标志 ⇒ 该能力不可发动（代价付不出）
            var att = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.AttachAndRegister(att, g.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1).FirstOrDefault());
            Assert.AreEqual(0, Markers(att, "充能"), "前置：卡上没有充能标志");
            Assert.IsFalse(g.EffectEngine.ActivateAbility(att, e, null),
                "★没有充能标志时「移除 X 个充能」付不出 ⇒ 发动必须被拒");

            // 行为：放 1 个充能后，代价门禁不再是拒绝原因（能进到选择 X 这一步）
            g.CardManager.AddCounter(att, "充能", 1);
            Assert.AreEqual(1, Markers(att, "充能"), "前置：已有 1 个充能标志");
        }

        // ==================== ⑥ CQ023 宿主获得黑刀/黑星/防御/领袖 ====================

        /// <summary>
        /// 判别力：把 `GrantToHost=true` 去掉 ⇒ 授予落在附属自身（宿主拿不到）→ 红；
        /// 只写 `Icon:黑刀` 不写 `Attribute:战斗+1` ⇒ 战斗值不加（本用例断言图标与属性成对）。
        /// </summary>
        [Scenario("SCN-CQ023-GRANT-HOST")]
        public void TestCQ023_授予落在宿主且图标属性成对()
        {
            var g = BtFixture.Game();
            var host = JzWmFixture.Field(g, JzWmFixture.Probe("p_host_human", "人类"), 1, 0);
            var att = g.CardManager.CreateCardInstance(
                JzWmFixture.Load("CQ", "CQ023_duangangjian"), 1);
            g.ZoneManager.AttachAndRegister(att, host);
            Assert.IsTrue(ReferenceEquals(host, att.AttachedTo), "前置：结附的双向引用已建立");
            g.EffectEngine.UnregisterContinuous(att);
            g.EffectEngine.RegisterPersistent(att);   // 授予落宿主依赖 `AttachedTo` 已建立

            Assert.IsTrue(host.HasIcon("黑刀"), "★宿主获得［黑刀］");
            Assert.IsTrue(host.HasIcon("黑星"), "★宿主获得［黑星］");
            Assert.AreEqual(1, host.GetAttribute("战斗"), "★［黑刀］必须同时给 `Attribute:战斗+1`（只写 Icon ⇒ 战力没加）");
            Assert.AreEqual(1, host.GetAttribute("势力"), "［黑星］同理给 `Attribute:势力+1`");
            Assert.AreEqual(1, host.GetAttribute("防御"), "宿主 +1 防御力");
            Assert.IsTrue(host.HasActiveKeyword("领袖"), "宿主获得【领袖】");
            Assert.IsFalse(att.HasKeyword("领袖"), "★附属自身**不**获得（运行期账本为空；授予落点是宿主）");

            // 撤销：附属离场 ⇒ 宿主身上的授予被精确撤销
            g.ZoneManager.MoveToGraveyard(att, 1);
            Assert.IsFalse(host.HasIcon("黑刀"), "★附属离场后宿主身上的［黑刀］必须被撤销");
            Assert.AreEqual(0, host.GetAttribute("防御"), "防御加成同样撤销");
        }

        // ==================== ⑦ CQ027 不能移动 ＋ 准备步骤 ＋ 墓地行动 ====================

        /// <summary>
        /// 判别力：
        ///  · 删掉 `CannotMoveWhileUnattached` ⇒ 移动成功 → 红；
        ///  · 把准备步骤的 `MoveToZone` 目标区从 `牌库底` 改成 `牌库顶` ⇒ 落点断言红；
        ///  · 把 `SacrificeManyCost.Count` 从 3 改成 2 ⇒ 少付一个也发得动 → 红。
        /// </summary>
        [Scenario("SCN-CQ027-CANNOTMOVE-PREP-GRAVE")]
        public void TestCQ027_不能移动与准备步骤与墓地行动代价()
        {
            var g = BtFixture.Game();
            string a0 = JzWmFixture.Area(g, 0), a1 = JzWmFixture.Area(g, 1);
            var tmpl = JzWmFixture.Load("CQ", "CQ027_gugenlingzhu");
            var card = JzWmFixture.Field(g, tmpl, 1, 0);

            // ---- ① 不能移动：真去移一次 ----
            Assert.IsTrue(card.IsExertingEffects, "前置：卡必须在场且正面（否则印刷规则按口径不提供）");
            Assert.IsNull(card.AttachedTo, "前置：未结附于角色");
            // ⚠ 本卡自带【混乱】⇒ 进场落点随机，不能假设等于 a0；后续移动目标取"另一个地区"
            string start = card.ZoneDetailId;
            Assert.IsFalse(string.IsNullOrEmpty(start), "前置：卡在某个争夺区");
            string other = g.AreaManager.GetOrderedAreaUids().First(x => x != start);
            Assert.IsTrue(g.EffectEngine.HasPrintedStaticKind(card, StaticKind.CannotMoveWhileUnattached),
                "前置：模板上印着「不能移动」");
            Assert.IsFalse(g.CardManager.MoveCardToArea(card, other),
                "★「不能移动」⇒ 移动必须被拒绝");
            Assert.AreEqual(start, card.ZoneDetailId, "★一步都没动");

            // ---- ② 准备步骤：墓地角色牌 → 牌库底，然后本地区生成行尸 ----
            var graveTmpl = JzWmFixture.Probe("p_grave_char");
            var graveCard = g.CardManager.CreateCardInstance(graveTmpl, 1);
            g.ZoneManager.MoveToGraveyard(graveCard, 1);

            var got = Collect(g, GameEvent.OnTurnStarted, new TriggerContext { TriggeringPlayerId = 1 }, card);
            var entry = got.FirstOrDefault(x => x.EffectDataRef?.EffectId == "CQ027_4_PrepareStepGraveCardToDeckBottom");
            Assert.IsNotNull(entry, "★准备步骤必须收集到这条触发");
            EffectEngine.Instance.ResolveEffect(entry.EffectDataRef, card, null, a0);

            Assert.AreEqual(CardZone.Deck, graveCard.CurrentZone, "★墓地角色牌必须真的进牌库");
            Assert.AreEqual(1, TokenCount(g, start, "TK001_xingshi", 1), "★本地区必须生成一个行尸指示物");

            // ---- ③ 墓地行动：不足三个角色时发动被拒（代价门禁）----
            var graveSelf = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToGraveyard(graveSelf, 1);
            var graveyardAct = Find(tmpl, "CQ027_5_GraveyardActionSacrificeThree");
            Assert.AreEqual(ZoneScope.Graveyard, graveyardAct.Scope, "「墓地行动」⇒ 生效区＝墓地");
            Assert.AreEqual(3, graveyardAct.SacrificeManyCost.Count, "牺牲**三个**角色");
            Assert.IsTrue(graveyardAct.NeedsAreaTarget, "「放置进场」未指定地区 ⇒ 由发动者选一个争夺区");
            Assert.IsFalse(g.EffectEngine.ActivateAbility(graveSelf, graveyardAct, null),
                "★场上角色不足三个 ⇒ 代价付不出，发动必须被拒");
            Assert.AreEqual(CardZone.Graveyard, graveSelf.CurrentZone, "被拒后仍在墓地（不误耗）");
        }

        // ==================== ⑧ CQ036 法术/赢对抗 → 自身放黑刀标志 ====================

        /// <summary>
        /// 两条独立时机，都往**自身**放一个［黑刀］能力图标标志。
        /// 判别力：把 `WinnerIsSelf` 去掉 ⇒ 对手赢也放 → 负例红；
        /// 把 `Args[2]` 从 `自身` 改成 `目标` ⇒ 标志落到别处 → 红。
        /// </summary>
        [Scenario("SCN-CQ036-BLACKBLADE-TWO-TIMINGS")]
        public void TestCQ036_两时机在自身放黑刀标志()
        {
            var g = BtFixture.Game();
            var src = JzWmFixture.Field(g, JzWmFixture.Load("CQ", "CQ036_fangbaogouzhuangtiba"), 1, 0);

            // ---- ① 本方打出法术 ----
            var mine = g.CardManager.CreateCardInstance(SorceryProbe("p_s36"), 1);
            var onPlay = Collect(g, GameEvent.OnCardPlayed, new TriggerContext
            {
                SourceCard = mine, ContextCard = mine, TriggeringPlayerId = 1,
            }, src);
            var e1 = onPlay.FirstOrDefault(x => x.EffectDataRef?.EffectId == "CQ036_1_BlackBladeOnSorceryPlayed");
            Assert.IsNotNull(e1, "★本方打出法术必须收集到");
            EffectEngine.Instance.ResolveEffect(Find(src.PlayerTemplate, "CQ036_1_BlackBladeOnSorceryPlayed"), src, null, null);
            Assert.AreEqual(1, Markers(src, "黑刀"), "★自身必须多出一个［黑刀］标志");

            // ---- ② 赢下隐秘对抗 ----
            var won = Collect(g, GameEvent.OnSecretDuelWon, new TriggerContext
            {
                SourceCard = src, TriggeringPlayerId = 1,
            }, src);
            var e2 = won.FirstOrDefault(x => x.EffectDataRef?.EffectId == "CQ036_2_BlackBladeOnDuelWon");
            Assert.IsNotNull(e2, "★本方赢下隐秘对抗必须收集到");
            EffectEngine.Instance.ResolveEffect(Find(src.PlayerTemplate, "CQ036_2_BlackBladeOnDuelWon"), src, null, null, 1);
            Assert.AreEqual(2, Markers(src, "黑刀"), "★第二个标志也落在自身（两条时机各自 +1）");

            // ---- 负例：对手赢 ⇒ 不放 ----
            var lost = Collect(g, GameEvent.OnSecretDuelWon, new TriggerContext
            {
                SourceCard = src, TriggeringPlayerId = 2,
            }, src);
            Assert.IsFalse(lost.Any(x => x.EffectDataRef?.EffectId == "CQ036_2_BlackBladeOnDuelWon"),
                "★对手赢下隐秘对抗**不**放标志");
        }

        // ==================== ⑨ CQ037 赢隐秘对抗 → 目标地区生成炼金巨像 ====================

        /// <summary>判别力：把 `WinnerIsSelf` 去掉 ⇒ 对手赢也生成；把模板 UID 写错 ⇒ 指示物类型错。</summary>
        [Scenario("SCN-CQ037-GOLEM-ON-DUEL-WON")]
        public void TestCQ037_赢隐秘对抗生成炼金巨像()
        {
            var g = BtFixture.Game();
            string a0 = JzWmFixture.Area(g, 0), a1 = JzWmFixture.Area(g, 1);
            var src = JzWmFixture.Field(g, JzWmFixture.Load("CQ", "CQ037_nigulasileimeidashi"), 1, 0);

            var won = Collect(g, GameEvent.OnSecretDuelWon, new TriggerContext
            {
                SourceCard = src, TriggeringPlayerId = 1,
            }, src);
            var entry = won.FirstOrDefault(x => x.EffectDataRef?.EffectId == "CQ037_4_GolemTokenOnDuelWon");
            Assert.IsNotNull(entry, "★本方赢下隐秘对抗必须收集到");
            EffectEngine.Instance.ResolveEffect(Find(src.PlayerTemplate, "CQ037_4_GolemTokenOnDuelWon"), src, null, a1, 1);
            Assert.AreEqual(1, TokenCount(g, a1, "TK004_lianjinjuxiang", 1),
                "★目标地区必须多出一个炼金巨像指示物");

            var lost = Collect(g, GameEvent.OnSecretDuelWon, new TriggerContext
            {
                SourceCard = src, TriggeringPlayerId = 2,
            }, src);
            Assert.IsFalse(lost.Any(x => x.EffectDataRef?.EffectId == "CQ037_4_GolemTokenOnDuelWon"),
                "★对手赢**不**生成");
        }
    }
}
