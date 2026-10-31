namespace ProbablyStolenWorkshopUploader.Core
{
    internal static class InputScrollPolicy
    {
        internal static bool ForwardToPage(bool hasParent, bool focused, float contentHeight,
            float viewportHeight, float position, float wheel)
        {
            if (!hasParent || wheel == 0) return false;
            if (!focused || contentHeight <= viewportHeight + 0.5f) return true;
            return wheel > 0 && position <= 0.001f || wheel < 0 && position >= 0.999f;
        }
    }
}
