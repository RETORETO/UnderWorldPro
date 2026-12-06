using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.CQ
{
    /// <summary>
    /// CQ022 费卢蒙德抄本 效果（**附属**，费用 2 ＋ 红忠诚 1；副名 超几何学范式；书籍）。
    /// 卡文：**选择一项：
    ///        ·借阅：结附于目标本方角色。
    ///          触发：每当受此结附的角色成为事务牌的目标时，你抓一张牌。
    ///        ·收藏：结附于本方秘社。
    ///          持续：在隐秘对抗时你所展示的【白】牌获得+1。**
    ///
    /// 效果接线：
    ///  ① 两种结附形态＝`TargetRules`（角色／本方秘社）＋ `PlayChoice=true`：
    ///     打出时先选"借阅／收藏"，再选该项的结附目标 —— 与 **JC082 索亚之书**完全同型
    ///     （连"借阅/收藏"的语义都对得上），逐字复用 `MultiTargetSlots.PlayChoiceEffect`。
    ///  ② 已落地（2026-11-28·NP65）：`EffectTiming.OnBecomeTarget` ＋ `EventCardIsAttachHost`
    ///     （事件主体＝结附宿主）＋ `EventSubjectFilter="类别:角色"` ＋ `EventCardFilter="类别:事务"`
    ///     （事件卡＝指定它的那张牌）。卡文只说"事务牌"，**不限敌我**，故不写 `EventCardRelation`。
    ///     与 CQ007-2 同批接入同一时机（当初合并为 NP65 的同一个缺口）。
    ///
    /// ③ `SecretDuelShownBonus=1` ＋ `SecretDuelShownBonusFilter="派系:白"`
    ///     （"【白】牌"＝颜色白，走 `DeckSearchFilter` 语法）；
    ///     前提 `PrereqKind.HostKind="秘社"` —— 只有"收藏"形态才给这个加成。
    /// </summary>
    public static class CQ022_feilumengdechaoben_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("CQ022_feilumengdechaoben", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 选择一项：借阅（结附本方角色）／收藏（结附本方秘社）
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Character, TargetRestriction.Friendly),   // ·借阅
                TargetRule.Make(TargetKind.Council, TargetRestriction.Friendly),     // ·收藏
            };
            data.PlayChoice = true;   // 打出时先选一项，再选该项的结附目标（JC082 同款）

            // ② 借阅形态：受此结附的角色成为事务牌的目标 ⇒ 抓一张
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ022_2_DrawWhenHostBecomesSorceryTarget",
                CardText = "·借阅：触发：每当受此结附的角色成为事务牌的目标时，你抓一张牌。",
                Timing = EffectTiming.OnBecomeTarget,
                Scope = ZoneScope.AttachTarget,      // 附属本身在附属区
                EventCardIsAttachHost = true,        // 事件主体（被指定的角色）必须是本卡的结附宿主
                EventSubjectFilter = "类别:角色",  // 仅借阅宿主，收藏的秘社即使成为事务目标也不触发
                EventCardFilter = "类别:事务",        // 卡文只说“事务牌”，不限敌我 ⇒ 不写 EventCardRelation
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "1", "自己" } },
                },
                Forced = false,                      // 卡文「触发：」无「强制」⇒ 可选
                Duration = "瞬时",
                FaqNote = "只有受本抄本结附的角色成为事务牌目标时，本抄本的操控者抓一张。收藏形态不触发。",
            });

            // ③ 收藏形态：隐秘对抗中你所展示的【白】牌 +1
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ022_3_ShownWhiteBonusIfCouncil",
                CardText = "·收藏：结附于本方秘社。持续：在隐秘对抗时你所展示的【白】牌获得+1。",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AttachTarget,
                ContinuousPrereq = "结附于秘社",
                PrereqSpec = new ContinuousPrereqSpec { Kind = PrereqKind.HostKind, Param = "秘社" },
                ContinuousEffect = "隐秘对抗中所展示的【白】牌 +1",
                SecretDuelShownBonus = 1,
                SecretDuelShownBonusFilter = "派系:白",
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "只有**收藏**形态（结附于本方秘社）才给这个加成；借阅形态（结附于角色）不给。"
                        + "加成只作用于**你所展示的【白】牌**，对手展示的白牌不受影响。",
            });
        }
    }
}
