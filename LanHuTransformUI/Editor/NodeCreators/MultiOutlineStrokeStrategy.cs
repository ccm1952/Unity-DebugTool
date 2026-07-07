// 该文件由Cursor 自动生成
#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace LanHuTransform.Editor.NodeCreators
{
    /// <summary>
    /// 通过叠加多个 Unity Outline 组件来模拟宽描边。
    /// 每层 Outline 有独立的最大宽度上限，按顺序逐层分配描边宽度，
    /// 超出所有层上限之和的部分截断。
    /// </summary>
    public class MultiOutlineStrokeStrategy : ITextStrokeStrategy
    {
        const string PK_MaxCount = "LanhuStroke_MaxOutlineCount";
        const string PK_LayerWidthPrefix = "LanhuStroke_LayerMaxW_";
        const int MaxLayerCap = 5;

        static readonly float[] DefaultLayerWidths = { 1f, 2f };

        int _maxOutlineCount;
        float[] _layerMaxWidths;

        public string DisplayName => "多重 Outline";

        public MultiOutlineStrokeStrategy()
        {
            _maxOutlineCount = EditorPrefs.GetInt(PK_MaxCount, DefaultLayerWidths.Length);
            _layerMaxWidths = new float[MaxLayerCap];
            for (int i = 0; i < MaxLayerCap; i++)
                _layerMaxWidths[i] = EditorPrefs.GetFloat(PK_LayerWidthPrefix + i,
                    i < DefaultLayerWidths.Length ? DefaultLayerWidths[i] : 2f);
        }

        public void ApplyStroke(GameObject go, SketchLayer layer, BuildContext ctx)
        {
            float remaining = layer.borderWidth * Mathf.Min(ctx.sx, ctx.sy);
            int maxN = Mathf.Clamp(_maxOutlineCount, 1, MaxLayerCap);
            int applied = 0;

            for (int i = 0; i < maxN && remaining > 0.01f; i++)
            {
                float cap = _layerMaxWidths[i];
                float w = Mathf.Min(remaining, cap);
                var outline = go.AddComponent<Outline>();
                outline.effectColor = layer.borderColor;
                outline.effectDistance = new Vector2(w, -w);
                remaining -= w;
                applied++;
            }

            Debug.Log($"[LanhuBuilder] MultiOutline: {layer.name} designWidth={layer.borderWidth:F1} → {applied} Outline(s) color={layer.borderColor}");
        }

        public bool DrawOptionsGUI()
        {
            bool changed = false;

            EditorGUI.BeginChangeCheck();
            _maxOutlineCount = EditorGUILayout.IntSlider("最大 Outline 层数", _maxOutlineCount, 1, MaxLayerCap);
            if (EditorGUI.EndChangeCheck())
            {
                EditorPrefs.SetInt(PK_MaxCount, _maxOutlineCount);
                changed = true;
            }

            EditorGUI.indentLevel++;
            for (int i = 0; i < _maxOutlineCount; i++)
            {
                EditorGUI.BeginChangeCheck();
                _layerMaxWidths[i] = EditorGUILayout.Slider($"第 {i + 1} 层最大宽度", _layerMaxWidths[i], 0.5f, 5f);
                if (EditorGUI.EndChangeCheck())
                {
                    EditorPrefs.SetFloat(PK_LayerWidthPrefix + i, _layerMaxWidths[i]);
                    changed = true;
                }
            }
            EditorGUI.indentLevel--;

            float totalCap = 0f;
            for (int i = 0; i < _maxOutlineCount; i++) totalCap += _layerMaxWidths[i];
            EditorGUILayout.LabelField($"最大可覆盖描边宽度: {totalCap:F1}", EditorStyles.miniLabel);

            return changed;
        }
    }
}
#endif
