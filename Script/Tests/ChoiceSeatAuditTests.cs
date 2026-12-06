using System.Collections.Generic;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【2026-10-30·用户口径】**决策窗推给谁**的制作期判据。
    ///
    /// 用户原话：
    ///   · 「制作卡流程上是否有添加窗口推送给正确的玩家的判断」
    ///   · 「一般默认推送给发动效果的玩家，但是令对手做选择的效果推送给对手」
    ///   · 「『处置谁的东西就由谁自己选择』这个概括可能有误，比如 A 处置 B 的东西——A 查看 B 的手牌/牌库」
    ///
    /// 所以口径的准确表述是**卡文把"选/看哪一个"授予了谁**，不是"东西归谁"：
    ///  · 默认＝发动方（`EffectController`）；
    ///  · 卡文写「自选」「由 X 自己选择」「目标玩家选择」⇒ 推给 X（`DesignatedPlayer`）；
    ///  · 卡文写「查看对手手牌」⇒ 东西是对方的，**看的人仍是发动方**（见
    ///    `TestSeatRules_处置对方的牌不等于对方选`，这条专门钉住别把它"顺手推导"错）。
    ///
    /// 答案是：**此前没有**。这条判断只以两个局部表达式的形式散落在引擎里
    /// （`EffectEngine` 的 `how == "由施术者指定" ? 控制者 : 弃牌者`、`CurbRule` 的 `RequestChoice(curbed, …)`），
    /// 制作新卡时**没有地方可查、也没有判据能拦**——把"令对手弃一张"写成"自己弃一张"，
    /// 或者把遏制分配错发给自己，都能编译通过、单机跑起来也不报错，只有人肉试玩才可能发现
    /// （而且本地热座下两个座位都在同一块屏幕上，往往发现不了）。
    ///
    /// 现在把它变成三件东西：
    ///  ① **规则**：`ChoiceSeatRules.RoleOf`（生产代码里的纯函数，引擎与判据同源）；
    ///  ② **登记**：本文件的 `Seats` 表——凡"选择者不是发动方"的动作**必须**逐条登记理由；
    ///  ③ **判据**：全卡扫描。数据里有、表里没有 ⇒ 红（制作时被迫回答"推给谁"）；
    ///             表里有、数据里没有 ⇒ 红（登记过期会让人以为"这条验过了"）。
    ///
    /// 纪律：本套件**只读**卡数据，不改任何 EffectDataList。
    ///
    /// 覆盖范围（诚实声明）：
    ///  · 扫 `res://Cards/Data/PlayerCards/JC/` 下的玩家卡：`Actions` / `Condition.ElseBranch` /
    ///    `Modes[i].Actions`（`EffectData` 没有代价动作字段，代价在 `CardCostSpec` 上，属秘社）；
    ///  · **未扫**秘社卡（`Cards/Data/CouncilCards/`）——它的 `ActivationOptions.EffectDataList` 与
    ///    `StaticEffectList` 由 .cs 构造函数注入，不经 `CardEffectFactory`，需要另一套装载路径。
    ///    这是已知缺口，不是"验过了"；补的时候 `TestSeatAudit_扫描范围非空且已声明` 会提醒。
    /// </summary>
    public class ChoiceSeatAuditTests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/JC/";

        /// <summary>一条"非默认座位"的登记：谁、哪条效果、第几个动作、为什么。</summary>
        private sealed class SeatEntry
        {
            public string CardUid;
            public string EffectId;
            public int Index;
            public ChoiceSeatRole Role;
            public string Why;
        }

        /// <summary>
        /// 登记表：`会话＝卡UID|EffectId|动作下标`。
        /// 只允许登记 `EffectController` 以外的座位；默认座位不需要登记（默认就是"发动方"）。
        /// </summary>
        private static readonly List<SeatEntry> Seats = new List<SeatEntry>
        {
            // ===== Discard{"1","目标玩家","自选"}：由**被弃牌的那位**自己挑弃哪张 =====
            new SeatEntry { CardUid = "JC031_huanlingshi", EffectId = "JC031_1_DiscardOnAllyDeath#else", Index = 0,
                Role = ChoiceSeatRole.DesignatedPlayer, Why = "『令目标玩家弃一张手牌』的默认分支——弃哪张由该玩家自选（§7.4 口径）" },
            new SeatEntry { CardUid = "JC034_xinshouzhidao", EffectId = "JC034_C_CombatWonDiscardIfAllyVampire", Index = 0,
                Role = ChoiceSeatRole.DesignatedPlayer, Why = "『你可以令**目标对手**弃一张手牌』——弃哪张由该对手自选（用户 2026-10-30 报障点）" },
            new SeatEntry { CardUid = "JC038_lieenaifuluode", EffectId = "JC038_C_SacrificeVampireOrServant", Index = 0,
                Role = ChoiceSeatRole.DesignatedPlayer, Why = "『令目标玩家弃一张手牌』——由被弃方自选" },
            new SeatEntry { CardUid = "JC041_jinpo", EffectId = "JC041_1_EachPlayerDiscardsOne", Index = 0,
                Role = ChoiceSeatRole.DesignatedPlayer, Why = "『每位玩家各弃一张』——两位各自选自己的（含对手，故不是纯控制者）" },

            // ===== 遏制X：由**被遏制者**按地区分配"移除本方势力标志" =====
            new SeatEntry { CardUid = "JC009_yuandongliuhaokeyansuo", EffectId = "JC009_1_SealTargetThenCurb", Index = 1,
                Role = ChoiceSeatRole.DesignatedPlayer, Why = "『然后遏制1』（动作①封印、动作②遏制）＝被遏制者分配自己场上的势力标志" },
            new SeatEntry { CardUid = "JC040_anpushamingfudeshinv", EffectId = "JC040_1_CurbByDiscardCount", Index = 0,
                Role = ChoiceSeatRole.DesignatedPlayer, Why = "『遏制X』＝被遏制者自己分配" },
            new SeatEntry { CardUid = "JC044_zainanshizhe", EffectId = "JC044_B_RemoveTimeMarkerToCurb", Index = 0,
                Role = ChoiceSeatRole.DesignatedPlayer, Why = "『遏制1』（Args 未写被遏制者 ⇒ 缺省＝对手）＝对手自己分配" },
            new SeatEntry { CardUid = "JC065_shenwenxianyiren", EffectId = "JC065_A_OpponentSacrificesCovertInArea", Index = 1,
                Role = ChoiceSeatRole.DesignatedPlayer, Why = "『遏制1』（同上，缺省＝对手）＝对手自己分配" },

            // ===== SacrificeChoice：由**被处置方**自己挑牺牲哪一个 =====
            new SeatEntry { CardUid = "JC046_wumiantuluzhe", EffectId = "JC046_B_UncoverEachPlayerSacrificesCharacter", Index = 0,
                Role = ChoiceSeatRole.DesignatedPlayer, Why = "牺牲{角色,每位玩家}——每位玩家各选自己的角色（口径 A11：不是发动方统一选）" },
            new SeatEntry { CardUid = "JC065_shenwenxianyiren", EffectId = "JC065_A_OpponentSacrificesCovertInArea", Index = 0,
                Role = ChoiceSeatRole.DesignatedPlayer, Why = "牺牲{暗藏者,目标玩家}——由目标对手自己选牺牲哪个暗藏者（FAQ 明写「由对手自己选择」）" },
            new SeatEntry { CardUid = "JC113_wuxingdaodanjing", EffectId = "JC113_A_EnterEachPlayerSacrificesAttachment", Index = 0,
                Role = ChoiceSeatRole.DesignatedPlayer, Why = "牺牲{附属,每位玩家}——每位玩家各选自己的附属" },
            new SeatEntry { CardUid = "JC134_shenpan", EffectId = "JC134_A_EachPlayerSacrificesAsset", Index = 0,
                Role = ChoiceSeatRole.DesignatedPlayer, Why = "牺牲{资产,每位玩家}——每位玩家各选自己的资产" },

            // ===== BribeOrSacrifice：由**目标玩家**决定"付标志还是牺牲" =====
            new SeatEntry { CardUid = "JC128_tizuiyang", EffectId = "JC128_A_BribeOrSacrifice", Index = 0,
                Role = ChoiceSeatRole.DesignatedPlayer, Why = "『除非目标玩家选择并移除…』——决定权在目标玩家；本卡目标限定 `Enemy`，故必为对手" },
        };

        // ==================== ① 规则本身（纯函数） ====================

        /// <summary>
        /// 【口径】`Discard` 的四种写法必须判对——这条最容易写反的是 `由施术者指定`：
        /// 虽然"牌是对方的"，但**挑哪张由发动方决定** ⇒ 窗要推给发动方（JC114）。
        /// 一旦有人把"谁的牌"当成"谁选"，JC114 就会变成"对手自己挑一张给你看"，语义正好相反。
        /// </summary>
        public void TestSeatRules_弃牌四种写法的座位判定()
        {
            var owner = new[] { "1", "目标玩家", "自选" };
            Assert.AreEqual(ChoiceSeatRole.DesignatedPlayer, ChoiceSeatRules.RoleOf(ActionVerb.Discard, owner),
                "『令目标玩家弃一张（自选）』⇒ 推给被弃方");

            var caster = new[] { "1", "目标玩家", "由施术者指定" };
            Assert.AreEqual(ChoiceSeatRole.EffectController, ChoiceSeatRules.RoleOf(ActionVerb.Discard, caster),
                "『由施术者指定』⇒ 挑哪张由发动方决定，推给发动方（JC114）");

            var self = new[] { "1", "自己", "自选" };
            Assert.AreEqual(ChoiceSeatRole.EffectController, ChoiceSeatRules.RoleOf(ActionVerb.Discard, self),
                "『自己弃一张』⇒ 牌主就是发动方，默认口径");

            var random = new[] { "1", "目标玩家", "随机" };
            Assert.IsFalse(ChoiceSeatRules.ProducesChoice(ActionVerb.Discard, random),
                "『随机弃』不开窗（服务端直接落地）——不能因为『谁都可能选』就当成要问人");

            Assert.AreEqual(ChoiceSeatRole.DesignatedPlayer, ChoiceSeatRules.RoleOf(ActionVerb.Discard, new[] { "1", "对手", "自选" }),
                "『对手弃一张（自选）』⇒ 推给对手");
        }

        /// <summary>【口径】遏制X：`Args[1]` 缺省是"**对手**"，所以缺省必须判成"非发动方"。</summary>
        public void TestSeatRules_遏制X的座位判定()
        {
            Assert.AreEqual(ChoiceSeatRole.DesignatedPlayer, ChoiceSeatRules.RoleOf(ActionVerb.Curb, new[] { "1" }),
                "『遏制1』不写被遏制者 ⇒ 缺省＝对手 ⇒ 推给对手（不能按『自己』兜底）");
            Assert.AreEqual(ChoiceSeatRole.DesignatedPlayer, ChoiceSeatRules.RoleOf(ActionVerb.Curb, new[] { "1", "对手" }),
                "明文『对手』⇒ 推给对手");
            Assert.AreEqual(ChoiceSeatRole.EffectController, ChoiceSeatRules.RoleOf(ActionVerb.Curb, new[] { "1", "自己" }),
                "明文『自己』⇒ 自己分配，默认口径");
        }

        /// <summary>【口径】第二类"处置谁的东西就由谁自己选"：牺牲 / 收买。两位各自选时最容易写成"发动方统一选"。</summary>
        public void TestSeatRules_牺牲与收买的座位判定()
        {
            Assert.AreEqual(ChoiceSeatRole.DesignatedPlayer,
                ChoiceSeatRules.RoleOf(ActionVerb.SacrificeChoice, new[] { "角色", "每位玩家", "任意" }),
                "『每位玩家各牺牲一个』⇒ 逐个座位各自选（口径 A11），不是发动方统一选");
            Assert.AreEqual(ChoiceSeatRole.DesignatedPlayer,
                ChoiceSeatRules.RoleOf(ActionVerb.SacrificeChoice, new[] { "暗藏者", "目标玩家", "目标地区" }),
                "『由目标玩家自己选择并牺牲』⇒ 推给目标玩家");
            Assert.AreEqual(ChoiceSeatRole.EffectController,
                ChoiceSeatRules.RoleOf(ActionVerb.SacrificeChoice, new[] { "角色", "自己", "任意" }),
                "『你自己牺牲一个』⇒ 默认口径");
            Assert.AreEqual(ChoiceSeatRole.DesignatedPlayer,
                ChoiceSeatRules.RoleOf(ActionVerb.BribeOrSacrifice, new[] { "2", "角色" }),
                "『除非目标玩家选择并移除…』⇒ 决定权在目标玩家，不在发动方");
        }

        /// <summary>
        /// 【防"零覆盖假绿"】扫描目录写错时 `AllCardFiles()` 返回空 ⇒ 全卡判据会**全部通过**，
        /// 看起来"所有卡都验过了"。这条钉住"扫的是哪个目录、扫到了多少张"。
        /// </summary>
        public void TestSeatAudit_扫描范围非空且已声明()
        {
            Assert.AreEqual("res://Cards/Data/PlayerCards/JC/", Dir, "扫描目录变了就必须回来确认覆盖范围（含秘社卡缺口）");
            var files = AllCardFiles();
            Assert.IsTrue(files.Count >= 100,
                $"只扫到 {files.Count} 张卡 —— 目录不对或资源加载失败，全卡判据会变成零覆盖的假绿");
        }

        /// <summary>
        /// 【反例·用户 2026-10-30 纠正】不能把口径概括成"处置谁的东西就由谁自己选"。
        /// A 查看/检视 B 的手牌、B 的牌库顶、B 的角色牌——东西确实是 B 的，但**看的人和选的人都是 A**
        /// （JC057 监控员 / JC111 混沌蝴蝶 / JC062 调查档案）。一旦有人按"牌主"去推，这三张卡就会
        /// 把**对手的隐私**弹给对手自己看，而发动方什么也看不到。
        /// </summary>
        public void TestSeatRules_处置对方的牌不等于对方选()
        {
            Assert.AreEqual(ChoiceSeatRole.EffectController,
                ChoiceSeatRules.RoleOf(ActionVerb.Inspect, new[] { "目标玩家手牌" }),
                "『查看目标玩家手牌』＝发动方看，不是让对手把牌摊给自己看");
            Assert.AreEqual(ChoiceSeatRole.EffectController,
                ChoiceSeatRules.RoleOf(ActionVerb.Inspect, new[] { "目标玩家牌库顶" }),
                "『查看目标玩家牌库顶』同上");
            Assert.AreEqual(ChoiceSeatRole.EffectController,
                ChoiceSeatRules.RoleOf(ActionVerb.Search, new[] { "任意牌", "手牌", "对手", "牌库" }),
                "检索对手牌库＝发动方挑，不推给对手");
            Assert.AreEqual(ChoiceSeatRole.EffectController,
                ChoiceSeatRules.RoleOf(ActionVerb.Destroy, new[] { "目标角色" }),
                "『消灭目标角色』＝由发动方选目标（选择权在卡文发起方）");
            // 对照：同样是"处置对手的东西"，卡文写「由对手自己选」时才推给对手
            Assert.AreEqual(ChoiceSeatRole.DesignatedPlayer,
                ChoiceSeatRules.RoleOf(ActionVerb.Discard, new[] { "1", "目标玩家", "自选" }),
                "……卡文写了「自选」（＝选择权交给该玩家）时才推给对方");
        }

        /// <summary>`ResolveDiscardChooser` 与 `RoleOf` 必须同源（引擎真正用的就是这个函数）。</summary>
        public void TestSeatRules_弃牌选择者与控制者一致()
        {
            // 牌主 P2、控制者 P1
            Assert.AreEqual(2, ChoiceSeatRules.ResolveDiscardChooser(2, 1, "自选"), "自选 ⇒ 牌主自己选");
            Assert.AreEqual(1, ChoiceSeatRules.ResolveDiscardChooser(2, 1, "由施术者指定"), "由施术者指定 ⇒ 控制者选");
            Assert.AreEqual(2, ChoiceSeatRules.ResolveDiscardChooser(2, -1, "由施术者指定"),
                "控制者未知（-1）时不得把请求发给 -1 ⇒ 退回牌主（fail-safe）");
        }

        // ==================== ② 全卡扫描（制作期门禁） ====================

        /// <summary>
        /// 【制作期门禁】数据里"选择者不是发动方"的动作**必须逐条登记**。
        /// 红在这里的修法有两种，必须二选一（不许改判据）：
        ///  · 卡做错了 ⇒ 改卡（例如把 `Discard{"1","目标玩家","自选"}` 误写成 `"自己"`）；
        ///  · 卡是对的 ⇒ 在 `Seats` 表里登记这一条并写明卡文依据。
        /// </summary>
        public void TestSeatAudit_非默认座位的动作必须登记()
        {
            var missing = new List<string>();
            var wrong = new List<string>();

            foreach (var (cardUid, effectId, index, verb, args) in EnumerateChoiceActions())
            {
                var role = ChoiceSeatRules.RoleOf(verb, args);
                if (role == ChoiceSeatRole.EffectController) continue;

                string key = $"{cardUid}|{effectId}|{index}";
                var entry = Seats.Find(s => s.CardUid == cardUid && s.EffectId == effectId && s.Index == index);
                if (entry == null)
                {
                    missing.Add($"{key}：{verb}{DescribeArgs(args)} 判为 {role}（选择者不是发动方）但未登记");
                    continue;
                }
                if (entry.Role != role)
                    wrong.Add($"{key}：登记 {entry.Role}，卡数据实判 {role}");
            }

            Assert.IsTrue(missing.Count == 0,
                "『推给谁』未登记（制作流程必须回答这一项）：\n  " + string.Join("\n  ", missing)
                + "\n修法：卡做错了就改卡；卡对就在 `ChoiceSeatAuditTests.Seats` 登记并写卡文依据。");
            Assert.IsTrue(wrong.Count == 0, "登记与卡数据不一致：\n  " + string.Join("\n  ", wrong));
        }

        /// <summary>
        /// 【登记不得过期】表里登记了、卡数据里却找不到 ⇒ 说明卡改过而登记没跟上
        /// （过期登记比缺登记更坏：它会让人以为"这条已经验过了"）。
        /// </summary>
        public void TestSeatAudit_登记不得过期()
        {
            var alive = new HashSet<string>();
            foreach (var (cardUid, effectId, index, verb, args) in EnumerateChoiceActions())
                if (ChoiceSeatRules.RoleOf(verb, args) != ChoiceSeatRole.EffectController)
                    alive.Add($"{cardUid}|{effectId}|{index}");

            var stale = new List<string>();
            foreach (var s in Seats)
            {
                string key = $"{s.CardUid}|{s.EffectId}|{s.Index}";
                if (!alive.Contains(key)) stale.Add(key + "：" + s.Why);
            }
            Assert.IsTrue(stale.Count == 0,
                "登记已过期（卡里已经没有这条『非默认座位』的动作了，请删掉登记）：\n  " + string.Join("\n  ", stale));
        }

        /// <summary>
        /// 【JC034 定点】"令目标对手弃一张手牌"必须判为「推给对手」——用户实测报障的那一条，
        /// 单独钉住，避免上面两条被"整体豁免"式的修改带走。
        /// </summary>
        public void TestSeatAudit_JC034弃牌必须推给对手()
        {
            var tmpl = LoadCard("JC034_xinshouzhidao.tres");
            Assert.IsNotNull(tmpl, "JC034 应可加载");
            EffectData effect = null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == "JC034_C_CombatWonDiscardIfAllyVampire") { effect = e; break; }
            Assert.IsNotNull(effect, "JC034 应有『赢得战斗对抗 → 令目标对手弃一张』效果");
            Assert.IsTrue(effect.Actions != null && effect.Actions.Count > 0, "该效果应有动作");

            var act = effect.Actions[0];
            Assert.AreEqual(ActionVerb.Discard, act.Verb, "第一个动作＝弃牌");
            Assert.AreEqual(ChoiceSeatRole.DesignatedPlayer, ChoiceSeatRules.RoleOf(act.Verb, act.Args),
                "『令目标对手弃一张（自选）』的选择者是**对手**，不是发动方");
        }

        // ==================== 扫描辅助 ====================

        /// <summary>
        /// 枚举所有"会产生决策窗"的动作：`Actions` ＋ 各模式 `Modes[i].Actions` ＋ 条件分支的 `ElseBranch`。
        /// **分支必须单独扫**：JC031「死亡的是吸血鬼 → 改为随机弃，否则由目标玩家自选」里，
        /// 会开窗的那一条（自选）只在 `ElseBranch` 里，漏扫就会误判"这张卡不推窗"。
        /// 键名约定：模式＝`EffectId#mode{i}`，分支＝`EffectId#else`。
        /// </summary>
        private static List<(string CardUid, string EffectId, int Index, ActionVerb Verb, IList<string> Args)> EnumerateChoiceActions()
        {
            var list = new List<(string, string, int, ActionVerb, IList<string>)>();
            foreach (var file in AllCardFiles())
            {
                var tmpl = LoadCard(file);
                if (tmpl == null) continue;
                string cardUid = tmpl.UID;
                foreach (var e in tmpl.EffectDataList)
                {
                    if (e == null) continue;
                    Collect(list, cardUid, e.EffectId, e.Actions);
                    if (e.Condition?.ElseBranch != null)
                        Collect(list, cardUid, e.EffectId + "#else", e.Condition.ElseBranch);
                    if (e.Modes != null)
                        for (int i = 0; i < e.Modes.Count; i++)
                            Collect(list, cardUid, $"{e.EffectId}#mode{i}", e.Modes[i]?.Actions);
                }
            }
            return list;
        }

        private static void Collect(List<(string, string, int, ActionVerb, IList<string>)> into,
            string cardUid, string effectId, IList<EffectAction> actions)
        {
            if (actions == null) return;
            for (int i = 0; i < actions.Count; i++)
            {
                var a = actions[i];
                if (a == null) continue;
                if (!ChoiceSeatRules.ProducesChoice(a.Verb, a.Args)) continue;
                into.Add((cardUid, effectId, i, a.Verb, a.Args));
            }
        }

        private static string DescribeArgs(IList<string> args)
            => args == null || args.Count == 0 ? "{}" : "{" + string.Join(",", args) + "}";

        private static List<string> AllCardFiles()
        {
            var files = new List<string>();
            foreach (var f in global::Godot.DirAccess.GetFilesAt(Dir))
                if (!string.IsNullOrEmpty(f) && f.EndsWith(".tres")) files.Add(f);
            files.Sort();
            return files;
        }

        private static PlayerCardData LoadCard(string file)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = global::Godot.ResourceLoader.Load<PlayerCardData>(Dir + file);
            if (tmpl != null) CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }
    }
}
