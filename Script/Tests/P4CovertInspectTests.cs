using System;
using System.Collections.Generic;
using System.Linq;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;
using Script.Net.Godot;

namespace Script.Tests
{
    /// <summary>
    /// 【JC057 监控员②·持续可见性授权】＋【鼠标悬浮预览】的可见性判定。
    ///
    /// 卡文：「持续：**只要监控员未横置，你可以随时检视本地区的任一暗藏者**。」
    /// 用户 2026-09 口径（本轮答复）：
    ///  · **所有可见卡**鼠标悬浮都弹"整张卡图"的悬浮 UI；
    ///  · **自己的暗藏者**也按同样方式弹；
    ///  · **正常情况下**悬浮在**对手的暗藏者**或**手牌**上**不弹**；
    ///  · **但**若（查看者有一张）**JC057 在场且未横置**，悬浮**它所在地区的敌方暗藏者**时**可以弹**（显示卡图）。
    ///
    /// 判定单一真相源＝`CovertInspectRule.CanViewerSeeCardFace`（静态纯函数：读卡面印刷规则 ＋ 实例态，
    /// 单机/联机客户端/服务端同解，不依赖 EffectEngine 实例）；"随时检视"这种**不经过效果结算**的查看通道
    /// 由 UI 悬浮预览承担（`CardUI` → `CardPreviewBus` → `CardHoverPreview`）。
    /// </summary>
    public class P4CovertInspectTests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/JC/";

        private static GameInitializer NewGame(int areas = 2)
        {
            var game = new GameInitializer { DebugSeed = 570 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            return game;
        }

        private static PlayerCardData Load(string fileName)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(Dir + fileName + ".tres");
            if (tmpl != null) CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static PlayerCardData Probe(string uid, CardCategory category = CardCategory.Character)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = 0,
                CategoryFlag = category, Defense = category == CardCategory.Character ? 5 : -1,
            };
            tmpl._effectsInjected = true;
            return tmpl;
        }

        private static EffectData FindEffect(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        /// <summary>把一个暗藏者放到某地区（`IsCovert=true` = 背面朝上）。</summary>
        private static CardInstance CovertOnField(GameInitializer game, int ownerId, string area, string uid)
        {
            var card = game.CardManager.CreateCardInstance(Probe(uid), ownerId);
            game.ZoneManager.MoveToArea(card, area, ownerId);
            card.SetCovert(true);
            return card;
        }

        // ==================== ① 结构：JC057 声明了"随时检视本地区任暗藏者"的持续静止规则 ====================

        public void TestJC057_结构()
        {
            var tmpl = Load("JC057_jiankongyuan");

            var inspect = FindEffect(tmpl, "JC057_1_InspectTargetPlayerHand");
            Assert.IsNotNull(inspect, "JC057 ①：现身触发检视目标玩家手牌");
            Assert.AreEqual(EffectTiming.UncoverTrigger, inspect.Timing, "现身触发");
            Assert.AreEqual(TargetKind.Player, inspect.Target.Kind, "目标＝玩家");
            Assert.AreEqual(ActionVerb.Inspect, inspect.Actions[0].Verb, "动作＝检视");

            var cont = FindEffect(tmpl, "JC057_2_InspectLocalCovertAnyTime");
            Assert.IsNotNull(cont, "JC057 ②：持续随时检视本地区任一暗藏者");
            Assert.AreEqual(EffectTiming.Static, cont.Timing, "静止规则（持续生效，不结算）");
            Assert.AreEqual(ZoneScope.AreaZone, cont.Scope, "在争夺区生效");
            Assert.IsNotNull(cont.PrereqSpec, "有前提声明");
            Assert.AreEqual(PrereqKind.SelfUntapped, cont.PrereqSpec.Kind, "前提＝来源**未横置**");
            Assert.AreEqual(1, cont.StaticEffects.Count, "一条静止规则");
            Assert.AreEqual(StaticKind.AllowInspectLocalCovert, cont.StaticEffects[0].Kind, "种类＝本地区暗藏者检视授权");
        }

        // ==================== ② 可见性判定：自己的卡一律可见 ====================

        public void TestJC057_自己的卡一律可见()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();

            var ownHand = game.CardManager.CreateCardInstance(Probe("TS_ci_hand1"), 1);
            game.ZoneManager.MoveToHand(ownHand, 1);
            var ownCovert = CovertOnField(game, 1, areas[0], "TS_ci_cov1");

            Assert.IsTrue(CovertInspectRule.CanViewerSeeCardFace(ownHand, 1, game.CardManager),
                "**自己的手牌**可见（悬浮预览可弹）");
            Assert.IsTrue(CovertInspectRule.CanViewerSeeCardFace(ownCovert, 1, game.CardManager),
                "**自己的暗藏者**可见（用户口径：自己的暗藏者也可以弹出悬浮UI）");
        }

        // ==================== ③ 对手的隐藏信息默认不可见 ====================

        [Scenario("SCN-JC057-1-OPPONENT-NOT-VISIBLE")]
        public void TestJC057_对手手牌与暗藏者默认不可见()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();

            var enemyHand = game.CardManager.CreateCardInstance(Probe("TS_ci_hand2"), 2);
            game.ZoneManager.MoveToHand(enemyHand, 2);
            var enemyCovert = CovertOnField(game, 2, areas[0], "TS_ci_cov2");
            var enemyFaceUp = game.CardManager.CreateCardInstance(Probe("TS_ci_open2"), 2);
            game.ZoneManager.MoveToArea(enemyFaceUp, areas[0], 2);

            Assert.IsFalse(CovertInspectRule.CanViewerSeeCardFace(enemyHand, 1, game.CardManager),
                "**对手手牌**不可见（不弹悬浮UI）");
            Assert.IsFalse(CovertInspectRule.CanViewerSeeCardFace(enemyCovert, 1, game.CardManager),
                "**对手暗藏者**默认不可见（无 JC057 授权时）");
            Assert.IsTrue(CovertInspectRule.CanViewerSeeCardFace(enemyFaceUp, 1, game.CardManager),
                "对手的**场上正面卡**是公开信息 → 可见（用户口径：所有可见卡都弹）");
        }

        [Scenario("SCN-COVERT-OPPONENT-FACE-REDACTION-AND-AUTHORIZED-RESTORE")]
        public void TestCovertSnapshot_仅授权查看底牌且保持场上可选和实体标志()
        {
            var game = NewGame();
            string area = JzWmFixture.Area(game);
            var facedown = BtFixture.Hand(game, "BQ007_saixiliya", 2);
            facedown.SetCovert(true);
            game.ZoneManager.MoveToArea(facedown, area, 2);
            facedown.SetTapped(true);
            game.CardManager.AddCounter(facedown, GameMarkers.Shield, 1);
            using var opposingClient = new ClientMatchView(new NetClientCardManager(), 1, ownsCardManager: true);
            using var owningClient = new ClientMatchView(new NetClientCardManager(), 2, ownsCardManager: true);
            string templateUid = facedown.PlayerTemplate.UID;

            ZoneCardRef Push(ClientMatchView client, int seat)
            {
                var snap = SnapshotSerializer.Deserialize(SnapshotSerializer.Serialize(game.BuildSnapshotFor(seat)));
                client.ApplySnapshot(snap);
                return snap.Zones.Single(card => card.Uid == facedown.UID);
            }

            var redacted = Push(opposingClient, 1);
            Assert.IsTrue(string.IsNullOrEmpty(redacted.TemplateUid));
            Assert.IsTrue(string.IsNullOrEmpty(redacted.BaseTemplateUid));
            Assert.AreEqual(area, redacted.ZoneDetailId);
            Assert.AreEqual(2, redacted.ControllerId);
            Assert.IsTrue(redacted.IsCovert && redacted.IsTapped);
            Assert.AreEqual(1, redacted.Counters[GameMarkers.Shield]);
            var target = opposingClient.ClientCardManager.GetInstance(facedown.UID);
            Assert.AreEqual(TargetKind.Covert, CardManager.MapInstanceToTargetKind(target));
            Assert.AreEqual(1, target.Counters[GameMarkers.Shield]);
            Assert.IsTrue(opposingClient.ClientZoneManager.GetZoneCards(CardZone.AreaZone, 2)
                .Any(card => card.UID == facedown.UID), "隐藏牌面后保留场上可选实体的真实 UID");
            Assert.AreEqual(templateUid, Push(owningClient, 2).TemplateUid);

            var inspector = JzWmFixture.Field(game, Load("JC057_jiankongyuan"));
            Assert.AreEqual(templateUid, Push(opposingClient, 1).TemplateUid, "监控员在同地区时授权查看牌面");
            Assert.AreEqual(templateUid, opposingClient.ClientCardManager.GetInstance(facedown.UID).PlayerTemplate.UID);
            inspector.SetTapped(true);
            Assert.IsTrue(string.IsNullOrEmpty(Push(opposingClient, 1).TemplateUid));
            Assert.AreNotEqual(templateUid, opposingClient.ClientCardManager.GetInstance(facedown.UID).PlayerTemplate.UID);

            var wodi = JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM076_wodi"), 2, 0);
            Assert.AreEqual(templateUid, Push(opposingClient, 1).TemplateUid, "规则授予的临时查看权限能恢复牌面");
            game.ZoneManager.MoveToHand(wodi, 2);
            Assert.IsTrue(string.IsNullOrEmpty(Push(opposingClient, 1).TemplateUid));
            Assert.IsTrue(game.CardManager.RevealCard(facedown));
            Assert.AreEqual(templateUid, Push(opposingClient, 1).TemplateUid, "同一 UID 在现身后恢复实卡模板");
            Assert.IsFalse(opposingClient.ClientCardManager.GetInstance(facedown.UID).IsCovert);
        }

        [Scenario("SCN-COVERT-PRIVATE-NETWORK-CHOICE-THEN-AUTHORIZED-INSPECT")]
        public void TestCovertNetworkChoice_按UID选择暗藏者并且仅在检视结算中提供牌面()
        {
            var game = NewGame();
            BtFixture.Action(game);
            var facedown = BtFixture.Hand(game, "BQ007_saixiliya", 2);
            facedown.SetCovert(true);
            game.ZoneManager.MoveToArea(facedown, JzWmFixture.Area(game), 2);
            var dossier = BtFixture.Hand(game, "JC062_diaochadangan", 1);
            JzWmFixture.Asset(game, 1, CardColor.Gray);
            var loop = new LoopbackTransport();
            var launcher = new NetworkMatchLauncher();
            ChoiceRequest targetRequest = null;
            ChoiceRequest privateInspection = null;
            launcher.OnClientChoiceRequest += request =>
            {
                if (request.RequestKind == ChoiceRequest.Kind.FieldMultiPick)
                    targetRequest = request;
                else if (request.RequestKind == ChoiceRequest.Kind.InspectCards)
                {
                    privateInspection = request;
                    launcher.SendChoiceResult(new ChoiceResult { RequestId = request.RequestId, Confirmed = true });
                }
            };

            try
            {
                launcher.StartLocalLoopback(game, 19844, loop, loop);
                launcher.PushSnapshot();
                var projected = launcher.ClientCardManager.GetInstance(facedown.UID);
                Assert.IsNotNull(projected);
                Assert.AreNotEqual(facedown.PlayerTemplate.UID, projected.PlayerTemplate.UID);
                Assert.AreEqual("BQ007_saixiliya", facedown.PlayerTemplate.UID, "本地回环也不覆盖权威实例");

                var play = game.TurnManager.PlayMultiTargetCardAsync(1, dossier.UID, freePlay: true);
                Assert.IsNotNull(targetRequest);
                var targetRef = targetRequest.OptionCardRefs.Single(card => card.Uid == facedown.UID);
                Assert.IsTrue(string.IsNullOrEmpty(targetRef.TemplateUid));
                Assert.IsTrue(string.IsNullOrEmpty(targetRef.BaseTemplateUid));
                Assert.AreEqual("暗藏者", targetRequest.OptionLabels[targetRequest.OptionUids.IndexOf(facedown.UID)]);
                launcher.SendChoiceResult(new ChoiceResult { RequestId = targetRequest.RequestId,
                    Confirmed = true, SelectedUids = new List<string> { facedown.UID } });
                Assert.IsTrue(play.IsCompleted && play.GetAwaiter().GetResult(), "选择隐藏 UID 后可依法打出调查档案");
                JzWmFixture.Settle(game);

                Assert.IsNotNull(privateInspection);
                Assert.AreEqual(facedown.PlayerTemplate.UID,
                    privateInspection.OptionCardRefs.Single(card => card.Uid == facedown.UID).TemplateUid);
                Assert.IsTrue(facedown.IsCovert, "私密检视后仍暗藏");
                launcher.PushSnapshot();
                Assert.AreNotEqual(facedown.PlayerTemplate.UID,
                    launcher.ClientCardManager.GetInstance(facedown.UID).PlayerTemplate.UID);
            }
            finally
            {
                launcher.Stop();
                launcher.Free();
            }
        }

        // ==================== ④ JC057 在场且未横置、且同地区 → 授权检视敌方暗藏者 ====================

        [Scenario("SCN-R187-HOVER")]
        public void TestJC057_潜伏的地区附属也能上报合法悬浮检视()
        {
            var game = NewGame();
            string area = JzWmFixture.Area(game);
            game.AreaManager.AddPowerMark(area, 2, 2);
            var child = game.CardManager.CreateCardInstance(JzWmFixture.Load("JZ", "JZ073_daozushen"), 2);
            game.ZoneManager.AttachAndRegister(child, null, area);
            child.SetCovert(true);
            Assert.IsFalse(game.PlayerActionService.InspectByHover(1, child.UID));
            var inspector = JzWmFixture.Field(game, Load("JC057_jiankongyuan"));
            Assert.IsTrue(game.BuildSnapshotFor(1).View.InspectableCovertUids.Contains(child.UID));
            Assert.IsTrue(game.PlayerActionService.InspectByHover(1, child.UID));
            Assert.IsFalse(game.PlayerActionService.InspectByHover(2, child.UID));
            inspector.SetTapped(true);
            Assert.IsFalse(game.PlayerActionService.InspectByHover(1, child.UID));
            Assert.IsTrue(game.BuildSnapshotFor(1).Zones.Single(c => c.Uid == child.UID).IsHidden);
        }

        [Scenario("SCN-JC057-2-AUTHORIZED")]
        public void TestJC057_未横置同地区可检视敌方暗藏者()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var jc057 = game.CardManager.CreateCardInstance(Load("JC057_jiankongyuan"), 1);
            game.ZoneManager.MoveToArea(jc057, areas[0], 1);
            var enemyCovert = CovertOnField(game, 2, areas[0], "TS_ci_cov3");

            Assert.IsTrue(CovertInspectRule.CanViewerSeeCardFace(enemyCovert, 1, game.CardManager),
                "JC057 未横置且与被检视暗藏者**同地区** → 授权可见（可弹卡图）");
            Assert.IsTrue(CovertInspectRule.CanViewerSeeCardFace(enemyCovert, 2, game.CardManager),
                "对该暗藏者自己的控制者而言它本就是自己的卡 → 同样可见（不构成隐藏信息）");
        }

        [Scenario("SCN-JC057-2-RESTORED")]
        public void TestJC057_横置即失去授权_重置恢复()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var jc057 = game.CardManager.CreateCardInstance(Load("JC057_jiankongyuan"), 1);
            game.ZoneManager.MoveToArea(jc057, areas[0], 1);
            var enemyCovert = CovertOnField(game, 2, areas[0], "TS_ci_cov4");

            Assert.IsTrue(CovertInspectRule.CanViewerSeeCardFace(enemyCovert, 1, game.CardManager), "前置：未横置 → 可见");

            jc057.SetTapped(true);
            Assert.IsFalse(CovertInspectRule.CanViewerSeeCardFace(enemyCovert, 1, game.CardManager),
                "**横置**后失去授权（卡文『只要监控员未横置』）");
            Assert.IsFalse(CovertInspectRule.HasPrintedLocalCovertInspect(jc057), "静态判定同步为假");

            jc057.SetTapped(false);
            Assert.IsTrue(CovertInspectRule.CanViewerSeeCardFace(enemyCovert, 1, game.CardManager),
                "**重置**后授权恢复（可反复开关）");
        }

        public void TestJC057_异地区不授权()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var jc057 = game.CardManager.CreateCardInstance(Load("JC057_jiankongyuan"), 1);
            game.ZoneManager.MoveToArea(jc057, areas[0], 1);
            var enemyCovert = CovertOnField(game, 2, areas[1], "TS_ci_cov5");   // 对手暗藏者在**另一地区**

            Assert.IsFalse(CovertInspectRule.CanViewerSeeCardFace(enemyCovert, 1, game.CardManager),
                "授权限『**本地区**』：异地区的敌方暗藏者仍不可见");

            // 把 JC057 机动到该地区 → 授权成立
            game.ZoneManager.MoveToArea(jc057, areas[1], 1);
            Assert.IsTrue(CovertInspectRule.CanViewerSeeCardFace(enemyCovert, 1, game.CardManager),
                "JC057 移到该地区后 → 授权成立（实时按所在地判定）");
        }

        public void TestJC057_离场后不授权()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var jc057 = game.CardManager.CreateCardInstance(Load("JC057_jiankongyuan"), 1);
            game.ZoneManager.MoveToArea(jc057, areas[0], 1);
            var enemyCovert = CovertOnField(game, 2, areas[0], "TS_ci_cov6");
            Assert.IsTrue(CovertInspectRule.CanViewerSeeCardFace(enemyCovert, 1, game.CardManager), "前置：可见");

            game.ZoneManager.MoveToHand(jc057, 1);   // 离开争夺区（对手隐藏信息不再被授权）
            Assert.IsFalse(CovertInspectRule.CanViewerSeeCardFace(enemyCovert, 1, game.CardManager),
                "JC057 不在场 → 授权消失（授权要求来源在**争夺区**）");
        }

        [Scenario("SCN-JC057-1-AUTHORIZED-ONLY")]
        public void TestJC057_只授权给其控制者()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var jc057 = game.CardManager.CreateCardInstance(Load("JC057_jiankongyuan"), 1);
            game.ZoneManager.MoveToArea(jc057, areas[0], 1);
            // 玩家2 的暗藏者（同地区）：玩家1 可看（授权），玩家2 自己也可看（自己的卡）
            var own2 = CovertOnField(game, 2, areas[0], "TS_ci_cov7");
            // 玩家1 的暗藏者（同地区）：玩家2 **不**获得授权（JC057 属玩家1）
            var own1 = CovertOnField(game, 1, areas[0], "TS_ci_cov8");

            Assert.IsTrue(CovertInspectRule.CanViewerSeeCardFace(own2, 1, game.CardManager), "玩家1 经 JC057 授权检视对手暗藏者");
            Assert.IsFalse(CovertInspectRule.CanViewerSeeCardFace(own1, 2, game.CardManager),
                "玩家2 **不**因玩家1 的 JC057 获得授权（授权只给其控制者）");
        }

        // ==================== ⑤ 判定边界（fail-closed） ====================

        public void TestJC057_判定边界()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var covert = CovertOnField(game, 2, areas[0], "TS_ci_cov9");

            Assert.IsFalse(CovertInspectRule.CanViewerSeeCardFace(null, 1, game.CardManager), "空卡 → 不可见");
            Assert.IsFalse(CovertInspectRule.CanViewerSeeCardFace(covert, 0, game.CardManager), "查看者非法（≤0）→ 不可见");
            Assert.IsFalse(CovertInspectRule.CanViewerSeeCardFace(covert, 1, null), "无 CardManager → 不授权（fail-closed）");
            Assert.IsFalse(CovertInspectRule.IsInspectAuthorized(covert, 1, null), "无 CardManager 时授权判定不成立");
        }

        // ==================== ⑥ 悬浮预览总线：装配/反装配生命周期（未装配时悬浮请求被静默忽略） ====================

        public void TestJC057_悬浮预览总线生命周期()
        {
            // 未接管：判定/浮层皆空 → 悬浮请求无副作用（不应抛异常）
            Script.UI.CardPreviewBus.Detach(null);
            Assert.IsTrue(Script.UI.CardPreviewBus.CanPreview == null, "未接管时判定为空");
            Script.UI.CardPreviewBus.RequestHover((Script.UI.CardUI)null);
            Script.UI.CardPreviewBus.EndHover((Script.UI.CardUI)null);
            Assert.IsTrue(Script.UI.CardPreviewBus.CanPreview == null, "无接管时悬浮请求被静默忽略");

            // 接管（浮层留空＝模拟"没有浮层控件"的 headless 场景）：判定可被记录，但不显示任何东西
            int calls = 0;
            Script.UI.CardPreviewBus.Attach(card => { calls++; return true; }, null, viewerPlayerId: 1);
            Assert.IsNotNull(Script.UI.CardPreviewBus.CanPreview, "接管后判定非空");
            Assert.AreEqual(1, Script.UI.CardPreviewBus.ViewerPlayerId, "记录查看者座位");

            Script.UI.CardPreviewBus.Detach(null);
            Assert.IsTrue(Script.UI.CardPreviewBus.CanPreview == null, "Detach 后判定清空（视图离场不留悬挂引用）");
            Assert.AreEqual(0, calls, "无浮层时不触发判定（避免无谓的规则查询）");
        }

        // ==================== ⑦ 【2026-11-15·用户报障】座位2 悬浮自己的暗藏者 → 服务端拒绝 ====================

        /// <summary>
        /// 报障原文：「玩家A有 JC057 在场时，玩家B查看自己的暗藏者，提示服务端拒绝。」
        ///
        /// 根因（与 JC057 无关，是**查看者身份**的问题）：`ArenaOl._Ready` 装配悬浮总线时
        /// `_viewSeat` 还是字段默认值 1（真座位随后由 `AttachSession/AttachLocalSeats → SwitchViewTo`
        /// 才写入），旧实现把查看者**烧成常量**交给总线 ⇒ 座位 2 的客户端永远以为自己是 1：
        ///  · "能否预览"的委托读**实时** `_viewSeat`（＝2）⇒ 判自己的卡 → 弹浮层（正常）；
        ///  · "要不要上行检视意图"的守卫读**常量** `ViewerPlayerId`（＝1）⇒ 以为控制者 2 ≠ 自己
        ///    ⇒ 给**自己的暗藏者**上行 `InspectByHover`；
        ///  · 服务端 `PlayerActionService.InspectByHover` 明确拒绝（"自己的悬浮不算敌方检视"）
        ///    ⇒ 客户端弹「操作被服务端拒绝：当前没有悬浮检视许可」。
        ///
        /// 本用例锁两件事：① 查看者必须**实时**跟随座位；② 自己的卡任何座位都不上行检视意图。
        /// 反向验证：把 `Attach(..., () => seat)` 换成 `Attach(..., seat)`（旧写法）→ 第 2、3 条断言变红。
        /// </summary>
        [Scenario("SCN-JC057-SEAT2-OWN-COVERT")]
        public void Test悬浮总线_查看者实时跟随座位_座位2悬浮自己的暗藏者不上行()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var jc057 = game.CardManager.CreateCardInstance(Load("JC057_jiankongyuan"), 1);
            game.ZoneManager.MoveToArea(jc057, areas[0], 1);
            var own2 = CovertOnField(game, 2, areas[0], "TS_ci_own2");        // 座位2 自己的暗藏者
            var enemy2 = CovertOnField(game, 2, areas[0], "TS_ci_enemy2");    // 座位1 经 JC057 可检视的敌方暗藏者

            int seat = 1;   // 装配那一刻的座位（模拟 `_Ready` 时 `_viewSeat` 的默认值）
            var owner = new object();
            int sent = 0;
            try
            {
                Script.UI.CardPreviewBus.Attach(
                    card => CovertInspectRule.CanViewerSeeCardFace(card, seat, game.CardManager), null, () => seat);
                Script.UI.CardPreviewBus.AuthorizedHover = _ => sent++;
                Assert.AreEqual(1, Script.UI.CardPreviewBus.ViewerPlayerId, "装配时查看者＝当时的座位");

                // 晚绑定：真正座位在这之后才写入（生产时序就是这个）
                seat = 2;
                Assert.AreEqual(2, Script.UI.CardPreviewBus.ViewerPlayerId,
                    "查看者必须**实时**跟随座位（烧成常量就会永久停在 1 ⇒ 座位2 的自有卡被判成别人的）");

                Script.UI.CardPreviewBus.ReportAuthorizedHover(owner, own2);
                Assert.AreEqual(0, sent, "座位2 悬浮**自己的**暗藏者不得上行检视意图（服务端只会拒绝）");

                // 正例对照：座位1 经 JC057 授权检视敌方暗藏者时**必须**上行（服务端再复检许可）
                seat = 1;
                Script.UI.CardPreviewBus.EndInspectionHover(owner);
                Script.UI.CardPreviewBus.ReportAuthorizedHover(owner, enemy2);
                Assert.AreEqual(1, sent, "授权成立时要上行一次检视意图（守卫不能把正常通道一起关掉）");
            }
            finally
            {
                Script.UI.CardPreviewBus.EndInspectionHover(owner);
                Script.UI.CardPreviewBus.AuthorizedHover = null;
                Script.UI.CardPreviewBus.Attach(null, null, 0);   // 先把 Overlay 置空，Detach 才会生效
                Script.UI.CardPreviewBus.Detach(null);
            }
        }

        /// <summary>
        /// 【源码契约】把上面那条"查看者身份"钉在生产装配点上：
        ///  · `ArenaOl` 装配悬浮总线必须传**取值委托** `() => _viewSeat`，不许传当时的常量座位
        ///    （`_Ready` 时 `_viewSeat` 还没有真值 —— 这正是本 bug 的成因）；
        ///  · 被动悬浮检视被服务端拒绝时**不许弹模态窗**：`OnClientIntentRejected` 必须先按
        ///    `_inspectUplinkIntentId` 比对并早退（悬浮是"看"，不是玩家发起的操作）。
        /// 两个断言都做**反向验证**（把修法还原 ⇒ 变红）。
        /// </summary>
        public void Test契约_悬浮总线查看者必须实时_被拒的悬浮检视不弹模态()
        {
            string src = StripCommentLines(ReadSource("res://Script/UI/ArenaOl.cs"));
            Assert.IsFalse(string.IsNullOrEmpty(src), "前置条件：应能读到 ArenaOl.cs");

            // ① 装配点：必须是取值委托
            int attach = src.IndexOf("CardPreviewBus.Attach(", StringComparison.Ordinal);
            Assert.IsTrue(attach >= 0, "ArenaOl 必须装配悬浮预览总线");
            string attachCall = src.Substring(attach, System.Math.Min(320, src.Length - attach));
            Assert.IsTrue(attachCall.Contains("() => _viewSeat", StringComparison.Ordinal),
                "装配必须传取值委托 `() => _viewSeat`：查看者要实时跟随座位，否则晚绑定座位（座位2）会永久被当成座位1");
            Assert.IsFalse(attachCall.Contains("viewerPlayerId: _viewSeat", StringComparison.Ordinal),
                "禁止把**当时的**座位当常量烧进总线（`_Ready` 时 `_viewSeat` 还没有真值）");

            // ② 拒绝回执：被动悬浮检视必须静默（不弹模态窗）
            int handler = src.IndexOf("private void OnClientIntentRejected(", StringComparison.Ordinal);
            Assert.IsTrue(handler >= 0, "ArenaOl 必须有意图拒绝处理");
            // 方法体边界＝到紧随其后的 `ShowNoticeWindow` 定义为止（**不能用固定长度**：
            // 抽方法后字符数变了，固定长度要么截不到调用点、要么把别的方法也算进来）。
            int handlerEnd = src.IndexOf("private void ShowNoticeWindow(", handler, StringComparison.Ordinal);
            string body = handlerEnd > handler
                ? src.Substring(handler, handlerEnd - handler)
                : src.Substring(handler, System.Math.Min(2400, src.Length - handler));
            int guard = body.IndexOf("_inspectUplinkIntentId", StringComparison.Ordinal);
            // 【2026-11-22】弹窗锚点改为 `ShowNoticeWindow(`：2026-11-22 把"创建提示窗"的 5 行抽成
            // `ArenaOl.ShowNoticeWindow`（服务端回执拒绝与本地前置门禁共用同一出口），
            // 于是 `_noticeWindow.Init(` 不再出现在本方法体内。**契约本身不变**：
            // 静默分支必须仍然早于"调用弹窗"这一行。
            int modal = body.IndexOf("ShowNoticeWindow(", StringComparison.Ordinal);
            Assert.IsTrue(guard >= 0, "拒绝处理必须先比对悬浮检视意图 id（被动预览被拒要静默）");
            Assert.IsTrue(modal > guard,
                "悬浮检视的静默分支必须**早于**模态弹窗：否则玩家只是把鼠标划过自己的卡，也会被「操作被服务端拒绝」打断");
        }

        private static string ReadSource(string resPath)
        {
            string path = global::Godot.ProjectSettings.GlobalizePath(resPath);
            return System.IO.File.Exists(path) ? System.IO.File.ReadAllText(path) : null;
        }

        /// <summary>整行注释剔除（`//`、`*`、`/*` 开头）——否则"把代码注释掉"也能假绿。</summary>
        private static string StripCommentLines(string src)
        {
            if (string.IsNullOrEmpty(src)) return src;
            var sb = new System.Text.StringBuilder(src.Length);
            using var reader = new System.IO.StringReader(src);
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                string t = line.TrimStart();
                if (t.StartsWith("//", StringComparison.Ordinal) || t.StartsWith("*", StringComparison.Ordinal)
                    || t.StartsWith("/*", StringComparison.Ordinal)) continue;
                sb.Append(line).Append('\n');
            }
            return sb.ToString();
        }
    }
}
