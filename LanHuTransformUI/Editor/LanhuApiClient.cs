// 该文件由Cursor 自动生成
#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace LanHuTransform.Editor
{
    /// <summary>
    /// 蓝湖数据获取层。优先通过 MCP Streamable HTTP 调用，失败时回退到直接 REST API。
    /// 对外暴露纯 async 方法，不依赖 Unity 主线程。
    /// </summary>
    public class LanhuApiClient : IDisposable
    {
        const string LanhuBase = "https://lanhuapp.com";
        const string Tag = "[LanhuApiClient]";
        static readonly TimeSpan HttpTimeout = TimeSpan.FromSeconds(30);
        static readonly TimeSpan McpTimeout = TimeSpan.FromSeconds(60);

        readonly HttpClient _http;
        string _cookie;
        string _mcpUrl;
        string _mcpSessionId;
        bool _mcpAvailable;
        int _mcpJsonRpcId;

        public bool McpAvailable => _mcpAvailable;

        public LanhuApiClient(string cookie, string mcpUrl)
        {
            _cookie = cookie ?? "";
            _mcpUrl = mcpUrl ?? "";
            var handler = new HttpClientHandler
            {
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
                // Windows 上 HttpClientHandler 默认 UseCookies=true 会让内部 CookieContainer
                // 接管 cookie，从而吞掉/覆盖我们手动用 req.Headers.TryAddWithoutValidation("Cookie", ...)
                // 加上去的 Cookie header，导致请求实际不带 cookie 发出，蓝湖服务端返回
                // "You don't have the permission to access this project!" 文本而非 JSON。
                // macOS 实现宽松不会触发，所以表现为"Mac 编辑器正常、Windows 编辑器失败"。
                // 关掉自动管理，强制以我们手动设的 Cookie header 为准，跨平台行为一致。
                UseCookies = false,
            };
            _http = new HttpClient(handler) { Timeout = HttpTimeout };
        }

        public void UpdateCookie(string cookie) => _cookie = cookie ?? "";
        public void UpdateMcpUrl(string url) => _mcpUrl = url ?? "";

        public void ResetSession()
        {
            _mcpSessionId = null;
            _mcpAvailable = false;
        }

        public void Dispose() => _http?.Dispose();

        #region MCP Streamable HTTP

        async Task<bool> McpInitialize()
        {
            if (string.IsNullOrEmpty(_mcpUrl))
            {
                _mcpAvailable = false;
                return false;
            }

            try
            {
                var payload = new
                {
                    jsonrpc = "2.0",
                    id = ++_mcpJsonRpcId,
                    method = "initialize",
                    @params = new
                    {
                        protocolVersion = "2024-11-05",
                        capabilities = new { },
                        clientInfo = new { name = "LanhuBrowser", version = "1.0" }
                    }
                };

                var resp = await McpPost(payload, null);
                if (resp == null) { _mcpAvailable = false; return false; }

                _mcpSessionId = resp.Headers.Contains("Mcp-Session-Id")
                    ? resp.Headers.GetValues("Mcp-Session-Id").FirstOrDefault()
                    : null;
                _mcpAvailable = true;
                Debug.Log($"{Tag} MCP initialized. session={_mcpSessionId}");
                return true;
            }
            catch (Exception e)
            {
                Debug.Log($"{Tag} MCP initialize failed: {e.Message}");
                _mcpAvailable = false;
                return false;
            }
        }

        async Task<HttpResponseMessage> McpPost(object payload, string sessionId)
        {
            var json = JsonConvert.SerializeObject(payload);
            var req = new HttpRequestMessage(HttpMethod.Post, _mcpUrl)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
            req.Headers.TryAddWithoutValidation("Accept", "application/json, text/event-stream");
            if (!string.IsNullOrEmpty(sessionId))
                req.Headers.TryAddWithoutValidation("Mcp-Session-Id", sessionId);

            var client = new HttpClient { Timeout = McpTimeout };
            try
            {
                return await client.SendAsync(req);
            }
            finally
            {
                client.Dispose();
            }
        }

        async Task<JToken> McpCallTool(string toolName, JObject arguments)
        {
            try
            {
                if (!_mcpAvailable && !await McpInitialize()) return null;

                var payload = new
                {
                    jsonrpc = "2.0",
                    id = ++_mcpJsonRpcId,
                    method = "tools/call",
                    @params = new { name = toolName, arguments }
                };

                var resp = await McpPost(payload, _mcpSessionId);
                if (resp == null || !resp.IsSuccessStatusCode) return null;

                var body = await resp.Content.ReadAsStringAsync();
                return ParseSseResult(body);
            }
            catch (Exception e)
            {
                Debug.Log($"{Tag} MCP tool '{toolName}' failed, fallback to REST API. {e.Message}");
                return null;
            }
        }

        static JToken ParseSseResult(string sseBody)
        {
            foreach (var line in sseBody.Split('\n'))
            {
                if (!line.StartsWith("data:")) continue;
                var json = line.Substring(5).Trim();
                if (string.IsNullOrEmpty(json)) continue;

                JObject obj;
                try { obj = JObject.Parse(json); }
                catch { continue; }

                var content = obj.SelectToken("result.content");
                if (content == null) continue;

                foreach (var c in content)
                {
                    if (c.Value<string>("type") != "text") continue;
                    var text = c.Value<string>("text");
                    if (string.IsNullOrEmpty(text)) continue;

                    try { return JToken.Parse(text); }
                    catch { /* text content is not JSON, skip */ }
                }
            }
            return null;
        }

        #endregion

        #region Direct REST API helpers

        HttpRequestMessage CreateLanhuRequest(string url)
        {
            var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.TryAddWithoutValidation("User-Agent",
                "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/537.36");
            req.Headers.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
            req.Headers.TryAddWithoutValidation("Referer", "https://lanhuapp.com/");
            if (!string.IsNullOrEmpty(_cookie))
                req.Headers.TryAddWithoutValidation("Cookie", _cookie);
            return req;
        }

        async Task<JObject> LanhuGet(string url)
        {
            var req = CreateLanhuRequest(url);
            var resp = await _http.SendAsync(req);
            var text = await resp.Content.ReadAsStringAsync();

            if (string.IsNullOrEmpty(text) || text[0] != '{')
                throw new Exception($"Non-JSON response from {url} (starts with: {text.Substring(0, Math.Min(text.Length, 80))})");

            return JObject.Parse(text);
        }

        async Task<byte[]> DownloadBytes(string url)
        {
            var req = CreateLanhuRequest(url);
            var resp = await _http.SendAsync(req);
            resp.EnsureSuccessStatusCode();
            return await resp.Content.ReadAsByteArrayAsync();
        }

        #endregion

        #region Public API: team projects

        /// <summary>获取指定 teamId 下的所有项目列表</summary>
        public async Task<List<TeamProjectInfo>> GetTeamProjects(string teamId)
        {
            var apiUrl = $"{LanhuBase}/api/project/team_projects?team_id={teamId}";
            var json = await LanhuGet(apiUrl);
            var list = new List<TeamProjectInfo>();
            var teams = json.SelectToken("result.team_projects") as JArray;
            if (teams == null) return list;

            foreach (var t in teams)
            {
                var info = new TeamProjectInfo
                {
                    teamName = t.Value<string>("team_name") ?? "",
                    teamId = t.Value<string>("tid") ?? ""
                };
                var projects = t["projects"] as JArray;
                if (projects != null)
                {
                    foreach (var p in projects)
                    {
                        info.projects.Add(new ProjectBrief
                        {
                            id = p.Value<string>("id") ?? "",
                            name = p.Value<string>("name") ?? "",
                            teamId = info.teamId
                        });
                    }
                }
                if (info.projects.Count > 0)
                    list.Add(info);
            }
            return list;
        }

        #endregion

        #region Public API: designs

        /// <summary>获取项目下所有设计图列表，同时输出项目可读名称</summary>
        public async Task<List<DesignInfo>> GetDesigns(string projectUrl, System.Action<string> onProjectName = null)
        {
            var mcpResult = await McpCallTool("lanhu_get_designs",
                JObject.FromObject(new { url = projectUrl }));

            if (mcpResult != null && mcpResult["designs"] != null)
            {
                var pName = mcpResult.Value<string>("project_name");
                if (!string.IsNullOrEmpty(pName))
                    onProjectName?.Invoke(pName);
                return ParseDesigns(mcpResult);
            }

            return await GetDesignsDirect(projectUrl, onProjectName);
        }

        List<DesignInfo> ParseDesigns(JToken data)
        {
            var list = new List<DesignInfo>();
            var designs = data["designs"] as JArray;
            if (designs == null) return list;

            foreach (var d in designs)
            {
                list.Add(new DesignInfo
                {
                    id = d.Value<string>("id") ?? "",
                    name = d.Value<string>("name") ?? "",
                    width = d.Value<float>("width"),
                    height = d.Value<float>("height"),
                    url = d.Value<string>("url") ?? "",
                    index = d.Value<int>("index")
                });
            }
            return list;
        }

        async Task<List<DesignInfo>> GetDesignsDirect(string projectUrl, System.Action<string> onProjectName = null)
        {
            ParseUrlParams(projectUrl, out var projectId, out var teamId, out _);
            var apiUrl = $"{LanhuBase}/api/project/images?project_id={projectId}&team_id={teamId}" +
                         "&dds_status=1&position=1&show_cb_src=1&comment=1";
            var json = await LanhuGet(apiUrl);
            if (json.Value<string>("code") != "00000")
                throw new Exception($"API error: {json.Value<string>("msg")}");

            var pName = json.SelectToken("data.name")?.Value<string>();
            if (!string.IsNullOrEmpty(pName))
                onProjectName?.Invoke(pName);

            var list = new List<DesignInfo>();
            var images = json.SelectToken("data.images") as JArray
                         ?? json.SelectToken("result.images") as JArray;
            if (images == null) return list;

            int idx = 1;
            foreach (var img in images)
            {
                list.Add(new DesignInfo
                {
                    id = img.Value<string>("id") ?? "",
                    name = img.Value<string>("name") ?? "",
                    width = img.Value<float>("width"),
                    height = img.Value<float>("height"),
                    url = img.Value<string>("url") ?? "",
                    index = idx++
                });
            }
            return list;
        }

        #endregion

        #region Public API: sectors (project groups)

        /// <summary>
        /// 拉取蓝湖项目「分组列表」（对应网页 sidebar 的 1.5.0 / UI / 竞品 等）。
        /// 注意：本接口只需 project_id，<b>不要</b> team_id（与 /api/project/images 不同）。
        /// 返回 null 表示拉取失败（401 / 30002 / 网络异常等），调用方应降级为扁平展示。
        /// 返回空 List 表示项目存在但未创建任何分组。
        /// </summary>
        public async Task<List<SectorInfo>> GetProjectSectors(string projectUrl)
        {
            ParseUrlParams(projectUrl, out var projectId, out _, out _);
            if (string.IsNullOrEmpty(projectId))
            {
                Debug.LogWarning($"{Tag} GetProjectSectors: cannot parse project_id from {projectUrl}");
                return null;
            }

            var apiUrl = $"{LanhuBase}/api/project/project_sectors?project_id={projectId}";

            JObject json;
            try
            {
                json = await LanhuGet(apiUrl);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"{Tag} GetProjectSectors failed: {e.Message}");
                return null;
            }

            var code = json.Value<string>("code");
            if (code != "00000")
            {
                Debug.LogWarning($"{Tag} GetProjectSectors API error: code={code} msg={json.Value<string>("msg")}");
                return null;
            }

            var arr = json.SelectToken("data.sectors") as JArray;
            if (arr == null) return new List<SectorInfo>();

            var result = new List<SectorInfo>(arr.Count);
            foreach (var s in arr)
            {
                var sector = new SectorInfo
                {
                    id       = s.Value<string>("id") ?? "",
                    parentId = s.Value<string>("parent_id") ?? "",
                    name     = s.Value<string>("name") ?? "",
                    order    = s.Value<int?>("order") ?? 0,
                    imageIds = new List<string>()
                };
                var imgs = s["images"] as JArray;
                if (imgs != null)
                {
                    foreach (var iid in imgs)
                    {
                        var sid = iid.Value<string>();
                        if (!string.IsNullOrEmpty(sid)) sector.imageIds.Add(sid);
                    }
                }
                result.Add(sector);
            }

            int total = 0;
            foreach (var s in result) total += s.imageIds.Count;
            Debug.Log($"{Tag} GetProjectSectors OK: {result.Count} sectors, total images={total}");
            return result;
        }

        #endregion

        #region Public API: slices

        /// <summary>获取指定设计图的切图列表</summary>
        public async Task<List<SliceInfo>> GetSlices(string projectUrl, string designName, float deviceScale = 1f)
        {
            var mcpResult = await McpCallTool("lanhu_get_design_slices",
                JObject.FromObject(new { url = projectUrl, design_name = designName, include_metadata = true }));

            if (mcpResult != null && mcpResult["slices"] != null)
                return ParseSlices(mcpResult, deviceScale);

            return new List<SliceInfo>();
        }

        /// <summary>根据 deviceScale 选择最匹配的 scale_urls key</summary>
        static string PickScaleKey(float deviceScale)
        {
            int ds = Mathf.RoundToInt(deviceScale);
            if (ds <= 1) return "1x";
            if (ds == 2) return "2x";
            return "3x";
        }

        List<SliceInfo> ParseSlices(JToken data, float deviceScale)
        {
            var list = new List<SliceInfo>();
            var slices = data["slices"] as JArray;
            if (slices == null) return list;

            var scaleKey = PickScaleKey(deviceScale);

            foreach (var s in slices)
            {
                var pos = s["position"];
                var logicalSize = s["logical_size"];
                var rawUrl = s.Value<string>("download_url") ?? "";

                var scaleUrls = s["scale_urls"] as JObject;
                var url = scaleUrls?.Value<string>(scaleKey)
                          ?? scaleUrls?.Value<string>("1x")
                          ?? rawUrl;

                float lw = logicalSize?.Value<float>("width") ?? 0;
                float lh = logicalSize?.Value<float>("height") ?? 0;

                var info = new SliceInfo
                {
                    id = s.Value<string>("id") ?? "",
                    name = s.Value<string>("name") ?? "",
                    layerPath = s.Value<string>("layer_path") ?? "",
                    downloadUrl = url,
                    width = lw * deviceScale,
                    height = lh * deviceScale,
                    posX = pos?.Value<float>("x") ?? 0,
                    posY = pos?.Value<float>("y") ?? 0,
                    format = s.Value<string>("format") ?? "png"
                };

                Debug.Log($"{Tag} Slice '{info.name}': {scaleKey} ({info.width}x{info.height})");
                list.Add(info);
            }
            return list;
        }

        #endregion

        #region Public API: sketch JSON (full layer data)

        /// <summary>获取原始 Sketch JSON 并解析为 SketchData（含完整图层、文本信息）</summary>
        public async Task<SketchData> GetSketchData(string projectUrl, string imageId)
        {
            ParseUrlParams(projectUrl, out var projectId, out var teamId, out _);
            Debug.Log($"{Tag} GetSketchData: imageId={imageId} projectId={projectId} teamId={teamId}");

            var apiUrl = $"{LanhuBase}/api/project/image?dds_status=1&image_id={imageId}" +
                         $"&project_id={projectId}&team_id={teamId}";
            var json = await LanhuGet(apiUrl);
            if (json.Value<string>("code") != "00000")
                throw new Exception($"Get image failed: {json.Value<string>("msg")}");

            var jsonUrl = json.SelectToken("result.versions[0].json_url")?.Value<string>();
            if (string.IsNullOrEmpty(jsonUrl))
                throw new Exception("No json_url in version data");

            Debug.Log($"{Tag} Downloading sketch JSON: {jsonUrl}");

            string sketchText;
            try
            {
                var sketchReq = new HttpRequestMessage(HttpMethod.Get, jsonUrl);
                sketchReq.Headers.TryAddWithoutValidation("User-Agent",
                    "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/537.36");
                var sketchResp = await _http.SendAsync(sketchReq);
                sketchResp.EnsureSuccessStatusCode();
                sketchText = await sketchResp.Content.ReadAsStringAsync();
            }
            catch (Exception e)
            {
                throw new Exception($"Failed to download sketch JSON from {jsonUrl}: {e.Message}");
            }

            Debug.Log($"{Tag} Sketch JSON downloaded: {sketchText.Length} chars, starts with: {sketchText.Substring(0, Math.Min(sketchText.Length, 50))}");

            if (string.IsNullOrEmpty(sketchText) || (sketchText[0] != '{' && sketchText[0] != '['))
                throw new Exception($"Sketch JSON is not valid (url={jsonUrl}, starts with: {sketchText.Substring(0, Math.Min(sketchText.Length, 80))})");

            var sketch = JObject.Parse(sketchText);
            var data = ParseSketchData(sketch);
            Debug.Log($"{Tag} Parsed: {data.boardWidth}x{data.boardHeight}, scale={data.sliceScale}, {data.layers.Count} root layers");
            return data;
        }

        SketchData ParseSketchData(JObject sketch)
        {
            var data = new SketchData
            {
                sliceScale = sketch.Value<float?>("sliceScale")
                             ?? sketch.SelectToken("meta.sliceScale")?.Value<float?>()
                             ?? sketch.Value<float?>("exportScale") ?? 2f
            };
            DetectSketchSource(sketch, data);

            var artboard = sketch["artboard"] as JObject;
            if (artboard != null)
            {
                var abFrame = artboard["frame"];
                if (abFrame != null)
                {
                    data.boardWidth = abFrame.Value<float>("width");
                    data.boardHeight = abFrame.Value<float>("height");
                }

                if (data.boardWidth <= 0 || data.boardHeight <= 0)
                {
                    data.boardWidth = artboard.Value<float>("width");
                    data.boardHeight = artboard.Value<float>("height");
                }

                var layers = artboard["layers"] as JArray;
                if (layers != null)
                {
                    foreach (var l in layers)
                        data.layers.Add(ParseLayer(l, 1f));
                }

                // PS 蓝湖插件 artboard：层序同 PS 图层面板（前景在前、背景在后）。
                // Unity 后创建的 sibling 绘制在上层，需递归反转；Figma artboard 则是背景在前，不可反转。
                if (data.source == LanhuSketchSource.PhotoshopUxp)
                    ReverseLayers(data.layers);
            }
            else if (sketch["board"] is JObject board)
            {
                data.deviceScale = ParseDeviceScale(sketch.Value<string>("device"));

                data.boardWidth = board.Value<float?>("width") ?? 0;
                data.boardHeight = board.Value<float?>("height") ?? 0;
                if (data.boardWidth <= 0 || data.boardHeight <= 0)
                {
                    var orgBounds = board["_orgBounds"];
                    if (orgBounds != null)
                    {
                        data.boardWidth = orgBounds.Value<float?>("right") ?? 0;
                        data.boardHeight = orgBounds.Value<float?>("bottom") ?? 0;
                    }
                }

                var layers = board["layers"] as JArray;
                if (layers != null)
                {
                    foreach (var l in layers)
                        data.layers.Add(ParseLayer(l, data.deviceScale));
                }

                // PSD 层序是前景在前、背景在后，Unity 需要反转（先创建的在底层）
                ReverseLayers(data.layers);
            }

            Debug.Log($"{Tag} Sketch source: {data.source} ({data.sourceDetail})");
            return data;
        }

        /// <summary>
        /// 识别设计稿来源。优先 meta.host/plugin，其次根节点 board/artboard，最后 layer.origin。
        /// 实测：PS 蓝湖插件与 Figma 均使用 artboard 根节点，不能用 artboard/board 区分来源。
        /// </summary>
        static void DetectSketchSource(JObject sketch, SketchData data)
        {
            if (sketch["board"] is JObject)
            {
                data.source = LanhuSketchSource.PhotoshopBoard;
                data.sourceDetail = sketch.Value<string>("device") ?? "board";
                return;
            }

            var meta = sketch["meta"] as JObject;
            var host = meta?.SelectToken("host.name")?.Value<string>() ?? "";
            var plugin = meta?.SelectToken("plugin.name")?.Value<string>() ?? "";
            var hint = $"{host}/{plugin}".Trim('/');

            if (host.IndexOf("figma", StringComparison.OrdinalIgnoreCase) >= 0
                || plugin.IndexOf("figma", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                data.source = LanhuSketchSource.Figma;
                data.sourceDetail = hint;
                return;
            }

            if (host.IndexOf("photoshop", StringComparison.OrdinalIgnoreCase) >= 0
                || plugin.IndexOf("photoshop", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                data.source = LanhuSketchSource.PhotoshopUxp;
                data.sourceDetail = hint;
                return;
            }

            var layers = sketch.SelectToken("artboard.layers") as JArray;
            if (layers != null)
            {
                foreach (var l in layers)
                {
                    if (l.Value<string>("origin") == "figma")
                    {
                        data.source = LanhuSketchSource.Figma;
                        data.sourceDetail = "layer.origin=figma";
                        return;
                    }
                }
            }

            data.source = LanhuSketchSource.Unknown;
            data.sourceDetail = string.IsNullOrEmpty(hint) ? "artboard" : hint;
        }

        static void ReverseLayers(List<SketchLayer> layers)
        {
            layers.Reverse();
            foreach (var l in layers)
            {
                if (l.children.Count > 0)
                    ReverseLayers(l.children);
            }
        }

        static float ParseDeviceScale(string device)
        {
            if (string.IsNullOrEmpty(device)) return 1f;
            string d = device.ToLowerInvariant().Trim();
            if (d.Contains("xxxhdpi") || d.Contains("@4x")) return 4f;
            if (d.Contains("xxhdpi") || d.Contains("@3x")) return 3f;
            if (d.Contains("xhdpi") || d.Contains("@2x")) return 2f;
            if (d.Contains("hdpi")) return 1.5f;
            if (d.Contains("mdpi") || d.Contains("@1x")) return 1f;
            return 1f;
        }

        SketchLayer ParseLayer(JToken token, float deviceScale = 1f,
            string parentName = "", string parentPath = "", string parentId = "")
        {
            var layer = new SketchLayer
            {
                id = token.Value<string>("id") ?? "",
                name = token.Value<string>("name") ?? "",
                type = token.Value<string>("type") ?? "",
                visible = token.Value<bool?>("visible") ?? true,
                opacity = token.Value<float?>("opacity") ?? 1f,
                rotation = token.Value<float?>("rotation") ?? 0f
            };

            layer.parentName = parentName ?? "";
            layer.parentId = parentId ?? "";
            layer.absolutePath = string.IsNullOrEmpty(parentPath)
                ? layer.name
                : parentPath + "/" + layer.name;

            var frame = token["frame"] ?? token["realFrame"];
            if (frame != null)
            {
                layer.left = frame.Value<float?>("left") ?? frame.Value<float?>("x") ?? 0;
                layer.top = frame.Value<float?>("top") ?? frame.Value<float?>("y") ?? 0;
                layer.width = frame.Value<float>("width");
                layer.height = frame.Value<float>("height");
            }
            else
            {
                layer.left = token.Value<float?>("left") ?? token.Value<float?>("x") ?? 0;
                layer.top = token.Value<float?>("top") ?? token.Value<float?>("y") ?? 0;
                layer.width = token.Value<float?>("width") ?? 0;
                layer.height = token.Value<float?>("height") ?? 0;
            }

            var radius = token["radius"] as JObject;
            if (radius == null || AllZero(radius))
                radius = token.SelectToken("paths[0].radius") as JObject;
            if (radius != null)
            {
                layer.radiusTopLeft = radius.Value<float?>("topLeft") ?? 0;
                layer.radiusTopRight = radius.Value<float?>("topRight") ?? 0;
                layer.radiusBottomLeft = radius.Value<float?>("bottomLeft") ?? 0;
                layer.radiusBottomRight = radius.Value<float?>("bottomRight") ?? 0;
            }

            if (layer.type == "textLayer")
                ParseTextInfo(token, layer);

            ParseFillInfo(token, layer);
            ParseBorderInfo(token, layer);
            ParseGradientInfo(token, layer);
            ParseImageInfo(token, layer);
            ParseFillImageInfo(token, layer);

            var children = token["layers"] as JArray;
            if (children != null)
            {
                foreach (var child in children)
                    layer.children.Add(ParseLayer(child, deviceScale,
                        layer.name, layer.absolutePath, layer.id));
            }

            return layer;
        }

        void ParseTextInfo(JToken token, SketchLayer layer)
        {
            // board 格式: text=true, 文本数据在 textInfo 中
            var textInfo = token["textInfo"] as JObject;
            if (textInfo != null)
            {
                layer.textContent = textInfo.Value<string>("text") ?? layer.name;
                layer.fontSize = textInfo.Value<float?>("size") ?? 0f;
                layer.fontName = textInfo.Value<string>("fontName") ?? "";
                layer.fontAlign = MapJustification(textInfo.Value<string>("justification"));
                layer.fontVerticalAlign = "center";

                var colorObj = textInfo["color"] as JObject;
                if (colorObj != null)
                    layer.textColor = ParseColorObject(colorObj);
                return;
            }

            // artboard 格式: text 是对象, 包含 style.content, style.font.size 等
            var text = token["text"] as JObject;
            if (text == null) return;

            var style = text["style"] as JObject;
            if (style == null) return;

            layer.textContent = style.Value<string>("content") ?? layer.name;

            var font = style["font"] as JObject;
            if (font != null)
            {
                layer.fontSize = font.Value<float?>("size") ?? 0f;
                layer.fontAlign = font.Value<string>("align") ?? "left";
                layer.fontVerticalAlign = font.Value<string>("verticalAlignment") ?? "top";
                layer.fontName = font.Value<string>("name") ?? "";
                layer.hasUnderline = (font.Value<int?>("underline") ?? 0) > 0;

                // 字体可能也有 boundVariables（不同蓝湖版本字段位置不一）
                if (TryExtractColorVar(font, out var fontVarName, out var fontVarId, "fontFamily"))
                {
                    layer.fontFamilyVarName = fontVarName;
                    layer.fontFamilyVarId = fontVarId;
                }
            }

            // artboard 系（Figma + PS 蓝湖插件）：多路径尝试文本颜色
            if (TryParseArtboardTextColor(token, style, out var parsedColor,
                    out var tcName, out var tcId))
            {
                layer.textColor = parsedColor;
                layer.textColorVarName = tcName;
                layer.textColorVarId = tcId;
            }
        }

        /// <summary>
        /// artboard 系文本颜色解析（Figma / PS 插件共用根节点）。
        /// 优先级：text.style.color → layer.style.fills[纯色]。
        /// PS 插件通常只有前者；Figma 两者都有且色值一致。
        /// </summary>
        static bool TryParseArtboardTextColor(JToken token, JObject textStyle,
            out Color color, out string varName, out string varId)
        {
            color = Color.white;
            varName = null;
            varId = null;

            var textStyleColor = textStyle?["color"] as JObject;
            if (textStyleColor != null)
            {
                color = ParseColorObject(textStyleColor);
                TryExtractColorVar(textStyleColor, out varName, out varId);
                return true;
            }

            var fills = token.SelectToken("style.fills") as JArray;
            if (fills == null || fills.Count == 0) return false;

            var firstFill = fills[0];
            if (firstFill.Value<bool?>("isEnabled") == false) return false;

            var fillType = firstFill.Value<string>("type") ?? "";
            var fillTypeInt = firstFill.Value<int?>("fillType") ?? -1;
            bool isSolid = fillType == "color" || fillTypeInt == 0;
            if (!isSolid) return false;

            var colorObj = firstFill["color"] as JObject;
            if (colorObj != null)
            {
                color = ParseColorObject(colorObj);
                TryExtractColorVar(firstFill, out varName, out varId);
                return true;
            }

            var colorVal = firstFill.SelectToken("color.value")?.Value<string>();
            if (!string.IsNullOrEmpty(colorVal))
            {
                color = ParseRgbaColor(colorVal);
                TryExtractColorVar(firstFill, out varName, out varId);
                return true;
            }

            return false;
        }

        static string MapJustification(string justification)
        {
            switch (justification)
            {
                case "center": return "center";
                case "right":  return "right";
                default:       return "left";
            }
        }

        void ParseFillInfo(JToken token, SketchLayer layer)
        {
            // Figma (artboard) 格式: style.fills
            var fills = token.SelectToken("style.fills") as JArray;
            if (fills != null && fills.Count > 0)
            {
                var first = fills[0];
                if (first.Value<string>("type") == "color"
                    && first.Value<bool?>("isEnabled") != false)
                {
                    var colorVal = first.SelectToken("color.value")?.Value<string>();
                    if (!string.IsNullOrEmpty(colorVal))
                    {
                        layer.fillColor = ParseRgbaColor(colorVal);
                        layer.hasFill = true;
                        if (TryExtractColorVar(first, out var varName, out var varId))
                        {
                            layer.fillColorVarName = varName;
                            layer.fillColorVarId = varId;
                        }
                        return;
                    }
                }
            }

            // PSD (board) 格式: layerEffects.solidFill
            var sfObj = token.SelectToken("layerEffects.solidFill") as JObject;
            if (sfObj != null && (sfObj.Value<bool?>("enabled") ?? true))
            {
                var color = sfObj["color"] as JObject;
                if (color != null)
                {
                    layer.fillColor = ParseColorObject(color);
                    layer.hasFill = true;
                }
            }
        }

        void ParseBorderInfo(JToken token, SketchLayer layer)
        {
            // frameFX 描边：顶层或 layerEffects.frameFX（PSD board 格式）
            var frameFx = token["frameFX"] as JObject
                          ?? token.SelectToken("layerEffects.frameFX") as JObject;
            if (frameFx != null && (frameFx.Value<bool?>("enabled") ?? true))
            {
                layer.hasBorder = true;
                layer.borderWidth = frameFx.Value<float?>("size") ?? 1f;
                var color = frameFx["color"] as JObject;
                if (color != null)
                    layer.borderColor = ParseColorObject(color);
                Debug.Log($"{Tag} ParseBorderInfo [{layer.name}] → hasBorder=true (frameFX) width={layer.borderWidth} color={layer.borderColor}");
                return;
            }

            // 顶层 borders 数组（部分旧格式）
            var borders = token["borders"] as JArray;
            if (TryParseBordersArray(borders, layer))
            {
                Debug.Log($"{Tag} ParseBorderInfo [{layer.name}] → hasBorder=true (top-level borders) width={layer.borderWidth} color={layer.borderColor}");
                return;
            }

            // style.borders 数组（Figma → 蓝湖标准格式，宽度字段为 width）
            var styleBorders = token.SelectToken("style.borders") as JArray;
            if (TryParseBordersArray(styleBorders, layer))
            {
                Debug.Log($"{Tag} ParseBorderInfo [{layer.name}] → hasBorder=true (style.borders) width={layer.borderWidth} color={layer.borderColor}");
                return;
            }

            Debug.Log($"{Tag} ParseBorderInfo [{layer.name}] → hasBorder=false (no border data matched)");
        }

        /// <summary>
        /// 通用工具：从 fill/border/stop 等含 color 字段的 JToken 中提取 color 变量绑定。
        /// 优先 owner.color.boundVariables.color，再 owner.boundVariables.color。
        /// 蓝湖 sketch JSON 里这两处通常是同一份数据，重复存放。
        /// 也可指定 fieldName 提取其它变量绑定（默认 "color"）。
        /// </summary>
        static bool TryExtractColorVar(JToken owner, out string varName, out string varId,
            string fieldName = "color")
        {
            varName = null;
            varId = null;
            if (owner == null) return false;

            var bv = owner.SelectToken($"color.boundVariables.{fieldName}") as JObject
                  ?? owner.SelectToken($"boundVariables.{fieldName}") as JObject;
            if (bv == null) return false;

            varName = bv.Value<string>("name");
            varId = bv.Value<string>("id");
            return !string.IsNullOrEmpty(varName) || !string.IsNullOrEmpty(varId);
        }

        static bool TryParseBordersArray(JArray borders, SketchLayer layer)
        {
            if (borders == null || borders.Count == 0) return false;

            var first = borders[0];
            if (first.Value<bool?>("isEnabled") == false) return false;

            layer.hasBorder = true;
            layer.borderWidth = first.Value<float?>("thickness")
                                ?? first.Value<float?>("width")
                                ?? 1f;
            var colorVal = first.SelectToken("color.value")?.Value<string>();
            if (!string.IsNullOrEmpty(colorVal))
                layer.borderColor = ParseRgbaColor(colorVal);

            if (TryExtractColorVar(first, out var varName, out var varId))
            {
                layer.borderColorVarName = varName;
                layer.borderColorVarId = varId;
            }

            // 描边宽度变量绑定（一般在 border.boundVariables.strokeWeight）
            var swBound = first.SelectToken("boundVariables.strokeWeight") as JObject;
            if (swBound != null)
            {
                layer.strokeWidthVarName = swBound.Value<string>("name");
                layer.strokeWidthVarId = swBound.Value<string>("id");
            }
            return true;
        }

        void ParseGradientInfo(JToken token, SketchLayer layer)
        {
            // PSD (board) 格式: layerEffects.gradientFill
            var gfObj = token.SelectToken("layerEffects.gradientFill") as JObject;
            if (gfObj != null && (gfObj.Value<bool?>("enabled") ?? true))
            {
                var gradient = gfObj["gradient"] as JObject;
                if (gradient != null)
                {
                    var colors = gradient["colors"] as JArray;
                    if (colors != null && colors.Count >= 2)
                    {
                        layer.hasGradient = true;
                        var c1 = colors[0]["color"] as JObject;
                        var c2 = colors[colors.Count - 1]["color"] as JObject;
                        if (c1 != null) layer.gradientColor1 = ParseColorObject(c1);
                        if (c2 != null) layer.gradientColor2 = ParseColorObject(c2);
                        Debug.Log($"{Tag} ParseGradientInfo [{layer.name}] → hasGradient=true (layerEffects) color1={layer.gradientColor1} color2={layer.gradientColor2}");
                        return;
                    }
                }
            }

            // Figma (artboard) 格式: style.fills
            var fills = token.SelectToken("style.fills") as JArray;
            if (fills == null || fills.Count == 0)
            {
                Debug.Log($"{Tag} ParseGradientInfo [{layer.name}]: no style.fills");
                return;
            }

            Debug.Log($"{Tag} ParseGradientInfo [{layer.name}]: {fills.Count} fill(s)");

            foreach (var fill in fills)
            {
                if (fill.Value<bool?>("isEnabled") == false) continue;

                var fillType = fill.Value<int?>("fillType") ?? -1;
                var typeStr = fill.Value<string>("type") ?? "";
                Debug.Log($"{Tag} ParseGradientInfo [{layer.name}]: fillType={fillType} type=\"{typeStr}\" gradient exists={fill["gradient"] != null}");

                bool isGradient = fillType == 1 || typeStr == "gradient";
                if (!isGradient) continue;

                var gradient = fill["gradient"] as JObject;
                if (gradient == null) continue;

                // 支持 colorStops（旧格式）和 stops（Figma 格式）
                var stops = gradient["colorStops"] as JArray ?? gradient["stops"] as JArray;
                Debug.Log($"{Tag} ParseGradientInfo [{layer.name}]: gradient keys=[{string.Join(",", gradient.Properties().Select(p => p.Name))}] stops={stops?.Count ?? 0}");

                if (stops == null || stops.Count < 2) continue;

                layer.hasGradient = true;
                var firstColor = stops[0].SelectToken("color.value")?.Value<string>();
                var lastColor = stops[stops.Count - 1].SelectToken("color.value")?.Value<string>();
                Debug.Log($"{Tag} ParseGradientInfo [{layer.name}]: firstColor={firstColor} lastColor={lastColor}");

                if (!string.IsNullOrEmpty(firstColor))
                    layer.gradientColor1 = ParseRgbaColor(firstColor);
                if (!string.IsNullOrEmpty(lastColor))
                    layer.gradientColor2 = ParseRgbaColor(lastColor);

                // 提取每个端点的颜色变量名（与 stops 顺序对齐）
                var stopVarNames = new string[stops.Count];
                var stopVarIds = new string[stops.Count];
                for (int i = 0; i < stops.Count; i++)
                {
                    if (TryExtractColorVar(stops[i], out var sName, out var sId))
                    {
                        stopVarNames[i] = sName;
                        stopVarIds[i] = sId;
                    }
                }
                layer.gradientStopVarNames = stopVarNames;
                layer.gradientStopVarIds = stopVarIds;

                Debug.Log($"{Tag} ParseGradientInfo [{layer.name}] → hasGradient=true color1={layer.gradientColor1} color2={layer.gradientColor2}");
                break;
            }

            if (!layer.hasGradient)
                Debug.Log($"{Tag} ParseGradientInfo [{layer.name}] → hasGradient=false (no gradient fill matched)");
        }

        void ParseImageInfo(JToken token, SketchLayer layer)
        {
            // Figma (artboard) 格式
            layer.hasExportImage = token.Value<bool?>("hasExportImage") ?? false;
            var imageObj = token["image"] as JObject;
            if (imageObj != null)
                layer.imageUrl = imageObj.Value<string>("imageUrl") ?? "";

            // PSD (board) 格式: isSlice/isAsset 等价于 hasExportImage，images 含下载 URL
            if (!layer.hasExportImage)
            {
                bool isSlice = token.Value<bool?>("isSlice") ?? false;
                bool isAsset = token.Value<bool?>("isAsset") ?? false;
                if (isSlice || isAsset)
                {
                    layer.hasExportImage = true;
                    if (string.IsNullOrEmpty(layer.imageUrl))
                    {
                        var images = token["images"] as JObject;
                        if (images != null)
                        {
                            layer.imageUrl = images.Value<string>("png_xxxhd")
                                             ?? images.Value<string>("png_xxhd")
                                             ?? images.Value<string>("png_xhd")
                                             ?? "";
                        }
                    }
                }
            }
        }

        /// <summary>
        /// 解析 fills 中 fillType==4（图案/图片填充）的图层。
        /// shapeLayer（如"矩形"）常通过此方式引用底图而非顶层 image 字段。
        /// </summary>
        void ParseFillImageInfo(JToken token, SketchLayer layer)
        {
            if (!string.IsNullOrEmpty(layer.imageUrl) || layer.hasExportImage) return;

            var fills = token.SelectToken("style.fills") as JArray;
            if (fills == null) fills = token["fills"] as JArray;
            if (fills == null || fills.Count == 0) return;

            foreach (var fill in fills)
            {
                if (fill.Value<bool?>("isEnabled") == false) continue;
                var fillType = fill.Value<int?>("fillType") ?? 0;

                if (fillType == 4)
                {
                    var imgUrl = fill.SelectToken("image.imageUrl")?.Value<string>()
                                 ?? fill.SelectToken("image.url")?.Value<string>();
                    if (!string.IsNullOrEmpty(imgUrl))
                    {
                        layer.fillImageUrl = imgUrl;
                        Debug.Log($"[LanhuApiClient] FillImage found: {layer.name} → {imgUrl}");
                        return;
                    }
                }

                // 部分旧结构用 fillType 0 但附带 image 的情况
                if (fill["image"] is JObject fillImg)
                {
                    var imgUrl = fillImg.Value<string>("imageUrl") ?? fillImg.Value<string>("url");
                    if (!string.IsNullOrEmpty(imgUrl))
                    {
                        layer.fillImageUrl = imgUrl;
                        Debug.Log($"[LanhuApiClient] FillImage found (legacy): {layer.name} → {imgUrl}");
                        return;
                    }
                }
            }
        }

        static bool AllZero(JObject radius)
        {
            return (radius.Value<float?>("topLeft") ?? 0) == 0
                && (radius.Value<float?>("topRight") ?? 0) == 0
                && (radius.Value<float?>("bottomLeft") ?? 0) == 0
                && (radius.Value<float?>("bottomRight") ?? 0) == 0;
        }

        static Color ParseRgbaColor(string rgba)
        {
            var m = Regex.Match(rgba, @"rgba?\((\d+),\s*(\d+),\s*(\d+)(?:,\s*([\d.]+))?\)");
            if (!m.Success) return Color.white;
            float r = int.Parse(m.Groups[1].Value) / 255f;
            float g = int.Parse(m.Groups[2].Value) / 255f;
            float b = int.Parse(m.Groups[3].Value) / 255f;
            float a = m.Groups[4].Success ? float.Parse(m.Groups[4].Value) : 1f;
            return new Color(r, g, b, a);
        }

        /// <summary>
        /// 解析颜色对象，兼容多种格式：
        /// Figma: {"type":"percentage","r":0-1,"value":"rgba(r,g,b,a)"}
        /// PS 蓝湖插件: {"type":"value","r":0-255,"value":"rgba(...)"}
        /// PSD board: {"red": 0-255, "green": 0-255, "blue": 0-255}
        /// </summary>
        static Color ParseColorObject(JObject color)
        {
            if (color == null) return Color.white;
            var val = color.Value<string>("value");
            if (!string.IsNullOrEmpty(val) && val.IndexOf("rgba", StringComparison.OrdinalIgnoreCase) >= 0)
                return ParseRgbaColor(val);

            // Figma percentage：r/g/b 已是 0~1 浮点，不可再 /255
            if (color.Value<string>("type") == "percentage"
                && (color["r"] != null || color["g"] != null || color["b"] != null))
            {
                float r = color.Value<float?>("r") ?? 1f;
                float g = color.Value<float?>("g") ?? 1f;
                float b = color.Value<float?>("b") ?? 1f;
                float a = color.Value<float?>("a") ?? 1f;
                return new Color(r, g, b, a);
            }

            if (color["r"] != null || color["g"] != null || color["b"] != null)
            {
                float r = color.Value<float?>("r") ?? 255f;
                float g = color.Value<float?>("g") ?? 255f;
                float b = color.Value<float?>("b") ?? 255f;
                float a = color.Value<float?>("a") ?? 1f;
                return new Color(r / 255f, g / 255f, b / 255f, a);
            }
            float red = color.Value<float?>("red") ?? 255f;
            float green = color.Value<float?>("green") ?? 255f;
            float blue = color.Value<float?>("blue") ?? 255f;
            return new Color(red / 255f, green / 255f, blue / 255f, 1f);
        }

        #endregion

        #region Public API: download

        /// <summary>下载图片到本地路径</summary>
        public async Task<bool> DownloadImage(string url, string localPath)
        {
            try
            {
                var dir = Path.GetDirectoryName(localPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                var bytes = await DownloadBytes(url);
                File.WriteAllBytes(localPath, bytes);
                return true;
            }
            catch (Exception e)
            {
                Debug.Log($"{Tag} Download failed: {url} → {e.Message}");
                return false;
            }
        }

        /// <summary>
        /// 下载图片并通过 OSS 图片处理参数缩放到指定尺寸。
        /// 用于 fillImageUrl 场景，避免下载 Figma 原始全分辨率资源。
        /// </summary>
        public async Task<bool> DownloadImageResized(string url, string localPath, int targetWidth, int targetHeight)
        {
            var separator = url.Contains("?") ? "&" : "?";
            var resizedUrl = $"{url}{separator}x-oss-process=image/resize,w_{targetWidth},h_{targetHeight}/format,png";
            Debug.Log($"{Tag} DownloadResized: {targetWidth}x{targetHeight} → {resizedUrl}");

            var ok = await DownloadImage(resizedUrl, localPath);
            if (!ok)
            {
                Debug.Log($"{Tag} DownloadResized failed with resize param, fallback to original: {url}");
                ok = await DownloadImage(url, localPath);
            }
            return ok;
        }

        /// <summary>
        /// 只下载预览用图片数据，不写入 Assets。用于资源预览窗口显示缩略图。
        /// </summary>
        public async Task<byte[]> DownloadImagePreviewBytes(string url, int targetWidth, int targetHeight, int maxSize = 256)
        {
            if (string.IsNullOrEmpty(url)) return null;

            var previewUrl = BuildPreviewImageUrl(url, targetWidth, targetHeight, maxSize);
            try
            {
                return await DownloadBytes(previewUrl);
            }
            catch (Exception e)
            {
                Debug.Log($"{Tag} Preview download failed, fallback to original: {previewUrl} → {e.Message}");
                try { return await DownloadBytes(url); }
                catch (Exception fallback)
                {
                    Debug.Log($"{Tag} Preview fallback failed: {url} → {fallback.Message}");
                    return null;
                }
            }
        }

        static string BuildPreviewImageUrl(string url, int targetWidth, int targetHeight, int maxSize)
        {
            if (maxSize <= 0 || targetWidth <= 0 || targetHeight <= 0) return url;

            int maxDim = Math.Max(targetWidth, targetHeight);
            if (maxDim <= 0) return url;

            float scale = maxDim > maxSize ? (float)maxSize / maxDim : 1f;
            int w = Math.Max(1, Mathf.RoundToInt(targetWidth * scale));
            int h = Math.Max(1, Mathf.RoundToInt(targetHeight * scale));
            var separator = url.Contains("?") ? "&" : "?";
            return $"{url}{separator}x-oss-process=image/resize,w_{w},h_{h}/format,png";
        }

        #endregion

        #region URL parsing

        public static void ParseUrlParams(string url, out string projectId, out string teamId, out string imageId)
        {
            projectId = ExtractParam(url, "pid") ?? ExtractParam(url, "project_id") ?? "";
            teamId = ExtractParam(url, "tid") ?? ExtractParam(url, "team_id") ?? "";
            imageId = ExtractParam(url, "image_id") ?? "";
        }

        static string ExtractParam(string url, string key)
        {
            var m = Regex.Match(url, $@"[?&#]{key}=([^&#]+)");
            return m.Success ? m.Groups[1].Value : null;
        }

        #endregion
    }
}
#endif
