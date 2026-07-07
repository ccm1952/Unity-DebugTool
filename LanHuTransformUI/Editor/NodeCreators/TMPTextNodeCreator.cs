// 该文件由Cursor 自动生成
#if UNITY_EDITOR && HAS_TMP
using TMPro;
using UnityEngine;

namespace LanHuTransform.Editor.NodeCreators
{
    public class TMPTextNodeCreator : NodeCreatorBase
    {
        public override bool CanHandle(SketchLayer layer, BuildContext ctx)
            => ctx.importTexts
               && ctx.textBackend == TextBackend.TextMeshPro
               && layer.type == "textLayer";

        public override GameObject Create(GameObject parent, SketchLayer layer,
            ParentRect parentRect, BuildContext ctx)
        {
            var go = CreateGameObject(layer.name, parent);
            SetRectTransform(go, layer, parentRect, ctx);

            var tmp = go.AddComponent<TextMeshProUGUI>();
            tmp.text = layer.textContent ?? layer.name;

            int baseFontSize = Mathf.RoundToInt(layer.fontSize);
            if (baseFontSize <= 0)
                baseFontSize = ctx.defaultFontSize;

            tmp.fontSize = baseFontSize;
            tmp.color = layer.textColor;
            tmp.alignment = ParseAlignment(layer.fontAlign, layer.fontVerticalAlign);
            tmp.enableWordWrapping = true;
            tmp.overflowMode = TextOverflowModes.Truncate;
            // autoSizing + min/max：统一走 LanhuTextStyle，与 uGUI 路径共用同一倍率公式。
            LanhuTextStyle.ApplyBestFit(tmp, baseFontSize);

            if (ctx.tmpFontAsset != null)
                tmp.font = ctx.tmpFontAsset;

            if (layer.hasGradient)
                ApplyGradient(tmp, layer);

            if (layer.hasBorder)
                ApplyOutline(tmp, layer, ctx);

            return go;
        }

        static void ApplyGradient(TextMeshProUGUI tmp, SketchLayer layer)
        {
            tmp.enableVertexGradient = true;
            tmp.colorGradient = new VertexGradient(
                layer.gradientColor1, layer.gradientColor1,
                layer.gradientColor2, layer.gradientColor2);
            Debug.Log($"[LanhuBuilder] TMP Gradient: {layer.name} top={layer.gradientColor1} bottom={layer.gradientColor2}");
        }

        static void ApplyOutline(TextMeshProUGUI tmp, SketchLayer layer, BuildContext ctx)
        {
            if (tmp.font == null || tmp.fontSharedMaterial == null)
            {
                Debug.LogWarning($"[LanhuBuilder] TMP Outline skipped: {layer.name} — font or material is null (TMP Essentials imported?)");
                return;
            }

            float scaledWidth = layer.borderWidth * Mathf.Min(ctx.sx, ctx.sy);
            float factor = ctx.tmpOutlineFactor > 0f ? ctx.tmpOutlineFactor : 2f;
            float normalized = Mathf.Clamp(scaledWidth / tmp.fontSize * factor, 0f, 0.5f);

            var mat = tmp.fontMaterial;
            mat.EnableKeyword("OUTLINE_ON");
            mat.SetFloat(ShaderUtilities.ID_OutlineWidth, normalized);
            mat.SetColor(ShaderUtilities.ID_OutlineColor, layer.borderColor);
            tmp.UpdateMeshPadding();

            Debug.Log($"[LanhuBuilder] TMP Outline: {layer.name} designWidth={layer.borderWidth:F1} normalized={normalized:F3} color={layer.borderColor}");
        }

        static TextAlignmentOptions ParseAlignment(string hAlign, string vAlign)
        {
            bool vMid = vAlign == "center" || vAlign == "middle";
            switch (hAlign)
            {
                case "left":   return vMid ? TextAlignmentOptions.MidlineLeft  : TextAlignmentOptions.TopLeft;
                case "right":  return vMid ? TextAlignmentOptions.MidlineRight : TextAlignmentOptions.TopRight;
                case "center": return vMid ? TextAlignmentOptions.Midline      : TextAlignmentOptions.Top;
                default:       return TextAlignmentOptions.Midline;
            }
        }
    }
}
#endif
