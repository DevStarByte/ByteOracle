namespace ByteOracle.Application.Vault;

/// <summary>Base type for expected vault failures that the UI reports to the user.</summary>
public class VaultException : Exception
{
    public VaultException(string message)
        : base(message)
    {
    }

    public VaultException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public VaultException()
    {
    }
}

/// <summary>Wrong password or recovery key. Deliberately carries no detail about which part failed.</summary>
public sealed class InvalidCredentialsException : VaultException
{
    public InvalidCredentialsException()
        : base("The password or recovery key is incorrect.")
    {
    }

    public InvalidCredentialsException(string message)
        : base(message)
    {
    }

    public InvalidCredentialsException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

public sealed class VaultNotFoundException : VaultException
{
    public VaultNotFoundException(string folderPath)
        : base($"No ByteOracle vault found in '{folderPath}'.")
    {
    }

    public VaultNotFoundException()
    {
    }

    public VaultNotFoundException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

public sealed class VaultFormatException : VaultException
{
    public VaultFormatException(string message)
        : base(message)
    {
    }

    public VaultFormatException()
    {
    }

    public VaultFormatException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
