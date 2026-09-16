using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Principal;
using Microsoft.Win32;
using PixelCursor.Core;

// Explicitly opted-in integration test. Normal test.ps1 must never invoke this.
internal static class LiveCursorSizeTests
{
    [DataContract] private sealed class AccessibilitySnapshot
    {
        [DataMember] public bool Present;
        [DataMember] public List<CursorValue> Values;
    }
    [DataContract] private sealed class Recovery
    {
        [DataMember] public CursorSnapshot Cursors;
        [DataMember] public int RuntimeSize;
        [DataMember] public AccessibilitySnapshot AccessibilityBefore;
    }

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemParameter(uint action, uint parameter, out uint value, uint flags);

    private static int Main(string[] args)
    {
        try
        {
            string identity = WindowsIdentity.GetCurrent().Name;
            Console.WriteLine("Account: " + identity);
            if (identity.IndexOf("CodexSandbox", StringComparison.OrdinalIgnoreCase) >= 0)
                throw new InvalidOperationException("Run in the interactive user's account, not the sandbox HKCU.");
            if (args.Length == 2 && args[0] == "--assert-current")
            {
                CheckRuntime(int.Parse(args[1]), "current");
                return 0;
            }
            if (args.Length != 4 || args[0] != "--exercise" || args[3] != "--allow-system-changes")
                throw new ArgumentException("Usage: --assert-current size | --exercise theme-dir new-test-data-dir --allow-system-changes");
            Exercise(args[1], args[2]);
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex.ToString()); return 1; }
    }

    private static void Exercise(string themeDirectory, string dataDirectory)
    {
        var backend = new WindowsCursorBackend();
        var theme = ThemeCatalog.LoadPackage(themeDirectory);
        string testRoot = Path.GetFullPath(dataDirectory);
        if (Directory.Exists(testRoot) || File.Exists(testRoot))
            throw new InvalidOperationException("Use a new test directory; do not reuse recovery evidence.");
        Directory.CreateDirectory(testRoot);
        var recovery = new Recovery
        {
            Cursors = backend.Capture(),
            RuntimeSize = ReadRuntime(),
            AccessibilityBefore = CaptureAccessibility()
        };
        string originalJson = Serialize(recovery.Cursors);
        string accessibilityJson = Serialize(recovery.AccessibilityBefore);
        string backupPath = Path.Combine(testRoot, "live-before.json");
        using (var stream = new FileStream(backupPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            new DataContractJsonSerializer(typeof(Recovery)).WriteObject(stream, recovery);
            stream.Flush(true);
        }
        Console.WriteLine("Durable pre-test recovery: " + backupPath);
        Console.WriteLine("Pre-test runtime size: " + recovery.RuntimeSize);
        var failures = new List<Exception>();
        try
        {
            string serviceRoot = Path.Combine(testRoot, "service");
            var service = new CursorService(serviceRoot, backend);
            foreach (int size in new[] { 32, 48, 64, 48, 32 })
            {
                // No test-only native setter: the production operation must synchronize runtime.
                service.Apply(theme, size);
                CheckRuntime(size, "Apply");
                CursorSnapshot applied = backend.Capture();
                CursorValue baseSize = applied.Values.Single(v => v.Name == "CursorBaseSize");
                Require(baseSize.Present && baseSize.Kind == RegistryValueKind.DWord && baseSize.NumberValue == size,
                    "CursorBaseSize DWORD does not match the selected size.");
                foreach (string role in CursorSnapshot.RoleNames)
                {
                    CursorValue value = applied.Values.Single(v => v.Name == role);
                    Require(value.Present && value.Kind == RegistryValueKind.String && !String.IsNullOrEmpty(value.StringValue),
                        "Missing applied role: " + role);
                    string path = Path.GetFullPath(value.StringValue);
                    Require(path.StartsWith(serviceRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase),
                        "Applied cursor is outside this test's durable cache: " + role);
                    Require(new DirectoryInfo(Path.GetDirectoryName(path)).Name == size.ToString(),
                        "Wrong size directory: " + role);
                    Require(File.ReadAllBytes(path).SequenceEqual(File.ReadAllBytes(theme.GetCursorPath(role, size))),
                        "Cached asset differs from selected source: " + role);
                    backend.ValidateCursor(path);
                }
                Console.WriteLine("PASS registry size and 17 cached native assets: " + size);
                backend.Reload(size);
                CheckRuntime(size, "Repeated production reload");
            }
            service = new CursorService(serviceRoot, backend);
            service.RestoreOriginal();
            Require(Serialize(backend.Capture()) == originalJson, "RestoreOriginal did not restore exact managed registry values/types.");
            CursorValue originalSize = recovery.Cursors.Values.Single(v => v.Name == "CursorBaseSize");
            int expectedOriginalSize = originalSize.Present && originalSize.Kind == RegistryValueKind.DWord &&
                originalSize.NumberValue >= 1 && originalSize.NumberValue <= 256 ? (int)originalSize.NumberValue : 32;
            CheckRuntime(expectedOriginalSize, "RestoreOriginal after service restart");
            Console.WriteLine("PASS exact original registry restored through production service.");
            service.RestoreWindowsDefault();
            CheckRuntime(32, "RestoreWindowsDefault");
            CursorSnapshot defaults = backend.Capture();
            Require(CursorSnapshot.RoleNames.All(role => defaults.Values.Any(v =>
                v.Name == role && v.Present && v.Kind == RegistryValueKind.String && v.StringValue == "")),
                "Default role paths were not cleared.");
            Require(Serialize(CaptureAccessibility()) == accessibilityJson, "Accessibility settings changed during operations.");
        }
        catch (Exception ex) { failures.Add(ex); }
        finally
        {
            // Try each recovery step even if an earlier one fails; retain the durable backup.
            TryRecovery("Restore pre-test registry", delegate { backend.Write(recovery.Cursors); }, failures);
            TryRecovery("Restore pre-test runtime", delegate { backend.Reload(recovery.RuntimeSize); }, failures);
            TryRecovery("Verify exact registry", delegate {
                Require(Serialize(backend.Capture()) == originalJson, "Pre-test registry restoration mismatch.");
            }, failures);
            TryRecovery("Verify runtime", delegate { CheckRuntime(recovery.RuntimeSize, "Final restoration"); }, failures);
            TryRecovery("Verify accessibility", delegate {
                Require(Serialize(CaptureAccessibility()) == accessibilityJson, "Pre-test accessibility values changed.");
            }, failures);
        }
        if (failures.Count != 0)
            throw new AggregateException("Live regression or restoration failed. Keep recovery file: " + backupPath, failures);
        Console.WriteLine("PASS all live checks; exact pre-test managed registry values/types, runtime and accessibility settings restored.");
        Console.WriteLine("The real application's data/baseline was not used. No compositor pixel-size, reboot or multi-monitor claim.");
    }

    private static int ReadRuntime()
    {
        uint size;
        if (!GetSystemParameter(0x2028, 0, out size, 0))
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "Cannot read runtime cursor base size.");
        if (size < 1 || size > 256) throw new InvalidOperationException("Unexpected runtime cursor size: " + size);
        return (int)size;
    }
    private static void CheckRuntime(int expected, string stage)
    {
        int actual = ReadRuntime();
        Require(actual == expected, stage + ": runtime size=" + actual + ", expected=" + expected);
        Console.WriteLine("PASS " + stage + ": runtime size=" + actual);
    }
    private static AccessibilitySnapshot CaptureAccessibility()
    {
        var result = new AccessibilitySnapshot { Values = new List<CursorValue>() };
        using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Accessibility", false))
        {
            result.Present = key != null;
            if (key != null)
                foreach (string name in key.GetValueNames().OrderBy(n => n, StringComparer.Ordinal))
                    result.Values.Add(CursorValue.FromRegistry(name,
                        key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames), key.GetValueKind(name), true));
        }
        return result;
    }
    private static string Serialize<T>(T value)
    {
        using (var memory = new MemoryStream())
        {
            new DataContractJsonSerializer(typeof(T)).WriteObject(memory, value);
            return Convert.ToBase64String(memory.ToArray());
        }
    }
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
    private static void TryRecovery(string label, Action action, List<Exception> failures)
    {
        try { action(); }
        catch (Exception ex) { failures.Add(new InvalidOperationException(label + " failed.", ex)); }
    }
}
