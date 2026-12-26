using System;
using System.Collections.Generic;
using UnityEngine;
using TwoPixels.Ball;
using TwoPixels.Room;
using TwoPixels.Player;
using TwoPixels.BackroomCleaner;
using U=UnityEngine.Object;

namespace PlayroomsTrainer;

// Self-contained helpers for regular rooms. Never activate a seasonal profile.
internal sealed class RoomHelpers
{
    sealed class Helper {
        internal Transform body;
        internal BallSpot target;
        internal int id;
        internal float wait;
        internal Vector3 home;
    }
    readonly List<Helper> group=new();
    readonly List<Material> colors=new();
    readonly HashSet<int> reserved=new();
    readonly Queue<BallSpot> pool=new();
    Transform player;
    GameObject root,model;
    BallService balls;
    int wanted,cursor,delivered;
    float life;
    internal int Active=>group.Count;
    internal string Info=>balls==null?"Helpers active. No ball service in this room.":$"Room helpers: {Active}   |   Delivered: {delivered}";
    static float Distance2(Vector3 a,Vector3 b){
        float x=a.x-b.x,y=a.y-b.y,z=a.z-b.z;
        return x*x+y*y+z*z;
    }
    static GameObject Visual(){
        try{
            foreach(var def in Resources.FindObjectsOfTypeAll<SeasonalEventDefinition>()){
                if(def==null)continue;
                var visuals=def.GingerbreadVisuals;
                if(visuals==null)continue;
                foreach(var v in visuals)if(v!=null&&!v.scene.IsValid())return v;
            }
        }catch(Exception ex){Plugin.L.LogWarning("Tools | visual lookup: "+ex.Message);}
        return null;
    }
    Material Paint(Shader shader,float r,float g,float b){
        var m=new Material(shader);
        colors.Add(m);
        m.SetColor(m.HasProperty("_BaseColor")?"_BaseColor":"_Color",new Color(r,g,b,1));
        return m;
    }
    void Part(Material m,float x,float y,float z,float w,float h,float d,float angle=0){
        var go=GameObject.CreatePrimitive(PrimitiveType.Sphere);
        go.transform.SetParent(model.transform,false);
        var c=go.GetComponent<Collider>();
        if(c!=null)c.enabled=false;
        go.GetComponent<Renderer>().sharedMaterial=m;
        go.transform.localPosition=new Vector3(x,y,z);
        go.transform.localScale=new Vector3(w,h,d);
        if(angle!=0)go.transform.localRotation=Quaternion.Euler(0,0,angle);
    }
    void Cookie(){
        model=new GameObject("Iced gingerbread");
        model.transform.SetParent(root.transform,false);
        model.SetActive(false);
        var shader=Shader.Find("HDRP/Lit")??Shader.Find("Standard")??Shader.Find("Unlit/Color");
        if(shader==null)throw new InvalidOperationException("No compatible cookie shader");
        var dough=Paint(shader,.66f,.24f,.055f);
        var sugar=Paint(shader,1,.92f,.78f);
        var red=Paint(shader,.93f,.025f,.035f);
        var dark=Paint(shader,.028f,.008f,.003f);
        Part(dough,0,.275f,0,.25f,.30f,.105f);
        Part(dough,0,.505f,0,.285f,.27f,.12f);
        foreach(int side in new[]{-1,1}){
            Part(dough,side*.084f,.116f,0,.125f,.26f,.10f,side*24);
            Part(dough,side*.166f,.327f,0,.121f,.255f,.095f,side*65);
            Part(dark,side*.05f,.535f,.057f,.033f,.038f,.018f);
            Part(sugar,side*.195f,.314f,.001f,.123f,.027f,.099f,side*65);
            Part(sugar,side*.103f,.076f,.001f,.124f,.027f,.098f,side*24);
        }
        for(int i=-3;i<=3;i++)Part(sugar,.018f*i,.457f+.003f*i*i,.056f,.023f,.021f,.014f);
        Part(red,0,.32f,.055f,.046f,.046f,.022f);
        Part(red,0,.235f,.055f,.046f,.046f,.022f);
        Plugin.L.LogInfo("Tools | using built-in iced gingerbread");
    }
    void PrepareVisual(){
        var asset=Visual();
        if(asset!=null){
            try{
                // Keep the template inactive while disabling any gameplay components.
                var holder=new GameObject("Guest template");
                holder.transform.SetParent(root.transform,false);holder.SetActive(false);
                model=U.Instantiate<GameObject>(asset,holder.transform);
                model.SetActive(false);
                foreach(var m in model.GetComponentsInChildren<MonoBehaviour>(true))if(m!=null)m.enabled=false;
                foreach(var c in model.GetComponentsInChildren<Collider>(true))if(c!=null)c.enabled=false;
                foreach(var r in model.GetComponentsInChildren<Rigidbody>(true))if(r!=null)r.isKinematic=true;
                if(model.GetComponentsInChildren<Renderer>(true).Length>0){
                    Plugin.L.LogInfo("Tools | using loaded gingerbread visual "+asset.name);return;
                }
            }catch(Exception e){Plugin.L.LogWarning("Tools | visual unavailable: "+e.Message);}
        }
        Cookie();
    }
    internal void Start(RoomObject room,int count){
        wanted=count;
        foreach(var p in U.FindObjectsOfType<PlayerBehaviourController>()){
            if(p==null||!p.isActiveAndEnabled)continue;
            player=p.transform;break;
        }
        if(player==null&&Camera.main!=null)player=Camera.main.transform;
        if(player==null)throw new InvalidOperationException("No player transform");
        foreach(var b in U.FindObjectsOfType<BallService>()){
            if(b==null||b._roomService==null||b._roomService.PlayerRoom!=room)continue;
            balls=b;break;
        }
        if(balls==null)foreach(var b in U.FindObjectsOfType<Ball>()){
            if(b==null||b.IsPooled||b.Owner==null||b.Owner.Room!=room)continue;
            balls=b.GetBallService();if(balls!=null)break;
        }
        root=new GameObject("PlayroomsTrainer_RoomHelpers");
        PrepareVisual();
        Spawn();
        Plugin.L.LogInfo($"Tools | regular room {room.RoomId} | requested {wanted} | service {balls!=null}");
    }
    void Spawn(){
        int end=Math.Min(group.Count+4,wanted);
        while(group.Count<end){
            int i=group.Count;
            float angle=2.4f*i, radius=1.25f+.22f*MathF.Sqrt(i);
            var home=new Vector3(radius*MathF.Sin(angle),.08f,radius*MathF.Cos(angle));
            var t=U.Instantiate<GameObject>(model,root.transform).transform;
            var p=player.position;
            t.position=new Vector3(p.x+home.x,p.y+home.y,p.z+home.z);
            t.gameObject.SetActive(true);
            group.Add(new Helper{body=t,home=home});
        }
    }
    static bool Valid(BallSpot s,RoomObject room){
        if(s==null||s.Room!=room||s.IsCollected||room.IsSpotHidden(s.SpotIndex))return false;
        var b=s.Instance;
        return b==null||(!b.IsPooled&&b.Owner!=null&&b.Owner.Pointer==s.Pointer);
    }
    static Vector3 Point(BallSpot s){
        var b=s.Instance;
        return b==null?s.Position:b.transform.position;
    }
    void Scan(RoomObject room,Vector3 center){
        if(balls==null||pool.Count>=wanted*2||room.TotalBallCount<=room.CollectedBallCount)return;
        var spots=room.BallSpots;
        if(spots==null)return;
        int n=spots.Cast<Il2CppSystem.Collections.Generic.IReadOnlyCollection<BallSpot>>().Count;
        int budget=Math.Min(n,256);
        for(int i=0;i<budget&&pool.Count<wanted*2;i++){
            if(cursor>=n)cursor=0;
            var spot=spots[cursor++];
            if(spot==null||spot.IsCollected||reserved.Contains(spot.SpotIndex)||!Valid(spot,room))continue;
            var pos=Point(spot);
            if(Math.Abs(pos.y-center.y)>3||Distance2(pos,center)>144)continue;
            reserved.Add(spot.SpotIndex);pool.Enqueue(spot);
        }
    }
    void Release(Helper h){
        reserved.Remove(h.id);h.target=null;
    }
    bool Deliver(RoomObject room,BallSpot s){
        if(!Valid(s,room)||balls==null)return true;
        var b=s.Instance;
        bool ok;
        int before=room.CollectedBallCount;
        if(b==null){
            ok=balls.DeliverCountToPit(BallDepositChannel.Robot,s.ColorIndex);
            if(ok&&!s.IsCollected)s.CollectDormant();
        }else{
            if(!b.IsActive)b.Activate();
            if(!b.IsActive||!Valid(s,room)||s.Instance==null||s.Instance.Pointer!=b.Pointer)return true;
            ok=balls.DeliverBallToPit(b);
        }
        if(!ok||!s.IsCollected||room.CollectedBallCount!=before+1)return false;
        delivered++;return true;
    }
    internal string Tick(RoomObject room){
        if(player==null||root==null)return "Player unavailable. Helpers stopped.";
        float dt=Math.Clamp(Time.deltaTime,0f,.1f);
        if(dt<=0)return null;
        life+=dt;
        if(group.Count<wanted)Spawn();
        if(balls!=null&&balls._roomService!=null&&balls._roomService.PlayerRoom!=room)
            return "Room changed. Helpers stopped.";
        var center=player.position;
        Scan(room,center);
        int i=0;
        foreach(var h in group){
            i++;
            if(h.body==null)return "Helper removed. Call again.";
            h.wait-=dt;
            if(h.target!=null&&!Valid(h.target,room))Release(h);
            if(h.target==null&&h.wait<=0&&pool.Count>0){
                var s=pool.Dequeue();
                h.id=s.SpotIndex;
                if(Valid(s,room))h.target=s;else Release(h);
            }
            var goal=new Vector3(center.x+h.home.x,center.y+h.home.y,center.z+h.home.z);
            if(h.target!=null){
                var dest=Point(h.target);
                if(Distance2(dest,center)>196||Math.Abs(dest.y-center.y)>3)Release(h);
                else{goal=dest;goal.y-=.1f;}
            }
            var here=h.body.position;
            float dist=MathF.Sqrt(Distance2(goal,here));
            float k=dist<.001f?1:Math.Min(1,dt*5.5f/dist);
            float bob=.05f*Math.Abs(MathF.Sin(life*9+i));
            var next=new Vector3(here.x+(goal.x-here.x)*k,here.y+(goal.y+bob-here.y)*k,here.z+(goal.z-here.z)*k);
            h.body.position=next;
            h.body.rotation=Quaternion.Euler(0,MathF.Atan2(center.x-next.x,center.z-next.z)*57.29578f,6*MathF.Sin(life*7+i));
            if(h.target!=null&&dist<.4f){
                if(!Deliver(room,h.target))return "Delivery unconfirmed. Helpers stopped.";
                Release(h);h.wait=.45f;
            }
        }
        return null;
    }
    internal void Clear(){
        if(root!=null)U.Destroy(root);
        foreach(var c in colors)if(c!=null)U.Destroy(c);
        group.Clear();colors.Clear();pool.Clear();reserved.Clear();
        Plugin.L.LogInfo("Tools | regular helpers ended | deliveries "+delivered);
    }
}
