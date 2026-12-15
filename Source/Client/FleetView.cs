using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Object=UnityEngine.Object;

namespace FlotsamCoop
{
    // Only copy renderer data; no foreign AI, scripts, rigid bodies or colliders.
    internal sealed class FleetView
    {
        sealed class Ghost
        {
            public GameObject Model;public Vector3 Aim;public Quaternion Rot;public string Key;public bool Person;
            public float Bob,At,Duration;public Animator Animator;
            public uint Ship,Piece;public Vector3 Local;public float Angle;public bool Streaming;
            public Vector3 From;public Quaternion Start;public int Animation;
        }
        readonly Dictionary<string,Ghost> ghosts=new Dictionary<string,Ghost>();
        Dictionary<string,string> keys=new Dictionary<string,string>();
        readonly Dictionary<int,string> runtime=new Dictionary<int,string>();
        Dictionary<string,BuildableProperties> assets;
#if SEA_TEST
        public string DebugSummary()=> $"replicas={ghosts.Count} animated={ghosts.Values.Count(g=>g.Animator)} renderers={ghosts.Values.Sum(g=>g.Model?g.Model.GetComponentsInChildren<Renderer>().Length:0)} fallback={ghosts.Values.Count(g=>g.Model&&(g.Model.transform.Find("Cube")||g.Model.transform.Find("Capsule")))}";
#endif
        public void Reset(string extra){Clear();runtime.Clear();keys=string.IsNullOrEmpty(extra)?new Dictionary<string,string>():Wire.Parse<Dictionary<string,string>>(extra);}
        public string Metadata()=>Wire.Json(keys);
        string Id(Object o,string key){var n=o.GetInstanceID();if(!runtime.TryGetValue(n,out var id)){
                if(!keys.TryGetValue(key,out id)||runtime.ContainsValue(id))id=Guid.NewGuid().ToString("N");runtime[n]=id;}
            keys[key]=id;return id;}
        public static Vector3 Position(World w){var p=w.TownheartWorldPosition;var map=GameManager.WorldMapManager?.WorldMap;
            if(!Coop.Instance.Worker&&map&&map.isActiveAndEnabled&&map.Townheart&&map.Townheart.Initialized)p=map.Townheart.Position;
            p.x+=w.FirstTileOffsetX;return p;}
        public static Quaternion Facing(World w){var map=GameManager.WorldMapManager?.WorldMap;
            if(!Coop.Instance.Worker&&map&&map.isActiveAndEnabled&&map.Townheart&&map.Townheart.Initialized)return map.Townheart.transform.rotation;
            return w.TownheartRotation;}
        Dictionary<string,int> stock;float nextStock;
        readonly Dictionary<int,Animator> animators=new Dictionary<int,Animator>();
        public Fleet Capture(float elapsed,bool update=false)
        {
            var w=GameManager.WorldManager.World;var p=Position(w);var c=Community.PlayerCommunity;var parts=new List<Piece>();
            moving.Clear();var boats=new HashSet<Buildable>();int index=0;
            foreach(var boat in c.ReturnAllBoats(false))if(boat&&boat.Buildable)boats.Add(boat.Buildable);
            foreach(var b in c.Buildables){if(!b||!b.Properties)continue;var pos=b.transform.position;bool boat=boats.Contains(b);
                string name=b.Properties.name;var id=Id(b,boat?"boat/"+name+"/"+(index++):"b/"+name+"/"+Mathf.RoundToInt(pos.x*100)+"/"+Mathf.RoundToInt(pos.z*100));
                if(boat)moving.Add((Pose.Key(id),b.transform));
                parts.Add(new Piece{Id=id,Kind=boat?"boat":"building",Asset=name,Variant=b.VisualIndex,X=pos.x,Y=pos.y,Z=pos.z,Yaw=b.transform.eulerAngles.y});}
            int i=0;foreach(var a in c.Agents){if(!a||!a.Initialized)continue;var t=a.transform;var pos=t.position;string action=a.Assignment?.Project?.Properties?.name??"idle";
                var piece=new Piece{Id=Id(a,"a/"+a.Name+"/"+(i++)),Kind="agent",Asset="drifter",Action=action,X=pos.x,Y=pos.y,Z=pos.z,Yaw=t.eulerAngles.y};
                var agentId=a.GetInstanceID();if(!animators.TryGetValue(agentId,out var anim)||!anim)animators[agentId]=anim=a.GetComponentInChildren<Animator>();if(anim&&anim.isInitialized&&anim.layerCount>0){var info=anim.GetCurrentAnimatorStateInfo(0);piece.Animation=info.fullPathHash;piece.Phase=info.normalizedTime%1;}
                moving.Add((Pose.Key(piece.Id),t));parts.Add(piece);}
            if(!update||stock==null||Time.realtimeSinceStartup>=nextStock){stock=Coop.Stock();nextStock=Time.realtimeSinceStartup+.75f;}
            return new Fleet{X=p.x,Z=p.z,Yaw=Facing(w).eulerAngles.y,Population=c.Agents.Count,Day=GameManager.TimeManager.Days.Count,SimSeconds=elapsed,Stock=stock,Parts=parts.ToArray()};
        }
        public Pose Sample(){
            var w=GameManager.WorldManager.World;var center=Position(w);var actors=new ActorPose[Math.Min(MotionFrame.MaxActors,moving.Count)];int n=0;
            foreach(var entry in moving){if(n==actors.Length)break;var t=entry.transform;if(!t)continue;var p=t.position;
                actors[n++]=new ActorPose{Id=entry.id,X=p.x,Y=p.y,Z=p.z,Yaw=t.eulerAngles.y};}
            if(n!=actors.Length)Array.Resize(ref actors,n);
            return new Pose{X=center.x,Z=center.z,Yaw=Facing(w).eulerAngles.y,Actors=actors};
        }
        readonly List<(uint id,Transform transform)> moving=new List<(uint,Transform)>();
        sealed class Track {
            public Pose Last,Current;
            public float Time,Span;
            public long Frame;
            public readonly Dictionary<uint,ActorPose> Before=new Dictionary<uint,ActorPose>(),Now=new Dictionary<uint,ActorPose>();
            public Vector3 Center;public Quaternion Rotation;public float Alpha;
            public void Accept(Pose pose,long frame,float now){
                float dt=(float)(frame-Frame)/MotionFrame.Hz;
                bool jump=Current==null||dt<=0||dt>.25f||Math.Abs(Current.X-pose.X)>25||Math.Abs(Current.Z-pose.Z)>25;
                Last=jump?pose:Current;Current=pose;Time=now;Span=jump?1f/60:dt;Frame=frame;
                Before.Clear();Now.Clear();foreach(var a in Last.Actors)Before[a.Id]=a;foreach(var a in pose.Actors)Now[a.Id]=a;
            }
            public void Predict(float now){
                // Interpolate across the two most recent complete poses. Coast for at most 50 ms on jitter.
                Alpha=1+Mathf.Clamp(now-Time-Span,-Span,Mathf.Min(.05f,Span*2))/Span;
                Center=new Vector3(Mathf.LerpUnclamped(Last.X,Current.X,Alpha),0,Mathf.LerpUnclamped(Last.Z,Current.Z,Alpha));
                Rotation=Quaternion.Euler(0,Mathf.LerpAngle(Last.Yaw,Current.Yaw,Alpha),0);
            }
            public void Resolve(Ghost g,out Vector3 pos,out Quaternion rot){
                var local=g.Local;float angle=g.Angle;
                if(Now.TryGetValue(g.Piece,out var a)){
                    local=new Vector3(a.X,a.Y,a.Z);angle=a.Yaw;
                    if(Before.TryGetValue(a.Id,out var b)){
                        var prev=new Vector3(b.X,b.Y,b.Z);
                        if((prev-local).sqrMagnitude<4)local=Vector3.LerpUnclamped(prev,local,Alpha);
                        angle=Mathf.LerpAngle(b.Yaw,a.Yaw,Alpha);
                    }
                }
                pos=Center+Rotation*local;rot=Rotation*Quaternion.Euler(0,angle,0);
            }
        }
        readonly Dictionary<uint,Track> tracks=new Dictionary<uint,Track>();
        public void Accept(MotionFrame f,Member[] members,float now){
            if(f!=null)foreach(var pose in f.Ships){if(!tracks.TryGetValue(pose.Id,out var track))tracks[pose.Id]=track=new Track();track.Accept(pose,f.Frame,now);}
            foreach(var track in tracks.Values)track.Predict(now);
            if(tracks.Count>8)foreach(var key in tracks.Where(e=>now-e.Value.Time>2).Select(e=>e.Key).ToArray())tracks.Remove(key);
            if(members!=null)foreach(var m in members)if(m.Online&&m.State!=null&&tracks.TryGetValue(Pose.Key(m.Id),out var t)&&now-t.Time<.25f){m.State.X=t.Center.x;m.State.Z=t.Center.z;m.State.Yaw=t.Rotation.eulerAngles.y;}
        }
        GameObject Make(Piece piece,out Animator animation)
        {
            animation=null;var obj=new GameObject("SharedSea "+piece.Kind);Transform source=null;
            if(piece.Kind=="agent"){
                var model=Community.PlayerCommunity.Agents.FirstOrDefault(a=>a&&a.DrifterRig);
                if(model)source=model.DrifterRig.transform;
            }else if(assets.TryGetValue(piece.Asset,out var def)&&def&&def.Visuals!=null&&def.Visuals.Length>0){
                var v=def.Visuals[Mathf.Clamp(piece.Variant,0,def.Visuals.Length-1)];if(v)source=v.transform;
            }
            if(source){
                var map=new Dictionary<Transform,Transform>{{source,obj.transform}};
                foreach(var src in source.GetComponentsInChildren<Transform>(true)){
                    if(src==source||!map.TryGetValue(src.parent,out var parent))continue;
                    var child=new GameObject(src.name).transform;child.SetParent(parent,false);
                    child.localPosition=src.localPosition;child.localRotation=src.localRotation;child.localScale=src.localScale;map[src]=child;
                    child.gameObject.SetActive(src.gameObject.activeSelf);
                }
                foreach(var pair in map){var src=pair.Key;var dst=pair.Value.gameObject;var filter=src.GetComponent<MeshFilter>();var mr=src.GetComponent<MeshRenderer>();
                    if(filter&&mr&&mr.enabled&&filter.sharedMesh){dst.AddComponent<MeshFilter>().sharedMesh=filter.sharedMesh;dst.AddComponent<MeshRenderer>().sharedMaterials=mr.sharedMaterials;}
                    var sm=src.GetComponent<SkinnedMeshRenderer>();if(sm&&sm.enabled&&sm.sharedMesh){var sk=dst.AddComponent<SkinnedMeshRenderer>();sk.sharedMesh=sm.sharedMesh;sk.sharedMaterials=sm.sharedMaterials;
                        sk.bones=sm.bones.Select(x=>x&&map.TryGetValue(x,out var trans)?trans:obj.transform).ToArray();sk.rootBone=sm.rootBone&&map.TryGetValue(sm.rootBone,out var rt)?rt:obj.transform;sk.localBounds=sm.localBounds;sk.updateWhenOffscreen=true;}
                    var animator=src.GetComponent<Animator>();if(piece.Kind=="agent"&&animator&&animator.runtimeAnimatorController&&animation==null){animation=dst.AddComponent<Animator>();animation.avatar=animator.avatar;animation.runtimeAnimatorController=animator.runtimeAnimatorController;animation.applyRootMotion=false;animation.fireEvents=false;}
                }
            }
            if(obj.GetComponentsInChildren<Renderer>().Length==0){var fallback=GameObject.CreatePrimitive(piece.Kind=="agent"?PrimitiveType.Capsule:PrimitiveType.Cube);
                var col=fallback.GetComponent<Collider>();col.enabled=false;Object.Destroy(col);fallback.transform.SetParent(obj.transform,false);fallback.transform.localScale=piece.Kind=="agent"?new Vector3(.35f,.6f,.35f):new Vector3(2,.4f,2);}
            return obj;
        }
        float lastPacket,interval;
        readonly HashSet<string> alive=new HashSet<string>();
        readonly Dictionary<string,(Piece p,Vector3 pos,Quaternion rot)> building=new Dictionary<string,(Piece,Vector3,Quaternion)>();
        readonly Queue<string> work=new Queue<string>();
        public void Receive(Member[] members)
        {
            if(assets==null)assets=Resources.FindObjectsOfTypeAll<BuildableProperties>().Where(b=>b).GroupBy(b=>b.name).ToDictionary(g=>g.Key,g=>g.First());
            float now=Time.realtimeSinceStartup,span=Mathf.Clamp(now-lastPacket,.08f,.38f);lastPacket=now;
            interval=interval==0?span:Mathf.Lerp(interval,span,.25f);span=Mathf.Clamp(Math.Max(span,interval)*1.12f,.1f,.52f);
            alive.Clear();
            foreach(var m in members??Array.Empty<Member>()){
                var f=m.State;if(!m.Online)tracks.Remove(Pose.Key(m.Id));if(f?.Parts==null||m.Dead)continue;
                var anchor=new Vector3(f.X,0,f.Z);var orientation=Quaternion.Euler(0,f.Yaw,0);
                foreach(var p in f.Parts){var id=m.Id+"/"+p.Id;alive.Add(id);string key=p.Asset+"/"+p.Variant;
                    var pos=anchor+orientation*new Vector3(p.X,p.Y,p.Z);var rot=orientation*Quaternion.Euler(0,p.Yaw,0);
                    if(!ghosts.TryGetValue(id,out var g)||!g.Model||g.Key!=key){if(g!=null&&g.Model)Object.Destroy(g.Model);
                        ghosts.Remove(id);if(!building.ContainsKey(id))work.Enqueue(id);building[id]=(p,pos,rot);continue;}
                    g.Local=new Vector3(p.X,p.Y,p.Z);g.Angle=p.Yaw;
                    var t=g.Duration<=0?1:Mathf.Clamp01((now-g.At)/g.Duration);
                    if(!g.Streaming){g.From=Vector3.Lerp(g.From,g.Aim,t);g.Start=Quaternion.Slerp(g.Start,g.Rot,t);}
                    if(!g.Streaming&&(pos-g.From).sqrMagnitude>625){g.From=pos;g.Start=rot;}
                    g.At=now;g.Duration=span;
                    g.Bob=g.Person&&(Vector3.Distance(g.Aim,pos)>.05f||p.Action!="idle")?.055f:0;g.Aim=pos;g.Rot=rot;
                    if(g.Animator&&g.Animator.isInitialized&&p.Animation!=0&&g.Animation!=p.Animation&&g.Animator.HasState(0,p.Animation)){g.Animation=p.Animation;g.Animator.Play(p.Animation,0,p.Phase);}
                }}
            foreach(var k in ghosts.Keys.Where(k=>!alive.Contains(k)).ToArray()){Object.Destroy(ghosts[k].Model);ghosts.Remove(k);}
        }
        public void Move(){var map=GameManager.WorldMapManager?.WorldMap;bool visible=!map||!map.gameObject.activeInHierarchy;
            if(visible&&work.Count!=0){
                float until=Time.realtimeSinceStartup+.0025f;
                for(int n=0;n<3&&work.Count!=0&&Time.realtimeSinceStartup<until;n++){
                    var id=work.Dequeue();var entry=building[id];building.Remove(id);if(!alive.Contains(id))continue;
                    var p=entry.p;var model=Make(p,out var animator);
                    ghosts[id]=new Ghost{Ship=Pose.Key(id.Substring(0,id.IndexOf('/'))),Piece=Pose.Key(p.Id),Local=new Vector3(p.X,p.Y,p.Z),Angle=p.Yaw,Model=model,Key=p.Asset+"/"+p.Variant,Animator=animator,Person=p.Kind=="agent",From=entry.pos,Aim=entry.pos,Start=entry.rot,Rot=entry.rot};
                }
            }
            var w=GameManager.WorldManager.World;var here=Position(w);var inv=Quaternion.Inverse(Facing(w));float now=Time.realtimeSinceStartup;foreach(var g in ghosts.Values){if(!g.Model)continue;
                if(g.Model.activeSelf!=visible)g.Model.SetActive(visible);if(!visible)continue;
                if(tracks.TryGetValue(g.Ship,out var track)&&now-track.Time<.25f){
                    track.Resolve(g,out var worldPos,out var rotation);
                    float ease=1-Mathf.Exp(-Mathf.Min(.08f,Time.unscaledDeltaTime)*42);
                    if(!g.Streaming||(g.From-worldPos).sqrMagnitude>625){g.From=worldPos;g.Start=rotation;}
                    g.Streaming=true;g.From=Vector3.Lerp(g.From,worldPos,ease);g.Start=Quaternion.Slerp(g.Start,rotation,ease);
                    g.Model.transform.SetPositionAndRotation(inv*(g.From-here),inv*g.Start);continue;
                }
                if(g.Streaming){g.Streaming=false;g.At=now;}
                float t=Mathf.Clamp01((now-g.At)/Math.Max(.001f,g.Duration));
                var point=Vector3.Lerp(g.From,g.Aim,t)+Vector3.up*(Mathf.Sin(Time.time*10)*g.Bob);
                g.Model.transform.SetPositionAndRotation(inv*(point-here),inv*Quaternion.Slerp(g.Start,g.Rot,t));}}
        public void Clear(){foreach(var g in ghosts.Values)if(g.Model)Object.Destroy(g.Model);ghosts.Clear();tracks.Clear();moving.Clear();work.Clear();building.Clear();alive.Clear();animators.Clear();stock=null;interval=0;assets=null;lastPacket=0;}
    }
}
