using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【XQ 卡效果·批 H2】持续光环（2026-11-02）。
    /// 原语＝P3·E 的光环筛选（`IsAura` + `AuraFilterKeyword` + `ContinuousGrants`），**零新原语**。
    ///
    /// 本批要钉住三件事（都是"看着配置对了、其实没生效"的高发区）：
    ///  ① 筛选按**关键词**（声望）而不是组织/领域；
    ///  ② 敌我边界——只给**本方**（光环范围＝来源控制者的争夺区）；
    ///  ③ **自身那一份由光环的自我授予路径给出**（`IsAura` 语义 = 先授予自己、再授予区域内其他合格者），
    ///    不需要也不允许再写一条自授予效果（那会变成双份 +1 防御）。
    /// </summary>
    public class XQCardBatchH2Tests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/XQ/";

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261110 };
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

        /// <summary>造探针角色；`renown=true` 时给它挂【声望】词条（走 `KeywordEffects.RenownKeyword()`，
        /// 进场由 `RegisterPersistent` 自授予，故 `HasKeyword("声望")` 为真）。</summary>
        private static PlayerCardData Probe(string uid, string name, bool renown, int defense = 2)
        {
            var t = new PlayerCardData
            {
                UID = uid, CardName = name, Cost = 1,
                CategoryFlag = CardCategory.Character, Defense = defense,
            };
            t.SubCategories.Add("人类");
            t._effectsInjected = true;
            if (renown)
            {
                var kw = KeywordEffects.RenownKeyword();
                kw.EffectId = uid + "_0_Renown";
                t.EffectDataList.Add(kw);
            }
            return t;
        }

        private static CardInstance OnField(GameInitializer game, PlayerCardData tpl, int pid, string area)
        {
            var c = game.CardManager.CreateCardInstance(tpl, pid);
            game.ZoneManager.MoveToArea(c, area, pid);
            return c;
        }

        private static CardInstance OnField(GameInitializer game, string uid, int pid, string area)
            => OnField(game, Load(uid), pid, area);

        private static string Area(GameInitializer game, int index)
            => game.AreaManager.GetOrderedAreaUids()[index];

        // ==================== ① 结构 ====================

        /// <summary>结构：三条前缀齐备 + 光环按关键词筛选 + 两条授予（防御+1 / 屏障）。</summary>
        public void TestXQ031_结构_声望光环授予防御与屏障()
        {
            var tmpl = Load("XQ031_molandazhujiao");

            Assert.IsTrue(tmpl.HasInherentKeyword("领袖"), "卡文前缀『领袖』必须显式装载");
            Assert.IsTrue(tmpl.HasInherentKeyword("公开"), "卡文前缀『公开』必须显式装载");
            Assert.IsTrue(tmpl.HasInherentKeyword("声望"), "卡文前缀『声望』必须显式装载（`RenownKeyword`）");

            var aura = Find(tmpl, "XQ031_1_AuraDefenseAndBarrierToRenown");
            Assert.IsNotNull(aura, "应有『持续：所有本方声望角色获得 +1 防御力和屏障』");
            Assert.AreEqual(EffectTiming.Continuous, aura.Timing, "持续效果");
            Assert.IsTrue(aura.IsAura, "『所有本方…角色获得』⇒ 光环（IsAura）");
            Assert.AreEqual("声望", aura.AuraFilterKeyword, "筛选维度是**关键词**（声望），不是组织/领域");
            Assert.IsTrue(string.IsNullOrEmpty(aura.AuraFilterOrganization), "按关键词筛，不该同时按组织筛");
            Assert.IsFalse(aura.AuraLocalZoneOnly, "卡文没写『本地区』⇒ 不限地区");

            Assert.AreEqual(2, aura.ContinuousGrants.Count, "两条授予：防御 +1、屏障");
            bool hasDef = false, hasBarrier = false;
            foreach (var g in aura.ContinuousGrants)
            {
                if (g.Kind == "Attribute" && g.Value == "防御" && g.Amount == 1) hasDef = true;
                if (g.Kind == "Keyword" && g.Value == "屏障") hasBarrier = true;
            }
            Assert.IsTrue(hasDef, "属性通道写『防御』（不是『防御力』——账本键是『防御』）");
            Assert.IsTrue(hasBarrier, "屏障走 Keyword 通道（与 KeywordEffects.Barrier 同一账本）");
        }

        // ==================== ② 行为：本方声望角色加成 ====================

        /// <summary>行为：本方【声望】角色 +1 防御且获得屏障；本方**非声望**角色不受影响。</summary>
        [Scenario("SCN-XQ031-1-GRANT")]
        [Scenario("SCN-XQ031-1-OTHER-BARRIER-KEPT")]
        [Scenario("SCN-XQ031-ADMISSION-18A60B65E0")]
        public void TestXQ031_本方声望角色获得加成而非声望角色不受影响()
        {
            var game = NewGame();
            var a0 = Area(game, 0);

            var renownAlly = OnField(game, Probe("T_xqh2_031_r", "探针_本方声望", renown: true), 1, a0);
            var plainAlly = OnField(game, Probe("T_xqh2_031_p", "探针_本方凡俗", renown: false), 1, a0);

            int renownDefBefore = renownAlly.CurrentDefense;
            int plainDefBefore = plainAlly.CurrentDefense;

            OnField(game, "XQ031_molandazhujiao", 1, a0);

            Assert.IsTrue(renownAlly.HasKeyword("声望"), "前置：该角色确实具【声望】");
            Assert.IsFalse(plainAlly.HasKeyword("声望"), "前置：另一张确实不具【声望】");

            Assert.AreEqual(renownDefBefore + 1, renownAlly.CurrentDefense, "本方声望角色 +1 防御力");
            Assert.IsTrue(renownAlly.HasKeyword("屏障"), "本方声望角色获得屏障");
            Assert.AreEqual(plainDefBefore, plainAlly.CurrentDefense, "**非声望**角色防御不变");
            Assert.IsFalse(plainAlly.HasKeyword("屏障"), "**非声望**角色不获得屏障");
        }

        /// <summary>行为：**敌方**声望角色不受本方光环影响（范围＝来源控制者的争夺区）。</summary>
        [Scenario("SCN-XQ031-ADMISSION-3611367FAE")]
        public void TestXQ031_敌方声望角色不受影响()
        {
            var game = NewGame();
            var a0 = Area(game, 0);

            var enemyRenown = OnField(game, Probe("T_xqh2_031_e", "探针_敌方声望", renown: true), 2, a0);
            int before = enemyRenown.CurrentDefense;

            OnField(game, "XQ031_molandazhujiao", 1, a0);

            Assert.AreEqual(before, enemyRenown.CurrentDefense, "敌方声望角色不加防御");
            Assert.IsFalse(enemyRenown.HasKeyword("屏障"), "敌方声望角色不获得屏障");
        }

        /// <summary>
        /// 行为：**莫兰大主教自己也享受这一份**（它有【声望】）。
        /// 依赖 `IsAura` 的"先对自己授予、再对区域内其他合格者授予"语义——
        /// 若有人为了"包含自身"再加一条自授予效果，这里的 +1 会变成 +2，本用例即红。
        /// </summary>
        [Scenario("SCN-XQ031-ADMISSION-51059E2344")]
        public void TestXQ031_自身也获得且只加一份()
        {
            var game = NewGame();
            var a0 = Area(game, 0);

            var bishop = OnField(game, "XQ031_molandazhujiao", 1, a0);

            Assert.IsTrue(bishop.HasKeyword("声望"), "前置：莫兰大主教自己具【声望】");
            Assert.AreEqual(3, bishop.CurrentDefense,
                "模板防御 2 + 光环自身那一份 1 = 3（**只加一份**；若有人补写自授予效果会变成 4）");
            Assert.IsTrue(bishop.HasKeyword("屏障"), "自己也获得屏障");
        }
    }
}
