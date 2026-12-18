using System.IO;
using Godot;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.UI;

namespace Script.Tests
{
    /// <summary>
    /// 【转变·2026-11-09 用户口径】"转变是卡**直接变为另一张卡**（如 MSJZ02 → ZHMSJZ02），
    /// 失去原来的效果、获得新的效果；UI 上卡**倒过来**（悬浮 UI 也要倒置）；**再次转变则变回原来的卡**"。
    ///
    /// 实现形态是"双面账本"（不是替换实例）：
    ///  · `BaseTemplate`（印刷面，构造时定，永不改）+ `_transformTemplate`（转变后的一面）+ `Template`（当前面）；
    ///  · 保留：UID / StableId / 归属与控制 / 所在区 / 结附封印 / 卡上标志 / 伤害创伤；
    ///  · 切换：卡名、费用、子类别、领域、属性与防御、效果清单。
    ///
    /// 为什么必须端到端守"再转一次变回去"：只把 `Template` 指向另一面而不记印刷面的实现，
    /// 第一次转变看起来完全正常，第二次却**变不回来**（因为不知道原来是谁），而且不报错。
    /// </summary>
    public class CardTransformTests : TestRunner
    {
        private const string TokenPath = "res://Cards/Data/PlayerCards/TK/TK006_xianlingdoushi.tres";

        // ==================== 装配 ====================

        // 这棵测试节点树没有挂入 SceneTree，退出时由用例同步释放根节点及其十个子管理器。
        private sealed class TestGame : System.IDisposable
        {
            private readonly GameInitializer _game = new() { DebugSeed = 4127 };

            public GameInitializer Start()
            {
                _game.InitializeAll();
                _game.StartMatch();
                _game.PlayerActionService.SetupInitialAreas(2);
                _game.TurnManager.SetTriggerView(new AbandonTriggerView());
                return _game;
            }

            public void Dispose() => _game.Free();
        }

        /// <summary>印刷面探针：费用 1、人类角色。</summary>
        private static PlayerCardData FrontProbe(string uid)
        {
            var t = new PlayerCardData
            {
                UID = uid, CardName = "正面_" + uid, Cost = 1,
                CategoryFlag = CardCategory.Character, Defense = 1, Strength = 2,
            };
            t.SubCategories.Add("人类");
            t._effectsInjected = true;
            return t;
        }

        /// <summary>另一面探针：费用 3、仙灵角色、属性不同（用来验证"失去原来的、获得新的"）。</summary>
        private static PlayerCardData BackProbe(string uid)
        {
            var t = new PlayerCardData
            {
                UID = uid, CardName = "背面_" + uid, Cost = 3,
                CategoryFlag = CardCategory.Character, Defense = 4, Strength = 5,
            };
            t.SubCategories.Add("仙灵");
            t._effectsInjected = true;
            return t;
        }

        private static CardInstance OnField(GameInitializer game, PlayerCardData tmpl, int playerId, string area)
        {
            var card = game.CardManager.CreateCardInstance(tmpl, playerId);
            game.ZoneManager.MoveToArea(card, area, playerId);
            return card;
        }

        private static string FirstArea(GameInitializer game) => game.AreaManager.GetOrderedAreaUids()[0];

        /// <summary>触发窗桩：放弃全部触发（不入堆叠）—— 手工结算动作链的用例不该被进场触发插队。</summary>
        private sealed class AbandonTriggerView : Script.Interfaces.ITriggerView
        {
            public void OpenTriggerOrderForPlayer(int ownerPlayerId,
                System.Collections.Generic.List<Script.Data.Effects.StackEffectInstance> triggers,
                System.Action<System.Collections.Generic.List<Script.Data.Effects.StackEffectInstance>> onEnterStack,
                System.Action onDone)
                => onDone?.Invoke();

            public void RequestTargetSelection(Script.Data.Effects.StackEffectInstance trigger,
                System.Collections.Generic.List<string> validTargetUids, System.Action<string> onPicked)
                => onPicked?.Invoke(null);

            public void RemoveOrderEntries(System.Collections.Generic.List<Script.Data.Effects.StackEffectInstance> pushed) { }
        }

        private static string Read(string relative)
        {
            using var f = File.OpenText(ProjectPath(relative));
            return f.ReadToEnd();
        }

        private static string ProjectPath(string relative)
        {
            string root = ProjectSettings.GlobalizePath("res://");
            return Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
        }

        // ==================== 账本语义 ====================

        /// <summary>换面后：卡名/费用/子类别/属性全部切到另一面（"失去原来的效果、获得新的效果"的物质基础）。</summary>
        public void TestTransform_换面后卡面数据整体切换()
        {
            using var fixture = new TestGame();
            var game = fixture.Start();
            var front = FrontProbe("TR_A");
            var back = BackProbe("TR_B");
            var card = OnField(game, front, 1, FirstArea(game));

            Assert.IsTrue(game.CardManager.TransformCard(card, back), "有另一面就必须能转过去");
            Assert.IsTrue(card.IsTransformed, "转变后 `IsTransformed` 必须为 true");
            Assert.AreEqual("TR_B", card.Template?.UID, "当前面＝另一面");
            Assert.AreEqual("背面_TR_B", card.Template?.CardName, "卡名切到另一面");
            Assert.AreEqual(3, card.PlayerTemplate?.Cost ?? -1, "费用切到另一面");
            Assert.AreEqual(5, card.CurrentStrength, "属性按新面重算");
            Assert.AreEqual(4, card.CurrentDefense, "防御按新面重算");
            // 子类别也要切：两面的子类别不同（人类 ⇄ 仙灵），这是"失去原来的效果"最容易被漏掉的一半
            Assert.IsTrue(card.HasSubCategory("仙灵"), "子类别切到新面（仙灵）");
            Assert.IsFalse(card.HasSubCategory("人类"), "旧面的子类别必须失效（否则两种族叠加）");
        }

        /// <summary>口径"转变卡再次转变则变回原来的卡"：第二次转变不指定面 ⇒ 回印刷面。</summary>
        public void TestTransform_再次转变变回印刷面()
        {
            using var fixture = new TestGame();
            var game = fixture.Start();
            var front = FrontProbe("TR_C");
            var back = BackProbe("TR_D");
            var card = OnField(game, front, 1, FirstArea(game));

            game.CardManager.TransformCard(card, back);
            Assert.IsTrue(game.CardManager.TransformCard(card), "第二次转变必须成功");
            Assert.IsFalse(card.IsTransformed, "转回印刷面后 `IsTransformed` 必须为 false");
            Assert.AreEqual("TR_C", card.Template?.UID, "变回**原来那张卡**（不是再换第三面）");
            Assert.AreEqual(1, card.PlayerTemplate?.Cost ?? -1, "费用回到印刷面");
            Assert.IsTrue(card.HasSubCategory("人类"), "子类别回到印刷面");
        }

        /// <summary>换面像"同一张卡翻个身"：UID / 控制者 / 所在地区 / 卡上标志都不许动。</summary>
        [Scenario("SCN-CONTRACT-TRANSFORM-COUNTERS")]
        public void TestTransform_保留身份与位置与标志()
        {
            using var fixture = new TestGame();
            var game = fixture.Start();
            string area = FirstArea(game);
            var front = FrontProbe("TR_E");
            front.Defense = 3; // 保留的创伤不能使印刷面在转回后立即死亡。
            var card = OnField(game, front, 1, area);
            card.AddCounter("时间标志", 2);
            card.AddCounter("黑眼", 1);
            card.AddCounter("创伤标志", 1);
            string uid = card.UID;
            int version = card.VersionId;

            Assert.IsTrue(game.CardManager.TransformCard(card, BackProbe("TR_F")));
            Assert.IsTrue(card.VersionId > version, "角色转变仍更新引用版本");
            Assert.AreEqual(1, card.IconMarkCount("黑眼"), "图标标志保留");
            Assert.AreEqual(1, card.IconMarkCount("创伤标志"), "创伤标志保留");

            Assert.AreEqual(uid, card.UID, "UID 不变（还是同一张卡，不是换了一张）");
            Assert.AreEqual(1, card.ControllerId, "控制者不变");
            Assert.AreEqual(CardZone.AreaZone, card.CurrentZone, "区域不变");
            Assert.AreEqual(area, card.ZoneDetailId, "所在地区不变");
            Assert.AreEqual(2, card.Counters.TryGetValue("时间标志", out int n) ? n : 0,
                "卡上标志不随换面清空（规则上它还是同一张卡）");
            Assert.IsTrue(game.CardManager.RevertTransform(card));
            Assert.AreEqual(2, card.IconMarkCount("时间标志"), "转回也保留标志");
        }

        [Scenario("SCN-CONTRACT-TRANSFORM-COUNTERS")]
        public void TestTransform_附属和秘社转变与转回均保留标志()
        {
            using var fixture = new TestGame();
            var game = fixture.Start();
            var front = FrontProbe("TR_AttachFront");
            var back = BackProbe("TR_AttachBack");
            front.CategoryFlag = back.CategoryFlag = CardCategory.Attachment;
            var attachment = game.CardManager.CreateCardInstance(front, 1);
            Check(attachment, back, bumpsVersion: true);

            var council = game.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0];
            Check(council, new CouncilCardData { UID = "TR_CouncilBack", CardName = "转变秘社" }, bumpsVersion: false);

            void Check(CardInstance card, BaseCardData alternate, bool bumpsVersion)
            {
                int version = card.VersionId;
                var zone = card.CurrentZone;
                card.AddCounter("时间标志", 2);
                card.AddCounter("黑眼", 1);
                Assert.IsTrue(game.CardManager.TransformCard(card, alternate));
                Assert.AreEqual(bumpsVersion, card.VersionId != version);
                Assert.AreEqual(zone, card.CurrentZone);
                Assert.AreEqual(2, card.IconMarkCount("时间标志"));
                Assert.AreEqual(1, card.IconMarkCount("黑眼"));
                Assert.IsTrue(game.CardManager.RevertTransform(card));
                Assert.AreEqual(2, card.IconMarkCount("时间标志"));
                Assert.AreEqual(1, card.IconMarkCount("黑眼"));
            }
        }

        /// <summary>
        /// 负例：没有另一面的卡**不许**乱转。返回 false、卡面不动 —— 否则"任何卡都能变两张卡"。
        /// </summary>
        public void TestTransform_无另一面时不生效()
        {
            using var fixture = new TestGame();
            var game = fixture.Start();
            var card = OnField(game, FrontProbe("TR_G"), 1, FirstArea(game));

            Assert.IsFalse(game.CardManager.TransformCard(card), "没有 `AlternateForm*` 的卡不得转变");
            Assert.IsFalse(card.IsTransformed, "失败时不得留下转变态");
            Assert.AreEqual("TR_G", card.Template?.UID, "失败时卡面不得改变");
        }

        /// <summary>
        /// 负例：**已在目标面**时不得再"转一次"（防止"转→转→转"里把某面当跳板）。
        /// 用显式指定同一面的方式触发。
        /// </summary>
        public void TestTransform_已在目标面时不再变化()
        {
            using var fixture = new TestGame();
            var game = fixture.Start();
            var back = BackProbe("TR_H");
            var card = OnField(game, FrontProbe("TR_I"), 1, FirstArea(game));

            Assert.IsTrue(game.CardManager.TransformCard(card, back), "第一次必须成功");
            Assert.IsFalse(game.CardManager.TransformCard(card, back), "已经在这一面 ⇒ 不得再变（返回 false）");
            Assert.AreEqual("TR_H", card.Template?.UID, "仍在这一面");
        }

        // ==================== 快照 / 客户端还原 ====================

        /// <summary>
        /// 投影必须带"三件套"：当前面、印刷面、是否已转变。
        /// 少了印刷面，客户端就永远变不回原来的卡；少了 `IsTransformed`，UI 不会倒置。
        /// </summary>
        public void TestTransform_快照携带当前面印刷面与标记()
        {
            using var fixture = new TestGame();
            var game = fixture.Start();
            var back = BackProbe("TR_J");
            var card = OnField(game, FrontProbe("TR_K"), 1, FirstArea(game));

            var beforeRef = ZoneManager.ProjectCard(card, CardZone.AreaZone, 1);
            Assert.AreEqual("TR_K", beforeRef.TemplateUid, "未转变时当前面＝印刷面");
            Assert.IsFalse(beforeRef.IsTransformed, "未转变时标记为 false");

            game.CardManager.TransformCard(card, back);
            var afterRef = ZoneManager.ProjectCard(card, CardZone.AreaZone, 1);

            Assert.AreEqual("TR_J", afterRef.TemplateUid, "转变后当前面＝另一面");
            Assert.AreEqual("TR_K", afterRef.BaseTemplateUid, "印刷面必须一起下行（否则『转回去』做不出来）");
            Assert.IsTrue(afterRef.IsTransformed, "转变标记必须下行（UI 倒置靠它）");
        }

        /// <summary>
        /// 客户端重建：本地实例停在印刷面、快照说"已转变" ⇒ 重建后必须变成转变面。
        /// 守的是"换面在联机下真的会同步"，而不是只有服务端自己知道。
        ///
        /// 这里**必须用真实模板文件**（不能拿探针）：`RebuildFromRef` 是按快照里的 `TemplateUid`
        /// 去 `CardTemplateLookup.ResolveByUid` 取模板的，探针 UID 在磁盘上不存在 ⇒ 解析失败，
        /// 用例会红在"同步失败"上而不是它想守的语义。
        /// </summary>
        public void TestTransform_客户端重建按快照还原()
        {
            using var fixture = new TestGame();
            var game = fixture.Start();
            var front = Godot.ResourceLoader.Load<PlayerCardData>(
                "res://Cards/Data/PlayerCards/TK/TK009_zhongbaijisi.tres");
            var back = Godot.ResourceLoader.Load<PlayerCardData>(TokenPath);
            Assert.IsNotNull(front, "用例前提：印刷面模板必须存在");
            Assert.IsNotNull(back, "用例前提：另一面模板必须存在");
            CardEffectFactory.EnsureEffects(front);
            CardEffectFactory.EnsureEffects(back);

            string area = FirstArea(game);
            var card = OnField(game, front, 1, area);

            game.CardManager.TransformCard(card, back);
            var refTransformed = ZoneManager.ProjectCard(card, CardZone.AreaZone, 1);

            // 模拟"客户端还停在印刷面"
            card.RevertTransform();
            Assert.IsFalse(card.IsTransformed, "用例前提：先退回印刷面");

            var rebuilt = game.CardManager.RebuildFromRef(refTransformed);
            Assert.IsNotNull(rebuilt, "重建必须拿到实例");
            Assert.IsTrue(rebuilt.IsTransformed, "快照说已转变 ⇒ 重建后必须是转变面");
            Assert.AreEqual(back.UID, rebuilt.Template?.UID, "重建后的当前面＝快照里的当前面");
            Assert.AreEqual(front.UID, rebuilt.BaseTemplate?.UID, "重建后的印刷面＝快照里的印刷面");
        }

        // ==================== 动作原语 ====================

        /// <summary>
        /// `TransformCard` 动词：卡自带 `AlternateFormPath` 时能自己找到另一面（JZ020「将其转变为凛冬王廷」）。
        /// 这里用真实存在的模板文件当"另一面"，走的是生产路径（`CardTemplateLookup`），不是测试桩。
        /// </summary>
        public void TestTransform_动词_自身按卡面声明找另一面()
        {
            using var fixture = new TestGame();
            var game = fixture.Start();
            var tmpl = FrontProbe("TR_N");
            tmpl.AlternateFormPath = TokenPath;

            var card = OnField(game, tmpl, 1, FirstArea(game));
            Assert.IsTrue(ResourceLoader.Exists(TokenPath), $"用例前提：另一面模板必须存在（{TokenPath}）");

            var e = new EffectData
            {
                EffectId = "tr_self",
                Timing = EffectTiming.CouncilActivated,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.TransformCard },
                },
            };
            game.EffectEngine.ResolveEffect(e, card, null, FirstArea(game));

            Assert.IsTrue(card.IsTransformed, "动词必须真的把卡转到另一面");
            Assert.AreEqual("TK006_xianlingdoushi", card.Template?.UID, "另一面按 `AlternateFormPath` 解析");
        }

        /// <summary>
        /// 负例：卡没有另一面时动词**不许**静默成功。
        /// `MarkActionIneffective` 会把后续"然后"从属段一起挡掉——本用例顺带锁住这条传导。
        /// </summary>
        public void TestTransform_动词_无另一面时随后动作被阻断()
        {
            using var fixture = new TestGame();
            var game = fixture.Start();
            var card = OnField(game, FrontProbe("TR_O"), 1, FirstArea(game));
            int handBefore = game.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count;

            var e = new EffectData
            {
                EffectId = "tr_fail_chain",
                Timing = EffectTiming.CouncilActivated,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.TransformCard },                 // 必然失败（无另一面）
                    new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "1" }, ThenDependent = true },
                },
            };
            game.EffectEngine.ResolveEffect(e, card, null, FirstArea(game));

            Assert.IsFalse(card.IsTransformed, "没有另一面 ⇒ 不得转变");
            Assert.AreEqual(handBefore, game.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count,
                "转变失败 ⇒ 『然后』的抓牌必须被阻断（否则会把『没转成』当成功）");
        }

        // ==================== 真实卡数据：五组转变对 ====================

        /// <summary>卡库里实际存在的转变对（正面 UID、背面 UID、背面应有的子类别）。
        /// **卡库 `Card.xml` 一共 5 组**：BH05↔ZHBH05、JZ65↔ZHJZ65、MSJZ02↔ZHMSJZ02、
        /// WM026↔ZHWM026、WM048↔ZHWM048。本矩阵检查四组玩家牌的双向资源声明；
        /// 秘社以真实实例往返，印刷面的引用由实例保留（见 JzRemainderCardTests 的盛夏／凛冬回归）。</summary>
        private static readonly (string Front, string Back, string BackSub)[] RealPairs =
        {
            ("WM026_guniweier",                 "ZHWM026_guniweier",                 "雾"),
            ("WM048_lindongzhifengyingdila",    "ZHWM048_lindongzhifengyingdila",    "鸟"),
            ("JZ065_gelitehehansaier",          "ZHJZ065_gelitehehansaier",          "梦魇"),
            ("BH005_jihuaxunidaoshi",           "ZHBH005_jihuaxunidaoshi",           "人工智能"),
        };

        /// <summary>
        /// 真实卡数据端到端：**每一对都必须双向解析**。
        /// 守的是"补了数据但只连了一头"——正面能变背面、背面变不回来，这种事在牌桌上要打到第二次转变才暴露。
        /// </summary>
        public void TestTransform_真实卡数据_四组转变对双向可解析()
        {
            // ⚠ **不要**在这里 `ClearCache()`：清掉静态缓存会把这批 `Resource` 变成 GC 候选，
            // 而引擎目前有既有的 `GodotObject.Finalize` 二次释放缺陷（`gchandle.is_released()`），
            // 一跑 GC 就 `0xC000001D`。模板是只读的，复用缓存与生产行为一致，也更安全。

            foreach (var (frontUid, backUid, backSub) in RealPairs)
            {
                var front = Script.IO.CardTemplateLookup.ResolveByUid(frontUid);
                Assert.IsNotNull(front, $"卡库里的正面卡必须能解析：{frontUid}");

                var back = Script.IO.CardTemplateLookup.ResolveAlternateForm(front);
                Assert.IsNotNull(back, $"{frontUid} 的另一面必须能解析（声明的是 {backUid}）");
                Assert.AreEqual(backUid, back.UID, $"{frontUid} 的另一面 UID 不符");

                var playerBack = back as PlayerCardData;
                Assert.IsNotNull(playerBack, $"{backUid} 必须是玩家卡数据");
                Assert.IsTrue(playerBack.SubCategories.Contains(backSub),
                    $"{backUid} 的子类别必须含「{backSub}」（实际：{string.Join("/", playerBack.SubCategories)}）");

                // 再次转变 ⇒ 变回原来的卡
                var roundTrip = Script.IO.CardTemplateLookup.ResolveAlternateForm(back);
                Assert.IsNotNull(roundTrip, $"{backUid} 必须能转回正面（『再次转变则变回原来的卡』）");
                Assert.AreEqual(frontUid, roundTrip.UID, "转回来的必须是原来那张卡，不是第三面");
            }
        }

        /// <summary>
        /// 负例：声明了不存在的另一面 ⇒ 必须返回 null（fail-closed）。
        /// 若容错成"返回自己"，转变动作会静默成功、卡面不动，玩家会以为卡坏了。
        /// </summary>
        public void TestTransform_负例_声明不存在的另一面时解析失败()
        {
            var tmpl = FrontProbe("TR_MISSING");
            tmpl.AlternateFormPath = "";
            tmpl.AlternateFormUid = "ZH_NOT_A_REAL_CARD_9999";

            Assert.IsTrue(tmpl.HasAlternateForm, "用例前提：声明了另一面");
            Assert.IsNull(Script.IO.CardTemplateLookup.ResolveAlternateForm(tmpl),
                "找不到另一面时必须返回 null（不许回落到自己）");
        }

        // ==================== UI 倒置 ====================

        private static Node Host()
        {
            var gm = GameManager.Instance;
            if (gm != null && GodotObject.IsInstanceValid(gm)) return gm;
            var tree = Engine.GetMainLoop() as SceneTree;
            Assert.IsNotNull(tree, "测试必须运行在 Godot 场景树内");
            return tree.Root;
        }

        private static CardUI MakeCard(Control parent)
        {
            var scene = ResourceLoader.Load<PackedScene>("res://Scenes/UI/CardUI.tscn");
            Assert.IsNotNull(scene, "CardUI.tscn 必须可加载");
            var card = scene.Instantiate<CardUI>();
            parent.AddChild(card);
            return card;
        }

        /// <summary>
        /// 【2026-11-26 用户口径】倒置**只落在卡图**上：卡体不转，卡上其它元素（附属/封印区按钮、
        /// 标志、调查/战斗/势力数值）保持正立；横置 90° 仍由卡体承担，两者不再叠加。
        /// </summary>
        public void TestTransform_UI倒置只转卡图不转卡体()
        {
            var root = new Control { Name = "TransformRotRoot", Size = new Vector2(1280, 720) };
            Host().AddChild(root);
            var card = MakeCard(root);
            try
            {
                card.SetInverted(true);
                Assert.IsTrue(card.IsInverted, "标记必须真的置上");
                Assert.IsTrue(Mathf.Abs(card.ArtRotationDeg - 180f) < 0.01f,
                    $"卡图必须是 180°（实得 {card.ArtRotationDeg}）—— 转变靠卡图倒置表达");

                // 【2026-11-27 真机取证】屏幕上真正被画出来的卡面是 `CardImage`（`Frontface` 有图但
                // 不在绘制层，且缺 `expand_mode` 把 rect 撑成纹理原尺寸 400×560）。
                // 只转 `Frontface` ⇒ 玩家看到的卡图纹丝不动，这正是"无动画 + 不倒置"的同一根因。
                var shown = card.GetNodeOrNull<TextureRect>("CardImage");
                Assert.IsNotNull(shown, "卡面绘制层 `CardImage` 必须存在");
                Assert.IsTrue(Mathf.Abs(shown.RotationDegrees - 180f) < 0.01f,
                    $"★真正可见的卡面 `CardImage` 必须转 180°（实得 {shown.RotationDegrees}）"
                    + " —— 只转 `Frontface` 玩家看不到任何变化");
                var backArt = card.GetNodeOrNull<TextureRect>("Backface");
                Assert.IsTrue(backArt == null || Mathf.Abs(backArt.RotationDegrees - 180f) < 0.01f,
                    "背面卡图也必须跟着倒置（翻面后仍是转变面朝下）");
                Assert.IsTrue(Mathf.Abs(card.ArtNodeRotationDeg - 180f) < 0.01f,
                    $"★`ArtNodeRotationDeg` 必须报**可见层**的角度（实得 {card.ArtNodeRotationDeg}）"
                    + " —— 它固定读 `Frontface` 时，测试全绿而真机不动");

                card.PrepareTappedRotation(false);
                Assert.IsTrue(Mathf.Abs(card.RotationDegrees) < 0.01f,
                    $"卡体立置时必须是 0°（实得 {card.RotationDegrees}）—— 卡体一转，卡上标志/按钮/数值全跟着倒");

                card.PrepareTappedRotation(true);
                Assert.IsTrue(Mathf.Abs(card.RotationDegrees - 90f) < 0.01f,
                    $"横置仍由卡体承担＝90°（实得 {card.RotationDegrees}）—— 倒置不得再往卡体上加 180°");
                Assert.IsTrue(Mathf.Abs(card.ArtRotationDeg - 180f) < 0.01f,
                    "横置不得把卡图倒置覆盖掉");

                card.SetInverted(false);
                Assert.IsTrue(Mathf.Abs(card.ArtRotationDeg) < 0.01f,
                    "变回原卡后卡图必须正立");
                Assert.IsTrue(Mathf.Abs(shown.RotationDegrees) < 0.01f,
                    $"变回原卡后**可见层**也必须回到 0°（实得 {shown.RotationDegrees}）");
            }
            finally { root.Free(); }
        }

        /// <summary>
        /// 【2026-11-27 用户线上口径】"转变有一个很明显的卡牌转动动画，不希望这个动画消失"。
        ///
        /// **动画的真实载体＝跨重建接续**（与横置 `BeginTappedRotationFrom`、翻面 `CardFlipAnim` 同一范式）：
        /// 争夺区每份快照都 `Instantiate` 新节点（`RebuildAreaZoneCards`），转变后新节点由
        /// `SetupCardUI` 直接建成 180°；真正让玩家"看到转动"的是 `CardMoveAnim.ApplyAll` 里
        /// 拿旧姿态 `CardPose.Inverted` 比对后调 `BeginArtInvertFrom` —— 把卡图拨回旧角再插值过来。
        ///
        /// 锁三件事：① 拨回旧角；② 逐帧推进（自己的 `_Process` 插值，**不是 Tween**：旧节点
        /// `QueueFree` 后 Tween 回调必丢，正是上一版动画消失的原因）；③ 收敛到 180。
        /// 负例：把 `BeginArtInvertFrom` 改成直接落位 ⇒ ② 红（实得 180）。
        /// </summary>
        public void TestTransform_UI倒置保留转动过渡()
        {
            var root = new Control { Name = "TransformArtTweenRoot", Size = new Vector2(1280, 720) };
            Host().AddChild(root);
            var card = MakeCard(root);
            try
            {
                card.SetInverted(true);            // 新节点按"新快照"建出：瞬置 180
                Assert.IsTrue(Mathf.Abs(card.ArtNodeRotationDeg - 180f) < 0.01f,
                    "前置：新节点落地即 180（`SetupCardUI` 同步实例态）");

                card.BeginArtInvertFrom(0f);       // 旧姿态未倒置 ⇒ 从这里开始转
                Assert.IsTrue(card.ArtNodeRotationDeg < 1f,
                    $"★必须先把卡图拨回旧角 0（实得 {card.ArtNodeRotationDeg}）—— 否则没有起点可转");

                for (int i = 0; i < 10; i++) card._Process(1.0 / 60.0);
                float mid = card.ArtNodeRotationDeg;
                Assert.IsTrue(mid > 1f && mid < 179f,
                    $"★转变必须逐帧过渡（10 帧后实得 {mid}）—— 一帧到位或不动都说明动画没接上");

                for (int i = 0; i < 300; i++) card._Process(1.0 / 60.0);
                Assert.IsTrue(Mathf.Abs(card.ArtNodeRotationDeg - 180f) < 0.5f,
                    $"★过渡必须收敛到 180（实得 {card.ArtNodeRotationDeg}）");

                string src = Read("Script/UI/CardUI.cs");
                Assert.IsTrue(src.Contains("public void BeginArtInvertFrom(float fromDeg)"),
                    "★卡图倒置必须有跨重建接续入口（`ApplyAll` 靠它播动画）");
                Assert.IsFalse(src.Contains("TweenProperty(art, \"rotation_degrees\""),
                    "★不得用 Tween 做这件事：节点每次快照都重建，旧节点上的 Tween 回调必丢");
            }
            finally { root.Free(); }
        }

        /// <summary>
        /// 【2026-11-27】重建不重播：普通快照刷新时旧姿态与新状态都是"倒置/正立" ⇒ 不许重转一圈。
        ///
        /// ⚠ 如实记录：这条**不是**靠 `BeginArtInvertFrom` 内部的判等短路守住的 —— 实测把短路去掉
        /// 也不会红（from=180→target=180 本来就没有可观测的视觉差异）。真正的守卫是 `ApplyAll` 里
        /// 的 `invUi.IsInverted != old.Inverted` 条件（旧新一致时**根本不会调用**接续），
        /// 那个条件由 `TestTransform_倒置跨重建接线完整` 用源码契约锁住。
        /// 本用例守的是另一半：**回退（180→0）必须真的转起来并收敛**，负例＝把 `BeginArtInvertFrom`
        /// 改成直接落位 ⇒ 这里第一条断言红（实得 0）。
        /// </summary>
        public void TestTransform_UI倒置重建不重播()
        {
            var root = new Control { Name = "TransformArtFirstPoseRoot", Size = new Vector2(1280, 720) };
            Host().AddChild(root);
            var card = MakeCard(root);
            try
            {
                card.SetInverted(true);
                card.BeginArtInvertFrom(180f);   // 旧姿态本来就是倒的 ⇒ 普通重建
                Assert.IsTrue(Mathf.Abs(card.ArtNodeRotationDeg - 180f) < 0.01f,
                    $"★旧新一致的普通重建必须直接落位（实得 {card.ArtNodeRotationDeg}）—— 否则每次刷新都重转一圈");

                card.SetInverted(false);         // 变回原卡（版本号变动回退）
                card.BeginArtInvertFrom(180f);   // 旧姿态是倒的 ⇒ 这一下要转回来
                Assert.IsTrue(card.ArtNodeRotationDeg > 179f,
                    "★回退同样要转：起点仍是旧角 180，随后逐帧落到 0");
                for (int i = 0; i < 300; i++) card._Process(1.0 / 60.0);
                Assert.IsTrue(Mathf.Abs(card.ArtNodeRotationDeg) < 0.5f,
                    $"回退过渡必须收敛到 0（实得 {card.ArtNodeRotationDeg}）");
            }
            finally { root.Free(); }
        }

        /// <summary>姿态采集/接续的**接线**必须在：`CardPose` 记倒置位、`ApplyAll` 比对后接续。
        /// 这条是 headless 跑不到的地方（`ApplyAll` 要真实节点树 + 账本），故用源码契约锁住。</summary>
        public void TestTransform_倒置跨重建接线完整()
        {
            string pose = Read("Script/UI/CardMoveAnim.cs");
            Assert.IsTrue(pose.Contains("public readonly bool Inverted;"),
                "`CardPose` 必须记上一帧是否倒置（否则新节点无从知道该从哪个角转过来）");
            // 断言串带**行首缩进**：整行被注释掉（`// ` 前缀）时不再命中，
            // 否则"注释掉也算有"会让这条守门形同虚设（本项目源码契约惯例：先剔整行注释）。
            Assert.IsTrue(pose.Contains("                if (card is CardUI invUi && invUi.IsInverted != old.Inverted)"),
                "`ApplyAll` 必须比对旧姿态的倒置位（这是转变动画唯一触发点）");
            Assert.IsTrue(pose.Contains("                    invUi.BeginArtInvertFrom(old.Inverted ? 180f : 0f);"),
                "`ApplyAll` 必须把旧角喂给接续入口");

            string arena = Read("Script/UI/ArenaOl.cs");
            Assert.IsTrue(arena.Contains("InvertedOf(ui)"),
                "姿态采集必须写入真实的倒置位（`CaptureSnapshotPositions` / `WriteLedger`）");
        }

        /// <summary>排版唯一入口 `CardLayoutHelper` 必须认得倒置（否则秘社卡那类非 CardUI 的卡不会倒）。</summary>
        public void TestTransform_排版认倒置标记()
        {
            string src = Read("Script/UI/CardLayoutHelper.cs");
            Assert.IsTrue(src.Contains("public static bool IsInverted(Control card)"),
                "`CardLayoutHelper` 必须提供 `IsInverted` 判据（排版只消费标记，不各自判断）");
            Assert.IsTrue(src.Contains("invertedPose ? 180f : 0f"),
                "非 CardUI 的兜底也必须叠加倒置角（秘社卡没有过渡通道）");
        }

        /// <summary>UI 侧"谁把权威态同步给显示"必须有唯一收口：ArenaOl.SetupCardUI + Context.CouncilCardUI.Setup。</summary>
        public void TestTransform_UI同步收口()
        {
            string arena = Read("Script/UI/ArenaOl.cs");
            Assert.IsTrue(arena.Contains("ui.SetInverted(inst.IsTransformed)"),
                "`SetupCardUI` 必须把实例的转变态同步给 CardUI（否则角色/附属卡永远不倒置）");

            string council = Read("Script/UI/CouncilCardUI.cs");
            Assert.IsTrue(council.Contains("SetInverted(council.IsTransformed)"),
                "秘社卡 `Setup` 必须同步转变态（MSJZ02 这类秘社转变靠这一句）");
        }

        /// <summary>口径"悬浮 UI 也要倒置"：预览卡图必须整体翻过来（180°＝横竖各翻一次）。</summary>
        public void TestTransform_悬浮预览倒置()
        {
            string src = Read("Script/UI/CardHoverPreview.cs");
            Assert.IsTrue(src.Contains("_image.FlipH = inverted") && src.Contains("_image.FlipV = inverted"),
                "悬浮预览必须用 FlipH+FlipV 做 180° 倒置（等价于绕中心转 180°，且不用重算 pivot）");
            Assert.IsTrue(src.Contains("inst?.IsTransformed == true"),
                "倒置判据必须读实例的转变标记");
        }

        /// <summary>
        /// 【转变·2026-11-27】**端到端接线**：模拟一次快照重建（旧节点未倒置 → 新节点已按实例态建成 180），
        /// 由 `CardMoveAnim.ApplyAll` 接续后，新节点的卡图必须从旧角 0 起步并逐帧转过去。
        ///
        /// 这条与上面的"源码契约"互补：那个只能证明代码写了，这个证明**真的会跑**。
        /// 负例：去掉 `ApplyAll` 里的接续调用 ⇒ 新节点停在 180（第一断言红）。
        /// </summary>
        public void TestTransform_重建后由ApplyAll接续播放转变()
        {
            var root = new Control { Name = "TransformApplyAllRoot", Size = new Vector2(1280, 720) };
            Host().AddChild(root);
            var oldCard = MakeCard(root);       // 旧节点：未倒置（上一帧）
            var newCard = MakeCard(root);       // 新节点：SetupCardUI 按"已转变"建成 180
            try
            {
                newCard.SetInverted(true);
                Assert.IsTrue(Mathf.Abs(newCard.ArtNodeRotationDeg - 180f) < 0.01f,
                    "前置：新节点落地即 180");

                var from = new System.Collections.Generic.Dictionary<string, CardPose>
                {
                    ["trk"] = new CardPose(Vector2.Zero, true, 1f, 0f, oldCard.IsInverted),
                };
                var map = new System.Collections.Generic.Dictionary<string, Control> { ["trk"] = newCard };
                CardMoveAnim.ApplyAll(map, from);

                Assert.IsTrue(newCard.ArtNodeRotationDeg < 1f,
                    $"★重建后卡图必须回到旧角 0 再转（实得 {newCard.ArtNodeRotationDeg}）—— 否则转变是瞬变");

                for (int i = 0; i < 10; i++) newCard._Process(1.0 / 60.0);
                float mid = newCard.ArtNodeRotationDeg;
                Assert.IsTrue(mid > 1f && mid < 179f, $"★必须真的在转（10 帧后实得 {mid}）");

                for (int i = 0; i < 300; i++) newCard._Process(1.0 / 60.0);
                Assert.IsTrue(Mathf.Abs(newCard.ArtNodeRotationDeg - 180f) < 0.5f,
                    $"★最终落到 180（实得 {newCard.ArtNodeRotationDeg}）");
            }
            finally { root.Free(); }
        }
    }
}
