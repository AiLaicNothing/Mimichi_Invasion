using System;

[Serializable]
public class ResponseModel
{
    public bool success;
    public string message;

    // Only filled by Login.php
    public int _account_ID;
    public string _nickname;
}
