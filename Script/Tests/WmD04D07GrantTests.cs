using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【WM 卡文十问·D04 WM029 / D07 WM041】2026-11-28 —— 「按**卡自己**的状态判」的两类授予。
    ///
    /// 这一批的共同点是**旧备注把"主语是谁"搞错了**：
    ///  · WM029-2/3 的"其上有指示物标志／有封印牌"，"其"指的是**被胁迫的政要自己**（② 的落点也是它），
    ///    不是"别的目标"⇒ 不需要新造"逐卡求值通道"，`PrereqSpec` 就是逐卡求值（判的就是来源卡）。
    ///  · WM029-3 的"**所有**有指示物标志的角色"才是真·跨卡：目标按**每张卡自己的**状态筛、不限阵营。
    ///    这条落到 `Gain` 的群体主体（新增两种逐卡条件写法），逐卡走同一条 `ApplyGain` ⇒ 时效项逐卡登记。
    ///  · WM041-3 的"敌方角色**失去**声望"不是 `Revoke`（只能撤运行期授予，印刷/光环给的照旧），
    ///    而是既有压制层 `DeniedKeyword{KeywordDenialScope="敌方"}` —— 本卡是该分支的首个消费者。
    ///
    /// 本类只放**行为级**断言（真实 `GameInitializer` + 真实 `.tres` + 真实卡上状态变化）；
    /// 声明口径的接线断言留在各批的 audit 类里。
    /// </summary>
    public class WmD04D07GrantTests : TestRunner
    {
        private static EffectData Find(CardInstance c, string effectId)
        {
            if (c?.PlayerTemplate?.EffectDataList == null) return null;
            foreach (var e in c.PlayerTemplate.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        private static CardInstance Wm029(GameInitializer g, int playerId = 1, int area = 0)
            => JzWmFixture.Field(g, JzWmFixture.Load("WM", "WM029_beixiepodezhengyao"), playerId, area);

        private static CardInstance Wm041(GameInitializer g, int playerId = 1, int area = 0)
            => JzWmFixture.Field(g, JzWmFixture.Load("WM", "WM041_aerfaxiansheng"), playerId, area);

        // ==================== D04 WM029 ②：其上有标志 ⇒ 声望／其上有封印 ⇒ 屏障 ====================

        [Scenario("SCN-WM029-MARK-SEAL-RENOWN-BARRIER")]
        public void TestWM029_其上有标志得声望_其上封印得屏障()
        {
            var g = JzWmFixture.Game();
            string area = JzWmFixture.Area(g, 0);
            var wm = Wm029(g);
            g.EffectEngine.ReevaluatePrereqs(1);

            Assert.IsFalse(wm.HasActiveKeyword("声望"), "前置：其上没有指示物标志 ⇒ 无声望");
            Assert.IsFalse(wm.HasActiveKeyword("屏障"), "前置：其上没有封印牌 ⇒ 无屏障");

            // ① 放一个指示物标志 ⇒ 获得声望（且必须真的算"声望角色"，不是只改卡面）
            g.CardManager.AddCounter(wm, "锁定标志", 1);
            Assert.IsTrue(wm.HasActiveKeyword("声望"), "① 其上有指示物标志 ⇒ 获得声望");
            Assert.AreEqual(1, RenownRule.CountRenownCharacters(g.ZoneManager, area, 1),
                "① 「声望」必须真的计入声望角色数（触发型关键词，`CountRenownCharacters` 读 `HasActiveKeyword`）");

            g.CardManager.RemoveCounter(wm, "锁定标志", 1);
            Assert.IsFalse(wm.HasActiveKeyword("声望"), "① 标志被移除 ⇒ 失去声望（不是一次性的）");
            Assert.AreEqual(0, RenownRule.CountRenownCharacters(g.ZoneManager, area, 1), "① 同时不再计入声望角色数");

            // ② 其上封印一张牌 ⇒ 获得屏障
            var sealProbe = g.CardManager.CreateCardInstance(JzWmFixture.Probe("t_wm029_seal"), 2);
            Assert.IsTrue(g.TurnManager.SealCard(sealProbe, wm), "前置：封印动作成立");
            g.EffectEngine.ReevaluatePrereqs(1);
            Assert.IsTrue(wm.HasActiveKeyword("屏障"), "② 其上有卡牌封印 ⇒ 获得屏障");

            // 封印解除 ⇒ 失去屏障（判的是**当前**有没有封印牌，不是"曾经有过"）
            g.ZoneManager.MoveToGraveyard(sealProbe, 2);
            g.EffectEngine.ReevaluatePrereqs(1);
            Assert.AreEqual(0, wm.SealedCards?.Count ?? 0, "前置：宿主的封印集合已清空");
            Assert.IsFalse(wm.HasActiveKeyword("屏障"), "② 封印牌离开 ⇒ 失去屏障");
        }

        // ==================== D04 WM029 ③：死亡触发的跨卡群体授予（本回合） ====================

        [Scenario("SCN-WM029-DEATH-MASS-GRANT")]
        public void TestWM029_死亡触发按逐卡条件群体授予本回合()
        {
            var g = JzWmFixture.Game();
            var wm = Wm029(g);
            var markedFriend = JzWmFixture.Field(g, JzWmFixture.Probe("t_wm029_marked_friend"), 1, 0);
            var plainFriend = JzWmFixture.Field(g, JzWmFixture.Probe("t_wm029_plain_friend"), 1, 0);
            // 敌方放在**别的地区**：卡文是"所有…的角色"，不限地区、不限阵营
            var markedEnemy = JzWmFixture.Field(g, JzWmFixture.Probe("t_wm029_marked_enemy"), 2, 1);
            var sealedEnemy = JzWmFixture.Field(g, JzWmFixture.Probe("t_wm029_sealed_enemy"), 2, 1);

            g.CardManager.AddCounter(markedFriend, "锁定标志", 1);
            g.CardManager.AddCounter(markedEnemy, "锁定标志", 1);
            var sealProbe = g.CardManager.CreateCardInstance(JzWmFixture.Probe("t_wm029_enemy_seal"), 1);
            Assert.IsTrue(g.TurnManager.SealCard(sealProbe, sealedEnemy), "前置：敌方角色身上封印一张牌");

            // 前置：四条都还没有被授予
            Assert.IsFalse(markedFriend.HasActiveKeyword("声望"), "前置：带标志的本方角色尚无声望");
            Assert.IsFalse(markedEnemy.HasActiveKeyword("声望"), "前置：带标志的敌方角色尚无声望");
            Assert.IsFalse(sealedEnemy.HasActiveKeyword("屏障"), "前置：有封印的敌方角色尚无屏障");

            // 死亡触发：本卡自己死 ⇒ 结算「本回合中，所有…」
            var deathEffect = Find(wm, "WM029_3_DeathMassGrants");
            Assert.IsNotNull(deathEffect, "死亡触发段必须存在");
            Assert.AreEqual(EffectTiming.OnCardDied, deathEffect.Timing, "「死亡触发」＝OnCardDied");
            Assert.IsTrue(deathEffect.EventCardMustBeSelf, "「死亡触发：」只能是**本卡自己**死（否则任何角色死亡都触发）");

            g.ZoneManager.MoveToGraveyard(wm, 1);
            g.EffectEngine.ResolveEffect(deathEffect, wm, null);

            Assert.IsTrue(markedFriend.HasActiveKeyword("声望"), "① 其上有指示物标志的本方角色获得声望");
            Assert.IsTrue(markedEnemy.HasActiveKeyword("声望"),
                "① 敌方角色同样获得（卡文写「所有…的角色」，没写「本方」）");
            Assert.IsFalse(plainFriend.HasActiveKeyword("声望"), "① 身上没有标志的角色不给（不是无条件群体授予）");
            Godot.GD.Print($"[PROBE] sealedEnemy barrier: hasKeyword={sealedEnemy.HasKeyword("屏障")} " +
                           $"suppressed={sealedEnemy.IsKeywordSuppressed("屏障")} " +
                           $"denied={g.EffectEngine.IsKeywordDenied(sealedEnemy, "屏障")} " +
                           $"zone={sealedEnemy.CurrentZone} dying={sealedEnemy.IsDying} " +
                           $"sealedCount={sealedEnemy.SealedCards?.Count ?? -1} isSealed={sealedEnemy.IsSealed}");
            // ⚠ 「屏障」在 `Gain` 动词里走的是**屏障字段**（`SetGuard`），不是关键词集合
            //（`EffectEngine.ApplyGain` 的 `case "屏障"`；`TargetValidity.IsBarrierBlocking` 两个载体都认，行为等价）。
            Assert.IsTrue(sealedEnemy.HasGuard, "② 其上有封印牌的敌方角色获得屏障");
            Assert.IsFalse(markedFriend.HasGuard, "② 只有标志没有封印牌 ⇒ 不给屏障（两段各按各的条件）");

            // 「本回合中」⇒ 回合结束必须还原（不是常驻授予）
            g.EffectEngine.ExpireTurnEndEffects(g.TurnManager.TurnCount);
            Assert.IsFalse(markedFriend.HasActiveKeyword("声望"), "距今回合结束时失去（时效项逐卡登记）");
            Assert.IsFalse(markedEnemy.HasActiveKeyword("声望"), "敌方同样在回合结束时失去");
            Assert.IsFalse(sealedEnemy.HasGuard, "屏障同样在回合结束时失去");
        }

        [Scenario("SCN-WM030-SELF-BLACKSTAR-USES-AURA-FILTER")]
        public void TestWM030_自己只在毁灭地区且仍是邪教徒时获得光环黑星()
        {
            var game = BtFixture.Game();
            string ruin = JzWmFixture.Area(game, 0);
            string intact = JzWmFixture.Area(game, 1);
            var source = JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM030_kuangrexinzhong"), 1, 1);
            Assert.IsFalse(game.AreaManager.IsAreaDestroyed(intact));
            Assert.AreEqual(0, source.GetAttributeRaw("势力"), "在未毁灭地区的自身不满足光环筛选");
            Assert.IsTrue(game.AreaManager.AddDestroyMark(ruin));
            game.ZoneManager.MoveToArea(source, ruin, 1);
            Assert.AreEqual(1, source.GetAttributeRaw("势力"), "进入已毁灭地区后得到一份光环");
            source.Grant("SubCategoryRemove", "邪教徒", 1);
            game.EffectEngine.ReevaluatePrereqs(1);
            Assert.AreEqual(0, source.GetAttributeRaw("势力"), "失去邪教徒即撤销光环");
            source.Revoke("SubCategoryRemove", "邪教徒", 1);
            game.EffectEngine.ReevaluatePrereqs(1);
            game.EffectEngine.ReevaluatePrereqs(1);
            Assert.AreEqual(1, source.GetAttributeRaw("势力"), "恢复类别及反复重算均只授予一份");
            game.ZoneManager.MoveToArea(source, intact, 1);
            Assert.AreEqual(0, source.GetAttributeRaw("势力"));
        }

        [Scenario("SCN-WM030-SELF-BLACKEYE-USES-AURA-FILTER")]
        public void TestWM030_双隐秘下自己仍须符合邪教徒条件才得黑眼()
        {
            var game = BtFixture.Game();
            var source = JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM030_kuangrexinzhong"));
            var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            CouncilMarks.Add(council, game.CardManager, CouncilMarks.Secret, 2);
            Assert.AreEqual(1, source.GetAttributeRaw("调查"));
            source.Grant("SubCategoryRemove", "邪教徒", 1);
            game.EffectEngine.ReevaluatePrereqs(1);
            Assert.AreEqual(0, source.GetAttributeRaw("调查"), "双隐秘不替代自身的类别条件");
            source.Revoke("SubCategoryRemove", "邪教徒", 1);
            game.EffectEngine.ReevaluatePrereqs(1);
            Assert.AreEqual(1, source.GetAttributeRaw("调查"));
            game.CardManager.RemoveCounter(council, CouncilMarks.Secret, 1);
            Assert.AreEqual(0, source.GetAttributeRaw("调查"), "跌破隐秘门槛同时撤销自身的光环");
        }

        // ==================== D07 WM041 ③：光环给本方公开角色声望／敌方失去声望 ====================

        [Scenario("SCN-WM041-AURA-RENOWN-DENY")]
        public void TestWM041_本方公开角色得声望_敌方角色失去声望()
        {
            var g = JzWmFixture.Game();
            string area = JzWmFixture.Area(g, 0);
            var wm = Wm041(g);
            var pub = JzWmFixture.Field(g, JzWmFixture.Probe("t_wm041_pub"), 1, 0);
            var plain = JzWmFixture.Field(g, JzWmFixture.Probe("t_wm041_plain"), 1, 0);
            var enemy = JzWmFixture.Field(g, JzWmFixture.Probe("t_wm041_enemy"), 2, 0);
            pub.Grant("Keyword", "公开", 1);
            enemy.Grant("Keyword", "公开", 1);
            g.EffectEngine.ReevaluatePrereqs(1);

            // ① 光环：只给**本方**的**公开**角色
            Assert.IsTrue(pub.HasActiveKeyword("声望"), "① 本方公开角色获得声望");
            Assert.IsFalse(plain.HasActiveKeyword("声望"), "① 本方非公开角色不给");
            Assert.IsFalse(enemy.HasActiveKeyword("声望"), "① 敌方公开角色不给（光环只作用本方）");
            Assert.AreEqual(1, RenownRule.CountRenownCharacters(g.ZoneManager, area, 1),
                "① 只有那个公开角色计入本方声望角色数");

            // ② 剥夺：敌方**本来就有**的声望同样不生效（压制层，不是撤销授予）
            enemy.Grant("Keyword", "声望", 1);
            Assert.IsTrue(enemy.HasKeyword("声望"), "前置：运行期授予确实写进了账本");
            Assert.IsFalse(enemy.HasActiveKeyword("声望"), "★② 敌方角色失去声望");
            Assert.AreEqual(0, RenownRule.CountRenownCharacters(g.ZoneManager, area, 2),
                "★② 敌方因此不算「声望角色」（否则对抗结束后照样放势力标志）");

            // ③ 源卡离场 ⇒ 光环授予与剥夺一起撤销
            g.ZoneManager.MoveToGraveyard(wm, 1);
            g.EffectEngine.ReevaluatePrereqs(1);
            Assert.IsTrue(enemy.HasActiveKeyword("声望"), "③ 阿尔法先生离场后敌方恢复声望");
            Assert.IsFalse(pub.HasActiveKeyword("声望"), "③ 本方公开角色同时失去光环授予");
        }

        // ==================== D07 WM041 ③：剥夺不碰暗藏者（「角色」不含暗藏者） ====================

        [Scenario("SCN-WM041-AURA-RENOWN-DENY")]
        public void TestWM041_敌方暗藏者不算角色不受剥夺()
        {
            var g = JzWmFixture.Game();
            var wm = Wm041(g);
            var covert = JzWmFixture.Field(g, JzWmFixture.Probe("t_wm041_covert"), 2, 0);
            covert.Grant("Keyword", "声望", 1);
            covert.SetCovert(true);
            g.EffectEngine.ReevaluatePrereqs(1);

            Assert.IsTrue(wm.IsExertingEffects, "前置：阿尔法先生在场上生效");
            // 「所有**敌方角色**」＝「角色」不含暗藏者：`IsKeywordDenied` 自身的门禁就要求
            // `CurrentZone==AreaZone && 角色类别 && !IsCovert`，故这条剥夺不该作用到暗藏者身上。
            Assert.IsFalse(g.EffectEngine.IsKeywordDenied(covert, "声望"),
                "暗藏者不是「角色」⇒ 敌方失去声望不作用于它");
            Assert.AreEqual(0, RenownRule.CountRenownCharacters(g.ZoneManager, JzWmFixture.Area(g, 0), 2),
                "暗藏者不计入声望角色数");
        }
    }
}
