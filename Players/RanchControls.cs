using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    internal sealed partial class RanchSession
    {
        private bool releaseUntilUp;
        private static readonly System.Reflection.MethodInfo UpdateBeacon =
            AccessTools.Method(typeof(MapDataEntry), "UpdateHologramState");
        private static readonly System.Reflection.FieldInfo BeaconCollider = AccessTools.Field(typeof(MapDataEntry),"collider");

        private static bool Modal
        {
            get
            {
                if (!Live) return false;
                var scene = SceneContext.Instance;
                return scene != null && scene.TimeDirector != null && scene.TimeDirector.HasPauser();
            }
        }

        internal static bool InputBlocked
        {
            get { return MenuOpen || Modal || (guestSession != null && guestSession.clearingBag != 0) ||
                (Live && SRInput.Instance != null &&
                SRInput.Instance.GetInputMode() != SRInput.InputMode.DEFAULT); }
        }

        private static void InstallControls(Harmony h)
        {
            // Only the input director needs the UI clock. Physics keeps real time.
            h.Patch(AccessTools.Method(typeof(InputDirector), "Update"),
                transpiler: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "InputClock")));
            Hook(h,typeof(vp_FPInput),"Update","GateMovement",true);
            Hook(h,typeof(WeaponVacuum),"Update","GateVacuum",true);
            Hook(h,typeof(PlayerState),"UnlockMap","MapChanged");
            Hook(h,typeof(UIActivator),"CanActivate","AllowPanel",true);
            Hook(h,typeof(JournalEntry),"Activate","SingleJournal",true);
            Hook(h,typeof(JournalEntry),"Activate","ShareJournal");
            foreach (string method in new[] { "SetHeld", "OnDestroy" })
                h.Patch(AccessTools.Method(typeof(Vacuumable), method),
                    transpiler: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "IsolateCamera")));
        }

        private static IEnumerable<CodeInstruction> InputClock(IEnumerable<CodeInstruction> code)
        {
            var read = AccessTools.PropertyGetter(typeof(Time), "timeScale");
            foreach (var op in code)
            {
                if (op.Calls(read)) op.operand = AccessTools.Method(typeof(RanchSession), "MenuClock");
                yield return op;
            }
        }

        private static float MenuClock() { return Modal ? 0f : Time.timeScale; }

        private static bool GateMovement(vp_FPInput __instance)
        {
            if (!MenuOpen && !Modal) return true;
            var player = __instance.FPPlayer;
            if (player != null)
            {
                player.InputMoveVector.Set(Vector2.zero);
                player.Interact.TryStop();
                player.Attack.TryStop();
                player.Jump.Stop();
                player.Jetpack.Stop();
                player.Run.TryStop();
            }
            return false;
        }

        private static bool GateVacuum(WeaponVacuum __instance)
        {
            if (!InputBlocked) return true;
            if (__instance.vacFX != null) __instance.vacFX.SetActive(false);
            return false;
        }

        private static IEnumerable<CodeInstruction> IsolateCamera(IEnumerable<CodeInstruction> code)
        {
            var set = AccessTools.Method(typeof(GameObject), "SetActive");
            foreach (var op in code)
            {
                if (op.Calls(set))
                {
                    yield return new CodeInstruction(OpCodes.Ldarg_0);
                    op.opcode = OpCodes.Call;
                    op.operand = AccessTools.Method(typeof(RanchSession), "SetHoldCamera");
                }
                yield return op;
            }
        }

        private static void SetHoldCamera(GameObject camera, bool enabled, Vacuumable item)
        {
            if (item.GetComponent<GuestLargoGrip>() == null) camera.SetActive(enabled);
        }

        private static bool AllowPanel() { return !Live || !InputBlocked; }

        private static bool SingleJournal(ref GameObject __result, out bool __state)
        {
            __state = true;
            if (!Live) return true;
            var shown = UnityEngine.Object.FindObjectOfType<JournalUI>();
            if (shown == null) return true;
            __state = false;
            __result = shown.gameObject;
            return false;
        }

        private static void ShareJournal(JournalEntry __instance, GameObject __result, bool __state)
        {
            if (!__state || guestSession == null || __result == null || __instance.ensureProgress == null ||
                __instance.ensureProgress.Length == 0) return;
            var p = __instance.transform.position;
            guestSession.transport.SendWorldSync(new CoopFrame { Action = CoopAction.Journal, Session = guestSession.session,
                Region = guestSession.lastRegion, X = p.x, Y = p.y, Z = p.z }.Encode());
        }

        private static void ReadJournal(SceneContext scene, RemoteAvatar peer, CoopFrame f)
        {
            // The host derives story flags from the note, never from guest-supplied IDs.
            var point = new Vector3(f.X, f.Y, f.Z);
            if ((point - peer.Position).sqrMagnitude > 144f) return;
            foreach (var note in UnityEngine.Object.FindObjectsOfType<JournalEntry>())
            {
                if ((point - note.transform.position).sqrMagnitude > .25f || note.ensureProgress == null) continue;
                foreach (var type in note.ensureProgress)
                    if (!scene.ProgressDirector.HasProgress(type)) scene.ProgressDirector.SetProgress(type, 1);
                return;
            }
        }

        private static void MapChanged() { if (Live) RefreshBeacons(); }
        internal static void RefreshBeacons()
        {
            foreach (var beacon in Resources.FindObjectsOfTypeAll<MapDataEntry>())
                if (beacon != null && beacon.gameObject.scene.IsValid() && beacon.hologram != null &&
                    beacon.activeFx != null && (Collider)BeaconCollider.GetValue(beacon) != null)
                    UpdateBeacon.Invoke(beacon, null);
        }

        internal static bool GuestLocked
        {
            get
            {
                var g = guestSession;
                return g != null && g.entities.HoldingConfirmed && GameContext.Instance != null &&
                    GameContext.Instance.OptionsDirector.vacLockOnHold;
            }
        }
        internal static bool GuestVacHeld
        {
#if SRMP_PAIR_TEST
            get
            {
                return !InputBlocked && (GuestLocked || ((MultiplayerProfile.SmokeInput.HasValue
                    ? MultiplayerProfile.SmokeInput.Value
                    : SRInput.Actions.vac.IsPressed) &&
                    (guestSession == null || !guestSession.releaseUntilUp)));
            }
#else
            get { return !InputBlocked && (GuestLocked || (SRInput.Actions.vac.IsPressed &&
                (guestSession == null || !guestSession.releaseUntilUp))); }
#endif
        }
    }
}
