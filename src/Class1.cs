using System;
using System.IO;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Text.Json;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using UnityEngine;
using UnityEngine.InputSystem;
using TwoPixels.Room;
using Season=TwoPixels.BackroomCleaner.SeasonalEvent;
using Mall=TwoPixels.BackroomCleaner.SeasonalEventProgress;
using Drop=TwoPixels.BackroomCleaner.SeasonalEventDrop;
using TwoPixels.Ball;
using TwoPixels.Services.Stats;
using U = UnityEngine.Object;

namespace PlayroomsTrainer;
[BepInPlugin("addon.playrooms.trainer","Playrooms Trainer","2.6.8")]
public class Plugin : BasePlugin
{
    internal static ManualLogSource L;
    public override void Load(){
        L=Log;ViewLock.Install();
        AddComponent<TrainerBehaviour>();
        L.LogInfo("Trainer 2.6.8 ready. Insert menu, F4 stop.");
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    internal static extern bool MessageBeep(uint type);
}
public class Options {
    public int TextSize=22;
    public bool LargeTypeMigrated;
    public bool DesktopIcon=true;
    public int Speed=1000, X=30,Y=50, Alpha=100, Menu=0, Start=1, Info=3;
    public bool Adaptive=true, Overlay=true, Sound=false, Cents=false;
    public long Lifetime;
}
public partial class TrainerBehaviour : MonoBehaviour
{
    public TrainerBehaviour(IntPtr ptr):base(ptr){}
    static readonly string FileName=Path.Combine(Paths.ConfigPath,"PlayroomsTrainer-v2.json");
    static readonly JsonSerializerOptions Json=new(){IncludeFields=true,WriteIndented=true};
    static readonly string[] Keys={"Insert","F1","F2","F3","F6","F8","F12"};
    static readonly int[] Rates={250,500,1000,2000,3500,5000};
    Options o=new();
    readonly ComputerShortcut shortcut=new();
    RoomService service;
    RoomObject room,target,lastAuto;
    BallService pit;
    StatsLedger ledger;
    bool open,mini,autoRun,running,wasVisible,guiFailed,ready;
    CursorLockMode oldLock;
    float now,nextReport,nextPoll,nextScan,began,elapsed,noticeUntil,rate,peak,sample,nextSave;
    double credit;
    long lastPace;
    int previousSpeed;
    static long Stamp()=>System.Diagnostics.Stopwatch.GetTimestamp();
    int index,empty,mode,tab,completed,failed,day,prevEarn,prevSpent,page;
    long physical,dormant,lastCount,earned,spent;
    long Count=>physical+dormant;
    int? balance;
    string state="Ready",notice="",summary="Waiting for room data";
    readonly List<(string name,int n,int total)> rows=new();
    void Save(){
        try{
            File.WriteAllText(FileName+".tmp",JsonSerializer.Serialize(o,Json));
            File.Move(FileName+".tmp",FileName,true);
        }catch(Exception e){Plugin.L.LogWarning(e.Message);}
    }
    void Init(){
        ready=true;
        try{if(File.Exists(FileName)) o=JsonSerializer.Deserialize<Options>(File.ReadAllText(FileName),Json)??new();}
        catch(Exception e){Plugin.L.LogWarning(e.Message);}
        o.Speed=Math.Clamp(o.Speed,10,5000);
        if(!o.LargeTypeMigrated){
            if(o.TextSize==13)o.TextSize=22;
            o.LargeTypeMigrated=true;
        }
        if(o.TextSize!=0&&(o.TextSize<12||o.TextSize>24))o.TextSize=22;
        o.Alpha=o.Alpha==95?100:Math.Clamp(o.Alpha,40,100);
        if((uint)o.Menu>=Keys.Length||(uint)o.Start>=Keys.Length||(uint)o.Info>=Keys.Length||
            o.Menu==o.Start||o.Start==o.Info||o.Menu==o.Info){o.Menu=0;o.Start=1;o.Info=3;}
    }
    void Toggle(){
        if(!open){
            oldLock=Cursor.lockState;wasVisible=Cursor.visible;open=true;ViewLock.Held=true;guiFailed=false;
            Cursor.lockState=CursorLockMode.None;Cursor.visible=true;
        }else{
            shortcut.Release();CancelWorld();open=false;ViewLock.Held=false;Cursor.lockState=oldLock;Cursor.visible=wasVisible;Save();
        }
    }
    void OnDisable(){ResetExtras();if(open)Toggle();shortcut.Dispose();if(ready)Save();}
    void Tell(string s){
        state=notice=s;noticeUntil=now+4;Plugin.L.LogInfo(s);
    }
    void StopRun(string s,bool emergency=true){
        if(running) elapsed+=now-began;
        running=false;target=null;pit=null;rate=0;
        if(emergency)autoRun=false;
        Tell(s);Save();
    }
    RoomObject eventRoom;
    bool seasonal,sectionLocation,mallRun;
    int stage,sectionTotal,sectionDone,first=-1,runFirst,runSize,lastAutoFirst=-1;
    TwoPixels.BackroomCleaner.SeasonalEventSection currentSection;
    string sectionName="";
    static string SectionLabel(TwoPixels.BackroomCleaner.SeasonalEventSection section){
        string id=(section.SectionId??"").Trim();
        string title="";
        try{
            title=(section.Title??"").Trim();
            if(title==section.TitleKey||title.StartsWith("#")||title.Contains("No translation",StringComparison.OrdinalIgnoreCase))
                title="";
        }catch{title="";}
        return MallLabels.Format(title,id);
    }
    float nextSectionCount;
    float refreshEvent;
    bool wholeMall;
    readonly List<(int start,int size)> openRanges=new();
    string roomName=>seasonal?(wholeMall?"Christmas Mall":sectionName):Pretty(room.RoomId);
    int MallCount()=>wholeMall?Mall.OpenCollected(room):Mall.CountCollected(room,currentSection);
    void SelectScope(bool all){
        if(running){Tell("Press F4 before switching modes");return;}
        if(all==wholeMall)return;
        wholeMall=all;autoRun=false;refreshEvent=nextSectionCount=0;
        ResolveRoom();
        Tell(all?"All open sections selected. Press Start.":"Current section selected. Auto off.");
    }
    int totalNow=>seasonal?sectionTotal:room.TotalBallCount;
    int doneNow=>seasonal?sectionDone:room.CollectedBallCount;

    void ResolveRoom(){
        int previous=first;
        first=-1;
        currentSection=null;
        seasonal=Season.IsEventRun;
        sectionLocation=false;
        if(!seasonal){
            wholeMall=false;eventRoom=null;room=service==null?null:service.PlayerRoom;refreshEvent=0;return;
        }
        room=null;
        if(Season.Active==null){eventRoom=null;refreshEvent=0;return;}
        if(now>=refreshEvent){
            refreshEvent=now+0.5f;
            eventRoom=Mall.FindEventRoom();
        }
        if(wholeMall){
            if(eventRoom==null||eventRoom.IsHidden)return;
            if(service!=null&&service.PlayerRoom==eventRoom)room=eventRoom;
            else if(Drop.TryGetPlayerSection(out var located,out var part,out var zone)
                &&located==eventRoom&&part!=null&&Mall.IsOpen(part)){
                room=located;sectionLocation=true;
            }
            if(room!=null){
                sectionTotal=Mall.OpenBalls();
                if(now>=nextSectionCount){
                    sectionDone=Mall.OpenCollected(room);
                    nextSectionCount=now+0.5f;
                }
            }
            return;
        }
        // All mall sections share one RoomObject. Never infer a section from that object.
        if(eventRoom==null||eventRoom.IsHidden||
           !Drop.TryGetPlayerSection(out var current,out var section,out var area)||
           current!=eventRoom||section==null||!Mall.IsOpen(section))return;
        int start=section.FirstBall,size=Mall.ActiveCount(section);
        if(start<0||size<=0)return;
        room=current;sectionLocation=true;currentSection=section;
        first=start;sectionTotal=size;
        if(previous!=first||now>=nextSectionCount){
            sectionName=SectionLabel(section);
            sectionDone=Mall.CountCollected(room,section);
            nextSectionCount=now+0.5f;
        }
    }
    bool PrepareMall(){
        if(room==null||room!=Mall.FindEventRoom())return false;
        if(wholeMall){
            openRanges.Clear();
            var def=Season.Active;
            if(def==null||def.Sections==null)return false;
            stage=Mall.Stage;
            foreach(var part in def.Sections){
                if(part==null||!Mall.IsOpen(part))continue;
                int start=part.FirstBall,size=Mall.ActiveCount(part);
                if(start>=0&&size>0)openRanges.Add((start,size));
            }
            runSize=sectionTotal=Mall.OpenBalls();
            sectionDone=Mall.OpenCollected(room);
            Plugin.L.LogInfo($"Whole mall | stage {stage} | open sections {openRanges.Count} | {sectionDone}/{runSize}");
            return openRanges.Count>0&&runSize>0;
        }
        if(currentSection==null||first<0)return false;
        stage=Mall.Stage;
        runFirst=first;runSize=sectionTotal;
        sectionDone=Mall.CountCollected(room,currentSection);
        Plugin.L.LogInfo($"Mall stage {stage} | section {sectionName} | first {runFirst} | collected {sectionDone}/{runSize}");
        return runSize>0;
    }
    bool EligibleIndex(int spot){
        if(!wholeMall)return spot>=runFirst&&spot-runFirst<runSize;
        foreach(var range in openRanges)
            if(spot>=range.start&&spot-range.start<range.size)return true;
        return false;
    }

    void Begin(int kind=0){
        if(!running){refreshEvent=0;ResolveRoom();}
        if(running)return;
        if(seasonal){
            if(room==null){Tell("Enter an open mall section first");return;}
            if(!PrepareMall()){StopRun("No active mall section found");return;}
        }
        if(room==null||room.IsHidden||totalNow<=0){Tell("Enter a playable room first");return;}
        if(doneNow>=totalNow){Tell("Already complete");return;}
        pit=null;
        foreach(var b in U.FindObjectsOfType<Ball>()){
            if(b==null||b.IsPooled||b.Owner==null||b.Owner.Room!=room) continue;
            pit=b.GetBallService();if(pit!=null)break;
        }
        if(pit==null&&seasonal){
            // Dormant-only areas can have zero physical balls.
            foreach(var candidate in U.FindObjectsOfType<BallService>()){
                if(candidate==null||candidate._roomService==null)continue;
                var rs=candidate._roomService;
                if(rs.PlayerRoom!=room&&(!sectionLocation||rs!=service))continue;
                if(pit!=null&&candidate!=pit){StopRun("Multiple mall services found");return;}
                pit=candidate;
            }
        }
        if(pit==null){StopRun("No ball service in this room");return;}
        mallRun=seasonal;lastAutoFirst=first;target=lastAuto=room;running=true;mode=kind;
        index=empty=0;began=sample=now;lastCount=Count;lastPace=Stamp();previousSpeed=o.Speed;
        credit=0;nextSave=now+10;
        Tell("Delivering in "+roomName);
    }
    void Process(){
        if(mallRun&&seasonal){
            if(Mall.Stage!=stage){StopRun("Stage changed. Press Start when ready");return;}
            if(!wholeMall&&(currentSection==null||first!=runFirst||room!=target)){
                StopRun("Left mall section",false);
                lastAuto=null;lastAutoFirst=-1;
                return;
            }
            if(sectionTotal!=runSize){StopRun("Section size changed. Restart when ready");return;}
        }
        if(room==null||target==null||room!=target||room.IsHidden||pit==null){StopRun("Room changed or unavailable");return;}
        // Accumulate fractional deliveries every frame, including time spent in the last batch.
        if(seasonal!=mallRun){
            StopRun("Mall stage changed. Restart when ready");return;
        }
        long tick=Stamp();
        double hz=System.Diagnostics.Stopwatch.Frequency;
        double dt=Math.Clamp((tick-lastPace)/hz,0.0,0.10);
        lastPace=tick;
        if(previousSpeed!=o.Speed){previousSpeed=o.Speed;credit=0;}
        credit=Math.Min(o.Speed*0.1,credit+dt*o.Speed);
        int limit=mode==0?(int)credit:1;
        if(limit<1)return;
        // Increase adaptive budget when falling behind. Fixed mode has no time cutoff.
        double budgetMs=Math.Clamp(dt*350.0+Math.Max(0,credit/o.Speed-dt)*100.0,3.0,10.0);
        long deadline=tick+(long)(hz*budgetMs/1000.0);
        var spots=room.BallSpots;
        if(spots==null){StopRun("Room spots unavailable");return;}
        int n=spots.Cast<Il2CppSystem.Collections.Generic.IReadOnlyCollection<BallSpot>>().Count;
        if(n<=0){StopRun("No spots loaded");return;}
        int before=room.CollectedBallCount,done=0;
        if(mallRun){
            sectionDone=MallCount();
            if(sectionDone>=runSize){StopRun(roomName+" complete",false);return;}
            limit=Math.Min(limit,runSize-sectionDone);
        }
        for(int scan=0;scan<n&&done<limit&&empty<n;scan++){
            if(scan>=2048 || (o.Adaptive&&scan>0&&(scan&7)==0&&Stamp()>=deadline))break;
            if(index>=n)index=0;
            var s=spots[index++];empty++;
            if(s==null||s.IsCollected||s.Room!=target)continue;
            int id=s.SpotIndex;
            if((mallRun&&!EligibleIndex(id))||room.IsSpotHidden(id))continue;
            var b=s.Instance;
            bool ok, asleep=b==null;
            if(asleep){
                if(mode==1)continue;
                ok=pit.DeliverCountToPit(BallDepositChannel.Robot,s.ColorIndex);
                if(ok&&!s.IsCollected)s.CollectDormant();
            }else{
                if(mode==2||b.IsPooled)continue;
                var owner=b.Owner;
                if(owner==null||owner.Pointer!=s.Pointer)continue;
                if(!b.IsActive)b.Activate();
                if(!b.IsActive||b.IsPooled||s.IsCollected)continue;
                ok=pit.DeliverBallToPit(b);
            }
            if(!ok||!s.IsCollected){failed++;StopRun("Delivery unconfirmed. Check pit before retrying");return;}
            if(asleep)dormant++;else physical++;
            o.Lifetime++;done++;empty=0;
            if(!sectionLocation&&(service==null||service.PlayerRoom!=target)) {StopRun("Room changed");return;}
        }
        if(mode==0)credit-=done;
        int after=room.CollectedBallCount;
        if(after-before!=done){failed++;StopRun("Room count changed unexpectedly");return;}
        if(now-sample>=0.5f){
            rate=(Count-lastCount)/(now-sample);peak=Math.Max(peak,rate);
            if(now>=nextReport){
                Plugin.L.LogInfo($"Pacing target {o.Speed}/s | measured {rate:F0}/s | adaptive {o.Adaptive} | room {after}/{room.TotalBallCount}");
                nextReport=now+3;
            }
            sample=now;lastCount=Count;
        }
        if(mallRun){
            int updated=MallCount();
            if(done>0&&updated-sectionDone!=done){
                Plugin.L.LogWarning($"Mall count mismatch: {sectionDone} to {updated}, delivered {done}");
                sectionDone=updated;StopRun("Check mall progress before restarting");return;
            }
            sectionDone=updated;
        }
        if(doneNow>=totalNow){
            if(done>0)completed++;
            StopRun(roomName+" complete",false);
            if(o.Sound)try{Plugin.MessageBeep(0);}catch{}
        }else if(mode!=0&&done>0)StopRun("One ball delivered");
        else if(empty>=n)StopRun("No eligible balls remaining for this mode");
        else if(now>=nextSave){Save();nextSave=now+10;}
    }
    static string Pretty(string id)=> (id??"").Replace("Room_","").Replace("RoomWaitingArea","Waiting Area").Replace("Poolroom","Pool Room").Replace("Backroom","Back Room");
    void Poll(){
        nextPoll=now+1;
        try{
            if(ledger==null)foreach(var l in U.FindObjectsOfType<StatsLedger>())if(l!=null&&l.IsInitialized){ledger=l;day=int.MinValue;break;}
            balance=null;
            if(ledger!=null&&ledger.IsInitialized){
                balance=ledger.CurrentBalance();
                var d=ledger.Today();
                if(d!=null){
                    int today=ledger.CurrentDay,a=d.CashEarned,b=d.CashSpent;
                    if(day==today){
                        earned+=Math.Max(0L,(long)a-prevEarn);
                        spent+=Math.Max(0L,(long)b-prevSpent);
                    }
                    day=today;prevEarn=a;prevSpent=b;
                }
            }
        }catch(Exception e){if(ledger!=null)Plugin.L.LogWarning(e.Message);ledger=null;balance=null;}
        if(!open)return;
        rows.Clear();int sum=0,total=0;
        var names=new HashSet<string>();
        foreach(var r in U.FindObjectsOfType<RoomObject>()){
            if(r==null||r.TotalBallCount<=0||!names.Add(r.RoomId))continue;
            int a=r.CollectedBallCount,b=r.TotalBallCount;
            bool mall=seasonal&&r==eventRoom;
            if(mall){a=Mall.OpenCollected(r);b=Mall.OpenBalls();if(b<=0)continue;}
            rows.Add((mall?"Christmas Mall (open sections)":Pretty(r.RoomId),a,b));sum+=a;total+=b;
        }
        rows.Sort((a,b)=>string.CompareOrdinal(a.name,b.name));
        summary=$"Loaded rooms    {sum:N0} / {total:N0}    {(total>0?100.0*sum/total:0):0.0}%";
    }
    bool Press(int i){
        var k=Keyboard.current;
        return i switch{1=>k.f1Key.wasPressedThisFrame,2=>k.f2Key.wasPressedThisFrame,
            3=>k.f3Key.wasPressedThisFrame,4=>k.f6Key.wasPressedThisFrame,
            5=>k.f8Key.wasPressedThisFrame,6=>k.f12Key.wasPressedThisFrame,_=>k.insertKey.wasPressedThisFrame};
    }
    string Progress()=>room==null?(seasonal?"Enter a mall section":"No room"):$"{roomName}    {doneNow:N0} / {totalNow:N0}";
    string CompactProgress(){
        string text=Progress();
        return text.Length<=43?text+$"   {rate:N0}/s":text;
    }
    void Inspect(){
        Plugin.L.LogInfo($"Event run {seasonal} | player {service?.PlayerRoom?.RoomId} | event room {eventRoom?.RoomId} | resolved {room?.RoomId} | section {first} | count {sectionDone}/{sectionTotal}");
        if(seasonal&&room!=null&&!running)PrepareMall();
        if(room==null||room.BallSpots==null)return;
        var list=room.BallSpots;
        int n=list.Cast<Il2CppSystem.Collections.Generic.IReadOnlyCollection<BallSpot>>().Count;
        int hidden=0,idle=0,live=0,sleep=0,pool=0;
        for(int i=0;i<n;i++){
            var s=list[i];if(s==null||s.IsCollected)continue;
            if(room.IsSpotHidden(s.SpotIndex))hidden++;
            else if(s.Instance==null)sleep++;
            else if(s.Instance.IsPooled)pool++;
            else if(s.Instance.IsActive)live++;else idle++;
        }
        Plugin.L.LogInfo($"{Progress()} | hidden {hidden}, dormant {sleep}, active {live}, inactive {idle}, pooled {pool}");
    }
    readonly Payments pay=new();
    bool grantOnce;
    static readonly int[] MoveRates={5,10,15,20,30,50};
    static readonly int[] CashSteps={-1000,-100,-10,-1,1,10,100,1000};
    static readonly int[] Periods={1,5,10,30,60,300};
    void ResetExtras(){
        CancelWorld();clock.Restore();
        toolAction=0;tools.Cancel();
        grantOnce=false;pay.Stop("Payments off");PlayerMods.Clear();
    }
    void ResetAll(){
        ResetExtras();StopRun("Stopped. Player and game speed reset.");
    }
    void ExtraTick(){
        if(PlayerMods.Active){
            try{
                if(room==null&&service==null&&!seasonal)PlayerMods.Clear();
                else PlayerMods.Tick();
            }catch(Exception e){
                PlayerMods.Clear();Plugin.L.LogError("Player update: "+e);Tell("Player reset. Check log.");
            }
        }
        if(!grantOnce&&!pay.Auto&&!pay.Pending)return;
        try{
            if(grantOnce){
                grantOnce=false;pay.Start(room,ledger,false);
            }
            bool active=pay.Auto||pay.Pending;
            pay.Tick(room,ledger,Math.Clamp(Time.deltaTime,0f,0.5f));
            if(active&&!pay.Auto&&!pay.Pending){Tell(pay.Result);nextPoll=0;}
        }catch(Exception e){
            pay.Stop("Payments off. Check log.");
            Plugin.L.LogError("Economy: "+e);Tell(pay.Result);
        }
    }
    void PlayerTab(){
        if(Btn(16,132,219,"Infinite stamina   "+(PlayerMods.Stamina?"ON":"OFF"),PlayerMods.Stamina))
            PlayerMods.Stamina=!PlayerMods.Stamina;
        if(Btn(242,132,222,"Ignore pickup limit   "+(PlayerMods.Carry?"ON":"OFF"),PlayerMods.Carry))
            PlayerMods.SetCarry(!PlayerMods.Carry);
        PlayerMods.ReadLimits(now);
        Label(16,172,PlayerMods.InventoryLine);
        Label(16,206,$"Movement speed    {PlayerMods.Tenths/10f:0.0}x");
        for(int i=0;i<MoveRates.Length;i++){
            int v=MoveRates[i];
            if(Btn(16+i*75,234,71,$"{v/10f:0.0}x",PlayerMods.Tenths==v))PlayerMods.SetSpeed(v);
        }
        if(Btn(16,272,145,"- 0.1x"))PlayerMods.SetSpeed(PlayerMods.Tenths-1);
        if(Btn(167,272,145,"Normal  1x"))PlayerMods.SetSpeed(10);
        if(Btn(318,272,146,"+ 0.1x"))PlayerMods.SetSpeed(PlayerMods.Tenths+1);
        Label(16,320,"Empty hands and tank before disabling the override.");
        Label(16,348,"F4 stops delivery and payments and resets player controls.");
        if(Btn(16,383,219,"Log player diagnostics")){
            try{PlayerMods.Report();Tell("Player details sent to log");}
            catch(Exception e){Plugin.L.LogWarning(e);Tell("Player info unavailable. Check log.");}
        }
        if(Btn(242,383,222,"Reset player controls")){
            PlayerMods.Clear();Tell("Player controls reset");
        }
    }
    void EconomyTab(){
        Label(16,130,"Balance    "+(balance.HasValue?Money(balance.Value):"unavailable"));
        Label(16,157,$"Amount    EUR {pay.Euros:N0}      |      per payment");
        bool busy=pay.Auto||pay.Pending||grantOnce;
        for(int i=0;i<8;i++){
            int d=CashSteps[i];
            if(Btn(16+i*56,185,54,d.ToString("+0;-0"))&&!busy)
                pay.Euros=Math.Clamp(pay.Euros+d,1,100000);
        }
        Label(16,220,$"Interval    {pay.Seconds}s     "+(pay.Auto?" |   Next in "+Math.Ceiling(pay.Remaining)+"s":""));
        for(int i=0;i<6;i++){
            int sec=Periods[i];
            if(Btn(16+i*75,248,71,sec+"s",pay.Seconds==sec)&&!busy)pay.Seconds=sec;
        }
        if(Btn(16,285,145,"- 1 sec")&&!busy)pay.Seconds=Math.Max(1,pay.Seconds-1);
        if(Btn(167,285,145,"+ 1 sec")&&!busy)pay.Seconds=Math.Min(3600,pay.Seconds+1);
        if(Btn(318,285,146,"+ 60 sec")&&!busy)pay.Seconds=Math.Min(3600,pay.Seconds+60);
        if(Btn(16,324,219,busy?"Amount locked":"Give once")&&!busy)grantOnce=true;
        if(Btn(242,324,222,pay.Auto?"Stop payments":"Start timer",pay.Auto)){
            if(pay.Auto)pay.Stop("Payments off");
            else if(!busy)pay.Start(room,ledger,true);
        }
        Label(16,362,pay.Result);
        Label(16,390,"Payments affect your save. Stop the timer to edit values.");
    }
    readonly RoomTools tools=new();
    int toolAction;
    void ToolTick(){
        int action=toolAction;toolAction=0;
        try{
            if(action==3)tools.Cancel();else tools.Tick(room,now);
            if(action==1)tools.ResetTimers();
            if(action==2)tools.Request(room,seasonal);
            if(action!=0)Tell(tools.Message);
        }catch(Exception ex){
            Plugin.L.LogError("Tools | "+ex);
            if(action!=1)tools.End("Guest action unavailable. See log.");
            Tell("Tool failed. Check LogOutput.log.");
        }
    }
    void ToolsTab(){
        Label(16,131,seasonal?"GINGERBREAD    /    Mall guests":"GINGERBREAD    /    Room helpers");
        Label(16,159,$"Requested    {tools.Count}       Active    {tools.Active}     (trainer call)");
        int[] steps={-10,-1,1,10};
        for(int i=0;i<4;i++){
            int step=steps[i];
            if(Btn(16+i*113,188,109,step.ToString("+0;-0"))&&!tools.Busy)
                tools.Count=Math.Clamp(tools.Count+step,1,100);
        }
        int[] sizes={1,5,10,25,50,100};
        for(int i=0;i<sizes.Length;i++)
            if(Btn(16+i*75,224,71,sizes[i].ToString(),tools.Count==sizes[i])&&!tools.Busy)tools.Count=sizes[i];
        if(Btn(16,261,219,tools.Busy?"Call in progress":"Call gingerbread",!tools.Busy)&&!tools.Busy)toolAction=2;
        if(Btn(242,261,222,"Dismiss guests",false,true)&&tools.Busy)toolAction=3;
        Label(16,298,tools.Message);
        if(Btn(16,337,448,"Reset cooldowns now",true))toolAction=1;
        Label(16,377,"Pickup, scanner, climb, slide and gingerbread");
        Label(16,399,"One-time reset. Normal cooldowns return after use.");
    }
    readonly RoomRestart restart=new();
    readonly GameClock clock=new();
    readonly float[] worldRates={1f,1.25f,1.5f,2f,3f,4f};
    
    int worldAction;
    void CancelWorld(){
        worldAction=0;restart.Cancel();
    }
    bool WorldTick(){
        restart.Watch(service,seasonal,now);
        if(service==null||!service.IsInitialized)clock.Restore();else clock.Observe();
        if(!open||blackout||(tab!=7&&tab!=8)||mini){CancelWorld();return false;}
        int action=worldAction;worldAction=0;
        if(tab==7){restart.Cancel();if(action<10)return false;}
        if(tab==8&&action>=10)return false;
        if(action==0)return restart.Armed;
        try{
            if(action>=10){
                if(room==null)throw new InvalidOperationException("Enter a playable room first");
                clock.Select(worldRates[action-10]);
                Tell($"Game speed {clock.Requested:0.##}x");return true;
            }
            if(seasonal||room==null)throw new InvalidOperationException("Enter a normal room first");
            if(running||autoRun||tools.Busy||pay.Pending||pay.Auto||grantOnce||PlayerMods.Active||clock.Requested!=1)
                throw new InvalidOperationException("Press F4 before previewing");
            if(action==3){
                Tell(restart.Confirm(service,now));nextPoll=0;
            }else{
                restart.Preview(service,action==2,now);
                Tell("Review the preview. Confirm within 20s.");
            }
        }catch(Exception e){
            CancelWorld();Plugin.L.LogError("World | "+e);
            Tell(e is InvalidOperationException&&e.Message.Length<58?e.Message:"World action stopped. See log.");
        }
        return true;
    }
    void WorldPanel(){
        if(tab==7){
            Label(16,133,$"Game speed    {Time.timeScale:0.##}x");
            for(int i=0;i<worldRates.Length;i++){
                float v=worldRates[i];
                if(Btn(16+i*75,169,71,$"{v:0.##}x",clock.Requested==v))worldAction=10+i;
            }
            Label(16,223,"Changes the game clock and simulation speed.");
            Label(16,251,"Timed payments also follow game time.");
            Label(16,279,"For walking speed only, use Player.");
            if(Btn(16,355,448,"Return to normal speed"))worldAction=10;
            return;
        }
        Label(16,133,"Room reset    /    Back up your save first");
        Label(16,239,"ROOMS AND PITS    /    Main game only");
        if(seasonal){Label(16,275,"Return to the main game for room resets.");return;}
        Label(16,267,restart.Summary);
        if(restart.Armed){
            Label(16,296,restart.Restoring?"Replace current room progress with the prior snapshot?":"Refill registered rooms and empty their pits?");
            Label(16,322,"Skill levels will be checked. Autosaves may persist changes.");
            if(Btn(16,367,448,"Cancel"))CancelWorld();
            if(Btn(16,172,448,restart.Restoring?"Confirm undo":"Confirm room reset",false,true))worldAction=3;
        }else{
            Label(16,295,"Empty hands and tank, then press F4. No save wipe.");
            Label(16,322,"Undo is session-only. Back up your save separately.");
            if(Btn(16,367,218,"Preview reset"))worldAction=1;
            if(restart.HasUndo&&Btn(242,367,222,"Preview undo"))worldAction=2;
        }
    }
    public void Update(){
        try{
            if(!ready)Init();
            now=Time.unscaledTime;
            var k=Keyboard.current;
            if(k!=null&&k.f4Key.wasPressedThisFrame){ResetAll();return;}
            if(k!=null&&k.f11Key.wasPressedThisFrame)SwitchWindow(true);
            else if(k!=null&&Press(o.Menu))SwitchWindow(false);
            if(shortcut.Tick(now,o.DesktopIcon,open)&&!open)SwitchWindow(false);
            if(open&&blackout)ReadClock();
            if(open){Cursor.lockState=CursorLockMode.None;Cursor.visible=true;}
            if(service==null&&now>=nextScan){
                nextScan=now+1;
                foreach(var s in U.FindObjectsOfType<RoomService>())
                    if(s!=null&&s.PlayerRoom!=null){service=s;break;}
            }
            ResolveRoom();
            if(WorldTick())return;
            if(now>=nextPoll)Poll();
            ExtraTick();
            ToolTick();
            if(k!=null){
                if(Press(o.Info)){Plugin.L.LogInfo(Progress());notice=Progress();noticeUntil=now+3;}
                if(Press(o.Start))Begin();
                if(k.f5Key.wasPressedThisFrame||k.f7Key.wasPressedThisFrame)Inspect();
                if(k.f9Key.wasPressedThisFrame)Begin(1);
                if(k.f10Key.wasPressedThisFrame)Begin(2);
            }
            if(autoRun&&!wholeMall&&!running){
                if(seasonal&&first<0){lastAuto=null;lastAutoFirst=-1;}
                if(room!=null&&!room.IsHidden&&(room!=lastAuto||first!=lastAutoFirst)){
                    lastAuto=room;lastAutoFirst=first;
                    if(doneNow<totalNow)Begin();
                }
            }
            if(running)Process();
        }catch(Exception ex){failed++;ResetExtras();StopRun("Stopped on error. See log");Plugin.L.LogError(ex);}
    }
    string Money(long v)=>o.Cents?(v/100m).ToString("N2")+" EUR":v.ToString("N0")+" units";
    static string Clock(float f)=>TimeSpan.FromSeconds(Math.Max(0,f)).ToString(@"hh\:mm\:ss");
    void Draw(){
        if(open&&blackout){BlackoutWindow();return;}
        int rail=open&&!mini?128:0;
        int height=open?(mini?110:505):77;
        Fit(480+rail,height);
        x=Math.Clamp(o.X,0,Math.Max(0,Screen.width-W(480+rail)))+W(rail);
        y=Math.Clamp(o.Y,0,Math.Max(0,Screen.height-H(height)));
        if(!open){
            if(pay.Auto){Frame(0,44,480,33,true);Label(12,48,$"EUR {pay.Euros:N0} every {pay.Seconds}s   |   F4 stops all");}
            if(now<noticeUntil||(o.Overlay&&running)){
                Frame(0,0,480,39,true);Label(12,7,now<noticeUntil?notice:CompactProgress());
            }
            return;
        }
        Frame(-rail,0,480+rail,mini?110:505);
        Title(-rail,480+rail,"trainer.exe   /   "+(running?"Collecting":"Ready")+(pay.Auto?"   |   Pay on":""));
        if(Btn(384,7,38,mini?"+":"-")){CancelWorld();mini=!mini;return;}
        if(Btn(427,7,37,"X")){Toggle();return;}
        Label(16,42,CompactProgress());
        if(mini){if(Btn(16,72,448,running?"Stop  [F4]":"Start",!running,running)){if(running)ResetAll();else Begin();}return;}
        Bar(69,room==null?0:doneNow,room==null?1:totalNow);
        Frame(-119,48,123,373,true);
        for(int i=0;i<pages.Length;i++){
            if(Btn(-114,54+i*36,113,pages[i],tab==i)&&tab!=i){CancelWorld();tab=i;}
        }
        if(Btn(-114,384,113,"Blackout  F11")){SwitchWindow(true);return;}
        Frame(10,88,460,337,true);
        if(!plain)Fill(13,91,454,30,Face);
        Text(17,95,446,pages[tab],Ink,false,true);
        Frame(-119,428,589,29,true);
        Text(-112,431,112,"v2.6.8",Ink);
        if(tab==0){
            Label(16,136,$"Target  {o.Speed:N0}/s    |    Live  {rate:N0}/s    |    {(o.Adaptive?"Adaptive":"Fixed")} pacing");
            for(int i=0;i<6;i++)if(Btn(16+i%3*151,167+i/3*35,146,Rates[i].ToString("N0"),o.Speed==Rates[i]))o.Speed=Rates[i];
            int[] delta={-100,-10,10,100};
            for(int i=0;i<4;i++)if(Btn(16+i*113,243,109,delta[i].ToString("+0;-0")))o.Speed=Math.Clamp(o.Speed+delta[i],10,5000);
            if(Btn(16,285,219,"Adaptive   "+(o.Adaptive?"ON":"OFF"),o.Adaptive))o.Adaptive=!o.Adaptive;
            if(wholeMall)Label(250,287,"Manual start only");
            else if(Btn(242,285,222,"Auto on entry   "+(autoRun?"ON":"OFF"),autoRun)){
                autoRun=!autoRun;lastAuto=room;lastAutoFirst=first;
            }
            int left=room==null?0:Math.Max(0,totalNow-doneNow);
            Label(16,332,$"Remaining    {left:N0}        ETA    "+(rate>0?Clock(left/rate):"--"));
            Label(16,364,"Balance    "+(balance.HasValue?Money(balance.Value):"unavailable"));
            if(seasonal){
                if(Btn(16,391,219,(wholeMall?"":"[X] ")+"Current section",!wholeMall))SelectScope(false);
                if(Btn(242,391,222,(wholeMall?"[X] ":"")+"Whole mall",wholeMall))SelectScope(true);
            }else Label(16,393,"Auto starts in the next unfinished room. F4 clears auto.");
        }else if(tab==7||tab==8){
            WorldPanel();
        }else if(tab==1){
            Label(16,132,summary);
            if(page*6>=rows.Count)page=0;
            for(int i=0;i<6&&page*6+i<rows.Count;i++){
                var r=rows[page*6+i];Label(16,163+38*i,$"{r.name}    {r.n:N0} / {r.total:N0}    {100.0*r.n/r.total:0.0}%");
                Bar(186+38*i,r.n,r.total);
            }
            if(rows.Count>6&&Btn(16,394,158,"Next page"))page=(page+1)%((rows.Count+5)/6);

        }else if(tab==2){
            float duration=elapsed+(running?now-began:0);
            Label(16,134,$"Session   {Count:N0}      Lifetime   {o.Lifetime:N0}      Cleared   {completed}");
            Label(16,166,$"Physical   {physical:N0}     Dormant   {dormant:N0}     Failures   {failed}");
            Label(16,198,$"Active time   {Clock(duration)}       Peak   {peak:N0}/s");
            Label(16,230,$"Average   {Count/Math.Max(0.001f,duration):N0}/s       Live   {rate:N0}/s");
            Label(16,262,"Balance   "+(balance.HasValue?Money(balance.Value):"unavailable"));
            Label(16,294,"Observed earnings   "+Money(earned)+"    Spent   "+Money(spent));
            Label(16,326,"All sources since launch. Ledger sampled once per second.");
            if(!running&&Btn(16,373,448,"Reset session statistics")){
                physical=dormant=earned=spent=0;completed=failed=0;elapsed=peak=0;day=int.MinValue;
            }
        }else if(tab==4||tab==5||tab==6){
            try{
                if(tab==4)PlayerTab();else if(tab==5)EconomyTab();else ToolsTab();
            }catch(Exception e){
                ResetExtras();tab=0;Tell("Option unavailable. Check log.");
                Plugin.L.LogError("Trainer option: "+e);
            }
        }else{
            if(Btn(16,135,219,"Closed HUD   "+(o.Overlay?"ON":"OFF"),o.Overlay))o.Overlay=!o.Overlay;
            if(Btn(242,135,222,"Sound   "+(o.Sound?"ON":"OFF"),o.Sound))o.Sound=!o.Sound;
            if(Btn(16,174,219,"Panel opacity   "+o.Alpha+"%"))o.Alpha=o.Alpha>=100?40:Math.Min(100,o.Alpha+10);
            if(Btn(242,174,222,o.Cents?"Display as cents / 100":"Display raw units"))o.Cents=!o.Cents;
            Label(16,214,"Click to change keys. F4 always stops.");
            if(Btn(16,245,145,"Menu   "+Keys[o.Menu]))Cycle(ref o.Menu);
            if(Btn(167,245,145,"Start   "+Keys[o.Start]))Cycle(ref o.Start);
            if(Btn(318,245,146,"Info   "+Keys[o.Info]))Cycle(ref o.Info);
            Label(16,284,"Move panel");
            if(Btn(242,280,222,"Desktop icon   "+(o.DesktopIcon?"ON":"OFF"),o.DesktopIcon)){
                o.DesktopIcon=!o.DesktopIcon;Save();
            }
            if(Btn(16,315,86,"Left"))o.X=Math.Max(0,x-W(128)-40);
            if(Btn(106,315,86,"Right"))o.X=x-W(128)+40;
            if(Btn(196,315,86,"Up"))o.Y=Math.Max(0,y-40);
            if(Btn(286,315,86,"Down"))o.Y=y+40;
            if(Btn(376,315,88,"Reset")){o.X=30;o.Y=50;}
            if(Btn(16,367,219,"Save settings"))Save();
            if(Btn(242,367,222,"Font   "+(o.TextSize==0?"Original":o.TextSize+" px"))){
                o.TextSize=o.TextSize==0?13:o.TextSize<16?16:o.TextSize>=24?0:Math.Min(24,o.TextSize+2);
                fontOff=false;Save();
            }
        }
        Label(16,428,state);
        if(!restart.Armed&&tab!=8&&Btn(16,463,219,"Collect   ["+Keys[o.Start]+"]",true))Begin();
        if(Btn(242,463,222,"Stop + reset [F4]",false,true))ResetAll();
    }
    void Cycle(ref int key){
        int v=key;
        do{v=(v+1)%Keys.Length;}while(v==o.Menu||v==o.Start||v==o.Info);
        key=v;Save();
    }
    public void OnGUI(){
        if(!ready||guiFailed||(!open&&!pay.Auto&&now>=noticeUntil&&(!running||!o.Overlay)))return;
        try{Draw();}
        catch(Exception e){
            if(!plain){plain=true;Plugin.L.LogWarning("HUD | Classic drawing unavailable. Using basic controls. "+e);return;}
            guiFailed=true;
            if(open)Toggle();
            ResetExtras();StopRun("Menu error. Press menu key to retry");Plugin.L.LogError(e);
        }
    }
}

// Keep display names independent of the ball ranges used for delivery.
internal static class MallLabels
{
    public static string Format(string title,string id)
    {
        string name=Regex.Replace(title,@"<[^>]+>", "").Trim();
        bool key=Regex.IsMatch(name,@"^[\w-]+(?:[.:/][\w-]+)+$");
        bool internalName=name.Length==0||key||name==id||name.Contains('_')||
            Regex.IsMatch(name,@"^(ChristmasMall|Mall|Section|Area|Room)(?=[A-Z0-9])");
        if(internalName){
            if(name.Length==0||key)name=id;
            name=Regex.Replace(name,@"[_./:\-]+"," ");
            name=Regex.Replace(name,@"(?<=[\p{Ll}\d])(?=\p{Lu})|(?<=\p{Lu})(?=\p{Lu}\p{Ll})|(?<=\p{L})(?=\d)"," ");
        }
        name=Regex.Replace(name,@"\s+"," ").Trim();
        // Strip internal prefixes only from identifiers. Keep actual store names.
        if(internalName)
            name=Regex.Replace(name,@"^(?:(?:christmas mall|christmasmall|mall|seasonal event|seasonal|event|room|area|section)\s+)+","",RegexOptions.IgnoreCase);
        if(name.Length==0)return "Mall Section";
        if(Regex.IsMatch(name,@"^\d+$"))return "Section "+name;
        if(name==name.ToUpperInvariant()||name==name.ToLowerInvariant()){
            // Avoid compiler-generated nullable annotations on a MatchEvaluator lambda.
            var result=new System.Text.StringBuilder(name.Length);
            int offset=0;
            for(var match=Regex.Match(name,@"\p{L}+");match.Success;match=match.NextMatch()){
                result.Append(name,offset,match.Index-offset);
                string word=match.Value;
                if(word=="VIP"||word=="ATM"||word=="VR"||word=="TV")
                    result.Append(word);
                else
                    result.Append(char.ToUpperInvariant(word[0])).Append(word.Substring(1).ToLowerInvariant());
                offset=match.Index+match.Length;
            }
            name=result.Append(name,offset,name.Length-offset).ToString();
        }
        return name;
    }
}
