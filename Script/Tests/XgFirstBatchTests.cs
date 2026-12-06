using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【XG 首批·2026-11-17】XG 包前九张的**前缀词条门控**与新原语 `PrereqSpec.AnyOf`。
    ///
    /// 这个套件守两件事：
    ///  ① **NP53 的"或"组合**：`ContinuousPrereqSpec.AnyOf` 非空时按"任一成立"判，
    ///     空数组/全 null ⇒ **不满足**（fail-closed）。XG036「若位于荒野、山脉或已毁灭的地区」
    ///     必须是**一条**效果（拆成三条会让同时满足两个条件的卡叠出两个［黑眼］）。
    ///  ② **前缀词条的门控方向**：`【隐秘】X` / `【暴露】X` 只在秘社有该标志时成立，
    ///     标志加上即生效、撤掉即失效（NP42 之后读取侧已读 `PrereqSpec`，本套件守**卡侧声明对不对**）。
    ///
    /// 反向验证（已实测）：把 XG002 的 `PrereqSpec` 删掉 ⇒ `TestXg002_…` 的红断言变绿、绿断言变红；
    /// 把 `AnyOf` 分支改成"恒 true" ⇒ `TestNp53_空或组合fail_closed` 转红。
    /// </summary>
    public class XgFirstBatchTests : TestRunner
    {
        private const string XgDir = "res://Cards/Data/PlayerCards/XG/";

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261117 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(2);
            return game;
        }

        private static PlayerCardData Load(string name)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(XgDir + name + ".tres");
            if (tmpl != null) CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        /// <summary>把一张真实模板的卡放进地区并注册持续效果（进场路径）。</summary>
        private static CardInstance OnField(GameInitializer game, PlayerCardData tmpl, int playerId = 1)
        {
            var card = game.CardManager.CreateCardInstance(tmpl, playerId);
            game.ZoneManager.MoveToArea(card, game.AreaManager.GetOrderedAreaUids()[0], playerId);
            EffectEngine.Instance.RegisterPersistent(card);
            return card;
        }

        private static EffectData Find(PlayerCardData tmpl, string keyword)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
            {
                if (e == null || e.ContinuousGrants == null) continue;
                foreach (var g in e.ContinuousGrants)
                    if (g != null && g.Kind == "Keyword" && g.Value == keyword) return e;
            }
            return null;
        }

        // ==================== ① NP53：AnyOf ====================

        /// <summary>"或"里有一条成立 ⇒ 整条成立（授予量只取本效果，不叠加）。</summary>
        public void TestNp53_或组合任一成立即成立()
        {
            var game = NewGame();
            var tmpl = Load("XG036_baoliudilieren");
            var card = OnField(game, tmpl);

            // 子前提①必然不成立（不存在的地区子类别）；子前提②成立（本卡确实是"人类"）。
            var spec = new ContinuousPrereqSpec
            {
                AnyOf = new Array<ContinuousPrereqSpec>
                {
                    new ContinuousPrereqSpec { Kind = PrereqKind.AreaHasSubCategory, Param = "绝不存在的地区类别" },
                    new ContinuousPrereqSpec { Kind = PrereqKind.ControlsSubCategoryCharacter, Param = "人类" },
                },
            };
            var probe = new EffectData { PrereqSpec = spec };
            Assert.IsTrue(EffectEngine.Instance.EvaluatePrereq(card, probe),
                "「不存在 or 操控人类」⇒ 应成立（取或，不是取与）");
        }

        /// <summary>空数组 ⇒ 不满足（fail-closed：没填好不能当成"无条件"）。</summary>
        public void TestNp53_空或组合fail_closed()
        {
            var game = NewGame();
            var card = OnField(game, Load("XG036_baoliudilieren"));

            var empty = new EffectData
            {
                PrereqSpec = new ContinuousPrereqSpec { AnyOf = new Array<ContinuousPrereqSpec>() },
            };
            Assert.IsFalse(EffectEngine.Instance.EvaluatePrereq(card, empty),
                "AnyOf 为空数组 ⇒ 判不满足（不是无条件）");

            var allNull = new EffectData
            {
                PrereqSpec = new ContinuousPrereqSpec
                {
                    AnyOf = new Array<ContinuousPrereqSpec> { null, null },
                },
            };
            Assert.IsFalse(EffectEngine.Instance.EvaluatePrereq(card, allNull),
                "AnyOf 全是 null ⇒ 判不满足");
        }

        // ==================== ② XG036 保留地猎人 ====================

        [Scenario("SCN-XG036-LIVE-AREA-PREREQ")]
        public void TestXg036_真实毁灭和移动自动重算黑眼且多前提只给一次()
        {
            var game = BtFixture.Game();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var plain = areas.FindAll(uid => !game.AreaManager.AreaHasSubCategory(uid, "荒野")
                && !game.AreaManager.AreaHasSubCategory(uid, "山脉"));
            Assert.IsTrue(plain.Count >= 2, "需要两处没有荒野和山脉的地区作开关对照");
            string start = plain[0], dest = plain[1];
            var card = game.CardManager.CreateCardInstance(Load("XG036_baoliudilieren"), 1);
            game.ZoneManager.MoveToArea(card, start, 1);
            Assert.AreEqual(0, IconCountRule.CountOnCard(card, "黑眼"));
            Assert.IsTrue(game.AreaManager.AddDestroyMark(start));
            Assert.AreEqual(1, IconCountRule.CountOnCard(card, "黑眼"));
            game.ZoneManager.MoveToArea(card, dest, 1);
            Assert.AreEqual(0, IconCountRule.CountOnCard(card, "黑眼"));
            game.AreaManager.GetAreaInstance(dest).Grant("SubCategory", "山脉", 1);
            game.ZoneManager.MoveToArea(card, start, 1);
            game.ZoneManager.MoveToArea(card, dest, 1);
            Assert.AreEqual(1, IconCountRule.CountOnCard(card, "黑眼"));
            Assert.IsTrue(game.AreaManager.AddDestroyMark(dest));
            Assert.AreEqual(1, IconCountRule.CountOnCard(card, "黑眼"), "山脉与毁灭同时满足只授予一次");
        }

        /// <summary>公开/非资产是手牌期无条件词条；［黑眼］要等地区满足"荒野/山脉/已毁灭"之一。</summary>
        public void TestXg036_公开非资产与黑眼条件()
        {
            var tmpl = Load("XG036_baoliudilieren");
            Assert.IsTrue(tmpl.HasUnconditionalInherentKeyword("公开"), "公开是无条件印刷词条");
            Assert.IsTrue(tmpl.HasUnconditionalInherentKeyword("非资产"), "非资产是无条件印刷词条");
            Assert.IsNull(Find(tmpl, "黑眼"), "［黑眼］不是关键词，不在 ContinuousGrants 的 Keyword 通道里");

            var game = NewGame();
            var card = OnField(game, tmpl);
            string area = card.ZoneDetailId;
            Assert.IsFalse(game.AreaManager.IsAreaDestroyed(area), "前提地区一开始没被毁灭");
            Assert.AreEqual(0, IconCountRule.CountOnCard(card, "黑眼"),
                "地区既非荒野/山脉也未毁灭 ⇒ 不给［黑眼］");

            // 毁灭本卡所在地区 ⇒ 三个判据中的"已毁灭"成立 ⇒ 当场获得一个［黑眼］
            Assert.IsTrue(game.AreaManager.AddDestroyMark(area), "给该地区放毁灭标志");
            EffectEngine.Instance.RegisterPersistent(card);
            Assert.AreEqual(1, IconCountRule.CountOnCard(card, "黑眼"),
                "地区已毁灭 ⇒ 获得［黑眼］（且只有 1 个：三判据是「或」，不叠加）");
        }

        // ==================== ③ XG011 阴魂术士 ====================

        /// <summary>【隐秘】灵体两态 ＋ 三档现身袭击各自的门槛（1/2/3 个【隐秘】）。
        /// 用户 2026-11-17 裁定：这是**最多三次独立的袭击1**，不是一条按数量缩放的袭击3 ⇒
        /// 每条都必须 `StrikeAmount==1` 且**三条独立效果**（合并成一条就是错的）。</summary>
        public void TestXg011_灵体与三档袭击()
        {
            var tmpl = Load("XG011_yinhunshushi");
            var strikes = 0;
            var thresholds = new System.Collections.Generic.List<int>();
            foreach (var e in tmpl.EffectDataList)
            {
                if (e == null || !e.IsStrike) continue;
                strikes++;
                Assert.AreEqual(EffectTiming.UncoverTrigger, e.Timing, "袭击走现身触发");
                Assert.AreEqual(1, e.StrikeAmount, "每次都是**袭击1**（独立触发，不合并点数）");
                var p = e.Condition?.Param ?? "";
                thresholds.Add(int.Parse(p.Split(',')[1]));
            }
            Assert.AreEqual(3, strikes, "三句条件 ⇒ 三次独立触发（最多三次袭击1）");
            thresholds.Sort();
            Assert.AreEqual("1,2,3", string.Join(",", thresholds), "三档门槛分别是 1/2/3 个【隐秘】");

            var game = NewGame();
            var card = OnField(game, tmpl);
            Assert.IsFalse(card.HasActiveKeyword("灵体"), "没有【隐秘】⇒ 不是灵体");
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 1);
            Assert.IsTrue(card.HasActiveKeyword("灵体"), "有【隐秘】⇒ 灵体成立");
        }

        // ==================== ④ 前缀门控（领袖/机动/撤回/声望） ====================

        /// <summary>XG002【暴露】领袖：无【暴露】不是领袖，加了【暴露】才是。</summary>
        public void TestXg002_暴露领袖门控()
        {
            var game = NewGame();
            var card = OnField(game, Load("XG002_wuxiadesuofeiya"));
            Assert.IsFalse(card.HasActiveKeyword(LeaderRule.Keyword), "秘社没有【暴露】⇒ 不是领袖");
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Exposed, 1);
            Assert.IsTrue(card.HasActiveKeyword(LeaderRule.Keyword), "有【暴露】⇒ 领袖成立");
            CouncilMarks.Remove(game.ZoneManager, game.CardManager, 1, CouncilMarks.Exposed, 1);
            Assert.IsFalse(card.HasActiveKeyword(LeaderRule.Keyword), "撤掉【暴露】⇒ 立刻失去领袖");
        }

        /// <summary>XG018【暴露】机动：机动是运行期授予的关键字，同样吃前提。</summary>
        public void TestXg018_暴露机动门控()
        {
            var game = NewGame();
            var card = OnField(game, Load("XG018_oumigaxiaojie"));
            Assert.IsFalse(card.HasActiveKeyword("机动"), "秘社没有【暴露】⇒ 没有机动");
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Exposed, 1);
            Assert.IsTrue(card.HasActiveKeyword("机动"), "有【暴露】⇒ 机动成立");
        }

        /// <summary>XG031：灵体**无条件**（前缀位没写【隐秘】），撤回要【隐秘】。</summary>
        public void TestXg031_灵体无条件与隐秘撤回()
        {
            var game = NewGame();
            var card = OnField(game, Load("XG031_mizhicuimilakuiya"));
            Assert.IsTrue(card.HasActiveKeyword("灵体"), "灵体无条件（别照抄 XG011 那张的门控）");
            Assert.IsTrue(card.HasActiveKeyword("混乱"), "混乱无条件");
            Assert.IsFalse(card.HasActiveKeyword("撤回"), "没有【隐秘】⇒ 没有撤回");
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 1);
            Assert.IsTrue(card.HasActiveKeyword("撤回"), "有【隐秘】⇒ 撤回成立");
        }

        /// <summary>XG039【隐秘】声望：声望角色计数/触发都以该门控为准。</summary>
        public void TestXg039_隐秘声望门控()
        {
            var game = NewGame();
            var card = OnField(game, Load("XG039_zhuchanggeshou"));
            Assert.IsFalse(card.HasActiveKeyword("声望"), "没有【隐秘】⇒ 不是声望角色");
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 1);
            Assert.IsTrue(card.HasActiveKeyword("声望"), "有【隐秘】⇒ 声望成立");
        }

        // ==================== ⑤ 结构守门（附属类的登记形态） ====================

        /// <summary>
        /// XG048 是**结附于本方秘社**的附属：传闻吃【隐秘】、非资产吃【暴露】。
        /// 这里只守"声明形态"（两条都带 `CouncilMark` 前提），行为侧等 `NP62` 把
        /// "附属的进场触发"核完再补端到端。
        /// </summary>
        public void TestXg048_传闻与非资产的标志前提()
        {
            var tmpl = Load("XG048_tielongquanjisaichang");
            var famous = Find(tmpl, "传闻");
            var nonAsset = Find(tmpl, "非资产");
            Assert.IsNotNull(famous, "传闻以关键字授予方式声明");
            Assert.IsNotNull(nonAsset, "非资产以关键字授予方式声明");
            Assert.AreEqual(PrereqKind.CouncilMark, famous.PrereqSpec.Kind, "传闻吃秘社标志");
            Assert.AreEqual(CouncilMarks.Secret, famous.PrereqSpec.Param, "传闻＝【隐秘】");
            Assert.AreEqual(PrereqKind.CouncilMark, nonAsset.PrereqSpec.Kind, "非资产吃秘社标志");
            Assert.AreEqual(CouncilMarks.Exposed, nonAsset.PrereqSpec.Param, "非资产＝【暴露】（A7 同口径）");
        }
    }
}
