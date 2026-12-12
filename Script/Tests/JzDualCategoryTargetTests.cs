using System.Collections.Generic;
using System.Linq;
using Godot;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【2026-11-27·JZ072/JZ073 用户实测】
    /// 「稻荷神社童子」「道祖神」的 `CategoryFlag = 5`＝**角色|附属**（原脚本就是这样声明的），
    /// 卡文又写「结附于目标地区」⇒ 场上它们住在**附属区**、显示「附属」角标。
    ///
    /// 用户口径：这类卡要**同时**被"影响角色的效果"与"影响附属的效果"取为目标；
    /// 实测两条都不行（"UI 上无法选择、点击无反馈"）。
    ///
    /// 根因：`MapInstanceToTargetKind` 是**单值**粗筛映射，`IsAttached` 分支只给一个答案
    /// （区域附属 → 附属）。于是"目标角色"的取目标枚举 / 打出目标 / 群体集合全把这张卡过滤掉。
    ///
    /// 修法：`CardManager.AcceptsTargetKind(inst, kind)` —— 互斥映射命中 **或** 双类别地区附属的
    /// **双资格放宽**，凡是"按大类比较"的判据都改读它（取目标 / 打出目标 / 群体 / 结算复检同解）。
    /// 本套件锁住"两侧都认"，防止将来有人把某一侧改回单值比较。
    /// </summary>
    public class JzDualCategoryTargetTests : TestRunner
    {
        private static PlayerCardData Load(string uid) => JzWmFixture.Load("JZ", uid);

        [Scenario("SCN-JZ-AREA-ATTACHMENT-PAID-REVEAL")]
        public void TestJZ072和073_潜伏后付费现身并恢复地区结附()
        {
            foreach (string uid in new[] { "JZ072_daoheshenshetongzi", "JZ073_daozushen" })
            {
                var game = JzWmFixture.Game();
                var template = Load(uid);
                string area = JzWmFixture.Area(game);
                game.AreaManager.AddPowerMark(area, 1, 2);
                var card = AttachToArea(game, template);
                card.SetCovert(true);
                card.SetTapped(true);
                BtFixture.Action(game);
                foreach (var requirement in template.ColorLoyaltyRequirements)
                    for (int i = 0; i < requirement.Amount; i++)
                        JzWmFixture.Asset(game, 1, requirement.Color);
                game.PlayerManager.GrantTemporaryMana(1, 10);
                int mana = game.PlayerManager.GetAvailableMana(1);

                game.TurnManager.PriorityPlayerId = 2;
                Assert.IsFalse(game.PlayerActionService.RevealCovert(2, card.UID), "对手不能支付并现身");
                Assert.IsTrue(card.IsCovert);
                game.TurnManager.PriorityPlayerId = 1;

                string landing = area;
                if (template.UID.StartsWith("JZ073_", System.StringComparison.Ordinal))
                {
                    var areas = game.AreaManager.GetOrderedAreaUids();
                    int seed = Enumerable.Range(1, 100).First(n => new Script.Game.SeededRandomSource(n).Next(areas.Count) == 1);
                    game.TurnManager.SetRandomSource(new Script.Game.SeededRandomSource(seed));
                    card.Grant("Keyword", "混乱", 1);
                    landing = areas[1];
                    game.AreaManager.AddPowerMark(landing, 1, 3);
                }
                Assert.IsTrue(game.PlayerActionService.RevealCovert(1, card.UID), "地区双类别暗藏者可付费现身");
                Assert.AreEqual(mana - template.Cost, game.PlayerManager.GetAvailableMana(1));
                Assert.AreEqual(CardZone.Stack, card.CurrentZone);
                Assert.AreEqual((int)ResolveKind.AmbushRevealAreaAttachment, game.StackManager.ToSnapshot().Single().Kind);
                JzWmFixture.Settle(game);

                Assert.AreEqual(CardZone.AttachedZone, card.CurrentZone);
                Assert.AreEqual(landing, card.ZoneDetailId);
                Assert.IsFalse(card.IsCovert);
                Assert.IsTrue(card.IsTapped);
                Assert.IsNull(card.AttachedTo);
                Assert.IsTrue(CardManager.AcceptsTargetKind(card, TargetKind.Character));
                Assert.IsTrue(CardManager.AcceptsTargetKind(card, TargetKind.Attachment));
                Assert.IsFalse(game.TurnManager.IsAtomicLocked);
            }
        }

        [Scenario("SCN-DQ004-COVERT-ATTACHMENT-TARGET-PRIVACY")]
        public void TestDQ004_地区双类别潜伏后只接受明确包含暗藏者的目标()
        {
            foreach (string uid in new[] { "JZ072_daoheshenshetongzi", "JZ073_daozushen" })
            {
                var g = JzWmFixture.Game();
                string area = JzWmFixture.Area(g);
                g.AreaManager.AddPowerMark(area, 1, 2);
                var child = AttachToArea(g, Load(uid));
                var regular = JzWmFixture.Field(g, JzWmFixture.Probe("ordinary"));
                var source = BtFixture.Hand(g, "LC028_xingxun", 2);
                var ritual = BtFixture.Hand(g, "JZ036_xueji", 2);
                Assert.IsTrue(g.CardManager.IsLegalPlayTarget(ritual, child));
                Assert.IsFalse(g.CardManager.IsLegalPlayTarget(source, child));
                regular.SetCovert(true);
                child.SetCovert(true);
                Assert.AreEqual(2, g.ZoneManager.ShuffleCovertInArea(area, 1, new WmFeedbackD5Tests.FixedShuffleRng()));
                Assert.IsFalse(g.CardManager.IsLegalPlayTarget(ritual, child));
                Assert.IsTrue(g.CardManager.IsLegalPlayTarget(source, child));
                void Check(TargetKind kind, bool includeCovert, bool allowed)
                {
                    var spec = new TargetSpec { Kind = kind, IncludeCovert = includeCovert, MassMode = MassMode.AllInArea };
                    var rule = TargetRule.Make(kind);
                    rule.IncludeCovert = includeCovert;
                    Assert.AreEqual(allowed, CardManager.MatchesRule(rule, child, 2));
                    Assert.AreEqual(allowed, TargetValidity.KindAccepts(spec, child));
                    var trigger = g.TurnManager.GetTargetUidsForSpec(spec, source);
                    var candidates = TargetZonePool.CollectUnified(spec, 2, g.CardManager, g.ZoneManager, g.PlayerManager, area, source);
                    var group = MassTargetPool.Collect(new EffectData { Target = spec }, source, area, g.ZoneManager);
                    foreach (var card in new[] { child, regular })
                    {
                        Assert.AreEqual(allowed, trigger.Contains(card.UID));
                        Assert.AreEqual(allowed, candidates.Contains(card));
                        Assert.AreEqual(allowed, group.Contains(card));
                    }
                    if (!allowed) return;
                    Assert.IsTrue(trigger.IndexOf(child.UID) < trigger.IndexOf(regular.UID));
                    Assert.IsTrue(candidates.IndexOf(child) < candidates.IndexOf(regular));
                }
                Check(TargetKind.Character, false, false);
                Check(TargetKind.Attachment, false, false);
                Check(TargetKind.Character, true, true);
                Check(TargetKind.Covert, false, true);
            }
        }

        [Scenario("SCN-JZ073-PAID-REVEAL-ZERO-DEFENSE")]
        public void TestJZ073_零势力时成功入栈并在现身落地后才判死()
        {
            var game = JzWmFixture.Game();
            string area = JzWmFixture.Area(game);
            game.AreaManager.AddPowerMark(area, 1, 2);
            var template = Load("JZ073_daozushen");
            var card = AttachToArea(game, template);
            card.SetCovert(true);
            game.AreaManager.RemovePowerMark(area, 1, 2);
            BtFixture.Action(game);
            foreach (var requirement in template.ColorLoyaltyRequirements)
                for (int i = 0; i < requirement.Amount; i++)
                    JzWmFixture.Asset(game, 1, requirement.Color);
            game.PlayerManager.GrantTemporaryMana(1, 10);
            int deaths = 0;
            game.CardManager.OnCardDied += dead => { if (dead == card) deaths++; };

            Assert.IsTrue(game.PlayerActionService.RevealCovert(1, card.UID));
            Assert.AreEqual(CardZone.Stack, card.CurrentZone);
            Assert.AreEqual(0, deaths, "付费入栈不能在旧地区先按正面防御判死");
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Graveyard, card.CurrentZone);
            Assert.IsFalse(card.IsAttached, "落地即离场的牌在墓地不能保留结附标记");
            Assert.AreEqual(1, deaths, "落地后的零防御正常判死一次");
        }

        [Scenario("SCN-JZ-AREA-ATTACHMENT-COVERT-MARKER")]
        [Scenario("SCN-JC-ADMIT-063-LATENT")]
        public void TestJZ072和073_公开阻止手牌派遣但场上潜伏后隐藏身份角标()
        {
            foreach (string uid in new[] { "JZ072_daoheshenshetongzi", "JZ073_daozushen" })
            {
                var game = JzWmFixture.Game();
                var template = Load(uid);
                var hand = BtFixture.Hand(game, uid);
                Assert.IsFalse(game.TurnManager.CanDeployCovert(hand), "公开牌不得从手牌派遣");

                game.AreaManager.AddPowerMark(JzWmFixture.Area(game), 1, 2);
                var attached = AttachToArea(game, template);
                JzWmFixture.Settle(game);
                var view = new Control();
                try
                {
                    Script.UI.CardRoleMarker.ApplyFor(attached, view);
                    Assert.IsNotNull(view.GetNodeOrNull<Panel>("__CardRoleMarker"), "正面地区附属有角标");

                    BtFixture.Action(game);
                    var spell = BtFixture.Hand(game, "JC063_jingchezhuibu");
                    foreach (var requirement in spell.PlayerTemplate.ColorLoyaltyRequirements)
                        for (int i = 0; i < requirement.Amount; i++)
                            JzWmFixture.Asset(game, 1, requirement.Color);
                    game.PlayerManager.GrantTemporaryMana(1, 10);
                    Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID, targetCardUid: attached.UID, modeIndex: 0),
                        "地区附属仍有角色资格，能被潜伏效果取目标");
                    JzWmFixture.Settle(game);
                    Assert.IsTrue(attached.IsCovert, "公开只限制手牌派遣，仍可被效果潜伏");
                    var projected = global::ZoneManager.ProjectCard(attached, attached.CurrentZone, 2);
                    Assert.IsTrue(projected.IsCovert, "对手同步也读取背面状态");
                    Script.UI.CardRoleMarker.ApplyFor(attached, view);
                    Assert.IsTrue(view.GetNodeOrNull<Panel>("__CardRoleMarker")?.Visible != true,
                        "潜伏后客户端角标必须隐藏");
                }
                finally
                {
                    view.Free();
                }
            }
        }

        /// <summary>把一张牌按"结附于目标地区"放上场（`AttachedTo == null`＝地区附属）。</summary>
        private static CardInstance AttachToArea(GameInitializer g, PlayerCardData t, int pid = 1, int area = 0)
        {
            var inst = g.CardManager.CreateCardInstance(t, pid);
            // `AttachAndRegister(att, host:null, …)` 才是"结附落地"的生产单点（会补 `IsAttached` 与持续注册）；
            // 直接 `MoveToAttachedZone` 只挪区、不置 `IsAttached`，会把实例造得不伦不类。
            g.ZoneManager.AttachAndRegister(inst, null, JzWmFixture.Area(g, area));
            return inst;
        }

        [Scenario("SCN-JC063-LATENT-ATTACHED-CHARACTER")]
        [Scenario("SCN-JC-ADMIT-063-LATENT")]
        public void TestJC063_附属形态空鸣御守潜伏后解除结附并移入同地区争夺区()
        {
            var game = BtFixture.Game();
            var host = JzWmFixture.Field(game, JzWmFixture.Probe("jc063_host"), 2, 1);
            var guard = BtFixture.Hand(game, "JC121_kongmingyushou", 2);
            game.ZoneManager.AttachAndRegister(guard, host);
            JzWmFixture.Settle(game);
            Assert.IsTrue(CardManager.IsAttachedCharacterQualified(guard));
            var spell = BtFixture.Hand(game, "JC063_jingchezhuibu");
            Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID, targetCardUid: guard.UID, modeIndex: 0));
            Assert.AreEqual(CardZone.AttachedZone, guard.CurrentZone);
            JzWmFixture.Settle(game);
            Assert.IsTrue(guard.IsCovert);
            Assert.AreEqual(CardZone.AreaZone, guard.CurrentZone);
            Assert.AreEqual(host.ZoneDetailId, guard.ZoneDetailId);
            Assert.AreEqual(2, guard.ControllerId);
            Assert.IsNull(guard.AttachedTo);
            Assert.IsFalse(guard.IsAttached || host.AttachedCards.Contains(guard));
            Assert.IsTrue(game.ZoneManager.GetZoneCards(CardZone.AreaZone, 2).Contains(guard));
            Assert.IsFalse(game.ZoneManager.GetZoneCards(CardZone.AttachedZone, 2).Contains(guard));
        }

        /// <summary>取目标阶段的评估上下文（与 `TargetZonePool.Matches` 同一入口）。</summary>
        private static (bool valid, TargetLossReason reason) Evaluate(TargetSpec spec, CardInstance target,
            CardInstance source, GameInitializer g)
            => TargetValidity.Evaluate(spec, target,
                TargetEvaluationContext.Selection(source, g.PlayerManager, source?.ControllerId ?? 1));

        [Scenario("SCN-JZ072-DUAL-KIND-IDENTITY")]
        public void TestJZ072_结附于地区后角色与附属两个大类都认()
        {
            var g = JzWmFixture.Game();
            var inst = AttachToArea(g, Load("JZ072_daoheshenshetongzi"));

            Assert.IsTrue(inst.IsAttached, "前置：真的在附属区");
            Assert.IsNull(inst.AttachedTo, "前置：结附于**地区**（无宿主）");
            Assert.AreEqual(CardZone.AttachedZone, inst.CurrentZone, "前置：物理位置在附属区");

            Assert.AreEqual(TargetKind.Character, CardManager.MapInstanceToTargetKind(inst),
                "★粗筛映射按**角色**（卡面类别含角色；单值映射只能给一个答案）");
            Assert.IsTrue(CardManager.AcceptsTargetKind(inst, TargetKind.Character),
                "★角色类效果必须能认它为角色目标");
            Assert.IsTrue(CardManager.AcceptsTargetKind(inst, TargetKind.Attachment),
                "★附属类效果也必须能认它为附属目标（双资格，用户口径）");

            var source = JzWmFixture.Field(g, JzWmFixture.Probe("source"));
            Assert.IsTrue(Evaluate(new TargetSpec { Kind = TargetKind.Character }, inst, source, g).valid,
                "★「目标角色」的合法性判定必须通过");
            Assert.IsTrue(Evaluate(new TargetSpec { Kind = TargetKind.Attachment }, inst, source, g).valid,
                "★「目标附属」的合法性判定必须通过");
        }

        [Scenario("SCN-JZ073-DUAL-KIND-IDENTITY")]
        public void TestJZ073_道祖神同样双资格()
        {
            var g = JzWmFixture.Game();
            // 道祖神「防御力＝所结附地区上的本方势力标志数量」⇒ 0 个标志时防御 0，落地即被状态检查送墓地。
            // 真实对局里它总是落在已有势力的地区，这里补一个本方势力标志还原同样场景。
            g.AreaManager.AddPowerMark(JzWmFixture.Area(g), 1, 1);
            var inst = AttachToArea(g, Load("JZ073_daozushen"));
            Assert.AreEqual(CardZone.AttachedZone, inst.CurrentZone, "前置：道祖神仍在场（未被状态检查送墓）");
            var source = JzWmFixture.Field(g, JzWmFixture.Probe("source"));

            Assert.IsTrue(CardManager.AcceptsTargetKind(inst, TargetKind.Character),
                $"道祖神＝角色目标（区={inst.CurrentZone} IsAttached={inst.IsAttached} 宿主={(inst.AttachedTo == null ? "null" : inst.AttachedTo.UID)} "
                + $"类别={inst.PlayerTemplate?.CategoryFlag} 映射={CardManager.MapInstanceToTargetKind(inst)}）");
            Assert.IsTrue(CardManager.AcceptsTargetKind(inst, TargetKind.Attachment), "道祖神＝附属目标");
            Assert.IsTrue(Evaluate(new TargetSpec { Kind = TargetKind.Character }, inst, source, g).valid,
                "★角色侧判定通过");
            Assert.IsTrue(Evaluate(new TargetSpec { Kind = TargetKind.Attachment }, inst, source, g).valid,
                "★附属侧判定通过");
        }

        /// <summary>
        /// 取目标候选（可发动性 / 客户端高亮共用 `CollectUnified`）必须包含它 ——
        /// 这一半是用户说的"UI 上无法选择、点击无反馈"：候选里没有它，就不高亮，点了自然没反应。
        /// </summary>
        [Scenario("SCN-JZ072-CANDIDATE-INCLUDED")]
        public void TestJZ072_角色候选与附属候选都包含它()
        {
            var g = JzWmFixture.Game();
            var inst = AttachToArea(g, Load("JZ072_daoheshenshetongzi"));
            var source = JzWmFixture.Field(g, JzWmFixture.Probe("source"));

            var asCharacter = TargetZonePool.CollectUnified(
                new TargetSpec { Kind = TargetKind.Character }, source.ControllerId,
                g.CardManager, g.ZoneManager, g.PlayerManager, null, source);
            Assert.IsTrue(asCharacter.Contains(inst), "★「目标角色」的候选池必须包含这张地区附属");

            var asAttachment = TargetZonePool.CollectUnified(
                new TargetSpec { Kind = TargetKind.Attachment }, source.ControllerId,
                g.CardManager, g.ZoneManager, g.PlayerManager, null, source);
            Assert.IsTrue(asAttachment.Contains(inst), "★「目标附属」的候选池必须包含它");
        }

        /// <summary>
        /// 【2026-11-28·用户第二轮实测】**真实触发取目标**的候选也必须包含它 ——
        /// 这一条锁的是 `TurnManager.GetTargetUidsForSpec` 的**主分支**（非 pile 声明）。
        ///
        /// 为什么单开一条：2026-11-27 那次只给 `AppendAreaZoneCandidates` 补了附属区枚举，
        /// 而它只被「K14 非争夺区声明」（`Kind` 命中墓地/手牌/资产/附属/秘社/封印）调用；
        /// `Kind=Character` 这类纯争夺区声明走主分支，那里的循环只扫 `GetAreaInstancesBySlot`
        /// （争夺区），从来没有附属区补充 ⇒ 服务端下发的 `OptionUids` 少一张 ⇒ 客户端不高亮、点击无反馈。
        ///
        /// 用 JZ063 噬想兽做真实路径：进场触发「横置本地区上具有黑眼/白眼图标的目标角色」，
        /// 道祖神 `Investigation=1`（＝黑眼）且结附于同一地区 ⇒ 必须是候选。
        /// </summary>
        [Scenario("SCN-JZ073-TRIGGER-TARGET-CANDIDATE")]
        public void TestJZ073_触发取目标候选必须包含结附于本地区的道祖神()
        {
            var g = JzWmFixture.Game();
            g.AreaManager.AddPowerMark(JzWmFixture.Area(g), 1, 1);   // 道祖神防御＝地区本方势力标志数，否则落地即死
            var dao = AttachToArea(g, Load("JZ073_daozushen"));
            Assert.AreEqual(CardZone.AttachedZone, dao.CurrentZone, "前置：道祖神结附在场");
            // 对照：同地区的普通角色（无黑眼/白眼）⇒ 必须被卡文的「实际图标」过滤剔除。
            // 这一半锁的是用户本轮同时报的第二个缺陷："JZ063 目标无过滤"——
            // `TargetSpec.Filter` 写了但没设 `StructuredFilter` ⇒ `MatchesPileFilter` 直接放行（争夺区目标保持旧行为）。
            var plain = JzWmFixture.Field(g, JzWmFixture.Probe("plain_no_eye"));

            var beast = JzBatchMFixture.Hand(g, JzBatchMFixture.Load("JZ063"));
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            Assert.IsTrue(g.TurnManager.PlayCard(1, beast.UID, dao.ZoneDetailId), "噬想兽打在本地区");
            JzWmFixture.Invoke(g, "ResolveStackTop");
            Assert.AreEqual(1, gw.PendingCount, "真实等待进场目标");

            var opts = gw.PendingRequestAt(0).OptionUids;
            Assert.IsTrue(opts.Contains(dao.UID),
                $"★触发取目标候选必须含结附于本地区的道祖神（当前 {opts.Count} 张：{string.Join(",", opts)}）");
            Assert.IsFalse(opts.Contains(plain.UID),
                "★无眼图标的角色必须被「实际图标:黑眼,白眼」剔除（卡文限定，不是无过滤）");
        }

        /// <summary>群体集合（"所有角色"类）同样要覆盖它，否则"影响角色的效果"对它是静默漏掉。</summary>
        [Scenario("SCN-JZ072-MASS-INCLUDED")]
        public void TestJZ072_群体角色集合包含它()
        {
            var g = JzWmFixture.Game();
            var inst = AttachToArea(g, Load("JZ072_daoheshenshetongzi"));
            var normal = JzWmFixture.Field(g, JzWmFixture.Probe("normal"));

            Assert.IsTrue(MassTargetPool.Matches(new TargetSpec { Kind = TargetKind.Character }, inst, 1,
                g.PlayerManager, isTargeting: false), "★「所有角色」集合必须含这张地区附属");
            Assert.IsTrue(MassTargetPool.Matches(new TargetSpec { Kind = TargetKind.Character }, normal, 1,
                g.PlayerManager, isTargeting: false), "对照：普通角色照常在集合内（别只放行新分支）");
        }

        /// <summary>打出取目标（拖到这张卡上）两边都要放行：`IsLegalPlayTarget` 是客户端拖拽与服务端校验的共用判据。</summary>
        [Scenario("SCN-JZ072-PLAY-TARGET-BOTH")]
        public void TestJZ072_打出取目标时角色卡与附属卡都放行()
        {
            var g = JzWmFixture.Game();
            var inst = AttachToArea(g, Load("JZ072_daoheshenshetongzi"));

            var asChar = ProbeInHand(g, "probe_char_target", TargetKind.Character);
            var asAttach = ProbeInHand(g, "probe_attach_target", TargetKind.Attachment);
            var golem = JzWmFixture.Field(g, JzWmFixture.Probe("plain_character"));

            Assert.IsTrue(g.CardManager.IsLegalPlayTarget(asChar, inst),
                "★「目标角色」的卡必须能把这张地区附属当作打出目标（用户实测的失败点）");
            Assert.IsTrue(g.CardManager.IsLegalPlayTarget(asAttach, inst),
                "★「目标附属」的卡必须照常放行");
            Assert.IsTrue(g.CardManager.IsLegalPlayTarget(asChar, golem),
                "对照：普通角色仍可被「目标角色」指定（双资格放宽不能把正常路径改坏）");
            Assert.IsFalse(g.CardManager.IsLegalPlayTarget(asAttach, golem),
                "对照：普通角色**不是**附属（放宽只针对双类别地区附属）");
        }

        /// <summary>造一张"只需选某一大类目标"的探针打出卡放进手牌（事务卡路径最干净，不牵扯结附限制）。</summary>
        private static CardInstance ProbeInHand(GameInitializer g, string uid, TargetKind kind)
        {
            var t = new PlayerCardData
            {
                UID = uid, CardName = uid, Cost = 0,
                CategoryFlag = CardCategory.Sorcery, _effectsInjected = true,
            };
            t.TargetRules.Add(TargetRule.Make(kind));
            var inst = g.CardManager.CreateCardInstance(t, 1);
            g.ZoneManager.MoveToHand(inst, 1);
            return inst;
        }
    }
}
