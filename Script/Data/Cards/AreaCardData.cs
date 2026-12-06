using Godot;
using Godot.Collections;
using Script.Data.Effects;
using Script.Enums;

namespace Script.Data.Cards
{
    [GlobalClass]
    public partial class AreaCardData : BaseCardData
    {
        [Export] public int RequiredPower { get; set; }
        [Export] public string WinTriggerEffect { get; set; }

        /// <summary>
        /// 【赢取地区触发·2026-11】地区卡自身的"赢取触发"效果载体（赢取流程第5步，赢取者可选择是否发动）。
        /// 由 <see cref="Script.Data.Effects.AreaEffectFactory.EnsureEffects"/> 按地区 UID 构建填充，
        /// 不序列化进 .tres（EffectData 是 RefCounted 而非 Resource），故不使用 [Export]，
        /// 避免 Godot 导出数组要求元素可序列化而导致加载异常（与 PlayerCardData.EffectDataList 同口径）。
        /// </summary>
        public Array<EffectData> EffectDataList { get; set; } = new Array<EffectData>();

        /// <summary>效果注入标记（内部）：由 AreaEffectFactory.EnsureEffects 置位，
        /// 保证共享 .tres 模板只填充一次效果，避免重复 Clear/Add 污染。</summary>
        internal bool _effectsInjected = false;

        // 地区类别，固定为 Land（但保留导出以便未来扩展）
        [Export] public CardCategory Category { get; set; } = CardCategory.Land;
        // 地区子类别（中文，可多个）
        [Export] public Array<string> SubCategories { get; set; } = new Array<string>();
        //卡图路径（可在 Inspector 中手动设置，或由转换脚本生成）
        [Export] public string CardImagePath { get; set; } = "";
    }
}