// Offline door tests, compiled only with -PairTest and run using disposable profiles.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using MonomiPark.SlimeRancher.DataModel;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    public sealed partial class LobbyPanel
    {
        private IEnumerator ProbeDoor(SceneContext scene)
        {
            string[] args = Environment.GetCommandLineArgs();
            int ix = Array.IndexOf(args, "-srmp-pair");
            bool dual = Array.IndexOf(args, "-srmp-door-pair") >= 0;
            if (dual)
            {
                source = args[ix + 1] == "host";
                int port = int.Parse(args[ix + 2]);
                pair = new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, source ? port : port + 1));
                pair.Connect(System.Net.IPAddress.Loopback, source ? port + 1 : port);
            }
            IEnumerator checks = dual ? RanchSession.TestDoorPair(scene, source, PairSend, pair) : RanchSession.TestDoor(scene, resumeSmoke);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[DOOR] " + (resumeSmoke ? "reload" : (dual ? "pair" : "single")));
        }
    }

    internal sealed partial class RanchSession
    {
        private static void VerifyDoor(bool result, string label)
        {
            if (!result) throw new Exception("[DOOR] " + label);
            Debug.Log("[DOOR] OK " + label);
        }

        private static List<KeyValuePair<string, AccessDoorModel>> FindExpansionDoors(SceneContext scene, bool requireLinked)
        {
            List<KeyValuePair<string, AccessDoorModel>> found = new List<KeyValuePair<string, AccessDoorModel>>();
            foreach (KeyValuePair<string, AccessDoorModel> entry in scene.GameModel.AllDoors().OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                if (entry.Value == null || entry.Value.state != AccessDoor.State.LOCKED || !RanchDoors.IsLoaded(entry.Value)) continue;
                AccessDoor door = SharedDoors.GetDoor(entry.Value);
                if (door == null || SharedDoors.GetPurchaseCost(door) <= 0) continue;
                if (requireLinked && (door.linkedDoors == null || door.linkedDoors.Length == 0)) continue;
                found.Add(entry);
            }
            return found;
        }

        private static KeyValuePair<string, AccessDoorModel> FindSlimeGateDoor(SceneContext scene)
        {
            foreach (KeyValuePair<string, AccessDoorModel> entry in scene.GameModel.AllDoors().OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                if (entry.Value == null || entry.Value.state != AccessDoor.State.LOCKED || !RanchDoors.IsLoaded(entry.Value)) continue;
                AccessDoor door = SharedDoors.GetDoor(entry.Value);
                if (door == null || SharedDoors.GetPurchaseCost(door) > 0) continue;
                if (SharedDoors.IsSlimeGate(door)) return entry;
            }
            return new KeyValuePair<string, AccessDoorModel>(null, null);
        }

        private static bool TryFindInactiveSlimeGate(SceneContext scene, out string gateId, out AccessDoorModel gateModel, out GameObject gateRoot)
        {
            gateId = null;
            gateModel = null;
            gateRoot = null;
            foreach (KeyValuePair<string, AccessDoorModel> entry in scene.GameModel.AllDoors().OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                if (entry.Value == null || entry.Value.state != AccessDoor.State.LOCKED) continue;
                AccessDoor door = SharedDoors.GetDoor(entry.Value);
                if (door == null || door.gameObject == null || !door.gameObject.scene.IsValid()) continue;
                if (SharedDoors.GetPurchaseCost(door) > 0) continue;
                if (!SharedDoors.IsSlimeGate(door)) continue;
                gateId = entry.Key;
                gateModel = entry.Value;
                gateRoot = door.gameObject;
                return true;
            }
            return false;
        }

        private static string DoorProbeStatePath()
        {
            string dir = MultiplayerProfile.ActiveDirectory;
            if (string.IsNullOrEmpty(dir)) return null;
            return Path.Combine(dir, "door-probe-state.txt");
        }

        internal static IEnumerator TestDoor(SceneContext scene, bool resume)
        {
            string statePath = DoorProbeStatePath();
            if (resume)
            {
                VerifyDoor(!string.IsNullOrEmpty(statePath) && File.Exists(statePath), "reload marker file exists");
                string[] parts = File.ReadAllText(statePath).Trim().Split('|');
                VerifyDoor(parts.Length >= 5, "reload marker format valid");
                string savedA = parts[0];
                string savedB = parts[1];
                int expectedCurrency = int.Parse(parts[2]);
                int expectedKeys = int.Parse(parts[3]);
                string savedGateId = parts[4];

                AccessDoorModel modelA;
                VerifyDoor(scene.GameModel.AllDoors().TryGetValue(savedA, out modelA) && modelA != null && modelA.state == AccessDoor.State.OPEN,
                    "reload kept exact door A OPEN: " + savedA);
                if (!string.IsNullOrEmpty(savedB))
                {
                    AccessDoorModel modelB;
                    VerifyDoor(scene.GameModel.AllDoors().TryGetValue(savedB, out modelB) && modelB != null && modelB.state == AccessDoor.State.OPEN,
                        "reload kept exact linked door B OPEN: " + savedB);
                }
                VerifyDoor(!string.IsNullOrEmpty(savedGateId), "reload marker recorded real slime gate id");
                AccessDoorModel modelGate;
                VerifyDoor(scene.GameModel.AllDoors().TryGetValue(savedGateId, out modelGate) && modelGate != null && modelGate.state == AccessDoor.State.OPEN,
                    "reload kept exact slime gate OPEN: " + savedGateId);
                VerifyDoor(expectedKeys == 1, "reload marker expected keys == 1");
                VerifyDoor(scene.PlayerState.GetCurrency() == expectedCurrency,
                    "reload exact currency: expected=" + expectedCurrency + " actual=" + scene.PlayerState.GetCurrency());
                VerifyDoor(scene.PlayerState.GetKeys() == expectedKeys,
                    "reload exact keys: expected=" + expectedKeys + " actual=" + scene.PlayerState.GetKeys());
                yield break;
            }

            List<byte[]> wire = new List<byte[]>();
            RanchSession host = EcoSession(scene, true, wire.Add);
            PlayerModel player = scene.GameModel.GetPlayerModel();

            // 1. Expansion doors: prefer a native linked pair; otherwise temporarily link the first two real loaded expansion doors.
            List<KeyValuePair<string, AccessDoorModel>> linked = FindExpansionDoors(scene, true);
            List<KeyValuePair<string, AccessDoorModel>> allExp = FindExpansionDoors(scene, false);
            VerifyDoor(allExp.Count >= 1, "found loaded locked expansion doors: " + allExp.Count);

            KeyValuePair<string, AccessDoorModel> expA = linked.Count > 0 ? linked[0] : allExp[0];
            AccessDoor doorA = SharedDoors.GetDoor(expA.Value);
            int cost = SharedDoors.GetPurchaseCost(doorA);
            AccessDoor[] originalLinked = doorA.linkedDoors;
            bool tempLinked = false;
            AccessDoor doorB = null;
            string doorBId = "";

            if (linked.Count > 0 && originalLinked != null && originalLinked.Length > 0 && originalLinked[0] != null)
            {
                doorB = originalLinked[0];
                doorBId = doorB.id;
            }
            else if (allExp.Count >= 2)
            {
                doorB = SharedDoors.GetDoor(allExp[1].Value);
                doorBId = allExp[1].Key;
                doorA.linkedDoors = new AccessDoor[] { doorB };
                tempLinked = true;
                Debug.Log("[DOOR] temporarily linked real loaded expansion doors A=" + expA.Key + " B=" + doorBId);
            }

            try
            {
                player.currency = cost * 3 + 500;
                int initial = player.currency;

                AccessDoorUI uiPrefab = Resources.FindObjectsOfTypeAll<AccessDoorUI>().FirstOrDefault();
                AccessDoorUI staleUi = uiPrefab != null ? UnityEngine.Object.Instantiate(uiPrefab) : null;
                if (staleUi != null)
                    AccessTools.Field(typeof(AccessDoorUI), "door").SetValue(staleUi, doorA);

                // Guest unlocks A first (A=OPEN, linked B=CLOSED, charges exactly 1x cost).
                WorldSyncFrame reqA = new WorldSyncFrame { Session = 45, Action = WorldSyncAction.RequestDoorUnlock, Location = expA.Key };
                VerifyDoor(host.worldSync.HandleGuestRequest(scene, reqA), "guest unlocks A first");
                VerifyDoor(expA.Value.state == AccessDoor.State.OPEN, "guest opened A");
                VerifyDoor(player.currency == initial - cost, "guest unlock A charged once");

                // Host clicks UnlockDoor on stale UI opened before guest unlocked A.
                if (staleUi != null)
                {
                    staleUi.UnlockDoor();
                    VerifyDoor(player.currency == initial - cost, "host stale AccessDoorUI.UnlockDoor did NOT double-charge");
                    UnityEngine.Object.Destroy(staleUi.gameObject);
                }

                // Replay on OPEN A must fail with no extra charge.
                VerifyDoor(!host.worldSync.HandleGuestRequest(scene, reqA), "stale unlock on OPEN A rejected");
                VerifyDoor(player.currency == initial - cost, "no second charge on OPEN A");

                if (!string.IsNullOrEmpty(doorBId))
                {
                    AccessDoorModel modelB = scene.GameModel.AllDoors()[doorBId];
                    VerifyDoor(modelB.state == AccessDoor.State.CLOSED, "linked door B is CLOSED after guest unlocks A");

                    // Host stale AccessDoorUI on CLOSED linked door B must open it for free.
                    if (uiPrefab != null)
                    {
                        AccessDoorUI staleB = UnityEngine.Object.Instantiate(uiPrefab);
                        AccessTools.Field(typeof(AccessDoorUI), "door").SetValue(staleB, doorB);
                        staleB.UnlockDoor();
                        VerifyDoor(modelB.state == AccessDoor.State.OPEN, "host UnlockDoor on CLOSED linked B opened it");
                        VerifyDoor(player.currency == initial - cost, "host UnlockDoor on CLOSED linked B did NOT charge");
                        UnityEngine.Object.Destroy(staleB.gameObject);
                    }
                    else
                    {
                        WorldSyncFrame reqB = new WorldSyncFrame { Session = 45, Action = WorldSyncAction.RequestDoorUnlock, Location = doorBId };
                        VerifyDoor(host.worldSync.HandleGuestRequest(scene, reqB) && modelB.state == AccessDoor.State.OPEN,
                            "guest opens CLOSED linked B for free");
                        VerifyDoor(player.currency == initial - cost, "free open B did not charge");
                    }

                    // Reverse order check: reset A=LOCKED, B=LOCKED, host unlocks A first, guest opens B for free.
                    doorA.CurrState = AccessDoor.State.LOCKED;
                    doorB.CurrState = AccessDoor.State.LOCKED;
                    int beforeHost = player.currency;
                    scene.PlayerState.SpendCurrency(cost);
                    doorA.CurrState = AccessDoor.State.OPEN;
                    if (doorB.CurrState == AccessDoor.State.LOCKED) doorB.CurrState = AccessDoor.State.CLOSED;
                    WorldSyncFrame reqB2 = new WorldSyncFrame { Session = 45, Action = WorldSyncAction.RequestDoorUnlock, Location = doorBId };
                    VerifyDoor(host.worldSync.HandleGuestRequest(scene, reqB2) && modelB.state == AccessDoor.State.OPEN,
                        "host-first A then guest B opens for free");
                    VerifyDoor(player.currency == beforeHost - cost, "host-first A then guest B charged once");
                    VerifyDoor(!host.worldSync.HandleGuestRequest(scene, reqB2), "replay on OPEN linked door B rejected");
                }
            }
            finally
            {
                if (tempLinked) doorA.linkedDoors = originalLinked;
            }

            // 2. Slime Gate (key door): prefer loaded; else temporarily activate an inactive real scene gate.
            // Keep the opened gate state and deducted key count (2 -> 1) so reload verifies persistence.
            string testedGateId = "";
            KeyValuePair<string, AccessDoorModel> gate = FindSlimeGateDoor(scene);
            if (!string.IsNullOrEmpty(gate.Key))
            {
                testedGateId = gate.Key;
                player.SetKeys(2);
                WorldSyncFrame reqGate = new WorldSyncFrame { Session = 45, Action = WorldSyncAction.RequestDoorUnlock, Location = gate.Key };
                VerifyDoor(host.worldSync.HandleGuestRequest(scene, reqGate), "guest unlocked loaded slime gate");
                VerifyDoor(gate.Value.state == AccessDoor.State.OPEN && player.keys == 1, "slime gate spent 1 key");
                VerifyDoor(!host.worldSync.HandleGuestRequest(scene, reqGate) && player.keys == 1, "slime gate replay idempotent");
            }
            else
            {
                string inactiveGateId;
                AccessDoorModel inactiveGateModel;
                GameObject inactiveGateRoot;
                VerifyDoor(TryFindInactiveSlimeGate(scene, out inactiveGateId, out inactiveGateModel, out inactiveGateRoot),
                    "found real SlimeGateActivator in current loaded scene");
                bool wasActive = inactiveGateRoot.activeSelf;
                try
                {
                    inactiveGateRoot.SetActive(true);
                    testedGateId = inactiveGateId;
                    player.SetKeys(2);
                    WorldSyncFrame reqGate = new WorldSyncFrame { Session = 45, Action = WorldSyncAction.RequestDoorUnlock, Location = inactiveGateId };
                    VerifyDoor(host.worldSync.HandleGuestRequest(scene, reqGate), "slime gate (temp-activated) unlocked");
                    VerifyDoor(inactiveGateModel.state == AccessDoor.State.OPEN && player.keys == 1, "slime gate (temp-activated) spent 1 key");
                    VerifyDoor(!host.worldSync.HandleGuestRequest(scene, reqGate) && player.keys == 1, "slime gate (temp-activated) replay idempotent");
                }
                finally
                {
                    inactiveGateRoot.SetActive(wasActive);
                }
            }

            int finalCurrency = scene.PlayerState.GetCurrency();
            int finalKeys = scene.PlayerState.GetKeys();
            VerifyDoor(finalKeys == 1, "final keys == 1 before save: actual=" + finalKeys);
            if (!string.IsNullOrEmpty(statePath))
                File.WriteAllText(statePath, expA.Key + "|" + doorBId + "|" + finalCurrency + "|" + finalKeys + "|" + testedGateId);

            VerifyDoor(Director.SaveAllNow(), "save after door probe");
            yield break;
        }

        internal static IEnumerator TestDoorPair(SceneContext scene, bool host, Action<byte[]> send, System.Net.Sockets.UdpClient socket)
        {
            RanchSession test = EcoSession(scene, host, send);
            PlayerModel player = scene.GameModel.GetPlayerModel();
            string targetDoorA = null;
            string targetDoorB = null;
            AccessDoor doorA = null;
            AccessDoor[] originalLinked = null;
            bool tempLinked = false;
            int cost = 0;
            int initial = 0;
            bool hostOpened = false;
            bool guestSent = false;
            bool done = false;

            try
            {
                if (host)
                {
                    List<KeyValuePair<string, AccessDoorModel>> linked = FindExpansionDoors(scene, true);
                    List<KeyValuePair<string, AccessDoorModel>> allExp = FindExpansionDoors(scene, false);
                    VerifyDoor(allExp.Count >= 1, "pair host found expansion doors: " + allExp.Count);
                    KeyValuePair<string, AccessDoorModel> expA = linked.Count > 0 ? linked[0] : allExp[0];
                    targetDoorA = expA.Key;
                    doorA = SharedDoors.GetDoor(expA.Value);
                    cost = SharedDoors.GetPurchaseCost(doorA);
                    originalLinked = doorA.linkedDoors;
                    if (linked.Count > 0 && originalLinked != null && originalLinked.Length > 0 && originalLinked[0] != null)
                    {
                        targetDoorB = originalLinked[0].id;
                    }
                    else if (allExp.Count >= 2)
                    {
                        AccessDoor doorB = SharedDoors.GetDoor(allExp[1].Value);
                        targetDoorB = allExp[1].Key;
                        doorA.linkedDoors = new AccessDoor[] { doorB };
                        tempLinked = true;
                        Debug.Log("[DOOR] pair host temporarily linked A=" + targetDoorA + " B=" + targetDoorB);
                    }
                    player.currency = cost * 2 + 500;
                    initial = player.currency;
                }

                float nextPing = 0f;
                float timeout = Time.realtimeSinceStartup + 25f;
                while (!done && Time.realtimeSinceStartup < timeout)
                {
                    float now = Time.realtimeSinceStartup;
                    while (socket.Available > 0)
                    {
                        System.Net.IPEndPoint remote = null;
                        byte[] packet;
                        try { packet = socket.Receive(ref remote); }
                        catch (System.Net.Sockets.SocketException) { continue; }

                        if (host && packet[0] == 243)
                        {
                            if (!hostOpened)
                            {
                                hostOpened = true;
                                scene.PlayerState.SpendCurrency(cost);
                                doorA.CurrState = AccessDoor.State.OPEN;
                                if (!string.IsNullOrEmpty(targetDoorB))
                                {
                                    AccessDoor doorB = SharedDoors.GetDoor(scene.GameModel.AllDoors()[targetDoorB]);
                                    if (doorB != null && doorB.CurrState == AccessDoor.State.LOCKED)
                                        doorB.CurrState = AccessDoor.State.CLOSED;
                                }
                            }
                            test.doors.SendChanged(scene, test.transport, 45, true);
                            string idMsg = string.IsNullOrEmpty(targetDoorB) ? targetDoorA : (targetDoorA + "|" + targetDoorB);
                            byte[] payload = System.Text.Encoding.UTF8.GetBytes(idMsg);
                            byte[] info = new byte[payload.Length + 1];
                            info[0] = 244;
                            Buffer.BlockCopy(payload, 0, info, 1, payload.Length);
                            send(info);
                            continue;
                        }
                        if (!host && packet[0] == 244)
                        {
                            string text = System.Text.Encoding.UTF8.GetString(packet, 1, packet.Length - 1);
                            string[] parts = text.Split('|');
                            targetDoorA = parts[0];
                            targetDoorB = parts.Length > 1 ? parts[1] : null;
                            if (!guestSent)
                            {
                                guestSent = true;
                                string reqLoc = string.IsNullOrEmpty(targetDoorB) ? targetDoorA : targetDoorB;
                                byte[] req = new WorldSyncFrame { Session = 45, Action = WorldSyncAction.RequestDoorUnlock, Location = reqLoc }.Encode();
                                send(req);
                                send(req);
                            }
                            continue;
                        }
                        if (host && packet[0] == 245)
                        {
                            VerifyDoor(player.currency == initial - cost, "pair host charged exactly once");
                            AccessDoorModel modelA = scene.GameModel.AllDoors()[targetDoorA];
                            VerifyDoor(modelA.state == AccessDoor.State.OPEN, "pair host A is OPEN");
                            if (!string.IsNullOrEmpty(targetDoorB))
                                VerifyDoor(scene.GameModel.AllDoors()[targetDoorB].state == AccessDoor.State.OPEN, "pair host linked B is OPEN");
                            done = true;
                            break;
                        }
                        if (!host && packet[0] == DoorFrame.Kind)
                        {
                            DoorFrame frame;
                            if (DoorFrame.TryDecode(packet, out frame))
                                test.doors.Receive(scene, frame);
                            continue;
                        }
                        if (host && packet[0] == WorldSyncFrame.Kind)
                        {
                            WorldSyncFrame wsFrame;
                            if (WorldSyncFrame.TryDecode(packet, true, out wsFrame))
                                test.ReceiveWorldSync(2, wsFrame);
                            test.doors.SendChanged(scene, test.transport, 45, true);
                            continue;
                        }
                    }

                    if (!host && !guestSent && now >= nextPing)
                    {
                        send(new byte[] { 243 });
                        nextPing = now + 0.3f;
                    }
                    if (!host && guestSent && !string.IsNullOrEmpty(targetDoorA))
                    {
                        string checkId = string.IsNullOrEmpty(targetDoorB) ? targetDoorA : targetDoorB;
                        AccessDoorModel dm;
                        if (scene.GameModel.AllDoors().TryGetValue(checkId, out dm) && dm != null && dm.state == AccessDoor.State.OPEN)
                        {
                            VerifyDoor(true, "pair guest observed door OPEN: " + checkId);
                            for (int i = 0; i < 3; i++) send(new byte[] { 245 });
                            done = true;
                        }
                    }
                    yield return null;
                }
                VerifyDoor(done, "pair probe finished before timeout");
            }
            finally
            {
                if (tempLinked && doorA != null) doorA.linkedDoors = originalLinked;
            }
        }
    }
}
