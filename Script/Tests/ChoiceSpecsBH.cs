using System.Collections.Generic;
using Script.Data.Effects;
using Script.Enums;
using Script.Net;

namespace Script.Tests
{
    /// <summary>
    /// BH（碧血）首批 12 张卡的决策窗声明（仿 `ChoiceSpecsWm` 风格）。
    /// 覆盖：`BH001, BH002, BH003, BH004, BH006, BH007, BH008, BH009, BH013, BH045, BH047, BH052`。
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

            // BH052 头狼灰霜：【隐秘】机动（运行时关键词模板合成）+ 不能被装备结附 + 现身生狼 + 狼数缩放
            yield return NoWindow("BH052",
                "【隐秘】机动由运行时关键词模板合成（非固定卡级窗），不能被装备结附、现身生成两只野狼与狼数缩放均自动结算。");
        }
    }
}
