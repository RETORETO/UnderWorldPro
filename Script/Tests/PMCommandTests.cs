using System.Collections.Generic;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【2026-09·PM 调试命令新增/修复】
    ///  ① `draw &lt;数量&gt; &lt;卡牌编号&gt; [玩家]` —— **定向取牌**：从该玩家（缺省 P1）**卡组**取指定编号的牌
    ///     加入其手牌。编号＝UID 第一个下划线之前的部分、不区分大小写（如 `JC001`）；没有 → 什么都不做；
    ///     有多张 → 随机一张；数量＝最多取几张。**旧的 `draw &lt;玩家&gt; [数量]` 语法保持兼容**。
    ///  ② `jumpto &lt;步骤名&gt;[地区号]` —— **直接跳转步骤**，中间经过的步骤**一律不结算**（其触发/效果都不结算），
    ///     目标步骤执行正常的进入逻辑（照常可结算、后续流程照常推进）；对抗类步骤带地区号：
    ///     `jumpto CombatInvestigation1` ＝跳到 1 地区调查对抗。
    ///  另：本批同时修复"重置步骤不竖置秘社卡"（`CardManager.UntapAll` 补 `CouncilZone`，见
    ///  `P3NoUntapSealedTests.TestNoUntap_重置步骤竖置秘社`）。
    /// </summary>
    public class PMCommandTests : TestRunner
    {
        private static GameInitializer NewGame(int areas = 2)
        {
            var game = new GameInitializer { DebugSeed = 20260922 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            return game;
        }

        private static PlayerCardData Probe(string uid, CardCategory category = CardCategory.Character)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = 0,
                CategoryFlag = category, Defense = category == CardCategory.Character ? 3 : -1,
            };
            tmpl._effectsInjected = true;
            return tmpl;
        }

        /// <summary>把一张探针卡放进指定玩家的卡组（索引 0＝牌库顶）。</summary>
        private static CardInstance PutInDeck(GameInitializer game, PlayerCardData tmpl, int ownerId = 1)
        {
            var card = game.CardManager.CreateCardInstance(tmpl, ownerId);
            card.CurrentZone = CardZone.Deck;
            (ownerId == 1 ? game.DeckManager.GetDeckPlayer1() : game.DeckManager.GetDeckPlayer2()).Insert(0, card);
            return card;
        }

        private static bool InDeck(GameInitializer game, CardInstance card, int ownerId = 1)
            => (ownerId == 1 ? game.DeckManager.GetDeckPlayer1() : game.DeckManager.GetDeckPlayer2()).Contains(card);

        private void Run(GameInitializer game, string cmd) => game.PMCommandManager.ExecuteCommand(cmd);

        /// <summary>
        /// 【2026-11-29·用户口径】卡号少于三位自动补零：`draw 1 JC9` ≡ `draw 1 JC009`。
        ///
        /// 🔴 反向保护：**两位编号的秘社卡不许被改写**（`MSJZ02` → `MSJZ002` 会让 attach/seal 全部失效），
        /// 故 `MSJZ02` 必须按原样匹配到自己的牌。补零规则集中在 `CardCode`（只认玩家卡卡包前缀）。
        /// </summary>
        public void TestPMCommand_卡号不足三位自动补零()
        {
            var game = NewGame();
            // 默认（硬编码）卡组里本来就有 JC009 等真卡，所以这里不断言"取到的是哪一张探针"，
            // 只断言"补零后确实命中并进了手牌"——命中谁由卡组内容决定。
            PutInDeck(game, Probe("JC9_探针"), 1);
            bool ok = game.PMCommandManager.TryExecuteCommand("draw 1 JC9", out string error);
            Assert.IsTrue(ok, $"`draw 1 JC9` 应等效 `draw 1 JC009`（自动补零），实际 error={error}");
            Assert.IsTrue(HasCodeInHand(game, 1, "JC009"),
                "补零后手牌里应有一张编号为 JC009 的牌");

            // 🔴 两位的秘社编号必须原样匹配，不能被补成 MSJZ002
            PutInDeck(game, Probe("MSJZ02_探针"), 1);
            ok = game.PMCommandManager.TryExecuteCommand("draw 1 MSJZ02", out error);
            Assert.IsTrue(ok, $"`draw 1 MSJZ02` 必须能取到该秘社编号的牌，实际 error={error}");
            Assert.IsTrue(HasCodeInHand(game, 1, "MSJZ02"), "两位秘社编号不得被改写");
        }

        /// <summary>
        /// 【2026-11-29·用户口径】`placemarker &lt;目标&gt; &lt;标志名&gt; [数量]`：真的往 `Counters` 上写。
        ///
        /// 守四点：
        ///  ① 实例 UID 与**卡牌编号**两种写法都能命中（面板填 UID，手敲常写编号）；
        ///  ② 数量缺省 1、多次执行**累加**（不是覆盖）；
        ///  ③ 数量 0 / 非数字 ⇒ 失败且**一个标志都不加**（半成品不能落地）；
        ///     【2026-11-30·用户口径】**负数合法＝扣减**，见 `TestPMCommand_placemarker_负数扣减`；
        ///  ④ 目标是封印卡 ⇒ 明确拒绝（规则书 14.2.3：被封印的卡不可加指示物）。
        /// 反面验证：把落地改成 `CardInstance.AddCounter`（绕过 `CardManager`）⇒ 不会广播 `OnMarkerPlaced`、
        /// 也不会重判按计数缩放的持续授予（创伤标志的防御上限重算仍在实例层，故本用例的防御断言照样绿）。
        /// </summary>
        public void TestPMCommand_placemarker_模型层生效()
        {
            var game = NewGame();
            var card = PutInDeck(game, Probe("PLACE_探针"), 1);

            // ① 实例 UID + 显式数量
            Assert.IsTrue(game.PMCommandManager.TryExecuteCommand($"placemarker {card.UID} 时间标志 2", out string e1),
                $"placemarker 应按 UID 命中并放置，实际 error={e1}");
            card.Counters.TryGetValue("时间标志", out int n1);
            Assert.AreEqual(2, n1, "应放 2 个时间标志");

            // ② 数量缺省 1 + 累加；编号写法也要能命中
            Assert.IsTrue(game.PMCommandManager.TryExecuteCommand("placemarker PLACE_探针 时间标志", out string e2),
                $"数量缺省应＝1，实际 error={e2}");
            card.Counters.TryGetValue("时间标志", out int n2);
            Assert.AreEqual(3, n2, "第二次放 1 个应累加到 3（不是覆盖成 1）");

            // 另一种标志（数值类：创伤标志会压低防御上限）
            int beforeDef = card.CurrentDefense;
            Assert.IsTrue(game.PMCommandManager.TryExecuteCommand($"placemarker {card.UID} 创伤标志 1", out string e3),
                $"创伤标志也应能放，实际 error={e3}");
            Assert.AreEqual(beforeDef - 1, card.CurrentDefense, "创伤标志必须重算防御上限（走 CardManager.AddCounter 的派生重算）");

            // ③ 非法数量：失败且不加（【2026-11-30·用户口径】**负数不再非法** —— 它表示扣减）
            Assert.IsFalse(game.PMCommandManager.TryExecuteCommand($"placemarker {card.UID} 锁定标志 0", out _), "数量 0 应失败");
            Assert.IsFalse(game.PMCommandManager.TryExecuteCommand($"placemarker {card.UID} 锁定标志 x", out _), "非数字应失败");
            Assert.IsFalse(card.Counters.ContainsKey("锁定标志"), "非法数量不得落地任何标志");

            // ④ 找不到目标
            Assert.IsFalse(game.PMCommandManager.TryExecuteCommand("placemarker inst_99999 时间标志", out string e4), "目标不存在应失败");
            Assert.IsTrue(!string.IsNullOrEmpty(e4), "失败要给出原因");
        }

        /// <summary>
        /// 【2026-11-30·用户口径 3】`placemarker` 的**负数＝扣减**（同一个命令名管两向）。
        ///
        /// 四条口径：
        ///  ① `-2` 从现有数量里扣 2，**不是**"放 -2"（`Counters` 里绝不出现负数）；
        ///  ② 扣过头 ⇒ 归零（`CardInstance.RemoveCounter` 的钳制），不失败也不残留负值；
        ///  ③ 扣一个本来就没有的标志 ⇒ 幂等成功（不报错、不加、不产生键）；
        ///  ④ 0 仍然非法（既不是放置也不是扣减），非数字同样拒绝。
        /// 反面验证：把负数直接传给 `AddCounter` ⇒ ① 红（计数会往负走）。
        /// </summary>
        public void TestPMCommand_placemarker_负数扣减()
        {
            var game = NewGame();
            var card = PutInDeck(game, Probe("NEG_探针"), 1);

            Assert.IsTrue(game.PMCommandManager.TryExecuteCommand($"placemarker {card.UID} 时间标志 3", out string e0),
                "前置：先放 3 个时间标志，实际 " + e0);
            Assert.IsTrue(game.PMCommandManager.TryExecuteCommand($"placemarker {card.UID} 时间标志 -2", out string e1),
                $"负数应＝扣减，实际 error={e1}");
            card.Counters.TryGetValue("时间标志", out int n1);
            Assert.AreEqual(1, n1, "3 − 2 应剩 1");

            Assert.IsTrue(game.PMCommandManager.TryExecuteCommand($"placemarker {card.UID} 时间标志 -5", out string e2),
                $"扣过头应成功（钳到 0），实际 error={e2}");
            card.Counters.TryGetValue("时间标志", out int n2);
            Assert.AreEqual(0, n2, "扣过头必须归零，不得出现负数");

            Assert.IsTrue(game.PMCommandManager.TryExecuteCommand($"placemarker {card.UID} 锁定标志 -1", out string e3),
                $"扣一个不存在的标志应幂等成功，实际 error={e3}");
            Assert.IsFalse(card.Counters.ContainsKey("锁定标志"), "幂等扣减不得凭空建出键");

            Assert.IsFalse(game.PMCommandManager.TryExecuteCommand($"placemarker {card.UID} 时间标志 0", out _), "0 仍应失败");
            Assert.IsFalse(game.PMCommandManager.TryExecuteCommand($"placemarker {card.UID} 时间标志 -x", out _), "非数字应失败");
        }

        /// <summary>
        /// 【2026-11-30·用户口径 4】势力标志不是卡上计数器 ⇒ `placemarker` 必须**改道**到 `AreaManager`，
        /// 且沿用它的**抵扣规则**（新增量先抵消对方已有标记，余额才落到自己头上）。
        ///
        /// 三条判据：
        ///  ① 落的地区＝目标卡**所在地区**，落的玩家＝该卡控制者（地区卡则必须显式给玩家）；
        ///  ② 放置走 `AddPowerMark`：对方有 1 个时，放 2 个 ⇒ 对方归零、自己 +1（净差，不是各记一堆）；
        ///  ③ 负数走 `RemovePowerMark`：**只减自己**，绝不"转化成对方标志"；
        ///  另加反向约束：卡的 `Counters` 里不得出现「势力标志」这种假计数器。
        /// 反面验证：把势力标志当普通标志写 `AddCounter` ⇒ ②③ 全红（`GetMarks` 一动不动）。
        /// </summary>
        public void TestPMCommand_placemarker_势力标志走地区并抵扣()
        {
            var game = NewGame(1);
            var areaUid = game.AreaManager.GetOrderedAreaUids()[0];
            var unit = PutInArea(game, "TSPMPSUP", 1, areaUid);   // P1 的角色

            // 前置：对方（P2）在该地区已有 1 个势力标志
            game.AreaManager.AddPowerMark(areaUid, 2, 1);
            var before = game.AreaManager.GetMarks(areaUid);
            Assert.AreEqual(1, before.p2, "前置：P2 应有 1 个势力标志");

            Assert.IsTrue(game.PMCommandManager.TryExecuteCommand($"placemarker {unit.UID} 势力标志 2", out string e1),
                $"势力标志应能经 placemarker 放置，实际 error={e1}");
            var after = game.AreaManager.GetMarks(areaUid);
            Assert.AreEqual(0, after.p2, "新增量必须先抵扣对方：2 个先把对方的 1 个抵掉");
            Assert.AreEqual(1, after.p1, "余额 1 才落到自己头上");
            Assert.IsFalse(unit.Counters.ContainsKey("势力标志"), "势力标志不得作为卡上计数器落地（那是个假标志）");

            // 负数＝纯移除自己（不转化为对方）
            Assert.IsTrue(game.PMCommandManager.TryExecuteCommand($"placemarker {unit.UID} 势力标志 -1", out string e2),
                $"扣减势力标志应成功，实际 error={e2}");
            var afterSub = game.AreaManager.GetMarks(areaUid);
            Assert.AreEqual(0, afterSub.p1, "扣减只减自己那一边");
            Assert.AreEqual(0, afterSub.p2, "扣减不是「转化」：对方不该长出来");

            // 不在地区内的卡：明确拒绝（别静默往卡上写假标志）
            var handCard = PutInDeck(game, Probe("TSPMPSUP_HAND"), 1);
            Assert.IsFalse(game.PMCommandManager.TryExecuteCommand($"placemarker {handCard.UID} 势力标志 1", out string e3),
                "不在任何地区的卡不能放势力标志");
            Assert.IsTrue(!string.IsNullOrEmpty(e3), "失败要给出原因");
        }

        /// <summary>
        /// 【2026-11-30·用户口径 4】隐秘 / 暴露是**秘社双标志**：放置时**等量抵消**对方标志
        /// （放 1 暴露抵 1 隐秘），扣减时**只减自己**（抵消 ≠ 转换）。
        ///
        /// 判据用"一次放很多"把对方清空，再断言净额：
        ///  ① 放 20 暴露 ⇒ 隐秘归零（开局秘社上的隐秘被抵掉），暴露＝原暴露 + 20 − 原隐秘；
        ///  ② 再扣 5 ⇒ 暴露 −5、隐秘仍为 0（扣减不反向转化）；
        ///  ③ 放在**非秘社卡**上 ⇒ 明确拒绝（那会写出一个规则上不存在的状态）。
        /// 反面验证：绕过 `CouncilMarks` 直接 `AddCounter` ⇒ ① 红（同一秘社隐秘与暴露共存）。
        /// </summary>
        public void TestPMCommand_placemarker_隐秘暴露等量抵消()
        {
            var game = NewGame(2);
            var council = game.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0];
            Assert.IsNotNull(council, "前置：P1 秘社应已就位");

            int secret0 = CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Secret);
            int exposed0 = CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Exposed);

            Assert.IsTrue(game.PMCommandManager.TryExecuteCommand($"placemarker {council.UID} 暴露 20", out string e1),
                $"暴露标志应能放在秘社上，实际 error={e1}");
            Assert.AreEqual(0, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Secret),
                "放置暴露必须等量抵消隐秘（同一秘社不得两者共存）");
            Assert.AreEqual(exposed0 + 20 - secret0, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Exposed),
                "暴露净增额＝放置量 − 被抵掉的隐秘");

            int exposedNow = CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Exposed);
            Assert.IsTrue(game.PMCommandManager.TryExecuteCommand($"placemarker {council.UID} 暴露 -5", out string e2),
                $"扣减暴露应成功，实际 error={e2}");
            Assert.AreEqual(exposedNow - 5, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Exposed),
                "扣减只减自己");
            Assert.AreEqual(0, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Secret),
                "扣减不是「转化」：不该给对方长出隐秘");

            // 非秘社卡：拒绝
            var areaUid = game.AreaManager.GetOrderedAreaUids()[0];
            var unit = PutInArea(game, "TSPMPSECRET", 1, areaUid);
            Assert.IsFalse(game.PMCommandManager.TryExecuteCommand($"placemarker {unit.UID} 隐秘 1", out string e3),
                "隐秘/暴露只能放在秘社卡上");
            Assert.IsTrue(!string.IsNullOrEmpty(e3), "失败要给出原因");
        }

        /// <summary>该玩家手牌里是否有编号（按 `CardCode` 口径，与命令解析同一套规则）为 `code` 的牌。</summary>
        private static bool HasCodeInHand(GameInitializer game, int playerId, string code)
        {
            foreach (var c in game.TurnManager.GetHandOf(playerId))
            {
                string uid = c?.PlayerTemplate?.UID ?? c?.CouncilTemplate?.UID;
                if (string.Equals(Script.IO.CardCode.FromUid(uid), code, System.StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        // ==================== ⓪ damage / trauma / kill / heal（用户实测"无法使用"排查） ====================

        /// <summary>
        /// `damage card &lt;UID&gt; &lt;数值&gt;`：模型层必须真的加伤害（用户报"单机下无法使用"的排查基线）。
        /// </summary>
        public void TestPMCommand_damage_模型层生效()
        {
            var game = NewGame(1);
            var areaUid = game.AreaManager.GetOrderedAreaUids()[0];
            var unit = PutInArea(game, "TSPMDMG", 1, areaUid);
            int before = unit.Damage;

            bool ok = game.PMCommandManager.TryExecuteCommand($"damage card {unit.UID} 2", out string error);

            Assert.IsTrue(ok, $"damage 应成功执行，实际 error={error}");
            Assert.AreEqual(before + 2, unit.Damage, "伤害应写入实例");
        }

        /// <summary>`trauma card &lt;UID&gt; &lt;数值&gt;`：写创伤。</summary>
        public void TestPMCommand_trauma_模型层生效()
        {
            var game = NewGame(1);
            var areaUid = game.AreaManager.GetOrderedAreaUids()[0];
            var unit = PutInArea(game, "TSPMTRM", 1, areaUid);

            bool ok = game.PMCommandManager.TryExecuteCommand($"trauma card {unit.UID} 1", out string error);

            Assert.IsTrue(ok, $"trauma 应成功执行，实际 error={error}");
            Assert.AreEqual(1, unit.Trauma, "创伤应写入实例");
        }

        /// <summary>`kill card &lt;UID&gt;`：防御打满 → 死亡 → 进墓地。</summary>
        public void TestPMCommand_kill_模型层生效()
        {
            var game = NewGame(1);
            var areaUid = game.AreaManager.GetOrderedAreaUids()[0];
            var unit = PutInArea(game, "TSPMKILL", 1, areaUid);
            Assert.IsTrue(unit.HasDefense, "前置：探针角色有防御");

            bool ok = game.PMCommandManager.TryExecuteCommand($"kill card {unit.UID}", out string error);

            Assert.IsTrue(ok, $"kill 应成功执行，实际 error={error}");
            Assert.AreEqual(CardZone.Graveyard, unit.CurrentZone, "被杀死后应进入墓地");
        }

        /// <summary>`heal card &lt;UID&gt; [数值]`：清伤害。</summary>
        public void TestPMCommand_heal_模型层生效()
        {
            var game = NewGame(1);
            var areaUid = game.AreaManager.GetOrderedAreaUids()[0];
            var unit = PutInArea(game, "TSPMHEAL", 1, areaUid);
            game.PMCommandManager.ExecuteCommand($"damage card {unit.UID} 2");
            Assert.AreEqual(2, unit.Damage, "前置：已造成 2 点伤害");

            bool ok = game.PMCommandManager.TryExecuteCommand($"heal card {unit.UID}", out string error);

            Assert.IsTrue(ok, $"heal 应成功执行，实际 error={error}");
            Assert.AreEqual(0, unit.Damage, "heal（不带数值）应清空伤害");
        }

        /// <summary>`damage area &lt;索引&gt; &lt;数值&gt;`：对地区全部角色造成伤害（索引 0 起）。</summary>
        public void TestPMCommand_damage_area_模型层生效()
        {
            var game = NewGame(1);
            var areaUid = game.AreaManager.GetOrderedAreaUids()[0];
            var a = PutInArea(game, "TSPMAREA1", 1, areaUid);
            var b = PutInArea(game, "TSPMAREA2", 2, areaUid);

            bool ok = game.PMCommandManager.TryExecuteCommand("damage area 0 1", out string error);

            Assert.IsTrue(ok, $"damage area 应成功执行，实际 error={error}");
            Assert.AreEqual(1, a.Damage, "地区内角色 P1 应受到伤害");
            Assert.AreEqual(1, b.Damage, "地区内角色 P2 应受到伤害");
        }

        /// <summary>
        /// 【用户实测"看起来没反应"回归】伤害/治疗/杀死类命令必须**通知 View 刷新**：
        /// 旧实现只改模型不调 `_onZoneChanged`（Arena 已把它接到整场重排 + 派生数值刷新）⇒
        /// 伤害数字与地区统计不变，表现为"命令没用"。这里断言回调确实被触发。
        /// </summary>
        public void TestPMCommand_伤害与杀死命令_会通知View刷新()
        {
            var game = NewGame(1);
            var areaUid = game.AreaManager.GetOrderedAreaUids()[0];
            var unit = PutInArea(game, "TSPMNOTIFY", 1, areaUid);

            int notify = 0;
            game.PMCommandManager.Initialize(
                game.CardManager, game.DeckManager,
                () => game.AreaManager.GetOrderedAreaUids(),
                (pid, count) => { },
                game.ZoneManager,
                () => notify++,
                areaManager: game.AreaManager,
                stackManager: game.StackManager);

            Run(game, $"damage card {unit.UID} 1");
            Assert.IsTrue(notify >= 1, "damage 必须触发 View 刷新回调");

            int afterDamage = notify;
            Run(game, $"heal card {unit.UID}");
            Assert.IsTrue(notify > afterDamage, "heal 必须触发 View 刷新回调");

            int afterHeal = notify;
            Run(game, $"kill card {unit.UID}");
            Assert.IsTrue(notify > afterHeal, "kill 必须触发 View 刷新回调");
        }

        /// <summary>
        /// 【用户实测回归】`kill &lt;UID&gt;`（**不带 card 关键字**）必须可用 —— 用户敲的就是
        /// `kill inst_64`，而旧实现强制要求第二段是字面量 `card`，直接报"用法: kill card &lt;UID&gt;"，
        /// 表现为"命令无法执行"。
        /// </summary>
        public void TestPMCommand_kill_无关键字写法可用()
        {
            var game = NewGame(1);
            var areaUid = game.AreaManager.GetOrderedAreaUids()[0];
            var unit = PutInArea(game, "TSPMKILL2", 1, areaUid);

            bool ok = game.PMCommandManager.TryExecuteCommand($"kill {unit.UID}", out string error);

            Assert.IsTrue(ok, $"`kill <UID>` 应可用，实际 error={error}");
            Assert.AreEqual(CardZone.Graveyard, unit.CurrentZone, "应被杀死进墓地");
        }

        /// <summary>`kill card &lt;UID&gt;`（带关键字）同样必须可用，两种写法等价。</summary>
        public void TestPMCommand_kill_带关键字写法可用()
        {
            var game = NewGame(1);
            var areaUid = game.AreaManager.GetOrderedAreaUids()[0];
            var unit = PutInArea(game, "TSPMKILL3", 1, areaUid);

            bool ok = game.PMCommandManager.TryExecuteCommand($"kill card {unit.UID}", out string error);

            Assert.IsTrue(ok, $"`kill card <UID>` 应可用，实际 error={error}");
            Assert.AreEqual(CardZone.Graveyard, unit.CurrentZone, "应被杀死进墓地");
        }

        /// <summary>`heal &lt;UID&gt;`（不带关键字）在扣血后必须能清空伤害。</summary>
        public void TestPMCommand_heal_无关键字写法可用()
        {
            var game = NewGame(1);
            var areaUid = game.AreaManager.GetOrderedAreaUids()[0];
            var unit = PutInArea(game, "TSPMHEAL2", 1, areaUid);
            game.PMCommandManager.ExecuteCommand($"damage card {unit.UID} 2");

            bool ok = game.PMCommandManager.TryExecuteCommand($"heal {unit.UID}", out string error);

            Assert.IsTrue(ok, $"`heal <UID>` 应可用，实际 error={error}");
            Assert.AreEqual(0, unit.Damage, "应清空伤害");
        }

        /// <summary>`kill &lt;不存在的 UID&gt;`：失败信息要给出可用写法与"用 list 查 UID"的提示。</summary>
        public void TestPMCommand_kill_UID不存在时给出提示()
        {
            var game = NewGame(1);

            bool ok = game.PMCommandManager.TryExecuteCommand("kill inst_nope", out string error);

            Assert.IsFalse(ok, "目标不存在 → 失败");
            Assert.IsTrue(error != null && error.Contains("未找到卡牌"), $"错误应说明未找到卡牌，实际: {error}");
            Assert.IsTrue(error != null && error.Contains("list"), $"错误应提示可用 list 查 UID，实际: {error}");
        }

        /// <summary>`damage card &lt;不存在的 UID&gt; 5`：必须返回可读失败（供联机回执），不抛异常。</summary>
        public void TestPMCommand_damage_目标不存在则失败()
        {
            var game = NewGame(1);

            bool ok = game.PMCommandManager.TryExecuteCommand("damage card inst_nope 5", out string error);

            Assert.IsFalse(ok, "目标不存在 → 失败");
            Assert.IsTrue(error != null && error.Contains("未找到卡牌"), $"错误应说明未找到卡牌，实际: {error}");
        }

        /// <summary>`kill card &lt;非卡目标&gt;`：参数写错时必须报用法错误，而不是静默什么都不做。</summary>
        public void TestPMCommand_kill_参数格式错误则失败()
        {
            var game = NewGame(1);

            bool ok = game.PMCommandManager.TryExecuteCommand("kill hand 0", out string error);

            Assert.IsFalse(ok, "kill 只支持 card 目标 → 失败");
            Assert.IsTrue(!string.IsNullOrEmpty(error), "必须给出可读错误");
        }


        // 注：默认卡组里**本来就含真实的 JC 卡**（如 JC001 通灵猫头鹰），因此探针用例统一用
        // 卡组里不可能出现的编号（ZZ9xx），把"命中/多张/随机/数量"这些自变量隔离出来。

        public void TestPMCommand_draw定向取牌_命中一张()
        {
            var game = NewGame();
            var card = PutInDeck(game, Probe("ZZ998_探针A"));
            int handBefore = game.TurnManager.GetHandOf(1).Count;

            Run(game, "draw 1 ZZ998");

            Assert.IsTrue(game.TurnManager.GetHandOf(1).Contains(card), "ZZ998 应已从卡组加入 P1 手牌");
            Assert.IsFalse(InDeck(game, card), "该卡应已离开卡组");
            Assert.AreEqual(handBefore + 1, game.TurnManager.GetHandOf(1).Count, "P1 手牌 +1");
            Assert.AreEqual(CardZone.Hand, card.CurrentZone, "实例所在区＝手牌");
        }

        /// <summary>真实卡组路径：`draw 1 JC001` 应取到一张编号为 JC001 的牌（具体是哪张不固定）。</summary>
        public void TestPMCommand_draw定向取牌_真实卡组命中编号()
        {
            var game = NewGame();
            int handBefore = game.TurnManager.GetHandOf(1).Count;
            var before = new List<CardInstance>(game.TurnManager.GetHandOf(1));

            Run(game, "draw 1 JC001");

            var after = game.TurnManager.GetHandOf(1);
            Assert.AreEqual(handBefore + 1, after.Count, "P1 手牌 +1（卡组里确有 JC001）");
            CardInstance added = null;
            foreach (var c in after) if (!before.Contains(c)) added = c;
            Assert.IsNotNull(added, "应能识别出本次加入手牌的那张");
            string code = added.PlayerTemplate?.UID ?? "";
            int cut = code.IndexOf('_');
            Assert.AreEqual("JC001", cut > 0 ? code.Substring(0, cut) : code,
                "加入的必须是编号 JC001 的牌（下划线前的部分＝JC001）");
        }

        public void TestPMCommand_draw定向取牌_编号不区分大小写()
        {
            var game = NewGame();
            var card = PutInDeck(game, Probe("ZZ997_探针B"));

            Run(game, "draw 1 zz997");   // 小写输入

            Assert.IsTrue(game.TurnManager.GetHandOf(1).Contains(card), "编号比较不区分大小写（zz997 → ZZ997）");
        }

        public void TestPMCommand_draw定向取牌_没有则什么都不做()
        {
            var game = NewGame();
            int handBefore = game.TurnManager.GetHandOf(1).Count;

            Run(game, "draw 1 ZZ999");

            Assert.AreEqual(handBefore, game.TurnManager.GetHandOf(1).Count, "卡组里没有该编号 → 手牌不变");
        }

        public void TestPMCommand_draw定向取牌_多张随机取一张()
        {
            var game = NewGame();
            var a = PutInDeck(game, Probe("ZZ996_探针A"));
            var b = PutInDeck(game, Probe("ZZ996_探针B"));
            var c = PutInDeck(game, Probe("ZZ996_探针C"));
            int handBefore = game.TurnManager.GetHandOf(1).Count;

            Run(game, "draw 1 ZZ996");

            int inHand = 0, inDeck = 0;
            foreach (var card in new[] { a, b, c })
            {
                if (game.TurnManager.GetHandOf(1).Contains(card)) inHand++;
                if (InDeck(game, card)) inDeck++;
            }
            Assert.AreEqual(1, inHand, "多张同编号 → 只取 1 张");
            Assert.AreEqual(2, inDeck, "其余仍留在卡组");
            Assert.AreEqual(handBefore + 1, game.TurnManager.GetHandOf(1).Count, "P1 手牌 +1");
        }

        /// <summary>
        /// 【用户约定】"输入卡牌编号时不支持多张"：`draw 1 2 ZZ995`（玩家1、数量2、编号）必须报错，
        /// 一张都不取；需要按编号取牌时数量只能写 1。
        /// </summary>
        public void TestPMCommand_draw定向取牌_编号不支持多张()
        {
            var game = NewGame();
            var a = PutInDeck(game, Probe("ZZ995_探针A"));
            var b = PutInDeck(game, Probe("ZZ995_探针B"));
            var c = PutInDeck(game, Probe("ZZ995_探针C"));
            int handBefore = game.TurnManager.GetHandOf(1).Count;

            bool ok = game.PMCommandManager.TryExecuteCommand("draw 1 2 ZZ995", out string error);

            Assert.IsFalse(ok, "编号取牌 + 数量 2 → 必须报错");
            Assert.IsTrue(error != null && error.Contains("不支持多张"), $"错误应说明不支持多张，实际: {error}");
            Assert.AreEqual(handBefore, game.TurnManager.GetHandOf(1).Count, "一张都不取");
            int stillInDeck = 0;
            foreach (var card in new[] { a, b, c }) if (InDeck(game, card, 1)) stillInDeck++;
            Assert.AreEqual(3, stillInDeck, "3 张仍全部留在卡组");
        }

        /// <summary>
        /// 【2026-10 修订】编号取牌的**玩家位**写法：`draw 1 ZZ994`（玩家在前）与
        /// `draw 1 1 ZZ994`（显式数量 1）；旧的"省略玩家"不再可用（会被当成非法玩家参数并报错）。
        /// </summary>
        public void TestPMCommand_draw定向取牌_玩家位写法()
        {
            var game = NewGame();
            var p1Card = PutInDeck(game, Probe("ZZC01_探针P1"), 1);
            var p2Card = PutInDeck(game, Probe("ZZC01_探针P2"), 2);

            Run(game, "draw 1 ZZC01");        // 玩家1 取 1 张
            Assert.IsTrue(game.TurnManager.GetHandOf(1).Contains(p1Card), "玩家参数在第一位＝P1");
            Assert.IsFalse(game.TurnManager.GetHandOf(2).Contains(p2Card), "未指定 P2 时不取 P2 的牌");

            Run(game, "draw 2 ZZC01");        // 玩家2 取 1 张（用户报的 `DRAW 2 JC015` 形态）
            Assert.IsTrue(game.TurnManager.GetHandOf(2).Contains(p2Card), "玩家参数 2 ⇒ 从 P2 卡组取并进 P2 手牌");

            // 省略玩家的旧简写必须报错（不再静默按 P1）
            bool ok = game.PMCommandManager.TryExecuteCommand("draw ZZC01", out string error);
            Assert.IsFalse(ok, "缺玩家参数的 `draw <编号>` 必须报错");
            Assert.IsTrue(error != null && error.Contains("玩家"), $"错误应提示玩家参数，实际: {error}");
        }

        /// <summary>
        /// 【2026-10 修订】`draw 1 5` / `draw 2 3`：**玩家参数第一位**、第二参是数量 → 该玩家从牌库顶抽 N 张。
        /// 旧日志形态（`draw 1 5` / `draw 2 5`）逐字兼容。
        /// </summary>
        public void TestPMCommand_draw旧语法兼容()
        {
            var game = NewGame();
            int calledPlayer = -1, calledCount = -1;
            game.PMCommandManager.Initialize(
                game.CardManager, game.DeckManager,
                () => game.AreaManager.GetOrderedAreaUids(),
                (pid, count) => { calledPlayer = pid; calledCount = count; },
                game.ZoneManager,
                areaManager: game.AreaManager,
                stackManager: game.StackManager);

            Run(game, "draw 1 2");   // 玩家1 抽 2 张
            Assert.AreEqual(1, calledPlayer, "第一个参数＝玩家号");
            Assert.AreEqual(2, calledCount, "第二个参数＝抽牌数量");

            Run(game, "draw 2 3");   // 玩家2 抽 3 张
            Assert.AreEqual(2, calledPlayer, "第一个参数＝玩家号（P2）");
            Assert.AreEqual(3, calledCount, "第二个参数＝抽牌数量");
        }

        // ==================== ①-b 【2026-10】玩家参数语义（用户实测缺陷） ====================

        /// <summary>把一个探针卡放进指定玩家手牌（用于"卡组里没有该编号"的分布提示断言）。</summary>
        private static CardInstance PutInHand(GameInitializer game, PlayerCardData tmpl, int ownerId = 1)
        {
            var card = game.CardManager.CreateCardInstance(tmpl, ownerId);
            game.ZoneManager.MoveToHand(card, ownerId);
            return card;
        }

        /// <summary>
        /// 【用户实测缺陷回归】`draw 3 ZZ990`：第一位是**玩家参数**，只能是 1|2 → 必须报错，
        /// 且**双方手牌都不能变**（旧实现会把「3」当数量、静默按 P1 取牌/抽牌 —— 就是用户看到的现象）。
        /// </summary>
        public void TestPMCommand_draw玩家参数非法则不动作()
        {
            var game = NewGame();
            var p1 = PutInDeck(game, Probe("ZZ990_探针P1"), 1);
            var p2 = PutInDeck(game, Probe("ZZ990_探针P2"), 2);
            int hand1 = game.TurnManager.GetHandOf(1).Count;
            int hand2 = game.TurnManager.GetHandOf(2).Count;

            bool ok = game.PMCommandManager.TryExecuteCommand("draw 3 ZZ990", out string error);

            Assert.IsFalse(ok, "玩家参数 3 非法 → 命令必须失败");
            Assert.IsTrue(!string.IsNullOrEmpty(error), "必须给出可读错误（供联机回执）");
            Assert.AreEqual(hand1, game.TurnManager.GetHandOf(1).Count, "P1 手牌不能变（禁止静默按 P1）");
            Assert.AreEqual(hand2, game.TurnManager.GetHandOf(2).Count, "P2 手牌不能变");
            Assert.IsTrue(InDeck(game, p1, 1) && InDeck(game, p2, 2), "双方卡组都不动");
        }

        /// <summary>`draw 1 ZZ991` → 从 **P1** 卡组取该编号进 **P1** 手牌，P2 完全不受影响。</summary>
        public void TestPMCommand_draw定向取牌_进指定玩家手牌_P1()
        {
            var game = NewGame();
            var p1Card = PutInDeck(game, Probe("ZZ991_探针"), 1);
            var p2Card = PutInDeck(game, Probe("ZZ991_探针"), 2);

            Run(game, "draw 1 ZZ991");

            Assert.IsTrue(game.TurnManager.GetHandOf(1).Contains(p1Card), "P1 的 ZZ991 进 P1 手牌");
            Assert.IsFalse(game.TurnManager.GetHandOf(2).Contains(p2Card), "P2 的 ZZ991 一动不动");
        }

        /// <summary>
        /// 【用户报的原始命令形态】`draw 2 ZZ992` → 玩家参数＝2 ⇒ 从 **P2** 卡组取该编号进 **P2** 手牌。
        /// 旧实现把「2」当数量、缺省玩家 P1 ⇒ 卡进 P1 手牌（用户实测 `DRAW 2 JC015` 的根因）。
        /// </summary>
        public void TestPMCommand_draw定向取牌_进指定玩家手牌_P2()
        {
            var game = NewGame();
            var p1Card = PutInDeck(game, Probe("ZZ992_探针"), 1);
            var p2Card = PutInDeck(game, Probe("ZZ992_探针"), 2);

            Run(game, "draw 2 ZZ992");

            Assert.IsTrue(game.TurnManager.GetHandOf(2).Contains(p2Card), "P2 的 ZZ992 进 P2 手牌");
            Assert.IsFalse(game.TurnManager.GetHandOf(1).Contains(p1Card), "P1 的 ZZ992 不能被取走（核心回归点）");
            Assert.IsTrue(InDeck(game, p1Card, 1), "P1 卡组保持原样");
        }

        /// <summary>`draw 1 1 ZZ993`：显式数量＝1 → 允许；编号取牌一次只取 1 张。</summary>
        public void TestPMCommand_draw定向取牌_显式数量1()
        {
            var game = NewGame();
            var a = PutInDeck(game, Probe("ZZ993_探针A"), 2);
            var b = PutInDeck(game, Probe("ZZ993_探针B"), 2);

            Run(game, "draw 2 1 ZZ993");

            int inHand = 0;
            if (game.TurnManager.GetHandOf(2).Contains(a)) inHand++;
            if (game.TurnManager.GetHandOf(2).Contains(b)) inHand++;
            Assert.AreEqual(1, inHand, "编号取牌一次只取 1 张（不支持多张）");
        }

        /// <summary>`draw 1 2 ZZ994`：显式数量 ≠ 1 → 必须报错（用户约定：输入卡牌编号时不支持多张）。</summary>
        public void TestPMCommand_draw定向取牌_数量大于1报错()
        {
            var game = NewGame();
            PutInDeck(game, Probe("ZZ994_探针A"), 1);
            PutInDeck(game, Probe("ZZ994_探针B"), 1);
            int hand1 = game.TurnManager.GetHandOf(1).Count;

            bool ok = game.PMCommandManager.TryExecuteCommand("draw 1 2 ZZ994", out string error);

            Assert.IsFalse(ok, "编号取牌 + 数量 2 → 必须失败");
            Assert.IsTrue(error != null && error.Contains("不支持多张"), $"错误应说明不支持多张，实际: {error}");
            Assert.AreEqual(hand1, game.TurnManager.GetHandOf(1).Count, "一张都不取");
        }

        /// <summary>
        /// `draw 2 ZZ995` 而该编号**只在 P1 卡组**：按"玩家参数＝搜索域"口径，P2 卡组没有 → 报错，
        /// 并且错误信息要提示该编号在 P1 侧有几张（便于排查）。
        /// </summary>
        public void TestPMCommand_draw定向取牌_只搜参数玩家的卡组()
        {
            var game = NewGame();
            PutInDeck(game, Probe("ZZD01_探针"), 1);
            int hand1 = game.TurnManager.GetHandOf(1).Count;
            int hand2 = game.TurnManager.GetHandOf(2).Count;

            bool ok = game.PMCommandManager.TryExecuteCommand("draw 2 ZZD01", out string error);

            Assert.IsFalse(ok, "P2 卡组没有该编号 → 失败");
            Assert.IsTrue(error != null && error.Contains("P1"), $"错误应提示 P1 侧有该编号，实际: {error}");
            Assert.AreEqual(hand1, game.TurnManager.GetHandOf(1).Count, "P1 手牌不变");
            Assert.AreEqual(hand2, game.TurnManager.GetHandOf(2).Count, "P2 手牌不变");
        }

        /// <summary>编号只剩在**手牌**时，`draw` 必须失败并把分布写进错误（不再一句"什么都不做"）。</summary>
        public void TestPMCommand_draw定向取牌_仅在区域时错误含分布()
        {
            var game = NewGame();
            PutInHand(game, Probe("ZZE01_探针"), 1);
            int hand1 = game.TurnManager.GetHandOf(1).Count;

            bool ok = game.PMCommandManager.TryExecuteCommand("draw 1 ZZE01", out string error);

            Assert.IsFalse(ok, "卡组里没有该编号 → 失败");
            Assert.IsTrue(error != null && error.Contains("其它区域"), $"错误应含区域分布，实际: {error}");
            Assert.AreEqual(hand1, game.TurnManager.GetHandOf(1).Count, "手牌不变");
        }

        /// <summary>`draw 1 10` 这类"数量很大而卡组不足/编号不存在"的旧写法不回归（仍是牌库顶抽）。</summary>
        public void TestPMCommand_draw旧语法_数量形态不回归为取牌()
        {
            var game = NewGame();
            int calledPlayer = -1, calledCount = -1;
            game.PMCommandManager.Initialize(
                game.CardManager, game.DeckManager,
                () => game.AreaManager.GetOrderedAreaUids(),
                (pid, count) => { calledPlayer = pid; calledCount = count; },
                game.ZoneManager,
                areaManager: game.AreaManager,
                stackManager: game.StackManager);

            Run(game, "draw 1 10");

            Assert.AreEqual(1, calledPlayer, "必须走「牌库顶抽牌」回调（不是定向取牌）");
            Assert.AreEqual(10, calledCount, "数量＝10");
        }

        // ==================== ①-d 【2026-10】对抗命令：单机走正规结算链（含获胜触发） ====================

        /// <summary>对抗窗口桩：记录收到的请求并立即"关闭窗口"（模拟 View 处理完毕）。</summary>
        private sealed class WindowStub
        {
            private readonly GameInitializer _game;
            public int Calls;
            public CombatManager.CombatType LastType;
            public int LastWinner, LastDiff, LastAreaNo;

            public WindowStub(GameInitializer game)
            {
                _game = game;
                _game.CombatManager.OnCombatWindowRequired += OnWindow;
            }

            private void OnWindow(CombatManager.CombatType type, int winner, int diff, int areaNo, System.Action onResolved)
            {
                Calls++;
                LastType = type;
                LastWinner = winner;
                LastDiff = diff;
                LastAreaNo = areaNo;
                onResolved?.Invoke();
            }

            public void Detach() => _game.CombatManager.OnCombatWindowRequired -= OnWindow;
        }

        /// <summary>把一张探针角色放到指定地区（供对抗窗口/获胜触发的上下文）。</summary>
        private static CardInstance PutInArea(GameInitializer game, string code, int ownerId, string areaUid)
        {
            var card = game.CardManager.CreateCardInstance(Probe(code), ownerId);
            game.ZoneManager.MoveToArea(card, areaUid, ownerId);
            return card;
        }

        /// <summary>
        /// `investigation 1 1 1`（单机）：经 CombatManager.ResolveCombatFromDebug → ResolveWinner
        /// ⇒ 打开本机调查窗口，并在窗口关闭后**广播 OnInvestigationWon 获胜触发**
        /// （旧 PM 命令直调窗口协调器、绕过 ResolveWinner ⇒ 该触发完全不会广播）。
        /// 判据＝场上带 OnInvestigationWon 效果的探针在窗口关闭后入堆叠。
        /// </summary>
        public void TestPMCommand_investigation_单机走正规结算链并广播获胜()
        {
            var game = NewGame(1);
            var areaUid = game.AreaManager.GetOrderedAreaUids()[0];

            // 场上放一张"调查对抗获胜 → 入堆叠"的探针（仅验证广播是否发生）
            var tmpl = Probe("TS_pm_invwon");
            tmpl.EffectDataList.Add(new EffectData
            {
                EffectId = "TS_pm_invwon_e",
                Timing = EffectTiming.OnInvestigationWon,
                Condition = new EffectCondition { Predicate = "WinnerIsSelfInSameArea" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>(),
            });
            tmpl._effectsInjected = true;
            var unit = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.MoveToArea(unit, areaUid, 1);

            var stub = new WindowStub(game);
            try
            {
                Run(game, "investigation 1 1 1");
            }
            finally
            {
                stub.Detach();
            }

            Assert.AreEqual(1, stub.Calls, "必须打开一次本机调查对抗窗口");
            Assert.AreEqual(CombatManager.CombatType.Investigation, stub.LastType, "窗口类型＝调查对抗");
            Assert.AreEqual(1, stub.LastWinner, "胜者＝P1");
            Assert.AreEqual(1, stub.LastDiff, "获胜点数 X=1");
            Assert.AreEqual(1, stub.LastAreaNo, "地区号＝1");

            StackEntry found = null;
            foreach (var e in game.StackManager.Entries)
                if (e.EffectDataEffect?.EffectId == "TS_pm_invwon_e") { found = e; break; }
            Assert.IsNotNull(found, "窗口关闭后必须广播 OnInvestigationWon（旧实现直调窗口 ⇒ 该触发不会发生）");
        }

        /// <summary>
        /// `battle 1 1 1`（单机）：打开战斗窗口；`IsDamageAssignmentOpen` 在**窗口打开期间**为 true、
        /// 关闭后复位（K26 口径；旧 PM 直调窗口时会一直为 false）。
        /// </summary>
        public void TestPMCommand_battle_单机窗口期间置位分配伤害阶段()
        {
            var game = NewGame(1);
            var areaUid = game.AreaManager.GetOrderedAreaUids()[0];
            PutInArea(game, "TS_pm_loser", 2, areaUid);   // 败方（P2）在场角色，保证有可分配对象

            bool openDuringWindow = false;
            int calls = 0;
            bool sawStrength = false;
            void OnWindow(CombatManager.CombatType type, int winner, int diff, int areaNo, System.Action onResolved)
            {
                calls++;
                sawStrength = type == CombatManager.CombatType.Strength;
                openDuringWindow = game.CombatManager.IsDamageAssignmentOpen;
                onResolved?.Invoke();
            }
            game.CombatManager.OnCombatWindowRequired += OnWindow;
            try
            {
                Run(game, "battle 1 1 1");
            }
            finally
            {
                game.CombatManager.OnCombatWindowRequired -= OnWindow;
            }

            Assert.AreEqual(1, calls, "必须打开一次本机战斗对抗窗口");
            Assert.IsTrue(sawStrength, "窗口类型＝战斗对抗");
            Assert.IsTrue(openDuringWindow, "窗口打开期间 IsDamageAssignmentOpen 必须为 true");
            Assert.IsFalse(game.CombatManager.IsDamageAssignmentOpen, "窗口关闭后必须复位");
        }

        /// <summary>
        /// `power 1 1 2`：瞬时结算（加势力标记、不弹窗），且**不截断**后续批量命令
        /// （旧实现把 power 列入 BlockingCommands，后面的命令会被静默丢弃）。
        /// </summary>
        public void TestPMCommand_power_瞬时结算且不截断批量命令()
        {
            var game = NewGame(1);
            var areaUid = game.AreaManager.GetOrderedAreaUids()[0];
            var before = game.AreaManager.GetPowerMark(areaUid, 1);

            int executed = game.PMCommandManager.ExecuteCommandBatch("power 1 1 2\ndraw 1 TSK01");

            var after = game.AreaManager.GetPowerMark(areaUid, 1);
            Assert.IsTrue(after > before, $"势力标记应增加（{before} → {after}）");
            Assert.AreEqual(2, executed, "power 之后的命令不能被截断（旧实现只执行 1 条）");
        }

        /// <summary>
        /// `investigation 3 1 1`：玩家参数非法 → 命令失败（不再静默按 P1 开窗）。
        /// </summary>
        public void TestPMCommand_对抗命令_玩家参数非法则失败()
        {
            var game = NewGame(1);
            var stub = new WindowStub(game);
            try
            {
                bool ok = game.PMCommandManager.TryExecuteCommand("investigation 3 1 1", out string error);
                Assert.IsFalse(ok, "玩家参数 3 非法 → 失败");
                Assert.IsTrue(error != null && error.Contains("玩家"), $"错误应提示玩家参数，实际: {error}");
            }
            finally
            {
                stub.Detach();
            }
            Assert.AreEqual(0, stub.Calls, "不得打开任何对抗窗口");
        }

        // ==================== ①-c 【2026-10】move / setassetfromdeck 的玩家参数语义 ====================

        /// <summary>`move 2 ZZ997 hand`：从 **P2** 卡组找编号 → 进 **P2** 手牌。</summary>
        public void TestPMCommand_move_编号与玩家参数()
        {
            var game = NewGame();
            var p1Card = PutInDeck(game, Probe("ZZ997_探针"), 1);
            var p2Card = PutInDeck(game, Probe("ZZ997_探针"), 2);

            Run(game, "move 2 ZZ997 hand");

            Assert.IsTrue(game.TurnManager.GetHandOf(2).Contains(p2Card), "P2 卡组的 ZZ997 → P2 手牌");
            Assert.IsTrue(InDeck(game, p1Card, 1), "P1 卡组的同编号卡不受影响");
        }

        /// <summary>`move 1 inst_xxx grave`：**实例 UID** 写法仍然可用（兼容既有用法）。</summary>
        public void TestPMCommand_move_实例UID兼容()
        {
            var game = NewGame();
            var card = PutInDeck(game, Probe("ZZ998_探针"), 1);

            Run(game, $"move 1 {card.UID} grave");

            Assert.AreEqual(CardZone.Graveyard, card.CurrentZone, "按实例 UID 也能移动到墓地");
            Assert.IsFalse(InDeck(game, card, 1), "已离开卡组");
        }

        /// <summary>
        /// `move 1 ZZ999 1 99`：地区号越界（当前 2 个地区）→ 明确失败且卡仍在卡组，
        /// 不允许把 "99" 静默吞成别的参数继续执行。
        /// </summary>
        public void TestPMCommand_move_地区号越界报错()
        {
            var game = NewGame(2);
            var card = PutInDeck(game, Probe("ZZ999_探针"), 1);

            bool ok = game.PMCommandManager.TryExecuteCommand("move 1 ZZ999 1 99", out string error);

            Assert.IsFalse(ok, "地区号 99 越界 → 失败");
            Assert.IsTrue(!string.IsNullOrEmpty(error), "必须给出可读错误");
            Assert.IsTrue(InDeck(game, card, 1), "卡仍在卡组，未被移动");
            Assert.IsFalse(card.CurrentZone == CardZone.AreaZone, "没有被移到任何地区");
        }

        /// <summary>`setassetfromdeck 2 3`：从 **P2** 卡组顶取 3 张进 **P2** 资产区。</summary>
        public void TestPMCommand_setassetfromdeck_参数玩家()
        {
            var game = NewGame();
            for (int i = 0; i < 3; i++) PutInDeck(game, Probe($"ZZA9{i}_探针"), 2);

            Run(game, "setassetfromdeck 2 3");

            var p2Assets = game.ZoneManager.GetZoneCards(CardZone.AssetZone, 2);
            Assert.IsTrue(p2Assets.Count >= 3, $"P2 资产区应至少有 3 张，实际 {p2Assets.Count}");
            var p1Assets = game.ZoneManager.GetZoneCards(CardZone.AssetZone, 1);
            Assert.AreEqual(0, p1Assets.Count, "P1 资产区不受影响");
        }

        /// <summary>`setassetfromdeck 1 ZZ991`：按编号从 P1 卡组取 1 张进 P1 资产区。</summary>
        public void TestPMCommand_setassetfromdeck_按编号()
        {
            var game = NewGame();
            var card = PutInDeck(game, Probe("ZZB01_探针"), 1);

            Run(game, "setassetfromdeck 1 ZZB01");

            Assert.AreEqual(CardZone.AssetZone, card.CurrentZone, "该编号的卡进了资产区");
            Assert.AreEqual(1, card.ControllerId, "归属 P1");
        }

        /// <summary>
        /// 【2026-10 回退】`attach &lt;附属编号|UID&gt; &lt;宿主编号|UID&gt;`（**不带玩家参数**）：
        /// 附属用**卡牌编号**指定（双方范围内定位，场上优先），宿主用场上卡。
        /// 注：编号＝模板 UID **第一个下划线之前**的部分，所以测试编号不能带下划线（`TS_pm_att` 的编号其实是 `TS`）。
        /// </summary>
        public void TestPMCommand_attach_编号指定()
        {
            var game = NewGame(1);
            var areaUid = game.AreaManager.GetOrderedAreaUids()[0];
            var host = PutInArea(game, "TSPMHOST", 1, areaUid);
            var attInstance = PutInArea(game, "TSPMATT", 1, areaUid);

            Run(game, $"attach TSPMATT {host.UID}");

            Assert.AreEqual(CardZone.AttachedZone, attInstance.CurrentZone, "附属进入附属子区域");
            Assert.IsTrue(ReferenceEquals(host, attInstance.AttachedTo), "附属记录宿主");
            Assert.IsTrue(host.AttachedCards.Contains(attInstance), "宿主记录附属");
        }

        /// <summary>`attacharea &lt;附属编号|UID&gt; &lt;地区编号&gt;`（不带玩家参数）：结附到指定地区。</summary>
        public void TestPMCommand_attacharea_编号指定()
        {
            var game = NewGame(1);
            var areaUid = game.AreaManager.GetOrderedAreaUids()[0];
            var attInstance = PutInArea(game, "TSPMATTAREA", 1, areaUid);

            Run(game, "attacharea TSPMATTAREA 1");

            Assert.AreEqual(CardZone.AttachedZone, attInstance.CurrentZone, "进入附属子区域");
            Assert.IsNull(attInstance.AttachedTo, "地区附属不指向具体角色");
            Assert.AreEqual(areaUid, attInstance.ZoneDetailId, "ZoneDetailId＝地区 UID");
        }

        /// <summary>`seal &lt;封印卡编号|UID&gt; &lt;目标编号|UID&gt;`（不带玩家参数）：目标必须是场上卡。</summary>
        public void TestPMCommand_seal_编号指定()
        {
            var game = NewGame(1);
            var areaUid = game.AreaManager.GetOrderedAreaUids()[0];
            // 封印卡与目标同属 P1（跨方封印会被"区域归属反转"逻辑把封印卡退回手牌，属既有规则，非本命令职责）
            var target = PutInArea(game, "TSPMSEALTARGET", 1, areaUid);
            var sealCard = PutInHand(game, Probe("TSPMSEALCARD"), 1);

            Run(game, $"seal TSPMSEALCARD {target.UID}");

            Assert.AreEqual(CardZone.SealedZone, sealCard.CurrentZone, "封印卡进入封印子区域");
            Assert.IsTrue(ReferenceEquals(target, sealCard.SealedBy), "封印卡记录目标");
            Assert.IsTrue(target.IsSealed, "目标被标记为已封印");
            Assert.IsTrue(target.SealedCards.Contains(sealCard), "目标记录封印卡");
        }

        /// <summary>`sealarea &lt;封印卡编号|UID&gt; &lt;地区编号&gt;`（不带玩家参数）：封印到指定地区。</summary>
        public void TestPMCommand_sealarea_编号指定()
        {
            var game = NewGame(1);
            var areaUid = game.AreaManager.GetOrderedAreaUids()[0];
            var sealCard = PutInHand(game, Probe("TSPMSEALAREA"), 1);

            Run(game, "sealarea TSPMSEALAREA 1");

            Assert.AreEqual(CardZone.SealedZone, sealCard.CurrentZone, "进入封印子区域");
            Assert.IsNull(sealCard.SealedBy, "地区封印不指向具体角色");
            Assert.AreEqual(areaUid, sealCard.ZoneDetailId, "ZoneDetailId＝地区 UID");
        }

        /// <summary>回退后 attach 只接受两个参数：多给玩家参数必须被判为用法错误。</summary>
        public void TestPMCommand_attach_不接受玩家参数()
        {
            var game = NewGame(1);
            var areaUid = game.AreaManager.GetOrderedAreaUids()[0];
            var host = PutInArea(game, "TSPMHOST2", 1, areaUid);
            var attInstance = PutInArea(game, "TSPMATT2", 1, areaUid);

            bool ok = game.PMCommandManager.TryExecuteCommand($"attach 1 TSPMATT2 {host.UID}", out string error);

            Assert.IsFalse(ok, "attach 不接受玩家参数 → 用法错误");
            Assert.IsTrue(!string.IsNullOrEmpty(error), "必须给出可读错误");
            Assert.AreEqual(CardZone.AreaZone, attInstance.CurrentZone, "状态不变（未被结附）");
        }

        // ==================== ⑧b 附属/封印的目标：地区 与 秘社卡（2026-10-21 用户实测） ====================

        private const string PlayerCardDir = "res://Cards/Data/PlayerCards/JC/";

        /// <summary>加载真实 JC 卡模板（含效果注入），用于"真实灵体卡"这类不能靠探针表达的用例。</summary>
        private static PlayerCardData LoadJc(string file)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var t = Godot.ResourceLoader.Load<PlayerCardData>(PlayerCardDir + file + ".tres");
            if (t != null) CardEffectFactory.EnsureEffects(t);
            return t;
        }

        /// <summary>
        /// 【用户实测】`kill` 杀不死"我方地区里魔法领域较多的灵体"。
        /// 旧实现按"打满防御"制造死亡（`DealDamageToInstance`），而灵体挂在 `DamagePreventer` 上
        /// ⇒ 伤害被整段防止 ⇒ 既不写伤害也不判死，命令还照打"💀 杀死"。
        /// 用户口径：**灵体只是防止伤害，不是免疫死亡**，且**直接消灭不能用分配伤害的方式**
        /// ⇒ `kill` 改为直接走 `ResolveDeath(Destroy)`：灵体照样被消灭，且**不产生任何伤害**。
        /// </summary>
        public void TestPMCommand_kill_灵体角色也能杀死()
        {
            var game = NewGame(1);
            string area = game.AreaManager.GetOrderedAreaUids()[0];
            var spirit = game.CardManager.CreateCardInstance(LoadJc("JC022_yinluxianzi"), 1);
            game.ZoneManager.MoveToArea(spirit, area, 1);

            // 前置：JC022 带 1 个魔法领域图标，对手在该地区 0 个 ⇒ 灵体成立
            Assert.IsTrue(DamageRules.IsSpirit(spirit), "前置：JC022 是灵体");
            Assert.IsTrue(DamageRules.IsSpiritPrevention(spirit, game.ZoneManager), "前置：灵体防止伤害成立");
            game.CardManager.DealDamageToInstance(spirit, 3);
            Assert.AreEqual(0, spirit.Damage, "前置：普通伤害被灵体完全防止（不落地）");

            // 死亡瞬间的伤害快照：消灭若走"分配伤害"，这里必然是"防御已被打满"的正数。
            int damageAtDeath = -1;
            game.CardManager.OnCardDied += c => { if (ReferenceEquals(c, spirit)) damageAtDeath = c.Damage; };

            bool ok = game.PMCommandManager.TryExecuteCommand($"kill {spirit.UID}", out string error);

            Assert.IsTrue(ok, $"kill 必须能杀死灵体角色，实际 error={error}");
            Assert.AreEqual(CardZone.Graveyard, spirit.CurrentZone,
                "灵体只防止伤害、不是免疫死亡 ⇒ kill 应把它送进墓地");
            Assert.AreEqual(0, damageAtDeath,
                "『直接消灭』不走伤害路径 ⇒ 死亡瞬间伤害必须为 0（不能被'打满防御'的方式实现）");
        }

        /// <summary>
        /// 对照：真正"免疫死亡"的效果（`CardManager.DeathPreventer`）仍应拦住 `kill`，
        /// 且必须**明确报失败**（不能静默假装杀死）。
        /// </summary>
        public void TestPMCommand_kill_死亡免疫仍阻止且明确报错()
        {
            var game = NewGame(1);
            string area = game.AreaManager.GetOrderedAreaUids()[0];
            var unit = PutInArea(game, "TSPMKILLIMMUNE", 1, area);
            game.CardManager.DeathPreventer = (card, cause) => ReferenceEquals(card, unit);

            bool ok = game.PMCommandManager.TryExecuteCommand($"kill {unit.UID}", out string error);

            Assert.IsFalse(ok, "死亡被效果阻止 ⇒ kill 必须报失败");
            Assert.IsTrue(!string.IsNullOrEmpty(error), "必须给出可读失败原因");
            Assert.AreEqual(CardZone.AreaZone, unit.CurrentZone, "卡留在场上");
        }

        /// <summary>按 EffectId 从模板里取效果（找不到返回 null）。</summary>
        private static EffectData FindEffect(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        /// <summary>
        /// 【2026-10-21·用户口径】**"直接消灭角色不能用分配伤害的方式"** —— 核对 JC091 谋杀。
        /// 正确链路：`ActionVerb.Destroy` → `CardManager.DestroyInstance` → `ResolveDeath(DeathCause.Destroy)`，
        /// **不经过** `DealDamageToInstance`（那会被灵体/伤害护盾拦下，还会广播"受到伤害"类触发）。
        ///  · 结构：效果动作必须只有 `Destroy`，**不得**出现 `DealDamage`；
        ///  · 行为：人类＋灵体（足以致死的伤害都被完全防止）的角色仍被消灭，且死亡瞬间伤害为 0。
        /// </summary>
        public void TestJC091_直接消灭不走伤害路径()
        {
            // ① 结构：消灭＝Destroy，不是"分配伤害"
            var tmpl = LoadJc("JC091_mousha");
            var eff = FindEffect(tmpl, "JC091_1_DestroyHuman");
            Assert.IsNotNull(eff, "JC091 应有消灭效果 JC091_1_DestroyHuman");
            bool hasDestroy = false, hasDamage = false;
            foreach (var a in eff.Actions)
            {
                if (a == null) continue;
                if (a.Verb == ActionVerb.Destroy) hasDestroy = true;
                if (a.Verb == ActionVerb.DealDamage) hasDamage = true;
            }
            Assert.IsTrue(hasDestroy, "JC091 动作为 Destroy（直接消灭）");
            Assert.IsFalse(hasDamage, "直接消灭不得用『分配伤害』实现（动作里不该出现 DealDamage）");

            // ② 行为：人类＋灵体，伤害全被防止 —— 消灭照样成立，且不写任何伤害
            var game = NewGame(1);
            string area = game.AreaManager.GetOrderedAreaUids()[0];
            var probe = Probe("TSJC091HUMAN");          // 角色，防御 3
            probe.SubCategories.Add("人类");             // 目标合法性：读实例当前类别
            probe.MagicDomains.Add(MagicDomain.Mind);   // 1 个领域图标 ⇒ 灵体判定"本方 > 对手"
            var human = game.CardManager.CreateCardInstance(probe, 1);
            game.ZoneManager.MoveToArea(human, area, 1);
            human.Grant("Keyword", "灵体");              // MoveToArea 会 ResetToBaseState，故授予放在移动之后

            Assert.IsTrue(DamageRules.IsSpiritPrevention(human, game.ZoneManager),
                "前置：本方图标 1 > 对手 0 ⇒ 灵体防止伤害成立");
            game.CardManager.DealDamageToInstance(human, 99);
            Assert.AreEqual(0, human.Damage, "前置：足以致死的伤害被灵体完全防止（不落地）");
            Assert.AreEqual(CardZone.AreaZone, human.CurrentZone, "前置：伤害被防止 ⇒ 卡仍在场");

            int damageAtDeath = -1;
            game.CardManager.OnCardDied += c => { if (ReferenceEquals(c, human)) damageAtDeath = c.Damage; };

            var src = game.CardManager.CreateCardInstance(tmpl, 1);   // 事务卡来源（结算时无需在场上）
            game.EffectEngine.ResolveEffect(eff, src, human);

            Assert.AreEqual(CardZone.Graveyard, human.CurrentZone,
                "『消灭』是直接死亡：灵体只防伤害、不免疫死亡 ⇒ JC091 必须能消灭它");
            Assert.AreEqual(0, damageAtDeath,
                "消灭不得通过伤害落地（死亡瞬间伤害必须为 0）");
        }

        /// <summary>`attach &lt;附属&gt; &lt;地区编号&gt;`（第二个参数写地区）＝ attacharea。</summary>
        public void TestPMCommand_attach_地区编号等价attacharea()
        {
            var game = NewGame(1);
            var areaUid = game.AreaManager.GetOrderedAreaUids()[0];
            var att = PutInHand(game, Probe("TSPMATTD2", CardCategory.Attachment), 1);

            bool ok = game.PMCommandManager.TryExecuteCommand($"attach {att.UID} 1", out string error);

            Assert.IsTrue(ok, $"attach <附属> <地区编号> 应可用，实际 error={error}");
            Assert.AreEqual(CardZone.AttachedZone, att.CurrentZone, "进入附属子区域");
            Assert.IsNull(att.AttachedTo, "地区附属不指向具体卡");
            Assert.AreEqual(areaUid, att.ZoneDetailId, "ZoneDetailId＝地区 UID");
            Assert.IsTrue(att.IsAttached, "已标记为结附");
        }

        /// <summary>`attach &lt;附属&gt; &lt;秘社实例UID&gt;`：结附到秘社卡（CouncilZone），ZoneDetailId 为空串。</summary>
        public void TestPMCommand_attach_结附到秘社卡()
        {
            var game = NewGame(1);
            var council = game.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0];
            Assert.IsNotNull(council, "前置：玩家1 有秘社卡");
            var att = PutInHand(game, Probe("TSPMATTC1", CardCategory.Attachment), 1);

            bool ok = game.PMCommandManager.TryExecuteCommand($"attach {att.UID} {council.UID}", out string error);

            Assert.IsTrue(ok, $"结附到秘社卡应可用（旧实现只认争夺区 ⇒ 报「未找到场上宿主卡」），实际 error={error}");
            Assert.AreEqual(CardZone.AttachedZone, att.CurrentZone, "进入附属子区域");
            Assert.IsTrue(ReferenceEquals(council, att.AttachedTo), "附属记录秘社宿主");
            Assert.IsTrue(council.AttachedCards.Contains(att), "秘社记录附属");
            Assert.AreEqual("", att.ZoneDetailId, "秘社没有地区 ⇒ ZoneDetailId 为空串（与生产结算同口径）");
        }

        /// <summary>`attach &lt;附属&gt; &lt;秘社卡编号&gt;`：秘社卡没有 `PlayerTemplate`，编号要走 `CouncilTemplate`。</summary>
        public void TestPMCommand_attach_按秘社编号指定宿主()
        {
            var game = NewGame(1);
            var council = game.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0];
            string code = council.CouncilTemplate.UID.Split('_')[0];
            var att = PutInHand(game, Probe("TSPMATTC2", CardCategory.Attachment), 1);

            bool ok = game.PMCommandManager.TryExecuteCommand($"attach {att.UID} {code}", out string error);

            Assert.IsTrue(ok, $"按秘社卡编号指定宿主应可用（旧实现取不到编号），实际 error={error}");
            Assert.IsNotNull(att.AttachedTo, "已结附");
            Assert.IsNotNull(att.AttachedTo.CouncilTemplate, "宿主是一张秘社卡");
        }

        /// <summary>`seal &lt;封印卡&gt; &lt;秘社实例UID&gt;`：封印到秘社卡上。</summary>
        public void TestPMCommand_seal_封印到秘社卡()
        {
            var game = NewGame(1);
            var council = game.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0];
            var sealCard = PutInHand(game, Probe("TSPMSEALC1"), 1);

            bool ok = game.PMCommandManager.TryExecuteCommand($"seal {sealCard.UID} {council.UID}", out string error);

            Assert.IsTrue(ok, $"封印到秘社卡应可用（旧实现只认争夺区），实际 error={error}");
            Assert.AreEqual(CardZone.SealedZone, sealCard.CurrentZone, "封印卡进入封印子区域");
            Assert.IsTrue(ReferenceEquals(council, sealCard.SealedBy), "封印卡记录秘社宿主");
            Assert.IsTrue(council.SealedCards.Contains(sealCard), "秘社记录封印卡");
        }

        /// <summary>`seal &lt;封印卡&gt; &lt;地区编号&gt;`（第二个参数写地区）＝ sealarea。</summary>
        public void TestPMCommand_seal_地区编号等价sealarea()
        {
            var game = NewGame(1);
            var areaUid = game.AreaManager.GetOrderedAreaUids()[0];
            var sealCard = PutInHand(game, Probe("TSPMSEALD2"), 1);

            bool ok = game.PMCommandManager.TryExecuteCommand($"seal {sealCard.UID} 1", out string error);

            Assert.IsTrue(ok, $"seal <封印卡> <地区编号> 应可用，实际 error={error}");
            Assert.AreEqual(CardZone.SealedZone, sealCard.CurrentZone, "进入封印子区域");
            Assert.IsNull(sealCard.SealedBy, "地区封印不指向具体卡");
            Assert.AreEqual(areaUid, sealCard.ZoneDetailId, "ZoneDetailId＝地区 UID");
        }

        /// <summary>
        /// 【缺陷回归】`detach` 原先把 `ZoneDetailId` 无条件清空 ⇒ 地区附属留在附属区却丢掉地区归属
        /// （UI 挂不上 / 按地区统计的判据全部失效）。现地区附属必须保留 `ZoneDetailId`。
        /// </summary>
        public void TestPMCommand_detach_地区附属保留地区归属()
        {
            var game = NewGame(1);
            var areaUid = game.AreaManager.GetOrderedAreaUids()[0];
            var att = PutInHand(game, Probe("TSPMDETAC1", CardCategory.Attachment), 1);
            Run(game, $"attacharea {att.UID} 1");
            Assert.AreEqual(CardZone.AttachedZone, att.CurrentZone, "前置：已结附到地区");

            Run(game, $"detach {att.UID}");

            Assert.IsFalse(att.IsAttached, "已解除结附标记");
            Assert.AreEqual(areaUid, att.ZoneDetailId, "地区归属必须保留（否则卡变成无归属孤儿）");
        }

        // ==================== ⑨ 全命令参数审计（用户实测"其他命令可能也有这个问题"） ====================
        // 目的：把"用户会自然敲的写法"与"命令实际接受的形式"逐条对齐，避免再出现
        // `kill inst_64` 那种"看起来像用法错误、其实命令不可用"的回归。

        /// <summary>
        /// 【用户实测对齐】`damage &lt;UID&gt; &lt;数值&gt;`（**省略 card 关键字**）必须直接生效 ——
        /// `kill inst_64` 能省关键字，`damage` 却要求必须写 `card`，这种不一致最容易让人判成"命令坏了"。
        /// </summary>
        public void TestPMCommand_audit_damage省略关键字也可用()
        {
            var game = NewGame(1);
            var areaUid = game.AreaManager.GetOrderedAreaUids()[0];
            var unit = PutInArea(game, "TSPMAUD1", 1, areaUid);

            bool ok = game.PMCommandManager.TryExecuteCommand($"damage {unit.UID} 2", out string error);

            Assert.IsTrue(ok, $"`damage <UID> <数值>` 应可用，实际 error={error}");
            Assert.AreEqual(2, unit.Damage, "应真的造成 2 点伤害");
        }

        /// <summary>`damage card &lt;UID&gt; &lt;数值&gt;`（带关键字）与省略写法等价。</summary>
        public void TestPMCommand_audit_damage带关键字等价()
        {
            var game = NewGame(1);
            var areaUid = game.AreaManager.GetOrderedAreaUids()[0];
            var unit = PutInArea(game, "TSPMAUD1B", 1, areaUid);

            bool ok = game.PMCommandManager.TryExecuteCommand($"damage card {unit.UID} 2", out string error);

            Assert.IsTrue(ok, $"`damage card <UID> <数值>` 应可用，实际 error={error}");
            // 注：探针防御＝3，伤害取 2 且**不足以致死**（恰好打满会进墓地、伤害归零）
            var authoritative = game.CardManager.GetInstance(unit.UID);
            Assert.IsNotNull(authoritative, "实例应仍在注册表中");
            Assert.AreEqual(2, authoritative.Damage, "应真的造成 2 点伤害");
        }

        /// <summary>`trauma &lt;UID&gt; &lt;数值&gt;`（省略关键字）同样生效。</summary>
        public void TestPMCommand_audit_trauma省略关键字也可用()
        {
            var game = NewGame(1);
            var areaUid = game.AreaManager.GetOrderedAreaUids()[0];
            var unit = PutInArea(game, "TSPMAUD2", 1, areaUid);

            bool ok = game.PMCommandManager.TryExecuteCommand($"trauma {unit.UID} 1", out string error);

            Assert.IsTrue(ok, $"`trauma <UID> <数值>` 应可用，实际 error={error}");
            Assert.AreEqual(1, unit.Trauma, "应造成 1 点创伤");
        }

        /// <summary>`damage area/hand` 的数值语义不变（关键字仍必须显式写）。</summary>
        public void TestPMCommand_audit_damage_area与hand关键字仍有效()
        {
            var game = NewGame(1);
            var areaUid = game.AreaManager.GetOrderedAreaUids()[0];
            var unit = PutInArea(game, "TSPMAUD2B", 1, areaUid);

            bool ok1 = game.PMCommandManager.TryExecuteCommand("damage area 0 1", out string e1);
            Assert.IsTrue(ok1, $"damage area 应可用，error={e1}");
            Assert.AreEqual(1, unit.Damage, "地区伤害应命中场上角色");

            var inHand = PutInHand(game, Probe("TSPMAUD2C"), 1);
            bool ok2 = game.PMCommandManager.TryExecuteCommand("damage hand 0 1", out string e2);
            Assert.IsTrue(ok2, $"damage hand 应可用，error={e2}");
        }

        /// <summary>`damage &lt;不存在的 UID&gt; 5`：给出可读错误 + 指引（不静默、不误伤）。</summary>
        public void TestPMCommand_audit_damageUID不存在给出指引()
        {
            var game = NewGame(1);

            bool ok = game.PMCommandManager.TryExecuteCommand("damage inst_nope 5", out string error);

            Assert.IsFalse(ok, "目标不存在 → 失败");
            Assert.IsTrue(error != null && error.Contains("未找到卡牌"), $"错误应说明未找到卡牌，实际: {error}");
            Assert.IsTrue(error != null && error.Contains("list"), $"错误应提示用 list 查 UID，实际: {error}");
        }

        /// <summary>`tap` / `untap` / `flip` / `covert` / `detach` 都接受裸 UID（不能要求多余关键字）。</summary>
        public void TestPMCommand_audit_单参数命令接受裸UID()
        {
            var game = NewGame(1);
            var areaUid = game.AreaManager.GetOrderedAreaUids()[0];
            var unit = PutInArea(game, "TSPMAUD3", 1, areaUid);

            bool ok = game.PMCommandManager.TryExecuteCommand($"tap {unit.UID}", out string e1);
            Assert.IsTrue(ok, $"tap <UID> 应可用，error={e1}");
            Assert.IsTrue(unit.IsTapped, "tap 应横置卡牌");

            ok = game.PMCommandManager.TryExecuteCommand($"untap {unit.UID}", out string e2);
            Assert.IsTrue(ok, $"untap <UID> 应可用，error={e2}");
            Assert.IsFalse(unit.IsTapped, "untap 应解除横置");

            ok = game.PMCommandManager.TryExecuteCommand($"covert {unit.UID}", out string e3);
            Assert.IsTrue(ok, $"covert <UID>（缺省 on）应可用，error={e3}");

            ok = game.PMCommandManager.TryExecuteCommand($"covert {unit.UID} off", out string e4);
            Assert.IsTrue(ok, $"covert <UID> off 应可用，error={e4}");

            ok = game.PMCommandManager.TryExecuteCommand($"flip {unit.UID}", out string e5);
            Assert.IsTrue(ok, $"flip <UID> 应可用，error={e5}");

            ok = game.PMCommandManager.TryExecuteCommand($"detach {unit.UID}", out string e6);
            Assert.IsTrue(ok, $"detach <UID> 应可用，error={e6}");
        }

        /// <summary>`setassetfromdeck &lt;玩家&gt; &lt;num&gt;`（帮助里的主体用法）必须可用。</summary>
        public void TestPMCommand_audit_setassetfromdeck主体用法可用()
        {
            var game = NewGame(1);

            bool ok = game.PMCommandManager.TryExecuteCommand("setassetfromdeck 1 2", out string error);

            Assert.IsTrue(ok, $"setassetfromdeck <玩家> <num> 应可用，error={error}");
        }

        /// <summary>`reset` / `list` 无参命令必须可用且不报错。</summary>
        public void TestPMCommand_audit_无参命令可用()
        {
            var game = NewGame(1);

            bool ok1 = game.PMCommandManager.TryExecuteCommand("reset", out string e1);
            Assert.IsTrue(ok1, $"reset 应可用，error={e1}");

            bool ok2 = game.PMCommandManager.TryExecuteCommand("list", out string e2);
            Assert.IsTrue(ok2, $"list 应可用，error={e2}");
        }

        /// <summary>`power` / `battle` / `investigation`：地区号越界必须报可读错误（含合法范围）。</summary>
        public void TestPMCommand_audit_对抗命令地区越界报错()
        {
            var game = NewGame(2);

            bool ok1 = game.PMCommandManager.TryExecuteCommand("power 1 9 1", out string e1);
            Assert.IsFalse(ok1, "power 地区越界 → 失败");
            Assert.IsTrue(e1 != null && e1.Contains("地区"), $"错误应说明地区问题，实际: {e1}");

            bool ok2 = game.PMCommandManager.TryExecuteCommand("battle 1 9 1", out string e2);
            Assert.IsFalse(ok2, "battle 地区越界 → 失败");
            Assert.IsTrue(e2 != null && e2.Contains("地区"), $"错误应说明地区问题，实际: {e2}");

            bool ok3 = game.PMCommandManager.TryExecuteCommand("investigation 1 9 1", out string e3);
            Assert.IsFalse(ok3, "investigation 地区越界 → 失败");
            Assert.IsTrue(e3 != null && e3.Contains("地区"), $"错误应说明地区问题，实际: {e3}");
        }

        /// <summary>`help` 必须可用（且不因帮助文本改动而抛异常）。</summary>
        public void TestPMCommand_audit_help可用()
        {
            var game = NewGame(1);

            bool ok = game.PMCommandManager.TryExecuteCommand("help", out string error);

            Assert.IsTrue(ok, $"help 应可用，error={error}");
        }

        // ==================== ⑩ flip 双向切换（用户实测） ====================

        /// <summary>
        /// 【用户实测回归】`flip` 必须**双向切换**：背面→正面、正面→背面。
        /// 旧实现只读 View 的 `IsFaceUp` 判定"当前是否正面"，该状态会过期/缺省为 false，
        /// 于是每次都被当成"背面"⇒ 表现为"只能翻成背面、翻不回来"。
        /// </summary>
        public void TestPMCommand_flip_双向切换()
        {
            var game = NewGame(1);
            var areaUid = game.AreaManager.GetOrderedAreaUids()[0];
            var unit = PutInArea(game, "TSPMFLIP", 1, areaUid);
            Assert.IsFalse(unit.IsCovert, "前置：正面朝上（非暗藏者）");

            // ① 正面 → 背面（潜伏）
            bool ok1 = game.PMCommandManager.TryExecuteCommand($"flip {unit.UID}", out string e1);
            Assert.IsTrue(ok1, $"flip 第一次应可用，error={e1}");
            Assert.IsTrue(unit.IsCovert, "正面卡 flip 后应变为背面（暗藏者）");

            // ② 背面 → 正面（揭示）
            bool ok2 = game.PMCommandManager.TryExecuteCommand($"flip {unit.UID}", out string e2);
            Assert.IsTrue(ok2, $"flip 第二次应可用，error={e2}");
            Assert.IsFalse(unit.IsCovert, "背面卡再 flip 应翻回正面（关键回归点）");

            // ③ 可反复切换
            bool ok3 = game.PMCommandManager.TryExecuteCommand($"flip {unit.UID}", out string e3);
            Assert.IsTrue(ok3, $"flip 第三次应可用，error={e3}");
            Assert.IsTrue(unit.IsCovert, "第三次应又回到背面");
        }

        /// <summary>View 报"背面"时，`flip` 仍须按**模型**判定：正面卡应翻成背面（不被过期 UI 带偏）。</summary>
        public void TestPMCommand_flip_以模型状态为准()
        {
            var game = NewGame(1);
            var areaUid = game.AreaManager.GetOrderedAreaUids()[0];
            var unit = PutInArea(game, "TSPMFLIP2", 1, areaUid);

            var faces = new List<bool>();
            game.PMCommandManager.Initialize(
                game.CardManager, game.DeckManager,
                () => game.AreaManager.GetOrderedAreaUids(),
                (pid, count) => { },
                game.ZoneManager,
                onZoneChanged: null,
                refreshCardUI: null,
                getFaceUp: uid => false,                      // 故意让 View 说"背面"（过期状态）
                setFaceUp: (uid, face) => faces.Add(face));

            Run(game, $"flip {unit.UID}");

            Assert.IsTrue(faces.Count >= 1, "flip 必须调用 setFaceUp 同步 UI 朝向");
            Assert.IsFalse(faces[faces.Count - 1], "模型是正面 → 应翻成背面（UI 状态过期不影响判定）");
            Assert.IsTrue(unit.IsCovert, "模型应记为暗藏者");
        }

        /// <summary>`flip &lt;不存在的 UID&gt;`：给出可读错误 + 指引。</summary>
        public void TestPMCommand_flip_UID不存在给出提示()
        {
            var game = NewGame(1);

            bool ok = game.PMCommandManager.TryExecuteCommand("flip inst_nope", out string error);

            Assert.IsFalse(ok, "目标不存在 → 失败");
            Assert.IsTrue(error != null && error.Contains("未找到卡牌"), $"错误应说明未找到卡牌，实际: {error}");
        }

        // ==================== ② jumpto <步骤名>[地区号] ====================

        public void TestPMCommand_jumpto_跳到行动步骤()
        {
            var game = NewGame();
            var tm = game.TurnManager;
            tm.FirstPlayerId = 1;
            tm.EnterPhase(global::TurnManager.TurnPhase.StartPrepare);   // 先到准备步骤

            Run(game, "jumpto ActionFirst");

            Assert.AreEqual(global::TurnManager.TurnPhase.ActionFirst, tm.CurrentPhase, "应跳到先手行动步骤");
            Assert.AreEqual(tm.GetPriorityPlayer(), tm.PriorityPlayerId, "目标步骤照常分配行动权（天生优先玩家）");
        }

        public void TestPMCommand_jumpto_跳到指定地区对抗()
        {
            var game = NewGame(2);   // 2 个地区
            var tm = game.TurnManager;
            Assert.AreEqual(2, game.AreaManager.GetOrderedAreaUids().Count, "前置：2 个地区");

            Run(game, "jumpto CombatInvestigation1");
            Assert.AreEqual(global::TurnManager.TurnPhase.CombatInvestigation, tm.CurrentPhase, "应跳到调查对抗步骤");
            Assert.AreEqual(1, tm.CurrentCombatAreaNo, "地区游标＝1 地区");

            Run(game, "jumpto CombatStrength2");
            Assert.AreEqual(global::TurnManager.TurnPhase.CombatStrength, tm.CurrentPhase, "应跳到战斗对抗步骤");
            Assert.AreEqual(2, tm.CurrentCombatAreaNo, "地区游标＝2 地区（CombatStrength2）");

            Run(game, "jumpto CombatPower1");
            Assert.AreEqual(global::TurnManager.TurnPhase.CombatPower, tm.CurrentPhase, "应跳到势力对抗步骤");
            Assert.AreEqual(1, tm.CurrentCombatAreaNo, "地区游标＝1 地区");
        }

        /// <summary>中间经过的步骤**不结算**：`PreCombat` 会收集"机动触发"，直接跳到调查对抗则不应有任何条目入堆叠。</summary>
        public void TestPMCommand_jumpto_中间步骤不结算()
        {
            var game = NewGame(2);
            var tm = game.TurnManager;
            string area = game.AreaManager.GetOrderedAreaUids()[0];

            // 场上放一张"机动触发"的卡（若结算 PreCombat 就会被收集入堆叠）
            var tmpl = Probe("TS_pm_maneuver");
            tmpl.EffectDataList.Add(new EffectData
            {
                EffectId = "TS_pm_maneuver_e",
                Timing = EffectTiming.ManeuverTrigger,
                Target = new TargetSpec { Kind = TargetKind.Area, NeedsSelection = true },
                Actions = new Array<EffectAction>(),
            });
            tmpl._effectsInjected = true;
            var unit = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.MoveToArea(unit, area, 1);

            tm.FirstPlayerId = 1;
            tm.EnterPhase(global::TurnManager.TurnPhase.ActionSecond);
            Assert.IsTrue(game.StackManager.IsEmpty, "前置：堆叠为空");

            Run(game, "jumpto CombatInvestigation1");

            Assert.IsTrue(game.StackManager.IsEmpty,
                "跳转不结算中间步骤 ⇒ PreCombat 的机动触发没有被收集（堆叠仍为空）");
            Assert.AreEqual(global::TurnManager.TurnPhase.CombatInvestigation, tm.CurrentPhase, "已到目标步骤");
        }

        /// <summary>`jumpto EndRecover`：目标步骤**照常结算**（手牌上限弃牌），且后续游戏正常推进。</summary>
        public void TestPMCommand_jumpto_EndRecover正常结算并继续()
        {
            var game = NewGame();
            var tm = game.TurnManager;
            tm.FirstPlayerId = 1;
            tm.EnterPhase(global::TurnManager.TurnPhase.ActionFirst);

            // 手牌超上限 2 张（重置步骤之外的正常结算路径见 P3AtomicDecisionLockTests）
            while (tm.GetHandOf(1).Count <= tm.HandLimit + 1)
            {
                var c = game.CardManager.CreateCardInstance(Probe($"TS_pm_hand{tm.GetHandOf(1).Count}"), 1);
                game.ZoneManager.MoveToHand(c, 1);
            }
            int turnBefore = tm.TurnCount;

            Run(game, "jumpto EndRecover");

            Assert.IsTrue(tm.GetHandOf(1).Count <= tm.HandLimit,
                "恢复步骤照常结算手牌上限（多余手牌已弃掉）");
            Assert.IsTrue(tm.TurnCount > turnBefore || tm.CurrentPhase != global::TurnManager.TurnPhase.EndRecover,
                "恢复步骤结算完毕 → 后续流程照常推进（换回合/进入下一阶段）");
        }

        public void TestPMCommand_jumpto_非法步骤名不改变状态()
        {
            var game = NewGame();
            var tm = game.TurnManager;
            tm.FirstPlayerId = 1;
            tm.EnterPhase(global::TurnManager.TurnPhase.ActionFirst);
            var before = tm.CurrentPhase;

            Run(game, "jumpto NoSuchStep");
            Assert.AreEqual(before, tm.CurrentPhase, "非法步骤名 → 状态不变");

            Run(game, "jumpto CombatInvestigation9");   // 地区号越界
            Assert.AreEqual(before, tm.CurrentPhase, "地区号越界 → 状态不变");
        }
    }
}
