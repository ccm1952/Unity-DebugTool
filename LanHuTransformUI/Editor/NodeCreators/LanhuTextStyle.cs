// 该文件由Cursor 自动生成
#if UNITY_EDITOR
using UnityEngine;
using UnityEngine.UI;
#if HAS_TMP
using TMPro;
#endif

namespace LanHuTransform.Editor.NodeCreators
{
    /// <summary>
    /// 蓝湖文本配置统一入口。
    /// 所有「创建预设 / 同步预设」路径都必须从这里取 BestFit 区间等随 fontSize 联动的派生值，
    /// 禁止再在调用方就地写 baseFontSize × 0.1 / × 1 这类公式。
    /// 这样一来：
    /// 1) 公式只在本文件维护；调整倍率不会再出现"创建期改了、同步期没改"的脱节；
    /// 2) 同步勾 Font 位时 BestFit 区间也一起对齐，避免「fontSize 同步了但 BestFit 没动 →
    ///    Unity 实际渲染的字号被卡在旧 max，视觉无变化」这一类常见漂移。
    /// </summary>
    public static class LanhuTextStyle
    {
        /// <summary>BestFit 下限 = baseFontSize × 此倍率（向最近整数取整，最小 1）。</summary>
        public const float BestFitMinRatio = 0.1f;

        /// <summary>BestFit 上限 = baseFontSize × 此倍率（向最近整数取整，最小 1）。</summary>
        public const float BestFitMaxRatio = 1f;

        /// <summary>计算 baseFontSize 对应的 uGUI BestFit (min, max) 整数区间。</summary>
        public static void ComputeBestFitRange(int baseFontSize, out int min, out int max)
        {
            min = Mathf.Max(1, Mathf.RoundToInt(baseFontSize * BestFitMinRatio));
            max = Mathf.Max(1, Mathf.RoundToInt(baseFontSize * BestFitMaxRatio));
        }

        /// <summary>
        /// 把 BestFit 开关 + (min, max) 一次性套到 uGUI Text 上。
        /// 调用方仍需自行设置 fontSize / color / alignment / font 等基本字段，
        /// 本方法只覆盖与"自适应字号"相关的三项配置。
        /// </summary>
        public static void ApplyBestFit(Text text, int baseFontSize)
        {
            if (text == null) return;
            ComputeBestFitRange(baseFontSize, out int min, out int max);
            text.resizeTextForBestFit = true;
            text.resizeTextMinSize = min;
            text.resizeTextMaxSize = max;
        }

#if HAS_TMP
        /// <summary>计算 baseFontSize 对应的 TMP autoSizing (min, max) 浮点区间。</summary>
        public static void ComputeBestFitRangeFloat(int baseFontSize, out float min, out float max)
        {
            min = Mathf.Max(1f, baseFontSize * BestFitMinRatio);
            max = Mathf.Max(1f, baseFontSize * BestFitMaxRatio);
        }

        /// <summary>
        /// 把 enableAutoSizing + (fontSizeMin, fontSizeMax) 一次性套到 TMP UGUI 上。
        /// 与 uGUI 版本保持公式一致，便于在两套后端之间切换。
        /// </summary>
        public static void ApplyBestFit(TextMeshProUGUI tmp, int baseFontSize)
        {
            if (tmp == null) return;
            ComputeBestFitRangeFloat(baseFontSize, out float min, out float max);
            tmp.enableAutoSizing = true;
            tmp.fontSizeMin = min;
            tmp.fontSizeMax = max;
        }
#endif
    }
}
#endif
