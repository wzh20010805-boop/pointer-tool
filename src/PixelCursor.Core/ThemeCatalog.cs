using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Text.RegularExpressions;

namespace PixelCursor.Core
{
    internal static class SafeFiles
    {
        internal static void NoReparse(string path)
        {
            string full=Path.GetFullPath(path);
            for(string part=full; !String.IsNullOrEmpty(part); part=Path.GetDirectoryName(part)) {
                if((File.Exists(part)||Directory.Exists(part)) && (File.GetAttributes(part)&FileAttributes.ReparsePoint)!=0) throw new InvalidOperationException("路径包含符号链接或目录联接，请改用普通文件夹："+part);
            }
        }
        internal static string Resolve(string root,string relative)
        {
            if(String.IsNullOrWhiteSpace(relative)||relative.Length>240||Path.IsPathRooted(relative)||relative.IndexOf(':')>=0||relative.IndexOf('\0')>=0) throw new InvalidOperationException("主题文件必须使用主题文件夹内的相对路径。");
            string[] parts=relative.Replace('\\','/').Split('/');
            if(parts.Any(p=>p=="."||p==".."||p.Length==0||p.EndsWith(".")||p.EndsWith(" ")||p.IndexOfAny(Path.GetInvalidFileNameChars())>=0)) throw new InvalidOperationException("主题文件路径无效或越界："+relative);
            string basePath=Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar)+Path.DirectorySeparatorChar;
            string full=Path.GetFullPath(Path.Combine(basePath,relative.Replace('/',Path.DirectorySeparatorChar)));
            if(!full.StartsWith(basePath,StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("主题文件路径超出主题目录："+relative);
            NoReparse(full);
            return full;
        }
        internal static T ReadJson<T>(string path)
        {
            NoReparse(path);
            using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)) {
                if(stream.Length==0||stream.Length>1048576) throw new InvalidOperationException("JSON 文件为空或超过 1 MB："+path);
                return (T)new DataContractJsonSerializer(typeof(T),new DataContractJsonSerializerSettings {MaxItemsInObjectGraph=20000}).ReadObject(stream);
            }
        }
        internal static void WriteJson<T>(string path,T value)
        {
            NoReparse(path);
            string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try {
                using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                    new DataContractJsonSerializer(typeof(T)).WriteObject(stream,value); stream.Flush(true);
                }
                if(File.Exists(path)) File.Replace(temp,path,null); else File.Move(temp,path);
            } finally { if(File.Exists(temp)) File.Delete(temp); }
        }
    }
    public sealed class ThemePackage
    {
        public ThemeManifest Manifest {get;private set;}
        public string DirectoryPath {get;private set;}
        internal ThemePackage(string directory,ThemeManifest manifest) {DirectoryPath=directory; Manifest=manifest;}
        public string GetCursorPath(string key,int size)
        {
            if(Manifest.Sizes==null||!Manifest.Sizes.Contains(size)) throw new ArgumentException("主题不支持此尺寸，请选择主题提供的尺寸。");
            var role=Manifest.Roles.SingleOrDefault(r=>r.Key==key);
            if(role==null) throw new ArgumentException("主题缺少光标状态："+key);
            return SafeFiles.Resolve(DirectoryPath,role.File.Replace("{size}",size.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }
        public string[] GetPreviewPaths(string key)
        {
            var role=Manifest.Roles.SingleOrDefault(r=>r.Key==key);
            if(role==null) throw new ArgumentException("主题缺少光标状态："+key);
            return role.PreviewFrames.Select(p=>SafeFiles.Resolve(DirectoryPath,p)).ToArray();
        }
    }
    public static class ThemeCatalog
    {
        public static List<ThemePackage> Load(string root,out List<string> errors)
        {
            errors=new List<string>(); var result=new List<ThemePackage>();
            if(!Directory.Exists(root)) { errors.Add("未找到主题文件夹："+root); return result; }
            string[] directories;
            try { SafeFiles.NoReparse(root); directories=Directory.GetDirectories(root); } catch(Exception e) {errors.Add("无法读取主题目录："+e.Message);return result;}
            var ids=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(string d in directories.OrderBy(x=>x,StringComparer.OrdinalIgnoreCase)) {
                if(!File.Exists(Path.Combine(d,"theme.json"))) continue;
                try {var package=LoadPackage(d); if(!ids.Add(package.Manifest.Id)) throw new InvalidOperationException("主题标识重复："+package.Manifest.Id); result.Add(package);}
                catch(Exception e) {errors.Add(Path.GetFileName(d)+"："+e.Message);}
            }
            return result;
        }
        public static ThemePackage LoadPackage(string directory)
        {
            try {
                string full=Path.GetFullPath(directory); SafeFiles.NoReparse(full);
                var m=SafeFiles.ReadJson<ThemeManifest>(Path.Combine(full,"theme.json"));
                if(m==null||!Identifier(m.Id)||String.IsNullOrWhiteSpace(m.Name)||m.Name.Length>80||String.IsNullOrWhiteSpace(m.Version)||m.Version.Length>32||!Regex.IsMatch(m.Version,@"^[0-9]+\.[0-9]+\.[0-9]+(?:[-+][A-Za-z0-9.-]+)?$")||(m.Description!=null&&m.Description.Length>2000)) throw new InvalidOperationException("主题名称、版本或标识无效；id 只允许小写字母、数字和连字符。");
                if(m.Sizes==null||m.Sizes.Length==0||m.Sizes.Length>8||m.Sizes.Any(s=>s<16||s>256)||m.Sizes.Distinct().Count()!=m.Sizes.Length||!m.Sizes.Contains(m.DefaultSize)) throw new InvalidOperationException("主题尺寸无效：支持 16–256，最多 8 个不同尺寸，默认尺寸必须包含在列表中。");
                if(m.Roles==null||m.Roles.Count!=17) throw new InvalidOperationException("主题必须完整包含 17 种光标状态。");
                var seen=new HashSet<string>(StringComparer.Ordinal);
                var p=new ThemePackage(full,m);
                foreach(var role in m.Roles) {
                    if(role==null||!CursorSnapshot.RoleNames.Contains(role.Key)||!seen.Add(role.Key)) throw new InvalidOperationException("主题包含未知或重复光标状态。");
                    if(String.IsNullOrWhiteSpace(role.Label)||role.Label.Length>80||String.IsNullOrWhiteSpace(role.File)||role.File.Length>240||role.File.Replace("{size}","").IndexOfAny(new[]{'{','}'})>=0) throw new InvalidOperationException("光标标签或文件路径无效："+role.Key);
                    string extension=role.Key=="Wait"||role.Key=="AppStarting"?".ani":".cur";
                    if(!String.Equals(Path.GetExtension(role.File),extension,StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException(role.Key+" 必须使用 "+extension+" 文件。");
                    if(role.PreviewFrames==null||role.PreviewFrames.Length<1||role.PreviewFrames.Length>120||role.FrameDurationsMs==null||role.FrameDurationsMs.Length!=role.PreviewFrames.Length||role.FrameDurationsMs.Any(ms=>ms<10||ms>10000)) throw new InvalidOperationException("预览帧和帧时长无效："+role.Key);
                    foreach(int size in m.Sizes) CheckFile(p.GetCursorPath(role.Key,size),16777216,extension);
                    foreach(string preview in p.GetPreviewPaths(role.Key)) {
                        if(!String.Equals(Path.GetExtension(preview),".png",StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("预览图必须使用 PNG："+role.Key);
                        CheckFile(preview,8388608,".png");
                    }
                }
                return p;
            } catch(Exception e) {
                if(e is OutOfMemoryException||e is StackOverflowException) throw;
                throw new InvalidOperationException("主题加载失败，请检查 theme.json 和资源文件："+e.Message,e);
            }
        }
        internal static bool Identifier(string id) {return id!=null&&Regex.IsMatch(id,@"^[a-z0-9][a-z0-9-]{0,63}$");}
        private static void CheckFile(string path,long max,string ext)
        {
            var info=new FileInfo(path);
            if(!info.Exists||info.Length<6||info.Length>max) throw new InvalidOperationException("资源缺失、为空或过大："+path);
            byte[] b=new byte[12]; int n;
            using(var stream=File.OpenRead(path)) n=stream.Read(b,0,b.Length);
            bool ok=ext==".cur"?n>=6&&b[0]==0&&b[1]==0&&b[2]==2&&b[3]==0&&(b[4]!=0||b[5]!=0):ext==".ani"?n>=12&&b[0]==82&&b[1]==73&&b[2]==70&&b[3]==70&&b[8]==65&&b[9]==67&&b[10]==79&&b[11]==78:n>=8&&b[0]==137&&b[1]==80&&b[2]==78&&b[3]==71&&b[4]==13&&b[5]==10&&b[6]==26&&b[7]==10;
            if(!ok) throw new InvalidOperationException("资源格式与扩展名不符："+path);
        }
    }
}
