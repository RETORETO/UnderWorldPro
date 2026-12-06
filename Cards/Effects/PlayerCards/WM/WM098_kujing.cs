using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM098 枯井（附属 / 设施 / 费用 1）。
    ///
    /// 卡文：**结附于目标地区 强制
    ///        触发：每当敌方玩家从手中弃掉一张传闻卡牌，或有传闻卡牌从敌方牌库置入墓地时，
    ///        其传闻能力不能发动，改为将该牌封印在枯井上。
    ///        离场强制触发：将封印在枯井上的所有敌方卡牌洗入其拥有者的牌库。**
    ///
    /// 落地：
    ///  · 「结附于目标地区」＝`TargetRule.Make(TargetKind.Area)`（不写 `Friendly`／`LocalZone`——
    ///    卡文没限定本方地区）。
    ///  · 「改为将该牌封印在枯井上」＝**替代式**（`SealGraveyardEntryInstead` ＋ 筛选 `关键字:传闻`）：
    ///    敌方传闻牌从**手牌/牌库**进墓地时**不真的进墓地**，改为被封在枯井上。替代发生在"进墓地"这件事
    ///    本身 ⇒ `OnEnterGraveyard` 根本没广播 ⇒ 该牌「传闻」触发永远收集不到，卡文"其传闻能力不能发动"
    ///    由此天然成立（不需要再单独压制关键词），也不会留下"先入墓地"的事实。
    ///  · 「离场…洗入其拥有者的牌库」＝**离场连带走向**（`SealedCardsToDeckOnLeave`）：宿主离场时，
    ///    封在其上的**敌方**牌按各自拥有者回库并洗牌；本方牌仍按缺省回手。
    ///    不写成触发的理由见 `EffectData.SealedCardsToDeckOnLeave` 注释（触发结算时封印卡已回手、宿主
    ///    列表已清空，既找不到牌又会留下"先回手"的事实）。
    ///
    /// 两条都**不设 `Forced`**：它们不是触发时机（`Continuous`），卡面的「强制」由"没有第二个去向 /
    /// 没有'不替代'的选项"本身兑现，也不需要进排序窗——与 WM094-2「除非支付否则终止」同一口径。
    /// </summary>
    public static class WM098_kujing_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM098_kujing", Build);

        private static void Build(PlayerCardData data)
        {
            // 前缀：结附于目标地区
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Area),
            };

            // ② 敌方传闻牌从手牌/牌库进墓地时，改为封印在枯井上（传闻能力不发动）——替代式
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM098_2_SealEnemyLegendInsteadOfGraveyard",
                CardText = "强制触发：每当敌方玩家从手中弃掉一张传闻卡牌，或有传闻卡牌从敌方牌库置入墓地时，"
                         + "其传闻能力不能发动，改为将该牌封印在枯井上。",
                Timing = EffectTiming.Continuous,      // 替代式（不是触发排序窗，见字段注释）
                Scope = ZoneScope.AttachTarget,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "敌方传闻牌从手牌/牌库进墓地时改为封印在枯井上，其传闻能力不会发动",
                SealGraveyardEntryInstead = true,
                SealGraveyardEntryFilter = "关键字:传闻",   // 卡文只认**传闻**牌；非传闻照常进墓地
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                // 不设 `Forced`：非触发时机，「强制」由"没有'不替代'的选项"兑现。
                FaqNote = "判定三件缺一不可：枯井在场且未被压制、牌属于**敌方**（拥有者≠枯井控制者）、"
                        + "牌此刻在**手牌或牌库**。三条都满足才改道封印；否则照常进墓地、传闻照常触发。"
                        + "改道后牌在封印区，不再触发「传闻」（它没进过墓地）。",
            });

            // ③ 离场强制触发：封印在枯井上的所有敌方牌洗入其拥有者的牌库——离场连带走向
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM098_3_SealsToOwnerDeckOnLeave",
                CardText = "离场强制触发：将封印在枯井上的所有敌方卡牌洗入其拥有者的牌库。",
                Timing = EffectTiming.Continuous,      // 离场连带走向（不是触发排序窗）
                Scope = ZoneScope.AttachTarget,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "枯井离场时，封印在其上的敌方牌改为洗入各自拥有者的牌库",
                SealedCardsToDeckOnLeave = true,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "只搬**敌方**那批（拥有者≠枯井控制者）；本方牌被封印在枯井上时仍按缺省规则回手。"
                        + "多个拥有者各自回自己的牌库、各洗一次。",
            });
        }
    }
}
