using System; using System.Collections.Generic; using System.Diagnostics; using System.IO; using System.Linq; using System.Security.Cryptography; using System.Threading; using System.Threading.Tasks;
namespace Theseus {
  public sealed class Rec { public string Sha="",Sha1="",Name=""; public bool CkDone; public string CkLevel="",CkLabel="",CkWhy="",CkErr=""; public int CkScore; public string Vt="",Mr="",MrNote=""; public int Mal,Susp;
    public DateTime Checked,NextTry; public bool Trusted; public int TrustFlags; public string TrustLevel=""; public bool Existing,Waived; public string Told=""; }
  public sealed class Seen { public string Sha=""; public long Size,Time; }
  public sealed class Memory { public bool Installed; public Dictionary<string,Rec> Mods=new Dictionary<string,Rec>(); public Dictionary<string,Seen> Paths=new Dictionary<string,Seen>(); }
  public enum Call { Waiting, Clean, Mild, Serious }
  public sealed class Engine { public readonly Settings S; public readonly Log Log; public readonly Vault Vault; public readonly Holder Holder; public readonly Store<Memory> Mem; readonly Checker ck; readonly VirusTotal vt; readonly Modrinth mr; readonly string work;
    readonly Dictionary<string,Tuple<long,long,DateTime>> settling=new Dictionary<string,Tuple<long,long,DateTime>>(); Task<CheckerResult> job; string jobSha; DateTime downSince=DateTime.MinValue; bool downTold; readonly HashSet<string> missing=new HashSet<string>(); public int Scans; public bool LetUnreadThrough; public double CheckerSeconds;
    public Engine(Settings s,string data,byte[] key,bool echo){ S=s; Log=new Log(Path.Combine(data,"logs")){Echo=echo}; Mem=new Store<Memory>(Path.Combine(data,"memory.txt"),key); if(Mem.Problem!=null)Log.Line("memory: "+Mem.Problem);
      Vault=new Vault(Path.Combine(data,"quarantine"),key,Log); Holder=new Holder(new Store<HoldList>(Path.Combine(data,"held.txt"),key),Log); ck=new Checker(s); vt=new VirusTotal(s,new Store<VtUse>(Path.Combine(data,"vt.txt"),key)); mr=new Modrinth(s); work=Path.Combine(data,"work");
      Vault.Recover(o=>{var h=Holder.Of(o);return h==null?null:h.Held;}); 
      foreach(var h in Holder.L.Data.Items.ToList()) if(!File.Exists(h.Held)){ Log.Line("recovery: hold note for "+Path.GetFileName(h.Orig)+" had no held file"); Holder.Drop(h); } }
    static string Sha1(string p){ using(var f=File.OpenRead(p)) using(var h=SHA1.Create()) return Files.Hex(h.ComputeHash(f)); }
    static int Rank(string l){ return l=="red"?3:l=="orange"?2:l=="amber"?1:0; }
    public bool Complete(Rec r){ return (!S.UseChecker||r.CkDone||(LetUnreadThrough&&r.CkErr!=""))&&(!S.UseMr||r.Mr=="Ok"||r.Mr=="Unknown")&&(!S.UseVt||r.Vt=="Ok"||r.Vt=="Unknown"); }
    public Call Judge(Rec r,out string why){ var w=new List<string>(); bool serious=false; int f=r.Mal+r.Susp;
      bool ckNew=!r.Trusted||Rank(r.CkLevel)>Rank(r.TrustLevel), vtNew=!r.Trusted||f>r.TrustFlags;
      if(r.CkDone&&Rank(r.CkLevel)>=2){ if(ckNew)serious=true; w.Add("The mod checker rated it \""+r.CkLabel+"\" ("+r.CkScore+" of 100)."); } else if(r.CkDone&&r.CkLevel=="amber")w.Add("The mod checker says \""+r.CkLabel+"\".");
      if(!r.CkDone&&r.CkErr!="")w.Add("The mod checker could not read it: "+r.CkErr+".");
      if(f>=S.VtQuarantine){ if(vtNew)serious=true; w.Add(f+" VirusTotal engines flagged it."); } else if(f>0)w.Add(f+" VirusTotal engine"+(f==1?"":"s")+" flagged it."); if(r.MrNote!="")w.Add(r.MrNote); if(r.Vt=="Unknown")w.Add("VirusTotal hasn't seen this file before.");
      why=string.Join(" ",w); if(serious)return Call.Serious; if(!Complete(r)&&!r.Waived)return Call.Waiting; if(r.Trusted&&!ckNew&&!vtNew)return Call.Clean; return w.Count>0?Call.Mild:Call.Clean; }
    bool MayGoBack(Rec r){ if(r.Waived||r.Trusted)return true; bool ok=!S.UseChecker||r.CkDone||(LetUnreadThrough&&r.CkErr!=""); bool m=!S.UseMr||r.Mr=="Ok"||r.Mr=="Unknown"; if(S.Hold=="scanned")return ok&&m; return Complete(r); }
    bool Settled(string p,out long size,out long time){ size=time=0; try{ var i=new FileInfo(p); if(!i.Exists)return false; size=i.Length; time=i.LastWriteTimeUtc.Ticks; Tuple<long,long,DateTime> t; if(!settling.TryGetValue(p,out t)||t.Item1!=size||t.Item2!=time){ settling[p]=Tuple.Create(size,time,DateTime.UtcNow); return false; } return (DateTime.UtcNow-t.Item3).TotalSeconds>=S.SettleSeconds&&size>0; }catch{ return false; } }
    public void Tick(bool rehash=false){ bool first=!Mem.Data.Installed; bool dirty=false; bool allSettled=true;
      foreach(var set in new[]{Tuple.Create(S.ModFolders,true),Tuple.Create(S.DownloadFolders,false)}) foreach(var dir in set.Item1){ string[] files; try{ files=Directory.GetFiles(dir); if(missing.Remove(dir))Log.Line("folder is back: "+dir); }catch(Exception){ if(missing.Add(dir))Log.Line("folder missing: "+dir); continue; }
        foreach(var p in files){ if(!ModFile.IsJar(p))continue; try{ Seen k; long size,time; if(!Settled(p,out size,out time)){ allSettled=false; continue; } bool known=Mem.Data.Paths.TryGetValue(p,out k)&&k.Size==size&&k.Time==time;
            if(!known||rehash){ if(!set.Item2&&!ModFile.HasId(p))continue; string sha=Files.Sha(p); if(k!=null&&known&&k.Sha!=sha)Log.Line("content changed under the same date and size: "+Path.GetFileName(p)); k=new Seen{Sha=sha,Size=size,Time=time}; Mem.Data.Paths[p]=k; dirty=true; }
            Rec r; if(!Mem.Data.Mods.TryGetValue(k.Sha,out r)){ r=new Rec{Sha=k.Sha,Sha1=Sha1(p),Name=Path.GetFileName(p),Existing=first&&set.Item2}; Mem.Data.Mods[k.Sha]=r; dirty=true; Log.Line("new file: "+r.Name); }
            string why; var c=Judge(r,out why); if(c==Call.Serious){ Quarantine(p,p,r,why); dirty=true; continue; }
            if(set.Item2&&S.Hold!="off"&&!r.Existing&&!MayGoBack(r)&&r.Checked==DateTime.MinValue){ var h=Holder.Of(p); if(h!=null&&h.Sha==k.Sha&&File.Exists(h.Held)){ File.Delete(p); Log.Line("a second copy of a held mod came back, removed the extra: "+r.Name); } else Holder.Hold(p,k.Sha); } }
          catch(IOException e){ Log.Line("will retry "+Path.GetFileName(p)+": "+e.Message); } catch(UnauthorizedAccessException e){ Log.Line("will retry "+Path.GetFileName(p)+": "+e.Message); } } }
      if(first&&allSettled){ Mem.Data.Installed=true; dirty=true; Log.Line("first look done: "+Mem.Data.Mods.Values.Count(x=>x.Existing)+" existing mods"); }
      if(dirty)Mem.Save(); Work(); Finish(); }
    string AnyPath(string sha){ var h=Holder.L.Data.Items.FirstOrDefault(x=>x.Sha==sha&&File.Exists(x.Held)); if(h!=null)return h.Held; return Mem.Data.Paths.Where(x=>x.Value.Sha==sha&&File.Exists(x.Key)).Select(x=>x.Key).FirstOrDefault(); }
    void Work(){ if(job!=null&&job.IsCompleted){ Rec r=Mem.Data.Mods[jobSha]; var c=job.Result; job=null; Scans++; CheckerSeconds+=c.Seconds; r.CkDone=c.Done; r.CkErr=c.Done?"":c.Error; r.CkLevel=c.Level; r.CkLabel=c.Label; r.CkWhy=c.Why; r.CkScore=c.Score; Log.Line("checker "+(c.Done?c.Level+" "+c.Score:"FAILED: "+c.Error)+" in "+c.Seconds.ToString("0.0")+"s: "+r.Name); if(!c.Done)r.NextTry=DateTime.UtcNow.AddHours(1); Mem.Save(); }
      // held mods first, then everything else
      var held=new HashSet<string>(Holder.L.Data.Items.Select(x=>x.Sha)); var live=Mem.Data.Mods.Values.Where(r=>AnyPath(r.Sha)!=null).OrderByDescending(r=>held.Contains(r.Sha)).ToList();
      if(job==null&&S.UseChecker){ var r=live.FirstOrDefault(x=>!x.CkDone&&x.NextTry<DateTime.UtcNow&&x.CkErr==""||!x.CkDone&&x.CkErr!=""&&x.NextTry<DateTime.UtcNow); if(r!=null){ string p=AnyPath(r.Sha); jobSha=r.Sha; job=Task.Run(()=>ck.Run(p,work)); } }
      if(S.UseMr){ var r=live.FirstOrDefault(x=>x.Mr==""||x.Mr=="Down"&&(DateTime.UtcNow-x.Checked).TotalSeconds>S.RetrySeconds); if(r!=null){ var m=mr.Ask(r.Sha1); r.Mr=m.State==Net.Ok?"Ok":m.State==Net.Unknown?"Unknown":"Down"; r.MrNote=m.Note; Mem.Save(); } }
      if(S.UseVt&&vt.Wait()==TimeSpan.Zero&&(downSince==DateTime.MinValue||(DateTime.UtcNow-lastVt).TotalSeconds>S.RetrySeconds)){ var r=live.FirstOrDefault(x=>x.Vt!="Ok"&&x.Vt!="Unknown"); if(r!=null){ var v=vt.Ask(r.Sha); lastVt=DateTime.UtcNow; r.Vt=v.State==Net.Ok?"Ok":v.State==Net.Unknown?"Unknown":""; if(v.State==Net.Ok){r.Mal=v.Malicious;r.Susp=v.Suspicious;}
          if(v.State==Net.Ok||v.State==Net.Unknown){ if(downTold)Log.Line("VirusTotal is back"); downSince=DateTime.MinValue; downTold=false; } else { if(downSince==DateTime.MinValue){downSince=DateTime.UtcNow; Log.Line("VirusTotal: "+v.State);} if(v.State==Net.BadKey&&!downTold){downTold=true;Log.Pop("attention","Theseus needs attention","VirusTotal didn't accept your key.");}
            else if(!downTold&&(DateTime.UtcNow-downSince).TotalMinutes>=S.DownMinutes&&Holder.L.Data.Items.Count>0){ downTold=true; Log.Pop("vtdown",v.State==Net.Limit?"Daily VirusTotal limit reached":"VirusTotal isn't responding",Holder.L.Data.Items.Count+" new mods are still held. [Use them for now] [Keep waiting]"); } } Mem.Save(); } } }
    DateTime lastVt=DateTime.MinValue;
    void Finish(){ bool dirty=false; foreach(var h in Holder.L.Data.Items.ToList()){ Rec r; if(!Mem.Data.Mods.TryGetValue(h.Sha,out r)){ if(!File.Exists(h.Held)){Holder.Drop(h);continue;} r=new Rec{Sha=h.Sha,Sha1=Sha1(h.Held),Name=Path.GetFileName(h.Orig)}; Mem.Data.Mods[h.Sha]=r; dirty=true; Log.Line("recovery: picked up held mod "+r.Name); } if(!File.Exists(h.Held)){ Log.Line("held file was removed by something else: "+r.Name); Holder.Drop(h); continue; }
          string why; try{ if(Judge(r,out why)==Call.Serious){ Quarantine(h.Held,h.Orig,r,why); Holder.Drop(h); dirty=true; } else if(MayGoBack(r)) Holder.Release(h); }catch(IOException e){ Log.Line("will retry: "+e.Message); } }
      foreach(var r in Mem.Data.Mods.Values){ string why; var c=Judge(r,out why); if(c==Call.Waiting)continue; if(r.Checked==DateTime.MinValue&&Complete(r)){ r.Checked=DateTime.UtcNow; dirty=true; } if(c==Call.Mild&&r.Told!=why&&AnyPath(r.Sha)!=null){ r.Told=why; dirty=true; Log.Pop("mild","Worth a look: "+r.Name,why); }
        if(c==Call.Serious) foreach(var p in Mem.Data.Paths.Where(x=>x.Value.Sha==r.Sha&&File.Exists(x.Key)).Select(x=>x.Key).ToList()){ try{ Quarantine(p,p,r,why); dirty=true; }catch(IOException e){Log.Line("will retry: "+e.Message);} } }
      if(dirty)Mem.Save(); }
    void Quarantine(string path,string orig,Rec r,string why){ if(!File.Exists(path)||Files.Sha(path)!=r.Sha)return; Vault.Take(path,orig,why); Mem.Data.Paths.Remove(path); Log.Pop("serious","Quarantined: "+r.Name,why); }
    public void Trust(string sha){ var r=Mem.Data.Mods[sha]; r.Trusted=true; r.TrustFlags=r.Mal+r.Susp; r.TrustLevel=r.CkLevel; Mem.Save(); }
    public void UseForNow(){ foreach(var h in Holder.L.Data.Items){ var r=Mem.Data.Mods[h.Sha]; if(r.CkDone)r.Waived=true; } Mem.Save(); }
    public void Recheck(){ foreach(var r in Mem.Data.Mods.Values){ r.Vt=""; } Log.Line("re-check started"); Mem.Save(); Tick(true); }
    public bool Busy{ get{ string w; return job!=null||settling.Count==0||Holder.L.Data.Items.Count>0||Mem.Data.Mods.Values.Any(r=>AnyPath(r.Sha)!=null&&!Complete(r)&&r.CkErr==""); } }
  }
}
