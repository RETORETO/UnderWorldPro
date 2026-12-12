using System.Collections.Generic;
using Script.Data.Effects;
using Script.Enums;
using Script.Net;

namespace Script.Tests
{
    /// <summary>LC修复所涉选择的独立预期。卡文由真实资源生成。</summary>
    public static class ChoiceSpecsLc
    {
        private static ChoiceExpectation E(string effect, EffectTiming? timing, ChoiceRequest.Kind? kind, string note,
            bool optional = true)
            => new ChoiceExpectation { EffectId = effect, Timing = timing, Kind = kind, Note = note,
                Optional = optional, CloseReason = ChoiceCloseReason.Answered };
        private static ChoiceExpectation C(string effect, EffectTiming? timing, TargetKind kind, bool optional)
            => new ChoiceExpectation { EffectId = effect, Timing = timing, ClientTargetPick = true,
                ClientTarget = kind, Optional = optional, Note = "客户端点选目标，意图由服务端复检" };
        private static ChoiceSpec S(string id, params ChoiceExpectation[] choices)
            => new ChoiceSpec { CardId = id, HasChoiceWindow = true, Expectations = new List<ChoiceExpectation>(choices) };
        public static IEnumerable<ChoiceSpec> Build()
        {
            const string lc004 = "LC004_2_EnterEachPlayerDiscardAndSacrifice";
            var choices = new List<ChoiceExpectation>();
            // 玩家有候选时才发请求；弃牌完成后再逐种询问牺牲。
            for (int i = 0; i < 2; i++)
                choices.Add(E(lc004, EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectHandCard,
                    "每位玩家从自己的手牌弃一张", optional: false));
            foreach (string kind in new[] { "角色", "附属", "暗藏者", "资产" })
                for (int i = 0; i < 2; i++)
                    choices.Add(E(lc004, EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectTarget,
                        $"弃牌段完成后，按顺序向每位有候选的玩家询问牺牲一个{kind}", optional: false));
            yield return S("LC004", choices.ToArray());
            yield return S("LC005", E("LC005_1_GrantDefenseMarkIfDivineLoyalty", EffectTiming.EnterTrigger,
                ChoiceRequest.Kind.SelectTarget, "进场后选择本地区另一个角色；R21"));
            yield return S("LC008", C(null, null, TargetKind.Character, false),
                E(null, null, ChoiceRequest.Kind.SelectHandCards, "打出前CAT1场上多选，允许零选；取消整次打出"));
            yield return S("LC009", C(null, null, TargetKind.Character, false),
                E("LC009_2_HostDiedRevive", EffectTiming.OnCardDied, ChoiceRequest.Kind.SelectEffectMode,
                    "R20：询问触发选择者是否将宿主回场，0是/1否；无牺牲费用"));
            yield return S("LC010", E("LC010_3_TapMonkRemoveTraumaPredict", EffectTiming.AttachmentActivated,
                ChoiceRequest.Kind.Prediction, "R22：独立预测1，目标丢失仍执行"));
            yield return S("LC013", C(null, null, TargetKind.Area, true),
                E("LC013_1_PredictDrawOptionalSeal", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.Prediction,
                    "R23：封印意愿与地区在打出前决定；结算等待预测后抓牌"));
            yield return S("LC014", C("LC014_3_4_OmenPreventDamage", EffectTiming.CharacterActivated,
                TargetKind.Character, false));
            // 打出时结附本方秘社；进场后的江莲/江月扫描不产生目标选择。
            yield return S("LC015", C(null, null, TargetKind.Council, false));
            yield return S("LC016", E("LC016_2_PrepareSearchToGraveyardThenPowerMark", EffectTiming.OnTurnStarted,
                ChoiceRequest.Kind.SelectTarget, "真实准备触发先选目标地区"),
                E("LC016_2_PrepareSearchToGraveyardThenPowerMark", EffectTiming.OnTurnStarted,
                    ChoiceRequest.Kind.SelectDeckCard, "检索真正完成后在选定地区放势力标志"));
            yield return S("LC017", E("LC017_1_SealGraveyardThenPredict", EffectTiming.OnTurnStarted,
                ChoiceRequest.Kind.SelectZoneCard, "墓地封印选择须真正挂起"),
                E("LC017_1_SealGraveyardThenPredict", EffectTiming.OnTurnStarted,
                    ChoiceRequest.Kind.Prediction, "封印成功后才预测1"));
            yield return S("LC019", C("LC019_1_RemoveAllTraumaFromLocalTarget", EffectTiming.CharacterActivated,
                TargetKind.Character, false));
            yield return S("LC020", E("LC020_1_RemoveAllTraumaFromLocalTarget", EffectTiming.EnterTrigger,
                ChoiceRequest.Kind.SelectTarget, "进场触发选择本地区目标角色，含自身"));
            yield return S("LC024", E("LC024_1_Predict2ThenDraw", EffectTiming.EnterTrigger,
                ChoiceRequest.Kind.Prediction, "预测2真正完成后才抓1，挂起时源角色仍在场"));
            yield return S("LC029",
                E("LC029_1_BounceOwnCharacter", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectEffectMode, "打出时选择一项"),
                E("LC029_1_BounceOwnCharacter", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectTarget, "回手模式选择本方角色"));
            yield return S("MSLC01",
                E("MSLC01_1_PredictOne", EffectTiming.CouncilActivated, ChoiceRequest.Kind.Prediction, "第一行动种类为预测1"),
                E("MSLC01_2_SearchRiotGolem", EffectTiming.CouncilActivated, ChoiceRequest.Kind.SelectDeckCard,
                    "第二行动在结算中选择检索牌"),
                E("MSLC01_2_SearchRiotGolem", EffectTiming.CouncilActivated, ChoiceRequest.Kind.SelectTarget,
                    "最多敌方角色地区并列时，发动者在选牌后从并列地区中选择落点"));
            yield return S("MSLC02", E("MSLC02_1_AreaWonPayOneDraw", EffectTiming.OnAreaWon, null,
                "赢取地区后可选择是否触发并支付1"));
            yield return S("MSLC03", E("MSLC03_2_GeneratePoliceToken", EffectTiming.CouncilActivated,
                ChoiceRequest.Kind.SelectTarget, "发动时选择城市地区"),
                E("MSLC03_2_GeneratePoliceToken", EffectTiming.CouncilActivated, ChoiceRequest.Kind.ForceChoice,
                    "两种支付渠道均可用时选择名誉点、费用或取消"));
            yield return S("MSLC04", E("MSLC04_2_TapMonkThenMark", EffectTiming.CouncilActivated,
                ChoiceRequest.Kind.SelectTarget, "结算时选择本方僧侣，不是宣告目标"));
            yield return S("MSLC05", E("MSLC05_1_GenerateDuskRealmToken", EffectTiming.CouncilActivated,
                ChoiceRequest.Kind.SelectTarget, "发动时选择目标地区", optional: false));
            yield return S("MSLC06",
                E("MSLC06_1_SearchInnocentIntoCity", EffectTiming.CouncilActivated, ChoiceRequest.Kind.SelectTarget, "发动前选择目标城市"),
                E("MSLC06_1_SearchInnocentIntoCity", EffectTiming.CouncilActivated, ChoiceRequest.Kind.SelectDeckCard, "结算中选择检索牌"),
                E("MSLC06_2_PlaceIconMarker", EffectTiming.CouncilActivated, ChoiceRequest.Kind.SelectEffectMode, "选择图标标志种类"),
                C("MSLC06_2_PlaceIconMarker", EffectTiming.CouncilActivated, TargetKind.Character, false));
        }
    }
}
