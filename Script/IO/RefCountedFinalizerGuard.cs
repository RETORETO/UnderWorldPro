using System;

namespace Script.IO
{
    /// <summary>
    /// 【2026-10-29 · 重开局崩溃修复】把**上一轮遗留的 RefCounted 终结器**在确定位置排空。
    ///
    /// <para/>症状（本机日志 `uwpro2026-10-29T23.37.56.log` 现场）：单机「进对局 → 投降 → 回主菜单 →
    /// 再进单机开局」，第二局刚建出客户端对局视图就 FATAL 并直接 abort：
    /// <code>
    /// ERROR: FATAL: Condition "gchandle.is_released()" is true.
    ///    at: CSharpInstance::mono_object_disposed_baseref (modules\mono\csharp_script.cpp:1788)
    ///    [0] Godot.GodotObject.Dispose(bool)   [1] Godot.GodotObject.Finalize()
    ///    [2] System.GC.RunFinalizers()
    /// </code>
    /// C# 侧 try/catch 与日志落盘都来不及，玩家看到的就是"点了单机就闪退"。
    ///
    /// <para/>根因（本机两轮连开稳定复现 + 对照实验确认）：
    /// <list type="number">
    ///   <item>一局里客户端会从 `ResourceLoader` 取 **713 张卡模板**（`BaseCardData`）与 **100+ 张卡图**
    ///         （`Texture2D`）；每次 `Load` 都拿到一个挂在 native `CSharpInstance` 上的托管包装；</item>
    ///   <item>一局结束、`ClientMatchView.Dispose()` 之后，这些包装在托管堆上变成**无主垃圾**，
    ///         但 GC 还没跑 —— native 侧的 `CSharpInstance` 仍绑着它们（gchandle 仍有效）；</item>
    ///   <item>下一局 `NetClientCardManager.EnsureTemplateIndex()` / `CardUI` 又 `Load` 同一批 `res://`
    ///         资源，Godot 在**同一个 native 对象上重建** `CSharpInstance`，把旧包装的 gchandle 释放掉；</item>
    ///   <item>随后旧包装才被 GC 收走，`GodotObject.Dispose` 去访问已释放的 gchandle ⇒ FATAL。</item>
    /// </list>
    /// 也就是说：**"同一资源被二次 Load" + "旧包装尚未终结"** 两件事同时成立时必崩。
    ///
    /// <para/>对照实验（`LocalMatchFlowTests` 的单机多轮用例）：不排空 → 第 2 轮必崩；
    /// 两轮之间 `GC.Collect() + WaitForPendingFinalizers()` → 连开 4 轮全绿。
    ///
    /// <para/>**为什么不能只在 `Stop()` 里排空**：`Stop()` 由 `OnlineArenaEntry` 在战场页调用，那一刻战场子树
    /// 只是 `QueueFree`（**帧末**才真正释放），卡图引用仍在，排空收不到它们。唯一安全的时机是
    /// **"上一局已彻底释放、本局尚未 Load"** 的缝隙。
    ///
        /// <para/>**为什么用标记驱动而不是时间节流**：曾用"1 秒内只做一次"的节流，结果连续开局的两轮里
        /// 第二轮的调用被节流吞掉 ⇒ 等于没排空 ⇒ 照样崩（实测复现）。标记的语义是"确实有一批资源
        /// 释放过、还没排空"，天然幂等且不会被误吞。
        ///
        /// <para/>**分层排空策略（2026-11-04 加固）**：单点 `Drain()` 在快速重开局下仍有时序空窗
        /// （上一局 `QueueFree`/场景切换要帧末才真正释放，首轮同步排空收不走），故叠加：
        /// ① `LocalMatchLauncher.Start()` 同步 `Drain()` + `CallDeferred` 二次 `DrainNow()`；
        /// ② `NetClientCardManager.EnsureTemplateIndex()` 加载 713 张模板前 `DrainNow()` + 加载循环里周期 `Drain()`；
        /// ③ `OnlineArenaEntry.TeardownArena()` 在 `QueueFree` 后 `MarkPending()`，把战场子树的包装也纳入待排空。
        /// 详见各调用点注释。
        /// </summary>
    public static class RefCountedFinalizerGuard
    {
        private static volatile bool _pending;

        /// <summary>
        /// 登记"刚释放了一批 Godot 资源引用，下一次 `Load` 之前必须排空终结器"。
        /// 调用点：`ClientMatchView.Dispose()`（一局结束时释放 9 个投影 Manager）。
        /// </summary>
        public static void MarkPending() => _pending = true;

        /// <summary>
        /// 若有待排空的残留则排空（幂等；没有残留时**零开销**，首局不会白跑一次 GC）。
        /// 调用点必须满足：**上一轮已彻底释放、本轮尚未 `ResourceLoader.Load` 同一批资源**。
        /// </summary>
        public static void Drain()
        {
            if (!_pending) return;
            DoDrain();
        }

        /// <summary>
        /// **无条件**排空（不受 `_pending` 门控）：用于"确实要二次 Load 同一批资源、必须保证旧包装已终结"
        /// 的确定性时机 —— 典型是 <c>NetClientCardManager.EnsureTemplateIndex()</c> 加载 713 张模板之前
        /// 与加载循环里，以及 `LocalMatchLauncher.Start()` 的延迟兜底。即便 `_pending` 已被首轮 `Drain()`
        /// 清掉，这里照样兜底一次，专门收掉"上一局 `QueueFree`/场景切换在帧末才真正释放"的那批包装。
        /// 同样整段 try/catch（理由见 <see cref="Drain"/>）。
        /// </summary>
        public static void DrainNow() => DoDrain();

        /// <summary>
        /// 真正执行排空：`GC.Collect() + WaitForPendingFinalizers()` 跑 **3 轮**，跑完清 `_pending`。
        ///
        /// 两轮升级到三轮：终结过程中 `Free()` 断开的引用链可能**级联**放出第二批可回收对象，
        /// 两轮在"高负载 / 快速重开局"下偶尔压不干净，第三轮兜底。
        ///
        /// 【为什么整段 try/catch】这里跑在"点单机 / 联机进房"的帧首，一旦抛异常会直接打断开局流程。
        /// 排空**只是降低崩溃概率的护栏**，不是功能本身：某平台（例如 Web 的 mono-wasm 单线程 GC）
        /// 若不支持 `WaitForPendingFinalizers`，正确行为是"这次不排空、照常开局"，而不是把开局也搞挂。
        /// </summary>
        private static void DoDrain()
        {
            _pending = false;
            try
            {
                for (int i = 0; i < 3; i++)
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                }
            }
            catch (Exception ex)
            {
                Godot.GD.PrintErr($"[RefCountedFinalizerGuard] 排空 RefCounted 终结器失败（已忽略，继续开局）：{ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>是否存在待排空的残留（诊断/测试用）。</summary>
        public static bool HasPending => _pending;
    }
}
