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
    /// 【同时伤害的判定一致性（用户口径 2026-11-01 · 方案 B）】
    ///
    /// **问题**：一次"群体伤害"（战斗伤害分配 / 群体效果伤害）在规则上是**同时**发生的，但实现是逐张串行落地；
    /// 而灵体防止（`DamageRules.IsSpiritPrevention`）读的是**此刻**该地区的魔法领域图标数。
    /// 于是"先打死带图标的友方角色 ⇒ 灵体的图标比较翻面 ⇒ 灵体吃伤害死亡"。
    /// 用户举例：我方地区 1 个灵体 A ＋ 2 个非灵体 B/C（都带领域图标），对手该地区也有 2 张带图标的角色；
    /// 一次"对该地区所有角色造成 1 点伤害"若先把 B、C 打死，A 就会死 —— 按规则 A 无论如何都不该死。
    ///
    /// **修法（方案 B，不是"判定取快照"）**：批内伤害**照常立刻落地**（伤害标记不改变地区图标/在场集合），
    /// 但**死亡与离场推迟到批末**（`CardManager.BeginDeathBatch/EndDeathBatch`）⇒ 批内任何"分配时判定"
    /// 看到的都是同一份场面。批次挂在四个"同时伤害"入口：群体效果 / 顺序群体 / 多目标 / 战斗伤害分配。
    /// 批**不跨挂起**（`EffectEngine.SuspendChainForInput` 会先冲刷），批末死亡触发放进同一触发批次（一窗排序）。
    /// </summary>
    public class P3SimultaneousDamageTests : TestRunner
    {
        private static GameInitializer NewGame(int areas = 2)
        {
            var game = new GameInitializer { DebugSeed = 977 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            return game;
        }

        private static List<string> Areas(GameInitializer game) => game.AreaManager.GetOrderedAreaUids();

        /// <summary>带 1~2 个魔法领域的角色探针（`spirit` 时通过持续授予获得【灵体】）。</summary>
        private static PlayerCardData Probe(string uid, bool spirit = false, int defense = 1,
            int icons = 1, MagicDomain domain = MagicDomain.Star)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = 1,
                CategoryFlag = CardCategory.Character, Defense = defense,
            };
            for (int i = 0; i < icons; i++) tmpl.MagicDomains.Add(domain);
            if (spirit)
            {
                tmpl.EffectDataList.Add(new EffectData
                {
                    EffectId = uid + "_spirit", Timing = EffectTiming.Continuous, Scope = ZoneScope.AreaZone,
                    ContinuousGrants = new Array<EffectGrant>
                        { new EffectGrant { Kind = "Keyword", Value = "灵体", Amount = 1 } },
                });
            }
            tmpl._effectsInjected = true;
            return tmpl;
        }

        private static CardInstance OnField(GameInitializer game, PlayerCardData tmpl, int playerId, string area)
        {
            var card = game.CardManager.CreateCardInstance(tmpl, playerId);
            game.ZoneManager.MoveToArea(card, area, playerId);   // 进入争夺区即登记持续效果（含【灵体】）
            return card;
        }

        /// <summary>"对该地区所有角色造成 N 点伤害"的探针效果（群体＝`MassMode.AllInArea`）。</summary>
        private static PlayerCardData MassDamageSource(string uid, int dmg = 1)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = 1,
                CategoryFlag = CardCategory.Character, Defense = 5,
            };
            tmpl.EffectDataList.Add(new EffectData
            {
                EffectId = uid + "_mass_dmg",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    MassMode = MassMode.AllInArea,
                    IncludeCovert = true,
                    NeedsSelection = false,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.DealDamage, Args = new Array<string> { dmg.ToString() } },
                },
            });
            tmpl._effectsInjected = true;
            return tmpl;
        }

        private static EffectData FindEffect(PlayerCardData t, string id)
        {
            if (t?.EffectDataList == null) return null;
            foreach (var e in t.EffectDataList) if (e != null && e.EffectId == id) return e;
            return null;
        }

        /// <summary>
        /// 用户描述的那个地区（刻意让**灵体 A 最后入场**，群体集合＝地区区域列表顺序）：
        ///   我方(P1)：B(2 图标) ＋ C(2 图标) ＋ A(灵体，0 图标)  → 我方合计 4
        ///   对手(P2)：D(1 图标) ＋ E(1 图标)                      → 对手合计 2
        /// 批开始时 2 &lt; 4 ⇒ 灵体**防止**；若 B/C 先死再结算 A，则 2 &lt; 0 ⇒ 翻成不防止（＝用户报的 bug）。
        /// </summary>
        private static (CardInstance a, CardInstance b, CardInstance c, CardInstance d, CardInstance e)
            SetupUserScenario(GameInitializer game, string area)
        {
            var b = OnField(game, Probe("TS_sim_b", icons: 2, domain: MagicDomain.Star), 1, area);
            var c = OnField(game, Probe("TS_sim_c", icons: 2, domain: MagicDomain.Mind), 1, area);
            var d = OnField(game, Probe("TS_sim_d", icons: 1, domain: MagicDomain.Death), 2, area);
            var e = OnField(game, Probe("TS_sim_e", icons: 1, domain: MagicDomain.Blood), 2, area);
            var a = OnField(game, Probe("TS_sim_a", spirit: true, icons: 0), 1, area);   // 灵体最后入场
            Assert.IsTrue(DamageRules.IsSpirit(a), "前置：A 是灵体");
            return (a, b, c, d, e);
        }

        // ==================== ① 对照：不带批次（旧行为）会翻面 —— 证明用例真能复现该 bug ====================

        public void TestSimDamage_对照_不带批次时灵体会被翻面()
        {
            var game = NewGame();
            var area = Areas(game)[0];
            var (a, b, c, d, e) = SetupUserScenario(game, area);

            // 逐张串行、立刻判死（＝改造前的行为）
            game.CardManager.DealDamageToInstance(b, 1);
            game.CardManager.DealDamageToInstance(c, 1);
            game.CardManager.DealDamageToInstance(d, 1);
            game.CardManager.DealDamageToInstance(e, 1);
            game.CardManager.DealDamageToInstance(a, 1);

            Assert.AreEqual(CardZone.Graveyard, a.CurrentZone,
                "对照（旧行为）：B/C 先死 ⇒ 我方图标 4→0 < 对手 2 ⇒ 灵体判定翻面 ⇒ A 吃伤害死亡（这正是用户报的 bug）");
        }

        // ==================== ② 批内致死不立刻离场；批末统一结算 ====================

        public void TestSimDamage_批内致死不立刻离场_批末才结算()
        {
            var game = NewGame();
            var area = Areas(game)[0];
            var (a, b, c, d, e) = SetupUserScenario(game, area);

            game.CardManager.BeginDeathBatch();
            game.CardManager.DealDamageToInstance(b, 1);
            Assert.IsTrue(b.IsDead(), "伤害立刻落地（B 已满足死亡判据）");
            Assert.AreEqual(CardZone.AreaZone, b.CurrentZone, "批内**不离场**：B 仍在地区（灵体判定要看到同一份场面）");
            Assert.IsTrue(b.IsDying, "批内标记『已死待离场』⇒ 群体集合不会再命中它");
            Assert.IsTrue(DamageRules.IsSpiritPrevention(a, game.ZoneManager),
                "标记待离场不影响灵体计数：B 仍留在地区，图标仍计入我方（4:2 ⇒ 防止）");

            game.CardManager.DealDamageToInstance(c, 1);
            game.CardManager.DealDamageToInstance(d, 1);
            game.CardManager.DealDamageToInstance(e, 1);
            game.CardManager.DealDamageToInstance(a, 1);
            Assert.AreEqual(0, a.Damage, "批内轮到 A 时场面仍是 4:2 ⇒ 灵体照常防止");

            game.CardManager.EndDeathBatch();
            Assert.AreEqual(CardZone.Graveyard, b.CurrentZone, "批末统一结算：B 进墓地");
            Assert.AreEqual(CardZone.Graveyard, c.CurrentZone, "C 进墓地");
            Assert.AreEqual(CardZone.AreaZone, a.CurrentZone, "A 留在场上、没有伤害");
        }

        // ==================== ③ 群体效果伤害（真实执行体）：A 最后结算也照样防止 ====================

        public void TestSimDamage_群体效果伤害_灵体排在死者之后仍防止()
        {
            var game = NewGame();
            var area = Areas(game)[0];
            var (a, b, c, d, e) = SetupUserScenario(game, area);

            // 效果来源放在**另一个地区**（它不参与本地区的群体集合，也不影响本地区图标计数）
            var srcTmpl = MassDamageSource("TS_sim_src");
            var src = OnField(game, srcTmpl, 2, Areas(game)[1]);
            var effect = FindEffect(srcTmpl, "TS_sim_src_mass_dmg");
            Assert.IsNotNull(effect, "探针效果应存在");

            EffectEngine.Instance.ResolveEffect(effect, src, null, area);

            Assert.AreEqual(0, a.Damage, "A（灵体）：同批内我方图标未被击穿 ⇒ 伤害被防止");
            Assert.AreEqual(CardZone.AreaZone, a.CurrentZone, "A 不死、留在场上");
            Assert.AreEqual(CardZone.Graveyard, b.CurrentZone, "B 被这 1 点伤害致死（批末离场）");
            Assert.AreEqual(CardZone.Graveyard, c.CurrentZone, "C 同样致死");
            Assert.AreEqual(CardZone.Graveyard, d.CurrentZone, "D（对手）致死");
            Assert.AreEqual(CardZone.Graveyard, e.CurrentZone, "E（对手）致死");
        }

        // ==================== ④ 战斗伤害分配：先杀图标卡、再打灵体，也照样防止 ====================

        /// <summary>
        /// 战斗伤害分配是"玩家一次把 N 点分配给多张卡"，与群体效果同属**同时伤害分配**。
        /// 本用例复刻 `CombatManager` 分配循环（批内逐目标落地、批末统一判死）。
        /// </summary>
        public void TestSimDamage_战斗伤害分配_先杀图标卡再打灵体仍防止()
        {
            var game = NewGame();
            var area = Areas(game)[0];
            var (a, b, c, d, e) = SetupUserScenario(game, area);

            // ＝CombatManager 分配循环（BeginDeathBatch → 逐目标 DealDamageToInstance → EndDeathBatch）
            game.CardManager.BeginDeathBatch();
            try
            {
                game.CardManager.DealDamageToInstance(b, 1);   // 分配顺序刻意先杀我方带图标的
                game.CardManager.DealDamageToInstance(c, 1);
                game.CardManager.DealDamageToInstance(a, 1);   // 最后才分配灵体
            }
            finally
            {
                game.CardManager.EndDeathBatch();
            }

            Assert.AreEqual(0, a.Damage, "分配批次内我方图标未被击穿 ⇒ 灵体防止（旧实现此处会吃 1 点并死亡）");
            Assert.AreEqual(CardZone.AreaZone, a.CurrentZone, "A 留在场上");
            Assert.AreEqual(CardZone.Graveyard, b.CurrentZone, "B 死");
            Assert.AreEqual(CardZone.Graveyard, c.CurrentZone, "C 死");
            Assert.AreEqual(CardZone.AreaZone, d.CurrentZone, "未分配到伤害的 D 不受影响");
            Assert.AreEqual(CardZone.AreaZone, e.CurrentZone, "未分配到伤害的 E 不受影响");
        }

        // ==================== ⑤ 嵌套批次安全（深度计数） ====================

        public void TestSimDamage_批次嵌套_内层结束不提前冲刷()
        {
            var game = NewGame();
            var area = Areas(game)[0];
            var (a, b, c, d, e) = SetupUserScenario(game, area);

            game.CardManager.BeginDeathBatch();
            game.CardManager.BeginDeathBatch();
            game.CardManager.DealDamageToInstance(b, 1);
            game.CardManager.EndDeathBatch();          // 内层结束：仍有外层 ⇒ 不冲刷
            Assert.AreEqual(CardZone.AreaZone, b.CurrentZone, "内层 EndDeathBatch 不提前结算死亡");
            Assert.IsTrue(game.CardManager.IsDeathBatchOpen, "外层批次仍开着");
            game.CardManager.EndDeathBatch();
            Assert.AreEqual(CardZone.Graveyard, b.CurrentZone, "最外层结束才结算死亡");
            Assert.IsFalse(game.CardManager.IsDeathBatchOpen, "批次已关闭");
        }
    }
}
