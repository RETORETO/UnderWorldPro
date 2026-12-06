using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ030 裁定官（角色 / 吸血鬼·政治家 / 王座会 / 费用 2 / 紫忠诚 1 / 先手势 1 / 防 1）。
    ///
    /// 卡文：**触发：当一个附属结附于本方角色上时，抓一张牌。**
    ///
    /// 落地十问要点：
    ///  · ① 旁观结附触发：`EffectTiming.OnAttached`（对应 `GameEvent.OnAttached`，由 `ZoneManager.AttachAndRegister`
    ///    完成宿主双向绑定后广播）＋ `Scope = ZoneScope.AreaZone` ＋ `Forced = false`；
    ///  · 宿主门禁：`AttachHostKind = TargetKind.Character` ＋ `AttachHostRelation = "本方"`：
    ///      - 结附于本方正面角色（含裁定官自身，不论附属归属本方或敌方）均触发抓 1 张牌；
    ///      - 结附于敌方角色、本方/敌方秘社、地区（`AttachHost == null`）或暗藏者均不触发；
    ///      - 裁定官自身处于暗藏态或不在争夺区时不触发。
    /// </summary>
    public static class BQ030_caidingguan_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ030_caidingguan", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ030_1_OnAttachedToFriendlyCharacterDraw",
                CardText = "触发：当一个附属结附于本方角色上时，抓一张牌。",
                Timing = EffectTiming.OnAttached,
                Scope = ZoneScope.AreaZone,
                Forced = false,
                AttachHostKind = TargetKind.Character,
                AttachHostRelation = "本方",
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "1" } },
                },
                Duration = "瞬时",
                FaqNote = "任意附属（本方或敌方）结附于本方正面角色（含自身）时触发抓 1 张牌；"
                        + "结附于地区、秘社、暗藏者或敌方角色时不触发。",
            });
        }
    }
}
