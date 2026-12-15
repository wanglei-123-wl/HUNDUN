using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Cultivation.Presentation
{
    [DisallowMultipleComponent]
    public sealed class CultivationProgressPresenter : MonoBehaviour
    {
        [SerializeField] private GameSession session;
        [SerializeField] private TMP_Text progressText;
        [SerializeField] private Image cultivationFill;

        private void OnEnable()
        {
            if (session == null)
                session = FindObjectOfType<GameSession>();
            if (progressText != null)
            {
                progressText.enableAutoSizing = true;
                progressText.fontSizeMin = 8f;
                progressText.fontSizeMax = 36f;
                progressText.enableWordWrapping = false;
            }
            if (session != null)
            {
                session.LocalProgressionSnapshotChanged += HandleProgression;
                session.LocalWorldEntered += HandleWorldEntered;
            }
            if (NetworkManager.Instance != null)
                NetworkManager.Instance.OnDisconnected += HandleDisconnected;
            Render();
            if (session != null && session.LocalProgressionSnapshot == null)
                session.RequestProgressionSnapshot();
        }

        private void OnDisable()
        {
            if (session != null)
            {
                session.LocalProgressionSnapshotChanged -= HandleProgression;
                session.LocalWorldEntered -= HandleWorldEntered;
            }
            if (NetworkManager.Instance != null)
                NetworkManager.Instance.OnDisconnected -= HandleDisconnected;
        }

        private void Update() => Render();

        private void Render()
        {
            ProgressionSnapshotResult progression = session != null
                ? session.LocalProgressionSnapshot : null;
            long characterDbId = session != null
                ? session.LocalCharacterDbId : 0;
            CultivationProgressDisplay display =
                CultivationProgressDisplay.FromSnapshot(progression,
                    characterDbId, session != null && session.IsWorldReady);
            if (progressText != null && progressText.text != display.Progress)
                progressText.text = display.Progress;
            if (cultivationFill != null && cultivationFill.fillAmount != display.FillAmount)
                cultivationFill.fillAmount = display.FillAmount;
        }

        private void HandleProgression(ProgressionSnapshotResult result)
        {
            Render();
        }

        private void HandleWorldEntered(long epoch, long characterDbId)
        {
            Render();
        }

        private void HandleDisconnected(string reason)
        {
            if (progressText != null)
                progressText.text = "--/--";
            if (cultivationFill != null)
                cultivationFill.fillAmount = 0f;
        }
    }
}
