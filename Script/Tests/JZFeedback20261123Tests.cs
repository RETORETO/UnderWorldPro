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
    /// <summary>
    /// 【2026-11-23 JZ 反馈】卡文十问（卡文优先复核清单）＋ 五张卡新增反馈的**修复验收**用例。
    ///
    /// 覆盖：
    ///  · JZ-T01 JZ019 阿卡迪亚之桥：移动被静态/禁入拒绝 ⇒ 「然后若仙灵」段不得授予【黑刀】；
    ///  · JZ-T02 JZ061 暗夜访客：公开展示必须**先于**迁区（`CardRevealed` 事件发生时牌仍在牌库）；
    ///  · JZ-T03 JZ002 西姆斯教授：「空间**法术**牌」＝两段 AND（正例 JZ006、反例 JZ004 法器）；
    ///  · JZ-RF01 JZ017 月华独角兽：两条现身路径（付费现身 / 效果现身）都要吃「迟缓」横置；
    ///  · JZ-RF02 JZ034＋JZ036 血祭：**原子锁期间收集的触发一次性推送**（三笔死亡 ⇒ 一个排序窗三条候选）；
    ///  · JZ-RF03 地区时间标志：模型取数 + 快照下行 + 地区卡角标（含与毁灭/势力角标互不重叠）；
    ///  · JZ-RF04 血祭混合目标：同一窗呈现合法卡与合法地区（判据 + 窗内地区格可选）；
    ///  · JZ-RF05 JZ043 武装市民：无标志分支把标志放在**目标**上（来源自身为 0）；
    ///  · JZ-RF06 JZ045 警用直升机：封印宿主（`IsSealed`）不得阻断卡上标志写入，且按净增量记账。
    ///
    /// 编排口径：真实卡模板 + 真实引擎 + 真实结算入口（`MoveToArea` / `PlayCard` / `ResolveEffect`）；
    /// 决策一律经 `ChoiceProbe`（已完成的 Task，`await` 链同步跑完），不伪造窗口。
    /// </summary>
    public class JZFeedback20261123Tests : TestRunner
    {
        private static PlayerCardData Load(string pack, string uid) => JzWmFixture.Load(pack, uid);

        private static GameInitializer NewGame(int areas, out List<string> areaUids)
        {
            var g = new GameInitializer { DebugSeed = 20261123 };
            g.InitializeAll();
            g.StartMatch();
            g.PlayerActionService.SetupInitialAreas(areas);
            g.TurnManager.SetTriggerView(new EnterAllTriggerView());
            areaUids = g.AreaManager.GetOrderedAreaUids();
            Assert.IsTrue(areaUids.Count >= areas, $"应建立 {areas} 个地区（实际 {areaUids.Count}）");
            return g;
        }

        /// <summary>自答：排序窗全收；选目标/选牌取第一个合法候选；模式取第一个；其余取消（fail-closed）。</summary>
        private static ChoiceResult AutoAnswer(ChoiceRequest req)
        {
            var res = new ChoiceResult { RequestId = req.RequestId };
            switch (req.RequestKind)
            {
                case ChoiceRequest.Kind.SelectTriggerOrder:
                    for (int i = 0; i < req.OptionUids.Count; i++) res.SelectedIndices.Add(i);
                    break;
                case ChoiceRequest.Kind.SelectEffectMode:
                    res.SelectedIndices.Add(0);
                    break;
                case ChoiceRequest.Kind.SelectTarget:
                case ChoiceRequest.Kind.SelectHandCard:
                case ChoiceRequest.Kind.SelectDeckCard:
                    res.SelectedUid = req.OptionUids.Count > 0 ? req.OptionUids[0] : null;
                    if (string.IsNullOrEmpty(res.SelectedUid)) res.Cancelled = true;
                    break;
                case ChoiceRequest.Kind.SelectHandCards:
                    for (int i = 0; i < req.OptionUids.Count; i++) res.SelectedUids.Add(req.OptionUids[i]);
                    break;
                default:
                    res.Cancelled = true;
                    break;
            }
            return res;
        }

        private static ChoiceProbe Attach(GameInitializer g, System.Func<ChoiceRequest, ChoiceResult> answer = null)
        {
            var probe = new ChoiceProbe(null, g.EffectEngine) { Answer = answer ?? AutoAnswer };
            g.SetInputGateway(probe);
            return probe;
        }

        private static int Counters(CardInstance c, string marker)
            => c != null && c.Counters.TryGetValue(marker, out var n) ? n : 0;

        // ============================================================
        // JZ-RF02 · 原子锁＝触发收集批次（血祭支付期三笔死亡 ⇒ 一个排序窗）
        // ============================================================
        /// <summary>
        /// 用户口径（2026-11-23）：「原子锁结束后所有锁期间收集到的触发效果应**一次性全部推送**，不分多次推送」。
        ///
        /// 复现形态＝JZ036 血祭的 `ExtraCostKind.SacrificeMany` 支付循环（逐张 `ResolveDeath`）：
        /// 旧实现里第一笔死亡当场就派发了一个排序阶段，后续死亡只能进**下一个**待派批次
        /// ⇒ 同一个支付动作的触发被拆成多个排序窗（用户实测）。
        ///
        /// 本用例断言：
        ///  · 三笔牺牲**都真的发生**（各自独立死亡、进墓地）；
        ///  · 支付提交 + 血祭入栈 + 打出锁收尾之后，JZ034 的触发排序窗**只有一个**
        ///    且该窗**一次列出三条候选**（`OptionCount == 3`）；
        ///  · 排序后三条全部入栈（顺序由玩家给）。
        /// </summary>
        [Scenario("SCN-JZ036-RF02-ONE-TRIGGER-BATCH")]
        public void TestRF02_血祭支付期三笔死亡只开一个排序窗()
        {
            var g = NewGame(4, out var areas);
            var probe = Attach(g);
            BtFixture.Action(g);
            g.PlayerManager.GrantTemporaryMana(1, 20);
            JzWmFixture.Asset(g, 1, CardColor.Red);   // 血祭【红色】1：忠诚来自资产区

            // ① 观察者：JZ034 主祭（死亡触发→在**已毁灭地区**上放势力标志）。
            //    先用一张替身吃掉它自己的进场触发（牺牲另一个角色 + 毁灭本地区），换来"已毁灭地区"。
            var dummy = JzWmFixture.Field(g, JzWmFixture.Probe("jz034-dummy"), 1, 0);
            var priest = JzWmFixture.Field(g, Load("JZ", "JZ034_zhujiyizipapaluote"), 1, 0);
            JzWmFixture.Settle(g);
            g.AreaManager.AddDestroyMark(areas[0]);   // 保证 JZ034 的触发有合法目标地区
            probe.Records.Clear();

            // ② 三张分居不同地区的牺牲品（血祭的额外费用候选＝本方场上角色）
            var victims = new List<CardInstance>
            {
                JzWmFixture.Field(g, JzWmFixture.Probe("victim-a", "人类"), 1, 1),
                JzWmFixture.Field(g, JzWmFixture.Probe("victim-b", "人类"), 1, 2),
                JzWmFixture.Field(g, JzWmFixture.Probe("victim-c", "人类"), 1, 3),
            };
            var blood = g.CardManager.CreateCardInstance(Load("JZ", "JZ036_xueji"), 1);
            g.ZoneManager.MoveToHand(blood, 1);
            probe.Records.Clear();

            // ③ 真实打出：牺牲三张（extraRevealUids），目标＝一个地区
            Assert.IsTrue(g.PlayerActionService.PlayCard(1, blood.UID, areas[1], null,
                    null, victims.Select(v => v.UID).ToList()),
                "血祭应能打出（三张牺牲＋费用已付）");

            foreach (var v in victims)
                Assert.AreEqual(CardZone.Graveyard, v.CurrentZone, $"牺牲品 {v.UID} 必须真的死亡");

            var orderWindows = probe.Records
                .Where(r => r.Kind == ChoiceRequest.Kind.SelectTriggerOrder).ToList();
            Assert.AreEqual(1, orderWindows.Count,
                $"★支付期三笔死亡必须合并成**一个**触发排序窗（实际 {orderWindows.Count} 个：{probe}）");
            Assert.AreEqual(3, orderWindows[0].OptionCount,
                $"★同一个排序窗必须一次列出全部三条触发（实际候选 {orderWindows[0].OptionCount}）");
            Assert.IsTrue(probe.Records[0].Kind == ChoiceRequest.Kind.SelectTriggerOrder,
                "触发排序窗必须早于任何触发取目标窗（先在同一个窗里排序，再逐条取目标）");
        }

        // ============================================================
        // JZ-T01 · JZ019 阿卡迪亚之桥：移动未被提交 ⇒ 从属段不授予
        // ============================================================
        /// <summary>
        /// 卡文「将目标本方角色移动到目标地区，**然后若**该角色是仙灵，**则**其获得［黑刀］」。
        /// 移动是可能被拒绝的真实动作（`CardManager.MoveCardToArea` 的两道静止规则：
        /// 「不能移动」与 JC064 戒严的「不可移动进入本地区」），旧实现只打日志、`void` 返回
        /// ⇒ 仙灵留在原地却照样拿到【黑刀】（用户 2026-11-23 报障）。
        ///
        /// 三个断言面：正常移动照常授予；被戒严拒绝时**不授予**且留在原地区；断言的判据是
        /// 「动作结果＝NotPerformed ⇒ 阻断 ThenDependent」，不是卡侧特判。
        /// </summary>
        [Scenario("SCN-JZ019-T01-MOVE-COMMIT-DRIVES-THEN")]
        public void TestT01_JZ019移动被拒则不授予黑刀()
        {
            // —— 正例：正常移动 ⇒ 获【黑刀】
            {
                var g = NewGame(3, out var areas);
                Attach(g);
                BtFixture.Action(g);
                g.PlayerManager.GrantTemporaryMana(1, 10);
                JzWmFixture.Asset(g, 1, CardColor.Green);   // 阿卡迪亚之桥【绿色】1
                var spirit = JzWmFixture.Field(g, Load("JZ", "JZ013_mimengqiezei"), 1, 0);
                Assert.IsTrue(spirit.HasSubCategory("仙灵"), "前置：JZ013 是仙灵");
                var sorcery = g.CardManager.CreateCardInstance(Load("JZ", "JZ019_akadiyazhiqiao"), 1);
                g.ZoneManager.MoveToHand(sorcery, 1);
                Assert.IsTrue(g.PlayerActionService.PlayCard(1, sorcery.UID, areas[1], spirit.UID), "应有目标地打出");
                JzWmFixture.Settle(g);
                Assert.AreEqual(areas[1], spirit.ZoneDetailId, "正例：角色真的移动到目标地区");
                // 「获得［黑刀］」走 `Gain` 的图标通道（`Grant("Icon")`＋`Grant("Attribute")`），
                // 不是指示物（`Counters`）——判据必须用 `HasIcon`。
                Assert.IsTrue(spirit.HasIcon("黑刀"), "正例：仙灵获得［黑刀］");
            }

            // —— 反例：目标地区被 JC064 戒严拒绝 ⇒ 留在原地且**不授予**
            {
                var g = NewGame(3, out var areas);
                Attach(g);
                BtFixture.Action(g);
                g.PlayerManager.GrantTemporaryMana(1, 10);
                JzWmFixture.Asset(g, 1, CardColor.Green);   // 阿卡迪亚之桥【绿色】1
                var spirit = JzWmFixture.Field(g, Load("JZ", "JZ013_mimengqiezei"), 1, 0);
                Assert.AreEqual(areas[0], spirit.ZoneDetailId, "前置：仙灵在原地区");
                var blockade = g.CardManager.CreateCardInstance(Load("JC", "JC064_jieyan"), 1);
                // 结附于**地区**的生产路径：`MoveToArea` 会把它落成 AreaZone 的普通卡
                // （`[Z1] 不在附属区，跳过持久效果注册`），静止规则因此不生效。
                blockade.IsAttached = true;
                g.ZoneManager.MoveToAttachedZone(blockade, areas[1], 1);
                g.EffectEngine.RegisterPersistent(blockade);
                JzWmFixture.Settle(g);
                var sorcery = g.CardManager.CreateCardInstance(Load("JZ", "JZ019_akadiyazhiqiao"), 1);
                g.ZoneManager.MoveToHand(sorcery, 1);
                Assert.IsTrue(g.PlayerActionService.PlayCard(1, sorcery.UID, areas[1], spirit.UID), "牌本身仍可打出");
                JzWmFixture.Settle(g);
                Assert.AreEqual(areas[0], spirit.ZoneDetailId, "★移动被拒绝 ⇒ 角色留在原地区");
                Assert.IsFalse(spirit.HasIcon("黑刀"), "★移动没提交 ⇒ 从属段不得授予［黑刀］");
            }
        }

        [Scenario("SCN-JZ062-FORCED-MOVE-REFUSED")]
        public void TestJZ062_阿卡迪亚之桥不能强制移动幻境之茧()
        {
            var game = NewGame(2, out var areas);
            Attach(game);
            BtFixture.Action(game);
            game.PlayerManager.GrantTemporaryMana(1, 10);
            JzWmFixture.Asset(game, 1, CardColor.Green);
            var cocoon = JzWmFixture.Field(game, Load("JZ", "JZ062_huanjingzhijian"), 1, 0);
            JzWmFixture.Settle(game);
            var spell = game.CardManager.CreateCardInstance(Load("JZ", "JZ019_akadiyazhiqiao"), 1);
            game.ZoneManager.MoveToHand(spell, 1);
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, spell.UID, areas[1], cocoon.UID));
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AreaZone, cocoon.CurrentZone);
            Assert.AreEqual(areas[0], cocoon.ZoneDetailId);
            Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone);
        }

        // ============================================================
        // JZ-T02 · 展示先于迁区
        // ============================================================
        /// <summary>
        /// 卡文「…**展示该牌后**置于你的手中」（JZ061 暗夜访客；JZ028 霍瓦特·爱弗罗德与 MSJZ01
        /// 走同一条 `Search` 路径）。旧实现先摘牌库＋落地、最后才公开展示
        /// ⇒ 快照事件流里"迁区"排在"展示"之前，双端看到的是"牌先到手、再被公开"。
        ///
        /// 断言方式：订阅 `UiNotificationBus.CardRevealed`，在事件回调里记录该牌**此刻所在区**
        /// ——必须先于迁区，所以那一刻它还在**牌库**；随后才进手牌。
        /// </summary>
        [Scenario("SCN-JZ061-T02-REVEAL-BEFORE-MOVE")]
        public void TestT02_JZ061展示先于迁区()
        {
            var g = NewGame(2, out var areas);
            Attach(g);
            var bus = UiNotificationBus.Instance;
            Assert.IsNotNull(bus, "应有 UI 通知总线（GameInitializer 初始化）");

            var afterimage = g.CardManager.CreateCardInstance(Load("JZ", "JZ058_emengcanxiang"), 1);
            g.ZoneManager.MoveToDeckBottom(afterimage, 1, false);

            var visitor = JzWmFixture.Field(g, Load("JZ", "JZ061_anyefangke"), 1, 0);
            JzWmFixture.Settle(g);

            CardZone? zoneAtReveal = null;
            System.Action<CardInstance, int> onRevealed = (card, by) =>
            {
                if (card == null || card.UID != afterimage.UID) return;
                zoneAtReveal = card.CurrentZone;
            };
            bus.CardRevealed += onRevealed;
            try
            {
                // 死亡触发：真实死亡入口（JZ061 自己死）
                g.CardManager.ResolveDeath(visitor, CardManager.DeathCause.Damage);
                JzWmFixture.Settle(g);
            }
            finally
            {
                bus.CardRevealed -= onRevealed;
            }

            Assert.IsTrue(zoneAtReveal == CardZone.Deck,
                $"★公开展示必须发生在迁区之前：展示那一刻该牌仍在牌库（实际 {zoneAtReveal?.ToString() ?? "未收到展示事件"}；旧实现是先落地再展示）");            Assert.AreEqual(CardZone.Hand, afterimage.CurrentZone, "展示后置于手牌");
        }

        [Scenario("SCN-JZ061-SEARCH-ROLE-AND-EXACT-NAME")]
        public void TestJZ061_没有同名角色时不能搜到同名附属或近似名称角色()
        {
            var game = NewGame(2, out _);
            Attach(game);
            var sameNameAttachment = JzWmFixture.Probe("jz061-test-same-name");
            sameNameAttachment.CardName = "噩梦残像";
            sameNameAttachment.CategoryFlag = CardCategory.Attachment;
            var similarNameCharacter = JzWmFixture.Probe("jz061-test-similar-name");
            similarNameCharacter.CardName = "噩梦残像的倒影";
            var attachment = game.CardManager.CreateCardInstance(sameNameAttachment, 1);
            var similar = game.CardManager.CreateCardInstance(similarNameCharacter, 1);
            game.ZoneManager.MoveToDeckBottom(attachment, 1, false);
            game.ZoneManager.MoveToDeckBottom(similar, 1, false);
            var visitor = JzWmFixture.Field(game, Load("JZ", "JZ061_anyefangke"));
            game.CardManager.ResolveDeath(visitor, CardManager.DeathCause.Damage);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Deck, attachment.CurrentZone, "同名附属必须留在牌库");
            Assert.AreEqual(CardZone.Deck, similar.CurrentZone, "近似名称角色必须留在牌库");
        }

        // ============================================================
        // JZ-T03 · 空间 + 法术 双筛选
        // ============================================================
        /// <summary>
        /// JZ002 西姆斯教授「寻找一张**空间法术**牌」。只写 `子类别:空间` 会命中最真实的
        /// **JZ004 传送门**（`法器／空间`，附属），而卡文要的是 `法术／空间`（JZ006 时空浪潮）。
        /// 断言走真实 JZ002 进场检索窗：候选含 JZ006、不含 JZ004；选回 JZ006 后封印在教授身上。
        /// </summary>
        [Scenario("SCN-JZ002-T03-SPACE-SPELL-AND")]
        public void TestT03_JZ002检索同时要求空间与法术()
        {
            var g = NewGame(2, out var areas);
            var probe = Attach(g);
            var portal = g.CardManager.CreateCardInstance(Load("JZ", "JZ004_chuansongmen"), 1);
            var wave = g.CardManager.CreateCardInstance(Load("JZ", "JZ006_shikonglangchao"), 1);
            g.ZoneManager.MoveToDeckBottom(portal, 1, false);
            g.ZoneManager.MoveToDeckBottom(wave, 1, false);
            probe.Records.Clear();
            // 检索窗的候选 UID 列表只在请求本身上（`ChoiceProbe.Record` 只留数量），故在应答回调里取。
            List<string> deckCandidates = null;
            probe.Answer = req =>
            {
                var res = AutoAnswer(req);
                if (req.RequestKind == ChoiceRequest.Kind.SelectDeckCard)
                {
                    deckCandidates = req.OptionUids != null ? new List<string>(req.OptionUids) : new List<string>();
                    res.SelectedUid = wave.UID;   // 玩家选「时空浪潮」
                }
                return res;
            };

            var professor = JzWmFixture.Field(g, Load("JZ", "JZ002_ximusijiaoshou"), 1, 0);
            JzWmFixture.Settle(g);

            Assert.IsNotNull(probe.Records.FirstOrDefault(r => r.Kind == ChoiceRequest.Kind.SelectDeckCard),
                "进场检索必须开一个选牌窗");
            Assert.IsNotNull(deckCandidates, "检索窗应有候选");
            Assert.IsTrue(deckCandidates.Count > 0, "检索窗不得是空候选窗");
            Assert.IsTrue(deckCandidates.Contains(wave.UID), "正例 JZ006（法术／空间）必须在候选里");
            Assert.IsFalse(deckCandidates.Contains(portal.UID),
                "★反例 JZ004（法器／空间）不得进候选：卡文是「空间**法术**牌」＝两段 AND");
            Assert.AreEqual(CardZone.SealedZone, wave.CurrentZone, "选中的牌封印在教授身上");
            Assert.IsTrue(professor.SealedCards != null && professor.SealedCards.Contains(wave), "宿主记录该封印");
        }

        // ============================================================
        // JZ-RF01 · 两条现身路径的「迟缓」
        // ============================================================
        /// <summary>
        /// JZ017 月华独角兽②「所有本地区的【死】角色获得迟缓」（不含自身；JZ017 印刷鲜血）。
        /// 迟缓＝"该角色**横置**进场"。两条现身路径都要吃：
        ///  · **付费现身**：`ZoneManager.MoveToArea` 已在进场触发前执行迟缓，但结算分支随后
        ///    `SetTapped(revealWasTapped)` 把新状态覆写回"未横置"（旧实现）；
        ///  · **效果现身**：`CardManager.RevealCard` 原地翻正，根本不经过 `MoveToArea` ⇒ 完全没执行迟缓。
        /// </summary>
        [Scenario("SCN-JZ017-RF01-SLOW-ON-BOTH-REVEALS")]
        public void TestRF01_JZ017两条现身路径都横置()
        {
            // —— ① 付费现身
            {
                var g = NewGame(2, out var areas);
                Attach(g);
                BtFixture.Action(g);
                g.PlayerManager.GrantTemporaryMana(1, 10);
                JzWmFixture.Field(g, Load("JZ", "JZ017_yuehuadujiaoshou"), 1, 0);
                var death = DeathDomainCharacter(g, 1, areas[0]);
                Assert.IsTrue(g.PlayerActionService.DeployCovert(1, death.UID, areas[0]), "暗藏派遣应成功");
                Assert.IsFalse(death.IsTapped, "前置：暗藏时未横置（暗藏不被光环覆盖）");
                Assert.IsTrue(g.TurnManager.RevealCovert(1, death.UID), "付费现身应成功");
                JzWmFixture.Settle(g);
                Assert.AreEqual(CardZone.AreaZone, death.CurrentZone, "现身结算回到地区");
                Assert.IsTrue(death.IsTapped, "★付费现身：迟缓必须在最终状态里（不能被横置还原覆写）");
            }

            // —— ② 效果现身（CardManager.RevealCard，原地翻正）
            {
                var g = NewGame(2, out var areas);
                Attach(g);
                BtFixture.Action(g);   // 派遣暗藏是行动步骤内的动作（StartPrepare 会被拒）
                g.PlayerManager.GrantTemporaryMana(1, 10);   // 派遣/现身都要付费
                var jz017 = JzWmFixture.Field(g, Load("JZ", "JZ017_yuehuadujiaoshou"), 1, 0);
                var death = DeathDomainCharacter(g, 1, areas[0]);
                Assert.IsTrue(g.PlayerActionService.DeployCovert(1, death.UID, areas[0]), "暗藏派遣应成功");
                Assert.IsFalse(death.IsTapped, "前置：暗藏时未横置");
                g.CardManager.RevealCard(death);
                JzWmFixture.Settle(g);
                Assert.IsFalse(death.IsCovert, "应已翻正");
                Assert.IsTrue(death.IsTapped, "★效果现身：RevealCard 也必须执行迟缓（旧实现整段缺失）");
                Assert.IsNotNull(jz017, "（JZ017 提供光环）");
            }

            // —— ③ 反例：同区只有【血】角色 ⇒ 光环不覆盖，现身不横置
            {
                var g = NewGame(2, out var areas);
                Attach(g);
                BtFixture.Action(g);
                g.PlayerManager.GrantTemporaryMana(1, 10);
                JzWmFixture.Asset(g, 1, CardColor.Green);   // JZ013【绿色】1（暗藏派遣也要过忠诚）
                JzWmFixture.Field(g, Load("JZ", "JZ017_yuehuadujiaoshou"), 1, 0);
                var blood = g.CardManager.CreateCardInstance(Load("JZ", "JZ013_mimengqiezei"), 1);
                g.ZoneManager.MoveToHand(blood, 1);
                Assert.IsTrue(g.PlayerActionService.DeployCovert(1, blood.UID, areas[0]), "暗藏派遣应成功");
                g.CardManager.RevealCard(blood);
                JzWmFixture.Settle(g);
                Assert.IsFalse(blood.IsTapped, "反例：【血】领域角色不该被『本地区【死】角色获得迟缓』横置");
            }
        }

        /// <summary>【死】领域的真实角色（替身模板，仅给领域；本用例只关心"光环是否覆盖它"）。</summary>
        private static CardInstance DeathDomainCharacter(GameInitializer g, int pid, string areaUid)
        {
            var t = JzWmFixture.Probe("death-domain", "人类");
            t.Cost = 0;   // 现身要按印刷费用支付；`Cost < 0` 会被 `RevealCovert` 当作"模板异常"直接拒
            t.MagicDomains = new Godot.Collections.Array<MagicDomain> { MagicDomain.Death };
            var c = g.CardManager.CreateCardInstance(t, pid);
            g.ZoneManager.MoveToHand(c, pid);
            Assert.IsTrue(c.MagicDomains != null && c.MagicDomains.Contains(MagicDomain.Death),
                "前置：替身是【死】领域角色");
            return c;
        }

        // ============================================================
        // JZ-RF05 · JZ043 武装市民：标志落在目标，不是自身
        // ============================================================
        /// <summary>
        /// 卡文「进场触发：在本地区的**目标角色**上放置一个锁定标志。若该角色上已有锁定标志，
        /// **则改为**对其造成1点伤害」。
        /// 旧实现 `PlaceCounter` 的 `Args` 只写了两段 ⇒ 对象缺省＝**自身**（`ArgAt(action, 2, "自身")`），
        /// 于是标志放到武装市民自己身上、目标什么也没拿到（用户 2026-11-23 报障）。
        /// </summary>
        [Scenario("SCN-JZ043-RF05-MARK-ON-TARGET")]
        public void TestRF05_JZ043标志落在目标而非来源()
        {
            // —— 分支①：目标无锁定标志 ⇒ 目标 +1，来源 0
            {
                var g = NewGame(2, out var areas);
                var probe = Attach(g);
                var other = JzWmFixture.Field(g, JzWmFixture.Probe("jz043-other", "人类"), 1, 0);
                probe.Answer = req =>
                {
                    var res = AutoAnswer(req);
                    if (req.RequestKind == ChoiceRequest.Kind.SelectTarget)
                        res.SelectedUid = other.UID;
                    return res;
                };
                var militia = JzWmFixture.Field(g, Load("JZ", "JZ043_wuzhuangshimin"), 1, 0);
                JzWmFixture.Settle(g);

                Assert.AreEqual(1, Counters(other, "锁定标志"), "★目标获得一个锁定标志");
                Assert.AreEqual(0, Counters(militia, "锁定标志"), "★来源自己不得获得标志（旧实现落到了自身）");
            }

            // —— 分支②：目标已有锁定标志 ⇒ 改为 1 点伤害（不再放标志）
            {
                var g = NewGame(2, out var areas);
                var probe = Attach(g);
                var other = JzWmFixture.Field(g, JzWmFixture.Probe("jz043-marked", "人类"), 1, 0);
                g.CardManager.AddCounter(other, "锁定标志", 1);
                probe.Answer = req =>
                {
                    var res = AutoAnswer(req);
                    if (req.RequestKind == ChoiceRequest.Kind.SelectTarget)
                        res.SelectedUid = other.UID;
                    return res;
                };
                JzWmFixture.Field(g, Load("JZ", "JZ043_wuzhuangshimin"), 1, 0);
                JzWmFixture.Settle(g);

                Assert.AreEqual(1, Counters(other, "锁定标志"), "已有标志的目标不再增加");
                // 伤害落在 `CardInstance.Damage`（`CurrentDefense` 是派生值，只在重算时刷新，不能当"刚受伤"的判据）。
                Assert.AreEqual(1, other.Damage, "★改为造成 1 点伤害（不是再放一个标志）");
                Assert.IsTrue(other.CurrentDefense > 0, "1 点伤害不致死");
            }
        }

        // ============================================================
        // JZ-RF06 · JZ045 警用直升机 / 封印宿主上的卡上标志
        // ============================================================
        /// <summary>
        /// JZ045 模式①「在本地区的目标角色或暗藏者上放置一个锁定标志」。
        /// 旧实现 `CardManager.AddCounter` 用 `instance.IsSealed`（＝**本卡是封印宿主**）当守卫
        /// ⇒ 任何带封印的卡都写不进卡上标志，而执行器又照抄名义数量（日志「+1（当前 0）」）。
        /// 现在：守卫改判**本卡是不是封印卡**（`IsSeal`），并且执行器按**真实净增量**记账。
        /// </summary>
        [Scenario("SCN-JZ045-RF06-SEALED-HOST-ACCEPTS-MARK")]
        public void TestRF06_JZ045封印宿主仍可写卡上标志()
        {
            var g = NewGame(2, out var areas);
            Attach(g);
            var plain = JzWmFixture.Field(g, JzWmFixture.Probe("jz045-plain", "人类"), 1, 0);
            var host = JzWmFixture.Field(g, JzWmFixture.Probe("jz045-host", "人类"), 1, 0);
            var payment = g.CardManager.CreateCardInstance(JzWmFixture.Probe("jz045-seal"), 1);
            g.ZoneManager.MoveToHand(payment, 1);
            Assert.IsTrue(g.TurnManager.SealCard(payment, host), "真实封印入口：把一张牌封印在 host 上");
            Assert.IsTrue(host.IsSealed, "前置：host 是封印宿主");
            Assert.IsFalse(host.IsSeal, "前置：宿主不是『封印卡』本身");

            var heli = JzWmFixture.Field(g, Load("JZ", "JZ045_jingyongzhishengji"), 1, 0);
            var data = BtFixture.Effect(heli, "JZ045_1_EnterChooseOne");
            Assert.IsNotNull(data, "JZ045 进场触发应存在");

            // 模式①（index 0）：对"有封印的宿主"与"普通角色"各结算一次
            g.EffectEngine.ResolveEffect(data, heli, plain, areas[0], -1, -1, -1, null, 0);
            Assert.AreEqual(1, Counters(plain, "锁定标志"), "无封印角色照常获得锁定标志");

            g.EffectEngine.ResolveEffect(data, heli, host, areas[0], -1, -1, -1, null, 0);
            Assert.AreEqual(1, Counters(host, "锁定标志"),
                "★封印宿主（IsSealed）不得阻断卡上标志写入（旧实现按『+1（当前 0）』静默失败）");
            Assert.IsTrue(host.SealedCards != null && host.SealedCards.Count == 1, "封印关系未被破坏");
        }

        // ============================================================
        // JZ-RF03 · 地区时间标志（模型 → 快照 → 角标）
        // ============================================================
        /// <summary>
        /// JZ036 血祭「在目标…地区上放置 X 个时间标志，然后若该地区有四个或更多时间标志，则毁灭该地区」。
        /// 四层：服务器计数（`AreaManager.GetAreaCounter`）→ 快照（`ToSnapshot` 含该标志）→
        /// 地区卡角标（`AreaCardUI.UpdateTimeMark`，叠加/归零/翻面）→ 与势力/毁灭角标互不重叠。
        /// </summary>
        [Scenario("SCN-JZ036-RF03-AREA-TIME-MARK-BADGE")]
        public void TestRF03_地区时间标志角标()
        {
            var g = NewGame(2, out var areas);
            var area = g.AreaManager.GetAreaInstance(areas[0]);
            Assert.IsNotNull(area, "应有地区卡实例");

            // ① 服务器计数
            Assert.AreEqual(0, g.AreaManager.GetAreaCounter(areas[0], AreaManager.TimeMarkName), "初始为 0");
            g.CardManager.AddCounter(area, AreaManager.TimeMarkName, 3);
            Assert.AreEqual(3, g.AreaManager.GetAreaCounter(areas[0], AreaManager.TimeMarkName), "服务器计数 3");

            // ② 快照下行
            var snap = g.AreaManager.ToSnapshot();
            var snapArea = snap.FirstOrDefault(c => c.Uid == areas[0]);
            Assert.IsNotNull(snapArea, "快照应含该地区");
            Assert.IsTrue(snapArea.Counters != null
                          && snapArea.Counters.TryGetValue(AreaManager.TimeMarkName, out var snapCount)
                          && snapCount == 3, "快照必须带上地区的时间标志（客户端否则画不出来）");

            // ③ 角标（叠加 / 与毁灭角标让位 / 归零消失 / 背面隐藏）
            var ui = new AreaCardUI { Name = "AreaUI" };
            try
            {
                ui.UpdateTimeMark(3);
                Assert.IsTrue(ui.TimeMarkBadgeVisible, "★有时间标志的地区必须显示角标");
                Assert.AreEqual("时间标志：3", ui.TimeMarkBadgeText, "文案带数量");
                float topNoOthers = ui.TimeMarkBadgeOffsetTop.X;

                ui.UpdateDestroyed(true);
                Assert.IsTrue(ui.TimeMarkBadgeVisible && ui.DestroyBadgeVisible, "两种角标可同时显示");
                Assert.IsTrue(ui.TimeMarkBadgeOffsetTop.X >= ui.DestroyBadgeOffsetTop.Y + 22f,
                    "★时间标志排在毁灭文字下方，两者不重叠");

                ui.UpdateInfluence(2, 0);
                Assert.IsTrue(ui.TimeMarkBadgeOffsetTop.X >= ui.DestroyBadgeOffsetTop.Y + 22f,
                    "有势力标记时同样不重叠（势力在正中）");
                Assert.IsTrue(topNoOthers < ui.TimeMarkBadgeOffsetTop.X, "让位后整体下移");

                ui.UpdateTimeMark(0);
                Assert.IsFalse(ui.TimeMarkBadgeVisible, "★标志归零 ⇒ 角标立刻消失（不留『时间标志：0』）");
                Assert.AreEqual("", ui.TimeMarkBadgeText, "文案同步清空");

                ui.UpdateTimeMark(4);
                ui.SetFace(false);
                Assert.IsFalse(ui.TimeMarkBadgeVisible, "背面不显示（与势力/毁灭同一判据）");
                ui.SetFace(true);
                Assert.IsTrue(ui.TimeMarkBadgeVisible, "翻回正面恢复");
            }
            finally
            {
                ui.Free();
            }
        }

        // ============================================================
        // JZ-RF04 · 血祭混合目标：一个窗里同时给卡与地区
        // ============================================================
        /// <summary>
        /// JZ036 的目标是「角色、附属**或地区**」。旧实现先弹"指定角色或附属／指定地区"二选一，
        /// 并且拖拽落点会被直接当成已选目标 ⇒ 玩家先猜类型、也容易被落点锁死。
        /// 现在：按实际候选选择场上点选或网格，卡与地区共用一个目标位。
        /// </summary>
        [Scenario("SCN-JZ036-RF04-MIXED-TARGET-ONE-WINDOW")]
        public void TestRF04_血祭混合目标同窗呈现()
        {
            // ① 判据：只有"卡 ∪ 地区"的卡才走混合窗
            var blood = Load("JZ", "JZ036_xueji");
            var jz019 = Load("JZ", "JZ019_akadiyazhiqiao");
            var areaOnly = Load("JC", "JC127_zhongju");
            var mixed = typeof(ArenaOl).GetMethod("IsMixedCardAreaPlayTarget",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            Assert.IsNotNull(mixed, "应有混合目标判据（私有静态，客户端与拖拽入口共用）");
            Assert.AreEqual(true, mixed.Invoke(null, new object[] { blood }), "★血祭是混合目标（角色/附属 或 地区）");
            Assert.AreEqual(false, mixed.Invoke(null, new object[] { jz019 }), "JZ019 不是混合目标（角色＋地区落点分开声明）");
            Assert.AreEqual(false, mixed.Invoke(null, new object[] { areaOnly }), "只声明地区目标的卡不是混合目标");

            // ①-b 形态由合法卡候选决定，地区加入同一个选择。

            var g0 = NewGame(2, out var areas0);
            var plain = JzWmFixture.Field(g0, JzWmFixture.Probe("rf04-plain", "人类"), 1, 0);
            var attached = g0.CardManager.CreateCardInstance(Load("JZ", "JZ021_xianzizhiyiciqing"), 1);
            g0.ZoneManager.AttachAndRegister(attached, plain);
            Assert.AreEqual(PickPresentation.FieldSingle,
                CardPickChannel.Decide(new[] { plain }, 1, multiSelect: false, hasAreaCandidates: true),
                "场上卡全部可点且可选地区时仍走 CAT1");
            Assert.AreEqual(PickPresentation.FieldSingle,
                CardPickChannel.Decide(System.Array.Empty<CardInstance>(), 1, multiSelect: false, hasAreaCandidates: true),
                "仅剩地区时仍走 CAT1");
            Assert.AreEqual(PickPresentation.CardGridWindow,
                CardPickChannel.Decide(new[] { plain, attached }, 1, multiSelect: false, hasAreaCandidates: true),
                "存在折叠附属候选才走 CAT2，地区也在同一个窗");
            Assert.IsTrue(areas0.Count >= 2, "前置：地区夹具就绪");

            // ② 窗口：地区格与卡面同窗、单选、确认回包地区 UID
            var win = new CardPickWindow();
            var tree = Engine.GetMainLoop() as SceneTree;
            Assert.IsNotNull(tree, "应有 SceneTree（headless 也在）");
            // 不能挂 `tree.Root`：套件在 Runner 的 `_Ready` 里跑，根节点正忙于 setup 子节点
            // （`Parent node is busy setting up children`）⇒ 用一个普通节点当宿主。
            var host = GameManager.Instance != null && GodotObject.IsInstanceValid(GameManager.Instance)
                ? (Node)GameManager.Instance
                : tree.Root;
            host.AddChild(win);
            string pickedArea = null;
            int pickedCards = 0;
            var req = new CardPickRequest
            {
                Title = "血祭",
                Hint = "请选择目标：场上角色/附属，或一个地区（同一窗内只能选一个）",
                Cards = new List<CardInstance> { plain, attached },
                Areas = new List<(string, string)> { ("AreaSlot_1", "地区 1"), ("AreaSlot_2", "地区 2") },
                ChooserId = 1,
                AllowCancel = true,
                OnPicked = _ => pickedCards++,
                OnPickedArea = uid => pickedArea = uid,
            };
            try
            {
                win.Init(req);
                Assert.IsFalse(win.HasSelection, "刚打开时没有任何选中");

                var areaButton = FindButtons(win).FirstOrDefault(b => b.Text.Contains("地区 1"));
                Assert.IsNotNull(areaButton, "★窗内必须出现地区格（同窗呈现合法地区）");
                areaButton.EmitSignal(BaseButton.SignalName.Pressed);
                Assert.IsTrue(win.HasSelection, "选中地区后窗内应有选中项");
                Assert.IsTrue(areaButton.ButtonPressed, "地区格以按下态表示选中");

                var confirm = FindButtons(win).FirstOrDefault(b => b.Text == "确认");
                Assert.IsNotNull(confirm, "应有确认按钮");
                Assert.IsFalse(confirm.Disabled, "选中地区后确认应可用");
                confirm.EmitSignal(BaseButton.SignalName.Pressed);
                Assert.AreEqual("AreaSlot_1", pickedArea, "★确认后回包的是**地区 UID**（不是卡 UID）");
                Assert.AreEqual(0, pickedCards, "地区选中不得触发卡回调（二者互斥）");
            }
            finally
            {
                if (GodotObject.IsInstanceValid(win)) win.Free();
            }
        }

        private static List<Button> FindButtons(Node root)
        {
            var list = new List<Button>();
            foreach (var child in root.GetChildren())
            {
                if (child is Button b) list.Add(b);
                list.AddRange(FindButtons(child));
            }
            return list;
        }
    }
}
