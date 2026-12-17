namespace ProbablyStolenWorkshopUploader
{
    // The Core models reference the game's font fallback only for language display names.
    // The desktop build has no Unity fonts and always uses the translated Korean label.
    internal static class SystemFontFallback
    {
        internal static bool CanRenderHangul => false;
    }
}
