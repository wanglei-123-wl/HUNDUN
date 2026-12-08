using System.Globalization;
using UnityEngine;
using UnityEngine.UI;

public sealed class RemotePlayerHealthBarPresenter : MonoBehaviour
{
    [SerializeField] private Image fillImage;
    [SerializeField] private Image backgroundImage;

    private CombatStateStore stateStore;
    private CombatEntityKey entityKey;
    private bool subscribed;
    private bool bound;

    private void Awake()
    {
        ResolveViewReferences();
        SetVisible(false);
    }

    private void OnEnable()
    {
        Subscribe();
        if (bound) RefreshFromStore();
    }

    private void OnDisable()
    {
        Unsubscribe();
    }

    public void Bind(CombatStateStore store, long characterDbId, bool isLocalPlayer = false)
    {
        Unsubscribe();
        stateStore = store != null ? store : FindObjectOfType<CombatStateStore>();
        entityKey = new CombatEntityKey("player", characterDbId.ToString(CultureInfo.InvariantCulture));
        bound = characterDbId > 0 && entityKey.IsValid;
        ResolveViewReferences();
        // The shared bar container is rotated 180 degrees, so local right appears on screen left.
        if (isLocalPlayer && fillImage != null && fillImage.type == Image.Type.Filled
            && fillImage.fillMethod == Image.FillMethod.Horizontal)
            fillImage.fillOrigin = (int)Image.OriginHorizontal.Right;
        Subscribe();
        RefreshFromStore();
    }

    private void HandleStateChanged(CombatEntityKey changedKey, CombatStateData state)
    {
        if (bound && changedKey.Equals(entityKey)) ApplyAuthoritativeState(state);
    }

    private void RefreshFromStore()
    {
        if (!bound || stateStore == null
            || !stateStore.TryGetState(entityKey.EntityType, entityKey.EntityId, out CombatStateData state))
        {
            SetVisible(false);
            return;
        }

        ApplyAuthoritativeState(state);
    }

    private void ApplyAuthoritativeState(CombatStateData state)
    {
        if (state == null || state.MaxHp <= 0)
        {
            SetVisible(false);
            return;
        }

        ResolveViewReferences();
        if (fillImage == null)
        {
            SetVisible(false);
            return;
        }

        fillImage.fillAmount = Mathf.Clamp01(state.Hp / (float)state.MaxHp);
        SetVisible(true);
    }

    private void Subscribe()
    {
        if (!isActiveAndEnabled || !bound || subscribed || stateStore == null) return;
        stateStore.StateChanged += HandleStateChanged;
        subscribed = true;
    }

    private void Unsubscribe()
    {
        if (!subscribed || stateStore == null) return;
        stateStore.StateChanged -= HandleStateChanged;
        subscribed = false;
    }

    private void ResolveViewReferences()
    {
        if (fillImage == null)
        {
            foreach (Image image in GetComponentsInChildren<Image>(true))
            {
                if (image.type != Image.Type.Filled) continue;
                fillImage = image;
                break;
            }
        }

        if (backgroundImage == null && fillImage != null && fillImage.transform.parent != null)
            backgroundImage = fillImage.transform.parent.GetComponent<Image>();
    }

    private void SetVisible(bool visible)
    {
        if (fillImage != null) fillImage.enabled = visible;
        if (backgroundImage != null) backgroundImage.enabled = visible;
    }
}
