using System;
using Godot;
using Script.Data.Cards;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【XQLC 批3·2026-11-12】用户实测三条（XQ009 时序 / XQ009 版本号 / XQ010 致因归因）的守门用例。
    ///
    /// 三条的共同结构：**都长在"结算时机"上**，而不是声明层——
    ///  · XQ009 顺序：潜伏原本挂在 `DoPassTurn`（移交先手，排在恢复步骤弃牌之后）⇒ 翻面晚于弃牌；
    ///  · XQ009 版本号：兑现门禁只看"是否在争夺区"，没看"还是不是同一次进场"⇒ 闪烁/翻面过也会潜伏；
    ///  · XQ010 致因：死亡触发在卡已进墓地后结算，`ControllerId` 被 `MoveToGraveyard` 重置成拥有者
    ///    ⇒ "我方夺控的敌方卡"的致因被算回敌方。
    /// </summary>
    public class XQ009TurnEndLatentOrderTests : TestRunner
    {
        private const string Src = "res://Script/Manager/TurnManager.cs";

        private static string ReadSource()
        {
            using var f = FileAccess.Open(Src, FileAccess.ModeFlags.Read);
            Assert.IsNotNull(f, $"应能读取 {Src}");
            return f?.GetAsText() ?? "";
        }

        /// <summary>剔掉整行注释（`//` 开头）——否则"把调用注释掉"也能让契约假绿。</summary>
        private static string StripCommentLines(string text)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var line in text.Split('\n'))
            {
                var t = line.TrimStart();
                if (t.StartsWith("//", StringComparison.Ordinal)) continue;
                sb.Append(line).Append('\n');
            }
            return sb.ToString();
        }

        /// <summary>截取某个方法的方法体（从签名后到下一个"行首 4 空格 + }"）。</summary>
        private static string MethodBody(string src, string signature, int maxLen = 3000)
        {
            int i = src.IndexOf(signature, StringComparison.Ordinal);
            if (i < 0) return "";
            i += signature.Length;
            int end = src.IndexOf("\n    }", i, StringComparison.Ordinal);
            if (end < 0 || end - i > maxLen) end = Math.Min(src.Length, i + maxLen);
            return src.Substring(i, end - i);
        }

        /// <summary>
        /// 【XQ009 顺序】"本回合结束时…潜伏"必须在**结束步骤**（`DoCleanup`）兑现，
        /// 不得留在 `DoPassTurn`（移交先手）——阶段顺序是 EndCleanup → EndRecover(弃牌) → EndPassTurn，
        /// 留在后者就等于"弃牌之后才翻面"（用户实测：恢复步骤内才翻面）。
        /// </summary>
        [Scenario("SCN-XQ009-ADMISSION-73D8E23431")]
        public void TestXQ009_潜伏兑现必须在结束步骤而非移交先手()
        {
            var src = StripCommentLines(ReadSource());

            var cleanup = MethodBody(src, "private void DoCleanup()");
            Assert.IsTrue(cleanup.Length > 0, "应能定位到 DoCleanup 方法体（定位失败会让本判据永远绿，故直接失败）");
            Assert.IsTrue(cleanup.Contains("ApplyTurnEndLatents()", StringComparison.Ordinal),
                "结束步骤（DoCleanup）必须兑现回合结束潜伏——它排在恢复步骤弃牌之前");

            var passTurn = MethodBody(src, "private void DoPassTurn()");
            Assert.IsTrue(passTurn.Length > 0, "应能定位到 DoPassTurn 方法体");
            Assert.IsFalse(passTurn.Contains("ApplyTurnEndLatents()", StringComparison.Ordinal),
                "移交先手（DoPassTurn）不得再兑现——那一步在恢复步骤弃牌之后，会让翻面晚于弃牌");
        }

        /// <summary>
        /// 【XQ009 正例】登记后什么都没发生 ⇒ 回合结束必须潜伏。
        /// 没有这条，"永远不潜伏"也能让上面那条与版本号负例全绿。
        /// </summary>
        [Scenario("SCN-XQ009-ADMISSION-6BF3905086")]
        public void TestXQ009_登记后未变动_回合结束应潜伏()
        {
            var game = XqLcFixRig.NewGame();
            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var tmpl = XqLcFixRig.Probe("TS_xq009_keep", category: CardCategory.Character);
            var card = XqLcFixRig.OnField(game, tmpl, 1, area);

            game.EffectEngine.ScheduleTurnEndLatent(card);
            game.EffectEngine.ApplyTurnEndLatents();

            Assert.IsTrue(card.IsCovert, "登记后状态未变 ⇒ 回合结束必须潜伏（否则负例没有对照意义）");
        }

        [Scenario("SCN-XQ009-ADMISSION-E23D3E9F84")]
        public void TestXQ009_真实打出后锁现身版本_未变版应潜伏()
            => CheckRealCastLatent(false);

        [Scenario("SCN-XQ009-ADMISSION-537C5712D0")]
        public void TestXQ009_真实打出后再翻面_延时不得潜伏()
            => CheckRealCastLatent(true);

        private static void CheckRealCastLatent(bool changeAfterReveal)
        {
            var game = XqLcFixRig.NewGame();
            string area = game.AreaManager.GetOrderedAreaUids()[0];
            XqLcFixRig.GiveAssets(game, 1, 4);
            var spell = game.CardManager.CreateCardInstance(XqLcFixRig.Load("XQ009_linshizhengzhao"), 1);
            game.ZoneManager.MoveToHand(spell, 1);
            var card = XqLcFixRig.OnField(game, XqLcFixRig.Probe("TS_xq009_real_cast"), 1, area);
            card.SetCovert(true);
            int beforeReveal = card.VersionId;
            XqLcFixRig.AdvanceToMyActionStep(game);
            Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID, null, card.UID), "真实打出临时征召");
            XqLcFixRig.Drain(game);
            Assert.IsFalse(card.IsCovert, "首次现身成功");
            Assert.AreNotEqual(beforeReveal, card.VersionId, "现身自身变版，延时应锁动作后的版本");
            int afterReveal = card.VersionId;
            if (changeAfterReveal)
            {
                card.SetCovert(true);
                card.SetCovert(false);
                Assert.AreNotEqual(afterReveal, card.VersionId, "登记之后再次变版");
            }
            game.EffectEngine.ApplyTurnEndLatents();
            Assert.AreEqual(!changeAfterReveal, card.IsCovert, "真实卡完成现身后登记，兑现按现身后版本检查");
        }

        /// <summary>
        /// 【XQ009 第 2 条】"若**因此效果进场的**角色仍然在场"——只有"还是同一次进场"才潜伏。
        /// 卡在场上被翻来翻去（正→背→正）区域没变，但版本号变了 ⇒ 已不是那次进场 ⇒ **不得**潜伏。
        /// </summary>
        [Scenario("SCN-XQ009-ADMISSION-0DD7C55325")]
        public void TestXQ009_登记后版本号变化_回合结束不得潜伏()
        {
            var game = XqLcFixRig.NewGame();
            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var tmpl = XqLcFixRig.Probe("TS_xq009_changed", category: CardCategory.Character);
            var card = XqLcFixRig.OnField(game, tmpl, 1, area);

            game.EffectEngine.ScheduleTurnEndLatent(card);
            int verAtRegister = card.VersionId;

            card.SetCovert(true);    // 版本号 +
            card.SetCovert(false);   // 版本号 +，且回到正面
            Assert.AreNotEqual(verAtRegister, card.VersionId, "前置：状态版本号确实变了");
            Assert.AreEqual(CardZone.AreaZone, card.CurrentZone, "前置：仍在争夺区（不是靠离场躲过去的）");

            game.EffectEngine.ApplyTurnEndLatents();

            Assert.IsFalse(card.IsCovert,
                "版本号已变 ⇒ 不是「因此效果进场」的那一次 ⇒ 不得潜伏（用户实测第 2 条）");
        }
    }

    /// <summary>
    /// 【XQ015·2026-11-12 用户实测】"人类改写为吸血鬼"必须真的**失去人类类别**。
    ///
    /// 服务端规则本身是对的（`HasSubCategory` 走外部钩子的 Removed 分支），缺口在**快照投影**：
    /// `r.RemovedSubCategories` 原先只填「压制层」（`SuppressedSubCategories`），
    /// 而"拥有者级改写"抹掉的类别是**外部钩子**返回的 `Removed`、不进压制层
    /// ⇒ 客户端按"模板固有 ∪ 已下发集合"重建时把「人类」加回来（用户："现在没有失去人类类别"）。
    /// </summary>
    public class XQ015SnapshotSubCategoryTests : TestRunner
    {
        public void TestXQ015_投影必须下发被改写掉的类别()
        {
            var game = XqLcFixRig.NewGame();
            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var tmpl = XqLcFixRig.Probe("TS_xq015_human", category: CardCategory.Character);
            var card = XqLcFixRig.OnField(game, tmpl, 1, area);
            Assert.IsTrue(card.HasSubCategory("人类"), "前置：出厂具有「人类」");

            // 模拟 XQ015 的"拥有者级改写"：人类 → 吸血鬼（与 EffectEngine.GetOwnedSubCategoryOverride 同形态）。
            // ⚠ 两个钩子都要设：`Override` 负责"人类是否还算存在"，`Adds` 负责"列举时额外出现吸血鬼"
            //    （生产环境由 `CardManager.CreateCardInstance` 同时装成 `EE.GetOwnedSubCategoryOverride/Adds`）。
            card.ExternalSubCategoryOverride = (c, sub) =>
                string.Equals(sub, "人类", StringComparison.Ordinal) ? SubCategoryOverride.Removed
                : string.Equals(sub, "吸血鬼", StringComparison.Ordinal) ? SubCategoryOverride.Added
                : SubCategoryOverride.None;
            card.ExternalSubCategoryAdds = c => new System.Collections.Generic.List<string> { "吸血鬼" };

            Assert.IsFalse(card.HasSubCategory("人类"), "前置：服务端规则层已抹掉「人类」");
            Assert.IsTrue(card.HasSubCategory("吸血鬼"), "前置：服务端规则层已追加「吸血鬼」");

            var r = ZoneManager.ProjectCard(card, CardZone.AreaZone, 1);
            Assert.IsNotNull(r, "应能投影出卡快照");

            Assert.IsTrue(r.SubCategories.Contains("吸血鬼"), "有效类别里的「吸血鬼」必须随快照下发（否则客户端看不到）");
            Assert.IsFalse(r.SubCategories.Contains("人类"), "有效类别里不该再出现「人类」");
            Assert.IsTrue(r.RemovedSubCategories.Contains("人类"),
                "被外部改写抹掉的「人类」必须进 RemovedSubCategories——"
                + "否则客户端重建按「模板固有 ∪ 已下发」把人类加回来（用户实测：没失去人类类别）");
        }
    }

    /// <summary>
    /// 【XQ010·赛果归因】"是谁的卡牌或能力"必须按**发动时的控制者**判，不是按**拥有者**。
    /// 死亡触发在卡已进墓地之后结算，而进墓地会把 `ControllerId` 重置成 `OwnerId`
    /// ⇒ 必须留一份"死前控制者"快照供归因使用。
    /// </summary>
    public class XQ010DiscardAttributionTests : TestRunner
    {
        /// <summary>夺控后再死亡：`LastControllerBeforeDeath` 必须是**夺控后的控制者**（1），不是拥有者（2）。</summary>
        public void TestXQ010_我方夺控的敌方卡死亡_死前控制者应为夺控者()
        {
            var game = XqLcFixRig.NewGame();
            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var tmpl = XqLcFixRig.Probe("TS_xq010_owned_by_p2", category: CardCategory.Character);

            // P2 拥有、先由 P2 控制
            var card = XqLcFixRig.OnField(game, tmpl, 2, area);
            Assert.AreEqual(2, card.OwnerId, "前置：拥有者是 P2");
            Assert.AreEqual(2, card.ControllerId, "前置：控制者初始是 P2");

            // P1 夺控（"获得了对手的 XQ012 控制权"同款形态）
            game.ZoneManager.MoveToArea(card, area, 1);
            Assert.AreEqual(1, card.ControllerId, "前置：夺控后控制者是 P1");

            game.CardManager.ResolveDeath(card, CardManager.DeathCause.Destroy);

            Assert.AreEqual(2, card.OwnerId, "进墓地不改拥有者");
            Assert.AreEqual(2, card.ControllerId, "进墓地会把控制者重置成拥有者（这正是需要快照的原因）");
            Assert.AreEqual(1, card.LastControllerBeforeDeath,
                "死前控制者必须是 P1（夺控者）——XQ010 的「对手的卡牌或能力」按它归因，"
                + "否则我方发动的能力会被算成对手的（用户实测）");
        }

        /// <summary>反例：本来就属本方、死了也不该留下"敌方控制者"痕迹。</summary>
        public void TestXQ010_本方卡死亡_死前控制者仍为本方()
        {
            var game = XqLcFixRig.NewGame();
            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var tmpl = XqLcFixRig.Probe("TS_xq010_own", category: CardCategory.Character);
            var card = XqLcFixRig.OnField(game, tmpl, 1, area);

            game.CardManager.ResolveDeath(card, CardManager.DeathCause.Destroy);

            Assert.AreEqual(1, card.LastControllerBeforeDeath, "本方卡死亡：死前控制者是 P1");
        }
    }

    /// <summary>
    /// 【2026-11-12·用户实测】领袖裁决的**决策通道**——"P1 场上有领袖 A，P2 用 MOVE 把领袖 B 移进 P1 地区，
    /// P1 却选不到 B" 的那条。
    ///
    /// 规则口径（16.3.10 / 17.5）先钉死：约束是**同一控制者**至多 1 个。本例里 B 被「命令/放置」**夺控给 P1**
    /// （`MoveToArea(card, area, 1)` 会 `TransferOwnership`）⇒ P1 真的有两个领袖 ⇒ 必须问 P1，
    /// 且候选里**必须含刚被移进来的 B**。这与"双方各 1 个共处一地区"（合法、不裁决）是两回事。
    ///
    /// 两件必须同时成立，缺任一条用户都会"选不到"：
    ///  ① **候选**＝该控制者场上全部领袖（含刚移动进来的那张）；
    ///  ② **提问之前先把快照推下去**——本流程由 `MoveToArea` 的进场触点**同步**调起，此刻服务端状态已改、
    ///     快照还没发 ⇒ 客户端只能拿旧投影开窗：那张卡在界面上还挂在原地区/原归属，
    ///     表现就是"窗口要选它，可场上点不到"（用户原话：UI 上无法选择 P2 move 过来那张卡）。
    /// </summary>
    public class LeaderGatewayChoiceTests : TestRunner
    {
        private const string JcDir = "res://Cards/Data/PlayerCards/JC/";

        private static PlayerCardData LoadJc(string uid)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = ResourceLoader.Load<PlayerCardData>(JcDir + uid + ".tres");
            Assert.IsNotNull(tmpl, $"应能加载真实卡模板 {uid}");
            if (tmpl != null) Script.Data.Effects.CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        /// <summary>
        /// 有网关（＝本地联机/联机，玩家有界面）时：夺控放置领袖**必须**下发 `SelectTarget`，
        /// 候选含两支领袖，且**快照通知先于提问**；玩家选谁就牺牲谁（不是兜底替他选）。
        /// </summary>
        public void TestLeader_有网关时必须先同步投影再问且候选含被移动来的B()
        {
            var game = XqLcFixRig.NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var a = XqLcFixRig.OnField(game, LoadJc("JC011_demositinidamofashi"), 1, areas[0]);
            var b = XqLcFixRig.OnField(game, LoadJc("JC023_fanmierdun"), 2, areas[1]);
            Assert.AreEqual(areas[1], b.ZoneDetailId, "前置：B 先落在另一个地区");

            var order = new System.Collections.Generic.List<string>();
            System.Collections.Generic.List<string> offered = null;
            var probe = new ChoiceProbe { Engine = game.EffectEngine };
            game.TurnManager.OnAsyncSettlementCompleted += () => order.Add("push");
            probe.Answer = req =>
            {
                order.Add("ask");
                offered = req.OptionUids;
                // 玩家选择**牺牲 A**（保留刚移过来的 B）——若走了确定性兜底，牺牲的会是 B（最新进场）。
                return new Script.Net.ChoiceResult { SelectedUid = a.UID };
            };
            game.EffectEngine.InputGateway = probe;

            game.ZoneManager.MoveToArea(b, areas[0], 1);   // 「命令」放置：移进 A 所在地区并夺控给 P1

            var rec = probe.Records.Find(r => r.Kind == Script.Net.ChoiceRequest.Kind.SelectTarget);
            Assert.IsNotNull(rec, "夺控后 P1 有两个领袖 ⇒ 必须下发选择请求（不能静默兜底）");
            Assert.IsTrue(rec.Prompt != null && rec.Prompt.Contains("领袖"),
                $"请求文案应说明是领袖裁决（实际：{rec.Prompt}）");

            Assert.IsNotNull(offered, "请求应带候选");
            Assert.IsTrue(offered.Contains(a.UID), "候选应含 A（原有领袖）");
            Assert.IsTrue(offered.Contains(b.UID),
                "候选必须含刚被 MOVE 进来并夺控给 P1 的 B——这正是用户「选不到」的那张");

            int pushAt = order.IndexOf("push");
            int askAt = order.IndexOf("ask");
            Assert.IsTrue(pushAt >= 0, "提问前必须先推一次快照（否则客户端按旧投影开窗，场上点不到那张卡）");
            Assert.IsTrue(pushAt < askAt, $"快照通知必须早于提问（实际顺序：{string.Join("→", order)}）");

            Assert.AreEqual(CardZone.Graveyard, a.CurrentZone, "玩家选了 A ⇒ 牺牲 A");
            Assert.AreEqual(CardZone.AreaZone, b.CurrentZone, "B 应被保留（走兜底会反过来牺牲 B）");
        }

        /// <summary>
        /// 反例（防"过度修复"）：**没夺控**的跨地区移动不产生超限——
        /// 双方各 1 个领袖共处同一地区是**合法**的，不得下发任何裁决请求。
        /// </summary>
        public void TestLeader_未夺控仅同地区_不得发裁决请求()
        {
            var game = XqLcFixRig.NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var a = XqLcFixRig.OnField(game, LoadJc("JC011_demositinidamofashi"), 1, areas[0]);
            var b = XqLcFixRig.OnField(game, LoadJc("JC023_fanmierdun"), 2, areas[1]);

            var probe = new ChoiceProbe { Engine = game.EffectEngine };
            game.EffectEngine.InputGateway = probe;

            game.ZoneManager.MoveToArea(b, areas[0], 2);   // 只移动、归属仍是 P2

            Assert.AreEqual(2, b.ControllerId, "前置：B 仍属 P2");
            Assert.IsNull(probe.Records.Find(r => r.Kind == Script.Net.ChoiceRequest.Kind.SelectTarget),
                "双方各 1 个领袖共处一地区是合法的（16.3.10 按控制者计）⇒ 不得弹牺牲窗");
            Assert.AreEqual(CardZone.AreaZone, a.CurrentZone, "A 不应被牺牲");
            Assert.AreEqual(CardZone.AreaZone, b.CurrentZone, "B 不应被牺牲");
        }
    }
}
