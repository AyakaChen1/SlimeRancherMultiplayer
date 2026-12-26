using System;
using System.Collections.Generic;

namespace SlimeRancherMultiplayer
{
    // Estimate missing pose datagrams over the most recent 64 sequence numbers.
    // Delayed packets can still fill holes. Sequence wrap uses signed modular distance.
    internal sealed class PoseWindow
    {
        private ulong bits;
        private uint newest;
        private int size;
        internal void Record(uint id)
        {
            int advance=unchecked((int)(id-newest));
            if(size==0 || advance>=64)
            {
                bits=1; newest=id; size=1;
                return;
            }
            if(advance>0)
            {
                size=Math.Min(64,size+advance);
                bits=(bits<<advance)|1UL;
                newest=id;
            }
            else if(advance > -size) bits |= 1UL << -advance;
        }
        internal int Samples { get { return size; } }
        internal int Missing
        {
            get
            {
                int n=size;
                for(ulong v=bits;v!=0;v&=v-1) n--;
                return n;
            }
        }
    }

    // One window per recipient. A delta contains absolute poses, never accumulated offsets.
    internal sealed class ReplicationWindow
    {
        private readonly Dictionary<long, EntityState> sent = new Dictionary<long, EntityState>();
        private float refresh, nextDenseRepair;
        internal bool Reliable { get; private set; }
        private byte region;
        internal uint Sequence = 0;
        internal bool Delta { get; private set; }

        // A recipient keeps actors a few metres past the entry radius. When
        // the window fills, a tiny change in distance must not swap the last
        // slot every frame. Very close objects always get their real priority.
        internal bool TryRank(long id, float distanceSquared, byte zone, out float priority)
        {
            bool known = region == zone && sent.ContainsKey(id);
            priority = known && distanceSquared > 256f
                ? 256f + (distanceSquared - 256f) * .8f : distanceSquared;
            return distanceSquared <= (known ? 55f * 55f : 50f * 50f);
        }

        internal int Select(EntityState[] states, int count, float now, byte zone, bool repair)
        {
            // With 32 packets even modest loss can starve the complete roster.
            // Bound the wait without putting every moving actor on a reliable lane.
            Reliable = repair || (count > 16 * EntityFrame.BatchSize && now >= nextDenseRepair);
            if (Reliable) nextDenseRepair = now + 1f;
            Delta = !Reliable && now < refresh && region == zone && count == sent.Count;
            for (int i=0; Delta && i<count; i++)
            {
                EntityState old;
                Delta = sent.TryGetValue(states[i].Id, out old) && old.Species == states[i].Species;
            }
            if (!Delta)
            {
                refresh = now + .64f;
                region = zone;
                sent.Clear();
            }
            int n=0;
            for(int i=0;i<count;i++)
            {
                EntityState s=states[i];
                if (Delta && Similar(sent[s.Id],s)) continue;
                sent[s.Id]=s;
                states[n++]=s;
            }
            return n;
        }

        private static bool SameRig(byte[] a, byte[] b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                if (Math.Abs(a[i] - b[i]) > 2) return false;
            return true;
        }

        private static bool Similar(EntityState a, EntityState b)
        {
            return a.HeldByYou==b.HeldByYou && SameRig(a.RigPose, b.RigPose) && a.Expression==b.Expression && a.SpeciesValue==b.SpeciesValue && a.PullBlocked==b.PullBlocked && Math.Abs(a.X-b.X)<.003f && Math.Abs(a.Y-b.Y)<.003f && Math.Abs(a.Z-b.Z)<.003f
                && Math.Abs(a.Yaw-b.Yaw)<.35f && Math.Abs(a.Pitch-b.Pitch)<.6f && Math.Abs(a.Roll-b.Roll)<.6f
                && Math.Abs(a.VX-b.VX)<.1f && Math.Abs(a.VY-b.VY)<.1f && Math.Abs(a.VZ-b.VZ)<.1f;
        }
    }

    // One shared claim set for all guests in the same Unity update. By the next
    // update DestroyActor has removed the actor from the authoritative scene.
    internal sealed class CaptureGate
    {
        private readonly HashSet<long> claims = new HashSet<long>();
        private int frame;
        internal bool Reserve(long id, int tick)
        {
            if (frame != tick) { claims.Clear(); frame=tick; }
            return id>=2 && claims.Add(id);
        }
    }
}
