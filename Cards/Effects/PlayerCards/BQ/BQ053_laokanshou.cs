using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ053 老看守（角色，人类/警察，国家机构，费用 1，红，无领域）。
    /// 卡文：
    ///   公开 护卫1
    ///   进场触发，离场触发：从本方秘社上移除一个失控标志。
    /// </summary>
    public static class BQ053_laokanshou_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ053_laokanshou", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 公开
            var pub = KeywordEffects.Public("BQ053_1_Public");
            pub.CardText = "公开";
            data.EffectDataList.Add(pub);

            // ② 护卫1
            var guard = KeywordEffects.Guard(1);
            guard.EffectId = "BQ053_2_Guard1";
            guard.CardText = "护卫1";
            data.EffectDataList.Add(guard);

            // ③ 进场触发：从本方秘社上移除一个失控标志
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ053_3_EnterRemoveOutOfControl",
                CardText = "进场触发：从本方秘社上移除一个失控标志。",
                Timing = EffectTiming.EnterTrigger,
                Scope = ZoneScope.AreaZone,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.RemoveCounter,
                        Args = new Array<string> { "失控标志", "1", "己方秘社" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "进场时从本方秘社移除 1 个「失控标志」（若本方秘社上无失控标志则实际移除 0）。",
            });

            // ④ 离场触发：从本方秘社上移除一个失控标志（OnCardLeft 覆盖死亡/回手/封印/翻背等所有离场路径，EventCardMustBeSelf 限自身）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ053_4_LeaveRemoveOutOfControl",
                CardText = "离场触发：从本方秘社上移除一个失控标志。",
                Timing = EffectTiming.OnCardLeft,
                Scope = ZoneScope.AreaZone,
                EventCardMustBeSelf = true,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.RemoveCounter,
                        Args = new Array<string> { "失控标志", "1", "己方秘社" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "按 A13 裁定，`OnCardLeft` 已覆盖死亡、回手、封印、回牌库与潜伏翻背等所有离场路径，不另挂 `OnCardDied`；`EventCardMustBeSelf` 保证仅本卡离场时触发。",
            });
        }
    }
}
