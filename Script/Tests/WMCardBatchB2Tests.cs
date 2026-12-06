using System.Linq;
using Cards.Effects.PlayerCards.WM;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【WM 卡效果·批 B②】2026-11-09 —— 帷幕包第 3 批 5 张。
    ///
    /// 本批吃的是"结构化分支 / 光环 / 事件门禁"三件套：
    ///  · WM019：触发时比较图标选择互斥分支；
    ///  · WM035：`IsAura`（含自身）＋ `SubCategory` 授予 ＋ 死亡触发的**收集期**门禁；
    ///  · WM057：`BothSidesPrereq` ＋ `OnSecretDuelWon` ＋ 动作级 `Optional`；
    ///  · WM059：`OnMove` ＋ `EventCardMustBeSelf`（不写就全场换区都触发）；
    ///  · WM089：`CannotBePlayedNormally`（卡数据，不是 StaticKind）。
    /// </summary>
    public class WMCardBatchB2Tests : TestRunner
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

        private static EffectGrant Grant(EffectData e, string kind, string value)
            => e?.ContinuousGrants?.FirstOrDefault(g => g != null && g.Kind == kind && g.Value == value);

        // ==================== WM019 火力压制 ====================

        /// <summary>
        /// 两个分支各自登记目标和费用，触发时按图标数量自动选定。
        /// </summary>
        [Scenario("SCN-WM019-WIRING-0104B20AB3")]
        public void TestWM019_图标比较分支()
        {
            var tmpl = Load("WM019_huoliyazhi");
            Assert.IsTrue(tmpl.TargetRules[0].Kind == TargetKind.Council, "结附于本方秘社");

            var e = Find(tmpl, "WM019_1_PrepareIconCompare");
            Assert.IsNotNull(e, "应有准备步骤触发");
            Assert.IsTrue(e.Timing == EffectTiming.OnTurnStarted, "准备步骤");
            Assert.AreEqual("本方图标多于敌方", e.Condition?.Predicate, "「大于」＝比较式谓词（严格大于）");
            Assert.AreEqual("黑刀,白刀", e.Condition?.Param, "比较的图标清单");

            Assert.AreEqual(1, e.Actions.Count, "门禁成立：只抓一张牌");
            Assert.IsTrue(e.Actions[0].Verb == ActionVerb.Draw, "抓一张");

            Assert.IsFalse(e.Target?.NeedsSelection == true);
            Assert.AreEqual(0, e.OptionalPayCost);
            var pay = Find(tmpl, "WM019_2_PreparePayForIcon");
            Assert.AreEqual(EffectTiming.OnTurnStarted, pay.Timing);
            Assert.AreEqual("本方图标不多于敌方", pay.Condition.Predicate);
            Assert.AreEqual("黑刀,白刀", pay.Condition.Param);
            Assert.AreEqual(2, pay.OptionalPayCost);
            Assert.AreEqual(1, pay.Actions.Count);
            Assert.AreEqual(ActionVerb.PlaceCounter, pay.Actions[0].Verb);
            Assert.AreEqual("黑刀", pay.Actions[0].Args[0]);
            Assert.AreEqual(TargetKind.Character, pay.Target.Kind);
            Assert.IsTrue(pay.Target.NeedsSelection);
            Assert.IsTrue(pay.Target.Restrictions.Contains(TargetRestriction.Friendly));
        }

        // ==================== WM035 安东尼·布洛克 ====================

        /// <summary>
        /// 「所有本方人类角色额外具有宿主类别」＝ 光环按**子类别**筛 ＋ `AuraIncludesSelf`
        /// （卡文没写"其他"；缺了它源卡自己拿不到）。
        /// </summary>
        [Scenario("SCN-WM035-WIRING-F9B750909A")]
        public void TestWM035_光环类别授予含自身()
        {
            var tmpl = Load("WM035_andongnibuluoke");

            var e = Find(tmpl, "WM035_2_AllFriendlyHumansGainHost");
            Assert.IsNotNull(e, "应有『所有本方人类角色额外具有宿主类别』");
            Assert.IsTrue(e.IsAura, "影响他者 ⇒ 光环（不是一次性的 Gain 群体）");
            Assert.AreEqual("人类", e.AuraFilterSubCategory, "按子类别筛「人类」");
            Assert.IsTrue(e.AuraIncludesSelf, "卡文没写『其他』⇒ 必须含自身");
            Assert.IsNotNull(Grant(e, "SubCategory", "宿主"), "额外具有的是**类别**");
        }

        /// <summary>
        /// 「每当一个**本方宿主**角色死亡」＝ 死亡触发 ＋ 收集期两道门禁（关系＋筛选）。
        /// 写进 `Predicate` 的症状不是"多触发"，而是**整条被 ElseBranch 吞掉**（目标已换）。
        /// </summary>
        [Scenario("SCN-WM035-WIRING-3900020358")]
        public void TestWM035_死亡触发收集期门禁()
        {
            var tmpl = Load("WM035_andongnibuluoke");
            var e = Find(tmpl, "WM035_3_AllyHostDiedDraw");
            Assert.IsNotNull(e, "应有『本方宿主角色死亡→抓一张』");
            Assert.IsTrue(e.Timing == EffectTiming.OnCardDied, "死亡触发");
            Assert.AreEqual("本方", e.EventCardRelation, "「本方」＝同控制者");
            Assert.AreEqual("子类别:宿主", e.EventCardFilter, "「宿主角色」");
            Assert.IsFalse(e.EventCardMustBeSelf, "不是『本卡自己死亡』那一类");
            Assert.IsTrue(e.Actions[0].Verb == ActionVerb.Draw, "抓一张牌");
        }

        // ==================== WM057 信息掮客 ====================

        /// <summary>
        /// 行动2＋横置的隐秘对抗，带条件式双向发动；赢得后「遏制1，然后你可以检视」——
        /// 「你可以」是**动作级** `Optional`（不放弃整条触发）。
        /// </summary>
        [Scenario("SCN-WM057-WIRING-B9DBEAE2AE")]
        [Scenario("SCN-WM057-WIRING-03BA489D4D")]
        public void TestWM057_双向发动与赢得后处理()
        {
            var tmpl = Load("WM057_xinxiqianke");

            var a = Find(tmpl, "WM057_1_SecretDuelBothSides");
            Assert.IsNotNull(a, "应有『行动2，横置：进行一次隐秘对抗』");
            Assert.AreEqual(2, a.Cost, "行动2");
            Assert.AreEqual("横置本角色", a.ActivateCondition, "横置");
            Assert.AreEqual("秘社标志:隐秘:1", a.BothSidesPrereq, "「敌方秘社有【隐秘】则敌方也可发动」");
            Assert.IsTrue(a.Actions[0].Verb == ActionVerb.SecretDuel, "隐秘对抗");

            var b = Find(tmpl, "WM057_2_WinCurbInspectCovert");
            Assert.IsNotNull(b, "应有『赢得隐秘对抗时…』");
            Assert.IsTrue(b.Timing == EffectTiming.OnSecretDuelWon, "时机＝赢得（平手不广播）");
            Assert.AreEqual("WinnerIsSelf", b.Condition?.Predicate, "必须是你赢");
            Assert.AreEqual(TargetKind.Covert, b.Target.Kind);
            Assert.AreEqual(TargetKind.Attachment, b.Target.KindAlt);
            Assert.IsTrue(b.Target.Restrictions.Contains(TargetRestriction.CovertOrFaceDownSecretPlan));

            Assert.IsTrue(b.Actions[0].Verb == ActionVerb.Curb, "先遏制1");
            Assert.AreEqual("1", b.Actions[0].Args[0], "遏制 1");
            Assert.IsTrue(b.Actions[1].Verb == ActionVerb.Inspect, "再检视");
            Assert.IsTrue(b.Actions[1].Optional, "「你可以」＝只放弃这一步");
        }

        // ==================== WM059 雨夜屠夫 ====================

        /// <summary>
        /// 「当**雨夜屠夫**进入一个地区时」必须 `EventCardMustBeSelf`——缺了它，全场任何卡换区
        /// 都会引爆本卡触发（多打到离谱，且不报错）。
        /// </summary>
        [Scenario("SCN-WM059-WIRING-3C2320A2C7")]
        public void TestWM059_进入地区触发与自指门禁()
        {
            var tmpl = Load("WM059_yuyetufu");
            var e = Find(tmpl, "WM059_2_EnterAreaDestroyCheapEnemy");
            Assert.IsNotNull(e, "应有『进入一个地区时…』");
            Assert.AreEqual(EffectTiming.EnterTrigger, e.Timing, "打出与现身共用进场发点");
            Assert.IsTrue(e.ObserveCrossAreaMove, "还要观察场上跨地区移动");
            Assert.IsTrue(e.EventCardMustBeSelf, "只认本卡自己换区");

            Assert.IsTrue(e.Target.IsLocalZone, "「位于该地区」＝来源当前所在地区（不是 targetAreaId）");
            Assert.IsTrue(e.Target.Restrictions.Contains(TargetRestriction.Enemy), "敌方角色");
            Assert.IsTrue(e.Target.Restrictions.Contains(TargetRestriction.CostAtMost), "印刷费用≤1");
            Assert.AreEqual("1", e.Target.Param, "上限 1");
            Assert.IsTrue(e.Actions[0].Verb == ActionVerb.Destroy, "消灭");
        }

        // ==================== WM089 未解之谜 ====================

        /// <summary>
        /// 「不能正面打出」必须落在**卡数据** `CannotBePlayedNormally`：
        /// 写成 `StaticKind` 的话，静止效果要卡在场才生效，而这条限制恰恰在卡不在场时成立 ⇒ 完全失效。
        /// 「隐秘：+12」同样在卡数据上，效果表里不得重复。
        /// </summary>
        [Scenario("SCN-WM089-WIRING-5B865456E8")]
        [Scenario("SCN-WM089-WIRING-ADC9463FF7")]
        public void TestWM089_不能正面打出写在数据上()
        {
            var tmpl = Load("WM089_weijiezhimi");
            Assert.IsTrue(tmpl.CannotBePlayedNormally, "「不能正面打出」＝卡数据字段");

            Assert.IsNotNull(Grant(Find(tmpl, "WM089_2_Famous"), "Keyword", FamousKeywordRule.Keyword), "「传闻」");
            Assert.IsNotNull(Find(tmpl, "WM089_1_NonAsset"), "「非资产」");
            Assert.IsTrue(tmpl.SecretValue == 12, $"「隐秘：+12」应在卡数据（实际 {tmpl.SecretValue}）");
        }
    }
}
