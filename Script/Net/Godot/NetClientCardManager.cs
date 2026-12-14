using System.Collections.Generic;
using Godot;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;

namespace Script.Net.Godot
{
    /// <summary>
    /// 【正式代码·真跨进程】客户端独立 CardManager：重载 ResolveInstance，本地无实例时从模板（.tres）按权威 UID 新建。
    ///
    /// 跨进程客户端进程与服务端【不共享】CardManager（各进程实例独立），客户端唯一的真相来源是服务端下发的快照。
    /// 本类让客户端能从快照里的 TemplateUid 反查本地模板库并重建卡实例，同时把 UID 重置为服务端权威值，
    /// 保证 GetInstance 能按快照 UID 命中、且后续快照能正确复用/覆盖同一实例。
    ///
    /// 单进程回环也使用独立客户端实例，并按所属席位的可见内容还原。
    /// </summary>
    [GlobalClass]
    public partial class NetClientCardManager : CardManager
    {
        /// <summary>TemplateUid → 模板数据（客户端本地模板库，运行时扫描 res://Cards/Data 构建）。</summary>
        private Dictionary<string, BaseCardData> _templates;
        private bool _lookupReady;

        private BaseCardData ResolveTemplate(string uid)
        {
            if (string.IsNullOrEmpty(uid)) return null;
            if (_templates != null) return _templates.GetValueOrDefault(uid);
            // Never interpret a network UID as a resource path.
            if (uid.Contains('/') || uid.Contains('\\') || uid.Contains(':')) return null;
            if (!_lookupReady)
            {
                Script.IO.RefCountedFinalizerGuard.DrainNow();
                Cards.Effects.AllEffects.RegisterAll();
                _lookupReady = true;
            }
            var template = Script.IO.CardTemplateLookup.ResolveByUid(uid);
            if (template?.UID == uid) return template;

            // Legacy resources can carry a UID different from their filename.
            EnsureTemplateIndex();
            return _templates.GetValueOrDefault(uid);
        }

        /// <summary>模板扫描根目录（与 GameInitializer 装配的卡模板来源一致）。</summary>
        private static readonly string[] TemplateDirs =
        {
            "res://Cards/Data/PlayerCards",
            "res://Cards/Data/AreaCards",
            "res://Cards/Data/CouncilCards",
        };

        /// <summary>构建并设置客户端本地模板库索引（跨进程客户端在首次 ResolveInstance 前调用一次）。
        ///
        /// 【效果系统接入·关键】客户端进程【没有 GameInitializer】（不跑规则），若不在此处补做效果注入，
        /// 则 .tres 里的通用 PlayerCardData 只带牌面静态数据、EffectDataList / TargetRules 为空
        /// （效果由 CardEffectFactory 按 UID 构建，不序列化进 .tres），表现为联机客户端
        /// 「双击附属/角色卡 → 无可激活能力」「无合法目标」等效果链断裂。
        /// 这里与 GameInitializer.InitializeAll 的第一件事一致：先注册全部效果构建器，再逐张模板注入（幂等）。
        /// </summary>
        public void EnsureTemplateIndex()
        {
            if (_templates != null) return;
            // 【重开局崩溃修复 · 必须是本方法的第一句话】这里会一口气 ResourceLoader.Load 713 张模板 ——
            // 是全工程最集中的"同批资源二次 Load"点。若上一局同一批资源的 C# 包装还没被终结，
            // Godot 会在同一个 native 对象上重建 CSharpInstance 并释放旧 gchandle，旧包装随后被 GC 时
            // 即 `gchandle.is_released()` FATAL。机理与对照实验见 `Script/IO/RefCountedFinalizerGuard.cs`。
            //
            // 【2026-11-04 加固】改用**无条件** `DrainNow()`：上一局 `Start()` 那次 `Drain()` 可能已经把
            // `_pending` 清掉，若这里仍用被门控的 `Drain()` 就会直接变 no-op，旧包装从此没人兜底。
            // `DrainNow()` 不依赖标记，必定在此刻（真正二次 Load 之前）把上一局残留的孤儿包装先终结干净。
            Script.IO.RefCountedFinalizerGuard.DrainNow();

            // 0) 注册全部卡效果构建器（幂等）：必须在任何 EnsureEffects 之前，否则查表为空、注入无效果。
            Cards.Effects.AllEffects.RegisterAll();
            _templates = new Dictionary<string, BaseCardData>();
            int scanned = 0;
            foreach (var dir in TemplateDirs)
                foreach (var path in Script.IO.ResourceDirScan.TresRecursive(dir))
                {
                    var template = Script.IO.CardTemplateLookup.LoadByPath(path);
                    if (template == null || string.IsNullOrEmpty(template.UID)) continue;
                    // 1) 玩家卡：按 UID 构建 EffectDataList / TargetRules（与单机/服务端同一份构建器，保证 EffectId 一致）。
                    if (template is PlayerCardData playerTmpl)
                        CardEffectFactory.EnsureEffects(playerTmpl);
                    _templates[template.UID] = template;

                    // 2) 【重开局崩溃修复 · 周期兜底】边加载边把上一局残留在托管堆上的旧 C# 包装排空：
                    // 每载入约 64 张，二次 Load 会释放上一批模板的 gchandle；若旧包装此时尚未终结，
                    // 下一轮 WaitForPendingFinalizers 就可能在错误时机撞 FATAL。趁 gchandle 仍有效时
                    // 周期性排空，把危险窗口压到最小。`Drain()` 受 `_pending` 门控，无残留即零开销。
                    if ((++scanned & 63) == 0) Script.IO.RefCountedFinalizerGuard.Drain();
                }
            GD.Print($"[NetClientCardManager] 客户端模板库就绪：{_templates.Count} 张卡（效果构建器已注册并注入）");
            // 路径缓存跨客户端复用。按本次建库的最终 UID 映射同步登记表，供快照还原使用。
            Script.IO.CardTemplateLookup.RegisterTemplates(_templates.Values);
        }

        /// <summary>重载 ResolveInstance：本地无实例时从模板按权威 UID 新建（跨进程核心重建路径）。</summary>
        protected override CardInstance ResolveInstance(ZoneCardRef r)
        {
            // 1) 本地已建（重复快照复用同一实例，保持投影状态累积正确）。
            //    但若键命中而模板不符（历史残留的本地自增临时实例被权威 UID 撞上），则视为残留，
            //    落到下方按权威模板重建覆盖，避免归位到错误的卡。
            if (Script.IO.WebTrace.Enabled) Script.IO.WebTrace.Mark("R enter", r == null ? "r=null" : (r.Uid ?? "null"));
            var hit = GetInstance(r.Uid);
            if (hit != null && (r == null || hit.Template?.UID == r.TemplateUid)) return hit;

            // 注：隐藏占位（r.IsHidden）已在基类 RebuildFromRef 中统一处理，不会进入本方法。
            // 2) 从模板按权威 UID 新建（TemplateUid 为空时不查表：避免以 null 作为字典键，也避免误命中）
            var tmpl = ResolveTemplate(r.TemplateUid);
            if (Script.IO.WebTrace.Enabled) Script.IO.WebTrace.Mark("R tpl-ready", r == null ? "r=null" : (r.Uid ?? "null"));
            if (tmpl != null)
            {
                // 防御性再注入（幂等）：即使模板经其它路径进入（未过 EnsureTemplateIndex 的注入循环），
                // 也保证其 EffectDataList / TargetRules 已由 CardEffectFactory 构建，避免效果链断裂。
                if (tmpl is PlayerCardData playerTmpl) CardEffectFactory.EnsureEffects(playerTmpl);
                if (Script.IO.WebTrace.Enabled) Script.IO.WebTrace.Mark("R effects", r.Uid ?? "null");
                // 直接用权威 UID 建实例并登记，避免走 CreateCardInstance 的本地自增 UID（inst_N）。
                // 跨进程下客户端自增 UID 与服务端权威 UID 同前缀 inst_，若经 CreateCardInstance 生成临时 UID
                // 再覆盖，会产生残留临时键，后续快照 GetInstance 可能命中残留实例导致归位错乱
                // （症状：建立资产/移动卡后，UI 手牌出现本应在资产区的卡、或漏掉应在手牌的卡）。
                var inst = new CardInstance(tmpl, r.Uid) { OwnerId = r.OwnerId, ControllerId = r.ControllerId };
                if (Script.IO.WebTrace.Enabled) Script.IO.WebTrace.Mark("R inst", r.Uid ?? "null");
                AdoptInstanceWithUid(inst, r.Uid); // 按权威 UID 登记
                if (Script.IO.WebTrace.Enabled) Script.IO.WebTrace.Mark("R adopt", r.Uid ?? "null");
                return inst;
            }
            GD.PrintErr($"[NetClientCardManager] 无法解析模板：{r?.TemplateUid ?? "null"}（UID={r?.Uid ?? "null"}）");
            return null;
        }
    }
}
