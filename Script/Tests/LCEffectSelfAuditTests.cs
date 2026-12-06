namespace Script.Tests
{
    /// <summary>
    /// 【结构审计·LC】把 <see cref="JCEffectSelfAuditTests"/> 的判据换到 LC 包目录再跑一遍。
    ///
    /// 同 `XQEffectSelfAuditTests` 的思路：`Dir` 由构造参数给出，**判据逻辑一行不改**，
    /// 只是让 LC 包（洛城惊变）也受同一套结构审计约束（切分/门禁/谓词白名单/结构卫生/注册完整性）。
    ///
    /// 包间差异由父类处理：LC 不是 JC ⇒ `UnimplementedCards` 走"`EffectDataList` 为空即未实现"的自动判定
    /// （LC 当前已落地 10 张，其余 20 张本就没有脚本），JC 专属自检按包跳过。
    /// </summary>
    public class LCEffectSelfAuditTests : JCEffectSelfAuditTests
    {
        public LCEffectSelfAuditTests() : base("LC") { }
    }
}
