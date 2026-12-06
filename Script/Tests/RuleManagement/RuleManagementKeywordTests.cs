using System.Collections.Generic;
using System.Linq;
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
    /// 【S04】"当前是否具有某关键词"的共同查询：`CardInstance.HasActiveKeyword`。
    ///
    /// <para>修的是 J04／Q06：光环筛选（`EffectEngine.IsAuraTargetEligible`）原先手拼
    /// `HasKeyword ∪ 模板.HasInherentKeyword`，**绕过压制层** ⇒ 被"失去灵体／失去声望"压制后
    /// 仍吃 JC105 的白星、XQ031 的防御与屏障。印刷查询（`HasKeyword`／`HasInherentKeyword`）是
    /// 另一件事，检索与构筑判定继续用它，**不**并入当前查询。</para>
    ///
    /// <para>纪律：本套件用**真实卡**（JC105／JC081／XQ031）接线；关键词得失用生产路径的
    /// 同一组状态操作（`Revoke` ＋ `SuppressKeyword`）后再走公开的 `ReevaluateAuras`，
    /// 因为动作级 `ExecuteActions` 是私有实现，测试不该为它开洞。凡是"没走真实路径"的地方都在用例注释里写明。</para>
    /// </summary>
    public class RuleManagementKeywordTests : TestRunner
    {
        private const string JcDir = "res://Cards/Data/PlayerCards/JC/";
        private const string XqDir = "res://Cards/Data/PlayerCards/XQ/";

        // ==================== 夹具 ====================

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261114 };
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

        /// <summary>合成探针（不落盘、不改真实资源）。</summary>
        private static PlayerCardData Probe(string uid, CardCategory cat = CardCategory.Character,
            params string[] subs)
        {
            var t = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = 0, CategoryFlag = cat, Defense = 3,
            };
            foreach (var s in subs) t.SubCategories.Add(s);
            t._effectsInjected = true;
            return t;
        }

        private static CardInstance OnField(GameInitializer game, PlayerCardData tpl, int pid, string area)
        {
            var c = game.CardManager.CreateCardInstance(tpl, pid);
            game.ZoneManager.MoveToArea(c, area, pid);
            return c;
        }

        private static string Area(GameInitializer game, int index)
            => game.AreaManager.GetOrderedAreaUids()[index];

        /// <summary>光环重算是公开入口（`ReevaluateAuras`），生产由移动／授予钩子驱动。
        /// 图标改写（XQ043）由另一个公开入口 `ReapplyPersistentIconRewrites` 驱动，同样一并刷新。</summary>
        private static void Recompute(GameInitializer game)
        {
            game.EffectEngine.ReevaluateAuras(1);
            game.EffectEngine.ReevaluateAuras(2);
            game.EffectEngine.ReapplyPersistentIconRewrites();
        }

        /// <summary>
        /// 生产路径的"失去关键词"＝`Revoke("Keyword")` ＋ `SuppressKeyword(true)`
        /// （见 `EffectEngine` 的 `Gain` 负向分支）；"重新获得"＝`SuppressKeyword(false)` ＋ `Grant`。
        /// 这里复现同一组状态操作，再触发公开重算。
        /// </summary>
        private static void LoseKeyword(GameInitializer game, CardInstance c, string kw)
        {
            c.Revoke("Keyword", kw, 1);
            c.SuppressKeyword(kw, true);
            Recompute(game);
        }

        private static void RegainKeyword(GameInitializer game, CardInstance c, string kw)
        {
            c.SuppressKeyword(kw, false);
            c.Grant("Keyword", kw, 1);
            Recompute(game);
        }

        // ==================== ① JC105：光环只认"当前"灵体 ====================

        /// <summary>
        /// 印刷固有【灵体】的角色被生产路径压制后，JC105 的白星必须撤回；解除后恢复且**只一份**。
        /// 旧实现（`HasKeyword ∪ 模板固有`）在压制后仍然通过 ⇒ 白星不撤（用户反馈 J04）。
        /// </summary>
        [Scenario("SCN-CONTRACT-KEYWORD-SUPPRESSED")]
        [Scenario("SCN-JC105-A-SUPPRESSED-REVOKED")]
        [Scenario("SCN-JC105-A-RESTORED-ONCE")]
        [Scenario("SCN-JC105-KW-SUPPRESSED")]
        public void TestJC105_失去灵体后光环撤回_恢复后只一份()
        {
            var game = NewGame();
            var a0 = Area(game, 0);
            OnField(game, Load(JcDir, "JC105_emenglingzhu"), 1, a0);
            var spirit = OnField(game, Load(JcDir, "JC081_yaluoer"), 1, a0);   // 印刷【灵体】
            Recompute(game);

            Assert.IsTrue(spirit.HasKeyword("灵体"), "前置：JC081 的灵体来自印刷/固有（`HasKeyword` 为真）");
            Assert.IsTrue(spirit.HasIcon("白星"), "对照：当前具有灵体 ⇒ 光环授白星");

            LoseKeyword(game, spirit, "灵体");
            Assert.IsFalse(spirit.HasActiveKeyword("灵体"), "压制后当前不再具有灵体");
            // `HasKeyword` 是**运行期授予账本**（`Revoke` 会把它清掉），不是印刷查询；
            // 卡面固有必须读 `PlayerTemplate.HasInherentKeyword`——这里也顺带锁住这个区分，
            // 免得下一个人又把 `HasKeyword` 当"印刷为真"用。
            Assert.IsFalse(spirit.HasKeyword("灵体"), "运行期账本已被 Revoke 清空（`HasKeyword` 不是印刷查询）");
            Assert.IsTrue((spirit.PlayerTemplate as PlayerCardData)?.HasInherentKeyword("灵体") ?? false,
                "印刷查询（模板固有）不受当前压制影响");
            Assert.IsFalse(spirit.HasIcon("白星"),
                "失去灵体后必须撤回白星（旧实现绕过压制层，这里会失败）");

            RegainKeyword(game, spirit, "灵体");
            Assert.IsTrue(spirit.HasActiveKeyword("灵体"), "恢复后当前重新具有灵体");
            Assert.IsTrue(spirit.HasIcon("白星"), "恢复后白星应重新授予");
        }

        /// <summary>运行期授予的灵体同样计入当前查询（JC106 类效果），与印刷固有同一口径。</summary>
        [Scenario("SCN-JC105-A-GRANT")]
        [Scenario("SCN-JC105-KW-PRESENT")]
        public void TestJC105_运行期授予灵体也算当前关键词()
        {
            var game = NewGame();
            var a0 = Area(game, 0);
            OnField(game, Load(JcDir, "JC105_emenglingzhu"), 1, a0);
            var plain = OnField(game, Probe("T_s04_plain"), 1, a0);
            Recompute(game);

            Assert.IsFalse(plain.HasIcon("白星"), "前置：非灵体不上白星");
            RegainKeyword(game, plain, "灵体");
            Assert.IsTrue(plain.HasIcon("白星"), "运行期获得【灵体】后应吃到光环");
        }

        // ==================== ② XQ031：声望光环同解 ====================

        /// <summary>
        /// XQ031 的光环按【声望】筛选（本方角色 +1 防御、获得屏障）。失去声望后必须撤回，
        /// 恢复后只加一份（+1，不是 +2）。
        ///
        /// 受害者必须是**印刷**声望的角色：生产"失去关键词"＝`Revoke` ＋ `SuppressKeyword`，
        /// `Revoke` 已经把运行期账本清掉 ⇒ 只有"卡面固有"那一支才分得出两套判据。
        /// 这里用 XQ048 街头演说家（前缀「公开」「声望」，印刷防御 1）。
        /// </summary>
        [Scenario("SCN-XQ031-1-SUPPRESSED-REVOKED")]
        [Scenario("SCN-XQ031-KW-RENOWN")]
        public void TestXQ031_失去声望后加成撤回_恢复后只一份()
        {
            var game = NewGame();
            var a0 = Area(game, 0);
            var holder = OnField(game, Load(XqDir, "XQ048_jietouyanshuojia"), 1, a0);
            Recompute(game);
            int baseDef = holder.CurrentDefense;
            Assert.IsTrue(holder.HasActiveKeyword("声望"), "前置：XQ048 印刷【声望】");
            Assert.IsTrue(holder.HasKeyword("声望"), "前置：进场注册后运行期账本里也有【声望】");

            OnField(game, Load(XqDir, "XQ031_molandazhujiao"), 1, a0);
            Recompute(game);
            Assert.AreEqual(baseDef + 1, holder.CurrentDefense,
                "具有声望 ⇒ 光环 +1 防御（基础 " + baseDef + " ⇒ " + (baseDef + 1) + "）");

            LoseKeyword(game, holder, "声望");
            Assert.IsFalse(holder.HasActiveKeyword("声望"), "压制后当前不再具有声望");
            Assert.IsTrue((holder.PlayerTemplate as PlayerCardData)?.HasInherentKeyword("声望") ?? false,
                "印刷查询仍为真（这正是旧实现绕过压制层的原因）");
            Assert.AreEqual(baseDef, holder.CurrentDefense,
                "失去声望后防御加成立即撤回（旧实现读卡面固有，这里会是 base+1）");

            RegainKeyword(game, holder, "声望");
            Assert.AreEqual(baseDef + 1, holder.CurrentDefense, "恢复后只加一份（+1，不是 +2）");
        }

        // ==================== ③ 同名子类别 / 其它来源的图标不受影响 ====================

        /// <summary>
        /// "子类别叫灵体"不等于"具有灵体关键词"：光环筛选必须走关键词，不能按子类别命中。
        /// </summary>
        [Scenario("SCN-XQ031-KW-SUBCATEGORY-NOT-KEYWORD")]
        public void Test关键词_同名子类别不等于关键词()
        {
            var game = NewGame();
            var a0 = Area(game, 0);
            OnField(game, Load(JcDir, "JC105_emenglingzhu"), 1, a0);
            var fake = OnField(game, Probe("T_s04_subcat", CardCategory.Character, "灵体"), 1, a0);
            Recompute(game);

            Assert.IsTrue(fake.HasSubCategory("灵体"), "前置：子类别是「灵体」");
            Assert.IsFalse(fake.HasActiveKeyword("灵体"), "子类别不提供关键词");
            Assert.IsFalse(fake.HasIcon("白星"), "仅同名子类别不得吃到灵体光环");
        }

        /// <summary>
        /// 失去一个关键词**不得**连带撤掉别的来源给的屏障/图标（压制是按关键词精确生效的）。
        /// </summary>
        public void Test关键词_失去灵体不影响其他来源的屏障与图标()
        {
            var game = NewGame();
            var a0 = Area(game, 0);
            OnField(game, Load(JcDir, "JC105_emenglingzhu"), 1, a0);
            var spirit = OnField(game, Load(JcDir, "JC081_yaluoer"), 1, a0);
            spirit.Grant("Keyword", "屏障", 1);
            spirit.Grant("Icon", "黑星", 1);
            Recompute(game);

            LoseKeyword(game, spirit, "灵体");

            Assert.IsTrue(spirit.HasActiveKeyword("屏障"), "屏障来自其它来源，不应随灵体一起失效");
            Assert.IsTrue(spirit.HasIcon("黑星"), "黑星图标来自其它来源，不应随灵体一起失效");
            Assert.IsFalse(spirit.HasIcon("白星"), "只有灵体光环授予的白星被撤回");
        }

        // ==================== ④ 印刷/检索查询保持独立 ====================

        /// <summary>
        /// 牌库检索按**印刷**关键词命中：压制（当前状态）不应改变检索结果，
        /// 否则"从牌库找一张灵体角色"会因为场上一张卡被压制而搜不到。
        /// </summary>
        public void Test关键词_牌库印刷检索不受当前压制影响()
        {
            var game = NewGame();
            var a0 = Area(game, 0);
            var spirit = OnField(game, Load(JcDir, "JC081_yaluoer"), 1, a0);
            var tmpl = spirit.PlayerTemplate as PlayerCardData;
            Assert.IsNotNull(tmpl, "前置：应有模板");

            Assert.IsTrue(tmpl.HasInherentKeyword("灵体"), "模板固有灵体（印刷查询）为真");
            // 检索语法是 `关键字:`（见 `DeckSearchFilter` 字段表与 JC109/JZ064）；
            // 判定＝运行期授予 ∪ 模板固有，**不看**压制层 ⇒ 检索结果不随场上状态漂移。
            Assert.IsTrue(DeckSearchFilter.Matches("关键字:灵体", spirit), "印刷关键词检索应命中");

            LoseKeyword(game, spirit, "灵体");
            Assert.IsFalse(spirit.HasActiveKeyword("灵体"), "当前已失去灵体");
            Assert.IsTrue(tmpl.HasInherentKeyword("灵体"), "印刷查询不受当前状态影响");
            Assert.IsTrue(DeckSearchFilter.Matches("关键字:灵体", spirit),
                "检索仍按印刷关键词命中（不得跟着当前压制一起失效）");
        }

        // ==================== ⑤ 绕行扫描门禁 ====================

        /// <summary>
        /// 光环统一从 HasCurrentKeyword 查询。公开走包含秘社条件的公开判定，
        /// 其他关键词沿用 HasActiveKeyword 的压制、运行期授予和无条件印刷判定。
        /// </summary>
        [Scenario("SCN-XQ043-A-CURRENT-KEYWORD-ONLY")]
        public void Test关键词_光环筛选不得绕过当前查询()
        {
            string path = ProjectSettings.GlobalizePath("res://Script/Manager/EffectEngine.cs");
            string src = System.IO.File.ReadAllText(path);

            int fn = src.IndexOf("private bool IsAuraTargetEligible(", System.StringComparison.Ordinal);
            Assert.IsTrue(fn > 0, "找不到 IsAuraTargetEligible（扫描目标变了就要更新本用例）");
            int end = src.IndexOf("\n        }", fn, System.StringComparison.Ordinal);
            Assert.IsTrue(end > fn, "找不到函数结尾");
            string body = src.Substring(fn, end - fn);

            Assert.IsTrue(body.Contains("t.HasCurrentKeyword(auraEffect.AuraFilterKeyword)"),
                "光环筛选必须走 HasCurrentKeyword（含秘社条件的公开和通用关键词查询）");
            Assert.IsFalse(body.Contains("HasActiveKeyword("),
                "光环筛选直接走通用查询会漏掉条件公开");
            Assert.IsFalse(body.Contains("HasInherentKeyword("),
                "光环筛选里不得再手拼模板固有（绕过压制层 = J04/Q06）");
            Assert.IsFalse(body.Contains("AuraFilterKeyword) &&"),
                "光环筛选不得保留第二套关键词判据");

            // 注：XQ043 的 `MatchesIconRewriteVictim`（`CharactersInAttachedAreaWithKeyword`）**本批不改**，
            // 也就不设门禁——S04 核过：生产失去关键词＝Revoke+Suppress（账本已清），两读法在现卡池等价；
            // 它属已测原语，改判定条件要先报批。理由见该方法上的注释。

            // 反向：`HasActiveKeyword` 自身必须仍包含压制层与印刷固有两条来源（否则统一入口也是假的）
            // 【NP42·2026-11-16】"印刷固有"这条来源必须是**无条件**版本：
            // 旧写法回落 `HasInherentKeyword` 时不看 `PrereqSpec`，把「【隐秘】领袖」这类带前提的词条
            // 当成"印在卡面上的词条"⇒ 没标志也照样报真（20 张卡 / 37 个消费点全中）。
            // 契约按**语义**写（要求形态＋禁止形态），不再逐字锁旧方法名：把这里改回
            // `HasInherentKeyword(` 会让下面第二条断言变红；把新方法改成直接代理旧方法
            // 则由 `Np42PrereqKeywordTests` 的正例变红（两层守门，缺一不可）。
            string ci = System.IO.File.ReadAllText(
                ProjectSettings.GlobalizePath("res://Script/Game/Entities/CardInstance.cs"));
            int current = ci.IndexOf("public bool HasCurrentKeyword(", System.StringComparison.Ordinal);
            Assert.IsTrue(current > 0, "找不到 HasCurrentKeyword");
            int currentEnd = ci.IndexOf("\n        }", current, System.StringComparison.Ordinal);
            Assert.IsTrue(currentEnd > current, "找不到当前关键词查询结尾");
            string currentBody = ci.Substring(current, currentEnd - current);
            Assert.IsTrue(currentBody.Contains("return HasPublicKeyword;") && currentBody.Contains("return HasActiveKeyword(kw);"),
                "当前查询必须同时覆盖条件公开和通用关键词");
            int hk = ci.IndexOf("public bool HasActiveKeyword(", System.StringComparison.Ordinal);
            Assert.IsTrue(hk > 0, "找不到 HasActiveKeyword");
            string hkBody = ci.Substring(hk, 400);
            Assert.IsTrue(hkBody.Contains("IsKeywordSuppressed("), "当前查询必须查压制层");
            Assert.IsTrue(hkBody.Contains("HasKeyword("), "当前查询必须包含运行期授予");
            Assert.IsTrue(hkBody.Contains("HasUnconditionalInherentKeyword("),
                "当前查询必须包含「无条件印刷固有」（带前提的词条只能由运行期账本提供，NP42）");
            Assert.IsFalse(hkBody.Contains("HasInherentKeyword("),
                "当前查询不得回落 HasInherentKeyword（它不看 PrereqSpec ⇒ 带前提的词条会绕过前提）");
        }
    }
}
