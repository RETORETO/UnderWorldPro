using System;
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
    /// 【B3-2 次数与条件授予·2026-11-26】「【暴露】／【隐秘】／若你操控…」这类**有条件**词条。
    ///
    /// 判据不是「`EffectData` 里有没有 `PrereqSpec`」（那是结构），而是**运行期账本真的跟着前提开合**：
    ///  · 前提不成立 ⇒ `HasActiveKeyword` 为 false（模板回退不得绕过前提，NP42 已修）；
    ///  · 前提成立 ⇒ 立刻为 true；
    ///  · 前提撤销 ⇒ 立刻回 false。
    /// 三态往返是必须的：只验一侧的话，「恒真」与「恒假」两种错法各有一半能蒙对。
    ///
    /// 第二批（图标类／静止规则类：黑眼·黑刀·黑星·非资产·减费·略过调查）**没有** `HasActiveKeyword`
    /// 这个观察口，本类只钉声明与卡文一致，行为证据见各自卡片的既有用例。
    /// </summary>
    public class Sys03GrantTests : TestRunner
    {
        private const string Secret = CouncilMarks.Secret;
        private const string Exposed = CouncilMarks.Exposed;

        private static GameInitializer Game() => JzWmFixture.Game();

        /// <summary>把真实模板放进地区并注册持续效果（进场路径），与 NP42 同一手法。</summary>
        private static CardInstance OnField(GameInitializer g, string pack, string uid, int area = 0)
        {
            var card = g.CardManager.CreateCardInstance(JzWmFixture.Load(pack, uid), 1);
            // XG048 是「结附秘社的附属」：放进地区就不在它的生效区（`Scope` 缺省＝争夺区 ≠ 秘社区），
            // 前提成立也不会授予。按真实结附路径挂到本方秘社上再登记持续效果。
            if (uid.StartsWith("XG048"))
            {
                var council = g.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0];
                g.ZoneManager.AttachAndRegister(card, council);
            }
            else
            {
                g.ZoneManager.MoveToArea(card, JzWmFixture.Area(g, area), 1);
            }
            g.EffectEngine.RegisterPersistent(card);
            return card;
        }

        private static PlayerCardData Probe(string id, params string[] subs)
        {
            var t = new PlayerCardData
            {
                UID = id, CardName = id, Cost = 0, Defense = 20,
                CategoryFlag = CardCategory.Character,
                SubCategories = new Array<string>(),
            };
            foreach (var s in subs) t.SubCategories.Add(s);
            t._effectsInjected = true;
            return t;
        }

        private static Action<GameInitializer> MarkOn(string mark)
            => g => CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, mark, 1);

        private static Action<GameInitializer> MarkOff(string mark)
            => g => CouncilMarks.Remove(g.ZoneManager, g.CardManager, 1, mark);

        /// <summary>在指定地区放一个探针角色，返回「把它消灭」的反向动作。</summary>
        private static Action<GameInitializer> ProbeOnField(GameInitializer g, string id, int area, params string[] subs)
        {
            var c = g.CardManager.CreateCardInstance(Probe(id, subs), 1);
            g.ZoneManager.MoveToArea(c, JzWmFixture.Area(g, area), 1);
            return gg => gg.ZoneManager.MoveToGraveyard(c, 1);
        }

        private static void AssertToggle(GameInitializer g, CardInstance card, string keyword,
            Action<GameInitializer> satisfy, Action<GameInitializer> unsatisfy, string label)
        {
            g.EffectEngine.ReevaluatePrereqs(1);
            Assert.IsFalse(card.HasActiveKeyword(keyword),
                $"{label}：前提不成立 ⇒「{keyword}」不得生效（模板回退不得绕过 `PrereqSpec`）");
            satisfy(g);
            g.EffectEngine.ReevaluatePrereqs(1);
            Assert.IsTrue(card.HasActiveKeyword(keyword),
                $"{label}：前提成立 ⇒「{keyword}」必须真的生效（运行期账本提供）");
            unsatisfy(g);
            g.EffectEngine.ReevaluatePrereqs(1);
            Assert.IsFalse(card.HasActiveKeyword(keyword),
                $"{label}：前提撤销 ⇒「{keyword}」必须立刻失效（不是一次性授予）");
        }

        /// <summary>
        /// 词条类条件授予：逐卡跑「不成立 → 成立 → 撤销」三态。
        /// 每张卡的前提都由**卡文里的那句前提**驱动，不是随便给个标志。
        /// </summary>
        [Scenario("SCN-SYS03-GRANT-PREREQ-TOGGLE")]
        public void TestS03_条件词条随前提三态往返()
        {
            // ---- ① 【隐秘】门控一族 ----
            var secretCards = new[]
            {
                ("CQ", "CQ025_changhu", "灵体", "CQ025【隐秘】灵体"),
                ("CQ", "CQ030_fengkuangzhiyingshaqila", "屏障", "CQ030【隐秘】屏障"),
                ("CQ", "CQ034_lingnenghaitunjisen", "传闻", "CQ034【隐秘】传闻"),
                ("CQ", "CQ037_nigulasileimeidashi", "领袖", "CQ037【隐秘】领袖"),
                ("XG", "XG011_yinhunshushi", "灵体", "XG011【隐秘】灵体"),
                ("XG", "XG031_mizhicuimilakuiya", "撤回", "XG031【隐秘】撤回"),
                ("XG", "XG039_", "声望", "XG039【隐秘】声望"),
                ("XG", "XG048_tielongquanjisaichang", "传闻", "XG048【隐秘】传闻"),
            };
            foreach (var (pack, uidPrefix, keyword, label) in secretCards)
            {
                var file = ResolveFile(pack, uidPrefix);
                Assert.IsTrue(file != null, $"{label}：模板必须存在（否则这条是假绿）");
                var g = Game();
                var card = OnField(g, pack, file);
                AssertToggle(g, card, keyword, MarkOn(Secret), MarkOff(Secret), label);
            }

            // ---- ② 【暴露】门控一族 ----
            var exposedCards = new[]
            {
                ("XG", "XG002_", "领袖", "XG002【暴露】领袖"),
                ("XG", "XG016_jishirendaisenpazuo", "领袖", "XG016【暴露】领袖"),
            };
            foreach (var (pack, uidPrefix, keyword, label) in exposedCards)
            {
                var file = ResolveFile(pack, uidPrefix);
                Assert.IsTrue(file != null, $"{label}：模板必须存在（否则这条是假绿）");
                var g = Game();
                var card = OnField(g, pack, file);
                AssertToggle(g, card, keyword, MarkOn(Exposed), MarkOff(Exposed), label);
            }

            // ---- ③ 操控指定子类别角色（CQ001 两条：屏障／机动）----
            {
                var g = Game();
                var card = OnField(g, "CQ", "CQ001_daolingyuanpeienxi");
                g.EffectEngine.ReevaluatePrereqs(1);
                Assert.IsFalse(card.HasActiveKeyword("屏障"), "CQ001：没有人工智能角色 ⇒ 屏障不成立");
                Assert.IsFalse(card.HasActiveKeyword("机动"), "CQ001：没有机械/魔像角色 ⇒ 机动不成立");
                var gone = ProbeOnField(g, "s03_android", 1, "人工智能");
                g.EffectEngine.ReevaluatePrereqs(1);
                Assert.IsTrue(card.HasActiveKeyword("屏障"), "CQ001：操控人工智能角色 ⇒ 屏障生效");
                Assert.IsFalse(card.HasActiveKeyword("机动"), "CQ001：人工智能不等于机械/魔像 ⇒ 机动仍不成立（两条前提各自独立）");
                var gone2 = ProbeOnField(g, "s03_construct", 1, "机械");
                g.EffectEngine.ReevaluatePrereqs(1);
                Assert.IsTrue(card.HasActiveKeyword("机动"), "CQ001：操控机械角色 ⇒ 机动生效");
                gone(g); gone2(g);
                g.EffectEngine.ReevaluatePrereqs(1);
                Assert.IsFalse(card.HasActiveKeyword("屏障"), "CQ001：人工智能角色离场 ⇒ 屏障撤销");
                Assert.IsFalse(card.HasActiveKeyword("机动"), "CQ001：机械角色离场 ⇒ 机动撤销");
            }

            // ---- ④ 操控指定名字的角色（JZ016）----
            {
                var g = Game();
                var card = OnField(g, "JZ", "JZ016_xianhoutaitanniya");
                g.EffectEngine.ReevaluatePrereqs(1);
                Assert.IsFalse(card.HasActiveKeyword("屏障"), "JZ016：没操控仙王奥伯龙 ⇒ 屏障不成立");
                var named = Probe("s03_oberon");
                named.CardName = "仙王奥伯龙";
                var inst = g.CardManager.CreateCardInstance(named, 1);
                g.ZoneManager.MoveToArea(inst, JzWmFixture.Area(g, 1), 1);
                g.EffectEngine.ReevaluatePrereqs(1);
                Assert.IsTrue(card.HasActiveKeyword("屏障"), "JZ016：操控仙王奥伯龙 ⇒ 屏障生效");
                g.ZoneManager.MoveToGraveyard(inst, 1);
                g.EffectEngine.ReevaluatePrereqs(1);
                Assert.IsFalse(card.HasActiveKeyword("屏障"), "JZ016：奥伯龙离场 ⇒ 屏障撤销");
            }

            // ---- ⑤ 墓地数量门槛（CQ026：7 张才给【黑眼】/【黑刀】）----
            {
                var g = Game();
                var card = OnField(g, "CQ", "CQ026_mutianshiliruier");
                g.EffectEngine.ReevaluatePrereqs(1);
                Assert.IsFalse(card.HasIcon("黑眼"), "CQ026：墓地不足 7 张 ⇒ 不得有【黑眼】");
                var planted = new List<CardInstance>();
                for (int i = 0; i < 7; i++)
                {
                    var p = g.CardManager.CreateCardInstance(Probe($"s03_grave_{i}"), 1);
                    g.ZoneManager.MoveToGraveyard(p, 1);
                    planted.Add(p);
                }
                g.EffectEngine.ReevaluatePrereqs(1);
                Assert.IsTrue(card.HasIcon("黑眼"), "CQ026：墓地 7 张 ⇒【黑眼】生效");
                Assert.IsTrue(card.HasIcon("黑刀"), "CQ026：墓地 7 张 ⇒【黑刀】生效");
                g.ZoneManager.MoveToHand(planted[0], 1);     // 墓地降到 6 张
                g.EffectEngine.ReevaluatePrereqs(1);
                Assert.IsFalse(card.HasIcon("黑眼"), "CQ026：墓地掉回 6 张 ⇒【黑眼】立刻撤销");
            }
        }

        /// <summary>
        /// 非词条类条件授予（图标／静止规则）：只钉「前提种类＋参数＋卡文口径」与声明一致。
        /// 为什么不做行为断言：`黑眼`/`黑星` 走图标账本、`非资产`/`略过调查` 走静止规则，
        /// 各自有专门用例（`XgThirdBatchTests` 图标命中、`P3AreaWinTriggerTests` 略过对抗），
        /// 这一层要的是「前提没被写成恒真」。
        /// </summary>
        [Scenario("SCN-SYS03-GRANT-DECLARED")]
        public void TestS03_非词条条件授予的前提声明()
        {
            var expected = new[]
            {
                ("CQ", "CQ027_", "CQ027_3_NonAssetIfExposed", (PrereqKind?)PrereqKind.CouncilMark, "非资产"),
                ("XG", "XG043_", "XG043_1_NonAssetIfExposed", (PrereqKind?)PrereqKind.CouncilMark, "非资产"),
                ("JZ", "JZ048_", "JZ048_1_BlackStarIfOtherCrook",
                    (PrereqKind?)PrereqKind.AreaHasOtherFriendlySubCategory, "黑星"),
                ("XG", "XG036_", "XG036_3_BlackEyeInWildMountainRuined", null, "黑眼"),
                ("JZ", "JZ075_", "JZ075_1_SkipInvestigationWhileUntapped", (PrereqKind?)PrereqKind.SelfUntapped, "略过调查"),
            };
            foreach (var (pack, prefix, effectId, kind, text) in expected)
            {
                var file = ResolveFile(pack, prefix);
                Assert.IsTrue(file != null, $"{effectId}：模板必须存在（否则这条是假绿）");
                var tmpl = JzWmFixture.Load(pack, file);
                EffectData e = null;
                foreach (var x in tmpl.EffectDataList) if (x.EffectId == effectId) e = x;
                Assert.IsNotNull(e, $"{effectId} 必须存在");
                Assert.IsNotNull(e.PrereqSpec, $"{effectId}：有条件 ⇒ 必须走结构化 `PrereqSpec`（文本字段不参与运行期重判）");
                if (kind.HasValue)
                    Assert.AreEqual(kind.Value, e.PrereqSpec.Kind, $"{effectId}：前提种类");
                Assert.IsTrue((e.ContinuousEffect ?? "").Contains(text) || (e.CardText ?? "").Contains(text),
                    $"{effectId}：卡文口径「{text}」必须落在声明上");
            }
        }

        /// <summary>按前缀在包目录里找真实卡文件名（找不到返回 null，由调用方跳过而不是断言失败）。</summary>
        private static string ResolveFile(string pack, string uidPrefix)
        {
            foreach (var f in Godot.DirAccess.GetFilesAt($"res://Cards/Data/PlayerCards/{pack}/"))
            {
                var name = f.ToString();
                if (name.EndsWith(".remap")) continue;
                if (name.StartsWith(uidPrefix) && name.EndsWith(".tres"))
                    return name.Substring(0, name.Length - 5);
            }
            return null;
        }
    }
}
