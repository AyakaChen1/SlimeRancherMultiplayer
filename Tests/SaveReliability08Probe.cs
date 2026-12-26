// Offline 08 save reliability probe (two-round write + resume), compiled only with -PairTest.
using System;
using System.Collections;
using System.IO;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    public sealed partial class LobbyPanel
    {
        private IEnumerator ProbeSaveReliability08(SceneContext scene)
        {
            Debug.Log("[SAVE08] mode=single-resume (resume=" + resumeSmoke + ", isolated=" + MultiplayerProfile.Isolated + ")");
            IEnumerator checks = RanchSession.TestSaveReliability08(scene, resumeSmoke);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, resumeSmoke ? "[SAVE08] resume" : "[SAVE08] save");
        }
    }

    internal sealed partial class RanchSession
    {
        private const ulong Save08GuestPeer = 76561198000000808UL;
        private const Identifiable.Id Save08HostItem = Identifiable.Id.POGO_FRUIT;
        private const Identifiable.Id Save08GuestItem = Identifiable.Id.HEN;
        private const int Save08HostAddCount = 2;
        private const int Save08GuestTargetCount = 3;

        private static void VerifySave08(bool result, string label)
        {
            if (!result) throw new Exception("[SAVE08] " + label);
            Debug.Log("[SAVE08] OK " + label);
        }

        private static string Save08MarkerPath()
        {
            string dir = MultiplayerProfile.ActiveDirectory;
            if (string.IsNullOrEmpty(dir)) return null;
            return Path.Combine(dir, "save08-probe-state.txt");
        }

        private static int ReadBagCount(GuestBag bag, Identifiable.Id target)
        {
            if (bag == null) return 0;
            foreach (WorldFrame frame in bag.Snapshot(9081))
            {
                if (frame.Kind == WorldMessage.Inventory && (Identifiable.Id)frame.Species == target)
                    return frame.Count;
            }
            return 0;
        }

        internal static IEnumerator TestSaveReliability08(SceneContext scene, bool resume)
        {
            VerifySave08(MultiplayerProfile.Isolated && !string.IsNullOrEmpty(MultiplayerProfile.ActiveDirectory),
                "isolated test profile active (never touches player save)");
            VerifySave08(scene != null && scene.PlayerState != null && scene.PlayerState.Ammo != null && Director != null,
                "scene, PlayerState.Ammo, AutoSaveDirector ready");

            string markerPath = Save08MarkerPath();
            VerifySave08(!string.IsNullOrEmpty(markerPath), "marker path resolved in test profile");

            if (!resume)
            {
                // Round 1: Populate distinct host & guest inventories, save via real AutoSaveDirector.SaveAllNow().
                int hostBefore = scene.PlayerState.Ammo.GetCount(Save08HostItem);
                for (int i = 0; i < Save08HostAddCount; i++)
                {
                    bool added = scene.PlayerState.Ammo.MaybeAddToSlot(Save08HostItem, null);
                    VerifySave08(added, "host added " + Save08HostItem + " #" + (i + 1));
                }
                int expectedHostCount = scene.PlayerState.Ammo.GetCount(Save08HostItem);
                VerifySave08(expectedHostCount == hostBefore + Save08HostAddCount,
                    "host ammo count updated (" + hostBefore + " -> " + expectedHostCount + ")");

                GuestBag guestBag = new GuestBag();
                for (int i = 0; i < Save08GuestTargetCount; i++)
                {
                    bool claimed = guestBag.Claim(100 + i, Save08GuestItem);
                    VerifySave08(claimed, "guest bag claimed " + Save08GuestItem + " #" + (i + 1));
                }
                GuestBag.All[Save08GuestPeer] = guestBag;
                VerifySave08(ReadBagCount(guestBag, Save08GuestItem) == Save08GuestTargetCount,
                    "guest bag holds " + Save08GuestTargetCount + " " + Save08GuestItem);

                bool saved = Director.SaveAllNow();
                VerifySave08(saved, "AutoSaveDirector.SaveAllNow succeeded");

                string payload = Save08GuestPeer + "|"
                    + (int)Save08HostItem + "|" + expectedHostCount + "|"
                    + (int)Save08GuestItem + "|" + Save08GuestTargetCount;
                File.WriteAllText(markerPath, payload);
                VerifySave08(File.Exists(markerPath), "round-1 marker written: " + payload);
                yield return null;
                yield break;
            }

            // Round 2 (-srmp-smoke-resume): verify persisted host & guest items and clean ResetCoop teardown.
            VerifySave08(File.Exists(markerPath), "round-2 marker file exists");
            string[] parts = File.ReadAllText(markerPath).Trim().Split('|');
            VerifySave08(parts.Length == 5, "round-2 marker format valid");

            ulong savedPeer = 0;
            int hostItemCode = 0, expectedHost = 0, guestItemCode = 0, expectedGuest = 0;
            VerifySave08(ulong.TryParse(parts[0], out savedPeer)
                && int.TryParse(parts[1], out hostItemCode)
                && int.TryParse(parts[2], out expectedHost)
                && int.TryParse(parts[3], out guestItemCode)
                && int.TryParse(parts[4], out expectedGuest),
                "round-2 marker values parsed");

            Identifiable.Id hostItem = (Identifiable.Id)hostItemCode;
            Identifiable.Id guestItem = (Identifiable.Id)guestItemCode;
            int actualHost = scene.PlayerState.Ammo.GetCount(hostItem);
            VerifySave08(actualHost == expectedHost,
                "reload preserved host " + hostItem + " count=" + actualHost + " (expected " + expectedHost + ")");

            GuestBag reloadedBag;
            VerifySave08(GuestBag.All.TryGetValue(savedPeer, out reloadedBag) && reloadedBag != null,
                "reload restored GuestBag for peer " + savedPeer);
            int actualGuest = ReadBagCount(reloadedBag, guestItem);
            VerifySave08(actualGuest == expectedGuest,
                "reload preserved guest " + guestItem + " count=" + actualGuest + " (expected " + expectedGuest + ")");

            // Verify ResetCoop() and Stop() leave no static cross-save residue when returning to main menu / new game.
            RanchSession tempHost = EcoSession(scene, true, delegate(byte[] b) { });
            tempHost.session = 9082;
            tempHost.openedAdventurePods.Add("pod_residue_test");
            active = tempHost;
            tempHost.ResetCoop();
            VerifySave08(tempHost.openedAdventurePods.Count == 0,
                "ResetCoop cleared openedAdventurePods");
            tempHost.Stop();
            VerifySave08(active == null && !GuestVacuumActive,
                "Stop cleared active session and GuestVacuumActive");

            GuestBag.All.Clear();
            VerifySave08(GuestBag.All.Count == 0,
                "new-game clear leaves no static GuestBag residue");

            yield return null;
        }
    }
}
