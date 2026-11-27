namespace ByteOracle.Application.Vault;

public enum PasswordStrength
{
    TooShort,
    Weak,
    Fair,
    Strong,
    Excellent,
}

/// <summary>
/// Minimal, explainable password policy. The vault password protects all data at rest,
/// so a minimum length is enforced; everything above that is guidance only.
/// </summary>
public static class PasswordPolicy
{
    public const int MinimumLength = 12;

    public static PasswordStrength Evaluate(string? password)
    {
        if (string.IsNullOrEmpty(password) || password.Length < MinimumLength)
        {
            return PasswordStrength.TooShort;
        }

        var classes = 0;
        if (password.Any(char.IsLower)) classes++;
        if (password.Any(char.IsUpper)) classes++;
        if (password.Any(char.IsDigit)) classes++;
        if (password.Any(c => !char.IsLetterOrDigit(c))) classes++;

        var distinct = password.Distinct().Count();
        var score = (password.Length >= 16 ? 2 : password.Length >= 14 ? 1 : 0) + classes + (distinct >= 10 ? 1 : 0);
        if (distinct < 5)
        {
            return PasswordStrength.Weak;
        }

        return score switch
        {
            <= 2 => PasswordStrength.Weak,
            3 or 4 => PasswordStrength.Fair,
            5 or 6 => PasswordStrength.Strong,
            _ => PasswordStrength.Excellent,
        };
    }

    public static bool IsAcceptable(string? password) => Evaluate(password) >= PasswordStrength.Weak;
}
