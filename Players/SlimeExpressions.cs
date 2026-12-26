using System.Runtime.CompilerServices;
using HarmonyLib;

namespace SlimeRancherMultiplayer
{
    internal static class SlimeExpressions
    {
        // The game changes the face materials without updating app.SlimeExpression.
        // Track the last applied face per instance, including resets on pooled objects.
        private sealed class LastFace
        {
            public LastFace() { }
            internal SlimeFace.SlimeExpression Value;
        }

        private static readonly ConditionalWeakTable<SlimeAppearanceApplicator, LastFace> faces =
            new ConditionalWeakTable<SlimeAppearanceApplicator, LastFace>();

        internal static void Install(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(SlimeAppearanceApplicator), "SetExpression",
                new[] { typeof(SlimeFace.SlimeExpression) }),
                postfix: new HarmonyMethod(AccessTools.Method(typeof(SlimeExpressions), "Applied")));
        }

        private static void Applied(SlimeAppearanceApplicator __instance, SlimeFace.SlimeExpression __0)
        {
            faces.GetOrCreateValue(__instance).Value = __0;
        }

        internal static SlimeFace.SlimeExpression Read(SlimeAppearanceApplicator app)
        {
            LastFace face;
            return faces.TryGetValue(app, out face) ? face.Value : app.SlimeExpression;
        }
    }
}
