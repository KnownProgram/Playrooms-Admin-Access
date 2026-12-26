using System;
using System.Reflection;
using UnityEngine;
using TwoPixels.Windows95;
using U=UnityEngine.Object;

namespace PlayroomsTrainer;

internal sealed class ComputerShortcut {
    Windows95Terminal terminal;
    Windows95Desktop desktop;
    GameObject icon;
    Behaviour paused;
    float next;
    bool request,failed;
    bool tracking,dragged;
    Vector3 pressedAt;
    void WatchDrag(){
        var mouse=UnityEngine.InputSystem.Mouse.current;
        if(mouse==null||icon==null||!icon.activeInHierarchy){tracking=dragged=false;return;}
        var button=mouse.leftButton;
        if(button.wasPressedThisFrame){
            pressedAt=icon.transform.localPosition;
            tracking=true;dragged=false;
        }
        if(tracking){
            var pos=icon.transform.localPosition;
            float dx=pos.x-pressedAt.x,dy=pos.y-pressedAt.y;
            if(dx*dx+dy*dy>=36f)dragged=true;
            if(dragged)request=false;
            if(!button.isPressed)tracking=false;
        }else if(!button.wasReleasedThisFrame)dragged=false;
    }
    Il2CppSystem.Action<Win95ListRow> click;

    internal void Release(){

        var saved=paused; paused=null;
        try{if(saved!=null)saved.enabled=true;}
        catch(Exception e){Plugin.L.LogWarning("Shortcut | Input restore | "+e.Message);}
    }
    void Remove(){
        tracking=dragged=request=false;
        if(icon!=null){icon.SetActive(false);U.Destroy(icon);}
        icon=null;click=null;
    }
    internal void Dispose(){
        Release();Remove();terminal=null;desktop=null;
    }
    void Click(Win95ListRow sender){
        if(!dragged && icon!=null && sender!=null && sender.gameObject==icon)request=true;
    }
    // Read through the generated wrappers to avoid a build-time TMP dependency.
    static object Read(object target,string name){
        const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
        var t=target.GetType();
        var p=t.GetProperty(name,flags);
        return p!=null?p.GetValue(target):t.GetField(name,flags)?.GetValue(target);
    }
    bool loggedRepair;
    bool BelongsToShortcut(Component label){
        for(var node=label.transform;node!=null;node=node.parent)
            if(node.gameObject==icon)return true;
        return false;
    }
    void Rename(Win95ListRow row,bool refresh){
        if(icon==null||row==null||row.gameObject!=icon||desktop.skillsIcon==row)return;
        var labels=Read(row,"labels");
        if(labels==null)throw new Exception("Missing desktop label list");
        var item=labels.GetType().GetProperty("Item");
        int count=Convert.ToInt32(Read(labels,"Count"));
        int changed=0;
        for(int i=0;i<count;i++){
            var label=item.GetValue(labels,new object[]{i});
            if(!(label is Component component)||component==null||!BelongsToShortcut(component))continue;
            var text=label.GetType().GetProperty("text");
            if(text==null||!text.CanWrite)continue;
            changed++;
            string previous=text.GetValue(label) as string;
            if(previous=="trainer.exe")continue;
            text.SetValue(label,"trainer.exe");
            if(refresh&&!loggedRepair){
                Plugin.L.LogInfo("Shortcut | Corrected caption after activation | "+previous+" -> "+text.GetValue(label));
                loggedRepair=true;
            }
        }
        if(changed==0)throw new Exception("No writable desktop labels");
    }
    static void Place(RectTransform rect,Transform parent){
        var area=parent.GetComponent<RectTransform>();
        if(area==null)throw new Exception("Desktop bounds unavailable");
        var bounds=area.rect;
        float w=Math.Max(80f,rect.rect.width),h=Math.Max(68f,rect.rect.height);
        // Search the bottom row first, keeping clear of the taskbar and existing icons.
        for(float y=bounds.yMin+52+h/2;y<bounds.yMax-h/2;y+=h+8)
        for(float x=bounds.xMin+bounds.width/2;x<bounds.xMax-w/2;x+=w+8){
            float px=x+(rect.pivot.x-.5f)*w,py=y+(rect.pivot.y-.5f)*h;
            bool free=true;
            for(int i=0;i<parent.childCount;i++){
                var child=parent.GetChild(i);
                if(child.gameObject==rect.gameObject||!child.gameObject.activeSelf)continue;
                if(child.GetComponent<Win95ListRow>()==null)continue;
                var pos=child.localPosition;
                if(Math.Abs(pos.x-px)<w+3 && Math.Abs(pos.y-py)<h+3){free=false;break;}
            }
            if(free){rect.localPosition=new Vector3(px,py,0);return;}
        }
        throw new Exception("No available desktop space");
    }
    void Build(){
        var source=desktop.skillsIcon;
        if(source==null)return;
        var parent=source.transform.parent;
        if(parent==null)return;
        var staging=new GameObject("Trainer shortcut staging");
        staging.SetActive(false);
        try{
            icon=U.Instantiate<GameObject>(source.gameObject,staging.transform);
            icon.SetActive(false);icon.name="PlayroomsTrainerShortcut";
            var row=icon.GetComponent<Win95ListRow>();
            if(row==null)throw new Exception("Missing icon control");
            foreach(var child in icon.GetComponentsInChildren<Transform>(true)){
                if(child!=icon.transform && child.name.IndexOf("marker",StringComparison.OrdinalIgnoreCase)>=0)
                    child.gameObject.SetActive(false);
            }
            var drag=icon.GetComponent<Win95IconDrag>();
            // Configure the uniquely named clone while inactive so the game's
            // OnEnable sees its final desktop parent and its own layout key.
            try{
                if(drag==null)drag=icon.AddComponent<Win95IconDrag>();
                if(drag!=null)drag.enabled=true;
            }catch(Exception e){Plugin.L.LogWarning("Shortcut | Drag setup | "+e.Message);}
            row.OnClicked=null;row.OnActivated=null;row.OnDoubleClicked=null;
            row.OnFocusChanged=null;row.OnActiveChanged=null;
            click=(System.Action<Win95ListRow>)Click;
            row.OnClicked=click;
            row.OnActivated=click;
            loggedRepair=false;
            Rename(row,false);
            icon.transform.SetParent(parent,false);
            icon.transform.SetSiblingIndex(source.transform.GetSiblingIndex()+1);
            var rect=icon.GetComponent<RectTransform>();
            Place(rect,parent);
            icon.SetActive(true);
            if(drag!=null&&drag.enabled){
                try{
                    bool saved=Read(drag,"HasSavedCell") is bool has && has;
                    if(saved)drag.Restore();
                    Plugin.L.LogInfo("Shortcut | Native drag enabled | Saved cell="+saved);
                }catch(Exception e){
                    Plugin.L.LogWarning("Shortcut | Layout check | "+e.Message);
                }
            }
            RunnerIcon.Apply(icon,row);
            Rename(row,true);
            Plugin.L.LogInfo("Shortcut | Created trainer.exe");
        }finally{U.Destroy(staging);}
    }
    internal bool Tick(float time,bool enabled,bool menu){
        try{
            if(!enabled){failed=false;Remove();Release();return false;}
            if(terminal==null||!terminal.IsOpen){
                Release();
                if(desktop!=null||icon!=null)Remove();
                terminal=null;desktop=null;
                if(time<next||(!enabled&&!menu))return false;
                next=time+.5f;
                foreach(var t in U.FindObjectsOfType<Windows95Terminal>()){
                    if(t!=null&&t.IsOpen){terminal=t;break;}
                }
                if(terminal==null)return false;
                failed=false;
            }
            if(!menu&&paused!=null)Release();
            if(menu&&paused==null){
                var ray=Read(terminal,"_raycaster") as Behaviour;
                if(ray!=null&&ray.enabled){paused=ray;ray.enabled=false;}
            }
            if(!enabled||failed)return false;
            if(!menu)WatchDrag();
            if(request){
                request=false;
                if(!menu&&icon!=null&&icon.activeInHierarchy){
                    Plugin.L.LogInfo("Shortcut | Open trainer");return true;
                }
            }
            if(time<next)return false;
            next=time+.5f;
            var current=terminal.Desktop;
            if(current!=desktop){Remove();desktop=current;}
            if(icon!=null&&desktop!=null&&icon.activeInHierarchy)
                Rename(icon.GetComponent<Win95ListRow>(),true);
            if(!menu && desktop!=null && desktop.gameObject.activeInHierarchy && icon==null)Build();
        }catch(Exception e){
            if(!failed)Plugin.L.LogWarning("Shortcut | "+e);
            failed=true;Remove();
        }
        return false;
    }
}
