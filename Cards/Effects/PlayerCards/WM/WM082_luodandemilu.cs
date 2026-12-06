using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// 已实现机动、传闻、不能被装备结附；按实际进入的地区筛选抓牌；全场禁止屏障。
    /// 人工验收状态以逐效果台账为准。
    /// </summary>
    public static class WM082_luodandemilu_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM082_luodandemilu", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM082_2_DrawInMatchingArea", Timing = EffectTiming.EnterTrigger,
                ObserveCrossAreaMove = true, EventCardMustBeSelf = true, Forced = false,   // 普通触发默认可放弃（规则书 8.3.3／十问 §6.4；卡文无「强制」）
                EventAreaSubCategories = "荒野,山脉", EventAreaDestroyedAlternative = true,
                CardText = "触发：当落单的麋鹿进入荒野、山脉或已毁灭的地区时，抓一张牌。",
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "1", "自己" } } },
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM082_3_DenyBarrier", Timing = EffectTiming.Continuous,
                CardText = "持续：所有角色失去屏障，且不能获得屏障。",
                DeniedKeyword = "屏障", KeywordDenialScope = "全场",
            });
            // ① 机动
            var e1 = KeywordEffects.Maneuver();
            e1.EffectId = "WM082_1_Maneuver";
            e1.CardText = "机动";
            e1.FaqNote = "对抗阶段开始时可选择移动到另一个地区。";
            data.EffectDataList.Add(e1);

            // ② 传闻
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM082_1b_Famous",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "传闻",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = FamousKeywordRule.Keyword, Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                CardText = "传闻",
                FaqNote = "被丢进墓地时由传闻触发。",
            });

            // ③ 不能被装备结附
            var e3 = KeywordEffects.CannotBeAttached();
            e3.EffectId = "WM082_1c_CannotBeAttached";
            e3.CardText = "不能被装备结附";
            data.EffectDataList.Add(e3);
        }
    }
}
