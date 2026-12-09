using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.CQ
{
    /// <summary>
    /// CQ023 断钢剑 效果（**附属**，费用 3 ＋ 白忠诚 1；武器/装备/圣物；圣贤）。
    /// 卡文：**屏障　结附于目标本方人类角色　持续：受此结附的角色获得［黑刀］［黑星］，+1防御力和领袖。
    ///        强制触发：每当在受此结附的角色上放置一个指示物标志时，额外放置一个相同类别的指示物标志。**
    ///
    /// 三条：
    ///  ① 屏障（`KeywordEffects.Barrier`，作用于**本附属自身**：敌方不能把它指定为目标）；
    ///  ② 结附目标＝`Character` ＋ `Friendly` ＋ 当前子类别「人类」
    ///     （卡文只写"人类角色"⇒ 读**实例当前类别**，`TargetRestriction.CurrentSubCategory`；
    ///      印刷口径 `StaticSubCategory` 会让"被改写成人形的角色"选不中）；
    ///  ③ 持续授予**宿主**：［黑刀］［黑星］＋防御 +1 ＋ 领袖（`GrantToHost`，先例 JC073/JC019）。
    ///     · 图标与属性成对写（`Icon` ＋ `Attribute`），与既有授予通道一致；
    ///     · 领袖是运行期关键字（`LeaderRule` 的唯一性在进场时判；本条是"宿主获得"，不重复判准入）。
    ///  ④ 强制触发：在宿主身上放标志时**再放一个同类别**的（`NP40`，2026-11-17 落地）：
    ///     · 类别取自**事件**（`CopyCounter` 的 `"$本次标志"`），不是"宿主身上现存的那一种"——
    ///       宿主同时有「时间标志 + 锁定标志」时，后者会被判多类别而整条静默失效（这正是立项原因）；
    ///     · `EventCardIsAttachHost` 把"在**受此结附的角色**上"这个限定落实；
    ///     · 同批放置的每枚标志各追加一枚，数量取自本次事件。
    ///     · FAQ「不会被其自身的强制触发能力触发」由 `CopyCounter` 放置时下发的
    ///       `SuppressEffectKey = "卡UID#EffectId"` 精确挡住**这一条**，不是屏蔽整条事件（别的卡照常反应）。
    /// </summary>
    public static class CQ023_duangangjian_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("CQ023_duangangjian", Build);

        private static void Build(PlayerCardData data)
        {
            // ② 结附于目标本方人类角色
            // ⚠ 多条 `TargetRule` 是 **OR**（见 `TargetRule` 字段注释："打出规则以多条 TargetRule 表达 OR"），
            //   故「本方 ＋ 人类」必须写成**同一条规则的多个 Restrictions**（AND），拆两条会变成"本方角色或人类角色"。
            data.TargetRules = new Array<TargetRule>
            {
                new TargetRule
                {
                    Kind = TargetKind.Character,
                    Restrictions = new Array<TargetRestriction>
                    {
                        TargetRestriction.Friendly,
                        TargetRestriction.CurrentSubCategory,
                    },
                    Param = "人类",
                },
            };

            // ① 屏障（本附属自身）
            // ⚠ 作用域必须改成 `AttachTarget`：`KeywordEffects.Barrier()` 出厂是 `Scope = AreaZone`，
            //   而本卡是**附属**（`CategoryFlag = Attachment`）、进场后住在**附属区**
            //   （`CurrentZone == AttachedZone`）；`IsEffectActiveInZone` 对 `AreaZone` 只认
            //   `CurrentZone == AreaZone` ⇒ 出厂写法在实机上一条都登记不上（屏障靠
            //   `PlayerTemplate.HasUnconditionalInherentKeyword` 回退"碰巧"看似生效，一旦被压制/撤销就没了）。
            //   同款先例：JZ072 的护卫1、本卡 ③ 的 `AttachTarget` 声明。
            //   只改作用域、不动工厂（卡侧可解，无需改原语）。
            var barrier = KeywordEffects.Barrier();
            barrier.EffectId = "CQ023_1_Barrier";
            barrier.CardText = "屏障";
            barrier.Scope = ZoneScope.AttachTarget;
            data.EffectDataList.Add(barrier);

            // ③ 宿主获得［黑刀］［黑星］+1防御力与领袖
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ023_2_GrantToHost",
                Timing = EffectTiming.Continuous,
                ContinuousPrereq = "常驻",
                GrantToHost = true,
                ContinuousEffect = "受此结附的角色获得［黑刀］［黑星］，+1防御力和领袖",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Icon", Value = "黑刀", Amount = 1 },
                    new EffectGrant { Kind = "Attribute", Value = "战斗", Amount = 1 },
                    new EffectGrant { Kind = "Icon", Value = "黑星", Amount = 1 },
                    new EffectGrant { Kind = "Attribute", Value = "势力", Amount = 1 },
                    new EffectGrant { Kind = "Attribute", Value = "防御", Amount = 1 },
                    new EffectGrant { Kind = "Keyword", Value = "领袖", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                CardText = "持续：受此结附的角色获得［黑刀］［黑星］，+1防御力和领袖。",
                FaqNote = "授予落在**结附的角色**上（不是本附属）；宿主离场/被重新结附时随持续登记一起撤销。",
            });

            // ④ 强制触发：宿主被放置标志时，额外放置一个**相同类别**的
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ023_3_CopyMarkerOnHost",
                CardText = "强制触发：每当在受此结附的角色上放置一个指示物标志时，额外放置一个相同类别的指示物标志。",
                Timing = EffectTiming.OnMarkerPlaced,
                Forced = true,                        // 卡文写"强制触发"，没有"你可以"
                Scope = ZoneScope.AttachTarget,       // 本卡是结附在角色上的附属
                EventCardIsAttachHost = true,         // "在**受此结附的角色**上"——事件宾语必须是本卡的宿主
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                ValueExpr = "事件数量",
                Actions = new Array<EffectAction>
                {
                    // [对象=结附宿主, 标志名=$本次标志, 数量=本批实际放置数量]
                    // `$本次标志` 取的是**本次事件**那一个（不是宿主现存的那一种）；取不到就 fail-closed。
                    new EffectAction
                    {
                        Verb = ActionVerb.CopyCounter,
                        Args = new Array<string> { "结附宿主", "$本次标志", "$X" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "同批放置几枚标志，就额外放置几枚同类别标志。" +
                          "FAQ：本能力额外放置的标志不会再次触发本能力，其他监听标志放置的能力照常触发。",
            });
        }
    }
}
