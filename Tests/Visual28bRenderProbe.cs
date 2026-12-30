// Batch 28b/28c offscreen GPU RenderTexture pixel comparison probe (E14 PINK_PLORT + E20 crates).
// Compiled only with -PairTest. Run with: -batchmode -force-d3d11 (NO -nographics, hidden process, NO desktop capture).
// Batch 28c fixes:
//   - Spawns real original comparison actors via SRBehaviour.InstantiateActor inside a valid loaded HOME region
//     and destroys them via Destroyer.DestroyActor (eliminating raw Instantiate KeyNotFoundException / ActorRegistry NRE).
//   - Hard asserts color regression bound (meanRgbDiff <= 0.05f), silhouette IoU >= 0.70f, and rebuild consistency.
//   - Logs real Mesh name/vertexCount, Material name, and Shader name on guest mirrors (not just placeholder child name).
using System;
using System.Collections;
using System.IO;
using MonomiPark.SlimeRancher.Regions;
using UnityEngine;
using UnityEngine.Rendering;

namespace SlimeRancherMultiplayer
{
    public sealed partial class LobbyPanel
    {
        private IEnumerator ProbeVisual28b(SceneContext scene)
        {
            IEnumerator checks = RanchSession.TestVisual28bRender(scene);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[VIS28B]");
        }
    }

    internal sealed partial class RanchSession
    {
        private static Texture2D RenderObjectOffscreen(Camera cam, RenderTexture rt, Vector3 stagePos, float dist)
        {
            cam.transform.position = stagePos + new Vector3(dist * 0.55f, dist * 0.35f, -dist);
            cam.transform.LookAt(stagePos + Vector3.up * 0.1f);
            cam.targetTexture = rt;
            RenderTexture.active = rt;
            cam.Render();
            Texture2D tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            cam.targetTexture = null;
            return tex;
        }

        private static bool IsBgPixel(Color c, Color bg)
        {
            return Mathf.Abs(c.r - bg.r) < 0.04f && Mathf.Abs(c.g - bg.g) < 0.04f && Mathf.Abs(c.b - bg.b) < 0.04f;
        }

        private static Texture2D MakeSideBySide(Texture2D left, Texture2D right)
        {
            int w = left.width, h = left.height;
            Texture2D outTex = new Texture2D(w * 2, h, TextureFormat.RGB24, false);
            outTex.SetPixels(0, 0, w, h, left.GetPixels());
            outTex.SetPixels(w, 0, w, h, right.GetPixels());
            outTex.Apply();
            return outTex;
        }

        private static void CompareTextures28b(string label, Texture2D orig, Texture2D mir, Color bg,
            out int origPx, out int mirPx, out float iou, out float meanRgbDiff)
        {
            Color[] op = orig.GetPixels();
            Color[] mp = mir.GetPixels();
            origPx = 0; mirPx = 0;
            int inter = 0, union = 0;
            double diffSum = 0.0;
            for (int i = 0; i < op.Length; i++)
            {
                bool ov = !IsBgPixel(op[i], bg);
                bool mv = !IsBgPixel(mp[i], bg);
                if (ov) origPx++;
                if (mv) mirPx++;
                if (ov && mv)
                {
                    inter++;
                    diffSum += (Math.Abs(op[i].r - mp[i].r) + Math.Abs(op[i].g - mp[i].g) + Math.Abs(op[i].b - mp[i].b)) / 3.0;
                }
                if (ov || mv) union++;
            }
            iou = union == 0 ? 0f : (float)inter / union;
            meanRgbDiff = inter == 0 ? 1f : (float)(diffSum / inter);
            Debug.Log("[VIS28B] METRICS[" + label + "] origPx=" + origPx + " mirPx=" + mirPx +
                " IoU=" + iou.ToString("F3") + " meanRgbDiff=" + meanRgbDiff.ToString("F4"));
        }

        private static bool HasPlaceholderChild(GameObject root)
        {
            if (root == null) return true;
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                if (t != null && t.name.IndexOf("placeholder", StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            return false;
        }

        private static string DescribeMirrorMeshMats(GameObject root)
        {
            string info = "";
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            {
                MeshFilter mf = r.GetComponent<MeshFilter>();
                string meshInfo = (mf != null && mf.sharedMesh != null)
                    ? (mf.sharedMesh.name + "(v=" + mf.sharedMesh.vertexCount + ")")
                    : "noMesh";
                Material m = r.sharedMaterial;
                string matInfo = m == null ? "null" : (m.name + "/" + (m.shader == null ? "null" : m.shader.name));
                info += (info.Length > 0 ? "; " : "") + r.name + ":mesh=" + meshInfo + ",mat=" + matInfo +
                    ",lp=" + r.lightProbeUsage + ",pb=" + r.HasPropertyBlock() + ",rs=" + r.receiveShadows;
            }
            return info;
        }

        internal static IEnumerator TestVisual28bRender(SceneContext scene)
        {
            string devType = SystemInfo.graphicsDeviceType.ToString();
            string devName = SystemInfo.graphicsDeviceName;
            Debug.Log("[VIS28B] GPU graphicsDeviceType=" + devType + " graphicsDeviceName=" + devName +
                " isBatchMode=" + Application.isBatchMode);

            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                throw new Exception("[VIS28B] BLOCKED: no real GPU / RenderTexture support (device=" + devType + ")");

            string outDir = Path.Combine(MultiplayerProfile.ActiveDirectory, "renders");
            Directory.CreateDirectory(outDir);

            // Open unobstructed sky inside a valid loaded HOME region (so RegionMember & ActorRegistry register cleanly).
            Vector3 stagePos = scene.Player.transform.position + Vector3.up * 45f;
            Color bg = new Color(0.05f, 0.08f, 0.14f, 1f);
            int size = 256;
            RenderTexture rt = new RenderTexture(size, size, 24, RenderTextureFormat.ARGB32);
            rt.Create();

            GameObject camGo = new GameObject("VIS28B_Cam");
            Camera cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = bg;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 20f;
            cam.fieldOfView = 35f;

            GameObject lightGo = new GameObject("VIS28B_Light");
            Light key = lightGo.AddComponent<Light>();
            key.type = LightType.Directional;
            key.intensity = 1.25f;
            key.color = Color.white;
            lightGo.transform.rotation = Quaternion.Euler(40f, -35f, 0f);

            bool prevForce = EntityMirrors.ForceVisualInTest;
            EntityMirrors.ForceVisualInTest = true;
            EntityMirrors em = new EntityMirrors();
            em.TestHostScene = true;

            try
            {
                Identifiable.Id[] targets = new Identifiable.Id[] {
                    Identifiable.Id.PINK_PLORT,
                    Identifiable.Id.CRATE_REEF_01,
                    Identifiable.Id.CRATE_PARTY_01
                };
                float[] camDist = new float[] { 1.1f, 2.8f, 2.8f };

                for (int i = 0; i < targets.Length; i++)
                {
                    Identifiable.Id id = targets[i];
                    GameObject prefab = GameContext.Instance.LookupDirector.GetPrefab(id);
                    if (prefab == null) throw new Exception("[VIS28B] prefab null for " + id);

                    // 1. Spawn real registered vanilla actor via SRBehaviour.InstantiateActor (zero registry errors!).
                    GameObject orig = SRBehaviour.InstantiateActor(prefab, RegionRegistry.RegionSetId.HOME, stagePos, Quaternion.identity);
                    if (orig == null) throw new Exception("[VIS28B] failed to spawn original " + id);
                    foreach (Rigidbody rb in orig.GetComponentsInChildren<Rigidbody>(true))
                    {
                        rb.isKinematic = true;
                        rb.useGravity = false;
                    }
                    yield return null;
                    yield return null;

                    // Lock exact world position in case spawn jittered slightly.
                    orig.transform.SetPositionAndRotation(stagePos, Quaternion.identity);
                    Texture2D texOrig = RenderObjectOffscreen(cam, rt, stagePos, camDist[i]);
                    float origScale = Mathf.Abs(orig.transform.lossyScale.x);
                    Destroyer.DestroyActor(orig, "VIS28C orig cleanup");
                    yield return null;

                    // 2. Render REAL EntityFrame -> Receive -> CreateVisual guest mirror (pass 1 & pass 2 rebuild check!).
                    long aid = 98000 + i * 2;
                    for (int pass = 0; pass < 2; pass++)
                    {
                        long curId = aid + pass;
                        EntityState[] st = new EntityState[] {
                            new EntityState {
                                Id = curId, Species = (short)id,
                                X = stagePos.x, Y = stagePos.y, Z = stagePos.z,
                                Yaw = 0f, Pitch = 0f, Roll = 0f,
                                SpeciesValue = 0
                            }
                        };
                        byte[] raw = EntityFrame.Encode(2803u, (uint)(i * 2 + pass + 1), 0, 1, st, 0, 1, 100u, true, 0, false);
                        EntityFrame ef;
                        if (!EntityFrame.TryDecode(raw, out ef)) throw new Exception("[VIS28B] EntityFrame decode failed");
                        em.Receive(ef, scene);
                        yield return null;
                        yield return null;

                        GameObject mirRoot = em.EventActor(curId);
                        if (mirRoot == null) throw new Exception("[VIS28B] mirror missing for " + id + " pass=" + pass);
                        bool placeholder = HasPlaceholderChild(mirRoot);
                        string meshDetail = DescribeMirrorMeshMats(mirRoot);

                        Texture2D texMir = RenderObjectOffscreen(cam, rt, stagePos, camDist[i]);
                        int origPx, mirPx; float iou, rgbDiff;
                        CompareTextures28b(id + (pass == 0 ? "" : "_rebuild"), texOrig, texMir, bg, out origPx, out mirPx, out iou, out rgbDiff);

                        if (pass == 0)
                        {
                            Texture2D sbs = MakeSideBySide(texOrig, texMir);
                            string sbsPath = Path.Combine(outDir, id + "_orig_vs_mirror.png");
                            File.WriteAllBytes(sbsPath, sbs.EncodeToPNG());
                            Debug.Log("[VIS28B] SAVED[" + id + "] path=" + sbsPath +
                                " origScale=" + origScale.ToString("F3") +
                                " placeholder=" + placeholder +
                                " detail=[" + meshDetail + "]");
                            UnityEngine.Object.Destroy(sbs);
                        }

                        UnityEngine.Object.Destroy(texMir);
                        em.Clear(true);
                        yield return null;

                        if (placeholder) throw new Exception("[VIS28B] placeholder fallback hit for " + id);
                        if (origPx < 20 || mirPx < 20) throw new Exception("[VIS28B] empty render frame for " + id);
                        if (iou < 0.70f) throw new Exception("[VIS28B] low silhouette IoU for " + id + " iou=" + iou.ToString("F3"));
                        if (rgbDiff > 0.05f) throw new Exception("[VIS28B] color regression for " + id + " meanRgbDiff=" + rgbDiff.ToString("F4"));
                    }

                    UnityEngine.Object.Destroy(texOrig);
                    yield return null;
                }
            }
            finally
            {
                EntityMirrors.ForceVisualInTest = prevForce;
                em.Clear(true);
                UnityEngine.Object.Destroy(camGo);
                UnityEngine.Object.Destroy(lightGo);
                rt.Release();
                UnityEngine.Object.Destroy(rt);
            }
        }
    }
}
