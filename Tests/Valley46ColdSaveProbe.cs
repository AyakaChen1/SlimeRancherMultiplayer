// Batch 46 (Z35) STRICT cold-restart disk persistence probe for guest_valley_plorts_v1.
// Runs 4 SEPARATE OS processes (fresh RAM, zero static-dict faking!):
//   1. saveA:      Writes offline guests 2UL=125 (>=101!), 777UL=42 (NO avatars!), ordinary GuestBag 2UL=PINK_PLORT:7,
//                  host NIMBLE_VALLEY slot0=5 (must NOT duplicate into guest_valley_plorts_v1). Calls SaveAllNow() twice.
//   2. loadA:      Cold-reloads SaveA from disk -> checks LoadedGuestValleyPlorts before session creation ->
//                  creates new RanchSession (runs ResetValley09b) -> verifies 2UL=125, 777UL=42, 999UL=0, ordinary bag=7 ->
//                  sets 2UL=0 and saves again via SaveAllNow().
//   3. loadA_zero: Second cold-reload of SaveA -> verifies 2UL=0 (NEVER resurrects 125!), 777UL=42 preserved.
//   4. saveB_empty:Fresh isolated SaveB (legacy/no guest_valley_plorts_v1) -> verifies 0 entries (no cross-save leak).
// Compiled only with -PairTest. Never touches real saves, PlayerPrefs, or registry.
using System;
using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    public sealed partial class LobbyPanel
    {
        private IEnumerator ProbeValley46ColdSave(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-46-mode");
            string mode = (ix >= 0 && ix + 1 < args.Length) ? args[ix + 1] : "";
            IEnumerator checks = RanchSession.TestValley46ColdSave(scene, mode);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[Z46] " + mode);
        }
    }

    internal sealed partial class RanchSession
    {
        private static void VerifyZ46(bool ok, string msg)
        {
            if (!ok) throw new Exception("[Z46] " + msg);
            Debug.Log("[Z46] OK " + msg);
        }

        internal static IEnumerator TestValley46ColdSave(SceneContext scene, string mode)
        {
            VerifyZ46(MultiplayerProfile.Isolated && !string.IsNullOrEmpty(MultiplayerProfile.ActiveDirectory),
                mode + " isolated profile active");
            VerifyZ46(scene != null && GameContext.Instance != null && GameContext.Instance.AutoSaveDirector != null,
                mode + " scene & AutoSaveDirector ready");
            yield return null;

            string dir = MultiplayerProfile.ActiveDirectory;
            var director = GameContext.Instance.AutoSaveDirector;

            if (mode == "saveA")
            {
                var spc = new SteamPeerConnections(true, delegate(byte[] _) { });
                var test = new RanchSession(spc);
                active = test;
                test.session = 4601UL;
                // Deliberately NO avatars (offline guests!).
                test.avatars.Clear();
                test.guestValleyPlorts[2UL] = 125;   // >= 101!
                test.guestValleyPlorts[777UL] = 42;  // distinct ID!
                // Independent ordinary bag for guest 2UL
                var gb = new GuestBag();
                for (int i = 0; i < 7; i++) gb.Claim(7000 + i, Identifiable.Id.PINK_PLORT);
                GuestBag.All[2UL] = gb;
                // Host's own NIMBLE_VALLEY slot0 = 5 (must NOT appear in guest_valley_plorts_v1)
                Ammo hv = scene.PlayerState.GetAmmo(PlayerState.AmmoMode.NIMBLE_VALLEY);
                if (hv != null) hv.MaybeAddToSlot(Identifiable.Id.QUICKSILVER_PLORT, null);

                // Save TWICE (repeated save check)
                VerifyZ46(director.SaveAllNow(), "saveA SaveAllNow #1 succeeded");
                yield return new WaitForSeconds(0.25f);
                VerifyZ46(director.SaveAllNow(), "saveA SaveAllNow #2 succeeded");
                var savFiles = Directory.GetFiles(dir, "*.sav");
                var srmlFiles = Directory.GetFiles(dir, "*.mod*", SearchOption.AllDirectories);
                Debug.Log("[Z46] SAVEA dir=" + dir + " savCount=" + savFiles.Length + " modFiles=" + srmlFiles.Length);
                VerifyZ46(savFiles.Length >= 1, "saveA wrote real .sav file");
                active = null;
            }
            else if (mode == "loadA" || mode == "loadA_zero")
            {
                // Verify LoadedGuestValleyPlorts BEFORE creating RanchSession!
                var savs = Directory.GetFiles(dir, "*.sav");
                VerifyZ46(savs.Length >= 1, mode + " found existing .sav in " + dir);
                string gameName = Path.GetFileNameWithoutExtension(savs.OrderByDescending(File.GetLastWriteTimeUtc).First());
                Debug.Log("[Z46] " + mode + " loading real save=" + gameName +
                    " preLoadCount=" + LoadedGuestValleyPlorts.Count);

                // Trigger real SRML load delegates by loading the real save via AutoSaveDirector.
                string loadName = gameName;
                bool loadErr = false;
                director.BeginLoad(loadName, loadName, delegate { loadErr = true; });
                yield return new WaitForSeconds(2.0f);
                VerifyZ46(!loadErr, mode + " AutoSaveDirector.BeginLoad succeeded");
                float dl = Time.realtimeSinceStartup + 20f;
                while (Time.realtimeSinceStartup < dl && (SceneContext.Instance == null || Levels.isMainMenu()))
                    yield return null;
                yield return new WaitForSeconds(0.5f);
                scene = SceneContext.Instance;

                byte pre2 = LoadedGuestValleyPlorts.ContainsKey(2UL) ? LoadedGuestValleyPlorts[2UL] : (byte)0;
                byte pre777 = LoadedGuestValleyPlorts.ContainsKey(777UL) ? LoadedGuestValleyPlorts[777UL] : (byte)0;
                bool hasHostZero = LoadedGuestValleyPlorts.ContainsKey(0UL);
                Debug.Log("[Z46] " + mode + " AFTER_DISK_LOAD pre2=" + pre2 + " pre777=" + pre777 + " has0=" + hasHostZero);
                VerifyZ46(!hasHostZero, mode + " host key 0 absent from guest_valley_plorts_v1");

                // NOW create RanchSession (runs ResetValley09b!) and verify hydration from LoadedGuestValleyPlorts!
                var spc = new SteamPeerConnections(true, delegate(byte[] _) { });
                var test = new RanchSession(spc);
                active = test;
                test.session = 4602UL;
                test.ResetValley09b();

                byte c2 = test.GetGuestValleyPlortCount(2UL);
                byte c777 = test.GetGuestValleyPlortCount(777UL);
                byte c999 = test.GetGuestValleyPlortCount(999UL);
                int bag2 = GuestBag.All.ContainsKey(2UL) ? GuestBag.All[2UL].State(0UL, Identifiable.Id.PINK_PLORT).Count : 0;
                Debug.Log("[Z46] " + mode + " AFTER_SESSION_RESET c2=" + c2 + " c777=" + c777 + " c999=" + c999 + " bag2Pink=" + bag2);

                if (mode == "loadA")
                {
                    VerifyZ46(c2 == 125 && pre2 == 125, "loadA restored guest 2UL == 125 (>=101!) across cold restart");
                    VerifyZ46(c777 == 42 && pre777 == 42, "loadA restored distinct guest 777UL == 42 across cold restart");
                    VerifyZ46(c999 == 0, "loadA unknown guest 999UL == 0");
                    VerifyZ46(bag2 == 7, "loadA ordinary GuestBag 2UL PINK_PLORT == 7 (independent, unmixed)");

                    // Now decrement 2UL to 0 (simulating full delivery), call real Stop() (F8 Leave lobby, active=null!),
                    // and THEN save via SaveAllNow() to prove no stale cache resurrects 125!
                    test.guestValleyPlorts[2UL] = 0;
                    test.Stop();
                    VerifyZ46(active == null, "loadA real Stop() cleared active before SaveAllNow");
                    VerifyZ46(director.SaveAllNow(), "loadA saved decremented 2UL=0 after Stop()");
                    yield return new WaitForSeconds(0.25f);
                }
                else
                {
                    VerifyZ46(c2 == 0 && pre2 == 0, "loadA_zero guest 2UL stayed 0 (NEVER resurrected 125!)");
                    VerifyZ46(c777 == 42 && pre777 == 42, "loadA_zero guest 777UL stayed 42");
                    VerifyZ46(bag2 == 7, "loadA_zero ordinary GuestBag 2UL PINK_PLORT still 7");
                }
                active = null;
            }
            else if (mode == "saveB_empty")
            {
                VerifyZ46(LoadedGuestValleyPlorts.Count == 0, "saveB fresh profile LoadedGuestValleyPlorts empty");
                var spc = new SteamPeerConnections(true, delegate(byte[] _) { });
                var test = new RanchSession(spc);
                active = test;
                test.session = 4603UL;
                test.ResetValley09b();
                VerifyZ46(test.GetGuestValleyPlortCount(2UL) == 0 && test.GetGuestValleyPlortCount(777UL) == 0,
                    "saveB has 0 for all IDs (zero cross-save leak from saveA)");
                active = null;
            }
            else
            {
                throw new Exception("[Z46] unknown mode: " + mode);
            }
        }
    }
}
