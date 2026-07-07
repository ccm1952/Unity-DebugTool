// 该文件由Cursor 自动生成
using System;
using UnityEngine;

namespace LanHuTransform.Runtime
{
    /// <summary>
    /// 同步字段位掩码：控制本节点哪些字段允许被增量同步覆盖。
    /// 详见 LanHuTransformUI/Editor/Doc/SyncSolutionDesign.md §3.1。
    /// </summary>
    [Flags]
    public enum LanhuSyncMask
    {
        None     = 0,
        /// <summary>文本/形状填充色 + 描边色 + 渐变色</summary>
        Color    = 1 << 0,
        /// <summary>文本内容</summary>
        Text     = 1 << 1,
        /// <summary>字号 / 字体 / 对齐 / 下划线</summary>
        Font     = 1 << 2,
        /// <summary>描边宽度</summary>
        Stroke   = 1 << 3,
        /// <summary>图片资源（sprite）</summary>
        Image    = 1 << 4,
        /// <summary>尺寸 / 圆角</summary>
        Size     = 1 << 5,
        /// <summary>位置</summary>
        Position = 1 << 6,
        All      = ~0
    }

    /// <summary>
    /// 锚定一个 Unity GameObject 到蓝湖原始图层的元数据组件。
    /// 由 LanhuUIPrefabBuilder 在每次生成时挂载，是后续增量同步的 1 号匹配键。
    /// 字段含义见 SyncSolutionDesign.md §3.1。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("LanHu/Lanhu Anchor")]
    public class LanhuAnchor : MonoBehaviour
    {
        [Header("蓝湖原始图层标识（同步匹配优先级最高）")]
        [Tooltip("蓝湖图层稳定 ID，对应 sketch.json 里 layer.id")]
        public string lanhuLayerId;

        [Tooltip("蓝湖图层原始名称（生成时记录，与 GameObject.name 解耦）")]
        public string lanhuLayerName;

        [Tooltip("父图层原始名称（用于 fallback 匹配）")]
        public string lanhuParentName;

        [Tooltip("从 artboard 根节点到本节点的名称路径，'/' 分隔")]
        public string lanhuLayerPath;

        [Tooltip("蓝湖图层类型：textLayer / shapeLayer / 其他")]
        public string lanhuLayerType;

        [Header("同步控制")]
        [Tooltip("位掩码，控制哪些字段允许被增量同步覆盖。默认全部允许。")]
        public LanhuSyncMask allowSync = LanhuSyncMask.All;

        public bool Allow(LanhuSyncMask mask) => (allowSync & mask) == mask;
    }
}
