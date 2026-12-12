using System;
using TMPro;
using Unity.Services.Multiplayer;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// One match in the Join list: name, password yes/no, players like "1/4".
/// Click it to select it. Put this on the row prefab (root needs a Button).
/// </summary>
[RequireComponent(typeof(Button))]
public class Session_Row : MonoBehaviour
{
    [SerializeField] private TextMeshProUGUI nameText;
    [SerializeField] private TextMeshProUGUI playersText;
    [Tooltip("Text that says if it needs a password (optional if you use the lock icon).")]
    [SerializeField] private TextMeshProUGUI passwordText;
    [Tooltip("Optional lock icon, shown only when the match has a password.")]
    [SerializeField] private GameObject lockIcon;

    [Header("Selection")]
    [Tooltip("Row background, tinted when selected.")]
    [SerializeField] private Image background;
    [SerializeField] private Color normalColor = new Color(1f, 1f, 1f, 0.08f);
    [SerializeField] private Color selectedColor = new Color(1f, 0.75f, 0.2f, 0.45f);

    public ISessionInfo Info { get; private set; }

    public void Setup(ISessionInfo info, Action<Session_Row> onClick)
    {
        Info = info;

        int players = info.MaxPlayers - info.AvailableSlots;
        if (nameText != null) nameText.text = info.Name;
        if (playersText != null) playersText.text = $"{players}/{info.MaxPlayers}";
        if (passwordText != null) passwordText.text = info.HasPassword ? Loc.Get("session.password", "Password") : Loc.Get("session.open", "Open");
        if (lockIcon != null) lockIcon.SetActive(info.HasPassword);

        Button button = GetComponent<Button>();
        button.onClick.RemoveAllListeners();
        button.onClick.AddListener(() => onClick(this));

        SetSelected(false);
    }

    public void SetSelected(bool selected)
    {
        if (background != null) background.color = selected ? selectedColor : normalColor;
    }
}
