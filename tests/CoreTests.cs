using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using Microsoft.Win32;
using PixelCursor.Core;

public static class CoreTests
{
    private static string root;
    private static int failed;
    private static int total;
    private static readonly string[] Roles = "Arrow IBeam Hand Help No Crosshair NWPen SizeAll SizeWE SizeNS SizeNWSE SizeNESW UpArrow Pin Person Wait AppStarting".Split(' ');
    public static int Main()
    {
        root = Path.Combine(Environment.CurrentDirectory, "artifacts", "test-work", "core-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        Run("valid complete package resolves requested size", ValidPackage);
        Run("invalid JSON rejected", delegate { BadManifest("{"); });
        Run("missing role rejected", delegate { InvalidEdit(m => m.Roles.RemoveAt(0)); });
        Run("duplicate role rejected", delegate { InvalidEdit(m => m.Roles[1].Key = "Arrow"); });
        Run("undeclared size rejected", delegate { var p = Package(); Throws(() => p.GetCursorPath("Arrow", 16)); });
        Run("path traversal rejected", delegate { InvalidEdit(m => m.Roles[0].File = "../outside.cur"); });
        Run("absolute path rejected", delegate { InvalidEdit(m => m.Roles[0].File = "C:/outside.cur"); });
        Run("missing cursor rejected", delegate { var p = Package(); File.Delete(p.GetCursorPath("Arrow", 32)); Throws(() => ThemeCatalog.LoadPackage(p.DirectoryPath)); });
        Run("missing preview rejected", delegate { var p = Package(); File.Delete(p.GetPreviewPaths("Arrow")[0]); Throws(() => ThemeCatalog.LoadPackage(p.DirectoryPath)); });
        Run("invalid package isolated from valid neighbor", CatalogIsolation);
        Run("construction performs no writes or reloads", NoConstructorWrites);
        Run("baseline survives two applies", BaselineSurvives);
        Run("apply activates each requested runtime size", ApplyActivatesSizes);
        Run("restart restores exact values, types and absence", RestartRestore);
        Run("write failure rolls back all managed values", WriteFailure);
        Run("reload failure rolls back all managed values", ReloadFailure);
        Run("base size failure still reloads and rolls back", BaseSizeFailure);
        Run("native validation failure precedes settings writes", ValidateFailure);
        Run("corrupt baseline cannot restore empty settings", CorruptBaseline);
        Run("Windows defaults clear theme paths", Defaults);
        Run("deleted original cursor is restored from backup", OriginalFileRecovery);
        Run("failed rollback reports recovery data", RollbackFailure);
        Run("second apply failure returns to previous theme", SecondApplyFailure);
        Run("valid original base sizes survive restart restore", ValidOriginalSizeRestore);
        Run("wrong-kind original size restores exactly with runtime fallback", WrongKindSizeRestore);
        Run("out-of-range original sizes restore exactly with runtime fallback", InvalidOriginalSizeRestore);
        Run("final status failure leaves working recovery backup", FinalStatusFailure);
        Run("invalid frame durations rejected", delegate { InvalidEdit(m=>m.Roles[0].FrameDurationsMs=new[]{0}); });
        Run("duplicate sizes rejected", delegate { InvalidEdit(m=>m.Sizes=new[]{32,48,48}); });
        Run("cursor format mismatch rejected", delegate { var p=Package(); File.WriteAllBytes(p.GetCursorPath("Arrow",32),new byte[]{0,0,1,0,1,0}); Throws(()=>ThemeCatalog.LoadPackage(p.DirectoryPath)); });
        Run("corrupt existing original uses preserved cursor bytes", CorruptOriginalRecovery);
        Run("corrupt original and missing preserved copy abort restore", CorruptOriginalNoRecovery);
        Console.WriteLine("Core tests: " + (total - failed) + "/"+total+" passed. Work: " + root);
        return failed == 0 ? 0 : 1;
    }
    private static void Run(string name, Action body) { total++; try { body(); Console.WriteLine("PASS " + name); } catch(Exception e) { failed++; Console.WriteLine("FAIL " + name + ": " + e.GetType().Name + ": " + e.Message); } }
    private static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    private static Exception Throws(Action body) { try { body(); } catch(Exception e) { if (e is NotImplementedException) throw; return e; } throw new Exception("Expected rejection/failure"); }
    private static string Fresh(string prefix) { string p = Path.Combine(root, prefix + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(p); return p; }
    private static ThemePackage Package() { string d = Fresh("pack"); WriteManifest(d, Manifest(d)); return ThemeCatalog.LoadPackage(d); }
    private static ThemeManifest Manifest(string d)
    {
        var m = new ThemeManifest { Id = "test-blue", Name = "测试主题", Version = "1.0.0", Description = "测试", DefaultSize = 48, Sizes = new[] {32,48,64}, Roles = new List<ThemeRole>() };
        Directory.CreateDirectory(Path.Combine(d, "previews"));
        foreach (string key in Roles) {
            string ext = key == "Wait" || key == "AppStarting" ? ".ani" : ".cur";
            foreach(int size in m.Sizes) { string sd = Path.Combine(d, size.ToString()); Directory.CreateDirectory(sd); File.WriteAllBytes(Path.Combine(sd,key+ext), ext == ".cur" ? new byte[] {0,0,2,0,1,0,0,0} : new byte[] {82,73,70,70,4,0,0,0,65,67,79,78}); }
            File.WriteAllBytes(Path.Combine(d,"previews",key+".png"), new byte[] {137,80,78,71,13,10,26,10});
            m.Roles.Add(new ThemeRole {Key=key, Label=key, File="{size}/"+key+ext, PreviewFrames=new[]{"previews/"+key+".png"}, FrameDurationsMs=new[]{200}});
        }
        return m;
    }
    private static void WriteManifest(string d, ThemeManifest m) { using(var s = File.Create(Path.Combine(d,"theme.json"))) new DataContractJsonSerializer(typeof(ThemeManifest)).WriteObject(s,m); }
    private static void InvalidEdit(Action<ThemeManifest> edit) { string d=Fresh("bad"); var m=Manifest(d); edit(m); WriteManifest(d,m); Throws(() => ThemeCatalog.LoadPackage(d)); }
    private static void BadManifest(string text) { string d=Fresh("badjson"); File.WriteAllText(Path.Combine(d,"theme.json"),text); Throws(() => ThemeCatalog.LoadPackage(d)); }
    private static void ValidPackage() { var p=Package(); Check(p.Manifest.Roles.Count==17,"All 17 roles required"); Check(p.GetCursorPath("Arrow",64).EndsWith("64"+Path.DirectorySeparatorChar+"Arrow.cur"),"Size path wrong"); }
    private static void CatalogIsolation() { string d=Fresh("catalog"); string good=Path.Combine(d,"good"); Directory.CreateDirectory(good); WriteManifest(good,Manifest(good)); string bad=Path.Combine(d,"bad"); Directory.CreateDirectory(bad); File.WriteAllText(Path.Combine(bad,"theme.json"),"{}"); List<string> errors; var packs=ThemeCatalog.Load(d,out errors); Check(packs.Count==1 && errors.Count==1,"An invalid pack must not hide a valid pack"); }
    private static FakeBackend Backend() { return new FakeBackend(); }
    private static void NoConstructorWrites() { var b=Backend(); new CursorService(Fresh("data"),b); Check(b.Writes==0 && b.Reloads==0,"Constructor mutated settings"); }
    private static void BaselineSurvives() { var b=Backend(); string before=b.Dump(); var s=new CursorService(Fresh("data"),b); var p=Package(); s.Apply(p,32); byte[] first=File.ReadAllBytes(s.BackupPath); s.Apply(p,64); Check(first.SequenceEqual(File.ReadAllBytes(s.BackupPath)),"Baseline overwritten by second apply"); Check(s.ActiveSize==64 && s.ActiveThemeId=="test-blue","Active state wrong"); s.RestoreOriginal(); Check(b.Dump()==before,"Baseline not recovered"); }
    private static void ApplyActivatesSizes() { var b=Backend(); var s=new CursorService(Fresh("data"),b); var p=Package(); foreach(int size in new[]{32,48,64}) { s.Apply(p,size); var value=b.State.Values.Single(v=>v.Name=="CursorBaseSize"); Check(b.RuntimeBaseSize==size,"Runtime base size did not follow requested size: "+size); Check(value.Present && value.Kind==RegistryValueKind.DWord && value.NumberValue==size,"Durable base size did not follow requested size: "+size); Check(b.ReloadSizes.Last()==size,"Reload received wrong requested size: "+size); } }
    private static void RestartRestore() { var b=Backend(); string before=b.Dump(); string d=Fresh("data"); var p=Package(); var s=new CursorService(d,b); s.Apply(p,48); Check(!b.State.Values.First(v=>v.Name=="Arrow").StringValue.StartsWith(p.DirectoryPath),"Registry points to portable source pack"); var again=new CursorService(d,b); Check(again.HasBackup,"Backup not recognized after restart"); again.RestoreOriginal(); Check(b.Dump()==before,"Original registry value types/presence lost"); Check(b.RuntimeBaseSize==32,"Absent original base size did not restore the runtime fallback"); Check(!again.HasBackup,"Closed session retains active backup"); }
    private static void WriteFailure() { var b=Backend(); string before=b.Dump(); var s=new CursorService(Fresh("data"),b); b.FailNextWrite=true; Throws(()=>s.Apply(Package(),48)); Check(b.Dump()==before,"Partial write was not rolled back"); }
    private static void ReloadFailure() { var b=Backend(); string before=b.Dump(); var s=new CursorService(Fresh("data"),b); b.FailReloads=1; Throws(()=>s.Apply(Package(),48)); Check(b.Dump()==before,"Reload failure did not roll back"); Check(b.RuntimeBaseSize==32,"Reload failure did not restore the previous runtime size"); Check(b.ReloadSizes.SequenceEqual(new[]{48,32}),"Rollback reloaded with the wrong base size"); Check(b.Reloads==2,"Rollback must reload original cursors"); }
    private static void BaseSizeFailure() { var b=Backend(); string before=b.Dump(); var s=new CursorService(Fresh("data"),b); b.FailBaseSizeUpdates=1; Throws(()=>s.Apply(Package(),64)); Check(b.Dump()==before,"Base-size failure did not roll back registry settings"); Check(b.RuntimeBaseSize==32,"Base-size failure did not preserve the previous runtime size"); Check(b.ReloadSizes.SequenceEqual(new[]{64,32}),"Base-size failure did not activate the rollback size"); Check(b.SchemeReloads==2,"Normal cursor reload was skipped after a base-size failure"); }
    private static void ValidateFailure() { var b=Backend(); var s=new CursorService(Fresh("data"),b); b.FailValidation=true; Throws(()=>s.Apply(Package(),48)); Check(b.Writes==0,"Invalid cursor reached registry"); }
    private static void CorruptBaseline() { var b=Backend(); string d=Fresh("data"); var s=new CursorService(d,b); s.Apply(Package(),48); File.WriteAllText(s.BackupPath,"{}"); string before=b.Dump(); Throws(()=>new CursorService(d,b).RestoreOriginal()); Check(b.Dump()==before,"Corrupt backup altered settings"); }
    private static void Defaults() { var b=Backend(); var s=new CursorService(Fresh("data"),b); s.Apply(Package(),48); s.RestoreWindowsDefault(); Check(Roles.All(k=>b.State.Values.First(v=>v.Name==k).StringValue==""),"Default restore retained themed paths"); Check(b.RuntimeBaseSize==32 && b.ReloadSizes.Last()==32,"Windows default did not activate size 32"); Check(b.Reloads==2,"Default restore not reloaded"); }
    private static void OriginalFileRecovery() { var b=Backend(); string original=Path.Combine(Fresh("original"),"old.cur"); File.WriteAllBytes(original,new byte[]{0,0,2,0,1,0,5,6}); b.State.Values.First(v=>v.Name=="Arrow").StringValue=original; var s=new CursorService(Fresh("data"),b); s.Apply(Package(),48); File.Delete(original); s.RestoreOriginal(); string restored=b.State.Values.First(v=>v.Name=="Arrow").StringValue; Check(File.Exists(restored),"Original cursor bytes not preserved"); Check(File.ReadAllBytes(restored)[6]==5,"Wrong original bytes recovered"); }
    private static void RollbackFailure() { var b=Backend(); var s=new CursorService(Fresh("data"),b); b.FailReloads=2; var e=Throws(()=>s.Apply(Package(),48)); Check(e.Message.Contains("回滚") && e.Message.Contains(s.BackupPath),"Failure must identify unsuccessful rollback and recovery path"); Check(File.Exists(s.BackupPath),"Recovery baseline discarded"); }
    private static void SecondApplyFailure() { var b=Backend(); var s=new CursorService(Fresh("data"),b); var p=Package(); s.Apply(p,32); string before=b.Dump(); byte[] backup=File.ReadAllBytes(s.BackupPath); b.FailReloads=1; Throws(()=>s.Apply(p,64)); Check(b.Dump()==before,"Second apply failure restored wrong scheme"); Check(b.RuntimeBaseSize==32,"Second apply failure did not restore previous runtime size"); Check(s.ActiveSize==32,"Failed apply changed active size"); Check(backup.SequenceEqual(File.ReadAllBytes(s.BackupPath)),"Failed second apply damaged baseline"); }
    private static void ValidOriginalSizeRestore() { foreach(int originalSize in new[]{1,256}) { var b=Backend(); b.State.Set("CursorBaseSize",originalSize,RegistryValueKind.DWord); b.RuntimeBaseSize=originalSize; string before=b.Dump(); string d=Fresh("data"); new CursorService(d,b).Apply(Package(),48); new CursorService(d,b).RestoreOriginal(); Check(b.Dump()==before,"Valid original base size was not restored exactly: "+originalSize); Check(b.RuntimeBaseSize==originalSize && b.ReloadSizes.Last()==originalSize,"Valid original base size was not reactivated: "+originalSize); } }
    private static void WrongKindSizeRestore() { var b=Backend(); b.State.Set("CursorBaseSize","64",RegistryValueKind.String); string before=b.Dump(); var s=new CursorService(Fresh("data"),b); s.Apply(Package(),64); s.RestoreOriginal(); var restored=b.State.Values.Single(v=>v.Name=="CursorBaseSize"); Check(b.Dump()==before && restored.Present && restored.Kind==RegistryValueKind.String && restored.StringValue=="64","Wrong-kind original base size was not restored exactly"); Check(b.RuntimeBaseSize==32 && b.ReloadSizes.Last()==32,"Wrong-kind original base size did not use runtime fallback 32"); }
    private static void InvalidOriginalSizeRestore() { foreach(int originalSize in new[]{0,257}) { var b=Backend(); b.State.Set("CursorBaseSize",originalSize,RegistryValueKind.DWord); string before=b.Dump(); var s=new CursorService(Fresh("data"),b); s.Apply(Package(),48); s.RestoreOriginal(); Check(b.Dump()==before,"Out-of-range original base size was not restored exactly: "+originalSize); Check(b.RuntimeBaseSize==32 && b.ReloadSizes.Last()==32,"Out-of-range original base size did not use runtime fallback: "+originalSize); } }
    private static void FinalStatusFailure() { var b=Backend(); string before=b.Dump(); string d=Fresh("data"); var s=new CursorService(d,b); Directory.CreateDirectory(Path.Combine(d,"active-state.json")); var e=Throws(()=>s.Apply(Package(),48)); Check(e.Message.Contains("已生效") && e.Message.Contains(s.BackupPath),"Final status failure lacks honest result and recovery path"); Check(b.Dump()!=before && File.Exists(s.BackupPath),"Settings or recovery state incorrect"); Directory.Delete(Path.Combine(d,"active-state.json")); new CursorService(d,b).RestoreOriginal(); Check(b.Dump()==before,"Final status failure made original unrecoverable"); }
    private static void CorruptOriginalRecovery()
    {
        var b=Backend(); string original=Path.Combine(Fresh("original"),"old.cur"); byte[] bytes={0,0,2,0,1,0,5,6}; File.WriteAllBytes(original,bytes);
        b.State.Values.First(v=>v.Name=="Arrow").StringValue=original; var s=new CursorService(Fresh("data"),b); s.Apply(Package(),48);
        File.WriteAllBytes(original,new byte[]{0}); s.RestoreOriginal(); var value=b.State.Values.First(v=>v.Name=="Arrow");
        Check(value.StringValue!=original,"Corrupt existing cursor was restored without validation"); Check(File.ReadAllBytes(value.StringValue).SequenceEqual(bytes),"Preserved original cursor bytes not recovered"); Check(value.Kind==RegistryValueKind.ExpandString,"Fallback changed original registry value type");
    }
    private static void CorruptOriginalNoRecovery()
    {
        var b=Backend(); string original=Path.Combine(Fresh("original"),"old.cur"); File.WriteAllBytes(original,new byte[]{0,0,2,0,1,0,5,6});
        b.State.Values.First(v=>v.Name=="Arrow").StringValue=original; string d=Fresh("data"); var s=new CursorService(d,b); s.Apply(Package(),48);
        File.WriteAllBytes(original,new byte[]{0}); foreach(string saved in Directory.GetFiles(Path.Combine(d,"original-files"),"Arrow.cur",SearchOption.AllDirectories)) File.Delete(saved);
        string before=b.Dump(); int writes=b.Writes; var e=Throws(()=>s.RestoreOriginal());
        Check(b.Dump()==before && b.Writes==writes,"Unrecoverable original reached settings write"); Check(s.HasBackup && File.Exists(s.BackupPath),"Failed original validation archived the baseline"); Check(e.Message.Contains(s.BackupPath),"Recovery failure lacks baseline path");
    }

    private sealed class FakeBackend : ICursorBackend
    {
        public CursorSnapshot State; public int Writes,Reloads,SchemeReloads,FailReloads,FailBaseSizeUpdates,RuntimeBaseSize=32; public bool FailNextWrite,FailValidation;
        public readonly List<int> ReloadSizes=new List<int>();
        public FakeBackend() { State=new CursorSnapshot {Version=1, Values=new List<CursorValue>()}; foreach(string name in CursorSnapshot.ManagedNames) State.Values.Add(CursorValue.FromRegistry(name,null,RegistryValueKind.String,false)); State.Values.First(v=>v.Name=="Arrow").Present=true; State.Values.First(v=>v.Name=="Arrow").Kind=RegistryValueKind.ExpandString; State.Values.First(v=>v.Name=="Arrow").StringValue="%SystemRoot%\\Cursors\\aero_arrow.cur"; State.Values.RemoveAll(v=>v.Name=="Scheme Source"); State.Values.Add(CursorValue.FromRegistry("Scheme Source",7,RegistryValueKind.DWord,true)); State.Values.RemoveAll(v=>v.Name==""); State.Values.Add(CursorValue.FromRegistry("","原始方案",RegistryValueKind.String,true)); }
        public CursorSnapshot Capture() { return State.Clone(); }
        public void Write(CursorSnapshot snapshot) { Writes++; if(FailNextWrite) { FailNextWrite=false; State.Values[0]=snapshot.Values[0].Clone(); throw new IOException("injected write failure"); } State=snapshot.Clone(); }
        public void Reload(int cursorBaseSize) { Reloads++; ReloadSizes.Add(cursorBaseSize); Exception sizeError=null; if(FailBaseSizeUpdates>0) { FailBaseSizeUpdates--; sizeError=new IOException("injected base-size failure"); } else RuntimeBaseSize=cursorBaseSize; SchemeReloads++; Exception reloadError=null; if(FailReloads>0) { FailReloads--; reloadError=new IOException("injected reload failure"); } if(sizeError!=null&&reloadError!=null) throw new AggregateException(sizeError,reloadError); if(sizeError!=null) throw sizeError; if(reloadError!=null) throw reloadError; }
        public void ValidateCursor(string path) { if(FailValidation) throw new IOException("injected invalid cursor"); if(!File.Exists(path)) throw new FileNotFoundException(path); if(new FileInfo(path).Length<6) throw new IOException("injected truncated cursor"); }
        public CursorSnapshot CreateWindowsDefault() { var s=State.Clone(); foreach(string name in Roles) s.Set(name,"",RegistryValueKind.String); s.Set("","",RegistryValueKind.String); s.Set("Scheme Source",0,RegistryValueKind.DWord); s.Set("CursorBaseSize",32,RegistryValueKind.DWord); return s; }
        public string Dump() { return String.Join("|",State.Values.OrderBy(v=>v.Name).Select(v=>v.Name+":"+v.Present+":"+v.Kind+":"+v.StringValue+":"+v.NumberValue)); }
    }
}
