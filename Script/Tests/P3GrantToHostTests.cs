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
    /// 【P3·D】持续授予的落点＝**结附宿主**（`EffectData.GrantToHost`），按用户 2026-09 口径：
    ///  · 卡文"受此结附的角色获得X" → 授予**宿主**（结附的角色），**不是**附属自己；
    ///  · 附属未结附于卡（无宿主）→ **不授予**；
    ///  · 附属离场/被消灭 → 从**宿主**精确撤销（登记记录记住落点 UID）。
    /// 覆盖卡：**JC116 柯尔特巨蟒左轮**（宿主获得黑刀）、**JC073 苏族捕梦网**（宿主获得白眼与屏障）。
    /// </summary>
    public class P3GrantToHostTests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/JC/";

        private static GameInitializer NewGame(int areas = 1)
        {
            var game = new GameInitializer { DebugSeed = 89 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            return game;
        }

        private static PlayerCardData Load(string fileName)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(Dir + fileName + ".tres");
            if (tmpl != null) CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static string FirstArea(GameInitializer game)
        {
            var uids = game.AreaManager?.GetOrderedAreaUids();
            return (uids != null && uids.Count > 0) ? uids[0] : "AreaSlot_1";
        }

        private static PlayerCardData Probe(string uid, CardCategory category = CardCategory.Character)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = 0,
                CategoryFlag = category, Defense = 1,
            };
            tmpl._effectsInjected = true;
            return tmpl;
        }

        /// <summary>把附属结附到宿主（模拟生产路径的结附落地 + 持续效果登记）。</summary>
        private static void Attach(GameInitializer game, CardInstance host, CardInstance attachment)
        {
            attachment.IsAttached = true;
            attachment.AttachedTo = host;
            host.AttachedCards.Add(attachment);
            game.ZoneManager.MoveToAttachedZone(attachment, host.ZoneDetailId ?? FirstArea(game), attachment.ControllerId);
            EffectEngine.Instance.RegisterPersistent(attachment);
        }

        private static EffectData FindEffect(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        // ==================== ① 结构 ====================

        public void TestGrantToHost_结构()
        {
            var revolver = Load("JC116_keertejumangzuolun");
            var e116 = FindEffect(revolver, "JC116_B_GrantBlackBladeToHost");
            Assert.IsNotNull(e116, "JC116 应有『宿主获得黑刀』持续效果");
            Assert.IsTrue(e116.GrantToHost, "授予落点＝宿主");
            Assert.AreEqual("Icon", e116.ContinuousGrants[0].Kind, "授予图标");
            Assert.AreEqual("黑刀", e116.ContinuousGrants[0].Value, "黑刀");

            var dream = Load("JC073_suzubumengwang");
            var e73 = FindEffect(dream, "JC073_A_GrantWhiteEyeAndBarrierToHost");
            Assert.IsNotNull(e73, "JC073 应有『宿主获得白眼与屏障』持续效果");
            Assert.IsTrue(e73.GrantToHost, "授予落点＝宿主");
            Assert.AreEqual(3, e73.ContinuousGrants.Count, "白眼（Icon）+ 先手调查（Attribute）+ 屏障");
        }

        // ==================== ② JC116：宿主获得黑刀，附属自身不获得 ====================

        public void TestGrantToHost_宿主获得黑刀()
        {
            var game = NewGame();
            string area = FirstArea(game);

            var host = game.CardManager.CreateCardInstance(Probe("TS_gth_host"), 1);
            game.ZoneManager.MoveToArea(host, area, 1);
            var revolver = game.CardManager.CreateCardInstance(Load("JC116_keertejumangzuolun"), 1);

            Attach(game, host, revolver);

            Assert.IsTrue(host.HasIcon("黑刀"), "**宿主**获得黑刀（附属于宿主的作用）");
            Assert.IsFalse(revolver.HasIcon("黑刀"), "附属自身不获得黑刀（授予落点＝宿主）");

            // 附属离场 → 从宿主精确撤销
            EffectEngine.Instance.UnregisterPersistent(revolver);
            Assert.IsFalse(host.HasIcon("黑刀"), "附属注销 → 宿主身上的黑刀被撤销");
        }

        // ==================== ③ JC073：宿主获得白眼与屏障（屏障生效于目标合法性） ====================

        [Scenario("SCN-JC-ADMIT-073-GRANT")]
        public void TestGrantToHost_宿主获得白眼与屏障()
        {
            var game = NewGame();
            string area = FirstArea(game);

            var host = game.CardManager.CreateCardInstance(Probe("TS_gth_host2"), 1);
            game.ZoneManager.MoveToArea(host, area, 1);
            var dream = game.CardManager.CreateCardInstance(Load("JC073_suzubumengwang"), 1);

            Assert.IsFalse(TargetValidity.IsBarrierBlocking(host, 2), "前置：宿主还没有屏障（敌方可以指定）");

            Attach(game, host, dream);

            Assert.IsTrue(host.HasIcon("白眼"), "宿主获得白眼");
            Assert.IsTrue(host.HasKeyword("屏障"), "宿主获得屏障（关键字）");
            Assert.IsTrue(TargetValidity.IsBarrierBlocking(host, 2), "屏障生效：**敌方**来源不能把宿主指定为目标");
            Assert.IsFalse(TargetValidity.IsBarrierBlocking(host, 1), "屏障只挡敌方：己方来源不受限制");
        }

        // ==================== ④ 无宿主不授予 ====================

        public void TestGrantToHost_无宿主不授予()
        {
            var game = NewGame();
            string area = FirstArea(game);

            // 未结附于卡：直接把附属放到附属区（AttachedTo 为空）
            var revolver = game.CardManager.CreateCardInstance(Load("JC116_keertejumangzuolun"), 1);
            game.ZoneManager.MoveToAttachedZone(revolver, area, 1);
            EffectEngine.Instance.RegisterPersistent(revolver);

            Assert.IsFalse(revolver.HasIcon("黑刀"), "无宿主 → 不授予（也不授予附属自身）");
            Assert.IsNull(revolver.AttachedTo, "前置：确实没有宿主");
        }

        // ==================== ⑤ 生产路径全量：所有「授予宿主」卡结附后必须兑现 ====================

        /// <summary>
        /// 为什么必须有这一条（2026-11-26）：上面 ①②③ 的 `Attach` 辅助是**先绑 `AttachedTo` 再登记**，
        /// 它永远走不到生产路径的中间态，所以一直绿。生产路径 `ZoneManager.AttachAndRegister` 的顺序是
        /// 「`MoveToAttachedZone`（内部 `FireMoved` → `ReevaluatePrereqs` 首次登记）→ 再绑双向引用」，
        /// 首次登记时 `AttachedTo` 还是 null ⇒ `ResolveGrantTarget` 返回 null、整批授予被跳过；
        /// 而 `RegisterPersistent` 的**整卡去重**（`HasAnyContinuousFor`）已把这轮记成"登记过了"，
        /// 绑定后的补登记被直接 return ⇒ 宿主授予**永久缺失**（CQ023 实测：宿主拿不到黑刀/黑星/+1防御/领袖）。
        /// 修法见 `ZoneManager.AttachAndRegister`：补登记前先 `UnregisterContinuous`。
        ///
        /// 本用例逐卡走**真实生产路径**，断言节点自己声明的每一项授予都落在宿主身上 —— 判据由
        /// `ContinuousGrants` 驱动，不写死每张卡的期望值，新增"授予宿主"卡只需往表里加一行。
        /// 已排除：`TK002`（结附于**地区**，走 `ResolveGrantTarget` 的 ② 分支，不受绑定时序影响）、
        /// `JC028`（授予挂在该卡的 `FormChange` 形态表里，必须先变身成「鲜血」才生效，由 P4FormChangeTests 覆盖）、
        /// `JZ021_2`/`WM020_2`/`WM020_3`/`WM075_3`（授予带前提：先手标志／秘社标志／宿主子类别，
        /// 默认局面不成立，属"有条件授予"，由各自卡级用例覆盖）。
        /// </summary>
        [Scenario("SCN-JC-ADMIT-073-GRANT")]
        public void TestGrantToHost_生产路径结附后全部兑现()
        {
            var cases = new (string Dir, string File, string EffectId)[]
            {
                ("CQ/", "CQ015_yuantuabishuangjian", "CQ015_2_GrantBladesAndAbility"),
                ("CQ/", "CQ023_duangangjian", "CQ023_2_GrantToHost"),
                ("CQ/", "CQ038_tianzhicongyun", "CQ038_2_GrantToHost"),
                ("JC/", "JC019_mierdundezhenmoqiang", "JC019_1_GrantBlackBladeAndAbility"),
                ("JC/", "JC036_chuyong", "JC036_A_EmbraceHost"),
                ("JC/", "JC073_suzubumengwang", "JC073_A_GrantWhiteEyeAndBarrierToHost"),
                ("JC/", "JC082_suoyazhishu", "JC082_A_LendGrantWhiteEye"),
                ("JC/", "JC089_duxuezuzhou", "JC089_A_CursedHostGrants"),
                ("JC/", "JC116_keertejumangzuolun", "JC116_B_GrantBlackBladeToHost"),
                ("JZ/", "JZ021_xianzizhiyiciqing", "JZ021_1_GrantFairySubCategory"),
                ("JZ/", "JZ039_emociqing", "JZ039_1_GrantToHost"),
                ("JZ/", "JZ057_kulouwenshen", "JZ057_1_GrantDefenseAndUndeadSkull"),
                ("JZ/", "JZ076_datiangouwenshen", "JZ076_1_GrantGuardAndCrook"),
                ("LC/", "LC025_baiyinbishou", "LC025_2_GrantBlackBladeAndTrauma"),
                ("WM/", "WM020_aodexiusiExingwaiguge", "WM020_1_HostIconsAndDefense"),
                ("WM/", "WM038_xintulaoyin", "WM038_1_HostGainsCultist"),
                ("WM/", "WM064_jumangwenshen", "WM064_2_HostGrants"),
                ("XQ/", "XQ014_xianxue", "XQ014_A_GrantHostDefenseAndBlade"),
                ("XQ/", "XQ047_fangdanzhanshubeixin", "XQ047_2_GrantHostDefense"),
            };

            var fails = new List<string>();
            int checkedGrants = 0;

            foreach (var c in cases)
            {
                var tmpl = LoadFrom(c.Dir, c.File);
                Assert.IsNotNull(tmpl, $"模板加载失败：{c.Dir}{c.File}（表里的文件名/目录写错了？）");
                var e = FindEffect(tmpl, c.EffectId);
                if (e == null) { fails.Add($"{c.File}: 找不到节点 {c.EffectId}"); continue; }
                Assert.IsTrue(e.GrantToHost, $"{c.File}/{c.EffectId} 必须声明 `GrantToHost = true`");

                var game = NewGame(1);
                string area = FirstArea(game);

                // 宿主＝正面人类角色（「人类」是 JC036 的**移除**对象，其它卡的追加子类别与它不冲突）
                var hostTmpl = new PlayerCardData
                {
                    UID = "gth_host_" + c.File,
                    CardName = "探针_宿主_" + c.File,
                    Cost = 0, CategoryFlag = CardCategory.Character, Defense = 3,
                    SubCategories = new Array<string>(), Colors = new Array<CardColor>(),
                };
                hostTmpl.Colors.Add(CardColor.Brown);
                hostTmpl.SubCategories.Add("人类");
                hostTmpl._effectsInjected = true;

                var host = game.CardManager.CreateCardInstance(hostTmpl, 1);
                game.ZoneManager.MoveToArea(host, area, 1);

                var before = new System.Collections.Generic.Dictionary<string, int>();
                foreach (var g in e.ContinuousGrants)
                    if (g != null && g.Kind == "Attribute") before[g.Value] = host.GetAttribute(g.Value);

                var att = game.CardManager.CreateCardInstance(tmpl, 1);
                game.ZoneManager.AttachAndRegister(att, host);   // ← 生产路径（不是本文件上半那个 Attach 辅助）

                if (att.CurrentZone != CardZone.AttachedZone)
                {
                    fails.Add($"{c.File}: 结附未落地（CurrentZone={att.CurrentZone}），" +
                              $"卡级结附目标与探针不匹配？");
                    continue;
                }

                foreach (var g in e.ContinuousGrants)
                {
                    if (g == null || string.IsNullOrEmpty(g.Value)) continue;
                    checkedGrants++;
                    switch (g.Kind)
                    {
                        case "Icon":
                            if (!host.HasIcon(g.Value)) fails.Add($"{c.File}: 宿主未获得图标［{g.Value}］");
                            break;
                        case "Attribute":
                            int was = before.TryGetValue(g.Value, out var v0) ? v0 : 0;
                            int delta = g.Amount == 0 ? 1 : g.Amount;   // JC089 的「防御」是 Amount = -1（宿主 -1 防御）
                            int now = host.GetAttribute(g.Value);
                            bool missed = delta > 0 ? now < was + delta : now > was + delta;
                            if (missed)
                                fails.Add($"{c.File}: 宿主属性「{g.Value}」{was}→{now}，应 {(delta > 0 ? "+" : "")}{delta}");
                            break;
                        case "Keyword":
                            if (!host.HasActiveKeyword(g.Value)) fails.Add($"{c.File}: 宿主未获得关键词「{g.Value}」");
                            break;
                        case "SubCategory":
                            if (!host.HasSubCategory(g.Value)) fails.Add($"{c.File}: 宿主未获得子类别「{g.Value}」");
                            break;
                        case "SubCategoryRemove":
                            if (host.HasSubCategory(g.Value)) fails.Add($"{c.File}: 宿主的子类别「{g.Value}」应被移除");
                            break;
                    }
                }
            }

            Assert.AreEqual(0, fails.Count,
                "「授予宿主」在生产路径上仍有缺失：\n  " + string.Join("\n  ", fails));
            Assert.IsTrue(checkedGrants >= 40, $"（口径自检）应覆盖 ≥40 项授予，实际 {checkedGrants}");
        }

        private static PlayerCardData LoadFrom(string dir, string file)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(
                "res://Cards/Data/PlayerCards/" + dir + file + ".tres");
            if (tmpl != null) CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }
    }
}
