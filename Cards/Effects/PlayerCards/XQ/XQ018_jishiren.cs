using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XQ
{
    /// <summary>
    /// XQ018 计时人 效果（角色，人类/法师/邪教徒，费用 2）。
    /// 卡文：**现身触发：在目标角色或附属上放置或移除一个时间标志。**
    ///
    /// 实现（**零新原语**，全用现成的"卡上标志"＋"二选一"两条链）：
    ///  · 「现身触发」＝ `EffectTiming.UncoverTrigger`（暗藏→正面；与 `EnterTrigger` 互不重叠）；
    ///  · 「放置**或**移除」＝ `EffectData.Modes` 两个模式（K16 触发版，JC110 闲人的绿地同款：
    ///    触发型效果一样能在入堆叠时选模式），**不写 `Target` 在 `EffectData` 上、只写在各模式里**；
    ///  · 「目标角色**或附属**」＝ 模式内 `Kind = Character` ＋ `KindAlt = Attachment`（OR 语义）；
    ///  · 「一个时间标志」＝ `PlaceCounter{"时间标志","1","目标"}` / `RemoveCounter{"时间标志","1","目标"}`。
    ///    ⚠ 标志名是**时间标志**（卡上 `Counters`），**不是** `PlaceToken` 的地区势力标志——两者不是一份数据。
    ///  · `CanTargetSelf = true`：卡文没写"其他/另一个" ⇒ 按判据㉕ 默认允许取自身（计时人自己也是角色）。
    ///  · 移除模式**不筛"目标必须已有时间标志"**：卡文没这个限定（用户口径"卡文没写就不筛"）；
    ///    真选到没有标志的目标时，移除自然什么也移不动（`RemoveCounter` 记 0 个）。
    /// </summary>
    public static class XQ018_jishiren_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XQ018_jishiren", Build);

        private static EffectAction PlaceTimeMarker()
            => new EffectAction
            {
                Verb = ActionVerb.PlaceCounter,
                Args = new Array<string> { "时间标志", "1", "目标" },
            };

        private static EffectAction RemoveTimeMarker()
            => new EffectAction
            {
                Verb = ActionVerb.RemoveCounter,
                Args = new Array<string> { "时间标志", "1", "目标" },
            };

        private static TargetSpec CharacterOrAttachment()
            => new TargetSpec
            {
                Kind = TargetKind.Character,
                KindAlt = TargetKind.Attachment,
                NeedsSelection = true,
                CanTargetSelf = true,      // 判据㉕：卡文没写"其他"
            };

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ018_1_OnRevealPlaceOrRemoveTimeMarker",
                Timing = EffectTiming.UncoverTrigger,
                Forced = false,
                // 二选一：模式内的目标/动作各自独立，卡级不声明目标
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Modes = new Array<EffectMode>
                {
                    new EffectMode
                    {
                        Label = "放置一个时间标志",
                        Target = CharacterOrAttachment(),
                        Actions = new Array<EffectAction> { PlaceTimeMarker() },
                    },
                    new EffectMode
                    {
                        Label = "移除一个时间标志",
                        Target = CharacterOrAttachment(),
                        Actions = new Array<EffectAction> { RemoveTimeMarker() },
                    },
                },
                Duration = "瞬时",
                FaqNote = "现身（翻回正面）时二选一：放一个时间标志，或移除一个时间标志；目标是角色或附属" +
                          "（可以是计时人自己）。移除模式下没有标志的目标也能选，只是移不动。",
            });
        }
    }
}
