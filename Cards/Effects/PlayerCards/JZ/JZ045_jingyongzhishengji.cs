using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// JZ045 警用直升机 效果（角色，`Cost = 5`，`Defense = 3`）。
    /// 卡文：**公开 机动 只能打出在城市地区。** 进场触发：**选择一项**：
    ///       · 在本地区的目标角色或暗藏者上放置一个锁定标志。
    ///       · 消灭位于本地区，且其上有锁定标志的目标角色或暗藏者。
    ///
    /// 逐条（《卡文落地十问》）：
    ///  · 「公开」＝关键词 → `KeywordEffects.Public()`（手牌区持续，不可用于派遣暗藏行动）；
    ///  · 「机动」＝关键词 → `KeywordEffects.Maneuver()`；
    ///  · 「只能打出在**城市**地区」＝**打出合法性**，不是触发 → `EffectData.PlayAreaSubCategory = "城市"`
    ///    （唯一判据 `EffectEngine.IsLegalPlayAreaTarget`，与 JZ043 同款；地区子类别来自地区模板，不是本卡的）；
    ///  · 「选择一项」＝**模式分支**（`EffectData.Modes`，口径：模式在**打出/结算前**选定、入堆叠后不可更改，
    ///    见 `EffectMode` 注释与 JC063 同款写法）；两个模式各自带目标声明与动作；
    ///  · 两个模式的共同筛选：**本地区**（`IsLocalZone`）＋「角色**或**暗藏者」
    ///    ⇒ `Kind=Character` ＋ `IncludeCovert`，使触发取目标与结算复检都允许暗藏者；
    ///  · 模式②以 `TargetRestriction.HasCounter` 筛选已带「锁定标志」的目标。
    /// </summary>
    public static class JZ045_jingyongzhishengji_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JZ045_jingyongzhishengji", Build);

        private static void Build(PlayerCardData data)
        {
            // 「公开」「机动」两条关键词
            var publicKeyword = KeywordEffects.Public();
            publicKeyword.EffectId = "JZ045_K_Public";
            publicKeyword.FormerAnonymousOrdinal = 0;
            data.EffectDataList.Add(publicKeyword);
            var maneuver = KeywordEffects.Maneuver();
            maneuver.EffectId = "JZ045_K_Maneuver";
            maneuver.FormerAnonymousOrdinal = 1;
            data.EffectDataList.Add(maneuver);

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ045_1_EnterChooseOne",
                CardText = "只能打出在城市地区。进场触发：选择一项：·在本地区的目标角色或暗藏者上放置一个锁定标志。" +
                           "·消灭位于本地区，且其上有锁定标志的目标角色或暗藏者。",
                Timing = EffectTiming.EnterTrigger,
                PlayAreaSubCategory = "城市",          // 「只能打出在**城市**地区」（打出合法性，不参与结算）
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Modes = new Array<EffectMode>
                {
                    new EffectMode
                    {
                        Label = "放置一个锁定标志",
                        CardText = "在本地区的目标角色或暗藏者上放置一个锁定标志。",
                        Target = new TargetSpec
                        {
                            Kind = TargetKind.Character,
                            CanTargetSelf = true,
                            IncludeCovert = true,
                            NeedsSelection = true,
                            Restrictions = new Array<TargetRestriction> { TargetRestriction.LocalZone },
                        },
                        Actions = new Array<EffectAction>
                        {
                            new EffectAction
                            {
                                Verb = ActionVerb.PlaceCounter,
                                Args = new Array<string> { "锁定标志", "1", "目标" },
                            },
                        },
                    },
                    new EffectMode
                    {
                        Label = "消灭其上带锁定标志的角色或暗藏者",
                        CardText = "消灭位于本地区，且其上有锁定标志的目标角色或暗藏者。",
                        Target = new TargetSpec
                        {
                            Kind = TargetKind.Character,
                            CanTargetSelf = true,
                            IncludeCovert = true,
                            NeedsSelection = true,
                            Restrictions = new Array<TargetRestriction>
                            {
                                TargetRestriction.LocalZone,
                                TargetRestriction.HasCounter,     // 「其上有锁定标志」
                            },
                            Param = "锁定标志",
                        },
                        Actions = new Array<EffectAction>
                        {
                            new EffectAction { Verb = ActionVerb.Destroy },
                        },
                    },
                },
                Duration = "瞬时",
                FaqNote = "打出时先选模式（入堆叠后不可更改）；模式②只能选**本地区**里已经带锁定标志的角色/暗藏者，" +
                          "没有这样的卡时该模式无合法目标。",
            });
        }
    }
}
