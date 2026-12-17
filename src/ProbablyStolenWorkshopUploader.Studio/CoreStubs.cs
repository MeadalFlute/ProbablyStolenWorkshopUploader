namespace ProbablyStolenWorkshopUploader
{
    // Core models reference the game's font fallback only for language display names.
    // WPF resolves Hangul through the system font fallback chain.
    internal static class SystemFontFallback
    {
        internal static bool CanRenderHangul => true;
    }
}
