using System;
using UnityEngine;
using UnityEngine.UI;

namespace PlayroomsTrainer;

internal static class RunnerIcon {
    static Texture2D texture;
    static Sprite runner;
    const int Side=64;

    static Texture2D Load(){
        if(texture!=null)return texture;
        using var input=typeof(RunnerIcon).Assembly.GetManifestResourceStream("Trainer.Runner");
        if(input==null||input.Length!=Side*Side*4)throw new Exception("Runner resource missing");
        var t=new Texture2D(Side,Side,TextureFormat.RGBA32,false);
        try{
            for(int y=0;y<Side;y++)for(int x=0;x<Side;x++){
                var color=new Color(input.ReadByte()/255f,input.ReadByte()/255f,input.ReadByte()/255f,input.ReadByte()/255f);
                t.SetPixel(x,y,color);
            }
            t.Apply(false,false);
            texture=t;
            return t;
        }catch{UnityEngine.Object.Destroy(t);throw;}
    }

    static Sprite Create(Texture2D t){
        object[] args={t,new Rect(0,0,Side,Side),new Vector2(.5f,.5f),100f,0u,SpriteMeshType.FullRect,new Vector4(),false};
        foreach(var method in typeof(Sprite).GetMethods(System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.Static)){
            if(method.Name!="Create")continue;
            int n=method.GetParameters().Length;
            if(n<3||n>args.Length)continue;
            var values=new object[n];
            Array.Copy(args,values,n);
            try{
                var result=method.Invoke(null,values) as Sprite;
                if(result!=null)return result;
            }catch{}
        }
        return null;
    }

    internal static void Apply(GameObject clone,TwoPixels.Windows95.Win95ListRow row){
        try{
            Image best=null;
            int high=-1;
            foreach(var part in clone.GetComponentsInChildren<Image>(true)){
                if(part==null||part.sprite==null||!part.gameObject.activeInHierarchy)continue;
                if(part.gameObject==clone||(row.highlightGraphic!=null&&part.Pointer==row.highlightGraphic.Pointer))continue;
                string key=(part.name+" "+part.sprite.name).ToLowerInvariant();
                if(key.Contains("highlight")||key.Contains("marker")||key.Contains("background"))continue;
                var r=part.rectTransform.rect;
                int score=key.Contains("star")?100:0;
                if(key.Contains("icon"))score+=40;
                if(Math.Abs(r.width-r.height)<3)score+=15;
                if(r.width>=20&&r.height>=20)score+=10;
                if(score>high){high=score;best=part;}
            }
            if(best==null)throw new Exception("No shortcut image found");
            var t=Load();
            if(runner==null)runner=Create(t);
            if(runner==null)throw new Exception("Sprite unavailable");
            best.sprite=runner;
            best.color=Color.white;
            best.preserveAspect=true;
            var art=best.rectTransform;
            var size=art.localScale;
            art.localScale=new Vector3(size.x*1.25f,size.y*1.25f,size.z);
            // Offset only the graphic, proportional to its displayed width.
            var pos=art.anchoredPosition;
            float shift=art.rect.width*Math.Abs(art.localScale.x)*0.11f;
            art.anchoredPosition=new Vector2(pos.x-shift,pos.y);
            Plugin.L.LogInfo("Shortcut | Runner applied to "+best.name);
        }catch(Exception e){Plugin.L.LogWarning("Shortcut | Runner icon unavailable | "+e);}
    }
}
