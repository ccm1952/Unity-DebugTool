// 该文件由Cursor 自动生成
#if UNITY_EDITOR
using UnityEngine;

namespace LanHuTransform.Editor.NodeCreators
{
    /// <summary>
    /// 文本渐变策略接口。
    /// 实现此接口并放在 Editor 程序集中，即可自动出现在蓝湖浏览器的渐变策略下拉列表里。
    /// </summary>
    public interface ITextGradientStrategy
    {
        /// <summary>下拉列表中显示的名称</summary>
        string DisplayName { get; }

        /// <summary>将渐变效果应用到目标 GameObject 上</summary>
        void ApplyGradient(GameObject go, SketchLayer layer, BuildContext ctx);

        /// <summary>
        /// 在设置面板中绘制该策略专属的参数 UI。
        /// 返回 true 表示有参数被修改，窗口需要 Repaint。
        /// 默认不绘制任何内容。
        /// </summary>
        bool DrawOptionsGUI() => false;
    }
}
#endif
