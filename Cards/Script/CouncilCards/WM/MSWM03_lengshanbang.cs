using Godot;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Script.CouncilCards.WM
{
    /// <summary>
    /// MSWM03_lengshanbang（冷山帮）—— `秘社-黑帮`。
    ///
    /// 卡文（来源 文档/附件/Card.xml，简体段）：
    /// 持续：构筑时你的牌组中，非【黑】且非【中立】派系的牌不能超过12张。
    /// 触发：在抓取起始手牌前，从你的牌库中寻找一张名为黑市的附属牌，展示该牌后置于你的手中，然后洗牌。
    /// 行动2，横置，弃一张牌，横置一个本方罪犯角色：抓一张牌。若所弃的是罪犯牌，则令因发动该能力而横置的罪犯角色潜伏。
    /// 初始手牌：5
    ///
    /// 本文件落地全部三条：
    ///  · 「起始手牌前检索」＝`CouncilCardData.BeforeOpeningHandSearch`，消费点
    ///    `GameInitializer.DealOpeningHandsCoreAsync` → `EffectEngine.ResolveBeforeOpeningHandSearchAsync`
    ///    （**必须在发牌之前**，故不能用普通 `EffectData` 触发——那时还没有手牌与回合）。
    ///    筛选 `类别:附属;名称:黑市`：`名称:` 是**完全相等**（WM063 卡名即「黑市」）；用 `卡名:` 会把
    ///    「黑市（女）」一类后缀名一并命中（`DeckSearchFilter` 注释的口径）。
    ///    「展示该牌后置于你的手中」＝ `Args` 里带 `展示`（通道在迁区**之前**公开），去向缺省 `手牌`；
    ///    「然后洗牌」＝ 通道收尾统一 `ShuffleDeckOf`，本卡不需要再写。
    ///  · 「行动2，横置，弃一张牌，横置一个本方罪犯角色：抓一张牌…」＝`CouncilActivationOption`：
    ///     支付 2 费、横置秘社、弃手牌并横置本方罪犯角色，全部在入栈前完成。
    ///     结算先抓牌，再由 `LatentIfCostCard` 读取本次支付所弃的牌及横置的角色身份。
    ///     仅弃牌类别命中「罪犯」且所横置角色的原身份仍有效时令其潜伏。
    ///     不命中 ⇒ 条件分支不成立、不算失败（"抓一张牌"照常已执行）。
    ///  · ① 构筑限制＝`.tres` 的 `Restrictions`，构筑期校验不在本文件。
    /// </summary>
    [GlobalClass]
    public partial class MSWM03_lengshanbang : CouncilCardData
    {
        public MSWM03_lengshanbang()
        {
            BeforeOpeningHandSearch = new EffectAction
            {
                Verb = ActionVerb.Search,
                // Args：[筛选, 去向(手牌), 附加, 范围(整库), 谁(自己), 可选性(强制), 数量(1 张), "展示"]
                Args = new Array<string> { "类别:附属;名称:黑市", "手牌", "", "牌库", "", "", "", "展示" },
            };

            // 行动2，横置，弃一张牌，横置一个本方罪犯角色：抓一张牌。若所弃的是罪犯牌，则令其潜伏。
            var opt3 = new CouncilActivationOption { OptionName = "横置·2费·弃一张牌·横置本方罪犯角色：抓一张牌（弃罪犯牌则其潜伏）" };
            opt3.EffectDataList.Add(new EffectData
            {
                EffectId = "MSWM03_3_DiscardTapCriminalDraw",
                Timing = EffectTiming.CouncilActivated,
                ActivateWindow = "行动",
                ActivateCondition = "横置本角色",
                Cost = 2,
                Forced = false,
                // 「弃一张牌」＝任意一张手牌（无筛选），走唯一弃牌出口（广播 OnDiscard）
                CardCost = new CardCostSpec
                {
                    FromZone = "手牌",
                    HostSelf = false,
                    Count = 1,
                    AsDiscard = true,
                    Mandatory = true,
                },
                Target = null,
                TapCharacterCostFilter = "子类别:罪犯",
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "1" } },
                    // 「若所弃的是罪犯牌」：读代价牌凭据（弃掉的那张），命中才令该角色潜伏
                    new EffectAction { Verb = ActionVerb.LatentIfCostCard, Args = new Array<string> { "子类别:罪犯" } },
                },
                Duration = "瞬时",
                FaqNote = "三重代价（2 费、横置本秘社、弃一张手牌）＋横置一个本方罪犯角色都是**发动代价**："
                        + "没有可弃手牌或场上没有可横置的本方罪犯角色 ⇒ 不可发动。抓牌无条件执行；"
                        + "只有弃掉的是**罪犯**牌，才令刚才因发动而横置的那个角色潜伏（正面 → 暗藏者）。"
                        + "弃掉非罪犯牌 ⇒ 不潜伏，能力其余部分照常结算。",
            });
            ActivationOptions.Add(opt3);
        }
    }
}
