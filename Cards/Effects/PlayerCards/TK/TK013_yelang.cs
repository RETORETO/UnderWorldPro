using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.TK
{
    /// <summary>
    /// TK013 野狼 效果（**指示物角色** `CategoryFlag = 33`，`Cost = -1`）。
    /// 卡文：**不能被装备结附**
    ///
    /// 纯复用：`KeywordEffects.CannotBeAttached()`（`Timing=Static` ＋ `StaticKind.CannotBeAttached`）。
    ///
    /// 口径校准（判读结论，已核对两处唯一判定都带 `HasSubCategory("装备")` 前置）：
    /// 该静止标记拦的是**装备子类别的附属**，不是"任何附属"；规则书 16.1 表里的
    /// "不能被结附"是过宽摘要，按 16.3.17 ＋ 卡文，正确语义＝拒绝**装备**类结附。
    /// ⇒ 本卡（卡文写"装备"）语义**正好**；TK004「不能被**附属**结附」是另一回事，当前无通道（另案）。
    /// </summary>
    public static class TK013_yelang_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("TK013_yelang", Build);

        private static void Build(PlayerCardData data)
        {
            var noAttach = KeywordEffects.CannotBeAttached();
            noAttach.EffectId = "TK013_1_CannotBeEquipped";
            noAttach.CardText = "不能被装备结附";
            noAttach.FaqNote = "装备类附属不能结附到本角色；非装备附属（如封印/祝福）照常可以。";
            data.EffectDataList.Add(noAttach);
        }
    }
}
