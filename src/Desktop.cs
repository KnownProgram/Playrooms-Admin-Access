using System;
using UnityEngine;
using HarmonyLib;
using TwoPixels.DayTime;

namespace PlayroomsTrainer;

internal static class ViewLock {
    internal static bool Held;
    internal static bool AllowLook()=>!Held;
    internal static void Install(){
        try{
            var method=AccessTools.Method(typeof(TwoPixels.Player.LookBehaviour),"Look",Type.EmptyTypes);
            if(method==null)throw new MissingMethodException("LookBehaviour.Look");
            new Harmony("addon.playrooms.trainer.view").Patch(method,
                prefix:new HarmonyMethod(typeof(ViewLock),nameof(AllowLook)));
            Plugin.L.LogInfo("View lock installed");
        }catch(Exception ex){Plugin.L.LogWarning("View lock unavailable: "+ex);}
    }
}

public partial class TrainerBehaviour {
    bool blackout,plain;
    DayTimeService sun;
    float nextClock;
    string phase="Waiting for a room";
    static readonly string[] pages={"Collect","Rooms","Statistics","Settings","Player","Economy","Tools","Game Speed","Room Reset"};
    static readonly Color Accent=new(.025f,.045f,.62f,1),Dark=new(.32f,.32f,.32f,1),
        Face=new(.86f,.86f,.85f,1),Paper=new(.98f,.98f,.96f,1),Ink=new(.07f,.07f,.07f,1),
        White=new(1,1,1,1),Red=new(.55f,.06f,.04f,1);
    int x,y;
    float sx=1f,sy=1f;
    int W(int n)=>(int)Math.Round(n*sx,MidpointRounding.AwayFromZero);
    int H(int n)=>(int)Math.Round(n*sy,MidpointRounding.AwayFromZero);
    void Fit(int width,int height){
        float k=Math.Clamp((o.TextSize-13)/9f,0f,1f);
        sx=Math.Min(1f+0.43f*k,(float)Screen.width/width);
        sy=Math.Min(1f+0.22f*k,(float)Screen.height/height);
    }
    Rect R(int a,int b,int w,int h)=>new Rect(x+W(a),y+H(b),
        Math.Max(1,W(a+w)-W(a)),Math.Max(1,H(b+h)-H(b)));
    // Only use styles owned by this plugin. Never modify the game's shared skin.
    GUIStyle flatStyle,captionStyle;
    int paintRoute,inkRoute;
    bool loggedPaint,loggedInk;
    Texture2D pixel;
    Texture2D Pixel(){
        if(pixel!=null)return pixel;
        try{pixel=Texture2D.whiteTexture;}
        catch(Exception e){Plugin.L.LogWarning("HUD | Built-in texture unavailable | "+e.Message);}
        if(pixel==null){
            var t=new Texture2D(1,1,TextureFormat.RGBA32,false);
            t.SetPixel(0,0,White);
            t.Apply(false,false);
            pixel=t;
        }
        flatStyle=null;
        return pixel;
    }
    void Solid(Rect r,Color c){
        if(flatStyle==null||pixel==null){
            var style=new GUIStyle();
            style.normal.background=Pixel();
            flatStyle=style;
        }
        var old=GUI.backgroundColor;
        try{GUI.backgroundColor=c;GUI.Box(r,"",flatStyle);}
        finally{GUI.backgroundColor=old;}
    }
    void Blit(Rect r,Color c,bool uv){
        var old=GUI.color;
        try{
            GUI.color=c;
            if(uv)GUI.DrawTextureWithTexCoords(r,Pixel(),new Rect(0,0,1,1));
            else GUI.DrawTexture(r,Pixel());
        }finally{GUI.color=old;}
    }
    void Fill(int a,int b,int w,int h,Color c){
        if(w<=0||h<=0||plain)return;
        var rect=R(a,b,w,h);
        c.a*=o.Alpha/100f;
        while(paintRoute<3){
            try{
                if(paintRoute==0)Solid(rect,c);
                else Blit(rect,c,paintRoute==1);
                if(!loggedPaint){loggedPaint=true;Plugin.L.LogInfo("HUD | Surface ready | "+surfaceNames[paintRoute]);}
                return;
            }catch(Exception ex){
                Plugin.L.LogWarning("HUD | Failed | "+surfaceNames[paintRoute]+" | "+ex);
                paintRoute++;loggedPaint=false;
            }
        }
        throw new NotSupportedException("No classic surface available");
    }
    static readonly string[] surfaceNames={"Flat box","UV texture","Simple texture"};
    void Frame(int a,int b,int w,int h,bool inset=false){
        if(plain){GUI.Box(R(a,b,w,h),"");return;}
        var top=inset?Dark:White;
        var bottom=inset?White:Ink;
        Fill(a,b,w-1,1,top);Fill(a,b+1,1,h-2,top);
        Fill(a,b+h-1,w,1,bottom);Fill(a+w-1,b,1,h-1,bottom);
        Fill(a+1,b+1,w-3,1,inset?Ink:Face);
        Fill(a+1,b+2,1,h-4,inset?Ink:Face);
        Fill(a+1,b+h-2,w-2,1,inset?Face:Dark);
        Fill(a+w-2,b+1,1,h-3,inset?Face:Dark);
        Fill(a+2,b+2,w-4,h-4,inset?Paper:Face);
    }
    void StyledLabel(Rect r,string s,Color c){
        if(captionStyle==null)captionStyle=new GUIStyle(GUI.skin.label);
        captionStyle.normal.textColor=c;
        GUI.Label(r,s,captionStyle);
    }
    GUIStyle customLabel;
    bool fontOff;
    void FontLabel(Rect rect,string s,Color c,bool centered,bool heading){
        var selected=Typeface.Current(now);
        if(customLabel==null){
            var style=new GUIStyle(GUI.skin.label);
            try{style.wordWrap=false;}catch{}
            customLabel=style;
        }
        if(selected!=null)customLabel.font=selected;
        customLabel.normal.textColor=c;
        customLabel.alignment=centered?TextAnchor.MiddleCenter:TextAnchor.MiddleLeft;
        try{customLabel.fontStyle=heading?FontStyle.Bold:FontStyle.Normal;}catch{}
        int size=Math.Min(o.TextSize,(int)rect.height-3);
        if(s.Length>0)size=Math.Min(size,Math.Max(10,(int)((rect.width-5)/(0.58f*s.Length))));
        customLabel.fontSize=size;
        GUI.Label(rect,s,customLabel);
    }
    void Text(int a,int b,int w,string s,Color c,bool centered=false,bool heading=false){
        var rect=R(a,b,w,23);
        if(plain){GUI.Label(rect,s);return;}
        if(!fontOff&&o.TextSize!=0){
            try{FontLabel(rect,s??"",c,centered,heading);return;}
            catch(Exception e){fontOff=true;Plugin.L.LogWarning("HUD font | Original style restored | "+e);}
        }
        if(centered)rect=R(a+Math.Max(0,(w-(s??"").Length*7)/2),b,w,23);
        while(inkRoute<3){
            try{
                if(inkRoute==0)StyledLabel(rect,s,c);
                else if(inkRoute==1){
                    var old=GUI.contentColor;
                    try{GUI.contentColor=c;GUI.Label(rect,s);}finally{GUI.contentColor=old;}
                }else{
                    var old=GUI.color;
                    try{GUI.color=c;GUI.Label(rect,s);}finally{GUI.color=old;}
                }
                if(!loggedInk){loggedInk=true;Plugin.L.LogInfo("HUD | Text ready | "+inkRoute);}
                return;
            }catch(Exception ex){
                Plugin.L.LogWarning("HUD | Text failed | "+inkRoute+" | "+ex);
                inkRoute++;loggedInk=false;
            }
        }
        throw new NotSupportedException("No readable text route");
    }
    void Label(int a,int b,string s)=>Text(a,b,474-a,s,Ink);
    bool Btn(int a,int b,int w,string s,bool active=false,bool danger=false){
        bool hit=GUI.Button(R(a,b,w,29),plain?(active?"* ":"")+s:"");
        if(!plain){
            Frame(a,b,w,29,active);
            if(active)Fill(a+2,b+2,w-4,25,Accent);
            Text(a+2,b+3,w-4,s,active?White:danger?Red:Ink,true,false);
        }
        return hit;
    }
    void Bar(int top,int value,int max){
        Frame(16,top,448,10,true);
        int w=(int)(444*Math.Clamp((double)value/Math.Max(1,max),0,1));
        if(w>0){if(plain)GUI.Box(R(18,top+2,w,6),"");else Fill(18,top+2,w,6,Accent);}
    }
    void Title(int left,int width,string caption){
        if(!plain){
            Fill(left+4,4,width-8,35,Accent);
            var gold=new Color(1,.86f,.04f,1);
            Fill(left+17,11,3,3,gold);Fill(left+16,14,5,4,gold);
            Fill(left+9,18,19,2,gold);Fill(left+11,20,15,2,gold);
            Fill(left+13,22,11,4,gold);Fill(left+12,26,5,2,gold);
            Fill(left+20,26,5,2,gold);Fill(left+12,28,2,2,gold);
            Fill(left+23,28,2,2,gold);
        }
        Text(left+32,10,width-125,caption,White,false,true);
    }
    void SwitchWindow(bool time){
        CancelWorld();
        if(open&&blackout==time){Toggle();return;}
        blackout=time;mini=false;
        if(!open)Toggle();
        nextPoll=nextClock=0;
    }
    void ReadClock(){
        if(now<nextClock)return;
        nextClock=now+.3f;
        if(sun==null||!sun.IsInitialized)sun=UnityEngine.Object.FindObjectOfType<DayTimeService>();
        phase=sun!=null&&sun.IsInitialized&&sun.HasStarted?
            $"{sun.CurrentDayTime}     |     {sun.RemainingTime:0.0} seconds remaining":"Waiting for day cycle";
    }
    void BlackoutWindow(){
        Fit(400,202);
        x=Math.Max(0,(Screen.width-W(400))/2);y=Math.Max(0,(Screen.height-H(202))/2);
        Frame(0,0,400,202);Title(0,400,"blackout.exe");
        if(Btn(356,7,36,"X")){Toggle();return;}
        Frame(12,50,376,40,true);Text(22,59,354,phase,Ink);
        Text(15,101,375,"Night starts now. You can be hunted.",Red);
        if(Btn(12,143,220,"Force blackout",false,true)){
            if(sun!=null&&sun.IsInitialized&&sun.HasStarted&&!sun.IsTransitioning&&sun.CurrentDayTime.ToString()=="Day"){
                sun.BeginNightNow();nextClock=0;
                Plugin.L.LogInfo("TIME | Blackout requested");Toggle();return;
            }
            phase="Wait for active daytime";nextClock=now+2;
        }
        if(Btn(242,143,146,"Cancel"))Toggle();
    }
}
