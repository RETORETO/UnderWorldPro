using System;

namespace Script.UI
{
    /// <summary>
    /// 泛用激活/选择分支项：弹窗中一个可点击选项。
    /// 不绑定具体卡类型（秘社/附属/触发皆可复用），由调用方提供显示文字与选中回调。
    ///
    /// 【2026-10-27 迁出】本类原先与"单机热座"的 `ActivationChoiceWindow` 放在同一文件里。
    /// 那个窗口只由已删除的 `Arena` 实例化，属于纯孤儿；但本类是**共享数据类**——
    /// 联机侧 `OnlineActivationChoiceWindow` 的 `Init(List&lt;ActivationChoiceItem&gt;)` 和
    /// `ArenaOl` 的十余处按钮构造都还在用它，所以单独留在这个文件里。
    /// </summary>
    public class ActivationChoiceItem
    {
        /// <summary>按钮显示文字（如"①费用-1：本回合下一张帷幕守望费用减少"）。</summary>
        public string Label;
        /// <summary>选中该选项后的回调（发动对应效果）。</summary>
        public Action OnChosen;
        /// <summary>是否置灰禁用（如场上无合法目标时）。置灰项点击不触发 OnChosen。</summary>
        public bool Disabled;
    }
}
