using System;
using System.IO;
namespace FlotsamCoop {
    // Motion is transient. Fully specified poses allow late packets to be skipped without replaying gameplay.
    public struct ActorPose {public uint Id;public float X,Y,Z,Yaw;}
    public sealed class Pose {
        public uint Id;
        public float X,Z,Yaw;
        public ActorPose[] Actors=Array.Empty<ActorPose>();
        public static uint Key(string id){unchecked{uint h=2166136261;foreach(char c in id)h=(h^c)*16777619;return h;}}
    }
    public sealed class MotionFrame {
        public const int Hz=60,MaxActors=96,MaxBytes=64000;
        public long Frame;
        public Pose[] Ships;
        public static byte[] Pack(long frame,Pose[] ships){
            if(ships.Length>255)throw new InvalidDataException();
            using(var data=new MemoryStream(256))using(var writer=new BinaryWriter(data)){
                writer.Write((ushort)0);writer.Write(frame);writer.Write((byte)ships.Length);
                foreach(var p in ships){
                    writer.Write(p.Id);writer.Write(p.X);writer.Write(p.Z);writer.Write(p.Yaw);writer.Write((byte)p.Actors.Length);
                    foreach(var a in p.Actors){writer.Write(a.Id);writer.Write(a.X);writer.Write(a.Y);writer.Write(a.Z);writer.Write(a.Yaw);}
                }
                int size=(int)data.Length-2;if(size>MaxBytes)throw new InvalidDataException();data.Position=0;writer.Write((ushort)size);return data.ToArray();
            }
        }
        static float Number(BinaryReader reader){float n=reader.ReadSingle();if(!(Math.Abs(n)<=10000000))throw new InvalidDataException();return n;}
        public static MotionFrame Decode(byte[] bytes,int limit){
            using(var stream=new MemoryStream(bytes,false))using(var r=new BinaryReader(stream)){
                var f=new MotionFrame{Frame=r.ReadInt64()};int count=r.ReadByte();if(count>limit||f.Frame<1)throw new InvalidDataException();f.Ships=new Pose[count];
                for(int i=0;i<count;i++){
                    var p=new Pose{Id=r.ReadUInt32(),X=Number(r),Z=Number(r),Yaw=Number(r)};int n=r.ReadByte();if(n>MaxActors)throw new InvalidDataException();
                    p.Actors=new ActorPose[n];for(int j=0;j<n;j++)p.Actors[j]=new ActorPose{Id=r.ReadUInt32(),X=Number(r),Y=Number(r),Z=Number(r),Yaw=Number(r)};
                    f.Ships[i]=p;
                }
                if(stream.Position!=stream.Length)throw new InvalidDataException();return f;
            }
        }
        public static MotionFrame Read(BinaryReader r){int n=r.ReadUInt16();if(n<9||n>MaxBytes)throw new InvalidDataException();var bytes=r.ReadBytes(n);if(bytes.Length!=n)throw new EndOfStreamException();return Decode(bytes,255);}
    }
}
