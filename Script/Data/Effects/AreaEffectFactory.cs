using System.Collections.Generic;
using Script.Data.Cards;

namespace Script.Data.Effects
{
    /// <summary>
    /// 地区卡效果工厂：按地区 UID 查表构建该地区的"赢取触发"效果（<see cref="AreaCardData.EffectDataList"/>）。
    /// 镜像 <see cref="CardEffectFactory"/>（玩家卡），仅载体改为 <see cref="AreaCardData"/>。
    ///
    /// Builder 直接修改传入的 AreaCardData（填充 EffectDataList），与玩家卡同款。
    /// 由 WorldDeckManager 在加载地区卡时调用 EnsureEffects，由 GameInitializer 在加载前调用各系列 RegisterAll。
    /// </summary>
    public static class AreaEffectFactory
    {
        /// <summary>单地区效果构建器：直接改写 data 的 EffectDataList 等字段。</summary>
        public delegate void Builder(AreaCardData data);

        private static readonly Dictionary<string, Builder> _builders = new();

        /// <summary>注册一个地区的赢取触发构建器。重复注册以最新覆盖（幂等安全）。</summary>
        public static void Register(string uid, Builder b) => _builders[uid] = b;

        /// <summary>该地区的赢取触发是否已注册构建器（未注册＝无赢取触发，效果为空）。</summary>
        public static bool IsRegistered(string uid) => _builders.ContainsKey(uid);

        /// <summary>
        /// 幂等填充：为地区模板构建赢取触发效果（仅执行一次，避免共享 .tres 资源被重复 Clear/Add 污染）。
        /// 未注册的地区效果为空列表，不报错（与"空骨架/未实现卡"行为一致）。
        ///
        /// 【2026-11-13 与 `CardEffectFactory` 对齐】**查不到构建器时不得置 `_effectsInjected`**：
        /// 玩家卡那边正是因为"未注册也置位"，导致大厅卡组校验（早于 `AllEffects.RegisterAll()`）
        /// 把整库模板标成"已注入"，开局后全部效果消失（用户实测：双击『无可激活能力』）。
        /// 地区卡目前没有这条早于注册的加载点，但 W-1 已把地区加载收口到 `LoadAreaByPath`，
        /// 将来谁在大厅/构筑阶段摸到地区模板就是同一个坑，故一并守住。
        /// </summary>
        public static void EnsureEffects(AreaCardData data)
        {
            if (data == null) return;
            if (data._effectsInjected) return;

            // 空 UID（null/空串）视为未注册，跳过：避免 Dictionary.TryGetValue(null) 抛 ArgumentNullException。
            if (string.IsNullOrEmpty(data.UID))
            {
                data._effectsInjected = true;
                return;
            }

            // 注册表为空 ⇒ 调用点早于 `AreaEffects.RegisterAll()`；未注册 ⇒ 未实现/空骨架。
            // 两者都**不置位、不清表**：留给注册完成后的下一次调用，避免永久空效果。
            if (_builders.Count == 0) return;
            if (!_builders.TryGetValue(data.UID, out var b)) return;

            data.EffectDataList?.Clear();
            b(data);

            data._effectsInjected = true;
        }
    }
}
