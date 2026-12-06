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
    /// 【S11.3·2026-11-16 第三轮 §四.3「XQ 侧 ChoiceSpec 覆盖」】
    ///
    /// <para>**补的是什么**：`ChoiceSpecAuditTests` 的覆盖判据此前只扫 `Cards/Data/PlayerCards/JC/`，
    /// XQ 整包**没有任何人管**——登记表里只有 S07 点名的 XQ021／XQ044 两张。于是"含决策句式却没登记"
    /// 在 XQ 侧完全不可见。本轮把判据扩到 XQ，并把这 6 张卡逐张判读、落成声明。</para>
    ///
    /// <para>**判读口径**（与 `ChoiceSpecsXQ.cs` 头注释一致，不猜）：
    ///  · 真的下发 `ChoiceRequest`（服务端发问、客户端回包）⇒ `HasChoiceWindow=true` ＋ 实测 `Kind`；
    ///  · **客户端拖卡选目标**（服务端只收到带 targetUid 的打出意图、全程零请求）⇒ `ClientTargetPick`；
    ///  · 决策词出现在**非结算语义**里（构筑限制／持续规则）⇒ `HasChoiceWindow=false` ＋ 必写理由。</para>
    ///
    /// <para>本套件就是这三种判读的**行为证据**：不是读代码猜，而是装真网关跑一遍，断言"到底有没有请求下发"。</para>
    /// </summary>
    public class XqChoiceWindowTests : TestRunner
    {
        private const string XqDir = "res://Cards/Data/PlayerCards/XQ/";

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261116 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(2);
            return game;
        }

        private static PlayerCardData Load(string file)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = ResourceLoader.Load<PlayerCardData>(XqDir + file + ".tres");
            Assert.IsNotNull(tmpl, "应能加载模板：" + file);
            CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static PlayerCardData Probe(string uid, int defense = 3, params string[] subs)
        {
            var t = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = 0,
                CategoryFlag = CardCategory.Character, Defense = defense,
            };
            foreach (var s in subs) t.SubCategories.Add(s);
            t._effectsInjected = true;
            return t;
        }

        private static EffectData Effect(PlayerCardData tpl, string id)
        {
            foreach (var e in tpl?.EffectDataList ?? new Godot.Collections.Array<EffectData>())
                if (e != null && e.EffectId == id) return e;
            return null;
        }

        private static CardInstance OnField(GameInitializer game, PlayerCardData tpl, int pid, string area)
        {
            var c = game.CardManager.CreateCardInstance(tpl, pid);
            game.ZoneManager.MoveToArea(c, area, pid);
            return c;
        }

        private static CardInstance ToHand(GameInitializer game, PlayerCardData tpl, int pid)
        {
            var c = game.CardManager.CreateCardInstance(tpl, pid);
            game.ZoneManager.MoveToHand(c, pid);
            return c;
        }

        private static string Area(GameInitializer game, int i = 0) => game.AreaManager.GetOrderedAreaUids()[i];

        private static void GiveMana(GameInitializer game, int pid, int n)
        {
            for (int i = 0; i < n; i++)
            {
                var asset = new PlayerCardData
                {
                    UID = $"T_xqw_asset_{pid}_{i}", CardName = $"探针资产_{pid}_{i}",
                    Cost = 0, CategoryFlag = CardCategory.Attachment, Defense = -1,
                };
                foreach (CardColor c in System.Enum.GetValues<CardColor>()) asset.Colors.Add(c);
                foreach (MagicDomain d in System.Enum.GetValues<MagicDomain>()) asset.MagicDomains.Add(d);
                asset._effectsInjected = true;
                var inst = game.CardManager.CreateCardInstance(asset, pid);
                game.ZoneManager.MoveToAsset(inst, pid);
            }
        }

        private static void AdvanceToAction(GameInitializer game, int pid)
        {
            var tm = game.TurnManager;
            tm.FirstPlayerId = pid;
            tm.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;
            tm.PriorityPlayerId = pid;
        }

        private static void ResolveStack(GameInitializer game)
        {
            for (int i = 0; i < 12 && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
        }

        private static CardInstance CouncilOf(GameInitializer game, int pid)
            => game.ZoneManager.GetZoneCards(CardZone.CouncilZone, pid)[0];

        // ==================== ① XQ048：进场检索窗（真的下发 SelectDeckCard） ====================

        /// <summary>
        /// 【XQ048 街头演说家】「进场触发：自你的牌库中寻找**至多三张**名为无知路人的牌…然后洗牌」。
        ///
        /// 判读：这是**服务端发问**的窗（牌库排序只有服务端知道），`Kind=SelectDeckCard`；
        /// 「至多三张」⇒ `SelectCount=3`；「可以一张都不找」⇒ `ForceChoice` 为假。
        /// 判据不只看请求类型，还要断言**回包后牌真的进了 XQ048 所在地区**（否则"弹了窗什么都不做"也绿）。
        /// </summary>
        public void TestXQ048_进场检索窗至多三张且回包后进场()
        {
            var game = NewGame();
            var area = Area(game);
            var gw = TestGateway.InstallAny(game, new PendingGateway());
            GiveMana(game, 1, 6);
            AdvanceToAction(game, 1);
            var speaker = ToHand(game, Load("XQ048_jietouyanshuojia"), 1);

            // 牌库里塞 4 张「无知路人」＋ 1 张别的牌（证明筛的是名字而不是整库）
            var innocentTpl = Probe("T_xqw_048_innocent");
            innocentTpl.CardName = "无知路人";
            for (int i = 0; i < 4; i++)
            {
                var c = game.CardManager.CreateCardInstance(innocentTpl, 1);
                game.ZoneManager.MoveToDeckTop(c, 1);
            }
            var other = game.CardManager.CreateCardInstance(Probe("T_xqw_048_other"), 1);
            other.PlayerTemplate.CardName = "无关牌";
            game.ZoneManager.MoveToDeckTop(other, 1);

            // ⚠ 第 3 参是**目标地区**：角色进场必须指定地区。第一版这里传了 null，日志是
            // `[Resolve] 角色卡 街头演说家 结算 → 放置地区 `（空）⇒ 来源卡无 ZoneDetailId
            // ⇒ 检索落点"推不出地区 → 回落加入手牌"。那不是卡实现的毛病，是夹具没给地区。
            Assert.IsTrue(game.TurnManager.PlayCard(1, speaker.UID, area, null), "前置：XQ048 应能打出并进指定地区");
            // 进场触发在**打出结算**时广播 ⇒ 先让堆叠跑到"检索窗挂起"为止
            for (int i = 0; i < 8 && gw.PendingCount == 0 && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);

            Assert.IsTrue(gw.PendingCount >= 1, "★进场检索必须真的挂起等玩家选牌（不是自动拿）");
            var req = gw.PendingRequestAt(0);
            Assert.IsNotNull(req, "待回包请求不得为空");
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectDeckCard, req.RequestKind, "★窗类型＝从牌库选牌");
            Assert.AreEqual(3, req.SelectCount, "★「至多三张」⇒ 多选上限 3");
            // 卡文没写『可以』⇒ 窗本身**不可取消**（`ForceChoice=true`，取消回包只兜异常客户端）；
            // 「至多三张」的"少选/零选"由多选窗的空确认实现，不是靠取消按钮。
            Assert.IsTrue(req.ForceChoice, "★窗不可取消（卡文无『可以』；零选靠多选空确认，不靠取消）");
            foreach (var uid in req.OptionUids)
                Assert.IsFalse(string.Equals(uid, other.UID), "候选只含『无知路人』，不含无关牌");

            gw.AnswerManyAt(0, req.OptionUids[0], req.OptionUids[1]);
            ResolveStack(game);

            Assert.AreEqual(area, speaker.ZoneDetailId, "前置：街头演说家确实落在指定地区（否则落点判据无意义）");

            // 回包确实驱动了真实工作：选中的两张**进场到街头演说家所在地区**（卡文「置于…所在的地区」），
            // 不是塞进手牌。第一版之所以断言成"进了手牌"，是因为夹具漏传地区、引擎走了
            // `⚠ 检索去向『进场』推不出地区 → 回落加入手牌` 的兜底；补上地区后这条判据才测得到卡文口径。
            int inArea = 0, inHand = 0;
            foreach (var c in game.ZoneManager.GetZoneCards(CardZone.AreaZone, 1))
                if (string.Equals(c.PlayerTemplate?.CardName, "无知路人")
                    && string.Equals(c.ZoneDetailId, area)) inArea++;
            foreach (var c in game.ZoneManager.GetZoneCards(CardZone.Hand, 1))
                if (string.Equals(c.PlayerTemplate?.CardName, "无知路人")) inHand++;
            Assert.AreEqual(2, inArea, "★回包后选中的两张进场到「街头演说家所在的地区」（卡文落点）");
            Assert.AreEqual(0, inHand, "★不得回落手牌（兜底分支不该在给了地区时生效）");
        }

        /// <summary>
        /// 【XQ048 反例·「可以一张都不找」】同一条检索窗**空确认**（一张都不选）⇒ 不得硬塞牌进场。
        /// 没有这条，"几张都强制全拿"也能让上一条绿。
        /// </summary>
        public void TestXQ048_零选时不拿牌()
        {
            var game = NewGame();
            var area = Area(game);
            var gw = TestGateway.InstallAny(game, new PendingGateway());
            GiveMana(game, 1, 6);
            AdvanceToAction(game, 1);
            var speaker = ToHand(game, Load("XQ048_jietouyanshuojia"), 1);

            var innocentTpl = Probe("T_xqw_048_innocent0");
            innocentTpl.CardName = "无知路人";
            for (int i = 0; i < 2; i++)
                game.ZoneManager.MoveToDeckTop(game.CardManager.CreateCardInstance(innocentTpl, 1), 1);

            Assert.IsTrue(game.TurnManager.PlayCard(1, speaker.UID, area, null), "前置：XQ048 应能打出并进指定地区");
            for (int i = 0; i < 8 && gw.PendingCount == 0 && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
            Assert.IsTrue(gw.PendingCount >= 1, "前置：检索窗已挂起");

            gw.AnswerManyAt(0);          // 空确认＝一张都不选
            for (int i = 0; i < 8 && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);

            int inArea = 0;
            foreach (var c in game.ZoneManager.GetZoneCards(CardZone.AreaZone, 1))
                if (string.Equals(c.PlayerTemplate?.CardName, "无知路人")) inArea++;
            Assert.AreEqual(0, inArea, "★一张都不选 ⇒ 不得拿任何牌进场（『至多』不是『必须』）");
        }

        // ==================== ② XQ032：代价型激活（无决策窗） ====================

        /// <summary>
        /// 【XQ032 面壁苦修】「快速行动，自面壁苦修上移除**至少四个**冥想标志，将面壁苦修置入你的计分区：抓三张牌」。
        ///
        /// 判读：**没有决策窗**——「至少四个」在本卡是**下限**且 `SelfOnly`（只能数本卡），
        /// 实现为固定扣 4（`CounterCost{Amount=4, AtLeast, SelfOnly}`），玩家没有"选几个"的自由。
        /// 判据：标志不足 ⇒ 拒绝且零副作用；足够 ⇒ 发动成功、**全程零请求**、抓 3 张。
        /// </summary>
        [Scenario("SCN-XQ032-ADMISSION-191F4AD062")]
        public void TestXQ032_代价不足拒绝且发动全程无决策窗()
        {
            // ---- 不足四个 ⇒ 不可发动 ----
            var game = NewGame();
            var area = Area(game);
            var gw = TestGateway.InstallAny(game, new PendingGateway());
            var card = game.CardManager.CreateCardInstance(Load("XQ032_mianbikuxiu"), 1);
            game.ZoneManager.AttachAndRegister(card, CouncilOf(game, 1));
            game.CardManager.AddCounter(card, "冥想标志", 3);
            game.TurnManager.PriorityPlayerId = 1;
            int handBefore = game.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count;

            var e = Effect(card.PlayerTemplate, "XQ032_2_RemoveFourToScoreAndDrawThree");
            Assert.IsNotNull(e, "XQ032 应有『移除四个冥想标志→计分区→抓三张』");
            Assert.IsFalse(game.EffectEngine.ActivateAbility(card, e, null), "★只有 3 个标志 ⇒ 不可发动");
            Assert.IsTrue(game.StackManager.IsEmpty, "被拒 ⇒ 不入堆叠");
            Assert.AreEqual(3, card.Counters["冥想标志"], "被拒 ⇒ 一个标志都不移除（预检在付费之前）");
            Assert.AreEqual(CardZone.AttachedZone, card.CurrentZone, "被拒 ⇒ 不置入计分区");
            Assert.AreEqual(0, gw.Requests.Count, "被拒 ⇒ 不弹任何窗");

            // ---- 四个 ⇒ 正常发动，全程零服务端请求 ----
            game.CardManager.AddCounter(card, "冥想标志", 1);
            Assert.IsTrue(game.EffectEngine.ActivateAbility(card, e, null), "★4 个标志 ⇒ 应能发动");
            ResolveStack(game);

            Assert.AreEqual(0, gw.Requests.Count, "★『至少四个』在本卡是下限＋SelfOnly ⇒ 不产生决策窗（玩家没有选择）");
            Assert.AreEqual(0, card.Counters.TryGetValue("冥想标志", out int left) ? left : 0, "扣掉 4 个标志");
            Assert.AreEqual(CardZone.ScoreZone, card.CurrentZone, "本卡进计分区（代价第二分量）");
            Assert.IsTrue(game.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count >= handBefore - 1 + 3,
                "结算：抓三张（手牌 −1 打出 ＋3 抓）");
        }

        // ==================== ③ 无窗／客户端选目标：三张卡零请求 ====================

        /// <summary>
        /// 【XQ013／XQ015／XQ033／XQ045】这四张在登记表里分别是「静态限制＋持续改写（无窗）」与
        /// 「客户端拖卡选目标（零请求）」——本用例把四张都真跑一遍，断言**服务端一个请求都没下发**，
        /// 同时断言效果真的落地（否则"根本没执行"也会零请求）。
        /// </summary>
        public void Test四张卡要么无窗要么客户端选目标()
        {
            // XQ013 焚血之道：结附本方秘社 → 本方吸血鬼图标改写（无窗）
            {
                var game = NewGame();
                var gw = TestGateway.InstallAny(game, new PendingGateway());
                GiveMana(game, 1, 3);
                AdvanceToAction(game, 1);
                var vampTpl = Probe("T_xqw_013_vamp", 3, "吸血鬼");
                vampTpl.Power = 1;                       // 印刷势力 1＝一张［黑星］（改写判据读图标）
                var vamp = OnField(game, vampTpl, 1, Area(game));
                Assert.AreEqual(1, vamp.CurrentPower, "前置：本方吸血鬼印刷势力 1");
                var card = ToHand(game, Load("XQ013_fenxuezhidao"), 1);
                Assert.IsTrue(game.PlayerActionService.PlayCard(1, card.UID, null, CouncilOf(game, 1).UID),
                    "前置：XQ013 结附本方秘社应能打出");
                ResolveStack(game);
                Assert.AreEqual(0, gw.Requests.Count, "★XQ013：全程零决策窗（『至多一个道途』是构筑限制，不是窗）");
                Assert.IsTrue(vamp.HasIcon("黑刀"), "★效果真落地：本方吸血鬼的黑星被改写成黑刀");
            }

            // XQ015 爱弗罗德庄园：结附本方秘社 → 本方人类角色成为吸血鬼（无窗）
            {
                var game = NewGame();
                var gw = TestGateway.InstallAny(game, new PendingGateway());
                GiveMana(game, 1, 4);
                AdvanceToAction(game, 1);
                var human = OnField(game, Probe("T_xqw_015_human", 3, "人类"), 1, Area(game));
                var card = ToHand(game, Load("XQ015_aifuluodezhuangyuan"), 1);
                Assert.IsTrue(game.PlayerActionService.PlayCard(1, card.UID, null, CouncilOf(game, 1).UID),
                    "前置：XQ015 结附本方秘社应能打出");
                ResolveStack(game);
                Assert.AreEqual(0, gw.Requests.Count, "★XQ015：全程零决策窗（持续类别改写没有选择点）");
                Assert.IsTrue(human.HasSubCategory("吸血鬼"), "★效果真落地：本方人类角色获得吸血鬼类别");
            }

            // XQ033 慈悲：选目标地区是**客户端拖卡**，服务端只收到 targetUid（零请求）
            {
                var game = NewGame();
                var gw = TestGateway.InstallAny(game, new PendingGateway());
                GiveMana(game, 1, 6);
                AdvanceToAction(game, 1);
                var area = Area(game);
                var blade = OnField(game, Probe("T_xqw_033_blade", 3), 2, area);
                // 【2026-11-19】XQ033 筛选改走 `实际图标:`（R13：卡文"具有［黑刀］或［白刀］图标"
                // ＝**当前最终结果**，与卡面/对抗/图标计数同源），只读 `CardInstance.CurrentIconCount`。
                // 生产里授予图标永远是**双通道**（`EffectEngine` 的 `IconToAttribute` 分支与
                // `ApplyFormGrants` 都是 `Grant("Attribute", 战斗/调查/势力, n)` ＋ `Grant("Icon", 黑刀/…, n)`），
                // 所以探针也必须两条都写；只授 `Icon` 账本的那种写法代表不了"具有［黑刀］图标"。
                blade.Grant("Attribute", "战斗", 1);
                blade.Grant("Icon", "黑刀", 1);
                var card = ToHand(game, Load("XQ033_cibei"), 1);
                Assert.IsTrue(game.PlayerActionService.PlayCard(1, card.UID, area, null),
                    "前置：XQ033 打出并指定目标地区");
                ResolveStack(game);
                Assert.AreEqual(0, gw.Requests.Count, "★XQ033：目标地区由打出意图携带 ⇒ 零服务端请求");
                Assert.AreEqual(CardZone.Deck, blade.CurrentZone, "★效果真落地：该地区有黑刀图标的角色被洗回牌库");
            }

            // XQ045 破颅而出：选目标角色同样是客户端拖卡（零请求）
            {
                var game = NewGame();
                var gw = TestGateway.InstallAny(game, new PendingGateway());
                GiveMana(game, 1, 3);
                AdvanceToAction(game, 1);
                var area = Area(game);
                var host = OnField(game, Probe("T_xqw_045_host", 2), 2, area);
                var seal = game.CardManager.CreateCardInstance(Probe("T_xqw_045_seal", 1), 2);
                game.ZoneManager.MoveToHand(seal, 2);
                game.TurnManager.SealCard(seal, host);
                Assert.AreEqual(1, host.SealedCards.Count, "前置：目标身上有牌封印");
                var card = ToHand(game, Load("XQ045_poluerchu"), 1);
                Assert.IsTrue(game.PlayerActionService.PlayCard(1, card.UID, null, host.UID),
                    "前置：XQ045 打出并指定目标角色");
                ResolveStack(game);
                Assert.AreEqual(0, gw.Requests.Count, "★XQ045：目标角色由打出意图携带 ⇒ 零服务端请求");
                Assert.IsTrue(host.IsDying || host.CurrentZone == CardZone.Graveyard,
                    "★效果真落地：身上有封印牌的角色被消灭");
            }
        }
    }
}
