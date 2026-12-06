namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM 系列（帷幕）效果统一注册入口。
    /// 幂等安全：`CardEffectFactory.Register` 以最新覆盖，重复调用无副作用。
    ///
    /// 分工（见 `文档/进度与核查/WM并行制作约定.md`）：
    ///  · **原语层**（`Script/Manager`、`Script/Data`、`Script/Enums`）由机制侧独占，本目录只**消费**；
    ///  · 本目录一卡一文件，`Register()` 纯声明，不在 `Build()` 里写 if。
    ///
    /// 当前已落地：批 A（4 张）、批 B（15 张）、批 D（20 张），均见 `效果台账/玩家卡-WM.md`。
    /// 本批已结案的两条历史疑问：
    ///  · WM008 扭曲命运 —— 原先记「`TargetSpec.Filter` 对 `StackCard` 不生效」，实为**误判**：
    ///    `TargetZonePool` 第 141 行对**所有**大类（含 `StackCard`）都消费 `spec.Filter`，
    ///    语法复用 `DeckSearchFilter`（`类别:`/`子类别:`/`费用<=N`/`关键字:`/`组织:`/`卡名:`，未知字段 fail-closed）
    ///    ⇒ 已按 `Filter = "类别:事务"` 落地。
    ///  · WM088 现场调查 —— 「抓两张 ＋ **可以**放置**或**移除一个【暴露】」的"可选二选一"仍缺口径：
    ///    `Modes` 是 EffectData 级、与 `Actions` 不并存，且**没有放弃项**（一旦进入模态必须选一项）⇒ 仍阻塞。
    /// </summary>
    public static class WMEffects
    {
        public static void RegisterAll()
        {
            WM085_maoshidezhaohuan_Effects.Register();
            WM076_wodi_Effects.Register();
            WM065_guibianjia_Effects.Register();
            WM093_weimuzhihou_Effects.Register();
            // 批 A①：关键词（含【暴露】前缀前提）／进场触发／激活检索／潜伏+移动／单动词隐秘对抗
            WM002_lianhuiguanchayuan_Effects.Register();
            WM003_qianjimiaoli_Effects.Register();
            WM062_paolu_Effects.Register();
            WM083_yinmiduikang_Effects.Register();

            // 批 B①（2026-11-09，10 张）：附属持续授予／秘社标志族／传闻／跨动作取值
            WM020_aodexiusiExingwaiguge_Effects.Register();
            WM021_miwenjiluguan_Effects.Register();
            WM028_manniudeyinyingtingtang_Effects.Register();
            WM033_zhonglouguaike_Effects.Register();
            WM038_xintulaoyin_Effects.Register();
            WM039_PSCjingshenfenxishi_Effects.Register();
            WM042_xinwenguankong_Effects.Register();
            WM052_yinju_Effects.Register();
            WM063_heishi_Effects.Register();
            WM072_xushifanzhuan_Effects.Register();
            WM097_shuaibianjishiqi_Effects.Register();

            // 批 B②（2026-11-09，5 张）：光环类别授予／可选支付分支／双向隐秘对抗／进入地区触发
            WM019_huoliyazhi_Effects.Register();
            WM035_andongnibuluoke_Effects.Register();
            WM057_xinxiqianke_Effects.Register();
            WM059_yuyetufu_Effects.Register();
            WM089_weijiezhimi_Effects.Register();

            // 批 D（2026-11-09，20 张）：前缀关键词族／群体消灭／终止堆叠／秘密计划＋可推进前置段
            //   关键词族（【隐秘】/【暴露】前缀一律走 PrereqSpec＝CouncilMark）
            WM006_alansituomanv30_Effects.Register();
            WM012_haoyuegezhe_Effects.Register();
            WM016_genzong_Effects.Register();
            WM017_peng_Effects.Register();
            WM025_angelamanniu_Effects.Register();
            WM027_yinyingzhidao_Effects.Register();     // 道途（至多一个）／赢隐秘对抗封印敌方牌库顶牌
            WM031_lingnveemo_Effects.Register();
            WM032_niuqudebudaozhe_Effects.Register();   // 批K：有条件隐秘 +3（已毁灭/计分区）＋赢得隐抗逐毁灭地区放标志
            WM034_xiaoshidewuerde_Effects.Register();
            WM041_aerfaxiansheng_Effects.Register();
            WM050_gaowenkaersen_Effects.Register();
            WM066_yuanchumuzhebeilasikesi_Effects.Register();
            WM070_siqi_Effects.Register();
            WM071_beilandanna_Effects.Register();
            WM073_shenyuandehuhuan_Effects.Register();
            WM078_mixueliequan_Effects.Register();
            WM079_zhangjiao_Effects.Register();        // 混乱／准备步骤检索无知路人／跨地区参与势力对抗
            WM094_linshizhihuibu_Effects.Register();   // 行动X放置锁定标志／现身按锁定标志收税否则终止
            WM082_luodandemilu_Effects.Register();
            WM084_mingyunwuchang_Effects.Register();   // 每位玩家各选一项或多项（三项依次问是否＋第三项取目标）
            WM087_gaoyangzhixue_Effects.Register();
            //   效果族
            WM004_xiangweizhuanhuashi_Effects.Register();   // 隐秘后闪烁／快速行动2 闪烁／快速行动弃牌回手
            WM005_jiangongshijie_Effects.Register();
            WM008_niuqumingyun_Effects.Register();
            WM009_chenguichen_Effects.Register();
            //   秘密计划族（前置段＝卡数据：SecretPlan／SecretPlanNeedsCovertMark／CanAdvance）
            WM010_jihuasaergongzhidi_Effects.Register();
            WM045_jihuaxinzhixu_Effects.Register();
            WM046_jihuatianyan_Effects.Register();
            WM047_jihuabeiaowufu_Effects.Register();
            WM092_jihuashenmixueyanjiu_Effects.Register();

            // 批 F（2026-11-11，整卡新建）：WM037 戴森的计谋
            WM037_daisendejimou_Effects.Register();

            // 批 E（2026-11-09，6 张）：⚠ 本批多张是"部分落地"——缺原语的那几条以 `⛔` 注释留在卡文件里，
            //   台账与 `原语需求-WM.md` §12.10 逐条写明"缺什么"，**不写近似实现**。
            WM053_xueshujiaoliuhuiyi_Effects.Register();   // 隐秘值(有条件)＋非资产；抓至四张 ⛔
            WM056_zangwufanzi_Effects.Register();          // 相邻地区势力标志搬移（完整）
            WM061_tuguitu_Effects.Register();              // 隐秘+2／非资产／双方各磨五；"本次对抗后磨一" ⛔
            WM064_jumangwenshen_Effects.Register();        // 结附＋持续授予；"暗藏者正面子类别" ⛔
            WM075_diliugan_Effects.Register();             // 隐秘+4／非资产／传闻／结附落点；宿主二选一 ⛔
            WM088_xianchangdiaocha_Effects.Register();     // 非资产／抓二＋可选放或移【暴露】（Modes）
            WM091_guandingbaoping_Effects.Register();      // 结附本方秘社；两条搬标志 ⛔

            // 批 I（2026-11-17，4 张整卡新建）：WM001／WM011／WM036／WM043
            WM001_cuxinxuesheng_Effects.Register();        // 公开／隐秘后黄资产预测1／进场抓一弃一
            WM011_yataiqutouzibuzhuguan_Effects.Register();// 迟缓／快速行动横置获 1 临时费用
            WM036_jinguijin_Effects.Register();            // 非资产／计时者放时间标志／每位玩家牺牲一个角色
            WM043_jingzhundaji_Effects.Register();         // 哨兵放锁定标志／快速行动二选一（放／消灭）

            // 批 J（2026-11-17，⛔ 复核后解阻塞）：WM010-5 墓地触发回手 + WM069 整卡（隐秘后封印自身）
            WM010_jihuasaergongzhidi_Effects.Register();   // 已含 ⑤ 墓地触发（批 J 追加）
            WM069_rudongdezaihuo_Effects.Register();       // 灵体／赢得隐抗封印自身／被封印时压制角色宿主

            // 批 L（2026-11-17，整卡新建 6 张）：关键词＋转变＋隐秘对抗
            WM022_yinyingzhizi_Effects.Register();         // 现身强制隐抗／每回合首次赢隐抗对手弃一张
            WM023_jinzhidezhenzhu_Effects.Register();      // 【暴露】公开＋迟缓／行动1 从手牌放置法师或吸血鬼角色
            WM048_lindongzhifengyingdila_Effects.Register();   // 【隐秘】声望／快速行动1 转变
            ZHWM048_lindongzhifengyingdila_Effects.Register(); // 【隐秘】机动／快速行动1 转变
            WM026_guniweier_Effects.Register();
            ZHWM026_guniweier_Effects.Register();          // 灵体／准备步骤敌方手牌≤3 则转变
            WM049_dengtakanhuren_Effects.Register();       // 【暴露】公开／现身隐抗+1／准备步骤三隐秘入计分区

            // 批 M（2026-11-17）：事务卡与检索
            WM007_tianguozhihuo_Effects.Register();        // 隐秘后横置目标角色／快速行动对已横置角色4伤害
            WM077_zhinangtuan_Effects.Register();          // 时间标志1／移除标志检索到牌库顶
            WM058_tanhuangdaoqiansi_Effects.Register();    // 现身移除本地区敌方势力标志

            // 批 N（2026-11-17）：关键词前提 ＋ 封印/自伤
            WM029_beixiepodezhengyao_Effects.Register();   // 公开（②③ 缺逐卡条件持续授予通道，⛔）
            WM040_xinlishenchaweiyuan_Effects.Register();  // 【暴露】公开／【暴露】机动（③④ ⛔）
            WM080_miyagelei_Effects.Register();            // 迟缓／快速行动横置封印／准备步骤自伤
            WM095_wuyediantai_Effects.Register();          // 传闻／结附本方秘社（② 牌区关键词授予 ⛔）

            // 批 O（2026-11-17）：公开前缀／邪教徒光环／秘社结附＋哨兵锁定／罪犯计数＋进场组合／地区光环
            WM013_zhihuichejiubao_Effects.Register();      // 公开／横置移动自身与本地区另一个本方角色（② 副名减费 ⛔）
            WM030_kuangrexinzhong_Effects.Register();      // 双【隐秘】则本方邪教徒获得［黑眼］（① 已毁灭地区逐卡 ⛔）
            WM044_qingbaofenxizhongxin_Effects.Register(); // 暗藏者迟缓／获胜检视／哨兵锁定
            WM060_duoqingdaliya_Effects.Register();        // 【暴露】公开／现身按其他本方罪犯放标志／进场抓弃遏制（③ 卡文截断）
            WM074_xiaojingfenchadehuayuan_Effects.Register(); // 结附地区＋本地区迟缓／行动1预测并放【暴露】

            // 批 P（2026-11-19）：额外费用乘算／非资产／秘社结附＋牺牲／【隐秘】创伤／封印宿主自判／资产区打出／结附角色与地区
            WM024_alamuteshashou_Effects.Register();       // 敌方【暴露】数×2 减费（② 袭击+致死归因 ⛔）
            WM051_menghuanpaoying_Effects.Register();      // 非资产（② 印刷费用动态上限＋封印到拥有者秘社 ⛔）
            WM055_walundingdechucunka_Effects.Register();  // 结附本方秘社／行动横置有【隐秘】则牺牲（② 结算后改封印 ⛔）
            WM067_jianmingtubianti_Effects.Register();     // 【隐秘】创伤1（② 隐秘框置空／③ 封印到角色 ⛔）
            WM068_youmingsheng_Effects.Register();         // 被封印在本卡上则本地区放势力标志 ×3/回合（② 三条件或 ⛔）
            WM086_gekongyuwu_Effects.Register();           // 操控超能力者则可从资产区打出（② 墓地装备回场另选宿主 ⛔）
            WM096_hupoqiulong_Effects.Register();          // 结附于目标角色（② 受结附者四禁 ⛔）
            WM098_kujing_Effects.Register();               // 结附于目标地区／敌方传闻牌改封印／离场时封印牌洗回拥有者牌库
            WM090_chayezhanbufa_Effects.Register();
            WM054_zongci_Effects.Register();
            WM015_shentanleimengdehamite_Effects.Register();

            // 批 Q（2026-11-30）：结附本方秘社＋墓地全局封锁
            WM018_zhenhunqu_Effects.Register();            // 结附本方秘社／墓地三禁（目标·行动·触发·进场）
            WM081_jingzhongligui_Effects.Register();       // 灵体／不能移动／墓地行动2（横置枯井）／行动创伤X
            WM014_zhixingbuteqianzu_Effects.Register();    // 执行部执行部或分数落后则 +1防御/杀伤1/撤回（② 战斗替代窗 ⛔）
        }
    }
}
