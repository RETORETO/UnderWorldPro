using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.BH
{
    /// <summary>
    /// BH052 头狼灰霜（角色 / 狼 / 中立 / 独有“灰霜” / 费用 4 / 战力 1 / 防御 1）。
    ///
    /// 卡文：**【隐秘】机动　不能被装备结附
    ///        现身触发：在本地区生成两个野狼指示物角色。
    ///        持续：本地区每有一个其他本方狼角色，头狼灰霜获得额外的［黑眼］和+1防御力。**
    ///
    /// 落地十问要点：
    ///  · ①「【隐秘】机动」＝ `Continuous` ＋ `PrereqSpec{CouncilMark, CouncilMarks.Secret, 1}` ＋
    ///    `ContinuousGrants[{Kind="Keyword", Value="机动", Amount=1}]`：
    ///      - 带有 `PrereqSpec` ⇒ `HasUnconditionalInherentKeyword("机动") == false`；
    ///      - 当本方秘社有【隐秘】标志时，运行期账本授予 `"机动"`，`TriggerRegistry` 经
    ///        `KeywordEffects.RuntimeTriggerTemplates()["机动"]` 自动合成 `ManeuverTrigger`（对抗阶段开始可选移动）；
    ///      - 标志移除后账本撤销 `"机动"`，`HasActiveKeyword("机动") == false` 且不再收集机动触发；
    ///  · ②「不能被装备结附」＝ `KeywordEffects.CannotBeAttached()`（`StaticEffect.Param == ""` ⇒ 只拦装备类附属，
    ///    对照 `EffectEngine.GetCannotBeAttachedScope` 与 TK013）；
    ///  · ③「现身触发：在本地区生成两个野狼指示物角色。」＝ `UncoverTrigger` ＋ `GenerateToken{"TK013_yelang", "2", "本地区"}`；
    ///  · ④「持续：本地区每有一个其他本方狼角色，头狼灰霜获得额外的［黑眼］和+1防御力。」＝ `Continuous` ＋
    ///    `PrereqSpec{ ScaleExpr = "计数:区域:争夺区:角色:自己:狼:本地区:排除自身" }`（`ScopedZoneCountRule` 8 段语法：
    ///    仅本地区、仅本方、仅正面非暗藏狼角色、排除自身）＋ `ContinuousGrants` 双通道（`Icon:黑眼`＋`Attribute:调查`＋`Attribute:防御`）。
    /// </summary>
    public static class BH052_toulanghuishuang_Effects
    {
        /// <summary>野狼指示物角色的模板 UID（`Cards/Data/PlayerCards/TK/TK013_yelang.tres`）。</summary>
        public const string WolfTokenUid = "TK013_yelang";

        public static void Register()
            => CardEffectFactory.Register("BH052_toulanghuishuang", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 【隐秘】机动（运行期关键词授予，由 TriggerRegistry.RuntimeTriggerTemplates 合成机动触发）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH052_1_SecretManeuver",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "本方秘社有【隐秘】标志",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.CouncilMark,
                    Param = CouncilMarks.Secret,
                    Amount = 1,
                },
                ContinuousEffect = "【隐秘】机动",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "机动", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                CardText = "【隐秘】机动",
                FaqNote = "仅当本方秘社上有【隐秘】标志时具有「机动」；标志移除后同步失去关键字与对抗前机动触发。",
            });

            // ② 不能被装备结附
            var noEquip = KeywordEffects.CannotBeAttached();
            noEquip.EffectId = "BH052_2_CannotBeEquipped";
            noEquip.CardText = "不能被装备结附";
            noEquip.FaqNote = "只拦截子类别含「装备」的附属；非装备附属（如状态/诅咒）不受本条阻止。";
            data.EffectDataList.Add(noEquip);

            // ③ 现身触发：在本地区生成两个野狼指示物角色
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH052_3_UncoverSpawnWolves",
                Timing = EffectTiming.UncoverTrigger,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.GenerateToken,
                        Args = new Array<string> { WolfTokenUid, "2", "本地区" },
                    },
                },
                Duration = "瞬时",
                CardText = "现身触发：在本地区生成两个野狼指示物角色。",
                FaqNote = "暗藏现身进场时触发，在本卡所在地区生成 2 个本方野狼（TK013_yelang）指示物角色；"
                        + "生成的野狼随即计入 ④ 的本地区其他本方狼角色缩放。",
            });

            // ④ 持续：本地区每有一个其他本方狼角色，获得［黑眼］和+1防御力
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH052_4_ScalePerOtherLocalWolf",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "本地区每有一个其他本方狼角色",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    ScaleExpr = "计数:区域:争夺区:角色:自己:狼:本地区:排除自身",
                },
                ContinuousEffect = "本地区每有一个其他本方狼角色，头狼灰霜获得额外的［黑眼］和+1防御力",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Icon", Value = "黑眼", Amount = 1 },
                    new EffectGrant { Kind = "Attribute", Value = "调查", Amount = 1 },
                    new EffectGrant { Kind = "Attribute", Value = "防御", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                CardText = "持续：本地区每有一个其他本方狼角色，头狼灰霜获得额外的［黑眼］和+1防御力。",
                FaqNote = "按本地区其他正面本方「狼」角色数量 N 实时缩放（不含自身、不含敌方狼、不含外地区狼、不含暗藏者）；"
                        + "每有 1 个授予 1 个［黑眼］（+1调查）与 +1 防御力。",
            });
        }
    }
}
