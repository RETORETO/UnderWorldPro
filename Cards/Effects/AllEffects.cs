namespace Cards.Effects
{
    /// <summary>
    /// 全卡效果统一注册入口。
    /// 正式发布 / 全量测试时调用 RegisterAll() 一次性注册所有系列的效果。
    /// 按扩展包迭代时，可只调用目标系列（如 Cards.Effects.PlayerCards.JC.JCEffects.RegisterAll()），
    /// 而非本类，以减少当前编译/注册范围。
    /// 幂等安全：CardEffectFactory.Register 以最新覆盖，重复调用无副作用。
    /// </summary>
    public static class AllEffects
    {
        public static void RegisterAll()
        {
            Cards.Effects.PlayerCards.JC.JCEffects.RegisterAll();
            Cards.Effects.PlayerCards.XG.XGEffects.RegisterAll();
            Cards.Effects.PlayerCards.XQ.XQEffects.RegisterAll();
            Cards.Effects.PlayerCards.LC.LCEffects.RegisterAll();
            Cards.Effects.PlayerCards.JZ.JZEffects.RegisterAll();
            Cards.Effects.PlayerCards.WM.WMEffects.RegisterAll();
            // 【后续卡包·2026-11-15】TK（指示物模板卡）与 CQ 首批
            Cards.Effects.PlayerCards.TK.TKEffects.RegisterAll();
            Cards.Effects.PlayerCards.CQ.CQEffects.RegisterAll();
            // 【NP25·2026-11-20 / B0B1·2026-12-06】BH（碧血）与 BQ（变迁）系列首批接线。
            Cards.Effects.PlayerCards.BH.BHEffects.RegisterAll();
            Cards.Effects.PlayerCards.BQ.BQEffects.RegisterAll();
            // 后续新增系列在此追加一行。

            // 【赢取地区触发·2026-11】地区卡的赢取触发效果构建器（必须在 WorldDeckManager 加载地区之前注册）。
            Cards.Effects.AreaEffects.RegisterAll();
        }
    }
}
