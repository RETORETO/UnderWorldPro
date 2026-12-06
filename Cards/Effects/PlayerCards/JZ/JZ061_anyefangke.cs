using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// JZ061 暗夜访客 效果（角色 / 人类·宿主，费用 2，颜色 紫，战力 1）。
    /// 卡文：**死亡触发：从你的牌库中寻找一张名为噩梦残像的角色牌，展示该牌后置于你的手中，然后洗牌。**
    ///
    /// 实现（零新原语）：
    ///  · `Timing = OnCardDied` ＋ **`EventCardMustBeSelf = true`**（本卡自己死）；
    ///  · 检索＝`Search{"类别:角色;名称:噩梦残像", "手牌", "展示", "", "", "", "1"}`：
    ///    `Args[0]` 用 **`名称:`（完整卡名相等）**——卡文写"**名为**噩梦残像"，不是"卡名包含"；
    ///    `Args[2]` 含"展示"⇒ 置入手牌前公开展示（`RevealCardPublicly`）；`then 洗牌`由 `Search` 收尾自动完成。
    ///  ⚠ 别写成 `卡名:`（那是 `Contains` 语义，会把名字里含"噩梦残像"的衍生牌一起捞出来）。
    /// </summary>
    public static class JZ061_anyefangke_Effects
    {
        /// <summary>被检索的牌名（完整相等）。</summary>
        public const string NightmareAfterimageName = "噩梦残像";

        public static void Register()
            => CardEffectFactory.Register("JZ061_anyefangke", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ061_1_SearchAfterimageOnDeath",
                Timing = EffectTiming.OnCardDied,
                EventCardMustBeSelf = true,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Search,
                        PauseForConfirm = true,
                        // [筛选, 去向, 附加, 范围(缺省整库), 谁(缺省自己), 可以?, 数量]
                        Args = new Array<string>
                        {
                            "类别:角色;名称:" + NightmareAfterimageName, "手牌", "展示", "", "", "", "1",
                        },
                    },
                },
                Duration = "瞬时",
                CardText = "死亡触发：从你的牌库中寻找一张名为噩梦残像的角色牌，展示该牌后置于你的手中，然后洗牌。",
                FaqNote = "只找卡名**完整等于**『噩梦残像』的那一张（不是「名字含噩梦残像」）；找完照常洗牌。",
            });
        }
    }
}
