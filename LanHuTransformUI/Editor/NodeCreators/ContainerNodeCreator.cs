// 该文件由Cursor 自动生成
#if UNITY_EDITOR
using UnityEngine;

namespace LanHuTransform.Editor.NodeCreators
{
    /// <summary>
    /// 兜底创建器：处理无特殊资源和后缀的普通容器节点。
    /// 注册在 registry 末尾，优先级最低。
    /// </summary>
    public class ContainerNodeCreator : NodeCreatorBase
    {
        public override bool CanHandle(SketchLayer layer, BuildContext ctx) => true;

        public override bool IsContainer => true;

        // 空容器不参与同步，无需挂 LanhuAnchor。详见 NodeCreatorBase.ShouldAttachAnchor。
        public override bool ShouldAttachAnchor => false;

        public override GameObject Create(GameObject parent, SketchLayer layer,
            ParentRect parentRect, BuildContext ctx)
        {
            var go = CreateGameObject(layer.name, parent);

            if (layer.width > 0 && layer.height > 0)
                SetRectTransform(go, layer, parentRect, ctx);

            return go;
        }
    }
}
#endif
