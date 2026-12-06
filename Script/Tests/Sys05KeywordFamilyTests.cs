using System.Collections.Generic;
using System.Linq;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【B3-3／B3-4 词条族批量接入·2026-11-26】
    ///
    /// 词条族（非资产／公开／领袖／灵体／屏障／混乱／护卫／迟缓／传闻）的**族级**验收：
    /// 一次遍历该族**全部卡**，同时检查三层——
    ///   ① **模板层**：`Timing` 与 `ContinuousGrants` 的 Kind/Value 写对；
    ///   ② **登记层**：实例在生效区后**真的**拿到该词条（`HasActiveKeyword` / `GetAttribute`）；
    ///   ③ **消费层**：该词条的**规则效果**真的发生（派遣被拒／建立资产被拒／进场横置／屏障拦敌方／灵体判定真）。
    ///
    /// 为什么必须三层：只断 ① 的旧用例挡不住**作用域写错**——`KeywordEffects` 出厂多为
    /// `Scope = AreaZone`，附属卡（住在附属区）或手牌期词条一旦照抄出厂值，`IsEffectActiveInZone`
    /// 一条都登记不上，而模板回退（`HasUnconditionalInherentKeyword`）会让它"碰巧"看着像生效。
    /// 已踩过两次：JZ072 的护卫1、CQ023 的屏障（本批修）。所以每族都用**实例 + 消费点**收口。
    ///
    /// 判别力：任一族把 `Scope` 改回出厂值、或把 `ContinuousGrants` 的 Value 改错、或去掉消费点的门禁，
    /// 都在对应族当场打红（本批实测见红证记录）。
    /// </summary>
    public class Sys05KeywordFamilyTests : TestRunner
    {
        // ==================== 夹具 ====================

        private static EffectData Find(PlayerCardData t, string id)
        {
            foreach (var e in t.EffectDataList) if (e.EffectId == id) return e;
            Assert.IsTrue(false, "缺效果 " + id);
            return null;
        }

        private static bool Grants(EffectData e, string kind, string value)
        {
            if (e.ContinuousGrants == null) return false;
            foreach (var g in e.ContinuousGrants)
                if (g != null && g.Kind == kind && g.Value == value) return true;
            return false;
        }

        private static bool IsTokenCard(PlayerCardData t)
            => (t.CategoryFlag & CardCategory.Token) != 0;

        // ==================== ① 非资产（5 张） ====================

        private static readonly string[,] NonAssetCards =
        {
            { "CQ", "CQ006_maibunvwang",              "CQ006_1_NonAsset" },
            { "CQ", "CQ026_mutianshiliruier",         "CQ026_1_NonAsset" },
            { "CQ", "CQ030_fengkuangzhiyingshaqila",  "CQ030_1_NonAsset" },
            { "JZ", "JZ069_shikongderenchao",         "JZ069_2_NonAsset" },
            { "XG", "XG036_baoliudilieren",           "XG036_2_NonAsset" },
        };

        /// <summary>
        /// 非资产：**手牌期**生效（`Scope = HandZone`），`TurnManager.EstablishAsset` 真的拒绝。
        ///
        /// ⚠ 判别力落点与其它族不同（2026-11-26 实测）：`EstablishAsset` 的门禁走
        /// `HasCardKeyword` → `HasActiveKeyword`，后者带**模板回退**（`HasUnconditionalInherentKeyword`）
        /// ⇒ 即使 `Scope` 写错，手牌期门禁**仍然拒绝**（红证实测：把 Scope 改成 AreaZone，
        /// `EstablishAsset` 那条照绿、红的是 Scope 声明断言）。所以本族的判别力是
        /// **模板层（Scope 语义 + 固有声明）**，不是消费层；消费层另有 `TestCQ034_…` 与
        /// `Test族_非资产…` 的拒绝断言共同兜住"门禁真的存在"。
        /// </summary>
        [Scenario("SCN-KWFAM-NONASSET")]
        public void Test族_非资产建立资产被拒()
        {
            var g = BtFixture.Game();
            int n = 0;
            for (int i = 0; i < NonAssetCards.GetLength(0); i++)
            {
                string pack = NonAssetCards[i, 0], file = NonAssetCards[i, 1], eid = NonAssetCards[i, 2];
                var t = JzWmFixture.Load(pack, file);
                var e = Find(t, eid);

                // ⚠ 顺序有意为之：**先验消费层**（真实门禁），最后才验模板声明。
                //   若先验模板，`Scope` 写错时第一条断言就红，实例/消费层永远验不到判别力。
                var inHand = BtFixture.Hand(g, file, 1);
                Assert.IsFalse(g.PlayerActionService.EstablishAsset(1, inHand.UID),
                    file + "：★【非资产】必须真的拦住建立资产");
                Assert.AreEqual(CardZone.Hand, inHand.CurrentZone, file + "：被拒后仍留在手牌（不误耗）");

                Assert.AreEqual(EffectTiming.Continuous, e.Timing, file + "：非资产＝持续词条");
                Assert.AreEqual(ZoneScope.HandZone, e.Scope, file + "：非资产必须**手牌期**生效（建立资产是手牌→资产区）");
                Assert.IsTrue(Grants(e, "Keyword", "非资产"), file + "：必须授予 Keyword:非资产");
                Assert.IsTrue(t.HasInherentKeyword("非资产"), file + "：模板固有通道应能识别非资产");
                n++;
            }
            Assert.AreEqual(5, n, "非资产族 5 张必须全部验到");
        }

        // ==================== ② 公开（4 张） ====================

        private static readonly string[,] PublicCards =
        {
            { "JZ", "JZ044_luoshanjixunjing", "JZ044_K_Public" },
            { "JZ", "JZ069_shikongderenchao", "JZ069_1_Public" },
            { "TK", "TK003_jingcha",          "TK003_1_Public" },
            { "XG", "XG036_baoliudilieren",   "XG036_1_Public" },
        };

        /// <summary>
        /// 公开：**手牌期**生效，`TurnManager.DeployCovert` 真的拒绝（门禁读 `HasPublicKeyword`）。
        /// 指示物模板没有手牌语义 ⇒ 只验模板层（`HasInherentKeyword`）。
        /// </summary>
        [Scenario("SCN-KWFAM-PUBLIC")]
        public void Test族_公开派遣暗藏被拒()
        {
            var g = BtFixture.Game();
            int n = 0;
            for (int i = 0; i < PublicCards.GetLength(0); i++)
            {
                string pack = PublicCards[i, 0], file = PublicCards[i, 1], eid = PublicCards[i, 2];
                var t = JzWmFixture.Load(pack, file);
                var e = Find(t, eid);
                Assert.AreEqual(EffectTiming.Continuous, e.Timing, file + "：公开＝持续词条");
                Assert.AreEqual(ZoneScope.HandZone, e.Scope, file + "：公开必须手牌期生效（派遣门禁发生在手牌）");
                Assert.IsTrue(Grants(e, "Keyword", "公开"), file + "：必须授予 Keyword:公开");
                Assert.IsTrue(t.HasInherentKeyword("公开"), file + "：模板固有通道应能识别公开");

                if (IsTokenCard(t)) { n++; continue; }   // 指示物不进手牌，无需验派遣

                var inHand = BtFixture.Hand(g, file, 1);
                Assert.IsTrue(inHand.HasPublicKeyword, file + "：手牌实例应判为具有【公开】");
                Assert.IsFalse(g.PlayerActionService.DeployCovert(1, inHand.UID, JzWmFixture.Area(g, 0)),
                    file + "：★【公开】必须真的拦住暗藏派遣");
                Assert.AreEqual(CardZone.Hand, inHand.CurrentZone, file + "：被拒后仍留在手牌");
                n++;
            }
            Assert.AreEqual(4, n, "公开族 4 张必须全部验到");
        }

        // ==================== ③ 领袖（4 张） ====================

        private static readonly string[,] LeaderCards =
        {
            { "CQ", "CQ006_maibunvwang",          "CQ006_2_Leader" },
            { "JZ", "JZ015_xianwangaobolong",     "JZ015_K_Leader" },
            { "JZ", "JZ016_xianhoutaitanniya",    "JZ016_1_Leader" },
            { "JZ", "JZ052_daweiqiermaihamude",   "JZ052_1_Leader" },
        };

        /// <summary>
        /// 领袖：`LeaderRule` 读的是**运行期授予**的 Keyword（不是卡面文本）⇒ 必须 `HasActiveKeyword` 为真。
        /// 每张卡**独立一局**：同一局放两个领袖会被规则性牺牲掉（`LeaderRule.EnforceOnEntry`），
        /// 那样断言就测不到"它自己拿到了领袖"。
        /// </summary>
        [Scenario("SCN-KWFAM-LEADER")]
        public void Test族_领袖实机授予()
        {
            int n = 0;
            for (int i = 0; i < LeaderCards.GetLength(0); i++)
            {
                string pack = LeaderCards[i, 0], file = LeaderCards[i, 1], eid = LeaderCards[i, 2];
                var t = JzWmFixture.Load(pack, file);
                var e = Find(t, eid);

                var g = JzWmFixture.Game();
                var card = JzWmFixture.Field(g, t, 1, 0);
                Assert.IsTrue(card.HasActiveKeyword("领袖"),
                    file + "：★进场后必须真的拿到【领袖】（否则唯一性约束整条不生效）");
                Assert.AreEqual(EffectTiming.Continuous, e.Timing, file + "：领袖＝持续词条");
                Assert.AreEqual(ZoneScope.AreaZone, e.Scope, file + "：领袖在场期生效");
                Assert.IsTrue(Grants(e, "Keyword", "领袖"), file + "：领袖必须授予 Keyword（LeaderRule 读授予）");
                n++;
            }
            Assert.AreEqual(4, n, "领袖族 4 张必须全部验到");
        }

        // ==================== ④ 灵体（7 张） ====================

        private static readonly string[,] SpiritCards =
        {
            { "JZ", "JZ012_tiexinlvban",            "JZ012_1_LingTi" },
            { "JZ", "JZ015_xianwangaobolong",       "JZ015_K_Spirit" },
            { "JZ", "JZ016_xianhoutaitanniya",      "JZ016_2_Spirit" },
            { "JZ", "JZ058_emengcanxiang",          "JZ058_1_LingTi" },
            { "JZ", "JZ064_youlingjing",            "JZ064_1_Spirit" },
            { "TK", "TK005_mengyan",                "TK005_1_Spirit" },
            { "XG", "XG031_mizhicuimilakuiya",      "XG031_1_Spirit" },
        };

        /// <summary>
        /// 灵体：`DamageRules.IsSpirit` ＝ `HasActiveKeyword("灵体")`。
        /// 只写 `CardText` 不给授予 ⇒ `IsSpirit` 恒假、伤害照常落（TK005 注释里点过这个坑）。
        /// </summary>
        [Scenario("SCN-KWFAM-SPIRIT")]
        public void Test族_灵体实机判定()
        {
            var g = JzWmFixture.Game();
            int n = 0;
            for (int i = 0; i < SpiritCards.GetLength(0); i++)
            {
                string pack = SpiritCards[i, 0], file = SpiritCards[i, 1], eid = SpiritCards[i, 2];
                var t = JzWmFixture.Load(pack, file);
                var e = Find(t, eid);

                var card = JzWmFixture.Field(g, t, 1, 0);
                Assert.IsTrue(DamageRules.IsSpirit(card),
                    file + "：★进场后 `DamageRules.IsSpirit` 必须为真（否则战斗伤害照常落）");
                Assert.AreEqual(EffectTiming.Continuous, e.Timing, file + "：灵体＝持续词条");
                Assert.AreEqual(ZoneScope.AreaZone, e.Scope, file + "：灵体在场期生效");
                Assert.IsTrue(Grants(e, "Keyword", "灵体"), file + "：灵体必须授予 Keyword（没有工厂，手写同款）");
                n++;
            }
            // 负例：没有灵体词条的角色不得被判为灵体
            var plain = JzWmFixture.Field(g, JzWmFixture.Probe("kwfam_plain"), 1, 0);
            Assert.IsFalse(DamageRules.IsSpirit(plain), "没有灵体词条的角色不得被判为灵体");
            Assert.AreEqual(7, n, "灵体族 7 张必须全部验到");
        }

        // ==================== ⑤ 屏障（2 张，含 1 张附属） ====================

        /// <summary>
        /// 屏障：判定收口在 `TargetValidity.BlocksTargeting`（`CheckRestrictions` 开头，`isTargeting=true`）——
        /// 敌方来源**必须**被拦、己方来源**必须**放行。
        ///
        /// CQ023 是**附属**（住附属区）：`KeywordEffects.Barrier()` 出厂 `Scope = AreaZone` 在附属上
        /// 一条都登记不上（靠模板回退"碰巧"生效）⇒ 本批已把它的 `Scope` 改成 `AttachTarget`。
        /// 判别力：把 CQ023 的 Scope 改回出厂值 ⇒ 运行期账本为空，压制/撤销路径整条失效。
        /// </summary>
        [Scenario("SCN-KWFAM-BARRIER")]
        public void Test族_屏障拦敌方放行己方()
        {
            var g = JzWmFixture.Game();
            int n = 0;

            // ---- JZ008：角色，争夺区 ----
            {
                var t = JzWmFixture.Load("JZ", "JZ008_xingyunxinren");
                var e = Find(t, "JZ008_1_Barrier");
                var card = JzWmFixture.Field(g, t, 1, 0);
                // 先验消费层：屏障真的拦住敌方、放行己方
                Assert.IsFalse(TargetValidity.CheckRestrictions(null, "角色", card, 2, g.PlayerManager),
                    "JZ008：★敌方来源必须被屏障拦住");
                Assert.IsTrue(TargetValidity.CheckRestrictions(null, "角色", card, 1, g.PlayerManager),
                    "JZ008：己方来源不受屏障限制");
                Assert.IsTrue(card.HasActiveKeyword("屏障"), "JZ008：★进场后必须真的拿到【屏障】");
                Assert.AreEqual(ZoneScope.AreaZone, e.Scope, "JZ008：角色在场期生效");
                Assert.IsTrue(Grants(e, "Keyword", "屏障"), "JZ008：必须授予 Keyword:屏障");
                n++;
            }

            // ---- CQ023：附属，结附于本方人类角色 ----
            {
                var t = JzWmFixture.Load("CQ", "CQ023_duangangjian");
                var e = Find(t, "CQ023_1_Barrier");

                var host = JzWmFixture.Field(g, JzWmFixture.Probe("kwfam_host", "人类"), 1, 0);
                var att = g.CardManager.CreateCardInstance(t, 1);
                g.ZoneManager.AttachAndRegister(att, host);
                Assert.AreEqual(CardZone.AttachedZone, att.CurrentZone, "前置：附属应住在附属区");

                // 先验消费层：真实拦敌方
                Assert.IsFalse(TargetValidity.CheckRestrictions(null, "附属", att, 2, g.PlayerManager),
                    "CQ023：★敌方来源必须被屏障拦住");
                Assert.IsTrue(TargetValidity.CheckRestrictions(null, "附属", att, 1, g.PlayerManager),
                    "CQ023：己方来源不受屏障限制");
                Assert.IsTrue(att.HasKeyword("屏障"),
                    "CQ023：★运行期账本必须真的登记上【屏障】（不能只靠模板回退）");
                Assert.AreEqual(ZoneScope.AttachTarget, e.Scope,
                    "CQ023：附属必须声明 `AttachTarget`（出厂 AreaZone 在附属区一条都登记不上）");
                Assert.IsTrue(Grants(e, "Keyword", "屏障"), "CQ023：必须授予 Keyword:屏障");
                n++;
            }

            Assert.AreEqual(2, n, "屏障族 2 张必须全部验到");
        }

        // ==================== ⑥ 混乱（2 张） ====================

        /// <summary>
        /// 混乱：`ConfusionEntryRule.HasConfusion` 读运行期关键字 ∪ 模板固有 ⇒ `HasActiveKeyword` 必须为真。
        /// </summary>
        [Scenario("SCN-KWFAM-CONFUSION")]
        public void Test族_混乱实机授予()
        {
            var g = JzWmFixture.Game();
            int n = 0;
            foreach (var (pack, file, eid) in new[]
            {
                ("CQ", "CQ027_gugenlingzhu",        "CQ027_1_Confusion"),
                ("XG", "XG031_mizhicuimilakuiya",   "XG031_2_Confusion"),
            })
            {
                var t = JzWmFixture.Load(pack, file);
                var e = Find(t, eid);
                var card = JzWmFixture.Field(g, t, 1, 0);
                Assert.IsTrue(ConfusionEntryRule.HasConfusion(card),
                    file + "：★进场后混乱判定必须为真（否则进场不随机落点）");
                Assert.AreEqual(ZoneScope.AreaZone, e.Scope, file + "：混乱在场期生效");
                Assert.IsTrue(Grants(e, "Keyword", "混乱"), file + "：必须授予 Keyword:混乱");
                n++;
            }
            Assert.AreEqual(2, n, "混乱族 2 张必须全部验到");
        }

        // ==================== ⑦ 护卫1（2 张） ====================

        /// <summary>
        /// 护卫1：`GuardAllocationRule` 读的是 **`Attribute:护卫`**，不是 Keyword
        /// ⇒ 只写 `Keyword:护卫` 等于没接线（JZ072 踩过）。
        /// </summary>
        [Scenario("SCN-KWFAM-GUARD")]
        public void Test族_护卫1落属性通道()
        {
            var g = JzWmFixture.Game();
            int n = 0;
            foreach (var (pack, file, eid) in new[]
            {
                ("JZ", "JZ044_luoshanjixunjing", "JZ044_K_Guard1"),
                ("TK", "TK006_xianlingdoushi",   "TK006_1_Guard1"),
            })
            {
                var t = JzWmFixture.Load(pack, file);
                var e = Find(t, eid);
                var card = JzWmFixture.Field(g, t, 1, 0);
                // 先验消费层：属性通道真的到 1
                Assert.AreEqual(1, card.GetAttribute("护卫"),
                    file + "：★进场后 `Attribute:护卫` 必须真的是 1（否则伤害分配拦不住）");
                Assert.AreEqual(ZoneScope.AreaZone, e.Scope, file + "：护卫在场期生效");
                Assert.IsTrue(Grants(e, "Attribute", "护卫"), file + "：护卫必须走 **Attribute** 通道（不是 Keyword）");
                n++;
            }
            Assert.AreEqual(2, n, "护卫族 2 张必须全部验到");
        }

        // ==================== ⑧ 迟缓（2 张） ====================

        /// <summary>
        /// 迟缓：`SlowKeywordRule` 在 `ZoneManager.MoveToArea`（唯一进场出口）判定 ⇒ 进场**即横置**。
        /// 判别力：把授予改成 `Keyword:迟钝` 之类错字 ⇒ 进场不横置 → 红。
        /// </summary>
        [Scenario("SCN-KWFAM-SLOW")]
        public void Test族_迟缓进场即横置()
        {
            var g = JzWmFixture.Game();
            int n = 0;
            foreach (var (pack, file, eid) in new[]
            {
                ("JZ", "JZ049_panshanxingshi", "JZ049_1_Slow"),
                ("TK", "TK001_xingshi",        "TK001_1_Slow"),
            })
            {
                var t = JzWmFixture.Load(pack, file);
                var e = Find(t, eid);
                // 先验消费层：进场即横置
                var card = JzWmFixture.Field(g, t, 1, 0);
                Assert.IsTrue(card.IsTapped, file + "：★带迟缓的角色进地区必须**横置**");
                Assert.IsTrue(Grants(e, "Keyword", SlowKeywordRule.Keyword),
                    file + "：迟缓必须授予 `SlowKeywordRule.Keyword`（字面必须与消费点一致）");
                n++;
            }
            // 负例
            var plain = JzWmFixture.Field(g, JzWmFixture.Probe("kwfam_slow_plain"), 1, 0);
            Assert.IsFalse(plain.IsTapped, "没有迟缓的角色进场不横置");
            Assert.AreEqual(2, n, "迟缓族 2 张必须全部验到");
        }

        // ==================== ⑨ 传闻（1 张） ====================

        /// <summary>
        /// 传闻：**卡面固有**的触发类关键词——卡面只声明「持续授予 `Keyword:传闻`」，
        /// 触发形态由 `KeywordEffects._triggerTemplates`（`Famous()`，带 `CollectOnInherentKeyword`）
        /// 在 `TriggerRegistry` 的"固有关键词触发"通道**合成**，收集时逐层过：
        ///   ① 自身是事件主体 ② 生效区（模板声明＝墓地） ③ 来源区＝手牌/牌库 ④ 有合法目标。
        /// 判别力：把来源区门禁去掉 ⇒ 场上死亡进墓地也收 → 负例红。
        /// </summary>
        [Scenario("SCN-KWFAM-FAMOUS")]
        public void Test族_传闻只认手牌牌库进墓地()
        {
            var g = BtFixture.Game();
            var t = JzWmFixture.Load("CQ", "CQ032_xunyoudeligelaituo");
            var e = Find(t, "CQ032_1_Famous");
            Assert.AreEqual(EffectTiming.Continuous, e.Timing,
                "卡面这一条是持续词条（触发形态由 `_triggerTemplates` 合成，不要求卡脚本再写一条）");
            Assert.IsTrue(Grants(e, "Keyword", FamousKeywordRule.Keyword),
                "必须授予 Keyword:传闻（字面必须与 `FamousKeywordRule.Keyword` 一致）");
            Assert.AreEqual("传闻", FamousKeywordRule.Keyword, "关键词字面不得漂移");

            // ---- 正例：从手牌置入墓地 ⇒ 收集到 ----
            var fromHand = BtFixture.Hand(g, "CQ032_xunyoudeligelaituo", 1);
            JzWmFixture.Field(g, JzWmFixture.Probe("fam_effect_host"), 2);
            WmFeedbackD3Tests.SendByRealEffect(g, fromHand);
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.SealedZone, fromHand.CurrentZone,
                "★实卡效果弃牌后，固有传闻必须结算并封印");

            // ---- 负例：场上角色死亡进墓地不触发 ----
            var onField = JzWmFixture.Field(g, t, 1, 0);
            g.ZoneManager.MoveToGraveyard(onField, 1);
            var denied = Collect(g, GameEvent.OnEnterGraveyard, new TriggerContext
            {
                SourceCard = onField,
                PreviousZone = CardZone.AreaZone,
                TriggeringPlayerId = 1,
            }, onField);
            Assert.IsFalse(denied.Any(x => ReferenceEquals(x.Source, onField)),
                "场上死亡进墓地**不**触发传闻（来源区门禁＝手牌/牌库）");
        }

        /// <summary>用真实 `GameEventBus` + `TriggerRegistry` 收集一次事件（与生产广播同一套收集逻辑）。</summary>
        private static List<StackEffectInstance> Collect(
            GameInitializer g, GameEvent evt, TriggerContext ctx, params CardInstance[] cards)
        {
            var bus = new GameEventBus();
            var found = new List<StackEffectInstance>();
            var registry = new TriggerRegistry(bus)
            {
                EffectEngineRef = g.EffectEngine,
                GetAllInstances = () => cards.ToList(),
                RunTriggerPhase = list => found.AddRange(list),
            };
            Assert.IsNotNull(registry, "收集器不得为空");
            bus.Emit(evt, ctx);
            return found;
        }
    }
}
