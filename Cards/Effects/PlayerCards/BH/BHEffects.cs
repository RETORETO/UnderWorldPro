namespace Cards.Effects.PlayerCards.BH
{
    /// <summary>
    /// BH（碧血）系列效果统一注册入口。
    /// 幂等安全：`CardEffectFactory.Register` 以最新覆盖，重复调用无副作用。
    /// </summary>
    public static class BHEffects
    {
        public static void RegisterAll()
        {
            BH032_jihuachuangshiji_Effects.Register();
        }
    }
}
