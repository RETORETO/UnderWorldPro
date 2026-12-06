using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【传闻·2026-11-09 用户口径】关键词「传闻」的行为：
    /// 「触发效果：带传闻的卡**被效果从手牌或卡组丢弃进墓地**时触发，以场上一个角色为目标，
    ///   墓地这张卡封印到该角色身上。」
    ///
    /// 落点（三条一起才成立，任缺一条都是静默跑错）：
    ///  ① 时机 `OnEnterGraveyard`，触点 `ZoneManager.MoveToGraveyard`（进墓地唯一出口）
    ///     ⇒ 弃置 / 磨牌 / 搬运 全覆盖，不必给每个动作打补丁；
    ///  ② **来源区门禁** `EffectData.EnterGraveyardFromZones = "手牌,牌库"`，判据取
    ///     `TriggerContext.PreviousZone`（`MoveToGraveyard` 在改区之前抓的快照）。
    ///     只判 `CurrentZone`/`SourceZoneAtTrigger` 是错的——触发那一刻它必然已在墓地，判定永远成立；
    ///  ③ 主体 `Seal{"自身","目标"}`：把墓地里的这张牌**取出**并封印到所选角色上（不是"复制一张"）。
    ///
    /// 传闻是**卡面固有**关键词（卡面写"传闻"三个字即生效），所以走 `KeywordEffects` 的关键词触发模板，
    /// 由 `TriggerRegistry` 的"固有关键词"通道合成，不需要 14 张卡各写一遍同样的效果数据。
    /// </summary>
    public class FamousKeywordTests : TestRunner
    {
        // ==================== 装配 ====================

        private static GameInitializer NewGame(int areas = 2)
        {
            var game = new GameInitializer { DebugSeed = 20261109 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            game.TurnManager.SetTriggerView(new EnterAllTriggerView());
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            game.TurnManager.PriorityPlayerId = 1;
            return game;
        }

        /// <summary>带「传闻」关键词的探针（关键词＝卡面固有的 `ContinuousGrants`，与真实卡同构）。</summary>
        private static PlayerCardData FamousProbe(string uid, bool withFamous = true,
            bool keywordNeedsCovertMark = false)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid,
                CardName = "传闻探针_" + uid,
                Cost = 0,
                CategoryFlag = CardCategory.Character,
                Defense = 1,
            };
            if (withFamous)
            {
                tmpl.EffectDataList.Add(new EffectData
                {
                    EffectId = uid + "_S_Famous",
                    Timing = EffectTiming.Continuous,
                    Scope = ZoneScope.AreaZone,
                    ContinuousPrereq = "常驻",
                    ContinuousEffect = "传闻",
                    ContinuousGrants = new Array<EffectGrant>
                    {
                        new EffectGrant { Kind = "Keyword", Value = FamousKeywordRule.Keyword, Amount = 1 },
                    },
                    Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                    Duration = "常驻",
                    // 【隐秘】传闻：只有本方秘社有【隐秘】标志时这条关键词才成立
                    PrereqSpec = keywordNeedsCovertMark
                        ? new ContinuousPrereqSpec
                        {
                            Kind = PrereqKind.CouncilMark,
                            Param = CouncilMarks.Secret,
                            Amount = 1,
                        }
                        : null,
                });
            }
            tmpl._effectsInjected = true;      // 阻止 EnsureEffects 清空手填的效果
            return tmpl;
        }

        /// <summary>普通角色探针（作为"场上一个角色"的目标）。</summary>
        private static PlayerCardData PlainCharacter(string uid)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid,
                CardName = "目标角色_" + uid,
                Cost = 0,
                CategoryFlag = CardCategory.Character,
                Defense = 1,
            };
            tmpl._effectsInjected = true;
            return tmpl;
        }

        private static void ResolveStackOnce(GameInitializer game)
        {
            for (int i = 0; i < 2 && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
        }

        // ==================== ① 从手牌进墓地 ====================

        /// <summary>手牌里的传闻卡被弃置 ⇒ 触发 ⇒ 该牌**从墓地取出**封印到场上角色上。</summary>
        public void TestFamous_从手牌进墓地时封印到目标角色()
        {
            var game = NewGame();
            string area = game.AreaManager.GetOrderedAreaUids()[0];
            var target = game.CardManager.CreateCardInstance(PlainCharacter("FA_TGT"), 1);
            game.ZoneManager.MoveToArea(target, area, 1);

            var famous = game.CardManager.CreateCardInstance(FamousProbe("FA_HAND"), 1);
            game.ZoneManager.MoveToHand(famous, 1);
            Assert.AreEqual(CardZone.Hand, famous.CurrentZone, "用例前提：传闻卡在手牌");

            // 【S04·2026-12-03】**必须走真实效果入口**：传闻只认"效果造成"的入墓。
            // 旧写法直接 `MoveToGraveyard`（无致因、无结算上下文）＝规则搬运，按新口径不算触发。
            game.TurnManager.DiscardCards(1, new[] { famous }, 1, causePlayerId: 2, byEffect: true);
            Assert.IsFalse(game.StackManager.IsEmpty, "从手牌进墓地必须收集到传闻触发（入堆叠后才谈得上结算）");
            ResolveStackOnce(game);

            Assert.AreEqual(CardZone.SealedZone, famous.CurrentZone,
                "传闻触发结算后，这张牌必须被封印（留在墓地说明触发没收集或 Seal 没落地）");
            Assert.IsTrue(ReferenceEquals(famous.SealedBy, target),
                "封印宿主必须是场上那个角色（取目标窗给的候选）");
        }

        // ==================== ② 从牌库进墓地（磨牌） ====================

        /// <summary>
        /// 牌库里的传闻卡被置入墓地也必须触发。
        /// 这一条守的是"只接了弃牌"的写法——那样磨牌这条路径会静默漏掉，而且没人会发现。
        /// </summary>
        public void TestFamous_从牌库进墓地也触发()
        {
            var game = NewGame();
            string area = game.AreaManager.GetOrderedAreaUids()[0];
            var target = game.CardManager.CreateCardInstance(PlainCharacter("FA_TGT2"), 1);
            game.ZoneManager.MoveToArea(target, area, 1);

            var famous = game.CardManager.CreateCardInstance(FamousProbe("FA_DECK"), 1);
            Assert.AreEqual(CardZone.Deck, famous.CurrentZone, "用例前提：卡在牌库（CreateCardInstance 默认进牌库）");

            // 走真实效果动词（`MillTopToGraveyard`）磨掉牌库顶这一张：牌库路径也要带"效果造成"。
            var millSource = game.CardManager.CreateCardInstance(PlainCharacter("FA_MILL_SRC"), 1);
            game.ZoneManager.MoveToArea(millSource, area, 1);
            game.TurnManager.ReturnCardToDeck(famous, 1, toTop: true);
            game.EffectEngine.ResolveEffect(new Script.Data.Effects.EffectData
            {
                EffectId = "T_FA_MILL", Timing = Script.Data.Effects.EffectTiming.OnSorceryCast,
                Target = new Script.Data.Effects.TargetSpec
                { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Godot.Collections.Array<Script.Data.Effects.EffectAction>
                {
                    new Script.Data.Effects.EffectAction
                    {
                        Verb = Script.Data.Effects.ActionVerb.MillTopToGraveyard,
                        Args = new Godot.Collections.Array<string> { "1", "自己" },
                    },
                },
            }, millSource, null);
            ResolveStackOnce(game);

            Assert.AreEqual(CardZone.SealedZone, famous.CurrentZone,
                "从牌库磨进墓地同样要触发传闻（用户口径：手牌**或卡组**）");
        }

        // ==================== ③ 负例：来源区不匹配 ⇒ 不触发 ====================

        /// <summary>
        /// 场上角色死亡（来源区＝争夺区）**不得**触发传闻。
        /// 若来源区门禁丢了（只判 `OnEnterGraveyard`），全库任何卡进墓地都会走这条触发 ⇒ 范围放大到全库。
        /// </summary>
        public void TestFamous_负例_从场上进墓地不触发()
        {
            var game = NewGame();
            string area = game.AreaManager.GetOrderedAreaUids()[0];
            var target = game.CardManager.CreateCardInstance(PlainCharacter("FA_TGT3"), 1);
            game.ZoneManager.MoveToArea(target, area, 1);

            var famous = game.CardManager.CreateCardInstance(FamousProbe("FA_FIELD"), 1);
            game.ZoneManager.MoveToArea(famous, area, 1);

            game.ZoneManager.MoveToGraveyard(famous, 1);
            ResolveStackOnce(game);

            Assert.AreEqual(CardZone.Graveyard, famous.CurrentZone,
                "从争夺区进墓地不在传闻的来源区清单里（手牌/牌库），必须留在墓地");
            Assert.IsTrue(game.StackManager.IsEmpty, "不该收集任何传闻触发");
        }

        // ==================== ④ 负例：没有传闻的卡 ====================

        /// <summary>没有「传闻」关键词的卡从手牌进墓地必须什么都不发生。</summary>
        public void TestFamous_负例_无传闻关键词不触发()
        {
            var game = NewGame();
            string area = game.AreaManager.GetOrderedAreaUids()[0];
            var target = game.CardManager.CreateCardInstance(PlainCharacter("FA_TGT4"), 1);
            game.ZoneManager.MoveToArea(target, area, 1);

            var plain = game.CardManager.CreateCardInstance(FamousProbe("FA_PLAIN", withFamous: false), 1);
            game.ZoneManager.MoveToHand(plain, 1);
            game.ZoneManager.MoveToGraveyard(plain, 1);
            ResolveStackOnce(game);

            Assert.AreEqual(CardZone.Graveyard, plain.CurrentZone, "没有传闻的卡必须留在墓地");
        }

        // ==================== ⑤ 负例：场上没有角色 ⇒ 不收集 ====================

        /// <summary>
        /// 场上一个角色都没有时，传闻触发**不收集**（进了排序窗却选不出目标，玩家只能干等）。
        /// 与既有 `HasLegalTargetsForTrigger` 口径一致：没有合法目标的效果不得加入触发排序窗口。
        /// </summary>
        public void TestFamous_负例_没有合法目标时不进堆叠()
        {
            var game = NewGame();
            var famous = game.CardManager.CreateCardInstance(FamousProbe("FA_NOTARGET"), 1);
            game.ZoneManager.MoveToHand(famous, 1);

            game.ZoneManager.MoveToGraveyard(famous, 1);
            ResolveStackOnce(game);

            Assert.IsTrue(game.StackManager.IsEmpty, "场上没有角色 ⇒ 传闻没有合法目标 ⇒ 不得入堆叠");
            Assert.AreEqual(CardZone.Graveyard, famous.CurrentZone, "没有目标时这张牌留在墓地");
        }

        // ==================== ⑥ 来源区门禁判据（传闻唯一的区分依据） ====================

        /// <summary>
        /// `EnterGraveyardFromZones = "手牌,牌库"` 的匹配规则：只认 `PreviousZone`。
        /// 这几条是传闻"范围"的全部定义——判据写反/写松（例如落到 `Exiled` 也返回 true，
        /// 或来源区未知时默认放行）都表现为"全库任何卡进墓地都触发"，且不报错。
        /// </summary>
        public void TestFamous_来源区门禁判据()
        {
            var template = KeywordEffects.Famous();
            Assert.IsTrue(FamousKeywordRule.MatchesEnterGraveyardFromZones(
                    template, new TriggerContext { PreviousZone = CardZone.Hand }),
                "从**手牌**进墓地 ⇒ 触发");
            Assert.IsTrue(FamousKeywordRule.MatchesEnterGraveyardFromZones(
                    template, new TriggerContext { PreviousZone = CardZone.Deck }),
                "从**牌库**进墓地 ⇒ 触发");
            Assert.IsFalse(FamousKeywordRule.MatchesEnterGraveyardFromZones(
                    template, new TriggerContext { PreviousZone = CardZone.AreaZone }),
                "从**场上**进墓地 ⇒ 不触发（不在清单里）");
            Assert.IsFalse(FamousKeywordRule.MatchesEnterGraveyardFromZones(
                    template, new TriggerContext { PreviousZone = CardZone.Graveyard }),
                "墓地→墓地 ⇒ 不触发");
            Assert.IsFalse(FamousKeywordRule.MatchesEnterGraveyardFromZones(
                    template, new TriggerContext()),
                "来源区**未知** ⇒ fail-closed（不默认放行）");
        }

        /// <summary>
        /// 模板契约：时机＝进墓地、生效区＝墓地、目标＝场上角色（不限地区）、动作＝封印自身到目标。
        /// 这四项任意一项被改，都会让 14 张传闻卡的语义悄悄变掉（且现有用例可能仍然绿）。
        /// </summary>
        public void TestFamous_模板契约()
        {
            var t = KeywordEffects.Famous();
            Assert.AreEqual(EffectTiming.OnEnterGraveyard, t.Timing, "时机必须是『进入墓地』");
            Assert.AreEqual(ZoneScope.Graveyard, t.Scope, "生效区必须是墓地（否则被『效果只在场上』红线拦掉）");
            Assert.IsTrue(t.CollectOnInherentKeyword, "必须走卡面固有通道（否则 14 张卡要各写一遍）");
            Assert.AreEqual("手牌,牌库", t.EnterGraveyardFromZones, "来源区清单必须是手牌+牌库");
            Assert.AreEqual(TargetKind.Character, t.Target?.Kind, "目标＝场上一个角色");
            Assert.IsTrue(t.Target?.AllAreas == true, "不限制本地区（『场上』任意角色）");
            Assert.IsTrue(t.Actions != null && t.Actions.Count == 1, "只有一条动作：封印自身");
            Assert.AreEqual(ActionVerb.Seal, t.Actions[0].Verb, "动作必须是封印");
            Assert.AreEqual("自身", t.Actions[0].Args[0], "被封印者＝墓地里的这张牌自己");
            Assert.AreEqual("目标", t.Actions[0].Args[1], "封印宿主＝本次选定的角色");
            Assert.IsFalse(t.Forced, "卡文只写『触发』、没有『强制/必须』⇒ 可放弃（2026-11-09 模态口径）");
        }
        // ==================== ⑦ 「【隐秘】传闻」的前提门禁 ====================

        /// <summary>
        /// 卡面「**【隐秘】**传闻」（WM006/016/033/050/066/073…）＝"秘社有【隐秘】标志时才算有这个关键词"。
        ///
        /// 守的是 `HasActiveKeyword`/`HasInherentKeyword` 的已知盲区：它们只看模板里有没有那条授予，
        /// **不看持续条目的前提**（`PrereqSpec=CouncilMark`）⇒ 直接用会让这些卡在没有标志时照样触发，
        /// 多触发一半场合且不报错。判据必须走 `FamousKeywordRule.HasInherentFamous`（复用 `EvaluatePrereq`）。
        /// </summary>
        public void TestFamous_隐秘传闻需要秘社标志()
        {
            // ① 没有【隐秘】标志 ⇒ 不触发
            var game = NewGame();
            string area = game.AreaManager.GetOrderedAreaUids()[0];
            var target = game.CardManager.CreateCardInstance(PlainCharacter("FA_TGT5"), 1);
            game.ZoneManager.MoveToArea(target, area, 1);

            var covert = game.CardManager.CreateCardInstance(
                FamousProbe("FA_COVERT", keywordNeedsCovertMark: true), 1);
            game.ZoneManager.MoveToHand(covert, 1);
            game.TurnManager.DiscardCards(1, new[] { covert }, 1, causePlayerId: 2, byEffect: true);
            ResolveStackOnce(game);

            Assert.AreEqual(CardZone.Graveyard, covert.CurrentZone,
                "秘社没有【隐秘】标志 ⇒ 这张卡的『【隐秘】传闻』不成立，必须留在墓地");

            // ② 有【隐秘】标志 ⇒ 触发并封印
            var game2 = NewGame();
            string area2 = game2.AreaManager.GetOrderedAreaUids()[0];
            var target2 = game2.CardManager.CreateCardInstance(PlainCharacter("FA_TGT6"), 1);
            game2.ZoneManager.MoveToArea(target2, area2, 1);
            var council = CouncilMarks.GetCouncil(game2.ZoneManager, 1);
            Assert.IsNotNull(council, "用例前提：玩家1 有秘社");
            game2.CardManager.AddCounter(council, CouncilMarks.Secret, 1);

            var covert2 = game2.CardManager.CreateCardInstance(
                FamousProbe("FA_COVERT2", keywordNeedsCovertMark: true), 1);
            game2.ZoneManager.MoveToHand(covert2, 1);
            game2.TurnManager.DiscardCards(1, new[] { covert2 }, 1, causePlayerId: 2, byEffect: true);
            ResolveStackOnce(game2);

            Assert.AreEqual(CardZone.SealedZone, covert2.CurrentZone,
                "秘社有【隐秘】标志 ⇒ 『【隐秘】传闻』成立，应封印到目标角色上");
        }

    }
}
