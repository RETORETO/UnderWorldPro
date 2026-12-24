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
        /// WM096-1：真实打出可结附敌方角色。验证宿主关系、移动拒绝、参战查询和离场解锁。
        /// </summary>
        [Scenario("SCN-WM096-REAL-ATTACH-PLAY")]
        public void TestWM096_真实结附打出只接受角色并锁住宿主()
        {
            var game = JzWmFixture.Game();
            string area = JzWmFixture.Area(game);
            var enemy = JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM004_xiangweizhuanhuashi"), 2, 0);
            var cage = Hand(game, 1, JzWmFixture.Load("WM", "WM096_hupoqiulong"));
            // 满足卡面忠诚需求（领域忠诚），否则"打不出"会是忠诚不足造成的假绿
            foreach (var req in cage.PlayerTemplate.ColorLoyaltyRequirements)
                for (int i = 0; i < req.Amount; i++) JzWmFixture.Asset(game, 1, req.Color);
            foreach (var req in cage.PlayerTemplate.DomainLoyaltyRequirements)
                for (int i = 0; i < req.Amount; i++) JzWmFixture.Asset(game, 1, (CardColor)0, req.Domain);
            game.PlayerManager.GrantTemporaryMana(1, 20);
            BtFixture.Action(game);   // 进自己的行动步骤，否则"打不出"会被阶段门禁挡住（假绿）

            var council = CouncilMarks.GetCouncil(game.ZoneManager, 2);
            Assert.IsNotNull(council);
            int mana = game.PlayerManager.GetAvailableMana(1);
            Assert.IsFalse(game.TurnManager.PlayCard(1, cage.UID, targetCardUid: council.UID),
                "敌方秘社不是角色，必须在扣费前拒绝");
            Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(1));
            Assert.AreEqual(CardZone.Hand, cage.CurrentZone);
            Assert.IsTrue(game.StackManager.IsEmpty);

            // ① 真实打出到**敌方**角色（卡文没写本方 ⇒ 不限阵营）
            Assert.IsTrue(game.TurnManager.PlayCard(1, cage.UID, targetCardUid: enemy.UID),
                "敌方角色也必须是合法结附目标");
            Assert.AreEqual(mana - 3, game.PlayerManager.GetAvailableMana(1), "印刷费用 3 在入栈时支付");
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AttachedZone, cage.CurrentZone, "已结附在场");
            Assert.AreEqual(enemy, cage.AttachedTo);
            Assert.IsTrue(enemy.AttachedCards.Contains(cage), "宿主记到敌方角色上");

            // ② 移动被拒，参战判定为否。
            Assert.IsTrue(game.EffectEngine.IsHostLocked(enemy), "锁宿主的唯一判据成立");
            Assert.IsFalse(game.CardManager.MoveCardToArea(enemy, JzWmFixture.Area(game, 1)),
                "受结附的角色不能移动");
            Assert.AreEqual(area, enemy.ZoneDetailId, "移动被拒后留在原地区");
            Assert.IsFalse(CombatManager.ParticipatedInCombat(enemy, 2, area),
                "受结附的角色不参与三项对抗");

            // ③ 附属离场后重新允许移动。
            game.ZoneManager.MoveToGraveyard(cage, 1);
            Assert.IsFalse(game.EffectEngine.IsHostLocked(enemy), "附属离场后解除锁定");
            Assert.IsTrue(game.CardManager.MoveCardToArea(enemy, JzWmFixture.Area(game, 1)),
                "解除后可以正常移动");
        }

        private static (GameInitializer Game, CardInstance Host, CardInstance Cage) PlayCageOnActionHost()
        {
            var game = BtFixture.Game();
            var host = JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM004_xiangweizhuanhuashi"));
            var cage = BtFixture.Hand(game, "WM096_hupoqiulong");
            foreach (var req in cage.PlayerTemplate.DomainLoyaltyRequirements)
                for (int i = 0; i < req.Amount; i++) JzWmFixture.Asset(game, 1, (CardColor)0, req.Domain);
            Assert.IsTrue(game.TurnManager.PlayCard(1, cage.UID, targetCardUid: host.UID));
            JzWmFixture.Settle(game);
            Assert.AreEqual(host, cage.AttachedTo);
            BtFixture.Action(game);
            return (game, host, cage);
        }

        [Scenario("SCN-WM096-HOST-ACTIVATION-COMMIT")]
        public void TestWM096_宿主同步行动拒绝扣费及入栈_离场后能实际发动()
        {
            var (game, host, cage) = PlayCageOnActionHost();
            game.PlayerManager.GrantTemporaryMana(1, 2);
            int mana = game.PlayerManager.GetAvailableMana(1);
            int version = host.VersionId;
            var ability = Effect(host, "WM004_2_QuickFlickerSelf");

            Assert.IsFalse(game.PlayerActionService.ActivateAbility(host, ability, null),
                "受结附的宿主经权威入口也不能发动");
            Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(1));
            Assert.IsTrue(game.StackManager.IsEmpty);

            game.ZoneManager.MoveToGraveyard(cage, 1);
            Assert.IsTrue(game.PlayerActionService.ActivateAbility(host, ability, null));
            Assert.AreEqual(mana - 2, game.PlayerManager.GetAvailableMana(1));
            JzWmFixture.Settle(game);
            Assert.AreNotEqual(version, host.VersionId, "解锁后实际完成闪烁");
        }

        [Scenario("SCN-WM096-HOST-ACTIVATION-CHOICE")]
        public void TestWM096_宿主异步行动拒绝开窗_离场后能弃牌并返回手牌()
        {
            var (game, host, cage) = PlayCageOnActionHost();
            var cost = BtFixture.Hand(game, "WM005_jiangongshijie");
            const string effectId = "WM004_3_QuickDiscardReturnSelf";
            var input = TestGateway.InstallAny(game, new PendingGateway());
            var router = new Script.Net.Godot.GodotIntentRouter(game.PlayerActionService, game.CardManager);
            string error = null;
            try
            {
                router.ActivateAbility(host.UID, effectId, null, requesterId: 1);
            }
            catch (System.InvalidOperationException e)
            {
                error = e.Message;
            }
            Assert.AreEqual("受结附影响：行动能力不能发动", error, "联机意图必须返回结附锁原因");
            Assert.AreEqual(0, input.PendingCount, "被拒意图不能发出弃牌代价窗");
            Assert.IsFalse(game.TurnManager.IsAtomicLocked);
            var attempt = game.TurnManager.ActivateAbilityWithChoicesAsync(1, host.UID, effectId, null, -1);
            Assert.AreEqual(0, input.PendingCount, "异步入口不能打开弃牌代价窗");
            Assert.IsTrue(attempt.IsCompleted);
            Assert.IsFalse(attempt.Result);
            Assert.AreEqual(CardZone.Hand, cost.CurrentZone);
            Assert.IsTrue(game.StackManager.IsEmpty);
            Assert.IsFalse(game.TurnManager.IsAtomicLocked);

            game.ZoneManager.MoveToGraveyard(cage, 1);
            var activation = game.TurnManager.ActivateAbilityWithChoicesAsync(1, host.UID, effectId, null, -1);
            var request = input.PendingRequestAt(0);
            Assert.IsNotNull(request);
            Assert.AreEqual(1, request.PlayerId);
            Assert.IsTrue(request.OptionUids.Contains(cost.UID));
            input.AnswerAt(0, cost.UID);
            Assert.IsTrue(activation.IsCompleted);
            Assert.IsTrue(activation.Result);
            Assert.AreEqual(CardZone.Graveyard, cost.CurrentZone);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Hand, host.CurrentZone);
            Assert.IsFalse(game.TurnManager.IsAtomicLocked);
        }

        [Scenario("SCN-WM090-NONASSET-BLOCKS-ESTABLISH")]
        public void TestWM090_非资产拒绝建立_普通手牌仍可建立()
        {
            var game = BtFixture.Game();
            var card = BtFixture.Hand(game, "WM090_chayezhanbufa");
            var normal = BtFixture.Hand(game, "WM085_maoshidezhaohuan");

            Assert.IsFalse(EstablishAssetEligibility.IsEligible(card), "客户端资格共享判据必须拒绝");
            Assert.IsFalse(game.PlayerActionService.EstablishAsset(1, card.UID), "权威入口必须拒绝");
            Assert.AreEqual(CardZone.Hand, card.CurrentZone);
            Assert.IsTrue(EstablishAssetEligibility.IsEligible(normal));
            Assert.IsTrue(game.PlayerActionService.EstablishAsset(1, normal.UID), "拒绝后仍可用本次建立额度");
            Assert.AreEqual(CardZone.AssetZone, normal.CurrentZone);
        }

        /// <summary>
        /// WM031-3/4「强制触发：本回合中当首次有指示物标志置于凌虐恶魔上时，
        /// 每位玩家各选择一个其所操控的角色，凌虐恶魔对这些角色各造成 1 点创伤」。
        ///
        /// 走真实卡 + 真实放标志 + 真实双席选择窗；同回合第二次放标志不再触发（每回合首次）。
        /// </summary>
        [Scenario("SCN-WM031-REAL-TRAUMA-SETTLEMENT")]
        [Scenario("SCN-WM031-EXCLUDES-COVERT-CHARACTERS")]
        public void TestWM031_真实标志触发后双方各选角色各受一点创伤且同回合只一次()
        {
            var game = JzWmFixture.Game();
            var demon = JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM031_lingnveemo"));
            var mine = JzWmFixture.Field(game, JzWmFixture.Probe("wm031-mine"), 1);
            var theirs = JzWmFixture.Field(game, JzWmFixture.Probe("wm031-theirs"), 2);
            var covert = JzWmFixture.Field(game, JzWmFixture.Probe("wm031-covert"), 2);
            covert.SetCovert(true);
            var transformedTemplate = JzWmFixture.Probe("wm031-transformed");
            transformedTemplate.CategoryFlag = CardCategory.Attachment;
            var transformed = JzWmFixture.Field(game, transformedTemplate, 2);
            transformed.ApplyFormOverride(CardCategory.Character, null, false, false, null);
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
            Assert.IsFalse(second.OptionUids.Contains(covert.UID), "暗藏者不是场上的正面角色");
            Assert.IsTrue(second.OptionUids.Contains(transformed.UID), "当前成为角色的正面牌有角色资格");
            input.AnswerAt(0, theirs.UID);
            JzWmFixture.Settle(game);

            Assert.AreEqual(1, mine.Trauma, "本方所选角色受 1 点创伤");
            Assert.AreEqual(1, theirs.Trauma, "敌方所选角色也受 1 点创伤");
            Assert.AreEqual(0, covert.Trauma);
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
            => AssertOwnCouncilAttachment("WM044_qingbaofenxizhongxin");

        [Scenario("SCN-WM094-REAL-ATTACH-COUNCIL")]
        public void TestWM094_真实结附本方秘社而敌方秘社被拒()
            => AssertOwnCouncilAttachment("WM094_linshizhihuibu");

        private static void AssertOwnCouncilAttachment(string attachmentUid)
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

            var attachment = BtFixture.Hand(game, attachmentUid);
            foreach (var req in attachment.PlayerTemplate.ColorLoyaltyRequirements)
                for (int i = 0; i < req.Amount; i++) JzWmFixture.Asset(game, 1, req.Color);
            game.PlayerManager.GrantTemporaryMana(1, 20);
            BtFixture.Action(game);   // 准备步骤下 PlayCard 一律被阶段门禁拒 ⇒ 先进行动步骤（否则断言假绿）

            // ① 「本方」秘社＝限制，敌方秘社必须是非法目标
            int mana = game.PlayerManager.GetAvailableMana(1);
            Assert.IsFalse(game.TurnManager.PlayCard(1, attachment.UID, targetCardUid: theirs.UID),
                "「结附于**本方**秘社」不能结附到敌方秘社");
            Assert.AreEqual(CardZone.Hand, attachment.CurrentZone, "被拒后仍留在手牌");
            Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(1), "非法目标不能扣费");
            Assert.IsTrue(game.StackManager.IsEmpty, "被拒后不得入栈");

            // ② 本方秘社：真实打出 ⇒ 结附，宿主关系记在秘社上
            Assert.IsTrue(game.TurnManager.PlayCard(1, attachment.UID, targetCardUid: mine.UID),
                "「结附于本方秘社」必须能结附到自己的秘社");
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AttachedZone, attachment.CurrentZone, "已结附在场");
            Assert.AreEqual(mine, attachment.AttachedTo, "附属记录本方秘社为宿主");
            Assert.IsTrue(mine.AttachedCards.Contains(attachment), "本方秘社记录该附属");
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

        // ==================== WM 五项对局反馈（2026-12-08） ====================

        /// <summary>
        /// 【WM041·2026-12-08 用户反馈】"本方另一张公开角色成功付费现身，WM041 没有放置【暴露】"。
        ///
        /// 判据：付费现身**视为打出卡牌**（规则书 07 §96、17.1.2）⇒ `OnCardPlayed` 的旁听者必须收到，
        /// 且事件卡按**现身之后**的资格读（公开）。四条分支一次钉死，避免"只修一个入口"：
        ///  ① 本方公开角色付费现身 ⇒ 恰好一次（【暴露】+1 且抓 1 张）；
        ///  ② 对方公开角色付费现身 ⇒ 本方不触发（`EventCardRelation="本方"`）；
        ///  ③ 本方非公开角色付费现身 ⇒ 不触发（`EventCardMustBePublic`）；
        ///  ④ 普通暗藏部署（`DeployCovert`）不是打出 ⇒ 不触发。
        /// </summary>
        [Scenario("SCN-WM041-PAID-REVEAL-COUNTS-AS-PLAY")]
        public void TestWM041_付费公开角色现身恰好触发一次()
        {
            // ① 本方公开角色
            var (game, role) = CovertRoleWithWatcher("WM013_zhihuichejiubao", 1);
            int exposed = CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Exposed);
            int hand = game.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count;
            Assert.IsTrue(game.TurnManager.RevealCovert(1, role.UID), "前置：公开牌已由效果形式暗藏，能付费现身");
            JzWmFixture.Settle(game);
            Assert.IsFalse(role.IsCovert);
            Assert.IsTrue(role.HasPublicKeyword, "现身后读到的是**现身后**的公开资格");
            Assert.AreEqual(exposed + 1, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Exposed),
                "本方公开角色付费现身应恰好触发一次（重复广播会变 +2）");
            Assert.AreEqual(hand + 1, game.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count,
                "同一条效果的第二个动作：抓一张牌");

            // ② 对方公开角色（本方 WM041 不该旁听）
            var (foeGame, foeRole) = CovertRoleWithWatcher("WM013_zhihuichejiubao", 2);
            int foeExposed = CouncilMarks.CountFor(foeGame.ZoneManager, 1, CouncilMarks.Exposed);
            Assert.IsTrue(foeGame.TurnManager.RevealCovert(2, foeRole.UID), "前置：对手也能付费现身");
            JzWmFixture.Settle(foeGame);
            Assert.AreEqual(foeExposed, CouncilMarks.CountFor(foeGame.ZoneManager, 1, CouncilMarks.Exposed),
                "「当你打出」只认本方打出的牌，敌方现身不触发");

            // ③ 本方非公开角色
            var (plainGame, plainRole) = CovertRoleWithWatcher("WM004_xiangweizhuanhuashi", 1);
            Assert.IsFalse(plainRole.HasPublicKeyword, "前置：这张不是公开角色");
            int plainExposed = CouncilMarks.CountFor(plainGame.ZoneManager, 1, CouncilMarks.Exposed);
            Assert.IsTrue(plainGame.TurnManager.RevealCovert(1, plainRole.UID), "前置：非公开角色同样能付费现身");
            JzWmFixture.Settle(plainGame);
            Assert.AreEqual(plainExposed, CouncilMarks.CountFor(plainGame.ZoneManager, 1, CouncilMarks.Exposed),
                "公开门禁：非公开角色现身不触发");

            // ④ 普通暗藏部署：不是打出，不得触发
            var deployGame = BtFixture.Game();
            JzWmFixture.Field(deployGame, JzWmFixture.Load("WM", "WM041_aerfaxiansheng"));
            var deployed = BtFixture.Hand(deployGame, "WM004_xiangweizhuanhuashi");
            JzWmFixture.Settle(deployGame);
            BtFixture.Action(deployGame);
            deployGame.PlayerManager.GrantTemporaryMana(1, 6);
            int deployExposed = CouncilMarks.CountFor(deployGame.ZoneManager, 1, CouncilMarks.Exposed);
            Assert.IsTrue(deployGame.TurnManager.DeployCovert(1, deployed.UID, JzWmFixture.Area(deployGame)),
                "前置：暗藏部署成立");
            JzWmFixture.Settle(deployGame);
            Assert.IsTrue(deployed.IsCovert);
            Assert.AreEqual(deployExposed, CouncilMarks.CountFor(deployGame.ZoneManager, 1, CouncilMarks.Exposed),
                "派遣暗藏不是「打出」，不触发旁听");
        }

        /// <summary>
        /// 【WM041·2026-12-08】对照组：**普通打出**同一张公开角色也必须恰好触发一次。
        ///
        /// 台账里 `SCN-WM041-PLAY-ACTIVE-PUBLIC` 早已登记却没有用例（受管场景缺口）。
        /// 没有这条对照，"付费现身补广播"若把 `PlayCard` 也带上就会变成 +2，
        /// 而现身那条用例仍然只看到 +1 ⇒ 红绿都不成立。
        /// </summary>
        [Scenario("SCN-WM041-PLAY-ACTIVE-PUBLIC")]
        public void TestWM041_普通打出公开角色恰好触发一次()
        {
            var (game, role, area) = PlayablePublicRole(1);
            int exposed = CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Exposed);
            int hand = game.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count;
            Assert.IsTrue(game.TurnManager.PlayCard(1, role.UID, area, freePlay: true),
                "前置：公开角色能正面打出");
            JzWmFixture.Settle(game);
            Assert.IsFalse(role.IsCovert);
            Assert.AreEqual(CardZone.AreaZone, role.CurrentZone);
            Assert.AreEqual(exposed + 1, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Exposed),
                "普通打出公开角色应恰好触发一次（重复广播会变 +2）");
            Assert.AreEqual(hand, game.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count,
                "第二个动作抓一张：打出的那张离手 -1、抓牌 +1 ⇒ 手牌净数不变");
            Assert.IsFalse(game.ZoneManager.GetZoneCards(CardZone.Hand, 1).Contains(role), "打出的那张已离手");
        }

        [Scenario("SCN-WM041-PLAY-ACTIVE-PUBLIC")]
        public void TestWM041_操控死尸让公开角色正面进场不算打出()
        {
            var (game, role, area) = PlayablePublicRole(1);
            game.ZoneManager.MoveToGraveyard(role, 1);
            var spell = BtFixture.Hand(game, "JC133_caokongsishi");
            int exposed = CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Exposed);
            int hand = game.TurnManager.GetHandOf(1).Count;
            Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID,
                multiChoices: new[] { TargetChoice.Area(area), TargetChoice.Card(role.UID) }));
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone);
            Assert.AreEqual(CardZone.AreaZone, role.CurrentZone);
            Assert.AreEqual(area, role.ZoneDetailId);
            Assert.IsFalse(role.IsCovert);
            Assert.IsTrue(role.HasPublicKeyword);
            Assert.AreEqual(exposed, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Exposed));
            Assert.AreEqual(hand - 1, game.TurnManager.GetHandOf(1).Count, "只消耗操控死尸，不因置入角色抓牌");
        }

        [Scenario("SCN-WM041-EFFECT-REVEAL-COUNTS-AS-PLAY")]
        public void TestWM041_临时征召使本方公开角色现身也恰好触发一次()
        {
            foreach (var (templateUid, expected) in new[]
            {
                ("WM013_zhihuichejiubao", 1),
                ("WM004_xiangweizhuanhuashi", 0),
            })
            {
                var (game, role) = CovertRoleWithWatcher(templateUid, 1);
                var spell = game.CardManager.CreateCardInstance(JzWmFixture.Load("XQ", "XQ009_linshizhengzhao"), 1);
                game.ZoneManager.MoveToHand(spell, 1);
                foreach (var req in spell.PlayerTemplate.ColorLoyaltyRequirements)
                    for (int i = 0; i < req.Amount; i++) JzWmFixture.Asset(game, 1, req.Color);
                foreach (var req in spell.PlayerTemplate.DomainLoyaltyRequirements)
                    for (int i = 0; i < req.Amount; i++) JzWmFixture.Asset(game, 1, (CardColor)0, req.Domain);
                var drawn = game.TurnManager.PeekDeckOf(1, 1).Single();
                int exposed = CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Exposed);
                string area = role.ZoneDetailId;
                Assert.IsTrue(game.PlayerActionService.PlayCard(1, spell.UID, targetCardUid: role.UID), "打出实卡临时征召");
                Assert.IsTrue(role.IsCovert, "临时征召还没结算时该角色仍暗藏");
                Assert.AreEqual(exposed, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Exposed));
                JzWmFixture.Settle(game);

                Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone);
                Assert.AreEqual(CardZone.AreaZone, role.CurrentZone);
                Assert.AreEqual(area, role.ZoneDetailId, "效果现身的角色仍在原地区");
                Assert.IsFalse(role.IsCovert, "效果实际使暗藏角色翻面");
                Assert.AreEqual(expected > 0, role.HasPublicKeyword, "按翻面后的公开状态判定");
                Assert.AreEqual(exposed + expected, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Exposed),
                    "仅公开角色的效果现身触发一次");
                Assert.AreEqual(expected > 0 ? CardZone.Hand : CardZone.Deck, drawn.CurrentZone,
                    "仅当 WM041 收集时抓预定的库顶牌");
            }
        }

        /// <summary>本方场上有 WM041（旁听者），另造一张公开角色在手牌，可在本地区**正面打出**（对照组）。</summary>
        private static (GameInitializer Game, CardInstance Role, string AreaUid) PlayablePublicRole(int seat)
        {
            var game = BtFixture.Game();
            JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM041_aerfaxiansheng"), 1);
            var role = BtFixture.Hand(game, "WM013_zhihuichejiubao", seat);
            JzWmFixture.Settle(game);
            BtFixture.Action(game);
            foreach (var req in role.PlayerTemplate.ColorLoyaltyRequirements)
                for (int i = 0; i < req.Amount; i++) JzWmFixture.Asset(game, seat, req.Color);
            foreach (var req in role.PlayerTemplate.DomainLoyaltyRequirements)
                for (int i = 0; i < req.Amount; i++) JzWmFixture.Asset(game, seat, (CardColor)0, req.Domain);
            game.PlayerManager.GrantTemporaryMana(seat, 20);
            game.TurnManager.PriorityPlayerId = seat;
            return (game, role, JzWmFixture.Area(game));
        }

        /// <summary>本方场上有 WM041（旁听者），另造一张指定卡以暗藏状态落在该座位地区。</summary>
        private static (GameInitializer Game, CardInstance Role) CovertRoleWithWatcher(string uid, int seat)
        {
            var game = BtFixture.Game();
            JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM041_aerfaxiansheng"), 1);
            var role = BtFixture.Hand(game, uid, seat);
            role.SetCovert(true);
            game.ZoneManager.MoveToArea(role, JzWmFixture.Area(game), seat);
            JzWmFixture.Settle(game);
            BtFixture.Action(game);
            // 现身与正面打出**同一份忠诚需求**（规则书 07 §96）⇒ 资产必须补齐，否则被忠诚门禁拒。
            foreach (var req in role.PlayerTemplate.ColorLoyaltyRequirements)
                for (int i = 0; i < req.Amount; i++) JzWmFixture.Asset(game, seat, req.Color);
            foreach (var req in role.PlayerTemplate.DomainLoyaltyRequirements)
                for (int i = 0; i < req.Amount; i++) JzWmFixture.Asset(game, seat, (CardColor)0, req.Domain);
            game.TurnManager.PriorityPlayerId = seat;      // 现身只要求优先权
            game.PlayerManager.GrantTemporaryMana(seat, 6);
            return (game, role);
        }

        /// <summary>
        /// 【WM050·2026-12-08 用户裁定】"角色卡只有**正面在场**时，才能供其他卡监听或取值；
        /// 暗藏者的印刷或授予子类别均不能满足此类场上条件"。
        ///
        /// 旧探针把"暗藏梦境也给三项收益"写成通过条件（错误行为被固化）。这里按裁定反转：
        ///  ① 本方暗藏部署到本地区 ⇒ 不给；
        ///  ② 对手从外地区暗藏部署后跨区进入本地区 ⇒ 也不给（卡文没写"本方"，资格只看向朝）；
        ///  ③ 同一张牌现身后 ⇒ 立刻给（三项一起）；
        ///  ④ 异地区的正面梦境 ⇒ 不给；
        ///  ⑤ 重新暗藏 / 离区 ⇒ 立刻撤销。
        /// </summary>
        [Scenario("SCN-WM050-COVERT-DREAM-DOES-NOT-QUALIFY")]
        [Scenario("SCN-WM050-DREAM-GRANTS-SEAT-PROJECTION")]
        public void TestWM050_暗藏梦境不满足本地区梦境前提_现身后立即生效()
        {
            var game = BtFixture.Game();
            var high = JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM050_gaowenkaersen"));
            var dream = BtFixture.Hand(game, "WM066_yuanchumuzhebeilasikesi");
            Script.IO.CardTemplateLookup.RegisterTemplate(high.PlayerTemplate);
            var firstSeatCards = OwnFixture(new Script.Net.Godot.NetClientCardManager());
            var secondSeatCards = OwnFixture(new Script.Net.Godot.NetClientCardManager());
            var seats = new[]
            {
                (1, new SnapshotStreamState(), new SnapshotStreamAssembler(), firstSeatCards),
                (2, new SnapshotStreamState(), new SnapshotStreamAssembler(), secondSeatCards),
            };

            void AssertSeatGrants(bool grantsActive, bool fullSnapshot = false)
            {
                var full = game.BuildSnapshot();
                foreach (var (viewer, sender, receiver, clientCards) in seats)
                {
                    string wire = sender.BuildWire(SnapshotFilter.ForPlayer(full, viewer));
                    Assert.AreEqual(fullSnapshot, SnapshotStreamAssembler.IsFullSnapshot(wire), $"座位{viewer}的快照类型");
                    Assert.IsTrue(receiver.TryAccept(wire, out var snapshot), $"座位{viewer}应可载入快照：{receiver.LastError}");
                    var projected = snapshot.Zones.Single(card => card.Uid == high.UID);
                    Assert.AreEqual(CardZone.AreaZone, projected.Zone);
                    Assert.AreEqual(high.ZoneDetailId, projected.ZoneDetailId);
                    Assert.IsFalse(projected.IsHidden || projected.IsCovert, $"座位{viewer}可见正面高文");

                    var clientCard = clientCards.RebuildFromRef(projected);
                    Assert.IsNotNull(clientCard, $"座位{viewer}可重建正面高文");
                    Assert.AreEqual(grantsActive, clientCard.HasActiveKeyword("声望"), $"座位{viewer}声望");
                    Assert.AreEqual(grantsActive, clientCard.HasActiveKeyword("屏障"), $"座位{viewer}屏障");
                    Assert.AreEqual(grantsActive, clientCard.HasMagicDomain(MagicDomain.Divine), $"座位{viewer}【圣】");
                    Assert.AreEqual(grantsActive && viewer != high.ControllerId, TargetValidity.IsBarrierBlocking(clientCard, viewer),
                        $"座位{viewer}按敌我判断屏障的目标限制");
                }
            }

            JzWmFixture.Settle(game);
            Assert.IsFalse(high.HasActiveKeyword("屏障"), "前置：三条前提都不成立");
            BtFixture.Action(game);
            game.PlayerManager.GrantTemporaryMana(1, 6);

            // ① 本方暗藏部署到本地区
            Assert.IsTrue(game.TurnManager.DeployCovert(1, dream.UID, high.ZoneDetailId));
            Assert.IsTrue(dream.IsCovert);
            Assert.IsTrue(dream.HasSubCategory("梦境"), "印刷子类别仍在");
            Assert.IsFalse(high.HasActiveKeyword("屏障"), "暗藏者的子类别不满足「本地区有梦境」");
            Assert.IsFalse(high.HasActiveKeyword("声望"));
            Assert.IsFalse(high.HasMagicDomain(MagicDomain.Divine), "【圣】同样不给");

            // ② 对手跨区暗藏进入本地区
            var foeDream = BtFixture.Hand(game, "WM066_yuanchumuzhebeilasikesi", 2);
            foeDream.SetCovert(true);
            game.ZoneManager.MoveToArea(foeDream, JzWmFixture.Area(game, 1), 2);
            JzWmFixture.Settle(game);
            Assert.IsFalse(high.HasActiveKeyword("屏障"), "异区暗藏不成立");
            game.ZoneManager.MoveToArea(foeDream, high.ZoneDetailId, 2);   // 场内换区（不翻面）
            JzWmFixture.Settle(game);
            Assert.IsTrue(foeDream.IsCovert && foeDream.ZoneDetailId == high.ZoneDetailId);
            Assert.IsFalse(high.HasActiveKeyword("屏障"), "对手的暗藏梦境进入本地区也不成立");
            AssertSeatGrants(false, fullSnapshot: true);

            // ③ 现身后立即生效
            Assert.IsTrue(game.TurnManager.RevealCovert(1, dream.UID));
            JzWmFixture.Settle(game);
            Assert.IsFalse(dream.IsCovert, "前置：已现身");
            Assert.IsTrue(high.HasActiveKeyword("屏障"), "同一地区的**正面**梦境 ⇒ 立即获得屏障");
            Assert.IsTrue(high.HasActiveKeyword("声望"), "同时获得声望");
            Assert.IsTrue(high.HasMagicDomain(MagicDomain.Divine), "以及【圣】");
            AssertSeatGrants(true);

            // ④ 异地区的正面梦境不给（把高文自己挪到没有梦境牌的另一个地区）
            game.ZoneManager.MoveToArea(high, JzWmFixture.Area(game, 1), 1);
            JzWmFixture.Settle(game);
            Assert.IsFalse(high.HasActiveKeyword("屏障"), "异区正面梦境不成立");
            Assert.IsFalse(high.HasActiveKeyword("声望"));
            Assert.IsFalse(high.HasMagicDomain(MagicDomain.Divine));
            AssertSeatGrants(false);

            // ⑤ 回本地区 ⇒ 恢复；重新暗藏 ⇒ 立即撤销
            game.ZoneManager.MoveToArea(high, dream.ZoneDetailId, 1);
            JzWmFixture.Settle(game);
            Assert.IsTrue(high.HasActiveKeyword("屏障"), "回到有正面梦境的地区 ⇒ 恢复");
            Assert.IsTrue(high.HasActiveKeyword("声望"));
            Assert.IsTrue(high.HasMagicDomain(MagicDomain.Divine));
            AssertSeatGrants(true);
            var pursuit = BtFixture.Hand(game, "JC063_jingchezhuibu");
            BtFixture.Action(game);
            Assert.IsTrue(game.TurnManager.PlayCard(1, pursuit.UID, targetCardUid: dream.UID, modeIndex: 0),
                "警车追捕选择「将目标角色潜伏」");
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Graveyard, pursuit.CurrentZone);
            Assert.IsTrue(dream.IsCovert);
            Assert.IsFalse(high.HasActiveKeyword("屏障"), "同一张牌重新暗藏 ⇒ 立即撤销");
            Assert.IsFalse(high.HasActiveKeyword("声望"));
            Assert.IsFalse(high.HasMagicDomain(MagicDomain.Divine));
            AssertSeatGrants(false);
        }

        /// <summary>
        /// 【WM052·2026-12-08 用户反馈】"联机路由接受空地区意图，客户端可用目标列表为空"。
        ///
        /// 判据（共享目标查询与权威打出入口必须同解）：
        ///  · `NeedsAreaTarget` ⇒ `GetRequiresTarget()==true` 且 `GetAllowedTargets()` 含 `Area`；
        ///  · 空/无效地区在**扣费、移牌、入栈之前**被拒，并回传原因；
        ///  · 合法地区：真实入口一路走完（选区 → 选手中角色 → 展示 → 暗藏落地）。
        /// </summary>
        [Scenario("SCN-WM052-AREA-REQUIRED")]
        public void TestWM052_空地区意图被拒_合法地区完成展示与暗藏()
        {
            var game = BtFixture.Game();
            var spell = BtFixture.Hand(game, "WM052_yinju");
            var character = BtFixture.Hand(game, "WM003_qianjimiaoli");
            JzWmFixture.Settle(game);
            BtFixture.Action(game);
            // 手牌里可能还有别的角色牌（开局调度留下的），指定"展示这一张"，否则网关按首个候选回答。
            TestGateway.Install(game, new AutoAnswerGateway { PreferUid = character.UID });

            Assert.IsTrue(spell.PlayerTemplate.GetRequiresTarget(), "打出必须选目标（地区）");
            Assert.IsTrue(spell.PlayerTemplate.GetAllowedTargets().Contains(TargetKind.Area),
                "客户端允许的目标大类必须含地区（否则候选为空、玩家无从选择）");

            var router = new Script.Net.Godot.GodotIntentRouter(game.PlayerActionService, game.CardManager);
            int mana = game.PlayerManager.GetAvailableMana(1);
            string removedArea = JzWmFixture.Area(game, 1);
            game.AreaManager.UnregisterArea(removedArea);
            foreach (string invalidArea in new[] { "", removedArea })
            {
                Assert.IsFalse(router.PlayCard(1, spell.UID, invalidArea, "", out var rejection),
                    "空地区或已离场的地区必须拒绝");
                Assert.IsFalse(string.IsNullOrEmpty(rejection), "必须回传具体原因");
                Assert.AreEqual(CardZone.Hand, spell.CurrentZone, "被拒后仍在手牌");
                Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(1), "被拒不得扣费");
                Assert.IsTrue(game.StackManager.IsEmpty, "被拒不得入栈");
            }

            // 合法地区：真实入口走完
            string area = JzWmFixture.Area(game);
            Assert.IsTrue(router.PlayCard(1, spell.UID, area, "", out var error), error);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone, "事务结算后送墓");
            Assert.AreEqual(CardZone.AreaZone, character.CurrentZone, "展示的**角色牌**以暗藏状态落地");
            Assert.AreEqual(area, character.ZoneDetailId, "落在玩家指定的目标地区");
            Assert.IsTrue(character.IsCovert, "以暗藏者状态进入（不是正面角色）");
        }

        [Scenario("SCN-WM052-ATOMIC-ANNOUNCEMENT-CANCEL")]
        public void TestWM052_宣告选择持锁且取消不付费_确认后才入栈()
        {
            var game = BtFixture.Game();
            var spell = BtFixture.Hand(game, "WM052_yinju");
            var spared = BtFixture.Hand(game, "WM004_xiangweizhuanhuashi");
            var chosen = BtFixture.Hand(game, "WM003_qianjimiaoli");
            JzWmFixture.Settle(game);
            BtFixture.Action(game);
            var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendInspect = true });
            var router = new Script.Net.Godot.GodotIntentRouter(game.PlayerActionService, game.CardManager);
            string area = JzWmFixture.Area(game, 1);
            int mana = game.PlayerManager.GetAvailableMana(1);

            Assert.IsTrue(router.PlayCard(1, spell.UID, area, null, out var error), error);
            AssertPendingAnnouncement();
            gateway.CancelAt(0);
            Assert.AreEqual(CardZone.Hand, spell.CurrentZone);
            Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(1));
            Assert.IsTrue(game.StackManager.IsEmpty);
            Assert.IsFalse(game.TurnManager.IsAtomicLocked, "取消宣告时释放全部锁");

            Assert.IsTrue(router.PlayCard(1, spell.UID, area, null, out error), error);
            AssertPendingAnnouncement();
            gateway.AnswerAt(0, chosen.UID);
            Assert.IsFalse(game.TurnManager.IsAtomicLocked, "提交已完成，进入响应窗口");
            Assert.AreEqual(0, gateway.PendingCount);
            Assert.AreEqual(spell.UID, game.StackManager.Top?.SourceCardUid);
            Assert.AreEqual(area, game.StackManager.Top?.TargetAreaId);
            Assert.AreEqual(mana - spell.PlayerTemplate.Cost, game.PlayerManager.GetAvailableMana(1));
            Assert.AreEqual(CardZone.Stack, spell.CurrentZone);
            Assert.AreEqual(CardZone.Hand, chosen.CurrentZone);
            var opposingView = game.BuildSnapshotFor(2);
            Assert.IsFalse(opposingView.RevealLog.Any(reveal => reveal.Card.Uid == chosen.UID), "进入响应窗时所选手牌尚未公开");
            Assert.IsFalse(opposingView.Stack.Any(entry => entry.Targets.Any(target => target.CardUid == chosen.UID)), "所选手牌不是公开目标");

            JzWmFixture.Invoke(game, "ResolveStackTop");
            var display = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.InspectCards, display?.RequestKind);
            Assert.AreEqual(2, display.PlayerId);
            Assert.AreEqual(chosen.UID, display.OptionUids.Single());
            Assert.AreEqual(CardZone.Stack, spell.CurrentZone, "展示确认期间保留结算条目");
            Assert.AreEqual(CardZone.Hand, chosen.CurrentZone);
            gateway.CancelAt(0);
            Assert.AreEqual(mana - spell.PlayerTemplate.Cost, game.PlayerManager.GetAvailableMana(1),
                "对手关闭结算展示属于已阅确认，不能取消已付费的宣告");
            Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone);
            Assert.AreEqual(CardZone.AreaZone, chosen.CurrentZone);
            Assert.AreEqual(area, chosen.ZoneDetailId);
            Assert.IsTrue(chosen.IsCovert);
            Assert.AreEqual(CardZone.Hand, spared.CurrentZone);
            Assert.AreEqual(2, gateway.CountOf(ChoiceRequest.Kind.SelectHandCard), "每次宣告只选择一次手牌，结算不重选");
            Assert.IsFalse(game.TurnManager.IsAtomicLocked);

            void AssertPendingAnnouncement()
            {
                Assert.AreEqual(1, gateway.PendingCount, "宣告在入栈前等待实际选牌");
                var request = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.SelectHandCard, request.RequestKind);
                Assert.IsFalse(request.ForceChoice, "宣告选择允许取消");
                Assert.AreEqual(1, request.PlayerId);
                Assert.IsTrue(request.OptionUids.Contains(chosen.UID) && request.OptionUids.Contains(spared.UID));
                Assert.IsTrue(game.TurnManager.IsAtomicLocked);
                Assert.IsTrue(game.StackManager.IsEmpty);
                Assert.AreEqual(CardZone.Hand, spell.CurrentZone);
                Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(1), "完成宣告前未付费");
            }
        }

        [Scenario("SCN-WM052-ANNOUNCED-CARD-IDENTITY")]
        public void TestWM052_无网关也先锁定手牌_响应期间变版则不改选()
        {
            var game = BtFixture.Game();
            game.SetInputGateway(null);
            foreach (var card in game.TurnManager.GetHandOf(1)) game.ZoneManager.MoveToGraveyard(card, 1);
            var spell = BtFixture.Hand(game, "WM052_yinju");
            var selected = BtFixture.Hand(game, "WM003_qianjimiaoli");
            var spared = BtFixture.Hand(game, "WM004_xiangweizhuanhuashi");
            JzWmFixture.Settle(game);
            BtFixture.Action(game);
            string area = JzWmFixture.Area(game);

            Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID, area), "无网关权威入口仍可宣告合法选择");
            Assert.AreEqual(spell.UID, game.StackManager.Top?.SourceCardUid);
            Assert.AreEqual(selected.UID, game.StackManager.Top?.HandPlacementChoice?.Uid,
                "无网关的确定性候选在入栈之前固定");
            int version = selected.VersionId;
            game.ZoneManager.MoveToGraveyard(selected, 1);
            game.ZoneManager.MoveToHand(selected, 1);
            Assert.AreNotEqual(version, selected.VersionId);
            JzWmFixture.Settle(game);

            Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone);
            Assert.AreEqual(CardZone.Hand, selected.CurrentZone, "响应结束后原手牌身份已失效");
            Assert.AreEqual(CardZone.Hand, spared.CurrentZone, "结算时不能改选另一张手牌");
            Assert.AreEqual(0, game.BuildSnapshot().RevealLog.Count, "没有展示变版后的卡");
        }

        /// <summary>
        /// 【WM066·2026-12-08 用户裁定】"版本号更新时应清除横置、临时状态和指示物"。
        ///
        /// 封印＝离场进封印区（必升版），但 `MoveToSealedZone` 漏了其它入区路径都有的那次
        /// `ResetToBaseState` ⇒ 权威实例带着横置/屏障/指示物进封印区（旧探针实测：权威仍横置，
        /// 客户端两席只是照投影显示，所以"给背面占位补传横置"是**错方向**，已撤销）。
        /// 同时钉住既有例外：地区内翻面**只保留横置**，不改既有清理。
        /// </summary>
        [Scenario("SCN-WM066-SEAL-VERSION-CLEANUP")]
        public void TestWM066_封印升版清除横置临时状态与指示物()
        {
            foreach (bool faceDown in new[] { false, true })
            {
                var game = BtFixture.Game();
                var host = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC125_wuzhiluren"));
                var sealee = JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM066_yuanchumuzhebeilasikesi"));
                JzWmFixture.Settle(game);
                sealee.SetTapped(true);
                sealee.SetGuard(true);
                game.CardManager.AddCounter(sealee, "锁定标志", 1);
                int version = sealee.VersionId;

                Assert.IsTrue(game.TurnManager.SealCard(sealee, host, faceDown));
                JzWmFixture.Settle(game);
                Assert.AreEqual(CardZone.SealedZone, sealee.CurrentZone);
                Assert.AreNotEqual(version, sealee.VersionId, "进封印区必然升版");
                Assert.IsFalse(sealee.IsTapped, "升版 ⇒ 清除横置（正面/背面都一样）");
                Assert.IsFalse(sealee.HasGuard, "临时状态（屏障）一并清除");
                Assert.AreEqual(0, sealee.Counters.Count, "指示物清除");
                Assert.IsTrue(sealee.IsSeal, "封印标记本身必须保留");
                Assert.AreEqual(faceDown, sealee.IsSealedFaceDown, "正/背面必须保留");
                Assert.AreEqual(host, sealee.SealedBy, "封印宿主关系必须保留");
                Assert.IsTrue(host.SealedCards.Contains(sealee));

                // 两席**完整快照**必须反映权威状态。对手侧是匿名封印占位（`SnapshotFilter` 的披露边界），
                // 它本就不携带横置 —— 这是预期，不是缺陷（工单已撤销"给背面占位补传横置"的方案）。
                var full = game.ZoneManager.ToSnapshot();
                foreach (int viewer in new[] { 1, 2 })
                {
                    var refs = Script.Net.SnapshotFilter.FilterZonesForViewer(full, viewer)
                        .Where(z => z != null && z.Zone == CardZone.SealedZone).ToList();
                    Assert.AreEqual(1, refs.Count, $"座位{viewer}视角：封印区应恰有 1 条");
                    Assert.IsFalse(refs[0].IsTapped, $"座位{viewer}视角：封印区条目不得带横置");
                }
                // 同一张牌**重新收取快照**：再收一次不得把清理结果改回去（幂等）。
                var again = game.ZoneManager.ToSnapshot()
                    .Where(z => z != null && z.Uid == sealee.UID).ToList();
                Assert.AreEqual(1, again.Count, "重新收取快照仍能看到这张牌");
                Assert.IsFalse(again[0].IsTapped, "重新收取快照仍是未横置");
                Assert.IsFalse(sealee.IsTapped);
            }

            // 未横置输入 ⇒ 仍未横置（清理不得顺手改成别的姿态）
            var idleGame = BtFixture.Game();
            var idleHost = JzWmFixture.Field(idleGame, JzWmFixture.Load("JC", "JC125_wuzhiluren"));
            var idleSealee = JzWmFixture.Field(idleGame, JzWmFixture.Load("WM", "WM066_yuanchumuzhebeilasikesi"));
            JzWmFixture.Settle(idleGame);
            Assert.IsFalse(idleSealee.IsTapped, "前置：未横置输入");
            Assert.IsTrue(idleGame.TurnManager.SealCard(idleSealee, idleHost, false));
            JzWmFixture.Settle(idleGame);
            Assert.IsFalse(idleSealee.IsTapped, "未横置输入 ⇒ 仍未横置");

            // 另一个封印调用方（`SealCardToArea`）同样必须接上既有清理
            var areaGame = BtFixture.Game();
            var areaHost = JzWmFixture.Field(areaGame, JzWmFixture.Load("WM", "WM066_yuanchumuzhebeilasikesi"));
            var areaSealee = JzWmFixture.Field(areaGame, JzWmFixture.Load("JC", "JC125_wuzhiluren"));
            JzWmFixture.Settle(areaGame);
            areaSealee.SetTapped(true);
            areaSealee.SetGuard(true);
            areaGame.CardManager.AddCounter(areaSealee, "锁定标志", 1);
            Assert.IsTrue(areaGame.TurnManager.SealCardToArea(areaSealee, JzWmFixture.Area(areaGame)),
                "前置：封印在地区成立");
            JzWmFixture.Settle(areaGame);
            Assert.AreEqual(CardZone.SealedZone, areaSealee.CurrentZone);
            Assert.IsFalse(areaSealee.IsTapped, "封印在地区同样升版清理横置");
            Assert.IsFalse(areaSealee.HasGuard, "封印在地区同样清除临时状态");
            Assert.AreEqual(0, areaSealee.Counters.Count, "封印在地区同样清除指示物");
            Assert.IsTrue(areaHost.SealedCards.Contains(areaSealee) || areaSealee.IsSeal,
                "封印关系与标记保留");

            // 既有例外不得被本次修复波及：地区内翻面只保留横置，其余清理照旧（不经过封印入口）
            var flipGame = BtFixture.Game();
            var tapped = JzWmFixture.Field(flipGame, JzWmFixture.Load("WM", "WM066_yuanchumuzhebeilasikesi"));
            tapped.SetTapped(true);
            tapped.SetCovert(true);
            Assert.IsTrue(tapped.IsTapped, "翻面属于例外：横置姿态保留");
            tapped.SetCovert(false);
            Assert.IsTrue(tapped.IsTapped, "背→正同样保留横置（付费现身经堆叠回地区也走这条）");
        }
    }
}
