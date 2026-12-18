using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Game.InputSettings
{
    [DefaultExecutionOrder(-1200)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Canvas), typeof(CanvasScaler))]
    public sealed class OperationSettingsWindow : MonoBehaviour
    {
        [SerializeField] private RectTransform background;
        [SerializeField] private TMP_FontAsset font;
        [SerializeField] private StandaloneInputModule inputModule;

        [SerializeField] private RectTransform modal;
        [SerializeField] private RectTransform dialog;
        [SerializeField] private Button entryButton;
        [SerializeField] private Button categoryButton;
        [SerializeField] private Button restoreButton;
        [SerializeField] private Button closeButton;
        [SerializeField] private Button dialogConfirm;
        [SerializeField] private Button dialogCancel;
        [SerializeField] private TMP_Text dialogTitle;
        [SerializeField] private TMP_Text dialogMessage;
        [SerializeField] private TMP_Text dialogConfirmText;
        [SerializeField] private TMP_Text statusText;
        [SerializeField] private List<BindingControl> bindingLabels = new List<BindingControl>();

        [SerializeField] private RectTransform operationPage;
        [SerializeField] private Button displayCategoryButton;
        [SerializeField] private RectTransform displayPage;
        [SerializeField] private Button fullscreenButton;
        [SerializeField] private Button windowedButton;
        [SerializeField] private TMP_Text fullscreenLabel;
        [SerializeField] private TMP_Text windowedLabel;
        [SerializeField] private TMP_Text displayStatus;

        [Serializable]
        private sealed class BindingControl
        {
            public GameInputAction Action;
            public int Slot;
            public Button Button;
            public TMP_Text Label;
        }

        private GameInputSettings settings;
        private GameMenuKeyboardInput keyboardAdapter;
        private TMP_FontAsset runtimeFont;
        private bool showEntryWhenClosed;
        private GameObject previousSelection;
        private InputActionDefinition recording;
        private int recordingSlot;
        private int recordingStarted;
        private KeyCode pendingModifier;
        private KeyCode pendingMouse;
        private BindingModifiers pendingMouseModifiers;
        private bool showingDisplay;
        private bool? displayedWindowed;

        private void Awake()
        {
            if (background == null || modal == null || dialog == null || entryButton == null
                || categoryButton == null || restoreButton == null || closeButton == null
                || dialogConfirm == null || dialogCancel == null || dialogTitle == null
                || dialogMessage == null || dialogConfirmText == null || statusText == null)
            {
                Debug.LogError("设置界面缺少场景引用", this);
                if (modal != null) modal.gameObject.SetActive(false);
                enabled = false;
                return;
            }

            settings = GameInputSettings.Current;
            InitializeRuntimeFont();
            entryButton.onClick.AddListener(Open);
            categoryButton.onClick.AddListener(SelectOperationSettings);
            restoreButton.onClick.AddListener(ShowRestoreDialog);
            closeButton.onClick.AddListener(Close);
            dialogConfirm.onClick.AddListener(ConfirmDialog);
            dialogCancel.onClick.AddListener(CloseDialog);
            foreach (BindingControl control in bindingLabels)
            {
                InputActionDefinition definition = InputActionCatalog.Get(control.Action);
                int slot = control.Slot;
                control.Button.onClick.AddListener(() => BeginCapture(definition, slot));
            }
            if (displayCategoryButton != null && operationPage != null && displayPage != null
                && fullscreenButton != null && windowedButton != null && fullscreenLabel != null
                && windowedLabel != null && displayStatus != null)
            {
                displayCategoryButton.onClick.AddListener(SelectDisplaySettings);
                fullscreenButton.onClick.AddListener(() => SetDisplayMode(false));
                windowedButton.onClick.AddListener(() => SetDisplayMode(true));
                displayCategoryButton.gameObject.SetActive(true);
            }

            dialog.gameObject.SetActive(false);
            modal.gameObject.SetActive(false);
            showEntryWhenClosed = entryButton.gameObject.activeSelf;
        }

        private void InitializeRuntimeFont()
        {
            TMP_FontAsset source = font != null ? font : TMP_Settings.defaultFontAsset;
            if (source == null || source.sourceFontFile == null) return;
            runtimeFont = TMP_FontAsset.CreateFontAsset(source.sourceFontFile);
            if (runtimeFont == null) return;

            // Static captions keep their authored font. The labels below can receive new text while playing.
            foreach (BindingControl control in bindingLabels)
                control.Label.font = runtimeFont;
            statusText.font = runtimeFont;
            dialogTitle.font = runtimeFont;
            dialogMessage.font = runtimeFont;
            dialogConfirmText.font = runtimeFont;
            if (displayCategoryButton != null)
                foreach (TMP_Text text in displayCategoryButton.GetComponentsInChildren<TMP_Text>(true))
                    text.font = runtimeFont;
            if (displayPage != null)
                foreach (TMP_Text text in displayPage.GetComponentsInChildren<TMP_Text>(true))
                    text.font = runtimeFont;
        }

        private void Start()
        {
            if (inputModule == null) return;
            keyboardAdapter = inputModule.gameObject.AddComponent<GameMenuKeyboardInput>();
            keyboardAdapter.Bind(inputModule);
        }

        private void Update()
        {
            GameKeyboardInput.RefreshConsumedKeys();
            if (!modal.gameObject.activeSelf)
            {
                if (!GameplayUiInputGuard.BlocksWindowShortcuts
                    && GameKeyboardInput.WasPressed(GameInputAction.OpenSettings)) Open();
                return;
            }

            if (recording != null)
            {
                if (recordingStarted != Time.frameCount
                    && TryReadBinding(out InputBinding binding))
                {
                    GameKeyboardInput.EatPressedKey(binding.key);
                    GameKeyboardInput.EatPressedKey(binding.secondMouseButton);
                    ApplyBinding(binding);
                }
                return;
            }

            if (showingDisplay) RefreshDisplayMode();

            if (GameKeyboardInput.WasPressed(GameInputAction.OpenSettings))
            {
                Close();
                return;
            }

            if (GameKeyboardInput.WasPressed(GameInputAction.BackOrMenu))
            {
                if (dialog.gameObject.activeSelf) CloseDialog();
                else Close();
            }
        }

        private void OnDisable()
        {
            if (modal != null && modal.gameObject.activeSelf) Close();
        }

        private void OnDestroy()
        {
            if (inputModule != null && inputModule.inputOverride == keyboardAdapter)
                inputModule.inputOverride = null;
            if (keyboardAdapter != null) Destroy(keyboardAdapter);
            if (runtimeFont != null)
            {
                foreach (Texture2D atlas in runtimeFont.atlasTextures)
                    if (atlas != null) Destroy(atlas);
                if (runtimeFont.material != null) Destroy(runtimeFont.material);
                Destroy(runtimeFont);
            }
        }

        internal bool CanOpen => isActiveAndEnabled && settings != null && modal != null
            && !modal.gameObject.activeSelf && !GameplayUiInputGuard.BlocksWorldActions;

        internal void Open()
        {
            if (!CanOpen) return;
            previousSelection = EventSystem.current?.currentSelectedGameObject;
            modal.gameObject.SetActive(true);
            entryButton.gameObject.SetActive(false);
            GameKeyboardInput.SetSettingsOpen(true);
            GameplayUiInputGuard.RegisterModal(modal.gameObject);
            RefreshLabels();
            statusText.text = settings.LoadWarning ?? "";
            SelectOperationSettings();
        }

        private void Close()
        {
            CloseDialog();
            GameKeyboardInput.SetSettingsOpen(false);
            GameplayUiInputGuard.UnregisterModal(modal.gameObject);
            modal.gameObject.SetActive(false);
            entryButton.gameObject.SetActive(showEntryWhenClosed);
            EventSystem.current?.SetSelectedGameObject(
                previousSelection != null && previousSelection.activeInHierarchy ? previousSelection : null);
            previousSelection = null;
        }

        private void BeginCapture(InputActionDefinition definition, int slot)
        {
            recording = definition;
            recordingSlot = slot;
            recordingStarted = Time.frameCount;
            pendingModifier = KeyCode.None;
            pendingMouse = KeyCode.None;
            GameKeyboardInput.CapturingBinding = true;
            ClientDisplayMode.SetShortcutBlocked(true);
            dialogTitle.text = "修改键位";
            string prompt = definition.Action == GameInputAction.MouseForward
                ? "按一个键，或同时按住两个鼠标键。"
                : "请按键盘、鼠标键，或滚动滚轮。";
            dialogMessage.text = $"「{definition.DisplayName}」{SlotName(slot)}\n{prompt}";
            dialogConfirmText.text = "清除绑定";
            dialog.gameObject.SetActive(true);
        }

        private bool TryReadBinding(out InputBinding binding)
        {
            if (pendingMouse != KeyCode.None && Input.GetKeyUp(pendingMouse))
            {
                binding = InputBinding.ForKey(pendingMouse, pendingMouseModifiers);
                pendingMouse = KeyCode.None;
                return true;
            }
            if (pendingMouse != KeyCode.None && !Input.GetKey(pendingMouse))
                pendingMouse = KeyCode.None;

            for (int button = 0; button <= (int)KeyCode.Mouse6 - (int)KeyCode.Mouse0; button++)
            {
                KeyCode key = GamePointerInput.MouseKey(button);
                if (!Input.GetKeyDown(key) || (button == 0 && IsOverDialogButton())) continue;
                if (pendingMouse == KeyCode.None)
                {
                    pendingMouse = key;
                    pendingMouseModifiers = GameKeyboardInput.ReadModifiers();
                }
                else if (key != pendingMouse && recording.Action == GameInputAction.MouseForward
                    && pendingMouseModifiers == BindingModifiers.None)
                {
                    binding = InputBinding.MouseChord(pendingMouse, key);
                    pendingMouse = KeyCode.None;
                    return true;
                }
            }

            float wheel = Input.mouseScrollDelta.y;
            if (wheel != 0f)
            {
                GamePointerInput.ConsumeScroll();
                binding = InputBinding.Wheel(wheel > 0f);
                return true;
            }
            return GameKeyboardInput.TryReadCandidate(ref pendingModifier, out binding);
        }

        private bool IsOverDialogButton() =>
            RectTransformUtility.RectangleContainsScreenPoint((RectTransform)dialogConfirm.transform, Input.mousePosition)
            || RectTransformUtility.RectangleContainsScreenPoint((RectTransform)dialogCancel.transform, Input.mousePosition);

        private void ConfirmDialog()
        {
            if (recording != null)
            {
                ApplyBinding(default);
                return;
            }
            if (!settings.TryRestoreDefaults(out string error))
            {
                dialogMessage.text = error;
                return;
            }
            CloseDialog();
            RefreshLabels();
            statusText.text = "已恢复默认键位";
        }

        private void ApplyBinding(InputBinding binding)
        {
            if (!settings.TrySetBinding(recording.Action, recordingSlot, binding, out string error))
            {
                dialogMessage.text = error + "\n请按其他键继续修改。";
                return;
            }

            statusText.text = $"{recording.DisplayName}  ·  {SlotName(recordingSlot)}  ·  {binding.DisplayName}";
            CloseDialog();
            RefreshLabels();
        }

        private void ShowRestoreDialog()
        {
            dialogTitle.text = "恢复默认";
            dialogMessage.text = "恢复全部默认键位？";
            dialogConfirmText.text = "恢复默认";
            dialog.gameObject.SetActive(true);
            EventSystem.current?.SetSelectedGameObject(dialogConfirm.gameObject);
        }

        private void CloseDialog()
        {
            if (!dialog.gameObject.activeSelf) return;
            if (pendingModifier != KeyCode.None) GameKeyboardInput.EatPressedKey(pendingModifier);
            if (pendingMouse != KeyCode.None) GameKeyboardInput.EatPressedKey(pendingMouse);
            pendingModifier = KeyCode.None;
            pendingMouse = KeyCode.None;
            if (recording != null) ClientDisplayMode.SetShortcutBlocked(false);
            recording = null;
            GameKeyboardInput.CapturingBinding = false;
            dialog.gameObject.SetActive(false);
            EventSystem.current?.SetSelectedGameObject(categoryButton.gameObject);
        }

        private void RefreshLabels()
        {
            foreach (var entry in bindingLabels)
                entry.Label.text = settings.GetBinding(entry.Action, entry.Slot).DisplayName;
        }

        private void SelectOperationSettings()
        {
            ShowDisplayPage(false);
            EventSystem.current?.SetSelectedGameObject(categoryButton.gameObject);
        }

        private void SelectDisplaySettings()
        {
            ShowDisplayPage(true);
            displayStatus.text = "";
            RefreshDisplayMode(force: true);
            EventSystem.current?.SetSelectedGameObject(displayCategoryButton.gameObject);
        }

        private void ShowDisplayPage(bool show)
        {
            showingDisplay = show;
            if (operationPage != null) operationPage.gameObject.SetActive(!show);
            if (displayPage != null) displayPage.gameObject.SetActive(show);
            restoreButton.gameObject.SetActive(!show);
            statusText.gameObject.SetActive(!show);
        }

        private void SetDisplayMode(bool windowed)
        {
            if (!ClientDisplayMode.TrySetWindowed(windowed))
            {
                displayStatus.text = "无法切换显示模式，请重试。";
                return;
            }
            displayStatus.text = "";
            RefreshDisplayMode(force: true);
        }

        private void RefreshDisplayMode(bool force = false)
        {
            bool? windowed = ClientDisplayMode.Windowed;
            if (!force && windowed == displayedWindowed) return;
            displayedWindowed = windowed;
            fullscreenButton.interactable = windowed.HasValue;
            windowedButton.interactable = windowed.HasValue;
            fullscreenLabel.text = windowed == false ? "无边框全屏（当前）" : "无边框全屏";
            windowedLabel.text = windowed == true ? "窗口模式（当前）" : "窗口模式";
            displayStatus.text = windowed.HasValue ? "" : "请在支持窗口切换的 Windows 客户端中使用。";
        }

        private static string SlotName(int slot) => slot == 0 ? "主键" : slot == 1 ? "备用键" : "补充键";
    }
}
