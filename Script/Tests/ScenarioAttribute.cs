using System;
using System.Collections.Generic;
using System.Reflection;

namespace Script.Tests
{
    /// <summary>
    /// 【S10.2】把「必要场景 ID」绑到**真正执行它的用例方法**上。
    ///
    /// <para>**为什么需要**：`规则/卡片验收承诺.json` 里每条承诺都写了 `requiredScenarios`（如
    /// `SCN-JC055-B-ONLY-ONCE`），十个契约也各自写了 `RequiredScenarioIds`。此前这些 ID 只以
    /// **字符串**存在：校验器只检查"以 `SCN-` 开头"，于是"这条场景到底有没有被跑过"无法判定，
    /// 一个套件里任意一条用例通过就能让整批场景看起来是绿的（同套件补齐）。</para>
    ///
    /// <para>**本属性就是绑定**：贴在 `public void TestXxx()` 上，导出器用反射把它写成
    /// `生成/scenario-bindings.json`（scenarioId → 套件.方法）。因为反射只看得见**真实存在的方法**，
    /// "登记了但方法不存在"会在导出时就暴露，而不是等到验收时才假装通过。</para>
    ///
    /// <para>**允许多贴**：同一场景由多条用例共同证明是正常的（正面/负面/边界各一条），
    /// 证据判定取"本轮实际执行过的那些"，全部未执行才算未验证。</para>
    ///
    /// <para>**不贴等于没证据**：不贴属性的用例不会给任何场景背书；反之贴了属性的用例失败，
    /// 该场景即判未通过——避免"套件绿=场景绿"的假绿。</para>
    /// </summary>
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = true, Inherited = false)]
    public sealed class ScenarioAttribute : Attribute
    {
        public string ScenarioId { get; }

        public string AdmissionProfile { get; }

        public ScenarioAttribute(string scenarioId, string admissionProfile = null)
        {
            ScenarioId = scenarioId;
            AdmissionProfile = admissionProfile;
        }

        /// <summary>读某方法上声明的全部场景 ID（保持声明顺序；无声明返回空数组）。</summary>
        public static IReadOnlyList<string> Of(MethodInfo method)
        {
            if (method == null) return Array.Empty<string>();
            var raw = method.GetCustomAttributes(typeof(ScenarioAttribute), false);
            if (raw.Length == 0) return Array.Empty<string>();
            var list = new List<string>(raw.Length);
            foreach (var a in raw)
            {
                var id = (a as ScenarioAttribute)?.ScenarioId;
                if (!string.IsNullOrWhiteSpace(id)) list.Add(id.Trim());
            }
            return list;
        }
    }
}
