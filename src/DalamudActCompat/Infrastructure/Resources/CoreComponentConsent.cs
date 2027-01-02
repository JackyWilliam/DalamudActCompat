namespace DalamudActCompat.Infrastructure.Resources;

/// <summary>Saved as a number, so new answers go last.</summary>
public enum CoreComponentAnswer
{
    // A new installation: nothing is downloaded before the player was asked.
    NotAsked,
    Wanted,
    Declined,
}

/// <summary>
/// Whether DACT may download the core components. The player is asked once, when DACT is opened for
/// the first time. Whoever used DACT before that question existed had them all along, and counts as
/// having said yes.
/// </summary>
internal sealed class CoreComponentConsent(Func<CoreComponentAnswer> read, Action<CoreComponentAnswer> save)
{
    private bool askedThisTime;

    public bool MayDownload => read() == CoreComponentAnswer.Wanted;

    public void Accept() => Save(CoreComponentAnswer.Wanted);

    public void Decline() => Save(CoreComponentAnswer.Declined);

    /// <summary>True exactly once per start, and only while there is no answer.</summary>
    public bool TakeFirstQuestion()
    {
        if (askedThisTime || read() != CoreComponentAnswer.NotAsked) return false;
        askedThisTime = true;
        return true;
    }

    private void Save(CoreComponentAnswer answer)
    {
        if (read() != answer) save(answer);
    }
}
