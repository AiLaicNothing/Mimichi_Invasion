using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Networking;

public class InsertScore_Controller : MonoBehaviour
{
    private const string url = "https://progra262jpgrupo2.samidareno.com/InsertScore.php\n";

    // _mode: 0 = singleplayer, 1 = multiplayer
    // _players: nicknames separated by commas -> "Justice,Mimi"
    public void SendRequest(int _wavesSurvived, int _killCount, int _mode, string _players, Action<bool> callback)
    {
        StartCoroutine(Send(_wavesSurvived, _killCount, _mode, _players, callback));
    }

    private IEnumerator Send(int _wavesSurvived, int _killCount, int _mode, string _players, Action<bool> callback)
    {
        WWWForm form = new WWWForm();

        form.AddField("_wavesSurvived", _wavesSurvived);
        form.AddField("_killCount", _killCount);
        form.AddField("_mode", _mode);
        form.AddField("_players", _players);

        using (UnityWebRequest www = UnityWebRequest.Post(url, form))
        {
            yield return www.SendWebRequest();

            bool success = www.result == UnityWebRequest.Result.Success && www.downloadHandler.text == "Success";

            if (success)
            {
                Debug.Log("Score saved");
            }
            else
            {
                Debug.LogError("Error: " + www.error + " " + www.downloadHandler.text);
            }

            callback?.Invoke(success);
        }
    }
}
