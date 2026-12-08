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
            BH005_jihuaxunidaoshi_Effects.Register();
            BH006_shuijingqiu_Effects.Register();
            BH007_quanjishou_Effects.Register();
            BH008_zhuizonggaoshou_Effects.Register();
            BH009_xianqinshiren_Effects.Register();
            BH010_moqidadang_Effects.Register();
            BH011_kuimilingnengzhe_Effects.Register();
            BH012_yebanyuangong_Effects.Register();
            BH013_xingyedejueyi_Effects.Register();
            BH014_budongmingwangwenshen_Effects.Register();
            BH015_yexinxuetu_Effects.Register();
            BH016_duoluoshenfu_Effects.Register();
            BH017_mixuezhe_Effects.Register();
            BH018_yihuaegui_Effects.Register();
            BH019_youyingshaonvadaier_Effects.Register();
            BH020_jihuabishimiyue_Effects.Register();
            BH022_xiuzhengzhetijia_Effects.Register();
            BH023_yuguolaolunsi_Effects.Register();
            BH021_fatiao_Effects.Register();
            BH024_yuguodeshijianliu_Effects.Register();
            BH025_zhudingdeweixian_Effects.Register();
            BH026_yuguodesushizhuangzhi_Effects.Register();
            BH027_juejuedeshiguan_Effects.Register();
            BH028_shujuqiequzhe_Effects.Register();
            BH029_yitizhiyuanzu_Effects.Register();
            BH030_yinjiucizhi_Effects.Register();
            BH031_shuixiazuoye_Effects.Register();
            BH032_jihuachuangshiji_Effects.Register();
            BH033_wuzhongguankongzhongxin_Effects.Register();
            BH034_siweitongbuyi_Effects.Register();
            BH035_kanhuhalahelindewudougan_Effects.Register();
            BH036_saiyilazhebizhe_Effects.Register();
            BH037_saiyiladeyunshifengbao_Effects.Register();
            BH038_sangeyuanwang_Effects.Register();
            BH039_yunhepandeliulanger_Effects.Register();
            BH040_xihanukehuanlingzhe_Effects.Register();
            BH041_tubianshishigui_Effects.Register();
            BH042_weilianfufu_Effects.Register();
            BH043_diyage_Effects.Register();
            BH044_mianyitiyangben_Effects.Register();
            BH045_zousichuan_Effects.Register();
            BH046_sixushuimu_Effects.Register();
            BH047_shimianzhenghuanzhehuzhuzu_Effects.Register();
            BH048_sangdiyamutunyiguai_Effects.Register();
            BH049_mitulaozhe_Effects.Register();
            BH050_modengnvlang_Effects.Register();
            BH051_yuanchulieyanzengli_Effects.Register();
            BH052_toulanghuishuang_Effects.Register();
            BH053_chenguangxiwei_Effects.Register();
            BH054_adaierdejiushu_Effects.Register();
            BH055_minglichang_Effects.Register();
            BH056_jiuchanjiegou_Effects.Register();
            BH057_yuangusudi_Effects.Register();
            BH058_huangjiaojiayouzhan_Effects.Register();
            BH059_peideluodecangshenchu_Effects.Register();
        }
    }
}
