using System.Collections.Generic;
using ColorsAction.Level;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Отладка мира из регионов (только редактор и dev-сборка, <see cref="Debug.isDebugBuild"/>; создаёт
    /// <see cref="LevelBuilder"/>, когда уровень — мир <c>World/…</c>):
    /// <list type="bullet">
    /// <item>имя локации под игроком вверху экрана (по <see cref="WorldMap.RegionNear"/>, имена — Configs/World/Names.json);</item>
    /// <item>имя костра над каждым костром вблизи (уникальное, <see cref="WorldNames.Bonfire"/>);</item>
    /// <item>карта мира сверху на M: картинка строится из вокселей (<see cref="WorldMap"/>) — клетка карты = клетка мира,
    /// поэтому координаты сходятся точно; игрок, костры, имена локаций и координаты под курсором — в реальном времени;
    /// колесо мыши — приближение к игроку.</item>
    /// </list>
    /// </summary>
    public sealed class WorldDebugView : MonoBehaviour
    {
        private const float BonfireLabelDistance = 22f;
        private const float BonfireLabelHeight = 2.2f;
        private const float MaxZoom = 8f;

        private static readonly Color WaterColor = new Color(0.13f, 0.16f, 0.22f, 1f);
        private static readonly Color LowColor = new Color(0.30f, 0.34f, 0.40f);
        private static readonly Color HighColor = new Color(0.94f, 0.93f, 0.90f);
        private static readonly Color BorderColor = new Color(0.08f, 0.08f, 0.1f);
        private static readonly Color BonfireColor = new Color(1f, 0.55f, 0.15f);

        private WorldMap map;
        private WorldNames names;
        private Palette palette;
        private readonly List<(string id, Vector3 position)> bonfires = new List<(string, Vector3)>();

        private Transform player;
        private PlayerController playerController;
        private string region;

        private TextMeshProUGUI locationLabel;
        private readonly Dictionary<string, (RectTransform rect, TextMeshProUGUI text)> bonfireLabels = new();

        private Canvas mapCanvas;
        private RectTransform mapFrame;
        private RawImage mapImage;
        private Image mapDim;
        private Texture2D mapTexture;
        private RectTransform playerMarker;
        private TextMeshProUGUI mapInfo;
        private readonly List<(RectTransform rect, Vector2 cell)> mapMarkers = new();
        private float zoom = 1f;

        public static bool MapOpen { get; private set; }

        /// <summary>Отладка текущего мира или null (вкладка «Карта» в инвентаре смотрит сюда).</summary>
        public static WorldDebugView Current { get; private set; }

        /// <summary>Порядок канваса карты: поверх HUD и экрана инвентаря.</summary>
        public const int MapSortingOrder = 40;

        /// <summary>Карта открыта вкладкой инвентаря (M не закрывает, подсказка про LB/RB).</summary>
        private bool tabMode;

        /// <summary>Текст имени локации вверху экрана (плейтест).</summary>
        public string LocationText => locationLabel != null ? locationLabel.text : null;

        /// <summary>Видимое имя над костром или null (плейтест).</summary>
        public string BonfireLabel(string id) =>
            bonfireLabels.TryGetValue(id, out var l) && l.rect != null && l.rect.gameObject.activeInHierarchy ? l.text.text : null;

        /// <summary>Подпись внизу карты: координаты игрока и курсора (плейтест).</summary>
        public string MapInfo => mapInfo != null ? mapInfo.text : null;

        /// <summary>Картинка карты (плейтест).</summary>
        public Texture2D MapTexture => mapTexture;

        /// <summary>Карта мира сверху: границы картинки в клетках мира (клетка = пиксель).</summary>
        public WorldMap Map => map;

        /// <summary>Картинка карты, построить, если её ещё нет (вкладка «Путешествие» у костра).</summary>
        public Texture2D EnsureMapTexture()
        {
            if (mapTexture == null && map != null)
                mapTexture = BuildTexture();
            return mapTexture;
        }

        public static WorldDebugView Create(Transform parent, WorldBuild world, WorldNames names, Palette palette)
        {
            if (!Debug.isDebugBuild || world?.Map == null || world.Map.Width == 0)
                return null;
            var go = new GameObject("WorldDebug");
            go.transform.SetParent(parent, false);
            var view = go.AddComponent<WorldDebugView>();
            view.map = world.Map;
            view.names = names ?? new WorldNames();
            view.palette = palette;
            Current = view;
            foreach (var o in world.Level.Objects)
                if (o.Kind == LevelObjectKind.Bonfire)
                    view.bonfires.Add((o.Id, new Vector3(o.Cell.X + 0.5f, o.Cell.Y, o.Cell.Z + 0.5f)));
            return view;
        }

        private void OnDestroy()
        {
            MapOpen = false;
            if (Current == this)
                Current = null;
            if (mapTexture != null)
                Destroy(mapTexture);
            if (mapCanvas != null)
                Destroy(mapCanvas.gameObject);
            if (locationLabel != null)
                Destroy(locationLabel.gameObject);
            foreach (var l in bonfireLabels.Values)
                if (l.rect != null)
                    Destroy(l.rect.gameObject);
        }

        private void Update()
        {
            if (player == null)
            {
                playerController = FindFirstObjectByType<PlayerController>();
                player = playerController != null ? playerController.transform : null;
                if (player == null)
                    return;
            }

            var p = player.position;
            var r = map.RegionNear(p.x, p.z);
            if (r != null)
                region = r;
            UpdateLocationLabel();
            UpdateBonfireLabels(p);

            if (!tabMode && Keyboard.current != null && Keyboard.current.mKey.wasPressedThisFrame)
                SetMapOpen(!MapOpen);
            if (MapOpen)
                UpdateMap(p);
        }

        // ------------------------------------------------------------------ имя локации

        private void UpdateLocationLabel()
        {
            if (locationLabel == null)
            {
                // Под HUD: прячется вместе с ним (главное меню, инвентарь, пауза — CanvasGroup HUD).
                var hud = FindAnyObjectByType<Hud>();
                if (hud == null)
                    return;
                locationLabel = UiFactory.Text(hud.transform, "DebugLocation", "", 40, TextAnchor.UpperCenter, Color.white);
                UiFactory.Bold(locationLabel);
                UiFactory.Outline(locationLabel);
                var rect = locationLabel.rectTransform;
                rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 1f);
                rect.pivot = new Vector2(0.5f, 1f);
                rect.anchoredPosition = new Vector2(0f, -14f);
                rect.sizeDelta = new Vector2(900f, 44f);
            }

            var text = region != null ? names.Region(region) : "—";
            if (locationLabel.text != text)
                locationLabel.text = text;
        }

        // ------------------------------------------------------------------ имена костров

        private void UpdateBonfireLabels(Vector3 playerPosition)
        {
            foreach (var (id, position) in bonfires)
            {
                var near = (position - playerPosition).sqrMagnitude < BonfireLabelDistance * BonfireLabelDistance;
                bonfireLabels.TryGetValue(id, out var label);
                if (!near)
                {
                    if (label.rect != null && label.rect.gameObject.activeSelf)
                        label.rect.gameObject.SetActive(false);
                    continue;
                }

                if (label.rect == null)
                {
                    var rect = WorldUiLayer.Create("BonfireName_" + id);
                    rect.sizeDelta = new Vector2(600f, 40f);
                    var text = UiFactory.Text(rect, "Text", names.Bonfire(id), 30, TextAnchor.MiddleCenter, new Color(1f, 0.82f, 0.55f));
                    UiFactory.Outline(text);
                    UiFactory.Stretch(text.rectTransform);
                    label = (rect, text);
                    bonfireLabels[id] = label;
                }

                var visible = WorldUiLayer.Place(label.rect, position + Vector3.up * BonfireLabelHeight, 0.01f);
                if (label.rect.gameObject.activeSelf != visible)
                    label.rect.gameObject.SetActive(visible);
            }
        }

        // ------------------------------------------------------------------ карта (M)

        /// <param name="tab">Открыта вкладкой экрана инвентаря.</param>
        public void SetMapOpen(bool open, bool tab = false)
        {
            MapOpen = open;
            tabMode = open && tab;
            if (open && mapCanvas == null)
                BuildMap();
            if (mapCanvas != null)
                mapCanvas.gameObject.SetActive(open);
            // Вкладкой инвентаря — подложка плотнее: сетка предметов за картой не мешает.
            if (mapDim != null)
                mapDim.color = new Color(0f, 0f, 0f, tabMode ? 0.97f : 0.82f);
        }

        private void BuildMap()
        {
            var go = new GameObject("DebugWorldMap", typeof(RectTransform));
            mapCanvas = go.AddComponent<Canvas>();
            mapCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            mapCanvas.sortingOrder = MapSortingOrder;
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 1f;

            var dim = UiFactory.Image(go.transform, "Dim", new Color(0f, 0f, 0f, 0.82f), Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero);
            UiFactory.Stretch(dim.rectTransform);
            dim.raycastTarget = false;
            mapDim = dim;

            // Рамка карты: по высоте 960 единиц, ширина — по пропорции мира (север вверху).
            var height = 960f;
            var width = height * map.Width / map.Depth;
            if (width > 1700f)
            {
                width = 1700f;
                height = width * map.Depth / map.Width;
            }

            mapFrame = UiFactory.Rect(go.transform, "Frame", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 10f), new Vector2(width, height));
            var mask = mapFrame.gameObject.AddComponent<RectMask2D>();
            mask.padding = Vector4.zero;
            mapImage = new GameObject("Map", typeof(RectTransform)).AddComponent<RawImage>();
            mapImage.rectTransform.SetParent(mapFrame, false);
            UiFactory.Stretch(mapImage.rectTransform);
            mapImage.raycastTarget = false;
            mapImage.texture = EnsureMapTexture();

            foreach (var (id, center) in RegionCenters())
            {
                var t = UiFactory.Text(mapFrame, "Region_" + id, names.Region(id), 26, TextAnchor.MiddleCenter, Color.white);
                UiFactory.Outline(t);
                UiFactory.Bold(t);
                t.rectTransform.sizeDelta = new Vector2(300f, 34f);
                mapMarkers.Add((t.rectTransform, center));
            }

            foreach (var (id, position) in bonfires)
            {
                var dot = UiFactory.Image(mapFrame, "Bonfire_" + id, BonfireColor, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(10f, 10f));
                dot.raycastTarget = false;
                dot.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f);
                mapMarkers.Add((dot.rectTransform, new Vector2(position.x, position.z)));
                var t = UiFactory.Text(mapFrame, "BonfireName_" + id, names.Bonfire(id), 15, TextAnchor.MiddleLeft, new Color(1f, 0.85f, 0.6f));
                UiFactory.Outline(t);
                t.rectTransform.pivot = new Vector2(0f, 0.5f);
                t.rectTransform.sizeDelta = new Vector2(260f, 20f);
                mapMarkers.Add((t.rectTransform, new Vector2(position.x + 3f, position.z)));
            }

            // Игрок: ромб и «нос» по направлению взгляда (весь маркер поворачивается).
            playerMarker = UiFactory.Rect(mapFrame, "Player", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(16f, 16f));
            var body = UiFactory.Image(playerMarker, "Body", new Color(0.3f, 1f, 0.45f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(13f, 13f));
            body.raycastTarget = false;
            body.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f);
            var nose = UiFactory.Image(playerMarker, "Nose", new Color(0.3f, 1f, 0.45f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0f), new Vector2(0f, 4f), new Vector2(4f, 16f));
            nose.raycastTarget = false;

            mapInfo = UiFactory.Text(go.transform, "Info", "", 22, TextAnchor.LowerCenter, UiFactory.TextColor);
            UiFactory.Outline(mapInfo);
            var info = mapInfo.rectTransform;
            info.anchorMin = info.anchorMax = new Vector2(0.5f, 0f);
            info.pivot = new Vector2(0.5f, 0f);
            info.anchoredPosition = new Vector2(0f, 12f);
            info.sizeDelta = new Vector2(1800f, 60f);
        }

        private Texture2D BuildTexture()
        {
            var w = map.Width;
            var d = map.Depth;
            var pixels = new Color32[w * d];
            var span = Mathf.Max(1f, map.MaxTop - map.MinTop);
            for (int z = 0; z < d; z++)
            for (int x = 0; x < w; x++)
            {
                var wx = map.MinX + x;
                var wz = map.MinZ + z;
                var top = map.TopAt(wx, wz);
                Color c;
                if (top == WorldMap.Empty)
                {
                    c = WaterColor;
                }
                else
                {
                    c = Color.Lerp(LowColor, HighColor, (top - map.MinTop) / span);
                    var colorId = map.ColorAt(wx, wz);
                    if (colorId != null && palette != null)
                        c = Color.Lerp(c, palette.Get(colorId), 0.8f);
                    // Свет с северо-запада: склон к нему светлее, от него — темнее; обрывы читаются.
                    var west = map.TopAt(wx - 1, wz);
                    var north = map.TopAt(wx, wz + 1);
                    var slope = (west == WorldMap.Empty ? 0 : top - west) + (north == WorldMap.Empty ? 0 : top - north);
                    c *= Mathf.Clamp(1f + slope * 0.06f, 0.6f, 1.3f);
                    // Граница локаций — тёмная линия.
                    var here = map.RegionAt(wx, wz);
                    var east = map.RegionAt(wx + 1, wz);
                    var south = map.RegionAt(wx, wz - 1);
                    if ((east != null && east != here) || (south != null && south != here))
                        c = BorderColor;
                    c.a = 1f;
                }

                pixels[z * w + x] = c;
            }

            var tex = new Texture2D(w, d, TextureFormat.RGBA32, false) { name = "DebugWorldMap", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            tex.SetPixels32(pixels);
            tex.Apply(false, false);
            return tex;
        }

        private IEnumerable<(string id, Vector2 center)> RegionCenters()
        {
            var sums = new Dictionary<string, (double x, double z, int n)>();
            for (int z = 0; z < map.Depth; z += 2)
            for (int x = 0; x < map.Width; x += 2)
            {
                var r = map.RegionAt(map.MinX + x, map.MinZ + z);
                if (r == null)
                    continue;
                sums.TryGetValue(r, out var s);
                sums[r] = (s.x + map.MinX + x, s.z + map.MinZ + z, s.n + 1);
            }

            foreach (var kv in sums)
                yield return (kv.Key, new Vector2((float)(kv.Value.x / kv.Value.n), (float)(kv.Value.z / kv.Value.n)));
        }

        private void UpdateMap(Vector3 p)
        {
            var scroll = Mouse.current != null ? Mouse.current.scroll.ReadValue().y : 0f;
            if (scroll > 0.01f)
                zoom = Mathf.Min(MaxZoom, zoom * 1.25f);
            else if (scroll < -0.01f)
                zoom = Mathf.Max(1f, zoom / 1.25f);
            // Геймпад: правый стик вверх/вниз — плавный масштаб.
            var stick = Gamepad.current != null ? Gamepad.current.rightStick.ReadValue().y : 0f;
            if (Mathf.Abs(stick) > 0.3f)
                zoom = Mathf.Clamp(zoom * Mathf.Pow(3f, stick * Time.unscaledDeltaTime), 1f, MaxZoom);

            // Видимая часть карты: при приближении — вокруг игрока, не выходя за края.
            var uw = 1f / zoom;
            var u0 = Mathf.Clamp((p.x - map.MinX) / map.Width - uw * 0.5f, 0f, 1f - uw);
            var v0 = Mathf.Clamp((p.z - map.MinZ) / map.Depth - uw * 0.5f, 0f, 1f - uw);
            var uv = new Rect(u0, v0, uw, uw);
            mapImage.uvRect = uv;

            var size = mapFrame.rect.size;
            Vector2 ToFrame(Vector2 cell) =>
                new Vector2(((cell.x - map.MinX) / map.Width - uv.x) / uv.width - 0.5f, ((cell.y - map.MinZ) / map.Depth - uv.y) / uv.height - 0.5f) * size;

            foreach (var (rect, cell) in mapMarkers)
                rect.anchoredPosition = ToFrame(cell);
            playerMarker.anchoredPosition = ToFrame(new Vector2(p.x, p.z));
            var forward = playerController != null ? playerController.Forward : player.forward;
            playerMarker.localRotation = Quaternion.Euler(0f, 0f, -Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg);

            var line = $"Игрок: x {p.x:F1}  y {p.y:F1}  z {p.z:F1}  ·  {(region != null ? names.Region(region) : "—")}";
            // Клетка под курсором: экран → рамка карты → клетка мира.
            if (Mouse.current != null && Cursor.lockState != CursorLockMode.Locked &&
                RectTransformUtility.ScreenPointToLocalPointInRectangle(mapFrame, Mouse.current.position.ReadValue(), null, out var local))
            {
                var n = local / size + new Vector2(0.5f, 0.5f);
                if (n.x >= 0f && n.y >= 0f && n.x <= 1f && n.y <= 1f)
                {
                    var cx = Mathf.FloorToInt(map.MinX + (uv.x + n.x * uv.width) * map.Width);
                    var cz = Mathf.FloorToInt(map.MinZ + (uv.y + n.y * uv.height) * map.Depth);
                    var top = map.TopAt(cx, cz);
                    var r = map.RegionAt(cx, cz);
                    line += $"\nКурсор: клетка {cx}, {cz}" + (top == WorldMap.Empty ? "  · пусто" : $"  · верх {top}  · {names.Region(r) ?? "—"}");
                }
            }

            line += tabMode
                ? $"\nLB/RB (Q/E) — вкладки, B/Esc — закрыть, колесо или правый стик — масштаб ×{zoom:0.#}"
                : $"\nM — закрыть, колесо или правый стик — масштаб ×{zoom:0.#}";
            if (mapInfo.text != line)
                mapInfo.text = line;
        }
    }
}
