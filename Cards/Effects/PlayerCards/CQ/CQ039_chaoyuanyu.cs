using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.CQ
{
    /// <summary>
    /// CQ039 超元域 效果（任务/地区，费用 3，2 分值；副名 虚拟社交平台；异界/互联网/媒体；防御 2）。
    /// 卡文：**2分值　持续：所有本地区的工程师获得［白眼］［黑星］。
    ///        持续：若超元域在本方计分区内，则视作你操控一个具有互联网/媒体子类别的附属。
    ///        FAQ：◆超元域在构筑时可以放入三张。◆超元域可以用来建立资产。**
    ///
    /// 两条持续：
    ///  ② 光环：`AuraRelation="双方"`（卡文只写"所有本地区的工程师"，不限阵营）
    ///     ＋ `AuraLocalZoneOnly`（本地区＝超元域作为地区卡所在的那个地区）
    ///     ＋ `AuraFilterSubCategory="工程师"` ⇒ 授予［白眼］［黑星］。
    ///
    ///  ③ 虚拟附属：**不是卡实例**（用户 2026-11-18 裁定：「CQ039 不在场，视作操控一个互联网/媒体附属
    ///     **只是**可以和 WM006 互动的效果，WM006 在场的时候持续效果会因为 CQ039 数值增加」）。
    ///     声明 `VirtualAttachmentSubCategories="互联网,媒体"` ＋ `VirtualAttachmentZone="计分区"`，
    ///     判定唯一收口 `Script.Manager.VirtualAttachments.IsActive`（现算，不登记持久授予）。
    ///
    /// 🔴 为什么 ③ 不能写成"生成一个附属指示物"或"复制一张附属卡"：
    /// 那样它会变成**在场实体**——可以被"消灭一个附属"打掉、会进势力/战力统计、会占地区位。
    /// 用户裁定它不在场 ⇒ 它只对 `计数:操控:…`（"你操控的某类对象数量"）贡献 1。
    ///
    /// 未做的两条：CQ039-1（`2分值`）与 CQ039-4（FAQ）是**卡面信息/构筑规则**，不是效果，台账记 ➖。
    /// </summary>
    public static class CQ039_chaoyuanyu_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("CQ039_chaoyuanyu", Build);

        private static void Build(PlayerCardData data)
        {
            // ② 光环：所有本地区的工程师获得［白眼］［黑星］
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ039_2_AuraEngineersLocal",
                Timing = EffectTiming.Continuous,
                ContinuousPrereq = "常驻",
                IsAura = true,
                AuraRelation = "双方",            // 卡文没有"本方"限定
                AuraLocalZoneOnly = true,
                AuraFilterSubCategory = "工程师",
                ContinuousEffect = "所有本地区的工程师获得［白眼］［黑星］",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Icon", Value = "白眼", Amount = 1 },
                    new EffectGrant { Kind = "Icon", Value = "黑星", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                CardText = "持续：所有本地区的工程师获得［白眼］［黑星］。",
                FaqNote = "「本地区」＝超元域**作为地区卡**所在的那个地区；只在它位于争夺区时生效。"
                        + "「所有」不限阵营（本方与对手的工程师都获得）。"
                        + "［白眼］［黑星］走 `IconCountRule`（印刷值＋授予账本），"
                        + "故「具有［白眼］/［黑星］图标」的判定与图标折算属性都会跟着变。",
            });

            // ③ 计分区 → 视作操控一个互联网/媒体附属（虚拟附属，不在场）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ039_3_VirtualAttachmentInScoreZone",
                Timing = EffectTiming.Continuous,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "若超元域在本方计分区内，则视作你操控一个具有互联网/媒体子类别的附属",
                VirtualAttachmentSubCategories = "互联网,媒体",
                VirtualAttachmentZone = "计分区",
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                CardText = "持续：若超元域在本方计分区内，则视作你操控一个具有互联网/媒体子类别的附属。",
                FaqNote = "**不在场**：没有卡实例、不占地区、不能被指定为目标、不能被消灭/移动/横置，"
                        + "也不计入任何「按区域的实体计数」。它只让 `计数:操控:…`（你操控的对象数量）+1，"
                        + "用途是与 WM006「X 等于你所操控的其他互联网、媒体、工程师数量之和」这类效果互动。"
                        + "同一张超元域**只算一个**虚拟附属（虽有互联网与媒体两个子类别）。",
            });
        }
    }
}
