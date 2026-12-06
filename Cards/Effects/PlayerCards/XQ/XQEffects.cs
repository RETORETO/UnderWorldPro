namespace Cards.Effects.PlayerCards.XQ
{
    /// <summary>
    /// XQ 系列效果统一注册入口。
    /// 幂等安全：CardEffectFactory.Register 以最新覆盖，重复调用无副作用。
    /// 按"同一原语成批"推进，每批完成后在此追加一行（顺序＝批内卡号顺序）。
    /// </summary>
    public static class XQEffects
    {
        public static void RegisterAll()
        {
            // 批 A：横置 / 重置族（目标选择 + 姿态变化）
            XQ003_lichangshufu_Effects.Register();
            XQ005_tianhuodejieliewa_Effects.Register();
            XQ011_yilishabaizhigengniao_Effects.Register();

            // 批 B：消灭 / 群体消灭族（+ 条件筛选、动作级可选）
            XQ008_yindanbaotou_Effects.Register();
            XQ027_dingdianqingchuxingdong_Effects.Register();
            XQ045_poluerchu_Effects.Register();

            // 批 C1：结附 / 持续授予族（宿主加成、撤回、重新结附）
            XQ014_xianxue_Effects.Register();
            XQ042_huanhua_Effects.Register();
            XQ047_fangdanzhanshubeixin_Effects.Register();

            // 批 C2：结附 + 图标替换 / 印刷值改写（持续群体改写、减费、墓地置顶）
            XQ013_fenxuezhidao_Effects.Register();
            XQ043_juxianhua_Effects.Register();
            XQ007_shengshui_Effects.Register();
            XQ039_fangbeihuiji_Effects.Register();

            // 批 D：封印族（手牌封印 / 被封印触发 / 检索封印）
            XQ040_cuimianshubiaoyanzhe_Effects.Register();
            XQ041_qidizhimeng_Effects.Register();
            XQ044_suifengrumeng_Effects.Register();

            // 批 E：抓牌 / 弃牌 / 牌库顶入墓族（死亡触发门禁、磨牌范围、牌库底去向）
            XQ012_baozaoxuepu_Effects.Register();
            XQ017_jipin_Effects.Register();
            XQ036_shengjiachongdeqingliyuan_Effects.Register();
            XQ038_jinteyibolaxin_Effects.Register();
            XQ049_zangli_Effects.Register();

            // 批 F：洗入牌库（自身回库、目标玩家墓地、地区图标筛选）
            XQ002_lunhuimiyi_Effects.Register();
            XQ033_cibei_Effects.Register();

            // 批 G：检索 / 放置进场族（洗牌→置顶、精确卡名、至多N张多选、进场落点）
            XQ028_mingxiangzhe_Effects.Register();
            XQ048_jietouyanshuojia_Effects.Register();

            // 批 H1：翻面族（单个"另一个"目标 / 本地区费用≤N 的群体翻面）
            XQ016_fawubulvshituan_Effects.Register();
            XQ024_fangbaojingcha_Effects.Register();

            // 批 H2：持续光环（按关键词筛选 · 群体 +1 防御与屏障）
            XQ031_molandazhujiao_Effects.Register();

            // 批 H3：地区标志 / 略过对抗（条件谓词 AreaMarkOwner · 本回合略过战斗对抗）
            XQ037_yezonghuikanmenren_Effects.Register();
            XQ051_kaitelinnvshi_Effects.Register();

            // 批 H4：资产往返 / 自身变成资产（资产回手 → 自身横置进资产区）
            XQ023_jinshendebanshiyuan_Effects.Register();

            // 批 I：卡上标志（现身时放置/移除时间标志，二选一走 Modes）
            XQ018_jishiren_Effects.Register();

            // 批 H5：代价型动态 X（牺牲一个资产 → X＝其印刷费用 → 群体消灭费用≤X 的附属）
            XQ050_diancifengbao_Effects.Register();

            // 批 J：能力封锁 / 手牌弃牌触发 / 手牌行动 / 调查对抗获胜触发（地区落点 + 场上标志计数 + 不能正打）
            XQ001_lianhuijinyinshi_Effects.Register();
            XQ010_xiewukexing_Effects.Register();
            XQ019_shanglihuashen_Effects.Register();
            XQ032_mianbikuxiu_Effects.Register();
            XQ034_linggan_Effects.Register();

            // 批 K：双向可发动（ActivatbleByBothSides）/ 非战斗伤害防止（PreventNonCombatDamage · 封印到本方秘社）
            XQ022_zhouyiyuanbeilunxiensi_Effects.Register();
            XQ006_rumengdefeinandier_Effects.Register();

            // 批 L：整组标志移动（SameControllerAsSlot · ReferenceOnly · MoveAllCounters）/ 回合结束潜伏 / 派遣加价
            XQ009_linshizhengzhao_Effects.Register();
            XQ020_linghuntongdao_Effects.Register();
            XQ025_jiankongtantou_Effects.Register();

            // 批 M：指示物选择窗 / 拥有者类别改写 / 全局光环 / 卡名输入窗 / 终止堆叠打出
            XQ021_chenfuyumingyun_Effects.Register();
            XQ015_aifuluodezhuangyuan_Effects.Register();
            XQ030_awalongdaodemiwu_Effects.Register();
            XQ026_tongjiling_Effects.Register();
            XQ004_mochuxianshi_Effects.Register();

            // 批 N：XQ 收尾三卡（黑眼+声望限时授予 / 墓地行动·封印代价回场 / 公开）
            XQ029_atakelaanhunshi_Effects.Register();
            XQ035_baigupuren_Effects.Register();
            XQ046_wumingshiti_Effects.Register();
        }
    }
}
