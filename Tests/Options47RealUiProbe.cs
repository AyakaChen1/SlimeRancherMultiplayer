// Batch 47 (P42) Real vanilla OptionsUI lifecycle probe (isolated profile ONLY!).
// Instantiates the real PauseMenu.optionsUI prefab (NEVER fakes UI!), sets clearly non-default values
// on Video (FOV only - NEVER changes resolution/fullscreen/display!), Audio (SECTR_AudioBus userVolume),
// Input (mouseLookSensitivity), and Other (vacLockOnHold, sprintHold, showMinimalHUD, disableCameraBob).
// Tests:
//   - mode "same":    Open #1 -> change -> Close() (real SaveProfile) -> Open #2 -> inspect -> Close() -> Open #3 -> inspect
//   - mode "reenter": Brand-new OS process on same isolated profile -> Open -> inspect all UI controls & directors
// Compiled only with -PairTest. NEVER runs old P42, NEVER writes PlayerPrefs, NEVER touches desktop/system audio.
using System;
using System.Collections;
using System.IO;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace SlimeRancherMultiplayer
{
    public sealed partial class LobbyPanel
    {
        private IEnumerator ProbeOptions47RealUi(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-47-mode");
            string mode = (ix >= 0 && ix + 1 < args.Length) ? args[ix + 1] : "same";
            IEnumerator checks = RanchSession.TestOptions47RealUi(scene, mode);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[O47] " + mode);
        }
    }

    internal sealed partial class RanchSession
    {
        private static void VerifyO47(bool ok, string msg)
        {
            if (!ok) throw new Exception("[O47] " + msg);
            Debug.Log("[O47] OK " + msg);
        }

        private static T O47Field<T>(object obj, string name) where T : class
        {
            if (obj == null) return null;
            var f = AccessTools.Field(obj.GetType(), name);
            return f != null ? f.GetValue(obj) as T : null;
        }

        private static string O47Snapshot(OptionsUI ui, OptionsDirector opt)
        {
            var fovS = O47Field<Slider>(ui, "fovSlider");
            var masterS = O47Field<Slider>(ui, "masterSlider");
            var musicS = O47Field<Slider>(ui, "musicSlider");
            var sfxS = O47Field<Slider>(ui, "sfxSlider");
            var sensS = O47Field<Slider>(ui, "sensitivitySlider");
            var vacT = O47Field<Toggle>(ui, "vacLockToggle");
            var sprT = O47Field<Toggle>(ui, "sprintHoldToggle");
            var hudT = O47Field<Toggle>(ui, "showMinimalHUDToggle");
            var bobT = O47Field<Toggle>(ui, "disableCameraBobToggle");
            var mBus = O47Field<SECTR_AudioBus>(ui, "masterBus");
            var muBus = O47Field<SECTR_AudioBus>(ui, "musicBus");
            var sfxBus = O47Field<SECTR_AudioBus>(ui, "sfxBus");
            var inDir = GameContext.Instance != null ? GameContext.Instance.InputDirector : null;
            return "UI[fov=" + (fovS != null ? fovS.value.ToString("F1") : "null") +
                " master=" + (masterS != null ? masterS.value.ToString("F2") : "null") +
                " music=" + (musicS != null ? musicS.value.ToString("F2") : "null") +
                " sfx=" + (sfxS != null ? sfxS.value.ToString("F2") : "null") +
                " sens=" + (sensS != null ? sensS.value.ToString("F2") : "null") +
                " vacLock=" + (vacT != null ? vacT.isOn.ToString() : "null") +
                " sprint=" + (sprT != null ? sprT.isOn.ToString() : "null") +
                " minHud=" + (hudT != null ? hudT.isOn.ToString() : "null") +
                " noBob=" + (bobT != null ? bobT.isOn.ToString() : "null") +
                "] DIR[fov=" + opt.GetFOV().ToString("F1") +
                " master=" + (mBus != null ? mBus.UserVolume.ToString("F2") : "null") +
                " music=" + (muBus != null ? muBus.UserVolume.ToString("F2") : "null") +
                " sfx=" + (sfxBus != null ? sfxBus.UserVolume.ToString("F2") : "null") +
                " sens=" + (inDir != null ? inDir.MouseLookSensitivity.ToString("F2") : "null") +
                " vacLock=" + opt.vacLockOnHold +
                " sprint=" + opt.sprintHold +
                " minHud=" + opt.GetShowMinimalHUD() +
                " noBob=" + opt.disableCameraBob + "]";
        }

        private static bool O47CheckExpected(OptionsUI ui, OptionsDirector opt, out string diff)
        {
            var sb = new System.Text.StringBuilder();
            var fovS = O47Field<Slider>(ui, "fovSlider");
            var masterS = O47Field<Slider>(ui, "masterSlider");
            var musicS = O47Field<Slider>(ui, "musicSlider");
            var sfxS = O47Field<Slider>(ui, "sfxSlider");
            var sensS = O47Field<Slider>(ui, "sensitivitySlider");
            var vacT = O47Field<Toggle>(ui, "vacLockToggle");
            var sprT = O47Field<Toggle>(ui, "sprintHoldToggle");
            var hudT = O47Field<Toggle>(ui, "showMinimalHUDToggle");
            var bobT = O47Field<Toggle>(ui, "disableCameraBobToggle");
            if (fovS != null && Mathf.Abs(fovS.value - 90f) > 0.5f) sb.Append(" ui.fov=" + fovS.value.ToString("F1"));
            if (Mathf.Abs(opt.GetFOV() - 90f) > 0.5f) sb.Append(" dir.fov=" + opt.GetFOV().ToString("F1"));
            if (masterS != null && Mathf.Abs(masterS.value - 0.35f) > 0.05f) sb.Append(" ui.master=" + masterS.value.ToString("F2"));
            if (musicS != null && Mathf.Abs(musicS.value - 0.42f) > 0.05f) sb.Append(" ui.music=" + musicS.value.ToString("F2"));
            if (sfxS != null && Mathf.Abs(sfxS.value - 0.58f) > 0.05f) sb.Append(" ui.sfx=" + sfxS.value.ToString("F2"));
            if (sensS != null && Mathf.Abs(sensS.value - 0.77f) > 0.05f) sb.Append(" ui.sens=" + sensS.value.ToString("F2"));
            if (vacT != null && vacT.isOn != false) sb.Append(" ui.vacLock=" + vacT.isOn);
            if (opt.vacLockOnHold != false) sb.Append(" dir.vacLock=" + opt.vacLockOnHold);
            if (sprT != null && sprT.isOn != true) sb.Append(" ui.sprint=" + sprT.isOn);
            if (opt.sprintHold != true) sb.Append(" dir.sprint=" + opt.sprintHold);
            if (hudT != null && hudT.isOn != true) sb.Append(" ui.minHud=" + hudT.isOn);
            if (opt.GetShowMinimalHUD() != true) sb.Append(" dir.minHud=" + opt.GetShowMinimalHUD());
            if (bobT != null && bobT.isOn != false) sb.Append(" ui.noBob=" + bobT.isOn);
            if (opt.disableCameraBob != false) sb.Append(" dir.noBob=" + opt.disableCameraBob);
            diff = sb.ToString();
            return diff.Length == 0;
        }

        private static IEnumerator O47OpenOptions(PauseMenu pause, Action<OptionsUI> onOpened)
        {
            var optPrefabField = AccessTools.Field(typeof(PauseMenu), "optionsUI");
            var prefab = optPrefabField != null ? optPrefabField.GetValue(pause) as GameObject : null;
            VerifyO47(prefab != null, "PauseMenu.optionsUI prefab found");
            var go = UnityEngine.Object.Instantiate(prefab);
            var ui = go.GetComponent<OptionsUI>();
            VerifyO47(ui != null, "real OptionsUI instantiated");
            float dl = Time.realtimeSinceStartup + 5f;
            while (Time.realtimeSinceStartup < dl && ui.IsInitialzing)
                yield return null;
            yield return null;
            yield return null;
            onOpened(ui);
        }

        internal static IEnumerator TestOptions47RealUi(SceneContext scene, string mode)
        {
            VerifyO47(MultiplayerProfile.Isolated && !string.IsNullOrEmpty(MultiplayerProfile.ActiveDirectory),
                mode + " isolated profile active");
            VerifyO47(scene != null && GameContext.Instance != null && GameContext.Instance.OptionsDirector != null,
                mode + " scene & OptionsDirector ready");
            yield return null;

            string rootDir = Path.GetFullPath(MultiplayerProfile.ActiveDirectory);
            string prfPath = Path.Combine(rootDir, "slimerancher.prf");
            var opt = GameContext.Instance.OptionsDirector;
            var pause = PauseMenu.Instance;
            VerifyO47(pause != null, "PauseMenu.Instance ready");

            // Simulate active guest session with GuestWorld/GuestVacuumActive
            var spc = new SteamPeerConnections(false, delegate(byte[] _) { });
            var test = new RanchSession(spc);
            active = test;
            guestSession = test;
            test.session = 4701UL;
            GuestVacuumActive = true;
            MultiplayerProfile.SwitchToGuest();
            string guestDir = Path.GetFullPath(MultiplayerProfile.ActiveDirectory);
            Debug.Log("[O47] mode=" + mode + " root=" + rootDir + " guestDir=" + guestDir + " prfExists=" + File.Exists(prfPath));

            if (mode == "same")
            {
                // Open #1: record initial defaults, apply clearly non-default values via real UI controls, then Close()
                OptionsUI ui1 = null;
                yield return O47OpenOptions(pause, u => ui1 = u);
                Debug.Log("[O47] OPEN1_BEFORE " + O47Snapshot(ui1, opt));

                var fovS = O47Field<Slider>(ui1, "fovSlider");
                var masterS = O47Field<Slider>(ui1, "masterSlider");
                var musicS = O47Field<Slider>(ui1, "musicSlider");
                var sfxS = O47Field<Slider>(ui1, "sfxSlider");
                var sensS = O47Field<Slider>(ui1, "sensitivitySlider");
                var vacT = O47Field<Toggle>(ui1, "vacLockToggle");
                var sprT = O47Field<Toggle>(ui1, "sprintHoldToggle");
                var hudT = O47Field<Toggle>(ui1, "showMinimalHUDToggle");
                var bobT = O47Field<Toggle>(ui1, "disableCameraBobToggle");

                if (fovS != null) fovS.value = 90f;
                if (masterS != null) masterS.value = 0.35f;
                if (musicS != null) musicS.value = 0.42f;
                if (sfxS != null) sfxS.value = 0.58f;
                if (sensS != null) sensS.value = 0.77f;
                if (vacT != null) vacT.isOn = false;
                if (sprT != null) sprT.isOn = true;
                if (hudT != null) hudT.isOn = true;
                if (bobT != null) bobT.isOn = false;
                yield return null;
                Debug.Log("[O47] OPEN1_AFTER_SET " + O47Snapshot(ui1, opt));

                ui1.Close();
                yield return new WaitForSeconds(0.2f);
                long prfLen = File.Exists(prfPath) ? new FileInfo(prfPath).Length : -1;
                Debug.Log("[O47] AFTER_CLOSE1 prfExists=" + File.Exists(prfPath) + " prfLen=" + prfLen);
                VerifyO47(File.Exists(prfPath) && prfLen > 0, "Close() #1 persisted slimerancher.prf to isolated root");

                // Open #2 (same session): inspect actual UI control values & directors
                OptionsUI ui2 = null;
                yield return O47OpenOptions(pause, u => ui2 = u);
                Debug.Log("[O47] OPEN2 " + O47Snapshot(ui2, opt));
                string diff2;
                bool ok2 = O47CheckExpected(ui2, opt, out diff2);
                ui2.Close();
                yield return new WaitForSeconds(0.2f);

                // Open #3 (same session): inspect again
                OptionsUI ui3 = null;
                yield return O47OpenOptions(pause, u => ui3 = u);
                Debug.Log("[O47] OPEN3 " + O47Snapshot(ui3, opt));
                string diff3;
                bool ok3 = O47CheckExpected(ui3, opt, out diff3);
                ui3.Close();
                yield return null;

                VerifyO47(ok2, "Open #2 retained all UI & Director values (diff=" + diff2 + ")");
                VerifyO47(ok3, "Open #3 retained all UI & Director values (diff=" + diff3 + ")");
            }
            else if (mode == "reenter")
            {
                VerifyO47(File.Exists(prfPath), "reenter found persisted slimerancher.prf");
                OptionsUI uiR = null;
                yield return O47OpenOptions(pause, u => uiR = u);
                Debug.Log("[O47] REENTER_OPEN " + O47Snapshot(uiR, opt));
                string diffR;
                bool okR = O47CheckExpected(uiR, opt, out diffR);
                uiR.Close();
                VerifyO47(okR, "Cold reenter retained all UI & Director values (diff=" + diffR + ")");
            }

            MultiplayerProfile.RestoreHost();
            GuestVacuumActive = false;
            guestSession = null;
            active = null;
        }
    }
}
