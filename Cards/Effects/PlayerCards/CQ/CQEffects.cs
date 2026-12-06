namespace Cards.Effects.PlayerCards.CQ
{
    /// <summary>
    /// CQ（后续卡包）系列效果注册入口。
    ///
    /// 制作状态以 `文档/进度与核查/效果台账/玩家卡-CQ.md` 为准；本文件只负责"把已实现的卡挂上"。
    /// 数据完整（CQ 不需要像 TK 那样修类别）。
    ///
    /// 已在册：
    ///  · CQ001 导灵员裴恩熙 —— 光环子类别并集（NP02-C）＋ 前提"操控某子类别角色"（NP37-B）
    ///  · CQ016 前线士官 —— 公开 / 进场触发放锁定标志 / 快速行动检索放进场
    ///  · CQ017 绍朗中尉 —— 公开 / 护卫1 / 光环按**颜色**筛选（NP02-D）/ 搜索进场
    ///  · CQ019 达摩克里斯之剑 —— 结附秘社 / 秘社名谓词 / 充能标志作为代价的 X 伤害
    ///  · CQ020 湖中夫人 —— 非资产 / 【隐秘】传闻 / **卡自身条件减费**（NP06-B 方案 A）
    ///    （④「行动0 三选一图标标志」暂缓：激活能力的模式选择无通道，见工单 NP02-E）
    ///  · CQ002 本杰明·富兰克林 —— 打出法术牌→对目标角色 1 伤害（①牌库顶 4/8 张受限检索缺原语，见 NP41）
    ///  · CQ006 麦布女王 —— 非资产 / 领袖 / 仙灵光环 / 法术与隐秘对抗胜利→生成仙灵斗士
    ///  · CQ011 暴乱煽动者 —— 进场触发生成邪教徒角色指示物
    ///  · CQ023 断钢剑 —— 屏障 / 结附本方人类 / 授予宿主［黑刀］［黑星］+1防御与领袖
    ///    （③「额外放置相同类别标志」缺"本次标志"通道，见工单 NP40）
    ///  · CQ026 暮天使莉芮尔 —— 非资产 / 墓地≥7 自获［黑眼］［黑刀］
    ///    （③「一张或更多」批次语义未实现，并入 NP09）
    ///  · CQ037 尼古拉斯·勒梅大师 —— 【隐秘】领袖/传闻（NP42 后补齐）/ 进场隐秘对抗+4 / 赢对抗→生成炼金巨像
    ///  · CQ025 伥虎 —— 【隐秘】灵体 / 进场隐秘对抗+2（展示牌限"诅咒"，NP45）/
    ///    本地区敌方角色死亡→检索伥鬼并封印于自身（NP44 新谓词）
    ///  · CQ030 疯狂之影刹奇拉 —— 非资产 / 【隐秘】灵体 / 【隐秘】屏障
    ///    （「敌方暗藏者不能付费翻面」见 NP43）
    ///  · CQ034 灵能海豚基森 —— 非资产 / 【隐秘】传闻 / 现身对抗+2 / 准备步骤检视敌方手牌与牌库顶
    ///  · CQ009 依莲娜·弗朗索瓦 —— 现身隐秘对抗+3（展示牌限"吸血鬼/法师/魔宠"，NP45）
    ///    （②"本回合曾赢"记账见 NP47）
    ///  · CQ027 骨根灵主 —— 混乱 / 不能移动
    ///    （【暴露】非资产 待裁定 A7；准备步骤"墓地→牌库底"见 NP51；墓地行动的牺牲代价见 NP48）
    ///  · CQ032 巡游的里戈莱托 —— 传闻 / 进场隐秘对抗+2（展示牌限"梦魇"）
    ///    （③墓地取牌封印＋夺控见 NP49）
    ///  · CQ036 防暴构装体，八 —— 打出法术牌/赢隐秘对抗 → 自身放［黑刀］标志
    ///    （末句群体横置见 NP50；秘社限定见 NP52）
    ///  · CQ018 任秋雨 —— 隐秘对抗后放锁定标志（哨兵限定，同 WM043①）/ 进场对本地区全体敌方
    ///    角色与暗藏者各放一个 / 带锁定标志的敌方离场或死亡时抓一张（NP67 新字段 `EventCardHasCounter`）
    ///  · CQ038 天之丛云 —— 非资产 / 结附人类角色 / 授予宿主［黑刀］［黑星］与声望 /
    ///    宿主离场或死亡时回手并按秘社【隐秘】抓一张
    ///  · CQ005 换生灵马克西姆 —— 隐秘 +4（数据字段）/ **行动2 成为目标角色的复制品**
    ///    （CQ-F01·2026-11-30 用户裁定：只改实例、不改模板；复制目标模板的效果/能力图标/子类别/领域/副卡名，
    ///     卡名与编号保留自己，标志等动态属性不复制；复制后仍保留本能力，离场回印刷面）
    ///  · CQ028 咒欲之门 —— 选两项可重复（NP02-E，2026-11-21）
    ///  · CQ029 妖僧拉斯普京 —— 【隐秘】声望/传闻 / **忠诚替代（NP72，1:1 点数替代）** /
    ///    旁观本方独有角色进场 → 自身与该角色获得屏障
    ///    ⚠ ③④ 的对象判定读 `UniqueField`，该字段全库仅 JC 31/135 回填（CQ 0/39）
    ///  · CQ033 血肉之屋 —— 准备步骤每位玩家各封印一个自己的角色或附属（NP73：EachPlayerPick
    ///    新增「封印」处置 ＋ `含附属;排除自身`）/ 结束步骤隐秘占优且其上 ≥7 张封印 → **赢得本地区**
    ///    （NP74：`ActionVerb.Win` 走完整赢取流程，含结算期排队）
    /// </summary>
    public static class CQEffects
    {
        public static void RegisterAll()
        {
            CQ001_daolingyuanpeienxi_Effects.Register();
            CQ005_huanshenglingmakeximu_Effects.Register();   // 【CQ-F01·2026-11-30】行动2 成为目标角色的复制品
            CQ009_yiliannafulangsuowa_Effects.Register();
            CQ027_gugenlingzhu_Effects.Register();
            CQ032_xunyoudeligelaituo_Effects.Register();
            CQ036_fangbaogouzhuangtiba_Effects.Register();
            CQ002_benjiemingfulankelin_Effects.Register();
            CQ006_maibunvwang_Effects.Register();
            CQ011_baoluanshandongzhe_Effects.Register();
            CQ016_qianxianshiguan_Effects.Register();
            CQ017_shaolangzhongwei_Effects.Register();
            CQ019_damokelisizhijian_Effects.Register();
            CQ020_huzhongfuren_Effects.Register();
            CQ023_duangangjian_Effects.Register();
            CQ025_changhu_Effects.Register();
            CQ026_mutianshiliruier_Effects.Register();
            CQ030_fengkuangzhiyingshaqila_Effects.Register();
            CQ034_lingnenghaitunjisen_Effects.Register();
            CQ037_nigulasileimeidashi_Effects.Register();
            CQ039_chaoyuanyu_Effects.Register();
            CQ007_feibi_Effects.Register();
            CQ003_kongjianzhuanyishu_Effects.Register();
            CQ018_renqiuyu_Effects.Register();
            CQ038_tianzhicongyun_Effects.Register();
            CQ035_duogongnengrenxingzuozhanpingtai_Effects.Register();
            CQ013_mingdingdeweierdandi_Effects.Register();
            CQ021_sheshengrengongtailang_Effects.Register();
            CQ024_kamen_Effects.Register();
            CQ022_feilumengdechaoben_Effects.Register();
            CQ031_shishaguaike_Effects.Register();
            CQ012_shenyuanjuyinggailuonie_Effects.Register();
            CQ008_guiyisanjiemei_Effects.Register();
            CQ010_zhusudelanapishentimu_Effects.Register();
            CQ004_jihuazhujiebowuxue_Effects.Register();   // A3 裁定：①②③本批，④ 缺目标通道
            CQ028_zhouyuzhimen_Effects.Register();         // 【NP02-E·2026-11-21】选两项可重复
            CQ029_yaosenglasipujing_Effects.Register();    // 【2026-11-21】忠诚替代（1:1 点数）＋旁观独有角色进场
            CQ033_xuerouzhiwu_Effects.Register();          // 【NP73/NP74·2026-11-21】每人封印＋赢得本地区
            CQ014_gailuoniedezhaoling_Effects.Register();  // 【NP75·2026-11-21】墓地自许可＋弃红牌（②待 NP08-A/D）
            CQ015_yuantuabishuangjian_Effects.Register();  // 【NP76/NP77/NP78·2026-11-21】授予整条能力＋三区同名检索封印
        }
    }
}
