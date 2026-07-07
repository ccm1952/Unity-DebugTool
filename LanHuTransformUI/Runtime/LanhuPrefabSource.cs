// 该文件由Cursor 自动生成
using UnityEngine;

namespace LanHuTransform.Runtime
{
    /// <summary>
    /// 挂在生成预设根节点上，记录"该预设来自哪张蓝湖设计图"。
    /// 同步流程的入口：增量同步会从本组件读取来源 URL，重新拉取设计数据后做差异比对。
    /// 字段含义见 SyncSolutionDesign.md §3.2。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("LanHu/Lanhu Prefab Source")]
    public class LanhuPrefabSource : MonoBehaviour
    {
        [Header("蓝湖设计图来源")]
        [Tooltip("生成时使用的蓝湖详情页 URL")]
        public string sourceUrl;

        [Tooltip("蓝湖项目名（来源 LanhuBrowserWindow 缓存）")]
        public string projectName;

        [Tooltip("蓝湖设计图名（与 prefab 名一一对应）")]
        public string designName;

        [Tooltip("蓝湖设计图 image_id（蓝湖接口 image_id 参数；同步时优先使用此字段）")]
        public string imageId;

        [Header("最近一次同步信息")]
        [Tooltip("最近一次同步使用的 sketch.json md5（来自 image_meta.json/json_md5）")]
        public string lastSyncJsonMd5;

        [Tooltip("最近一次同步时间（ISO 8601 字符串）")]
        public string lastSyncTime;

        [Tooltip("最近一次同步操作者（可空，主要用于团队协作）")]
        public string lastSyncOperator;
    }
}
