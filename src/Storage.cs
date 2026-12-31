using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Runtime.InteropServices;

namespace Kite {
// UI-thread only. No polling of the configuration file, background worker,
// or periodic rewrites. The existing desk heartbeat checks pending changes.
internal sealed class PreferenceWriter {
    internal const int QuietMs=800;
    readonly Preferences prefs;
    readonly Func<string,bool> write;
    string committed;
    long due;
    bool pending,failed;
    internal PreferenceWriter(Preferences prefs,Func<string,bool> write=null){
        this.prefs=prefs;
        this.write=write??(text=>Preferences.Store(text));
        committed=prefs.Serialize();
    }
    internal void Changed(long now){pending=true;due=now+QuietMs;}
    internal bool Tick(long now){return !pending||now<due||Flush();}
    internal bool Flush(bool closing=false){
        if(!pending&&!(closing&&failed))return true;
        pending=false;
        string value=prefs.Serialize();
        if(String.Equals(value,committed,StringComparison.Ordinal)){failed=false;return true;}
        // A locked or full disk must never turn the heartbeat into a retry loop.
        failed=!write(value);
        if(!failed)committed=value;
        return !failed;
    }
}

internal static class Storage {
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
    static extern bool GetDiskFreeSpaceEx(string dir,out ulong free,out ulong total,out ulong unused);
    internal static void CheckSpace(string dir,long bytes){
        ulong free,total,unused;
        if(bytes>0&&GetDiskFreeSpaceEx(dir,out free,out total,out unused)&&free<(ulong)bytes)
            throw new IOException("没有足够的磁盘空间。");
    }
}

internal static class Log {
    static readonly ErrorLog errors=new ErrorLog(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Kite.log"));
    static readonly Stopwatch elapsed=Stopwatch.StartNew();
    internal static void Error(Exception ex){errors.Record(ex,elapsed.ElapsedMilliseconds);}
}

internal sealed class ErrorLog {
    internal const int FileLimit=128*1024,EntryLimit=2048,WindowMs=600000,MaxEntries=6;
    readonly string path;
    readonly Dictionary<string,long> recent=new Dictionary<string,long>();
    internal ErrorLog(string path){this.path=path;}
    internal void Record(Exception ex,long now){
        // Account for failed attempts too. An unwritable log must not be retried
        // for each frame, even when a decoder keeps raising new exceptions.
        try{
            lock(recent){
                string msg=ex.Message??"";
                string key=ex.GetType().FullName+"|"+ex.HResult+"|"+msg.Substring(0,Math.Min(256,msg.Length));
                long seen;
                if(recent.TryGetValue(key,out seen)&&now-seen<WindowMs)return;
                if(recent.Count>=MaxEntries){
                    string expired=null;
                    foreach(var pair in recent)if(now-pair.Value>=WindowMs){expired=pair.Key;break;}
                    if(expired==null)return;
                    recent.Remove(expired);
                }
                recent[key]=now;
                string line=DateTime.Now.ToString("s",CultureInfo.InvariantCulture)+" "+ex;
                if(line.Length>EntryLimit)line=line.Substring(0,EntryLimit);
                byte[] record=new byte[EntryLimit];
                int chars,used;bool complete;
                Encoding.UTF8.GetEncoder().Convert(line.ToCharArray(),0,line.Length,record,0,EntryLimit-2,true,out chars,out used,out complete);
                record[used++]=13;record[used++]=10;
                if(File.Exists(path)&&(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)return;
                using(var file=new FileStream(path,FileMode.OpenOrCreate,FileAccess.Write,FileShare.Read)){
                    if(file.Length+used>FileLimit)file.SetLength(0);
                    file.Seek(0,SeekOrigin.End);
                    file.Write(record,0,used);
                }
            }
        }catch(Exception){}
    }
}
}
