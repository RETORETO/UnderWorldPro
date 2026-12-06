using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.CQ
{
    /// <summary>
    /// CQ016 前线士官 效果（角色，费用 2 ＋ 灰忠诚 1；人类/士兵；国家机构）。
    /// 卡文：**公开　进场触发：在本地区的目标角色上放置一个锁定标志。
    ///        快速行动1，横置：从你的牌库中寻找一张印刷费用为1的士兵角色牌，将其放置进场并置于本地区，然后洗牌。**
    ///
    /// 三条：
    ///  ① 公开（手牌期词条，复用 `KeywordEffects.Public`）；
    ///  ② 进场触发：本地区目标角色放锁定标志（`PlaceCounter`，先例 JZ046）；
    ///     · 卡文**没有**"强制触发"⇒ 按 8.3.3 一律**可选**（`Forced=false`）；
    ///     · 「本地区」＝`IsLocalZone`（收紧到进场落点地区），未排除自身 ⇒ 可选自己。
    ///  ③ 快速行动1＋横置：检索「印刷费用 1 的士兵角色」→ **放进场并置于本地区**。
    ///     · 激活四件套先例 JC003（`CharacterActivated` + `快速` + `横置本角色` + `Cost`）；
    ///     · 检索去向 `"进场"` 的落点＝来源所在地区（`ResolveSearchArea`），**不要**声明
    ///       `NeedsAreaTarget`（那会变成玩家自选地区，与"置于本地区"不符）；
    ///     · 洗牌是检索内置收尾，**不要**另加 `Shuffle` 动作（会把刚放上场的牌洗回去/重复洗）。
    /// </summary>
    public static class CQ016_qianxianshiguan_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("CQ016_qianxianshiguan", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 公开
            var pub = KeywordEffects.Public();
            pub.EffectId = "CQ016_1_Public";
            pub.CardText = "公开";
            data.EffectDataList.Add(pub);

            // ② 进场触发：本地区目标角色放一个锁定标志（可选）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ016_2_PlaceLockOnLocalCharacter",
                CardText = "进场触发：在本地区的目标角色上放置一个锁定标志。",
                Timing = EffectTiming.EnterTrigger,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    CanTargetSelf = true,                 // 十问 §4.4：卡文未写「其他」，与下方 FaqNote 口径一致
                    NeedsSelection = true,
                    IsLocalZone = true,
                    IncludeCovert = false,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceCounter,
                        Args = new Array<string> { "锁定标志", "1", "目标" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "卡文无「强制触发」⇒ 可选（8.3.3）。目标须与本卡同地区；未排除自身，可选本卡自己。",
            });

            // ③ 快速行动1，横置：检索印刷费用 1 的士兵角色 → 放进场置于本地区 → 洗牌
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ016_3_SearchCost1SoldierIntoPlay",
                CardText = "快速行动1，横置：从你的牌库中寻找一张印刷费用为1的士兵角色牌，将其放置进场并置于本地区，然后洗牌。",
                Timing = EffectTiming.CharacterActivated,
                ActivateWindow = "快速",
                ActivateCondition = "横置本角色",
                Cost = 1,
                Forced = false,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Search,
                        // [筛选] ; [去向＝进场（来源所在地区）] ; [附加] ; [范围＝整个牌库]
                        Args = new Array<string> { "费用=1;类别:角色;子类别:士兵", "进场", "", "牌库" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "「印刷费用」读模板 `Cost`（不是当前费用）；检索必定洗牌、不可取消；" +
                          "放进的牌按正常进场处理（会触发它自己的进场触发）。",
            });
        }
    }
}
