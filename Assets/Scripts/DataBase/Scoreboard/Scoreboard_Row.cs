using TMPro;
using UnityEngine;

public class Scoreboard_Row : MonoBehaviour
{
    [SerializeField] private TextMeshProUGUI positionText;
    [SerializeField] private TextMeshProUGUI playersText;
    [SerializeField] private TextMeshProUGUI wavesText;
    [SerializeField] private TextMeshProUGUI killsText;

    public void Setup(int position, ScoreModel score)
    {
        positionText.text = position.ToString();
        playersText.text = score._players;
        wavesText.text = score._wavesSurvived.ToString();
        killsText.text = score._killCount.ToString();
    }
}
