using System.Collections.Generic;
using System.Linq;
using Godot;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;
using Script.UI;

namespace Script.Tests
{
    // ============================================================================
    // 公共小工具：2026-11-24 JZ 反馈批（本文件内共用，不扩到别的套件）
    // ============================================================================
    internal static class JzFix20261124
    {
        public static PlayerCardData Load(string pack, string uid) => JzWmFixture.Load(pack, uid);

        public static GameInitializer NewGame(int areas = 2)
        {
            var g = new GameInitializer { DebugSeed = 20261124 };
            g.InitializeAll();
            g.StartMatch();
            g.PlayerActionService.SetupInitialAreas(areas);
            g.TurnManager.SetTriggerView(new EnterAllTriggerView());
            Assert.IsTrue(g.AreaManager.GetOrderedAreaUids().Count >= areas, $"应建立 {areas} 个地区");
            return g;
        }

        public static string Area(GameInitializer g, int n = 0) => g.AreaManager.GetOrderedAreaUids()[n];

        /// <summary>把一张真实模板卡放进某玩家手牌（不经过抓牌，专供"手牌里有什么"的用例）。</summary>
        public static CardInstance IntoHand(GameInitializer g, PlayerCardData tmpl, int pid = 1)
        {
            var c = g.CardManager.CreateCardInstance(tmpl, pid);
            g.ZoneManager.MoveToHand(c, pid);
            return c;
        }

        public static List<CardInstance> Hand(GameInitializer g, int pid)
            => g.ZoneManager.GetZoneCards(CardZone.Hand, pid) ?? new List<CardInstance>();

        public static List<CardInstance> Grave(GameInitializer g, int pid)
            => g.ZoneManager.GetZoneCards(CardZone.Graveyard, pid) ?? new List<CardInstance>();

        public static List<CardInstance> InArea(GameInitializer g, string areaUid)
            => g.ZoneManager.GetZoneCards(CardZone.AreaZone, 0, areaUid) ?? new List<CardInstance>();

        public static bool Anywhere(CardInstance card, CardZone zone)
            => card != null && card.CurrentZone == zone;

        /// <summary>整场找某模板的实例（指示物断言用）。</summary>
        public static List<CardInstance> AllWithTemplate(GameInitializer g, string tmplUid)
        {
            var list = new List<CardInstance>();
            foreach (var zone in new[] { CardZone.AreaZone, CardZone.Graveyard, CardZone.Hand, CardZone.SealedZone,
                                         CardZone.AttachedZone, CardZone.ScoreZone, CardZone.Exiled })
                foreach (int pid in new[] { 0, 1, 2 })
                    foreach (var c in g.ZoneManager.GetZoneCards(zone, pid))
                        if (c?.PlayerTemplate != null
                            && string.Equals(c.PlayerTemplate.UID, tmplUid, System.StringComparison.Ordinal)
                            && !list.Contains(c)) list.Add(c);
            return list;
        }
    }

    // ============================================================================
    // ① 系统修复 · 所有 Token 离场即消失（JZ053 为回归样例）
    // ============================================================================
    /// <summary>
    /// 共享契约：指示物**离开其在场区位**（争夺区 / 附属区 / 封印区）即从游戏中消失，
    /// 不进入目的区；场内移动、形态迁移、被封印继续按原规则（仍存在）。
    ///
    /// 判据只有一份：`TokenLifecycleRule.IsToken`（UID 前缀 `TK` **或** 类别位 `Token`）＋
    /// `ShouldVanishOnMove`；改写点在各 `MoveTo*` 的第一行（`ZoneManager.VanishTokenIfLeavingPlay`）。
    ///
    /// 反向验证（改回旧行为 ⇒ 本套件必红）：
    ///  · 删掉 `MoveToHand` 里的 `VanishTokenIfLeavingPlay` ⇒ 用例 1 红（行尸进了手牌）；
    ///  · 把 `IsToken` 改成只看 `CategoryFlag` ⇒ 用例 2 的 `TK007`（`CategoryFlag=0`）红；
    ///  · 把 `ShouldVanishOnMove` 的 `IsOnField(target)` 放行条件删掉 ⇒ 用例 2 的"场内移动/pokemon 封印"红。
    /// </summary>
    public class TokenLifecycleTests : TestRunner
    {
        /// <summary>
        /// JZ053 真实入口回归：牌从**本方墓地**离开（`OnLeaveGraveyard`）⇒ JZ053② 生成行尸指示物；
        /// 把这个行尸**回手** ⇒ 它必须消失（不进手牌），而**普通角色**回手照常进手牌。
        /// </summary>
        [Scenario("SCN-TOKEN-LEAVES-PLAY-VANISHES")]
        public void TestJZ053_生成行尸被回手时消失_普通角色照常回手()
        {
            var g = JzFix20261124.NewGame(2);
            var area = JzFix20261124.Area(g, 0);
            var priest = g.CardManager.CreateCardInstance(JzFix20261124.Load("JZ", "JZ053_shiwushulamizi"), 1);
            g.ZoneManager.MoveToArea(priest, area, 1);
            JzWmFixture.Settle(g);

            // 真实触发：本方墓地的一张角色牌离开墓地
            var dead = g.CardManager.CreateCardInstance(JzWmFixture.Probe("jzfix_grave_hero", "人类"), 1);
            g.ZoneManager.MoveToGraveyard(dead, 1);
            Assert.AreEqual(CardZone.Graveyard, dead.CurrentZone, "前置：角色牌在墓地");
            g.ZoneManager.MoveToHand(dead, 1);
            JzWmFixture.Settle(g);

            var zombies = JzFix20261124.AllWithTemplate(g, "TK001_xingshi");
            Assert.AreEqual(1, zombies.Count, "JZ053② 应生成 1 个真实行尸（TK001）");
            var zombie = zombies[0];
            Assert.AreEqual(CardZone.AreaZone, zombie.CurrentZone, "前置：行尸在场上");

            // ★ 主体：行尸回手 ⇒ 消失
            int handBefore = JzFix20261124.Hand(g, 1).Count;
            g.ZoneManager.MoveToHand(zombie, 1);
            Assert.AreEqual(handBefore, JzFix20261124.Hand(g, 1).Count, "★指示物不回手（手牌数量不变）");
            Assert.AreEqual(CardZone.Exiled, zombie.CurrentZone, "★指示物离场 ⇒ 移出游戏");
            Assert.IsTrue(JzFix20261124.AllWithTemplate(g, "TK001_xingshi").All(c => c.CurrentZone == CardZone.Exiled),
                "场上不再有该行尸");

            // 对照：普通角色回手照常
            var plain = g.CardManager.CreateCardInstance(JzWmFixture.Probe("jzfix_plain", "人类"), 1);
            g.ZoneManager.MoveToArea(plain, area, 1);
            int handNow = JzFix20261124.Hand(g, 1).Count;
            g.ZoneManager.MoveToHand(plain, 1);
            Assert.AreEqual(CardZone.Hand, plain.CurrentZone, "对照：普通角色照常回手");
            Assert.AreEqual(handNow + 1, JzFix20261124.Hand(g, 1).Count, "对照：手牌 +1");
        }

        /// <summary>
        /// 共享矩阵：角色指示物 / 附属指示物 / `CategoryFlag=0` 的标志指示物 × 回手 / 进墓地 / 回牌库 / 计分，
        /// 外加**合法路径不受影响**（争夺区→争夺区机动不刷版本号）、以及"版本号一变就消失"
        /// （翻面、被封印——2026-11-25 用户口径）。
        /// </summary>
        [Scenario("SCN-TOKEN-TYPE-MATRIX")]
        [Scenario("SCN-TOKEN-VERSION-CHANGE-VANISHES")]
        public void TestToken_各类离场均消失_场内移动保留_版号一变即消失()
        {
            var g = JzFix20261124.NewGame(2);
            string areaA = JzFix20261124.Area(g, 0), areaB = JzFix20261124.Area(g, 1);

            // 角色指示物 TK001 / 另一张非行尸角色指示物 TK013（野狼）/ 附属指示物 TK002 / 标志指示物 TK007（CategoryFlag=0）
            CardInstance Spawn(string uid)
            {
                var t = JzFix20261124.Load("TK", uid);
                var c = g.CardManager.CreateCardInstance(t, 1);
                g.ZoneManager.MoveToArea(c, areaA, 1);
                return c;
            }
            var zombie = Spawn("TK001_xingshi");
            var wolf = Spawn("TK013_yelang");
            var banner = JzFix20261124.Load("TK", "TK007_xianshoubiaozhi");
            Assert.AreEqual(CardCategory.None, banner.CategoryFlag, "前置：TK007 没有类别位（不能用类别位代表全部指示物）");
            Assert.IsTrue(TokenLifecycleRule.IsTokenTemplate(banner), "★TK007 仍被识别为指示物（UID 前缀判据）");
            var marker = g.CardManager.CreateCardInstance(banner, 1);
            g.ZoneManager.MoveToArea(marker, areaA, 1);

            var attachToken = g.CardManager.CreateCardInstance(JzFix20261124.Load("TK", "TK002_huanghunjieyu"), 1);
            var host = JzWmFixture.Field(g, JzWmFixture.Probe("jzfix_host"), 1, 0);
            g.ZoneManager.AttachAndRegister(attachToken, host);
            Assert.AreEqual(CardZone.AttachedZone, attachToken.CurrentZone, "前置：附属指示物在附属区");

            // 回手 / 进墓地 / 回牌库 / 计分 —— 四条离场路径都必须消失
            g.ZoneManager.MoveToHand(zombie, 1);
            Assert.AreEqual(CardZone.Exiled, zombie.CurrentZone, "角色指示物回手 ⇒ 消失");
            g.ZoneManager.MoveToGraveyard(wolf, 1);
            Assert.AreEqual(CardZone.Exiled, wolf.CurrentZone, "角色指示物进墓地 ⇒ 消失");
            Assert.AreEqual(0, JzFix20261124.Grave(g, 1).Count(c => c.UID == wolf.UID), "★它没进墓地桶");
            g.ZoneManager.MoveToDeckTop(marker, 1);
            Assert.AreEqual(CardZone.Exiled, marker.CurrentZone, "标志指示物回牌库 ⇒ 消失");
            g.ZoneManager.MoveToScore(attachToken, 1);
            Assert.AreEqual(CardZone.Exiled, attachToken.CurrentZone, "附属指示物进计分区 ⇒ 消失");

            // 合法路径不受影响：争夺区 → 争夺区（机动/夺控）**不刷版本号** ⇒ 照常留在场上
            var mover = Spawn("TK001_xingshi");
            g.ZoneManager.MoveToArea(mover, areaB, 1);
            Assert.AreEqual(CardZone.AreaZone, mover.CurrentZone, "★场内移动不消失（争夺区→争夺区不刷版本号）");
            Assert.AreEqual(areaB, mover.ZoneDetailId, "★它真的到了另一个地区");

            // 【2026-11-25 用户口径】"只要改变了版本号就消失，包括翻面"：翻面不换区但刷版本号 ⇒ 消失
            var flipper = Spawn("TK001_xingshi");
            int verBefore = flipper.VersionId;
            flipper.SetCovert(true);
            Assert.IsTrue(flipper.VersionId > verBefore, "前置：翻面确实刷了版本号");
            Assert.AreEqual(CardZone.Exiled, flipper.CurrentZone, "★翻面（只刷版本号、不换区）⇒ 指示物消失");

            // 被封印＝离开争夺区（刷版本号）⇒ 当场消失，且**不建立封印关系**
            // （先建关系再消失会让宿主列表里留一张不存在的牌，骗过 JZ065 的"封印三张"阈值）
            var sealedToken = Spawn("TK001_xingshi");
            var sealHost = JzWmFixture.Field(g, JzWmFixture.Probe("jzfix_sealhost"), 1, 0);
            Assert.IsTrue(g.TurnManager.SealCard(sealedToken, sealHost), "封印动作成立（这张指示物被用掉）");
            Assert.AreEqual(CardZone.Exiled, sealedToken.CurrentZone, "★被封印的指示物当场消失");
            Assert.AreEqual(0, sealHost.SealedCards?.Count ?? 0, "★宿主上没有留下已消失的封印牌");
            Assert.IsFalse(sealHost.IsSealed, "★宿主不被标成'被封印'");
        }

        /// <summary>角色指示物**真的死亡**时仍发死亡事件，但不进墓地（"目的区事件只在实际进入时发"）。</summary>
        public void TestToken_角色指示物死亡仍发死亡事件_但不进墓地()
        {
            var g = JzFix20261124.NewGame(2);
            var area = JzFix20261124.Area(g, 0);
            var token = g.CardManager.CreateCardInstance(JzFix20261124.Load("TK", "TK001_xingshi"), 1);
            g.ZoneManager.MoveToArea(token, area, 1);

            var died = new List<string>();
            g.CardManager.OnCardDied += c => died.Add(c?.UID);
            Assert.IsTrue(g.CardManager.ResolveDeath(token, CardManager.DeathCause.Destroy, causePlayerId: 2),
                "指示物仍可被消灭");
            Assert.IsTrue(died.Contains(token.UID), "★角色指示物死亡仍发死亡事件");
            Assert.AreEqual(CardZone.Exiled, token.CurrentZone, "★死亡后不进墓地 ⇒ 移出游戏");
            Assert.AreEqual(0, JzFix20261124.Grave(g, 1).Count(c => c.UID == token.UID), "墓地桶里没有它");
        }

        /// <summary>
        /// 对照与边界：普通卡带标志照常迁移（标志随卡走，不因"像指示物"被清）；
        /// 已消失的实例再次被移动**不会回到任何区域**。
        /// </summary>
        public void Test普通卡带标志照常迁移_已消失实例再操作无副作用()
        {
            var g = JzFix20261124.NewGame(2);
            var area = JzFix20261124.Area(g, 0);

            var plain = g.CardManager.CreateCardInstance(JzWmFixture.Probe("jzfix_marked", "人类"), 1);
            g.ZoneManager.MoveToArea(plain, area, 1);
            plain.AddCounter("黑刀", 2);
            g.ZoneManager.MoveToHand(plain, 1);
            Assert.AreEqual(CardZone.Hand, plain.CurrentZone, "普通卡带标志仍照常回手");

            var token = g.CardManager.CreateCardInstance(JzFix20261124.Load("TK", "TK001_xingshi"), 1);
            g.ZoneManager.MoveToArea(token, area, 1);
            g.ZoneManager.MoveToHand(token, 1);
            Assert.AreEqual(CardZone.Exiled, token.CurrentZone, "前置：已消失");

            // 再操作：仍是"移出游戏"，不得把它塞进手牌/地区
            g.ZoneManager.MoveToHand(token, 1);
            Assert.AreEqual(CardZone.Exiled, token.CurrentZone, "★对已消失实例再次回手不生效");
            g.ZoneManager.MoveToArea(token, JzFix20261124.Area(g, 1), 1);
            Assert.AreEqual(CardZone.AreaZone, token.CurrentZone, "（说明）从移出游戏放回场是显式复归，允许");
        }
    }

    // ============================================================================
    // ② JZ065 封印阈值 + 转变卡图
    // ============================================================================
    /// <summary>
    /// 卡文「强制触发：当葛丽特和汉塞尔封印着三张或更多牌时，转变」＝`StateCondition`（局面触发）。
    ///
    /// 修法：`SealCard` / `SealCardToArea` 结尾 `MarkStateTriggersPending()` ＋ 即时尝试；
    /// `FlushStagedTriggersIfIdle` 在**最近安全提交点**消费待办位（原子段内不提前开响应）。
    /// PM 的 `seal` 命令与生产走同一个 `SealCard`，因此两条路都必须成立。
    ///
    /// 反向验证：删掉 `SealCard` 里的 `MarkStateTriggersPending()` ⇒ 本用例第三张封印后不转变（红）。
    /// </summary>
    public class Jz065SealThresholdTests : TestRunner
    {
        private static CardInstance Priest(GameInitializer g, out string area)
        {
            area = JzFix20261124.Area(g, 0);
            var c = g.CardManager.CreateCardInstance(JzFix20261124.Load("JZ", "JZ065_gelitehehansaier"), 1);
            g.ZoneManager.MoveToArea(c, area, 1);
            JzWmFixture.Settle(g);
            return c;
        }

        private static CardInstance SealFodder(GameInitializer g, string id)
        {
            var t = JzWmFixture.Probe(id, "人类");
            var c = g.CardManager.CreateCardInstance(t, 1);
            g.ZoneManager.MoveToHand(c, 1);
            return c;
        }

        /// <summary>
        /// 两张不触发；第三张随原子边界**收集一次**；正常结算后实例身份 / 封印牌 / 全部标志保留。
        /// 覆盖 PM 直调（`seal` 命令）与生产出口（`SealCard`）两条路。
        /// </summary>
        [Scenario("SCN-JZ065-SEAL-THRESHOLD-TRANSFORM")]
        public void TestJZ065_PM与正常封印达到三张后立即收集一次转变()
        {
            var g = JzFix20261124.NewGame(2);
            var priest = Priest(g, out _);
            Assert.IsTrue(priest.PlayerTemplate.HasAlternateForm, "前置：JZ065 声明了另一面");
            priest.AddCounter("黑刀", 1);   // 证明转变保留标志

            var f1 = SealFodder(g, "jzfix_seal_1");
            var f2 = SealFodder(g, "jzfix_seal_2");
            var f3 = SealFodder(g, "jzfix_seal_3");

            Assert.IsTrue(g.TurnManager.SealCard(f1, priest), "第一张封印成功");
            JzWmFixture.Settle(g);
            Assert.IsTrue(g.TurnManager.SealCard(f2, priest), "第二张封印成功");
            JzWmFixture.Settle(g);
            Assert.AreEqual(2, priest.SealedCards.Count, "两张已封印");
            Assert.IsFalse(priest.IsTransformed, "★两张时不得转变");

            // 第三张走 **PM 命令**（与生产共用 `SealCard`）
            Assert.IsTrue(g.PMCommandManager.TryExecuteCommand($"seal {f3.UID} {priest.UID}", out string err),
                $"PM seal 应成功（{err}）");
            JzWmFixture.Settle(g);

            Assert.AreEqual(3, priest.SealedCards.Count, "三张封印都在");
            Assert.IsTrue(priest.IsTransformed, "★第三张封印后立即转变（PM 直调也能触发）");
            Assert.AreEqual("ZHJZ065_gelitehehansaier", priest.PlayerTemplate.UID, "★变到替代形态");
            Assert.AreEqual(1, priest.Counters.TryGetValue("黑刀", out var n) ? n : 0, "★标志保留");
            Assert.AreEqual(CardZone.AreaZone, priest.CurrentZone, "★实例身份保留（仍在原地区）");
        }

        /// <summary>
        /// 转变后两端（场上实显 + 预览）都能取到图，且**统一复用基础面卡图**。
        ///
        /// 【转变·2026-11-27 用户口径】"ZH 卡资源和原有的卡完全一致，只是中心旋转，不一定要加载
        /// 新的卡图资源。" 形态卡图（`ZHJZ065_*.webp`）就是基础图整体转 180° 的同一张，
        /// 转变视觉由卡图节点旋转表达（`CardUI.ApplyArtInvertedPose`）/ 预览翻转表达
        /// （`CardHoverPreview` 的 `FlipH+FlipV`）⇒ 再加载 ZH 图会**两处叠加转回正立**。
        /// 反向验证：把 `ForPlayerForm` 改回"本面优先"，本用例红在"必须是基础面路径"。
        /// </summary>
        [Scenario("SCN-JZ065-TRANSFORMED-FORM-ART")]
        public void TestJZ065_转变后两端场上与预览均显示卡图()
        {
            var g = JzFix20261124.NewGame(2);
            var priest = Priest(g, out _);
            foreach (var id in new[] { "jzfix_a1", "jzfix_a2", "jzfix_a3" })
                Assert.IsTrue(g.TurnManager.SealCard(SealFodder(g, id), priest), $"封印 {id}");
            JzWmFixture.Settle(g);
            Assert.IsTrue(priest.IsTransformed, "前置：已转变");

            var form = JzFix20261124.Load("JZ", "ZHJZ065_gelitehehansaier");
            string basePath = CardArtPath.ForPlayer("JZ065_gelitehehansaier");
            string formPath = CardArtPath.ForPlayerForm(form);
            Assert.AreEqual(basePath, formPath,
                "★形态卡必须复用**基础面**卡图（ZH 图只是同一张图旋转 180°，再加载会与节点倒置叠加成正立）");
            Assert.IsFalse(formPath.Contains("ZHJZ065", System.StringComparison.Ordinal),
                $"★不得再解析到 ZH 独立资源（实得 {formPath}）—— 转变视觉由卡图节点旋转承担");
            Assert.IsTrue(ResourceLoader.Exists(formPath), $"★解析出的图必须真实存在（{formPath}）");
            Assert.AreEqual(formPath, CardArtPath.ForTemplate(form, form.UID), "模板入口同一路径（预览用）");
            Assert.AreEqual(formPath, CardArtPath.ForInstance(priest), "★场上实例同一路径（实显/重连一致）");
            Assert.AreEqual(formPath, CardUI.ResolveCardImagePath(form.UID),
                "★真正给卡面贴图的解析器（`CardUI.ResolveCardImagePath`）必须同一路径");
        }

        /// <summary>
        /// 【JZ065·2026-11-26 用户口径】"转变卡版本号变动需要**变回原来的卡**，包括翻面、离开地区等
        /// 所有会导致版本号变动的效果。"
        ///
        /// 判据挂在 `CardInstance.AdvanceVersion`（版本号自增**唯一出口**）⇒ 迁区/翻面/封印全覆盖；单纯夺控不变版。
        /// 反向验证：删掉 `AdvanceVersion` 开头那段回退 ⇒ 本用例在"翻面后仍 IsTransformed"处红。
        /// 另一向：`ApplyTransform` 自己那一次 bump 不得把刚换上的面弹回去（由 `_applyingTransform` 闸住）
        /// —— 由本用例第 ② 步（再转变一次后仍停在替代形态）守住。
        /// </summary>
        [Scenario("SCN-JZ065-VERSION-REVERT")]
        public void TestJZ065_版本号一变立刻变回原卡()
        {
            var g = JzFix20261124.NewGame(2);
            var priest = Priest(g, out _);
            foreach (var id in new[] { "jzfix_rv1", "jzfix_rv2", "jzfix_rv3" })
                Assert.IsTrue(g.TurnManager.SealCard(SealFodder(g, id), priest), $"封印 {id}");
            JzWmFixture.Settle(g);
            Assert.IsTrue(priest.IsTransformed, "前置：三张封印后已转变");
            int v0 = priest.VersionId;
            g.ZoneManager.ChangeController(priest, 2);
            Assert.AreEqual(2, priest.ControllerId);
            Assert.AreEqual(v0, priest.VersionId, "原地夺控不变版");
            Assert.IsTrue(priest.IsTransformed, "原地夺控不令其变回印刷面");
            Assert.AreEqual(3, priest.SealedCards.Count, "原地夺控不解除封印");
            g.ZoneManager.ChangeController(priest, 1);
            Assert.AreEqual(v0, priest.VersionId, "归还也不变版");

            // ① 翻面：只刷版本号、**不换区** —— 最容易漏的一条路径（只补 MoveTo* 就会漏它）
            priest.SetCovert(true);
            Assert.IsFalse(priest.IsTransformed, "★翻面（版本号变动）后必须变回原卡");
            Assert.AreEqual("JZ065_gelitehehansaier", priest.PlayerTemplate.UID, "★卡面回到印刷面");
            Assert.AreEqual(v0 + 1, priest.VersionId, "★一次翻面只涨一个版本号（回退不得二次 bump）");

            // ② 再转变一次 ⇒ 必须真的停在替代形态（`_applyingTransform` 闸门）
            Assert.IsTrue(g.CardManager.TransformCard(priest), "可以再次转变");
            Assert.AreEqual("ZHJZ065_gelitehehansaier", priest.PlayerTemplate.UID,
                "★转变自己那一次 bump 不得把刚换上的面弹回去");

            // ③ 离开地区（进手牌） ⇒ 同样变回原卡
            g.ZoneManager.MoveToHand(priest, 1);
            Assert.IsFalse(priest.IsTransformed, "★离开地区后必须变回原卡");
            Assert.AreEqual("JZ065_gelitehehansaier", priest.PlayerTemplate.UID, "★卡面回到印刷面");
        }

        /// <summary>
        /// 【2026-11-27 线上复现】"JZ065 转变过一次以后翻面再翻面，然后再封印三张卡没有触发效果"。
        ///
        /// 根因：版本号变动（翻面/离场）会强制回退成印刷面，但回退分支只清了**秘社**的状态触发记账
        /// （`if (CouncilTemplate != null) ResetFiredStateTriggers()`），玩家卡的回退留着
        /// `_firedStateTriggers` ⇒ "本局只触发一次"永远成立，变回原卡后再满足条件也不会再转变。
        ///
        /// 反向验证：把 `RevertTransformOnVersionChange` 里的 `ResetFiredStateTriggers()` 去掉 ⇒
        /// 最后一条红（实测 `IsTransformed=False`）。
        /// </summary>
        [Scenario("SCN-JZ065-REVERT-REARM")]
        public void TestJZ065_回退后再次封印三张能重新转变()
        {
            var g = JzFix20261124.NewGame(2);
            var priest = Priest(g, out _);
            for (int i = 1; i <= 3; i++)
            {
                Assert.IsTrue(g.TurnManager.SealCard(SealFodder(g, $"jzfix_re_{i}"), priest), $"第一轮封印 {i}");
                JzWmFixture.Settle(g);
            }
            Assert.IsTrue(priest.IsTransformed, "前置：三张已转变");

            priest.SetCovert(true);
            Assert.IsFalse(priest.IsTransformed, "前置：翻面＝版本号变动 ⇒ 变回原卡");
            Assert.IsFalse(priest.HasFiredStateTrigger("JZ065_1_TransformWhenThreeSealed"),
                "★回退必须清掉状态触发记账（否则变回原卡后再也不转变）");

            priest.SetCovert(false);
            for (int i = 4; i <= 6; i++)
            {
                Assert.IsTrue(g.TurnManager.SealCard(SealFodder(g, $"jzfix_re_{i}"), priest), $"第二轮封印 {i}");
                JzWmFixture.Settle(g);
            }
            Assert.IsTrue(priest.IsTransformed, "★再封印三张必须重新转变（线上实测停在了原卡）");
        }

        /// <summary>
        /// 【2026-11-25 用户反馈】JZ064 与 JZ065 同场：一张**本方灵体角色**作为第三张被封印在 JZ065 上时，
        /// JZ064「一张本方灵体角色牌被封印时…」与 JZ065「封印着三张或更多牌时转变」必须落在**同一个排序窗**
        /// （用户口径：「原子锁撤锁时**所有收集的堆叠一起**弹出在同一个窗口排序」）。
        ///
        /// 旧实现（红）：`SealCard` 先发 `OnSealed`（无锁时当场开窗），再 `MarkStateTriggersPending`+评估
        /// ⇒ 状态触发只能排到下一批，玩家先看到 JZ064 的窗、结算完才看到 JZ065（实测两窗、首窗 2 条 + 次窗 1 条）。
        /// 现实现：封印的事件段与状态评估被包进**同一个收集批次**（`BeginTriggerBatch`/`EndTriggerBatch`），
        /// 且 `FlushStagedTriggersIfIdle` 允许在提交点合并"堆叠非空"时的状态触发。
        /// </summary>
        [Scenario("SCN-JZ064-JZ065-ONE-WINDOW")]
        public void TestJZ064与JZ065同场_第三张灵体封印_两个触发同一排序窗()
        {
            var g = JzFix20261124.NewGame(3);
            g.TurnManager.SetTriggerView(null);     // 排序窗经网关 ⇒ 可观测窗数与候选集
            var probe = new ChoiceProbe(null, g.EffectEngine)
            {
                Answer = req =>
                {
                    var res = new ChoiceResult { RequestId = req.RequestId };
                    if (req.RequestKind == ChoiceRequest.Kind.SelectTriggerOrder)
                        for (int i = 0; i < (req.OptionUids?.Count ?? 0); i++) res.SelectedIndices.Add(i);
                    else if (req.RequestKind == ChoiceRequest.Kind.SelectTarget
                             && req.OptionUids != null && req.OptionUids.Count > 0)
                        res.SelectedUid = req.OptionUids[0];
                    else res.Cancelled = true;
                    return res;
                },
            };
            g.SetInputGateway(probe);

            JzWmFixture.Field(g, JzFix20261124.Load("JZ", "JZ064_youlingjing"), 1, 0);
            var twins = JzWmFixture.Field(g, JzFix20261124.Load("JZ", "JZ065_gelitehehansaier"), 1, 0);
            for (int i = 0; i < 2; i++)
            {
                var f = g.CardManager.CreateCardInstance(JzWmFixture.Probe($"jz064_fodder_{i}"), 1);
                g.ZoneManager.MoveToHand(f, 1);
                Assert.IsTrue(g.TurnManager.SealCard(f, twins), $"第 {i + 1} 张封印成功");
            }
            JzWmFixture.Settle(g);
            Assert.AreEqual(2, twins.SealedCards.Count, "前置：两张已封印");
            Assert.IsFalse(twins.IsTransformed, "前置：两张时不得转变");

            // 第三张：本方灵体角色（另一张 JZ064）先进场成为灵体，再被封印
            var spirit = JzWmFixture.Field(g, JzFix20261124.Load("JZ", "JZ064_youlingjing"), 1, 1);
            JzWmFixture.Settle(g);
            probe.Records.Clear();                  // 只看"封印这一下"产生的窗

            Assert.IsTrue(g.TurnManager.SealCard(spirit, twins), "第三张封印成功");

            var windows = probe.Records.Where(r => r.Kind == ChoiceRequest.Kind.SelectTriggerOrder).ToList();
            Assert.AreEqual(1, windows.Count,
                $"★封印这一下只应开 1 个排序窗（实际 {windows.Count}：JZ064 事件触发与 JZ065 状态触发必须同窗）");
            Assert.IsTrue(g.StackManager.Entries.Any(e =>
                    e.EffectDataEffect?.EffectId == "JZ065_1_TransformWhenThreeSealed"),
                "★JZ065 的转变触发必须与 JZ064 那条**一起**入栈（不能等前一条结算完才出现）");

            JzWmFixture.Settle(g);
            Assert.IsTrue(twins.IsTransformed, "★结算后完成转变（同一窗里两条都落地）");
            Assert.AreEqual(1, probe.Records.Count(r => r.Kind == ChoiceRequest.Kind.SelectTriggerOrder),
                "★结算全过程没有第二个排序窗");
        }
    }

    // ============================================================================
    // ③ JZ067 先展示、回执后才置顶
    // ============================================================================
    /// <summary>
    /// 缺陷：`RevealCardPublicly` 与 `ReturnCardToDeck` 在同一段 ⇒ 客户端消费展示记录时牌已不在手牌。
    /// 修法：`VerbNeedsGateway` 把"展示置顶"交给 `ResolveRevealThenPutOnTopAsync`，
    /// 展示（公开信息，牌不动）→ `Kind.InspectCards` 回执 → 才移动。
    ///
    /// 反向验证：把 `VerbNeedsGateway` 里这条映射删掉 ⇒ 本用例在"回执前"就看到牌已置顶（红）。
    /// </summary>
    public class Jz067RevealThenMoveTests : TestRunner
    {
        [Scenario("SCN-JZ067-REVEAL-BEFORE-TOP")]
        public void TestJZ067_双方展示已见且未完成时牌仍在手牌()
        {
            var g = JzFix20261124.NewGame(2);
            var casterCard = g.CardManager.CreateCardInstance(JzWmFixture.Probe("jzfix_caster"), 1);
            g.ZoneManager.MoveToArea(casterCard, JzFix20261124.Area(g, 0), 1);

            var card = JzFix20261124.Load("JZ", "JZ067_shiyi");
            var eff = card.EffectDataList.First(e => e.EffectId == "JZ067_1_RandomTopPredict");
            Assert.AreEqual("展示置顶", eff.Actions[0].Args[1], "前置：本卡第一个动作＝展示置顶");

            var gw = TestGateway.InstallAny(g, new PendingGateway { SuspendInspect = true });
            try
            {
                int handBefore = JzFix20261124.Hand(g, 2).Count;
                Assert.IsTrue(handBefore > 0, "前置：目标玩家手里有牌");

                // 真实结算入口（K24 最终重载：targetPlayerId = 2）
                g.EffectEngine.ResolveEffect(eff, casterCard, null, "", -1, -1, -1, null, -1, 2);

                // ① 展示阶段已经登记（公开信息，两端可见）
                var snap = g.TurnManager.ToSnapshot();
                Assert.AreEqual(1, snap.RevealLog.Count, "★展示已登记到快照（两端都能看到）");
                var revealedUid = snap.RevealLog[0].Card?.Uid;
                Assert.IsFalse(string.IsNullOrEmpty(revealedUid), "展示记录带卡面引用");

                // ② 回执还没到 ⇒ 牌仍在手牌（模型没迁移）
                Assert.AreEqual(1, gw.PendingCount, "★展示结束回执窗口已下发且尚未回答");
                Assert.AreEqual(ChoiceRequest.Kind.InspectCards, gw.PendingRequestAt(0).RequestKind,
                    "回执走检视窗（不带取消出口）");
                Assert.IsTrue(gw.PendingRequestAt(0).ForceChoice, "展示是既成事实 ⇒ 不给取消");
                var still = JzFix20261124.Hand(g, 2).FirstOrDefault(c => c.UID == revealedUid);
                Assert.IsNotNull(still, "★展示未完成时被展示的牌仍在手牌");
                Assert.AreEqual(handBefore, JzFix20261124.Hand(g, 2).Count, "★手牌数量不变");
                Assert.AreNotEqual(revealedUid, g.TurnManager.GetDeckOf(2).FirstOrDefault()?.UID,
                    "★牌还没被放到牌库顶");

                // ③ 回执到达 ⇒ 才移动
                gw.AnswerAt(0, "");
                JzWmFixture.Settle(g);
                Assert.AreEqual(handBefore - 1, JzFix20261124.Hand(g, 2).Count, "★回执后恰好一张离手");
                Assert.AreEqual(revealedUid, g.TurnManager.GetDeckOf(2).First().UID,
                    "★置顶的就是刚才展示的那一张");

                // ④ 重复/迟到回包不再移动或推进
                gw.AnswerAt(0, revealedUid);
                Assert.AreEqual(handBefore - 1, JzFix20261124.Hand(g, 2).Count, "★迟到回包无副作用");
            }
            finally { g.SetInputGateway(null); }
        }
    }

    // ============================================================================
    // ④ JZ064 / JZ066 抓牌与"置于手中"
    // ============================================================================
    /// <summary>
    /// 「置于手中」＝`DrawFromBottom` 的**不计抓牌**分支：JZ066 在场（非抓牌步骤禁抓）时也必须拿到牌。
    ///
    /// 反向验证：把 JZ064 两条 `DrawFromBottom` 的 `Args[1]` 改回 `"自己"`（＝算抓牌）⇒ 本用例红
    /// （触发入栈但一张牌都拿不到）。
    /// </summary>
    public class Jz064DrawFromBottomTests : TestRunner
    {
        [Scenario("SCN-EFFECT-FACTS-JZ064-TRIGGER-CONTROLLER")]
        public void TestJZ064_夺控来源离场后仍由触发控制者取牌()
        {
            var game = JzFix20261124.NewGame(2);
            string area = JzFix20261124.Area(game);
            var whale = game.CardManager.CreateCardInstance(JzFix20261124.Load("JZ", "JZ064_youlingjing"), 1);
            game.ZoneManager.MoveToArea(whale, area, 1);
            game.ZoneManager.ChangeController(whale, 2);
            var bottom = game.TurnManager.GetDeckOf(2).Last().UID;
            var spirit = game.CardManager.CreateCardInstance(JzFix20261124.Load("JZ", "JZ058_emengcanxiang"), 2);
            game.ZoneManager.MoveToArea(spirit, area, 2);
            Assert.IsTrue(game.StackManager.Entries.Any(entry => entry.SourceCardUid == whale.UID));
            Assert.IsTrue(game.CardManager.ResolveDeath(whale, CardManager.DeathCause.Sacrifice));
            Assert.AreEqual(1, whale.ControllerId, "墓地中的实例已经恢复原拥有者");

            JzWmFixture.Settle(game);

            Assert.IsTrue(JzFix20261124.Hand(game, 2).Any(card => card.UID == bottom),
                "置入手牌应按触发控制者取牌");
        }

        [Scenario("SCN-JZ064-BOTTOM-PLACE-NOT-DRAW")]
        public void TestJZ064_JZ066在场时两种触发仍可从牌库底置入手牌()
        {
            var g = JzFix20261124.NewGame(2);
            var area = JzFix20261124.Area(g, 0);
            var whale = g.CardManager.CreateCardInstance(JzFix20261124.Load("JZ", "JZ064_youlingjing"), 1);
            g.ZoneManager.MoveToArea(whale, area, 1);
            var restrict = g.CardManager.CreateCardInstance(JzFix20261124.Load("JZ", "JZ066_chenmiandehailatemiwosen"), 2);
            g.ZoneManager.MoveToArea(restrict, JzFix20261124.Area(g, 1), 2);
            JzWmFixture.Settle(g);

            // 触发 A：另一个本方灵体角色进场
            var spirit = JzFix20261124.Load("JZ", "JZ058_emengcanxiang");   // 灵体
            int handA = JzFix20261124.Hand(g, 1).Count;
            var bottomA = g.TurnManager.GetDeckOf(1).Last().UID;
            var entering = g.CardManager.CreateCardInstance(spirit, 1);
            g.ZoneManager.MoveToArea(entering, area, 1);
            JzWmFixture.Settle(g);
            Assert.AreEqual(handA + 1, JzFix20261124.Hand(g, 1).Count, "★A：牌库底置入手牌生效");
            Assert.IsTrue(JzFix20261124.Hand(g, 1).Any(c => c.UID == bottomA), "★A：拿到的正是牌库底那张");

            // 触发 B：一张本方灵体角色牌被封印
            var sealCard = JzFix20261124.IntoHand(g, JzWmFixture.Probe("jzfix_sealcard"));
            var host = JzWmFixture.Field(g, JzWmFixture.Probe("jzfix_sealhost2"), 1, 0);
            var spiritToSeal = g.CardManager.CreateCardInstance(JzFix20261124.Load("JZ", "JZ058_emengcanxiang"), 1);
            g.ZoneManager.MoveToArea(spiritToSeal, area, 1);
            JzWmFixture.Settle(g);          // 它也是一次"灵体进场"⇒ 先把 A 的那一张收干净
            int handB = JzFix20261124.Hand(g, 1).Count;
            var bottomB = g.TurnManager.GetDeckOf(1).Last().UID;
            Assert.IsTrue(g.TurnManager.SealCard(spiritToSeal, host), "封印本方灵体角色牌");
            JzWmFixture.Settle(g);
            Assert.AreEqual(handB + 1, JzFix20261124.Hand(g, 1).Count, "★B：被封印触发也置入手牌");
            Assert.IsTrue(JzFix20261124.Hand(g, 1).Any(c => c.UID == bottomB), "★B：拿到的正是牌库底那张");
        }

        /// <summary>
        /// 【JZ064·2026-11-26 用户裁定】"JZ064 的效果要求**其他**卡被封印，自己被封印是不能触发的。"
        ///
        /// 两向都守：另一个本方灵体被封印 **照常**触发；幽灵鲸自己被封印 **不得**触发。
        /// 反向验证：去掉 `JZ064_3` 的 `EventCardExcludeSelf` ⇒ 第 ② 段红（自己封上去也会从牌库底拿一张）。
        /// 也顺手守住"`ObserveSelfSealOnField` 已撤"——那个开关的唯一用途就是放行自封。
        /// </summary>
        [Scenario("SCN-JZ064-SELF-SEAL-NO-TRIGGER")]
        public void TestJZ064_自己被封印不触发_其他本方灵体被封印照常触发()
        {
            var g = JzFix20261124.NewGame(2);
            var area = JzFix20261124.Area(g, 0);
            var whale = g.CardManager.CreateCardInstance(JzFix20261124.Load("JZ", "JZ064_youlingjing"), 1);
            g.ZoneManager.MoveToArea(whale, area, 1);
            var host = JzWmFixture.Field(g, JzWmFixture.Probe("jzfix_selfseal_host"), 1, 0);
            JzWmFixture.Settle(g);

            // ① 另一个本方灵体被封印 ⇒ 照常触发一次
            var other = g.CardManager.CreateCardInstance(JzFix20261124.Load("JZ", "JZ058_emengcanxiang"), 1);
            g.ZoneManager.MoveToArea(other, area, 1);
            JzWmFixture.Settle(g);                 // 它自己也是一次"灵体进场"，先收干净
            int hand1 = JzFix20261124.Hand(g, 1).Count;
            Assert.IsTrue(g.TurnManager.SealCard(other, host), "封印另一个本方灵体");
            JzWmFixture.Settle(g);
            Assert.AreEqual(hand1 + 1, JzFix20261124.Hand(g, 1).Count, "★另一个灵体被封印 ⇒ 照常触发");

            // ② 幽灵鲸**自己**被封印 ⇒ 不得触发
            int hand2 = JzFix20261124.Hand(g, 1).Count;
            int deck2 = g.TurnManager.GetDeckOf(1).Count;
            Assert.IsTrue(g.TurnManager.SealCard(whale, host), "把幽灵鲸自己封上去");
            Assert.AreEqual(0, g.StackManager.Entries.Count, "★自己被封印不得入栈");
            JzWmFixture.Settle(g);
            Assert.AreEqual(hand2, JzFix20261124.Hand(g, 1).Count, "★自己被封印不得从牌库底拿牌");
            Assert.AreEqual(deck2, g.TurnManager.GetDeckOf(1).Count, "★牌库张数不变");
        }

        /// <summary>
        /// JZ066 只限制**实际抓牌**：双方牌库顶 / 底的真实抓牌都被拦（非抓牌步骤），
        /// 而"非抓牌"的手牌迁移（墓地回手、JZ064 的置入）照常；抓牌步骤本身不受拦。
        /// </summary>
        [Scenario("SCN-JZ066-REAL-DRAW-LIMIT")]
        public void TestJZ066_统一限制实际抓牌且允许非抓牌手牌迁移()
        {
            var g = JzFix20261124.NewGame(2);
            var restrict = g.CardManager.CreateCardInstance(JzFix20261124.Load("JZ", "JZ066_chenmiandehailatemiwosen"), 2);
            g.ZoneManager.MoveToArea(restrict, JzFix20261124.Area(g, 1), 2);
            JzWmFixture.Settle(g);

            int p1Hand = JzFix20261124.Hand(g, 1).Count;
            int p2Hand = JzFix20261124.Hand(g, 2).Count;
            Assert.AreEqual(0, g.TurnManager.DrawCardsForPlayer(1, 1), "★双方都无法抓牌库顶（玩家1）");
            Assert.AreEqual(0, g.TurnManager.DrawCardsForPlayer(2, 1), "★双方都无法抓牌库顶（玩家2）");
            Assert.AreEqual(0, g.TurnManager.DrawFromBottomForPlayer(1, 1, countAsDraw: true), "★牌库底同样被拦");
            Assert.AreEqual(p1Hand, JzFix20261124.Hand(g, 1).Count, "手牌没变（玩家1）");
            Assert.AreEqual(p2Hand, JzFix20261124.Hand(g, 2).Count, "手牌没变（玩家2）");

            // 非抓牌迁移照常
            var fromGrave = g.CardManager.CreateCardInstance(JzWmFixture.Probe("jzfix_grave", "人类"), 1);
            g.ZoneManager.MoveToGraveyard(fromGrave, 1);
            g.ZoneManager.MoveToHand(fromGrave, 1);
            Assert.AreEqual(CardZone.Hand, fromGrave.CurrentZone, "★墓地回手不是抓牌 ⇒ 照常");
            Assert.AreEqual(1, g.TurnManager.DrawFromBottomForPlayer(1, 1, countAsDraw: false),
                "★不计抓牌的牌库底取牌照常");

            // 抓牌步骤内不拦
            Assert.IsTrue(g.TurnManager.JumpToPhase(TurnManager.TurnPhase.StartDraw, 0, out string jumpError),
                $"应能跳到抓牌步骤（{jumpError}）");
            Assert.AreEqual(1, g.TurnManager.DrawCardsForPlayer(1, 1), "★抓牌步骤内实际抓牌照常");
        }
    }

    // ============================================================================
    // ⑤ JZ034 牺牲没做成 ⇒ 「然后」的毁灭不执行
    // ============================================================================
    /// <summary>
    /// 「牺牲另一个本地区的角色，**然后**毁灭本地区」：牺牲没真的落地时从属段必须不执行。
    /// 判据＝动作级 `RequireActualSacrifice`（共享口径"无对象不算失败"不能改，JC065/LC004 依赖它）。
    ///
    /// 反向验证：把 `JZ034` 动作上的 `RequireActualSacrifice` 去掉 ⇒ 用例 1/2 红（本地区被毁灭）。
    /// </summary>
    public class Jz034SacrificeThenDestroyTests : TestRunner
    {
        [Scenario("SCN-EFFECT-FACTS-JZ034-RESUME")]
        public void TestJZ034_进场触发离场后仍由发动者选择并在原地区续算()
        {
            var game = JzFix20261124.NewGame(2);
            string area = JzFix20261124.Area(game, 0);
            var victim = JzWmFixture.Field(game, JzWmFixture.Probe("effect_facts_victim"), 2, 0);
            var priest = game.CardManager.CreateCardInstance(JzFix20261124.Load("JZ", "JZ034_zhujiyizipapaluote"), 1);
            game.ZoneManager.MoveToArea(priest, area, 2);
            Assert.AreEqual(2, game.StackManager.Top.ControllerId);
            game.ZoneManager.MoveToGraveyard(priest, 1);
            Assert.AreEqual(1, priest.ControllerId);

            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            try
            {
                Drain(game);
                var request = gateway.PendingRequestAt(0);
                Assert.IsNotNull(request, "发动者仍有可牺牲的本地区角色");
                Assert.AreEqual(2, request.PlayerId);
                Assert.IsTrue(request.OptionUids.Contains(victim.UID));
                Assert.IsFalse(game.AreaManager.IsAreaDestroyed(area), "应等回包再执行后段");
                gateway.AnswerAt(0, victim.UID);
                Drain(game);
                Assert.AreEqual(CardZone.Graveyard, victim.CurrentZone);
                Assert.IsTrue(game.AreaManager.IsAreaDestroyed(area), "续算应使用触发时的地区");
            }
            finally { game.SetInputGateway(null); }
        }

        [Scenario("SCN-SYS01C-DEATH-TARGET-AT-COMMIT")]
        public void TestJZ034_牺牲时无合法目标_本次结算毁灭地区后应收集触发()
        {
            var g = JzFix20261124.NewGame(2);
            string area = JzFix20261124.Area(g, 0);
            var food = g.CardManager.CreateCardInstance(JzWmFixture.Probe("jz034_death_target", "人类"), 1);
            g.ZoneManager.MoveToArea(food, area, 1);
            var priest = g.CardManager.CreateCardInstance(JzFix20261124.Load("JZ", "JZ034_zhujiyizipapaluote"), 1);
            Assert.AreEqual(0, g.AreaManager.GetDestroyMarkCount(area));
            g.ZoneManager.MoveToArea(priest, area, 1);
            JzWmFixture.Invoke(g, "ResolveStackTop");

            Assert.AreEqual(CardZone.Graveyard, food.CurrentZone);
            Assert.AreEqual(1, g.AreaManager.GetDestroyMarkCount(area));
            var deathTrigger = g.StackManager.Entries.SingleOrDefault(e =>
                e.EffectDataEffect?.EffectId == "JZ034_2_PlaceMarkOnDestroyedAreaOnOtherDeath");
            Assert.IsNotNull(deathTrigger, "牺牲时没有已毁灭地区，结算末应能选择刚毁灭的地区");
            Assert.AreEqual(area, deathTrigger.TargetAreaId);
        }

        private static EffectData Effect(PlayerCardData tmpl)
            => tmpl.EffectDataList.First(e => e.EffectId == "JZ034_1_EnterSacrificeOtherThenDestroyArea");

        /// <summary>把堆叠抽干到"卡在等玩家回包"为止（不要求堆叠清空，与 `JzWmFixture.Settle` 的区别就在这）。</summary>
        private static void Drain(GameInitializer g, int rounds = 12)
        {
            for (int i = 0; i < rounds && !g.StackManager.IsEmpty; i++) JzWmFixture.Invoke(g, "ResolveStackTop");
        }

        /// <summary>
        /// 【2026-11-27 用户实测】"JZ034 进入地区瞬间因为领袖效果死亡，进场触发可以触发但无法结算，
        /// 需要以效果触发广播时 JZ034 所在的地区为快照结算效果"。
        ///
        /// 真机日志（`uwpro2026-11-27T23.05.25.log`）现场：
        /// `SacrificeChoice：玩家2 无合法候选 → 跳过` → `阻断『然后』段 DestroyArea`。
        /// 根因＝`ResolveSacrificeChoice` 的"本地区"直读 `source.ZoneDetailId`，来源进墓地后已清空。
        /// 本用例把"进场后立刻死亡"做成等价的时序（进场触发入堆 → 来源离场 → 再结算），
        /// 锁住"必须以触发广播时所在地区结算"。
        /// </summary>
        [Scenario("SCN-JZ034-DIES-ON-ENTER-STILL-RESOLVES")]
        public void TestJZ034_进场瞬间死亡仍按触发时地区结算()
        {
            var g = JzFix20261124.NewGame(2);
            string area = JzFix20261124.Area(g, 0);
            var food = g.CardManager.CreateCardInstance(JzWmFixture.Probe("jz034_food_on_enter", "人类"), 1);
            g.ZoneManager.MoveToArea(food, area, 1);

            var priest = g.CardManager.CreateCardInstance(JzFix20261124.Load("JZ", "JZ034_zhujiyizipapaluote"), 1);
            g.ZoneManager.MoveToArea(priest, area, 1);
            Assert.IsFalse(g.StackManager.IsEmpty, "前置：进场触发已入堆叠（此刻记录来源地区快照）");

            // 进场瞬间因领袖效果死亡：来源离场 ⇒ ZoneDetailId 清空（实际规则由 LeaderRule 走同一结果）
            g.ZoneManager.MoveToGraveyard(priest, 1);
            Assert.AreNotEqual(CardZone.AreaZone, priest.CurrentZone, "前置：来源已不在场");
            Assert.IsTrue(string.IsNullOrEmpty(priest.ZoneDetailId), "前置：来源的当前地区已清空");

            JzWmFixture.Settle(g);

            Assert.AreEqual(CardZone.Graveyard, food.CurrentZone,
                "★牺牲仍要发生——候选按**触发广播时**所在地区收集");
            Assert.IsTrue(g.AreaManager.IsAreaDestroyed(area),
                "★『然后』毁灭本地区必须执行（不能因来源已死判成未做成）");
        }

        [Scenario("SCN-JZ034-SACRIFICE-REQUIRED")]
        public void TestJZ034_无合法牺牲或牺牲失败时本地区不毁灭()
        {
            // ① 场上只有 JZ034 ⇒ 无合法牺牲对象 ⇒ 不毁灭
            var g1 = JzFix20261124.NewGame(2);
            string area1 = JzFix20261124.Area(g1, 0);
            var lonely = g1.CardManager.CreateCardInstance(JzFix20261124.Load("JZ", "JZ034_zhujiyizipapaluote"), 1);
            g1.ZoneManager.MoveToArea(lonely, area1, 1);
            JzWmFixture.Settle(g1);
            g1.EffectEngine.ResolveEffect(Effect(lonely.PlayerTemplate), lonely, null, area1);
            JzWmFixture.Settle(g1);
            Assert.IsFalse(g1.AreaManager.IsAreaDestroyed(area1), "★无合法牺牲 ⇒ 本地区不毁灭");
            Assert.AreEqual(CardZone.AreaZone, lonely.CurrentZone, "JZ034 自己不受影响");

            // ② 候选在窗口期间失效 ⇒ 牺牲失败 ⇒ 不毁灭（真实入口：进场触发开出的牺牲窗）
            var g2 = JzFix20261124.NewGame(2);
            string area2 = JzFix20261124.Area(g2, 0);
            var priest2 = g2.CardManager.CreateCardInstance(JzFix20261124.Load("JZ", "JZ034_zhujiyizipapaluote"), 1);
            var victim = g2.CardManager.CreateCardInstance(JzWmFixture.Probe("jzfix_victim", "人类"), 1);
            var gw = TestGateway.InstallAny(g2, new PendingGateway());
            try
            {
                g2.ZoneManager.MoveToArea(priest2, area2, 1);
                g2.ZoneManager.MoveToArea(victim, area2, 1);
                Drain(g2);
                var req = gw.PendingRequestAt(0);
                Assert.IsNotNull(req, "★进场触发应开出牺牲选择窗");
                Assert.AreEqual(1, req.OptionUids.Count, "前置：只有一个候选");
                Assert.IsTrue(req.OptionUids.Contains(victim.UID), "候选是另一个本地区角色");
                // 窗口期间候选离开本地区（效果搬运）⇒ 回包已不合法且无替代
                g2.ZoneManager.MoveToHand(victim, 1);
                gw.AnswerAt(0, victim.UID);
                Drain(g2);
                Assert.IsFalse(g2.AreaManager.IsAreaDestroyed(area2), "★牺牲没落地 ⇒ 不毁灭");
                Assert.AreEqual(CardZone.Hand, victim.CurrentZone, "候选没被牺牲（它已被搬走）");
            }
            finally { g2.SetInputGateway(null); }

            // ③ 对照：合法牺牲 ⇒ 只牺牲另一个角色、本地区只毁灭一次
            var g3 = JzFix20261124.NewGame(2);
            string area3 = JzFix20261124.Area(g3, 0);
            var priest3 = g3.CardManager.CreateCardInstance(JzFix20261124.Load("JZ", "JZ034_zhujiyizipapaluote"), 1);
            g3.ZoneManager.MoveToArea(priest3, area3, 1);
            var food = g3.CardManager.CreateCardInstance(JzWmFixture.Probe("jzfix_food", "人类"), 1);
            g3.ZoneManager.MoveToArea(food, area3, 1);
            JzWmFixture.Settle(g3);
            Assert.AreEqual(CardZone.Graveyard, food.CurrentZone, "★牺牲的是另一个角色（进墓地）");
            Assert.AreEqual(CardZone.AreaZone, priest3.CurrentZone, "JZ034 自己还在场");
            Assert.AreEqual(1, g3.AreaManager.GetDestroyMarkCount(area3), "★本地区恰好 1 个毁灭标志");
        }
    }

    // ============================================================================
    // ⑥ JZ021 取消选择后释放本次持锁（先验证新系统是否已自愈）
    // ============================================================================
    /// <summary>
    /// 「取消目标 / 牺牲选择后必须释放本次持锁」。
    ///
    /// 本用例只做**验证**：SYS-01 的原子分段计数＋客户端自愈（`HealStaleLocalModalFlag`）之后，
    /// 这条链是否已经自愈。若已自愈则如实登记为回归；只有出现"锁没放开 / 代价白付 / 入栈一次都不对"
    /// 才动代码。
    ///
    /// 断言口径：取消后 `AtomicSectionDepth` / `DecisionHoldDepth` 归零、未被锁、
    /// 无横置/无牺牲/无入栈/无标志；随后同一能力仍能正常发动（确认成功恰好入栈一次）。
    /// </summary>
    public class Jz021ActivationCancelTests : TestRunner
    {
        private static (GameInitializer g, CardInstance tattoo, EffectData eff, CardInstance fairy) Setup()
        {
            var g = JzFix20261124.NewGame(2);
            string area = JzFix20261124.Area(g, 0);
            var human = g.CardManager.CreateCardInstance(JzWmFixture.Probe("jzfix_human", "人类"), 1);
            g.ZoneManager.MoveToArea(human, area, 1);
            var tattooTmpl = JzFix20261124.Load("JZ", "JZ021_xianzizhiyiciqing");
            var tattoo = g.CardManager.CreateCardInstance(tattooTmpl, 1);
            g.ZoneManager.AttachAndRegister(tattoo, human);
            var fairy = g.CardManager.CreateCardInstance(JzWmFixture.Probe("jzfix_fairy", "仙灵"), 1);
            g.ZoneManager.MoveToArea(fairy, area, 1);
            var eff = tattooTmpl.EffectDataList.First(e => e.EffectId == "JZ021_3_SacrificeFairyPlaceBlackBlade");
            // "行动"能力要真的能发动：进先手行动步骤并确认优先权在玩家1（否则收尾的
            // `⛔ 行动窗口未满足` 会让"成功路径"永远入不了堆叠，用例等于只测了取消）。
            Assert.IsTrue(g.TurnManager.JumpToPhase(TurnManager.TurnPhase.ActionFirst, 0, out string jumpError),
                $"应能进入行动步骤（{jumpError}）");
            Assert.AreEqual(1, g.TurnManager.PriorityPlayerId, "前置：玩家1 持有优先权");
            return (g, tattoo, eff, fairy);
        }

        [Scenario("SCN-JZ021-CANCEL-RELEASES-LOCK")]
        public void TestJZ021_取消目标或牺牲选择后释放本次持锁()
        {
            var (g, tattoo, eff, fairy) = Setup();
            string area = JzFix20261124.Area(g, 0);
            int BlackBlades() => JzFix20261124.InArea(g, area)
                .Sum(c => c.Counters.TryGetValue("黑刀", out var n) ? n : 0);

            var gw = TestGateway.InstallAny(g, new PendingGateway());
            try
            {
                // ① 牺牲选择窗取消
                _ = g.TurnManager.ActivateAbilityWithChoicesAsync(1, tattoo.UID, eff.EffectId, null, -1);
                Assert.AreEqual(1, gw.PendingCount, "第一次询问（牺牲代价）已下发");
                gw.AnswerAt(0, "");   // 空串＝取消
                Assert.IsFalse(g.TurnManager.IsAtomicLocked, "★取消后必须释放本次持锁");
                Assert.AreEqual(0, g.TurnManager.AtomicSectionDepth, "★原子分段归零");
                Assert.AreEqual(0, g.TurnManager.DecisionHoldDepth, "★决策持锁归零");
                Assert.IsFalse(tattoo.IsTapped, "★没有横置（代价未付）");
                Assert.AreEqual(CardZone.AreaZone, fairy.CurrentZone, "★没有牺牲");
                Assert.IsTrue(g.StackManager.IsEmpty, "★没有入栈");
                Assert.AreEqual(0, BlackBlades(), "★没有放任何标志");

                // ② 目标窗取消（目标先问、代价后问）：同样释放
                _ = g.TurnManager.ActivateAbilityWithChoicesAsync(1, tattoo.UID, eff.EffectId, null, -1);
                var targetReq = gw.PendingRequestAt(0);
                Assert.IsNotNull(targetReq, "第一次询问是卡目标");
                Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, targetReq.RequestKind, "目标窗是选目标通道");
                gw.AnswerAt(0, "");                 // 目标窗取消
                Assert.IsFalse(g.TurnManager.IsAtomicLocked, "★目标窗取消后同样释放持锁");
                Assert.AreEqual(0, g.TurnManager.AtomicSectionDepth, "★原子分段归零");
                Assert.IsTrue(g.StackManager.IsEmpty, "★仍未入栈");
                Assert.AreEqual(CardZone.AreaZone, fairy.CurrentZone, "★取消整次激活 ⇒ 牺牲代价也没付");

                // ②b 代价窗取消（目标已选）：同样释放
                _ = g.TurnManager.ActivateAbilityWithChoicesAsync(1, tattoo.UID, eff.EffectId, null, -1);
                var targetReq2 = gw.PendingRequestAt(0);
                Assert.IsNotNull(targetReq2, "先问卡目标");
                gw.AnswerAt(0, targetReq2.OptionUids[0]);
                var costReq = gw.PendingRequestAt(0);
                Assert.IsNotNull(costReq, "选完目标应接着问牺牲代价");
                Assert.AreEqual(ChoiceRequest.Kind.SelectActivationCost, costReq.RequestKind, "代价窗是激活代价通道");
                gw.AnswerAt(0, "");                 // 代价窗取消
                Assert.IsFalse(g.TurnManager.IsAtomicLocked, "★代价窗取消后释放持锁");
                Assert.AreEqual(0, g.TurnManager.AtomicSectionDepth, "★原子分段归零");
                Assert.IsTrue(g.StackManager.IsEmpty, "★仍未入栈");
                Assert.AreEqual(CardZone.AreaZone, fairy.CurrentZone, "★没有牺牲");

                // ③ 迟到回包无副作用
                gw.AnswerAt(0, fairy.UID);
                Assert.IsTrue(g.StackManager.IsEmpty, "★迟到回包不会补一次入栈");

                // ④ 确认成功：恰好入栈一次，结算后放 1 个黑刀
                _ = g.TurnManager.ActivateAbilityWithChoicesAsync(1, tattoo.UID, eff.EffectId, null, -1);
                var kinds = new List<string>();
                for (int guard = 0; guard < 6 && gw.PendingCount > 0; guard++)
                {
                    var r = gw.PendingRequestAt(0);
                    kinds.Add($"{r.RequestKind}[{r.OptionUids.Count}]");
                    // 代价窗优先选"仙灵"（本卡要求的牺牲），其余窗取首个合法候选
                    if (r.RequestKind == ChoiceRequest.Kind.SelectActivationCost && r.OptionUids.Contains(fairy.UID))
                        gw.AnswerAt(0, fairy.UID);
                    else if (r.OptionUids.Count > 0) gw.AnswerAt(0, r.OptionUids[0]);
                    else gw.AnswerAt(0, "");
                }
                Assert.AreEqual(1, g.StackManager.Entries.Count,
                    $"★成功路径恰好入栈一次（本次窗序：{string.Join(" → ", kinds)}）");
                JzWmFixture.Settle(g);
                Assert.AreEqual(1, BlackBlades(), "结算后放置了 1 个黑刀标志");
            }
            finally { g.SetInputGateway(null); }
        }

        /// <summary>
        /// 【JZ021·2026-11-27 反馈核查】牺牲代价的**开窗形态**与**取消恢复**。
        ///
        /// 断点（方案三）：服务端把单角色牺牲发成 `SelectActivationCost`，客户端
        /// `OpenOnlineActivationCostWindow` 一律渲染"一列文字按钮"，绕过统一候选分流
        /// （`CardPickChannel.Decide` / `PresentPick`）⇒ 玩家看不到卡、点不到场上那张角色。
        ///
        /// 本轮做法：服务端加**结构化标记** `ChoiceRequest.PickIsSacrifice`（不靠 `Prompt` 文案猜），
        /// 客户端据此把候选交给统一分流：全部可在场点选 ⇒ CAT1（`FieldSingle` 场上高亮），
        /// 混入折叠形态（结附于卡的附属、资产…）⇒ CAT2（`CardGridWindow` 卡面网格）。
        /// 回包形状与旧窗一致（`SelectedUid` / `Cancelled`），服务端权威复检不需要分叉。
        ///
        /// 判别力：删掉 `PickIsSacrifice` 的赋值 ⇒ 本用例第一段红；
        /// 候选不过滤 ⇒ 非仙灵/敌方/暗藏 三段红。
        /// </summary>
        [Scenario("SCN-JZ021-SACRIFICE-CAT-SPLIT")]
        public void TestJZ021_牺牲候选走CAT1或CAT2且取消后恢复操作()
        {
            var (g, tattoo, eff, fairy) = Setup();
            string area = JzFix20261124.Area(g, 0);

            // 反例候选：本方非仙灵、敌方仙灵、本方暗藏者仙灵 —— 三者都不得进候选
            var nonFairy = g.CardManager.CreateCardInstance(JzWmFixture.Probe("jzfix_human2", "人类"), 1);
            g.ZoneManager.MoveToArea(nonFairy, area, 1);
            var enemyFairy = g.CardManager.CreateCardInstance(JzWmFixture.Probe("jzfix_enemy_fairy", "仙灵"), 2);
            g.ZoneManager.MoveToArea(enemyFairy, area, 2);
            var covertFairy = g.CardManager.CreateCardInstance(JzWmFixture.Probe("jzfix_covert_fairy", "仙灵"), 1);
            g.ZoneManager.MoveToArea(covertFairy, area, 1);
            covertFairy.SetCovert(true);

            var gw = TestGateway.InstallAny(g, new PendingGateway());
            try
            {
                // ---------- ① 请求形态：结构化标记 + 候选集合 ----------
                _ = g.TurnManager.ActivateAbilityWithChoicesAsync(1, tattoo.UID, eff.EffectId, null, -1);
                var targetReq = gw.PendingRequestAt(0);
                Assert.IsNotNull(targetReq, "先问卡目标");
                gw.AnswerAt(0, targetReq.OptionUids[0]);

                var costReq = gw.PendingRequestAt(0);
                Assert.IsNotNull(costReq, "选完目标应接着问牺牲代价");
                Assert.AreEqual(ChoiceRequest.Kind.SelectActivationCost, costReq.RequestKind, "代价窗＝激活代价通道");
                Assert.IsTrue(costReq.PickIsSacrifice,
                    "★服务端必须**结构化**声明『这是选牺牲卡』（客户端不得靠 Prompt 文案猜）");
                Assert.IsTrue(costReq.OptionUids.Contains(fairy.UID), "法定仙灵角色在候选里");
                Assert.IsFalse(costReq.OptionUids.Contains(nonFairy.UID), "非仙灵不进候选");
                Assert.IsFalse(costReq.OptionUids.Contains(enemyFairy.UID), "敌方角色不进候选");
                Assert.IsFalse(costReq.OptionUids.Contains(covertFairy.UID), "暗藏者不进候选（AllowCovert=false）");

                // ---------- ② 形态分流：全部可点 ⇒ CAT1；混入折叠 ⇒ CAT2 ----------
                var cards = new List<CardInstance>();
                foreach (var uid in costReq.OptionUids)
                {
                    var inst = g.CardManager.GetInstance(uid);
                    if (inst != null) cards.Add(inst);
                }
                Assert.IsTrue(cards.Count > 0, "前置：客户端能解析出候选实例");
                Assert.AreEqual(PickPresentation.FieldSingle,
                    CardPickChannel.Decide(cards, 1, multiSelect: false),
                    "★候选全在争夺区 ⇒ CAT1（场上高亮 + 点一张即提交），不是文字按钮列");

                // 折叠形态（结附于角色的附属）⇒ 场上点不到 ⇒ 整单必须转 CAT2
                var attached = g.CardManager.CreateCardInstance(JzWmFixture.Probe("jzfix_attach", ""), 1);
                g.ZoneManager.AttachAndRegister(attached, nonFairy);
                var mixed = new List<CardInstance>(cards) { attached };
                Assert.AreEqual(PickPresentation.CardGridWindow,
                    CardPickChannel.Decide(mixed, 1, multiSelect: false),
                    "★混入折叠候选 ⇒ CAT2 卡面网格窗（否则那张卡玩家点不到）");

                // ---------- ③ 取消：不付任何代价，且下一次合法动作可提交 ----------
                gw.AnswerAt(0, "");
                Assert.IsFalse(g.TurnManager.IsAtomicLocked, "★取消后释放本次持锁");
                Assert.AreEqual(0, g.TurnManager.AtomicSectionDepth, "★原子分段归零");
                Assert.AreEqual(0, g.TurnManager.DecisionHoldDepth, "★决策持锁归零");
                Assert.IsFalse(tattoo.IsTapped, "★没有横置（代价未付）");
                Assert.AreEqual(CardZone.AreaZone, fairy.CurrentZone, "★没有牺牲");
                Assert.IsTrue(g.StackManager.IsEmpty, "★没有入栈");

                // ---------- ④ 再次发动成功：只付一次、只入栈一次 ----------
                _ = g.TurnManager.ActivateAbilityWithChoicesAsync(1, tattoo.UID, eff.EffectId, null, -1);
                var t2 = gw.PendingRequestAt(0);
                Assert.IsNotNull(t2, "重开后仍能问目标（说明本地模态没卡死）");
                gw.AnswerAt(0, t2.OptionUids[0]);
                var c2 = gw.PendingRequestAt(0);
                Assert.IsNotNull(c2, "重开后仍能问牺牲代价");
                gw.AnswerAt(0, fairy.UID);

                Assert.AreEqual(1, g.StackManager.Entries.Count, "★成功路径恰好入栈一次（没有重复付费）");
                Assert.AreEqual(CardZone.Graveyard, fairy.CurrentZone, "牺牲代价在入堆叠前付清");
                Assert.IsTrue(tattoo.IsTapped, "横置代价已付");
                JzWmFixture.Settle(g);
                int blades = JzFix20261124.InArea(g, area)
                    .Sum(c => c.Counters.TryGetValue("黑刀", out var n) ? n : 0);
                Assert.AreEqual(1, blades, "结算后恰好放置 1 个黑刀标志");
            }
            finally { g.SetInputGateway(null); }
        }
    }
}
