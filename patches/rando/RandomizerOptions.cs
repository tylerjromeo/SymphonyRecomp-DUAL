namespace Recompiled;

public static partial class Randomizer
{
    /// <summary>Persists the current toggles and seed; the Android menu saves on each change.</summary>
    public static void SaveOptions() => SaveSeed();
}
