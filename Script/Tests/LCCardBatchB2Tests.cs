using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【LC 卡效果·批 B2】2026-11-07。三张卡 + 三个纯加小原语。
    ///
    /// 本批三个原语（都是「加」不是「改」，缺省＝旧行为逐字不变）：
    ///  · `EffectData.AuraFilterSubCategory` —— 光环的**子类别**筛选（LC010「所有位于本地区的本方**僧侣**角色」）。
    ///    既有 `AuraFilterKeyword` 只能筛关键字，僧侣是子类别，用不了；
    ///  · `CardCostSpec.LocalZoneOnly` —— 牌作代价的候选限定**来源卡所在地区**
    ///    （LC010「横置一个**本地区**的本方僧侣角色」）。缺省候选是该控制者**全部地区**的卡；
    ///  · `PrereqKind.AreaHasSubCategory` —— 持续前提"所在地区具有某地区子类别"
    ///    （LC011「若荒野长老位于**黄昏地区**，则其获得屏障」）。
    ///
    /// 覆盖口径（每个新原语至少一条**负例**）：
    ///  · 光环子类别：**非僧侣**角色不得 +1（★不筛子类别时这里会红）；
    ///  · 光环地区：**别的地区**的僧侣不得 +1（★ `AuraLocalZoneOnly` 失效时红）；
    ///  · 光环归属：**敌方**僧侣不得 +1；
    ///  · 代价地区：**别的地区**的僧侣不得进候选（★ `LocalZoneOnly` 失效时红）；
    ///  · 地区子类别前提：非黄昏地区**没有**屏障（★前提恒真时红）。
    /// </summary>
    public class LCCardBatchB2Tests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/LC/";

        // ==================== 夹具 ====================

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261107 };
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

        private static PlayerCardData Probe(string uid, CardCategory cat = CardCategory.Character,
            int cost = 1, int defense = 2, params string[] subs)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = "探针_" + uid,
                Cost = cost,
                CategoryFlag = cat,
                Strength = 0,
                Defense = defense,
            };
            foreach (var s in subs ?? System.Array.Empty<string>()) t.SubCategories.Add(s);
            t._effectsInjected = true;
            return t;
        }

        /// <summary>注册一个带指定子类别的地区（走真实注册口）。</summary>
        private static string RegisterArea(GameInitializer game, string uid, int slot, params string[] subs)
        {
            var data = new AreaCardData { UID = uid, CardName = "地区_" + uid };
            foreach (var s in subs ?? System.Array.Empty<string>()) data.SubCategories.Add(s);
            var inst = game.CardManager.CreateCardInstance(data, 0);
            game.AreaManager.RegisterArea(uid, slot, inst);
            return uid;
        }

        private static CardInstance OnField(GameInitializer game, PlayerCardData tpl, int pid, string area)
        {
            var c = game.CardManager.CreateCardInstance(tpl, pid);
            game.ZoneManager.MoveToArea(c, area, pid);
            return c;
        }

        private static string FirstArea(GameInitializer game)
            => game.AreaManager.GetOrderedAreaUids()[0];

        /// <summary>把 LC010 结附到目标地区（host=null ＋ zoneDetailUid ⇒ 结附于地区）。</summary>
        private static CardInstance AttachToArea(GameInitializer game, CardInstance att, int pid, string area)
        {
            game.ZoneManager.AttachAndRegister(att, null, area);
            EffectEngine.Instance.RegisterPersistent(att);
            EffectEngine.Instance.ReevaluateAuras(pid);
            return att;
        }

        // ==================== ① 结构 ====================

        /// <summary>LC010：结附地区 ＋ 光环（子类别/仅本地区）＋ 牌作代价（本地区/未横置）＋ 移 1 创伤 ＋ 预测1。</summary>
        public void TestLC010_结构_光环与代价()
        {
            var tmpl = Load("LC010_shenggonghuijiaotang");

            Assert.IsNotNull(tmpl.TargetRules, "「结附于目标地区」需要打出目标规则");
            Assert.AreEqual(TargetKind.Area, tmpl.TargetRules[0].Kind, "结附目标＝地区");

            var aura = Find(tmpl, "LC010_2_AuraLocalFriendlyMonkDefense");
            Assert.IsNotNull(aura, "应有『本方僧侣 +1 防御』光环");
            Assert.AreEqual(EffectTiming.Continuous, aura.Timing, "持续效果");
            Assert.IsTrue(aura.IsAura, "『所有…角色获得』＝光环");
            Assert.IsTrue(aura.AuraLocalZoneOnly, "『位于**本地区**』");
            Assert.AreEqual("僧侣", aura.AuraFilterSubCategory, "『**僧侣**角色』⇒ 子类别筛选（本批新增字段）");
            Assert.IsFalse(aura.AuraIncludesSelf, "附属不是角色，永不满足『僧侣角色』");
            Assert.AreEqual("Attribute", aura.ContinuousGrants[0].Kind, "防御走属性通道");
            Assert.AreEqual("防御", aura.ContinuousGrants[0].Value);
            Assert.AreEqual(1, aura.ContinuousGrants[0].Amount);

            var act = Find(tmpl, "LC010_3_TapMonkRemoveTraumaPredict");
            Assert.IsNotNull(act, "应有『行动，横置，横置僧侣：移 1 创伤，预测1』");
            Assert.AreEqual(EffectTiming.AttachmentActivated, act.Timing, "附属的激活能力");
            Assert.AreEqual("行动", act.ActivateWindow, "卡文『**行动**』");
            Assert.IsNotNull(act.CardCost, "『横置一个本地区的本方僧侣角色』⇒ 牌作代价");
            Assert.AreEqual("本方正面角色", act.CardCost.FromZone, "代价须有本方正面角色身份");
            Assert.IsFalse(act.CardCost.HostSelf, "取来源控制者的场上角色，不是本卡封印的牌");
            Assert.IsTrue(act.CardCost.UntappedOnly, "已横置的僧侣不能当代价");
            Assert.AreEqual("子类别:僧侣", act.CardCost.Filter, "代价＝僧侣");
            Assert.IsTrue(act.CardCost.LocalZoneOnly, "『**本地区**的』⇒ 本批新增的地区限定");
            Assert.AreEqual(ActionVerb.Tap, act.CardCost.CostAction.Verb, "对代价卡执行的动作＝横置");

            Assert.IsTrue(act.Target.IsLocalZone, "目标『本地区的目标角色』");
            Assert.AreEqual(2, act.Actions.Count, "两个动作");
            Assert.AreEqual(ActionVerb.RemoveTrauma, act.Actions[0].Verb, "先移除创伤");
            Assert.AreEqual("1", act.Actions[0].Args[1], "『**一个**创伤标志』（数量位 1，不是全部）");
            Assert.AreEqual(ActionVerb.Predict, act.Actions[1].Verb, "然后预测1");
            Assert.AreEqual("1", act.Actions[1].Args[0]);
        }

        /// <summary>LC008：快速行动 ＋ 「非人类**且**非天使」用 Filter 的双重取反表达。</summary>
        public void TestLC008_结构_两个排除与快速行动()
        {
            var tmpl = Load("LC008_pochu");
            var e = Find(tmpl, "LC008_2_DestroyNonHumanNonAngel");
            Assert.IsNotNull(e, "应有『快速行动：消灭目标非人类且非天使角色』");
            Assert.AreEqual(EffectTiming.OnSorceryCast, e.Timing, "事务卡打出即结算");
            Assert.AreEqual(PlayTiming.Response, e.PlayTiming, "『**快速**行动』");
            Assert.AreEqual("!子类别:人类;!子类别:天使", e.Target.Filter,
                "『非人类**且**非天使』＝段间 AND ＋ 段首取反（两条 Restrictions 共用 Param，表达不了）");
            Assert.AreEqual(ActionVerb.Destroy, e.Actions[0].Verb, "消灭");
        }

        /// <summary>LC011：黄昏地区前提 ＋ 屏障授予给自身。</summary>
        public void TestLC011_结构_黄昏地区屏障()
        {
            var tmpl = Load("LC011_huangyezhanglao");
            var e = Find(tmpl, "LC011_2_BarrierInDuskArea");
            Assert.IsNotNull(e, "应有『位于黄昏地区则获得屏障』");
            Assert.AreEqual(EffectTiming.Continuous, e.Timing, "持续效果");
            Assert.IsNotNull(e.PrereqSpec, "需要前提");
            Assert.AreEqual(PrereqKind.AreaHasSubCategory, e.PrereqSpec.Kind,
                "『位于**黄昏地区**』⇒ 地区子类别前提（本批新增）");
            Assert.AreEqual("黄昏", e.PrereqSpec.Param);
            Assert.IsFalse(e.IsAura, "『**其**获得屏障』是给自己，不是光环");
            Assert.AreEqual("Keyword", e.ContinuousGrants[0].Kind, "屏障是关键字");
            Assert.AreEqual("屏障", e.ContinuousGrants[0].Value);
        }

        // ==================== ② 光环子类别与地区（含负例）====================

        /// <summary>
        /// 光环四向：本地区本方僧侣 **+1**；非僧侣 **+0**；敌方僧侣 **+0**；别的地区的本方僧侣 **+0**。
        /// ★负例：不筛子类别 ⇒ 非僧侣也会 +1（第 2 条红）；`AuraLocalZoneOnly` 失效 ⇒ 别的地区的僧侣也 +1（第 4 条红）。
        /// </summary>
        [Scenario("SCN-LC010-ADMISSION-46D6347B3C") ]
        public void TestLC010_光环_只加本地区本方僧侣()
        {
            var game = NewGame();
            string areaA = RegisterArea(game, "AreaSlot_LC010A", 21, "城市");
            string areaB = RegisterArea(game, "AreaSlot_LC010B", 22, "城市");

            var monkA = OnField(game, Probe("T_monk_a", CardCategory.Character, 1, 2, "人类", "僧侣"), 1, areaA);
            var layA = OnField(game, Probe("T_lay_a", CardCategory.Character, 1, 2, "人类"), 1, areaA);
            var enemyMonkA = OnField(game, Probe("T_emonk_a", CardCategory.Character, 1, 2, "人类", "僧侣"), 2, areaA);
            var monkB = OnField(game, Probe("T_monk_b", CardCategory.Character, 1, 2, "人类", "僧侣"), 1, areaB);

            int defMonkA = monkA.GetAttribute("防御");
            int defLayA = layA.GetAttribute("防御");
            int defEnemy = enemyMonkA.GetAttribute("防御");
            int defMonkB = monkB.GetAttribute("防御");

            var lc010 = game.CardManager.CreateCardInstance(Load("LC010_shenggonghuijiaotang"), 1);
            AttachToArea(game, lc010, 1, areaA);

            Assert.AreEqual(defMonkA + 1, monkA.GetAttribute("防御"),
                "本地区本方**僧侣** +1（光环生效）");
            Assert.AreEqual(defLayA, layA.GetAttribute("防御"),
                "**非僧侣**不得 +1（★AuraFilterSubCategory 失效时这里会红）");
            Assert.AreEqual(defEnemy, enemyMonkA.GetAttribute("防御"),
                "**敌方**僧侣不得 +1（光环只遍历来源控制者）");
            Assert.AreEqual(defMonkB, monkB.GetAttribute("防御"),
                "**别的地区**的僧侣不得 +1（★AuraLocalZoneOnly 失效时这里会红）");
        }

        /// <summary>
        /// 牌作代价的候选：只收**本地区**的**未横置** **本方** **僧侣**。
        /// ★负例：`LocalZoneOnly` 失效 ⇒ 别的地区的僧侣也进候选（第 1 条红）。
        /// </summary>
        [Scenario("SCN-LC010-ADMISSION-23419FB882") ]
        public void TestLC010_代价_只收本地区未横置本方僧侣()
        {
            var game = NewGame();
            string areaA = RegisterArea(game, "AreaSlot_LC010C", 23, "城市");
            string areaB = RegisterArea(game, "AreaSlot_LC010D", 24, "城市");

            var monkA = OnField(game, Probe("T_c_monk_a", CardCategory.Character, 1, 2, "人类", "僧侣"), 1, areaA);
            OnField(game, Probe("T_c_lay_a", CardCategory.Character, 1, 2, "人类"), 1, areaA);
            OnField(game, Probe("T_c_emonk_a", CardCategory.Character, 1, 2, "人类", "僧侣"), 2, areaA);
            var monkB = OnField(game, Probe("T_c_monk_b", CardCategory.Character, 1, 2, "人类", "僧侣"), 1, areaB);

            var lc010 = game.CardManager.CreateCardInstance(Load("LC010_shenggonghuijiaotang"), 1);
            game.ZoneManager.AttachAndRegister(lc010, null, areaA);

            var spec = Find(lc010.PlayerTemplate, "LC010_3_TapMonkRemoveTraumaPredict").CardCost;
            var cands = EffectEngine.Instance.GetCardCostCandidates(lc010, spec);

            Assert.AreEqual(1, cands.Count, "只有**本地区**的那 1 个本方僧侣合规（★LocalZoneOnly 失效时会是 2）");
            Assert.IsTrue(ReferenceEquals(cands[0], monkA), "候选＝本地区的本方僧侣");
            bool hasOtherArea = false, hasEnemy = false, hasLay = false;
            foreach (var c in cands)
            {
                if (ReferenceEquals(c, monkB)) hasOtherArea = true;
                if (c.ControllerId == 2) hasEnemy = true;
                if (!c.HasSubCategory("僧侣")) hasLay = true;
            }
            Assert.IsFalse(hasOtherArea, "别的地区的僧侣不得进候选");
            Assert.IsFalse(hasEnemy, "敌方僧侣不得进候选");
            Assert.IsFalse(hasLay, "非僧侣不得进候选");

            // 已横置也不合法（UntappedOnly）
            monkA.SetTapped(true);
            Assert.AreEqual(0, EffectEngine.Instance.GetCardCostCandidates(lc010, spec).Count,
                "已横置的僧侣不能当代价");
        }

        // ==================== ③ 地区子类别前提（含负例）====================

        /// <summary>
        /// LC011 在**黄昏**地区获得屏障；在普通地区**没有**屏障；换到黄昏地区后获得。
        /// ★负例：前提恒真（不判地区）⇒ 普通地区那条会红。
        /// </summary>
        [Scenario("SCN-LC011-ADMISSION-1D3492ECBA") ]
        public void TestLC011_前提_黄昏地区才有屏障()
        {
            var game = NewGame();
            string dusk = RegisterArea(game, "AreaSlot_Dusk", 25, "黄昏", "异界");
            string city = RegisterArea(game, "AreaSlot_City", 26, "城市");

            Assert.IsTrue(game.AreaManager.AreaHasSubCategory(dusk, "黄昏"), "前置：黄昏地区命中");
            Assert.IsFalse(game.AreaManager.AreaHasSubCategory(city, "黄昏"), "前置：城市地区不命中");

            var c = OnField(game, Load("LC011_huangyezhanglao"), 1, city);
            EffectEngine.Instance.ReevaluatePrereqs(1);
            Assert.IsFalse(c.HasKeyword("屏障"),
                "在**普通地区**没有屏障（★前提恒真时这里会红）");

            // 移动到黄昏地区 → 前提成立 → 获得屏障
            game.ZoneManager.MoveToArea(c, dusk, 1);
            EffectEngine.Instance.ReevaluatePrereqs(1);
            Assert.IsTrue(c.HasKeyword("屏障"), "在**黄昏地区**获得屏障");

            // 移回普通地区 → 前提丧失 → 屏障消失
            game.ZoneManager.MoveToArea(c, city, 1);
            EffectEngine.Instance.ReevaluatePrereqs(1);
            Assert.IsFalse(c.HasKeyword("屏障"), "离开黄昏地区后屏障消失（前提随地区变动重算）");
        }

        // ==================== ④ 目标筛选（LC008 的两个排除）====================

        /// <summary>
        /// LC008 的「非人类且非天使」：人类不行、天使不行、两者都不是才行。
        /// ★负例：只写一个 `!子类别:人类` 时，"天使"那条会红。
        /// </summary>
        [Scenario("SCN-LC008-ADMISSION-CD23B9FF05") ]
        public void TestLC008_目标筛选_人类与天使都排除()
        {
            var game = NewGame();
            string area = FirstArea(game);

            var human = OnField(game, Probe("T_f_human", CardCategory.Character, 1, 2, "人类"), 1, area);
            var angel = OnField(game, Probe("T_f_angel", CardCategory.Character, 1, 2, "天使"), 1, area);
            var beast = OnField(game, Probe("T_f_beast", CardCategory.Character, 1, 2, "野兽"), 1, area);
            var none = OnField(game, Probe("T_f_none", CardCategory.Character, 1, 2), 1, area);

            var spec = Find(Load("LC008_pochu"), "LC008_2_DestroyNonHumanNonAngel").Target;
            const string filter = "!子类别:人类;!子类别:天使";

            Assert.IsFalse(DeckSearchFilter.Matches(filter, human), "**人类**不是合法目标");
            Assert.IsFalse(DeckSearchFilter.Matches(filter, angel),
                "**天使**也不是合法目标（★只排除人类时这里会红）");
            Assert.IsTrue(DeckSearchFilter.Matches(filter, beast), "野兽合法");
            Assert.IsTrue(DeckSearchFilter.Matches(filter, none), "无子类别也合法（两个排除都不命中）");
            Assert.AreEqual("!子类别:人类;!子类别:天使", spec.Filter, "与结构断言互证");
        }
    }
}
