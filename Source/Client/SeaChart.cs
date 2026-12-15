using System;
using System.Collections.Generic;
using UnityEngine;
using Object=UnityEngine.Object;

namespace FlotsamCoop
{
    // An unlit, north-up chart. Spawner positions come from the world, never from the
    // big map's zoom-dependent renderer pool, fog lighting or camera frustum.
    internal sealed class SeaChart
    {
        internal struct Site {
            public Vector2 Point;public string Art;public Sprite Icon;
            public PointOfInterestSpawner Source;
            public bool Island=>Source==null;
            public bool Available=>Island||Source.HasPosition&&Source.State==ISpawnerState.Interactable&&Source.ReturnSpawnerCount()>0;
        }
        internal readonly List<Site> Sites=new List<Site>();
        readonly Dictionary<string,Texture2D> art=new Dictionary<string,Texture2D>();
        float next;
        int tiles;
        public int Drawn=>Sites.Count;
        public Texture2D Image=>Art("Ocean");
        public Texture2D Art(string name){
            if(art.TryGetValue(name,out var texture)&&texture)return texture;
            var assembly=typeof(SeaChart).Assembly;
            using(var src=assembly.GetManifestResourceStream("Chart."+name+".png")){
                if(src==null)throw new InvalidOperationException("Missing chart image: "+name);
                var data=new byte[src.Length];int n=0;while(n<data.Length){int read=src.Read(data,n,data.Length-n);if(read==0)throw new System.IO.EndOfStreamException();n+=read;}
                texture=new Texture2D(2,2,TextureFormat.RGBA32,false){name="Chart "+name,wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Bilinear};
                texture.LoadImage(data,true);art[name]=texture;return texture;
            }
        }
        public void Update(World w){
            float now=Time.realtimeSinceStartup;
            if(now<next&&tiles==w.Tiles.Count)return;
            next=now+.85f;tiles=w.Tiles.Count;Sites.Clear();var offset=new Vector2(w.FirstTileOffsetX,0);
            foreach(var tile in w.Tiles){
                foreach(var island in tile.Landmarks){
                    if(island.ScoutingState==ScoutingState.None)continue;
                    Sites.Add(new Site{Point=island.WorldPosition2D+offset,Art="Island"});
                }
                foreach(var p in tile.PointsOfInterest){
                    if(!p.HasPosition||p.State!=ISpawnerState.Interactable||p.ScoutingState==ScoutingState.None||!Harvest.HasStock(p))continue;
                    var name=p.Properties.name;string symbol=name.IndexOf("Wood",StringComparison.OrdinalIgnoreCase)>=0?"Wood":name.IndexOf("Plastic",StringComparison.OrdinalIgnoreCase)>=0?"Bottle":null;
                    Sites.Add(new Site{Point=p.WorldPosition2D+offset,Source=p,Art=symbol??"Bottle",Icon=symbol==null?p.BearingIcon:null});
                }
            }
        }
        public void Clear(){foreach(var t in art.Values)if(t)Object.Destroy(t);art.Clear();Sites.Clear();}
    }
}
