using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM043 精准打击（事务卡 / 策略 / 国家机构 / 费用 1 / 绿1 / 隐秘＋2）。
    ///
    /// 卡文：
    ///   隐秘：+2
    ///   在本次隐秘对抗后，若本方秘社为哨兵，你可以在目标角色或暗藏者上放置一个锁定标志。
    ///   快速行动：选择一项：·在目标角色或暗藏者上放置一个锁定标志。
    ///                  ·消灭其上有锁定标志的目标角色或暗藏者。
    ///
    /// 落地十问要点：
    ///  · 第 1 问（主体）＝事务卡（`CategoryFlag = 2`）⇒ 两条都不写 `Scope`。
    ///  · 第 2 问（关键词）：「隐秘：+2」是**卡数据**（`SecretValue = 2`），不是效果条目。
    ///  · 第 3 问（时机）：
    ///    ① 「在**本次**隐秘对抗后」＝`OnSecretDuelEnded`（门禁由引擎内建：收集侧只扫本次两张展示牌，
    ///      并豁免生效区判定；卡侧不写"是否参与"，也不能用"赢了"类谓词——该时机**含平手**）；
    ///    ② 「快速行动：」＝`OnSorceryCast` ＋ `PlayTiming.Response`（堆叠开放时可插队打出）。
    ///  · 第 4 问（目标）：两条都是「角色**或**暗藏者」＝`Kind = Character` ＋ `KindAlt = Covert`
    ///    （暗藏者在 `MapInstanceToTargetKind` 映射为 `Covert`，只写 `Character` 会把它整批挡在候选外）。
    ///  · 第 6 问（强制/可选）：① 卡文写「你可以」⇒ `Forced = false`；
    ///    ② 模式**打出前**选定，入堆叠后不可更改（`EffectMode` 口径，与 JC063/JZ045 同款）。
    ///  · 第 7 问（原子性）：② 的两个模式各自是"一条效果、一个动作"，互斥执行。
    ///  · 第 8 问（取值时点）：
    ///    「本方秘社为哨兵」＝谓词 `秘社是`（`Param` 是秘社**卡名**，哨兵＝`MSJC014`；
    ///      ⚠ 不要用 `秘社组织`／`秘社为`，那两个比对**组织名**）；
    ///    「其上有锁定标志」＝候选筛选 `TargetRestriction.HasCounter` ＋ `Param = "锁定标志"`
    ///      ——`HasCounter` **不做别名**，标志名字面必须与放置端完全一致，否则候选恒空。
    /// </summary>
    public static class WM043_jingzhundaji_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM043_jingzhundaji", Build);

        /// <summary>「目标角色或暗藏者」的目标声明（三条共用）。</summary>
        private static TargetSpec CharacterOrCovert(bool needsLockMarker = false)
        {
            var spec = new TargetSpec
            {
                Kind = TargetKind.Character,
                KindAlt = TargetKind.Covert,          // 「角色**或**暗藏者」
                NeedsSelection = true,
            };
            if (needsLockMarker)
            {
                spec.Restrictions = new Array<TargetRestriction> { TargetRestriction.HasCounter };
                spec.Param = "锁定标志";               // 「其上有锁定标志」
            }
            return spec;
        }

        private static Array<EffectAction> PlaceLockMarker() => new Array<EffectAction>
        {
            new EffectAction
            {
                Verb = ActionVerb.PlaceCounter,
                Args = new Array<string> { "锁定标志", "1", "目标" },
            },
        };

        private static void Build(PlayerCardData data)
        {
            // ① 在本次隐秘对抗后，若本方秘社为哨兵，你可以在目标角色或暗藏者上放置一个锁定标志
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM043_2_LockMarkerIfSentinel",
                CardText = "在本次隐秘对抗后，若本方秘社为哨兵，你可以在目标角色或暗藏者上放置一个锁定标志。",
                Timing = EffectTiming.OnSecretDuelEnded,
                Forced = false,                          // 卡文"你可以"
                Condition = new EffectCondition
                {
                    Predicate = "秘社是",                 // 秘社**卡名**（不是组织名）
                    Param = "哨兵",
                },
                Target = CharacterOrCovert(),
                Actions = PlaceLockMarker(),
                Duration = "瞬时",
                FaqNote = "只有本卡作为展示牌参与了本次隐秘对抗才触发；本方秘社不是「哨兵」时整条不触发。",
            });

            // ② 快速行动：选择一项（放置锁定标志／消灭带锁定标志的角色或暗藏者）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM043_3_ChooseOne",
                CardText = "快速行动：选择一项：·在目标角色或暗藏者上放置一个锁定标志。"
                         + "·消灭其上有锁定标志的目标角色或暗藏者。",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.Response,        // 卡文"快速行动"
                Condition = new EffectCondition { Predicate = "Always" },
                // 缺省（modeIndex = -1）走第一项：与 `Modes[0]` 逐字相同
                Target = CharacterOrCovert(),
                Actions = PlaceLockMarker(),
                Modes = new Array<EffectMode>
                {
                    new EffectMode
                    {
                        Label = "放置一个锁定标志",
                        CardText = "在目标角色或暗藏者上放置一个锁定标志。",
                        Target = CharacterOrCovert(),
                        Actions = PlaceLockMarker(),
                    },
                    new EffectMode
                    {
                        Label = "消灭其上带锁定标志的角色或暗藏者",
                        CardText = "消灭其上有锁定标志的目标角色或暗藏者。",
                        Target = CharacterOrCovert(needsLockMarker: true),
                        Actions = new Array<EffectAction>
                        {
                            new EffectAction { Verb = ActionVerb.Destroy },
                        },
                    },
                },
                Duration = "瞬时",
                FaqNote = "打出时先选模式（入堆叠后不可更改）；模式②只能选其上已经有锁定标志的角色/暗藏者，"
                        + "场上没有这样的卡时该模式无合法目标。",
            });
        }
    }
}
