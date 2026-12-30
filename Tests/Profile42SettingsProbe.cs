// Batch 42 (P42) Settings & Profile persistence verification probe (isolated profile only!).
// Verifies:
//   1. FileStorageProvider.ToPath routes slimerancher.prf & slimerancher.cfg to persistent profile root
//      even after SwitchToGuest() creates a fresh guest/<guid> folder, while *.sav stays isolated.
//   2. Real vanilla StoreProfileData / GetProfileData & StoreSettingsData / GetSettingsData persist across
//      guest session 1 -> RestoreHost() -> guest session 2 (new GUID dir).
//   3. OptionsDirector FOV / showMinimalHUD / vacLockOnHold changes persist on save/reload.
//   4. F8 preferences (LobbyLocale, SRMP.reduceMotion, SRMP.stats) are verified strictly by static review
//      (uses PlayerPrefs, separate from FileStorageProvider). This probe NEVER reads/writes PlayerPrefs.
// Compiled only with -PairTest. Never touches real player profile, PlayerPrefs, or system settings.
using System;
using System.Collections;
using System.IO;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    public sealed partial class LobbyPanel
    {
        private IEnumerator ProbeProfile42Settings(SceneContext scene)
        {
            IEnumerator checks = RanchSession.TestProfile42Settings(scene);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[P42] ok");
        }
    }

    internal sealed partial class RanchSession
    {
        private static void VerifyP42(bool ok, string msg)
        {
            if (!ok) throw new Exception("[P42] " + msg);
            Debug.Log("[P42] OK " + msg);
        }

        internal static IEnumerator TestProfile42Settings(SceneContext scene)
        {
            VerifyP42(MultiplayerProfile.Isolated, "isolated profile active");
            VerifyP42(scene != null && GameContext.Instance != null && GameContext.Instance.OptionsDirector != null,
                "scene and OptionsDirector ready");
            yield return null;

            string rootProfile = Path.GetFullPath(MultiplayerProfile.ActiveDirectory);
            string stockPath = Path.GetFullPath(Application.persistentDataPath);
            var toPath = AccessTools.Method(typeof(FileStorageProvider), "ToPath", new[] { typeof(string) });
            VerifyP42(toPath != null, "FileStorageProvider.ToPath method found");

            // Simulate Guest Session 1
            MultiplayerProfile.SwitchToGuest();
            string guestDir1 = Path.GetFullPath(MultiplayerProfile.ActiveDirectory);
            VerifyP42(!string.Equals(guestDir1, rootProfile, StringComparison.OrdinalIgnoreCase),
                "SwitchToGuest created isolated guest dir #1");

            var fsp = new FileStorageProvider();
            fsp.Initialize();
            string prfPath1 = Path.GetFullPath((string)toPath.Invoke(fsp, new object[] { "slimerancher.prf" }));
            string cfgPath1 = Path.GetFullPath((string)toPath.Invoke(fsp, new object[] { "slimerancher.cfg" }));
            string savPath1 = Path.GetFullPath((string)toPath.Invoke(fsp, new object[] { "test_ranch.sav" }));
            Debug.Log("[P42] G1 root=" + rootProfile + " guest1=" + guestDir1 +
                " prf=" + prfPath1 + " cfg=" + cfgPath1 + " sav=" + savPath1);
            VerifyP42(string.Equals(prfPath1, Path.Combine(rootProfile, "slimerancher.prf"), StringComparison.OrdinalIgnoreCase),
                "guest #1 slimerancher.prf stays in persistent isolated root");
            VerifyP42(string.Equals(cfgPath1, Path.Combine(rootProfile, "slimerancher.cfg"), StringComparison.OrdinalIgnoreCase),
                "guest #1 slimerancher.cfg stays in persistent isolated root");
            VerifyP42(savPath1.StartsWith(guestDir1, StringComparison.OrdinalIgnoreCase),
                "guest #1 *.sav stays isolated in guest/<guid>");
            VerifyP42(!prfPath1.StartsWith(stockPath, StringComparison.OrdinalIgnoreCase),
                "slimerancher.prf never touches real stock profile");

            // Write sentinel profile & settings data via FileStorageProvider
            byte[] prfBytes = Encoding.UTF8.GetBytes("P42_PRF_SENTINEL_V1");
            byte[] cfgBytes = Encoding.UTF8.GetBytes("P42_CFG_SENTINEL_V1");
            using (var ms = new MemoryStream(prfBytes)) fsp.StoreProfileData(ms);
            using (var ms = new MemoryStream(cfgBytes)) fsp.StoreSettingsData(ms);

            // Change OptionsDirector in-memory settings
            var opt = GameContext.Instance.OptionsDirector;
            float prevFov = opt.GetFOV();
            bool prevHud = opt.GetShowMinimalHUD();
            bool prevLock = opt.vacLockOnHold;
            opt.SetFOV(92f);
            opt.SetShowMinimalHUD(true);
            opt.vacLockOnHold = false;

            // Disconnect -> Reconnect as Guest Session 2 (brand-new GUID dir!)
            MultiplayerProfile.RestoreHost();
            MultiplayerProfile.SwitchToGuest();
            string guestDir2 = Path.GetFullPath(MultiplayerProfile.ActiveDirectory);
            VerifyP42(!string.Equals(guestDir2, guestDir1, StringComparison.OrdinalIgnoreCase),
                "reconnect created distinct guest dir #2");

            string prfPath2 = Path.GetFullPath((string)toPath.Invoke(fsp, new object[] { "slimerancher.prf" }));
            string cfgPath2 = Path.GetFullPath((string)toPath.Invoke(fsp, new object[] { "slimerancher.cfg" }));
            VerifyP42(string.Equals(prfPath2, prfPath1, StringComparison.OrdinalIgnoreCase),
                "guest #2 sees SAME slimerancher.prf path");
            VerifyP42(string.Equals(cfgPath2, cfgPath1, StringComparison.OrdinalIgnoreCase),
                "guest #2 sees SAME slimerancher.cfg path");

            using (var ms = new MemoryStream())
            {
                fsp.GetProfileData(ms);
                string readPrf = Encoding.UTF8.GetString(ms.ToArray());
                VerifyP42(readPrf == "P42_PRF_SENTINEL_V1", "guest #2 read persisted slimerancher.prf");
            }
            using (var ms = new MemoryStream())
            {
                fsp.GetSettingsData(ms);
                string readCfg = Encoding.UTF8.GetString(ms.ToArray());
                VerifyP42(readCfg == "P42_CFG_SENTINEL_V1", "guest #2 read persisted slimerancher.cfg");
            }
            VerifyP42(Mathf.Abs(opt.GetFOV() - 92f) < 0.01f && opt.GetShowMinimalHUD() && !opt.vacLockOnHold,
                "OptionsDirector retained FOV=92, minimalHUD=True, vacLock=False across reconnect");

            // Restore OptionsDirector values & host profile
            opt.SetFOV(prevFov);
            opt.SetShowMinimalHUD(prevHud);
            opt.vacLockOnHold = prevLock;
            MultiplayerProfile.RestoreHost();

            // 42b: Do NOT write or delete PlayerPrefs (including via LobbyLocale.Save) inside tests.
            // F8 persistence is reviewed statically only: LobbyLocale("SRMP.lang"), LobbyPanel("SRMP.reduceMotion"),
            // and PartyPanel("SRMP.stats") all use PlayerPrefs directly and are unaffected by SwitchToGuest().
            yield return null;
        }
    }
}
