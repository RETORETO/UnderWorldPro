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
    /// 【CQ029③·2026-11-21 用户裁定】忠诚替代原语（1:1 点数替代）＋ CQ029 妖僧拉斯普京落地验收。
    ///
    /// <para>用户裁定原话：「用【绿】【红】【紫】替代任意种类忠诚需求 —— **1:1 点数替代**，
    /// 例如需要 3 黄的角色，资产区绿红紫黄的资产数量加起来 ≥3 即可」。</para>
    ///
    /// <para>本套件守六件事：</para>
    /// <list type="number">
    /// <item>结构：③ 是持续效果上的 `LoyaltySubstitution`（源=绿红紫、限独有角色、两通道），④ 的门禁三件套与两条 Gain；</item>
    /// <item>算法：用户那句话本身的例子（需求黄3 ＋ 资产绿1红1紫1 ⇒ 通过）；</item>
    /// <item>算法：**没有替代许可就不放行**（证明 ② 的通过是替代通道给的，不是精确匹配漏判）；</item>
    /// <item>算法：**1:1 不重复计数**（需求绿1红1紫1，3 个绿点够、2 个绿点不够）；</item>
    /// <item>算法：**不能用"总量 ≥ 总需求"近似**（需求黄1＋绿3、资产黄3＋绿1，总量 4=4 仍不通过）；</item>
    /// <item>行为：CQ029 在场上时独有角色牌可付忠诚、非独有角色牌不行；④ 结算把屏障同时给自身与进场的那张卡。</item>
    /// </list>
    ///
    /// <para>⚠ 第 6 条的行为用例需要 `UniqueField` 非空才代表"独有牌"（用户 2026-09 口径）。
    /// CQ 包 39 张目前全部未回填该字段 ⇒ 用例用显式赋值 `UniqueField` 的探针卡证明**逻辑正确**，
    /// 数据缺口本身不在本套件的守备范围内（见交付说明）。</para>
    /// </summary>
    public class Cq029LoyaltySubstitutionTests : TestRunner
    {
        private const string CqDir = "res://Cards/Data/PlayerCards/CQ/";

        // ==================== rig ====================

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261121 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(3);
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            game.TurnManager.PriorityPlayerId = 1;
            return game;
        }

        private static PlayerCardData LoadCq(string name)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(CqDir + name + ".tres");
            if (tmpl != null) CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static EffectData Find(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList) if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        /// <summary>造一张探针卡；`unique` 决定是不是"独有牌"（`UniqueField` 非空）。</summary>
        private static PlayerCardData Probe(string uid, CardCategory cat, int cost,
            bool unique = false, (CardColor Color, int Amount)[] loyalty = null)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = "探针_" + uid,
                Cost = cost,
                CategoryFlag = cat,
                Defense = (cat & CardCategory.Character) != 0 ? 3 : 0,
                Colors = new Array<CardColor>(),
                SubCategories = new Array<string>(),
                MagicDomains = new Array<MagicDomain>(),
            };
            if (loyalty != null)
                foreach (var (c, n) in loyalty)
                {
                    t.Colors.Add(c);
                    t.ColorLoyaltyRequirements.Add(new ColorLoyaltyRequirement { Color = c, Amount = n });
                }
            if (unique) t.UniqueField = "探针独有";
            t._effectsInjected = true;
            return t;
        }

        private static System.Collections.Generic.Dictionary<CardColor, int> Colors(params (CardColor Color, int N)[] pairs)
        {
            var d = new System.Collections.Generic.Dictionary<CardColor, int>();
            foreach (var (c, n) in pairs) d[c] = n;
            return d;
        }

        /// <summary>空领域点数表（CQ029 的用例都只谈颜色需求）。</summary>
        private static System.Collections.Generic.Dictionary<MagicDomain, int> Domains()
            => new System.Collections.Generic.Dictionary<MagicDomain, int>();

        /// <summary>CQ029 声明的那一条替代许可（直接从卡数据里取，不在测试里另写一份）。</summary>
        private static List<LoyaltySubstitutionSpec> Cq029Spec()
        {
            var eff = Find(LoadCq("CQ029_yaosenglasipujing"), "CQ029_3_LoyaltySubstitution");
            Assert.IsNotNull(eff, "前置：CQ029③ 存在");
            Assert.IsNotNull(eff.LoyaltySubstitution, "前置：③ 声明了忠诚替代");
            return new List<LoyaltySubstitutionSpec> { eff.LoyaltySubstitution };
        }

        private static void PutAsset(GameInitializer game, string uid, CardColor color)
        {
            var t = new PlayerCardData
            {
                UID = uid, CardName = "资产_" + uid, Cost = 1,
                CategoryFlag = CardCategory.Character, Defense = 3,
                Colors = new Array<CardColor> { color },
                SubCategories = new Array<string>(),
                MagicDomains = new Array<MagicDomain>(),
                _effectsInjected = true,
            };
            game.ZoneManager.MoveToAsset(game.CardManager.CreateCardInstance(t, 1), 1);
        }

        /// <summary>把 CQ029 放到场上（持续效果生效的前提）。</summary>
        private static CardInstance FieldCq029(GameInitializer game, string area)
        {
            var card = game.CardManager.CreateCardInstance(LoadCq("CQ029_yaosenglasipujing"), 1);
            game.ZoneManager.MoveToArea(card, area, 1);
            game.EffectEngine.RegisterPersistent(card);
            return card;
        }

        // ==================== 1 · 结构 ====================

        /// <summary>
        /// 四条能力单元：①② 【隐秘】词条（前提＝秘社有【隐秘】）、③ 忠诚替代声明、④ 旁观独有角色进场。
        ///
        /// ★转红方式：删掉 ③ 的 `LoyaltySubstitution` / 把 `RequireUnique` 置 false /
        /// 把 ④ 的 `Timing` 改回 `EnterTrigger`（自身语义）⇒ 对应断言红。
        /// </summary>
        [Scenario("SCN-CQ029-STRUCT")]
        public void TestCq029_结构_四条能力单元()
        {
            var t = LoadCq("CQ029_yaosenglasipujing");
            Assert.IsNotNull(t, "前置：加载 CQ029");

            // ①② 词条＋前提
            foreach (var (id, kw) in new[]
            {
                ("CQ029_1_RenownIfSecret", "声望"),
                ("CQ029_2_FamousIfSecret", FamousKeywordRule.Keyword),
            })
            {
                var e = Find(t, id);
                Assert.IsNotNull(e, $"{id} 存在");
                Assert.AreEqual(EffectTiming.Continuous, e.Timing, $"{id} 是持续（不是触发）");
                Assert.AreEqual(1, e.PrereqSpec?.Amount ?? 0, $"{id} 前提＝【隐秘】1");
                bool granted = false;
                foreach (var g in e.ContinuousGrants ?? new Array<EffectGrant>())
                    if (g != null && g.Kind == "Keyword" && g.Value == kw) granted = true;
                Assert.IsTrue(granted, $"{id} 授予词条「{kw}」");
            }

            // ③ 忠诚替代
            var sub = Find(t, "CQ029_3_LoyaltySubstitution");
            Assert.IsNotNull(sub, "③ 存在");
            Assert.AreEqual(EffectTiming.Continuous, sub.Timing, "③ 是持续（作用于费用/忠诚校验期）");
            var spec = sub.LoyaltySubstitution;
            Assert.IsNotNull(spec, "③ 声明 LoyaltySubstitution");
            Assert.AreEqual("绿;红;紫", spec.SourceColors, "替代源＝绿红紫");
            Assert.AreEqual("全部", spec.AppliesTo, "颜色与领域都可替代（FAQ 明示领域图标）");
            Assert.IsTrue(spec.RequireUnique, "限**独有**角色牌");
            Assert.AreEqual(CardCategory.Character, spec.RequireCategory, "限**角色**牌");
            Assert.AreEqual("打出,现身", spec.Channels, "打出与付费现身两条通道");

            // ④ 旁观进场＋两条 Gain
            var trig = Find(t, "CQ029_4_BarrierOnOtherUniqueAllyEnter");
            Assert.IsNotNull(trig, "④ 存在（④⑤ 是同一条效果，只许一条）");
            Assert.AreEqual(EffectTiming.EnterTriggerOther, trig.Timing, "旁观进场用 EnterTriggerOther（EnterTrigger 只收自己）");
            Assert.IsTrue(trig.EventCardExcludeSelf, "「另一个」⇒ 排除自身");
            Assert.AreEqual("本方", trig.EventCardRelation, "只认本方");
            Assert.AreEqual("独有;类别:角色", trig.EventCardFilter, "只认独有角色");
            Assert.AreEqual(2, trig.Actions.Count, "两个对象各一条 Gain");
            Assert.AreEqual("自身", trig.Actions[0].Args[2], "第一条给妖僧拉斯普京自己");
            Assert.AreEqual("触发卡", trig.Actions[1].Args[2], "第二条给**进场的那张卡**");
            Assert.AreEqual("直到回合结束", trig.Duration, "屏障到回合结束");
        }

        // ==================== 2 · 用户那句话的例子 ====================

        /// <summary>
        /// 需求【黄】3、资产区绿1＋红1＋紫1 ⇒ 缺口 3、替代池 3 ⇒ **通过**。
        /// 这是用户裁定里逐字给出的例子，必须原样成立。
        ///
        /// ★转红方式：把 `SubstitutionCovers` 的池子算法改成"只要有替代源颜色就放行"
        /// ⇒ 下面的不足例（第 3 条）会红；只把 `deficit <= pool` 写成 `pool > 0` ⇒ 本条的不足对照红。
        /// </summary>
        [Scenario("SCN-CQ029-SUB-USER-EXAMPLE")]
        public void TestCq029_替代_用户例子三黄对绿红紫各一()
        {
            var card = Probe("T_cq029_yellow3", CardCategory.Character, 3, unique: true,
                loyalty: new[] { (CardColor.Yellow, 3) });
            var spec = Cq029Spec();

            Assert.IsTrue(card.ValidateLoyalty(
                    Colors((CardColor.Green, 1), (CardColor.Red, 1), (CardColor.Purple, 1)),
                    Domains(), spec, "打出"),
                "绿1＋红1＋紫1 应满足【黄】3（1:1 替代）");

            // 对照组：少一点就不够
            Assert.IsFalse(card.ValidateLoyalty(
                    Colors((CardColor.Green, 1), (CardColor.Red, 1)),
                    Domains(), spec, "打出"),
                "绿1＋红1 只有 2 点 ⇒ 不满足【黄】3");
        }

        // ==================== 3 · 没有许可就不放行 ====================

        /// <summary>
        /// 同一套可用点数，**不给**替代许可 ⇒ 不通过。
        /// 这条证明上一例的"通过"是替代通道给的，而不是精确匹配本来就会过（否则等于没约束力）。
        ///
        /// ★转红方式：把 `ValidateLoyalty` 改成"只要传了 spec 就 return true" ⇒ 本用例红。
        /// </summary>
        [Scenario("SCN-CQ029-SUB-NO-PERMISSION")]
        public void TestCq029_替代_无许可则不放行()
        {
            var card = Probe("T_cq029_yellow3b", CardCategory.Character, 3, unique: true,
                loyalty: new[] { (CardColor.Yellow, 3) });
            var avail = Colors((CardColor.Green, 1), (CardColor.Red, 1), (CardColor.Purple, 1));

            Assert.IsFalse(card.ValidateLoyalty(avail, Domains()), "没有替代许可 ⇒ 【黄】3 不满足");
            Assert.IsTrue(card.ValidateLoyalty(avail, Domains(), Cq029Spec(), "打出"), "给了许可才满足");
        }

        // ==================== 4 · 1:1 不重复计数 ====================

        /// <summary>
        /// 需求【绿】1【红】1【紫】1，资产绿3 ⇒ 绿自己顶 1 点、剩 2 点进池 ⇒ 缺口 2 ＝ 池 2 ⇒ 通过；
        /// 资产绿2 ⇒ 池 1 &lt; 缺口 2 ⇒ **不通过**。
        ///
        /// 这条专守"1:1"：若实现按"每种需求各自看池子总量"（池子被重复使用），绿2 也会通过。
        ///
        /// ★转红方式：把 `SubstitutionCovers` 里"先用本色顶、扣减余额"那两步删掉，
        /// 改成对每条需求都拿**原始**池比较 ⇒ 第二个断言红。
        /// </summary>
        [Scenario("SCN-CQ029-SUB-ONE-TO-ONE")]
        public void TestCq029_替代_一点只抵一点()
        {
            var card = Probe("T_cq029_green_red_purple", CardCategory.Character, 3, unique: true,
                loyalty: new[] { (CardColor.Green, 1), (CardColor.Red, 1), (CardColor.Purple, 1) });
            var spec = Cq029Spec();

            Assert.IsTrue(card.ValidateLoyalty(Colors((CardColor.Green, 3)), Domains(), spec, "打出"),
                "绿3 ⇒ 顶掉绿1、剩 2 点补红与紫（缺口 2 ＝ 池 2）");
            Assert.IsFalse(card.ValidateLoyalty(Colors((CardColor.Green, 2)), Domains(), spec, "打出"),
                "绿2 ⇒ 只剩 1 点补 2 点缺口 ⇒ 不满足（两点不能同时抵红和紫）");
        }

        // ==================== 5 · 不能用"总量比较"近似 ====================

        /// <summary>
        /// 需求【黄】1＋【绿】3，资产黄3＋绿1 ⇒ 总需求 4 ＝ 总资产 4，但**不通过**：
        /// 黄自己顶掉黄1 后剩的黄2 不是替代源、进不了池；绿缺 2 而池只有 0。
        ///
        /// 这条是"近似算法"的护栏：用户允许"比较近似的逻辑运算"，但近似到
        /// "总点数 ≥ 总需求"就会把这类局面误判成可以通过。
        ///
        /// ★转红方式：把算法换成 `Σ可用 ≥ Σ需求 ⇒ true` ⇒ 本用例红。
        /// </summary>
        [Scenario("SCN-CQ029-SUB-NOT-TOTAL-ONLY")]
        public void TestCq029_替代_总量相等仍然不足()
        {
            var card = Probe("T_cq029_yellow1_green3", CardCategory.Character, 4, unique: true,
                loyalty: new[] { (CardColor.Yellow, 1), (CardColor.Green, 3) });

            Assert.IsFalse(card.ValidateLoyalty(
                    Colors((CardColor.Yellow, 3), (CardColor.Green, 1)),
                    Domains(), Cq029Spec(), "打出"),
                "总量 4=4 但黄点数补不了绿的缺口 ⇒ 不满足");
        }

        // ==================== 6 · 真实卡：场上 CQ029 才提供许可，且只惠及独有角色 ====================

        /// <summary>
        /// 空场时独有角色牌付不出【黄】3；把 CQ029 放上场后同一张卡付得出；换了非独有角色牌仍付不出。
        ///
        /// 走的是**真实装配**：`PlayerManager.CanPayLoyalty` → `EffectEngine.GetLoyaltySubstitutions`
        /// → 场上卡的真实持续效果（不经测试桩），所以同时守住"注入链没断"这件事。
        ///
        /// ★转红方式：① 删掉 `GameInitializer` 里 `PlayerManager.EffectEngineRef = effectEngine` ⇒ 第一条红；
        /// ② 把 `RequireUnique` 置 false ⇒ 第三条红。
        /// </summary>
        [Scenario("SCN-CQ029-SUB-FIELD-PERMISSION")]
        public void TestCq029_替代_场上才生效且限独有()
        {
            var game = NewGame();
            string area = game.TurnManager.AreaManagerRef.GetOrderedAreaUids()[0];
            PutAsset(game, "T_cq029_asset_g", CardColor.Green);
            PutAsset(game, "T_cq029_asset_r", CardColor.Red);
            PutAsset(game, "T_cq029_asset_p", CardColor.Purple);

            var uniqueProbe = Probe("T_cq029_unique_probe", CardCategory.Character, 1, unique: true,
                loyalty: new[] { (CardColor.Yellow, 3) });
            var plainProbe = Probe("T_cq029_plain_probe", CardCategory.Character, 1, unique: false,
                loyalty: new[] { (CardColor.Yellow, 3) });

            Assert.AreEqual(0, game.PlayerManager.GetColorLoyalty(1).TryGetValue(CardColor.Yellow, out var y) ? y : 0,
                "前置：资产区没有【黄】");

            Assert.IsFalse(game.PlayerManager.CanPayLoyalty(1, uniqueProbe),
                "CQ029 不在场 ⇒ 没有替代许可 ⇒ 付不出【黄】3");

            FieldCq029(game, area);

            Assert.IsTrue(game.PlayerManager.CanPayLoyalty(1, uniqueProbe),
                "★CQ029 在场 ⇒ 独有角色牌可用绿红紫替代【黄】3");
            Assert.IsTrue(game.PlayerManager.CanPayLoyalty(1, uniqueProbe, "现身"),
                "付费现身通道同样适用（卡文『打出或付费现身』）");
            Assert.IsFalse(game.PlayerManager.CanPayLoyalty(1, plainProbe),
                "非独有角色牌不享受替代（卡文限定『独有角色牌』）");
        }

        // ==================== 7 · ④ 结算：两个对象都拿到屏障 ====================

        public void TestCq029_真实进场触发保留对象和版本()
        {
            foreach (bool reentered in new[] { false, true })
            {
                var g = JzWmFixture.Game();
                string area = JzWmFixture.Area(g);
                var source = FieldCq029(g, area);
                JzWmFixture.Settle(g);
                var ally = g.CardManager.CreateCardInstance(
                    Probe("new-unique", CardCategory.Character, 1, unique: true), 1);
                g.ZoneManager.MoveToArea(ally, area, 1);
                Assert.IsFalse(g.StackManager.IsEmpty, "真实进场应收集旁观触发");
                Assert.IsFalse(ally.HasGuard);
                Assert.IsFalse(source.HasGuard);
                if (reentered)
                {
                    // 改由对手控制后再进场，避免再次创建新的本方旁观触发。
                    g.ZoneManager.MoveToHand(ally, 1);
                    g.ZoneManager.MoveToArea(ally, area, 2);
                    Assert.AreEqual(2, ally.EffectiveControllerId);
                }
                JzWmFixture.Settle(g);
                Assert.IsTrue(source.HasGuard, "来源本身应获得屏障");
                Assert.AreEqual(!reentered, ally.HasGuard, "屏障只给触发时的进场版本");
            }
        }

        /// <summary>
        /// 直调结算（与 XG013 同款）：`TriggerContextCard`＝刚进场的独有角色 ⇒
        /// 妖僧拉斯普京与它**各自**获得屏障；不是两条都落在同一个人身上。
        ///
        /// 收集侧的门禁（另一个／本方／独有角色）由结构断言守住，收集机制本身是
        /// `MatchesEventCardGate` 的既有通道（XG013 已在用），本用例只守本卡独有的"两个对象"。
        ///
        /// ★转红方式：把第二条 Gain 的 `Args[2]` 写回 `"自身"`（或删掉 `ApplyGain` 的 `"触发卡"` 分支）
        /// ⇒ 第二条断言红。
        /// </summary>
        [Scenario("SCN-CQ029-BARRIER-BOTH")]
        public void TestCq029_触发_两者都获得屏障()
        {
            var game = NewGame();
            string area = game.TurnManager.AreaManagerRef.GetOrderedAreaUids()[0];
            var rasputin = FieldCq029(game, area);

            var newcomer = game.CardManager.CreateCardInstance(
                Probe("T_cq029_newcomer", CardCategory.Character, 1, unique: true), 1);
            game.ZoneManager.MoveToArea(newcomer, area, 1);
            game.EffectEngine.RegisterPersistent(newcomer);

            var trig = Find(rasputin.PlayerTemplate, "CQ029_4_BarrierOnOtherUniqueAllyEnter");
            Assert.IsNotNull(trig, "前置：④ 存在");

            game.EffectEngine.TriggerContextCard = newcomer;
            game.EffectEngine.ResolveEffect(trig, rasputin, null, "", -1);

            Assert.IsTrue(rasputin.HasGuard, "★妖僧拉斯普京自己获得屏障（屏障走 `SetGuard`，不是关键字集合）");
            Assert.IsTrue(newcomer.HasGuard, "★进场的那张卡也获得屏障");
        }
    }
}
