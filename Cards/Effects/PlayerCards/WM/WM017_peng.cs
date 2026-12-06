using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM017 砰！（事务卡）。
    ///
    /// 卡文：
    ///   传闻
    ///   行动：选择一个本方角色，该角色对本地区的另一个目标角色造成X点伤害，X等于该本方角色的［黑刀］和［白刀］能力图标数量之和。
    ///
    /// 本文件承载：
    ///  · ① 「传闻」＝关键词声明（`FamousKeywordRule.Keyword`）；
    ///  · ② 「行动：选择一个本方角色，该角色对本地区的另一个目标角色造成 X 点伤害，
    ///       X 等于该本方角色的［黑刀］和［白刀］图标数量之和」。
    ///
    /// ② 的落地口径（2026-11-17 批K，属**旧备注过期**，原语本来就有）：
    ///  · "选择一个本方角色 … 打成另一个目标"＝**两个目标槽**（`TargetSlots`）：
    ///    第 1 槽是**参照槽**（`ReferenceOnly = true`，只作伤害来源、自己不挨打），
    ///    第 2 槽才是受害目标。多槽下的"同一张卡不能占两个槽"由 `MultiTargetSlots.PassesSlotExtras`
    ///    统一保证 ⇒ 卡文的"**另一个**"不需额外字段。
    ///  · "该角色造成伤害"＝`EffectAction.DamageSourceSlot = 1`（伤害来源改用第 1 个**卡**槽选中的角色，
    ///    并**同时**成为该动作的取值来源，见 `EffectEngine.SubstituteValueArgs(a, source, target)`）。
    ///  · "X＝该角色的［黑刀］［白刀］图标数"＝`PerTargetValueExpr = "计数:图标:黑刀,白刀:自身"`
    ///    —— 因为取值来源已经被 `DamageSourceSlot` 换成第 1 槽的角色，"自身"读的正是**它**。
    ///    （台账旧备注说"缺『本效果选定的来源角色』主体"，实为不知道 `DamageSourceSlot` 会一并换掉取值来源。）
    ///  · "本地区的另一个目标角色"：本卡是事务卡，自身没有所属地区 ⇒ 「本地区」以**选定的那个角色**为锚，
    ///    用 `TargetSlot.SameAreaAsSlot = 0`（0-based：本槽候选须与下标 0 的槽选中的角色位于同一地区）。
    ///    这样"同一个地区内的角色互相攻击"这条基本规则不会被跨地区打出。
    /// </summary>
    public static class WM017_peng_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM017_peng", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 传闻
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM017_1_Famous",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "传闻",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = FamousKeywordRule.Keyword, Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                CardText = "传闻",
                FaqNote = "被丢进墓地时由传闻触发。",
            });

            // ② 行动：选择一个本方角色，该角色对本地区的另一个目标角色造成 X 点伤害
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM017_2_ChosenCharacterDealsIconDamage",
                CardText = "行动：选择一个本方角色，该角色对本地区的另一个目标角色造成X点伤害，"
                         + "X等于该本方角色的［黑刀］和［白刀］能力图标数量之和。",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.MainPhase,          // 卡文写"行动"，不是"快速行动"
                Condition = new EffectCondition { Predicate = "Always" },
                TargetSlots = new Array<TargetSlot>
                {
                    // 槽 1：本方角色（**只作伤害来源**，动作不落在它身上）
                    new TargetSlot
                    {
                        Optional = false,
                        ReferenceOnly = true,
                        Label = "本方角色（由它造成伤害）",
                        Spec = new TargetSpec
                        {
                            Kind = TargetKind.Character,
                            NeedsSelection = true,
                            Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },
                        },
                    },
                    // 槽 2：本地区的**另一个**目标角色（受害方）
                    new TargetSlot
                    {
                        Optional = false,
                        SameAreaAsSlot = 0,                 // 「本地区」以槽 0（本方角色）所在地区为锚
                        Label = "本地区的另一个目标角色",
                        Spec = new TargetSpec
                        {
                            Kind = TargetKind.Character,
                            NeedsSelection = true,
                            // 卡文没写"本方/敌方" ⇒ **不限归属**，双方角色都能选
                        },
                    },
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.DealDamage,
                        DamageSourceSlot = 1,                       // 伤害来源＝槽 1 的角色（并同时换掉取值来源）
                        PerTargetValueExpr = "计数:图标:黑刀,白刀:自身",
                        Args = new Array<string> { "$X" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "两张牌必须位于同一地区（第 2 个目标与第 1 个选定的角色同地区，且不能是同一张）；"
                        + "伤害量在结算时按该角色**当前**的［黑刀］+［白刀］图标数取（含运行期授予的图标）。"
                        + "X＝0 时按引擎统一口径整条视为不发动（不造成伤害）。",
            });
        }
    }
}
