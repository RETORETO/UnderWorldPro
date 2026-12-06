using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.AreaCards
{
    /// <summary>
    /// DQ016 洛杉矶 —— 地区卡"持续"效果（批次3·2026-11-02）。
    ///
    /// 卡文：
    ///  · 持续：该地区在对抗阶段时额外进行一次势力对抗。
    ///  · 持续：该地区上所有角色的声望能力额外触发一次。
    ///
    /// 实现（用户口径："DQ016 额外势力对抗的效果参考 JC067，注意和 JC067 同时存在的时候会有 **3 个**势力对抗"）：
    ///  · `StaticKind.ExtraAreaPowerContest`：与 JC067 同一枚静止标记，但**地区卡实例不在任何 Zone 里**，
    ///    登记机制对它不生效 ⇒ `EffectEngine.AreaExtraPowerContestCount` 会**实时读地区实例模板**；
    ///    追加次数＝**来源数**（JC067 角色 1 + 本卡 1 ⇒ 该地区共 3 次势力对抗）。
    ///  · `StaticKind.AreaRenownDouble`：该地区的声望触发**复制成两条**（`TriggerRegistry` 收集后追加），
    ///    且本次广播的声望标记上限放宽到 2（`EffectEngine.GetPlacementDedupCap`）
    ///    —— 对应用户口径"声望单地区只能添加一个标记的规定，在这个地区内改成可以添加两个标记"。
    /// </summary>
    public static class DQ016_luoshanji_Effects
    {
        public static void RegisterAll()
            => AreaEffectFactory.Register("DQ016_luoshanji", Build);

        private static void Build(AreaCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "DQ016_A_ContinuousExtraPowerAndRenown",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "本地区额外进行一次势力对抗；本地区所有角色的声望能力额外触发一次",
                StaticEffects = new Array<StaticEffect>
                {
                    new StaticEffect { Kind = StaticKind.ExtraAreaPowerContest },
                    new StaticEffect { Kind = StaticKind.AreaRenownDouble },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "本地区势力步骤：正常 1 次 + 本卡 1 次（若还有 JC067 约翰·F·纳特里在场再 +1 ⇒ 共 3 次）；"
                        + "每次势力对抗结束后的声望触发会在本地区触发两次（两条声望效果各入堆叠），"
                        + "且本次广播最多可放 2 枚势力标志。",
            });
        }
    }
}
