using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.TK
{
    /// <summary>
    /// TK001 行尸 效果（**指示物角色** `CategoryFlag = 33` ＝ Token|Character，`Cost = -1` 不可从手牌打出）。
    /// 卡文：**迟缓（该角色横置进场）**
    ///
    /// 纯复用：`KeywordEffects.Slow()` ＋ 判定 `SlowKeywordRule`，唯一执行点
    /// `ZoneManager.MoveToArea`（`FireMoved` 之后、进场触发广播之前）。
    /// ⚠ 不要自己写"进场时横置自己"的动作：效果置入 / 衍生物生成等非打出路径会漏，且与
    /// "进场触发看到的应是已横置"的时序打架（同一坑见 JZ049 注释）。
    /// </summary>
    public static class TK001_xingshi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("TK001_xingshi", Build);

        private static void Build(PlayerCardData data)
        {
            var slow = KeywordEffects.Slow();
            slow.EffectId = "TK001_1_Slow";
            slow.CardText = "迟缓（该角色横置进场）";
            data.EffectDataList.Add(slow);
        }
    }
}
