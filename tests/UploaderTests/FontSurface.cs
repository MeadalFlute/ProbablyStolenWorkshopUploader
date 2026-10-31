namespace ProbablyStolenWorkshopUploader
{
    // Core tests do not load Unity or system font assets.
    internal static class SystemFontFallback
    {
        internal static bool CanRenderHangul => false;
    }
}
