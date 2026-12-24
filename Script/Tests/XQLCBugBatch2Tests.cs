using System.Collections.Generic;
using Godot;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;
using static Script.Tests.XqLcFixRig;

namespace Script.Tests
{
    /// <summary>
    /// 【2026-11-11·XQLC 批 2】用户实测四条缺陷的回归守门。
    ///
    ///  · **XQ004**「堆叠中有卡但打出卡依然判定无合法目标」——候选池漏了堆叠区
    ///    （`LegalityProjection` / `TurnManager.GetLegalPlayTargetUids` / `ArenaOl` 兜底三条路径）。
    ///  · **LC028**「不能被响应」＝**堆叠里还有未结算条目时，不许再把卡打出加入堆叠**，
    ///    但**激活/触发效果不受限**（用户 2026-11-11 裁定）。
    ///  · **XQ029**「然后**你可以**把墓地角色置牌库底」——可选目标槽，无候选时不该拖死前半条。
    ///  · **领袖跨方放置**：P2 的领袖被「命令」放进 P1 地区后，P1 必须能选它作牺牲目标。
    ///
    /// 反向验证纪律：每条用例在修复撤掉后都必须变红（见各套件注释里的"反验证"）。
    /// </summary>
    public class XQ004StackTargetTests : TestRunner
    {
        private static CardInstance InHand(GameInitializer game, PlayerCardData tpl, int pid)
        {
            var c = game.CardManager.CreateCardInstance(tpl, pid);
            game.ZoneManager.MoveToHand(c, pid);
            return c;
        }

        /// <summary>给某玩家若干未横置资产（凑够费用；本作费用均为无色）。</summary>
        private static void GiveMana(GameInitializer game, int playerId, int n)
        {
            for (int i = 0; i < n; i++)
            {
                var tpl = new PlayerCardData
                {
                    UID = $"TS_xq004_mana_{playerId}_{i}", CardName = "探针资产", Cost = 0,
                    CategoryFlag = CardCategory.Attachment, Defense = -1,
                };
                tpl._effectsInjected = true;
                var asset = game.CardManager.CreateCardInstance(tpl, playerId);
                game.ZoneManager.MoveToAsset(asset, playerId);
            }
        }

        /// <summary>
        /// 给玩家一张**同时提供颜色与领域忠诚**的资产（XQ004 印刷：Colors=[1] / MagicDomains=[2]）。
        /// 忠诚只从资产区的卡统计，不看秘社，故用资产卡承载。
        /// </summary>
        private static void GiveLoyalty(GameInitializer game, int playerId, CardColor color, MagicDomain domain)
        {
            var tpl = new PlayerCardData
            {
                UID = $"TS_xq004_loy_{playerId}", CardName = "探针忠诚资产", Cost = 0,
                CategoryFlag = CardCategory.Attachment, Defense = -1,
            };
            tpl.Colors.Add(color);
            tpl.MagicDomains.Add(domain);
            tpl._effectsInjected = true;
            var asset = game.CardManager.CreateCardInstance(tpl, playerId);
            game.ZoneManager.MoveToAsset(asset, playerId);
        }

        /// <summary>
        /// 造"堆叠里已经有一张 P2 打出的卡"的最小棋盘。
        /// 🔴 只 `MoveToStack` **不够**：`ZoneManager._stack` 只是区域标记，而
        /// `TerminateStackPlay` 认的是 `StackManager` 里的**卡片型条目**（`StackEntry.IsCard`）——
        /// 少了条目，"堆叠里有卡"就只是假象（首版用例就栽在这里：结算日志 `剩0`）。
        /// </summary>
        internal static (GameInitializer game, CardInstance spell, CardInstance stacked) Rig()
        {
            var game = NewGame();
            var spell = InHand(game, Load("XQ004_mochuxianshi"), 1);
            return (game, spell, PushStackCard(game, 2));
        }

        internal static CardInstance PushStackCard(GameInitializer game, int seat)
        {
            var tmpl = Probe($"T_xq004_stacked_{seat}", category: CardCategory.Sorcery, cost: 1);
            var card = game.CardManager.CreateCardInstance(tmpl, seat);
            game.ZoneManager.MoveToStack(card, seat);
            game.StackManager.Push(new StackEntry(seat, card) { Kind = ResolveKind.EventToGraveyard, ControllerId = seat });
            return card;
        }

        /// <summary>
        /// 服务端**合法性投影**（客户端就靠它判能否打出）必须把堆叠卡算进 XQ004 的候选。
        /// 反验证：从合法性投影的候选池中移除堆叠卡后，本用例失败。
        /// </summary>
        [Scenario("SCN-XQ004-ADMISSION-61CCF87C83")]
        public void TestXQ004_投影含堆叠卡()
        {
            var (game, spell, stacked) = Rig();
            var view = LegalityProjection.Build(game.CardManager, game.PlayerManager, game.TurnManager,
                game.ZoneManager, viewerPlayerId: 1);
            Assert.IsNotNull(view, "应能生成 P1 的合法性投影");
            var entry = view.PlayTargets.Find(x => x != null && x.SourceUid == spell.UID);
            Assert.IsNotNull(entry, "投影里应有 XQ004 的目标条目");
            Assert.IsTrue(entry.TargetUids.Contains(stacked.UID),
                "堆叠里明明有卡，投影的合法目标却为空 ⇒ 客户端会判『无合法目标』（用户实测的 BUG）");
        }

        /// <summary>
        /// 免费打出通道（`GetLegalPlayTargetUids`，JC119 等复用）同样必须含堆叠卡。
        /// 反验证：删掉 `TurnManager` 里新增的 Stack 行 ⇒ 本用例红。
        /// </summary>
        [Scenario("SCN-XQ004-ADMISSION-1D036B4941")]
        public void TestXQ004_免费打出候选含堆叠卡()
        {
            var (game, spell, stacked) = Rig();
            var uids = game.TurnManager.GetLegalPlayTargetUids(spell);
            Assert.IsTrue(uids.Contains(stacked.UID),
                $"`GetLegalPlayTargetUids` 必须含堆叠卡 {stacked.UID}，实际：[{string.Join(",", uids)}]");
        }

        /// <summary>
        /// 端到端：真的把 XQ004 打出去、指定堆叠里那张卡为目标 ⇒ 堆叠条目带目标，
        /// 结算后被终止的卡进**其拥有者**墓地（不是打出者墓地）。
        /// </summary>
        [Scenario("SCN-XQ004-ADMISSION-7166649B69")]
        public void TestXQ004_真实打出终止堆叠卡()
        {
            var (game, spell, stacked) = Rig();
            GiveMana(game, 1, 10);
            // XQ004 印刷 Colors=[1] / MagicDomains=[2]：忠诚必须满足，否则卡在"忠诚不足"就被拒，
            // 测不到"取目标"这一步（那才是本用例要守的门）。
            GiveLoyalty(game, 1, (CardColor)1, (MagicDomain)2);
            game.TurnManager.PriorityPlayerId = 1;
            bool ok = game.TurnManager.PlayCard(1, spell.UID, null, stacked.UID,
                null, -1, null, null, freePlay: true, asIfQuick: true);
            Assert.IsTrue(ok, "堆叠里有卡时 XQ004 必须能打出（这正是用户报的『判无合法目标』）");
            // 结算：双方各让过，直到堆叠清空
            for (int i = 0; i < 20 && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);

            Assert.AreEqual(CardZone.Graveyard, stacked.CurrentZone,
                "被终止的卡应置于**其拥有者**（P2）的墓地");
            Assert.AreEqual(2, stacked.OwnerId, "归属不变：仍属 P2");
            Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone, "XQ004 结算后自身进墓");
        }

        public void TestXQ004_雷鸟在堆叠可被终止且进场后才有屏障()
        {
            var game = NewGame();
            var spell = InHand(game, Load("XQ004_mochuxianshi"), 1);
            var bird = InHand(game, JzWmFixture.Load("JZ", "JZ047_leiniao"), 2);
            GiveMana(game, 1, 10);
            GiveLoyalty(game, 1, (CardColor)1, (MagicDomain)2);
            game.ZoneManager.MoveToStack(bird, 2);
            game.StackManager.Push(new StackEntry(2, bird) { Kind = ResolveKind.PlayToArea, ControllerId = 2 });
            game.TurnManager.PriorityPlayerId = 1;
            var view = LegalityProjection.Build(game.CardManager, game.PlayerManager, game.TurnManager, game.ZoneManager, 1);
            Assert.IsTrue(view.PlayTargets.Find(x => x.SourceUid == spell.UID)?.TargetUids.Contains(bird.UID) == true,
                "抹除现实的投影应包含堆叠中的雷鸟");
            Assert.IsTrue(game.TurnManager.GetLegalPlayTargetUids(spell).Contains(bird.UID));
            Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID, null, bird.UID,
                null, -1, null, null, freePlay: true, asIfQuick: true));
            game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
            game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
            Assert.AreEqual(CardZone.Graveyard, bird.CurrentZone, "结算复检不能被雷鸟的固有屏障拦截");
            Assert.IsFalse(TargetValidity.IsBarrierBlocking(bird, 1));
            game.ZoneManager.MoveToArea(bird, game.AreaManager.GetOrderedAreaUids()[0], 2);
            Assert.IsTrue(TargetValidity.IsBarrierBlocking(bird, 1));
            Assert.IsFalse(TargetValidity.IsBarrierBlocking(bird, 2));
        }
    }
}

namespace Script.Tests
{
    /// <summary>
    /// 【LC028·用户 2026-11-11 裁定】「不能被响应」＝
    /// **堆叠里还有一张声明该条的卡没结算前，任何人不得再把卡打出加入堆叠；但激活/触发效果照常可以**。
    ///
    /// 反验证：
    ///   · 删掉 `TurnManager.PlayCard` 的 3.8 门禁 ⇒ `TestLC028_锁住新卡打出` 红；
    ///   · 把判据放宽成"堆叠非空就锁" ⇒ `TestLC028_普通卡不锁` 红；
    ///   · 把门禁写在 `ActivateAbility` 里 ⇒ `TestLC028_激活效果不受限` 红。
    /// </summary>
    public class LC028CannotBeRespondedTests : TestRunner
    {
        private static CardInstance InHand(GameInitializer game, PlayerCardData tpl, int pid)
        {
            var c = game.CardManager.CreateCardInstance(tpl, pid);
            game.ZoneManager.MoveToHand(c, pid);
            return c;
        }

        private static void GiveAssets(GameInitializer game, int pid, int n, CardColor? color = null,
            MagicDomain? domain = null, string tag = "mana")
        {
            for (int i = 0; i < n; i++)
            {
                var tpl = new PlayerCardData
                {
                    UID = $"TS_lc028_{tag}_{pid}_{i}", CardName = "探针资产", Cost = 0,
                    CategoryFlag = CardCategory.Attachment, Defense = -1,
                };
                if (color.HasValue) tpl.Colors.Add(color.Value);
                if (domain.HasValue) tpl.MagicDomains.Add(domain.Value);
                tpl._effectsInjected = true;
                var asset = game.CardManager.CreateCardInstance(tpl, pid);
                game.ZoneManager.MoveToAsset(asset, pid);
            }
        }

        private static string Read(string resRelative)
        {
            using var f = FileAccess.Open(resRelative, FileAccess.ModeFlags.Read);
            return f == null ? "" : f.GetAsText();
        }

        /// <summary>剔除**整行注释**（`Contains` 会命中被注释掉的代码，造成"改坏了还全绿"的假绿）。</summary>
        private static string StripCommentLines(string src)
        {
            var sb = new System.Text.StringBuilder(src.Length);
            foreach (var line in src.Split('\n'))
            {
                if (line.TrimStart().StartsWith("//", System.StringComparison.Ordinal)) continue;
                sb.Append(line).Append('\n');
            }
            return sb.ToString();
        }

        /// <summary>加载 LC 目录的真实卡模板（共享夹具 `Load` 固定走 XQ 目录，这里单独给 LC 用）。</summary>
        private static PlayerCardData LoadLc(string uid)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = ResourceLoader.Load<PlayerCardData>("res://Cards/Data/PlayerCards/LC/" + uid + ".tres");
            Assert.IsNotNull(tmpl, $"应能加载真实卡模板 {uid}（LC 目录）");
            if (tmpl != null) CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        /// <summary>把一张卡按"正常打出、等待结算"的样子放进堆叠（区域 + StackManager 条目）。</summary>
        private static void PushAsPlayed(GameInitializer game, CardInstance card, int pid)
        {
            game.ZoneManager.MoveToStack(card, pid);
            var entry = new StackEntry(pid, card) { Kind = ResolveKind.EventToGraveyard, ControllerId = pid };
            game.StackManager.Push(entry);
        }

        /// <summary>P2 手上放一张"快速行动"事务卡（XQ004）并给足忠诚/费用；返回该卡。</summary>
        private static CardInstance GiveQuickSpell(GameInitializer game, int pid)
        {
            var spell = InHand(game, Load("XQ004_mochuxianshi"), pid);
            GiveAssets(game, pid, 8);                                    // 费用（XQ004 印刷 4 费）
            GiveAssets(game, pid, 1, (CardColor)1, (MagicDomain)2, "loy"); // 忠诚（Colors=[1] / Domains=[2]）
            game.TurnManager.PriorityPlayerId = pid;
            return spell;
        }

        /// <summary>
        /// 锁生效：堆叠里有一张 `PlayTiming.NonResponsive` 的卡（LC028）尚未结算 ⇒
        /// 另一名玩家**不得**把快速行动事务卡打出加入堆叠。
        /// </summary>
        public void TestLC028_锁住新卡打出()
        {
            var game = NewGame();
            var lc028 = game.CardManager.CreateCardInstance(LoadLc("LC028_xingxun"), 1);
            PushAsPlayed(game, lc028, 1);
            Assert.IsTrue(game.TurnManager.IsStackLockedByNonResponsivePlay(),
                "堆叠里有『不能被响应』的卡 ⇒ 锁应为真");

            var spell = GiveQuickSpell(game, 2);
            bool played = game.TurnManager.PlayCard(2, spell.UID, null, null);
            Assert.IsFalse(played, "堆叠里的刑讯还没结算 ⇒ 任何新卡都不得加入堆叠（用户裁定的语义）");
            Assert.AreEqual(CardZone.Hand, spell.CurrentZone, "被拒的卡必须留在手牌（不得扣费/入栈）");
        }

        /// <summary>
        /// 对照：堆叠里是**普通**卡（没有 `NonResponsive`）时不锁——否则"不能被响应"会被做成"堆叠非空即锁"，
        /// 把正常的响应玩法全禁掉。
        /// </summary>
        [Scenario("SCN-LC028-ADMISSION-053F11E57D") ]
        public void TestLC028_普通卡不锁()
        {
            var game = NewGame();
            var normal = game.CardManager.CreateCardInstance(
                Probe("T_lc028_normal", category: CardCategory.Sorcery, cost: 1), 1);
            PushAsPlayed(game, normal, 1);
            Assert.IsFalse(game.TurnManager.IsStackLockedByNonResponsivePlay(),
                "堆叠里只有普通卡 ⇒ 不锁（响应窗口必须照常开放）");

            var spell = GiveQuickSpell(game, 2);
            Assert.IsTrue(game.TurnManager.PlayCard(2, spell.UID, null, null),
                "普通卡在堆叠里时，快速行动事务卡必须能正常响应打出");
        }

        /// <summary>结算完（堆叠清空）后立刻解锁。</summary>
        [Scenario("SCN-LC028-ADMISSION-C64C04D42D") ]
        public void TestLC028_堆叠清空后解锁()
        {
            var game = NewGame();
            var lc028 = game.CardManager.CreateCardInstance(LoadLc("LC028_xingxun"), 1);
            PushAsPlayed(game, lc028, 1);
            Assert.IsTrue(game.TurnManager.IsStackLockedByNonResponsivePlay(), "前置：锁已生效");

            game.StackManager.RemoveWhere(e => e != null && e.SourceCard == lc028);
            Assert.IsFalse(game.TurnManager.IsStackLockedByNonResponsivePlay(),
                "刑讯结算/离栈后必须解锁");

            var spell = GiveQuickSpell(game, 2);
            Assert.IsTrue(game.TurnManager.PlayCard(2, spell.UID, null, null),
                "解锁后快速行动事务卡应能正常打出");
        }

        /// <summary>
        /// 【用户 2026-11-11 澄清】「不能被响应」**也拦激活（行动）效果**——只有**触发**效果不拦。
        /// 锁生效时，场上角色的激活能力必须不可发动，且原因直指"不能被响应"。
        /// 反验证：删掉 `ActivateEligibility.CheckActivateCore` 里那条门禁 ⇒ 本用例红。
        /// </summary>
        public void TestLC028_激活效果也被拦()
        {
            var game = NewGame();
            var lc028 = game.CardManager.CreateCardInstance(LoadLc("LC028_xingxun"), 1);
            PushAsPlayed(game, lc028, 1);
            Assert.IsTrue(game.TurnManager.IsStackLockedByNonResponsivePlay(), "前置：锁已生效");

            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var tmpl = new PlayerCardData
            {
                UID = "TS_lc028_ability", CardName = "激活探针",
                CategoryFlag = CardCategory.Character, Defense = 2,
            };
            tmpl.SubCategories.Add("人类");
            tmpl.EffectDataList.Add(new EffectData
            {
                EffectId = "TS_lc028_ability_1",
                Timing = EffectTiming.CharacterActivated,
                ActivateWindow = "快速行动",
                Cost = 0,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
            });
            tmpl._effectsInjected = true;
            var card = OnField(game, tmpl, 2, area);
            GiveAssets(game, 2, 4);
            game.TurnManager.PriorityPlayerId = 2;

            bool ok = ActivateEligibility.CheckActivateEffect(card, card.PlayerTemplate.EffectDataList[0],
                game.TurnManager, game.PlayerManager, game.CardManager, out string reason);
            Assert.IsFalse(ok, "锁生效时激活（行动）效果必须被拦（用户：『也拦激活效果』）");
            Assert.IsTrue((reason ?? "").Contains("不能被响应", System.StringComparison.Ordinal),
                $"拒绝原因应指向『不能被响应』，实际：{reason}");

            // 权威入口同样要拦（防止绕过 CheckActivateEffect 直接调引擎）
            bool engineOk = game.EffectEngine.ActivateAbility(card, card.PlayerTemplate.EffectDataList[0], null);
            Assert.IsFalse(engineOk, "`EffectEngine.ActivateAbility` 是权威入口，也必须拒绝");
        }

        /// <summary>
        /// **只有触发效果不拦**：锁的消费点必须止于"打出/激活"两条通道，
        /// **不得**出现在触发收集链路（`TriggerRegistry` / `TriggerEmitPoints` / `RunTriggerPhase`）。
        /// 这条是源码契约——否则将来有人在触发路径里顺手加一句锁，就把"触发照常"改坏了。
        /// </summary>
        public void TestLC028_触发通道不消费锁()
        {
            foreach (var f in new[]
                     {
                         "res://Script/Manager/TriggerRegistry.cs",
                         "res://Script/Manager/TriggerEmitPoints.cs",
                     })
            {
                string src = StripCommentLines(Read(f));
                Assert.IsFalse(src.Contains("IsStackLockedByNonResponsivePlay", System.StringComparison.Ordinal),
                    $"{f}：触发链路不得消费『不能被响应』锁（用户口径：只有触发效果不拦）");
            }
            // 反向：打出与激活两处必须消费（否则整条规则落空）
            Assert.IsTrue(StripCommentLines(Read("res://Script/Manager/TurnManager.cs"))
                    .Contains("IsStackLockedByNonResponsivePlay", System.StringComparison.Ordinal),
                "TurnManager 必须在打出入口判这条锁");
            Assert.IsTrue(StripCommentLines(Read("res://Script/Manager/ActivateEligibility.cs"))
                    .Contains("IsStackLockedByNonResponsivePlay", System.StringComparison.Ordinal),
                "ActivateEligibility 必须在激活入口判这条锁");
        }

        /// <summary>
        /// 端到端：**真的把 LC028 打出来**，堆叠里就出现了"不能被响应"的卡 ⇒ 锁生效。
        /// 这条同时也是"LC028 确实带 NonResponsive 声明"的数据守门。
        /// </summary>
        [Scenario("SCN-LC028-ADMISSION-41FD13D1EE") ]
        public void TestLC028_真实打出后锁生效()
        {
            var game = NewGame();
            var lc028 = InHand(game, LoadLc("LC028_xingxun"), 1);
            GiveAssets(game, 1, 4);
            GiveAssets(game, 1, 1, (CardColor)0, null, "loy0");   // LC028 印刷 Colors=[0] / 无领域需求
            AdvanceToMyActionStep(game);
            game.TurnManager.PriorityPlayerId = 1;

            bool played = game.TurnManager.PlayCard(1, lc028.UID, null, null);
            Assert.IsTrue(played, "刑讯应能打出（2 费 + 忠诚已备）");
            Assert.IsTrue(game.TurnManager.IsStackLockedByNonResponsivePlay(),
                "刑讯入栈后必须锁住后续打出（卡文『不能被响应』）");
        }
    }
}

namespace Script.Tests
{
    /// <summary>
    /// 【XQ029·2026-11-11】「快速行动1：获得黑眼与声望直到回合结束，**然后你可以**将任一玩家墓地中的目标角色
    /// 置于其拥有者的牌库底」——「你可以」意味着**目标可选**：墓地没有角色牌时，能力仍必须能发动
    /// （只结算前半段），而不是整条被判"无合法目标"。
    ///
    /// 反验证：把 `XQ029` 的 `Target.Optional` 去掉 ⇒ `TestXQ029_空墓地仍可发动` 与
    /// `TestXQ029_空墓地发动成功` 同时变红（修复前就是这个状态）。
    /// </summary>
    public class XQ029OptionalTargetTests : TestRunner
    {
        private static void GiveMana(GameInitializer game, int pid, int n)
        {
            for (int i = 0; i < n; i++)
            {
                var tpl = new PlayerCardData
                {
                    UID = $"TS_xq029_mana_{pid}_{i}", CardName = "探针资产", Cost = 0,
                    CategoryFlag = CardCategory.Attachment, Defense = -1,
                };
                tpl._effectsInjected = true;
                var asset = game.CardManager.CreateCardInstance(tpl, pid);
                game.ZoneManager.MoveToAsset(asset, pid);
            }
        }

        private static (GameInitializer game, CardInstance card, EffectData eff) Rig()
        {
            var game = NewGame();
            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var card = OnField(game, Load("XQ029_atakelaanhunshi"), 1, area);
            GiveMana(game, 1, 3);
            game.TurnManager.PriorityPlayerId = 1;
            var eff = card.PlayerTemplate.EffectDataList[0];
            return (game, card, eff);
        }

        /// <summary>墓地**没有**角色牌时，能力仍必须可发动（修复前被判"没有合法的卡目标"）。</summary>
        [Scenario("SCN-XQ029-ADMISSION-097BD6B1E8")]
        public void TestXQ029_空墓地仍可发动()
        {
            var (game, card, eff) = Rig();
            Assert.AreEqual(0, game.ZoneManager.GetZoneCards(CardZone.Graveyard, 1).Count
                             + game.ZoneManager.GetZoneCards(CardZone.Graveyard, 2).Count,
                "前置：双方墓地都是空的");
            bool ok = ActivateEligibility.CheckActivateEffect(card, eff, game.TurnManager, game.PlayerManager,
                game.CardManager, out string reason);
            Assert.IsTrue(ok, $"卡文『然后**你可以**…』⇒ 空墓地不得阻止发动（实际原因：{reason}）");
        }

        /// <summary>空墓地真的发动一次：不崩、照常入堆叠、结算后墓地仍空（目标段被跳过）。</summary>
        [Scenario("SCN-XQ029-ADMISSION-1E17B41C3B")]
        public void TestXQ029_空墓地发动成功()
        {
            var (game, card, eff) = Rig();
            bool ok = game.EffectEngine.ActivateAbility(card, eff, null);
            Assert.IsTrue(ok, "可选目标为空时也要能发动");
            Drain(game);
            Assert.AreEqual(0, game.ZoneManager.GetZoneCards(CardZone.Graveyard, 1).Count
                             + game.ZoneManager.GetZoneCards(CardZone.Graveyard, 2).Count,
                "目标为空 ⇒ 目标段整段跳过，墓地不得出现新牌");
        }

        /// <summary>
        /// 回归：墓地**有**角色牌时行为不变——候选池仍能取到它（"可选"不等于"不问"）。
        /// </summary>
        [Scenario("SCN-XQ029-ADMISSION-4355C8B5AF")]
        public void TestXQ029_有角色时仍能选目标()
        {
            var (game, card, eff) = Rig();
            var dead = game.CardManager.CreateCardInstance(
                Probe("TS_xq029_dead", category: CardCategory.Character, cost: 1, defense: 1), 2);
            game.ZoneManager.MoveToGraveyard(dead, 2);

            Assert.IsTrue(ActivateEligibility.HasLegalTarget(card, eff, game.CardManager, game.PlayerManager),
                "墓地里有角色牌 ⇒ 必须有合法目标（否则『你可以…』会退化成永远不问）");
            var uids = TargetZonePool.CollectUids(eff.Target, card.ControllerId, game.ZoneManager,
                game.PlayerManager, card.ZoneDetailId);
            Assert.IsTrue(uids.Contains(dead.UID), "候选应含墓地里的那张角色牌");
        }
    }
}

namespace Script.Tests
{
    /// <summary>
    /// 【领袖·2026-11-11】用户实测：P1 场上已有领袖 A，P2 的领袖 B 被「命令」类效果放进 P1 的地区后，
    /// P1 被要求选一个领袖牺牲，但**候选里没有 B**（只能牺牲自己的 A）。
    ///
    /// 规则书 16.3.10 / 17.5：约束是"**同一控制者**场上至多 1 个领袖"，
    /// 超限时由**该控制者**从"其场上全部领袖"里选一个（**含刚进场的那个**）牺牲。
    /// 因此 B 一旦进入 P1 且归属 P1，就必须出现在 P1 的候选里。
    /// </summary>
    public class LeaderCrossSideSacrificeTests : TestRunner
    {
        private const string JcDir = "res://Cards/Data/PlayerCards/JC/";

        private static PlayerCardData LoadJc(string uid)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = ResourceLoader.Load<PlayerCardData>(JcDir + uid + ".tres");
            Assert.IsNotNull(tmpl, $"应能加载真实卡模板 {uid}");
            if (tmpl != null) CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        /// <summary>造一张"领袖 A"（真实卡 JC011 德莫斯蒂尼，领袖 + 秘社向，费用低）。</summary>
        private static CardInstance PutLeader(GameInitializer game, string uid, int pid, string area)
            => OnField(game, LoadJc(uid), pid, area);

        /// <summary>
        /// 核心判据：**候选池**（`LeadersOnField`）必须按"控制者"收集，
        /// 且刚被夺控/放置进来的那张也必须在内——这正是"选不到 B"的直接原因所在。
        /// </summary>
        public void TestLeader_夺控后敌方领袖进入本方候选()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var a = PutLeader(game, "JC011_demositinidamofashi", 1, areas[0]);
            var b = PutLeader(game, "JC023_fanmierdun", 2, areas[1]);

            Assert.IsTrue(LeaderRule.IsLeader(a), "A 应被识别为领袖");
            Assert.IsTrue(LeaderRule.IsLeader(b), "B 应被识别为领袖（卡面固有声明）");

            // 模拟"夺控"：直接把归属改成 P1。**不走 `MoveToArea`**——那会立刻触发唯一性收敛
            // （B 被牺牲），就看不到候选了；本用例只验证"收集口径"。
            b.ControllerId = 1;

            var leaders = LeaderRule.LeadersOnField(game.CardManager, 1);
            Assert.IsTrue(leaders.Contains(b),
                $"B 已是 P1 控制的场上领袖，必须出现在 P1 的领袖候选里（实际：{Describe(leaders)}）");
            Assert.IsTrue(leaders.Contains(a), "A 也应在候选里（修复不得把原来能选的弄丢）");
        }

        /// <summary>
        /// 端到端：超限后**应当牺牲刚进来的 B**（兜底优先牺牲"最新进场的那个"），且 A 必须留在场上。
        ///
        /// ⚠ 本用例**故意不显式调用** `LeaderRule.EnforceOnEntry`——它要证明的是"夺控换边后
        /// `MoveToArea` 自己会把规则钩子叫起来"。`TransferOwnership` 把 B 的控制者改成 P1 之后，
        /// `fromZone == AreaZone` 的旧实现整段跳过钩子 ⇒ P1 悄悄持有两个领袖、永远等不到牺牲窗口。
        /// 撤掉 `ZoneManager.MoveToArea` 的夺控补偿分支，本用例立即变红（B 仍在场）。
        /// </summary>
        public void TestLeader_超限时牺牲刚进场的那个()
        {
            var game = NewGame();
            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var a = PutLeader(game, "JC011_demositinidamofashi", 1, area);
            var b = PutLeader(game, "JC023_fanmierdun", 2, area);

            game.ZoneManager.MoveToArea(b, area, 1);   // 夺控给 P1 ⇒ P1 有 A、B 两个领袖

            var left = LeaderRule.LeadersOnField(game.CardManager, 1);
            Assert.AreEqual(1, left.Count,
                $"夺控后必须立刻收敛到 1 个领袖（实际：{Describe(left)}）——规则性结算，不入堆叠");
            Assert.AreEqual(CardZone.Graveyard, b.CurrentZone,
                $"应当牺牲刚夺控进来的 B（实际留下的是：{Describe(left)}）");
            Assert.AreEqual(CardZone.AreaZone, a.CurrentZone, "A 是原有领袖，不应被牺牲");
        }

        /// <summary>
        /// 【规则书 16.3.10 口径锁】唯一性只按**控制者**计：P2 的领袖 B 被放进 P1 的地区、
        /// 但归属仍是 P2 ⇒ 双方各 1 个领袖，**合法**，不得裁决。A、B 都是各 Controler 的唯一领袖。
        ///
        /// 这条用例专门防止"同地区只能有一个领袖"这类错读混进来：那样会让正常对局里
        /// 双方领袖一碰面就死一个。用户报的"选不到 B"是**夺控后候选池漏卡**，不是同地区冲突。
        /// </summary>
        public void TestLeader_未夺控仅同地区不裁决()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var area0 = areas[0];
            var area1 = areas[1];

            var a = PutLeader(game, "JC011_demositinidamofashi", 1, area0);
            var b = PutLeader(game, "JC023_fanmierdun", 2, area1);
            Assert.AreEqual(area1, b.ZoneDetailId, "前置：B 先落在另一个地区（未被落点重定向改掉）");

            // "命令"效果：把 B 放进 A 所在地区，**归属不变**（仍是 P2）
            game.ZoneManager.MoveToArea(b, area0, 2);

            Assert.AreEqual(2, b.ControllerId, "B 仍属 P2（未被夺控）");
            Assert.AreEqual(CardZone.AreaZone, a.CurrentZone, "P1 自己的唯一领袖必须留在场上");
            Assert.AreEqual(CardZone.AreaZone, b.CurrentZone,
                "P2 也只有 1 个领袖 ⇒ 同地区并存合法，不能牺牲任何一方（规则书 16.3.10）");
            Assert.AreEqual(1, LeaderRule.LeadersOnField(game.CardManager, 1).Count, "P1 场上领袖数=1");
            Assert.AreEqual(1, LeaderRule.LeadersOnField(game.CardManager, 2).Count, "P2 场上领袖数=1");
        }

        private static string Describe(List<CardInstance> list)
        {
            var parts = new List<string>();
            foreach (var c in list) parts.Add(c?.PlayerTemplate?.CardName ?? c?.UID ?? "?");
            return string.Join("、", parts);
        }
    }
}
