using System;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Media.Control;
using Windows.Storage.Streams;
using Session=Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using Manager=Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;

namespace Kite {
// Only the current system media session is used. The render path never calls
// the player. Cross-thread event callbacks only mark a pending refresh.
internal sealed class IslandMedia : IDisposable {
    Manager manager;
    Session session;
    int change=1,metadata=1;
    bool reading,command,disposed,attempted;
    volatile bool timeline;
    internal bool Available,Playing,CanToggle,CanNext,CanPrevious,Unavailable;
    internal string Title="",Artist="";
    internal Bitmap Cover;
    internal double Duration,Offset,Rate=1;
    internal long Stamp;
    internal int Version;

    // The OS ships the component winmd files, without the combined SDK
    // Windows.winmd required by WindowsRuntimeSystemExtensions.AsTask.
    static Task<T> Read<T>(IAsyncOperation<T> job){
        var pending=new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        job.Completed=delegate(IAsyncOperation<T> result,AsyncStatus status){
            try{pending.TrySetResult(result.GetResults());}
            catch(Exception ex){pending.TrySetException(ex);}
            finally{try{result.Close();}catch{}}
        };
        return pending.Task;
    }
    void Source(Manager m,CurrentSessionChangedEventArgs e){Mark(true);}
    void Info(Session s,MediaPropertiesChangedEventArgs e){Mark(true);}
    void State(Session s,PlaybackInfoChangedEventArgs e){Mark(false);}
    void Progress(Session s,TimelinePropertiesChangedEventArgs e){if(timeline)Mark(false);}
    internal void ShowTimeline(bool visible){
        if(visible==timeline)return;
        timeline=visible;
        if(visible&&session!=null)Mark(false);
    }
    void Mark(bool details){
        if(details)Interlocked.Exchange(ref metadata,1);
        Interlocked.Exchange(ref change,1);
    }
    internal double Position(long now){
        double elapsed=Playing?Math.Max(0,now-Stamp)*Rate*.001:0;
        return Math.Max(0,Math.Min(Duration,Offset+elapsed));
    }
    static string Short(string text){
        if(String.IsNullOrWhiteSpace(text))return "";
        if(text.Length>200)text=text.Substring(0,200);
        return text.Replace('\r',' ').Replace('\n',' ').Trim();
    }
    static async Task<Bitmap> Thumbnail(IRandomAccessStreamReference reference){
        if(reference==null)return null;
        try{
            using(var stream=await Read(reference.OpenReadAsync())){
                if(stream.Size<12||stream.Size>512*1024)return null;
                uint length=(uint)stream.Size;
                using(var reader=new DataReader(stream)){
                    if(await Read<uint>(reader.LoadAsync(length))!=length)return null;
                    var bytes=new byte[length];reader.ReadBytes(bytes);
                    using(var data=new MemoryStream(bytes,false))
                    using(var image=Image.FromStream(data,false,false)){
                        if(image.Width>2048||image.Height>2048)return null;
                        int size=Math.Min(image.Width,image.Height);
                        var thumb=new Bitmap(128,128);
                        try{
                            using(var g=Graphics.FromImage(thumb)){
                                Art.Quality(g);
                                g.DrawImage(image,new Rectangle(0,0,128,128),(image.Width-size)/2,(image.Height-size)/2,size,size,GraphicsUnit.Pixel);
                            }
                            return thumb;
                        }catch{thumb.Dispose();throw;}
                    }
                }
            }
        }catch{return null;}
    }
    void ClearCover(){
        if(Cover!=null)Cover.Dispose();
        Cover=null;Title=Artist="";
    }
    void Detach(){
        if(session!=null){
            try{session.PlaybackInfoChanged-=State;}catch{}
            try{session.MediaPropertiesChanged-=Info;}catch{}
            try{session.TimelinePropertiesChanged-=Progress;}catch{}
        }
        session=null;Available=Playing=CanToggle=CanNext=CanPrevious=false;
        Duration=Offset=0;ClearCover();
    }
    internal void Retry(){
        if(manager==null)attempted=false;
        Mark(true);
    }
    // Called by the existing UI heartbeat. No WinRT reads on idle ticks.
    internal void Tick(long now){
        if(disposed||reading||Volatile.Read(ref change)==0)return;
        Interlocked.Exchange(ref change,0);
        Refresh(now);
    }
    async void Refresh(long now){
        reading=true;
        try{
            if(!attempted){
                attempted=true;
                var result=await Read(Manager.RequestAsync());
                if(disposed)return;
                manager=result;
                manager.CurrentSessionChanged+=Source;
            }
            if(manager==null){Unavailable=true;return;}
            var current=manager.GetCurrentSession();
            bool fresh=Interlocked.Exchange(ref metadata,0)!=0;
            if(current!=session){
                Detach();session=current;fresh=true;
                if(session!=null){
                    session.PlaybackInfoChanged+=State;
                    session.MediaPropertiesChanged+=Info;
                    session.TimelinePropertiesChanged+=Progress;
                }
            }
            Unavailable=false;
            if(current==null)return;
            var status=current.GetPlaybackInfo();
            if(status==null){Available=false;return;}
            Playing=status.PlaybackStatus==GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            Available=status.PlaybackStatus!=GlobalSystemMediaTransportControlsSessionPlaybackStatus.Closed;
            var keys=status.Controls;
            CanToggle=keys.IsPlayPauseToggleEnabled||(Playing?keys.IsPauseEnabled:keys.IsPlayEnabled);
            CanNext=keys.IsNextEnabled;CanPrevious=keys.IsPreviousEnabled;
            Rate=status.PlaybackRate??1;
            Duration=Offset=0;Stamp=now;
            try{
                var line=current.GetTimelineProperties();
                if(line!=null){
                    Duration=Math.Max(0,line.EndTime.TotalSeconds-line.StartTime.TotalSeconds);
                    Offset=line.Position.TotalSeconds-line.StartTime.TotalSeconds;
                    double lag=(DateTimeOffset.UtcNow-line.LastUpdatedTime).TotalSeconds;
                    if(Playing&&lag>0&&lag<86400)Offset+=lag*Rate;
                }
            }catch{}
            if(fresh){
                var details=await Read(current.TryGetMediaPropertiesAsync());
                if(disposed||current!=session||details==null)return;
                ClearCover();
                Title=Short(details.Title);Artist=Short(details.Artist);
                if(Artist.Length==0)Artist=Short(details.AlbumTitle);
                Bitmap cover=null;
                try{cover=await Thumbnail(details.Thumbnail);}catch{}
                if(disposed||session!=current||Volatile.Read(ref metadata)!=0){
                    if(cover!=null)cover.Dispose();
                }else Cover=cover;
            }
        }catch{
            if(!disposed){Detach();Unavailable=true;}
        }finally{reading=false;Version++;}
    }
    internal async void Send(int direction){
        if(command||disposed||!Available||session==null)return;
        if(direction<0?!CanPrevious:direction>0?!CanNext:!CanToggle)return;
        command=true;
        try{
            var target=session;
            if(direction<0)await Read(target.TrySkipPreviousAsync());
            else if(direction>0)await Read(target.TrySkipNextAsync());
            else if(target.GetPlaybackInfo().Controls.IsPlayPauseToggleEnabled)
                await Read(target.TryTogglePlayPauseAsync());
            else if(Playing)await Read(target.TryPauseAsync());
            else await Read(target.TryPlayAsync());
        }catch{}finally{command=false;Mark(false);}
    }
    public void Dispose(){
        disposed=true;Detach();
        if(manager!=null){try{manager.CurrentSessionChanged-=Source;}catch{}manager=null;}
    }
}
}
