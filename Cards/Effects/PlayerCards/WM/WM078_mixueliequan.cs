using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// 已实现不能被装备结附、创伤2、本地区敌方锁定或创伤持续前提的黑眼，以及相邻地区每回合一次移动。
    /// 人工验收状态以逐效果台账为准。
    /// </summary>
    public static class WM078_mixueliequan_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM078_mixueliequan", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM078_2_LocalEnemyMarker", Timing = EffectTiming.Continuous,
                CardText = "持续：若本地区上的敌方角色或暗藏者上有锁定或创伤标志，则觅血猎犬获得［黑眼］。",
                PrereqSpec = new ContinuousPrereqSpec { Kind = PrereqKind.LocalEnemyHasMarker, Param = "锁定标志,创伤标志" },
                ContinuousGrants = new Array<EffectGrant>
                { new EffectGrant { Kind = "Icon", Value = "黑眼" }, new EffectGrant { Kind = "Attribute", Value = "调查" } },
            });
            // ① 不能被装备结附
            var e1 = KeywordEffects.CannotBeAttached();
            e1.EffectId = "WM078_1_CannotBeAttached";
            e1.CardText = "不能被装备结附";
            data.EffectDataList.Add(e1);

            // ② 创伤2
            var e2 = KeywordEffects.Trauma(2);
            e2.EffectId = "WM078_1b_Trauma2";
            e2.CardText = "创伤2";
            e2.FaqNote = "参与战斗对抗并获胜时，可把最多 2 点战斗伤害改为创伤。";
            data.EffectDataList.Add(e2);

            // ③ 行动2：将觅血猎犬移动到一个相邻地区上。该能力每回合只能发动一次。
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM078_3_MoveAdjacentOncePerTurn",
                CardText = "行动2：将觅血猎犬移动到一个相邻地区上。该能力每回合只能发动一次。",
                Timing = EffectTiming.CharacterActivated,
                ActivateWindow = "行动",                 // 卡文写"行动"（不是快速行动）
                Cost = 2,                                // "行动2"＝2 点法力
                MaxUsesPerTurn = 1,                      // "每回合只能发动一次"
                RequireSourceVersionUnchanged = true,
                NeedsAreaTarget = true,                  // "移动到一个相邻地区"⇒ 选一个地区作落点
                AreaTargetAdjacentOnly = true,           // **相邻**（线性槽位 ±1，不含本地区；DQ018 口径）
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    // 第一个参数是被移动的卡；目的地从已选地区读取。
                    new EffectAction { Verb = ActionVerb.Move, Args = new Array<string> { "自身" } },
                },
                Duration = "瞬时",
                FaqNote = "只能在行动步骤发动、每回合 1 次、费用 2；落点只能是**相邻**地区（不能原地不动）。",
            });
        }
    }
}
