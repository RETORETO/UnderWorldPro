using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XQ
{
    /// <summary>
    /// XQ022 州议员贝伦·希恩斯 效果（角色，人类/政治家，国家机构，费用 3）。
    /// 卡文：**公开 持续：只要州议员贝伦·希恩斯未横置，双方玩家就不能打出事务牌。
    /// 快速行动2：横置或重置州议员贝伦·希恩斯。双方玩家都能够发动此能力。**
    ///
    /// 三段实现：
    ///  · 「公开」＝ `KeywordEffects.Public()`（既有词条，不新增原语）；
    ///  · 「持续：未横置 ⇒ 双方不能打出事务牌」＝ `Timing = Continuous`
    ///    ＋ `PrereqSpec{SelfUntapped}`（"只要未横置"由前提机制实时重判：横置即失效、重置即恢复）
    ///    ＋ `StaticEffects{BlockPlayCategory, Param="事务"}`（登记表类规则，消费点 `TurnManager.PlayCard`）；
    ///    ⚠ **必须 `Continuous` 不能写 `Static`**：`SetStaticRuleRegistrations` 只在 Continuous 分支被调用，
    ///    写 Static 只会 `AddStaticFlag`、登记表恒空 ⇒ 封锁静默失效（批J XQ001 踩过同一个坑）。
    ///  · 「快速行动2：横置或重置」＝ `CharacterActivated` ＋ `ActivateWindow="快速"` ＋ `Cost=2`
    ///    ＋ `Modes` 二选一（`Tap{"自身"}` / `Untap{"自身"}`）。
    ///
    /// 【XQ 批K·2026-11-04】「**双方玩家都能够发动此能力**」＝ `EffectData.ActivatableByBothSides`（本批新增）：
    /// 候选枚举改成逐效果判控制者；权威门禁的优先权/行动窗口/费用一律按**发动者**（当前优先权玩家）判，
    /// 且费用由**发动者**付（谁按下去谁掏钱）。
    /// ⚠ 卡文的"双方"只管这一条**快速行动**；上面那条持续封锁对双方**都**生效（与发动者无关）。
    /// </summary>
    public static class XQ022_zhouyiyuanbeilunxiensi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XQ022_zhouyiyuanbeilunxiensi", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 公开（词条）
            var publicKw = KeywordEffects.Public();
            publicKw.EffectId = "XQ022_A_Public";
            data.EffectDataList.Add(publicKw);

            // ② 持续：只要未横置，双方玩家不能打出事务牌
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ022_1_BlockSorceryWhileUntapped",
                Timing = EffectTiming.Continuous,          // ⚠ 登记表类规则必须 Continuous
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "只要州议员贝伦·希恩斯未横置",
                PrereqSpec = new ContinuousPrereqSpec { Kind = PrereqKind.SelfUntapped },
                ContinuousEffect = "双方玩家不能打出事务牌",
                StaticEffects = new Array<StaticEffect>
                {
                    new StaticEffect { Kind = StaticKind.BlockPlayCategory, Param = "事务" },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                CardText = "持续：只要州议员贝伦·希恩斯未横置，双方玩家就不能打出事务牌。",
                FaqNote = "横置期间封锁自动失效，重置（或对手把它重置）后自动恢复；" +
                          "封锁只针对**打出**事务牌，以效果放置进场不受影响。",
            });

            // ③ 快速行动2：横置或重置自身（双方都能发动）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ022_2_TapOrUntapSelfBothSides",
                Timing = EffectTiming.CharacterActivated,
                ActivateWindow = "快速",                   // 卡文"快速行动2"
                Cost = 2,                                 // 【2026-11-17 用户实报】卡面印的是『行动②』＝费用 2（旧值 1 错）
                ActivatableByBothSides = true,            // 卡文"双方玩家都能够发动此能力"
                Forced = false,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Modes = new Array<EffectMode>
                {
                    new EffectMode
                    {
                        Label = "横置州议员贝伦·希恩斯",
                        Actions = new Array<EffectAction>
                        {
                            // 【S06·2026-11-14·Q08】两个模式都作用于**本卡**：变版后不得操作新身份。
                            new EffectAction { Verb = ActionVerb.Tap, Args = new Array<string> { "自身" }, RequireSourceVersionUnchanged = true },
                        },
                    },
                    new EffectMode
                    {
                        Label = "重置州议员贝伦·希恩斯",
                        Actions = new Array<EffectAction>
                        {
                            new EffectAction { Verb = ActionVerb.Untap, Args = new Array<string> { "自身" }, RequireSourceVersionUnchanged = true },
                        },
                    },
                },
                Duration = "瞬时",
                CardText = "快速行动2：横置或重置州议员贝伦·希恩斯。双方玩家都能够发动此能力。",
                FaqNote = "双方玩家都能发动：谁发动就由谁支付 2，效果固定作用在这张卡自己身上。",
            });
        }
    }
}
