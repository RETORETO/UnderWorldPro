using System;

namespace Script.Manager
{
    /// <summary>
    /// 【LC·创伤 N·2026-11-07】**战斗对抗伤害/创伤分配窗口的唯一判据实现**（服务端校验与客户端 UI 共用）。
    ///
    /// 语义真源＝用户 2026-11-07 口径（《原语需求-LC》§七）。四个量：
    ///  · <c>WIN</c> ＝ 本次战斗对抗获胜总点数（已含「杀伤 N」加成）；
    ///  · <c>CAP</c> ＝ 创伤转换上限＝获胜方**本地区参与战斗**角色的「创伤 N」之和（多个角色叠加）；
    ///  · <c>T</c>   ＝ 当前设定的**创伤转换点数**（把 T 点总点数划给创伤）；
    ///  · <c>D</c>   ＝ 已分配的**伤害**点数；<c>TR</c> ＝ 已分配的**创伤**点数。
    ///
    /// 两个池子（这是"守恒"的可操作形式，比 `T + D ≤ WIN` 更好用）：
    ///  · 伤害池总量 = <c>WIN - T</c>，剩余 = <c>WIN - T - D</c>；
    ///  · 创伤池总量 = <c>T</c>，剩余 = <c>T - TR</c>。
    /// 全部质量守恒：两池剩余都归零 ⇔ <c>D + TR = WIN</c>。
    ///
    /// **为什么把这几个判据写成纯函数**：窗口里 `+`/`-`/模式切换/确认键各有自己的刷新点，
    /// 判据散在多处必然漂移；而负例只有在"把判据改坏就红在预期断言上"时才有效
    /// ⇒ 判据集中在这里，UI 只负责读结果（《原语需求-LC》§七 7.5）。
    /// </summary>
    public static class TraumaAllocationRule
    {
        /// <summary>
        /// 创伤转换点数的**初始值**＝`min(WIN, CAP)`（用户口径："默认为总战斗伤害和总创伤值中最小的那个"）。
        /// `CAP &lt;= 0`（没有任何创伤角色参战）时恒为 0 ⇒ 窗口退化成纯伤害分配（旧行为）。
        /// </summary>
        public static int DefaultConverted(int win, int capacity)
            => Math.Max(0, Math.Min(Math.Max(0, win), Math.Max(0, capacity)));

        /// <summary>
        /// 创伤转换点数的**上界**＝`min(CAP, WIN - D)`
        /// （既不能超过总创伤值，也不能把已分出去的伤害"转空" ⇒ 对应 7.2 的 `T + D ≤ WIN`）。
        /// </summary>
        public static int MaxConverted(int win, int capacity, int dmgAllocated)
            => Math.Max(0, Math.Min(Math.Max(0, capacity), Math.Max(0, win) - Math.Max(0, dmgAllocated)));

        /// <summary>
        /// 「＋」是否可用（还能再多转 1 点创伤）：
        /// `T + D &lt; WIN` **且** `T &lt; CAP`。
        /// 用户原文场景「转换 0 点、伤害已分满 n」⇒ `T+D = WIN` ⇒ **置灰**（等号边界必须灰）。
        /// </summary>
        public static bool CanPlus(int win, int capacity, int converted, int dmgAllocated)
            => converted + dmgAllocated < win && converted < capacity;

        /// <summary>
        /// 「−」是否可用（还能把转换点数降 1）：`T &gt; TR`。
        /// 用户原文场景「已分配 n 创伤、转换点数 = n」⇒ **置灰**（已分出去的创伤不能撤回成伤害）。
        /// </summary>
        public static bool CanMinus(int converted, int traumaAllocated)
            => converted > traumaAllocated;

        /// <summary>两个池子是否都分完（＝可以点「确认」）：`D + TR = WIN`。</summary>
        public static bool CanConfirm(int win, int dmgAllocated, int traumaAllocated)
            => dmgAllocated >= 0 && traumaAllocated >= 0 && dmgAllocated + traumaAllocated == win;

        /// <summary>
        /// **提交前的唯一校验**（服务端权威侧也走这里，不另写一份）。
        /// 通过返回 `null`；不通过返回给玩家看的错误文案（服务端日志同时用）。
        /// 校验项逐条对齐 §七：
        ///  ① `0 ≤ T ≤ CAP`（转换点数不得超过总创伤值）；
        ///  ② `TR ≤ T`（已分配创伤不得超过转换池）；
        ///  ③ `D ≤ WIN - T`（伤害不得超过伤害池 ⇒ 等价 `T + D ≤ WIN`，也就同时挡住了 `D + TR &gt; WIN` 的超额）。
        ///
        /// ⚠ **故意不校验"必须正好分完"**（§7.4 的 `D + TR = WIN`）：
        /// 那是**窗口 UI 对玩家的约束**（`CanConfirm` 负责把确认键置灰），不是服务端的合法性条件。
        /// 若服务端也强制，旧客户端 / Bot / 手工构造的回包在"少分"时会被**整批拒绝**，
        /// 而旧行为是"未分配的点数自然流失" ⇒ 属于改变既有行为（违反"纯加"纪律）。
        /// 因此服务端只拦越界与超额，剩余点数照旧流失。
        /// ⚠ 越权/漂移的目标 UID 由 `CombatManager` 在**这一层之前**过滤（它才知道合法承伤集合）。
        /// </summary>
        public static string Validate(int win, int capacity, int converted, int dmgAllocated, int traumaAllocated)
        {
            if (win < 0) return "获胜点数非法";
            if (converted < 0 || converted > Math.Max(0, capacity))
                return $"创伤转换点数 {converted} 超出总创伤值 {Math.Max(0, capacity)}";
            if (traumaAllocated < 0) return "已分配创伤非法（负数）";
            if (traumaAllocated > converted)
                return $"已分配创伤 {traumaAllocated} 超过创伤转换点数 {converted}";
            if (dmgAllocated < 0) return "已分配伤害非法（负数）";
            if (dmgAllocated > win - converted)
                return $"已分配伤害 {dmgAllocated} 超过伤害池 {win - converted}（转换 {converted}）";
            return null;
        }
    }
}
