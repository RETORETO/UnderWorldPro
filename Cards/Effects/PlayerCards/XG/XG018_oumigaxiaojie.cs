using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.XG
{
    /// <summary>
    /// XG018 欧米伽小姐 效果（角色）。
    /// 卡文：**【暴露】机动　持续：你可以从本方资产区中打出声望角色牌，就如同其在你手中一样。
    ///        强制触发：当你打出一张声望角色牌时，在双方秘社上各放置一个【暴露】标志。**
    ///
    /// 本轮落地 ①③：
    ///  ① 【暴露】机动 —— 持续授予 **`Keyword=机动`** ＋ `CouncilMark(暴露,1)`。
    ///     ⚠ 这里必须授**关键字**，不能把 `KeywordEffects.Maneuver()` 那条效果拿来改——
    ///     那条是 `ManeuverTrigger` 的**触发条目**（给"卡面固有词条"用的），在它上面挂 `PrereqSpec`
    ///     不会起门控作用（触发效果的收集不走 `EvaluatePrereq`）。运行期授予的关键字由
    ///     `KeywordEffects._triggerTemplates`（`机动 → Maneuver()`）**合成**触发，前提由账本把门。
    ///  ③ 打出声望角色牌 → 双方秘社各一个【暴露】：
    ///     `OnCardPlayed` ＋ `EventCardFilter="类别:角色;关键字:声望"` ＋ `EventCardRelation="本方"`
    ///     ＋ `Forced=true`（卡文写"**强制触发**"）；动作 `PlaceCounter{"暴露","1","双方秘社"}`
    ///     —— `PlaceCounter` 的秘社集合落点（`所有秘社`/`双方秘社`/`己方秘社`/`对手秘社`）
    ///     是【地区卡批次·2026-11】就有的通道，落点仍唯一收口 `CouncilMarks.Add`（含隐秘↔暴露抵消）。
    ///
    ///  ② 「可以从本方资产区中打出声望角色牌」（**2026-11-26 补齐**）：原先记为"无扩展源区通道"（工单 NP58），
    ///     但 `EffectEngine.HasPlaySourcePermission` 已支持 `PlayPermissionZone=资产区/墓地/封印区` ⇒
    ///     改为 `PlayPermissionZone="资产区"` ＋ `PlayPermissionFilter="类别:角色;子类别:声望"`，
    ///     与手牌走同一个 `PlayCard` 入口（只在 `CheckPlayCardGate` 多一道来源许可）。
    /// </summary>
    public static class XG018_oumigaxiaojie_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XG018_oumigaxiaojie", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG018_1_ManeuverIfExposed",
                CardText = "【暴露】机动",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "本方秘社有【暴露】标志",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.CouncilMark,
                    Param = CouncilMarks.Exposed,
                    Amount = 1,
                },
                ContinuousEffect = "机动",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "机动", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "秘社上有【暴露】标志时才有机动；标志消失即失去（对抗阶段的机动窗由触发模板合成）。",
            });

            // ② 可以从本方资产区打出声望角色牌（2026-11-26 补：NP58 的"扩展可打出源区"通道已由
            //    `EffectEngine.HasPlaySourcePermission` + `PlayPermissionZone/Filter` 提供，
            //    原来"无此通道"的结论已过期）。许可只放行**声望角色**，其余资产区牌照旧不可打出。
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG018_2_PlayRenownFromAsset",
                CardText = "持续：你可以从本方资产区中打出声望角色牌，就如同其在你手中一样。",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousEffect = "可以从本方资产区中打出声望角色牌",
                PlayPermissionZone = "资产区",
                PlayPermissionFilter = "类别:角色;关键字:声望",
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "「就如同其在你手中一样」＝完全按手牌规则：落点由玩家声明、费用与忠诚照常支付；"
                    + "许可只覆盖资产区里的声望**角色**牌，非声望或非角色仍不可从资产区打出。",
            });

            // ③ 打出声望角色牌 → 双方秘社各一个【暴露】（强制触发）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG018_3_ExposedOnBothCouncils",
                CardText = "强制触发：当你打出一张声望角色牌时，在双方秘社上各放置一个【暴露】标志。",
                Timing = EffectTiming.OnCardPlayed,
                EventCardFilter = "类别:角色;关键字:声望",
                EventCardRelation = "本方",
                Forced = true,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceCounter,
                        Args = new Array<string> { "暴露", "1", "双方秘社" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "双方秘社**各**一个【暴露】（不是各一个、也不是任选一方）；"
                    + "若某方秘社已有【隐秘】，按 `CouncilMarks` 的等量抵消结算。",
            });
        }
    }
}
