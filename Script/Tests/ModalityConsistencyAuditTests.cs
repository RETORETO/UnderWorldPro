using System;
using System.Collections.Generic;
using Godot;
using Script.Data.Cards;
using Script.Data.Effects;

namespace Script.Tests
{
    /// <summary>
    /// 【覆盖度·批1①】卡文模态（强制 / 可放弃）与实现声明的一致性审计。
    ///
    /// 为什么需要：`EffectData.Forced` 是**唯一**决定"这条触发能不能在触发排序窗里被放弃"的开关
    /// （`TurnManager` 用 `OptionForced = EffectDataRef.Forced` 下发，客户端排序窗据此决定禁不禁"放弃"）。
    /// 它的默认值是 `false`（＝可放弃）⇒ **卡文写了"必须"但代码没声明的卡会静默变成可选**。
    ///
    /// 实测史（腾讯文档 F 列）：JC011 / JC045 / JC052 / JC056 四张卡都栽在这上面，
    /// JC045 源码注释的原话就是「原先误写成 `Forced = true`……用户实测报障」。
    /// 当时**没有任何判据**在比对卡文与代码 —— 这一类只能靠人玩到才报。
    ///
    /// 判据（全部读**运行时对象**，不读源码文本：注释里写 `Forced = true` 不算证据）：
    ///  ① 卡文（剔除 `[FAQ]` 段）含"必须"或"强制" ⇒ 该卡至少一条 `EffectData.Forced == true`；
    ///  ② 卡文含"可以"且**不含**"必须/强制" ⇒ 该卡不得有任何 `Forced == true`；
    ///  ③ 两种都出现的卡（一条卡文里多条效果、模态各不同）⇒ **不判定**，但必须出现在
    ///     `KnownMixed` 白名单里，否则新增混合卡会静默逃出①②两道闸。
    ///     白名单不是豁免，是"已知需要人工读一遍"的登记表。
    ///
    /// 边界：本判据只覆盖"模态与声明不一致"，**不覆盖**"模态判断本身是否符合设计意图"
    /// （例如卡文没写"必须"但设计上应当强制 ⇒ 机器永远看不出来，只能人工评审）。
    /// </summary>
    public class ModalityConsistencyAuditTests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/JC/";

        /// <summary>
        /// 已知"一条卡文里模态混用"的卡：①说必须、②说可以 ⇒ 卡级判定会误报，故只登记不判定。
        /// 新增混合卡必须加进来，否则判据③会红（防止静默逃逸）。
        /// </summary>
        private static readonly HashSet<string> KnownMixed = new HashSet<string>
        {
            "JC021_xialuxiangfeng",
            "JC063_jingchezhuibu",
            "JC064_jieyan",
            "JC065_shenwenxianyiren",
            "JC117_hongyanhangban",
        };

        /// <summary>剔除 `[FAQ]` 段后的卡文全文（FAQ 里有"可以/必须"，不代表效果的模态）。</summary>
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

        private static bool AnyForced(PlayerCardData tmpl)
        {
            if (tmpl?.EffectDataList == null) return false;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.Forced) return true;
            return false;
        }

        /// <summary>扫描全部 JC 卡，按模态分三档。</summary>
        private static void Scan(out List<string> mustButOptional, out List<string> canButForced,
            out List<string> mixed, out int scanned)
        {
            mustButOptional = new List<string>();
            canButForced = new List<string>();
            mixed = new List<string>();
            scanned = 0;

            Cards.Effects.AllEffects.RegisterAll();
            var dir = DirAccess.Open(Dir);
            Assert.IsNotNull(dir, $"无法打开卡目录 {Dir}（判据会因扫空而永远绿，故直接失败）");
            if (dir == null) return;
            foreach (var file in dir.GetFiles())
            {
                if (!file.EndsWith(".tres", StringComparison.Ordinal)) continue;
                string uid = file.Substring(0, file.Length - 5);
                var tmpl = ResourceLoader.Load<PlayerCardData>(Dir + file);
                if (tmpl == null) continue;
                CardEffectFactory.EnsureEffects(tmpl);
                scanned++;

                string text = RulesText(tmpl);
                bool hasMust = text.Contains("必须") || text.Contains("强制");
                bool hasCan = text.Contains("可以");

                if (hasMust && hasCan) { mixed.Add(uid); continue; }
                if (hasMust && !AnyForced(tmpl)) mustButOptional.Add(uid);
                else if (hasCan && AnyForced(tmpl)) canButForced.Add(uid);
            }
        }

        /// <summary>① 卡文说"必须/强制" ⇒ 必须至少一条 `Forced = true`。</summary>
        public void TestModality_卡文写必须或强制就必须声明Forced为真()
        {
            Scan(out var mustButOptional, out _, out _, out int scanned);
            Assert.IsTrue(scanned >= 100, $"应扫到 ≥100 张 JC 卡（实际 {scanned}，扫空会让判据永远绿）");
            Assert.AreEqual(0, mustButOptional.Count,
                "以下卡的卡文写了『必须/强制』，但实现里没有任何一条 `Forced = true` ⇒ "
                + "触发排序窗会把它们当成『可以放弃』，玩家能在放弃区丢掉一个本该强制的触发：\n  "
                + string.Join("\n  ", mustButOptional));
        }

        /// <summary>② 卡文只说"可以" ⇒ 不得有任何 `Forced = true`（否则玩家想放弃却放弃不了）。</summary>
        public void TestModality_卡文写可以就不得声明Forced为真()
        {
            Scan(out _, out var canButForced, out _, out _);
            Assert.AreEqual(0, canButForced.Count,
                "以下卡的卡文只写『可以』，但实现里有 `Forced = true` ⇒ 玩家想放弃时放弃不了"
                + "（JC045/JC052/JC056 就是这样被报障的）：\n  "
                + string.Join("\n  ", canButForced));
        }

        /// <summary>③ 模态混用的卡必须登记在白名单里，否则视为新增逃逸。</summary>
        public void TestModality_模态混用的卡必须显式登记()
        {
            Scan(out _, out _, out var mixed, out _);
            var unregistered = new List<string>();
            foreach (var uid in mixed)
                if (!KnownMixed.Contains(uid)) unregistered.Add(uid);

            var stale = new List<string>();
            foreach (var uid in KnownMixed)
                if (!mixed.Contains(uid)) stale.Add(uid);

            Assert.AreEqual(0, unregistered.Count,
                "以下卡同时写了『必须/强制』与『可以』（一条卡文多效果、模态不同），卡级判据无法自动区分。"
                + "请逐条人工确认后加进 `KnownMixed`：\n  " + string.Join("\n  ", unregistered));
            Assert.AreEqual(0, stale.Count,
                "白名单里有已不再混用的卡（已拆成单一模态 ⇒ 应由①②接管）：\n  " + string.Join("\n  ", stale));
        }

        /// <summary>
        /// 已知"卡文没写模态词、但有触发时机效果、且实现里没显式声明 `Forced`"的卡（基线，只许降不许升）。
        ///
        /// 为什么需要这条：判据①②只管"卡文说了什么"，但**大多数触发卡卡文两样都没写**
        /// （例如 JC056「进场触发：横置所有本地区的暗藏者」）。这类卡的 `Forced` 双值都合法，
        /// 吃默认 `false` 恰好符合"没写必须 ⇒ 可放弃"的项目口径 —— 所以它们**现在不是 bug**。
        /// 但"没声明"意味着写卡的人从没被提醒过要想这件事，JC056 就是被报障后才补的 `Forced = false`。
        /// 本判据把现状快照成基线：**新增触发卡必须显式表态**，老卡随修随移出。
        /// </summary>
        private static readonly HashSet<string> KnownUndeclared = new HashSet<string>
        {
            "JC001_tonglingmaotouying",
            "JC002_jushizhenkanhuren",
            "JC004_lichangfashi",
            "JC005_liejieshu",
            "JC006_nizhuanyijiezhimen",
            "JC007_changchuntengpaixuezhe",
            "JC008_lingnengjifa",
            "JC017_chuzhoushi",
            "JC018_morenchuanren",
            "JC023_fanmierdun",
            "JC026_luotenikefu",
            "JC030_juxingbianfu",
            "JC043_zonghuokuang",
            "JC047_liehuozhongwei",
            "JC049_shenyuanxiyu",
            "JC050_sangzhonghuixiang",
            "JC051_nuoennagesita",
            "JC058_jianyidexingjing",
            "JC066_fengmopingselinna",
            "JC067_yuehanFnateli",
            "JC074_tiankongdejiaohui",
            "JC078_guangnengdun",
            "JC079_shengying",
            "JC081_yaluoer",
            "JC083_ruizhidesifenkesi",
            "JC086_qieshiren",
            "JC091_mousha",
            "JC095_tanggeluni",
            "JC099_paihuaideguihun",
            "JC102_yaohuo",
            "JC107_bengtadeshikong",
            "JC109_chenlundebadelei",
            "JC120_zhuangyanshengxiang",
            "JC126_chanyekuozhang",
            "JC127_zhongju",
            "JC128_tizuiyang",
            "JC129_caokongxinzhi",
            "JC130_shenruyanjiu",
            "JC131_kongtouwuzi",
            "JC132_gouzhujingtaizhangbi",
            "JC133_caokongsishi",
            "JC135_yuzhen",
        };

        /// <summary>④ 有触发时机效果的卡，若卡文无模态词 ⇒ 实现里必须显式声明 `Forced`（白名单快照）。</summary>
        public void TestModality_时机型效果必须显式声明Forced()
        {
            Cards.Effects.AllEffects.RegisterAll();
            var dir = DirAccess.Open(Dir);
            Assert.IsNotNull(dir, "应能打开卡目录");
            if (dir == null) return;

            var violations = new List<string>();
            var healed = new List<string>();
            foreach (var file in dir.GetFiles())
            {
                if (!file.EndsWith(".tres", StringComparison.Ordinal)) continue;
                string uid = file.Substring(0, file.Length - 5);
                var tmpl = ResourceLoader.Load<PlayerCardData>(Dir + file);
                if (tmpl == null) continue;
                CardEffectFactory.EnsureEffects(tmpl);

                string text = RulesText(tmpl);
                if (text.Contains("必须") || text.Contains("强制") || text.Contains("可以")) continue;

                bool hasTiming = false;
                if (tmpl.EffectDataList != null)
                    foreach (var e in tmpl.EffectDataList)
                        if (e != null && e.Timing != EffectTiming.Continuous) { hasTiming = true; break; }
                if (!hasTiming) continue;

                string src = ReadText("res://Cards/Effects/PlayerCards/JC/" + uid + ".cs");
                bool declared = src != null && src.Contains("Forced =", StringComparison.Ordinal);
                if (declared) { if (KnownUndeclared.Contains(uid)) healed.Add(uid); }
                else if (!KnownUndeclared.Contains(uid)) violations.Add(uid);
            }

            Assert.AreEqual(0, violations.Count,
                "以下卡有触发时机效果、卡文没写模态词、实现里也没显式声明 `Forced`。"
                + "请明确表态（强制 `true` / 可放弃 `false`）——吃默认值等于没想过这件事，"
                + "JC056 就是这样被报障的：\n  " + string.Join("\n  ", violations));
            Assert.AreEqual(0, healed.Count,
                "以下卡已补上 `Forced` 声明，请从基线白名单移除（基线的存在意义是\"只许降\"）：\n  "
                + string.Join("\n  ", healed));
        }

        /// <summary>
        /// 趋势指标（不失败）：JC 效果实现里**显式声明** `Forced` 的文件比例。
        ///
        /// 为什么只打印不判：默认值 `false` 恰好覆盖"可以"那一侧，所以"没声明"不等于"错"；
        /// 但它意味着**新增卡时没有任何东西提醒作者去想这件事**。这条数字持续下降才算健康。
        /// </summary>
        public void TestModality_显式声明率作为趋势指标()
        {
            var dir = DirAccess.Open("res://Cards/Effects/PlayerCards/JC/");
            Assert.IsNotNull(dir, "应能打开效果实现目录（否则指标永远读成 0）");
            if (dir == null) return;
            int total = 0, declared = 0;
            foreach (var file in dir.GetFiles())
            {
                if (!file.EndsWith(".cs", StringComparison.Ordinal)) continue;
                total++;
                string src = ReadText("res://Cards/Effects/PlayerCards/JC/" + file);
                if (src != null && src.Contains("Forced =", StringComparison.Ordinal)) declared++;
            }
            Assert.IsTrue(total >= 100, $"应扫到 ≥100 个 JC 效果实现文件（实际 {total}）");
            GD.Print($"[趋势] JC 效果实现显式声明 `Forced` 的文件：{declared}/{total} "
                     + $"（未声明＝吃默认 false 可放弃；卡文含必须/强制的卡由判据①兜住）");
        }

        private static string ReadText(string resPath)
        {
            var f = FileAccess.Open(resPath, FileAccess.ModeFlags.Read);
            if (f == null) return null;
            string t = f.GetAsText();
            f.Close();
            return t;
        }
    }
}
