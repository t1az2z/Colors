using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ColorsAction.Unity
{
    /// <summary>Кнопочные действия игры (для чтения через <see cref="GameInput.Pressed"/> / <see cref="GameInput.Held"/>).</summary>
    public enum GameAction
    {
        Run,
        Jump,
        Roll,
        Primary,
        Secondary,
        Interact,
        Inventory,
        Submit,
        Cancel,
        CameraLeft,
        CameraRight,
        LockOn,

        /// <summary>Колесо оружия: TAB / Y (удержание открывает колесо и замедляет время).</summary>
        Wheel,

        /// <summary>Пауза: Esc / Start.</summary>
        Pause,

        /// <summary>Использовать предмет активного слота: X в альтернативной схеме геймпада (в основной кнопки нет).</summary>
        UseItem,

        /// <summary>Вкладки меню (настройки): LB / Q — влево.</summary>
        TabLeft,

        /// <summary>Вкладки меню (настройки): RB / E — вправо.</summary>
        TabRight,

        /// <summary>«Применить» в настройках: X / F.</summary>
        MenuApply,

        /// <summary>
        /// Медленный шаг: Ctrl на удержании (только клавиатура, в обеих схемах). На геймпаде медленный шаг — неполный наклон стика.
        /// </summary>
        SlowWalk
    }

    /// <summary>
    /// Весь ввод игры по GDD: клавиатура+мышь и геймпад. Привязки описаны здесь, в одном месте.
    /// <para>Геймплей (GDD v0.3, раздел 4): WASD/левый стик — ходьба, LShift/L3 — бег, Ctrl (удержание) — медленный шаг, Пробел/A — прыжок, Alt/B — перекат,
    /// ЛКМ/RT — атака активным оружием, ПКМ/LT — блок и парирование этим оружием, TAB/Y — колесо оружия,
    /// F/X — взаимодействие, I/Select — инвентарь, 1–4/D-pad ↑ → ↓ ← — предметы крестовины, СКМ/R3 — фиксация на цели,
    /// мышь/правый стик — вращение камеры (схема А), Q/E и LB/RB — поворот камеры на 90° (схема Б), колесо мыши — зум,
    /// F1 — переключить схему камеры А/Б (только для прототипа).</para>
    /// <para>Интерфейс: стрелки/D-pad/левый стик — навигация, Enter/A — выбрать, Esc/B — назад, Esc/Start — пауза в игре, правый стик — вращать
    /// персонажа в превью инвентаря (<see cref="PreviewStick"/>).</para>
    /// </summary>
    [DefaultExecutionOrder(-1100)]
    public sealed class GameInput : MonoBehaviour
    {
        private InputActionMap player;
        private InputActionMap ui;

        public InputAction Move { get; private set; }
        public InputAction Run { get; private set; }

        /// <summary>Медленный шаг: Ctrl (удержание). Кнопки геймпада нет — медленно идёт неполный наклон стика.</summary>
        public InputAction SlowWalk { get; private set; }
        public InputAction Jump { get; private set; }
        public InputAction Roll { get; private set; }
        public InputAction Primary { get; private set; }
        public InputAction Secondary { get; private set; }
        public InputAction Interact { get; private set; }

        /// <summary>Инвентарь: I / Select (View).</summary>
        public InputAction Inventory { get; private set; }

        /// <summary>Колесо оружия: TAB / Y.</summary>
        public InputAction Wheel { get; private set; }
        public InputAction CameraStick { get; private set; }
        public InputAction CameraLeft { get; private set; }
        public InputAction CameraRight { get; private set; }

        /// <summary>Фиксация на цели: средняя кнопка мыши / R3.</summary>
        public InputAction LockOn { get; private set; }

        /// <summary>
        /// Смена цели при фиксации: правый стик / колесо мыши (и рывок мышью в сторону). Только для подсказок (кнопки под устройство):
        /// само переключение читает <see cref="PlayerLockOn"/> из <see cref="AimStick"/> и мыши.
        /// </summary>
        public InputAction SwitchTarget { get; private set; }

        public InputAction[] QuickItems { get; private set; }

        /// <summary>
        /// Использовать предмет активного слота (<see cref="ActiveQuickSlot"/>): X в альтернативной схеме геймпада.
        /// В основной схеме у действия кнопки нет — предметы крестовины используются сразу.
        /// </summary>
        public InputAction UseItem { get; private set; }

        /// <summary>Альтернативная схема геймпада: D-pad выбирает активный слот, X использует предмет из него. 0..3.</summary>
        public int ActiveQuickSlot { get; set; }

        /// <summary>Схема управления геймпада (настройки): переназначает кнопки геймпада, на клавиатуре — перекат и бег (Shift).</summary>
        public ColorsAction.Settings.PadScheme PadScheme { get; private set; }

        /// <summary>
        /// Кнопки «Тип 2» («Тип 2» или «Тип 3»): LT — бег, RB — блок, LB — взаимодействие, D-pad выбирает слот, X — предмет
        /// из него; на клавиатуре — перекат на Shift.
        /// </summary>
        public bool AltPadScheme => PadScheme != ColorsAction.Settings.PadScheme.Main;

        /// <summary>«Тип 2»: правый стик влево-вправо крутит камеру (и меняет цель при фиксации), взгляда стиком нет.</summary>
        public bool StickTurnsCamera => PadScheme == ColorsAction.Settings.PadScheme.Alternative;

        /// <summary>«Тип 3»: камера на D-pad влево-вправо, у предметов два слота — D-pad вверх и вниз (0 и 2).</summary>
        public bool DpadCameraScheme => PadScheme == ColorsAction.Settings.PadScheme.Third;

        /// <summary>Быстрый слот доступен с геймпада в текущей схеме («Тип 3» — только 0 и 2).</summary>
        public bool PadQuickSlot(int index) => !DpadCameraScheme || index == 0 || index == 2;

        /// <summary>Инверсия поворота камеры (настройки).</summary>
        public bool InvertCamera { get; private set; }

        /// <summary>Свободная камера (экспериментальная настройка): плавное вращение вместо четырёх углов.</summary>
        public bool FreeCamera { get; private set; }

        /// <summary>Множитель скорости поворота камеры из настроек (1 — как в Camera.json, это 40%).</summary>
        public float CameraSpeedScale { get; private set; } = 1f;

        /// <summary>
        /// Меняется при смене схемы геймпада: подсказки и экран управления перерисовывают кнопки
        /// (как при смене устройства).
        /// </summary>
        public int SchemeRevision { get; private set; }

        public InputAction Navigate { get; private set; }
        public InputAction Submit { get; private set; }
        public InputAction Cancel { get; private set; }
        public InputAction Pause { get; private set; }

        /// <summary>Соседняя вкладка в меню: LB / Q и RB / E.</summary>
        public InputAction TabLeft { get; private set; }

        public InputAction TabRight { get; private set; }

        /// <summary>«Применить» в настройках: X / F.</summary>
        public InputAction MenuApply { get; private set; }

        /// <summary>Последнее устройство — геймпад: подсказки показывают кнопки геймпада.</summary>
        public bool UsingGamepad { get; private set; }

        public event Action<bool> DeviceChanged;

        // Скриптовый ввод: автотесты и демо-прогоны без фокуса окна. Складывается с реальным.
        private readonly System.Collections.Generic.HashSet<GameAction> scriptedHeld = new System.Collections.Generic.HashSet<GameAction>();
        private readonly System.Collections.Generic.HashSet<GameAction> scriptedQueued = new System.Collections.Generic.HashSet<GameAction>();
        private readonly System.Collections.Generic.HashSet<GameAction> scriptedPressed = new System.Collections.Generic.HashSet<GameAction>();
        private int scriptedPressedFrame = -1;

        // Короткие нажатия (ScriptTap): зажато ровно в кадре нажатия, в следующем — отпущено.
        private readonly System.Collections.Generic.HashSet<GameAction> scriptedTapQueued = new System.Collections.Generic.HashSet<GameAction>();
        private readonly System.Collections.Generic.HashSet<GameAction> scriptedTapped = new System.Collections.Generic.HashSet<GameAction>();

        /// <summary>Скриптовое движение (как левый стик), null — нет.</summary>
        public Vector2? ScriptedMove { get; set; }

        /// <summary>Нажать действие на один кадр (следующий).</summary>
        public void ScriptPress(GameAction action) => scriptedQueued.Add(action);

        /// <summary>
        /// Короткое нажатие: действие нажато и удерживается ровно один кадр (следующий), потом отпущено — не зависит
        /// от того, сколько кадров проходит между шагами автотеста (короткое нажатие щита — удар, а не блок).
        /// </summary>
        public void ScriptTap(GameAction action)
        {
            scriptedQueued.Add(action);
            scriptedTapQueued.Add(action);
        }

        /// <summary>Держать/отпустить действие.</summary>
        public void ScriptHold(GameAction action, bool held)
        {
            if (held)
            {
                if (scriptedHeld.Add(action))
                    scriptedQueued.Add(action);
            }
            else
            {
                scriptedHeld.Remove(action);
            }
        }

        public void ClearScripted()
        {
            scriptedHeld.Clear();
            scriptedQueued.Clear();
            scriptedTapQueued.Clear();
            scriptedTapped.Clear();
            ScriptedMove = null;
            ScriptedAim = null;
            ScriptedNavigate = null;
        }

        public InputAction ActionOf(GameAction action)
        {
            switch (action)
            {
                case GameAction.Run: return Run;
                case GameAction.Jump: return Jump;
                case GameAction.Roll: return Roll;
                case GameAction.Primary: return Primary;
                case GameAction.Secondary: return Secondary;
                case GameAction.Interact: return Interact;
                case GameAction.Inventory: return Inventory;
                case GameAction.Submit: return Submit;
                case GameAction.CameraLeft: return CameraLeft;
                case GameAction.CameraRight: return CameraRight;
                case GameAction.LockOn: return LockOn;
                case GameAction.Wheel: return Wheel;
                case GameAction.Pause: return Pause;
                case GameAction.UseItem: return UseItem;
                case GameAction.TabLeft: return TabLeft;
                case GameAction.TabRight: return TabRight;
                case GameAction.MenuApply: return MenuApply;
                case GameAction.SlowWalk: return SlowWalk;
                default: return Cancel;
            }
        }

        /// <summary>Нажато в этом кадре.</summary>
        public bool Pressed(GameAction action)
        {
            if (scriptedPressedFrame == Time.frameCount && scriptedPressed.Contains(action))
                return true;
            var a = ActionOf(action);
            return a != null && a.WasPressedThisFrame();
        }

        /// <summary>Удерживается.</summary>
        public bool Held(GameAction action)
        {
            if (scriptedHeld.Contains(action) || (scriptedPressedFrame == Time.frameCount && scriptedTapped.Contains(action)))
                return true;
            var a = ActionOf(action);
            return a != null && a.IsPressed();
        }

        /// <summary>
        /// Удерживается кнопкой геймпада (или скриптом): бег на удержании B после переката, плавный поворот свободной
        /// камеры бамперами (Q/E с клавиатуры в ней не крутят).
        /// </summary>
        public bool HeldOnGamepad(GameAction action) => HeldOn(action, false);

        /// <summary>
        /// Перекат держат для бега: B на геймпаде (обе схемы) или Shift на клавиатуре во второй схеме (или скрипт).
        /// </summary>
        public bool RollHeldForRun() => HeldOn(GameAction.Roll, AltPadScheme);

        private bool HeldOn(GameAction action, bool keyboard)
        {
            if (scriptedHeld.Contains(action))
                return true;
            var a = ActionOf(action);
            if (a == null)
                return false;
            foreach (var control in a.controls)
                if ((control.device is Gamepad || (keyboard && control.device is Keyboard))
                    && control is UnityEngine.InputSystem.Controls.ButtonControl b && b.isPressed)
                    return true;
            return false;
        }

        /// <summary>Движение (WASD / левый стик), длина до 1.</summary>
        public Vector2 MoveVector
        {
            get
            {
                var v = Move.ReadValue<Vector2>();
                // Открытое колесо оружия забирает левый стик под выбор сектора: персонаж от него не ходит (WASD — ходит).
                if (WeaponWheel.IsOpen)
                    v -= WheelStick;
                if (ScriptedMove.HasValue)
                    v += ScriptedMove.Value;
                return Vector2.ClampMagnitude(v, 1f);
            }
        }

        /// <summary>Правый стик (камера в FreeOrbit, взгляд в FixedAngles).</summary>
        public Vector2 AimStick => CameraStick.ReadValue<Vector2>() + (ScriptedAim ?? Vector2.zero);

        public Vector2? ScriptedAim { get; set; }

        /// <summary>Левый стик геймпада — выбор сектора колеса оружия.</summary>
        public Vector2 WheelStick => Gamepad.current != null ? Gamepad.current.leftStick.ReadValue() : Vector2.zero;

        public Vector2 NavigateVector => Navigate.ReadValue<Vector2>() + (ScriptedNavigate ?? Vector2.zero);

        public Vector2? ScriptedNavigate { get; set; }

        /// <summary>Правый стик в интерфейсе (вращение персонажа в превью инвентаря).</summary>
        public Vector2 PreviewStick => PreviewRotate.ReadValue<Vector2>() + (ScriptedAim ?? Vector2.zero);

        private InputAction PreviewRotate { get; set; }

        private void Awake()
        {
            player = new InputActionMap("Player");
            Move = player.AddAction("Move", InputActionType.Value, expectedControlLayout: "Vector2");
            Move.AddCompositeBinding("2DVector")
                .With("Up", "<Keyboard>/w").With("Down", "<Keyboard>/s")
                .With("Left", "<Keyboard>/a").With("Right", "<Keyboard>/d");
            Move.AddBinding("<Gamepad>/leftStick");

            Run = player.AddAction("Run", InputActionType.Button);
            Run.AddBinding("<Keyboard>/leftShift");
            Run.AddBinding("<Gamepad>/leftStickPress");

            SlowWalk = player.AddAction("SlowWalk", InputActionType.Button);
            SlowWalk.AddBinding("<Keyboard>/leftCtrl");
            SlowWalk.AddBinding("<Keyboard>/rightCtrl");

            Jump = player.AddAction("Jump", InputActionType.Button);
            Jump.AddBinding("<Keyboard>/space");
            Jump.AddBinding("<Gamepad>/buttonSouth");

            Roll = player.AddAction("Roll", InputActionType.Button);
            Roll.AddBinding("<Keyboard>/leftAlt");
            Roll.AddBinding("<Keyboard>/rightAlt");
            Roll.AddBinding("<Gamepad>/buttonEast");

            Primary = player.AddAction("Primary", InputActionType.Button);
            Primary.AddBinding("<Mouse>/leftButton");
            Primary.AddBinding("<Gamepad>/rightTrigger");

            Secondary = player.AddAction("Secondary", InputActionType.Button);
            Secondary.AddBinding("<Mouse>/rightButton");
            Secondary.AddBinding("<Gamepad>/leftTrigger");

            Interact = player.AddAction("Interact", InputActionType.Button);
            Interact.AddBinding("<Keyboard>/f");
            Interact.AddBinding("<Gamepad>/buttonWest");

            CameraStick = player.AddAction("CameraStick", InputActionType.Value, expectedControlLayout: "Vector2");
            CameraStick.AddBinding("<Gamepad>/rightStick");

            // На геймпаде поворот инвертирован относительно Q/E: LB крутит камеру вправо, RB — влево.
            CameraLeft = player.AddAction("CameraLeft", InputActionType.Button);
            CameraLeft.AddBinding("<Gamepad>/rightShoulder");
            CameraLeft.AddBinding("<Keyboard>/q");
            CameraRight = player.AddAction("CameraRight", InputActionType.Button);
            CameraRight.AddBinding("<Gamepad>/leftShoulder");
            CameraRight.AddBinding("<Keyboard>/e");

            LockOn = player.AddAction("LockOn", InputActionType.Button);
            LockOn.AddBinding("<Mouse>/middleButton");
            LockOn.AddBinding("<Gamepad>/rightStickPress");

            SwitchTarget = player.AddAction("SwitchTarget", InputActionType.Value, expectedControlLayout: "Vector2");
            SwitchTarget.AddBinding("<Gamepad>/rightStick");
            SwitchTarget.AddBinding("<Mouse>/scroll");

            Wheel = player.AddAction("Wheel", InputActionType.Button);
            Wheel.AddBinding("<Keyboard>/tab");
            Wheel.AddBinding("<Gamepad>/buttonNorth");

            UseItem = player.AddAction("UseItem", InputActionType.Button);
            UseItem.AddBinding("<Gamepad>/buttonWest");

            QuickItems = new InputAction[4];
            string[] pads = { "<Gamepad>/dpad/up", "<Gamepad>/dpad/right", "<Gamepad>/dpad/down", "<Gamepad>/dpad/left" };
            for (int i = 0; i < 4; i++)
            {
                QuickItems[i] = player.AddAction("Item" + (i + 1), InputActionType.Button);
                QuickItems[i].AddBinding($"<Keyboard>/{i + 1}");
                QuickItems[i].AddBinding(pads[i]);
            }

            ui = new InputActionMap("UI");
            Inventory = ui.AddAction("Inventory", InputActionType.Button);
            Inventory.AddBinding("<Keyboard>/i");
            Inventory.AddBinding("<Gamepad>/select");

            PreviewRotate = ui.AddAction("PreviewRotate", InputActionType.Value, expectedControlLayout: "Vector2");
            PreviewRotate.AddBinding("<Gamepad>/rightStick");

            Navigate = ui.AddAction("Navigate", InputActionType.Value, expectedControlLayout: "Vector2");
            Navigate.AddCompositeBinding("2DVector")
                .With("Up", "<Keyboard>/upArrow").With("Down", "<Keyboard>/downArrow")
                .With("Left", "<Keyboard>/leftArrow").With("Right", "<Keyboard>/rightArrow");
            Navigate.AddBinding("<Gamepad>/dpad");
            Navigate.AddBinding("<Gamepad>/leftStick");

            Submit = ui.AddAction("Submit", InputActionType.Button);
            Submit.AddBinding("<Keyboard>/enter");
            Submit.AddBinding("<Gamepad>/buttonSouth");

            Cancel = ui.AddAction("Cancel", InputActionType.Button);
            Cancel.AddBinding("<Keyboard>/escape");
            Cancel.AddBinding("<Gamepad>/buttonEast");

            Pause = ui.AddAction("Pause", InputActionType.Button);
            Pause.AddBinding("<Keyboard>/escape");
            Pause.AddBinding("<Gamepad>/start");

            TabLeft = ui.AddAction("TabLeft", InputActionType.Button);
            TabLeft.AddBinding("<Keyboard>/q");
            TabLeft.AddBinding("<Gamepad>/leftShoulder");
            TabRight = ui.AddAction("TabRight", InputActionType.Button);
            TabRight.AddBinding("<Keyboard>/e");
            TabRight.AddBinding("<Gamepad>/rightShoulder");
            MenuApply = ui.AddAction("MenuApply", InputActionType.Button);
            MenuApply.AddBinding("<Keyboard>/f");
            MenuApply.AddBinding("<Gamepad>/buttonWest");

            player.Enable();
            ui.Enable();
            ApplyPadScheme(GamePlatform.Current.PadScheme, true);
            InvertCamera = GamePlatform.Current.InvertCamera;
            FreeCamera = GamePlatform.Current.FreeCamera;
            CameraSpeedScale = GamePlatform.Current.CameraSpeedScale;
        }

        /// <summary>
        /// Кнопки геймпада по схемам: (действие, основная, альтернативная); пустая строка — у действия нет кнопки в этой схеме.
        /// Правый стик влево-вправо в альтернативной — поворот камеры: стик как кнопка (рывок за порог — шаг 90°).
        /// </summary>
        private (InputAction action, string main, string alt, string third)[] PadLayout() => new[]
        {
            (Run, "<Gamepad>/leftStickPress", "<Gamepad>/leftTrigger", "<Gamepad>/leftTrigger"),
            (Secondary, "<Gamepad>/leftTrigger", "<Gamepad>/rightShoulder", "<Gamepad>/rightShoulder"),
            (Interact, "<Gamepad>/buttonWest", "<Gamepad>/leftShoulder", "<Gamepad>/leftShoulder"),
            (CameraLeft, "<Gamepad>/rightShoulder", "<Gamepad>/rightStick/left", "<Gamepad>/dpad/left"),
            (CameraRight, "<Gamepad>/leftShoulder", "<Gamepad>/rightStick/right", "<Gamepad>/dpad/right"),
            (UseItem, "", "<Gamepad>/buttonWest", "<Gamepad>/buttonWest"),
            // «Тип 3»: D-pad влево-вправо — камера, у слотов 2 и 4 кнопки на геймпаде нет.
            (QuickItems[1], "<Gamepad>/dpad/right", "<Gamepad>/dpad/right", ""),
            (QuickItems[3], "<Gamepad>/dpad/left", "<Gamepad>/dpad/left", ""),
        };

        /// <summary>
        /// Клавиши второй схемы: (действие, исходная клавиша, клавиша во второй схеме); пустая строка — клавиши нет.
        /// Основная схема — исходные привязки.
        /// </summary>
        private (InputAction action, string original, string alt)[] KeyLayout() => new[]
        {
            (Roll, "<Keyboard>/leftAlt", "<Keyboard>/leftShift"),
            (Roll, "<Keyboard>/rightAlt", ""),
            (Run, "<Keyboard>/leftShift", ""),
        };

        /// <summary>Переназначить кнопки геймпада (и клавиши второй схемы) под схему (переопределения привязок — подсказки берут <c>effectivePath</c>).</summary>
        public void ApplyPadScheme(ColorsAction.Settings.PadScheme scheme, bool force = false)
        {
            if (!force && scheme == PadScheme)
                return;
            PadScheme = scheme;
            // Клавиатура и кнопки «Тип 2» — в «Тип 2» и «Тип 3».
            var alt = scheme != ColorsAction.Settings.PadScheme.Main;
            // Клавиатура во второй схеме: перекат на Shift (удержание после переката — бег, как B на геймпаде), Alt и
            // отдельная кнопка бега убраны.
            foreach (var (action, original, altPath) in KeyLayout())
            {
                var bindings = action.bindings;
                for (int i = 0; i < bindings.Count; i++)
                {
                    if (bindings[i].isComposite || bindings[i].isPartOfComposite || bindings[i].path != original)
                        continue;
                    if (alt)
                        action.ApplyBindingOverride(i, altPath);
                    else
                        action.RemoveBindingOverride(i);
                    break;
                }
            }

            var third = scheme == ColorsAction.Settings.PadScheme.Third;
            foreach (var (action, main, altPath, thirdPath) in PadLayout())
            {
                var bindings = action.bindings;
                for (int i = 0; i < bindings.Count; i++)
                {
                    // Привязка геймпада — по исходному пути (path), переопределение его не меняет.
                    if (bindings[i].isComposite || bindings[i].isPartOfComposite || !bindings[i].path.StartsWith("<Gamepad>", StringComparison.Ordinal))
                        continue;
                    var wanted = third ? thirdPath : alt ? altPath : main;
                    if (wanted == bindings[i].path)
                        action.RemoveBindingOverride(i);
                    else
                        action.ApplyBindingOverride(i, wanted);
                    break;
                }
            }

            ActiveQuickSlot = 0;
            SchemeRevision++;
        }

        private void Update()
        {
            // Настройки меняют в меню паузы и применяют через GamePlatform — схема и инверсия подхватываются здесь.
            var current = GamePlatform.Current;
            if (current.PadScheme != PadScheme)
                ApplyPadScheme(current.PadScheme);
            InvertCamera = current.InvertCamera;
            if (FreeCamera != current.FreeCamera)
            {
                // Подсказки поворота камеры на клавиатуре зависят от свободной камеры (Q/E в ней не крутят).
                FreeCamera = current.FreeCamera;
                SchemeRevision++;
            }
            CameraSpeedScale = current.CameraSpeedScale;

            // Скриптовые нажатия видны ровно один кадр — как WasPressedThisFrame.
            scriptedPressed.Clear();
            scriptedPressed.UnionWith(scriptedQueued);
            scriptedQueued.Clear();
            scriptedTapped.Clear();
            scriptedTapped.UnionWith(scriptedTapQueued);
            scriptedTapQueued.Clear();
            scriptedPressedFrame = Time.frameCount;

            var gamepad = Gamepad.current;
            bool padActive = gamepad != null && gamepad.wasUpdatedThisFrame && IsActuated(gamepad);
            bool kbmActive = (Keyboard.current != null && Keyboard.current.anyKey.wasPressedThisFrame)
                             || (Mouse.current != null && (Mouse.current.delta.ReadValue().sqrMagnitude > 4f
                                                           || Mouse.current.leftButton.wasPressedThisFrame
                                                           || Mouse.current.rightButton.wasPressedThisFrame));
            if (padActive && !UsingGamepad)
                SetGamepad(true);
            else if (kbmActive && UsingGamepad)
                SetGamepad(false);
        }

        /// <summary>
        /// Системный курсор при игре с геймпада в полноэкранном режиме прячется везде, включая меню; движение мыши или
        /// клавиша (переключение на клавиатуру, как у глифов) возвращает его. Захват курсора в бою (CameraRig: Locked)
        /// не трогаем — там курсор и так скрыт. LateUpdate — после CameraRig, который ставит видимость при смене захвата.
        /// </summary>
        private void LateUpdate()
        {
            if (Cursor.lockState == CursorLockMode.Locked)
                return;
            var visible = CursorVisible(UsingGamepad, Screen.fullScreen);
            if (Cursor.visible != visible)
                Cursor.visible = visible;
        }

        /// <summary>Виден ли свободный (не захваченный) курсор: не виден только на геймпаде в полноэкранном режиме.</summary>
        public static bool CursorVisible(bool usingGamepad, bool fullScreen) => !(usingGamepad && fullScreen);

        private static bool IsActuated(Gamepad pad)
        {
            foreach (var control in pad.allControls)
            {
                if (control is UnityEngine.InputSystem.Controls.ButtonControl b && b.isPressed)
                    return true;
                if (control is UnityEngine.InputSystem.Controls.StickControl s && s.ReadValue().sqrMagnitude > 0.1f)
                    return true;
            }

            return false;
        }

        private void SetGamepad(bool value)
        {
            UsingGamepad = value;
            DeviceChanged?.Invoke(value);
        }

        /// <summary>
        /// Семейство подключённого геймпада для подписей кнопок: "ps" (DualShock / DualSense) или "xbox" (остальные).
        /// </summary>
        public string GamepadFamily => Gamepad.current is UnityEngine.InputSystem.DualShock.DualShockGamepad ? "ps" : "xbox";

        /// <summary>
        /// Действия Input System за id действия из подсказок ("interact", "attack", "items"…): обычно одно, у составных —
        /// несколько ("cameraTurn" — влево и вправо, "items" — слоты 1–4). Неизвестный id — пусто.
        /// </summary>
        public System.Collections.Generic.List<InputAction> ActionsFor(string id)
        {
            var result = new System.Collections.Generic.List<InputAction>();
            if (string.IsNullOrEmpty(id))
                return result;
            switch (id.ToLowerInvariant())
            {
                case "attack": result.Add(Primary); break;
                case "block":
                case "parry": result.Add(Secondary); break;
                case "cameraturn": result.Add(CameraLeft); result.Add(CameraRight); break;
                case "items": result.AddRange(QuickItems); break;
                // Лечилка встаёт в быстрый слот 1 (1 / D-pad вверх) — подсказка «использовать лечение».
                case "heal": result.Add(QuickItems[0]); break;
                case "useitem": result.Add(UseItem); break;
                case "camera": result.Add(CameraStick); break;
                default:
                    var action = player?.FindAction(id) ?? ui?.FindAction(id);
                    if (action != null)
                        result.Add(action);
                    break;
            }

            return result;
        }

        /// <summary>
        /// Пути кнопок действия для устройства (<c>&lt;Keyboard&gt;/f</c>, <c>&lt;Gamepad&gt;/buttonWest</c>): первая подходящая привязка
        /// (с учётом переназначения — <c>effectivePath</c>); у составной привязки (WASD) — все её части.
        /// </summary>
        public System.Collections.Generic.List<string> ControlPaths(InputAction action, bool gamepad)
        {
            var result = new System.Collections.Generic.List<string>();
            if (action == null)
                return result;
            var bindings = action.bindings;
            for (int i = 0; i < bindings.Count; i++)
            {
                var b = bindings[i];
                if (b.isComposite)
                {
                    var parts = new System.Collections.Generic.List<string>();
                    for (int j = i + 1; j < bindings.Count && bindings[j].isPartOfComposite; j++)
                        if (!string.IsNullOrEmpty(bindings[j].effectivePath) && IsGamepadPath(bindings[j].effectivePath) == gamepad)
                            parts.Add(bindings[j].effectivePath);
                    if (parts.Count > 0)
                        return parts;
                    continue;
                }

                if (b.isPartOfComposite || string.IsNullOrEmpty(b.effectivePath))
                    continue;
                if (IsGamepadPath(b.effectivePath) == gamepad)
                {
                    result.Add(StickPath(b.effectivePath));
                    return result;
                }
            }

            return result;
        }

        /// <summary>Направление стика как кнопка (<c>rightStick/left</c>) в подсказке — весь стик (одна иконка).</summary>
        private static string StickPath(string path)
        {
            foreach (var stick in new[] { "<Gamepad>/rightStick/", "<Gamepad>/leftStick/" })
                if (path.StartsWith(stick, StringComparison.Ordinal))
                    return stick.Substring(0, stick.Length - 1);
            return path;
        }

        private static bool IsGamepadPath(string path) =>
            !(path.StartsWith("<Keyboard>", StringComparison.Ordinal) || path.StartsWith("<Mouse>", StringComparison.Ordinal)
                                                                       || path.StartsWith("<Pointer>", StringComparison.Ordinal));

        private void OnDestroy()
        {
            player?.Dispose();
            ui?.Dispose();
        }
    }
}
