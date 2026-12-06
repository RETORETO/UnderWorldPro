namespace Cards.Effects.PlayerCards.XG
{
    /// <summary>
    /// XG 系列效果统一注册入口。
    /// 幂等安全：CardEffectFactory.Register 以最新覆盖，重复调用无副作用。
    /// </summary>
    public static class XGEffects
    {
        public static void RegisterAll()
        {
            XG001_yinyaotanqiuzhe_Effects.Register();
            XG002_wuxiadesuofeiya_Effects.Register();
            XG003_aliadeniedemozhou_Effects.Register();
            XG004_zhanduanyinguo_Effects.Register();
            XG005_demositinidemofalifang_Effects.Register();
            XG006_cioushicanpianyiwu_Effects.Register();
            XG007_yuxianqie_Effects.Register();
            XG008_shayijinran_Effects.Register();
            XG009_disiqiansanbaiershicichangshi_Effects.Register();
            XG010_lingdixunchashi_Effects.Register();
            XG011_yinhunshushi_Effects.Register();
            XG012_shouxingbianhua_Effects.Register();
            XG013_malilindeboge_Effects.Register();
            XG014_xiumiezhe_Effects.Register();
            XG015_wuyonghaiguai_Effects.Register();
            XG016_jishirendaisenpazuo_Effects.Register();
            XG017_zhuanjiayantaohui_Effects.Register();
            XG018_oumigaxiaojie_Effects.Register();
            XG019_qianghuotanpan_Effects.Register();
            XG020_jinling_Effects.Register();
            XG021_jihuahuanyingyingxiong_Effects.Register();
            XG022_matutapadukeni_Effects.Register();
            XG023_abaiduosidewange_Effects.Register();
            XG024_jijingdeshangu_Effects.Register();
            XG025_changgui_Effects.Register();
            XG026_kanchangdashou_Effects.Register();
            XG027_hanlangdeyuanling_Effects.Register();
            XG028_weijinpinlinshishourongsuo_Effects.Register();
            XG029_xiriyinying_Effects.Register();
            XG030_qiaozhipazuohuanxiangdashi_Effects.Register();
            XG031_mizhicuimilakuiya_Effects.Register();
            XG032_beilandannadefuchu_Effects.Register();
            XG033_jingshenzhemo_Effects.Register();
            XG034_xuezhongyunsheng_Effects.Register();
            XG035_tongkudezhuanbian_Effects.Register();
            XG036_baoliudilieren_Effects.Register();
            XG037_meizhimixieer_Effects.Register();
            XG038_mianyinmaogaoxing_Effects.Register();
            XG039_zhuchanggeshou_Effects.Register();
            XG040_haixiao_Effects.Register();
            XG041_yushiqingling_Effects.Register();
            XG042_lianhuanbaozha_Effects.Register();
            XG043_anyemimou_Effects.Register();
            XG044_jielei_Effects.Register();
            XG045_toubantoutiao_Effects.Register();
            XG046_xingguangjulebu_Effects.Register();
            XG047_shishuizhenghouqun_Effects.Register();
            XG048_tielongquanjisaichang_Effects.Register();
        }
    }
}
