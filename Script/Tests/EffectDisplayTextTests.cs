using Godot;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;

namespace Script.Tests
{
    /// <summary>
    /// 【2026-11·效果文案口径】**触发排序窗 / 堆叠区**两处的显示契约。
    ///
    /// 用户实测缺陷（本套件的存在理由）：排序窗条目名直接显示 `EffectId`（`JC031_1_DiscardOnDeck`），
    /// 玩家看不出是哪张卡、也看不出是哪条效果；堆叠区则已改为"卡图 + 真实卡文"。
    /// 两个窗口必须同源（`EffectDisplayText`），否则同一个触发在两处有两种说法。
    ///
    /// 另含一条**批量守卫**：JC 包内所有"会进堆叠"的 `EffectData`（触发/激活）都必须填了 `CardText`——
    /// 防止新卡再犯"卡文缺失 ⇒ 退化成整段卡文/占位"的老毛病。
    /// </summary>
    public partial class EffectDisplayTextTests : TestRunner
    {
        // ==================== 装配 ====================

        private partial class TestCard : PlayerCardData
        {
            public TestCard(string name, string[] effects)
            {
                CardName = name;
                Effects = new Array<string>();
                if (effects != null)
                    foreach (var e in effects) Effects.Add(e);
            }
        }

        private static CardInstance MakeSource(string name, string[] cardTexts, string uid = "u_src")
            => new CardInstance(new TestCard(name, cardTexts), uid);

        private static EffectData MakeEffect(string effectId, string cardText = null, string faqNote = null)
            => new EffectData
            {
                EffectId = effectId,
                Timing = EffectTiming.CharacterActivated,
                CardText = cardText ?? "",
                FaqNote = faqNote ?? "",
                Duration = "瞬时",
            };

        // ==================== 排序窗条目名 ====================

        /// <summary>排序窗条目名＝**来源卡卡名**，绝不显示 `EffectId`（用户实测缺陷的直接回归）。</summary>
        public void TestEntryNameUsesCardNameNotEffectId()
        {
            var src = MakeSource("幻灵使", new[] { "死亡触发：抓一张牌。" });
            var eff = MakeEffect("JC031_1_DiscardOnDeck");

            string name = EffectDisplayText.EntryName(eff, src);
            Assert.AreEqual("幻灵使", name, "条目名应取来源卡卡名");
            Assert.IsFalse(name.Contains("JC031"), "条目名不得再出现内部效果编号");
        }

        /// <summary>没有来源卡实例（如构筑级触发/来源已离场）才回退 `EffectId`，且不回退成空串。</summary>
        public void TestEntryNameFallsBackToEffectId()
        {
            var eff = MakeEffect("JC124_2_X");
            Assert.AreEqual("JC124_2_X", EffectDisplayText.EntryName(eff, null), "无来源卡时回退 EffectId");
            Assert.AreEqual("入堆叠效果", EffectDisplayText.EntryName(null, null), "连 EffectId 都没有时的最后兜底");
        }

        /// <summary>`StackEffectInstance` 是排序窗 `OptionLabels/OptionTexts` 的唯一来源，必须同口径。</summary>
        public void TestStackEffectInstanceDisplayUsesSameContract()
        {
            var src = MakeSource("幻灵使", new[] { "持续：无关词条。 死亡触发：另一个本方角色死亡时，令目标对手弃一张手牌。" });
            var inst = new StackEffectInstance
            {
                EffectDataRef = MakeEffect("JC031_1_DiscardOnDeck",
                    cardText: "死亡触发：另一个本方角色死亡时，令目标对手弃一张手牌。"),
                Source = src,
            };
            Assert.AreEqual("幻灵使", inst.DisplayName, "排序窗条目名＝卡名");
            Assert.AreEqual("死亡触发：另一个本方角色死亡时，令目标对手弃一张手牌。", inst.DisplayText,
                "排序窗效果文本＝该条效果的精确卡文");
        }

        // ==================== 卡文优先级 ====================

        /// <summary>分支卡文（玩家选中的模式）优先于整条卡文——"选择一项"必须只显示选中的那条。</summary>
        public void TestModeCardTextBeatsEffectCardText()
        {
            var src = MakeSource("测试卡", new[] { "整张卡的卡文。" });
            var eff = MakeEffect("E1", cardText: "整条效果的卡文。");
            eff.Modes = new Array<EffectMode>
            {
                new EffectMode { Label = "分支一", CardText = "分支一的卡文。" },
                new EffectMode { Label = "分支二" },   // 未填 ⇒ 回落整条
            };

            Assert.AreEqual("分支一的卡文。", EffectDisplayText.CardText(eff, 0, src), "ModeIndex=0 取分支一");
            Assert.AreEqual("整条效果的卡文。", EffectDisplayText.CardText(eff, 1, src), "分支未填时回落 EffectData.CardText");
            Assert.AreEqual("整条效果的卡文。", EffectDisplayText.CardText(eff, -1, src), "无模式时取 EffectData.CardText");
        }

        /// <summary>都没填 ⇒ 来源卡整段卡文，且**去掉 FAQ**（FAQ 不是本效果卡文，面板也放不下）。</summary>
        public void TestFallsBackToWholeCardTextAndTrimsFaq()
        {
            var src = MakeSource("洛特尼科夫", new[]
            {
                "持续：每个回合中你所打出的第一张装备牌，其所需费用减少1。 进场触发：从你的牌库中寻找一张装备牌。",
            });
            var eff = MakeEffect("E2");   // CardText 空

            string text = EffectDisplayText.CardText(eff, -1, src);
            Assert.IsTrue(text.Contains("进场触发"), $"应回落来源卡整段卡文（实际：{text}）");
            Assert.IsFalse(text.Contains("FAQ"), "FAQ 段应被裁掉");

            Assert.AreEqual(null, EffectDisplayText.TrimFaq("FAQ：只有 FAQ 没有卡文"), "整段只有 FAQ 时返回 null");
        }

        /// <summary>来源卡也没有卡文时，`FaqNote` 是最后一级"有信息量"的兜底，再不行才用占位句。</summary>
        public void TestFaqNoteThenPlaceholder()
        {
            var eff = MakeEffect("E3", faqNote: "摘要：横置本徽记并支付1。");
            var inst = new StackEffectInstance { EffectDataRef = eff, Source = null };
            Assert.AreEqual("摘要：横置本徽记并支付1。", inst.DisplayText, "无卡文时用 FaqNote");

            var bare = new StackEffectInstance { EffectDataRef = MakeEffect("E4"), Source = null };
            Assert.AreEqual("效果发动", bare.DisplayText, "连 FaqNote 都没有时用占位句");
        }

        public void TestPlaceholderText()
        {
            Assert.AreEqual("幻灵使·效果", EffectDisplayText.PlaceholderText(MakeSource("幻灵使", null)));
            Assert.AreEqual("效果发动", EffectDisplayText.PlaceholderText(null));
        }

        /// <summary>地区卡：卡名走 `Template.CardName`（`EffectiveCardName` 只覆盖玩家卡），卡文取 `WinTriggerEffect`。</summary>
        public void TestAreaCardNameAndWinTriggerText()
        {
            var area = new AreaCardData { CardName = "沉没废墟", WinTriggerEffect = "赢取时抓一张牌。FAQ：举例说明。" };
            var inst = new CardInstance(area, "area_1");
            var eff = MakeEffect("A1");

            Assert.AreEqual("沉没废墟", EffectDisplayText.EntryName(eff, inst), "地区卡条目名取卡名");
            Assert.AreEqual("赢取时抓一张牌。", EffectDisplayText.CardText(eff, -1, inst), "地区卡卡文取 WinTriggerEffect 并去 FAQ");
        }

        // ==================== 批量守卫：JC 每条堆叠效果都要有精确卡文 ====================

        /// <summary>
        /// JC 包内所有**会进堆叠**的效果（触发/激活类）都必须填 `CardText`。
        /// 未填会退化成"来源卡整段卡文"，对多效果卡就是**显示别人的卡文**（用户报的"效果显示错误"）。
        /// 新增卡若忘了填，本用例会点名 `卡名/EffectId`。
        /// </summary>
        public void TestAllJCStackEffectsHaveCardText()
        {
            Cards.Effects.AllEffects.RegisterAll();
            const string dir = "res://Cards/Data/PlayerCards/JC/";
            var files = System.Array.FindAll(DirAccess.GetFilesAt(dir), f => f.EndsWith(".tres"));
            Assert.IsTrue(files.Length > 100, $"JC 卡表应有 100+ 张（实际 {files.Length}），路径或导出异常");

            var missing = new System.Collections.Generic.List<string>();
            int checkedCount = 0;
            foreach (var f in files)
            {
                var tmpl = ResourceLoader.Load<PlayerCardData>(dir + f);
                if (tmpl == null) continue;
                CardEffectFactory.EnsureEffects(tmpl);
                foreach (var e in tmpl.EffectDataList)
                {
                    if (e == null || !IsStackEffect(e.Timing)) continue;
                    checkedCount++;
                    if (HasCardText(e)) continue;
                    missing.Add($"{tmpl.CardName}({tmpl.UID})/{e.EffectId}");
                }
            }

            Assert.IsTrue(checkedCount > 100, $"JC 堆叠效果条目应远超 100 条（实际 {checkedCount}）");
            Assert.AreEqual(0, missing.Count,
                "以下 JC 堆叠效果缺 CardText（排序窗/堆叠区会退化成整段卡文）：" + string.Join("、", missing));
        }

        /// <summary>该条目是否已有可显示的精确卡文：整条 `CardText`，或"选择一项"的**每个分支**都填了。</summary>
        private static bool HasCardText(EffectData e)
        {
            if (!string.IsNullOrEmpty(e.CardText)) return true;
            if (e.Modes == null || e.Modes.Count == 0) return false;
            foreach (var m in e.Modes)
                if (m == null || string.IsNullOrEmpty(m.CardText)) return false;
            return true;
        }

        /// <summary>会进堆叠的时机集合（与 `EffectDisplayText` 的消费面一致）。</summary>
        private static bool IsStackEffect(EffectTiming t) => t switch
        {
            EffectTiming.EnterTrigger => true,
            EffectTiming.UncoverTrigger => true,
            EffectTiming.OnAreaWon => true,
            EffectTiming.OnCardDied => true,
            EffectTiming.OnSealed => true,
            EffectTiming.OnDiscard => true,
            EffectTiming.OnCombatWon => true,
            EffectTiming.OnInvestigationWon => true,
            EffectTiming.OnTurnStarted => true,
            EffectTiming.OnTurnEnded => true,
            EffectTiming.CharacterActivated => true,
            EffectTiming.AttachmentActivated => true,
            EffectTiming.OnMove => true,
            EffectTiming.OnLatent => true,
            EffectTiming.OnDraw => true,
            EffectTiming.ManeuverTrigger => true,
            EffectTiming.OnCardPlayed => true,
            EffectTiming.AreaWinTrigger => true,
            EffectTiming.OnPowerCombatEnded => true,   // 声望
            _ => false,
        };
    }
}
