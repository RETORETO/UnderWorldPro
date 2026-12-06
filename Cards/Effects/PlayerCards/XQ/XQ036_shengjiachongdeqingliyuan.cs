using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XQ
{
    /// <summary>
    /// XQ036 圣甲虫的清理员 效果（角色，人类/雇员，方碑序列，费用 1）。
    /// 卡文：**进场触发：将每位玩家牌库顶的四张牌置于该玩家的墓地。**
    ///
    /// 实现：
    ///  · 时机 ＝ `EnterTrigger`（进场触发，触点已接；只有本卡自己进场才收集，属引擎既有自身语义）。
    ///  · 动作 ＝ `MillTopToGraveyard{"4","每位玩家"}`——本批给该动词补了 `Args[1]`＝**谁**
    ///    （缺省 `"自己"`，其余取值同 `Draw`/`Discard`/`Search`，统一走 `ResolvePlayerSide`）。
    ///    `每位玩家` ≡ `双方`（本作恒为两人，先用家优先），**各自磨自己的牌库**。
    ///  · "置于该玩家的墓地"＝磨牌（不是"消灭"）⇒ **不触发死亡时机**，也不触发任何"角色死亡"类效果。
    ///  · `Forced = false`：卡文只写"进场触发："、没有"强制/必须"
    ///    ⇒ 可放弃（《卡文落地十问》§三-3；2026-11-09 XQ/LC 卡文核查修正）。
    /// </summary>
    public static class XQ036_shengjiachongdeqingliyuan_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XQ036_shengjiachongdeqingliyuan", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ036_1_MillFourEachOnEnter",
                Timing = EffectTiming.EnterTrigger,
                Forced = false,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.MillTopToGraveyard,
                        Args = new Array<string> { "4", "每位玩家" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "进场时双方各把牌库顶四张牌置入自己的墓地（这是置入墓地、不是消灭，不触发死亡时机）。",
            });
        }
    }
}
