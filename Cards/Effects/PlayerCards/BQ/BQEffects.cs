namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ（变迁）系列效果统一注册入口。
    /// 制作状态以 `文档/进度与核查/效果台账/玩家卡-BQ.md` 为准；本文件负责将已实现的 BQ 玩家卡挂载到 `CardEffectFactory`。
    /// 幂等安全：`CardEffectFactory.Register` 以最新覆盖，重复调用无副作用。
    /// </summary>
    public static class BQEffects
    {
        public static void RegisterAll()
        {
            BQ001_naoyezhuanjia_Effects.Register();
            BQ002_minruidemaotouying_Effects.Register();
            BQ003_linghangyuan_Effects.Register();
            BQ004_qishoushejishi_Effects.Register();
            BQ005_duozhongmengjingmigong_Effects.Register();
            BQ006_mengjingsuzaoshi_Effects.Register();
            BQ010_duxinshu_Effects.Register();
            BQ011_cangyushencengyishi_Effects.Register();
            BQ012_shuijingzhanbu_Effects.Register();
            BQ013_zhaoxianleiting_Effects.Register();
            BQ014_xinlingtuopuxue_Effects.Register();
            BQ017_xingyekui_Effects.Register();
            BQ018_zhongxiahuanyan_Effects.Register();
            BQ020_yexun_Effects.Register();
            BQ021_huoquzhuangbei_Effects.Register();
            BQ022_hejinzhihu_Effects.Register();
            BQ027_xuechu_Effects.Register();
            BQ029_chilinjinwei_Effects.Register();
            BQ030_caidingguan_Effects.Register();
            BQ031_wuyuqianjun_Effects.Register();
            BQ032_yanhuisiyi_Effects.Register();
            BQ035_youmingqishi_Effects.Register();
            BQ036_feinikesi_Effects.Register();
            BQ037_chuancigongfuladesanshi_Effects.Register();
            BQ040_xianxue_Effects.Register();
            BQ042_maodunti_Effects.Register();
            BQ053_laokanshou_Effects.Register();
            BQ054_shaditezhongbing_Effects.Register();
            BQ061_zuanyanguzhidui_Effects.Register();
            BQ064_tiquyangben_Effects.Register();
            BQ068_yiluokuiyizujisi_Effects.Register();
            BQ072_luxianboshi_Effects.Register();
            BQ073_anning_Effects.Register();
            BQ074_binglitanjiu_Effects.Register();
            BQ075_binglihuayanshi_Effects.Register();
            BQ077_jinhaishirenyu_Effects.Register();
            BQ078_zhuanyeqingliyuan_Effects.Register();
            BQ080_huishouzhuanyuan_Effects.Register();
            BQ083_suomingkulou_Effects.Register();
            BQ084_zhanlixiongling_Effects.Register();
            BQ087_hequesehuangjinzhishe_Effects.Register();
            BQ089_shenghuagaizaoshoushu_Effects.Register();
            BQ090_taotairuozhe_Effects.Register();
            BQ091_feiqishourongsuo_Effects.Register();
            BQ093_yangbenchenlieshi_Effects.Register();
            BQ094_feigemabianliangshiyanshi_Effects.Register();
            BQ096_lieyanningfufeizhuola_Effects.Register();
            BQ097_huibai_Effects.Register();
            BQ102_xinliyinying_Effects.Register();
            BQ103_xueyuanlang_Effects.Register();
            BQ104_lietouguwen_Effects.Register();
            BQ105_jingsuanshiaiwa_Effects.Register();
            BQ108_shanhuo_Effects.Register();
            BQ110_M16buqiang_Effects.Register();
        }
    }
}
