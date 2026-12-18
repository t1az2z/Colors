using System.Collections.Generic;
using ColorsAction.Progression;
using ColorsAction.UI;
using GameCore.DI;
using GameCore.Unity;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Вкладка «Путешествие» меню костра (<see cref="BonfireTravelViewModel"/>): слева зажжённые костры по локациям,
    /// справа карта мира сверху (картинка <see cref="WorldDebugView"/>, пока она есть только в редакторе и dev-сборке)
    /// с отметками костров. Геймпад: D-pad/стик — выбор, A — перенестись, B или LB/RB — к улучшениям.
    /// Мышь: наведение — выбор, щелчок — перенестись; Esc / Q / E — к улучшениям. Строится кодом.
    /// </summary>
    public sealed class BonfireTravelView : MonoBehaviour
    {
        private const float RowHeight = 50f;
        private const float HeaderHeight = 44f;
        private const float ListWidth = 520f;
        private const float ListHeight = 540f;
        private const float MapSize = 560f;

        private static readonly Color TitleColor = new Color(1f, 0.7f, 0.35f);
        private static readonly Color RowColor = new Color(0.2f, 0.2f, 0.23f, 0.95f);
        private static readonly Color RowSelected = new Color(0.42f, 0.3f, 0.17f, 0.98f);
        private static readonly Color RegionColor = new Color(0.78f, 0.74f, 0.9f);
        private static readonly Color MarkerColor = new Color(1f, 0.55f, 0.15f);
        private static readonly Color HereColor = new Color(0.3f, 1f, 0.45f);

        private BonfireTravelViewModel vm;
        private GameInput input;
        private InputGlyphs glyphs;
        private PromptLine helpLine;
        private PromptLine tabLine;
        private TMP_Text message;
        private RectTransform listContent;
        private readonly List<(Image back, Outline outline, RectTransform rect)> rows = new List<(Image, Outline, RectTransform)>();
        private readonly List<RectTransform> markers = new List<RectTransform>();
        private Vector2 navHeld;
        private float navRepeat;
        private int frames;

        /// <summary>Отметки костров на карте есть (карта мира построена).</summary>
        public bool HasMap => markers.Count > 0;

        public static GameObject Create(Transform parent, BonfireTravelViewModel vm, IResolver resolver)
        {
            var view = Build(vm, resolver.Resolve<InputGlyphs>());
            view.transform.SetParent(parent, false);
            view.vm = vm;
            view.input = resolver.Resolve<GameInput>();
            view.glyphs = resolver.Resolve<InputGlyphs>();
            vm.Cursor.Subscribe(_ => view.Refresh()).DisposeWith(view.gameObject);
            vm.Cursor.Subscribe(_ => GameAudio.Play("ui.menu_hover"), false).DisposeWith(view.gameObject);
            vm.Message.Subscribe(t => view.message.text = t).DisposeWith(view.gameObject);
            return view.gameObject;
        }

        // ------------------------------------------------------------------ раскладка

        private static BonfireTravelView Build(BonfireTravelViewModel vm, InputGlyphs glyphs)
        {
            var go = new GameObject("BonfireTravel", typeof(RectTransform));
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 20;
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;
            go.AddComponent<GraphicRaycaster>();
            var view = go.AddComponent<BonfireTravelView>();
            view.vm = vm;

            var dim = UiFactory.Image(go.transform, "Dim", ScreenDim.Color, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            UiFactory.Stretch(dim.rectTransform);
            dim.raycastTarget = true; // мышь не кликает сквозь меню
            ScreenDim.Apply(dim);

            var panel = UiFactory.Image(go.transform, "Panel", UiFactory.PanelColor, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(1240, 780)).rectTransform;
            var content = UiFactory.Rect(panel, "Content", new Vector2(0, 1), new Vector2(0, 1), Vector2.zero, Vector2.zero);

            var title = UiFactory.Text(content, "Title", glyphs.Strings.Get("bonfire.travel.title"), 40, TextAnchor.UpperLeft, TitleColor);
            Place(title.rectTransform, new Vector2(40, -24));
            var tab = UiFactory.Text(content, "Tabs", glyphs.Strings.Get("bonfire.travel.tab"), 24, TextAnchor.UpperRight, UiFactory.MutedText);
            tab.rectTransform.anchorMin = tab.rectTransform.anchorMax = new Vector2(0, 1);
            tab.rectTransform.pivot = new Vector2(1, 1);
            tab.rectTransform.anchoredPosition = new Vector2(1200, -34);
            view.tabLine = PromptLine.Replace(tab, glyphs);

            // Список: окно с маской, внутри сдвигаемое содержимое (курсор всегда в окне).
            var map = WorldDebugView.Current;
            var texture = map != null ? map.EnsureMapTexture() : null;
            var listWidth = texture != null ? ListWidth : 1160f;
            var viewport = UiFactory.Rect(content, "List", new Vector2(0, 1), new Vector2(0, 1), new Vector2(40, -110), new Vector2(listWidth, ListHeight));
            viewport.gameObject.AddComponent<RectMask2D>();
            view.listContent = UiFactory.Rect(viewport, "Content", new Vector2(0, 1), new Vector2(0, 1), Vector2.zero, new Vector2(listWidth, 0));

            var y = 0f;
            for (int i = 0; i < vm.Destinations.Count; i++)
            {
                var d = vm.Destinations[i];
                if (vm.StartsRegion(i))
                {
                    var header = UiFactory.Text(view.listContent, "Region_" + d.Region, d.RegionName, 26, TextAnchor.LowerLeft, RegionColor);
                    UiFactory.Bold(header);
                    Place(header.rectTransform, new Vector2(4, -y));
                    header.rectTransform.sizeDelta = new Vector2(listWidth, HeaderHeight - 6f);
                    y += HeaderHeight;
                }

                var back = UiFactory.Image(view.listContent, "Bonfire_" + d.Id, RowColor, new Vector2(0, 1), new Vector2(0, 1),
                    new Vector2(0, -y), new Vector2(listWidth, RowHeight - 6f));
                back.raycastTarget = true;
                var outline = back.gameObject.AddComponent<Outline>();
                outline.effectColor = new Color(1f, 0.75f, 0.35f, 1f);
                outline.effectDistance = new Vector2(3, -3);
                var label = UiFactory.Text(back.transform, "Name", d.Name, 26, TextAnchor.MiddleLeft, UiFactory.TextColor);
                UiFactory.Stretch(label.rectTransform, 14f);
                if (d.IsCurrent)
                {
                    var here = UiFactory.Text(back.transform, "Here", "вы здесь", 20, TextAnchor.MiddleRight, HereColor);
                    UiFactory.Stretch(here.rectTransform, 14f);
                }

                back.gameObject.AddComponent<BonfireTravelRow>().Init(view, i);
                view.rows.Add((back, outline, back.rectTransform));
                y += RowHeight;
            }

            view.listContent.sizeDelta = new Vector2(listWidth, y);

            if (texture != null)
                view.BuildMap(content, map, texture);

            view.message = UiFactory.Text(content, "Message", "", 24, TextAnchor.UpperLeft, new Color(1f, 0.75f, 0.4f));
            Place(view.message.rectTransform, new Vector2(40, -672));
            var help = UiFactory.Text(content, "Help", "", 20, TextAnchor.UpperLeft, UiFactory.MutedText);
            Place(help.rectTransform, new Vector2(40, -722));
            view.helpLine = PromptLine.Replace(help, glyphs);
            return view;
        }

        /// <summary>Карта мира справа: картинка по пропорции мира, отметки зажжённых костров (клетка = пиксель).</summary>
        private void BuildMap(RectTransform content, WorldDebugView debug, Texture2D texture)
        {
            var world = debug.Map;
            var width = MapSize;
            var height = MapSize * world.Depth / Mathf.Max(1, world.Width);
            if (height > MapSize)
            {
                height = MapSize;
                width = MapSize * world.Width / Mathf.Max(1, world.Depth);
            }

            var area = UiFactory.Rect(content, "MapArea", new Vector2(0, 1), new Vector2(0.5f, 0.5f),
                new Vector2(40 + ListWidth + 40 + MapSize * 0.5f, -110 - ListHeight * 0.5f), new Vector2(width, height));
            var frame = UiFactory.Image(area, "Frame", new Color(0f, 0f, 0f, 0.6f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(width + 8f, height + 8f));
            frame.raycastTarget = false;
            var image = new GameObject("Map", typeof(RectTransform)).AddComponent<RawImage>();
            image.rectTransform.SetParent(area, false);
            UiFactory.Stretch(image.rectTransform);
            image.raycastTarget = false;
            image.texture = texture;

            foreach (var d in vm.Destinations)
                AddMarker(area, world, width, height, d);
        }

        private void AddMarker(RectTransform area, ColorsAction.Level.WorldMap world, float width, float height, TravelDestination d)
        {
            var bonfire = Bonfire.Find(d.Id);
            if (bonfire == null)
            {
                markers.Add(null);
                return;
            }

            var p = bonfire.transform.position;
            var u = (p.x - world.MinX) / Mathf.Max(1, world.Width);
            var v = (p.z - world.MinZ) / Mathf.Max(1, world.Depth);
            var dot = UiFactory.Image(area, "Marker_" + d.Id, d.IsCurrent ? HereColor : MarkerColor, new Vector2(0, 0), new Vector2(0.5f, 0.5f),
                new Vector2(u * width, v * height), new Vector2(12f, 12f));
            dot.raycastTarget = false;
            dot.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f);
            markers.Add(dot.rectTransform);
        }

        private static void Place(RectTransform rect, Vector2 position)
        {
            rect.anchorMin = rect.anchorMax = new Vector2(0, 1);
            rect.pivot = new Vector2(0, 1);
            rect.anchoredPosition = position;
        }

        // ------------------------------------------------------------------ состояние

        private void Refresh()
        {
            if (vm == null || vm.IsDisposed)
                return;
            for (int i = 0; i < rows.Count; i++)
            {
                var selected = i == vm.Cursor.Value;
                rows[i].back.color = selected ? RowSelected : RowColor;
                rows[i].outline.enabled = selected;
            }

            KeepCursorVisible();
        }

        /// <summary>Сдвинуть список так, чтобы строка под курсором была в окне (с заголовком локации над ней).</summary>
        private void KeepCursorVisible()
        {
            var i = vm.Cursor.Value;
            if (i < 0 || i >= rows.Count)
                return;
            var top = -rows[i].rect.anchoredPosition.y - (vm.StartsRegion(i) ? HeaderHeight : 0f);
            var bottom = -rows[i].rect.anchoredPosition.y + RowHeight;
            var offset = listContent.anchoredPosition.y;
            if (top < offset)
                offset = top;
            else if (bottom > offset + ListHeight)
                offset = bottom - ListHeight;
            listContent.anchoredPosition = new Vector2(0f, Mathf.Max(0f, offset));
        }

        private void Update()
        {
            if (vm == null || vm.IsDisposed)
                return;
            helpLine?.SetText(glyphs.Strings.Get(input.UsingGamepad ? "bonfire.travel.help.gamepad" : "bonfire.travel.help.keyboard"));
            tabLine?.SetText(glyphs.Strings.Get("bonfire.travel.tab"));

            // Отметка выбранного костра на карте пульсирует.
            var pulse = 1.35f + 0.35f * Mathf.Sin(Time.unscaledTime * 6f);
            for (int i = 0; i < markers.Count; i++)
                if (markers[i] != null)
                    markers[i].localScale = Vector3.one * (i == vm.Cursor.Value ? pulse : 1f);

            // Кадр открытия: та же кнопка вкладки, что открыла её, не должна сразу закрыть.
            if (frames++ == 0)
                return;

            var nav = input.NavigateVector;
            var dy = Mathf.Abs(nav.y) > 0.5f ? Mathf.Sign(nav.y) : 0f;
            var dir = new Vector2(0f, dy);
            if (dir != Vector2.zero)
            {
                if (dir != navHeld)
                {
                    navHeld = dir;
                    navRepeat = 0.35f;
                    vm.Navigate(-(int)dy);
                }
                else if ((navRepeat -= Time.unscaledDeltaTime) <= 0f)
                {
                    navRepeat = 0.12f;
                    vm.Navigate(-(int)dy);
                }
            }
            else
            {
                navHeld = Vector2.zero;
            }

            if (input.Pressed(GameAction.Submit))
                Go(vm.Confirm());
            else if (input.Pressed(GameAction.Cancel) || input.Pressed(GameAction.TabLeft) || input.Pressed(GameAction.TabRight))
            {
                GameAudio.Play("ui.menu_back");
                vm.Cancel();
            }
        }

        internal void OnHover(int index) => vm?.Hover(index);

        internal void OnClick(int index)
        {
            if (vm != null)
                Go(vm.Select(index));
        }

        private static void Go(bool going) => GameAudio.Play(going ? "ui.menu_select" : "ui.menu_back");
    }
}
