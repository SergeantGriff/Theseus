using System; using System.Collections.Generic; using System.IO; using System.Linq; using System.Security.Cryptography; using System.Text; using System.Web.Script.Serialization;
namespace Theseus {
  public static class Json {
    static JavaScriptSerializer S(){ return new JavaScriptSerializer{MaxJsonLength=int.MaxValue}; }
    public static string To(object o){ return S().Serialize(o); }
    public static T From<T>(string s){ return S().Deserialize<T>(s); }
    public static Dictionary<string,object> Map(string s){ return S().Deserialize<Dictionary<string,object>>(s); }
  }
  public static class Fault { // test hook: stop dead at a named point, like a power cut
    public static string At=Environment.GetEnvironmentVariable("THESEUS_DIE_AT");
    public static void Point(string n){ if(At==n){ Console.Out.Flush(); System.Diagnostics.Process.GetCurrentProcess().Kill(); System.Threading.Thread.Sleep(5000);} }
  }
  public static class Files {
    public static string Sha(string path){ using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)) using(var h=SHA256.Create()) return Hex(h.ComputeHash(f)); }
    public static string Hex(byte[] b){ var s=new StringBuilder(b.Length*2); foreach(var x in b)s.Append(x.ToString("x2")); return s.ToString(); }
    public static void Flushed(string path,byte[] data){ using(var f=new FileStream(path,FileMode.Create,FileAccess.Write,FileShare.None)){ f.Write(data,0,data.Length); f.Flush(true);} }
    // New copy first, then swap, keeping the last good one. A crash leaves either the old or the new file, never half of one.
    public static void Replace(string path,byte[] data){
      string t=path+".new"; Flushed(t,data); Fault.Point("save-written");
      if(File.Exists(path)) File.Replace(t,path,path+".bak"); else File.Move(t,path);
      Fault.Point("save-swapped");
    }
  }
  // A saved table, sealed so an edit made outside Theseus is noticed.
  public sealed class Store<T> where T:class,new() {
    readonly string path; readonly byte[] key; readonly object gate=new object(); public T Data; public string Problem;
    public Store(string path,byte[] key){ this.path=path; this.key=key; Data=Read(path); if(Data==null){ Data=Read(path+".bak"); if(Data!=null)Problem="used backup of "+Path.GetFileName(path); }
      if(Data==null){ if(File.Exists(path))Problem="could not read "+Path.GetFileName(path)+", started fresh"; Data=new T(); } }
    T Read(string p){ try{ if(!File.Exists(p))return null; var s=File.ReadAllText(p); int n=s.IndexOf('\n'); if(n!=64)return null;
        var body=s.Substring(65); return Seal(body)==s.Substring(0,64)?Json.From<T>(body):null; }catch{ return null; } }
    string Seal(string body){ using(var h=new HMACSHA256(key)) return Files.Hex(h.ComputeHash(Encoding.UTF8.GetBytes(body))); }
    public void Save(){ lock(gate){ var b=Json.To(Data); Files.Replace(path,Encoding.UTF8.GetBytes(Seal(b)+"\n"+b)); } }
  }
  public sealed class Settings {
    public List<string> ModFolders=new List<string>(), DownloadFolders=new List<string>();
    public string Hold="full";               // off | scanned | full
    public int VtQuarantine=4, VtClose=5; public bool AutoClose=true;
    public string VtUrl="https://www.virustotal.com/api/v3/files/", MrUrl="https://api.modrinth.com/v2/"; public string VtKey="";
    public int VtPerMinute=4, VtPerDay=500, ScanSeconds=180, ScanMB=2048; public double SweepSeconds=2, SettleSeconds=1, RecheckHours=168, DownMinutes=60, RetrySeconds=30;
    public string Node="node", Host="", Checker=""; public bool UseVt=true, UseMr=true, UseChecker=true;
    public int YoungDays=14, FewDownloads=500;
  }
  public sealed class Log { readonly string dir; readonly object g=new object(); public Action<string,string,string> Notify; public bool Echo;
    public Log(string dir){ this.dir=dir; Directory.CreateDirectory(dir); }
    public void Line(string s){ lock(g){ var t=DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff")+" "+s; File.AppendAllText(Path.Combine(dir,"history.log"),t+"\n"); if(Echo)Console.WriteLine(t);} }
    public void Pop(string kind,string title,string text){ Line("POPUP["+kind+"] "+title+" | "+text); if(Notify!=null)Notify(kind,title,text); }
  }
}
