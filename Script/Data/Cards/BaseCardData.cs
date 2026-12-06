using Godot;
using System.Collections.Generic;

namespace Script.Data.Cards
{
    /// <summary>
    /// 所有卡牌静态模板的基类，继承 Resource 以便作为 .tres 文件保存
    /// </summary>
    [GlobalClass] // 加上这个，可以在编辑器中右键创建资源
    public abstract partial class BaseCardData : Resource
    {
        [Export] public string UID { get; set; }           // 唯一标识
        [Export] public string CardName { get; set; }      // 卡名
        /// <summary>印刷副卡名（来源 subtitle）；独立于主卡名、独有标识和子类别。</summary>
        [Export] public string SubCardName { get; set; } = "";
        [Export] public int Score { get; set; } = 0;       // 分数

        /// <summary>
        /// 【转变·2026-11-08 用户口径】**转变后的那一面**的资源路径（`res://…tres`，空＝这张卡不能转变）。
        ///
        /// 为什么存路径而不是只存 UID：卡模板目录是按**卡包**分的（`Cards/Data/CouncilCards/JZ/`），
        /// 而 UID 前缀（`MSJZ02`）推不出包名（`JZ`）—— 唯一可靠的定位就是路径本身。
        /// 只写 UID 时由 <see cref="Script.IO.CardTemplateLookup"/> 兜底扫描三个模板根目录。
        ///
        /// 单向登记即可：转变回来时实例手里还握着印刷面模板，不需要反向路径。
        /// </summary>
        [Export] public string AlternateFormPath { get; set; } = "";

        /// <summary>【转变】转变后那一面的模板 UID（`AlternateFormPath` 为空时的兜底定位）。</summary>
        [Export] public string AlternateFormUid { get; set; } = "";

        /// <summary>这张卡是否支持转变（供 UI/审计判定，不参与规则求值）。</summary>
        public bool HasAlternateForm
            => !string.IsNullOrEmpty(AlternateFormPath) || !string.IsNullOrEmpty(AlternateFormUid);
    }
}
