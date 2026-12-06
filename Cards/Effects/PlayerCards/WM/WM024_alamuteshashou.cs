using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM024 阿剌穆特杀手（角色 / 吸血鬼·罪犯 / 费用 6 / 防御 2 / 王座会）。
    ///
    /// 卡文：**额外费用：敌方秘社上每有一个【暴露】标志，打出或付费现身阿剌穆特杀手的所需费用就减少2。
    ///        现身触发：袭击X，X等于敌方秘社上【暴露】标志的数量。若有声望角色因此效果死亡，抓一张牌。**
    ///
    /// 本批落地：① 额外费用减费；② 现身袭击 X（X＝敌方秘社【暴露】数）＋「若有声望角色因此死亡则抓牌」。
    ///
    /// 落地要点（三处都容易写错）：
    ///  · 「**每有一个**…就减少2」＝**乘算**：`AmountExpr = "乘算:2:计数:秘社标志:暴露:对手"`。
    ///    `ContinuousCostModSpec.Amount` 是**定值**，写不出"按数量缩放"；`AmountExpr` 才是实时求值口
    ///    （求值失败 ⇒ 不减免，fail-closed）。
    ///  · 阵营参数只认 `自己`/`对手`（`CountCouncilMark` 白名单），**不能写"敌方"**——写错直接求值失败、
    ///    表现为"这张卡完全不减费"，而且不报错。
    ///  · 「**打出或**付费现身」＝**两条付费通道共用这一条声明**：`CostScope = "打出,现身"`
    ///    （`ScopeMatchesChannel` 支持逗号组合）。拆成两条会各自累加，一回合减两次。
    ///    生效区用 `ZoneScope.HandOrArea`：手牌时服务"打出"、争夺区（暗藏）时服务"现身"，两者天然互斥。
    ///
    /// ② 的要点（2026-11-28 接入；2026-12-03 取值时点修正）：
    ///  · 「袭击**X**」是**动态袭击**：`KeywordEffects.StrikeExpr(计数:秘社标志:暴露:对手)`，
    ///    `DealDamage{"$X"}` 在结算时取 X。**X 在收集（现身触发入栈）时锁定**（`TriggerRegistry` 写进
    ///    `StackEffectInstance.EventAmount`）——现身触发是**一个完整效果**：先按触发那一刻的 X 打这一下，
    ///    再看这一下有没有打死声望角色。响应窗口里对手把【暴露】从 2 降到 0 不会让袭击"消失"，
    ///    反向加暴露也不会凭空多打（旧实现在结算期重算，两侧都错）。
    ///  · X=0（敌方秘社没有【暴露】）⇒ 收集期 `Blocked` ⇒ 整条不发动
    ///    （"袭击0"没有意义，与引擎既有「X=0 不算发动」同口径）。
    ///  · 「若有声望角色**因此效果**死亡，抓一张牌」**不是**第二个触发：卡文没有第二个「触发：」前缀，
    ///    且写的是"因此**效果**"⇒ 是本次袭击的**附加结果**。落地为同一效果的第二条动作
    ///    `Draw{1}` ＋ `RequirePredicate="本次袭击致死了声望角色"`（读引擎的袭击致死归因）。
    ///    写成独立 `OnCardDied` 触发会给玩家多一次排序选择权，与卡文不符。
    ///    归因绑定**本次袭击的来源**（`_currentStrikeSourceUid` ⇄ 死亡流程的 `lethalStrikeSourceUid`）：
    ///    同一归因窗口内别的来源造成的同步死亡不算数。
    /// </summary>
    public static class WM024_alamuteshashou_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM024_alamuteshashou", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 额外费用：敌方秘社每有一个【暴露】，打出/付费现身费用 -2
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM024_1_ExtraCostPerExposed",
                CardText = "额外费用：敌方秘社上每有一个【暴露】标志，打出或付费现身阿剌穆特杀手的所需费用就减少2。",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.HandOrArea,      // 手牌＝打出通道；争夺区（暗藏）＝付费现身通道
                ContinuousPrereq = "常驻",
                ContinuousEffect = "敌方秘社上每有一个【暴露】标志，本卡打出/付费现身费用 -2",
                ContinuousCostMod = new ContinuousCostModSpec
                {
                    AmountExpr = "乘算:2:计数:秘社标志:暴露:对手",
                    Filter = "阿剌穆特杀手",        // 只减本卡（旧语义：卡名包含）
                    CostScope = "打出,现身",         // 两条付费通道共用这一条
                    PerTurn = false,                 // 整回合持续，不限张数（不是"每回合首次"）
                    // 【R01·2026-11-30】卡文是"**阿剌穆特杀手的**所需费用就减少2"——本实例的自身费用修正。
                    // 不标这条的话，同方另有一张同名手牌副本 / 场上正面同名角色时，
                    // 第二段"扫其它来源"会把同名副本也当成来源，减费叠加成 -4×N（实测敌方 2 暴露变 -8）。
                    SelfOnly = true,
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "敌方秘社上没有【暴露】⇒ 计数 0 ⇒ 不减免；本方秘社的【暴露】不计入（卡文写的是“敌方秘社”）。"
                        + "定值 `Amount` 写不出“每一个 -2”，故走 `AmountExpr` 乘算。",
            });

            // ② 现身触发：袭击X（X＝敌方秘社【暴露】数），若有声望角色因此死亡则抓一张
            var strike = KeywordEffects.StrikeExpr("计数:秘社标志:暴露:对手");
            strike.EffectId = "WM024_2_UncoverStrikePerExposed";
            strike.CardText = "现身触发：袭击X，X等于敌方秘社上【暴露】标志的数量。若有声望角色因此效果死亡，抓一张牌。";
            strike.FaqNote = "X 在**收集（现身触发入栈）时**按敌方秘社的【暴露】数锁定，结算期不再重算"
                           + "——响应窗口里对手增减【暴露】都不改变这一下；X=0 时这次袭击不发动（连抓牌那半也不执行）。"
                           + "「因此效果死亡」只认**本次袭击**造成的死亡，别的来源先死一个声望角色不会触发抓牌。";
            strike.Actions.Add(new EffectAction
            {
                Verb = ActionVerb.Draw,
                Args = new Array<string> { "1" },
                // 卡文「若有…则抓一张牌」：条件在袭击结算后才判，故用动作级尾随条件，不另开触发/排序窗。
                RequirePredicate = "本次袭击致死了声望角色",
            });
            data.EffectDataList.Add(strike);
        }
    }
}
