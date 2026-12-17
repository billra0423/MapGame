using System.Text;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace MapGame.TextRpg
{
    // Every UI object and button callback is authored in the scene, not created here.
    public sealed class RpgEventPanel : MonoBehaviour
    {
        [SerializeField] private RpgEventController controller;
        [SerializeField] private GameObject panel;
        [SerializeField] private Text heading;
        [SerializeField] private Text narrative;
        [Header("Large event popup")]
        [SerializeField] private ScrollRect narrativeScroll;
        [SerializeField] private Image eventIllustration;
        [SerializeField] private Image eventObject;
        [SerializeField] private Sprite defaultIllustration;
        [Header("Combat display")]
        [SerializeField] private GameObject combatStatusPanel;
        [SerializeField] private Text combatStatus;
        [SerializeField] private Button combatFleeButton;
        private RpgEvent illustratedEvent;
        private int illustratedColumn = -1;
        private int illustratedRow = -1;
        private string displayedNarrative;
        private bool combatWasVisible;
        [SerializeField] private Text choiceContext;
        [SerializeField] private Text message;
        [SerializeField] private Text playerSummary;
        [SerializeField] private Button[] choiceButtons;
        [SerializeField] private Text[] choiceLabels;
        [SerializeField] private Button nextPageButton;
        [SerializeField] private Text nextPageLabel;
        [SerializeField] private GameObject continueButton;
        [Header("Bag and dedicated item slot (scene UI)")]
        [SerializeField] private Button[] bagButtons;
        [SerializeField] private Text[] bagLabels;
        [SerializeField] private Image[] bagIcons;
        [SerializeField] private Button bagPageButton;
        [SerializeField] private Text bagPageLabel;
        [SerializeField] private GameObject itemSlot;
        [SerializeField] private Text itemSlotLabel;
        [SerializeField] private Text itemUseHint;
        [SerializeField] private Button useItemButton;
        [SerializeField] private Image selectedItemIcon;
        [Header("Direct recovery from the bag")]
        [SerializeField] private Button recoveryButton;
        [SerializeField] private Text recoverySelection;
        [SerializeField] private Text recoveryFeedback;
        private readonly List<RpgItem> bagItems = new List<RpgItem>();
        private readonly HashSet<RpgItem> knownBagItems = new HashSet<RpgItem>();
        private RpgItem selectedItem;
        private int bagPage;
        private int page;
        private int PageSize => choiceButtons == null ? 0 : choiceButtons.Length;

        private void OnEnable() { Refresh(); }

        public void ShowEvent()
        {
            if (controller == null) return;
            SetRecoveryFeedback("");
            if (!string.IsNullOrEmpty(controller.Session.LastItemAttemptNarrative))
            {
                ShowItemAttempt();
                return;
            }
            page = 0;
            selectedItem = null;
            displayedNarrative = null;
            SetPanelVisible(true);
            if (message != null) message.text = controller.Session.IsInCombat
                ? "행동을 선택하면 한 턴이 진행됩니다. 전투가 끝나면 이동할 수 있습니다."
                : "선택을 완료하면 주변 칸으로 이동할 수 있습니다.";
            Refresh();
        }

        public void ShowItemAttempt()
        {
            if (controller == null) return;
            if (controller.Session.LastItemAttemptAdvanced) page = 0;
            SetPanelVisible(true);
            if (message != null) message.text = controller.Session.LastItemAttemptAdvanced
                ? "주변 상황이 달라졌습니다. 이어서 행동해 보세요."
                : "시도가 끝났습니다. 결과를 확인해 주세요.";
            Refresh();
        }

        public void ShowResult()
        {
            if (controller == null) return;
            SetRecoveryFeedback("");
            selectedItem = null;
            displayedNarrative = null;
            SetPanelVisible(true);
            if (message != null) message.text = controller.Player.IsAlive ? "이동 가능한 주변 칸이 표시됩니다." : "체력이 0입니다. 더 이상 이동할 수 없습니다.";
            Refresh();
        }

        public void ShowError()
        {
            if (controller == null) return;
            if (message != null) message.text = controller.LastError;
            Refresh();
        }

        public void CloseResult()
        {
            if (controller != null && !controller.Session.HasPendingChoice) SetPanelVisible(false);
        }

        public void ChooseSlot(int slot)
        {
            if (controller == null || slot < 0 || slot >= PageSize) return;
            var choices = controller.Session.CurrentChoices;
            page = ClampPage(page, choices == null ? 0 : choices.Count, PageSize);
            int index = page * PageSize + slot;
            if (choices != null && index < choices.Count) controller.Choose(index);
        }

        public void FleeCombat()
        {
            if (controller != null && controller.Session.IsInCombat) controller.Choose(3);
        }

        public void NextPage()
        {
            if (controller == null) return;
            var choices = controller.Session.CurrentChoices;
            int count = choices == null ? 0 : choices.Count;
            int pages = PageCount(count, PageSize);
            page = (ClampPage(page, count, PageSize) + 1) % pages;
            Refresh();
        }

        private void Refresh()
        {
            if (controller == null) return;
            RpgEventSession session = controller.Session;
            var choices = session.CurrentChoices;
            int count = choices == null ? 0 : choices.Count;
            bool pending = session.HasPendingChoice;
            bool combat = session.IsInCombat;
            page = combat ? 0 : ClampPage(page, count, PageSize);
            if (heading != null) heading.text = pending ? controller.Session.CurrentTitle : "탐험 결과";
            if (narrative != null && displayedNarrative != controller.Narrative)
            {
                displayedNarrative = controller.Narrative;
                narrative.text = displayedNarrative;
                if (narrativeScroll != null)
                {
                    Canvas.ForceUpdateCanvases();
                    LayoutRebuilder.ForceRebuildLayoutImmediate(narrative.rectTransform);
                    narrativeScroll.StopMovement();
                    bool latestCombat = (combat && session.Combat.Round > 1) || (!pending && combatWasVisible);
                    narrativeScroll.verticalNormalizedPosition = latestCombat ? 0f : 1f;
                }
            }
            RefreshIllustration();
            if (choiceContext != null) choiceContext.text = !pending ? "" : combat ? "전투 행동 · 공격 / 방어 / 기술 / 도주"
                : session.IsSpecialInteraction ? "아이템 특수 상호작용 · 아래에서 행동을 선택하세요" : "기본 선택지 · 아이템을 사용하지 않습니다";
            if (continueButton != null) continueButton.SetActive(!pending);
            RefreshCombat(combat);
            LayoutChoices(combat);
            for (int slot = 0; slot < PageSize; slot++)
            {
                Button button = choiceButtons[slot];
                if (button == null) continue;
                int index = page * PageSize + slot;
                bool visible = pending && index < count;
                button.gameObject.SetActive(visible);
                if (!visible) continue;
                bool canChoose = session.CanChoose(index, out string reason);
                button.interactable = canChoose;
                if (choiceLabels != null && slot < choiceLabels.Length && choiceLabels[slot] != null)
                {
                    EventChoice choice = choices[index];
                    var label = new StringBuilder(choice == null ? "잘못된 선택지" : choice.label);
                    if (combat && index == 1) label.Append(" · 집중 +1");
                    if (combat && index == 2) label.Append(" · 집중 1 사용");
                    if (!canChoose) label.Append("\n").Append(reason);
                    choiceLabels[slot].text = label.ToString();
                }
            }
            bool multiplePages = pending && !combat && PageSize > 0 && count > PageSize;
            if (nextPageButton != null) nextPageButton.gameObject.SetActive(multiplePages);
            if (nextPageLabel != null && multiplePages)
                nextPageLabel.text = $"다음 선택지 ({page + 1}/{PageCount(count, PageSize)})";
            RefreshSummary();
            RefreshBag();
            combatWasVisible = combat;
        }

        private void RefreshCombat(bool active)
        {
            if (combatStatusPanel != null) combatStatusPanel.SetActive(active);
            if (combatFleeButton != null)
            {
                combatFleeButton.gameObject.SetActive(active);
                combatFleeButton.interactable = active && controller.Session.CanChoose(3, out _);
                if (active)
                {
                    PositionCombatChoice(combatFleeButton.GetComponent<RectTransform>(), 3);
                    var label = combatFleeButton.GetComponentInChildren<Text>();
                    if (label != null) label.text = $"도주 ({controller.Session.EscapeChance}%)";
                }
            }
            if (!active || combatStatus == null) return;
            var definition = controller.CurrentEvent.combat;
            var state = controller.Session.Combat;
            RpgPlayerState player = controller.Player;
            combatStatus.text = $"{definition.enemyName}\nHP {state.EnemyHealth}/{definition.maxHealth} · 공격 {definition.attack}\n"
                + $"{state.Round}턴 · 집중 {state.Focus}/{definition.focus}\n공격 {player.PhysicalAttack} · 기술 {player.SkillPower}\n"
                + $"방어 {player.Armor} · 치명 {player.CriticalChance}%\n방어: 피해 절반 · 집중 +1";
        }

        private void LayoutChoices(bool combat)
        {
            if (choiceButtons == null) return;
            for (int i = 0; i < choiceButtons.Length; i++)
            {
                if (choiceButtons[i] == null) continue;
                var rect = choiceButtons[i].GetComponent<RectTransform>();
                if (combat) PositionCombatChoice(rect, i);
                else
                {
                    rect.anchorMin = Vector2.zero;
                    rect.anchorMax = new Vector2(1, 0);
                    rect.offsetMin = new Vector2(20, 120 - i * 48);
                    rect.offsetMax = new Vector2(-20, 162 - i * 48);
                }
            }
        }

        private static void PositionCombatChoice(RectTransform rect, int index)
        {
            int column = index % 2;
            float bottom = index < 2 ? 110 : 48;
            rect.anchorMin = new Vector2(column * 0.5f, 0);
            rect.anchorMax = new Vector2((column + 1) * 0.5f, 0);
            rect.offsetMin = new Vector2(column == 0 ? 20 : 6, bottom);
            rect.offsetMax = new Vector2(column == 0 ? -6 : -20, bottom + 48);
        }

        private void SetPanelVisible(bool visible)
        {
            if (panel != null) panel.SetActive(visible);
        }

        private void RefreshIllustration()
        {
            // Keep the just-resolved event's picture while its outcome is being read.
            if (controller.CurrentEvent != null)
            {
                illustratedEvent = controller.CurrentEvent;
                illustratedColumn = controller.Column;
                illustratedRow = controller.Row;
            }
            else if (controller.Column != illustratedColumn || controller.Row != illustratedRow)
                illustratedEvent = null;
            if (eventIllustration != null)
            {
                eventIllustration.sprite = illustratedEvent != null && illustratedEvent.illustrationBackground != null
                    ? illustratedEvent.illustrationBackground : defaultIllustration;
                eventIllustration.enabled = eventIllustration.sprite != null;
            }
            if (eventObject == null) return;
            eventObject.sprite = illustratedEvent == null ? null : illustratedEvent.illustrationObject;
            eventObject.enabled = eventObject.sprite != null;
            if (!eventObject.enabled) return;
            RectTransform rect = eventObject.rectTransform;
            rect.anchorMin = new Vector2(illustratedEvent.illustrationObjectX - illustratedEvent.illustrationObjectSize * 0.5f,
                illustratedEvent.illustrationObjectY - illustratedEvent.illustrationObjectSize * 0.5f);
            rect.anchorMax = rect.anchorMin + Vector2.one * illustratedEvent.illustrationObjectSize;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        private static int PageCount(int count, int size)
            => count <= 0 || size <= 0 ? 1 : 1 + (count - 1) / size;

        private static int ClampPage(int current, int count, int size)
            => System.Math.Max(0, System.Math.Min(current, PageCount(count, size) - 1));

        private void RefreshSummary()
        {
            if (controller == null || playerSummary == null) return;
            RpgPlayerState player = controller.Player;
            var text = new StringBuilder($"HP {player.Health}/{player.MaxHealth}\n힘 {player.GetStat(RpgStat.Strength)}  민첩 {player.GetStat(RpgStat.Agility)}\n지능 {player.GetStat(RpgStat.Intelligence)}  행운 {player.GetStat(RpgStat.Luck)}");
            text.Append($"\n공격 {player.PhysicalAttack}  기술 {player.SkillPower}\n방어 {player.Armor}  치명 {player.CriticalChance}%");
            playerSummary.text = text.ToString();
        }

        public void SelectBagSlot(int slot)
        {
            if (controller == null || bagButtons == null || slot < 0 || slot >= bagButtons.Length) return;
            int index = bagPage * bagButtons.Length + slot;
            if (index >= bagItems.Count) return;
            selectedItem = bagItems[index];
            SetRecoveryFeedback("");
            RefreshItemSlot();
        }

        public void ClearItemSlot() { selectedItem = null; SetRecoveryFeedback(""); RefreshItemSlot(); }

        public void UseSelectedRecoveryItem()
        {
            if (controller == null) return;
            RpgItem item = selectedItem;
            if (controller.TryUseRecoveryItem(item, out string feedback) &&
                controller.Player.CountItem(item) > 0 && controller.Player.IsAlive)
                selectedItem = item;
            SetRecoveryFeedback(feedback);
            RefreshSummary();
            RefreshBag();
        }

        private void SetRecoveryFeedback(string value)
        {
            if (recoveryFeedback != null) recoveryFeedback.text = value;
        }

        public void UseSelectedItem()
        {
            // Validation happens in the session as well; UI selection never consumes anything.
            if (controller != null) controller.UseItem(selectedItem);
        }

        public void NextBagPage()
        {
            if (controller == null || bagButtons == null || bagButtons.Length == 0) return;
            bagPage = (ClampPage(bagPage, bagItems.Count, bagButtons.Length) + 1) % PageCount(bagItems.Count, bagButtons.Length);
            RefreshBag();
        }

        private void RefreshBag()
        {
            if (controller == null) return;
            bagItems.Clear();
            knownBagItems.Clear();
            foreach (ItemAmount stack in controller.Player.Inventory)
                if (stack != null && stack.item != null && stack.amount > 0 && knownBagItems.Add(stack.item)) bagItems.Add(stack.item);
            int size = bagButtons == null ? 0 : bagButtons.Length;
            int pages = PageCount(bagItems.Count, size);
            bagPage = ClampPage(bagPage, bagItems.Count, size);
            for (int slot = 0; slot < size; slot++)
            {
                int index = bagPage * size + slot;
                RpgItem item = index < bagItems.Count ? bagItems[index] : null;
                if (bagButtons[slot] != null) bagButtons[slot].interactable = item != null;
                if (bagLabels != null && slot < bagLabels.Length && bagLabels[slot] != null)
                    bagLabels[slot].text = item == null ? "비어 있음" : $"{item.displayName}\n×{controller.Player.CountItem(item)}";
                if (bagIcons != null && slot < bagIcons.Length && bagIcons[slot] != null)
                {
                    bagIcons[slot].sprite = item == null ? null : item.icon;
                    bagIcons[slot].enabled = item != null && item.icon != null;
                }
            }
            if (bagPageButton != null) bagPageButton.gameObject.SetActive(pages > 1);
            if (bagPageLabel != null) bagPageLabel.text = $"가방 {bagPage + 1}/{pages} →";
            RefreshItemSlot();
        }

        private void RefreshItemSlot()
        {
            if (controller == null) return;
            if (selectedItem != null && controller.Player.CountItem(selectedItem) == 0) selectedItem = null;
            if (recoveryButton != null)
            {
                recoveryButton.interactable = controller.Session.CanUseRecoveryItem(selectedItem, out string reason);
                if (recoverySelection != null)
                    recoverySelection.text = selectedItem == null ? "가방에서 회복 아이템 선택"
                        : recoveryButton.interactable
                            ? $"{selectedItem.displayName} · HP +{System.Math.Min(selectedItem.selfHeal, controller.Player.MaxHealth - controller.Player.Health)}"
                            : reason;
                if (recoveryFeedback != null && string.IsNullOrEmpty(recoveryFeedback.text) && controller.Session.IsInCombat)
                    recoveryFeedback.text = "전투 중 1턴 사용";
            }
            bool available = controller.Session.HasPendingChoice && !controller.Session.IsInCombat;
            if (itemSlot != null) itemSlot.SetActive(available);
            if (itemSlotLabel != null) itemSlotLabel.text = selectedItem == null ? "사용할 아이템\n가방에서 선택" : $"{selectedItem.displayName} ×{controller.Player.CountItem(selectedItem)}\n{selectedItem.description}";
            bool canUse = controller.Session.CanUseItem(selectedItem, out _);
            if (useItemButton != null) useItemButton.interactable = canUse;
            if (itemUseHint != null)
            {
                itemUseHint.text = !available ? "지금은 주변을 살펴보고 있습니다."
                    : selectedItem == null ? "가방에서 물건을 골라 직접 시도해 보세요."
                    : "사용 결과는 시도한 뒤 알 수 있습니다. 실패하면 물건을 잃고 사건이 끝납니다.";
            }
            if (selectedItemIcon != null)
            {
                selectedItemIcon.sprite = selectedItem == null ? null : selectedItem.icon;
                selectedItemIcon.enabled = selectedItem != null && selectedItem.icon != null;
            }
        }
    }
}
