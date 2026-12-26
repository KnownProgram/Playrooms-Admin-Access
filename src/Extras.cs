using System;
using HarmonyLib;
using TwoPixels.Ball;
using TwoPixels.Room;
using TwoPixels.Services.Stats;
using TwoPixels.Services.Status;
using TwoPixels.BackroomCleaner.Twitch;
using U=UnityEngine.Object;

namespace PlayroomsTrainer;

// Hooks are installed on first use. Disabled hooks pass through game values.
// Never replace the underlying saveable attributes with boosted values.
internal static class PlayerMods
{
    const int HandLimit=1000000;
    internal static bool Stamina, Carry;
    internal static int Tenths=10;
    static StatusService player;
    static IntPtr statusPtr;
    static bool speedHook,carryHook,tankHook,fullHook;
    static long tankReads,handStats,tankStats,fullChecks;
    static BallService inventory;
    static float refreshAt;
    internal static string InventoryLine="Enter a room to see pickup limits";
    internal static void ReadLimits(float now,bool force=false){
        if(!force&&now<refreshAt)return;
        refreshAt=now+0.4f;
        try{
            if(inventory==null){
                foreach(var b in U.FindObjectsOfType<BallService>()){
                    if(b==null||!b.isActiveAndEnabled)continue;
                    inventory=b;
                    if(b._roomService!=null&&b._roomService.PlayerRoom!=null)break;
                }
            }
            InventoryLine=inventory==null?"No active ball service":
                $"Hand   {inventory.CarriedBalls:N0} / {inventory.CarryCapacity:N0}     Tank   {inventory.TankBalls:N0} / {inventory.TankCapacity:N0}";
        }catch(Exception e){
            InventoryLine="Inventory unavailable";inventory=null;
            Plugin.L.LogWarning("Pickup display: "+e.Message);
        }
    }
    static long speedReads,carryReads;
    internal static void Report(){
        Plugin.L.LogInfo($"Player | speed {Tenths/10f:0.0}x | adjusted reads {speedReads} | stamina {Stamina} | hand override {Carry} | capacity reads {carryReads}");
        Plugin.L.LogInfo($"Pickup | enabled {Carry} | attribute reads hand {handStats}, tank {tankStats} | tank getter {tankReads} | full checks changed {fullChecks}");
        foreach(var b in U.FindObjectsOfType<BallService>())
            if(b!=null)Plugin.L.LogInfo($"Pickup | hand {b.CarriedBalls}/{b.CarryCapacity} | tank {b.TankBalls}/{b.TankCapacity}");
        EnsurePlayer();
        var st=player.Status;
        Plugin.L.LogInfo($"Pickup | BallCarryLimit {st.GetAttributeValue(AttributeType.BallCarryLimit)} | HandVacCapacity {st.GetAttributeValue(AttributeType.HandVacCapacity)} | BallCollectLimit {st.GetAttributeValue(AttributeType.BallCollectLimit)}");
        Plugin.L.LogInfo($"Player | stamina {st.GetResourceValue(ResourceType.Stamina,ResourceValueType.ResourceValue)}/{st.GetResourceValue(ResourceType.Stamina,ResourceValueType.ResourceMaximumValue)} | movement {st.GetAttributeValue(AttributeType.MovementSpeed)} | sprint {st.GetAttributeValue(AttributeType.SprintSpeed)}");
    }
    internal static bool Active=>Stamina||Carry||Tenths!=10;

    static void EnsurePlayer(){
        if(player!=null&&player.IsInitialized&&player.Status!=null)return;
        player=null;
        foreach(var p in U.FindObjectsOfType<StatusService>()){
            if(p==null||!p.IsInitialized||p.Status==null)continue;
            if(player!=null)throw new InvalidOperationException("Multiple status services");
            player=p;
        }
        if(player==null)throw new InvalidOperationException("Player status unavailable");
    }
    static void Hook(Type host,string method,string handler){
        var original=AccessTools.Method(host,method);
        var patch=AccessTools.Method(typeof(PlayerMods),handler);
        if(original==null||patch==null)throw new MissingMethodException(host.Name,method);
        var harmony=new Harmony("addon.playrooms.trainer.player");
        harmony.Patch(original,postfix:new HarmonyMethod(patch));
        Plugin.L.LogInfo("Player hook installed: "+host.Name+"."+method);
    }
    static void EnsureAttributeHook(){
        EnsurePlayer();
        statusPtr=player.Status.Pointer;
        if(speedHook)return;
        Hook(typeof(Status),"GetAttributeValue",nameof(AdjustAttribute));
        speedHook=true;
    }
    internal static void SetSpeed(int speed){
        speed=Math.Clamp(speed,5,50);
        if(speed!=10)EnsureAttributeHook();
        Tenths=speed;speedReads=0;
    }
    static void AdjustAttribute(Status __instance,AttributeType __0,ref float __result){
        if(!Carry&&Tenths==10)return;
        if(__instance==null||__instance.Pointer!=statusPtr)return;
        if(Carry&&(__0==AttributeType.BallCarryLimit||__0==AttributeType.HandVacCapacity)){
            if(__0==AttributeType.BallCarryLimit)handStats++;else tankStats++;
            if(__result>=0&&__result<HandLimit)__result=HandLimit;
            return;
        }
        if(Tenths!=10&&(__0==AttributeType.MovementSpeed||__0==AttributeType.SprintSpeed)){
            speedReads++;__result*=Tenths/10f;
        }
    }
    static void Install(ref bool installed,Type host,string method,string handler){
        if(installed)return;
        try{Hook(host,method,handler);installed=true;}
        catch(Exception e){Plugin.L.LogWarning($"Pickup | {method} unavailable: {e}");}
    }
    internal static void SetCarry(bool value){
        if(value){
            EnsureAttributeHook();
            Install(ref carryHook,typeof(BallService),"get_CarryCapacity",nameof(ExpandHands));
            Install(ref tankHook,typeof(BallService),"get_TankCapacity",nameof(ExpandTank));
            Install(ref fullHook,typeof(TwoPixels.Player.HandVacuumBehaviour),"IsTankFull",nameof(CheckTank));
        }
        Carry=value;
        carryReads=tankReads=handStats=tankStats=fullChecks=0;
        refreshAt=0;inventory=null;
        RefreshInventory();
        try{Report();}catch(Exception e){Plugin.L.LogWarning("Pickup diagnostics: "+e.Message);}
    }
    static void RefreshInventory(){
        try{
            foreach(var hud in U.FindObjectsOfType<TwoPixels.UserInterfaces.HUD.BallInventoryHUD>())
                if(hud!=null&&hud.isActiveAndEnabled&&hud._ballService!=null)hud.RefreshFromService();
        }catch(Exception e){Plugin.L.LogWarning("Pickup HUD: "+e.Message);}
    }
    static void ExpandHands(ref int __result){
        if(!Carry)return;
        carryReads++;
        if(__result>=0&&__result<HandLimit)__result=HandLimit;
    }
    static void ExpandTank(ref int __result){
        if(!Carry)return;
        tankReads++;
        if(__result>=0&&__result<HandLimit)__result=HandLimit;
    }
    static void CheckTank(TwoPixels.Player.HandVacuumBehaviour __instance,ref bool __result){
        if(!Carry||!__result||__instance==null)return;
        var service=__instance._ballService;
        if(service!=null&&service.TankBalls<HandLimit){
            fullChecks++;__result=false;
        }
    }
    internal static void Tick(){
        if(!Stamina&&!Carry&&Tenths==10)return;
        EnsurePlayer();
        var status=player.Status;
        statusPtr=status.Pointer;
        if(!Stamina)return;
        float max=status.GetResourceValue(ResourceType.Stamina,ResourceValueType.ResourceMaximumValue);
        float current=status.GetResourceValue(ResourceType.Stamina,ResourceValueType.ResourceValue);
        if(!float.IsFinite(max)||!float.IsFinite(current)||max<=0)return;
        if(current<max-0.0001f){
            player.ApplyResourceChange(new ResourceChangeData{
                ResourceType=ResourceType.Stamina,
                ValueType=ResourceValueType.ResourceValue,
                ChangeAmount=max-current
            });
        }
    }
    internal static void Clear(){
        bool update=Carry;
        Stamina=Carry=false;Tenths=10;player=null;statusPtr=IntPtr.Zero;
        inventory=null;refreshAt=0;
        if(update)RefreshInventory();
    }
}

// One pending grant at most. Account changes, loading and failures disarm the timer.
internal sealed class Payments
{
    internal int Euros=10,Seconds=60;
    internal bool Auto,Pending;
    internal float Remaining;
    internal string Result="Ready";
    RoomObject origin;
    StatsLedger account;
    int before,requested;
    float wait;
    internal void Stop(string reason){
        Auto=Pending=false;Remaining=wait=0;origin=null;account=null;
        Result=reason;
    }
    internal void Start(RoomObject room,StatsLedger ledger,bool repeat){
        if(Pending)return;
        if(room==null||ledger==null||!ledger.IsInitialized){
            Stop("Enter a room with a loaded balance");return;
        }
        origin=room;account=ledger;Auto=repeat;Remaining=repeat?Seconds:0;
        if(repeat)Result="Waiting for first payment";
        else Give();
    }
    void Give(){
        before=account.CurrentBalance();
        requested=Euros;
        if(requested<1||requested>100000||before>int.MaxValue-requested*100){
            Stop("Amount or balance too high");return;
        }
        Pending=true;wait=0;
        string reply=TwitchEffects.GiveMoney(requested);
        Result="Checking balance...";
        Plugin.L.LogInfo($"Economy | requested EUR {requested} | game response: {reply}");
    }
    internal void Tick(RoomObject room,StatsLedger ledger,float dt){
        if(!Auto&&!Pending)return;
        if(room==null||origin==null||origin!=room||ledger==null||ledger!=account||!ledger.IsInitialized){
            Stop("Payment stopped: room or ledger changed");return;
        }
        if(Pending){
            long change=(long)ledger.CurrentBalance()-before;
            if(change>0){
                if(Auto&&change!=requested&&change!=100L*requested){
                    Plugin.L.LogWarning($"Economy | unexpected balance change {change}, timer disabled");
                    Stop("Unexpected balance change. Timer off.");return;
                }
                Pending=false;Remaining=Seconds;
                Result=$"Balance increased by {change:N0} raw units";
                Plugin.L.LogInfo($"Economy | EUR {requested} requested | {Result}");
            }else if((wait+=dt)>=3){
                Stop("No balance increase. Check log.");
                Plugin.L.LogWarning("Economy | payment unconfirmed, timer disabled");
            }
            return;
        }
        if(Auto&&(Remaining-=dt)<=0)Give();
    }
}
