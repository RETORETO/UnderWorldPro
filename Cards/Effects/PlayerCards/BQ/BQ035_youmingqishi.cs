using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ035 幽冥骑士（角色 / 吸血鬼·猎手 / 王座会 / 费用 5 / 紫忠诚 1 / 先手调 1 / 战 2 / 势 1 / 防 3）。
    ///
    /// 卡文：**机动　威名
    ///        持续：所有有名为鲜血的附属结附于其上的本方吸血鬼角色获得机动。
    ///        持续：所有有装备或武器附属结附于其上的本方吸血鬼角色获得威名。**
    ///
    /// 落地十问要点：
    ///  · ① 固有「机动」＝ 无条件持续关键字声明（`BQ035_1a_ManeuverKeyword`）＋ `KeywordEffects.Maneuver()`
    ///    （`BQ035_1b_Maneuver`），保证关键字查询命中且运行期合成通道跳过不双触发；
    ///  · ② 固有「威名」＝ 无条件持续关键字声明（`BQ035_2a_WeiMingKeyword`）＋ `KeywordEffects.WeiMing()`
    ///    （`BQ035_2b_WeiMing`），同样避免与运行期合成通道双触发；
    ///  · ③ 持续光环一（`BQ035_3_AuraBloodManeuver`）：`IsAura = true` ＋ `AuraKeyByEffect = true`
    ///    ＋ `AuraFiltersApplyToSource = true` ＋ `AuraRelation = "本方"` ＋ `AuraFilterSubCategory = "吸血鬼"`
    ///    ＋ `AuraRequiresAttachedFilter = "名称:鲜血"` → 授予 `Keyword:"机动"`（支持标准「鲜血」与变形为「鲜血」的附属）；
    ///  · ④ 持续光环二（`BQ035_4_AuraEquipWeaponWeiMing`）：`IsAura = true` ＋ `AuraKeyByEffect = true`
    ///    ＋ `AuraFiltersApplyToSource = true` ＋ `AuraRelation = "本方"` ＋ `AuraFilterSubCategory = "吸血鬼"`
    ///    ＋ `AuraRequiresAttachedFilter = "子类别:装备,武器"` → 授予 `Keyword:"威名"`；
    ///  · 附属结附、脱离或幽冥骑士离场时均经 `ReevaluateAuras` / `UnregisterPersistent` 实时授予/撤销。
    /// </summary>
    public static class BQ035_youmingqishi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ035_youmingqishi", Build);

        private static void Build(PlayerCardData data)
        {
            // ①-a 机动（固有关键字声明，避免光环自授时运行期通道重复合成）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ035_1a_ManeuverKeyword",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "关键字：机动（对抗阶段开始时可移动至另一个地区）",
                Duration = "常驻",
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "机动", Amount = 1 },
                },
                CardText = "机动",
                FaqNote = "固有机动关键字声明；触发本体由 BQ035_1b_Maneuver 承担，`TriggerRegistry` 不重复合成。",
            });

            // ①-b 机动（对抗前移动触发本体）
            var maneuver = KeywordEffects.Maneuver();
            maneuver.EffectId = "BQ035_1b_Maneuver";
            data.EffectDataList.Add(maneuver);

            // ②-a 威名（固有关键字声明）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ035_2a_WeiMingKeyword",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "关键字：威名（战斗对抗获胜后在本地区放置一个本方势力标志）",
                Duration = "常驻",
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "威名", Amount = 1 },
                },
                CardText = "威名",
                FaqNote = "固有威名关键字声明；触发本体由 BQ035_2b_WeiMing 承担，`TriggerRegistry` 不重复合成。",
            });

            // ②-b 威名（战斗获胜触发本体）
            var weiMing = KeywordEffects.WeiMing();
            weiMing.EffectId = "BQ035_2b_WeiMing";
            data.EffectDataList.Add(weiMing);

            // ③ 持续光环：所有有名为鲜血的附属结附于其上的本方吸血鬼角色获得机动
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ035_3_AuraBloodManeuver",
                CardText = "持续：所有有名为鲜血的附属结附于其上的本方吸血鬼角色获得机动。",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                IsAura = true,
                AuraKeyByEffect = true,
                AuraFiltersApplyToSource = true,
                AuraRelation = "本方",
                AuraFilterSubCategory = "吸血鬼",
                AuraRequiresAttachedFilter = "名称:鲜血",
                ContinuousPrereq = "常驻",
                ContinuousEffect = "所有有名为鲜血的附属结附于其上的本方吸血鬼角色获得机动",
                Duration = "常驻",
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "机动", Amount = 1 },
                },
                FaqNote = "仅对结附有名为「鲜血」的附属之本方正面吸血鬼角色生效；附属脱离或本卡离场时自动撤销。",
            });

            // ④ 持续光环：所有有装备或武器附属结附于其上的本方吸血鬼角色获得威名
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ035_4_AuraEquipWeaponWeiMing",
                CardText = "持续：所有有装备或武器附属结附于其上的本方吸血鬼角色获得威名。",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                IsAura = true,
                AuraKeyByEffect = true,
                AuraFiltersApplyToSource = true,
                AuraRelation = "本方",
                AuraFilterSubCategory = "吸血鬼",
                AuraRequiresAttachedFilter = "子类别:装备,武器",
                ContinuousPrereq = "常驻",
                ContinuousEffect = "所有有装备或武器附属结附于其上的本方吸血鬼角色获得威名",
                Duration = "常驻",
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "威名", Amount = 1 },
                },
                FaqNote = "仅对结附有装备或武器附属之本方正面吸血鬼角色生效；附属脱离或本卡离场时自动撤销。",
            });
        }
    }
}
