using System.Collections.Generic;
using Script.Data.Cards;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.UI.Pm;

namespace Script.Tests
{
    /// <summary>
    /// 【2026-10-31 PM 新命令】`secretduel` / `curb` / `replacearea` 的落地验证。
    ///
    /// 三条命令的共同前提：**命令层只做参数校验与转发**，规则结算一律复用既有收口
    /// （`EffectEngine` 的隐秘对抗四步 / `CurbRule` / `AreaManager` 的换地区三步），
    /// 因此本文件的断言都打在**模型状态**上，不打在日志文字上。
    /// </summary>
    public class PmNewCommandTests : TestRunner
    {
        private static GameInitializer NewGame(int areas = 2)
        {
            var game = new GameInitializer { DebugSeed = 20261031 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            return game;
        }

        private static PlayerCardData Probe(string uid, int cost = 1, int secret = 0)
        {
            var t = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = cost, CategoryFlag = CardCategory.Character,
                Strength = 0, Defense = 1, SecretValue = secret,
            };
            t._effectsInjected = true;
            return t;
        }

        /// <summary>清空双方手牌与牌库，让隐秘对抗"步骤①取牌库顶"的输入完全可控。</summary>
        private static void ClearHandsAndDecks(GameInitializer game)
        {
            for (int pid = 1; pid <= 2; pid++)
            {
                foreach (var c in new List<CardInstance>(game.CardManager.GetHandCardsByOwner(pid)))
                    game.ZoneManager.MoveToGraveyard(c, pid);
                foreach (var c in new List<CardInstance>(game.TurnManager.GetDeckOf(pid)))
                {
                    game.TurnManager.RemoveCardFromDeckOf(pid, c);
                    game.ZoneManager.MoveToGraveyard(c, pid);
                }
            }
        }

        /// <summary>牌库顶放一张（走 `MoveToDeckTop`，否则 `CurrentZone` 不更新 ⇒ 步骤①会被区域校验挡住）。</summary>
        private static CardInstance PutOnDeckTop(GameInitializer game, string uid, int pid, int cost, int secret = 0)
        {
            var c = game.CardManager.CreateCardInstance(Probe(uid, cost, secret), pid);
            game.ZoneManager.MoveToDeckTop(c, pid, toTop: true);
            return c;
        }

        private static string FirstAreaNumberInDeck(GameInitializer game)
        {
            foreach (var c in game.WorldDeckManager.GetAllAreas())
            {
                string n = WorldDeckManager.AreaNumberOf(c?.Template?.UID);
                if (n.Length > 0) return n;
            }
            return null;
        }

        // ==================== ① 更换地区（replacearea） ====================

        /// <summary>
        /// 正常路径：槽位2 换成本地卡组里第一个可用编号 ⇒ 槽位号不变、新地区编号匹配、
        /// **旧实例落到地区卡组底**（不是进计分区 —— 这是与"赢取地区"的唯一差别）。
        /// </summary>
        public void TestReplaceArea_按编号更换成功且旧地区回卡组底()
        {
            var game = NewGame(2);
            var uidsBefore = game.AreaManager.GetOrderedAreaUids();
            Assert.AreEqual(2, uidsBefore.Count, "前置：应有 2 个地区");

            var oldInstance = game.AreaManager.GetAreaInstance(uidsBefore[1]);
            string number = FirstAreaNumberInDeck(game);
            Assert.IsTrue(number != null, "地区卡组不应为空");

            bool ok = game.PMCommandManager.TryExecuteCommand($"replacearea {number} 2", out string error);
            Assert.IsTrue(ok, "按编号更换应成功：" + error);

            var uidsAfter = game.AreaManager.GetOrderedAreaUids();
            Assert.AreEqual(2, uidsAfter.Count, "更换不应改变地区数量");
            Assert.AreEqual(2, game.AreaManager.GetSlotIndex(uidsAfter[1]), "新地区必须占用原槽位号");

            var newInstance = game.AreaManager.GetAreaInstance(uidsAfter[1]);
            Assert.AreEqual(number, WorldDeckManager.AreaNumberOf(newInstance.AreaTemplate.UID),
                "槽位里应是该编号的地区");

            var deck = game.WorldDeckManager.GetAllAreas();
            Assert.IsTrue(ReferenceEquals(deck[deck.Count - 1], oldInstance),
                "旧地区实例应放在地区卡组**底部**");
        }

        /// <summary>
        /// 用户口径：「地区卡组内没有对应卡的时候无效」—— 不是"什么都不换但把旧的放回"，
        /// 而是**整条命令不改动任何状态**（先取后动）。
        /// </summary>
        public void TestReplaceArea_卡组无该编号时整体无效()
        {
            var game = NewGame(2);
            var uidsBefore = game.AreaManager.GetOrderedAreaUids();
            int deckBefore = game.WorldDeckManager.Count;

            bool ok = game.PMCommandManager.TryExecuteCommand("replacearea DQ999 1", out string error);

            Assert.IsFalse(ok, "卡组里没有 DQ999 时必须失败");
            Assert.IsTrue(error != null && error.Contains("没有编号"), "错误信息应说明缺编号，实际：" + error);
            Assert.AreEqual(deckBefore, game.WorldDeckManager.Count, "失败的更换不得改动地区卡组");
            var uidsAfter = game.AreaManager.GetOrderedAreaUids();
            Assert.AreEqual(uidsBefore[0], uidsAfter[0], "失败的更换不得改动场上地区");
        }

        /// <summary>地区号越界 / 非法 ⇒ 失败且不改动。编号对但地区不存在，等价于"无效"。</summary>
        public void TestReplaceArea_地区号越界失败()
        {
            var game = NewGame(2);
            string number = FirstAreaNumberInDeck(game);
            int deckBefore = game.WorldDeckManager.Count;

            bool ok = game.PMCommandManager.TryExecuteCommand($"replacearea {number} 9", out string error);

            Assert.IsFalse(ok, "地区9 不存在时应失败");
            Assert.IsTrue(error != null && error.Contains("地区"), "错误信息应提到地区，实际：" + error);
            Assert.AreEqual(deckBefore, game.WorldDeckManager.Count, "失败时不得从卡组取牌");
        }

        /// <summary>区内卡按"赢取地区步骤3"归位：普通角色回拥有者牌库底。</summary>
        public void TestReplaceArea_区内卡回牌库底()
        {
            var game = NewGame(2);
            var areaUid = game.AreaManager.GetOrderedAreaUids()[0];
            var unit = game.CardManager.CreateCardInstance(Probe("TPRA_UNIT"), 1);
            game.ZoneManager.MoveToArea(unit, areaUid, 1);
            Assert.AreEqual(CardZone.AreaZone, unit.CurrentZone, "前置：卡应在争夺区");

            string number = FirstAreaNumberInDeck(game);
            bool ok = game.PMCommandManager.TryExecuteCommand($"replacearea {number} 1", out string error);
            Assert.IsTrue(ok, "更换应成功：" + error);

            Assert.AreEqual(CardZone.Deck, unit.CurrentZone, "区内角色应回到其拥有者牌库");
        }

        /// <summary>旧地区的势力标志清零（旧 UID 不会再回场，留着只会污染快照）。</summary>
        public void TestReplaceArea_势力标志清零()
        {
            var game = NewGame(2);
            var areaUid = game.AreaManager.GetOrderedAreaUids()[0];
            game.AreaManager.AddPowerMark(areaUid, 1, 3);
            Assert.AreEqual(3, game.AreaManager.GetPowerMark(areaUid, 1), "前置：应有 3 个标记");

            string number = FirstAreaNumberInDeck(game);
            bool ok = game.PMCommandManager.TryExecuteCommand($"replacearea {number} 1", out string error);
            Assert.IsTrue(ok, "更换应成功：" + error);

            var newUid = game.AreaManager.GetOrderedAreaUids()[0];
            Assert.AreEqual(0, game.AreaManager.GetPowerMark(newUid, 1), "新地区的标记必须从 0 开始");
        }

        // ==================== ② 遏制（curb） ====================

        /// <summary>`curb &lt;玩家&gt; &lt;X&gt;`：只移除**指定玩家**自己的标记（纯减法，不抵扣对方）。</summary>
        public void TestCurb_按玩家号移除X个()
        {
            var game = NewGame(2);
            var areaUid = game.AreaManager.GetOrderedAreaUids()[0];
            game.AreaManager.AddPowerMark(areaUid, 2, 3);

            bool ok = game.PMCommandManager.TryExecuteCommand("curb 2 1", out string error);

            Assert.IsTrue(ok, "遏制命令应被接受：" + error);
            Assert.AreEqual(2, game.AreaManager.GetPowerMark(areaUid, 2), "P2 应剩 2 个");
            Assert.AreEqual(0, game.AreaManager.GetPowerMark(areaUid, 1), "被遏制者的对手不受影响");
        }

        /// <summary>`curb` 的 X 缺省 1（规则"遏制1"）。</summary>
        public void TestCurb_缺省X为1()
        {
            var game = NewGame(2);
            var areaUid = game.AreaManager.GetOrderedAreaUids()[0];
            game.AreaManager.AddPowerMark(areaUid, 1, 2);

            game.PMCommandManager.TryExecuteCommand("curb 1", out _);

            Assert.AreEqual(1, game.AreaManager.GetPowerMark(areaUid, 1), "缺省应只移除 1 个");
        }

        /// <summary>X ≥ 总数 ⇒ 自动全清（不弹窗、不询问）。</summary>
        public void TestCurb_X大于等于总数时自动全清()
        {
            var game = NewGame(2);
            var areaUid = game.AreaManager.GetOrderedAreaUids()[0];
            game.AreaManager.AddPowerMark(areaUid, 2, 2);

            bool ok = game.PMCommandManager.TryExecuteCommand("curb 2 9", out string error);

            Assert.IsTrue(ok, "遏制命令应被接受：" + error);
            Assert.AreEqual(0, game.AreaManager.GetPowerMark(areaUid, 2), "X≥总数时应全清");
        }

        /// <summary>没有任何标志 ⇒ 命令仍算"合法执行"（无可移除，不是参数错误）。</summary>
        public void TestCurb_无标志时命令合法但无效果()
        {
            var game = NewGame(2);
            var areaUid = game.AreaManager.GetOrderedAreaUids()[0];

            bool ok = game.PMCommandManager.TryExecuteCommand("curb 1", out string error);

            Assert.IsTrue(ok, "没有可移除标志不算命令失败：" + error);
            Assert.AreEqual(0, game.AreaManager.GetPowerMark(areaUid, 1));
        }

        /// <summary>玩家号非法 ⇒ 报错（不静默按 P1 处理）。</summary>
        public void TestCurb_玩家号非法被拒()
        {
            var game = NewGame(2);
            bool ok = game.PMCommandManager.TryExecuteCommand("curb 3", out string error);
            Assert.IsFalse(ok, "玩家号必须是 1|2");
            Assert.IsTrue(error != null && error.Contains("玩家"), "应提示玩家参数，实际：" + error);
        }

        // ==================== ③ 隐秘对抗（secretduel） ====================

        /// <summary>
        /// 无网关（headless）下的完整四步：双方各置顶一张入手 ⇒ 各展示（唯一手牌）⇒ 比点数 ⇒
        /// 胜者默认取第一项（己方秘社 +【隐秘】）。P1 展示费0、P2 展示费5 ⇒ P2 胜。
        /// </summary>
        public void TestSecretDuelCommand_发起后按点数结算奖励()
        {
            var game = NewGame(2);
            ClearHandsAndDecks(game);
            PutOnDeckTop(game, "TPSD_LOW", 1, cost: 0);
            PutOnDeckTop(game, "TPSD_HIGH", 2, cost: 5);
            int before = CouncilMarks.CountFor(game.ZoneManager, 2, CouncilMarks.Secret);

            bool ok = game.PMCommandManager.TryExecuteCommand("secretduel 1", out string error);

            Assert.IsTrue(ok, "隐秘对抗命令应被接受：" + error);
            Assert.AreEqual(before + 1, CouncilMarks.CountFor(game.ZoneManager, 2, CouncilMarks.Secret),
                "P2 点数更高 ⇒ 其秘社应 +1【隐秘】");
        }

        /// <summary>平手 ⇒ 无人获胜、不放任何标志（隐秘对抗不使用先手破平）。</summary>
        public void TestSecretDuelCommand_点数相同不放标志()
        {
            var game = NewGame(2);
            ClearHandsAndDecks(game);
            PutOnDeckTop(game, "TPSD_TIE1", 1, cost: 2);
            PutOnDeckTop(game, "TPSD_TIE2", 2, cost: 2);
            int p1 = CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Secret);
            int p2 = CouncilMarks.CountFor(game.ZoneManager, 2, CouncilMarks.Secret);
            int e1 = CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Exposed);
            int e2 = CouncilMarks.CountFor(game.ZoneManager, 2, CouncilMarks.Exposed);

            game.PMCommandManager.TryExecuteCommand("secretduel 2", out _);

            Assert.AreEqual(p1, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Secret));
            Assert.AreEqual(p2, CouncilMarks.CountFor(game.ZoneManager, 2, CouncilMarks.Secret));
            Assert.AreEqual(e1, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Exposed));
            Assert.AreEqual(e2, CouncilMarks.CountFor(game.ZoneManager, 2, CouncilMarks.Exposed));
        }

        /// <summary>双方牌库空 ⇒ 经步骤①后无手牌 ⇒ 本次对抗不发生（不崩、不放标志）。</summary>
        public void TestSecretDuelCommand_双方无牌时不发生()
        {
            var game = NewGame(2);
            ClearHandsAndDecks(game);
            int p1 = CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Secret);

            bool ok = game.PMCommandManager.TryExecuteCommand("secretduel 1", out string error);

            Assert.IsTrue(ok, "命令本身合法（无牌是规则层面的'不发生'）：" + error);
            Assert.AreEqual(p1, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Secret));
        }

        /// <summary>玩家号非法 ⇒ 报错。</summary>
        public void TestSecretDuelCommand_玩家号非法被拒()
        {
            var game = NewGame(2);
            bool ok = game.PMCommandManager.TryExecuteCommand("secretduel 0", out string error);
            Assert.IsFalse(ok, "玩家号必须是 1|2");
            Assert.IsTrue(error != null && error.Contains("玩家"), "应提示玩家参数，实际：" + error);
        }

        // ==================== ④ 面板镜像（PmPadSpecs） ====================

        private static PmSpec Spec(string cmd)
            => PmPadSpecs.All.Find(s => s.Cmd == cmd);

        private static string Build(string cmd, Dictionary<string, string> values, out string error)
            => PmPadSpecs.Build(Spec(cmd), values, out error);

        /// <summary>
        /// 面板入口与命令层保持同步：
        ///  · 【2026-11-29·用户口径】`secretduel` 已**重新加回**面板（自成一「对抗」组）；
        ///  · `curb` 仍不在面板（遏制是结算流程内的动作，调试用 `~` 手敲）；
        ///  · `replacearea` 留在面板里。
        /// </summary>
        public void TestPad_只剩replacearea在面板()
        {
            Assert.IsNotNull(Spec("secretduel"), "secretduel 已于 2026-11-29 重新加回面板");
            Assert.IsNull(Spec("curb"), "curb 已从面板移除");
            Assert.IsTrue(Spec("replacearea") != null, "面板应有 replacearea");
        }

        public void TestPad_replacearea拼装正确()
        {
            Assert.AreEqual("replacearea DQ012 3", Build("replacearea",
                new Dictionary<string, string> { ["areaNumber"] = "DQ012", ["area"] = "3" }, out _));
        }

        public void TestPad_replacearea缺必填被拒()
        {
            Assert.IsNull(Build("replacearea",
                new Dictionary<string, string> { ["area"] = "1" }, out string e2), "缺编号应被拒");
            Assert.IsTrue(e2 != null && e2.Contains("编号"), "应提示缺编号，实际：" + e2);
        }
    }
}
