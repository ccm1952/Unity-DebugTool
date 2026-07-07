// 该文件由Cursor 自动生成
#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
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
    /// 蓝湖增量同步窗口。
    /// 顶部：Prefab 拖入 + URL + 拉取按钮。
    /// 中部：6 个分区折叠展示比对结果（自动命中 / 重新认领 / 待人工映射 / 蓝湖新增 / 蓝湖被删 / 字段变更 / 调色板变更）。
    /// 底部：Apply 按钮。
    /// 详见 SyncSolutionDesign.md §12 Step 3。
    /// </summary>
    public class LanhuSyncWindow : EditorWindow
    {
        const string PK_Cookie = "LanhuBrowser_Cookie";
        const string PK_McpUrl = "LanhuBrowser_McpUrl";
        const string PK_LastSyncPrefabGuid = "LanhuSync_LastPrefabGuid";
        const string PK_LastRefPrefabGuid = "LanhuSync_LastRefPrefabGuid";
        // 同步窗口复用浏览器窗口里挑选的描边 / 渐变策略 index
        const string PK_StrokeIdx = "LanhuBrowser_StrokeStrategyIndex";
        const string PK_GradIdx  = "LanhuBrowser_GradientStrategyIndex";
        // TMP outline SDF 归一化系数（与「蓝湖 UI 浏览器」共享）
        const string PK_TmpOutlineFactor = "LanhuBrowser_TmpOutlineFactor";

        [MenuItem("Tools/蓝湖UI/同步", priority = 2)]
        static void Open()
        {
            var win = GetWindow<LanhuSyncWindow>("蓝湖 UI 同步");
            win.minSize = new Vector2(640, 520);
        }

        // ── 输入 ──
        GameObject _prefabAsset;
        // 参考 prefab（可空）：用于 Image diff（sprite + type）。一般指蓝湖浏览器最新生成的同名 prefab。
        GameObject _refPrefabAsset;
        string _url = "";
        string _cookie = "";
        string _mcpUrl = "";

        // ── 状态 ──
        string _status = "等待拉取";
        bool _busy;

        // ── 比对结果 ──
        DiffPlan _plan;
        SketchData _newSketch;
        string _newSketchMd5;     // 简单实现：URL+image_id+now，仅用于记录

        // ── 持有的临时 prefab 实例（FetchAndDiff 起、Apply / 换 prefab / 关窗口 / 域重载 / 异常 止）──
        // 设计原则：让 _plan 里的 anchor / go 引用一直指向"活的"实例，避免 UnloadPrefabContents 之后变 Unity fake-null。
        // 注意：以下三个字段都不带 [SerializeField]，域重载后会丢失（Unity 会自动清空 PreviewScene），OnEnable 兜底 null 化。
        GameObject _liveInstance;          // PrefabUtility.LoadPrefabContents 出来的实例
        GameObject _liveTempCanvas;        // 配套的临时 Canvas（点 anchor + sizeDelta=board 尺寸）
        RootLayoutSnapshot _liveOriginal;  // _liveInstance.root 的原始 RT 配置；Apply 写盘前必须先恢复

        // ── UI 折叠状态 ──
        bool _foldAuto = false;
        bool _foldReclaim = true;
        bool _foldUnmatched = true;
        bool _foldNewLayers = true;
        bool _foldDeleted = true;
        bool _foldFields = true;
        Vector2 _scroll;

        // ── 工具栏勾选 ──
        bool _showAdvanced;

        // ── 文本效果策略 ──
        List<ITextStrokeStrategy> _strokeStrategies = new();
        string[] _strokeStrategyNames = Array.Empty<string>();
        int _strokeStrategyIndex;
        List<ITextGradientStrategy> _gradientStrategies = new();
        string[] _gradientStrategyNames = Array.Empty<string>();
        int _gradientStrategyIndex;

        void OnEnable()
        {
            _cookie = EditorPrefs.GetString(PK_Cookie, "");
            _mcpUrl = EditorPrefs.GetString(PK_McpUrl, "http://localhost:8000/mcp");

            var lastGuid = EditorPrefs.GetString(PK_LastSyncPrefabGuid, "");
            if (!string.IsNullOrEmpty(lastGuid))
            {
                var path = AssetDatabase.GUIDToAssetPath(lastGuid);
                if (!string.IsNullOrEmpty(path))
                    _prefabAsset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            }
            var lastRefGuid = EditorPrefs.GetString(PK_LastRefPrefabGuid, "");
            if (!string.IsNullOrEmpty(lastRefGuid))
            {
                var path = AssetDatabase.GUIDToAssetPath(lastRefGuid);
                if (!string.IsNullOrEmpty(path))
                    _refPrefabAsset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            }

            InitTextEffectStrategies();
            FillUrlFromPrefab();

            // 域重载兜底：上次会话留下的字段引用（如果走 [SerializeField] 之外的路径残存）
            // 在重载之后已不再可靠（PreviewScene 已被清），强制 null 化让用户重新拉取。
            _liveInstance = null;
            _liveTempCanvas = null;
            _liveOriginal = default;
        }

        void OnDisable()
        {
            // 窗口被关闭 / 域重载前回调：释放 hidden scene 里的临时实例和 Canvas，避免泄漏。
            ReleaseLiveInstance();
        }

        void OnDestroy()
        {
            // 双保险：OnDisable 已经释放，但 EditorWindow 关闭流程中 OnDestroy 也保留兜底。
            ReleaseLiveInstance();
        }

        /// <summary>
        /// 销毁当前持有的 _liveInstance + _liveTempCanvas，并清零三个 _liveXxx 字段。
        /// 任意阶段都可调，幂等。不动 _plan（由调用方按需置空）。
        /// </summary>
        void ReleaseLiveInstance()
        {
            // 1) 把 instance 从临时 Canvas 摘下来——必须先 SetParent(null)，否则 DestroyImmediate(tempCanvas)
            //    会连带销毁 instance，导致后续 UnloadPrefabContents 收到已销毁对象出错。
            try
            {
                if (_liveInstance != null && _liveInstance.transform != null
                    && _liveInstance.transform.parent != null)
                    _liveInstance.transform.SetParent(null, false);
            }
            catch (Exception e) { Debug.LogException(e); }

            // 2) 销毁临时 Canvas
            try
            {
                if (_liveTempCanvas != null)
                    UnityEngine.Object.DestroyImmediate(_liveTempCanvas);
            }
            catch (Exception e) { Debug.LogException(e); }
            _liveTempCanvas = null;

            // 3) Unload instance（PrefabUtility.LoadPrefabContents 配对销毁）
            try
            {
                if (_liveInstance != null)
                    PrefabUtility.UnloadPrefabContents(_liveInstance);
            }
            catch (Exception e) { Debug.LogException(e); }
            _liveInstance = null;
            _liveOriginal = default;
        }

        void InitTextEffectStrategies()
        {
            _strokeStrategies.Clear();
            foreach (var type in TypeCache.GetTypesDerivedFrom(typeof(ITextStrokeStrategy)))
            {
                if (type.IsAbstract || type.IsInterface) continue;
                try { _strokeStrategies.Add((ITextStrokeStrategy)Activator.CreateInstance(type)); }
                catch (Exception e) { Debug.LogWarning($"[LanhuSync] 创建描边策略失败 {type.Name}: {e.Message}"); }
            }
            _strokeStrategyNames = _strokeStrategies.Select(s => s.DisplayName).ToArray();
            _strokeStrategyIndex = Mathf.Clamp(EditorPrefs.GetInt(PK_StrokeIdx, 0),
                0, Mathf.Max(0, _strokeStrategies.Count - 1));

            _gradientStrategies.Clear();
            foreach (var type in TypeCache.GetTypesDerivedFrom(typeof(ITextGradientStrategy)))
            {
                if (type.IsAbstract || type.IsInterface) continue;
                try { _gradientStrategies.Add((ITextGradientStrategy)Activator.CreateInstance(type)); }
                catch (Exception e) { Debug.LogWarning($"[LanhuSync] 创建渐变策略失败 {type.Name}: {e.Message}"); }
            }
            _gradientStrategyNames = _gradientStrategies.Select(s => s.DisplayName).ToArray();
            _gradientStrategyIndex = Mathf.Clamp(EditorPrefs.GetInt(PK_GradIdx, 0),
                0, Mathf.Max(0, _gradientStrategies.Count - 1));
        }

        ITextStrokeStrategy CurrentStrokeStrategy
            => _strokeStrategies.Count > 0 && _strokeStrategyIndex < _strokeStrategies.Count
                ? _strokeStrategies[_strokeStrategyIndex] : null;

        ITextGradientStrategy CurrentGradientStrategy
            => _gradientStrategies.Count > 0 && _gradientStrategyIndex < _gradientStrategies.Count
                ? _gradientStrategies[_gradientStrategyIndex] : null;

        SyncOptions BuildSyncOptions() => new SyncOptions
        {
            strokeStrategy = CurrentStrokeStrategy,
            gradientStrategy = CurrentGradientStrategy,
            tmpOutlineFactor = EditorPrefs.GetFloat(PK_TmpOutlineFactor, 2f),
        };

        void OnGUI()
        {
            DrawHeader();
            EditorGUILayout.Space(4);
            DrawInput();
            EditorGUILayout.Space(4);
            DrawStatus();
            EditorGUILayout.Space(4);
            DrawDiffSections();
            DrawApplyBar();
        }

        #region UI 顶部

        void DrawHeader()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                GUILayout.Label("蓝湖 UI 增量同步", EditorStyles.boldLabel);
                GUILayout.FlexibleSpace();
                _showAdvanced = GUILayout.Toggle(_showAdvanced, "高级", EditorStyles.toolbarButton);
                if (GUILayout.Button("浏览器", EditorStyles.toolbarButton, GUILayout.Width(60)))
                    EditorApplication.ExecuteMenuItem("Tools/蓝湖UI/浏览器");
            }
        }

        void DrawInput()
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("1) 选择目标 Prefab", EditorStyles.miniBoldLabel);
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUI.BeginChangeCheck();
                    var newPrefab = (GameObject)EditorGUILayout.ObjectField(_prefabAsset, typeof(GameObject), false);
                    if (EditorGUI.EndChangeCheck())
                    {
                        // 换了 prefab → 立刻释放上一份临时实例（_liveInstance 是基于旧 prefab Load 的，
                        // 留着也不再匹配新 _prefabAsset，下次拉取也会先 Release，提前清空避免视觉残留）。
                        ReleaseLiveInstance();
                        _prefabAsset = newPrefab;
                        if (_prefabAsset != null)
                        {
                            var path = AssetDatabase.GetAssetPath(_prefabAsset);
                            EditorPrefs.SetString(PK_LastSyncPrefabGuid, AssetDatabase.AssetPathToGUID(path));
                        }
                        FillUrlFromPrefab();
                        _plan = null; // 切换 prefab 清空旧结果
                        _status = "已切换 Prefab，请点击「拉取并对比」";
                    }
                    if (GUILayout.Button("从 Prefab 反填 URL", GUILayout.Width(140)))
                        FillUrlFromPrefab();
                }

                if (_prefabAsset != null)
                {
                    var src = _prefabAsset.GetComponent<LanhuPrefabSource>();
                    if (src == null)
                    {
                        EditorGUILayout.HelpBox(
                            "该 Prefab 根节点未挂 LanhuPrefabSource —— 不是由蓝湖 UI 浏览器生成的，或者是旧版生成的资产。\n请先用浏览器重新生成一次（Step 1+2 已会自动挂上来源信息）。",
                            MessageType.Warning);
                    }
                    else
                    {
                        var line = $"来源 URL: {(string.IsNullOrEmpty(src.sourceUrl) ? "(空)" : src.sourceUrl)}";
                        if (!string.IsNullOrEmpty(src.lastSyncTime))
                            line += $"\n上次同步: {src.lastSyncTime}";
                        EditorGUILayout.HelpBox(line, MessageType.None);
                    }
                }

                EditorGUILayout.Space(2);
                EditorGUILayout.LabelField(
                    new GUIContent("1.1) 参考 Prefab（可选，用于 Image 同步）",
                        "填入蓝湖浏览器最新生成的同名 prefab，用于检测图片资源差异（Image.sprite + Image.type）。\n" +
                        "为空 → 完全跳过 Image 比对。\n" +
                        "imageId 必须与目标 Prefab 一致，否则禁止比对。"),
                    EditorStyles.miniBoldLabel);
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUI.BeginChangeCheck();
                    var newRef = (GameObject)EditorGUILayout.ObjectField(_refPrefabAsset, typeof(GameObject), false);
                    if (EditorGUI.EndChangeCheck())
                    {
                        _refPrefabAsset = newRef;
                        var refPath = _refPrefabAsset != null ? AssetDatabase.GetAssetPath(_refPrefabAsset) : "";
                        EditorPrefs.SetString(PK_LastRefPrefabGuid,
                            string.IsNullOrEmpty(refPath) ? "" : AssetDatabase.AssetPathToGUID(refPath));
                        _plan = null; // 切换参考 prefab 清空旧结果
                    }
                    if (GUILayout.Button("清除", GUILayout.Width(60)))
                    {
                        _refPrefabAsset = null;
                        EditorPrefs.SetString(PK_LastRefPrefabGuid, "");
                        _plan = null;
                    }
                }

                // 参考 prefab 校验提示（不阻塞输入，仅给信息；阻塞在 Build 阶段做）
                if (_refPrefabAsset != null)
                {
                    var refSrc = _refPrefabAsset.GetComponent<LanhuPrefabSource>();
                    var tgtSrc = _prefabAsset != null ? _prefabAsset.GetComponent<LanhuPrefabSource>() : null;
                    if (refSrc == null)
                    {
                        EditorGUILayout.HelpBox(
                            "参考 Prefab 根节点未挂 LanhuPrefabSource，无法校验来源；点「拉取并比对」会被中止。",
                            MessageType.Warning);
                    }
                    else if (tgtSrc != null && !string.IsNullOrEmpty(refSrc.imageId)
                             && !string.IsNullOrEmpty(tgtSrc.imageId)
                             && !string.Equals(refSrc.imageId, tgtSrc.imageId, StringComparison.Ordinal))
                    {
                        EditorGUILayout.HelpBox(
                            $"参考 Prefab 与目标 Prefab 的 imageId 不一致（防止误同步另一个项目的图片）：\n" +
                            $"  目标 imageId = {tgtSrc.imageId}\n" +
                            $"  参考 imageId = {refSrc.imageId}\n" +
                            $"点「拉取并比对」会被中止。",
                            MessageType.Error);
                    }

                    // 文本组件类型一致性 warning（不阻塞）：参考与目标的 textLayer 节点主导组件类型不同时给提示
                    if (_prefabAsset != null)
                        DrawTextBackendMismatchWarning();
                }

                EditorGUILayout.Space(4);
                EditorGUILayout.LabelField("2) 蓝湖详情页 URL（可手动改）", EditorStyles.miniBoldLabel);
                _url = EditorGUILayout.TextField(_url);

                EditorGUILayout.Space(4);
                EditorGUILayout.LabelField("3) 文本效果策略（与「蓝湖 UI 浏览器」共享）", EditorStyles.miniBoldLabel);
                using (new EditorGUI.IndentLevelScope())
                {
                    if (_strokeStrategies.Count > 0)
                    {
                        EditorGUI.BeginChangeCheck();
                        _strokeStrategyIndex = EditorGUILayout.Popup("描边方式", _strokeStrategyIndex, _strokeStrategyNames);
                        if (EditorGUI.EndChangeCheck()) EditorPrefs.SetInt(PK_StrokeIdx, _strokeStrategyIndex);
                    }
                    if (_gradientStrategies.Count > 0)
                    {
                        EditorGUI.BeginChangeCheck();
                        _gradientStrategyIndex = EditorGUILayout.Popup("渐变方式", _gradientStrategyIndex, _gradientStrategyNames);
                        if (EditorGUI.EndChangeCheck()) EditorPrefs.SetInt(PK_GradIdx, _gradientStrategyIndex);
                    }
                }

                if (_showAdvanced)
                {
                    EditorGUILayout.Space(4);
                    EditorGUILayout.LabelField("Cookie / MCP URL", EditorStyles.miniBoldLabel);
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        _cookie = EditorGUILayout.PasswordField("Cookie", _cookie);
                        if (GUILayout.Button("保存", GUILayout.Width(50)))
                            EditorPrefs.SetString(PK_Cookie, _cookie);
                    }
                    _mcpUrl = EditorGUILayout.TextField("MCP URL", _mcpUrl);
                }

                EditorGUILayout.Space(4);
                using (new EditorGUILayout.HorizontalScope())
                {
                    using (new EditorGUI.DisabledScope(_busy || _prefabAsset == null || string.IsNullOrEmpty(_url)))
                    {
                        if (GUILayout.Button("拉取并比对", GUILayout.Height(28)))
                        {
                            _ = FetchAndDiff();
                        }
                    }
                    using (new EditorGUI.DisabledScope(_plan == null))
                    {
                        if (GUILayout.Button("清空结果", GUILayout.Width(80), GUILayout.Height(28)))
                        {
                            // 清空 UI 显示的 diff 结果。临时实例（_liveInstance）顺带释放——
                            // 既然结果都不要了，留着 instance 也没意义，让 hidden scene 干净。
                            ReleaseLiveInstance();
                            _plan = null;
                            _status = "已清空";
                        }
                    }
                    using (new EditorGUI.DisabledScope(_liveInstance == null))
                    {
                        if (GUILayout.Button(
                            new GUIContent("释放临时实例",
                                "释放当前持有的临时 prefab 实例（hidden scene 中的 LoadPrefabContents 实例 + 临时 Canvas）。\n" +
                                "释放后 _plan 仍保留（cached 字段兜底显示），但再次点 Apply 会要求重新拉取。"),
                            GUILayout.Width(110), GUILayout.Height(28)))
                        {
                            ReleaseLiveInstance();
                            _status = "已释放临时实例（_plan 保留，再次 Apply 需重新拉取）";
                        }
                    }
                }
            }
        }

        void DrawStatus()
        {
            // 根据状态文案语义选 MessageType：
            // - Error（红）：异常 / 失败 / 中止 / 阻塞类（缺 image_id、临时实例已释放、需重新拉取）
            // - Warning（黄）：取消 / 已切换 prefab 等需提示动作的中间态
            // - Info（蓝）：完成类成功提示
            // - None：等待 / 加载中等中性状态
            // HelpBox 比 miniLabel 显眼，跨 Pro/Personal 皮肤颜色一致。
            var mt = ClassifyStatusLevel(_status);
            if (mt == MessageType.None)
                EditorGUILayout.LabelField($"状态：{_status}", EditorStyles.miniLabel);
            else
                EditorGUILayout.HelpBox($"状态：{_status}", mt);
        }

        static MessageType ClassifyStatusLevel(string s)
        {
            if (string.IsNullOrEmpty(s)) return MessageType.None;
            // Error 关键词：明确表示失败/阻塞，必须强提示。
            if (s.Contains("异常") || s.Contains("失败")
                || s.Contains("中止") || s.Contains("缺少 image_id")
                || s.Contains("路径解析失败") || s.Contains("临时实例已释放")
                || s.Contains("需重新拉取"))
                return MessageType.Error;
            // Warning 关键词：用户操作中间态，需要注意但不阻塞。
            if (s.Contains("已切换") || s.Contains("已取消")
                || s.Contains("已释放临时实例") || s.Contains("已清空"))
                return MessageType.Warning;
            // Info 关键词：成功完成。
            if (s.Contains("比对完成") || s.Contains("Apply 完成"))
                return MessageType.Info;
            return MessageType.None;
        }

        #endregion

        #region UI 主体

        void DrawDiffSections()
        {
            _scroll = EditorGUILayout.BeginScrollView(_scroll);

            if (_plan == null)
            {
                EditorGUILayout.HelpBox("点「拉取并比对」开始。\n\n" +
                    "流程：\n" +
                    "  1. 拖入要同步的 Prefab（必须由蓝湖 UI 浏览器生成，根节点带 LanhuPrefabSource）\n" +
                    "  2. URL 默认从 Prefab 反填，也可手动改\n" +
                    "  3. 点「拉取并比对」拉取最新蓝湖数据并比对\n" +
                    "  4. 勾选要同步的字段 → 点底部「Apply」",
                    MessageType.Info);
                EditorGUILayout.EndScrollView();
                return;
            }

            DrawSummary();

            // root 配置异常的顶部 warning（不阻塞同步，但提示 Position diff 可能在运行时整体偏移）
            if (!string.IsNullOrEmpty(_plan.rootLayoutWarning))
                EditorGUILayout.HelpBox(_plan.rootLayoutWarning, MessageType.Warning);

            // 字段变更（核心）
            DrawFieldDiffsSection();
            // 自动命中 / 重新认领 / 待映射 / 新增 / 被删
            DrawMatchSection("✅ 自动命中（策略 1：layerId）", _plan.autoHit, ref _foldAuto, MessageType.None);
            DrawMatchSection("🔁 重新认领（策略 2/3：name+父 / 路径）", _plan.reclaimed, ref _foldReclaim, MessageType.Info);
            DrawMatchSection("❓ 待人工映射（Step 4 拖拽建立）", _plan.unmatched, ref _foldUnmatched, MessageType.Warning);
            DrawDeletedSection();
            DrawNewLayersSection();

            EditorGUILayout.EndScrollView();
        }

        void DrawSummary()
        {
            int fSel = _plan.fieldDiffs.Count(d => d.selected);
            EditorGUILayout.HelpBox(
                $"自动命中 {_plan.autoHit.Count} | 重新认领 {_plan.reclaimed.Count} | 待映射 {_plan.unmatched.Count}" +
                $" | 蓝湖新增 {_plan.newLayers.Count} | 蓝湖被删 {_plan.deleted.Count}\n" +
                $"字段差异 {_plan.fieldDiffs.Count}（已勾 {fSel}）",
                _plan.HasAnything ? MessageType.Info : MessageType.None);
        }

        void DrawFieldDiffsSection()
        {
            _foldFields = EditorGUILayout.BeginFoldoutHeaderGroup(_foldFields,
                $"📝 字段变更 ({_plan.fieldDiffs.Count})");
            if (_foldFields)
            {
                if (_plan.fieldDiffs.Count > 0)
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (GUILayout.Button("全选", GUILayout.Width(50))) SetAllFields(true);
                        if (GUILayout.Button("全不选", GUILayout.Width(60))) SetAllFields(false);
                        if (GUILayout.Button("勾选默认项", GUILayout.Width(90))) ResetFieldsToDefault();
                    }

                    // 按节点路径分组展示（用 cachedNodePath，不依赖 anchor 引用是否仍然有效；
                    // FetchAndDiff 是在 LoadPrefabContents instance 上算的 diff、立即 Unload，
                    // 所以 d.anchor / d.go 此刻已经是 Unity fake-null，访问 .transform 会抛 MissingReferenceException）。
                    foreach (var grp in _plan.fieldDiffs.GroupBy(d => d.cachedNodePath ?? ""))
                    {
                        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                        {
                            EditorGUILayout.LabelField(
                                string.IsNullOrEmpty(grp.Key) ? "(无路径)" : grp.Key,
                                EditorStyles.boldLabel);
                            foreach (var d in grp)
                            {
                                using (new EditorGUILayout.HorizontalScope())
                                {
                                    // apply==null 表示纯诊断行（如 ImageSprite Miss：旧节点无 Image），UI 锁勾
                                    using (new EditorGUI.DisabledScope(d.apply == null))
                                    {
                                        d.selected = EditorGUILayout.ToggleLeft(
                                            $"[{d.field}] {d.description}", d.selected && d.apply != null);
                                    }
                                    // d.go 在 Unload 后已失效；ping 改为按路径在原 _prefabAsset 上查找
                                    if (GUILayout.Button("ping", GUILayout.Width(40)))
                                        PingByNodePath(d.cachedNodePath);
                                }
                            }
                        }
                    }
                }
                else
                {
                    EditorGUILayout.LabelField("无字段差异", EditorStyles.miniLabel);
                }
            }
            EditorGUILayout.EndFoldoutHeaderGroup();
        }

        void DrawMatchSection(string title, List<MatchEntry> entries, ref bool fold, MessageType emptyHint)
        {
            fold = EditorGUILayout.BeginFoldoutHeaderGroup(fold, $"{title} ({entries.Count})");
            if (fold)
            {
                if (entries.Count == 0)
                {
                    EditorGUILayout.LabelField("（空）", EditorStyles.miniLabel);
                }
                else
                {
                    foreach (var m in entries)
                    {
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            var lbl = m.newLayer != null
                                ? $"{m.anchorPath}    ←→  layerId={m.newLayer.id}"
                                : $"{m.anchorPath}    [未命中: {m.cachedLayerId}]";
                            EditorGUILayout.LabelField(lbl, EditorStyles.miniLabel);
                            // m.anchor 是临时 instance 上的引用，FetchAndDiff 完已 Unload，按路径在 _prefabAsset 上 ping
                            if (GUILayout.Button("ping", GUILayout.Width(40)))
                                PingByNodePath(m.anchorPath);
                        }
                    }
                }
            }
            EditorGUILayout.EndFoldoutHeaderGroup();
        }

        void DrawDeletedSection()
        {
            _foldDeleted = EditorGUILayout.BeginFoldoutHeaderGroup(_foldDeleted,
                $"🗑 蓝湖被删 / 保留 Unity 节点不动 ({_plan.deleted.Count})");
            if (_foldDeleted)
            {
                if (_plan.deleted.Count == 0)
                {
                    EditorGUILayout.LabelField("（空）", EditorStyles.miniLabel);
                }
                else
                {
                    EditorGUILayout.HelpBox("以下 Unity 节点对应的蓝湖图层在新设计中已不存在。按既定策略保留，不删除。", MessageType.Info);
                    foreach (var m in _plan.deleted)
                    {
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            EditorGUILayout.LabelField($"{m.anchorPath}    (旧 layerId={m.cachedLayerId})", EditorStyles.miniLabel);
                            if (GUILayout.Button("ping", GUILayout.Width(40)))
                                PingByNodePath(m.anchorPath);
                        }
                    }
                }
            }
            EditorGUILayout.EndFoldoutHeaderGroup();
        }

        void DrawNewLayersSection()
        {
            _foldNewLayers = EditorGUILayout.BeginFoldoutHeaderGroup(_foldNewLayers,
                $"➕ 蓝湖新增 / 本步未自动插入 ({_plan.newLayers.Count})");
            if (_foldNewLayers)
            {
                if (_plan.newLayers.Count == 0)
                {
                    EditorGUILayout.LabelField("（空）", EditorStyles.miniLabel);
                }
                else
                {
                    EditorGUILayout.HelpBox(
                        "蓝湖新增了以下图层，但本步（Step 3.1）暂未实现自动插入。\n" +
                        "如需包含这些节点，请用蓝湖 UI 浏览器重新生成 Prefab；\n" +
                        "或等待 Step 3 完整版的「auto_insert」交付。",
                        MessageType.Warning);
                    foreach (var l in _plan.newLayers)
                    {
                        EditorGUILayout.LabelField(
                            $"[{l.type}] {l.absolutePath}  (layerId={l.id})",
                            EditorStyles.miniLabel);
                    }
                }
            }
            EditorGUILayout.EndFoldoutHeaderGroup();
        }

        #endregion

        #region UI 底部

        void DrawApplyBar()
        {
            EditorGUILayout.Space(2);
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                int fSel = _plan?.fieldDiffs.Count(d => d.selected) ?? 0;
                GUILayout.Label($"勾选项：字段 {fSel}");
                GUILayout.FlexibleSpace();
                using (new EditorGUI.DisabledScope(_plan == null || _busy || fSel == 0))
                {
                    if (GUILayout.Button("Apply（写回 Prefab）", EditorStyles.toolbarButton, GUILayout.Width(240)))
                        ApplyAndSave();
                }
            }
        }

        void SetAllFields(bool v)
        {
            foreach (var d in _plan.fieldDiffs)
            {
                if (d.apply == null) { d.selected = false; continue; } // 诊断行恒定 false
                d.selected = v;
            }
        }

        void ResetFieldsToDefault()
        {
            foreach (var d in _plan.fieldDiffs)
            {
                if (d.apply == null) { d.selected = false; continue; } // 诊断行恒定 false
                // 默认不勾的字段：
                //  - TextContent：运行时多为动态赋值
                //  - ImageSprite / ImageType：图片同步风险大
                //  - OutlineRemove / ShadowRemove / GradientRemove：删除组件不可逆
                // TmpOutline / TmpGradient 与 OutlineLegacy / GradientLegacy 同档：默认勾选
                bool defaultOff = d.field == DiffField.TextContent
                               || d.field == DiffField.ImageSprite
                               || d.field == DiffField.ImageType
                               || d.field == DiffField.OutlineRemove
                               || d.field == DiffField.ShadowRemove
                               || d.field == DiffField.GradientRemove;
                d.selected = !defaultOff;
            }
        }

        #endregion

        #region 业务

        /// <summary>
        /// 在 LoadPrefabContents 出来的 instance 上做 BuildDiff 前的环境准备：
        /// 1) 在 instance 同一个 hidden scene 里建一个临时 Canvas，sizeDelta = (boardW, boardH)，
        ///    anchor / pivot = (0.5, 0.5)（point anchor，自身脱场景也能保住 rect.size）；
        /// 2) 把 instance 挂到临时 Canvas 下；
        /// 3) force-stretch instance.root：anchor=(0,0)→(1,1) + offset=(0,0)，撑满临时 Canvas。
        ///    这样不论原 prefab root 是 Stretch 还是 point anchor，都能让 root.rect.size = (boardW, boardH)，
        ///    父链上所有 stretch 容器（如 m_btnXxx）也跟着 Unity 自动重算 rect，
        ///    TransformPoint / InverseTransformPoint 给出与蓝湖 board 坐标系一致的位置。
        /// 调用方负责在 BuildDiff/Apply 完成后调用 TearDownTempCanvas 销毁；
        /// 整个过程在 instance 上操作，不会污染原 prefab asset。
        /// 返回原 root 的 RectTransform 配置快照，供 root 配置异常检测 / 写盘前恢复使用。
        /// </summary>
        static (GameObject tempCanvas, RootLayoutSnapshot original) SetupTempCanvasAndForceStretchRoot(
            GameObject prefabInstance, float boardW, float boardH)
        {
            var rootRt = prefabInstance.GetComponent<RectTransform>();
            var snap = new RootLayoutSnapshot
            {
                anchorMin = rootRt != null ? rootRt.anchorMin : Vector2.zero,
                anchorMax = rootRt != null ? rootRt.anchorMax : Vector2.zero,
                pivot     = rootRt != null ? rootRt.pivot     : new Vector2(0.5f, 0.5f),
                sizeDelta = rootRt != null ? rootRt.sizeDelta : Vector2.zero,
                anchoredPosition = rootRt != null ? rootRt.anchoredPosition : Vector2.zero,
                offsetMin = rootRt != null ? rootRt.offsetMin : Vector2.zero,
                offsetMax = rootRt != null ? rootRt.offsetMax : Vector2.zero,
            };

            var tempCanvasGo = new GameObject(
                "LanhuSync_TempCanvas",
                typeof(RectTransform), typeof(Canvas));
            // 让临时 Canvas 跟 instance 在同一个 hidden scene（PrefabUtility.LoadPrefabContents 用的）
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(
                tempCanvasGo, prefabInstance.scene);

            var canvasRt = tempCanvasGo.GetComponent<RectTransform>();
            canvasRt.anchorMin = new Vector2(0.5f, 0.5f);
            canvasRt.anchorMax = new Vector2(0.5f, 0.5f);
            canvasRt.pivot     = new Vector2(0.5f, 0.5f);
            canvasRt.sizeDelta = new Vector2(boardW, boardH);

            ReparentAndForceStretch(prefabInstance, tempCanvasGo);

            return (tempCanvasGo, snap);
        }

        /// <summary>
        /// 把 instance 挂到指定临时 Canvas 下并 force-stretch 它的 root RectTransform。
        /// 与 SetupTempCanvasAndForceStretchRoot 的区别：
        /// - 不创建 tempCanvas（复用现有）
        /// - 不 snapshot 原 RT（Apply 流程里只有第一次需要 snapshot）
        /// 用途：ApplyAndSave 写盘完成后，再把 _liveInstance 挂回 _liveTempCanvas，
        /// 让接下来的 BuildDiff 能复用同一个 board 坐标系。
        /// </summary>
        static void ReparentAndForceStretch(GameObject prefabInstance, GameObject tempCanvas)
        {
            if (prefabInstance == null || tempCanvas == null) return;
            prefabInstance.transform.SetParent(tempCanvas.transform, false);
            var rootRt = prefabInstance.GetComponent<RectTransform>();
            if (rootRt != null)
            {
                rootRt.anchorMin = Vector2.zero;
                rootRt.anchorMax = Vector2.one;
                rootRt.offsetMin = Vector2.zero;
                rootRt.offsetMax = Vector2.zero;
                rootRt.pivot     = new Vector2(0.5f, 0.5f);
                rootRt.anchoredPosition = Vector2.zero;
            }
        }

        /// <summary>
        /// 把 instance 的 root RectTransform 恢复成 snapshot 里的原配置（写盘前调用）。
        /// 不动 parent。
        /// </summary>
        static void RestoreRootLayout(GameObject prefabInstance, RootLayoutSnapshot snap)
        {
            if (prefabInstance == null) return;
            var rootRt = prefabInstance.GetComponent<RectTransform>();
            if (rootRt == null) return;
            rootRt.anchorMin = snap.anchorMin;
            rootRt.anchorMax = snap.anchorMax;
            rootRt.pivot     = snap.pivot;
            rootRt.sizeDelta = snap.sizeDelta;
            rootRt.anchoredPosition = snap.anchoredPosition;
            rootRt.offsetMin = snap.offsetMin;
            rootRt.offsetMax = snap.offsetMax;
        }

        /// <summary>
        /// 拆除 SetupTempCanvasAndForceStretchRoot 的临时环境。
        /// 顺序：先把 instance 从临时 Canvas 摘下来（如果上面已恢复 root 配置由调用方决定），
        /// 再销毁临时 Canvas。<br/>
        /// 注意：写盘前必须先把 instance.transform.SetParent(null)，否则 SaveAsPrefabAsset
        /// 会把临时 Canvas 当作 instance 的父节点一起序列化进 prefab。
        /// </summary>
        static void TearDownTempCanvas(GameObject tempCanvas, GameObject prefabInstance)
        {
            if (prefabInstance != null && prefabInstance.transform != null
                && prefabInstance.transform.parent != null
                && prefabInstance.transform.parent.gameObject == tempCanvas)
            {
                prefabInstance.transform.SetParent(null, false);
            }
            if (tempCanvas != null)
                UnityEngine.Object.DestroyImmediate(tempCanvas);
        }

        /// <summary>
        /// 按 cachedNodePath（相对 prefabRoot 的层级路径，如 "GameGirlsShowView/UIContent/ButtonDownAD#Button"）
        /// 在原 _prefabAsset 上递归 Find，ping 到 Project 面板。
        /// 之所以不直接 PingObject(d.go)：FetchAndDiff 阶段算的 diff 是基于 LoadPrefabContents instance，
        /// UnloadPrefabContents 之后 d.go 是 Unity fake-null，ping 不出来。
        /// </summary>
        void PingByNodePath(string nodePath)
        {
            if (_prefabAsset == null) return;
            if (string.IsNullOrEmpty(nodePath))
            {
                EditorGUIUtility.PingObject(_prefabAsset);
                return;
            }
            var parts = nodePath.Split('/');
            Transform t = _prefabAsset.transform;
            // parts[0] 是 root 名字，与 _prefabAsset.name 一致；从 parts[1] 开始 Find
            for (int i = 1; i < parts.Length; i++)
            {
                var next = t.Find(parts[i]);
                if (next == null) { t = null; break; }
                t = next;
            }
            EditorGUIUtility.PingObject(t != null ? (UnityEngine.Object)t.gameObject : _prefabAsset);
        }

        /// <summary>
        /// 检测 instance.root 的「原始」配置是否能让运行时 root.rect.size 等于 (boardW, boardH)、
        /// 且坐标系原点在 root 中心（pivot=0.5,0.5）。不一致则返回提示文案，由 UI 顶部黄色 warning 展示。
        /// 判定规则：
        /// - 标准 Stretch（anchorMin=(0,0), anchorMax=(1,1), offset=(0,0)）：OK，运行时 rect 取决于 Canvas（视为正确）
        /// - point anchor（anchorMin==anchorMax）+ sizeDelta=(boardW, boardH) + pivot=(0.5,0.5)：OK
        /// - 其它：不一致，给出诊断
        /// </summary>
        static string DetectRootLayoutMismatch(RootLayoutSnapshot snap, float boardW, float boardH)
        {
            const float eps = 0.5f;
            bool isStretchFull = snap.anchorMin == Vector2.zero
                              && snap.anchorMax == Vector2.one
                              && Mathf.Abs(snap.offsetMin.x) < eps && Mathf.Abs(snap.offsetMin.y) < eps
                              && Mathf.Abs(snap.offsetMax.x) < eps && Mathf.Abs(snap.offsetMax.y) < eps;
            bool isPointBoard = snap.anchorMin == snap.anchorMax
                              && Mathf.Abs(snap.sizeDelta.x - boardW) < eps
                              && Mathf.Abs(snap.sizeDelta.y - boardH) < eps
                              && Mathf.Abs(snap.pivot.x - 0.5f) < 1e-3f
                              && Mathf.Abs(snap.pivot.y - 0.5f) < 1e-3f;
            if (isStretchFull || isPointBoard) return null;

            return $"prefab root RectTransform 配置可能在运行时与蓝湖 board 不一致：\n" +
                   $"  anchorMin={snap.anchorMin}, anchorMax={snap.anchorMax}, " +
                   $"sizeDelta={snap.sizeDelta}, pivot={snap.pivot}, offset=[{snap.offsetMin},{snap.offsetMax}]\n" +
                   $"  期望（任一）：① anchor=Stretch + offset=(0,0)；② anchor=point + sizeDelta=({boardW:F0},{boardH:F0}) + pivot=(0.5,0.5)\n" +
                   $"  不一致时 Position diff 计算的 root 坐标系与运行时实际不符，写回 anchoredPosition 在运行时可能整体偏移。";
        }

        struct RootLayoutSnapshot
        {
            public Vector2 anchorMin;
            public Vector2 anchorMax;
            public Vector2 pivot;
            public Vector2 sizeDelta;
            public Vector2 anchoredPosition;
            public Vector2 offsetMin;
            public Vector2 offsetMax;
        }

        /// <summary>
        /// 统计 prefab 里 textLayer 节点上挂的文本组件类型分布。
        /// 返回 (textCount, tmpCount)：分别是 UnityEngine.UI.Text / TMPro.TextMeshProUGUI 的节点数。
        /// 用于检测参考 vs 目标 prefab 是否走了不同的 TextBackend。
        /// </summary>
        static (int textCount, int tmpCount) CountTextComponentsByLayer(GameObject prefab)
        {
            if (prefab == null) return (0, 0);
            int textCount = 0, tmpCount = 0;
            var anchors = prefab.GetComponentsInChildren<LanhuAnchor>(true);
            foreach (var a in anchors)
            {
                if (a == null || a.gameObject == null) continue;
                if (!string.Equals(a.lanhuLayerType, "textLayer", StringComparison.Ordinal)) continue;
                if (a.GetComponent<Text>() != null) textCount++;
#if HAS_TMP
                if (a.GetComponent<TextMeshProUGUI>() != null) tmpCount++;
#endif
            }
            return (textCount, tmpCount);
        }

        /// <summary>
        /// 参考 vs 目标 prefab 文本组件类型不一致时给 warning（不阻塞同步）。
        /// 触发条件：任一侧只有 Text、另一侧只有 TMP；混合场景下用人话提示比例。
        /// 在 BuildEffectRemoveDiffs 里也有节点级保护跳过 Effect Remove，避免组件类型不一致时误删。
        /// </summary>
        void DrawTextBackendMismatchWarning()
        {
            var (tgtText, tgtTmp) = CountTextComponentsByLayer(_prefabAsset);
            var (refText, refTmp) = CountTextComponentsByLayer(_refPrefabAsset);
            if (tgtText + tgtTmp == 0 || refText + refTmp == 0) return;

            bool tgtPureText = tgtText > 0 && tgtTmp == 0;
            bool tgtPureTmp = tgtTmp > 0 && tgtText == 0;
            bool refPureText = refText > 0 && refTmp == 0;
            bool refPureTmp = refTmp > 0 && refText == 0;

            bool mismatch = (tgtPureText && refPureTmp) || (tgtPureTmp && refPureText);
            if (!mismatch) return;

            EditorGUILayout.HelpBox(
                $"参考 Prefab 与目标 Prefab 的文本组件类型不一致（不影响 Image / Transform / AnchorRebind 同步，" +
                $"但 Effect Remove 在文本节点上会自动跳过以避免误删）：\n" +
                $"  目标 textLayer 节点：Text={tgtText} / TMP={tgtTmp}\n" +
                $"  参考 textLayer 节点：Text={refText} / TMP={refTmp}",
                MessageType.Warning);
        }

        void FillUrlFromPrefab()
        {
            if (_prefabAsset == null) return;
            var src = _prefabAsset.GetComponent<LanhuPrefabSource>();
            if (src != null && !string.IsNullOrEmpty(src.sourceUrl))
                _url = src.sourceUrl;
        }

        /// <summary>
        /// 参考 prefab 校验：必须挂 LanhuPrefabSource，且 imageId 与目标 prefab 一致。
        /// 通过返回 true；不通过弹错并返回 false。
        /// </summary>
        bool ValidateReferencePrefab()
        {
            if (_refPrefabAsset == null) return true; // 未填写参考 prefab，跳过 Image 比对，正常路径

            var refSrc = _refPrefabAsset.GetComponent<LanhuPrefabSource>();
            if (refSrc == null)
            {
                EditorUtility.DisplayDialog(
                    "参考 Prefab 校验失败",
                    "参考 Prefab 根节点未挂 LanhuPrefabSource，无法确认其来源。\n" +
                    "请用蓝湖浏览器重新生成同名 prefab 后再作为参考 prefab 使用。",
                    "OK");
                return false;
            }

            var tgtSrc = _prefabAsset.GetComponent<LanhuPrefabSource>();
            if (tgtSrc != null
                && !string.IsNullOrEmpty(refSrc.imageId)
                && !string.IsNullOrEmpty(tgtSrc.imageId)
                && !string.Equals(refSrc.imageId, tgtSrc.imageId, StringComparison.Ordinal))
            {
                EditorUtility.DisplayDialog(
                    "参考 Prefab 校验失败",
                    $"参考 Prefab 与目标 Prefab 的 imageId 不一致，已禁止比对（防止误把另一个项目的图片同步过来）：\n\n" +
                    $"  目标 imageId = {tgtSrc.imageId}\n" +
                    $"  参考 imageId = {refSrc.imageId}",
                    "OK");
                return false;
            }
            return true;
        }

        async Task FetchAndDiff()
        {
            if (_prefabAsset == null || string.IsNullOrEmpty(_url)) return;

            if (!ValidateReferencePrefab())
            {
                _status = "参考 Prefab 校验失败，已中止";
                Repaint();
                return;
            }

            // 检测换源警告
            var src = _prefabAsset.GetComponent<LanhuPrefabSource>();
            if (src != null && !string.IsNullOrEmpty(src.sourceUrl)
                && !string.Equals(src.sourceUrl, _url, StringComparison.Ordinal))
            {
                bool ok = EditorUtility.DisplayDialog(
                    "换源警告",
                    $"当前 URL 与 Prefab 上记录的 sourceUrl 不一致：\n\n" +
                    $"Prefab 来源:\n{src.sourceUrl}\n\n" +
                    $"本次 URL:\n{_url}\n\n" +
                    "继续将按新 URL 比对。本步只比对，不写回，可放心继续。",
                    "继续比对", "取消");
                if (!ok)
                {
                    _status = "已取消";
                    Repaint();
                    return;
                }
            }

            _busy = true;
            _status = "拉取蓝湖数据…";
            Repaint();

            // image_id 解析优先级：LanhuPrefabSource.imageId > URL 参数
            // 旧 Prefab（未记录 imageId）请用蓝湖浏览器重新生成一遍以回填
            string imageId = src != null ? src.imageId : null;
            if (string.IsNullOrEmpty(imageId))
                LanhuApiClient.ParseUrlParams(_url, out _, out _, out imageId);
            if (string.IsNullOrEmpty(imageId))
            {
                _busy = false;
                _status = "缺少 image_id：Prefab 未记录 imageId，URL 也未带 image_id 参数";
                Debug.LogError($"{LanhuSyncTool_Tag} 缺少 image_id：LanhuPrefabSource.imageId 与 URL 解析均为空，请用蓝湖浏览器重新生成此 Prefab 以回填 imageId");
                Repaint();
                return;
            }

            try
            {
                using (var api = new LanhuApiClient(_cookie, _mcpUrl))
                {
                    _newSketch = await api.GetSketchData(_url, imageId);
                }
                if (_newSketch == null)
                {
                    _busy = false;
                    _status = "拉取失败：sketch 为空";
                    Repaint();
                    return;
                }

                _newSketchMd5 = $"{imageId}@{DateTime.UtcNow:yyyyMMddHHmmss}";

                // 1) 先释放上一次保留的临时实例（多次点拉取并对比时，必须先 cleanup 上一次的 instance + tempCanvas，
                //    否则 hidden scene 里会堆积旧实例，且 _plan 会失去对前一实例的合法引用）。
                ReleaseLiveInstance();

                // 2) LoadPrefabContents 加载 prefab 到隔离 hidden scene；
                //    套临时 Canvas 让 root.rect.size = (boardW, boardH)，BuildDiff 才能拿到与蓝湖一致的坐标系。
                //    实例保留到 _liveInstance，让 _plan 里的 anchor / go 一直指向"活的"对象——
                //    UI 重绘时直接访问 d.anchor.transform 也不会抛 MissingReferenceException。
                //    实例只在 Apply 完 / 换 prefab / 关窗口 / 用户主动释放 / 异常 时才销毁。
                var prefabPath = AssetDatabase.GetAssetPath(_prefabAsset);
                _liveInstance = PrefabUtility.LoadPrefabContents(prefabPath);
                try
                {
                    var setup = SetupTempCanvasAndForceStretchRoot(_liveInstance,
                        _newSketch.boardWidth, _newSketch.boardHeight);
                    _liveTempCanvas = setup.tempCanvas;
                    _liveOriginal = setup.original;

                    _plan = LanhuSyncTool.BuildDiff(_liveInstance, _newSketch, _url,
                        BuildSyncOptions(), _refPrefabAsset);
                    _plan.rootLayoutWarning = DetectRootLayoutMismatch(_liveOriginal,
                        _newSketch.boardWidth, _newSketch.boardHeight);
                }
                catch
                {
                    // 拉取/构建 diff 过程中异常：立即释放，避免半成品状态。
                    ReleaseLiveInstance();
                    _plan = null;
                    throw;
                }

                _status = $"比对完成（{_plan.fieldDiffs.Count} 字段差）";
                LogSummaryToConsole();
            }
            catch (Exception e)
            {
                _status = "拉取/比对异常：" + e.Message;
                Debug.LogException(e);
            }
            finally
            {
                _busy = false;
                Repaint();
            }
        }

        void ApplyAndSave()
        {
            if (_plan == null || _prefabAsset == null) return;
            if (_liveInstance == null || _liveTempCanvas == null)
            {
                _status = "临时实例已释放，请先点击「拉取并对比」";
                Repaint();
                return;
            }

            var path = AssetDatabase.GetAssetPath(_prefabAsset);
            if (string.IsNullOrEmpty(path))
            {
                _status = "Prefab 路径解析失败";
                return;
            }

            // 复用 FetchAndDiff 保留的 _liveInstance：它仍挂在 _liveTempCanvas 下、root 处于 force-stretch 状态，
            // BuildDiff 阶段算的坐标系与这一刻完全一致。直接调 Apply 即可，无需 plan2 + CopySelectionFlags。
            try
            {
                var syncOpts = BuildSyncOptions();
                int applied = LanhuSyncTool.Apply(_plan, _liveInstance, _newSketchMd5, syncOpts);

                // 写盘前必须先把 _liveInstance 从临时 Canvas 摘下来 + 恢复原 RT。
                // 否则 SaveAsPrefabAsset 会把 force-stretch 的 RT 值 / 临时 Canvas 父节点序列化进 prefab。
                _liveInstance.transform.SetParent(null, false);
                RestoreRootLayout(_liveInstance, _liveOriginal);

                PrefabUtility.SaveAsPrefabAsset(_liveInstance, path);
                AssetDatabase.SaveAssets();

                _status = $"Apply 完成：写入 {applied} 项";
                Debug.Log($"{LanhuSyncTool_Tag} Apply 完成：{path} 写入 {applied} 项");
                LogApplyReport(_plan, applied);

                // 写盘后把 _liveInstance 挂回 _liveTempCanvas + force-stretch，
                // 让接下来的 BuildDiff 复用同一个 board 坐标系，UI 能显示"Apply 后剩余 diff"。
                // 注意：_liveOriginal 是 prefab 内的原 RT 配置，force-stretch 在此之后再次覆盖
                // 它属于"运行期临时状态"，不会再落盘。
                ReparentAndForceStretch(_liveInstance, _liveTempCanvas);
                _plan = LanhuSyncTool.BuildDiff(_liveInstance, _newSketch, _url, syncOpts, _refPrefabAsset);
                _plan.rootLayoutWarning = DetectRootLayoutMismatch(_liveOriginal,
                    _newSketch.boardWidth, _newSketch.boardHeight);
            }
            catch (Exception e)
            {
                _status = "Apply 异常：" + e.Message;
                Debug.LogException(e);
                // 异常时（q2=A）：释放 instance + 清空 _plan，让用户重新拉取避免半成品状态。
                ReleaseLiveInstance();
                _plan = null;
            }
            finally
            {
                Repaint();
            }
        }

        /// <summary>
        /// 把第一份 plan 上用户勾选的字段（按节点路径 + DiffField）拷贝到第二份 plan。
        /// _plan 与 plan2 是分别构建的（各自基于 prefab asset 与 prefab contents 实例），
        /// 而且 _plan 持有的 anchor/go 引用在 UnloadPrefabContents 之后已变 fake-null，
        /// 所以这里改用 FieldDiff.cachedNodePath（在 BuildDiff 末尾回填的字符串快照）做 key，
        /// 不依赖任何 Unity Object 引用是否仍然有效。
        /// </summary>
        static void CopySelectionFlags(DiffPlan src, DiffPlan dst)
        {
            string Key(FieldDiff d) => $"{d.cachedNodePath ?? ""}|{d.field}";
            var srcMap = new Dictionary<string, bool>(StringComparer.Ordinal);
            foreach (var d in src.fieldDiffs)
                srcMap[Key(d)] = d.selected;
            foreach (var d in dst.fieldDiffs)
                if (srcMap.TryGetValue(Key(d), out var sel)) d.selected = sel;
        }

        const string LanhuSyncTool_Tag = "[LanhuSync]";

        #endregion

        #region Console 报告

        void LogSummaryToConsole()
        {
            if (_plan == null) return;
            Debug.Log(
                $"{LanhuSyncTool_Tag} ===== 比对结果 =====\n" +
                $"  Prefab: {AssetDatabase.GetAssetPath(_prefabAsset)}\n" +
                $"  URL: {_url}\n" +
                $"  自动命中(策略1): {_plan.autoHit.Count}\n" +
                $"  重新认领(策略2/3): {_plan.reclaimed.Count}\n" +
                $"  待人工映射: {_plan.unmatched.Count}\n" +
                $"  蓝湖新增: {_plan.newLayers.Count}\n" +
                $"  蓝湖被删: {_plan.deleted.Count}\n" +
                $"  字段差异: {_plan.fieldDiffs.Count}");

            foreach (var m in _plan.reclaimed)
                Debug.Log($"{LanhuSyncTool_Tag}   重新认领: {m.anchorPath}  策略={m.strategy}  layerId {m.cachedLayerId} → {m.newLayer.id}");
            foreach (var m in _plan.unmatched)
                Debug.LogWarning($"{LanhuSyncTool_Tag}   待人工映射: {m.anchorPath}  layerId={m.cachedLayerId} 在新设计中找不到，且 name+父 / 路径 都没匹配");
            foreach (var l in _plan.newLayers)
                Debug.LogWarning($"{LanhuSyncTool_Tag}   蓝湖新增: [{l.type}] {l.absolutePath}");
            foreach (var m in _plan.deleted)
                Debug.Log($"{LanhuSyncTool_Tag}   蓝湖被删（保留 Unity 节点）: {m.anchorPath}");
        }

        void LogApplyReport(DiffPlan plan, int applied)
        {
            Debug.Log($"{LanhuSyncTool_Tag} ===== Apply 报告 =====\n  写入项数: {applied}");
            foreach (var d in plan.fieldDiffs.Where(d => d.selected))
            {
                // 用 cachedNodePath 而非 d.anchor.transform，保持与 UI / CopySelectionFlags 一致的口径，
                // 即使 anchor 引用已变 fake-null 也能输出有效路径。
                string nodePath = !string.IsNullOrEmpty(d.cachedNodePath)
                    ? d.cachedNodePath
                    : (d.anchor != null ? LanhuSyncTool.GetHierarchyPath(d.anchor.transform) : "(null)");
                Debug.Log($"{LanhuSyncTool_Tag}   ✓ {nodePath}  [{d.field}] {d.description}");
            }
        }

        #endregion
    }
}
#endif
