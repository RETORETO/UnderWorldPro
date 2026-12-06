using System.Collections.Generic;
using Script.Data.Cards;

namespace Script.Data.Effects
{
    /// <summary>
    /// 效果工厂：按卡 UID 查表构建该卡的效果（含 TargetRules 等静态字段与 EffectDataList）。
    ///
    /// 背景：原实现每张卡一个继承 PlayerCardData 的 Resource 类（Godot 启动需为每个类注册脚本），
    ///       700+ 卡导致启动/编译开销大。现改为"普通静态注册类 + 统一工厂"：
    ///       - 卡片静态数据仍存 .tres，统一绑定通用 PlayerCardData（不再每卡一个资源类）；
    ///       - 每张卡的效果逻辑迁入静态注册类（不继承 GodotObject），Godot 启动不注册；
    ///       - 加载卡模板时调 EnsureEffects，按 UID 查表构建效果填入模板。
    ///
    /// Builder 直接修改传入的 PlayerCardData（设置 TargetRules / EffectDataList 等），
    /// 因此既能承载效果列表，也能承载 JC012/JC035/JC068 等**打出目标**的 TargetRules 声明
    /// （注：JC015 已于 2026-10-18 移除 TargetRules —— 它的精筛属于激活目标，写在 EffectData.Target）。
    /// </summary>
    public static class CardEffectFactory
    {
        /// <summary>单卡效果构建器：直接改写 data 的 TargetRules / EffectDataList 等字段。</summary>
        public delegate void Builder(PlayerCardData data);

        private static readonly Dictionary<string, Builder> _builders = new();

        /// <summary>注册一张卡的效果构建器。重复注册以最新覆盖（幂等安全）。</summary>
        public static void Register(string uid, Builder b) => _builders[uid] = b;

        /// <summary>该卡是否已注册效果构建器（未注册=空骨架/未实现，效果为空）。</summary>
        public static bool IsRegistered(string uid) => _builders.ContainsKey(uid);

        /// <summary>只读制作归属信息；从真实注册委托获取，不另维护 UID→源码表。</summary>
        public static string RegistrationOwner(string uid)
        {
            if (!_builders.TryGetValue(uid, out var builder) || builder == null) return null;
            var type = builder.Method.DeclaringType;
            while (type?.DeclaringType != null) type = type.DeclaringType;
            return type?.FullName;
        }

        /// <summary>
        /// 幂等填充：为卡模板构建效果（仅执行一次，避免共享 .tres 资源被重复 Clear/Add 污染）。
        /// 未注册的卡（空骨架/未实现）效果为空列表，不报错，与旧"空构造函数"行为一致。
        ///
        /// 🔴 【2026-11-13 回归修复·"已经测试通过的卡双击『无可激活能力』"】
        /// 旧实现在**查不到构建器时也置 `_effectsInjected = true`**，于是"谁先摸到模板"就决定了效果有没有：
        /// 大厅选卡组阶段的 `GameDeckValidator.Validate` → `CardTemplateLookup.LoadPlayerByPath`
        /// → `LoadByPath`（那里为 ZH 转变面补了 EnsureEffects）**早于** `AllEffects.RegisterAll()`
        /// 就把整套卡组模板标成"已注入"，效果恒为空；等 `GameInitializer.InitializeAll` 真要注入时，
        /// 幂等守卫直接把请求挡回去 ⇒ **全库卡牌（不只是激活）效果集体消失**。
        /// 该时序只在 W-1 把 `GameDeckValidator` 的裸 `ResourceLoader.Load` 改走统一入口后才成立
        /// （裸 Load 不调 EnsureEffects，所以之前不毒化），故是这一批引入的回归。
        ///
        /// 口径：**"注入过"必须等价于"按构建器填充过"**。查不到构建器 ⇒ 什么都不做、不置位，
        /// 留给注册完成后的下一次调用（`CreateCardInstance` / `EnsureTemplateIndex` / `ResolveInstance`
        /// 都会再调一次，幂等）。未实现卡的代价只是每次多一次字典查询。
        /// </summary>
        public static void EnsureEffects(PlayerCardData data)
        {
            if (data == null) return;

            // 【2026-11-13 自愈】"已注入但效果为空"是**不可能的正常态**（任何构建器至少产出 1 条），
            // 只可能来自旧版"未注册也置位"的误标。这类模板要能自己救回来（否则同一进程内重开局仍空）。
            // 判据带 `IsRegistered` 守卫：真有"构建器产出 0 条"的卡时，重跑一次也是同样结果（幂等）。
            bool poisoned = data._effectsInjected
                            && (data.EffectDataList == null || data.EffectDataList.Count == 0)
                            && !string.IsNullOrEmpty(data.UID)
                            && _builders.ContainsKey(data.UID);
            if (data._effectsInjected && !poisoned) return;

            // 空 UID（null/空串）视为未注册，跳过：避免 Dictionary<string,...>.TryGetValue(null) 抛
            // ArgumentNullException: key。任何无 UID 的卡模板（测试/空骨架/未实现卡）均走此安全路径，
            // 与下方"未注册的卡效果为空列表、不报错"的设计一致。
            if (string.IsNullOrEmpty(data.UID))
            {
                data._effectsInjected = true;
                return;
            }

            // 构建器还没注册（注册表为空 ＝ 早于 `AllEffects.RegisterAll()` 的加载点）：
            // 不置位、不清表、不构建 —— 否则这张模板会**永久**没有效果。
            if (_builders.Count == 0)
            {
                WarnIfInjectedBeforeRegistration(data.UID);
                return;
            }

            // 未注册的卡＝未实现/空骨架：同样不置位（与"未注册 ⇒ 效果为空"语义一致），
            // 每次进来只多一次字典查询，注册表若后续补上也能立刻生效。
            if (!_builders.TryGetValue(data.UID, out var b)) return;

            data.TargetRules?.Clear();
            data.EffectDataList?.Clear();
            b(data);

            data._effectsInjected = true;
        }

        /// <summary>
        /// 【2026-11-13】注册表为空却有人要注入 ⇒ 调用点早于 `AllEffects.RegisterAll()`。
        /// 现在不会致死（见 <see cref="EnsureEffects"/>），但值得留痕：只提示第一次，避免刷屏。
        /// </summary>
        private static bool _warnedInjectionBeforeRegistration;
        private static void WarnIfInjectedBeforeRegistration(string uid)
        {
            if (_warnedInjectionBeforeRegistration) return;
            _warnedInjectionBeforeRegistration = true;
            Godot.GD.PrintErr($"[CardEffectFactory] ⚠ 效果构建器尚未注册就要注入（首个：{uid}）——"
                + "已跳过并留待注册后重试；若该调用点本应在开局后才发生，值得查一下时序。");
        }
    }
}
