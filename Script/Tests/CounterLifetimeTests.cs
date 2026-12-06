using System.Collections.Generic;
using System.IO;
using Godot;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【指示物（标志）生命周期与命名·2026-11-22，2026-11-23 收紧】用户两条口径：
    ///
    ///  ① 「所有指示物从场上离开/翻面直接消失，不进入卡组也不进入墓地手牌等任何其他位置，
    ///     只能在场上存在。」→ 11-23 收紧为「**任何理由导致指示物版本号变化都直接消失**」。
    ///  ② 「放置指示物没有让角色真的增加属性」（JZ012 报障）
    ///
    /// 口径①的**唯一判据是 `VersionId`**（不是"移动过/翻过面"这种场景清单）：
    /// 实现收口在 `CardInstance.BumpVersion` → `ClearCountersOnVersionChange()`，
    /// 于是翻面 / 换地区 / 进出任何区域 / 离场 全部自动覆盖，新增路径不会再漏一个。
    ///
    /// 覆盖的静默失效：
    ///  · **翻面不清标志**（11-22 修）：`ResetToBaseState()`（离场路径）早就 `_counters.Clear()`，
    ///    但 `SetCovert` 什么都不清 ⇒ 暗藏者带着时间标志/锁定标志/创伤标志/图标标志翻来翻去
    ///    （实测翻面后 `IconMarkCount("时间标志")` 仍是 3）。
    ///  · **换地区不清标志**（11-23 修）：只在 `SetCovert` 里清 ⇒ "A 区→B 区"漏了，
    ///    卡带着标志换地方（`FireMoved` 明明已经 bump 了版本号）。
    ///  · **图标标志名写成卡面写法**：`［黑刀］`（带全角方括号）不是 `Counters` 的合法键
    ///    —— 图标标志的唯一折算入口 `CardInstance.IconMarkToAttribute` 只认 `黑刀/黑眼/黑星/白眼/白刀/白星`
    ///    ⇒ 标志在 UI 上看得见，但 `CurrentStrength`、`IconCountRule.CountOnCard`、`HasIcon` 全都读不到
    ///    （JZ012 实测：战力 0→0，而正确写法是 0→1）。
    ///
    /// 负例（反向验证）：
    ///  · 把 `ClearCountersOnVersionChange()` 里的 `_counters.Clear()` 删掉
    ///    ⇒ `TestCounter_翻面即消失` / `TestCounter_版本号变化即消失` 双红；
    ///  · 把清空从 `BumpVersion` 挪回只由 `SetCovert` 调用 ⇒ 只有 `TestCounter_版本号变化即消失`
    ///    的"换地区"那半截红（这就是 11-22 版本的漏洞形状）；
    ///  · 把 `WillBumpVersionOnMove` 改成恒 true（或把清空挂到 `FireMoved` 无条件执行）
    ///    ⇒ `TestCounter_版本号变化即消失` 的对照段红在"同区移动不应清标志"；
    ///  · 把 `JZ012_tiexinlvban_Effects.BlackBladeMarker` 改回 `"［黑刀］"`
    ///    ⇒ `TestCounter_图标标志名必须是不带括号的图标名` 与 `TestCounter_图标标志折进当前属性` 双红。
    /// </summary>
    public class CounterLifetimeTests : TestRunner
    {
        // ==================== 夹具 ====================

        private static GameInitializer NewGame()
        {
            var g = new GameInitializer { DebugSeed = 20261122 };
            g.InitializeAll(); g.StartMatch();
            g.PlayerActionService.SetupInitialAreas(2);
            g.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            g.TurnManager.PriorityPlayerId = 1;
            return g;
        }

        private static string FirstArea(GameInitializer g) => g.AreaManager.GetOrderedAreaUids()[0];

        private static PlayerCardData Probe(string uid)
        {
            var t = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = 0,
                CategoryFlag = CardCategory.Character, Strength = 0, Defense = 5,
            };
            t._effectsInjected = true;
            return t;
        }

        private static CardInstance OnField(GameInitializer g, PlayerCardData t, int pid, string area)
        {
            var c = g.CardManager.CreateCardInstance(t, pid);
            g.ZoneManager.MoveToArea(c, area, pid);
            return c;
        }

        // ==================== ① 翻面即消失 ====================

        /// <summary>
        /// 用户口径：「所有指示物……**翻面**直接消失，……只能在场上存在」。
        ///
        /// 三个判别面：
        ///  · 正→背：时间标志 / 图标标志全清，且图标标志的**数值贡献**同步消失（战力回到 0）；
        ///  · 背→正：**双向都清**（翻面就是换了另一面，旧面的标志不跟过去）；
        ///  · 伤害 `Damage` 不在 `Counters` 里 ⇒ 翻面**不**清伤害（它不是标志）。
        /// </summary>
        public void TestCounter_翻面即消失()
        {
            var game = NewGame();
            string area = FirstArea(game);
            var c = OnField(game, Probe("counter-flip"), 1, area);
            game.CardManager.AddCounter(c, "时间标志", 3);
            game.CardManager.AddCounter(c, "黑刀", 1);
            Assert.AreEqual(3, c.IconMarkCount("时间标志"), "前置：时间标志 3 个");
            Assert.AreEqual(1, c.CurrentStrength, "前置：［黑刀］标志提供 +1 战力");
            c.TakeDamage(1);
            Assert.AreEqual(1, c.Damage, "前置：伤害 1");

            c.SetCovert(true);
            Assert.AreEqual(0, c.IconMarkCount("时间标志"), "★翻面（正→背）⇒ 时间标志直接消失");
            Assert.AreEqual(0, c.IconMarkCount("黑刀"), "★翻面 ⇒ 图标标志消失");
            Assert.AreEqual(0, c.CurrentStrength, "★图标标志消失后战力同步回落（派生值不能留残账）");
            Assert.AreEqual(1, c.Damage, "伤害不是标志 ⇒ 翻面不清伤害");

            game.CardManager.AddCounter(c, "锁定标志", 2);
            Assert.AreEqual(2, c.IconMarkCount("锁定标志"), "前置：背面上放了 2 个锁定标志");
            c.SetCovert(false);
            Assert.AreEqual(0, c.IconMarkCount("锁定标志"), "★翻面（背→正）同样清空（方向不区分）");
        }

        // ==================== ② 离场即消失（既有行为，一并锁住） ====================

        /// <summary>
        /// 用户口径前半句「从场上离开直接消失，**不进入卡组也不进入墓地手牌**」。
        /// 实现出口＝`ResetToBaseState()` 的 `_counters.Clear()`；本用例锁住"回手之后是 0"，
        /// 防止将来有人把 `Counters` 做成"跟着卡走"的持久账。
        /// </summary>
        public void TestCounter_离场即消失()
        {
            var game = NewGame();
            string area = FirstArea(game);
            var c = OnField(game, Probe("counter-leave"), 1, area);
            game.CardManager.AddCounter(c, "时间标志", 2);
            game.ZoneManager.MoveToHand(c, 1);
            Assert.AreEqual(0, c.IconMarkCount("时间标志"), "★回手（离场）⇒ 标志不跟走");
            game.CardManager.AddCounter(c, "时间标志", 1);
            game.ZoneManager.MoveToGraveyard(c, 1);
            Assert.AreEqual(0, c.IconMarkCount("时间标志"), "★进墓地（离场）⇒ 标志不跟走");
        }

        // ==================== ②-b 版本号变化即消失（11-23 收紧的主判据） ====================

        /// <summary>
        /// 用户 11-23 口径：「**任何理由导致指示物版本号变化都直接消失**」。
        ///
        /// 这条把判据从"场景清单"（离场/翻面）换成了**状态量** `VersionId`：
        ///  · 版本号一变 ⇒ 标志清空。实现唯一出口 `BumpVersion → ClearCountersOnVersionChange()`。
        ///  · 版本号没变 ⇒ 标志**跟着卡走**。`WillBumpVersionOnMove` 对"争夺区→争夺区"（含**跨地区**机动
        ///    与夺控换边）刻意返回 false —— 那条路径不刷版本号是为了不让"以其为目标的效果"假丢失，
        ///    于是"场内搬家"按本口径不清标志。这正是"指示物跟随卡移动、只在真正换状态时消失"的语义。
        ///
        /// 为什么单独测"进封印区"：这是 11-22 那次**唯一没被覆盖**的场内路径——
        /// `MoveToSealedZone` 不走 `ResetToBaseState`，而当时只在 `SetCovert` 里清 ⇒
        /// 带标志的卡被封印后标志仍在。收口到 `BumpVersion` 之后它自动闭合（`FireMoved` 默认 bump），
        /// 本用例把这个"顺带修好"的边界固定下来。
        ///
        /// ⚠ 客户端那一半边界：投影恢复走 `CardInstance.SyncVersion`（直接赋值，**不过** `BumpVersion`）。
        /// 若换成 `BumpVersion`，联机下每次快照到达都会把服务端刚放的标志清掉（"联机看不见标志、单机正常"）。
        /// 本用例是单机，守不住那一面，由 `ClientServerParityTests` 的标志投影比对兜底。
        /// </summary>
        public void TestCounter_版本号变化即消失()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            Assert.IsTrue(areas.Count >= 2, $"前置：至少两个地区（实际 {areas.Count}）");
            string areaA = areas[0], areaB = areas[1];

            var c = OnField(game, Probe("counter-version"), 1, areaA);
            game.CardManager.AddCounter(c, "时间标志", 2);
            game.CardManager.AddCounter(c, "黑刀", 1);
            Assert.AreEqual(1, c.CurrentStrength, "前置：［黑刀］提供 +1 战力");

            // —— 对照（先做）：争夺区→争夺区跨地区移动，版本号不变 ⇒ 标志跟着卡走 ——
            int v0 = c.VersionId;
            game.ZoneManager.MoveToArea(c, areaB, 1);       // A 区 → B 区（两个都在争夺区）
            Assert.AreEqual(v0, c.VersionId,
                "前置：争夺区→争夺区移动（含跨地区）刻意不刷版本号（否则以其为目标的效果会假丢失）");
            Assert.AreEqual(2, c.IconMarkCount("时间标志"),
                "★版本号没变 ⇒ 标志保留：判据是**版本号**，不是『这回合搬过家』"
                + "（谁把清空改成『每次 FireMoved 就清』，这里立刻红）");
            Assert.AreEqual(1, c.CurrentStrength, "★［黑刀］的 +1 战力也仍在");

            // —— 主体：进封印区（`MoveToSealedZone` 不走 `ResetToBaseState`，11-22 版本的漏点） ——
            int v1 = c.VersionId;
            game.ZoneManager.MoveToSealedZone(c, areas[0], 1);
            Assert.IsTrue(c.VersionId > v1,
                $"前置：进封印区刷新版本号（{v1} → {c.VersionId}）");
            Assert.AreEqual(0, c.IconMarkCount("时间标志"),
                "★版本号变化（封印）⇒ 指示物直接消失（11-22 版本只清翻面/离场，这条会漏）");
            Assert.AreEqual(0, c.IconMarkCount("黑刀"), "★图标标志同样消失");
            Assert.AreEqual(0, c.CurrentStrength, "★派生属性同步回落（不能留残账）");
        }

        // ==================== ②-c 地区毁灭状态标志是唯一豁免 ====================

        /// <summary>
        /// 用户 2026-11-23 口径「任何理由导致版本号变化都直接消失」是**针对角色/附属身上的指示物**；
        /// `毁灭标志` 是"地区被毁灭"这个**规则状态**（存储选择恰好也是 `Counters`），
        /// 按 2026-11-08 口径「地区被赢取的时候会把毁灭标志**一起加入玩家计分区**，每个毁灭标志 -1 分」
        /// ⇒ 它必须随地区卡进得分区。若被 `BumpVersion` 清掉，赢取瞬间扣分凭空不发生。
        ///
        /// 实测来源：改完"版本号即清"后 `JzRemainderCardTests.TestJZ042…` 红在「期望 -2 实际 0」——
        /// `MoveToScore` 的顺序是"补写毁灭标志 → `FireMoved`（bump）"，补写刚上去就被清了。
        /// 本用例把这个豁免钉住，同时用反射比对卡侧字面量与 `AreaManager.DestroyMarkName` 一致。
        /// </summary>
        public void TestCounter_毁灭标志不随版本号消失()
        {
            Assert.AreEqual(AreaManager.DestroyMarkName, CardInstance.AreaDestroyStateCounter,
                "★两处字面量必须同一份（`AreaManager.DestroyMarkName` 是唯一真源）");

            var game = NewGame();
            string area = FirstArea(game);
            game.AreaManager.AddDestroyMark(area);
            Assert.AreEqual(1, game.AreaManager.GetDestroyMarkCount(area), "前置：毁灭标志已放上");

            var areaCard = game.AreaManager.GetAreaInstance(area);
            Assert.IsNotNull(areaCard, "前置：地区实例存在");
            int v0 = areaCard.VersionId;

            // 走真实赢取路径：内部会 ResetToBaseState → 补写标志 → FireMoved(bump)
            game.AreaManager.ResolveAreaWon(area, 1);

            Assert.IsTrue(areaCard.VersionId > v0,
                $"前置：进得分区刷新版本号（{v0} → {areaCard.VersionId}）");
            // ⚠ 不能用 `GetDestroyMarkCount(area)`：赢取后该地区已从注册表注销（步骤4 换新地区）⇒ 恒读 0。
            // 判据只能读**那张卡实例自己**（它此刻在计分区）。
            Assert.AreEqual(CardZone.ScoreZone, areaCard.CurrentZone, "前置：地区卡已进入计分区");
            Assert.AreEqual(1, areaCard.IconMarkCount(AreaManager.DestroyMarkName),
                "★毁灭标志必须随地区卡进入计分区（它是地区状态，不是卡身上的指示物）");
            // 不断言 `GetScoreTotal` 的绝对值：它含"赢取地区本身的能力得分"（真实地区卡各不相同），
            // 与本次口径无关。`GetScoreZoneDestroyMarks` 是"计分区里的毁灭标志数"的专用读数，
            // 而 `GetScoreTotal` 按它减分（每个 -1）——原 JZ042 用例守的就是最后这一步。
            Assert.AreEqual(1, game.PlayerManager.GetScoreZoneDestroyMarks(1),
                "★计分区里的毁灭标志数必须为 1（标志被清掉这里会变 0 ⇒ 扣分不发生）");
        }

        // ==================== ③ 图标标志必须折进当前属性 ====================

        /// <summary>
        /// 用户报障原话：「JZ012 贴心旅伴　放置指示物没有让角色真的增加属性」。
        ///
        /// 端到端走真实卡（真实 `EffectData` + 真实 `ResolveEffect`），断言三件事同时成立：
        ///  · `Counters` 里的键是**图标名**（`黑刀`，不带方括号）；
        ///  · `HasIcon("黑刀")` 为真；
        ///  · `CurrentStrength` 真的 +1（这是"增加属性"的最终判据，只看 `Counters` 会假绿）。
        /// </summary>
        public void TestCounter_图标标志折进当前属性()
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = ResourceLoader.Load<PlayerCardData>(
                "res://Cards/Data/PlayerCards/JZ/JZ012_tiexinlvban.tres");
            Assert.IsNotNull(tmpl, "JZ012 应可加载");
            CardEffectFactory.EnsureEffects(tmpl);

            var game = NewGame();
            string area = FirstArea(game);
            var source = OnField(game, tmpl, 1, area);
            var target = OnField(game, Probe("counter-target"), 1, area);
            int before = target.CurrentStrength;

            EffectData effect = null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == "JZ012_2_PlaceBlackBladeOnOtherInLocal") effect = e;
            Assert.IsNotNull(effect, "JZ012② 必须已落地");

            game.EffectEngine.ResolveEffect(effect, source, target, area);

            Assert.AreEqual(1, target.IconMarkCount("黑刀"),
                "★标志键必须是图标名 `黑刀`（写 `［黑刀］` 会变成一本没人读的账）");
            Assert.IsTrue(target.HasIcon("黑刀"), "★图标标志同样算『具有该图标』");
            Assert.AreEqual(before + 1, target.CurrentStrength, "★放置图标标志必须真的增加属性（用户报障点）");
        }

        // ==================== ④ 全包命名守门 ====================

        /// <summary>
        /// 扫**全部卡包**的 `EffectDataList`，把每个 `PlaceCounter` 的标志名拿出来检查：
        /// 若"去掉全角方括号后能被 `EffectEngine.IconToAttribute` 认出"，说明作者写的是**卡面写法**
        /// （`［黑刀］`）而不是 `Counters` 的键名（`黑刀`）⇒ 红。
        ///
        /// 为什么必须扫全包而不是只测 JZ012：这类错误**没有任何运行时迹象**
        /// （标志照常放上去、UI 照常显示），只有"属性没加"这一个后果，而它很容易被当成别的问题。
        /// 全库目前只有 JZ012/JZ021（共用常量）踩过；本用例保证不会有第三张。
        ///
        /// 反射而不是读源码的理由：跑的是**真实装配结果**（`EnsureEffects` 之后），
        /// 变量/工厂/条件分支展开出来的标志名一样能被抓到。
        /// </summary>
        public void TestCounter_图标标志名必须是不带括号的图标名()
        {
            Cards.Effects.AllEffects.RegisterAll();
            string root = ProjectSettings.GlobalizePath("res://Cards/Data/PlayerCards");
            Assert.IsTrue(Directory.Exists(root), $"卡数据目录不存在：{root}");

            var bad = new List<string>();
            int scanned = 0;
            foreach (var packDir in Directory.GetDirectories(root))
            {
                foreach (var file in Directory.GetFiles(packDir, "*.tres"))
                {
                    var tmpl = ResourceLoader.Load<PlayerCardData>(file);
                    if (tmpl == null) continue;
                    CardEffectFactory.EnsureEffects(tmpl);
                    if (tmpl.EffectDataList == null) continue;
                    scanned++;
                    foreach (var e in tmpl.EffectDataList)
                    {
                        if (e?.Actions == null) continue;
                        foreach (var a in e.Actions)
                        {
                            if (a == null || a.Verb != ActionVerb.PlaceCounter) continue;
                            if (a.Args == null || a.Args.Count == 0) continue;
                            string name = a.Args[0] ?? "";
                            string bare = name.Trim('［', '］', '[', ']', ' ');
                            if (bare == name) continue;                       // 本来就不带括号
                            if (EffectEngine.IconToAttribute(bare) == null) continue;  // 不是图标名（时间标志等）
                            bad.Add($"{tmpl.CardName}（{Path.GetFileName(file)}）{e.EffectId} → 「{name}」");
                        }
                    }
                }
            }
            Assert.IsTrue(scanned > 100, $"应扫到全部卡包（实扫 {scanned} 张），目录/过滤条件可能写错了");
            Assert.AreEqual(0, bad.Count,
                "★图标标志名必须写成图标名本身（`黑刀`），不能写卡面形式（`［黑刀］`）——"
                + "后者不参与属性折算，表现为「标志放上去了但属性没加」。违规：\n  " + string.Join("\n  ", bad));
        }
    }
}
