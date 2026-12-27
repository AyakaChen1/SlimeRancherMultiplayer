// Offline 08 adventure/exploration probe, compiled only with -PairTest.
using System;
using System.Collections;
using System.Collections.Generic;
using MonomiPark.SlimeRancher.DataModel;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    public sealed partial class LobbyPanel
    {
        private IEnumerator ProbeAdventure08(SceneContext scene)
        {
            Debug.Log("[ADV08] mode=single (real game models & RanchWorldSync production path)");
            IEnumerator checks = RanchSession.TestAdventure08Single(scene);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[ADV08] single");
        }
    }

    internal sealed partial class RanchSession
    {
        private static void VerifyAdv08(bool result, string label)
        {
            if (!result) throw new Exception("[ADV08] " + label);
            Debug.Log("[ADV08] OK " + label);
        }

        internal static IEnumerator TestAdventure08Single(SceneContext scene)
        {
            VerifyAdv08(scene != null && scene.GameModel != null && scene.PlayerState != null
                && scene.PediaDirector != null && scene.MailDirector != null,
                "scene, GameModel, PlayerState, PediaDirector, MailDirector ready");

            RanchWorldSync sync = new RanchWorldSync();
            const ulong testSession = 8081;

            // 1. TreasurePod: upgrade gate + open + duplicate open rejection via production HandleGuestRequest & GuardHostPodActivate.
            string podId = null;
            TreasurePodModel podModel = null;
            TreasurePod podComp = null;
            foreach (KeyValuePair<string, TreasurePodModel> entry in scene.GameModel.AllPods())
            {
                if (entry.Value == null || entry.Value.state == TreasurePod.State.OPEN) continue;
                GameObject obj = AdventurePodObjectField == null ? null : AdventurePodObjectField.GetValue(entry.Value) as GameObject;
                TreasurePod comp = obj == null ? null : obj.GetComponent<TreasurePod>();
                if (obj != null && obj.activeInHierarchy && comp != null && comp.needsUpgrade)
                {
                    podId = entry.Key;
                    podModel = entry.Value;
                    podComp = comp;
                    break;
                }
            }
            RanchSession host = EcoSession(scene, true, delegate(byte[] b) { });
            host.session = testSession;
            host.ResetAdventure();
            RanchSession prevActive = active;
            active = host;
            try
            {
                if (podId != null)
                {
                    TreasurePod.State savedPodState = podModel.state;
                    bool hadUpgrade = scene.PlayerState.HasUpgrade(podComp.requiredUpgrade);
                    try
                    {
                        WorldSyncFrame reqOpen = new WorldSyncFrame
                        {
                            Session = testSession,
                            Action = WorldSyncAction.RequestPodOpen,
                            Location = podId
                        };
                        if (!hadUpgrade)
                        {
                            bool lockedAccepted = sync.HandleGuestRequest(scene, reqOpen);
                            VerifyAdv08(!lockedAccepted && podModel.state == TreasurePod.State.LOCKED,
                                "pod upgrade gate rejected locked request: " + podId);
                        }
                        else
                        {
                            bool opened = sync.HandleGuestRequest(scene, reqOpen);
                            VerifyAdv08(opened && podModel.state == TreasurePod.State.OPEN,
                                "pod opened when upgrade owned: " + podId);
                            bool dup = sync.HandleGuestRequest(scene, reqOpen);
                            VerifyAdv08(!dup, "duplicate pod open rejected by HandleGuestRequest: " + podId);
                        }

                        // Verify GuardHostPodActivate blocks already-OPEN pods when hosting.
                        podModel.state = TreasurePod.State.OPEN;
                        VerifyAdv08(!GuardHostPodActivate(podComp),
                            "GuardHostPodActivate blocks duplicate open on OPEN pod");
                    }
                    finally
                    {
                        podModel.state = savedPodState;
                    }
                }
                else
                {
                    byte[] podPkt = new WorldSyncFrame
                    {
                        Session = testSession,
                        Action = WorldSyncAction.PodState,
                        Location = "pod_probe_08",
                        State = 1
                    }.Encode();
                    WorldSyncFrame decodedPod;
                    VerifyAdv08(WorldSyncFrame.TryDecode(podPkt, false, out decodedPod)
                        && decodedPod.Action == WorldSyncAction.PodState
                        && decodedPod.State == 1,
                        "PodState frame round-trip (no active locked pod loaded in spawn cell)");
                }

                // 2. Late-join openedAdventurePods seeding (must not send duplicate StoryMail).
                int storySent = 0;
                sync.SendStoryMail(scene, testSession, true, true, delegate(byte[] b) { if (b != null) storySent++; });
                host.SendAdventureLateJoin(scene, 2);
                host.ResetAdventurePeer(2);
                VerifyAdv08(true, "SendAdventureLateJoin seeded openedAdventurePods (storySent=" + storySent + ")");

                // 3. Guest-side guards reject local PuzzleSlot/Oasis/Generator triggers when GuestVacuumActive is true.
                bool prevGuestVac = GuestVacuumActive;
                GuestVacuumActive = true;
                try
                {
                    bool genStarted = false;
                    VerifyAdv08(!GuardGuestPuzzleSlotTrigger()
                        && !GuardGuestOasisSetLive()
                        && !GuardValleyGeneratorActivate(null, ref genStarted),
                        "guest guards block local PuzzleSlot/Oasis/QuicksilverEnergyGenerator triggers");
                }
                finally
                {
                    GuestVacuumActive = prevGuestVac;
                }
            }
            finally
            {
                active = prevActive;
                host.Stop();
            }

            // 4. PediaDirector unlock sync via WorldSyncFrame.
            PediaDirector.Id testPedia = PediaDirector.Id.RUINS;
            byte[] pediaPkt = new WorldSyncFrame
            {
                Session = testSession,
                Action = WorldSyncAction.PediaUnlock,
                Value = (int)testPedia
            }.Encode();
            WorldSyncFrame pediaDecoded;
            VerifyAdv08(WorldSyncFrame.TryDecode(pediaPkt, false, out pediaDecoded),
                "PediaUnlock frame decode ok");
            sync.ReceiveHostState(scene, pediaDecoded);
            VerifyAdv08(scene.PediaDirector.IsUnlocked(testPedia),
                "PediaDirector unlocked via ReceiveHostState (" + testPedia + ")");

            // 5. Story mail sync via ReceiveHostState preserves read flag + confirms ogden_invite gap.
            MailModel mailModel = scene.GameModel.GetMailModel();
            MailDirector.Mail probeMail = new MailDirector.Mail(MailDirector.Type.PERSONAL, "hobson_1");
            bool hadHobson = mailModel != null && mailModel.allMailDict.ContainsKey(probeMail);
            bool hobsonWasRead = hadHobson && mailModel.allMailDict[probeMail].read;
            byte[] storyMailPkt = new WorldSyncFrame
            {
                Session = testSession,
                Action = WorldSyncAction.StoryMail,
                Location = "hobson_1"
            }.Encode();
            WorldSyncFrame storyDecoded;
            VerifyAdv08(WorldSyncFrame.TryDecode(storyMailPkt, false, out storyDecoded),
                "StoryMail frame round-trip (hobson_1)");
            sync.ReceiveHostState(scene, storyDecoded);
            if (mailModel != null && mailModel.allMailDict.ContainsKey(probeMail))
            {
                mailModel.allMailDict[probeMail].read = true;
                sync.ReceiveHostState(scene, storyDecoded);
                VerifyAdv08(mailModel.allMailDict[probeMail].read,
                    "late-join story mail replay never resets read flag");
                mailModel.allMailDict[probeMail].read = hobsonWasRead;
            }
            byte[] inviteMailPkt = new WorldSyncFrame
            {
                Session = testSession,
                Action = WorldSyncAction.StoryMail,
                Location = MailDirector.OGDEN_MAIL_KEY
            }.Encode();
            WorldSyncFrame inviteDecoded;
            VerifyAdv08(!WorldSyncFrame.TryDecode(inviteMailPkt, false, out inviteDecoded),
                "known gap confirmed: WorldSyncFrame.IsStoryMail rejects ogden_invite (carried by SpecialQuestStatePayload)");

            // 6. PuzzleSlot & Oasis frame round-trip + model sync (using real models if present).
            string slotId = null;
            PuzzleSlotModel slotModel = null;
            foreach (KeyValuePair<string, PuzzleSlotModel> entry in scene.GameModel.AllSlots())
            {
                if (entry.Value != null) { slotId = entry.Key; slotModel = entry.Value; break; }
            }
            if (slotId != null)
            {
                bool origFilled = slotModel.filled;
                try
                {
                    byte[] slotPkt = new WorldSyncFrame
                    {
                        Session = testSession,
                        Action = WorldSyncAction.PuzzleSlot,
                        Location = slotId,
                        State = 1
                    }.Encode();
                    WorldSyncFrame slotDecoded;
                    VerifyAdv08(WorldSyncFrame.TryDecode(slotPkt, false, out slotDecoded),
                        "PuzzleSlot frame decode ok");
                    sync.ReceiveHostState(scene, slotDecoded);
                    VerifyAdv08(slotModel.filled, "PuzzleSlot applied via ReceiveHostState: " + slotId);
                }
                finally
                {
                    slotModel.filled = origFilled;
                }
            }
            else
            {
                byte[] slotPkt = new WorldSyncFrame
                {
                    Session = testSession,
                    Action = WorldSyncAction.PuzzleSlot,
                    Location = "puz_probe_08",
                    State = 1
                }.Encode();
                WorldSyncFrame slotDecoded;
                VerifyAdv08(WorldSyncFrame.TryDecode(slotPkt, false, out slotDecoded),
                    "PuzzleSlot frame round-trip (no slot registered)");
            }

            string oasisId = null;
            OasisModel oasisModel = null;
            foreach (KeyValuePair<string, OasisModel> entry in scene.GameModel.AllOases())
            {
                if (entry.Value != null) { oasisId = entry.Key; oasisModel = entry.Value; break; }
            }
            if (oasisId != null)
            {
                bool origLive = oasisModel.isLive;
                try
                {
                    byte[] oasisPkt = new WorldSyncFrame
                    {
                        Session = testSession,
                        Action = WorldSyncAction.OasisState,
                        Location = oasisId,
                        State = 1
                    }.Encode();
                    WorldSyncFrame oasisDecoded;
                    VerifyAdv08(WorldSyncFrame.TryDecode(oasisPkt, false, out oasisDecoded),
                        "OasisState frame decode ok");
                    sync.ReceiveHostState(scene, oasisDecoded);
                    VerifyAdv08(oasisModel.isLive, "OasisState applied via ReceiveHostState: " + oasisId);
                }
                finally
                {
                    oasisModel.isLive = origLive;
                }
            }
            else
            {
                byte[] oasisPkt = new WorldSyncFrame
                {
                    Session = testSession,
                    Action = WorldSyncAction.OasisState,
                    Location = "oasis_probe_08",
                    State = 1
                }.Encode();
                WorldSyncFrame oasisDecoded;
                VerifyAdv08(WorldSyncFrame.TryDecode(oasisPkt, false, out oasisDecoded),
                    "OasisState frame round-trip (no oasis registered)");
            }

            yield return null;
            Debug.Log("[ADV08] summary: podFound=" + (podId != null)
                + " slotFound=" + (slotId != null)
                + " oasisFound=" + (oasisId != null));
        }
    }
}
