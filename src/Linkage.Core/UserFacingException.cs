namespace VrcTranslator;

/// <summary>What went wrong with a translation service, when the window can suggest the next step.</summary>
public enum ServiceFailure { None, WrongKey, NoBalance, NotAllowed, NotHere, Unreachable, NoModel, NotActivated, FreeUsedUp, LimitReached, Closed }

/// <summary>A problem the user can fix; shown as a plain message without a stack trace.</summary>
public sealed class UserFacingException : Exception
{
    /// <param name="message">In Chinese. It is translated here, so there is no need to put T(…) around it.</param>
    public UserFacingException(string message, bool retryable = false) : base(T(message)) => Retryable = retryable;

    public UserFacingException(Phrase message, bool retryable = false) : base(T(message)) => Retryable = retryable;

    /// <summary>Whether trying again shortly could work, as after a dropped connection.</summary>
    public bool Retryable { get; }

    /// <summary>Whether a service did not accept the API key.</summary>
    public bool KeyRejected { get; init; }

    /// <summary>What kind of failure a translation service reported, if the window can act on it.</summary>
    public ServiceFailure Failure { get; init; }
}
