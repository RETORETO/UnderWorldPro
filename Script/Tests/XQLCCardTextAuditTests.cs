using System;
using System.Collections.Generic;
using Godot;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Script.Tests
{
    /// <summary>
    /// 【XQ/LC 卡文核查·批1】把"卡文 ↔ 实现"里**可结构化判定**的四条固化下来
    /// （对应《卡文落地十问》§三-3 / §4.0 / §4.3 与《JC效果代码核查项》判据②⑤⑯）。
    ///
    /// 背景：`ModalityConsistencyAuditTests` 只扫 JC。XQ/LC 两包共 82 张卡从未被这四条覆盖，
    /// 实测已经漂移——21 张卡的触发在卡文**没有"强制"**的情况下被写成 `Forced = true`
    /// （玩家在触发排序窗里无法放弃），根因是批次内自创的口径「卡文没有『你可以』⇒ 强制」，
    /// 与《卡文落地十问》§三-3「只写"触发：" ⇒ `Forced = false`（玩家可选入堆叠）」相反。
    ///
    /// 判据（全部读**运行时对象**，不读源码文本——注释里写 `Forced = true` 不算证据）：
    ///  ① 卡文（剔除 FAQ）含"强制/必须" ⇒ 该卡**至少一条** `Forced == true`（否则强制形同虚设）。
    ///  ② 卡文含"可以"且不含"强制/必须" ⇒ 该卡**不得有任何** `Forced == true`（否则想放弃却放弃不了）。
    ///  ③ 卡文两者都没有 ⇒ **触发型**效果（`EnterTrigger`/`OnCardDied`/… 与 `Continuous`）不得 `Forced=true`：
    ///     触发排序窗的"放弃"是唯一出口，缺省 false 才符合"没写必须 ⇒ 可放弃"。
    ///     （`OnSorceryCast`/激活类不吃 `Forced`，不纳入；`Continuous` 吃它，故一并管。）
    ///  ④ 卡文写"另一个/其他" ⇒ 取角色目标的效果不得 `CanTargetSelf = true`。
    ///  ⑤ 卡文没写"本地区/相同地区" ⇒ 不得 `IsLocalZone = true`（卡文没写的限制会让玩家少掉合法目标）。
    ///
    /// 纪律：本套件必须全绿。确属"文本有该词但规则不同"的例外写进 <see cref="Exemptions"/>（键＝`UID|判据`）。
    /// </summary>
    public class XQLCCardTextAuditTests : TestRunner
    {
        private static readonly string[] Dirs =
        {
            "res://Cards/Data/PlayerCards/XQ/",
            "res://Cards/Data/PlayerCards/LC/",
        };

        /// <summary>
        /// 豁免表：`UID|判据` → 理由。
        /// 判据取值：must / can / triggered / selftarget / localzone / keyword / gate / cost / host。
        /// </summary>
        private static readonly Dictionary<string, string> Exemptions = new Dictionary<string, string>
        {
            // 卡文的"另一个"落在**触发条件**上（"或另一个本方法师角色进场时"），不是目标限定；
            // 目标写的是"横置目标角色"，卡文未排除自身 ⇒ `CanTargetSelf=true` 正确。
            { "XQ005_tianhuodejieliewa|selftarget", "『另一个』修饰的是触发条件里的本方法师角色，不是目标" },
            // —— 关键词判据的例外 ——（键＝`UID|keyword|词`）
            // 【F06·2026-11-13】XQ043 原有的 `keyword|灵体` 豁免已删除：卡面补上「结附于目标地区 持续：」
            // 之后，"灵体" 不再出现在**前缀区**（它只是持续句里的筛选条件），判据⑥ 不会命中它，
            // 继续留着就是陈旧豁免（`TestXQLC_豁免表不得陈旧` 会直接判红）。
        };

        // ==================== 判据⑥⑦⑨⑩ 的公共工具 ====================

        /// <summary>卡面文本的"前缀区"＝第一个『：』之前（词条前缀都印在这里）。</summary>
        private static string PrefixZone(PlayerCardData tmpl)
        {
            string s = RulesText(tmpl);
            int i = s.IndexOf('：');
            return i >= 0 ? s.Substring(0, i) : s;
        }

        private static bool HasKeyword(PlayerCardData t, params string[] kws)
        {
            if (t == null) return false;
            foreach (var k in kws) if (!string.IsNullOrEmpty(k) && t.HasInherentKeyword(k)) return true;
            return false;
        }

        private static bool HasTiming(PlayerCardData t, EffectTiming timing)
        {
            if (t?.EffectDataList == null) return false;
            foreach (var e in t.EffectDataList) if (e != null && e.Timing == timing) return true;
            return false;
        }

        private static bool HasGrant(PlayerCardData t, string kind, string value)
        {
            if (t?.EffectDataList == null) return false;
            foreach (var e in t.EffectDataList)
            {
                if (e?.ContinuousGrants == null) continue;
                foreach (var g in e.ContinuousGrants)
                    if (g != null && g.Kind == kind && g.Value == value) return true;
            }
            return false;
        }

        private static bool HasStatic(PlayerCardData t, StaticKind kind)
        {
            if (t?.EffectDataList == null) return false;
            foreach (var e in t.EffectDataList)
            {
                if (e?.StaticEffects == null) continue;
                foreach (var s in e.StaticEffects) if (s != null && s.Kind == kind) return true;
            }
            return false;
        }

        /// <summary>该卡是否任何一条效果声明了 `PlayTiming.Response`（C 档）。</summary>
        private static bool HasResponseTiming(PlayerCardData t)
        {
            if (t?.EffectDataList == null) return false;
            foreach (var e in t.EffectDataList)
                if (e != null && e.PlayTiming == PlayTiming.Response) return true;
            return false;
        }

        /// <summary>把卡目录里的每个 .tres 依次载入（含效果脚本），回调处理。</summary>
        private static void ForEachCard(Action<string, string, PlayerCardData> act, out int scanned)
        {
            scanned = 0;
            Cards.Effects.AllEffects.RegisterAll();
            foreach (var dir in Dirs)
            {
                var da = DirAccess.Open(dir);
                Assert.IsNotNull(da, $"无法打开卡目录 {dir}（判据会因扫空而永远绿，故直接失败）");
                if (da == null) continue;
                foreach (var file in da.GetFiles())
                {
                    if (!file.EndsWith(".tres", StringComparison.Ordinal)) continue;
                    var tmpl = ResourceLoader.Load<PlayerCardData>(dir + file);
                    if (tmpl == null) continue;
                    CardEffectFactory.EnsureEffects(tmpl);
                    scanned++;
                    act(file.Substring(0, file.Length - 5), dir + file, tmpl);
                }
            }
        }

        private static string RulesText(PlayerCardData tmpl)
        {
            var parts = new List<string>();
            if (tmpl?.Effects == null) return "";
            foreach (var line in tmpl.Effects)
            {
                if (string.IsNullOrEmpty(line)) continue;
                string t = line.Trim();
                if (t.StartsWith("[FAQ]", StringComparison.Ordinal)) continue;
                if (t.StartsWith("FAQ", StringComparison.Ordinal)) continue;
                parts.Add(t);
            }
            return string.Join(" ", parts);
        }

        private static bool IsTriggerTiming(EffectTiming t) => t switch
        {
            EffectTiming.EnterTrigger or EffectTiming.EnterTriggerOther or EffectTiming.UncoverTrigger
                or EffectTiming.UncoverTriggerOther
                or EffectTiming.OnCardDied or EffectTiming.OnTrauma or EffectTiming.OnDamaged
                or EffectTiming.OnInvestigationWon or EffectTiming.OnTurnStarted or EffectTiming.OnTurnEnded
                or EffectTiming.OnDiscard or EffectTiming.OnSealed or EffectTiming.OnMove
                or EffectTiming.OnCombatWon or EffectTiming.OnPowerCombatEnded or EffectTiming.OnAreaWon
                or EffectTiming.OnDraw or EffectTiming.OnLatent or EffectTiming.OnCounter
                or EffectTiming.OnCardLeft or EffectTiming.OnCardPlayed => true,
            _ => false,
        };

        private static void Scan(out List<string> mustButOptional, out List<string> canButForced,
            out List<string> undeclaredButForced, out List<string> selfTarget, out List<string> localZone,
            out int scanned)
        {
            mustButOptional = new List<string>();
            canButForced = new List<string>();
            undeclaredButForced = new List<string>();
            selfTarget = new List<string>();
            localZone = new List<string>();
            scanned = 0;
            Cards.Effects.AllEffects.RegisterAll();

            foreach (var dir in Dirs)
            {
                var da = DirAccess.Open(dir);
                Assert.IsNotNull(da, $"无法打开卡目录 {dir}（判据会因扫空而永远绿，故直接失败）");
                if (da == null) continue;
                foreach (var file in da.GetFiles())
                {
                    if (!file.EndsWith(".tres", StringComparison.Ordinal)) continue;
                    string uid = file.Substring(0, file.Length - 5);
                    var tmpl = ResourceLoader.Load<PlayerCardData>(dir + file);
                    if (tmpl == null) continue;
                    CardEffectFactory.EnsureEffects(tmpl);
                    scanned++;
                    if (tmpl.EffectDataList == null || tmpl.EffectDataList.Count == 0) continue;

                    string text = RulesText(tmpl);
                    bool hasMust = text.Contains("强制") || text.Contains("必须");
                    bool hasCan = text.Contains("可以");
                    bool anyForced = false, forcedTrigger = false;
                    var selfTargetIds = new List<string>();
                    var localIds = new List<string>();
                    foreach (var e in tmpl.EffectDataList)
                    {
                        if (e == null) continue;
                        if (e.Forced) { anyForced = true; if (IsTriggerTiming(e.Timing)) forcedTrigger = true; }
                        if (e.Target != null)
                        {
                            bool charTarget = e.Target.Kind == TargetKind.Character || e.Target.KindAlt == TargetKind.Character;
                            if (charTarget && e.Target.CanTargetSelf && (text.Contains("另一个") || text.Contains("其他")))
                                selfTargetIds.Add(e.EffectId);
                            bool local = e.Target.IsLocalZone
                                || (e.Target.Restrictions != null && e.Target.Restrictions.Contains(TargetRestriction.LocalZone));
                            bool localWord = text.Contains("本地区") || text.Contains("相同地区") || text.Contains("同一个地区");
                            if (local && !localWord) localIds.Add(e.EffectId);
                        }
                    }

                    if (hasMust && !anyForced) mustButOptional.Add(uid);
                    if (hasCan && !hasMust && anyForced) canButForced.Add(uid);
                    if (!hasMust && forcedTrigger) undeclaredButForced.Add(uid);
                    if (selfTargetIds.Count > 0) selfTarget.Add(uid);
                    if (localIds.Count > 0) localZone.Add(uid);
                }
            }
        }

        /// <summary>① 卡文写"强制/必须" ⇒ 必须至少一条 `Forced = true`。</summary>
        public void TestXQLC_卡文写强制就必须声明Forced()
        {
            Scan(out var bad, out _, out _, out _, out _, out int scanned);
            Assert.IsTrue(scanned >= 80, $"应扫到 ≥80 张 XQ/LC 卡（实际 {scanned}，扫空会让判据永远绿）");
            bad.RemoveAll(u => Exemptions.ContainsKey(u + "|must"));
            Assert.AreEqual(0, bad.Count,
                "以下卡卡文写了『强制/必须』，却没有任何 `Forced = true` ⇒ 触发排序窗会把它们当成可放弃：\n  "
                + string.Join("\n  ", bad));
        }

        /// <summary>② 卡文只写"可以" ⇒ 不得有 `Forced = true`。</summary>
        public void TestXQLC_卡文写可以就不得强制()
        {
            Scan(out _, out var bad, out _, out _, out _, out _);
            bad.RemoveAll(u => Exemptions.ContainsKey(u + "|can"));
            Assert.AreEqual(0, bad.Count,
                "以下卡卡文只写『可以』，却有 `Forced = true` ⇒ 玩家想放弃也放弃不了：\n  "
                + string.Join("\n  ", bad));
        }

        /// <summary>③ 卡文没写"强制/必须/可以" ⇒ 触发型效果不得 `Forced = true`（十问 §三-3）。</summary>
        public void TestXQLC_无模态词时触发不得强制()
        {
            Scan(out _, out _, out var bad, out _, out _, out _);
            bad.RemoveAll(u => Exemptions.ContainsKey(u + "|triggered"));
            Assert.AreEqual(0, bad.Count,
                "以下卡的触发卡文没写『强制』，却被声明为 `Forced = true` ⇒ 触发排序窗不能放弃：\n  "
                + string.Join("\n  ", bad));
        }

        /// <summary>④ 卡文写"另一个/其他" ⇒ 角色目标不得允许自身。</summary>
        public void TestXQLC_另一个目标不得包含自身()
        {
            Scan(out _, out _, out _, out var bad, out _, out _);
            bad.RemoveAll(u => Exemptions.ContainsKey(u + "|selftarget"));
            Assert.AreEqual(0, bad.Count,
                "以下卡卡文写『另一个/其他』，取角色目标却 `CanTargetSelf = true`：\n  "
                + string.Join("\n  ", bad));
        }

        /// <summary>⑤ 卡文没写"本地区/相同地区" ⇒ 不得 `IsLocalZone = true`。</summary>
        public void TestXQLC_本地区限定必须有卡文依据()
        {
            Scan(out _, out _, out _, out _, out var bad, out _);
            bad.RemoveAll(u => Exemptions.ContainsKey(u + "|localzone"));
            Assert.AreEqual(0, bad.Count,
                "以下卡卡文没有地区限定词，却声明了本地区（会让玩家少掉合法目标）：\n  "
                + string.Join("\n  ", bad));
        }

        /// <summary>豁免表不得有陈旧项（卡已修好就删掉理由，避免表腐坏）。</summary>
        public void TestXQLC_豁免表不得陈旧()
        {
            Scan(out var must, out var can, out var trig, out var self, out var local, out _);

            // 关键词类豁免：重新按卡面判定"这个词还在不在前缀区、还没有没装载"。
            var keywordStillBad = new List<string>();
            var keywordLoaded = new Dictionary<string, bool>();
            ForEachCard((uid, file, tmpl) =>
            {
                keywordLoaded[uid] = true;
                string pre = PrefixZone(tmpl);
                string uidKey = uid;
                void Note(string word, bool loaded)
                {
                    if (pre.IndexOf(word, StringComparison.Ordinal) >= 0 && !loaded)
                        keywordStillBad.Add(uidKey + "|keyword|" + word);
                }
                Note("公开", HasKeyword(tmpl, "公开"));
                Note("隐匿", HasKeyword(tmpl, "隐匿"));
                Note("隐秘", HasKeyword(tmpl, "隐匿", "隐秘"));
                Note("迟缓", HasKeyword(tmpl, "迟缓"));
                Note("传闻", HasKeyword(tmpl, "传闻"));
                Note("暴露", HasKeyword(tmpl, "暴露"));
                Note("撤回", HasKeyword(tmpl, "撤回"));
                Note("灵体", HasKeyword(tmpl, "灵体"));
                Note("领袖", HasKeyword(tmpl, "领袖"));
                Note("非资产", HasKeyword(tmpl, "非资产"));
                Note("屏障", HasKeyword(tmpl, "屏障"));
                Note("机动", HasTiming(tmpl, EffectTiming.ManeuverTrigger));
                Note("护卫", HasGrant(tmpl, "Attribute", "护卫"));
                Note("杀伤", HasGrant(tmpl, "Attribute", "杀伤"));
                Note("声望", HasKeyword(tmpl, "声望"));
            }, out _);

            var stale = new List<string>();
            foreach (var key in Exemptions.Keys)
            {
                string uid = key.Split('|')[0];
                string dim = key.Split('|')[1];
                bool stillBad = dim switch
                {
                    "must" => must.Contains(uid),
                    "can" => can.Contains(uid),
                    "triggered" => trig.Contains(uid),
                    "selftarget" => self.Contains(uid),
                    "localzone" => local.Contains(uid),
                    "keyword" => keywordStillBad.Contains(key),
                    // gate/cost/host 三条判据的豁免由各自用例覆盖，此处不做陈旧判断
                    _ => true,
                };
                if (!stillBad) stale.Add(key);
            }
            Assert.AreEqual(0, stale.Count,
                "豁免表里有已不再命中的项（已修好或判据变了）⇒ 删除这些登记，避免表腐坏：\n  "
                + string.Join("\n  ", stale));
        }

        // ==================== 判据⑥：关键词装载（问2） ====================

        /// <summary>
        /// 判据⑥【B1/B2 新增】卡面**前缀区**印了某词条 ⇒ 脚本必须真的装载它。
        /// 依据：`PlayerCardData.HasInherentKeyword` **只读 `EffectDataList`**，全仓没有"按卡面文本自动装载"
        /// 的机制 ⇒ 卡文写了"灵体/领袖/公开"而脚本没 Grants，`HasInherentKeyword` 返回 false，
        /// 所有按该词条筛选的效果会**静默漏人**（JC105 一类）。判据与 `JCCardTextAuditTests` 判据④同源。
        ///
        /// 覆盖 XQ/LC 特有词条：屏障 / 护卫N / 撤回 /  nonverbal（非资产）/ 机动 / 声望触发 / 传闻。
        /// </summary>
        public void TestXQLC_卡面前缀词条必须装载()
        {
            var violations = new List<string>();
            ForEachCard((uid, file, tmpl) =>
            {
                string pre = PrefixZone(tmpl);

                void Check(string word, bool loaded, string requirement)
                {
                    if (pre.IndexOf(word, StringComparison.Ordinal) < 0) return;
                    if (loaded) return;
                    if (Exemptions.ContainsKey(uid + "|keyword|" + word)) return;
                    violations.Add(uid + "（" + file + "）：卡面前缀含『" + word + "』但" + requirement);
                }

                Check("公开", HasKeyword(tmpl, "公开"), "未装载『公开』（`KeywordEffects.Public()`）⇒ HasPublicKeyword=false");
                Check("隐匿", HasKeyword(tmpl, "隐匿"), "未装载『隐匿』");
                Check("隐秘", HasKeyword(tmpl, "隐匿", "隐秘"), "未装载『隐匿/隐秘』");
                Check("迟缓", HasKeyword(tmpl, "迟缓"), "未装载『迟缓』");
                Check("传闻", HasKeyword(tmpl, "传闻"), "未装载『传闻』");
                Check("暴露", HasKeyword(tmpl, "暴露"), "未装载『暴露』");
                Check("撤回", HasKeyword(tmpl, "撤回"), "未装载『撤回』（`KeywordEffects.Withdraw()`）");
                Check("灵体", HasKeyword(tmpl, "灵体"), "未装载『灵体』（灵体免伤由该关键字驱动）");
                Check("领袖", HasKeyword(tmpl, "领袖"), "未装载『领袖』（`KeywordEffects.Leader()`）");
                Check("非资产", HasKeyword(tmpl, "非资产"), "未装载『非资产』（`KeywordEffects.NonAsset()`）");
                Check("屏障", HasKeyword(tmpl, "屏障"), "未装载『屏障』（`KeywordEffects.Barrier()`）⇒ 屏障拦截不生效");
                Check("机动", HasTiming(tmpl, EffectTiming.ManeuverTrigger), "未声明 `ManeuverTrigger`（`KeywordEffects.Maneuver()`）");
                Check("护卫", HasGrant(tmpl, "Attribute", "护卫"), "未装载『护卫』属性（`KeywordEffects.Guard(n)`）");
                Check("杀伤", HasGrant(tmpl, "Attribute", "杀伤"), "未装载『杀伤』属性（`KeywordEffects.Kill(n)`）");
                Check("声望", HasKeyword(tmpl, "声望"), "未装载『声望』关键字（`KeywordEffects.RenownKeyword()`）");
                if (pre.IndexOf("声望", StringComparison.Ordinal) >= 0
                    && HasKeyword(tmpl, "声望") && !HasTiming(tmpl, EffectTiming.OnPowerCombatEnded)
                    && !Exemptions.ContainsKey(uid + "|keyword|声望触发"))
                {
                    violations.Add(uid + "（" + file + "）：卡面固有『声望』但未显式声明声望触发"
                        + "（`KeywordEffects.Renown()`＝OnPowerCombatEnded；固有关键字不走模板合成通道）");
                }
            }, out _);
            Assert.IsTrue(violations.Count == 0,
                "判据⑥：卡面印了词条但脚本没装载（" + violations.Count + " 条）：\n  " + string.Join("\n  ", violations));
        }

        // ==================== 判据⑦：打出档位（问3） ====================

        /// <summary>
        /// 判据⑦【B1/B2 新增】卡文只印「快速行动：」（**不同时**印「只能在行动阶段打出」）
        /// ⇒ 必须 C 档（含 `PlayTiming.Response`）且**不得** `LimitToActionPhaseOnly`。
        /// 依据：《卡文落地十问》§三-4「"快速"是 `PlayTiming`；卡文『快速行动』⇒ `PlayTiming = Response`
        /// **且不设** `LimitToActionPhaseOnly`」；反例 JC063/JC065/JC074。
        /// 同时印两条的卡（如 XQ008「只能在行动阶段打出 快速行动：…」）按 B 档，**不**受本判据约束。
        /// </summary>
        public void TestXQLC_快速行动必须是响应档()
        {
            var violations = new List<string>();
            ForEachCard((uid, file, tmpl) =>
            {
                string text = RulesText(tmpl);
                bool actionOnly = text.IndexOf("只能在行动阶段打出", StringComparison.Ordinal) >= 0;
                bool quick = text.IndexOf("快速行动", StringComparison.Ordinal) >= 0;
                if (!quick || actionOnly) return;
                if (Exemptions.ContainsKey(uid + "|gate")) return;

                if (tmpl.LimitToActionPhaseOnly)
                {
                    violations.Add(uid + "（" + file + "）：卡文只印『快速行动』却被限行动阶段"
                        + "（`LimitToActionPhaseOnly=true` ⇒ 非行动阶段打不出来）");
                }
                // 事务卡的"快速行动"才是打出档位；角色/附属的「快速行动N：」是**激活能力**（走 ActivateWindow）
                bool isSorcery = ((int)tmpl.CategoryFlag & (int)CardCategory.Sorcery) != 0;
                if (isSorcery && !HasResponseTiming(tmpl))
                {
                    violations.Add(uid + "（" + file + "）：事务卡卡文印『快速行动』但没有 `PlayTiming.Response`"
                        + "（会落到 A 档：只能在堆叠为空时打出）");
                }
            }, out _);
            Assert.IsTrue(violations.Count == 0,
                "判据⑦：『快速行动』档位错（" + violations.Count + " 条）：\n  " + string.Join("\n  ", violations));
        }

        // ==================== 判据⑨：附属必须有打出宿主（问4） ====================

        /// <summary>
        /// 判据⑨【B1/B2 新增】附属卡（`CategoryFlag=Attachment`）**能正常打出**的，`TargetRules` 不得为空。
        /// 依据：`CardManager.IsLegalPlayTarget` 对空表**逐条都不匹配** ⇒ 恒 false；
        /// 而 `GetAllowedTargets()` 对附属空表有"类别默认推导"，会给界面列出 5 类候选
        /// ⇒ 表现为"点得动、点了打不出"（XQ025 监控探头实测，C1）。
        /// 例外：`CannotBePlayedNormally`（只能由效果放置进场）的附属不需要打出目标。
        /// </summary>
        public void TestXQLC_附属必须有打出宿主()
        {
            var violations = new List<string>();
            ForEachCard((uid, file, tmpl) =>
            {
                bool isAttachment = ((int)tmpl.CategoryFlag & (int)CardCategory.Attachment) != 0;
                if (!isAttachment) return;
                if (tmpl.CannotBePlayedNormally) return;
                if (Exemptions.ContainsKey(uid + "|host")) return;
                if (tmpl.TargetRules == null || tmpl.TargetRules.Count == 0)
                {
                    violations.Add(uid + "（" + file + "）：附属卡没有 `TargetRules`"
                        + "（`IsLegalPlayTarget` 对空表恒 false ⇒ 界面上点得动、服务端一律拒）");
                }
            }, out _);
            Assert.IsTrue(violations.Count == 0,
                "判据⑨：附属缺打出宿主（" + violations.Count + " 条）：\n  " + string.Join("\n  ", violations));
        }

        // ==================== 判据⑩：「行动N」的数字是费用（问5） ====================

        /// <summary>
        /// 判据⑩【B1/B2 新增】卡文写「行动N」/「快速行动N」/「墓地行动N」⇒ 必须存在一条 `Cost == N`。
        /// 依据：JC024/JC033/JC069 等既有口径「行动**N**」的 N 是**发动费用**（不是次数、不是目标数）；
        /// 漏写会让能力变成免费发动（XQ039 方碑徽记「快速行动2」= Cost 2）。
        /// ⚠ 必须扫**整段卡文**，不能用 `PrefixZone`：多能力卡的第二条能力在前一个「：」之后
        /// （XQ039 的「快速行动2」就是这样，用前缀区会漏检 —— 反向验证时实测）。
        /// </summary>
        public void TestXQLC_行动N必须是费用N()
        {
            var violations = new List<string>();
            ForEachCard((uid, file, tmpl) =>
            {
                string text = RulesText(tmpl);
                if (Exemptions.ContainsKey(uid + "|cost")) return;
                var seen = new List<int>();
                foreach (System.Text.RegularExpressions.Match m
                         in System.Text.RegularExpressions.Regex.Matches(text, "行动(\\d)"))
                {
                    int want = m.Groups[1].Value[0] - '0';
                    if (seen.Contains(want)) continue;
                    seen.Add(want);
                    bool ok = false;
                    if (tmpl.EffectDataList != null)
                        foreach (var e in tmpl.EffectDataList)
                            if (e != null && (e.Timing == EffectTiming.CharacterActivated
                                              || e.Timing == EffectTiming.AttachmentActivated
                                              || e.Timing == EffectTiming.CouncilActivated)
                                && e.Cost == want) { ok = true; break; }
                    if (!ok)
                    {
                        violations.Add(uid + "（" + file + "）：卡文『" + m.Value + "』的 " + want
                            + " 是发动费用，但没有任何激活效果的 `Cost == " + want + "`");
                    }
                }
            }, out _);
            Assert.IsTrue(violations.Count == 0,
                "判据⑩：『行动N』费用没落地（" + violations.Count + " 条）：\n  " + string.Join("\n  ", violations));
        }
    }
}
