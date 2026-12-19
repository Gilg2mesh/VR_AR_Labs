using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.UI;

namespace VRLabs
{
    /// <summary>A stationary, on-demand world-space training tablet. No headset pose is modified.</summary>
    [DisallowMultipleComponent]
    public sealed class Lab3Panel : MonoBehaviour
    {
        public Camera userCamera;
        public Lab3TrainingState State;
        public Canvas Canvas { get; private set; }
        public Transform ContentRoot => Canvas != null ? Canvas.transform : null;
        public bool IsOpen { get; private set; }
        public InputField NameInput { get; private set; }
        public Toggle EsdToggle { get; private set; }
        public Toggle PowerOffToggle { get; private set; }
        public Slider RamSlider { get; private set; }
        public Button SaveButton { get; private set; }
        public Button ResetButton { get; private set; }
        public Button NextButton { get; private set; }
        public Button BackButton { get; private set; }
        public Button RestartButton { get; private set; }
        public Button CloseButton { get; private set; }
        public Text StatusText { get; private set; }
        public int openCount;
        public int closeCount;
        public int recenterCount;

        static readonly Color Ink = new Color32(13, 22, 34, 255);
        static readonly Color Card = new Color32(23, 37, 53, 255);
        static readonly Color Control = new Color32(35, 52, 71, 255);
        static readonly Color Cyan = new Color32(73, 211, 232, 255);
        static readonly Color Amber = new Color32(255, 194, 102, 255);
        static readonly Color White = new Color32(237, 244, 251, 255);
        static readonly Color Muted = new Color32(166, 186, 207, 255);
        static readonly string[] StepNames = { "01  ПІДГОТОВКА", "02  КОНФІГУРАЦІЯ", "03  ПЕРЕВІРКА", "04  РЕЗУЛЬТАТ" };

        readonly Dictionary<string, Button> keyboardButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        readonly Button[,] answerButtons = new Button[2, 3];
        readonly Image[] stepBackgrounds = new Image[4];
        readonly Text[] stepLabels = new Text[4];
        readonly GameObject[] pages = new GameObject[4];
        Font font;
        Text capacityLabel;
        Text resultText;
        Text nextLabel;
        bool built;
        bool refreshing;
        Coroutine focusRoutine;
        Lab3TrainingState subscribedState;

        void Awake() => EnsureBuilt();

        void OnDestroy()
        {
            if (subscribedState != null)
                subscribedState.Changed -= Refresh;
        }

        public Button GetAnswerButton(int question, int option)
        {
            EnsureBuilt();
            return question >= 0 && question < 2 && option >= 0 && option < 3 ? answerButtons[question, option] : null;
        }

        public Button GetKeyboardButton(string key)
        {
            EnsureBuilt();
            return key != null && keyboardButtons.TryGetValue(key, out var button) ? button : null;
        }

        public void BuildUi() => EnsureBuilt();

        public void EnsureBuilt()
        {
            if (built)
                return;
            built = true;
            if (State == null)
                State = GetComponent<Lab3TrainingState>() ?? gameObject.AddComponent<Lab3TrainingState>();
            if (userCamera == null)
                userCamera = Camera.main;
            font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            var canvasObject = new GameObject("Lab3WorldCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            canvasObject.transform.SetParent(transform, false);
            var root = canvasObject.GetComponent<RectTransform>();
            root.sizeDelta = new Vector2(1000f, 700f);
            root.localScale = Vector3.one * 0.00115f;
            Canvas = canvasObject.GetComponent<Canvas>();
            Canvas.renderMode = RenderMode.WorldSpace;
            Canvas.worldCamera = userCamera;
            Canvas.sortingOrder = 20;
            var scaler = canvasObject.GetComponent<CanvasScaler>();
            scaler.dynamicPixelsPerUnit = 1f;
            scaler.referencePixelsPerUnit = 100f;
            // XRI ray and poke use tracked-device events. The ordinary raycaster also allows desktop pointer input.
            var tracked = canvasObject.AddComponent<TrackedDeviceGraphicRaycaster>();
            tracked.ignoreReversedGraphics = true;
            tracked.checkFor3DOcclusion = true;
            tracked.checkFor2DOcclusion = false;
            var desktop = canvasObject.AddComponent<GraphicRaycaster>();
            desktop.ignoreReversedGraphics = true;
            desktop.blockingObjects = GraphicRaycaster.BlockingObjects.ThreeD;

            ImageAt("Background", root, 0, 0, 1000, 700, Ink, true);
            ImageAt("Header", root, 0, 0, 1000, 88, Card);
            ImageAt("Accent", root, 0, 0, 6, 700, Cyan);
            Label("Title", root, "Майстерня складання ПК", 28, 12, 840, 33, 27, White, FontStyle.Bold);
            Label("Subtitle", root, "ЛР3  /  ПІДГОТОВКА ДО ВСТАНОВЛЕННЯ RAM", 30, 51, 840, 24, 17, Muted);
            CloseButton = MakeButton("CloseButton", root, "×", 932, 20, 44, 44, Control, () => SetOpen(false), 28);

            for (int i = 0; i < 4; ++i)
            {
                stepBackgrounds[i] = ImageAt("Step" + i, root, 28 + i * 239, 99, 227, 34, Control);
                stepLabels[i] = Label("StepLabel" + i, stepBackgrounds[i].transform, StepNames[i], 8, 0, 211, 34, 15, Muted, FontStyle.Bold);
                stepLabels[i].alignment = TextAnchor.MiddleCenter;
            }
            var content = ImageAt("PageFrame", root, 24, 145, 952, 434, Card).transform;
            for (int i = 0; i < pages.Length; ++i)
                pages[i] = Rect("Page" + (Lab3Stage)i, content, 0, 0, 952, 434).gameObject;
            BuildPreparation(pages[0].transform);
            BuildConfiguration(pages[1].transform);
            BuildQuiz(pages[2].transform);
            BuildResult(pages[3].transform);

            StatusText = Label("StatusText", root, "", 29, 588, 942, 43, 17, Amber);
            StatusText.alignment = TextAnchor.MiddleLeft;
            BackButton = MakeButton("BackButton", root, "← Назад", 28, 641, 130, 42, Control, () => State.Back(), 19);
            SaveButton = MakeButton("SaveButton", root, "Зберегти форму", 176, 641, 188, 42, Control, () => State.SaveForm(), 18);
            ResetButton = MakeButton("ResetButton", root, "Скинути форму", 376, 641, 180, 42, Control, () => State.ResetForm(), 18);
            RestartButton = MakeButton("RestartButton", root, "Пройти ще раз", 176, 641, 220, 42, Control, () => State.RestartWizard(), 19);
            NextButton = MakeButton("NextButton", root, "Далі →", 758, 641, 214, 42, Cyan, () => State.Next(), 20, Ink);
            nextLabel = NextButton.GetComponentInChildren<Text>();

            subscribedState = State;
            subscribedState.Changed += Refresh;
            // Test mode never reads the user's saved form, even before its isolated directory is assigned.
            if (!Array.Exists(Environment.GetCommandLineArgs(), value => value == "--lab3-self-test"))
                State.LoadForm();
            Refresh();
            canvasObject.SetActive(false);
            IsOpen = false;
        }

        public void SetOpen(bool open)
        {
            EnsureBuilt();
            if (open == IsOpen)
                return;
            IsOpen = open;
            if (open)
            {
                ++openCount;
                State.BeginSession();
                Recenter();
                Canvas.gameObject.SetActive(true);
                Refresh();
            }
            else
            {
                ++closeCount;
                if (focusRoutine != null)
                    StopCoroutine(focusRoutine);
                focusRoutine = null;
                if (EventSystem.current != null && EventSystem.current.currentSelectedGameObject != null &&
                    EventSystem.current.currentSelectedGameObject.transform.IsChildOf(Canvas.transform))
                    EventSystem.current.SetSelectedGameObject(null);
                Canvas.gameObject.SetActive(false);
            }
        }

        public void TogglePanel() => SetOpen(!IsOpen);

        public void Recenter()
        {
            EnsureBuilt();
            if (userCamera == null)
                userCamera = Camera.main;
            if (userCamera == null)
                return;
            Vector3 forward = Vector3.ProjectOnPlane(userCamera.transform.forward, Vector3.up);
            if (forward.sqrMagnitude < 0.001f)
                forward = Vector3.ProjectOnPlane(userCamera.transform.up, Vector3.up);
            if (forward.sqrMagnitude < 0.001f)
                forward = Vector3.forward;
            forward.Normalize();
            Canvas.worldCamera = userCamera;
            Canvas.transform.SetPositionAndRotation(userCamera.transform.position + forward * 0.85f - Vector3.up * 0.035f,
                Quaternion.LookRotation(forward, Vector3.up));
            ++recenterCount;
        }

        void BuildPreparation(Transform page)
        {
            Label("PreparationTitle", page, "1. Підготуйте робоче місце", 20, 7, 900, 30, 23, White, FontStyle.Bold);
            Label("PreparationHint", page, "Заповніть ім'я та підтвердьте обидві умови безпечної роботи.", 20, 42, 900, 24, 17, Muted);
            Label("NameLabel", page, "Ім'я учасника", 20, 79, 175, 30, 19, White);
            var field = ImageAt("NameInput", page, 200, 73, 720, 44, Control, true);
            NameInput = field.gameObject.AddComponent<InputField>();
            NameInput.targetGraphic = field;
            NameInput.characterLimit = 40;
            NameInput.lineType = InputField.LineType.SingleLine;
            NameInput.contentType = InputField.ContentType.Standard;
            NameInput.caretColor = Cyan;
            NameInput.customCaretColor = true;
            NameInput.selectionColor = new Color(Cyan.r, Cyan.g, Cyan.b, 0.35f);
            var inputText = Label("Text", field.transform, "", 12, 3, 696, 38, 23, White);
            inputText.supportRichText = false;
            inputText.alignment = TextAnchor.MiddleLeft;
            var placeholder = Label("Placeholder", field.transform, "Наприклад: Viktor", 12, 3, 696, 38, 21, Muted);
            placeholder.fontStyle = FontStyle.Italic;
            NameInput.textComponent = inputText;
            NameInput.placeholder = placeholder;
            NameInput.onValueChanged.AddListener(value => { if (!refreshing) State.SetParticipantName(value); });
            EsdToggle = MakeToggle("EsdToggle", page, "ESD-захист підготовлено", 20, 133, 440, value => State.SetEsd(value));
            PowerOffToggle = MakeToggle("PowerOffToggle", page, "Живлення ПК вимкнено", 480, 133, 440, value => State.SetPowerOff(value));
            Label("KeyboardHint", page, "КЛАВІАТУРА ENG  ·  також працює звичайна клавіатура після вибору поля", 20, 197, 900, 25, 15, Muted);
            AddKeyboardRow(page, "QWERTYUIOP", 20, 231);
            AddKeyboardRow(page, "ASDFGHJKL", 64, 276);
            AddKeyboardRow(page, "ZXCVBNM", 152, 321);
            AddKey(page, "SPACE", "Пробіл", 20, 369, 420);
            AddKey(page, "BACK", "← Стерти символ", 452, 369, 260);
            AddKey(page, "CLEAR", "Очистити ім'я", 724, 369, 196);
        }

        void BuildConfiguration(Transform page)
        {
            Label("ConfigurationTitle", page, "2. Оберіть конфігурацію RAM", 20, 8, 900, 32, 23, White, FontStyle.Bold);
            Label("ConfigurationHint", page, "Пересуньте повзунок променем або прямим дотиком контролера.", 20, 49, 900, 26, 18, Muted);
            capacityLabel = Label("Capacity", page, "16 ГБ", 20, 100, 900, 68, 48, Cyan, FontStyle.Bold);
            capacityLabel.alignment = TextAnchor.MiddleCenter;
            var sliderRect = Rect("RamSlider", page, 60, 188, 820, 54);
            RamSlider = sliderRect.gameObject.AddComponent<Slider>();
            RamSlider.minValue = 0;
            RamSlider.maxValue = 3;
            RamSlider.wholeNumbers = true;
            RamSlider.direction = Slider.Direction.LeftToRight;
            ImageAt("Track", sliderRect, 15, 22, 790, 10, Control, true);
            var fillArea = Rect("FillArea", sliderRect, 15, 22, 790, 10);
            var fill = ImageAt("Fill", fillArea, 0, 0, 790, 10, Cyan);
            // Slider drives stretch anchors; zero offsets prevent its parent's dimensions being added twice.
            fill.rectTransform.offsetMin = Vector2.zero;
            fill.rectTransform.offsetMax = Vector2.zero;
            var handleArea = Rect("HandleArea", sliderRect, 15, 0, 790, 54);
            var handle = ImageAt("Handle", handleArea, 0, 0, 36, 54, White, true);
            handle.rectTransform.anchorMin = new Vector2(0f, 0.5f);
            handle.rectTransform.anchorMax = new Vector2(0f, 0.5f);
            handle.rectTransform.pivot = Vector2.one * 0.5f;
            handle.rectTransform.anchoredPosition = Vector2.zero;
            handle.rectTransform.sizeDelta = new Vector2(36f, 0f);
            RamSlider.fillRect = fill.rectTransform;
            RamSlider.handleRect = handle.rectTransform;
            RamSlider.targetGraphic = handle;
            SetSelectableColors(RamSlider, White);
            RamSlider.onValueChanged.AddListener(value => { if (!refreshing) State.SetRamIndex(Mathf.RoundToInt(value)); });
            for (int i = 0; i < 4; ++i)
            {
                var marker = Label("CapacityMarker" + i, page, new[] { "8 ГБ", "16 ГБ", "32 ГБ", "64 ГБ" }[i], 33 + i * 263, 252, 100, 30, 19, Muted);
                marker.alignment = TextAnchor.MiddleCenter;
            }
            ImageAt("ConfigurationNote", page, 20, 313, 900, 93, Ink);
            Label("ConfigurationNoteText", page, "Порада: сумістіть ключ модуля з пазом слота.\nНе застосовуйте силу та не торкайтеся контактів.", 40, 329, 860, 63, 21, White);
        }

        void BuildQuiz(Transform page)
        {
            Label("QuizTitle", page, "3. Перевірте знання перед монтажем", 20, 8, 900, 32, 23, White, FontStyle.Bold);
            Label("QuizHint", page, "Оберіть по одній відповіді. Помилку можна виправити й перевірити знову.", 20, 46, 900, 28, 17, Muted);
            string[] questions = { "Як правильно встановити RAM?", "Що зробити перед роботою всередині ПК?" };
            string[,] options = { { "Натиснути\nсилою", "Сумістити\nключ і паз", "Торкнутися\nконтактів" },
                                  { "Увімкнути\nживлення", "Вставити RAM\nнавмання", "Вимкнути\nживлення" } };
            for (int question = 0; question < 2; ++question)
            {
                int q = question;
                float top = 95 + question * 155;
                Label("Question" + question, page, (question + 1) + ". " + questions[question], 20, top, 900, 36, 21, White, FontStyle.Bold);
                for (int option = 0; option < 3; ++option)
                {
                    int choice = option;
                    answerButtons[q, choice] = MakeButton("Quiz" + q + "Option" + choice, page, options[q, choice],
                        20 + choice * 306, top + 45, 288, 76, Control, () => State.SetAnswer(q, choice), 22);
                }
            }
        }

        void BuildResult(Transform page)
        {
            Label("ResultTitle", page, "4. Інструктаж завершено", 20, 12, 900, 42, 30, Cyan, FontStyle.Bold);
            Label("ResultHint", page, "Результат записано локально. Можна перейти до складання ПК.", 20, 66, 900, 32, 20, Muted);
            resultText = Label("ResultSummary", page, "", 25, 115, 890, 210, 24, White);
            Label("ResultStorageHint", page, "Збереження відбувається лише за дією користувача.\nСкидання форми не видаляє попередній результат.", 25, 346, 890, 62, 18, Muted);
        }

        void AddKeyboardRow(Transform page, string letters, float x, float y)
        {
            for (int i = 0; i < letters.Length; ++i)
                AddKey(page, letters[i].ToString(), letters[i].ToString(), x + i * 88, y, 80);
        }

        void AddKey(Transform page, string key, string label, float x, float y, float width)
        {
            keyboardButtons[key] = MakeButton("Key_" + key, page, label, x, y, width, 39, Control, () => PressKeyboardKey(key), 20);
        }

        public void PressKeyboardKey(string key)
        {
            if (State == null || State.Stage != Lab3Stage.Preparation || string.IsNullOrEmpty(key))
                return;
            State.RecordKeyboardPress();
            string value = State.ParticipantName ?? "";
            if (key == "BACK")
                value = value.Length > 0 ? value.Substring(0, value.Length - 1) : "";
            else if (key == "CLEAR")
                value = "";
            else if (value.Length < 40)
                value += key == "SPACE" ? " " : key;
            State.SetParticipantName(value);
            // The model owns the text even when an XR click temporarily deselects InputField.
            // Refocusing is deferred until the pointer click completes, so keys cannot overwrite the field.
            if (focusRoutine != null)
                StopCoroutine(focusRoutine);
            if (IsOpen && isActiveAndEnabled)
                focusRoutine = StartCoroutine(RestoreNameFocus());
        }

        IEnumerator RestoreNameFocus()
        {
            yield return null;
            if (!IsOpen || State.Stage != Lab3Stage.Preparation)
                yield break;
            if (EventSystem.current != null)
                EventSystem.current.SetSelectedGameObject(NameInput.gameObject);
            NameInput.ActivateInputField();
            yield return null;
            if (IsOpen && State.Stage == Lab3Stage.Preparation)
                NameInput.MoveTextEnd(false);
            focusRoutine = null;
        }

        public void Refresh()
        {
            if (!built || State == null || Canvas == null)
                return;
            refreshing = true;
            int stage = (int)State.Stage;
            for (int i = 0; i < pages.Length; ++i)
            {
                pages[i].SetActive(i == stage);
                stepBackgrounds[i].color = i == stage ? Cyan : Control;
                stepLabels[i].color = i == stage ? Ink : i < stage ? White : Muted;
            }
            if (NameInput.text != State.ParticipantName)
                NameInput.SetTextWithoutNotify(State.ParticipantName ?? "");
            EsdToggle.SetIsOnWithoutNotify(State.EsdConfirmed);
            PowerOffToggle.SetIsOnWithoutNotify(State.PowerOffConfirmed);
            RamSlider.SetValueWithoutNotify(State.RamIndex);
            capacityLabel.text = State.RamCapacityGb + " ГБ";
            int[] answers = State.QuizAnswers;
            for (int q = 0; q < 2; ++q)
                for (int option = 0; option < 3; ++option)
                {
                    bool selected = answers[q] == option;
                    answerButtons[q, option].GetComponent<Image>().color = selected ? Cyan : Control;
                    answerButtons[q, option].GetComponentInChildren<Text>().color = selected ? Ink : White;
                    SetSelectableColors(answerButtons[q, option], selected ? Cyan : Control);
                }
            StatusText.text = State.Status;
            BackButton.interactable = stage > 0 && State.Stage != Lab3Stage.Result;
            bool result = State.Stage == Lab3Stage.Result;
            SaveButton.gameObject.SetActive(!result);
            ResetButton.gameObject.SetActive(!result);
            RestartButton.gameObject.SetActive(result);
            NextButton.interactable = !result;
            nextLabel.text = result ? "Завершено ✓" : State.Stage == Lab3Stage.Quiz ? "Перевірити →" : "Далі →";
            if (result && State.LastResult != null)
            {
                var r = State.LastResult;
                resultText.text = "Учасник: " + r.participantName + "\nRAM: " + r.ramCapacityGb + " ГБ\n" +
                    "Час: " + r.durationSeconds.ToString("F1") + " с   ·   Помилки: " + r.errors + "\n" +
                    "Відповіді: 2 із 2 правильні\n" + "Результат: ЗАРАХОВАНО";
            }
            refreshing = false;
        }

        RectTransform Rect(string objectName, Transform parent, float x, float y, float width, float height)
        {
            var obj = new GameObject(objectName, typeof(RectTransform));
            obj.transform.SetParent(parent, false);
            var rect = (RectTransform)obj.transform;
            rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(width, height);
            return rect;
        }

        Image ImageAt(string objectName, Transform parent, float x, float y, float width, float height, Color color, bool raycast = false)
        {
            var rect = Rect(objectName, parent, x, y, width, height);
            var image = rect.gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = raycast;
            return image;
        }

        Text Label(string objectName, Transform parent, string value, float x, float y, float width, float height,
            int size, Color color, FontStyle style = FontStyle.Normal)
        {
            var text = Rect(objectName, parent, x, y, width, height).gameObject.AddComponent<Text>();
            text.font = font;
            text.fontSize = size;
            text.fontStyle = style;
            text.color = color;
            text.text = value;
            text.raycastTarget = false;
            text.alignment = TextAnchor.UpperLeft;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Truncate;
            return text;
        }

        Button MakeButton(string objectName, Transform parent, string title, float x, float y, float width, float height,
            Color background, UnityEngine.Events.UnityAction clicked, int fontSize = 20, Color? textColor = null)
        {
            var image = ImageAt(objectName, parent, x, y, width, height, background, true);
            var button = image.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            SetSelectableColors(button, background);
            button.onClick.AddListener(clicked);
            var label = Label("Label", image.transform, title, 6, 0, width - 12, height, fontSize, textColor ?? White);
            label.alignment = TextAnchor.MiddleCenter;
            return button;
        }

        Toggle MakeToggle(string objectName, Transform parent, string title, float x, float y, float width, UnityEngine.Events.UnityAction<bool> changed)
        {
            var background = ImageAt(objectName, parent, x, y, width, 50, Control, true);
            var toggle = background.gameObject.AddComponent<Toggle>();
            toggle.targetGraphic = background;
            toggle.navigation = new Navigation { mode = Navigation.Mode.None };
            ImageAt("CheckBorder", background.transform, 12, 9, 32, 32, Muted);
            ImageAt("CheckInner", background.transform, 15, 12, 26, 26, Ink);
            toggle.graphic = ImageAt("Checkmark", background.transform, 20, 17, 16, 16, Cyan);
            // AddComponent already ran Toggle.OnEnable before its graphic was assigned.
            // Force the first visual refresh so an unchecked runtime-created toggle is not painted as checked.
            toggle.SetIsOnWithoutNotify(true);
            toggle.SetIsOnWithoutNotify(false);
            var label = Label("Label", background.transform, title, 56, 0, width - 66, 50, 20, White);
            label.alignment = TextAnchor.MiddleLeft;
            SetSelectableColors(toggle, Control);
            toggle.onValueChanged.AddListener(value => { if (!refreshing) changed(value); });
            return toggle;
        }

        static void SetSelectableColors(Selectable selectable, Color normal)
        {
            var colors = selectable.colors;
            // Graphic.color provides the base color; ColorBlock multiplies it.
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.16f, 1.16f, 1.16f, 1f);
            colors.pressedColor = new Color(0.72f, 0.87f, 0.95f, 1f);
            colors.selectedColor = Color.white;
            colors.disabledColor = new Color(0.45f, 0.45f, 0.45f, 0.75f);
            colors.fadeDuration = 0.08f;
            selectable.colors = colors;
        }
    }
}
