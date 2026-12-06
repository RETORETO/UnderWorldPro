using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// JZ053 尸舞舒拉密兹 效果（角色 / 不死生物，`Cost = 4`）。
    /// 卡文：进场触发：将你墓地中的目标【死】角色牌置于你的手中。
    ///       触发：每当一张角色牌离开你的墓地时，在目标地区生成一个行尸指示物角色。
    ///
    /// 本轮交付 **① 进场触发**：
    ///  · 目标 ＝ `Kind=Graveyard` + `Friendly`（"**你**墓地中的"）＋ `StaticSubCategory`/`Param="角色"`
    ///    （"…的**角色牌**"）＋ `Filter="领域:死亡"`（"【死】领域"）。
    ///    这一串筛法与 MSJC016② 同一口径（那里是"令墓地中【死】领域角色牌正面进场"），
    ///    ⚠ 领域必须写全名「死亡」——`DeckSearchFilter.TryParseDomain` 只认五个全名，写「死」会 fail-closed。
    ///  · 动作 ＝ `MoveToZone{"目标","手牌","正面"}`（"置于**你的**手中"），与 XQ038② 同款。
    ///
    /// **② 「触发：每当一张角色牌离开你的墓地时，在目标地区生成一个行尸指示物角色」**
    /// （2026-11-11 用户裁定"可以增加广播"后补上）：
    ///  · 「离开你的墓地」＝新时机 `EffectTiming.OnLeaveGraveyard`（`GameEvent.OnLeaveGraveyard`）。
    ///    发点＝`ZoneManager.RemoveFromAllZones`——**所有区域移动的唯一出口**（进手牌/牌库/争夺区/
    ///    附属区/得分区都要先经它把卡从源桶摘掉），在此一处即全覆盖；逐入口打点必漏且漏了不报错。
    ///    与 `MoveToGraveyard` 之于「进入墓地」是同一思路。**墓地 → 墓地**（重排）不算离开。
    ///  · 「一张**角色牌**」＝收集层门禁 `EventCardFilter = "类别:角色"`；
    ///    「**你的**墓地」＝`EventCardRelation = "本方"`（事件卡的归属是该墓地的所有者）。
    ///    两者都只在**收集阶段**判：事件卡是既成事实，写进 `Condition` 会在结算时按选定目标重判。
    ///  · 「在**目标地区**生成一个行尸指示物角色」＝`Target.Kind = Area` ＋ `NeedsSelection`
    ///    ＋ `GenerateToken{"TK001_xingshi","1","目标地区"}`（与 JZ060 同款三参：模板 UID / 数量 / 落点）。
    /// </summary>
    public static class JZ053_shiwushulamizi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JZ053_shiwushulamizi", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ053_1_DeathCharacterFromGraveToHand",
                CardText = "进场触发：将你墓地中的目标【死】角色牌置于你的手中。",
                Timing = EffectTiming.EnterTrigger,
                Forced = false,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Graveyard,
                    Restrictions = new Array<TargetRestriction>
                    {
                        TargetRestriction.Friendly,          // "**你**墓地中的"
                        TargetRestriction.StaticSubCategory,  // "…的**角色牌**"
                    },
                    Param = "角色",
                    Filter = "领域:死亡",                     // "【死】领域的"（必须写全名）
                    NeedsSelection = true,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.MoveToZone,
                        Args = new Array<string> { "目标", "手牌", "正面" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "进场时从你墓地取回一张【死】领域的角色牌到手牌；墓地没有合法目标则本触发无效果。",
            });

            // ---- ② 每当一张角色牌离开你的墓地 → 在目标地区生成一个行尸 ----
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ053_2_RaiseZombieWhenCharacterLeavesGrave",
                CardText = "触发：每当一张角色牌离开你的墓地时，在目标地区生成一个行尸指示物角色。",
                Timing = EffectTiming.OnLeaveGraveyard,
                EventCardFilter = "类别:角色",        // "一张**角色牌**"离开
                EventCardRelation = "本方",           // "**你的**墓地"（事件卡归属＝该墓地所有者）
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Area,           // "在**目标地区**"
                    NeedsSelection = true,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.GenerateToken,
                        // [模板UID, 数量, 落点]
                        Args = new Array<string> { "TK001_xingshi", "1", "目标地区" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "牌从**你的**墓地离开（回手牌、回牌库、复活回场…都算）时触发；"
                        + "从墓地**移到墓地**（重排）不算离开。衍生物由你选一个目标地区放置。",
            });
        }
    }
}
