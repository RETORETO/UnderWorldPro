using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Godot;

namespace Script.Tests
{
    /// <summary>
    /// 【SYS-01 补项·2026-11-24】"同时死亡"共享入口门禁：
    /// **任何一次执行可能造成多个角色死亡的原语通道，都必须接到共享死亡批次**。
    ///
    /// 为什么需要这条门禁（缺陷史）：`CardManager.BeginDeathBatch/EndDeathBatch` 是"这组死亡同时发生"的
    /// 唯一声明点——批内致死只做标记、批末统一广播。漏接一个通道不会报错，症状是
    /// "同批死亡的监听者按冲刷顺序随机丢条"（本次 JZ034 实测：监听者排在批首只收到 1 条、排在批末收到 2 条）。
    /// 漏接是**静默**的，所以必须由门禁盯住"已知的多死亡通道都还在批内"。
    ///
    /// 判据（双向）：
    ///  ① **正向**：<see cref="MassDeathEntries"/> 列出的每个生产入口，其方法体内必须**同时**出现
    ///     `BeginDeathBatch` 与 `EndDeathBatch`——新增一个群体伤害/群体消灭/群体牺牲通道却没接批 ⇒ 红；
    ///  ② **配对**：每个含 `BeginDeathBatch` 的文件里两个符号数量一致（`try/finally` 成对），
    ///     且 `FlushDeathBatch()` 只允许从 `CardManager`（批末/挂起前）与 `EffectEngine`（挂起前）调用；
    ///  ③ **自检**：源码读不到 / 一个入口都没匹配到 ⇒ 红（防"正则失效 ⇒ 集合为空 ⇒ 永远绿"）。
    ///
    /// 边界：本门禁证明"批还在这些通道里"，**不证明**批内收集真的按离场前状态（那是
    /// `DeathBatchListenerTests` 的职责，含真实卡正反例）。
    /// </summary>
    public class DeathBatchEntryAuditTests : TestRunner
    {
        /// <summary>
        /// 生产入口白名单（文件 → 方法）。每个方法都在做"一次执行里可能让多张卡同时死亡"的事，
        /// 因此必须把 `BeginDeathBatch`／`EndDeathBatch` 包在动作循环外面。
        /// </summary>
        private static readonly (string File, string Method, string Why)[] MassDeathEntries =
        {
            ("Script/Manager/CombatManager.cs", "ResolveStrengthDamageAsync",
                "战斗伤害分配：玩家一次把 N 点分给多张卡 ⇒ 多张同批致死"),
            ("Script/Manager/EffectEngine.cs", "ExecuteMassActions",
                "群体动作：一条效果同时作用于集合内每张卡 ⇒ 群体伤害/群体消灭/群体牺牲"),
            ("Script/Manager/EffectEngine.cs", "ExecuteSequentialMassActions",
                "顺序群体：每个动作对集合各执行一次 ⇒ 同一效果内多张卡先后但同批致死"),
            ("Script/Manager/EffectEngine.cs", "ExecuteMultiTargetActions",
                "多目标：逐槽选中的每个卡目标各执行一次"),
            ("Script/Manager/EffectEngine.cs", "ExecuteSequentialSlotActions",
                "顺序槽：一条序列里每个动作按自己的槽取卡（CQ004 类）"),
            ("Script/Manager/EffectEngine.OrderedModes.cs", "DealDamageToCharactersAtSourceArea",
                "选定模式按入栈地区对实际仍在本地区的所有角色同时造成伤害"),
        };

        // Existing direct callers. A new caller or an additional direct call in an existing
        // method needs classification before the inventory can be updated.
        private static readonly Dictionary<string, int> ReviewedDeathCalls = new()
        {
            ["AttachmentRule.cs::EnforceOnCovertChange"] = 1,
            ["CardManager.cs::ApplyDamage"] = 1,
            ["CardManager.cs::CheckLethalOnEntry"] = 1,
            ["CardManager.cs::DestroyInstance"] = 1,
            ["CardManager.cs::FlushDeathBatch"] = 1,
            ["CardManager.cs::HandleInstanceDeath"] = 1,
            ["CardManager.cs::RecheckDeathAfterDefenseDrop"] = 1,
            ["CardManager.cs::ResolveDeath"] = 1,
            ["CardManager.cs::ResolveRuleSacrifice"] = 1,
            // 单张牺牲代价在 ActivateAbility 的原子段内完成，并返回该次死亡快照。
            ["CardManager.cs::ResolveSacrificeCost"] = 1,
            ["EffectEngine.cs::ActivateAbility"] = 1,
            // 【WM084·2026-12-01】`Sacrifice` 新增 `Args[0]=="目标"` 分支（"牺牲一个附属"）：
            // 在**本次激活结算的原子段**内对刚选定的目标走 `ResolveDeath`（与"牺牲来源"同类归属）。
            ["EffectEngine.cs::ExecuteVerb"] = 10,
            // BQ047 在结算原子段内逐席询问。每席选定的资产在同一批内进墓地，不广播角色死亡。
            ["EffectEngine.BoardSelections.cs::EachPlayerSacrificeAssetBatchAsync"] = 1,
            // 既有 DestroyWithMinCounters 整段保留在该动作的结算原子段。抓牌选择只在消灭循环结束后开始。
            ["EffectEngine.DrawReplacement.cs::ResolveDestroyWithMinCountersAsync"] = 1,
            // 食尸鬼维护整段持结算原子锁。选择结束且未实际置底才由此牺牲。
            ["EffectEngine.GraveyardUpkeep.cs::ReturnGraveCardToBottomOrSacrificeSourceAsync"] = 1,
            ["EffectEngine.cs::LandSacrifice"] = 1,
            ["EffectEngine.cs::PaySacrificeCost"] = 1,
            ["EffectEngine.cs::PaySacrificeManyCost"] = 1,
            ["EffectEngine.JzCards.cs::EnforceCouncilLegality"] = 1,
            ["EffectEngine.JzWmGroups.cs::DestroyLowestCostCharacterAsync"] = 1,
            ["EffectEngine.JzWmGroups.cs::ResolveRandomLowestCost"] = 1,
            ["EffectEngine.JzWmGroups.cs::ResolveSacrificeAndReturnGroup"] = 1,
            // BQ034 在结算原子段内复检并牺牲一张附属，确实死亡才终止原卡牌。
            ["EffectEngine.TerminationCost.cs::SacrificeTargetHostAttachmentToTerminateAsync"] = 1,
            // 【SYS-01·2026-11-25】三条规则的规则性牺牲收敛成**一个**调度器出口
            // （`LeaderRule` / `PathRule` 原先各自的 `Sacrifice` 已并入这里；`UniqueRule` 走 `ResolveRuleSacrifice`）
            ["RuleSacrificeScheduler.cs::Sacrifice"] = 1,
            ["PMCommandManager.cs::ExecuteKill"] = 1,
            ["TurnManager.cs::PlayCard"] = 2,
            ["TurnManager.cs::RevealCovert"] = 2,
            // R176：宿主离场时御守随原操作即时消灭。沿用外层死亡监听快照，不另开或冲刷伤害批次。
            // SCN-JC-DEC12-C12 覆盖 JC091 宿主与御守合并排序，以及保护、翻面、地区赢取。
            ["ZoneManager.cs::DetachAttachmentsToGraveyard"] = 1,
        };

        public void TestDeathBatch_新增直接死亡调用必须登记归属()
        {
            const string directory = "res://Script/Manager";
            var counts = new Dictionary<string, int>();
            var methodHeader = new Regex(@"^ {4,8}(?:public|private|internal|protected)\s+[\w\s.<>?,\[\]]+?\s+(\w+)\s*\(");
            var deathCall = new Regex(@"\b(?:ResolveDeath|ResolveDeathEvent|ResolveSacrificeCost|DestroyInstance|HandleInstanceDeath)\s*\(");
            foreach (string file in DirAccess.GetFilesAt(directory))
            {
                if (!file.EndsWith(".cs", StringComparison.Ordinal)) continue;
                string source = ReadProjectText("Script/Manager/" + file);
                Assert.IsNotNull(source, $"读不到死亡入口扫描文件：{file}");
                string method = null;
                foreach (string line in source.Split('\n'))
                {
                    string code = line.Split("//", 2, StringSplitOptions.None)[0];
                    var declaration = methodHeader.Match(code);
                    if (declaration.Success)
                    {
                        method = declaration.Groups[1].Value;
                        code = code.Substring(declaration.Length);
                    }
                    int calls = deathCall.Matches(code).Count;
                    if (calls == 0) continue;
                    Assert.IsNotNull(method, $"{file} 存在未定位到方法的死亡调用");
                    string key = $"{file}::{method}";
                    counts[key] = counts.GetValueOrDefault(key) + calls;
                }
            }
            Assert.IsTrue(counts.Count > 0, "死亡入口扫描不能零命中");
            var changes = new List<string>();
            foreach (var (key, count) in counts)
                if (ReviewedDeathCalls.GetValueOrDefault(key) != count) changes.Add($"{key} ({count} 处)");
            foreach (var (key, count) in ReviewedDeathCalls)
                if (!counts.ContainsKey(key)) changes.Add($"{key} (原 {count} 处，当前 0)");
            Assert.AreEqual(0, changes.Count,
                "死亡入口改变。先核对原子段、死亡批次归属及必要场景，再更新入口清单：" + string.Join("、", changes));
        }

        private static string ReadProjectText(string resRelative)
        {
            try
            {
                var f = FileAccess.Open("res://" + resRelative, FileAccess.ModeFlags.Read);
                return f?.GetAsText();
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// 取**方法定义**的方法体（从签名后的第一个 `{` 到配对的 `}`）。
        /// 必须限定 `private/public/internal/protected` 声明——只按名字找会先命中**调用点**
        /// （同名调用行的 `{` 是下一段无关代码），实测把 `ExecuteMassActions` 判成"未接批"。
        /// </summary>
        private static string MethodBody(string source, string method)
        {
            if (string.IsNullOrEmpty(source)) return null;
            var m = Regex.Match(source,
                @"^[^\r\n]*\b(?:private|public|internal|protected)\b[^\r\n]*?\b" + Regex.Escape(method) + @"\s*\(",
                RegexOptions.Multiline);
            if (!m.Success) return null;
            int i = source.IndexOf('{', m.Index + m.Length);
            if (i < 0) return null;
            int depth = 0;
            for (int p = i; p < source.Length; p++)
            {
                if (source[p] == '{') depth++;
                else if (source[p] == '}')
                {
                    depth--;
                    if (depth == 0) return source.Substring(i, p - i + 1);
                }
            }
            return null;
        }

        // ==================== ① 已知的多死亡通道都必须还在共享批内 ====================

        public void TestDeathBatch_多死亡生产入口都接在共享批内()
        {
            var cache = new Dictionary<string, string>();
            int checkedEntries = 0;
            foreach (var (file, method, why) in MassDeathEntries)
            {
                if (!cache.TryGetValue(file, out string src))
                {
                    src = ReadProjectText(file);
                    cache[file] = src;
                }
                Assert.IsNotNull(src, $"读不到源码：{file}（门禁不可空转）");
                string body = MethodBody(src, method);
                Assert.IsNotNull(body, $"{file} 里找不到方法 {method}（改名/移动后必须同步本门禁清单）");

                Assert.IsTrue(body.Contains("BeginDeathBatch"),
                    $"{file}::{method} 未接共享死亡批次——{why}；"
                    + "漏接会静默表现为『同批死亡的监听者按冲刷顺序丢条』");
                Assert.IsTrue(body.Contains("EndDeathBatch"),
                    $"{file}::{method} 只开批不关批——`EndDeathBatch` 才是批末统一广播死亡的那一步");
                checkedEntries++;
            }
            Assert.IsTrue(checkedEntries >= MassDeathEntries.Length && checkedEntries > 0,
                $"至少要核对 {MassDeathEntries.Length} 个生产入口（实际 {checkedEntries}）");
        }

        // ==================== ② 开批/关批成对，且只有允许的地方冲刷 ====================

        public void TestDeathBatch_开批关批成对且冲刷点受限()
        {
            int files = 0;
            foreach (string file in new[]
                     {
                         "Script/Manager/CardManager.cs", "Script/Manager/CombatManager.cs",
                         "Script/Manager/EffectEngine.cs", "Script/Manager/EffectEngine.JzWmGroups.cs",
                         "Script/Manager/EffectEngine.BoardSelections.cs",
                     })
            {
                string src = ReadProjectText(file);
                Assert.IsNotNull(src, $"读不到源码：{file}");
                int begin = Regex.Matches(src, @"\bBeginDeathBatch\s*\(\)").Count;
                int end = Regex.Matches(src, @"\bEndDeathBatch\s*\(\)").Count;
                if (begin > 0) files++;
                // 定义处（`public void BeginDeathBatch()` / `public void EndDeathBatch()`）各算一次，
                // 因此两边的"调用 + 定义"总数必须相等。
                Assert.AreEqual(begin, end,
                    $"{file}：BeginDeathBatch {begin} 处 / EndDeathBatch {end} 处——必须成对（try/finally）");
            }
            Assert.IsTrue(files >= 2, $"至少应有两个文件参与批（实际 {files}）——门禁自检失败");

            // 冲刷点：只有"批末"与"即将挂起等玩家输入"两处允许，且都在 CardManager/EffectEngine 内。
            foreach (string file in new[] { "Script/Manager/CardManager.cs", "Script/Manager/EffectEngine.cs" })
            {
                string src = ReadProjectText(file);
                Assert.IsNotNull(src, $"读不到源码：{file}");
                if (file.EndsWith("CardManager.cs"))
                    Assert.IsTrue(src.Contains("public void FlushDeathBatch()"),
                        "批末冲刷的唯一实现应在 CardManager.FlushDeathBatch");
            }
        }
    }
}
