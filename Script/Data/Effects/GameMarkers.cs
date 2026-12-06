namespace Script.Data.Effects
{
    /// <summary>
    /// 【标志清单·唯一真源】游戏内**卡上标志**（counter）的名字。
    ///
    /// 为什么要有这一份：标志名在引擎里是**任意字符串**（`CardInstance.Counters` 的键，见
    /// `ActionVerb.PlaceCounter` 的 Args 约定），服务端从不去校验它。于是：
    ///  · 调试命令 `placemarker` 想"枚举游戏内所有标志"就必须有一份清单，否则只能让玩家背名字；
    ///  · 清单散落在各处（卡脚本里的字符串字面量）⇒ 新卡加了标志而面板漏了，谁也发现不了。
    ///
    /// 收录口径：
    ///  · **能放在卡/秘社上的**标志（角色、附属、秘社、地区卡实例的 `Counters`）全都收；
    ///  · 只出现在卡文里、目前没有实现消费点的（`护盾标志` / `休整标志`）也收 ——
    ///    调试命令的用途正是"提前把状态摆出来"，能不能摆不该由"有没有人读"决定；
    ///  · **收「势力标志」但列在最后**（`AreaPower`）：它**不是**卡上计数器（`AreaManager` 的旁表），
    ///    但 `placemarker` 会按种类把它**改道**到 `AreaManager.AddPowerMark` / `RemovePowerMark`
    ///    （含"新增量先抵扣对方"的净差规则），所以下拉里必须能选到它。
    ///    【2026-11-30·用户口径】此前它被排除在清单外（"请用 power 命令"），
    ///    结果"放/扣势力标志"必须换一条命令名，摆盘时要记两个入口。
    ///  · **不收「先手标志」**：那是玩家级状态（`PlayerManager.IsFirstPlayer`），不是卡上计数器。
    ///
    /// 别名（`时间标记` / `锁定标记`）不单独收录：引擎按字符串取键，别名与正名等价，
    /// 面板给正名即可（要放别名可手敲命令）。
    /// </summary>
    public static class GameMarkers
    {
        // ---- 通用 ----
        /// <summary>「时间标志」：倒计时/推进类卡文的计数（JC044/JC045/JZ030/JZ040…）。</summary>
        public const string Time = "时间标志";
        /// <summary>「锁定标志」：被锁定的卡（卡文亦写「锁定标记」）。</summary>
        public const string Lock = "锁定标志";
        /// <summary>「推进标志」：计划牌推进（WM/BH 计划系列）。</summary>
        public const string Advance = "推进标志";
        /// <summary>「充能标志」：达摩克里斯之剑等。</summary>
        public const string Charge = "充能标志";
        /// <summary>「冥想标志」：XQ032 面壁苦修。</summary>
        public const string Meditation = "冥想标志";
        /// <summary>「哲人石标志」：JC124 尼古拉斯·勒梅。</summary>
        public const string PhilosopherStone = "哲人石标志";
        /// <summary>「护盾标志」：仅见于卡文（BQ 烈变等），暂无引擎消费点。</summary>
        public const string Shield = "护盾标志";
        /// <summary>「失控标志」：秘社 BQ 修格斯（上限 3）。</summary>
        public const string OutOfControl = "失控标志";
        /// <summary>「休整标志」：仅见于卡文（BH021 发条等），暂无引擎消费点。</summary>
        public const string Rest = "休整标志";
        /// <summary>「卜卦标志」：秘社 CQ 水月。</summary>
        public const string Divination = "卜卦标志";

        // ---- 数值类（参与派生属性重算，见 `CardInstance.AffectsComputedAttributes`）----
        /// <summary>「防御力标志」：每个 +1 防御力（LC005）。</summary>
        public const string Defense = "防御力标志";
        /// <summary>「创伤标志」：每个使防御上限 -1（2026-11-16 创伤模型）。</summary>
        public const string Trauma = "创伤标志";

        // ---- 秘社 ----
        /// <summary>「隐秘」：秘社上的隐秘标志（`【隐秘】` 条件/对抗胜利产物）。</summary>
        public const string Covert = "隐秘";
        /// <summary>「暴露」：秘社上的暴露标志（隐秘对抗失败的代价）。</summary>
        public const string Exposed = "暴露";

        // ---- 能力图标标志（每个 +1 对应图标，见 `CardInstance.IconMarkToAttribute`）----
        public const string IconEye = "黑眼";     // +1 调查
        public const string IconBlade = "黑刀";   // +1 战斗
        public const string IconStar = "黑星";    // +1 势力
        public const string IconWhiteEye = "白眼";  // +1 先手调查
        public const string IconWhiteBlade = "白刀"; // +1 先手战斗
        public const string IconWhiteStar = "白星";  // +1 先手势力

        /// <summary>地区卡实例上的「毁灭标志」（`CardInstance.AreaDestroyStateCounter`，随地区进计分区）。</summary>
        public const string AreaDestroy = "毁灭标志";

        /// <summary>**不是卡上标志**：地区势力标志（`AreaManager` 旁表）。`placemarker` 会按种类改道过去。</summary>
        public const string AreaPower = "势力标志";

        /// <summary>
        /// 面板下拉 / 帮助文本用的全部标志（顺序即下拉顺序：通用 → 数值 → 秘社 → 图标 → 地区）。
        /// `AreaPower` 收在最后并单独注释：它是地区数据，命令层会改道，面板不做区分。
        /// </summary>
        public static readonly string[] All =
        {
            Time, Lock, Advance, Charge, Meditation, PhilosopherStone,
            Shield, OutOfControl, Rest, Divination,
            Defense, Trauma,
            Covert, Exposed,
            IconEye, IconBlade, IconStar, IconWhiteEye, IconWhiteBlade, IconWhiteStar,
            AreaDestroy,
            AreaPower,
        };
    }
}
