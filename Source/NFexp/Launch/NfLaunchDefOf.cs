using RimWorld;
using Verse;

namespace NFexp.Launch
{
    [DefOf]
    public static class NfLaunchDefOf
    {
        public static JobDef DMSNF_LaunchControl = null!;

        static NfLaunchDefOf()
        {
            DefOfHelper.EnsureInitializedInCtor(typeof(NfLaunchDefOf));
        }
    }
}
