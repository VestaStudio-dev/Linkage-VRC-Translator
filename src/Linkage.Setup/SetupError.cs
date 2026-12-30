namespace VrcTranslator.Setup;

/// <summary>Exit codes returned by the setup executable, especially in silent mode.</summary>
public static class ExitCodes
{
    public const int Success = 0;
    public const int Failure = 1;
    public const int Cancelled = 2;
    public const int StillRunning = 3;
    public const int BadPackage = 4;
    public const int DiskFull = 5;
    public const int NotInstalled = 6;
}

/// <summary>An error meant for the player, paired with a process exit code.</summary>
public sealed class SetupException(int exitCode, string message, bool canRetry = false, Exception? inner = null)
    : Exception(message, inner)
{
    public int ExitCode { get; } = exitCode;
    public bool CanRetry { get; } = canRetry;
}
