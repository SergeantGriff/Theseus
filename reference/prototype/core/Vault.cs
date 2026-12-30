using System; using System.Collections.Generic; using System.IO; using System.Linq; using System.Security.Cryptography;
namespace Theseus {
  public sealed class QItem { public string Id="",Sha="",Orig="",Name="",Why=""; public DateTime When; public long Size; public string Stage="copying"; public bool LooksClean; }
  public sealed class QList { public List<QItem> Items=new List<QItem>(); }
  public sealed class Vault {
    readonly string dir; readonly byte[] key; public readonly Store<QList> List; readonly Log log;
    public Vault(string dir,byte[] key,Log log){ this.dir=dir; this.key=key; this.log=log; Directory.CreateDirectory(dir); List=new Store<QList>(Path.Combine(dir,"list.txt"),key); if(List.Problem!=null)log.Line("quarantine list: "+List.Problem); }
    string Box(string id){ return Path.Combine(dir,id+".locked"); }
    byte[] Sub(string n){ using(var h=new HMACSHA256(key)) return h.ComputeHash(System.Text.Encoding.ASCII.GetBytes(n)); }
    byte[] Lock(byte[] d){ using(var a=Aes.Create()){ a.Key=Sub("enc"); a.GenerateIV(); using(var e=a.CreateEncryptor()){ var c=e.TransformFinalBlock(d,0,d.Length); var o=a.IV.Concat(c).ToArray(); using(var h=new HMACSHA256(Sub("mac"))) return h.ComputeHash(o).Concat(o).ToArray(); } } }
    byte[] Unlock(byte[] b){ if(b.Length<64)throw new InvalidDataException("too short"); var mac=b.Take(32).ToArray(); var o=b.Skip(32).ToArray(); using(var h=new HMACSHA256(Sub("mac"))) if(!h.ComputeHash(o).SequenceEqual(mac))throw new InvalidDataException("damaged"); using(var a=Aes.Create()){ a.Key=Sub("enc"); a.IV=o.Take(16).ToArray(); using(var d=a.CreateDecryptor()) return d.TransformFinalBlock(o,16,o.Length-16); } }
    static string ShaOf(byte[] d){ using(var h=SHA256.Create()) return Files.Hex(h.ComputeHash(d)); }
    // Note it, make the locked copy, prove it opens, and only then remove the original.
    public QItem Take(string path,string orig,string why){
      byte[] d=File.ReadAllBytes(path); var it=new QItem{Id=Guid.NewGuid().ToString("N"),Sha=ShaOf(d),Orig=orig,Name=Path.GetFileName(orig),Why=why,When=DateTime.Now,Size=d.Length};
      List.Data.Items.Add(it); List.Save(); Fault.Point("q-noted");
      Files.Flushed(Box(it.Id),Lock(d)); Fault.Point("q-copied");
      if(ShaOf(Unlock(File.ReadAllBytes(Box(it.Id))))!=it.Sha) throw new IOException("locked copy did not verify");
      it.Stage="removing"; it.Why=why; List.Save(); Fault.Point("q-proved");
      File.Delete(path); Fault.Point("q-removed"); it.Stage="kept"; List.Save(); return it; }
    // After a crash: a proven copy finishes, an unproven one is dropped (the original is still there and gets scanned again).
    public void Recover(Func<string,string> whereIs){ foreach(var it in List.Data.Items.Where(x=>x.Stage!="kept").ToList()){ bool good=false; try{ good=ShaOf(Unlock(File.ReadAllBytes(Box(it.Id))))==it.Sha; }catch{}
        if(good){ foreach(var p in new[]{it.Orig,whereIs(it.Orig)}) if(p!=null&&File.Exists(p)&&Files.Sha(p)==it.Sha) File.Delete(p); it.Stage="kept"; log.Line("recovery: finished quarantining "+it.Name); }
        else { try{File.Delete(Box(it.Id));}catch{} List.Data.Items.Remove(it); log.Line("recovery: dropped half-made quarantine copy of "+it.Name); } List.Save(); } }
    public string Restore(string id){ var it=List.Data.Items.First(x=>x.Id==id); var d=Unlock(File.ReadAllBytes(Box(id))); if(ShaOf(d)!=it.Sha)throw new InvalidDataException("does not match"); string to=it.Orig; Directory.CreateDirectory(Path.GetDirectoryName(to));
      if(File.Exists(to)&&Files.Sha(to)!=it.Sha) to=Path.Combine(Path.GetDirectoryName(to),Path.GetFileNameWithoutExtension(to)+" (restored).jar"); Files.Flushed(to+".restoring",d); Fault.Point("r-written"); if(File.Exists(to))File.Delete(to); File.Move(to+".restoring",to); List.Data.Items.Remove(it); List.Save(); File.Delete(Box(id)); return to; }
    public void Delete(string id){ List.Data.Items.RemoveAll(x=>x.Id==id); List.Save(); File.Delete(Box(id)); }
  }
  public sealed class HoldItem { public string Orig="",Held="",Sha=""; public DateTime Since; public bool Told; }
  public sealed class HoldList { public List<HoldItem> Items=new List<HoldItem>(); }
  public sealed class Holder { public readonly Store<HoldList> L; readonly Log log; public Holder(Store<HoldList> l,Log log){L=l;this.log=log;}
    public HoldItem Of(string path){ return L.Data.Items.FirstOrDefault(x=>x.Orig==path||x.Held==path); }
    public HoldItem Hold(string p,string sha){ string h=p+".disabled"; if(File.Exists(h)) h=p+".theseus.disabled"; int n=2; while(File.Exists(h)) h=p+".theseus"+(n++)+".disabled"; // the user's own disabled copy is never overwritten
      var it=new HoldItem{Orig=p,Held=h,Sha=sha,Since=DateTime.UtcNow}; L.Data.Items.Add(it); L.Save(); Fault.Point("h-noted"); File.Move(p,h); Fault.Point("h-moved"); log.Line("holding "+Path.GetFileName(p)); return it; }
    public void Release(HoldItem it){ if(File.Exists(it.Held)&&Files.Sha(it.Held)==it.Sha){ if(File.Exists(it.Orig)){ if(Files.Sha(it.Orig)==it.Sha)File.Delete(it.Held); else log.Line("a different file took the name "+Path.GetFileName(it.Orig)+", leaving the held one disabled"); } else File.Move(it.Held,it.Orig); Fault.Point("h-released"); } L.Data.Items.Remove(it); L.Save(); log.Line("released "+Path.GetFileName(it.Orig)); }
    public void Drop(HoldItem it){ L.Data.Items.Remove(it); L.Save(); }
  }
}
