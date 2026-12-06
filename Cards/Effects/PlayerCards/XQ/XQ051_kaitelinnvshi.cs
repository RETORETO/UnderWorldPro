using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XQ
{
    /// <summary>
    /// XQ051 凯特琳女士 效果（角色，人类/政治家，费用 2；前缀「公开」「声望」）。
    /// 卡文：**公开 声望 进场触发：本回合中，本地区略过战斗对抗步骤。**
    ///
    /// 实现（**零新原语**，全靠 P3·K18 的"本回合型地区级略过对抗"）：
    ///  · 前缀两条各自显式装载：`KeywordEffects.Public()` / `RenownKeyword() + Renown()`
    ///    （`HasInherentKeyword` 只读 `EffectDataList`，没有"按卡面文本自动装载"）。
    ///  · 「本回合中，本地区略过战斗对抗步骤」＝ `ActionVerb.SkipAreaCombat{"战斗"}`
    ///    （JC118 停战协议同款；登记 `TimedMod{Kind="AreaCombatSkip"}`，回合结束由 `ExpireTurnEndEffects` 出栈）。
    ///    ⚠ **只写「战斗」**，不要照抄 JC118 的「调查,战斗,势力」——那是"略过对抗阶段"的整段略过。
    ///  · 落点地区：`SkipAreaCombat` 取 `targetAreaId`、缺省回退 `source.ZoneDetailId`；本卡是进场触发的角色，
    ///    没有选中目标地区 ⇒ 自动落到"它进场的那个地区"＝卡文的"本地区"，**不要**再给它加地区目标槽
    ///    （加了会要求玩家选地区，与"本地区"矛盾）。
    ///  · `Forced = false`：卡文只写"进场触发："、没有"强制/必须"
    ///    ⇒ 可放弃（《卡文落地十问》§三-3；2026-11-09 XQ/LC 卡文核查修正）。
    /// </summary>
    public static class XQ051_kaitelinnvshi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XQ051_kaitelinnvshi", Build);

        private static void Build(PlayerCardData data)
        {
            // ---- 前缀：公开 + 声望 ----
            var publicKw = KeywordEffects.Public();
            publicKw.EffectId = "XQ051_0_Public";
            data.EffectDataList.Add(publicKw);

            var renownKw = KeywordEffects.RenownKeyword();
            renownKw.EffectId = "XQ051_0_RenownKeyword";
            data.EffectDataList.Add(renownKw);

            var renown = KeywordEffects.Renown();
            renown.EffectId = "XQ051_0_Renown";
            data.EffectDataList.Add(renown);

            // ---- 进场触发：本回合本地区略过战斗对抗 ----
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ051_1_SkipCombatInAreaThisTurn",
                Timing = EffectTiming.EnterTrigger,
                Forced = false,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.SkipAreaCombat, Args = new Array<string> { "战斗" } },
                },
                Duration = "直到回合结束",
                FaqNote = "只略过**战斗**对抗：调查与势力对抗照常结算。影响的是它进场的那个地区，且只到本回合结束。",
            });
        }
    }
}
