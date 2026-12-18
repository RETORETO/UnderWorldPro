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
    /// 【CQ-F01·2026-11-30 用户裁定】CQ005 换生灵马克西姆「行动2：成为目标角色的复制品」验收。
    ///
    /// <para>裁定原文：「复制**只改变卡片实例 CQ005，不改模板**，只复制目标的模板，包括效果、能力图标、
    /// 子类别、魔法领域、副卡名（除了卡名和编号以外几乎所有模板属性），**不复制标志等动态属性**。」</para>
    ///
    /// <para>守七件事（每条都对应一个可失败的断言，不是"跑通即绿"）：</para>
    /// <list type="number">
    /// <item>结构：`CharacterActivated` ＋ `ActivateWindow="行动"` ＋ `Cost=2` ＋ `BecomeCopy`；</item>
    /// <item>真实发动：走生产入口 `ActivateAbility(来源, 能力, 目标)`，真扣 2 费、真入堆叠、真结算；</item>
    /// <item>复制内容＝目标**模板**：费用/防御/调查战力势力/子类别/魔法领域/副卡名/类别/效果清单/隐秘值；</item>
    /// <item>**卡名与编号仍是自己的**（卡文"其名称仍为换生灵马克西姆"）；</item>
    /// <item>**不改模板**：CQ005 的印刷模板与目标的模板两个对象都不动（对象同一性 + 关键字段都比）；</item>
    /// <item>**不复制动态属性**：目标身上的标志/伤害不进复制者，复制者自己原有的标志也不被清；</item>
    /// <item>"仍然具有此能力"：复制后效果表里仍有本能力，且**能再发动一次**；离场即回印刷面。</item>
    /// </list>
    /// </summary>
    public class Cq005CopyF01Tests : TestRunner
    {
        private const string CardUid = "CQ005_huanshenglingmakeximu";
        private const string EffectId = "CQ005_2_BecomeCopyOfTargetCharacter";
        private const string TargetAbilityId = "TEST_COPY_TARGET_ABILITY";

        // ==================== rig ====================

        /// <summary>带 8 张全色资产（＝充足费用）＋ 行动步骤 ＋ P1 优先权的对局。</summary>
        private static GameInitializer Game() => BtFixture.Game();

        private static PlayerCardData LoadCq005()
            => JzWmFixture.Load("CQ", "CQ005_huanshenglingmakeximu");

        private static EffectData Find(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList) if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        /// <summary>
        /// 被复制的目标：故意让**每一项模板属性都与 CQ005 不同**，这样"没复制"和"复制了"能被断言分开。
        /// （费用2→6、防御1→5、调查0→3、战力1→4、势力0→2、子类别 换生灵→吸血鬼/贵族、
        ///   领域 鲜血→死亡、副卡名 S.P.T.董事→副名·血裔、隐秘 +4→+6）
        /// </summary>
        private static PlayerCardData TargetTemplate(string uid = "TEST_COPY_TARGET")
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = "被复制的血裔",
                SubCardName = "副名·血裔",
                // 独有身份**不复制**（用户 2026-11-30：「卡名和独有卡名都不复制」）；这里给探针一个
                // 与复制者（CQ005「马克西姆」）**不同**的独有身份，用来证明副本没把它带过来。
                UniqueField = "独有:" + uid,
                Cost = 6,
                CategoryFlag = CardCategory.Character,
                Defense = 5,
                Investigation = 3,
                Strength = 4,
                Power = 2,
                SecretValue = 6,
                Score = 2,
                Colors = new Array<CardColor> { CardColor.Blue },
                MagicDomains = new Array<MagicDomain> { MagicDomain.Death },
                SubCategories = new Array<string> { "吸血鬼", "贵族" },
            };
            // 目标自带的"能力"：复制后应当出现在复制者的效果表里（证明"包括效果"）
            t.EffectDataList.Add(new EffectData
            {
                EffectId = TargetAbilityId,
                Timing = EffectTiming.CharacterActivated,
                ActivateWindow = "行动",
                Cost = 1,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "1" } } },
            });
            t._effectsInjected = true;
            return t;
        }

        private static CardInstance OnField(GameInitializer g, PlayerCardData tmpl, int pid = 1, int area = 0)
            => JzWmFixture.Field(g, tmpl, pid, area);

        private static int CounterOf(CardInstance c, string type)
            => c.Counters != null && c.Counters.TryGetValue(type, out int v) ? v : 0;

        // ==================== ① 结构 ====================

        [Scenario("SCN-CQ005-STRUCT")]
        public void TestCQ005_结构_行动2成为复制品()
        {
            var tmpl = LoadCq005();
            Assert.IsNotNull(tmpl, "CQ005 模板应能加载");
            Assert.AreEqual(4, tmpl.SecretValue, "「隐秘：+4」由数据字段承载（无条件、无附加效果）");

            var e = Find(tmpl, EffectId);
            Assert.IsNotNull(e, "★CQ005 必须已有「行动2：成为目标角色的复制品」节点（旧版整行按『非效果』记，行动缺失）");
            Assert.AreEqual(EffectTiming.CharacterActivated, e.Timing, "行动能力＝CharacterActivated");
            Assert.AreEqual("行动", e.ActivateWindow, "卡文「行动2」＝自己的行动步骤");
            Assert.AreEqual(2, e.Cost, "「行动**2**」＝费用 2");
            Assert.AreEqual(TargetKind.Character, e.Target?.Kind, "目标＝目标角色");
            Assert.IsTrue(e.Target?.NeedsSelection == true, "必须由玩家选目标（不是确定性兜底）");
            Assert.AreEqual(1, e.Actions.Count, "本条只有一个动作");
            Assert.AreEqual(ActionVerb.BecomeCopy, e.Actions[0].Verb, "动词＝成为复制品");
            Assert.AreEqual("自身", e.Actions[0].Args[0], "成为复制品的是**自己**（CQ005）");
            Assert.AreEqual("目标", e.Actions[0].Args[1], "复制来源＝本次选定的目标角色");
            Assert.AreEqual("此能力", e.Actions[0].Args[2], "卡文「且仍然具有此能力」");
        }

        // ==================== ②③④⑤ 真实发动 ====================

        [Scenario("SCN-CQ005-BECOME-COPY")]
        [Scenario("SCN-CQ005-NAME-UID")]
        [Scenario("SCN-CQ005-TEMPLATE-UNTOUCHED")]
        public void TestCQ005_真实发动_复制目标模板且卡名编号不变()
        {
            var g = Game();
            var cqForm = LoadCq005();
            var src = OnField(g, cqForm, 1, 0);
            var targetForm = TargetTemplate();
            var target = OnField(g, targetForm, 2, 1);   // 对手的角色（卡文没限本方）

            // —— 发动前快照（用来证明"模板一个字节都没改"）
            var cqBaseObject = src.BaseTemplate;
            string instUidBefore = src.UID;
            var cqBaseEffectCount = cqForm.EffectDataList.Count;
            var targetEffectCount = targetForm.EffectDataList.Count;
            var targetCurrentDefense = target.CurrentDefense;
            int manaBefore = g.PlayerManager.GetAvailableMana(1);

            var e = Find(cqForm, EffectId);
            Assert.IsTrue(g.EffectEngine.ActivateAbility(src, e, target), "★行动2 应能选中敌方角色发动");
            Assert.AreEqual(manaBefore - 2, g.PlayerManager.GetAvailableMana(1), "★真扣 2 费（不是白嫖）");
            BtFixture.AssertStacked(g, src);
            JzWmFixture.Settle(g);

            // —— ③ 复制内容＝目标模板 ——
            Assert.IsTrue(src.IsCopying, "★结算后 CQ005 必须处于「复制品」状态");
            Assert.AreEqual(targetForm.UID, src.CopySourceTemplateUid, "复制来源＝目标那张卡的模板");
            var copied = src.PlayerTemplate;
            Assert.AreEqual(6, copied.Cost, "费用随目标");
            Assert.AreEqual(5, copied.Defense, "防御（能力图标之一）随目标");
            Assert.AreEqual(3, copied.Investigation, "调查随目标");
            Assert.AreEqual(4, copied.Strength, "战力随目标");
            Assert.AreEqual(2, copied.Power, "势力随目标");
            Assert.AreEqual("副名·血裔", copied.SubCardName, "副卡名随目标（用户裁定明确点名）");
            Assert.AreEqual(6, copied.SecretValue, "隐秘能力值随目标");
            Assert.AreEqual(2, copied.Score, "分数随目标");
            Assert.AreEqual("马克西姆", copied.UniqueField,
                "★独有卡名也**不复制**（用户 2026-11-30 追加裁定）⇒ 仍是自己的「马克西姆」，不是目标的");
            Assert.AreNotEqual(targetForm.UniqueField, copied.UniqueField, "★独有身份确实没跟着目标走");
            Assert.IsTrue(copied.SubCategories.Contains("吸血鬼") && copied.SubCategories.Contains("贵族"),
                "子类别随目标");
            Assert.IsFalse(copied.SubCategories.Contains("换生灵"), "★原卡的子类别不得残留（复制不是「加法」）");
            Assert.IsTrue(copied.MagicDomains.Contains(MagicDomain.Death), "魔法领域随目标");
            Assert.IsFalse(copied.MagicDomains.Contains(MagicDomain.Blood), "★原卡领域不得残留（实例属性重算也应换掉）");
            Assert.IsTrue(copied.EffectDataList.Any(x => x?.EffectId == TargetAbilityId),
                "★效果清单随目标（「包括效果」）");
            // 实例派生值必须跟着重算（不能只换模板字段、卡面还是旧数字）
            Assert.AreEqual(5, src.CurrentDefense, "★当前防御必须立刻重算成目标的 5");
            Assert.AreEqual(4, src.CurrentStrength, "★当前战力必须立刻重算");
            Assert.AreEqual(2, src.CurrentPower, "★当前势力必须立刻重算");
            Assert.IsTrue(src.CurrentSubCategories.Contains("吸血鬼"), "★当前子类别必须立刻重算");

            // —— ④ 卡名与编号仍是自己的 ——
            Assert.AreEqual("换生灵马克西姆", copied.CardName, "★卡文：其名称仍为换生灵马克西姆");
            Assert.AreEqual("换生灵马克西姆", src.EffectiveCardName, "★有效卡名也不得变成目标的名字");
            Assert.AreEqual(CardUid, copied.UID, "★模板编号仍是自己的（复制不改身份）");
            Assert.AreEqual(instUidBefore, src.UID, "实例身份（StableId/UID）不变");
            Assert.AreEqual(1, src.OwnerId, "拥有者不变");
            Assert.AreEqual(1, src.ControllerId, "控制者不变");
            Assert.AreEqual(JzWmFixture.Area(g, 0), src.ZoneDetailId, "所在地区不变（复制不是换区）");

            // —— ⑤ 不改模板（对象同一性 + 关键字段）——
            Assert.IsTrue(ReferenceEquals(src.BaseTemplate, cqBaseObject), "★实例的印刷面模板对象不得被替换");
            Assert.AreEqual(cqBaseEffectCount, cqForm.EffectDataList.Count, "★CQ005 的模板效果表不得被追加/改写");
            Assert.AreEqual("换生灵马克西姆", cqForm.CardName, "★模板卡名不得被改");
            Assert.AreEqual(1, cqForm.Defense, "★模板防御不得被改");
            Assert.AreEqual(2, cqForm.Cost, "★模板费用不得被改");
            Assert.IsTrue(ReferenceEquals(target.PlayerTemplate, targetForm), "★目标的模板对象不得被替换");
            Assert.AreEqual(targetEffectCount, targetForm.EffectDataList.Count, "★目标模板效果表不得被改");
            Assert.AreEqual("被复制的血裔", targetForm.CardName, "★目标模板卡名不得被改");
            Assert.AreEqual(5, targetForm.Defense, "★目标模板防御不得被改");
            Assert.AreEqual(targetCurrentDefense, target.CurrentDefense, "★目标实例的数值不得被牵连");
            Assert.IsFalse(target.IsCopying, "★目标自己不会变成复制品");
        }

        // ==================== ⑥ 不复制动态属性 ====================

        [Scenario("SCN-CQ005-NO-DYNAMIC")]
        public void TestCQ005_不复制标志等动态属性()
        {
            var g = Game();
            var cqForm = LoadCq005();
            var src = OnField(g, cqForm, 1, 0);
            var target = OnField(g, TargetTemplate(), 2, 1);

            // 目标身上：2 个锁定标志 ＋ 1 点伤害；复制者身上：1 个锁定标志（自己原有的，必须保留）
            g.CardManager.AddCounter(target, "锁定标志", 2);
            g.CardManager.AddCounter(src, "锁定标志", 1);
            target.Damage = 1;
            Assert.AreEqual(2, CounterOf(target, "锁定标志"), "前置：目标身上 2 个锁定标志");
            var sealedCard = g.CardManager.CreateCardInstance(TargetTemplate(), 2);
            Assert.IsTrue(g.TurnManager.SealCard(sealedCard, src));

            var e = Find(cqForm, EffectId);
            Assert.IsTrue(g.EffectEngine.ActivateAbility(src, e, target));
            JzWmFixture.Settle(g);

            Assert.IsTrue(src.IsCopying, "前置：已成为复制品");
            Assert.AreEqual(0, CounterOf(src, "时间标志"), "目标没有的标志自然不会有");
            Assert.AreEqual(1, CounterOf(src, "锁定标志"),
                "★复制**不复制**目标身上的标志（复制者仍是自己那 1 个，不是 2＋1）");
            Assert.AreEqual(0, src.Damage, "★复制不复制目标的伤害");
            Assert.AreEqual(2, CounterOf(target, "锁定标志"), "★目标身上的标志不被搬走");
            Assert.AreEqual(1, target.Damage, "★目标身上的伤害不受影响");
            Assert.AreEqual(CardZone.AreaZone, target.CurrentZone, "目标仍在场上");
            Assert.IsFalse(src.IsCovert, "复制不改变朝向");
            Assert.AreEqual(CardZone.SealedZone, sealedCard.CurrentZone, "原地复制不解除原有封印");
            Assert.AreEqual(src, sealedCard.SealedBy);
        }

        // ==================== ⑦ 仍具有此能力 ＋ 可再发动 ====================

        [Scenario("SCN-CQ005-KEEP-ABILITY")]
        public void TestCQ005_复制后仍保留本能力可再次发动()
        {
            var g = Game();
            var cqForm = LoadCq005();
            var src = OnField(g, cqForm, 1, 0);
            var first = OnField(g, TargetTemplate("TEST_COPY_TARGET_A"), 2, 1);

            var e = Find(cqForm, EffectId);
            Assert.IsTrue(g.EffectEngine.ActivateAbility(src, e, first));
            JzWmFixture.Settle(g);
            Assert.IsTrue(src.IsCopying);

            Assert.IsTrue(src.PlayerTemplate.EffectDataList.Any(x => x?.EffectId == EffectId),
                "★卡文：复制后**仍然具有此能力**（否则目标的效果表会把它覆盖掉，只能复制一次）");
            Assert.AreEqual(EffectId, src.CopyRetainedEffectId, "保留的能力 ID 应记进实例账本（快照要用）");
            Assert.AreEqual(6, src.PlayerTemplate.Cost, "复制后费用＝目标费用（行动费与能力本体分开记账）");

            // 第二次：对另一张目标再复制一次（必须从**实例当前效果表**取能力，证明它真的还在册）
            var second = OnField(g, TargetTemplate("TEST_COPY_TARGET_B"), 1, 0);
            second.PlayerTemplate.Cost = 9;
            var retained = src.EffectiveEffects.First(x => x?.EffectId == EffectId);
            Assert.IsTrue(g.EffectEngine.ActivateAbility(src, retained, second), "★复制后应能再次发动本条能力");
            JzWmFixture.Settle(g);

            Assert.AreEqual("TEST_COPY_TARGET_B", src.CopySourceTemplateUid, "★第二次复制换了来源");
            Assert.AreEqual(9, src.PlayerTemplate.Cost, "★第二次复制按新目标的模板");
            Assert.AreEqual("换生灵马克西姆", src.PlayerTemplate.CardName, "卡名始终是自己的");
            Assert.IsTrue(src.PlayerTemplate.EffectDataList.Any(x => x?.EffectId == EffectId), "能力依然保留");
        }

        // ==================== ⑧ 离场回印刷面 ====================

        [Scenario("SCN-CQ005-LEAVE-REVERT")]
        public void TestCQ005_离场即回印刷面()
        {
            var g = Game();
            var cqForm = LoadCq005();
            var src = OnField(g, cqForm, 1, 0);
            var target = OnField(g, TargetTemplate(), 2, 1);

            Assert.IsTrue(g.EffectEngine.ActivateAbility(src, Find(cqForm, EffectId), target));
            JzWmFixture.Settle(g);
            Assert.IsTrue(src.IsCopying, "前置：已成为复制品");
            Assert.AreEqual(5, src.CurrentDefense);

            g.ZoneManager.MoveToGraveyard(src, 1);

            Assert.IsFalse(src.IsCopying, "★离场即作废（复制只属于本实例的在场状态）");
            Assert.AreEqual("", src.CopySourceTemplateUid, "复制来源清空（快照也要跟着清）");
            Assert.AreEqual("换生灵马克西姆", src.PlayerTemplate.CardName, "回印刷面的卡名");
            Assert.AreEqual(1, src.PlayerTemplate.Defense, "回印刷防御 1");
            Assert.AreEqual(2, src.PlayerTemplate.Cost, "回印刷费用 2");
            Assert.AreEqual(4, src.PlayerTemplate.SecretValue, "回印刷隐秘 +4");
            Assert.AreEqual("S.P.T.董事", src.PlayerTemplate.SubCardName, "回印刷副卡名");
            Assert.IsTrue(src.PlayerTemplate.SubCategories.Contains("换生灵"), "回印刷子类别");
            Assert.IsFalse(src.PlayerTemplate.SubCategories.Contains("吸血鬼"), "目标的子类别不得带出场地");
            Assert.IsTrue(src.PlayerTemplate.EffectDataList.Any(x => x?.EffectId == EffectId),
                "印刷模板本来就带这条能力（离场只是清「复制品」状态，不是删能力）");
        }

        // ==================== ⑩ 快照下行（客户端要能重建同一份复制品）====================

        [Scenario("SCN-CQ005-SNAPSHOT")]
        public void TestCQ005_快照下行复制来源与保留能力()
        {
            var g = Game();
            var cqForm = LoadCq005();
            var src = OnField(g, cqForm, 1, 0);
            var target = OnField(g, TargetTemplate(), 2, 1);

            Assert.IsTrue(g.EffectEngine.ActivateAbility(src, Find(cqForm, EffectId), target));
            JzWmFixture.Settle(g);

            var snap = g.ZoneManager.ToSnapshot();   // List<ZoneCardRef>（服务端权威投影）
            var cardRef = snap.FirstOrDefault(x => x.Uid == src.UID);
            Assert.IsNotNull(cardRef, "★复制者必须出现在快照里");
            Assert.AreEqual("TEST_COPY_TARGET", cardRef.CopySourceTemplateUid,
                "★复制来源必须下行（`TemplateUid` 没变——仍是自己的编号——客户端只能靠这个字段重建副本）");
            Assert.AreEqual(EffectId, cardRef.CopyRetainedEffectId,
                "★保留下来的那条能力 ID 也要下行");
            Assert.AreEqual(cardRef.TemplateUid, CardUid, "模板编号仍是自己的");
            Assert.AreEqual(5, cardRef.CurrentDefense, "★卡面数值按复制后的重算值下行（客户端直接显示）");
            Assert.IsTrue(cardRef.SubCategories.Contains("吸血鬼"), "★子类别随快照下行");
        }

        // ==================== ⑨ 边界：目标不在场 / 无模板 ====================
        [Scenario("SCN-CQ005-TARGET-OFF-FIELD")]
        public void TestCQ005_目标或复制者不在场时不生效()
        {
            var g = Game();
            var cqForm = LoadCq005();
            var src = OnField(g, cqForm, 1, 0);
            var inGrave = g.CardManager.CreateCardInstance(TargetTemplate("TEST_COPY_DEAD"), 2);
            g.ZoneManager.MoveToGraveyard(inGrave, 2);

            // 目标不在场（墓地）：动作必须判失效，而不是"隔空复制"。
            // 这里**直接结算动作**（`ResolveEffect`）而不是走 `ActivateAbility`：本用例要证明的是
            // **动作自己的** fail-closed（候选在入堆叠后被挪走也必须不生效），不是目标窗的合法性。
            g.EffectEngine.ResolveEffect(Find(cqForm, EffectId), src, inGrave, "");
            Assert.IsFalse(src.IsCopying, "★目标不在场 ⇒ 复制不成立（fail-closed，不留半成品）");
            Assert.AreEqual("换生灵马克西姆", src.PlayerTemplate.CardName);
            Assert.AreEqual(1, src.PlayerTemplate.Defense);
        }
    }
}
