using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.CQ
{
    /// <summary>
    /// CQ017 绍朗中尉 效果（角色，费用 3 ＋ 灰忠诚 1；副名 D9部队指挥官；人类/士兵；国家机构）。
    /// 卡文：**公开　护卫1　持续：所有本地区的其他本方【灰】角色获得［黑刀］和撤回。
    ///        快速行动2，横置：从你的牌库中寻找一张印刷费用为2的士兵角色牌，将其放置进场并置于本地区，然后洗牌。**
    ///
    /// 四条：
    ///  ① 公开；② 护卫1（复用工厂）；
    ///  ③ 光环：本方 ＋ **本地区** ＋ **颜色＝灰** ＋ 排除自身 → ［黑刀］（战斗 +1）＋ 关键词"撤回"。
    ///     · 颜色筛选是 **NP02-D** 的落地消费者（`AuraFilterColor`，颜色是独立维度，不能拿子类别凑）；
    ///     · 「其他」由 `AuraIncludesSelf` 缺省 false 表达（**不要**用颜色排除自身）；
    ///     · ［黑刀］与"撤回"写在**同一条** `ContinuousGrants` 里：一份登记、一次撤销，
    ///       不会出现"掉一个留一个"。
    ///  ④ 快速行动2＋横置：检索印刷费用 2 的士兵角色 → 放进场置于本地区（同 CQ016③）。
    /// </summary>
    public static class CQ017_shaolangzhongwei_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("CQ017_shaolangzhongwei", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 公开
            var pub = KeywordEffects.Public();
            pub.EffectId = "CQ017_1_Public";
            pub.CardText = "公开";
            data.EffectDataList.Add(pub);

            // ② 护卫1
            var guard = KeywordEffects.Guard(1);
            guard.EffectId = "CQ017_2_Guard1";
            guard.CardText = "护卫1";
            data.EffectDataList.Add(guard);

            // ③ 本地区其他本方【灰】角色获得［黑刀］和撤回
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ017_3_AuraGrayAlliesLocal",
                Timing = EffectTiming.Continuous,
                ContinuousPrereq = "常驻",
                IsAura = true,
                AuraRelation = "本方",
                AuraLocalZoneOnly = true,
                AuraFilterColor = "灰",              // 【NP02-D】颜色筛选（不是子类别）
                ContinuousEffect = "所有本地区的其他本方【灰】角色获得［黑刀］和撤回",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Icon", Value = "黑刀", Amount = 1 },
                    new EffectGrant { Kind = "Attribute", Value = "战斗", Amount = 1 },
                    new EffectGrant { Kind = "Keyword", Value = "撤回", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                CardText = "持续：所有本地区的其他本方【灰】角色获得［黑刀］和撤回。",
                FaqNote = "【灰】＝卡牌颜色（不是子类别）；只影响与本卡同地区、同控制者、颜色含灰的**其他**角色。" +
                          "「撤回」＝该地区被赢取时那些角色回其拥有者手牌（而不是牌库底）。",
            });

            // ④ 快速行动2，横置：检索印刷费用 2 的士兵角色 → 放进场置于本地区
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ017_4_SearchCost2SoldierIntoPlay",
                CardText = "快速行动2，横置：从你的牌库中寻找一张印刷费用为2的士兵角色牌，将其放置进场并置于本地区，然后洗牌。",
                Timing = EffectTiming.CharacterActivated,
                ActivateWindow = "快速",
                ActivateCondition = "横置本角色",
                Cost = 2,
                Forced = false,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Search,
                        Args = new Array<string> { "费用=2;类别:角色;子类别:士兵", "进场", "", "牌库" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "「印刷费用 2」读模板 `Cost`；检索必定洗牌、不可取消。",
            });
        }
    }
}
