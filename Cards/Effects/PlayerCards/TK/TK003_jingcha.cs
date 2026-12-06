using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.TK
{
    /// <summary>
    /// TK003 警察 效果（**指示物角色** `CategoryFlag = 33`，`Cost = -1`）。
    /// 卡文：**公开**
    ///
    /// 纯复用：`KeywordEffects.Public()`（`Continuous` + `Scope = HandZone` + 授予关键词"公开"），
    /// 消费点 `DeployCovertEligibility`（不能被派遣为暗藏者）。
    ///
    /// ⚠ **FaqNote（判读结论，照卡文声明不删）**：公开是**手牌期**词条，而指示物角色永不进入手牌
    /// ⇒ 本卡上该词条**没有实际消费点**。这不是漏接：卡面就是这么印的，数据也是指示物角色。
    /// </summary>
    public static class TK003_jingcha_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("TK003_jingcha", Build);

        private static void Build(PlayerCardData data)
        {
            var pub = KeywordEffects.Public();
            pub.EffectId = "TK003_1_Public";
            pub.CardText = "公开";
            pub.FaqNote = "公开是手牌期词条；本卡是指示物角色（不在手牌），故该词条无实际消费点，仍按卡面声明。";
            data.EffectDataList.Add(pub);
        }
    }
}
