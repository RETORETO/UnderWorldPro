using Godot;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【JZ 批 K·2026-11-11】**前缀行专项**：9 张卡的「[前缀] …」各行，全部走既有
    /// `KeywordEffects` 工厂 / 既有 `StaticKind` / 既有 `TargetRules`，**零新原语、零引擎改动**。
    ///
    /// 这批看起来"只是搬字"，但每一行都有唯一正确的组装方式，写错了不报错、只静默失效：
    ///  · 「领袖」「灵体」都要**授予 Keyword**（`LeaderRule` / `DamageRules.IsSpirit` 读的是授予，
    ///    不是卡面文本）——只写 `CardText` 等于没接线（JC022 就是这么踩的）；
    ///  · 「隐匿」「公开」「非资产」的 `Scope` 必须是 **`HandZone`**（门禁发生在手牌：能不能正面打出 / 能不能秘密派遣 /
    ///    能不能建立资产）；写成 `AreaZone` 时手牌期根本还没注册过，等于全程不生效；
    ///  · 「不能被装备结附」「不能移动」两条静止规则的**验收方式不同**：
    ///    前者是实例布尔标记（`Timing = Static` 就够，验 `EffectEngine.HasStaticFlag`）；
    ///    后者（`CannotMoveWhileUnattached`）的消费点读的是**模板印刷的 `StaticEffects`**
    ///    （`EffectEngine.HasPrintedStaticKind`，外加 `IsExertingEffects && AttachedTo == null`），
    ///    **不看 Timing、也不看实例 `StaticFlags`** ⇒ 只能**行为验**（真去移一次、断言没动），
    ///    拿 `HasStaticFlag` 去断它恒为假（本用例第一版就是这么假红的）；
    ///  · 「护卫1」授予的是 **`Attribute=护卫`**（`GuardAllocationRule` 读属性，不是关键词）；
    ///  · 「结附于本方秘社 / 结附于目标地区」不是效果行，是 `data.TargetRules`（卡级结附合法性）。
    /// </summary>
    public class JZCardBatchKTests : TestRunner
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

        private static CardInstance OnField(GameInitializer game, PlayerCardData tmpl, int pid, string area)
        {
            var c = game.CardManager.CreateCardInstance(tmpl, pid);
            game.ZoneManager.MoveToArea(c, area, pid);
            return c;
        }

        private static EffectData FindEffect(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        private static bool HasGrant(EffectData e, string kind, string value, int amount = -1)
        {
            if (e?.ContinuousGrants == null) return false;
            foreach (var g in e.ContinuousGrants)
            {
                if (g == null) continue;
                if (g.Kind != kind || g.Value != value) continue;
                if (amount >= 0 && g.Amount != amount) continue;
                return true;
            }
            return false;
        }

        // ==================== JZ016 领袖 ＋ 灵体 ====================

        /// <summary>
        /// JZ016 仙后泰坦尼亚 前缀「领袖 灵体」。
        /// 判别点：「灵体」**没有** `KeywordEffects` 工厂（不是通用词条），必须手写"持续关键字授予"；
        /// 只写 `CardText="灵体"` 时 `DamageRules.IsSpirit` 恒假、灵体静默不生效（JC022 踩过）。
        /// </summary>
        public void TestJZ016_领袖与灵体双词条()
        {
            var game = NewGame(areas: 2);
            var area = AreaAt(game, 0);
            var tmpl = Load("JZ016_xianhoutaitanniya");

            var leader = FindEffect(tmpl, "JZ016_1_Leader");
            Assert.IsNotNull(leader, "应有『领袖』");
            Assert.AreEqual(EffectTiming.Continuous, leader.Timing, "领袖＝持续关键字");
            Assert.IsTrue(HasGrant(leader, "Keyword", "领袖"), "领袖必须**授予 Keyword**（`LeaderRule` 读授予）");

            var spirit = FindEffect(tmpl, "JZ016_2_Spirit");
            Assert.IsNotNull(spirit, "应有『灵体』");
            Assert.IsTrue(HasGrant(spirit, "Keyword", "灵体"),
                "灵体必须授予 Keyword（`DamageRules.IsSpirit` 的判据；没有工厂，只能手写）");

            var card = OnField(game, tmpl, 1, area);
            Assert.IsTrue(card.HasKeyword("领袖"), "进场后应真的拿到【领袖】");
            Assert.IsTrue(card.HasKeyword("灵体"), "进场后应真的拿到【灵体】");

            // JZ016-3「准备步骤触发：在本地区生成一个仙灵斗士角色指示物」
            // 「准备步骤」在全卡库统一落在 `OnTurnStarted`（与 ZHJZ065-2 同约定）
            var prep = FindEffect(tmpl, "JZ016_3_PrepareCreateFairyWarrior");
            Assert.IsNotNull(prep, "应有『准备步骤触发：生成仙灵斗士』");
            Assert.AreEqual(EffectTiming.OnTurnStarted, prep.Timing,
                "「准备步骤」＝`OnTurnStarted`（`EffectTiming` 没有独立的准备步骤值）");
            Assert.IsFalse(prep.Forced, "卡文没写『强制/必须』⇒ 走可选窗口（不是强制触发）");
            Assert.AreEqual(ActionVerb.GenerateToken, prep.Actions[0].Verb, "生成指示物");
            Assert.AreEqual("TK006_xianlingdoushi", prep.Actions[0].Args[0], "指示物模板＝仙灵斗士 TK006");
            Assert.AreEqual("本地区", prep.Actions[0].Args[2], "落点＝本卡所在地区");
        }

        /// <summary>
        /// JZ016-2「持续：若你操控仙王奥伯龙，则仙后泰坦尼亚**失去领袖，获得屏障**」。
        ///
        /// 判别点（两处都容易写错且**不报错**）：
        ///  · 「失去领袖」不是 `Revoke` 一次性动作，而是 `DeniedKeyword` ＋ `KeywordDenialScope="自身"`
        ///    （持续禁止层）。消费点在 `CardInstance.IsKeywordSuppressed` ⇒ `ExternalKeywordDenial`
        ///    ⇒ `EffectEngine.IsKeywordDenied`，最终由 `LeaderRule` 读取；因此**必须用 `HasActiveKeyword` 断**
        ///    （`HasKeyword` 只看授予账本，被剥夺后仍是 true，用它断会恒绿）。
        ///  · 「获得屏障」走 `ContinuousGrants` ⇒ `HasKeyword`。
        /// 条件不满足时必须**原样回滚**（撤销授予 + 解除禁止），所以末尾再验一次恢复。
        /// </summary>
        [Scenario("SCN-JZ016-OBERON-DENY-LEADER")]
        public void TestJZ016_操控奥伯龙则失去领袖并获得屏障()
        {
            var game = NewGame(areas: 2);
            var area = AreaAt(game, 0);
            var queen = OnField(game, Load("JZ016_xianhoutaitanniya"), 1, area);

            Assert.IsTrue(queen.HasActiveKeyword("领袖"), "★没有奥伯龙时仙后保有【领袖】");
            Assert.IsFalse(queen.HasKeyword("屏障"), "★没有奥伯龙时不得有【屏障】");

            var oberon = OnField(game, Load("JZ015_xianwangaobolong"), 1, area);
            Assert.IsTrue(queen.HasKeyword("领袖"),
                "★「失去领袖」是持续禁止层，授予账本不动（否则下面 HasActiveKeyword 的断红分不清是哪一层）");
            Assert.IsFalse(queen.HasActiveKeyword("领袖"), "★操控仙王奥伯龙 ⇒ 仙后【领袖】被剥夺");
            Assert.IsTrue(queen.HasKeyword("屏障"), "★操控仙王奥伯龙 ⇒ 仙后获得【屏障】");

            // 敌方同名不算：把奥伯龙换到对手场上，剥夺必须失效（`ControlsNamedCharacter` 只认本方）
            game.ZoneManager.MoveToArea(oberon, area, 2);
            Assert.IsFalse(queen.HasKeyword("屏障"), "★对手操控奥伯龙不得授予【屏障】（条件写宽了这里会漏）");
            Assert.IsTrue(queen.HasActiveKeyword("领袖"), "★对手操控奥伯龙时仙后照常保有【领袖】");

            // 本方再进场 ⇒ 恢复；离场 ⇒ 再次回滚（撤销路径与授予路径必须对称）
            game.ZoneManager.MoveToArea(oberon, area, 1);
            Assert.IsTrue(queen.HasKeyword("屏障"), "★本方奥伯龙回场 ⇒ 重新获得【屏障】");
            game.ZoneManager.MoveToHand(oberon, 1);
            Assert.IsFalse(queen.HasKeyword("屏障"), "★奥伯龙离场 ⇒ 【屏障】授予撤销");
            Assert.IsTrue(queen.HasActiveKeyword("领袖"), "★奥伯龙离场 ⇒ 【领袖】恢复");
        }

        // ==================== JZ026 隐匿 ＋ 不能被装备结附 ====================

        /// <summary>
        /// JZ026 袖中毒物 前缀「隐匿 不能被装备结附」。
        /// 判别点：两条**都不是**"不能被指定为目标"——
        ///  · 隐匿封的是"从手牌付费**正面打出到争夺区**"（`Scope=HandZone`）；
        ///  · 不能被装备结附封的是"**结附**这个动作"（静止规则，落 `StaticFlags`）。
        /// </summary>
        [Scenario("SCN-JZ026-STEALTH-NOATTACH")]
        public void TestJZ026_隐匿与不能被装备结附()
        {
            var game = NewGame(areas: 2);
            var area = AreaAt(game, 0);
            var tmpl = Load("JZ026_xiuzhongduwu");

            var stealth = FindEffect(tmpl, "JZ026_1_Stealth");
            Assert.IsNotNull(stealth, "应有『隐匿』");
            Assert.AreEqual(ZoneScope.HandZone, stealth.Scope, "隐匿必须在**手牌期**生效（打出门禁发生在手牌）");
            Assert.IsTrue(HasGrant(stealth, "Keyword", "隐匿"), "隐匿＝授予 Keyword");

            var noAttach = FindEffect(tmpl, "JZ026_2_CannotBeAttached");
            Assert.IsNotNull(noAttach, "应有『不能被装备结附』");
            Assert.AreEqual(EffectTiming.Static, noAttach.Timing, "实例布尔标记类静止规则，用 `Static` 就够");
            Assert.IsNotNull(noAttach.StaticEffects, "必须声明 StaticEffects");
            Assert.AreEqual(StaticKind.CannotBeAttached, noAttach.StaticEffects[0].Kind);

            var card = OnField(game, tmpl, 1, area);
            Assert.IsTrue(game.EffectEngine.HasStaticFlag(card, StaticKind.CannotBeAttached),
                "在场后应真的置上『不能被结附』标记（否则附属照常能贴）");
        }

        // ==================== JZ028 领袖 ＋ 袭击2 ====================

        /// <summary>JZ028 霍瓦特·爱弗罗德 前缀「领袖 袭击2」：袭击走 `IsStrike`/`StrikeAmount`，不是普通触发。</summary>
        [Scenario("SCN-JZ028-LEADER-STRIKE2")]
        public void TestJZ028_领袖与袭击2()
        {
            var tmpl = Load("JZ028_huowateaifuluode");

            var leader = FindEffect(tmpl, "JZ028_1_Leader");
            Assert.IsNotNull(leader, "应有『领袖』");
            Assert.IsTrue(HasGrant(leader, "Keyword", "领袖"), "领袖＝授予 Keyword");

            var strike = FindEffect(tmpl, "JZ028_2_Strike2");
            Assert.IsNotNull(strike, "应有『袭击2』");
            Assert.IsTrue(strike.IsStrike, "`IsStrike` 决定收集阶段按来源逐条独立收集");
            Assert.AreEqual(2, strike.StrikeAmount, "袭击**2**（不是 1）");
            Assert.AreEqual(EffectTiming.UncoverTrigger, strike.Timing, "袭击的时机是**现身进场**");
            Assert.AreEqual(ActionVerb.DealDamage, strike.Actions[0].Verb);
            Assert.AreEqual("2", strike.Actions[0].Args[0], "伤害量 2");
        }

        // ==================== JZ038 结附于本方秘社 ====================

        /// <summary>
        /// JZ038 仪式雕像 前缀「结附于本方秘社」。
        /// 判别点：这条**不是效果行**，而是卡级结附合法性 `data.TargetRules`
        /// （`TargetKind.Council` ＋ `TargetRestriction.Friendly`）——所以本卡 `EffectDataList` 为空是正确的。
        /// </summary>
        public void TestJZ038_结附于本方秘社()
        {
            var tmpl = Load("JZ038_yishidiaoxiang");

            Assert.IsNotNull(tmpl.TargetRules, "必须声明 TargetRules");
            Assert.AreEqual(1, tmpl.TargetRules.Count, "本卡只有一个结附落点");
            Assert.AreEqual(TargetKind.Council, tmpl.TargetRules[0].Kind, "结附到**秘社**");
            Assert.IsTrue(tmpl.TargetRules[0].Restrictions.Contains(TargetRestriction.Friendly),
                "是**本方**秘社（写 `Friendly`，不是 `Enemy`）");
        }

        // ==================== JZ052 / JZ066 单字前缀 ====================

        /// <summary>JZ052 大维齐尔迈哈穆德 前缀「领袖」。</summary>
        public void TestJZ052_领袖()
        {
            var tmpl = Load("JZ052_daweiqiermaihamude");
            var leader = FindEffect(tmpl, "JZ052_1_Leader");
            Assert.IsNotNull(leader, "应有『领袖』");
            Assert.IsTrue(HasGrant(leader, "Keyword", "领袖"), "领袖＝授予 Keyword");
        }

        /// <summary>JZ066 沉眠的海拉忒密沃森 前缀「屏障」。</summary>
        [Scenario("SCN-JZ066-BARRIER")]
        public void TestJZ066_屏障()
        {
            var game = NewGame(areas: 2);
            var area = AreaAt(game, 0);
            var tmpl = Load("JZ066_chenmiandehailatemiwosen");

            var barrier = FindEffect(tmpl, "JZ066_1_Barrier");
            Assert.IsNotNull(barrier, "应有『屏障』");
            Assert.AreEqual(ZoneScope.AreaZone, barrier.Scope, "屏障在场期生效");
            Assert.IsTrue(HasGrant(barrier, "Keyword", "屏障"), "屏障＝授予 Keyword（判定收口在 `TargetValidity`）");

            var card = OnField(game, tmpl, 1, area);
            Assert.IsTrue(card.HasKeyword("屏障"), "进场后应真的拿到【屏障】");
        }

        // ==================== JZ068 / JZ069 双前缀 ====================

        /// <summary>JZ068 潜行伏击者 前缀「隐匿 非资产」：两条都靠 `Scope=HandZone` 在手牌期生效。</summary>
        [Scenario("SCN-JZ068-STEALTH-NONASSET")]
        public void TestJZ068_隐匿与非资产()
        {
            var tmpl = Load("JZ068_qianxingfujizhe");

            var stealth = FindEffect(tmpl, "JZ068_1_Stealth");
            Assert.IsNotNull(stealth, "应有『隐匿』");
            Assert.AreEqual(ZoneScope.HandZone, stealth.Scope, "隐匿在手牌期生效");
            Assert.IsTrue(HasGrant(stealth, "Keyword", "隐匿"));

            var nonAsset = FindEffect(tmpl, "JZ068_2_NonAsset");
            Assert.IsNotNull(nonAsset, "应有『非资产』");
            Assert.AreEqual(ZoneScope.HandZone, nonAsset.Scope, "非资产也必须在手牌期生效（建立资产是手牌→资产区的行动）");
            Assert.IsTrue(HasGrant(nonAsset, "Keyword", "非资产"));
        }

        /// <summary>JZ069 失控的人潮 前缀「公开 非资产」：公开封的是"被**秘密派遣**为暗藏者"。</summary>
        public void TestJZ069_公开与非资产()
        {
            var tmpl = Load("JZ069_shikongderenchao");

            var pub = FindEffect(tmpl, "JZ069_1_Public");
            Assert.IsNotNull(pub, "应有『公开』");
            Assert.AreEqual(ZoneScope.HandZone, pub.Scope, "公开在手牌期生效（派遣门禁）");
            Assert.IsTrue(HasGrant(pub, "Keyword", "公开"));

            var nonAsset = FindEffect(tmpl, "JZ069_2_NonAsset");
            Assert.IsNotNull(nonAsset, "应有『非资产』");
            Assert.IsTrue(HasGrant(nonAsset, "Keyword", "非资产"));
        }

        // ==================== JZ072 四行前缀 ====================

        /// <summary>
        /// JZ072 稻荷神社童子 前缀「公开 不能移动 护卫1 结附于目标地区」。
        ///
        /// 判别点（最容易被写错的一条）：
        ///  · 「不能移动」＝`StaticKind.CannotMoveWhileUnattached`，消费点读**模板印刷的 `StaticEffects`**
        ///    （`HasPrintedStaticKind`）⇒ 声明进去就生效，`Timing` 只影响登记表那条通道、对本规则无差别；
        ///    但**不能**用 `HasStaticFlag` 去验（恒假，见类注释）；
        ///  · 「护卫1」是 `Attribute=护卫`（`GuardAllocationRule` 读属性），不是 Keyword；
        ///  · 「结附于目标地区」是 `TargetRules`（卡级结附合法性），不是效果行。
        ///
        /// 负例：把 `JZ072_2_CannotMove` 的 `StaticEffects` 整段删掉 ⇒ 「移动必须被拒绝」那条红。
        /// </summary>
        [Scenario("SCN-JZ072-PRINTED-ABILITIES")]
        public void TestJZ072_公开不能移动护卫1结附地区()
        {
            var game = NewGame(areas: 2);
            var area = AreaAt(game, 0);
            var tmpl = Load("JZ072_daoheshenshetongzi");

            // ① 公开
            var pub = FindEffect(tmpl, "JZ072_1_Public");
            Assert.IsNotNull(pub, "应有『公开』");
            Assert.IsTrue(HasGrant(pub, "Keyword", "公开"));

            // ② 不能移动（登记表类 ⇒ 必须 Continuous）
            var cannotMove = FindEffect(tmpl, "JZ072_2_CannotMove");
            Assert.IsNotNull(cannotMove, "应有『不能移动』");
            Assert.AreEqual(EffectTiming.Continuous, cannotMove.Timing,
                "登记表类静止规则**必须** `Continuous`；写 `Static` ⇒ 登记表恒空、静默失效");
            Assert.IsNotNull(cannotMove.StaticEffects, "必须声明 StaticEffects");
            Assert.AreEqual(StaticKind.CannotMoveWhileUnattached, cannotMove.StaticEffects[0].Kind);

            // ③ 护卫1（属性，不是关键词）；作用域必须 `AttachTarget`（本卡结附于地区、住在附属区）
            var guard = FindEffect(tmpl, "JZ072_3_Guard1");
            Assert.IsNotNull(guard, "应有『护卫1』");
            Assert.IsTrue(HasGrant(guard, "Attribute", "护卫", 1), "护卫走 `Attribute`（`GuardAllocationRule` 读属性）");
            Assert.AreEqual(ZoneScope.AttachTarget, guard.Scope,
                "工厂出厂 `AreaZone`，但本卡永远在附属区 ⇒ 不改作用域则一条都不注册（护卫静默 0）");

            // ④ 结附于目标地区（卡级）
            Assert.IsNotNull(tmpl.TargetRules, "必须声明 TargetRules");
            Assert.AreEqual(1, tmpl.TargetRules.Count, "本卡只有一个结附落点");
            Assert.AreEqual(TargetKind.Area, tmpl.TargetRules[0].Kind, "结附到**地区**");

            // 运行时 ①：『不能移动』的消费点读**模板印刷的 StaticEffects**
            //（`HasPrintedStaticKind` + `IsExertingEffects && AttachedTo == null`），与注册表/StaticFlags 无关
            // ⇒ 直接行为验：真去移一次、断言没动。
            var area2 = AreaAt(game, 1);
            var mover = OnField(game, tmpl, 1, area);
            Assert.AreEqual(area, mover.ZoneDetailId, "前置：已在第一个地区");
            game.CardManager.MoveCardToArea(mover, area2);
            Assert.AreEqual(area, mover.ZoneDetailId, "『不能移动』⇒ 移动必须被拒绝");

            // 运行时 ②：结附到地区后，护卫 1 真的落到属性上（作用域改对了才有值）
            var attached = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.AttachAndRegister(attached, null, area);
            Assert.AreEqual(CardZone.AttachedZone, attached.CurrentZone, "前置：已结附到地区");
            Assert.AreEqual(1, attached.GetAttribute("护卫"), "护卫 1 落到属性上");
        }
    }
}
