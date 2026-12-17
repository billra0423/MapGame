using UnityEngine;
using UnityEngine.UI;

namespace MapGame.TextRpg
{
    // Scene-authored controls for progress. Map drawings and notebook pages remain personal records.
    public sealed class RpgProgressPanel : MonoBehaviour
    {
        [SerializeField] private RpgEventController controller;
        [SerializeField] private Text statusLabel;
        [SerializeField] private Button continueButton;
        [SerializeField] private Text newExplorationLabel;
        [SerializeField] private GameObject cancelButton;
        private bool confirmingNewExploration;
        private float confirmationExpires;
        private float refreshAt;

        private void OnEnable() { CancelNewExploration(); }

        private void Update()
        {
            if (confirmingNewExploration && Time.unscaledTime >= confirmationExpires) CancelNewExploration();
            if (Time.unscaledTime < refreshAt) return;
            refreshAt = Time.unscaledTime + 0.2f;
            Refresh();
        }

        public void SaveProgress()
        {
            CancelNewExploration();
            if (controller != null) controller.SaveProgress();
            Refresh();
        }

        public void ContinueExploration()
        {
            CancelNewExploration();
            if (controller != null) controller.ContinueExploration();
            Refresh();
        }

        public void RequestNewExploration()
        {
            if (!confirmingNewExploration)
            {
                confirmingNewExploration = true;
                confirmationExpires = Time.unscaledTime + 10f;
            }
            else
            {
                confirmingNewExploration = false;
                if (controller != null) controller.NewExploration();
            }
            Refresh();
        }

        public void CancelNewExploration()
        {
            confirmingNewExploration = false;
            Refresh();
        }

        private void Refresh()
        {
            if (newExplorationLabel != null) newExplorationLabel.text = confirmingNewExploration ? "시작 확인" : "새 탐험";
            if (cancelButton != null) cancelButton.SetActive(confirmingNewExploration);
            if (continueButton != null) continueButton.interactable = controller != null && controller.HasSavedProgress;
            if (statusLabel != null) statusLabel.text = confirmingNewExploration
                ? "기존 탐험 저장을 교체할까요?\n지도·공책의 기록은 유지됩니다."
                : controller == null ? "" : controller.SaveStatus;
        }
    }
}
