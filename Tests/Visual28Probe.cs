// Batch 28 E14 (plort visual / green cube) & E20 (crate visual) real Unity prefab & CopyRenderers probe.
// Compiled only with -PairTest. Preserves all prior probes untouched.
// Note: In headless -batchmode, Application.isBatchMode skips CreateVisual's visual branch; this probe
// explicitly calls CopyRenderers (both on LookupDirector prefab AND on a live scene instance) and inspects
// every Renderer, LODGroup, activeSelf, Mesh, Material, Shader, Color, and local/lossyScale so any real
// fallback or shader/material mismatch is proven with hard facts.
// Final pixel/camera verification in non-batchmode is explicitly noted as separate.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using MonomiPark.SlimeRancher.Regions;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    public sealed partial class LobbyPanel
    {
        private IEnumerator ProbeVisual28(SceneContext scene)
        {
            IEnumerator checks = RanchSession.TestVisual28(scene);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[VIS28]");
        }
    }

    internal sealed partial class RanchSession
    {
        private static void InspectIdVisual28(SceneContext scene, Identifiable.Id id, MethodInfo copyRenderers, bool spawnLive)
        {
            LookupDirector ld = GameContext.Instance.LookupDirector;
            GameObject prefab = ld == null ? null : ld.GetPrefab(id);
            if (prefab == null)
            {
                Debug.Log("[VIS28] ID=" + id + " prefab=NULL");
                return;
            }

            Renderer[] allR = prefab.GetComponentsInChildren<Renderer>(true);
            int activeR = 0, lodCount = prefab.GetComponentsInChildren<LODGroup>(true).Length;
            string rInfo = "";
            for (int i = 0; i < allR.Length; i++)
            {
                Renderer r = allR[i];
                if (r == null) continue;
                bool isAct = r.gameObject.activeSelf && r.enabled;
                if (isAct) activeR++;
                Material m = r.sharedMaterial;
                string sh = m == null || m.shader == null ? "null" : m.shader.name;
                string col = "";
                if (m != null && m.HasProperty("_Color"))
                {
                    Color c = m.GetColor("_Color");
                    col = "RGBA(" + c.r.ToString("F2") + "," + c.g.ToString("F2") + "," + c.b.ToString("F2") + "," + c.a.ToString("F2") + ")";
                }
                MeshFilter mf = r.GetComponent<MeshFilter>();
                SkinnedMeshRenderer smr = r as SkinnedMeshRenderer;
                int verts = mf != null && mf.sharedMesh != null ? mf.sharedMesh.vertexCount : (smr != null && smr.sharedMesh != null ? smr.sharedMesh.vertexCount : -1);
                rInfo += (i > 0 ? "; " : "") + r.name + "(" + r.GetType().Name + ",act=" + r.gameObject.activeSelf + ",en=" + r.enabled +
                    ",v=" + verts + ",sh=" + sh + (col.Length > 0 ? ",col=" + col : "") +
                    ",shad=" + r.shadowCastingMode + ")";
            }

            // Test CopyRenderers on prefab
            GameObject rootP = new GameObject("VIS28_P_" + id);
            ReplicaResources assetsP = rootP.AddComponent<ReplicaResources>();
            int copiedPrefab = (int)copyRenderers.Invoke(null, new object[] { prefab, rootP, assetsP, false });
            string copiedMats = "";
            foreach (Renderer cr in rootP.GetComponentsInChildren<Renderer>(true))
            {
                Material cm = cr.sharedMaterial;
                copiedMats += cr.name + "(sh=" + (cm == null || cm.shader == null ? "null" : cm.shader.name) +
                    ",scale=" + cr.transform.localScale + "); ";
            }
            UnityEngine.Object.Destroy(rootP);

            // Optionally spawn a live scene instance and test CopyRenderers on it too (mimicking examples.TryGetValue!).
            int copiedLive = -1;
            string liveNote = "";
            if (spawnLive)
            {
                Vector3 pos = scene.Player.transform.position + Vector3.up * 2.5f + Vector3.forward * 4f;
                GameObject live = SRBehaviour.InstantiateActor(prefab, RegionRegistry.RegionSetId.HOME, pos, Quaternion.identity);
                if (live != null)
                {
                    GameObject rootL = new GameObject("VIS28_L_" + id);
                    ReplicaResources assetsL = rootL.AddComponent<ReplicaResources>();
                    copiedLive = (int)copyRenderers.Invoke(null, new object[] { live, rootL, assetsL, false });
                    liveNote = " liveScale=" + live.transform.lossyScale + " liveActive=" + live.activeInHierarchy;
                    UnityEngine.Object.Destroy(rootL);
                    Destroyer.DestroyActor(live, "VIS28 cleanup");
                }
            }

            Debug.Log("[VIS28] ID=" + id + " prefab=" + prefab.name + " scale=" + prefab.transform.lossyScale +
                " allR=" + allR.Length + " actR=" + activeR + " lod=" + lodCount +
                " copiedPrefab=" + copiedPrefab + (spawnLive ? " copiedLive=" + copiedLive + liveNote : "") +
                " renderers=[" + rInfo + "] copied=[" + copiedMats + "]");
        }

        internal static IEnumerator TestVisual28(SceneContext scene)
        {
            if (scene == null || scene.Player == null) throw new Exception("[VIS28] scene not ready");
            MethodInfo copyRenderers = AccessTools.Method(typeof(EntityMirrors), "CopyRenderers",
                new Type[] { typeof(GameObject), typeof(GameObject), typeof(ReplicaResources), typeof(bool) });
            if (copyRenderers == null) throw new Exception("[VIS28] CopyRenderers method not found");

            Debug.Log("[VIS28] isBatchMode=" + Application.isBatchMode + " (Note: CreateVisual skips rendering in batchmode; this verifies prefab/CopyRenderers/material/shader data.)");

            Identifiable.Id[] plorts = new Identifiable.Id[] {
                Identifiable.Id.PINK_PLORT,
                Identifiable.Id.ROCK_PLORT,
                Identifiable.Id.TABBY_PLORT,
                Identifiable.Id.PHOSPHOR_PLORT,
                Identifiable.Id.RAD_PLORT,
                Identifiable.Id.CRYSTAL_PLORT,
                Identifiable.Id.HONEY_PLORT,
                Identifiable.Id.BOOM_PLORT,
                Identifiable.Id.HUNTER_PLORT,
                Identifiable.Id.QUANTUM_PLORT,
                Identifiable.Id.TANGLE_PLORT,
                Identifiable.Id.DERVISH_PLORT,
                Identifiable.Id.MOSAIC_PLORT,
                Identifiable.Id.GOLD_PLORT,
                Identifiable.Id.QUICKSILVER_PLORT
            };
            foreach (Identifiable.Id pid in plorts)
            {
                InspectIdVisual28(scene, pid, copyRenderers, pid == Identifiable.Id.PINK_PLORT || pid == Identifiable.Id.ROCK_PLORT || pid == Identifiable.Id.QUICKSILVER_PLORT);
                yield return null;
            }

            List<Identifiable.Id> crates = new List<Identifiable.Id>(Identifiable.STANDARD_CRATE_CLASS);
            foreach (Identifiable.Id extra in new Identifiable.Id[] {
                Identifiable.Id.DAILY_EXCHANGE_CRATE,
                Identifiable.Id.SPECIAL_EXCHANGE_CRATE,
                Identifiable.Id.CRATE_PARTY_01
            })
                if (!crates.Contains(extra)) crates.Add(extra);

            foreach (Identifiable.Id cid in crates)
            {
                InspectIdVisual28(scene, cid, copyRenderers, true);
                yield return null;
            }

            // Also verify EntityMirrors.Receive creates mirrors with correct Species & Scale for PINK_PLORT and CRATE_REEF_01!
            EntityMirrors em = new EntityMirrors();
            em.TestHostScene = true;
            EntityState[] states = new EntityState[] {
                new EntityState { Id = 88001, Species = (short)Identifiable.Id.PINK_PLORT, X = 0f, Y = 5f, Z = 0f, ProduceScale = 1f },
                new EntityState { Id = 88002, Species = (short)Identifiable.Id.CRATE_REEF_01, X = 2f, Y = 5f, Z = 0f, ProduceScale = 1f }
            };
            byte[] encoded = EntityFrame.Encode(2801u, 1u, 0, 1, states, 0, states.Length, 100u, true, 0, false);
            EntityFrame decoded;
            if (!EntityFrame.TryDecode(encoded, out decoded)) throw new Exception("[VIS28] EntityFrame decode failed");
            em.Receive(decoded, scene);
            bool hasPlort = em.HasActor(88001);
            bool hasCrate = em.HasActor(88002);
            Debug.Log("[VIS28] RECEIVE_CHECK hasPlort(88001)=" + hasPlort + " scale=" + (hasPlort ? em.ProbeScale(88001).ToString("F3") : "n/a") +
                " hasCrate(88002)=" + hasCrate + " scale=" + (hasCrate ? em.ProbeScale(88002).ToString("F3") : "n/a"));
            if (!hasPlort || !hasCrate) throw new Exception("[VIS28] EntityMirrors.Receive missing plort or crate mirror");
            em.Clear(true);
            yield return null;
        }
    }
}
