using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// JZ010 “伯劳” 效果（角色 / 人类·猎手，`Cost = 4`，`Strength = 1`，`Defense = 2`）。
    /// 卡文两行：
    ///  ① **创伤袭击1**
    ///  ② **触发：若有角色因“伯劳”的袭击能力而死亡，你可以将“伯劳”移动到另一个地区并潜伏。**
    ///
    /// 本轮交付 **①**：
    ///  · 用户 2026-11-07 口径（原文）：「**创伤袭击1 代表这是一个造成创伤而不是普通伤害的袭击1**」
    ///    —— 不是"袭击1 ＋ 额外 1 创伤"两段效果；
    ///  · 唯一实现 `KeywordEffects.TraumaStrike(1)`（LC 批B4 就已经写好，注释里也点名了本卡），
    ///    与 `Strike` 完全同构，唯一差别是 `DealDamage` 的第二参数从缺省（伤害）变成 `"创伤"`；
    ///  · 收集走 `IsStrike` / `StrikeAmount` 那套（现身进场时**每个来源各自成一条触发**，2026-11 修正后不再求和合并）。
    ///    因此不需要在这里写任何"触发"逻辑——**写成 `EffectData` 一条就够**。
    ///
    /// **②（因本卡袭击致死的角色 ⇒ 可移动到另一地区并潜伏）未写**，缺两件事：
    ///  · 「**因『伯劳』的袭击能力而死亡**」需要"死亡致因是否为本卡的某条袭击效果"的判据；
    ///    现有 `CardManager.DeathCause` 只有 `Damage/Destroy/Sacrifice…` 这些**大类**，
    ///    `TriggerContext.CausePlayerId` 也只记"谁造成的"，不记"哪条效果造成的"
    ///    （`LastDeathCauseEffectId` 这类字段不存在）；
    ///  · 「移动到另一个地区**并潜伏**」＝`Move` ＋ `SetCovert(true)` 两条动作串联。`Flicker` 是
    ///    "潜伏→立刻现身"的**整体原语**，与此处方向相反，不能复用；单写 `SetCovert` 也没有对应的
    ///    `ActionVerb`（潜伏在既有卡里都是"派遣/进场时"的入场形态，不是结算期动作）。
    ///  按"不写半条"记账，见 `原语需求-JZ.md`。
    /// </summary>
    public static class JZ010_bolao_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JZ010_bolao", Build);

        private static void Build(PlayerCardData data)
        {
            var traumaStrike = KeywordEffects.TraumaStrike(1);
            traumaStrike.EffectId = "JZ010_1_TraumaStrike1";
            data.EffectDataList.Add(traumaStrike);
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ010_2_MoveAndLatentAfterStrike",
                CardText = "触发：若有角色因「伯劳」的袭击能力而死亡，你可以将「伯劳」移动到另一个地区并潜伏。",
                Timing = EffectTiming.OnCardDied, Scope = ZoneScope.AreaZone,
                // 【2026-11-23 用户纠正裁定】**两段触发是正确的**，本条是独立的第二个触发：
                // 卡文"触发：若有角色因「伯劳」的袭击能力而死亡…"自成一个带"触发"前缀的时机条目
                // ⇒ 与上面的创伤袭击**各占一次触发排序窗**（玩家可分别决定是否触发），不得合并成
                // "一个效果的连续"，也不得跳过排序窗（2026-11-22 那次 `SilentTrigger` 裁定已作废）。
                // 收集层门禁照常：`OwnLethalStrikeOnly` 判"是不是本卡袭击打死的角色"，
                // `EventCardFilter` 判死者当时的正面状态。
                OwnLethalStrikeOnly = true, EventCardFilter = "类别:角色;朝向:正面", NeedsAreaTarget = true,
                AreaTargetExcludesCardArea = true,
                Target = new TargetSpec { Kind = TargetKind.Area, NeedsSelection = true },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Move, Args = new Array<string> { "自身", "", "并潜伏" },
                        RequireSourceVersionUnchanged = true },
                },
            });
        }
    }
}
