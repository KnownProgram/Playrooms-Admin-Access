using System;
using System.Collections.Generic;
using TwoPixels.Room;
using TwoPixels.Ball;
using TwoPixels.Services.Skill;
using UnityEngine;
using U=UnityEngine.Object;

namespace PlayroomsTrainer;

internal sealed class GameClock
{
    internal float Requested=1;
    float last=1;
    bool owns;
    internal void Select(float speed){
        float actual=Time.timeScale;
        if(actual<=0f||(!owns&&Math.Abs(actual-1)>0.001f)){
            throw new InvalidOperationException("Resume normal play first");
        }
        Time.timeScale=speed;
        last=Requested=speed;
        owns=speed!=1;
    }
    internal void Restore(){
        Requested=1;
        if(!owns)return;
        if(Time.timeScale==0)return;
        owns=false;
        if(Math.Abs(Time.timeScale-last)<0.001f)Time.timeScale=1;
    }
    internal void Observe(){
        if(!owns)return;
        float t=Time.timeScale;
        if(t==0)return;
        if(Requested==1){Restore();return;}
        if(Math.Abs(t-last)<0.001f)return;
        // Leave scripted slow motion and other game-controlled changes alone.
        owns=false;Requested=1;
    }
}

// Retain native save objects only while the same loaded game is in memory.
internal sealed class RoomRestart
{
    sealed class Entry {
        internal RoomObject Room;
        internal RoomSaveData Data;
        internal int Collected;
        internal readonly Dictionary<string,int> Pits=new();
    }
    sealed class Snapshot {
        internal RoomService Owner;
        internal IntPtr Profile;
        internal readonly List<Entry> Items=new();
        internal readonly Dictionary<string,int> Levels=new();
        internal int PitCount,Collected,Deposited;
    }
    Snapshot undo,preview;
    float expires;
    internal bool Restoring;
    internal bool Armed=>preview!=null;
    internal bool HasUndo=>undo!=null;
    internal string Summary="Preview before resetting. Back up your save first.";
    internal void Cancel(){
        preview=null;Restoring=false;
        Summary="Preview before resetting. Back up your save first.";
    }
    internal void Watch(RoomService owner,bool seasonal,float now){
        if(preview!=null&&(now>expires||owner!=preview.Owner||seasonal))Cancel();
        if(undo!=null&&(owner==null||owner!=undo.Owner||seasonal||!owner.IsInitialized))undo=null;
    }
    static void Check(bool ok,string message){
        if(!ok)throw new InvalidOperationException(message);
    }
    static SkillService Skills(){
        SkillService found=null;
        foreach(var s in U.FindObjectsOfType<SkillService>()){
            if(s==null||!s.IsInitialized||s.SaveData==null)continue;
            Check(found==null,"Multiple skill services loaded");
            found=s;
        }
        Check(found!=null,"Load a save with player skills first");
        return found;
    }
    static Dictionary<string,int> Levels(SkillService skills){
        var values=skills.SaveData.SkillLevels;
        Check(values!=null,"No skill data. Reset cancelled");
        var result=new Dictionary<string,int>();
        var it=values.GetEnumerator();
        while(it.MoveNext()){
            var pair=it.Current;
            result.Add(pair.Key,pair.Value);
        }
        Check(values.Count==result.Count,"Could not read all upgrade levels");
        return result;
    }
    static bool Same(Dictionary<string,int> a,Dictionary<string,int> b){
        if(a.Count!=b.Count)return false;
        foreach(var pair in a)if(!b.TryGetValue(pair.Key,out int v)||v!=pair.Value)return false;
        return true;
    }
    static Dictionary<string,int> PitCounts(RoomObject r){
        var counts=new Dictionary<string,int>();
        var pits=r.BallPits;
        if(pits==null)return counts;
        int n=pits.Cast<Il2CppSystem.Collections.Generic.IReadOnlyCollection<BallPit>>().Count;
        for(int i=0;i<n;i++){
            var p=pits[i];
            if(p==null)continue;
            Check(!p.IsSubmitPressActive&&p._dropsInFlight==0,"Wait for pit deposits to finish");
            counts.Add(p.BallPitId,p.BallAmount);
        }
        return counts;
    }
    static Snapshot Capture(RoomService owner){
        Check(owner!=null&&owner.IsInitialized&&!owner.LoadFailed&&owner.PlayerRoom!=null,"Enter a main-game room first");
        Check(!TwoPixels.BackroomCleaner.SeasonalEvent.IsEventRun,"Main game only");
        Check(Math.Abs(Time.timeScale-1)<0.001f,"Resume at normal game speed first");
        var balls=owner._ballService;
        Check(balls!=null&&balls.IsInitialized,"Ball service unavailable");
        Check(balls.CarriedBalls==0&&balls.TankBalls==0,"Empty hands and vacuum tank first");
        var skills=Skills();
        var snap=new Snapshot{Owner=owner,Profile=skills.SaveData.Pointer};
        foreach(var item in Levels(skills))snap.Levels.Add(item.Key,item.Value);
        var ids=new HashSet<string>();
        var allPits=new HashSet<string>();
        var rooms=owner.Rooms;
        Check(rooms!=null,"Rooms not available");
        foreach(var r in rooms){
            Check(r!=null,"Wait for all rooms to load");
            var pits=PitCounts(r);
            if(r.TotalBallCount<=0&&pits.Count==0)continue;
            Check(ids.Add(r.RoomId),"Duplicate room ID. Reset cancelled");
            var item=new Entry{Room=r,Collected=r.CollectedBallCount,Data=r.GetSaveData()};
            Check(item.Data!=null&&item.Data.RoomId==r.RoomId,"Room backup unavailable");
            if(pits.Count>0){
                var saved=item.Data.BallPitSaveData;
                Check(saved!=null&&saved.Length==pits.Count,"Incomplete pit backup");
                foreach(var sp in saved){
                    Check(sp!=null&&pits.TryGetValue(sp.BallPitId,out int v)&&v==sp.BallAmount,"Pit backup mismatch");
                    Check(allPits.Add(sp.BallPitId),"Duplicate pit ID. Reset cancelled");
                    item.Pits.Add(sp.BallPitId,sp.BallAmount);
                    snap.Deposited+=sp.BallAmount;
                }
            }
            snap.PitCount+=pits.Count;
            snap.Collected+=item.Collected;
            snap.Items.Add(item);
        }
        Check(snap.Items.Count>0,"No rooms available");
        foreach(var pit in U.FindObjectsOfType<BallPit>())
            if(pit!=null&&!allPits.Contains(pit.BallPitId))throw new InvalidOperationException("Unmapped pit. Reset cancelled");
        return snap;
    }
    static bool Matches(Snapshot a,Snapshot b,bool progress){
        if(a.Owner!=b.Owner||a.Profile!=b.Profile||a.Items.Count!=b.Items.Count||!Same(a.Levels,b.Levels))return false;
        for(int i=0;i<a.Items.Count;i++){
            var x=a.Items[i];var y=b.Items[i];
            if(x.Room!=y.Room||x.Pits.Count!=y.Pits.Count)return false;
            if(progress&&(x.Collected!=y.Collected||!Same(x.Pits,y.Pits)))return false;
            foreach(var id in x.Pits.Keys)if(!y.Pits.ContainsKey(id))return false;
        }
        return true;
    }
    internal void Preview(RoomService owner,bool restore,float now){
        Cancel();
        var snap=Capture(owner);
        if(restore)Check(undo!=null&&Matches(undo,snap,false),"Undo unavailable for this save or upgrades");
        Summary=$"{snap.Items.Count} rooms | {snap.PitCount} pits | {snap.Collected:N0} collected";
        Restoring=restore;expires=now+20;preview=snap;
        Plugin.L.LogInfo($"World | preview {Summary} | {snap.Deposited} in pits | {snap.Levels.Count} skill entries");
    }
    static void Verify(Entry e,bool restore){
        Check(e.Room.CollectedBallCount==(restore?e.Collected:0),"Room count mismatch: "+e.Room.RoomId);
        var live=PitCounts(e.Room);
        Check(live.Count==e.Pits.Count,"Pit count mismatch");
        foreach(var kv in e.Pits)
            Check(live.TryGetValue(kv.Key,out int v)&&v==(restore?kv.Value:0),"Pit amount mismatch: "+kv.Key);
    }
    internal string Confirm(RoomService owner,float now){
        var plan=preview;bool restore=Restoring;
        Cancel();
        Check(plan!=null&&now<=expires,"Preview expired");
        var before=Capture(owner);
        Check(Matches(plan,before,true),"Room or skill data changed. Preview again");
        if(restore)Check(undo!=null&&Matches(undo,before,false),"Undo expired");
        var desired=restore?undo:before;
        int touched=0;
        try{
            foreach(var e in desired.Items){
                touched++;
                if(restore)owner.RebuildRoom(e.Room,e.Data);
                else{
                    owner.ResetRoomToBake(e.Room);
                    // Some room rebuilds can leave independently initialized pits.
                    var pits=e.Room.BallPits;
                    if(pits!=null){
                        int n=pits.Cast<Il2CppSystem.Collections.Generic.IReadOnlyCollection<BallPit>>().Count;
                        for(int j=0;j<n;j++){
                            var p=pits[j];
                            if(p!=null&&p.BallAmount>0)p.Setup();
                        }
                    }
                }
                Verify(e,restore);
            }
            foreach(var entry in desired.Items)Verify(entry,restore);
            var skills=Skills();
            Check(skills.SaveData.Pointer==before.Profile&&Same(before.Levels,Levels(skills)),"Upgrade check failed");
        }catch(Exception error){
            Plugin.L.LogError("World | "+error);
            bool recovered=true;
            for(int i=touched-1;i>=0;i--){
                var e=before.Items[i];
                try{owner.RebuildRoom(e.Room,e.Data);Verify(e,true);}
                catch(Exception ex){recovered=false;Plugin.L.LogError("World rollback | "+ex);}
            }
            try{recovered&=Same(before.Levels,Levels(Skills()));}catch{recovered=false;}
            return recovered?"Stopped. Counts restored. See log.":"Rollback incomplete. Use save backup.";
        }
        undo=restore?null:before;
        return restore?"Room and pit counts restored":"Reset complete. Skill levels checked.";
    }
}
