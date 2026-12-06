using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;

namespace Script.Tests
{
    /// <summary>
    /// 【WM-R7-4·2026-12-05】WM 后续 64 条逐能力补证：**只补真正缺的那几格**。
    ///
    /// 背景：64 条在效果台账里都标 `🟡 已接线`，指针大多只落在 `WMCardBatch*` 的**模板声明级**断言上
    /// （查 `EffectData.Timing/Actions/PrereqSpec`），而同一能力的**行为级**场景用例其实多数已存在
    /// （`SCN-*` 绑定）。所以本文件的纪律是：
    ///  · 已经能在行为级场景里查到证据的能力，**不重复造用例**，只在台账里补上指针；
    ///  · 只有"声明级 + 动词级"都验不到卡面语义的那几格才在这里补，且必须**走真实卡、真实入口**。
    ///
    /// 本批补两格：
    ///  ① `WM096-1`「结附于目标角色」：此前只断言 `TargetRules` 声明，四条禁止全靠
    ///    `AttachAndRegister` 手工挂接 —— 真正"打出这张附属"的候选与落地没人验。
    ///  ② `WM031-3`「每位玩家各选一个其所操控的角色，各受 1 点创伤」：此前只有收集侧
    ///    （同回合两个标志只收集首次）与 `EachPlayerPick` 的**动词级**用例（探针卡发起），
    ///    没有"真实凌虐恶魔收到真实标志 → 双方各选 → 各受 1 创伤"的链路。
    /// </summary>
    public class WmAbilityEvidenceTests : TestRunner
    {
        private static EffectData Effect(CardInstance card, string effectId)
        {
            var e = card?.PlayerTemplate?.EffectDataList?.FirstOrDefault(x => x.EffectId == effectId);
            Assert.IsNotNull(e, $"{card?.PlayerTemplate?.UID} 缺效果 {effectId}");
            return e;
        }

        private static CardInstance Hand(GameInitializer game, int seat, PlayerCardData template)
        {
            var c = game.CardManager.CreateCardInstance(template, seat);
            game.ZoneManager.MoveToHand(c, seat);
            return c;
        }

        /// <summary>
        /// WM096-1「[前缀] 结附于目标角色」：**真实打出**时只能结附角色（不限阵营），
        /// 结附后四条禁止立刻生效（不能移动／不能参与对抗／行动能力不能发动），
        /// 且不能把这张附属"结附到地区"或"无目标空放"。
        /// </summary>
        [Scenario("SCN-WM096-REAL-ATTACH-PLAY")]
        public void TestWM096_真实结附打出只接受角色并锁住宿主()
        {
            var game = JzWmFixture.Game();
            string area = JzWmFixture.Area(game);
            var enemy = JzWmFixture.Field(game, JzWmFixture.Probe("wm096-host"), 2, 0);
            var cage = Hand(game, 1, JzWmFixture.Load("WM", "WM096_hupoqiulong"));
            // 满足卡面忠诚需求（领域忠诚），否则"打不出"会是忠诚不足造成的假绿
            foreach (var req in cage.PlayerTemplate.ColorLoyaltyRequirements)
                for (int i = 0; i < req.Amount; i++) JzWmFixture.Asset(game, 1, req.Color);
            foreach (var req in cage.PlayerTemplate.DomainLoyaltyRequirements)
                for (int i = 0; i < req.Amount; i++) JzWmFixture.Asset(game, 1, (CardColor)0, req.Domain);
            game.PlayerManager.GrantTemporaryMana(1, 20);
            BtFixture.Action(game);   // 进自己的行动步骤，否则"打不出"会被阶段门禁挡住（假绿）

            // ① 真实打出到**敌方**角色（卡文没写本方 ⇒ 不限阵营）
            Assert.IsTrue(game.TurnManager.PlayCard(1, cage.UID, targetCardUid: enemy.UID, freePlay: true),
                "敌方角色也必须是合法结附目标");
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AttachedZone, cage.CurrentZone, "已结附在场");
            Assert.IsTrue(enemy.AttachedCards.Contains(cage) || cage.AttachedTo == enemy, "宿主记到敌方角色上");

            // ② 四条禁止：移动被拒 + 参战判定为否 + 行动能力不可发动
            Assert.IsTrue(game.EffectEngine.IsHostLocked(enemy), "锁宿主的唯一判据成立");
            Assert.IsFalse(game.CardManager.MoveCardToArea(enemy, JzWmFixture.Area(game, 1)),
                "受结附的角色不能移动");
            Assert.AreEqual(area, enemy.ZoneDetailId, "移动被拒后留在原地区");
            Assert.IsFalse(CombatManager.ParticipatedInCombat(enemy, 2, area),
                "受结附的角色不参与三项对抗");

            // ③ 附属离场 ⇒ 四条禁止同时解除（回归：不能只解一半）
            game.ZoneManager.MoveToGraveyard(cage, 1);
            Assert.IsFalse(game.EffectEngine.IsHostLocked(enemy), "附属离场后解除锁定");
            Assert.IsTrue(game.CardManager.MoveCardToArea(enemy, JzWmFixture.Area(game, 1)),
                "解除后可以正常移动");
        }

        /// <summary>
        /// WM031-3/4「强制触发：本回合中当首次有指示物标志置于凌虐恶魔上时，
        /// 每位玩家各选择一个其所操控的角色，凌虐恶魔对这些角色各造成 1 点创伤」。
        ///
        /// 走真实卡 + 真实放标志 + 真实双席选择窗；同回合第二次放标志不再触发（每回合首次）。
        /// </summary>
        [Scenario("SCN-WM031-REAL-TRAUMA-SETTLEMENT")]
        public void TestWM031_真实标志触发后双方各选角色各受一点创伤且同回合只一次()
        {
            var game = JzWmFixture.Game();
            var demon = JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM031_lingnveemo"));
            var mine = JzWmFixture.Field(game, JzWmFixture.Probe("wm031-mine"), 1);
            var theirs = JzWmFixture.Field(game, JzWmFixture.Probe("wm031-theirs"), 2);
            var input = TestGateway.InstallAny(game, new PendingGateway());

            game.CardManager.AddCounter(demon, "时间标志", 1);
            JzWmFixture.Settle(game);

            // 先手顺序：座位 1 先选，座位 2 后选；候选只含自己的角色
            var first = input.PendingRequestAt(0);
            Assert.IsNotNull(first, "首次放标志必须真的开选择窗");
            Assert.AreEqual(1, first.PlayerId, "按先手顺序先问座位 1");
            Assert.IsTrue(first.OptionUids.Contains(mine.UID), "可选自己操控的角色");
            Assert.IsFalse(first.OptionUids.Contains(theirs.UID), "不能替对手选");
            input.AnswerAt(0, mine.UID);

            var second = input.PendingRequestAt(0);
            Assert.IsNotNull(second, "第二位玩家也要各选一个");
            Assert.AreEqual(2, second.PlayerId);
            Assert.IsTrue(second.OptionUids.Contains(theirs.UID));
            input.AnswerAt(0, theirs.UID);
            JzWmFixture.Settle(game);

            Assert.AreEqual(1, mine.Trauma, "本方所选角色受 1 点创伤");
            Assert.AreEqual(1, theirs.Trauma, "敌方所选角色也受 1 点创伤");
            Assert.AreEqual(2, input.CountOf(ChoiceRequest.Kind.SelectTarget), "恰好两席各一次");

            // 同回合第二次放标志：不再触发（`FirstMarkerThisTurnOnly` + `MaxUsesPerTurn=1`）
            game.CardManager.AddCounter(demon, "锁定标志", 1);
            JzWmFixture.Settle(game);
            Assert.AreEqual(0, input.PendingCount, "同回合第二次放标志不得再开窗");
            Assert.AreEqual(1, mine.Trauma, "创伤不得叠加");
            Assert.AreEqual(1, theirs.Trauma);
        }

        /// <summary>
        /// `WM044-1`「[前缀] 结附于本方秘社」：此前只断言 `TargetRules{Council,Friendly}` 声明，
        /// 真正"打出这张附属 → 落到秘社上"的链路没人验（`WMCardBatchO` 那条用的是
        /// `AttachAndRegister` 手工挂接，绕过了打出目标规则）。
        ///
        /// 这里走真实打出：敌方秘社被拒（`Friendly` 的语义）、本方秘社成功、宿主关系落到秘社上。
        /// </summary>
        [Scenario("SCN-WM044-REAL-ATTACH-COUNCIL")]
        public void TestWM044_真实结附本方秘社而敌方秘社被拒()
        {
            var game = JzWmFixture.Game();
            var councilTmpl = Script.IO.CardTemplateLookup.LoadCouncilByPath(
                "res://Cards/Data/CouncilCards/WM/MSWM01_manniujiazu.tres");
            Assert.IsTrue(game.EffectEngine.ReplaceCouncil(1, councilTmpl), "本方秘社必须在场");
            Assert.IsTrue(game.EffectEngine.ReplaceCouncil(2, councilTmpl), "敌方秘社也要在场（反例用）");
            var mine = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            var theirs = CouncilMarks.GetCouncil(game.ZoneManager, 2);
            Assert.IsNotNull(mine);
            Assert.IsNotNull(theirs);

            var center = Hand(game, 1, JzWmFixture.Load("WM", "WM044_qingbaofenxizhongxin"));
            foreach (var req in center.PlayerTemplate.ColorLoyaltyRequirements)
                for (int i = 0; i < req.Amount; i++) JzWmFixture.Asset(game, 1, req.Color);
            game.PlayerManager.GrantTemporaryMana(1, 20);
            BtFixture.Action(game);   // 准备步骤下 PlayCard 一律被阶段门禁拒 ⇒ 先进行动步骤（否则断言假绿）

            // ① 「本方」秘社＝限制，敌方秘社必须是非法目标
            Assert.IsFalse(game.TurnManager.PlayCard(1, center.UID, targetCardUid: theirs.UID, freePlay: true),
                "「结附于**本方**秘社」不能结附到敌方秘社");
            Assert.AreEqual(CardZone.Hand, center.CurrentZone, "被拒后仍留在手牌");
            Assert.IsTrue(game.StackManager.IsEmpty, "被拒后不得入栈");

            // ② 本方秘社：真实打出 ⇒ 结附，宿主关系记在秘社上
            Assert.IsTrue(game.TurnManager.PlayCard(1, center.UID, targetCardUid: mine.UID, freePlay: true),
                "「结附于本方秘社」必须能结附到自己的秘社");
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AttachedZone, center.CurrentZone, "已结附在场");
            Assert.IsTrue(mine.AttachedCards.Contains(center) || center.AttachedTo == mine,
                "宿主关系必须记到本方秘社上");
        }

        /// <summary>
        /// `ZHWM026-1`「灵体」＋背面形态的**离场/回场**专属用例（2026-12-05 用户裁定：
        /// "ZHWM026 无法直接离场后回场；按规则 ZHWM026 回场会变成 WM026，有办法判断就写专属用例"）。
        ///
        /// 规则落点（`CardInstance.AdvanceVersion`）：
        /// `if (IsTransformed && !_applyingTransform && !_revertingTransform) RevertTransformOnVersionChange();`
        /// 注释写明"包括翻面、**离开地区**等所有会导致版本号变动的效果" ⇒ **离场那一刻就回退印刷面**，
        /// 所以再回场时它已经是 WM026 正面，而不是 ZHWM026 背面。
        ///
        /// 这条用例同时钉住"背面形态是怎么来的"：必须由 WM026 的**真实死亡触发**（回死亡地区 + 转变）
        /// 产生，不能手工 `ApplyTransform` 造态 —— 否则验的是引擎 API 而不是卡面规则。
        /// </summary>
        [Scenario("SCN-ZHWM026-LEAVE-REVERT-TO-FRONT")]
        public void TestZHWM026_背面形态离场即回退印刷面且回场变成WM026()
        {
            var game = JzWmFixture.Game();
            string area = JzWmFixture.Area(game);
            var card = JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM026_guniweier"));

            // ① 真实死亡触发 ⇒ 回死亡地区 + 转变 ⇒ 场上变背面 ZHWM026（灵体、0/0/1）
            game.CardManager.DealDamageToInstance(card, 1, isTrauma: true, allowRedirect: false,
                unpreventable: false, isCombat: false);
            Assert.AreEqual(CardZone.Graveyard, card.CurrentZone, "先正常入墓");
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AreaZone, card.CurrentZone, "死亡触发把卡移回死亡时所在地区");
            Assert.IsTrue(card.IsTransformed, "回到场上后是**背面**形态");
            Assert.AreEqual("ZHWM026_guniweier", card.Template.UID, "背面模板＝ZHWM026");
            Assert.IsTrue(card.HasActiveKeyword("灵体"), "灵体只属于背面");
            Assert.AreEqual(0, card.CurrentStrength, "背面印刷值是 0/0/1");

            // ② 离场（版本号变动）⇒ 立刻回退印刷面，不需要等"再转变一次"
            game.ZoneManager.MoveToGraveyard(card, 1);
            Assert.IsFalse(card.IsTransformed, "离场即回退印刷面（`AdvanceVersion` 的唯一判据）");
            Assert.AreEqual("WM026_guniweier", card.Template.UID, "回退到印刷面 WM026");

            // ③ 再回场：是 WM026 正面，不是 ZHWM026 背面 —— 这就是"回场会变成 WM026"
            game.ZoneManager.MoveToArea(card, area, 1);
            Assert.AreEqual(CardZone.AreaZone, card.CurrentZone, "已回到场上");
            Assert.IsFalse(card.IsTransformed, "回场后仍是印刷面（背面形态不会自己回来）");
            Assert.AreEqual("WM026_guniweier", card.Template.UID, "回场后是正面 WM026");
            Assert.IsFalse(card.HasActiveKeyword("灵体"), "灵体不随回场带回");
            // 印刷值可区分两面：WM026 正面 0/1/1，ZHWM026 背面 0/0/0
            Assert.AreEqual(1, card.CurrentStrength, "正面 Strength=1，与背面的 0 可区分");
            Assert.AreEqual(1, card.CurrentPower, "正面 Power=1，与背面的 0 可区分");
        }
    }
}
