using System;
using System.Collections.Generic;
using System.Diagnostics;
using SlimeRancherMultiplayer;

internal static class ReplicationTests
{
    private static void Require(bool pass,string name)
    {
        if(!pass)throw new Exception(name);
    }

    private sealed class Client
    {
        internal readonly ReplicationWindow Outbound=new ReplicationWindow();
        private EntityAssembly inbound=new EntityAssembly();
        private readonly Dictionary<long,uint> poses=new Dictionary<long,uint>();
        private readonly Dictionary<long,float> position=new Dictionary<long,float>();
        private readonly List<byte[]>[] queue=new List<byte[]>[16];
        internal long Bytes, RawBytes;
        internal int Drops;
        private int baseline;
        internal void Send(EntityState[] actors,int tick, bool reliable,Random random)
        {
            int n=Outbound.Select(actors,actors.Length,tick*.075f,0,reliable);
            reliable=Outbound.Reliable;
            RawBytes+=actors.Length*31+20*(actors.Length/12);
            if(n==0 && Outbound.Delta)return;
            uint sequence=++Outbound.Sequence;
            int parts=(n+11)/12;
            for(int part=0;part<parts;part++)
            {
                var packet=EntityFrame.Encode(1,sequence,part,parts,actors,part*12,Math.Min(12,n-12*part),
                    (uint)(tick*75),reliable,0,Outbound.Delta);
                Bytes+=packet.Length;
                if(!reliable && random.Next(100)<17){Drops++;continue;}
                int slot=(tick+random.Next(2,7))%16;
                if(queue[slot]==null)queue[slot]=new List<byte[]>();
                queue[slot].Add(packet);
            }
        }
        internal void Drain(int tick)
        {
            var batch=queue[tick%16];
            if(batch==null)return;
            foreach(byte[] bytes in batch)
            {
                EntityFrame frame;
                Require(EntityFrame.TryDecode(bytes,out frame),"decode");
                bool accepted;
                var all=inbound.Accept(frame,out accepted);
                if(!accepted)continue;
                foreach(var e in frame.Records)
                {
                    uint old;
                    if(poses.TryGetValue(e.Id,out old) && !WorldFrame.IsNewer(frame.Sequence,old))continue;
                    poses[e.Id]=frame.Sequence;
                    position[e.Id]=e.X;
                }
                if(all!=null)
                {
                    Require(!frame.Delta,"delta replaced baseline");
                    baseline++;
                    Require(position.Count==EntityFrame.Capacity,"baseline membership");
                }
            }
            batch.Clear();
        }
        internal void Restart()
        {
            Require(baseline>0,"no baseline before disconnect");
            poses.Clear();position.Clear();baseline=0;
            inbound=new EntityAssembly();
            foreach(var batch in queue)if(batch!=null)batch.Clear();
        }
        internal void Verify(EntityState[] actors)
        {
            Require(baseline>0 && Drops>0 && Bytes<RawBytes,"recovery and traffic");
            foreach(var actor in actors)Require(position[actor.Id]==actor.X,"convergence");
        }
    }

    internal static void Run()
    {
        var cue = new CoopFrame { Action=CoopAction.Bite, Session=23, Sequence=4, Actor=147, Value=20, Z=5 };
        CoopFrame round;
        Require(CoopFrame.TryDecode(cue.Encode(), false, out round) && round.Actor==147 && round.Value==20 && round.Sequence==4,"bite");
        Require(!CoopFrame.TryDecode(cue.Encode(), true, out round),"reject damage sent by guest");
        cue.Value=0;
        Require(!CoopFrame.TryDecode(cue.Encode(), false, out round),"bad bite");
        cue.Action=CoopAction.StartJob;
        Require(CoopFrame.TryDecode(cue.Encode(),true,out round) && !CoopFrame.TryDecode(cue.Encode(),false,out round),"job direction");
        cue.Action=CoopAction.Offers;
        Require(!CoopFrame.TryDecode(cue.Encode(),false,out round),"missing board");
        cue.Data=new byte[]{1,2};
        Require(CoopFrame.TryDecode(cue.Encode(),false,out round) && round.Data.Length==2,"board");
        cue.Data=new byte[CoopFrame.MaximumSize];
        Require(!CoopFrame.TryDecode(cue.Encode(),false,out round),"board limit");
        cue.Action=CoopAction.Sale;cue.Data=null;cue.X=float.NaN;
        Require(!CoopFrame.TryDecode(cue.Encode(),false,out round),"nonfinite sale");
        var order = new CoopFrame { Session=17, Action=CoopAction.Order, Sequence=1, Value=(int)RanchOrder.Club,
            Actor=1, Data=new byte[4] };
        Require(CoopFrame.TryDecode(order.Encode(),true,out round) && !CoopFrame.TryDecode(order.Encode(),false,out round),"order direction");
        order.Sequence=0;
        Require(!CoopFrame.TryDecode(order.Encode(),true,out round),"order id required");
        order.Sequence=1;order.Data=new byte[3];
        Require(!CoopFrame.TryDecode(order.Encode(),true,out round),"truncated order");
        order.Data=new byte[101];
        Require(!CoopFrame.TryDecode(order.Encode(),true,out round),"oversized key");
        order.Data=new byte[4];order.Value=127;
        Require(!CoopFrame.TryDecode(order.Encode(),true,out round),"unknown order");
        order.Action=CoopAction.Ledger;order.Value=100;
        Require(!CoopFrame.TryDecode(order.Encode(),true,out round) && CoopFrame.TryDecode(order.Encode(),false,out round),"no guest ledger");
        order.Action=CoopAction.Dawn;order.Data=null;order.Actor=108000;
        Require(!CoopFrame.TryDecode(order.Encode(),true,out round) && CoopFrame.TryDecode(order.Encode(),false,out round),"only host sets dawn");
        order.Action=CoopAction.Knockout;order.Value=0;
        Require(CoopFrame.TryDecode(order.Encode(),true,out round) && !CoopFrame.TryDecode(order.Encode(),false,out round),"guest knockout direction");
        order.Action=CoopAction.Cleared;
        Require(!CoopFrame.TryDecode(order.Encode(),true,out round) && CoopFrame.TryDecode(order.Encode(),false,out round),"clear ack direction");
        var world=new TeamFrame{Action=TeamAction.State,Session=1,Maps=9,Keys=2,Weather=1,WeatherUntil=234,
            Fire=2,Ambiance=1,FireAt=70,FireUntil=90,ColumnsUntil=88,Seed=.4f};
        TeamFrame copy;
        Require(TeamFrame.TryDecode(world.Encode(),false,out copy) && copy.SameWorld(world),"environment");
        world.FireAt=double.PositiveInfinity;
        Require(TeamFrame.TryDecode(world.Encode(),false,out copy) && copy.SameWorld(world),"inactive storm timer");
        world.FireAt=double.NaN;
        Require(!TeamFrame.TryDecode(world.Encode(),false,out copy),"bad firestorm timestamp");
        var gate=new CaptureGate();
        Require(gate.Reserve(12,1) && !gate.Reserve(12,1) && gate.Reserve(13,1),"contested item");
        var loss=new PoseWindow();
        loss.Record(uint.MaxValue-1);loss.Record(1);
        Require(loss.Missing==2,"two lost around wrap");
        loss.Record(0);loss.Record(0);loss.Record(uint.MaxValue);
        Require(loss.Missing==0 && loss.Samples==4,"reordered or duplicate pose");
        var a=new WorldFrame{Session=3,Region=0};
        var b=a;
        Require(WorldFrame.SamePose(a,b),"stationary pose");
        b.Flags=PoseFlags.Vacuuming;
        Require(!WorldFrame.SamePose(a,b),"vacuum feedback");
        b=a;b.Region=1;
        Require(!WorldFrame.SamePose(a,b),"region change");
        var window=new ReplicationWindow();
        var sample=new[]{new EntityState{Id=2,Species=1}};
        Require(window.Select(sample,1,0,0,false)==1 && !window.Delta,"first");
        float incumbent, newcomer;
        Require(window.TryRank(2,52*52,0,out incumbent) && !window.TryRank(3,52*52,0,out newcomer),"separate entry and exit radii");
        Require(!window.TryRank(2,56*56,0,out incumbent) && !window.TryRank(2,52*52,1,out incumbent),"no stale or cross-region retention");
        Require(window.TryRank(2,40*40,0,out incumbent) && window.TryRank(3,39*39,0,out newcomer) && incumbent < newcomer,"avoid capacity churn");
        Require(window.TryRank(3,8*8,0,out newcomer) && newcomer < incumbent,"nearby item wins");
        Require(window.Select(sample,1,.1f,0,false)==0 && window.Delta,"idle suppressed");
        sample[0].Expression=15;
        Require(window.Select(sample,1,.15f,0,false)==1 && window.Delta,"expression only");
        sample[0].HeldByYou=true;
        Require(window.Select(sample,1,.155f,0,false)==1 && window.Delta,"new holder");
        sample[0].ProduceScale=.375f;
        Require(window.Select(sample,1,.16f,0,false)==1 && window.Delta,"size-only change");
        EntityFrame sizes;
        Require(EntityFrame.TryDecode(EntityFrame.Encode(1,3,0,1,sample,0,1),out sizes) &&
            sizes.Records[0].ProduceScale==.375f && sizes.Records[0].HeldByYou && sizes.Records[0].Expression==15,
            "produce size and grip round trip");
        sample[0].Id=3;
        Require(window.Select(sample,1,.2f,0,false)==1 && !window.Delta,"replacement");
        Require(window.Select(sample,0,.3f,0,false)==0 && !window.Delta,"removal");
        EntityFrame invalid;
        Require(!EntityFrame.TryDecode(EntityFrame.Encode(1,2,0,1,sample,0,1,0,true,0,true),out invalid),"conflicting flags");
        var random=new Random(409);
        var peers=new[]{new Client(),new Client()};
        var state=new EntityState[EntityFrame.Capacity];
        var scratch=new EntityState[EntityFrame.Capacity];
        for(int i=0;i<state.Length;i++)state[i]=new EntityState{Id=i+2,Species=1,X=i};
        const int ticks=48000;
        var timer=Stopwatch.StartNew();
        for(int tick=0;tick<=ticks;tick++)
        {
            for(int i=0;i<24;i++)state[i].X=(tick%1000)*.02f+i;
            foreach(var peer in peers)
            {
                if(tick==ticks/2)peer.Restart();
                Array.Copy(state,scratch,state.Length);
                peer.Send(scratch,tick,tick%32==0 || tick==ticks,random);
                peer.Drain(tick);
            }
        }
        foreach(var peer in peers)
        {
            for(int t=ticks+1;t<ticks+16;t++)peer.Drain(t);
            peer.Verify(state);
        }
        Console.WriteLine("PASS 2 simulated clients, 60 min simulated, "+state.Length+" actors, 150-450ms one-way, 17% loss, reconnect. Payload {0}/{1} bytes, test runtime {2} ms",
            peers[0].Bytes+peers[1].Bytes,peers[0].RawBytes+peers[1].RawBytes,timer.ElapsedMilliseconds);
    }
}
