using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.CQ
{
    /// <summary>
    /// CQ011 暴乱煽动者 效果（角色，费用 2 ＋ 红忠诚 1；人类/邪教徒；鸣钟教派）。
    /// 卡文：**进场触发：在本地区生成一个邪教徒角色指示物。**
    ///
    /// 一条：
    ///  · `GenerateToken` 指定指示物模板 `TK008_xiejiaotu`（邪教徒，`CategoryFlag=33`＝指示物角色），
    ///    落点 `Args[2]="本地区"` ⇒ 取来源卡当前地区（**不是**玩家自选地区，故不声明 `NeedsAreaTarget`）；
    ///  · 卡文只写「进场触发」、没有「强制触发」⇒ 按 8.3.3 一律**可选**（`Forced=false`，与 CQ016② 同口径）；
    ///  · 生成走 `CardManager.CreateCardInstance` + `ZoneManager.MoveToArea`（唯一进场出口）
    ///    ⇒ 该指示物自己的进场触发照常广播。
    /// </summary>
    public static class CQ011_baoluanshandongzhe_Effects
    {
        /// <summary>邪教徒角色指示物的模板 UID（`Cards/Data/PlayerCards/TK/TK008_xiejiaotu.tres`）。</summary>
        public const string CultistTokenUid = "TK008_xiejiaotu";

        public static void Register()
            => CardEffectFactory.Register("CQ011_baoluanshandongzhe", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ011_1_GenerateCultistLocal",
                CardText = "进场触发：在本地区生成一个邪教徒角色指示物。",
                Timing = EffectTiming.EnterTrigger,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.GenerateToken,
                        // [模板 UID] ; [数量] ; [落点＝本地区（来源所在地区）]
                        Args = new Array<string> { CultistTokenUid, "1", "本地区" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "「本地区」＝暴乱煽动者进场所在地区；指示物按正常进场处理（会触发它自己的进场触发）。" +
                          "卡文无「强制触发」⇒ 可选（8.3.3）。",
            });
        }
    }
}
