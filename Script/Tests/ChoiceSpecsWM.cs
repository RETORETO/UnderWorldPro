using System.Collections.Generic;
using Script.Data.Effects;
using Script.Enums;
using Script.Net;

namespace Script.Tests
{
    /// <summary>仅登记本轮能明确归属的窗口。未实测协议Kind留空，不以登记代替覆盖整卡。</summary>
    public static class ChoiceSpecsWm
    {
        private static ChoiceExpectation E(string id, EffectTiming timing, ChoiceRequest.Kind? kind, string note,
            bool optional = false)
            => new ChoiceExpectation { EffectId = id, Timing = timing, Kind = kind, Note = note,
                Optional = optional, CloseReason = ChoiceCloseReason.Answered };
        private static ChoiceSpec S(string id, params ChoiceExpectation[] expectations)
            => new ChoiceSpec { CardId = id, HasChoiceWindow = true,
                Expectations = new List<ChoiceExpectation>(expectations) };
        private static ChoiceSpec NoWindow(string id, string reason)
            => new ChoiceSpec { CardId = id, HasChoiceWindow = false, NoWindowReason = reason };
        private static ChoiceExpectation Pending(string note, bool optional = false)
            => new ChoiceExpectation { Note = note, Optional = optional };

        public static IEnumerable<ChoiceSpec> Build()
        {
            yield return S("WM001",
                E("WM001_2_PredictAfterDuelIfYellow", EffectTiming.OnSecretDuelEnded, null,
                    "黄忠诚满足后预测1；本轮未经过隐秘对抗展示路径，Kind待查证"),
                E("WM001_4_EnterDrawThenDiscard", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectHandCard,
                    "真实进场先抓牌，再由自己选一张手牌弃掉；WmAdmissionCoverageTests生产路径实测"));
            yield return S("WM003", E("WM003_2_SearchOneToHand", EffectTiming.CharacterActivated,
                ChoiceRequest.Kind.SelectDeckCard, "先付5及横置，结算挂起等待检索；本轮真实发动实测"));
            yield return S("WM014",
                new ChoiceExpectation
                {
                    EffectId = "WM014_2_ReplaceCombatDamageWithDestroyCovert",
                    Timing = EffectTiming.ContinuousDirect,
                    Kind = ChoiceRequest.Kind.ForceChoice,
                    Optional = true,
                    CloseReason = ChoiceCloseReason.Answered,
                    Note = "分配战斗伤害**之前**询问是否改为消灭本地区目标暗藏者；答『是』后伤害整段不落地。"
                         + "本地区没有合法暗藏者时不询问（WmGapCardTests 生产路径五个用例）。",
                });
            yield return S("WM016",
                E("WM016_1_WhiteEyeIfParticipated", EffectTiming.OnSecretDuelEnded, ChoiceRequest.Kind.SelectTarget,
                    "实际展示后在双方合格猎手或仙灵角色中指定目标。"),
                new ChoiceExpectation
                {
                    EffectId = "WM016_3_RemoveAtMostTwoSecret",
                    Timing = EffectTiming.OnSorceryCast,
                    ClientTargetPick = true,
                    ClientTarget = TargetKind.Council,
                    CloseReason = ChoiceCloseReason.Answered,
                    Note = "打出时指定秘社，结算时移除现有标志，最多两枚。",
                });
            yield return S("WM017", E("WM017_2_ChosenCharacterDealsIconDamage", EffectTiming.OnSorceryCast, null,
                "依次选造成伤害的本方角色与受伤的本地区另一角色，待验证双槽选择。"));
            yield return S("WM019",
                E("WM019_2_PreparePayForIcon", EffectTiming.OnTurnStarted, ChoiceRequest.Kind.SelectTarget,
                    "图标小于或等于敌方时先指定本方角色。"),
                E("WM019_2_PreparePayForIcon", EffectTiming.OnTurnStarted, ChoiceRequest.Kind.ForceChoice,
                    "锁定目标后、入堆叠前确认是否支付 2。", true));
            yield return S("WM022",
                E("WM022_1_UncoverSecretDuel", EffectTiming.UncoverTrigger, ChoiceRequest.Kind.SelectHandCard,
                    "双方分别选展示牌。各方只有一张手牌时直接采用。"),
                E("WM022_1_UncoverSecretDuel", EffectTiming.UncoverTrigger, ChoiceRequest.Kind.ForceChoice,
                    "获胜者选择隐秘对抗奖励。"),
                E("WM022_2_FirstDuelWinDiscard", EffectTiming.OnSecretDuelWon, ChoiceRequest.Kind.SelectPlayer,
                    "由触发能力的玩家指定自己或对手。"),
                E("WM022_2_FirstDuelWinDiscard", EffectTiming.OnSecretDuelWon, ChoiceRequest.Kind.SelectHandCard,
                    "由指定的玩家从自己的手牌中选择。"));
            yield return S("WM037",
                E("WM037_3_DiscardThenDrawBottom", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectHandCard,
                    "先自行弃牌。选择进行隐秘对抗后，双方也通过同一窗口类型分别选择展示牌。"),
                E("WM037_3_DiscardThenDrawBottom", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.ForceChoice,
                    "场上时间标志满足数量时才询问是否进行隐秘对抗，获胜后另选奖励。", true));
            yield return S("WM057",
                E("WM057_1_SecretDuelBothSides", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectHandCard,
                    "隐秘对抗双方选展示牌。"),
                E("WM057_1_SecretDuelBothSides", EffectTiming.CharacterActivated, ChoiceRequest.Kind.ForceChoice,
                    "胜者选择隐秘对抗奖励。"),
                E("WM057_2_WinCurbInspectCovert", EffectTiming.OnSecretDuelWon, ChoiceRequest.Kind.SelectTarget,
                    "入栈前指定暗藏者或背面秘密计划。"),
                E("WM057_2_WinCurbInspectCovert", EffectTiming.OnSecretDuelWon, ChoiceRequest.Kind.CurbMarks,
                    "需要分配时由对方移除势力标志。"),
                E("WM057_2_WinCurbInspectCovert", EffectTiming.OnSecretDuelWon, ChoiceRequest.Kind.ForceChoice,
                    "遏制后可放弃检视。", true),
                E("WM057_2_WinCurbInspectCovert", EffectTiming.OnSecretDuelWon, ChoiceRequest.Kind.InspectCards,
                    "仅向检视者发送完整正面并等待确认。"));
            yield return S("WM060",
                E("WM060_4_EnterDrawDiscardCurb", EffectTiming.EnterTriggerOther, ChoiceRequest.Kind.SelectHandCard,
                    "其它本方罪犯进场后先抓一张，由自己选弃牌。"),
                E("WM060_4_EnterDrawDiscardCurb", EffectTiming.EnterTriggerOther, ChoiceRequest.Kind.CurbMarks,
                    "弃牌完成后，如需分配则由对方决定移除势力标志。"));
            yield return S("WM023", E("WM023_3_ActionPlayFromHand", EffectTiming.CharacterActivated, null,
                "先选地区，再选择符合类别与独有条件的手牌角色，待验证两个步骤。"));
            yield return S("WM015", E("WM015_1_UseStrengthIconsForContest", EffectTiming.Continuous,
                ChoiceRequest.Kind.ForceChoice, "当前调查或势力对抗算分前依行动顺位询问。", true));
            yield return NoWindow("WM026", "自身死亡回原地区后转变，无独立选目标窗口。");
            yield return S("WM027", Pending("赢得隐秘对抗且满足条件时，可搜敌方牌库顶十张并选一张封印。该能力未接入。", true));
            yield return S("WM031", E("WM031_3_FirstCounterTraumaEachPlayer", EffectTiming.OnMarkerPlaced, null,
                "首次标志触发后，两位玩家各选自己操控的角色，待验证双方请求。"));
            yield return S("WM042", E("WM042_2_AllCouncilsExposed", EffectTiming.OnSorceryCast, null,
                "打出时选全体秘社增或减暴露，模式确定后无需指定秘社。"));
            yield return S("WM043",
                E("WM043_2_LockMarkerIfSentinel", EffectTiming.OnSecretDuelEnded, null,
                    "哨兵在隐秘对抗后可选目标放锁定标志，待验证请求。", true),
                E("WM043_3_ChooseOne", EffectTiming.OnSorceryCast, null,
                    "快速打出时选锁定或消灭，再选择该模式的目标。"));
            yield return S("WM044",
                E("WM044_3_WinInspectCovertOrPlan", EffectTiming.OnSecretDuelWon, ChoiceRequest.Kind.SelectTarget,
                    "本方获胜时选暗藏者或背面的秘社计划。"),
                E("WM044_3_WinInspectCovertOrPlan", EffectTiming.OnSecretDuelWon, ChoiceRequest.Kind.InspectCards,
                    "只向获胜方提供所选牌的卡面。"),
                E("WM044_4_LockCovertIfSentinel", EffectTiming.EnterTrigger, null,
                    "本方秘社为哨兵时取暗藏者为目标。"));
            yield return S("WM052",
                new ChoiceExpectation { ClientTargetPick = true, ClientTarget = TargetKind.Area,
                    EffectId = "WM052_2_PlaceHandCharacterCovert", Timing = EffectTiming.OnSorceryCast,
                    Note = "宣告打出时选择落点地区。" },
                E("WM052_2_PlaceHandCharacterCovert", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectHandCard,
                    "宣告时私下选择要展示的角色牌；放弃选择即取消宣告。", true),
                E("WM052_2_PlaceHandCharacterCovert", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.InspectCards,
                    "结算时只向对手确认所选角色的展示。"),
                E("WM052_2_PlaceHandCharacterCovert", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.Prediction,
                    "暗藏置入后，仅本方秘社为隐士时预测一张。"));
            yield return S("WM054",
                new ChoiceExpectation { ClientTargetPick = true, ClientTarget = TargetKind.Council,
                    Optional = false, Note = "只能打出并结附于本方秘社，服务端复检。" },
                E("WM054_3_GraveCharacterToBottom", EffectTiming.AttachmentActivated, null,
                    "发动取一张任意玩家墓地中的角色牌为目标。"));
            yield return S("WM055", E("WM055_2_SealResolvedSorcery", EffectTiming.OnEnterGraveyard,
                ChoiceRequest.Kind.SelectTriggerOrder, "法术结算入墓后可在排序窗口放弃。入栈后结算封印。", true));
            yield return NoWindow("WM065", "现身后的调查胜负与奖励按图标较少一方自动结算。");
            yield return S("WM058", E("WM058_1_EnemyPlayTax", EffectTiming.OnBecomeTarget,
                ChoiceRequest.Kind.ForceChoice, "敌方打出者有费时可支付，拒付或无费则终止原打出条目。", true));
            yield return NoWindow("WM068", "每回合至多三次属于触发次数上限，放势力标志固定在本地区。");
            yield return S("WM069",
                E("WM069_1_SealSelfOnDuelWon", EffectTiming.OnSecretDuelEnded, ChoiceRequest.Kind.SelectTriggerOrder,
                    "本卡展示且本方获胜后，可放弃隐秘段。", true),
                E("WM069_1_SealSelfOnDuelWon", EffectTiming.OnSecretDuelEnded, ChoiceRequest.Kind.SelectTarget,
                    "接受触发后选择一名合法角色作为封印宿主。"));
            yield return S("WM070", E("WM070_2_TransferStarsOnArrival", EffectTiming.EnterTrigger,
                    ChoiceRequest.Kind.SelectTarget, "进区触发取当前地区角色。"),
                E("WM070_3_SealHumanForManeuver", EffectTiming.CharacterActivated,
                    ChoiceRequest.Kind.SelectZoneCard, "先从手牌选人类并支付封印，再开放响应。"));
            yield return S("WM071",
                E("WM071_4_EndSearchDreamCharacter", EffectTiming.OnTurnEnded, ChoiceRequest.Kind.SelectDeckCard,
                    "仅向触发者提供牌库中合格的角色。"),
                E("WM071_4_EndSearchDreamCharacter", EffectTiming.OnTurnEnded, ChoiceRequest.Kind.ForceChoice,
                    "可选择去向或取消。", true),
                E("WM071_4_EndSearchDreamCharacter", EffectTiming.OnTurnEnded, ChoiceRequest.Kind.SelectTarget,
                    "选择封印时再取合法角色宿主。"));
            yield return S("WM074", new ChoiceExpectation { ClientTargetPick = true, ClientTarget = TargetKind.Area,
                Optional = false, Note = "打出地区附属前选地区，服务端复检；本轮未做实际GUI点击" },
                E("WM074_3_PredictThenExposed", EffectTiming.AttachmentActivated, ChoiceRequest.Kind.Prediction,
                    "预测1结束后才放暴露，由真实附属区激活用例覆盖。"));
            yield return S("WM075", new ChoiceExpectation { ClientTargetPick = true, ClientTarget = TargetKind.Character,
                Optional = false, Note = "打出前选结附角色。宿主的调查图标替换按条件自动生效。" });
            yield return S("WM077", E("WM077_2_RemoveMarkerSearchToDeckTop", EffectTiming.CharacterActivated,
                ChoiceRequest.Kind.SelectDeckCard, "时间标志入栈前支付；检索、洗牌、展示、置顶；本轮真实发动实测。未实现的目标计划推进不在此冒充已验收"));
            yield return S("WM084",
                E("WM084_1_EachPlayerPickOneOrMore", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.ForceChoice,
                    "逐项询问「是否执行」，每位玩家各自作答；放弃由玩家自己决定，系统不得代选。"),
                E("WM084_1_EachPlayerPickOneOrMore", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.ForceChoice,
                    "一项都没做成时改问「请至少选择一项」，选项限于此刻对该玩家可行的项。"),
                new ChoiceExpectation
                {
                    EffectId = "WM084_1_EachPlayerPickOneOrMore",
                    Timing = EffectTiming.OnSorceryCast,
                    Kind = ChoiceRequest.Kind.SelectZoneCard,
                    Optional = false,
                    CloseReason = ChoiceCloseReason.Answered,
                    Note = "第三项移除两个势力标志后取「本方墓地中的角色」回手；以执行该项的玩家为敌我基准。",
                });
            yield return S("MSWM01",
                E("MSWM01_3_GrantSpiritToVampireAndMage", EffectTiming.CouncilActivated, null,
                    "「行动：横置，本局游戏中你拥有的吸血鬼和法师角色获得阴魂」：入栈前横置代价，结算登记本局授予，"
                    + "不另开选择窗（`MswmCouncilTests` 走带选择的发动入口）。"),
                E("MSWM01_4_DrawIfNoExposed", EffectTiming.CouncilActivated, null,
                    "第二行动在入栈前选择并横置一个本方阴魂角色，再抓一张；暴露状态在结算时判，不是发动门禁。"),
                new ChoiceExpectation
                {
                    EffectId = "MSWM01_4_DrawIfNoExposed",
                    Timing = EffectTiming.CouncilActivated,
                    ClientTargetPick = true,
                    ClientTarget = TargetKind.Character,
                    Optional = false,
                    CloseReason = ChoiceCloseReason.Answered,
                    Note = "场上点选本方阴魂角色作为横置代价（`TapCharacterCostFilter`），服务端复检候选与版本。",
                });
            yield return S("MSWM02",
                E("MSWM02_2_ClearCouncilMarks", EffectTiming.CouncilActivated, null,
                    "清目标秘社的全部【暴露】与【隐秘】每局一次：目标在入栈前选定，无额外选择窗。"),
                E("MSWM02_3_DiscardThenSecretDuel", EffectTiming.CouncilActivated, ChoiceRequest.Kind.SelectHandCard,
                    "弃手牌作为发动代价（选一张手牌），随后发起隐秘对抗。"),
                // 【2026-12-01·全量红例】秘社目标属于 **②清标志**（`Target.Kind=Council`），
                // 不属于 ③弃牌对抗（它的 `Target=null`，代价走 `CardCostSpec`）。
                // 上一版把这条挂在 ③ 上，审计据此判「声明与实现不一致」——是登记挂错了条目，不是实现缺声明。
                new ChoiceExpectation
                {
                    EffectId = "MSWM02_2_ClearCouncilMarks",
                    Timing = EffectTiming.CouncilActivated,
                    ClientTargetPick = true,
                    ClientTarget = TargetKind.Council,
                    Optional = false,
                    CloseReason = ChoiceCloseReason.Answered,
                    Note = "场上点选任意秘社（含本方，`CanTargetSelf`）；③的弃牌是手牌窗（`SelectHandCard`），不选秘社。",
                });
            yield return S("MSWM03",
                E("MSWM03_3_DiscardTapCriminalDraw", EffectTiming.CouncilActivated, ChoiceRequest.Kind.SelectHandCard,
                    "弃一张手牌作为发动代价。"),
                new ChoiceExpectation
                {
                    EffectId = "MSWM03_3_DiscardTapCriminalDraw",
                    Timing = EffectTiming.CouncilActivated,
                    ClientTargetPick = true,
                    ClientTarget = TargetKind.Character,
                    Optional = false,
                    CloseReason = ChoiceCloseReason.Answered,
                    Note = "入栈前选择并实际横置一个本方角色（`TapCharacterCostFilter`）；潜伏只消费本次所横置角色的 UID 与版本。",
                });
            yield return S("MSWM04",
                E("MSWM04_3_PlaceRecoveryMark", EffectTiming.CouncilActivated, null,
                    "横置放一个复苏标志（上限 8），不另开选择窗。"),
                E("MSWM04_4_FreePlayOrUncover", EffectTiming.CouncilActivated, null,
                    "行动0：免费打出或免费现身一张费用≤X 的牌；「哪一张」由后续打出/现身入口自己询问，不在这里另开窗。"),
                E("MSWM04_5_SearchBeilandanna", EffectTiming.CouncilActivated, ChoiceRequest.Kind.SelectDeckCard,
                    "横置并移除一个复苏标志后检索贝兰丹娜入手（牌库选择窗）。"));
            yield return S("WM090",
                E("WM090_2_InspectOrPredict", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectEffectMode,
                    "先选模式，再按所选模式取目标。"),
                E("WM090_2_InspectOrPredict", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectPlayer,
                    "检视手牌模式锁定所选玩家。"),
                E("WM090_2_InspectOrPredict", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectTarget,
                    "检视场上牌的模式只允许暗藏者或秘密计划。"),
                E("WM090_2_InspectOrPredict", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.InspectCards,
                    "检视内容只授权给打出者。"),
                E("WM090_2_InspectOrPredict", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.Prediction,
                    "预测模式无需目标。"));
            yield return S("WM079",
                E("WM079_2_PrepareSearchUnknownPasserby", EffectTiming.OnTurnStarted, null,
                    "准备步骤检索无知路人：先定目标地区（去向「进场」的落点为此），再开牌库选择窗；"
                    + "Kind 待行为用例确认（`WmGapCardTests` 只断言 SelectDeckCard 真的开过）。"),
                new ChoiceExpectation { EffectId = "WM079_2_PrepareSearchUnknownPasserby",
                    Timing = EffectTiming.OnTurnStarted, ClientTargetPick = true, ClientTarget = TargetKind.Area,
                    Optional = false, Note = "卡文「放置于目标地区」⇒ 目标地区由发动者指定。" });
            yield return S("WM094",
                E("WM094_1_LockCovertX", EffectTiming.AttachmentActivated, null,
                    "「行动X」＝`VariableManaCost`：入栈前玩家选定 X（数字输入），再选目标暗藏者；"
                    + "身份经 `WmGapCardTests` 的 NumberAnswer 实测，Kind 待行为用例确认。"),
                new ChoiceExpectation { EffectId = "WM094_1_LockCovertX",
                    Timing = EffectTiming.AttachmentActivated, ClientTargetPick = true, ClientTarget = TargetKind.Covert,
                    Optional = false, Note = "卡文「目标暗藏者」⇒ 只允许暗藏者；现身税是替换式费用，不产生选择窗。" });
            yield return S("WM098",
                new ChoiceExpectation { ClientTargetPick = true, ClientTarget = TargetKind.Area,
                    Optional = false, Note = "打出前选结附地区。" },
                E("WM098_3_SealEnemyFamousFromGraveyard", EffectTiming.OnEnterGraveyard,
                    ChoiceRequest.Kind.SelectTriggerOrder, "符合条件的弃牌或牌库入墓产生必须入栈的封印触发。"));
        }
    }
}
