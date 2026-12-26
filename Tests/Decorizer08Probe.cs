// Offline 08 Decorizer probe, compiled only with -PairTest and run using disposable profiles.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using MonomiPark.SlimeRancher.DataModel;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    public sealed partial class LobbyPanel
    {
        private IEnumerator ProbeDecorizer08(SceneContext scene)
        {
            IEnumerator checks = RanchSession.TestDecorizer08(scene, true, PairSend, null);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[DECORIZER08] single");
        }
    }

    internal sealed partial class RanchSession
    {
        private static void VerifyDecorizer08(bool result, string label)
        {
            if (!result) throw new Exception("[DECORIZER08] " + label);
            Debug.Log("[DECORIZER08] OK " + label);
        }

        internal static IEnumerator TestDecorizer08(SceneContext scene, bool isHost, Action<byte[]> send, System.Net.Sockets.UdpClient socket)
        {
            VerifyDecorizer08(scene != null && scene.GameModel != null && scene.Player != null && scene.PlayerState != null, "scene initialized");

            DecorizerModel model = scene.GameModel.GetDecorizerModel();
            VerifyDecorizer08(model != null, "DecorizerModel present");

            DecorizerStorage storage = null;
            bool createdTempStorage = false;
            GameObject tempGo = null;
            DecorizerStorage[] activeAll = UnityEngine.Object.FindObjectsOfType<DecorizerStorage>();
            for (int i = 0; i < activeAll.Length; i++)
            {
                DecorizerStorage cand = activeAll[i];
                if (cand == null || !cand.gameObject.scene.IsValid() || !cand.gameObject.activeInHierarchy) continue;
                try
                {
                    if (!string.IsNullOrEmpty(cand.id))
                    {
                        storage = cand;
                        break;
                    }
                }
                catch (Exception)
                {
                    // Skip uninitialized IdHandler instances whose director is null.
                }
            }
            if (storage == null)
            {
                tempGo = new GameObject("SRMP_TestDecorizerStorage");
                tempGo.SetActive(false);
                IdDirector dir = tempGo.AddComponent<IdDirector>();
                storage = tempGo.AddComponent<DecorizerStorage>();
                FieldInfo dirField = AccessTools.Field(typeof(IdHandler), "director");
                if (dirField != null) dirField.SetValue(storage, dir);
                FieldInfo dictField = AccessTools.Field(typeof(IdDirector), "persistenceDict");
                if (dictField != null)
                {
                    var dict = dictField.GetValue(dir) as System.Collections.IDictionary;
                    if (dict != null) dict[storage] = "dec_test_08";
                }
                PropertyInfo idProp = AccessTools.Property(typeof(IdHandler), "id");
                if (idProp != null && idProp.GetSetMethod(true) != null)
                    idProp.GetSetMethod(true).Invoke(storage, new object[] { "dec_test_08" });
                storage.SetModel(model);
                tempGo.transform.position = scene.Player.transform.position;
                tempGo.SetActive(true);
                createdTempStorage = true;
            }
            string storageId = storage == null ? null : storage.id;
            VerifyDecorizer08(storage != null && !string.IsNullOrEmpty(storageId), "DecorizerStorage ready: " + (storageId ?? "null"));

            // Prepare a real DECORIZER SiloCatcher: prefer one already attached to the real storage;
            // otherwise clone a real scene SiloCatcher (preserving its vanilla audio/FX/acceleration setup).
            SiloCatcher catcher = storage.GetComponentInChildren<SiloCatcher>();
            GameObject tempCatcherGo = null;
            FieldInfo hasStartedField = AccessTools.Field(typeof(SiloCatcher), "hasStarted");
            FieldInfo collectedField = AccessTools.Field(typeof(SiloCatcher), "collectedThisFrame");
            FieldInfo regionField = AccessTools.Field(typeof(SiloCatcher), "region");
            FieldInfo audioField = AccessTools.Field(typeof(SiloCatcher), "audioSource");
            FieldInfo accelInField = AccessTools.Field(typeof(SiloCatcher), "accelerationInput");
            FieldInfo accelOutField = AccessTools.Field(typeof(SiloCatcher), "accelerationOutput");
            FieldInfo siloField = AccessTools.Field(typeof(SiloCatcher), "storageSilo");
            FieldInfo glitchField = AccessTools.Field(typeof(SiloCatcher), "storageGlitch");

            if (catcher == null)
            {
                SiloCatcher template = null;
                SiloCatcher[] existingCatchers = UnityEngine.Object.FindObjectsOfType<SiloCatcher>();
                for (int i = 0; i < existingCatchers.Length; i++)
                {
                    SiloCatcher cand = existingCatchers[i];
                    if (cand != null && cand.storeFX != null)
                    {
                        template = cand;
                        break;
                    }
                }
                if (template != null)
                {
                    tempCatcherGo = UnityEngine.Object.Instantiate(template.gameObject);
                    tempCatcherGo.name = "SRMP_TestDecorizerCatcher";
                    tempCatcherGo.SetActive(false);
                    tempCatcherGo.transform.SetParent(storage.transform, false);
                    catcher = tempCatcherGo.GetComponent<SiloCatcher>();
                }
                else
                {
                    tempCatcherGo = new GameObject("SRMP_TestDecorizerCatcher");
                    tempCatcherGo.SetActive(false);
                    tempCatcherGo.transform.SetParent(storage.transform, false);
                    catcher = tempCatcherGo.AddComponent<SiloCatcher>();
                }

                // Disable physical colliders on the cloned catcher so only our explicit OnTriggerEnter call runs.
                Collider[] colls = tempCatcherGo.GetComponentsInChildren<Collider>(true);
                for (int i = 0; i < colls.Length; i++)
                    colls[i].enabled = false;

                tempCatcherGo.SetActive(true);
            }

            // Re-point catcher to DECORIZER storage AFTER SetActive(true) so Awake cannot overwrite it.
            catcher.type = SiloCatcher.Type.DECORIZER;
            if (SiloCatcherDecorizerField != null) SiloCatcherDecorizerField.SetValue(catcher, storage);
            if (siloField != null) siloField.SetValue(catcher, null);
            if (glitchField != null) glitchField.SetValue(catcher, null);
            if (hasStartedField != null) hasStartedField.SetValue(catcher, true);
            if (collectedField != null && collectedField.GetValue(catcher) == null)
                collectedField.SetValue(catcher, new HashSet<GameObject>());
            if (regionField != null && regionField.GetValue(catcher) == null)
            {
                MonomiPark.SlimeRancher.Regions.Region hostReg = scene.Player.GetComponentInParent<MonomiPark.SlimeRancher.Regions.Region>();
                if (hostReg == null) hostReg = UnityEngine.Object.FindObjectOfType<MonomiPark.SlimeRancher.Regions.Region>();
                if (hostReg != null) regionField.SetValue(catcher, hostReg);
            }
            if (audioField != null && audioField.GetValue(catcher) == null)
            {
                SECTR_AudioSource fallbackAudio = catcher.GetComponent<SECTR_AudioSource>();
                if (fallbackAudio == null) fallbackAudio = catcher.gameObject.AddComponent<SECTR_AudioSource>();
                audioField.SetValue(catcher, fallbackAudio);
            }
            if (accelInField != null && accelInField.GetValue(catcher) == null)
            {
                MethodInfo createIn = AccessTools.Method(accelInField.FieldType, "CreateInput");
                object inst = createIn != null ? createIn.Invoke(null, null) : Activator.CreateInstance(accelInField.FieldType);
                accelInField.SetValue(catcher, inst);
            }
            if (accelOutField != null && accelOutField.GetValue(catcher) == null)
            {
                MethodInfo createOut = AccessTools.Method(accelOutField.FieldType, "CreateOutput");
                object inst = createOut != null ? createOut.Invoke(null, null) : Activator.CreateInstance(accelOutField.FieldType);
                accelOutField.SetValue(catcher, inst);
            }
            if (catcher.storeFX == null)
            {
                GameObject fxFallback = new GameObject("SRMP_TestStoreFX");
                fxFallback.SetActive(false);
                fxFallback.transform.SetParent(catcher.transform, false);
                catcher.storeFX = fxFallback;
            }

            bool fxOk = catcher.storeFX != null;
            bool audioOk = audioField != null && audioField.GetValue(catcher) != null;
            bool accelOk = accelInField != null && accelInField.GetValue(catcher) != null;
            bool decOk = SiloCatcherDecorizerField != null && SiloCatcherDecorizerField.GetValue(catcher) != null;
            bool colSetOk = collectedField != null && collectedField.GetValue(catcher) != null;
            Debug.Log("[DECORIZER08] CATCHER fields storeFX=" + fxOk + " audioSource=" + audioOk + " accelerationInput=" + accelOk + " storageDecorizer=" + decOk + " collectedThisFrame=" + colSetOk + " cloned=" + (tempCatcherGo != null));
            VerifyDecorizer08(fxOk && audioOk && accelOk && decOk && colSetOk, "SiloCatcher required fields all non-null before manual OnTriggerEnter");

            // Prepare a DecorizerUI instance pointing at the real storage.
            GameObject tempUiGo = new GameObject("SRMP_TestDecorizerUI");
            tempUiGo.SetActive(false);
            DecorizerUI decorUi = tempUiGo.AddComponent<DecorizerUI>();
            if (DecorizerUIStorageProp != null && DecorizerUIStorageProp.GetSetMethod(true) != null)
                DecorizerUIStorageProp.GetSetMethod(true).Invoke(decorUi, new object[] { storage });

            MethodInfo retrieveEntryMethod = AccessTools.Method(typeof(DecorizerUI), "OnButtonPressed_Retrieve_Entry", new Type[] { typeof(Identifiable.Id) });
            MethodInfo onTriggerEnterMethod = AccessTools.Method(typeof(SiloCatcher), "OnTriggerEnter", new Type[] { typeof(Collider) });
            MethodInfo tryTakeMethod = AccessTools.Method(typeof(RanchSession), "TryTakeFromCatcher");
            VerifyDecorizer08(retrieveEntryMethod != null && onTriggerEnterMethod != null && tryTakeMethod != null, "real DecorizerUI / SiloCatcher / TryTakeFromCatcher methods found");

            List<byte[]> hostToGuest = new List<byte[]>();
            List<byte[]> guestToHost = new List<byte[]>();

            RanchSession host = new RanchSession(new SteamPeerConnections(true, delegate(byte[] pkt) { hostToGuest.Add(pkt); }));
            RanchSession guest = new RanchSession(new SteamPeerConnections(false, delegate(byte[] pkt) { guestToHost.Add(pkt); }));
            host.session = 808;
            guest.session = 808;
            guest.link.Acknowledge();
            guest.link.SetSnapshot(Time.realtimeSinceStartup);
            host.lastRegion = guest.lastRegion = (int)scene.RegionRegistry.GetCurrentRegionSetId();
            host.bags[2] = GuestBag.All[2] = new GuestBag();
            host.avatars[2] = new RemoteAvatar("DecorizerGuest");
            host.avatars[2].Apply(new WorldFrame
            {
                X = storage.transform.position.x,
                Y = storage.transform.position.y,
                Z = storage.transform.position.z,
                Region = (byte)host.lastRegion
            }, Time.realtimeSinceStartup);

            Identifiable.Id testItem = Identifiable.Id.RED_ECHO;
            int prevCount = model.GetCount(testItem);

            try
            {
                // 1. Real physical deposit on HOST via SiloCatcher.OnTriggerEnter (single source of truth; NO manual model.Add fallback!).
                GameObject echoPrefab = GameContext.Instance.LookupDirector.GetPrefab(testItem);
                VerifyDecorizer08(echoPrefab != null, "RED_ECHO prefab present");
                active = host;
                GuestVacuumActive = false;
                guestSession = null;

                // Spawn away from any scene trigger so only our explicit OnTriggerEnter call runs.
                Vector3 farSpawn = scene.Player.transform.position + new Vector3(0f, 50f, 0f);
                GameObject echo1 = SRBehaviour.InstantiateActor(echoPrefab, scene.RegionRegistry.GetCurrentRegionSetId(), farSpawn, Quaternion.identity);
                GameObject echo2 = SRBehaviour.InstantiateActor(echoPrefab, scene.RegionRegistry.GetCurrentRegionSetId(), farSpawn, Quaternion.identity);
                yield return null;
                Collider col1 = echo1 != null ? echo1.GetComponent<Collider>() : null;
                Collider col2 = echo2 != null ? echo2.GetComponent<Collider>() : null;
                VerifyDecorizer08(col1 != null && col2 != null, "RED_ECHO colliders present");

                int beforeEnter = model.GetCount(testItem);
                onTriggerEnterMethod.Invoke(catcher, new object[] { col1 });
                onTriggerEnterMethod.Invoke(catcher, new object[] { col2 });
                yield return null;
                int afterEnter = model.GetCount(testItem);
                Debug.Log("[DECORIZER08] DIAG deposit OnTriggerEnter before=" + beforeEnter + " after=" + afterEnter + " prevCount=" + prevCount);
                VerifyDecorizer08(afterEnter == prevCount + 2, "host stock increased strictly by +2 via real OnTriggerEnter (count=" + afterEnter + ", prevCount=" + prevCount + ")");

                // 2. Guest trigger deposit must be BLOCKED locally (no double-deposit / local consumption).
                GameObject guestEcho = SRBehaviour.InstantiateActor(echoPrefab, scene.RegionRegistry.GetCurrentRegionSetId(), farSpawn, Quaternion.identity);
                yield return null;
                Collider guestCol = guestEcho != null ? guestEcho.GetComponent<Collider>() : null;
                VerifyDecorizer08(guestCol != null, "guest RED_ECHO collider present");
                active = guest;
                GuestVacuumActive = true;
                guestSession = guest;
                int beforeGuestTouch = model.GetCount(testItem);
                onTriggerEnterMethod.Invoke(catcher, new object[] { guestCol });
                VerifyDecorizer08(model.GetCount(testItem) == beforeGuestTouch, "guest SiloCatcher.OnTriggerEnter did not locally mutate DecorizerModel");
                Destroyer.DestroyActor(guestEcho, "Decorizer08Probe.cleanup");

                // 3. Host sends DecorizerState snapshot
                active = host;
                GuestVacuumActive = false;
                guestSession = null;
                hostToGuest.Clear();
                host.SendDecorizer(scene, true, 2);
                VerifyDecorizer08(hostToGuest.Count == 1, "host emitted DecorizerState");
                CoopFrame stateFrame;
                VerifyDecorizer08(CoopFrame.TryDecode(hostToGuest[0], false, out stateFrame) && stateFrame.Action == CoopAction.DecorizerState, "decoded DecorizerState frame");

                // 4. Guest clicks REAL DecorizerUI.OnButtonPressed_Retrieve_Entry -> vanilla only selects & closes (emits OpSelect ONLY, no OpWithdraw).
                active = guest;
                GuestVacuumActive = true;
                guestSession = guest;
                guestToHost.Clear();
                retrieveEntryMethod.Invoke(decorUi, new object[] { testItem });
                VerifyDecorizer08(guestToHost.Count == 1, "real DecorizerUI.OnButtonPressed_Retrieve_Entry emitted OpSelect only (" + guestToHost.Count + ")");

                CoopFrame selectFrame;
                VerifyDecorizer08(CoopFrame.TryDecode(guestToHost[0], true, out selectFrame) && selectFrame.Action == CoopAction.DecorizerAction, "decoded real OpSelect frame");

                // Process OpSelect on host -> selection updated, stock and guest bag unchanged.
                active = host;
                GuestVacuumActive = false;
                guestSession = null;
                int beforeSelectCount = model.GetCount(testItem);
                VerifyDecorizer08(host.ReceiveDecorizerAction(scene, 2, selectFrame), "host accepted real UI OpSelect");
                VerifyDecorizer08(model.GetSettings(storage.id).selected == testItem, "storage selection updated to RED_ECHO");
                VerifyDecorizer08(model.GetCount(testItem) == beforeSelectCount && GetGuestBagCount(host.bags[2], testItem) == 0, "OpSelect did not deduct stock or add to bag");

                // 5. Real vacuum withdrawal via TryTakeFromCatcher emits OpWithdraw!
                active = guest;
                GuestVacuumActive = true;
                guestSession = guest;
                guest.nextSiloTake = 0f;
                guestToHost.Clear();
                WeaponVacuum vac = scene.Player == null ? null : scene.Player.GetComponentInChildren<WeaponVacuum>();
                bool takeOk1 = (bool)tryTakeMethod.Invoke(guest, new object[] { scene, catcher, vac, Time.realtimeSinceStartup });
                VerifyDecorizer08(takeOk1 && guestToHost.Count == 1, "real TryTakeFromCatcher emitted OpWithdraw");
                CoopFrame withdrawFrame;
                VerifyDecorizer08(CoopFrame.TryDecode(guestToHost[0], true, out withdrawFrame) && withdrawFrame.Action == CoopAction.DecorizerAction, "decoded real TryTakeFromCatcher OpWithdraw frame");

                // Process real captured OpWithdraw on host -> stock -1, guest bag +1.
                active = host;
                GuestVacuumActive = false;
                guestSession = null;
                int beforeWithdraw = model.GetCount(testItem);
                VerifyDecorizer08(host.ReceiveDecorizerAction(scene, 2, withdrawFrame), "host accepted real TryTakeFromCatcher OpWithdraw");
                int afterWithdraw = model.GetCount(testItem);
                int guestBagCount = GetGuestBagCount(host.bags[2], testItem);
                Debug.Log("[DECORIZER08] DIAG withdraw prevCount=" + prevCount + " before=" + beforeWithdraw + " after=" + afterWithdraw + " guestBag=" + guestBagCount);
                VerifyDecorizer08(afterWithdraw == beforeWithdraw - 1, "host count decremented by 1 from real TryTakeFromCatcher withdraw (before=" + beforeWithdraw + " after=" + afterWithdraw + ")");
                VerifyDecorizer08(guestBagCount == 1, "guest bag received 1 RED_ECHO");

                // 6. Replay the EXACT captured OpWithdraw frame -> rejected.
                VerifyDecorizer08(!host.ReceiveDecorizerAction(scene, 2, withdrawFrame), "replayed real OpWithdraw rejected");
                VerifyDecorizer08(model.GetCount(testItem) == afterWithdraw, "replay did not deduct stock");
                VerifyDecorizer08(GetGuestBagCount(host.bags[2], testItem) == 1, "replay did not duplicate bag item");

                // 7. Full bag rejection through a second real TryTakeFromCatcher wire packet.
                active = guest;
                GuestVacuumActive = true;
                guestSession = guest;
                guest.nextSiloTake = 0f;
                guestToHost.Clear();
                bool takeOk2 = (bool)tryTakeMethod.Invoke(guest, new object[] { scene, catcher, vac, Time.realtimeSinceStartup });
                VerifyDecorizer08(takeOk2 && guestToHost.Count == 1, "real TryTakeFromCatcher emitted second OpWithdraw");
                CoopFrame takeFrame;
                VerifyDecorizer08(CoopFrame.TryDecode(guestToHost[0], true, out takeFrame), "decoded second TryTakeFromCatcher OpWithdraw");

                active = host;
                GuestVacuumActive = false;
                guestSession = null;
                var counts = GetGuestBagCounts(host.bags[2]);
                counts[testItem] = (byte)GetGuestBagCapacity(scene);
                VerifyDecorizer08(!host.ReceiveDecorizerAction(scene, 2, takeFrame), "full guest bag rejected without deducting stock");
                VerifyDecorizer08(model.GetCount(testItem) == afterWithdraw, "stock preserved after full bag rejection");

                // 8. Stale DecorizerState rollback rejected on guest
                guest.ReceiveDecorizerState(scene, stateFrame);
                uint seqBefore = guest.lastDecorizerStateSeq;
                guest.ReceiveDecorizerState(scene, stateFrame);
                VerifyDecorizer08(guest.lastDecorizerStateSeq == seqBefore, "stale/duplicate DecorizerState ignored");

                yield return null;
            }
            finally
            {
                active = null;
                guestSession = null;
                GuestVacuumActive = false;
                while (model.GetCount(testItem) > prevCount) model.Remove(testItem);
                while (model.GetCount(testItem) < prevCount) model.Add(testItem);
                if (tempUiGo != null) UnityEngine.Object.Destroy(tempUiGo);
                if (tempCatcherGo != null) UnityEngine.Object.Destroy(tempCatcherGo);
                if (createdTempStorage && tempGo != null) UnityEngine.Object.Destroy(tempGo);
            }
        }
    }
}
