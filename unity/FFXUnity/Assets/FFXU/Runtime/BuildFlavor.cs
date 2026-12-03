namespace FFXU.Runtime
{
    public static class BuildFlavor
    {
#if FFXU_RELEASE && !UNITY_EDITOR
        public static bool IsRelease => true;
#else
        public static bool IsRelease => false;
#endif
        public static bool IsDev => !IsRelease;
    }
}
