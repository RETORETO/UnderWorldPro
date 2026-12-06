using Script.Game.Entities;

namespace Script.Manager
{
    /// <summary>
    /// 「建立资产」可拖拽资格判定（单一真相源）。
    ///
    /// 为什么要有它：`DeployCovertEligibility` 早就有（拦【公开】/非角色/全局封锁），
    /// 而**建立资产一直没有对应物** —— 客户端蒙版下"所有手牌都可拖、都打绿罩"，
    /// 拖一张【非资产】卡上去必被服务端 `TurnManager.EstablishAsset` 第 4.1 步拒，
    /// 玩家只看到"操作被服务端拒绝"的弹窗，不知道为什么（用户 2026-12-04 报障）。
    ///
    /// 判定范围（与 `TurnManager.EstablishAsset` 的第 4.1 步同判据）：
    ///  · 具有【非资产】关键字的卡不能用于建立资产（模板固有 + 运行时授予两层，
    ///    与 `TurnManager.HasCardKeyword(card, tmpl, "非资产")` 一样走 `CardInstance.HasActiveKeyword`）；
    ///  · 不含阶段 / 行动权 / 次数等"情境"校验（那些属于"动作可否执行"，
    ///    见 `TurnManager.CanEnterBasicActionMask` 与 `ArenaOl.CanDoBasicActionNow`），
    ///    以免把"能否拖起"与"能否落地"混为一谈。
    ///
    /// 客户端可用性：授予型关键字随快照下发（`ZoneCardRef.GrantedKeywords` →
    /// `CardInstance.RestoreProjectedState`），所以联机客户端与本函数同解，不需要另立投影字段。
    /// </summary>
    public static class EstablishAssetEligibility
    {
        /// <summary>该卡是否具备"被拖起以建立资产"的资格（不含阶段/行动权/次数校验）。</summary>
        public static bool IsEligible(CardInstance instance)
        {
            if (instance == null) return false;
            // 【P3·非资产】"拥有非资产效果的卡不能被用于【建立资产】基础行动"
            // （与 `TurnManager.EstablishAsset` 第 4.1 步同一判据、同一关键字常量）
            return !instance.HasActiveKeyword(NonAssetKeyword);
        }

        /// <summary>【非资产】关键字名（服务端门禁与卡包注册共用同一个字面量）。</summary>
        public const string NonAssetKeyword = "非资产";
    }
}
