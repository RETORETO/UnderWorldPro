using System.Collections.Generic;
using Script.Data.Effects;
using Script.Enums;
using Script.Net;

namespace Script.Tests
{
    /// <summary>
    /// BH（碧血）已接入卡的决策窗声明（仿 `ChoiceSpecsWm` 风格）。
    /// 覆盖：`BH001, BH002, BH003, BH004, BH006, BH007, BH008, BH009, BH010, BH011, BH012, BH013, BH016, BH017, BH018, BH019, BH020, BH030, BH033, BH034, BH035, BH037, BH039, BH040, BH042, BH043, BH045, BH046, BH047, BH050, BH052, BH053, BH055`。
    /// 每条期望的 `EffectId` 与 `Timing` 严格对应各卡脚本声明，满足 `ChoiceSpecTable.ValidateSelfConsistency()`
    /// 与 `ChoiceSpecAuditTests` 静态审计。
    /// </summary>
    public static class ChoiceSpecsBh
    {
        private static ChoiceExpectation E(string id, EffectTiming timing, ChoiceRequest.Kind? kind, string note,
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
            yield return S("BH022",
                E("BH022_2_BarrierForOneCouncilSecret", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectActivationCost,
                    "确认从本方秘社移除一个隐秘标志支付屏障能力的费用。"),
                E("BH022_3_CoreSacrificeThenSecret", EffectTiming.CoreAbility, ChoiceRequest.Kind.SelectTarget,
                    "调用核心时选择本方一个角色牺牲，真正落地后才在本方秘社放置隐秘标志。"));

            yield return S("BH059",
                E("BH059_3_WinRenownDrawAndOptionalCoreToHand", EffectTiming.AreaWinTrigger, ChoiceRequest.Kind.ForceChoice,
                    "赢取触发发放名誉及抓牌后，如果自己的核心仍在核心区，选择是否移回手牌。", optional: true));

            // BH001 虚拟浪游者：固有智谋（本地区放势力标志）+ 进场固定在本地区生成网站指示物附属
            yield return NoWindow("BH001",
                "智谋触发固定于本地区放置本方势力标志，进场触发固定于本地区生成网站指示物附属，均无选目标或结算决策窗。");

            // BH002 天才玛格丽特：固有智谋 + 快速行动3，弃一张牌：按印刷费用终止堆叠中目标卡牌
            yield return S("BH002",
                E("BH002_2_QuickDiscardCounterByCost", EffectTiming.CharacterActivated, null,
                    "快速行动3 发动前指定堆叠中的目标实体卡牌（TargetKind.StackCard）；行为用例由 ActivateAbility 直传目标，协议窗型待网关行为用例确认。"),
                E("BH002_2_QuickDiscardCounterByCost", EffectTiming.CharacterActivated, null,
                    "发动代价从手牌弃置 1 张牌（CardCost：手牌弃置 1 张，用于与目标印刷费用比对）；协议窗型待网关行为用例确认。"));

            // BH003 玛格丽特的能量灌注：快速行动二选一（获得两个［黑刀］或 +2 防御力），再选定目标角色
            yield return S("BH003",
                E("BH003_1_QuickBladesOrDefense", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectEffectMode,
                    "快速打出并付费前选定模式：目标角色获得［黑刀］［黑刀］或 +2 防御力直到回合结束。"),
                E("BH003_1_QuickBladesOrDefense", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectTarget,
                    "选定模式后指定全场任意目标角色（未限阵营与地区）。"));

            // BH004 幻灭实质：快速行动指定堆叠中的目标附属牌并独立预测 2
            yield return S("BH004",
                new ChoiceExpectation
                {
                    EffectId = "BH004_1_TerminateStackAttachmentAndPredict2",
                    Timing = EffectTiming.OnSorceryCast,
                    ClientTargetPick = true,
                    ClientTarget = TargetKind.StackCard,
                    Optional = false,
                    CloseReason = ChoiceCloseReason.Answered,
                    Note = "打出时指定堆叠中正在打出的目标附属牌（筛选 类别:附属）。",
                },
                E("BH004_1_TerminateStackAttachmentAndPredict2", EffectTiming.OnSorceryCast,
                    ChoiceRequest.Kind.Prediction,
                    "独立预测 2（ContinueWithoutLostTarget=true，目标附属离栈时仍照常弹出预测窗）。"));

            // BH006 水晶球：结附目标本方角色；进场触发抓1弃1；持续授予宿主智谋
            yield return S("BH006",
                new ChoiceExpectation
                {
                    ClientTargetPick = true,
                    ClientTarget = TargetKind.Character,
                    Optional = false,
                    CloseReason = ChoiceCloseReason.Answered,
                    Note = "打出时结附于目标本方角色（TargetRules=Character+Friendly），服务端复检阵营与合法性。",
                },
                E("BH006_1_EnterDrawThenDiscard", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectHandCard,
                    "进场触发先抓 1 张牌，然后由控制者从手牌自选弃置 1 张牌。"));

            // BH007 拳击手：公开 + 威名 + 快速行动1（固定自身获［黑刀］）
            yield return NoWindow("BH007", "公开与威名无选目标决策窗；快速行动1固定作用于拳击手自身。");

            // BH008 追踪高手：【先手】机动（运行期关键词合成）+ 敌方移动触发固定作用于事件卡与自身
            yield return NoWindow("BH008",
                "【先手】机动由运行时关键词模板合成（非固定卡级窗），敌方移动触发直接作用于引发移动的事件卡与自身，无选目标决策窗。");

            // BH009 弦琴诗人：非资产 + 进场从牌库顶四张寻角色或装备置手（余牌置墓；本地区有本方威名角色改为至多两张）
            yield return S("BH009",
                E("BH009_2_EnterSearchTop4RestToGrave", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectDeckCard,
                    "进场触发从牌库顶 4 张中检索 1 张（本地区有本方威名角色时改为至多 2 张）角色或装备牌置手，其余置墓（BhSecondBatchTests 实测 SelectDeckCard）。",
                    optional: true));

            // BH013 星野的决意：打出结附目标本方角色；手牌弃置触发从墓地选目标本方角色结附
            yield return S("BH013",
                new ChoiceExpectation
                {
                    ClientTargetPick = true,
                    ClientTarget = TargetKind.Character,
                    Optional = false,
                    CloseReason = ChoiceCloseReason.Answered,
                    Note = "正面打出时结附于目标本方角色，服务端复检阵营与合法性。",
                },
                E("BH013_2_AttachFromGraveOnDiscard", EffectTiming.OnDiscard, ChoiceRequest.Kind.SelectTarget,
                    "从手牌弃置入墓触发后，在入堆叠前指定目标本方角色（可在排序窗放弃触发）。"));

            // BH045 走私船：结附目标地区；进场隐秘对抗；赢得隐秘对抗从本方墓地选角色或附属回手
            yield return S("BH045",
                new ChoiceExpectation
                {
                    ClientTargetPick = true,
                    ClientTarget = TargetKind.Area,
                    Optional = false,
                    CloseReason = ChoiceCloseReason.Answered,
                    Note = "打出时结附于目标地区，服务端复检地区合法性。",
                },
                E("BH045_2_EnterSecretDuelBonus2", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectHandCard,
                    "进场触发发起隐秘对抗，双方分别选择展示牌（本方展示牌获 +2）。"),
                E("BH045_2_EnterSecretDuelBonus2", EffectTiming.EnterTrigger, ChoiceRequest.Kind.ForceChoice,
                    "隐秘对抗获胜方选择对抗奖励。"),
                E("BH045_3_WinDuelRecoverFromGrave", EffectTiming.OnSecretDuelWon, ChoiceRequest.Kind.SelectZoneCard,
                    "本方赢得隐秘对抗时，入堆叠前从本方墓地选定一张目标角色牌或附属牌置于手上。"));

            // BH047 失眠症患者互助组：公开 + 非资产 + 梦境行者常驻减费 1
            yield return NoWindow("BH047", "公开、非资产与【梦境行者】常驻减费 1 均为持续规则，不产生决策窗。");

            yield return NoWindow("BH048", "现身触发只登记略过此回合下一次非抓牌步骤的抓牌，结算不选目标。");

            yield return S("BH049",
                E("BH049_2_DeathRevealAndDistributeDeckTop", EffectTiming.OnCardDied, ChoiceRequest.Kind.SelectTarget,
                    "死亡触发入堆叠之前指定一个目标角色。"),
                E("BH049_2_DeathRevealAndDistributeDeckTop", EffectTiming.OnCardDied, ChoiceRequest.Kind.InspectCards,
                    "展示牌库顶至多三张牌，双方确认后继续。"),
                E("BH049_2_DeathRevealAndDistributeDeckTop", EffectTiming.OnCardDied, ChoiceRequest.Kind.SelectDeckCard,
                    "有多张可分配牌时选择置入手牌和封印的对象，其余牌置入墓地。"));

            // BH052 头狼灰霜：【隐秘】机动（运行时关键词模板合成）+ 不能被装备结附 + 现身生狼 + 狼数缩放
            yield return NoWindow("BH052",
                "【隐秘】机动由运行时关键词模板合成（非固定卡级窗），不能被装备结附、现身生成两只野狼与狼数缩放均自动结算。");

            // BH018 异化鳄龟：隐匿 + 袭击1（现身选本地区目标角色）+ 不能被装备结附 + 持续 + 快速弃「鲜血」潜伏
            yield return S("BH018",
                E("BH018_2_Strike1", EffectTiming.UncoverTrigger, ChoiceRequest.Kind.SelectTarget,
                    "现身触发袭击1：入堆叠前指定本地区目标角色造成 1 点伤害。"),
                E("BH018_5_QuickDiscardBloodLatent", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectZoneCard,
                    "快速行动发动代价：从手牌弃置 1 张卡名精确为「鲜血」的牌（CardCost：手牌弃置 1 张），随后潜伏自身。"));

            yield return S("BH005",
                E("BH005_4_AdvanceTwoTransformEnterDraw", EffectTiming.OnMarkerPlaced, ChoiceRequest.Kind.SelectTarget,
                    "达成推进 2 的强制触发入栈前，选择转变后要进入的一个合法地区。"));

            yield return S("BH015",
                E("BH015_1_BecomeVampireThenDrink", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectHandCards,
                    "变成吸血鬼后，可从自己的墓地及秘社封印区选择至多一张鲜血。", optional: true));

            // BH020 计划：避世密约：结附本方秘社 + 秘密计划 + 可推进 + 快速牺牲达成推进3后选 0～3 个本方角色潜伏
            yield return S("BH020",
                new ChoiceExpectation
                {
                    ClientTargetPick = true,
                    ClientTarget = TargetKind.Council,
                    Optional = false,
                    CloseReason = ChoiceCloseReason.Answered,
                    Note = "打出时结附于本方秘社（秘密计划可正面或背面打出），服务端复检阵营与合法性。",
                },
                E("BH020_3_QuickSacrificeLatentUpTo3", EffectTiming.AttachmentActivated,
                    ChoiceRequest.Kind.FieldMultiPick,
                    "牺牲本计划结算（推进≥3）时，不取目标选择 0～3 个本方正面角色潜伏（允许选 0 个）。",
                    optional: true));

            yield return S("BH023",
                E("BH023_3_PayFourTimeChooseUpToTwo", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectEffectMode,
                    "发动者依次选零到两项，不可重复，可选完成。"),
                E("BH023_3_PayFourTimeChooseUpToTwo", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectActivationCost,
                    "在本方卡牌间分配恰好四个时间标志作为发动代价。"),
                E("BH023_3_PayFourTimeChooseUpToTwo", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectTarget,
                    "选择牺牲资产的分支时，每位拥有可牺牲资产的玩家各选择一个。"));

            yield return S("BH024",
                E("BH024_2_DuelTimeMarkersAndDestroyArea", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectTarget,
                    "宣告时指定一个角色或附属，并指定一个地区。"),
                E("BH024_2_DuelTimeMarkersAndDestroyArea", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectHandCard,
                    "双方各选择一张牌参加隐秘对抗，仅本方展示的红牌获得 +3。"),
                E("BH024_2_DuelTimeMarkersAndDestroyArea", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.ForceChoice,
                    "本次隐秘对抗的胜者选择奖励。"));

            yield return S("BH051",
                E("BH051_1_DuelSearchAndSeal", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectTarget,
                    "宣告时指定一个角色、附属或本方秘社。"),
                E("BH051_1_DuelSearchAndSeal", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectHandCard,
                    "双方各选择一张牌参加隐秘对抗，仅本方展示的星空牌获得 +3。"),
                E("BH051_1_DuelSearchAndSeal", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.ForceChoice,
                    "本次隐秘对抗的胜者选择奖励。"),
                E("BH051_1_DuelSearchAndSeal", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectDeckCard,
                    "从本方牌库顶七张中的一张或两张封印在同一个入堆叠目标上。"));

            yield return S("BH026",
                new ChoiceExpectation
                {
                    ClientTargetPick = true,
                    ClientTarget = TargetKind.Council,
                    CloseReason = ChoiceCloseReason.Answered,
                    Note = "打出时只能指定本方秘社结附。",
                },
                E("BH026_3_RevealTopOptionalEntryThenLatent", EffectTiming.AttachmentActivated, ChoiceRequest.Kind.SelectTarget,
                    "发动时指定目标地区。"),
                E("BH026_3_RevealTopOptionalEntryThenLatent", EffectTiming.AttachmentActivated, ChoiceRequest.Kind.SelectActivationCost,
                    "在本方卡牌间分配恰好两个时间标志作为发动代价。"),
                E("BH026_3_RevealTopOptionalEntryThenLatent", EffectTiming.AttachmentActivated, ChoiceRequest.Kind.InspectCards,
                    "双方确认已公开展示的库顶牌。"),
                E("BH026_3_RevealTopOptionalEntryThenLatent", EffectTiming.AttachmentActivated, ChoiceRequest.Kind.ForceChoice,
                    "展示的是角色牌时，发动者可选择将该牌放置进场。", optional: true));

            yield return S("BH025",
                new ChoiceExpectation
                {
                    ClientTargetPick = true, ClientTarget = TargetKind.Character, CloseReason = ChoiceCloseReason.Answered,
                    Note = "打出时锁定未登记为实际核心的目标角色。",
                });

            yield return S("BH028",
                E("BH028_1_EnterTakeSecretUnlessTargetPays", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectPlayer,
                    "进场触发入栈前选择任一目标玩家。"),
                E("BH028_1_EnterTakeSecretUnlessTargetPays", EffectTiming.EnterTrigger, ChoiceRequest.Kind.ForceChoice,
                    "有两点可用费用时，由入栈目标玩家决定是否支付阻止后续。"));

            yield return S("BH029",
                E("BH029_4_PayRenownInvokeCore", EffectTiming.CharacterActivated, null,
                    "真扣两点名誉后调用选定核心角色的能力，决策随其具体卡面而定。"));

            yield return S("BH031",
                E("BH031_1_UnderwaterOperationModes", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectEffectMode,
                    "宣告时选择核心保护、水域锁定或隐秘对抗。"),
                E("BH031_1_UnderwaterOperationModes", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectHandCard,
                    "隐秘对抗模式中双方各选一张展示牌。"),
                E("BH031_1_UnderwaterOperationModes", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.ForceChoice,
                    "隐秘对抗的胜者选择奖励。"));

            yield return S("BH036",
                E("BH036_3_MysticGambitTapAttachment", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectZoneCard,
                    "宣告博彩行动时选择要横置的本方未横置附属。"),
                E("BH036_3_MysticGambitTapAttachment", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectHandCard,
                    "支付完横置与弃自身后，双方各选一张牌参与隐秘对抗。"),
                E("BH036_3_MysticGambitTapAttachment", EffectTiming.CharacterActivated, ChoiceRequest.Kind.ForceChoice,
                    "隐秘对抗的胜者选择奖励。"));

            yield return S("BH044", new ChoiceExpectation
            {
                ClientTargetPick = true,
                ClientTarget = TargetKind.Character,
                CloseReason = ChoiceCloseReason.Answered,
                Note = "只能从墓地打出，指定一个本方角色或一个本方副名为圣甲虫产业的附属。",
            });

            yield return S("BH056",
                E("BH056_4_EndStepRemoveTimeOrAttachRevealedFacility", EffectTiming.OnTurnEnded, ChoiceRequest.Kind.InspectCards,
                    "没有时间标志时，双方确认从库顶到首张设施附属或全库的公开展示。"),
                E("BH056_4_EndStepRemoveTimeOrAttachRevealedFacility", EffectTiming.OnTurnEnded, ChoiceRequest.Kind.SelectTarget,
                    "展示到设施且有多个合法宿主时，由本方选一个。"));

            yield return S("BH057",
                E("BH057_2_EachPlayerChoosesCharacterCategory", EffectTiming.EnterTrigger, ChoiceRequest.Kind.ForceChoice,
                    "双方各选择一个角色类别。"),
                E("BH057_3_OpponentMayPayToDrawWhenChosenCategoryEnters", EffectTiming.EnterTriggerOther, ChoiceRequest.Kind.NumberInput,
                    "所选类别的角色进场后，其操控者的对手有费用时可以支付一费抓一张。", optional: true));

            // BH030 引咎辞职：快速行动指定目标敌方玩家，由其选 1 个操控的角色潜伏，你获得 1 名誉点
            yield return S("BH030",
                new ChoiceExpectation
                {
                    EffectId = "BH030_2_QuickEnemyLatentAndGainRenown",
                    Timing = EffectTiming.OnSorceryCast,
                    ClientTargetPick = true,
                    ClientTarget = TargetKind.Player,
                    Optional = false,
                    CloseReason = ChoiceCloseReason.Answered,
                    Note = "打出时指定目标敌方玩家（TargetKind.Player + TargetRestriction.Enemy）。",
                },
                E("BH030_2_QuickEnemyLatentAndGainRenown", EffectTiming.OnSorceryCast,
                    ChoiceRequest.Kind.SelectTarget,
                    "结算时由锁定的目标敌方玩家选择其操控的 1 个正面角色令其潜伏（EachPlayerPick）。"));

            // BH033 物种管控中心：结附于本方秘社；旁观进场强制触发不取目标（TargetIsEventCard）
            yield return S("BH033",
                new ChoiceExpectation
                {
                    ClientTargetPick = true,
                    ClientTarget = TargetKind.Council,
                    Optional = false,
                    CloseReason = ChoiceCloseReason.Answered,
                    Note = "打出时结附于本方秘社（TargetRules=Council+Friendly）；强制进场触发以事件角色为对象，无结算选择窗。",
                });

            // BH034 思维同步仪：结附目标敌方角色；进场触发模式二选一（放锁定+抓1 / 若有锁定则夺控至离场）
            yield return S("BH034",
                new ChoiceExpectation
                {
                    ClientTargetPick = true,
                    ClientTarget = TargetKind.Character,
                    Optional = false,
                    CloseReason = ChoiceCloseReason.Answered,
                    Note = "打出时结附于目标敌方角色（TargetRules=Character+Enemy），夺控后宿主变本方角色不脱落。",
                },
                E("BH034_2_EnterLockDrawOrStealHost", EffectTiming.EnterTrigger,
                    ChoiceRequest.Kind.SelectEffectMode,
                    "进场触发入堆叠前二选一：在所结附角色放锁定标志并抓 1 张，或若其有锁定标志则夺控直至思维同步仪离场。"));

            // BH037 赛伊拉的运势风暴：行动弃掉全部手牌并抓等量，秘社有【隐秘】独立额外抓 1 张
            yield return NoWindow("BH037",
                "行动直接弃掉全部手牌并抓等量牌（秘社有【隐秘】时独立额外抓 1 张），无选目标或选牌决策窗。");

            // BH039 运河畔的流浪儿：秘社每隐秘+1白眼；任意区域进墓且操控圣甲虫产业附属时选目标地区放势力标志
            yield return S("BH039",
                E("BH039_2_OnEnterGraveyardPlacePower", EffectTiming.OnEnterGraveyard,
                    ChoiceRequest.Kind.SelectTarget,
                    "从任意区域进入本方墓地触发，操控副名「圣甲虫产业」本方附属时入堆叠前选择目标地区放置 1 枚本方势力标志。"));

            // BH042 威廉夫妇：声望 + 【隐秘】撤回 + 持续授予本方地区圣甲虫产业附属［黑眼］［黑星］
            yield return NoWindow("BH042",
                "声望触发固定于本地区放置势力标志，【隐秘】撤回与地区圣甲虫产业附属持续光环均为被动规则，不产生决策窗。");

            // BH050 摩登女郎：进场选目标角色/附属/本方秘社 → 展示牌库顶确认 → 可选封印；每封印+1黑眼
            yield return S("BH050",
                E("BH050_1_EnterRevealTopOptionalSeal", EffectTiming.EnterTrigger,
                    ChoiceRequest.Kind.SelectTarget,
                    "进场触发入堆叠前指定目标角色（含自身）、附属或本方秘社。"),
                E("BH050_1_EnterRevealTopOptionalSeal", EffectTiming.EnterTrigger,
                    ChoiceRequest.Kind.InspectCards,
                    "公开展示牌库顶牌并等待双方确认（PauseForConfirm）。"),
                E("BH050_1_EnterRevealTopOptionalSeal", EffectTiming.EnterTrigger,
                    ChoiceRequest.Kind.ForceChoice,
                    "可选动作：由控制者决定是否将展示的牌库顶牌封印到目标上。",
                    optional: true));

            // BH053 晨光熹微：不能被响应的快速行动，群体横置所有暗藏者并本回合禁现身
            yield return NoWindow("BH053",
                "不能被响应的快速行动，直接群体横置全场所有暗藏者并登记本回合全局禁现身时效，无选目标或结算决策窗。");

            // BH010 默契搭档：固有威名 + 独立触发（因本方威名放势力标志时于该地区额外放 1 枚无来源标签势力标志）
            yield return NoWindow("BH010",
                "固有威名与因威名放势力标志独立触发均直接作用于对应地区，无选目标或结算决策窗。");

            // BH011 窥秘灵能者：固有威名 + 因本方威名放势力标志抓 1 + 资产区【心心】本方威名角色光环授［白眼］
            yield return NoWindow("BH011",
                "固有威名、因威名放势力标志抓 1 张与【心心】本方威名角色光环均自动结算，无选目标或结算决策窗。");

            // BH012 夜班员工：结附目标本方暗藏者；持续直结（赢得所结附暗藏者参与的势力对抗时抓 1 张）
            yield return S("BH012",
                new ChoiceExpectation
                {
                    ClientTargetPick = true,
                    ClientTarget = TargetKind.Covert,
                    Optional = false,
                    CloseReason = ChoiceCloseReason.Answered,
                    Note = "打出时结附于目标本方暗藏者（TargetRules=Covert+Friendly）；持续能力引擎级无堆叠直结抓 1 张，无结算决策窗。",
                });

            // BH017 觅血者：隐秘 +2；现身触发从游戏外将两张「鲜血」置于本方墓地
            yield return NoWindow("BH017",
                "现身触发固定按模板从游戏外创建 2 张「鲜血」置入本方墓地，无选目标或结算决策窗。");

            // BH035 看护哈拉和林的乌都干：【暴露】非资产；现身触发从游戏外将一张「无名尸体」置于本方墓地
            yield return NoWindow("BH035",
                "【暴露】非资产为持续规则；现身触发固定按模板从游戏外创建 1 张「无名尸体」置入本方墓地，无选目标或结算决策窗。");

            // BH043 蒂亚戈：固有智谋 + 不能被锁定 + 【隐秘】本方黑/罪犯白眼→黑眼 + 快速横置弃 1 张潜伏
            yield return S("BH043",
                E("BH043_3_QuickTapDiscardLatent", EffectTiming.CharacterActivated, null,
                    "快速行动发动代价：横置自身并从手牌弃置 1 张牌（CardCost：手牌弃置 1 张），随后潜伏自身。"));

            yield return S("BH038",
                E("BH038_2_ThreeCategoryReveals", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectEffectMode,
                    "结算中每轮展示前重新选择角色、附属或事务牌。"),
                E("BH038_2_ThreeCategoryReveals", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.InspectCards,
                    "每轮确定类别后向双方公开展示当时牌库顶，确认前不移动该牌。"));

            // BH040 西哈努克唤灵者：现身从本方墓地选目标不死生物角色牌暗藏置入本地区；手牌行动牺牲 1 个角色并弃置本卡进行隐秘对抗
            yield return S("BH040",
                E("BH040_1_UncoverReviveUndeadCovert", EffectTiming.UncoverTrigger, ChoiceRequest.Kind.SelectZoneCard,
                    "现身触发入栈前从本方墓地选定目标不死生物角色牌，以暗藏者状态置于本地区（MysticGambitBatchTests 实测 SelectZoneCard）。"),
                E("BH040_2_MysticGambitSacrificeCharacter", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectActivationCost,
                    "神秘学博弈·牺牲一个角色：入栈前选择牺牲 1 个本方正面角色并弃置本卡（MysticGambitBatchTests 实测 SelectActivationCost）。"),
                E("BH040_2_MysticGambitSacrificeCharacter", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectHandCard,
                    "隐秘对抗双方分别秘密选择展示牌（MysticGambitBatchTests 实测 SelectHandCard）。"),
                E("BH040_2_MysticGambitSacrificeCharacter", EffectTiming.CharacterActivated, ChoiceRequest.Kind.ForceChoice,
                    "隐秘对抗获胜方二选一选择对抗奖励（MysticGambitBatchTests 实测 ForceChoice）。"));

            yield return S("BH041",
                E("BH041_1_PrepareGraveyardUpkeep", EffectTiming.OnTurnStarted, ChoiceRequest.Kind.SelectZoneCard,
                    "强制触发结算中，可选一张本方墓地牌置底，放弃或未能置底则牺牲自身。", optional: true));

            // BH046 思绪水母：灵体；现身自动将牌库顶牌封印在自身上；神秘学博弈2（手牌行动2弃置本卡进行隐秘对抗）
            yield return S("BH046",
                E("BH046_3_MysticGambit2", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectHandCard,
                    "神秘学博弈2：支付 2 费并从手牌弃置本卡后，隐秘对抗双方分别秘密选择展示牌（MysticGambitBatchTests 实测 SelectHandCard）。"),
                E("BH046_3_MysticGambit2", EffectTiming.CharacterActivated, ChoiceRequest.Kind.ForceChoice,
                    "隐秘对抗获胜方二选一选择对抗奖励（MysticGambitBatchTests 实测 ForceChoice）。"));

            // BH016 堕落神父：【隐秘】屏障 + 进场有【隐秘】饮血1 + 有附属结附获［黑眼］
            yield return S("BH016",
                E("BH016_2_EnterDrinkBloodIfSecret", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectHandCards,
                    "进场触发（本方秘社有【隐秘】）：从本方墓地和/或本方秘社封印区选至多 1 张「鲜血」结附于堕落神父（DrinkBloodBatchATests 实测 SelectHandCards）。",
                    optional: true));

            // BH019 幽影少女阿黛尔：额外费用牺牲任意数量「鲜血」附属减费2；死亡触发至多两个目标本方吸血鬼饮血1
            yield return S("BH019",
                E("BH019_2_DeathTwoVampiresDrinkBlood", EffectTiming.OnCardDied, ChoiceRequest.Kind.FieldMultiPick,
                    "死亡触发入栈前从场上选定至多 2 个目标本方吸血鬼角色（可 0/1/2 个；DrinkBloodBatchATests 实测 FieldMultiPick）。",
                    optional: true),
                E("BH019_2_DeathTwoVampiresDrinkBlood", EffectTiming.OnCardDied, ChoiceRequest.Kind.SelectHandCards,
                    "死亡触发结算时依次为各选定目标本方吸血鬼角色从本方墓地/秘社封印区选至多 1 张「鲜血」结附（串行防重；DrinkBloodBatchATests 实测 SelectHandCards）。",
                    optional: true));

            // BH055 名利场：结附本方秘社；声望/威名放势力标志时将牌库顶正面横置置入资产区
            yield return S("BH055",
                new ChoiceExpectation
                {
                    ClientTargetPick = true,
                    ClientTarget = TargetKind.Council,
                    Optional = false,
                    CloseReason = ChoiceCloseReason.Answered,
                    Note = "打出时结附于本方秘社（TargetRules=Council+Friendly）；触发自动将牌库顶正面横置置入资产区，无结算决策窗。",
                });

            yield return S("BH058",
                E("BH058_2_EnterMoveFriendlyCovert", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectTarget,
                    "任务地区进场后可发动，入栈前指定一个本方暗藏者，结算后将其移至刚登记的地区。",
                    optional: true));

            yield return S("BH054",
                new ChoiceExpectation
                {
                    ClientTargetPick = true,
                    ClientTarget = TargetKind.Character,
                    CloseReason = ChoiceCloseReason.Answered,
                    Note = "打出需指定一个本方角色结附。",
                },
                E("BH054_3_QuickHandFlickerWithSecret", EffectTiming.AttachmentActivated, ChoiceRequest.Kind.SelectTarget,
                    "快速手牌行动在付费弃牌前锁定一个本方角色。"));

            yield return S("BH014",
                new ChoiceExpectation
                {
                    ClientTargetPick = true, ClientTarget = TargetKind.Character, CloseReason = ChoiceCloseReason.Answered,
                    Note = "打出时选择本方角色结附。",
                },
                E("BH014_3_FriendlyDestructionProtectionSnapshot", EffectTiming.AttachmentActivated,
                    ChoiceRequest.Kind.SelectActivationCost, "付费和入栈前选择一个本方正面猎手作为牺牲代价。"));
        }
    }
}
