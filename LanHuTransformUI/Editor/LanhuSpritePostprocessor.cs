// 该文件由Cursor 自动生成
#if UNITY_EDITOR
using UnityEditor;

namespace LanHuTransform.Editor
{
    /// <summary>
    /// 自动将下载到蓝湖资源目录的图片设为 Sprite 导入格式。
    /// 匹配路径前缀由 LanhuBrowserWindow 的资源输出根路径决定，默认 Assets/LanHuUI/。
    /// </summary>
    public class LanhuSpritePostprocessor : AssetPostprocessor
    {
        const string DefaultRoot = "Assets/LanHuUI/";

        void OnPreprocessTexture()
        {
            var root = EditorPrefs.GetString("LanhuBrowser_OutputRoot", DefaultRoot);
            if (!root.EndsWith("/")) root += "/";

            if (!assetPath.StartsWith(root)) return;

            var importer = (TextureImporter)assetImporter;
            if (importer.textureType == TextureImporterType.Sprite) return;

            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.mipmapEnabled = false;
            importer.alphaIsTransparency = true;
        }
    }
}
#endif
