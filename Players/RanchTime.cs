using System;
using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    internal sealed partial class RanchSession
    {
        private uint dawnId, seenDawn, deathId, clearingBag;
        private uint activeConnEpoch, nextConnEpoch;
        private float nextClear;
        private readonly Dictionary<ulong,uint> clearedDeaths = new Dictionary<ulong,uint>();
        private readonly Dictionary<ulong,uint> peerConnEpochs = new Dictionary<ulong,uint>();
        private readonly Dictionary<ulong,float> ignorePullUntil = new Dictionary<ulong,float>();
        private static double replayDawn;
        private static readonly System.Reflection.FieldInfo DeathInProgress =
            AccessTools.Field(typeof(PlayerDeathHandler),"deathInProgress");
        private static readonly System.Reflection.FieldInfo UnlockAt = AccessTools.Field(typeof(LockOnDeath),"unlockWorldTime");

        private static void InstallTimeRules(Harmony h)
        {
            Hook(h,typeof(RanchHouseUI),"SleepUntilMorning","SleepTogether",true);
            Hook(h,typeof(LockOnDeath),"LockUntil","ForceMorning",true);
            Hook(h,typeof(LockOnDeath),"DelayedFastForward","SeparateRevival",true);
            Hook(h,typeof(PlayerDeathHandler),"OnDeath","ReportDeath",true);
            Hook(h,typeof(PlayerState),"SpendCurrency","KeepWallet",true);
        }

        private void ResetTimeRules()
        {
            dawnId = seenDawn = deathId = clearingBag = 0;
            activeConnEpoch = nextConnEpoch = 0;
            clearedDeaths.Clear();
            peerConnEpochs.Clear();
            ignorePullUntil.Clear();
            nextClear = 0;
            replayDawn = 0;
        }

        private uint GetOrAssignConnEpoch(ulong peer)
        {
            uint epoch;
            if (peerConnEpochs.TryGetValue(peer, out epoch) && epoch != 0) return epoch;
            if (++nextConnEpoch == 0) nextConnEpoch = 1;
            peerConnEpochs[peer] = nextConnEpoch;
            return nextConnEpoch;
        }

        private static bool SleepTogether(bool ___sleeping)
        {
            if (!Live || active == null || replayDawn > 0) return true;
            var time = SceneContext.Instance.TimeDirector;
            if (___sleeping || time.IsFastForwarding() || LockOnDeath.Instance.Locked()) return false;
            int target = (int)Math.Round(time.GetNextDawn());
            if (GuestVacuumActive)
            {
                guestSession.Order(RanchOrder.Sleep,target,0,null,null);
                return false;
            }
            active.SendDawn(target);
            return true;
        }

        private void SendDawn(int target)
        {
            transport.SendWorldSync(new CoopFrame { Action = CoopAction.Dawn, Actor = target, Session = session,
                Sequence = ++dawnId, Region = lastRegion }.Encode());
        }

        private bool RequestDawn(SceneContext scene, int target)
        {
            var time = scene.TimeDirector;
            // Two simultaneous clicks refer to the same morning, never two nights.
            if (time.IsFastForwarding() || target != Math.Round(time.GetNextDawn())) return false;
            StartNight(scene,target);
            SendDawn(target);
            return true;
        }

        private void JoinSleep(SceneContext scene, CoopFrame f)
        {
            if (seenDawn != 0 && !WorldFrame.IsNewer(f.Sequence,seenDawn)) return;
            seenDawn = f.Sequence;
            double delta = f.Actor - scene.TimeDirector.WorldTime();
            if (delta > 0 && delta < 87000) StartNight(scene,f.Actor);
        }

        private static void ForceMorning(ref double __0)
        {
            if (replayDawn > 0) __0 = replayDawn;
        }

        private static void StartNight(SceneContext scene, double target)
        {
            var locker = LockOnDeath.Instance;
            if (locker.Locked())
            {
                // Preserve the completion callback of a rancher already respawning.
                scene.TimeDirector.FastForwardTo(target);
                return;
            }
            var house = UnityEngine.Object.FindObjectOfType<RanchHouseUI>();
            if (house == null || !house.isActiveAndEnabled) locker.LockUntil(target,0f);
            else
            {
                // Retain the original bedroom animation and pauser stack.
                replayDawn = target;
                try { house.SleepUntilMorning(); }
                finally { replayDawn = 0; }
            }
        }

        private static bool Dying(GameObject player)
        {
            var handler = player == null ? null : player.GetComponent<PlayerDeathHandler>();
            return handler != null && (bool)DeathInProgress.GetValue(handler);
        }

        private static bool KeepWallet(bool __1)
        {
            return !__1 || !Live || !Dying(SceneContext.Instance.Player);
        }

        private static bool SeparateRevival(LockOnDeath __instance,float __0,ref IEnumerator __result)
        {
            if (!Live || !Dying(__instance.gameObject)) return true;
            __result = WakeAfterFade(__instance,__0);
            return false;
        }

        private static IEnumerator WakeAfterFade(LockOnDeath locker,float delay)
        {
            // Vanilla still handles the fall, inventory, teleport, recovery and
            // unfreeze. Only its delayed world-time jump is local to this player.
            yield return new WaitForSeconds(delay);
            if (locker != null && locker.Locked() && Dying(locker.gameObject))
                UnlockAt.SetValue(locker,SceneContext.Instance.TimeDirector.WorldTime());
        }

        private static void ReportDeath(bool ___deathInProgress)
        {
            if (___deathInProgress || !GuestVacuumActive || guestSession == null) return;
            var guest = guestSession;
            if (++guest.deathId == 0) guest.deathId++;
            guest.clearingBag = guest.deathId;
            guest.nextClear = 0;
            guest.RetryKnockout(Time.realtimeSinceStartup);
        }

        private void RetryKnockout(float now)
        {
            if (clearingBag == 0 || activeConnEpoch == 0 || now < nextClear || session == 0) return;
            nextClear = now + .75f;
            transport.SendWorldSync(new CoopFrame { Action = CoopAction.Knockout, Session = session,
                Region = lastRegion, Sequence = clearingBag, Actor = activeConnEpoch }.Encode());
        }

        private void ClearGuestBag(ulong sender,CoopFrame f)
        {
            uint expectedEpoch;
            if (f.Actor <= 0 || f.Actor > uint.MaxValue ||
                !peerConnEpochs.TryGetValue(sender, out expectedEpoch) || (uint)f.Actor != expectedEpoch) return;
            GuestBag bag;
            if (!bags.TryGetValue(sender,out bag)) return;
            uint prior;
            if (!clearedDeaths.TryGetValue(sender,out prior) || WorldFrame.IsNewer(f.Sequence,prior))
            {
                clearedDeaths[sender] = f.Sequence;
                // Pull datagrams from before the fall can arrive after the
                // reliable clear. Release any grip before the respawn teleport.
                ignorePullUntil[sender] = Time.realtimeSinceStartup + 1.5f;
                RemoteAvatar owner;
                if (avatars.TryGetValue(sender,out owner))
                    foreach (var grip in UnityEngine.Object.FindObjectsOfType<GuestLargoGrip>()) grip.Drop(owner);
                // Match vanilla same-condition death rule: falling in VALLEY clears temp ammo,
                // personal guestValleyPlorts, AND the fallen player's DEFAULT ranch bag (never survivor's).
                ClearTempAmmoOnDeath(sender, f.Region);
                bag.ClearForDeath();
                SendInventory(sender);
                if (Director != null && !Director.IsLoadingGame() && !SceneContext.Instance.TimeDirector.IsFastForwarding())
                    Director.SaveAllNow();
            }
            transport.SendWorldSyncTo(sender,new CoopFrame { Action = CoopAction.Cleared, Session = session,
                Region = lastRegion, Sequence = f.Sequence, Actor = expectedEpoch }.Encode());
        }

        private void ConfirmClear(CoopFrame f)
        {
            if (activeConnEpoch == 0 || f.Actor <= 0 || f.Actor > uint.MaxValue || (uint)f.Actor != activeConnEpoch) return;
            if (clearingBag == f.Sequence) clearingBag = 0;
        }
    }
}
