using System; using System.Collections.Generic; using System.Diagnostics; using System.IO; using System.IO.Compression; using System.Linq; using System.Net; using System.Text; using System.Threading;
namespace Theseus {
  public static class ModFile {
    static readonly string[] Ids={"fabric.mod.json","quilt.mod.json","META-INF/mods.toml","META-INF/neoforge.mods.toml","mcmod.info"};
    public static bool IsJar(string p){ return p.EndsWith(".jar",StringComparison.OrdinalIgnoreCase); }
    // In Downloads a jar needs a mod ID file to count. In a mods folder every jar counts: some loaders run jars that have none.
    public static bool HasId(string p){ try{ using(var z=ZipFile.OpenRead(p)) return z.Entries.Any(e=>Ids.Contains(e.FullName)); }catch{ return false; } }
    public static bool Whole(string p){ try{ using(var f=new FileStream(p,FileMode.Open,FileAccess.Read,FileShare.Read)){ if(f.Length<22)return false; int n=(int)Math.Min(f.Length,65557); var b=new byte[n]; f.Seek(-n,SeekOrigin.End); int r=0; while(r<n){int k=f.Read(b,r,n-r); if(k<=0)break; r+=k;}
        for(int i=n-22;i>=0;i--) if(b[i]==0x50&&b[i+1]==0x4b&&b[i+2]==5&&b[i+3]==6) return true; } }catch{} return false; }
  }
  public sealed class CheckerResult { public bool Done; public string Level="",Label="",Why="",Error=""; public int Score,Mb; public bool Incomplete; public double Seconds; }
  public sealed class Checker { readonly Settings s; public Checker(Settings s){this.s=s;}
    public CheckerResult Run(string jar,string workDir){
      // The opener only ever sees a private copy with a plain name, so it needs no access to the user's folders.
      Directory.CreateDirectory(workDir); string copy=Path.Combine(workDir,"mod.jar"); var w=Stopwatch.StartNew();
      try{ File.Copy(jar,copy,true);
        var i=new ProcessStartInfo(s.Node,"--permission --max-old-space-size="+s.ScanMB+" --allow-fs-read=\""+s.Host+"\" --allow-fs-read=\""+s.Checker+"\" --allow-fs-read=\""+copy+"\" \""+s.Host+"\" \""+s.Checker+"\" \""+copy+"\""){UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=true,WorkingDirectory=workDir};
        i.EnvironmentVariables.Clear(); i.EnvironmentVariables["PATH"]=Environment.GetEnvironmentVariable("PATH");
        using(var p=new Process{StartInfo=i}){ var o=new StringBuilder(); p.OutputDataReceived+=(a,b)=>{ if(b.Data!=null&&o.Length<100000) lock(o)o.AppendLine(b.Data); }; p.ErrorDataReceived+=(a,b)=>{};
          p.Start(); try{p.PriorityClass=ProcessPriorityClass.Idle;}catch{} p.BeginOutputReadLine(); p.BeginErrorReadLine();
          if(!p.WaitForExit(s.ScanSeconds*1000)){ try{p.Kill();}catch{} p.WaitForExit(3000); return Fail("took longer than "+s.ScanSeconds+" seconds",w); }
          p.WaitForExit(); string line; lock(o) line=o.ToString().Split('\n').LastOrDefault(x=>x.StartsWith("{")); if(line==null) return Fail("the checker stopped (code "+p.ExitCode+")",w);
          var m=Json.Map(line); if(!(bool)m["ok"]) return Fail((string)m["error"],w);
          return new CheckerResult{Done=true,Level=(string)m["level"],Label=(string)m["label"],Why=(string)m["why"],Score=Convert.ToInt32(m["score"]),Incomplete=(bool)m["incomplete"],Mb=Convert.ToInt32(m["mb"]),Seconds=w.Elapsed.TotalSeconds}; }
      }catch(Exception e){ return Fail(e.Message,w); } finally{ try{File.Delete(copy);}catch{} } }
    static CheckerResult Fail(string why,Stopwatch w){ return new CheckerResult{Error=why,Seconds=w.Elapsed.TotalSeconds}; } }
  public enum Net { Ok, Unknown, Down, Limit, BadKey }
  public sealed class VtResult { public Net State=Net.Down; public int Malicious,Suspicious,Engines; }
  public sealed class VtUse { public string Day=""; public int Used; public List<DateTime> Recent=new List<DateTime>(); }
  public sealed class VirusTotal { readonly Settings s; readonly Store<VtUse> use; public VirusTotal(Settings s,Store<VtUse> u){this.s=s;use=u;}
    public TimeSpan Wait(){ var now=DateTime.UtcNow; var r=use.Data.Recent; r.RemoveAll(t=>Math.Abs((now-t.ToUniversalTime()).TotalSeconds)>=60); if(r.Count<s.VtPerMinute)return TimeSpan.Zero; return r.Count==0?TimeSpan.FromSeconds(60):TimeSpan.FromSeconds(60)-(now-r[0].ToUniversalTime()); }
    public bool DayFull(){ var d=DateTime.UtcNow.ToString("yyyy-MM-dd"); if(use.Data.Day!=d){use.Data.Day=d;use.Data.Used=0;} return use.Data.Used>=s.VtPerDay; }
    public VtResult Ask(string sha){ if(DayFull())return new VtResult{State=Net.Limit}; use.Data.Recent.Add(DateTime.UtcNow); use.Data.Used++; use.Save();
      string body; var c=Web.Get(s.VtUrl+sha,out body,"x-apikey",s.VtKey); if(c==404)return new VtResult{State=Net.Unknown}; if(c==429)return new VtResult{State=Net.Limit}; if(c==401||c==403)return new VtResult{State=Net.BadKey}; if(c!=200)return new VtResult();
      try{ var a=(Dictionary<string,object>)((Dictionary<string,object>)Json.Map(body)["data"])["attributes"]; var t=(Dictionary<string,object>)a["last_analysis_stats"]; Func<string,int> n=k=>t.ContainsKey(k)?Convert.ToInt32(t[k]):0;
        return new VtResult{State=Net.Ok,Malicious=n("malicious"),Suspicious=n("suspicious"),Engines=n("malicious")+n("suspicious")+n("undetected")+n("harmless")}; }catch{ return new VtResult(); } } }
  public sealed class MrResult { public Net State=Net.Down; public string Note=""; }
  public sealed class Modrinth { readonly Settings s; public Modrinth(Settings s){this.s=s;}
    public MrResult Ask(string sha1){ string b; var c=Web.Get(s.MrUrl+"version_file/"+sha1+"?algorithm=sha1",out b,null,null); if(c==404)return new MrResult{State=Net.Unknown}; if(c!=200)return new MrResult();
      try{ var v=Json.Map(b); c=Web.Get(s.MrUrl+"project/"+v["project_id"],out b,null,null); if(c!=200)return new MrResult(); var p=Json.Map(b);
        double age=(DateTime.UtcNow-DateTime.Parse((string)p["published"]).ToUniversalTime()).TotalDays; int dl=Convert.ToInt32(p["downloads"]); var r=new MrResult{State=Net.Ok};
        if(age<s.YoungDays&&dl<s.FewDownloads) r.Note="The mod is only "+(int)age+" days old with "+dl+" downloads."; return r; }catch{ return new MrResult(); } } }
  static class Web { public static int Get(string url,out string body,string hk,string hv){ body=""; try{ ServicePointManager.SecurityProtocol|=(SecurityProtocolType)3072; var r=(HttpWebRequest)WebRequest.Create(url); r.Timeout=15000; r.ReadWriteTimeout=15000; r.UserAgent="Theseus-Automatic-Mod-Scanner/0.1 (personal build)"; r.AllowAutoRedirect=false; if(hk!=null)r.Headers[hk]=hv;
      using(var a=(HttpWebResponse)r.GetResponse()) using(var t=new StreamReader(a.GetResponseStream())){ body=t.ReadToEnd(); return (int)a.StatusCode; } }catch(WebException e){ var a=e.Response as HttpWebResponse; return a==null?0:(int)a.StatusCode; }catch{ return 0; } } }
}
