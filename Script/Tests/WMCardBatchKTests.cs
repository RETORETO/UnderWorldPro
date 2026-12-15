using System.Collections.Generic;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【WM 卡效果·批 K】2026-11-17 —— 台账里「通道已具备」的四条全部落地：
    ///
    ///  · WM017-2 砰！「选择一个本方角色，该角色对本地区的另一个目标角色造成 X 点伤害」——
    ///    旧备注说"缺『本效果选定的来源角色』这个取值主体"，实为 **旧备注过期**：
    ///    `EffectAction.DamageSourceSlot` 会**同时**把伤害来源与取值来源换成第 N 个卡槽选中的卡，
    ///    再配 `PerTargetValueExpr="计数:图标:黑刀,白刀:自身"` 就是"该角色的图标数"。
    ///    本批只补了两件小事：① 把两个槽写进卡；② 「本地区」的锚点＝**选定的那个角色**，
    ///    新增 `TargetSlot.SameAreaAsSlot`（事务卡自己没有所属地区，`IsLocalZone` 判不出来）。
    ///  · WM025-3 / WM032-1「在每个…地区上各放一个」——`PlaceToken` 新增**集合落点**
    ///    （`Args[3]="本方角色所在地区"` / `"已毁灭地区"`，逐地区各执行一次）。
    ///  · WM046-4「达成推进2时…抓 X 张（X＝有锁定标志的角色和暗藏者数）」——触发点早已修好
    ///    （`AdvancePlan` 走 `CardManager.AddCounter`），`计数:有标志角色:全场:锁定标志` 也早已存在。
    ///  · WM032 的「隐秘：若 A，**或** B，+3」需要 OR 组合 ⇒ `EvaluateCondition` 新增 `A||B`
    ///    （`&` 结合更紧），配两个原子谓词 `场上有已毁灭地区` / `计分区有毁灭标志`。
    /// </summary>
    public class WMCardBatchKTests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/WM/";

        private static PlayerCardData Load(string uid)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(Dir + uid + ".tres");
            Assert.IsNotNull(tmpl, $"{uid} 的 .tres 应可加载");
            CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static EffectData Find(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        // ==================== WM017 砰！ ====================

        public void TestWM017_两槽声明与取值来源()
        {
            var e = Find(Load("WM017_peng"), "WM017_2_ChosenCharacterDealsIconDamage");
            Assert.IsNotNull(e, "WM017-2 必须存在");
            Assert.AreEqual(EffectTiming.OnSorceryCast, e.Timing, "事务卡的「行动：」＝OnSorceryCast");
            Assert.AreEqual(PlayTiming.MainPhase, e.PlayTiming, "卡文写「行动」，不是快速行动");
            Assert.AreEqual(2, e.TargetSlots.Count, "「选择一个本方角色 … 另一个目标角色」＝两个槽");
            Assert.IsTrue(e.TargetSlots[0].ReferenceOnly, "第 1 槽只作伤害来源，自己不挨打");
            Assert.IsTrue(Contains(e.TargetSlots[0].Spec.Restrictions, TargetRestriction.Friendly), "第 1 槽＝本方角色");
            Assert.AreEqual(0, e.TargetSlots[1].SameAreaAsSlot, "「本地区」以槽 0 选定的角色所在地区为锚（0-based）");
            Assert.AreEqual(1, e.Actions[0].DamageSourceSlot, "伤害来源＝第 1 个卡槽");
            Assert.AreEqual("计数:图标:黑刀,白刀:自身", e.Actions[0].PerTargetValueExpr,
                "X＝该角色的［黑刀］+［白刀］图标数（取值来源已被 DamageSourceSlot 换成该角色）");
            Assert.AreEqual("$X", e.Actions[0].Args[0], "伤害量走 $X 占位");
        }

        [Scenario("SCN-WM017-WIRING-1200745561")]
        public void TestWM017_参照角色造成伤害且按它自己的图标取值()
        {
            var g = JzWmFixture.Game();
            var spell = g.CardManager.CreateCardInstance(Load("WM017_peng"), 1);
            g.ZoneManager.MoveToHand(spell, 1);
            // 施法者的两个角色：actor 打人（2 战斗 + 1 先手战斗 = 3 个刀图标），bystander 只有 1 个图标
            var actorT = JzWmFixture.Probe("actor"); actorT.Strength = 2; actorT.FirstStrikeStrength = 1;
            var actor = JzWmFixture.Field(g, actorT);
            var victim = JzWmFixture.Field(g, JzWmFixture.Probe("victim"), 2);

            var e = Find(spell.PlayerTemplate, "WM017_2_ChosenCharacterDealsIconDamage");
            g.EffectEngine.ResolveEffect(e, spell, victim, victim.ZoneDetailId, -1, -1, -1,
                new List<TargetChoice> { TargetChoice.Card(actor.UID), TargetChoice.Card(victim.UID) });

            Assert.AreEqual(3, victim.Damage, "伤害量＝被选中角色自己的刀图标数（2+1）");
            Assert.AreEqual(0, actor.Damage, "参照槽不执行受伤动作");
        }

        [Scenario("SCN-WM017-BOUNDARY-1200745561")]
        public void TestWM017_第二槽候选被锚定在同一地区()
        {
            var g = JzWmFixture.Game();
            var e = Find(Load("WM017_peng"), "WM017_2_ChosenCharacterDealsIconDamage");
            var anchor = JzWmFixture.Field(g, JzWmFixture.Probe("anchor"));                  // 地区 0
            var same = JzWmFixture.Field(g, JzWmFixture.Probe("same"), 2);                    // 地区 0
            var far = JzWmFixture.Field(g, JzWmFixture.Probe("far"), 2, 1);                    // 地区 1

            var chosen = new List<TargetChoice> { TargetChoice.Card(anchor.UID), TargetChoice.Empty };
            var cand = MultiTargetSlots.CollectCards(e, 1, 1, chosen, g.ZoneManager, g.CardManager,
                g.PlayerManager, null, g.AreaManager);
            Assert.IsTrue(cand.Contains(same), "与锚点同地区的角色是合法候选");
            Assert.IsFalse(cand.Contains(far), "「本地区」锚在选定的角色上 ⇒ 别的地区不出现");
            Assert.IsFalse(cand.Contains(anchor), "同一张卡不能占两个槽（卡文写「另一个」）");

            var chosenOther = new List<TargetChoice> { TargetChoice.Card(far.UID), TargetChoice.Empty };
            var farMate = JzWmFixture.Field(g, JzWmFixture.Probe("farMate"), 2, 1);            // 地区 1
            var cand2 = MultiTargetSlots.CollectCards(e, 1, 1, chosenOther, g.ZoneManager, g.CardManager,
                g.PlayerManager, null, g.AreaManager);
            Assert.IsTrue(cand2.Contains(farMate), "锚点换到地区 1 后，合法候选也跟着换到地区 1");
            Assert.IsFalse(cand2.Contains(anchor), "地区 0 的角色不再是候选（证明是随锚点走，不是写死地区）");
            Assert.IsFalse(cand2.Contains(same), "地区 0 的另一张也不再是候选");
        }

        /// <summary>
        /// 【WM017·2026-11-30 人工测试 #5】「第二个角色无法点击」的根因**不在候选计算**，而在**取目标形状**：
        /// 旧 `ClassifyShape` 见到"两个卡槽"就判 `FieldMultiPick`（一个窗多选），而这个形状的候选必须
        /// **开窗前一次性枚举**；`SameAreaAsSlot` 的候选取决于"槽 0 选了谁"，开窗时只能 fail-closed 返回空集。
        /// 再叠加 `SameControllerOnce` 的误加（"任一槽带阵营限制 ⇒ 限 1"），玩家选定本方角色后
        /// **本方的第二个合法角色在客户端就被拦掉**。
        /// 现行口径：**地区锚依赖的槽走服务端逐槽流程**（第 2 窗按第 1 窗选中的卡重算候选）；
        /// `SameControllerOnce` 只在"各卡槽按阵营**互斥分家**"（JC021 本方角色／敌方角色）时成立。
        /// </summary>
        public void TestWM017_取目标改走逐槽流程且不再按控制者限一()
        {
            var wm = Load("WM017_peng");
            var e = Find(wm, "WM017_2_ChosenCharacterDealsIconDamage");
            Assert.AreEqual(MultiTargetSlots.MultiSlotShape.PerSlot, MultiTargetSlots.ClassifyShape(e),
                "★地区锚依赖的槽不能再走「一个窗多选」（候选无法预枚举）");

            var g = JzWmFixture.Game();
            var src = JzWmFixture.Field(g, wm);
            Assert.IsNull(MultiTargetSlots.FieldPickPlan.Build(e, src, 1, g.ZoneManager, g.CardManager,
                    g.PlayerManager, g.AreaManager),
                "⇒ 不再生成整窗多选计划（`SameControllerOnce` 也就无从误加）");

            // 对照：真正的阵营互斥分家（JC021 本方角色／敌方角色）仍然限 1；同大类两槽（JC062）不限。
            var jc021 = JzWmFixture.Load("JC", "JC021_xialuxiangfeng");
            var e021 = MultiTargetSlots.FindMultiTargetEffect(jc021, EffectTiming.OnSorceryCast);
            var src021 = g.CardManager.CreateCardInstance(jc021, 1);
            g.ZoneManager.MoveToHand(src021, 1);
            var plan021 = MultiTargetSlots.FieldPickPlan.Build(e021, src021, 1, g.ZoneManager, g.CardManager,
                g.PlayerManager, g.AreaManager);
            Assert.IsNotNull(plan021, "JC021 仍是「一个窗多选」");
            Assert.IsTrue(plan021.SameControllerOnce, "本方/敌方两个槽互斥 ⇒ 每个玩家场上至多 1 个");

            var jc062 = JzWmFixture.Load("JC", "JC062_diaochadangan");
            var e062 = MultiTargetSlots.FindMultiTargetEffect(jc062, EffectTiming.OnSorceryCast);
            var src062 = g.CardManager.CreateCardInstance(jc062, 1);
            g.ZoneManager.MoveToHand(src062, 1);
            var plan062 = MultiTargetSlots.FieldPickPlan.Build(e062, src062, 1, g.ZoneManager, g.CardManager,
                g.PlayerManager, g.AreaManager);
            Assert.IsNotNull(plan062, "JC062 仍是「一个窗多选」");
            Assert.IsFalse(plan062.SameControllerOnce, "两个同大类卡槽 ⇒ 不按控制者限 1");
        }

        /// <summary>逐槽桩网关：只记录请求并按脚本回包（`MultiTargetSlot` 回 UID，`ConfirmTargets` 回确认）。</summary>
        private sealed class DependentSlotGateway : Script.Net.IInputGateway
        {
            public readonly List<Script.Net.ChoiceRequest> Requests = new List<Script.Net.ChoiceRequest>();
            /// <summary>逐槽回包脚本：返回选中 UID（null＝取消整次打出）。</summary>
            public System.Func<int, Script.Net.ChoiceRequest, string> SlotAnswer;
            public bool Confirm = true;

            public System.Threading.Tasks.Task<Script.Net.ChoiceResult> RequestChoice(
                int playerId, Script.Net.ChoiceRequest req)
            {
                Requests.Add(req);
                if (req.RequestKind == Script.Net.ChoiceRequest.Kind.ConfirmTargets)
                    return System.Threading.Tasks.Task.FromResult(new Script.Net.ChoiceResult
                    {
                        RequestId = req.RequestId, Confirmed = Confirm, Cancelled = !Confirm,
                    });
                var ans = SlotAnswer?.Invoke(req.SlotIndex, req);
                return System.Threading.Tasks.Task.FromResult(new Script.Net.ChoiceResult
                {
                    RequestId = req.RequestId, SelectedUid = ans, Cancelled = ans == null,
                });
            }
        }

        /// <summary>
        /// 【WM017·2026-11-30 人工测试 #5】真实上行入口 `PlayMultiTargetCardAsync` 的两窗流程：
        /// 第 1 窗只列**本方角色**；回包后第 2 窗按第 1 窗选中的角色重算候选——
        /// **同地区**的本方与敌方角色都能点，异地区角色与第 1 窗那张自己都不出现。
        /// </summary>
        [Scenario("SCN-WM017-CHOICE-1200745561")]
        public void TestWM017_逐槽流程_第二窗按第一窗角色重算候选()
        {
            var g = JzWmFixture.Game();
            var actorT = JzWmFixture.Probe("actor");
            actorT.Strength = 2; actorT.FirstStrikeStrength = 1;              // 黑刀 2 + 先手战斗 1 ＝ 3
            var actor = JzWmFixture.Field(g, actorT);                          // 本方，地区 0
            var mate = JzWmFixture.Field(g, JzWmFixture.Probe("mate"));        // 本方，地区 0（本次要能点中）
            var foe = JzWmFixture.Field(g, JzWmFixture.Probe("foe"), 2);       // 敌方，地区 0
            var far = JzWmFixture.Field(g, JzWmFixture.Probe("far"), 2, 1);    // 敌方，地区 1

            var spell = g.CardManager.CreateCardInstance(Load("WM017_peng"), 1);
            g.ZoneManager.MoveToHand(spell, 1);
            g.TurnManager.PriorityPlayerId = 1;
            g.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;
            // 「砰！」是绿色忠诚 1、费用 1 ⇒ 两张绿色资产同时满足忠诚与费用
            JzWmFixture.Asset(g, 1, CardColor.Green);
            JzWmFixture.Asset(g, 1, CardColor.Green);
            int manaBefore = g.PlayerManager.GetAvailableMana(1);

            var gw = new DependentSlotGateway { SlotAnswer = (i, _) => i == 0 ? actor.UID : mate.UID };
            g.TurnManager.InputGateway = gw;

            bool ok = g.TurnManager.PlayMultiTargetCardAsync(1, spell.UID).GetAwaiter().GetResult();
            Assert.IsTrue(ok, "两窗流程应把卡打出");
            Assert.AreEqual(3, gw.Requests.Count, "逐槽 2 个提示 + 1 个确认面板（不再是单一整窗）");

            var r0 = gw.Requests[0];
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.MultiTargetSlot, r0.RequestKind, "第 1 窗＝逐槽请求");
            Assert.AreEqual(0, r0.SlotIndex, "先问第 1 槽");
            Assert.IsTrue(r0.OptionUids.Contains(actor.UID) && r0.OptionUids.Contains(mate.UID),
                "第 1 窗列本方角色（两个都在）");
            Assert.IsFalse(r0.OptionUids.Contains(foe.UID) || r0.OptionUids.Contains(far.UID),
                "第 1 窗不列敌方角色");

            var r1 = gw.Requests[1];
            Assert.AreEqual(1, r1.SlotIndex, "再问第 2 槽");
            Assert.IsTrue(r1.OptionUids.Contains(mate.UID), "★同地区的**本方**另一个角色可点（旧实现被客户端拦掉）");
            Assert.IsTrue(r1.OptionUids.Contains(foe.UID), "同地区的敌方角色可点（卡文不限归属）");
            Assert.IsFalse(r1.OptionUids.Contains(actor.UID), "第 1 窗那张自己不能再占第 2 槽（卡文写「另一个」）");
            Assert.IsFalse(r1.OptionUids.Contains(far.UID), "异地区角色不出现（「本地区」以第 1 窗选中的角色为锚）");

            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.ConfirmTargets, gw.Requests[2].RequestKind,
                "两窗之后仍有确认面板（沿用权威组合校验）");
            Assert.AreEqual(manaBefore - 1, g.PlayerManager.GetAvailableMana(1), "WM017 费用 1");

            JzWmFixture.Settle(g);
            Assert.AreEqual(3, mate.Damage, "伤害＝第 1 窗角色的黑刀+白刀图标数（2+1）");
            Assert.AreEqual(0, actor.Damage, "参照槽不执行受伤动作");
        }

        /// <summary>
        /// 【WM017·2026-11-30 人工测试 #5】第 1 窗或第 2 窗取消 ⇒ 整次打出中止：
        /// 卡留手牌、不扣费、原子锁释放、不入堆叠。
        /// </summary>
        [Scenario("SCN-WM017-CHOICE-1200745561")]
        public void TestWM017_逐槽流程_任一窗取消则卡留手不扣费()
        {
            foreach (int cancelAt in new[] { 0, 1 })
            {
                var g = JzWmFixture.Game();
                var actor = JzWmFixture.Field(g, JzWmFixture.Probe("actor"));
                JzWmFixture.Field(g, JzWmFixture.Probe("foe"), 2);
                var spell = g.CardManager.CreateCardInstance(Load("WM017_peng"), 1);
                g.ZoneManager.MoveToHand(spell, 1);
                g.TurnManager.PriorityPlayerId = 1;
                g.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;
                JzWmFixture.Asset(g, 1, CardColor.Green);
                JzWmFixture.Asset(g, 1, CardColor.Green);
                int manaBefore = g.PlayerManager.GetAvailableMana(1);

                var gw = new DependentSlotGateway
                {
                    SlotAnswer = (i, _) => i == cancelAt ? null : actor.UID,
                };
                g.TurnManager.InputGateway = gw;

                bool ok = g.TurnManager.PlayMultiTargetCardAsync(1, spell.UID).GetAwaiter().GetResult();
                Assert.IsFalse(ok, $"第 {cancelAt + 1} 窗取消 ⇒ 整次打出中止");
                Assert.AreEqual(cancelAt + 1, gw.Requests.Count, $"第 {cancelAt + 1} 窗取消后不再发后续请求");
                Assert.AreEqual(CardZone.Hand, spell.CurrentZone, $"第 {cancelAt + 1} 窗取消 ⇒ 卡留手牌");
                Assert.AreEqual(manaBefore, g.PlayerManager.GetAvailableMana(1),
                    $"第 {cancelAt + 1} 窗取消 ⇒ 不扣费");
                Assert.IsFalse(g.TurnManager.IsAtomicLocked, $"第 {cancelAt + 1} 窗取消 ⇒ 原子锁已释放");
                Assert.IsTrue(g.StackManager.IsEmpty, $"第 {cancelAt + 1} 窗取消 ⇒ 不入堆叠");
            }
        }

        // ==================== WM025 安哥拉·曼纽 ====================

        [Scenario("SCN-WM025-WIRING-91D082ACAC")]
        [Scenario("SCN-WM025-BOUNDARY-91D082ACAC")]
        public void TestWM025_赢得隐抗后每个有本方吸血鬼的地区各放一枚()
        {
            var g = JzWmFixture.Game();
            var ana = JzWmFixture.Field(g, Load("WM025_angelamanniu"));          // 地区 0，控制者 1
            JzWmFixture.Field(g, JzWmFixture.Probe("vamp", "吸血鬼"));            // 地区 0 的本方吸血鬼
            JzWmFixture.Field(g, JzWmFixture.Probe("human", "人类"));             // 地区 0 的本方非吸血鬼
            var enemyVamp = JzWmFixture.Field(g, JzWmFixture.Probe("enemyVamp", "吸血鬼"), 2, 1);   // 地区 1 只有敌方吸血鬼

            var e = Find(ana.PlayerTemplate, "WM025_3_PowerMarkPerVampireArea");
            Assert.IsNotNull(e, "WM025-3 必须存在");
            Assert.AreEqual(EffectTiming.OnSecretDuelWon, e.Timing, "「当你赢得隐秘对抗时」＝OnSecretDuelWon");
            Assert.AreEqual("WinnerIsSelf", e.Condition.Predicate, "「**你**赢得」＝胜者判定");
            Assert.AreEqual("本方角色所在地区", e.Actions[0].Args[3], "落点是集合选择器");
            Assert.AreEqual("吸血鬼", e.Actions[0].Args[4], "「本方**吸血鬼**角色」＝子类别过滤");

            g.TurnManager.EmitPoints.SecretDuelWon(2);
            Assert.IsTrue(g.StackManager.IsEmpty, "敌方获胜不收集");
            g.TurnManager.EmitPoints.SecretDuelWon(1);
            BtFixture.AssertStacked(g, ana);
            JzWmFixture.Settle(g);

            string area0 = JzWmFixture.Area(g, 0), area1 = JzWmFixture.Area(g, 1);
            Assert.AreEqual(1, g.AreaManager.GetMarks(area0).p1, "有本方吸血鬼的地区放 1 枚");
            Assert.AreEqual(0, g.AreaManager.GetMarks(area1).p1,
                "地区 1 只有**敌方**吸血鬼 ⇒ 不放（不能退化成'每个地区都放'）");

            // 再放一个本方吸血鬼到地区 1 ⇒ 两个地区都该放（证明是"逐地区各一次"，不是只放一个地区）
            JzWmFixture.Field(g, JzWmFixture.Probe("vamp2", "吸血鬼"), 1, 1);
            g.TurnManager.EmitPoints.SecretDuelWon(1);
            JzWmFixture.Settle(g);
            Assert.AreEqual(2, g.AreaManager.GetMarks(area0).p1, "地区 0 再放 1 枚");
            Assert.AreEqual(1, g.AreaManager.GetMarks(area1).p1, "地区 1 有本方吸血鬼后也放 1 枚");
            Assert.AreEqual(0, g.AreaManager.GetMarks(area1).p2, "放的是本方标志，敌方标志不增加");
            _ = enemyVamp;
        }

        /// <summary>
        /// 【WM025-3·2026-11-30 人工反馈】「本方**吸血鬼角色**所在地区」必须是**正面**角色：
        /// 只有暗藏吸血鬼的地区不是"有吸血鬼角色的地区"。
        /// ★旧实现只判 `IsHidden`（快照隐藏标记），漏了权威实例的 `IsCovert` ⇒
        /// 一个只剩暗藏吸血鬼的地区也会被放上势力标志。
        /// </summary>
        [Scenario("SCN-WM025-BOUNDARY-91D082ACAC")]
        public void TestWM025_只有暗藏吸血鬼的地区不放势力标志()
        {
            var g = JzWmFixture.Game();
            var ana = JzWmFixture.Field(g, Load("WM025_angelamanniu"), 1, 1);   // 地区 1：正面吸血鬼（本卡自身）
            var covert = JzWmFixture.Field(g, JzWmFixture.Probe("covertVamp", "吸血鬼"), 1, 0);
            covert.SetCovert(true);                                            // 地区 0：只剩暗藏吸血鬼
            Assert.IsTrue(covert.IsCovert, "前置：地区 0 那张确实处于暗藏");

            g.TurnManager.EmitPoints.SecretDuelWon(1);
            BtFixture.AssertStacked(g, ana);
            JzWmFixture.Settle(g);

            string area0 = JzWmFixture.Area(g, 0), area1 = JzWmFixture.Area(g, 1);
            Assert.AreEqual(0, g.AreaManager.GetMarks(area0).p1,
                "★只有暗藏吸血鬼 ⇒ 该地区不放标志（暗藏者不算在场正面角色）");
            Assert.AreEqual(1, g.AreaManager.GetMarks(area1).p1, "正面吸血鬼所在的地区照常放 1 枚");

            // 暗藏翻正后同一地区应重新计入 ⇒ 证明判据是「当前是否正面」而不是「这张卡不被承认」
            covert.SetCovert(false);
            g.TurnManager.EmitPoints.SecretDuelWon(1);
            JzWmFixture.Settle(g);
            Assert.AreEqual(1, g.AreaManager.GetMarks(area0).p1, "翻正之后该地区也放 1 枚");
            Assert.AreEqual(2, g.AreaManager.GetMarks(area1).p1, "地区 1 再放 1 枚（每次结算各自独立）");
        }

        // ==================== WM032 扭曲的布道者 ====================

        public void TestWM032_有条件隐秘值与或组合()
        {
            var tmpl = Load("WM032_niuqudebudaozhe");
            Assert.AreEqual(3, tmpl.SecretValueConditional, "「隐秘：…，+3」是卡数据");
            Assert.AreEqual("场上有已毁灭地区||计分区有毁灭标志=自己", tmpl.SecretValueCondition,
                "条件串＝两个原子谓词的『或』，参数用 `=` 接（与 `ConditionalSecretOf` 的拆法一致）");

            // 按引擎的拆法还原：`谓词 = 参数` 在**第一个** `=` 处切开（`EffectEngine.ConditionalSecretOf`），
            // 剩下的 `||` 才交给谓词系统切分。
            string cond = tmpl.SecretValueCondition;
            int eq = cond.IndexOf('=');
            string predicate = eq > 0 ? cond.Substring(0, eq) : cond;
            string param = eq > 0 ? cond.Substring(eq + 1) : null;
            Assert.AreEqual("场上有已毁灭地区||计分区有毁灭标志", predicate, "OR 组合串");
            Assert.AreEqual("自己", param, "「**你的**计分区」＝来源控制者");

            var g = JzWmFixture.Game();
            var card = JzWmFixture.Field(g, tmpl);
            Assert.IsFalse(g.EffectEngine.EvaluateCondition(predicate, card, null, param: param),
                "既没有已毁灭地区、计分区也没有毁灭标志 ⇒ 不满足");

            g.AreaManager.AddDestroyMark(JzWmFixture.Area(g, 1));
            Assert.IsTrue(g.EffectEngine.EvaluateCondition(predicate, card, null, param: param),
                "场上有已毁灭地区 ⇒ 满足（OR 的第一段）");

            // 计分区那一路：把带毁灭标志的地区卡直接放进计分区（场上的判定就查不到了）
            var g2 = JzWmFixture.Game();
            var card2 = JzWmFixture.Field(g2, tmpl);
            var ruined = g2.AreaManager.GetOrderedAreaUids()[1];
            g2.AreaManager.AddDestroyMark(ruined);
            var areaCard = g2.AreaManager.GetAreaInstance(ruined);
            Assert.IsNotNull(areaCard, "已毁灭地区应能取到地区卡实例");
            g2.ZoneManager.MoveToScore(areaCard, 1);
            // `MoveToScore` 会 `ResetToBaseState()` 清掉标志；真实赢取流程由 `AreaManager` 把毁灭标志
            // **带着一起**搬进计分区（`carriedDestroyMarks`，见 AreaManager 第 659 行附近）⇒ 这里等价补回。
            g2.CardManager.AddCounter(areaCard, "毁灭标志", 1);
            // 地区被赢取后**不再留在场上**（真实流程走 `ResolveAreaWon` → 换新地区），
            // 这里直接注销该地区，等价于"场上已无此地区，只剩计分区里那张带标志的卡"。
            g2.AreaManager.UnregisterArea(ruined);
            Assert.IsFalse(g2.EffectEngine.EvaluateCondition("场上有已毁灭地区", card2, null),
                "地区卡进计分区后，场上就没有已毁灭地区了");
            Assert.IsTrue(g2.EffectEngine.EvaluateCondition("计分区有毁灭标志", card2, null, param: "自己"),
                "计分区有带毁灭标志的卡 ⇒ 第二段成立");
            Assert.IsTrue(g2.EffectEngine.EvaluateCondition(predicate, card2, null, param: param),
                "OR 的第二段单独成立时整条也成立");
            Assert.IsFalse(g2.EffectEngine.EvaluateCondition("计分区有毁灭标志", card2, null, param: "对手"),
                "「**你的**计分区」⇒ 对手的计分区不算");
        }

        [Scenario("SCN-WM032-WIRING-15D1ED49D1")]
        [Scenario("SCN-WM032-BOUNDARY-15D1ED49D1")]
        public void TestWM032_赢得隐抗在所有已毁灭地区各放一枚()
        {
            var g = JzWmFixture.Game();
            var preacher = JzWmFixture.Field(g, Load("WM032_niuqudebudaozhe"));
            string area0 = JzWmFixture.Area(g, 0), area1 = JzWmFixture.Area(g, 1);
            g.AreaManager.AddDestroyMark(area1);          // 只毁灭地区 1

            var e = Find(preacher.PlayerTemplate, "WM032_1_PowerMarkOnDestroyedAreas");
            Assert.IsNotNull(e, "WM032-1 必须存在");
            Assert.AreEqual("已毁灭地区", e.Actions[0].Args[3], "落点＝所有已毁灭地区（集合）");
            Assert.AreEqual("WinnerIsSelf", e.Condition.Predicate, "「当你赢得一次隐秘对抗时」");

            g.TurnManager.EmitPoints.SecretDuelWon(2);
            Assert.IsTrue(g.StackManager.IsEmpty, "敌方获胜不收集");
            g.TurnManager.EmitPoints.SecretDuelWon(1);
            BtFixture.AssertStacked(g, preacher);
            JzWmFixture.Settle(g);
            Assert.AreEqual(0, g.AreaManager.GetMarks(area0).p1, "没被毁灭的地区不放");
            Assert.AreEqual(1, g.AreaManager.GetMarks(area1).p1, "已毁灭的地区放 1 枚");

            g.AreaManager.AddDestroyMark(area0);          // 再毁灭一个
            g.TurnManager.EmitPoints.SecretDuelWon(1);
            JzWmFixture.Settle(g);
            Assert.AreEqual(1, g.AreaManager.GetMarks(area0).p1, "新毁灭的地区也放");
            Assert.AreEqual(2, g.AreaManager.GetMarks(area1).p1, "原有的一枚保留，本次再放 1 枚");
        }

        // ==================== WM046 计划：天眼 ====================

        [Scenario("SCN-WM046-WIRING-4FBC3823D5")]
        [Scenario("SCN-WM046-BOUNDARY-4FBC3823D5")]
        public void TestWM046_达成推进2牺牲并抓X张()
        {
            var g = JzWmFixture.Game();
            var plan = g.CardManager.CreateCardInstance(Load("WM046_jihuatianyan"), 1);
            g.ZoneManager.AttachAndRegister(plan, g.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0]);
            plan.IsPlanFaceDown = true;

            // 场上：1 个带锁定标志的角色 + 1 个带锁定标志的暗藏者 ⇒ X＝2
            var locked = JzWmFixture.Field(g, JzWmFixture.Probe("locked"));
            g.CardManager.AddCounter(locked, "锁定标志", 1);
            var covertLocked = JzWmFixture.Field(g, JzWmFixture.Probe("covertLocked"));
            covertLocked.SetCovert(true);
            g.CardManager.AddCounter(covertLocked, "锁定标志", 1);
            // 负例：没有锁定标志的角色不算
            JzWmFixture.Field(g, JzWmFixture.Probe("plain"));

            var e = Find(plan.PlayerTemplate, "WM046_4_Advance2SacrificeDrawX");
            Assert.IsNotNull(e, "WM046-4 必须存在");
            Assert.AreEqual(EffectTiming.OnMarkerPlaced, e.Timing, "「达成推进2时」＝OnMarkerPlaced");
            Assert.AreEqual("推进标志,2", e.Condition.Param, "条件＝卡上至少 2 个推进标志");
            Assert.AreEqual("计数:有标志角色:全场:锁定标志", e.ValueExpr, "X＝有锁定标志的角色＋暗藏者");

            int handBefore = g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count;
            BtFixture.Action(g);
            g.PlayerManager.GrantTemporaryMana(1, 2);
            Assert.IsTrue(g.TurnManager.AdvancePlan(1, plan.UID, out var firstError), firstError);
            Assert.IsTrue(g.StackManager.IsEmpty, "推进1无达成触发");
            Assert.AreEqual(handBefore, g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count);
            Assert.IsTrue(g.TurnManager.AdvancePlan(1, plan.UID, out var secondError), secondError);
            BtFixture.AssertStacked(g, plan);
            Assert.AreEqual(CardZone.AttachedZone, plan.CurrentZone, "牺牲与抓牌须等待结算");
            JzWmFixture.Settle(g);

            Assert.AreEqual(CardZone.Graveyard, plan.CurrentZone, "先牺牲本计划");
            Assert.AreEqual(handBefore + 2, g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count,
                "抓 X＝2 张：角色 1 ＋ 暗藏者 1（没有锁定标志的角色不算）");
        }

        [Scenario("SCN-R187-LOCK-COUNT")]
        public void TestWM046_争夺区和附属区锁定者各计一次()
        {
            var game = JzWmFixture.Game();
            var plan = game.CardManager.CreateCardInstance(Load("WM046_jihuatianyan"), 1);
            game.ZoneManager.AttachAndRegister(plan, CouncilMarks.GetCouncil(game.ZoneManager, 1));
            plan.IsPlanFaceDown = true;
            var ordinary = JzWmFixture.Field(game, ChoiceSpecTextSource.LoadByCardId("JC125"));
            ordinary.SetCovert(true);
            game.CardManager.AddCounter(ordinary, "锁定标志");
            game.AreaManager.AddPowerMark(JzWmFixture.Area(game, 1), 2, 2); // JZ073 的防御来自本方势力标志
            foreach (var (id, hidden) in new[] { ("JZ072", true), ("JZ073", false), ("BQ094", false) })
            {
                var card = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId(id), 2);
                game.ZoneManager.AttachAndRegister(card, null, JzWmFixture.Area(game, 1));
                card.SetCovert(hidden);
                Assert.AreEqual(CardZone.AttachedZone, card.CurrentZone, id);
                game.CardManager.AddCounter(card, "锁定标志", 2);
            }
            BtFixture.Action(game);
            game.PlayerManager.GrantTemporaryMana(1, 2);
            int before = game.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count;
            Assert.IsTrue(game.TurnManager.AdvancePlan(1, plan.UID, out var first), first);
            Assert.IsTrue(game.TurnManager.AdvancePlan(1, plan.UID, out var second), second);
            BtFixture.AssertStacked(game, plan);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Graveyard, plan.CurrentZone);
            Assert.AreEqual(before + 3, game.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count,
                "普通暗藏者和敌方地区中的暗藏者、正面角色各计一次，纯附属与重复标志不加算");
        }

        /// <summary>
        /// 【NW04·2026-12-01】X＝0 仍须牺牲。
        ///
        /// 卡文：「强制触发：达成推进2时，**牺牲**计划：天眼，抓X张牌」——牺牲没有条件，X 只决定抓几张。
        /// 旧实现没声明 `AllowZeroValue`，收集期（`TriggerRegistry`）与结算期（`EffectEngine`）都把
        /// X＝0 判成 `Blocked` ⇒ **整条不发动**，计划永远留在秘社上。
        ///
        /// 这条用例刻意不布任何锁定标志，只验"该牺牲还是牺牲、只是不抓"；
        /// 未达门槛不触发那一半由 `TestWM046_达成推进2牺牲并抓X张` 的第一次推进断言覆盖。
        /// </summary>
        [Scenario("SCN-WM046-ZERO-STILL-SACRIFICES")]
        public void TestWM046_零个锁定标志时仍牺牲只是不抓牌()
        {
            var g = JzWmFixture.Game();
            var plan = g.CardManager.CreateCardInstance(Load("WM046_jihuatianyan"), 1);
            g.ZoneManager.AttachAndRegister(plan, g.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0]);
            plan.IsPlanFaceDown = true;

            // 场上放一个**没有**锁定标志的角色：证明 X 看的是标志，不是"有没有角色"
            var plain = JzWmFixture.Field(g, JzWmFixture.Probe("plain"));
            Assert.IsNotNull(plain, "布景前提：场上有角色");

            var e = Find(plan.PlayerTemplate, "WM046_4_Advance2SacrificeDrawX");
            Assert.IsNotNull(e, "WM046-4 必须存在");
            Assert.IsTrue(e.AllowZeroValue,
                "★卡文写的是无条件「牺牲」，X 只决定抓几张 ⇒ 必须声明 AllowZeroValue，"
                + "否则 X＝0 时整条被判不发动、计划永远下不来");

            int handBefore = g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count;
            BtFixture.Action(g);
            g.PlayerManager.GrantTemporaryMana(1, 2);
            Assert.IsTrue(g.TurnManager.AdvancePlan(1, plan.UID, out var firstError), firstError);
            Assert.IsTrue(g.StackManager.IsEmpty, "推进1未达 2 ⇒ 不触发");

            Assert.IsTrue(g.TurnManager.AdvancePlan(1, plan.UID, out var secondError), secondError);
            BtFixture.AssertStacked(g, plan);
            Assert.AreEqual(CardZone.AttachedZone, plan.CurrentZone, "X＝0 也必须入栈等结算（不是静默跳过）");
            JzWmFixture.Settle(g);

            Assert.AreEqual(CardZone.Graveyard, plan.CurrentZone,
                "★X＝0 时仍须牺牲（卡文的「牺牲」不带条件；旧实现整条不发动）");
            Assert.AreEqual(handBefore, g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count,
                "X＝0 ⇒ 抓 0 张（不是抓 1 张，也不是不结算）");
        }

        private static bool Contains(Array<TargetRestriction> list, TargetRestriction want)
        {
            if (list == null) return false;
            foreach (var r in list) if (r == want) return true;
            return false;
        }
    }
}
