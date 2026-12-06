using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.CQ
{
    /// <summary>
    /// CQ035 多功能人型作战平台 效果（角色，费用 4 ＋ 无忠诚；机械/载具）。
    /// 卡文：**公开　非资产　进场触发：选择一项，多功能人型作战平台获得所选择的能力图标和效果：
    ///        ·战斗模式：［黑刀］［黑刀］，创伤2。
    ///        ·战斗模式：［黑眼］［黑星］，撤回。
    ///        ·战斗模式：［黑刀］［黑星］，+1防御力，护卫3。
    ///        ·战斗模式：［白眼］［白刀］［白星］，机动。**
    ///
    /// 四条：
    ///  ① 公开（手牌期词条，复用 `KeywordEffects.Public()`）；
    ///  ② 非资产（复用 `KeywordEffects.NonAsset()`）；
    ///  ③④ 进场触发的**四选一**（本文件的唯一实质内容）。
    ///
    /// 四选一的落地形态与理由：
    ///  · 用 `Modes`（「选择一项」的既有通道）。触发路径的模式窗由 `TurnManager.EnsureTriggerModeThenPush`
    ///    在**入堆叠前**选定并写 `StackEntry.ModeIndex`，先例 JC110（`OnSealed`）、JC063、DQ008；
    ///    结算按 `ActionsFor(modeIndex)` 执行，故四个分支互斥、不会串味。
    ///  · 每个分支用 `Gain` 动作，**不用** `TransformForm`：形态转换是为了"改类别/改名/失活印刷效果"
    ///    （JC027/JC028 那种），本卡只加图标与属性，用形态属于拿重锤敲钉子；
    ///    且 `FormChange` 是 `EffectData` 级字段（一个 EffectData 只能带一份），四个分支要各带一份
    ///    就得给 `EffectMode` 新增 `FormChange` 字段——本卡不需要动共享层。
    ///  · `Gain` 的 Args 写作 [名, 数量, "自身"]：
    ///    图标名（黑刀/黑眼/黑星/白眼/白刀/白星）走"图标存在性 ＋ 属性数值"双通道（`IconToAttribute`），
    ///    「创伤」「护卫」「防御」各有专名分支，「机动」「撤回」落 default 走关键字授予。
    ///  · `Forced = false`：卡文起头是「**进场触发**」而非「进场强制触发」（规则书 §8.3.3 起头四字判据）。
    ///    触发本身可选，但**一旦触发必须选一项**（模式窗没有"不选"项）；拒绝触发＝这张牌留在白板状态，
    ///    由玩家自己承担——不替玩家代选。
    /// </summary>
    public static class CQ035_duogongnengrenxingzuozhanpingtai_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("CQ035_duogongnengrenxingzuozhanpingtai", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 公开
            var pub = KeywordEffects.Public();
            pub.EffectId = "CQ035_1_Public";
            pub.CardText = "公开";
            data.EffectDataList.Add(pub);

            // ② 非资产
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "CQ035_2_NonAsset";
            nonAsset.CardText = "非资产";
            data.EffectDataList.Add(nonAsset);

            // ③ 进场触发：四选一
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ035_3_ChooseBattleMode",
                CardText = "进场触发：选择一项，多功能人型作战平台获得所选择的能力图标和效果。",
                Timing = EffectTiming.EnterTrigger,
                Forced = false,                       // 「进场触发」非「进场强制触发」（§8.3.3）
                Condition = new EffectCondition { Predicate = "Always" },
                // 以 Modes 为准：整条效果无独立目标（选的是"哪一项"，不是"对谁"）
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",                     // 获得的图标与效果**永久**留在本卡上，不是回合结束还原
                Modes = new Array<EffectMode>
                {
                    new EffectMode
                    {
                        Label = "战斗模式（黑刀黑刀·创伤2）",
                        CardText = "·战斗模式：［黑刀］［黑刀］，创伤2。",
                        Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                        Actions = new Array<EffectAction>
                        {
                            // 黑刀×2 ⇒ Icon:黑刀 ×2 ＋ Attribute:战斗 ×2（双通道）
                            new EffectAction { Verb = ActionVerb.Gain, Args = new Array<string> { "黑刀", "2", "自身" } },
                            // 创伤2 ⇒ case "创伤" 的属性账
                            new EffectAction { Verb = ActionVerb.Gain, Args = new Array<string> { "创伤", "2", "自身" } },
                        },
                    },
                    new EffectMode
                    {
                        Label = "战斗模式（黑眼黑星·撤回）",
                        CardText = "·战斗模式：［黑眼］［黑星］，撤回。",
                        Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                        Actions = new Array<EffectAction>
                        {
                            new EffectAction { Verb = ActionVerb.Gain, Args = new Array<string> { "黑眼", "1", "自身" } },
                            new EffectAction { Verb = ActionVerb.Gain, Args = new Array<string> { "黑星", "1", "自身" } },
                            // 撤回不是图标也不是数值属性 ⇒ 落 `ApplyGain` 的 default 分支走关键字授予
                            new EffectAction { Verb = ActionVerb.Gain, Args = new Array<string> { "撤回", "1", "自身" } },
                        },
                    },
                    new EffectMode
                    {
                        Label = "战斗模式（黑刀黑星·+1防御·护卫3）",
                        CardText = "·战斗模式：［黑刀］［黑星］，+1防御力，护卫3。",
                        Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                        Actions = new Array<EffectAction>
                        {
                            new EffectAction { Verb = ActionVerb.Gain, Args = new Array<string> { "黑刀", "1", "自身" } },
                            new EffectAction { Verb = ActionVerb.Gain, Args = new Array<string> { "黑星", "1", "自身" } },
                            new EffectAction { Verb = ActionVerb.Gain, Args = new Array<string> { "防御", "1", "自身" } },
                            new EffectAction { Verb = ActionVerb.Gain, Args = new Array<string> { "护卫", "3", "自身" } },
                        },
                    },
                    new EffectMode
                    {
                        Label = "战斗模式（白眼白刀白星·机动）",
                        CardText = "·战斗模式：［白眼］［白刀］［白星］，机动。",
                        Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                        Actions = new Array<EffectAction>
                        {
                            new EffectAction { Verb = ActionVerb.Gain, Args = new Array<string> { "白眼", "1", "自身" } },
                            new EffectAction { Verb = ActionVerb.Gain, Args = new Array<string> { "白刀", "1", "自身" } },
                            new EffectAction { Verb = ActionVerb.Gain, Args = new Array<string> { "白星", "1", "自身" } },
                            new EffectAction { Verb = ActionVerb.Gain, Args = new Array<string> { "机动", "1", "自身" } },
                        },
                    },
                },
                FaqNote = "四个分支**互斥**（入堆叠前选定、不可更改）：不会出现两种战斗模式叠加。"
                        + "所选分支的图标与效果是**常驻**的（`Duration=\"常驻\"`，不是回合结束还原）。"
                        + "「［黑刀］［黑刀］」＝两个黑刀（战斗 ＋2），不是「一个黑刀给两倍」。"
                        + "护卫3 按 `GuardAllocationRule`：对手分配战斗伤害须先给本卡分满 3 点，横置也生效、创伤可穿越。",
            });
        }
    }
}
