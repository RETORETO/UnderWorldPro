using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.BH
{
    /// <summary>
    /// BH042 威廉夫妇（角色 / 人类·罪犯 / 方碑序列 / 费用 4 / 黑忠诚 1 / 先手调 2 / 势 1 / 防 2 / 唯一）。
    ///
    /// 卡文（以 `BH042_weilianfufu.tres` 原文为准）：
    /// **声望　【隐秘】撤回
    ///   持续：所有结附于地区上，且副名为圣甲虫产业的本方附属获得［黑眼］［黑星］。**
    ///
    /// 落地十问要点：
    ///  · ① 固有「声望」＝ `KeywordEffects.RenownKeyword()`（`BH042_1a_RenownKeyword`）＋
    ///    `KeywordEffects.Renown()`（`BH042_1b_Renown`，每次势力对抗结束按本地区声望角色较多方放置势力标志，
    ///    未横置才触发、广播窗口去重、非强制；`TriggerRegistry` 对固有关键字跳过运行期合成）；
    ///  · ②「【隐秘】撤回」＝ `KeywordEffects.Withdraw()` 叠加 `PrereqSpec{CouncilMark, CouncilMarks.Secret, 1}`
    ///    （`BH042_2_SecretWithdraw`，有【隐秘】标志时地区被赢取回拥有者手牌，移除标志后自动撤销）；
    ///  · ③ 持续光环（`BH042_3_AuraScarabAreaAttachments`）：`IsAura = true` ＋ `AuraKeyByEffect = true`
    ///    ＋ `AuraRelation = "本方"` ＋ `AuraAttachedToAreaOnly = true` ＋ `AuraFilterSubCardName = "圣甲虫产业"`
    ///    → 授予 `Icon:黑眼`（折算调查 +1）与 `Icon:黑星`（折算势力 +1）；
    ///    仅作用于结附于地区上（`AttachedTo == null`）的本方圣甲虫产业附属，排除结附于秘社/角色者及敌方附属，
    ///    所授能力由 `AreaStatsCalculator` 统一计入地区调查/势力总值。
    /// </summary>
    public static class BH042_weilianfufu_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BH042_weilianfufu", Build);

        private static void Build(PlayerCardData data)
        {
            // ①-a 声望（固有关键字声明）
            var renownKw = KeywordEffects.RenownKeyword();
            renownKw.EffectId = "BH042_1a_RenownKeyword";
            renownKw.CardText = "声望";
            data.EffectDataList.Add(renownKw);

            // ①-b 声望（势力对抗结束触发本体）
            var renown = KeywordEffects.Renown();
            renown.EffectId = "BH042_1b_Renown";
            data.EffectDataList.Add(renown);

            // ② 【隐秘】撤回
            var withdraw = KeywordEffects.Withdraw();
            withdraw.EffectId = "BH042_2_SecretWithdraw";
            withdraw.CardText = "【隐秘】撤回";
            withdraw.ContinuousPrereq = "本方秘社有【隐秘】标志";
            withdraw.PrereqSpec = new ContinuousPrereqSpec
            {
                Kind = PrereqKind.CouncilMark,
                Param = CouncilMarks.Secret,
                Amount = 1,
            };
            withdraw.ContinuousEffect = "【隐秘】撤回（本方秘社有【隐秘】标志时，地区被赢取时回拥有者手牌而非牌库底）";
            withdraw.FaqNote = "仅当本方秘社上有【隐秘】标志时具有撤回；标志移除后失去撤回，地区被赢取时改回牌库底。";
            data.EffectDataList.Add(withdraw);

            // ③ 持续光环：所有结附于地区上，且副名为圣甲虫产业的本方附属获得［黑眼］［黑星］
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH042_3_AuraScarabAreaAttachments",
                CardText = "持续：所有结附于地区上，且副名为圣甲虫产业的本方附属获得［黑眼］［黑星］。",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                IsAura = true,
                AuraKeyByEffect = true,
                AuraRelation = "本方",
                AuraAttachedToAreaOnly = true,
                AuraFilterSubCardName = "圣甲虫产业",
                ContinuousPrereq = "常驻",
                ContinuousEffect = "所有结附于地区上且副名为圣甲虫产业的本方附属获得［黑眼］［黑星］",
                Duration = "常驻",
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Icon", Value = "黑眼", Amount = 1 },
                    new EffectGrant { Kind = "Icon", Value = "黑星", Amount = 1 },
                },
                FaqNote = "以 .tres 原文为准授予［黑眼］（+1调查）与［黑星］（+1势力）；仅命中结附于地区上（AttachedTo==null）"
                        + "且副名为「圣甲虫产业」的本方附属，不命中结附于秘社/角色的附属或敌方附属。",
            });
        }
    }
}
