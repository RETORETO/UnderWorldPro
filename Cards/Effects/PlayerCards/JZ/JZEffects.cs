namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// JZ 效果注册入口；制作状态以逐效果台账为准。
    /// 原语实现见 JZWM剩余原语两批实现，后续接线见 JZWM卡侧接线批1。
    /// </summary>
    public static class JZEffects
    {
        public static void RegisterAll()
        {
            JZ009_zhihuiguanxieergaiyousun_Effects.Register();
            JZ042_morizhongjianglin_Effects.Register();
            JZ014_shengxiawangtingchuanlingguan_Effects.Register();
            JZ051_wendige_Effects.Register();
            JZ017_yuehuadujiaoshou_Effects.Register();
            JZ020_qiurizhige_Effects.Register();
            JZ023_xueyanzhaojiren_Effects.Register();
            JZ027_hadashaaifuluode_Effects.Register();
            JZ036_xueji_Effects.Register();
            JZ056_wangzhezhiye_Effects.Register();
            JZ070_fulangxisike_Effects.Register();
            JZ071_tuyumenzhenzhizi_Effects.Register();
            JZ067_shiyi_Effects.Register();
            JZ063_shixiangshou_Effects.Register();
            JZ055_chuanqiluomu_Effects.Register();
            JZ033_shirixingmo_Effects.Register();
            JZ001_furuiyadi_Effects.Register();
            JZ035_siweiyanmie_Effects.Register();
            JZ025_kadinalieshazhe_Effects.Register();
            JZ006_shikonglangchao_Effects.Register();
            // 批 A：零新原语（纯关键词接线 / 进场·现身·死亡触发 / 检索展示入手 / 遏制 / 目标玩家牺牲）
            JZ008_xingyunxinren_Effects.Register();
            JZ012_tiexinlvban_Effects.Register();
            JZ022_anyeyoulvezhe_Effects.Register();
            JZ031_pojianzhemijiaoxianren_Effects.Register();
            JZ047_leiniao_Effects.Register();
            JZ054_atamasifengxianyishi_Effects.Register();
            JZ058_emengcanxiang_Effects.Register();
            JZ059_hairenjibianti_Effects.Register();
            JZ061_anyefangke_Effects.Register();
            JZ074_yiwaishigu_Effects.Register();

            // 定义原语批（2026-11-10）：JZ005 是「闪烁」的定义卡，动作原语 `ActionVerb.Flicker`
            JZ005_shanshuo_Effects.Register();

            // 批 B1（2026-11-10）：纹身附属族——四条"持续授予宿主 + 行动牺牲"的同构卡
            // （本批新增持续前提 `PrereqKind.FirstPlayerMark`，见 JZ021）
            JZ021_xianzizhiyiciqing_Effects.Register();
            JZ039_emociqing_Effects.Register();

            // 批 B3（2026-11-10 续）：鸣钟教派·毁灭地区组
            // （本批新增动词 `DestroyAll`、`SacrificeChoice` 的"另一个"写法、谓词「目标具有标志」）
            JZ034_zhujiyizipapaluote_Effects.Register();   // ① 领袖 + 进场牺牲→毁灭本地区（② 缺触发地区目标，未写）
            JZ037_zhongyan_Effects.Register();             // ActionVerb.DestroyAll + 毁灭所有地区

            // 批 B2（2026-11-10 续）：国家机构·城市警察组
            // （「只能打出在城市地区」＝`PlayAreaSubCategory`；JZ043 用谓词「目标具有标志」做二选一分支）
            JZ043_wuzhuangshimin_Effects.Register();
            JZ044_luoshanjixunjing_Effects.Register();

            // 批 B4（2026-11-10 续）：方碑序列·死亡组（首张）
            JZ060_shikongsuzhu_Effects.Register();         // 死亡触发 → GenerateToken（死亡地快照）

            // 单卡（2026-11-10 续）：闪烁的首个真实消费者 + 双目标（角色 + 地区）移动
            JZ003_xuexiaoxinshi_Effects.Register();        // 旁观进场触发 + 可选支付 → Flicker
            JZ019_akadiyazhiqiao_Effects.Register();       // 动作级条件「目标具有类别」

            // 批 B5（2026-11-10 续）：仙灵 / 王廷组 —— 本批新增持续前提 `PrereqKind.CouncilOrganization`
            //（秘社组织名）与条件谓词「秘社组织」
            JZ015_xianwangaobolong_Effects.Register();     // 盛夏王廷减费 + 凛冬王廷仙灵死亡抓牌

            // 批 B4（2026-11-10 续）：方碑序列 —— 现身检索进墓
            JZ050_muxueshishigui_Effects.Register();       // 现身触发：Search{领域:死亡 → 墓地}

            // 批 B3（2026-11-10 续）：鸣钟教派 —— 本批新增持续前提 `PrereqKind.SelfAreaDestroyed`
            JZ032_diankuangdexianzhi_Effects.Register();   // ① 已毁灭地区 → 黑星×2 + 声望（② 缺"墓地取牌结附地区"，未写）

            // 批 C（2026-11-10 续·跨机制族）：本批补 3 个原语——
            //  · `KeywordEffects.Slow()` ＋ `SlowKeywordRule`（迟缓＝横置进场，唯一收口 `ZoneManager.MoveToArea`）；
            //  · `PrereqKind.AreaHasOtherFriendlySubCategory`（本地区有其他本方某类角色 → 布尔开关）；
            //  · `SacrificeChoice` 的 `Args[1]="对手"`（显式取"来源控制者的对手"，不读残留的 `_currentTargetPlayerId`）。
            JZ049_panshanxingshi_Effects.Register();       // 迟缓的首张消费者 + 磨牌
            JZ048_jietoujiefei_Effects.Register();         // 持续前提：本地区有其他本方罪犯
            JZ024_kadinazhuijiren_Effects.Register();      // 现身触发：对手手牌≤3 → 该对手牺牲本地区角色
            JZ064_youlingjing_Effects.Register();          // 灵体 + 两个入口（进场旁观 / 被封印）→ 牌库底进手
            JZ041_shuaibaizhihuan_Effects.Register();      // 结附：宿主受伤 → 额外 1 点创伤
            JZ053_shiwushulamizi_Effects.Register();       // ① 墓地【死】角色牌 → 手牌（② 缺"离开墓地"事件，未写）
            JZ062_huanjingzhijian_Effects.Register();      // 不能移动 + 检索封印自身
            JZ075_qunzhongxiesidili_Effects.Register();    // 结附城市地区：未横置则略过调查对抗

            // 批 D（2026-11-10 续）：纹身族补全 + 调查对抗旁观
            JZ013_mimengqiezei_Effects.Register();         // 新谓词「敌方赢得本地区调查对抗」（本批新增）
            JZ029_ruichijinghuan_Effects.Register();       // 非资产 + 结附本方秘社 + 进场弃牌（③ 缺"旁观者看别人现身"，未写）
            JZ057_kulouwenshen_Effects.Register();         // 结附：+1防御 & 追加两个类别；牺牲不死生物磨两张，牺牲的是骷髅则可选抓一张
            JZ076_datiangouwenshen_Effects.Register();     // 结附：护卫1 & 追加罪犯（③ 牺牲罪犯 ⇒ 在所牺牲角色所在地区放本方标志）

            // 批 D 续（2026-11-10）：检索封印自身的同构卡（与 JZ062② 同一写法，只是筛子不同）
            JZ002_ximusijiaoshou_Effects.Register();       // 进场：Search{子类别:空间 → 封印自身}

            // 批 E（2026-11-11）：结附地区的机动/标志族
            JZ004_chuansongmen_Effects.Register();         // 结附地区：横置 → 本地区本方角色/暗藏者移到另一个地区
            JZ011_xingyuntujiao_Effects.Register();        // 结附本方角色：牺牲本卡 → 宿主屏障至回合结束 + 预测1
            JZ040_shiketougu_Effects.Register();           // 结附地区：牺牲本卡 → 放时间标志，目标所在地区满4个则毁灭
            JZ045_jingyongzhishengji_Effects.Register();   // 公开/机动/城市打出 + 进场"选择一项"（模式分支）
            JZ046_biantongdiao_Effects.Register();         // 结附地区：检视本地区暗藏者，正面是罪犯则横置＋锁定标志
            JZ030_moshilunzhe_Effects.Register();          // 公开/时间标志1 + 死亡触发按「卡上标志」预测X

            // 批 H（2026-11-11）：⑯ 动态防御力 ＋ 转变后重注册新面
            JZ065_gelitehehansaier_Effects.Register();      // 封印满 3 张 → 转变（状态触发）
            ZHJZ065_gelitehehansaier_Effects.Register();    // 转变面：防御力＝封印牌数 + 准备步骤全地区非灵体创伤
            JZ018_dongjiangjun_Effects.Register();          // 屏障/机动 + 防御力＝本方仙灵数 + 每仙灵黑刀黑星
            JZ073_daozushen_Effects.Register();             // 公开/不能移动/结附地区 + 防御力＝所结附地区本方标志数

            // 批 J（2026-11-11）：纯既有原语，零新机制
            JZ007_zhoufagujuan_Effects.Register();          // 附属：行动1横置 → 预测1（①②缺通道，未写）
            JZ010_bolao_Effects.Register();                 // 创伤袭击1（②缺"因本卡袭击致死"判据，未写）

            // 批 K（2026-11-11）：**前缀行专项**——9 张卡的"前缀"各行，全部走既有 KeywordEffects 工厂
            // （零新原语、零引擎改动；每张卡的后半段触发各行另行评估，缺口写在各自文件的注释里）
            JZ016_xianhoutaitanniya_Effects.Register();     // 领袖 + 灵体（②③缺前提/时机，未写）
            JZ026_xiuzhongduwu_Effects.Register();          // 隐匿 + 不能被装备结附
            JZ028_huowateaifuluode_Effects.Register();      // 领袖 + 袭击2（②缺"牌库顶N张"范围，未写）
            JZ038_yishidiaoxiang_Effects.Register();        // 结附于本方秘社（②缺"额外触发一次"通道）
            JZ052_daweiqiermaihamude_Effects.Register();    // 领袖（②③缺单侧封锁/墓地打出授予）
            JZ066_chenmiandehailatemiwosen_Effects.Register(); // 屏障（②③④缺通道）
            JZ068_qianxingfujizhe_Effects.Register();       // 隐匿 + 非资产（③缺"被检视"时机）
            JZ069_shikongderenchao_Effects.Register();      // 公开 + 非资产（③缺"本地区"取值表达式）
            JZ072_daoheshenshetongzi_Effects.Register();    // 公开 + 不能移动 + 护卫1 + 结附地区（④⑤缺通道）
        }
    }
}
