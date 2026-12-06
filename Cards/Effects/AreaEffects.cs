namespace Cards.Effects
{
    /// <summary>
    /// 地区卡"赢取触发"效果统一注册入口（聚合各系列地区卡注册类）。
    /// 由 GameInitializer.InitializeAll 在加载地区之前调用（与 AllEffects.RegisterAll 并列）。
    /// </summary>
    public static class AreaEffects
    {
        public static void RegisterAll()
        {
            Cards.Effects.AreaCards.DQ007_qieernuobeili_Effects.RegisterAll();
            Cards.Effects.AreaCards.DQ003_jingdu_Effects.RegisterAll();
            Cards.Effects.AreaCards.DQ005_mosike_Effects.RegisterAll();
            Cards.Effects.AreaCards.DQ024_bali_Effects.RegisterAll();
            Cards.Effects.AreaCards.DQ013_ailibosishan_Effects.RegisterAll();
            Cards.Effects.AreaCards.DQ026_hangzhou_Effects.RegisterAll();
            Cards.Effects.AreaCards.DQ012_wulingyuan_Effects.RegisterAll();
            Cards.Effects.AreaCards.DQ001_chenmodefeixu_Effects.RegisterAll();
            Cards.Effects.AreaCards.DQ021_moerben_Effects.RegisterAll();
            Cards.Effects.AreaCards.DQ027_shiluodeshenmiao_Effects.RegisterAll();
            Cards.Effects.AreaCards.DQ028_zhangtan_Effects.RegisterAll();
            // 【地区卡批次2·2026-11-02】13 张（DQ015 亚伯拉罕湖需"地区进场"时机、DQ029 华盛顿需手中放牌进场的
            // 免费打出通道，均按用户口径暂缓）。
            Cards.Effects.AreaCards.DQ002_fuluolunsa_Effects.RegisterAll();
            Cards.Effects.AreaCards.DQ004_lundun_Effects.RegisterAll();
            Cards.Effects.AreaCards.DQ006_niuyue_Effects.RegisterAll();
            Cards.Effects.AreaCards.DQ008_shanghai_Effects.RegisterAll();
            Cards.Effects.AreaCards.DQ009_sizhezhicheng_Effects.RegisterAll();
            Cards.Effects.AreaCards.DQ010_xianggang_Effects.RegisterAll();
            Cards.Effects.AreaCards.DQ011_lasiweijiasi_Effects.RegisterAll();
            Cards.Effects.AreaCards.DQ017_liedibadelanzi_Effects.RegisterAll();
            Cards.Effects.AreaCards.DQ019_mengzhihuilang_Effects.RegisterAll();
            Cards.Effects.AreaCards.DQ020_luoshanji_Effects.RegisterAll();
            Cards.Effects.AreaCards.DQ022_jitiqianyishizhihai_Effects.RegisterAll();
            Cards.Effects.AreaCards.DQ023_basailuona_Effects.RegisterAll();
            Cards.Effects.AreaCards.DQ025_riyuetan_Effects.RegisterAll();
            // 【地区卡批次3·2026-11-02】持续/行动能力（DQ015 亚伯拉罕湖需"地区进场"时机，仍暂缓）。
            Cards.Effects.AreaCards.DQ016_luoshanji_Effects.RegisterAll();
            Cards.Effects.AreaCards.DQ018_jiazhouyihaogonglu_Effects.RegisterAll();
            Cards.Effects.AreaCards.DQ029_huashengdunDC_Effects.RegisterAll();
            // 【地区卡批次4·2026-11】地区**行动能力**（双击地区发动，EffectTiming.AreaActivated）。
            // DQ014 古城瓦莱塔 / DQ019 梦之回廊 —— 两条卡文同款「行动1，横置一个位于本地区的角色：进行一次隐秘对抗」。
            Cards.Effects.AreaCards.DQ014_guchengwalaita_Effects.RegisterAll();
            // 后续新增地区卡赢取触发在此追加一行。
        }
    }
}
