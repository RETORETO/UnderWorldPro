using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM051 梦幻泡影（事务 / 策略·梦境 / 费用 1 / 圣贤）。
    ///
    /// 卡文：**非资产
    ///        行动：将印刷费用小于或等于X的目标角色或附属封印在其拥有者的秘社上。X等于本方秘社上【隐秘】的数量加1。**
    ///
    /// 本批落地：①「非资产」（`KeywordEffects.NonAsset()`：不能被用于【建立资产】基础行动；
    /// 手牌期即生效，消费点＝`TurnManager.EstablishAsset` 的门禁）。
    ///
    /// 目标上限按本方秘社的隐秘标志筛选。封印落点取目标的拥有者。
    /// </summary>
    public static class WM051_menghuanpaoying_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM051_menghuanpaoying", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 非资产（手牌期生效：不能用于建立资产基础行动）
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "WM051_1_NonAsset";
            nonAsset.CardText = "[前缀] 非资产";
            nonAsset.FaqNote = "这张牌不能作为【建立资产】的素材（`TurnManager.EstablishAsset` 门禁读该关键字）。";
            data.EffectDataList.Add(nonAsset);

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM051_2_SealAtMostSecretPlusOne",
                CardText = "行动：将印刷费用小于或等于X的目标角色或附属封印在其拥有者的秘社上。X等于本方秘社上【隐秘】的数量加1。",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.MainPhase,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    KindAlt = TargetKind.Attachment,
                    NeedsSelection = true,
                    StructuredFilter = true,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.CostAtMostByCouncilMark },
                    Param = CouncilMarks.Secret + ",1",
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Seal, Args = new Array<string> { "目标", "目标拥有者的秘社" } },
                },
                Duration = "瞬时",
            });
        }
    }
}
