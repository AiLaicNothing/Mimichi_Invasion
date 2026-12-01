using TMPro;
using UnityEngine;

/// <summary>
/// Shows the player's health as text, e.g. "HP 75 / 100".
/// If no Player_Health is assigned, it binds to the LOCAL player once it spawns.
/// </summary>
public class Player_HealthUI : MonoBehaviour
{
    [SerializeField] private Player_Health playerHealth;
    [SerializeField] private TextMeshProUGUI healthText;

    [Tooltip("{0} = current health, {1} = max health")]
    [SerializeField] private string format = "HP {0} / {1}";

    [Header("Low Health")]
    [SerializeField] private Color normalColor = Color.white;
    [SerializeField] private Color lowColor = new Color(1f, 0.3f, 0.3f);
    [Range(0f, 1f)]
    [SerializeField] private float lowThreshold = 0.3f;

    private void Start()
    {
        if (playerHealth != null) Bind(playerHealth);
        else Player_Network.WhenLocalReady(p => { if (this != null) Bind(p.Health); });
    }

    private void Bind(Player_Health health)
    {
        if (health == null) return;
        if (playerHealth != null) playerHealth.OnHealthChanged -= UpdateHealth;

        playerHealth = health;
        playerHealth.OnHealthChanged += UpdateHealth;
        UpdateHealth(playerHealth.CurrentHealth, playerHealth.MaxHealth);
    }

    private void OnDestroy()
    {
        if (playerHealth != null) playerHealth.OnHealthChanged -= UpdateHealth;
    }

    private void UpdateHealth(float current, float max)
    {
        healthText.text = string.Format(format, Mathf.CeilToInt(current), Mathf.CeilToInt(max));
        healthText.color = max > 0 && current / max <= lowThreshold ? lowColor : normalColor;
    }
}