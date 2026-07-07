// 该文件由Cursor 自动生成
#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace LanHuTransform.Editor
{
    /// <summary>
    /// 独立资源预览窗口。预览图只下载到内存，不写入最终 Assets 目录。
    /// </summary>
    internal class LanhuResourcePreviewWindow : EditorWindow
    {
        const int PreviewSize = 96;
        const int PreviewMaxPixel = 256;

        LanhuBrowserWindow.ResourcePlan _plan;
        LanhuApiClient _api;
        Action<LanhuBrowserWindow.ResourcePlan> _onExecute;

        Vector2 _scroll;
        bool _filterConflicts = true;
        bool _filterCommonOnly;
        bool _filterExistingOnly;

        readonly Dictionary<string, PreviewState> _previewCache = new();

        class PreviewState
        {
            public bool loading;
            public Texture2D texture;
            public string error;
        }

        public static void Open(
            LanhuBrowserWindow.ResourcePlan plan,
            LanhuApiClient api,
            Action<LanhuBrowserWindow.ResourcePlan> onExecute)
        {
            var win = GetWindow<LanhuResourcePreviewWindow>("蓝湖资源预览");
            win.minSize = new Vector2(860, 520);
            win.SetPlan(plan, api, onExecute);
            win.Show();
            win.Focus();
        }

        public static void CloseAll()
        {
            foreach (var win in Resources.FindObjectsOfTypeAll<LanhuResourcePreviewWindow>())
                win.Close();
        }

        void SetPlan(
            LanhuBrowserWindow.ResourcePlan plan,
            LanhuApiClient api,
            Action<LanhuBrowserWindow.ResourcePlan> onExecute)
        {
            ClearPreviewCache();
            _plan = plan;
            _api = api;
            _onExecute = onExecute;
            _filterConflicts = plan != null && plan.HasConflicts;
            _filterCommonOnly = false;
            _filterExistingOnly = false;
            Repaint();
        }

        void OnDisable()
        {
            ClearPreviewCache();
        }

        void OnGUI()
        {
            if (_plan == null)
            {
                EditorGUILayout.HelpBox("暂无资源预览数据。请从蓝湖 UI 浏览器点击「预览资源」。", MessageType.Info);
                return;
            }

            DrawHeader();
            DrawFilters();

            EditorGUILayout.Space(4);
            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            foreach (var group in _plan.groups)
            {
                if (_filterConflicts && !group.IsConflict) continue;
                if (_filterCommonOnly && !group.candidates.Exists(c => c.isCommon)) continue;
                if (_filterExistingOnly && !group.HasExistingFile) continue;

                DrawGroup(group);
            }
            EditorGUILayout.EndScrollView();
        }

        void DrawHeader()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                GUILayout.Label(
                    $"资源预览: {_plan.CandidateCount} 个候选 / {_plan.groups.Count} 个目标文件 / {_plan.ConflictCount} 个冲突",
                    EditorStyles.boldLabel);
                GUILayout.FlexibleSpace();

                if (_plan.action != LanhuBrowserWindow.ResourceAction.PreviewOnly)
                {
                    var label = _plan.action == LanhuBrowserWindow.ResourceAction.SingleBuild
                                || _plan.action == LanhuBrowserWindow.ResourceAction.BatchBuild
                        ? "按当前选择生成"
                        : "按当前选择下载";
                    EditorGUI.BeginDisabledGroup(_plan.DownloadCount == 0);
                    if (GUILayout.Button(label, EditorStyles.toolbarButton, GUILayout.Width(130)))
                    {
                        _onExecute?.Invoke(_plan);
                        Close();
                    }
                    EditorGUI.EndDisabledGroup();
                }

                if (GUILayout.Button("关闭", EditorStyles.toolbarButton, GUILayout.Width(60)))
                    Close();
            }

            if (_plan.HasConflicts)
            {
                EditorGUILayout.HelpBox(
                    "检测到多个资源会写入同一路径。请在每个冲突组中选择最终下载到该路径的源图；预览图片不会写入 Assets。",
                    MessageType.Warning);
            }
            else
            {
                EditorGUILayout.HelpBox("当前资源无路径冲突。预览图片仅保存在内存中，不会提前覆盖本地资源。", MessageType.Info);
            }
        }

        void DrawFilters()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                _filterConflicts = EditorGUILayout.ToggleLeft("只看冲突", _filterConflicts, GUILayout.Width(90));
                _filterCommonOnly = EditorGUILayout.ToggleLeft("只看 _com", _filterCommonOnly, GUILayout.Width(90));
                _filterExistingOnly = EditorGUILayout.ToggleLeft("只看已有文件", _filterExistingOnly, GUILayout.Width(110));
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("清除筛选", GUILayout.Width(90)))
                {
                    _filterConflicts = false;
                    _filterCommonOnly = false;
                    _filterExistingOnly = false;
                }
            }
        }

        void DrawGroup(LanhuBrowserWindow.ResourceConflictGroup group)
        {
            EditorGUILayout.BeginVertical("box");

            var header = group.IsConflict ? "冲突" : "资源";
            var existing = group.HasExistingFile ? "，已有本地文件" : "";
            EditorGUILayout.LabelField(
                $"{header}: {group.assetPath} ({group.candidates.Count} 个候选{existing})",
                EditorStyles.boldLabel);

            using (new EditorGUILayout.HorizontalScope())
            {
                DrawLocalPreview(group.assetPath);
                EditorGUILayout.BeginVertical();

                for (int i = 0; i < group.candidates.Count; i++)
                    DrawCandidate(group, i);

                EditorGUILayout.EndVertical();
            }

            EditorGUILayout.EndVertical();
            EditorGUILayout.Space(4);
        }

        void DrawCandidate(LanhuBrowserWindow.ResourceConflictGroup group, int index)
        {
            var candidate = group.candidates[index];
            var selected = group.SelectedCandidate == candidate;

            using (new EditorGUILayout.HorizontalScope("box"))
            {
                DrawRemotePreview(candidate);

                EditorGUILayout.BeginVertical();
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (group.IsConflict)
                    {
                        var choose = GUILayout.Toggle(selected, GUIContent.none, GUILayout.Width(20));
                        if (choose && group.selectedIndex != index)
                            group.selectedIndex = index;
                    }
                    else
                    {
                        GUILayout.Label("✓", GUILayout.Width(20));
                    }

                    var selectedMark = selected ? " [使用]" : "";
                    var commonMark = candidate.isCommon ? " [_com]" : "";
                    var fillMark = candidate.isFillImage ? " [fill]" : "";
                    EditorGUILayout.LabelField(
                        $"{candidate.designName} / {candidate.mapKey}{commonMark}{fillMark}{selectedMark}",
                        EditorStyles.boldLabel);
                }

                EditorGUILayout.LabelField($"图层: {FirstNotEmpty(candidate.layerPath, candidate.layerId, "(无路径)")}", EditorStyles.miniLabel);
                EditorGUILayout.LabelField($"尺寸: {candidate.targetWidth}x{candidate.targetHeight}  来源: {candidate.kind}", EditorStyles.miniLabel);
                EditorGUILayout.LabelField($"目标: {candidate.assetPath}", EditorStyles.miniLabel);
                EditorGUILayout.EndVertical();
            }
        }

        void DrawLocalPreview(string assetPath)
        {
            EditorGUILayout.BeginVertical("box", GUILayout.Width(PreviewSize + 12));
            GUILayout.Label("本地", EditorStyles.centeredGreyMiniLabel, GUILayout.Width(PreviewSize));
            Texture preview = null;
            if (!string.IsNullOrEmpty(assetPath))
            {
                var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
                if (tex != null)
                    preview = AssetPreview.GetAssetPreview(tex) ?? tex;
            }
            GUILayout.Box(preview, GUILayout.Width(PreviewSize), GUILayout.Height(PreviewSize));
            EditorGUILayout.EndVertical();
        }

        void DrawRemotePreview(LanhuBrowserWindow.ResourceCandidate candidate)
        {
            var key = PreviewKey(candidate);
            if (!_previewCache.TryGetValue(key, out var state))
            {
                state = new PreviewState();
                _previewCache[key] = state;
                RequestPreview(candidate, key, state);
            }

            EditorGUILayout.BeginVertical(GUILayout.Width(PreviewSize + 12));
            GUILayout.Label("蓝湖", EditorStyles.centeredGreyMiniLabel, GUILayout.Width(PreviewSize));
            GUILayout.Box(state.texture, GUILayout.Width(PreviewSize), GUILayout.Height(PreviewSize));

            if (state.loading)
                GUILayout.Label("加载中...", EditorStyles.centeredGreyMiniLabel, GUILayout.Width(PreviewSize));
            else if (!string.IsNullOrEmpty(state.error))
            {
                GUILayout.Label("预览失败", EditorStyles.centeredGreyMiniLabel, GUILayout.Width(PreviewSize));
                if (GUILayout.Button("重试", GUILayout.Width(PreviewSize)))
                {
                    state.error = null;
                    RequestPreview(candidate, key, state);
                }
            }

            EditorGUILayout.EndVertical();
        }

        async void RequestPreview(
            LanhuBrowserWindow.ResourceCandidate candidate,
            string key,
            PreviewState state)
        {
            if (_api == null || string.IsNullOrEmpty(candidate.sourceUrl) || state.loading)
                return;

            state.loading = true;
            Repaint();

            var bytes = await _api.DownloadImagePreviewBytes(
                candidate.sourceUrl,
                candidate.targetWidth,
                candidate.targetHeight,
                PreviewMaxPixel);

            EditorApplication.delayCall += () =>
            {
                if (this == null || !_previewCache.TryGetValue(key, out var current))
                    return;

                current.loading = false;
                if (bytes == null || bytes.Length == 0)
                {
                    current.error = "下载失败";
                    Repaint();
                    return;
                }

                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!tex.LoadImage(bytes))
                {
                    DestroyImmediate(tex);
                    current.error = "解码失败";
                    Repaint();
                    return;
                }

                tex.name = "LanhuPreview_" + candidate.mapKey;
                if (current.texture != null)
                    DestroyImmediate(current.texture);
                current.texture = tex;
                current.error = null;
                Repaint();
            };
        }

        void ClearPreviewCache()
        {
            foreach (var state in _previewCache.Values)
            {
                if (state.texture != null)
                    DestroyImmediate(state.texture);
            }
            _previewCache.Clear();
        }

        static string PreviewKey(LanhuBrowserWindow.ResourceCandidate c)
            => $"{c.sourceUrl}|{c.targetWidth}|{c.targetHeight}";

        static string FirstNotEmpty(params string[] values)
        {
            foreach (var v in values)
                if (!string.IsNullOrEmpty(v))
                    return v;
            return "";
        }
    }
}
#endif
