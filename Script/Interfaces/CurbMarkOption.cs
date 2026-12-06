namespace Script.Interfaces
{
    /// <summary>【P4·遏制】一个"可移除地区"选项：地区 UID + 序号（1-based，显示用）+ 当前可移除数。</summary>
    /// <remarks>
    /// 【5-C·2026-10-27】原定义在 `（已删除的）IGameUIHooks.cs`（接口文件）里；接口退场后迁到这里独立成文件。
    /// 它只是**数据载体**（遏制分配的候选），`CurbRule` 与测试都直接构造它，与"UI 钩子"无关。
    /// </remarks>
    public sealed class CurbMarkOption
    {
        public string AreaUid;
        public int SlotIndex;
        /// <summary>该地区该玩家当前可被移除的势力标志数（每地区上限）。</summary>
        public int Removable;
    }
}