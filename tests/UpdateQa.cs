using System;
using System.IO;
using System.IO.Compression;
using System.Threading;
using System.Web.Script.Serialization;

#if NEXT
[assembly: System.Reflection.AssemblyVersion("1.2.0.0")]
#else
[assembly: System.Reflection.AssemblyVersion("1.1.0.0")]
#endif
namespace Playtick {
    // Standalone fixture compiled twice. Neither build loads the real tray,
    // a user's profile, the network, or a remote executable.
    static class Program {
        static void ExpectInvalid(Action call) {
            try {call();} catch (InvalidDataException) {return;}
            throw new Exception("Invalid update accepted");
        }
        static void Main(string[] args) {
            Directory.SetCurrentDirectory(AppDomain.CurrentDomain.BaseDirectory);
            try {
                if (args.Length>0 && args[0]=="--apply-update") {
                    UpdateInstaller.Apply(args);
                    return;
                }
                if (args.Length>0) {
                    if (File.Exists("simulate-startup-failure") && Release.Current.Minor==2) {
                        Environment.ExitCode=1;return;
                    }
                    UpdateInstaller.CleanupAfterRestart(args);
                    File.WriteAllText("restarted",Release.Current+" "+String.Join(" ",args));
                    Thread.Sleep(7100);
                    File.WriteAllText("complete","ok");
                    return;
                }
                // Force the exact sharing conflict seen during a fast rollback.
                File.WriteAllText("locked.old","old");
                File.WriteAllText("locked.new","new");
                try {
                    UpdateInstaller.Replace("locked.new","locked.old","locked.bak",delegate {
                        var held=File.Open("locked.old",FileMode.Open,FileAccess.Read,FileShare.Read);
                        ThreadPool.QueueUserWorkItem(_=>{Thread.Sleep(400);held.Dispose();});
                        return false;
                    });
                    throw new Exception("rollback should report the failed launch");
                } catch (IOException) {
                    if (File.ReadAllText("locked.old")!="old" || File.Exists("locked.new")) throw;
                }
                byte[] package;
                using (var stream=new MemoryStream()) {
                    using (var zip=new ZipArchive(stream,ZipArchiveMode.Create,true)) {
                        using (var dest=zip.CreateEntry("Playtick.exe").Open())
                        using (var next=File.OpenRead("candidate.bin")) next.CopyTo(dest);
                        zip.CreateEntry("../never-extract.txt");
                    }
                    package=stream.ToArray();
                }
                string metadata=new JavaScriptSerializer().Serialize(new {
                    tag_name="v1.2.0",draft=false,prerelease=false,assets=new[]{new {
                        name=Release.Package,size=package.Length,
                        digest="sha256:"+Release.Hash(new MemoryStream(package)),
                        browser_download_url="https://github.com/"+Release.Repo+"/releases/download/v1.2.0/"+Release.Package
                    }}
                });
                var update=Release.Parse(metadata,Release.Current);
                if (Release.Parse(metadata,new Version(1,2,0,0))!=null ||
                    Release.Parse(metadata,new Version(1,3,0,0))!=null ||
                    Release.Parse(metadata.Replace("false","true"),Release.Current)!=null) throw new Exception("version check");
                ExpectInvalid(()=>Release.Parse(metadata.Replace("github.com","example.com"),Release.Current));
                ExpectInvalid(()=>Release.Parse(metadata.Replace("sha256:",""),Release.Current));
                var altered=(byte[])package.Clone();altered[9]^=1;
                ExpectInvalid(()=>update.Extract(altered,"wrong-hash.bin"));
                var wrong=Release.Parse(metadata.Replace("v1.2.0","v1.3.0"),Release.Current);
                ExpectInvalid(()=>wrong.Extract(package,"wrong-version.bin"));
                UpdateInstaller.Prepare(update,package,true);
            } catch (Exception ex) {
                File.WriteAllText("failure.log",ex.ToString());Environment.ExitCode=2;
            }
        }
    }
}
