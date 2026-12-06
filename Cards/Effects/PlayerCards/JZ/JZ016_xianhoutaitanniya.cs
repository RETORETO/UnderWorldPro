using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// 已实现领袖、灵体、准备步骤生成仙灵斗士，以及具名角色持续前提下失去领袖并获得屏障。
    /// 原语已接线，人工验收状态以逐效果台账为准。
    /// </summary>
    public static class JZ016_xianhoutaitanniya_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JZ016_xianhoutaitanniya", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ016_2_OberonCondition", Timing = EffectTiming.Continuous,
                CardText = "持续：若你操控仙王奥伯龙，则仙后泰坦尼亚失去领袖，获得屏障。",
                PrereqSpec = new ContinuousPrereqSpec { Kind = PrereqKind.ControlsNamedCharacter, Param = "仙王奥伯龙" },
                DeniedKeyword = "领袖", KeywordDenialScope = "自身",
                ContinuousGrants = new Array<EffectGrant> { new EffectGrant { Kind = "Keyword", Value = "屏障" } },
            });
            // ① 领袖
            var leader = KeywordEffects.Leader();
            leader.EffectId = "JZ016_1_Leader";
            leader.CardText = "领袖";
            data.EffectDataList.Add(leader);

            // ② 灵体（无工厂，手写持续关键字授予）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ016_2_Spirit",
                CardText = "灵体",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "灵体",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "灵体", Amount = 1 },
                },
                Duration = "常驻",
                FaqNote = "灵体＝战斗伤害防止（`DamageRules.IsSpirit` 判据）；没有 `KeywordEffects` 工厂，必须手写授予。",
            });

            // ③ 准备步骤触发：在本地区生成一个仙灵斗士角色指示物
            //    「准备步骤」＝`OnTurnStarted`（全卡库同一约定，见 ZHJZ065-2）。
            //    卡文没有"强制/必须"字样 ⇒ `Forced = false`（走可选窗口，玩家可放弃）。
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ016_3_PrepareCreateFairyWarrior",
                CardText = "准备步骤触发：在本地区生成一个仙灵斗士角色指示物。",
                Timing = EffectTiming.OnTurnStarted,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.GenerateToken,
                        // [模板UID, 数量, 落点]：落点"本地区"＝来源卡所在地区
                        Args = new Array<string> { "TK006_xianlingdoushi", "1", "本地区" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "指示物模板＝`TK006_xianlingdoushi`（仙灵斗士，`Cards/Data/PlayerCards/TK/`）；生成到本卡所在地区。",
            });
        }
    }
}
