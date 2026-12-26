// Included only in builds produced by Build.ps1 -PairTest.
// Two isolated Unity instances exchange the mod's packets over loopback UDP.
using System;
using System.Net;
using System.Net.Sockets;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    public sealed partial class LobbyPanel
    {
        private UdpClient pair;
        private bool source;
        private float nextPair;
        private long testId;
        private readonly EntityMirrors probeMirrors=new EntityMirrors();
        private readonly GuestBag probeBag=new GuestBag();
        private int receivedSnapshots;
        private bool sentCapture;
        private bool checkLifetime;
        private GameObject lifetimeSlime, lifetimeFruit;
        private long slimeId, fruitId;
        private float trackingSince, firstSize;
        private bool sizeChanged;
        private int lifetimePackets, omitted;
        private float pairCompleteAt;

        private readonly RanchWorldSync probeWorld = new RanchWorldSync();

        private bool spawnProbeStarted;
        private System.Collections.IEnumerator ProbeGuestSpawns(SceneContext scene)
        {
            var probe = CheckGuestSpawns(scene);
            while (true)
            {
                try { if (!probe.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return probe.Current;
            }
            EndSmoke(true, "remote spawn, shared cooldown and nearest-player despawn weight");
        }

        private System.Collections.IEnumerator CheckGuestSpawns(SceneContext scene)
        {
            var original = scene.Player;
            var origin = original.transform.position;
            var zone = scene.RegionRegistry.GetCurrentRegionSetId();
            var loader = new GuestRegions();
            var guest = new RemoteAvatar("Spawn test");
            var modelField = HarmonyLib.AccessTools.Field(typeof(SpawnerTrigger), "model");
            var weight = HarmonyLib.AccessTools.Method(typeof(CellDirector), "GetDespawnWeight");
            try
            {
                SpawnerTrigger trigger = null;
                var all = Resources.FindObjectsOfTypeAll<SpawnerTrigger>();
                Debug.Log("[SPAWN] native triggers " + all.Length);
                Array.Sort(all, (a,b) => (a.transform.position-origin).sqrMagnitude.CompareTo((b.transform.position-origin).sqrMagnitude));
                foreach (var item in all)
                {
                    if (!item.gameObject.scene.IsValid() || !(item.spawner is DirectedSlimeSpawner) ||
                        (item.transform.position-origin).sqrMagnitude < 14400 || item.GetComponent<Collider>() == null) continue;
                    var parents = item.GetComponentsInParent<MonomiPark.SlimeRancher.Regions.Region>(true);
                    if (parents.Length > 0 && parents[0].setId != zone) continue;
                    loader.Begin(scene);
                    loader.Include(scene, item.transform.position);
                    loader.Commit();
                    yield return null;
                    if (!item.isActiveAndEnabled || !item.GetComponent<Collider>().enabled ||
                        modelField.GetValue(item) == null || !item.spawner.CanSpawnSomething()) continue;
                    trigger = item;
                    break;
                }
                if (trigger == null) throw new Exception("No distant slime trigger for current region");
                Physics.SyncTransforms();
                var shape = trigger.GetComponent<Collider>();
                var point = shape.bounds.center - guest.Hitbox.center;
                var model = (MonomiPark.SlimeRancher.DataModel.SpawnerTriggerModel)modelField.GetValue(trigger);
                Debug.Log("[SPAWN] " + trigger.name + " distance " + (point-origin).magnitude +
                    " layer " + shape.gameObject.layer + " ignored " + Physics.GetIgnoreLayerCollision(0,shape.gameObject.layer));
                trigger.chanceOfTrigger = 1;
                trigger.minSpawn = trigger.maxSpawn = 1;
                trigger.avgGameHoursBetweenTrigger = 1;
                model.nextTriggerTime = 0;
                var pose = new WorldFrame { X = point.x, Y = point.y, Z = point.z, Region = (byte)zone };
                guest.Apply(pose, Time.realtimeSinceStartup - 3);
                Physics.SyncTransforms();
                trigger.OnTriggerEnter(guest.Hitbox);
                guest.Spawns.Sample(scene);
                if (model.nextTriggerTime != 0) throw new Exception("Unregistered or stale guest used cooldown");
                var cell = UnityEngine.Object.FindObjectOfType<CellDirector>();
                var target = new GameObject("despawn sample");
                target.transform.position = point + Vector3.right * 2;
                Func<float> read = () => (float)weight.Invoke(cell, new object[] { target });
                float baseline = read();
                var before = new System.Collections.Generic.HashSet<long>();
                foreach (var entry in scene.GameModel.AllActors()) before.Add(entry.Key);
                guest.Apply(pose, Time.realtimeSinceStartup);
                guest.Spawns.Sample(scene);
                float near = read();
                if (baseline < 10000 || Mathf.Abs(near - 4f) > .01f) throw new Exception("Weights " + baseline + " / " + near);
                Debug.Log("[SPAWN] original weight " + baseline + " guest weight " + near);
                if (model.nextTriggerTime == 0) throw new Exception("No spawn trigger for guest, shape " + shape.GetType() +
                    " isTrigger " + shape.isTrigger + ", controller " + original.GetComponent<CharacterController>() +
                    " identity " + Identifiable.GetId(original));
                double deadline = model.nextTriggerTime;
                trigger.OnTriggerEnter(original.GetComponent<CharacterController>());
                trigger.OnTriggerEnter(guest.Hitbox);
                if (model.nextTriggerTime != deadline || scene.Player != original) throw new Exception("Cooldown or player changed");
                long spawned = 0;
                foreach (var entry in scene.GameModel.AllActors())
                    if (!before.Contains(entry.Key) && Identifiable.IsSlime(entry.Value.ident) &&
                        (entry.Value.GetPos() - trigger.spawner.transform.position).sqrMagnitude < 2500)
                    {
                        Debug.Log("[SPAWN] created " + entry.Value.ident + " actor " + entry.Key);
                        spawned = entry.Key;
                    }
                if (spawned == 0) throw new Exception("No new slime at spawner");
                bool received = false;
                probeMirrors.BuildSnapshot(scene, 42, 2, point, packet => {
                    EntityFrame frame;
                    if (!EntityFrame.TryDecode(packet, out frame)) throw new Exception("Invalid guest snapshot");
                    foreach (var record in frame.Records) if (record.Id == spawned) received = true;
                });
                if (!received) throw new Exception("Spawn missing from guest snapshot");
                model.nextTriggerTime = 0;
                Debug.Log("[SPAWN] actor delivered in snapshot; host and guest shared cooldown");
                // Keep food out of biting range; eating is a legitimate removal.
                var food = SRBehaviour.InstantiateActor(GameContext.Instance.LookupDirector.GetPrefab(Identifiable.Id.CARROT_VEGGIE),
                    zone, scene.GameModel.GetActorModel(spawned).GetPos() + Vector3.up * 6, Quaternion.identity);
                food.GetComponent<Rigidbody>().isKinematic = true;
                long carrot = Identifiable.GetActorId(food);
                var viewer = new EntityMirrors { TestHostScene = true };
                for (int sample = 0; sample < 18; sample++)
                {
                    guest.Apply(pose, Time.realtimeSinceStartup);
                    food.transform.localScale = Vector3.one * (.35f + sample * .04f);
                    probeMirrors.BuildSnapshot(scene, 42, 3, point, packet => {
                        EntityFrame frame;
                        if (!EntityFrame.TryDecode(packet, out frame)) throw new Exception("Invalid continuity packet");
                        viewer.Receive(frame, scene);
                    });
                    viewer.Tick(scene);
                    var actor = scene.GameModel.GetActorModel(spawned);
                    if (sample % 4 == 0 || !viewer.HasActor(spawned) || !viewer.HasActor(carrot))
                        Debug.Log("[STAY] " + sample + " host " + (actor == null ? "missing" : actor.GetPos().ToString()) +
                            " carrot " + (food == null ? "missing" : food.transform.position.ToString()) +
                            " guest " + viewer.HasActor(spawned) + "/" + viewer.HasActor(carrot));
                    if (!viewer.HasActor(spawned) || !viewer.HasActor(carrot)) throw new Exception("Remote actors lost");
                    if (Mathf.Abs(viewer.ProbeScale(carrot) - food.transform.lossyScale.x) > .008f)
                        throw new Exception("Crop scale did not propagate at " + sample + ": " + viewer.ProbeScale(carrot));
                    yield return new WaitForSecondsRealtime(.25f);
                }
                Debug.Log("[STAY] 18 crop scale changes matched; both actors stayed present");
                viewer.Clear();
                GuestSpawns.ClearGuests();
                guest.Spawns.Sample(scene);
                if (model.nextTriggerTime != 0) throw new Exception("Repeated spawn while stationary");
                var away = pose;
                away.X += shape.bounds.extents.x + 12f;
                guest.Apply(away, Time.realtimeSinceStartup);
                GuestSpawns.ClearGuests();
                guest.Spawns.Sample(scene);
                guest.Apply(pose, Time.realtimeSinceStartup);
                GuestSpawns.ClearGuests();
                guest.Spawns.Sample(scene);
                if (model.nextTriggerTime == 0) throw new Exception("Re-entering did not trigger a new roll");
                model.nextTriggerTime = 0;
                guest.Spawns.Leave();
                var elsewhere = pose;
                elsewhere.Region = (byte)(pose.Region == 0 ? 1 : 0);
                guest.Apply(elsewhere, Time.realtimeSinceStartup);
                GuestSpawns.ClearGuests();
                // The native player has finished falling into the ranch during the continuity probe.
                baseline = read();
                guest.Spawns.Sample(scene);
                if (model.nextTriggerTime != 0 || read() != baseline) throw new Exception("Wrong-region guest affected wildlife");
                Debug.Log("[SPAWN] stationary, re-entry and different region checks passed");
                GuestSpawns.ClearGuests();
                if (read() != baseline) throw new Exception("Guest still affected cleanup after leaving");
                Destroy(target);
                var client = new EntityMirrors();
                try
                {
                    var localPos = original.transform.position + Vector3.up * 4;
                    var slime = new EntityState { Id = spawned, Species = (short)Identifiable.Id.PINK_SLIME, X = localPos.x, Y = localPos.y, Z = localPos.z };
                    var item = new EntityState { Id = carrot, Species = (short)Identifiable.Id.CARROT_VEGGIE, X = localPos.x+2, Y = localPos.y, Z = localPos.z };
                    var both = new[] { slime, item };
                    var first = new EntityFrame { Session=64, Sequence=1, Parts=1, Records=both };
                    if (!client.Receive(first,scene) || food.activeSelf || !client.HasActor(carrot))
                        throw new Exception("Native and replicated items not separated");
                    trigger.OnTriggerEnter(original.GetComponent<CharacterController>());
                    if (model.nextTriggerTime != 0) throw new Exception("Guest rerolled a native trigger");
                    var duplicate = SRBehaviour.InstantiateActor(GameContext.Instance.LookupDirector.GetPrefab(Identifiable.Id.PINK_SLIME),
                        zone, localPos, Quaternion.identity);
                    var extra = SRBehaviour.InstantiateActor(GameContext.Instance.LookupDirector.GetPrefab(Identifiable.Id.CARROT_VEGGIE),
                        zone, localPos + Vector3.right * 3, Quaternion.identity);
                    yield return null;
                    if (duplicate == null || extra == null || duplicate.activeSelf || extra.activeSelf)
                        throw new Exception("Late local spawns leaked into the guest world");
                    Debug.Log("[STAY] duplicate slime and item suppressed before draw; native trigger stayed idle");
                    var unknown = slime;
                    unknown.Id = 987654321;
                    client.Receive(new EntityFrame { Session=64, Sequence=2, Parts=2, Records=new[] { slime, unknown } },scene);
                    client.Receive(new EntityFrame { Session=64, Sequence=3, Parts=1, Delta=true, Records=new[] { item } },scene);
                    if (!client.HasActor(spawned) || !client.HasActor(carrot) || client.HasActor(unknown.Id))
                        throw new Exception("Partial frame changed membership");
                    HarmonyLib.AccessTools.Field(typeof(EntityMirrors),"lastSnapshot").SetValue(client,Time.realtimeSinceStartup-5f);
                    client.Tick(scene);
                    if (client.HasSnapshot || !client.HasActor(carrot) || food.activeSelf || !client.IsGuestWorld)
                        throw new Exception("Transport stall switched back to the local simulation");
                    client.Receive(new EntityFrame { Session=64, Sequence=4, Parts=1, Reliable=true, Records=both },scene);
                    if (!client.HasSnapshot || !client.HasActor(spawned) || !client.HasActor(carrot)) throw new Exception("Repair failed");
                    client.Collect(carrot,scene);
                    client.Receive(new EntityFrame { Session=64, Sequence=5, Parts=1, Records=both },scene);
                    if (client.HasActor(carrot) || !client.HasActor(spawned)) throw new Exception("Collected item resurrected");
                    client.Receive(new EntityFrame { Session=64, Sequence=6, Parts=2, Part=1, Records=new[] { unknown } },scene);
                    if (client.HasActor(unknown.Id)) throw new Exception("Premature actor from partial snapshot");
                    client.Receive(new EntityFrame { Session=64, Sequence=6, Parts=2, Part=0, Records=new EntityState[0] },scene);
                    if (client.HasActor(spawned) || !client.HasActor(unknown.Id)) throw new Exception("Reordered membership failed");
                    client.Clear();
                    if (!food.activeSelf || !duplicate.activeSelf || !extra.activeSelf || client.IsGuestWorld)
                        throw new Exception("Local simulation not restored");
                    Debug.Log("[STAY] partial packets, stall, repair, pickup, deletion and teardown passed");
                }
                finally { client.Clear(); }
            }
            finally { guest.Remove(); GuestSpawns.ClearGuests(); loader.Clear(); }
        }

        // Run in one isolated world. Use a second native appearance for the guest
        // because the normal headless renderer substitutes a placeholder.
        private void ProbeSlimeFaces(SceneContext scene)
        {
            var prefab = GameContext.Instance.LookupDirector.GetPrefab(Identifiable.Id.PINK_SLIME);
            var zone = scene.RegionRegistry.GetCurrentRegionSetId();
            var point = scene.Player.transform.position + Vector3.up * 3;
            var host = SRBehaviour.InstantiateActor(prefab, zone, point, Quaternion.identity);
            var guest = SRBehaviour.InstantiateActor(prefab, zone, point + Vector3.right * 2, Quaternion.identity);
            var from = host.GetComponentInChildren<SlimeAppearanceApplicator>();
            var to = guest.GetComponentInChildren<SlimeAppearanceApplicator>();
            long id = Identifiable.GetActorId(host);
            var rig = new SlimeReplicaRig(guest.transform, to);
            var previous = SlimeFace.SlimeExpression.Happy;
            to.SetExpression(previous);
            foreach (var expression in new[] { SlimeFace.SlimeExpression.Hungry, SlimeFace.SlimeExpression.Starving,
                SlimeFace.SlimeExpression.Happy, SlimeFace.SlimeExpression.ChompOpen, SlimeFace.SlimeExpression.Happy })
            {
                from.SetExpression(expression);
                int received = -1;
                probeMirrors.BuildSnapshot(scene, 41, 2, point, packet => {
                    EntityFrame frame;
                    if (!EntityFrame.TryDecode(packet, out frame)) throw new Exception("Invalid face packet");
                    foreach (var record in frame.Records) if (record.Id == id) received = record.Expression;
                });
                if (received != (int)expression || SlimeExpressions.Read(to) != previous)
                    throw new Exception("Expected " + expression + " for host only, received " + received);
                if (!rig.SetExpression((byte)received) || rig.SetExpression((byte)received))
                    throw new Exception("Replica did not apply " + expression + " exactly once");
                var expected = to.Appearance.Face.GetExpressionFace(expression);
                bool eyes = false, mouth = false;
                foreach (var renderer in guest.GetComponentsInChildren<Renderer>(true))
                    foreach (var material in renderer.sharedMaterials)
                    {
                        eyes |= material != null && material == expected.Eyes;
                        mouth |= material != null && material == expected.Mouth;
                    }
                if (!eyes || !mouth) throw new Exception("Wrong replica face materials for " + expression);
                previous = expression;
                Debug.Log("[FACE] verified " + expression + " code " + received);
            }
        }

        // Advance only the isolated test profile. The game's own trackers must
        // schedule each message after progress and prior reading prerequisites.
        private static void AdvanceStory(SceneContext scene)
        {
            var director = scene.ProgressDirector;
            var trackers = (System.Collections.IDictionary)HarmonyLib.AccessTools.Field(
                typeof(ProgressDirector), "delayedProgressTrackerDict").GetValue(director);
            var model = scene.GameModel.GetProgressModel();
            var world = scene.GameModel.GetWorldModel();
            double originalTime = world.worldTime;
            try
            {
                for (int i = 1; i <= 12; i++)
                {
                    string key = i == 12 ? "hobson_1" : "casey_" + i;
                    var id = (ProgressDirector.ProgressTrackerId)Enum.Parse(typeof(ProgressDirector.ProgressTrackerId), key, true);
                    object tracker = trackers[id];
                    var type = tracker.GetType();
                    var required = (ProgressDirector.ProgressType[])HarmonyLib.AccessTools.Field(type, "progressTypes").GetValue(tracker);
                    var counts = (int[])HarmonyLib.AccessTools.Field(type, "progressCounts").GetValue(tracker);
                    for (int j = 0; j < required.Length; j++)
                        if (director.GetProgress(required[j]) < counts[j]) director.SetProgress(required[j], counts[j]);
                    HarmonyLib.AccessTools.Method(type, "CheckReady").Invoke(tracker, null);
                    double due = model.GetDelayedProgressTime(id);
                    if (double.IsInfinity(due)) throw new Exception("Story locked at " + key);
                    world.worldTime = Math.Max(world.worldTime, due + 1);
                    HarmonyLib.AccessTools.Method(type, "Update").Invoke(tracker, null);
                    var mail = scene.GameModel.GetMailModel().allMail.Find(m => m.key == key);
                    if (mail == null) throw new Exception("Missing letter " + key);
                    scene.MailDirector.MarkRead(mail);
                    Debug.Log("[PAIR] native mail " + key + " after " + required[0]);
                }
            }
            finally { world.worldTime = originalTime; }
        }

        private void VerifyStory(SceneContext scene)
        {
            var mail = scene.GameModel.GetMailModel().allMail;
            int count = mail.FindAll(m => WorldSyncFrame.IsStoryMail(m.key)).Count;
            var final = mail.Find(m => m.key == "casey_11");
            if (count != 12 || final == null || final.read)
                throw new Exception("Story mail mismatch: " + count);
            var prefabs = Resources.FindObjectsOfTypeAll<MailUI>();
            if (prefabs.Length == 0) throw new Exception("Ranch mailbox UI missing");
            var ui = UnityEngine.Object.Instantiate(prefabs[0]);
            ui.gameObject.SetActive(true);
            HarmonyLib.AccessTools.Method(typeof(MailUI), "Select").Invoke(ui, new object[] { final });
            if (!final.read || !(bool)HarmonyLib.AccessTools.Field(typeof(ProgressDirector), "readyForCredits").GetValue(scene.ProgressDirector))
                throw new Exception("Final letter did not queue credits");
            scene.ProgressDirector.NoteReturnedToRanch();
            var credits = UnityEngine.Object.FindObjectOfType<CreditsUI>();
            if (credits == null) throw new Exception("Missing story credits");
            credits.gameObject.SetActive(false);
            ui.gameObject.SetActive(false);
            Debug.Log("[PAIR] 12 unique story letters, final read, credits UI created");
        }

        private bool harvestPair;
        private Vector3 cropEye;
        private RemoteAvatar cropGuest;
        private bool eyeReady;
        private int cropRequests;
        private readonly long[] cropTargets = new long[EntityMirrors.PullLimit];
        private readonly System.Collections.Generic.Dictionary<long,WorldFrame> receipts =
            new System.Collections.Generic.Dictionary<long,WorldFrame>();

        private System.Collections.IEnumerator PlaceProduce(SceneContext scene)
        {
            cropEye = scene.Player.transform.position + Vector3.up*10f;
            foreach (var id in new[]{Identifiable.Id.CARROT_VEGGIE,Identifiable.Id.POGO_FRUIT})
            {
                var point=cropEye + Vector3.up*(id==Identifiable.Id.CARROT_VEGGIE ? -4.5f : 4.5f);
                var stem=new GameObject("Pair stem");
                stem.transform.position=point;
                stem.AddComponent<Rigidbody>().isKinematic=true;
                var joint=stem.AddComponent<FixedJoint>();
                var food=SRBehaviour.InstantiateActor(GameContext.Instance.LookupDirector.GetPrefab(id),
                    scene.RegionRegistry.GetCurrentRegionSetId(),point,Quaternion.identity);
                yield return null;
                var crop=food.GetComponent<ResourceCycle>();
                crop.Attach(joint,null,null);
                crop.ImmediatelyRipen(1f);
            }
            cropGuest=new RemoteAvatar("Probe");
            cropGuest.Apply(new WorldFrame {X=cropEye.x,Y=cropEye.y-1.55f,Z=cropEye.z,
                Flags=PoseFlags.Vacuuming,Region=(byte)scene.RegionRegistry.GetCurrentRegionSetId()},Time.realtimeSinceStartup);
            eyeReady=true;
        }

        private bool ProbeCrops(SceneContext scene)
        {
            float now=Time.realtimeSinceStartup;
            var ammo=scene.PlayerState.Ammo;
            if (source)
            {
                probeMirrors.ExpireHarvests(now);
                probeMirrors.UpdateVacuumPulls(now);
            }
            else probeMirrors.Tick(scene);
            if(eyeReady && now>=nextPair)
            {
                nextPair=now+.074f;
                if(source)
                {
                    probeWorld.SendStoryMail(scene, 41, true, true, PairSend);
                    PairSend(WorldFrame.Encode(new WorldFrame {Session=41,Kind=WorldMessage.Pose,
                        X=cropEye.x,Y=cropEye.y,Z=cropEye.z}));
                    probeMirrors.BuildSnapshot(scene,41,2,cropEye,PairSend,true);
                    foreach(var receipt in receipts.Values)PairSend(WorldFrame.Encode(receipt));
                }
                else
                {
                    var aim=new Ray(cropEye,ammo.GetCount(Identifiable.Id.CARROT_VEGGIE)==0 ? Vector3.down : Vector3.up);
                    int n=probeMirrors.FindPullTargets(ammo,aim,cropTargets);
                    for(int i=0;i<n;i++)
                    {
                        probeMirrors.MarkPull(cropTargets[i],now);
                        if(++cropRequests%4!=0)
                            PairSend(WorldFrame.Encode(new WorldFrame{Session=41,Kind=WorldMessage.Pull,Actor=cropTargets[i]}));
                    }
                }
            }
            for(int i=0;i<256 && pair.Available>0;i++)
            {
                IPEndPoint remote=null;
                byte[] packet;
                try {packet=pair.Receive(ref remote);}
                catch(SocketException e){if(e.SocketErrorCode==SocketError.ConnectionReset)continue;throw;}
                WorldSyncFrame story;
                if (!source && WorldSyncFrame.TryDecode(packet, false, out story) && story.Session == 41)
                {
                    probeWorld.ReceiveHostState(scene, story);
                    continue;
                }
                EntityFrame snap;
                if(!source && EntityFrame.TryDecode(packet,out snap) && snap.Session==41)
                {
                    probeMirrors.Receive(snap,scene);
                    continue;
                }
                WorldFrame f;
                if(!WorldFrame.TryDecode(packet,out f) || f.Session!=41)continue;
                if(!source && f.Kind==WorldMessage.Pose)
                {
                    cropEye=new Vector3(f.X,f.Y,f.Z);
                    eyeReady=true;
                }
                if(source && eyeReady && f.Kind==WorldMessage.Pull && !receipts.ContainsKey(f.Actor))
                {
                    probeBag.Changed=Identifiable.Id.NONE;
                    bool moved=probeMirrors.Pull(scene,f.Actor,cropGuest.Position,probeBag,cropGuest);
                    if (moved && probeBag.Changed!=Identifiable.Id.NONE)
                    {
                        var state=probeBag.State(41,probeBag.Changed);
                        state.Actor=f.Actor;
                        receipts.Add(f.Actor,state);
                        Debug.Log("[PAIR] collected "+probeBag.Changed);
                    }
                }
                if(!source && f.Kind==WorldMessage.Inventory && !receipts.ContainsKey(f.Actor))
                {
                    if(!GuestBag.Apply(ammo,f))throw new Exception("Crop inventory mismatch");
                    receipts.Add(f.Actor,f);
                    probeMirrors.Collect(f.Actor,scene);
                    if(ammo.GetCount(Identifiable.Id.CARROT_VEGGIE)==1 && ammo.GetCount(Identifiable.Id.POGO_FRUIT)==1)
                    {
                        VerifyStory(scene);
                        for(int j=0;j<3;j++)PairSend(WorldFrame.Encode(new WorldFrame{Session=41,Kind=WorldMessage.Baseline}));
                        pair.Close();
                        EndSmoke(true,"[PAIR] carrot from above, pogo from below, requests="+cropRequests+" omitted="+cropRequests/4);
                        return true;
                    }
                }
                if(source && f.Kind==WorldMessage.Baseline && receipts.Count==2)
                {
                    pair.Close();
                    EndSmoke(true,"[PAIR] both crops acknowledged");
                    return true;
                }
            }
            return true;
        }

        private bool PairProbe(SceneContext scene)
        {
            if (pairCompleteAt > 0)
            {
                // SRML uses one log path for both local processes. Stagger
                // shutdown so the two final reports can be written separately.
                if (Time.realtimeSinceStartup >= pairCompleteAt)
                    EndSmoke(true,boardProbe != null ? "[PAIR] board completion acknowledged" : "[PAIR] guest confirmed inventory");
                return true;
            }
            if(pair==null)
            {
                string[] args=Environment.GetCommandLineArgs();
                int ix=Array.IndexOf(args,"-srmp-pair");
                if(!localPreview || ix<0)return false;
                source=args[ix+1]=="host";
                var market=RanchSession.Balance(scene,scene.PlayerState.GetCurrency(),41);
                WorldFrame copy;
                if(!WorldFrame.TryDecode(WorldFrame.Encode(market),out copy) || copy.Plorts==null || copy.Plorts.Length<2)
                    throw new Exception("Missing plort prices");
                copy.Prices[0]=23;
                copy.Prices[1]=57;
                RanchSession.ApplyBalance(scene,copy);
                if(scene.EconomyDirector.GetCurrValue((Identifiable.Id)copy.Plorts[0])!=23 ||
                   scene.EconomyDirector.GetCurrValue((Identifiable.Id)copy.Plorts[1])!=57)
                    throw new Exception("Market price mismatch");
                RanchSession.ApplyBalance(scene,market);
                Debug.Log("[PAIR] market round trip "+copy.Plorts.Length);
                int port=int.Parse(args[ix+2]);
                pair=new UdpClient(new IPEndPoint(IPAddress.Loopback,source?port:port+1));
                pair.Connect(IPAddress.Loopback,source?port+1:port);
                // Windows reports ICMP resets until the other game has finished loading.
                harvestPair=Array.IndexOf(args,"-srmp-harvest-pair")>=0;
                checkLifetime=Array.IndexOf(args,"-srmp-lifetime-pair")>=0;
                if (Array.IndexOf(args,"-srmp-coop-pair")>=0)
                    boardProbe=RanchSession.NewBoardProbe(scene,source,PairSend);
                if (harvestPair && source)
                {
                    AdvanceStory(scene);
                    StartCoroutine(PlaceProduce(scene));
                }
                if(source && !harvestPair)
                {
                    testId=Identifiable.GetActorId(smokeHen);
                    smokeHen.transform.position=scene.Player.transform.position+Vector3.up*3;
                    smokeHen.GetComponent<Rigidbody>().velocity=Vector3.zero;
                    if (checkLifetime)
                    {
                        var zone=scene.RegionRegistry.GetCurrentRegionSetId();
                        var lookup=GameContext.Instance.LookupDirector;
                        var above=scene.Player.transform.position+Vector3.up*6;
                        lifetimeSlime=SRBehaviour.InstantiateActor(lookup.GetPrefab(Identifiable.Id.PINK_SLIME),zone,above+Vector3.left*4,Quaternion.identity);
                        lifetimeFruit=SRBehaviour.InstantiateActor(lookup.GetPrefab(Identifiable.Id.POGO_FRUIT),zone,above+Vector3.right*4,Quaternion.identity);
                        slimeId=Identifiable.GetActorId(lifetimeSlime);
                        fruitId=Identifiable.GetActorId(lifetimeFruit);
                    }
                }
                if (checkLifetime && !source) probeMirrors.BeginGuestWorld(scene);
                Debug.Log("[PAIR] "+args[ix+1]+" ready");
            }
            if(boardProbe!=null)return ProbeExchange(scene);
            if(harvestPair)return ProbeCrops(scene);
            if (checkLifetime && !source && slimeId!=0)
            {
                bool present=probeMirrors.HasActor(slimeId) && probeMirrors.HasActor(fruitId);
                if (present && trackingSince==0)
                {
                    trackingSince=Time.realtimeSinceStartup;
                    firstSize=probeMirrors.ProbeScale(fruitId);
                }
                if (trackingSince!=0)
                {
                    if (!present || (smokeHen!=null && smokeHen.activeSelf))
                        throw new Exception("Guest lost a host actor or revealed a native duplicate");
                    if (Mathf.Abs(firstSize-probeMirrors.ProbeScale(fruitId))>.1f)sizeChanged=true;
                }
            }
            if(Time.realtimeSinceStartup>=nextPair)
            {
                nextPair=Time.realtimeSinceStartup+.15f;
                if(source)
                {
                    if(sentCapture)
                    {
                        var state=probeBag.State(41,Identifiable.Id.HEN);
                        state.Actor=testId;
                        PairSend(WorldFrame.Encode(state));
                    }
                    else
                    {
                        if (checkLifetime)
                        {
                            // Test IDs travel only on the local probe socket.
                            var ids=new byte[17];
                            ids[0]=241;
                            BitConverter.GetBytes(slimeId).CopyTo(ids,1);
                            BitConverter.GetBytes(fruitId).CopyTo(ids,9);
                            PairSend(ids);
                            var above=smokeHen.transform.position+Vector3.up*6;
                            lifetimeSlime.transform.position=above+Vector3.left*4;
                            lifetimeFruit.transform.position=above+Vector3.right*4;
                            lifetimeFruit.transform.localScale=Vector3.one*(.65f+.30f*Mathf.Sin(Time.realtimeSinceStartup*3f));
                            probeMirrors.BuildSnapshot(scene,41,2,smokeHen.transform.position,packet=>{
                                if (++lifetimePackets%5==0) { omitted++; return; }
                                PairSend(packet);
                            });
                        }
                        else probeMirrors.BuildSnapshot(scene,41,2,smokeHen.transform.position,PairSend,true);
                        PairSend(WorldFrame.Encode(new WorldFrame{Session=41,Kind=WorldMessage.Pull,Actor=testId}));
                    }
                }
                else if(receivedSnapshots>=2 && testId>1 && probeMirrors.HasActor(testId) &&
                    (!checkLifetime || (trackingSince>0 && sizeChanged && Time.realtimeSinceStartup-trackingSince>=10f)))
                    PairSend(WorldFrame.Encode(new WorldFrame{Session=41,Kind=WorldMessage.Pull,Actor=testId}));
            }
            if(!source)probeMirrors.Tick(scene);
            for(int i=0;i<64 && pair.Available>0;i++)
            {
                IPEndPoint remote=null;
                byte[] packet;
                try {packet=pair.Receive(ref remote);}
                catch(SocketException e){if(e.SocketErrorCode==SocketError.ConnectionReset)continue;throw;}
                if (checkLifetime && !source && packet.Length==17 && packet[0]==241)
                {
                    slimeId=BitConverter.ToInt64(packet,1);
                    fruitId=BitConverter.ToInt64(packet,9);
                    continue;
                }
                WorldSyncFrame story;
                if (!source && WorldSyncFrame.TryDecode(packet, false, out story) && story.Session == 41)
                {
                    probeWorld.ReceiveHostState(scene, story);
                    continue;
                }
                EntityFrame snap;
                if(!source && EntityFrame.TryDecode(packet,out snap) && snap.Session==41)
                {
                    if(probeMirrors.Receive(snap,scene))receivedSnapshots++;
                    continue;
                }
                WorldFrame f;
                if(!WorldFrame.TryDecode(packet,out f) || f.Session!=41)continue;
                if(source && f.Kind==WorldMessage.Pull && f.Actor==testId && !sentCapture)
                {
                    var eye=smokeHen.transform.position-Vector3.up*.1f;
                    if(!probeMirrors.Pull(scene,testId,eye,probeBag))continue;
                    if(probeMirrors.Pull(scene,testId,eye,new GuestBag()))throw new Exception("duplicate actor");
                    sentCapture=true;
                    if(checkLifetime) Debug.Log("[PAIR] omitted " + omitted + " of " + lifetimePackets + " entity packets");
                    Debug.Log("[PAIR] host accepted one pickup, rejected duplicate");
                }
                else if(source && sentCapture && f.Kind==WorldMessage.Baseline)
                {
                    pair.Close();
                    pairCompleteAt=Time.realtimeSinceStartup+.75f;
                    return true;
                }
                else if(!source && f.Kind==WorldMessage.Pull) testId=f.Actor;
                else if(!source && f.Kind==WorldMessage.Inventory && f.Actor==testId)
                {
                    var ammo=scene.PlayerState.Ammo;
                    if(!GuestBag.Apply(ammo,f) || !GuestBag.Apply(ammo,f) || ammo.GetCount(Identifiable.Id.HEN)!=1)
                        throw new Exception("guest inventory mismatch");
                    probeMirrors.Collect(testId,scene);
                    if(checkLifetime) Debug.Log("[PAIR] slime and fruit held for " + (Time.realtimeSinceStartup-trackingSince) +
                        " seconds; fruit scale changed=" + sizeChanged);
                    probeMirrors.Clear();
                    for(int n=0;n<3;n++)PairSend(WorldFrame.Encode(new WorldFrame{Session=41,Kind=WorldMessage.Baseline}));
                    pair.Close();
                    EndSmoke(true,"[PAIR] snapshots="+receivedSnapshots+" replicated inventory=1");
                    return true;
                }
            }
            return true;
        }

        private void PairSend(byte[] bytes)
        {
            try {pair.Send(bytes,bytes.Length);}
            catch(SocketException e){if(e.SocketErrorCode!=SocketError.ConnectionReset)throw;}
        }
    }
}
