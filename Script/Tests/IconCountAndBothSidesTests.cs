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
    /// 【WM 批B·2026-11-09】两条"无歧义"原语的门禁：
    ///  ① **能力图标计数**（`IconCountRule` ＋ 取值 `计数:图标:…` ＋ 谓词 `本方图标多于敌方`）；
    ///  ② **条件式双向发动**（`EffectData.BothSidesPrereq`，WM057 信息掮客 / WM063 黑市）。
    ///
    /// 为什么这两条要合成一个套件守：它们各自都有一个"**静默失效**"的失败面。
    ///  · 图标：拼错图标名若回落成 0，与"该角色确实没有图标"同值 ⇒ 伤害 0 点却毫无报错；
    ///    "大于"若写成"≥"，两边一样多时也会成立 ⇒ 条件恒真的卡会强得莫名其妙。
    ///  · 双向发动：前提若"忘了接上"，表现是**敌方玩家看得见按钮但点了被拒**（或反过来），
    ///    两侧门禁不同源时还会出现"按钮亮着、点了被拒"。
    /// 所以每个面都必须有**负例**（不只测"能过"）。
    /// </summary>
    public class IconCountAndBothSidesTests : TestRunner
    {
        // ==================== 装配 ====================

        private static GameInitializer NewGame(int areas = 3)
        {
            var game = new GameInitializer { DebugSeed = 613 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            return game;
        }

        private static List<string> Areas(GameInitializer game) => game.AreaManager.GetOrderedAreaUids();

        /// <summary>带印刷图标的探针角色（图标名 → 印刷字段见 `EffectEngine.IconToAttribute`）。</summary>
        private static PlayerCardData Probe(string uid, int str = 0, int fstr = 0, int inv = 0, int finv = 0,
            int pow = 0, int fpow = 0)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid,
                CardName = "探针_" + uid,
                Cost = 0,
                CategoryFlag = CardCategory.Character,
                Defense = 1,
                Strength = str,
                FirstStrikeStrength = fstr,
                Investigation = inv,
                FirstStrikeInvestigation = finv,
                Power = pow,
                FirstStrikePower = fpow,
            };
            tmpl._effectsInjected = true;
            return tmpl;
        }

        private static CardInstance OnField(GameInitializer game, PlayerCardData tmpl, int playerId, string area)
        {
            var card = game.CardManager.CreateCardInstance(tmpl, playerId);
            game.ZoneManager.MoveToArea(card, area, playerId);
            return card;
        }

        /// <summary>取值表达式求值（把 `ValueContext` 装配收敛到一处，避免每个用例抄一遍字段）。</summary>
        private static (EffectValueResolver.ValueEvalResult st, int value, string reason) Eval(
            GameInitializer game, string expr, CardInstance source, CardInstance target)
        {
            var st = EffectValueResolver.Evaluate(expr,
                new EffectValueResolver.ValueContext
                {
                    Source = source,
                    Target = target,
                    CardManager = game.CardManager,
                    ZoneManager = game.ZoneManager,
                    PlayerManager = game.PlayerManager,
                    AreaManager = game.AreaManager,
                }, out int value, out string reason);
            return (st, value, reason);
        }

        // ==================== ① 图标计数：单卡 ====================

        /// <summary>
        /// WM017 的取数口：X＝该角色［黑刀］与［白刀］之和 ⇒ 印刷"战斗 3 / 先手战斗 2"应得 5。
        /// 同时守"**两张卡的图标不能串**"：目标卡若被误取成来源卡，值会变成来源的 0。
        /// </summary>
        public void TestIcon_单卡印刷之和()
        {
            var game = NewGame();
            string area = Areas(game)[0];

            var source = OnField(game, Probe("IC_src", str: 4), 1, area);
            var target = OnField(game, Probe("IC_tgt", str: 3, fstr: 2), 1, area);

            var (st, value, reason) = Eval(game, "计数:图标:黑刀,白刀:目标", source, target);
            Assert.AreEqual(EffectValueResolver.ValueEvalResult.Ok, st, $"取值必须成功（失败原因：{reason}）");
            Assert.AreEqual(5, value, "目标『战斗 3 ＋ 先手战斗 2』⇒ 5（取错对象会读到来源卡的 4 或 0）");

            var (st2, value2, _) = Eval(game, "计数:图标:黑刀,白刀:自身", source, target);
            Assert.AreEqual(EffectValueResolver.ValueEvalResult.Ok, st2, "『自身』也必须成功");
            Assert.AreEqual(4, value2, "『自身』取来源卡（战斗 4），不能串成目标卡的 5");

            // 清单里没写的图标类型不参与：只问【黑眼】时，战斗再高也得 0
            var (st3, value3, _) = Eval(game, "计数:图标:黑眼:目标", source, target);
            Assert.AreEqual(EffectValueResolver.ValueEvalResult.Ok, st3, "合法图标名但该卡没有 ⇒ 成功且为 0");
            Assert.AreEqual(0, value3, "只统计清单内的图标（这里两者都没有【黑眼】）");
        }

        // ==================== ② 图标计数：玩家级与失败面 ====================

        /// <summary>
        /// 玩家级统计的三个排除条件（暗藏 / 非争夺区 / 非本方）必须各自生效。
        /// 三个都排除掉之后若还等于总数，说明某个 `continue` 被删了 —— 而这类删除不会报错。
        /// </summary>
        public void TestIcon_玩家级排除暗藏非争夺区非本方()
        {
            var game = NewGame();
            var areas = Areas(game);

            OnField(game, Probe("IC_a", str: 3, fstr: 2), 1, areas[0]);          // 计入：5
            var covert = OnField(game, Probe("IC_hidden", str: 99), 1, areas[0]); // 暗藏 ⇒ 不计
            covert.SetCovert(true);

            var handCard = game.CardManager.CreateCardInstance(Probe("IC_hand", str: 77), 1);   // 手牌 ⇒ 不计

            OnField(game, Probe("IC_enemy", str: 50), 2, areas[1]);              // 敌方 ⇒ 不计

            int mine = IconCountRule.CountForPlayer(1, "黑刀,白刀", game.CardManager);
            Assert.AreEqual(5, mine,
                "本方只应统计『争夺区＋本方操控＋正面＋角色』（暗藏者不提供图标，手牌不算）");

            int theirs = IconCountRule.CountForPlayer(2, "黑刀,白刀", game.CardManager);
            Assert.AreEqual(50, theirs, "敌方自己那 50 点要算在他头上（不能因为跨阵营统计就都算给 1 号）");

            Assert.IsNotNull(handCard, "用例前提：手牌卡确实建出来了（否则『手牌不计』是空断言）");
        }

        /// <summary>
        /// **失败面**：图标名拼错必须 `Fail`，**不能**回落成 0。
        /// 回落 0 的后果：WM017 会"照常发动、伤害 0"，日志干净，只能靠玩家发现。
        /// </summary>
        public void TestIcon_图标名拼错必须失败()
        {
            var game = NewGame();
            var src = OnField(game, Probe("IC_bad", str: 3), 1, Areas(game)[0]);

            var st = EffectValueResolver.Evaluate("计数:图标:黑刃:自身",
                new EffectValueResolver.ValueContext { Source = src, CardManager = game.CardManager },
                out int value, out string reason);

            Assert.AreEqual(EffectValueResolver.ValueEvalResult.Fail, st,
                "未登记的图标名『黑刃』必须让整条表达式失败（不许当成 0 个图标）");
            Assert.IsTrue(reason != null && reason.Contains("黑刃"),
                $"失败原因要点名是哪个图标名写错了（实际：{reason}）");
            Assert.AreEqual(0, value, "失败时 value 无意义（守 `Fail` 与 `Ok+0` 不能同读）");
        }

        /// <summary>
        /// **混合清单**（一个合法 ＋ 一个拼错）也必须整条失败。
        /// 这是最危险的一种退化：若实现"跳过不认识的名字继续算"，`黑刀,黑刃` 会安静地按"只有一个黑刀"结算，
        /// 而 `黑刃` 本该是某个图标 —— 卡面少算、无日志、无报错。
        /// </summary>
        public void TestIcon_混合清单含拼错也必须失败()
        {
            var game = NewGame();
            var src = OnField(game, Probe("IC_mix", str: 3), 1, Areas(game)[0]);

            var (st, _, reason) = Eval(game, "计数:图标:黑刀,黑刃:自身", src, null);
            Assert.AreEqual(EffectValueResolver.ValueEvalResult.Fail, st,
                "清单里只要有一个未登记的图标名，整条表达式就必须失败（不许只算认得的那个）");
            Assert.IsTrue(reason != null && reason.Contains("黑刃"), $"原因要点名『黑刃』（实际：{reason}）");
        }

        /// <summary>`主体` 写错同样 fail-closed（`对面` 不是登记值），否则会静默按"本方"或"敌方"算。</summary>
        public void TestIcon_主体未登记必须失败()
        {
            var game = NewGame();
            var src = OnField(game, Probe("IC_bad2", str: 3), 1, Areas(game)[0]);

            var st = EffectValueResolver.Evaluate("计数:图标:黑刀:对面",
                new EffectValueResolver.ValueContext { Source = src, CardManager = game.CardManager },
                out _, out string reason);

            Assert.AreEqual(EffectValueResolver.ValueEvalResult.Fail, st, "未登记的主体必须失败");
            Assert.IsTrue(reason != null && reason.Contains("对面"), $"原因要点名主体（实际：{reason}）");
        }

        // ==================== ③ 谓词：本方图标多于敌方 ====================

        /// <summary>
        /// WM019 的条件：**严格大于**才成立。
        /// 必须两向都测：5&gt;3 成立、5&gt;5 **不**成立 —— 只测前者抓不到"把 &gt; 写成 ≥"。
        /// </summary>
        public void TestIcon_谓词_严格大于()
        {
            var game = NewGame();
            var areas = Areas(game);

            var src = OnField(game, Probe("IC_p_src", str: 5), 1, areas[0]);
            OnField(game, Probe("IC_p_foe1", str: 3), 2, areas[1]);

            Assert.IsTrue(game.EffectEngine.EvaluateCondition("本方图标多于敌方", src, null, null, -1, null,
                    "黑刀"),
                "本方 5 > 敌方 3 ⇒ 条件成立");

            // 敌方追平到 5：此时 5 > 5 不成立（这一条专抓 `>` 被写成 `>=`）
            OnField(game, Probe("IC_p_foe2", str: 2), 2, areas[1]);

            Assert.IsFalse(game.EffectEngine.EvaluateCondition("本方图标多于敌方", src, null, null, -1, null,
                    "黑刀"),
                "本方 5 = 敌方 5 ⇒ 『大于』**不**成立（相等不算多）");

            // 再给敌方加 1：5 < 6 ⇒ 仍不成立，且方向不能反（不能算成"敌方多于本方"）
            OnField(game, Probe("IC_p_foe3", str: 1), 2, areas[2]);

            Assert.IsFalse(game.EffectEngine.EvaluateCondition("本方图标多于敌方", src, null, null, -1, null,
                    "黑刀"),
                "本方 5 < 敌方 6 ⇒ 不成立");
        }

        /// <summary>谓词的图标名拼错必须**不满足**（fail-closed），不许当成"0 个图标 ⇒ 也许成立"。</summary>
        public void TestIcon_谓词_图标名拼错判不满足()
        {
            var game = NewGame();
            var src = OnField(game, Probe("IC_p_bad", str: 5), 1, Areas(game)[0]);

            Assert.IsFalse(game.EffectEngine.EvaluateCondition("本方图标多于敌方", src, null, null, -1, null,
                    "黑刃"),
                "拼错图标名 ⇒ 条件不满足（否则 WM019 会给一个根本没算过的加成）");
        }

        // ==================== ④ 条件式双向发动 ====================

        private static EffectData BothSidesAbility(string prereq) => new()
        {
            EffectId = "wm_bothsides_probe",
            Timing = EffectTiming.AttachmentActivated,
            ActivatableByBothSides = true,
            BothSidesPrereq = prereq,
            Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
        };

        /// <summary>前提为空 ⇒ 逐字沿用旧行为（无条件双向发动，XQ022）。</summary>
        public void TestBothSides_未声明前提不受影响()
        {
            var game = NewGame();
            var card = OnField(game, Probe("BS_plain", str: 1), 1, Areas(game)[0]);
            var e = BothSidesAbility("");

            Assert.IsTrue(ActivateEligibility.MeetsBothSidesPrereq(e, card, 2, game.CardManager, out string reason),
                $"没有前提时对手当然可以发动（原因：{reason}）");
        }

        /// <summary>
        /// 卡文限制的是「**敌方玩家**也可以发动」⇒ 控制者自己发动**不看**这条前提。
        /// 若实现反了，敌方秘社没有【隐秘】时控制者自己也发动不了（卡直接废掉）。
        /// </summary>
        public void TestBothSides_控制者自己不看前提()
        {
            var game = NewGame();
            var card = OnField(game, Probe("BS_owner", str: 1), 1, Areas(game)[0]);
            var e = BothSidesAbility("秘社标志:隐秘:1");

            Assert.IsTrue(ActivateEligibility.MeetsBothSidesPrereq(e, card, 1, game.CardManager, out string reason),
                $"控制者自己发动不受前提限制（原因：{reason}）");
        }

        /// <summary>前提不满足时，对手**不能**发动，且原因要说清缺什么。</summary>
        public void TestBothSides_对手无隐秘被拒()
        {
            var game = NewGame();
            var card = OnField(game, Probe("BS_deny", str: 1), 1, Areas(game)[0]);
            var e = BothSidesAbility("秘社标志:隐秘:1");

            Assert.IsFalse(ActivateEligibility.MeetsBothSidesPrereq(e, card, 2, game.CardManager, out string reason),
                "对手（2 号）秘社上没有【隐秘】⇒ 对手不得发动");
            Assert.IsTrue(reason != null && reason.Contains("隐秘"), $"原因要说明缺【隐秘】（实际：{reason}）");
        }

        /// <summary>前提满足时对手可以发动 —— 计数对象是**发动者自己**的秘社（"敌方"是控制者视角）。</summary>
        public void TestBothSides_对手有隐秘可发动()
        {
            var game = NewGame();
            var card = OnField(game, Probe("BS_allow", str: 1), 1, Areas(game)[0]);
            var e = BothSidesAbility("秘社标志:隐秘:1");

            CouncilMarks.Add(game.ZoneManager, game.CardManager, 2, CouncilMarks.Secret, 1);

            Assert.IsTrue(ActivateEligibility.MeetsBothSidesPrereq(e, card, 2, game.CardManager, out string reason),
                $"2 号自己秘社上有【隐秘】⇒ 对手可以发动（原因：{reason}）");

            // 反向：给**控制者**（1 号）加【隐秘】不能帮到 2 号 —— 否则等于"看错人的秘社"
            var game2 = NewGame();
            var card2 = OnField(game2, Probe("BS_allow2", str: 1), 1, Areas(game2)[0]);
            CouncilMarks.Add(game2.ZoneManager, game2.CardManager, 1, CouncilMarks.Secret, 1);

            Assert.IsFalse(ActivateEligibility.MeetsBothSidesPrereq(e, card2, 2, game2.CardManager, out _),
                "前提看的是**发动者**的秘社；控制者自己有【隐秘】不能让对手发动");
        }

        /// <summary>数量段写错（非数字）必须 fail-closed 并报错，不许退化成"恒成立"。</summary>
        public void TestBothSides_数量段非法必须拒绝()
        {
            var game = NewGame();
            var card = OnField(game, Probe("BS_bad", str: 1), 1, Areas(game)[0]);
            var e = BothSidesAbility("秘社标志:隐秘:abc");

            CouncilMarks.Add(game.ZoneManager, game.CardManager, 2, CouncilMarks.Secret, 3);

            Assert.IsFalse(ActivateEligibility.MeetsBothSidesPrereq(e, card, 2, game.CardManager, out string reason),
                "数量段不是数字 ⇒ 不可发动（fail-closed）");
            Assert.IsTrue(reason != null && reason.Contains("数量段"), $"原因要指出数量段问题（实际：{reason}）");
        }

        /// <summary>
        /// **只写前提、忘翻布尔** 也必须双向可发动。
        /// 这条是防"静默失效"：若只认 `ActivatableByBothSides`，对手会连按钮都看不到，而前提写得再对也没人发现。
        /// </summary>
        public void TestBothSides_只写前提即视为双向()
        {
            Assert.IsTrue(ActivateEligibility.IsBothSidesActivatable(new EffectData { BothSidesPrereq = "秘社标志:隐秘:1" }),
                "声明了前提 ⇒ 视为双向发动（否则对手根本看不到按钮）");
            Assert.IsTrue(ActivateEligibility.IsBothSidesActivatable(new EffectData { ActivatableByBothSides = true }),
                "旧字段语义不变");
            Assert.IsFalse(ActivateEligibility.IsBothSidesActivatable(new EffectData()),
                "两个都没写 ⇒ 普通能力，只有控制者能发动");
        }
    }
}
