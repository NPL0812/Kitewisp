// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace Kite {
// A signed, bounded, UTF-8 manifest. Neither a redirect nor the release
// description can specify an executable path, command line or package URL.
internal sealed class UpdateRelease {
    internal const int ManifestLimit=65536,FileLimit=64*1024*1024;
    const string Modulus="m3xrb2N3YnwOxg14c5Gz1WdhU3rusDYJc/zehrwNdbnMVuSWFVK28yQsvAEEpKRkM0u0/dRF8DKBog2KwM21JrJG+6zvvJlBCdqeanTaCDY/cKGtLojPKPq8T3oaE1g+Vy3l+F6XyiBqub5nYMaJY8DLKCCVIKosXp/oCBjnoUfCLz/sEtsj4XxIG67jsinqntvsVKfDQ6yxyZX+HBeViN96fJJyPVic7UIvHXw8+t0Tw/z5KQkc2Y5IiTwH2gHQYS8cCkchhp2ajtUoOy0muevq/m9np9XJqX46W58331Xw4DgHdktrJ6jnd6cB1nF5w4/lhs+PbSsQllUVb+5+GRe3Is1dzvxnym54PLD4i0OoUx6FOEFavdgwKN6gEWZwrgJMmtkQAx1sBgN89uyest6rCZ1FKVTcGkhulAl1N3pjNP7oEIUMEy5cUZ74DuVKJcCNfbvyy00SbAM05lsy+6mfVJ4wobu/D86CsXuI7vnsJqn3yoQuZStSh0UfIYBd";
    internal readonly string Version,Notes,Digest;
    internal readonly int Size;
    internal readonly byte[] Manifest;
    UpdateRelease(string[] fields,int size,byte[] manifest){
        Version=fields[1];Size=size;Digest=fields[3];Notes=fields[4].Trim();Manifest=manifest;
    }
    internal static bool ValidVersion(string text){
        System.Version v;
        return System.Version.TryParse(text,out v)&&v.Build>=0&&v.Revision<0&&v.Major<65535&&
            v.Minor<65535&&v.Build<65535&&v.ToString()==text;
    }
    internal bool Newer {get{return new System.Version(Version)>new System.Version(Brand.Version);}}
    internal static UpdateRelease Parse(byte[] data){
        using(var rsa=new RSACryptoServiceProvider()){
            rsa.PersistKeyInCsp=false;
            rsa.ImportParameters(new RSAParameters{Modulus=Convert.FromBase64String(Modulus),Exponent=new byte[]{1,0,1}});
            return Verify(data,rsa);
        }
    }
    internal static UpdateRelease Verify(byte[] data,RSA rsa){
        int n=rsa.KeySize/8;
        if(data==null||data.Length<=n||data.Length>ManifestLimit)throw Invalid();
        var signature=new byte[n];
        Buffer.BlockCopy(data,0,signature,0,n);
        if(!rsa.VerifyData(data,n,data.Length-n,signature,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1))throw Invalid();
        string[] fields=new UTF8Encoding(false,true).GetString(data,n,data.Length-n).Split(new[]{'\n'},5);
        int size;
        if(fields.Length!=5||fields[0]!="Kitewisp/windows-x64/1"||!ValidVersion(fields[1])||
            !int.TryParse(fields[2],NumberStyles.None,CultureInfo.InvariantCulture,out size)||size<1||size>FileLimit||
            fields[3].Length!=64||fields[4].IndexOf('\0')>=0)throw Invalid();
        foreach(char c in fields[3])if(!Uri.IsHexDigit(c))throw Invalid();
        return new UpdateRelease(fields,size,data);
    }
    static InvalidDataException Invalid(){return new InvalidDataException("更新清单无效或签名不匹配，已停止更新。");}
    internal void Validate(string file){
        using(var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read))
        using(var sha=SHA256.Create()){
            if(stream.Length!=Size||!String.Equals(BitConverter.ToString(sha.ComputeHash(stream)).Replace("-",""),Digest,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("更新文件不完整或校验失败，请重新下载。");
            var info=FileVersionInfo.GetVersionInfo(file);
            if(info.ProductName!=Brand.Name||info.ProductVersion!=Version)
                throw new InvalidDataException("更新文件版本不匹配。");
        }
    }
}

internal static class UpdateFeed {
    const string Releases="https://github.com/NPL0812/Kitewisp/releases/";
    internal static bool Allowed(Uri uri){
        if(!uri.IsAbsoluteUri||uri.Scheme!="https"||!uri.IsDefaultPort||uri.UserInfo.Length!=0)return false;
        return uri.Host=="github.com"||uri.Host=="release-assets.githubusercontent.com"||
            uri.Host=="objects.githubusercontent.com"||uri.Host=="github-releases.githubusercontent.com";
    }
    internal static UpdateRelease Check(CancellationToken token){
        for(int attempt=0;;attempt++){
            try{
                using(var data=new MemoryStream()){
                    if(!Fetch(Releases+"latest/download/Kitewisp.update",data,0,null,token))return null;
                    token.ThrowIfCancellationRequested();
                    return UpdateRelease.Parse(data.ToArray());
                }
            }catch(WebException e){
                if(attempt!=0||e.Status==WebExceptionStatus.ProtocolError||e.Status==WebExceptionStatus.TrustFailure)throw;
                if(token.WaitHandle.WaitOne(850))token.ThrowIfCancellationRequested();
            }
        }
    }
    internal static void Download(UpdateRelease item,Stream output,Action<int> progress,CancellationToken token){
        if(!item.Newer)throw new InvalidDataException("此版本无需更新。");
        if(!Fetch(Releases+"download/v"+item.Version+"/Kitewisp.exe",output,item.Size,progress,token))
            throw new InvalidDataException("此版本的安装文件暂不可用，请稍后重试。");
    }
    static bool Fetch(string url,Stream output,int size,Action<int> progress,CancellationToken token){
        // Standalone .NET Framework executables may inherit the legacy TLS default.
        ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
        var uri=new Uri(url);
        for(int redirects=0;redirects<=5;redirects++){
            token.ThrowIfCancellationRequested();
            if(!Allowed(uri))throw new InvalidDataException("更新地址不受信任。");
            var request=(HttpWebRequest)WebRequest.Create(uri);
            request.UserAgent=Brand.Name+"/"+Brand.Version;
            request.AllowAutoRedirect=false;
            request.Timeout=15000;request.ReadWriteTimeout=20000;
            request.CachePolicy=new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
            using(token.Register(request.Abort)){
                HttpWebResponse response;
                try{response=(HttpWebResponse)request.GetResponse();}
                catch(WebException ex){
                    using(var error=ex.Response as HttpWebResponse){
                        token.ThrowIfCancellationRequested();
                        if(error!=null&&error.StatusCode==HttpStatusCode.NotFound)return false;
                        throw;
                    }
                }
                using(response){
                    int status=(int)response.StatusCode;
                    if(status==301||status==302||status==303||status==307||status==308){
                        Uri next;
                        if(!Uri.TryCreate(uri,response.Headers["Location"],out next))throw new InvalidDataException("无效的更新地址。");
                        uri=next;continue;
                    }
                    if(status!=200||response.ContentLength>(size>0?size:UpdateRelease.ManifestLimit)||
                        (size>0&&response.ContentLength>=0&&response.ContentLength!=size))
                        throw new InvalidDataException("更新文件大小或响应异常。");
                    using(var input=response.GetResponseStream())Copy(input,output,size,progress,token);
                    return true;
                }
            }
        }
        throw new InvalidDataException("更新请求重定向次数过多。");
    }
    internal static void Copy(Stream input,Stream output,int size,Action<int> progress,CancellationToken token){
        int total=0,last=-1,limit=size>0?size:UpdateRelease.ManifestLimit;
        var buffer=new byte[32768];
        while(true){
            token.ThrowIfCancellationRequested();
            int count=input.Read(buffer,0,buffer.Length);
            token.ThrowIfCancellationRequested();
            if(count==0)break;
            total+=count;
            if(total>limit)throw new InvalidDataException("更新文件超出预期大小。");
            output.Write(buffer,0,count);
            if(size>0&&progress!=null){
                int percent=(int)(total*100L/size);
                if(percent!=last){progress(percent);last=percent;}
            }
        }
        if(size>0&&total!=size)throw new InvalidDataException("下载中断，请重试。");
    }
}
}
