using System;
using System.Collections.Generic;
using System.Runtime.Serialization;
using System.Linq;
using Microsoft.Win32;

namespace PixelCursor.Core
{
    [DataContract] public sealed class ThemeManifest
    {
        [DataMember(Name="id", IsRequired=true)] public string Id {get;set;}
        [DataMember(Name="name", IsRequired=true)] public string Name {get;set;}
        [DataMember(Name="version", IsRequired=true)] public string Version {get;set;}
        [DataMember(Name="description")] public string Description {get;set;}
        [DataMember(Name="defaultSize", IsRequired=true)] public int DefaultSize {get;set;}
        [DataMember(Name="sizes", IsRequired=true)] public int[] Sizes {get;set;}
        [DataMember(Name="roles", IsRequired=true)] public List<ThemeRole> Roles {get;set;}
    }
    [DataContract] public sealed class ThemeRole
    {
        [DataMember(Name="key", IsRequired=true)] public string Key {get;set;}
        [DataMember(Name="label", IsRequired=true)] public string Label {get;set;}
        [DataMember(Name="file", IsRequired=true)] public string File {get;set;}
        [DataMember(Name="previewFrames", IsRequired=true)] public string[] PreviewFrames {get;set;}
        [DataMember(Name="frameDurationsMs", IsRequired=true)] public int[] FrameDurationsMs {get;set;}
    }
    public interface ICursorBackend
    {
        CursorSnapshot Capture();
        void Write(CursorSnapshot snapshot);
        void Reload(int cursorBaseSize);
        void ValidateCursor(string path);
        CursorSnapshot CreateWindowsDefault();
    }
    [DataContract] public sealed class CursorValue
    {
        [DataMember(IsRequired=true)] public string Name {get;set;}
        [DataMember(IsRequired=true)] public bool Present {get;set;}
        [DataMember(IsRequired=true)] public RegistryValueKind Kind {get;set;}
        [DataMember] public string StringValue {get;set;}
        [DataMember] public long NumberValue {get;set;}
        [DataMember] public byte[] BinaryValue {get;set;}
        [DataMember] public string[] MultiStringValue {get;set;}
        public static CursorValue FromRegistry(string name, object value, RegistryValueKind kind, bool present)
        {
            var result = new CursorValue {Name=name, Present=present, Kind=kind};
            if (!present) return result;
            switch(kind) {
                case RegistryValueKind.String: case RegistryValueKind.ExpandString: result.StringValue=(string)value; break;
                case RegistryValueKind.DWord: result.NumberValue=(int)value; break;
                case RegistryValueKind.QWord: result.NumberValue=(long)value; break;
                case RegistryValueKind.Binary: case RegistryValueKind.None: result.BinaryValue=(byte[])((byte[])value).Clone(); break;
                case RegistryValueKind.MultiString: result.MultiStringValue=(string[])((string[])value).Clone(); break;
                default: throw new InvalidOperationException("不支持的注册表数据类型："+name);
            }
            return result;
        }
        public object ToRegistryValue()
        {
            switch(Kind) {
                case RegistryValueKind.String: case RegistryValueKind.ExpandString: return StringValue;
                case RegistryValueKind.DWord: return checked((int)NumberValue);
                case RegistryValueKind.QWord: return NumberValue;
                case RegistryValueKind.Binary: case RegistryValueKind.None: return BinaryValue;
                case RegistryValueKind.MultiString: return MultiStringValue;
                default: throw new InvalidOperationException("不支持的注册表数据类型："+Name);
            }
        }
        public CursorValue Clone() { return new CursorValue {Name=Name, Present=Present, Kind=Kind, StringValue=StringValue, NumberValue=NumberValue, BinaryValue=BinaryValue==null?null:(byte[])BinaryValue.Clone(), MultiStringValue=MultiStringValue==null?null:(string[])MultiStringValue.Clone()}; }
    }
    [DataContract] public sealed class CursorSnapshot
    {
        public static string[] RoleNames {get {return "Arrow IBeam Hand Help No Crosshair NWPen SizeAll SizeWE SizeNS SizeNWSE SizeNESW UpArrow Pin Person Wait AppStarting".Split(' ');}}
        public static string[] ManagedNames {get {return RoleNames.Concat(new[] {"", "Scheme Source", "CursorBaseSize"}).ToArray();}}
        [DataMember(IsRequired=true)] public int Version {get;set;}
        [DataMember(IsRequired=true)] public List<CursorValue> Values {get;set;}
        public CursorSnapshot Clone() { return new CursorSnapshot {Version=Version, Values=Values.Select(v=>v.Clone()).ToList()}; }
        public void Validate()
        {
            if(Version!=1 || Values==null || Values.Count!=ManagedNames.Length) throw new InvalidOperationException("恢复记录不完整；请保留备份文件并使用 Windows 鼠标属性恢复。");
            var seen=new HashSet<string>(StringComparer.Ordinal);
            foreach(var v in Values) {
                if(v==null || v.Name==null || !ManagedNames.Contains(v.Name) || !seen.Add(v.Name)) throw new InvalidOperationException("恢复记录包含未知或重复的设置。");
                if(!v.Present) continue;
                object data=v.ToRegistryValue();
                if(data==null || (data is string && ((string)data).Length>32768) || (data is byte[] && ((byte[])data).Length>1048576) || (data is string[] && (((string[])data).Length>1024 || ((string[])data).Any(x=>x==null || x.Length>32768)))) throw new InvalidOperationException("恢复记录的数据无效："+v.Name);
            }
        }
        public void Set(string name,object value,RegistryValueKind kind) { Values.RemoveAll(v=>v.Name==name); Values.Add(CursorValue.FromRegistry(name,value,kind,true)); }
    }
}
