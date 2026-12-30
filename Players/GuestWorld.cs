using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using MonomiPark.SlimeRancher.DataModel;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    // The guest loads a throwaway native ranch for terrain, UI and the local
    // player. Its actors and the host's actors have unrelated ID spaces.
    internal sealed class GuestWorld
    {
        private static GuestWorld current;
        private SceneContext scene;
        private int region;
        private readonly HashSet<GameObject> hidden = new HashSet<GameObject>();
        private readonly HashSet<Identifiable> enabled = new HashSet<Identifiable>();
        private readonly List<Identifiable> pending = new List<Identifiable>();
        private static readonly System.Reflection.FieldInfo Model = AccessTools.Field(typeof(Identifiable), "model");
        private static readonly System.Reflection.FieldInfo ActorTransform = AccessTools.Field(typeof(ActorModel), "transform");

        internal static void Install(Harmony harmony)
        {
            var cell = new HarmonyMethod(AccessTools.Method(typeof(GuestWorld), "RunLocalPopulation"));
            harmony.Patch(AccessTools.Method(typeof(CellDirector), "Update"), prefix: cell);
            harmony.Patch(AccessTools.Method(typeof(CellDirector), "UpdateToTime"), prefix: cell);
            harmony.Patch(AccessTools.Method(typeof(SpawnerTrigger), "OnTriggerEnter"),
                prefix: new HarmonyMethod(AccessTools.Method(typeof(GuestWorld), "RunLocalTrigger")));
            var resource = new HarmonyMethod(AccessTools.Method(typeof(GuestWorld), "RunLocalResource"));
            harmony.Patch(AccessTools.Method(typeof(SpawnResource), "Update"), prefix: resource);
            harmony.Patch(AccessTools.Method(typeof(SpawnResource), "UpdateToTime"), prefix: resource);
            harmony.Patch(AccessTools.Method(typeof(Identifiable), "OnEnable"),
                postfix: new HarmonyMethod(AccessTools.Method(typeof(GuestWorld), "OnActorEnabled")));
            MethodInfo spawnKookadoba = AccessTools.Method(typeof(ZoneDirector), "SpawnKookadoba");
            if (spawnKookadoba != null)
                harmony.Patch(spawnKookadoba,
                    prefix: new HarmonyMethod(AccessTools.Method(typeof(GuestWorld), "RunLocalPopulation")));
            MethodInfo phaseUpdate = AccessTools.Method(typeof(PhaseSiteDirector), "Update");
            if (phaseUpdate != null)
                harmony.Patch(phaseUpdate,
                    prefix: new HarmonyMethod(AccessTools.Method(typeof(GuestWorld), "RunLocalPopulation")));
            MethodInfo phaseReset = AccessTools.Method(typeof(PhaseSiteDirector), "ResetAllSites");
            if (phaseReset != null)
                harmony.Patch(phaseReset,
                    prefix: new HarmonyMethod(AccessTools.Method(typeof(GuestWorld), "RunLocalPopulation")));
        }

        private bool OwnsCurrentRegion()
        {
            return scene != null && scene == SceneContext.Instance && scene.RegionRegistry != null &&
                region == (int)scene.RegionRegistry.GetCurrentRegionSetId();
        }

        private static bool RunLocalPopulation() { return current == null || !current.OwnsCurrentRegion(); }
        private static bool RunLocalTrigger(SpawnerTrigger __instance)
        {
            return RunLocalPopulation() || !(__instance.spawner is DirectedSlimeSpawner ||
                __instance.spawner is DirectedAnimalSpawner);
        }

        private static bool RunLocalResource(SpawnResource __instance)
        {
            return RunLocalPopulation() || !EntityMirrors.Supports(__instance.GetPrimarySpawnId());
        }

        private static void OnActorEnabled(Identifiable __instance)
        {
            if (current != null && EntityMirrors.Supports(__instance.id)) current.enabled.Add(__instance);
        }

        internal bool Active { get { return current == this; } }

        private static void HideLocalKookadobaPatches()
        {
            foreach (KookadobaPatchNode node in Resources.FindObjectsOfTypeAll<KookadobaPatchNode>())
            {
                if (node == null || !node.gameObject.scene.IsValid()) continue;
                if (node.bed != null && node.bed.activeSelf) node.bed.SetActive(false);
                if (node.spawnJoint != null && node.spawnJoint.gameObject.activeSelf) node.spawnJoint.gameObject.SetActive(false);
            }
        }
        internal bool IsHidden(GameObject obj) { return hidden.Contains(obj); }

        internal void Begin(SceneContext value)
        {
            if (Active && OwnsCurrentRegion()) return;
            if (current != null) current.End();
            scene = value;
            region = (int)scene.RegionRegistry.GetCurrentRegionSetId();
            current = this;
            HideLocalKookadobaPatches();
            // One census per region. An actor leaving the network interest
            // radius must never reveal an unrelated local copy in its place.
            foreach (var pair in scene.GameModel.AllActors())
            {
                var model = pair.Value;
                if ((int)model.currRegionSetId != region || !EntityMirrors.Supports(model.ident)) continue;
                var t = (Transform)ActorTransform.GetValue(model);
                if (t != null && t.gameObject.activeInHierarchy) enabled.Add(t.GetComponent<Identifiable>());
            }
            Flush();
        }

        // OnEnable can run before GameModel assigns the actor ID. Complete
        // registration first, then suppress duplicates before the first draw.
        internal static void Flush()
        {
            var world = current;
            if (world == null || world.enabled.Count == 0 || !world.OwnsCurrentRegion()) return;
            world.pending.AddRange(world.enabled);
            world.enabled.Clear();
            var actors = world.scene.GameModel.AllActors();
            foreach (var ident in world.pending)
            {
                if (ident == null || !ident.gameObject.activeInHierarchy) continue;
                var model = (ActorModel)Model.GetValue(ident);
                ActorModel registered;
                if (model == null || (int)model.currRegionSetId != world.region ||
                    !actors.TryGetValue(model.actorId, out registered) || registered != model ||
                    (Transform)ActorTransform.GetValue(model) != ident.transform) continue;
                world.hidden.Add(ident.gameObject);
                ident.gameObject.SetActive(false);
            }
            world.pending.Clear();
        }

        internal void End()
        {
            if (!Active) return;
            current = null;
            enabled.Clear();
            pending.Clear();
            if (scene != null && scene == SceneContext.Instance && !Levels.isMainMenu())
                foreach (var obj in hidden)
                    if (obj != null && !obj.activeSelf) obj.SetActive(true);
            hidden.Clear();
            scene = null;
        }
    }
}
