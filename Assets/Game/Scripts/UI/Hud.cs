using System;
using System.Collections.Generic;
using ColorsAction.Inventory;
using ColorsAction.Localization;
using GameCore.DI;
using GameCore.Events;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ColorsAction.Unity
{
    /// <summary>
    /// HUD (макет Tools/UI/ref_hud.png, спрайты Art/UI/Atlas): слева вверху — здоровье (рамка с ромбом и цифрами) и
    /// выносливость под ним, слева внизу — крестовина предметов 1–4, справа внизу — опыт на плашке с кубиками
    /// (только несколько секунд после получения опыта); справа вверху — активное оружие в медальоне
    /// (подпись — кнопка колеса оружия), без оружия медальона нет;
    /// подсказка взаимодействия, всплывающие сообщения и цифры урона.
    /// Вёрстка — префаб Resources/UI/Hud (Canvas + CanvasScaler 1920×1080), его создаёт <see cref="GameBootstrap"/>.
    /// Ширина полос берётся из префаба (размер Fill/Lag при полном значении).
    /// </summary>
    public sealed class Hud : GameBehaviour
    {
        [SerializeField] private PlayerInteractor interactor;
        [SerializeField] private ItemIcons icons;

        [Header("Здоровье и выносливость")]
        [SerializeField] private Image healthFill;
        [SerializeField] private Image healthLag;
        [SerializeField] private TMP_Text healthText;
        [SerializeField] private Image staminaFill;
        [SerializeField] private Image staminaLag;

        [Header("Тексты")]
        [SerializeField] private TMP_Text xpText;
        [Tooltip("Плашка опыта: видна всегда.")]
        [SerializeField] private CanvasGroup experienceGroup;
        [SerializeField] private TMP_Text prompt;
        [SerializeField] private TMP_Text toast;
        [Tooltip("Старая строка схемы управления (схемы А/Б больше нет): прячется, если осталась в префабе.")]
        [SerializeField] private TMP_Text schemeLabel;

        [Header("Оружие и предметы")]
        [SerializeField] private HudItemSlot primaryWeapon;
        [SerializeField] private HudItemSlot secondaryWeapon;
        [Tooltip("Крестовина предметов 1–4: видна, только когда есть предметы.")]
        [SerializeField] private GameObject quickCross;
        [SerializeField] private HudItemSlot[] quick = new HudItemSlot[4];
        [Tooltip("Размер крестовины геймпада в центре блока предметов (видна при игре с геймпада вместо цифр 1–4).")]
        [SerializeField] private float dpadSize = 70f;

        [Header("Цифры урона")]
        [SerializeField] private RectTransform numbersRoot;
        [SerializeField] private TMP_Text damageNumberPrefab;
        [SerializeField] private int damageFontSize = 34;
        [SerializeField] private int bigDamageFontSize = 46;
        [SerializeField] private int weakDamageFontSize = 26;
        [SerializeField] private Color weakDamageColor = new Color(0.62f, 0.63f, 0.66f);

        /// <summary>Иконки предметов (их берёт и колесо оружия).</summary>
        public ItemIcons Icons => icons;

        private GameSession session;
        private GameInput input;
        private InputGlyphs glyphs;
        private Strings strings;
        private PromptLine promptLine;
        private PromptLine toastLine;
        private CanvasGroup hintGroup;
        private PromptLine hintLine;
        private HintMarker hintShown;
        private GameCore.Fsm.StateMachine fsm;
        private Palette palette;
        private IEventBus events;
        private readonly List<IDisposable> subscriptions = new List<IDisposable>();

        private bool started;
        private float healthWidth;
        private float healthHeight;
        private float staminaWidth;
        private float staminaHeight;
        private float toastTimer;
        private readonly List<FloatingNumber> numbers = new List<FloatingNumber>();
        private float staminaShown = 1f;
        private float healthShown = 1f;
        private float healthShake;

        protected override void OnConstruct(IResolver resolver)
        {
            session = resolver.Resolve<GameSession>();
            input = resolver.Resolve<GameInput>();
            glyphs = resolver.Resolve<InputGlyphs>();
            strings = resolver.Resolve<Strings>();
            palette = resolver.Resolve<Palette>();
            events = resolver.Resolve<IEventBus>();
            resolver.TryResolve(out fsm);
        }

        private void Start()
        {
            if (session == null)
                return;
            if (interactor == null)
                interactor = FindAnyObjectByType<PlayerInteractor>();

            var hp = healthFill.rectTransform.sizeDelta;
            healthWidth = hp.x;
            healthHeight = hp.y;
            var st = staminaFill.rectTransform.sizeDelta;
            staminaWidth = st.x;
            staminaHeight = st.y;
            toast.text = string.Empty;
            // Тексты с кнопками ({action:id}) рисуют строки подсказок поверх прежних Text префаба.
            promptLine = PromptLine.Replace(prompt, glyphs);
            toastLine = PromptLine.Replace(toast, glyphs);
            BuildHintBanner();
            if (schemeLabel != null)
                schemeLabel.gameObject.SetActive(false);
            BuildPreviousWeapon();
            started = true;

            subscriptions.Add(events.Subscribe<ItemPickedUp>(e =>
            {
                // Лечилка сразу встаёт в быстрый слот 1 (подсказка на полу про неё) — сообщение «в инвентаре» не нужно.
                if (e.Item.Config.Heal == null)
                    ShowToast(strings.Format(e.Item.Config.IsWeapon ? "toast.weaponPicked" : "toast.itemPicked", e.Item.Config.Name));
            }));
            subscriptions.Add(events.Subscribe<InventoryFull>(_ => ShowToast(strings.Get("toast.inventoryFull"))));
            subscriptions.Add(events.Subscribe<ResourcesGained>(e =>
                ShowToast(strings.Format("toast.resources", ColorsAction.UI.BonfireScreenViewModel.ResourceIcon(e.Item.Id), e.Count, e.Total))));
            subscriptions.Add(events.Subscribe<DamageDealt>(OnDamage));
            subscriptions.Add(events.Subscribe<QuickItemUsed>(OnQuickItemUsed));
            subscriptions.Add(session.Vitals.Health.Current.Subscribe(_ => healthShake = 0.35f, false));
            // Плашка опыта видна всегда (раньше — только несколько секунд после прибавки).
            if (experienceGroup != null)
                experienceGroup.alpha = 1f;
            session.Inventory.Changed += RefreshHands;
            RefreshHands();
        }

        private void OnDestroy()
        {
            foreach (var s in subscriptions)
                s.Dispose();
            subscriptions.Clear();
            if (session != null)
                session.Inventory.Changed -= RefreshHands;
        }

        [Tooltip("Размер кружка предыдущего оружия относительно медальона текущего.")]
        [SerializeField] private float previousWeaponScale = 0.52f;
        [Tooltip("Центр кружка предыдущего оружия в долях медальона текущего от его правого верхнего угла (x вправо, y вниз).")]
        [SerializeField] private Vector2 previousWeaponOffset = new Vector2(0.06f, 0.92f);
        [Tooltip("Рамка кружка предыдущего оружия: та же, что у медальона, с ободом вдвое толще (WeaponCircleSmall) — после уменьшения обод на экране почти как у медальона.")]
        [SerializeField] private Sprite previousWeaponFrame;
        [Tooltip("Иконка в кружке предыдущего оружия относительно иконки медальона (обод толще — середина меньше).")]
        [SerializeField] private float previousWeaponIconScale = 0.82f;

        private HudItemSlot previousWeapon;

        /// <summary>Кружок предыдущего оружия — уменьшенная копия медальона текущего, без подписи кнопки, у его правого нижнего края, слоем под ним.</summary>
        private void BuildPreviousWeapon()
        {
            if (primaryWeapon == null || previousWeapon != null)
                return;
            var source = (RectTransform)primaryWeapon.transform;
            previousWeapon = Instantiate(primaryWeapon, source.parent, false);
            previousWeapon.name = "PreviousWeapon";
            // Под медальоном текущего (раньше по порядку отрисовки): его край заходит на кружок.
            previousWeapon.transform.SetSiblingIndex(source.GetSiblingIndex());
            previousWeapon.SetKeyVisible(false);
            var rect = (RectTransform)previousWeapon.transform;
            var size = source.rect.size;
            // Угол медальона (пивот (1,1)) → центр кружка.
            var corner = source.anchoredPosition + new Vector2((1f - source.pivot.x) * size.x, (1f - source.pivot.y) * size.y);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = corner + new Vector2(-previousWeaponOffset.x * size.x, -previousWeaponOffset.y * size.y);
            rect.localScale = Vector3.one * previousWeaponScale;
            if (previousWeaponFrame != null && previousWeapon.TryGetComponent<Image>(out var frame))
                frame.sprite = previousWeaponFrame;
            var icon = previousWeapon.transform.Find("Icon");
            if (icon != null)
                icon.localScale = Vector3.one * previousWeaponIconScale;
        }

        /// <summary>Кружок предыдущего оружия (для автотестов): id оружия в нём, null — скрыт.</summary>
        public string PreviousWeaponShown =>
            previousWeapon != null && previousWeapon.gameObject.activeInHierarchy ? session.Inventory.Previous?.Id : null;

        /// <summary>Кружок предыдущего оружия (для скриншотов автотестов).</summary>
        public RectTransform PreviousWeaponRect => previousWeapon != null ? (RectTransform)previousWeapon.transform : null;

        private void ShowToast(string text)
        {
            toastLine.SetText(text);
            toastLine.Alpha = 1f;
            toastTimer = 3f;
        }

        private void RefreshHands()
        {
            RefreshQuick();
            // Активное оружие — один кружок справа вверху (без оружия прячется); второго кружка рук больше нет.
            var item = session.Inventory.Active;
            if (primaryWeapon != null)
                primaryWeapon.Set(item, item != null ? palette.Get(item.Config.Color) : palette.Get("none"), icons);
            // Предыдущее оружие (короткое нажатие кнопки колеса) — маленький кружок справа снизу от текущего.
            var previous = item != null ? session.Inventory.Previous : null;
            if (previousWeapon != null)
                previousWeapon.Set(previous, previous != null ? palette.Get(previous.Config.Color) : palette.Get("none"), icons);
            if (secondaryWeapon != null)
                secondaryWeapon.gameObject.SetActive(false);
        }

        private void Update()
        {
            // session == null — после перекомпиляции во время игры зависимости не восстанавливаются.
            if (!started || session == null)
                return;
            var dt = Time.unscaledDeltaTime;

            // Здоровье: заполнение сразу, светлый "хвост" догоняет; при уроне полоса дрожит.
            var health = session.Vitals.Health;
            var hp = health.Fraction;
            SetBar(healthFill, healthWidth, healthHeight, hp);
            healthShown = hp > healthShown ? hp : Mathf.MoveTowards(healthShown, hp, dt * 0.5f);
            SetBar(healthLag, healthWidth, healthHeight, healthShown);
            healthText.text = $"{Mathf.CeilToInt(health.Current.Value)} / {Mathf.RoundToInt(health.Max)}";
            if (healthShake > 0f)
            {
                healthShake -= dt;
                var k = Mathf.Clamp01(healthShake / 0.35f);
                // Сдвиг — целыми пикселями экрана: дробный сдвиг при билинейной выборке размывает рамку и заливку.
                var pixel = Mathf.Max(0.0001f, healthFill.canvas.scaleFactor);
                var shift = Mathf.Round(UnityEngine.Random.Range(-3f, 3f) * k * pixel) / pixel;
                healthFill.transform.parent.localPosition = BarHome + new Vector3(shift, 0f, 0f);
            }

            // Выносливость.
            var fraction = session.Stamina.Fraction;
            SetBar(staminaFill, staminaWidth, staminaHeight, fraction);
            staminaShown = fraction > staminaShown ? fraction : Mathf.MoveTowards(staminaShown, fraction, dt * 0.6f);
            SetBar(staminaLag, staminaWidth, staminaHeight, staminaShown);

            xpText.text = strings.Format("hud.experience", session.Experience.Value);

            UpdateQuickCrossMode();
            // Альтернативная схема геймпада: активный слот крестовины — в зелёной рамке.
            var altSlots = input.UsingGamepad && input.AltPadScheme;
            for (int i = 0; i < quick.Length; i++)
                if (quick[i] != null)
                {
                    quick[i].SetActiveFrame(altSlots && i == input.ActiveQuickSlot);
                    // «Тип 3» на геймпаде: слотов два (D-pad вверх и вниз), боковые скрыты — их стрелки крутят камеру.
                    var shown = !input.UsingGamepad || input.PadQuickSlot(i);
                    if (quick[i].gameObject.activeSelf != shown)
                        quick[i].gameObject.SetActive(shown);
                }

            // Подпись кружка — кнопка колеса: им оружие и меняется.
            if (primaryWeapon != null)
                primaryWeapon.SetKeyPrompt("{action:wheel}", glyphs);

            var target = interactor != null ? interactor.Target : null;
            promptLine.SetText(target == null ? string.Empty
                : interactor.TargetUsable ? strings.Format("hud.interact", strings.Get(target.Prompt))
                : strings.Get(target.BlockedPrompt));

            UpdateHintBanner(dt);

            if (toastTimer > 0f)
            {
                toastTimer -= dt;
                toastLine.Alpha = Mathf.Clamp01(toastTimer / 0.5f);
            }

            UpdateNumbers(dt);
        }

        /// <summary>
        /// Плашка подсказки внизу экрана: текст самой близкой подсказки на полу (<see cref="HintMarker"/>) на тёмной
        /// подложке, как у меню костра, — читается и на белом полу днём, и ночью. Живёт в Canvas HUD, поэтому прячется
        /// вместе с ним в меню.
        /// </summary>
        private void BuildHintBanner()
        {
            var parent = prompt.transform.parent;
            var panel = UiFactory.Image(parent, "HintBanner", UiFactory.PanelColor, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 36f), new Vector2(200f, 60f));
            UiSprites.Apply(panel, UiSprites.Rounded, true);
            panel.raycastTarget = false;
            var layout = panel.gameObject.AddComponent<HorizontalLayoutGroup>();
            layout.padding = new RectOffset(30, 30, 14, 14);
            layout.childAlignment = TextAnchor.MiddleCenter;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = false;
            var fitter = panel.gameObject.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            hintGroup = panel.gameObject.AddComponent<CanvasGroup>();
            hintGroup.blocksRaycasts = false;
            hintGroup.interactable = false;
            hintGroup.alpha = 0f;

            var style = PromptStyle.From(prompt);
            style.FontSize = 30;
            style.TextColor = UiFactory.TextColor;
            style.Alignment = TextAnchor.MiddleCenter;
            style.PadColor = new Color(0.32f, 0.32f, 0.36f, 1f);
            style.Material = null;
            hintLine = PromptLine.Create(panel.transform, "Text", new Vector2(200f, 40f), style, glyphs);
        }

        private void UpdateHintBanner(float dt)
        {
            var hint = HintMarker.Strongest();
            if (hint != null)
                hintShown = hint;
            if (hintShown != null)
                hintLine.SetText(hintShown.Text);
            // Подсказка уходит — плашка гаснет с той же скоростью; другая подсказка рядом — просто меняется текст.
            // В паузе, инвентаре, у костра и при открытом колесе оружия (там внизу свой блок) подсказок не видно.
            var playing = (fsm == null || fsm.Current is ColorsAction.States.PlayState) && !WeaponWheel.IsOpen;
            var target = hint != null && playing ? hint.Weight : 0f;
            hintGroup.alpha = Mathf.MoveTowards(hintGroup.alpha, target, dt * 4f);
        }

        /// <summary>
        /// Заполнение полосы: у Filled-картинки (новый HUD из атласа) — fillAmount, у старой плашки — ширина.
        /// </summary>
        private static void SetBar(Image bar, float width, float height, float fraction)
        {
            fraction = Mathf.Clamp01(fraction);
            if (bar.type == Image.Type.Filled)
                bar.fillAmount = fraction;
            else
                bar.rectTransform.sizeDelta = new Vector2(Mathf.Max(0f, width * fraction), height);
            bar.enabled = fraction > 0.001f;
        }

        private void LateUpdate()
        {
            // Дрожание кончилось — полоса точно на месте (без плавного дотягивания дробными пикселями).
            if (started && healthFill != null && healthShake <= 0f)
                healthFill.transform.parent.localPosition = BarHome;
        }

        private Vector3 barHome;
        private bool barHomeSet;

        private Vector3 BarHome
        {
            get
            {
                if (!barHomeSet && healthFill != null)
                {
                    barHome = healthFill.transform.parent.localPosition;
                    barHomeSet = true;
                }

                return barHome;
            }
        }

        private Image quickDpad;
        private bool? quickForGamepad;
        private string quickFamily;

        /// <summary>
        /// Геймпад — в центре крестовины предметов рисуется D-pad, цифры 1–4 на слотах прячутся; клавиатура — цифры.
        /// </summary>
        private void UpdateQuickCrossMode()
        {
            if (quickCross == null)
                return;
            var pad = input.UsingGamepad;
            // Смена Xbox ↔ PlayStation без клавиатуры между ними — тоже перерисовать крестовину.
            var family = pad ? input.GamepadFamily : null;
            if (quickForGamepad == pad && quickFamily == family)
                return;
            quickForGamepad = pad;
            quickFamily = family;
            if (quickDpad == null && glyphs.Dpad != null)
            {
                quickDpad = UiFactory.Image(quickCross.transform, "Dpad", Color.white, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                    Vector2.zero, new Vector2(dpadSize, dpadSize));
                quickDpad.sprite = glyphs.Dpad;
                quickDpad.preserveAspect = true;
                quickDpad.raycastTarget = false;
            }

            if (quickDpad != null)
            {
                // Крестовина под семейство геймпада (Xbox / PlayStation) — на каждом переключении на геймпад.
                if (pad && glyphs.Dpad != null)
                    quickDpad.sprite = glyphs.Dpad;
                quickDpad.gameObject.SetActive(pad);
            }
            foreach (var slot in quick)
                if (slot != null)
                    slot.SetKeyVisible(!pad);
        }

        private void RefreshQuick()
        {
            if (quickCross == null)
                return;
            var inv = session.Inventory;
            var any = false;
            for (int i = 0; i < quick.Length; i++)
            {
                var item = i < inv.QuickCount ? inv.Get(SlotRef.Quick(i)) : null;
                any |= item != null;
                if (quick[i] != null)
                    quick[i].Set(item, item != null ? palette.Get(item.Config.Color) : Color.clear, icons);
            }

            quickCross.SetActive(any);
        }

        // ------------------------------------------------------------------ цифры урона

        private PlayerController healTarget;

        /// <summary>Быстрый слот: лечилка — зелёная цифра «+N» над игроком; пустая — подсказка про костёр.</summary>
        private void OnQuickItemUsed(QuickItemUsed e)
        {
            switch (e.Result)
            {
                case QuickUseResult.Empty:
                    ShowToast($"{e.Item.Config.Name}: заряды кончились  ·  отдохните у костра");
                    return;
                case QuickUseResult.NotNeeded:
                    ShowToast("Здоровье и так полное");
                    return;
                case QuickUseResult.Healed:
                    break;
                default:
                    return;
            }

            if (damageNumberPrefab == null || numbersRoot == null)
                return;
            if (healTarget == null)
                healTarget = FindAnyObjectByType<PlayerController>();
            if (healTarget == null)
                return;
            var text = TakeNumber();
            text.text = "+" + Mathf.RoundToInt(e.Healed);
            text.fontSize = bigDamageFontSize;
            text.color = new Color(0.45f, 0.95f, 0.5f);
            text.raycastTarget = false;
            numbers.Add(new FloatingNumber { Text = text, World = healTarget.transform.position + Vector3.up * 1.1f, Time = 0f });
        }

        private void OnDamage(DamageDealt e)
        {
            if (damageNumberPrefab == null || numbersRoot == null)
                return;
            // Цвет по кругу: слабый удар — мелкая серая цифра, через один — цифра цвета оружия,
            // антипод — крупная цифра с «!».
            var effect = e.ToPlayer ? ColorsAction.Combat.ColorEffect.Neutral : e.Effect;
            var color = e.ToPlayer ? new Color(1f, 0.35f, 0.3f)
                : effect == ColorsAction.Combat.ColorEffect.Weak ? weakDamageColor
                : e.ColorBonus ? Color.Lerp(e.Color, Color.white, 0.25f)
                : UiFactory.TextColor;
            var text = TakeNumber();
            text.text = Mathf.RoundToInt(e.Amount).ToString();
            text.fontSize = effect == ColorsAction.Combat.ColorEffect.Antipode || e.ToPlayer ? bigDamageFontSize
                : effect == ColorsAction.Combat.ColorEffect.Weak ? weakDamageFontSize
                : damageFontSize;
            text.color = color;
            text.raycastTarget = false;
            if (effect == ColorsAction.Combat.ColorEffect.Antipode)
                text.text += "!";
            numbers.Add(new FloatingNumber
            {
                Text = text,
                World = e.Position + new Vector3(UnityEngine.Random.Range(-0.25f, 0.25f), 0f, UnityEngine.Random.Range(-0.25f, 0.25f)),
                Time = 0f
            });
        }

        private void UpdateNumbers(float dt)
        {
            var cam = Camera.main;
            for (int i = numbers.Count - 1; i >= 0; i--)
            {
                var n = numbers[i];
                n.Time += dt;
                const float life = 0.9f;
                if (n.Time >= life || cam == null)
                {
                    ReturnNumber(n.Text);
                    numbers.RemoveAt(i);
                    continue;
                }

                var world = n.World + Vector3.up * (n.Time * 1.2f);
                var screen = cam.WorldToScreenPoint(CurvedWorld.Bend(world));
                n.Text.enabled = screen.z > 0;
                RectTransformUtility.ScreenPointToLocalPointInRectangle(numbersRoot, screen, null, out var local);
                // Точка относительно пивота контейнера: якорь цифры совпадает с пивотом.
                n.Text.rectTransform.anchorMin = n.Text.rectTransform.anchorMax = numbersRoot.pivot;
                n.Text.rectTransform.anchoredPosition = local;
                var pop = n.Time < 0.1f ? 1f + (0.1f - n.Time) * 4f : 1f;
                n.Text.rectTransform.localScale = Vector3.one * pop;
                var c = n.Text.color;
                c.a = Mathf.Clamp01((life - n.Time) / 0.3f);
                n.Text.color = c;
                numbers[i] = n;
            }
        }

        // Пул цифр урона: без Instantiate/Destroy на каждый удар (в мобильном вебе это рывки GC и пересборка канваса).
        private readonly Stack<TMP_Text> numberPool = new Stack<TMP_Text>();

        private TMP_Text TakeNumber()
        {
            var text = numberPool.Count > 0 ? numberPool.Pop() : Instantiate(damageNumberPrefab, numbersRoot, false);
            text.gameObject.SetActive(true);
            text.enabled = true;
            text.rectTransform.localScale = Vector3.one;
            return text;
        }

        private void ReturnNumber(TMP_Text text)
        {
            if (text == null)
                return;
            text.gameObject.SetActive(false);
            numberPool.Push(text);
        }

        private struct FloatingNumber
        {
            public TMP_Text Text;
            public Vector3 World;
            public float Time;
        }
    }
}
