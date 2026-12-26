using System;
using System.Collections.Generic;
using UnityEngine;
using TwoPixels.Ball;
using TwoPixels.Player;
using TwoPixels.Room;
using Swarm=TwoPixels.BackroomCleaner.SeasonalGingerbreadSwarm;
using U=UnityEngine.Object;

namespace PlayroomsTrainer;

// All actions run in Update on Unity's main thread. Do not change event flags,
// progression, or owned figures to request guests in a regular room.
internal sealed class RoomTools
{
    internal int Count=5;
    internal int Active;
    internal string Message="Ready";
    internal bool Busy=>called||pending||crew!=null;
    bool called,pending;
    Swarm swarm;
    RoomHelpers crew;
    RoomObject source;
    float started;
    int requested;
    bool seen;
    void Report(string s){
        Message=s;Plugin.L.LogInfo("Tools | "+s);
    }
    static Swarm Find(){
        Swarm found=null;
        foreach(var s in U.FindObjectsOfType<Swarm>()){
            if(s==null||!s.isActiveAndEnabled)continue;
            if(found!=null)throw new InvalidOperationException("Multiple active swarm controllers");
            found=s;
        }
        return found;
    }
    internal void Request(RoomObject room,bool seasonal){
        if(Busy)return;
        if(room==null||room.IsHidden){Report("Enter a playable room first");return;}
        requested=Math.Clamp(Count,1,100);
        if(!seasonal){
            source=room;
            crew=new RoomHelpers();
            crew.Start(room,requested);
            Active=crew.Active;
            Report("Regular room helpers started");
            return;
        }
        swarm=Find();
        if(swarm!=null&&(swarm.IsWorking||swarm.ActiveFigures>0)){
            Active=swarm.ActiveFigures;
            Report("Existing swarm active. Wait for it to finish.");return;
        }
        source=room;Active=0;seen=false;
        if(swarm==null){Report("No active event controller here");return;}
        pending=true;
        Report($"Preparing {requested} guest figures");
    }
    internal void Tick(RoomObject room,float now){
        if(!Busy)return;
        if(source==null||room==null||room!=source||room.IsHidden){End("Left room. Guests dismissed.");return;}
        if(crew!=null){
            string stop=crew.Tick(room);
            if(stop!=null){End(stop);return;}
            Active=crew.Active;Message=crew.Info;return;
        }
        if(swarm==null||!swarm.isActiveAndEnabled){End("Swarm controller unavailable");return;}
        if(pending){
            pending=false;
            if(swarm.IsWorking||swarm.ActiveFigures>0){End("Existing swarm active");return;}
            started=now;
            bool ok=swarm.CallGuests(requested);
            called=ok;
            if(!ok){End("Game declined guest call. Check log.");return;}
            Report($"Guest call accepted for {requested}");
        }
        Active=swarm.ActiveFigures;
        if(Active>0||swarm.IsWorking)seen=true;
        if(Active==0&&!swarm.IsWorking&&(seen||now-started>5)){
            called=false;
            End(seen?"Guest call finished":"No figures appeared. Check log.");
        }
    }
    internal void End(string reason){
        bool dismiss=called;
        called=pending=seen=false;
        try{
            if(dismiss&&swarm!=null)swarm.Dismiss();
        }catch(Exception e){Plugin.L.LogWarning("Guest dismissal: "+e);}
        finally{
            var old=crew;crew=null;
            try{old?.Clear();}catch(Exception ex){Plugin.L.LogWarning("Tools cleanup: "+ex);}
            swarm=null;source=null;Active=0;
        }
        Report(reason);
    }
    internal void Cancel(){
        if(Busy)End("Guests dismissed");
    }
    static void TryReset(string name,Func<bool> clear,List<string> cleared){
        try{
            if(clear())cleared.Add(name);
        }catch(Exception e){Plugin.L.LogWarning("Cooldown "+name+": "+e);}
    }
    internal void ResetTimers(){
        var cleared=new List<string>();
        TryReset("Pickup",()=>{
            bool changed=false;
            foreach(var bs in U.FindObjectsOfType<BallService>()){
                if(bs==null||!bs.IsCollectOnCooldown)continue;
                bs._nextCollectTime=0f;changed=true;
            }
            return changed;
        },cleared);
        TryReset("Swarm",()=>{
            var s=Find();
            if(s==null||!s.IsCoolingDown)return false;
            s._cooldownRemaining=0f;
            return true;
        },cleared);
        foreach(var p in U.FindObjectsOfType<PlayerBehaviourController>()){
            if(p==null||!p.isActiveAndEnabled||!p.BehavioursSetup||p.Behaviours==null)continue;
            var list=p.Behaviours;
            for(int i=0;i<list.Count;i++){
                var b=list[i];if(b==null)continue;
                TryReset("Scan",()=>{
                    var scanner=b.TryCast<ScannerBehaviour>();
                    if(scanner==null)return false;
                    var st=scanner.ScannerBehaviourState;
                    if(scanner._pulseCooldown<=0f&&(st==null||st.CooldownRemaining<=0f))return false;
                    scanner._pulseCooldown=0f;
                    if(st!=null)st.CooldownRemaining=0f;
                    return true;
                },cleared);
                TryReset("Climb",()=>{
                    var move=b.TryCast<MoveBehaviour>();
                    if(move==null||move._climbCooldown<=0f)return false;
                    move._climbCooldown=0f;return true;
                },cleared);
                TryReset("Slide",()=>{
                    var slide=b.TryCast<SlideBehaviour>();
                    if(slide==null||slide._reentryCooldown<=0f)return false;
                    slide._reentryCooldown=0f;return true;
                },cleared);
            }
        }
        Report(cleared.Count==0?"No active supported timers found":"Reset: "+string.Join(", ",cleared));
    }
}
