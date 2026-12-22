using System.IO;
using UnityEditor;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Импорт полосы текстур поверхностей Resources/Surfaces/SurfaceArray.png (её пишет
    /// Tools/Art/make_surface_textures.py) как Texture2DArray: кадр на ключ вида, порядок — SurfaceArrayKeys.json.
    /// Массив так получает обычное сжатие под платформу (веб, телефон) без своего сборщика.
    /// Исходники заглушек в Art/Surfaces — обычные текстуры, в игру не попадают.
    /// </summary>
    public sealed class SurfaceArrayPostprocessor : AssetPostprocessor
    {
        public const string ArrayPath = "Assets/Game/Resources/Surfaces/SurfaceArray.png";

        // Полосы визуальных пресетов F1 и F3 (Tools/Art/make_visual_presets.py)
        public const string NormalsPath = "Assets/Game/Resources/Visual/SurfaceNormals.png";
        public const string PixelsPath = "Assets/Game/Resources/Visual/SurfacePixels.png";

        private void OnPreprocessTexture()
        {
            var path = assetPath.Replace('\\', '/');
            if (path != ArrayPath && path != NormalsPath && path != PixelsPath)
                return;
            var importer = (TextureImporter)assetImporter;
            var rows = RowsFromFile();
            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            settings.textureShape = TextureImporterShape.Texture2DArray;
            settings.flipbookColumns = 1;
            settings.flipbookRows = rows;
            importer.SetTextureSettings(settings);
            importer.textureType = TextureImporterType.Default;
            importer.sRGBTexture = path != NormalsPath;
            importer.alphaSource = TextureImporterAlphaSource.FromInput;
            importer.alphaIsTransparency = false;
            importer.mipmapEnabled = true;
            importer.wrapMode = TextureWrapMode.Repeat;
            importer.filterMode = path == PixelsPath ? FilterMode.Point : FilterMode.Trilinear;
            importer.anisoLevel = 2;
            // BC7 у нормалей (без него — полосы на гладком камне), точные цвета палитры у пикселей
            importer.textureCompression = path == ArrayPath ? TextureImporterCompression.Compressed
                : path == NormalsPath ? TextureImporterCompression.CompressedHQ : TextureImporterCompression.Uncompressed;
            importer.maxTextureSize = 8192;
        }

        /// <summary>Число кадров — по высоте картинки (кадры квадратные).</summary>
        private int RowsFromFile()
        {
            var full = Path.Combine(Directory.GetCurrentDirectory(), assetPath);
            var size = ReadPngSize(full);
            if (size.x <= 0 || size.y <= 0)
                return 1;
            return Mathf.Max(1, size.y / size.x);
        }

        private static Vector2Int ReadPngSize(string path)
        {
            try
            {
                using var stream = File.OpenRead(path);
                var header = new byte[24];
                if (stream.Read(header, 0, 24) < 24)
                    return default;
                int w = (header[16] << 24) | (header[17] << 16) | (header[18] << 8) | header[19];
                int h = (header[20] << 24) | (header[21] << 16) | (header[22] << 8) | header[23];
                return new Vector2Int(w, h);
            }
            catch (IOException)
            {
                return default;
            }
        }
    }
}
