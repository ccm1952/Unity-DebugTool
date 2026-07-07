// 该文件由Cursor 自动生成
#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using LanHuTransform.Editor.NodeCreators;
using LanHuTransform.Runtime;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
#if HAS_TMP
using TMPro;
#endif

namespace LanHuTransform.Editor
{
    /// <summary>
    /// 根据蓝湖 SketchData + 已下载切图在场景中创建 UI GameObject 树。
    /// 节点创建委托给 NodeCreatorBase 子类，按优先级匹配。
    /// </summary>
    public static class LanhuUIPrefabBuilder
    {
        public struct BuildOptions
        {
            public bool importSlices;
            public bool importTexts;
            public Font customFont;
            public bool savePrefab;
            public string prefabDir;
            public int defaultFontSize;
            public TextBackend textBackend;
            public float tmpOutlineFactor;

            /// <summary>切图名 → 本地 Asset 路径的映射</summary>
            public Dictionary<string, string> slicePathMap;

            /// <summary>文本描边策略，为 null 时不添加描边</summary>
            public ITextStrokeStrategy strokeStrategy;

            /// <summary>文本渐变策略，为 null 时不添加渐变</summary>
            public ITextGradientStrategy gradientStrategy;

            /// <summary>蓝湖详情页 URL，用于在根节点 LanhuPrefabSource 上记录来源</summary>
            public string sourceUrl;

            /// <summary>蓝湖设计图 image_id，写入 LanhuPrefabSource 供后续增量同步使用</summary>
            public string imageId;

            /// <summary>蓝湖项目名（来自 LanhuBrowserWindow 缓存）</summary>
            public string projectName;

#if HAS_TMP
            public TMP_FontAsset tmpFontAsset;
#endif
        }

        static List<NodeCreatorBase> _creators;
        static readonly List<NodeCreatorBase> _extraCreators = new();

        static List<NodeCreatorBase> BuildCreatorList(TextBackend backend)
        {
            var list = new List<NodeCreatorBase>();

#if HAS_TMP
            if (backend == TextBackend.TextMeshPro)
                list.Add(new TMPTextNodeCreator());
            else
#endif
                list.Add(new TextNodeCreator());

            list.Add(new MaskImageNodeCreator());
            list.Add(new ShapeNodeCreator());
            list.Add(new ImageNodeCreator());

            foreach (var extra in _extraCreators)
                list.Add(extra);

            list.Add(new ContainerNodeCreator());
            return list;
        }

        /// <summary>
        /// 在默认创建器列表的末尾（ContainerNodeCreator 之前）插入自定义创建器。
        /// 用于扩展特定后缀/类型的节点处理。
        /// </summary>
        public static void RegisterCreator(NodeCreatorBase creator)
        {
            _extraCreators.Add(creator);
            Debug.Log($"[LanhuBuilder] Registered creator: {creator.GetType().Name}");
        }

        /// <summary>在当前场景创建 UI 预设</summary>
        public static GameObject Build(SketchData sketch, string designName, BuildOptions options)
        {
            float designW = sketch.boardWidth;
            float designH = sketch.boardHeight;
            if (designW <= 0 || designH <= 0)
            {
                Debug.LogError($"[LanhuBuilder] Invalid design size: {designW}x{designH}");
                return null;
            }

            _creators = BuildCreatorList(options.textBackend);

            var canvas = Object.FindObjectOfType<Canvas>();
            if (canvas == null)
            {
                canvas = EnsureCanvas(designW, designH);
                Debug.Log("[LanhuBuilder] 场景中未找到 Canvas，已自动创建");
            }

            var scaler = canvas.GetComponent<CanvasScaler>();
            if (scaler == null)
            {
                scaler = canvas.gameObject.AddComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.matchWidthOrHeight = 0.5f;
            }

            scaler.referenceResolution = new Vector2(designW, designH);
            var refRes = scaler.referenceResolution;

            var ctx = new BuildContext
            {
                sx = refRes.x / designW,
                sy = refRes.y / designH,
                deviceScale = sketch.deviceScale > 0 ? sketch.deviceScale : 1f,
                importSlices = options.importSlices,
                importTexts = options.importTexts,
                slicePathMap = options.slicePathMap,
                font = options.customFont,
                defaultFontSize = options.defaultFontSize > 0 ? options.defaultFontSize : 24,
                strokeStrategy = options.strokeStrategy,
                gradientStrategy = options.gradientStrategy,
                textBackend = options.textBackend,
                tmpOutlineFactor = options.tmpOutlineFactor > 0f ? options.tmpOutlineFactor : 2f,
#if HAS_TMP
                tmpFontAsset = options.tmpFontAsset,
#endif
            };

            if (ctx.font == null)
                ctx.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (ctx.font == null)
                ctx.font = Resources.GetBuiltinResource<Font>("Arial.ttf");

            var root = new GameObject(designName, typeof(RectTransform));
            Undo.RegisterCreatedObjectUndo(root, $"Create {designName}");
            root.transform.SetParent(canvas.transform, false);
            Stretch(root);

            var source = root.AddComponent<LanhuPrefabSource>();
            source.sourceUrl   = options.sourceUrl;
            source.imageId     = options.imageId;
            source.projectName = options.projectName;
            source.designName  = designName;

            var rootRect = new ParentRect
            {
                left = 0, top = 0, width = designW, height = designH
            };

            int nodeCount = 0;
            foreach (var layer in sketch.layers)
                nodeCount += BuildLayer(root, layer, rootRect, ctx);

            Debug.Log($"[LanhuBuilder] Built {nodeCount} nodes for '{designName}'");

            if (options.savePrefab && !string.IsNullOrEmpty(options.prefabDir))
            {
                if (!Directory.Exists(options.prefabDir))
                    Directory.CreateDirectory(options.prefabDir);
                var prefabPath = $"{options.prefabDir}/{designName}.prefab";
                PrefabUtility.SaveAsPrefabAssetAndConnect(root, prefabPath, InteractionMode.UserAction);
                AssetDatabase.Refresh();
                Debug.Log($"[LanhuBuilder] Prefab saved: {prefabPath}");
            }

            Selection.activeGameObject = root;
            Debug.Log($"[LanhuBuilder] '{designName}' created. design={designW}x{designH} canvas={refRes.x}x{refRes.y} scale=({ctx.sx:F2},{ctx.sy:F2})");
            return root;
        }

        static int BuildLayer(GameObject parent, SketchLayer layer, ParentRect parentRect,
            BuildContext ctx)
        {
            if (!layer.visible) return 0;

            // 剪枝：当前 layer + 整子树最终都只会生成「Transform-only」节点（即都走 ContainerNodeCreator
            // 兜底，或者 visibile=false / "矩形" 占位被 ShouldSkip）时，整个子树都不创建。
            // 收益：减少 prefab 节点数，避免无效层级；对 UI 显示效果零影响（被剪节点不挂任何 UI 组件、
            // 不挂 LanhuAnchor，且子节点的 anchoredPosition 是基于蓝湖原始 left/top 算出的，不依赖被剪 RT）。
            // 注意：判定用「准确版」——能查 _creators 列表，含扩展 creator，不会误剪扩展 creator 处理的节点。
            if (IsEffectivelyEmptySubtree(layer, l => MatchedIsContainerOnly(l, ctx)))
                return 0;

            // 跳过节点自身但保留子节点，子节点继承当前 parent
            if (ShouldSkip(layer, ctx))
            {
                int skippedCount = 0;
                foreach (var child in layer.children)
                    skippedCount += BuildLayer(parent, child, parentRect, ctx);
                return skippedCount;
            }

            int count = 0;

            NodeCreatorBase matched = null;
            foreach (var creator in _creators)
            {
                if (creator.CanHandle(layer, ctx))
                {
                    matched = creator;
                    break;
                }
            }

            if (matched == null) return 0;

            var node = matched.Create(parent, layer, parentRect, ctx);
            if (node == null) return 0;
            if (matched.ShouldAttachAnchor)
                NodeCreatorBase.AttachAnchor(node, layer);
            count++;

            if (!layer.hasExportImage && !matched.SkipChildren && layer.children.Count > 0)
            {
                var container = matched.IsContainer ? node : parent;

                var childParentRect = new ParentRect
                {
                    left = layer.left,
                    top = layer.top,
                    width = layer.width,
                    height = layer.height
                };

                bool isMask9s = IsMask9s(layer);
                foreach (var child in layer.children)
                {
                    if (isMask9s && Is9sDataChild(child))
                        continue;
                    count += BuildLayer(container, child, childParentRect, ctx);
                }
            }

            matched.PostBuildChildren(node, layer, ctx);

            return count;
        }

        static bool HasTag(SketchLayer layer, string tag)
            => layer.name != null && layer.name.IndexOf(tag, System.StringComparison.OrdinalIgnoreCase) >= 0;

        static bool IsMask9s(SketchLayer layer)
            => HasTag(layer, "_mask") && HasTag(layer, "_9s");

        static bool Is9sDataChild(SketchLayer child)
            => HasTag(child, "_9s_src") || HasTag(child, "_9s_ref");

        /// <summary>
        /// 判断是否跳过该节点自身（子节点仍会继承父级继续创建）。
        /// 名称为"矩形"且无任何切图资源的节点视为蓝湖占位形状，不创建。
        /// </summary>
        static bool ShouldSkip(SketchLayer layer, BuildContext ctx)
        {
            return IsRectanglePlaceholder(layer, ctx);
        }

        /// <summary>
        /// 「矩形」占位形状判定：name == "矩形" 且无任何切图资源。
        /// 抽出来供构建期 ShouldSkip 与同步期 newLayers 过滤共用。
        /// </summary>
        static bool IsRectanglePlaceholder(SketchLayer layer, BuildContext ctx)
        {
            if (layer == null) return false;
            if (layer.name != "矩形") return false;
            if (layer.hasExportImage) return false;
            if (!string.IsNullOrEmpty(layer.imageUrl)) return false;
            if (!string.IsNullOrEmpty(layer.fillImageUrl)) return false;
            if (ctx != null && ctx.slicePathMap != null && ctx.slicePathMap.ContainsKey(layer.name)) return false;
            return true;
        }

        /// <summary>
        /// 构建期判定：传入的 layer 在当前 _creators 列表里命中的 creator 是否就是 ContainerNodeCreator（兜底）。
        /// 返回 true 表示该 layer 会被创建为「Transform-only」节点（无 LanhuAnchor、无 UI 组件）。
        /// </summary>
        static bool MatchedIsContainerOnly(SketchLayer layer, BuildContext ctx)
        {
            if (_creators == null || layer == null) return false;
            foreach (var creator in _creators)
            {
                if (creator.CanHandle(layer, ctx))
                    return creator is ContainerNodeCreator;
            }
            return false;
        }

        /// <summary>
        /// 同步期保守判定：不依赖 _creators 列表（同步窗口里没有构建上下文），
        /// 用 hardcoded 规则识别"会走 ContainerNodeCreator 兜底"的 layer。
        /// 已覆盖 4 个内置 creator 的负判定：text 类型、_mask tag、_9s tag、hasExportImage / imageUrl / fillImageUrl。
        /// 风险：扩展 creator（通过 RegisterCreator 注册）处理的 layer 会被错判为 container-only，
        ///       导致同步侧从 newLayers 过滤掉本应提示的扩展节点。
        ///       使用扩展 creator 的项目同步前请确认这一点。
        /// </summary>
        public static bool IsContainerOnlyLayerConservative(SketchLayer layer)
        {
            if (layer == null) return false;
            if (string.Equals(layer.type, "text", System.StringComparison.OrdinalIgnoreCase)) return false;
            if (HasTag(layer, "_mask")) return false;
            if (HasTag(layer, "_9s")) return false;
            if (layer.hasExportImage) return false;
            if (!string.IsNullOrEmpty(layer.imageUrl)) return false;
            if (!string.IsNullOrEmpty(layer.fillImageUrl)) return false;
            return true;
        }

        /// <summary>
        /// 判定 layer 整子树是否「effective empty」（自己 + 所有可见后代都只会变成 Transform-only 节点）。
        /// 构建期用准确版（传 _creators 列表）；同步期用保守版（传 IsContainerOnlyLayerConservative 谓词）。
        /// </summary>
        /// <param name="layer">蓝湖图层</param>
        /// <param name="isContainerOnly">判定单个 layer 自身是否「Transform-only」的谓词</param>
        public static bool IsEffectivelyEmptySubtree(SketchLayer layer,
            System.Func<SketchLayer, bool> isContainerOnly)
        {
            if (layer == null) return true;
            if (!layer.visible) return true;

            // ShouldSkip / "矩形" 占位：自身不创建；子节点是否全空决定整体是否空
            // 注意同步期没有 BuildContext，IsRectanglePlaceholder 第二参数 null 等同退化到「不查 slicePathMap」
            if (IsRectanglePlaceholder(layer, null))
                return AreAllChildrenEmpty(layer, isContainerOnly);

            if (isContainerOnly != null && isContainerOnly(layer))
                return AreAllChildrenEmpty(layer, isContainerOnly);

            return false;
        }

        static bool AreAllChildrenEmpty(SketchLayer layer,
            System.Func<SketchLayer, bool> isContainerOnly)
        {
            if (layer.children == null || layer.children.Count == 0) return true;
            foreach (var c in layer.children)
                if (!IsEffectivelyEmptySubtree(c, isContainerOnly)) return false;
            return true;
        }

        static void Stretch(GameObject go)
        {
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        /// <summary>
        /// 自动创建 UI 所需的完整 Canvas 层级：
        /// EventSystem（如果没有）、Camera、Canvas + CanvasScaler + GraphicRaycaster。
        /// 同时将 CanvasScaler referenceResolution 和 Game 视图分辨率设为蓝湖设计稿尺寸。
        /// </summary>
        static Canvas EnsureCanvas(float designW, float designH)
        {
            if (Object.FindObjectOfType<UnityEngine.EventSystems.EventSystem>() == null)
            {
                var esGo = new GameObject("EventSystem",
                    typeof(UnityEngine.EventSystems.EventSystem),
                    typeof(UnityEngine.EventSystems.StandaloneInputModule));
                Undo.RegisterCreatedObjectUndo(esGo, "Create EventSystem");
                Debug.Log("[LanhuBuilder] 自动创建 EventSystem");
            }

            Camera uiCam = null;
            foreach (var cam in Object.FindObjectsOfType<Camera>())
            {
                if ((cam.cullingMask & (1 << LayerMask.NameToLayer("UI"))) != 0)
                {
                    uiCam = cam;
                    break;
                }
            }
            if (uiCam == null)
            {
                var camGo = new GameObject("UICamera", typeof(Camera));
                Undo.RegisterCreatedObjectUndo(camGo, "Create UICamera");
                uiCam = camGo.GetComponent<Camera>();
                uiCam.clearFlags = CameraClearFlags.Depth;
                uiCam.cullingMask = 1 << LayerMask.NameToLayer("UI");
                uiCam.orthographic = true;
                uiCam.depth = 10;
                Debug.Log("[LanhuBuilder] 自动创建 UICamera");
            }

            var canvasGo = new GameObject("Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            Undo.RegisterCreatedObjectUndo(canvasGo, "Create Canvas");

            var canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = uiCam;
            canvasGo.layer = LayerMask.NameToLayer("UI");

            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(designW, designH);
            scaler.matchWidthOrHeight = 0.5f;

            SetGameViewResolution(Mathf.RoundToInt(designW), Mathf.RoundToInt(designH));

            return canvas;
        }

        static void SetGameViewResolution(int width, int height)
        {
            PlayModeWindow.SetCustomRenderingResolution((uint)width, (uint)height, $"{width}x{height}");
            Debug.Log($"[LanhuBuilder] Game 视图分辨率已设置为 {width}x{height}");
        }
    }
}
#endif
