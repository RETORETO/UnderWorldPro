using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XQ
{
    /// <summary>
    /// XQ042 幻华 效果（附属卡，子类别 梦境，费用 1，紫）。
    /// 卡文：**结附于目标地区　撤回（当所在的地区被赢取时，将该牌移回其拥有者手上，而非置于牌库底。）
    ///       进场触发：抓一张牌。**
    ///
    /// 实现：
    ///  · 打出目标＝**地区**（`TargetRule.Make(TargetKind.Area)`）——结附地区的附属进 `AttachedZone` 且
    ///    `AttachedTo == null`（由 `ZoneManager.AttachAndRegister(card, null, areaUid)` 落地）。
    ///  · **撤回** ＝ `KeywordEffects.Withdraw()`。⚠ 本批顺带修了它的一处既有缺陷：原实现把 `Scope` 写死成
    ///    `AreaZone`，而结附类附属的实际区域是 `AttachedZone` ⇒ 持续效果不登记 ⇒ 关键词没授上 ⇒
    ///    赢取地区时被当普通卡送回牌库底（全库 3 张"结附地区 + 撤回"：XQ042 / BH045 / BQ041 都受影响）。
    ///    现在改为不声明 Scope，走 `GetDefaultScope`（附属 → `AttachTarget`、角色 → `AreaZone`）。
    ///  · 进场触发：抓一张牌（`Draw{"1"}`）。卡文没写"你可以"但项目口径是**触发一律非强制**
    ///    （`Forced` 缺省 false，与 JC052 同款：玩家可在触发排序窗放弃），故不显式设 `Forced`。
    /// </summary>
    public static class XQ042_huanhua_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XQ042_huanhua", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Godot.Collections.Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Area),
            };

            // 撤回：地区被赢取时回 OWNER 手牌（而不是牌库底）
            var withdraw = KeywordEffects.Withdraw();
            withdraw.EffectId = "XQ042_A_Withdraw";
            data.EffectDataList.Add(withdraw);

            // 进场触发：抓一张牌
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ042_B_EnterDrawOne",
                Timing = EffectTiming.EnterTrigger,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "1" } },
                },
                Duration = "瞬时",
                FaqNote = "进场时抓一张牌；本卡所在地区被赢取时移回拥有者手牌（撤回）。",
            });
        }
    }
}
