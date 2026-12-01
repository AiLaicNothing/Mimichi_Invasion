// Saves the logged account while the game is open.
// It's static, so it doesn't get lost when changing scenes.
public static class Account_Session
{
    public static int _account_ID;
    public static string _nickname;

    public static bool IsLoggedIn()
    {
        return _account_ID > 0;
    }

    public static void LogOut()
    {
        _account_ID = 0;
        _nickname = "";
    }
}
