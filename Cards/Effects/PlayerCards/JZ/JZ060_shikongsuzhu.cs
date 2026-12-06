using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// JZ060 时空宿主 效果（角色 / 人类·宿主，`Cost = 2`，梦境行者）。
    /// 卡文：死亡触发：在本地区生成一个梦魇角色指示物。
    ///
    /// 判读（《卡文落地十问》）：
    ///  · 第 3 问：「**死亡触发：**」在卡面上写在最前、且写的是"本角色自己死"⇒
    ///    `Timing = OnCardDied` ＋ **`EventCardMustBeSelf = true`**（卡文没有"一个角色死亡时"这种旁观句，
    ///    不写本标志就会变成"任何角色死亡都触发"）；
    ///  · 第 4 问：**不取目标**——"本地区"是落点，不是玩家选的东西（`NeedsSelection = false`）；
    ///  · 落点取 `"目标地区"`（＝本次结算的 `targetAreaId`）：触发条目在入栈时已把
    ///    **触发时所在地区（＝死亡地）**写进 `TargetAreaId`（`SourceAreaAtTrigger`），
    ///    这正是卡文的"本地区"。⚠ **不要写 `"本地区"`**：那个选择器读 `source.ZoneDetailId`，
    ///    而本效果结算时来源卡**已经躺在墓地**、`ZoneDetailId` 被清空 ⇒ 会 fail-closed 一个都不生成。
    ///  · 指示物本体＝卡池模板 `TK005_mengyan`（梦魇），走既有动词 `GenerateToken`（模板实例化，
    ///    快照/UI/结算全部照常，不是"凭空造卡"）。
    /// </summary>
    public static class JZ060_shikongsuzhu_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JZ060_shikongsuzhu", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ060_1_DeathSpawnNightmare",
                CardText = "死亡触发：在本地区生成一个梦魇角色指示物。",
                Timing = EffectTiming.OnCardDied,
                EventCardMustBeSelf = true,      // "死亡触发"＝本卡自己死
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.GenerateToken,
                        // [模板UID, 数量, 落点]：落点用"目标地区"＝死亡地快照
                        Args = new Array<string> { "TK005_mengyan", "1", "目标地区" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "本角色死亡时，在**它死亡时所在的地区**生成一个梦魇角色指示物（指示物由控制者操控）。",
            });
        }
    }
}
