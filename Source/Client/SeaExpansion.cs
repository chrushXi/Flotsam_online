using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Random=UnityEngine.Random;
namespace FlotsamCoop {
    public sealed partial class Coop {
        // The native save persists spawners. Store the original prefixes and progress alongside that same snapshot.
        sealed class TileGrowth { public int Land,Points,LandCursor,PointCursor; }
        sealed class Site {public int Index,Seed;public Vector3 Position;}
        sealed class Plan {
            public List<Site> Land=new List<Site>(),Points=new List<Site>();

            public int Step;
            public readonly int[] LandAt=new int[26],PointAt=new int[26];
            public int Levels=1;
            public readonly Dictionary<(int,int),List<(Vector2 p,float r)>> Grid=new Dictionary<(int,int),List<(Vector2,float)>>();
            public void Mark(Vector2 point,float r){
                for(int i=Mathf.FloorToInt((point.x-r-12)/128);i<=Mathf.FloorToInt((point.x+r+12)/128);i++)
                for(int j=Mathf.FloorToInt((point.y-r-12)/128);j<=Mathf.FloorToInt((point.y+r+12)/128);j++){
                    if(!Grid.TryGetValue((i,j),out var cells))Grid[(i,j)]=cells=new List<(Vector2,float)>();cells.Add((point,r));}
            }
        }
        Dictionary<int,TileGrowth> expansion;
        readonly Dictionary<int,Plan> plans=new Dictionary<int,Plan>();
        void ResetExpansion(ExtraData info){expansion=info.Expansion??new Dictionary<int,TileGrowth>();plans.Clear();}
        int BaseCount(WorldTile tile){
            if(!expansion.TryGetValue(tile.Index,out var g))expansion[tile.Index]=g=new TileGrowth{Land=tile.Landmarks.Count,Points=tile.PointsOfInterest.Count};
            return g.Land;
        }
        static bool Suitable(LandmarkSpawner site){
            var b=site.LandmarkBehaviour;if(!b||!b.Prefab||!b.LandmarkPrefabGameObject)return false;
            string name=b.Prefab.name;
            if(!name.StartsWith("Woods_Forest_",StringComparison.Ordinal)&&!name.StartsWith("Farmlands_Goods",StringComparison.Ordinal)&&
               !name.StartsWith("RuralRuins_Goods",StringComparison.Ordinal)&&!name.Contains("_TreesMedium_"))return false;
            return b.ReturnHasLandmarkActionReference<LandmarkActionSalvage>()&&!b.ReturnHasLandmarkActionReference<LandmarkActionRescue>()&&
                b.LandmarkPrefabGameObject.GetComponentsInChildren<LandmarkRescueable>(true).Length==0;
        }
        static bool Clear(WorldTile t,Plan plan,Vector2 point,float radius){
            var pos=point+t.Offset;
            if(!t.WorldBounds.Contains(pos-Vector2.one*radius)||!t.WorldBounds.Contains(pos+Vector2.one*radius)||!t.TryReturnRegionContainingPosition(out var region,pos))return false;
            for(int x=Mathf.FloorToInt((point.x-radius)/128);x<=Mathf.FloorToInt((point.x+radius)/128);x++)
            for(int z=Mathf.FloorToInt((point.y-radius)/128);z<=Mathf.FloorToInt((point.y+radius)/128);z++)
            if(plan.Grid.TryGetValue((x,z),out var sites))foreach(var used in sites){float min=radius+used.r+12;if((used.p-point).sqrMagnitude<min*min)return false;}
            foreach(var road in t.Roads)for(int i=1;i<road.Nodes.Length;i++){
                var a=road.Nodes[i-1];var dir=road.Nodes[i]-a;
                if((a+dir*Mathf.Clamp01(Vector2.Dot(point-a,dir)/Math.Max(.001f,dir.sqrMagnitude))-point).sqrMagnitude<(radius+24)*(radius+24))return false;
            }
            return true;
        }
        // Plan all levels in a fixed order, independent of when either slider was changed.
        void BuildPlan(WorldTile t,TileGrowth g,Plan plan,int goal){
            int width=g.Land+g.Points;
            if(width==0){plan.Levels=goal;return;}
            if(plan.Step==plan.Levels*width){plan.Levels++;plan.LandAt[plan.Levels]=plan.Land.Count;plan.PointAt[plan.Levels]=plan.Points.Count;return;}
            int index=plan.Step%width;bool land=index<g.Land;
            int seed=unchecked(hello.Seed+104729*t.Index+7919*plan.Step++);
            Vector2 center;float radius;
            if(land){var src=t.Landmarks[index];if(!Suitable(src))return;center=src.TilePosition;radius=Mathf.Max(42,src.LandmarkBehaviour.ReturnClearanceRadius());}
            else{index-=g.Land;var src=t.PointsOfInterest[index];if(!src.Properties||src.Properties.name.EndsWith("_Start",StringComparison.Ordinal))return;
                string key=src.Properties.name;if(!key.Contains("_Plastic_")&&!key.Contains("_Wood_")&&!key.Contains("_FishingSpot_")&&!key.Contains("_Seaweed"))return;
                center=src.TilePosition;radius=22;}
            var rng=new System.Random(seed);
            for(int i=0;i<60;i++){
                double a=rng.NextDouble()*Math.PI*2,d=radius*2+40+i*7;
                var pos=center+new Vector2((float)(d*Math.Cos(a)),(float)(d*Math.Sin(a)));
                pos=new Vector2(Mathf.Round(pos.x),Mathf.Round(pos.y));if(!Clear(t,plan,pos,radius))continue;
                plan.Mark(pos,radius);(land?plan.Land:plan.Points).Add(new Site{Index=index,Seed=seed,Position=new Vector3(pos.x,0,pos.y)});break;
            }
        }
        void ExpandOne(){
            if(status?.Density==null||staged!=null||hasEnded)return;
            var w=GameManager.WorldManager.World;
            foreach(var t in w.Tiles){
                if(!t.IsActive||!checkedTiles.Contains(t.Index)||!status.Density.TryGetValue(t.Index,out var level)||level.Length!=2||level[0]<=1&&level[1]<=1)continue;
                var g=expansion[t.Index];if(g.Land>t.Landmarks.Count||g.Points>t.PointsOfInterest.Count)continue;
                if(!plans.TryGetValue(t.Index,out var plan)){
                    plans[t.Index]=plan=new Plan();
                    for(int i=0;i<g.Land;i++){var l=t.Landmarks[i];plan.Mark(l.TilePosition,l.LandmarkBehaviour?Mathf.Max(45,l.LandmarkBehaviour.ReturnClearanceRadius()):60);}
                    for(int i=0;i<g.Points;i++){var p=t.PointsOfInterest[i];plan.Mark(p.TilePosition,p.Properties&&p.Properties.name.EndsWith("_Start",StringComparison.Ordinal)?120:22);}
                    return;
                }
                int points=Mathf.Clamp(level[0],1,25),landmarks=Mathf.Clamp(level[1],1,25),goal=Math.Max(points,landmarks);
                if(plan.Levels<goal){float end=Time.realtimeSinceStartup+.0015f;
                    for(int i=0;i<32&&plan.Levels<goal&&Time.realtimeSinceStartup<end;i++)BuildPlan(t,g,plan,goal);}
                bool land=g.LandCursor<plan.LandAt[Math.Min(landmarks,plan.Levels)];
                if(!land&&g.PointCursor>=plan.PointAt[Math.Min(points,plan.Levels)])continue;
                var site=land?plan.Land[g.LandCursor]:plan.Points[g.PointCursor];
                var saved=Random.state;Random.InitState(site.Seed);
                try{
                    if(land){
                        var src=t.Landmarks[site.Index];var island=new LandmarkSpawner(src.LandmarkBehaviour.Prefab,site.Position,src.Rotation);
                        t.AddLandmarkSpawner(island);island.SetWorldTileOffset(t.WorldPosition);
                        if(island.Region==null&&t.TryReturnRegionContainingPosition(out var region,island.WorldPosition2D))island.SetRegion(region);
                        if(island.Region==null){t.RemoveLandmarkSpawner(island);g.LandCursor++;return;}
                        island.RepositionRelativeToTownheart(w.TownheartWorldPosition,w.TownheartRotation);
                        island.Spawn(GameManager.WorldManager.WorldParent);LandmarkNotificationEvent.Spawned(island);g.LandCursor++;
                    }else{
                        var point=new PointOfInterestSpawner(t.PointsOfInterest[site.Index].Properties,site.Position);
                        t.AddPointOfInterestSpawner(point);point.SetWorldTileOffset(t.WorldPosition);
                        point.RepositionRelativeToTownheart(w.TownheartWorldPosition,w.TownheartRotation);point.Spawn(GameManager.WorldManager.FlotsamParent);g.PointCursor++;
                    }
                }finally{Random.state=saved;}
                return;
            }
        }
    }
}
