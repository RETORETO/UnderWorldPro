using System.Collections.Generic;
using Script.Data.Effects;
using Script.Enums;
using Script.Net;

namespace Script.Tests
{
    /// <summary>
    /// BQ（变迁）已接线卡牌的决策窗声明。
    /// 覆盖：`BQ001, BQ002, BQ003, BQ004, BQ005, BQ006, BQ010, BQ011, BQ012, BQ013, BQ014, BQ015, BQ017, BQ018, BQ020, BQ021,
    ///       BQ022, BQ027, BQ029, BQ030, BQ031, BQ032, BQ035, BQ036, BQ037, BQ039, BQ040, BQ042, BQ053, BQ054, BQ061, BQ064, BQ068,
    ///       BQ072, BQ073, BQ074, BQ075, BQ077, BQ078, BQ080, BQ083, BQ084, BQ087, BQ089, BQ090, BQ091, BQ092, BQ093, BQ094, BQ096,
    ///       BQ097, BQ101, BQ102, BQ103, BQ104, BQ105, BQ108, BQ110`。
    /// 每条期望的 `EffectId` 与 `Timing` 严格对应各卡脚本声明，满足 `ChoiceSpecTable.ValidateSelfConsistency()`
    /// 与 `ChoiceSpecAuditTests` 静态审计；未经网关实测协议窗型的条目按纪律将 `Kind` 留 `null` 并写明 `Note`。
    /// </summary>
    public static class ChoiceSpecsBq
    {
        private static ChoiceExpectation E(string id, EffectTiming? timing, ChoiceRequest.Kind? kind, string note,
            bool optional = false)
            => new ChoiceExpectation
            {
                EffectId = id,
                Timing = timing,
                Kind = kind,
                Note = note,
                Optional = optional,
                CloseReason = ChoiceCloseReason.Answered,
            };

        private static ChoiceExpectation ClientPick(TargetKind target, string note,
            string effectId = null, EffectTiming? timing = null, bool optional = false)
            => new ChoiceExpectation
            {
                EffectId = effectId,
                Timing = timing,
                Kind = null,
                ClientTargetPick = true,
                ClientTarget = target,
                Optional = optional,
                CloseReason = ChoiceCloseReason.Answered,
                Note = note,
            };

        private static ChoiceSpec S(string id, params ChoiceExpectation[] expectations)
            => new ChoiceSpec
            {
                CardId = id,
                HasChoiceWindow = true,
                Expectations = new List<ChoiceExpectation>(expectations),
            };

        private static ChoiceSpec NoWindow(string id, string reason)
            => new ChoiceSpec
            {
                CardId = id,
                HasChoiceWindow = false,
                NoWindowReason = reason,
            };

        public static IEnumerable<ChoiceSpec> Build()
        {
            yield return S("BQ033",
                E(null, null, ChoiceRequest.Kind.SelectActivationCost,
                    "打出或付费现身时选择一张本方秘社上的精神锚点洗回拥有者牌库。"),
                E("BQ033_2_EnterRandomDiscard", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectPlayer,
                    "进场触发选目标玩家，弃牌由规则随机决定。"));

            yield return S("BQ034",
                E("BQ034_2_ShownInSecretDuelDrinksWithTarget", EffectTiming.OnSecretDuelEnded, ChoiceRequest.Kind.SelectTarget,
                    "本卡实际参与展示后选择目标本方吸血鬼。"),
                E("BQ034_2_ShownInSecretDuelDrinksWithTarget", EffectTiming.OnSecretDuelEnded, ChoiceRequest.Kind.SelectHandCards,
                    "结算时为所选本方吸血鬼选择一张鲜血。", optional: true),
                E("BQ034_3_EnterDrinkBlood", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectHandCards,
                    "进场触发结算时可选择一张鲜血结附于本卡。", optional: true),
                E("BQ034_4_SacrificeAttachmentToTerminateTargetingCard", EffectTiming.OnBecomeTarget, ChoiceRequest.Kind.SelectZoneCard,
                    "可选择牺牲被指定角色上的一个本方附属，终止原敌方卡牌。", optional: true));

            yield return S("BQ038",
                ClientPick(TargetKind.Council, "打出附属时选择本方秘社。"),
                E("BQ038_2_DrinkOnEachFriendlyStrike", EffectTiming.OnStrikeStacked, ChoiceRequest.Kind.SelectHandCards,
                    "每次本方角色的袭击实际入栈后，可为其选择一张鲜血。", optional: true));

            yield return S("BQ041",
                ClientPick(TargetKind.Area, "打出附属时选择要结附的地区。"),
                E("BQ041_2_LocalBloodAttachmentUnlessEnemyPays", EffectTiming.OnAttached, ChoiceRequest.Kind.SelectPlayer,
                    "鲜血实际结附本地区本方角色时选择目标敌方玩家。"),
                E("BQ041_2_LocalBloodAttachmentUnlessEnemyPays", EffectTiming.OnAttached, ChoiceRequest.Kind.ForceChoice,
                    "目标敌方玩家选择是否实付两费。"),
                E("BQ041_2_LocalBloodAttachmentUnlessEnemyPays", EffectTiming.OnAttached, ChoiceRequest.Kind.SelectHandCard,
                    "目标未付费时从自己的手牌选择弃一张。"));

            yield return S("BQ070",
                E("BQ070_2_EnterTransferFriendlyCouncilSeal", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectTarget,
                    "进场时选择本方秘社上的一张封印牌。"),
                E("BQ070_3_QuickShuffleSpiritAnchorAndFlicker", EffectTiming.CharacterActivated, null,
                    "快速发动选择本方秘社上的精神锚点作为代价，现有实测由权威发动入口传入。"));

            yield return S("BQ071",
                ClientPick(TargetKind.Character, "牺牲发动前指定场上角色并锁定对象版本。",
                    "BQ071_2_SacrificeToReturnOneTargetWhenItDies", EffectTiming.CharacterActivated));

            yield return S("BQ081",
                E("BQ081_3_GraveyardCharacterThenDestroyAttachment", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectTarget,
                    "本方墓地有角色牌且场上有合法附属时，先指定要消灭的附属。"),
                E("BQ081_3_GraveyardCharacterThenDestroyAttachment", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectZoneCard,
                    "结算时选择一张本方墓地角色置于牌库底。"));

            yield return S("BQ082",
                E("BQ082_2_EnterDuelPlusTwoThenReviveIfWon", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectZoneCard,
                    "本方墓地有非学者角色牌时，在入栈前指定其中一张。"),
                E("BQ082_2_EnterDuelPlusTwoThenReviveIfWon", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectHandCard,
                    "双方各自选择本次隐秘对抗的展示牌。"),
                E("BQ082_2_EnterDuelPlusTwoThenReviveIfWon", EffectTiming.EnterTrigger, ChoiceRequest.Kind.ForceChoice,
                    "隐秘对抗获胜方选择要放置的秘社标志。"));

            yield return S("BQ047",
                E("BQ047_3_DestroyAreaAndSacrificeAssetsForDoomsdayClock", EffectTiming.EnterTrigger,
                    ChoiceRequest.Kind.SelectHandCards, "只有本方为末日钟时，先手起每席一次选四张或不足时全选，然后本席同时牺牲。"));

            yield return S("BQ117",
                E("BQ117_1_TapResearchAttachmentsAndGenerateZombies", EffectTiming.EnterTrigger,
                    ChoiceRequest.Kind.SelectTarget, "进场触发在入栈前选定生成行尸的目标地区。"),
                E("BQ117_1_TapResearchAttachmentsAndGenerateZombies", EffectTiming.EnterTrigger,
                    ChoiceRequest.Kind.SelectHandCards, "结算可选零个或多个本方研究附属横置。", optional: true),
                E("BQ117_2_WinPlacePowerPerFriendlyUndeadAtTarget", EffectTiming.AreaWinTrigger,
                    ChoiceRequest.Kind.SelectTarget, "赢取触发在入栈前选择计数与放置势力的同一个目标地区。"));

            yield return S("BQ056",
                E("BQ056_2_FriendlyCoreEnterLockAndCurb", EffectTiming.EnterTriggerOther,
                    ChoiceRequest.Kind.SelectTarget, "本方实际核心进场后，锁定目标角色或暗藏者。"));

            yield return S("BQ058",
                E("BQ058_1_SearchRevealTaskToHand", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectDeckCard,
                    "从本方牌库选择一张任务，公开展示后置于手中。"),
                E("BQ058_2_WinAreaCanMoveCoreInsteadOfDeckBottom", EffectTiming.OnAreaWon, ChoiceRequest.Kind.SelectTarget,
                    "赢取核心所在地区时，可以选择一个相邻地区供核心移动。", optional: true));

            yield return S("BQ065",
                E(null, null, ChoiceRequest.Kind.SelectEffectMode, "正面或秘密打出，秘密模式要求本方秘社有隐秘标志。"),
                E("BQ065_4_AdvanceToPrintedCoreCostAndPlaceWithOptionalShield", EffectTiming.OnMarkerPlaced,
                    ChoiceRequest.Kind.SelectTarget, "跨过当前核心印刷费用阈值，入栈前选择放置地区。"),
                E("BQ065_4_AdvanceToPrintedCoreCostAndPlaceWithOptionalShield", EffectTiming.OnMarkerPlaced,
                    ChoiceRequest.Kind.ForceChoice, "实际放置核心后才选择是否放置护盾。", optional: true));

            yield return S("BQ113",
                E("BQ113_3_DuelAndOptionalCoreMove", EffectTiming.EnterTrigger,
                    ChoiceRequest.Kind.SelectHandCard, "进场隐秘对抗双方展示牌。"),
                E("BQ113_3_DuelAndOptionalCoreMove", EffectTiming.EnterTrigger,
                    ChoiceRequest.Kind.ForceChoice, "隐秘对抗奖励及可选移动场上核心。"),
                E("BQ113_4b_ScoredSecretDuelWinInvokesCore", EffectTiming.ContinuousDirect,
                    ChoiceRequest.Kind.ForceChoice, "计分区的本方胜后能力可直接选择发动核心。", optional: true));

            yield return S("BQ115",
                E("BQ115_3_InvokeCoreAndOptionalMove", EffectTiming.EnterTrigger,
                    ChoiceRequest.Kind.ForceChoice, "进场发动核心后可移动场上核心。", optional: true),
                E("BQ115_4_ScoredCoreInvocationMayDraw", EffectTiming.ContinuousDirect,
                    ChoiceRequest.Kind.ForceChoice, "计分区能力在本方核心发动时可直接抓一张牌。", optional: true));

            yield return S("BQ050",
                E("BQ050_4_DamageCharacterAndDestroyEnemyCouncilAttachment", EffectTiming.OnSorceryCast,
                    ChoiceRequest.Kind.SelectEffectMode, "声明时选择一至两项，可以完成选择或取消整个宣告。"),
                E("BQ050_4_DamageCharacterAndDestroyEnemyCouncilAttachment", EffectTiming.OnSorceryCast,
                    ChoiceRequest.Kind.SelectTarget, "在付费入堆叠前确认每一项的合法目标。"));

            yield return S("BQ116",
                E("BQ116_2_InvokeCoreAndOptionalMove", EffectTiming.EnterTrigger, ChoiceRequest.Kind.ForceChoice,
                    "结算核心能力后，若本方核心在场可选择将其移动到该任务地区。", optional: true));

            yield return S("BQ019",
                ClientPick(TargetKind.Character, "快速打出时指定本方角色。",
                    "BQ019_2_BarrierAndAttachedCharacterDestructionProtection", EffectTiming.OnSorceryCast),
                E("BQ019_3_MysticGambit2", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectHandCard,
                    "手牌行动真实支付两费并弃置本卡后，双方各选择一张展示牌。"),
                E("BQ019_3_MysticGambit2", EffectTiming.CharacterActivated, ChoiceRequest.Kind.ForceChoice,
                    "隐秘对抗的胜者选择奖励。"));

            yield return S("BQ112",
                E("BQ112_3_DrawAndOptionalMoveCore", EffectTiming.EnterTrigger, ChoiceRequest.Kind.ForceChoice,
                    "核心已在场时，可以将其移动到刚进场的任务地区。", optional: true),
                E("BQ112_4_WinRenownPlaceCoreAtFirstAndShield", EffectTiming.AreaWinTrigger, ChoiceRequest.Kind.ForceChoice,
                    "赢取时若核心在核心区，可选择将其放置于地区一。", optional: true));

            yield return S("BQ114",
                E("BQ114_3_RenownAndOptionalMoveCore", EffectTiming.EnterTrigger, ChoiceRequest.Kind.ForceChoice,
                    "获得名誉后若核心在场，可选择将其移动到刚进场的任务地区。", optional: true));

            yield return S("BQ052",
                ClientPick(TargetKind.Council, "打出时选择本方秘社结附。"),
                E("BQ052_4_SacrificeThreeTentaclesToPlaceCore", EffectTiming.AttachmentActivated, ChoiceRequest.Kind.SelectActivationCost,
                    "发动前选定恰好三个本方触手角色作为牺牲代价。"));

            yield return S("BQ066",
                ClientPick(TargetKind.Council, "打出时只可结附本方秘社。"),
                E("BQ066_2_SearchAndDeployTask", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectDeckCard,
                    "从本方牌库选择一张可放置的任务牌，直接放置为任务地区。"));

            yield return S("BQ060",
                E("BQ060_2_CoreCommandModes", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectEffectMode,
                    "快速打出前选择三种模式之一。"),
                E("BQ060_2_CoreCommandModes", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectTarget,
                    "生成触手模式在入栈前选择目标地区。"),
                E("BQ060_2_CoreCommandModes", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectHandCard,
                    "隐秘对抗模式由双方选择展示牌。"),
                E("BQ060_2_CoreCommandModes", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.ForceChoice,
                    "若隐秘对抗分出胜者，由胜者选择奖励。"));

            yield return S("BQ067",
                ClientPick(TargetKind.Council, "实卡打出只允许结附于本方秘社。"));

            yield return S("BQ049",
                E("BQ049_1_CoreCommandModes", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectEffectMode,
                    "打出前选择要结算的命令模式。"),
                E("BQ049_1_CoreCommandModes", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectTarget,
                    "牺牲分支在结算中指定本方角色，生成分支在入栈前指定一个地区。"));

            yield return S("BQ062",
                E("BQ062_1_CoreCommandModes", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectEffectMode,
                    "打出前选择要结算的命令模式。"),
                E("BQ062_1_CoreCommandModes", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectTarget,
                    "第一项指定本方在场核心或触手，第二项指定角色或暗藏者。"),
                E("BQ062_1_CoreCommandModes", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.Prediction,
                    "第一项放置黑眼后预测二。"),
                E("BQ062_1_CoreCommandModes", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectHandCard,
                    "第三项隐秘对抗由双方选展示牌。"),
                E("BQ062_1_CoreCommandModes", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.ForceChoice,
                    "若隐秘对抗分出胜者，由胜者选择奖励。"));

            yield return S("BQ109",
                E("BQ109_1_CoreCommandModes", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectEffectMode,
                    "打出前选择要结算的命令模式。"),
                E("BQ109_1_CoreCommandModes", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectTarget,
                    "移动分支选择地区，放势力标志分支仅选择任务地区。"));

            yield return S("BQ063",
                E("BQ063_2_CoreCommandModes", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectEffectMode,
                    "打出并付费前选择三种模式之一；第三种在入栈时锁定要发动两次的核心能力。"));

            yield return S("BQ107",
                E("BQ107_2_ReplaceSeatedCore", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectZoneCard,
                    "核心在核心区时从游戏外选择另一张修格斯角色替换。", optional: true),
                E("BQ107_3_PayRenownWhenCoreInvoked", EffectTiming.OnCoreAbilityInvoked, ChoiceRequest.Kind.ForceChoice,
                    "本方发动核心能力时，可选择支付一点名誉再结算抓牌。", optional: true));

            yield return S("BQ043",
                E("BQ043_1_SearchTaskToTop", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectDeckCard,
                    "进场触发从自己的牌库中选择真实任务牌，洗牌后展示并置顶。"));
            yield return S("BQ046",
                E("BQ046_2_CorePredict3", EffectTiming.CoreAbility, ChoiceRequest.Kind.Prediction,
                    "其他牌发动本方莫佳娜的【核心】能力时，选定席位分配牌库顶三张牌。"));
            yield return S("BQ048",
                E("BQ048_1_CoreCommandModes", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectEffectMode,
                    "打出时选择重置、伤害或发动【核心】中的一项。"),
                E("BQ048_1_CoreCommandModes", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectTarget,
                    "伤害分支选择位于本方核心角色或本方触手所在地区的角色。"));

            // BQ001 脑叶专家：持续隐秘对抗按本方秘社封印「精神锚点」数 +X；现身从手牌选【星】领域牌封印至本方秘社然后抓 1
            yield return S("BQ001",
                E("BQ001_2_UncoverSealStarAndDraw", EffectTiming.UncoverTrigger, ChoiceRequest.Kind.SelectHandCard,
                    "现身触发后从手牌选择一张【星】领域牌封印在本方秘社上，然后抓一张牌（BqThirdBatchTests 实测 SelectHandCard）。",
                    optional: false));

            // BQ002 敏锐的猫头鹰：持续【隐秘】获［白眼］；神秘学博弈2（手牌行动2弃置本卡进行隐秘对抗）
            yield return S("BQ002",
                E("BQ002_2_MysticGambit2", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectHandCard,
                    "神秘学博弈2：支付 2 费并从手牌弃置本卡后，隐秘对抗双方分别秘密选择展示牌（MysticGambitBatchTests 实测 SelectHandCard）。"),
                E("BQ002_2_MysticGambit2", EffectTiming.CharacterActivated, ChoiceRequest.Kind.ForceChoice,
                    "隐秘对抗获胜方二选一选择对抗奖励（MysticGambitBatchTests 实测 ForceChoice）。"));

            // BQ003 领航员：法术触发自动封印牌库顶；进场检索名为「精神锚点」的牌展示洗牌置顶
            yield return S("BQ003",
                E("BQ003_2_SearchSpiritAnchorToTop", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectDeckCard,
                    "进场触发从牌库中检索名为「精神锚点」的牌，展示后洗牌置顶（BqFirstBatchATests 实测 SelectDeckCard）。",
                    optional: true));

            // BQ004 奇兽设计师：本方梦境进场时，从手牌选一张【星】领域牌封印在本方秘社上，然后抓一张牌
            yield return S("BQ004",
                E("BQ004_1_SealStarAndDrawOnDreamEnter", EffectTiming.EnterTriggerOther, ChoiceRequest.Kind.SelectHandCard,
                    "本方梦境进场触发后，从手牌选择一张【星】领域牌封印在本方秘社上（BqFirstBatchATests 实测 SelectHandCard）。",
                    optional: true));

            // BQ005 多重梦境迷宫：非资产；本方秘社被封印牌时自动重置自身；快速行动横置目标角色、附属或资产
            yield return S("BQ005",
                E("BQ005_3_QuickTapAnyPermanent", EffectTiming.CharacterActivated, null,
                    "快速行动横置自身前选定目标角色、附属或资产（Kind=Character, KindAlt=Attachment, SpecAlt=Asset）；行为用例由 ActivateAbility 直传目标，协议窗型待网关用例确认。"));

            // BQ006 梦境塑造师：【隐秘】灵体；现身触发选目标地区，再从牌库检索费用<=X的梦境角色牌进该地区
            yield return S("BQ006",
                E("BQ006_2_UncoverSearchDreamToArea", EffectTiming.UncoverTrigger, ChoiceRequest.Kind.SelectTarget,
                    "现身触发入栈前选择目标地区（BqFirstBatchATests 实测 SelectTarget）。"),
                E("BQ006_2_UncoverSearchDreamToArea", EffectTiming.UncoverTrigger, ChoiceRequest.Kind.SelectDeckCard,
                    "结算时从牌库检索印刷费用小于或等于本方秘社封印牌数的梦境角色牌置入所选地区（BqFirstBatchATests 实测 SelectDeckCard）。",
                    optional: true));

            yield return S("BQ008",
                E("BQ008_4_FriendlyMageEntersSealsTappedCharacter", EffectTiming.EnterTriggerOther,
                    ChoiceRequest.Kind.SelectTarget, "本方法师进场时选择目标已横置角色，结算时封印在本方秘社。", optional: true));

            yield return S("BQ009",
                E("BQ009_3_WhenSealedOnOwnCouncil", EffectTiming.OnSealed, ChoiceRequest.Kind.SelectEffectMode,
                    "封印在本方秘社时可选择遏制1、预测1或放弃。", optional: true),
                E("BQ009_3_WhenSealedOnOwnCouncil", EffectTiming.OnSealed, ChoiceRequest.Kind.CurbMarks,
                    "若选遏制且对手有超过一个势力标志，由对手选择移除地区。"),
                E("BQ009_3_WhenSealedOnOwnCouncil", EffectTiming.OnSealed, ChoiceRequest.Kind.Prediction,
                    "若选预测，显示本方牌库顶牌，由本方选择保留或置底。"));

            // BQ010 读心术：隐秘+2 结束后有【黄】自封印至本方秘社；【暴露】非资产；行动检视目标玩家手牌+抓1；被封印至本方秘社触发检视目标玩家手牌
            yield return S("BQ010",
                E("BQ010_3_InspectHandAndDraw", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.InspectCards,
                    "打出指定目标玩家后下发 InspectCards 检视其手牌，随后独立抓一张牌（BqThirdBatchTests 实测 InspectCards）。"),
                E("BQ010_4_OnSealedFriendlyCouncilInspectHand", EffectTiming.OnSealed, ChoiceRequest.Kind.SelectPlayer,
                    "读心术被封印在本方秘社上时，入栈前选择目标玩家（BqThirdBatchTests 实测 SelectPlayer）。"),
                E("BQ010_4_OnSealedFriendlyCouncilInspectHand", EffectTiming.OnSealed, ChoiceRequest.Kind.InspectCards,
                    "结算时下发 InspectCards 检视所选目标玩家手牌（BqThirdBatchTests 实测 InspectCards）。"));

            // BQ011 藏于深层意识：行动检索 1 张（有【隐秘】改 3 张）牌封印在本方秘社上并洗牌；神秘学博弈2
            yield return S("BQ011",
                E("BQ011_1_SearchDeckSealOnCouncil", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectDeckCard,
                    "从本方牌库寻找 1 张（本方秘社有【隐秘】时改为 3 张）任意牌封印在本方秘社上然后洗牌（MysticGambitBatchTests 实测 SelectDeckCard）。"),
                E("BQ011_2_MysticGambit2", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectHandCard,
                    "神秘学博弈2：事务卡在手牌支付 2 费并弃置本卡后，隐秘对抗双方分别秘密选择展示牌（MysticGambitBatchTests 实测 SelectHandCard）。"),
                E("BQ011_2_MysticGambit2", EffectTiming.CharacterActivated, ChoiceRequest.Kind.ForceChoice,
                    "隐秘对抗获胜方二选一选择对抗奖励（MysticGambitBatchTests 实测 ForceChoice）。"));

            // BQ012 水镜占卜：行动在本方秘社放置 1 个卜卦标志，随后按最新卜卦标志总数 X 预测 X 并抓 X
            yield return S("BQ012",
                E("BQ012_1_DivinationPredictAndDraw", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.Prediction,
                    "放置卜卦标志后按最新数量 X 下发 Prediction 预测 X，随后抓 X 张牌（BqThirdBatchTests 实测 Prediction）。"));

            // BQ013 召现雷霆：额外费用横置任意数量本方法师减费 + 行动选目标地区先伤已横置角色4再横置未横置角色
            yield return S("BQ013",
                ClientPick(TargetKind.Area,
                    "打出时选择目标地区（TargetRules=Area），顺序群体两段均不再另弹决策窗。",
                    effectId: "BQ013_1_DamageTappedAndTapUntappedInArea",
                    timing: EffectTiming.OnSorceryCast),
                E("BQ013_1_DamageTappedAndTapUntappedInArea", EffectTiming.OnSorceryCast, null,
                    "额外费用可选横置任意数量本方法师角色各减 1 费（TapAnySubCategory）；行为用例直传 extraRevealUids，协议窗型待网关用例确认。",
                    optional: true));

            // BQ014 心灵拓扑学：非资产 + 动态减费 + 行动抓三张后选一张手牌封印在本方秘社上
            yield return S("BQ014",
                E("BQ014_2_DrawThreeThenSealHand", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectHandCard,
                    "抓三张牌后，从手牌选择一张封印在本方秘社上（BqFirstBatchATests 实测 SelectHandCard）。"));

            yield return S("BQ015",
                E(null, null, ChoiceRequest.Kind.SelectTriggerOrder,
                    "被效果从手牌或牌库置入墓地时，使用传闻的可选排序窗。", optional: true),
                E(null, null, ChoiceRequest.Kind.SelectTarget,
                    "接受传闻触发后选择一个角色为封印宿主；事务本身的整库封印无选择窗。"));

            // BQ017 星野葵：进场无【暴露】选本方墓地装备或武器附属固定结附于自身；快速行动1横置自身并获屏障至回合结束
            yield return S("BQ017",
                E("BQ017_1_EnterAttachEquipFromGraveyard", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectZoneCard,
                    "若本方秘社无【暴露】，进场触发入栈前从本方墓地选定目标装备或武器附属牌，结算时直接结附于星野葵（不另选宿主；BqFourthBatchATests 实测 SelectZoneCard）。",
                    optional: true));

            // BQ018 仲夏欢宴：灵体 + 威名 + 进场若本方秘社封印有「精神锚点」则目标灵体角色获得［白刀］［黑刀］和屏障直到回合结束
            yield return S("BQ018",
                E("BQ018_3_EnterBuffSpiritIfAnchorSealed", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectTarget,
                    "若本方秘社封印有「精神锚点」，进场触发入栈前选择目标灵体角色（含自身；BqThirdBatchTests 实测 SelectTarget）。"));

            // BQ020 夜巡：【暴露】非资产；快速行动将目标本方暗藏者移至相邻地区并抓 1；神秘学博弈2
            yield return S("BQ020",
                ClientPick(TargetKind.Covert,
                    "打出时指定目标本方暗藏者（TargetKind.Covert + Friendly）。",
                    effectId: "BQ020_2_QuickMoveCovertAdjacentAndDraw",
                    timing: EffectTiming.OnSorceryCast),
                E("BQ020_2_QuickMoveCovertAdjacentAndDraw", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectTarget,
                    "结算时强制选择移动到的相邻地区，随后抓一张牌（MysticGambitBatchTests 实测 SelectTarget）。"),
                E("BQ020_3_MysticGambit2", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectHandCard,
                    "神秘学博弈2：事务卡在手牌支付 2 费并弃置本卡后，隐秘对抗双方分别秘密选择展示牌（MysticGambitBatchTests 实测 SelectHandCard）。"),
                E("BQ020_3_MysticGambit2", EffectTiming.CharacterActivated, ChoiceRequest.Kind.ForceChoice,
                    "隐秘对抗获胜方二选一选择对抗奖励（MysticGambitBatchTests 实测 ForceChoice）。"));

            // BQ021 获取装备：非资产 + 行动检索装备/武器/状态附属牌展示置手
            yield return S("BQ021",
                E("BQ021_2_SearchEquipmentWeaponOrStatus", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectDeckCard,
                    "从牌库检索装备、武器或状态附属牌展示后置入手牌并洗牌（BqFirstBatchATests 实测 SelectDeckCard）。",
                    optional: true));

            // BQ022 合金指虎：结附目标人类或吸血鬼角色；回收与持续授予宿主［黑刀］均无决策窗
            yield return S("BQ022",
                ClientPick(TargetKind.Character,
                    "打出时结附于目标人类或吸血鬼角色（TargetRules=Character+CurrentSubCategory 人类|吸血鬼），回收触发与持续授予宿主均无决策窗。"));

            yield return S("BQ023",
                ClientPick(TargetKind.Council, "打出时结附于本方秘社。"),
                E("BQ023_3_SearchEquipmentOrWeapon", EffectTiming.AttachmentActivated, ChoiceRequest.Kind.SelectDeckCard,
                    "付费横置后从本方牌库选择一张装备或武器附属。"),
                E("BQ023_3_SearchEquipmentOrWeapon", EffectTiming.AttachmentActivated, ChoiceRequest.Kind.InspectCards,
                    "双方确认公开展示后，选择的牌移到持有者手中并洗牌。"));

            yield return S("BQ024",
                ClientPick(TargetKind.Character, "打出时只可结附人类或吸血鬼角色。"));

            yield return S("BQ025",
                ClientPick(TargetKind.Character, "打出时选择结附角色。"),
                E("BQ025_2_RevealAndReattachAfterHostDeath", EffectTiming.OnCardDied, ChoiceRequest.Kind.InspectCards,
                    "宿主死亡触发结算时，双方确认展示到第一张角色为止的牌。"));

            yield return S("BQ026",
                E("BQ026_2_Maneuver", EffectTiming.ManeuverTrigger, ChoiceRequest.Kind.SelectTarget,
                    "未结附时机动可选另一地区。", optional: true),
                E("BQ026_4_AttachToLocalVampire", EffectTiming.OnMove, ChoiceRequest.Kind.SelectTarget,
                    "进入地区时可选该地区的目标吸血鬼角色结附。", optional: true));

            yield return S("BQ059",
                E("BQ059_4_RecruitByPrintedCost", EffectTiming.CharacterActivated, ChoiceRequest.Kind.NumberInput,
                    "入堆叠前选择支付的费用；取消不横置。", optional: true),
                E("BQ059_4_RecruitByPrintedCost", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectDeckCard,
                    "按支付金额筛出同印刷费用的士兵、工程师或机械角色，并在本地区放置。"));

            // BQ030 裁定官：当附属结附于本方角色上时触发抓一张牌
            yield return NoWindow("BQ030",
                "当附属结附于本方角色上时触发固定抓一张牌，不产生选目标或结算决策窗。");

            // BQ035 幽冥骑士：固有机动 + 固有威名 + 两条按宿主附属筛选的吸血鬼持续光环
            yield return S("BQ035",
                E("BQ035_1b_Maneuver", EffectTiming.ManeuverTrigger, null,
                    "固有机动在对抗前优先权窗口可选选择目标地区移动（协议窗型沿用通用机动通道，本批未单独实测机动窗）；威名与两条持续光环均无决策窗。",
                    optional: true));

            // BQ036 菲尼克斯：现身顶 6 寻任意数量装备/武器/状态附属展示置手；行动1牺牲结附于本方角色的附属发起 +2 隐秘对抗
            yield return S("BQ036",
                E("BQ036_1_UncoverSearchTop6Attachments", EffectTiming.UncoverTrigger, ChoiceRequest.Kind.SelectDeckCard,
                    "现身触发自牌库顶 6 张中任选 0～N 张装备、武器或状态附属牌展示后置入手牌并洗牌（BqFourthBatchATests 实测 SelectDeckCard）。",
                    optional: true),
                E("BQ036_2_ActionSacrificeAttachedForDuel", EffectTiming.CharacterActivated, null,
                    "行动1 发动前选择牺牲 1 个结附于本方角色上的本方附属（CardCost）；行为用例由 ActivateAbility 直传代价牌，协议窗型待网关用例确认。"),
                E("BQ036_2_ActionSacrificeAttachedForDuel", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectHandCard,
                    "隐秘对抗双方分别选择展示牌，本方本次对抗获得 +2（BqFourthBatchATests 实测 SelectHandCard）。"),
                E("BQ036_2_ActionSacrificeAttachedForDuel", EffectTiming.CharacterActivated, ChoiceRequest.Kind.ForceChoice,
                    "隐秘对抗获胜方二选一选择对抗奖励（BqFourthBatchATests 实测 ForceChoice）。"));

            yield return S("BQ039",
                ClientPick(TargetKind.Character, "打出恫吓之瞳时选择一个正面角色。"),
                E("BQ039_2_DiscardOnHostCombatWin", EffectTiming.OnCombatWon, ChoiceRequest.Kind.SelectPlayer,
                    "宿主参与本方获胜的战斗对抗后，入堆叠前由附属操控者指定敌方玩家。"),
                E("BQ039_2_DiscardOnHostCombatWin", EffectTiming.OnCombatWon, ChoiceRequest.Kind.SelectHandCard,
                    "结算中由被指定的敌方玩家从自己的手牌选择一张弃置。"),
                E("BQ039_3_MysticGambit2", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectHandCard,
                    "神秘学博弈的双方分别秘密选择要展示的手牌。"),
                E("BQ039_3_MysticGambit2", EffectTiming.CharacterActivated, ChoiceRequest.Kind.ForceChoice,
                    "隐秘对抗获胜者领取对抗奖励。"));

            // BQ040 鲜血：结附目标吸血鬼角色；持续授予宿主 +1 防御力与［黑刀］
            yield return S("BQ040",
                ClientPick(TargetKind.Character,
                    "打出时结附于目标吸血鬼角色（TargetRules=Character+CurrentSubCategory 吸血鬼），服务端复检当前子类别。"));

            // BQ042 矛盾体：【隐秘】灵体 + 时间标志1 + 行动移除自身时间标志消灭本地区或秘社上的目标附属
            yield return S("BQ042",
                E("BQ042_3_RemoveTimeMarkerDestroyAttachment", EffectTiming.CharacterActivated, null,
                    "行动发动前选定目标结附于本地区或任一方秘社上的附属（SelfOnly 移除自身 1 枚时间标志）；行为用例由 ActivateAbility 直传目标，协议窗型待网关用例确认。"));

            yield return S("BQ044",
                E("BQ044_1_OwnSacrificePayThenEnemySacrifice", EffectTiming.OnCardDied, ChoiceRequest.Kind.ForceChoice,
                    "本方牺牲角色后选择是否支付扣除失控减免的费用，降为零时仍可拒绝。", optional: true),
                E("BQ044_1_OwnSacrificePayThenEnemySacrifice", EffectTiming.OnCardDied, ChoiceRequest.Kind.SelectTarget,
                    "由敌方玩家选择其本方一个角色或附属并牺牲。"),
                E("BQ044_2_CoreSacrificeDrawCurb", EffectTiming.CoreAbility, ChoiceRequest.Kind.SelectTarget,
                    "调用核心时由本方选择一个本方角色牺牲。"));

            yield return S("BQ045",
                E("BQ045_2_TapTentacleDestroyLockedAndRenown", EffectTiming.CharacterActivated, ChoiceRequest.Kind.FieldMultiPick,
                    "宣告带锁定标志的合法目标后，从本方未横置触手角色中选择支付横置费用。"),
                E("BQ045_3_CoreLockAndCurb", EffectTiming.CoreAbility, ChoiceRequest.Kind.SelectTarget,
                    "调用核心时在全场选择一个角色或暗藏者放置锁定标志。"));

            // BQ053 老看守：公开 + 护卫1 + 进场/离场均自动从本方秘社移除 1 个失控标志
            yield return NoWindow("BQ053",
                "公开与护卫1为常驻能力，进场触发与离场触发均固定从本方秘社移除 1 个失控标志，不产生额外决策窗。");

            // BQ054 沙地特种兵：进场横置本地区目标暗藏者；手牌弃置触发给全场目标角色或暗藏者放锁定标志
            yield return S("BQ054",
                E("BQ054_1_EnterTapLocalCovert", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectTarget,
                    "进场触发入栈前选择本地区目标暗藏者（BqFirstBatchATests 实测 SelectTarget）。"),
                E("BQ054_2_HandDiscardPlaceLockMarker", EffectTiming.OnDiscard, ChoiceRequest.Kind.SelectTarget,
                    "手牌弃置触发入栈前选择全场任意地区目标角色或暗藏者（BqFirstBatchATests 实测 SelectTarget）。",
                    optional: true));

            // BQ061 钻研故纸堆：行动将本方墓地中的目标计划、任务或命令牌置于手中
            yield return S("BQ061",
                ClientPick(TargetKind.Graveyard,
                    "打出时指定本方墓地中的目标计划、任务或命令牌（TargetKind.Graveyard + SpecAlt 类别:任务）。",
                    effectId: "BQ061_1_ReturnPlanQuestOrOrderFromGraveyard",
                    timing: EffectTiming.OnSorceryCast));

            // BQ064 提取样本：隐秘+4 + 行动移除本方秘社全部失控标志并按实际移除数抓等量牌
            yield return NoWindow("BQ064",
                "隐秘+4 为非效果分值；行动效果固定移除本方秘社全部失控标志并按实际移除数抓等量牌，不产生决策窗。");

            // BQ068 易洛魁遗族祭司：本方角色（含自身）死亡预测 1；快速行动横置并将本方墓地一张角色牌置底
            yield return S("BQ068",
                E("BQ068_1_PredictOnFriendlyCharacterDied", EffectTiming.OnCardDied, ChoiceRequest.Kind.Prediction,
                    "本方角色（含自身）死亡触发预测 1（BqFirstBatchATests 实测 Prediction）。"),
                E("BQ068_2_QuickTapGraveToBottomDuelBonus", EffectTiming.CharacterActivated, null,
                    "快速行动发动代价选择本方墓地 1 张角色牌置于牌库底（CardCost）；行为用例由 ActivateAbility 直传代价牌，协议窗型待网关用例确认。"));

            // BQ072 卢锡安博士：进场隐秘对抗（白/黑+2）；结束步骤若本回合赢得隐秘对抗从顶 5 搜研究附属或圣甲虫产业附属结附本地区
            yield return S("BQ072",
                E("BQ072_1_EnterSecretDuelWhiteBlackBonus2", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectHandCard,
                    "进场触发发起隐秘对抗，双方分别秘密选择展示牌（本方展示的【白】或【黑】牌获得 +2；BqSecondBatchReadyTests 实测 SelectHandCard）。"),
                E("BQ072_1_EnterSecretDuelWhiteBlackBonus2", EffectTiming.EnterTrigger, ChoiceRequest.Kind.ForceChoice,
                    "隐秘对抗获胜方二选一选择对抗奖励（BqSecondBatchReadyTests 实测 ForceChoice）。"),
                E("BQ072_2_EndStepSearchResearchOrScarabAttachArea", EffectTiming.OnTurnEnded, ChoiceRequest.Kind.SelectDeckCard,
                    "结束步骤触发：若本回合曾赢得隐秘对抗，从牌库顶五张中寻找研究附属牌或副名为圣甲虫产业的附属牌结附于本地区并洗牌（BqSecondBatchReadyTests 实测 SelectDeckCard）。"));

            // BQ073 安宁：【暴露】非资产；只能在行动阶段打出的快速行动，将具［黑刀］或［白刀］目标角色洗入拥有者牌库
            yield return S("BQ073",
                ClientPick(TargetKind.Character,
                    "打出时指定具有［黑刀］或［白刀］能力图标的目标角色（HasAbilityIcon=黑刀,白刀），结算直接洗入拥有者牌库。",
                    effectId: "BQ073_2_QuickActionPhaseShuffleBladeChar",
                    timing: EffectTiming.OnSorceryCast));

            // BQ074 病理探究：【暴露】非资产；行动抓三张牌然后自选弃一张手牌；神秘学博弈2
            yield return S("BQ074",
                E("BQ074_2_Draw3ThenDiscard1", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectHandCard,
                    "抓三张牌后自选弃置一张手牌（MysticGambitBatchTests 实测 SelectHandCard）。"),
                E("BQ074_3_MysticGambit2", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectHandCard,
                    "神秘学博弈2：事务卡在手牌支付 2 费并弃置本卡后，隐秘对抗双方分别秘密选择展示牌（MysticGambitBatchTests 实测 SelectHandCard）。"),
                E("BQ074_3_MysticGambit2", EffectTiming.CharacterActivated, ChoiceRequest.Kind.ForceChoice,
                    "隐秘对抗获胜方二选一选择对抗奖励（MysticGambitBatchTests 实测 ForceChoice）。"));

            // BQ075 病理化验室：结附目标地区；准备步骤墓地>=7抓1；敌方弃置时可选结附进场于地区一
            yield return S("BQ075",
                ClientPick(TargetKind.Area,
                    "打出时结附于目标地区（TargetRules=Area），准备步骤抓牌与敌方令弃置进场地区一均无额外结算决策窗。"));

            yield return S("BQ076",
                ClientPick(TargetKind.Area, "打出时指定结附地区。"),
                E("BQ076_1_SealCharacterFromGrave", EffectTiming.EnterTriggerOther, ChoiceRequest.Kind.SelectZoneCard,
                    "本方圣甲虫产业附属进场后，从本方墓地选定目标角色牌。"),
                E("BQ076_2_ReplaceDrawWithOwnSeal", EffectTiming.Static, ChoiceRequest.Kind.SelectZoneCard,
                    "抓牌真正执行之前，操控者可选一张封印牌置于手中，或者继续原抓牌。", optional: true));

            // BQ077 近海食人鱼：不能被装备结附 + 水域［黑刀］+ 牌库入墓可选放置进目标水域地区
            yield return S("BQ077",
                E("BQ077_3_EnterWaterAreaFromDeckToGraveyard", EffectTiming.OnEnterGraveyard, ChoiceRequest.Kind.SelectTarget,
                    "从牌库进入本方墓地触发后选择目标水域地区（BqFirstBatchATests 实测 SelectTarget）。",
                    optional: true));

            // BQ078 专业清理员：【暴露】公开 + 进场指定目标玩家磨 4 + 死亡从本方墓地取回「无名尸体」
            yield return S("BQ078",
                E("BQ078_2_EnterMillTargetPlayer4", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectPlayer,
                    "进场触发入栈前选择目标玩家（BqFirstBatchBTests 实测 SelectPlayer）。"),
                E("BQ078_3_DeathReturnUnnamedCorpse", EffectTiming.OnCardDied, null,
                    "自身死亡触发从本方墓地选取一张名为「无名尸体」的牌置于手中；单张直取、多张经网关选牌，协议窗型待多张网关用例确认。"));

            yield return S("BQ079",
                E("BQ079_1_PrepareGraveyardUpkeep", EffectTiming.OnTurnStarted, ChoiceRequest.Kind.SelectZoneCard,
                    "强制触发结算中，可选一张本方墓地牌置底，放弃或未能置底则牺牲自身。", optional: true));

            // BQ080 回收专员：公开 + 撤回 + 进场取本方墓地目标角色牌回手 + 圣甲虫产业附属进场自动潜伏
            yield return S("BQ080",
                E("BQ080_3_EnterReturnGraveyardCharacter", EffectTiming.EnterTrigger, null,
                    "进场触发入栈前从本方墓地选定目标角色牌置于手中（协议窗型待网关行为用例确认）。"));

            // BQ083 索命骷髅：进场触发消灭本地区目标角色（含自身）
            yield return S("BQ083",
                E("BQ083_1_EnterDestroyLocalCharacter", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectTarget,
                    "进场触发入栈前选择本地区目标正面角色（未写「其他」，可指定自身）。"));

            // BQ084 战栗凶灵：非资产 + 灵体 + 进场可选将本方秘社封印区 1 张「精神锚点」洗入其拥有者牌库，若如此做将本方墓地目标角色置入本地区
            yield return S("BQ084",
                E("BQ084_3_EnterShuffleAnchorReanimateLocal", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectZoneCard,
                    "进场触发入栈前从本方墓地选定目标角色牌（BqThirdBatchTests 实测 SelectZoneCard）。"),
                E("BQ084_3_EnterShuffleAnchorReanimateLocal", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectZoneCard,
                    "结算时从本方秘社封印区可选选择 1 张「精神锚点」洗入其拥有者牌库，若如此做将墓地目标角色置入本地区（BqThirdBatchTests 实测 SelectZoneCard）。",
                    optional: true));

            yield return S("BQ086",
                E("BQ086_2_LocalFriendlyDeathEnemySacrifice", EffectTiming.OnCardDied, ChoiceRequest.Kind.SelectPlayer,
                    "入栈前锁定敌方目标玩家。"),
                E("BQ086_2_LocalFriendlyDeathEnemySacrifice", EffectTiming.OnCardDied, ChoiceRequest.Kind.SelectTarget,
                    "受影响的敌方玩家结算时选择牺牲其正面角色或暗藏者。"),
                E("BQ086_3_EnterSealNamedCorpseOnResearch", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectZoneCard,
                    "入栈前从本方墓地选择一张无名尸体。"),
                E("BQ086_3_EnterSealNamedCorpseOnResearch", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectTarget,
                    "第二槽锁定本方研究附属，两槽齐后才入栈。"));

            // BQ087 赫雀瑟，黄金之蛇：【暴露】领袖 + 【隐秘】传闻 + 准备阶段将本方墓地目标角色置入随机地区
            yield return S("BQ087",
                E("BQ087_3_PrepStepReviveToRandomArea", EffectTiming.OnTurnStarted, ChoiceRequest.Kind.SelectZoneCard,
                    "准备阶段触发入栈前从本方墓地选定目标角色牌，结算经本局随机源置入随机地区（BqFourthBatchBTests 实测 SelectZoneCard）。",
                    optional: true));

            yield return S("BQ088",
                E("BQ088_1_MillRaiseZombieAndSealRepeat", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.FieldMultiPick,
                    "打出时同时锁定必选地区及可选的本方圣甲虫产业附属。"),
                E("BQ088_1_MillRaiseZombieAndSealRepeat", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectZoneCard,
                    "每轮磨牌并生成行尸之后，可为同一宿主选择封印本方墓地的无名尸体。", optional: true),
                E("BQ088_1_MillRaiseZombieAndSealRepeat", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.NumberInput,
                    "按本方秘社隐秘标志数量提供额外重复，选结束即停止。", optional: true));

            // BQ089 生化改造手术：非资产 + 行动双槽选择目标地区与本方墓地印刷费用 <=3（有【隐秘】则 <=5）的角色牌进场
            yield return S("BQ089",
                E("BQ089_2_ReviveGraveyardCharacterByHiddenCap", EffectTiming.OnSorceryCast, null,
                    "双槽选择目标地区与本方墓地印刷费用<=3（本方秘社有【隐秘】时<=5）的目标角色牌；行为用例直传槽位选择，协议窗型待网关用例确认。"));

            // BQ090 淘汰弱者：非资产；快速行动消灭印刷费用 <= 3 的目标角色；神秘学博弈2
            yield return S("BQ090",
                ClientPick(TargetKind.Character,
                    "打出时指定印刷费用小于或等于 3 的目标角色（TargetKind.Character + CostAtMost=3），结算直接消灭。",
                    effectId: "BQ090_2_QuickDestroyCostAtMost3",
                    timing: EffectTiming.OnSorceryCast),
                E("BQ090_3_MysticGambit2", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectHandCard,
                    "神秘学博弈2：事务卡在手牌支付 2 费并弃置本卡后，隐秘对抗双方分别秘密选择展示牌（MysticGambitBatchTests 实测 SelectHandCard）。"),
                E("BQ090_3_MysticGambit2", EffectTiming.CharacterActivated, ChoiceRequest.Kind.ForceChoice,
                    "隐秘对抗获胜方二选一选择对抗奖励（MysticGambitBatchTests 实测 ForceChoice）。"));

            // BQ091 废弃收容所：结附目标地区；准备阶段自动磨 1；墓地 >= 7 持续获［黑眼］
            yield return S("BQ091",
                ClientPick(TargetKind.Area,
                    "打出时结附于目标地区（TargetRules=Area），准备阶段磨 1 与墓地门槛持续效果均无决策窗。"));

            yield return S("BQ092",
                ClientPick(TargetKind.Area, "打出巴哈马群岛基金中心时选择结附地区。"),
                E("BQ092_2_TapWithScarabForTemporaryMana", EffectTiming.AttachmentActivated, ChoiceRequest.Kind.SelectZoneCard,
                    "入堆叠前从本方其他未横置的圣甲虫产业附属中选择一张，一并横置。"),
                E("BQ092_3_MysticGambit2", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectHandCard,
                    "神秘学博弈的双方分别秘密选择要展示的手牌。"),
                E("BQ092_3_MysticGambit2", EffectTiming.CharacterActivated, ChoiceRequest.Kind.ForceChoice,
                    "隐秘对抗获胜者领取对抗奖励。"));

            // BQ093 样本陈列室：结附目标地区；本方圣甲虫产业附属进场磨1（含自身）；角色牌封印在本方圣甲虫产业附属上时该附属获［黑眼］至回合结束
            yield return S("BQ093",
                ClientPick(TargetKind.Area,
                    "打出时结附于目标地区（TargetRules=Area），进场磨 1 与角色牌封印授予宿主［黑眼］均无额外结算决策窗。"));

            // BQ094 费格马变量实验室：非资产 + 结附目标地区 + 本地区本方角色死亡强制放势力标志
            yield return S("BQ094",
                ClientPick(TargetKind.Area,
                    "打出时结附于目标地区（TargetRules=Area），强制死亡触发固定在受结附地区放本方势力标志，无结算决策窗。"));

            // BQ096 烈焰宁芙妃卓拉：【隐秘】灵体 + 行动横置并封印本方墓地 2 张牌至本方秘社对本地区具魔法领域图标目标角色打 1 + 秘社封印 >= 7 获 3［白眼］
            yield return S("BQ096",
                E("BQ096_2_ActionTapSealTwoGraveDeal1", EffectTiming.CharacterActivated, null,
                    "行动发动前选定本方墓地 2 张牌封印至本方秘社作代价，并指定本地区具有魔法领域图标的目标角色；行为用例由 ActivateAbility 直传目标与代价牌，协议窗型待网关用例确认。"));

            // BQ097 灰败：非资产 + 【隐秘】灵体 + 秘社封印 >= 7 获［黑眼］［黑星］+ 墓地行动横置未横置本方法师角色自封印至本方秘社并抓 1
            yield return S("BQ097",
                E("BQ097_4_GraveyardActionTapMageSealSelfDraw", EffectTiming.CharacterActivated, null,
                    "墓地行动发动前选定横置一个未横置的本方正面法师角色作代价；行为用例由 ActivateAbility 直传代价牌，协议窗型待网关用例确认。"));

            yield return S("BQ101",
                ClientPick(TargetKind.Character, "打出漩涡体质时选择一个本方正面角色。"),
                E("BQ101_2_OnHostDeathUnsealCharacter", EffectTiming.OnCardDied, ChoiceRequest.Kind.SelectZoneCard,
                    "宿主死亡后的触发结算时，仅向该能力的操控者显示封印在本方秘社上的角色牌候选。", optional: true));

            // BQ102 心理阴影：灵体；快速行动封印 1 张手牌至本方秘社每回合 1 次获［黑刀］［黑星］+1防；神秘学博弈2
            yield return S("BQ102",
                E("BQ102_2_QuickSealHandBuffSelf", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectZoneCard,
                    "快速行动入栈前选择 1 张本方手牌封印在本方秘社上作代价（每回合限 1 次；MysticGambitBatchTests 实测 SelectZoneCard）。"),
                E("BQ102_3_MysticGambit2", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectHandCard,
                    "神秘学博弈2：支付 2 费并从手牌弃置本卡后，隐秘对抗双方分别秘密选择展示牌（MysticGambitBatchTests 实测 SelectHandCard）。"),
                E("BQ102_3_MysticGambit2", EffectTiming.CharacterActivated, ChoiceRequest.Kind.ForceChoice,
                    "隐秘对抗获胜方二选一选择对抗奖励（MysticGambitBatchTests 实测 ForceChoice）。"));

            // BQ103 雪原狼：非资产 + 【隐秘】机动（运行时关键词合成）+ 不能被装备结附 + 现身检索「雪原狼」
            yield return S("BQ103",
                E("BQ103_4_UncoverSearchSnowWolf", EffectTiming.UncoverTrigger, ChoiceRequest.Kind.SelectDeckCard,
                    "现身触发从牌库检索名为「雪原狼」的牌展示置手并洗牌（【隐秘】机动由运行时关键词模板合成）。",
                    optional: true));

            // BQ104 猎头顾问：公开 + 进场检索费用<=3的雇员角色牌展示后暗藏置于本地区
            yield return S("BQ104",
                E("BQ104_2_EnterSearchEmployeeCovert", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectDeckCard,
                    "进场触发从牌库检索印刷费用<=3的雇员角色牌展示后暗藏置于本地区并洗牌。",
                    optional: true));

            // BQ105 精算师爱娃：非资产 + 公开 + 设施/圣甲虫产业附属常驻减费 1
            yield return NoWindow("BQ105",
                "非资产、公开与设施/圣甲虫产业附属常驻减费 1 均为持续规则，不产生决策窗。");

            // BQ108 山火：快速行动每位玩家各牺牲一个附属，并独立遏制 1
            yield return S("BQ108",
                E("BQ108_1_EachSacrificeAttachmentAndCurb1", EffectTiming.OnSorceryCast, null,
                    "每位有附属的玩家依次选择牺牲一个本方附属（无附属者跳过）；协议窗型待独立归因确认。"),
                E("BQ108_1_EachSacrificeAttachmentAndCurb1", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.CurbMarks,
                    "遏制 1 由对手分配移除 1 枚势力标志（BqFirstBatchBTests 实测 CurbMarks）。"));

            // BQ027 血畜：隐秘+2 结束后目标本方吸血鬼饮血1；快速行动牺牲自身目标吸血鬼饮血1
            yield return S("BQ027",
                E("BQ027_2_AfterSecretDuelDrinkBlood", EffectTiming.OnSecretDuelEnded, ChoiceRequest.Kind.SelectTarget,
                    "隐秘对抗结束后（仅本卡作为展示牌参与时），入栈前指定目标本方吸血鬼角色（DrinkBloodBatchATests 实测 SelectTarget）。"),
                E("BQ027_2_AfterSecretDuelDrinkBlood", EffectTiming.OnSecretDuelEnded, ChoiceRequest.Kind.SelectHandCards,
                    "隐秘后置触发结算时从本方墓地/秘社封印区选至多 1 张「鲜血」结附于所选目标本方吸血鬼（DrinkBloodBatchATests 实测 SelectHandCards）。",
                    optional: true),
                E("BQ027_3_QuickSacrificeDrinkBlood", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectHandCards,
                    "快速行动牺牲血畜并指定目标吸血鬼（不限本方，排除自身）后，结算时从本方墓地/秘社封印区选至多 1 张「鲜血」结附（DrinkBloodBatchATests 实测 SelectHandCards）。",
                    optional: true));

            // BQ029 赤鳞近卫：【暴露】非资产 + 袭击1 + 额外费用可支付1 + 进场若付额外费用或有【隐秘】饮血1
            yield return S("BQ029",
                E("BQ029_1b_Strike1", EffectTiming.UncoverTrigger, ChoiceRequest.Kind.SelectTarget,
                    "现身袭击 1：入栈前选择同一地区的目标角色。"),
                E("BQ029_2_EnterDrinkBloodIfExtraOrSecret", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectHandCards,
                    "进场触发（已付额外费用 1 或本方秘社有【隐秘】）：从本方墓地/秘社封印区选至多 1 张「鲜血」结附于赤鳞近卫（DrinkBloodBatchATests 实测 SelectHandCards）。",
                    optional: true));

            // BQ031 雾羽千军：【暴露】非资产 + 袭击1 + 附属结附本方吸血鬼/忍者每回合1次敌方弃1 + 赢隐秘对抗饮血1
            yield return S("BQ031",
                E("BQ031_1b_Strike1", EffectTiming.UncoverTrigger, ChoiceRequest.Kind.SelectTarget,
                    "现身袭击 1：入栈前选择同一地区的目标角色。"),
                E("BQ031_2_OnAttachedDiscardEnemy", EffectTiming.OnAttached, ChoiceRequest.Kind.SelectPlayer,
                    "附属结附于本方吸血鬼或忍者角色时（每回合限 1 次），入栈前选择目标敌方玩家（DrinkBloodBatchATests 实测 SelectPlayer）。"),
                E("BQ031_2_OnAttachedDiscardEnemy", EffectTiming.OnAttached, ChoiceRequest.Kind.SelectHandCard,
                    "结算时由目标敌方玩家自选弃置 1 张手牌（DrinkBloodBatchATests 实测 SelectHandCard）。"),
                E("BQ031_3_OnSecretDuelWonDrinkBlood", EffectTiming.OnSecretDuelWon, ChoiceRequest.Kind.SelectHandCards,
                    "赢得隐秘对抗触发结算时从本方墓地/秘社封印区选至多 1 张「鲜血」结附于雾羽千军（DrinkBloodBatchATests 实测 SelectHandCards）。",
                    optional: true));

            // BQ032 宴会司仪：【暴露】非资产 + 袭击1 + 现身触发饮血2 + 神秘学博弈2
            yield return S("BQ032",
                E("BQ032_1b_Strike1", EffectTiming.UncoverTrigger, ChoiceRequest.Kind.SelectTarget,
                    "现身袭击 1：入栈前选择同一地区的目标角色。"),
                E("BQ032_2_UncoverDrinkBlood2", EffectTiming.UncoverTrigger, ChoiceRequest.Kind.SelectHandCards,
                    "现身触发饮血 2：从本方墓地和/或本方秘社封印区选至多 2 张「鲜血」结附于宴会司仪（DrinkBloodBatchATests 实测 SelectHandCards）。",
                    optional: true),
                E("BQ032_3_MysticGambit2", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectHandCard,
                    "神秘学博弈2：支付 2 费并从手牌弃置本卡后，隐秘对抗双方分别秘密选择展示牌（DrinkBloodBatchATests 实测 SelectHandCard）。"),
                E("BQ032_3_MysticGambit2", EffectTiming.CharacterActivated, ChoiceRequest.Kind.ForceChoice,
                    "隐秘对抗获胜方二选一选择对抗奖励（DrinkBloodBatchATests 实测 ForceChoice）。"));

            // BQ037 穿刺公弗拉德三世：另一本方吸血鬼进场双方各饮血1；行动1私密筛选本方暗藏吸血鬼免付费免忠诚现身（每回合1次）
            yield return S("BQ037",
                E("BQ037_1_OnOtherVampireEnterDrinkBlood", EffectTiming.EnterTriggerOther, ChoiceRequest.Kind.SelectHandCards,
                    "另一本方吸血鬼进场时，依次为该进场角色与弗拉德三世从本方墓地/秘社封印区选至多 1 张「鲜血」结附（串行防重；DrinkBloodBatchATests 实测 SelectHandCards）。",
                    optional: true),
                E("BQ037_2_UncoverFriendlyCovertVampire", EffectTiming.CharacterActivated, ChoiceRequest.Kind.ForceChoice,
                    "行动1（每回合 1 次）：仅向本方私密筛选正面为吸血鬼角色的本方暗藏者作目标，结算由发动者确认是否免付费及忠诚现身。",
                    optional: true));

            yield return S("BQ028",
                E("BQ028_2_InspectAndDiscardAttachment", EffectTiming.UncoverTrigger, ChoiceRequest.Kind.SelectPlayer,
                    "现身触发入栈前指定一名玩家，包含自己。"),
                E("BQ028_2_InspectAndDiscardAttachment", EffectTiming.UncoverTrigger, ChoiceRequest.Kind.InspectCards,
                    "选对手时先私下检视该玩家全部手牌。"),
                E("BQ028_2_InspectAndDiscardAttachment", EffectTiming.UncoverTrigger, ChoiceRequest.Kind.SelectHandCard,
                    "随后由触发操控者选择其中一张附属弃置，可以放弃。", optional: true));

            yield return S("BQ057",
                E("BQ057_3_DrawUnlessEnemyPays", EffectTiming.OnCardPlayed, ChoiceRequest.Kind.ForceChoice,
                    "敌方打出者有足够费用时，先决定是否支付 2。"),
                E("BQ057_3_DrawUnlessEnemyPays", EffectTiming.OnCardPlayed, ChoiceRequest.Kind.ForceChoice,
                    "敌方未支付时，由皮特操控者另行决定是否抓牌。"),
                E("BQ057_4_AssetEntry", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectTarget,
                    "从资产区发动时先选择目标地区。取消选择不扣名誉点。", optional: true));

            yield return S("BQ007",
                E("BQ007_4_SealOwnShownCard", EffectTiming.OnSecretDuelEnded, ChoiceRequest.Kind.SelectTriggerOrder,
                    "与同一次隐秘对抗产生的普通触发共同排序；选择放弃后仍执行展示牌的正常归位。", optional: true));

            yield return S("BQ069",
                E("BQ069_3_ProtectFriendlyCharacter", EffectTiming.CharacterActivated, ChoiceRequest.Kind.ForceChoice,
                    "费用支付前选择精确堆叠条目；只列以本方角色为目标的卡牌或能力，可以取消。", optional: true));

            yield return S("BQ106",
                E("BQ106_3a_SpellShield", EffectTiming.OnCardPlayed, ChoiceRequest.Kind.SelectTarget,
                    "本方法术打出后选择本方角色或暗藏者。"),
                E("BQ106_3b_DuelShield", EffectTiming.OnSecretDuelWon, ChoiceRequest.Kind.SelectTarget,
                    "本方赢得隐秘对抗后选择本方角色或暗藏者。"));

            // BQ110 M16步枪：结附目标角色；回收与持续授予宿主均自动结算
            yield return S("BQ110",
                ClientPick(TargetKind.Character,
                    "打出时结附于目标角色（TargetRules=Character），回收触发与持续授予宿主均无决策窗。"));

            yield return S("BQ111",
                ClientPick(TargetKind.Character, "打出时选择目标人类角色。回收与授予的死亡磨牌走普通触发排序。"));
        }
    }
}
