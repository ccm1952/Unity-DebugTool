// 该文件由Cursor 自动生成
#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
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
    #region 数据结构

    public enum MatchStrategy
    {
        Manual = 0,        // Step 4 才有，目前不会出现
        LayerId = 1,       // 策略 1：layerId + type 命中（最稳）
        NameAndParent = 2, // 策略 2：name + parentName + type 命中
        Path = 3,          // 策略 3：absolutePath + type 命中
        Unmatched = -1,    // 三策略均失败
    }

    public enum DiffField
    {
        TextColorRgb,     // text.color RGB（直接按蓝湖 layer.textColor 同步）
        FontSize,         // text.fontSize
        BestFitRange,     // text.resizeTextForBestFit + resizeTextMinSize + resizeTextMaxSize（公式见 LanhuTextStyle）
        Alignment,        // text.alignment
        TextContent,      // text.text（默认不勾选）
        Position,         // RectTransform.anchoredPosition
        Size,             // RectTransform.sizeDelta
        AnchorRebind,     // 策略 2/3 命中时把 anchor 元数据更新成新 layer

        // —— Legacy Text 直接组件特效（按当前描边 / 渐变策略重建 Outline / LegacyTextGradient） ——
        OutlineLegacy,    // 直接增删 Outline 组件（按当前描边策略重建）
        GradientLegacy,   // 直接增删 LegacyTextGradient 组件（按当前渐变策略重建）

        // —— TMP 文本特效（材质 / VertexGradient 路线，仅在节点挂 TextMeshProUGUI 时生成） ——
        TmpOutline,       // TMP outline：OUTLINE_ON keyword + _OutlineWidth(SDF 归一化) + _OutlineColor
        TmpGradient,      // TMP 渐变：enableVertexGradient + colorGradient(c1,c1,c2,c2) 两端简化

        // —— Image 同步（参考 prefab 路线，需 BuildDiff 传入 referencePrefab） ——
        ImageSprite,      // Image.sprite 引用变化（默认不勾；旧节点无 Image 时 apply=null 不可勾）
        ImageType,        // Image.type 变化（默认不勾；与 ImageSprite 独立勾选）

        // —— 文本节点残留特效组件清理（参考 prefab 路线，仅在 textLayer + 现有 OutlineLegacy / GradientLegacy diff 未覆盖时生成） ——
        OutlineRemove,    // 旧节点有 Outline、参考侧无 → 删除（默认不勾）
        ShadowRemove,     // 旧节点有 Shadow、参考侧无 → 删除（默认不勾；精确类型，排除 Outline 子类）
        GradientRemove,   // 旧节点有 LegacyTextGradient、参考侧无 → 删除（默认不勾）
    }

    /// <summary>
    /// 同步选项。由 LanhuSyncWindow 传入 BuildDiff / Apply。
    /// 文本节点按"实际挂载组件类型"分发：
    /// - 挂 UnityEngine.UI.Text：走 Legacy 路径，颜色写 Text.color，按 strokeStrategy / gradientStrategy 增删 Outline / LegacyTextGradient。
    /// - 挂 TextMeshProUGUI：走 TMP 路径，颜色写 tmp.color，outline 走材质 OUTLINE_ON + _OutlineWidth/Color（SDF 归一化），渐变走 enableVertexGradient + colorGradient(c1,c1,c2,c2)。
    /// </summary>
    public class SyncOptions
    {
        /// <summary>Legacy 描边策略；为 null 表示不增删 Outline 组件（仅 Text 节点路径生效）。</summary>
        public ITextStrokeStrategy strokeStrategy;

        /// <summary>Legacy 渐变策略；为 null 表示不增删 LegacyTextGradient 组件（仅 Text 节点路径生效）。</summary>
        public ITextGradientStrategy gradientStrategy;

        /// <summary>
        /// TMP 描边 SDF 归一化系数，公式 borderWidth × min(sx,sy) / fontSize × factor。
        /// 与 BuildContext.tmpOutlineFactor / LanhuBrowserWindow 的「TMP 描边系数」共用语义，
        /// 默认 2.0；窗口侧从 EditorPrefs("LanhuBrowser_TmpOutlineFactor") 读取。
        /// </summary>
        public float tmpOutlineFactor = 2f;
    }

    /// <summary>一对 anchor ↔ 新 layer 的命中关系。</summary>
    public class MatchEntry
    {
        public LanhuAnchor anchor;
        public SketchLayer newLayer;
        public MatchStrategy strategy;
        public string anchorPath;   // 显示用：prefab 内 hierarchy 路径
        // ↓ cached 字段：LanhuSyncWindow 是在 LoadPrefabContents instance 上跑 BuildDiff、立即 Unload，
        // anchor 引用之后会变成 Unity fake-null，DrawMatchSection / LogSummaryToConsole 改读这两个字段即可。
        public string cachedLayerId;
        public string cachedLayerName;
    }

    /// <summary>单条字段差异。</summary>
    public class FieldDiff
    {
        public LanhuAnchor anchor;
        public GameObject go;
        public DiffField field;
        public string description;     // "fontSize 24 → 28"
        public bool selected;
        public Action apply;

        // ↓ 节点元数据快照（在 LoadPrefabContents instance 上算完 diff、
        //   Unload 后 anchor/go 引用会变 Unity fake-null，但下面这些字符串字段仍可用于 UI 显示
        //   与 Apply 阶段 CopySelectionFlags 跨 plan 配对）。
        public string cachedNodePath;    // GetHierarchyPath(go.transform)
        public string cachedLayerName;   // anchor.lanhuLayerName
        public string cachedLayerId;     // anchor.lanhuLayerId
    }

    /// <summary>差异计划：所有命中分区 + 字段差。</summary>
    public class DiffPlan
    {
        public LanhuPrefabSource source;
        public string newSourceUrl;

        // prefab 顶层 + 设计稿尺寸：父子结构不一致时用「蓝湖绝对位置反推」算 Position diff 用
        public GameObject prefabRoot;
        public float boardWidth;
        public float boardHeight;

        // 参考 prefab（可空）：Image diff 的"目标态"来源；为空则不参与 Image 比对
        public GameObject referencePrefab;

        public List<MatchEntry> autoHit = new();    // 策略 1
        public List<MatchEntry> reclaimed = new();  // 策略 2/3
        public List<MatchEntry> unmatched = new();  // 待人工映射（Step 4 实现拖拽）
        public List<SketchLayer> newLayers = new(); // 蓝湖新增（Step 3.1 不自动插入）
        public List<MatchEntry> deleted = new();    // 蓝湖被删（保留 Unity 节点不动）

        public List<FieldDiff> fieldDiffs = new();

        /// <summary>
        /// Position diff 的坐标系前提是否成立的 sanity 警告。
        /// 由 LanhuSyncWindow 在 BuildDiff 之前 force-stretch instance.root 时检测原配置写入：
        /// - 原 root 是 Stretch + offset=(0,0)：永远 OK
        /// - 原 root 是 point anchor + sizeDelta == (boardW, boardH) + pivot == (0.5, 0.5)：OK
        /// - 其它（如 sizeDelta != board / pivot != (0.5,0.5)）：写入此字段，UI 顶部黄色 warning
        /// 不阻塞同步——只提示运行时 root 实际尺寸 / 锚点与 board 不一致，写回的 anchoredPosition
        /// 在运行时可能整体偏移。
        /// </summary>
        public string rootLayoutWarning;

        public bool HasAnything => fieldDiffs.Count > 0
            || reclaimed.Count > 0 || newLayers.Count > 0 || deleted.Count > 0;
    }

    #endregion

    /// <summary>
    /// 蓝湖增量同步引擎。
    /// 流程：CollectAnchors / Flatten → Match → BuildDiff → Apply。
    /// 详见 SyncSolutionDesign.md §7~§9。
    /// </summary>
    public static class LanhuSyncTool
    {
        const string Tag = "[LanhuSync]";

        #region 收集 / 打平

        public static List<LanhuAnchor> CollectAnchors(GameObject prefabRoot)
        {
            if (prefabRoot == null) return new List<LanhuAnchor>();
            return prefabRoot.GetComponentsInChildren<LanhuAnchor>(true).ToList();
        }

        public static List<SketchLayer> Flatten(SketchData sketch)
        {
            var list = new List<SketchLayer>();
            if (sketch?.layers == null) return list;
            foreach (var l in sketch.layers) Walk(l, list);
            return list;
        }

        static void Walk(SketchLayer layer, List<SketchLayer> bag)
        {
            if (layer == null) return;
            bag.Add(layer);
            if (layer.children == null) return;
            foreach (var c in layer.children) Walk(c, bag);
        }

        #endregion

        #region 三策略匹配

        /// <summary>
        /// 三策略匹配。
        /// 策略 1（layerId + type）允许 1 layer → N anchors（同一蓝湖图层在 prefab 复制了多份）。
        /// 策略 2/3 严格 1↔1，已被消费的新 layer 不会被二次认领，避免误匹配。
        /// </summary>
        public static void Match(
            List<LanhuAnchor> anchors,
            List<SketchLayer> newLayers,
            out List<MatchEntry> matched,
            out List<MatchEntry> unmatched,
            out List<SketchLayer> orphanLayers)
        {
            matched = new List<MatchEntry>();
            unmatched = new List<MatchEntry>();

            var byId = new Dictionary<string, SketchLayer>(StringComparer.Ordinal);
            foreach (var l in newLayers)
            {
                if (string.IsNullOrEmpty(l.id)) continue;
                if (!byId.ContainsKey(l.id)) byId[l.id] = l;
            }

            var byNameParent = new Dictionary<string, List<SketchLayer>>(StringComparer.Ordinal);
            var byPath = new Dictionary<string, SketchLayer>(StringComparer.Ordinal);
            foreach (var l in newLayers)
            {
                var k2 = $"{l.name}|{l.parentName}|{l.type}";
                if (!byNameParent.TryGetValue(k2, out var bag))
                {
                    bag = new List<SketchLayer>();
                    byNameParent[k2] = bag;
                }
                bag.Add(l);

                var k3 = $"{l.absolutePath}|{l.type}";
                if (!byPath.ContainsKey(k3)) byPath[k3] = l;
            }

            // consumed：策略 2/3 用，避免同名节点被多次错配；策略 1 不消费，因为 1→N 是合法的
            var consumed = new HashSet<string>(StringComparer.Ordinal);
            // hitByStrategy1：策略 1 命中过的 layer.id（会在最后从 orphan 池里排除）
            var hitByAny = new HashSet<string>(StringComparer.Ordinal);

            foreach (var anchor in anchors)
            {
                if (anchor == null) continue;

                // 策略 1：layerId + type
                if (!string.IsNullOrEmpty(anchor.lanhuLayerId)
                    && byId.TryGetValue(anchor.lanhuLayerId, out var hit1)
                    && string.Equals(hit1.type, anchor.lanhuLayerType, StringComparison.Ordinal))
                {
                    matched.Add(new MatchEntry
                    {
                        anchor = anchor,
                        newLayer = hit1,
                        strategy = MatchStrategy.LayerId,
                        anchorPath = GetHierarchyPath(anchor.transform),
                    });
                    hitByAny.Add(hit1.id);
                    continue;
                }

                // 策略 2：name + parentName + type，且新池里恰好一个候选
                var k2 = $"{anchor.lanhuLayerName}|{anchor.lanhuParentName}|{anchor.lanhuLayerType}";
                if (byNameParent.TryGetValue(k2, out var cands))
                {
                    var avail = cands.Where(c => !consumed.Contains(c.id)).ToList();
                    if (avail.Count == 1)
                    {
                        var pick = avail[0];
                        matched.Add(new MatchEntry
                        {
                            anchor = anchor,
                            newLayer = pick,
                            strategy = MatchStrategy.NameAndParent,
                            anchorPath = GetHierarchyPath(anchor.transform),
                        });
                        consumed.Add(pick.id);
                        hitByAny.Add(pick.id);
                        continue;
                    }
                    // 候选 0：跳到策略 3
                    // 候选 >1：策略 2 不敢挑，跳到策略 3 看是否能精确命中
                }

                // 策略 3：absolutePath + type
                var k3 = $"{anchor.lanhuLayerPath}|{anchor.lanhuLayerType}";
                if (byPath.TryGetValue(k3, out var hit3) && !consumed.Contains(hit3.id))
                {
                    matched.Add(new MatchEntry
                    {
                        anchor = anchor,
                        newLayer = hit3,
                        strategy = MatchStrategy.Path,
                        anchorPath = GetHierarchyPath(anchor.transform),
                    });
                    consumed.Add(hit3.id);
                    hitByAny.Add(hit3.id);
                    continue;
                }

                // 全失败
                unmatched.Add(new MatchEntry
                {
                    anchor = anchor,
                    newLayer = null,
                    strategy = MatchStrategy.Unmatched,
                    anchorPath = GetHierarchyPath(anchor.transform),
                });
            }

            orphanLayers = newLayers.Where(l => !hitByAny.Contains(l.id)).ToList();
        }

        #endregion

        #region 字段比对

        /// <summary>
        /// 计算 DiffPlan：把 matched 的字段比对，把 unmatched 当待映射，把 orphan layers 当蓝湖新增。
        /// "蓝湖被删"分区：anchor 的 layerId 在新 sketch 里完全不存在，且策略 2/3 也没认领（即 unmatched 的子集）→ 视为被删。
        /// 简化：unmatched 一律列入"待人工映射"，"被删"暂用 LayerId 在新 sketch 完全缺席判定。
        /// </summary>
        public static DiffPlan BuildDiff(
            GameObject prefabRoot,
            SketchData newSketch,
            string newSourceUrl,
            SyncOptions syncOptions = null,
            GameObject referencePrefab = null)
        {
            syncOptions ??= new SyncOptions();

            var plan = new DiffPlan
            {
                source = prefabRoot != null ? prefabRoot.GetComponent<LanhuPrefabSource>() : null,
                newSourceUrl = newSourceUrl ?? "",
                prefabRoot = prefabRoot,
                boardWidth = newSketch != null ? newSketch.boardWidth : 0f,
                boardHeight = newSketch != null ? newSketch.boardHeight : 0f,
                referencePrefab = referencePrefab,
            };

            var anchors = CollectAnchors(prefabRoot);
            var newLayers = Flatten(newSketch);

            Match(anchors, newLayers, out var matched, out var unmatched, out var orphans);

            // 分桶：策略 1 → autoHit；策略 2/3 → reclaimed
            foreach (var m in matched)
            {
                if (m.strategy == MatchStrategy.LayerId) plan.autoHit.Add(m);
                else plan.reclaimed.Add(m);
            }

            // 待人工映射（Step 4） + 被删（在新 sketch 里 layerId 完全找不到）
            var newIdSet = new HashSet<string>(newLayers.Select(l => l.id ?? ""), StringComparer.Ordinal);
            foreach (var u in unmatched)
            {
                if (!string.IsNullOrEmpty(u.anchor.lanhuLayerId) && !newIdSet.Contains(u.anchor.lanhuLayerId))
                    plan.deleted.Add(u);
                else
                    plan.unmatched.Add(u);
            }

            // 过滤掉「effective empty」子树：构建期 LanhuUIPrefabBuilder 默认会剪掉 ContainerNodeCreator
            // 兜底的纯分组节点（自己 + 全部后代都是 Transform-only 时整体不创建），同步期同样规则下这些
            // layer 不应该出现在「蓝湖新增」提示里造成误导。
            // 同步侧用保守谓词（IsContainerOnlyLayerConservative）：不依赖构建期 _creators 列表与 slicePathMap，
            // 用 hardcoded 规则识别 4 个内置 creator 的负判定。扩展 creator 注册的 layer 可能被错过滤——
            // 使用扩展 creator 的项目同步前请确认 layer 是否被预期识别。
            plan.newLayers.AddRange(orphans.Where(l =>
                !LanhuUIPrefabBuilder.IsEffectivelyEmptySubtree(l,
                    LanhuUIPrefabBuilder.IsContainerOnlyLayerConservative)));

            // 参考 prefab：按 layerId 索引参考侧 anchor + 常用 UI 组件。多 anchor 同 layerId 时取首个，索引附带 dup 标记。
            // 为空（未传 referencePrefab）→ 后续 BuildImageDiffs / BuildEffectRemoveDiffs 都跳过。
            var refAnchorIndex = referencePrefab != null
                ? BuildReferenceAnchorIndex(referencePrefab)
                : null;

            // 字段比对（matched 才有）。BuildEffectRemoveDiffs 必须在 BuildFieldDiffsFor 之后调用，
            // 因为它要检测 plan 内是否已经有 OutlineLegacy / GradientLegacy diff（方案 X：避免冗余）。
            foreach (var m in matched)
            {
                BuildFieldDiffsFor(m, plan, syncOptions);
                if (refAnchorIndex != null)
                {
                    BuildImageDiffs(m, plan, refAnchorIndex);
                    BuildEffectRemoveDiffs(m, plan, refAnchorIndex);
                }
            }

            // anchor 重绑（策略 2/3 命中时同时更新 anchor 元数据）
            foreach (var m in plan.reclaimed)
                BuildAnchorRebindDiff(m, plan);

            // 统一回填 cached 节点元数据：每条 FieldDiff / MatchEntry 都把当前 anchor / go 上的节点信息拷成字符串，
            // 这样 LanhuSyncWindow 在 LoadPrefabContents instance 上算完 diff、UnloadPrefabContents 之后，
            // anchor/go 引用即使变成 Unity fake-null，UI / Log 仍能用 cachedXxx 显示节点信息，
            // 且 CopySelectionFlags 跨 plan 配对也能跨实例对得上。
            // 注意：cachedNodePath 用「相对 prefabRoot 的路径」，不带 LanhuSyncWindow 临时 Canvas 父节点名。
            var rootTr = prefabRoot != null ? prefabRoot.transform : null;
            foreach (var d in plan.fieldDiffs)
            {
                if (d.cachedNodePath == null && d.go != null && d.go.transform != null)
                    d.cachedNodePath = rootTr != null
                        ? GetPathRelativeTo(d.go.transform, rootTr)
                        : GetHierarchyPath(d.go.transform);
                if (d.cachedLayerName == null && d.anchor != null)
                    d.cachedLayerName = d.anchor.lanhuLayerName;
                if (d.cachedLayerId == null && d.anchor != null)
                    d.cachedLayerId = d.anchor.lanhuLayerId;
            }
            FillMatchEntryCache(plan.autoHit, rootTr);
            FillMatchEntryCache(plan.reclaimed, rootTr);
            FillMatchEntryCache(plan.unmatched, rootTr);
            FillMatchEntryCache(plan.deleted, rootTr);

            return plan;
        }

        static void BuildFieldDiffsFor(MatchEntry m, DiffPlan plan, SyncOptions opts)
        {
            var layer = m.newLayer;

            // 文本节点字段：按节点上实际挂的文本组件类型分发（Text → Legacy；TMP → TMP）
            if (string.Equals(layer.type, "textLayer", StringComparison.Ordinal))
                BuildTextFieldDiffs(m, plan, opts);

            // 通用：位置 / 尺寸（仅父 anchor 也命中时同步，避免找不到 ParentRect）
            BuildTransformDiffs(m, plan);
        }

        /// <summary>
        /// 文本字段比对入口：按节点上实际挂的文本组件类型分发，允许同一 prefab 内 Text / TMP 节点混合。
        /// - 节点挂 UnityEngine.UI.Text → 走 Legacy 路径（直接组件 + strokeStrategy/gradientStrategy）；
        /// - 节点挂 TMPro.TextMeshProUGUI → 走 TMP 路径（材质 outline + VertexGradient 两端简化）；
        /// - 两者都挂：取 Text 走 Legacy，并打印 LogWarning 提示美术清理；
        /// - 两者都没挂：跳过文本字段（仍会走 Transform/Image/Effect Remove）并 LogWarning。
        /// </summary>
        static void BuildTextFieldDiffs(MatchEntry m, DiffPlan plan, SyncOptions opts)
        {
            var go = m.anchor.gameObject;
            var text = go.GetComponent<Text>();
#if HAS_TMP
            var tmp = go.GetComponent<TextMeshProUGUI>();
            if (text != null && tmp != null)
                Debug.LogWarning($"{Tag} 同一节点同时挂 Text 与 TextMeshProUGUI，将按 Text 路径同步：{GetHierarchyPath(go.transform)}");
#else
            UnityEngine.Object tmp = null;
#endif
            if (text != null)
            {
                BuildLegacyTextDiffs(m, plan, opts);
                return;
            }
#if HAS_TMP
            if (tmp != null)
            {
                BuildTmpTextDiffs(m, plan, opts);
                return;
            }
#endif
            Debug.LogWarning($"{Tag} textLayer 节点未挂 Text / TextMeshProUGUI，跳过文本字段比对：{GetHierarchyPath(go.transform)}");
        }

        /// <summary>
        /// Legacy Text 路径：text.color RGB、Outline 组件、LegacyTextGradient 组件、fontSize/BestFit/Alignment/Content。
        /// 假设外层已经保证 go.GetComponent&lt;Text&gt;() != null（由 BuildTextFieldDiffs 分发）。
        /// </summary>
        static void BuildLegacyTextDiffs(MatchEntry m, DiffPlan plan, SyncOptions opts)
        {
            var anchor = m.anchor;
            var go = anchor.gameObject;
            var layer = m.newLayer;

            var text = go.GetComponent<Text>();
            if (text == null) return;

            // 1) text.color RGB
            if (anchor.Allow(LanhuSyncMask.Color))
            {
                if (!ColorApproxEq(text.color, layer.textColor))
                {
                    var snapColor = layer.textColor;
                    plan.fieldDiffs.Add(new FieldDiff
                    {
                        anchor = anchor,
                        go = go,
                        field = DiffField.TextColorRgb,
                        description = $"textColor[RGB]: {ColorHex(text.color)} → {ColorHex(snapColor)}",
                        selected = true,
                        apply = () =>
                        {
                            var t = go.GetComponent<Text>();
                            if (t != null) t.color = snapColor;
                        },
                    });
                }
            }

            // 2) Outline 组件（按 strokeStrategy 重建）
            if (anchor.Allow(LanhuSyncMask.Color) || anchor.Allow(LanhuSyncMask.Stroke))
            {
                var existOutlines = go.GetComponents<Outline>();
                bool currHasOutline = existOutlines.Length > 0;
                Color currOutlineColor = currHasOutline ? existOutlines[0].effectColor : Color.clear;
                int currOutlineWidth = 0;
                foreach (var o in existOutlines)
                    currOutlineWidth += Mathf.RoundToInt(Mathf.Abs(o.effectDistance.x));

                bool newHasOutline = layer.hasBorder;
                Color newOutlineColor = newHasOutline ? layer.borderColor : Color.clear;
                int newOutlineWidth = newHasOutline ? Mathf.RoundToInt(layer.borderWidth) : 0;

                bool outlineDiff = currHasOutline != newHasOutline
                    || (newHasOutline && (!ColorApproxEq(currOutlineColor, newOutlineColor)
                                          || currOutlineWidth != newOutlineWidth));

                if (outlineDiff)
                {
                    string curDesc = currHasOutline
                        ? $"{ColorHex(currOutlineColor)} w={currOutlineWidth}"
                        : "无";
                    string newDesc = newHasOutline
                        ? $"{ColorHex(newOutlineColor)} w={newOutlineWidth}"
                        : "无";
                    string strategyTag = newHasOutline && opts.strokeStrategy == null
                        ? " [警告：未配置描边策略，将仅清理已有 Outline]"
                        : "";

                    plan.fieldDiffs.Add(new FieldDiff
                    {
                        anchor = anchor,
                        go = go,
                        field = DiffField.OutlineLegacy,
                        description = $"outline: {curDesc} → {newDesc}{strategyTag}",
                        selected = true,
                        apply = () =>
                        {
                            foreach (var o in go.GetComponents<Outline>())
                                SafeDestroy(o);

                            if (newHasOutline && opts.strokeStrategy != null)
                            {
                                opts.strokeStrategy.ApplyStroke(go, layer, MakeSyncBuildContext());
                            }
                        },
                    });
                }
            }

            // 3) LegacyTextGradient（按 gradientStrategy 重建）
            if (anchor.Allow(LanhuSyncMask.Color))
            {
                var existGradients = go.GetComponents<LegacyTextGradient>();
                bool currHasGradient = existGradients.Length > 0;
                Color currC1 = currHasGradient ? existGradients[0].Vertex1 : Color.clear;
                Color currC2 = currHasGradient ? existGradients[0].Vertex2 : Color.clear;

                bool newHasGradient = layer.hasGradient;
                Color newC1 = newHasGradient ? layer.gradientColor1 : Color.clear;
                Color newC2 = newHasGradient ? layer.gradientColor2 : Color.clear;

                bool gradDiff = currHasGradient != newHasGradient
                    || (newHasGradient && (!ColorApproxEq(currC1, newC1) || !ColorApproxEq(currC2, newC2)));

                if (gradDiff)
                {
                    string curDesc = currHasGradient
                        ? $"{ColorHex(currC1)}→{ColorHex(currC2)}"
                        : "无";
                    string newDesc = newHasGradient
                        ? $"{ColorHex(newC1)}→{ColorHex(newC2)}"
                        : "无";
                    string strategyTag = newHasGradient && opts.gradientStrategy == null
                        ? " [警告：未配置渐变策略，将仅清理已有 Gradient]"
                        : "";

                    plan.fieldDiffs.Add(new FieldDiff
                    {
                        anchor = anchor,
                        go = go,
                        field = DiffField.GradientLegacy,
                        description = $"gradient: {curDesc} → {newDesc}{strategyTag}",
                        selected = true,
                        apply = () =>
                        {
                            foreach (var g in go.GetComponents<LegacyTextGradient>())
                                SafeDestroy(g);

                            if (newHasGradient && opts.gradientStrategy != null)
                            {
                                opts.gradientStrategy.ApplyGradient(go, layer, MakeSyncBuildContext());
                            }
                        },
                    });
                }
            }

            // 4) fontSize / BestFit / alignment / content 与 setter 模式行为完全一致
            if (anchor.Allow(LanhuSyncMask.Font))
            {
                BuildFontSizeAndBestFitDiffs(m, plan);
                BuildAlignmentDiff(m, plan);
            }

            if (anchor.Allow(LanhuSyncMask.Text))
            {
                BuildTextContentDiff(m, plan);
            }
        }

        /// <summary>
        /// 字号 + BestFit 区间。两者都基于「新蓝湖 fontSize」推导：
        /// - fontSize：直接写 Text.fontSize；
        /// - BestFit：经 LanhuTextStyle 统一公式算出 (min, max)，与创建期 TextNodeCreator 走同一入口，
        ///   保证「BestFit 开 / fontSize 在区间外」时同步勾 Font 位能完整对齐，不再出现「fontSize 同步了
        ///   但 BestFit 没动 → 视觉无变化」漂移。
        /// 入参 m 必须已通过 anchor.Allow(LanhuSyncMask.Font) 校验，调用方负责门控。
        /// </summary>
        static void BuildFontSizeAndBestFitDiffs(MatchEntry m, DiffPlan plan)
        {
            var anchor = m.anchor;
            var go = anchor.gameObject;
            var layer = m.newLayer;
            var text = go.GetComponent<Text>();
            if (text == null) return;

            int newFs = Mathf.RoundToInt(layer.fontSize);
            if (newFs <= 0) return; // 蓝湖给坏值时不改 fontSize 也不动 BestFit，避免引入新漂移

            if (text.fontSize != newFs)
            {
                int captured = newFs;
                plan.fieldDiffs.Add(new FieldDiff
                {
                    anchor = anchor,
                    go = go,
                    field = DiffField.FontSize,
                    description = $"fontSize: {text.fontSize} → {captured}",
                    selected = true,
                    apply = () =>
                    {
                        var t = go.GetComponent<Text>();
                        if (t != null) t.fontSize = captured;
                    },
                });
            }

            LanhuTextStyle.ComputeBestFitRange(newFs, out int newMin, out int newMax);
            bool bestFitOff = !text.resizeTextForBestFit;
            bool minDiff = text.resizeTextMinSize != newMin;
            bool maxDiff = text.resizeTextMaxSize != newMax;
            if (bestFitOff || minDiff || maxDiff)
            {
                int capturedFs = newFs;
                string curRange = $"{(text.resizeTextForBestFit ? "ON" : "OFF")} [{text.resizeTextMinSize},{text.resizeTextMaxSize}]";
                string newRange = $"ON [{newMin},{newMax}]";
                plan.fieldDiffs.Add(new FieldDiff
                {
                    anchor = anchor,
                    go = go,
                    field = DiffField.BestFitRange,
                    description = $"bestFit: {curRange} → {newRange} (fontSize {capturedFs} × [{LanhuTextStyle.BestFitMinRatio:F1},{LanhuTextStyle.BestFitMaxRatio:F1}])",
                    selected = true,
                    apply = () =>
                    {
                        var t = go.GetComponent<Text>();
                        if (t != null) LanhuTextStyle.ApplyBestFit(t, capturedFs);
                    },
                });
            }
        }

        static void BuildAlignmentDiff(MatchEntry m, DiffPlan plan)
        {
            var anchor = m.anchor;
            var go = anchor.gameObject;
            var layer = m.newLayer;
            var text = go.GetComponent<Text>();
            if (text == null) return;

            var newAlign = ParseAlign(layer.fontAlign, layer.fontVerticalAlign);
            if (text.alignment == newAlign) return;

            plan.fieldDiffs.Add(new FieldDiff
            {
                anchor = anchor,
                go = go,
                field = DiffField.Alignment,
                description = $"alignment: {text.alignment} → {newAlign}",
                selected = true,
                apply = () =>
                {
                    var t = go.GetComponent<Text>();
                    if (t != null) t.alignment = newAlign;
                },
            });
        }

        static void BuildTextContentDiff(MatchEntry m, DiffPlan plan)
        {
            var anchor = m.anchor;
            var go = anchor.gameObject;
            var layer = m.newLayer;
            var text = go.GetComponent<Text>();
            if (text == null) return;

            var newText = layer.textContent ?? "";
            if (text.text == newText) return;

            plan.fieldDiffs.Add(new FieldDiff
            {
                anchor = anchor,
                go = go,
                field = DiffField.TextContent,
                description = $"text: \"{Truncate(text.text)}\" → \"{Truncate(newText)}\"",
                // 默认不勾选（§9.1：text content 默认不同步，运行时多为动态赋值）
                selected = false,
                apply = () =>
                {
                    var t = go.GetComponent<Text>();
                    if (t != null) t.text = newText;
                },
            });
        }

#if HAS_TMP
        /// <summary>
        /// TMP 路径：tmp.color、tmp.fontSize、autoSizing(min/max)、tmp.alignment、tmp.text、
        /// 材质 outline（OUTLINE_ON + _OutlineWidth/Color，SDF 归一化 borderWidth × min(sx,sy) / fontSize × factor）、
        /// 顶点渐变（enableVertexGradient + colorGradient(c1,c1,c2,c2) 两端简化）。
        /// Mask 复用 Legacy 同名位（Color/Stroke/Font/Text）。
        /// </summary>
        static void BuildTmpTextDiffs(MatchEntry m, DiffPlan plan, SyncOptions opts)
        {
            var anchor = m.anchor;
            var go = anchor.gameObject;
            var layer = m.newLayer;

            var tmp = go.GetComponent<TextMeshProUGUI>();
            if (tmp == null) return;

            // 1) tmp.color RGB
            if (anchor.Allow(LanhuSyncMask.Color))
            {
                if (!ColorApproxEq(tmp.color, layer.textColor))
                {
                    var snapColor = layer.textColor;
                    plan.fieldDiffs.Add(new FieldDiff
                    {
                        anchor = anchor,
                        go = go,
                        field = DiffField.TextColorRgb,
                        description = $"[TMP] textColor[RGB]: {ColorHex(tmp.color)} → {ColorHex(snapColor)}",
                        selected = true,
                        apply = () =>
                        {
                            var t = go.GetComponent<TextMeshProUGUI>();
                            if (t != null) t.color = snapColor;
                        },
                    });
                }
            }

            // 2) TMP 材质 outline（OUTLINE_ON + _OutlineWidth + _OutlineColor）
            if (anchor.Allow(LanhuSyncMask.Color) || anchor.Allow(LanhuSyncMask.Stroke))
                BuildTmpOutlineDiff(m, plan, opts, tmp);

            // 3) TMP 顶点渐变（enableVertexGradient + colorGradient 顶/底两端）
            if (anchor.Allow(LanhuSyncMask.Color))
                BuildTmpGradientDiff(m, plan, tmp);

            // 4) fontSize / autoSizing / alignment / textContent
            if (anchor.Allow(LanhuSyncMask.Font))
            {
                BuildTmpFontSizeAndBestFitDiffs(m, plan, tmp);
                BuildTmpAlignmentDiff(m, plan, tmp);
            }

            if (anchor.Allow(LanhuSyncMask.Text))
                BuildTmpTextContentDiff(m, plan, tmp);
        }

        static void BuildTmpFontSizeAndBestFitDiffs(MatchEntry m, DiffPlan plan, TextMeshProUGUI tmp)
        {
            var anchor = m.anchor;
            var go = anchor.gameObject;
            var layer = m.newLayer;

            int newFs = Mathf.RoundToInt(layer.fontSize);
            if (newFs <= 0) return;

            int curFs = Mathf.RoundToInt(tmp.fontSize);
            if (curFs != newFs)
            {
                int captured = newFs;
                plan.fieldDiffs.Add(new FieldDiff
                {
                    anchor = anchor,
                    go = go,
                    field = DiffField.FontSize,
                    description = $"[TMP] fontSize: {curFs} → {captured}",
                    selected = true,
                    apply = () =>
                    {
                        var t = go.GetComponent<TextMeshProUGUI>();
                        if (t != null) t.fontSize = captured;
                    },
                });
            }

            // autoSizing 区间：用 ComputeBestFitRangeFloat 与 Legacy 共用公式（TMP fontSizeMin/Max 是 float，避免 round 漂移）
            LanhuTextStyle.ComputeBestFitRangeFloat(newFs, out float newMinF, out float newMaxF);
            bool autoOff = !tmp.enableAutoSizing;
            bool minDiff = Mathf.Abs(tmp.fontSizeMin - newMinF) > 0.5f;
            bool maxDiff = Mathf.Abs(tmp.fontSizeMax - newMaxF) > 0.5f;
            if (autoOff || minDiff || maxDiff)
            {
                int capturedFs = newFs;
                string curRange = $"{(tmp.enableAutoSizing ? "ON" : "OFF")} [{tmp.fontSizeMin:F1},{tmp.fontSizeMax:F1}]";
                string newRange = $"ON [{newMinF:F1},{newMaxF:F1}]";
                plan.fieldDiffs.Add(new FieldDiff
                {
                    anchor = anchor,
                    go = go,
                    field = DiffField.BestFitRange,
                    description = $"[TMP] autoSizing: {curRange} → {newRange} (fontSize {capturedFs} × [{LanhuTextStyle.BestFitMinRatio:F1},{LanhuTextStyle.BestFitMaxRatio:F1}])",
                    selected = true,
                    apply = () =>
                    {
                        var t = go.GetComponent<TextMeshProUGUI>();
                        if (t != null) LanhuTextStyle.ApplyBestFit(t, capturedFs);
                    },
                });
            }
        }

        static void BuildTmpAlignmentDiff(MatchEntry m, DiffPlan plan, TextMeshProUGUI tmp)
        {
            var anchor = m.anchor;
            var go = anchor.gameObject;
            var layer = m.newLayer;

            var newAlign = ParseTmpAlign(layer.fontAlign, layer.fontVerticalAlign);
            if (tmp.alignment == newAlign) return;

            plan.fieldDiffs.Add(new FieldDiff
            {
                anchor = anchor,
                go = go,
                field = DiffField.Alignment,
                description = $"[TMP] alignment: {tmp.alignment} → {newAlign}",
                selected = true,
                apply = () =>
                {
                    var t = go.GetComponent<TextMeshProUGUI>();
                    if (t != null) t.alignment = newAlign;
                },
            });
        }

        static void BuildTmpTextContentDiff(MatchEntry m, DiffPlan plan, TextMeshProUGUI tmp)
        {
            var anchor = m.anchor;
            var go = anchor.gameObject;
            var layer = m.newLayer;

            var newText = layer.textContent ?? "";
            if (tmp.text == newText) return;

            plan.fieldDiffs.Add(new FieldDiff
            {
                anchor = anchor,
                go = go,
                field = DiffField.TextContent,
                description = $"[TMP] text: \"{Truncate(tmp.text)}\" → \"{Truncate(newText)}\"",
                selected = false, // 与 Legacy 一致：textContent 默认不勾选
                apply = () =>
                {
                    var t = go.GetComponent<TextMeshProUGUI>();
                    if (t != null) t.text = newText;
                },
            });
        }

        /// <summary>
        /// TMP outline 比对：读 fontSharedMaterial（手改过的节点 TMP 内部把 m_sharedMaterial 指向 instance 副本，
        /// 所以这里读到的就是节点当前生效的材质，无需为预览阶段引入实例化副作用）。
        /// Apply 走 fontMaterial（lazy instantiate，确保隔离）+ UpdateMeshPadding。
        /// </summary>
        static void BuildTmpOutlineDiff(MatchEntry m, DiffPlan plan, SyncOptions opts, TextMeshProUGUI tmp)
        {
            var anchor = m.anchor;
            var go = anchor.gameObject;
            var layer = m.newLayer;

            // 读当前 outline
            var srcMat = tmp.fontSharedMaterial;
            bool currOn = srcMat != null && srcMat.IsKeywordEnabled("OUTLINE_ON");
            float currWidth = (srcMat != null && srcMat.HasProperty(ShaderUtilities.ID_OutlineWidth))
                ? srcMat.GetFloat(ShaderUtilities.ID_OutlineWidth) : 0f;
            Color currColor = (srcMat != null && srcMat.HasProperty(ShaderUtilities.ID_OutlineColor))
                ? srcMat.GetColor(ShaderUtilities.ID_OutlineColor) : Color.clear;
            bool currHas = currOn && currWidth > 0.0001f;

            // 计算目标 outline（与 TMPTextNodeCreator.ApplyOutline 同公式）
            bool newHas = layer.hasBorder;
            float newNormalized = 0f;
            Color newColor = Color.clear;
            if (newHas)
            {
                // sx/sy=1 假设：prefab 顶层 RectTransform 尺寸与蓝湖 board 1:1（同 MakeSyncBuildContext 注释）。
                int fontSize = Mathf.Max(1, Mathf.RoundToInt(tmp.fontSize));
                float factor = opts.tmpOutlineFactor > 0f ? opts.tmpOutlineFactor : 2f;
                newNormalized = Mathf.Clamp(layer.borderWidth / fontSize * factor, 0f, 0.5f);
                newColor = layer.borderColor;
            }

            bool diff = currHas != newHas
                || (newHas && (Mathf.Abs(currWidth - newNormalized) > 0.001f
                                || !ColorApproxEq(currColor, newColor)));
            if (!diff) return;

            string curDesc = currHas ? $"{ColorHex(currColor)} w={currWidth:F3}" : "无";
            string newDesc = newHas ? $"{ColorHex(newColor)} w={newNormalized:F3} (factor={opts.tmpOutlineFactor:F1})" : "无";

            plan.fieldDiffs.Add(new FieldDiff
            {
                anchor = anchor,
                go = go,
                field = DiffField.TmpOutline,
                description = $"[TMP] outline: {curDesc} → {newDesc}",
                selected = true,
                apply = () =>
                {
                    var t = go.GetComponent<TextMeshProUGUI>();
                    if (t == null) return;
                    var mat = t.fontMaterial; // 写回走 instance 副本，避免污染 shared 字体材质
                    if (mat == null) return;
                    if (newHas)
                    {
                        mat.EnableKeyword("OUTLINE_ON");
                        mat.SetFloat(ShaderUtilities.ID_OutlineWidth, newNormalized);
                        mat.SetColor(ShaderUtilities.ID_OutlineColor, newColor);
                    }
                    else
                    {
                        mat.DisableKeyword("OUTLINE_ON");
                        mat.SetFloat(ShaderUtilities.ID_OutlineWidth, 0f);
                    }
                    t.UpdateMeshPadding();
                },
            });
        }

        /// <summary>
        /// TMP 渐变比对（两端简化策略）：参与对比的目标态是 VertexGradient(c1, c1, c2, c2)。
        /// 任何手动改过 4 角差异化的节点都会被识别为 diff，Apply 后回归两端模式。
        /// </summary>
        static void BuildTmpGradientDiff(MatchEntry m, DiffPlan plan, TextMeshProUGUI tmp)
        {
            var anchor = m.anchor;
            var go = anchor.gameObject;
            var layer = m.newLayer;

            bool currOn = tmp.enableVertexGradient;
            var currG = tmp.colorGradient;
            bool currIsTwoEndpoint =
                ColorApproxEq(currG.topLeft, currG.topRight)
                && ColorApproxEq(currG.bottomLeft, currG.bottomRight);
            Color currC1 = currG.topLeft;
            Color currC2 = currG.bottomLeft;

            bool newOn = layer.hasGradient;
            Color newC1 = newOn ? layer.gradientColor1 : Color.clear;
            Color newC2 = newOn ? layer.gradientColor2 : Color.clear;

            bool diff = currOn != newOn
                || (newOn && (!currIsTwoEndpoint
                              || !ColorApproxEq(currC1, newC1)
                              || !ColorApproxEq(currC2, newC2)));
            if (!diff) return;

            string fourCornerTag = currOn && !currIsTwoEndpoint ? " [当前 4 角不对称将被简化为两端]" : "";
            string curDesc = currOn ? $"{ColorHex(currC1)}→{ColorHex(currC2)}{fourCornerTag}" : "无";
            string newDesc = newOn ? $"{ColorHex(newC1)}→{ColorHex(newC2)}" : "无";

            plan.fieldDiffs.Add(new FieldDiff
            {
                anchor = anchor,
                go = go,
                field = DiffField.TmpGradient,
                description = $"[TMP] gradient: {curDesc} → {newDesc}",
                selected = true,
                apply = () =>
                {
                    var t = go.GetComponent<TextMeshProUGUI>();
                    if (t == null) return;
                    if (newOn)
                    {
                        t.enableVertexGradient = true;
                        t.colorGradient = new VertexGradient(newC1, newC1, newC2, newC2);
                    }
                    else
                    {
                        t.enableVertexGradient = false;
                    }
                },
            });
        }

        static TextAlignmentOptions ParseTmpAlign(string hAlign, string vAlign)
        {
            // 与 TMPTextNodeCreator.ParseAlignment 一致：默认垂直居中（蓝湖 vAlign 字段不稳定）
            switch (hAlign)
            {
                case "left":   return TextAlignmentOptions.MidlineLeft;
                case "right":  return TextAlignmentOptions.MidlineRight;
                case "center": return TextAlignmentOptions.Midline;
                default:       return TextAlignmentOptions.Midline;
            }
        }
#endif

        static void BuildTransformDiffs(MatchEntry m, DiffPlan plan)
        {
            var anchor = m.anchor;
            var go = anchor.gameObject;
            var layer = m.newLayer;

            if (!(anchor.Allow(LanhuSyncMask.Position) || anchor.Allow(LanhuSyncMask.Size))) return;

            var rt = go.GetComponent<RectTransform>();
            if (rt == null) return;

            // 父信息（用于 Size 缩放比 + Position 默认勾选状态推断）。
            // 容许"父无 LanhuAnchor"或"父 anchor 未命中"——这是工程师把蓝湖平铺图层
            // 嵌套进 m_btnXxx 等手工容器的常态。Position 不依赖父信息，只看相对根；
            // Size 在父信息缺失时退化为「直接用蓝湖原值」。
            var parentAnchor = FindDirectParentAnchor(go.transform);
            MatchEntry parentMatch = null;
            SketchLayer parentLayer = null;
            RectTransform parentRt = null;
            if (parentAnchor != null)
            {
                parentMatch = plan.autoHit.Concat(plan.reclaimed)
                    .FirstOrDefault(x => x.anchor == parentAnchor);
                if (parentMatch != null)
                {
                    parentLayer = parentMatch.newLayer;
                    parentRt = parentAnchor.GetComponent<RectTransform>();
                }
            }
            bool hasParentInfo = parentMatch != null && parentLayer != null && parentRt != null;

            // hierarchyMatch：父无 anchor / 父未命中 / parentId 不等 → 都视为「不一致」
            bool hierarchyMatch = hasParentInfo
                && !string.IsNullOrEmpty(layer.parentId)
                && string.Equals(layer.parentId, parentLayer.id, StringComparison.Ordinal);

            // ---------- Size：保留原行为（本次未改） ----------
            if (anchor.Allow(LanhuSyncMask.Size))
            {
                Vector2 newSize;
                string sizeTag;
                if (hasParentInfo && hierarchyMatch)
                {
                    float parentUw = parentRt.rect.width > 0 ? parentRt.rect.width : Mathf.Max(1f, parentLayer.width);
                    float parentUh = parentRt.rect.height > 0 ? parentRt.rect.height : Mathf.Max(1f, parentLayer.height);
                    float scaleX = parentLayer.width  > 0 ? parentUw / parentLayer.width  : 1f;
                    float scaleY = parentLayer.height > 0 ? parentUh / parentLayer.height : 1f;
                    newSize = new Vector2(layer.width * scaleX, layer.height * scaleY);
                    sizeTag = "";
                }
                else
                {
                    newSize = new Vector2(layer.width, layer.height);
                    sizeTag = hasParentInfo ? " [父子不一致 → 用蓝湖原值]" : " [父无 anchor → 用蓝湖原值]";
                }

                if (!VecApproxEq(rt.sizeDelta, newSize, 0.5f))
                {
                    var captured = newSize;
                    plan.fieldDiffs.Add(new FieldDiff
                    {
                        anchor = anchor,
                        go = go,
                        field = DiffField.Size,
                        description = $"sizeDelta: {Fmt(rt.sizeDelta)} → {Fmt(captured)}{sizeTag}",
                        selected = true,
                        apply = () =>
                        {
                            var r = go.GetComponent<RectTransform>();
                            if (r != null) r.sizeDelta = captured;
                        },
                    });
                }
            }

            // ---------- Position：统一用「相对 prefab 顶层（带 LanhuPrefabSource 的根）」判定 ----------
            // 收敛理由：工程师常把蓝湖平铺的图层挪进 Button/Item 等容器，按相对父比对会被
            // 父链缩放误伤；改为「中心点在根坐标下应处于哪里」，跟蓝湖网页所见一一对应，
            // 不论被嵌套到哪个容器都能正确判定差异。
            //
            // 调用方（LanhuSyncWindow）必须确保 prefabRoot 此刻处于：
            // - LoadPrefabContents instance 状态，挂到临时 Canvas（sizeDelta=boardW×boardH）下，
            //   且 root 已经被 force-stretch 到撑满临时 Canvas。
            // 否则 prefab asset 脱 Canvas 时 root.rect.size=0，TransformPoint / InverseTransformPoint 会失真，
            // diff 报告 Δ 会被放大 boardH/2 量级，且 Apply 反算的 anchoredPosition 写回后位置会严重错乱。
            if (anchor.Allow(LanhuSyncMask.Position))
            {
                if (plan.prefabRoot == null)
                {
                    Debug.LogWarning($"{Tag} {go.name}: Position 跳过（plan.prefabRoot 为空）");
                }
                else if (plan.boardWidth <= 0f || plan.boardHeight <= 0f)
                {
                    Debug.LogWarning($"{Tag} {go.name}: Position 跳过（boardWidth/Height 无效）");
                }
                else if (HasNonIdentityScaleOrRotationOnPath(rt, plan.prefabRoot.transform))
                {
                    // 父链上存在 localScale ≠ 1 或 localRotation ≠ identity 的节点：
                    // 当前反算公式（TryConvertRootCenterToAnchoredPos）不考虑这两种变换，
                    // 直接同步会算错位置。安全做法：跳过 Position diff + 在 Console 提示。
                    Debug.LogWarning($"{Tag} {go.name}: Position 跳过（父链含 scale≠1 或 rotation≠identity 节点）");
                }
                else
                {
                    var rootRt = plan.prefabRoot.GetComponent<RectTransform>();
                    if (rootRt == null)
                    {
                        Debug.LogWarning($"{Tag} {go.name}: Position 跳过（prefab 根不是 RectTransform）");
                    }
                    else
                    {
                        Vector2 unityCenter = GetCenterInRootLocal(rt, rootRt);
                        Vector2 lanhuCenter = LanhuCenterInRootLocal(layer, plan.boardWidth, plan.boardHeight);

                        if (!VecApproxEq(unityCenter, lanhuCenter, 0.5f))
                        {
                            if (TryConvertRootCenterToAnchoredPos(rt, rootRt, lanhuCenter,
                                    out _, out var skipReason))
                            {
                                // 重要：apply 不再使用 BuildDiff 阶段预算的 newAnchoredPos，而是在 Apply 时
                                // 用「父链当前最新 RT 状态」实时反算。
                                //
                                // 背景问题（一次 Apply 不到位）：
                                //   父 A 与子 B 同时有 Position diff、用户都勾选时，按 GetComponentsInChildren 父→子 顺序 Apply：
                                //     1) A.anchoredPosition = captured_A → A 自身 root.y 移到目标位，但 stretch 链
                                //        会把 A 的位移传递给 B，让 B 的当前 root.y 也跟着叠加偏移；
                                //     2) B.anchoredPosition = captured_B（基于 A 还在原位算出的局部 anchoredPosition）
                                //        → B 实际 root.y = 期望值 + ΔA 偏移，跟设计图差一个父位移量。
                                //   用户报告的 ButtonOK / TextOK 案例就是这个机制：A 移 -140，B 多偏 -140。
                                //
                                // 解决：lambda capture 设计图坐标 lanhuCenter（不变量），Apply 时拿当前 r.parent 状态
                                // 反算 anchoredPosition。父先于子被 Apply（GetComponentsInChildren 已保证顺序），
                                // 反算时父 RT 已经是目标状态，结果一次到位，不再需要多次 Apply 收敛。
                                var capturedLanhu = lanhuCenter;
                                var capturedRoot = rootRt;
                                Vector2 delta = lanhuCenter - unityCenter;
                                string posTag;
                                if (hierarchyMatch) posTag = "";
                                else if (!hasParentInfo) posTag = " [父无 anchor / 未命中；默认不勾，需手动确认]";
                                else                posTag = " [父子不一致；默认不勾，需手动确认]";
                                plan.fieldDiffs.Add(new FieldDiff
                                {
                                    anchor = anchor,
                                    go = go,
                                    field = DiffField.Position,
                                    description = $"centerInRoot: {Fmt(unityCenter)} → {Fmt(lanhuCenter)} Δ={Fmt(delta)}{posTag}",
                                    selected = hierarchyMatch,
                                    apply = () =>
                                    {
                                        var r = go != null ? go.GetComponent<RectTransform>() : null;
                                        if (r == null || capturedRoot == null) return;
                                        if (TryConvertRootCenterToAnchoredPos(r, capturedRoot, capturedLanhu,
                                                out var realAp, out var realReason))
                                        {
                                            r.anchoredPosition = realAp;
                                        }
                                        else
                                        {
                                            // 反算失败 → 红色报错，保留原 anchoredPosition 不写入。
                                            // 失败一般是父链上某节点 rect.size 为 0 / pivot 异常 / 数值溢出等数学条件，
                                            // 不属于正常工程师可忽略情况，给红色 Log 强提示便于排查。
                                            Debug.LogError($"{Tag} {go.name}: Position Apply 实时反算失败（{realReason}），已跳过；保留原 anchoredPosition 不写入");
                                        }
                                    },
                                });
                            }
                            else
                            {
                                Debug.Log($"{Tag} {go.name}: Position 跳过（{skipReason}） centerInRoot 当前 {Fmt(unityCenter)}, 蓝湖 {Fmt(lanhuCenter)}");
                            }
                        }
                    }
                }
            }
        }

        static void BuildAnchorRebindDiff(MatchEntry m, DiffPlan plan)
        {
            var anchor = m.anchor;
            var layer = m.newLayer;
            // 任何元数据字段不同就需要重绑（策略 2/3 必然 layerId 改变）
            bool changed = anchor.lanhuLayerId != layer.id
                || anchor.lanhuLayerName != layer.name
                || anchor.lanhuParentName != layer.parentName
                || anchor.lanhuLayerPath != layer.absolutePath
                || anchor.lanhuLayerType != layer.type;
            if (!changed) return;

            plan.fieldDiffs.Add(new FieldDiff
            {
                anchor = anchor,
                go = anchor.gameObject,
                field = DiffField.AnchorRebind,
                description = $"anchor 重绑：layerId {anchor.lanhuLayerId} → {layer.id} (策略 {(int)m.strategy})",
                selected = true,
                apply = () =>
                {
                    anchor.lanhuLayerId    = layer.id;
                    anchor.lanhuLayerName  = layer.name;
                    anchor.lanhuParentName = layer.parentName;
                    anchor.lanhuLayerPath  = layer.absolutePath;
                    anchor.lanhuLayerType  = layer.type;
                },
            });
        }

        /// <summary>
        /// 参考 prefab 的 anchor 索引项。dup=true 表示同 layerId 在参考 prefab 上有 ≥2 个 anchor，已取首个。
        /// 同时缓存该 anchor 上常用的 UI 组件，避免后续重复 GetComponent。
        /// </summary>
        class RefAnchorEntry
        {
            public LanhuAnchor anchor;
            public bool dup;
            public string anchorPath;

            // Image 同步用
            public Image image;

            // 文本节点残留特效清理用：直接看参考侧的组件实例。
            public Text text;
#if HAS_TMP
            public TextMeshProUGUI tmp;
#endif
            public Outline[] outlines;
            public Shadow[] shadows;
            public LegacyTextGradient[] gradients;
        }

        /// <summary>
        /// 用 layerId 索引参考 prefab 上的 anchor + 常用 UI 组件。
        /// - 同 layerId 出现 ≥2 个 anchor → 取首个并 dup=true，description 里加警示
        /// - anchor 节点没有某组件 → 对应字段为 null / 空数组（仍然进表，便于诊断）
        /// </summary>
        static Dictionary<string, RefAnchorEntry> BuildReferenceAnchorIndex(GameObject refRoot)
        {
            var dict = new Dictionary<string, RefAnchorEntry>(StringComparer.Ordinal);
            if (refRoot == null) return dict;

            foreach (var a in refRoot.GetComponentsInChildren<LanhuAnchor>(true))
            {
                if (a == null || string.IsNullOrEmpty(a.lanhuLayerId)) continue;
                if (dict.TryGetValue(a.lanhuLayerId, out var existed))
                {
                    existed.dup = true;
                    continue;
                }
                var go = a.gameObject;
                dict[a.lanhuLayerId] = new RefAnchorEntry
                {
                    anchor = a,
                    dup = false,
                    anchorPath = GetHierarchyPath(a.transform),
                    image = go.GetComponent<Image>(),
                    text = go.GetComponent<Text>(),
#if HAS_TMP
                    tmp = go.GetComponent<TextMeshProUGUI>(),
#endif
                    outlines = go.GetComponents<Outline>(),
                    shadows = go.GetComponents<Shadow>(),
                    gradients = go.GetComponents<LegacyTextGradient>(),
                };
            }
            return dict;
        }

        /// <summary>
        /// Image 字段比对（参考 prefab 路线）。
        /// 触发条件：anchor.allowSync 含 Image 位 + 参考 prefab 上能按 m.newLayer.id 找到对应 anchor + 该 anchor 上有 Image 组件。
        /// 输出：
        /// - sprite 不一致 → ImageSprite diff（默认不勾，可勾）
        /// - type 不一致 → ImageType diff（默认不勾，可勾；Simple ↔ 非 Simple 加 [type 变化大] 标记）
        /// - 旧节点无 Image 组件 → ImageSprite + apply=null（UI 锁勾，仅诊断展示）
        /// - 参考 prefab 没找到 / 没 Image 组件 → 完全跳过（"忽略"决策）
        /// </summary>
        static void BuildImageDiffs(MatchEntry m, DiffPlan plan, Dictionary<string, RefAnchorEntry> refIndex)
        {
            var anchor = m.anchor;
            if (!anchor.Allow(LanhuSyncMask.Image)) return;
            if (m.newLayer == null || string.IsNullOrEmpty(m.newLayer.id)) return;
            if (!refIndex.TryGetValue(m.newLayer.id, out var refEntry)) return;
            if (refEntry == null || refEntry.image == null) return; // 参考侧无 Image：忽略

            var refImage = refEntry.image;
            var go = anchor.gameObject;
            var oldImage = go.GetComponent<Image>();

            string dupTag = refEntry.dup ? $" [参考 prefab 同 layerId 多个节点，取首个: {refEntry.anchorPath}]" : "";

            // —— 旧节点无 Image：单独一条 Miss 行（不可勾） ——
            if (oldImage == null)
            {
                var refSpriteName = refImage.sprite != null ? refImage.sprite.name : "(null)";
                plan.fieldDiffs.Add(new FieldDiff
                {
                    anchor = anchor,
                    go = go,
                    field = DiffField.ImageSprite,
                    description = $"sprite: [Miss: 旧节点无 Image 组件] → {refSpriteName}{dupTag}",
                    selected = false,
                    apply = null, // 不可同步：UI 端 DisabledScope 锁勾，Apply 端跳过
                });
                return;
            }

            // —— Sprite 比对 ——
            string oldFp = SpriteFingerprint(oldImage.sprite);
            string newFp = SpriteFingerprint(refImage.sprite);
            if (!string.Equals(oldFp, newFp, StringComparison.Ordinal))
            {
                // 决策"忽略应清空"：参考侧无 sprite 但旧侧有 → 不报 diff
                if (refImage.sprite == null)
                {
                    // 仅诊断日志，不进 plan
                    Debug.Log($"{Tag} {GetHierarchyPath(go.transform)}: 参考 prefab 无 sprite 而旧节点有，按 [忽略应清空] 策略跳过");
                }
                else
                {
                    var oldName = oldImage.sprite != null ? oldImage.sprite.name : "(null)";
                    var newName = refImage.sprite.name;
                    var captured = refImage.sprite;
                    plan.fieldDiffs.Add(new FieldDiff
                    {
                        anchor = anchor,
                        go = go,
                        field = DiffField.ImageSprite,
                        description = $"sprite: {oldName} → {newName}{dupTag}",
                        selected = false, // 默认不勾
                        apply = () =>
                        {
                            var img = go.GetComponent<Image>();
                            if (img != null) img.sprite = captured;
                        },
                    });
                }
            }

            // —— Image.type 比对（与 sprite 独立勾选） ——
            if (oldImage.type != refImage.type)
            {
                var captured = refImage.type;
                bool bigChange = (oldImage.type == Image.Type.Simple) != (refImage.type == Image.Type.Simple);
                string typeTag = bigChange ? " [type 变化大，注意视觉验证]" : "";
                plan.fieldDiffs.Add(new FieldDiff
                {
                    anchor = anchor,
                    go = go,
                    field = DiffField.ImageType,
                    description = $"type: {oldImage.type} → {refImage.type}{typeTag}{dupTag}",
                    selected = false,
                    apply = () =>
                    {
                        var img = go.GetComponent<Image>();
                        if (img != null) img.type = captured;
                    },
                });
            }
        }

        /// <summary>
        /// 文本节点残留特效组件清理（参考 prefab 路线）。
        /// 触发条件：matched + textLayer + 参考 prefab 上能按 m.newLayer.id 找到对应 anchor + 旧节点上有该 effect + 参考侧无该 effect。
        /// 现有 BuildLegacyTextDiffs 已生成 OutlineLegacy / GradientLegacy diff 时跳过对应类型，避免冗余（方案 X）。
        /// 默认全部不勾，删除不可逆。
        /// </summary>
        static void BuildEffectRemoveDiffs(MatchEntry m, DiffPlan plan, Dictionary<string, RefAnchorEntry> refIndex)
        {
            if (m.newLayer == null || string.IsNullOrEmpty(m.newLayer.id)) return;
            if (!string.Equals(m.newLayer.type, "textLayer", StringComparison.Ordinal)) return;
            if (!refIndex.TryGetValue(m.newLayer.id, out var refEntry)) return;
            if (refEntry == null || refEntry.anchor == null) return;

            var anchor = m.anchor;
            var go = anchor.gameObject;

            // 文本组件类型不一致跳过：参考侧 TMP / 目标侧 Legacy（或反向）时，Effect Remove 必误报
            //（Legacy 的外挂 Outline/Shadow/LegacyTextGradient 在 TMP 节点上永远不存在）。
            bool targetHasText = go.GetComponent<Text>() != null;
            bool refHasText = refEntry.text != null;
#if HAS_TMP
            bool targetHasTmp = go.GetComponent<TextMeshProUGUI>() != null;
            bool refHasTmp = refEntry.tmp != null;
#else
            bool targetHasTmp = false;
            bool refHasTmp = false;
#endif
            if ((targetHasText && refHasTmp && !refHasText)
                || (targetHasTmp && refHasText && !refHasTmp))
            {
                return;
            }

            string dupTag = refEntry.dup ? $" [参考 prefab 同 layerId 多个节点，取首个: {refEntry.anchorPath}]" : "";

            // —— Outline ——
            var oldOutlines = go.GetComponents<Outline>();
            int oldOutlineCount = 0;
            foreach (var o in oldOutlines)
                if (o != null && o.GetType() == typeof(Outline)) oldOutlineCount++;
            if (oldOutlineCount > 0 && !ReferenceHasOutline(refEntry))
            {
                bool covered = false;
                foreach (var fd in plan.fieldDiffs)
                    if (fd.anchor == anchor && fd.field == DiffField.OutlineLegacy) { covered = true; break; }
                if (!covered)
                {
                    plan.fieldDiffs.Add(new FieldDiff
                    {
                        anchor = anchor,
                        go = go,
                        field = DiffField.OutlineRemove,
                        description = $"outline: 旧有 {oldOutlineCount} 个 Outline → 参考侧无（参考节点无 Outline 组件），写盘删除组件{dupTag}",
                        selected = false,
                        apply = () =>
                        {
                            foreach (var o in go.GetComponents<Outline>())
                                if (o != null && o.GetType() == typeof(Outline)) SafeDestroy(o);
                        },
                    });
                }
            }

            // —— Shadow（精确类型，排除 Outline 子类） ——
            int oldShadowCount = 0;
            foreach (var s in go.GetComponents<Shadow>())
                if (s != null && s.GetType() == typeof(Shadow)) oldShadowCount++;
            if (oldShadowCount > 0 && !ReferenceHasShadow(refEntry))
            {
                plan.fieldDiffs.Add(new FieldDiff
                {
                    anchor = anchor,
                    go = go,
                    field = DiffField.ShadowRemove,
                    description = $"shadow: 旧有 {oldShadowCount} 个 Shadow → 参考侧无（参考节点无 Shadow 组件），写盘删除组件{dupTag}",
                    selected = false,
                    apply = () =>
                    {
                        foreach (var s in go.GetComponents<Shadow>())
                            if (s != null && s.GetType() == typeof(Shadow)) SafeDestroy(s);
                    },
                });
            }

            // —— LegacyTextGradient ——
            var oldGradients = go.GetComponents<LegacyTextGradient>();
            if (oldGradients.Length > 0 && !ReferenceHasGradient(refEntry))
            {
                bool covered = false;
                foreach (var fd in plan.fieldDiffs)
                    if (fd.anchor == anchor && fd.field == DiffField.GradientLegacy) { covered = true; break; }
                if (!covered)
                {
                    plan.fieldDiffs.Add(new FieldDiff
                    {
                        anchor = anchor,
                        go = go,
                        field = DiffField.GradientRemove,
                        description = $"gradient: 旧有 {oldGradients.Length} 个 LegacyTextGradient → 参考侧无（参考节点无 LegacyTextGradient 组件），写盘删除组件{dupTag}",
                        selected = false,
                        apply = () =>
                        {
                            foreach (var g in go.GetComponents<LegacyTextGradient>())
                                SafeDestroy(g);
                        },
                    });
                }
            }
        }

        /// <summary>参考侧是否有 Outline 效果（精确类型，排除 Shadow 子类）。</summary>
        static bool ReferenceHasOutline(RefAnchorEntry refEntry)
        {
            if (refEntry.outlines == null) return false;
            foreach (var o in refEntry.outlines)
                if (o != null && o.GetType() == typeof(Outline)) return true;
            return false;
        }

        /// <summary>参考侧是否有 Shadow 效果（精确类型）。</summary>
        static bool ReferenceHasShadow(RefAnchorEntry refEntry)
        {
            if (refEntry.shadows == null) return false;
            foreach (var s in refEntry.shadows)
                if (s != null && s.GetType() == typeof(Shadow)) return true;
            return false;
        }

        /// <summary>参考侧是否有 LegacyTextGradient。</summary>
        static bool ReferenceHasGradient(RefAnchorEntry refEntry)
        {
            return refEntry.gradients != null && refEntry.gradients.Length > 0;
        }

        /// <summary>Sprite 指纹：assetGUID + "|" + sprite.name；与 LanhuPrefabMigrator 一致。</summary>
        static string SpriteFingerprint(Sprite sprite)
        {
            if (sprite == null) return "";
            var path = AssetDatabase.GetAssetPath(sprite);
            var guid = string.IsNullOrEmpty(path) ? "" : AssetDatabase.AssetPathToGUID(path);
            return guid + "|" + (sprite.name ?? "");
        }

        #endregion

        #region Apply

        public static int Apply(DiffPlan plan, GameObject prefabRoot, string newJsonMd5,
            SyncOptions syncOptions = null)
        {
            if (plan == null || prefabRoot == null) return 0;
            syncOptions ??= new SyncOptions();

            int applied = 0;

            // 1) 字段差
            foreach (var d in plan.fieldDiffs)
            {
                if (!d.selected || d.apply == null) continue;
                d.apply();
                applied++;
                if (d.go != null) EditorUtility.SetDirty(d.go);
            }

            // 2) 更新 LanhuPrefabSource 元数据
            var src = plan.source ?? prefabRoot.GetComponent<LanhuPrefabSource>();
            if (src != null)
            {
                if (!string.IsNullOrEmpty(plan.newSourceUrl)) src.sourceUrl = plan.newSourceUrl;
                src.lastSyncJsonMd5 = newJsonMd5 ?? "";
                src.lastSyncTime = DateTime.UtcNow.ToString("o");
                src.lastSyncOperator = Environment.UserName ?? "";
                EditorUtility.SetDirty(prefabRoot);
            }

            return applied;
        }

        #endregion

        #region 工具

        /// <summary>
        /// 在同步阶段提供给 stroke / gradient 策略使用的最小化 BuildContext。
        /// sx/sy=1：策略中的 borderWidth × Mathf.Min(sx,sy) 公式直接用蓝湖原值，
        /// 假设 prefab 顶层 RectTransform 的尺寸与蓝湖 board 1:1，与 LanhuUIPrefabBuilder
        /// 在 EnsureCanvas 时设置 referenceResolution = (designW, designH) 一致。
        /// </summary>
        static BuildContext MakeSyncBuildContext()
        {
            return new BuildContext
            {
                sx = 1f,
                sy = 1f,
                deviceScale = 1f,
                importTexts = true,
                importSlices = true,
            };
        }

        /// <summary>编辑器/运行期通用的安全销毁。</summary>
        static void SafeDestroy(UnityEngine.Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying)
                UnityEngine.Object.Destroy(obj);
            else
                UnityEngine.Object.DestroyImmediate(obj);
        }

        /// <summary>
        /// 仅查直接父 transform 上的 anchor。父是空容器（无 anchor）则返回 null —— 不沿链向上找，
        /// 因为祖先 anchor 对应的 layer 与当前节点的几何父子关系不一致，会算出错位的 ParentRect。
        /// </summary>
        static LanhuAnchor FindDirectParentAnchor(Transform t)
        {
            if (t == null || t.parent == null) return null;
            return t.parent.GetComponent<LanhuAnchor>();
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

        static bool ColorApproxEq(Color a, Color b)
        {
            const float eps = 1.5f / 255f;
            return Mathf.Abs(a.r - b.r) < eps
                && Mathf.Abs(a.g - b.g) < eps
                && Mathf.Abs(a.b - b.b) < eps
                && Mathf.Abs(a.a - b.a) < eps;
        }

        static bool VecApproxEq(Vector2 a, Vector2 b, float eps)
            => Mathf.Abs(a.x - b.x) < eps && Mathf.Abs(a.y - b.y) < eps;

        /// <summary>
        /// 检查 child → root（含）的整条 transform 父链上是否存在 localScale ≠ (1,1,1)
        /// 或 localRotation ≠ identity 的节点。当前 Position diff 反算公式不支持这两种变换，
        /// 命中则上层应跳过 Position diff 并 LogWarning。
        /// </summary>
        static bool HasNonIdentityScaleOrRotationOnPath(RectTransform child, Transform root)
        {
            const float scaleEps = 1e-4f;
            Transform t = child != null ? child.transform : null;
            while (t != null)
            {
                Vector3 s = t.localScale;
                if (Mathf.Abs(s.x - 1f) > scaleEps
                    || Mathf.Abs(s.y - 1f) > scaleEps
                    || Mathf.Abs(s.z - 1f) > scaleEps)
                    return true;
                // localRotation == identity 比较：Quaternion.Dot ≈ 1
                if (Mathf.Abs(Quaternion.Dot(t.localRotation, Quaternion.identity)) < 0.99999f)
                    return true;
                if (t == root) return false;
                t = t.parent;
            }
            return false;
        }

        /// <summary>
        /// 计算 child 中心在 prefab 顶层（带 LanhuPrefabSource 的根）局部坐标系下的位置。
        /// 顶层局部 = 中心原点、y 向上；调用方负责保证 prefabRoot 已通过 LoadPrefabContents
        /// 挂到临时 Canvas 下并 force-stretch 撑满（sizeDelta=boardW×boardH），
        /// 才能让 TransformPoint / InverseTransformPoint 给出与蓝湖 board 坐标系一致的值。
        /// </summary>
        static Vector2 GetCenterInRootLocal(RectTransform childRt, RectTransform rootRt)
        {
            // child 中心相对 child 自身原点（pivot 点）的偏移
            Vector3 childCenterLocal = (Vector3)((Vector2.one * 0.5f - childRt.pivot) * childRt.rect.size);
            Vector3 worldCenter = childRt.TransformPoint(childCenterLocal);
            Vector3 rootLocal = rootRt.InverseTransformPoint(worldCenter);
            return new Vector2(rootLocal.x, rootLocal.y);
        }

        /// <summary>
        /// 蓝湖图层中心（artboard 左上原点、y 向下）→ prefab 顶层局部坐标（中心原点、y 向上）。
        /// 假设 prefab 顶层 RectTransform 即 artboard，pivot=(0.5,0.5)，rect 尺寸 ≈ boardWidth × boardHeight。
        /// </summary>
        static Vector2 LanhuCenterInRootLocal(SketchLayer layer, float boardW, float boardH)
        {
            float cx = layer.left + layer.width  * 0.5f;
            float cy = layer.top  + layer.height * 0.5f;
            return new Vector2(cx - boardW * 0.5f, -(cy - boardH * 0.5f));
        }

        /// <summary>
        /// 把目标中心点（在 prefab 顶层局部坐标下）反算成 child 应有的 anchoredPosition。
        /// 仅支持点 anchor（anchorMin == anchorMax）；stretch 模式公式不同，跳过 + 写日志。
        /// </summary>
        static bool TryConvertRootCenterToAnchoredPos(
            RectTransform childRt, RectTransform rootRt, Vector2 targetCenterInRootLocal,
            out Vector2 anchoredPos, out string skipReason)
        {
            anchoredPos = default;
            skipReason = null;

            var parentRt = childRt.parent as RectTransform;
            if (parentRt == null)
            {
                skipReason = "父不是 RectTransform";
                return false;
            }
            if (childRt.anchorMin != childRt.anchorMax)
            {
                skipReason = "child 为 stretch anchor，反算暂不支持";
                return false;
            }

            // 根局部 → 世界 → child 直接父局部（处理父链上的 rotation/scale）
            Vector3 worldCenter = rootRt.TransformPoint(new Vector3(targetCenterInRootLocal.x, targetCenterInRootLocal.y, 0f));
            Vector3 localInParent3 = parentRt.InverseTransformPoint(worldCenter);
            Vector2 childCenterInParent = new Vector2(localInParent3.x, localInParent3.y);

            // child 中心 → child pivot 点（pivot 在 child 矩形内的偏移）
            Vector2 childPivotInParent = childCenterInParent - (Vector2.one * 0.5f - childRt.pivot) * childRt.rect.size;
            // 点 anchor 时，anchor 中心在 parent 局部下的位置 = (anchorCenter - parent.pivot) * parent.size
            Vector2 anchorCenter = (childRt.anchorMin + childRt.anchorMax) * 0.5f;
            Vector2 anchorPosInParent = (anchorCenter - parentRt.pivot) * parentRt.rect.size;

            anchoredPos = childPivotInParent - anchorPosInParent;
            return true;
        }

        public static string ColorHex(Color c)
        {
            var c32 = (Color32)c;
            return $"#{c32.r:X2}{c32.g:X2}{c32.b:X2}{(c32.a < 255 ? c32.a.ToString("X2") : "")}";
        }

        static string Fmt(Vector2 v) => $"({v.x:F1},{v.y:F1})";

        static string Truncate(string s, int max = 24)
        {
            if (string.IsNullOrEmpty(s)) return "";
            if (s.Length <= max) return s;
            return s.Substring(0, max) + "…";
        }

        static void FillMatchEntryCache(List<MatchEntry> list, Transform rootTr = null)
        {
            if (list == null) return;
            foreach (var m in list)
            {
                if (m == null || m.anchor == null) continue;
                if (m.cachedLayerId == null) m.cachedLayerId = m.anchor.lanhuLayerId;
                if (m.cachedLayerName == null) m.cachedLayerName = m.anchor.lanhuLayerName;
                // BuildMatchPlan 里 anchorPath 是用 GetHierarchyPath 算的，那时 instance 已挂在临时 Canvas 下，
                // 路径会带 "LanhuSync_TempCanvas/" 前缀。统一改写成「相对 prefabRoot 的路径」。
                if (rootTr != null && m.anchor != null && m.anchor.transform != null)
                    m.anchorPath = GetPathRelativeTo(m.anchor.transform, rootTr);
            }
        }

        public static string GetHierarchyPath(Transform t)
        {
            if (t == null) return "";
            var sb = new System.Text.StringBuilder(t.name);
            var p = t.parent;
            while (p != null)
            {
                sb.Insert(0, "/");
                sb.Insert(0, p.name);
                p = p.parent;
            }
            return sb.ToString();
        }

        /// <summary>
        /// 计算 t 相对 root（含）的层级路径，格式 "rootName/Child/Subchild"。
        /// 与 GetHierarchyPath 不同：不会一直走到场景最顶层（避免 LoadPrefabContents+临时 Canvas 时
        /// 把 "LanhuSync_TempCanvas/" 之类的临时父节点名带进路径）。
        /// </summary>
        public static string GetPathRelativeTo(Transform t, Transform root)
        {
            if (t == null || root == null) return "";
            if (t == root) return root.name;
            var sb = new System.Text.StringBuilder(t.name);
            var p = t.parent;
            while (p != null && p != root)
            {
                sb.Insert(0, "/");
                sb.Insert(0, p.name);
                p = p.parent;
            }
            if (p == root)
            {
                sb.Insert(0, "/");
                sb.Insert(0, root.name);
                return sb.ToString();
            }
            // t 不在 root 的子树里：兜底用 GetHierarchyPath 全路径
            return GetHierarchyPath(t);
        }

        #endregion
    }
}
#endif
