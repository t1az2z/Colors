using ColorsAction.Configs;
using ColorsAction.Unity.Voxel;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

namespace ColorsAction.Unity
{
    /// <summary>Вариант картинки (<see cref="VisualPresets"/>).</summary>
    public enum VisualPreset
    {
        /// <summary>Обычная картинка.</summary>
        Off,

        /// <summary>F1 — карты нормалей: рельеф земли, стен, деревьев и предметов.</summary>
        Normals,

        /// <summary>F2 — пикселизация всего кадра (интерфейс остаётся чётким).</summary>
        PixelArt,

        /// <summary>F3 — 3D с пиксель-арт текстурами.</summary>
        PixelTextures
    }

    /// <summary>
    /// Сравнение визуальных вариантов в игре (Configs/VisualPresets.json): F1/F2/F3 включают пресет, повторное нажатие
    /// возвращает обычную картинку, F4 — Pixel Perfect у F2. Создаёт <see cref="GameBootstrap"/>, живёт между сценами.
    /// <para>F1 и F3 — глобальные ключевые слова шейдеров мира (VisualPreset.hlsl) и массивы Resources/Visual. F2 — камера
    /// игрока рисует мир в низком разрешении (масштаб рендера только на время её кадра), проход <see cref="PixelArtPass"/>
    /// растягивает его целыми пикселями. Выключенный пресет ничего не стоит.</para>
    /// </summary>
    public sealed class VisualPresets : MonoBehaviour
    {
        private const string NormalsKeyword = "_VISUAL_NORMALS";
        private const string PixelTexturesKeyword = "_VISUAL_PIXELTEX";
        private static readonly int NormalId = Shader.PropertyToID("_VisualNormal");
        private static readonly int PixelId = Shader.PropertyToID("_VisualPixel");
        private static readonly int NormalArrayId = Shader.PropertyToID("_SurfaceNormalArray");
        private static readonly int NormalGreyId = Shader.PropertyToID("_SurfaceNormalGrey");
        private static readonly int PixelArrayId = Shader.PropertyToID("_SurfacePixelArray");

        public static VisualPresets Current { get; private set; }

        public VisualPreset Preset { get; private set; }
        public bool PixelPerfect { get; private set; }

        private VisualPresetsConfig config;
        private Texture2DArray normals, pixels;
        private Material material;
        private PixelArtPass pass;
        private Volume volume;
        private VolumeProfile profile;
        private TextMeshProUGUI label;
        private float labelUntil;

        private Camera drawing;
        private UniversalRenderPipelineAsset asset;
        private float assetScale;
        private Vector3 cameraPosition;

        private Vector3 lastPosition;
        private Quaternion lastRotation;
        private float gridStep;
        private Vector2 phase;
        private Transform player;

        public static void Ensure(VisualPresetsConfig config)
        {
            if (Current == null)
            {
                var go = new GameObject("VisualPresets");
                DontDestroyOnLoad(go);
                Current = go.AddComponent<VisualPresets>();
                Current.BuildLabel();
                Current.BuildVolume();
            }

            Current.config = config;
            Current.PixelPerfect = config.PixelArt.PixelPerfect;
            Current.Set(Current.Preset, false);
        }

        public void Set(VisualPreset preset, bool announce = true)
        {
            if (preset == VisualPreset.Normals && normals == null)
                normals = ArtAssets.Load<Texture2DArray>("Visual/SurfaceNormals");
            if (preset == VisualPreset.PixelTextures && pixels == null)
                pixels = ArtAssets.Load<Texture2DArray>("Visual/SurfacePixels");
            if (preset == VisualPreset.PixelArt && material == null)
            {
                var source = ArtAssets.Load<Shader>("Visual/PixelArt");
                material = source != null ? CoreUtils.CreateEngineMaterial(source) : null;
                pass = material != null ? new PixelArtPass(material) : null;
            }

            var missing = preset == VisualPreset.Normals && normals == null || preset == VisualPreset.PixelTextures && pixels == null ||
                          preset == VisualPreset.PixelArt && pass == null;
            if (missing)
            {
                Debug.LogWarning($"Визуальный пресет {preset}: нет ассетов в Resources/Visual (Tools/Art/make_visual_presets.py)");
                preset = VisualPreset.Off;
            }

            Preset = preset;
            SetKeyword(NormalsKeyword, preset == VisualPreset.Normals);
            SetKeyword(PixelTexturesKeyword, preset == VisualPreset.PixelTextures);
            var n = config.Normals;
            var p = config.PixelTextures;
            Shader.SetGlobalVector(NormalId, new Vector4(n.Strength, n.Props, n.Gloss, n.Cavity));
            Shader.SetGlobalVector(PixelId, new Vector4(p.TexelsPerMeter, p.LightSteps, p.Speckle, 0f));
            if (normals != null)
            {
                Shader.SetGlobalTexture(NormalArrayId, normals);
                Shader.SetGlobalFloat(NormalGreyId, normals.depth - 1);
            }

            if (pixels != null)
                Shader.SetGlobalTexture(PixelArrayId, pixels);
            // размытие дали съедает пиксели
            volume.enabled = preset == VisualPreset.PixelArt || preset == VisualPreset.PixelTextures;
            gridStep = 0f;
            if (announce)
                Announce();
        }

        public void SetPixelPerfect(bool on)
        {
            PixelPerfect = on;
            gridStep = 0f;
        }

        private void Update()
        {
            var keys = Keyboard.current;
            if (keys != null && config != null)
            {
                if (keys.f1Key.wasPressedThisFrame)
                    Toggle(VisualPreset.Normals);
                else if (keys.f2Key.wasPressedThisFrame)
                    Toggle(VisualPreset.PixelArt);
                else if (keys.f3Key.wasPressedThisFrame)
                    Toggle(VisualPreset.PixelTextures);
                else if (keys.f4Key.wasPressedThisFrame && Preset == VisualPreset.PixelArt)
                {
                    SetPixelPerfect(!PixelPerfect);
                    Announce();
                }
            }

            if (label.enabled && Time.unscaledTime > labelUntil)
                label.enabled = false;
        }

        private static void SetKeyword(string keyword, bool on)
        {
            if (on)
                Shader.EnableKeyword(keyword);
            else
                Shader.DisableKeyword(keyword);
        }

        private void Toggle(VisualPreset preset) => Set(Preset == preset ? VisualPreset.Off : preset);

        private void Announce()
        {
            label.text = Preset switch
            {
                VisualPreset.Normals => "F1: карты нормалей",
                VisualPreset.PixelArt => "F2: пиксель-арт кадр, Pixel Perfect " + (PixelPerfect ? "вкл." : "выкл.") + " (F4)",
                VisualPreset.PixelTextures => "F3: 3D с пиксель-арт текстурами",
                _ => "Обычная картинка"
            };
            label.enabled = true;
            labelUntil = Time.unscaledTime + 2.5f;
        }

        // ------------------------------------------------------------------ F2: кадр камеры игрока в низком разрешении

        private void OnEnable()
        {
            RenderPipelineManager.beginCameraRendering += OnBeginCamera;
            RenderPipelineManager.endCameraRendering += OnEndCamera;
        }

        private void OnDisable()
        {
            RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
            RenderPipelineManager.endCameraRendering -= OnEndCamera;
            Release();
        }

        private void OnBeginCamera(ScriptableRenderContext context, Camera cam)
        {
            Release();
            if (Preset != VisualPreset.PixelArt || cam.cameraType != CameraType.Game || cam != Camera.main)
                return;
            asset = UniversalRenderPipeline.asset;
            if (asset == null)
                return;
            var pixel = Mathf.Max(2, Mathf.RoundToInt(cam.pixelHeight / (float)Mathf.Max(90, config.PixelArt.Height)));
            drawing = cam;
            assetScale = asset.renderScale;
            // чуть больше целой доли: размер кадра URP округляет вниз
            asset.renderScale = 1f / pixel + 0.5f / Mathf.Max(cam.pixelWidth, cam.pixelHeight);
            cameraPosition = cam.transform.position;
            var shift = PixelPerfect ? SnapCamera(cam, pixel) : Vector2.zero;
            var c = config.PixelArt;
            pass.Setup(new Vector4(c.Levels, c.Dither, c.Outline, c.Edge), shift);
            cam.GetUniversalAdditionalCameraData().scriptableRenderer.EnqueuePass(pass);
        }

        private void OnEndCamera(ScriptableRenderContext context, Camera cam)
        {
            if (cam == drawing)
                Release();
        }

        /// <summary>Вернуть масштаб рендера и место камеры: меняются только на время её кадра.</summary>
        private void Release()
        {
            if (drawing != null)
                drawing.transform.position = cameraPosition;
            if (asset != null)
                asset.renderScale = assetScale;
            drawing = null;
            asset = null;
        }

        /// <summary>
        /// Камера — на сетку пикселей мира у персонажа: стоящие предметы попадают в одни и те же пиксели и не мерцают на
        /// ходу. Возвращает недоезд в пикселях — его картинка добирает сдвигом при растягивании. Сетка копится по
        /// движению (фаза), при повороте камеры начинается заново.
        /// </summary>
        private Vector2 SnapCamera(Camera cam, int pixel)
        {
            var t = cam.transform;
            if (player == null)
            {
                var found = FindAnyObjectByType<PlayerController>();
                player = found != null ? found.transform : null;
            }

            var depth = player != null ? Vector3.Dot(CurvedWorld.Bend(player.position) - t.position, t.forward) : 20f;
            depth = Mathf.Max(depth, 1f);
            var step = 2f * depth * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * pixel / cam.pixelHeight;
            if (gridStep <= 0f || Mathf.Abs(step / gridStep - 1f) > 0.02f || Quaternion.Angle(lastRotation, t.rotation) > 0.01f)
            {
                gridStep = step;
                phase = Vector2.zero;
                lastRotation = t.rotation;
            }
            else
            {
                var move = t.position - lastPosition;
                phase += new Vector2(Vector3.Dot(move, t.right), Vector3.Dot(move, t.up)) / gridStep;
                phase -= new Vector2(Mathf.Round(phase.x), Mathf.Round(phase.y));
            }

            lastPosition = t.position;
            t.position -= (t.right * phase.x + t.up * phase.y) * gridStep;
            return phase;
        }

        // ------------------------------------------------------------------ объекты

        private void BuildVolume()
        {
            profile = ScriptableObject.CreateInstance<VolumeProfile>();
            profile.hideFlags = HideFlags.DontSave;
            profile.Add<DepthOfField>().mode.Override(DepthOfFieldMode.Off);
            volume = gameObject.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 1000f;
            volume.sharedProfile = profile;
            volume.enabled = false;
        }

        private void BuildLabel()
        {
            var canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = short.MaxValue - 1;
            var scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 1f;
            label = UiFactory.Text(transform, "Label", "", 34, TextAnchor.UpperCenter, Color.white);
            label.outlineWidth = 0.25f;
            label.outlineColor = Color.black;
            label.raycastTarget = false;
            var rect = label.rectTransform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 1f);
            rect.anchoredPosition = new Vector2(0f, -90f);
            rect.sizeDelta = new Vector2(1200f, 50f);
            label.enabled = false;
        }

        private void OnDestroy()
        {
            SetKeyword(NormalsKeyword, false);
            SetKeyword(PixelTexturesKeyword, false);
            CoreUtils.Destroy(material);
            if (profile != null)
            {
                foreach (var c in profile.components)
                    CoreUtils.Destroy(c);
                CoreUtils.Destroy(profile);
            }

            if (Current == this)
                Current = null;
        }

        /// <summary>Растягивает кадр низкого разрешения до экрана (PixelArt.shader) после пост-процесса.</summary>
        private sealed class PixelArtPass : ScriptableRenderPass
        {
            private static readonly int BlitTextureId = Shader.PropertyToID("_BlitTexture");
            private static readonly int BlitScaleBiasId = Shader.PropertyToID("_BlitScaleBias");
            private static readonly int ParamsId = Shader.PropertyToID("_PixelArtParams");
            private static readonly int ShiftId = Shader.PropertyToID("_PixelArtShift");
            private static readonly int SizeId = Shader.PropertyToID("_PixelArtSize");

            private readonly Material material;
            private readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
            private Vector4 look;
            private Vector2 shift;

            public PixelArtPass(Material source)
            {
                material = source;
                renderPassEvent = RenderPassEvent.AfterRenderingPostProcessing;
                requiresIntermediateTexture = true;
                ConfigureInput(ScriptableRenderPassInput.Depth | ScriptableRenderPassInput.Normal);
            }

            public void Setup(Vector4 parameters, Vector2 pixelShift)
            {
                look = parameters;
                shift = pixelShift;
            }

            private sealed class Data
            {
                public TextureHandle Source;
                public Material Material;
                public MaterialPropertyBlock Block;
                public Vector4 Look, Shift, Size;
            }

            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frame)
            {
                var resources = frame.Get<UniversalResourceData>();
                var cameraData = frame.Get<UniversalCameraData>();
                var source = resources.activeColorTexture;
                var desc = graph.GetTextureDesc(source);
                var size = new Vector4(desc.width, desc.height, 0f, 0f);
                desc.name = "_PixelArtFrame";
                desc.width = cameraData.camera.pixelWidth;
                desc.height = cameraData.camera.pixelHeight;
                desc.clearBuffer = false;
                desc.filterMode = FilterMode.Point;
                var target = graph.CreateTexture(desc);
                using (var builder = graph.AddRasterRenderPass<Data>("Pixel Art", out var data, profilingSampler))
                {
                    data.Source = source;
                    data.Material = material;
                    data.Block = block;
                    data.Look = look;
                    data.Shift = shift;
                    data.Size = size;
                    builder.UseTexture(source);
                    builder.UseTexture(resources.cameraDepthTexture);
                    builder.UseTexture(resources.cameraNormalsTexture);
                    builder.SetRenderAttachment(target, 0);
                    builder.SetRenderFunc(static (Data d, RasterGraphContext context) =>
                    {
                        d.Block.Clear();
                        d.Block.SetTexture(BlitTextureId, d.Source);
                        d.Block.SetVector(BlitScaleBiasId, new Vector4(1f, 1f, 0f, 0f));
                        d.Block.SetVector(ParamsId, d.Look);
                        d.Block.SetVector(ShiftId, d.Shift);
                        d.Block.SetVector(SizeId, d.Size);
                        context.cmd.DrawProcedural(Matrix4x4.identity, d.Material, 0, MeshTopology.Triangles, 3, 1, d.Block);
                    });
                }

                resources.cameraColor = target;
            }
        }
    }
}
