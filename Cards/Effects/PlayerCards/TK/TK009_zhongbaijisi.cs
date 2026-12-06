using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.TK
{
    /// <summary>
    /// TK009 钟摆祭司 效果（**指示物角色** `CategoryFlag = 33`，`Cost = -1`；人类/法师/邪教徒；鸣钟教派）。
    /// 卡文：**触发：每当一个角色死亡时，在钟摆祭司上放置一个时间标志。
    ///        持续：在其上每有一个时间标志，钟摆祭司就获得一个额外的［黑星］。**
    ///
    /// 与 **JC045 钟摆祭司** 是同一段卡文，故**逐条照抄已收口的实现**（TK 制作单要求"参考收口后的 JC045，
    /// 不复制变化中的旧版本，不推翻已裁定的非强制／不含自身口径"）：
    ///  ① 死亡触发放标志：`OnCardDied` ＋ 谓词 `DiedAnyCharacter`（含敌方、**不含本卡自身**）
    ///     ＋ `ActionVerb.PlaceCounter{"时间标志","1","自身"}`，`Forced=false`（"每当…时"不是强制触发）。
    ///     `RequireSourceVersionUnchanged=true`＝本卡身份锁：换身份后旧条目不得加到新身份上。
    ///  ② 持续：`ScaleExpr="计数:卡上标志:时间标志:自身"` → 每标志 1 个［黑星］；
    ///     图标与**数值**两条通道都要写（`Icon` 供展示、`Attribute:势力` 供数值），否则势力值恒 0。
    /// </summary>
    public static class TK009_zhongbaijisi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("TK009_zhongbaijisi", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 每当一个角色死亡 → 在本卡上放一个时间标志
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "TK009_1_DeathPlaceTimeMarker",
                Timing = EffectTiming.OnCardDied,
                Condition = new EffectCondition { Predicate = "DiedAnyCharacter" },
                Target = new TargetSpec { NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceCounter,
                        Args = new Array<string> { "时间标志", "1", "自身" },
                        // 身份锁：本卡换身份（离场再进/翻面）后，旧条目不得把标志加到新身份上（JC045 同款）
                        RequireSourceVersionUnchanged = true,
                    },
                },
                Forced = false,   // 卡文只写"触发"（无"强制"）⇒ 可选（8.3.3 / JC045 已裁定）
                Duration = "瞬时",
                CardText = "触发：每当一个角色死亡时，在钟摆祭司上放置一个时间标志。",
                FaqNote = "每当一个角色死亡时（含敌方角色，**不含自身死亡**）在钟摆祭司上放一个时间标志。",
            });

            // ② 持续：其上每有一个时间标志 → 一个［黑星］
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "TK009_2_BlackStarPerTimeMarker",
                Timing = EffectTiming.Continuous,
                ContinuousPrereq = "其上每有一个时间标志获得一个黑星",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    ScaleExpr = "计数:卡上标志:时间标志:自身",
                },
                ContinuousEffect = "在其上每有一个时间标志，钟摆祭司就获得一个［黑星］",
                ContinuousGrants = new Array<EffectGrant>
                {
                    // 展示用图标 ＋ 数值两条通道（只写 Icon 会让 GetAttribute("势力") 恒为 0，JC045 实测过）
                    new EffectGrant { Kind = "Icon", Value = "黑星", Amount = 1 },
                    new EffectGrant { Kind = "Attribute", Value = "势力", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "黑星数量＝其上的时间标志数量；标志增加/移除时实时重算。",
            });
        }
    }
}
