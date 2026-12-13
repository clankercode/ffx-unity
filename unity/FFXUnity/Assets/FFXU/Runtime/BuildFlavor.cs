namespace FFXU.Runtime
{
    public static class BuildFlavor
    {
        // One definition of "dev" (review B310): FFXU.Interop owns it (FFXU_RELEASE && !UNITY_EDITOR is release), so the
        // interop's battle-win gate and every BuildFlavor check can never disagree.
        public static bool IsRelease => !global::FFXU.Interop.FfxGame.IsDevBuild;
        public static bool IsDev => !IsRelease;
    }
}
