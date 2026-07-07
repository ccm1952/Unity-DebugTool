// 该文件由Cursor 自动生成
#if UNITY_EDITOR
using UnityEngine;
using UnityEngine.UI;

namespace LanHuTransform.Editor.NodeCreators
{
    /// <summary>
    /// 使用 LegacyTextGradient 组件实现文本渐变。
    /// 有渐变时将 Text.color 设为白色并开启 OverwriteAllColor，
    /// 确保渐变颜色不被乘法混合干扰。
    /// </summary>
    public class LegacyTextGradientStrategy : ITextGradientStrategy
    {
        public string DisplayName => "LegacyTextGradient";

        public void ApplyGradient(GameObject go, SketchLayer layer, BuildContext ctx)
        {
            var text = go.GetComponent<Text>();
            if (text != null)
                text.color = Color.white;

            var gradient = go.AddComponent<LegacyTextGradient>();
            gradient.GradientMode = GradientMode.Local;
            gradient.GradientDir = GradientDir.Vertical;
            gradient.OverwriteAllColor = true;
            gradient.Vertex1 = layer.gradientColor1;
            gradient.Vertex2 = layer.gradientColor2;
            Debug.Log($"[LanhuBuilder] Gradient: {layer.name} top={layer.gradientColor1} bottom={layer.gradientColor2}");
        }
    }
}
#endif
