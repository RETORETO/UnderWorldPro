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
    /// 【S09】查看授权与可见结果链（`VISIBILITY.AUTHORIZATION`）。
    ///
    /// <para>本批修的差异（J08）：**JC057 被 JC101「印刷文本框视作空白」后仍然授权**。
    /// 根因是 `ApplyTextBlank` 只 `UnregisterPersistent`（停掉持续效果），`EffectiveEffects` 本身不变；
    /// 而两条授权规则都是"静态纯函数、只扫 `EffectiveEffects`"（这是**刻意**的：不持 `EffectEngine`
    /// 实例 ⇒ 单机／客户端／服务端同解），于是文本失活对它们完全不可见。</para>
    ///
    /// <para>修法：把"文本失活"作为**派生状态**放到 `CardInstance.TextBlanked`，与
    /// `EffectEngine._textBlankedCards` 在**同两个位置**变化（`ApplyTextBlank` 写 true、
    /// `ReapplySuppressions` 重算时写 false）；两条规则在读印刷规则那一层各加一道门。
    /// `IsTextBlank` 的判定条件**未改**（引擎内部仍以集合为准）。</para>
    ///
    /// <para>场景映射：`SCN-CONTRACT-VISIBILITY-REVOKE`（撤权）／`SCN-CONTRACT-VISIBILITY-ONLY-OWNER`
    /// （只授权本人）／`SCN-CONTRACT-VISIBILITY-DECK-TOP`（牌库顶只给授权者、不泄漏全序）。</para>
    /// </summary>
    public class RuleManagementVisibilityTests : TestRunner
    {
        private const string JcDir = "res://Cards/Data/PlayerCards/JC/";
        private const string LcDir = "res://Cards/Data/PlayerCards/LC/";

        private static GameInitializer NewGame(int areas = 2)
        {
            var game = new GameInitializer { DebugSeed = 20261114 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            return game;
        }

        private static PlayerCardData Load(string dir, string file)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = ResourceLoader.Load<PlayerCardData>(dir + file + ".tres");
            Assert.IsNotNull(tmpl, "应能加载模板：" + file);
            CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static string Area(GameInitializer game, int index = 0)
            => game.AreaManager.GetOrderedAreaUids()[index];

        private static PlayerCardData Probe(string uid, CardCategory cat = CardCategory.Character)
        {
            var t = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = 0,
                CategoryFlag = cat, Defense = cat == CardCategory.Character ? 5 : -1,
            };
            t._effectsInjected = true;
            return t;
        }

        private static CardInstance OnField(GameInitializer game, PlayerCardData tpl, int pid, string area)
        {
            var c = game.CardManager.CreateCardInstance(tpl, pid);
            game.ZoneManager.MoveToArea(c, area, pid);
            return c;
        }

        /// <summary>某玩家在某地区的一张暗藏者（背面朝上）。</summary>
        private static CardInstance CovertOnField(GameInitializer game, int owner, string area, string uid)
        {
            var c = game.CardManager.CreateCardInstance(Probe(uid), owner);
            game.ZoneManager.MoveToArea(c, area, owner);
            c.SetCovert(true);
            return c;
        }

        /// <summary>把附属结附到宿主（与生产 `AttachAndRegister` 同源的字段设置，见 P3TextBlankTests）。</summary>
        private static void Attach(GameInitializer game, CardInstance host, CardInstance attachment)
        {
            attachment.IsAttached = true;
            attachment.AttachedTo = host;
            host.AttachedCards.Add(attachment);
            game.ZoneManager.MoveToAttachedZone(attachment, host.ZoneDetailId ?? Area(game), attachment.ControllerId);
            EffectEngine.Instance.RegisterPersistent(attachment);
        }

        /// <summary>JC101 直视深渊：让宿主"印刷文本框视作空白"（＝失去效果）。</summary>
        private static CardInstance BlankTextOf(GameInitializer game, CardInstance host)
        {
            var curse = game.CardManager.CreateCardInstance(Load(JcDir, "JC101_zhishishenyuan"), 1);
            game.ZoneManager.MoveToArea(curse, host.ZoneDetailId ?? Area(game), 1);
            Attach(game, host, curse);
            return curse;
        }

        // ==================== ① JC057：授权前后与横置的实时生效 ====================

        /// <summary>
        /// `SCN-CONTRACT-VISIBILITY-ONLY-OWNER`：授权**前**看不到对手暗藏者；JC057 未横置且同地区时
        /// 才看得到；横置立即撤权、重置即恢复（"只要未横置"是实时条件，不是一次性开关）。
        /// </summary>
        public void TestVisibility_JC057_授权前后与横置实时生效()
        {
            var game = NewGame();
            string area = Area(game);
            var cm = game.CardManager;
            var covert = CovertOnField(game, 2, area, "T_s09_covert_a");

            Assert.IsFalse(CovertInspectRule.CanViewerSeeCardFace(covert, 1, cm),
                "授权前：对手暗藏者不可看");

            var watcher = OnField(game, Load(JcDir, "JC057_jiankongyuan"), 1, area);
            Assert.IsTrue(CovertInspectRule.CanViewerSeeCardFace(covert, 1, cm),
                "JC057 未横置且同地区 ⇒ 可看");

            watcher.SetTapped(true);
            Assert.IsFalse(CovertInspectRule.CanViewerSeeCardFace(covert, 1, cm),
                "横置 ⇒ 立即撤权（卡文『只要未横置』）");

            watcher.SetTapped(false);
            Assert.IsTrue(CovertInspectRule.CanViewerSeeCardFace(covert, 1, cm), "重置 ⇒ 恢复");
        }

        /// <summary>`SCN-CONTRACT-VISIBILITY-ONLY-OWNER`：授权属于来源的控制者，别人不能借光；且只限「本地区」。</summary>
        [Scenario("SCN-CONTRACT-VISIBILITY-ONLY-OWNER")]
        [Scenario("SCN-JC057-2-NO-LEAK")]
        public void TestVisibility_JC057_只授权本人()
        {
            var game = NewGame();
            string area = Area(game, 0);
            var cm = game.CardManager;

            // 玩家2 的监控员（同地区、未横置）不能替玩家1 开权限。
            OnField(game, Load(JcDir, "JC057_jiankongyuan"), 2, area);
            var covert2 = CovertOnField(game, 2, area, "T_s09_covert_b");
            Assert.IsTrue(CovertInspectRule.CanViewerSeeCardFace(covert2, 2, cm),
                "控制者本人：自己的暗藏者本来就可见");
            Assert.IsFalse(CovertInspectRule.CanViewerSeeCardFace(covert2, 1, cm),
                "★授权只给来源的控制者：玩家2 的监控员不给玩家1 开权限");

            // 地区限定：玩家1 的监控员看不到**别的地区**的暗藏者。
            OnField(game, Load(JcDir, "JC057_jiankongyuan"), 1, area);
            var covertFar = CovertOnField(game, 2, Area(game, 1), "T_s09_covert_far");
            Assert.IsFalse(CovertInspectRule.CanViewerSeeCardFace(covertFar, 1, cm),
                "★同卡不同地区 ⇒ 不授权（卡文『本地区』）");
        }

        // ==================== ② 本批修的差异：文本失活 ⇒ 撤权，解除即恢复 ====================

        /// <summary>
        /// `SCN-CONTRACT-VISIBILITY-REVOKE`：JC057 被 JC101 清空文本后**必须**失去"随时检视"授权，
        /// 解除结附后恢复。同时钉住派生状态 `CardInstance.TextBlanked` 与引擎集合**同步**——
        /// 若有人只改一边（例如给 `ApplyTextBlank` 加了别的屏蔽来源却忘了派生），这里会红。
        /// </summary>
        [Scenario("SCN-CONTRACT-VISIBILITY-REVOKE")]
        [Scenario("SCN-JC057-2-TEXT-BLANKED-REVOKED")]
        public void TestVisibility_JC057_文本失活后撤权_解除后恢复()
        {
            var game = NewGame();
            string area = Area(game);
            var cm = game.CardManager;
            var watcher = OnField(game, Load(JcDir, "JC057_jiankongyuan"), 1, area);
            var covert = CovertOnField(game, 2, area, "T_s09_covert_c");

            Assert.IsTrue(CovertInspectRule.CanViewerSeeCardFace(covert, 1, cm), "前置：授权中");
            Assert.IsFalse(watcher.TextBlanked, "前置：未被清空文本");

            var curse = BlankTextOf(game, watcher);
            Assert.IsTrue(EffectEngine.Instance.IsTextBlank(watcher), "前置：引擎判定已失活");
            Assert.IsTrue(watcher.TextBlanked, "派生状态与引擎集合同步（只改一边时这里会红）");
            Assert.IsFalse(CovertInspectRule.CanViewerSeeCardFace(covert, 1, cm),
                "★文本失活 ⇒ 失去『随时检视』授权（修的就是这一条）");

            game.ZoneManager.MoveToHand(curse, 1);   // 解除结附 → 换区触发重判
            Assert.IsFalse(EffectEngine.Instance.IsTextBlank(watcher), "前置：屏蔽已解除");
            Assert.IsFalse(watcher.TextBlanked, "派生状态一并还原");
            Assert.IsTrue(CovertInspectRule.CanViewerSeeCardFace(covert, 1, cm),
                "★解除后授权恢复（撤权没有变成永久）");
        }

        /// <summary>同一道门在 LC001（牌库顶）上也必须生效，且**一路影响到快照投影**。</summary>
        public void TestVisibility_LC001_文本失活后不再下发顶牌()
        {
            var game = NewGame();
            string area = Area(game);
            var sybil = OnField(game, Load(LcDir, "LC001_xibier"), 1, area);

            Assert.IsTrue(DeckTopInspectRule.CanInspectOwnDeckTop(1, game.CardManager), "前置：授权中");
            var full = game.BuildSnapshot();
            Assert.IsTrue(full.DeckTopPeekPlayers.Contains(1), "前置：快照登记了授权");
            Assert.IsNotNull(Script.Net.SnapshotFilter.ForPlayer(full, 1).DeckTopReveal, "前置：下发顶牌");

            var curse = BlankTextOf(game, sybil);
            Assert.IsTrue(sybil.TextBlanked, "前置：文本已失活");
            Assert.IsFalse(DeckTopInspectRule.CanInspectOwnDeckTop(1, game.CardManager),
                "★文本失活 ⇒ 不再授权检视牌库顶");

            var full2 = game.BuildSnapshot();
            Assert.IsFalse(full2.DeckTopPeekPlayers.Contains(1), "★快照不再给该玩家登记授权");
            Assert.IsNull(Script.Net.SnapshotFilter.ForPlayer(full2, 1).DeckTopReveal,
                "★客户端侧也拿不到顶牌（授权是服务端算的，不靠客户端自己猜）");

            game.ZoneManager.MoveToHand(curse, 1);
            Assert.IsTrue(DeckTopInspectRule.CanInspectOwnDeckTop(1, game.CardManager), "解除后恢复");
            Assert.IsNotNull(Script.Net.SnapshotFilter.ForPlayer(game.BuildSnapshot(), 1).DeckTopReveal,
                "恢复后顶牌重新下发");
        }

        // ==================== ③ 可见结果链：只发顶牌、不泄漏全序 ====================

        /// <summary>`SCN-CONTRACT-VISIBILITY-DECK-TOP`：授权者拿到**顶那一张**，对手恒空，牌库桶仍是占位。</summary>
        [Scenario("SCN-CONTRACT-VISIBILITY-DECK-TOP")]
        public void TestVisibility_LC001_只发顶牌不泄漏全序()
        {
            var game = NewGame();
            OnField(game, Load(LcDir, "LC001_xibier"), 1, Area(game));

            var deck1 = game.ZoneManager.GetZoneCards(CardZone.Deck, 1);
            Assert.IsTrue(deck1 != null && deck1.Count > 1, "前置：牌库至少两张（否则『只有顶牌』不可证）");
            string topUid = deck1[0].PlayerTemplate?.UID ?? "";

            var full = game.BuildSnapshot();
            var v1 = Script.Net.SnapshotFilter.ForPlayer(full, 1);
            Assert.IsNotNull(v1.DeckTopReveal, "授权者拿到顶牌");
            Assert.AreEqual(topUid, v1.DeckTopReveal.TemplateUid, "下发的确实是顶那张");
            Assert.AreEqual(1, v1.DeckTopReveal.ZoneOwnerId, "且是自己牌库");

            int hidden = 0;
            foreach (var r in v1.Zones)
                if (r != null && r.Zone == CardZone.Deck)
                {
                    Assert.IsTrue(r.IsHidden, "牌库条目必须仍是隐藏占位（顶牌走独立字段）");
                    hidden++;
                }
            Assert.IsTrue(hidden >= 2, "牌库条目逐个都是占位，没有『顺手把前几张带上』");

            Assert.IsNull(Script.Net.SnapshotFilter.ForPlayer(full, 2).DeckTopReveal, "对手拿不到");
        }

        // ==================== ④ 指示物：模型 → 快照 → 渲染指令（XQ021 反馈链） ====================

        /// <summary>
        /// S09 点名的"指示物确认后模型、收到快照、客户端实例、控件数值一致"里的**前三段**（控件与桌面
        /// 几何命中不在 headless 里验）：
        ///  · 模型：`AddCounter` 后实例 `Counters` +1；
        ///  · 快照：按座位投影带上 `Counters`（不下发则客户端永远画不出来）；
        ///  · 渲染指令：**只多一个指示物**也必须产出 `UpdateCard`。这是 FIX02 的判据——
        ///    `SnapshotDiff.Changed` 漏比 `Counters` 时该快照产出 0 条指令，`ArenaOl` 的零变化捷径
        ///    （`cmds.Count == 0`）会整层跳过重建，角标停在旧值。
        /// </summary>
        public void TestXQ021_只加一个指示物也产出UpdateCard()
        {
            var game = NewGame();
            var hero = OnField(game, Probe("T_s09_counter_hero"), 1, Area(game));

            var s0 = game.BuildSnapshot();
            game.CardManager.AddCounter(hero, "时间标志");
            var s1 = game.BuildSnapshot();

            Assert.AreEqual(1, hero.Counters["时间标志"], "模型：指示物 +1");

            var view = Script.Net.SnapshotFilter.ForPlayer(s1, 1);
            var r = view.Zones.Find(z => z != null && z.Uid == hero.UID);
            Assert.IsNotNull(r, "快照里应有该卡");
            Assert.AreEqual(1, r.Counters["时间标志"], "快照带上了指示物");

            var cmds = Script.Net.SnapshotDiff.Diff(s0, s1);
            Assert.IsTrue(cmds.Exists(c => c.Kind == Script.Net.RenderCommand.CmdKind.UpdateCard
                                           && (c as Script.Net.CardRenderCommand)?.Uid == hero.UID),
                "★只加一个指示物 ⇒ 必须产出 UpdateCard（漏比 Counters 时角标会停在旧值）");
        }
    }
}
