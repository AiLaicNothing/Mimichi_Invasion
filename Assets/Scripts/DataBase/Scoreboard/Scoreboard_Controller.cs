using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Networking;

public class Scoreboard_Controller : MonoBehaviour
{
    private const string url = "https://progra262jpgrupo2.samidareno.com/ShowScoreboard.php";

    // _mode: 0 = singleplayer, 1 = multiplayer
    public void GetScoreboard(int _mode, Action<ScoreArrayModel> callback)
    {
        StartCoroutine(Send(_mode, callback));
    }

    private IEnumerator Send(int _mode, Action<ScoreArrayModel> callback)
    {
        WWWForm form = new WWWForm();

        form.AddField("_mode", _mode);

        using (UnityWebRequest www = UnityWebRequest.Post(url, form))
        {
            yield return www.SendWebRequest();

            if (www.result == UnityWebRequest.Result.Success)
            {
                ScoreArrayModel result = JsonUtility.FromJson<ScoreArrayModel>(www.downloadHandler.text);

                callback?.Invoke(result);
            }
            else
            {
                Debug.LogError("Error: " + www.error);
                callback?.Invoke(null);
            }
        }
    }
}
