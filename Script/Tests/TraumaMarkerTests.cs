using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【创伤模型改造·2026-11-16 用户裁定】创伤＝卡上的「创伤标志」，每个标志让防御上限 -1。
    ///
    /// 用户原话（三条硬要求）：
    ///  ① "原本对一个角色造成创伤是直接扣减防御上限。改为放置一个创伤标志，创伤标志会导致角色少一点血量上限。"
    ///     ⇒ 创伤必须是 `Counters` 里的**真标志**（`CardInstance.TraumaMarkCounter`），不是旁路字段；
    ///  ② "之前有计算角色剩余血量来判断角色是否死亡的逻辑，改为单纯判断角色受到的伤害 + 创伤 ≥ 防御即死亡。"
    ///     ⇒ 死亡判据＝`伤害 ≥ 上限(＝防御−创伤)`，等价于加法式；**不得**在两边同时计创伤；
    ///     同时删掉了"获得 −N 防御力时优先吸收已受伤害"的剩余生命语义（见 `JCBugfixBatch2Tests` 4B）；
    ///  ③ "创伤变为了可以被复制标志的效果复制的一种标志，可以被 XQ020、XQ021 影响。伤害不变。"
    ///     ⇒ 走 `Counters` ⇒ `CopyCounter` / `MoveAllCounters` / `RemoveCounter` 天然覆盖；
    ///     伤害标记不受影响。
    ///
    /// 本套件是上面三条的**行为护栏**（结构口径另有 `JCEffectSelfAuditTests` 的源码契约锚点）。
    /// </summary>
    public class TraumaMarkerTests : TestRunner
    {
        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261116 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(2);
            return game;
        }

        private static PlayerCardData Probe(string uid, string name, int defense)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = name,
                Cost = 1,
                CategoryFlag = CardCategory.Character,
                Strength = 0,
                Defense = defense,
            };
            t._effectsInjected = true;
            return t;
        }

        private static CardInstance OnField(GameInitializer game, PlayerCardData tpl, int pid, string area)
        {
            var c = game.CardManager.CreateCardInstance(tpl, pid);
            game.ZoneManager.MoveToArea(c, area, pid);
            return c;
        }

        // ==================== ① 创伤落在标志上 ====================

        /// <summary>★负例：把创伤写回独立字段（不走 `Counters`）⇒ 本例红，且"可被复制/搬运"随之失效。</summary>
        public void Test结构_创伤是卡上的标志而不是独立计数()
        {
            var game = NewGame();
            string area = PlainAreaFor(game);
            var card = OnField(game, Probe("T_trauma_mark", "创伤探针", 5), 1, area);

            game.CardManager.DealDamageToInstance(card, 1, isTrauma: true);

            Assert.AreEqual(1, card.Trauma, "创伤计数＝1");
            Assert.IsTrue(card.Counters.TryGetValue(CardInstance.TraumaMarkCounter, out int marks),
                "★创伤必须落在 `Counters` 的「创伤标志」条目上（复制/搬运标志的效果只认这个字典）");
            Assert.AreEqual(1, marks, "「创伤标志」个数＝1");
            Assert.AreEqual(0, card.Damage, "创伤不是伤害：伤害计数保持 0");
        }

        // ==================== ② 每个标志 －1 上限 ====================

        /// <summary>★负例：不做上限折减（或折减写进伤害）⇒ 本例红。</summary>
        public void Test行为_每个创伤标志使防御上限减一()
        {
            var game = NewGame();
            string area = PlainAreaFor(game);
            var card = OnField(game, Probe("T_trauma_cap", "创伤探针", 5), 1, area);
            Assert.AreEqual(5, card.CurrentDefense, "前置：印刷防御 5");

            game.CardManager.DealDamageToInstance(card, 2, isTrauma: true);

            Assert.AreEqual(3, card.CurrentDefense, "★2 个创伤标志 ⇒ 上限 5−2＝3（卡面『防』读的就是这个值）");
            Assert.IsTrue(card.HasDefense, "上限被削减不等于『无防御』（-1 哨兵）");
        }

        /// <summary>伤害标记与创伤标记互不影响（用户口径："伤害不变"）。</summary>
        public void Test行为_创伤不改变已受伤害()
        {
            var game = NewGame();
            string area = PlainAreaFor(game);
            var card = OnField(game, Probe("T_trauma_dmg", "创伤探针", 6), 1, area);

            game.CardManager.DealDamageToInstance(card, 2);                    // 普通伤害
            game.CardManager.DealDamageToInstance(card, 1, isTrauma: true);    // 创伤

            Assert.AreEqual(2, card.Damage, "★伤害原样保留（创伤不吸收、不清伤害）");
            Assert.AreEqual(1, card.Trauma, "创伤 1");
            Assert.AreEqual(5, card.CurrentDefense, "上限 6−1＝5");
            Assert.AreEqual(CardZone.AreaZone, card.CurrentZone, "2 < 5 ⇒ 存活");
        }

        // ==================== ③ 死亡判据 ====================

        /// <summary>「伤害＋创伤 达到原防御」即死（2 伤 + 1 创伤 对 3 防御）。</summary>
        public void Test判据_伤害加创伤达到原防御即死()
        {
            var game = NewGame();
            string area = PlainAreaFor(game);
            var card = OnField(game, Probe("T_trauma_kill", "创伤探针", 3), 1, area);

            game.CardManager.DealDamageToInstance(card, 2);
            Assert.AreEqual(CardZone.AreaZone, card.CurrentZone, "前置：2 伤 < 3 ⇒ 存活");

            game.CardManager.DealDamageToInstance(card, 1, isTrauma: true);

            Assert.AreEqual(CardZone.Graveyard, card.CurrentZone,
                "★2 伤 + 1 创伤 ≥ 3 防御 ⇒ 死亡（等价于 伤害 ≥ 上限 2）");
        }

        /// <summary>
        /// ★★关键负例：**不得重复计创伤**。
        ///
        /// 上限已经扣过创伤，判据里若再写成 `Damage + Trauma >= CurrentDefense`，就是把创伤算了两次：
        /// 5 防御、2 创伤、2 伤害 ⇒ 正确＝上限 3 > 伤害 2 ⇒ **存活**；重复计＝2+2 ≥ 3 ⇒ 被冤杀。
        /// </summary>
        public void Test判据_创伤不得在判据里重复计算()
        {
            var game = NewGame();
            string area = PlainAreaFor(game);
            var card = OnField(game, Probe("T_trauma_double", "创伤探针", 5), 1, area);

            game.CardManager.DealDamageToInstance(card, 2, isTrauma: true);
            game.CardManager.DealDamageToInstance(card, 2);

            Assert.AreEqual(3, card.CurrentDefense, "上限 5−2＝3");
            Assert.AreEqual(2, card.Damage, "伤害 2（未达上限 3）");
            Assert.AreEqual(CardZone.AreaZone, card.CurrentZone,
                "★2 < 3 ⇒ 必须存活；若判据里再加一次创伤（2+2 ≥ 3）就会把它冤杀");
            Assert.IsFalse(card.IsDead(), "★死亡判据＝伤害 ≥ 上限，创伤已经在『上限』里了");
        }

        /// <summary>创伤把上限压到 0 ⇒ 即使毫发无伤也死（与防御 0 进场即死同一口径）。</summary>
        public void Test判据_创伤压到零上限即死()
        {
            var game = NewGame();
            string area = PlainAreaFor(game);
            var card = OnField(game, Probe("T_trauma_zero", "创伤探针", 2), 1, area);

            game.CardManager.DealDamageToInstance(card, 2, isTrauma: true);

            Assert.AreEqual(CardZone.Graveyard, card.CurrentZone,
                "★2 防御吃 2 创伤 ⇒ 上限 0 ⇒ 死亡（不需要任何伤害）");
        }

        /// <summary>放置创伤标志（不是"造成创伤"的伤害路径）同样要立刻判死。</summary>
        public void Test判据_直接放置创伤标志也判死()
        {
            var game = NewGame();
            string area = PlainAreaFor(game);
            var card = OnField(game, Probe("T_trauma_place", "创伤探针", 1), 1, area);

            game.CardManager.AddCounter(card, CardInstance.TraumaMarkCounter, 1);

            Assert.AreEqual(CardZone.Graveyard, card.CurrentZone,
                "★「放置一个创伤标志」也是致死路径：上限 1−1＝0 ⇒ 死亡（不能等下一次受伤才死）");
        }

        // ==================== ④ 边界：无防御 ====================

        /// <summary>无防御（-1 哨兵）的角色不受创伤削减，也不会因此判死。</summary>
        public void Test边界_无防御角色不受创伤削减()
        {
            var game = NewGame();
            string area = PlainAreaFor(game);
            var card = OnField(game, Probe("T_trauma_nodef", "无防探针", -1), 1, area);
            Assert.AreEqual(-1, card.CurrentDefense, "前置：无防御哨兵 -1");

            game.CardManager.AddCounter(card, CardInstance.TraumaMarkCounter, 1);

            Assert.AreEqual(-1, card.CurrentDefense,
                "★无防御没有『上限』可减 ⇒ 不能被推到 -2 那种无意义读数");
            Assert.IsFalse(card.IsDead(), "-1 哨兵不参与死亡判定");
            Assert.AreEqual(CardZone.AreaZone, card.CurrentZone, "仍在场上");
        }

        // ==================== ⑤ 与「复制/搬运标志」的互动 ====================

        /// <summary>
        /// XQ020 灵魂通道（`MoveAllCounters`）：**走真实原语**把源卡上的整组标志搬到另一张卡。
        /// 因为创伤已经落在 `Counters` 上，搬运天然连带"上限削减"一起走。
        /// ★负例：创伤写回独立字段 ⇒ 标志搬走后源卡上限不回升、目的卡上限不下降 ⇒ 本例红。
        /// </summary>
        public void Test互动_创伤标志可被搬运原语搬走()
        {
            var game = NewGame();
            string area = PlainAreaFor(game);
            var from = OnField(game, Probe("T_trauma_from", "源", 6), 1, area);
            var to = OnField(game, Probe("T_trauma_to", "目的", 4), 2, area);

            game.CardManager.DealDamageToInstance(from, 2, isTrauma: true);
            Assert.AreEqual(4, from.CurrentDefense, "前置：源上限 6−2＝4");

            var e = new EffectData
            {
                EffectId = "T_MOVE_ALL_COUNTERS",
                Timing = EffectTiming.OnSorceryCast,
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.MoveAllCounters, Args = new Array<string> { "自身", "目标" } },
                },
            };
            game.EffectEngine.ResolveEffect(e, from, to, area);

            Assert.AreEqual(0, from.Trauma, "源卡不再有创伤标志");
            Assert.AreEqual(6, from.CurrentDefense, "★源卡上限回升到 6（标志走了，削减也要走）");
            Assert.AreEqual(2, to.Trauma, "目的卡拿到 2 个创伤标志");
            Assert.AreEqual(2, to.CurrentDefense, "★目的卡上限 4−2＝2（标志到哪，削减就跟到哪）");
            Assert.AreEqual(CardZone.AreaZone, to.CurrentZone, "伤害 0 < 上限 2 ⇒ 搬运完仍存活");
        }

        /// <summary>
        /// 搬运同样会**致死**：目的卡上限小到装不下这批创伤时，落地那一刻就该判死
        /// （`AddCounter` 内就地重算上限 ⇒ `RecheckDeathAfterDefenseDrop` 立刻接管，不等下一次受伤）。
        /// </summary>
        public void Test互动_搬运创伤把目的卡上限压穿即死()
        {
            var game = NewGame();
            string area = PlainAreaFor(game);
            var from = OnField(game, Probe("T_trauma_from_k", "源", 6), 1, area);
            var to = OnField(game, Probe("T_trauma_to_k", "目的", 2), 2, area);
            game.CardManager.DealDamageToInstance(from, 2, isTrauma: true);

            var e = new EffectData
            {
                EffectId = "T_MOVE_ALL_COUNTERS_KILL",
                Timing = EffectTiming.OnSorceryCast,
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.MoveAllCounters, Args = new Array<string> { "自身", "目标" } },
                },
            };
            game.EffectEngine.ResolveEffect(e, from, to, area);

            Assert.AreEqual(CardZone.Graveyard, to.CurrentZone,
                "★2 防御的目的卡接到 2 个创伤标志 ⇒ 上限 0 ⇒ **搬运当场判死**（不是「等下次受伤才死」）");
        }

        /// <summary>
        /// XQ021 臣服于命运（`CopyCounter`）：在**同一张卡**上补一个同类别标志。
        /// 创伤既然是真标志，"复制一个创伤标志"就必须复制出**削减**，而不是只加一个数字。
        /// </summary>
        public void Test互动_创伤标志可被复制原语复制()
        {
            var game = NewGame();
            string area = PlainAreaFor(game);
            var card = OnField(game, Probe("T_trauma_copy", "复制探针", 5), 1, area);
            game.CardManager.DealDamageToInstance(card, 1, isTrauma: true);
            Assert.AreEqual(4, card.CurrentDefense, "前置：1 个创伤标志 ⇒ 上限 5−1＝4");

            var e = new EffectData
            {
                EffectId = "T_COPY_COUNTER",
                Timing = EffectTiming.OnSorceryCast,
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.CopyCounter,
                        Args = new Array<string> { "自身", CardInstance.TraumaMarkCounter, "1" } },
                },
            };
            game.EffectEngine.ResolveEffect(e, card, card, area);

            Assert.AreEqual(2, card.Trauma, "★复制出第 2 个创伤标志");
            Assert.AreEqual(0, card.Damage, "创伤不是伤害：复制创伤**不得**产生伤害（用户口径「伤害不变」）");
            Assert.AreEqual(3, card.CurrentDefense, "★上限跟着变成 5−2＝3");
            Assert.AreEqual(CardZone.AreaZone, card.CurrentZone, "0 伤害 < 上限 3 ⇒ 仍存活");
        }

        /// <summary>移除创伤标志 ⇒ 上限回升（LC010/LC019/LC020「移除创伤标志」走同一条 `RemoveCounter`）。</summary>
        public void Test行为_移除一个创伤标志上限回升一点()
        {
            var game = NewGame();
            string area = PlainAreaFor(game);
            var card = OnField(game, Probe("T_trauma_remove", "创伤探针", 5), 1, area);
            game.CardManager.DealDamageToInstance(card, 3, isTrauma: true);
            Assert.AreEqual(2, card.CurrentDefense, "前置：上限 5−3＝2");

            game.CardManager.RemoveCounter(card, CardInstance.TraumaMarkCounter, 1);

            Assert.AreEqual(3, card.CurrentDefense, "★移除 1 个创伤标志 ⇒ 上限回到 3");
            Assert.AreEqual(2, card.Trauma, "剩 2 个创伤标志");
        }

        /// <summary>
        /// 规则书 §13.1：**伤害每个恢复步骤全部清除，创伤永久保留**。
        /// ⇒ 恢复步骤（`ResetDamage`）之后，伤害归零但创伤标志与"被削减的上限"必须原样留着。
        /// ★负例：把创伤也顺手清掉（或上限跟着回升）⇒ 本例红。
        /// </summary>
        public void Test行为_恢复步骤只清伤害不清创伤()
        {
            var game = NewGame();
            string area = PlainAreaFor(game);
            var card = OnField(game, Probe("T_trauma_recover", "创伤探针", 5), 1, area);
            game.CardManager.DealDamageToInstance(card, 2);                    // 伤害 2
            game.CardManager.DealDamageToInstance(card, 1, isTrauma: true);    // 创伤 1
            Assert.AreEqual(4, card.CurrentDefense, "前置：上限 5−1＝4、伤害 2 ⇒ 存活");

            card.ResetDamage();

            Assert.AreEqual(0, card.Damage, "恢复步骤清空伤害");
            Assert.AreEqual(1, card.Trauma, "★创伤标志**永久保留**（不随恢复步骤清除）");
            Assert.AreEqual(4, card.CurrentDefense, "★上限仍是被创伤削过的 4（不是回到 5）");
        }

        // ==================== ⑥ 灵体与创伤（用户 2026-11-16 单独强调） ====================

        /// <summary>
        /// 【用户口径·2026-11-16 原话】"创伤不是伤害，灵体依然会受到创伤影响；并且灵体受到创伤
        /// 大于等于防御也会导致灵体死亡，**灵体并不是不死**。"
        ///
        /// 三层都要成立，缺一即错：
        ///  ① 灵体的"防止伤害"是**不造成伤害**（`DealDamageToInstance` 直接 return，不写伤害标记），
        ///     不是"照写伤害、因为它是灵体所以不死"；
        ///  ② 创伤**不是**伤害 ⇒ 灵体不拦它（装配层 `(!isTrauma && IsSpiritPrevention(...))`）；
        ///  ③ 创伤把上限压到 0 ⇒ 灵体**照样死**。
        /// ⚠ 本用例只验证以上三点，**不碰**灵体的生效门槛（地区魔法领域图标数比较，见 `DamageRules`）。
        /// </summary>
        public void Test规则_灵体不防创伤且会被创伤打死()
        {
            var game = NewGame();
            string area = PlainAreaFor(game);
            var spirit = OnField(game, LoadJc("JC022_yinluxianzi"), 1, area);
            OnField(game, Probe("T_spirit_foe", "对手", 3), 2, area);   // 对手无领域图标 ⇒ 灵体条件成立

            Assert.IsTrue(DamageRules.IsSpiritPrevention(spirit, game.ZoneManager),
                "前置：灵体条件成立（地区图标数本方 > 对手）");

            // ① 普通伤害被**防止**＝根本不存在这笔伤害（伤害标记不落地、也不判死）
            spirit.SetPrintedDefenseOverride(2);   // 固定上限，便于观察（创伤落地会重算，故走印刷覆盖值）
            game.CardManager.DealDamageToInstance(spirit, 5);
            Assert.AreEqual(0, spirit.Damage, "★防止伤害＝不造成伤害：`Damage` 必须仍是 0（不是『写了伤害但不死』）");
            Assert.AreEqual(CardZone.AreaZone, spirit.CurrentZone, "被防止 ⇒ 没有死亡");

            // ②③ 创伤不被灵体拦下，且把上限压到 0 ⇒ 灵体死亡
            game.CardManager.DealDamageToInstance(spirit, 2, isTrauma: true);
            Assert.AreEqual(CardZone.Graveyard, spirit.CurrentZone,
                "★2 创伤 ≥ 2 防御 ⇒ 上限 0 ⇒ **灵体照样死亡**（灵体不是不死）");
            Assert.AreEqual(0, spirit.Damage, "创伤不是伤害：全程 `Damage` 仍为 0（死因是上限被创伤压穿）");
        }

        // ==================== ⑦ 源码契约：创伤只在一处折减 ====================

        /// <summary>
        /// 死亡判据与上限折减**只能各有一处**，且判据里**不得**再加创伤（否则重复计数）。
        ///
        /// 这是行为用例覆盖不到的形状：`Damage + Trauma >= 上限` 在"创伤恰好抵掉伤害"的构造下也能绿，
        /// 但一旦创伤数被人从上限里重复扣，2 创伤的 5 防御角色会被 1 点伤害打死（见 `Test判据_创伤不得在判据里重复计算` 的注释）。
        /// 反向验证：把 `IsDead` 改回 `Damage + Trauma >= CurrentDefense` ⇒ 本例红（内容断言，不依赖行为）。
        /// </summary>
        public void Test契约_死亡判据不得再叠加创伤()
        {
            string src = StripCommentLines(Read("Script/Game/Entities/CardInstance.cs"));
            Assert.IsTrue(src.Contains("return Damage >= CurrentDefense;"),
                "死亡判据必须是单读上限：`伤害 ≥ 上限`（上限已在重算里扣过创伤）");
            Assert.IsFalse(src.Contains("Damage + Trauma"),
                "★判据里不得出现 `Damage + Trauma`：上限已含创伤，再加一次就是重复计数（会提前判死）");
            // 防御独立计算，卡面、承伤和比较效果均使用重算时写入的防御上限。
            int calculateAt = src.IndexOf("private int CalculateDefense()", System.StringComparison.Ordinal);
            int reductionAt = src.IndexOf("Math.Max(0, defense - Trauma)", System.StringComparison.Ordinal);
            int nextAt = src.IndexOf("public int GetAttribute(string attr)", System.StringComparison.Ordinal);
            Assert.IsTrue(calculateAt >= 0 && reductionAt > calculateAt && reductionAt < nextAt,
                "计算防御上限时应扣除创伤");
            int assignAt = src.IndexOf("CurrentDefense = CalculateDefense();", System.StringComparison.Ordinal);
            int rebuildAt = src.IndexOf("internal void RebuildAttributeFields()", System.StringComparison.Ordinal);
            int domainsAt = src.IndexOf("private void RebuildDomains(", System.StringComparison.Ordinal);
            Assert.IsTrue(rebuildAt >= 0 && domainsAt > rebuildAt,
                "前置：`RebuildAttributeFields` 与 `RebuildDomains` 的边界应可定位");
            Assert.IsTrue(assignAt > rebuildAt && assignAt < domainsAt,
                "属性重算应写入已扣除创伤的防御上限");
        }

        private static string Read(string rel)
        {
            using var f = Godot.FileAccess.Open("res://" + rel, Godot.FileAccess.ModeFlags.Read);
            return f?.GetAsText() ?? string.Empty;
        }

        /// <summary>剔除整行注释：`Contains("Damage + Trauma")` 会命中注释，把代码注释掉就假绿。</summary>
        private static string StripCommentLines(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            var sb = new System.Text.StringBuilder(s.Length);
            using var sr = new System.IO.StringReader(s);
            string line;
            while ((line = sr.ReadLine()) != null)
            {
                string t = line.TrimStart();
                if (t.StartsWith("//", System.StringComparison.Ordinal)) continue;
                sb.AppendLine(line);
            }
            return sb.ToString();
        }

        private const string JcDir = "res://Cards/Data/PlayerCards/JC/";

        private static PlayerCardData LoadJc(string fileName)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(JcDir + fileName + ".tres");
            Assert.IsNotNull(tmpl, $"{fileName} 的 .tres 应可加载");
            Script.Data.Effects.CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }
    }
}
