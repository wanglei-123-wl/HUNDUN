using System.Collections;
using TMPro;
using UnityEngine;

namespace Game.UI.Notice
{
    [DisallowMultipleComponent]
    public sealed class UnifiedNoticeController : MonoBehaviour
    {
        [SerializeField] private GameObject displayRoot;
        [SerializeField] private TMP_Text noticeText;
        [SerializeField, Min(0.1f)] private float visibleDuration = 2f;

        private Coroutine hideCoroutine;
        private bool initialized;

        internal bool IsReadyForNotice => initialized && !displayRoot.activeSelf
            && (displayRoot.transform.parent == null || displayRoot.transform.parent.gameObject.activeInHierarchy);

        private void Awake()
        {
            if (displayRoot == null)
            {
                displayRoot = gameObject;
            }

            if (noticeText == null)
            {
                Transform textTransform = transform.Find("Text (TMP)");
                if (textTransform != null)
                {
                    noticeText = textTransform.GetComponent<TMP_Text>();
                }
            }

            if (noticeText == null)
            {
                noticeText = GetComponentInChildren<TMP_Text>(true);
            }

            if (noticeText == null)
            {
                Debug.LogError(
                    "[UI] Unified notice needs a child TMP_Text reference.", this);
                enabled = false;
                return;
            }

            noticeText.raycastTarget = false;
            noticeText.text = string.Empty;
            initialized = true;
            SetVisible(false);
        }

        public void Show(string message) => Show(message, null);

        internal void Show(string message, float? durationOverride)
        {
            if (!initialized || string.IsNullOrWhiteSpace(message))
            {
                return;
            }

            noticeText.text = message.Trim();
            SetVisible(true);

            if (hideCoroutine != null)
            {
                StopCoroutine(hideCoroutine);
                hideCoroutine = null;
            }

            float duration = durationOverride ?? visibleDuration;
            if (isActiveAndEnabled && duration > 0f)
            {
                hideCoroutine = StartCoroutine(HideAfterDelay(duration));
            }
        }

        public void Hide()
        {
            if (hideCoroutine != null)
            {
                StopCoroutine(hideCoroutine);
                hideCoroutine = null;
            }

            if (noticeText != null)
            {
                noticeText.text = string.Empty;
            }

            SetVisible(false);
        }

        private IEnumerator HideAfterDelay(float duration)
        {
            yield return new WaitForSecondsRealtime(duration);
            hideCoroutine = null;
            Hide();
        }

        private void SetVisible(bool visible)
        {
            if (displayRoot != null)
            {
                displayRoot.SetActive(visible);
            }
        }
    }
}
