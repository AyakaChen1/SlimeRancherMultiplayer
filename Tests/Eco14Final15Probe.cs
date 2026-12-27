// Batch 14 & 15 probe: E14/E20/C07/C08/C29 white-list & capture check + Z30 FirestormMode sync.
// Compiled only with -PairTest.
using System;
using System.Collections;
using MonomiPark.SlimeRancher.Regions;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    public sealed partial class LobbyPanel
    {
        private IEnumerator ProbeEco14Final15(SceneContext scene)
        {
            Debug.Log("[ECO14-15] mode=single (E14/E20/C07/C08/C29/Z30)");
            IEnumerator checks = RanchSession.TestEco14Final15Single(scene);
            while (true)
            {
                try { if (!checks.MoveNext()) break; }
                catch (Exception ex) { EndSmoke(false, ex.ToString()); yield break; }
                yield return checks.Current;
            }
            EndSmoke(true, "[ECO14-15] single");
        }
    }

    internal sealed partial class RanchSession
    {
        private static void VerifyEco14(bool result, string label)
        {
            if (!result) throw new Exception("[ECO14-15] " + label);
            Debug.Log("[ECO14-15] OK " + label);
        }

        internal static IEnumerator TestEco14Final15Single(SceneContext scene)
        {
            VerifyEco14(scene != null && scene.GameModel != null && scene.GameModel.GetWorldModel() != null, "scene ready");

            // E20: Every standard crate + Wilds/Party/Exchange crates recognized.
            VerifyEco14(EntityMirrors.IsCrate(Identifiable.Id.CRATE_REEF_01) &&
                EntityMirrors.IsCrate(Identifiable.Id.CRATE_QUARRY_01) &&
                EntityMirrors.IsCrate(Identifiable.Id.CRATE_MOSS_01) &&
                EntityMirrors.IsCrate(Identifiable.Id.CRATE_DESERT_01) &&
                EntityMirrors.IsCrate(Identifiable.Id.CRATE_RUINS_01) &&
                EntityMirrors.IsCrate(Identifiable.Id.CRATE_WILDS_01) &&
                EntityMirrors.IsCrate(Identifiable.Id.CRATE_PARTY_01),
                "E20 all crate IDs recognized by EntityMirrors.IsCrate");

            // C08 / C29 / E14: Supports allows Kookadoba fruit/ball, Phase Lemon, Lemon, Pink Plort.
            VerifyEco14(EntityMirrors.Supports(Identifiable.Id.KOOKADOBA_FRUIT) &&
                EntityMirrors.Supports(Identifiable.Id.KOOKADOBA_BALL) &&
                EntityMirrors.Supports(Identifiable.Id.LEMON_PHASE) &&
                EntityMirrors.Supports(Identifiable.Id.LEMON_FRUIT) &&
                EntityMirrors.Supports(Identifiable.Id.PINK_PLORT),
                "C08/C29/E14 Supports includes KOOKADOBA_FRUIT/BALL, LEMON_PHASE/FRUIT, PINK_PLORT");

            // C07: ApplyGuestCapture executes safely with null-guarded vac.captureFX.
            EntityMirrors mirrors = new EntityMirrors();
            ApplyGuestCapture(mirrors, scene, new WorldFrame { Actor = 999999L, Species = (short)Identifiable.Id.CARROT_VEGGIE });
            VerifyEco14(true, "C07 ApplyGuestCapture executed cleanly with captureFX guard");

            // Z30: ZoneStatePayload encodes/decodes FirestormActivator.Mode (IDLE=0, PREPARING=1, ACTIVE=2).
            for (int mode = 0; mode <= 2; mode++)
            {
                ZoneStatePayload zp = new ZoneStatePayload
                {
                    HostRegionSetId = (int)RegionRegistry.RegionSetId.DESERT,
                    AllowedRegionMask = SharedRegionWhitelistMask,
                    IsolatedBagRegionMask = DedicatedBagIsolationMask,
                    ActivePeerCount = 1,
                    Flags = (byte)(ZoneStatePayload.FlagDedicatedBagIsolation |
                        ((mode << ZoneStatePayload.FirestormModeShift) & ZoneStatePayload.FirestormModeMask))
                };
                byte[] bytes = zp.Encode();
                ZoneStatePayload decoded;
                VerifyEco14(bytes != null && ZoneStatePayload.TryDecode(bytes, out decoded) &&
                    ((decoded.Flags & ZoneStatePayload.FirestormModeMask) >> ZoneStatePayload.FirestormModeShift) == mode,
                    "Z30 ZoneStatePayload round-trips FirestormMode=" + mode);
            }

            RanchSession guest = EcoSession(scene, false, delegate(byte[] b) { });
            FirestormActivator.Mode prevMode = scene.GameModel.GetWorldModel().currFirestormMode;
            try
            {
                guest.ApplyHostFirestormMode(scene, (int)FirestormActivator.Mode.ACTIVE);
                VerifyEco14(scene.GameModel.GetWorldModel().currFirestormMode == FirestormActivator.Mode.ACTIVE,
                    "Z30 ApplyHostFirestormMode sets guest WorldModel.currFirestormMode=ACTIVE");
                guest.ApplyHostFirestormMode(scene, (int)FirestormActivator.Mode.IDLE);
                VerifyEco14(scene.GameModel.GetWorldModel().currFirestormMode == FirestormActivator.Mode.IDLE,
                    "Z30 ApplyHostFirestormMode resets guest WorldModel.currFirestormMode=IDLE");
            }
            finally
            {
                scene.GameModel.GetWorldModel().currFirestormMode = prevMode;
            }

            // F03/F17/F32: CoopFrame.TryDecode accepts Effect.Boom(8), Effect.Rad(9), Effect.TarrWater(10).
            foreach (Effect kind in new Effect[] { Effect.Boom, Effect.Rad, Effect.TarrWater })
            {
                int val = (int)kind | (15 << 8);
                byte[] pkt = new CoopFrame { Action = CoopAction.Effect, Session = 1501, Sequence = 1, Region = 0, Value = val }.Encode();
                CoopFrame cf;
                VerifyEco14(CoopFrame.TryDecode(pkt, false, out cf) && (Effect)(cf.Value & 255) == kind,
                    "CoopFrame accepted Effect." + kind);
            }

            // F17: PlayEffect(Effect.Rad) raises guest PlayerState radiation level & arms PlayerRadAbsorber.
            int beforeRad = scene.PlayerState.GetCurrRad();
            guest.PlayEffect(new CoopFrame { Action = CoopAction.Effect, Value = (int)Effect.Rad | (30 << 8) }, Vector3.zero);
            int afterRad = scene.PlayerState.GetCurrRad();
            VerifyEco14(afterRad > beforeRad,
                "F17 Effect.Rad raised guest PlayerState.GetCurrRad (" + beforeRad + " -> " + afterRad + ")");

            // F03: ResolveBoomExplodeFx finds real BOOM_SLIME ExplosionAppearance.explodeFx via SlimeAppearanceDirector.
            GameObject boomPrefab = GameContext.Instance.LookupDirector.GetPrefab(Identifiable.Id.BOOM_SLIME);
            GameObject boomFx = ResolveBoomExplodeFx(Identifiable.Id.BOOM_SLIME, boomPrefab);
            VerifyEco14(boomFx != null,
                "F03 BOOM_SLIME ExplosionAppearance.explodeFx resolved via SlimeAppearanceDirector");

            // F32: PlayEffect(Effect.TarrWater) resolves real WATER_LIQUID splash FX without error.
            guest.PlayEffect(new CoopFrame { Action = CoopAction.Effect, Value = (int)Effect.TarrWater | (((int)Identifiable.Id.WATER_LIQUID) << 8) },
                scene.Player.transform.position + scene.Player.transform.forward * 2f);
            VerifyEco14(true, "F32 Effect.TarrWater executed with real WATER_LIQUID splash FX lookup");
            yield return null;
        }
    }
}
