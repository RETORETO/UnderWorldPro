using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XQ
{
    /// <summary>
    /// XQ008 银弹爆头 效果（事务卡，子类别 战术，费用 3，绿，组织 猎魔人）。
    /// 卡文：**只能在行动阶段打出　快速行动：消灭目标非人类角色。若因此效果消灭的角色是吸血鬼，
    /// 则你可以在其所在地区上放置一个本方势力标志。**
    ///
    /// 实现要点：
    ///  · **"只能在行动阶段打出"**＝`data.LimitToActionPhaseOnly = true`（打出侧 B 档：限行动阶段、
    ///    不需堆叠空；与 JC021/JC091/JC102/JC118 同款）。⚠ **不要**改用 `PlayTiming.Response`：
    ///    那会让 `CanPlayAsResponse()` 命中 C 档（任意时机可打），与"只能在行动阶段"直接矛盾。
    ///  · **"快速行动"** 在本卡里由 B 档承载（不占行动步骤、可在行动阶段内任意优先权点打出），
    ///    不再另设 `PlayTiming` —— 见上一条。
    ///  · 目标＝**非人类角色**：`TargetKind.Character` + `NotCurrentSubCategory("人类")`。
    ///    读**实例当前**子类别（不是印刷模板）：被 JC036 初拥改写成吸血鬼的角色对"非人类"类效果**合法**，
    ///    这是项目 2026-09 定过的口径（见 `TargetRestriction.NotCurrentSubCategory` 注释）。
    ///  · 卡文没写"本地区/本方/敌方" ⇒ 不筛地区与阵营（用户口径 2026-10-29），故 `AllAreas = true`。
    ///  · 第二条是**动作序列内的条件可选动作**，不是独立效果条（效果条之间默认无关联，见 MEMORY.md）：
    ///    ① `RequirePredicate = "LastActionCardSubCategory"` / `RequireParam = "吸血鬼"` —— 读**上一条动作**
    ///       （消灭）产出卡的**死亡瞬间子类别快照**，并校验上一条动作确实是 `Destroy`（防残留串值）；
    ///    ② `Optional = true` —— 卡文"**你可以**"只作用于"放标志"这一步，消灭本身是强制的；
    ///    ③ `Args[3] = "上一条动作卡所在地区"` —— 卡文「在**其**所在地区」（＝被消灭角色死亡时所在的争夺区），
    ///       不是来源地区（事务卡没有地区）。地区由 `CardInstance.LastDeathAreaUid` 快照提供。
    /// </summary>
    public static class XQ008_yindanbaotou_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XQ008_yindanbaotou", Build);

        private static void Build(PlayerCardData data)
        {
            // 「只能在行动阶段打出」——**卡级**门禁（打出侧 B 档），不是效果声明
            //（`EffectData.OnlyPhases` 管的是"效果在哪个阶段生效"，与"何时能打出"不是一回事）。
            data.LimitToActionPhaseOnly = true;

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ008_1_DestroyNonHumanThenMaybeMarker",
                Timing = EffectTiming.OnSorceryCast,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = true,
                    AllAreas = true,                     // 卡文未限定本地区
                    Restrictions = new Array<TargetRestriction>
                    {
                        TargetRestriction.NotCurrentSubCategory,   // 「非人类」（读当前子类别）
                    },
                    Param = "人类",
                },
                Actions = new Array<EffectAction>
                {
                    // ① 消灭目标非人类角色（强制）
                    new EffectAction { Verb = ActionVerb.Destroy },
                    // ② 「若因此效果消灭的角色是吸血鬼，则**你可以**在其所在地区上放置一个本方势力标志」
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceToken,
                        // Args: [类型, 数量, 去重标签(空=不去重), 落点]
                        //  ⚠ 去重标签留空：本卡不是"每次触发都放一次"的广播窗口型，不需要去重。
                        Args = new Array<string> { "势力标志", "1", "", "上一条动作卡所在地区" },
                        RequirePredicate = "LastActionCardSubCategory",
                        RequireParam = "吸血鬼",
                        Optional = true,        // 「你可以」（可选只到这一步，不波及前面的消灭）
                        // 卡文写的是「若…则…」而不是「然后…」，按项目口径（判据㉛ 只管"含然后必须标"）
                        // 不标 ThenDependent：条件已由 `RequirePredicate` 完整表达，
                        // 而 `Destroy` 在"目标为空"时**不**算失败（→ 标了也不起作用，反而误导）。
                    },
                },
                Duration = "瞬时",
                FaqNote = "只能在行动阶段打出。快速行动：消灭目标非人类角色（不限地区/阵营）；"
                        + "若这样消灭的角色是吸血鬼，你可以**选择**在该角色死亡时所在的地区放置一个本方势力标志。",
            });
        }
    }
}
