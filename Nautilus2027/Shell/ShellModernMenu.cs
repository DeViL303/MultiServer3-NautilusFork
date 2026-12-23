#nullable disable
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using Microsoft.Win32;

namespace Nautilus2027
{
    /// <summary>
    /// "Nautilus Tools" in Windows 11's main right-click menu (not only under "Show more options").
    ///
    /// Windows 11 only puts commands there from apps with a package identity, through a COM DLL. So this installs:
    ///  - NautilusShellExt.dll (dependencies\ShellExt, source in ShellExt\): shows the classic menu's entries from the
    ///    registry (ShellMenu.cs), so both menus always match;
    ///  - a small unsigned "sparse" package that registers that DLL with Explorer. Its files live with the launcher in
    ///    %LOCALAPPDATA%\Nautilus2027, which doesn't move when Nautilus is moved.
    /// The package is built here with Windows' own packaging API (an export of the DLL) and added with Add-AppxPackage
    /// -AllowUnsigned (Windows 11). If Windows wants administrator rights for that, it is tried with Developer Mode's
    /// loose registration (when Developer Mode is on), then with a UAC prompt.
    /// </summary>
    internal static class ShellModernMenu
    {
        public const string PackageName = "Nautilus2027.ShellMenu";
        private const string Clsid = "A3C5E9B1-4D2F-4E8A-9B61-5F7C2D8E1A47";   // as in ShellExt\NautilusShellExt.cpp
        private const string PackageVersion = "1.0.0.0";

        private static string SourceDll => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dependencies", "ShellExt", "NautilusShellExt.dll");
        private static string Folder => ShellLauncher.Folder;
        private static string DllPath => Path.Combine(Folder, "NautilusShellExt.dll");
        private static string PackageDir => Path.Combine(Folder, "package");
        private static string ManifestPath => Path.Combine(PackageDir, "AppxManifest.xml");
        private static string LogoPath => Path.Combine(PackageDir, "Assets", "logo.png");
        private static string MsixPath => Path.Combine(Folder, "NautilusTools.msix");

        /// <summary>Windows 11 on x64 (Explorer must be able to load the x64 DLL), with the DLL shipped.</summary>
        public static bool IsSupported =>
            OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) &&
            RuntimeInformation.OSArchitecture == Architecture.X64 &&
            File.Exists(SourceDll);

        /// <summary>True when the package is registered for this user (read from the registry: quick).</summary>
        public static bool IsInstalled()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages"))
                    return k != null && k.GetSubKeyNames().Any(n => n.StartsWith(PackageName + "_", StringComparison.OrdinalIgnoreCase));
            }
            catch (Exception) { return false; }
        }

        /// <summary>Adds (or refreshes) the entry in Windows 11's main menu. Returns null when done, else why not. Slow: run off the UI thread.</summary>
        public static string Install()
        {
            if (!IsSupported) return "this needs Windows 11 on an x64 PC";
            if (!File.Exists(ShellLauncher.ExePath)) return "the right-click helper (NautilusShell.exe) isn't there";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LogoPath));
                CopyDll();
                File.WriteAllText(ManifestPath, Manifest(), new UTF8Encoding(false));
                string icon = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dependencies", "icon.png");
                if (File.Exists(icon)) File.Copy(icon, LogoPath, true);
                else File.WriteAllBytes(LogoPath, Convert.FromBase64String(OnePixelPng));

                if (File.Exists(MsixPath)) File.Delete(MsixPath);
                int hr = CreatePackage(ManifestPath, LogoPath, MsixPath);
                if (hr != 0) return $"Windows couldn't build the package (0x{hr:X8})";
            }
            catch (Exception ex) { return ex.Message; }

            string remove = $"Get-AppxPackage -Name '{PackageName}' | Remove-AppxPackage -ErrorAction SilentlyContinue";
            string add = $"{remove}; Add-AppxPackage -Path {Q(MsixPath)} -ExternalLocation {Q(Folder)} -AllowUnsigned";
            if (RunPowerShell(add, false, out string error)) return null;
            Debug.WriteLine("ShellModernMenu: unsigned install: " + error);

            if (DeveloperModeOn())
            {
                string register = $"{remove}; Add-AppxPackage -Register {Q(ManifestPath)} -ExternalLocation {Q(Folder)}";
                if (RunPowerShell(register, false, out string devError)) return null;
                Debug.WriteLine("ShellModernMenu: developer-mode register: " + devError);
            }

            // unsigned packages can need administrator rights: ask once (UAC)
            if (RunPowerShell(add, true, out string adminError)) return null;
            return string.IsNullOrWhiteSpace(adminError) ? error : adminError;
        }

        /// <summary>Removes the entry from Windows 11's main menu. Returns null when done, else why not. Slow: run off the UI thread.</summary>
        public static string Remove()
        {
            if (IsInstalled() && !RunPowerShell($"Get-AppxPackage -Name '{PackageName}' | Remove-AppxPackage", false, out string error)) return error;
            // its files (the DLL may still be loaded by Explorer for a while: then it goes next time)
            try { if (Directory.Exists(PackageDir)) Directory.Delete(PackageDir, true); } catch (Exception) { }
            foreach (string f in new[] { MsixPath, DllPath })
                try { if (File.Exists(f)) File.Delete(f); } catch (Exception) { }
            try { if (Directory.Exists(Folder) && Directory.GetFileSystemEntries(Folder).Length == 0) Directory.Delete(Folder); } catch (Exception) { }
            return null;
        }

        /// <summary>
        /// When the main-menu entry is installed and this copy of Nautilus ships a different NautilusShellExt.dll (an update),
        /// puts it in place. The package itself points at the same file, so nothing else changes. Quick; errors ignored.
        /// </summary>
        public static void UpdateDllIfChanged()
        {
            try
            {
                if (IsSupported && File.Exists(DllPath) && IsInstalled() && !SameFile(SourceDll, DllPath)) CopyDll();
            }
            catch (Exception ex) { Debug.WriteLine("ShellModernMenu: DLL update: " + ex.Message); }
        }

        // ------------------------------------------------------------------ files

        private static void CopyDll()
        {
            if (File.Exists(DllPath) && SameFile(SourceDll, DllPath)) return;
            if (File.Exists(DllPath))
            {
                try { File.Delete(DllPath); }
                catch (Exception)
                {
                    // Explorer's dllhost has it loaded: a loaded DLL can still be renamed, then the new one put in its place
                    File.Move(DllPath, DllPath + "." + DateTime.UtcNow.Ticks + ".old");
                }
            }
            File.Copy(SourceDll, DllPath, false);
            foreach (string old in Directory.GetFiles(Folder, "NautilusShellExt.dll.*.old"))
                try { File.Delete(old); } catch (Exception) { }
        }

        private static bool SameFile(string a, string b)
        {
            var fa = new FileInfo(a);
            var fb = new FileInfo(b);
            if (fa.Length != fb.Length) return false;
            return File.ReadAllBytes(a).AsSpan().SequenceEqual(File.ReadAllBytes(b));
        }

        private static string X(string s) => SecurityElement.Escape(s);

        private static string Manifest() => $@"<?xml version=""1.0"" encoding=""utf-8""?>
<!-- Made by Nautilus2027 (Shell\ShellModernMenu.cs): puts Nautilus Tools in Windows 11's main right-click menu. -->
<Package
  xmlns=""http://schemas.microsoft.com/appx/manifest/foundation/windows10""
  xmlns:uap=""http://schemas.microsoft.com/appx/manifest/uap/windows10""
  xmlns:uap10=""http://schemas.microsoft.com/appx/manifest/uap/windows10/10""
  xmlns:desktop4=""http://schemas.microsoft.com/appx/manifest/desktop/windows10/4""
  xmlns:desktop5=""http://schemas.microsoft.com/appx/manifest/desktop/windows10/5""
  xmlns:com=""http://schemas.microsoft.com/appx/manifest/com/windows10""
  xmlns:rescap=""http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities""
  IgnorableNamespaces=""uap uap10 desktop4 desktop5 com rescap"">
  <Identity Name=""{PackageName}"" Publisher=""CN=Nautilus2027, OID.2.25.311729368913984317654407730594956997722=1"" Version=""{PackageVersion}"" ProcessorArchitecture=""x64"" />
  <Properties>
    <DisplayName>Nautilus Tools</DisplayName>
    <PublisherDisplayName>Nautilus2027</PublisherDisplayName>
    <Logo>Assets\logo.png</Logo>
    <uap10:AllowExternalContent>true</uap10:AllowExternalContent>
  </Properties>
  <Resources>
    <Resource Language=""en-us"" />
  </Resources>
  <Dependencies>
    <TargetDeviceFamily Name=""Windows.Desktop"" MinVersion=""10.0.22000.0"" MaxVersionTested=""10.0.26100.0"" />
  </Dependencies>
  <Capabilities>
    <rescap:Capability Name=""runFullTrust"" />
    <rescap:Capability Name=""unvirtualizedResources"" />
  </Capabilities>
  <Applications>
    <Application Id=""NautilusShell"" Executable=""{X(Path.GetFileName(ShellLauncher.ExePath))}"" uap10:TrustLevel=""mediumIL"" uap10:RuntimeBehavior=""win32App"">
      <uap:VisualElements AppListEntry=""none"" DisplayName=""Nautilus Tools"" Description=""Nautilus Tools right-click menu"" BackgroundColor=""transparent"" Square150x150Logo=""Assets\logo.png"" Square44x44Logo=""Assets\logo.png"" />
      <Extensions>
        <com:Extension Category=""windows.comServer"">
          <com:ComServer>
            <com:SurrogateServer DisplayName=""Nautilus Tools"">
              <com:Class Id=""{Clsid}"" Path=""NautilusShellExt.dll"" ThreadingModel=""STA"" />
            </com:SurrogateServer>
          </com:ComServer>
        </com:Extension>
        <desktop4:Extension Category=""windows.fileExplorerContextMenus"">
          <desktop4:FileExplorerContextMenus>
            <desktop5:ItemType Type=""*"">
              <desktop5:Verb Id=""NautilusToolsFiles"" Clsid=""{Clsid}"" />
            </desktop5:ItemType>
            <desktop5:ItemType Type=""Directory"">
              <desktop5:Verb Id=""NautilusToolsFolders"" Clsid=""{Clsid}"" />
            </desktop5:ItemType>
          </desktop4:FileExplorerContextMenus>
        </desktop4:Extension>
      </Extensions>
    </Application>
  </Applications>
</Package>
";

        // a 1x1 transparent PNG, if dependencies\icon.png is missing
        private const string OnePixelPng = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==";

        // ------------------------------------------------------------------ the DLL's packaging export

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int CreatePackageFn(
            [MarshalAs(UnmanagedType.LPWStr)] string manifest,
            [MarshalAs(UnmanagedType.LPWStr)] string logo,
            [MarshalAs(UnmanagedType.LPWStr)] string output);

        private static int CreatePackage(string manifest, string logo, string output)
        {
            IntPtr lib = NativeLibrary.Load(DllPath);
            try
            {
                var fn = Marshal.GetDelegateForFunctionPointer<CreatePackageFn>(NativeLibrary.GetExport(lib, "NautilusCreatePackage"));
                return fn(manifest, logo, output);
            }
            finally { NativeLibrary.Free(lib); }
        }

        // ------------------------------------------------------------------ PowerShell

        private static string Q(string s) => "'" + s.Replace("'", "''") + "'";

        private static bool DeveloperModeOn()
        {
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock"))
                    return k?.GetValue("AllowDevelopmentWithoutDevLicense") is int v && v == 1;
            }
            catch (Exception) { return false; }
        }

        /// <summary>Runs a PowerShell script without a window (elevated: with a UAC prompt). The error message comes back in <paramref name="error"/>.</summary>
        private static bool RunPowerShell(string script, bool elevated, out string error)
        {
            string result = Path.Combine(Path.GetTempPath(), "nautilus_shellmenu_" + Guid.NewGuid().ToString("N") + ".txt");
            string wrapped = "$ErrorActionPreference = 'Stop'; $ProgressPreference = 'SilentlyContinue'; try { " + script +
                             "; 'OK' | Out-File -Encoding utf8 " + Q(result) + " } catch { $_.Exception.Message | Out-File -Encoding utf8 " + Q(result) + " }";
            var psi = new ProcessStartInfo("powershell.exe",
                "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(wrapped)));
            if (elevated)
            {
                psi.UseShellExecute = true;
                psi.Verb = "runas";
                psi.WindowStyle = ProcessWindowStyle.Hidden;
            }
            else
            {
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
            }
            try
            {
                using (var p = Process.Start(psi))
                {
                    if (!p.WaitForExit(180000))
                    {
                        error = "Windows took too long";
                        return false;
                    }
                }
                string text = File.Exists(result) ? File.ReadAllText(result).Trim() : "";
                error = text == "OK" ? null : (text.Length > 0 ? text : "PowerShell gave no answer");
                return text == "OK";
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
            {
                error = "administrator permission wasn't given";
                return false;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
            finally
            {
                try { if (File.Exists(result)) File.Delete(result); } catch (Exception) { }
            }
        }
    }
}
