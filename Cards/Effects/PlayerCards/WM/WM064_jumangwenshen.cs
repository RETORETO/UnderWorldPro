using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM064 巨蟒纹身（附属 / 纹身 / 方碑序列 / 费用6）。
    ///
    /// 卡文：
    ///   结附于目标本方人类角色
    ///   持续：受此结附的角色获得［黑眼］［黑刀］［黑刀］［黑星］和+2防御力，
    ///        并获得领袖和声望，且额外具有罪犯类别。
    ///   快速行动1，横置，牺牲一个罪犯：若目标本方暗藏者的正面是罪犯类别，则令其现身。
    ///
    /// 落地情况：
    ///  · ① 「结附于目标本方人类角色」＝`TargetRules{Kind=Character, [Friendly, StaticSubCategory], Param="人类"}`
    ///    （WM020 同款；`StaticSubCategory` 读**打印**子类别，不吃运行期授予）。
    ///  · ② 「受此结附的角色获得…」＝一条 `Continuous` ＋ `GrantToHost` ＋ `ContinuousGrants`：
    ///    图标走 **双通道**（`Icon` 供展示/存在性判定，`Attribute` 供数值结算，
    ///    映射由 `EffectEngine.IconToAttribute` 唯一收口：黑眼=调查、黑刀=战斗、黑星=势力）。
    ///    ⚠ 双通道**必须成对写**：只写 `Icon` 图标能看见但战力/调查不加；只写 `Attribute` 加数值但卡面不显示图标。
    ///    「领袖」「声望」是**触发/规则型关键词** ⇒ `Kind="Keyword"`（`KeywordEffects._triggerTemplates` 里有
    ///    `声望` 的合成条目，JC010 是 `领袖` 的同款先例）。「额外具有罪犯类别」＝`Kind="SubCategory"`。
    ///  · ③ R39：先从本方暗藏者中选目标并支付费用。结算时由 `目标具有子类别` 读取已选实例的当前类别，
    ///      命中「罪犯」才现身。类别不参与候选筛选，避免泄露暗藏身份。
    /// </summary>
    public static class WM064_jumangwenshen_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM064_jumangwenshen", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 结附于目标本方人类角色
            data.TargetRules = new Array<TargetRule>
            {
                new TargetRule
                {
                    Kind = TargetKind.Character,
                    Restrictions = new Array<TargetRestriction>
                    {
                        TargetRestriction.Friendly,
                        TargetRestriction.StaticSubCategory,
                    },
                    Param = "人类",
                },
            };

            // ② 持续：宿主获得 黑眼/黑刀×2/黑星 +2防御 + 领袖 + 声望 + 额外子类别「罪犯」
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM064_2_HostGrants",
                CardText = "持续：受此结附的角色获得［黑眼］［黑刀］［黑刀］［黑星］和+2防御力，"
                         + "并获得领袖和声望，且额外具有罪犯类别。",
                Timing = EffectTiming.Continuous,
                ContinuousPrereq = "常驻",
                GrantToHost = true,
                ContinuousEffect = "受此结附的角色获得［黑眼］［黑刀］［黑刀］［黑星］+2防御力、领袖、声望，且额外具有罪犯类别",
                ContinuousGrants = new Array<EffectGrant>
                {
                    // 图标（展示/存在性）＋ 属性（数值结算）——成对写，缺一不可
                    new EffectGrant { Kind = "Icon", Value = "黑眼", Amount = 1 },
                    new EffectGrant { Kind = "Attribute", Value = "调查", Amount = 1 },
                    new EffectGrant { Kind = "Icon", Value = "黑刀", Amount = 2 },
                    new EffectGrant { Kind = "Attribute", Value = "战斗", Amount = 2 },
                    new EffectGrant { Kind = "Icon", Value = "黑星", Amount = 1 },
                    new EffectGrant { Kind = "Attribute", Value = "势力", Amount = 1 },
                    new EffectGrant { Kind = "Attribute", Value = "防御", Amount = 2 },
                    // 关键词（领袖/声望走触发合成通道，不额外写模板条目）
                    new EffectGrant { Kind = "Keyword", Value = "领袖", Amount = 1 },
                    new EffectGrant { Kind = "Keyword", Value = "声望", Amount = 1 },
                    // 额外子类别
                    new EffectGrant { Kind = "SubCategory", Value = "罪犯", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "结附期间宿主获得［黑眼］［黑刀］［黑刀］［黑星］（调查+1／战力+2／势力+1）、+2 防御力、"
                        + "领袖、声望，并额外具有「罪犯」类别；解附/离场即全部收回。",
            });

            // ③ 快速行动1，横置，牺牲一个罪犯：若目标本方暗藏者的正面是罪犯类别，则令其现身
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM064_3_RevealCriminalCovert",
                CardText = "快速行动1，横置，牺牲一个罪犯：若目标本方暗藏者的正面是罪犯类别，则令其现身。",
                Timing = EffectTiming.AttachmentActivated,
                ActivateWindow = "快速",
                Cost = 1,
                ActivateCondition = "横置本角色",
                SacrificeCost = new SacrificeCostSpec
                {
                    SubCategories = new Array<string> { "罪犯" },
                    ExcludeSource = false,
                },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Covert,               // 目标必须是**暗藏者**
                    NeedsSelection = true,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },
                    // ⚠ 候选**不按子类别筛**：卡文允许选任意本方暗藏者，选中非罪犯者只是"什么也不发生"。
                    //    若写成 `Filter="子类别:罪犯"`，等于把暗藏者的**正面身份**泄漏给玩家（行为改变，非等价）。
                },
                Actions = new Array<EffectAction>
                {
                    // 正面类别只在结算检查，不能通过发动成功与否泄漏。
                    new EffectAction
                    {
                        Verb = ActionVerb.Uncover,
                        Args = new Array<string> { "目标" },
                        RequirePredicate = "目标具有子类别",
                        RequireParam = "罪犯",
                    },
                },
                Duration = "瞬时",
                FaqNote = "横置本附属并牺牲一个罪犯后发动；结算时选定的本方暗藏者当前具有罪犯类别才令其现身。",
            });
        }
    }
}
