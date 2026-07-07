// 该文件由Cursor 自动生成
#if UNITY_EDITOR
using UnityEngine;
using UnityEngine.UI;

namespace LanHuTransform.Editor.NodeCreators
{
    /// <summary>
    /// 处理蓝湖 textLayer 类型的图层，创建 Text 组件。
    /// 颜色 / 描边 / 渐变 走「直接组件」方式：
    /// - Text.color 直接赋 RGB；
    /// - 按 hasBorder / hasGradient 分别走 ctx.strokeStrategy.ApplyStroke / ctx.gradientStrategy.ApplyGradient；
    /// - 不处理 Shadow（蓝湖数据没有 shadow 字段）。
    /// </summary>
    public class TextNodeCreator : NodeCreatorBase
    {
        public override bool CanHandle(SketchLayer layer, BuildContext ctx)
            => ctx.importTexts && layer.type == "textLayer";

        public override GameObject Create(GameObject parent, SketchLayer layer,
            ParentRect parentRect, BuildContext ctx)
        {
            var go = CreateGameObject(layer.name, parent);
            SetRectTransform(go, layer, parentRect, ctx);

            var text = go.AddComponent<Text>();
            text.text = layer.textContent ?? layer.name;

            int baseFontSize = Mathf.RoundToInt(layer.fontSize);
            if (baseFontSize <= 0)
                baseFontSize = ctx.defaultFontSize;

            text.fontSize = baseFontSize;
            text.color = layer.textColor;
            text.alignment = ParseAlign(layer.fontAlign, layer.fontVerticalAlign);
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Truncate;
            // BestFit + min/max：统一走 LanhuTextStyle，避免同样公式在同步期再写一遍而漂移。
            LanhuTextStyle.ApplyBestFit(text, baseFontSize);
            text.font = ctx.font;

            if (layer.hasGradient && ctx.gradientStrategy != null)
                ctx.gradientStrategy.ApplyGradient(go, layer, ctx);

            if (layer.hasBorder && ctx.strokeStrategy != null)
                ctx.strokeStrategy.ApplyStroke(go, layer, ctx);

            return go;
        }

        static TextAnchor ParseAlign(string hAlign, string vAlign)
        {
            bool vMid = vAlign == "center" || vAlign == "middle";
            // 默认垂直居中
            vMid = true;
            switch (hAlign)
            {
                case "left":   return vMid ? TextAnchor.MiddleLeft   : TextAnchor.UpperLeft;
                case "right":  return vMid ? TextAnchor.MiddleRight  : TextAnchor.UpperRight;
                case "center": return vMid ? TextAnchor.MiddleCenter : TextAnchor.UpperCenter;
                default:       return TextAnchor.MiddleCenter;
            }
        }
    }
}
#endif
