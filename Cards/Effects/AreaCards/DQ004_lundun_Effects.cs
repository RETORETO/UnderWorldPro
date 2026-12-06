using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.AreaCards
{
    /// <summary>
    /// DQ004 伦敦 —— 地区卡"赢取触发"效果。
    ///
    /// 卡文：赢取触发：将所有角色翻面为暗藏者。然后若有玩家在同一地区操控多个暗藏者，则将这些暗藏者洗混。
    ///
    /// 实现：
    ///  · 一条效果两个动作，声明 `MassSequential = true`（**动作按声明顺序执行**）：
    ///    ①`Latent` + `MassInArea=true` ⇒ 对集合里**每一张**角色各翻面一次（含已是暗藏者＝无操作）；
    ///    ②`ShuffleCovert`（不带 `MassInArea`）⇒ **只执行一次**，把各地区的暗藏者分组洗混。
    ///    若不开 `MassSequential`，整条动作序列会对集合每张卡各跑一遍 ⇒ 洗混会被执行 N 次（错）。
    ///  · 集合 = **全部争夺区**的所有角色（`AllAreas=true` + `IncludeCovert=true`），不需要玩家选目标。
    ///  · "洗混"＝随机重排同地区同玩家的暗藏者相对次序（`ZoneManager.ShuffleCovertInArea`）：
    ///    归属/数量/状态不变，效果是拥有者再也无法凭位置认出哪张是哪张。
    /// </summary>
    public static class DQ004_lundun_Effects
    {
        public static void RegisterAll()
            => AreaEffectFactory.Register("DQ004_lundun", Build);

        private static void Build(AreaCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "DQ004_A_WinTriggerLatentAllAndShuffle",
                Timing = EffectTiming.AreaWinTrigger,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    IncludeCovert = true,            // "所有角色"含已是暗藏者（对它们翻面＝无操作）
                    MassMode = MassMode.AllInArea,
                    AllAreas = true,                 // 全场，不限于某个地区
                    MassSequential = true,           // 动作按顺序执行：翻面逐张，洗混只一次
                    NeedsSelection = false,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Latent,
                        MassInArea = true,           // 对集合中每张卡各执行一次
                    },
                    new EffectAction
                    {
                        Verb = ActionVerb.ShuffleCovert,
                        Args = new Array<string> { "所有地区" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "赢取伦敦：全场角色翻面为暗藏者；随后同一地区内同一玩家的多个暗藏者洗混（打乱其身份次序）。",
            });
        }
    }
}
