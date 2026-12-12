using TMPro;
using UnityEngine;

public class Interaction_PromptUI : MonoBehaviour
{
    [Tooltip("Object shown/hidden (e.g. a background Image with the text inside).")]
    [SerializeField] private GameObject promptRoot;
    [SerializeField] private TextMeshProUGUI promptText;
    [Tooltip("{0} = the interactable's prompt")]
    [SerializeField] private string format = "[E] {0}";

    private Player_Interaction interaction;
    private GameObject player;

    private void Start()
    {
        if (promptRoot != null) promptRoot.SetActive(false);

        Player_Network.WhenLocalReady(p =>
        {
            if (this == null) return;
            player = p.gameObject;
            interaction = p.GetComponent<Player_Interaction>();
            if (interaction == null) Debug.LogWarning("Interaction_PromptUI: no Player_Interaction on the Player.", this);
        });
    }

    private void Update()
    {
        IInteractable current = interaction != null ? interaction.Current : null;
        string prompt = current != null ? current.GetPrompt(player) : null;

        bool show = !string.IsNullOrEmpty(prompt);
        if (promptRoot != null && promptRoot.activeSelf != show) promptRoot.SetActive(show);

        if (show) promptText.text = Loc.Format("hud.interact", format, prompt);
    }
}
