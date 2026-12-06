using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【NP42·2026-11-16】**带前提的关键词在读取侧被当成"无前提"**（既有全局缺陷）。
    ///
    /// 缺陷链：`CardInstance.HasActiveKeyword` ＝ 压制 ∪ **运行期账本** ∪ **模板回退**；
    /// 模板回退原本调 `PlayerCardData.HasInherentKeyword`，它**只看 `ContinuousGrants`、不看 `PrereqSpec`**
    /// ⇒「【隐秘】领袖」「【隐秘】灵体」「【暴露】声望」「【隐秘】传闻」这类"有标志才成立"的词条，
    /// 在秘社没有标志时**照样报真**，于是 37 个走 `HasActiveKeyword` 的规则点（撤回／灵体／屏障／机动／
    /// 领袖／声望…）全部无视前提。写侧（`ReevaluatePrereqs`）本来就是对的：前提成立才授予、消失就撤销，
    /// **所以带前提的授予只该由运行期账本提供**。
    ///
    /// 修复：模板回退改走 `PlayerCardData.HasUnconditionalInherentKeyword`——带 `PrereqSpec` 门控
    /// （`Kind != None` ∨ `ScaleExpr` ∨ `MirrorSealedIcons`，与 `EffectEngine.HasPrereqSpec` 同口径）的授予
    /// 在模板层**不算印刷词条**；无前提的真印刷词条行为逐字不变（不会误杀）。
    ///
    /// 反向验证（已实测）：把 `HasActiveKeyword` 的回退改回 `HasInherentKeyword` ⇒
    /// 用例 ①②③ 全红（有标志/无标志不再有区别）；把新方法改成直接代理 `HasInherentKeyword` ⇒ 同样全红。
    /// </summary>
    public class Np42PrereqKeywordTests : TestRunner
    {
        private const string CqDir = "res://Cards/Data/PlayerCards/CQ/";
        private const string WmDir = "res://Cards/Data/PlayerCards/WM/";
        private const string JzDir = "res://Cards/Data/PlayerCards/JZ/";
        private const string XgDir = "res://Cards/Data/PlayerCards/XG/";

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261116 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(2);
            return game;
        }

        private static PlayerCardData Load(string dir, string name)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(dir + name + ".tres");
            if (tmpl != null) CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        /// <summary>把一张真实模板的卡放进地区并注册持续效果（进场路径）。</summary>
        private static CardInstance OnField(GameInitializer game, PlayerCardData tmpl, int playerId = 1)
        {
            var card = game.CardManager.CreateCardInstance(tmpl, playerId);
            game.ZoneManager.MoveToArea(card, game.AreaManager.GetOrderedAreaUids()[0], playerId);
            EffectEngine.Instance.RegisterPersistent(card);
            return card;
        }

        // ==================== ① 真实卡·前提不成立（旧行为会假真） ====================

        /// <summary>
        /// CQ001 导灵员裴恩熙「持续：若你操控人工智能角色，导灵员裴恩熙获得屏障」——
        /// 场上没有人工智能角色时，`HasActiveKeyword("屏障")` **必须**为 false。
        /// 旧实现（模板回退不看 `PrereqSpec`）在这里恒真 ⇒ 屏障白送。
        /// </summary>
        public void TestNp42_前提不成立时屏障不生效()
        {
            var game = NewGame();
            var src = OnField(game, Load(CqDir, "CQ001_daolingyuanpeienxi"));

            Assert.IsFalse(src.HasActiveKeyword("屏障"),
                "没操控人工智能角色 ⇒ 屏障不成立（模板回退不得绕过 PrereqSpec）");
            Assert.IsFalse(src.HasActiveKeyword("机动"),
                "没操控机械/魔像角色 ⇒ 机动不成立");
        }

        /// <summary>补一个本方人工智能角色 ⇒ 前提成立、屏障经运行期账本生效；离场 ⇒ 立刻撤销。</summary>
        public void TestNp42_前提成立后屏障生效并可撤销()
        {
            var game = NewGame();
            var src = OnField(game, Load(CqDir, "CQ001_daolingyuanpeienxi"));

            var androidTmpl = new PlayerCardData
            {
                UID = "np42_android",
                CardName = "探针_人工智能",
                Cost = 0,
                CategoryFlag = CardCategory.Character,
                Defense = 1,
                SubCategories = new Array<string> { "人工智能" },
                Colors = new Array<CardColor> { CardColor.Brown },
            };
            androidTmpl._effectsInjected = true;   // 阻止 EnsureEffects 注入
            var android = game.CardManager.CreateCardInstance(androidTmpl, 1);
            game.ZoneManager.MoveToArea(android, game.AreaManager.GetOrderedAreaUids()[1], 1);
            EffectEngine.Instance.ReevaluatePrereqs(1);

            Assert.IsTrue(src.HasActiveKeyword("屏障"), "操控人工智能角色 ⇒ 屏障成立（运行期账本提供）");

            game.ZoneManager.MoveToGraveyard(android, 1);
            EffectEngine.Instance.ReevaluatePrereqs(1);
            Assert.IsFalse(src.HasActiveKeyword("屏障"), "人工智能角色离场 ⇒ 屏障立刻撤销");
        }

        // ==================== ② 反例：无前提的印刷词条不得被误杀 ====================

        /// <summary>
        /// CQ006 麦布女王的「领袖」是**无前提**的印刷词条 ⇒ 恒为真。
        /// 这条与①互为反例：若新方法把所有关键词都跳过（而非只跳过带前提的），本用例变成红。
        /// </summary>
        public void TestNp42_无前提印刷词条恒成立()
        {
            var game = NewGame();
            var src = OnField(game, Load(CqDir, "CQ006_maibunvwang"));

            Assert.IsTrue(src.HasActiveKeyword("领袖"), "无前提印刷词条 ⇒ 恒成立（不能被 NP42 误杀）");
        }

        // ==================== ③ 真实卡·【隐秘】传闻随标志增减 ====================

        /// <summary>
        /// WM006「【隐秘】传闻」：秘社无标志 ⇒ 不成立；放 1 个【隐秘】⇒ 成立；移除 ⇒ 又不成立。
        /// 这是"读侧三态"的完整往返，单独验一段都可能是缓存碰巧对上。
        /// </summary>
        public void TestNp42_隐秘传闻随标志三态往返()
        {
            var game = NewGame();
            var src = OnField(game, Load(WmDir, "WM006_alansituomanv30"));

            Assert.IsFalse(src.HasActiveKeyword(FamousKeywordRule.Keyword),
                "秘社无【隐秘】⇒ 传闻不成立");

            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 1);
            Assert.IsTrue(src.HasActiveKeyword(FamousKeywordRule.Keyword),
                "秘社有【隐秘】⇒ 传闻成立（经 ReevaluatePrereqs 自动授予）");

            CouncilMarks.Remove(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 1);
            Assert.IsFalse(src.HasActiveKeyword(FamousKeywordRule.Keyword),
                "标志移除 ⇒ 传闻立刻失去");
        }

        // ==================== ④ 检索/筛选侧（场下卡无账本） ====================

        /// <summary>
        /// 与 ①~③ 同一个坑的**另一个消费侧**：`DeckSearchFilter` 的 `关键字:` 分支。
        ///
        /// 牌库/手牌/墓地里的卡从未进场 ⇒ `_grantedKeywords` 为空（`CardInstance.HasKeyword` 纯读账本）
        /// ⇒ 只能回落到模板判据。旧实现回落 `HasInherentKeyword`（不看 `PrereqSpec`）⇒
        /// **全库 59 条"带前提才具有"的授予在检索/筛选侧被当成恒有**：
        ///  · XG021①「关键字:声望;类别:角色」能把 JZ032 直接从牌库取进场（它所在地区根本没毁灭）；
        ///  · XG018 的 `EventCardFilter = "类别:角色;关键字:声望"` 同款 ⇒ 没声望的角色死亡也误触发；
        ///  · JC109「关键字:灵体」/ JZ064 的 `EventCardFilter = "关键字:灵体"` 同款。
        ///
        /// 本用例给**同一张 JZ032** 两个状态，证明改的是"前提"而不是把声望整个禁掉：
        ///  · 牌库里（无账本）⇒ 不命中；
        ///  · 已毁灭地区的场上（账本已授予）⇒ 命中。
        /// 再用「灵体」做同字段的两头对照（无前提 JZ058 命中 / 带前提 XG011 不命中）——
        /// 若有人把整个分支改成恒 false，这条立刻红。
        /// </summary>
        public void TestNp42_牌库检索不认带前提的词条()
        {
            var game = NewGame();
            string area = game.AreaManager.GetOrderedAreaUids()[0];

            // —— 声望：带前提（所在地区已毁灭才成立） ——
            var jz032Tmpl = Load(JzDir, "JZ032_diankuangdexianzhi");
            var inDeck = game.CardManager.CreateCardInstance(jz032Tmpl, 1);   // 默认在牌库
            Assert.AreEqual(CardZone.Deck, inDeck.CurrentZone, "前置：这张实例在牌库");
            Assert.IsFalse(DeckSearchFilter.Matches("关键字:声望", inDeck),
                "★牌库里的 JZ032 没有【声望】：它的声望以『所在地区已毁灭』为前提"
                + "（旧实现从模板回退 ⇒ 检索侧恒真 ⇒ XG021 能把它直接取进场）");

            var onField = game.CardManager.CreateCardInstance(jz032Tmpl, 1);
            game.ZoneManager.MoveToArea(onField, area, 1);
            EffectEngine.Instance.RegisterPersistent(onField);
            Assert.IsFalse(DeckSearchFilter.Matches("关键字:声望", onField),
                "前置：地区未毁灭 ⇒ 场上的它也没有声望");

            game.AreaManager.AddDestroyMark(area);
            EffectEngine.Instance.ReevaluatePrereqs(1);
            Assert.IsTrue(DeckSearchFilter.Matches("关键字:声望", onField),
                "★同一张卡在已毁灭地区 ⇒ 账本已授予声望 ⇒ 命中（证明改动只砍前提、没砍词条本身）");

            // —— 灵体：同字段两头对照 ——
            var spiritNoPrereq = game.CardManager.CreateCardInstance(Load(JzDir, "JZ058_emengcanxiang"), 1);
            Assert.IsTrue(DeckSearchFilter.Matches("关键字:灵体", spiritNoPrereq),
                "★无前提的印刷【灵体】仍必须命中（否则整个分支被改坏）");

            var spiritWithPrereq = game.CardManager.CreateCardInstance(Load(XgDir, "XG011_yinhunshushi"), 1);
            Assert.IsFalse(DeckSearchFilter.Matches("关键字:灵体", spiritWithPrereq),
                "★带前提（【隐秘】）的【灵体】在牌库里不得命中（JC109 封印 / JZ064 触发的误判源头）");
        }

        // ==================== ⑤ 死亡瞬间口径 ====================

        /// <summary>
        /// 带前提的关键词在**前提不成立**时死亡，`HadActiveKeywordAtDeath` 不得靠模板回退补回来
        /// （与实时口径一致：那一刻它本来就没有这个词条）。
        /// </summary>
        public void TestNp42_死亡瞬间不靠模板回退补词条()
        {
            var game = NewGame();
            var src = Load(CqDir, "CQ001_daolingyuanpeienxi");
            Assert.IsTrue(src.HasInherentKeyword("屏障"),
                "用例前提：模板层确实声明了屏障（否则本用例测不到任何东西）");
            var inst = game.CardManager.CreateCardInstance(src, 1);
            Assert.IsTrue(inst.PlayerTemplate.HasInherentKeyword("屏障"),
                "用例前提：实例的模板仍带着那条声明（不是空模板）");
            game.ZoneManager.MoveToArea(inst, game.AreaManager.GetOrderedAreaUids()[0], 1);
            EffectEngine.Instance.RegisterPersistent(inst);
            Assert.IsFalse(inst.HasKeyword("屏障"), "用例前提：前提不成立 ⇒ 运行期账本里没有屏障");

            inst.SnapshotKeywordFactsAtDeath();
            Assert.IsFalse(inst.HadActiveKeywordAtDeath("屏障"),
                "死亡瞬间没有人工智能角色 ⇒ 屏障在那一刻也不成立");
        }
    }
}
