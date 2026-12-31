namespace VrcTranslator;

/// <summary>Shows what a <see cref="Session"/> is doing. Calls arrive on background threads.</summary>
public interface ISessionObserver
{
    /// <summary>The local translation model is loading, which can take a while.</summary>
    void LoadingTranslator();

    /// <summary>The microphone that is heard now. Empty when there was none to begin with.</summary>
    void Listening(string microphone);

    /// <summary>Loudness of what reaches recognition, from 0 to 1, about twenty times a second.</summary>
    void Level(float peak);

    /// <summary>Whether anybody can see unfinished sentences. Recognizing them takes processor time from the game.</summary>
    bool WantsHearing { get; }

    /// <summary>The unfinished sentence so far.</summary>
    void Hearing(string text);

    void Translated(Translated result);

    /// <summary>Whether VRChat accepts chatbox messages, reported when it changes.</summary>
    void VrchatReceiving(bool receiving);

    /// <summary>Whether the player is muted in VRChat, or null when VRChat has been closed, which also pauses the translation.</summary>
    void Muted(bool? muted);

    /// <summary>Something went wrong. The session carries on by itself.</summary>
    void Problem(string message);

    /// <summary>A sentence could not be translated. The session carries on by itself.</summary>
    void TranslationFailed(string message) => Problem(message);
}
