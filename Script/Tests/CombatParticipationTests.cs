using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【"参与对抗"的**所有**消费点】用户 2026-10-30 报障"已横置的吸血鬼也能触发 JC034"之后，
    /// 要求检查**其他同类条件效果**（他点名"比如杀伤"）。
    ///
    /// 规则本体只有一句（`CombatManager` 抬头 + `AreaStatsCalculator`）：**横置的角色不提供任何能力值**
    /// ⇒ 它**没有参与**这次对抗。由此推出两类谓词必须分开，不能共用：
    ///
    /// | 卡文措辞 | 谓词 | 要求"本卡出力"？ |
    /// |---|---|---|
    /// | "你在一场战斗中获胜"（威名）、"你赢取本地区时"（JC079 圣婴 / JC120 庄严圣像） | `WinnerIsSelfInSameArea` | **否** |
    /// | "…**所参与**的战斗/调查对抗"（JC022 引路仙子 / JC072 博学的贤者） | `WinnerIsSelfInSameAreaWithSelfParticipating` | **是**（争夺区 + 本方 + 角色 + 未横置） |
    /// | "若有本方 X 角色**参与了**这次对抗"（JC034 心兽之道） | `WinnerIsSelfWithAllySubCategoryInCombatArea` | **是**（同上，另加子类别） |
    /// | "拥有**杀伤**的角色**参与了**战斗对抗并获胜"（杀伤 N 关键词） | 无谓词，`CombatManager.KillBonus` 直接求和 | **是** |
    ///
    /// 本套件把四条判据钉住：
    ///  ① 杀伤：横置的杀伤角色**不加**可分配伤害；多个累加；对手的不算；
    ///  ② JC022 / JC072 的数据层确实声明了新谓词（防被改回旧谓词）；
    ///  ③ 新谓词的四条边界（横置 / 敌方获胜 / 别的地区 / 不在争夺区）；
    ///  ④ **旧谓词不能被顺手改严**：威名一类卡文没写"参与"，横置也必须照常成立；
    ///  ⑤ 调试命令 `battle` 不得把杀伤加两遍（`ResolveCombatFromDebug` 曾在下游已加的基础上又加一次）。
    /// </summary>
    public class CombatParticipationTests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/JC/";
        private const string Predicate = "WinnerIsSelfInSameAreaWithSelfParticipating";

        // ==================== 辅助 ====================

        private static GameInitializer NewGame(int areas = 2)
        {
            var game = new GameInitializer { DebugSeed = 34 };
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

        private static PlayerCardData Probe(string uid)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = 0,
                CategoryFlag = CardCategory.Character, Defense = 3,
            };
            tmpl._effectsInjected = true;
            return tmpl;
        }

        /// <summary>放到争夺区并让持续效果（杀伤属性等）生效——`RegisterPersistent` 是持续授予的注册入口。</summary>
        private static CardInstance OnField(GameInitializer game, PlayerCardData tmpl, int playerId, string area)
        {
            var card = game.CardManager.CreateCardInstance(tmpl, playerId);
            game.ZoneManager.MoveToArea(card, area, playerId);
            EffectEngine.Instance.RegisterPersistent(card);
            return card;
        }

        private static EffectData FindEffect(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        private static bool Eval(string predicate, CardInstance source, int winner, string area)
            => EffectEngine.Instance.EvaluateCondition(predicate, source, source, source, winner, area, null);

        /// <summary>
        /// 用调试入口跑一次**战斗对抗获胜**（基础获胜点数固定 3），返回窗口实际拿到的 `diff`
        /// （＝基础点数 ＋ 杀伤加成）。窗口一开就关，模拟"玩家分完伤害"。
        /// </summary>
        private static int StrengthDiff(GameInitializer game, int areaNo)
        {
            int captured = -1;
            void Handler(CombatManager.CombatType type, int winner, int diff, int no, System.Action onResolved)
            {
                captured = diff;
                onResolved?.Invoke();
            }
            game.CombatManager.OnCombatWindowRequired += Handler;
            try
            {
                game.CombatManager.ResolveCombatFromDebug(CombatManager.CombatType.Strength, areaNo, 1, 3);
            }
            finally
            {
                game.CombatManager.OnCombatWindowRequired -= Handler;
            }
            return captured;
        }

        // ==================== ① 杀伤 N ====================

        [Scenario("SCN-WM059-WIRING-D1036C2563")]
        [Scenario("SCN-WM059-BOUNDARY-D1036C2563")]
        public void TestWM059_杀伤一只增加本区实际参战方的可分配伤害()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var card = OnField(game, JzWmFixture.Load("WM", "WM059_yuyetufu"), 1, areas[0]);
            Assert.AreEqual(1, card.GetAttribute("杀伤"));
            Assert.AreEqual(4, StrengthDiff(game, 1));
            card.SetTapped(true);
            Assert.AreEqual(3, StrengthDiff(game, 1));
            card.SetTapped(false);
            game.ZoneManager.ChangeController(card, 2);
            Assert.AreEqual(3, StrengthDiff(game, 1));
        }

        /// <summary>
        /// 【B-JC016-1】卡文："拥有杀伤效果的角色**如果参与了战斗对抗并且获胜**，可分配伤害增加 X。"
        /// 横置的角色不提供能力值 ⇒ 没参与 ⇒ 不加。负例：去掉 `KillBonus` 里的参与判定 ⇒ 这里会读到 4 而不是 3。
        /// </summary>
        public void TestParticipation_横置的杀伤角色不加可分配伤害()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var killer = OnField(game, Load("JC016_zhixingbujingrui"), 1, areas[0]);
            Assert.AreEqual(1, killer.GetAttribute("杀伤"), "前置：JC016 授予杀伤1");

            Assert.AreEqual(4, StrengthDiff(game, 1),
                "未横置的杀伤角色参战并获胜 ⇒ 基础3 + 杀伤1；**且只能加一次**"
                + "（`ResolveCombatFromDebug` 曾在下游已加的基础上又加一遍 ⇒ 会读到 5）");

            killer.SetTapped(true);
            Assert.AreEqual(3, StrengthDiff(game, 1),
                "已横置 ⇒ 不提供战力 ⇒ 没有参与这次对抗 ⇒ 杀伤不得计入（旧 `KillBonus` 只看控制者+角色，这里会读到 4）");

            killer.SetTapped(false);
            Assert.AreEqual(4, StrengthDiff(game, 1), "重置后又算参与（证明排除的是横置而不是这张卡）");
        }

        /// <summary>【B-JC016-1】多个杀伤累加；**对手**的杀伤不算进我方可分配伤害；不在对抗地区的也不算。</summary>
        [Scenario("SCN-JC-ADMIT-046-KILL")]
        public void TestParticipation_杀伤只算本方且只算本地区()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var a = OnField(game, Load("JC016_zhixingbujingrui"), 1, areas[0]);   // 杀伤1
            var b = OnField(game, Load("JC046_wumiantuluzhe"), 1, areas[0]);      // 杀伤2
            var enemy = OnField(game, Load("JC046_wumiantuluzhe"), 2, areas[0]);  // 对手的杀伤2
            var elsewhere = OnField(game, Load("JC046_wumiantuluzhe"), 1, areas[1]); // 本方、但在别的地区

            Assert.AreEqual(1, a.GetAttribute("杀伤"), "前置：JC016 = 杀伤1");
            Assert.AreEqual(2, b.GetAttribute("杀伤"), "前置：JC046 = 杀伤2");

            Assert.AreEqual(6, StrengthDiff(game, 1), "基础3 + 本方两张杀伤(1+2)；对手的与别地区的不计");

            elsewhere.SetTapped(true);
            enemy.SetTapped(true);
            Assert.AreEqual(6, StrengthDiff(game, 1), "横置别人的卡不影响本方加成（排除项按本方算）");
        }

        // ==================== ②③ "…所参与的对抗"（JC022 / JC072） ====================

        /// <summary>【B-JC022-1】【B-JC072-1】数据层：这两张卡的卡文是"**其所参与**的对抗"，必须声明要求参与的谓词。</summary>
        public void TestParticipation_所参与的对抗必须声明参与谓词()
        {
            var fairy = Load("JC022_yinluxianzi");
            var sage = Load("JC072_boxuedexianzhe");

            var e1 = FindEffect(fairy, "JC022_A_DrawOnCombatWonInSameArea");
            var e2 = FindEffect(sage, "JC072_1_RenownOnInvestigationWon");
            Assert.IsTrue(e1 != null, "JC022 应有抓牌效果");
            Assert.IsTrue(e2 != null, "JC072 应有获得声望效果");
            Assert.AreEqual(Predicate, e1.Condition?.Predicate,
                "JC022 卡文『当你赢得引路仙子**所参与**的战斗对抗时』⇒ 必须要求本卡参与（横置不算）");
            Assert.AreEqual(Predicate, e2.Condition?.Predicate,
                "JC072 卡文『当你赢得其**所参与**的调查对抗时』⇒ 同上");
        }

        /// <summary>【B-JC022-1】【B-JC072-1】谓词四边界：横置 / 敌方获胜 / 别的地区 / 不在争夺区。</summary>
        [Scenario("SCN-JC-ADMIT-072-RENOWN")]
        public void TestParticipation_所参与的对抗要求自身未横置()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var fairy = OnField(game, Load("JC022_yinluxianzi"), 1, areas[0]);
            var sage = OnField(game, Load("JC072_boxuedexianzhe"), 1, areas[0]);

            Assert.IsTrue(Eval(Predicate, fairy, 1, areas[0]), "前置：未横置、本方获胜、同一地区 → 满足");
            Assert.IsTrue(Eval(Predicate, sage, 1, areas[0]), "前置：同上（调查对抗共用同一判定）");

            Assert.IsFalse(Eval(Predicate, fairy, 2, areas[0]), "敌方获胜 → 不满足");
            Assert.IsFalse(Eval(Predicate, fairy, 1, areas[1]), "别的地区获胜 → 不满足");

            fairy.SetTapped(true);
            sage.SetTapped(true);
            Assert.IsFalse(Eval(Predicate, fairy, 1, areas[0]),
                "已横置 ⇒ 不提供能力值 ⇒ 没有参与这次对抗 ⇒ 不满足（旧谓词 `WinnerIsSelfInSameArea` 会误判为满足）");
            Assert.IsFalse(Eval(Predicate, sage, 1, areas[0]), "同上（JC072 侧）");

            fairy.SetTapped(false);
            sage.SetTapped(false);
            Assert.IsTrue(Eval(Predicate, fairy, 1, areas[0]), "重置后又算参与");

            // 离开争夺区（回手牌）→ 不参与
            game.ZoneManager.MoveToHand(fairy, 1);
            Assert.IsFalse(Eval(Predicate, fairy, 1, areas[0]), "不在争夺区 → 不参与");
        }

        // ==================== ④ 旧谓词不得被顺手改严 ====================

        /// <summary>
        /// 威名 / JC079 圣婴 / JC120 庄严圣像的卡文**没有**写"参与"（"你在一场战斗中获胜"/"你赢取本地区时"），
        /// 所以它们继续用 `WinnerIsSelfInSameArea`：本卡横置也照常成立（威名的横置门禁由
        /// `RequireSourceUntapped` 单独承担，不该混进谓词）。
        /// 这条是**反向护栏**：若有人为了让"参与"统一而去改旧谓词，这里立刻红。
        /// </summary>
        public void TestParticipation_不要求参与的旧谓词不受横置影响()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var ally = OnField(game, Probe("TP_notpart_ally"), 1, areas[0]);

            Assert.IsTrue(Eval("WinnerIsSelfInSameArea", ally, 1, areas[0]), "前置：本方在该地区获胜 → 满足");
            ally.SetTapped(true);
            Assert.IsTrue(Eval("WinnerIsSelfInSameArea", ally, 1, areas[0]),
                "旧谓词不判参与 ⇒ 横置仍成立（威名/圣婴/庄严圣像的卡文没要求本卡出力）");
            Assert.IsFalse(Eval(Predicate, ally, 1, areas[0]),
                "新谓词对同一张卡必须为假 —— 两个谓词的差别只有『是否要求参与』");
        }
    }
}
