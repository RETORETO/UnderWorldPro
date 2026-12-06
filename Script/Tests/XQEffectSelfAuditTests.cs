namespace Script.Tests
{
    /// <summary>
    /// 【结构审计·XQ】把 <see cref="JCEffectSelfAuditTests"/> 的判据换到 XQ 包目录再跑一遍。
    ///
    /// 背景（用户 2026-11-02 口径）：那套 24 条判据此前 `Dir` 硬编码 `PlayerCards/JC/`，
    /// XQ 落地的卡只有批级**行为**用例、没有任何**结构**审计（切分/门禁/白名单/结构卫生/注册完整性）。
    /// 跨包复用最容易被悄悄改坏的正是这一层，所以把 `Dir` 提成构造参数、**不写第二套判据**。
    ///
    /// 包间差异只有两处，都在父类里处理：
    ///  · `UnimplementedCards`：JC 走静态登记（JC125）；其它包按"`EffectDataList` 为空"自动判定
    ///    （XQ 52 张里当前落地 22 张，其余 30 张本就无脚本）。
    ///  · 两个硬编码 JC 卡号/文档的**自检**（扫描规模、判据覆盖矩阵）按包跳过——它们校验的是
    ///    JC 的基线与文档，跑两遍没有意义。
    ///
    /// 判据逻辑本身**一行没改**：JC 实例仍是既有的 `JCEffectSelfAuditTests()`（默认包＝JC），
    /// 行为逐字不变；本类只换包。
    /// </summary>
    public class XQEffectSelfAuditTests : JCEffectSelfAuditTests
    {
        public XQEffectSelfAuditTests() : base("XQ") { }
    }
}
