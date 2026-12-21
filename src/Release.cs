using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace Playtick {
    sealed class Release {
        internal const string Repo="SashaMelbourne/playtick";
        internal const string Package="Playtick-win-x64.zip";
        internal const int Limit=64*1024*1024;
        internal static readonly Version Current=typeof(Program).Assembly.GetName().Version;
        internal class Asset {
            public string name {get;set;}
            public string browser_download_url {get;set;}
            public string digest {get;set;}
            public long size {get;set;}
        }
        internal class Page {
            public string tag_name {get;set;}
            public bool draft {get;set;}
            public bool prerelease {get;set;}
            public Asset[] assets {get;set;}
        }
        public readonly Version Version;
        readonly Asset asset;
        Release(Version version,Asset file) {Version=version;asset=file;}

        internal static Release Parse(string text,Version current) {
            var page=new JavaScriptSerializer().Deserialize<Page>(text);
            if (page==null || page.draft || page.prerelease) return null;
            Version version;
            if (!Regex.IsMatch(page.tag_name??"", @"^v[0-9]{1,5}\.[0-9]{1,5}\.[0-9]{1,5}\z") ||
                !Version.TryParse(page.tag_name.Substring(1)+".0",out version)) throw new InvalidDataException();
            if (version<=current) return null;
            var file=(page.assets??new Asset[0]).SingleOrDefault(a=>a.name==Package);
            string url="https://github.com/"+Repo+"/releases/download/"+page.tag_name+"/"+Package;
            if (file==null || file.size<=0 || file.size>Limit || file.browser_download_url!=url ||
                !Regex.IsMatch(file.digest??"", @"^sha256:[0-9a-f]{64}\z")) throw new InvalidDataException();
            return new Release(version,file);
        }

        static byte[] Get(string url,int max,bool archive) {
            // Standalone Framework builds can otherwise use legacy TLS defaults.
            if (ServicePointManager.SecurityProtocol!=SecurityProtocolType.SystemDefault)
                ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
            var uri=new Uri(url);
            for (int i=0;i<4;i++) {
                var request=(HttpWebRequest)WebRequest.Create(uri);
                request.UserAgent="Playtick/"+Current.ToString(3);
                request.Accept=archive?"application/octet-stream":"application/vnd.github+json";
                request.AllowAutoRedirect=false;
                request.Timeout=request.ReadWriteTimeout=archive?45000:12000;
                using (var response=(HttpWebResponse)request.GetResponse()) {
                    int code=(int)response.StatusCode;
                    if (code>=300 && code<400 && archive) {
                        uri=new Uri(uri,response.Headers["Location"]);
                        if (uri.Scheme!="https" || !uri.IsDefaultPort || uri.UserInfo!="" ||
                            (uri.Host!="release-assets.githubusercontent.com" && uri.Host!="objects.githubusercontent.com"))
                            throw new InvalidDataException();
                        continue;
                    }
                    if (code!=200 || response.ContentLength>max) throw new InvalidDataException();
                    using (var stream=response.GetResponseStream())
                    using (var bytes=new MemoryStream()) {
                        CopyBounded(stream,bytes,max);
                        return bytes.ToArray();
                    }
                }
            }
            throw new InvalidDataException();
        }
        static void CopyBounded(Stream input,Stream output,long limit) {
            int read;
            var buffer=new byte[65536];
            while ((read=input.Read(buffer,0,buffer.Length))>0) {
                if ((limit-=read)<0) throw new InvalidDataException();
                output.Write(buffer,0,read);
            }
        }
        public static Release Latest() {
            return Parse(Encoding.UTF8.GetString(Get("https://api.github.com/repos/"+Repo+"/releases/latest",1024*1024,false)),Current);
        }
        public byte[] Download() {
            var bytes=Get(asset.browser_download_url,(int)asset.size,true);
            Verify(bytes);
            return bytes;
        }
        internal static string Hash(Stream stream) {
            using (var hash=SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-","").ToLowerInvariant();
        }
        void Verify(byte[] bytes) {
            using (var stream=new MemoryStream(bytes,false))
                if (bytes.LongLength!=asset.size || asset.digest!="sha256:"+Hash(stream)) throw new InvalidDataException();
        }
        public void Extract(byte[] bytes,string path) {
            Verify(bytes);
            using (var archive=new ZipArchive(new MemoryStream(bytes,false),ZipArchiveMode.Read)) {
                // Never extract paths supplied by the release. All runtime
                // dependencies, artwork and UI resources are in this one file.
                var entry=archive.Entries.SingleOrDefault(e=>e.FullName=="Playtick.exe");
                if (entry==null || entry.Length<1 || entry.Length>Limit) throw new InvalidDataException();
                using (var input=entry.Open())
                using (var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                    CopyBounded(input,output,entry.Length);
                    if (output.Length!=entry.Length) throw new InvalidDataException();
                }
            }
            var binary=AssemblyName.GetAssemblyName(path);
            if (binary.Name!="Playtick" || binary.Version!=Version) throw new InvalidDataException();
        }
    }
}
