using Godot;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Script.CouncilCards.WM
{
    /// <summary>
    /// MSWM04_mengyanzhumu（梦魇主母）—— `秘社-神话`，组织「梦境行者」，初始手牌 2。
    ///
    /// 卡文（来源 `MSWM04_mengyanzhumu.tres` 的 `CardText`，逐行）：
    ///  ① 持续：构筑时你的牌组中只能包含【紫】派系的牌。
    ///  ② 持续：忽略所有本方卡牌上的所有【紫】忠诚需求。
    ///  ③ 行动，横置：在本方秘社上放置一个复苏标志。
    ///  ④ 行动0：从你手中打出一张印刷费用小于或等于X的牌，或令一个印刷费用小于或等于X的本方角色
    ///    从暗藏者状态现身，你无需支付该牌费用，但需要满足其忠诚需求。X为本方秘社上的复苏标志数量。
    ///    该能力每回合只能发动一次。
    ///  ⑤ 行动，横置，从本方秘社上移除一个复苏标志：从你的牌库中寻找一张名为贝兰丹娜的牌，
    ///    展示该牌后置于你的手中，然后洗牌。
    ///  复苏标志上限：8
    ///  初始手牌：2
    ///
    /// 落地要点：
    ///  · ① 构筑白名单＝`.tres` 的 `Restrictions`（白名单 {紫}），构筑期校验不在本文件；
    ///  · ② `StaticEffectList` 持续条目 + 新字段 `EffectData.IgnoreLoyaltyColor="紫"`：
    ///    查询口 `EffectEngine.GetIgnoredLoyaltyColors`（单扫秘社区——秘社持续不在 `EffectiveEffects`），
    ///    判定插在 `PlayerManager.CanPayLoyalty` 的"精确匹配 → 忽略颜色重判 → 替代"第二段；
    ///  · ③ `PlaceCounter{"复苏标志","1","己方秘社"}`；发动门禁检查剩余容量。
    ///    `CounterLimits` 在共享写入处限制各来源的放置，包括 XG032。
    ///  · ④ 新动词 `FreePlayOrUncover`：X＝`计数:秘社标志:复苏标志:自己`；
    ///    **打出分支**复用 JC119 免费打出通道（用户裁定「2可复用」：`EnqueueFreePlay` →
    ///    `ProcessQueuedFreePlays` 走正常打出流程 `freePlay:true`，免付费、忠诚照常校验）；
    ///    **现身分支**＝免费现身（免付费天然成立，补忠诚预检后 `RevealCard`）；
    ///    候选合并一个 `SelectZoneCard` 窗；每回合一次＝`MaxUsesPerTurn=1`；
    ///  · ⑤ 标志代价 `CounterCost{Markers={复苏标志}}`（候选收集已补秘社区）+
    ///    `Search{"名称:贝兰丹娜","手牌",…,"展示"}`（WM071 卡名即「贝兰丹娜」，`名称:` 完全相等；
    ///    「然后洗牌」＝ 检索通道收尾统一洗牌）。
    /// </summary>
    [GlobalClass]
    public partial class MSWM04_mengyanzhumu : CouncilCardData
    {
        private const string RecoveryMarker = "复苏标志";
        private const int RecoveryLimit = 8;

        public MSWM04_mengyanzhumu()
        {
            CounterLimits.Add(RecoveryMarker, RecoveryLimit);
            UnlimitedCopyCardNames.Add("贝兰丹娜的抚触"); // XG032 构筑豁免，仅限本秘社

            // ② 持续：忽略所有本方卡牌上的所有【紫】忠诚需求
            StaticEffectList.Add(new EffectData
            {
                EffectId = "MSWM04_S_IgnorePurpleLoyalty",
                Timing = EffectTiming.Continuous,
                ContinuousEffect = "忽略所有本方卡牌上的所有【紫】忠诚需求",
                IgnoreLoyaltyColor = "紫",
                Target = null,
                Duration = "常驻",
                FaqNote = "被忽略的只是【紫】这一色需求：卡若还要求别的颜色/领域忠诚，仍须满足。"
                        + "打出手牌、付费现身、免费打出（④）等一切走忠诚校验的通道共用同一判定"
                        + "（`PlayerManager.CanPayLoyalty`）。秘社不在场（被替换）时忽略一并失效。",
            });

            // ③ 行动，横置：在本方秘社上放置一个复苏标志（上限 8）
            var opt3 = new CouncilActivationOption { OptionName = "横置·放置一个复苏标志（上限 8）" };
            opt3.EffectDataList.Add(new EffectData
            {
                EffectId = "MSWM04_3_PlaceRecoveryMark",
                Timing = EffectTiming.CouncilActivated,
                ActivateWindow = "行动",
                ActivateCondition = "横置本角色",
                Cost = 0,
                Forced = false,
                // 复苏标志上限 8：已有 8 个 ⇒ 该能力不再提供（发动门禁，横置/费用都不扣）
                Condition = new EffectCondition { Predicate = "CouncilMarkBelow", Param = $"{RecoveryMarker},{RecoveryLimit}" },
                Target = null,
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.PlaceCounter, Args = new Array<string> { "复苏标志", "1", "己方秘社" } },
                },
                Duration = "瞬时",
                FaqNote = "复苏标志上限 8：已有 8 个时本能力不可发动（`CouncilMarkBelow` 门禁）。",
            });
            ActivationOptions.Add(opt3);

            // ④ 行动0：免费打出费用≤X 的手牌，或令费用≤X 的本方暗藏角色现身（X=复苏标志数，每回合一次）
            var opt4 = new CouncilActivationOption { OptionName = "行动0·免费打出/现身一张费用≤X 的牌（X=复苏标志数，每回合一次）" };
            opt4.EffectDataList.Add(new EffectData
            {
                EffectId = "MSWM04_4_FreePlayOrUncover",
                Timing = EffectTiming.CouncilActivated,
                ActivateWindow = "行动",
                Cost = 0,
                Forced = false,
                MaxUsesPerTurn = 1,
                // 【2026-12-01·D05 门禁】`TURN_INSTANCE_LIMIT` 的 `declared` 侧读**能力自己的 `CardText`**
                // （正则是「该能力每回合只能发动一次」），不读 `.tres` 里那份副本，也不认 `MaxUsesPerTurn`
                // 单独成立 ⇒ 卡面有这句时必须抄到能力上，否则档案判 `printed=1:declared=0`（WM039 同款踩坑）。
                CardText = "行动0：从你手中打出一张印刷费用小于或等于X的牌，或令一个印刷费用小于或等于X的"
                         + "本方角色从暗藏者状态现身，你无需支付该牌费用，但需要满足其忠诚需求。"
                         + "X为本方秘社上的复苏标志数量。该能力每回合只能发动一次。",
                Target = null,
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.FreePlayOrUncover },
                },
                Duration = "瞬时",
                FaqNote = "X＝本方秘社上的复苏标志数量。两条路都**免付费**但**仍需满足忠诚需求**"
                        + "（②此刻若有忽略【紫】的效果，同样适用）。打出＝JC119 免费打出通道"
                        + "（照常走打出流程：角色选落点、事务选模式/目标）；现身＝正面翻面揭示（进场/现身触发照常）。"
                        + "无合格候选时发动无事发生（记日志，不扣任何东西）。",
            });
            ActivationOptions.Add(opt4);

            // ⑤ 行动，横置，移除一个复苏标志：检索名为贝兰丹娜的牌，展示后入手，然后洗牌
            var opt5 = new CouncilActivationOption { OptionName = "横置·移除一个复苏标志·检索贝兰丹娜入手" };
            opt5.EffectDataList.Add(new EffectData
            {
                EffectId = "MSWM04_5_SearchBeilandanna",
                Timing = EffectTiming.CouncilActivated,
                ActivateWindow = "行动",
                ActivateCondition = "横置本角色",
                Cost = 0,
                Forced = false,
                // 「从本方秘社上移除一个复苏标志」＝标志代价（候选收集含秘社区；无标志 ⇒ 不可发动）
                CounterCost = new CounterCostSpec
                {
                    Markers = new Array<string> { "复苏标志" },
                    Amount = 1,
                },
                Target = null,
                Actions = new Array<EffectAction>
                {
                    // [筛选, 去向, 附加, 范围, 谁, 可选性, 数量, "展示"]——检索通道收尾统一洗牌
                    new EffectAction { Verb = ActionVerb.Search, Args = new Array<string> { "名称:贝兰丹娜", "手牌", "", "牌库", "", "", "", "展示" } },
                },
                Duration = "瞬时",
                FaqNote = "「名为贝兰丹娜的牌」＝卡名**完全相等**（WM071 贝兰丹娜）；"
                        + "「贝兰丹娜的抚触」一类后缀名**不**命中。没找到也照常洗牌（检索通道统一口径）；"
                        + "本方秘社上没有复苏标志时不可发动（代价付不出）。",
            });
            ActivationOptions.Add(opt5);
        }
    }
}
