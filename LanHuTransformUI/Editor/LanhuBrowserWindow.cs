// 该文件由Cursor 自动生成
#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using LanHuTransform.Editor.NodeCreators;
using Newtonsoft.Json;
using UnityEditor;
using UnityEngine;
#if HAS_TMP
using TMPro;
#endif

namespace LanHuTransform.Editor
{
    public class LanhuBrowserWindow : EditorWindow
    {
        #region EditorPrefs keys

        const string PK_Cookie     = "LanhuBrowser_Cookie";
        const string PK_McpUrl     = "LanhuBrowser_McpUrl";
        const string PK_OutputRoot = "LanhuBrowser_OutputRoot";
        const string PK_FontGUID   = "LanhuBrowser_FontGUID";
        const string PK_LastUrl    = "LanhuBrowser_LastUrl";
        const string PK_ImportSlc  = "LanhuBrowser_ImportSlices";
        const string PK_ImportTxt  = "LanhuBrowser_ImportTexts";
        const string PK_SavePrefab = "LanhuBrowser_SavePrefab";
        const string PK_PrefabDir  = "LanhuBrowser_PrefabDir";
        const string PK_History    = "LanhuBrowser_History";
        const string PK_StrokeIdx = "LanhuBrowser_StrokeStrategyIndex";
        const string PK_GradIdx  = "LanhuBrowser_GradientStrategyIndex";
        const string PK_McpPort  = "LanhuBrowser_McpPort";
        const string PK_DefaultFontSize = "LanhuBrowser_DefaultFontSize";
        const string PK_TextBackend = "LanhuBrowser_TextBackend";
        const string PK_TmpFontGUID = "LanhuBrowser_TmpFontGUID";
        const string PK_TmpOutlineFactor = "LanhuBrowser_TmpOutlineFactor";
        const string PK_AppendDesign = "LanhuBrowser_AppendDesignName";
        const string PK_IncludeProject = "LanhuBrowser_IncludeProjectInPath";
        const string PK_ForceDownload = "LanhuBrowser_ForceDownloadAll";

        #endregion

        #region State

        string _cookie = "";
        string _mcpUrl = "http://localhost:8000/mcp";
        int _mcpPort = 8000;
        int _pendingPort = 8000;
        string _outputRoot = "Assets/LanHuUI";
        string _lastUrl = "";
        bool _importSlices = true;
        bool _importTexts = true;
        bool _forceDownloadAll;
        bool _savePrefab;
        bool _appendDesignName = true;
        bool _includeProjectInPath = true;
        string _prefabDir = "Assets/LanHuUI/Prefabs";
        Font _customFont;
        int _defaultFontSize = 24;
        TextBackend _textBackend = TextBackend.LegacyText;
        float _tmpOutlineFactor = 2f;
#if HAS_TMP
        TMP_FontAsset _tmpFontAsset;
#endif

        LanhuApiClient _api;
        List<DesignInfo> _designs = new();
        List<SliceInfo> _slices = new();
        SketchData _sketchData;
        List<ProjectHistoryEntry> _history = new();
        HashSet<int> _selectedDesigns = new();
        int _detailDesignIndex = -1;

        // ── 设计图分组（v1.1） ──
        // _sectors: 蓝湖原生分组（GetProjectSectors 直出）；null = 拉取失败 → 列表降级扁平
        // _groups : 由 _designs + _sectors 装配的视图模型；null = 扁平模式（与 _sectors==null 同步）
        // _foldStates: 各组当前折叠状态（true=展开），缺省视为展开；不持久化
        // _searchSavedFold: 搜索期间备份的折叠状态；非 null 表示当前处于搜索态
        List<SectorInfo> _sectors;
        List<DesignGroup> _groups;
        Dictionary<string, bool> _foldStates = new();
        Dictionary<string, bool> _searchSavedFold;

        bool _configFoldout = true;
        bool _mcpFoldout;
        bool _historyFoldout;
        Vector2 _designScroll;
        Vector2 _detailScroll;
        string _searchFilter = "";
        string _statusMsg = "";
        bool _isBusy;
        string _projectName = "";
        ResourcePlan _resourcePlan;

        List<TeamProjectInfo> _teamProjects = new();
        bool _showProjectPicker;
        Vector2 _projectPickScroll;

        List<ITextStrokeStrategy> _strokeStrategies = new();
        string[] _strokeStrategyNames = Array.Empty<string>();
        int _strokeStrategyIndex;

        List<ITextGradientStrategy> _gradientStrategies = new();
        string[] _gradientStrategyNames = Array.Empty<string>();
        int _gradientStrategyIndex;

        bool _textEffectsFoldout = true;

        static readonly string[] TextBackendLabels = { "Legacy Text", "TextMeshPro" };

        internal enum ResourceAction
        {
            PreviewOnly,
            SingleDownload,
            SingleBuild,
            BatchDownload,
            BatchBuild,
        }

        internal class ResourcePlan
        {
            public ResourceAction action;
            public List<DesignResourceBundle> designs = new();
            public List<ResourceConflictGroup> groups = new();
            public int DownloadCount => groups.Count(g => g.SelectedCandidate != null);
            public int CandidateCount => designs.Sum(d => d.candidates.Count);
            public int ConflictCount => groups.Count(g => g.IsConflict);
            public bool HasConflicts => ConflictCount > 0;
        }

        internal class DesignResourceBundle
        {
            public DesignInfo design;
            public SketchData sketch;
            public List<ResourceCandidate> candidates = new();

            public Dictionary<string, string> BuildSliceMap()
            {
                var map = new Dictionary<string, string>();
                foreach (var c in candidates)
                {
                    if (string.IsNullOrEmpty(c.mapKey) || c.group?.SelectedCandidate == null)
                        continue;
                    map[c.mapKey] = c.assetPath;
                }
                return map;
            }
        }

        internal class ResourceConflictGroup
        {
            public string assetPath;
            public string localPath;
            public List<ResourceCandidate> candidates = new();
            public int selectedIndex;

            public bool IsConflict => candidates.Count > 1;
            public bool HasExistingFile => !string.IsNullOrEmpty(localPath) && File.Exists(localPath);
            public ResourceCandidate SelectedCandidate
                => candidates.Count == 0 ? null : candidates[Mathf.Clamp(selectedIndex, 0, candidates.Count - 1)];
        }

        internal class ResourceCandidate
        {
            public string designName;
            public string imageId;
            public string layerId;
            public string mapKey;
            public string layerPath;
            public string sourceUrl;
            public string localPath;
            public string assetPath;
            public string kind;
            public string format;
            public bool isCommon;
            public bool isFillImage;
            public int targetWidth;
            public int targetHeight;
            public ResourceConflictGroup group;
        }

        bool IsTmpSelected => _textBackend == TextBackend.TextMeshPro;
        bool IsTmpInstalled =>
#if HAS_TMP
            true;
#else
            false;
#endif
        bool IsTmpEssentialsReady =>
#if HAS_TMP
            TMP_Settings.instance != null && TMP_Settings.defaultFontAsset != null;
#else
            false;
#endif
        bool CanBuild => !IsTmpSelected || (IsTmpInstalled && IsTmpEssentialsReady);

        #endregion

        [MenuItem("Tools/蓝湖UI/浏览器", priority = 1)]
        static void ShowWindow()
        {
            var win = GetWindow<LanhuBrowserWindow>("蓝湖 UI 浏览器");
            win.minSize = new Vector2(720, 500);
        }

        void OnEnable()
        {
            _cookie     = EditorPrefs.GetString(PK_Cookie, "");
            _mcpUrl     = EditorPrefs.GetString(PK_McpUrl, "http://localhost:8000/mcp");
            _mcpPort    = EditorPrefs.GetInt(PK_McpPort, ExtractPort(_mcpUrl));
            _pendingPort = _mcpPort;
            _outputRoot = EditorPrefs.GetString(PK_OutputRoot, "Assets/LanHuUI");
            _lastUrl    = EditorPrefs.GetString(PK_LastUrl, "");
            _importSlices = EditorPrefs.GetBool(PK_ImportSlc, true);
            _importTexts  = EditorPrefs.GetBool(PK_ImportTxt, true);
            _forceDownloadAll = EditorPrefs.GetBool(PK_ForceDownload, false);
            _savePrefab   = EditorPrefs.GetBool(PK_SavePrefab, false);
            _appendDesignName = EditorPrefs.GetBool(PK_AppendDesign, true);
            _includeProjectInPath = EditorPrefs.GetBool(PK_IncludeProject, true);
            _prefabDir    = EditorPrefs.GetString(PK_PrefabDir, "Assets/LanHuUI/Prefabs");

            _defaultFontSize = EditorPrefs.GetInt(PK_DefaultFontSize, 24);

            var fontGuid = EditorPrefs.GetString(PK_FontGUID, "");
            if (!string.IsNullOrEmpty(fontGuid))
            {
                var fontPath = AssetDatabase.GUIDToAssetPath(fontGuid);
                if (!string.IsNullOrEmpty(fontPath))
                    _customFont = AssetDatabase.LoadAssetAtPath<Font>(fontPath);
            }

            _textBackend = (TextBackend)EditorPrefs.GetInt(PK_TextBackend, 0);
            _tmpOutlineFactor = EditorPrefs.GetFloat(PK_TmpOutlineFactor, 2f);
#if HAS_TMP
            var tmpFontGuid = EditorPrefs.GetString(PK_TmpFontGUID, "");
            if (!string.IsNullOrEmpty(tmpFontGuid))
            {
                var tmpFontPath = AssetDatabase.GUIDToAssetPath(tmpFontGuid);
                if (!string.IsNullOrEmpty(tmpFontPath))
                    _tmpFontAsset = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(tmpFontPath);
            }
#endif

            LoadHistory();
            RecreateApiClient();
            InitStrokeStrategies();
        }

        void OnDisable()
        {
            _api?.Dispose();
            _api = null;
        }

        void RecreateApiClient()
        {
            _api?.Dispose();
            _api = new LanhuApiClient(_cookie, _mcpUrl);
        }

        void ApplyPortChange(int newPort)
        {
            _mcpUrl = ReplacePort(_mcpUrl, newPort);
            _mcpPort = newPort;
            _pendingPort = newPort;

            EditorPrefs.SetString(PK_McpUrl, _mcpUrl);
            EditorPrefs.SetInt(PK_McpPort, _mcpPort);

            UpdateCursorMcpJson(newPort);

            _api?.UpdateMcpUrl(_mcpUrl);
            _api?.ResetSession();

            Debug.Log($"[LanhuBrowser] MCP 端口已更改为 {newPort}，地址: {_mcpUrl}");
            EditorUtility.DisplayDialog("MCP 端口已更新",
                $"端口已更改为 {newPort}\n地址: {_mcpUrl}\n\n" +
                "Cursor 的 mcp.json 已同步更新。\n" +
                "如 Cursor MCP 未自动重连，请在 Cursor 中手动刷新 MCP 服务。",
                "OK");
            Repaint();
        }

        void InitStrokeStrategies()
        {
            _strokeStrategies.Clear();
            foreach (var type in TypeCache.GetTypesDerivedFrom(typeof(ITextStrokeStrategy)))
            {
                if (type.IsAbstract || type.IsInterface) continue;
                try { _strokeStrategies.Add((ITextStrokeStrategy)Activator.CreateInstance(type)); }
                catch (Exception e) { Debug.LogWarning($"[LanhuBrowser] Failed to create stroke strategy {type.Name}: {e.Message}"); }
            }
            _strokeStrategyNames = _strokeStrategies.Select(s => s.DisplayName).ToArray();
            _strokeStrategyIndex = Mathf.Clamp(EditorPrefs.GetInt(PK_StrokeIdx, 0), 0, Mathf.Max(0, _strokeStrategies.Count - 1));

            _gradientStrategies.Clear();
            foreach (var type in TypeCache.GetTypesDerivedFrom(typeof(ITextGradientStrategy)))
            {
                if (type.IsAbstract || type.IsInterface) continue;
                try { _gradientStrategies.Add((ITextGradientStrategy)Activator.CreateInstance(type)); }
                catch (Exception e) { Debug.LogWarning($"[LanhuBrowser] Failed to create gradient strategy {type.Name}: {e.Message}"); }
            }
            _gradientStrategyNames = _gradientStrategies.Select(s => s.DisplayName).ToArray();
            _gradientStrategyIndex = Mathf.Clamp(EditorPrefs.GetInt(PK_GradIdx, 0), 0, Mathf.Max(0, _gradientStrategies.Count - 1));
        }

        ITextStrokeStrategy CurrentStrokeStrategy
            => _strokeStrategies.Count > 0 && _strokeStrategyIndex < _strokeStrategies.Count
                ? _strokeStrategies[_strokeStrategyIndex] : null;

        ITextGradientStrategy CurrentGradientStrategy
            => _gradientStrategies.Count > 0 && _gradientStrategyIndex < _gradientStrategies.Count
                ? _gradientStrategies[_gradientStrategyIndex] : null;

        LanhuUIPrefabBuilder.BuildOptions BuildOptionsFromUI(Dictionary<string, string> sliceMap, string imageId)
        {
            var opts = new LanhuUIPrefabBuilder.BuildOptions
            {
                importSlices = _importSlices,
                importTexts = _importTexts,
                customFont = _customFont,
                defaultFontSize = _defaultFontSize,
                savePrefab = _savePrefab,
                prefabDir = _prefabDir,
                slicePathMap = sliceMap,
                textBackend = _textBackend,
                tmpOutlineFactor = _tmpOutlineFactor,
                strokeStrategy = IsTmpSelected ? null : CurrentStrokeStrategy,
                gradientStrategy = IsTmpSelected ? null : CurrentGradientStrategy,
                sourceUrl = _lastUrl,
                imageId = imageId,
                projectName = _projectName,
#if HAS_TMP
                tmpFontAsset = _tmpFontAsset,
#endif
            };
            return opts;
        }

        #region GUI

        void OnGUI()
        {
            DrawTopBar();
            DrawConfigSection();
            EditorGUILayout.Space(4);
            DrawUrlInputSection();
            EditorGUILayout.Space(4);
            DrawHistorySection();
            EditorGUILayout.Space(4);

            if (_showProjectPicker)
            {
                DrawProjectPicker();
            }
            else if (_designs.Count > 0)
            {
                EditorGUILayout.BeginHorizontal();
                DrawDesignListPanel();
                DrawDetailPanel();
                EditorGUILayout.EndHorizontal();
            }

            DrawStatusBar();
        }

        void DrawTopBar()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                GUILayout.Label("蓝湖 UI 浏览器", EditorStyles.boldLabel);
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("同步窗口", EditorStyles.toolbarButton, GUILayout.Width(72)))
                    EditorApplication.ExecuteMenuItem("Tools/蓝湖UI/同步");
                if (GUILayout.Button("调色板", EditorStyles.toolbarButton, GUILayout.Width(60)))
                    EditorApplication.ExecuteMenuItem("Tools/蓝湖UI/打开调色板资产");
            }
        }

        void DrawConfigSection()
        {
            _configFoldout = EditorGUILayout.Foldout(_configFoldout, "配置", true, EditorStyles.foldoutHeader);
            if (!_configFoldout) return;

            EditorGUI.indentLevel++;

            // ── 连接 ──
            DrawSectionHeader("连接");

            EditorGUI.BeginChangeCheck();
            _cookie = EditorGUILayout.PasswordField("Cookie", _cookie);
            if (EditorGUI.EndChangeCheck())
            {
                EditorPrefs.SetString(PK_Cookie, _cookie);
                _api?.UpdateCookie(_cookie);
            }

            var mcpLabel = _api != null && _api.McpAvailable ? "MCP: 已连接" : "MCP: 未连接";
            _mcpFoldout = EditorGUILayout.Foldout(_mcpFoldout, "MCP 设置  " + mcpLabel, true);
            if (_mcpFoldout)
            {
                EditorGUI.indentLevel++;

                EditorGUI.BeginChangeCheck();
                _mcpUrl = EditorGUILayout.TextField("MCP 地址", _mcpUrl);
                if (EditorGUI.EndChangeCheck())
                {
                    EditorPrefs.SetString(PK_McpUrl, _mcpUrl);
                    _api?.UpdateMcpUrl(_mcpUrl);
                    _mcpPort = ExtractPort(_mcpUrl);
                    _pendingPort = _mcpPort;
                    EditorPrefs.SetInt(PK_McpPort, _mcpPort);
                }

                using (new EditorGUILayout.HorizontalScope())
                {
                    _pendingPort = EditorGUILayout.IntField("MCP 端口", _pendingPort);
                    bool portChanged = _pendingPort != _mcpPort;
                    EditorGUI.BeginDisabledGroup(!portChanged);
                    if (GUILayout.Button("确认并重启", GUILayout.Width(100)))
                        ApplyPortChange(_pendingPort);
                    EditorGUI.EndDisabledGroup();
                }

                EditorGUI.indentLevel--;
            }

            // ── 输出 ──
            DrawSectionHeader("输出");

            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUI.BeginChangeCheck();
                _outputRoot = EditorGUILayout.TextField("资源输出路径", _outputRoot);
                if (EditorGUI.EndChangeCheck())
                    EditorPrefs.SetString(PK_OutputRoot, _outputRoot);

                if (GUILayout.Button("...", GUILayout.Width(30)))
                {
                    var path = EditorUtility.OpenFolderPanel("选择资源输出目录", _outputRoot, "");
                    if (!string.IsNullOrEmpty(path))
                    {
                        _outputRoot = ToAssetsPath(path);
                        EditorPrefs.SetString(PK_OutputRoot, _outputRoot);
                    }
                }
            }

            EditorGUI.BeginChangeCheck();
            _appendDesignName = EditorGUILayout.Toggle("文件名拼接设计图名", _appendDesignName);
            if (EditorGUI.EndChangeCheck()) EditorPrefs.SetBool(PK_AppendDesign, _appendDesignName);

            EditorGUI.BeginChangeCheck();
            _includeProjectInPath = EditorGUILayout.Toggle(
                new GUIContent("资源路径拼接项目名",
                    "ON：图片资源放到 {资源输出路径}/{项目名}/... 下；公共资源放到 {资源输出路径}/{项目名}/Common/UI/\n" +
                    "OFF：图片资源直接放到 {资源输出路径}/{设计图名}/UI/；公共资源放到 {资源输出路径}/Common/UI/\n" +
                    "（不影响 Prefab 路径）"),
                _includeProjectInPath);
            if (EditorGUI.EndChangeCheck()) EditorPrefs.SetBool(PK_IncludeProject, _includeProjectInPath);

            EditorGUI.BeginChangeCheck();
            _savePrefab = EditorGUILayout.Toggle("保存为 Prefab", _savePrefab);
            if (EditorGUI.EndChangeCheck()) EditorPrefs.SetBool(PK_SavePrefab, _savePrefab);

            if (_savePrefab)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUI.BeginChangeCheck();
                    _prefabDir = EditorGUILayout.TextField("    Prefab 路径", _prefabDir);
                    if (EditorGUI.EndChangeCheck())
                        EditorPrefs.SetString(PK_PrefabDir, _prefabDir);

                    if (GUILayout.Button("...", GUILayout.Width(30)))
                    {
                        var path = EditorUtility.OpenFolderPanel("选择 Prefab 目录", _prefabDir, "");
                        if (!string.IsNullOrEmpty(path))
                        {
                            _prefabDir = ToAssetsPath(path);
                            EditorPrefs.SetString(PK_PrefabDir, _prefabDir);
                        }
                    }
                }
            }

            // ── 导入选项 ──
            DrawSectionHeader("导入选项");

            EditorGUI.BeginChangeCheck();
            _importSlices = EditorGUILayout.Toggle("导入切图 (Image)", _importSlices);
            if (EditorGUI.EndChangeCheck()) EditorPrefs.SetBool(PK_ImportSlc, _importSlices);

            EditorGUI.BeginChangeCheck();
            _importTexts = EditorGUILayout.Toggle("导入文本 (Text)", _importTexts);
            if (EditorGUI.EndChangeCheck()) EditorPrefs.SetBool(PK_ImportTxt, _importTexts);

            EditorGUI.BeginChangeCheck();
            _forceDownloadAll = EditorGUILayout.Toggle(
                new GUIContent("强制重新下载图片",
                    "ON：下载切图 / 图片填充时无视本地是否已存在，全部重新下载（覆盖已有文件）。\n" +
                    "OFF（默认）：本地已有同名文件则跳过该次下载（_com 公共资源仍会重新拉取以保证一致）。"),
                _forceDownloadAll);
            if (EditorGUI.EndChangeCheck()) EditorPrefs.SetBool(PK_ForceDownload, _forceDownloadAll);

            // ── 文本设置 ──
            DrawSectionHeader("文本设置");

            EditorGUI.BeginChangeCheck();
            _textBackend = (TextBackend)EditorGUILayout.Popup("文本组件", (int)_textBackend, TextBackendLabels);
            if (EditorGUI.EndChangeCheck())
                EditorPrefs.SetInt(PK_TextBackend, (int)_textBackend);

            if (IsTmpSelected && !IsTmpInstalled)
                EditorGUILayout.HelpBox("项目未安装 TextMeshPro，请通过 Package Manager 安装 com.unity.textmeshpro", MessageType.Warning);
            else if (IsTmpSelected && !IsTmpEssentialsReady)
                EditorGUILayout.HelpBox("请先导入 TMP 基础资源：Window → TextMeshPro → Import TMP Essential Resources", MessageType.Warning);

            if (IsTmpSelected)
            {
#if HAS_TMP
                EditorGUI.BeginChangeCheck();
                _tmpFontAsset = (TMP_FontAsset)EditorGUILayout.ObjectField("TMP 字体", _tmpFontAsset, typeof(TMP_FontAsset), false);
                if (EditorGUI.EndChangeCheck())
                {
                    var guid = _tmpFontAsset != null
                        ? AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(_tmpFontAsset))
                        : "";
                    EditorPrefs.SetString(PK_TmpFontGUID, guid);
                }
#endif
                EditorGUI.BeginChangeCheck();
                _tmpOutlineFactor = EditorGUILayout.Slider("TMP 描边系数", _tmpOutlineFactor, 0.5f, 5f);
                if (EditorGUI.EndChangeCheck())
                    EditorPrefs.SetFloat(PK_TmpOutlineFactor, _tmpOutlineFactor);
                EditorGUILayout.LabelField(
                    "    蓝湖描边为像素值；TMP 描边为 SDF 归一化值（0 = 无描边，0.5 = 最大描边，字形一半宽度被描边填充）。" +
                    $"换算公式: borderWidth / fontSize × {_tmpOutlineFactor:F1}，clamp 0~0.5",
                    EditorStyles.wordWrappedMiniLabel);
            }
            else
            {
                EditorGUI.BeginChangeCheck();
                _customFont = (Font)EditorGUILayout.ObjectField("默认字体", _customFont, typeof(Font), false);
                if (EditorGUI.EndChangeCheck())
                {
                    var guid = _customFont != null
                        ? AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(_customFont))
                        : "";
                    EditorPrefs.SetString(PK_FontGUID, guid);
                }
            }

            EditorGUI.BeginChangeCheck();
            _defaultFontSize = EditorGUILayout.IntField("默认字号 (Font Size)", _defaultFontSize);
            if (EditorGUI.EndChangeCheck())
            {
                _defaultFontSize = Mathf.Max(1, _defaultFontSize);
                EditorPrefs.SetInt(PK_DefaultFontSize, _defaultFontSize);
            }

            if (!IsTmpSelected)
            {
                EditorGUILayout.Space(4);
                _textEffectsFoldout = EditorGUILayout.Foldout(_textEffectsFoldout, "文本效果设置", true);
                if (_textEffectsFoldout)
                {
                    EditorGUI.indentLevel++;

                    if (_strokeStrategies.Count > 0)
                    {
                        EditorGUI.BeginChangeCheck();
                        _strokeStrategyIndex = EditorGUILayout.Popup("描边方式", _strokeStrategyIndex, _strokeStrategyNames);
                        if (EditorGUI.EndChangeCheck())
                            EditorPrefs.SetInt(PK_StrokeIdx, _strokeStrategyIndex);
                        CurrentStrokeStrategy?.DrawOptionsGUI();
                    }

                    EditorGUILayout.Space(2);

                    if (_gradientStrategies.Count > 0)
                    {
                        EditorGUI.BeginChangeCheck();
                        _gradientStrategyIndex = EditorGUILayout.Popup("渐变方式", _gradientStrategyIndex, _gradientStrategyNames);
                        if (EditorGUI.EndChangeCheck())
                            EditorPrefs.SetInt(PK_GradIdx, _gradientStrategyIndex);
                        CurrentGradientStrategy?.DrawOptionsGUI();
                    }

                    EditorGUI.indentLevel--;
                }
            }

            EditorGUI.indentLevel--;
        }

        static void DrawSectionHeader(string title)
        {
            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
        }

        void DrawUrlInputSection()
        {
            EditorGUILayout.LabelField("项目 URL", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                _lastUrl = EditorGUILayout.TextField(_lastUrl);
                EditorGUI.BeginDisabledGroup(_isBusy || string.IsNullOrEmpty(_lastUrl));
                if (GUILayout.Button("加载", GUILayout.Width(60)))
                    LoadDesignsFromUrl(_lastUrl);
                EditorGUI.EndDisabledGroup();
            }
        }

        void DrawHistorySection()
        {
            if (_history.Count == 0) return;

            _historyFoldout = EditorGUILayout.Foldout(_historyFoldout, $"历史记录 ({_history.Count})", true);
            if (!_historyFoldout) return;

            EditorGUI.indentLevel++;
            for (int i = 0; i < _history.Count; i++)
            {
                var h = _history[i];
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button(h.projectName, EditorStyles.linkLabel))
                    {
                        _lastUrl = h.url;
                        LoadDesignsFromUrl(h.url);
                    }
                    if (GUILayout.Button("x", GUILayout.Width(20)))
                    {
                        _history.RemoveAt(i);
                        SaveHistory();
                        GUIUtility.ExitGUI();
                    }
                }
            }
            EditorGUI.indentLevel--;
        }

        void DrawDesignListPanel()
        {
            EditorGUILayout.BeginVertical(GUILayout.Width(position.width * 0.45f));

            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField($"设计图 ({_designs.Count})", EditorStyles.boldLabel);

                // 搜索框变化时同步切换"强制全展开 / 还原折叠"
                EditorGUI.BeginChangeCheck();
                _searchFilter = EditorGUILayout.TextField(_searchFilter, EditorStyles.toolbarSearchField);
                if (EditorGUI.EndChangeCheck())
                    OnSearchFilterChanged();

                if (GUILayout.Button("刷新", GUILayout.Width(50)))
                    LoadDesignsFromUrl(_lastUrl);
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("全选", GUILayout.Width(50)))
                {
                    for (int i = 0; i < _designs.Count; i++) _selectedDesigns.Add(i);
                }
                if (GUILayout.Button("取消", GUILayout.Width(50)))
                    _selectedDesigns.Clear();

                GUILayout.FlexibleSpace();
                EditorGUI.BeginDisabledGroup(_isBusy || _selectedDesigns.Count == 0);
                if (GUILayout.Button("预览资源", GUILayout.Width(80)))
                    PrepareResourcePreview(ResourceAction.PreviewOnly, _selectedDesigns.OrderBy(i => i).ToList(), false);
                EditorGUI.EndDisabledGroup();
                EditorGUI.BeginDisabledGroup(_isBusy || _selectedDesigns.Count == 0);
                if (GUILayout.Button($"批量下载 ({_selectedDesigns.Count})", GUILayout.Width(120)))
                    BatchDownloadSlices();
                EditorGUI.EndDisabledGroup();
                EditorGUI.BeginDisabledGroup(_isBusy || _selectedDesigns.Count == 0 || !CanBuild);
                if (GUILayout.Button($"批量生成 ({_selectedDesigns.Count})", GUILayout.Width(120)))
                    BatchBuild();
                EditorGUI.EndDisabledGroup();
            }

            _designScroll = EditorGUILayout.BeginScrollView(_designScroll);

            bool isSearching = !string.IsNullOrEmpty(_searchFilter);

            if (_groups == null)
            {
                // ── Fallback：sectors 拉取失败时退化为扁平列表（与改造前等价） ──
                for (int i = 0; i < _designs.Count; i++)
                {
                    var d = _designs[i];
                    if (isSearching && d.name.IndexOf(_searchFilter, StringComparison.OrdinalIgnoreCase) < 0)
                        continue;
                    DrawDesignRow(i, d);
                }
            }
            else
            {
                // ── 折叠树渲染 ──
                foreach (var g in _groups)
                {
                    var visibleIndices = isSearching
                        ? g.designIndices.Where(i =>
                            _designs[i].name.IndexOf(_searchFilter, StringComparison.OrdinalIgnoreCase) >= 0).ToList()
                        : g.designIndices;

                    // 搜索期间空组隐藏；非搜索期间"未分组"即便为 0 也展示（与蓝湖网页一致）
                    if (isSearching && visibleIndices.Count == 0) continue;

                    bool expanded = !_foldStates.TryGetValue(g.key, out var v) || v;
                    if (isSearching) expanded = true;

                    using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox))
                    {
                        // 标题前留一个空格，让折叠箭头 ▼/▶ 与组名之间不至于贴在一起
                        var newExpanded = EditorGUILayout.Foldout(
                            expanded, $"  {g.displayName} ({visibleIndices.Count})", true);
                        if (!isSearching && newExpanded != expanded)
                            _foldStates[g.key] = newExpanded;
                        expanded = newExpanded;

                        EditorGUI.BeginDisabledGroup(visibleIndices.Count == 0);
                        if (GUILayout.Button("全选", GUILayout.Width(40)))
                            foreach (var i in visibleIndices) _selectedDesigns.Add(i);
                        if (GUILayout.Button("反选", GUILayout.Width(40)))
                            foreach (var i in visibleIndices)
                                if (!_selectedDesigns.Remove(i)) _selectedDesigns.Add(i);
                        EditorGUI.EndDisabledGroup();
                    }

                    if (!expanded) continue;

                    EditorGUI.indentLevel++;
                    if (visibleIndices.Count == 0)
                    {
                        // "未分组" 在成员为 0 时的占位提示（其他组在搜索期已被跳过，不会到这里）
                        EditorGUILayout.LabelField("(无未分组设计图)", EditorStyles.miniLabel);
                    }
                    else
                    {
                        foreach (var i in visibleIndices)
                            DrawDesignRow(i, _designs[i]);
                    }
                    EditorGUI.indentLevel--;
                }
            }

            EditorGUILayout.EndScrollView();
            EditorGUILayout.EndVertical();
        }

        /// <summary>
        /// 绘制一行设计图（Toggle + 标题按钮），保留 _detailDesignIndex 高亮与详情点击逻辑。
        /// 从扁平模式与折叠模式共享。
        /// </summary>
        void DrawDesignRow(int i, DesignInfo d)
        {
            using (new EditorGUILayout.HorizontalScope(
                i == _detailDesignIndex ? "SelectionRect" : "box"))
            {
                // 自绘 Toggle：扩大命中区域避免组内行 indent 后小方框难点中。
                // EditorGUILayout.Toggle(GUILayout.Width(N)) 给的是布局宽度，但实际 hit area
                // 受 EditorStyles.toggle 限制只覆盖中间 ~14px 的小方框；indent 后更难点。
                // 这里改用 GetRect + GUI.Toggle，整个矩形都是命中目标。
                var sel = _selectedDesigns.Contains(i);
                var toggleRect = GUILayoutUtility.GetRect(
                    24, EditorGUIUtility.singleLineHeight,
                    GUILayout.Width(24), GUILayout.ExpandWidth(false));
                var newSel = GUI.Toggle(toggleRect, sel, GUIContent.none);
                if (newSel != sel)
                {
                    if (newSel) _selectedDesigns.Add(i);
                    else _selectedDesigns.Remove(i);
                }

                // 勾选框与标题之间留一段视觉间距，避免折叠展开后 ✓ 紧贴 [N]...
                GUILayout.Space(6);

                if (GUILayout.Button($"[{d.index}] {d.name}  ({d.width}x{d.height})", EditorStyles.label))
                {
                    _detailDesignIndex = i;
                    LoadDesignDetail(d);
                }
            }
        }

        /// <summary>
        /// 搜索框文本变化时切换折叠状态：
        /// - 进入搜索（空 → 非空）：备份当前折叠状态，全部展开
        /// - 退出搜索（非空 → 空）：还原备份的折叠状态
        /// 二者均不写 EditorPrefs（运行时态）。
        /// </summary>
        void OnSearchFilterChanged()
        {
            bool nowSearching = !string.IsNullOrEmpty(_searchFilter);
            bool wasSearching = _searchSavedFold != null;
            if (nowSearching && !wasSearching)
            {
                _searchSavedFold = new Dictionary<string, bool>(_foldStates);
                _foldStates.Clear();
            }
            else if (!nowSearching && wasSearching)
            {
                _foldStates = _searchSavedFold;
                _searchSavedFold = null;
            }
        }

        void DrawProjectPicker()
        {
            EditorGUILayout.LabelField("选择项目", EditorStyles.boldLabel);
            _projectPickScroll = EditorGUILayout.BeginScrollView(_projectPickScroll);
            foreach (var team in _teamProjects)
            {
                EditorGUILayout.LabelField(team.teamName, EditorStyles.boldLabel);
                EditorGUI.indentLevel++;
                foreach (var proj in team.projects)
                {
                    if (GUILayout.Button(proj.name, EditorStyles.linkLabel))
                    {
                        var projUrl = $"https://lanhuapp.com/web/#/item/project/stage?tid={proj.teamId}&pid={proj.id}";
                        _lastUrl = projUrl;
                        EditorPrefs.SetString(PK_LastUrl, projUrl);
                        _showProjectPicker = false;
                        _teamProjects.Clear();
                        _projectName = proj.name;
                        LoadDesignsFromUrl(projUrl);
                    }
                }
                EditorGUI.indentLevel--;
            }
            EditorGUILayout.EndScrollView();
        }

        void DrawDetailPanel()
        {
            EditorGUILayout.BeginVertical("box");

            if (_detailDesignIndex < 0 || _detailDesignIndex >= _designs.Count)
            {
                EditorGUILayout.LabelField("← 选择一个设计图查看详情");
                EditorGUILayout.EndVertical();
                return;
            }

            var design = _designs[_detailDesignIndex];
            EditorGUILayout.LabelField(design.name, EditorStyles.boldLabel);
            EditorGUILayout.LabelField($"尺寸: {design.width} x {design.height}");

            _detailScroll = EditorGUILayout.BeginScrollView(_detailScroll);

            if (_slices.Count > 0)
            {
                EditorGUILayout.LabelField($"切图 ({_slices.Count})", EditorStyles.boldLabel);
                foreach (var s in _slices)
                {
                    EditorGUILayout.LabelField($"  {s.layerPath}  [{s.width}x{s.height}]",
                        EditorStyles.miniLabel);
                }
            }

            if (_sketchData != null)
            {
                int textCount = CountTextLayers(_sketchData.layers);
                int imgCount = CountImageLayers(_sketchData.layers);
                EditorGUILayout.Space(4);
                EditorGUILayout.LabelField($"图层: 文本={textCount}  图片={imgCount}", EditorStyles.boldLabel);

                DrawLayerTree(_sketchData.layers, 0);
            }

            EditorGUILayout.EndScrollView();

            EditorGUILayout.Space(4);
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUI.BeginDisabledGroup(_isBusy);
                if (GUILayout.Button("预览资源"))
                    PrepareResourcePreview(ResourceAction.PreviewOnly, new List<int> { _detailDesignIndex }, false);
                EditorGUI.EndDisabledGroup();
                EditorGUI.BeginDisabledGroup(_isBusy);
                if (GUILayout.Button("下载资源"))
                    DownloadSlicesForDesign(design);
                EditorGUI.EndDisabledGroup();
                EditorGUI.BeginDisabledGroup(_isBusy || !CanBuild);
                if (GUILayout.Button("生成 UI 预设"))
                    BuildSingleDesign(design);
                EditorGUI.EndDisabledGroup();
            }

            EditorGUILayout.EndVertical();
        }

        void DrawLayerTree(List<SketchLayer> layers, int indent)
        {
            foreach (var l in layers)
            {
                if (!l.visible) continue;
                string prefix = new string(' ', indent * 4);
                string icon = l.type == "textLayer" ? "T" : l.hasExportImage ? "I" : "G";
                string extra = l.type == "textLayer" ? $" \"{l.textContent}\" {l.fontSize:F1}px" : "";
                EditorGUILayout.LabelField($"{prefix}[{icon}] {l.name}{extra}", EditorStyles.miniLabel);
                if (l.children.Count > 0)
                    DrawLayerTree(l.children, indent + 1);
            }
        }

        void DrawStatusBar()
        {
            if (!string.IsNullOrEmpty(_statusMsg))
            {
                EditorGUILayout.Space(2);
                EditorGUILayout.HelpBox(_statusMsg, _isBusy ? MessageType.Info : MessageType.None);
            }
        }

        #endregion

        #region Async operations

        void LoadDesignsFromUrl(string url)
        {
            if (string.IsNullOrEmpty(_cookie))
            {
                EditorUtility.DisplayDialog("提示", "请先在配置中填写蓝湖 Cookie。", "OK");
                return;
            }

            LanhuApiClient.ParseUrlParams(url, out var pid, out var tid, out _);

            if (string.IsNullOrEmpty(pid) && !string.IsNullOrEmpty(tid))
            {
                RunAsync("加载团队项目列表...", async () =>
                {
                    UpdateProgress("蓝湖 UI 浏览器", "获取团队项目列表...", 0.5f);
                    var teams = await _api.GetTeamProjects(tid);
                    EditorApplication.delayCall += () =>
                    {
                        _teamProjects = teams;
                        _showProjectPicker = teams.Count > 0;
                        _designs.Clear();
                        if (!_showProjectPicker)
                            SetStatus("该团队下没有找到项目");
                        Repaint();
                    };
                });
                return;
            }

            EditorPrefs.SetString(PK_LastUrl, url);
            _showProjectPicker = false;
            _teamProjects.Clear();

            RunAsync("加载设计图列表...", async () =>
            {
                UpdateProgress("蓝湖 UI 浏览器", "获取设计图列表...", 0.3f);
                string resolvedName = null;
                var designs = await _api.GetDesigns(url, name => resolvedName = name);

                UpdateProgress("蓝湖 UI 浏览器", "获取分组列表...", 0.7f);
                var sectors = await _api.GetProjectSectors(url);

                EditorApplication.delayCall += () =>
                {
                    _designs = designs;
                    _sectors = sectors;
                    _selectedDesigns.Clear();
                    _detailDesignIndex = -1;
                    _slices.Clear();
                    _sketchData = null;
                    _resourcePlan = null;
                    LanhuResourcePreviewWindow.CloseAll();

                    // 重建分组视图
                    _groups = sectors == null
                        ? null
                        : GroupingService.Build(designs, sectors);
                    _foldStates.Clear();
                    _searchSavedFold = null;
                    if (sectors == null)
                        SetStatus("分组数据加载失败，已降级为扁平列表（其余功能不受影响）");

                    if (!string.IsNullOrEmpty(resolvedName))
                        _projectName = resolvedName;
                    else if (string.IsNullOrEmpty(_projectName))
                        _projectName = pid;

                    AddHistory(url, pid, tid);
                    Repaint();
                };
            });
        }

        void LoadDesignDetail(DesignInfo design)
        {
            Debug.Log($"[LanhuBrowser] LoadDesignDetail: {design.name} (id={design.id})");
            _resourcePlan = null;
            LanhuResourcePreviewWindow.CloseAll();
            RunAsync($"加载 {design.name} 的详情...", async () =>
            {
                List<SliceInfo> slices = new();
                SketchData sketch = null;

                UpdateProgress("蓝湖 UI 浏览器", $"获取图层数据: {design.name}", 0.3f);
                Debug.Log($"[LanhuBrowser] Fetching sketch data for: {design.name} (id={design.id})");
                try { sketch = await _api.GetSketchData(_lastUrl, design.id); }
                catch (Exception e) { Debug.LogError($"[LanhuBrowser] GetSketchData failed for {design.name}: {e.Message}"); }
                Debug.Log($"[LanhuBrowser] Sketch result: {(sketch != null ? $"{sketch.boardWidth}x{sketch.boardHeight}, deviceScale={sketch.deviceScale}, {sketch.layers.Count} root layers" : "null")}");

                float ds = sketch?.deviceScale ?? 1f;
                UpdateProgress("蓝湖 UI 浏览器", $"获取切图列表: {design.name}", 0.6f);
                Debug.Log($"[LanhuBrowser] Fetching slices for: {design.name} (deviceScale={ds})");
                try { slices = await _api.GetSlices(_lastUrl, design.name, ds); }
                catch (Exception e) { Debug.LogError($"[LanhuBrowser] GetSlices failed for {design.name}: {e.Message}"); }
                Debug.Log($"[LanhuBrowser] Slices result: {slices.Count} slices");

                if (slices.Count == 0 && sketch != null)
                {
                    var sketchSlices = new List<SliceInfo>();
                    CollectExportImageLayers(sketch.layers, sketchSlices);
                    if (sketchSlices.Count > 0)
                    {
                        slices = sketchSlices;
                        Debug.Log($"[LanhuBrowser] Fallback: extracted {slices.Count} slices from sketch data (isSlice/isAsset)");
                    }
                }

                UpdateProgress("蓝湖 UI 浏览器", $"完成: {design.name}", 1f);
                EditorApplication.delayCall += () =>
                {
                    _slices = slices;
                    _sketchData = sketch;
                    var msg = sketch != null
                        ? $"{design.name}: {slices.Count} 切图, {CountTextLayers(sketch.layers)} 文本, {CountImageLayers(sketch.layers)} 图片"
                        : $"{design.name}: 获取图层数据失败";
                    Debug.Log($"[LanhuBrowser] Detail loaded: {msg}");
                    SetStatus(msg);
                    Repaint();
                };
            });
        }

        void DownloadSlicesForDesign(DesignInfo design)
        {
            PrepareResourcePreview(ResourceAction.SingleDownload, new List<int> { _detailDesignIndex }, true);
        }

        void BuildSingleDesign(DesignInfo design)
        {
            Debug.Log($"[LanhuBrowser] BuildSingleDesign: {design.name}");

            if (_sketchData == null)
            {
                Debug.LogError($"[LanhuBrowser] BuildSingleDesign: _sketchData is null, please load detail first");
                SetStatus("请先点击设计图加载详情");
                return;
            }

            if (_savePrefab && string.IsNullOrEmpty(_prefabDir))
            {
                EditorUtility.DisplayDialog("提示", "已开启「保存为 Prefab」，请先设置 Prefab 保存路径。", "OK");
                return;
            }

            PrepareResourcePreview(ResourceAction.SingleBuild, new List<int> { _detailDesignIndex }, true);
        }

        void BatchDownloadSlices()
        {
            var indices = _selectedDesigns.OrderBy(i => i).ToList();
            if (indices.Count == 0) return;

            PrepareResourcePreview(ResourceAction.BatchDownload, indices, true);
        }

        void BatchBuild()
        {
            var indices = _selectedDesigns.OrderBy(i => i).ToList();
            if (indices.Count == 0) return;

            if (_savePrefab && string.IsNullOrEmpty(_prefabDir))
            {
                EditorUtility.DisplayDialog("提示", "已开启「保存为 Prefab」，请先设置 Prefab 保存路径。", "OK");
                return;
            }

            PrepareResourcePreview(ResourceAction.BatchBuild, indices, true);
        }

        void PrepareResourcePreview(ResourceAction action, List<int> indices, bool autoRunWhenNoConflict)
        {
            indices = indices?.Where(i => i >= 0 && i < _designs.Count).Distinct().OrderBy(i => i).ToList();
            if (indices == null || indices.Count == 0)
            {
                SetStatus("没有选中的设计图");
                return;
            }

            RunAsync("分析选中设计图资源...", async () =>
            {
                var plan = await BuildResourcePlan(action, indices);
                EditorApplication.delayCall += () =>
                {
                    _resourcePlan = plan;

                    if (plan.CandidateCount == 0)
                    {
                        SetStatus("没有发现可下载的图片资源");
                    }
                    else if (autoRunWhenNoConflict && !plan.HasConflicts && action != ResourceAction.PreviewOnly)
                    {
                        SetStatus($"资源检查完成，无冲突，准备执行 {plan.DownloadCount} 个下载项");
                        EditorApplication.delayCall += () => ExecuteResourcePlan(plan);
                    }
                    else
                    {
                        var conflictText = plan.HasConflicts ? $"，发现 {plan.ConflictCount} 个覆盖冲突" : "";
                        SetStatus($"资源预览已生成: {plan.CandidateCount} 个候选 / {plan.groups.Count} 个目标文件{conflictText}");
                        LanhuResourcePreviewWindow.Open(plan, _api, ExecuteResourcePlan);
                    }
                    Repaint();
                };
            });
        }

        async Task<ResourcePlan> BuildResourcePlan(ResourceAction action, List<int> indices)
        {
            var plan = new ResourcePlan { action = action };
            int total = indices.Count;

            for (int i = 0; i < total; i++)
            {
                var design = _designs[indices[i]];
                float progressBase = total > 0 ? (float)i / total : 1f;

                UpdateProgress("分析资源", $"[{i + 1}/{total}] 获取图层数据: {design.name}", progressBase);

                SketchData sketch = null;
                bool canUseDetailCache = indices[i] == _detailDesignIndex && _sketchData != null;
                if (canUseDetailCache)
                {
                    sketch = _sketchData;
                }
                else
                {
                    try { sketch = await _api.GetSketchData(_lastUrl, design.id); }
                    catch (Exception e) { Debug.LogError($"[LanhuBrowser] Resource plan GetSketchData failed: {design.name}: {e.Message}"); }
                }

                float ds = sketch?.deviceScale ?? 1f;
                UpdateProgress("分析资源", $"[{i + 1}/{total}] 获取切图列表: {design.name}", progressBase + 0.4f / total);

                List<SliceInfo> slices = null;
                if (canUseDetailCache && _slices.Count > 0)
                {
                    slices = _slices.ToList();
                }
                else
                {
                    try { slices = await _api.GetSlices(_lastUrl, design.name, ds); }
                    catch (Exception e)
                    {
                        Debug.LogError($"[LanhuBrowser] Resource plan GetSlices failed: {design.name}: {e.Message}");
                        slices = new List<SliceInfo>();
                    }
                }

                if ((slices == null || slices.Count == 0) && sketch != null)
                {
                    slices = new List<SliceInfo>();
                    CollectExportImageLayers(sketch.layers, slices);
                    if (slices.Count > 0)
                        Debug.Log($"[LanhuBrowser] Resource plan fallback: {slices.Count} slices from sketch data for {design.name}");
                }

                var bundle = new DesignResourceBundle { design = design, sketch = sketch };
                AddSliceCandidates(bundle, slices ?? new List<SliceInfo>());
                if (sketch != null)
                    AddFillImageCandidates(bundle, sketch);
                plan.designs.Add(bundle);
            }

            BuildResourceGroups(plan);
            return plan;
        }

        void AddSliceCandidates(DesignResourceBundle bundle, List<SliceInfo> slices)
        {
            foreach (var s in slices)
            {
                if (string.IsNullOrEmpty(s.downloadUrl)) continue;
                bundle.candidates.Add(CreateResourceCandidate(
                    bundle.design,
                    s.name,
                    s.id,
                    s.layerPath,
                    s.downloadUrl,
                    s.format,
                    s.width,
                    s.height,
                    "导出切图",
                    false));
            }
        }

        void AddFillImageCandidates(DesignResourceBundle bundle, SketchData sketch)
        {
            var layers = new List<SketchLayer>();
            CollectFillImageLayers(sketch.layers, layers);
            if (layers.Count == 0) return;

            var existingKeys = new HashSet<string>(bundle.candidates.Select(c => c.mapKey));
            foreach (var layer in layers)
            {
                if (string.IsNullOrEmpty(layer.fillImageUrl)) continue;
                if (existingKeys.Contains(layer.name)) continue;

                bundle.candidates.Add(CreateResourceCandidate(
                    bundle.design,
                    layer.name,
                    layer.id,
                    layer.absolutePath,
                    layer.fillImageUrl,
                    "png",
                    layer.width,
                    layer.height,
                    "图片填充",
                    true));
                existingKeys.Add(layer.name);
            }
        }

        ResourceCandidate CreateResourceCandidate(
            DesignInfo design,
            string mapKey,
            string layerId,
            string layerPath,
            string sourceUrl,
            string format,
            float width,
            float height,
            string kind,
            bool isFillImage)
        {
            bool isCom = IsCommonAsset(mapKey);
            var dir = isCom ? GetCommonImageDir(false) : GetDesignImageDir(design.name, false);
            var safeName = SanitizeFileName(StripResourceTagsForFileName(mapKey));
            var ext = string.IsNullOrEmpty(format) ? "png" : format;
            var designNameForFile = StripDesignVariantSuffix(design.name);
            var fileName = isCom
                ? safeName + "." + ext
                : _appendDesignName
                    ? safeName + "_" + SanitizeFileName(designNameForFile) + "." + ext
                    : safeName + "." + ext;
            var localPath = Path.Combine(dir, fileName);

            return new ResourceCandidate
            {
                designName = design.name,
                imageId = design.id,
                layerId = layerId ?? "",
                mapKey = mapKey ?? "",
                layerPath = layerPath ?? "",
                sourceUrl = sourceUrl ?? "",
                localPath = localPath,
                assetPath = localPath.Replace("\\", "/"),
                kind = kind,
                format = ext,
                isCommon = isCom,
                isFillImage = isFillImage,
                targetWidth = Mathf.Max(1, Mathf.RoundToInt(width)),
                targetHeight = Mathf.Max(1, Mathf.RoundToInt(height)),
            };
        }

        static void BuildResourceGroups(ResourcePlan plan)
        {
            plan.groups = plan.designs
                .SelectMany(d => d.candidates)
                .GroupBy(c => c.assetPath)
                .Select(g =>
                {
                    var group = new ResourceConflictGroup
                    {
                        assetPath = g.Key,
                        localPath = g.First().localPath,
                        candidates = g.ToList(),
                    };
                    group.selectedIndex = group.candidates.Count - 1; // 保持旧流程后写覆盖的默认结果
                    foreach (var c in group.candidates)
                        c.group = group;
                    return group;
                })
                .OrderByDescending(g => g.IsConflict)
                .ThenBy(g => g.assetPath, StringComparer.Ordinal)
                .ToList();
        }

        internal void ExecuteResourcePlan(ResourcePlan plan)
        {
            if (plan == null) return;
            if (plan.DownloadCount == 0)
            {
                SetStatus("没有可执行的资源下载项");
                return;
            }

            RunAsync("执行资源下载...", async () =>
            {
                var stats = await DownloadResourcePlan(plan);
                EditorApplication.delayCall += () =>
                {
                    AssetDatabase.Refresh();
                    bool shouldBuild = plan.action == ResourceAction.SingleBuild || plan.action == ResourceAction.BatchBuild;
                    if (shouldBuild)
                        BuildFromResourcePlan(plan, stats);
                    else
                    {
                        var msg = $"下载完成: {stats.downloaded} 下载, {stats.reused} 复用, {stats.failed} 失败";
                        Debug.Log($"[LanhuBrowser] {msg}");
                        SetStatus(msg);
                    }

                    _resourcePlan = null;
                    LanhuResourcePreviewWindow.CloseAll();
                    Repaint();
                };
            });
        }

        async Task<DownloadStats> DownloadResourcePlan(ResourcePlan plan)
        {
            var stats = new DownloadStats();
            int total = plan.groups.Count;

            for (int i = 0; i < total; i++)
            {
                var group = plan.groups[i];
                var c = group.SelectedCandidate;
                if (c == null) continue;

                UpdateProgress("下载资源", $"{c.designName}: {c.mapKey} ({i + 1}/{total})", total > 0 ? (float)(i + 1) / total : 1f);

                try
                {
                    bool shouldDownload = _forceDownloadAll || c.isCommon || !File.Exists(c.localPath);
                    if (!shouldDownload)
                    {
                        stats.reused++;
                        continue;
                    }

                    bool ok = c.isFillImage
                        ? await _api.DownloadImageResized(c.sourceUrl, c.localPath, c.targetWidth, c.targetHeight)
                        : await _api.DownloadImage(c.sourceUrl, c.localPath);

                    if (ok) stats.downloaded++;
                    else stats.failed++;
                }
                catch (Exception e)
                {
                    stats.failed++;
                    Debug.LogError($"[LanhuBrowser] Download resource failed: {c.mapKey} ({c.designName}): {e.Message}");
                }
            }

            return stats;
        }

        void BuildFromResourcePlan(ResourcePlan plan, DownloadStats stats)
        {
            int buildSuccess = 0, buildFail = 0, dataFail = 0;
            try
            {
                for (int i = 0; i < plan.designs.Count; i++)
                {
                    var bundle = plan.designs[i];
                    if (bundle.sketch == null)
                    {
                        dataFail++;
                        continue;
                    }

                    EditorUtility.DisplayProgressBar("生成 UI 预设",
                        $"[{i + 1}/{plan.designs.Count}] 构建节点: {bundle.design.name}",
                        plan.designs.Count > 0 ? (float)(i + 1) / plan.designs.Count : 1f);

                    try
                    {
                        var sliceMap = bundle.BuildSliceMap();
                        var go = LanhuUIPrefabBuilder.Build(bundle.sketch, bundle.design.name,
                            BuildOptionsFromUI(sliceMap, bundle.design.id));
                        if (go != null) buildSuccess++;
                        else buildFail++;
                    }
                    catch (Exception e)
                    {
                        buildFail++;
                        Debug.LogError($"[LanhuBrowser] Build exception for '{bundle.design.name}': {e}");
                    }
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }

            var msg = $"生成完成: {buildSuccess} 成功, {buildFail} 构建失败, {dataFail} 数据失败；资源 {stats.downloaded} 下载, {stats.reused} 复用, {stats.failed} 失败";
            Debug.Log($"[LanhuBrowser] {msg}");
            SetStatus(msg);
        }

        class DownloadStats
        {
            public int downloaded;
            public int reused;
            public int failed;
        }

        async Task<Dictionary<string, string>> DownloadAndMapSlices(string designName, SketchData sketch = null)
        {
            var sd = sketch ?? _sketchData;
            float ds = sd?.deviceScale ?? 1f;
            List<SliceInfo> slices;
            try { slices = await _api.GetSlices(_lastUrl, designName, ds); }
            catch (Exception e)
            {
                Debug.LogError($"[LanhuBrowser] DownloadAndMapSlices GetSlices failed: {designName}: {e.Message}");
                slices = new List<SliceInfo>();
            }

            if (slices.Count == 0 && sd != null)
            {
                CollectExportImageLayers(sd.layers, slices);
                if (slices.Count > 0)
                    Debug.Log($"[LanhuBrowser] DownloadAndMapSlices fallback: {slices.Count} slices from sketch data");
            }

            var map = new Dictionary<string, string>();
            int total = slices.Count;
            int successCount = 0, failCount = 0;

            var designNameForFile = StripDesignVariantSuffix(designName);
            for (int i = 0; i < total; i++)
            {
                var s = slices[i];
                bool isCom = IsCommonAsset(s.name);
                var dir = isCom ? GetCommonImageDir() : GetDesignImageDir(designName);
                var safeName = SanitizeFileName(StripResourceTagsForFileName(s.name));
                var fileName = isCom
                    ? safeName + "." + (s.format ?? "png")
                    : _appendDesignName
                        ? safeName + "_" + SanitizeFileName(designNameForFile) + "." + (s.format ?? "png")
                        : safeName + "." + (s.format ?? "png");
                var localPath = Path.Combine(dir, fileName);
                var assetPath = localPath.Replace("\\", "/");

                UpdateProgress("下载切图", $"{designName}: {s.name} ({i + 1}/{total})", total > 0 ? (float)(i + 1) / total : 1f);

                try
                {
                    if (_forceDownloadAll || isCom || !File.Exists(localPath))
                        await _api.DownloadImage(s.downloadUrl, localPath);

                    map[s.name] = assetPath;
                    successCount++;
                }
                catch (Exception e)
                {
                    failCount++;
                    Debug.LogError($"[LanhuBrowser] Download slice failed: {s.name} ({designName}): {e.Message}");
                }
            }

            Debug.Log($"[LanhuBrowser] DownloadAndMapSlices done: {designName} — {successCount} ok, {failCount} failed, {total} total");
            return map;
        }

        /// <summary>
        /// 遍历 SketchData 所有图层，下载 fillImageUrl 对应的图片并加入 slicePathMap。
        /// 处理 shapeLayer（如"矩形"）通过 fills 引用底图的情况。
        /// </summary>
        async Task DownloadFillImages(SketchData sketch, string designName, Dictionary<string, string> sliceMap)
        {
            var layers = new List<SketchLayer>();
            CollectFillImageLayers(sketch.layers, layers);

            if (layers.Count == 0) return;

            Debug.Log($"[LanhuBrowser] DownloadFillImages: {designName} — {layers.Count} layers");
            int success = 0, fail = 0;

            var designNameForFile = StripDesignVariantSuffix(designName);
            for (int i = 0; i < layers.Count; i++)
            {
                var layer = layers[i];
                if (sliceMap.ContainsKey(layer.name)) continue;

                bool isCom = IsCommonAsset(layer.name);
                var dir = isCom ? GetCommonImageDir() : GetDesignImageDir(designName);
                var safeName = SanitizeFileName(StripResourceTagsForFileName(layer.name));
                var fileName = isCom
                    ? safeName + ".png"
                    : _appendDesignName
                        ? safeName + "_" + SanitizeFileName(designNameForFile) + ".png"
                        : safeName + ".png";
                var localPath = Path.Combine(dir, fileName);
                var assetPath = localPath.Replace("\\", "/");

                int targetW = Mathf.RoundToInt(layer.width);
                int targetH = Mathf.RoundToInt(layer.height);

                UpdateProgress("下载图片填充", $"{designName}: {layer.name} ({targetW}x{targetH}) ({i + 1}/{layers.Count})",
                    (float)(i + 1) / layers.Count);

                try
                {
                    if (_forceDownloadAll || isCom || !File.Exists(localPath))
                        await _api.DownloadImageResized(layer.fillImageUrl, localPath, targetW, targetH);

                    sliceMap[layer.name] = assetPath;
                    success++;
                }
                catch (Exception e)
                {
                    fail++;
                    Debug.LogError($"[LanhuBrowser] Download fillImage failed: {layer.name} ({designName}): {e.Message}");
                }
            }

            Debug.Log($"[LanhuBrowser] DownloadFillImages done: {designName} — {success} ok, {fail} failed");
        }

        static void CollectFillImageLayers(List<SketchLayer> layers, List<SketchLayer> result)
        {
            foreach (var l in layers)
            {
                if (l.visible && !string.IsNullOrEmpty(l.fillImageUrl))
                    result.Add(l);
                CollectFillImageLayers(l.children, result);
            }
        }

        /// <summary>
        /// 从 Sketch 图层中提取 hasExportImage 的图层，转换为 SliceInfo。
        /// 用于 PSD (board) 格式中 MCP 切图接口返回空时的 fallback。
        /// </summary>
        static void CollectExportImageLayers(List<SketchLayer> layers, List<SliceInfo> result)
        {
            foreach (var l in layers)
            {
                if (l.visible && l.hasExportImage && !string.IsNullOrEmpty(l.imageUrl))
                {
                    int tw = Mathf.RoundToInt(l.width);
                    int th = Mathf.RoundToInt(l.height);
                    var url = l.imageUrl;
                    if (tw > 0 && th > 0)
                    {
                        var sep = url.Contains("?") ? "&" : "?";
                        url = $"{url}{sep}x-oss-process=image/resize,w_{tw},h_{th}/format,png";
                    }

                    result.Add(new SliceInfo
                    {
                        id = l.id,
                        name = l.name,
                        downloadUrl = url,
                        width = l.width,
                        height = l.height,
                        posX = l.left,
                        posY = l.top,
                        format = "png"
                    });
                }
                CollectExportImageLayers(l.children, result);
            }
        }

        #endregion

        #region History

        void AddHistory(string url, string projectId, string teamId)
        {
            _history.RemoveAll(h => h.projectId == projectId);
            _history.Insert(0, new ProjectHistoryEntry
            {
                projectName = !string.IsNullOrEmpty(_projectName) ? _projectName : projectId,
                url = url,
                projectId = projectId,
                teamId = teamId,
                timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
            });
            if (_history.Count > 10) _history.RemoveRange(10, _history.Count - 10);
            SaveHistory();
        }

        void LoadHistory()
        {
            var json = EditorPrefs.GetString(PK_History, "[]");
            try { _history = JsonConvert.DeserializeObject<List<ProjectHistoryEntry>>(json) ?? new(); }
            catch { _history = new(); }
        }

        void SaveHistory()
        {
            EditorPrefs.SetString(PK_History, JsonConvert.SerializeObject(_history));
        }

        #endregion

        #region Helpers

        string GetDesignImageDir(string designName, bool ensureExists = true)
        {
            var safe = SanitizeFileName(StripDesignVariantSuffix(designName));
            string dir;
            if (_includeProjectInPath)
            {
                var projSafe = SanitizeFileName(_projectName);
                dir = $"{_outputRoot}/{projSafe}/{safe}/UI";
            }
            else
            {
                dir = $"{_outputRoot}/{safe}/UI";
            }
            if (ensureExists && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            return dir;
        }

        string GetCommonImageDir(bool ensureExists = true)
        {
            string dir;
            if (_includeProjectInPath)
            {
                var projSafe = SanitizeFileName(_projectName);
                dir = $"{_outputRoot}/{projSafe}/Common/UI";
            }
            else
            {
                dir = $"{_outputRoot}/Common/UI";
            }
            if (ensureExists && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            return dir;
        }

        static bool IsCommonAsset(string name)
            => !string.IsNullOrEmpty(name)
               && ComTagRegex.IsMatch(name);

        static readonly System.Text.RegularExpressions.Regex DesignVariantSuffixRegex
            = new System.Text.RegularExpressions.Regex(@"_\d+$", System.Text.RegularExpressions.RegexOptions.Compiled);

        static readonly System.Text.RegularExpressions.Regex NineSliceSrcTagRegex
            = new System.Text.RegularExpressions.Regex(@"_9s_src",
                System.Text.RegularExpressions.RegexOptions.Compiled
                | System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        /// <summary>
        /// 去掉资源名里的 _9s_src 标签子串（不区分大小写，可出现在名字任意位置）。
        /// 用途：九宫格切图节点在蓝湖里以 xxx_9s_src 命名以标记切图源，但保存到本地不希望带这个后缀。
        /// 例：按钮_9s_src → 按钮；按钮_com_9s_src → 按钮_com；按钮_9s_src_com → 按钮_com。
        /// 注意：sliceMap 的 key 仍保留**原始**节点名（builder 端按原名查表），仅文件名/路径用 stripped。
        /// </summary>
        static string Strip9SliceSrcTag(string name)
        {
            if (string.IsNullOrEmpty(name)) return name;
            return NineSliceSrcTagRegex.Replace(name, "");
        }

        // _com 必须是独立标签段：前置含 "_"，后面紧跟 "_" 或字符串结尾。
        // 这样 _common 之类的字符串不会被误伤。
        static readonly System.Text.RegularExpressions.Regex ComTagRegex
            = new System.Text.RegularExpressions.Regex(@"_com(?=_|$)",
                System.Text.RegularExpressions.RegexOptions.Compiled
                | System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        /// <summary>
        /// 去掉资源名里的 _com 公共标签子串（不区分大小写，独立标签段，多次出现都去掉）。
        /// 例：按钮_com → 按钮；按钮_com_9s_src → 按钮_9s_src；按钮_9s_src_com → 按钮_9s_src；
        /// 保留：按钮_common → 按钮_common（因 _com 后是 m 而不是 _ 或结尾）。
        /// </summary>
        static string StripComTag(string name)
        {
            if (string.IsNullOrEmpty(name)) return name;
            return ComTagRegex.Replace(name, "");
        }

        /// <summary>
        /// 资源落地文件名/目录用的名字规范化：去掉 _9s_src 与 _com 标签段。
        /// 仅作用于落地文件名，sliceMap 的 key 仍保留原始节点名。
        /// </summary>
        static string StripResourceTagsForFileName(string name)
        {
            return StripComTag(Strip9SliceSrcTag(name));
        }

        /// <summary>
        /// 去掉设计图名末尾的 _数字 变体后缀（仅一段）。
        /// 用途：美术常会把同一界面拆成 首页_1 / 首页_2 / 首页_3 等多份设计稿，
        /// 但其切图（普通资源）应共用同一目录，避免重复下载。
        /// 例：首页_1 → 首页；skill_3_5 → skill_3；首页 → 首页（不变）。
        /// 仅作用于普通资源的目录与文件名，不影响 Prefab 命名（Prefab 仍保留 _N 以区分多份设计稿）。
        /// </summary>
        static string StripDesignVariantSuffix(string designName)
        {
            if (string.IsNullOrEmpty(designName)) return designName;
            return DesignVariantSuffixRegex.Replace(designName, "");
        }

        static string SanitizeFileName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "unnamed";
            foreach (var c in Path.GetInvalidFileNameChars())
                name = name.Replace(c, '_');
            return name;
        }

        static string ToAssetsPath(string absolutePath)
        {
            var dataPath = Application.dataPath;
            if (absolutePath.StartsWith(dataPath))
                return "Assets" + absolutePath.Substring(dataPath.Length);
            return absolutePath;
        }

        void SetStatus(string msg) => _statusMsg = msg;

        static int ExtractPort(string url)
        {
            try { return new Uri(url).Port; }
            catch { return 8000; }
        }

        static string ReplacePort(string url, int newPort)
        {
            try
            {
                var builder = new UriBuilder(url) { Port = newPort };
                return builder.Uri.ToString().TrimEnd('/');
            }
            catch { return url; }
        }

        static void UpdateCursorMcpJson(int newPort)
        {
            var mcpJsonPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".cursor", "mcp.json");

            if (!File.Exists(mcpJsonPath))
            {
                Debug.LogError($"[LanhuBrowser] Cursor MCP 配置文件不存在: {mcpJsonPath}，请手动修改端口");
                return;
            }

            try
            {
                var text = File.ReadAllText(mcpJsonPath);
                var root = Newtonsoft.Json.Linq.JObject.Parse(text);
                var lanhuUrl = (string)root.SelectToken("mcpServers.lanhu.url");
                if (string.IsNullOrEmpty(lanhuUrl))
                {
                    Debug.LogError("[LanhuBrowser] mcp.json 中未找到 mcpServers.lanhu.url 条目，请手动修改端口");
                    return;
                }

                var newUrl = ReplacePort(lanhuUrl, newPort);
                root["mcpServers"]["lanhu"]["url"] = newUrl;
                File.WriteAllText(mcpJsonPath, root.ToString(Newtonsoft.Json.Formatting.Indented));
                Debug.Log($"[LanhuBrowser] 已更新 Cursor mcp.json: lanhu.url → {newUrl}");
            }
            catch (Exception e)
            {
                Debug.LogError($"[LanhuBrowser] 更新 Cursor mcp.json 失败: {e.Message}");
            }
        }

        /// <summary>在后台线程中更新编辑器进度条（线程安全）</summary>
        void UpdateProgress(string title, string info, float progress)
        {
            EditorApplication.delayCall += () =>
            {
                EditorUtility.DisplayProgressBar(title, info, progress);
                _statusMsg = info;
                Repaint();
            };
        }

        void RunAsync(string statusMsg, Func<Task> action)
        {
            _isBusy = true;
            _statusMsg = statusMsg;
            EditorUtility.DisplayProgressBar("蓝湖 UI 浏览器", statusMsg, 0f);
            Repaint();

            Task.Run(async () =>
            {
                try
                {
                    await action();
                }
                catch (Exception e)
                {
                    Debug.LogError($"[LanhuBrowser] {e}");
                    EditorApplication.delayCall += () =>
                    {
                        _statusMsg = $"错误: {e.Message}";
                        Repaint();
                    };
                }
                finally
                {
                    EditorApplication.delayCall += () =>
                    {
                        EditorUtility.ClearProgressBar();
                        _isBusy = false;
                        Repaint();
                    };
                }
            });
        }

        static int CountTextLayers(List<SketchLayer> layers)
        {
            int count = 0;
            foreach (var l in layers)
            {
                if (l.visible && l.type == "textLayer") count++;
                count += CountTextLayers(l.children);
            }
            return count;
        }

        static int CountImageLayers(List<SketchLayer> layers)
        {
            int count = 0;
            foreach (var l in layers)
            {
                if (l.visible && l.hasExportImage) count++;
                count += CountImageLayers(l.children);
            }
            return count;
        }

        #endregion
    }
}
#endif
