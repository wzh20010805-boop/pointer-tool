using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using Microsoft.Win32;

namespace PixelCursor.Core
{
    [DataContract] internal sealed class SavedCursorFile
    {
        [DataMember(IsRequired=true)] public string Role {get;set;}
        [DataMember(IsRequired=true)] public string RelativePath {get;set;}
    }
    [DataContract] internal sealed class RecoveryRecord
    {
        [DataMember(IsRequired=true)] public int Version {get;set;}
        [DataMember(IsRequired=true)] public CursorSnapshot Snapshot {get;set;}
        [DataMember(IsRequired=true)] public List<SavedCursorFile> Files {get;set;}
    }
    [DataContract] internal sealed class ActiveState
    {
        [DataMember(IsRequired=true)] public int Version {get;set;}
        [DataMember] public string ThemeId {get;set;}
        [DataMember] public int Size {get;set;}
    }
    public sealed class CursorService
    {
        private readonly string dataDirectory;
        private readonly ICursorBackend backend;
        private string StatePath {get {return Path.Combine(dataDirectory,"active-state.json");}}
        private string OperationPath {get {return Path.Combine(dataDirectory,"operation-before.json");}}
        public string BackupPath {get;private set;}
        public bool HasBackup {get {return File.Exists(BackupPath);}}
        public string ActiveThemeId {get;private set;}
        public int ActiveSize {get;private set;}
        public CursorService(string dataDirectory,ICursorBackend backend)
        {
            if(String.IsNullOrWhiteSpace(dataDirectory)) throw new ArgumentException("请选择应用数据目录。");
            if(backend==null) throw new ArgumentNullException("backend");
            this.dataDirectory=Path.GetFullPath(dataDirectory); this.backend=backend;
            SafeFiles.NoReparse(this.dataDirectory); BackupPath=Path.Combine(this.dataDirectory,"original-backup.json");
            ReadState();
        }
        private void ReadState()
        {
            ActiveThemeId=null; ActiveSize=0;
            if(!File.Exists(StatePath)) return;
            try {
                var state=SafeFiles.ReadJson<ActiveState>(StatePath);
                if(state==null||state.Version!=1||(state.ThemeId!=null&&(!ThemeCatalog.Identifier(state.ThemeId)||state.Size<16||state.Size>256))) return;
                ActiveThemeId=state.ThemeId; ActiveSize=state.Size;
            } catch(IOException) { } catch(System.Runtime.Serialization.SerializationException) { } catch(InvalidOperationException) { }
        }
        private FileStream LockOperation()
        {
            SafeFiles.NoReparse(dataDirectory); Directory.CreateDirectory(dataDirectory);
            string path=Path.Combine(dataDirectory,"operation.lock"); SafeFiles.NoReparse(path);
            try {return new FileStream(path,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}
            catch(IOException e) {throw new InvalidOperationException("另一个窗口正在更换光标，请稍后重试。",e);}
        }
        public void Apply(ThemePackage theme,int size)
        {
            if(theme==null) throw new ArgumentNullException("theme");
            using(LockOperation()) {
                ReadState();
                // Re-read source metadata and validate files, so caller mutation or a stale package cannot bypass validation.
                var source=ThemeCatalog.LoadPackage(theme.DirectoryPath);
                if(!source.Manifest.Sizes.Contains(size)) throw new ArgumentException("主题不支持此尺寸。");
                if(HasBackup) ReadBackup(); // Never overwrite a corrupt baseline with current themed settings.
                var cached=CachePackage(source);
                foreach(string role in CursorSnapshot.RoleNames) backend.ValidateCursor(cached.GetCursorPath(role,size));
                var before=backend.Capture(); before.Validate();
                SaveOperation(before);
                if(!HasBackup) CreateBackup(before);
                var desired=before.Clone();
                foreach(string role in CursorSnapshot.RoleNames) desired.Set(role,cached.GetCursorPath(role,size),RegistryValueKind.String);
                desired.Set("",source.Manifest.Name,RegistryValueKind.String);
                desired.Set("Scheme Source",2,RegistryValueKind.DWord);
                desired.Set("CursorBaseSize",size,RegistryValueKind.DWord);
                Mutate(before,desired);
                FinishState(source.Manifest.Id,size,false);
            }
        }
        public void RestoreOriginal()
        {
            using(LockOperation()) {
                if(!HasBackup) throw new InvalidOperationException("没有可恢复的原始方案备份；可使用“恢复 Windows 默认”。");
                var record=ReadBackup();
                var desired=record.Snapshot.Clone();
                foreach(var value in desired.Values.Where(v=>CursorSnapshot.RoleNames.Contains(v.Name))) {
                    string original=ExpandedPath(value);
                    if(original==null) continue;
                    // Existing files may have been replaced or truncated since the baseline was captured.
                    // Validate every non-empty original candidate before any settings write, even if no
                    // portable copy could be preserved when the baseline was first created.
                    Exception originalError;
                    try {backend.ValidateCursor(original); continue;}
                    catch(Exception e) {
                        if(e is OutOfMemoryException||e is StackOverflowException) throw;
                        originalError=e;
                    }
                    var saved=record.Files.SingleOrDefault(f=>f.Role==value.Name);
                    if(saved==null) throw new InvalidOperationException("原光标无法读取且没有可用副本，已停止恢复并保留当前设置："+value.Name+"。备份："+BackupPath,originalError);
                    try {
                        string preserved=SafeFiles.Resolve(dataDirectory,saved.RelativePath);
                        backend.ValidateCursor(preserved);
                        value.StringValue=preserved;
                    } catch(Exception e) {
                        if(e is OutOfMemoryException||e is StackOverflowException) throw;
                        throw new InvalidOperationException("原光标和保留副本均无法读取，已停止恢复并保留当前设置："+value.Name+"。备份："+BackupPath,new AggregateException(originalError,e));
                    }
                }
                var before=backend.Capture(); before.Validate(); SaveOperation(before);
                Mutate(before,desired); FinishState(null,0,true);
            }
        }
        public void RestoreWindowsDefault()
        {
            using(LockOperation()) {
                var before=backend.Capture(); before.Validate(); SaveOperation(before);
                if(!HasBackup) CreateBackup(before);
                // Backend provides empty role values, which tell Windows to load its built-in default cursors.
                var desired=backend.CreateWindowsDefault(); desired.Validate();
                Mutate(before,desired);
                // Keep the baseline available: defaulting is reversible with RestoreOriginal.
                FinishState(null,0,false);
            }
        }
        private void SaveOperation(CursorSnapshot before)
        {
            SafeFiles.WriteJson(OperationPath,new RecoveryRecord {Version=1,Snapshot=before.Clone(),Files=new List<SavedCursorFile>()});
        }
        private void CreateBackup(CursorSnapshot before)
        {
            var record=new RecoveryRecord {Version=1,Snapshot=before.Clone(),Files=new List<SavedCursorFile>()};
            string session="original-files/"+Guid.NewGuid().ToString("N");
            foreach(var value in before.Values.Where(v=>CursorSnapshot.RoleNames.Contains(v.Name))) {
                string path=ExpandedPath(value);
                if(path==null||!File.Exists(path)) continue;
                try {
                    SafeFiles.NoReparse(path);
                    var info=new FileInfo(path); if(info.Length>16777216) continue;
                    string ext=Path.GetExtension(path);
                    if(!String.Equals(ext,".cur",StringComparison.OrdinalIgnoreCase)&&!String.Equals(ext,".ani",StringComparison.OrdinalIgnoreCase)) continue;
                    string relative=session+"/"+value.Name+ext.ToLowerInvariant(); string dest=SafeFiles.Resolve(dataDirectory,relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)); File.Copy(path,dest,false);
                    record.Files.Add(new SavedCursorFile {Role=value.Name,RelativePath=relative});
                } catch(IOException) { } catch(UnauthorizedAccessException) { } catch(InvalidOperationException) { }
            }
            SafeFiles.WriteJson(BackupPath,record);
        }
        private RecoveryRecord ReadBackup()
        {
            try {
                var record=SafeFiles.ReadJson<RecoveryRecord>(BackupPath);
                if(record==null||record.Version!=1||record.Snapshot==null||record.Files==null||record.Files.Count>17) throw new InvalidOperationException("备份结构无效。");
                record.Snapshot.Validate(); var roles=new HashSet<string>();
                foreach(var saved in record.Files) {
                    if(saved==null||!CursorSnapshot.RoleNames.Contains(saved.Role)||!roles.Add(saved.Role)||saved.RelativePath==null||!saved.RelativePath.StartsWith("original-files/",StringComparison.Ordinal)) throw new InvalidOperationException("备份文件索引无效。");
                    SafeFiles.Resolve(dataDirectory,saved.RelativePath);
                    var v=record.Snapshot.Values.Single(x=>x.Name==saved.Role);
                    if(ExpandedPath(v)==null) throw new InvalidOperationException("备份文件与原始设置不匹配。");
                }
                return record;
            } catch(Exception e) {
                if(e is OutOfMemoryException||e is StackOverflowException) throw;
                throw new InvalidOperationException("原始方案备份损坏，已停止操作以保护现有设置。请保留此文件并使用 Windows 鼠标属性恢复："+BackupPath+"。"+e.Message,e);
            }
        }
        private static string ExpandedPath(CursorValue value)
        {
            if(!value.Present||(value.Kind!=RegistryValueKind.String&&value.Kind!=RegistryValueKind.ExpandString)||String.IsNullOrWhiteSpace(value.StringValue)) return null;
            return value.Kind==RegistryValueKind.ExpandString?Environment.ExpandEnvironmentVariables(value.StringValue):value.StringValue;
        }
        private ThemePackage CachePackage(ThemePackage source)
        {
            string relative="theme-cache/"+source.Manifest.Id+"-"+Guid.NewGuid().ToString("N");
            string directory=SafeFiles.Resolve(dataDirectory,relative); Directory.CreateDirectory(directory);
            var files=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var role in source.Manifest.Roles) {
                foreach(int size in source.Manifest.Sizes) files.Add(role.File.Replace("{size}",size.ToString(System.Globalization.CultureInfo.InvariantCulture)));
                foreach(string preview in role.PreviewFrames) files.Add(preview);
            }
            foreach(string file in files) {
                string src=SafeFiles.Resolve(source.DirectoryPath,file); string dest=SafeFiles.Resolve(directory,file);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)); File.Copy(src,dest,false);
            }
            SafeFiles.WriteJson(Path.Combine(directory,"theme.json"),source.Manifest);
            return ThemeCatalog.LoadPackage(directory);
        }
        private void Mutate(CursorSnapshot before,CursorSnapshot desired)
        {
            desired.Validate();
            try {backend.Write(desired); backend.Reload(RuntimeBaseSize(desired));}
            catch(Exception original) {
                Exception rollback=null;
                try {backend.Write(before);} catch(Exception e) {rollback=e;}
                // Try the reload even after rollback writes fail, so a successfully restored subset can take effect.
                try {backend.Reload(RuntimeBaseSize(before));} catch(Exception e) {rollback=rollback==null?e:new AggregateException(rollback,e);}
                if(rollback!=null) throw new InvalidOperationException("光标更改失败，且回滚未能完整完成。请在 Windows 鼠标属性中恢复；原始备份："+BackupPath+"；操作前快照："+OperationPath+"。错误："+original.Message+"；回滚："+rollback.Message,new AggregateException(original,rollback));
                throw new InvalidOperationException("光标更改失败，已回滚至操作前设置。原始备份："+BackupPath+"。错误："+original.Message,original);
            }
        }
        private static int RuntimeBaseSize(CursorSnapshot snapshot)
        {
            var value=snapshot.Values.Single(v=>v.Name=="CursorBaseSize");
            if(!value.Present||value.Kind!=RegistryValueKind.DWord||value.NumberValue<1||value.NumberValue>256) return 32;
            return (int)value.NumberValue;
        }
        private void FinishState(string themeId,int size,bool closeSession)
        {
            try {
                SafeFiles.WriteJson(StatePath,new ActiveState {Version=1,ThemeId=themeId,Size=size});
                if(closeSession&&File.Exists(BackupPath)) {
                    string history=Path.Combine(dataDirectory,"recovered-"+DateTime.UtcNow.ToString("yyyyMMddHHmmss")+"-"+Guid.NewGuid().ToString("N")+".json");
                    File.Move(BackupPath,history);
                }
                ActiveThemeId=themeId; ActiveSize=size;
            } catch(Exception e) {
                throw new InvalidOperationException("Windows 光标设置已生效，但保存应用状态失败。恢复数据已保留，请勿删除："+BackupPath+"；操作前快照："+OperationPath+"。"+e.Message,e);
            }
        }
    }
}
