using Script.Data.Effects;
using Script.Net;

namespace Script.Tests
{
    /// <summary>
    /// 【A2·2026-10-29】JC 系的决策窗声明表（每张带决策窗的卡：时机 / 类型 / 存活期 / 关闭原因）。
    ///
    /// 分母口径（可复算，见《测试规范》§七之三）：卡文**去掉 FAQ 段**后含
    /// `选择｜指定｜由你｜分配｜任意数量｜至多｜至少｜是否｜其中｜改为｜挑选｜决定` 之一
    /// ⇒ 135 张 JC 中 27 张。本表另补 4 张（JC008/JC009/JC117/JC134）——
    /// 它们的决策词只在 FAQ 里或写作「目标…」，不在判据内，但显然要选目标，一并登记。
    ///
    /// 【2026-10-29·棕色卡核查再补 8 张】JC113/JC122/JC123/JC124/JC129/JC130/JC131/JC135 —
    /// 同样属"卡文写「目标…」/「每位玩家…」/「寻找…」，12 个决策词一个都不命中"的一类
    /// ⇒ 判据① **看不到**它们（该判据自己声明不完备）。本轮按行为路径逐张判读后登记，
    /// 并由 `JCBrownBatchTests.TestBrown_有决策窗的棕色卡均已登记ChoiceSpec` 钉住这 8 条，
    /// 防止"判据全绿但其实漏登记"再次发生。
    ///
    /// 三条纪律：
    ///  1. `Timing` 必须与卡数据里该 `EffectId` 的 `EffectData.Timing` 一致 —— **这一项由自审计机器校验**，
    ///     填错会红（`ChoiceSpecAuditTests`）。
    ///  2. `Kind` 不确定就留 `null` 并写 `Note`。**不要猜**：填错比留空更糟，
    ///     它会让下一个人以为这条已经由行为用例确认过。
    ///  3. `HasChoiceWindow=false` 也必须登记并写理由 —— 不能靠"表里没有"来表达"判过、不需要"，
    ///     否则无法区分"判过"和"没判"。
    /// </summary>
    public static class ChoiceSpecs
    {
        // ==================== 构造辅助 ====================

        private static ChoiceExpectation E(string effectId, EffectTiming? timing, ChoiceRequest.Kind? kind,
            bool optional, string note)
            => new ChoiceExpectation
            {
                EffectId = effectId,
                Timing = timing,
                Kind = kind,
                Optional = optional,
                CloseReason = ChoiceCloseReason.Answered,
                Note = note,
            };

        /// <summary>
        /// 【2026-10-29·通道拆分】客户端"拖卡选目标"（**无服务端请求、无回包**）。
        ///
        /// 为什么不用 `E(... Kind.SelectTarget ...)`：实测这 8 张 `OnSorceryCast` 打出后
        /// `ChoiceProbe` 记录为 **0**——服务端拿到的只是一个带 `targetUid` 的打出意图
        /// （`ArenaOl` 打牌入口按 `GetRequiresTarget()` 读落点，`TurnManager.PlayCard` 有目标就直接结算）。
        /// 把它当网关窗验只会永远红，最后只能整条豁免＝把判据关掉。
        /// 这里改声明**目标类别**，由 `ChoiceSpecAuditTests` 核对卡数据是否真的声明了该目标。
        /// </summary>
        private static ChoiceExpectation C(string effectId, EffectTiming? timing,
            Script.Enums.TargetKind clientTarget, bool optional, string note)
            => new ChoiceExpectation
            {
                EffectId = effectId,
                Timing = timing,
                Kind = null,
                Optional = optional,
                CloseReason = ChoiceCloseReason.Answered,
                Note = note,
                ClientTargetPick = true,
                ClientTarget = clientTarget,
            };

        private static ChoiceSpec S(string id, string name, string text, params ChoiceExpectation[] expectations)
            => new ChoiceSpec
            {
                CardId = id,
                CardName = name,
                CardText = text,
                HasChoiceWindow = true,
                Expectations = new System.Collections.Generic.List<ChoiceExpectation>(expectations),
            };

        private static ChoiceSpec N(string id, string name, string text, string reason)
            => new ChoiceSpec
            {
                CardId = id,
                CardName = name,
                CardText = text,
                HasChoiceWindow = false,
                NoWindowReason = reason,
            };

        /// <summary>
        /// 标记"这条声明已被**真实卡的行为用例**跑过"，并把实测出来的发起方 / 结论写进声明。
        ///
        /// 为什么必须在这里改而不是在用例里改：`VerifiedBy` 是盘点的分子
        /// （`ChoiceSpecAuditTests.TestCoverageReport` 统计"有行为用例的张数"），
        /// 而 `Phase` 是比对规则的一维。两者都是声明的一部分，跟着声明走才不会漂移。
        /// </summary>
        private static ChoiceSpec Verified(this ChoiceSpec spec, string testName,
            ChoicePhase phase = ChoicePhase.Any, string note = null)
        {
            spec.VerifiedBy = testName;
            if (spec.Expectations != null && spec.Expectations.Count > 0)
            {
                var e = spec.Expectations[0];
                e.Phase = phase;
                if (!string.IsNullOrEmpty(note)) e.Note = (e.Note ?? "") + "｜实测：" + note;
            }
            return spec;
        }

        // ==================== 数据 ====================

        public static System.Collections.Generic.IEnumerable<ChoiceSpec> Build()
        {
            yield return S("JZ005", null, null,
                C("JZ005_1_FlickerOwnCharacter", EffectTiming.OnSorceryCast, Script.Enums.TargetKind.Character,
                    false, "打出时指定一个本方角色"));
            yield return S("CQ002", null, null,
                E("CQ002_1_EnterSearchTopDeckSorcery", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectDeckCard, true, "从库顶四张中选取任意数量的法术牌"),
                E("CQ002_2_DamageOnSorceryPlayed", EffectTiming.OnCardPlayed, ChoiceRequest.Kind.SelectTarget, false, "打出法术后的触发指定一个受伤角色"));
            yield return S("CQ008", null, null,
                E("CQ008_1_UncoverSearchSisterCovert", EffectTiming.UncoverTrigger, ChoiceRequest.Kind.SelectDeckCard, false, "选择同名牌暗藏进本地区"),
                E("CQ008_2_PrepareStepSearchUniqueVampire", EffectTiming.OnTurnStarted, ChoiceRequest.Kind.SelectDeckCard, true, "满足同名角色数量后可寻找独有吸血鬼"));
            // 【CQ-F07·2026-11-30】卡文「将你墓地中…的**目标**…角色牌放置进场」⇒ 入堆叠前从墓地选一张
            // （真实结束步骤用例 `Np47Np49Tests.TestCQ009_结束步骤目标在入栈前选定且落点用触发时快照` 已验窗类型与候选范围）
            yield return S("CQ009", null, null,
                E("CQ009_2_ReanimateFromGraveIfWonDuelThisTurn", EffectTiming.OnTurnEnded, ChoiceRequest.Kind.SelectZoneCard, false,
                  "结束步骤触发在入堆叠前从本方墓地选一张印刷费用≤3的吸血鬼/法师/魔宠角色牌"));
            // 【CQ-F01·2026-11-30】卡文「行动2：…成为**目标角色**的复制品」⇒ 发动时选一个角色作为复制来源。
            // Kind 留 null：本卡行为用例（`Cq005CopyF01Tests`）直接把目标传给 `ActivateAbility`，
            // 没有实测到具体窗口类型，按本表纪律不猜 Kind（只有行为用例能证明）。
            yield return S("CQ005", null, null,
                E("CQ005_2_BecomeCopyOfTargetCharacter", EffectTiming.CharacterActivated, null, false,
                  "行动2 发动时指定一个正面角色作为复制来源（卡文未限本方；自身不在候选）"));
            yield return S("CQ010", null, null,
                E("CQ010_2_EnterDrawDiscardRepeatPerSecret", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectPlayer, false, "进场时指定弃牌玩家"),
                E("CQ010_2_EnterDrawDiscardRepeatPerSecret", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectHandCard, false, "每次抓牌之后由指定玩家选弃牌"),
                E("CQ010_3_PrepareStepTokenIfMostCardsInHand", EffectTiming.OnTurnStarted, ChoiceRequest.Kind.SelectTarget, false, "准备步骤指定放势力标志的地区"));
            yield return S("CQ012", null, null,
                E(null, null, ChoiceRequest.Kind.SelectHandCards, true, "打出或付费现身前选本方牺牲角色，允许选零张"),
                E("CQ012_1_OmenCultist", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectTarget, false, "手牌发动时指定生成衍生物的地区"));
            yield return S("CQ013", null, null,
                E("CQ013_1_DestroyOrPlaceMark", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectTarget, false, "指定一个地区并在结算时按毁灭状态分支"),
                E("CQ013_2_DuelThenFlicker", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectHandCard, false, "双方各选本次对抗的展示牌"),
                E("CQ013_2_DuelThenFlicker", EffectTiming.CharacterActivated, ChoiceRequest.Kind.ForceChoice, false, "本次对抗获胜者选择奖励"));
            yield return S("CQ014", null, null,
                E(null, null, ChoiceRequest.Kind.SelectHandCards, false, "从墓地打出时弃一张红牌作为额外费用"),
                E("CQ014_2_TokensAcrossAreas", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.FieldMultiPick, true, "从合法地区中选择至多三个"));
            yield return S("CQ015", null, null,
                C(null, null, Script.Enums.TargetKind.Character, false, "打出时指定结附角色"),
                E(null, null, ChoiceRequest.Kind.SelectTarget, false, "宿主获得的能力先指定要消灭的角色"),
                E(null, null, null, true, "可从牌库、手牌及墓地检索至多三张同名角色牌，跨区窗口类型待独立验证"));
            yield return S("CQ016", null, null,
                E("CQ016_2_PlaceLockOnLocalCharacter", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectTarget, false,
                  "进场触发向本地区目标角色放锁定标志；候选只含同地区正面角色（B2-1 真实进场用例已验证窗类型与候选范围）"),
                E("CQ016_3_SearchCost1SoldierIntoPlay", EffectTiming.CharacterActivated, null, false,
                  "快速行动1检索印刷费用 1 的士兵放进场并置于本地区；检索窗类型沿用共享检索入口，待行为用例确认"));
            yield return S("CQ017", null, null,
                E("CQ017_4_SearchCost2SoldierIntoPlay", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectDeckCard, false, "寻找印刷费用等于二的士兵进本地区"));
            yield return S("CQ022", null, null,
                E(null, null, ChoiceRequest.Kind.SelectEffectMode, false, "打出时选借阅或收藏"),
                E(null, null, ChoiceRequest.Kind.SelectTarget, false, "从所选形态的本方合法宿主中指定一个"));
            yield return S("CQ024", null, null,
                E(null, null, ChoiceRequest.Kind.ForceChoice, true, "打出或付费现身前选是否多付三点"),
                E("CQ024_4_GainAttachmentControl", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectTarget, false, "进场指定印刷费用不超过三的附属"),
                E("CQ024_4_GainAttachmentControl", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectTarget, true, "夺控后可重新选择该附属的合法结附目标"));
            yield return S("CQ025", null, null,
                E("CQ025_2_SecretDuelWithBonus2ForCurse", EffectTiming.EnterTrigger, null, false,
                  "进场触发进行一次隐秘对抗：展示牌由双方各选、奖励由胜者结算，沿用隐秘对抗共享入口；具体窗类型待行为用例确认"),
                E("CQ025_3_SealChangguiOnEnemyDeathInArea", EffectTiming.OnCardDied, null, false,
                  "从本方牌库或墓地检索一张伥鬼并封印在自身；跨牌库/墓地的检索窗类型待独立验证"));
            yield return S("CQ026", null, null,
                E("CQ026_3_DiscardThenDrawOnDeckCharToGrave", EffectTiming.OnDeckCardsEnteredGraveyard, ChoiceRequest.Kind.SelectHandCard, true,
                  "接受本方牌库角色牌批次入墓触发后直接选一张手牌弃置，或在同一窗口放弃"));
            yield return S("CQ028", null, null,
                E("CQ028_PickTwo", EffectTiming.OnSorceryCast, null, false, "打出时选两项且可重复，按项独立选择目标"));
            yield return S("MSCQ01", null, null,
                E("MSCQ01_2_PredictOnSpellPlayed", EffectTiming.OnCardPlayed, ChoiceRequest.Kind.Prediction, true,
                    "接受本方法术触发后按当前卜卦标志数预测。"),
                E("MSCQ01_3_SecretDuelWithDivinationBonus", EffectTiming.CouncilActivated, ChoiceRequest.Kind.SelectHandCard, false,
                    "隐秘对抗双方在各自手中秘密选展示牌；仅有一张时直接选用。"),
                E("MSCQ01_3_SecretDuelWithDivinationBonus", EffectTiming.CouncilActivated, ChoiceRequest.Kind.ForceChoice, false,
                    "本次赢得隐秘对抗的一方选择奖励。"));
            yield return S("CQ031", null, null,
                E("CQ031_2_DestroyLowestCost", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectTarget, false, "仅并列最低时从并列角色中选一张"));
            yield return S("CQ033", null, null,
                E("CQ033_1_SealEachPlayerPick", EffectTiming.OnTurnStarted, ChoiceRequest.Kind.SelectTarget, false, "双方依次选择自己控制的角色或附属"));
            yield return S("CQ034", null, null,
                E("CQ034_3_SecretDuelWithBonus2", EffectTiming.UncoverTrigger, ChoiceRequest.Kind.SelectHandCard, false, "现身对抗双方选择展示牌"),
                E("CQ034_4_PrepareInspectEnemyHandAndTop", EffectTiming.OnTurnStarted, ChoiceRequest.Kind.InspectCards, false, "检视敌方手牌与库顶"));
            yield return S("CQ035", null, null,
                E("CQ035_3_ChooseBattleMode", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectEffectMode, false, "进场触发选定四个战斗模式之一"));
            yield return S("CQ036", null, null,
                E("CQ036_1_BlackBladeOnSorceryPlayed", EffectTiming.OnCardPlayed, ChoiceRequest.Kind.ForceChoice, true,
                  "打出法术放黑刀标志后询问是否横置本地区黑刀数更少的敌方角色"),
                E("CQ036_2_BlackBladeOnDuelWon", EffectTiming.OnSecretDuelWon, ChoiceRequest.Kind.ForceChoice, true,
                  "赢得隐秘对抗放黑刀标志后询问是否横置本地区黑刀数更少的敌方角色"));
            yield return S("BH032", null, null,
                E("BH032_4_SacrificeTopDeckSearch", EffectTiming.AttachmentActivated, ChoiceRequest.Kind.SelectDeckCard, false, "从库顶限制数量内选择合格角色"));
            yield return S("XG002", null, null,
                E("XG002_2_CopyPlayedSpell", EffectTiming.OnCardPlayed, ChoiceRequest.Kind.ForceChoice, true, "复制结算时决定保留或重选原法术目标"),
                E("XG002_2_CopyPlayedSpell", EffectTiming.OnCardPlayed, ChoiceRequest.Kind.SelectTarget, true, "有合法场上目标时按原法术规则选新的目标"),
                E("XG002_3_BarrierByDiscardingSpell", EffectTiming.CharacterActivated, null, false, "发动前选择弃掉的法术牌"));
            yield return S("XG005", null, null,
                E("XG005_3_SearchDemostini", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectDeckCard, true, "检索独有卡名为德莫斯提尼的角色牌"),
                E("XG005_4_EnemyCharacterResetTax", EffectTiming.Continuous, ChoiceRequest.Kind.ForceChoice, true, "角色真正重置前由当前操控者决定是否支付"));
            yield return S("XG030", null, null,
                E("XG030_2_SealFirstDuelCard", EffectTiming.OnFirstSecretDuelEnded, ChoiceRequest.Kind.SelectTarget, false, "首次对抗完成后由触发选择角色宿主"));
            yield return S("XG034", null, null,
                E("XG034_2_SearchDreams", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectDeckCard, true, "先选牌库顶十张的任意数量梦魇牌"),
                E("XG034_2_SearchDreams", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.InspectCards, true, "双方确认公开展示后才迁入手牌"));
            yield return S("XG006", null, null,
                E("XG006_3_ChooseDomain", EffectTiming.EnterTrigger, ChoiceRequest.Kind.ForceChoice, true, "选择一种魔法领域"));
            yield return S("XG020", null, null,
                E("XG020_2_ChoosePrintedCost", EffectTiming.EnterTrigger, ChoiceRequest.Kind.NumberInput, true, "选择禁用的印刷费用"));
            yield return S("XG023", null, null,
                E("XG023_2_BarrierDuelAndPredict", EffectTiming.OnSorceryCast, null, false, "先授屏障，再进行隐秘对抗和条件预测"));
            yield return S("XG024", null, null,
                C(null, null, Script.Enums.TargetKind.Attachment, false, "打出时选择所结附的附属"));
            yield return S("XG041", null, null,
                E("XG041_2_DuelWithPaidMarkers", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectActivationCost, true, "额外费用分配时间标志"));
            yield return S("XG008", null, null,
                E("XG008_1_BattleAtTargetArea", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.MultiTargetSlot, false, "先选地区，再选可留空的地区内本方角色"),
                E("XG008_1_BattleAtTargetArea", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.ConfirmTargets, false, "确认两槽目标后才入栈"));
            yield return S("XG009", null, null,
                E("XG009_1_SearchCosineAfterDuel", EffectTiming.OnSecretDuelEnded, ChoiceRequest.Kind.SelectDeckCard, true, "展示本卡参与隐秘对抗后检索余弦切"),
                C("XG009_2_DestroyMageOrNonhuman", EffectTiming.OnSorceryCast, Script.Enums.TargetKind.Character, false, "打出时选法师或非人类角色"));
            yield return S("XG010", null, null,
                E("XG010_1_SearchBlood", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectTarget, false, "选吸血鬼宿主"),
                E("XG010_1_SearchBlood", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectDeckCard, true, "从牌库选择鲜血"),
                E("XG010_2_SearchEmbrace", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectTarget, false, "选人类宿主"),
                E("XG010_2_SearchEmbrace", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectDeckCard, true, "从牌库选择初拥"));
            yield return S("XG022", null, null,
                E("XG022_5_TapFindShield", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectDeckCard, true, "从牌库选择光能盾"));
            yield return S("XG042", null, null,
                E("XG042_2_ChooseAttachmentHosts", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectEffectMode, false, "打出前选择消灭哪一类宿主上的全部附属"));
            yield return S("XG044", null, null,
                C(null, null, Script.Enums.TargetKind.Area, false, "打出附属时选结附的地区"));
            yield return S("XG019", null, null,
                E("XG019_2_SelectAreaThenModes", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectTarget, false, "先选择两项共用的地区"),
                E("XG019_2_SelectAreaThenModes", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectEffectMode, false, "敌方暴露不足二枚时选择一项"));
            yield return S("XG025", null, null,
                E("XG025_2_MoveAdjacentEnemy", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectTarget, false, "场上和角色封印区发动都选择相邻地区的敌方角色"),
                E("XG025_3_DeathSealSelf", EffectTiming.OnCardDied, ChoiceRequest.Kind.SelectTarget, false, "选定角色后才入栈，没有合法宿主时保留墓地原处"));
            yield return S("XG027", null, null,
                E("XG027_3_PaidGraveyardEntry", EffectTiming.OnCardDied, ChoiceRequest.Kind.ForceChoice, true, "敌方角色死亡时入栈前选择是否从该牌控制者支付1"));
            yield return S("XG046", null, null,
                E("XG046_2_DiscardToPlaceOwnPower", EffectTiming.AttachmentActivated, ChoiceRequest.Kind.SelectActivationCost, true, "由当前发动玩家弃自己的演出或艺术家手牌"));
            yield return S("XG029", null, null,
                E("XG029_2_TransferSealedCard", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectZoneCard, true, "先选择本卡封印牌"),
                E("XG029_2_TransferSealedCard", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectTarget, false, "再选择另一个角色作为新宿主"));
            yield return S("XG032", null, null,
                E("XG032_2_TapAndRecover", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.ForceChoice, true, "本方梦魇实际横置后询问放置复苏标志"));
            yield return S("XG033", null, null,
                E("XG033_1_TraumaDuelAndDestroy", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectTarget, true, "目标敌方玩家选择承受创伤的己方角色"));
            yield return S("XG035", null, null,
                E("XG035_2_SearchOnHostDeath", EffectTiming.OnCardDied, ChoiceRequest.Kind.SelectDeckCard, false, "按死亡时地区检索并放置进场"));
            yield return S("XG021", null, null,
                E("XG021_4_SacrificeSearchRenown", EffectTiming.AttachmentActivated, ChoiceRequest.Kind.SelectDeckCard, false, "根据加成后的上限寻找声望角色"));
            yield return S("BH019", null, null,
                E(null, null, null, true, "额外费用选牺牲的鲜血，死亡触发选至多两个本方吸血鬼。能力待制作"));
            yield return S("BH023", null, null,
                E(null, null, null, true, "快速行动先分配四个时间标志的代价，再选择至多两个模式。能力待制作"));
            yield return S("BQ036", null, null,
                E(null, null, null, true, "现身从库顶选任意数量的合格附属，行动则为对抗选择牺牲的附属。能力待制作"));
            yield return S("BQ095", null, null,
                E(null, null, null, false, "准备步骤抓二之后自选弃一。集团总部区和替代去向待制作"));
            yield return S("BQ107", null, null,
                E(null, null, null, true, "更换核心角色使用游戏外候选，发动核心后另有可支付名誉点的选择。能力待制作"));
            yield return S("XG043", "暗夜密谋", "【暴露】非资产 行动：目标玩家弃两张手牌。",
                E("XG043_2_TargetPlayerDiscardsTwo", EffectTiming.OnSorceryCast, null, false,
                    "事务卡结算时先问「目标玩家」（任意玩家含自己），再由该玩家弃两张；窗类型待网关归因验证"));
            yield return S("XG007", null, null,
                E("XG007_4_DeathToDeckTop", EffectTiming.OnCardDied, null, false, "带时间标志死亡后可在排序窗放弃，接受后将原墓地实例置于牌库顶"),
                E("XG007_3_EnemyLocalDeathDraw", EffectTiming.OnCardDied, null, false,
                    "本地区敌方角色死亡抓牌为强制触发，实测不开窗（`SCN-XG007-LOCAL-ENEMY-DEATH-DRAW` 里 `PendingCount==0`）"));
            yield return S("XG038", null, null,
                    E("XG038_4_EnterDuel", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectHandCard, false,
                        "进场对抗时双方各选一张展示牌"),
                    E("XG038_4_EnterDuel", EffectTiming.EnterTrigger, ChoiceRequest.Kind.ForceChoice, true,
                        "有胜者才由胜者选择本方隐秘或敌方暴露，随后独立判断本方隐秘等级"))
                .Verified("XgNextRoundDsTests.TestXG038_隐秘撤回禁装备与真实进场隐秘对抗",
                    note: "平手反例；胜者奖励窗由 XgStackAndResetTests 的胜负场景验证");
            // 【2026-12-03·DS4.1F 实卡验收】以下六张的窗口由 `XgNextRoundDsTests` 逐张真跑。
            // 纪律：`Kind` 只写**实测到**的那种；目标由发动入口 `targetUid` 直传、未观察网关窗的，
            // 一律留 `null` 并在 `Note` 写明"服务端在 targetUid 为空时才开 SelectTarget"。
            yield return S("XG012", null, null,
                    E("XG012_3_Reattach", EffectTiming.AttachmentActivated, null, false,
                        "「行动2」的目标吸血鬼由发动入口 targetUid 直传（实测未开窗）；"
                        + "`Target.NeedsSelection=true` ⇒ 未传目标时服务端开 SelectTarget，"
                        + "候选排除当前宿主（`ExcludeAttachHost`）"));
            yield return S("XG014", null, null,
                E("XG014_5_DisasterPlacesPower", EffectTiming.OnCardPlayed, ChoiceRequest.Kind.SelectTarget, false,
                    "打出灾难牌时选「已毁灭地区」，实测 SelectTarget 且未毁灭地区不入候选"))
                .Verified("XgNextRoundDsTests.TestXG014_减费混乱隐秘灵体时间标志与灾难触发");
            yield return S("XG017", null, null,
                E("XG017_4_AdvanceOnRenownEntry", EffectTiming.EnterTriggerOther, ChoiceRequest.Kind.SelectTarget, false,
                    "本方声望角色进场时选「目标本方计划」，实测 SelectTarget，候选只列 `CanAdvance` 的计划"))
                .Verified("XgNextRoundDsTests.TestXG017_公开暴露声望排除自身光环与进场推进");
            yield return S("XG026", null, null,
                    E("XG026_3_SacrificeForBarrier", EffectTiming.CharacterActivated, null, false,
                        "「牺牲看场打手」的目标本方附属由发动入口 targetUid 直传（实测未开窗，"
                        + "敌方附属在目标合法性阶段即被拒、不牺牲）；未传目标时服务端按 NeedsSelection 开 SelectTarget"));
            yield return S("XG028", null, null,
                E("XG028_2_ReturnCharacterAndUntap", EffectTiming.AttachmentActivated, ChoiceRequest.Kind.SelectTarget, false,
                    "「行动2，横置」取墓地角色牌，实测 SelectTarget；候选只列本方墓地的角色牌"))
                .Verified("XgNextRoundDsTests.TestXG028_准备磨牌墓地角色入手与隐秘重置独立段",
                    note: "准备阶段磨牌（XG028_1）不开窗");
            yield return S("XG045", null, null,
                    E("XG045_2_ChangeRenown", EffectTiming.AttachmentActivated, ChoiceRequest.Kind.SelectEffectMode, false,
                        "「选一项：获得/失去 1 点声望」实测开两模式窗（目标角色由 targetUid 直传）"),
                    E("XG045_3_TapRenownForExposure", EffectTiming.AttachmentActivated, ChoiceRequest.Kind.FieldMultiPick, false,
                        "横置三张声望角色：实测 FieldMultiPick 且 `MultiMinCards=MultiMaxCards=3`"))
                .Verified("XgNextRoundDsTests.TestXG045_两种声望模式附属正反例与三张横置代价");
            // 【2026-12-03·DS4.1F 第二轮（D4–D6）】
            // XG003 归 `C(...)` 一类：卡文「将**目标**…置于牌库底」是**客户端拖卡选目标**，
            // 服务端只收到带 `targetUid` 的打出意图，结算期实测不再开任何网关窗
            // （`SCN-XG003-DOMAIN-KINDS-BOTTOM-DECK` 里 `PendingCount==0`）。
            // 卡文的三类目标（角色/附属/资产）由 `TargetRules` 三条 ＋ `KindAlt`/`SpecAlt` 声明；
            // 「资产」那一支当前结算复检不认（红例 `SCN-XG003-ASSET-THIRD-KIND`），与本条声明无关。
            yield return S("XG003", null, null,
                C("XG003_3_BottomDeck", EffectTiming.OnSorceryCast, Script.Enums.TargetKind.Character, false,
                    "打出时拖卡选目标（三类：角色/附属/资产）；无魔法领域图标的卡在目标合法性阶段即被拒"));
            yield return N("XG040", null, null,
                "进场触发为强制（`Forced=true`，`SCN-XG040-FORCED-DESTROY-NO-DRAW-WHEN-BEHIND` 实测拒绝放弃仍毁灭）；"
                + "「然后若隐秘等级高于敌方」是结算条件不是询问；持续授予宿主【水域】无决策");
            yield return N("XG047", null, null,
                "撤回与静态「该地区上的所有角色和暗藏者略过重置步骤」均无决策窗（`SCN-XG047-BOTH-SIDES-SKIP-RESET` 实测 `PendingCount==0`）");
            yield return S("XG037", null, null,
                E("XG037_2_NonAsset", EffectTiming.Continuous, null, false,
                    "纯静态词条（隐秘+3/非资产/唯一），无决策窗；`SCN-XG037-SECRET-VALUE-NONASSET-AND-UNIQUE` 里 `PendingCount==0`"));
            yield return S("JZ002", null, null,
                E("JZ002_1_EnterSearchSpaceSpellSealSelf", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectDeckCard, false, "选出符合条件的牌以封印"));
            yield return S("JZ003", null, null,
                E("JZ003_1_EnterPredict1", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectTriggerOrder, true, "进场预测可放弃"),
                E("JZ003_1_EnterPredict1", EffectTiming.EnterTrigger, ChoiceRequest.Kind.Prediction, false, "入栈后的预测"),
                E("JZ003_2_EnemyNonHumanEntersPayFlicker", EffectTiming.EnterTriggerOther, ChoiceRequest.Kind.ForceChoice, true, "支付一次后才入栈"));
            yield return S("JZ004", null, null,
                C(null, null, Script.Enums.TargetKind.Area, false, "打出时指定结附地区"),
                E("JZ004_1_MoveLocalFriendlyToAnotherArea", EffectTiming.AttachmentActivated, ChoiceRequest.Kind.SelectTarget, false, "选择本地本方目标及另一地区"));
            yield return S("JZ011", null, null,
                E("JZ011_1_SacrificeForBarrierAndPredict", EffectTiming.AttachmentActivated, ChoiceRequest.Kind.Prediction, false, "支付牺牲后，预测独立于宿主动作"));
            yield return S("JZ012", null, null,
                E("JZ012_2_PlaceBlackBladeOnOtherInLocal", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectTriggerOrder, true, "初次进场和移入新区都可放弃"),
                E("JZ012_2_PlaceBlackBladeOnOtherInLocal", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectTarget, false, "只选进入地区的另一个角色"));
            yield return S("JZ009", null, null,
                E("JZ009_2_RecruitRaptor", EffectTiming.CharacterActivated, ChoiceRequest.Kind.NumberInput, true, "入栈前选择支付的费用 X"),
                E("JZ009_2_RecruitRaptor", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectDeckCard, false, "仅检索印刷费用等于 X 的猛禽角色"));
            yield return S("JZ010", null, null,
                E("JZ010_2_MoveAndLatentAfterStrike", EffectTiming.OnCardDied, ChoiceRequest.Kind.SelectTarget, true, "本卡袭击致死后可选择另一个地区"));
            yield return S("JZ014", null, null,
                E("JZ014_1_ShowAndPlaceFairy", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectHandCard, false, "原发动者从自己的手牌选择合格仙灵"),
                E("JZ014_1_ShowAndPlaceFairy", EffectTiming.CharacterActivated, ChoiceRequest.Kind.InspectCards, false, "双方确认公开展示后才正面置入发动地区"));
            yield return N("JZ017", null, null, "持续的禁止指定和迟缓授予没有玩家选择");
            yield return S("JZ020", null, null,
                C(null, null, Script.Enums.TargetKind.Area, false, "打出时指定一个地区，再选择牺牲数量和本方仙灵"),
                E("JZ020_1_SacrificeSearchAndTransform", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectDeckCard, false, "检索印刷费用不高于牺牲数量的仙灵角色"));
            yield return S("JZ023", null, null,
                E("JZ023_1_VampireUncover", EffectTiming.UncoverTriggerOther, ChoiceRequest.Kind.SelectPlayer, false, "可指定任意玩家"),
                E("JZ023_1_VampireUncover", EffectTiming.UncoverTriggerOther, ChoiceRequest.Kind.ForceChoice, true, "选目标后可选支付1"),
                E("JZ023_1_VampireUncover", EffectTiming.UncoverTriggerOther, ChoiceRequest.Kind.SelectHandCard, false, "由目标玩家选弃牌"));
            yield return S("JZ027", null, null,
                E("JZ027_1_ControlHumanUntilLeave", EffectTiming.UncoverTrigger, ChoiceRequest.Kind.SelectTarget, false, "指定本地区的人类角色"));
            yield return S("JZ036", null, null,
                C(null, null, Script.Enums.TargetKind.Character, false, "从角色、附属或地区中指定一个对象，然后选择牺牲的角色，可选零张"));
            yield return S("JZ029", null, null,
                C(null, null, Script.Enums.TargetKind.Council, false, "打出时指定本方秘社"),
                E("JZ029_2_EnterTargetPlayerDiscard", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectPlayer, false, "进场指定弃牌玩家"),
                E("JZ029_2_EnterTargetPlayerDiscard", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectHandCard, false, "由目标玩家决定弃哪张手牌"),
                E("JZ029_3_UncoverAllyVampireReturnSelfToHand", EffectTiming.UncoverTriggerOther, ChoiceRequest.Kind.SelectTriggerOrder, true, "回手触发只决定是否入栈"));
            yield return S("JZ032", null, null,
                E("JZ032_2_SacrificeSelfFetchHourglassAttachArea", EffectTiming.CharacterActivated, null, false, "选择本方墓地的诅咒沙漏，窗口类型待归因验证"));
            yield return S("JZ034", null, null,
                E("JZ034_2_PlaceMarkOnDestroyedAreaOnOtherDeath", EffectTiming.OnCardDied, ChoiceRequest.Kind.SelectTarget, false, "只选择已毁灭地区；本地区符合条件时可选"));
            yield return S("JZ040", null, null,
                C(null, null, Script.Enums.TargetKind.Area, false, "打出时指定结附地区"),
                E("JZ040_1_PlaceTimeMarkerThenMaybeDestroyArea", EffectTiming.AttachmentActivated, ChoiceRequest.Kind.SelectTarget, false, "指定角色或附属时可选其他地区"));
            yield return S("JZ042", null, null,
                E("JZ042_1_ReplaceCouncil", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectActivationCost, true, "打出时可分配移除的时间标志，有候选可确认零，无候选直接结算费用"));
            yield return S("JZ043", null, null,
                E("JZ043_1_EnterLockOrDamage", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectTarget, false, "根据目标上的锁定标志自动分支"));
            yield return S("JZ045", null, null,
                E("JZ045_1_EnterChooseOne", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectEffectMode, false, "入栈前选模式"),
                E("JZ045_1_EnterChooseOne", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectTarget, false, "两种模式各选一个本地区角色或暗藏者；消灭模式要求目标已有锁定标志"));
            yield return S("JZ046", null, null,
                C(null, null, Script.Enums.TargetKind.Area, false, "打出时指定结附地区"),
                E("JZ046_1_InspectCovertThenMaybeTapAndLock", EffectTiming.AttachmentActivated, ChoiceRequest.Kind.SelectTarget, false, "选择本地区暗藏者"),
                E("JZ046_1_InspectCovertThenMaybeTapAndLock", EffectTiming.AttachmentActivated, ChoiceRequest.Kind.InspectCards, false, "仅向检视者呈示"));
            yield return S("JZ050", null, null,
                E("JZ050_1_UncoverSearchDeathToGraveyard", EffectTiming.UncoverTrigger, ChoiceRequest.Kind.SelectTriggerOrder, true, "可放弃整个现身触发"),
                E("JZ050_1_UncoverSearchDeathToGraveyard", EffectTiming.UncoverTrigger, ChoiceRequest.Kind.SelectDeckCard, false, "已入栈时选择合法检索牌"));
            yield return S("JZ051", null, null,
                E("JZ051_1_SearchNamelessCorpses", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectDeckCard, false, "从牌库顶八张中的无名尸体选零张或多张"),
                E("JZ051_2_SealThreeCorpsesToReturn", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectTarget, false, "入栈前选择回场地区"),
                E("JZ051_2_SealThreeCorpsesToReturn", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectZoneCard, false, "选择三张墓地里的无名尸体作代价"));
            yield return S("JZ056", null, null,
                C(null, null, Script.Enums.TargetKind.Council, false, "打出时指定本方秘社"),
                E("JZ056_1_ChooseUndeadCategory", EffectTiming.EnterTrigger, ChoiceRequest.Kind.ForceChoice, false, "选择食尸鬼、行尸或骷髅"));
            yield return S("JZ061", null, null,
                E("JZ061_1_SearchAfterimageOnDeath", EffectTiming.OnCardDied, ChoiceRequest.Kind.SelectTriggerOrder, true, "可放弃整个死亡触发"),
                E("JZ061_1_SearchAfterimageOnDeath", EffectTiming.OnCardDied, ChoiceRequest.Kind.SelectDeckCard, false, "按完整卡名选取"),
                E("JZ061_1_SearchAfterimageOnDeath", EffectTiming.OnCardDied, ChoiceRequest.Kind.InspectCards, false, "双方确认已公开的所选牌后才加入手牌"));
            yield return S("JZ062", null, null,
                E("JZ062_2_EnterSearchPurpleNonHumanSealSelf", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectDeckCard, false, "选择符合费用、颜色和子类别的牌"));
            yield return S("JZ001", null, null,
                E("JZ001_1_EnemyTapPayFlicker", EffectTiming.OnTapped, ChoiceRequest.Kind.SelectTarget, true, "先检查能否支付，再选择全场本方法师"),
                E("JZ001_1_EnemyTapPayFlicker", EffectTiming.OnTapped, ChoiceRequest.Kind.ForceChoice, true, "目标确认后问是否支付2，支付后才入堆叠"));
            yield return S("JZ018", null, null,
                E("JZ018_B_Maneuver", EffectTiming.ManeuverTrigger, null, true, "保留既有机动选择；本批持续规则不新增选择窗，机动窗归因未在本批实测"));
            yield return S("JZ028", null, null,
                E("JZ028_2_EnemyDiscardSearchTop", EffectTiming.OnDiscard, ChoiceRequest.Kind.SelectDeckCard, false, "只下发顶4中的合法候选"),
                E("JZ028_2_EnemyDiscardSearchTop", EffectTiming.OnDiscard, ChoiceRequest.Kind.InspectCards, false, "双方确认已公开的所选牌后才暗藏入场"));
            yield return N("JZ033", "蚀日星魔", "额外费用：每有一个已毁灭的地区，正面打出蚀日星魔的所需费用减少2。 进场强制触发：对已毁灭地区上的所有角色造成一点伤害。", "固定群体不指定目标，减费不额外选择");
            // 卡文必须与 `JZ055_chuanqiluomu.tres` 的 `Effects` 拼接串逐字一致（`ChoiceSpecTextSource.Drift` 比对）
            yield return S("JZ055", "传奇落幕", "传奇落幕不能被响应。 快速行动：消灭目标独有角色。",
                C("JZ055_2_DestroyUnique", EffectTiming.OnSorceryCast, Script.Enums.TargetKind.Character, false, "快速与禁止响应分别声明，打出意图指定独有角色"));
            yield return S("JZ063", null, null,
                E("JZ063_1_TapLocalEyes", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectTarget, true, "进场后锁定本地区实际有眼图标的角色；从封印区打出先选地区并校验正常费用和忠诚"));
            // 卡文必须与资源逐字一致（`ChoiceSpecTextSource.Drift` 会比对）：此前这里是**转述**，
            // 与 `JZ067_shiyi.tres` 的原文不同 ⇒ 该卡一进入验收范围就报 `ChoiceTextDrift`。
            yield return S("JZ067", "失忆", "行动：目标玩家随机选择一张手牌，展示该牌并将其置于拥有者牌库顶。预测2。若你操控梦魇角色，你可以令该玩家洗牌。",
                C("JZ067_1_RandomTopPredict", EffectTiming.OnSorceryCast, Script.Enums.TargetKind.Player, false, "打出时指定玩家"),
                E("JZ067_1_RandomTopPredict", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.Prediction, false, "先预测2"),
                E("JZ067_1_RandomTopPredict", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.ForceChoice, true, "有梦魇才问是否洗牌，不用支付数字输入框"));
            yield return S("JZ068", null, null,
                E("JZ068_3_Inspected", EffectTiming.OnInspected, ChoiceRequest.Kind.SelectTarget, false, "检视者选择自己在事件地区的正面角色"),
                E("JZ068_4_Destroyed", EffectTiming.OnDestroyed, ChoiceRequest.Kind.SelectTarget, false, "消灭者选择自己在事件地区的正面角色"));
            yield return S("JZ070", null, null,
                E("JZ070_2_SearchTattoo", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectTarget, false, "入栈前指定本地区人类"),
                E("JZ070_2_SearchTattoo", EffectTiming.CharacterActivated, ChoiceRequest.Kind.ForceChoice, false, "结算时选择牌库或墓地"),
                E("JZ070_2_SearchTattoo", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectDeckCard, false, "从选定区域寻找纹身附属"));
            yield return S("JZ071", null, null,
                E("JZ071_2_SelfPredictAndSeal", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectTarget, false, "自身进场时先指定阴阳师"),
                E("JZ071_2_SelfPredictAndSeal", EffectTiming.EnterTrigger, ChoiceRequest.Kind.Prediction, false, "预测3后封印牌库顶牌"),
                E("JZ071_3_ShikigamiPredictAndSeal", EffectTiming.EnterTriggerOther, ChoiceRequest.Kind.SelectTarget, false, "本方式神进场时先指定阴阳师"),
                E("JZ071_3_ShikigamiPredictAndSeal", EffectTiming.EnterTriggerOther, ChoiceRequest.Kind.Prediction, false, "预测3后封印牌库顶牌"));
            yield return S("JZ072", null, null,
                C(null, null, Script.Enums.TargetKind.Area, false, "打出时指定结附地区"));
            yield return S("MSJZ01", null, null,
                E("MSJZ01_1_RecruitRaptor", EffectTiming.CouncilActivated, ChoiceRequest.Kind.SelectActivationCost, true, "发动前选择要牺牲的资产"),
                E("MSJZ01_1_RecruitRaptor", EffectTiming.CouncilActivated, ChoiceRequest.Kind.SelectDeckCard, false, "结算时寻找精确副名的牌"),
                E("MSJZ01_1_RecruitRaptor", EffectTiming.CouncilActivated, ChoiceRequest.Kind.InspectCards, false, "双方确认已公开的所选牌后才加入手牌"));
            yield return S("MSJZ02", null, null,
                E("MSJZ02_1_SummonFairy", EffectTiming.CouncilActivated, ChoiceRequest.Kind.SelectTarget, false, "发动时选择生成仙灵斗士的地区"));
            yield return S("MSJZ03", null, null,
                E("MSJZ03_1_TimeMarker", EffectTiming.CouncilActivated, ChoiceRequest.Kind.SelectTarget, false, "指定一个角色、附属或地区"),
                E("MSJZ03_2_PendulumPriest", EffectTiming.CouncilActivated, ChoiceRequest.Kind.SelectTarget, false, "先指定生成钟摆祭司的地区"),
                E("MSJZ03_2_PendulumPriest", EffectTiming.CouncilActivated, ChoiceRequest.Kind.SelectZoneCard, true, "再选择作为弃置代价的鸣钟教派手牌"));
            yield return S("MSJZ04", null, null,
                E(null, null, ChoiceRequest.Kind.SelectDeckCard, true, "起手前在同一个私有窗口确认零至五张不同名梦魇"),
                E("MSJZ04_2_ConcealNightmare", EffectTiming.OnCardDied, ChoiceRequest.Kind.ForceChoice, true, "本方宿主死亡时询问是否支付1"),
                E("MSJZ04_2_ConcealNightmare", EffectTiming.OnCardDied, ChoiceRequest.Kind.SelectZoneCard, false, "结算时选择封印在本秘社上的梦魇"));
            // 卡文必须与 `JZ006_shikonglangchao.tres` 的 `Effects` 拼接串逐字一致（`ChoiceSpecTextSource.Drift` 比对）
            yield return S("JZ006", "时空浪潮", "行动：选择一个地区，将该地区上的所有角色和暗藏者移回其拥有者手中，然后移除该地区上的所有指示物标志，但势力标志除外。 FAQ： ◆时空浪潮的能力可以移除该地区上的时间及毁灭标志。",
                C("JZ006_1_BounceArea", EffectTiming.OnSorceryCast, Script.Enums.TargetKind.Area, false, "打出意图携带目标地区"));
            yield return S("JZ025", "卡迪纳猎杀者", "进场触发：目标玩家随机选择一张手牌，将该牌封印在卡迪纳猎杀者上。",
                E("JZ025_1_RandomSeal", EffectTiming.EnterTrigger, null, true, "入栈前选择玩家；随机手牌不由玩家选择，窗口类型待网关归因验证"));
            yield return N("JZ026", "袖中毒物", "隐匿 不能被装备结附 触发：当袖中毒物在暗藏者状态被敌方玩家检视或消灭时，若你的资产区具有【蓝蓝】，则随机消灭一个本地区上印刷费用最低的敌方角色。", "触发无指定目标，随机选择由服务端完成");
            yield return N("JZ035", null, null, "固定群体，无玩家选择");
            yield return S("JZ073", "道祖神", "公开 不能移动 结附于目标地区 持续：道祖神的防御力等于其所结附地区上的本方势力标志数量。 行动1，横置：本地区的所有角色失去屏障，且不能再获得屏障直到回合结束。",
                E(null, null, null, false, "卡级结附目标为地区；窗口类型待归因验证，新激活能力无额外决策窗"));
            yield return S("WM038", null, null,
                E(null, null, null, false, "卡级打出目标为人类角色，窗口类型待归因验证；进场放标志无需选择"),
                E("WM038_3_TapSacCultistDiscount", EffectTiming.AttachmentActivated, null, false, "既有牺牲邪教徒代价选择；本批不宣称窗口行为已验证"));
            yield return N("WM073", null, null, "全场固定集合，不指定目标");
            yield return S("WM085", null, null,
                C("WM085_1_SearchAfterSacrifice", EffectTiming.OnSorceryCast, Script.Enums.TargetKind.Area, false, "打出意图携带进场地区"),
                E(null, null, ChoiceRequest.Kind.SelectHandCards, false, "打出前多选四个角色支付费用"),
                E("WM085_1_SearchAfterSacrifice", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectDeckCard, false, "结算检索异界角色；无候选时不开空窗"));
            yield return S("WM087", null, null,
                C("WM087_2_WatchDeaths", EffectTiming.OnSorceryCast, Script.Enums.TargetKind.Area, false, "打出时选地区，回收按登记兑现"));
            yield return S("WM091", null, null,
                E(null, null, null, false, "卡级打出目标为本方秘社，窗口类型待归因验证"),
                C("WM091_3_SacrificeTransfer", EffectTiming.AttachmentActivated, Script.Enums.TargetKind.Character, false, "发动意图指定目标角色后先支付牺牲"));
            yield return S("WM076", null, null,
                E("WM076_1_OpponentTakesControl", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectTarget,
                    false, "进场收集时选择敌方玩家；检视许可本身不另开选择窗"));
            yield return S("WM093", null, null,
                E("WM093_1_DuelBothSides", EffectTiming.AttachmentActivated, ChoiceRequest.Kind.SelectHandCard,
                    false, "双方分别秘密选展示牌；仅一张手牌时不弹窗，无牌则对抗不发生"),
                E("WM093_1_DuelBothSides", EffectTiming.AttachmentActivated, ChoiceRequest.Kind.ForceChoice,
                    false, "非平手时由胜者选择隐秘或暴露奖励；平手无奖励窗"));
            // JZ 批 L：模式打出与收藏行动分属不同阶段；行为用例分别核对各阶段的实际请求。
            yield return S("JZ007", "咒法古卷",
                "选择一项： ·借阅：结附于目标角色 触发：当咒法古卷因受此结附的角色闪烁而进入墓地时，将咒法古卷改为收藏，然后抓两张牌。 ·收藏：结附于本方秘社 行动1，横置：预测1。",
                E(null, null, ChoiceRequest.Kind.SelectEffectMode, false, "打出先选择借阅/收藏"),
                E(null, null, ChoiceRequest.Kind.SelectTarget, false, "模式选定后，仅选择该模式的合法宿主"),
                E("JZ007_3_ActivatePredict1", EffectTiming.AttachmentActivated, ChoiceRequest.Kind.Prediction,
                    false, "收藏行动结算时预测1；墓地触发回收藏与抓牌无需额外决策窗"));
            yield return S("JZ066", null, null,
                E("JZ066_3_SealAfterEnteringGraveyard", EffectTiming.OnEnterGraveyard, ChoiceRequest.Kind.SelectTarget,
                    true, "先进入墓地，触发入栈前由本方选择水域地区；可放弃触发"));
            yield return S("JZ069", "失控的人潮", "公开 非资产 进场触发：遏制X，X等于本地区人类角色数量之和。",
                E("JZ069_3_CurbLocalHumans", EffectTiming.EnterTrigger, ChoiceRequest.Kind.CurbMarks,
                    false, "遏制由对手选择移除势力标志；不足时沿用 CurbRule 的牺牲流程。无标志或无可选角色时不额外开空窗"));
            // ---- 进场/触发类 ----
            yield return S("JC004", "力场法师",
                "进场触发：选择本地区的目标角色。横置该角色。若该角色已横置，则改为将其移回其拥有者手上。",
                E("JC004_1_TapOrBounceLocalCharacter", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectTarget,
                    false, "进场触发选本地区目标角色；已横置则同一窗内改为回手（替代分支，不另开窗）"))
                .Verified("JCRealCardChoiceTests.TestJC004_EnterTrigger_AsksLocalTargetAndAttributable",
                    phase: ChoicePhase.TurnManager,
                    note: "实测：选目标在**入堆栈之前**由 TurnManager 发起（引擎不在结算深度内），归因靠请求自带的 SourceUid 反查卡数据");

            yield return S("JC009", "远东六号科研所",
                "结附于本方秘社 进场触发：将目标角色封印在远东六号科研所上，然后遏制1。",
                E("JC009_1_SealTargetThenCurb", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectTarget,
                    false, "进场选目标角色封印；未成功封印则后续遏制1不结算（ThenDependent 口径）"));

            yield return S("JC031", "唤灵师",
                "触发：每当另一个本方角色死亡时，你可以令目标玩家弃一张手牌。若死亡的是吸血鬼角色，则改为可以令目标玩家随机弃一张手牌。该能力每回合只能发动一次。",
                E("JC031_1_DiscardOnAllyDeath", EffectTiming.OnCardDied, ChoiceRequest.Kind.SelectPlayer,
                    true, "「你可以令目标玩家弃一张手牌」＝可选；随机/非随机是同窗内的替代分支"));

            yield return S("JC034", "心兽之道",
                "结附于本方秘社 你只能操控至多一个道途。持续：当你赢得一次战斗对抗时，若有本方吸血鬼角色参与了这次战斗对抗，你可以令目标对手弃一张手牌。",
                E("JC034_C_CombatWonDiscardIfAllyVampire", EffectTiming.ContinuousDirect,
                    ChoiceRequest.Kind.ForceChoice,
                    true, "『持续』能力直接结算：满足条件先问**控制者**『是否发动』（两按钮，无输入框）；不入堆叠、不进触发排序窗"),
                E("JC034_C_CombatWonDiscardIfAllyVampire", EffectTiming.ContinuousDirect,
                    ChoiceRequest.Kind.SelectHandCard,
                    true, "选『发动』后由**目标对手**自选弃哪张（2 人局对手唯一，不再单独弹选玩家窗）；结束即续算，全程零堆叠条目"));

            yield return S("JC044", "灾难使者",
                "时间标志1 行动，自本方卡牌上移除一个时间标志：遏制1。（目标玩家选择并移除一个他所拥有的势力标志）",
                E("JC044_B_RemoveTimeMarkerToCurb", EffectTiming.CharacterActivated, ChoiceRequest.Kind.CurbMarks,
                    false, "遏制1：由被遏制者按地区分配移除其势力标志（发问对象是对手，不是来源控制者）；"
                        + "呈现＝复用 `TargetSelectionWindow`（与机动同款：标题「遏制」＋「已移除（n/X）」＋「确认分配」），"
                        + "分配只在场上点地区（左键 +1 / 右键 −1，走 `ArenaOl._Input` 的矩形命中）"));

            yield return S("JC081", "亚洛尔",
                "灵体 除装备与祝福外不受附属 额外费用：展示任意数量的手牌，你每展示一张【圣贤】牌或者具有【圣】图标的牌，亚洛尔的所需费用就减少1。",
                E(null, null, ChoiceRequest.Kind.SelectHandCards,
                    true, "额外费用在**打出时**询问（不在效果结算内，故 EffectId/Timing 为空）；可一张都不展示"));

            yield return S("JC083", "睿智的斯芬克司",
                "准备步骤触发：选择一个数字，然后展示你牌库顶的一张牌。若所展示的牌的印刷费用和你选择的数字相同，则将该牌置于你手中。若不相同，将所展示的牌置于你的牌库底。",
                E("JC083_A_GuessTopDeckCost", EffectTiming.OnTurnStarted, ChoiceRequest.Kind.NumberInput,
                    false, "「选择一个数字」＝数值输入框"))
                .Verified("JCRealCardChoiceTests.TestJC083_TurnStart_NumberInputAttributable",
                    phase: ChoicePhase.EffectEngine,
                    note: "挂起续算型输入窗——ResolveEffect 已返回（深度 0）但归属仍是这条效果，由引擎发起；"
                        + "补之前该请求不带来源，前端也无法显示是哪张卡在问");

            yield return S("JC104", "占卜师",
                "进场触发：预测3。（检视你牌库顶的三张牌，将其中任意数量的牌以任意顺序至于你的牌库顶，将其余的牌以任意顺序置于你的牌库底。）",
                E("JC104_1_Predict3", EffectTiming.EnterTrigger, ChoiceRequest.Kind.Prediction,
                    false, "预测3：任意数量置顶、其余置底（一次窗内完成）"))
                .Verified("JCRealCardChoiceTests.TestJC104_EnterTrigger_PredictWindowIsInsideResolution",
                    phase: ChoicePhase.EffectEngine,
                    note: "实测：预测窗在 `Predict` 动词内发起，处于 ResolveEffect 调用栈内（与 JC004 的入栈前选目标形成对照）");

            // 【2026-10-29·棕色卡核查补登记】卡文「每位玩家各牺牲一个附属」不含判据词表里的 12 个决策词，
            // 但确实要问玩家（每位玩家各一次场上点选）⇒ 判据① 不会命中，属"靠人工判读补登记"的一类。
            yield return S("JC113", "无形捣蛋精",
                "灵体 进场强制触发：每位玩家各牺牲一个附属。",
                E("JC113_A_EnterEachPlayerSacrificesAttachment", EffectTiming.EnterTrigger,
                    ChoiceRequest.Kind.SelectTarget, false,
                    "每位玩家各选一个自己的附属（先手先选、选定后一起牺牲）；没有附属的玩家跳过、不发请求"));

            yield return S("JC119", "守秘人",
                "现身触发：将你的一张手牌背面朝上封印在守秘人上。（你的对手不能检视该牌） 死亡触发：展示封印在守秘人上的所有牌，你可以打出其中一张牌，视作他具有【快速】且不需要支付其费用（但仍需满足忠诚需求）。将不打出的牌移回其拥有者手上。",
                E("JC119_1_SealHandFaceDown", EffectTiming.UncoverTrigger, ChoiceRequest.Kind.SelectHandCard,
                    false, "现身的封印：从自己手牌选一张背面封印"),
                E("JC119_2_RevealSealedAndFreePlayOne", EffectTiming.OnCardDied,
                    ChoiceRequest.Kind.SelectHandCard,
                    true, "死亡时「可以打出其中一张」：`RevealSealedAndQueueFreePlayViaGatewayAsync` 下发 "
                        + "`SelectHandCard`（ForceChoice=false ⇒ 可放弃）；先公开展示封印牌，再问打哪张；"
                        + "由死亡时控制者选择本次回手的各方封牌，仍校验忠诚；免额外费用，有可选奖励时以 ForceChoice 声明；"
                        + "【B-JC119-2】选中之后**还有一层**取决于被免费打出的那张牌是什么："
                        + "行动型事务卡（`TargetRules` 只允许地区）⇒ 追加 `SelectTarget`（地区候选）；"
                        + "角色卡 ⇒ 追加 `SelectTarget`（落点地区）；附属/需卡目标的卡 ⇒ 追加 `SelectTarget`（卡目标）；"
                        + "模式卡/多目标卡 ⇒ 走服务端驱动的模式窗/逐槽窗；无目标卡 ⇒ 直接打出"));

            yield return S("JC121", "空鸣御守",
                "公开 灵体 不能移动 进场触发：将空鸣御守结附于位于本地区的目标本方角色。 触发：每当受此结附的角色将受到伤害时，该伤害改为对空鸣御守造成。",
                E("JC121_C_EnterAttachToLocalAlly", EffectTiming.EnterTrigger, ChoiceRequest.Kind.SelectTarget,
                    false, "进场选本地区目标本方角色并结附；伤害转移是替代语义，不另弹窗"));

            // ---- 事务/快速行动：打出时选目标 ----
            yield return S("JC005", "裂解术",
                "快速行动：消灭目标结附于角色的附属。若你的资产区具有【心】，则改为消灭目标附属。",
                C("JC005_1_DestroyAttachment", EffectTiming.OnSorceryCast, Script.Enums.TargetKind.Attachment,
                    false, "选目标附属；「改为」是同窗内的替代条件，不另开窗"));

            yield return S("JC008", "灵能激发",
                "快速行动：本回合中，目标角色获得+1防御力和［黑刀］。",
                C("JC008_1_GainDefenseAndBlackBlade", EffectTiming.OnSorceryCast, Script.Enums.TargetKind.Character,
                    false, "选目标角色；卡文里的「分配」只出现在 FAQ（分配战斗伤害阶段），不是本卡的窗"));

            yield return S("JC021", "狭路相逢",
                "只能在行动阶段打出。 快速行动：选择目标本方角色和/或目标敌方角色，将这些角色移动到目标地区。",
                E("JC021_1_MoveTargetsToChosenArea", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.FieldMultiPick,
                    false, "一个窗多选：角色（本方/敌方）+ 目标地区，与 FieldMultiPick 的 JC021 专用口径一致"));

            yield return S("JC050", "丧钟回响",
                "行动：选择一个地区，消灭该地区上的所有角色和暗藏者。",
                C("JC050_1_DestroyAllInChosenArea", EffectTiming.OnSorceryCast, Script.Enums.TargetKind.Area,
                    false, "先选地区，再对这一地区群体消灭（消灭本身不再逐个发问）"));

            yield return S("JC062", "调查档案",
                "快速行动：检视至多两个目标暗藏者。抓一张牌。",
                E("JC062_1_InspectUpToTwoCoverts", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.FieldMultiPick,
                    true, "第一窗：一个窗内多选**暗藏者**（至多两个、可零个；FAQ：即使没有暗藏者也能只为抓一张牌而打出）"),
                E("JC062_1_InspectUpToTwoCoverts", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.InspectCards,
                    true, "第二窗：把选中的暗藏者翻给施术者检视"
                        + "——【2026-10-29 实测】原声明只写了一个 `FieldMultiPick`；真实卡是**先多选、再检视**两窗"))
                .Verified("TestJC062_检视确认前不抓牌且延后结算可续",
                    note: "检视窗确认前不抓牌（`_deferredSorcery` 延后），确认后抓 1 张");

            yield return S("JC063", "警车追捕",
                "快速行动：选择一项： 将目标角色潜伏。 将目标暗藏者移回其拥有者手上。",
                E(null, null, ChoiceRequest.Kind.SelectEffectMode,
                    false, "「选择一项」在**打出时、付费之前**决定（入堆叠后不可改），故不在效果结算内；"
                         + "两个模式各自的目标窗是否存在，待行为用例确认"));

            yield return S("JC065", "审问嫌疑人",
                "快速行动：选择目标地区，然后目标对手牺牲一个位于该地区的暗藏者。遏制1。",
                C("JC065_A_OpponentSacrificesCovertInArea", EffectTiming.OnSorceryCast, Script.Enums.TargetKind.Area,
                    false, "第一步：客户端拖卡选地区，服务端同时锁定唯一合法对手，有屏障则不能指定。"),
                E("JC065_A_OpponentSacrificesCovertInArea", EffectTiming.OnSorceryCast,
                    ChoiceRequest.Kind.SelectTarget,
                    false, "第二步：由**对手**牺牲该地区的暗藏者（发问对象是对手，`SacrificeChoice` 动作 ⇒ "
                        + "`CollectSacrificePicksViaGatewayAsync` 下发 `SelectTarget`，ForceChoice=true）；"
                        + "无暗藏者时该步跳过、不发请求（FAQ：仍可仅为遏制1 打出）"));

            yield return S("JC127", "终局",
                "行动：选择目标地区，移除该地区上的所有势力标志。然后若该地区有三个或更多时间标志，则消灭该地区上的所有角色。",
                C("JC127_1_ClearPowerMarksThenDestroyAll", EffectTiming.OnSorceryCast, Script.Enums.TargetKind.Area,
                    false, "选目标地区；「然后若」是同窗选定后的结算分支，不再发问"));

            yield return S("JC132", "构筑静态障壁",
                "行动：选择目标地区，横置所有位于该地区的角色。",
                C("JC132_1_TapAllInChosenArea", EffectTiming.OnSorceryCast, Script.Enums.TargetKind.Area,
                    false, "选目标地区后群体横置"));

            yield return S("JC118", "停战协议",
                "只能在行动阶段打出。 快速行动：选择目标地区，本回合中该地区略过对抗阶段。",
                C("JC118_1_SkipAllCombatsInAreaThisTurn", EffectTiming.OnSorceryCast, Script.Enums.TargetKind.Area,
                    false, "选目标地区"));

            // ---- 双槽 / 多步 ----
            yield return S("JC092", "死灵召唤",
                "行动：选择一个地区，将你墓地中的目标角色牌以暗藏者状态置于该地区。",
                E("JC092_1_ReviveGraveyardCharacterCovert", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.MultiTargetSlot,
                    false, "第一次槽请求（同一 OrderContextId 下的逐槽选择）"),
                E("JC092_1_ReviveGraveyardCharacterCovert", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.MultiTargetSlot,
                    false, "第二次槽请求：地区槽 + 墓地角色卡槽＝**两槽分两次**（【2026-10-29 实测】原声明只写了一条）"),
                E("JC092_1_ReviveGraveyardCharacterCovert", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.ConfirmTargets,
                    false, "选完槽后再下发 `ConfirmTargets` 确认，确认后才入堆叠（原声明漏了这一窗）"));

            yield return S("JC133", "操控死尸",
                "行动：选择目标地区，令你墓地中的目标角色牌正面进场并置于该地区，该角色额外具有不死生物类别。",
                E("JC133_1_ReviveGraveyardCharacterFaceUp", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.MultiTargetSlot,
                    false, "第一次槽请求（与 JC092 同构，只是正面进场）"),
                E("JC133_1_ReviveGraveyardCharacterFaceUp", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.MultiTargetSlot,
                    false, "第二次槽请求（地区槽 + 墓地角色卡槽）——【2026-10-29 实测】原声明只写了一条"),
                E("JC133_1_ReviveGraveyardCharacterFaceUp", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.ConfirmTargets,
                    false, "确认面板（与 JC092 同构）——【2026-10-29 实测】原声明漏了这一窗"));

            yield return S("JC117", "红眼航班",
                "结附于本方秘社 快速行动1，横置：将目标本方角色移动到目标地区。该能力只能在行动阶段发动。",
                E("JC117_1_MoveFriendlyToTargetArea", EffectTiming.AttachmentActivated, ChoiceRequest.Kind.SelectTarget,
                    false, "两次 `SelectTarget`：先选目标本方角色（卡目标），再选目标地区（`NeedsAreaTarget`，"
                        + "`TurnManager.ActivateAbilityWithChoicesAsync` 第 ① 步就发地区请求）；"
                        + "地区候选已排除该角色当前所在地（`AreaTargetExcludesCardArea`＝FAQ『不能原地移动』）；"
                        + "【B-JC117-1】该能力是**快速**（有优先权即可，**对手行动步骤也能发动**）＋白名单『行动阶段』，"
                        + "窗口种类不变，只是门禁不再限死「自己的行动步骤」"));

            // ---- 玩家目标 / 代价 / 模式 ----
            yield return S("JC128", "替罪羊",
                "行动：选择目标敌方玩家，除非他选择并移除三个他所拥有的势力标志，否则该玩家牺牲一个角色。",
                C("JC128_A_BribeOrSacrifice", EffectTiming.OnSorceryCast, Script.Enums.TargetKind.Player,
                    false, "第一步「选择目标敌方玩家」是客户端选玩家，服务端不发请求"),
                E("JC128_A_BribeOrSacrifice", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectTarget,
                    false, "第二步由**对手**二选一（移除三标志／牺牲角色），发给 seat=2 的 `SelectTarget`"
                        + "——【2026-10-29 实测纠正】原声明写的是 `SelectPlayer`，真实卡发出的是 `SelectTarget`；"
                        + "声明写错会被当成「已验过」，故此处以实测为准"));

            yield return S("JC093", "怨灵咒刃",
                "结附于目标角色 快速行动，牺牲一个角色：受此结附的角色获得［黑刀］［黑星］直到回合结束。该能力每回合至多只能发动两次。",
                E("JC093_1_SacrificeGrantHostBladeStar", EffectTiming.AttachmentActivated,
                    ChoiceRequest.Kind.SelectActivationCost,
                    false, "「牺牲一个角色」是发动代价，走激活代价窗；「至多两次」是次数限制，不产生窗"));

            yield return S("JC134", "审判",
                "行动：每位玩家牺牲一个资产。",
                E("JC134_A_EachPlayerSacrificesAsset", EffectTiming.OnSorceryCast,
                    ChoiceRequest.Kind.SelectTarget,
                    false, "每位玩家各选一个资产牺牲：seat=1 一个窗"),
                E("JC134_A_EachPlayerSacrificesAsset", EffectTiming.OnSorceryCast,
                    ChoiceRequest.Kind.SelectTarget,
                    false, "seat=2 一个窗——【2026-10-29 实测】原本只声明了一条，真实卡是**两位玩家各一个窗**"));

            yield return S("JC082", "索亚之书",
                null, // 卡文由ChoiceSpecTextSource读取真实资源，不另抄模式分隔符。
                E(null, null, ChoiceRequest.Kind.SelectEffectMode,
                    false, "「选择一项」在打出时决定（借阅/收藏）。【2026-11-05 已由行为用例确认】"
                         + "选『借阅』后**再**发 `SelectTarget` 选结附角色（候选仅场上角色、不含秘社）——"
                         + "见 `JCBugfixBatchTests.TestBug3d`：它同时锁住「模式窗先于目标窗」的**顺序**"));

            // ---- 目标在打出时选定（不在效果结算内）----
            yield return S("JC036", "初拥",
                "结附于目标印刷类别为人类的角色 持续：你获得受此结附角色的控制权，将该角色的人类类别改为吸血鬼类别。",
                E(null, null, ChoiceRequest.Kind.SelectTarget,
                    false, "结附目标由 TargetRules 在**打出时**选定，不经过任何 EffectData 结算"));

            yield return S("JC073", "苏族捕梦网",
                "结附于目标角色 持续：受此结附的角色获得［白眼］和屏障（不能被敌方的卡牌或能力指定为目标）。",
                E(null, null, ChoiceRequest.Kind.SelectTarget,
                    false, "结附目标在打出时选定；卡文里的「指定」是屏障的能力描述，不是本卡发问"));

            yield return S("JC114", "好奇的黑客",
                "行动1，横置：目标玩家展示其手牌。你可以从中选择一张，并牺牲好奇的黑客，若你如此做，该玩家弃掉你所选择的牌。",
                E("JC114_1_RevealHandOptionalSacrificeDiscard", EffectTiming.CharacterActivated,
                    ChoiceRequest.Kind.SelectPlayer,
                    false, "先选目标玩家（其手牌随后展示）"),
                E("JC114_1_RevealHandOptionalSacrificeDiscard", EffectTiming.CharacterActivated,
                    ChoiceRequest.Kind.InspectCards,
                    false, "「展示其手牌」：就地呈现 + 等『确认』（`Inspect` + `PauseForConfirm`）后才继续牺牲/弃牌。"
                        + "**不可取消**（S07 用户裁定：效果开始结算后只有卡文写「可以」的才能取消；展示是既成事实）。"
                        + "B-JC114-2：目标玩家＝施术者本人时该窗不下发（自己的手牌本就可见）"),
                E("JC114_1_RevealHandOptionalSacrificeDiscard", EffectTiming.CharacterActivated,
                    ChoiceRequest.Kind.NumberInput,
                    true, "「你可以…牺牲好奇的黑客」：0/1 二选一（不牺牲则后续整段跳过）。"
                        + "【S07 实测】此前只写在 SelectHandCard 的 Note 里、没有独立声明"),
                E("JC114_1_RevealHandOptionalSacrificeDiscard", EffectTiming.CharacterActivated,
                    ChoiceRequest.Kind.SelectHandCard,
                    true, "「你可以从中选择一张」：**由施术者**从目标玩家手牌里指定（`PromptDiscard(弃牌者, 选择者＝施术者)`）；"
                        + "可放弃（不牺牲自己、不弃牌）。前面另有一次『展示其手牌』的就地呈现窗（`Inspect` + `PauseForConfirm`）；"
                        + "【B-JC114-2】**目标玩家＝施术者本人**时那次展示窗不下发（自己的手牌本就可见），"
                        + "故本卡的选择窗个数随目标而变"))
                .Verified("TestJC114_三段挂起逐段保持持锁且后段未执行",
                    note: "三段实测：InspectCards → NumberInput → SelectHandCard，逐段 AwaitingInput 且持锁不丢");

            // 【2026-10-29·棕色卡核查补登记】下面 8 张是「卡文用『目标…』而不是 12 个决策词」的一类，
            // 判据① 的**关键词判据**看不到它们（`ChoiceSpecAuditTests` 头注释已声明该判据不完备）。
            // 本轮按行为路径逐张判读后补登记；`Kind` 由源码路径确认（不是猜）。
            yield return S("JC122", "哈克·亚当斯",
                "快速行动2：在目标角色或暗藏者上放置一个锁定标记。持续：只要哈克·亚当斯在场，所有具有锁定标记的角色或暗藏者不能翻面。",
                E("JC122_1_PlaceLockMarker", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectTarget,
                    false, "选目标角色或暗藏者（含自身）；第二条『持续：不能翻面』是静止规则，不弹窗"));

            yield return S("JC123", "饮魂者朱迪",
                "快速行动2：在目标角色或暗藏者上放置一个锁定标记。持续：只要饮魂者朱迪在场，所有具有锁定标记的角色或暗藏者失去所有［黑星］和［白星］能力图标。",
                E("JC123_1_PlaceLockMarker", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectTarget,
                    false, "选目标角色或暗藏者（含自身）；第二条『失去图标』是持续抑制，不弹窗"));

            yield return S("JC124", null, null,
                E("JC124_1_PlacePhilosopherStone", EffectTiming.CharacterActivated, ChoiceRequest.Kind.SelectTarget,
                    false, "行动3：选目标角色（含自身）。"
                        + "【2026-10-29 修正】原还列了 JC124_2 的一条期望，与其自身 Note「**不询问玩家**，故无可选窗」矛盾"
                        + "——`Target.NeedsSelection=false` + 动作仅为回场，全程不发任何请求 ⇒ 该条期望已删除"
                        + "（列了就必须真出现，`Verify` 会因为「实际没有」判失败）"));

            yield return S("JC129", "操控心智",
                "行动：你获得目标敌方角色的控制权直到回合结束。",
                C("JC129_1_GainControlUntilEndOfTurn", EffectTiming.OnSorceryCast, Script.Enums.TargetKind.Character,
                    false, "打出时选目标敌方角色"));

            yield return S("JC130", "深入研究",
                "行动：抓两张牌，然后弃一张手牌。",
                E("JC130_1_DrawTwoDiscardOne", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectHandCard,
                    false, "弃牌由弃牌者自己从手牌选（Discard『自选』）"))
                .Verified("TestJC130_弃牌窗挂起时状态与持锁",
                    note: "挂起期间抓 2 已完成、弃 1 未发生；回包后 −1 且持锁归零");

            yield return S("JC131", "空投物资",
                "行动：从你的牌库中寻找一张牌，将该牌置于你的手中，然后洗牌。",
                E("JC131_1_SearchAny", EffectTiming.OnSorceryCast, ChoiceRequest.Kind.SelectDeckCard,
                    true, "检索窗：可放弃（放弃则不洗牌）"));

            yield return S("JC135", "余震",
                "额外费用：支付X费。 快速行动：消灭目标印刷费用为X的附属。",
                C("JC135_1_DestroyAttachmentCostX", EffectTiming.OnSorceryCast, Script.Enums.TargetKind.Attachment,
                    false, "打出时选目标附属（X＝该附属的印刷费用，付费在入堆叠之前，故窗在效果结算之外"));

            // ---- 判过、但不产生决策窗 ----
            yield return N("JC077", "庇佑圣灵",
                "灵体 触发：每当一个位于本地区，且非灵体的本方角色将受到伤害时，该伤害改为对庇佑圣灵造成。",
                "「改为」是伤害承接方的替代语义：由引擎自动改道，不询问任何玩家");

            // ---- 【S07】XQ 侧：只并入本单点名的两张（XQ 全包覆盖度仍是未完成项，
            //      见 `ChoiceSpecsXq` 头注释；`ChoiceSpecAuditTests` 的覆盖判据只扫 JC 目录）----
            foreach (var xq in ChoiceSpecsXq.Build()) yield return xq;
            foreach (var lc in ChoiceSpecsLc.Build()) yield return lc;
            foreach (var wm in ChoiceSpecsWm.Build()) yield return wm;
            foreach (var bh in ChoiceSpecsBh.Build()) yield return bh;
            foreach (var bq in ChoiceSpecsBq.Build()) yield return bq;
        }
    }
}
