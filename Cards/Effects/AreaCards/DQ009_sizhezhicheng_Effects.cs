using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.AreaCards
{
    /// <summary>
    /// DQ009 死者之城 —— 地区卡"赢取触发"效果。
    ///
    /// 卡文：赢取触发：**选择一个地区**，由赢取死者之城的玩家开始，每位玩家令各自墓地中的一张角色牌
    /// **正面进场**并放置于该地区。
    /// FAQ：当使用死者之城的赢取触发能力选择带有「混乱」关键词的角色时，需要**随机选择**进入的地区。
    ///
    /// 实现：
    ///  · `Target{Kind=Area, NeedsSelection=true}` ⇒ 触发入堆叠前由玩家点选一个地区（`GetValidTargetUidsForTrigger`
    ///    的地区分支），选中值落进 `StackEntry.TargetAreaId`，结算时作为 `targetAreaId` 传给效果；
    ///  · `EachPlayerPick{"墓地","类别:角色","必须","进场","任意"}` ⇒ 每位玩家（先手优先）从**自己的墓地**挑一张
    ///    角色牌，**正面**放进该地区（`CardManager.MoveCardToArea`，照常广播进场触发）；
    ///  · 无合法候选（墓地没有角色牌）的玩家跳过，不付出任何东西。
    /// 未做：FAQ 的「混乱」关键词随机落点——当前卡池没有该关键词的判定接点（`grep 混乱` 零命中），
    /// 待该关键词进入引擎后再补（已登记为已知缺口）。
    /// </summary>
    public static class DQ009_sizhezhicheng_Effects
    {
        public static void RegisterAll()
            => AreaEffectFactory.Register("DQ009_sizhezhicheng", Build);

        private static void Build(AreaCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "DQ009_A_WinTriggerGraveyardToArea",
                Timing = EffectTiming.AreaWinTrigger,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Area,          // 选择一个地区（结果落 TargetAreaId）
                    NeedsSelection = true,
                    MassMode = MassMode.Single,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.EachPlayerPick,
                        // 每位玩家各自墓地里的一张**角色牌**，正面放进选定地区
                        Args = new Array<string> { "墓地", "类别:角色", "必须", "进场", "任意" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "赢取死者之城：选择一个地区，由赢取者开始，每位玩家各令自己墓地中的一张角色牌正面进场到该地区。",
            });
        }
    }
}
