using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【WM 对局反馈·D5】S07：WM041「阿尔法先生」的条件公开光环。
    ///
    /// 卡文：「持续：所有本方公开角色获得声望。」判据是**当前是否公开角色**。
    ///
    /// 引擎里"公开"有两个查询口：
    ///  · `CardInstance.HasActiveKeyword("公开")` —— 运行期账本 ∪ 无条件印刷词条；
    ///  · `CardInstance.HasPublicKeyword` —— 上面这个 **∪** `ExternalConditionalPublic`
    ///    （`InherentKeywordRule.HasCouncilGatedPublic`：模板里带 `PrereqSpec{CouncilMark}` 的「公开」授予）。
    ///
    /// 光环筛选（`EffectEngine` 的 `AuraFilterKeyword`）走的是前者，于是"条件公开"的牌在
    /// **运行期授予尚未建立**的瞬间会出现"权威公开为真、光环筛选为假"的分流。
    /// 本套件用真实 WM041 ＋ 真实 WM023／WM049／WM050 走完整入场与标志增减，定位首个失真层。
    /// </summary>
    public class WmFeedbackD5Tests : TestRunner
    {
        private const string AlphaUid = "WM041_aerfaxiansheng";   // 光环源：本方公开角色获得声望
        private const string CondPublicUid = "WM023_jinzhidezhenzhu"; // 【暴露】公开

        private static CardInstance Place(GameInitializer g, string uid, int pid, int area = 0)
            => JzWmFixture.Field(g, JzWmFixture.Load("WM", uid), pid, area);

        private static void Exposed(GameInitializer g, int pid, int n)
            => CouncilMarks.Add(g.ZoneManager, g.CardManager, pid, CouncilMarks.Exposed, n);

        /// <summary>
        /// 真实现场：WM041 在场时，本方「条件公开」角色应在公开成立期间经光环获得【声望】，
        /// 公开消失（撤掉【暴露】）后声望同时消失。
        /// </summary>
        [Scenario("SCN-WM-S07-AURA-ON-CONDITIONAL-PUBLIC")]
        public void TestS07_条件公开角色在公开期间经光环获得声望()
        {
            var game = JzWmFixture.Game();
            BtFixture.Action(game);
            Place(game, AlphaUid, 1);
            var cond = Place(game, CondPublicUid, 1);

            // ① 没有【暴露】⇒ 这张牌不是公开角色 ⇒ 光环不覆盖它
            Assert.IsFalse(cond.HasPublicKeyword, "前置：无【暴露】时这不是公开角色");
            Assert.IsFalse(cond.HasActiveKeyword("声望"), "非公开角色拿不到光环的声望");

            // ② 放【暴露】⇒ 它成为公开角色
            Exposed(game, 1, 1);
            Assert.IsTrue(cond.HasPublicKeyword, "前置：【暴露】存在时它是公开角色");
            Assert.IsTrue(cond.HasActiveKeyword("公开"),
                "★首个失真层：权威公开（`HasPublicKeyword`）成立时，`HasActiveKeyword(\"公开\")` 也必须成立"
                + "（光环筛选读的是后者）");
            Assert.IsTrue(cond.HasActiveKeyword("声望"),
                "★所有本方公开角色获得声望 ⇒ 这张真实公开角色应有【声望】");
            Assert.AreEqual(1, RenownRule.CountRenownCharacters(game.ZoneManager, JzWmFixture.Area(game), 1),
                "★声望角色的**规则消费口**必须同步：光环给的声望要数进本地区声望角色数"
                + "（势力对抗结束后才会因此放势力标志）");

            // ③ 撤【暴露】⇒ 失去公开 ⇒ 声望同时撤销
            CouncilMarks.Remove(game.ZoneManager, game.CardManager, 1, CouncilMarks.Exposed, 1);
            Assert.IsFalse(cond.HasPublicKeyword, "前置：撤掉【暴露】后不再是公开角色");
            Assert.IsFalse(cond.HasActiveKeyword("声望"), "★公开消失 ⇒ 光环给的声望同时消失");
        }

        /// <summary>
        /// 反例：敌方公开角色不给声望；本方**非**公开角色也不给。
        /// </summary>
        [Scenario("SCN-WM-S07-AURA-RELATION-AND-FILTER")]
        public void TestS07_光环只覆盖本方公开角色()
        {
            var game = JzWmFixture.Game();
            BtFixture.Action(game);
            Place(game, AlphaUid, 1);
            var minePlain = JzWmFixture.Field(game, JzWmFixture.Probe("s07_mine_plain"), 1, 0);
            var enemyCond = Place(game, CondPublicUid, 2);

            Exposed(game, 2, 1);   // 对手秘社有【暴露】⇒ 对手那张是公开角色
            Assert.IsTrue(enemyCond.HasPublicKeyword, "前置：对手那张确实是公开角色");
            Assert.IsFalse(enemyCond.HasActiveKeyword("声望"), "★「本方」限定：敌方公开角色不给声望");
            Assert.IsFalse(minePlain.HasActiveKeyword("声望"), "★「公开」筛选：本方非公开角色不给声望");
        }

        /// <summary>
        /// **首个失真层**：WM050 的「【暴露】公开」声明在 `ZoneScope.HandZone`（它的用途是
        /// "手牌期不能秘密派遣"），而 `InherentKeywordRule.HasCouncilGatedPublic` 扫模板时**不看 `Scope`**。
        /// ⇒ 这张牌**在场上**时：`HasPublicKeyword` 为真（权威"当前公开"），
        ///    但 `HasActiveKeyword("公开")` 为假（运行期授予按手牌区生效）⇒ 光环漏授予。
        ///
        /// 卡文「【暴露】公开」没有区限定，场上也应当算公开角色 ⇒ 以 `HasPublicKeyword` 为准。
        /// </summary>
        [Scenario("SCN-WM-S07-AURA-ON-HANDZONE-PUBLIC-CARD")]
        public void TestS07_手牌区声明的公开角色在场上也吃光环()
        {
            const string HandPublicUid = "WM050_gaowenkaersen";

            var game = JzWmFixture.Game();
            BtFixture.Action(game);
            Place(game, AlphaUid, 1);
            var gawain = Place(game, HandPublicUid, 1);

            Exposed(game, 1, 1);   // 本方秘社有【暴露】
            Assert.IsTrue(gawain.HasPublicKeyword, "前置：这张真实卡此刻是公开角色（权威口径）");
            Assert.IsFalse(gawain.HasActiveKeyword("公开"),
                "已知分流：它的「公开」声明 `Scope=HandZone`，场上不登记运行期授予");
            Assert.IsTrue(gawain.HasActiveKeyword("声望"),
                "★所有本方公开角色获得声望 ⇒ 权威口径是公开角色就必须吃光环"
                + "（光环筛选不能只看运行期授予）");
        }

        /// <summary>
        /// 边界：先有【暴露】再进场（进场即公开）、暗藏者（不受光环）、以及被「失去公开」压制。
        /// </summary>
        [Scenario("SCN-WM-S07-AURA-EDGE-CASES")]
        public void TestS07_进场前已公开_暗藏_失去公开()
        {
            // ① 先有【暴露】，条件公开角色后进场 ⇒ 进场即公开 ⇒ 直接吃光环
            {
                var game = JzWmFixture.Game();
                BtFixture.Action(game);
                Exposed(game, 1, 1);
                Place(game, AlphaUid, 1);
                var cond = Place(game, CondPublicUid, 1);
                Assert.IsTrue(cond.HasPublicKeyword, "前置：进场时就是公开角色");
                Assert.IsTrue(cond.HasActiveKeyword("公开"),
                    "★进场时前提已满足 ⇒ 运行期授予必须当场登记（否则检索/派遣读到的是'不公开'）");
                Assert.IsTrue(cond.HasActiveKeyword("声望"), "★进场前已公开 ⇒ 进场即获得光环的声望");
            }

            // ② 暗藏者不是公开角色（`HasPublicKeyword` 与光环都排除它）
            {
                var game = JzWmFixture.Game();
                BtFixture.Action(game);
                Exposed(game, 1, 1);
                Place(game, AlphaUid, 1);
                var cond = Place(game, CondPublicUid, 1);
                cond.SetCovert(true);
                Assert.IsFalse(cond.HasPublicKeyword, "前置：暗藏者不是公开角色");
                Assert.IsFalse(cond.HasActiveKeyword("声望"), "★暗藏者不受光环");
            }

            // ③ 被「失去公开」压制 ⇒ 不再算公开角色
            {
                var game = JzWmFixture.Game();
                BtFixture.Action(game);
                Exposed(game, 1, 1);
                Place(game, AlphaUid, 1);
                var cond = Place(game, CondPublicUid, 1);
                Assert.IsTrue(cond.HasActiveKeyword("声望"), "前置：压制前吃得到光环");
                cond.SuppressKeyword("公开", true);
                game.EffectEngine.ReevaluateAuras(1);
                Assert.IsFalse(cond.HasPublicKeyword, "前置：被压制后不是公开角色");
                Assert.IsFalse(cond.HasActiveKeyword("声望"), "★失去公开 ⇒ 光环给的声望同时撤销");
            }
        }

        // ==================== S08：洗混表现事件 ====================

        /// <summary>洗混随机源桩：`Identity=true` 原序（洗完顺序不变），否则**逆序**（一定变）。</summary>
        internal sealed class FixedShuffleRng : Script.Game.IRandomSource
        {
            public bool Identity;
            public int Next(int maxExclusive) => 0;
            public int Next(int minInclusive, int maxExclusive) => minInclusive;
            public void Shuffle<T>(System.Collections.Generic.IList<T> list)
            {
                if (Identity) return;
                for (int i = 0, j = list.Count - 1; i < j; i++, j--) (list[i], list[j]) = (list[j], list[i]);
            }
        }

        private sealed class ShuffleRecorder
        {
            public readonly System.Collections.Generic.List<(string area, int pid, int count)> Events
                = new System.Collections.Generic.List<(string, int, int)>();
            public void Attach()
            {
                var bus = UiNotificationBus.Instance;
                if (bus == null) return;
                bus.ShuffleCovertPresented += (a, p, n) => Events.Add((a, p, n));
            }
        }

        /// <summary>
        /// 洗混表现事件的三条硬约束：
        /// ① **原序与变化顺序都发**（洗出原序是合法结果，不能因此不播 —— 玩家要靠表现知道"洗过了"）；
        /// ② **按组发**：地区 × 控制者各一条，字段只带张数，**不带任何卡身份**；
        /// ③ 一次洗混每组**只发一次**（不因随后的多次快照重复播）。
        /// </summary>
        [Scenario("SCN-WM-S08-SHUFFLE-PRESENT-EVENT")]
        public void TestS08_洗混表现事件按组发布且原序也播()
        {
            foreach (bool identity in new[] { true, false })
            {
                var game = JzWmFixture.Game();
                BtFixture.Action(game);
                var rec = new ShuffleRecorder();
                rec.Attach();
                Assert.IsNotNull(UiNotificationBus.Instance, "前置：通知总线已建立（事件挂在它上面）");

                // 本地区：P1 两个暗藏者（应成一组，count=2）；P1 一个**正面**角色（不参与）；
                // 第二个地区：P1 一个暗藏者（不足 2 张 ⇒ 不发事件）
                var c1 = JzWmFixture.Field(game, JzWmFixture.Probe("s08_a"), 1, 0); c1.SetCovert(true);
                var c2 = JzWmFixture.Field(game, JzWmFixture.Probe("s08_b"), 1, 0); c2.SetCovert(true);
                JzWmFixture.Field(game, JzWmFixture.Probe("s08_faceup"), 1, 0);
                var lone = JzWmFixture.Field(game, JzWmFixture.Probe("s08_lone"), 1, 1); lone.SetCovert(true);
                // P2 在本地区也有两个暗藏者 ⇒ 另成一组
                var e1 = JzWmFixture.Field(game, JzWmFixture.Probe("s08_e1"), 2, 0); e1.SetCovert(true);
                var e2 = JzWmFixture.Field(game, JzWmFixture.Probe("s08_e2"), 2, 0); e2.SetCovert(true);

                string area0 = JzWmFixture.Area(game, 0);
                game.EffectEngine.CovertShuffleRng = new FixedShuffleRng { Identity = identity };

                // 按既有范式驱动：给来源卡一个合法落点，再用一条 `ShuffleCovert` 动作结算
                var src = JzWmFixture.Field(game, JzWmFixture.Probe("s08_src"), 1, 0);
                var act = new EffectAction
                {
                    Verb = ActionVerb.ShuffleCovert,
                    Args = new Godot.Collections.Array<string> { "本地区" },
                };
                var effData = new EffectData
                {
                    EffectId = "s08_shuffle_local",
                    Timing = EffectTiming.AreaWinTrigger,
                    Actions = new Godot.Collections.Array<EffectAction> { act },
                    Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                };
                game.EffectEngine.ResolveEffect(effData, src, null, area0);

                Assert.AreEqual(2, rec.Events.Count,
                    $"★按组发：本地区 P1 一组、P2 一组（张数不足 2 的地区/正面角色不发）；identity={identity}");
                Assert.IsTrue(rec.Events.Any(e => e.pid == 1 && e.area == area0 && e.count == 2),
                    "P1 那组：地区与张数正确");
                Assert.IsTrue(rec.Events.Any(e => e.pid == 2 && e.area == area0 && e.count == 2),
                    "P2 那组：地区与张数正确");
                Assert.IsFalse(rec.Events.Any(e => e.area == JzWmFixture.Area(game, 1)),
                    "★非参与牌（另一个地区的单个暗藏者）不产生事件");

                // ③ 只发一次：再推两次快照不会重复播
                game.TurnManager.NotifyResolutionSettled();
                game.TurnManager.NotifyResolutionSettled();
                Assert.AreEqual(2, rec.Events.Count, "★快照不重复播：一次洗混每组只发一条事件");
            }
        }
    }
}
