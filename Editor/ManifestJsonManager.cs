using System;
using System.Collections.Generic;
using System.IO;
using MiniJson;
using Newtonsoft.Json;
using UnityEditor;
using UnityEditor.PackageManager.Requests;
using UnityEditor.PackageManager;
using UnityEngine;

public class ManifestJsonManager : EditorWindow
{
    private string manifestPath = "Packages/manifest.json";
    static AddRequest Request;
    private int count = 0;

    [MenuItem("Tools/添加评价注册表及依赖包")]
    public static void ShowWindow()
    {
        GetWindow<ManifestJsonManager>("Manifest JSON Manager");
    }

    private void OnGUI()
    {
        GUILayout.Label("Manage Scoped Registries in manifest.json", EditorStyles.boldLabel);

        if (GUILayout.Button("添加注册表"))
        {
            UpdateScopedRegistries();
        }

        if (GUILayout.Button("添加Package包"))
        {
            AddPackage();
        }
        
        if (GUILayout.Button("移除宏"))
        {
            RemoveDefineSymbol();
        }
    }

    private void UpdateScopedRegistries()
    {
        try
        {
            // 读取 manifest.json 文件
            string manifestJson = File.ReadAllText(manifestPath);

            var data = MiniJson.Json.Deserialize(manifestJson) as Dictionary<string, object>;
            if (data == null) return;
            if (data.ContainsKey("scopedRegistries") == false)
            {
                data.Add("scopedRegistries", new List<Dictionary<string, object>>());
            }

            var scopedRegistries = data["scopedRegistries"] as List<object>;
            var hasKey = false;
            for (var i = 0; i < scopedRegistries.Count; i++)
            {
                var scoped = scopedRegistries[i] as Dictionary<string, object>;
                if (scoped == null || !scoped.ContainsKey("name")) continue;
                if (DictTool.GetString(scoped, "name", "") == "package.openupm.com.google.review")
                {
                    hasKey = true;
                    break;
                }
            }

            if (!hasKey)
            {
                var dict = new Dictionary<string, object>();
                dict.Add("name", "package.openupm.com.google.review");
                dict.Add("url", "https://package.openupm.com");
                var contentList = new List<string>();
                contentList.Add("com.google.external-dependency-manager");
                contentList.Add("com.google.play.common");
                contentList.Add("com.google.play.core");
                contentList.Add("com.google.play.review");
                dict.Add("scopes", contentList);
                scopedRegistries.Add(dict);
            }

            // 写回 JSON 文件
            string updatedJson = JsonConvert.SerializeObject(data, Formatting.Indented);
            File.WriteAllText(manifestPath, updatedJson);

            Debug.Log("Scoped registry added to manifest.json = " + updatedJson);


            // 刷新 Unity 编辑器
            AssetDatabase.Refresh();
            Debug.Log("Unity project has been refreshed");
        }
        catch (Exception e)
        {
            Debug.LogError($"Error updating manifest.json: {e.Message}");
        }
    }
    
    private void AddPackage()
    {
        count = 0;
        EditorApplication.update += Progress;
        Request = Client.Add("com.google.external-dependency-manager");
    }

    void Progress()
    {
        if (Request.IsCompleted)
        {
            count++;
            if (Request.Status == StatusCode.Success)
            {
                Debug.Log("Installed: " + Request.Result.packageId);
            }
            else if (Request.Status >= StatusCode.Failure)
            {
                Debug.Log(Request.Error.message);
            }

            if (count == 1)
            {
                Request = Client.Add("com.google.play.common");
            }
            else if (count == 2)
            {
                Request = Client.Add("com.google.play.core");
            }
            else if (count == 3)
            {
                Request = Client.Add("com.google.play.review");
            }
            else if (count >= 4)
            {
                EditorApplication.update -= Progress;
                Debug.Log("加载Package完成");
                AddDefineSymbol();
            }
        }
    }

    private const string DefineSymbol = "SDKReview";
    public static void AddDefineSymbol()
    {
        // 获取当前平台的脚本定义符号
        string currentSymbols = PlayerSettings.GetScriptingDefineSymbolsForGroup(EditorUserBuildSettings.selectedBuildTargetGroup);

        // 检查是否已经包含该宏
        if (!currentSymbols.Contains(DefineSymbol))
        {
            // 如果不包含，则添加该宏
            currentSymbols += (currentSymbols.Length > 0 ? ";" : "") + DefineSymbol;
            PlayerSettings.SetScriptingDefineSymbolsForGroup(EditorUserBuildSettings.selectedBuildTargetGroup, currentSymbols);
            Debug.Log($"Added define symbol: {DefineSymbol}");
        }
        else
        {
            Debug.Log($"Define symbol {DefineSymbol} already exists.");
        }
    }

    public static void RemoveDefineSymbol()
    {
        // 获取当前平台的脚本定义符号
        string currentSymbols = PlayerSettings.GetScriptingDefineSymbolsForGroup(EditorUserBuildSettings.selectedBuildTargetGroup);

        // 检查是否包含该宏
        if (currentSymbols.Contains(DefineSymbol))
        {
            // 如果包含，则移除该宏
            currentSymbols = currentSymbols.Replace(DefineSymbol + ";", "");
            currentSymbols = currentSymbols.Replace(";" + DefineSymbol, "");
            currentSymbols = currentSymbols.Replace(DefineSymbol, "");
            PlayerSettings.SetScriptingDefineSymbolsForGroup(EditorUserBuildSettings.selectedBuildTargetGroup, currentSymbols);
            Debug.Log($"Removed define symbol: {DefineSymbol}");
        }
        else
        {
            Debug.Log($"Define symbol {DefineSymbol} does not exist.");
        }
    }
}