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
    /// 【2026-10 实测反馈·第六批】7 条用户实测缺陷的回归单测：
    ///  ① **JC103** 一次性减费：打出下一张卡后费用修正必须被消费（费用被减到 0 也要消费）⇒ 手牌减费提示随之刷新；
    ///  ② **JC104** 预测窗必须是"预测动作 UI"的文案（不得显示成调查对抗 UI）；
    ///  ③ **JC105** 光环必须覆盖**运行期获得【灵体】的卡**（JC106 授予灵体后立刻补授白星）；
    ///  ④ **JC106** 授予的【灵体】必须被识别并**抵挡伤害**；
    ///  ⑤ **JC108** 改为**双击激活 → 选择目标**（自身可选）；
    ///  ⑥ **JC110** 手牌行动：可在**手牌双击**发动；
    ///  ⑦ **JC111** 是**防御 1** 的角色（不是无防御卡）。
    /// </summary>
    public class JCBugfixBatch4Tests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/JC/";

        // ==================== 基础工具 ====================

        private static GameInitializer NewGame(int areas = 2)
        {
            var game = new GameInitializer { DebugSeed = 132 };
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

        private static List<string> Areas(GameInitializer game) => game.AreaManager.GetOrderedAreaUids();
        private static string FirstArea(GameInitializer game) => Areas(game)[0];

        /// <summary>探针（可指定组织 / 领域图标数 / 防御）。</summary>
        private static PlayerCardData Probe(string uid, int defense = 2, string organization = null,
            int domains = 0, CardCategory category = CardCategory.Character, int cost = 0)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = cost,
                CategoryFlag = category, Defense = defense,
            };
            if (!string.IsNullOrEmpty(organization)) tmpl.Organization = organization;
            for (int i = 0; i < domains; i++) tmpl.MagicDomains.Add((MagicDomain)i);
            tmpl.SubCategories.Add("人类");
            tmpl._effectsInjected = true;
            return tmpl;
        }

        private static CardInstance OnField(GameInitializer game, PlayerCardData tmpl, int playerId, string area)
        {
            var inst = game.CardManager.CreateCardInstance(tmpl, playerId);
            game.ZoneManager.MoveToArea(inst, area, playerId);
            return inst;
        }

        /// <summary>给某玩家若干资产（提供可用费用；默认颜色 5＝鲜血，够 JC106 的 5:1 颜色忠诚）。</summary>
        private static void GiveAssets(GameInitializer game, int playerId, int n, CardColor color = (CardColor)5)
        {
            for (int i = 0; i < n; i++)
            {
                var tmpl = Probe($"TS_b4_asset_{playerId}_{i}", defense: -1, category: CardCategory.Attachment);
                tmpl.Colors.Add(color);
                var asset = game.CardManager.CreateCardInstance(tmpl, playerId);
                game.ZoneManager.MoveToAsset(asset, playerId);
            }
        }

        private static void Drain(GameInitializer game)
        {
            for (int i = 0; i < 60 && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
        }

        /// <summary>推进到自己（P1）的行动步骤且持优先权（A 档打出的前置）。</summary>
        private static void AdvanceToMyActionStep(GameInitializer game, int playerId = 1, int maxPasses = 120)
        {
            for (int i = 0; i < maxPasses; i++)
            {
                bool ready = (game.TurnManager.CurrentPhase == global::TurnManager.TurnPhase.ActionFirst
                              || game.TurnManager.CurrentPhase == global::TurnManager.TurnPhase.ActionSecond)
                             && game.TurnManager.PriorityPlayerId == playerId
                             && game.StackManager.IsEmpty;
                if (ready) return;
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
            }
        }

        private static EffectData FindEffect(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList) if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        /// <summary>结算一次 JC106（"黑星/白星→黑刀 + 获得灵体"）。</summary>
        private static void ApplyJC106(GameInitializer game, CardInstance target)
        {
            var tmpl = Load("JC106_jiushenmiyi");
            var spell = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.MoveToHand(spell, 1);
            EffectEngine.Instance.ResolveEffect(FindEffect(tmpl, "JC106_1_ReplaceStarsToBladeAndGainSpirit"), spell, target);
        }

        private sealed class 直接入栈触发视图 : Script.Interfaces.ITriggerView
        {
            public void OpenTriggerOrderForPlayer(int ownerPlayerId, List<StackEffectInstance> triggers,
                System.Action<List<StackEffectInstance>> onEnterStack, System.Action onDone)
            {
                onEnterStack?.Invoke(triggers);
                onDone?.Invoke();
            }

            public void RequestTargetSelection(StackEffectInstance trigger, List<string> validTargetUids,
                System.Action<string> onPicked) => onPicked?.Invoke(null);

            public void RemoveOrderEntries(List<StackEffectInstance> entries) { }
        }

        // ==================== ① JC103：一次性减费的消费与 UI 刷新 ====================

        /// <summary>
        /// 【B-JC103-1】报障原话：「UI没刷新」。根因：一次性减费在 0 费路径不消费 ⇒ 修正残留、手牌提示不刷新。
        ///
        /// JC103 的"下一张【梦境行者】牌费用 -1（一次性）"由**下一张牌**消费。
        /// 场景：1 费【梦境行者】角色被减到 **0 费** 打出 —— 减免**确实被用掉**，必须消费并移除修正
        /// （消费点会广播 `CostModChanged` ⇒ 手牌减费提示刷新）。
        /// 现状缺陷：消费写在 `totalCost > 0` 分支里 ⇒ 0 费路径**不消费**，修正残留（继续减下一张、UI 不刷新）。
        /// </summary>
        public void TestB4_1A_JC103一次性减费_费用被减到0也必须消费()
        {
            var game = NewGame();
            string area = FirstArea(game);
            game.TurnManager.SetTriggerView(new 直接入栈触发视图());
            game.TurnManager.PriorityPlayerId = 1;

            // 手牌：1 费【梦境行者】角色（探针：组织＝梦境行者、Cost＝1）
            var cheap = game.CardManager.CreateCardInstance(
                Probe("TS_b4_103_cheap", defense: 2, organization: "梦境行者", cost: 1), 1);
            game.ZoneManager.MoveToHand(cheap, 1);

            // JC103 激活登记的减免（与卡脚本同一写法：-1 / 组织:梦境行者 / 一次性）
            EffectEngine.Instance.ApplyCostModification(1, 1, game.TurnManager.TurnCount, "组织:梦境行者",
                consumeOnce: true);
            Assert.AreEqual(1, EffectEngine.Instance.GetCostModification(1, cheap.PlayerTemplate.CardName, "梦境行者"),
                "前置：一次性减免 1 生效");

            AdvanceToMyActionStep(game);
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, cheap.UID, area, null),
                $"打出 1 费【梦境行者】（被减到 0 费）：阶段={game.TurnManager.CurrentPhase} 优先权={game.TurnManager.PriorityPlayerId}");

            Assert.AreEqual(0, EffectEngine.Instance.GetCostModification(1, cheap.PlayerTemplate.CardName, "梦境行者"),
                "一次性减免**必须已被消费**（费用被减到 0 的路径同样要消费；残留会让下一张继续被减、手牌提示不刷新）");
        }

        /// <summary>【对照】费用 ≥1（真的扣了费）时的一次性减免消费（既有行为，防回归）。</summary>
        public void TestB4_1B_JC103一次性减费_正常扣费路径消费()
        {
            var game = NewGame();
            string area = FirstArea(game);
            game.TurnManager.SetTriggerView(new 直接入栈触发视图());
            game.TurnManager.PriorityPlayerId = 1;
            GiveAssets(game, 1, 4);

            var card = game.CardManager.CreateCardInstance(
                Probe("TS_b4_103_cost3", defense: 2, organization: "梦境行者", cost: 3), 1);
            game.ZoneManager.MoveToHand(card, 1);
            EffectEngine.Instance.ApplyCostModification(1, 1, game.TurnManager.TurnCount, "组织:梦境行者",
                consumeOnce: true);

            AdvanceToMyActionStep(game);
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, card.UID, area, null), "打出 3 费【梦境行者】（减 1）");
            Assert.AreEqual(0, EffectEngine.Instance.GetCostModification(1, card.PlayerTemplate.CardName, "梦境行者"),
                "一次性减免已消费");
            Assert.AreEqual(0, game.CardManager.CreateCardInstance(
                Probe("TS_b4_103_probe2", organization: "梦境行者"), 1).GetAttribute("费用减少"),
                "对照：无残留费用修正");
        }

        // ==================== ② JC104：预测窗文案（不得显示成调查对抗 UI） ====================

        /// <summary>
        /// 【B-JC104-1】报障原话：「弹出的预测框是调查对抗获胜框，UI 上可以复用但是不能显示调查对抗获胜」。
        ///
        /// JC104 的"预测3"复用了同一份分配窗机制，但**显示上不能是调查对抗 UI**：
        /// 窗口标题栏、窗内标题、两区标题、提示行都由**可复用文案**（`AllocationWindowTexts.Prediction`）
        /// 按场景给出 ⇒ 任何预测类效果都拿到"预测"文案；调查对抗那份文案保持原样（同一机制、两套文案）。
        /// </summary>
        public void TestB4_2A_JC104预测窗文案_不是调查对抗UI()
        {
            var pred = Script.UI.AllocationWindowTexts.Prediction(3);
            Assert.AreEqual("预测3", pred.WindowTitle, "窗口标题栏＝『预测3』（不得是『调查对抗』）");
            Assert.IsTrue(pred.Title.Contains("预测3") && pred.Title.Contains("牌库顶"), "窗内标题＝预测口径");
            Assert.IsFalse(pred.Title.Contains("调查"), "窗内标题不得出现『调查』字样");
            Assert.IsFalse(pred.WindowTitle.Contains("调查"), "窗口标题栏不得出现『调查』字样");
            Assert.IsTrue(pred.TopZoneHeader.Contains("置于牌库顶"), "上区标题＝『置于牌库顶』（预测动作口径）");
            Assert.IsTrue(pred.BottomZoneHeader.Contains("置于牌库底"), "下区标题＝『置于牌库底』");
            Assert.IsFalse(pred.TopZoneHeader.Contains("调查") || pred.Hint.Contains("调查对抗"),
                "两区标题/提示行不得出现调查对抗字样");
            Assert.AreEqual("预测窗口", pred.LogTag, "日志前缀＝预测窗口");

            var inv = Script.UI.AllocationWindowTexts.Investigation(2);
            Assert.AreEqual("调查对抗", inv.WindowTitle, "调查对抗那份文案不变（同一机制、两套文案）");
            Assert.AreEqual("2地区调查对抗获胜", inv.Title, "调查对抗标题不变");
            Assert.AreEqual("调查窗口", inv.LogTag, "调查对抗日志前缀不变");
            Assert.AreEqual("⬅ 放到牌库顶（左侧卡在上方）", inv.TopZoneHeader, "调查对抗上区标题不变（2026-10 起改为左右布局口径）");
        }

        // ==================== ③ JC105：光环必须覆盖"运行期获得灵体"的卡 ====================

        /// <summary>
        /// 【用户口径·③】JC105 的持续光环"所有**其他本方灵体角色**获得［白星］"必须把
        /// **运行期获得【灵体】的卡**（JC106 授予）也算进受影响集合 ⇒ 授予灵体后**立刻补授白星**
        /// （现状缺陷：光环只在"卡移动/回合开始"时重算，关键字授予不触发重算 ⇒ 缺这枚白星）。
        /// </summary>
        /// 【B-JC105-1】报障原话：「JC106 授予的灵体没有让卡获得白星」——光环筛选必须含**运行期**获得的灵体。
        public void TestB4_3A_JC105光环_JC106授予灵体后立刻补授白星()
        {
            var game = NewGame();
            string area = FirstArea(game);
            OnField(game, Load("JC105_emenglingzhu"), 1, area);
            var plain = OnField(game, Probe("TS_b4_105_plain", defense: 3), 1, area);

            Assert.IsFalse(DamageRules.IsSpirit(plain), "前置：本卡不是灵体");
            Assert.IsFalse(plain.HasIcon("白星"), "前置：非灵体 ⇒ 不上白星");

            ApplyJC106_OnlySpirit(game, plain);   // 只授予【灵体】（**不**施加 7e 图标改写，否则白星会被改写成黑刀）

            Assert.IsTrue(DamageRules.IsSpirit(plain), "JC106 已授予【灵体】");
            Assert.IsTrue(plain.HasIcon("白星"),
                "获得【灵体】后应被 JC105 光环补授【白星】（光环受影响集合必须含运行期获得灵体的卡）");
            // 注：JC106 的 7e 改写与光环的互动另见 TestB4_8A / TestB4_8B（改写最后施加 ⇒ 白星被改写成黑刀）。
        }

        // ==================== ④ JC106：授予的灵体要能抵挡伤害 ====================
        /// <summary>
        /// 【用户口径·④】JC106"并获得灵体"授予的是**可用的【灵体】**：`IsSpirit` 为真，
        /// 且当"本方（含自身）在本地区的魔法领域图标数 ＞ 对手"时**本次伤害被防止**（不落地、不判死）。
        /// </summary>
        /// 【B-JC106-1】报障原话：「授予灵体没有抵挡伤害」——`IsSpirit` 与伤害防止消费点必须认运行期授予。
        public void TestB4_4A_JC106授予灵体_判定与伤害防止()
        {
            var game = NewGame();
            string area = FirstArea(game);
            var victim = OnField(game, Probe("TS_b4_106_t", defense: 3, domains: 2), 1, area);   // 本方 2 个领域图标
            OnField(game, Probe("TS_b4_106_f", defense: 3), 2, area);                            // 对手 0 个

            Assert.IsFalse(DamageRules.IsSpirit(victim), "前置：授予前不是灵体");
            ApplyJC106(game, victim);

            Assert.IsTrue(DamageRules.IsSpirit(victim), "JC106 授予的【灵体】必须被识别（运行期关键字）");
            Assert.IsTrue(DamageRules.IsSpiritPrevention(victim, game.ZoneManager),
                "本方领域图标（2）＞ 对手（0）⇒ 判定应防止伤害");

            game.CardManager.DealDamageToInstance(victim, 2);
            Assert.AreEqual(0, victim.Damage, "【灵体】生效 ⇒ 伤害不落地");
            Assert.AreEqual(CardZone.AreaZone, victim.CurrentZone, "未被伤害 ⇒ 不死亡");
        }

        // ============ 【2026-10 用户实测场景】JC105 光环 × JC106 改写（第二个层序验收锚点） ============

        /// <summary>
        /// 【用户实测场景】JC105 噩梦领主（灵体·光环"所有其他本方灵体角色获得［白星］"）＋ JC108 乔治·帕佐
        /// （印刷 **势力 2**、先手调查 2）同场，对 JC108 使用 **JC106**（"所有［黑星］和［白星］都替换为［黑刀］，
        /// 并获得灵体"）。
        ///
        /// **按"层级计算"口径**（7e 最后施加；替换对象＝**图标集合**，且**含印刷图标**——`BuildMirroredIconGrants`
        /// 证明本项目把印刷 `Strength/Investigation/Power/FirstStrike*` 就当能力图标读）：
        ///   · 7c：JC106 授予【灵体】⇒ JC105 光环对 JC108 授予［白星］（＋先手势力 1）
        ///   · 7e：JC108 的 **2 个印刷［黑星］**（＝印刷势力 2）＋ 光环的 **1 个［白星］** 一律改写为［黑刀］
        ///   ⇒ **战斗 3**（0 印刷 ＋ 3 个黑刀）、**势力 0**、先手势力 0、`HasIcon(白星)=false`、`HasIcon(黑刀)=true`
        /// 现状（改造前）实测：**战斗 2、势力 1、白星仍在、无黑刀**（见 DIAG 打印）。
        /// </summary>
        [Scenario("SCN-JC106-REWRITE")]
        public void TestB4_8B_JC105光环白星_必须先于JC106改写生效()
        {
            var game = NewGame();
            string area = FirstArea(game);
            var jc105 = OnField(game, Load("JC105_emenglingzhu"), 1, area);
            var jc108 = OnField(game, Load("JC108_qiaozhipazuozhimengren"), 1, area);
            DumpB4_8B("施放前", jc108, jc105, game);
            ApplyJC106(game, jc108);
            DumpB4_8B("施放后", jc108, jc105, game);

            Assert.AreEqual(2, AreaStatsCalculator.ValueOf(jc108, CombatManager.CombatType.Investigation, game.PlayerManager),
                "调查不受影响（先手：印刷先手调查 2；JC106 只动黑星/白星）");
            Assert.AreEqual(3, jc108.CurrentStrength,
                "战斗 = 印刷 0 ＋ 2 个印刷［黑星］→黑刀 ＋ 1 个光环［白星］→黑刀 = 3");
            Assert.AreEqual(0, jc108.CurrentPower, "势力：印刷 2（＝2 个［黑星］）被整体改写为［黑刀］⇒ 0");
            Assert.AreEqual(0, jc108.GetAttribute("先手势力"), "白星（＝先手势力 +1）被改写 ⇒ 0");
            Assert.IsFalse(jc108.HasIcon("白星"), "改写后 JC108 不应再有［白星］（含光环发的那一枚）");
            Assert.IsTrue(jc108.HasIcon("黑刀"), "改写必须产出［黑刀］");
        }

        /// <summary>【锚点诊断】打印 JC108/JC105 的全部口径（图标／属性／总值／对抗值），供层序改造核对。</summary>
        private static void DumpB4_8B(string tag, CardInstance jc108, CardInstance jc105, GameInitializer game)
        {
            Godot.GD.Print($"[DIAG {tag}] JC108 调={jc108.CurrentInvestigation} 战={jc108.CurrentStrength} 势={jc108.CurrentPower} " +
                           $"先手调={jc108.GetAttribute("先手调查")} 先手战={jc108.GetAttribute("先手战斗")} 先手势={jc108.GetAttribute("先手势力")} " +
                           $"灵体={jc108.HasKeyword("灵体")} " +
                           $"图标[黑星={jc108.HasIcon("黑星")} 白星={jc108.HasIcon("白星")} 黑刀={jc108.HasIcon("黑刀")} 白眼={jc108.HasIcon("白眼")} 黑眼={jc108.HasIcon("黑眼")} 白刀={jc108.HasIcon("白刀")}] " +
                           $"授予表[调={jc108.GetAttribute("调查")} 战={jc108.GetAttribute("战斗")} 势={jc108.GetAttribute("势力")} 防={jc108.GetAttribute("防御")}]");
            Godot.GD.Print($"[DIAG {tag}] JC108 对抗值：调查={AreaStatsCalculator.ValueOf(jc108, CombatManager.CombatType.Investigation, game.PlayerManager)} " +
                           $"战斗={AreaStatsCalculator.ValueOf(jc108, CombatManager.CombatType.Strength, game.PlayerManager)} " +
                           $"势力={AreaStatsCalculator.ValueOf(jc108, CombatManager.CombatType.Power, game.PlayerManager)}");
            Godot.GD.Print($"[DIAG {tag}] JC105 调={jc105.CurrentInvestigation} 战={jc105.CurrentStrength} 势={jc105.CurrentPower} " +
                           $"先手战={jc105.GetAttribute("先手战斗")} 灵体={jc105.HasKeyword("灵体")} 白星={jc105.HasIcon("白星")} 黑刀={jc105.HasIcon("黑刀")}");
        }

        /// <summary>
        /// 【2026-10 用户口径·**JC105/JC106 互动缺陷 → 层系统改造的验收锚点**】
        ///
        /// 现象（已实测复现）：JC105 的【白星】光环授予与 JC106 的"黑星/白星 → 黑刀"替换**互相打架**，
        /// **替换后白星仍在**。实测日志：
        /// <code>
        /// [EffectEngine] ⇄ 图标替换：探针_TS_b4_105106 的 [白星]×1 → [黑刀]（直到回合结束）
        /// [DIAG 层] 替换前势力=0 替换后势力=0 仍有白星=True 有黑刀=False
        /// </code>
        ///
        /// 根因（两条效应**没有层序**，各自直接改实例）：
        ///  ① `ReplaceIcon` 用**当前已含光环授予**的 `CurrentPower` 当替换计数，再 `Grant` 增量到实例上；
        ///     "先手势力"这类授予量在 `CurrentPower` 里**看不见**（只有 `GetAttribute` 看得到）⇒ 计数算错；
        ///  ② 替换只是"再 Grant 一笔负的属性" ⇒ 把光环那笔授予**记账抵消**掉；随后 `ReevaluateAuras`
        ///     的"自愈补授"发现光环记录里的白星不见了、而目标仍符合光环条件 ⇒ **重新授予**，
        ///     于是替换结果被抹掉（图层语义里这应当是"替换生效、光环的白星不再存在"）。
        ///
        /// 处理：本用例标记为 **[KnownDefect]**（当前失败不计入套件失败，但每次运行都会打印 `[KNOWN]`），
        /// 作为层系统改造的**验收条件**——层系统落地后它会自动通过，并打印 `[FIXED?]` 提醒摘标记。
        /// </summary>
        public void TestB4_8A_JC105JC106互动_白星替换后不得被光环复活()
        {
            var game = NewGame();
            string area = FirstArea(game);
            OnField(game, Load("JC105_emenglingzhu"), 1, area);                 // 光环源（自身是灵体）
            var probe = OnField(game, Probe("TS_b4_105106", defense: 5), 1, area);
            // 让探针成为灵体，从而被 JC105 光环覆盖 → 获授【白星】
            ApplyJC106_OnlySpirit(game, probe);
            Assert.IsTrue(probe.HasIcon("白星"), "前置：灵体 ⇒ JC105 光环授予【白星】");

            int powerWithStar = probe.CurrentPower;
            int firstStrikePowerWithStar = probe.GetAttribute("先手势力");
            // 施加 JC106 的图标替换（黑星/白星 → 黑刀）
            ApplyJC106(game, probe);
            int afterReplace = probe.CurrentPower;
            Godot.GD.Print($"[DIAG 层] 替换前 势力={powerWithStar} 先手势力={firstStrikePowerWithStar}；" +
                           $"替换后 势力={afterReplace} 先手势力={probe.GetAttribute("先手势力")} " +
                           $"仍有白星={probe.HasIcon("白星")} 有黑刀={probe.HasIcon("黑刀")}");

            Assert.IsFalse(probe.HasIcon("白星"),
                "JC106『所有［黑星］和［白星］都替换为［黑刀］』⇒ 替换后不应再有【白星】" +
                "（当前缺陷：光环自愈补授把白星复活）");
            Assert.IsTrue(probe.HasIcon("黑刀"),
                "替换必须留下【黑刀】（当前缺陷：替换量按错误基数计算 ⇒ 连黑刀都没留下）");
        }

        /// <summary>只施加 JC106 的"获得灵体"（不替换图标），供上面的诊断用例铺垫光环条件。</summary>
        private static void ApplyJC106_OnlySpirit(GameInitializer game, CardInstance target)
        {
            var tmpl = Load("JC106_jiushenmiyi");
            var spell = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.MoveToHand(spell, 1);
            EffectEngine.Instance.ResolveEffect(new EffectData
            {
                EffectId = "TS_b4_106_spirit_only",
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Gain, Args = new Array<string> { "灵体", "1", "目标" } },
                },
            }, spell, target);
        }

        /// <summary>【对照】对手领域图标更多 ⇒ 灵体**不**防止（规则是"严格小于才防止"）。</summary>
        public void TestB4_4B_JC106灵体_对手图标更多则不防止()
        {
            var game = NewGame();
            string area = FirstArea(game);
            var victim = OnField(game, Probe("TS_b4_106_t2", defense: 5), 1, area);              // 本方 0 个
            OnField(game, Probe("TS_b4_106_f2", defense: 3, domains: 2), 2, area);                // 对手 2 个

            ApplyJC106(game, victim);
            Assert.IsTrue(DamageRules.IsSpirit(victim), "前置：是灵体");
            Assert.IsFalse(DamageRules.IsSpiritPrevention(victim, game.ZoneManager),
                "对手图标更多 ⇒ 不防止（严格小于才防止）");
            game.CardManager.DealDamageToInstance(victim, 2);
            Assert.AreEqual(2, victim.Damage, "未防止 ⇒ 伤害照常落地");
        }

        /// <summary>
        /// 【用户口径·④·**正式打出路径**】JC106 经 `PlayCard`（快速行动）打出并结算后，
        /// **被指定的目标角色**必须获得【灵体】（不是"卡牌自己"）并据此免伤。
        /// 这条锁的是"打出时选定的目标确实随堆叠条目传到结算"（若丢失，`Gain{"灵体","1","目标"}`
        /// 会退化成作用在来源卡上 ⇒ 角色毫无灵体、伤害照常落地＝用户实测现象）。
        /// </summary>
        [Scenario("SCN-JC106-REWRITE")]
        public void TestB4_4C_JC106正式打出_目标角色获得灵体并免伤()
        {
            var game = NewGame();
            string area = FirstArea(game);
            game.TurnManager.SetTriggerView(new 直接入栈触发视图());
            game.TurnManager.PriorityPlayerId = 1;
            GiveAssets(game, 1, 6);   // JC106 费用 2

            var victim = OnField(game, Probe("TS_b4_106_t3", defense: 3, domains: 2), 1, area);
            OnField(game, Probe("TS_b4_106_f3", defense: 3), 2, area);

            var spell = game.CardManager.CreateCardInstance(Load("JC106_jiushenmiyi"), 1);
            game.ZoneManager.MoveToHand(spell, 1);

            AdvanceToMyActionStep(game);   // 快速行动（Response）：在自己行动步骤、堆叠为空、持优先权
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, spell.UID, null, victim.UID),
                $"快速行动打出 JC106（指定目标）：阶段={game.TurnManager.CurrentPhase} 优先权={game.TurnManager.PriorityPlayerId}");            Drain(game);

            Assert.IsFalse(ReferenceEquals(spell, victim), "前置：来源卡与目标卡不同");
            Assert.IsTrue(DamageRules.IsSpirit(victim), "**被指定的目标角色**应获得【灵体】");
            game.CardManager.DealDamageToInstance(victim, 2);
            Assert.AreEqual(0, victim.Damage, "灵体生效 ⇒ 伤害被防止（不落地）");
        }

        /// <summary>
        /// 【用户 2026-10 实测】**同一张卡被 JC106 改写多次，战斗不得累加**——"势力 → 战斗"是
        /// **把图标集合整体改写**（7e），与**施加次数无关**（幂等）。
        /// 曾经的现象：每对同一目标再用一次 JC106，战斗就多 1（当时是"增量记账 + 每次按当前值再换一次"）。
        /// </summary>
        [Scenario("SCN-JC106-REWRITE")]
        public void TestB4_8C_JC106重复使用同一目标_战斗不累加()
        {
            var game = NewGame();
            string area = FirstArea(game);
            var target = OnField(game, Load("JC108_qiaozhipazuozhimengren"), 1, area);   // 印刷势力 2
            int strength0 = target.CurrentStrength;                                       // 0

            ApplyJC106(game, target);
            int afterFirst = target.CurrentStrength;
            Assert.AreEqual(strength0 + 2, afterFirst, "首次改写：印刷 2 个［黑星］ ⇒ 2 个［黑刀］（战斗 +2）");
            Assert.AreEqual(0, target.CurrentPower, "首次改写后不再提供势力");

            ApplyJC106(game, target);   // 第二次
            ApplyJC106(game, target);   // 第三次
            Assert.AreEqual(afterFirst, target.CurrentStrength, "重复使用**不改变**战斗（改写幂等、不累加）");
            Assert.AreEqual(0, target.CurrentPower, "势力仍为 0（不得被后续改写『还回来』）");
            Assert.IsTrue(target.HasIcon("黑刀"), "［黑刀］仍在");
            Assert.IsFalse(target.HasIcon("黑星"), "［黑星］仍不在");
        }

        /// <summary>
        /// 【用户 2026-10 实测·**同控制者 ＋ P1 先手**】JC105（光环发［白星］）＋ JC108（印刷势力 2）同场、
        /// 对 JC108 使用 JC106 —— 期望 **调查 2 / 战斗 3 / 势力 0**（＝印刷 2 个［黑星］＋ 光环 1 个［白星］）。
        /// 同时覆盖**重复施放**：第二次施放后仍应保持 3（既不多算、也不少算）。
        /// 若实战只到 战斗 2 ⇒ 说明光环的［白星］没进改写 —— 看日志 `[图层 7e] … ×N`：N=3 为正常，N=2 为缺白星。
        /// </summary>
        public void TestB4_8D_同控制者先手_JC105光环与JC106改写_应为3战斗()
        {
            var game = NewGame();
            string area = FirstArea(game);
            OnField(game, Load("JC105_emenglingzhu"), 1, area);
            var jc108 = OnField(game, Load("JC108_qiaozhipazuozhimengren"), 1, area);

            ApplyJC106(game, jc108);
            Assert.IsTrue(jc108.HasKeyword("灵体"), "JC106 已授予【灵体】");
            Assert.AreEqual(3, jc108.CurrentStrength,
                "同控制者 ⇒ 光环发的［白星］也算：印刷 2 个［黑星］ ＋ 1 个［白星］ ＝ 3 个［黑刀］");
            Assert.AreEqual(0, jc108.CurrentPower, "势力：2 个［黑星］被整体改写 ⇒ 0");
            Assert.AreEqual(0, jc108.GetAttribute("先手势力"), "白星（先手势力）被改写 ⇒ 0");
            Assert.IsFalse(jc108.HasIcon("白星"), "不再有［白星］");
            Assert.IsTrue(jc108.HasIcon("黑刀"), "改写产出［黑刀］");
            Assert.AreEqual(2, AreaStatsCalculator.ValueOf(jc108, CombatManager.CombatType.Investigation, game.PlayerManager),
                "调查不受影响（先手：印刷先手调查 2）");

            ApplyJC106(game, jc108);   // 重复施放：保持 3
            Assert.AreEqual(3, jc108.CurrentStrength, "重复施放后仍为 3（幂等，不累加）");
            Assert.AreEqual(0, jc108.CurrentPower, "重复施放后势力仍为 0");
        }

        // ==================== ⑨ JC121：双类别卡"打出到地区"按角色进场 ====================

        /// <summary>
        /// 【用户口径·⑨】JC121（`CategoryFlag = 5` ＝ 角色＋附属）**打出到地区**必须按**角色**进场：
        /// 卡文"进场触发：将空鸣御守结附于位于本地区的目标本方角色"——先作为角色进入争夺区，
        /// 再由进场触发把它结附出去（不能一打出就当成附属）。
        /// </summary>
        /// 【B-JC121-1】用户报障「没触发，因为没作为角色打出到地区」的回归锚点。
        /// 【B-JC121-2】同一条问题在云文档里登记了两行，编号只增不改，故两个编号都挂在这里。
        public void TestB4_9A_JC121打出到地区按角色进场()
        {
            var game = NewGame();
            string area = FirstArea(game);
            game.TurnManager.PriorityPlayerId = 1;
            GiveAssets(game, 1, 6);
            AdvanceToMyActionStep(game);

            var jc121 = game.CardManager.CreateCardInstance(Load("JC121_kongmingyushou"), 1);
            game.ZoneManager.MoveToHand(jc121, 1);
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, jc121.UID, area, null),
                $"JC121 应能打出到地区（作为角色）：阶段={game.TurnManager.CurrentPhase}");
            Drain(game);

            // 本地区没有其他本方角色 ⇒ 进场触发取不到宿主（用户口径 A18：留在场上、未结附）
            Assert.AreEqual(CardZone.AreaZone, jc121.CurrentZone, "作为角色进入争夺区（不是附属区）");
            Assert.IsFalse(jc121.IsAttached, "没有合法宿主 ⇒ 保持未结附地留在场上");
            Assert.AreEqual(area, jc121.ZoneDetailId, "落在所选地区");
        }

        // ==================== ⑨b JC121：结附形态的**角色资格**（2026-11-27 反馈核查） ====================

        /// <summary>打一张真实 JC121 并让它经**进场触发**结附到 <paramref name="host"/> 上（生产路径）。</summary>
        private static CardInstance PlayAndAttachJC121(GameInitializer game, string area, CardInstance host)
        {
            game.TurnManager.PriorityPlayerId = 1;
            GiveAssets(game, 1, 6);
            AdvanceToMyActionStep(game);
            var jc121 = game.CardManager.CreateCardInstance(Load("JC121_kongmingyushou"), 1);
            game.ZoneManager.MoveToHand(jc121, 1);
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, jc121.UID, area, null),
                $"JC121 应能打出到地区：阶段={game.TurnManager.CurrentPhase}");
            Drain(game);
            Assert.AreEqual(CardZone.AttachedZone, jc121.CurrentZone, "前置：已结附到宿主身上");
            Assert.IsTrue(ReferenceEquals(host, jc121.AttachedTo), "前置：宿主＝本地区的本方角色");
            return jc121;
        }

        /// <summary>
        /// 【JC121·2026-11-27 反馈核查①】结附形态必须**仍是独立的角色**：目标大类映射、群体候选、
        /// 以及选窗分流三处都要认它。
        ///
        /// 断点：`CardManager.MapInstanceToTargetKind` 的互斥映射（`IsAttached` → 附属）把
        /// 「角色／附属」双类别卡一律看成附属 ⇒ 一切「目标角色」候选/复检漏掉它（用户报障）。
        /// 修法：卡面声明 `CharacterWhileAttached` + `IsAttachedCharacterQualified` 共享判定（宿主必须是角色）。
        ///
        /// 判别力：删掉映射里的那一支 ⇒ 本用例前两段红；把 `IsAttachedCharacterQualified` 放宽成"任意附属"⇒
        /// 末段（普通附属仍是附属）红。
        /// </summary>
        [Scenario("SCN-JC121-ATTACHED-AS-CHARACTER-CANDIDATE")]
        public void TestJC121_结附时作为独立角色候选并由CAT2选中()
        {
            var game = NewGame();
            string area = FirstArea(game);
            var host = OnField(game, Probe("jc121_host"), 1, area);
            var jc121 = PlayAndAttachJC121(game, area, host);

            // ① 大类映射：结附后仍按**角色**参与目标资格（宿主不受影响）
            Assert.AreEqual(TargetKind.Character, CardManager.MapInstanceToTargetKind(jc121),
                "★结附形态的空鸣御守仍是『角色』（不是附属）");
            Assert.AreEqual(TargetKind.Character, CardManager.MapInstanceToTargetKind(host), "宿主仍是角色");

            // ② 群体候选：真实卡 JC047「对选定地区上所有角色各 1 点伤害」的候选池必须扫到它
            //   （群体消灭与群体伤害共用同一候选池 `MassTargetPool.Collect`，差别只在动作动词）
            var jc047 = JzWmFixture.Load("JC", "JC047_liehuozhongwei");
            var massEffect = FindEffect(jc047, "JC047_1_DamageAllInChosenArea");
            Assert.IsNotNull(massEffect, "JC047 的群体效果应存在");
            var mass = MassTargetPool.Collect(massEffect, host, area, game.ZoneManager, game.CardManager,
                game.PlayerManager, -1, game.AreaManager);
            Assert.IsTrue(mass.Contains(jc121), "★『所有角色』的群体候选必须含结附本体的空鸣御守");
            Assert.IsTrue(mass.Contains(host), "对照组：宿主仍在候选里");

            // ③ 选窗分流：结附形态是「结附于卡的附属」＝cat-2（场上点不到）⇒ 整单必须开卡面网格窗
            Assert.IsFalse(Script.UI.CardPickChannel.IsCat1(jc121, 1), "结附形态在场上没有可点 UI（cat-2）");
            Assert.AreEqual(Script.UI.PickPresentation.CardGridWindow,
                Script.UI.CardPickChannel.Decide(mass, 1, multiSelect: false),
                "★含折叠形态候选 ⇒ CAT2 卡面网格窗（否则玩家点不到那张卡）");

            // ④ 对照：**未结附**的 JC121 在争夺区 ⇒ cat-1（场上高亮点选）
            //   两张同名会触发"独有"规则牺牲，故另开一局做这条对照。
            var game2 = NewGame();
            string area2 = FirstArea(game2);
            var loose = OnField(game2, Load("JC121_kongmingyushou"), 1, area2);
            Assert.AreEqual(TargetKind.Character, CardManager.MapInstanceToTargetKind(loose), "未结附时同样是角色");
            Assert.IsTrue(Script.UI.CardPickChannel.IsCat1(loose, 1), "对照：未结附 ⇒ cat-1 可点");
            Assert.AreEqual(Script.UI.PickPresentation.FieldSingle,
                Script.UI.CardPickChannel.Decide(new List<CardInstance> { loose }, 1, multiSelect: false),
                "对照：只有可点角色 ⇒ CAT1");

            // ⑤ 对照：**普通附属**结附在角色上仍是附属（不被本声明带成角色）
            var plain = game.CardManager.CreateCardInstance(
                Probe("plain_attach", defense: -1, category: CardCategory.Attachment), 1);
            game.ZoneManager.AttachAndRegister(plain, host);
            Assert.AreEqual(TargetKind.Attachment, CardManager.MapInstanceToTargetKind(plain),
                "★对照：普通附属卡的互斥映射逐字不变");
            Assert.IsFalse(CardManager.IsAttachedCharacterQualified(plain), "普通附属不具角色资格");
        }

        /// <summary>
        /// 【JC121·2026-11-27 反馈核查②】「消灭**角色**」的权威判定必须认结附本体；点名消灭它之后
        /// **宿主保留**（消灭的是空鸣御守自己，不是它结附的角色）。
        ///
        /// 判别力：`IsAttachedCharacterQualified` 的"宿主必须是角色"或"类别含角色"任一条写错 ⇒ 第二段红。
        /// </summary>
        [Scenario("SCN-JC121-DESTROY-ROLE-HITS-BODY")]
        public void TestJC121_仅角色消灭能命中结附本体()
        {
            var game = NewGame();
            string area = FirstArea(game);
            var host = OnField(game, Probe("jc121_host2"), 1, area);
            var jc121 = PlayAndAttachJC121(game, area, host);

            var ctx = Script.Manager.TargetEvaluationContext.Selection(host, game.PlayerManager, 1);
            Assert.IsTrue(Script.Manager.TargetValidity.Evaluate(
                    new TargetSpec { Kind = TargetKind.Character }, jc121, ctx).valid,
                "★『消灭目标角色』的权威判定认结附本体");
            // 同时它**物理上仍是附属**（两条资格并存，本轮只补角色资格、不动附属那一路）：
            // 「消灭目标附属」照样能点名它，这正是这张双类别卡的本意。
            Assert.IsTrue(Script.Manager.TargetValidity.Evaluate(
                    new TargetSpec { Kind = TargetKind.Attachment }, jc121, ctx).valid,
                "它同时仍是合法的『附属』目标（双类别卡的两条资格并存）");

            // 对照：普通附属仍是『附属』目标、且不是『角色』
            var plain = game.CardManager.CreateCardInstance(
                Probe("plain_attach2", defense: -1, category: CardCategory.Attachment), 1);
            game.ZoneManager.AttachAndRegister(plain, host);
            Assert.IsTrue(Script.Manager.TargetValidity.Evaluate(
                    new TargetSpec { Kind = TargetKind.Attachment }, plain, ctx).valid, "对照：普通附属可被『附属』目标命中");
            Assert.IsFalse(Script.Manager.TargetValidity.Evaluate(
                    new TargetSpec { Kind = TargetKind.Character }, plain, ctx).valid, "对照：普通附属不是角色");

            // 点名消灭 JC121（真实死亡入口）⇒ 它进墓地，宿主留在场上
            Assert.IsTrue(game.CardManager.ResolveDeath(jc121, CardManager.DeathCause.Destroy), "消灭落地");
            Assert.AreEqual(CardZone.Graveyard, jc121.CurrentZone, "★空鸣御守进墓地");
            Assert.AreEqual(CardZone.AreaZone, host.CurrentZone, "★宿主保留（消灭的不是它）");
            Assert.IsFalse(host.IsDying, "宿主没有进入死亡");
        }

        /// <summary>
        /// 【JC121·2026-11-27 反馈核查③】「牺牲一个角色」的两条生产链——**代价候选**与
        /// **效果内选择牺牲**——都要能选到结附本体。
        ///
        /// 用两张真实卡验收：JC096 阿格里帕之拳（`SacrificeCost` 无条件角色）覆盖**代价**链；
        /// JZ034 猪猡以自帕帕洛特（进场触发 `SacrificeChoice{"另一个角色"}`）覆盖**效果内牺牲**链。
        ///
        /// 判别力：`IsLegalSacrifice` 的区位放行、`CollectSacrificeChoiceCandidates` 的角色分支、
        /// 以及 `GetSacrificeCandidates` 的附属区并入，任一写错都会在这里红。
        /// </summary>
        [Scenario("SCN-JC121-SACRIFICE-ATTACHED-BODY")]
        public void TestJC121_牺牲角色的代价和结算均可选结附本体()
        {
            var game = NewGame();
            string area = FirstArea(game);
            var host = OnField(game, Probe("jc121_host3"), 1, area);
            var jc121 = PlayAndAttachJC121(game, area, host);

            // ① 代价候选（真实卡 JC096 的 SacrificeCostSpec：「牺牲一个角色」，无子类别限制）
            var jc096 = JzWmFixture.Load("JC", "JC096_agelipazhiquan");
            EffectData costEffect = null;
            foreach (var e in jc096.EffectDataList)
                if (e?.SacrificeCost != null) { costEffect = e; break; }
            Assert.IsNotNull(costEffect, "JC096 应有『牺牲一个角色』的代价声明");
            var costCands = EffectEngine.Instance.GetSacrificeCandidates(host, costEffect.SacrificeCost);
            Assert.IsTrue(costCands.Contains(jc121), "★『牺牲一个角色』的代价候选含结附本体");
            Assert.IsTrue(EffectEngine.Instance.IsLegalSacrifice(host, costEffect.SacrificeCost, jc121),
                "★权威复检与候选同源（能选就能付）");
            // 对照：普通附属（非角色资格）仍然不能当"角色"牺牲
            var plain = game.CardManager.CreateCardInstance(
                Probe("plain_attach3", defense: -1, category: CardCategory.Attachment), 1);
            game.ZoneManager.AttachAndRegister(plain, host);
            Assert.IsFalse(EffectEngine.Instance.IsLegalSacrifice(host, costEffect.SacrificeCost, plain),
                "对照组：普通附属仍不能作为『牺牲一个角色』的代价");

            // ② 效果内选择牺牲（真实卡 JZ034 进场触发：牺牲另一个本地区的角色）
            var gw = TestGateway.InstallAny(game, new AutoAnswerGateway { PreferUid = jc121.UID });
            game.TurnManager.PriorityPlayerId = 1;
            GiveAssets(game, 1, 8, CardColor.Red);   // JZ034 需要【红色】忠诚 3
            AdvanceToMyActionStep(game);
            var priest = game.CardManager.CreateCardInstance(
                JzWmFixture.Load("JZ", "JZ034_zhujiyizipapaluote"), 1);
            game.ZoneManager.MoveToHand(priest, 1);
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, priest.UID, area, null),
                "JZ034 应能打出（作为角色进场）");

            // 打出后要先让过结算（触发在结算期才开牺牲窗），再回看下发的候选
            Drain(game);

            Script.Net.ChoiceRequest sacReq = null;
            foreach (var r in gw.Requests)
                if (r != null && r.RequestKind == Script.Net.ChoiceRequest.Kind.SelectTarget
                    && r.OptionUids != null && r.OptionUids.Contains(jc121.UID)) sacReq = r;
            Assert.IsNotNull(sacReq, "★『牺牲另一个本地区的角色』的选窗必须把结附本体列为候选");
            Assert.IsTrue(sacReq.OptionUids.Contains(host.UID), "对照组：宿主同样在候选里");
            Assert.IsFalse(sacReq.OptionUids.Contains(priest.UID), "「另一个」⇒ 不含 JZ034 自己");

            Assert.AreEqual(CardZone.Graveyard, jc121.CurrentZone, "★按回包牺牲的是空鸣御守本体");
            Assert.AreEqual(CardZone.AreaZone, host.CurrentZone, "★宿主保留");
        }
        // ==================== ⑨c JC121·2026-11-28 双资格两侧入口与群体消灭 ====================

        /// <summary>
        /// 【JC121·2026-11-28】**角色／附属两条请求入口都必须能选中结附本体**。
        ///
        /// 断点：`CardManager.AcceptsTargetKind` 的双资格放宽只覆盖"结附于地区"（JZ072/073），
        /// 漏了"结附于角色但保留角色资格"（`CharacterWhileAttached`）⇒ 纯附属入口（如 JZ036 血祭）
        /// 的候选池里没有它，`TargetValidity` 复检也判死。
        ///
        /// 判别力：把 `IsAttachedCharacterQualified` 从 `AcceptsTargetKind` 的 OR 里删掉 ⇒ 第二段红；
        /// 把 `CharacterWhileAttached` 判据放宽成"任意附属"⇒ 末段对照组红。
        /// </summary>
        [Scenario("SCN-JC121-DUAL-QUALIFICATION-BOTH-ENTRIES")]
        public void TestJC121_结附于角色时两类请求均可选中其本体()
        {
            var game = NewGame(2);
            string area = FirstArea(game);
            var host = OnField(game, Probe("jc121_host4"), 1, area);
            var jc121 = PlayAndAttachJC121(game, area, host);

            var charSpec = new TargetSpec { Kind = TargetKind.Character };
            var attSpec = new TargetSpec { Kind = TargetKind.Attachment };

            // ① 纯「角色」入口：完整候选（争夺区 + 附属区里保留角色资格的卡）
            var charCands = TargetZonePool.CollectUnified(charSpec, 1, game.CardManager,
                game.ZoneManager, game.PlayerManager, area, source: null);
            Assert.IsTrue(charCands.Contains(jc121), "★纯角色入口的权威候选必须含结附本体");
            Assert.IsTrue(charCands.Contains(host), "对照：宿主也在角色候选里");

            // ② 纯「附属」入口：附属区候选必须含它（它物理上就住在附属区）
            var attCands = TargetZonePool.Collect(attSpec, 1, game.ZoneManager, game.PlayerManager, area);
            Assert.IsTrue(attCands.Contains(jc121), "★纯附属入口的权威候选同样含本体（两条资格并存）");
            Assert.IsFalse(attCands.Contains(host), "对照：宿主不是附属");
            Assert.IsTrue(CardManager.AcceptsTargetKind(jc121, TargetKind.Attachment),
                "★大类资格：结附本体同时具备「附属」资格（旧实现只放宽了结附于地区的双类别卡）");

            // ②b 打出入口：真实卡 JZ036 血祭的 `TargetRules` 同时含 角色/附属/地区 ⇒ 必须能选中结附本体
            var jz036 = JzWmFixture.Load("JZ", "JZ036_xueji");
            var dragging = game.CardManager.CreateCardInstance(jz036, 1);
            game.ZoneManager.MoveToHand(dragging, 1);
            Assert.IsTrue(game.CardManager.IsLegalPlayTarget(dragging, jc121),
                "★「目标角色或附属」的实卡打出时，结附本体必须可作为附属目标被选中");
            Assert.IsTrue(game.CardManager.IsLegalPlayTarget(dragging, host), "对照：宿主按「角色」同样可选中");

            // ③ 权威复检：两类声明都认本体；**目标身份仍是本体**，不会被替换成宿主
            var ctx = TargetEvaluationContext.Selection(host, game.PlayerManager, 1);
            Assert.IsTrue(TargetValidity.Evaluate(charSpec, jc121, ctx).valid, "『消灭目标角色』认本体");
            Assert.IsTrue(TargetValidity.Evaluate(attSpec, jc121, ctx).valid, "『消灭目标附属』同样认本体");
            Assert.IsFalse(TargetValidity.Evaluate(attSpec, host, ctx).valid, "★宿主不能顶替成本次附属目标");
            Assert.IsTrue(ReferenceEquals(host, jc121.AttachedTo), "结附关系未被改写（目标始终是本体）");

            // ④ 呈现分流：结附于卡的附属场上点不到 ⇒ 整单 CAT2
            Assert.AreEqual(Script.UI.PickPresentation.CardGridWindow,
                Script.UI.CardPickChannel.Decide(attCands, 1, multiSelect: false),
                "★含结附本体 ⇒ CAT2 卡面网格窗");

            // ⑤ 对照组：普通附属仍只是附属；结附于地区的双类别卡仍是两条资格
            var plain = game.CardManager.CreateCardInstance(
                Probe("jc121_plain_att", defense: -1, category: CardCategory.Attachment), 1);
            game.ZoneManager.AttachAndRegister(plain, host);
            Assert.IsTrue(Script.UI.CardPickChannel.IsCat1(plain, 1) == false, "普通附属结附于卡 ⇒ cat-2");
            Assert.IsTrue(TargetZonePool.Collect(attSpec, 1, game.ZoneManager, game.PlayerManager, area).Contains(plain),
                "对照：普通附属在附属候选里");
            Assert.IsFalse(TargetZonePool.CollectUnified(charSpec, 1, game.CardManager,
                    game.ZoneManager, game.PlayerManager, area, source: null).Contains(plain),
                "对照：普通附属不具角色资格（不能因本次放宽被带成角色）");
            Assert.IsFalse(CardManager.IsAttachedCharacterQualified(plain), "普通附属没有角色资格");
        }

        /// <summary>
        /// 【JC121·2026-11-28】**两个直接群体消灭动词的角色筛选都要包含结附本体**。
        ///
        /// 断点：`DestroyAll` / `DestroyAllWithCostAtMost` 的角色筛选是
        /// 「在争夺区 且 类别含角色」⇒ 住在附属区的结附本体永远不在集合里。
        ///
        /// 判别力：恢复旧筛选 ⇒ 第一、二段红（本体不死）；把集合去重去掉 ⇒ 第三段计数变 2（红）。
        /// </summary>
        [Scenario("SCN-JC121-MASS-DESTROY-INCLUDES-BODY")]
        public void TestJC121_两种群体消灭的角色筛选都包含结附本体()
        {
            // ① 按费用群体消灭：宿主费用 9 被上限 5 排除，只剩本体（费用 3）
            {
                var game = NewGame(1);
                string area = FirstArea(game);
                var host = OnField(game, Probe("jc121_host5", cost: 9), 1, area);
                var jc121 = PlayAndAttachJC121(game, area, host);

                var eff = new EffectData
                {
                    EffectId = "probe_DestroyAllWithCostAtMost",
                    Actions = new Array<EffectAction>
                    {
                        new EffectAction
                        {
                            Verb = ActionVerb.DestroyAllWithCostAtMost,
                            Args = new Array<string> { "5", "角色", "任意" },
                        },
                    },
                };
                using var deaths = CountDeaths(game, out var byUid);
                EffectEngine.Instance.ResolveEffect(eff, host, null, area);

                Assert.AreEqual(CardZone.Graveyard, jc121.CurrentZone,
                    "★『消灭费用≤5的所有角色』必须消灭结附本体");
                Assert.AreEqual(CardZone.AreaZone, host.CurrentZone, "★宿主费用超上限 ⇒ 不在集合里（本体是被动作直接消灭的）");
                Assert.AreEqual(1, byUid.GetValueOrDefault(jc121.UID, 0),
                    "★本体有且只有一次实际死亡事件（成功计数按死亡结果，不按尝试次数）");
                Assert.AreEqual(0, byUid.GetValueOrDefault(host.UID, 0), "宿主没有死亡事件");
                Assert.IsTrue(jc121.DiedTurn >= 0, "本体确实产生了死亡事件（不是仅改区域）");
            }

            // ② 无条件群体消灭：用控制者反例把宿主排除（宿主被夺控给对手，结附本体仍属本方）
            {
                var game = NewGame(1);
                string area = FirstArea(game);
                var host = OnField(game, Probe("jc121_host6"), 1, area);
                var jc121 = PlayAndAttachJC121(game, area, host);
                var src = OnField(game, Probe("jc121_src"), 1, area);
                game.ZoneManager.ChangeController(host, 2);
                Assert.AreEqual(2, host.ControllerId, "前置：宿主已被对手夺控");
                Assert.AreEqual(1, jc121.ControllerId, "前置：结附本体仍由本方控制");

                var eff = new EffectData
                {
                    EffectId = "probe_DestroyAll",
                    Actions = new Array<EffectAction>
                    {
                        new EffectAction
                        {
                            Verb = ActionVerb.DestroyAll,
                            Args = new Array<string> { "角色", "本方" },
                        },
                    },
                };
                using var deaths = CountDeaths(game, out var byUid);
                EffectEngine.Instance.ResolveEffect(eff, src, null, area);

                Assert.AreEqual(CardZone.Graveyard, jc121.CurrentZone,
                    "★『消灭所有本方角色』必须命中结附本体");
                Assert.AreEqual(CardZone.AreaZone, host.CurrentZone,
                    "★宿主属对手 ⇒ 不在集合里（排除『宿主先离场、本体随之进墓地』的解释）");
                Assert.AreEqual(1, byUid.GetValueOrDefault(jc121.UID, 0), "恰好一次死亡事件（未重复计数）");
                Assert.AreEqual(0, byUid.GetValueOrDefault(host.UID, 0), "宿主没有死亡事件");
            }

            // ③ 类别同时允许「角色和附属」⇒ 同一实例只执行一次
            {
                var game = NewGame(1);
                string area = FirstArea(game);
                var host = OnField(game, Probe("jc121_host7", cost: 9), 1, area);
                var jc121 = PlayAndAttachJC121(game, area, host);

                var eff = new EffectData
                {
                    EffectId = "probe_DestroyAllBothKinds",
                    Actions = new Array<EffectAction>
                    {
                        new EffectAction
                        {
                            Verb = ActionVerb.DestroyAllWithCostAtMost,
                            Args = new Array<string> { "5", "角色和附属", "任意" },
                        },
                    },
                };
                using var deaths = CountDeaths(game, out var byUid);
                EffectEngine.Instance.ResolveEffect(eff, host, null, area);

                Assert.AreEqual(CardZone.Graveyard, jc121.CurrentZone, "本体被消灭");
                Assert.AreEqual(1, byUid.GetValueOrDefault(jc121.UID, 0),
                    "★同一实例同时命中两类也只尝试一次（按 UID 去重，只有一次死亡事件）");
            }
        }

        /// <summary>
        /// 【JC121·2026-11-28】**牺牲两条生产链的窗口分流**：结附本体在候选里 ⇒ CAT2；
        /// 纯场上候选 ⇒ CAT1。两条链都点名本体，宿主保留。
        ///
        /// 判别力：把 `GetSacrificeCandidates` 的附属区并入删掉 ⇒ 第一段候选为空、决策退化成
        /// `FieldSingle`（红）；把 `IsAttachedCharacterQualified` 的宿主条件写错 ⇒ 第三段红。
        /// </summary>
        [Scenario("SCN-JC121-SACRIFICE-WINDOW-SPLIT")]
        public void TestJC121_角色牺牲两条路径均选本体且窗口分流正确()
        {
            // ① 代价链（真实卡 JC096「牺牲一个角色」）：候选含本体，整单 CAT2
            var game = NewGame(2);
            string area = FirstArea(game);
            var host = OnField(game, Probe("jc121_host8"), 1, area);
            var jc121 = PlayAndAttachJC121(game, area, host);

            var jc096 = Load("JC096_agelipazhiquan");
            EffectData costEffect = null;
            foreach (var e in jc096.EffectDataList)
                if (e?.SacrificeCost != null) { costEffect = e; break; }
            Assert.IsNotNull(costEffect, "JC096 应有『牺牲一个角色』的代价声明");

            var costCands = EffectEngine.Instance.GetSacrificeCandidates(host, costEffect.SacrificeCost);
            Assert.IsTrue(costCands.Contains(jc121), "★『牺牲一个角色』的代价候选含结附本体");
            Assert.AreEqual(Script.UI.PickPresentation.CardGridWindow,
                Script.UI.CardPickChannel.Decide(costCands, 1, multiSelect: false),
                "★候选含折叠形态 ⇒ CAT2（否则玩家在场上点不到那张卡）");

            // 权威复检 + 真实牺牲：死的是本体，宿主保留
            Assert.IsTrue(EffectEngine.Instance.IsLegalSacrifice(host, costEffect.SacrificeCost, jc121),
                "能选就能付（候选与复检同源）");
            Assert.IsTrue(game.CardManager.ResolveDeath(jc121, CardManager.DeathCause.Sacrifice), "牺牲落地");
            Assert.AreEqual(CardZone.Graveyard, jc121.CurrentZone, "★代价牺牲的是本体");
            Assert.AreEqual(CardZone.AreaZone, host.CurrentZone, "★宿主保留");

            // ② 对照：纯场上候选 ⇒ CAT1（同一份候选枚举与决策器）
            var game2 = NewGame(1);
            string area2 = FirstArea(game2);
            var host2 = OnField(game2, Probe("jc121_host9"), 1, area2);
            OnField(game2, Probe("jc121_ally"), 1, area2);
            var fieldCands = EffectEngine.Instance.GetSacrificeCandidates(host2, costEffect.SacrificeCost);
            Assert.IsTrue(fieldCands.Count >= 2, "前置：场上有多个本方角色候选");
            foreach (var c in fieldCands)
                Assert.IsTrue(Script.UI.CardPickChannel.IsCat1(c, 1), "纯争夺区候选全部可点");
            Assert.AreEqual(Script.UI.PickPresentation.FieldSingle,
                Script.UI.CardPickChannel.Decide(fieldCands, 1, multiSelect: false),
                "★全部可点 ⇒ CAT1（场上高亮点选），不是卡面网格");
        }


        /// <summary>统计某局"实际发生的死亡事件"（按 UID 计数）。`using` 结束即退订，不污染其它用例。</summary>
        private sealed class DeathTally : System.IDisposable
        {
            private readonly CardManager _cm;
            public readonly System.Collections.Generic.Dictionary<string, int> ByUid
                = new System.Collections.Generic.Dictionary<string, int>();

            public DeathTally(CardManager cm)
            {
                _cm = cm;
                if (_cm != null) _cm.OnCardDied += OnDied;
            }

            private void OnDied(CardInstance card)
            {
                if (card == null) return;
                ByUid[card.UID] = ByUid.TryGetValue(card.UID, out var n) ? n + 1 : 1;
            }

            public void Dispose()
            {
                if (_cm != null) _cm.OnCardDied -= OnDied;
            }
        }

        private static DeathTally CountDeaths(GameInitializer game, out System.Collections.Generic.Dictionary<string, int> byUid)
        {
            var tally = new DeathTally(game.CardManager);
            byUid = tally.ByUid;
            return tally;
        }

        // ==================== ⑩ JC079/JC120：赢取地区触发 ＋ 版本号校验 ====================

        /// <summary>
        /// 【用户口径·⑩】JC079/JC120 必须是**赢取地区触发**（`OnAreaWon`），且：
        ///  · 结算前校验**来源卡版本号**（`RequireSourceVersionUnchanged`）——入栈后本卡状态变化即不结算；
        ///  · **不再保留"兜底进入计分区/资产区"的去处替代（K3 / `WinAreaDestination`）**：
        ///    触发在"赢取地区"条目入栈**之前**就结算完（见 `TestB4_10B` 的时序用例），卡还在场上，
        ///    `MoveToZone{自身}` 能真正落地，无需任何兜底通道。
        /// </summary>
        public void TestB4_10A_JC079与JC120是赢取地区触发且带版本校验()
        {
            // 【2026-10-21 用户口径（最终）】两张卡的效果**按触发制作**（`OnAreaWon`：赢取本地区时机进触发窗/入堆叠，
            // 结算时落地到计分区/资产区，且结算前校验来源卡版本号）；用户裁定"兜底进入分数区的流程，删掉"⇒
            // `WinAreaDestination` 已从两张卡与引擎中整体移除（下面用反射锁死，防止回潮）。
            Assert.IsNull(typeof(EffectData).GetProperty("WinAreaDestination"),
                "『兜底去处替代』字段必须已删除（用户口径：删掉兜底进入分数区的流程）");
            Assert.IsNull(typeof(EffectEngine).GetMethod("ResolveWinAreaDestination"),
                "『兜底去处替代』查询入口必须已删除");
            foreach (var id in new[] { "JC079_shengying", "JC120_zhuangyanshengxiang" })
            {
                var tmpl = Load(id);
                Assert.IsNotNull(tmpl, $"{id} 应可加载");
                EffectData win = null;
                foreach (var e in tmpl.EffectDataList)
                    if (e != null && e.Timing == EffectTiming.OnAreaWon) { win = e; break; }
                Assert.IsNotNull(win, $"{id} 必须有『赢取地区触发』（Timing=OnAreaWon）");
                Assert.IsTrue(win.RequireSourceVersionUnchanged, $"{id} 必须校验来源卡版本号");
                Assert.AreEqual("WinnerIsSelfInSameArea", win.Condition?.Predicate, $"{id} 条件＝本方赢取本卡所在地区");
                Assert.IsTrue(win.Actions != null && win.Actions.Count > 0 && win.Actions[0].Verb == ActionVerb.MoveToZone,
                    $"{id} 触发必须有落地动作（MoveToZone）");
            }
        }
        // ==================== ⑪ JC119：自己手牌选择（联机客户端窗口接线） ====================

        /// <summary>
        /// 【用户口径·⑪】JC119 现身触发"将你的一张手牌背面朝上封印在守秘人上"：引擎侧早已走
        /// `ChoiceRequest.Kind.SelectHandCard`，但**联机客户端没有对应窗口** ⇒ 玩家无从选择。
        /// 修法：客户端补 `Kind.SelectHandCard` 分支 + `OpenOnlineSelectHandCardWindow`
        /// （候选＝本机自己手牌＝全 cat-1 ⇒ 手牌高亮 + 提示窗确认，符合最新选卡规范）。
        /// </summary>
        public void TestB4_11A_JC119自己手牌选择_客户端接线()
        {
            string src = ReadSourceText("Script/UI/ArenaOl.cs");
            Assert.IsNotNull(src, "ArenaOl.cs 应可读（请在项目目录内运行）");
            Assert.IsTrue(src.Contains("case Script.Net.ChoiceRequest.Kind.SelectHandCard:"),
                "客户端必须分发 Kind.SelectHandCard（否则选择手牌请求无人响应）");
            Assert.IsTrue(src.Contains("private bool OpenOnlineSelectHandCardWindow(Script.Net.ChoiceRequest req)"),
                "必须有『选择自己手牌』窗口实现");
            // 【2026-10-29·收敛执行器】从 `Classify(cards, chooserId)` 换成 `Decide(..., multiSelect: true)`：
            // 自己手牌＝全 cat-1 **且多选** ⇒ `FieldMultiConfirm`（手牌高亮 + 提示窗确认），
            // 而不是二元判定里的 `FieldClick`（那个值分不出"点一张即提交"与"多选后确认"）。
            Assert.IsTrue(src.Contains("CardPickChannel.Decide(cards, chooserId, multiSelect: true)"),
                "分类必须走统一判定 `Decide`（自己手牌＝全 cat-1 + 多选 ⇒ 手牌高亮 + 提示窗）");
        }

        private static string ReadSourceText(string rel)
        {
            foreach (var basePath in new[] { "res://", "res://../" })
            {
                var f = Godot.FileAccess.Open(basePath + rel, Godot.FileAccess.ModeFlags.Read);
                if (f != null) { var t = f.GetAsText(); f.Close(); return t; }
            }
            return null;
        }
        // ==================== ⑫ JC034：战斗对抗"分配伤害后"的**持续能力直接结算** ====================

        /// <summary>
        /// 【2026-10-30 用户口径·改造】JC034「持续：当你赢得一次战斗对抗时…你可以令目标对手弃一张手牌」：
        ///  · **是持续能力，不是触发** ⇒ `Timing = ContinuousDirect` + `DirectKind = CombatWon`，
        ///    不入堆叠、不进触发排序窗、不可被响应；
        ///  · 消费点＝`CombatManager` 在**战斗对抗伤害分配落地之后**、广播 `OnCombatWon` **之前**，
        ///    `await` 到"是否发动 + 弃牌落地"全部完成（用户原文："会阻塞进程，选择是否弃牌并且
        ///    结算完弃牌后才会继续后续进程"）；
        ///  · `Forced = false` ⇒ 先问控制者"是否发动"（`DirectAskPrompt` 必填）；
        ///  · 目标＝**敌方玩家**（Enemy），弃牌由该对手**自选**（`Discard{"1","目标玩家","自选"}`）。
        /// </summary>
        public void TestB4_12A_JC034战斗胜利弃牌_持续能力直接结算()
        {
            var tmpl = Load("JC034_xinshouzhidao");
            Assert.IsNotNull(tmpl, "JC034 应可加载");
            EffectData e = null;
            foreach (var x in tmpl.EffectDataList)
                if (x != null && x.EffectId == "JC034_C_CombatWonDiscardIfAllyVampire") { e = x; break; }
            Assert.IsNotNull(e, "JC034 必须有『赢得战斗对抗 → 对手弃牌』效果");
            Assert.AreEqual(EffectTiming.ContinuousDirect, e.Timing,
                "『持续』能力 ⇒ 直接结算时机（不是 OnCombatWon 触发）");
            Assert.AreEqual(ContinuousDirectKind.CombatWon, e.DirectKind, "绑定『战斗对抗获胜』消费点");
            Assert.IsFalse(e.Forced, "『你可以』⇒ 非强制（先问控制者是否发动）");
            Assert.IsFalse(string.IsNullOrWhiteSpace(e.DirectAskPrompt), "『是否发动』文案必须给出");
            Assert.AreEqual(TargetKind.Player, e.Target?.Kind, "目标＝玩家");
            Assert.IsTrue(e.Target?.Restrictions != null && e.Target.Restrictions.Contains(TargetRestriction.Enemy),
                "目标＝敌方玩家");
            Assert.AreEqual(ZoneScope.AttachTarget, e.Scope, "结附在秘社上时生效（持续可用）");
            Assert.IsTrue(e.Actions != null && e.Actions.Count > 0 && e.Actions[0].Verb == ActionVerb.Discard,
                "动作＝弃牌");
            Assert.AreEqual("自选", e.Actions[0].Args[2], "弃哪张由该对手自选");
            Assert.AreEqual("目标玩家", e.Actions[0].Args[1], "弃牌者是目标对手（不是发动方）");
        }
        // ==================== ⑤ JC108：双击激活 + 选择目标（含自身） ====================

        /// <summary>
        /// 【用户口径·⑤】JC108 改为**双击激活 → 选择目标**（不再走"拖到目标上"的手势，否则
        /// 落点＝自身会被判取消）：数据侧声明"双击激活" ⇒ `CanDragActivate` 为假（左键不被拖拽吞掉，
        /// 双击能到达 UI），目标选择候选**含自身**。
        /// </summary>
        public void TestB4_5A_JC108双击激活_目标含自身()
        {
            var game = NewGame();
            string area = FirstArea(game);
            var jc108 = OnField(game, Load("JC108_qiaozhipazuozhimengren"), 1, area);

            var ability = ActivateEligibility.GetFirstActivateAbility(jc108);
            Assert.IsNotNull(ability, "JC108 应有激活能力");
            Assert.IsTrue(ability.ActivateByDoubleClick,
                "数据侧应声明『双击激活』（用户口径：改为双击激活效果选择目标）");
            Assert.IsFalse(ActivateEligibility.CanDragActivate(jc108, out _),
                "声明双击激活 ⇒ **不进拖拽**（否则左键被拖拽吞掉，双击根本到不了 UI）");
            Assert.IsTrue(ActivateEligibility.IsDoubleClickActivationSource(jc108),
                "争夺区正面角色是双击激活来源（双击链路可达）");
            Assert.IsTrue(ActivateEligibility.IsLegalActivateTarget(jc108, ability, jc108,
                game.CardManager, game.PlayerManager), "目标选择候选**含自身**");
            Assert.IsTrue(ActivateEligibility.HasLegalTarget(jc108, ability, game.CardManager, game.PlayerManager),
                "本地区只有本卡时仍有合法目标 ⇒ 双击后能开目标窗");
        }

        // ==================== ⑥ JC110：手牌双击发动"手牌行动" ====================

        /// <summary>
        /// 【用户口径·⑥】JC110"手牌行动4"必须能在**手牌中双击**发动：
        /// 来源判定（手牌 + `Scope=HandZone` 的激活能力）为真，且给出费用/目标满足时 `CanActivate` 成立
        /// （UI 侧"左键被拖拽吞掉"的接线由 ㉖ 承诺钉住）。
        /// </summary>
        public void TestB4_6A_JC110手牌双击激活_来源与门禁()
        {
            var game = NewGame();
            string area = FirstArea(game);
            game.TurnManager.SetTriggerView(new 直接入栈触发视图());
            game.TurnManager.PriorityPlayerId = 1;
            GiveAssets(game, 1, 6);

            var jc110 = game.CardManager.CreateCardInstance(Load("JC110_xianrendelvdi"), 1);
            game.ZoneManager.MoveToHand(jc110, 1);
            OnField(game, Probe("TS_b4_110_host", defense: 3), 2, area);   // 合法封印目标

            var ability = ActivateEligibility.GetFirstActivateAbility(jc110);
            Assert.IsNotNull(ability, "JC110 应有激活能力");
            Assert.AreEqual(ZoneScope.HandZone, ability.Scope, "『手牌行动』＝生效区为手牌");
            Assert.AreEqual(4, ability.Cost, "费用＝4");
            Assert.IsTrue(ActivateEligibility.IsDoubleClickActivationSource(jc110),
                "手牌中的『手牌行动』卡是双击激活来源（双击链路必须放行手牌来源）");

            AdvanceToMyActionStep(game);
            Assert.IsTrue(ActivateEligibility.CanActivate(jc110, game.TurnManager, game.PlayerManager, game.CardManager),
                $"手牌行动可发动：行动步骤 + 优先权 + 费用足 + 有合法目标（阶段={game.TurnManager.CurrentPhase}）");
        }

        // ==================== ⑦ JC111：防御 1 ====================

        /// <summary>
        /// 【用户口径·⑦】JC111 混沌蝴蝶是**防御 1** 的角色（不是"无防御卡"）：
        /// `.tres` 的 `Defense` 必须是 1（此前为 -1 哨兵＝无防御），且实例 `HasDefense` 为真（可被分配伤害/判死）。
        /// </summary>
        /// 【B-JC111-1】报障原话：「写成无防御卡了」——`Defense` 必须是 1（-1 是无防御哨兵）。
        public void TestB4_7A_JC111是防御1的角色()
        {
            var tmpl = Load("JC111_hundunhudie");
            Assert.IsNotNull(tmpl, "JC111 模板应可加载");
            Assert.AreEqual(1, tmpl.Defense, "JC111 的印刷防御＝1（不是 -1 无防御）");

            var game = NewGame();
            var inst = OnField(game, tmpl, 1, FirstArea(game));
            Assert.AreEqual(1, inst.CurrentDefense, "实例当前防御力＝1");
            Assert.IsTrue(inst.HasDefense, "有防御力 ⇒ 可被分配伤害（不再是无防御卡）");
        }
    }
}
