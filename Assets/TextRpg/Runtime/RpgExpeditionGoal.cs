using UnityEngine;
using UnityEngine.UI;

namespace MapGame.TextRpg
{
    // All labels and the acknowledgment panel are authored in the saved Map scene.
    public sealed class RpgExpeditionGoal : MonoBehaviour
    {
        [SerializeField] private RpgEventController controller;
        [SerializeField] private Text statusLabel;
        [SerializeField] private GameObject completionPanel;
        [SerializeField] private Text completionSummary;
        [SerializeField] private GameObject eventPanel;
        private float refreshAt;

        public bool IsComplete => controller != null && RpgExpeditionGoalRules.IsComplete(controller.Session);
        public int CompletedCount => controller == null ? 0 : controller.Session.CompletedCellCount;
        public string Status => RpgExpeditionGoalRules.Status(controller == null ? null : controller.Session);

        private void OnEnable() { RefreshGoal(); }
        private void Update()
        {
            if (Time.unscaledTime < refreshAt) return;
            refreshAt = Time.unscaledTime + 0.2f;
            RefreshGoal();
        }

        public void RefreshGoal()
        {
            if (statusLabel != null) statusLabel.text = Status;
            if (controller == null)
            {
                if (completionPanel != null) completionPanel.SetActive(false);
                return;
            }
            var session = controller.Session;
            bool show = IsComplete && !session.ExpeditionAcknowledged && session.Player.IsAlive
                && !session.HasPendingChoice && (eventPanel == null || !eventPanel.activeInHierarchy);
            if (completionPanel != null) completionPanel.SetActive(show);
            if (show && completionSummary != null) completionSummary.text = RpgExpeditionGoalRules.CompletionSummary(session);
        }

        public void AcknowledgeCompletion()
        {
            if (controller != null) controller.TryAcknowledgeExpedition(out _);
            RefreshGoal();
        }
    }
}
