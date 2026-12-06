namespace Cards.Effects.PlayerCards.LC
{
    /// <summary>
    /// LC 系列（洛城惊变）效果统一注册入口。
    /// 幂等安全：CardEffectFactory.Register 以最新覆盖，重复调用无副作用。
    /// 按「三分类批次 + 全量降频」推进：A 类（零新原语）成批、B 类（需新原语）先补原语再卡、C 类单独立项。
    /// 逐卡依赖见 `文档/进度与核查/原语需求-LC.md`。
    /// </summary>
    public static class LCEffects
    {
        public static void RegisterAll()
        {
            // 批 A：零新原语（姿态/授予/预测抓牌/封印/创伤移除族）
            LC003_xidakelunzeduya_Effects.Register();
            LC005_jiaotangzhishi_Effects.Register();
            LC012_awalongyinshi_Effects.Register();
            LC017_jianglian_Effects.Register();
            LC019_waikeyisheng_Effects.Register();
            LC020_xinlizixunshi_Effects.Register();
            LC023_angelujingji_Effects.Register();
            LC024_linzhongnvwu_Effects.Register();
            LC027_juji_Effects.Register();
            LC028_xingxun_Effects.Register();

            // 批 B1：纯关键词接线（威名/隐匿/灵体/公开/护卫N/创伤N/黑刀 ＋ 结附授予 ＋ 检索到墓地 ＋
            //        「其上结附有武器」布尔前提 ＋ 「按武器附属数缩放」计数表达式）
            LC002_chenganguohuangque_Effects.Register();
            LC007_xianrenhunpo_Effects.Register();
            LC016_jiangyue_Effects.Register();
            LC018_fangbaogouzhuangtijiu_Effects.Register();
            LC021_chenzhidebaobiao_Effects.Register();
            LC022_tuiyijunren_Effects.Register();
            LC025_baiyinbishou_Effects.Register();
            LC030_Jluobocihaidiao_Effects.Register();

            // 批 B2：光环子类别筛选（LC010）＋ 牌作代价的本地区限定（LC010）＋ 地区子类别前提（LC011）
            LC008_pochu_Effects.Register();
            LC010_shenggonghuijiaotang_Effects.Register();
            LC011_huangyezhanglao_Effects.Register();

            // 批 B3：灵体/屏障关键词（LC014）＋ 附属激活（牺牲自身、横置宿主、造成创伤，LC026）
            LC014_midalun_Effects.Register();
            LC026_moluotuofujiweijiu_Effects.Register();

            // 批 B4：墓地行动通道（LC026③）＋ 创伤袭击（LC002③）＋ 条件式减费与宿主死亡复活（LC009）
            LC009_bixieshizijia_Effects.Register();
            // 批 B4：目标黄昏地区（新增地区子类别筛选 + Seal 到地区宿主）＋ 动作级可选封印
            LC013_yuanguxianzudehuiying_Effects.Register();
            // 批 B4：混乱进场落点规则（ConfusionEntryRule + ZoneManager 唯一出口）＋ LC004 强制进场触发
            LC004_kadelandawang_Effects.Register();

            // 批 B5：受伤/受创伤两个新时机（伤害唯一收口立刻广播）＋ LC006 受创伤抓两张、LC007 受伤反弹等量创伤
            LC006_waerdexiushi_Effects.Register();

            // 批 B6：旁观进场的「本地区」门禁 ＋ 免付费现身（仍查忠诚，LC002④）；LC029 对战可用项（移回本方角色）
            LC029_zuzhiyingjiu_Effects.Register();

            // 批 B6：LC001 持续检视自己牌库顶（静态授权 ＋ 快照按座位下发顶牌）
            LC001_xibier_Effects.Register();

            // 批 B7：LC015 莲月合一（永恒替代式＋免付费免忠诚静态授权＋墓地整组回手＋封印有谓词）
            LC015_lianyueheyi_Effects.Register();
        }
    }
}
