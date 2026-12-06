using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.CQ
{
    /// <summary>
    /// CQ001 导灵员裴恩熙 效果（角色，费用 2 ＋ 黄忠诚 1；人类/法师/工程师；心灵；帷幕守望）。
    /// 卡文：**持续：所有本方人工智能角色获得［黑眼］。持续：所有本方机械和魔像角色获得［黑刀］。
    ///        持续：若你操控人工智能角色，导灵员裴恩熙获得屏障。若你操控机械或魔像角色，导灵员裴恩熙获得机动。**
    ///
    /// 三段共四条效果：
    ///  ① 光环「人工智能」→ ［黑眼］（＝调查 +1）；
    ///  ② 光环「**机械,魔像**」→ ［黑刀］（＝战斗 +1）：
    ///     ⚠ 这是 **NP02-C** 的落地消费者——`AuraFilterSubCategory` 支持逗号并集。
    ///     拆成两条光环是**错的**：图标虽去重，但 `Attribute` 按值累加，既是机械又是魔像的角色会吃 +2 战斗。
    ///  ③a 前提「操控人工智能角色（任意地区）」→ 自身获得**屏障**；
    ///  ③b 前提「操控机械或魔像角色（任意地区）」→ 自身获得**机动**。
    ///     ⚠ 这是 **NP37-B** 的落地消费者——`PrereqKind.ControlsSubCategoryCharacter`（全局、含自身；
    ///     与本地区+排除自身的 `AreaHasOtherFriendlySubCategory` 是两回事）。两段是**独立条件**，不是二选一。
    /// </summary>
    public static class CQ001_daolingyuanpeienxi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("CQ001_daolingyuanpeienxi", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 所有本方人工智能角色获得［黑眼］（＝调查 +1）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ001_1_AuraBlackEyeToAndroids",
                Timing = EffectTiming.Continuous,
                ContinuousPrereq = "常驻",
                IsAura = true,
                AuraKeyByEffect = true,               // 同卡两条光环：登记键必须按效果区分（否则互相覆盖）
                AuraFilterSubCategory = "人工智能",
                ContinuousEffect = "所有本方人工智能角色获得［黑眼］",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Icon", Value = "黑眼", Amount = 1 },
                    new EffectGrant { Kind = "Attribute", Value = "调查", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                CardText = "持续：所有本方人工智能角色获得［黑眼］。",
                FaqNote = "不限地区（卡文没有「本地区」）；源卡自身不是人工智能，故不吃这一份。",
            });

            // ② 所有本方**机械和魔像**角色获得［黑刀］（＝战斗 +1；并集、每人只一份）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ001_2_AuraBlackBladeToConstructs",
                Timing = EffectTiming.Continuous,
                ContinuousPrereq = "常驻",
                IsAura = true,
                AuraKeyByEffect = true,               // 同上
                AuraFilterSubCategory = "机械,魔像",   // 【NP02-C】逗号＝并集
                ContinuousEffect = "所有本方机械和魔像角色获得［黑刀］",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Icon", Value = "黑刀", Amount = 1 },
                    new EffectGrant { Kind = "Attribute", Value = "战斗", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                CardText = "持续：所有本方机械和魔像角色获得［黑刀］。",
                FaqNote = "「机械和魔像」＝并集：机械角色、魔像角色都吃；同时具有两个子类别的角色**只吃一份**（+1 战斗）。",
            });

            // ③a 若你操控人工智能角色 → 自身获得屏障
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ001_3a_BarrierIfControlsAndroid",
                Timing = EffectTiming.Continuous,
                ContinuousPrereq = "若你操控人工智能角色",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.ControlsSubCategoryCharacter,
                    Param = "人工智能",
                    Amount = 1,
                },
                ContinuousEffect = "导灵员裴恩熙获得屏障",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "屏障", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                CardText = "持续：若你操控人工智能角色，导灵员裴恩熙获得屏障。",
                FaqNote = "「你操控」＝本方争夺区任意地区（不限本地区）；只看正面非暗藏角色。前提丧失即刻失去屏障。",
            });

            // ③b 若你操控机械或魔像角色 → 自身获得机动
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ001_3b_ManeuverIfControlsConstruct",
                Timing = EffectTiming.Continuous,
                ContinuousPrereq = "若你操控机械或魔像角色",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.ControlsSubCategoryCharacter,
                    Param = "机械,魔像",
                    Amount = 1,
                },
                ContinuousEffect = "导灵员裴恩熙获得机动",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "机动", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                CardText = "持续：若你操控机械或魔像角色，导灵员裴恩熙获得机动。",
                FaqNote = "与屏障那段是**两个独立条件**，可同时成立；「机动」由关键词合成 `ManeuverTrigger`。",
            });
        }
    }
}
