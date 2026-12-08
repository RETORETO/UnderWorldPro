namespace Cards.Effects.PlayerCards.TK
{
    /// <summary>
    /// TK（后续卡包·指示物）系列效果注册入口。
    ///
    /// 制作状态以 `文档/进度与核查/效果台账/玩家卡-TK.md` 为准；本文件只负责"把已实现的卡挂上"。
    /// 指示物角色 `CategoryFlag = 33`（Token|Character）、
    /// 指示物附属 `36`（Token|Attachment）。这不是本批新造的约定，`Script.Enums.CardCategory`
    /// 的复合类别（`TokenCharacter` / `TokenAttachment`）本来就是给这类模板卡用的；
    /// TK011 作为持久区域，保留原有类别，由本局核心区收集胜利触发。
    /// </summary>
    public static class TKEffects
    {
        public static void RegisterAll()
        {
            TK001_xingshi_Effects.Register();            // 迟缓
            TK002_huanghunjieyu_Effects.Register();      // 结附地区 + 授予地区子类别（NP37-A）
            TK003_jingcha_Effects.Register();            // 公开
            TK004_lianjinjuxiang_Effects.Register();     // 不能被附属结附 + 隐秘展示炼金学会+1
            TK005_mengyan_Effects.Register();            // 灵体
            TK006_xianlingdoushi_Effects.Register();     // 护卫1
            TK008_xiejiaotu_Effects.Register();          // 牺牲三个邪教徒：毁灭目标地区
            TK009_zhongbaijisi_Effects.Register();       // 死亡放时间标志 + 每标志一黑星（照 JC045）
            TK010_chushou_Effects.Register();
            TK011_xiugesidehexinqu_Effects.Register();
            TK012_wangzhan_Effects.Register();           // 结附地区
            TK013_yelang_Effects.Register();             // 不能被装备结附
        }
    }
}
