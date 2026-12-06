using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// JZ047 雷鸟 效果（角色 / 鸟·元素，费用 4，颜色 绿，战力 3）。
    /// 卡文：**公开 机动 屏障 非资产 不能被附属结附**
    ///
    /// 实现：五个前缀全部是既有 `KeywordEffects` 工厂（零新原语）：
    ///  · 「公开」＝`Public()`（打出即公开、不能以暗藏者状态派遣）；
    ///  · 「机动」＝`Maneuver()`（赢取地区后可移动）；
    ///  · 「屏障」＝`Barrier()`（不能被敌方卡牌/能力指定为目标）；
    ///  · 「非资产」＝`NonAsset()`（不占资产区、不提供资产）；
    ///  · 「不能被附属结附」＝`CannotBeAttached()`（**静止规则**：`Static` 分支置实例标记，
    ///    由结附入口拦截；与「屏障」不同——后者拦"被指定为目标"，前者拦"结附"这一动作本身）。
    /// 五者互不替代，缺一条都是规则漏判。
    /// </summary>
    public static class JZ047_leiniao_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JZ047_leiniao", Build);

        private static void Build(PlayerCardData data)
        {
            var pub = KeywordEffects.Public();
            pub.EffectId = "JZ047_1_Public";
            data.EffectDataList.Add(pub);

            var maneuver = KeywordEffects.Maneuver();
            maneuver.EffectId = "JZ047_2_Maneuver";
            data.EffectDataList.Add(maneuver);

            var barrier = KeywordEffects.Barrier();
            barrier.EffectId = "JZ047_3_Barrier";
            data.EffectDataList.Add(barrier);

            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "JZ047_4_NonAsset";
            data.EffectDataList.Add(nonAsset);

            var noAttach = KeywordEffects.CannotBeAttached();
            noAttach.EffectId = "JZ047_5_CannotBeAttached";
            noAttach.CardText = "不能被附属结附";
            noAttach.StaticEffects[0].Param = "任意";
            data.EffectDataList.Add(noAttach);
        }
    }
}
