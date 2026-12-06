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
            BH001_xunilangyouzhe_Effects.Register();
            BH002_tiancaimagelite_Effects.Register();
            BH003_magelitedenengliangguanzhu_Effects.Register();
            BH004_huanmieshizhi_Effects.Register();
            BH006_shuijingqiu_Effects.Register();
            BH007_quanjishou_Effects.Register();
            BH008_zhuizonggaoshou_Effects.Register();
            BH009_xianqinshiren_Effects.Register();
            BH013_xingyedejueyi_Effects.Register();
            BH032_jihuachuangshiji_Effects.Register();
            BH045_zousichuan_Effects.Register();
            BH047_shimianzhenghuanzhehuzhuzu_Effects.Register();
            BH052_toulanghuishuang_Effects.Register();
        }
    }
}
