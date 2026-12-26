using System;
using System.Reflection;
using UnityEngine;
using TwoPixels.Windows95;

namespace PlayroomsTrainer;

// TextMeshPro assets and IMGUI fonts are different types. Use only actual Font objects.
internal static class Typeface
{
    static Font game, alternative;
    static float nextScan;
    static bool triedOS;
    static string last;
    static void Note(string message){
        if(message==last)return;
        last=message;
        Plugin.L.LogInfo("HUD font | "+message);
    }
    static object Read(object target,string key){
        if(target==null)return null;
        const BindingFlags flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance;
        try{
            var t=target.GetType();
            var p=t.GetProperty(key,flags);
            if(p!=null)return p.GetValue(target);
            return t.GetField(key,flags)?.GetValue(target);
        }catch{return null;}
    }
    static string Stem(string name){
        if(string.IsNullOrEmpty(name))return "";
        string value=name.ToLowerInvariant().Replace(" ","").Replace("-","").Replace("_","");
        if(value.EndsWith("sdf"))value=value.Substring(0,value.Length-3);
        return value;
    }
    static Font FindShop(out string assetName){
        assetName="";
        foreach(var win in Resources.FindObjectsOfTypeAll<Windows95SkillsWindow>()){
            if(win==null)continue;
            foreach(var member in new[]{"detailBody","detailName","upgradeButtonText"}){
                object text=Read(win,member);
                object asset=Read(text,"font")??Read(text,"m_fontAsset");
                if(asset==null)continue;
                var direct=Read(asset,"sourceFontFile") as Font;
                if(direct==null)direct=Read(asset,"m_SourceFontFile") as Font;
                if(direct!=null)return direct;
                if(assetName.Length==0 && asset is UnityEngine.Object obj && obj!=null)
                    assetName=obj.name??"";
            }
            if(assetName.Length>0)break;
        }
        string wanted=Stem(assetName);
        if(wanted.Length>0){
            foreach(var candidate in Resources.FindObjectsOfTypeAll<Font>())
                if(candidate!=null && Stem(candidate.name)==wanted)return candidate;
        }
        return null;
    }
    static Font WindowsFont(){
        foreach(string name in new[]{"Lucida Console","Consolas","Courier New"}){
            try{
                var factory=typeof(Font).GetMethod("CreateDynamicFontFromOSFont",new[]{typeof(string),typeof(int)});
                if(factory!=null){
                    var f=factory.Invoke(null,new object[]{name,13}) as Font;
                    if(f!=null)return f;
                }
            }catch{}
        }
        return null;
    }
    internal static Font Current(float now){
        if(game!=null)return game;
        if(now<nextScan)return alternative;
        nextScan=now+6;
        string name="";
        try{game=FindShop(out name);}
        catch(Exception e){name=e.GetType().Name;}
        if(game!=null){Note("Skills font selected | "+game.name);return game;}
        if(!triedOS){triedOS=true;alternative=WindowsFont();}
        Note("Skills asset "+(name.Length>0?name:"unavailable")+" | "+
            (alternative!=null?"Windows fallback "+alternative.name:"Original trainer font"));
        return alternative;
    }
}
