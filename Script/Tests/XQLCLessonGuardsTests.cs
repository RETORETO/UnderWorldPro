using System.Collections.Generic;
using Godot;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using static Script.Tests.XqLcFixRig;
using static Script.Tests.LessonGuardSrc;

namespace Script.Tests
{
    /// <summary>
    /// 【2026-11-11·教训落地批】把两批体检总结出的**结构性教训**做成守门用例。
    ///
    /// 与"某张卡做错了"不同，这里守的是**判据设计本身**的缺口——每条都对应一次真实漏测：
    ///  · **E1 交叉矩阵**：两个各自正确的套件（屏障套件 / 群体套件），**交叉点无人测** ⇒ 屏障被群体误剔。
    ///  · **C1 fallback 未被用到**：字段有缺省推导（`GetAllowedTargets()` 的类别默认）⇒ "声明缺失"不报错，
    ///    只表现为"能点、点了没反应"，任何"非空/能打出"的断言都看不见。
    ///  · **C4 有效类别单一入口**：目标筛选必须读 `HasSubCategory`（当前/有效类别），
    ///    直接读 `CurrentSubCategories` 会得到"显示是吸血鬼、判定仍是人类"。
    ///  · **候选入口穷举**：同一"某区可作目标"的语义有**三条手写实现**，
    ///    只测其中一条 ⇒ 另外两条漏区永远看不见（XQ004 就漏了堆叠区）。
    ///
    /// 反向验证纪律：每条用例都要能被"撤掉对应修复"弄红（见各套件注释）。
    /// </summary>
    public class BarrierTargetSemanticsMatrixTests : TestRunner
    {
        private static PlayerCardData CharProbe(string uid)
        {
            var t = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = 0,
                CategoryFlag = CardCategory.Character, Defense = 2,
            };
            t.SubCategories.Add("人类");
            t._effectsInjected = true;
            return t;
        }

        /// <summary>
        /// 【E1 矩阵】屏障的合法拦截面 = **被指定为目标** ∧ **敌方来源**。
        /// 两个维度必须**各自正反各测一次**，否则"无条件拦"与"完全不拦"都能蒙过去。
        ///
        /// 反验证：把 `TargetValidity` 的 `isTargeting` 判断去掉（恢复无条件判屏障）⇒ 第 3、4 条断言红。
        /// </summary>
        public void TestE1_BarrierMatrix_TargetingModeVsSide()
        {
            var game = NewGame();
            string area = FirstArea(game);
            var mine = OnField(game, CharProbe("T_e1_mine"), 1, area);
            var enemy = OnField(game, CharProbe("T_e1_enemy"), 2, area);
            // 授予放在**进场之后**：`MoveToArea` 会 `ReevaluatePrereqs`，探针没有持续效果，
            // 提前授予可能被重算清掉（这类"授予被重算洗掉"的坑在别处也踩过）。
            mine.Grant("Keyword", "屏障");
            enemy.Grant("Keyword", "屏障");
            Assert.IsTrue(enemy.HasActiveKeyword("屏障"), "前置：敌方角色带【屏障】");
            Assert.IsTrue(mine.HasActiveKeyword("屏障"), "前置：本方角色也带【屏障】");

            var pm = game.PlayerManager;

            // 维度①：被指定为目标（isTargeting=true）→ 敌方屏障必须拦；**本方自己的屏障不拦自己**
            Assert.IsFalse(TargetValidity.CheckRestrictions(null, "", enemy, 1, pm, isTargeting: true),
                "被指定为目标时，敌方屏障角色必须被拦（屏障的核心语义，不能被 E1 修复放松）");
            Assert.IsTrue(TargetValidity.CheckRestrictions(null, "", mine, 1, pm, isTargeting: true),
                "本方自己的屏障不拦本方来源（卡文是『不能被**敌方**…指定为目标』）");

            // 维度②：按条件扫集合（isTargeting=false）→ **两个都必须留下**
            Assert.IsTrue(TargetValidity.CheckRestrictions(null, "", enemy, 1, pm, isTargeting: false),
                "群体扫描不得把敌方屏障角色剔掉（E1 缺陷本体：屏障只拦『被指定为目标』）");
            Assert.IsTrue(TargetValidity.CheckRestrictions(null, "", mine, 1, pm, isTargeting: false),
                "群体扫描同样不得剔本方角色");

            // 维度③：源控制者未知（-1）→ 不拦（避免误伤；这是既有口径，防止有人把它改成 fail-closed）
            Assert.IsTrue(TargetValidity.CheckRestrictions(null, "", enemy, -1, pm, isTargeting: true),
                "来源控制者未知时不判屏障（否则无来源的效果会打到空气）");
        }

        /// <summary>
        /// 【E1 × 群体池】真实入口：`MassTargetPool.Collect` 的集合必须**包含**敌方屏障角色。
        /// 与上面那条的区别：这条走的是"取集合"的唯一实现，卡的是 E1 修复的**消费点**。
        ///
        /// 反验证：把 `MassTargetPool` 两处 `isTargeting: false` 去掉 ⇒ 本用例红。
        /// </summary>
        public void TestE1_MassCollect_IncludesEnemyBarrier()
        {
            var game = NewGame();
            string area = FirstArea(game);
            var src = OnField(game, CharProbe("T_e1_mass_src"), 1, area);
            var mine = OnField(game, CharProbe("T_e1_mass_mine"), 1, area);
            var enemy = OnField(game, CharProbe("T_e1_mass_enemy"), 2, area);
            enemy.Grant("Keyword", "屏障");

            var data = new EffectData
            {
                EffectId = "TS_e1_mass_all",
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    MassMode = MassMode.AllInArea,
                    NeedsSelection = false,
                },
            };

            var set = MassTargetPool.Collect(data, src, area, game.ZoneManager, game.CardManager, game.PlayerManager);
            Assert.IsTrue(set.Contains(enemy),
                $"群体集合必须包含**敌方屏障角色**（实际：{MassTargetPool.Describe(set)}）——屏障只拦『被指定为目标』");
            Assert.IsTrue(set.Contains(mine), "群体集合同样应包含本方角色");
            Assert.IsFalse(set.Contains(src), "未声明 `CanTargetSelf` ⇒ 集合排除来源自身（既有语义不能丢）");
        }

        /// <summary>
        /// 【E1 反方向守卫】为了绕过屏障而"把群体筛选整个关掉"是错的：
        /// `Friendly` 等精筛在群体池里**仍然生效**。这条防的是"修 E1 修过头"。
        /// </summary>
        public void TestE1_MassCollect_StillHonorsRestrictions()
        {
            var game = NewGame();
            string area = FirstArea(game);
            var src = OnField(game, CharProbe("T_e1_res_src"), 1, area);
            var mine = OnField(game, CharProbe("T_e1_res_mine"), 1, area);
            var enemy = OnField(game, CharProbe("T_e1_res_enemy"), 2, area);
            enemy.Grant("Keyword", "屏障");

            var spec = new TargetSpec
            {
                Kind = TargetKind.Character,
                MassMode = MassMode.AllInArea,
                NeedsSelection = false,
            };
            spec.Restrictions.Add(TargetRestriction.Friendly);
            var data = new EffectData { EffectId = "TS_e1_mass_friendly", Target = spec };

            var set = MassTargetPool.Collect(data, src, area, game.ZoneManager, game.CardManager, game.PlayerManager);
            Assert.IsTrue(set.Contains(mine), "本方角色应通过 `Friendly` 精筛");
            Assert.IsFalse(set.Contains(enemy),
                $"敌方角色不得进入『本方』集合——群体池只是**不判屏障**，不能连精筛一起放掉（实际：{MassTargetPool.Describe(set)}）");
        }
    }

    /// <summary>
    /// 【C1 教训】"字段有 fallback ⇒ 必须断言 fallback 没被用到"。
    ///
    /// 附属卡的宿主范围写在打上级的 `PlayerCardData.TargetRules`；一旦漏写，
    /// `GetAllowedTargets()` 会落到**类别默认推导**（角色/附属/秘社/地区/暗藏者 5 种）——
    /// 不报错、卡也能打出去，只是界面列出 5 种宿主、服务端又一律拒 ⇒ "能点、点了没反应"。
    /// 所以真正要守的不是"能不能打出"，而是"**有没有落到 fallback**"。
    /// </summary>
    public class AttachFallbackNotUsedTests : TestRunner
    {
        private static readonly string[] Dirs =
        {
            "res://Cards/Data/PlayerCards/XQ/",
            "res://Cards/Data/PlayerCards/LC/",
        };

        private static bool IsAttachment(PlayerCardData t)
            => t != null && (t.CategoryFlag & CardCategory.Attachment) != 0;

        private static void ForEachTemplate(System.Action<string, PlayerCardData> act, out int scanned)
        {
            scanned = 0;
            Cards.Effects.AllEffects.RegisterAll();
            foreach (var dir in Dirs)
            {
                var da = DirAccess.Open(dir);
                Assert.IsNotNull(da, $"无法打开卡目录 {dir}（扫空会让判据永远绿，故直接失败）");
                if (da == null) continue;
                foreach (var file in da.GetFiles())
                {
                    if (!file.EndsWith(".tres", System.StringComparison.Ordinal)) continue;
                    var tmpl = ResourceLoader.Load<PlayerCardData>(dir + file);
                    if (tmpl == null) continue;
                    // 🔴 必须先注入效果：`TargetRules` / `EffectDataList` 是**卡自己的 .cs 在运行期构造**的，
                    // raw `.tres` 里是空的。少了这一步，全部 17 张附属都会被误报成"没声明宿主"
                    // （首版本用例就栽在这里：假红 17 张）。
                    CardEffectFactory.EnsureEffects(tmpl);
                    scanned++;
                    act(file.Substring(0, file.Length - 5), tmpl);
                }
            }
        }

        /// <summary>
        /// 全库附属卡（XQ/LC）必须**显式声明** `TargetRules`。
        /// 违规卡一次性列全，避免"改一张跑一次"。
        /// </summary>
        public void TestC1_AllAttachmentsDeclareTargetRules()
        {
            var offenders = new List<string>();
            int attaches = 0;
            ForEachTemplate((name, tmpl) =>
            {
                if (!IsAttachment(tmpl)) return;
                attaches++;
                int decl = 0;
                if (tmpl.TargetRules != null)
                    foreach (var r in tmpl.TargetRules)
                        if (r != null && r.Kind != TargetKind.None) decl++;
                if (decl == 0) offenders.Add(name);
            }, out int scanned);

            Assert.IsTrue(scanned > 50, $"扫描到的卡模板太少（{scanned}），判据失去意义");
            Assert.IsTrue(attaches > 0, "没扫到任何附属卡，判据失去意义");
            Assert.AreEqual(0, offenders.Count,
                $"以下附属卡未声明 `TargetRules` ⇒ `GetAllowedTargets()` 会落到类别默认（5 种宿主），"
                + $"表现为『能点、点了没反应』：{string.Join("、", offenders)}");
        }

        /// <summary>
        /// **成因证据**：一张不声明 `TargetRules` 的附属，`GetAllowedTargets()` 会给出**多于一种**宿主
        /// （类别默认推导）。这条不是"要求它这样"，而是把 fallback 的**存在性**钉住——
        /// 将来若有人把 fallback 收紧成 fail-closed，本用例会红，作者必须同步更新这条期望（说明行为变了）。
        /// </summary>
        public void TestC1_EmptyTargetRulesReallyFallsBack()
        {
            var t = Probe("TS_c1_attach_no_rules", defense: -1, category: CardCategory.Attachment);
            var allowed = t.GetAllowedTargets();
            Assert.IsTrue(allowed != null && allowed.Count > 1,
                $"空 `TargetRules` 的附属应落到类别默认推导（多种宿主），实际：{(allowed == null ? "null" : allowed.Count.ToString())}"
                + " —— 若这里变红，说明 fallback 被改成 fail-closed，请同步更新 C1 的结论");
        }

        /// <summary>
        /// 真实卡锁点：XQ025 监控探头（C1 的当事卡）宿主**恰为地区**。
        /// 声明存在但写错种类，上面那条扫不出来，必须逐卡锁。
        /// </summary>
        public void TestC1_XQ025HostIsAreaOnly()
        {
            var tmpl = Load("XQ025_jiankongtantou");
            var allowed = tmpl.GetAllowedTargets();
            Assert.AreEqual(1, allowed.Count, $"XQ025 的宿主应只有 1 种（地区），实际：{DescribeKinds(allowed)}");
            Assert.AreEqual(TargetKind.Area, allowed[0], $"XQ025 的宿主必须是**地区**，实际：{DescribeKinds(allowed)}");
        }

        private static string DescribeKinds(List<TargetKind> list)
        {
            if (list == null || list.Count == 0) return "（空）";
            var parts = new List<string>();
            foreach (var k in list) parts.Add(k.ToString());
            return string.Join("、", parts);
        }
    }

    /// <summary>
    /// 【C4 教训】目标筛选只能读**有效子类别**（`HasSubCategory`：当前集合 ＋ 外部拥有者级改写），
    /// 不许直接读实例集合（`CurrentSubCategories.Contains`）——那是"显示是吸血鬼、判定仍是人类"的成因。
    /// 行为用例 + 源码契约**双保险**：行为用例挡不住"别处又写一遍"。
    /// </summary>
    public class SubCategoryEffectiveFilterTests : TestRunner
    {
        private static PlayerCardData SubProbe(string uid, string sub)
        {
            var t = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = 0,
                CategoryFlag = CardCategory.Character, Defense = 2,
            };
            if (!string.IsNullOrEmpty(sub)) t.SubCategories.Add(sub);
            t._effectsInjected = true;
            return t;
        }

        /// <summary>
        /// 行为：同一张卡，**只改当前子类别**，"非人类"筛选结果必须跟着变。
        /// 这正是 XQ008「非人类」的用户现象面：卡从"法师"被改写成"人类"后，就**不该**再被它消灭。
        ///
        /// 反验证：把 `NotCurrentSubCategory` 改成读 `CurrentSubCategories.Contains`（绕过外部改写）
        /// ⇒ 第 2 条断言红（改写项被忽略，判据仍认为它"不是人类"）。
        /// </summary>
        public void TestC4_NonHumanFilterReadsEffectiveCategory()
        {
            var game = NewGame();
            string area = FirstArea(game);
            var mage = OnField(game, SubProbe("T_c4_mage", "法师"), 2, area);

            var restrictions = new List<TargetRestriction> { TargetRestriction.NotCurrentSubCategory };
            Assert.IsTrue(TargetValidity.CheckRestrictions(restrictions, "人类", mage, 1, game.PlayerManager),
                "前置：法师不是人类 ⇒ 通过『非人类』筛选");

            // 运行期改写（等价于 XQ015 那类"拥有者级类别改写"落到实例上的效果）
            mage.CurrentSubCategories.Clear();
            mage.CurrentSubCategories.Add("人类");
            Assert.IsTrue(mage.HasSubCategory("人类"), "前置：改写后有效类别＝人类");

            Assert.IsFalse(TargetValidity.CheckRestrictions(restrictions, "人类", mage, 1, game.PlayerManager),
                "改写成人类后必须**不再**通过『非人类』筛选（筛选读的是当前/有效类别，不是印刷类别）");
        }

        /// <summary>
        /// 源码契约：筛选实现里不得直接读实例集合。
        /// 只扫 `TargetValidity.cs`（目标判定的单一真相源），先剔整行注释再判。
        /// </summary>
        public void TestC4_NoRawInstanceSubCategoryRead()
        {
            string src = StripCommentLines(Read("res://Script/Manager/TargetValidity.cs"));
            Assert.IsFalse(src.Contains("CurrentSubCategories.Contains", System.StringComparison.Ordinal),
                "`TargetValidity` 不得直接读 `CurrentSubCategories.Contains` —— 会漏掉外部类别改写，"
                + "统一走 `HasSubCategory`（有效类别单一入口）");
        }
    }

    /// <summary>
    /// XQ004 的服务端投影与免费打出直接核对候选 UID。无投影时的联机界面兜底仍用源码检查。
    /// </summary>
    public class CandidateEntryExhaustiveTests : TestRunner
    {
        private static void AssertStackTargets(GameInitializer game, CardInstance spell, params CardInstance[] expected)
        {
            var view = LegalityProjection.Build(game.CardManager, game.PlayerManager, game.TurnManager,
                game.ZoneManager, viewerPlayerId: spell.ControllerId);
            var entry = view?.PlayTargets.Find(x => x?.SourceUid == spell.UID);
            Assert.IsNotNull(entry, "合法性投影应包含 XQ004 的打出条目");
            var freePlay = game.TurnManager.GetLegalPlayTargetUids(spell);
            foreach (var card in expected)
            {
                string target = $"P{card.ControllerId} 的堆叠卡 {card.UID}";
                Assert.IsTrue(entry.TargetUids.Contains(card.UID), $"服务端投影遗漏了{target}");
                Assert.IsTrue(freePlay.Contains(card.UID), $"免费打出候选遗漏了{target}");
            }
            Assert.AreEqual(expected.Length, entry.TargetUids.Count, "服务端投影含重复或额外目标");
            Assert.AreEqual(expected.Length, freePlay.Count, "免费打出候选含重复或额外目标");
        }

        [Scenario("SCN-XQ004-ADMISSION-42654F1DAF")]
        public void TestXQ004_AllThreeCandidatePathsIncludeStack()
        {
            var (game, spell, stacked) = XQ004StackTargetTests.Rig();
            AssertStackTargets(game, spell, stacked);

            string src = StripCommentLines(Read("res://Script/UI/ArenaOl.cs"));
            Assert.IsTrue(src.Contains("CardZone.Stack, 0", System.StringComparison.Ordinal),
                "ArenaOl 无投影时必须将双方堆叠卡加入打出候选");
        }

        /// <summary>双方各有一张卡同时在堆叠中，按控制者过滤或只取栈顶都会漏掉目标。</summary>
        [Scenario("SCN-XQ004-ADMISSION-3A720A7693")]
        public void TestXQ004_StackCandidatesAreControllerAgnostic()
        {
            var (game, spell, enemy) = XQ004StackTargetTests.Rig();
            var mine = XQ004StackTargetTests.PushStackCard(game, 1);
            AssertStackTargets(game, spell, enemy, mine);

            string src = StripCommentLines(Read("res://Script/UI/ArenaOl.cs"));
            Assert.IsFalse(src.Contains("CardZone.Stack, 1", System.StringComparison.Ordinal)
                           || src.Contains("CardZone.Stack, 2", System.StringComparison.Ordinal),
                "ArenaOl 无投影时不得按单个控制者过滤堆叠候选");
        }
    }

    /// <summary>
    /// 小工具（本文件专用）：读源码 / 剔整行注释 / 取第一个地区 UID。
    /// 取自审计套件同款实现，**剔整行注释**是硬要求——`Contains` 会命中被注释掉的代码，造成假绿。
    /// </summary>
    internal static class LessonGuardSrc
    {
        public static string Read(string resRelative)
        {
            using var f = FileAccess.Open(resRelative, FileAccess.ModeFlags.Read);
            return f == null ? "" : f.GetAsText();
        }

        public static string StripCommentLines(string src)
        {
            var sb = new System.Text.StringBuilder(src.Length);
            foreach (var line in src.Split('\n'))
            {
                if (line.TrimStart().StartsWith("//", System.StringComparison.Ordinal)) continue;
                sb.Append(line).Append('\n');
            }
            return sb.ToString();
        }

        public static string FirstArea(GameInitializer game)
        {
            var uids = game.AreaManager?.GetOrderedAreaUids();
            return (uids != null && uids.Count > 0) ? uids[0] : "AreaSlot_1";
        }
    }
}
