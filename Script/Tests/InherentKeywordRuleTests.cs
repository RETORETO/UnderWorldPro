using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【2026-11-10 用户裁定为 BUG 后落地】卡面固有关键词「此刻是否成立」的判据门禁。
    ///
    /// 守的是一条静默失效：`PlayerCardData.HasInherentKeyword` 只看模板里有没有授予，
    /// 不看 `PrereqSpec`；而「【隐秘】机动」「【暴露】声望」「【隐秘】传闻」是"有标志才成立"。
    /// 用模板级判定会让这些关键词在标志不足时被当成恒有（多触发／多算，且不报错）。
    ///
    /// 负例：把 `InherentKeywordRule.HasActiveInherentKeyword` 里的 `EvaluatePrereq` 检查拆掉，
    /// `TestInherent_带前提的机动在无隐秘标志时不成立` 与 `TestInherent_传闻委托判据` 必须红。
    /// </summary>
    public class InherentKeywordRuleTests : TestRunner
    {
        // ==================== 装配 ====================

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261110 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(2);
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            game.TurnManager.PriorityPlayerId = 1;
            return game;
        }

        /// <summary>卡面固有关键词探针：`Continuous` ＋ `ContinuousGrants{Keyword}` ＋ 可选秘社标志前提。</summary>
        private static PlayerCardData KeywordProbe(string uid, string keyword, bool withPrereq)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid,
                CardName = "固有关键词_" + uid,
                Cost = 0,
                CategoryFlag = CardCategory.Character,
                Defense = 1,
            };
            tmpl.EffectDataList.Add(new EffectData
            {
                EffectId = uid + "_S_Keyword",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = keyword,
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = keyword, Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                PrereqSpec = withPrereq
                    ? new ContinuousPrereqSpec
                    {
                        Kind = PrereqKind.CouncilMark,
                        Param = CouncilMarks.Secret,
                        Amount = 1,
                    }
                    : null,
            });
            tmpl._effectsInjected = true;   // 阻止 EnsureEffects 清空手填的效果
            return tmpl;
        }

        private static CardInstance OnField(GameInitializer game, string uid, string keyword, bool withPrereq)
        {
            var card = game.CardManager.CreateCardInstance(KeywordProbe(uid, keyword, withPrereq), 1);
            game.ZoneManager.MoveToArea(card, game.AreaManager.GetOrderedAreaUids()[0], 1);
            return card;
        }

        // ==================== ① 带前提：无标志不成立 ====================

        /// <summary>【隐秘】机动：秘社没有【隐秘】标志 ⇒ 此刻不提供「机动」。</summary>
        public void TestInherent_带前提的机动在无隐秘标志时不成立()
        {
            var game = NewGame();
            var card = OnField(game, "IK_NO_MARK", "机动", withPrereq: true);

            // 对照：模板级判定仍然只看声明（保持旧口径，不改默认值）
            Assert.IsTrue(card.PlayerTemplate.HasInherentKeyword("机动"),
                "用例前提：模板层只看声明，应恒为 true（本修复不改这个口径）");
            Assert.IsFalse(InherentKeywordRule.HasActiveInherentKeyword(card, "机动", game.EffectEngine),
                "秘社无【隐秘】标志 ⇒ 此刻不得提供「机动」（模板级判定会在这里假绿）");
        }

        /// <summary>同一张卡，秘社补上【隐秘】标志 ⇒ 前提成立、关键词生效。</summary>
        public void TestInherent_补上隐秘标志后机动成立()
        {
            var game = NewGame();
            var card = OnField(game, "IK_WITH_MARK", "机动", withPrereq: true);

            Assert.IsFalse(InherentKeywordRule.HasActiveInherentKeyword(card, "机动", game.EffectEngine),
                "用例前提：加标志前不成立");
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 1);

            Assert.IsTrue(InherentKeywordRule.HasActiveInherentKeyword(card, "机动", game.EffectEngine),
                "秘社有【隐秘】标志 ⇒ 此刻应提供「机动」");
        }

        // ==================== ② 不带前提：行为与旧口径一致 ====================

        /// <summary>无前提的固有关键词恒成立（「加」不是「改」，旧卡路径逐字不动）。</summary>
        public void TestInherent_无前提的固有关键词恒成立()
        {
            var game = NewGame();
            var card = OnField(game, "IK_PLAIN", "声望", withPrereq: false);

            Assert.IsTrue(InherentKeywordRule.HasActiveInherentKeyword(card, "声望", game.EffectEngine),
                "没有 PrereqSpec 的固有关键词应恒成立（与旧行为一致）");
        }

        /// <summary>模板没授予的词恒不成立（别把「有任意授予」当成「有这个词」）。</summary>
        public void TestInherent_未授予的关键词恒不成立()
        {
            var game = NewGame();
            var card = OnField(game, "IK_OTHER", "机动", withPrereq: false);

            Assert.IsFalse(InherentKeywordRule.HasActiveInherentKeyword(card, "声望", game.EffectEngine),
                "模板只授予「机动」⇒ 查「声望」必须 false");
            Assert.IsFalse(InherentKeywordRule.HasActiveInherentKeyword(card, "", game.EffectEngine),
                "空关键词必须 false（fail-closed）");
        }

        // ==================== ③ 传闻委托：旧门禁不因泛化而破 ====================

        /// <summary>
        /// `FamousKeywordRule.HasInherentFamous` 已委托通用判据：结论必须逐项一致，
        /// 否则 `FamousKeywordTests`（8 例）里的【隐秘】传闻门禁会在重构里悄悄退化。
        /// </summary>
        public void TestInherent_传闻委托判据与通用判据一致()
        {
            var game = NewGame();
            var card = OnField(game, "IK_FAMOUS", FamousKeywordRule.Keyword, withPrereq: true);

            Assert.IsFalse(FamousKeywordRule.HasInherentFamous(card, game.EffectEngine),
                "无标志 ⇒ 【隐秘】传闻不成立");
            Assert.IsFalse(InherentKeywordRule.HasActiveInherentKeyword(card, FamousKeywordRule.Keyword, game.EffectEngine),
                "两条入口结论必须一致（无标志）");

            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 1);
            Assert.IsTrue(FamousKeywordRule.HasInherentFamous(card, game.EffectEngine),
                "有标志 ⇒ 【隐秘】传闻成立");
            Assert.IsTrue(InherentKeywordRule.HasActiveInherentKeyword(card, FamousKeywordRule.Keyword, game.EffectEngine),
                "两条入口结论必须一致（有标志）");
        }
    }
}
