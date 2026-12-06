using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM020 奥德修斯E型外骨骼（附属 / 装备·武器）。
    ///
    /// 卡文：
    ///   结附于目标人类角色
    ///   持续：受此结附的角色获得［黑刀］［黑刀］和+1防御力，并获得【隐秘】机动和【暴露】护卫2。
    ///
    /// 落地十问要点：
    ///  · 第 3 问（切句）：「结附于X」本身不是效果（写进 `data.TargetRules`）；后面是一句**持续授予**，
    ///    拆成 3 条 `EffectData` 的唯一理由是**两条关键词各有自己的秘社标志前提**——
    ///    前提是 EffectData 级字段（`PrereqSpec`），一条效果只能有一个前提。
    ///  · 第 6 问（前提）：【隐秘】机动 ＝ 本方秘社有【隐秘】标志时「机动」才成立；
    ///    【暴露】护卫2 ＝ 本方秘社有【暴露】标志时「护卫2」才成立。**各判各的**，互不牵连。
    ///  · 第 9 问（数值）：［黑刀］＝ 图标（存在性/展示）＋ `Attribute:战斗`（数值）**两条都要写**，
    ///    只写 `Icon` 会出现"图标有了但战力不加"（JC019 实测口径）。
    ///
    /// 本卡零新原语：`TargetRules` + `GrantToHost` + `ContinuousGrants`（关键字/图标/属性）＋ `PrereqSpec`。
    /// </summary>
    public static class WM020_aodexiusiExingwaiguge_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM020_aodexiusiExingwaiguge", Build);

        private static void Build(PlayerCardData data)
        {
            // 「结附于**目标人类角色**」⇒ 打出目标大类＋印刷子类别（不是 `Attach` 的参数）
            data.TargetRules = new Array<TargetRule>
            {
                new TargetRule
                {
                    Kind = TargetKind.Character,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.StaticSubCategory },
                    Param = "人类",
                },
            };

            // ① 受此结附的角色获得［黑刀］［黑刀］和 +1 防御力（无条件）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM020_1_HostIconsAndDefense",
                Timing = EffectTiming.Continuous,
                ContinuousPrereq = "常驻",
                GrantToHost = true,
                ContinuousEffect = "受此结附的角色获得［黑刀］［黑刀］和+1防御力",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Icon", Value = "黑刀", Amount = 2 },      // 图标存在性/展示
                    new EffectGrant { Kind = "Attribute", Value = "战斗", Amount = 2 }, // 数值（黑刀＝+1 战力）
                    new EffectGrant { Kind = "Attribute", Value = "防御", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "结附期间宿主获得 2 个［黑刀］（战力 +2）与 +1 防御力；离场或解附即收回。",
            });

            // ② 【隐秘】机动 —— 本方秘社有【隐秘】标志时，宿主才获得「机动」
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM020_2_HostManeuverIfSecret",
                Timing = EffectTiming.Continuous,
                ContinuousPrereq = "本方秘社有【隐秘】标志",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.CouncilMark,
                    Param = CouncilMarks.Secret,
                    Amount = 1,
                },
                GrantToHost = true,
                ContinuousEffect = "【隐秘】机动",
                ContinuousGrants = new Array<EffectGrant>
                {
                    // 运行期授予的"触发类关键词"参与触发收集（TriggerRegistry 的 K13 通道）⇒
                    // 宿主在对抗阶段开始时会拿到「移动到另一个地区」的窗口。
                    new EffectGrant { Kind = "Keyword", Value = "机动", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "本方秘社有【隐秘】标志时宿主获得机动；标志被移除的瞬间自动失去（无需重算，RegisterPersistent 已重判）。",
            });

            // ③ 【暴露】护卫2 —— 本方秘社有【暴露】标志时，宿主才获得「护卫2」
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM020_3_HostGuardIfExposed",
                Timing = EffectTiming.Continuous,
                ContinuousPrereq = "本方秘社有【暴露】标志",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.CouncilMark,
                    Param = CouncilMarks.Exposed,
                    Amount = 1,
                },
                GrantToHost = true,
                ContinuousEffect = "【暴露】护卫2",
                ContinuousGrants = new Array<EffectGrant>
                {
                    // 护卫走属性账本（与 `KeywordEffects.Guard()` 同构）：横置仍生效，且只约束伤害不约束创伤。
                    new EffectGrant { Kind = "Attribute", Value = "护卫", Amount = 2 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "本方秘社有【暴露】标志时宿主获得护卫2（对手分配战斗伤害时须先给它分满 2 点）。",
            });
        }
    }
}
