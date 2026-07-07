// 该文件由Cursor 自动生成
#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LanHuTransform.Runtime;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace LanHuTransform.Editor
{
    #region 数据结构

    /// <summary>叶节点 anchor 的类型。v1 仅支持 Image / Text。</summary>
    public enum AnchorEntryKind { Image, Text }

    /// <summary>单条 anchor 条目的最终状态。</summary>
    public enum AnchorEntryStatus
    {
        Hit,   // 旧 prefab 找到匹配节点（图片可能 1→N）
        Skip,  // 由于歧义（新多 / 旧多）整体跳过
        Miss,  // 旧 prefab 中找不到对应节点
    }

    /// <summary>根节点 LanhuPrefabSource 复制条目。</summary>
    public class SourcePlanEntry
    {
        public bool createNew;          // true=旧 prefab 上没有，需要 AddComponent
        public string sourceUrl;
        public string projectName;
        public string designName;
        public string imageId;
        public string lastSyncJsonMd5;
        public string lastSyncTime;
        public string lastSyncOperator;
    }

    /// <summary>单条 LanhuAnchor 复制条目。一对多复制时同 newAnchor 会展开成多条。</summary>
    public class AnchorPlanEntry
    {
        public AnchorEntryKind kind;
        public AnchorEntryStatus status;

        public string newNodePath;          // 新 prefab 上的节点路径（相对 prefab 根）
        public string oldNodePath;          // 旧 prefab 上的目标节点路径（Hit 时填）
        public string fingerprint;          // 显示用：Image -> "spriteName"; Text -> "text 内容"
        public string skipReason;           // Skip / Miss 时的说明

        public bool oldHasAnchor;           // Hit 时：旧节点上是否已挂 anchor
        public LanhuSyncMask oldAllowSync;  // Hit 时：旧节点已有 anchor 的 allowSync（保留用）
        public LanhuSyncMask newAllowSync;  // Hit 时：新节点 anchor 的 allowSync（旧无 anchor 时用此值）

        // 要写入旧节点的元数据（来源于新 prefab 的 LanhuAnchor）
        public string lanhuLayerId;
        public string lanhuLayerName;
        public string lanhuParentName;
        public string lanhuLayerPath;
        public string lanhuLayerType;
    }

    /// <summary>一对旧/新 prefab 的迁移计划。</summary>
    public class PrefabPair
    {
        public string name;          // 文件名（不含扩展）
        public string oldPath;
        public string newPath;
        public SourcePlanEntry source;
        public List<AnchorPlanEntry> anchors = new();
    }

    /// <summary>一次迁移操作的总计划。</summary>
    public class MigrationPlan
    {
        public string oldDir;
        public string newDir;
        public List<PrefabPair> pairs = new();           // 一对一命中
        public List<string> namingErrors = new();        // 同名重复 / 找不到 / 等
    }

    #endregion

    /// <summary>
    /// 旧预设迁移工具。
    /// 用途：扫描旧手工搭建的预设目录，按文件名匹配蓝湖生成的同名预设，
    /// 自动给旧预设挂载 LanhuPrefabSource 与 LanhuAnchor，使其可纳入增量同步流程。
    ///
    /// 匹配规则（v1）：
    /// 1) 旧/新目录均按文件名（去扩展）匹配，重复 → LogError 跳过；
    /// 2) 根节点：覆盖式挂载 LanhuPrefabSource（7 字段全量复制）；
    /// 3) Image 节点：(spriteGuid + spriteName) 指纹；
    ///    - 新 prefab 同指纹多个 anchor → 跳过；
    ///    - 旧 prefab 同指纹多个节点 → 全部挂同份元数据；
    /// 4) Text 节点（仅 uGUI Text）：text.text 指纹；
    ///    - 新 prefab 同指纹多个 anchor → 跳过；
    ///    - 旧 prefab 同指纹 0 / ≥2 → 跳过；
    /// 5) 其他类型节点（容器 / 形状 / mask）→ 跳过；
    /// 6) 旧 prefab 已有 LanhuAnchor → 覆盖元数据，保留 allowSync。
    /// </summary>
    public static class LanhuPrefabMigrator
    {
        const string Tag = "[LanhuMigrator]";

        #region Build（只读，构建 plan）

        public static MigrationPlan Build(string oldDir, string newDir)
        {
            var plan = new MigrationPlan { oldDir = oldDir ?? "", newDir = newDir ?? "" };

            if (string.IsNullOrEmpty(oldDir) || !AssetDatabase.IsValidFolder(oldDir))
            {
                plan.namingErrors.Add($"OldDir 无效: {oldDir}");
                return plan;
            }
            if (string.IsNullOrEmpty(newDir) || !AssetDatabase.IsValidFolder(newDir))
            {
                plan.namingErrors.Add($"NewDir 无效: {newDir}");
                return plan;
            }

            var oldByName = ScanPrefabs(oldDir);
            var newByName = ScanPrefabs(newDir);

            // 旧目录同名重复：LogError，整体跳过该名
            var dupOld = oldByName.Where(kv => kv.Value.Count >= 2).ToList();
            foreach (var kv in dupOld)
            {
                var msg = $"OldDir 中存在 {kv.Value.Count} 个同名 prefab \"{kv.Key}\"：\n  - " +
                          string.Join("\n  - ", kv.Value);
                Debug.LogError($"{Tag} {msg}");
                plan.namingErrors.Add(msg);
            }
            // 新目录同名重复：LogError，整体跳过该名
            var dupNew = newByName.Where(kv => kv.Value.Count >= 2).ToList();
            foreach (var kv in dupNew)
            {
                var msg = $"NewDir 中存在 {kv.Value.Count} 个同名 prefab \"{kv.Key}\"：\n  - " +
                          string.Join("\n  - ", kv.Value);
                Debug.LogError($"{Tag} {msg}");
                plan.namingErrors.Add(msg);
            }

            int total = oldByName.Count;
            int idx = 0;
            try
            {
                foreach (var kv in oldByName)
                {
                    idx++;
                    var name = kv.Key;
                    var oldPaths = kv.Value;

                    EditorUtility.DisplayProgressBar("[LanhuMigrator] 构建预览",
                        $"({idx}/{total}) {name}", total > 0 ? (float)idx / total : 1f);

                    if (oldPaths.Count >= 2) continue; // 已 LogError
                    var oldPath = oldPaths[0];

                    if (!newByName.TryGetValue(name, out var newPaths))
                    {
                        plan.namingErrors.Add($"NewDir 未找到同名 prefab：{name}（旧={oldPath}）");
                        continue;
                    }
                    if (newPaths.Count >= 2) continue; // 已 LogError
                    var newPath = newPaths[0];

                    var pair = BuildPair(name, oldPath, newPath);
                    if (pair != null) plan.pairs.Add(pair);
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }

            return plan;
        }

        static Dictionary<string, List<string>> ScanPrefabs(string folder)
        {
            var dict = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var guids = AssetDatabase.FindAssets("t:Prefab", new[] { folder });
            foreach (var g in guids)
            {
                var path = AssetDatabase.GUIDToAssetPath(g);
                if (string.IsNullOrEmpty(path)) continue;
                var name = Path.GetFileNameWithoutExtension(path);
                if (!dict.TryGetValue(name, out var list))
                {
                    list = new List<string>();
                    dict[name] = list;
                }
                list.Add(path);
            }
            return dict;
        }

        static PrefabPair BuildPair(string name, string oldPath, string newPath)
        {
            var oldRoot = AssetDatabase.LoadAssetAtPath<GameObject>(oldPath);
            var newRoot = AssetDatabase.LoadAssetAtPath<GameObject>(newPath);
            if (oldRoot == null || newRoot == null)
            {
                Debug.LogError($"{Tag} 加载失败：old={oldPath} new={newPath}");
                return null;
            }

            var pair = new PrefabPair { name = name, oldPath = oldPath, newPath = newPath };

            // —— Source ——
            var newSrc = newRoot.GetComponent<LanhuPrefabSource>();
            if (newSrc == null)
            {
                Debug.LogWarning($"{Tag} 新 prefab 根上没有 LanhuPrefabSource，跳过 source 复制：{newPath}");
            }
            else
            {
                var oldSrc = oldRoot.GetComponent<LanhuPrefabSource>();
                pair.source = new SourcePlanEntry
                {
                    createNew = oldSrc == null,
                    sourceUrl = newSrc.sourceUrl ?? "",
                    projectName = newSrc.projectName ?? "",
                    designName = newSrc.designName ?? "",
                    imageId = newSrc.imageId ?? "",
                    lastSyncJsonMd5 = newSrc.lastSyncJsonMd5 ?? "",
                    lastSyncTime = newSrc.lastSyncTime ?? "",
                    lastSyncOperator = newSrc.lastSyncOperator ?? "",
                };
            }

            // —— Anchors ——
            BuildAnchorEntries(pair, oldRoot.transform, newRoot.transform);

            return pair;
        }

        /// <summary>
        /// 收集 newRoot 下所有挂了 LanhuAnchor 的节点（按 Image / Text 分类，其他跳过），
        /// 与 oldRoot 中的同类节点用指纹匹配，输出 AnchorPlanEntry 列表。
        /// </summary>
        static void BuildAnchorEntries(PrefabPair pair, Transform oldRoot, Transform newRoot)
        {
            var newAnchors = newRoot.GetComponentsInChildren<LanhuAnchor>(true);

            // 按 (kind, fingerprint) 分组检测新 prefab 内部歧义
            var newImageGroups = new Dictionary<string, List<LanhuAnchor>>(StringComparer.Ordinal);
            var newTextGroups = new Dictionary<string, List<LanhuAnchor>>(StringComparer.Ordinal);

            foreach (var a in newAnchors)
            {
                if (a == null) continue;
                var go = a.gameObject;
                var img = go.GetComponent<Image>();
                if (img != null && img.sprite != null)
                {
                    var fp = ImageFingerprint(img);
                    if (!newImageGroups.TryGetValue(fp, out var bag))
                    {
                        bag = new List<LanhuAnchor>();
                        newImageGroups[fp] = bag;
                    }
                    bag.Add(a);
                    continue;
                }

                var text = go.GetComponent<Text>();
                if (text != null)
                {
                    var fp = TextFingerprint(text);
                    if (string.IsNullOrEmpty(fp)) continue; // 空文本跳过（无指纹）
                    if (!newTextGroups.TryGetValue(fp, out var bag))
                    {
                        bag = new List<LanhuAnchor>();
                        newTextGroups[fp] = bag;
                    }
                    bag.Add(a);
                    continue;
                }
                // 其他类型（containerLayer / shapeLayer / maskImage…）：跳过，不进入 plan
            }

            // —— 旧 prefab 索引：按 (kind, fingerprint) 收集所有节点 ——
            var oldImageIndex = new Dictionary<string, List<Image>>(StringComparer.Ordinal);
            foreach (var img in oldRoot.GetComponentsInChildren<Image>(true))
            {
                if (img == null || img.sprite == null) continue;
                var fp = ImageFingerprint(img);
                if (!oldImageIndex.TryGetValue(fp, out var bag))
                {
                    bag = new List<Image>();
                    oldImageIndex[fp] = bag;
                }
                bag.Add(img);
            }
            var oldTextIndex = new Dictionary<string, List<Text>>(StringComparer.Ordinal);
            foreach (var t in oldRoot.GetComponentsInChildren<Text>(true))
            {
                if (t == null) continue;
                var fp = TextFingerprint(t);
                if (string.IsNullOrEmpty(fp)) continue;
                if (!oldTextIndex.TryGetValue(fp, out var bag))
                {
                    bag = new List<Text>();
                    oldTextIndex[fp] = bag;
                }
                bag.Add(t);
            }

            // —— Image 处理 ——
            foreach (var kv in newImageGroups)
            {
                var fp = kv.Key;
                var newAs = kv.Value;
                if (newAs.Count >= 2)
                {
                    // 新 prefab 内部歧义 → 整组 Skip
                    foreach (var na in newAs)
                    {
                        pair.anchors.Add(MakeSkipEntry(AnchorEntryKind.Image, na, oldRoot, fp,
                            $"新 prefab 中 {newAs.Count} 个 anchor 共用同一 sprite 指纹"));
                    }
                    continue;
                }

                var newAnchor = newAs[0];
                if (!oldImageIndex.TryGetValue(fp, out var oldList) || oldList.Count == 0)
                {
                    pair.anchors.Add(MakeMissEntry(AnchorEntryKind.Image, newAnchor, oldRoot, fp,
                        "旧 prefab 中无引用相同 sprite 的 Image 节点"));
                    continue;
                }
                // 1 → N：每个旧节点都挂同份元数据
                foreach (var oldImg in oldList)
                {
                    pair.anchors.Add(MakeHitEntry(AnchorEntryKind.Image, newAnchor, oldRoot, oldImg.transform, fp));
                }
            }

            // —— Text 处理 ——
            foreach (var kv in newTextGroups)
            {
                var fp = kv.Key;
                var newAs = kv.Value;
                if (newAs.Count >= 2)
                {
                    foreach (var na in newAs)
                    {
                        pair.anchors.Add(MakeSkipEntry(AnchorEntryKind.Text, na, oldRoot, fp,
                            $"新 prefab 中 {newAs.Count} 个 anchor 共用同一文本内容"));
                    }
                    continue;
                }

                var newAnchor = newAs[0];
                if (!oldTextIndex.TryGetValue(fp, out var oldList) || oldList.Count == 0)
                {
                    pair.anchors.Add(MakeMissEntry(AnchorEntryKind.Text, newAnchor, oldRoot, fp,
                        "旧 prefab 中无文本内容相同的 Text 节点"));
                    continue;
                }
                if (oldList.Count >= 2)
                {
                    pair.anchors.Add(MakeSkipEntry(AnchorEntryKind.Text, newAnchor, oldRoot, fp,
                        $"旧 prefab 中 {oldList.Count} 个 Text 节点文本相同，无法消歧"));
                    continue;
                }
                pair.anchors.Add(MakeHitEntry(AnchorEntryKind.Text, newAnchor, oldRoot, oldList[0].transform, fp));
            }
        }

        static AnchorPlanEntry MakeHitEntry(AnchorEntryKind kind, LanhuAnchor newAnchor,
            Transform oldRoot, Transform oldNode, string fingerprint)
        {
            var oldAnchor = oldNode.GetComponent<LanhuAnchor>();
            return new AnchorPlanEntry
            {
                kind = kind,
                status = AnchorEntryStatus.Hit,
                newNodePath = RelativePath(newAnchor.transform),
                oldNodePath = RelativePath(oldNode),
                fingerprint = fingerprint,
                oldHasAnchor = oldAnchor != null,
                oldAllowSync = oldAnchor != null ? oldAnchor.allowSync : LanhuSyncMask.All,
                newAllowSync = newAnchor.allowSync,
                lanhuLayerId = newAnchor.lanhuLayerId ?? "",
                lanhuLayerName = newAnchor.lanhuLayerName ?? "",
                lanhuParentName = newAnchor.lanhuParentName ?? "",
                lanhuLayerPath = newAnchor.lanhuLayerPath ?? "",
                lanhuLayerType = newAnchor.lanhuLayerType ?? "",
            };
        }

        static AnchorPlanEntry MakeSkipEntry(AnchorEntryKind kind, LanhuAnchor newAnchor,
            Transform oldRoot, string fingerprint, string reason)
        {
            return new AnchorPlanEntry
            {
                kind = kind,
                status = AnchorEntryStatus.Skip,
                newNodePath = RelativePath(newAnchor.transform),
                fingerprint = fingerprint,
                skipReason = reason,
                lanhuLayerId = newAnchor.lanhuLayerId ?? "",
                lanhuLayerName = newAnchor.lanhuLayerName ?? "",
                lanhuLayerType = newAnchor.lanhuLayerType ?? "",
            };
        }

        static AnchorPlanEntry MakeMissEntry(AnchorEntryKind kind, LanhuAnchor newAnchor,
            Transform oldRoot, string fingerprint, string reason)
        {
            return new AnchorPlanEntry
            {
                kind = kind,
                status = AnchorEntryStatus.Miss,
                newNodePath = RelativePath(newAnchor.transform),
                fingerprint = fingerprint,
                skipReason = reason,
                lanhuLayerId = newAnchor.lanhuLayerId ?? "",
                lanhuLayerName = newAnchor.lanhuLayerName ?? "",
                lanhuLayerType = newAnchor.lanhuLayerType ?? "",
            };
        }

        static string ImageFingerprint(Image img)
        {
            var sprite = img.sprite;
            if (sprite == null) return "";
            var path = AssetDatabase.GetAssetPath(sprite);
            var guid = string.IsNullOrEmpty(path) ? "" : AssetDatabase.AssetPathToGUID(path);
            return guid + "|" + (sprite.name ?? "");
        }

        static string TextFingerprint(Text text)
        {
            var s = text.text ?? "";
            return s.Trim();
        }

        /// <summary>相对 prefab 根的路径（不含根名），根节点本身返回空串。</summary>
        static string RelativePath(Transform t)
        {
            if (t == null) return "";
            var stack = new Stack<string>();
            var cur = t;
            while (cur.parent != null)
            {
                stack.Push(cur.name);
                cur = cur.parent;
            }
            return string.Join("/", stack);
        }

        static Transform FindByRelativePath(Transform root, string relativePath)
        {
            if (root == null) return null;
            if (string.IsNullOrEmpty(relativePath)) return root;
            return root.Find(relativePath);
        }

        #endregion

        #region Apply（写盘）

        /// <summary>执行 plan：每个 pair 加载 prefab，写入 source / anchors，然后保存。返回写入条目总数。</summary>
        public static int Apply(MigrationPlan plan)
        {
            if (plan == null || plan.pairs.Count == 0) return 0;

            int applied = 0;
            int total = plan.pairs.Count;
            int idx = 0;

            try
            {
                AssetDatabase.StartAssetEditing();

                foreach (var pair in plan.pairs)
                {
                    idx++;
                    EditorUtility.DisplayProgressBar("[LanhuMigrator] 写入",
                        $"({idx}/{total}) {pair.name}", total > 0 ? (float)idx / total : 1f);

                    var root = PrefabUtility.LoadPrefabContents(pair.oldPath);
                    if (root == null)
                    {
                        Debug.LogError($"{Tag} 加载失败，跳过：{pair.oldPath}");
                        continue;
                    }
                    try
                    {
                        applied += ApplyPair(pair, root);
                        PrefabUtility.SaveAsPrefabAsset(root, pair.oldPath);
                    }
                    finally
                    {
                        PrefabUtility.UnloadPrefabContents(root);
                    }
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
                EditorUtility.ClearProgressBar();
                AssetDatabase.SaveAssets();
            }

            return applied;
        }

        static int ApplyPair(PrefabPair pair, GameObject root)
        {
            int applied = 0;

            // 1) Source（覆盖 7 字段）
            if (pair.source != null)
            {
                var src = root.GetComponent<LanhuPrefabSource>();
                if (src == null) src = root.AddComponent<LanhuPrefabSource>();
                src.sourceUrl = pair.source.sourceUrl;
                src.projectName = pair.source.projectName;
                src.designName = pair.source.designName;
                src.imageId = pair.source.imageId;
                src.lastSyncJsonMd5 = pair.source.lastSyncJsonMd5;
                src.lastSyncTime = pair.source.lastSyncTime;
                src.lastSyncOperator = pair.source.lastSyncOperator;
                applied++;
            }

            // 2) Anchors（仅 Hit）
            foreach (var e in pair.anchors)
            {
                if (e.status != AnchorEntryStatus.Hit) continue;
                var node = FindByRelativePath(root.transform, e.oldNodePath);
                if (node == null)
                {
                    Debug.LogWarning($"{Tag} {pair.name}: 旧节点路径已变，跳过 {e.oldNodePath}");
                    continue;
                }

                var anchor = node.GetComponent<LanhuAnchor>();
                if (anchor == null)
                {
                    anchor = node.gameObject.AddComponent<LanhuAnchor>();
                    // 旧节点上无 anchor → allowSync 用新 prefab 的值（默认 LanhuSyncMask.All）
                    anchor.allowSync = e.newAllowSync;
                }
                // else：保留旧 allowSync，仅覆盖元数据

                anchor.lanhuLayerId = e.lanhuLayerId;
                anchor.lanhuLayerName = e.lanhuLayerName;
                anchor.lanhuParentName = e.lanhuParentName;
                anchor.lanhuLayerPath = e.lanhuLayerPath;
                anchor.lanhuLayerType = e.lanhuLayerType;
                applied++;
            }

            return applied;
        }

        #endregion
    }

    #region EditorWindow

    /// <summary>
    /// 旧预设迁移 EditorWindow。两阶段交互：
    /// - Preview：扫描两个目录、构建 MigrationPlan、列出命中/跳过/未找到清单（不写盘）。
    /// - Apply：对 plan 中的所有 pair 执行写盘。
    /// </summary>
    public class LanhuMigratorWindow : EditorWindow
    {
        const string PK_OldDir = "LanhuMigrator_OldDir";
        const string PK_NewDir = "LanhuMigrator_NewDir";

        [MenuItem("Tools/蓝湖UI/迁移旧预设…", priority = 20)]
        static void Open()
        {
            var win = GetWindow<LanhuMigratorWindow>("蓝湖 旧预设迁移");
            win.minSize = new Vector2(720, 540);
        }

        string _oldDir = "";
        string _newDir = "";
        MigrationPlan _plan;
        Vector2 _scroll;
        bool _foldErrors = true;
        Dictionary<string, bool> _foldPairs = new Dictionary<string, bool>(StringComparer.Ordinal);

        void OnEnable()
        {
            _oldDir = EditorPrefs.GetString(PK_OldDir, "Assets");
            _newDir = EditorPrefs.GetString(PK_NewDir, "Assets");
        }

        void OnGUI()
        {
            DrawHeader();
            EditorGUILayout.Space(4);
            DrawInput();
            EditorGUILayout.Space(4);
            DrawReport();
            DrawApplyBar();
        }

        void DrawHeader()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                GUILayout.Label("旧预设批量迁移：挂载 LanhuPrefabSource / LanhuAnchor", EditorStyles.boldLabel);
            }
        }

        void DrawInput()
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("1) 旧预设目录（OldDir）", EditorStyles.miniBoldLabel);
                using (new EditorGUILayout.HorizontalScope())
                {
                    _oldDir = EditorGUILayout.TextField(_oldDir);
                    if (GUILayout.Button("选择…", GUILayout.Width(80)))
                    {
                        var picked = EditorUtility.OpenFolderPanel("选择旧预设目录", _oldDir, "");
                        if (!string.IsNullOrEmpty(picked))
                        {
                            var rel = AbsoluteToAssetPath(picked);
                            if (!string.IsNullOrEmpty(rel))
                            {
                                _oldDir = rel;
                                EditorPrefs.SetString(PK_OldDir, _oldDir);
                            }
                            else
                            {
                                EditorUtility.DisplayDialog("路径无效",
                                    "目录必须位于工程的 Assets/ 下。", "OK");
                            }
                        }
                    }
                }

                EditorGUILayout.Space(2);
                EditorGUILayout.LabelField("2) 新预设目录（NewDir，蓝湖浏览器生成的目录）", EditorStyles.miniBoldLabel);
                using (new EditorGUILayout.HorizontalScope())
                {
                    _newDir = EditorGUILayout.TextField(_newDir);
                    if (GUILayout.Button("选择…", GUILayout.Width(80)))
                    {
                        var picked = EditorUtility.OpenFolderPanel("选择新预设目录", _newDir, "");
                        if (!string.IsNullOrEmpty(picked))
                        {
                            var rel = AbsoluteToAssetPath(picked);
                            if (!string.IsNullOrEmpty(rel))
                            {
                                _newDir = rel;
                                EditorPrefs.SetString(PK_NewDir, _newDir);
                            }
                            else
                            {
                                EditorUtility.DisplayDialog("路径无效",
                                    "目录必须位于工程的 Assets/ 下。", "OK");
                            }
                        }
                    }
                }

                EditorGUILayout.Space(4);
                using (new EditorGUILayout.HorizontalScope())
                {
                    using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(_oldDir) || string.IsNullOrEmpty(_newDir)))
                    {
                        if (GUILayout.Button("预览（Preview，不写盘）", GUILayout.Height(28)))
                        {
                            BuildPlan();
                        }
                    }
                    using (new EditorGUI.DisabledScope(_plan == null))
                    {
                        if (GUILayout.Button("清空结果", GUILayout.Width(80), GUILayout.Height(28)))
                        {
                            _plan = null;
                            _foldPairs.Clear();
                        }
                    }
                }
            }
        }

        void DrawReport()
        {
            if (_plan == null)
            {
                EditorGUILayout.HelpBox("点击「预览」开始扫描两个目录并生成迁移计划。", MessageType.Info);
                return;
            }

            int hitPairs = _plan.pairs.Count(p => p.source != null || p.anchors.Any(a => a.status == AnchorEntryStatus.Hit));
            int totalHitAnchors = _plan.pairs.Sum(p => p.anchors.Count(a => a.status == AnchorEntryStatus.Hit));
            int totalSkipAnchors = _plan.pairs.Sum(p => p.anchors.Count(a => a.status == AnchorEntryStatus.Skip));
            int totalMissAnchors = _plan.pairs.Sum(p => p.anchors.Count(a => a.status == AnchorEntryStatus.Miss));

            EditorGUILayout.LabelField(
                $"匹配预设：{_plan.pairs.Count} 对   有写入条目：{hitPairs}   Anchor: 命中 {totalHitAnchors} / 跳过 {totalSkipAnchors} / 未找到 {totalMissAnchors}",
                EditorStyles.miniBoldLabel);

            _scroll = EditorGUILayout.BeginScrollView(_scroll);

            // 命名错误 / 未找到
            if (_plan.namingErrors.Count > 0)
            {
                _foldErrors = EditorGUILayout.Foldout(_foldErrors,
                    $"配对错误 / 跳过 ({_plan.namingErrors.Count})", true);
                if (_foldErrors)
                {
                    using (new EditorGUI.IndentLevelScope())
                    {
                        foreach (var msg in _plan.namingErrors)
                            EditorGUILayout.LabelField(msg, EditorStyles.wordWrappedMiniLabel);
                    }
                }
            }

            // 每对 prefab
            foreach (var pair in _plan.pairs)
            {
                if (!_foldPairs.TryGetValue(pair.name, out var fold)) fold = false;
                int hit = pair.anchors.Count(a => a.status == AnchorEntryStatus.Hit);
                int skip = pair.anchors.Count(a => a.status == AnchorEntryStatus.Skip);
                int miss = pair.anchors.Count(a => a.status == AnchorEntryStatus.Miss);
                var head = $"{pair.name}    Source:{(pair.source != null ? (pair.source.createNew ? "新挂" : "覆盖") : "无")}    Anchor: {hit}+ / {skip}skip / {miss}miss";
                fold = EditorGUILayout.Foldout(fold, head, true);
                _foldPairs[pair.name] = fold;
                if (!fold) continue;

                using (new EditorGUI.IndentLevelScope())
                {
                    if (pair.source != null)
                    {
                        EditorGUILayout.LabelField(
                            $"Source: {(pair.source.createNew ? "新挂" : "覆盖")}  imageId={pair.source.imageId}  designName={pair.source.designName}",
                            EditorStyles.miniLabel);
                    }
                    foreach (var e in pair.anchors)
                    {
                        var marker = e.status == AnchorEntryStatus.Hit ? "+"
                                   : e.status == AnchorEntryStatus.Skip ? "-skip"
                                   : "-miss";
                        var kind = e.kind == AnchorEntryKind.Image ? "Img" : "Txt";
                        string line;
                        if (e.status == AnchorEntryStatus.Hit)
                        {
                            var fpDisplay = e.kind == AnchorEntryKind.Text
                                ? $"text=\"{Truncate(e.fingerprint)}\""
                                : $"sprite={SpriteNameFromFp(e.fingerprint)}";
                            line = $"{marker} {kind}  {e.oldNodePath}  ← layer={e.lanhuLayerId}  {fpDisplay}"
                                + (e.oldHasAnchor ? "  [覆盖元数据/保留 allowSync]" : "  [新挂 anchor]");
                        }
                        else
                        {
                            var fpDisplay = e.kind == AnchorEntryKind.Text
                                ? $"text=\"{Truncate(e.fingerprint)}\""
                                : $"sprite={SpriteNameFromFp(e.fingerprint)}";
                            line = $"{marker} {kind}  newPath={e.newNodePath}  layer={e.lanhuLayerId}  {fpDisplay}  | {e.skipReason}";
                        }
                        EditorGUILayout.LabelField(line, EditorStyles.wordWrappedMiniLabel);
                    }
                }
            }

            EditorGUILayout.EndScrollView();
        }

        void DrawApplyBar()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(_plan == null || _plan.pairs.Count == 0))
                {
                    if (GUILayout.Button("Apply 写盘", GUILayout.Height(30)))
                    {
                        if (EditorUtility.DisplayDialog("确认写盘",
                            $"将对 {_plan.pairs.Count} 个旧 prefab 写入 LanhuPrefabSource / LanhuAnchor。\n" +
                            "建议提前 git 提交以便回滚。是否继续？",
                            "Apply", "Cancel"))
                        {
                            int n = LanhuPrefabMigrator.Apply(_plan);
                            EditorUtility.DisplayDialog("完成", $"共写入 {n} 条目。", "OK");
                            // 写完后再次 Build 一遍方便看变化
                            BuildPlan();
                        }
                    }
                }
            }
        }

        void BuildPlan()
        {
            _plan = LanhuPrefabMigrator.Build(_oldDir, _newDir);
            _foldPairs.Clear();
            // 默认全展开命中较少的、收起命中正常的，懒得分组：默认全收起
            Repaint();
        }

        static string AbsoluteToAssetPath(string absolute)
        {
            absolute = absolute.Replace('\\', '/');
            var dataPath = Application.dataPath.Replace('\\', '/');
            if (absolute == dataPath) return "Assets";
            if (absolute.StartsWith(dataPath + "/")) return "Assets" + absolute.Substring(dataPath.Length);
            return "";
        }

        static string SpriteNameFromFp(string fp)
        {
            if (string.IsNullOrEmpty(fp)) return "";
            var idx = fp.IndexOf('|');
            return idx >= 0 ? fp.Substring(idx + 1) : fp;
        }

        static string Truncate(string s, int max = 24)
        {
            if (string.IsNullOrEmpty(s)) return "";
            if (s.Length <= max) return s;
            return s.Substring(0, max) + "…";
        }
    }

    #endregion
}
#endif
