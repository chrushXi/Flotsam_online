using Microsoft.Data.Sqlite;
using System.Security.Cryptography;
using System.IO.Compression;
using Newtonsoft.Json.Linq;

namespace FlotsamCoop;

public sealed class Store:IDisposable
{
    readonly SqliteConnection db;
    SqliteTransaction tx;
    public readonly string PathName;
    public Store(string dir)
    {
        Directory.CreateDirectory(dir);
        PathName=Path.Combine(dir,"ocean.db");
        db=Open(PathName);
        Exec("""
        PRAGMA journal_mode=WAL; PRAGMA secure_delete=ON; PRAGMA synchronous=FULL; PRAGMA busy_timeout=3000;
        CREATE TABLE IF NOT EXISTS ocean (id INTEGER PRIMARY KEY CHECK(id=1), world TEXT,seed INTEGER, elapsed REAL, template BLOB);
        CREATE TABLE IF NOT EXISTS ships (id TEXT PRIMARY KEY, slot INTEGER UNIQUE, name TEXT COLLATE NOCASE UNIQUE, identity TEXT UNIQUE,
            dead INTEGER DEFAULT 0, data BLOB, extra TEXT, state TEXT, updated INTEGER DEFAULT 0);
        CREATE TABLE IF NOT EXISTS navigation (ship TEXT PRIMARY KEY, marks TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS away (id INTEGER PRIMARY KEY, ship TEXT NOT NULL, start INTEGER NOT NULL, end INTEGER);
        CREATE INDEX IF NOT EXISTS away_ship ON away(ship,id DESC);
        CREATE UNIQUE INDEX IF NOT EXISTS away_current ON away(ship) WHERE end IS NULL;
        CREATE TABLE IF NOT EXISTS away_stock (trip INTEGER PRIMARY KEY, since INTEGER NOT NULL, partial INTEGER NOT NULL, stock TEXT NOT NULL);
        CREATE TRIGGER IF NOT EXISTS prune_away_stock AFTER DELETE ON away BEGIN DELETE FROM away_stock WHERE trip=OLD.id; END;
        CREATE TABLE IF NOT EXISTS earnings (trip INTEGER,kind TEXT,item TEXT,qty INTEGER NOT NULL,PRIMARY KEY(trip,kind,item));
        CREATE TABLE IF NOT EXISTS industry (ship TEXT PRIMARY KEY, progress TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS tiles (idx INTEGER PRIMARY KEY, layout TEXT);
        CREATE TABLE IF NOT EXISTS density (tile INTEGER PRIMARY KEY, debris INTEGER, islands INTEGER);
        CREATE TABLE IF NOT EXISTS options (name TEXT PRIMARY KEY, value INTEGER NOT NULL);
        CREATE TABLE IF NOT EXISTS bonus (player TEXT NOT NULL, item TEXT NOT NULL, amount INTEGER NOT NULL CHECK(amount>=0), PRIMARY KEY(player,item));
        CREATE TABLE IF NOT EXISTS claimed (seq INTEGER PRIMARY KEY AUTOINCREMENT, id TEXT UNIQUE, owner TEXT);
        CREATE TABLE IF NOT EXISTS trades (id TEXT PRIMARY KEY, receipt TEXT, finished INTEGER);
        CREATE TABLE IF NOT EXISTS addresses (id TEXT PRIMARY KEY, ip TEXT);
        CREATE TABLE IF NOT EXISTS bans (ip TEXT PRIMARY KEY, note TEXT, since INTEGER);
        CREATE TABLE IF NOT EXISTS changes (id TEXT PRIMARY KEY, player TEXT,item TEXT,quantity INTEGER, status TEXT,created INTEGER);
        CREATE TABLE IF NOT EXISTS events (seq INTEGER PRIMARY KEY AUTOINCREMENT, stamp INTEGER, kind TEXT, message TEXT);
        CREATE INDEX IF NOT EXISTS events_by_kind ON events(kind,seq);
        CREATE TABLE IF NOT EXISTS samples (stamp INTEGER PRIMARY KEY, cpu REAL, memory REAL, online INTEGER, rss REAL);
        CREATE TABLE IF NOT EXISTS invites (name TEXT PRIMARY KEY, created INTEGER);
        CREATE TABLE IF NOT EXISTS archive (ship TEXT, data BLOB, extra TEXT, died INTEGER);
        """);
        Exec("INSERT OR IGNORE INTO ocean VALUES (1,$0,$1,0,null)",Guid.NewGuid().ToString("N"),RandomNumberGenerator.GetInt32(1,int.MaxValue));
    }
    internal Store(Store source,bool readOnly){
        if(!readOnly)throw new ArgumentException(nameof(readOnly));
        PathName=source.PathName;
        db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=PathName,Pooling=false,Mode=SqliteOpenMode.ReadOnly,DefaultTimeout=1}.ToString());
        db.Open();Exec("PRAGMA query_only=ON");
    }
    static SqliteConnection Open(string path){
        var connection=new SqliteConnection(new SqliteConnectionStringBuilder { DataSource=path,Pooling=false,DefaultTimeout=90 }.ToString());
        connection.Open();return connection;
    }
    // Independent WAL connection for the journal thread. Never share a transaction or run migrations here.
    internal Store(Store source){PathName=source.PathName;db=Open(PathName);Exec("PRAGMA secure_delete=ON; PRAGMA busy_timeout=3000");}
    SqliteCommand Cmd(string sql,params object[] args)
    {
        var c=db.CreateCommand();c.Transaction=tx;c.CommandText=sql;
        for(int i=0;i<args.Length;i++)c.Parameters.AddWithValue("$"+i,args[i]??DBNull.Value);
        return c;
    }
    public void Exec(string sql,params object[] args){using var c=Cmd(sql,args);c.ExecuteNonQuery();}
    public object One(string sql,params object[] args){using var c=Cmd(sql,args);var x=c.ExecuteScalar();return x is DBNull?null:x;}
    public List<T> Rows<T>(string sql,Func<SqliteDataReader,T> map,params object[] args)
    {
        using var c=Cmd(sql,args);using var r=c.ExecuteReader();var list=new List<T>();while(r.Read())list.Add(map(r));return list;
    }
    public void Atomic(Action action)
    {
        using var t=db.BeginTransaction();tx=t;
        try{action();t.Commit();}finally{tx=null;}
    }
    public void Backup(string file)
    {
        if(File.Exists(file))throw new IOException("Backup file already exists");
        using var copy=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=file,Pooling=false}.ToString());copy.Open();db.BackupDatabase(copy);
    }
    internal void PinSnapshot(){
        tx=db.BeginTransaction(deferred:true);
        // Pin this WAL revision before releasing the game lock. All tables now share one instant.
        try{One("SELECT world FROM main.ocean");}
        catch{tx.Dispose();tx=null;throw;}
    }
    internal void FinishSnapshot(){
        var current=tx;tx=null;
        using(current)current.Commit();
    }
    public void Dispose(){tx?.Dispose();db.Dispose();}
}

public static class Snapshots
{
    // Only the inner, current JSON snapshot. Never accept legacy binary save files.
    public static long? Check(byte[] data,string extra)
    {
        if(data==null || data.Length is <18 or >Wire.MaxSave || data[0]!=31 || data[1]!=139 || extra?.Length>768000)throw new InvalidDataException("invalid snapshot");
        using var src=new GZipStream(new MemoryStream(data),CompressionMode.Decompress);
        using var ms=new MemoryStream();var tmp=new byte[32768];int n;
        while((n=src.Read(tmp,0,tmp.Length))!=0){if(ms.Length+n>48*1024*1024)throw new InvalidDataException("expanded snapshot limit");ms.Write(tmp,0,n);}
        var json=JObject.Parse(System.Text.Encoding.UTF8.GetString(ms.GetBuffer(),0,(int)ms.Length));
        if(json["GameWorld"]?["_tiles"] is not JArray {Count:>0} || json["Communities"] is not JArray a || !a.Any(v=>(int?)v["Type"]==1) || json["GameTime"]?["Days"] is not JArray {Count:>0} || json["PersistentProperties"]==null)throw new InvalidDataException("world data incomplete");
        // Only count storage in actual buildings, never loose items or incoming transports.
        var town=a.First(v=>(int?)v["Type"]==1);
        if(town["Buildables"] is not JArray buildings)return null;
        long count=0;
        foreach(var building in buildings){
            if(building["Inventory"]?["_subInventories"] is not JArray slots)continue;
            foreach(var slot in slots)if((int?)slot["SubInventoryType"]==0&&slot["Items"] is JArray items)count+=items.Count;
        }
        return count;
    }
}
