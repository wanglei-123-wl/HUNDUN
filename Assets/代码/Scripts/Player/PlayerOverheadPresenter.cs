using TMPro;
using UnityEngine;
using UnityEngine.UI;

[DefaultExecutionOrder(100)]
[DisallowMultipleComponent]
public sealed class PlayerOverheadPresenter : MonoBehaviour
{
    [SerializeField] private TMP_Text nicknameText;
    [SerializeField] private RectTransform overheadCanvas;
    [SerializeField] private float headClearance = 0.25f;

    private Animator modelAnimator;
    private Transform head;
    private bool headResolved;
    private Vector3 fallbackLocalPosition;

    public void BindModel(Animator animator, Vector3 fallbackOffset)
    {
        if (!ReferenceEquals(modelAnimator, animator))
        {
            modelAnimator = animator;
            head = null;
            headResolved = false;
        }

        fallbackLocalPosition = fallbackOffset;
        transform.localPosition = fallbackLocalPosition;
    }

    public void SetNickname(string nickname)
    {
        if (nicknameText == null) return;
        nicknameText.text = nickname?.Trim() ?? string.Empty;
        nicknameText.enabled = nicknameText.text.Length != 0;
    }

    internal void ConfigureForLocalPlayer()
    {
        SetNickname(null);
        if (nicknameText != null)
            nicknameText.color = Color.green;
        if (overheadCanvas != null && overheadCanvas.TryGetComponent(out GraphicRaycaster raycaster))
            raycaster.enabled = false;
    }

    private void LateUpdate()
    {
        if (!headResolved && modelAnimator != null && modelAnimator.isInitialized)
        {
            headResolved = true;
            if (modelAnimator.isHuman && modelAnimator.avatar != null && modelAnimator.avatar.isValid)
                head = modelAnimator.GetBoneTransform(HumanBodyBones.Head);
        }

        if (head == null || overheadCanvas == null)
        {
            transform.localPosition = fallbackLocalPosition;
            return;
        }

        // Move the shared panel without changing the authored text and bar layout.
        transform.position += head.position + Vector3.up * headClearance - overheadCanvas.position;
    }
}
