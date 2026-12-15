namespace MapTesting.Services;

public class AdminAuthService
{
    public const string DefaultPasscode = "@SmartMap";

    public event Action? OnAuthStateChanged;

    public bool IsAuthenticated { get; private set; }
    public string AdminDisplayName { get; private set; } = "Quản trị viên Điều hành";
    public DateTime? AuthenticatedAt { get; private set; }

    public bool Login(string? passcode, string? displayName = null)
    {
        if (string.Equals(passcode?.Trim(), DefaultPasscode, StringComparison.Ordinal))
        {
            IsAuthenticated = true;
            AuthenticatedAt = DateTime.Now;
            if (!string.IsNullOrWhiteSpace(displayName))
            {
                AdminDisplayName = displayName.Trim();
            }
            OnAuthStateChanged?.Invoke();
            return true;
        }
        return false;
    }

    public void Logout()
    {
        IsAuthenticated = false;
        AuthenticatedAt = null;
        OnAuthStateChanged?.Invoke();
    }
}