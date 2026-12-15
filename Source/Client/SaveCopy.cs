using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Serialization;
using PajamaLlama.Persistence;
using HarmonyLib;

namespace FlotsamCoop {
    public sealed partial class Request {
        [Newtonsoft.Json.JsonIgnore] internal WorldPersistentData Frozen;
    }

    // Copy just the game's data contract before closing the persistence lifecycle. A snapshot
    // contains shared lists and ignored Unity references, so the live graph must never escape.
    internal static class SaveCopy {
        const BindingFlags Declared=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.DeclaredOnly;
        static readonly Dictionary<Type,Func<object,object>> plans=new Dictionary<Type,Func<object,object>>();
        static readonly Dictionary<Type,bool> immutable=new Dictionary<Type,bool>();
        static bool Plain(Type t){
            if(t==typeof(string)||t.IsPrimitive||t.IsEnum)return true;
            if(!t.IsValueType)return false;
            if(!immutable.TryGetValue(t,out bool ok))immutable[t]=ok=t.GetFields(Declared).All(f=>Plain(f.FieldType));
            return ok;
        }
        static int depth;
        static object Copy(object obj){
            if(obj==null)return null;
            if(depth>=128)throw new NotSupportedException("deep save contract");
            depth++;
            try{
                var t=obj.GetType();
                if(!plans.TryGetValue(t,out var plan))plans[t]=plan=Build(t);
                return plan(obj);
            }finally{depth--;}
        }
        public static WorldPersistentData Freeze(WorldPersistentData world)=>(WorldPersistentData)Copy(world);
        static object CopyArray<T>(object value){
            var a=(T[])value;var b=new T[a.Length];
            for(int i=0;i<a.Length;i++)b[i]=(T)Copy(a[i]);
            return b;
        }
        static object CopyList<T>(object value){
            var a=(List<T>)value;
            if(Plain(typeof(T)))return new List<T>(a);
            var b=new List<T>(a.Count);foreach(var item in a)b.Add((T)Copy(item));return b;
        }
        static Func<object,object> Collection(string name,Type item)=>(Func<object,object>)typeof(SaveCopy).GetMethod(name,BindingFlags.Static|BindingFlags.NonPublic).MakeGenericMethod(item).CreateDelegate(typeof(Func<object,object>));
        [ThreadStatic] static bool encoding;
        // Mono shares this generic getter. While writing a detached graph read the index
        // captured on the main thread, never the live entity (cleared from its clone).
        static bool FrozenIndex(ref int __result,int ___PersistentIndex){
            if(!encoding)return true;
            __result=___PersistentIndex;return false;
        }
        static readonly HashSet<IntPtr> patched=new HashSet<IntPtr>();
        static Func<object,object> ReferencePlan(Type t){
            var getter=t.GetProperty("Index",Declared).GetGetMethod(true);
            var index=t.GetField("PersistentIndex",Declared);
            var reference=t.GetField("_reference",Declared)??throw new NotSupportedException(t.FullName);
            var address=getter.MethodHandle.GetFunctionPointer();
            if(!patched.Contains(address)){
                new Harmony("local.flotsam.sharedsea").Patch(getter,prefix:new HarmonyMethod(typeof(SaveCopy),nameof(FrozenIndex)));
                patched.Add(address);patched.Add(getter.MethodHandle.GetFunctionPointer());
            }
            return src=>{
                var copy=FormatterServices.GetUninitializedObject(t);
                // Mono shares the generic Index getter between entity types. Resolve the live
                // object via its interface on Unity's thread, before any reference is cleared.
                int current=(reference.GetValue(src) as IPersistentReference)?.PersistentIndex??-1;
                index.SetValue(copy,current);
                try{
                    encoding=true;
                    if((int)getter.Invoke(copy,null)!=current)throw new NotSupportedException(t.FullName);
                }finally{encoding=false;}
                return copy;
            };
        }
        static Func<object,object> Build(Type t){
            if(Plain(t))return x=>x;
            if(t.IsGenericType&&t.GetGenericTypeDefinition()==typeof(PersistentReference<>.Reference))return ReferencePlan(t);
            if(t.IsArray&&t.GetArrayRank()==1){
                if(Plain(t.GetElementType()))return x=>((Array)x).Clone();
                return Collection(nameof(CopyArray),t.GetElementType());
            }
            if(t.IsGenericType&&t.GetGenericTypeDefinition()==typeof(List<>))return Collection(nameof(CopyList),t.GetGenericArguments()[0]);
            if(t.IsGenericType&&t.GetGenericTypeDefinition()==typeof(Dictionary<,>))return value=>{
                var dest=(IDictionary)Activator.CreateInstance(t);
                foreach(DictionaryEntry entry in (IDictionary)value)dest.Add(Copy(entry.Key),Copy(entry.Value));
                return dest;
            };
            if(typeof(UnityEngine.Object).IsAssignableFrom(t)||typeof(Delegate).IsAssignableFrom(t)||typeof(ISerializable).IsAssignableFrom(t)||t.IsPointer)throw new NotSupportedException(t.FullName);
            // Compile once per runtime type, including private readonly fields. Never execute a
            // constructor, property getter, Unity API or game serialization callback on a worker.
            var method=new DynamicMethod("FreezeData",typeof(object),new[]{typeof(object)},typeof(SaveCopy),true);
            var il=method.GetILGenerator();var destVar=il.DeclareLocal(typeof(object));
            il.Emit(OpCodes.Ldarg_0);il.Emit(OpCodes.Call,typeof(object).GetMethod("MemberwiseClone",Declared));il.Emit(OpCodes.Stloc,destVar);
            // A copied snapshot never subscribed to any game events. Its destructor must
            // not run game cleanup on a clone (e.g. landmark bearing listeners).
            if(t.GetMethod("Finalize",Declared)!=null){il.Emit(OpCodes.Ldloc,destVar);il.Emit(OpCodes.Call,typeof(GC).GetMethod(nameof(GC.SuppressFinalize)));}
            for(var c=t;c!=null&&c!=typeof(object)&&c!=typeof(ValueType);c=c.BaseType){
                bool contract=c.IsDefined(typeof(DataContractAttribute),false);
                if(!contract&&!c.IsSerializable||c.GetProperties(Declared).Any(p=>p.IsDefined(typeof(DataMemberAttribute),false)&&c.GetField("<"+p.Name+">k__BackingField",Declared)?.FieldType.IsValueType!=true)||c.GetMethods(Declared).Any(m=>m.IsDefined(typeof(OnSerializingAttribute),false)||m.IsDefined(typeof(OnSerializedAttribute),false)))throw new NotSupportedException(c.FullName);
                foreach(var f in c.GetFields(Declared)){
                    var ft=f.FieldType;
                    if(Plain(ft))continue;
                    il.Emit(OpCodes.Ldloc,destVar);il.Emit(t.IsValueType?OpCodes.Unbox:OpCodes.Castclass,t);
                    if(contract?!f.IsDefined(typeof(DataMemberAttribute),false):f.IsNotSerialized){
                        il.Emit(OpCodes.Ldflda,f);il.Emit(OpCodes.Initobj,ft);continue;
                    }
                    il.Emit(OpCodes.Ldarg_0);il.Emit(t.IsValueType?OpCodes.Unbox:OpCodes.Castclass,t);il.Emit(OpCodes.Ldfld,f);
                    if(ft.IsValueType)il.Emit(OpCodes.Box,ft);
                    il.Emit(OpCodes.Call,typeof(SaveCopy).GetMethod(nameof(Copy),BindingFlags.NonPublic|BindingFlags.Static));
                    il.Emit(ft.IsValueType?OpCodes.Unbox_Any:OpCodes.Castclass,ft);il.Emit(OpCodes.Stfld,f);
                }
            }
            il.Emit(OpCodes.Ldloc,destVar);il.Emit(OpCodes.Ret);
            return (Func<object,object>)method.CreateDelegate(typeof(Func<object,object>));
        }
        // Separate from the game's global serializer and its main-thread type cache.
        [ThreadStatic] static XmlObjectSerializer writer;
        public static byte[] Encode(WorldPersistentData snapshot){
            if(writer==null){
                var serializer=new Serializer(null);
                writer=(XmlObjectSerializer)HarmonyLib.AccessTools.Method(typeof(Serializer),"GetJsonSerializer").Invoke(serializer,new object[]{typeof(WorldPersistentData)});
            }
            using(var bytes=new MemoryStream()){
                try{encoding=true;writer.WriteObject(bytes,snapshot);}finally{encoding=false;}
                if(bytes.Length<2||bytes.Length>48*1024*1024)throw new InvalidDataException("浮城快照无效或过大");
                return bytes.ToArray();
            }
        }
    }
}
