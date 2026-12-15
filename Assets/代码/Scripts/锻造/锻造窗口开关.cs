using Game.InputSettings;
using UnityEngine;

namespace Game.Forging.Presentation
{
    [DisallowMultipleComponent]
    public sealed class 锻造窗口开关 : MonoBehaviour
    {
        [SerializeField] private GameObject forgingWindow;

        public bool IsOpen => forgingWindow != null && forgingWindow.activeSelf;

        private void Awake()
        {
            if (forgingWindow != null && forgingWindow != gameObject)
                forgingWindow.SetActive(false);
        }

        private void Update()
        {
            if (GameKeyboardInput.WasPressed(GameInputAction.Forging) && !GameplayUiInputGuard.BlocksWindowShortcuts)
                Toggle();
        }

        public void Toggle()
        {
            if (forgingWindow != null && forgingWindow != gameObject)
                forgingWindow.SetActive(!forgingWindow.activeSelf);
        }
    }
}
