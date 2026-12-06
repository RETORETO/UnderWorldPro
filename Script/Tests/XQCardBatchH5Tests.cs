using System.Collections.Generic;
using Godot;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【XQ 卡效果·批 H5】代价型动态 X（2026-11-03）。
    /// XQ050 电磁风暴（事务卡，策略/灾难，费用 3）：
    /// 「**额外费用：牺牲一个资产。 行动：消灭所有印刷费用小于或等于 X 的附属。X 为你所牺牲的资产的印刷费用。**」
    ///
    /// 用户 2026-11-03 裁定：「事务卡上面写**行动**是正常写法，JC 中很多卡都是这样的；
    /// 门禁可以参考其他只写了行动两字的事务；**没有取值通道可以增加原语**」。
    ///
    /// 本批新增三个原语（全部是"加"，不动既有分支 —— 新规 D）：
    ///  · `ExtraCostKind.SacrificeAsset`（候选＝本方资产区）+ `TurnManager.GetExtraCostSacrificeAssetCandidates`；
    ///  · `StackEntry.ExtraCostCardUid` → 结算前一刻 `EffectEngine.NoteCostProduct` 播种（代价在**入堆叠之前**
    ///    就付清了，结算时那张资产早进墓地 ⇒ 必须随条目把 UID 带过去）；
    ///  · `ActionVerb.DestroyAllWithCostAtMost`（按**印刷费用**筛的群体消灭，与按标志数筛的
    ///    `DestroyWithMinCounters` 分工，不互相改写）。
    ///
    /// ⚠ 本套件最容易假绿的地方：**"X 取错" 与 "X 取对" 在候选数量上未必不同**。故行为用例都把
    /// 附属的费用铺开成 0/1/2/3 四档，并断言"恰好 ≤X 的那几张没了、别的还在"——只断言"有东西被消灭"抓不到取错。
    /// </summary>
    public class XQCardBatchH5Tests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/XQ/";

        // ==================== 夹具 ====================

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261113 };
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

        private static string Area(GameInitializer game, int index)
            => game.AreaManager.GetOrderedAreaUids()[index];

        /// <summary>探针角色（用来给附属当宿主，避免附属挂在空气上）。</summary>
        private static CardInstance Host(GameInitializer game, string uid, int pid, string area)
        {
            var tpl = new PlayerCardData
            {
                UID = uid,
                CardName = "宿主_" + uid,
                Cost = 0,
                CategoryFlag = CardCategory.Character,
                Defense = 3,
            };
            tpl.SubCategories.Add("人类");
            tpl._effectsInjected = true;
            var c = game.CardManager.CreateCardInstance(tpl, pid);
            game.ZoneManager.MoveToArea(c, area, pid);
            return c;
        }

        /// <summary>探针附属（印刷费用＝cost，本套件唯一的筛选维度）。</summary>
        private static CardInstance Attachment(GameInitializer game, string uid, int cost, int pid, string area)
        {
            var tpl = new PlayerCardData
            {
                UID = uid,
                CardName = $"附属{cost}_" + uid,
                Cost = cost,
                CategoryFlag = CardCategory.Attachment,
                Defense = -1,
            };
            tpl._effectsInjected = true;
            var c = game.CardManager.CreateCardInstance(tpl, pid);
            game.ZoneManager.MoveToAttachedZone(c, area, pid);
            return c;
        }

        /// <summary>探针资产（印刷费用＝cost；进资产区，同时也是可横置的费用来源）。</summary>
        private static CardInstance AssetOfCost(GameInitializer game, string uid, int cost, int pid)
        {
            var tpl = new PlayerCardData
            {
                UID = uid,
                CardName = $"资产{cost}_" + uid,
                Cost = cost,
                CategoryFlag = CardCategory.Attachment,
                Defense = -1,
            };
            tpl.Colors.Add(CardColor.Gray);
            tpl._effectsInjected = true;
            var c = game.CardManager.CreateCardInstance(tpl, pid);
            game.ZoneManager.MoveToAsset(c, pid);
            return c;
        }

        /// <summary>备好费用（每张未横置资产 ＝ 1 点无色费用，见 `PlayerManager.GetAvailableMana`）。</summary>
        private static void PlayableFor(GameInitializer game, int pid, int mana)
        {
            var tm = game.TurnManager;
            tm.FirstPlayerId = pid;
            tm.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;
            tm.PriorityPlayerId = pid;
            for (int i = 0; i < mana; i++)
                AssetOfCost(game, $"T_xqh5_fund_{pid}_{i}", 0, pid);
        }

        private static CardInstance CardInHand(GameInitializer game, string uid, int pid)
        {
            var c = game.CardManager.CreateCardInstance(Load(uid), pid);
            game.ZoneManager.MoveToHand(c, pid);
            return c;
        }

        private static void ResolveStack(GameInitializer game)
        {
            for (int i = 0; i < 12 && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
        }

        // ==================== ① 结构 ====================

        /// <summary>结构：额外费用＝牺牲一个资产（必须支付）；行动＝群体消灭费用≤X 的附属；X 跨动作取自代价卡。</summary>
        public void TestXQ050_结构_牺牲资产换群体消灭费用不超X的附属()
        {
            var tmpl = Load("XQ050_diancifengbao");

            Assert.IsNotNull(tmpl.ExtraCost, "卡文『额外费用：牺牲一个资产』必须在卡级声明 ExtraCost");
            Assert.AreEqual(ExtraCostKind.SacrificeAsset, tmpl.ExtraCost.Kind,
                "候选集合是**资产区**，不是争夺区角色 ⇒ 必须是 SacrificeAsset（用 SacrificeCharacter 会恒无候选）");
            Assert.IsTrue(tmpl.ExtraCost.Mandatory, "无条件支付类：没有资产就不能打出");

            var e = Find(tmpl, "XQ050_1_DestroyAttachmentsCostAtMostX");
            Assert.IsNotNull(e, "应有『行动：消灭所有印刷费用≤X 的附属』这条效果");
            Assert.AreEqual(EffectTiming.OnSorceryCast, e.Timing, "事务卡『行动』＝打出即结算（用户裁定同 JC 口径）");
            Assert.AreEqual(PlayTiming.MainPhase, e.PlayTiming, "卡文没有『快速』⇒ 主阶段档");
            Assert.IsTrue(e.Forced, "卡文没有『你可以』⇒ 强制");

            Assert.AreEqual("上一条动作卡:印刷费用", e.ValueExpr,
                "X＝**所牺牲资产**的印刷费用 ⇒ 跨动作取值（代价卡由引擎播种成『上一条动作产出的卡』）");
            Assert.AreEqual(TargetKind.None, e.Target.Kind, "『所有』⇒ 不需要选目标");
            Assert.IsFalse(e.Target.NeedsSelection, "无需玩家选目标");

            Assert.AreEqual(1, e.Actions.Count, "一条动作：群体消灭");
            Assert.AreEqual(ActionVerb.DestroyAllWithCostAtMost, e.Actions[0].Verb, "按印刷费用筛的群体消灭");
            Assert.AreEqual("$X", e.Actions[0].Args[0], "上限必须是动态值占位符（写死数字就丢了 X）");
            Assert.AreEqual("附属", e.Actions[0].Args[1], "集合＝附属（不是角色）");
            Assert.AreEqual("任意", e.Actions[0].Args[2], "『所有』⇒ 不分敌我");
        }

        // ==================== ② 行为 ====================

        /// <summary>
        /// 行为：牺牲**印刷费用 2** 的资产 → X=2 → 场上的附属按费用分档，**只剩费用 3 的那张**。
        /// 附属 0/1/2 分布在双方阵营，验证"不限敌我"。
        /// </summary>
        [Scenario("SCN-EFFECT-FACTS-XQ050-PAID-COST")]
        public void TestXQ050_结算按牺牲时记录的印刷费用()
        {
            var game = NewGame();
            PlayableFor(game, 1, 4);
            TestGateway.Install(game, new AutoAnswerGateway());
            string area = Area(game, 0);
            var asset = AssetOfCost(game, "effect_facts_asset", 2, 1);
            Host(game, "effect_facts_host", 1, area);
            var attachment = Attachment(game, "effect_facts_attachment", 3, 1, area);
            var card = CardInHand(game, "XQ050_diancifengbao", 1);
            Assert.IsTrue(game.TurnManager.PlayCard(1, card.UID, null, null, null, -1, asset.UID));
            Assert.AreEqual(CardZone.Graveyard, asset.CurrentZone);

            // 用本例独有的模板模拟代价对象事后换面，避免依赖当前卡池能否让该资产转变。
            asset.PlayerTemplate.Cost = 4;
            ResolveStack(game);

            Assert.AreEqual(CardZone.AttachedZone, attachment.CurrentZone, "X 仍为牺牲时的 2");
        }

        [Scenario("SCN-XQ050-ADMISSION-95DFA08C44")]
        public void TestXQ050_牺牲二费资产只清掉费用不超二的附属()
        {
            var game = NewGame();
            PlayableFor(game, 1, 4);              // 4 张 0 费资金（够付 3 费）
            TestGateway.Install(game, new AutoAnswerGateway());
            var a0 = Area(game, 0);
            var a1 = Area(game, 1);

            var cost2Asset = AssetOfCost(game, "T_xqh5_sac2", 2, 1);   // 被牺牲的那个（印刷费用 2）
            Host(game, "T_xqh5_host1", 1, a0);
            var att0 = Attachment(game, "T_xqh5_att0", 0, 1, a0);
            var att1 = Attachment(game, "T_xqh5_att1", 1, 2, a1);     // 对手的，也要被清
            var att2 = Attachment(game, "T_xqh5_att2", 2, 2, a0);
            var att3 = Attachment(game, "T_xqh5_att3", 3, 1, a1);     // 费用 3 > X ⇒ 留着

            var card = CardInHand(game, "XQ050_diancifengbao", 1);

            Assert.IsTrue(game.TurnManager.PlayCard(1, card.UID, null, null, null, -1, cost2Asset.UID),
                "前置：牺牲指定资产后应能打出（费用 3，已备 4 点）");

            Assert.AreEqual(CardZone.Graveyard, cost2Asset.CurrentZone, "额外费用在**入堆叠之前**就支付：资产已进墓地");
            Assert.IsFalse(game.StackManager.IsEmpty, "前置：事务卡已入堆叠");

            ResolveStack(game);

            Assert.AreEqual(CardZone.Graveyard, att0.CurrentZone, "印刷费用 0 ≤ X=2 ⇒ 被消灭");
            Assert.AreEqual(CardZone.Graveyard, att1.CurrentZone, "印刷费用 1 ≤ X=2 ⇒ 被消灭（对手的也算，『所有』）");
            Assert.AreEqual(CardZone.Graveyard, att2.CurrentZone, "印刷费用 2 ＝ X ⇒ 被消灭（『小于**或等于**』）");
            Assert.AreEqual(CardZone.AttachedZone, att3.CurrentZone,
                "印刷费用 3 > X=2 ⇒ 必须留着（这条是『X 取对了』的判别位：取错成『全部消灭』或『什么都没消灭』都会红）");
            Assert.AreEqual(CardZone.Graveyard, card.CurrentZone, "事务卡结算后进墓地");
        }

        /// <summary>
        /// 行为：牺牲**印刷费用 0** 的资产 → X=0 ⇒ **效果仍然成立**，只清掉 0 费附属。
        /// 守的是两处：`上一条动作卡` 求值 0 时不得被"X=0 ⇒ 不算发动"整条吞掉；
        /// `DestroyAllWithCostAtMost` 收到 0 时不得当成"上限缺失"而早退。
        ///
        /// ⚠ **本用例抓不到"X 求值失败"**：`SubstituteValueArgs` 在无当前值时回落到 0，
        /// 与"真的取到 0"结果完全相同（同值假绿）。"X 是否真的取自代价卡"由
        /// <see cref="TestXQ050_牺牲二费资产只清掉费用不超二的附属"/> 负责证明（已做负例：摘掉播种即红在那里）。
        /// </summary>
        [Scenario("SCN-XQ050-ADMISSION-92FBD95B05")]
        public void TestXQ050_牺牲零费资产时X为零仍照常结算()
        {
            var game = NewGame();
            PlayableFor(game, 1, 4);
            TestGateway.Install(game, new AutoAnswerGateway());
            var a0 = Area(game, 0);

            var zeroAsset = AssetOfCost(game, "T_xqh5_sac0", 0, 1);
            Host(game, "T_xqh5_host2", 1, a0);
            var att0 = Attachment(game, "T_xqh5_zero_att0", 0, 1, a0);
            var att1 = Attachment(game, "T_xqh5_zero_att1", 1, 1, a0);

            var card = CardInHand(game, "XQ050_diancifengbao", 1);
            Assert.IsTrue(game.TurnManager.PlayCard(1, card.UID, null, null, null, -1, zeroAsset.UID),
                "前置：牺牲 0 费资产应能打出");
            ResolveStack(game);

            Assert.AreEqual(CardZone.Graveyard, att0.CurrentZone, "X=0：印刷费用 0 的附属被消灭（效果**没有被 X=0 吞掉**）");
            Assert.AreEqual(CardZone.AttachedZone, att1.CurrentZone, "印刷费用 1 > X=0 ⇒ 留着");
        }

        /// <summary>行为：资产区里没有资产 ⇒ **整张不能打出**（额外费用必须支付，fail-closed）。</summary>
        [Scenario("SCN-XQ050-ADMISSION-9C9118C49F")]
        public void TestXQ050_资产区为空时不能打出()
        {
            var game = NewGame();
            var tm = game.TurnManager;
            tm.FirstPlayerId = 1;
            tm.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;
            tm.PriorityPlayerId = 1;
            TestGateway.Install(game, new AutoAnswerGateway());
            var a0 = Area(game, 0);

            // ⚠ 费用必须走**临时费用**、不能靠资产区垫：资产既是"费用来源"又是"牺牲候选"，
            // 用资产备费就永远造不出"付得出钱但没有资产可牺牲"的局面，那样这条用例会因为
            // **费用不足**而通过（假绿：红在别的断言上）。临时费用与资产区互不相干。
            game.PlayerManager.GrantTemporaryMana(1, 5);
            Assert.AreEqual(0, game.ZoneManager.GetZoneCards(CardZone.AssetZone, 1).Count,
                "前置：本方资产区必须是空的");
            AssetOfCost(game, "T_xqh5_enemy_asset", 1, 2);   // 只有对手有资产

            Host(game, "T_xqh5_host3", 1, a0);
            var card = CardInHand(game, "XQ050_diancifengbao", 1);

            Assert.IsFalse(game.TurnManager.PlayCard(1, card.UID, null, null, null, -1, null),
                "本方资产区为空 ⇒ 额外费用付不出，整张不能打出（不能悄悄跳过代价）");
            Assert.AreEqual(CardZone.AssetZone, game.ZoneManager.GetZoneCards(CardZone.AssetZone, 2)[0].CurrentZone,
                "对手的资产不是候选，不会替本方付代价");
            Assert.AreEqual(CardZone.Hand, card.CurrentZone, "打出被拒 ⇒ 卡留在手牌");
            Assert.IsTrue(game.StackManager.IsEmpty, "打出被拒 ⇒ 没有条目入堆叠");
        }

        /// <summary>负例：把**对手的资产**指定成牺牲对象 ⇒ 拒绝打出（指定必须命中本方候选）。</summary>
        [Scenario("SCN-XQ050-ADMISSION-DBCCE97372")]
        public void TestXQ050_指定对手资产作牺牲被拒()
        {
            var game = NewGame();
            PlayableFor(game, 1, 4);
            TestGateway.Install(game, new AutoAnswerGateway());
            var a0 = Area(game, 0);

            AssetOfCost(game, "T_xqh5_own_asset", 1, 1);
            var enemyAsset = AssetOfCost(game, "T_xqh5_enemy_asset2", 2, 2);
            Host(game, "T_xqh5_host4", 1, a0);

            var card = CardInHand(game, "XQ050_diancifengbao", 1);

            Assert.IsFalse(game.TurnManager.PlayCard(1, card.UID, null, null, null, -1, enemyAsset.UID),
                "『牺牲一个资产』＝本方资产；指定对手资产必须被拒（fail-closed，不许换成别的东西凑数）");
            Assert.AreEqual(CardZone.AssetZone, enemyAsset.CurrentZone, "对手资产原地不动");
            Assert.AreEqual(CardZone.Hand, card.CurrentZone, "卡留在手牌");
        }

        /// <summary>
        /// 负例·直接打动词：费用上限写成非数字（作者把 `$X` 写错成 `"X"` 之类）⇒ **动作无效、一张都不消灭**。
        /// 守的是 `DestroyAllWithCostAtMost` 的 fail-closed：上限取不到时**绝不能当成"上限 0"**去扫场
        /// （那会把一批 0 费附属误杀，卡文语义是"按 X 筛"）。用例只放 0 费与 1 费两张附属，
        /// 断言"两张都还在"——若退回"上限 0"兜底，0 费那张会消失，断言立刻红。
        /// ⚠ 为什么不用真实卡打出来触发：`SubstituteValueArgs` 永远把 `$X` 换成一个**数字**，
        /// 走真实卡路径取不到非法上限，这条守卫只能直调动词覆盖。
        /// </summary>
        [Scenario("SCN-XQ050-ADMISSION-314F9C3B27")]
        public void TestXQ050_费用上限非法时动作无效不误杀()
        {
            var game = NewGame();
            TestGateway.Install(game, new AutoAnswerGateway());
            var a0 = Area(game, 0);

            Host(game, "T_xqh5_host5", 1, a0);
            var att0 = Attachment(game, "T_xqh5_guard_att0", 0, 1, a0);
            var att1 = Attachment(game, "T_xqh5_guard_att1", 1, 2, a0);

            var probe = new PlayerCardData
            {
                UID = "T_xqh5_probe_verb",
                CardName = "探针_动词",
                Cost = 0,
                CategoryFlag = CardCategory.Sorcery,
                Defense = -1,
            };
            probe._effectsInjected = true;
            var src = game.CardManager.CreateCardInstance(probe, 1);
            game.ZoneManager.MoveToGraveyard(src, 1);   // 随便放个合法区域，仅作效果来源

            var data = new EffectData
            {
                EffectId = "T_xqh5_bad_cap",
                Timing = EffectTiming.OnSorceryCast,
                Forced = true,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Godot.Collections.Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.DestroyAllWithCostAtMost,
                        Args = new Godot.Collections.Array<string> { "X", "附属", "任意" },   // ← 非法上限
                    },
                },
            };

            game.EffectEngine.ResolveEffect(data, src, null);

            Assert.AreEqual(CardZone.AttachedZone, att0.CurrentZone, "上限非法 ⇒ 动作无效：0 费附属**不能**被顺手清掉");
            Assert.AreEqual(CardZone.AttachedZone, att1.CurrentZone, "1 费附属同样留着");
        }
    }
}
